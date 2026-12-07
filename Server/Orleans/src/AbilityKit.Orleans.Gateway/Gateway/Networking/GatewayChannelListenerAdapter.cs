using System.Collections.Concurrent;
using System.Diagnostics;
using AbilityKit.Network.Host;
using AbilityKit.Network.Protocol;
using AbilityKit.Orleans.Gateway.Abstractions;

namespace AbilityKit.Orleans.Gateway.Networking;

internal static class GatewayConnectionIds
{
    private static long _current;
    internal static long Next() => Interlocked.Increment(ref _current);
}

/// <summary>
/// 将提供可靠、有序字节流的通道接入 Gateway；传输层负责连接与分段限制，不解析战斗协议。
/// </summary>
internal sealed class GatewayChannelListenerAdapter(
    IGatewayTransportEvents events,
    ILogger logger)
{
    private readonly ConcurrentDictionary<long, Session> _sessions = new();
    private readonly object _acceptGate = new();
    private bool _accepting;
    private string? _boundEndpoint;

    public string? BoundEndpoint => Volatile.Read(ref _boundEndpoint);

    /// <summary>
    /// 运行并持有监听器，取消时停止接入并释放已接管的会话。
    /// </summary>
    internal async Task RunAsync(IChannelListener listener, string transportName, int maxSessions,
        TimeSpan idleTimeout, int sendChunkSize, CancellationToken stoppingToken)
    {
        using var ownedListener = listener;
        if (maxSessions <= 0 || idleTimeout <= TimeSpan.Zero || sendChunkSize <= 0)
            throw new ArgumentException("网关通道的会话上限、空闲超时和发送分片大小必须大于零。");
        listener.ChannelAccepted += Accept;
        listener.Error += ReportError;
        try
        {
            lock (_acceptGate) _accepting = true;
            listener.Start();
            Volatile.Write(ref _boundEndpoint, listener.Endpoint);
            logger.LogInformation("{Transport} 网关正在监听 {Endpoint}。", transportName, BoundEndpoint);
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(stoppingToken))
                foreach (var session in _sessions.Values)
                    if (session.IsIdle(idleTimeout)) session.Close();
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            lock (_acceptGate) _accepting = false;
            listener.ChannelAccepted -= Accept;
            listener.Error -= ReportError;
            try { listener.Stop(); }
            finally
            {
                Volatile.Write(ref _boundEndpoint, null);
                foreach (var session in _sessions.Values) session.Close();
            }
        }

        void ReportError(Exception error) => logger.LogDebug(error, "{Transport} 监听器收发异常。", transportName);

        void Accept(IServerChannel channel)
        {
            lock (_acceptGate)
            {
                if (!_accepting || _sessions.Count >= maxSessions)
                {
                    channel.Dispose();
                    return;
                }
                var session = new Session(channel, transportName, sendChunkSize, events, id => _sessions.TryRemove(id, out _));
                _sessions[session.ConnectionId] = session;
                try { session.Attach(); }
                catch (Exception error)
                {
                    logger.LogDebug(error, "{Transport} 网关会话建立失败。", transportName);
                    session.Close();
                }
            }
        }
    }

    private sealed class Session(IServerChannel channel, string transportName, int sendChunkSize,
        IGatewayTransportEvents events, Action<long> onClosed)
        : IGatewayTransportSession
    {
        private const int MaximumFrameBodyBytes = 4 * 1024 * 1024;
        private readonly NetworkFrameReader _reader = new() { MaxFrameLength = MaximumFrameBodyBytes };
        private readonly object _sendGate = new();
        private long _activity = Stopwatch.GetTimestamp();
        private int _closed;

        public long ConnectionId => Context.ConnectionId;
        public string TransportName => transportName;
        public GatewaySessionContext Context { get; } = new(GatewayConnectionIds.Next());
        public bool IsConnected => channel.IsConnected && Volatile.Read(ref _closed) == 0;

        internal void Attach()
        {
            channel.Closed += ChannelClosed;
            events.OnConnected(this);
            channel.BytesReceived += Receive;
        }

        internal bool IsIdle(TimeSpan timeout) => Stopwatch.GetElapsedTime(Interlocked.Read(ref _activity)) >= timeout;

        internal void Close() => channel.Dispose();

        private void ChannelClosed(IServerChannel _)
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            channel.BytesReceived -= Receive;
            channel.Closed -= ChannelClosed;
            onClosed(ConnectionId);
            events.OnClosed(ConnectionId);
        }

        private void Receive(ArraySegment<byte> bytes)
        {
            if (!IsConnected) return;
            _reader.Append(bytes);
            while (_reader.TryRead(out var header, out var payload))
            {
                Interlocked.Exchange(ref _activity, Stopwatch.GetTimestamp());
                events.OnRequest(ConnectionId, header.OpCode, header.Seq, payload.Array!);
            }
        }

        public Task SendResponseAsync(uint opCode, uint seq, byte[] payload, CancellationToken cancellationToken = default) =>
            Send(NetworkPacketFlags.Response, opCode, seq, payload, cancellationToken);

        public Task SendServerPushAsync(uint opCode, byte[] payload, CancellationToken cancellationToken = default) =>
            Send(NetworkPacketFlags.ServerPush, opCode, 0, payload, cancellationToken);

        private Task Send(NetworkPacketFlags flags, uint opCode, uint sequence, byte[] payload, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (payload.Length > MaximumFrameBodyBytes - NetworkPacketHeader.Size)
                throw new InvalidOperationException("网关消息超过单帧上限。");
            lock (_sendGate)
            {
                if (!IsConnected) return Task.CompletedTask;
                var frame = new byte[NetworkFrameCodec.GetFrameSize(payload.Length)];
                NetworkFrameCodec.WriteFrame(frame, new NetworkPacketHeader(flags, opCode, sequence, (uint)payload.Length), payload);
                for (var offset = 0; offset < frame.Length; offset += sendChunkSize)
                    channel.Send(new ArraySegment<byte>(frame, offset, Math.Min(sendChunkSize, frame.Length - offset)));
            }
            return Task.CompletedTask;
        }
    }
}
