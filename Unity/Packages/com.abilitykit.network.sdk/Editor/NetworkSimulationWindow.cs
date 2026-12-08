using System;
using System.Runtime.CompilerServices;
using AbilityKit.Network.Runtime.Conditioning;
using UnityEditor;
using UnityEngine;

[assembly: InternalsVisibleTo("AbilityKit.Network.Sdk.Editor.Tests")]

namespace AbilityKit.Network.Sdk.Editor
{
    /// <summary>
    /// 独立调整项目主动接入的网络连接，只修改选中目标的模拟规则。
    /// </summary>
    public sealed class NetworkSimulationWindow : EditorWindow
    {
        private static readonly string[] PresetLabels =
            { "理想链路", "局域网", "第四代移动网络", "跨区域", "较差无线网络", "带宽受限" };
        private static readonly NetworkConditionProfile[] Presets =
        {
            NetworkConditionProfile.Ideal, NetworkConditionProfile.Lan, NetworkConditionProfile.Mobile4G,
            NetworkConditionProfile.CrossRegion, NetworkConditionProfile.PoorWifi, NetworkConditionProfile.LimitedBandwidth
        };
        private NetworkConditionBinding[] _targets = Array.Empty<NetworkConditionBinding>();
        private NetworkConditionBinding _selectedTarget;
        private int _selectedAttachmentVersion;
        private bool _allowAutomaticSelection = true;
        private Vector2 _scroll;
        private static readonly Color SendColor = new Color(0.20f, 0.54f, 0.86f);
        private static readonly Color ReceiveColor = new Color(0.16f, 0.67f, 0.52f);
        private static readonly Color DropColor = new Color(0.85f, 0.26f, 0.25f);
        private static readonly Color PendingColor = new Color(0.83f, 0.54f, 0.12f);
        private const int RecentChartCount = 40;
        private const int DefaultDelayLimitMs = 1000;
        private const int MaxDelayLimitMs = 60000;
        private static readonly int[] QuickDelayValuesMs = { 0, 50, 100, 200, 500 };
        private NetworkConditionProfile _outbound;
        private NetworkConditionProfile _inbound;
        private int _outboundDelayLimitMs = DefaultDelayLimitMs;
        private int _inboundDelayLimitMs = DefaultDelayLimitMs;
        private int _seed = 1;
        private int _presetIndex;
        private bool _limitOpCode;
        private long _opCode;
        private bool _showDecisions;
        private bool _dropsOnly;
        private double _nextDecisionRefresh;
        private NetworkConditioningMiddleware _decisionMiddleware;
        private NetworkConditionDecision[] _decisions = Array.Empty<NetworkConditionDecision>();

        /// <summary>
        /// 打开独立的网络状态模拟窗口；不启用模拟，也不建立连接。
        /// </summary>
        [MenuItem("Tools/AbilityKit/网络/网络状态模拟器")]
        public static void Open() => GetWindow<NetworkSimulationWindow>("网络状态模拟器");

        /// <summary>
        /// 从项目诊断页打开窗口，并聚焦它已经注册的连接。
        /// </summary>
        public static void OpenFor(NetworkConditionBinding target)
        {
            var window = GetWindow<NetworkSimulationWindow>("网络状态模拟器");
            if (target != null && target.IsAttached && target.DiagnosticLabel.Length != 0)
                window.SelectTarget(target);
        }

        private void OnEnable()
        {
            minSize = new Vector2(500f, 340f);
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private void OnDisable() => EditorApplication.playModeStateChanged -= OnPlayModeChanged;

        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode || state == PlayModeStateChange.EnteredEditMode)
            {
                SelectTarget(null);
                _allowAutomaticSelection = true;
                Repaint();
            }
        }

        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label("网络状态模拟器", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("打开协议监视器", EditorStyles.toolbarButton)) NetworkTrafficMonitorWindow.Open();
            EditorGUILayout.EndHorizontal();

            if (!EditorApplication.isPlaying)
            {
                EditorGUILayout.HelpBox("进入运行模式并启动一个接入网络模拟的测试连接。可以先打开窗口，再进入联机对局。", MessageType.Info);
                return;
            }

            if (Event.current.type == EventType.Layout)
            {
                _targets = NetworkConditionBinding.SnapshotDiagnosticTargets();
                if (_selectedTarget != null && (Array.IndexOf(_targets, _selectedTarget) == -1 ||
                    _selectedTarget.AttachmentVersion != _selectedAttachmentVersion)) SelectTarget(null);
                if (_allowAutomaticSelection && _targets.Length == 1) SelectTarget(_targets[0]);
                RefreshDecisions();
            }

