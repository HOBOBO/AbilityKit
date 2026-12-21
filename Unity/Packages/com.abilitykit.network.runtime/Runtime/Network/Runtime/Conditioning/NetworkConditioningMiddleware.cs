#nullable enable

using System;
using System.Buffers;
using System.Collections.Generic;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Protocol;
using AbilityKit.Core.Timing;

namespace AbilityKit.Network.Runtime.Conditioning
{
    /// <summary>
    /// 可复现的网络环境模拟器，可接入中间件链。
    /// 它会将 <see cref="NetworkConditionProfile"/>（延迟、抖动、丢包、乱序、带宽）应用到入站和出站包，
    /// 让任意同步模型都能在受控且可重复的不利网络条件下运行。
    ///
    /// 投递由时间驱动且具备确定性：未被丢弃的包会按计划投递时间进入缓冲，
    /// 只有在使用达到或超过该时间的时钟值调用 <see cref="Advance"/> 时，才会释放到下一阶段。
    /// 固定的 <c>seed</c> 与可注入时钟让“同步模型 x 网络配置”的对比能在测试中完全重放，
    /// 且不需要真实等待。
    /// </summary>
    public sealed class NetworkConditioningMiddleware : INetworkMiddleware
    {
        private sealed class PendingPacket
        {
            public long DeliverAtMs;
            public long ObservedAtMs;
            public long Sequence;
            public long DecisionOrdinal;
            public bool Inbound;
            public NetworkPacketHeader Header;
            public byte[] Payload = Array.Empty<byte>();
            public int PayloadLength;
            public Action<NetworkPacketHeader, ArraySegment<byte>>? Next;
        }

        private const int MaxPooledPackets = 256;

        private NetworkConditionProfile _profile;
        private NetworkConditionScenario? _scenario;
        private readonly Func<long> _clockMs;
        private Random _random;
        private StableNetworkRandom? _stableRandom;
        private readonly object _gate = new object();
        private readonly List<PendingPacket> _pending = new List<PendingPacket>();
        private readonly Stack<List<PendingPacket>> _readyPool = new Stack<List<PendingPacket>>();
        private readonly Stack<PendingPacket> _packetPool = new Stack<PendingPacket>();
        private readonly NetworkConditionDecision[]? _decisions;
        private readonly int _maxPendingPackets;
        private readonly bool _preserveOrder;
        private bool _retired;
        private long _inboundLastScheduledAtMs;
        private long _outboundLastScheduledAtMs;
        private long _inboundSwitchBarrierMs;
        private long _outboundSwitchBarrierMs;
        private long? _lastInboundDelayMs;
        private long? _lastOutboundDelayMs;
        private long? _lastOutboundScheduleOverrunMs;
        private int _decisionCount;
        private int _decisionNext;
        private long _decisionOrdinal;
        private long? _scenarioStartMs;
        private long _clearGeneration;

        private long _enqueueCounter;
        private long _inboundBandwidthAvailableAtMs;
        private long _outboundBandwidthAvailableAtMs;

        private long _inboundReceived;
        private long _inboundDelivered;
        private long _inboundDropped;
        private long _inboundReordered;
        private long _outboundReceived;
        private long _outboundDelivered;
        private long _outboundDropped;
        private long _outboundReordered;

        /// <summary>
        /// 创建网络调理中间件。
        /// </summary>
        /// <param name="profile">要应用的网络条件。</param>
        /// <param name="clockMs">
        /// 返回当前毫秒时间的单调时钟。可注入该时钟以便测试驱动虚拟时钟；为 null 时使用真实墙钟。
        /// </param>
        /// <param name="seed">用于抖动、丢包和乱序的确定性随机源种子。</param>
        /// <param name="decisionCapacity">保留的决策数；零表示不记录。</param>
        /// <param name="maxPendingPackets">待投递上限；零表示不限制。</param>
        /// <param name="preserveOrder">保留同方向模拟队列的原始顺序；理想基线直通，显式乱序除外。</param>
        public NetworkConditioningMiddleware(NetworkConditionProfile profile, Func<long>? clockMs = null, int seed = 0,
            int decisionCapacity = 0, int maxPendingPackets = 0, bool preserveOrder = false)
        {
            if (decisionCapacity < 0) throw new ArgumentOutOfRangeException(nameof(decisionCapacity));
            if (maxPendingPackets < 0) throw new ArgumentOutOfRangeException(nameof(maxPendingPackets));
            _profile = profile;
            _clockMs = clockMs ?? DefaultClock;
            _random = new Random(seed);
            _decisions = decisionCapacity == 0 ? null : new NetworkConditionDecision[decisionCapacity];
            _maxPendingPackets = maxPendingPackets;
            _preserveOrder = preserveOrder;
            Seed = seed;
        }

