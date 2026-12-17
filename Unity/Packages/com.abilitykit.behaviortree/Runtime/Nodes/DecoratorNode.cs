namespace AbilityKit.BehaviorTree.Nodes
{
    using AbilityKit.BehaviorTree.Definition;
    using AbilityKit.BehaviorTree.Execution;

    /// <summary>
    /// 单子节点父节点基类。子类可转换子节点的完成结果，也可在入口或执行中给出覆盖结果。
    /// </summary>
    public abstract class DecoratorNode : ParentNodeBase
    {
        /// <summary>
        /// 可派发的唯一直接子节点索引固定为零。
        /// </summary>
        protected internal sealed override int CurrentChildIndex => 0;

        /// <summary>
        /// 转换子节点退出后的结果；基类保持结果不变。
        /// </summary>
        public virtual NodeState Decorate(NodeState state) => state;

        /// <summary>
        /// 尝试直接给出装饰节点结果。运行时可在派发子节点前检查，也可在子节点运行中检查是否抢占。
        /// 基类返回失败，表示未提供覆盖结果，输出值不使用。
        /// </summary>
        protected internal virtual bool TryTickOverride(ExecutionContext context, out NodeState state)
        {
            state = default;
            return false;
        }

    }
}
