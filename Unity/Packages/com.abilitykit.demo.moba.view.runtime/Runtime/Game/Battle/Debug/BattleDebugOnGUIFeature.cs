using AbilityKit.Demo.Moba;
using AbilityKit.Game.Battle.Diagnostics.Capture;
using UnityEngine;

namespace AbilityKit.Game.Flow
{
    public sealed class BattleDebugOnGUIFeature : IGamePhaseFeature, IOnGUIFeature
    {
        private const int PauseControlWindowId = 0xB0BA;

        private readonly BattleDebugPublicationOwner _publication = new BattleDebugPublicationOwner();
        private readonly BattleCaptureHotkeyController _captureHotkey = new BattleCaptureHotkeyController();

        public void OnAttach(in GamePhaseContext ctx)
        {
            _publication.Refresh(in ctx);
        }

        public void OnDetach(in GamePhaseContext ctx)
        {
            _publication.Dispose();
        }

        public void Tick(in GamePhaseContext ctx, float deltaTime)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!ctx.Entry.DebugEnabled) return;
            if (ctx.Features.TryGet(out BattleHudFeature hud) && hud != null)
            {
                var frame = ctx.Features.TryGet(out BattleContext battleContext) && battleContext != null
                    ? battleContext.LastFrame
                    : 0;
                _captureHotkey.Tick(hud, frame);
            }
#endif
            // 恢复推进由 BattleSessionFeature 的正式生命周期负责；Debug feature 仅展示控制与诊断。
        }

        public void OnGUI(in GamePhaseContext ctx)
        {
            // 断线演示入口：多人战斗期间恒显（与 DebugEnabled 无关），镜像 shooter 的
            // Battle Control (Sync Demo) 窗口。本地模式没有房间流控制器，不画。
            DrawPauseControlWindow(ctx);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            _publication.Refresh(in ctx);
#endif
        }

        private static void DrawPauseControlWindow(in GamePhaseContext ctx)
        {
            var sink = ctx.Entry.Get<IFlowCommandSink>();
            if (sink == null || sink.CurrentRootPhase != MobaRootState.Battle)
            {
                return;
            }

            ctx.Entry.TryGet(out BattleContext battleContext);
            if (battleContext == null || battleContext.Plan.HostMode != BattleHostMode.GatewayRemote)
            {
                return;
            }

            if (!ctx.Entry.TryGet(out MultiplayerRoomFlowController controller) || controller == null)
            {
                return;
            }

            var recovery = MobaBattlePauseController.For(battleContext);
            var isPaused = recovery?.IsPaused == true;
            var hasRecoveryError = !string.IsNullOrEmpty(recovery?.RecoveryError);
            var width = 248f;
            // IMGUI Window 的标题栏和内边距也占高度。暂停态比运行态多一行帧号，
            // 错误态还会多一行诊断；为当前状态只绘制一个主操作按钮，并保留足够高度，
            // 避免 Resume 按钮落到窗口裁剪区域之外。
            var height = isPaused ? (hasRecoveryError ? 210f : 186f) : 158f;
            var rect = new Rect(Screen.width - width - 12f, 12f, width, height);
            var context = ctx;
            GUILayout.Window(PauseControlWindowId, rect, id => DrawPauseControlWindowContent(id, controller, context), "联机战斗连接");
        }

        private static void DrawPauseControlWindowContent(int windowId, MultiplayerRoomFlowController controller, in GamePhaseContext ctx)
        {
            ctx.Entry.TryGet(out BattleContext battleContext);
            var recovery = MobaBattlePauseController.For(battleContext);
            var isPaused = recovery?.IsPaused == true;
            var isRecovering = recovery?.IsRecovering == true;
            var transport = battleContext?.Session?.NetworkTransport;
            var kind = battleContext?.Plan.Gateway.BattleTransport?.Name ?? "TCP";
            var status = isRecovering ? "正在重连并补帧" : isPaused ? "已暂停（断开连接）" :
                transport?.IsAuthenticated == true ? "已认证并订阅" :
                transport?.Connection.IsConnected == true ? "传输已初始化，等待战斗订阅" : "未连接";
            GUILayout.Label($"战斗传输：{kind}");
            GUILayout.Label($"状态：{status}");
            GUILayout.Label($"房间：{controller.CurrentRoomId}");
            if (isPaused)
            {
                GUILayout.Label($"暂停时的确认帧：{recovery?.PausedAtConfirmedFrame ?? 0}");
            }

            var recoveryError = recovery?.RecoveryError;
            if (!string.IsNullOrEmpty(recoveryError))
            {
                GUILayout.Label($"恢复失败：{recoveryError}");
            }

            // 暂停 = 断开战斗连接模拟断线：帧停推→服务器战斗继续。
            // 恢复 = 同一会话重连 + CatchUp 补帧历史注入 + 追上后重开输入（帧同步语义）。
            // 只绘制当前状态可执行的主操作，避免两个按钮纵向堆叠导致恢复按钮被窗口裁剪。
            if (isPaused)
            {
                GUI.enabled = !isRecovering && battleContext != null && battleContext.Session != null;
                if (GUILayout.Button(
                        isRecovering ? "正在恢复…" : "重连并补帧",
                        GUILayout.Height(34f)))
                {
                    MobaBattlePauseController.Resume(battleContext);
                }
            }
            else
            {
                GUI.enabled = !isRecovering && battleContext != null && battleContext.Session != null;
                if (GUILayout.Button("暂停客户端连接", GUILayout.Height(34f)))
                {
                    MobaBattlePauseController.Pause(battleContext);
                }
            }

            GUI.enabled = true;
            GUI.DragWindow();
        }

    }
}
