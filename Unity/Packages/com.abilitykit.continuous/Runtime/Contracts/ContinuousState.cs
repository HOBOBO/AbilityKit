namespace AbilityKit.Continuous
{
    /// <summary>
    /// 持续体状态
    /// </summary>
    public enum ContinuousState
    {
        /// <summary>
        /// 未激活；仅凭该状态不能判断业务资源是否已释放。
        /// </summary>
        Inactive,
        /// <summary>
        /// 正在进入活动状态。
        /// </summary>
        Activating,
        /// <summary>
        /// 处于活动状态。
        /// </summary>
        Active,
        /// <summary>
        /// 已暂停，尚未进入终态。
        /// </summary>
        Paused,
        /// <summary>
        /// 正常结束的终态。
        /// </summary>
        Expired,
        /// <summary>
        /// 中止后的终态。
        /// </summary>
        Aborted,
    }
}
