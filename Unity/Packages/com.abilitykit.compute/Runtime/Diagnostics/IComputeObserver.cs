namespace AbilityKit.Compute
{
    /// <summary>
    /// 接收后端链的逐次诊断，不参与后端选择或输出验收。
    /// </summary>
    public interface IComputeObserver
    {
        /// <summary>
        /// 在每次尝试结束后同步接收其最终状态；空链不触发回调。
        /// </summary>
        /// <remarks>
        /// 回调在执行线程调用，回调异常不会中断后端链执行或回退。
        /// </remarks>
        void OnAttempt(string operationId, int itemCount, in ComputeAttempt attempt);
    }
}
