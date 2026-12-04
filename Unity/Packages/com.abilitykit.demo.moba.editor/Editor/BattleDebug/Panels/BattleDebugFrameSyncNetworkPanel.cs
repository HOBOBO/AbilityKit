using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Game.Flow;
using AbilityKit.Network.Sdk.Editor;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Game.Editor
{
    [BattleDebugModule(
        BattleDebugModuleIds.FrameSyncNetwork,
        "网络",
        Sources = BattleDebugModuleSourceSupport.All,
        Selections = BattleDebugModuleSelectionSupport.Frame)]
    internal sealed class BattleDebugFrameSyncNetworkPanel : IBattleDebugPanel, IBattleDebugPanelLayout
    {
        public string Name => "网络/联机诊断";
        public int Order => 55;
        public BattleDebugWorkspace Workspace => BattleDebugWorkspace.Diagnostics;
        public bool OwnsScrollView => false;

        public bool IsVisible(in BattleDebugContext ctx)
        {
            return BattleDebugFrameMetricHistory.IsAvailable(
                       in ctx,
                       BattleDiagnosticMetricCategory.Network) ||
                   !ctx.IsOffline &&
                   EditorApplication.isPlaying &&
                   BattleDebugFrameSyncContextResolver.TryResolve(in ctx, out _);
        }

        public void Draw(in BattleDebugContext ctx)
        {
            var hasHistory = BattleDebugFrameMetricHistory.Draw(
                in ctx,
                BattleDiagnosticMetricCategory.Network,
                "网络缓冲历史");
            var flowCtx = BattleDebugFrameSyncContextResolver.TryResolve(in ctx, out var resolved)
                ? resolved : null;
            if (flowCtx == null)
            {
                if (hasHistory) return;
                EditorGUILayout.HelpBox("战斗流程调试数据源为空。", MessageType.Info);
                return;
            }

            DrawNetworkCondition(flowCtx.NetworkCondition);

            if (!BattleFlowDebugProvider.TryGetJitterBufferStats(
                    flowCtx.Plan.World.WorldId, out var stats) || stats == null)
            {
                EditorGUILayout.HelpBox("当前会话未提供帧抖动缓冲统计。协议模拟与帧缓冲独立。", MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField("网络抖动缓冲区", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("延迟帧数", stats.DelayFrames.ToString());
            EditorGUILayout.LabelField("缺帧处理模式", stats.MissingMode switch
            {
                "Wait" => "等待补齐",
                "FillDefault" => "填充默认输入",
                _ => "未识别"
            });
            EditorGUILayout.LabelField("目标帧", stats.TargetFrame.ToString());
            EditorGUILayout.LabelField("已接收最大帧", stats.MaxReceivedFrame.ToString());
            EditorGUILayout.LabelField("最近消耗帧", stats.LastConsumedFrame.ToString());
            EditorGUILayout.LabelField("缓冲数量", stats.BufferedCount.ToString());
            EditorGUILayout.LabelField("最小缓冲帧", stats.MinBufferedFrame.ToString());

            var denom = stats.DelayFrames > 0 ? stats.DelayFrames : 1;
            var ratio = Mathf.Clamp01(stats.BufferedCount / (float)denom);
            var r0 = EditorGUILayout.GetControlRect(false, 18);
            EditorGUI.ProgressBar(r0, ratio, $"缓冲填充：{stats.BufferedCount}/{denom}");

            var gapToTarget = stats.TargetFrame - stats.LastConsumedFrame;
            var gapRatio = Mathf.Clamp01(gapToTarget / (float)denom);
            var r1 = EditorGUILayout.GetControlRect(false, 18);
            EditorGUI.ProgressBar(r1, gapRatio, $"目标帧差：{gapToTarget}/{denom}（目标-已消耗）");

            EditorGUILayout.Space();

            EditorGUILayout.LabelField("统计", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("入队", stats.AddedCount.ToString());
            EditorGUILayout.LabelField("出队/消耗", stats.ConsumedCount.ToString());
            EditorGUILayout.LabelField("重复包", stats.DuplicateCount.ToString());
            EditorGUILayout.LabelField("迟到包", stats.LateCount.ToString());
            EditorGUILayout.LabelField("缺帧填充（默认）", stats.FilledDefaultCount.ToString());
        }

        private static void DrawNetworkCondition(NetworkConditionController controller)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("连接模拟", EditorStyles.boldLabel);
            if (GUILayout.Button("打开网络状态模拟器", GUILayout.ExpandWidth(false)))
                NetworkSimulationWindow.OpenFor(controller);
            EditorGUILayout.EndHorizontal();

            var status = controller == null || !controller.IsAttached ? "当前没有支持模拟的联机连接。"
                : !controller.IsEnabled ? "模拟关闭 · 直通"
                : controller.HasPipeline && controller.Middleware != null ? "模拟已挂载" : "已配置，等待连接管线";
            EditorGUILayout.LabelField(status, EditorStyles.wordWrappedMiniLabel);
        }
    }
}
