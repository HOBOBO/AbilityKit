using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 为执行树节点提供进入条件、分支条件或循环终止判断。
    /// </summary>
    public interface ITriggerPlanCondition
    {
        /// <summary>
        /// 使用当前事件参数和执行上下文求值；具体调用时机由使用该条件的节点决定。
        /// </summary>
        bool Evaluate<TCtx>(object args, in ExecCtx<TCtx> ctx)
            where TCtx : class;
    }
}
