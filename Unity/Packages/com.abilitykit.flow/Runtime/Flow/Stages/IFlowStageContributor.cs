namespace AbilityKit.Ability.Flow.Stages
{
    /// <summary>
    /// 为基于阶段的根节点组装提供可选扩展节点。
    /// </summary>
    public interface IFlowStageContributor<in TArgs>
    {
        /// <summary>
        /// 提供贡献者排序键；内置提供器按此值升序，同值保留输入顺序。
        /// </summary>
        int Order { get; }
        /// <summary>
        /// 在构建时判断是否参与指定阶段。
        /// </summary>
        bool CanContribute(FlowStageKey stage);
        /// <summary>
        /// 为阶段和本次参数构建节点；返回空引用表示不贡献。
        /// </summary>
        IFlowNode CreateNode(FlowStageKey stage, TArgs args);
    }
}
