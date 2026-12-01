using AbilityKit.Core.Eventing;

namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 为一次事件派发建立追踪范围并接收执行记录。
    /// </summary>
    /// <remarks>
    /// 普通运行器在派发线程上调用此接口，隔离并记录追踪回调异常。若同线程发生嵌套派发，追踪范围也可以嵌套。
    /// </remarks>
    public interface ITriggerTracer<TCtx>
    {
        /// <summary>
        /// 为即将处理的事件派发创建追踪范围。
        /// </summary>
        /// <returns>本次派发的范围标记；普通运行器把默认结构值也视为有效标记。</returns>
        TraceScope BeginTrace<TArgs>(EventKey<TArgs> key, in TArgs args);

        /// <summary>
        /// 向给定范围写入条件求值、执行或短路记录。
        /// </summary>
        /// <param name="scope">由此追踪器为当前派发返回的范围标记。</param>
        /// <param name="record">此次通知携带的诊断记录。</param>
        void RecordTrigger<TArgs>(TraceScope scope, TriggerTraceRecord record);

        /// <summary>
        /// 结束已成功开启的追踪范围；普通运行器在退出派发循环时尝试结束，即使循环因异常退出。
        /// </summary>
        void EndTrace(TraceScope scope);
    }
}
