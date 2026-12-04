using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Deterministic;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Room;
using Xunit;

namespace AbilityKit.Demo.Moba.View.Runtime.Tests;

public sealed class MobaCharacterHfsmGatewayPayloadTests
{
    [Fact]
    public void WireGatewayAndMaterializedDeltaPreserveHfsmBaselinePayload()
    {
        var payload = new byte[] { 7, 11, 19 };
        var wire = new WireStateSyncSnapshotPush
        {
            WorldId = 17, Frame = 42, IsFullSnapshot = true, SchemaVersion = 2,
            PayloadOpCode = MobaCharacterHfsmRollbackProvider.DefaultKey,
            Payload = payload,
            EventEpoch = "epoch", EventWatermark = 101
        };
        var binary = WireRoomGatewayBinary.Serialize(in wire);
        var decoded = WireRoomGatewayBinary.Deserialize<WireStateSyncSnapshotPush>(binary);
        var gateway = GatewayRoomResponseMapper.ToGatewaySnapshot(in decoded);
        Assert.Equal(2, gateway.SchemaVersion);
        Assert.Equal(MobaCharacterHfsmRollbackProvider.DefaultKey, gateway.PayloadOpCode);
        Assert.Equal(payload, gateway.Payload);
        payload[0] = 99;
        Assert.Equal(7, gateway.Payload[0]);

        var state = new MobaAuthoritativeSnapshotState();
        var materialized = state.Apply(in gateway);
        Assert.Equal(gateway.Payload, materialized.Payload);
        Assert.Equal("epoch", materialized.EventEpoch);
        Assert.Equal(101, materialized.EventWatermark);

        var delta = new GatewayStateSyncSnapshot(
            17, 43, 0, false, Array.Empty<GatewayStateSyncActorSnapshot>(),
            schemaVersion: 2, payloadOpCode: MobaCharacterHfsmRollbackProvider.DefaultKey,
            payload: new byte[] { 31, 37 });
        materialized = state.Apply(in delta);
        Assert.True(materialized.IsFullSnapshot);
        Assert.Equal(new byte[] { 31, 37 }, materialized.Payload);
        Assert.Equal(43, materialized.Frame);
    }

    [Fact]
    public void FixedBaselineDeltaPreservesCompressedHfsmProjectionAndCueBaseline()
    {
        const ulong worldId = 17;
        var generation = Guid.NewGuid();
        var state = new MobaAuthoritativeSnapshotState();
        var admission = new MobaSnapshotAdmission();
        admission.Reset(worldId);

        var fullWire = new WireStateSyncSnapshotPush
        {
            WorldId = worldId,
            Frame = 43,
            IsFullSnapshot = true,
            SchemaVersion = FixedBaselineStateSyncProtocol.SchemaVersion,
            PayloadOpCode = MobaCharacterHfsmRollbackProvider.DefaultKey,
            Payload = FixedBaselineStateSyncProtocol.Encode(generation, 1, 0, 2, new byte[] { 31, 37 })
        };
        var full = GatewayStateSyncSnapshotDecoder.Decode(WireRoomGatewayBinary.Serialize(in fullWire));
        Assert.Equal(MobaSnapshotAdmissionStatus.Accepted, state.PrepareFixed(in full, out var baseline));
        Assert.True(admission.CheckFixed(in full).Accepted);
        state.CommitFixed(in full, in baseline);
        Assert.True(admission.CommitFixed(in full).Accepted);

        var compressed = MobaCharacterHfsmWireCodec.Encode(new byte[1024], out var opCode);
        Assert.Equal(MobaCharacterHfsmWireCodec.CompressedOpCode, opCode);
        var cues = MobaPresentationCueSnapshotCodec.Serialize(Array.Empty<MobaPresentationCueSnapshotEntry>());
        var carrier = MobaStateSyncCuePayloadCodec.Encode(
            opCode, MobaCharacterHfsmWireCodec.CompressedSchemaVersion, compressed, cues);
        var compressedWire = new WireStateSyncSnapshotPush
        {
            WorldId = worldId,
            Frame = 44,
            IsFullSnapshot = false,
            SchemaVersion = FixedBaselineStateSyncProtocol.SchemaVersion,
            PayloadOpCode = MobaStateSyncCuePayloadCodec.OpCode,
            Payload = FixedBaselineStateSyncProtocol.Encode(
                generation, 2, 1, MobaStateSyncCuePayloadCodec.CarrierSchemaVersion, carrier)
        };
        var compressedGateway = GatewayStateSyncSnapshotDecoder.Decode(WireRoomGatewayBinary.Serialize(in compressedWire));
        Assert.True(compressedGateway.UsesFixedBaseline);
        Assert.Equal(generation, compressedGateway.StateStreamGeneration);
        Assert.Equal(2L, compressedGateway.SnapshotId);
        Assert.Equal(1L, compressedGateway.BaseSnapshotId);
        Assert.Equal(cues, compressedGateway.PresentationCueBaseline);
        Assert.Equal(MobaSnapshotAdmissionStatus.Accepted, state.PrepareFixed(in compressedGateway, out var materialized));
        Assert.True(admission.CheckFixed(in compressedGateway).Accepted);

        Assert.True(materialized.IsFullSnapshot);
        Assert.Equal(MobaCharacterHfsmWireCodec.CompressedSchemaVersion, materialized.SchemaVersion);
        Assert.Equal(opCode, materialized.PayloadOpCode);
        Assert.Equal(compressed, materialized.Payload);
        Assert.Equal(44, materialized.Frame);
        state.CommitFixed(in compressedGateway, in materialized);
        Assert.Equal(44, admission.CommitFixed(in compressedGateway).LastAcceptedFrame);
    }

