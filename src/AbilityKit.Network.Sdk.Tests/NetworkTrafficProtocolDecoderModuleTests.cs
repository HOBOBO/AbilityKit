using AbilityKit.Protocol.Catalog;
using AbilityKit.Protocol.Generated;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.Generated.GatewayFrameSync;
using AbilityKit.Protocol.Moba.SettledFrames;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Room;
using AbilityKit.Protocol.Shooter;
using Xunit;
using RoomSubscribeStateSyncReq = AbilityKit.Protocol.Room.WireSubscribeStateSyncReq;
using RoomSubscribeStateSyncRes = AbilityKit.Protocol.Room.WireSubscribeStateSyncRes;

namespace AbilityKit.Network.Sdk.Tests;

public sealed class NetworkTrafficProtocolDecoderModuleTests
{
    [Theory]
    [InlineData(RoomProtocolDecoderModule.CatalogId)]
    [InlineData(MobaProtocolDecoderModule.CatalogId)]
    [InlineData(ShooterProtocolDecoderModule.CatalogId)]
    public void Modules_CoverEveryBuiltInCatalogMessage(string catalogId)
    {
        var registry = new ProtocolPayloadDecoderRegistry();
        RoomProtocolDecoderModule.Register(registry);
        MobaProtocolDecoderModule.Register(registry);
        ShooterProtocolDecoderModule.Register(registry);
        var catalogs = BuiltInProtocolCatalogs.CreateRegistry();

        Assert.True(catalogs.TryGetCatalog(catalogId, out var catalog));
        Assert.NotNull(catalog);
        Assert.All(catalog!.Messages, message =>
            Assert.True(
                registry.IsRegistered(catalogId, message.Id),
                $"Missing decoder for {catalogId}/{message.Id}."));
    }

    [Fact]
    public void RoomModule_DecodesLoginAndCanBeRegisteredTwice()
    {
        var registry = new ProtocolPayloadDecoderRegistry();
        RoomProtocolDecoderModule.Register(registry);
        RoomProtocolDecoderModule.Register(registry);
        var value = new WireRoomGuestLoginRes
        {
            Success = true,
            SessionToken = "secret",
            AccountId = "account-1",
            Message = "ok"
        };
        var payload = WireRoomGatewayBinary.Serialize(in value);

        var result = registry.Decode(
            RoomProtocolDecoderModule.CatalogId,
            "guest-login.response",
            payload);

        Assert.True(result.Success, result.Error);
        var decoded = Assert.IsType<WireRoomGuestLoginRes>(result.Value);
        Assert.True(decoded.Success);
        Assert.Equal("secret", decoded.SessionToken);
    }

    [Fact]
    public void RoomModule_DecodesMovementProofSubscriptionPayloads()
    {
        var registry = new ProtocolPayloadDecoderRegistry();
        RoomProtocolDecoderModule.Register(registry);
        var request = new WireSubscribeScopedStateSyncReq
        {
            Subscription = new RoomSubscribeStateSyncReq { BattleId = "local-battle" },
            WorldId = 40,
            PlayerId = 7,
            InputGeneration = Guid.NewGuid()
        };
        var response = new RoomSubscribeStateSyncRes { Success = true, Message = "本地订阅成功" };

        var decodedRequest = registry.Decode(RoomProtocolDecoderModule.CatalogId,
            "subscribe-state-sync-movement-proof.request", WireRoomGatewayBinary.Serialize(in request));
        var decodedResponse = registry.Decode(RoomProtocolDecoderModule.CatalogId,
            "subscribe-state-sync-movement-proof.response", WireRoomGatewayBinary.Serialize(in response));

        Assert.True(decodedRequest.Success, decodedRequest.Error);
        var actual = Assert.IsType<WireSubscribeScopedStateSyncReq>(decodedRequest.Value);
        Assert.Equal(request.Subscription.BattleId, actual.Subscription.BattleId);
        Assert.Equal(request.WorldId, actual.WorldId);
        Assert.Equal(request.PlayerId, actual.PlayerId);
        Assert.Equal(request.InputGeneration, actual.InputGeneration);
        Assert.True(decodedResponse.Success, decodedResponse.Error);
        Assert.Equal(response, Assert.IsType<RoomSubscribeStateSyncRes>(decodedResponse.Value));
    }

    [Fact]
    public void MobaModule_DecodesMovePayload()
    {
        var registry = new ProtocolPayloadDecoderRegistry();
        MobaProtocolDecoderModule.Register(registry);
        var payload = MobaMoveCodec.Serialize(1.5f, -2.25f);

        var result = registry.Decode(
            MobaProtocolDecoderModule.CatalogId,
            "move-input.event",
            new ArraySegment<byte>(payload));

        Assert.True(result.Success, result.Error);
        var decoded = Assert.IsType<MobaMovePayload>(result.Value);
        Assert.Equal(1.5f, decoded.X);
        Assert.Equal(-2.25f, decoded.Z);
    }

