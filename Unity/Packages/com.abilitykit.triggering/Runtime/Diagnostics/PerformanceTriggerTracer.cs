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

        public IReadOnlyList<TriggerTraceRecord> Records => _records;

        public TraceScope BeginTrace<TArgs>(AbilityKit.Core.Eventing.EventKey<TArgs> key, in TArgs args)
        {
            var scopeId = _nextScopeId++;
            var timestamp = MonotonicTime.GetTimestamp();
            var eventName = key.StringId ?? key.IntId.ToString();
            return new TraceScope(scopeId, timestamp, eventName, key.GetHashCode());
        }

        public void RecordTrigger<TArgs>(TraceScope scope, TriggerTraceRecord record)
        {
            _records.Add(record);
        }

        public void EndTrace(TraceScope scope)
        {
            // 可以在这里清理或处理记录的追踪数据
        }

        public void Clear()
        {
            _records.Clear();
        }
    }
}
