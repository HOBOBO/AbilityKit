using System;
using System.Collections.Generic;
using AbilityKit.Game.Flow;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Protocol;
using AbilityKit.Network.Runtime;
using AbilityKit.Network.Runtime.Conditioning;
using Xunit;

namespace AbilityKit.Demo.Moba.NetworkCondition.Tests;

public sealed class NetworkConditionControllerTests
{
    [Fact]
    public void AttachIsPassiveUntilProfileIsAppliedAndDisableRestoresPipeline()
    {
        var transports = new List<MemoryTransport>();
        using var manager = CreateManager(transports);
        var controller = new NetworkConditionController();

        Assert.True(controller.Attach(manager));
        manager.Open("localhost", 1);

        Assert.False(controller.IsEnabled);
        Assert.Null(controller.Middleware);
        Assert.Equal(1, manager.Pipeline.Count);

        controller.ApplyPreset(NetworkConditionPreset.Mobile4G);
        var firstMiddleware = controller.Middleware;

        Assert.True(controller.IsEnabled);
        Assert.NotNull(firstMiddleware);
        Assert.Equal(2, manager.Pipeline.Count);
        Assert.Equal(NetworkConditionProfile.Mobile4G.BaseLatencyMs, controller.ActiveProfile.BaseLatencyMs);

        controller.ApplyProfile(NetworkConditionProfile.LimitedBandwidth);

        Assert.NotSame(firstMiddleware, controller.Middleware);
        Assert.Equal(2, manager.Pipeline.Count);
        Assert.Equal(128, controller.ActiveProfile.BandwidthKbps);

        controller.Disable();

        Assert.False(controller.IsEnabled);
        Assert.Null(controller.Middleware);
        Assert.Equal(1, manager.Pipeline.Count);
    }

    [Fact]
    public void ScopedScenarioAffectsOnlyMatchingDirectionAndOpcodeInConnectionPipeline()
    {
        const uint affectedOpcode = 42;
        const uint otherOpcode = 43;
        var transports = new List<MemoryTransport>();
        using var manager = CreateManager(transports);
        var controller = new NetworkConditionController();
        Assert.False(controller.IsAttached);
        Assert.True(controller.Attach(manager));
        Assert.True(controller.IsAttached);
        manager.Open("localhost", 1);

        var payload = new ArraySegment<byte>(new byte[] { 1 });
        manager.Send(affectedOpcode, payload, seq: 11);
        var inboundFrame = transports[0].LastSent;

        var scenario = new NetworkConditionScenario(NetworkConditionProfile.Ideal,
            new NetworkConditionScenario.Phase(0, long.MaxValue,
                new NetworkConditionProfile(0, 0, 1, 0, 0), NetworkConditionDirection.Inbound, affectedOpcode),
            new NetworkConditionScenario.Phase(0, long.MaxValue,
                new NetworkConditionProfile(125, 0, 0, 0, 0), NetworkConditionDirection.Outbound, affectedOpcode));
        controller.ApplyScenario(scenario, 123);
        Assert.Equal(123, controller.Seed);
        Assert.Equal(123, controller.Middleware.Seed);
        Assert.Same(scenario, controller.ActiveScenario);

        transports[0].Receive(inboundFrame);
        manager.Send(affectedOpcode, payload, seq: 12);
        manager.Send(otherOpcode, payload, seq: 13);
        manager.Tick(0f);

        var decisions = controller.SnapshotDecisions();
        var dropped = Assert.Single(decisions, decision => decision.Inbound);
        Assert.Equal(affectedOpcode, dropped.OpCode);
        Assert.Equal(11u, dropped.Sequence);
        Assert.Equal(NetworkConditionDropReason.RandomLoss, dropped.DropReason);
        var delayed = Assert.Single(decisions, decision => !decision.Inbound && decision.OpCode == affectedOpcode);
        Assert.Equal(125L, delayed.DeliverAtMs - delayed.ObservedAtMs);
        var unaffected = Assert.Single(decisions, decision => decision.OpCode == otherOpcode);
        Assert.False(unaffected.Dropped);
        Assert.Equal(unaffected.ObservedAtMs, unaffected.DeliverAtMs);

        controller.Detach();
        Assert.False(controller.IsAttached);
        Assert.Empty(controller.SnapshotDecisions());
    }

