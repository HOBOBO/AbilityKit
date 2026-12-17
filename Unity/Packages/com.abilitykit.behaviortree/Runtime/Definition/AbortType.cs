namespace AbilityKit.BehaviorTree.Definition
{
    /// <summary>
    /// 指定组合节点在已完成的条件重新求值后，允许中止哪些运行分支。
    /// </summary>
    public enum AbortType
    {
        /// <summary>
        /// 不因条件重评估中止运行分支。
        /// </summary>
        None = 0,
        /// <summary>
        /// 条件结果变化时，中止所属组合节点当前运行的分支。
        /// </summary>
        Self = 1,
        /// <summary>
        /// 条件变为成功时，仅中止排在该条件所属分支之后的运行分支。
        /// </summary>
        LowerPriority = 2,
        /// <summary>
        /// 条件结果变化时，中止所属组合节点当前运行的分支，不限制分支优先级。
        /// </summary>
        Both = 3,
    }
}
