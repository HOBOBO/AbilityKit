#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.BattleScenario.Editor;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using BuffFrame = AbilityKit.Demo.Moba.Editor.BattleScenario.MobaBattleScenarioCapture.BuffPreviewFrame;
using BuffStep = AbilityKit.Demo.Moba.Editor.BattleScenario.MobaBattleScenarioCapture.BuffPreviewStep;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// 对已发布 Buff 做隔离场景采样；面板不执行其自定义叠层或表现规则。
    /// </summary>
    internal sealed class MobaBuffPreviewWindow : EditorWindow
    {
        [Serializable] private sealed class HudCatalog { public HudRow[] Items; }
        [Serializable] private sealed class HudRow
        {
            public int Id;
            public string Name, ShortName, IconResource;
            public bool ShowCountdown;
        }

        [SerializeField] private int _buffId, _sourceHero = 1001, _targetHero = 1002, _applications = 3;
        private readonly PreviewPlaybackClock _clock = new();
        private BattlePreviewStage _stage;
        private PreviewTimeline<BattlePresentationFrame> _timeline;
        private IReadOnlyList<BuffFrame> _buffs;
        private IReadOnlyList<BuffStep> _steps;
        private (int Stacks, int Frame)[] _layers;
        private int _frame, _templateId;
        private bool _pending, _playing;
        private Vector2 _scroll;
        private string _error, _name;
        private HudRow _hud;
        private Sprite _icon;

        internal static void Open(int buffId)
        {
            var window = GetWindow<MobaBuffPreviewWindow>("Buff 表现预览");
            if (window._buffId != buffId || window._timeline == null)
            {
                window._buffId = buffId;
                window.QueueCapture();
            }
            window.Show();
        }

        private void OnEnable()
        {
            minSize = new Vector2(360, 380);
            EditorApplication.update += UpdatePreview;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            if (_buffId > 0 && !EditorApplication.isPlayingOrWillChangePlaymode) QueueCapture();
        }

        private void OnDisable()
        {
            EditorApplication.update -= UpdatePreview;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            Release();
        }

        private void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode) Release();
            else if (change == PlayModeStateChange.EnteredEditMode && _buffId > 0) QueueCapture();
        }

        private void Release()
        {
            _pending = _playing = false;
            _timeline = null;
            _stage?.Dispose();
            _stage = null;
        }

        private void QueueCapture()
        {
            _playing = false;
            _pending = true;
            _error = null;
            Repaint();
        }

        private void UpdatePreview()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (_pending)
            {
                Release();
                try
                {
                    _stage = new BattlePreviewStage();
                    if (!_stage.Configs.TryGetBuff(_buffId, out var config))
                        throw new InvalidOperationException($"已发布配置中没有 Buff #{_buffId}。");
                    _name = config.Name;
                    _templateId = config.PresentationTemplateId;
                    var capture = MobaBattleScenarioCapture.CaptureBuff(_stage.Configs, _buffId, _sourceHero, _targetHero, _applications);
                    _buffs = capture.Buffs;
                    _steps = capture.Steps;
                    _layers = _buffs.Select((state, frame) => (state.Stacks, Frame: frame))
                        .Where(layer => layer.Stacks > 0).GroupBy(layer => layer.Stacks).Select(group => group.First())
                        .OrderBy(layer => layer.Stacks).ToArray();
                    LoadHud();
                    _stage.Warm(capture.Playback.Timeline);
                    _stage.Load(capture.Playback.Timeline);
                    _timeline = capture.Playback.Timeline;
                    Seek(0);
                }
                catch (Exception error)
                {
                    Release();
                    _error = error.Message;
                }
                Repaint();
            }

            if (!_playing || _timeline == null) return;
            var advance = _clock.Advance(EditorApplication.timeSinceStartup, _timeline.TickRate);
            if (advance == 0) return;
            Seek(Math.Min(_frame + advance, _timeline.Frames.Count - 1));
            if (_frame == _timeline.Frames.Count - 1) _playing = false;
            Repaint();
        }

        private void LoadHud()
        {
            var asset = Resources.Load<TextAsset>("luban/moba/buff_hud_templates");
            _hud = asset == null ? null : JsonUtility.FromJson<HudCatalog>("{\"Items\":" + asset.text + "}")?.Items?
                .FirstOrDefault(row => row != null && row.Id == _buffId);
            _icon = string.IsNullOrWhiteSpace(_hud?.IconResource) ? null : Resources.Load<Sprite>(_hud.IconResource);
        }

        private void Seek(int frame)
        {
            _stage.Advance(frame);
            _frame = frame;
        }

        private void OnGUI()
        {
            using var scroll = new EditorGUILayout.ScrollViewScope(_scroll);
            _scroll = scroll.scrollPosition;
            EditorGUILayout.LabelField($"Buff #{_buffId}　{(_timeline != null ? _name : string.Empty)}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("只读已发布配置。直接施加同源 Buff，不复现技能施放前置；实际叠层由配置决定。",
                EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                _sourceHero = EditorGUILayout.DelayedIntField("来源英雄 ID", _sourceHero);
                _targetHero = EditorGUILayout.DelayedIntField("目标英雄 ID", _targetHero);
                _applications = Mathf.Clamp(EditorGUILayout.DelayedIntField("施加次数 (1–12)", _applications), 1, 12);
                if (GUILayout.Button("重读已发布配置并采样")) QueueCapture();
            }
            if (_error != null) EditorGUILayout.HelpBox(_error, MessageType.Error);
            if (_pending)
            {
                EditorGUILayout.LabelField("等待采样…");
                return;
            }
            if (_timeline == null) return;

            var viewport = GUILayoutUtility.GetRect(1f, 240f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint) _stage.Draw(viewport);
            DrawControls();
            DrawHud(_buffs[_frame]);
            DrawSteps();
        }

        private void DrawControls()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(_playing ? "暂停" : "播放变化", EditorStyles.miniButtonLeft, GUILayout.Width(76)))
                {
                    _playing = !_playing;
                    if (_playing && _frame == _timeline.Frames.Count - 1) Seek(0);
                    _clock.Reset(EditorApplication.timeSinceStartup);
                }
                if (GUILayout.Button("回到开头", EditorStyles.miniButtonRight, GUILayout.Width(70)))
                {
                    _playing = false;
                    Seek(0);
                }
                EditorGUILayout.LabelField($"{(double)_frame / _timeline.TickRate:0.00} 秒", EditorStyles.miniLabel);
            }
            var requestedFrame = EditorGUILayout.IntSlider("时间轴帧", _frame, 0, _timeline.Frames.Count - 1);
            if (requestedFrame != _frame)
            {
                _playing = false;
                Seek(requestedFrame);
            }

            if (_layers.Length > 0)
            {
                var selectedLayer = EditorGUILayout.Popup("定位已观察层数", 0, new[] { "选择层数（暂停）" }
                    .Concat(_layers.Select(layer => $"{layer.Stacks} 层")).ToArray());
                if (selectedLayer > 0)
                {
                    _playing = false;
                    Seek(_layers[selectedLayer - 1].Frame);
                }
            }
            EditorGUILayout.LabelField(_templateId > 0 ? $"直接表现模板 #{_templateId}" : "无直接表现模板（不排除标签或 Trigger 表现）",
                EditorStyles.wordWrappedMiniLabel);
            if (_stage.MissingResources > 0)
                EditorGUILayout.HelpBox($"视口有 {_stage.MissingResources} 个角色或表现资源无法加载。", MessageType.Warning);
        }

        private void DrawHud(BuffFrame state)
        {
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Buff 状态 / HUD 对照", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(state.Instances == 0 ? "目标当前无该 Buff" :
                $"{state.Stacks} 层{(state.Instances > 1 ? $"（最高单实例层数，共 {state.Instances} 个实例）" : string.Empty)}",
                EditorStyles.wordWrappedLabel);
            if (_hud == null)
            {
                EditorGUILayout.LabelField("没有已发布的 Buff 状态栏模板。", EditorStyles.miniLabel);
                return;
            }

            if (state.Instances > 0)
            {
                using var row = new EditorGUILayout.HorizontalScope();
                if (_icon != null)
                    GUILayout.Label(AssetPreview.GetAssetPreview(_icon) ?? AssetPreview.GetMiniThumbnail(_icon), GUILayout.Width(28), GUILayout.Height(28));
                var label = string.IsNullOrWhiteSpace(_hud.ShortName) ? _hud.Name : _hud.ShortName;
                EditorGUILayout.LabelField(_hud.ShowCountdown && state.Remaining >= 0 && !float.IsInfinity(state.Remaining)
                    ? $"{label} · {state.Remaining:0.0} 秒" : label, EditorStyles.wordWrappedLabel);
            }
            if (_icon == null && !string.IsNullOrWhiteSpace(_hud.IconResource))
                EditorGUILayout.LabelField($"找不到图标：{_hud.IconResource}", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("打开状态栏配置", EditorStyles.miniButton))
                MobaMappedWorkbookWindow.OpenTable(MobaHudWorkbook.BuffTable, _buffId.ToString());
        }

        private void DrawSteps()
        {
            EditorGUILayout.LabelField("按场景步骤跳转", EditorStyles.boldLabel);
            foreach (var step in _steps)
            {
                var current = _buffs[step.Frame];
                var previous = _buffs[step.Frame - 1];
                var action = step.IsRemoval ? "尝试移除" : $"第 {step.Applications} 次施加";
                var state = $"{previous.Stacks} → {current.Stacks} 层";
                if (previous.Instances != current.Instances) state += $" · 实例 {previous.Instances} → {current.Instances}";
                if (!step.Changed) state += " · 未接受或未命中";
                if (GUILayout.Button($"{(double)step.Frame / _timeline.TickRate:0.00}s　{action}　{state}", EditorStyles.miniButton))
                {
                    _playing = false;
                    Seek(step.Frame);
                }
            }
        }
    }
}
#endif
