using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Game.Battle;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Battle.Requests;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Battle;
using AbilityKit.Network.Battle.Config;
using AbilityKit.Network.Protocol;
using AbilityKit.Network.Runtime;
using AbilityKit.Network.Runtime.Conditioning;
using AbilityKit.Protocol.Catalog;
using AbilityKit.Protocol.Generated;
using MobaOpCodes = AbilityKit.Protocol.Moba.MobaOpCodes;
using AbilityKit.Protocol.Moba.Generated.GatewayFrameSync;
using MobaMoveCodec = AbilityKit.Protocol.Moba.StateSync.MobaMoveCodec;
using AbilityKit.Protocol.Room;
using Xunit;

namespace AbilityKit.Demo.Moba.View.Runtime.Tests;

/// <summary>
/// Contract tests for the MOBA battle data-plane options assembly
/// (<see cref="NetworkTransportOptionsFactory"/>). This is the MOBA network layer's first dotnet-level
/// regression net — pins the shared protocol preset (via BuildBattleOptions), the MOBA-specific input
/// serializers (framesync + statesync), snapshot/frame deserializers, and reliable-event cursor wiring.
/// </summary>
public sealed class MobaBattleNetworkOptionsContractTests
{
    private const string Host = "gw";
    private const int Port = 41001;
    private const ulong RoomId = 999UL;
    private const string Token = "token-moba";
    private const string BattleId = "battle-moba";
    private const string PublicRoomId = "room-moba";

    private static NetworkTransportOptions Build(bool useFrameSyncInput, bool fixedBaseline = false, bool scoped = false,
        int tickRate = 30, MobaFrameInputTiming? timing = null, bool recovery = false, bool batch = false) =>
        NetworkTransportOptionsFactory.Create(new NetworkTransportOptionsFactoryOptions
        {
            Host = Host,
            Port = Port,
            TransportFactory = () => new TcpTransport(),
            IdCodec = NetworkIdCodec.Numeric,
            RoomId = RoomId,
            SessionToken = Token,
            BattleId = BattleId,
            PublicRoomId = PublicRoomId,
            UseFrameSyncInput = useFrameSyncInput,
            FrameSyncTickRate = tickRate,
            FrameInputTiming = timing,
            UseFixedBaselineStateSync = fixedBaseline,
            UseScopedStateSyncInput = scoped,
            UseStateSyncSkillRecovery = recovery,
            UseStateSyncInputBatch = batch,
            ScopedInputPlayerId = 123,
            ScopedInputWorldId = RoomId,
            GetReliableEventEpoch = () => "epoch-1",
            GetReliableEventLastAcknowledgedSequence = () => 42L
        });

    [Fact]
    public void FrameSync_movement_retry_preserves_order_and_stops_after_direction_changes()
    {
        var options = Build(useFrameSyncInput: true);
        object Prepare(int frame, float direction, string player = "123") => options.PrepareSubmitInput!(
            new SubmitInputRequest(new WorldId(RoomId.ToString()),
                new PlayerInputCommand(new FrameIndex(frame), new PlayerId(player), MobaOpCodes.Input.Move,
                    MobaMoveCodec.Serialize(direction, 0f))));

        var original = Prepare(30, 1f);
        var heartbeat = Prepare(30, 1f);
        Prepare(30, 0f, "124");
        Assert.True(options.CanRetrySubmitInput!(original));
        var retargeted = options.RewriteSubmitInputFrame!(original, 80);
        var sent = WireCustomBinary.DeserializeSubmitFrameInputReq(options.SerializeSubmitInput!(original).AsSpan(), out var originalOrder);
        var retry = WireCustomBinary.DeserializeSubmitFrameInputReq(options.SerializeSubmitInput!(retargeted).AsSpan(), out var retryOrder);
        Assert.Equal(80, retry.Frame);
        Assert.Equal(originalOrder, retryOrder);
        Assert.NotEqual(0UL, originalOrder);
        Assert.Equal(sent.InputPayload, retry.InputPayload);

        var stop = Prepare(29, 0f);
        WireCustomBinary.DeserializeSubmitFrameInputReq(options.SerializeSubmitInput!(stop).AsSpan(), out var stopOrder);
        Assert.True(stopOrder > originalOrder);
        Assert.False(options.CanRetrySubmitInput!(retargeted));
        Assert.False(options.CanRetrySubmitInput!(heartbeat));
        Assert.True(options.CanRetrySubmitInput!(stop));
        Prepare(31, 1f);
        Assert.False(options.CanRetrySubmitInput!(original));

        var skill = options.PrepareSubmitInput!(new SubmitInputRequest(new WorldId(RoomId.ToString()),
            new PlayerInputCommand(new FrameIndex(31), new PlayerId("123"), MobaOpCodes.Input.SkillInput, [1])));
        WireCustomBinary.DeserializeSubmitFrameInputReq(options.SerializeSubmitInput!(skill).AsSpan(), out var skillOrder);
        Assert.Equal(0UL, skillOrder);
        Assert.True(options.CanRetrySubmitInput!(skill));
    }

