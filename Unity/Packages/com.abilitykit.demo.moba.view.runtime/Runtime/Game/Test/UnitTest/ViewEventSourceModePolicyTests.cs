using System;
using AbilityKit.Ability.Host;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Battle.ViewEvents;
using AbilityKit.Protocol.Moba;
using NUnit.Framework;
using FrameSnapshotDispatcher = AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher;
using BattleViewEventSourceMode = AbilityKit.Game.Flow.BattleViewEventSourceMode;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class ViewEventSourceModePolicyTests
    {
        [Test]
        public void Resolve_DefaultsToSnapshotOnly_WhenContextIsNull()
        {
            var policy = new ViewEventSourceModePolicy();

            var mode = policy.Resolve(null);

            Assert.AreEqual(BattleViewEventSourceMode.SnapshotOnly, mode);
        }

        [Test]
        public void ShouldUseTriggerAdapter_MatchesTriggerAndHybridModes()
        {
            var policy = new ViewEventSourceModePolicy();

            Assert.IsFalse(policy.ShouldUseTriggerAdapter(BattleViewEventSourceMode.SnapshotOnly));
            Assert.IsTrue(policy.ShouldUseTriggerAdapter(BattleViewEventSourceMode.TriggerOnly));
            Assert.IsTrue(policy.ShouldUseTriggerAdapter(BattleViewEventSourceMode.Hybrid));
        }

        [Test]
        public void ShouldUseSnapshotAdapter_MatchesSnapshotAndHybridModes()
        {
            var policy = new ViewEventSourceModePolicy();

            Assert.IsTrue(policy.ShouldUseSnapshotAdapter(BattleViewEventSourceMode.SnapshotOnly));
            Assert.IsFalse(policy.ShouldUseSnapshotAdapter(BattleViewEventSourceMode.TriggerOnly));
            Assert.IsTrue(policy.ShouldUseSnapshotAdapter(BattleViewEventSourceMode.Hybrid));
        }

        [Test]
        public void HybridDamagePresentation_HasExactlyOneTransientOwner()
        {
            Assert.IsFalse(BattleDamagePresentationSourcePolicy.ShouldPresentTrigger(BattleViewEventSourceMode.Hybrid));
            Assert.IsTrue(BattleDamagePresentationSourcePolicy.ShouldPresentSnapshot(BattleViewEventSourceMode.Hybrid));
            Assert.IsTrue(BattleDamagePresentationSourcePolicy.ShouldPresentSnapshot(BattleViewEventSourceMode.SnapshotOnly));
            Assert.IsFalse(BattleDamagePresentationSourcePolicy.ShouldPresentTrigger(BattleViewEventSourceMode.SnapshotOnly));
        }

        [Test]
        public void StateSyncTriggerOnly_CannotPresentUnconfirmedDamage()
        {
            Assert.IsTrue(BattleDamagePresentationSourcePolicy.ShouldPresentTrigger(BattleViewEventSourceMode.TriggerOnly));
            Assert.IsFalse(BattleDamagePresentationSourcePolicy.ShouldPresentTrigger(
                BattleViewEventSourceMode.TriggerOnly, usesStateSyncAuthority: true));
        }

        [Test]
        public void TriggerAdapter_RebindsWhenSessionSourceChanges()
        {
            var context = new BattleContext
            {
                Plan = BattleStartPlanBuilder
                    .ForWorld("view-events", "battle", "client", "p1", 30, 0)
                    .WithSync(BattleSyncMode.Lockstep, BattleViewEventSourceMode.TriggerOnly)
                    .Build(),
            };
            var runtime = (IViewFeatureRuntime)new ConfirmedBattleViewFeature(context);
            runtime.EventSink = new DebugBattleViewEventSink(8);
            var lifecycle = new ViewEventAdapterLifecycle();
            var first = new ProbeTriggerSource { Available = false };
            var second = new ProbeTriggerSource();

            try
            {
                lifecycle.Attach(runtime);
                Assert.IsNull(runtime.TriggerAdapter);

                context.TriggerViewEventSource = first;
                lifecycle.Refresh(runtime);
                Assert.IsNull(runtime.TriggerAdapter);

                first.Available = true;
                lifecycle.Refresh(runtime);
                lifecycle.Refresh(runtime);
                Assert.AreEqual(2, first.SubscribeCount);
                Assert.AreEqual(1, first.SuccessfulSubscribeCount);
                Assert.IsNotNull(runtime.TriggerAdapter);

                context.TriggerViewEventSource = second;
                lifecycle.Refresh(runtime);
                Assert.AreEqual(1, first.DisposeCount);
                Assert.AreEqual(1, second.SubscribeCount);

                context.TriggerViewEventSource = null;
                lifecycle.Refresh(runtime);
                Assert.AreEqual(1, second.DisposeCount);
                Assert.IsNull(runtime.TriggerAdapter);

                context.TriggerViewEventSource = first;
                lifecycle.Refresh(runtime);
                lifecycle.Detach(runtime);
                Assert.AreEqual(2, first.DisposeCount);
                Assert.IsNull(runtime.TriggerAdapter);
            }
            finally
            {
                lifecycle.Detach(runtime);
            }
        }

        [Test]
        public void SnapshotAdapter_PartialFailureCleansAndRetriesWithoutDuplicateConsumers()
        {
            var context = new BattleContext
            {
                Plan = BattleStartPlanBuilder.ForWorld("view-retry", "battle", "client", "p1", 30, 0)
                    .WithSync(BattleSyncMode.Lockstep, BattleViewEventSourceMode.SnapshotOnly).Build(),
            };
            var runtime = (IViewFeatureRuntime)new ConfirmedBattleViewFeature(context);
            var sink = new DebugBattleViewEventSink(8);
            runtime.EventSink = sink;
            var lifecycle = new ViewEventAdapterLifecycle();
            using var dispatcher = CreateViewDispatcher(omitCue: true);
            var decodes = 0;
            dispatcher.Register<ActorTransformData[]>(MobaOpCodes.Snapshot.ActorTransform,
                (in WorldStateSnapshot _, out ActorTransformData[] value) =>
                { decodes++; value = Array.Empty<ActorTransformData>(); return true; });
            var packet = new FramePacket(default, new AbilityKit.Ability.FrameSync.FrameIndex(1), null,
                new WorldStateSnapshot(MobaOpCodes.Snapshot.ActorTransform, Array.Empty<byte>()));
            context.BindSnapshotRouting(dispatcher, null, null);
            try
            {
                Assert.Throws<InvalidOperationException>(() => lifecycle.Attach(runtime));
                Assert.That(runtime.SnapshotAdapter, Is.Null);
                dispatcher.Feed(packet);
                Assert.That(decodes, Is.Zero, "失败构造不能泄露已建立的类型化订阅。");
                PresentationCueSnapshotRoute.RegisterDecoder(dispatcher);
                lifecycle.Refresh(runtime);
                lifecycle.Refresh(runtime);
                dispatcher.Feed(packet);
                Assert.That(sink.Total, Is.EqualTo(1));
                Assert.That(decodes, Is.EqualTo(1));
                lifecycle.Detach(runtime);
                dispatcher.Feed(packet);
                Assert.That(sink.Total, Is.EqualTo(1));
            }
            finally { lifecycle.Detach(runtime); }
        }

        [Test]
        public void SnapshotAdapter_RebindsWhenDispatcherChanges()
        {
            var context = new BattleContext
            {
                Plan = BattleStartPlanBuilder
                    .ForWorld("view-events", "battle", "client", "p1", 30, 0)
                    .WithSync(BattleSyncMode.Lockstep, BattleViewEventSourceMode.SnapshotOnly)
                    .Build(),
            };
            var runtime = (IViewFeatureRuntime)new ConfirmedBattleViewFeature(context);
            runtime.EventSink = new DebugBattleViewEventSink(8);
            var lifecycle = new ViewEventAdapterLifecycle();
            var first = CreateViewDispatcher();
            var second = CreateViewDispatcher();
            try
            {
                lifecycle.Attach(runtime);
                Assert.IsNull(runtime.SnapshotAdapter);
                var generation = context.BindSnapshotRouting(first, null, null);
                lifecycle.Refresh(runtime);
                var firstAdapter = runtime.SnapshotAdapter;
                Assert.IsNotNull(firstAdapter);
                lifecycle.Refresh(runtime);
                Assert.AreSame(firstAdapter, runtime.SnapshotAdapter);

                Assert.IsTrue(context.ClearSnapshotRouting(generation, first));
                lifecycle.Refresh(runtime);
                Assert.IsNull(runtime.SnapshotAdapter);

                generation = context.BindSnapshotRouting(second, null, null);
                lifecycle.Refresh(runtime);
                Assert.IsNotNull(runtime.SnapshotAdapter);
                Assert.AreNotSame(firstAdapter, runtime.SnapshotAdapter);
                context.ClearSnapshotRouting(generation, second);
            }
            finally
            {
                lifecycle.Detach(runtime);
                first.Dispose();
                second.Dispose();
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SnapshotAdapter_StopsOldCallbacksBeforeRefreshAfterSinkOrGenerationChange(bool replaceSink)
        {
            var context = new BattleContext
            {
                Plan = BattleStartPlanBuilder.ForWorld("view-rebind", "battle", "client", "p1", 30, 0)
                    .WithSync(BattleSyncMode.Lockstep, BattleViewEventSourceMode.SnapshotOnly).Build(),
            };
            var runtime = (IViewFeatureRuntime)new ConfirmedBattleViewFeature(context);
            var firstSink = new DebugBattleViewEventSink(8);
            var nextSink = replaceSink ? new DebugBattleViewEventSink(8) : firstSink;
            runtime.EventSink = firstSink;
            var lifecycle = new ViewEventAdapterLifecycle();
            using var dispatcher = CreateViewDispatcher();
            dispatcher.Register<ActorTransformData[]>(MobaOpCodes.Snapshot.ActorTransform,
                (in WorldStateSnapshot _, out ActorTransformData[] entries) =>
                { entries = Array.Empty<ActorTransformData>(); return true; });
            var packet = new FramePacket(default, new AbilityKit.Ability.FrameSync.FrameIndex(1), null,
                new WorldStateSnapshot(MobaOpCodes.Snapshot.ActorTransform, Array.Empty<byte>()));
            var generation = context.BindSnapshotRouting(dispatcher, null, null);
            try
            {
                lifecycle.Attach(runtime);
                var firstAdapter = runtime.SnapshotAdapter;
                dispatcher.Feed(packet);
                Assert.That(firstSink.Total, Is.EqualTo(1));

                if (replaceSink)
                    runtime.EventSink = nextSink;
                else
                    generation = context.BindSnapshotRouting(dispatcher, null, null);
                dispatcher.Feed(packet);
                Assert.That(firstSink.Total, Is.EqualTo(1), "旧视图在刷新前也不能继续消费。");
                Assert.That(nextSink.Total, Is.EqualTo(replaceSink ? 0 : 1));

                lifecycle.Refresh(runtime);
                Assert.That(runtime.SnapshotAdapter, Is.Not.SameAs(firstAdapter));
                lifecycle.Refresh(runtime);
                dispatcher.Feed(packet);
                Assert.That(nextSink.Total, Is.EqualTo(replaceSink ? 1 : 2));
                Assert.That(firstSink.Total, Is.EqualTo(replaceSink ? 1 : 2));
            }
            finally
            {
                lifecycle.Detach(runtime);
                context.ClearSnapshotRouting(generation, dispatcher);
            }
        }

        private static FrameSnapshotDispatcher CreateViewDispatcher(bool omitCue = false)
        {
            var dispatcher = new FrameSnapshotDispatcher();
            dispatcher.Register<BattleEnterGameSnapshot>(MobaOpCodes.Snapshot.EnterGame,
                (in WorldStateSnapshot _, out BattleEnterGameSnapshot value) => { value = default; return false; });
            dispatcher.Register<ActorTransformData[]>(MobaOpCodes.Snapshot.ActorTransform,
                (in WorldStateSnapshot _, out ActorTransformData[] value) => { value = null; return false; });
            dispatcher.Register<ProjectileEventData[]>(MobaOpCodes.Snapshot.ProjectileEvent,
                (in WorldStateSnapshot _, out ProjectileEventData[] value) => { value = null; return false; });
            dispatcher.Register<AreaEventData[]>(MobaOpCodes.Snapshot.AreaEvent,
                (in WorldStateSnapshot _, out AreaEventData[] value) => { value = null; return false; });
            dispatcher.Register<DamageEventData[]>(MobaOpCodes.Snapshot.DamageEvent,
                (in WorldStateSnapshot _, out DamageEventData[] value) => { value = null; return false; });
            if (!omitCue)
                dispatcher.Register<PresentationCueData[]>(MobaOpCodes.Snapshot.PresentationCue,
                    (in WorldStateSnapshot _, out PresentationCueData[] value) => { value = null; return false; });
            return dispatcher;
        }

        private sealed class ProbeTriggerSource : IBattleTriggerViewEventSource
        {
            public int SubscribeCount;
            public int SuccessfulSubscribeCount;
            public int DisposeCount;
            public bool Available = true;

            public IDisposable Subscribe(AbilityKit.Game.Flow.Battle.ViewEvents.IBattleViewEventSink sink)
            {
                SubscribeCount++;
                if (!Available) return null;
                SuccessfulSubscribeCount++;
                return new ProbeSubscription(this);
            }

            private sealed class ProbeSubscription : IDisposable
            {
                private readonly ProbeTriggerSource _owner;
                private bool _disposed;

                public ProbeSubscription(ProbeTriggerSource owner) => _owner = owner;

                public void Dispose()
                {
                    if (_disposed) return;
                    _disposed = true;
                    _owner.DisposeCount++;
                }
            }
        }
    }
}
