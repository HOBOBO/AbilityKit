namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 区分执行成功、未进入有效分支和执行失败。
    /// </summary>
    public enum ETriggerPlanExecutionStatus : byte
    {
        /// <summary>
        /// 正常完成，可能没有执行任何动作。
        /// </summary>
        Success = 0,
        /// <summary>
        /// 没有执行有效分支，例如条件不满足；不等同于失败。
        /// </summary>
        Skipped = 1,
        /// <summary>
        /// 节点报告失败；不意味着此前的副作用已回滚。
        /// </summary>
        Failed = 2,
    }
}
