namespace AbilityKit.BehaviorTree.Nodes
{
    using AbilityKit.BehaviorTree.Definition;
    using AbilityKit.BehaviorTree.Execution;

    /// <summary>
    /// 只产出成功或失败的条件叶节点；子类只需实现布尔判定。
    /// </summary>
    public abstract class ConditionNodeBase : NodeBase
    {
        /// <summary>
        /// 使用当前执行上下文判断条件是否成立；被登记的条件也可能在重评估阶段调用此方法。
        /// </summary>
        protected abstract bool Validate(ExecutionContext context);

        /// <summary>
        /// 执行条件判定，将真映射为成功、假映射为失败，不返回运行中。
        /// </summary>
        public sealed override NodeState OnTick(ExecutionContext context)
            => Validate(context) ? NodeState.Success : NodeState.Failure;
    }
}
