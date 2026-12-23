using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Share.Effect;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Eventing;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Game.Battle.Vfx;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Battle.ViewEvents;
using AbilityKit.Game.Flow.Battle.ViewEvents.Snapshot;
using AbilityKit.Triggering.Eventing;
using AbilityKit.World.ECS;
using NUnit.Framework;
using BattleSyncMode = AbilityKit.Game.Flow.BattleSyncMode;
using BattleViewEventSourceMode = AbilityKit.Game.Flow.BattleViewEventSourceMode;
using EC = AbilityKit.World.ECS;
using SnapshotViewSink = AbilityKit.Game.Flow.Battle.ViewEvents.IBattleViewEventSink;
using WireCueCodec = AbilityKit.Protocol.Moba.StateSync.MobaPresentationCueSnapshotCodec;
using WireCueEntry = AbilityKit.Protocol.Moba.StateSync.MobaPresentationCueSnapshotEntry;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class PresentationCuePredictionReconciliationTests
    {
        [Test]
        public void Cue_route_preserves_batch_order_generation_guard_and_disposal()
        {
            var context = BattleContext.Rent();
            try
            {
                using var routing = ConfirmedViewSnapshotRuntime.Create(context);
                var sink = new RecordingCueSink();
                var isCurrent = true;
                using var adapter = new BattleSnapshotViewAdapter(routing.Snapshots, sink, () => isCurrent);
                var snapshot = new WorldStateSnapshot(PresentationCueSnapshotRoute.OpCode, WireCueCodec.Serialize(new[]
                {
                    new WireCueEntry { RequestKey = "first", SourceFrame = 19, SnapshotKind = (int)PresentationCueSnapshotKind.ActiveBaseline },
                    new WireCueEntry { RequestKey = "second", SnapshotKind = (int)PresentationCueSnapshotKind.ActiveBaseline },
                    new WireCueEntry { SnapshotKind = (int)PresentationCueSnapshotKind.ActiveBaselineEnd },
                }));
                var packet = new FramePacket(new WorldId("cue-adapter"), new FrameIndex(27), null, snapshot);
                routing.Snapshots.Feed(packet);

                Assert.That(sink.Batches, Has.Count.EqualTo(1));
                var entries = sink.Batches[0];
                Assert.That(entries, Has.Length.EqualTo(3));
                Assert.That(entries[0].RequestKey, Is.EqualTo("first"));
                Assert.That(entries[0].SourceFrame, Is.EqualTo(19));
                Assert.That(entries[1].RequestKey, Is.EqualTo("second"));
                Assert.That(entries[2].SnapshotKind, Is.EqualTo(PresentationCueSnapshotKind.ActiveBaselineEnd));
                routing.Snapshots.Feed(new CueEnvelope(packet.WorldId, snapshot));
                Assert.That(sink.Batches, Has.Count.EqualTo(2));
                Assert.That(sink.Frames, Is.EqualTo(new[] { 27, 0 }));

                isCurrent = false;
                routing.Snapshots.Feed(packet);
                Assert.That(sink.Batches, Has.Count.EqualTo(2));
                isCurrent = true;
                adapter.Dispose();
                routing.Snapshots.Feed(packet);
                Assert.That(sink.Batches, Has.Count.EqualTo(2));
            }
            finally
            {
                BattleContext.Return(context);
            }
        }

        [TestCase(BattleViewEventSourceMode.SnapshotOnly, true, false)]
        [TestCase(BattleViewEventSourceMode.TriggerOnly, false, true)]
        [TestCase(BattleViewEventSourceMode.Hybrid, true, true)]
        [TestCase((BattleViewEventSourceMode)99, false, false)]
        public void Cue_uses_same_snapshot_mode_in_view_and_diagnostics(
            BattleViewEventSourceMode mode, bool expectsCue, bool expectsTrigger)
        {
            var context = new BattleContext
            {
                Plan = BattleStartPlanBuilder.ForWorld("cue-mode", "battle", "client", "p1", 30, 0)
                    .WithSync(BattleSyncMode.Lockstep, mode).Build(),
            };
            using var routing = ConfirmedViewSnapshotRuntime.Create(context);
            var view = (IViewFeatureRuntime)new ConfirmedBattleViewFeature(context);
            var viewSink = new DebugBattleViewEventSink(8);
            view.EventSink = viewSink;
            var lifecycle = new ViewEventAdapterLifecycle();
            var bus = new EventBus();
            using var services = new WorldContainerBuilder().RegisterExternalInstance<IEventBus>(bus).Build();
            using var scope = services.CreateScope();
            using var world = new CueDiagnosticWorld(scope);
            using var pipeline = ConfirmedViewEventPipelineFactory.Create(world, mode, 8);
            var debugSink = pipeline.EventSink;
            var snapshot = new WorldStateSnapshot(PresentationCueSnapshotRoute.OpCode, WireCueCodec.Serialize(new[]
            {
                new WireCueEntry { RequestKey = "debug-cue" },
            }));
            var packet = new FramePacket(world.Id, new FrameIndex(27), null, snapshot);
            var hitKey = new EventKey<ProjectileHitEvent>(TriggeringIdUtil.GetEventEid(ProjectileTriggering.Events.Hit));
            const string cueLine = "PresentationCue: n=1";
            var expectedViewLines = new List<string>();
            var expectedDebugLines = new List<string>();
            if (expectsCue)
            {
                expectedViewLines.Add(cueLine);
                expectedDebugLines.Add(cueLine);
            }
            if (expectsTrigger) expectedDebugLines.Add("ProjectileHit: projectile=0, template=0");

            try
            {
                lifecycle.Attach(view);
                routing.Snapshots.Feed(packet);
                pipeline.Snapshots.Feed(packet);
                bus.Publish(hitKey, default);

                Assert.That(viewSink.GetRecentLines(), Is.EqualTo(expectedViewLines));
                Assert.That(debugSink.GetRecentLines(), Is.EqualTo(expectedDebugLines));

                pipeline.Dispose();
                bus.Publish(hitKey, default);
                Assert.That(debugSink.GetRecentLines(), Is.EqualTo(expectedDebugLines));
            }
            finally { lifecycle.Detach(view); }
        }

        [Test]
        public void Hybrid_diagnostics_without_world_still_subscribes_to_snapshots()
        {
            using var pipeline = ConfirmedViewEventPipelineFactory.Create(null, BattleViewEventSourceMode.Hybrid, 8);
            Assert.That(pipeline.SnapshotViewAdapter, Is.Not.Null);
            Assert.That(pipeline.TriggerBridge, Is.Null);
        }

        private sealed class CueDiagnosticWorld : IWorld
        {
            internal CueDiagnosticWorld(IWorldResolver services) => Services = services;
            public WorldId Id { get; } = new WorldId("cue-mode");
            public string WorldType => "test";
            public IWorldResolver Services { get; }
            public void Initialize() { }
            public void Tick(float deltaTime) { }
            public void Dispose() { }
        }

        private sealed class CueEnvelope : ISnapshotEnvelope
        {
            internal CueEnvelope(WorldId worldId, WorldStateSnapshot snapshot)
            {
                WorldId = worldId;
                Snapshot = snapshot;
            }

            public WorldId WorldId { get; }
            public WorldStateSnapshot? Snapshot { get; }
        }

        private sealed class RecordingCueSink : SnapshotViewSink
        {
            internal readonly List<PresentationCueData[]> Batches = new();
            internal readonly List<int> Frames = new();

            public void ApplyPresentationCues(PresentationCueData[] entries, int snapshotFrame)
            {
                Frames.Add(snapshotFrame);
                Batches.Add(entries);
            }

            public void OnDamageResult(in DamageResult result) { }
            public void OnProjectileHit(in ProjectileHitEvent evt) { }
            public void OnSummonEvent(string eventId, in DemoMobaSummonEventPayload payload) { }
            public void OnEnterGameSnapshot(ISnapshotEnvelope packet, BattleEnterGameSnapshot res) { }
            public void OnActorTransformSnapshot(ISnapshotEnvelope packet, ActorTransformData[] entries) { }
            public void OnProjectileEventSnapshot(ISnapshotEnvelope packet, ProjectileEventData[] entries) { }
            public void OnAreaEventSnapshot(ISnapshotEnvelope packet, AreaEventData[] entries) { }
            public void OnDamageEventSnapshot(ISnapshotEnvelope packet, DamageEventData[] entries) { }
            public bool RefreshPresentationState() => false;
            public void Tick() { }
            public void Clear() { }
        }

        [Test]
        public void Rejected_prediction_stops_even_when_authority_entry_uses_started_stage()
        {
            var resolver = new BattlePresentationCueResolver();
            var rejected = CreateCue(
                requestKey: "server-cast-q",
                predictionKey: 87,
                predictionState: PresentationCuePredictionState.Rejected,
                confirmedFrame: 121);

            var decision = resolver.Resolve(in rejected);

            Assert.AreEqual(BattlePresentationCueDecisionKind.Stop, decision.Kind);
            Assert.AreEqual(
                BattlePresentationCueRequestKey.FromPredictionKey(87),
                decision.RequestKey);
        }

        [Test]
        public void Prediction_key_correlates_client_and_server_entries_with_different_request_keys()
        {
            var predicted = CreateCue(
                requestKey: "client-local-q",
                predictionKey: 87,
                predictionState: PresentationCuePredictionState.Predicted,
                confirmedFrame: 0);
            var confirmed = CreateCue(
                requestKey: "server-authority-q",
                predictionKey: 87,
                predictionState: PresentationCuePredictionState.ServerConfirmed,
                confirmedFrame: 121);

            Assert.AreEqual(
                BattlePresentationCueRequestKey.From(in predicted),
                BattlePresentationCueRequestKey.From(in confirmed));
        }

        [Test]
        public void Reconciliation_tracker_ignores_older_authority_outcome_and_counts_results()
        {
            var tracker = new BattlePresentationCueReconciliationTracker(capacity: 4);
            var corrected = CreateCue(
                requestKey: "cast-q",
                predictionKey: 87,
                predictionState: PresentationCuePredictionState.Corrected,
                confirmedFrame: 125);
            var staleRejected = CreateCue(
                requestKey: "cast-q",
                predictionKey: 87,
                predictionState: PresentationCuePredictionState.Rejected,
                confirmedFrame: 124);
            var key = BattlePresentationCueRequestKey.From(in corrected);

            Assert.IsTrue(tracker.Accept(key, in corrected));
            Assert.IsFalse(tracker.Accept(key, in staleRejected));
            Assert.AreEqual(1L, tracker.CorrectedCount);
            Assert.AreEqual(0L, tracker.RejectedCount);
            Assert.AreEqual(1L, tracker.StaleUpdateCount);
        }

        [Test]
        public void View_handler_promotes_in_place_and_generation_change_destroys_old_view()
        {
            const int vfxId = 7101;
            var world = new EntityWorld();
            var root = world.Create("prediction-cue-root");
            var vfx = new BattleVfxManager(new VfxDatabase(new Dictionary<int, VfxDTO>
            {
                [vfxId] = new VfxDTO
                {
                    Id = vfxId,
                    Resource = "missing/prediction-cue",
                    DurationMs = 300,
                },
            }));
            var handler = new BattlePresentationCueViewEventHandler(world, null, vfx, in root);
            var predicted = CreateCue(
                requestKey: "client-projectile",
                predictionKey: 87,
                predictionState: PresentationCuePredictionState.Predicted,
                confirmedFrame: 0, cueKind: "projectile");
            var confirmed = CreateCue(
                requestKey: "server-projectile",
                predictionKey: 87,
                predictionState: PresentationCuePredictionState.ServerConfirmed,
                confirmedFrame: 121, cueKind: "projectile");
            var key = BattlePresentationCueRequestKey.From(in predicted);

            try
            {
                handler.HandleSnapshot(new[] { predicted });
                var predictedEntityId = GetActiveEntityId(handler, key);

                handler.HandleSnapshot(new[] { confirmed });
                var confirmedEntityId = GetActiveEntityId(handler, key);
                handler.HandleSnapshot(new[] { confirmed });

                Assert.AreEqual(predictedEntityId, confirmedEntityId);
                Assert.AreEqual(1L, handler.ConfirmedPredictionCount);
                Assert.AreEqual(1L, handler.DuplicatePredictionUpdateCount);

                var previousGeneration = handler.ReconciliationGeneration;
                Assert.IsTrue(handler.BeginReconciliationGeneration(previousGeneration + 1));
                Assert.IsFalse(world.IsAlive(predictedEntityId));
                Assert.Throws<System.InvalidOperationException>(() => GetActiveEntityId(handler, key));
                Assert.IsFalse(handler.BeginReconciliationGeneration(previousGeneration));
            }
            finally
            {
                if (root.IsValid && world.IsAlive(root.Id))
                {
                    world.DestroyRecursive(root.Id);
                }
            }
        }

        [Test]
        public void View_handler_rebind_baseline_is_idempotent_and_empty_baseline_clears_stale_view()
        {
            const int vfxId = 7101;
            var world = new EntityWorld();
            var root = world.Create("baseline-cue-root");
            var vfx = new BattleVfxManager(new VfxDatabase(new Dictionary<int, VfxDTO>
            {
                [vfxId] = new VfxDTO { Id = vfxId, Resource = "missing/baseline-cue", DurationMs = 300 },
            }));
            var handler = new BattlePresentationCueViewEventHandler(world, null, vfx, in root);
            var cue = CreateCue("persistent-aura", 0, PresentationCuePredictionState.None, 0,
                snapshotKind: PresentationCueSnapshotKind.ActiveBaseline,
                lifetime: PresentationCueLifetime.PersistentState,
                worldId: 44,
                generation: 1);
            var key = BattlePresentationCueRequestKey.From(in cue);

            try
            {
                handler.HandleSnapshot(new[]
                {
                    cue,
                    CreateBaselineEnd(worldId: 44, generation: 1),
                });
                var firstEntity = GetActiveEntityId(handler, key);

                handler.HandleSnapshot(new[]
                {
                    cue,
                    CreateBaselineEnd(worldId: 44, generation: 1),
                });
                Assert.AreEqual(firstEntity, GetActiveEntityId(handler, key));

                handler.HandleSnapshot(new[] { CreateBaselineEnd(worldId: 44, generation: 1) });
                Assert.IsFalse(world.IsAlive(firstEntity));
                Assert.Throws<System.InvalidOperationException>(() => GetActiveEntityId(handler, key));

                handler.ResetForAuthoritativeBaseline();
                handler.HandleSnapshot(new[]
                {
                    cue,
                    CreateBaselineEnd(worldId: 44, generation: 1),
                });
                Assert.IsTrue(world.IsAlive(GetActiveEntityId(handler, key)));
            }
            finally
            {
                if (root.IsValid && world.IsAlive(root.Id)) world.DestroyRecursive(root.Id);
            }
        }

        [Test]
        public void View_handler_accumulates_split_baseline_and_overwrites_same_generation()
        {
            const int vfxId = 7101;
            var world = new EntityWorld();
            var root = world.Create("split-baseline-root");
            var vfx = new BattleVfxManager(new VfxDatabase(new Dictionary<int, VfxDTO>
            {
                [vfxId] = new VfxDTO { Id = vfxId, Resource = "missing/split-baseline", DurationMs = 300 },
            }));
            var handler = new BattlePresentationCueViewEventHandler(world, null, vfx, in root);
            var first = CreateCue("first", 0, PresentationCuePredictionState.None, 0,
                PresentationCueSnapshotKind.ActiveBaseline, PresentationCueLifetime.PersistentState, 55, 7);
            var second = CreateCue("second", 0, PresentationCuePredictionState.None, 0,
                PresentationCueSnapshotKind.ActiveBaseline, PresentationCueLifetime.PersistentState, 55, 7);
            var firstKey = BattlePresentationCueRequestKey.From(in first);
            var secondKey = BattlePresentationCueRequestKey.From(in second);

            try
            {
                handler.HandleSnapshot(new[] { first });
                var firstId = GetActiveEntityId(handler, firstKey);
                handler.HandleSnapshot(new[] { second });
                Assert.IsTrue(world.IsAlive(firstId));
                handler.HandleSnapshot(new[] { CreateBaselineEnd(55, 7) });
                var secondId = GetActiveEntityId(handler, secondKey);
                Assert.IsTrue(world.IsAlive(firstId), "Both chunks are part of the same baseline.");

                handler.HandleSnapshot(new[] { second, CreateBaselineEnd(55, 7) });
                Assert.IsFalse(world.IsAlive(firstId), "A new completed baseline removes absent cues.");
                Assert.AreEqual(secondId, GetActiveEntityId(handler, secondKey));
            }
            finally
            {
                if (root.IsValid && world.IsAlive(root.Id)) world.DestroyRecursive(root.Id);
            }
        }

        private static PresentationCueData CreateCue(
            string requestKey,
            int predictionKey,
            PresentationCuePredictionState predictionState,
            int confirmedFrame,
            PresentationCueSnapshotKind snapshotKind = PresentationCueSnapshotKind.EventDelta,
            PresentationCueLifetime lifetime = PresentationCueLifetime.Unknown,
            long worldId = 0,
            long generation = 0,
            string cueKind = "skill.cast")
        {
            return new PresentationCueData(
                stage: PresentationCueStage.Started,
                cueKind: cueKind,
                cueVfxId: "",
                cueSfxId: "",
                templateId: 0,
                vfxId: 7101,
                sfxId: 0,
                requestKey: requestKey,
                sourceActorId: 11,
                targetActorId: 22,
                triggerEventId: 501,
                triggerEventName: "SkillCast",
                triggerId: 6001,
                phase: 1,
                priority: 0,
                order: 1,
                actionIndex: -1,
                interruptReason: 0,
                interruptSourceName: null,
                interruptTriggerId: 0,
                interruptConditionPassed: false,
                targets: null,
                positions: null,
                offsetX: 0f,
                offsetY: 0f,
                offsetZ: 0f,
                durationMsOverride: 300,
                scale: 1f,
                colorR: 1f,
                colorG: 1f,
                colorB: 1f,
                colorA: 1f,
                predictionKey: predictionKey,
                predictionState: predictionState,
                predictedFrame: 120,
                confirmedFrame: confirmedFrame,
                snapshotKind: snapshotKind,
                lifetime: lifetime,
                worldId: worldId,
                generation: generation);
        }

        private static PresentationCueData CreateBaselineEnd(long worldId, long generation)
        {
            return new PresentationCueData(
                stage: PresentationCueStage.None,
                cueKind: string.Empty,
                cueVfxId: string.Empty,
                cueSfxId: string.Empty,
                templateId: 0,
                vfxId: 0,
                sfxId: 0,
                requestKey: string.Empty,
                sourceActorId: 0,
                targetActorId: 0,
                triggerEventId: 0,
                triggerEventName: string.Empty,
                triggerId: 0,
                phase: 0,
                priority: 0,
                order: 0,
                actionIndex: -1,
                interruptReason: 0,
                interruptSourceName: null,
                interruptTriggerId: 0,
                interruptConditionPassed: false,
                targets: null,
                positions: null,
                offsetX: 0f,
                offsetY: 0f,
                offsetZ: 0f,
                durationMsOverride: 0,
                scale: 1f,
                colorR: 1f,
                colorG: 1f,
                colorB: 1f,
                colorA: 1f,
                lifetime: PresentationCueLifetime.PersistentState,
                snapshotKind: PresentationCueSnapshotKind.ActiveBaselineEnd,
                worldId: worldId,
                generation: generation);
        }

        private static EC.IEntityId GetActiveEntityId(
            BattlePresentationCueViewEventHandler handler,
            BattlePresentationCueRequestKey requestKey)
        {
            if (handler.TryGetActiveEntityId(requestKey, out var id)) return id;

            throw new System.InvalidOperationException("No active presentation cue entity was found.");
        }
    }
}
