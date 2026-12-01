namespace AbilityKit.Dataflow
{
    /// <summary>
    /// 根据条件选择本阶段的输出分支，不自动中断后续阶段。
    /// </summary>
    /// <typeparam name="TInput">输入类型</typeparam>
    /// <typeparam name="TOutput">输出类型</typeparam>
    public abstract class ConditionalProcessor<TInput, TOutput> : DataflowProcessor<TInput, TOutput>
    {
        /// <summary>
        /// 求值一次条件，并执行其中一个分支。
        /// </summary>
        protected sealed override TOutput OnProcess(TInput input, IDataflowContext context)
        {
            if (ShouldProcess(input, context))
            {
                return OnProcessWhenTrue(input, context);
            }
            return OnProcessWhenFalse(input, context);
        }

        /// <summary>
        /// 判断是否执行真分支；返回假并不等于跳过后续阶段。
        /// </summary>
        protected abstract bool ShouldProcess(TInput input, IDataflowContext context);

        /// <summary>
        /// 计算条件为真时的输出。
        /// </summary>
        protected abstract TOutput OnProcessWhenTrue(TInput input, IDataflowContext context);

        /// <summary>
        /// 计算条件为假时的输出；默认返回输出类型的缺省值，而非透传输入。
        /// </summary>
        protected virtual TOutput OnProcessWhenFalse(TInput input, IDataflowContext context)
        {
            return default;
        }
    }
}
