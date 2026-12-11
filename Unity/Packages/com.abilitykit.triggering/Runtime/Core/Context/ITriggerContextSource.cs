namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 为运行器提供当前宿主上下文，不管理上下文对象的生命周期。
    /// </summary>
    public interface ITriggerContextSource<TCtx>
    {
        /// <summary>
        /// 取得本次派发的宿主上下文；运行器在开始执行前调用。
        /// </summary>
        TCtx GetContext();
    }
}
