using System;
using System.Threading.Tasks;
using AbilityKit.Core.Logging;
using AbilityKit.Ability.World.DI;

namespace AbilityKit.Game.Flow
{
    public sealed partial class BattleSessionFeature
    {
#if UNITY_EDITOR
        private MobaLocalBattleConfigReload _editorConfigReload;
        private bool _editorConfigReloadAttempted;

        private void TickEditorConfigReload()
        {
            var session = _session;
            if (session == null || !MobaFlowDomainCore.IsEditorRestartable(_plan) || _plan.UsesStateSyncAuthority ||
                session.RollbackModule != null || _runtime.Simulation.RemoteDriven.World != null || _runtime.Simulation.Confirmed.World != null)
            {
                if (_editorConfigReload != null) CloseEditorConfigReload();
                return;
            }

            if (!_editorConfigReloadAttempted && session.TryGetWorld(out var world) && world.Services != null)
            {
                _editorConfigReloadAttempted = true;
                try
                {
                    _phaseCtx.Features.TryGet(out BattlePresentationSessionContext presentation);
                    _editorConfigReload = new MobaLocalBattleConfigReload(world.Services, presentation: presentation);
                }
                catch (Exception error) { Log.Warning("[战斗配置热重载] " + error.Message); }
            }
            _editorConfigReload?.BeforeTick(UnityEngine.Time.realtimeSinceStartupAsDouble);
        }

        private void CloseEditorConfigReload()
        {
            _editorConfigReload?.Dispose();
            _editorConfigReload = null;
            _editorConfigReloadAttempted = false;
        }

        internal IBattleBootstrapper EditorBootstrapper => _bootstrapper;

        internal bool TryGetEditorBattleServices(out IWorldResolver services)
        {
            services = _ctx != null && _ctx.TryGetRuntimeWorld(out var world) ? world.Services : null;
            return services != null;
        }

        private void TryInstallEditorPlayModeStopHook()
        {
            if (_editorPlayModeHookActive) return;

            if (!_editorPlayModeHookInstalled)
            {
                UnityEditor.EditorApplication.playModeStateChanged += OnEditorPlayModeStateChanged;
                _editorPlayModeHookInstalled = true;
            }

            _editorPlayModeHookActive = true;
        }

        private void TryUninstallEditorPlayModeStopHook()
        {
            _editorPlayModeHookActive = false;
        }

        private void OnEditorPlayModeStateChanged(UnityEditor.PlayModeStateChange state)
        {
            if (!_editorPlayModeHookActive) return;

            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
            {
                CloseEditorConfigReload();
                try
                {
                    _ = ObserveEditorStopAsync(Task.WhenAll(
                        StopGatewayRoomPreparationAsync(),
                        StopSessionAsync()));
                }
                catch (Exception ex)
                {
                    Log.Exception(ex, "[BattleSessionFeature] Stop on play mode exit failed");
                }
            }
        }

        private static async Task ObserveEditorStopAsync(Task stopTask)
        {
            try
            {
                await (stopTask ?? Task.CompletedTask);
            }
            catch (Exception exception)
            {
                Log.Exception(exception, "[BattleSessionFeature] Stop on play mode exit failed");
            }
        }
#endif
    }
}