        public NetworkConditioningMiddleware(NetworkConditionScenario scenario, Func<long>? clockMs = null, int seed = 0,
            int decisionCapacity = 0, int maxPendingPackets = 0, long? scenarioStartMs = null,
            bool platformStableRandom = false, bool preserveOrder = false)
            : this((scenario ?? throw new ArgumentNullException(nameof(scenario))).Baseline, clockMs, seed,
                decisionCapacity, maxPendingPackets, preserveOrder)
        {
            _scenario = scenario;
            _scenarioStartMs = scenarioStartMs;
            if (platformStableRandom) _stableRandom = new StableNetworkRandom(seed);
        }

        public int Seed { get; private set; }

        /// <summary>
        /// 已排队投递中的最早截止时间，用于精确推进虚拟时钟。
        /// </summary>
        public long? NextDeliveryAtMs
        {
            get
            {
                lock (_gate)
                {
                    if (_pending.Count == 0) return null;
                    long next = _pending[0].DeliverAtMs;
                    for (int i = 1; i < _pending.Count; i++)
                        if (_pending[i].DeliverAtMs < next) next = _pending[i].DeliverAtMs;
                    return next;
                }
            }
        }

        /// <summary>
        /// 按从旧到新顺序排列的有界决策日志快照。
        /// </summary>
        public NetworkConditionDecision[] SnapshotDecisions()
        {
            lock (_gate)
            {
                var snapshot = new NetworkConditionDecision[_decisionCount];
                if (_decisions == null) return snapshot;
                for (int i = 0; i < snapshot.Length; i++)
                    snapshot[i] = _decisions[(_decisionNext - _decisionCount + i + _decisions.Length) % _decisions.Length];
                return snapshot;
            }
        }

        public void OnInbound(ISessionContext context, NetworkPacketHeader header, ArraySegment<byte> payload, Action<NetworkPacketHeader, ArraySegment<byte>> next)
        {
            lock (_gate)
            {
                if (!_retired)
                {
                    _inboundReceived++;
                    if (Schedule(inbound: true, header, payload, next)) return;
                }
            }
            next(header, payload);
        }

        public void OnOutbound(ISessionContext context, NetworkPacketHeader header, ArraySegment<byte> payload, Action<NetworkPacketHeader, ArraySegment<byte>> next)
        {
            lock (_gate)
            {
                if (!_retired)
                {
                    _outboundReceived++;
                    if (Schedule(inbound: false, header, payload, next)) return;
                }
            }
            next(header, payload);
        }

