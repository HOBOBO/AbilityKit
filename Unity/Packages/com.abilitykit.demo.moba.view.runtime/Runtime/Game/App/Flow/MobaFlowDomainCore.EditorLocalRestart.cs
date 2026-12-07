#if UNITY_EDITOR
using System;
using System.Threading.Tasks;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.World.DI;
using UnityEngine;

namespace AbilityKit.Game.Flow
{
    internal sealed partial class MobaFlowDomainCore
    {
        private MobaBattleFlowProfile _editorRestartProfile;
        private EditorLocalRestart _editorRestart;

        internal bool IsEditorLocalRestartPending => _editorRestart != null;

        internal bool CanRestartEditorLocalBattle(out string reason)
        {
            if (_editorRestart != null) reason = "本地战斗正在应用配置。";
            else if (_isShutdown || _isFaulted || _exitCoordinator.IsPending ||
                _activeRoot != MobaRootState.Battle || _activeBattle != MobaBattleState.InMatch)
                reason = "请先在当前 Unity Play Mode 进入本地战斗。";
            else if (!IsEditorRestartable(_battleScopeManager.EditorSession)) reason = "仅支持本地快速进入的普通对局；不支持房间、录制或回放。";
            else { reason = null; return true; }
            return false;
        }

        internal static bool IsEditorRestartable(in BattleStartPlan plan) => plan.HasCanonicalLaunchSpec &&
            plan.HostMode == BattleHostMode.Local &&
            (plan.LaunchSpec.AuthorityMode == MobaBattleLaunchAuthorityMode.LocalAuthority ||
             plan.LaunchSpec.AuthorityMode == MobaBattleLaunchAuthorityMode.ClientPrediction) &&
            plan.LaunchSpec.LaunchMode == MobaBattleLaunchMode.ViewFastEnter &&
            plan.RunModeOptions.RunMode == BattleRunMode.Normal && !plan.RunModeOptions.EnableInputRecording && !plan.RunModeOptions.EnableInputReplay;

        private static bool IsEditorRestartable(BattleSessionFeature session) => session != null && IsEditorRestartable(session.Plan) &&
            (session.EditorBootstrapper is ConfiguredBattleBootstrapper || session.EditorBootstrapper is TestBattleBootstrapper ||
             session.EditorBootstrapper is EditorLocalRestartPlan);

        internal Task<string> RestartEditorLocalBattle(Action<IWorldResolver> preflight, Func<IWorldResolver, string> verify)
        {
            if (!CanRestartEditorLocalBattle(out var reason)) throw new InvalidOperationException(reason);
            if (preflight == null || verify == null) throw new ArgumentNullException(preflight == null ? nameof(preflight) : nameof(verify));
            var session = _battleScopeManager.EditorSession;
            if (!session.TryGetEditorBattleServices(out var services)) throw new InvalidOperationException("本地战斗配置尚未就绪。");
            preflight(services);
            _editorRestart = new EditorLocalRestart(session, _editorRestartProfile, verify);
            var completion = _editorRestart.Completion.Task;
            ReturnToBoot();
            return completion;
        }

        private void AdvanceEditorLocalRestart()
        {
            var request = _editorRestart;
            if (request == null) return;
            try
            {
                if (_isFaulted || _isShutdown) throw new InvalidOperationException($"战斗宿主不可用（{_battleExitKind}）。");
                if (Time.realtimeSinceStartupAsDouble > request.Deadline) throw new TimeoutException("等待本地战斗重开超时。");
                if (!request.EnterRequested)
                {
                    if (_activeRoot == MobaRootState.Battle || _exitCoordinator.IsPending) return;
                    EnterBattle(request.Bootstrapper, request.Profile);
                    request.EnterRequested = true;
                    return;
                }
                if (_battleEntryState == MobaBattleEntryState.Rejected) throw new InvalidOperationException(_battleEntryRejection);
                if (_battleExitKind != MobaBattleExitKind.None) throw new InvalidOperationException($"新对局未能就绪（{_battleExitKind}）。");
                if (_activeRoot != MobaRootState.Battle || _activeBattle != MobaBattleState.InMatch) return;
                var newSession = _battleScopeManager.EditorSession;
                if (newSession == null || ReferenceEquals(request.PreviousSession, newSession) ||
                    !newSession.TryGetEditorBattleServices(out var services)) return;
                if (!IsEditorRestartable(newSession)) throw new InvalidOperationException("新对局不是受支持的本地战斗。");
                CompleteEditorLocalRestart(request.Verify(services), null);
            }
            catch (Exception error)
            {
                CompleteEditorLocalRestart(null, error.Message);
            }
        }

        private void CompleteEditorLocalRestart(string revision, string error)
        {
            var request = _editorRestart;
            _editorRestart = null;
            if (request == null) return;
            if (error == null) request.Completion.TrySetResult(revision);
            else request.Completion.TrySetException(new InvalidOperationException(error));
        }

        private sealed class EditorLocalRestart
        {
            internal readonly BattleSessionFeature PreviousSession;
            internal readonly EditorLocalRestartPlan Bootstrapper;
            internal readonly MobaBattleFlowProfile Profile;
            internal readonly Func<IWorldResolver, string> Verify;
            internal readonly double Deadline = Time.realtimeSinceStartupAsDouble + 60;
            internal readonly TaskCompletionSource<string> Completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal bool EnterRequested;

            internal EditorLocalRestart(BattleSessionFeature session, MobaBattleFlowProfile profile, Func<IWorldResolver, string> verify)
            {
                PreviousSession = session;
                Bootstrapper = new EditorLocalRestartPlan(session.Plan, (session.EditorBootstrapper as IBattleStartConfigProvider)?.Config);
                Profile = profile;
                Verify = verify;
            }
        }

        private sealed class EditorLocalRestartPlan : IBattleBootstrapper, IBattleFlowModeProvider, IBattleStartConfigProvider
        {
            private readonly BattleStartPlan _plan;
            public BattleStartConfig Config { get; }
            public string FlowHostMode => nameof(BattleHostMode.Local);

            internal EditorLocalRestartPlan(BattleStartPlan plan, BattleStartConfig config)
            {
                _plan = plan;
                Config = config;
            }

            public BattleStartPlan Build() => _plan;
        }
    }
}
#endif