    [Fact]
    public void ScopedStateSyncUsesOneGenerationAcrossInputsAndRetry()
    {
        var options = Build(useFrameSyncInput: false, fixedBaseline: true, scoped: true);
        var other = Build(useFrameSyncInput: false, fixedBaseline: true, scoped: true);
        var request = new SubmitInputRequest(new WorldId(RoomId.ToString()),
            new PlayerInputCommand(new FrameIndex(7), new PlayerId("123"), 1, Array.Empty<byte>()));
        var first = Assert.IsType<SequencedInput>(options.PrepareSubmitInput!(request));
        var retry = Assert.IsType<SequencedInput>(options.RewriteSubmitInputFrame!(first, 8));
        var second = Assert.IsType<SequencedInput>(options.PrepareSubmitInput!(request));

        Assert.Equal(RoomGatewayOpCodes.SubscribeStateSyncMovementProof, options.OpPostAuthentication);
        Assert.Equal(RoomGatewayOpCodes.SubmitScopedStateSyncInput, options.OpSubmitInput);
        Assert.NotEqual(Guid.Empty, first.InputGeneration);
        Assert.Equal(options.StateSyncInputGeneration, first.InputGeneration);
        Assert.Equal(first.InputGeneration, retry.InputGeneration);
        Assert.Equal(first.InputGeneration, second.InputGeneration);
        Assert.Equal(1UL, first.CommandSequence);
        Assert.Equal(first.CommandSequence, retry.CommandSequence);
        Assert.Equal(8, retry.Request.Input.Frame.Value);
        Assert.Equal(2UL, second.CommandSequence);
        Assert.NotEqual(other.StateSyncInputGeneration, first.InputGeneration);
    }

    [Fact]
    public void BatchInputRequiresNegotiatedRecoveryAndBothBatchMessages()
    {
        var options = Build(false, true, true, recovery: true, batch: true);
        Assert.Equal(1u, options.OpNegotiateProtocol);
        Assert.Equal(RoomGatewayOpCodes.SubscribeStateSyncSkillRecovery, options.OpPostAuthentication);
        Assert.NotEqual(Guid.Empty, options.StateSyncInputGeneration);
        var declaration = options.SerializeProtocolAdvertisement!();
        Assert.Equal(ProtocolCatalogAdvertisementCodec.Encode(ProtocolCatalogAdvertisement.FromCatalogs(
            BuiltInProtocolCatalogs.All)), declaration.ToArray());
        options.ValidateProtocolAdvertisement!(declaration);
        Assert.Throws<InvalidOperationException>(() => options.ValidateProtocolAdvertisement(default));
        var systemOnly = ProtocolCatalogAdvertisement.FromCatalogs(System.Linq.Enumerable.Where(
            BuiltInProtocolCatalogs.All, catalog => catalog.CatalogId == "abilitykit.system"));
        Assert.Throws<InvalidOperationException>(() => options.ValidateProtocolAdvertisement(
            new ArraySegment<byte>(ProtocolCatalogAdvertisementCodec.Encode(systemOnly))));
    }

    [Fact]
    public void BatchNegotiationDoesNotChangeFrameLegacyOrV3Subscriptions()
    {
        var recovery = Build(false, true, true, recovery: true);
        Assert.Equal(RoomGatewayOpCodes.SubscribeStateSyncSkillRecovery, recovery.OpPostAuthentication);
        Assert.All(new[] { Build(false), Build(false, true, true), recovery,
            Build(true, true, true, recovery: true, batch: true) }, options =>
        {
            Assert.Equal(0u, options.OpNegotiateProtocol);
            Assert.Null(options.SerializeProtocolAdvertisement);
            Assert.Null(options.ValidateProtocolAdvertisement);
        });
        Assert.Throws<ArgumentException>(() => Build(false, true, true, batch: true));
        Assert.Throws<ArgumentException>(() => Build(false, true, false, recovery: true, batch: true));
    }

