namespace AbilityKit.BehaviorTree.Nodes
{
    /// <summary>
    /// 为节点自有的可变状态提供快照接口；通用节点状态、父节点游标与随机流由运行时另外处理。
    /// </summary>
    public interface NodeStateful
    {
        /// <summary>
        /// 捕获当前节点自有状态，返回与本节点恢复实现配对的文本载荷，不推进节点。
        /// </summary>
        string CaptureState();
        /// <summary>
        /// 将此前捕获的载荷恢复到已初始化节点，不依赖启动或推进回调。
        /// 节点实现负责判断其自定义载荷是否有效。
        /// </summary>
        void RestoreState(string payload);
    }
}
