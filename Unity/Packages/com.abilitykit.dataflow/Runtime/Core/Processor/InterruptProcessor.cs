namespace AbilityKit.Dataflow
{
    /// <summary>
    /// 可阻止后续阶段执行，但当前阶段仍计算并返回输出。
    /// </summary>
    /// <typeparam name="TInput">输入类型</typeparam>
    /// <typeparam name="TOutput">输出类型</typeparam>
    public abstract class InterruptProcessor<TInput, TOutput> : DataflowProcessor<TInput, TOutput>
    {
        /// <summary>
        /// 先判断是否标记中断，再转换输入；转换能够读到当前的中断标记。
        /// </summary>
        protected sealed override TOutput OnProcess(TInput input, IDataflowContext context)
        {
            if (ShouldInterrupt(input, context))
            {
                context.Abort();
            }
            return Transform(input, context);
        }

        /// <summary>
        /// 判断是否在转换前设置上下文中断标记。
        /// </summary>
        protected abstract bool ShouldInterrupt(TInput input, IDataflowContext context);

        /// <summary>
        /// 计算当前阶段的输出，即使已标记中断也会调用。
        /// </summary>
        protected abstract TOutput Transform(TInput input, IDataflowContext context);
    }
}
