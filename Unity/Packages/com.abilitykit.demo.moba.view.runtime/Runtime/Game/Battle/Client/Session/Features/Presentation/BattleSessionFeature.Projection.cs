using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Network.Battle.Projection;
using UnityEngine;

namespace AbilityKit.Game.Flow
{
    public sealed partial class BattleSessionFeature
    {
        private BattleWorldProjectionViewSource _confirmedProjectionSource;
        private BattleWorldProjectionViewSource _snapshotAuthorityProjectionSource;
        private BattleWorldProjectionViewSource _spectatorProjectionSource;
        private BattleWorldProjectionViewSource _replayProjectionSource;
        private string _spectatorPresentationInstanceId;
        private string _replayPresentationInstanceId;

        public bool FrameSyncComparisonViewsCreated => _runtime.Presentation.FrameSyncComparisonViewsCreated;

        private object _comparisonSession;
        internal bool ComparisonRequested { get; private set; }

        internal void SetSettledStepObserver(System.Action<int, int, bool> observer)
        {
            if (_plan.UsesSettledFrames) _runtime.Simulation.SettledStepObserver = observer;
        }

        internal bool CanTogglePrediction => _plan.UsesStateSyncAuthority
            ? _runtime.Recovery.HasNetworkPredictionBinding
            : _plan.UsesSettledFrames && _plan.Authority.EnableClientPrediction;

        internal bool PredictionRequested => _plan.UsesStateSyncAuthority
            ? !_runtime.Recovery.NetworkPredictionPaused
            : !_runtime.Simulation.PredictionPaused;

        internal bool PredictionActive => CanTogglePrediction && PredictionRequested &&
            (!_plan.UsesStateSyncAuthority || _runtime.Recovery.HostedBattleCast?.HasPrediction == true);

        internal double? NetworkRttSeconds => _runtime.LockstepRecovery.IsPaused ||
            _session?.NetworkTransport?.IsAuthenticated != true ? null :
            _runtime.Recovery.NetworkRttSeconds ?? (_hudClock?.Estimate is { HasClockSync: true } sample
                ? sample.RttSecondsEwma : _state.GatewayRoomTimeSync.HasClockSync ? _state.GatewayRoomTimeSync.RttSecondsEwma : (double?)null);

        internal void SetPredictionRequested(bool enabled)
        {
            if (!CanTogglePrediction || PredictionRequested == enabled) return;
            if (_plan.UsesStateSyncAuthority) _runtime.Recovery.SetNetworkPredictionPaused(!enabled);
            else _runtime.Simulation.PredictionPaused = !enabled;
        }

        internal static BattleSessionFeature ResolveComparisonSession(BattleContext context)
        {
            if (context == null) return null;
            if (Battle.Replay.BattleReplayControlProvider.TryGet(context.Plan.World.WorldId, out var control) &&
                control is BattleSessionFeature scoped && ReferenceEquals(scoped._ctx, context)) return scoped;
            var current = Battle.Replay.BattleReplayControlProvider.Current as BattleSessionFeature;
            return current != null && ReferenceEquals(current._ctx, context) ? current : null;
        }

        internal string ComparisonStatus
        {
            get
            {
                if (!ComparisonRequested) return "disabled";
                if (!_plan.UsesStateSyncAuthority) return FrameSyncComparisonViewsCreated ? "paired" : "no confirmed world";
                if (_runtime.Recovery.PendingStateImport) return "import pending";
                if (_runtime.Recovery.HostedBattleCast?.HasPrediction != true) return "no candidate";
                if (_comparisonSession == null) return "waiting for presentation tick";
                return TryReadComparison(out _, out _) ? "paired" : "waiting for paired actors";
            }
        }

        internal bool TryReadComparison(out int predictionFrame, out int confirmedFrame) =>
            _runtime.Presentation.TryReadComparison(_plan.UsesStateSyncAuthority, out predictionFrame, out confirmedFrame);

        internal bool TryGetComparisonContexts(out BattleContext prediction, out BattleContext confirmed) =>
            _runtime.Presentation.TryGetComparisonContexts(_plan.UsesStateSyncAuthority, out prediction, out confirmed);

        internal bool TryGetComparisonModel(BattleContext context, int actorId, out GameObject model, out string reason) =>
            _runtime.Presentation.TryGetComparisonModel(context, actorId, out model, out reason);

