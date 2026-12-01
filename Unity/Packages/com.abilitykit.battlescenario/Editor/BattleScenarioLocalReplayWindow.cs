#if UNITY_EDITOR
#nullable enable annotations
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 复用同一套播放控件，只读展示草稿演练或测试产物的重演过程和交付检查点。
    /// 播放频率只控制画面，不执行场景命令或状态同步。
    /// </summary>
    internal sealed class BattleScenarioLocalReplayWindow : EditorWindow
    {
        private const double SecondsPerStep = 0.65;
        private const string AcceptanceDirectoryKey = "AbilityKit.BattleScenario.LocalReplay.Directory";
        private static readonly string[] SpeedLabels = { "0.5×", "1×", "2×" };
        private static readonly double[] Speeds = { 0.5, 1, 2 };
        private static readonly Color AuthorityColor = new Color(0.54f, 0.68f, 0.8f);
        private static readonly Color ClientColor = new Color(1f, 0.65f, 0.27f);
        private IReadOnlyList<LocalCorrectionPreview.Frame> _frames = Array.Empty<LocalCorrectionPreview.Frame>();
        private LocalStateSyncReplay? _acceptance;
        private LocalStateSyncReplay.Timeline? _acceptanceTimeline;
        private string[] _deliveryLabels = Array.Empty<string>();
        private string _acceptanceSource = string.Empty;
        private string? _acceptanceLabel;
        private IEnumerator<LocalStateSyncReplay?>? _showcasePreparation;
        private bool _preparationWasPainted;
        private string? _preparationMessage;
        internal bool IsPreparingShowcase => _showcasePreparation != null;
        internal string? ShowcasePreparationMessage => _preparationMessage;
        internal string? ShowcaseHint { get; private set; }
        internal LocalStateSyncReplay? LoadedAcceptance => _acceptance;
        private string? _importError;
        private string _caseId = string.Empty;
        private int _index;
        private int _speedIndex = 1;
        private bool _playing;
        private double _nextStepAt;
        private int _minPosition;
        private int _maxPosition;
        private Vector2 _detailScroll;
        private bool _showActorProjection;
        private bool _attemptedActorProjection;
        private bool _directPreview;
        private bool _hasRecordedActorPose;
        private IActorReplayPreview? _actorProjection;
        private IActorReplayPreview? _authorityActorProjection;
        private bool _attemptedAuthorityProjection;
        private bool _splitProjection;
        private bool _comparePublication;
        private Bounds _recordedBounds;
        private int FrameCount => _acceptanceTimeline?.Frames.Count ?? _frames.Count;
        private double StepInterval
        {
            get
            {
                if (!_directPreview || _acceptanceTimeline == null) return SecondsPerStep / Speeds[_speedIndex];
                var frame = _acceptanceTimeline.Frames[_index];
                if (_acceptance?.DualWorldPoseTrack == true) return 0.45 / Speeds[_speedIndex];
                if (_acceptance is { HasFormalRollbackStages: true, SkillDelivery: { } rollback })
                {
                    if (rollback.FormalFlight)
                        return FlightPreviewHoldSeconds(frame, rollback.DeliveryTick) / Speeds[_speedIndex];
                    if (rollback.FormalSkillMotion)
                        return 0.11 / Speeds[_speedIndex];
                    var hold = frame.Phase switch
                    {
                        LocalStateSyncReplay.FramePhase.BeforePublication => 1.35,
                        _ when frame.Point.DeliveryTick == rollback.DeliveryTick => 1.5,
                        _ when frame.Point.DeliveryTick == rollback.DeliveryTick + 1 ||
                            frame.Point.DeliveryTick == rollback.FirstInputTick => 0.85,
                        _ => 0.14,
                    };
                    return hold / Speeds[_speedIndex];
                }
                var highlight = frame.Phase == LocalStateSyncReplay.FramePhase.BeforePublication ||
                    frame.Point.Steps is { Length: > 0 } || _acceptance?.SkillDelivery?.DeliveryTick == frame.Point.DeliveryTick ||
                    frame.Point.Presentation?.Phase == "rejected" ||
                    (frame.Point.HasUndeliveredAuthorityReference && _index + 1 < FrameCount &&
                        _acceptanceTimeline.Frames[_index + 1].Point.Steps is { Length: > 0 }) ||
                    (FrameCount == 2 && frame.PredictionPose != null);
                return (highlight ? 0.85 : Math.Max(0.04, Math.Min(0.22, 2.2 / FrameCount))) / Speeds[_speedIndex];
            }
        }

        internal static void Open(string caseId, IReadOnlyList<LocalCorrectionPreview.Frame> frames)
        {
            var window = GetWindow<BattleScenarioLocalReplayWindow>();
            window.EndShowcasePreparation();
            window.titleContent = new GUIContent("本地纠偏回放");
            window.minSize = new Vector2(425, 245);
            window._acceptance = null;
            window._acceptanceTimeline = null;
            window._deliveryLabels = Array.Empty<string>();
            window._acceptanceSource = string.Empty;
            window._acceptanceLabel = null;
            window.ShowcaseHint = null;
            window._importError = null;
            window._frames = frames;
            window._directPreview = false;
            window.ResetTimeline(caseId);
            foreach (var frame in frames)
            {
                window.IncludePosition(frame.ViewPosition);
                if (frame.AuthorityPosition is int authority) window.IncludePosition(authority);
            }
            window.StartPlaying();
            window.Show();
        }

        internal static BattleScenarioLocalReplayWindow OpenAcceptance(LocalStateSyncReplay replay, string source,
            string? label = null, bool autoPreview = false, string? showcaseHint = null)
        {
            var window = GetWindow<BattleScenarioLocalReplayWindow>();
            window.SetAcceptance(replay, source, label, autoPreview, showcaseHint);
            window.Show();
            return window;
        }

        /// <summary>
        /// 先打开准备页；只有经 Repaint 后才在更新回调中开始录制，不展示任何中间结果。
        /// </summary>
        internal static BattleScenarioLocalReplayWindow OpenShowcasePreparation(IEnumerable<LocalStateSyncReplay?> recording,
            string label, string? hint)
        {
            var window = GetWindow<BattleScenarioLocalReplayWindow>();
            window.EndShowcasePreparation();
            window.titleContent = new GUIContent("状态同步验收回放");
            window._acceptance = null;
            window._acceptanceTimeline = null;
            window._frames = Array.Empty<LocalCorrectionPreview.Frame>();
            window._deliveryLabels = Array.Empty<string>();
            window._acceptanceLabel = label;
            window._directPreview = false;
            window.ShowcaseHint = hint;
            window.SetPreviewMinSize(showRollback: true);
            window.ResetTimeline(string.Empty);
            window._showcasePreparation = recording.GetEnumerator();
            EditorApplication.projectChanged += window.OnShowcaseProjectChanged;
            window.Show();
            window.Repaint();
            return window;
        }

        internal static LocalStateSyncReplay? SelectAcceptance(out string source, out string? error)
        {
            var directory = SessionState.GetString(AcceptanceDirectoryKey, string.Empty);
            source = string.Empty;
            error = null;
            var path = EditorUtility.OpenFilePanel("导入本项目的状态同步验收回放", directory, "json");
            if (string.IsNullOrEmpty(path)) return null;

            try
            {
                if (new FileInfo(path).Length > 1024 * 1024)
                    throw new InvalidDataException("验收回放超过 1 MiB，请重新导出单个场景变体。");

                var replay = LocalStateSyncReplay.Parse(File.ReadAllText(path));
                source = path;
                SessionState.SetString(AcceptanceDirectoryKey, Path.GetDirectoryName(path) ?? string.Empty);
                return replay;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                error = "验收回放未导入：" + exception.Message;
                return null;
            }
        }

        internal void SetAcceptance(LocalStateSyncReplay replay, string source, string? label = null, bool autoPreview = false,
            string? showcaseHint = null)
        {
            var timeline = replay.BuildPreviewTimeline(autoPreview);
            EndShowcasePreparation();
            var matchingIndex = autoPreview || _acceptanceTimeline == null ? null : timeline.FindMatchingCheckpoint(_acceptanceTimeline, _index);
            titleContent = new GUIContent("状态同步验收回放");
            ShowcaseHint = showcaseHint;
            SetPreviewMinSize(replay.DualWorldPoseTrack || (autoPreview && replay.HasFormalRollbackStages));
            _acceptance = replay;
            _acceptanceTimeline = timeline;
            _acceptanceSource = source;
            _acceptanceLabel = label;
            _importError = null;
            _frames = Array.Empty<LocalCorrectionPreview.Frame>();
            _directPreview = autoPreview;
            _splitProjection = replay.HasFormalRollbackStages || replay.DualWorldPoseTrack;
            _deliveryLabels = new string[replay.Checkpoints.Length];
            ResetTimeline(replay.CaseId);
            for (var index = 0; index < replay.Checkpoints.Length; index++)
            {
                var point = replay.Checkpoints[index];
                var replaySteps = point.ReplayTicks.Length == 0 ? string.Empty : $" · 重演 {point.ReplayTicks.Length} Tick";
                var entry = timeline.Frames[timeline.Deliveries[index].CheckpointFrame].AuthorityDelivery;
                _deliveryLabels[index] = $"{index + 1}. Tick {point.DeliveryTick} · " +
                    (replay.SkillDelivery is { } skill ? DescribeSkillTick(skill, point.DeliveryTick, entry) :
                        point.Presentation is { } sample ? DescribePresentationPhase(sample.Phase) : point.Command + replaySteps);
                IncludePosition(point.Presentation?.Authority?.Z);
                IncludePosition(point.Presentation?.View?.Z);
                IncludePosition(point.PublishedPosition);
                IncludePosition(point.Authority);
                IncludePosition(point.Prediction);
                IncludePosition(point.Commit?.MaterializedPosition);
            }
            var hasBounds = false;
            foreach (var frame in (autoPreview && !replay.HasFormalRollbackStages ? replay.BuildTimeline() : timeline).Frames)
            {
                IncludePosition(frame.Position);
                IncludePosition(frame.FlightAuthority?.Z);
                IncludePosition(frame.FlightPrediction?.Z);
                IncludePoint(ToFlightPosition(frame.FlightAuthority));
                IncludePoint(ToFlightPosition(frame.FlightPrediction));
                IncludePose(frame.RecordedAuthorityPose);
                IncludePose(frame.PredictionPose);
            }

            void IncludePose(LocalStateSyncReplay.ActorPose? pose)
            {
                if (ToUnityPose(pose) is not Pose observed) return;
                IncludePoint(observed.position);
                _hasRecordedActorPose = true;
            }
            Seek(matchingIndex ?? 0);
            _showActorProjection = (autoPreview || replay.DualWorldPoseTrack) && _hasRecordedActorPose;
            if (autoPreview && !EditorApplication.isPlayingOrWillChangePlaymode) StartPlaying();

            void IncludePoint(Vector3? value)
            {
                if (value is not Vector3 point) return;
                if (hasBounds) _recordedBounds.Encapsulate(point);
                else _recordedBounds = new Bounds(point, Vector3.zero);
                hasBounds = true;
            }
        }

        internal bool IsAutoPlayingPreview => _directPreview && _playing;

        private void SetPreviewMode(bool direct)
        {
            var replay = _acceptance!;
            var next = replay.BuildPreviewTimeline(direct);
            var matched = next.FindMatchingCheckpoint(_acceptanceTimeline!, _index) ?? 0;
            _acceptanceTimeline = next;
            _directPreview = direct;
            SetPreviewMinSize(replay.DualWorldPoseTrack || (direct && replay.HasFormalRollbackStages));
            Seek(matched);
            if (!direct) return;
            _showActorProjection = _hasRecordedActorPose;
            if (!replay.HasFormalRollbackStages && !EditorApplication.isPlayingOrWillChangePlaymode) StartPlaying();
        }

        private void ResetTimeline(string caseId)
        {
            CloseActorProjection();
            _hasRecordedActorPose = false;
            _caseId = caseId;
            _index = 0;
            _playing = false;
            _comparePublication = false;
            _detailScroll = Vector2.zero;
            _minPosition = int.MaxValue;
            _maxPosition = int.MinValue;
            Repaint();
        }

        private void SetPreviewMinSize(bool showRollback)
        {
            minSize = showRollback ? new Vector2(570, ShowcaseHint == null ? 490 : 530) : new Vector2(530, 420);
        }

        private void OnEnable() => EditorApplication.update += Tick;

        private void OnDisable()
        {
            EditorApplication.update -= Tick;
            EndShowcasePreparation();
            _playing = false;
            CloseActorProjection();
        }

        private void CloseActorProjection()
        {
            _showActorProjection = false;
            _attemptedActorProjection = false;
            _actorProjection?.Dispose();
            _actorProjection = null;
            _authorityActorProjection?.Dispose();
            _authorityActorProjection = null;
            _attemptedAuthorityProjection = false;
        }

        private void StartPlaying()
        {
            _comparePublication = false;
            if (_index == FrameCount - 1) _index = 0;
            _playing = FrameCount > 1;
            _nextStepAt = EditorApplication.timeSinceStartup + StepInterval;
            Repaint();
        }

        private void Tick()
        {
            if (IsPreparingShowcase)
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                    CancelShowcasePreparation("已停止录制：进入播放模式后请重新打开样例。");
                else if (_preparationWasPainted && !EditorApplication.isUpdating && !EditorApplication.isCompiling)
                    AdvanceShowcasePreparation();
                return;
            }
            if (!_playing) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                _playing = false;
                Repaint();
                return;
            }
            var now = EditorApplication.timeSinceStartup;
            if (now < _nextStepAt) return;
            _index = _acceptanceTimeline is { } timeline && _directPreview && _acceptance?.SkillDelivery?.FormalSkillMotion == true
                ? NextMotionShowcaseIndex(timeline, _index)
                : _index + 1;
            _playing = _index < FrameCount - 1;
            _nextStepAt = now + StepInterval;
            Repaint();
        }

        /// <summary>
        /// 推进一步录制；只在最终结果通过校验后，一次性安装回放并启播。
        /// </summary>
        internal void AdvanceShowcasePreparation()
        {
            var recording = _showcasePreparation;
            if (recording == null) return;
            try
            {
                if (!recording.MoveNext()) throw new InvalidOperationException("录制结束但没有生成完整回放。");
                if (recording.Current is not { } replay) return;
                replay.Validate();
                SetAcceptance(replay, "本地录制 · 正式战斗候选", _acceptanceLabel, autoPreview: true, showcaseHint: ShowcaseHint);
            }
            catch (Exception error)
            {
                _acceptance = null;
                _acceptanceTimeline = null;
                ResetTimeline(string.Empty);
                CancelShowcasePreparation("无法运行本地状态同步样例：" + error.Message);
            }
            finally { Repaint(); }
        }

        private void OnShowcaseProjectChanged() => CancelShowcasePreparation("录制期间资源发生变化，请重新打开样例。");

        internal void CancelShowcasePreparation(string message)
        {
            EndShowcasePreparation();
            _preparationMessage = message;
            Repaint();
        }

        private void EndShowcasePreparation()
        {
            var recording = _showcasePreparation;
            _showcasePreparation = null;
            _preparationWasPainted = false;
            _preparationMessage = null;
            EditorApplication.projectChanged -= OnShowcaseProjectChanged;
            recording?.Dispose();
        }

        /// <summary>
        /// 技能位移的自动预览每 Tick 只停留在最终画面；旧预测仍可手动对照。
        /// </summary>
        internal static int NextPlaybackIndex(LocalStateSyncReplay.Timeline timeline, int current, bool publishedOnly)
        {
            var next = current + 1;
            return publishedOnly && next < timeline.Frames.Count
                ? timeline.Deliveries[timeline.Frames[next].DeliveryIndex].CheckpointFrame
                : next;
        }

        /// <summary>
        /// 自动播放略过长时间静止区间，但保留实际运动、交付和交付后的短观察窗口。
        /// 手动检查不使用这个游标。
        /// </summary>
        internal static int NextMotionShowcaseIndex(LocalStateSyncReplay.Timeline timeline, int current)
        {
            const int postDeliveryPreviewTicks = 8;
            var next = NextPlaybackIndex(timeline, current, publishedOnly: true);
            var frames = timeline.Frames;
            if (next >= frames.Count || frames[current].AuthorityDelivery != null || frames[next].AuthorityDelivery != null ||
                frames[current].PredictionPose is not { } prediction || frames[current].RecordedAuthorityPose is not { } authority)
                return next;

            var nextTick = frames[next].Point.DeliveryTick;
            foreach (var delivery in timeline.AuthorityDeliveries)
                if (nextTick > delivery.DeliveryTick && nextTick - delivery.DeliveryTick <= postDeliveryPreviewTicks)
                    return next;

            var lastStationary = current;
            for (var cursor = next; cursor < frames.Count; cursor = NextPlaybackIndex(timeline, cursor, publishedOnly: true))
            {
                var frame = frames[cursor];
                if (frame.AuthorityDelivery != null || frame.Point.Generation != frames[current].Point.Generation ||
                    frame.AuthorityProjectionTick != frames[current].AuthorityProjectionTick ||
                    frame.PredictionPose?.Matches(prediction) != true || frame.RecordedAuthorityPose?.Matches(authority) != true)
                    break;
                lastStationary = cursor;
            }
            return frames[lastStationary].Point.DeliveryTick - frames[current].Point.DeliveryTick > 32 ? lastStationary : next;
        }

        private void OnGUI()
        {
            if (IsPreparingShowcase || _preparationMessage != null)
            {
                EditorGUILayout.LabelField(_acceptanceLabel ?? "本地样例", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(_preparationMessage ?? "正在录制正式战斗候选。录制完成后将自动播放权威与预测轨道。",
                    MessageType.Info);
                if (IsPreparingShowcase)
                {
                    if (Event.current.type == EventType.Repaint) _preparationWasPainted = true;
                    if (GUILayout.Button("取消录制")) CancelShowcasePreparation("已取消录制，可从样例菜单重新打开。");
                }
                return;
            }
            if (_acceptance is { } replay)
            {
                DrawAcceptanceHeader(replay);
                if (_directPreview && _acceptanceTimeline is { } preview)
                {
                    DrawDirectPreview(preview);
                    return;
                }
                if (GUILayout.Button("直接预览", EditorStyles.miniButton))
                {
                    SetPreviewMode(true);
                    return;
                }
                if (!string.IsNullOrWhiteSpace(replay.PositionLabel))
                    EditorGUILayout.LabelField("坐标刻度", replay.PositionLabel);
                EditorGUILayout.HelpBox(replay.SkillDelivery?.Fallback != null
                    ? "离线施法降级录制。最终只采用已提交的权威截面；旧预测仅用于对照，不代表当前状态。"
                    : replay.SkillDelivery != null
                    ? "逐 Tick 检查会展示恢复和重演的诊断样本；这些中间状态不会发布到客户端画面。回放不会执行技能或修改草稿。"
                    : replay.HasPresentationTrack
                    ? "仅验收离线表现对账。权威轨道是独立逻辑世界观测，不代表本地已收到确认；不演示逻辑实体回滚。"
                    : replay.HasStepPositions
                    ? "播放本地测试记录的实际步进和检查点。重演位置只是候选值，最终预测以交付检查点为准。"
                    : "旧版产物只有交付检查点。重新导出后可单步查看重演位置。", MessageType.Info);
            }
            else
            {
                EditorGUILayout.LabelField("本地移动纠偏演练", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("回放的是草稿生成的固定步骤；不运行游戏或真实同步。修改草稿后需重新生成。", MessageType.Info);
            }
            if (FrameCount == 0) return;

            if (_acceptanceTimeline is { } timeline)
            {
                DrawDeliveryNavigation(timeline);
                if (_acceptance is { HasFormalRollbackStages: true, SkillDelivery: { } skill })
                    DrawRollbackNavigation(timeline, skill);
            }
            else
                EditorGUILayout.LabelField("用例", _caseId);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("回到起点")) Seek(0);
                using (new EditorGUI.DisabledScope(_index == 0))
                    if (GUILayout.Button("上一步")) Seek(_index - 1);
                using (new EditorGUI.DisabledScope(FrameCount <= 1 || EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button(_playing ? "暂停" : "播放"))
                    {
                        if (_playing) _playing = false;
                        else StartPlaying();
                    }
                using (new EditorGUI.DisabledScope(_index == FrameCount - 1))
                    if (GUILayout.Button("下一步")) Seek(_index + 1);

                var speedIndex = EditorGUILayout.Popup(_speedIndex, SpeedLabels, GUILayout.Width(60));
                if (speedIndex != _speedIndex)
                {
                    _speedIndex = speedIndex;
                    _nextStepAt = EditorApplication.timeSinceStartup + StepInterval;
                }
            }

            var target = EditorGUILayout.IntSlider("回放步骤", _index + 1, 1, FrameCount) - 1;
            if (target != _index) Seek(target);
            if (_acceptanceTimeline is { } current)
            {
                var recordedFrame = current.Frames[_index];
                if (_acceptance?.DualWorldPoseTrack == true) DrawDualWorldPoseTrack(recordedFrame);
                else
                {
                    DrawActorProjection(recordedFrame);
                    DrawAcceptanceFrame(recordedFrame);
                }
                return;
            }
            var frame = _frames[_index];
            EditorGUILayout.LabelField(Label(frame.Stage), $"虚拟 Tick {frame.AtTick} · 模拟 Tick {frame.SimulationTick}");
            if (frame.PreviousAnchorPosition is int predictedAnchor && frame.AuthorityPosition is int authority)
                EditorGUILayout.LabelField("锚点对照", $"原预测 {predictedAnchor} · 权威 {authority}");
            DrawLane("画面位置", frame.ViewPosition, new Color(0.30f, 0.65f, 1f));
            DrawLane("权威锚点", frame.AuthorityPosition, new Color(1f, 0.66f, 0.26f), "未交付");
        }

        private void DrawDirectPreview(LocalStateSyncReplay.Timeline timeline)
        {
            var rollback = _acceptance is { HasFormalRollbackStages: true } ? _acceptance.SkillDelivery : null;
            var comparisonTick = timeline.Frames[_index].AuthorityDelivery?.DeliveryTick ?? rollback?.DeliveryTick;
            var comparison = _hasRecordedActorPose && rollback != null && comparisonTick is int tick
                ? timeline.GetPublicationPair(tick) : null;
            if (ShowcaseHint != null)
                EditorGUILayout.HelpBox("观察点：" + ShowcaseHint, MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (GUILayout.Button("重播")) { Seek(0); StartPlaying(); }
                    if (GUILayout.Button(_playing ? "暂停" : "播放"))
                    {
                        if (_playing) _playing = false;
                        else StartPlaying();
                    }
                }
                GUILayout.FlexibleSpace();
                if (rollback != null)
                {
                    var speed = EditorGUILayout.Popup(_speedIndex, SpeedLabels, GUILayout.Width(55));
                    if (speed != _speedIndex)
                    {
                        _speedIndex = speed;
                        _nextStepAt = EditorApplication.timeSinceStartup + StepInterval;
                    }
                    using (new EditorGUI.DisabledScope(_comparePublication || rollback.FormalSkillMotion))
                        if (_hasRecordedActorPose && GUILayout.Button(_splitProjection ? "切换叠加" : "切换并排"))
                            _splitProjection = !_splitProjection;
                    if (comparison.HasValue && GUILayout.Button(new GUIContent(_comparePublication ? "返回回放" : "交付前后",
                        "并排比较同一 Tick 的旧预测与已发布预测；这不是权威对照。")))
                    {
                        _comparePublication = !_comparePublication;
                        _playing = false;
                    }
                }
                if (GUILayout.Button("逐 Tick 检查")) { SetPreviewMode(false); return; }
            }

            if (rollback != null) DrawRollbackNavigation(timeline, rollback);
            if (rollback != null && !_comparePublication) DrawRollbackScrubber();
            var frame = timeline.Frames[_index];
            if (_acceptance?.DualWorldPoseTrack == true)
            {
                DrawDualWorldPoseTrack(frame);
                return;
            }
            if (frame.Point.Presentation is { } sample)
            {
                DrawProjectileLanes(frame.Point.DeliveryTick, sample);
                return;
            }
            if (rollback != null)
            {
                if (_comparePublication && comparison is { } pair)
                {
                    EditorGUILayout.LabelField($"同 Tick {pair.Published.Point.DeliveryTick} · 客户端交付前后", EditorStyles.boldLabel);
                    EditorGUILayout.LabelField("左侧：交付前的旧预测。右侧：追平后发布的预测。两侧都不是权威轨。", EditorStyles.wordWrappedLabel);
                    if (rollback.FormalSkillMotion)
                        EditorGUILayout.LabelField($"旧预测 {DescribeMotionPose(pair.Before.PredictionPose)} → 发布 {DescribeMotionPose(pair.Published.PredictionPose)}");
                    if (!DrawActorProjection(pair.Published, pair.Before))
                    {
                        if (rollback.FormalFlight)
                            EditorGUILayout.LabelField($"旧预测：{DescribeFlight(pair.Before.FlightPrediction)}   →   发布后：{DescribeFlight(pair.Published.FlightPrediction)}");
                        if (!rollback.FormalSkillMotion) DrawAcceptanceFrame(pair.Published);
                    }
                    return;
                }
                var (title, detail) = DescribeRollbackFrame(frame, rollback);
                EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                EditorGUILayout.LabelField(detail, EditorStyles.wordWrappedLabel);
                DrawRollbackTickRail(timeline, frame, rollback);
                if (!DrawActorProjection(frame)) DrawAcceptanceFrame(frame);
                return;
            }
            var correction = _acceptance?.SkillDelivery is { Fallback: null, Steps: { Length: > 0 } } skill &&
                skill.DeliveryTick == frame.Point.DeliveryTick || frame.Point.Steps is { Length: > 0 };
            var matchingLanding = _index > 0 && frame.Point.Reconciliation == "AuthoritativeOnly" &&
                !frame.Point.PredictionWaiting && frame.AuthorityProjectionPose is { } authority &&
                timeline.Frames[_index - 1].PredictionPose is { } prior &&
                timeline.Frames[_index - 1].Point.DeliveryTick == frame.Point.AppliedTick && authority.Matches(prior);
            var stage = frame.Phase == LocalStateSyncReplay.FramePhase.BeforePublication ? "纠偏前 · 旧预测" :
                correction ? "追平完成 · 新预测已发布" : matchingLanding ? "权威落点吻合 · 无需重演" :
                frame.Point.HasUndeliveredAuthorityReference ? "双世界对照 · 快照未交付" :
                frame.AuthorityProjectionPose == null && frame.PredictionPose != null ? "本地先显示预测" : "本地预览";
            EditorGUILayout.LabelField(stage, $"Tick {frame.Point.DeliveryTick}");
            if (_acceptance?.HasStepPositions == true)
                EditorGUILayout.LabelField(frame.Point.Command, EditorStyles.wordWrappedLabel);
            var rendered = DrawActorProjection(frame);
            if (!rendered) DrawAcceptanceFrame(frame);
        }

        private void DrawRollbackScrubber()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(_index <= 0))
                    if (GUILayout.Button(new GUIContent("◀", "上一条录制画面"), EditorStyles.miniButton, GUILayout.Width(25))) Seek(_index - 1);
                var target = Mathf.Clamp(EditorGUILayout.IntSlider(new GUIContent("画面", "按录制顺序检查；同一交付 Tick 可包含多个回滚阶段。"),
                    _index + 1, 1, FrameCount), 1, FrameCount) - 1;
                if (target != _index) Seek(target);
                using (new EditorGUI.DisabledScope(_index >= FrameCount - 1))
                    if (GUILayout.Button(new GUIContent("▶", "下一条录制画面"), EditorStyles.miniButton, GUILayout.Width(25))) Seek(_index + 1);
                GUILayout.Label($"/ {FrameCount}", EditorStyles.miniLabel, GUILayout.Width(38));
            }
        }

        private static void DrawRollbackTickRail(LocalStateSyncReplay.Timeline timeline, LocalStateSyncReplay.Frame frame,
            LocalStateSyncReplay.SkillDeliveryObservation skill)
        {
            var first = timeline.Frames[0].Point.DeliveryTick;
            var last = timeline.Frames[timeline.Frames.Count - 1].Point.DeliveryTick;
            var lead = frame.PredictionProjectionTick - frame.AuthorityProjectionTick;
            var relation = lead > 0 ? $"预测领先 {lead} Tick" : "预测未领先";
            EditorGUILayout.LabelField($"权威 Tick {frame.AuthorityProjectionTick}  ·  预测 Tick {frame.PredictionProjectionTick}  ·  {relation}",
                EditorStyles.miniLabel);
            var rect = GUILayoutUtility.GetRect(1f, 24f, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint) return;

            var rail = new Rect(rect.x + 7f, rect.y + 6f, Mathf.Max(1f, rect.width - 14f), 13f);
            float At(int tick) => rail.x + rail.width * Mathf.InverseLerp(first, last, tick);
            var baseline = At(skill.AnchorTick);
            var target = At(skill.DeliveryTick);
            EditorGUI.DrawRect(new Rect(baseline, rail.y - 3f, target - baseline, rail.height + 6f), new Color(0.45f, 0.48f, 0.52f, 0.25f));
            DrawTick(frame.AuthorityProjectionTick, rail.y, AuthorityColor);
            DrawTick(frame.PredictionProjectionTick, rail.yMax - 2f, ClientColor);

            void DrawTick(int tick, float y, Color color)
            {
                EditorGUI.DrawRect(new Rect(rail.x, y, rail.width, 1f), new Color(0.5f, 0.5f, 0.5f, 0.45f));
                EditorGUI.DrawRect(new Rect(At(tick) - 3f, y - 3f, 6f, 7f), color);
            }
        }

        private void DrawRollbackNavigation(LocalStateSyncReplay.Timeline timeline, LocalStateSyncReplay.SkillDeliveryObservation skill)
        {
            var firstTick = timeline.Frames[0].Point.DeliveryTick;
            var current = timeline.Frames[_index];
            var deliveryTick = current.AuthorityDelivery?.DeliveryTick ?? skill.DeliveryTick;
            var deliveryIndex = deliveryTick - firstTick;
            var delivery = timeline.Deliveries[deliveryIndex];
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawPhase("先预测", timeline.Deliveries[skill.FirstInputTick - firstTick].CheckpointFrame,
                    current.Point.DeliveryTick < skill.DeliveryTick ||
                    current.Point.DeliveryTick == skill.DeliveryTick && current.Phase == LocalStateSyncReplay.FramePhase.BeforePublication);
                DrawStage("纠偏前", LocalStateSyncReplay.FramePhase.BeforePublication);
                if (!_directPreview)
                {
                    DrawStage("同 Tick 对照", LocalStateSyncReplay.FramePhase.Compare);
                    DrawStage("恢复", LocalStateSyncReplay.FramePhase.Anchor);
                    DrawStage("重演", LocalStateSyncReplay.FramePhase.ReplayTick);
                }
                DrawStage("追平后", LocalStateSyncReplay.FramePhase.Checkpoint);
                if (deliveryIndex + 1 < timeline.Deliveries.Count)
                    DrawPhase("继续推进", timeline.Deliveries[deliveryIndex + 1].CheckpointFrame, current.DeliveryIndex > deliveryIndex);
            }
            if (timeline.AuthorityDeliveries.Count > 1)
            {
                using var row = new EditorGUILayout.HorizontalScope();
                EditorGUILayout.LabelField("权威交付", GUILayout.Width(64));
                for (var ordinal = 0; ordinal < timeline.AuthorityDeliveries.Count; ordinal++)
                {
                    var entry = timeline.AuthorityDeliveries[ordinal];
                    var index = entry.DeliveryTick - firstTick;
                    DrawPhase($"第 {ordinal + 1} 次 · {entry.DeliveryTick}", timeline.Deliveries[index].FirstFrame,
                        current.DeliveryIndex == index);
                }
            }

            void DrawStage(string label, LocalStateSyncReplay.FramePhase phase)
            {
                for (var index = delivery.FirstFrame; index <= delivery.CheckpointFrame; index++)
                    if (timeline.Frames[index].Phase == phase)
                    {
                        DrawPhase(label, index, current.DeliveryIndex == deliveryIndex && current.Phase == phase);
                        break;
                    }
            }

            void DrawPhase(string label, int index, bool active)
            {
                if (GUILayout.Button(active && !_comparePublication ? $"● {label}" : label, EditorStyles.miniButton)) Seek(index);
            }
        }

        /// <summary>
        /// 弹体预览保持固定节奏；交付 Tick 的前后两个样本共用一个 Tick 的播放时长。
        /// </summary>
        internal static double FlightPreviewHoldSeconds(LocalStateSyncReplay.Frame frame, int deliveryTick) =>
            frame.Point.DeliveryTick == deliveryTick ? 0.09 : 0.18;

        private static (string Title, string Detail) DescribeRollbackFrame(LocalStateSyncReplay.Frame frame,
            LocalStateSyncReplay.SkillDeliveryObservation skill)
        {
            var tick = frame.Point.DeliveryTick;
            var entry = frame.AuthorityDelivery;
            var anchorTick = entry?.AnchorTick ?? skill.AnchorTick;
            if (frame.Phase == LocalStateSyncReplay.FramePhase.Checkpoint && tick == skill.DeliveryTick && skill.FormalFlight)
            {
                var prior = frame.Point.Skill?.OldPrediction.Flight;
                var published = frame.FlightPrediction;
                if (prior != null && published == null && frame.FlightAuthority == null)
                    return ($"误生弹体已撤销 · Tick {tick}", "权威没有该弹体；追平后的预测也不再显示它。");
                if (prior == null && frame.FlightAuthority != null && published != null)
                    return ($"在途弹体已恢复 · Tick {tick}", "右轨在追平后的位置恢复弹体，不从发射点重播。");
                if (prior != null && published != null)
                {
                    if (prior.Matches(published))
                        return ($"预测吻合 · Tick {tick}", "左轨收到权威弹体；右轨保持当前样本并继续飞行。");
                    if (prior.ActorId == published.ActorId && prior.EntityVersion == published.EntityVersion &&
                        prior.ProjectileId == published.ProjectileId &&
                        (prior.X != published.X || prior.Y != published.Y || prior.Z != published.Z))
                        return ($"位置已纠正 · Tick {tick}", "右轨直接从追平后的位置继续飞行，不显示中间回退。");
                }
            }
            return frame.Phase switch
            {
                LocalStateSyncReplay.FramePhase.BeforePublication => ($"旧预测 · Tick {tick}",
                    $"纠偏前的客户端画面；权威投影仍停在 Tick {frame.AuthorityProjectionTick}。"),
                LocalStateSyncReplay.FramePhase.Compare => ($"同 Tick 对照 · Tick {anchorTick}",
                    $"Tick {tick} 收到迟到截面。将截面与同一 Tick 的历史预测对照：" +
                    (frame.SkillReference!.Skill!.Authority.Matches(frame.SkillReference.Skill.OldPrediction) ? "录制状态一致。" : "录制状态不同。")),
                LocalStateSyncReplay.FramePhase.Anchor => ($"恢复权威基线 · Tick {tick} → {anchorTick}",
                    "候选从提交的截面起步；此处展示恢复结果，还没有切换客户端画面。"),
                LocalStateSyncReplay.FramePhase.ReplayTick => ($"重演候选 · Tick {frame.PredictionProjectionTick} / {tick}",
                    GetReplayedInput(frame, skill) is long sequence
                        ? $"在原 Tick 重演待确认输入 #{sequence}；候选尚未发布。"
                        : $"推进候选世界；权威保持在 Tick {frame.AuthorityProjectionTick}，候选尚未发布。"),
                _ when entry != null && frame.Point.Skill!.OldPrediction.Matches(frame.Point.Skill.Published) =>
                    ($"预测连续 · Tick {tick}", $"左轨已提交 Tick {anchorTick}；右轨在同一 Tick 接续，观测未变。"),
                _ when entry != null => ($"纠正后发布 · Tick {tick}",
                    "右轨直接显示当前 Tick 的发布结果，不倒回左轨的权威锚点。"),
                _ when tick > skill.DeliveryTick => ($"继续推进 · Tick {tick}",
                    $"从已发布的候选继续预测；权威投影读取最近一次提交（Tick {frame.AuthorityProjectionTick}）。"),
                _ => ($"本地预测 · Tick {tick}", "权威截面尚未交付；客户端照常驱动本地战斗世界。"),
            };
        }

        private void DrawDualWorldPoseTrack(LocalStateSyncReplay.Frame frame)
        {
            EditorGUILayout.LabelField(frame.Point.Command, EditorStyles.boldLabel);
            if (DrawActorProjection(frame)) return;
            EditorGUILayout.LabelField($"权威参考 · Tick {frame.Point.DeliveryTick}：{DescribeMotionPose(frame.RecordedAuthorityPose)}");
            EditorGUILayout.LabelField($"客户端已提交 · Tick {frame.Point.AppliedTick}");
            EditorGUILayout.LabelField(frame.PredictionPose == null ? "未发布预测 · 只看权威参考" :
                $"已发布预测 · Tick {frame.PredictionProjectionTick}：{DescribeMotionPose(frame.PredictionPose)}");
        }

        private bool DrawActorProjection(LocalStateSyncReplay.Frame frame, LocalStateSyncReplay.Frame? beforePublication = null)
        {
            if (!_hasRecordedActorPose || _acceptance?.ActorModelId is not int modelId ||
                BattleScenarioEditorIntegration.CreateActorReplayPreview is not { } createPreview) return false;

            var show = _directPreview || EditorGUILayout.ToggleLeft("3D 双投影对照", _showActorProjection);
            if (!show)
            {
                if (_showActorProjection) CloseActorProjection();
                return false;
            }

            _showActorProjection = true;
            if (!_attemptedActorProjection)
            {
                _attemptedActorProjection = true;
                try { _actorProjection = createPreview(modelId); }
                catch (Exception error) { Debug.LogWarning($"[BattleScenario] 3D 演员投影初始化失败：{error.Message}"); }
            }

            if (_actorProjection == null)
            {
                EditorGUILayout.HelpBox("未找到录制对应的模型资源；仍可查看位置和 Tick。", MessageType.Info);
                return false;
            }

            var needsPair = _acceptance?.DualWorldPoseTrack == true ||
                (_directPreview && (_splitProjection || beforePublication.HasValue || _acceptance?.SkillDelivery?.FormalSkillMotion == true));
            if (needsPair && !_attemptedAuthorityProjection)
            {
                _attemptedAuthorityProjection = true;
                try { _authorityActorProjection = createPreview(modelId); }
                catch (Exception error) { Debug.LogWarning($"[BattleScenario] 权威并排投影初始化失败：{error.Message}"); }
            }
            if (needsPair && _authorityActorProjection is { } authorityPreview)
            {
                DrawSplitProjection(authorityPreview, _actorProjection, _acceptance!, frame, beforePublication);
                return true;
            }
            if (_acceptance?.DualWorldPoseTrack == true)
            {
                EditorGUILayout.HelpBox("未能创建第二个模型投影；以下仍分别显示两条录制轨。", MessageType.Info);
                return false;
            }
            if (beforePublication.HasValue) return false;

            var authority = ToUnityPose(frame.AuthorityProjectionPose);
            var prediction = ToUnityPose(frame.PredictionPose);
            var overlapping = frame.SharesAnchorPose || (authority is Pose authorityPose && prediction is Pose predictionPose &&
                (authorityPose.position - predictionPose.position).sqrMagnitude < 0.000001f);
            var predictionLabel = DescribePredictionTrack(frame, _acceptance?.SkillDelivery);
            var authorityLabel = frame.Point.HasUndeliveredAuthorityReference ? "参考，未交付" : $"已提交 Tick {frame.AuthorityProjectionTick}";
            EditorGUILayout.LabelField(overlapping ? "角色位置重合 · 仅绘制原色角色" :
                $"权威（深灰）：{(authority.HasValue ? authorityLabel : "无样本")}   {predictionLabel}（原色）：{(prediction.HasValue ? "有样本" : "无样本")}");
            if (_acceptance?.SkillDelivery?.PreviewCastSkillId != null)
                EditorGUILayout.LabelField(frame.PredictionCastElapsedMs is int elapsed
                    ? $"{predictionLabel} · 施法前摇 {elapsed} ms"
                    : "当前轨道无进行中的施法 · 未播放发射或命中");
            if (_acceptance?.SkillDelivery?.PreviewFlightTemplateId != null)
            {
                var authorityFlightLabel = frame.FlightAuthority == null ? "无弹体" :
                    FlightPositionsOverlap(frame) ? "与预测重合" : "飞行中";
                EditorGUILayout.LabelField($"权威（弱化） Tick {frame.AuthorityProjectionTick}：{authorityFlightLabel}　|　" +
                    $"{predictionLabel}（原色） Tick {frame.PredictionProjectionTick}：{(frame.FlightPrediction == null ? "无弹体" : "飞行中")}");
            }
            var rect = GUILayoutUtility.GetRect(100f, _directPreview ? 285f : 188f,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(_directPreview));
            if (Event.current.type == EventType.Repaint)
            {
                if (_actorProjection is IFlightReplayPreview flight && _acceptance is { } replay)
                    ApplyFlightProjection(flight, frame, replay.SkillDelivery?.PreviewFlightTemplateId, replay.TickRate);
                ApplyCastProjection(_actorProjection, frame, _acceptance?.SkillDelivery);
                _actorProjection.Draw(rect, _recordedBounds, overlapping ? null : authority, prediction);
            }
            return true;
        }

        private static string DescribePredictionTrack(LocalStateSyncReplay.Frame frame, LocalStateSyncReplay.SkillDeliveryObservation? skill) =>
            frame.Phase switch
            {
                LocalStateSyncReplay.FramePhase.Compare => "同 Tick 历史预测",
                LocalStateSyncReplay.FramePhase.BeforePublication => "旧预测",
                LocalStateSyncReplay.FramePhase.Anchor or LocalStateSyncReplay.FramePhase.ReplayTick => "候选 · 未发布",
                _ when skill != null && frame.Point.DeliveryTick < skill.DeliveryTick => "本地预测",
                _ => "已发布预测",
            };

        private void DrawSplitProjection(IActorReplayPreview leftPreview, IActorReplayPreview rightPreview,
            LocalStateSyncReplay replay, LocalStateSyncReplay.Frame frame, LocalStateSyncReplay.Frame? beforePublication)
        {
            var skill = replay.SkillDelivery;
            var sight = GUILayoutUtility.GetRect(100f, 224f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (Event.current.type != EventType.Repaint) return;

            const float gap = 6f, header = 39f;
            var width = (sight.width - gap) / 2f;
            var left = new Rect(sight.x, sight.y + header, width, sight.height - header);
            var right = new Rect(left.xMax + gap, left.y, left.width, left.height);
            var predictionTitle = replay.DualWorldPoseTrack && frame.PredictionPose == null ? "未发布预测" :
                $"{DescribePredictionTrack(frame, skill)}  ·  Tick {frame.PredictionProjectionTick}";
            DrawHeader(right, predictionTitle,
                replay.DualWorldPoseTrack && frame.PredictionPose == null ? "方向观测超期 · 只看权威" : ClientDetail(frame), ClientColor);
            if (beforePublication is { } before)
            {
                DrawHeader(left, $"旧预测  ·  Tick {before.PredictionProjectionTick}", ClientDetail(before), ClientColor);
                DrawPublicationComparison(leftPreview, rightPreview, left, right, _recordedBounds, replay, before, frame);
            }
            else
            {
                if (replay.DualWorldPoseTrack)
                    DrawHeader(left, $"权威参考 · Tick {frame.Point.DeliveryTick}",
                        $"客户端已提交：Tick {frame.Point.AppliedTick}", AuthorityColor);
                else
                    DrawHeader(left, $"已提交权威  ·  Tick {frame.AuthorityProjectionTick}",
                        skill?.FormalFlight == true ? DescribeFlight(frame.FlightAuthority) :
                        skill?.FormalSkillMotion == true ? DescribeMotionPose(frame.RecordedAuthorityPose) : "仅显示已提交姿态", AuthorityColor);
                DrawSplitTracks(leftPreview, rightPreview, left, right, _recordedBounds, replay, frame);
            }
            string ClientDetail(LocalStateSyncReplay.Frame sample) => skill?.FormalFlight == true ? DescribeFlight(sample.FlightPrediction) :
                skill?.FormalSkillMotion == true || replay.DualWorldPoseTrack ? DescribeMotionPose(sample.PredictionPose) :
                sample.PredictionCastElapsedMs is int elapsed ? $"施法前摇 {elapsed} ms" : "无进行中的前摇";

            void DrawHeader(Rect pane, string title, string detail, Color color)
            {
                EditorGUI.DrawRect(new Rect(pane.x, sight.y, pane.width, 2f), color);
                GUI.Label(new Rect(pane.x + 5f, sight.y + 4f, pane.width - 10f, 18f), title, EditorStyles.boldLabel);
                GUI.Label(new Rect(pane.x + 5f, sight.y + 21f, pane.width - 10f, 16f), detail, EditorStyles.miniLabel);
            }
        }

        private static string DescribeFlight(LocalStateSyncReplay.FlightSample? flight) => flight == null ? "无弹体" : "弹体在途";

        private static string DescribeMotionPose(LocalStateSyncReplay.ActorPose? pose) => ToUnityPose(pose) is Pose observed
            ? $"X {observed.position.x:0.00} / Z {observed.position.z:0.00} · 朝向 {observed.rotation.eulerAngles.y:0.#}°"
            : "无姿态样本";

        /// <summary>
        /// 独立绘制两条轨道，使同位置的录制样本也能比较。两台预览相机使用同一录制范围。
        /// </summary>
        internal static void DrawSplitTracks(IActorReplayPreview authority, IActorReplayPreview client,
            Rect authorityRect, Rect clientRect, Bounds recordedBounds, LocalStateSyncReplay replay, LocalStateSyncReplay.Frame frame)
        {
            var skill = replay.SkillDelivery;
            if (authority is IFlightReplayPreview authorityFlight)
                ApplyFlightProjection(authorityFlight, frame, skill?.PreviewFlightTemplateId, replay.TickRate, FlightTrack.Authority);
            authority.Draw(authorityRect, recordedBounds, ToUnityPose(frame.RecordedAuthorityPose), null);
            DrawClientTrack(client, clientRect, recordedBounds, replay, frame);
        }

        /// <summary>
        /// 比较同 Tick 的两份客户端录制。两侧均按预测轨取样，不能借用权威弹体或姿态。
        /// </summary>
        internal static void DrawPublicationComparison(IActorReplayPreview beforePreview, IActorReplayPreview publishedPreview,
            Rect beforeRect, Rect publishedRect, Bounds recordedBounds, LocalStateSyncReplay replay,
            LocalStateSyncReplay.Frame before, LocalStateSyncReplay.Frame published)
        {
            DrawClientTrack(beforePreview, beforeRect, recordedBounds, replay, before);
            DrawClientTrack(publishedPreview, publishedRect, recordedBounds, replay, published);
        }

        private static void DrawClientTrack(IActorReplayPreview client, Rect clientRect, Bounds recordedBounds,
            LocalStateSyncReplay replay, LocalStateSyncReplay.Frame frame)
        {
            var skill = replay.SkillDelivery;
            if (client is IFlightReplayPreview clientFlight)
                ApplyFlightProjection(clientFlight, frame, skill?.PreviewFlightTemplateId, replay.TickRate, FlightTrack.Client);
            ApplyCastProjection(client, frame, skill);
            client.Draw(clientRect, recordedBounds, null, ToUnityPose(frame.PredictionPose));
        }

        private static void ApplyCastProjection(IActorReplayPreview preview, LocalStateSyncReplay.Frame frame,
            LocalStateSyncReplay.SkillDeliveryObservation? skill)
        {
            if (skill?.PreviewCastSkillId is not int skillId) return;
            if (preview is ICastActionReplayPreview action && skill.PreviewCastingPath is { } path)
                action.SetPredictedCast(skillId, frame.PredictionCastElapsedMs, path);
            else if (preview is ICastReplayPreview cast)
                cast.SetPredictedCast(skillId, frame.PredictionCastElapsedMs);
        }

        internal enum FlightTrack { Overlay, Authority, Client }

        private static Vector3? ToFlightPosition(LocalStateSyncReplay.FlightSample? sample) => sample == null ? null :
            new Vector3(sample.X, sample.Y, sample.Z) * 0.001f;

        internal static void ApplyFlightProjection(IFlightReplayPreview preview, LocalStateSyncReplay.Frame frame,
            int? templateId, int tickRate, FlightTrack track = FlightTrack.Overlay)
        {
            var authority = track == FlightTrack.Client ? null : frame.FlightAuthority;
            var prediction = track == FlightTrack.Authority ? null : frame.FlightPrediction;
            var overlapping = track == FlightTrack.Overlay && FlightPositionsOverlap(frame);
            var hasAuthorityEffect = false;
            var hasPredictionEffect = false;
            if (preview is IFlightEffectReplayPreview effect)
            {
                var predictionPose = templateId.HasValue ? ToFlightEffectPose(prediction) : null;
                hasPredictionEffect = effect.SetPredictedFlightEffect(templateId ?? 0, predictionPose,
                    FlightEffectAgeSeconds(prediction, tickRate));
                if (preview is IDualFlightEffectReplayPreview dual)
                {
                    var authorityPose = templateId.HasValue && !overlapping ? ToFlightEffectPose(authority) : null;
                    hasAuthorityEffect = dual.SetAuthorityFlightEffect(templateId ?? 0, authorityPose,
                        FlightEffectAgeSeconds(authority, tickRate));
                    if (overlapping && hasPredictionEffect) authority = null;
                }
            }
            preview.SetFlightPositions(hasAuthorityEffect ? null : ToFlightPosition(authority),
                hasPredictionEffect ? null : ToFlightPosition(prediction));
        }

        private static bool FlightPositionsOverlap(LocalStateSyncReplay.Frame frame) =>
            frame.FlightAuthority is { } authority && frame.FlightPrediction is { } prediction &&
            authority.X == prediction.X && authority.Y == prediction.Y && authority.Z == prediction.Z;

        private static Pose? ToFlightEffectPose(LocalStateSyncReplay.FlightSample? sample) =>
            sample?.PreviewYawMilliradians is int yaw && sample.PreviewAgeTicks.HasValue && ToFlightPosition(sample) is Vector3 position
                ? new Pose(position, Quaternion.Euler(0f, yaw * (Mathf.Rad2Deg / 1000f), 0f)) : null;

        private static float FlightEffectAgeSeconds(LocalStateSyncReplay.FlightSample? sample, int tickRate) =>
            tickRate > 0 ? (float)(sample?.PreviewAgeTicks ?? 0) / tickRate : 0f;

        private static Pose? ToUnityPose(LocalStateSyncReplay.ActorPose? pose) => pose == null ? null :
            new Pose(new Vector3(pose.X, pose.Y, pose.Z), new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw));

        private void DrawAcceptanceHeader(LocalStateSyncReplay replay)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent(_acceptanceLabel ?? _caseId, _caseId), EditorStyles.boldLabel);
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button(new GUIContent("切换回放…", "同一用例会定位到当前交付的检查点"), GUILayout.Width(92)))
                    {
                        _playing = false;
                        var selected = SelectAcceptance(out var source, out var error);
                        _importError = error;
                        if (selected != null)
                        {
                            SetAcceptance(selected, source);
                            GUIUtility.ExitGUI();
                        }
                    }
            }
            EditorGUILayout.LabelField($"变体：{replay.Variant} · {replay.TickRate} Tick/s");
            EditorGUILayout.LabelField(new GUIContent(Path.GetFileName(_acceptanceSource), _acceptanceSource), EditorStyles.miniLabel);
            if (_importError != null)
                EditorGUILayout.HelpBox(_importError, MessageType.Warning);
        }

        private void DrawDeliveryNavigation(LocalStateSyncReplay.Timeline timeline)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var presentation = _acceptance?.HasPresentationTrack == true;
                var skill = _acceptance?.SkillDelivery;
                EditorGUILayout.LabelField(presentation || skill != null ? "跳到 Tick" : "跳到交付", GUILayout.Width(64));
                var deliveryIndex = timeline.Frames[_index].DeliveryIndex;
                var selected = EditorGUILayout.Popup(deliveryIndex, _deliveryLabels, GUILayout.ExpandWidth(true));
                var delivery = timeline.Deliveries[selected];
                if (selected != deliveryIndex)
                    Seek(delivery.FirstFrame);

                if (skill != null && selected != skill.DeliveryTick - timeline.Frames[0].Point.DeliveryTick)
                {
                    if (GUILayout.Button(skill.Fallback != null ? "看降级" : "看和解", GUILayout.Width(65)))
                        Seek(timeline.Deliveries[skill.DeliveryTick - timeline.Frames[0].Point.DeliveryTick].FirstFrame);
                }
                else if (!presentation)
                    using (new EditorGUI.DisabledScope(_index == delivery.CheckpointFrame))
                        if (GUILayout.Button(new GUIContent("看检查点", "跳过本次交付的回退与重演步骤"), GUILayout.Width(78)))
                            Seek(delivery.CheckpointFrame);
            }
        }

        private void DrawAcceptanceFrame(LocalStateSyncReplay.Frame frame)
        {
            var point = frame.Point;
            if (_acceptance?.SkillDelivery is { } skill)
            {
                if (skill.FormalFlight) DrawFlightProjection(frame);
                DrawSkillFrame(frame, skill);
                return;
            }
            if (point.Presentation is { } sample)
            {
                DrawPresentation(point.DeliveryTick, sample);
                return;
            }
            DrawDetail("动作 / 交付 Tick", $"{point.Command} / {point.DeliveryTick}");
            switch (frame.Phase)
            {
                case LocalStateSyncReplay.FramePhase.Compare:
                    EditorGUILayout.LabelField(point.ComparisonTick is int tick
                        ? $"权威交付 · 对照同 Tick {tick} 预测" : "权威交付 · 对照上次预测", EditorStyles.boldLabel);
                    DrawLane("上次预测", frame.PreviousPrediction, new Color(0.30f, 0.65f, 1f));
                    DrawLane("权威锚点", point.Authority, new Color(1f, 0.66f, 0.26f));
                    break;
                case LocalStateSyncReplay.FramePhase.Anchor:
                    EditorGUILayout.LabelField("回退到权威起点", EditorStyles.boldLabel);
                    DrawDetail("权威生效 / 追赶目标 Tick", $"{point.AppliedTick} / {point.DeliveryTick}");
                    DrawLane("回退候选起点", frame.Position, new Color(0.30f, 0.65f, 1f));
                    break;
                case LocalStateSyncReplay.FramePhase.ReplayTick when frame.Step is { } step:
                    EditorGUILayout.LabelField($"重演 Tick {step.Tick}", EditorStyles.boldLabel);
                    DrawDetail("候选位置变化", $"{step.Before} → {step.After}");
                    DrawLane("上次预测", frame.PreviousPrediction, new Color(0.62f, 0.66f, 0.74f), "未观测");
                    DrawLane("权威锚点", point.Authority, new Color(1f, 0.66f, 0.26f));
                    DrawLane("重演位置", frame.Position, new Color(0.30f, 0.65f, 1f));
                    break;
                case LocalStateSyncReplay.FramePhase.Checkpoint:
                    if (point.HasUndeliveredAuthorityReference)
                    {
                        EditorGUILayout.LabelField("双世界观测 · 未交付快照", EditorStyles.boldLabel);
                        DrawLane("独立权威参考", point.Authority, new Color(1f, 0.66f, 0.26f));
                        DrawLane("预测位置", point.Prediction, new Color(0.30f, 0.65f, 1f));
                        break;
                    }
                    var title = point.Prediction.HasValue && !point.Authority.HasValue
                        ? "本地预测 · 尚无权威样本" : point.Steps is { Length: > 0 } && point.Prediction.HasValue
                            ? "重演完成 · 交付后的新预测" : "交付检查点";
                    EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                    if (!point.Prediction.HasValue && frame.PreviousPrediction.HasValue)
                        DrawLane("上次预测", frame.PreviousPrediction, new Color(0.62f, 0.66f, 0.74f));
                    DrawCheckpoint(point);
                    break;
            }
        }

        private static string DescribeSkillTick(LocalStateSyncReplay.SkillDeliveryObservation skill, int tick,
            LocalStateSyncReplay.SkillAuthorityDelivery? entry = null)
        {
            if (entry != null && tick != skill.DeliveryTick) return "收到后续权威结果";
            if (tick == skill.FirstInputTick) return skill.FormalWindup ? "施法按键 · 初次预测" : $"{skill.PrimaryLabel} · 初次预测";
            if (tick == skill.AnchorTick) return "后续权威截面对应 Tick";
            if (tick == skill.InputTick && skill.InputTick > skill.AnchorTick) return $"{skill.PendingInputDisplay} · 待确认输入";
            if (tick == skill.DeliveryTick) return skill.Fallback != null ? "采用权威截面（不重演）" : "收到权威结果";
            return tick < skill.DeliveryTick ? "本地预测" : "发布后观测";
        }

        /// <summary>
        /// 优先展示步骤中记录的实际输入；仅首交付的旧录像可用原字段补足。
        /// </summary>
        private static long? GetReplayedInput(LocalStateSyncReplay.Frame frame, LocalStateSyncReplay.SkillDeliveryObservation skill) =>
            frame.SkillStep?.InputSequence ?? (frame.Point.DeliveryTick == skill.DeliveryTick &&
                frame.SkillStep?.Tick == skill.InputTick ? skill.ReplayedSequence : null);

        private static void DrawSkillFrame(LocalStateSyncReplay.Frame frame, LocalStateSyncReplay.SkillDeliveryObservation skill)
        {
            var displayPoint = frame.SkillReference ?? frame.Point;
            var observation = displayPoint.Skill!;
            var matches = observation.Authority.Matches(observation.OldPrediction);
            var fallback = frame.Point.DeliveryTick == skill.DeliveryTick ? skill.Fallback : null;
            var entry = frame.AuthorityDelivery;
            var anchorTick = entry?.AnchorTick ?? skill.AnchorTick;
            var title = frame.Phase switch
            {
                LocalStateSyncReplay.FramePhase.BeforePublication => "纠偏前的旧预测",
                LocalStateSyncReplay.FramePhase.Compare => $"同 Tick {anchorTick} 对照 · {(matches ? "观测匹配" : "观测不匹配")}",
                LocalStateSyncReplay.FramePhase.Anchor => $"回到权威基线 · Tick {anchorTick}",
                LocalStateSyncReplay.FramePhase.ReplayTick => $"重演 Tick {displayPoint.DeliveryTick} · 候选未发布",
                _ when fallback != null => fallback.Reason switch
                {
                    LocalStateSyncReplay.SkillReplayCase.HistoryGap => "历史缺口 · 不重演",
                    LocalStateSyncReplay.SkillReplayCase.MissingProof => "缺终结证明 · 不重演",
                    _ => "会话换代 · 忽略旧代交付",
                },
                _ when entry != null => observation.OldPrediction.Matches(observation.Published) ? "权威交付 · 预测连续" : "权威交付 · 发布纠正",
                _ when skill.CastEconomy && frame.Point.DeliveryTick > skill.DeliveryTick => "接管后的预测 Tick",
                _ => DescribeSkillTick(skill, displayPoint.DeliveryTick),
            };
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            DrawDetail("观测 / 交付 Tick", $"{displayPoint.DeliveryTick} / {(entry is null ? "—" : entry.DeliveryTick.ToString())}");
            if (skill.FormalBattleCandidate)
            {
                DrawDetail("权威投影 Tick", frame.AuthorityProjectionTick.ToString());
                if (frame.Phase == LocalStateSyncReplay.FramePhase.Compare && matches)
                    DrawDetail("恢复策略", "法力和冷却一致仍构建候选；不据此复用旧世界");
            }
            if (fallback != null)
            {
                DrawDetail("实际采用的权威 Tick", $"{frame.Point.AppliedTick}（会话第 {frame.Point.Generation} 代）");
                DrawDetail("重演输入 / 保留待确认输入", $"无 / {fallback.RetainedInputCount} 条");
                if (fallback.MissingHistoryTick is int missingTick)
                    DrawDetail("缺失的封存 Tick", missingTick.ToString());
                if (skill.TerminalThroughSequence > 0)
                    DrawDetail("已终结前缀", $"#{skill.TerminalThroughSequence}");
            }
            else if (entry != null && frame.Phase != LocalStateSyncReplay.FramePhase.BeforePublication)
                DrawDetail("终结前缀 / 待确认", $"{(entry.TerminalThroughSequence == 0 ? "无" : $"#{entry.TerminalThroughSequence}")} / {entry.PendingCount} 条");
            if (!skill.FormalWindup && displayPoint.DeliveryTick == skill.InputTick)
                DrawDetail("旧预测的待确认输入", FormatSkillInputOutcome(skill.OldInputRejectCode, "旧预测已处理该输入"));
            if (frame.SkillStep is { } inputStep && GetReplayedInput(frame, skill) is long sequence)
            {
                DrawDetail("候选输入", $"按原 Tick 重演 #{sequence}");
                if (skill.CastEconomy && (!skill.FormalMovement || skill.PendingInputLabel != null))
                    DrawDetail("候选输入结果", FormatSkillInputOutcome(inputStep.InputRejection, "通过冷却检查并执行"));
            }
            else if (skill.FormalBattleCandidate && frame.SkillStep != null)
                DrawDetail("候选输入", "空 Tick · 只推进战斗世界");

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("状态轨道", EditorStyles.miniBoldLabel, GUILayout.Width(128));
                if (skill.CastProgressOnly)
                    GUILayout.Label("前摇已推进", EditorStyles.miniBoldLabel, GUILayout.Width(85));
                else if (skill.CastEconomy)
                {
                    GUILayout.Label("法力", EditorStyles.miniBoldLabel, GUILayout.Width(65));
                    GUILayout.Label(skill.FormalBattleCandidate ? skill.PrimaryLabel : "冷却结束（ms）", EditorStyles.miniBoldLabel, GUILayout.Width(106));
                    GUILayout.Label(skill.FormalBattleCandidate ? skill.SecondaryLabel : "前摇已推进", EditorStyles.miniBoldLabel, GUILayout.Width(85));
                    if (skill.RecordsActorPosition && !skill.FormalFlight) GUILayout.Label("位置（X, Z）", EditorStyles.miniBoldLabel);
                }
                else
                {
                    GUILayout.Label("魔力", EditorStyles.miniBoldLabel, GUILayout.Width(65));
                    GUILayout.Label("目标生命", EditorStyles.miniBoldLabel, GUILayout.Width(80));
                    GUILayout.Label(skill.PrimaryLabel, EditorStyles.miniBoldLabel, GUILayout.Width(94));
                    GUILayout.Label(skill.SecondaryLabel, EditorStyles.miniBoldLabel, GUILayout.Width(94));
                }
            }
            if (fallback != null)
                DrawSkillRow("已采用的权威截面", observation.Published, skill);
            else
                DrawSkillRow(frame.Phase is LocalStateSyncReplay.FramePhase.Anchor ? "权威基线" :
                    skill.FormalSkillMotion ? "同 Tick 权威参考（诊断）" : "权威参考", observation.Authority, skill);
            if (frame.Phase != LocalStateSyncReplay.FramePhase.Anchor && (!skill.CastEconomy || displayPoint.DeliveryTick <= skill.DeliveryTick))
                DrawSkillRow("旧预测", observation.OldPrediction, skill);
            if (frame.SkillStep is { } step)
                DrawSkillRow("重演候选（未发布）", step.State, skill);
            else if (frame.Phase == LocalStateSyncReplay.FramePhase.Checkpoint && fallback == null)
                DrawSkillRow("实际发布", observation.Published, skill);
            EditorGUILayout.LabelField(skill.FormalMovement ? "移动方向在空 Tick 保持；权威投影不随候选追平推进。" :
                skill.FormalWindup ? "已终结的按键不重发；— 表示施法已结束或尚未开始。" :
                skill.FormalFlight ? "弹体只验证飞行、恢复与移除，不验证命中或伤害。" :
                skill.FormalBattleCandidate ? "冷却为绝对结束时刻（ms）；此样例不恢复伤害或在途效果。" :
                skill.CastProgressOnly ? "— 表示没有进行中的施法；此样例不观测战斗数值。" :
                skill.CastEconomy ? "冷却是绝对结束时刻，不是剩余时间；— 表示没有冷却或进行中的施法。" :
                "冷却列：世界时钟的结束时刻（ms）；— 表示未记录冷却。", EditorStyles.miniLabel);
        }

        private static string FormatSkillInputOutcome(string? rejection, string acceptedLabel) => rejection == null
            ? acceptedLabel : $"被拦截：{rejection}";

        private static void DrawSkillRow(string label, LocalStateSyncReplay.SkillState state, LocalStateSyncReplay.SkillDeliveryObservation skill)
        {
            const decimal rawPerUnit = 4294967296m;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(label, GUILayout.Width(128));
                if (skill.CastEconomy)
                {
                    GUILayout.Label($"{state.ManaRaw / rawPerUnit:0.##}", GUILayout.Width(65));
                    GUILayout.Label(FormatCooldown(state.PrimaryCooldownEndMs), GUILayout.Width(106));
                    if (skill.FormalBattleCandidate && !skill.FormalWindup && !skill.FormalMovement && !skill.FormalSkillMotion &&
                        skill.PreviewCastSkillId == null)
                    {
                        GUILayout.Label(FormatCooldown(state.SecondaryCooldownEndMs), GUILayout.Width(85));
                        return;
                    }
                }
                if (skill.CastProgressOnly || skill.CastEconomy)
                {
                    GUILayout.Label(state.CastElapsedMs is int elapsed ? $"{elapsed} ms" : "—", GUILayout.Width(85));
                    if (skill.RecordsActorPosition && !skill.FormalFlight) GUILayout.Label($"({state.PositionX:0.###}, {state.PositionZ:0.###})");
                    return;
                }
                GUILayout.Label($"{state.ManaRaw / rawPerUnit:0.##}", GUILayout.Width(65));
                GUILayout.Label($"{state.TargetHealthRaw / rawPerUnit:0.##}", GUILayout.Width(80));
                GUILayout.Label(FormatCooldown(state.PrimaryCooldownEndMs), GUILayout.Width(94));
                GUILayout.Label(FormatCooldown(state.SecondaryCooldownEndMs), GUILayout.Width(94));
            }

            static string FormatCooldown(long endMs) => endMs == 0 ? "—" : endMs.ToString();
        }

        private void DrawPresentation(int tick, LocalStateSyncReplay.PresentationObservation sample)
        {
            DrawProjectileLanes(tick, sample);
            DrawDetail("权威位置 (XYZ)", FormatPresentationPoint(sample.Authority));
            DrawDetail("表现位置 (XYZ)", FormatPresentationPoint(sample.View));
            DrawDetail("活跃 / 创建 / 销毁", $"{sample.Active} / {sample.Created} / {sample.Destroyed}");
            DrawDetail("表现句柄", sample.Handle?.ToString() ?? "无");
            DrawDetail("对账指令", sample.CueCommand + (sample.Promoted ? " · 原实例晋升" : string.Empty));
            if (sample.RejectReason != "None") DrawDetail("忽略原因", sample.RejectReason);
            if (sample.DuplicateIgnored) DrawDetail("重复交付", "已忽略");
        }

        private void DrawProjectileLanes(int tick, LocalStateSyncReplay.PresentationObservation sample)
        {
            EditorGUILayout.LabelField($"Tick {tick} · {DescribePresentationPhase(sample.Phase)}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("弹体表现位置 · 世界 Z 轴（千分之一世界单位）", EditorStyles.miniLabel);
            DrawLane("权威观测", sample.Authority?.Z, new Color(0.42f, 0.47f, 0.50f), "无观测");
            var viewColor = sample.Phase == "predicted" ? new Color(0.98f, 0.68f, 0.23f) : new Color(0.30f, 0.76f, 0.72f);
            var absent = sample.Phase switch { "rejected" => "已移除", "late-prediction" => "未复活", _ => "无实例" };
            DrawLane("本地表现", sample.View?.Z, viewColor, absent);
        }

        private void DrawFlightProjection(LocalStateSyncReplay.Frame frame)
        {
            var title = frame.Phase == LocalStateSyncReplay.FramePhase.BeforePublication ? "交付前 · 旧预测" : frame.Point.Command;
            EditorGUILayout.LabelField($"Tick {frame.Point.DeliveryTick} · {title}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("逻辑弹体双投影 · 世界 Z 轴（千分之一世界单位）", EditorStyles.miniLabel);
            DrawLane("已提交权威", frame.FlightAuthority?.Z, new Color(0.42f, 0.47f, 0.50f));
            var label = frame.Phase switch
            {
                LocalStateSyncReplay.FramePhase.ReplayTick => "未发布候选",
                LocalStateSyncReplay.FramePhase.Anchor => "恢复基线",
                LocalStateSyncReplay.FramePhase.Compare => "旧预测（同 Tick）",
                _ => "本地预测",
            };
            DrawLane(label, frame.FlightPrediction?.Z, new Color(0.30f, 0.76f, 0.72f));
        }

        private static string DescribePresentationPhase(string phase) => phase switch
        {
            "predicted" => "本地预测",
            "confirmed" => "权威确认",
            "ended" => "自然退场",
            "rejected" => "权威拒绝",
            "late-prediction" => "迟到预测更新",
            _ => phase,
        };

        private static string FormatPresentationPoint(LocalStateSyncReplay.PresentationPoint? point) => point == null ? "无" :
            FormattableString.Invariant($"({point.X / 1000d:F3}, {point.Y / 1000d:F3}, {point.Z / 1000d:F3})");

        private void DrawCheckpoint(LocalStateSyncReplay.Checkpoint point)
        {
            if (point.Commit is { } commit)
                DrawLane("当前物化值", commit.MaterializedPosition, new Color(0.60f, 0.80f, 0.53f));
            else
                DrawLane("已发布位置", point.PublishedPosition, new Color(0.60f, 0.80f, 0.53f));
            DrawLane("权威锚点", point.Authority, new Color(1f, 0.66f, 0.26f));
            DrawLane("预测位置", point.Prediction, new Color(0.30f, 0.65f, 1f));

            using (var scroll = new EditorGUILayout.ScrollViewScope(_detailScroll))
            {
                _detailScroll = scroll.scrollPosition;
                var outcome = DescribeOutcome(point);
                if (outcome != null) EditorGUILayout.HelpBox(outcome, MessageType.Info);
                if (point.Commit is { } observation)
                {
                    DrawDetail("准入修订 / Tick", $"{observation.AdmittedRevision?.ToString() ?? "无"} / {observation.AdmittedTick?.ToString() ?? "无"}");
                    DrawDetail("物化修订 / 位置", $"{observation.MaterializedRevision?.ToString() ?? "无"} / {observation.MaterializedPosition?.ToString() ?? "无"}");
                    DrawDetail("本次尝试阶段", observation.Stages.Length == 0 ? "无" : string.Join(" → ", observation.Stages));
                    DrawDetail("等待全量", point.PredictionWaiting ? "是" : "否");
                }
                else
                {
                    DrawDetail("准入 / 校验", $"{point.Admission ?? "未执行"} / {point.Validation ?? "未执行"}");
                    DrawDetail("等待全量", $"流：{(point.StreamWaiting ? "是" : "否")} · 预测：{(point.PredictionWaiting ? "是" : "否")}");
                    DrawDetail("准入 / 基线 Tick", $"{point.AppliedTick} / {point.BaselineTick}");
                    DrawDetail("快照序号 / 导入次数", $"{point.Sequence} / {point.Imports}");
                }
                DrawDetail("对账", point.Reconciliation ?? "未执行");
                DrawDetail("待终结输入", point.Pending.Length == 0 ? "无" : string.Join("、", point.Pending));
                DrawDetail("实际重演 Tick", point.ReplayTicks.Length == 0 ? "无" : string.Join("、", point.ReplayTicks));
                DrawDetail("发布 / 对账修订", $"{point.PublishedRevision?.ToString() ?? "无"} / {point.ReconciledRevision}");
                DrawDetail("代际 / 终结序号", $"{point.Generation} / {point.TerminalSequence}");
            }
        }

        private static string? DescribeOutcome(LocalStateSyncReplay.Checkpoint point)
        {
            if (point.Reconciliation == "MissingTickCoverage") return "历史不完整：保留权威，本次未重演。";
            if (point.Reconciliation == "InvalidTerminalProof") return "缺少有效终结证明：恢复权威，不重演输入。";
            if (point.PredictionWaiting) return point.Authority.HasValue
                ? "等待新全量：保留已交付的权威锚点，暂不显示预测。"
                : "等待新全量：当前权威锚点和预测均已失效。";
            if (point.Admission == "IgnoredStale" || point.Reconciliation == "Ignored") return "旧交付被忽略，没有触发重演。";
            if (point.ReplayTicks.Length != 0 && point.Prediction.HasValue) return "重演完成，提交新预测。";
            return null;
        }

        private static void DrawDetail(string label, string value)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label, GUILayout.Width(122));
                EditorGUILayout.LabelField(value, EditorStyles.wordWrappedLabel);
            }
        }

        private void DrawLane(string label, int? position, Color color, string missing = "无")
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label, GUILayout.Width(73));
                var bounds = GUILayoutUtility.GetRect(100, 20, GUILayout.ExpandWidth(true));
                var start = bounds.xMin + 7;
                var end = bounds.xMax - 7;
                EditorGUI.DrawRect(new Rect(start, bounds.center.y - 1, end - start, 2), new Color(0.5f, 0.5f, 0.5f, 0.55f));
                if (position is int value)
                {
                    var span = (double)_maxPosition - _minPosition;
                    var normalized = span > 0 ? (float)((value - (double)_minPosition) / span) : 0.5f;
                    var center = Mathf.Lerp(start, end, normalized);
                    EditorGUI.DrawRect(new Rect(center - 5, bounds.center.y - 6, 10, 12), color);
                }
                EditorGUILayout.LabelField(position?.ToString() ?? missing, GUILayout.Width(75));
            }
        }

        private void Seek(int target)
        {
            _index = target;
            _playing = false;
            _comparePublication = false;
            Repaint();
        }

        private void IncludePosition(int? position)
        {
            if (position is not int value) return;
            _minPosition = Math.Min(_minPosition, value);
            _maxPosition = Math.Max(_maxPosition, value);
        }

        private static string Label(LocalCorrectionPreview.Phase stage) => stage switch
        {
            LocalCorrectionPreview.Phase.Start => "初始位置",
            LocalCorrectionPreview.Phase.Predicted => "本地预测",
            LocalCorrectionPreview.Phase.Match => "权威一致 · 不回滚",
            LocalCorrectionPreview.Phase.Mismatch => "发现预测偏差",
            LocalCorrectionPreview.Phase.Restored => "恢复权威位置",
            LocalCorrectionPreview.Phase.Replayed => "重演后续输入",
            _ => throw new ArgumentOutOfRangeException(nameof(stage)),
        };
    }
}
#endif
