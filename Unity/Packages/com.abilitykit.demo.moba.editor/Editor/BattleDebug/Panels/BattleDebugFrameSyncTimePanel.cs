using AbilityKit.Ability.FrameSync;
using AbilityKit.Game.Battle;
using AbilityKit.Game.Flow;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Game.Editor
{
    [BattleDebugModule(
        BattleDebugModuleIds.FrameSyncTime,
        "帧同步",
        Sources = BattleDebugModuleSourceSupport.Live,
        Selections = BattleDebugModuleSelectionSupport.Frame)]
    internal sealed class BattleDebugFrameSyncTimePanel : IBattleDebugPanel, IBattleDebugPanelLayout
    {
        public string Name => "帧同步/时间";
        public int Order => 54;
        public BattleDebugWorkspace Workspace => BattleDebugWorkspace.Diagnostics;
        public bool OwnsScrollView => false;

        public bool IsVisible(in BattleDebugContext ctx)
        {
            return BattleDebugFrameSyncContextResolver.TryResolve(in ctx, out _);
        }

        public void Draw(in BattleDebugContext ctx)
        {
            if (!BattleDebugFrameSyncContextResolver.TryResolve(in ctx, out var flowCtx))
            {
                EditorGUILayout.HelpBox("战斗流程调试数据源为空。", MessageType.Info);
                return;
            }

            var session = flowCtx.Session;
            if (session == null)
            {
                EditorGUILayout.HelpBox("战斗上下文会话为空。", MessageType.Info);
                return;
            }

            if (!session.TryGetWorld(out var world) || world == null)
            {
                EditorGUILayout.HelpBox("当前没有活动世界。", MessageType.Info);
                return;
            }

            if (world.Services == null)
            {
                EditorGUILayout.HelpBox("世界服务为空。", MessageType.Info);
                return;
            }

            if (!world.Services.TryResolve<IFrameTime>(out var time) || time == null)
            {
                EditorGUILayout.HelpBox("世界服务中未找到帧时间服务。", MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField("世界ID", world.Id.ToString());
            EditorGUILayout.LabelField("帧", time.Frame.Value.ToString());
            EditorGUILayout.LabelField("时间（秒）", time.Time.ToString("F3"));
            EditorGUILayout.LabelField("帧间隔", time.DeltaTime.ToString("F4"));
            EditorGUILayout.LabelField("固定帧间隔", (time.FrameToTime(new FrameIndex(time.Frame.Value + 1)) - time.FrameToTime(time.Frame)).ToString("F4"));

            EditorGUILayout.Space();
            BattleFlowDebugProvider.TryGetTimeSyncStats(
                flowCtx.Plan.World.WorldId, out var ts, out var map);
            if (map != null)
            {
                EditorGUILayout.LabelField("各世界时间同步统计数", map.Count.ToString());
                var key = world.Id.ToString();
                if (!string.IsNullOrEmpty(key) && map.TryGetValue(key, out var perWorld) && perWorld != null)
                {
                    ts = perWorld;
                }
            }
            if (ts == null)
            {
                EditorGUILayout.HelpBox("时间同步统计为空（尚未接入）。", MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField("时间同步 OpCode", ts.OpCode.ToString());
            EditorGUILayout.LabelField("时间同步间隔（ms）", ts.IntervalMs.ToString());
            EditorGUILayout.LabelField("时间同步 Alpha", ts.Alpha.ToString("F3"));
            EditorGUILayout.LabelField("时间同步超时（ms）", ts.TimeoutMs.ToString());

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("锚点是否就绪", BattleDebugDisplayText.Bool(ts.HasAnchor));
            EditorGUILayout.LabelField("锚点起始帧", ts.AnchorStartFrame.ToString());
            EditorGUILayout.LabelField("锚点固定帧间隔（秒）", ts.AnchorFixedDeltaSeconds.ToString("F6"));
            EditorGUILayout.LabelField("服务器 Tick 频率", ts.AnchorServerTickFrequency.ToString());

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("时钟同步是否就绪", BattleDebugDisplayText.Bool(ts.HasClockSync));
            EditorGUILayout.LabelField("时钟偏移（EWMA 秒）", ts.OffsetSecondsEwma.ToString("F6"));
            EditorGUILayout.LabelField("往返延迟（EWMA 秒）", ts.RttSecondsEwma.ToString("F6"));
            EditorGUILayout.LabelField("采样次数", ts.Samples.ToString());

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("理想帧（原始）", ts.IdealFrameRaw.ToString());
            EditorGUILayout.LabelField("时钟基础安全余量（帧）", ts.IdealFrameSafetyMarginFrames.ToString());
            EditorGUILayout.LabelField("理想帧上限", ts.IdealFrameLimit.ToString());
        }

        internal static void DrawInputTiming(MobaFrameInputTiming timing, long? outboundScheduleOverrunMs)
        {
            var stats = timing.GetDiagnostics();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("帧同步 · 输入到达与重投", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("首次迟到 / 重投应答 / 重投接纳", $"{stats.FirstLate} / {stats.Retries} / {stats.RetryAccepted}");
            EditorGUILayout.LabelField("连接最近排队发送 · 到期后等冲刷",
                outboundScheduleOverrunMs.HasValue ? $"{outboundScheduleOverrunMs} 毫秒" : "未采样");
            DrawAttempt("最近首次应答", stats.First);
            DrawAttempt("最近重投应答", stats.Retry);
        }

        private static void DrawAttempt(string title, FrameInputAttemptSnapshot? attempt)
        {
            if (!attempt.HasValue)
            {
                EditorGUILayout.LabelField(title, "暂无应答");
                return;
            }

            var sample = attempt.Value;
            var result = sample.Accepted ? "已接纳（未必已结算）" : sample.Reason switch
            {
                MobaFrameInputSubmitStatus.FrameAlreadyProcessed => "目标帧已结算",
                MobaFrameInputSubmitStatus.FrameTooFarAhead => "目标帧过于超前",
                MobaFrameInputSubmitStatus.SupersededMovement => "旧移动已被更新意图覆盖",
                _ => $"已拒绝（原因码 {sample.Reason}）"
            };
            EditorGUILayout.HelpBox($"{title}：{result}\n目标帧 {sample.TargetFrame} · 服务端接纳判定帧 " +
                $"{sample.ServerFrame?.ToString() ?? "未知"} · 迟到 {sample.LateFrames?.ToString() ?? "未知"} 帧\n" +
                $"应答就绪后等输入处理：{(sample.ResponseContinuationMs is { } ms ? $"{ms:F1} 毫秒" : "未采样")}",
                sample.Accepted ? MessageType.Info : MessageType.Warning);
        }
    }
}