            if (_targets.Length == 0)
            {
                EditorGUILayout.HelpBox("正在等待项目接入网络模拟的连接。请先启动联机测试会话。", MessageType.Info);
                return;
            }

            DrawTargetPicker();
            if (_selectedTarget == null || !_selectedTarget.IsAttached || _selectedTarget.DiagnosticLabel.Length == 0 ||
                _selectedTarget.AttachmentVersion != _selectedAttachmentVersion)
            {
                EditorGUILayout.HelpBox("请选择本次要测试的连接。不会自动将旧连接的草稿应用到新连接。", MessageType.Info);
                return;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            DrawNetworkCondition(_selectedTarget);
            EditorGUILayout.EndScrollView();
        }

        private void DrawTargetPicker()
        {
            var labels = new string[_targets.Length + 1];
            labels[0] = "请选择连接";
            for (var index = 0; index < _targets.Length; index++)
                labels[index + 1] = $"{_targets[index].DiagnosticLabel} · {_targets[index].ConnectionId}";
            var selected = Array.IndexOf(_targets, _selectedTarget) + 1;
            var next = EditorGUILayout.Popup("模拟目标", selected, labels);
            if (next == selected) return;
            SelectTarget(next > 0 ? _targets[next - 1] : null);
            GUIUtility.ExitGUI();
        }

        private void SelectTarget(NetworkConditionBinding target)
        {
            if (ReferenceEquals(_selectedTarget, target) && _selectedAttachmentVersion == (target?.AttachmentVersion ?? 0)) return;
            _allowAutomaticSelection = false;
            _selectedTarget = target;
            _selectedAttachmentVersion = target?.AttachmentVersion ?? 0;
            _outbound = NetworkConditionProfile.Ideal;
            _inbound = NetworkConditionProfile.Ideal;
            _outboundDelayLimitMs = DefaultDelayLimitMs;
            _inboundDelayLimitMs = DefaultDelayLimitMs;
            _seed = 1;
            _presetIndex = 0;
            _limitOpCode = false;
            _opCode = 0;
            _scroll = Vector2.zero;
            _decisionMiddleware = null;
            _decisions = Array.Empty<NetworkConditionDecision>();
            _nextDecisionRefresh = 0;
        }

        private void RefreshDecisions()
        {
            if (_selectedTarget == null || !_selectedTarget.HasPipeline)
            {
                _decisionMiddleware = null;
                _decisions = Array.Empty<NetworkConditionDecision>();
                return;
            }
            RefreshDecisions(_selectedTarget);
        }

