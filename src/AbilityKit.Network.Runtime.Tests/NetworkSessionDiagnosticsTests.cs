using System;
using System.Diagnostics;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Protocol;
using AbilityKit.Network.Runtime;
using Xunit;
using Xunit.Abstractions;

namespace AbilityKit.Network.Runtime.Tests;

public sealed class NetworkSessionDiagnosticsTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(50, false)]
    [InlineData(50, true)]
    public async Task Pre_dispatch_timing_follows_the_matching_response_not_callback_order(
        int holdMilliseconds, bool cancelQueued)
    {
        var transport = new TestTransport();
        var io = new ManualSessionDispatcher();
        var callbacks = new TimedCallbackDispatcher();
        using var connection = new ConnectionManager(() => transport, null, callbacks, io);
        using var client = new RequestClient(connection, RawRequestResponseEnvelopeCodec.Instance);
        connection.Open("127.0.0.1", 4000);
        transport.RaiseConnected();
        io.Drain();
        callbacks.Queue.Drain();
        using var cancellation = new CancellationTokenSource();
        var decoder = LengthPrefixedFrameCodec.Instance.CreateDecoder();
        var first = Send(cancellation.Token);
        var second = Send(default);
        Assert.NotEqual(first.Header.Seq, second.Header.Seq);
        var secondWindow = Receive(second.Header, 22);
        var firstWindow = Receive(first.Header, 11);
        Assert.False(first.Request.IsCompleted);
        Assert.False(second.Request.IsCompleted);
        Assert.Null(callbacks.Current);
        if (cancelQueued) cancellation.Cancel();
        var holdStart = Stopwatch.GetTimestamp();
        if (holdMilliseconds > 0) await Task.Delay(holdMilliseconds);
        var holdEnd = Stopwatch.GetTimestamp();
        callbacks.Queue.RunNext();
        Assert.NotNull(second.Sample.Dispatch);
        var secondBody = await second.Request;
        Check(second.Sample, secondWindow, Stopwatch.GetTimestamp());
        Assert.Equal(new byte[] { 22 }, secondBody.ToArray());
        Assert.Null(first.Sample.Dispatch);
        Assert.Null(callbacks.Current);
        callbacks.Queue.RunNext();
        Assert.Null(callbacks.Current);
        if (cancelQueued)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.Request);
            Assert.Null(first.Sample.Dispatch);
            Assert.Equal(0, first.Sample.Ready);
        }
        else
        {
            var firstBody = await first.Request;
            Check(first.Sample, firstWindow, Stopwatch.GetTimestamp());
            Assert.Equal(new byte[] { 11 }, firstBody.ToArray());
            Assert.True(second.Sample.Ready <= first.Sample.Dispatch!.Value.Started);
        }

        (NetworkPacketHeader Header, Task<ArraySegment<byte>> Request, RequestSample Sample) Send(CancellationToken token)
        {
            var sample = new RequestSample();
            var task = client.SendRequestAsync(42, new ArraySegment<byte>(new byte[] { 1 }),
                TimeSpan.FromSeconds(5), token, ready =>
                {
                    sample.Dispatch = callbacks.Current;
                    sample.Ready = ready;
                });
            decoder.Append(transport.LastSent!.Value);
            Assert.True(decoder.TryRead(out var header, out _));
            return (header, task, sample);
        }

        (long Received, long BeforeDecode, long AfterDecode) Receive(NetworkPacketHeader sent, byte body)
        {
            var response = new NetworkPacketHeader(NetworkPacketFlags.Response, sent.OpCode, sent.Seq, 1);
            var frame = LengthPrefixedFrameCodec.Instance.Encode(response, new ArraySegment<byte>(new[] { body }));
            var received = Stopwatch.GetTimestamp();
            transport.Receive(frame);
            var beforeDecode = Stopwatch.GetTimestamp();
            io.Drain();
            return (received, beforeDecode, Stopwatch.GetTimestamp());
        }

        void Check(RequestSample sample, (long Received, long BeforeDecode, long AfterDecode) window, long resumed)
        {
            Assert.NotNull(sample.Dispatch);
            var (posted, started) = sample.Dispatch.Value;
            Assert.InRange(posted, window.BeforeDecode, window.AfterDecode);
            Assert.True(sample.Sent <= window.Received && posted <= holdStart && holdEnd <= started);
            Assert.InRange(sample.Ready, started, resumed);
            Assert.True(started - posted >= holdEnd - holdStart);
            var sendToReceive = window.Received - sample.Sent;
            var receiveToPost = posted - window.Received;
            var queue = started - posted;
            var complete = sample.Ready - started;
            var continuation = resumed - sample.Ready;
            Assert.Equal(resumed - sample.Sent, sendToReceive + receiveToPost + queue + complete + continuation);
            var milliseconds = 1000d / Stopwatch.Frequency;
            output.WriteLine("hold={0}ms send_to_receive={1:F3}ms receive_to_post={2:F3}ms queue={3:F3}ms callback_to_ready={4:F3}ms ready_to_resume={5:F3}ms",
                holdMilliseconds, sendToReceive * milliseconds, receiveToPost * milliseconds, queue * milliseconds,
                complete * milliseconds, continuation * milliseconds);
        }
    }

    private sealed class RequestSample
    {
        internal readonly long Sent = Stopwatch.GetTimestamp();
        internal (long Posted, long Started)? Dispatch;
        internal long Ready;
    }

    private sealed class TimedCallbackDispatcher : IDispatcher
    {
        internal ManualSessionDispatcher Queue { get; } = new();
        internal (long Posted, long Started)? Current { get; private set; }

        public void Post(Action action)
        {
            var posted = Stopwatch.GetTimestamp();
            Queue.Post(() =>
            {
                var previous = Current;
                Current = (posted, Stopwatch.GetTimestamp());
                try { action(); }
                finally { Current = previous; }
            });
        }
    }

    [Fact]
    public async Task Decoded_response_waits_for_callback_dispatch_before_request_completion()
    {
        var transport = new TestTransport();
        var io = new ManualSessionDispatcher();
        var callbacks = new ManualSessionDispatcher();
        using var connection = new ConnectionManager(() => transport, null, callbacks, io);
        using var client = new RequestClient(connection, RawRequestResponseEnvelopeCodec.Instance);
        connection.Open("127.0.0.1", 4000);
        transport.RaiseConnected();
        io.Drain();
        callbacks.Drain();
        long ready = 0;
        var request = client.SendRequestAsync(42, new ArraySegment<byte>(new byte[] { 1 }),
            TimeSpan.FromSeconds(5), default, timestamp => ready = timestamp);
        var decoder = LengthPrefixedFrameCodec.Instance.CreateDecoder();
        decoder.Append(transport.LastSent!.Value);
        Assert.True(decoder.TryRead(out var sent, out _));
        var response = new NetworkPacketHeader(NetworkPacketFlags.Response, sent.OpCode, sent.Seq, 1);
        transport.Receive(LengthPrefixedFrameCodec.Instance.Encode(response, new ArraySegment<byte>(new byte[] { 7 })));
        io.Drain();
        Assert.False(request.IsCompleted);
        Assert.Equal(0, ready);
        var beforeDispatch = System.Diagnostics.Stopwatch.GetTimestamp();
        callbacks.Drain();
        Assert.True(ready >= beforeDispatch);
        Assert.Equal(new byte[] { 7 }, (await request).ToArray());
    }

    [Fact]
    public void CountersTrackFramedBytesAndCompletePacketsAcrossPartialReceives()
    {
        var transport = new TestTransport();
        using var session = new NetworkSession(transport);
        var received = 0;
        session.PacketReceived += (_, _, _) => received++;
        session.Start();

        session.Send(42, new ArraySegment<byte>(new byte[] { 1, 2, 3 }));
        var outbound = transport.LastSent!.Value;
        Assert.Equal(outbound.Count, session.BytesSentCount);
        Assert.Equal(1, session.PacketsSentCount);

        var split = outbound.Count / 2;
        transport.Receive(new ArraySegment<byte>(outbound.Array!, outbound.Offset, split));
        Assert.Equal(0, received);
        Assert.Equal(split, session.BytesReceivedCount);
        Assert.Equal(0, session.PacketsReceivedCount);

        transport.Receive(new ArraySegment<byte>(outbound.Array!, outbound.Offset + split, outbound.Count - split));
        Assert.Equal(1, received);
        Assert.Equal(outbound.Count, session.BytesReceivedCount);
        Assert.Equal(1, session.PacketsReceivedCount);
    }

    [Fact]
    public void StopAndStart_DropsOldIoBeforeDecodingAndKeepsNewFrame()
    {
        var transport = new TestTransport();
        var io = new ManualSessionDispatcher();
        using var session = new NetworkSession(transport, InlineDispatcher.Instance, io);
        var packets = new List<uint>();
        session.PacketReceived += (opcode, _, _) => packets.Add(opcode);

        session.Start();
        transport.Receive(Frame(NetworkPacketFlags.Response, 10));
        session.Stop();
        session.Start();
        var current = Frame(NetworkPacketFlags.Response, 11);
        transport.Receive(current);
        io.Drain();

        Assert.Equal(new uint[] { 11 }, packets);
        Assert.Equal(current.Count, session.BytesReceivedCount);
        Assert.Equal(1, session.PacketsReceivedCount);
    }

    [Fact]
    public void StopAndStart_DropsOldNotificationsButDeliversCurrentCallbacks()
    {
        var transport = new TestTransport();
        var callbacks = new ManualSessionDispatcher();
        using var session = new NetworkSession(transport, callbacks, InlineDispatcher.Instance);
        var delivered = new List<string>();
        session.Connected += () => delivered.Add("connected");
        session.Disconnected += () => delivered.Add("disconnected");
        session.Error += error => delivered.Add(error.Message);
        session.PacketReceived += (opcode, _, _) => delivered.Add($"packet:{opcode}");
        session.ServerPushReceived += (opcode, _) => delivered.Add($"push:{opcode}");

        session.Start();
        transport.RaiseConnected();
        transport.Receive(Frame(NetworkPacketFlags.Response, 10));
        transport.Receive(Frame(NetworkPacketFlags.ServerPush, 11));
        transport.RaiseError("old error");
        transport.RaiseDisconnected();
        session.Stop();
        session.Start();
        transport.RaiseConnected();
        transport.Receive(Frame(NetworkPacketFlags.Response, 20));
        transport.Receive(Frame(NetworkPacketFlags.ServerPush, 21));
        transport.RaiseError("current error");
        transport.RaiseDisconnected();

        callbacks.Drain();
        Assert.Equal(new[] { "connected", "packet:20", "push:21", "current error", "disconnected" }, delivered);
    }

    [Fact]
    public void StopAndStart_DoesNotKeepPartialFrameFromPreviousDecoder()
    {
        var transport = new TestTransport();
        using var session = new NetworkSession(transport);
        var packets = new List<uint>();
        session.PacketReceived += (opcode, _, _) => packets.Add(opcode);
        var partial = Frame(NetworkPacketFlags.Response, 10);

        session.Start();
        transport.Receive(new ArraySegment<byte>(partial.Array!, partial.Offset, 3));
        session.Stop();
        session.Start();
        transport.Receive(Frame(NetworkPacketFlags.Response, 11));

        Assert.Equal(new uint[] { 11 }, packets);
    }

    [Fact]
    public void Dispose_InvalidatesPendingCallbacksAndDisposesTransportOnce()
    {
        var transport = new TestTransport();
        var callbacks = new ManualSessionDispatcher();
        var session = new NetworkSession(transport, callbacks, InlineDispatcher.Instance);
        var connected = 0;
        session.Connected += () => connected++;
        session.Start();
        transport.RaiseConnected();

        session.Dispose();
        session.Dispose();
        callbacks.Drain();

        Assert.Equal(0, connected);
        Assert.Equal(1, transport.DisposeCount);
        Assert.Throws<ObjectDisposedException>(session.Start);
    }

    [Fact]
    public void StopAndStart_DropsPreviousMiddlewareContinuationsAtSessionBoundary()
    {
        var transport = new TestTransport();
        using var session = new NetworkSession(transport);
        var delay = new DeferredMiddleware();
        session.Pipeline.Add(delay);
        var delivered = new List<uint>();
        session.PacketReceived += (opcode, _, _) => delivered.Add(opcode);

        session.Start();
        transport.Receive(Frame(NetworkPacketFlags.Response, 10));
        session.Send(20, default);
        session.Stop();
        session.Start();
        delay.Drain();

        Assert.Empty(delivered);
        Assert.Null(transport.LastSent);

        transport.Receive(Frame(NetworkPacketFlags.Response, 11));
        session.Send(21, default);
        delay.Drain();
        Assert.Equal(new uint[] { 11 }, delivered);
        Assert.NotNull(transport.LastSent);
    }

    private static ArraySegment<byte> Frame(NetworkPacketFlags flags, uint opcode) =>
        LengthPrefixedFrameCodec.Instance.Encode(new NetworkPacketHeader(flags, opcode, 0, 1), new ArraySegment<byte>(new byte[] { 7 }));

    private sealed class DeferredMiddleware : INetworkMiddleware
    {
        private readonly ManualSessionDispatcher _queue = new();

        public void OnInbound(ISessionContext context, NetworkPacketHeader header, ArraySegment<byte> payload,
            Action<NetworkPacketHeader, ArraySegment<byte>> next) => _queue.Post(() => next(header, payload));

        public void OnOutbound(ISessionContext context, NetworkPacketHeader header, ArraySegment<byte> payload,
            Action<NetworkPacketHeader, ArraySegment<byte>> next) => _queue.Post(() => next(header, payload));

        public void Drain() => _queue.Drain();
    }

    private sealed class TestTransport : ITransport
    {
        public int DisposeCount { get; private set; }
        public bool IsConnected { get; private set; }
        public ArraySegment<byte>? LastSent { get; private set; }
        public event Action? Connected;
        public event Action? Disconnected;
        public event Action<Exception>? Error;
        public event Action<ArraySegment<byte>>? BytesReceived;

        public void Connect(string host, int port) => IsConnected = true;
        public void Close() => IsConnected = false;
        public void Dispose()
        {
            DisposeCount++;
            Close();
        }

        public void RaiseConnected() => Connected?.Invoke();
        public void RaiseDisconnected() => Disconnected?.Invoke();
        public void RaiseError(string message) => Error?.Invoke(new InvalidOperationException(message));

        public void Send(ArraySegment<byte> bytes)
        {
            var copy = new byte[bytes.Count];
            Buffer.BlockCopy(bytes.Array!, bytes.Offset, copy, 0, bytes.Count);
            LastSent = new ArraySegment<byte>(copy);
        }

        public void Receive(ArraySegment<byte> bytes) => BytesReceived?.Invoke(bytes);
    }
}

internal sealed class ManualSessionDispatcher : IDispatcher
{
    private readonly Queue<Action> _pending = new();

    public void Post(Action action) => _pending.Enqueue(action);

    public void RunNext() => _pending.Dequeue().Invoke();

    public void Drain()
    {
        while (_pending.Count != 0) RunNext();
    }
}
