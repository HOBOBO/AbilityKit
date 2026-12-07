using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.Room;
using AbilityKit.Core.Mathematics;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Room;
using MemoryPack;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Network;

public sealed class MobaProtocolWireRoundTripTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovementWrappers_KeepVersionFiveAndSixGoldenLayout(bool collision)
    {
        /*
         * 独立写出冻结布局，避免用当前序列化器往返掩盖旧版本字段顺序变化。
         */
        using var golden = new MemoryStream();
        using (var writer = new BinaryWriter(golden, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((byte)(collision ? 3 : 2));
            writer.Write(3); writer.Write(new byte[] { 1, 2, 3 });
            /* 原移动证明是非托管值，MemoryPack 使用含对齐空位的既定连续布局。 */
            writer.Write(Guid.Empty.ToByteArray()); writer.Write(2u); writer.Write(0); writer.Write(3UL);
            writer.Write(Guid.Empty.ToByteArray()); writer.Write(4L); writer.Write(5L);
            writer.Write(6); writer.Write(0); writer.Write(7L); writer.Write(8); writer.Write(9);
            for (var i = 1; i <= 10; i++) writer.Write((float)i);
            writer.Write(true); writer.Write(false);
            writer.Write(new byte[6]);
            if (collision) { writer.Write(2); writer.Write(new byte[] { 4, 5 }); }
        }
        var proof = new WireStateSyncMovementProof { PlayerId = 2, WorldId = 3, SnapshotId = 4, BaseSnapshotId = 5,
            Tick = 6, TerminalThrough = 7, ActorId = 8, EntityVersion = 9, X = 1, Y = 2, Z = 3,
            RotationX = 4, RotationY = 5, RotationZ = 6, RotationW = 7, MoveX = 8, MoveZ = 9, MoveSpeed = 10, CanMove = true };
        var actual = collision
            ? MemoryPackSerializer.Serialize(new WireStateSyncCollisionMovementPayload { FixedBaselinePayload = [1, 2, 3],
                Proof = proof, CollisionBaseline = [4, 5] })
            : MemoryPackSerializer.Serialize(new WireStateSyncMovementPayload { FixedBaselinePayload = [1, 2, 3], Proof = proof });
        Assert.Equal(golden.ToArray(), actual);
        if (collision) Assert.Equal(6, WireStateSyncCollisionMovementCodec.Decode(actual).Proof.Tick);
        else Assert.Equal(6, MemoryPackSerializer.Deserialize<WireStateSyncMovementPayload>(actual).Proof.Tick);
    }

    [Fact]
    public void SkillWrapper_BoundsBothSectionsAndRejectsTruncationLayoutAndTrailingBytes()
    {
        var value = new WireStateSyncSkillRecoveryPayload { FixedBaselinePayload = [1, 2, 3],
            Proof = new WireStateSyncSkillRecoveryProof { PlayerId = 2, Tick = 7 }, Recovery = [4, 5] };
        var bytes = MemoryPackSerializer.Serialize(value);
        var decoded = WireStateSyncSkillRecoveryCodec.Decode(bytes);
        Assert.Equal(7, decoded.Proof.Tick);
        Assert.Equal(value.Recovery, decoded.Recovery);
        Assert.Equal(value.FixedBaselinePayload, decoded.FixedBaselinePayload);
        Assert.ThrowsAny<Exception>(() => WireStateSyncSkillRecoveryCodec.Decode(bytes[..^1]));
        Assert.ThrowsAny<Exception>(() => WireStateSyncSkillRecoveryCodec.Decode([.. bytes, 0]));
        var badLayout = bytes.ToArray(); badLayout[0] = 2;
        Assert.ThrowsAny<Exception>(() => WireStateSyncSkillRecoveryCodec.Decode(badLayout));
        var badBaseline = bytes.ToArray();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(badBaseline.AsSpan(1), int.MaxValue);
        Assert.ThrowsAny<Exception>(() => WireStateSyncSkillRecoveryCodec.Decode(badBaseline));
        using var state = MemoryPackReaderOptionalStatePool.Rent(null);
        var reader = new MemoryPackReader(bytes, state);
        int recoveryOffset;
        try
        {
            reader.TryReadObjectHeader(out _);
            reader.ReadUnmanagedArray<byte>();
            reader.ReadValue<WireStateSyncSkillRecoveryProof>();
            recoveryOffset = checked((int)reader.Consumed);
        }
        finally { reader.Dispose(); }
        var badRecovery = bytes.ToArray();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(badRecovery.AsSpan(recoveryOffset),
            WireStateSyncSkillRecoveryCodec.MaxRecoveryBytes + 1);
        Assert.ThrowsAny<Exception>(() => WireStateSyncSkillRecoveryCodec.Decode(badRecovery));
        value.Recovery = null;
        Assert.Null(WireStateSyncSkillRecoveryCodec.Decode(MemoryPackSerializer.Serialize(value)).Recovery);
        value.Recovery = [];
        Assert.Empty(WireStateSyncSkillRecoveryCodec.Decode(MemoryPackSerializer.Serialize(value)).Recovery!);
    }

    [Fact]
    public void SkillRecovery_BoundedCodecRoundTripsNestedPolicyAndExplicitEmptyFlight()
    {
        var value = SkillRecoveryFixture();
        var bytes = MobaSkillRecoveryCodec.Encode(in value);
        var decoded = MobaSkillRecoveryCodec.Decode(bytes);
        Assert.Equal(bytes, MobaSkillRecoveryCodec.Encode(in decoded));
        Assert.Equal(3, decoded.NextProjectileId);
        Assert.Empty(decoded.Projectiles);
        Assert.Equal(new[] { 2, 4 }, Assert.Single(Assert.Single(decoded.Roles).Motion.Policy).Suppressed);
        value.Roles[0].Motion.Policy[0].Suppressed[0] = 9;
        Assert.Equal(2, decoded.Roles[0].Motion.Policy[0].Suppressed[0]);
    }

    [Fact]
    public void SkillRecovery_RejectsMissingVersionOversizedCollectionsAndTrailingData()
    {
        var value = SkillRecoveryFixture();
        var bytes = MobaSkillRecoveryCodec.Encode(in value);
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryCodec.Decode(bytes[..^1]));
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryCodec.Decode(bytes.Concat(new byte[] { 0 }).ToArray()));
        value.Version = 2;
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryCodec.Decode(MemoryPackSerializer.Serialize(value)));
        value = SkillRecoveryFixture();
        value.Roles = Enumerable.Repeat(value.Roles[0], 3).ToArray();
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryCodec.Decode(MemoryPackSerializer.Serialize(value)));
        value = SkillRecoveryFixture();
        value.Roles[0].Slots = null!;
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryCodec.Decode(MemoryPackSerializer.Serialize(value)));
        value = SkillRecoveryFixture();
        value.Roles[0].Motion.Policy[0].Suppressed = new int[17];
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryCodec.Decode(MemoryPackSerializer.Serialize(value)));
    }

    [Fact]
    public void SkillRecovery_RejectsUntrustedCollectionLengthBeforeAllocation()
    {
        var value = SkillRecoveryFixture();
        var bytes = MobaSkillRecoveryCodec.Encode(in value);
        using var state = MemoryPackReaderOptionalStatePool.Rent(null);
        var reader = new MemoryPackReader(bytes, state);
        int offset;
        try
        {
            Assert.True(reader.TryReadObjectHeader(out _));
            for (var field = 0; field < 9; field++) reader.ReadUnmanaged<int>();
            for (var field = 0; field < 3; field++) reader.ReadUnmanaged<long>();
            reader.ReadString();
            reader.ReadUnmanagedArray<int>();
            offset = checked((int)reader.Consumed);
        }
        finally { reader.Dispose(); }
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), int.MaxValue);
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryCodec.Decode(bytes));
    }

    private static MobaSkillRecoveryPayload SkillRecoveryFixture() => new()
    {
        Version = 1, Tick = 4, Mask = 1 << 24, Fingerprint = "bounded-recovery-fixture", NextActorId = 2,
        NextContextId = 1L << 48, NextRuntimeId = 1, NextRetainId = 1, NextGeneration = 1, NextSourceId = 1,
        NextProjectileId = 3, NextFilterKey = 1, OwnerColliderId = 1, ColliderActorOrder = new[] { 1 },
        Roles = new[] { new MobaSkillRecoveryRole { ActorId = 1, EntityVersion = 1,
            Slots = new[] { new MobaSkillRecoverySlot { Slot = 1, SkillId = 11, Level = 1 } },
            Motion = new MobaSkillRecoveryMotion { Policy = new[] { new MobaSkillRecoveryPolicy { Group = 1, Suppressed = new[] { 2, 4 } } } } } },
        Contexts = Array.Empty<MobaSkillRecoveryContext>(), Casts = Array.Empty<MobaSkillRecoveryCast>(),
        Projectiles = Array.Empty<MobaSkillRecoveryProjectile>(), RetiredLinks = Array.Empty<MobaSkillRecoveryRetiredLink>()
    };

    [Fact]
    public void MotionRecoveryV2_UsesIndependentGoldenLayoutAndBoundsEveryNewCollection()
    {
        var collision = new MobaSkillRecoveryCollision { Enable = true, AllowPassThrough = true, EndOverlapPolicy = 2,
            Radius = 3, Skin = 4, ObstacleMask = 5, IgnoreMask = 6, SelectionKey = 7, SlideAlongWalls = true,
            MaxSlideIterations = 8, WallSlideSpeedRecovery = 9 };
        var motion = new MobaSkillRecoveryFixedDelta { DurationRaw = 11, TimeLeftRaw = 12, Active = true,
            VelocityX = 13, VelocityY = 14, VelocityZ = 15, GroupId = 16, Priority = 17, Stacking = 18,
            HasCollisionPolicy = true, CollisionPolicy = collision, HasCompletionCollisionPolicy = true, CompletionCollisionPolicy = collision };
        var origin = new MobaSkillRecoveryMotionOrigin { ResolveKind = 21, Boundary = 22, ContextKind = 23, ExecutionKind = 24,
            SourceActorId = 25, TargetActorId = 26, SourceContextId = 27, ParentContextId = 28, RootContextId = 29,
            OwnerContextId = 30, ConfigId = 31, TriggerId = 32, Frame = 33, RuntimeKind = null!, RuntimeConfigId = 34,
            HasLiveRuntime = true, RuntimeId = 35, RuntimeGeneration = 36, RuntimeRootContextId = 37 };
        var collider = new MobaSkillRecoveryMotionCollider { ActorId = 41, LayerId = 42,
            Pose = new MobaSkillRecoveryPose { X = 1, Y = 2, Z = 3, RotationX = 4, RotationY = 5, RotationZ = 6,
                RotationW = 7, ScaleX = 8, ScaleY = 9, ScaleZ = 10 }, ShapeKind = 43,
            CenterX = 44, CenterY = 45, CenterZ = 46, Radius = 47, HalfX = 48, HalfY = 49, HalfZ = 50,
            RotationX = 51, RotationY = 52, RotationZ = 53, RotationW = 54 };
        var value = new MobaSkillRecoveryPayloadV2 { Version = 2, Baseline = SkillRecoveryFixture(),
            Sources = [new MobaSkillRecoveryManagedMotion { Kind = "motion", ConfigId = 61, SourceActorId = 62,
                TargetActorId = 63, OwnerActorId = 64, SourceContextId = 65, Source = origin, BornFrame = 66,
                ModifierSourceId = 67, DurationSeconds = 68, ElapsedRaw = 69, Motion = motion }],
            Bindings = [new MobaSkillRecoveryMotionBinding { ActorId = 71, Order = [-1, 0], HasDominantCollisionPolicy = true,
                DominantCollisionPolicy = collision, CollisionMember = 0 }], BroadphaseType = 1, GridCellSize = 4,
            Colliders = [collider] };
        /*
         * 逐字段独立写出新增布局及非托管结构的对齐空位；不以当前序列化器自身往返作为布局证据。
         * 本用例只验证协议值，领域关系和几何资格由候选测试验证。
         */
        using var golden = new MemoryStream();
        using var writer = new BinaryWriter(golden, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write((byte)7); writer.Write(2); writer.Write(MobaSkillRecoveryCodec.Encode(in value.Baseline));
        var sourceOffset = (int)golden.Position;
        writer.Write(1); writer.Write((byte)12);
        writer.Write(~6); writer.Write(6); writer.Write(System.Text.Encoding.UTF8.GetBytes("motion"));
        for (var i = 61; i <= 64; i++) writer.Write(i);
        writer.Write(65L); writer.Write((byte)19);
        for (var i = 21; i <= 26; i++) writer.Write(i);
        for (var i = 27; i <= 30; i++) writer.Write((long)i);
        for (var i = 31; i <= 33; i++) writer.Write(i);
        writer.Write(-1); writer.Write(34); writer.Write(true); writer.Write(35L); writer.Write(36); writer.Write(37L);
        writer.Write(66); writer.Write(67); writer.Write(68f); writer.Write(69L);
        writer.Write(11L); writer.Write(12L); writer.Write(true); writer.Write(new byte[3]);
        for (var i = 13; i <= 15; i++) writer.Write((float)i);
        for (var i = 16; i <= 18; i++) writer.Write(i);
        writer.Write(true); writer.Write(new byte[3]); WriteCollision();
        writer.Write(true); writer.Write(new byte[3]); WriteCollision(); writer.Write(new byte[4]);
        var bindingOffset = (int)golden.Position;
        writer.Write(1); writer.Write((byte)5); writer.Write(71);
        var orderOffset = (int)golden.Position;
        writer.Write(2); writer.Write(-1); writer.Write(0); writer.Write(true); WriteCollision(); writer.Write(0);
        writer.Write(1); writer.Write(4f);
        var colliderOffset = (int)golden.Position;
        writer.Write(1); writer.Write(41); writer.Write(42);
        for (var i = 1; i <= 10; i++) writer.Write((float)i);
        writer.Write(43);
        for (var i = 44; i <= 54; i++) writer.Write((float)i);
        var bytes = MobaSkillRecoveryMotionCodec.Encode(in value);
        Assert.Equal(golden.ToArray(), bytes);
        Assert.Equal(bytes, MobaSkillRecoveryMotionCodec.Encode(MobaSkillRecoveryMotionCodec.Decode(bytes)));
        foreach (var offset in new[] { sourceOffset, bindingOffset, orderOffset, colliderOffset })
        foreach (var count in new[] { -1, 4, int.MaxValue })
        {
            var malformed = bytes.ToArray();
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(malformed.AsSpan(offset), count);
            Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryMotionCodec.Decode(malformed));
        }

        void WriteCollision()
        {
            writer.Write(true); writer.Write(true); writer.Write(new byte[2]); writer.Write(2);
            writer.Write(3f); writer.Write(4f); writer.Write(5); writer.Write(6); writer.Write(7);
            writer.Write(true); writer.Write(new byte[3]); writer.Write(8); writer.Write(9f);
        }
    }

    [Fact]
    public void ExecutionRecoveryV3_UsesIndependentLayoutAndRejectsNestedBudgets()
    {
        var value = new MobaSkillRecoveryPayloadV3 {
            Version = 3, Motion = new MobaSkillRecoveryPayloadV2 { Version = 2, Baseline = SkillRecoveryFixture(),
                Sources = [], Bindings = [], Colliders = [], GridCellSize = 4 },
            Runtimes = [new MobaSkillRecoveryRuntime { RuntimeId = 11, Generation = 12, RootContextId = 13,
                Blackboard = [new MobaSkillRecoveryBlackboardValue { KeyId = 14, Name = "key", Kind = 1,
                    Flags = 1, OwnerModuleId = 15, IsSnapshotCaptured = true, IntegerValue = 16,
                    LongValue = 17, Number = 18, Text = "text", VectorX = 19, VectorY = 20, VectorZ = 21 }] }],
            Retains = [], Transactions = [], Sequences = [],
            Runners = [new MobaSkillRecoveryRunner { ActorId = 1, SkillId = 2, SkillSlot = 3, SkillLevel = 4,
                BaseSkillId = 5, Sequence = 6, RuntimeId = 7, RuntimeGeneration = 8, RootContextId = 9,
                SourceContextId = 10, CastFlowId = 11, TriggerFailReason = "trigger", Stage = 12, StartFrame = 13,
                PhaseContextId = 14, AllowParallel = true, InterruptRunning = false, ConflictGroup = 15,
                InterruptPriority = 16, Uninterruptible = true, TargetLostPolicy = 17, ElapsedRaw = 18,
                Frame = 19, TargetActorId = 20, AimX = 21, AimY = 22, AimZ = 23, DirectionX = 24,
                DirectionY = 25, DirectionZ = 26, TimelineNextEventIndex = 27, InputReleased = true,
                SkillCooldownMs = 28, FailReason = "fail", ResourceType = 29, ResourceCost = 30, CooldownMs = 31,
                HasLevelConfiguration = false, IsAborted = false, StartTime = 32, SharedData = [], ConfigId = 33,
                ConfigName = "pipeline", CurrentPhaseIndex = 34, HasCurrentPhase = true, IsPaused = false,
                IsCancelled = false, Phases = [], DefinitionRevision = "revision", InputActorId = 35,
                InputEntityVersion = 36, InputSequence = 37, InputFrame = 38 }], Buffs = [], BuffContextIds = [],
            NextBuffContextId = 22, Hud = [], Continuous = [],
            Receipts = [new MobaSkillRecoveryReceipt { RuntimeId = 23, Generation = 24, RootContextId = 25,
                ActorId = 26, SkillId = 27, ResourceType = 28, AmountRaw = 29 }] };
        using var golden = new MemoryStream();
        using var writer = new BinaryWriter(golden, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write((byte)13); writer.Write(3);
        /* 此夹具只检查值布局；完整角色碰撞关系由领域恢复测试负责。 */
        writer.Write((byte)7); writer.Write(2);
        writer.Write(MobaSkillRecoveryCodec.Encode(in value.Motion.Baseline));
        writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(4f); writer.Write(0);
        var counts = new List<int>();
        Count(1); writer.Write((byte)23);
        writer.Write(11L); writer.Write(12); writer.Write(13L);
        for (var i = 0; i < 6; i++) writer.Write(0);
        for (var i = 0; i < 6; i++) writer.Write(0f);
        writer.Write(0);
        for (var i = 0; i < 3; i++) writer.Write(false);
        for (var i = 0; i < 3; i++) writer.Write(0);
        Count(1); writer.Write((byte)13); writer.Write(14);
        var nameOffset = (int)golden.Position;
        Text("key"); writer.Write(1); writer.Write(1); writer.Write(15); writer.Write(true);
        writer.Write(16); writer.Write(17L); writer.Write(18d); Text("text");
        writer.Write(19f); writer.Write(20f); writer.Write(21f);
        for (var i = 0; i < 3; i++) Count(0);
        Count(1); writer.Write((byte)53);
        for (var i = 1; i <= 6; i++) writer.Write(i);
        writer.Write(7L); writer.Write(8); writer.Write(9L); writer.Write(10L); writer.Write(11); Text("trigger");
        writer.Write(12); writer.Write(13); writer.Write(14L); writer.Write(true); writer.Write(false);
        writer.Write(15); writer.Write(16); writer.Write(true); writer.Write(17); writer.Write(18L);
        writer.Write(19); writer.Write(20);
        for (var i = 21; i <= 26; i++) writer.Write((float)i);
        writer.Write(27); writer.Write(true); writer.Write(28); Text("fail");
        writer.Write(29); writer.Write(30); writer.Write(31); writer.Write(false); writer.Write(false); writer.Write(32f);
        Count(0); writer.Write(33); Text("pipeline"); writer.Write(34); writer.Write(true); writer.Write(false); writer.Write(false);
        Count(0); Text("revision"); writer.Write(35); writer.Write(36); writer.Write(37L); writer.Write(38);
        Count(0); Count(0);
        writer.Write(22L); Count(0); Count(0); Count(1);
        /* 非托管凭证的布局包含对齐空位，独立写出而非重新调用序列化器。 */
        writer.Write(23L); writer.Write(24); writer.Write(new byte[4]); writer.Write(25L);
        writer.Write(26); writer.Write(27); writer.Write(28); writer.Write(new byte[4]); writer.Write(29L);
        var bytes = MobaSkillRecoveryExecutionCodec.Encode(in value);
        Assert.Equal(golden.ToArray(), bytes);
        Assert.Equal(3, MobaSkillRecoveryMotionCodec.ReadVersion(bytes));
        Assert.Equal(bytes, MobaSkillRecoveryExecutionCodec.Encode(MobaSkillRecoveryExecutionCodec.Decode(bytes)));
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryCodec.Decode(bytes));
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryMotionCodec.Decode(bytes));
        foreach (var offset in counts.Append(nameOffset))
        foreach (var count in new[] { -1, 1025, int.MaxValue })
        {
            var malformed = bytes.ToArray();
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(malformed.AsSpan(offset), count);
            Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryExecutionCodec.Decode(malformed));
        }
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryExecutionCodec.Decode(bytes[..^1]));
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryExecutionCodec.Decode([.. bytes, 0]));

        void Count(int count) { counts.Add((int)golden.Position); writer.Write(count); }
        void Text(string text)
        {
            var encoded = System.Text.Encoding.UTF8.GetBytes(text);
            writer.Write(~encoded.Length); writer.Write(text.Length); writer.Write(encoded);
        }
    }

    [Fact]
    public void GeneratedDtos_RoundTripExternalValueTypesAndNestedArrays()
    {
        var aimPos = new Vec3(1.25f, -2.5f, 3.75f);
        var aimDir = new Vec3(0.5f, 0.25f, -1f);
        var input = new SkillInputEvent(
            2,
            SkillInputPhase.Release,
            pointerId: 7,
            targetActorId: 41,
            aimPos: in aimPos,
            aimDir: in aimDir,
            opCode: 99,
            payload: new byte[] { 3, 1, 4 },
            predictionKey: 87,
            targetFrame: 120,
            inputSequence: 9004,
            entityVersion: 2,
            interruptEpoch: 3);

        var decodedInput = MemoryPackSerializer.Deserialize<SkillInputEvent>(
            MemoryPackSerializer.Serialize(input));

        Assert.Equal(input.Slot, decodedInput.Slot);
        Assert.Equal(input.Phase, decodedInput.Phase);
        Assert.Equal(input.AimPos, decodedInput.AimPos);
        Assert.Equal(input.AimDir, decodedInput.AimDir);
        Assert.Equal(input.Payload, decodedInput.Payload);
        Assert.Equal(87, decodedInput.PredictionKey);
        Assert.Equal(120, decodedInput.TargetFrame);
        Assert.Equal(9004, decodedInput.InputSequence);
        Assert.Equal(2, decodedInput.EntityVersion);
        Assert.Equal(3, decodedInput.InterruptEpoch);

        var room = new MobaRoomSnapshot(
            12,
            "match-wire",
            7,
            12345,
            30,
            2,
            1,
            10,
            true,
            new[]
            {
                new MobaRoomPlayerSnapshot(
                    new PlayerId("player-1"),
                    2,
                    true,
                    101,
                    201,
                    3,
                    301,
                    401,
                    new[] { 501, 502 })
            });

        var decodedRoom = MemoryPackSerializer.Deserialize<MobaRoomSnapshot>(
            MemoryPackSerializer.Serialize(room));

        Assert.Equal(room.Revision, decodedRoom.Revision);
        Assert.Equal(room.MatchId, decodedRoom.MatchId);
        Assert.Equal("player-1", Assert.Single(decodedRoom.Players).PlayerId.Value);
        Assert.Equal(new[] { 501, 502 }, decodedRoom.Players[0].SkillIds);
    }

    [Fact]
    public void GeneratedStateSyncDtos_RoundTripRepresentativeCodecs()
    {
        var transform = Assert.Single(MobaActorTransformSnapshotCodec.Deserialize(
            MobaActorTransformSnapshotCodec.Serialize(new[]
            {
                new MobaActorTransformSnapshotEntry(11, 1f, 2f, 3f, 0f, 1f, 0f)
            })));
        Assert.Equal(11, transform.ActorId);
        Assert.Equal(1f, transform.ForwardY);

        var spawn = Assert.Single(MobaActorSpawnSnapshotCodec.Deserialize(
            MobaActorSpawnSnapshotCodec.Serialize(new[]
            {
                new MobaActorSpawnSnapshotEntry(12, 1, 200, 11, 4f, 5f, 6f, entityVersion: 3)
            })));
        Assert.Equal(200, spawn.Code);
        Assert.Equal(3, spawn.EntityVersion);

        var despawn = Assert.Single(MobaActorDespawnSnapshotCodec.Deserialize(
            MobaActorDespawnSnapshotCodec.Serialize(new[]
            {
                new MobaActorDespawnSnapshotEntry(12, 3)
            })));
        Assert.Equal((byte)3, despawn.Reason);

        var damage = Assert.Single(MobaDamageEventSnapshotCodec.Deserialize(
            MobaDamageEventSnapshotCodec.Serialize(new[]
            {
                new MobaDamageEventSnapshotEntry(1, 11, 12, 2, 25f, 3, 4, 75f, 100f)
            })));
        Assert.Equal(25f, damage.Value);

        var projectile = Assert.Single(MobaProjectileEventSnapshotCodec.Deserialize(
            MobaProjectileEventSnapshotCodec.Serialize(new[]
            {
                new MobaProjectileEventSnapshotEntry(1, 20, 11, 300, 11, 11, 1f, 2f, 3f, 4, 5, 21, 0f, 0f, 1f)
            })));
        Assert.Equal(21, projectile.ProjectileId);
        Assert.Equal(1f, projectile.ForwardZ);

        var cue = Assert.Single(MobaPresentationCueSnapshotCodec.Deserialize(
            MobaPresentationCueSnapshotCodec.Serialize(new[]
            {
                new MobaPresentationCueSnapshotEntry
                {
                    Stage = 4,
                    CueKind = "hit",
                    Targets = new[] { 12 },
                    ColorA = 1f,
                    ConfirmedFrame = 88,
                }
            })));
        Assert.Equal("hit", cue.CueKind);
        Assert.Equal(88, cue.ConfirmedFrame);
    }
}
