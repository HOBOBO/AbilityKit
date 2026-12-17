namespace AbilityKit.BehaviorTree.Definition
{
    /// <summary>
    /// 描述节点在行为树中的结构角色，由注册信息提供给校验与编译过程。
    /// </summary>
    public enum NodeKind
    {
        /// <summary>
        /// 组合节点，按自身策略组织和推进子节点。
        /// </summary>
        Composite = 0,
        /// <summary>
        /// 装饰节点，包装一个子节点并控制其执行或结果。
        /// </summary>
        Decorator = 1,
        /// <summary>
        /// 条件节点，返回判断结果并可参与条件重评估。
        /// </summary>
        Condition = 2,
        /// <summary>
        /// 动作节点，执行领域行为并报告执行状态。
        /// </summary>
        Action = 3,
    }
}
