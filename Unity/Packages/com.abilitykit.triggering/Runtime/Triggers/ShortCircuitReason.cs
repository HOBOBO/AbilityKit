namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 生命周期回调与追踪记录使用的原始短路原因。
    /// </summary>
    public enum ShortCircuitReason
    {
        /// <summary>
        /// 未指定短路原因。
        /// </summary>
        None = 0,

        /// <summary>
        /// 执行控制请求停止事件向后续触发器传播。
        /// </summary>
        StopPropagation = 1,

        /// <summary>
        /// 执行控制请求取消当前执行链。
        /// </summary>
        Cancel = 2,

        /// <summary>
        /// 父级执行链阻止了当前触发器。
        /// </summary>
        ParentBlocked = 3,

        /// <summary>
        /// 触发器条件未通过。
        /// </summary>
        ConditionFailed = 4,

        /// <summary>
        /// 动作执行被中断。
        /// </summary>
        ActionInterrupted = 5,

        /// <summary>
        /// 执行达到限制。
        /// </summary>
        LimitReached = 6,

        /// <summary>
        /// 前置守卫检查未通过。
        /// </summary>
        GuardFailed = 7,

        /// <summary>
        /// 受到更高优先级触发器的阻挡。
        /// </summary>
        InterruptedByHigherPriority = 8,

        /// <summary>
        /// 受到条件未通过的触发器的阻挡。
        /// </summary>
        InterruptedByFailedCondition = 9,
    }
}