        private void DrawNetworkCondition(NetworkConditionBinding controller)
        {
            EditorGUILayout.HelpBox("这里模拟的是协议包，不直接跳过游戏帧。切换配置保留待投递包；关闭模拟会清空队列并重置统计。", MessageType.Info);
            var middleware = controller.Middleware;
            var installed = controller.IsEnabled && controller.HasPipeline && middleware != null;
            var stats = controller.GetStats();
            var sawTraffic = stats.OutboundReceived > 0 || stats.InboundReceived > 0;
            DrawAccentLabel(controller.IsEnabled
                    ? installed ? sawTraffic ? "模拟已挂载 · 已观察到流量" : "模拟已挂载 · 等待首包"
                        : "已配置，等待连接管线"
                    : "模拟关闭 · 直通",
                controller.IsEnabled ? installed && sawTraffic ? ReceiveColor : PendingColor : Color.gray);
            if (controller.IsEnabled) DrawActiveConfiguration(controller, installed);

            EditorGUILayout.LabelField("配置草稿", EditorStyles.boldLabel);
            _seed = EditorGUILayout.IntField("随机种子", _seed);
            _presetIndex = EditorGUILayout.Popup("双向预设", _presetIndex, PresetLabels);
            EditorGUILayout.LabelField("预设只模拟延迟、抖动及带宽，不主动丢包或乱序。", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("应用预设到全部协议"))
            {
                var profile = CreateWindowPreset(Presets[_presetIndex]);
                controller.UpdateProfile(profile, _seed);
                _outbound = _inbound = profile;
                var peakDelay = profile.BaseLatencyMs + profile.JitterMs;
                _outboundDelayLimitMs = Math.Max(_outboundDelayLimitMs, peakDelay);
                _inboundDelayLimitMs = Math.Max(_inboundDelayLimitMs, peakDelay);
                _limitOpCode = false;
                GUIUtility.ExitGUI();
            }

            EditorGUILayout.LabelField("拖动基础延迟后点「应用自定义参数」。滑杆上限只约束基础延迟与抖动，不会自动添加延迟。", EditorStyles.wordWrappedMiniLabel);
            _outbound = DrawProfile("发送（本端 → 对端）", "发送延迟滑杆上限", _outbound, ref _outboundDelayLimitMs);
            _inbound = DrawProfile("接收（对端 → 本端）", "接收延迟滑杆上限", _inbound, ref _inboundDelayLimitMs);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("发送复制到接收"))
            {
                _inbound = _outbound;
                _inboundDelayLimitMs = _outboundDelayLimitMs;
                GUIUtility.ExitGUI();
            }
            if (GUILayout.Button("接收复制到发送"))
            {
                _outbound = _inbound;
                _outboundDelayLimitMs = _inboundDelayLimitMs;
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
            _limitOpCode = EditorGUILayout.Toggle("仅影响指定操作码", _limitOpCode);
            if (_limitOpCode)
            {
                _opCode = EditorGUILayout.LongField("操作码（十进制）", _opCode);
                EditorGUILayout.LabelField("其他操作码按理想链路通过。", EditorStyles.wordWrappedMiniLabel);
            }

            var validOpCode = !_limitOpCode || (_opCode >= 0 && _opCode <= uint.MaxValue);
            if (!validOpCode) EditorGUILayout.HelpBox("操作码应在 0 至 4294967295 之间。", MessageType.Warning);
            if (_outbound.PacketLossRate > 0d || _inbound.PacketLossRate > 0d || _outbound.ReorderRate > 0d || _inbound.ReorderRate > 0d)
                EditorGUILayout.HelpBox("主动丢包或乱序可能导致请求超时、同步等待或断开。建议先限制到指定操作码。", MessageType.Warning);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!validOpCode))
            if (GUILayout.Button("应用自定义参数"))
            {
                uint? opCode = _limitOpCode ? (uint)_opCode : (uint?)null;
                controller.UpdateScenario(new NetworkConditionScenario(NetworkConditionProfile.Ideal,
                    new NetworkConditionScenario.Phase(0, long.MaxValue, _outbound, NetworkConditionDirection.Outbound, opCode),
                    new NetworkConditionScenario.Phase(0, long.MaxValue, _inbound, NetworkConditionDirection.Inbound, opCode)), _seed);
                GUIUtility.ExitGUI();
            }
            using (new EditorGUI.DisabledScope(!controller.IsEnabled))
            if (GUILayout.Button("关闭模拟并恢复直通") && ConfirmSwitch(controller, "关闭模拟"))
            {
                controller.Disable();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            if (installed)
            {
                DrawSimulationOverview(stats, middleware.GetLastDeliveryDelays(), middleware.GetLastOutboundScheduleOverrunMs());
                DrawDecisions();
            }
        }

        private void DrawSimulationOverview(NetworkConditioningStats stats, (long? InboundMs, long? OutboundMs) delays,
            long? outboundScheduleOverrunMs)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("模拟概况", EditorStyles.boldLabel);
            DrawAccentLabel($"最近发送本地等待：{FormatDeliveryDelay(delays.OutboundMs)}", SendColor);
            DrawAccentLabel($"最近排队发送 · 到期后等冲刷：{FormatDeliveryDelay(outboundScheduleOverrunMs)}",
                outboundScheduleOverrunMs.GetValueOrDefault() > 0 ? PendingColor : SendColor);
            DrawAccentLabel($"最近接收本地等待：{FormatDeliveryDelay(delays.InboundMs)}", ReceiveColor);
            EditorGUILayout.LabelField("从包进入模拟器到释放，包含宿主轮询等待，不是网络往返时延。", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField("条形占比：方向色为已投递，红色为丢弃，黄色为待投递。", EditorStyles.wordWrappedMiniLabel);
            DrawDeliveryMeter("发送", SendColor, stats.OutboundReceived, stats.OutboundDelivered, stats.OutboundDropped, stats.OutboundReordered);
            DrawDeliveryMeter("接收", ReceiveColor, stats.InboundReceived, stats.InboundDelivered, stats.InboundDropped, stats.InboundReordered);
            DrawAccentLabel($"待投递队列：{stats.PendingCount} 包", stats.PendingCount > 0 ? PendingColor : Color.gray);

            var first = Math.Max(0, _decisions.Length - RecentChartCount);
            var count = _decisions.Length - first;
            if (count == 0)
            {
                EditorGUILayout.LabelField("等待协议包进入模拟。", EditorStyles.miniLabel);
            }
            else
            {
                long maxDelay = 0;
                for (var index = first; index < _decisions.Length; index++)
                    if (!_decisions[index].Dropped) maxDelay = Math.Max(maxDelay, PlannedDelay(_decisions[index]));

                EditorGUILayout.LabelField($"最近 {count} 包 · 从左到右按进入顺序 · 最高计划等待 {maxDelay} 毫秒", EditorStyles.wordWrappedMiniLabel);
                DrawRecentEffect("发送", false, SendColor, first);
                DrawRecentEffect("接收", true, ReceiveColor, first);
                DrawDecisionLane("发送", false, SendColor, first, count, maxDelay);
                DrawDecisionLane("接收", true, ReceiveColor, first, count, maxDelay);
                EditorGUILayout.LabelField("柱高为计划等待；红色横标为丢弃；黄色顶点为乱序。悬停查看包信息。", EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawRecentEffect(string direction, bool inbound, Color color, int first)
        {
            var (observed, affected) = CountRecentEffect(_decisions, first, inbound);
            var text = observed == 0 ? "近期无流量" : affected == 0 ? $"近期 {observed} 包未观察到模拟效果"
                : $"近期 {affected}/{observed} 包出现计划等待、丢弃或乱序";
            DrawAccentLabel($"{direction} · {text}", affected > 0 ? color : Color.gray);
        }

        internal static (int Observed, int Affected) CountRecentEffect(
            NetworkConditionDecision[] decisions, int first, bool inbound)
        {
            var observed = 0;
            var affected = 0;
            for (var index = first; index < decisions.Length; index++)
            {
                var decision = decisions[index];
                if (decision.Inbound != inbound) continue;
                observed++;
                if (decision.Dropped || decision.Reordered || PlannedDelay(decision) > 0) affected++;
            }
            return (observed, affected);
        }

        private static void DrawDeliveryMeter(string direction, Color deliveredColor, long entered, long delivered, long dropped, long reordered)
        {
            EditorGUILayout.LabelField($"{direction} · 进入 {entered} · 投递 {delivered} · 丢弃 {dropped} · 乱序 {reordered}", EditorStyles.wordWrappedMiniLabel);
            var rect = EditorGUILayout.GetControlRect(false, 6f);
            if (Event.current.type != EventType.Repaint) return;
            EditorGUI.DrawRect(rect, new Color(0.5f, 0.5f, 0.5f, 0.22f));
            if (entered == 0) return;
            var deliveredWidth = rect.width * Mathf.Clamp01((float)((double)delivered / entered));
            var droppedWidth = Mathf.Min(rect.width - deliveredWidth,
                rect.width * Mathf.Clamp01((float)((double)dropped / entered)));
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, deliveredWidth, rect.height), deliveredColor);
            EditorGUI.DrawRect(new Rect(rect.x + deliveredWidth, rect.y, droppedWidth, rect.height), DropColor);
            EditorGUI.DrawRect(new Rect(rect.x + deliveredWidth + droppedWidth, rect.y,
                Mathf.Max(0f, rect.width - deliveredWidth - droppedWidth), rect.height), PendingColor);
        }

        private void DrawDecisionLane(string label, bool inbound, Color color, int first, int count, long maxDelay)
        {
            var row = EditorGUILayout.GetControlRect(false, 28f);
            GUI.Label(new Rect(row.x, row.y + 5f, 34f, 18f), label, EditorStyles.miniBoldLabel);
            var plot = new Rect(row.x + 36f, row.y, Mathf.Max(0f, row.width - 36f), row.height);
            if (Event.current.type != EventType.Repaint || plot.width <= 0f) return;
            EditorGUI.DrawRect(plot, new Color(0.5f, 0.5f, 0.5f, 0.16f));
            var step = plot.width / RecentChartCount;
            var start = plot.xMax - step * count;
            for (var offset = 0; offset < count; offset++)
            {
                var decision = _decisions[first + offset];
                if (decision.Inbound != inbound) continue;
                var slot = new Rect(start + offset * step, plot.y, step, plot.height);
                var width = Mathf.Max(step * 0.7f, step - 2f);
                var height = maxDelay == 0 || decision.Dropped ? 2f : 2f + (plot.height - 7f) * (float)((double)PlannedDelay(decision) / maxDelay);
                var marker = decision.Dropped
                    ? new Rect(slot.center.x - width / 2f, slot.y + 2f, width, 3f)
                    : new Rect(slot.center.x - width / 2f, slot.yMax - height, width, height);
                EditorGUI.DrawRect(marker, decision.Dropped ? DropColor : color);
                if (decision.Reordered && !decision.Dropped)
                    EditorGUI.DrawRect(new Rect(marker.x, marker.y - 2f, marker.width, 2f), PendingColor);
                if (slot.Contains(Event.current.mousePosition))
                    GUI.Label(slot, new GUIContent(string.Empty, $"{label} · 操作码 {decision.OpCode} · 序号 {decision.Sequence}\n{DescribeDecision(decision)}"));
            }
        }

        private static void DrawAccentLabel(string text, Color color)
        {
            var rect = EditorGUILayout.GetControlRect(false, 22f);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, new Color(color.r, color.g, color.b, 0.16f));
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, 3f, rect.height), color);
            }
            GUI.Label(new Rect(rect.x + 8f, rect.y + 2f, Mathf.Max(0f, rect.width - 8f), 18f), text, EditorStyles.miniBoldLabel);
        }

        private static string FormatDeliveryDelay(long? delayMs) => delayMs.HasValue ? $"{delayMs.Value} 毫秒" : "尚未投递";

        internal static NetworkConditionProfile CreateWindowPreset(NetworkConditionProfile profile) =>
            new NetworkConditionProfile(profile.BaseLatencyMs, profile.JitterMs, 0d, 0d, profile.BandwidthKbps);

        private static NetworkConditionProfile DrawProfile(string title, string limitLabel,
            NetworkConditionProfile draft, ref int delayLimitMs)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            var requestedLimit = EditorGUILayout.DelayedIntField(new GUIContent($"{limitLabel}（毫秒）",
                "可设 0 至 60000 毫秒。缩小上限时，优先保留基础延迟，超出的抖动会收窄。"), delayLimitMs);
            var bounded = ClampDelayDraft(requestedLimit, draft.BaseLatencyMs, draft.JitterMs);
            delayLimitMs = bounded.LimitMs;

            var latency = DrawDelaySlider("基础延迟（毫秒）", bounded.LatencyMs, delayLimitMs);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("快捷值（毫秒）", EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
            foreach (var value in QuickDelayValuesMs)
            {
                using (new EditorGUI.DisabledScope(value > delayLimitMs))
                    if (GUILayout.Button(value.ToString(), EditorStyles.miniButton)) latency = value;
            }
            EditorGUILayout.EndHorizontal();

            bounded = ClampDelayDraft(delayLimitMs, latency, bounded.JitterMs);
            var jitter = DrawDelaySlider("抖动幅度（毫秒）", bounded.JitterMs, delayLimitMs - bounded.LatencyMs);
            EditorGUILayout.LabelField($"延迟范围：{Math.Max(0, latency - jitter)}–{latency + jitter} 毫秒（不含排队与乱序提前）",
                EditorStyles.wordWrappedMiniLabel);
            var loss = EditorGUILayout.Slider("丢包率（百分比）", (float)(draft.PacketLossRate * 100d), 0f, 100f);
            var reorder = EditorGUILayout.Slider("乱序率（百分比）", (float)(draft.ReorderRate * 100d), 0f, 100f);
            var bandwidth = Math.Max(0, EditorGUILayout.DelayedIntField("千比特/秒（零为不限）", draft.BandwidthKbps));
            EditorGUILayout.EndVertical();
            return new NetworkConditionProfile(latency, jitter, loss / 100d, reorder / 100d, bandwidth);
        }

        private static int DrawDelaySlider(string label, int value, int maximum)
        {
            using (new EditorGUI.DisabledScope(maximum == 0))
                return Mathf.Clamp(EditorGUILayout.IntSlider(label, value, 0, Math.Max(1, maximum)), 0, maximum);
        }

        /// <summary>
        /// 规范化单向编辑草稿，使基础延迟与抖动幅度之和不超过其上限。
        /// </summary>
        internal static (int LimitMs, int LatencyMs, int JitterMs) ClampDelayDraft(int limitMs, int latencyMs, int jitterMs)
        {
            var limit = Mathf.Clamp(limitMs, 0, MaxDelayLimitMs);
            var latency = Mathf.Clamp(latencyMs, 0, limit);
            return (limit, latency, Mathf.Clamp(jitterMs, 0, limit - latency));
        }

        private static void DrawActiveConfiguration(NetworkConditionBinding controller, bool installed)
        {
            EditorGUILayout.LabelField(installed ? "当前生效参数" : "等待挂载的参数", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("随机种子", controller.Seed.ToString());
            var scenario = controller.ActiveScenario;
            EditorGUILayout.LabelField(scenario == null ? "双向参数" : "场景基线",
                FormatProfile(controller.ActiveProfile), EditorStyles.wordWrappedMiniLabel);
            if (scenario == null) return;
            foreach (var phase in scenario.Phases)
            {
                var direction = phase.Direction == NetworkConditionDirection.Inbound ? "接收"
                    : phase.Direction == NetworkConditionDirection.Outbound ? "发送" : "双向";
                var scope = phase.OpCode.HasValue ? $"操作码 {phase.OpCode}" : "全部协议";
                var time = phase.StartMs == 0 && phase.EndMs == long.MaxValue ? "" : $" · {phase.StartMs} 至 {phase.EndMs} 毫秒";
                EditorGUILayout.LabelField($"{direction} · {scope}{time}", FormatProfile(phase.Profile), EditorStyles.wordWrappedMiniLabel);
            }
        }

        private static string FormatProfile(NetworkConditionProfile profile) =>
            $"延迟 {profile.BaseLatencyMs} 毫秒 · 抖动 {profile.JitterMs} 毫秒 · 丢包 {profile.PacketLossRate:P1} · 乱序 {profile.ReorderRate:P1} · " +
            (profile.BandwidthKbps == 0 ? "不限带宽" : $"{profile.BandwidthKbps} 千比特/秒");

        private static bool ConfirmSwitch(NetworkConditionBinding controller, string title)
        {
            var pending = controller.GetStats().PendingCount;
            return pending == 0 || EditorUtility.DisplayDialog(title,
                $"切换会丢弃当前 {pending} 个待投递包，并重置模拟统计。是否继续？", "继续切换", "取消");
        }

        private void RefreshDecisions(NetworkConditionBinding controller)
        {
            var now = EditorApplication.timeSinceStartup;
            if (Event.current.type == EventType.Layout &&
                (!ReferenceEquals(_decisionMiddleware, controller.Middleware) || now >= _nextDecisionRefresh))
            {
                _decisionMiddleware = controller.Middleware;
                _decisions = controller.SnapshotDecisions();
                _nextDecisionRefresh = now + 0.25d;
            }
        }

        private void DrawDecisions()
        {
            _showDecisions = EditorGUILayout.Foldout(_showDecisions, "最近模拟决策", true);
            if (!_showDecisions) return;
            _dropsOnly = EditorGUILayout.ToggleLeft("仅看丢弃", _dropsOnly);
            EditorGUILayout.LabelField("最多显示最近 12 条匹配决策。计划投递不等于已送达；协议监视器中未必有对应记录。", EditorStyles.wordWrappedMiniLabel);

            var shown = 0;
            for (var index = _decisions.Length - 1; index >= 0 && shown < 12; index--)
            {
                var decision = _decisions[index];
                if (_dropsOnly && !decision.Dropped) continue;
                shown++;
                var direction = decision.Inbound ? "接收" : "发送";
                EditorGUILayout.BeginHorizontal();
                var accent = decision.Dropped ? DropColor : decision.Reordered ? PendingColor : decision.Inbound ? ReceiveColor : SendColor;
                DrawAccentLabel($"{direction} · 操作码 {decision.OpCode} · 序号 {decision.Sequence} · {DescribeDecision(decision)}", accent);
                if (GUILayout.Button("查看协议候选", GUILayout.ExpandWidth(false)))
                    NetworkTrafficMonitorWindow.OpenPacketCandidates(decision.Inbound, decision.OpCode, decision.Sequence);
                EditorGUILayout.EndHorizontal();
            }
            if (shown == 0) EditorGUILayout.LabelField("没有匹配的模拟决策。", EditorStyles.miniLabel);
        }

        private static long PlannedDelay(NetworkConditionDecision decision) => Math.Max(0, decision.DeliverAtMs - decision.ObservedAtMs);

        private static string DescribeDecision(NetworkConditionDecision decision) => decision.DropReason switch
        {
            NetworkConditionDropReason.RandomLoss => "随机丢弃",
            NetworkConditionDropReason.QueueOverflow => "队列已满，丢弃",
            NetworkConditionDropReason.None => $"计划等待 {PlannedDelay(decision)} 毫秒" + (decision.Reordered ? "，触发乱序" : ""),
            _ => "未知丢弃原因"
        };
    }
}
