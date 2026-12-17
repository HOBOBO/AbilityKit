namespace AbilityKit.Ability.Flow.Stages
{
    /// <summary>
    /// 为分阶段编排提供各阶段的主体节点。
    /// </summary>
    public interface IStagedFlowProvider<in TArgs>
    {
        /// <summary>
        /// 创建指定阶段的主体节点；返回空引用表示本阶段没有主体。
        /// </summary>
        IFlowNode CreateStage(FlowStageKey stage, TArgs args);
    }
}
