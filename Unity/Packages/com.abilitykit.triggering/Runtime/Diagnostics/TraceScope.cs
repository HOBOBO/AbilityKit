namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 追踪范围标记
    /// </summary>
    public readonly struct TraceScope
    {

        /// <summary>
        /// 追踪器分配的范围标识，不承诺跨实例唯一。
        /// </summary>
        public readonly long ScopeId;

        /// <summary>
        /// 追踪器提供的起始时钟计数；内置性能追踪器使用单调时钟刻度。
        /// </summary>
        public readonly long StartTimestamp;

        /// <summary>
        /// 用于诊断显示的事件名，不作为唯一标识。
        /// </summary>
        public readonly string EventName;

        /// <summary>
        /// 用于诊断关联的事件哈希，可能冲突，不用于持久化标识。
        /// </summary>
        public readonly int EventHash;

        /// <summary>
        /// 按给定的标识、时钟计数和事件信息构造追踪范围，不校验这些值。
        /// </summary>
        public TraceScope(long scopeId, long startTimestamp, string eventName, int eventHash)
        {
            ScopeId = scopeId;
            StartTimestamp = startTimestamp;
            EventName = eventName;
            EventHash = eventHash;
        }
    }
}
