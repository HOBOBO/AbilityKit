namespace AbilityKit.Network.Runtime.Conditioning
{
    public enum NetworkConditionDropReason
    {
        None,
        RandomLoss,
        QueueOverflow
    }

    /// <summary>
    /// 下游投递前的数据包级处理结果；时间戳使用注入的时钟。
    /// </summary>
    public readonly struct NetworkConditionDecision
    {
        public NetworkConditionDecision(long observedAtMs, long deliverAtMs, bool inbound,
            uint opCode, uint sequence, NetworkConditionDropReason dropReason, bool reordered)
            : this(observedAtMs, deliverAtMs, inbound, opCode, sequence, dropReason, reordered, null) { }

        internal NetworkConditionDecision(long observedAtMs, long deliverAtMs, bool inbound,
            uint opCode, uint sequence, NetworkConditionDropReason dropReason, bool reordered, long? dispatchedAtMs)
        {
            DispatchedAtMs = dispatchedAtMs;
            ObservedAtMs = observedAtMs;
            DeliverAtMs = deliverAtMs;
            Inbound = inbound;
            OpCode = opCode;
            Sequence = sequence;
            DropReason = dropReason;
            Reordered = reordered;
        }

        public long ObservedAtMs { get; }
        public long DeliverAtMs { get; }
        /// <summary>
        /// 直接放行或出队所属的驱动时刻，不是套接字完成时间；丢弃和仍在排队时为空。
        /// </summary>
        public long? DispatchedAtMs { get; }
        public bool Inbound { get; }
        public uint OpCode { get; }
        public uint Sequence { get; }
        public NetworkConditionDropReason DropReason { get; }
        public bool Dropped => DropReason != NetworkConditionDropReason.None;
        public bool Reordered { get; }
    }
}
