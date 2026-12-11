using System.Collections.Generic;
using AbilityKit.Core.Timing;

namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 性能监控追踪器实现
    /// </summary>
    public sealed class PerformanceTriggerTracer<TCtx> : ITriggerTracer<TCtx>
    {
        private readonly List<TriggerTraceRecord> _records = new List<TriggerTraceRecord>();
        private long _nextScopeId = 1;

        /// <summary>
        /// 当前缓冲的记录列表视图，后续追加或清除会反映在同一视图上。
        /// </summary>
        public IReadOnlyList<TriggerTraceRecord> Records => _records;

        /// <summary>
        /// 分配一个追踪序号，以单调时间戳和事件身份创建范围。
        /// </summary>
        public TraceScope BeginTrace<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args)
        {
            var scopeId = _nextScopeId++;
            var timestamp = MonotonicTime.GetTimestamp();
            var eventName = key.StringId ?? key.IntId.ToString();
            return new TraceScope(scopeId, timestamp, eventName, key.GetHashCode());
        }

        /// <summary>
        /// 将记录追加到缓冲，不在此处汇总或重新排序。
        /// </summary>
        public void RecordTrigger<TArgs>(TraceScope scope, TriggerTraceRecord record)
        {
            _records.Add(record);
        }

        /// <summary>
        /// 范围结束时不清空已记录内容，读取方可在随后统一处理。
        /// </summary>
        public void EndTrace(TraceScope scope)
        {
            /*
             * 可以在这里清理或处理记录的追踪数据
             */
        }

        /// <summary>
        /// 清空已记录的结果，不重置追踪序号。
        /// </summary>
        public void Clear()
        {
            _records.Clear();
        }
    }
}
