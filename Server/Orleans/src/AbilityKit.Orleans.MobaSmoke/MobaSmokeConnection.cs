using System.Collections.Concurrent;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Runtime;
using AbilityKit.Network.Runtime.Conditioning;
using AbilityKit.Network.Protocol;
using AbilityKit.Network.Transport.Kcp;
using System.Text.Json;

/*
 * 本地验收复用正式连接及网络模拟中间件。
 * 收包、发包和时钟泵在同一串行区域执行，延迟包排队不阻塞读取。
 */
internal readonly record struct MobaSmokeNetworkOptions(int ReceiveLatencyMs, int JitterMs, int SendLatencyMs, int Seed)
{
    internal NetworkConditionScenario BuildScenario() => new(NetworkConditionProfile.Ideal,
        new NetworkConditionScenario.Phase(0, long.MaxValue,
            new NetworkConditionProfile(SendLatencyMs, JitterMs, 0, 0, 0), NetworkConditionDirection.Outbound),
        new NetworkConditionScenario.Phase(0, long.MaxValue,
            new NetworkConditionProfile(ReceiveLatencyMs, JitterMs, 0, 0, 0), NetworkConditionDirection.Inbound));
}

internal sealed class MobaSmokeConnection : IDisposable
{
    private readonly object _gate = new();
    private readonly QueuedDispatcher _dispatcher = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _pump;
    private Exception? _pumpError;
    private NetworkConditioningMiddleware? _middleware;
    private DynamicConditioningMiddleware? _dynamicMiddleware;
    private readonly List<MobaSmokeNetworkOptions> _conditions = new();
    internal ConnectionManager Connection { get; }