        /// <summary>
        /// 按投递时间顺序释放所有计划投递时间早于或等于 <paramref name="nowMs"/> 的缓冲包。
        /// 宿主循环（或测试）应使用当前时钟值调用该方法，以冲刷到期包。
        /// </summary>
        public void Advance(long nowMs)
        {
            List<PendingPacket> ready;
            long generation;
            lock (_gate)
            {
                if (_pending.Count == 0)
                {
                    ClearElapsedSwitchBarriers(nowMs);
                    return;
                }

                /*
                 * 先按截止时间稳定排序，再按插入顺序排序；显式选择乱序时除外。
                 */
                _pending.Sort(static (a, b) =>
                {
                    int byTime = a.DeliverAtMs.CompareTo(b.DeliverAtMs);
                    return byTime != 0 ? byTime : a.Sequence.CompareTo(b.Sequence);
                });

                int dueCount = 0;
                while (dueCount < _pending.Count && _pending[dueCount].DeliverAtMs <= nowMs) dueCount++;

                if (dueCount == 0) return;

                ready = _readyPool.Count > 0 ? _readyPool.Pop() : new List<PendingPacket>(dueCount);
                for (int i = 0; i < dueCount; i++) ready.Add(_pending[i]);
                _pending.RemoveRange(0, dueCount);
                generation = _clearGeneration;
            }

            int deliveryIndex = 0;
            try
            {
                for (; deliveryIndex < ready.Count; deliveryIndex++)
                {
                    var packet = ready[deliveryIndex];

                    try
                    {
                        lock (_gate)
                        {
                            if (generation != _clearGeneration) continue;
                            if (_decisions != null && _decisionOrdinal - packet.DecisionOrdinal <= _decisions.Length)
                            {
                                var slot = (int)(packet.DecisionOrdinal % _decisions.Length);
                                var decision = _decisions[slot];
                                _decisions[slot] = new NetworkConditionDecision(decision.ObservedAtMs, decision.DeliverAtMs,
                                    decision.Inbound, decision.OpCode, decision.Sequence, decision.DropReason, decision.Reordered, nowMs);
                            }
                            if (packet.Inbound)
                            {
                                _inboundDelivered++;
                                _lastInboundDelayMs = nowMs - packet.ObservedAtMs;
                            }
                            else
                            {
                                _outboundDelivered++;
                                _lastOutboundDelayMs = nowMs - packet.ObservedAtMs;
                                _lastOutboundScheduleOverrunMs = nowMs - packet.DeliverAtMs;
                            }
                        }
                        packet.Next!(packet.Header, new ArraySegment<byte>(packet.Payload, 0, packet.PayloadLength));
                    }
                    finally
                    {
                        lock (_gate) ReleasePacket(packet);
                    }
                }
            }
            catch
            {
                /*
                 * 保留尚未进入回调的数据包，使下游回调抛异常时的行为与此前逐个移除一致。
                 */
                lock (_gate)
                {
                    for (int i = deliveryIndex + 1; i < ready.Count; i++)
                    {
                        if (generation == _clearGeneration) _pending.Add(ready[i]);
                        else ReleasePacket(ready[i]);
                    }
                }

                throw;
            }
            finally
            {
                lock (_gate)
                {
                    if (deliveryIndex == ready.Count) ClearElapsedSwitchBarriers(nowMs);
                    ready.Clear();
                    if (_readyPool.Count < 4) _readyPool.Push(ready);
                }
            }
        }

        /// <summary>
        /// 丢弃排队数据包，将存储归还共享池。已执行的下游回调不能中断。
        /// </summary>
        public void ClearPending()
        {
            lock (_gate)
            {
                _clearGeneration++;
                for (int i = 0; i < _pending.Count; i++) ReleasePacket(_pending[i]);
                _pending.Clear();
                _inboundBandwidthAvailableAtMs = 0;
                _outboundBandwidthAvailableAtMs = 0;
                _inboundLastScheduledAtMs = 0;
                _outboundLastScheduledAtMs = 0;
                _inboundSwitchBarrierMs = 0;
                _outboundSwitchBarrierMs = 0;
            }
        }

        internal void Retire()
        {
            lock (_gate)
            {
                _retired = true;
                ClearPending();
            }
        }

        internal void UpdateRules(NetworkConditionProfile profile, NetworkConditionScenario? scenario, int seed)
        {
            lock (_gate)
            {
                _profile = profile;
                _scenario = scenario;
                _scenarioStartMs = null;
                _random = new Random(seed);
                if (_stableRandom != null) _stableRandom = new StableNetworkRandom(seed);
                Seed = seed;

                /*
                 * 旧队列及其截止时间保留。新规则即便为零延迟，也不能越过切换前已计划的包。
                 */
                foreach (var packet in _pending)
                {
                    if (packet.Inbound) _inboundSwitchBarrierMs = Math.Max(_inboundSwitchBarrierMs, packet.DeliverAtMs);
                    else _outboundSwitchBarrierMs = Math.Max(_outboundSwitchBarrierMs, packet.DeliverAtMs);
                }
            }
        }

        private void ClearElapsedSwitchBarriers(long nowMs)
        {
            if (nowMs >= _inboundSwitchBarrierMs) _inboundSwitchBarrierMs = 0;
            if (nowMs >= _outboundSwitchBarrierMs) _outboundSwitchBarrierMs = 0;
        }