    [Fact]
    public void ScopedStateSyncDoesNotReplaceLegacyOrFrameRoutes()
    {
        var oldFixed = Build(useFrameSyncInput: false, fixedBaseline: true);
        var noCapability = Build(useFrameSyncInput: false, scoped: true);
        var frames = Build(useFrameSyncInput: true, fixedBaseline: true, scoped: true);

        Assert.Equal(RoomGatewayOpCodes.SubscribeFixedBaselineStateSync, oldFixed.OpPostAuthentication);
        Assert.Equal(RoomGatewayOpCodes.SubmitBattleInput, oldFixed.OpSubmitInput);
        Assert.Equal(RoomGatewayOpCodes.SubscribeStateSync, noCapability.OpPostAuthentication);
        Assert.Equal(OpCodes.SubmitFrameInput, frames.OpSubmitInput);
        Assert.All(new[] { oldFixed, noCapability, frames }, options => Assert.Equal(Guid.Empty, options.StateSyncInputGeneration));
    }

    [Fact]
    public void ProtocolPreset_RoomGatewayOpcodes_AndSession_AreApplied()
    {
        var options = Build(useFrameSyncInput: false);

        Assert.Equal((uint)RoomGatewayOpCodes.SubmitBattleInput, options.OpSubmitInput);
        Assert.Equal((uint)RoomGatewayOpCodes.SnapshotPushed, options.OpSnapshotPushed);
        Assert.Equal((uint)RoomGatewayOpCodes.DeltaSnapshotPushed, options.OpDeltaSnapshotPushed);
        Assert.Equal((uint)RoomGatewayOpCodes.RenewSession, options.OpRenewSession);
        Assert.Equal((uint)RoomGatewayOpCodes.SubscribeStateSync, options.OpPostAuthentication);
        Assert.Equal(Token, options.SessionToken);
        Assert.Equal(Host, options.Host);
        Assert.Equal(Port, options.Port);
    }

    [Fact]
    public void StatesyncInputSerializer_ProducesCorrectWireSubmitBattleInputReq()
    {
        var options = Build(useFrameSyncInput: false);

        var request = new SubmitInputRequest(
            new WorldId(RoomId.ToString()),
            new PlayerInputCommand(
                new FrameIndex(7),
                new PlayerId("123"),
                opCode: 1001,
                payload: new byte[] { 0xAB }));
        var prepared = options.PrepareSubmitInput!(request);
        var payload = options.SerializeSubmitInput!(prepared);

        var wire = WireRoomGatewayBinary.Deserialize<WireSubmitBattleInputReq>(payload);
        Assert.Equal(Token, wire.SessionToken);
        Assert.Equal(BattleId, wire.BattleId);
        Assert.Equal(RoomId, wire.WorldId);
        Assert.Equal(7, wire.Frame);
        Assert.Equal(123u, wire.PlayerId);
        Assert.Equal(1001, wire.InputOpCode);
        Assert.Equal(new byte[] { 0xAB }, wire.Payload);
    }

    [Fact]
    public void StatesyncInputDeserializer_MapsAllFields()
    {
        var options = Build(useFrameSyncInput: false);

        var wire = new WireSubmitBattleInputRes
        {
            Success = true,
            AcceptedFrame = 11,
            CurrentFrame = 12,
            Status = "Accepted",
            Message = "ok",
            ShouldResync = false,
            ServerTicks = 999L,
        };
        var payload = WireRoomGatewayBinary.Serialize(in wire);
        var response = options.DeserializeSubmitInputResponse!(payload);

        Assert.True(response.Accepted);
        Assert.Equal(12, response.ServerFrame);
        Assert.Equal(11, response.AcceptedFrame);
        Assert.Equal(999L, response.ServerTicks);
        Assert.False(response.ShouldResync);
    }

