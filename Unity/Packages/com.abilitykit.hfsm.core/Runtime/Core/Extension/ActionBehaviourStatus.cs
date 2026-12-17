namespace AbilityKit.HFSM.Extension
{
    /// <summary>
    /// 区分一次动作行为推进的进行状态与终止结果。
    /// </summary>
    public enum ActionBehaviourStatus
    {
        /// <summary>
        /// 当前动作未终止，需要后续推进。
        /// </summary>
        Running = 0,
        /// <summary>
        /// 当前动作以成功结果终止。
        /// </summary>
        Success = 1,
        /// <summary>
        /// 当前动作以失败结果终止。
        /// </summary>
        Failure = 2,
        /// <summary>
        /// 当前动作被取消；组合节点如何汇总此结果由其规则决定。
        /// </summary>
        Cancelled = 3,
    }
}