    [Fact]
    public void ConnectionTickDeliversOutboundAndInboundAfterTheirOwnDelay()
    {
        var transports = new List<MemoryTransport>();
        using var manager = CreateManager(transports);
        var controller = new NetworkConditionController();
        Assert.True(controller.Attach(manager));
        manager.Open("localhost", 1);

        const uint opcode = 42;
        var payload = new ArraySegment<byte>(new byte[] { 1 });
        var received = new List<uint>();
        manager.PacketReceived += (_, seq, _) => received.Add(seq);
        manager.Send(opcode, payload, seq: 11);
        var transport = transports[0];
        var inboundFrame = transport.LastSent;

        controller.ApplyScenario(new NetworkConditionScenario(NetworkConditionProfile.Ideal,
            new NetworkConditionScenario.Phase(0, long.MaxValue, new NetworkConditionProfile(100, 0, 0, 0, 0), NetworkConditionDirection.Outbound),
            new NetworkConditionScenario.Phase(0, long.MaxValue, new NetworkConditionProfile(220, 0, 0, 0, 0), NetworkConditionDirection.Inbound)));
        manager.Send(opcode, payload, seq: 12);
        transport.Receive(inboundFrame);

        var outbound = Assert.Single(controller.SnapshotDecisions(), decision => !decision.Inbound);
        var inbound = Assert.Single(controller.SnapshotDecisions(), decision => decision.Inbound);
        controller.Middleware!.Advance(outbound.DeliverAtMs - 1);
        Assert.Same(inboundFrame.Array, transport.LastSent.Array);
        Assert.Empty(received);

        Assert.Null(controller.Middleware.GetLastOutboundScheduleOverrunMs());
        controller.Middleware.Advance(outbound.DeliverAtMs + 37);
        Assert.NotSame(inboundFrame.Array, transport.LastSent.Array);
        Assert.Empty(received);
        Assert.Equal(137L, controller.Middleware.GetLastDeliveryDelays().OutboundMs);
        Assert.Equal(37L, controller.Middleware.GetLastOutboundScheduleOverrunMs());
        controller.Middleware.Advance(inbound.DeliverAtMs - 1);
        Assert.Empty(received);
        Assert.True(SpinWait.SpinUntil(() =>
        {
            manager.Tick(0f);
            return received.Count != 0;
        }, TimeSpan.FromSeconds(3)));
        Assert.Equal(new uint[] { 11 }, received);
        Assert.True(controller.Middleware.GetLastDeliveryDelays().InboundMs >= 220);
        Assert.Equal(0, controller.GetStats().PendingCount);
    }

    [Fact]
    public void AnInFlightPipelineCanSwitchRulesAndJitterDoesNotReorderPackets()
    {
        var transports = new List<MemoryTransport>();
        using var manager = CreateManager(transports);
        var controller = new NetworkConditionController();
        controller.Attach(manager);
        manager.Open("localhost", 1);
        var switched = false;
        manager.Pipeline!.Add(new SwitchOnFirstSend(() =>
        {
            controller.ApplyProfile(new NetworkConditionProfile(180, 120, 0, 0, 0), seed: 7);
            switched = true;
        }));
        var payload = new ArraySegment<byte>(new byte[] { 1 });
        manager.Send(42, payload, seq: 1);
        Assert.True(switched);
        var firstFrame = transports[0].LastSent;
        Assert.NotNull(firstFrame.Array);

        for (uint seq = 2; seq <= 16; seq++) manager.Send(42, payload, seq: seq);
        var decisions = controller.SnapshotDecisions();
        Assert.Equal(15, decisions.Length);
        for (int index = 1; index < decisions.Length; index++)
            Assert.True(decisions[index - 1].DeliverAtMs <= decisions[index].DeliverAtMs);
        Assert.Same(firstFrame.Array, transports[0].LastSent.Array);
        var deliveries = new List<uint>();
        manager.PacketReceived += (_, seq, _) => deliveries.Add(seq);
        var sentFrames = new List<ArraySegment<byte>>();
        transports[0].FrameSent = sentFrames.Add;
        var middleware = controller.Middleware!;
        middleware.Advance(decisions[^1].DeliverAtMs);
        foreach (var frame in sentFrames) transports[0].Receive(frame);
        var inbound = controller.SnapshotDecisions();
        middleware.Advance(inbound[^1].DeliverAtMs);
        Assert.Equal(Enumerable.Range(2, 15).Select(seq => (uint)seq), deliveries);
        Assert.Equal(0, controller.GetStats().PendingCount);
    }

