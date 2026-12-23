using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Battle.Component;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Modules;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Room;
using AbilityKit.Protocol.Moba;
using AbilityKit.World.ECS;
using NUnit.Framework;
using UnityEngine;
using ActorDespawnData = AbilityKit.Demo.Moba.Share.ActorDespawnData;
using ActorDespawnReason = AbilityKit.Demo.Moba.Share.ActorDespawnReason;
using ActorSpawnSnapshotMapper = AbilityKit.Demo.Moba.Share.ActorSpawnSnapshotMapper;

namespace AbilityKit.Game.Test.UnitTest
{
    /// <summary>
    /// 跨客户端实体快照协议层验收测试。
    ///
    /// 验证目标：当一局战斗含 2+ 玩家时，<see cref="MobaActorSpawnSnapshotEntry"/> 的
    /// 序列化/反序列化路径能正确保持全部 actor（证明协议层支持多客户端实体同步）。
    ///
    /// 这是"演示级联机"验证金字塔的协议层基础。完整的 ECS 层测试（mock BattleContext
    /// + EntityWorld → ApplySpawn → 断言创建了 N 个实体）需要更重的装配，作为后续工作。
    /// </summary>
    [TestFixture]
    public sealed class MultiplayerEntitySnapshotAcceptanceTests
    {
        /// <summary>
        /// 换代前后均经过真实解码和生成命令；旧订阅不能在应用入口重新捕获新代继续写入。
        /// </summary>
        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ConfirmedRouting_RetirementStopsCommandsAndDirectProjection(bool reuseDispatcher, bool duringRaw)
        {
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);
            var context = new BattleContext { EntityWorld = world, EntityLookup = lookup, EntityFactory = factory };
            var original = factory.CreateCharacter(new BattleNetId(7));
            using var routing = ConfirmedViewSnapshotRuntime.Create(context);
            using var replacement = reuseDispatcher ? null : new AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher();
            void Replace() => context.BindSnapshotRouting(replacement ?? routing.Snapshots, null, null);
            if (duringRaw) routing.Snapshots.SnapshotReceived += (_, __) => Replace();
            else Replace();
            var independent = 0;
            using var independentSubscription = routing.Snapshots.Subscribe<AbilityKit.Demo.Moba.Share.ActorSpawnData[]>(
                MobaOpCodes.Snapshot.ActorSpawn, (_, __) => independent++);

            Feed(MobaOpCodes.Snapshot.ActorSpawn, MobaActorSpawnSnapshotCodec.Serialize(new[] {
                new MobaActorSpawnSnapshotEntry(8, (int)SpawnEntityKind.Character, 42, 0, 12, 0, 9) }));
            Feed(MobaOpCodes.Snapshot.ActorTransform, MobaActorTransformSnapshotCodec.Serialize(new[] {
                new MobaActorTransformSnapshotEntry(7, 12, 0, 9) }));
            Feed(MobaOpCodes.Snapshot.ActorDespawn, MobaActorDespawnSnapshotCodec.Serialize(new[] {
                new MobaActorDespawnSnapshotEntry(7, (byte)ActorDespawnReason.SceneCleanup) }));

            Assert.That(independent, Is.EqualTo(1), "只隔离旧作用域，独立消费者仍按派发器契约运行。");
            Assert.That(original.IsValid, Is.True);
            Assert.That(original.GetRef<BattleTransformComponent>().Position, Is.EqualTo(Vector3.zero));
            Assert.That(lookup.TryResolve(world, new BattleNetId(8), out _), Is.False);
            Assert.That(context.DirtyEntities, Is.Null.Or.Empty);

            void Feed(int opCode, byte[] payload) => routing.Snapshots.Feed(new FramePacket(
                new WorldId("confirmed-retired"), new FrameIndex(1), null, new WorldStateSnapshot(opCode, payload)));
        }

