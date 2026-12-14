using AbilityKit.Network.Protocol;
using AbilityKit.Network.Runtime.Observability;
using AbilityKit.Network.Sdk.Observability;
using AbilityKit.Protocol;
using AbilityKit.Protocol.Catalog;
using AbilityKit.Protocol.Generated;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.Generated.GatewayFrameSync;
using AbilityKit.Protocol.Room;
using AbilityKit.Protocol.Shooter;
using Xunit;

namespace AbilityKit.Network.Sdk.Tests;

public sealed class NetworkTrafficInspectorTests
{
    [Theory]
    [InlineData(MobaProtocolDecoderModule.CatalogId)]
    [InlineData(ShooterProtocolDecoderModule.CatalogId)]
    public void Inspect_BattleConnectionResolvesRoomGatewayTrafficInBothDirections(string battleCatalogId)
    {
        var catalogs = BuiltInProtocolCatalogs.CreateRegistry();
        var decoders = new ProtocolPayloadDecoderRegistry();
        RoomProtocolDecoderModule.Register(decoders);
        var session = new NetworkTrafficConnectionContext("battle", 1, "battle", battleCatalogId,
            "local", "loopback", new[] { RoomProtocolDecoderModule.CatalogId });
        var monitor = new NetworkTrafficMonitor(4, catalogs, decoders);
        var probe = new NetworkTrafficProbeMiddleware(session, monitor, maximumPayloadPreviewBytes: 1024);
        var renew = new WireRenewSessionReq { SessionToken = "test-token" };
        var snapshot = new WireStateSyncSnapshotPush { WorldId = 3, Frame = 12, IsFullSnapshot = true };

        Capture(probe, NetworkTrafficDirection.Outbound, RoomGatewayOpCodes.RenewSession,
            NetworkPacketFlags.Request, WireRoomGatewayBinary.Serialize(in renew));
        Capture(probe, NetworkTrafficDirection.Inbound, RoomGatewayOpCodes.SnapshotPushed,
            NetworkPacketFlags.ServerPush, WireRoomGatewayBinary.Serialize(in snapshot));
        Capture(probe, NetworkTrafficDirection.Inbound, 0, NetworkPacketFlags.Heartbeat);

        var rows = monitor.Inspect();
        Assert.All(rows.Take(2), row =>
        {
            Assert.Equal(battleCatalogId, row.Traffic.CatalogId);
            Assert.Equal(RoomProtocolDecoderModule.CatalogId, row.ResolvedCatalogId);
            Assert.True(row.Decode.Success, row.Decode.Error);
        });
        Assert.Equal("renew-session.request", rows[0].Message?.Id);
        Assert.Equal("state-sync-snapshot.push", rows[1].Message?.Id);
        Assert.Equal(12, Assert.IsType<WireStateSyncSnapshotPush>(rows[1].Decode.Value).Frame);
        Assert.True(rows[2].IsHeartbeat);
        Assert.False(rows[2].IsKnown);
        Assert.Null(rows[2].ResolvedCatalogId);
        var sampler = monitor.CreateSamplingFilter(session);
        foreach (var row in rows)
        {
            var traffic = row.Traffic;
            var header = new NetworkPacketHeader(traffic.Flags, traffic.OpCode, traffic.Sequence, (uint)traffic.PayloadLength);
            var rate = row.Message?.CaptureSampleRate ?? 1d;
            Assert.Equal(NetworkTrafficCatalogSampler.ShouldCapture(rate, session, traffic.Direction, header),
                sampler(traffic.Direction, header));
        }
        Assert.Equal(3, monitor.SamplingMetrics.GetSnapshot().Examined);
        Assert.Equal(0, monitor.SamplingMetrics.GetSnapshot().Unresolved);

        using var json = System.Text.Json.JsonDocument.Parse(new NetworkTrafficJsonExporter().Export(rows));
        var exported = json.RootElement.GetProperty("events");
        Assert.Equal(battleCatalogId, exported[0].GetProperty("catalogId").GetString());
        Assert.Equal(RoomProtocolDecoderModule.CatalogId, exported[0].GetProperty("resolvedCatalogId").GetString());
        Assert.Equal("heartbeat", exported[2].GetProperty("resolution").GetString());
        Assert.DoesNotContain("test-token", json.RootElement.GetRawText());
    }

