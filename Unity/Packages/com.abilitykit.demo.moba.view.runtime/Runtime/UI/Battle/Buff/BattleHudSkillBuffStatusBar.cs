using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Game.Flow.Battle.Hud;
using AbilityKit.Game.Platform.Unity.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace AbilityKit.Game.Flow
{
    internal sealed class BattleHudSkillBuffStatusBar : MonoBehaviour
    {
        private const int MaxVisibleItems = 4;
        private const float ItemWidth = 58f;
        private const float ItemHeight = 30f;
        private const float IconSize = 34f;

        private readonly Dictionary<string, Status> _active = new Dictionary<string, Status>();
        private readonly Dictionary<int, BuffHudRow> _templates = new Dictionary<int, BuffHudRow>();
        private readonly HashSet<string> _baselineKeys = new HashSet<string>();
        private readonly List<string> _scratchKeys = new List<string>();
        private readonly List<string> _activeKeys = new List<string>();
        private readonly Item[] _views = new Item[MaxVisibleItems];
        private Sprite _ringSprite;
        private RectTransform _root;
        private int _actorId;

        public static BattleHudSkillBuffStatusBar Create(Transform parent)
        {
            var go = new GameObject("SkillBuffStatusBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(BattleHudSkillBuffStatusBar));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-450f, 150f);
            rect.sizeDelta = new Vector2(MaxVisibleItems * ItemWidth + 3f * 3f, ItemHeight + 4f);
            var layout = go.GetComponent<HorizontalLayoutGroup>();
            layout.childAlignment = TextAnchor.MiddleRight;
            layout.spacing = 3f;
            layout.childControlWidth = layout.childControlHeight = false;
            var view = go.GetComponent<BattleHudSkillBuffStatusBar>();
            view._root = rect;
            view._ringSprite = Resources.Load<Sprite>("ui/battle/buff_countdown_ring");
            view.LoadTemplates();
            return view;
        }

        public void SetActor(int actorId)
        {
            if (_actorId != actorId)
            {
                _active.Clear();
                Refresh();
            }
            _actorId = actorId;
        }

        public void Clear()
        {
            _active.Clear();
            _scratchKeys.Clear();
            _activeKeys.Clear();
            _baselineKeys.Clear();
            Refresh();
        }

        public void Apply(PresentationCueData[] entries)
        {
            if (entries == null) return;
            var hasBaseline = false;
            _baselineKeys.Clear();
            foreach (var entry in entries)
            {
                if (entry.SnapshotKind == PresentationCueSnapshotKind.ActiveBaseline)
                {
                    hasBaseline = true;
                    if (entry.TargetActorId == _actorId && !string.IsNullOrEmpty(entry.InstanceKey))
                        _baselineKeys.Add(entry.InstanceKey);
                }
                else if (entry.SnapshotKind == PresentationCueSnapshotKind.ActiveBaselineEnd)
                {
                    hasBaseline = true;
                    continue;
                }

                if (!BattleHudStatusCueFilter.IsHudStatusCue(in entry) || entry.TargetActorId != _actorId) continue;
                if (BattleHudStatusCueFilter.IsStatusRemoveStage(entry.Stage))
                {
                    _active.Remove(entry.InstanceKey);
                    continue;
                }
                if (!BattleHudStatusCueFilter.IsStatusActiveStage(entry.Stage)) continue;

                if (BattleHudStatusCueFilter.IsTagCue(in entry))
                {
                    if (!BattleTagPresentationResolver.TryResolve(in entry, out var tag)) continue;
                    var tagLabel = string.IsNullOrWhiteSpace(tag.DisplayName) ? tag.LocalizationKey : tag.DisplayName;
                    _active[entry.InstanceKey] = new Status(
                        tagLabel,
                        0f,
                        false,
                        false,
                        0,
                        new Color(tag.ColorR, tag.ColorG, tag.ColorB, tag.ColorA),
                        tag.Priority);
                }
                else
                {
                    var buffId = BattleHudBuffIconView.ExtractBuffIdFromInstanceKey(entry.InstanceKey);
                    if (!_templates.TryGetValue(buffId, out var template)) continue;
                    var label = string.IsNullOrEmpty(template.ShortName) ? template.Name : template.ShortName;
                    var remaining = Mathf.Max(0f, entry.RemainingSeconds);
                    if (template.ShowCountdown && remaining <= 0f)
                    {
                        _active.Remove(entry.InstanceKey);
                        continue;
                    }
                    _active[entry.InstanceKey] = new Status(
                        label,
                        remaining,
                        template.ShowCountdown,
                        template.ShowDisabledHint,
                        entry.StackCount,
                        new Color(0.12f, 0.2f, 0.24f, 0.94f),
                        0)
                    {
                        Icon = template.Icon,
                        IsBuffBadge = true,
                        Total = remaining + Mathf.Max(0f, entry.ElapsedSeconds)
                    };
                }
                if (entry.SnapshotKind == PresentationCueSnapshotKind.ActiveBaseline)
                    _baselineKeys.Add(entry.InstanceKey);
            }

            if (hasBaseline)
            {
                _scratchKeys.Clear();
                foreach (var key in _active.Keys)
                {
                    if (!_baselineKeys.Contains(key)) _scratchKeys.Add(key);
                }
                for (var i = 0; i < _scratchKeys.Count; i++) _active.Remove(_scratchKeys[i]);
            }
            Refresh();
        }

        private void Update()
        {
            Tick(Time.unscaledDeltaTime);
        }

        internal void Tick(float dt)
        {
            _scratchKeys.Clear();
            for (var i = 0; i < _activeKeys.Count; i++)
            {
                var key = _activeKeys[i];
                if (!_active.TryGetValue(key, out var status)) continue;
                if (status.ShowCountdown) status.Remaining = Mathf.Max(0f, status.Remaining - dt);
                _active[key] = status;
                if (status.ShowCountdown && status.Remaining <= 0f) _scratchKeys.Add(key);
            }
            for (var i = 0; i < _scratchKeys.Count; i++) _active.Remove(_scratchKeys[i]);
            if (_scratchKeys.Count > 0 || AnyCountdownBoundaryChanged())
            {
                Refresh();
                return;
            }
            for (var i = 0; i < MaxVisibleItems && i < _activeKeys.Count; i++)
                SetRingFill(_views[i], _active[_activeKeys[i]]);
        }

        private void LoadTemplates()
        {
            var asset = Resources.Load<TextAsset>("luban/moba/buff_hud_templates");
            if (asset == null) return;
            var data = JsonUtility.FromJson<Catalog>("{\"Items\":" + asset.text + "}");
            if (data?.Items == null) return;
            foreach (var row in data.Items)
            {
                if (row == null) continue;
                if (!string.IsNullOrWhiteSpace(row.IconResource))
                    row.Icon = Resources.Load<Sprite>(row.IconResource);
                _templates[row.Id] = row;
            }
        }

        private void Refresh()
        {
            var index = 0;
            _activeKeys.Clear();
            foreach (var key in _active.Keys) _activeKeys.Add(key);
            _activeKeys.Sort((left, right) =>
            {
                var priority = _active[right].Priority.CompareTo(_active[left].Priority);
                return priority != 0 ? priority : string.CompareOrdinal(left, right);
            });
            for (var i = 0; i < _activeKeys.Count && index < MaxVisibleItems; i++)
            {
                var key = _activeKeys[i];
                if (!_active.TryGetValue(key, out var status)) continue;
                var item = _views[index] ?? (_views[index] = CreateItem(index));
                item.Root.gameObject.SetActive(true);
                var hasIcon = status.Icon != null;
                item.Root.sizeDelta = status.IsBuffBadge ? new Vector2(IconSize, IconSize) : new Vector2(ItemWidth, ItemHeight);
                item.Background.enabled = !hasIcon;
                item.Background.color = status.ShowDisabledHint ? new Color(0.18f, 0.2f, 0.23f, 0.94f) : status.Color;
                item.Icon.sprite = status.Icon;
                item.Icon.enabled = hasIcon;
                item.Icon.color = status.ShowDisabledHint ? new Color(0.6f, 0.6f, 0.6f) : Color.white;
                item.RingTrack.enabled = item.Ring.enabled = status.ShowCountdown && _ringSprite != null;
                item.Ring.color = status.ShowDisabledHint ? new Color(0.65f, 0.71f, 0.79f) : new Color(0.96f, 0.8f, 0.35f);
                SetRingFill(item, status);
                var text = item.Label;
                text.enabled = !hasIcon || status.StackCount > 1;
                var countdown = status.ShowCountdown ? Mathf.CeilToInt(status.Remaining) + "s" : string.Empty;
                var stacks = status.StackCount > 1 ? " x" + status.StackCount : string.Empty;
                var disabled = status.ShowDisabledHint ? "禁用" : string.Empty;
                var detail = disabled.Length > 0 && !status.ShowCountdown ? disabled : stacks + countdown;
                text.text = string.IsNullOrEmpty(detail) ? status.Label : status.Label + "\n" + detail;
                if (hasIcon) text.text = status.StackCount > 1 ? status.StackCount.ToString() : string.Empty;
                text.alignment = hasIcon ? TextAnchor.LowerRight : TextAnchor.MiddleCenter;
                status.ShownSeconds = status.ShowCountdown ? Mathf.CeilToInt(status.Remaining) : 0;
                _active[key] = status;
                index++;
            }
            for (; index < MaxVisibleItems; index++)
                if (_views[index] != null) _views[index].Root.gameObject.SetActive(false);
        }

        private static void SetRingFill(Item item, Status status)
        {
            if (item.Ring.enabled)
                item.Ring.fillAmount = status.Total > 0f ? Mathf.Clamp01(status.Remaining / status.Total) : 0f;
        }

        private bool AnyCountdownBoundaryChanged()
        {
            foreach (var status in _active.Values)
                if (status.ShowCountdown && status.ShownSeconds != Mathf.CeilToInt(status.Remaining)) return true;
            return false;
        }

        private Item CreateItem(int index)
        {
            var go = new GameObject("Buff" + index, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_root, false);
            var root = (RectTransform)go.transform;
            var background = go.GetComponent<Image>();
            background.raycastTarget = false;
            var icon = CreateImage("Icon", root, 4f);
            icon.preserveAspect = true;
            var track = CreateImage("RingTrack", root, 0f);
            track.sprite = _ringSprite;
            track.color = new Color(0.1f, 0.12f, 0.17f, 0.95f);
            var ring = CreateImage("CountdownRing", root, 0f);
            ring.sprite = _ringSprite;
            ring.type = Image.Type.Filled;
            ring.fillMethod = Image.FillMethod.Radial360;
            ring.fillOrigin = (int)Image.Origin360.Top;
            ring.fillClockwise = true;
            var label = new GameObject("Label", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            label.transform.SetParent(root, false);
            BattleHudRectTransformLayout.StretchToParent(label.rectTransform);
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 10;
            label.color = Color.white;
            label.raycastTarget = false;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            return new Item(root, background, icon, track, ring, label);
        }

        private static Image CreateImage(string name, RectTransform parent, float inset)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(parent, false);
            BattleHudRectTransformLayout.StretchToParent(image.rectTransform);
            image.rectTransform.offsetMin = Vector2.one * inset;
            image.rectTransform.offsetMax = -Vector2.one * inset;
            image.raycastTarget = false;
            return image;
        }

        private void OnDisable()
        {
            Clear();
        }

        [Serializable] private sealed class Catalog { public BuffHudRow[] Items; }
        [Serializable] private sealed class BuffHudRow
        {
            public int Id;
            public string Name;
            public string ShortName;
            public bool ShowCountdown;
            public bool ShowDisabledHint;
            public string IconResource;
            [NonSerialized] public Sprite Icon;
        }

        private sealed class Item
        {
            public readonly RectTransform Root;
            public readonly Image Background;
            public readonly Image Icon;
            public readonly Image RingTrack;
            public readonly Image Ring;
            public readonly Text Label;

            public Item(RectTransform root, Image background, Image icon, Image ringTrack, Image ring, Text label)
            {
                Root = root;
                Background = background;
                Icon = icon;
                RingTrack = ringTrack;
                Ring = ring;
                Label = label;
            }
        }

        private struct Status
        {
            public Sprite Icon;
            public bool IsBuffBadge;
            public float Total;
            public string Label; public float Remaining; public bool ShowCountdown; public bool ShowDisabledHint; public int StackCount; public int ShownSeconds; public Color Color; public int Priority;
            public Status(string label, float remaining, bool countdown, bool disabled, int stackCount, Color color, int priority)
            {
                Icon = null;
                IsBuffBadge = false;
                Total = 0f;
                Label = label;
                Remaining = remaining;
                ShowCountdown = countdown;
                ShowDisabledHint = disabled;
                StackCount = stackCount;
                Color = color;
                Priority = priority;
                ShownSeconds = countdown ? Mathf.CeilToInt(remaining) : 0;
            }
        }
    }
}
