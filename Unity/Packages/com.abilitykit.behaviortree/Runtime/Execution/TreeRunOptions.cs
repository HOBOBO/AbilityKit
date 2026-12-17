namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 配置树实例的随机流派生、根节点完成策略及生命周期异常处理。
    /// </summary>
    public sealed class TreeRunOptions
    {
        /// <summary>
        /// 用于从节点标识派生各节点独立随机流的树种子。
        /// </summary>
        public ulong Seed { get; set; } = 0x12345678UL;
        /// <summary>
        /// 主执行栈完成后是否自动启动新一轮执行；默认关闭，由宿主读取完成结果后按需重启。
        /// </summary>
        public bool RestartWhenComplete { get; set; }
        /// <summary>
        /// 调试观察用的实例名称；非空时实例会注册到调试注册表。
        /// </summary>
        public string? DebugName { get; set; }
        /// <summary>
        /// 用于区分树实例归属者的可选调试标签。
        /// </summary>
        public string? DebugOwnerLabel { get; set; }
        /// <summary>
        /// 生命周期回调异常的处理策略；默认在必要清理后向宿主抛出。
        /// </summary>
        public LifecycleExceptionPolicy LifecycleExceptionPolicy { get; set; } = LifecycleExceptionPolicy.Throw;
    }
}