    [Fact]
    public void Inspect_KeepsFrameSyncRequestAndResponseInBattleCatalogWithRoomEnabled()
    {
        var catalogs = BuiltInProtocolCatalogs.CreateRegistry();
        var decoders = new ProtocolPayloadDecoderRegistry();
        MobaProtocolDecoderModule.Register(decoders);
        var session = new NetworkTrafficConnectionContext("battle", 1, "battle", MobaProtocolDecoderModule.CatalogId,
            "local", "loopback", new[] { RoomProtocolDecoderModule.CatalogId });
        var buffer = new NetworkTrafficRingBuffer(4);
        var probe = new NetworkTrafficProbeMiddleware(session, buffer, maximumPayloadPreviewBytes: 1024);
        var request = new WireSubmitFrameInputReq(1UL, 2UL, 3U, 4, 5, new byte[] { 6 });
        var response = new WireSubmitFrameInputRes(true, 4, 0);

        Capture(probe, NetworkTrafficDirection.Outbound, OpCodes.SubmitFrameInput,
            NetworkPacketFlags.Request, WireCustomBinary.Serialize(in request));
        Capture(probe, NetworkTrafficDirection.Inbound, OpCodes.SubmitFrameInput,
            NetworkPacketFlags.Response, WireCustomBinary.Serialize(in response));
        Capture(probe, NetworkTrafficDirection.Inbound, OpCodes.SubmitFrameInput, NetworkPacketFlags.Request);

        var rows = new NetworkTrafficInspector(catalogs, decoders).InspectDeferred(buffer.Snapshot());
        Assert.Equal("frame-sync-submit-input.request", rows[0].Message?.Id);
        Assert.Equal("frame-sync-submit-input.response", rows[1].Message?.Id);
        Assert.All(rows.Take(2), row =>
        {
            Assert.Equal(MobaProtocolDecoderModule.CatalogId, row.ResolvedCatalogId);
            Assert.True(row.Decode.Success, row.Decode.Error);
        });
        Assert.Equal(ProtocolDecodeFailureKind.UnknownMessage, rows[2].Decode.FailureKind);
    }

    [Fact]
    public void Inspect_RejectsCatalogCollisionsAndDoesNotSearchOtherConnectionsCatalogs()
    {
        var catalogs = new ProtocolCatalogRegistry();
        foreach (var id in new[] { "primary", "companion", "unrelated" })
            catalogs.Register(new ProtocolCatalogDefinition(id, "project", id, 1, "memorypack",
                new[] { new ProtocolMessageDefinition(id + ".request", id == "unrelated" ? 11u : 10u,
                    ProtocolDirection.ClientToServer, ProtocolPacketKind.Request, "Request", "memorypack",
                    captureSampleRate: 0d) }));
        var session = new NetworkTrafficConnectionContext("battle", 1, "battle", "primary", "local", "loopback",
            new[] { "companion" });
        var monitor = new NetworkTrafficMonitor(4, catalogs, new ProtocolPayloadDecoderRegistry());
        var probe = new NetworkTrafficProbeMiddleware(session, monitor, filter: monitor.CreateSamplingFilter(session));

        Capture(probe, NetworkTrafficDirection.Outbound, 10, NetworkPacketFlags.Request);
        Capture(probe, NetworkTrafficDirection.Outbound, 11, NetworkPacketFlags.Request);
        Capture(probe, NetworkTrafficDirection.Outbound, 10, NetworkPacketFlags.Request | NetworkPacketFlags.Response);

        var rows = monitor.Inspect();
        Assert.Equal(2, rows[0].Candidates.Count);
        Assert.Equal(ProtocolDecodeFailureKind.AmbiguousMessage, rows[0].Decode.FailureKind);
        Assert.Null(rows[0].ResolvedCatalogId);
        Assert.Equal(ProtocolDecodeFailureKind.UnknownMessage, rows[1].Decode.FailureKind);
        Assert.Equal(ProtocolDecodeFailureKind.UnknownMessage, rows[2].Decode.FailureKind);
        Assert.Equal(3, monitor.SamplingMetrics.GetSnapshot().Unresolved);
    }

    private static void Capture(NetworkTrafficProbeMiddleware probe, NetworkTrafficDirection direction,
        uint opCode, NetworkPacketFlags flags, ArraySegment<byte> payload = default)
    {
        var sequence = (flags & (NetworkPacketFlags.Request | NetworkPacketFlags.Response)) != 0 ? 1u : 0u;
        var header = new NetworkPacketHeader(flags, opCode, sequence, (uint)payload.Count);
        if (direction == NetworkTrafficDirection.Outbound) probe.OnOutbound(null!, header, payload, static (_, _) => { });
        else probe.OnInbound(null!, header, payload, static (_, _) => { });
    }

