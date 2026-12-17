namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 决定运行时如何记录和传播节点启动、推进及停止回调的异常。
    /// </summary>
    public enum LifecycleExceptionPolicy
    {
        /// <summary>
        /// 完成必要清理后，将原始生命周期异常抛给宿主。
        /// </summary>
        Throw = 0,
        /// <summary>
        /// 记录但不向宿主抛出生命周期回调异常。
        /// 启动或推进异常会停止当前树；停止回调的异常不阻断其他节点清理。
        /// </summary>
        CaptureAndContinue = 1,
    }
}