    [Fact]
    public void MobaModule_DecodesFrameSyncPayloads()
    {
        var registry = new ProtocolPayloadDecoderRegistry();
        MobaProtocolDecoderModule.Register(registry);
        var request = new WireSubmitFrameInputReq(1UL, 2UL, 3U, 4, 5, new byte[] { 6 });
        var requestBytes = WireCustomBinary.Serialize(in request);

        var decodedRequest = registry.Decode(
            MobaProtocolDecoderModule.CatalogId,
            "frame-sync-submit-input.request",
            requestBytes);
        Assert.True(decodedRequest.Success, decodedRequest.Error);
        Assert.Equal(4, Assert.IsType<WireSubmitFrameInputReq>(decodedRequest.Value).Frame);

        var subscriptionBytes = SettledFrameProtocol.Encode(
            new WireSettledSubscribeResponse { TickRate = 30, LastSettledFrame = 12 });
        var decodedSubscription = registry.Decode(
            MobaProtocolDecoderModule.CatalogId,
            "settled-frame-subscribe.response",
            new ArraySegment<byte>(subscriptionBytes));
        Assert.True(decodedSubscription.Success, decodedSubscription.Error);
        Assert.Equal(12, Assert.IsType<WireSettledSubscribeResponse>(decodedSubscription.Value).LastSettledFrame);
    }

    [Fact]
    public void MobaModule_DecodesGeneratedStateSyncPushesAndKeepsRawMetricsRequest()
    {
        var registry = new ProtocolPayloadDecoderRegistry();
        MobaProtocolDecoderModule.Register(registry);
        MobaProtocolDecoderModule.Register(registry);

        var shields = Decode("shield-state.push", new MobaShieldStateSnapshotPayload
        {
            Entries = new MobaShieldStateSnapshotEntry[1]
        });
        Assert.Single(shields.Entries);
        var indicators = Decode("actor-indicator-state.push", new MobaActorIndicatorSnapshotPayload
        {
            Entries = new MobaActorIndicatorSnapshotEntry[1]
        });
        Assert.Single(indicators.Entries);
        var overhead = Decode("state-sync-overhead.push", new MobaStateSyncOverheadPayload
        {
            ProjectionOpCode = 13, ProjectionSchemaVersion = 2,
            Projection = new byte[] { 1 }, Indicators = new byte[] { 2 }, Shields = new byte[] { 3 }
        });
        Assert.Equal(13, overhead.ProjectionOpCode);
        Assert.Equal(new byte[] { 3 }, overhead.Shields);

        var rawMetrics = new byte[] { 4, 5 };
        var metrics = registry.Decode(MobaProtocolDecoderModule.CatalogId, "frame-sync-metrics.request",
            new ArraySegment<byte>(rawMetrics));
        Assert.True(metrics.Success, metrics.Error);
        Assert.Equal(rawMetrics, Assert.IsType<byte[]>(metrics.Value));
        TPayload Decode<TPayload>(string messageId, TPayload value)
        {
            var bytes = MemoryPack.MemoryPackSerializer.Serialize(value);
            var result = registry.Decode(MobaProtocolDecoderModule.CatalogId, messageId, new ArraySegment<byte>(bytes));
            Assert.True(result.Success, result.Error);
            return Assert.IsType<TPayload>(result.Value);
        }
    }

    [Fact]
    public void MobaMovePayload_GeneratedContract_PreservesGoldenBytes()
    {
        var payload = MobaMoveCodec.Serialize(1.5f, -2.25f);

        Assert.Equal("0000C03F000010C0", Convert.ToHexString(payload));

        MobaMoveCodec.Deserialize(
            Convert.FromHexString("0000C03F000010C0"),
            out var x,
            out var z);
        Assert.Equal(1.5f, x);
        Assert.Equal(-2.25f, z);
    }

    [Fact]
    public void RoomGuestLoginRequest_GeneratedContract_RoundTrips()
    {
        var expected = new WireRoomGuestLoginReq { GuestId = "guest-42" };
        var payload = MemoryPack.MemoryPackSerializer.Serialize(expected);
        var actual = MemoryPack.MemoryPackSerializer.Deserialize<WireRoomGuestLoginReq>(payload);

        Assert.Equal("guest-42", actual.GuestId);
    }

    [Fact]
    public void ShooterModule_DecodesCompatibilityAwarePackedSnapshot()
    {
        var registry = new ProtocolPayloadDecoderRegistry();
        ShooterProtocolDecoderModule.Register(registry);
        var expected = new ShooterPackedSnapshotPayload(
            ShooterPackedSnapshotCodec.CurrentVersion,
            42ul,
            120,
            9000,
            ShooterPackedSnapshotFlags.Full,
            123u,
            0,
            Array.Empty<byte>(),
            Array.Empty<ShooterPackedComponentChunk>());
        var payload = ShooterPackedSnapshotCodec.Serialize(in expected);

        var result = registry.Decode(
            ShooterProtocolDecoderModule.CatalogId,
            "packed-state.push",
            new ArraySegment<byte>(payload));

        Assert.True(result.Success, result.Error);
        var decoded = Assert.IsType<ShooterPackedSnapshotPayload>(result.Value);
        Assert.Equal(42ul, decoded.WorldId);
        Assert.Equal(120, decoded.Frame);
        Assert.Equal(123u, decoded.StateHash);
    }
}