    [Fact]
    public void LiveRuleUpdateRetainsPendingPacketsAndAppliesNewDelay()
    {
        var transports = new List<MemoryTransport>();
        using var manager = CreateManager(transports);
        var controller = new NetworkConditionController();
        Assert.True(controller.Attach(manager));
        manager.Open("localhost", 1);

        var payload = new ArraySegment<byte>(new byte[] { 1 });
        var sent = new List<ArraySegment<byte>>();
        transports[0].FrameSent = sent.Add;
        var received = new List<uint>();
        manager.PacketReceived += (_, seq, _) => received.Add(seq);

        controller.UpdateProfile(new NetworkConditionProfile(100, 0, 0, 0, 0), 1);
        var middleware = controller.Middleware!;
        manager.Send(42, payload, seq: 1);
        var original = Assert.Single(controller.SnapshotDecisions());

        controller.UpdateProfile(new NetworkConditionProfile(600, 0, 0, 0, 0), 2);
        Assert.Same(middleware, controller.Middleware);
        manager.Send(42, payload, seq: 2);
        var updated = controller.SnapshotDecisions()[1];
        Assert.Equal(600L, updated.DeliverAtMs - updated.ObservedAtMs);
        Assert.Equal(original.DeliverAtMs, controller.SnapshotDecisions()[0].DeliverAtMs);

        controller.UpdateProfile(NetworkConditionProfile.Ideal, 3);
        manager.Send(42, payload, seq: 3);
        Assert.Empty(sent);
        middleware.Advance(original.DeliverAtMs);
        Assert.Single(sent);
        middleware.Advance(controller.SnapshotDecisions()[2].DeliverAtMs);
        Assert.Equal(3, sent.Count);
        foreach (var frame in sent) transports[0].Receive(frame);
        Assert.Equal(new uint[] { 1, 2, 3 }, received);
        Assert.Equal(0, controller.GetStats().PendingCount);
    }

    [Fact]
    public void ReconnectInstallsEnabledConditioningIntoReplacementPipeline()
    {
        var transports = new List<MemoryTransport>();
        using var manager = CreateManager(transports);
        var controller = new NetworkConditionController();
        controller.ApplyPreset(NetworkConditionPreset.PoorWifi);
        controller.Attach(manager);

        manager.Open("localhost", 1);
        var firstPipeline = manager.Pipeline;
        var firstMiddleware = controller.Middleware;

        transports[0].DisconnectFromRemote();
        manager.Tick(0f);

        Assert.Equal(2, transports.Count);
        Assert.NotSame(firstPipeline, manager.Pipeline);
        Assert.NotSame(firstMiddleware, controller.Middleware);
        Assert.Equal(2, manager.Pipeline.Count);
        Assert.True(controller.IsEnabled);
    }

    [Fact]
    public void DetachUnsubscribesAndRemovesInstalledMiddleware()
    {
        var transports = new List<MemoryTransport>();
        using var manager = CreateManager(transports);
        var controller = new NetworkConditionController();
        controller.ApplyPreset(NetworkConditionPreset.Lan);
        controller.Attach(manager);
        manager.Open("localhost", 1);

        controller.Detach();

        Assert.Null(controller.Middleware);
        Assert.Equal(1, manager.Pipeline.Count);

        transports[0].DisconnectFromRemote();
        manager.Tick(0f);

        Assert.Equal(1, manager.Pipeline.Count);
        Assert.Null(controller.Middleware);
    }

