namespace AbilityKit.BehaviorTree.Definition
{
    /// <summary>
    /// 表示节点或整棵树的执行状态。
    /// </summary>
    public enum NodeState
    {
        /// <summary>
        /// 尚未开始执行，或运行状态已重置。
        /// </summary>
        Inactive = 0,
        /// <summary>
        /// 执行尚未完成，需要后续推进。
        /// </summary>
        Running = 1,
        /// <summary>
        /// 执行完成，结果为成功。
        /// </summary>
        Success = 2,
        /// <summary>
        /// 执行完成，结果为失败。
        /// </summary>
        Failure = 3,
        /// <summary>
        /// 树因运行异常进入故障状态，不等同于节点返回失败。
        /// </summary>
        Faulted = 4,
    }
}