        internal void SetComparisonRequested(bool enabled)
        {
            ComparisonRequested = enabled;
            if (!enabled)
            {
                _comparisonSession = null;
                _runtime.Simulation.ComparisonHistory = null;
                _runtime.Presentation.HideComparisonViews(_plan.UsesStateSyncAuthority, _plan.World.WorldId);
            }
            else if (!_plan.UsesStateSyncAuthority) ShowFrameSyncComparisonViews();
        }

        private void RefreshStateComparison()
        {
            if (!ComparisonRequested) return;
            var hosted = _runtime.Recovery.HostedBattleCast;
            if (_runtime.Recovery.PendingStateImport || !ReferenceEquals(hosted, _comparisonSession))
            {
                if (_comparisonSession != null) _runtime.Presentation.HideComparisonViews(true, _plan.World.WorldId);
                _comparisonSession = null;
                if (_runtime.Recovery.PendingStateImport) return;
            }
            if (hosted?.HasPrediction != true) return;
            if (_comparisonSession != null && TryReadComparison(out _, out _)) return;
            _comparisonSession = hosted;
            _runtime.Presentation.ShowComparisonViews(true, _plan.World.WorldId, _ctx, _flow, DestroyEntityTree,
                CreateHostedStateSyncPredictionProjectionSource, ResolveStateSyncAuthorityProjectionSource);
        }

        private void ShowFrameSyncComparisonViews()
        {
            if (_plan.UsesSettledFrames)
            {
                if (!ComparisonRequested || !_plan.Authority.EnableClientPrediction || _ctx == null || _flow == null) return;
                var simulation = _runtime.Simulation;
                if (simulation.RemoteDriven.World == null) return;
                var history = simulation.ComparisonHistory ??= new SettledComparisonHistory(simulation.RemoteDriven.World.Id);
                if (!history.TryGetProjection(out _, out _))
                {
                    if (FrameSyncComparisonViewsCreated) _runtime.Presentation.HideComparisonViews(false, _plan.World.WorldId);
                    return;
                }
                if (!FrameSyncComparisonViewsCreated)
                    _runtime.Presentation.ShowFrameSyncComparisonViews(_plan.World.WorldId, _ctx, _flow, DestroyEntityTree,
                        ResolveFrameSyncPredictionProjectionSource, () => history);
                return;
            }
            if (_plan.Sync.SyncMode != BattleSyncMode.Lockstep ||
                !_plan.Authority.EnableClientPrediction ||
                !_plan.Authority.EnableConfirmedAuthorityWorld ||
                _runtime.Simulation.RemoteDriven.World == null ||
                _runtime.Simulation.Confirmed.World == null ||
                _ctx == null || _flow == null)
                return;

            ComparisonRequested = true;
            _runtime.Presentation.ShowFrameSyncComparisonViews(_plan.World.WorldId, _ctx, _flow, DestroyEntityTree,
                ResolveFrameSyncPredictionProjectionSource, ResolveFrameSyncConfirmedProjectionSource);
        }

        public bool ShowConfirmedView(string instanceId, Vector3 worldOffset,
            BattleProjectionViewCapabilities capabilities = BattleProjectionViewCapabilities.Actors,
            Camera camera = null)
        {
            var source = _plan.UsesStateSyncAuthority
                ? ResolveStateSyncAuthorityProjectionSource()
                : ResolveFrameSyncConfirmedProjectionSource();
            return source != null && ShowWorldView(instanceId, BattleProjectionViewRole.Confirmed,
                source, worldOffset, capabilities, camera);
        }

        private BattleWorldProjectionViewSource ResolveFrameSyncConfirmedProjectionSource()
        {
            if (!_plan.Authority.EnableConfirmedAuthorityWorld ||
                _runtime.Simulation.Confirmed.World == null) return null;

            var worldId = ConfirmedAuthorityWorldId.Create(_plan);
            if (_confirmedProjectionSource == null ||
                !_confirmedProjectionSource.WorldId.Equals(worldId))
                _confirmedProjectionSource = new BattleWorldProjectionViewSource(
                    worldId, () => _runtime.Simulation.Confirmed.World,
                    () => _runtime.Simulation.ConfirmedLastTickedFrame);
            return _confirmedProjectionSource;
        }