    [Fact]
    public void StatesyncInputDeserializer_TreatsShouldResyncAsDataNotRetry()
    {
        var options = Build(useFrameSyncInput: false);

        var wire = new WireSubmitBattleInputRes
        {
            Success = false,
            CurrentFrame = 20,
            Status = "NeedsFullState",
            Message = "resync",
            ShouldResync = true,
            ServerTicks = 1000L,
        };
        var payload = WireRoomGatewayBinary.Serialize(in wire);
        var response = options.DeserializeSubmitInputResponse!(payload);

        Assert.False(response.Accepted);
        Assert.True(response.ShouldResync);
        Assert.False(response.RetryAtAuthoritativeFrame);
    }

    [Fact]
    public void SnapshotDeserializer_DecodesWireStateSyncSnapshotPush()
    {
        var options = Build(useFrameSyncInput: false);

        var wire = new WireStateSyncSnapshotPush
        {
            WorldId = RoomId,
            Frame = 42,
            Timestamp = 1.5,
            IsFullSnapshot = true,
            Actors = new List<WireStateSyncActorSnapshot>
            {
                new() { ActorId = 1, X = 10f, Y = 0f, Z = 20f, Hp = 100f, HpMax = 100f, TeamId = 1 },
            },
        };
        var payload = WireRoomGatewayBinary.Serialize(in wire);

        var snapshot = options.DeserializeSnapshotPushed!(payload);
        var gatewaySnapshot = Assert.IsType<GatewayStateSyncSnapshot>(snapshot);

        Assert.Equal(RoomId, gatewaySnapshot.WorldId);
        Assert.Equal(42, gatewaySnapshot.Frame);
        Assert.True(gatewaySnapshot.IsFullSnapshot);
        Assert.Single(gatewaySnapshot.Actors);
        Assert.Equal(1, gatewaySnapshot.Actors[0].ActorId);
        Assert.Equal(10f, gatewaySnapshot.Actors[0].X);
    }

    [Fact]
    public void ReliableEventCursor_CallbacksAreWired()
    {
        var options = Build(useFrameSyncInput: false);

        Assert.NotNull(options.GetReliableEventEpoch);
        Assert.NotNull(options.GetReliableEventLastAcknowledgedSequence);
        Assert.Equal("epoch-1", options.GetReliableEventEpoch!());
        Assert.Equal(42L, options.GetReliableEventLastAcknowledgedSequence!());
    }

    [Fact]
    public void FramesyncMode_InputRouteAndSerializer_UseFrameSyncProtocol()
    {
        var options = Build(useFrameSyncInput: true);

        var request = new SubmitInputRequest(
            new WorldId(RoomId.ToString()),
            new PlayerInputCommand(
                new FrameIndex(3),
                new PlayerId("1"),
                opCode: 500,
                payload: new byte[] { 1, 2 }));
        var prepared = options.PrepareSubmitInput!(request);
        var payload = options.SerializeSubmitInput!(prepared);
        var wire = WireCustomBinary.DeserializeSubmitFrameInputReq(payload);

        Assert.Equal(OpCodes.SubmitFrameInput, options.OpSubmitInput);
        Assert.Equal(RoomId, wire.RoomId);
        Assert.Equal(RoomId, wire.WorldId);
        Assert.Equal(1u, wire.PlayerId);
        Assert.Equal(3, wire.Frame);
        Assert.Equal(500, wire.InputOpCode);
        Assert.Equal(new byte[] { 1, 2 }, wire.InputPayload);
    }

    [Fact]
    public void FramesyncMode_RejectedAuthoritativeFrameReasons_EnableEngineRetry()
    {
        var options = Build(useFrameSyncInput: true);

        var wire = new WireSubmitFrameInputRes(accepted: false, serverFrame: 30, reasonCode: 3);
        var payload = WireCustomBinary.Serialize(in wire);
        var response = options.DeserializeSubmitInputResponse!(payload);

        Assert.False(response.Accepted);
        Assert.True(response.RetryAtAuthoritativeFrame);
        Assert.Equal(30, response.ServerFrame);
        Assert.Equal(3, response.ReasonCode);
    }

    [Theory]
    [InlineData(3, 30, 200, 8)]
    [InlineData(3, 60, 225, 16)]
    [InlineData(3, 30, 7000, 120)]
    [InlineData(4, 30, 200, 2)]
    public void FramesyncMode_OnlyLateInputsAddMeasuredFlightToRetryLead(int reason, int tickRate, int milliseconds, int expectedLead)
    {
        var options = Build(useFrameSyncInput: true, tickRate: tickRate);
        var wire = new WireSubmitFrameInputRes(accepted: false, serverFrame: 30, reasonCode: reason);
        var response = options.DeserializeSubmitInputResponse!(WireCustomBinary.Serialize(in wire));
        Assert.Equal(expectedLead, options.ResolveSubmitInputRetryFrameLead(response, TimeSpan.FromMilliseconds(milliseconds)));
        Assert.Null(Build(useFrameSyncInput: false).ResolveSubmitInputRetryFrameLead);
    }

