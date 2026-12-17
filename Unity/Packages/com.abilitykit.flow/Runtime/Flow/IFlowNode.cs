namespace AbilityKit.Ability.Flow
{
    /// <summary>
    /// 定义由运行器或组合节点串行调用的流程生命周期钩子；有可变状态的节点不应跨活动运行复用。
    /// </summary>
    public interface IFlowNode
    {
        /// <summary>
        /// 进入节点并初始化本轮状态；通常在首次推进前调用。
        /// </summary>
        void Enter(FlowContext ctx);
        /// <summary>
        /// 按调用方给定的秒数推进，返回运行中或终态；事件唤醒可能用零秒增量推进。
        /// </summary>
        FlowStatus Tick(FlowContext ctx, float deltaTime);
        /// <summary>
        /// 节点以返回状态结束后执行正常退出处理；非中断路径的收尾不等价于成功。
        /// </summary>
        void Exit(FlowContext ctx);
        /// <summary>
        /// 在外部停止或异常收尾时处理已进入节点的中断；调用方不保证再调用正常退出。
        /// </summary>
        void Interrupt(FlowContext ctx);
    }
}