        [TestCase(false, 0)]
        [TestCase(false, 1)]
        [TestCase(false, 2)]
        [TestCase(true, 0)]
        [TestCase(true, 1)]
        [TestCase(true, 2)]
        public void SnapshotRouting_StageRetirementStopsRemainingStagesAndCommands(bool confirmed, int action)
        {
            var context = new BattleContext();
            var runtime = new BattleSessionRuntime();
            using var formal = confirmed ? null : runtime.SnapshotRouting;
            using var confirmation = confirmed ? ConfirmedViewSnapshotRuntime.Create(context) : null;
            if (!confirmed) formal.Build(BattleStartPlanBuilder.ForWorld("stages", "moba", "client", "1", 30, 0)
                .Build(), context, null, null, null);
            var snapshots = context.FrameSnapshots;
            var pipeline = context.SnapshotPipeline;
            var commands = context.CmdHandler;
            using var replacement = new AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher();
            var calls = new List<string>();
            const int opCode = 98766;
            snapshots.Register<int>(opCode, (in WorldStateSnapshot _, out int value) => { value = 1; return true; });
            pipeline.Register<int>(opCode, (in WorldStateSnapshot _, out int value) => { value = 1; return true; });
            FramePacket Packet() => new FramePacket(new WorldId("stages"), new FrameIndex(1), null,
                new WorldStateSnapshot(opCode, System.Array.Empty<byte>()));
            using var independent = snapshots.Subscribe<int>(opCode, (_, __) => calls.Add("independent"));
            using var first = pipeline.AddStage<int>(opCode, 0, (_, __, ___) =>
            {
                calls.Add("first");
                if (action == 0) context.BindSnapshotRouting(snapshots, pipeline, commands);
                else if (action == 1) context.BindSnapshotRouting(replacement, null, null);
                else if (confirmed) confirmation.Dispose();
                else formal.Dispose();
                snapshots.Feed(Packet());
            });
            using var last = pipeline.AddStage<int>(opCode, 1, (_, __, ___) => calls.Add("last"));
            commands.Register<int>(opCode, (_, __, ___) => calls.Add("command"));

            snapshots.Feed(Packet());
            snapshots.Feed(Packet());

            CollectionAssert.AreEqual(new[] { "first", "independent", "independent", "independent" }, calls);
            var current = context.FrameSnapshots;
            if (confirmed) confirmation.Dispose();
            else formal.Dispose();
            Assert.That(context.FrameSnapshots, Is.SameAs(current));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SnapshotRouting_StageCanBuildSuccessorAndContinueOnNewRouting(bool confirmed)
        {
            var context = new BattleContext();
            var runtime = new BattleSessionRuntime();
            using var formal = confirmed ? null : runtime.SnapshotRouting;
            using var confirmation = confirmed ? ConfirmedViewSnapshotRuntime.Create(context) : null;
            var plan = BattleStartPlanBuilder.ForWorld("successor", "moba", "client", "1", 30, 0).Build();
            if (!confirmed) formal.Build(plan, context, null, null, null);
            var retired = context.FrameSnapshots;
            var oldPipeline = context.SnapshotPipeline;
            const int opCode = 98768;
            var calls = new List<string>();
            AbilityKit.Core.Snapshots.Routing.ISnapshotDecoderRegistry.TryDecode<int> decoder =
                (in WorldStateSnapshot _, out int value) => { value = 1; return true; };
            ((AbilityKit.Core.Snapshots.Routing.ISnapshotDecoderRegistry)oldPipeline).RegisterDecoder(opCode, decoder);
            ConfirmedViewSnapshotRuntime successor = null;
            FramePacket Packet() => new FramePacket(new WorldId("successor"), new FrameIndex(1), null,
                new WorldStateSnapshot(opCode, System.Array.Empty<byte>()));
            using var first = oldPipeline.AddStage<int>(opCode, 0, (_, __, ___) =>
            {
                calls.Add("old-first");
                if (confirmed) successor = ConfirmedViewSnapshotRuntime.Create(context);
                else formal.Build(plan, context, null, null, null);
                ((AbilityKit.Core.Snapshots.Routing.ISnapshotDecoderRegistry)context.FrameSnapshots).RegisterDecoder(opCode, decoder);
                ((AbilityKit.Core.Snapshots.Routing.ISnapshotDecoderRegistry)context.SnapshotPipeline).RegisterDecoder(opCode, decoder);
                context.SnapshotPipeline.AddStage<int>(opCode, 0, (nextContext, nextEnvelope, nextValue) => calls.Add("new-stage"));
                context.CmdHandler.Register<int>(opCode, (nextContext, nextEnvelope, nextValue) => calls.Add("new-command"));
                context.FrameSnapshots.Feed(Packet());
            });
            using var last = oldPipeline.AddStage<int>(opCode, 1, (_, __, ___) => calls.Add("old-last"));
            try
            {
                retired.Feed(Packet());
                retired.Feed(Packet());
                var current = context.FrameSnapshots;
                if (confirmed) confirmation.Dispose();
                Assert.That(context.FrameSnapshots, Is.SameAs(current));
                context.FrameSnapshots.Feed(Packet());
                CollectionAssert.AreEqual(new[] { "old-first", "new-stage", "new-command", "new-stage", "new-command" }, calls);
            }
            finally
            {
                successor?.Dispose();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SnapshotRouting_LifecycleConsumedOnceAndPreservesReplacementActor(bool confirmed)
        {
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);
            var context = new BattleContext { EntityWorld = world, EntityLookup = lookup, EntityFactory = factory };
            var session = new BattleSessionRuntime();
            using var sessionRouting = confirmed ? null : session.SnapshotRouting;
            using var confirmedRouting = confirmed ? ConfirmedViewSnapshotRuntime.Create(context) : null;
            if (!confirmed) sessionRouting.Build(BattleStartPlanBuilder.ForWorld("once", "moba", "client", "1", 30, 0)
                .WithSync(BattleSyncMode.SnapshotAuthority, BattleViewEventSourceMode.SnapshotOnly).Build(),
                context, null, null, null);
            var store = new TestFeatureStore();
            store.Set(context);
            var phase = new GamePhaseContext(null, store, null);
            var feature = confirmed ? null : new BattleSyncFeature();
            feature?.OnAttach(phase);
            try
            {
                context.FrameSnapshots.Feed(new FramePacket(new WorldId("confirmed-once"), new FrameIndex(1), null,
                    new WorldStateSnapshot(MobaOpCodes.Snapshot.ActorSpawn, MobaActorSpawnSnapshotCodec.Serialize(new[] {
                        new MobaActorSpawnSnapshotEntry(7, (int)SpawnEntityKind.Character, 42, 0, 12, 0, 9) }))));
                Assert.That(context.DirtyEntities, Has.Count.EqualTo(1), "一次出生只能应用一次姿态。");
                Assert.That(lookup.TryResolve(world, new BattleNetId(7), out var original), Is.True);
                Assert.That(original.GetRef<BattleTransformComponent>().Position, Is.EqualTo(new Vector3(12, 0, 9)));
                IEntity replacement = default;
                var notifications = 0;
                context.ActorDespawning += (_, __) =>
                {
                    notifications++;
                    replacement = factory.CreateCharacter(new BattleNetId(7));
                };
                context.FrameSnapshots.Feed(new FramePacket(new WorldId("confirmed-once"), new FrameIndex(2), null,
                    new WorldStateSnapshot(MobaOpCodes.Snapshot.ActorDespawn, MobaActorDespawnSnapshotCodec.Serialize(new[] {
                        new MobaActorDespawnSnapshotEntry(7, (byte)ActorDespawnReason.SceneCleanup) }))));
                Assert.That(notifications, Is.EqualTo(1));
                Assert.That(original.IsValid, Is.False);
                Assert.That(replacement.IsValid, Is.True);
                Assert.That(lookup.TryResolve(world, new BattleNetId(7), out var current), Is.True);
                Assert.That(current.Id, Is.EqualTo(replacement.Id));
            }
            finally { feature?.OnDetach(phase); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ConfirmedRouting_RetiredRawPipelineAndDisposePreserveNewBinding(bool reuseDispatcher)
        {
            var context = new BattleContext();
            using var old = ConfirmedViewSnapshotRuntime.Create(context);
            var snapshots = old.Snapshots;
            var raw = 0;
            using var stage = old.Pipeline.AddStage<AbilityKit.Demo.Moba.Share.StateHashData>(
                MobaOpCodes.Snapshot.StateHash, 0, (_, __, ___) => raw++);
            void Feed() => snapshots.Feed(new FramePacket(new WorldId("raw"), new FrameIndex(1), null,
                new WorldStateSnapshot(MobaOpCodes.Snapshot.StateHash, MobaStateHashSnapshotCodec.Serialize(1, 7))));
            Feed();
            Assert.That(raw, Is.EqualTo(1));
            using var replacement = reuseDispatcher ? null : ConfirmedViewSnapshotRuntime.Create(context);
            if (reuseDispatcher) context.BindSnapshotRouting(snapshots, old.Pipeline, old.CmdHandler);
            var currentSnapshots = context.FrameSnapshots;
            var currentPipeline = context.SnapshotPipeline;
            var currentCommands = context.CmdHandler;
            Feed();
            Assert.That(raw, Is.EqualTo(1), "旧 raw 管线不能在新代执行。");
            old.Dispose();
            old.Dispose();
            Feed();
            Assert.That(context.FrameSnapshots, Is.SameAs(currentSnapshots));
            Assert.That(context.SnapshotPipeline, Is.SameAs(currentPipeline));
            Assert.That(context.CmdHandler, Is.SameAs(currentCommands));
        }

        /// <summary>
        /// 快照出生、状态插值及独立投影复用同一工厂映射，且保留各路径的退场语义。
        /// </summary>
        [TestCase(SpawnEntityKind.Character, BattleEntityKind.Character)]
        [TestCase(SpawnEntityKind.Projectile, BattleEntityKind.Projectile)]
        [TestCase(SpawnEntityKind.Minion, BattleEntityKind.Minion)]
        [TestCase(SpawnEntityKind.Summon, BattleEntityKind.Summon)]
        [TestCase(SpawnEntityKind.Building, BattleEntityKind.Building)]
        public void ActorRoutes_PreserveKindPoseAndLifecycleNotifications(SpawnEntityKind kind, BattleEntityKind expected)
        {
            foreach (var route in new[] { "spawn", "interpolation", "independent" })
            {
                var world = new EntityWorld(initialCapacity: 4);
                var lookup = new BattleEntityLookup();
                var context = new BattleContext { EntityWorld = world, EntityLookup = lookup,
                    EntityFactory = new BattleEntityFactory(world, lookup) };
                var despawns = 0;
                context.ActorDespawning += (actor, reason) =>
                {
                    Assert.That(actor.IsValid, Is.True);
                    Assert.That(reason, Is.EqualTo(ActorDespawnReason.SceneCleanup));
                    despawns++;
                };
                PredictionViewBridge bridge = null;
                if (route == "spawn")
                    BattleSnapshotEntityApplier.ApplySpawn(context, ActorSpawnSnapshotMapper.Map(new[] {
                        new MobaActorSpawnSnapshotEntry(7, (int)kind, 42, 3, 12, 0, 9) }));
                else if (route == "interpolation")
                {
                    var snapshot = new GatewayStateSyncSnapshot(1UL, 1, 0, true, new[] {
                        new GatewayStateSyncActorSnapshot(7, 12, 0, 9, 0, 0, 0, 20, 80, 2, (int)kind, 42, 3) });
                    BattleRemoteInterpolationApplier.Apply(context, in snapshot, 0);
                }
                else
                {
                    bridge = new PredictionViewBridge(world, lookup, context);
                    var projection = new AbilityKit.Network.Battle.Projection.ActorProjectionData(7, 12, 0, 9,
                        0, 0, 0, 1, 1, 1, 1, 20, 80, 2, 0, 0, (int)kind, 42, 3,
                        AbilityKit.Network.Battle.Projection.ActorProjectionFields.SpawnInfo);
                    bridge.ApplyActor(in projection);
                }
                Assert.That(lookup.TryResolve(world, new BattleNetId(7), out var entity), Is.True, route);
                Assert.That(entity.TryGetRef(out BattleEntityMetaComponent meta), Is.True);
                Assert.That(meta.Kind, Is.EqualTo(expected), route);
                Assert.That(meta.EntityCode, Is.EqualTo(42), route);
                Assert.That(entity.TryGetRef(out BattleTransformComponent transform), Is.True);
                Assert.That(transform.Position, Is.EqualTo(new Vector3(12, 0, 9)), route);
                Assert.That(context.DirtyEntities, Does.Contain(entity.Id), route);
                if (route == "spawn")
                    BattleSnapshotEntityApplier.ApplyDespawn(context, new[] { new ActorDespawnData(7, ActorDespawnReason.SceneCleanup) });
                else if (route == "interpolation")
                {
                    var empty = new GatewayStateSyncSnapshot(1UL, 2, 0, true, System.Array.Empty<GatewayStateSyncActorSnapshot>());
                    BattleRemoteInterpolationApplier.Apply(context, in empty, 0);
                }
                else bridge.RemoveActor(7, 2);
                Assert.That(world.AliveCount, Is.Zero, route);
                Assert.That(lookup.Count, Is.Zero, route);
                Assert.That(despawns, Is.EqualTo(route == "spawn" ? 1 : 0), route);
            }
        }

        /// <summary>
        /// 两个玩家英雄的 spawn 快照经序列化→反序列化后，actor 数量和字段保持一致。
        /// 这证明服务端把两个 actor 打成一个 payload 推给客户端时，客户端能正确解码出两个。
        /// </summary>
        [Test]
        public void SerializeThenDeserialize_TwoPlayerHeroes_PreservesBothActors()
        {
            var entries = new MobaActorSpawnSnapshotEntry[]
            {
                new MobaActorSpawnSnapshotEntry(
                    netId: 1001,
                    kind: (int)SpawnEntityKind.Character,
                    code: 1001,   // hero 1001 (廉颇)
                    ownerNetId: 1,
                    x: 10f, y: 0f, z: 20f),
                new MobaActorSpawnSnapshotEntry(
                    netId: 2002,
                    kind: (int)SpawnEntityKind.Character,
                    code: 1002,   // hero 1002 (小乔)
                    ownerNetId: 2,
                    x: -10f, y: 0f, z: -20f),
            };

            var payload = MobaActorSpawnSnapshotCodec.Serialize(entries);
            Assert.NotZero(payload.Length, "Serialized payload should not be empty.");

            var decoded = MobaActorSpawnSnapshotCodec.Deserialize(payload);
            Assert.AreEqual(2, decoded.Length, "Deserialized entries should contain both player heroes.");

            // 验证第一个 actor（owner 的英雄）
            Assert.AreEqual(1001, decoded[0].NetId);
            Assert.AreEqual((int)SpawnEntityKind.Character, decoded[0].Kind);
            Assert.AreEqual(1001, decoded[0].Code);
            Assert.AreEqual(1, decoded[0].OwnerNetId);
            Assert.AreEqual(10f, decoded[0].X);
            Assert.AreEqual(20f, decoded[0].Z);

            // 验证第二个 actor（member 的英雄）
            Assert.AreEqual(2002, decoded[1].NetId);
            Assert.AreEqual((int)SpawnEntityKind.Character, decoded[1].Kind);
            Assert.AreEqual(1002, decoded[1].Code);
            Assert.AreEqual(2, decoded[1].OwnerNetId);
            Assert.AreEqual(-10f, decoded[1].X);
            Assert.AreEqual(-20f, decoded[1].Z);
        }

        /// <summary>
        /// 混合实体类型（2 玩家英雄 + 1 投射物）的 spawn 快照也能正确保持。
        /// 这证明跨客户端场景下"我看到的对方投射物"也能正确解码。
        /// </summary>
        [Test]
        public void SerializeThenDeserialize_MixedCharactersAndProjectiles_PreservesAll()
        {
            var entries = new MobaActorSpawnSnapshotEntry[]
            {
                new MobaActorSpawnSnapshotEntry(1001, (int)SpawnEntityKind.Character, 1001, 1, 10f, 0f, 20f),
                new MobaActorSpawnSnapshotEntry(2002, (int)SpawnEntityKind.Character, 1002, 2, -10f, 0f, -20f),
                new MobaActorSpawnSnapshotEntry(3003, (int)SpawnEntityKind.Projectile, 5001, 1001, 5f, 0f, 10f),
            };

            var decoded = MobaActorSpawnSnapshotCodec.Deserialize(
                MobaActorSpawnSnapshotCodec.Serialize(entries));

            Assert.AreEqual(3, decoded.Length, "All three entities (2 heroes + 1 projectile) should survive round-trip.");

            var projectile = decoded.Single(e => e.Kind == (int)SpawnEntityKind.Projectile);
            Assert.AreEqual(3003, projectile.NetId);
            Assert.AreEqual(5001, projectile.Code);
            Assert.AreEqual(1001, projectile.OwnerNetId, "Projectile should reference its owner (hero 1001).");
        }

        /// <summary>
        /// 空 payload 反序列化返回空数组而非 null——ApplySpawn 能安全处理。
        /// </summary>
        [Test]
        public void Deserialize_EmptyPayload_ReturnsEmptyArray()
        {
            var decoded = MobaActorSpawnSnapshotCodec.Deserialize(null);
            Assert.NotNull(decoded);
            Assert.Zero(decoded.Length);

            decoded = MobaActorSpawnSnapshotCodec.Deserialize(System.Array.Empty<byte>());
            Assert.NotNull(decoded);
            Assert.Zero(decoded.Length);
        }

        // ===================================================================
        // WireStateSyncSnapshotPush 往返测试（验证修复后的解码路径）
        // ===================================================================

        /// <summary>
        /// 含 2 个玩家英雄的 StateSyncPush 经 WireRoomGatewayBinary（MemoryPack）编码→解码后，
        /// 全部字段保持一致。这直接验证 GatewayRoomClient.DeserializeStateSyncSnapshotPush
        /// 修复后的解码类型（WireStateSyncSnapshotPush）在多客户端 actor 场景下正确工作。
        ///
        /// 背景：此前 GatewayRoomClient 用 MobaWorldSnapshotCodec（BinaryObjectCodec）解码，
        /// 与服务端的 MemoryPack 编码不兼容，会静默产出空快照。2026-07-20 修复后改用
        /// WireRoomGatewayBinary.Deserialize&lt;WireStateSyncSnapshotPush&gt;，本测试验证该路径。
        /// </summary>
        [Test]
        public void WireStateSyncSnapshotPush_RoundTrip_PreservesTwoPlayerActors()
        {
            var push = new WireStateSyncSnapshotPush
            {
                WorldId = 12345,
                Frame = 100,
                Timestamp = 1.5,
                IsFullSnapshot = true,
                EventWatermark = 42,
                SchemaVersion = 3,
                RemovedActorIds = new List<int> { 3003, 4004 },
                EventEpoch = "epoch-20260725",
                Actors = new List<WireStateSyncActorSnapshot>
                {
                    new WireStateSyncActorSnapshot
                    {
                        ActorId = 1001, X = 10f, Y = 0f, Z = 20f,
                        Rotation = 0f, VelocityX = 1f, VelocityZ = 0f,
                        Hp = 1000f, HpMax = 1000f, TeamId = 1
                    },
                    new WireStateSyncActorSnapshot
                    {
                        ActorId = 2002, X = -10f, Y = 0f, Z = -20f,
                        Rotation = 180f, VelocityX = -1f, VelocityZ = 0f,
                        Hp = 800f, HpMax = 1000f, TeamId = 2
                    },
                }
            };

            var wire = WireRoomGatewayBinary.Serialize(in push);
            Assert.NotZero(wire.Count, "Wire payload should not be empty.");

            var decoded = WireRoomGatewayBinary.Deserialize<WireStateSyncSnapshotPush>(wire);

            // 快照级字段
            Assert.AreEqual(12345UL, decoded.WorldId);
            Assert.AreEqual(100, decoded.Frame);
            Assert.AreEqual(1.5, decoded.Timestamp, 0.001);
            Assert.IsTrue(decoded.IsFullSnapshot);
            Assert.AreEqual(42L, decoded.EventWatermark);
            Assert.AreEqual(3, decoded.SchemaVersion);
            Assert.AreEqual("epoch-20260725", decoded.EventEpoch);
            CollectionAssert.AreEqual(new[] { 3003, 4004 }, decoded.RemovedActorIds);

            // Actor 列表
            Assert.NotNull(decoded.Actors);
            Assert.AreEqual(2, decoded.Actors.Count, "Both player heroes should survive round-trip.");

            // 第一个 actor（owner 英雄）
            Assert.AreEqual(1001, decoded.Actors[0].ActorId);
            Assert.AreEqual(10f, decoded.Actors[0].X);
            Assert.AreEqual(20f, decoded.Actors[0].Z);
            Assert.AreEqual(1000f, decoded.Actors[0].Hp);
            Assert.AreEqual(1, decoded.Actors[0].TeamId);

            // 第二个 actor（member 英雄）
            Assert.AreEqual(2002, decoded.Actors[1].ActorId);
            Assert.AreEqual(-10f, decoded.Actors[1].X);
            Assert.AreEqual(-20f, decoded.Actors[1].Z);
            Assert.AreEqual(800f, decoded.Actors[1].Hp);
            Assert.AreEqual(2, decoded.Actors[1].TeamId);
        }

        /// <summary>
        /// Delta 快照（IsFullSnapshot=false）也能正确往返，且空 Actors 列表不 break 解码。
        /// </summary>
        [Test]
        public void WireStateSyncSnapshotPush_DeltaSnapshot_RoundTrip()
        {
            var push = new WireStateSyncSnapshotPush
            {
                WorldId = 999,
                Frame = 200,
                Timestamp = 3.0,
                IsFullSnapshot = false,
                Actors = null  // delta 快照可能不含 actor 数据
            };

            var wire = WireRoomGatewayBinary.Serialize(in push);
            var decoded = WireRoomGatewayBinary.Deserialize<WireStateSyncSnapshotPush>(wire);

            Assert.AreEqual(999UL, decoded.WorldId);
            Assert.AreEqual(200, decoded.Frame);
            Assert.IsFalse(decoded.IsFullSnapshot);
            // Actors 为 null 是合法的（delta 快照可能只含 Payload 字段）
        }

        [Test]
        public void WireReliableBattleEventPush_RoundTrip_PreservesRecoveryCursorAndEvents()
        {
            var push = new WireReliableBattleEventPush
            {
                BattleId = "battle-1",
                Epoch = "epoch-2",
                FirstAvailableSequence = 6,
                Watermark = 7,
                RetentionGap = true,
                Events = new List<WireReliableBattleEvent>
                {
                    new WireReliableBattleEvent
                    {
                        EventId = "event-6",
                        BattleId = "battle-1",
                        Epoch = "epoch-2",
                        Sequence = 6,
                        SourceFrame = 120,
                        EventType = 9,
                        Payload = new byte[] { 1, 2, 3 }
                    }
                }
            };

            var wire = WireRoomGatewayBinary.Serialize(in push);
            var decoded = WireRoomGatewayBinary.Deserialize<WireReliableBattleEventPush>(wire);

            Assert.AreEqual("battle-1", decoded.BattleId);
            Assert.AreEqual("epoch-2", decoded.Epoch);
            Assert.AreEqual(6L, decoded.FirstAvailableSequence);
            Assert.AreEqual(7L, decoded.Watermark);
            Assert.IsTrue(decoded.RetentionGap);
            Assert.NotNull(decoded.Events);
            Assert.AreEqual(1, decoded.Events.Count);
            Assert.AreEqual("event-6", decoded.Events[0].EventId);
            Assert.AreEqual(6L, decoded.Events[0].Sequence);
            Assert.AreEqual(120, decoded.Events[0].SourceFrame);
            Assert.AreEqual(9, decoded.Events[0].EventType);
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, decoded.Events[0].Payload);
        }

        [Test]
        public void WireAckReliableBattleEvents_RoundTrip_PreservesRequestAndResponse()
        {
            var request = new WireAckReliableBattleEventsReq
            {
                SessionToken = "session-1",
                BattleId = "battle-1",
                RoomId = "room-1",
                Epoch = "epoch-2",
                AckSequence = 7
            };
            var requestWire = WireRoomGatewayBinary.Serialize(in request);
            var decodedRequest =
                WireRoomGatewayBinary.Deserialize<WireAckReliableBattleEventsReq>(requestWire);

            Assert.AreEqual("session-1", decodedRequest.SessionToken);
            Assert.AreEqual("battle-1", decodedRequest.BattleId);
            Assert.AreEqual("room-1", decodedRequest.RoomId);
            Assert.AreEqual("epoch-2", decodedRequest.Epoch);
            Assert.AreEqual(7L, decodedRequest.AckSequence);

            var response = new WireAckReliableBattleEventsRes
            {
                Success = true,
                AcceptedAckSequence = 7,
                Message = "accepted"
            };
            var responseWire = WireRoomGatewayBinary.Serialize(in response);
            var decodedResponse =
                WireRoomGatewayBinary.Deserialize<WireAckReliableBattleEventsRes>(responseWire);

            Assert.IsTrue(decodedResponse.Success);
            Assert.AreEqual(7L, decodedResponse.AcceptedAckSequence);
            Assert.AreEqual("accepted", decodedResponse.Message);
        }

        // ===================================================================
        // 完整 ECS 层测试（验证 ApplySpawn → 实体创建 → Transform 写入）
        // ===================================================================

        /// <summary>
        /// 两个玩家英雄的 spawn 快照经 ApplySpawn 后，EntityWorld 创建了 2 个实体，
        /// 每个实体有正确的 BattleTransformComponent（位置与快照一致）。
        ///
        /// 这是"演示级联机"验证从协议层延伸到 ECS 层的关键测试：证明客户端收到含
        /// 两个玩家英雄的快照后，ApplySpawn 能在 EntityWorld 里创建两个独立实体——
        /// 即"我看到了对方的英雄"在数据层的闭环。
        /// </summary>
        [Test]
        public void ApplySpawn_TwoPlayerHeroes_CreatesTwoEntitiesWithCorrectTransforms()
        {
            // 最小 ECS 装配（EntityWorld 是轻量级实现，不依赖 Entitas 或 Unity 场景）
            var world = new EntityWorld(initialCapacity: 8);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);

            var ctx = new BattleContext
            {
                EntityWorld = world,
                EntityLookup = lookup,
                EntityFactory = factory
            };

            var entries = new MobaActorSpawnSnapshotEntry[]
            {
                new MobaActorSpawnSnapshotEntry(
                    netId: 1001, kind: (int)SpawnEntityKind.Character, code: 1001,
                    ownerNetId: 1, x: 10f, y: 0f, z: 20f),
                new MobaActorSpawnSnapshotEntry(
                    netId: 2002, kind: (int)SpawnEntityKind.Character, code: 1002,
                    ownerNetId: 2, x: -10f, y: 0f, z: -20f),
            };

            // Act
            BattleSnapshotEntityApplier.ApplySpawn(ctx, ActorSpawnSnapshotMapper.Map(entries));

            // Assert — 两个实体都被创建
            Assert.AreEqual(2, world.AliveCount,
                "Two player hero entities should have been created.");
            Assert.AreEqual(2, lookup.Count,
                "Lookup should have both entities bound by netId.");

            // 第一个英雄（owner）
            Assert.IsTrue(lookup.TryResolve(world, new BattleNetId(1001), out var hero1),
                "Owner hero (netId=1001) should be resolvable via lookup.");
            Assert.IsTrue(hero1.TryGetRef(out BattleTransformComponent t1));
            Assert.AreEqual(new Vector3(10f, 0f, 20f), t1.Position);

            // 第二个英雄（member）
            Assert.IsTrue(lookup.TryResolve(world, new BattleNetId(2002), out var hero2),
                "Member hero (netId=2002) should be resolvable via lookup.");
            Assert.IsTrue(hero2.TryGetRef(out BattleTransformComponent t2));
            Assert.AreEqual(new Vector3(-10f, 0f, -20f), t2.Position);
        }

        /// <summary>
        /// 对已有实体再次 ApplySpawn（updateExisting=true）时更新位置——
        /// 验证"远端英雄移动"在客户端的正确应用。
        /// </summary>
        [Test]
        public void ApplySpawn_ExistingEntity_UpdateExisting_UpdatesPosition()
        {
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);

            var ctx = new BattleContext
            {
                EntityWorld = world,
                EntityLookup = lookup,
                EntityFactory = factory
            };

            // 先创建实体在初始位置
            BattleSnapshotEntityApplier.ApplySpawn(ctx, ActorSpawnSnapshotMapper.Map(new MobaActorSpawnSnapshotEntry[]
            {
                new MobaActorSpawnSnapshotEntry(5001, (int)SpawnEntityKind.Character, 1001, 1, 0f, 0f, 0f),
            }));
            Assert.AreEqual(1, world.AliveCount);

            // 再次 ApplySpawn 同 netId 但不同位置（模拟远端英雄移动后的新快照）
            BattleSnapshotEntityApplier.ApplySpawn(ctx, ActorSpawnSnapshotMapper.Map(new MobaActorSpawnSnapshotEntry[]
            {
                new MobaActorSpawnSnapshotEntry(5001, (int)SpawnEntityKind.Character, 1001, 1, 50f, 0f, 50f),
            }));

            // 不应该创建新实体
            Assert.AreEqual(1, world.AliveCount,
                "Applying spawn for an existing netId should not create a duplicate entity.");

            // 位置应该被更新
            Assert.IsTrue(lookup.TryResolve(world, new BattleNetId(5001), out var entity));
            Assert.IsTrue(entity.TryGetRef(out BattleTransformComponent transform));
            Assert.AreEqual(new Vector3(50f, 0f, 50f), transform.Position,
                "Position should reflect the latest snapshot (remote hero movement).");
        }

        [TestCase(false, 25f)]
        [TestCase(true, 0f)]
        public void RemoteInterpolation_LocalActorOwnershipMatchesPredictionMode(
            bool enableClientPrediction,
            float expectedX)
        {
            const int localActorId = 5001;
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);
            var ctx = new BattleContext
            {
                EntityWorld = world,
                EntityLookup = lookup,
                EntityFactory = factory
            };
            BattleSnapshotEntityApplier.ApplySpawn(ctx, ActorSpawnSnapshotMapper.Map(new[]
            {
                new MobaActorSpawnSnapshotEntry(
                    localActorId,
                    (int)SpawnEntityKind.Character,
                    1001,
                    1,
                    0f,
                    0f,
                    0f)
            }));
            var snapshot = new GatewayStateSyncSnapshot(
                1UL,
                10,
                0d,
                true,
                new[]
                {
                    new GatewayStateSyncActorSnapshot(
                        localActorId,
                        25f,
                        3f,
                        4f,
                        0f,
                        0f,
                        0f,
                        100f,
                        100f,
                        1)
                });
            var excludedLocalActorId =
                BattleRemoteInterpolationApplier.ResolveExcludedLocalActorId(
                    enableClientPrediction,
                    localActorId);

            BattleRemoteInterpolationApplier.Apply(
                ctx,
                in snapshot,
                excludedLocalActorId);

            Assert.IsTrue(lookup.TryResolve(
                world,
                new BattleNetId(localActorId),
                out var entity));
            Assert.IsTrue(entity.TryGetRef(out BattleTransformComponent transform));
            Assert.AreEqual(expectedX, transform.Position.x);
        }

