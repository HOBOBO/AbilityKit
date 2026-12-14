#if UNITY_EDITOR
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 按角色绘制计划输入。拖卡只改时刻，不排序原始积木或推断生效帧。
    /// </summary>
    internal sealed class SpatialTimeline
    {
        private static readonly int DragHint = "BattleScenarioTimelineDrag".GetHashCode();
        private const float LabelWidth = 112, CardWidth = 118, TailWidth = 44, CardHeight = 23, RowHeight = 27, RulerHeight = 24;
        private static readonly Color CursorColor = new Color(.43f, .91f, 1f);
        private Vector2 _scroll;
        private SpatialTimelineRange? _zoom;
        private bool _revealCursor;
        private BattleBlock? _dragged;
        private BattleBlock? _revealBlock;
        private float _dragStart;
        private int _dragControl, _draftTime;
        private bool _moved;
        internal int Cursor { get; private set; }
        internal int PreviewCursor => _dragged != null && _moved ? _draftTime : Cursor;
        internal int PreviewTime(SpatialInput input) => _moved && ReferenceEquals(_dragged, input.Block) ? _draftTime : input.Time.GetValueOrDefault();

        internal void Draw(float height, SpatialDraft draft, SpatialInput? selection, Func<SpatialDraft.Item, string> objectName,
            Action<SpatialInput> select, Action<int, string?>? add, Action<SpatialInput, int>? duplicate, Action repaint)
        {
            using var dock = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            var hasActors = draft.Items.Any(item => item.IsActor && !string.IsNullOrEmpty(item.Key));
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("计划输入时间轴", EditorStyles.boldLabel, GUILayout.Width(107));
                GUILayout.FlexibleSpace();
                if (duplicate != null)
                {
                    using (new EditorGUI.DisabledScope(selection?.Editable != true))
                        if (GUILayout.Button(new GUIContent("复制到游标", "复制选中输入的角色、动作与参数，仅将时间设为游标位置"),
                            EditorStyles.miniButton, GUILayout.Width(76)) && selection != null) duplicate(selection, Cursor);
                }
                if (add != null)
                {
                    using (new EditorGUI.DisabledScope(!draft.CanAddInput || !hasActors))
                        if (GUILayout.Button("＋ 添加输入", EditorStyles.miniButton, GUILayout.Width(81))) add(Cursor, null);
                }
            }
            var maxTime = draft.Inputs.Select(input => input.Time.GetValueOrDefault()).DefaultIfEmpty(0).Max();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("游标 ms", EditorStyles.miniLabel, GUILayout.Width(49));
                var nextCursor = Mathf.Max(0, EditorGUILayout.DelayedIntField(Cursor, GUILayout.Width(72)));
                if (nextCursor != Cursor) SetCursor(nextCursor);
                var limit = Duration(Math.Max(maxTime, Cursor));
                var view = View(limit);
                using (new EditorGUI.DisabledScope(view.Span <= 100))
                    if (GUILayout.Button(new GUIContent("＋", "以游标为锚点放大时间轴"), EditorStyles.miniButtonLeft, GUILayout.Width(27)))
                        _zoom = view.Zoom(limit, Cursor, zoomIn: true);
                using (new EditorGUI.DisabledScope(view.Span >= limit))
                    if (GUILayout.Button(new GUIContent("－", "缩小时间轴"), EditorStyles.miniButtonMid, GUILayout.Width(27)))
                        _zoom = view.Zoom(limit, Cursor, zoomIn: false);
                if (GUILayout.Button("适配", EditorStyles.miniButtonRight, GUILayout.Width(38))) _zoom = null;
                GUILayout.FlexibleSpace();
                GUILayout.Label("非实际生效帧", EditorStyles.miniLabel);
            }

            var lanes = Lanes(draft, objectName);
            if (lanes.Count == 0)
            {
                EditorGUILayout.LabelField("添加英雄后可在输入流程中安排指令。", EditorStyles.miniLabel);
                return;
            }

            var fullSpan = Duration(Math.Max(maxTime, Cursor));
            var range = View(fullSpan);
            if (_revealCursor)
            {
                if (_zoom.HasValue) _zoom = range = range.Reveal(Cursor, fullSpan);
                _revealCursor = false;
            }
            var region = GUILayoutUtility.GetRect(180, Mathf.Max(100, height - 59), GUILayout.ExpandWidth(true));
            var canvasWidth = Mathf.Max(LabelWidth + TailWidth + 20, region.width - 17);
            var grid = new Rect(LabelWidth, 0, canvasWidth - LabelWidth - TailWidth, 0);
            var ruler = new Rect(region.x, region.y, region.width, RulerHeight);
            var body = new Rect(region.x, ruler.yMax, region.width, Mathf.Max(1, region.height - RulerHeight - 15));
            var cursorTime = PreviewCursor;
            DrawRuler(ruler, grid, range, cursorTime, repaint);
            var cards = Place(lanes, grid, range, out var bodyHeight);
            if (_revealBlock != null && Event.current.type == EventType.Repaint)
            {
                foreach (var card in cards)
                {
                    if (!ReferenceEquals(card.Input.Block, _revealBlock)) continue;
                    _scroll.y = RevealScroll(_scroll.y, body.height, card.Rect);
                    break;
                }
                _revealBlock = null;
            }
            var inside = body.Contains(Event.current.mousePosition);
            _scroll = GUI.BeginScrollView(body, _scroll, new Rect(0, 0, canvasWidth, Mathf.Max(body.height, bodyHeight)), false, false);
            try
            {
                if (Event.current.type == EventType.Repaint)
                {
                    var contentHeight = Mathf.Max(body.height, bodyHeight);
                    EditorGUI.DrawRect(new Rect(0, 0, canvasWidth, contentHeight), new Color(.11f, .15f, .20f));
                    DrawTicks(grid, range, 0, contentHeight, showLabels: false);
                    foreach (var lane in lanes)
                    {
                        EditorGUI.DrawRect(new Rect(0, lane.Top, LabelWidth - 3, lane.Height - 1), new Color(.16f, .22f, .29f));
                        EditorGUI.DrawRect(new Rect(5, lane.Top + 9, 4, 4), lane.Color);
                        GUI.Label(new Rect(13, lane.Top + 1, LabelWidth - 19, 23), new GUIContent(lane.Label, lane.Label), EditorStyles.whiteMiniLabel);
                        EditorGUI.DrawRect(new Rect(grid.x, lane.Top + lane.Height - 1, grid.width, 1), new Color(.19f, .25f, .32f));
                    }
                    DrawCursor(grid, range, cursorTime, 0, contentHeight);
                    foreach (var card in cards.Where(card => !ReferenceEquals(_dragged, card.Input.Block) || !_moved))
                        DrawCard(card, card.Rect, card.Input.Time.GetValueOrDefault(), ReferenceEquals(selection?.Block, card.Input.Block));
                    if (_dragged != null && _moved)
                    {
                        foreach (var card in cards.Where(card => ReferenceEquals(_dragged, card.Input.Block)))
                            DrawCard(card, CardAt(grid, range, _draftTime, card.Rect.y), _draftTime, active: true);
                    }
                }
                Handle(grid, range, cards, lanes, draft, inside, select, add, duplicate, repaint);
            }
            finally { GUI.EndScrollView(); }

            if (range.Span < fullSpan)
            {
                var startRatio = range.Start / (float)fullSpan;
                var scrollRatio = GUI.HorizontalScrollbar(new Rect(region.x + grid.x, body.yMax + 1, grid.width, 14),
                    startRatio, range.Span / (float)fullSpan, 0, 1);
                if (scrollRatio != startRatio) _zoom = SpatialTimelineRange.At((long)Math.Round(scrollRatio * (double)fullSpan), range.Span, fullSpan);
            }
            else GUI.Label(new Rect(region.x + 4, body.yMax, region.width - 8, 15), add == null
                ? "点击标尺设游标 · 点击卡片查看瞄准配置" : "点击标尺设游标 · 右键轨道空白插入 · 拖动卡片改时刻", EditorStyles.miniLabel);
        }

        internal static int Duration(int latest) => (int)Math.Min(int.MaxValue, Math.Max(1000, Math.Ceiling((latest + 300.0) / 500) * 500.0));
        private SpatialTimelineRange View(int fullSpan) => _zoom is { } zoom
            ? SpatialTimelineRange.At(zoom.Start, zoom.Span, fullSpan) : new SpatialTimelineRange(0, fullSpan);

        internal void SetCursor(int time)
        {
            Cursor = Math.Max(0, time);
            _revealCursor = true;
        }

        internal void RevealInput(SpatialInput input)
        {
            _revealBlock = input.Block;
            SetCursor(input.Time.GetValueOrDefault());
        }

        internal static float RevealScroll(float scroll, float height, Rect card) =>
            card.yMin < scroll ? card.yMin : Mathf.Max(scroll, card.yMax - height);

        private void Handle(Rect grid, SpatialTimelineRange range, List<Card> cards, List<Lane> lanes, SpatialDraft draft, bool inside,
            Action<SpatialInput> select, Action<int, string?>? add, Action<SpatialInput, int>? duplicate, Action repaint)
        {
            var control = GUIUtility.GetControlID(DragHint, FocusType.Passive);
            var current = Event.current;
            if (_dragged != null && GUIUtility.hotControl != _dragControl) _dragged = null;
            if (_dragged != null)
            {
                var input = draft.Inputs.FirstOrDefault(candidate => ReferenceEquals(_dragged, candidate.Block));
                if (input?.Editable != true || current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape)
                {
                    Cancel();
                    if (current.type == EventType.KeyDown) current.Use();
                    repaint();
                    return;
                }
                if (current.type == EventType.MouseDrag || current.type == EventType.MouseUp && current.button == 0)
                {
                    var delta = current.mousePosition.x - _dragStart;
                    _moved = Mathf.Abs(delta) >= 3;
                    _draftTime = range.DragTime(input.Time.GetValueOrDefault(), delta / (double)grid.width);
                    if (current.type == EventType.MouseUp)
                    {
                        if (_moved && draft.Time(input, _draftTime)) SetCursor(_draftTime);
                        Cancel();
                    }
                    current.Use();
                    repaint();
                }
                return;
            }
            if (!inside || current.type != EventType.MouseDown || current.button != 0 && (current.button != 1 || add == null && duplicate == null)) return;
            foreach (var card in cards)
            {
                if (!card.Rect.Contains(current.mousePosition)) continue;
                GUI.FocusControl(null);
                select(card.Input);
                if (current.button == 0)
                {
                    SetCursor(card.Input.Time.GetValueOrDefault());
                    if (card.Input.Editable)
                    {
                        _dragged = card.Input.Block;
                        _dragStart = current.mousePosition.x;
                        _dragControl = GUIUtility.hotControl = control;
                        _moved = false;
                    }
                }
                else if (duplicate != null)
                {
                    var menu = new GenericMenu();
                    var time = Cursor;
                    var label = new GUIContent($"复制到游标 · {time} ms");
                    if (card.Input.Editable) menu.AddItem(label, false, () => duplicate(card.Input, time));
                    else menu.AddDisabledItem(label);
                    menu.ShowAsContext();
                }
                current.Use();
                repaint();
                return;
            }

            if (current.mousePosition.x < grid.x || current.mousePosition.x > grid.xMax) return;
            var lane = lanes.Find(candidate => current.mousePosition.y >= candidate.Top && current.mousePosition.y < candidate.Top + candidate.Height);
            if (lane == null) return;
            GUI.FocusControl(null);
            SetCursor(range.TimeAt((current.mousePosition.x - grid.x) / grid.width));
            if (current.button == 1 && draft.CanAddInput && lane.CanInsert)
            {
                var time = Cursor;
                add?.Invoke(time, lane.Key);
            }
            current.Use();
            repaint();
        }

        internal void Cancel()
        {
            if (_dragged != null && GUIUtility.hotControl == _dragControl) GUIUtility.hotControl = 0;
            _dragged = null;
            _moved = false;
        }

        private static List<Lane> Lanes(SpatialDraft draft, Func<SpatialDraft.Item, string> objectName)
        {
            var lanes = new List<Lane>();
            foreach (var item in draft.Items.Where(item => item.IsActor && !string.IsNullOrEmpty(item.Key)))
                if (!lanes.Any(lane => lane.Key == item.Key)) lanes.Add(new Lane(item.Key, objectName(item), item.Color, canInsert: true));
            foreach (var input in draft.Inputs)
            {
                var key = input.Actor ?? "";
                var lane = lanes.Find(candidate => candidate.Key == key);
                if (lane == null)
                {
                    lane = new Lane(key, key.Length > 0 ? key : "全局", new Color(.64f, .69f, .76f));
                    lanes.Add(lane);
                }
                lane.Inputs.Add(input);
            }
            return lanes;
        }

        private static List<Card> Place(List<Lane> lanes, Rect grid, SpatialTimelineRange range, out float height)
        {
            height = 0;
            var cards = new List<Card>();
            foreach (var lane in lanes)
            {
                var ends = new List<float>();
                lane.Top = height;
                foreach (var input in lane.Inputs.Where(input => range.Contains(input.Time.GetValueOrDefault())).OrderBy(input => input.Time))
                {
                    var rect = CardAt(grid, range, input.Time.GetValueOrDefault(), height + 2);
                    var stack = ends.FindIndex(value => value + 2 <= rect.x);
                    if (stack < 0) { stack = ends.Count; ends.Add(0); }
                    ends[stack] = rect.xMax;
                    rect.y += stack * RowHeight;
                    cards.Add(new Card(input, rect, lane.Color));
                }
                lane.Height = RowHeight * Mathf.Max(1, ends.Count);
                height += lane.Height;
            }
            return cards;
        }

        private static Rect CardAt(Rect grid, SpatialTimelineRange range, int time, float top)
        {
            var left = grid.x + grid.width * (float)range.Ratio(time);
            return new Rect(left, top, Mathf.Min(CardWidth, grid.xMax + TailWidth - 4 - left), CardHeight);
        }

        private void DrawRuler(Rect ruler, Rect grid, SpatialTimelineRange range, int cursor, Action repaint)
        {
            var axis = new Rect(ruler.x + grid.x, ruler.y, grid.width, ruler.height);
            var current = Event.current;
            if (_dragged == null && current.type == EventType.MouseDown && current.button == 0 && axis.Contains(current.mousePosition))
            {
                GUI.FocusControl(null);
                SetCursor(range.TimeAt((current.mousePosition.x - axis.x) / axis.width));
                current.Use();
                repaint();
            }
            if (current.type != EventType.Repaint) return;
            EditorGUI.DrawRect(ruler, new Color(.16f, .22f, .29f));
            GUI.Label(new Rect(ruler.x + 8, ruler.y, LabelWidth - 12, ruler.height), "角色 / 时间", EditorStyles.whiteMiniLabel);
            DrawTicks(axis, range, ruler.y, ruler.height, showLabels: true);
            DrawCursor(axis, range, cursor, ruler.y, ruler.height);
        }

        private static void DrawTicks(Rect grid, SpatialTimelineRange range, float y, float height, bool showLabels)
        {
            var raw = range.Span * 70.0 / grid.width;
            var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            var factor = raw / magnitude;
            var step = Math.Max(1L, (long)(magnitude * (factor <= 1 ? 1 : factor <= 2 ? 2 : factor <= 5 ? 5 : 10)));
            for (var tick = ((range.Start + step - 1) / step) * step; tick <= range.End; tick += step)
            {
                var left = grid.x + (float)range.Ratio((int)tick) * grid.width;
                var top = showLabels ? height - 5 : 0;
                EditorGUI.DrawRect(new Rect(left, y + top, 1, height - top), new Color(.25f, .32f, .40f));
                if (showLabels)
                    GUI.Label(new Rect(left + 2, y, Mathf.Min(68, grid.xMax + TailWidth - left - 4), height - 3), $"{tick / 1000.0:0.###}s", EditorStyles.whiteMiniLabel);
            }
        }

        private static void DrawCursor(Rect grid, SpatialTimelineRange range, int cursor, float y, float height)
        {
            if (!range.Contains(cursor)) return;
            var left = grid.x + (float)range.Ratio(cursor) * grid.width;
            EditorGUI.DrawRect(new Rect(left, y, 1, height), CursorColor);
        }

        private static void DrawCard(Card card, Rect rect, int time, bool active)
        {
            EditorGUI.DrawRect(rect, active ? new Color(.19f, .46f, .54f) : new Color(.20f, .29f, .38f));
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 2, rect.height), active ? CursorColor : card.Color);
            GUI.Label(new Rect(rect.x + 5, rect.y + 1, rect.width - 6, rect.height),
                new GUIContent($"{time} · {Label(card.Input)}", $"{time} ms · {Label(card.Input)}" + (card.Input.Editable ? "" : " · 模板展开（只读）")),
                EditorStyles.whiteMiniLabel);
        }

        internal static string Label(SpatialInput input) => input.Action switch
        {
            "cast_skill" => $"施法 / 槽 {input.Slot}", "move_to" => "移动到", "move_direction" => "方向移动", "wait" => "等待", _ => input.Action,
        };

        private sealed class Lane
        {
            internal readonly string Key, Label;
            internal readonly Color Color;
            internal readonly bool CanInsert;
            internal readonly List<SpatialInput> Inputs = new List<SpatialInput>();
            internal float Top, Height;
            internal Lane(string key, string label, Color color, bool canInsert = false) => (Key, Label, Color, CanInsert) = (key, label, color, canInsert);
        }

        private readonly struct Card
        {
            internal readonly SpatialInput Input;
            internal readonly Rect Rect;
            internal readonly Color Color;
            internal Card(SpatialInput input, Rect rect, Color color) => (Input, Rect, Color) = (input, rect, color);
        }
    }
}
#endif