    [Fact]
    public void LiveScenarioSwitchKeepsQueuedInputsAndSnapshotsInOrderAcrossBothChanges()
    {
        var transports = new List<MemoryTransport>();
        using var manager = CreateManager(transports);
        var controller = new NetworkConditionController();
        controller.Attach(manager);
        manager.Open("localhost", 1);
        var outbound = new List<uint>();
        var inbound = new List<uint>();
        var payload = new ArraySegment<byte>(new byte[] { 1 });
        foreach (var (sequence, delay) in new[] { (1u, 40), (2u, 490), (3u, 40) })
        {
            var scenario = new NetworkConditionScenario(NetworkConditionProfile.Ideal,
                new NetworkConditionScenario.Phase(0, long.MaxValue, new NetworkConditionProfile(180, 0, 0, 0, 0), NetworkConditionDirection.Outbound),
                new NetworkConditionScenario.Phase(0, long.MaxValue, new NetworkConditionProfile(delay, 0, 0, 0, 0), NetworkConditionDirection.Inbound));
            controller.UpdateScenario(scenario, 41);
            var middleware = controller.Middleware!;
            var header = new NetworkPacketHeader(NetworkPacketFlags.None, 1, sequence, 1);
            middleware.OnOutbound(null!, header, payload, (_, _) => outbound.Add(sequence));
            middleware.OnInbound(null!, header, payload, (_, _) => inbound.Add(sequence));
            Assert.Same(scenario, controller.ActiveScenario);
            Assert.Equal(delay, middleware.GetConfiguredBaseLatencyMs(true, 1));
        }
        Assert.Equal(6, controller.GetStats().PendingCount);
        controller.Middleware!.Advance(long.MaxValue);
        Assert.Equal(new uint[] { 1, 2, 3 }, outbound);
        Assert.Equal(new uint[] { 1, 2, 3 }, inbound);
        Assert.Equal(0, controller.GetStats().PendingCount);
    }

    [Fact]
    public void ProfileSwitchDiscardsOldPendingPacketsAndScenarioSurvivesReconnect()
    {
        var transports = new List<MemoryTransport>();
        using var manager = CreateManager(transports);
        var controller = new NetworkConditionController();
        controller.Attach(manager);
        manager.Open("localhost", 1);
        controller.ApplyProfile(new NetworkConditionProfile(1000, 0, 0, 0, 0));
        var previous = controller.Middleware;
        var delivered = 0;
        var header = new NetworkPacketHeader(NetworkPacketFlags.None, 1, 1, 1);
        previous.OnOutbound(null!, header, new ArraySegment<byte>(new byte[] { 1 }), (_, _) => delivered++);
        Assert.Equal(1, previous.GetStats().PendingCount);

        var scenario = new NetworkConditionScenario(NetworkConditionProfile.Ideal,
            new NetworkConditionScenario.Phase(0, 100, new NetworkConditionProfile(0, 0, 1, 0, 0)));
        controller.ApplyScenario(scenario);
        Assert.Equal(0, previous.GetStats().PendingCount);
        previous.Advance(long.MaxValue);
        Assert.Equal(0, delivered);

        transports[0].DisconnectFromRemote();
        manager.Tick(0f);
        Assert.NotSame(previous, controller.Middleware);
        Assert.True(controller.IsEnabled);
    }

