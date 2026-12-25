using System.Collections.Generic;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Core.Logging;
using AbilityKit.Game.Battle.Component;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Battle.Hierarchy;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Battle.ViewEvents;
using AbilityKit.Network.Battle.Projection;
using NUnit.Framework;
using UnityEngine;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class PredictionViewInstanceTests
    {
        /// <summary>
        /// 主视图仅纠正已有角色姿态；独立视图更新自身角色的字段，稀疏 HP 不覆盖姿态。
        /// </summary>
        [Test]
        public void ProjectionFields_PreservePrimaryLifecycleAndSparseIndependentPose()
        {
            var context = ConfirmedViewContextFactory.Create(null, default);
            try
            {
                var primary = new PredictionViewBridge(context.EntityWorld, context.EntityLookup);
                var independent = new PredictionViewBridge(context.EntityWorld, context.EntityLookup, context);
                var full = new ActorProjectionData(7, 12, 3, 9, 0, 0, 0, 1,
                    5, 5, 5, 20, 80, 2, 0, 0, 1, 42, 0, ActorProjectionFields.SpawnInfo);
                primary.ApplyActor(in full);
                Assert.That(context.EntityLookup.Count, Is.Zero, "主视图不能替代快照创建实体。");
                independent.ApplyActor(in full);
                Assert.That(context.EntityLookup.TryResolve(context.EntityWorld, new BattleNetId(7), out var entity), Is.True);
                Assert.That(entity.TryGetRef(out BattleTransformComponent transform), Is.True);
                Assert.That(entity.TryGetRef(out BattleCharacterComponent character), Is.True);
                Assert.That(transform.Position, Is.EqualTo(new Vector3(12, 3, 9)));
                Assert.That(character.Hp, Is.EqualTo(20));
                Assert.That(character.TeamId, Is.EqualTo(2));
                var scale = transform.Scale;
                var sparse = new ActorProjectionData(7, 999, 999, 999, 0, 1, 0, 0,
                    99, 99, 99, 10, 90, 8, 0, 0, 1, 77, 0, ActorProjectionFields.Hp);
                primary.ApplyActor(in sparse);
                primary.RemoveActor(7, 10);
                Assert.That(entity.IsValid, Is.True);
                Assert.That(character.Hp, Is.EqualTo(20), "主视图的 HP 继续由权威快照维护。");
                independent.ApplyActor(in sparse);
                Assert.That(character.Hp, Is.EqualTo(10));
                Assert.That(character.HpMax, Is.EqualTo(90));
                Assert.That(character.TeamId, Is.EqualTo(2));
                Assert.That(character.ModelId, Is.EqualTo(42));
                Assert.That(transform.Position, Is.EqualTo(new Vector3(12, 3, 9)));
                Assert.That(transform.Forward, Is.EqualTo(Vector3.forward));
                Assert.That(transform.Scale, Is.EqualTo(scale));
                independent.RemoveActor(7, 10);
                Assert.That(context.EntityLookup.Count, Is.Zero);
            }
            finally
            {
                ConfirmedViewContextDisposer.Dispose(context, entity => entity.Destroy());
            }
        }

        [Test]
        public void TwoPredictionProjections_CreateUpdateAndRemoveActorsIndependently()
        {
            var first = ConfirmedViewContextFactory.Create(null, default);
            var second = ConfirmedViewContextFactory.Create(null, default);
            try
            {
                var producer = new TestProjectionProducer();
                var firstBridge = new PredictionViewBridge(first.EntityWorld, first.EntityLookup,
                    first, new Vector3(100, 0, 0));
                var secondBridge = new PredictionViewBridge(second.EntityWorld, second.EntityLookup,
                    second, new Vector3(-100, 0, 0));

                producer.Set(1, 3);
                firstBridge.SyncAllActors(producer);
                secondBridge.SyncAllActors(producer);

                Assert.That(Position(first, 1).x, Is.EqualTo(103));
                Assert.That(Position(second, 1).x, Is.EqualTo(-97));
                Assert.That(first.DirtyEntities.Count, Is.GreaterThan(0));
                Assert.That(second.DirtyEntities.Count, Is.GreaterThan(0));

                producer.Set(1, 7);
                firstBridge.SyncAllActors(producer);
                Assert.That(Position(first, 1).x, Is.EqualTo(107));
                Assert.That(Position(second, 1).x, Is.EqualTo(-97));

                producer.Clear();
                firstBridge.SyncAllActors(producer);
                Assert.That(first.EntityLookup.TryResolve(first.EntityWorld,
                    new BattleNetId(1), out _), Is.False);
                Assert.That(second.EntityLookup.TryResolve(second.EntityWorld,
                    new BattleNetId(1), out _), Is.True);

                secondBridge.SyncAllActors(producer);
                Assert.That(second.EntityLookup.TryResolve(second.EntityWorld,
                    new BattleNetId(1), out _), Is.False);
            }
            finally
            {
                ConfirmedViewContextDisposer.Dispose(first, entity => entity.Destroy());
                ConfirmedViewContextDisposer.Dispose(second, entity => entity.Destroy());
            }
        }

        [Test]
        public void AuthorityMaterial_OverridesEveryMeshSlotWithoutChangingPrediction()
        {
            var original = new Material(Shader.Find("Standard")) { color = Color.red };
            var gray = BattleViewModelFactory.CreateAuthorityMaterial();
            var model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var prediction = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                prediction.GetComponent<Renderer>().sharedMaterial = original;
                var renderer = model.GetComponent<Renderer>();
                renderer.sharedMaterials = new[] { original, original };
                var block = new MaterialPropertyBlock();
                block.SetColor("_Color", Color.yellow);
                renderer.SetPropertyBlock(block);
                renderer.SetPropertyBlock(block, 1);
                var skin = new GameObject("Skin", typeof(SkinnedMeshRenderer));
                skin.transform.SetParent(model.transform);
                skin.GetComponent<Renderer>().sharedMaterial = original;
                skin.SetActive(false);
                BattleViewModelFactory.ApplyAuthorityMaterial(model, gray);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { gray, gray }));
                Assert.That(skin.GetComponent<Renderer>().sharedMaterial, Is.SameAs(gray));
                Assert.That(renderer.HasPropertyBlock(), Is.False);
                Assert.That(gray.color.r, Is.EqualTo(0.28f).Within(0.001f));
                Assert.That(gray.color.g, Is.EqualTo(0.30f).Within(0.001f));
                Assert.That(gray.color.b, Is.EqualTo(0.33f).Within(0.001f));
                Assert.That(gray.color.a, Is.EqualTo(1f).Within(0.001f));
                Assert.That(prediction.GetComponent<Renderer>().sharedMaterial, Is.SameAs(original));
                Assert.That(original.color, Is.EqualTo(Color.red));
            }
            finally
            {
                Object.DestroyImmediate(model);
                Object.DestroyImmediate(prediction);
                Object.DestroyImmediate(gray);
                Object.DestroyImmediate(original);
            }
        }

        [Test]
        public void ViewSessionCreatesIndependentResourceProviders()
        {
            var session = BattlePresentationSessionContext.CreateDefault();
            var first = session.CreateViewResources();
            var second = session.CreateViewResources();

            Assert.That(first, Is.Not.SameAs(second));
            Assert.That(first, Is.Not.SameAs(session.Resources));
        }

        [Test]
        public void ViewResources_RequireBoundPresentationSession()
        {
            var context = BattleContext.Rent();
            try
            {
                var view = (IViewFeatureRuntime)new ConfirmedBattleViewFeature(context);
                Assert.That(() => _ = view.Resources,
                    Throws.InvalidOperationException.With.Message.Contains("bound battle presentation session"));
            }
            finally
            {
                BattleContext.Return(context);
            }
        }

        [Test]
        public void SettledComparisonSelectsExactConfirmationAndInvalidatesOldSuffix()
        {
            var history = new SettledComparisonHistory(new WorldId("settled"));
            var producer = new TestProjectionProducer();
            var world = new object();
            history.Bind(world, new object());
            producer.Set(7, 2);
            history.Capture(10, producer);
            producer.Set(7, 6);
            history.Capture(11, producer);
            history.Capture(12, producer);
            history.Select(9, 12);
            Assert.That(history.TryGetProjection(out _, out _), Is.False);
            history.Select(10, 12);
            Assert.That(history.TryGetProjection(out var source, out var frame), Is.True);
            Assert.That(frame, Is.EqualTo(10));
            Assert.That(source.ExtractFull(7).PosX, Is.EqualTo(2));
            Assert.That(source.ExtractSpawn(7).PosX, Is.EqualTo(2));
            producer.Set(7, 8);
            history.Capture(11, producer);
            history.Select(11, 11);
            Assert.That(source.ExtractFull(7).PosX, Is.EqualTo(8));
            history.Capture(13, producer);
            history.Select(12, 13);
            Assert.That(history.TryGetProjection(out _, out _), Is.False);
            history.Select(13, 13);
            Assert.That(history.TryGetProjection(out _, out _), Is.True);
            history.Bind(world, new object());
            history.Select(13, 13);
            Assert.That(history.TryGetProjection(out _, out _), Is.False);
            history.Capture(14, producer);
            history.Capture(14 + SettledComparisonHistory.Capacity, producer);
            history.Select(14, 14 + SettledComparisonHistory.Capacity);
            Assert.That(history.TryGetProjection(out _, out _), Is.False);
        }

        [Test]
        public void StateComparisonRequiresTwoDistinctSourcesAndClearsBothViews()
        {
            var world = new AbilityKit.World.ECS.EntityWorld();
            var flow = new GameFlowDomain((IGameHost)null, world.Create("state-comparison"));
            var owner = new BattlePresentationSessionResources();
            var context = BattleContext.Rent();
            var predicted = new TestProjectionProducer();
            var confirmed = new TestProjectionProducer();
            predicted.Set(7, 4);
            confirmed.Set(7, 1);
            var source = new TestProjectionViewSource(new WorldId("same-session"), predicted);
            var authority = new TestProjectionViewSource(source.WorldId, predicted);
            void Show() => owner.ShowComparisonViews(true, null, context, flow, entity => entity.Destroy(),
                () => source, () => authority);
            try
            {
                Show();
                Assert.That(owner.ProjectionViewCount, Is.Zero);
                authority.Producer = confirmed;
                Show();
                Show();
                Assert.That(owner.ProjectionViewCount, Is.EqualTo(2));
                Assert.That(owner.TryReadComparison(true, out _, out _), Is.True);
                Assert.That(owner.TryGetComparisonContexts(true, out var predictedView, out var confirmedView), Is.True);
                Assert.That(Position(predictedView, 7).x, Is.EqualTo(4));
                Assert.That(Position(confirmedView, 7).x, Is.EqualTo(1));
                Assert.That(predictedView.EntityLookup.TryResolve(predictedView.EntityWorld, new BattleNetId(7), out var original), Is.True);
                source.Producer = null;
                owner.SyncProjectionViews(suspendStateComparison: true);
                owner.SyncProjectionViews(suspendStateComparison: true);
                Assert.That(owner.TryReadComparison(true, out _, out _), Is.False);
                Assert.That(owner.TryGetComparisonContexts(true, out _, out _), Is.False);
                Assert.That(owner.ProjectionViewCount, Is.EqualTo(2));
                predicted = new TestProjectionProducer();
                predicted.Set(7, 9);
                source.Producer = predicted;
                source.ProjectionEpoch++;
                owner.SyncProjectionViews();
                Assert.That(owner.TryGetComparisonContexts(true, out var resumed, out var paired), Is.True);
                Assert.That(resumed, Is.SameAs(predictedView));
                Assert.That(paired, Is.SameAs(confirmedView));
                Assert.That(Position(resumed, 7).x, Is.EqualTo(9));
                Assert.That(resumed.EntityLookup.TryResolve(resumed.EntityWorld, new BattleNetId(7), out var retained), Is.True);
                Assert.That(retained.Id, Is.EqualTo(original.Id));
                predicted.ModelCode++;
                source.ProjectionEpoch++;
                owner.SyncProjectionViews();
                Assert.That(resumed.EntityLookup.TryResolve(resumed.EntityWorld, new BattleNetId(7), out var replaced), Is.True);
                Assert.That(replaced.Id, Is.Not.EqualTo(retained.Id));
                authority.Producer = null;
                owner.SyncProjectionViews();
                Assert.That(predictedView.EntityLookup.Count, Is.Zero);
                Assert.That(confirmedView.EntityLookup.Count, Is.Zero);
                authority.Producer = predicted;
                owner.SyncProjectionViews();
                Assert.That(owner.TryReadComparison(true, out _, out _), Is.False);
                authority.Producer = confirmed;
                owner.SyncProjectionViews();
                Assert.That(owner.TryReadComparison(true, out _, out _), Is.True);
                Assert.That(owner.FrameSyncComparisonViewsCreated, Is.False);
                owner.HideComparisonViews(true, null);
                Assert.That(owner.ProjectionViewCount, Is.Zero);
                Assert.That(owner.TryReadComparison(true, out _, out _), Is.False);
            }
            finally
            {
                owner.DisposeProjectionViews();
                BattleContext.Return(context);
            }
        }

        [Test]
        public void FrameSyncComparisonViews_AreInstalledAsAPairAndDoNotDuplicate()
        {
            var world = new AbilityKit.World.ECS.EntityWorld();
            var flow = new GameFlowDomain((IGameHost)null, world.Create("comparison-flow"));
            var owner = new BattlePresentationSessionResources();
            var context = BattleContext.Rent();
            const string scope = null;
            var prediction = new TestProjectionViewSource(new WorldId("prediction"), new TestProjectionProducer());
            var confirmed = new TestProjectionViewSource(new WorldId("confirmed"), new TestProjectionProducer());
            try
            {
                owner.ShowFrameSyncComparisonViews(scope, context, flow, entity => entity.Destroy(),
                    () => prediction, () => null);
                Assert.That(owner.FrameSyncComparisonViewsCreated, Is.False);
                Assert.That(owner.ProjectionViewCount, Is.Zero);

                owner.ShowFrameSyncComparisonViews(scope, context, flow, entity => entity.Destroy(),
                    () => prediction, () => confirmed);
                Assert.That(owner.FrameSyncComparisonViewsCreated, Is.True);
                owner.ShowFrameSyncComparisonViews(scope, context, flow, entity => entity.Destroy(),
                    () => throw new System.InvalidOperationException(), () => throw new System.InvalidOperationException());
                var views = new List<BattleProjectionViewInfo>();
                owner.GetProjectionViews(views);
                Assert.That(views.ConvertAll(view => view.Role), Is.EquivalentTo(new[]
                {
                    BattleProjectionViewRole.Prediction, BattleProjectionViewRole.Confirmed,
                }));
                Assert.That(views.TrueForAll(view => view.Capabilities == BattleProjectionViewCapabilities.Actors), Is.True);
                Assert.That(prediction.SubscribeCount + confirmed.SubscribeCount, Is.Zero);

                owner.DisposeProjectionViews();
                Assert.That(owner.ProjectionViewCount, Is.Zero);
                Assert.That(owner.FrameSyncComparisonViewsCreated, Is.False);
            }
            finally
            {
                owner.DisposeProjectionViews();
                BattleContext.Return(context);
            }
        }

        [Test]
        public void PredictionViewOwner_AttachesTwoInstancesAndDisposesSeparately()
        {
            var world = new AbilityKit.World.ECS.EntityWorld();
            var root = world.Create("flow-root");
            var flow = new GameFlowDomain((IGameHost)null, root);
            var owner = new BattlePresentationSessionResources();
            var source = BattleContext.Rent();
            var leftProducer = new TestProjectionProducer();
            var rightProducer = new TestProjectionProducer();
            var leftSource = new TestProjectionViewSource(new WorldId("left"), leftProducer);
            var rightSource = new TestProjectionViewSource(new WorldId("right"), rightProducer);
            try
            {
                Assert.That(owner.AddProjectionView("left", BattleProjectionViewRole.Prediction,
                    leftSource, source, flow,
                    new Vector3(100, 0, 0), entity => entity.Destroy()), Is.True);
                Assert.That(root.TryGetRef(out ProjectedBattleViewFeature firstBound), Is.True);
                var actorOnlyView = (IViewFeatureRuntime)firstBound;
                Assert.That(actorOnlyView.Vfx, Is.Null);
                Assert.That(actorOnlyView.EventSink, Is.Null);
                Assert.That(actorOnlyView.AreaVfxPool, Is.Null);
                Assert.That(actorOnlyView.CameraController, Is.Null);
                Assert.That(owner.AddProjectionView("right", BattleProjectionViewRole.Auxiliary,
                    rightSource, source, flow,
                    new Vector3(-100, 0, 0), entity => entity.Destroy(),
                    BattleProjectionViewCapabilities.Events), Is.True);
                Assert.That(owner.ProjectionViewCount, Is.EqualTo(2));
                Assert.That(owner.PredictionViewCount, Is.EqualTo(1));
                Assert.That(owner.AddProjectionView("left", BattleProjectionViewRole.Auxiliary,
                    rightSource, source, flow,
                    Vector3.zero, entity => entity.Destroy()), Is.False);
                Assert.That(owner.AddProjectionView("missing-events", BattleProjectionViewRole.Auxiliary,
                    new ActorOnlyProjectionViewSource(leftProducer), source, flow,
                    Vector3.zero, entity => entity.Destroy(),
                    BattleProjectionViewCapabilities.Events), Is.False);
                Assert.That(owner.AddProjectionView("duplicate-events", BattleProjectionViewRole.Auxiliary,
                    rightSource, source, flow, Vector3.zero, entity => entity.Destroy(),
                    BattleProjectionViewCapabilities.Events), Is.False);
                Assert.That(owner.AddProjectionView("camera-without-owner", BattleProjectionViewRole.Auxiliary,
                    leftSource, source, flow, Vector3.zero, entity => entity.Destroy(),
                    BattleProjectionViewCapabilities.Camera), Is.False);
                Assert.That(owner.ProjectionViewCount, Is.EqualTo(2));
                Assert.That(root.TryGetRef(out ConfirmedBattleViewFeature confirmedBound), Is.False);
                Assert.That(owner.TryGetProjectionView("right", out var rightInfo), Is.True);
                Assert.That(rightInfo.Role, Is.EqualTo(BattleProjectionViewRole.Auxiliary));
                Assert.That(rightInfo.SourceWorldId, Is.EqualTo(rightSource.WorldId));
                Assert.That(rightInfo.Capabilities & BattleProjectionViewCapabilities.Vfx,
                    Is.EqualTo(BattleProjectionViewCapabilities.Vfx));
                var registered = new List<BattleProjectionViewInfo>();
                owner.GetProjectionViews(registered);
                Assert.That(registered.Count, Is.EqualTo(2));
                Assert.That(owner.TryGetProjectionContext("left", out var leftContext), Is.True);
                Assert.That(owner.TryGetProjectionContext("right", out var rightContext), Is.True);

                leftProducer.Set(1, 3);
                rightProducer.Set(2, 7);
                owner.SyncProjectionViews();
                Assert.That(Position(leftContext, 1).x, Is.EqualTo(103));
                Assert.That(Position(rightContext, 2).x, Is.EqualTo(-93));
                Assert.That(leftContext.EntityLookup.TryResolve(leftContext.EntityWorld,
                    new BattleNetId(2), out _), Is.False);
                Assert.That(leftSource.SubscribeCount, Is.Zero);
                Assert.That(rightSource.SubscribeCount, Is.EqualTo(1));
                Assert.That(rightSource.LastEventContext.WorldOffset.X, Is.EqualTo(-100));
                Assert.That(rightSource.LastEventContext.CurrentFrame, Is.EqualTo(10));

                leftSource.Producer = null;
                owner.SyncProjectionViews();
                Assert.That(leftContext.EntityLookup.TryResolve(leftContext.EntityWorld,
                    new BattleNetId(1), out _), Is.False);
                Assert.That(Position(rightContext, 2).x, Is.EqualTo(-93));
                Assert.That(owner.ProjectionViewCount, Is.EqualTo(2));
                leftSource.Producer = leftProducer;
                owner.SyncProjectionViews();
                Assert.That(Position(leftContext, 1).x, Is.EqualTo(103));

                Assert.That(rightContext.EntityLookup.TryResolve(rightContext.EntityWorld,
                    new BattleNetId(2), out var oldRight), Is.True);
                rightSource.ProjectionEpoch++;
                owner.SyncProjectionViews();
                Assert.That(oldRight.IsValid, Is.False);
                Assert.That(Position(rightContext, 2).x, Is.EqualTo(-93));
                Assert.That(rightSource.SubscribeCount, Is.EqualTo(2));
                Assert.That(rightSource.DisposeCount, Is.EqualTo(1));
                Assert.That(rightSource.LastEventContext.ProjectionEpoch, Is.EqualTo(1));

                rightSource.Producer = null;
                owner.SyncProjectionViews();
                Assert.That(rightContext.EntityLookup.TryResolve(rightContext.EntityWorld,
                    new BattleNetId(2), out _), Is.False);
                Assert.That(rightSource.DisposeCount, Is.EqualTo(2));
                rightSource.Producer = rightProducer;
                owner.SyncProjectionViews();
                Assert.That(Position(rightContext, 2).x, Is.EqualTo(-93));
                Assert.That(rightSource.SubscribeCount, Is.EqualTo(3));

                leftSource.Producer = leftProducer;
                leftSource.ThrowOnRead = true;
                var originalSink = Log.Sink;
                try
                {
                    Log.SetSink(NullLogSink.Instance);
                    Assert.DoesNotThrow(owner.SyncProjectionViews);
                }
                finally
                {
                    Log.SetSink(originalSink);
                }
                Assert.That(Position(rightContext, 2).x, Is.EqualTo(-93));
                leftSource.ThrowOnRead = false;
                owner.SyncProjectionViews();
                Assert.That(Position(leftContext, 1).x, Is.EqualTo(103));

                var roots = Object.FindObjectsOfType<BattleViewHierarchyRoot>(true);
                Assert.That(roots.Length, Is.EqualTo(2));
                Assert.That(roots[0], Is.Not.SameAs(roots[1]));

                Assert.That(owner.RemoveProjectionView("left"), Is.True);
                Assert.That(owner.ProjectionViewCount, Is.EqualTo(1));
                Assert.That(root.TryGetRef(out ProjectedBattleViewFeature remainingBound), Is.True);
                Assert.That(remainingBound, Is.Not.SameAs(firstBound));
                Assert.That(owner.RemoveProjectionView("left"), Is.False);
                owner.DisposeProjectionViews();
                owner.DisposeProjectionViews();
                Assert.That(owner.ProjectionViewCount, Is.Zero);
                Assert.That(rightSource.DisposeCount, Is.EqualTo(3));
                Assert.That(root.TryGetRef(out ProjectedBattleViewFeature projectedAfterDispose), Is.False);
            }
            finally
            {
                owner.DisposeProjectionViews();
                BattleContext.Return(source);
                if (root.IsValid) root.Destroy();
                flow.Shutdown();
            }
        }

        private sealed class TestProjectionViewSource : IBattleProjectionViewSource,
            IBattleProjectionViewEpochSource, IBattleProjectionViewEventSource
        {
            public TestProjectionViewSource(WorldId worldId, IActorProjectionProducer producer)
            {
                WorldId = worldId;
                Producer = producer;
            }

            public WorldId WorldId { get; }
            public IActorProjectionProducer Producer { get; set; }
            public long ProjectionEpoch { get; set; }
            public int SubscribeCount { get; private set; }
            public int DisposeCount { get; private set; }
            public BattleProjectionViewEventContext LastEventContext { get; private set; }
            public bool ThrowOnRead { get; set; }

            public System.IDisposable SubscribeEvents(IBattleViewEventSink sink,
                BattleProjectionViewEventContext context)
            {
                Assert.That(sink, Is.Not.Null);
                LastEventContext = context;
                SubscribeCount++;
                return new TestSubscription(() => DisposeCount++);
            }

            public bool TryGetProjection(out IActorProjectionProducer producer, out int frame)
            {
                if (ThrowOnRead) throw new System.InvalidOperationException("source unavailable");
                producer = Producer;
                frame = 10;
                return producer != null;
            }
        }

        private sealed class ActorOnlyProjectionViewSource : IBattleProjectionViewSource
        {
            private readonly IActorProjectionProducer _producer;

            public ActorOnlyProjectionViewSource(IActorProjectionProducer producer) =>
                _producer = producer;

            public WorldId WorldId => new WorldId("actor-only");

            public bool TryGetProjection(out IActorProjectionProducer producer, out int frame)
            {
                producer = _producer;
                frame = 0;
                return true;
            }
        }

        private sealed class TestSubscription : System.IDisposable
        {
            private readonly System.Action _dispose;
            private bool _disposed;

            public TestSubscription(System.Action dispose) => _dispose = dispose;

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _dispose();
            }
        }

        private static Vector3 Position(BattleContext context, int actorId)
        {
            Assert.That(context.EntityLookup.TryResolve(context.EntityWorld,
                new BattleNetId(actorId), out var entity), Is.True);
            Assert.That(entity.TryGetRef(out BattleTransformComponent transform), Is.True);
            return transform.Position;
        }

        private sealed class TestProjectionProducer : IActorProjectionProducer
        {
            public int ModelCode { get; set; } = 42;
            private readonly Dictionary<int, float> _positions = new Dictionary<int, float>();

            public void Set(int actorId, float x) => _positions[actorId] = x;
            public void Clear() => _positions.Clear();

            public ActorProjectionData ExtractFull(int actorId) =>
                _positions.TryGetValue(actorId, out var x)
                    ? Create(actorId, x, ActorProjectionFields.FullState)
                    : default;

            public ActorProjectionData ExtractSpawn(int actorId) =>
                _positions.TryGetValue(actorId, out var x)
                    ? Create(actorId, x, ActorProjectionFields.SpawnInfo)
                    : default;

            public void ExtractAll(List<ActorProjectionData> buffer)
            {
                buffer.Clear();
                foreach (var actor in _positions)
                    buffer.Add(ExtractFull(actor.Key));
            }

            private ActorProjectionData Create(int actorId, float x,
                ActorProjectionFields fields) =>
                new ActorProjectionData(actorId, x, 0, 0, 0, 0, 0, 1,
                    1, 1, 1, 100, 100, 1, 0, 0, 1, ModelCode, 0, fields);
        }
    }
}
