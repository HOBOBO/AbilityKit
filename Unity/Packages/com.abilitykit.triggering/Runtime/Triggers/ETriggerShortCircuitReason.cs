namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 观察者和 Cue 上下文使用的短路原因。
    /// </summary>
    /// <remarks>
    /// 普通运行器只投影已接通的原因，其他原因回退为 <see cref="ETriggerShortCircuitReason.None"/>。
    /// 枚举值与生命周期原因数值相同，不代表普通运行器会逐值传递。
    /// </remarks>
    public enum ETriggerShortCircuitReason
    {
        /// <summary>
        /// 未指定原因，或者来源原因没有对应的投影。
        /// </summary>
        None = 0,

        /// <summary>
        /// 执行控制停止事件向后续触发器传播。
        /// </summary>
        StopPropagation = 1,

        /// <summary>
        /// 执行控制取消当前执行链。
        /// </summary>
        Cancel = 2,

        /// <summary>
        /// 父级执行链阻挡；普通运行器不投影此值。
        /// </summary>
        ParentBlocked = 3,

        /// <summary>
        /// 条件未通过。
        /// </summary>
        ConditionFailed = 4,

        /// <summary>
        /// 动作执行被中断；普通运行器不投影此值。
        /// </summary>
        ActionInterrupted = 5,

        /// <summary>
        /// 执行达到限制；普通运行器不投影此值。
        /// </summary>
        LimitReached = 6,

        /// <summary>
        /// 前置守卫未通过；普通运行器不投影此值。
        /// </summary>
        GuardFailed = 7,

        /// <summary>
        /// 受更高优先级触发器阻挡。
        /// </summary>
        InterruptedByHigherPriority = 8,

        /// <summary>
        /// 受条件未通过的触发器阻挡。
        /// </summary>
        InterruptedByFailedCondition = 9,
    }
}
