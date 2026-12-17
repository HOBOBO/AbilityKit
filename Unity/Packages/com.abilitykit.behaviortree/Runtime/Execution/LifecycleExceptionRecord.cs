using System;

namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 记录一次节点生命周期回调异常及发生时的执行上下文。
    /// </summary>
    public sealed class LifecycleExceptionRecord
    {
        /// <summary>
        /// 发生异常的运行时节点标识；无法定位时为空字符串。
        /// </summary>
        public string NodeId { get; }
        /// <summary>
        /// 抛出异常的节点回调名称。
        /// </summary>
        public string Callback { get; }
        /// <summary>
        /// 停止回调发生时的原因；非停止回调为 <see cref="NodeStopReason.None"/>。
        /// </summary>
        public NodeStopReason StopReason { get; }
        /// <summary>
        /// 节点回调抛出的原始异常。
        /// </summary>
        public Exception Exception { get; }

        /// <summary>
        /// 创建回调异常记录；异常不能为空，空节点标识或回调名归一为空字符串。
        /// </summary>
        public LifecycleExceptionRecord(
            string nodeId,
            string callback,
            NodeStopReason stopReason,
            Exception exception)
        {
            NodeId = nodeId ?? "";
            Callback = callback ?? "";
            StopReason = stopReason;
            Exception = exception ?? throw new ArgumentNullException(nameof(exception));
        }
    }
}
