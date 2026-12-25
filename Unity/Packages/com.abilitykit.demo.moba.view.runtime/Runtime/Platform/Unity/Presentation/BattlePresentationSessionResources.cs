using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Core.Logging;
using AbilityKit.Core.Mathematics;
using AbilityKit.Core.Snapshots.Routing;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.World.ECS;
using UnityEngine;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 持有单个会话的 Unity 确认视图和投影视图；只消费会话提供的来源，不推进世界。
    /// </summary>
    internal sealed class BattlePresentationSessionResources
    {
        private const string FrameSyncPredictionComparisonViewId = "FrameSyncComparison:Prediction";
        private const string FrameSyncConfirmedComparisonViewId = "FrameSyncComparison:Confirmed";

        private BattleContext _confirmedContext;
        private ConfirmedViewSnapshotRuntime _confirmedSnapshotRuntime;
        private ConfirmedBattleViewFeature _confirmedFeature;
        private Dictionary<string, ProjectionViewInstance> _projectionViews;

        private sealed class ProjectionViewInstance
        {
            internal BattleProjectionViewInfo Info;
            internal IBattleProjectionViewSource Source;
            internal IActorProjectionProducer LastProducer;
            internal long? LastEpoch;
            internal IDisposable EventSubscription;
            internal bool SourceFaulted;
            internal bool ComparisonHidden;
            internal BattleContext Context;
            internal ProjectedBattleViewFeature Feature;
            internal PredictionViewBridge Bridge;
            internal IBattleViewFeatureHost Flow;
            internal Action<IEntity> DestroyEntityTree;
        }

        internal BattleContext ConfirmedContext => _confirmedContext;
        internal ConfirmedBattleViewFeature ConfirmedFeature => _confirmedFeature;
        internal FrameSnapshotDispatcher ConfirmedSnapshots =>
            _confirmedSnapshotRuntime?.Snapshots;
        internal int ProjectionViewCount => _projectionViews?.Count ?? 0;

        internal bool FrameSyncComparisonViewsCreated =>
            TryGetProjectionView(FrameSyncPredictionComparisonViewId, out _) &&
            TryGetProjectionView(FrameSyncConfirmedComparisonViewId, out _);

        private const string StatePredictionId = "StateSyncComparison:Prediction";
        private const string StateConfirmedId = "StateSyncComparison:Confirmed";

        internal bool TryGetComparisonModel(BattleContext context, int actorId, out GameObject model, out string reason)
        {
            model = null;
            reason = "viewsMissing";
            if (_projectionViews == null) return false;
            reason = "actorMissing";
            if (!context.EntityLookup.TryResolve(context.EntityWorld, new(actorId), out var actor)) return false;
            reason = "contextMissing";
            foreach (var instance in _projectionViews.Values)
                if (!instance.ComparisonHidden && ReferenceEquals(instance.Context, context))
                {
                    reason = "binderMissing";
                    var binder = ((AbilityKit.Game.Flow.IViewFeatureRuntime)instance.Feature).Binder;
                    return binder != null && binder.TryGetShellGameObject(actor.Id, out model, out reason);
                }
            return false;
        }

        internal bool TryGetComparisonContexts(bool stateSync, out BattleContext prediction, out BattleContext confirmed)
        {
            confirmed = null;
            return TryGetProjectionContext(stateSync ? StatePredictionId : FrameSyncPredictionComparisonViewId, out prediction) &&
                TryGetProjectionContext(stateSync ? StateConfirmedId : FrameSyncConfirmedComparisonViewId, out confirmed) &&
                prediction.EntityLookup.Count > 0 && confirmed.EntityLookup.Count > 0;
        }

        internal bool TryReadComparison(bool stateSync, out int predictionFrame, out int confirmedFrame)
        {
            predictionFrame = confirmedFrame = 0;
            if (!TryGetComparisonContexts(stateSync, out var prediction, out var confirmed)) return false;
            predictionFrame = prediction.LastFrame;
            confirmedFrame = confirmed.LastFrame;
            return true;
        }

        internal void HideComparisonViews(bool stateSync, string scope)
        {
            if (!stateSync) BattleFlowDebugProvider.PublishFrameSyncComparisonViews(scope, false);
            SessionSimRuntimeDisposer.ExecuteCleanupSteps("Failed to remove comparison views.", new Action[]
            {
                () => RemoveProjectionView(stateSync ? StatePredictionId : FrameSyncPredictionComparisonViewId),
                () => RemoveProjectionView(stateSync ? StateConfirmedId : FrameSyncConfirmedComparisonViewId)
            });
        }

        /// <summary>
        /// 装配仅显示 Actor 的对照视图对；允许零偏移重叠，来源不可用时不保留半组视图。
        /// </summary>
        internal void ShowFrameSyncComparisonViews(string scope, BattleContext context,
            IBattleViewFeatureHost flow, Action<IEntity> destroyEntityTree,
            Func<IBattleProjectionViewSource> resolvePrediction, Func<IBattleProjectionViewSource> resolveConfirmed)
        {
            ShowComparisonViews(false, scope, context, flow, destroyEntityTree, resolvePrediction, resolveConfirmed);
        }

        internal void ShowComparisonViews(bool stateSync, string scope, BattleContext context,
            IBattleViewFeatureHost flow, Action<IEntity> destroyEntityTree,
            Func<IBattleProjectionViewSource> resolvePrediction, Func<IBattleProjectionViewSource> resolveConfirmed)
        {
            var predictionId = stateSync ? StatePredictionId : FrameSyncPredictionComparisonViewId;
            var confirmedId = stateSync ? StateConfirmedId : FrameSyncConfirmedComparisonViewId;
            if (TryGetProjectionView(predictionId, out _) && TryGetProjectionView(confirmedId, out _))
            {
                if (!stateSync) BattleFlowDebugProvider.PublishFrameSyncComparisonViews(scope, true);
                return;
            }
            HideComparisonViews(stateSync, scope);
            try
            {
                var prediction = resolvePrediction();
                var confirmed = resolveConfirmed();
                if (prediction == null || confirmed == null ||
                    !prediction.TryGetProjection(out var predicted, out _) || predicted == null ||
                    !confirmed.TryGetProjection(out var producer, out _) || producer == null ||
                    ReferenceEquals(predicted, producer)) return;
                if (!AddProjectionView(predictionId, BattleProjectionViewRole.Prediction, prediction,
                        context, flow, Vector3.zero, destroyEntityTree) ||
                    !AddProjectionView(confirmedId, BattleProjectionViewRole.Confirmed,
                        confirmed, context, flow, Vector3.zero, destroyEntityTree))
                    throw new InvalidOperationException("Unable to create both comparison views.");
                if (!stateSync) BattleFlowDebugProvider.PublishFrameSyncComparisonViews(scope, true);
            }
            catch (Exception exception)
            {
                HideComparisonViews(stateSync, scope);
                Log.Warning("[BattleSessionFeature] Comparison views were not created: " + exception.Message);
            }
        }

        internal int PredictionViewCount
        {
            get
            {
                var count = 0;
                if (_projectionViews == null) return 0;
                foreach (var view in _projectionViews.Values)
                    if (view.Info.Role == BattleProjectionViewRole.Prediction) count++;
                return count;
            }
        }

        internal bool TryGetProjectionView(string instanceId, out BattleProjectionViewInfo info)
        {
            if (instanceId != null && _projectionViews != null &&
                _projectionViews.TryGetValue(instanceId, out var instance))
            {
                info = instance.Info;
                return true;
            }
            info = default;
            return false;
        }

        internal void GetProjectionViews(List<BattleProjectionViewInfo> buffer)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            buffer.Clear();
            if (_projectionViews == null) return;
            foreach (var instance in _projectionViews.Values) buffer.Add(instance.Info);
        }

        internal void RebindProjectionViews()
        {
            if (_projectionViews == null) return;
            foreach (var instance in _projectionViews.Values) instance.Feature.RebindAll();
        }

        internal bool TryGetProjectionContext(string instanceId, out BattleContext context)
        {
            if (instanceId != null && _projectionViews != null &&
                _projectionViews.TryGetValue(instanceId, out var instance) && !instance.ComparisonHidden)
            {
                context = instance.Context;
                return true;
            }
            context = null;
            return false;
        }

        internal bool AddProjectionView(string instanceId, BattleProjectionViewRole role,
            IBattleProjectionViewSource source, BattleContext sourceContext,
            IBattleViewFeatureHost flow, Vector3 offset,
            Action<IEntity> destroyEntityTree,
            BattleProjectionViewCapabilities capabilities = BattleProjectionViewCapabilities.Actors,
            Camera camera = null)
        {
            if (string.IsNullOrWhiteSpace(instanceId))
                throw new ArgumentException("A projected view requires an instance ID.", nameof(instanceId));
            if (_projectionViews != null && _projectionViews.ContainsKey(instanceId)) return false;
            if (flow == null || sourceContext == null || source == null) return false;
            if ((capabilities & BattleProjectionViewCapabilities.Events) != 0 &&
                !(source is IBattleProjectionViewEventSource)) return false;
            if ((capabilities & BattleProjectionViewCapabilities.Camera) != 0 && camera == null)
                return false;
            if ((capabilities & BattleProjectionViewCapabilities.Events) != 0)
            {
                if (sourceContext.RuntimeWorldId.Equals(source.WorldId)) return false;
                if (_projectionViews != null)
                    foreach (var existing in _projectionViews.Values)
                        if (existing.Info.SourceWorldId.Equals(source.WorldId) &&
                            (existing.Info.Capabilities & BattleProjectionViewCapabilities.Events) != 0)
                            return false;
            }
            if (camera != null && _projectionViews != null)
                foreach (var existing in _projectionViews.Values)
                    if (ReferenceEquals(existing.Feature.AssignedCamera, camera)) return false;

            var context = ConfirmedViewContextFactory.Create(sourceContext, source.WorldId);
            var feature = new ProjectedBattleViewFeature(context, role + ":" + instanceId,
                capabilities, camera, darkenActors: role == BattleProjectionViewRole.Confirmed);
            var instance = new ProjectionViewInstance
            {
                Info = new BattleProjectionViewInfo(instanceId, role, source.WorldId,
                    new Vec3(offset.x, offset.y, offset.z),
                    feature.Capabilities),
                Source = source,
                Context = context,
                Feature = feature,
                Bridge = new PredictionViewBridge(context.EntityWorld, context.EntityLookup, context, offset),
                Flow = flow,
                DestroyEntityTree = destroyEntityTree,
            };
            var attached = false;
            var registered = false;
            try
            {
                flow.Attach(instance.Feature);
                attached = true;
                _projectionViews ??= new Dictionary<string, ProjectionViewInstance>(StringComparer.Ordinal);
                _projectionViews.Add(instanceId, instance);
                registered = true;
                SyncProjectionView(instance);
                return true;
            }
            catch (Exception attachFailure)
            {
                var failures = new List<Exception> { attachFailure };
                if (registered) _projectionViews.Remove(instanceId);
                if (attached) TryCleanup(() => flow.Detach(feature), failures);
                TryCleanup(() => ConfirmedViewContextDisposer.Dispose(context, destroyEntityTree), failures);
                if (_projectionViews?.Count == 0) _projectionViews = null;
                if (failures.Count == 1) throw;
                throw new AggregateException("Projected view attach and rollback both failed.", failures);
            }
        }

        internal bool RemoveProjectionView(string instanceId)
        {
            if (instanceId == null || _projectionViews == null ||
                !_projectionViews.TryGetValue(instanceId, out var instance))
                return false;
            var failures = new List<Exception>();
            TryCleanup(() => ResetProjection(instance), failures);
            TryCleanup(() => instance.Flow.Detach(instance.Feature), failures);
            _projectionViews.Remove(instanceId);
            TryCleanup(() => ConfirmedViewContextDisposer.Dispose(
                instance.Context, instance.DestroyEntityTree), failures);
            if (_projectionViews.Count == 0) _projectionViews = null;
            if (failures.Count > 0)
                throw new AggregateException("Projected view cleanup failed.", failures);
            return true;
        }

        private static void TryCleanup(Action action, List<Exception> failures)
        {
            try { action(); }
            catch (Exception error) { failures.Add(error); }
        }

        private static void SetComparisonHidden(ProjectionViewInstance instance, bool hidden)
        {
            if (instance.ComparisonHidden == hidden) return;
            instance.ComparisonHidden = hidden;
            var root = ((IViewFeatureRuntime)instance.Feature).Hierarchy?.Root;
            if (root != null) root.gameObject.SetActive(!hidden);
        }

        internal void SyncProjectionViews() => SyncProjectionViews(false);

        internal void SyncProjectionViews(bool suspendStateComparison)
        {
            if (_projectionViews == null) return;
            _projectionViews.TryGetValue(StatePredictionId, out var prediction);
            _projectionViews.TryGetValue(StateConfirmedId, out var confirmed);
            var paired = prediction != null && confirmed != null;
            foreach (var instance in _projectionViews.Values)
            {
                if (paired && suspendStateComparison && (instance == prediction || instance == confirmed))
                {
                    SetComparisonHidden(instance, true);
                    continue;
                }
                SyncProjectionView(instance);
            }
            if (!paired || suspendStateComparison) return;
            if (prediction.LastProducer == null || confirmed.LastProducer == null ||
                ReferenceEquals(prediction.LastProducer, confirmed.LastProducer))
            {
                ResetProjection(prediction);
                ResetProjection(confirmed);
                return;
            }
            SetComparisonHidden(prediction, false);
            SetComparisonHidden(confirmed, false);
        }

        private static void SyncProjectionView(ProjectionViewInstance instance)
        {
            try
            {
                if (!instance.Source.TryGetProjection(out var producer, out var frame) || producer == null)
                {
                    ResetProjection(instance);
                    instance.SourceFaulted = false;
                    return;
                }
                var epoch = (instance.Source as IBattleProjectionViewEpochSource)?.ProjectionEpoch ?? 0;
                var changed = !ReferenceEquals(instance.LastProducer, producer) || instance.LastEpoch != epoch;
                var refreshRoster = changed && instance.Info.InstanceId == StatePredictionId &&
                    instance.Info.Capabilities == BattleProjectionViewCapabilities.Actors && instance.LastProducer != null;
                if (changed)
                {
                    if (!refreshRoster) ResetProjection(instance);
                    instance.LastProducer = producer;
                    instance.LastEpoch = epoch;
                }
                instance.Context.LastFrame = frame;
                instance.Bridge.SyncAllActors(producer, refreshRoster);
                if ((instance.Info.Capabilities & BattleProjectionViewCapabilities.Events) != 0 &&
                    instance.EventSubscription == null &&
                    instance.Source is IBattleProjectionViewEventSource eventSource &&
                    instance.Feature.EventSink != null)
                {
                    var eventContext = new BattleProjectionViewEventContext(
                        instance.Info.InstanceId, instance.Info.SourceWorldId,
                        instance.Info.WorldOffset, epoch, frame);
                    instance.EventSubscription = eventSource.SubscribeEvents(
                            instance.Feature.EventSink, eventContext)
                        ?? throw new InvalidOperationException("Projection event source returned no subscription.");
                }
                instance.SourceFaulted = false;
            }
            catch (Exception error)
            {
                if (!instance.SourceFaulted)
                    Log.Exception(error, "[BattleProjectionView:" + instance.Info.InstanceId + "] source update failed");
                instance.SourceFaulted = true;
                ResetProjection(instance);
            }
        }

        private static void ResetProjection(ProjectionViewInstance instance)
        {
            if (instance.LastProducer == null && instance.LastEpoch == null &&
                instance.EventSubscription == null) return;
            instance.EventSubscription?.Dispose();
            instance.EventSubscription = null;
            instance.Feature.ClearTransientPresentation();
            instance.Bridge.ClearActors();
            instance.LastProducer = null;
            instance.LastEpoch = null;
        }

        internal void DisposeProjectionViews()
        {
            if (_projectionViews == null) return;
            var ids = new List<string>(_projectionViews.Keys);
            var cleanup = new Action[ids.Count];
            for (var i = 0; i < ids.Count; i++)
            {
                var id = ids[i];
                cleanup[i] = () => RemoveProjectionView(id);
            }
            SessionSimRuntimeDisposer.ExecuteCleanupSteps(
                "Failed to dispose projected views.", cleanup);
        }

        internal void EnsureConfirmedViewInstalled(
            BattleContext sourceContext,
            IBattleViewFeatureHost flow,
            WorldId authWorldId,
            bool enabled,
            Action<IEntity> destroyEntityTree)
        {
            if (!enabled || flow == null || _confirmedFeature != null) return;

            var runtime = ConfirmedViewSideRuntimeFactory.Create(
                sourceContext,
                authWorldId,
                destroyEntityTree);

            _confirmedContext = runtime.Context;
            _confirmedSnapshotRuntime = runtime.SnapshotRuntime;
            _confirmedFeature = runtime.Feature;

            flow.Attach(runtime.Feature);
        }

        internal void DisposeConfirmedView(
            IBattleViewFeatureHost flow,
            Action<IEntity> destroyEntityTree)
        {
            SessionSimRuntimeDisposer.ExecuteCleanupSteps(
                "Failed to dispose confirmed presentation resources.",
                () => DetachConfirmedFeature(flow),
                DisposeConfirmedSnapshotRuntime,
                () => DisposeConfirmedContext(destroyEntityTree));
        }

        private void DetachConfirmedFeature(IBattleViewFeatureHost flow)
        {
            var feature = _confirmedFeature;
            if (flow != null && feature != null) flow.Detach(feature);
            if (ReferenceEquals(_confirmedFeature, feature)) _confirmedFeature = null;
        }

        private void DisposeConfirmedSnapshotRuntime()
        {
            var runtime = _confirmedSnapshotRuntime;
            runtime?.Dispose();
            if (ReferenceEquals(_confirmedSnapshotRuntime, runtime))
                _confirmedSnapshotRuntime = null;
        }

        private void DisposeConfirmedContext(Action<IEntity> destroyEntityTree)
        {
            var context = _confirmedContext;
            ConfirmedViewContextDisposer.Dispose(context, destroyEntityTree);
            if (ReferenceEquals(_confirmedContext, context)) _confirmedContext = null;
        }
    }
}