        [Test]
        public void RemoteInterpolation_WithoutSpawnSnapshot_MaterializesActorsAndUpdatesInPlace()
        {
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);
            var ctx = new BattleContext
            {
                EntityWorld = world,
                EntityLookup = lookup,
                EntityFactory = factory
            };
            var initial = new GatewayStateSyncSnapshot(
                1UL,
                10,
                0d,
                true,
                new[]
                {
                    new GatewayStateSyncActorSnapshot(
                        1001, 10f, 1f, 20f, 0f, 0f, 0f, 100f, 100f, 1,
                        (int)SpawnEntityKind.Character, 1001),
                    new GatewayStateSyncActorSnapshot(
                        2002, -10f, 2f, -20f, 0f, 0f, 0f, 100f, 100f, 2,
                        (int)SpawnEntityKind.Character, 1002)
                });

            BattleRemoteInterpolationApplier.Apply(ctx, in initial, localActorId: 0);

            Assert.AreEqual(2, world.AliveCount);
            Assert.AreEqual(2, lookup.Count);
            Assert.NotNull(ctx.DirtyEntities);
            Assert.AreEqual(2, ctx.DirtyEntities.Count);
            Assert.IsTrue(lookup.TryResolve(world, new BattleNetId(1001), out var owner));
            Assert.IsTrue(owner.TryGetRef(out BattleTransformComponent ownerTransform));
            Assert.AreEqual(new Vector3(10f, 1f, 20f), ownerTransform.Position);
            Assert.IsTrue(lookup.TryResolve(world, new BattleNetId(2002), out var member));
            Assert.IsTrue(member.TryGetRef(out BattleTransformComponent memberTransform));
            Assert.AreEqual(new Vector3(-10f, 2f, -20f), memberTransform.Position);