    [Theory]
    [InlineData(0, 0, 103)]
    [InlineData(0, 500, 103)]
    [InlineData(50, 0, 104)]
    [InlineData(100, 0, 105)]
    [InlineData(500, 0, 109)]
    public void FramesyncMode_InitialLead_UsesOutboundAndRemainsBounded(int sendMs, int receiveMs, int expected)
    {
        var timing = new MobaFrameInputTiming();
        Assert.Equal(expected, timing.ResolveTarget(103, 100, 100, 30, Stopwatch.Frequency,
            Profile(sendMs), Profile(receiveMs)));
    }

    [Fact]
    public void FramesyncMode_InitialLead_UsesResponseReadyTimeAndResetsAfterSwitch()
    {
        var timing = new MobaFrameInputTiming();
        var sent = Stopwatch.Frequency;
        var ready = sent + Stopwatch.Frequency / 10;
        var now = ready + Stopwatch.Frequency / 5;
        timing.Observe(103, new NetworkSubmitInputAttempt(0, sent, now,
            new NetworkSubmitInputResponse(false, 105, 3, true), ready));
        Assert.Equal(113, timing.ResolveTarget(110, 107, 107, 30, now, default, default));
        Assert.Equal(200d, timing.GetDiagnostics().First!.Value.ResponseContinuationMs.GetValueOrDefault(), 2);
        Assert.Equal(111, timing.ResolveTarget(110, 107, 107, 30, now, Profile(50, 10), default));
        timing.Observe(104, new NetworkSubmitInputAttempt(0, sent + 1, now + 1,
            new NetworkSubmitInputResponse(true, 118, 0, false)));
        Assert.Equal(111, timing.ResolveTarget(110, 107, 107, 30, now + 2, Profile(50, 10), default));
        Assert.Null(Build(useFrameSyncInput: false, timing: timing).ObserveSubmitInputAttempt);
    }

    [Fact]
    public void FramesyncMode_InitialLead_UsesSettlementArrivalWithoutAnAckAfterOutboundSwitch()
    {
        var timing = new MobaFrameInputTiming();
        var arrival = Stopwatch.Frequency;
        timing.ObserveLiveSettlement(419, arrival);
        timing.ObserveLiveSettlement(419, arrival + Stopwatch.Frequency / 10);
        var now = arrival + Stopwatch.Frequency * 144 / 1000;
        Assert.Equal(428, timing.ResolveTarget(423, 420, 419, 30, now, Profile(50), default));
        Assert.Equal(426, timing.ResolveTarget(423, 420, 419, 30, now, default, default));
    }

    [Fact]
    public void FramesyncMode_InitialLead_DoesNotClampCalibratedTargetToStaleLocalFrames()
    {
        var timing = new MobaFrameInputTiming();
        var start = Stopwatch.Frequency;
        Assert.Equal(520, timing.ResolveTarget(518, 515, 515, 30, start, Profile(100), default));
        timing.Observe(505, new NetworkSubmitInputAttempt(0, start + 1, start + Stopwatch.Frequency / 10,
            new NetworkSubmitInputResponse(true, 503, 0, false), start + Stopwatch.Frequency / 10));
        var now = start + Stopwatch.Frequency * 135 / 100;
        Assert.Equal(545, timing.ResolveTarget(518, 515, 515, 30, now, Profile(100), default));
        Assert.Equal(520, timing.ResolveTarget(518, 515, 515, 30, now + Stopwatch.Frequency, Profile(100), default));
    }

    [Fact]
    public void FramesyncMode_InitialLead_DoesNotAddOutboundTwiceToAnAlreadyFutureTarget()
    {
        var timing = new MobaFrameInputTiming();
        Assert.Equal(110, timing.ResolveTarget(110, 107, 100, 30, Stopwatch.Frequency, Profile(100), default));
    }

