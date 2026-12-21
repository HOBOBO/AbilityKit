using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    public sealed partial class BattleSessionFeature
    {
        private StateSyncPredictionPresentation _stateSyncPredictionPresentation;
    }

    /// <summary>
    /// 显式有限配方的主视图适配：仅本地角色姿态和已准入的本地计时 Buff 取候选，
    /// 远端角色、生命和其余表现保持权威。完整活动集按同一实例键覆盖，拒绝及到期自然撤下。
    /// </summary>
    internal sealed class StateSyncPredictionPresentation
    {
        private readonly BattleContext _context;
        private readonly LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> _session;
        private readonly PredictionViewBridge _bridge;
        private long _lastSnapshot;
        private int _lastTick = -1;
        private bool _wasPredicted;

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
                _bridge.SyncLocalPlayer(new LocalStateSyncConfirmedHealthProjection(
                    candidate.ResolveViewProjection(recovery.ResolveCommittedProjection), recovery.ResolveCommittedProjection), _session.Scope.ActorId);
            if (_lastSnapshot == committed.SnapshotId && _lastTick == _session.ClockTick && _wasPredicted == (candidate != null)) return;
            _lastSnapshot = committed.SnapshotId; _lastTick = _session.ClockTick; _wasPredicted = candidate != null;
            var baseline = recovery.CommittedCueBaseline;
            if (baseline == null) return;
            var authority = MobaPresentationCueSnapshotCodec.Deserialize(baseline);
            MobaPresentationCueSnapshotEntry[] predicted = null;
            if (candidate?.ProjectionWorld?.Services.TryResolve<MobaPresentationCueSnapshotService>(out var cues) == true &&
                cues.TryCaptureStateSyncBaseline(new FrameIndex(_session.ClockTick), out var snapshot))
                predicted = MobaPresentationCueSnapshotCodec.Deserialize(snapshot.Payload);
            var merged = Merge(authority, predicted, _session.Scope.ActorId);
            _context.FrameSnapshots.Feed(new FramePacket(_context.RuntimeWorldId, new FrameIndex(committed.Tick), null,
                new WorldStateSnapshot(MobaOpCodes.Snapshot.PresentationCue, MobaPresentationCueSnapshotCodec.Serialize(merged))));
        }

        /// <summary>
        /// 只替换完整候选覆盖的本地 Buff 域，保留权威基线结束标记及其他域。
        /// </summary>
        internal static MobaPresentationCueSnapshotEntry[] Merge(MobaPresentationCueSnapshotEntry[] authority,
            MobaPresentationCueSnapshotEntry[] predicted, int localActor)
        {
            if (predicted == null) return authority;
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
