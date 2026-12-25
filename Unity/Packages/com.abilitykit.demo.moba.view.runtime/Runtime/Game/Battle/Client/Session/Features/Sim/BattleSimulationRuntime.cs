using System;
using System.Collections.Generic;
using AbilityKit.Ability.Host.Extensions.FrameSync;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Core.Snapshots.Routing;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.World.ECS;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// Owns the mutable simulation resources for one battle session while the feature remains
    /// the compatibility facade for session composition and presentation callbacks.
    /// </summary>
    internal sealed class BattleSimulationRuntime
    {
        private readonly BattleSessionState _state;
        private readonly BattleSessionHandles _handles;
        private readonly IBattleSessionWorldInstaller _worldInstaller;
        private readonly ISessionPresentationPort _presentation;
        private readonly BattleSessionDiagnostics _diagnostics;
        private PredictionViewBridge _predictionViewBridge;
        internal SettledComparisonHistory ComparisonHistory { get; set; }
        internal Action<int, int, bool> SettledStepObserver { get; set; }
        internal bool PredictionPaused { get; set; }

        internal BattleSimulationRuntime(
            BattleSessionState state,
            BattleSessionHandles handles,
            IBattleSessionWorldInstaller worldInstaller)
            : this(
                state,
                handles,
                worldInstaller,
                new BattlePresentationSessionResources(),
                new BattleSessionDiagnostics(new BattleReplicationRuntime()))
        {
        }

        internal BattleSimulationRuntime(
            BattleSessionState state,
            BattleSessionHandles handles,
            IBattleSessionWorldInstaller worldInstaller,
            BattlePresentationSessionResources presentation)
            : this(
                state,
                handles,
                worldInstaller,
                presentation,
                new BattleSessionDiagnostics(new BattleReplicationRuntime()))
        {
        }

        internal BattleSimulationRuntime(
            BattleSessionState state,
            BattleSessionHandles handles,
            IBattleSessionWorldInstaller worldInstaller,
            BattlePresentationSessionResources presentation,
            BattleSessionDiagnostics diagnostics)
            : this(
                state,
                handles,
                worldInstaller,
                new SessionPresentationController(
                    presentation ?? throw new ArgumentNullException(nameof(presentation))),
                diagnostics)
        {
        }

        internal BattleSimulationRuntime(
            BattleSessionState state,
            BattleSessionHandles handles,
            IBattleSessionWorldInstaller worldInstaller,
            ISessionPresentationPort presentation,
            BattleSessionDiagnostics diagnostics)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _handles = handles ?? throw new ArgumentNullException(nameof(handles));
            _worldInstaller = worldInstaller ?? throw new ArgumentNullException(nameof(worldInstaller));
            _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
            _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        }

        internal BattleSessionRemoteDrivenWorldRuntime RemoteDriven => _handles.RemoteDriven;
        internal BattleSessionConfirmedWorldRuntime Confirmed => _handles.Confirmed;

        internal int RemoteDrivenLastTickedFrame
        {
            get => _state.RemoteDriven.LastTickedFrame;
            set => _state.RemoteDriven.LastTickedFrame = value;
        }

        internal int ConfirmedLastTickedFrame
        {
            get => _state.Confirmed.LastTickedFrame;
            set => _state.Confirmed.LastTickedFrame = value;
        }

        internal void StartRemoteDriven(
            BattleStartPlan plan,
            BattleContext context,
            float fixedDeltaSeconds,
            Func<WorldId, int> resolveIdealFrameLimit,
            Func<bool> shouldForceHashMismatch)
        {
            var wasStarted = RemoteDriven.World != null;
            try
            {
                _worldInstaller.EnsureRemoteDrivenStarted(new RemoteDrivenWorldInstallOptions(
                    plan,
                    context,
                    RemoteDriven,
                    _diagnostics,
                    fixedDeltaSeconds,
                    resolveIdealFrameLimit,
                    shouldForceHashMismatch,
                    () => RemoteDrivenLastTickedFrame = 0));
                _diagnostics.BindMetricSink(
                    RemoteDriven.World,
                    RemoteDriven.Capabilities.MetricSink);
            }
            catch (Exception startFailure) when (!wasStarted)
            {
                RollbackRemoteDrivenStart(plan, startFailure);
            }
        }

        internal void StartConfirmedAuthority(
            BattleStartPlan plan,
            BattleContext context,
            IBattleViewFeatureHost flow,
            bool hasSession,
            float fixedDeltaSeconds,
            Func<WorldId, int> resolveIdealFrameLimit,
            Action<IEntity> destroyEntityTree)
        {
            var wasStarted = Confirmed.World != null;
            try
            {
                _worldInstaller.EnsureConfirmedAuthorityStarted(new ConfirmedAuthorityWorldInstallOptions(
                    plan,
                    context,
                    flow,
                    Confirmed,
                    _diagnostics,
                    hasSession,
                    fixedDeltaSeconds,
                    resolveIdealFrameLimit,
                    () => ConfirmedLastTickedFrame = 0));
                _diagnostics.BindMetricSink(
                    Confirmed.World,
                    Confirmed.Capabilities.MetricSink);

                _presentation.EnsureConfirmedViewInstalled(
                    context,
                    flow,
                    ConfirmedAuthorityWorldId.Create(plan),
                    ConfirmedViewSideInstaller.ShouldRenderConfirmedView(plan),
                    destroyEntityTree);
            }
            catch (Exception startFailure) when (!wasStarted)
            {
                RollbackConfirmedStart(plan, context, flow, destroyEntityTree, startFailure);
            }
        }

        internal void TickRemoteDriven(
            BattleStartPlan plan,
            BattleContext context,
            SessionWorldCatchUpController worldCatchUp,
            FrameSnapshotDispatcher snapshots,
            float fixedDeltaSeconds,
            int lastServerAckFrame)
        {
            if (plan.UsesStateSyncAuthority) return;

            var tickOptions = new RemoteDrivenWorldTickOptions(
                plan,
                RemoteDriven,
                worldCatchUp,
                snapshots,
                RemoteDrivenLastTickedFrame,
                fixedDeltaSeconds,
                SessionSimRuntimeTuning.MaxCatchUpStepsPerUpdate,
                lastServerAckFrame, PredictionPaused);
            if (plan.UsesSettledFrames)
            {
                TickSettledPresentation(in tickOptions, context);
                return;
            }

            RemoteDrivenLastTickedFrame = RemoteDrivenWorldTickDriver.Tick(tickOptions);

            if (!plan.Authority.EnableClientPrediction || context == null) return;

            var producer = RemoteDriven.Capabilities.ProjectionProducer;
            if (producer == null) return;

            _predictionViewBridge ??= new PredictionViewBridge(context.EntityWorld, context.EntityLookup);
            _predictionViewBridge.SyncLocalPlayer(producer, context.LocalActorId);
        }

        private void TickSettledPresentation(in RemoteDrivenWorldTickOptions options, BattleContext context)
        {
            var producer = RemoteDriven.Capabilities.ProjectionProducer;
            var presentation = context?.Presentation;
            presentation?.SettledPoseCorrections.Clear();
            var history = ComparisonHistory;
            if (history != null) history.Bind(RemoteDriven.World, context?.SettledFrames?.Receiver);
            if (!options.Plan.Authority.EnableClientPrediction || producer == null || context?.EntityWorld == null)
            {
                history?.Clear();
                RemoteDrivenLastTickedFrame = RemoteDrivenWorldTickDriver.TickSettled(options, context?.SettledFrames, null, SettledStepObserver);
                return;
            }

            _predictionViewBridge ??= new PredictionViewBridge(context.EntityWorld, context.EntityLookup);
            RemoteDrivenLastTickedFrame = RemoteDrivenWorldTickDriver.TickSettled(options, context.SettledFrames,
                frame =>
                {
                    history?.Capture(frame, producer);
                    if (frame == presentation.SettledPoseFrame)
                        _predictionViewBridge.FindSettledPoseCorrections(producer, presentation.SettledPoseCorrections);
                }, SettledStepObserver);
            if (context.SettledFrames?.CanAdvance != true || RemoteDriven.World == null ||
                (RemoteDriven.World.Services?.TryResolve<IWorldFrameGuard>(out var guard) == true && !guard.CanCommit))
            {
                history?.Clear();
                return;
            }
            if (history != null)
            {
                if (RemoteDriven.Runtime != null && RemoteDriven.Runtime.Features.TryGetFeature<IClientPredictionDriverStats>(out var stats) &&
                    stats.TryGetFrames(RemoteDriven.World.Id, out var confirmed, out var predicted))
                    history.Select(confirmed.Value, predicted.Value);
                else history.Clear();
            }
            if (RemoteDrivenLastTickedFrame < presentation.SettledPoseFrame) return;

            _predictionViewBridge.PublishSettledActorTransforms(producer);
            presentation.SettledPoseFrame = RemoteDrivenLastTickedFrame;
        }

        internal void TickConfirmedAuthority(
            BattleStartPlan plan,
            BattleContext context,
            SessionWorldCatchUpController worldCatchUp,
            float fixedDeltaSeconds)
        {
            ConfirmedLastTickedFrame = ConfirmedAuthorityWorldTickDriver.Tick(
                new ConfirmedAuthorityWorldTickOptions(
                    plan,
                    context,
                    Confirmed,
                    _diagnostics,
                    _presentation.ConfirmedSnapshots,
                    worldCatchUp,
                    ConfirmedLastTickedFrame,
                    fixedDeltaSeconds,
                    SessionSimRuntimeTuning.MaxCatchUpStepsPerUpdate));
        }

        internal void DestroyBattleWorlds(BattleStartPlan plan)
        {
            ComparisonHistory?.Clear();
            SessionSimRuntimeDisposer.DestroyBattleWorlds(
                () => RemoteDriven.DestroyWorld(new WorldId(plan.World.WorldId)),
                () => Confirmed.DestroyWorld(ConfirmedAuthorityWorldId.Create(plan)));
        }

        internal void DisposeConfirmedView(IBattleViewFeatureHost flow, Action<IEntity> destroyEntityTree)
        {
            _presentation.DisposeConfirmedView(flow, destroyEntityTree);
        }

        internal void DisposeRemoteDrivenWorld()
        {
            var ownerWorld = RemoteDriven.World;
            try
            {
                SessionSimRuntimeDisposer.DisposeRemoteDrivenWorld(
                    RemoteDriven,
                    () => RemoteDrivenLastTickedFrame = 0);
            }
            finally
            {
                _diagnostics.ClearMetricSink(ownerWorld);
                _predictionViewBridge = null;
            }
        }

        internal void DisposeConfirmedWorld(BattleContext context)
        {
            var ownerWorld = Confirmed.World;
            try
            {
                SessionSimRuntimeDisposer.DisposeConfirmedWorld(
                    context,
                    Confirmed,
                    _diagnostics,
                    () => ConfirmedLastTickedFrame = 0);
            }
            finally
            {
                _diagnostics.ClearMetricSink(ownerWorld);
            }
        }

        private void RollbackRemoteDrivenStart(BattleStartPlan plan, Exception startFailure)
        {
            try
            {
                SessionSimRuntimeDisposer.ExecuteCleanupSteps(
                    "Failed to roll back remote-driven world startup.",
                    () => RemoteDriven.DestroyWorld(new WorldId(plan.World.WorldId)),
                    DisposeRemoteDrivenWorld);
            }
            catch (Exception cleanupFailure)
            {
                throw new AggregateException(
                    "Remote-driven world startup failed and rollback was incomplete.",
                    startFailure,
                    cleanupFailure);
            }

            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(startFailure).Throw();
        }

        private void RollbackConfirmedStart(
            BattleStartPlan plan,
            BattleContext context,
            IBattleViewFeatureHost flow,
            Action<IEntity> destroyEntityTree,
            Exception startFailure)
        {
            try
            {
                SessionSimRuntimeDisposer.ExecuteCleanupSteps(
                    "Failed to roll back confirmed-authority world startup.",
                    () => DisposeConfirmedView(flow, destroyEntityTree),
                    () => Confirmed.DestroyWorld(ConfirmedAuthorityWorldId.Create(plan)),
                    () => DisposeConfirmedWorld(context));
            }
            catch (Exception cleanupFailure)
            {
                throw new AggregateException(
                    "Confirmed-authority world startup failed and rollback was incomplete.",
                    startFailure,
                    cleanupFailure);
            }

            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(startFailure).Throw();
        }
    }

    /// <summary>
    /// 仅供结算帧对照读取的角色投影。按完整帧号匹配，重演时丢弃旧后缀。
    /// </summary>
    internal sealed class SettledComparisonHistory : IBattleProjectionViewSource, IBattleProjectionViewEpochSource, IActorProjectionProducer
    {
        internal const int Capacity = 64;
        private sealed class Sample
        {
            internal int Frame = -1;
            internal readonly List<ActorProjectionData> Actors = new();
            internal readonly Dictionary<int, ActorProjectionData> Spawns = new();
        }

        private readonly Sample[] _ring = new Sample[Capacity];
        private Sample _selected;
        private int _latest = -1;
        private int _confirmed = -1;
        private object _world, _receiver;

        internal SettledComparisonHistory(WorldId worldId) => WorldId = worldId;
        public WorldId WorldId { get; }
        public long ProjectionEpoch { get; private set; }

        internal void Bind(object world, object receiver)
        {
            if (ReferenceEquals(world, _world) && ReferenceEquals(receiver, _receiver)) return;
            Clear();
            _world = world;
            _receiver = receiver;
        }

        internal void Clear()
        {
            _selected = null;
            _latest = _confirmed = -1;
            foreach (var sample in _ring)
                if (sample != null) sample.Frame = -1;
            ProjectionEpoch++;
        }

        internal void Capture(int frame, IActorProjectionProducer source)
        {
            if (frame < 0) return;
            _selected = null;
            if (frame <= _latest)
                foreach (var entry in _ring)
                    if (entry != null && entry.Frame >= frame) entry.Frame = -1;
            var sample = _ring[frame % Capacity] ??= new Sample();
            sample.Frame = -1;
            sample.Actors.Clear();
            sample.Spawns.Clear();
            source.ExtractAll(sample.Actors);
            foreach (var actor in sample.Actors) sample.Spawns[actor.ActorId] = source.ExtractSpawn(actor.ActorId);
            sample.Frame = _latest = frame;
        }

        internal void Select(int confirmed, int predicted)
        {
            _selected = null;
            if (confirmed < _confirmed || predicted < _latest) { Clear(); return; }
            _confirmed = confirmed;
            if (confirmed < 0 || confirmed > predicted || predicted != _latest || predicted - confirmed >= Capacity) return;
            var sample = _ring[confirmed % Capacity];
            if (sample?.Frame == confirmed) _selected = sample;
        }

        public bool TryGetProjection(out IActorProjectionProducer producer, out int frame)
        {
            producer = _selected != null ? this : null;
            frame = _selected?.Frame ?? 0;
            return producer != null;
        }

        public ActorProjectionData ExtractSpawn(int actorId) =>
            _selected != null && _selected.Spawns.TryGetValue(actorId, out var spawn) ? spawn : default;

        public ActorProjectionData ExtractFull(int actorId)
        {
            if (_selected != null)
                foreach (var actor in _selected.Actors)
                    if (actor.ActorId == actorId) return actor;
            return default;
        }

        public void ExtractAll(List<ActorProjectionData> buffer)
        {
            buffer.Clear();
            if (_selected != null) buffer.AddRange(_selected.Actors);
        }
    }
}