            var update = new GatewayStateSyncSnapshot(
                1UL,
                11,
                0.05d,
                false,
                new[]
                {
                    new GatewayStateSyncActorSnapshot(
                        1001, 15f, 3f, 25f, 0f, 0f, 0f, 100f, 100f, 1,
                        (int)SpawnEntityKind.Character, 1001)
                });

            BattleRemoteInterpolationApplier.Apply(ctx, in update, localActorId: 0);

            Assert.AreEqual(2, world.AliveCount,
                "An existing state-sync actor must be updated without creating a duplicate.");
            Assert.AreEqual(2, lookup.Count);
            Assert.AreEqual(new Vector3(15f, 3f, 25f), ownerTransform.Position);
            Assert.AreEqual(3, ctx.DirtyEntities.Count);
        }

        [Test]
        public void RemoteInterpolation_FullSnapshot_RemovesMissingRemoteActorsButPreservesLocalActor()
        {
            const int localActorId = 1001;
            const int retainedRemoteActorId = 2002;
            const int staleRemoteActorId = 3003;
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);
            var ctx = new BattleContext
            {
                EntityWorld = world,
                EntityLookup = lookup,
                EntityFactory = factory
            };
            factory.CreateCharacter(new BattleNetId(localActorId), 1001);
            factory.CreateCharacter(new BattleNetId(retainedRemoteActorId), 1002);
            factory.CreateProjectile(
                new BattleNetId(staleRemoteActorId),
                new BattleNetId(retainedRemoteActorId),
                2001);

            var delta = new GatewayStateSyncSnapshot(
                1UL,
                11,
                0.05d,
                false,
                new[]
                {
                    new GatewayStateSyncActorSnapshot(
                        retainedRemoteActorId,
                        20f,
                        0f,
                        30f,
                        0f,
                        0f,
                        0f,
                        100f,
                        100f,
                        2,
                        (int)SpawnEntityKind.Character,
                        1002)
                });

            BattleRemoteInterpolationApplier.Apply(ctx, in delta, localActorId);

            Assert.AreEqual(3, world.AliveCount,
                "Delta omission must not remove presentation entities.");
            Assert.IsTrue(lookup.TryResolve(
                world,
                new BattleNetId(staleRemoteActorId),
                out _));

            var full = new GatewayStateSyncSnapshot(
                1UL,
                12,
                0.1d,
                true,
                new[]
                {
                    new GatewayStateSyncActorSnapshot(
                        retainedRemoteActorId,
                        25f,
                        0f,
                        35f,
                        0f,
                        0f,
                        0f,
                        100f,
                        100f,
                        2,
                        (int)SpawnEntityKind.Character,
                        1002)
                });

            BattleRemoteInterpolationApplier.Apply(ctx, in full, localActorId);

            Assert.AreEqual(2, world.AliveCount,
                "A full snapshot must remove remote entities absent from the authoritative actor set.");
            Assert.AreEqual(2, lookup.Count);
            Assert.IsFalse(lookup.TryResolve(
                world,
                new BattleNetId(staleRemoteActorId),
                out _));
            Assert.IsTrue(lookup.TryResolve(
                world,
                new BattleNetId(localActorId),
                out _),
                "The predicted local actor is owned by PredictionViewBridge and must be preserved.");
            Assert.IsTrue(lookup.TryResolve(
                world,
                new BattleNetId(retainedRemoteActorId),
                out var retainedRemote));
            Assert.IsTrue(retainedRemote.TryGetRef(out BattleTransformComponent transform));
            Assert.AreEqual(new Vector3(25f, 0f, 35f), transform.Position);
        }

        [Test]
        public void RemoteInterpolation_DeltaSnapshot_RemovesExplicitActor()
        {
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);
            var ctx = new BattleContext
            {
                EntityWorld = world,
                EntityLookup = lookup,
                EntityFactory = factory
            };
            factory.CreateCharacter(new BattleNetId(1001), 1001);
            factory.CreateCharacter(new BattleNetId(2002), 1002);
            var delta = new GatewayStateSyncSnapshot(
                1UL, 12, 0.1d, false,
                new[] { new GatewayStateSyncActorSnapshot(1001, 10f, 0f, 0f, 0f, 0f, 0f, 100f, 100f, 1) },
                removedActorIds: new[] { 2002 });

            BattleRemoteInterpolationApplier.Apply(ctx, in delta, localActorId: 0);

            Assert.AreEqual(1, world.AliveCount);
            Assert.IsFalse(lookup.TryResolve(world, new BattleNetId(2002), out _));
            Assert.IsTrue(lookup.TryResolve(world, new BattleNetId(1001), out _));
        }

        [Test]
        public void RemoteInterpolation_FullSnapshot_RemovesUnboundStaleActor()
        {
            var world = new EntityWorld(initialCapacity: 2);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);
            var ctx = new BattleContext
            {
                EntityWorld = world,
                EntityLookup = lookup,
                EntityFactory = factory
            };
            factory.CreateCharacter(new BattleNetId(3003), 1003);
            lookup.Unbind(new BattleNetId(3003));
            var full = new GatewayStateSyncSnapshot(
                1UL, 13, 0.15d, true,
                System.Array.Empty<GatewayStateSyncActorSnapshot>());

            BattleRemoteInterpolationApplier.Apply(ctx, in full, localActorId: 0);

            Assert.AreEqual(0, world.AliveCount);
        }

        [Test]
        public void RemoteInterpolationSession_RebindsWhenEntityWorldChanges()
        {
            var firstWorld = new EntityWorld(initialCapacity: 2);
            var firstLookup = new BattleEntityLookup();
            var firstContext = new BattleContext
            {
                EntityWorld = firstWorld,
                EntityLookup = firstLookup,
                EntityFactory = new BattleEntityFactory(firstWorld, firstLookup)
            };
            var secondWorld = new EntityWorld(initialCapacity: 2);
            var secondLookup = new BattleEntityLookup();
            var secondContext = new BattleContext
            {
                EntityWorld = secondWorld,
                EntityLookup = secondLookup,
                EntityFactory = new BattleEntityFactory(secondWorld, secondLookup)
            };
            var session = new BattleRemoteInterpolationApplier.Session();
            var snapshot = new GatewayStateSyncSnapshot(
                1UL, 1, 0d, true,
                new[] { new GatewayStateSyncActorSnapshot(1001, 3f, 0f, 0f, 0f, 0f, 0f, 100f, 100f, 1) });

            session.Apply(firstContext, in snapshot, localActorId: 0);
            session.Apply(secondContext, in snapshot, localActorId: 0);

            Assert.AreEqual(1, firstWorld.AliveCount);
            Assert.AreEqual(1, secondWorld.AliveCount);
            Assert.IsTrue(secondLookup.TryResolve(secondWorld, new BattleNetId(1001), out _));
        }

        [Test]
        public void SharedDirtySync_Tick_ForwardsPendingEntitiesWithoutClearingThemFirst()
        {
            var dirty = new List<IEntityId> { new IEntityId(3, 1) };
            var host = new DirtySyncTestHost(new BattleContext
            {
                DirtyEntities = dirty
            });
            var context = new FeatureModuleContext<DirtySyncTestHost>(default, host);
            var feature = new SharedDirtySyncSubFeature<DirtySyncTestHost>();

            feature.Tick(in context, 0.016f);

            Assert.AreEqual(1, host.RefreshCount);
            Assert.AreEqual(1, dirty.Count,
                "The refresh operation owns clearing after it has synchronized pending entities.");
        }

        /// <summary>
        /// ApplySpawn 过滤 NetId<=0 的无效 entry——不创建实体也不抛异常。
        /// </summary>
        [Test]
        public void ApplySpawn_InvalidNetId_FilteredSafely()
        {
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);

            var ctx = new BattleContext
            {
                EntityWorld = world,
                EntityLookup = lookup,
                EntityFactory = factory
            };

            BattleSnapshotEntityApplier.ApplySpawn(ctx, ActorSpawnSnapshotMapper.Map(new MobaActorSpawnSnapshotEntry[]
            {
                new MobaActorSpawnSnapshotEntry(0, (int)SpawnEntityKind.Character, 1, 1, 0f, 0f, 0f),   // NetId=0 无效
                new MobaActorSpawnSnapshotEntry(-1, (int)SpawnEntityKind.Character, 2, 2, 0f, 0f, 0f),  // NetId=-1 无效
                new MobaActorSpawnSnapshotEntry(1001, (int)SpawnEntityKind.Character, 1001, 1, 1f, 2f, 3f), // 有效
            }));

            Assert.AreEqual(1, world.AliveCount,
                "Only the valid entry (NetId=1001) should create an entity.");
        }

        [Test]
        public void ApplyDespawn_ExistingActor_RemovesEntityAndLookupBinding()
        {
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);
            var ctx = new BattleContext
            {
                EntityWorld = world,
                EntityLookup = lookup,
                EntityFactory = factory
            };
            factory.CreateCharacter(new BattleNetId(1001), entityCode: 1001);

            BattleSnapshotEntityApplier.ApplyDespawn(ctx, new[]
            {
                new ActorDespawnData(1001, ActorDespawnReason.HeroReplaced),
            });

            Assert.AreEqual(0, world.AliveCount);
            Assert.AreEqual(0, lookup.Count);
            Assert.IsFalse(lookup.TryResolve(world, new BattleNetId(1001), out _));
        }

        [Test]
        public void ApplySpawn_RoutingRetirementDuringCreationStopsPoseAndRemainingActors()
        {
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var context = new BattleContext { EntityWorld = world, EntityLookup = lookup,
                EntityFactory = new BattleEntityFactory(world, lookup) };
            using var dispatcher = new AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher();
            context.BindSnapshotRouting(dispatcher, null, null);
            var creations = 0;
            using var created = world.EntityCreated(_ =>
            {
                creations++;
                context.BindSnapshotRouting(dispatcher, null, null);
            });

            BattleSnapshotEntityApplier.ApplySpawn(context, ActorSpawnSnapshotMapper.Map(new[] {
                new MobaActorSpawnSnapshotEntry(7, (int)SpawnEntityKind.Character, 42, 0, 12, 0, 9),
                new MobaActorSpawnSnapshotEntry(8, (int)SpawnEntityKind.Character, 42, 0, 24, 0, 18) }));

            Assert.That(creations, Is.EqualTo(1));
            Assert.That(lookup.TryResolve(world, new BattleNetId(7), out var first), Is.True);
            Assert.That(first.GetRef<BattleTransformComponent>().Position, Is.EqualTo(Vector3.zero));
            Assert.That(lookup.TryResolve(world, new BattleNetId(8), out _), Is.False);
            Assert.That(context.DirtyEntities, Is.Null.Or.Empty);
        }

        [Test]
        public void ApplyTransform_RoutingRetirementDuringComponentCreationStopsPoseAndRemainingActors()
        {
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);
            var context = new BattleContext { EntityWorld = world, EntityLookup = lookup, EntityFactory = factory };
            using var dispatcher = new AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher();
            context.BindSnapshotRouting(dispatcher, null, null);
            var first = world.Create("missing-transform");
            lookup.Bind(new BattleNetId(7), first);
            var second = factory.CreateCharacter(new BattleNetId(8));
            using var changed = world.ComponentSet(evt =>
            {
                if (evt.EntityId.Equals(first.Id) && evt.Component is BattleTransformComponent)
                    context.BindSnapshotRouting(dispatcher, null, null);
            });

            BattleSnapshotEntityApplier.ApplyTransform(context, new[] {
                new AbilityKit.Demo.Moba.Share.ActorTransformData(7, 12, 0, 0, 0, 1),
                new AbilityKit.Demo.Moba.Share.ActorTransformData(8, 24, 0, 0, 0, 1) });

            Assert.That(first.GetRef<BattleTransformComponent>().Position, Is.EqualTo(Vector3.zero));
            Assert.That(second.GetRef<BattleTransformComponent>().Position, Is.EqualTo(Vector3.zero));
            Assert.That(context.DirtyEntities, Is.Null.Or.Empty);
        }

        [Test]
        public void ApplyDespawn_ReentrantSameActorBindingSurvivesNotificationAndDestroy()
        {
            foreach (var replaceOnDestroy in new[] { false, true })
            {
                var world = new EntityWorld(initialCapacity: 4);
                var lookup = new BattleEntityLookup();
                var factory = new BattleEntityFactory(world, lookup);
                var context = new BattleContext { EntityWorld = world, EntityLookup = lookup, EntityFactory = factory };
                var original = factory.CreateCharacter(new BattleNetId(7));
                IEntity replacement = default;
                if (!replaceOnDestroy)
                    context.ActorDespawning += (_, __) => replacement = factory.CreateCharacter(new BattleNetId(7));
                using var destroyed = world.EntityDestroyed(evt =>
                {
                    if (replaceOnDestroy && evt.EntityId.Equals(original.Id))
                        replacement = factory.CreateCharacter(new BattleNetId(7));
                });

                BattleSnapshotEntityApplier.ApplyDespawn(context, new[] { new ActorDespawnData(7) });

                Assert.That(original.IsValid, Is.False);
                Assert.That(replacement.IsValid, Is.True);
                Assert.That(lookup.TryResolve(world, new BattleNetId(7), out var current), Is.True);
                Assert.That(current.Id, Is.EqualTo(replacement.Id));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ApplyDespawn_RoutingRetirementStopsCurrentAndRemainingActorWrites(bool reuseDispatcher)
        {
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);
            var context = new BattleContext { EntityWorld = world, EntityLookup = lookup, EntityFactory = factory };
            using var first = new AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher();
            using var second = reuseDispatcher ? null : new AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher();
            context.BindSnapshotRouting(first, null, null);
            var original = factory.CreateCharacter(new BattleNetId(7));
            var untouched = factory.CreateCharacter(new BattleNetId(8));
            context.ObserveActorSpawnIdentity(7, 1);
            context.ObserveActorSpawnIdentity(8, 1);
            IEntity replacement = default;
            var notifications = 0;
            context.ActorDespawning += (_, __) =>
            {
                notifications++;
                context.BindSnapshotRouting(second ?? first, null, null);
                replacement = factory.CreateCharacter(new BattleNetId(7));
                context.ObserveActorSpawnIdentity(7, 2);
            };

            BattleSnapshotEntityApplier.ApplyDespawn(context, new[] { new ActorDespawnData(7), new ActorDespawnData(8) });

            Assert.That(notifications, Is.EqualTo(1));
            Assert.That(original.IsValid, Is.True, "换代后停止旧批次，原实例清理由原宿主负责。");
            Assert.That(untouched.IsValid, Is.True);
            Assert.That(context.GetActorEntityVersion(8), Is.EqualTo(1));
            Assert.That(context.GetActorEntityVersion(7), Is.EqualTo(2));
            Assert.That(lookup.TryResolve(world, new BattleNetId(7), out var current), Is.True);
            Assert.That(current.Id, Is.EqualTo(replacement.Id));
        }

        [Test]
        public void ApplyDespawn_InvalidMissingAndDuplicateActors_IsIdempotent()
        {
            var world = new EntityWorld(initialCapacity: 4);
            var lookup = new BattleEntityLookup();
            var factory = new BattleEntityFactory(world, lookup);
            var ctx = new BattleContext
            {
                EntityWorld = world,
                EntityLookup = lookup,
                EntityFactory = factory
            };
            factory.CreateCharacter(new BattleNetId(2002), entityCode: 1002);

            Assert.DoesNotThrow(() => BattleSnapshotEntityApplier.ApplyDespawn(ctx, new[]
            {
                new ActorDespawnData(0),
                new ActorDespawnData(-1),
                new ActorDespawnData(9999),
                new ActorDespawnData(2002),
                new ActorDespawnData(2002),
            }));

            Assert.AreEqual(0, world.AliveCount);
            Assert.AreEqual(0, lookup.Count);
        }

        private sealed class DirtySyncTestHost : IViewSharedSubFeatureHost
        {
            private readonly BattleContext _context;

            public DirtySyncTestHost(BattleContext context)
            {
                _context = context;
            }

            public int RefreshCount { get; private set; }
            public IBattleRuntimeContext RuntimeContext => _context;
            public IBattleEntityContext EntityContext => _context;
            public BattleViewBinder Binder => null;
            public bool IsConfirmed => false;
            public AbilityKit.Ability.World.Abstractions.WorldId WorldId => default;

            public void RefreshDirtyViews()
            {
                RefreshCount++;
            }

            public void RegisterAllSeekables() { }
            public void SeekAllToCurrentFrame() { }
            public void RebindAllViews() { }
            public void TickVfx() { }
            public void TickFloatingTexts(float deltaTime) { }
        }
    }
}
