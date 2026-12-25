using System;
using System.Threading.Tasks;
using AbilityKit.Ability.World;
using AbilityKit.Game.Flow.Battle.ViewEvents;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    public sealed partial class BattleSessionFeature
    {
        internal AuthoritativeStateRecoveryRuntime HostedStateSyncRecovery => _runtime.Recovery;
        void ISessionPlanHost.ValidateModulesForPlan(BattleStartPlan plan) =>
            SessionSubFeaturePipeline.ValidateCapabilitiesForPlan(
                _sessionModuleIds, plan, _sessionModuleCapabilities);

        Task ISessionPlanHost.StartSessionAsync() => StartPlannedSessionAsync();

        Task ISessionPlanHost.StopSessionAsync() => StopSessionAsync();

        void ISessionPlanHost.ApplyAutoPlanActions() => ApplyAutoPlanActions();

        bool ISessionPlanHost.InvokeSubFeaturesPlanBuilt() => InvokeSubFeaturesPlanBuilt();

        void ISessionPlanHost.NotifySessionStarted(BattleStartPlan plan) => _eventsCtrl.NotifySessionStarted(this, plan);

        void ISessionPlanHost.NotifySessionFailed(System.Exception exception) => _eventsCtrl.NotifySessionFailed(this, exception);

        bool ISessionTickLoopPort.HasSession => _session != null;

        float ISessionTickLoopPort.FixedDeltaSeconds =>
            GetFixedDeltaSeconds();

        private GatewayClockSynchronizer _hudClock;
        private object _hudClockTransport;

        private void StopHudClock()
        {
            _hudClock?.Dispose();
            _hudClock = null;
            _hudClockTransport = null;
        }

        void ISessionTickLoopPort.TickTransport(float elapsedSeconds)
        {
            var transport = _session?.NetworkTransport;
            transport?.Tick(elapsedSeconds);
            if (_plan.HostMode != BattleHostMode.GatewayRemote || _runtime.LockstepRecovery.IsPaused ||
                transport?.IsAuthenticated != true ||
                _runtime.Recovery.HasNetworkPredictionBinding || _state.GatewayRoomTimeSync.HasClockSync)
            {
                StopHudClock();
                return;
            }
            if (ReferenceEquals(_hudClockTransport, transport)) return;
            StopHudClock();
            _hudClock = new GatewayClockSynchronizer();
            var timing = _plan.TimeSync;
            var options = new BattleStartPlanTimeSyncOptions(
                AbilityKit.Protocol.Moba.GatewayTimeSync.OpCodes.TimeSync, timing.IntervalMs, timing.Alpha, timing.TimeoutMs, timing.IdealFrameSafetyConstMarginFrames, timing.IdealFrameSafetyRttFactor, timing.IdealFrameSafetyMinMarginFrames, timing.IdealFrameSafetyMaxMarginFrames);
            _hudClock.Start(new AuthoritativeStateRecoveryRuntime.StateSyncBattleClockClient(transport), options, null, null);
            _hudClockTransport = transport;
        }

        void ISessionTickLoopPort.TickSimulationFrame(
            float fixedDeltaSeconds)
        {
#if UNITY_EDITOR
            TickEditorConfigReload();
#endif
            _session.Tick(fixedDeltaSeconds);
#if UNITY_EDITOR
            _editorConfigReload?.AfterTick();
#endif
            if (_plan.UsesStateSyncAuthority) _runtime.Recovery.TickHostedBattleCast();
        }

        /// <summary>
        /// 给已启动的状态同步宿主接入本地类型化输入和候选装配，不启用线上预测。
        /// 可独立记录候选的角色姿态，不要求开放移动输入或移动截面。
        /// </summary>
        internal LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>
            AttachHostedLocalBattleCast(in LocalStateSyncCastScope scope, Func<EntitasWorld> createWorld,
                Func<int, (SkillInputEvent? Press, (long Sequence, float Dx, float Dz)? Move)> readInput,
                bool observeCastProgress = false, bool movementEnabled = false, int projectileMask = 0,
                bool observeActorPose = false, Func<EntitasWorld> createEmptyRosterWorld = null)
        {
            if (!_plan.UsesStateSyncAuthority || _ctx == null || _session == null)
                throw new InvalidOperationException("本地战斗候选需要已启动的状态同步宿主。");
            if (readInput == null) throw new ArgumentNullException(nameof(readInput));
            var recovery = _runtime.Recovery;
            var session = recovery.AttachLocalBattleCast(in scope, GetFixedDeltaSeconds(), createWorld,
                observeCastProgress, movementEnabled, projectileMask, observeActorPose, createEmptyRosterWorld);
            recovery.BindHostedBattleCast(session, readInput);
            return session;
        }

        /// <summary>
        /// 显式用常规 HUD 点击驱动本地战斗候选。只接 Press，不走客户端传输，不开启普通对局预测。
        /// </summary>
        internal LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>
            AttachHostedLocalHudBattleCast(in LocalStateSyncCastScope scope, Func<EntitasWorld> createWorld,
                bool observeCastProgress = false)
        {
            if (!_plan.UsesStateSyncAuthority || _plan.RunModeOptions.EnableInputReplay || _ctx == null || _session == null)
                throw new InvalidOperationException("HUD 预测需要已启动且未启用输入回放的状态同步宿主。");
            var recovery = _runtime.Recovery;
            var session = recovery.AttachLocalBattleCast(in scope, GetFixedDeltaSeconds(), createWorld, observeCastProgress);
            recovery.BindHostedHudBattleCast(session);
            return session;
        }

        /// <summary>
        /// 正式网络 HUD 的显式有限配方装配。调用方提供已协商版本、指纹与独立世界工厂；
        /// 不向普通英雄或 FrameSync 自动开放预测，也不以 GM 开关代替预测准入。
        /// </summary>
        internal LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>
            AttachHostedNetworkHudBattleCast(in LocalStateSyncCastScope scope, Func<EntitasWorld> createWorld,
                string fingerprint, int firstSlot, int secondSlot, int negotiatedVersion, int projectileMask,
                bool movementEnabled, double safetySeconds)
        {
            if (!_plan.UsesStateSyncAuthority || !_plan.Gateway.UseScopedStateSyncInput ||
                !_plan.Gateway.UseStateSyncSkillRecovery || _ctx == null || _session?.NetworkTransport == null ||
                _plan.RunModeOptions.EnableInputReplay || negotiatedVersion is not (3 or 4) ||
                _plan.Gateway.UseStateSyncInputBatch != (negotiatedVersion == 4))
                throw new InvalidOperationException("网络预测需要显式的状态同步技能恢复会话与完整协商。");
            var interval = _plan.TimeSync.IntervalMs > 0 ? _plan.TimeSync.IntervalMs / 1000d : 1d;
            var options = new LocalStateSyncPredictionClock.Options(GetFixedDeltaSeconds(), safetySeconds, interval);
            var recovery = _runtime.Recovery;
            var session = recovery.AttachLocalBattleCast(in scope, GetFixedDeltaSeconds(), createWorld,
                movementEnabled: movementEnabled, projectileMask: projectileMask, observeActorPose: true);
            try
            {
                recovery.BindHostedBattleCast(session, _ => default);
                recovery.BindNetworkSkillRecovery(session, fingerprint, firstSlot, secondSlot, negotiatedVersion);
                recovery.BindNetworkHudBattleInput(session, in options, _session.NetworkTransport,
                    _plan.Gateway.BattleId, GatewayRoomPreparationHelper.ResolveJoinRoomId(_plan),
                    negotiatedVersion, _unityDispatcher);
                recovery.BindNetworkPredictionRoundTripSource(session,
                    new AuthoritativeStateRecoveryRuntime.StateSyncBattleClockClient(_session.NetworkTransport, DispatchTrace), _plan.TimeSync);
                recovery.SetNetworkHudRebind(next => AttachHostedNetworkHudBattleCast(in next, createWorld,
                    fingerprint, firstSlot, secondSlot, negotiatedVersion, projectileMask, movementEnabled, safetySeconds));
                recovery.BindPredictionPresentation(session);
                return session;
            }
            catch
            {
                recovery.RetireFailedNetworkBinding(session);
                throw;
            }
        }

        /// <summary>
        /// 离线投递绑定同一权威快照的截面和证明；过期会话不能提交快照。
        /// </summary>
        internal LocalStateSyncCastResult DeliverHostedLocalBattleSnapshot(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            in GatewayStateSyncSnapshot snapshot, in LocalStateSyncCastStamp stamp, in LocalStateSyncCastEconomy economy,
            LocalStateSyncCastTerminalProof? terminal, in LocalStateSyncBattleCastCoverage coverage,
            LocalStateSyncProjectileCut projectile = null)
        {
            var recovery = _runtime.Recovery;
            return session != null && ReferenceEquals(recovery.HostedBattleCast, session)
                ? recovery.CommitLocalBattleCastSnapshot(session, in snapshot, in stamp, in economy,
                    terminal, in coverage, projectile)
                : LocalStateSyncCastResult.Ignored;
        }

        /// <summary>
        /// 为本地场景打开确认伤害表现，保持已有线上表现路由不变。
        /// </summary>
        internal void BindHostedLocalConfirmedDamage(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            Guid eventStream, BattleViewEventSink sink)
        {
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            _runtime.Recovery.BindHostedConfirmedDamage(session, eventStream, sink.OnConfirmedStateSyncDamage,
                () => sink.SetConfirmedStateSyncDamage(false));
            sink.SetConfirmedStateSyncDamage(true);
        }

        /// <summary>
        /// 投递已由本地权威产生的类型化事件，不写生命值或驱动候选。
        /// </summary>
        internal bool DeliverHostedLocalConfirmedDamage(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            in LocalStateSyncConfirmedDamage damage) => _runtime.Recovery.DeliverHostedConfirmedDamage(session, in damage);

        void ISessionTickLoopPort.TickRemoteDrivenSimulation(
            float deltaTime) =>
            TickRemoteDrivenLocalSim(deltaTime);

        void ISessionTickLoopPort.TickConfirmedSimulation(
            float deltaTime) =>
            TickConfirmedAuthorityWorldSim(deltaTime);

        private void TickStateSyncPrediction()
        {
            if (_plan.UsesStateSyncAuthority)
                _runtime.Recovery.TickNetworkBattleCastUpdate();
        }

#if UNITY_EDITOR
        internal event Action StateComparisonPresented;
#endif

        void ISessionTickLoopPort.TickPresentation(float deltaTime)
        {
            TickRemoteInterpolation(deltaTime);
            if (_plan.UsesStateSyncAuthority)
            {
                _runtime.Recovery.PresentPrediction();
                RefreshStateComparison();
            }
            else if (ComparisonRequested && _plan.UsesSettledFrames) ShowFrameSyncComparisonViews();
            _runtime.Presentation.SyncProjectionViews(suspendStateComparison: _plan.UsesStateSyncAuthority &&
                _comparisonSession != null && _runtime.Recovery.HostedBattleCast?.HasPrediction != true);
#if UNITY_EDITOR
            if (_plan.UsesStateSyncAuthority && ComparisonRequested) StateComparisonPresented?.Invoke();
#endif
        }
    }

}