    internal MobaSmokeConnection(string host, int port, MobaSmokeNetworkOptions options, bool useKcp = false)
    {
        _conditions.Add(options);
        Connection = new ConnectionManager(useKcp
            ? () => new KcpTransport(new KcpTransportOptions { SendChunkSize = 16 * 1024 })
            : () => new TcpTransport(), new ConnectionOptions
        {
            EnableReconnect = false,
            HeartbeatInterval = TimeSpan.Zero
        }, _dispatcher);
        Connection.PipelineCreated += pipeline =>
        {
            _middleware = CreateMiddleware(options);
            _dynamicMiddleware = new DynamicConditioningMiddleware(_middleware);
            pipeline.AddFirst(_dynamicMiddleware);
        };
        Connection.MiddlewareTick += now => _dynamicMiddleware?.Advance(now);
        Connection.Open(host, port);
        _pump = Task.Run(async () =>
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    lock (_gate)
                    {
                        _dispatcher.Drain();
                        Connection.Tick(0.005f);
                    }
                    await Task.Delay(5, _stop.Token);
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            catch (Exception error) { Volatile.Write(ref _pumpError, error); }
        });
    }

    /// <summary>在连接保持期间替换双向网络条件；已有排队包按原定时间继续投递。</summary>
    internal void ApplyNetworkCondition(MobaSmokeNetworkOptions options)
    {
        lock (_gate)
        {
            var replacement = CreateMiddleware(options);
            _dynamicMiddleware?.Replace(replacement);
            _middleware = replacement;
            _conditions.Add(options);
        }
    }

    private static NetworkConditioningMiddleware CreateMiddleware(MobaSmokeNetworkOptions options) =>
        new(options.BuildScenario(), seed: options.Seed, decisionCapacity: 4096, maxPendingPackets: 4096, preserveOrder: true);

    internal void ThrowIfFaulted()
    {
        if (Volatile.Read(ref _pumpError) is { } error) throw new InvalidOperationException("TCP network pump failed.", error);
    }

    internal async Task<ArraySegment<byte>> SendAsync(RequestClient requests, uint opCode, ArraySegment<byte> payload,
        CancellationToken token)
    {
        while (!Connection.IsConnected)
        {
            ThrowIfFaulted();
            token.ThrowIfCancellationRequested();
            await Task.Delay(5, token);
        }
        Task<ArraySegment<byte>> pending;
        lock (_gate) pending = requests.SendRequestAsync(opCode, payload, TimeSpan.FromSeconds(30), token);
        while (!pending.IsCompleted)
        {
            ThrowIfFaulted();
            await Task.WhenAny(pending, Task.Delay(20, token));
            token.ThrowIfCancellationRequested();
        }
        return await pending;
    }

    internal NetworkConditioningStats Stats
    {
        get { lock (_gate) return _dynamicMiddleware?.GetStats() ?? default; }
    }

    internal void ExportEvidence(string path)
    {
        lock (_gate) File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            conditions = _conditions, stats = _dynamicMiddleware?.GetStats(), decisions = _dynamicMiddleware?.SnapshotDecisions()
        }));
    }

    public void Dispose()
    {
        _stop.Cancel();
        _pump.GetAwaiter().GetResult();
        lock (_gate)
        {
            _dynamicMiddleware?.ClearPending();
            Connection.Dispose();
        }
        _stop.Dispose();
    }

    private sealed class QueuedDispatcher : IDispatcher
    {
        private readonly ConcurrentQueue<Action> _actions = new();
        public void Post(Action action) => _actions.Enqueue(action);
        internal void Drain()
        {
            for (var count = 0; count < 1024 && _actions.TryDequeue(out var action); count++) action();
        }
    }

    private sealed class DynamicConditioningMiddleware : INetworkMiddleware
    {
        private NetworkConditioningMiddleware _current;
        private readonly List<NetworkConditioningMiddleware> _retired = new();
        private readonly Queue<NetworkConditionDecision> _completedDecisions = new();
        private NetworkConditioningStats _completedStats;

        internal DynamicConditioningMiddleware(NetworkConditioningMiddleware current) => _current = current;

        internal void Replace(NetworkConditioningMiddleware replacement)
        {
            var previous = Interlocked.Exchange(ref _current, replacement);
            _retired.Add(previous);
        }

        internal void Advance(long nowMs)
        {
            foreach (var previous in _retired) previous.Advance(nowMs);
            Volatile.Read(ref _current).Advance(nowMs);
            for (var index = _retired.Count - 1; index >= 0; index--)
            {
                var previous = _retired[index];
                if (previous.GetStats().PendingCount != 0) continue;
                _completedStats = Sum(_completedStats, previous.GetStats());
                foreach (var decision in previous.SnapshotDecisions())
                {
                    _completedDecisions.Enqueue(decision);
                    if (_completedDecisions.Count > 16384) _completedDecisions.Dequeue();
                }
                _retired.RemoveAt(index);
            }
        }
        internal void ClearPending()
        {
            foreach (var previous in _retired) previous.ClearPending();
            _retired.Clear();
            Volatile.Read(ref _current).ClearPending();
        }
        internal NetworkConditioningStats GetStats() => _retired.Aggregate(Sum(_completedStats, _current.GetStats()),
            (stats, previous) => Sum(stats, previous.GetStats()));
        internal NetworkConditionDecision[] SnapshotDecisions() => _completedDecisions
            .Concat(_retired.SelectMany(previous => previous.SnapshotDecisions()))
            .Concat(_current.SnapshotDecisions()).OrderBy(decision => decision.ObservedAtMs).ToArray();
        private static NetworkConditioningStats Sum(NetworkConditioningStats a, NetworkConditioningStats b) => new(
            a.InboundReceived + b.InboundReceived, a.InboundDelivered + b.InboundDelivered, a.InboundDropped + b.InboundDropped,
            a.InboundReordered + b.InboundReordered, a.OutboundReceived + b.OutboundReceived,
            a.OutboundDelivered + b.OutboundDelivered, a.OutboundDropped + b.OutboundDropped,
            a.OutboundReordered + b.OutboundReordered, a.PendingCount + b.PendingCount);

        public void OnInbound(ISessionContext context, NetworkPacketHeader header, ArraySegment<byte> payload,
            Action<NetworkPacketHeader, ArraySegment<byte>> next) => Volatile.Read(ref _current).OnInbound(context, header, payload, next);

        public void OnOutbound(ISessionContext context, NetworkPacketHeader header, ArraySegment<byte> payload,
            Action<NetworkPacketHeader, ArraySegment<byte>> next) => Volatile.Read(ref _current).OnOutbound(context, header, payload, next);
    }
}