        /// <summary>
        /// 读取两方向最近一次本地投递等待时间；未投递过时为空。
        /// </summary>
        public (long? InboundMs, long? OutboundMs) GetLastDeliveryDelays()
        {
            lock (_gate) return (_lastInboundDelayMs, _lastOutboundDelayMs);
        }

        /// <summary>
        /// 最近一个已冲刷的排队发送包从到期到本轮冲刷的等待；未排队直发的包不覆盖该值。
        /// </summary>
        public long? GetLastOutboundScheduleOverrunMs()
        {
            lock (_gate) return _lastOutboundScheduleOverrunMs;
        }

        /// <summary>
        /// 读取指定方向和操作码当前配置的基础延迟，不包含抖动、排队和带宽等待。
        /// </summary>
        public int GetConfiguredBaseLatencyMs(bool inbound, uint opCode) =>
            GetConfiguredProfile(inbound, opCode).BaseLatencyMs;

        /// <summary>
        /// 读取和投递路径相同的当前方向、操作码及场景阶段配置，不改变队列和随机状态。
        /// </summary>
        public NetworkConditionProfile GetConfiguredProfile(bool inbound, uint opCode)
        {
            lock (_gate)
            {
                var now = _clockMs();
                return ResolveProfile(now, inbound, opCode);
            }
        }

        private NetworkConditionProfile ResolveProfile(long now, bool inbound, uint opCode) =>
            _scenario?.Resolve(Math.Max(0L, now - (_scenarioStartMs ?? now)), inbound, opCode) ?? _profile;

        public NetworkConditioningStats GetStats()
        {
            lock (_gate) return new NetworkConditioningStats(
                _inboundReceived,
                _inboundDelivered,
                _inboundDropped,
                _inboundReordered,
                _outboundReceived,
                _outboundDelivered,
                _outboundDropped,
                _outboundReordered,
                _pending.Count);
        }

        private bool Schedule(bool inbound, NetworkPacketHeader header, ArraySegment<byte> payload, Action<NetworkPacketHeader, ArraySegment<byte>> next)
        {
            long now = _clockMs();
            _scenarioStartMs ??= now;
            var profile = ResolveProfile(now, inbound, header.OpCode);
            var switchBarrier = inbound ? _inboundSwitchBarrierMs : _outboundSwitchBarrierMs;
            if (_preserveOrder && profile.BaseLatencyMs == 0 && profile.JitterMs == 0 && profile.BandwidthKbps == 0 &&
                profile.PacketLossRate == 0d && profile.ReorderRate == 0d && switchBarrier == 0)
            {
                RecordDecision(now, now, inbound, header, NetworkConditionDropReason.None, dispatchedAtMs: now);
                if (inbound)
                {
                    _inboundDelivered++;
                    _lastInboundDelayMs = 0;
                }
                else
                {
                    _outboundDelivered++;
                    _lastOutboundDelayMs = 0;
                }
                return false;
            }
            if (profile.PacketLossRate > 0d && NextDouble() < profile.PacketLossRate)
            {
                RecordDecision(now, -1, inbound, header, NetworkConditionDropReason.RandomLoss);
                if (inbound) _inboundDropped++;
                else _outboundDropped++;
                return true;
            }

            if (_maxPendingPackets > 0 && _pending.Count >= _maxPendingPackets)
            {
                RecordDecision(now, -1, inbound, header, NetworkConditionDropReason.QueueOverflow);
                if (inbound) _inboundDropped++;
                else _outboundDropped++;
                return true;
            }

            long delay = profile.BaseLatencyMs;
            if (profile.JitterMs > 0)
            {
                // 对称抖动范围为 [-JitterMs, +JitterMs]。
                delay += Next(-profile.JitterMs, profile.JitterMs + 1);
            }

            bool reordered = false;
            if (profile.ReorderRate > 0d && NextDouble() < profile.ReorderRate)
            {
                // 将包提前，使其可以越过原本排在它前面的相邻包。
                long pullForward = profile.BaseLatencyMs + profile.JitterMs + 1;
                delay -= pullForward;
                reordered = true;
                if (inbound) _inboundReordered++;
                else _outboundReordered++;
            }

            if (delay < 0) delay = 0;

            long bandwidthDelay = ReserveBandwidth(inbound, now, payload.Count, profile.BandwidthKbps);

            // 复制载荷，因为调用方缓冲区可能在该调用返回后被复用。
            var copy = payload.Count == 0
                ? Array.Empty<byte>()
                : ArrayPool<byte>.Shared.Rent(payload.Count);
            if (payload.Count > 0)
            {
                Buffer.BlockCopy(payload.Array!, payload.Offset, copy, 0, payload.Count);
            }

            var packet = RentPacket();
            packet.ObservedAtMs = now;
            packet.DeliverAtMs = now + delay + bandwidthDelay;
            if (_preserveOrder && !reordered)
            {
                packet.DeliverAtMs = Math.Max(packet.DeliverAtMs, switchBarrier);
                if (inbound)
                    packet.DeliverAtMs = _inboundLastScheduledAtMs = Math.Max(packet.DeliverAtMs, _inboundLastScheduledAtMs);
                else
                    packet.DeliverAtMs = _outboundLastScheduledAtMs = Math.Max(packet.DeliverAtMs, _outboundLastScheduledAtMs);
            }
            packet.Sequence = reordered ? long.MinValue + _enqueueCounter++ : _enqueueCounter++;
            packet.Inbound = inbound;
            packet.Header = header;
            packet.Payload = copy;
            packet.PayloadLength = payload.Count;
            packet.Next = next;
            _pending.Add(packet);
            packet.DecisionOrdinal = _decisionOrdinal;
            RecordDecision(now, packet.DeliverAtMs, inbound, header, NetworkConditionDropReason.None, reordered);
            return true;
        }