    [Fact]
    public void Inspect_ResolvesAndDecodesCompletePayload()
    {
        var catalogs = new ProtocolCatalogRegistry();
        catalogs.Register(new ProtocolCatalogDefinition(
            "project.battle", "project", "battle", 1, "memorypack",
            new[] { new ProtocolMessageDefinition(
                "cast.request", 901, ProtocolDirection.ClientToServer,
                ProtocolPacketKind.Request, "CastRequest", "memorypack") }));
        var decoders = new ProtocolPayloadDecoderRegistry();
        decoders.Register("project.battle", "cast.request", payload => payload.Array![payload.Offset]);
        var buffer = new NetworkTrafficRingBuffer(4);
        var probe = new NetworkTrafficProbeMiddleware(
            new NetworkTrafficConnectionContext("battle", 1, "battle", "project.battle", "host:1", "tcp"),
            buffer,
            maximumPayloadPreviewBytes: 8);

        probe.OnOutbound(null!, new NetworkPacketHeader(NetworkPacketFlags.Request, 901, 1, 1),
            new ArraySegment<byte>(new byte[] { 7 }), static (_, _) => { });

        var row = new NetworkTrafficInspector(catalogs, decoders).Inspect(buffer)[0];
        Assert.True(row.IsKnown);
        Assert.False(row.IsAmbiguous);
        Assert.Equal("cast.request", row.Message!.Id);
        Assert.True(row.Decode.Success);
        Assert.Equal((byte)7, row.Decode.Value);
    }

    [Fact]
    public void Inspect_ReportsAmbiguousIdentity()
    {
        var catalogs = new ProtocolCatalogRegistry();
        catalogs.Register(new ProtocolCatalogDefinition(
            "project.room", "project", "room", 1, "memorypack",
            new[] {
                new ProtocolMessageDefinition("request", 77, ProtocolDirection.ClientToServer,
                    ProtocolPacketKind.Request, "Request", "memorypack"),
                new ProtocolMessageDefinition("event", 77, ProtocolDirection.ClientToServer,
                    ProtocolPacketKind.Event, "Event", "memorypack")
            }));
        var buffer = new NetworkTrafficRingBuffer(4);
        var probe = new NetworkTrafficProbeMiddleware(
            new NetworkTrafficConnectionContext("room", 1, "room", "project.room", "host:1", "tcp"),
            buffer,
            maximumPayloadPreviewBytes: 1);
        probe.OnOutbound(null!, new NetworkPacketHeader(NetworkPacketFlags.None, 77, 1, 2),
            new ArraySegment<byte>(new byte[] { 1, 2 }), static (_, _) => { });

        var row = new NetworkTrafficInspector(catalogs, new ProtocolPayloadDecoderRegistry())
            .Inspect(buffer)[0];
        Assert.True(row.IsAmbiguous);
        Assert.False(row.Decode.Success);
        Assert.Contains("ambiguous", row.Decode.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Inspect_DoesNotDecodeTruncatedPayload()
    {
        var catalogs = new ProtocolCatalogRegistry();
        catalogs.Register(new ProtocolCatalogDefinition(
            "project.battle", "project", "battle", 1, "memorypack",
            new[] { new ProtocolMessageDefinition(
                "cast.request", 901, ProtocolDirection.ClientToServer,
                ProtocolPacketKind.Request, "CastRequest", "memorypack") }));
        var decodeCount = 0;
        var decoders = new ProtocolPayloadDecoderRegistry();
        decoders.Register("project.battle", "cast.request", _ => ++decodeCount);
        var buffer = new NetworkTrafficRingBuffer(4);
        var probe = new NetworkTrafficProbeMiddleware(
            new NetworkTrafficConnectionContext("battle", 1, "battle", "project.battle", "host:1", "tcp"),
            buffer,
            maximumPayloadPreviewBytes: 1);

        probe.OnOutbound(null!, new NetworkPacketHeader(NetworkPacketFlags.Request, 901, 1, 2),
            new ArraySegment<byte>(new byte[] { 7, 8 }), static (_, _) => { });

        var row = new NetworkTrafficInspector(catalogs, decoders).Inspect(buffer)[0];
        Assert.True(row.IsKnown);
        Assert.False(row.Decode.Success);
        Assert.Contains("truncated", row.Decode.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, decodeCount);
    }
}
