using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using FrameSnapshotDispatcher = AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 显式有限配方的主视图适配：仅本地角色姿态和已准入的本地计时 Buff 取候选，
    /// 远端角色、生命和其余表现保持权威。完整活动集按同一实例键覆盖，拒绝及到期自然撤下。
    /// </summary>
    internal sealed class StateSyncPredictionPresentation
    {
        private readonly BattleContext _context;
        private readonly LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> _session;
        private readonly PredictionViewBridge _bridge;
        private byte[] _decodedBaseline;
        private MobaPresentationCueSnapshotEntry[] _authority;
        private byte[] _lastPublishedBaseline;
        private FrameSnapshotDispatcher _lastDispatcher;
        private long _lastRoutingGeneration;
        private LocalStateSyncBattleCastWorld _lastCandidate;
        private int _lastTick = -1;

        internal StateSyncPredictionPresentation(BattleContext context,
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session)
        {
            _context = context;
            _session = session;
            _bridge = new PredictionViewBridge(context.EntityWorld, context.EntityLookup);
        }

        internal void Present(AuthoritativeStateRecoveryRuntime recovery)
        {
            _session.UsageTrace?.Record("Present:Enter", _session.ClockTick);
            if (!ReferenceEquals(recovery.HostedBattleCast, _session) ||
                recovery.CommittedTiming is not { } committed || committed.Generation != _session.Scope.Generation ||
                _context.FrameSnapshots == null) return;
            var candidate = _session.HasPrediction ? _session.PublishedWorld as LocalStateSyncBattleCastWorld : null;
            if (candidate != null)
                _bridge.SyncLocalPlayer(candidate.ResolveViewProjection(recovery.ResolveCommittedProjection), _session.Scope.ActorId);
            TryPublishCues(recovery);
        }

        /// <summary>
        /// 提交与表现更新共用一个完整基线出口；返回真也包含已发布或本次没有载荷的情形。
        /// 无法匹配当前绑定时由宿主发布权威载荷，不让诊断时钟异常阻塞权威表现。
        /// </summary>
        internal bool TryPublishCues(AuthoritativeStateRecoveryRuntime recovery)
        {
            if (!ReferenceEquals(recovery.HostedBattleCast, _session) ||
                recovery.CommittedTiming is not { } committed || committed.Generation != _session.Scope.Generation ||
                _context.FrameSnapshots is not { } dispatcher) return false;
            var baseline = recovery.CommittedCueBaseline;
            if (baseline == null || baseline.Length == 0) return true;
            var candidate = _session.HasPrediction ? _session.PublishedWorld as LocalStateSyncBattleCastWorld : null;
            var tick = candidate == null ? committed.Tick : _session.ClockTick;
            if (ReferenceEquals(_lastPublishedBaseline, baseline) && ReferenceEquals(_lastDispatcher, dispatcher) &&
                _lastRoutingGeneration == _context.SnapshotRoutingGeneration &&
                ReferenceEquals(_lastCandidate, candidate) && _lastTick == tick) return true;
            MobaPresentationCueSnapshotEntry[] predicted = null;
            /* 完整名单恢复包含计时 Buff；单角色或未知覆盖不得替换整个本地 Buff 域。 */
            if (candidate?.PublishedRoster != null &&
                candidate.ProjectionWorld?.Services.TryResolve<MobaPresentationCueSnapshotService>(out var cues) == true &&
                cues.TryCaptureStateSyncBaseline(new FrameIndex(_session.ClockTick), out var snapshot))
                predicted = MobaPresentationCueSnapshotCodec.Deserialize(snapshot.Payload);
            var payload = baseline;
            if (predicted != null)
            {
                if (!ReferenceEquals(_decodedBaseline, baseline))
                {
                    _authority = MobaPresentationCueSnapshotCodec.Deserialize(baseline);
                    _decodedBaseline = baseline;
                }
                payload = MobaPresentationCueSnapshotCodec.Serialize(Merge(_authority, predicted, _session.Scope.ActorId, coversLocalBuffs: true));
            }
            /* 派发仍经过原始帧、快照及类型化订阅；先记发布点，避免订阅方重入时重复发布。 */
            _lastPublishedBaseline = baseline;
            _lastDispatcher = dispatcher;
            _lastRoutingGeneration = _context.SnapshotRoutingGeneration;
            _lastCandidate = candidate;
            _lastTick = tick;
            try
            {
                dispatcher.Feed(new FramePacket(_context.RuntimeWorldId, new FrameIndex(committed.Tick), null,
                    new WorldStateSnapshot(MobaOpCodes.Snapshot.PresentationCue, payload)));
            }
            catch
            {
                _lastPublishedBaseline = null;
                throw;
            }
            return true;
        }

        /// <summary>
        /// 只替换完整候选覆盖的本地 Buff 域，保留权威基线结束标记及其他域。
        /// </summary>
        internal static MobaPresentationCueSnapshotEntry[] Merge(MobaPresentationCueSnapshotEntry[] authority,
            MobaPresentationCueSnapshotEntry[] predicted, int localActor, bool coversLocalBuffs)
        {
            if (predicted == null || !coversLocalBuffs) return authority;
            var entries = new List<MobaPresentationCueSnapshotEntry>();
            foreach (var entry in authority)
                if (entry.SnapshotKind != (int)PresentationCueSnapshotKind.ActiveBaselineEnd &&
                    !(entry.TargetActorId == localActor && entry.Domain == (int)PresentationCueDomain.Buff)) entries.Add(entry);
            foreach (var entry in predicted)
                if (entry.TargetActorId == localActor && entry.Domain == (int)PresentationCueDomain.Buff &&
                    entry.SnapshotKind == (int)PresentationCueSnapshotKind.ActiveBaseline) entries.Add(entry);
            foreach (var entry in authority)
                if (entry.SnapshotKind == (int)PresentationCueSnapshotKind.ActiveBaselineEnd) entries.Add(entry);
            return entries.ToArray();
        }
    }
}