    [Fact]
    public void DiagnosticTargetsRequireOptInAndKeepSimulationIsolated()
    {
        var transports = new List<MemoryTransport>();
        using var firstManager = CreateManager(transports);
        using var secondManager = CreateManager(new List<MemoryTransport>());
        var first = new NetworkConditionController();
        var second = new NetworkConditionBinding();
        try
        {
            Assert.True(first.AttachForDiagnostics(firstManager, "连接一"));
            Assert.True(first.AttachForDiagnostics(firstManager, "连接一"));
            Assert.True(second.Attach(secondManager));
            Assert.Single(NetworkConditionBinding.SnapshotDiagnosticTargets(), target => ReferenceEquals(target, first));
            Assert.DoesNotContain(second, NetworkConditionBinding.SnapshotDiagnosticTargets());
            Assert.True(second.AttachForDiagnostics(secondManager, "连接二"));
            var attachmentVersion = first.AttachmentVersion;

            firstManager.Open("localhost", 1);
            secondManager.Open("localhost", 2);
            first.ApplyProfile(NetworkConditionProfile.PoorWifi, seed: 42);
            Assert.True(first.HasPipeline);
            Assert.NotNull(first.Middleware);
            Assert.False(second.IsEnabled);
            Assert.Null(second.Middleware);

            transports[0].DisconnectFromRemote();
            firstManager.Tick(0f);
            Assert.Equal(attachmentVersion, first.AttachmentVersion);
            Assert.Contains(first, NetworkConditionBinding.SnapshotDiagnosticTargets());
            Assert.NotNull(first.Middleware);
            Assert.Equal(42, first.Seed);

            first.Detach();
            Assert.DoesNotContain(first, NetworkConditionBinding.SnapshotDiagnosticTargets());
            Assert.Contains(second, NetworkConditionBinding.SnapshotDiagnosticTargets());
        }
        finally
        {
            first.Detach();
            second.Detach();
        }
    }

    private static ConnectionManager CreateManager(ICollection<MemoryTransport> transports)
    {
        var options = new ConnectionOptions
        {
            FrameCodec = LengthPrefixedFrameCodec.Instance,
            HeartbeatInterval = TimeSpan.Zero,
            HeartbeatTimeout = TimeSpan.Zero,
            ReconnectInitialDelay = TimeSpan.Zero,
            ReconnectMaxDelay = TimeSpan.Zero,
        };

        return new ConnectionManager(
            () =>
            {
                var transport = new MemoryTransport();
                transports.Add(transport);
                return transport;
            },
            options);
    }

    private sealed class SwitchOnFirstSend : INetworkMiddleware
    {
        private Action? _switch;

        public SwitchOnFirstSend(Action action) => _switch = action;

        public void OnInbound(ISessionContext context, NetworkPacketHeader header, ArraySegment<byte> payload,
            Action<NetworkPacketHeader, ArraySegment<byte>> next) => next(header, payload);

        public void OnOutbound(ISessionContext context, NetworkPacketHeader header, ArraySegment<byte> payload,
            Action<NetworkPacketHeader, ArraySegment<byte>> next)
        {
            var action = _switch;
            _switch = null;
            action?.Invoke();
            next(header, payload);
        }
    }

    private sealed class MemoryTransport : ITransport
    {
        public bool IsConnected { get; private set; }
        public ArraySegment<byte> LastSent { get; private set; }
        public Action<ArraySegment<byte>>? FrameSent { get; set; }

        public event Action? Connected;
        public event Action? Disconnected;
#pragma warning disable CS0067
        public event Action<Exception>? Error;
#pragma warning restore CS0067
        public event Action<ArraySegment<byte>>? BytesReceived;

        public void Connect(string host, int port)
        {
            IsConnected = true;
            Connected?.Invoke();
        }

        public void Close()
        {
            IsConnected = false;
        }

        public void Send(ArraySegment<byte> bytes)
        {
            LastSent = new ArraySegment<byte>(bytes.AsSpan().ToArray());
            FrameSent?.Invoke(LastSent);
        }

        public void Receive(ArraySegment<byte> bytes) => BytesReceived?.Invoke(bytes);

        public void DisconnectFromRemote()
        {
            IsConnected = false;
            Disconnected?.Invoke();
        }

        public void Dispose()
        {
            IsConnected = false;
        }
    }
}
