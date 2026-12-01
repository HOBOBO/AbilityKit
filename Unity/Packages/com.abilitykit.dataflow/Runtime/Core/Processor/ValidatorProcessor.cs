namespace AbilityKit.Dataflow
{
    /// <summary>
    /// 验证输入；通过时原样返回，拒绝时标记上下文中断并返回失败输出。
    /// </summary>
    /// <typeparam name="TInput">输入类型</typeparam>
    public abstract class ValidatorProcessor<TInput> : DataflowProcessor<TInput, TInput>
    {
        /// <summary>
        /// 获取验证失败时返回的输出，默认使用输入类型的缺省值。
        /// </summary>
        protected virtual TInput DefaultOnFail => default;

        /// <summary>
        /// 执行验证，并在读取失败输出之前设置中断标记。
        /// </summary>
        protected sealed override TInput OnProcess(TInput input, IDataflowContext context)
        {
            if (!Validate(input, context))
            {
                context.Abort();
                return DefaultOnFail;
            }
            return input;
        }

        /// <summary>
        /// 判断输入是否满足业务条件；返回假由本处理器标记中断。
        /// </summary>
        protected abstract bool Validate(TInput input, IDataflowContext context);
    }
}
