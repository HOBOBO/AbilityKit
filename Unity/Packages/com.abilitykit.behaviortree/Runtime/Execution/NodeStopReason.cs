namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 标记节点停止回调的触发原因，区别正常完成、主动中断和故障清理。
    /// </summary>
    public enum NodeStopReason
    {
        /// <summary>
        /// 当前没有停止回调正在执行，或记录来自非停止回调。
        /// </summary>
        None = 0,
        /// <summary>
        /// 节点执行完成并正常出栈，包括成功和失败两种结果。
        /// </summary>
        Completed = 1,
        /// <summary>
        /// 宿主禁用树时停止仍在执行的节点。
        /// </summary>
        Disabled = 2,
        /// <summary>
        /// 树实例释放时停止仍在执行的节点。
        /// </summary>
        Disposed = 3,
        /// <summary>
        /// 树重新启动前停止旧执行路径上的节点。
        /// </summary>
        Restarted = 4,
        /// <summary>
        /// 条件中止或分支退出时，连带停止正在执行的节点。
        /// </summary>
        Aborted = 5,
        /// <summary>
        /// 装饰器抢占时停止其运行中的后代节点。
        /// </summary>
        Preempted = 6,
        /// <summary>
        /// 启用时启动根节点失败，运行时清理已进入执行栈的节点。
        /// </summary>
        EnableFailed = 7,
        /// <summary>
        /// 为恢复相关的停止原因保留；当前快照恢复不调用停止回调。
        /// </summary>
        Restored = 8,
        /// <summary>
        /// 运行中发生故障时，用于停止仍在执行的节点。
        /// </summary>
        Faulted = 9,
    }
}
