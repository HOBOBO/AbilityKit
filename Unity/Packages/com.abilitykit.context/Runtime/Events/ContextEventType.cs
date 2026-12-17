namespace AbilityKit.Context
{
    /// <summary>
    /// 上下文事件类型
    /// </summary>
    public enum ContextEventType
    {
        /// <summary>
        /// 实体已登记，可通过注册表查询。
        /// </summary>
        Created = 0,
        /// <summary>
        /// 属性被写入或移除，载荷字段解释取决于发出操作。
        /// </summary>
        Updated = 1,
        /// <summary>
        /// 删除提交前，原实例仍可供观察者查询。
        /// </summary>
        Destroying = 2,
        /// <summary>
        /// 实体已从注册表删除。
        /// </summary>
        Destroyed = 3,
        /// <summary>
        /// 流程已登记。
        /// </summary>
        FlowCreated = 4,
        /// <summary>
        /// 流程已切换到通知所带的新阶段。
        /// </summary>
        FlowPhaseChanged = 5
    }
}
