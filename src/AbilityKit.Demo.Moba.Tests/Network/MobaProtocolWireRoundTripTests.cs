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
