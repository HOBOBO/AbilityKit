namespace AbilityKit.Continuous
{
    /// <summary>
    /// 持续体结束原因
    /// </summary>
    public enum ContinuousEndReason
    {
        /// <summary>
        /// 实例达到完成条件后正常结束。
        /// </summary>
        Completed,
        /// <summary>
        /// 实例受到中断。
        /// </summary>
        Interrupted,
        /// <summary>
        /// 实例关联的来源已结束。
        /// </summary>
        SourceEnded,
        /// <summary>
        /// 调用方以清理为原因结束实例或解除登记；解除登记不等于结束。
        /// </summary>
        CleanedUp,
    }
}
