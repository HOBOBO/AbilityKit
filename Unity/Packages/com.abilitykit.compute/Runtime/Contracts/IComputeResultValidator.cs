namespace AbilityKit.Compute
{
    /// <summary>
    /// 在后端链接受计算结果前，按业务约束检查输出。
    /// </summary>
    public interface IComputeResultValidator<TInput, TOutput>
        where TInput : unmanaged
        where TOutput : unmanaged
    {
        /// <summary>
        /// 检查缓冲区前 <paramref name="count"/> 个元素；拒绝时提供原因。
        /// </summary>
        /// <remarks>
        /// 在执行线程同步调用。拒绝或抛出异常时，后端链记录 <see cref="ComputeAttemptOutcome.InvalidOutput"/> 并继续回退。
        /// </remarks>
        bool Validate(TInput[] inputs, TOutput[] outputs, int count, out string reason);
    }
}