    [Fact]
    public void SnapshotWithBareCompressedProjectionCannotEstablishFixedBaseline()
    {
        var compressed = MobaCharacterHfsmWireCodec.Encode(new byte[1024], out var opCode);
        Assert.Equal(MobaCharacterHfsmWireCodec.CompressedOpCode, opCode);
        var wire = new WireStateSyncSnapshotPush
        {
            WorldId = 17,
            Frame = 42,
            IsFullSnapshot = true,
            SchemaVersion = MobaCharacterHfsmWireCodec.CompressedSchemaVersion,
            PayloadOpCode = opCode,
            Payload = compressed
        };
        var snapshot = GatewayStateSyncSnapshotDecoder.Decode(WireRoomGatewayBinary.Serialize(in wire));
        var state = new MobaAuthoritativeSnapshotState();

        Assert.True(snapshot.UsesFixedBaseline);
        Assert.Equal(MobaSnapshotAdmissionStatus.BaselineRequired, state.PrepareFixed(in snapshot, out _));
        Assert.False(state.HasFixedStream);
    }

    [Fact]
    public void SchemaTwoImportsFrameExactlyAndRejectsMissingHfsmPayload()
    {
        var context = new ActorContext();
        var actor = context.CreateEntity();
        var actors = new MobaActorRegistry();
        var definition = MobaCharacterHfsmTestFixture.CreateDefinition();
        try
        {
            actors.Register(17, actor);
            actor.AddCharacterHfsm(new MobaCharacterHfsmRuntime(17, definition, 0, Fixed64.Zero));
            actor.characterHfsm.Runtime.Tick(1, Fixed64.FromRaw(1000), true, false, false, 321, 10001);
            actor.characterHfsm.Runtime.Tick(2, Fixed64.FromRaw(2000), true, false, false, 321, 10001);
            var bytes = new MobaCharacterHfsmRollbackProvider(actors, definition)
                .Export(new FrameIndex(2));
            actor.characterHfsm.Runtime.Tick(3, Fixed64.FromRaw(3000), true, false, false, 0, 0);

            var good = new GatewayStateSyncSnapshot(1, 2, 0, true,
                Array.Empty<GatewayStateSyncActorSnapshot>(), schemaVersion: 2,
                payloadOpCode: MobaCharacterHfsmRollbackProvider.DefaultKey, payload: bytes);
            var preview = new MobaActorRegistry();
            var resolutions = 0;
            Assert.True(CharacterHfsmGatewayStateImporter.TryApply(in good, preview, definition,
                validateDefinition: actorId => { Assert.Equal(17, actorId); resolutions++; return definition; }));
            Assert.Equal(1, resolutions);
            Assert.False(preview.TryGet(17, out _));
            Assert.Equal(3, actor.characterHfsm.Runtime.Frame);
            Assert.Throws<System.InvalidOperationException>(() => CharacterHfsmGatewayStateImporter.TryApply(
                in good, preview, definition, validateDefinition: _ => null));
            Assert.True(CharacterHfsmGatewayStateImporter.TryApply(in good, actors, definition));
            Assert.Equal(2, actor.characterHfsm.Runtime.Frame);
            Assert.Equal("life/alive/action/casting", actor.characterHfsm.Runtime.Action.Path);
            Assert.Equal(1, actor.characterHfsm.Runtime.Action.LocalFrame);

            var compressed = MobaCharacterHfsmWireCodec.Encode(bytes, out var compressedOpCode);
            Assert.Equal(MobaCharacterHfsmWireCodec.CompressedOpCode, compressedOpCode);
            actor.characterHfsm.Runtime.Tick(3, Fixed64.FromRaw(3000), true, false, false, 0, 0);
            var encoded = new GatewayStateSyncSnapshot(1, 2, 0, true,
                Array.Empty<GatewayStateSyncActorSnapshot>(), schemaVersion: MobaCharacterHfsmWireCodec.CompressedSchemaVersion,
                payloadOpCode: compressedOpCode, payload: compressed);
            Assert.True(CharacterHfsmGatewayStateImporter.TryApply(in encoded, actors, definition));
            Assert.Equal(1, actor.characterHfsm.Runtime.Action.LocalFrame);
            Assert.Equal(2, actor.characterHfsm.Runtime.Frame);

            actor.characterHfsm.Runtime.Tick(3, Fixed64.FromRaw(3000), true, false, false, 0, 0);
            var corrupt = new GatewayStateSyncSnapshot(1, 2, 0, true,
                Array.Empty<GatewayStateSyncActorSnapshot>(), schemaVersion: MobaCharacterHfsmWireCodec.CompressedSchemaVersion,
                payloadOpCode: compressedOpCode, payload: new byte[] { 1, 2, 3 });
            Assert.Throws<System.IO.InvalidDataException>(() => CharacterHfsmGatewayStateImporter.TryApply(in corrupt,
                actors, definition));
            Assert.Equal(3, actor.characterHfsm.Runtime.Frame);

            var wrongEncoding = new GatewayStateSyncSnapshot(1, 2, 0, true,
                Array.Empty<GatewayStateSyncActorSnapshot>(), schemaVersion: MobaCharacterHfsmWireCodec.CompressedSchemaVersion,
                payloadOpCode: MobaCharacterHfsmRollbackProvider.DefaultKey, payload: bytes);
            Assert.False(CharacterHfsmGatewayStateImporter.TryApply(in wrongEncoding, actors, definition));

            var missing = new GatewayStateSyncSnapshot(1, 2, 0, true,
                Array.Empty<GatewayStateSyncActorSnapshot>(), schemaVersion: 2);
            Assert.False(CharacterHfsmGatewayStateImporter.TryApply(in missing, actors, definition));
            var old = new GatewayStateSyncSnapshot(1, 2, 0, true,
                Array.Empty<GatewayStateSyncActorSnapshot>(), schemaVersion: 1);
            Assert.True(CharacterHfsmGatewayStateImporter.TryApply(in old, actors, definition));
            Assert.Equal(3, actor.characterHfsm.Runtime.Frame);
        }
        finally
        {
            if (actor.hasCharacterHfsm) actor.RemoveCharacterHfsm();
            actor.Destroy();
        }
    }
}