        /// <summary>
        /// 权威对照与本地录制共用已提交世界的 Actor 投影及权威 Tick。
        /// </summary>
        internal BattleWorldProjectionViewSource ResolveStateSyncAuthorityProjectionSource()
        {
            var world = ResolveSnapshotAuthorityProjectionWorld();
            if (world == null) return null;
            if (_snapshotAuthorityProjectionSource == null || !_snapshotAuthorityProjectionSource.WorldId.Equals(world.Id))
                _snapshotAuthorityProjectionSource = new BattleWorldProjectionViewSource(
                    world.Id, ResolveSnapshotAuthorityProjectionWorld,
                    () => _runtime.Simulation.RemoteDrivenLastTickedFrame,
                    () => _runtime.Recovery?.ResolveCommittedProjection());
            return _snapshotAuthorityProjectionSource;
        }

        private IWorld ResolveSnapshotAuthorityProjectionWorld() =>
            _plan.UsesStateSyncAuthority && _runtime.Recovery?.PendingStateImport == false
                ? _runtime.Simulation.RemoteDriven.World : null;

        public bool ShowSpectatorView(string instanceId, Vector3 worldOffset,
            BattleProjectionViewCapabilities capabilities = BattleProjectionViewCapabilities.Actors,
            Camera camera = null)
        {
            var world = _runtime.Spectator.World;
            if (!_runtime.Spectator.IsSpectating || world == null ||
                _spectatorPresentationInstanceId != null) return false;

            _spectatorProjectionSource = new BattleWorldProjectionViewSource(
                world.Id, () => _runtime.Spectator.World,
                () => _runtime.Spectator.Driver?.CurrentFrame ?? 0);
            if (!ShowWorldView(instanceId, BattleProjectionViewRole.Spectator,
                    _spectatorProjectionSource, worldOffset, capabilities, camera))
            {
                _spectatorProjectionSource = null;
                return false;
            }

            _spectatorPresentationInstanceId = instanceId;
            return true;
        }

        public bool ShowReplayView(string instanceId, Vector3 worldOffset,
            BattleProjectionViewCapabilities capabilities = BattleProjectionViewCapabilities.Actors,
            Camera camera = null)
        {
            var world = _runtime.Replay.World;
            if (!_runtime.Replay.IsActive || world == null ||
                _replayPresentationInstanceId != null) return false;

            _replayProjectionSource = new BattleWorldProjectionViewSource(
                world.Id, () => _runtime.Replay.World,
                () => _runtime.Replay.CurrentFrame);
            if (!ShowWorldView(instanceId, BattleProjectionViewRole.Replay,
                    _replayProjectionSource, worldOffset, capabilities, camera))
            {
                _replayProjectionSource = null;
                return false;
            }

            _replayPresentationInstanceId = instanceId;
            return true;
        }

        public void HideSpectatorView()
        {
            var id = _spectatorPresentationInstanceId;
            _spectatorPresentationInstanceId = null;
            _spectatorProjectionSource = null;
            if (id != null) _runtime.Presentation.RemoveProjectionView(id);
        }

        public void HideReplayView()
        {
            var id = _replayPresentationInstanceId;
            _replayPresentationInstanceId = null;
            _replayProjectionSource = null;
            if (id != null) _runtime.Presentation.RemoveProjectionView(id);
        }

        private bool ShowWorldView(string instanceId, BattleProjectionViewRole role,
            IBattleProjectionViewSource source, Vector3 worldOffset,
            BattleProjectionViewCapabilities capabilities, Camera camera)
        {
            if ((HasActiveBattleView() || _runtime.Presentation.ProjectionViewCount > 0) &&
                worldOffset == Vector3.zero)
                return false;

            var permissions = BattleProjectionPermission.None;
            if (_plan.Authority.EnableClientPrediction)
                permissions |= BattleProjectionPermission.Prediction;
            if (_plan.Authority.EnableConfirmedAuthorityWorld)
                permissions |= BattleProjectionPermission.Confirmed;
            if (_runtime.Spectator.IsSpectating)
                permissions |= BattleProjectionPermission.Spectator;
            if (_runtime.Replay.IsActive)
                permissions |= BattleProjectionPermission.Replay;
            if (!new BattleProjectionSelectionPolicy(permissions).Allows(role)) return false;
            if (!source.TryGetProjection(out IActorProjectionProducer producer, out _) ||
                producer == null) return false;

            return _runtime.Presentation.AddProjectionView(instanceId, role,
                source, _ctx, _flow, worldOffset, DestroyEntityTree,
                capabilities, camera);
        }
    }
}