    [Fact]
    public void FramesyncMode_InitialLead_DoesNotUseAnExpiredAuthoritySample()
    {
        var timing = new MobaFrameInputTiming();
        var sent = Stopwatch.Frequency;
        timing.Observe(103, new NetworkSubmitInputAttempt(0, sent, sent + 1,
            new NetworkSubmitInputResponse(true, 101, 0, false)));
        Assert.Equal(103, timing.ResolveTarget(103, 100, 100, 30, sent * 4, default, default));
    }

    private static NetworkConditionProfile Profile(int delayMs, int jitterMs = 0) =>
        new NetworkConditionProfile(delayMs, jitterMs, 0, 0, 0);

    [Fact]
    public async Task FramesyncMode_DelayedTcpInput_RetriesPastTheServerFrame()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var timing = new MobaFrameInputTiming();
        var options = Build(useFrameSyncInput: true, timing: timing);
        options.Host = IPAddress.Loopback.ToString();
        options.Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        options.OpRenewSession = 0;
        options.OpPostAuthentication = 0;
        using var transport = new NetworkTransport(options);
        transport.Connect();
        using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
        using var stream = peer.GetStream();
        var authorityClock = Stopwatch.StartNew();
        var request = new SubmitInputRequest(new WorldId(RoomId.ToString()),
            new PlayerInputCommand(new FrameIndex(3), new PlayerId("1"), 500, new byte[] { 1, 2 }));
        var resultTask = transport.SendInputAsync(request, TimeSpan.FromSeconds(6), timeout.Token);
        var decoder = options.FrameCodec.CreateDecoder();
        var readBuffer = new byte[1024];
        var firstServerFrame = 0;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            NetworkPacketHeader header;
            ArraySegment<byte> payload;
            while (!decoder.TryRead(out header, out payload))
            {
                var read = stream.ReadAsync(readBuffer.AsMemory(), timeout.Token).AsTask();
                while (!read.IsCompleted)
                {
                    transport.Tick(0.005f);
                    await Task.WhenAny(read, Task.Delay(5, timeout.Token));
                }
                var count = await read;
                Assert.True(count > 0);
                decoder.Append(new ArraySegment<byte>(readBuffer, 0, count));
            }

            Assert.Equal(options.OpSubmitInput, header.OpCode);
            var input = WireCustomBinary.DeserializeSubmitFrameInputReq(payload);
            Assert.Equal(new byte[] { 1, 2 }, input.InputPayload);
            await Task.Delay(160, timeout.Token);
            var serverFrame = (int)(authorityClock.Elapsed.TotalSeconds * 30);
            var accepted = input.Frame > serverFrame && input.Frame <= serverFrame + 120;
            if (attempt == 0)
            {
                Assert.False(accepted);
                firstServerFrame = serverFrame;
            }
            else
            {
                Assert.True(firstServerFrame + options.SubmitInputRetryFrameLead <= serverFrame);
                Assert.True(accepted);
            }

            var response = new WireSubmitFrameInputRes(accepted, serverFrame, accepted ? 0 : 3);
            var body = WireCustomBinary.Serialize(in response);
            if (options.ResponseEnvelopeCodec is IRequestResponseEnvelopeEncoder envelope)
                body = envelope.EncodeSuccess(header.OpCode, header.Seq, body);
            var reply = options.FrameCodec.Encode(new NetworkPacketHeader(
                NetworkPacketFlags.Response, header.OpCode, header.Seq, (uint)body.Count), body);
            await stream.WriteAsync(reply.AsMemory(), timeout.Token);
        }

        while (!resultTask.IsCompleted)
        {
            transport.Tick(0.005f);
            await Task.Delay(5, timeout.Token);
        }
        Assert.True((await resultTask).Accepted);
        var diagnostics = timing.GetDiagnostics();
        Assert.Equal(3, diagnostics.First!.Value.TargetFrame);
        Assert.Equal(firstServerFrame, diagnostics.First.Value.ServerFrame);
        Assert.True(diagnostics.First.Value.LateFrames > 0);
        Assert.NotNull(diagnostics.First.Value.ResponseContinuationMs);
        Assert.True(diagnostics.First.Value.ResponseContinuationMs >= 0);
        Assert.True(diagnostics.Retry!.Value.Accepted);
        Assert.Equal(1, diagnostics.FirstLate);
        Assert.Equal(1, diagnostics.RetryAccepted);
    }
}