        private void RecordDecision(long now, long deliverAt, bool inbound, NetworkPacketHeader header,
            NetworkConditionDropReason dropReason, bool reordered = false, long? dispatchedAtMs = null)
        {
            if (_decisions == null) return;
            _decisions[_decisionNext] = new NetworkConditionDecision(now, deliverAt, inbound,
                header.OpCode, header.Seq, dropReason, reordered, dispatchedAtMs);
            _decisionOrdinal++;
            _decisionNext = (_decisionNext + 1) % _decisions.Length;
            if (_decisionCount < _decisions.Length) _decisionCount++;
        }

        private double NextDouble() => _stableRandom?.NextDouble() ?? _random.NextDouble();

        private int Next(int minimum, int maximumExclusive) =>
            _stableRandom?.Next(minimum, maximumExclusive) ?? _random.Next(minimum, maximumExclusive);

        private PendingPacket RentPacket()
        {
            return _packetPool.Count > 0 ? _packetPool.Pop() : new PendingPacket();
        }

        private void ReleasePacket(PendingPacket packet)
        {
            if (packet.Payload.Length > 0)
            {
                ArrayPool<byte>.Shared.Return(packet.Payload);
            }

            packet.DeliverAtMs = 0;
            packet.Sequence = 0;
            packet.Inbound = false;
            packet.Header = default;
            packet.Payload = Array.Empty<byte>();
            packet.PayloadLength = 0;
            packet.Next = null;

            if (_packetPool.Count < MaxPooledPackets)
            {
                _packetPool.Push(packet);
            }
        }

        private long ReserveBandwidth(bool inbound, long nowMs, int payloadBytes, int bandwidthKbps)
        {
            if (bandwidthKbps <= 0 || payloadBytes <= 0)
            {
                return 0;
            }

            // 1 Kbps = 1 bit/ms。每个方向独立串行化，完成发送后才能投递。
            long serializationMs = ((long)payloadBytes * 8L + bandwidthKbps - 1L) /
                                   bandwidthKbps;
            long availableAtMs = inbound ? _inboundBandwidthAvailableAtMs : _outboundBandwidthAvailableAtMs;
            long transmissionStartsAtMs = Math.Max(nowMs, availableAtMs);
            long transmissionCompletesAtMs = transmissionStartsAtMs + serializationMs;

            if (inbound)
            {
                _inboundBandwidthAvailableAtMs = transmissionCompletesAtMs;
            }
            else
            {
                _outboundBandwidthAvailableAtMs = transmissionCompletesAtMs;
            }

            return transmissionCompletesAtMs - nowMs;
        }

        private static long DefaultClock()
        {
            return MonotonicTime.GetMilliseconds();
        }
    }
}
