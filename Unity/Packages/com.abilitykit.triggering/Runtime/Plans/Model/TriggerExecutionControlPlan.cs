namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 指定触发器实例的执行次数或冷却限制，不是动作调度模式。
    /// </summary>
    public enum ETriggerExecutionMode : byte
    {
        /// <summary>
        /// 不限制该实例的执行次数或间隔。
        /// </summary>
        Always = 0,
        /// <summary>
        /// 只允许该实例使用一次执行资格。
        /// </summary>
        Once = 1,
        /// <summary>
        /// 在执行间隔满足后允许下一次执行。
        /// </summary>
        Cooldown = 2,
        /// <summary>
        /// 按最大执行次数门控，不主动重复调用或创建定时器。
        /// </summary>
        Repeat = 3,
    }

    /// <summary>
    /// 触发器实例执行门控的静态配置；执行计数与时间戳由运行时实例持有。
    /// </summary>
    public readonly struct TriggerExecutionControlPlan
    {
        /// <summary>
        /// 无需次数或冷却限制的默认配置。
        /// </summary>
        public static TriggerExecutionControlPlan Always => default;

        /// <summary>
        /// 决定解释次数上限还是冷却时间，二者不会自动叠加。
        /// </summary>
        public readonly ETriggerExecutionMode Mode;
        /// <summary>
        /// 重复模式下的执行次数上限；非正数表示不限次数。
        /// </summary>
        public readonly int MaxExecutions;
        /// <summary>
        /// 冷却模式下的最小毫秒间隔；非正数不限制执行间隔。
        /// </summary>
        public readonly float CooldownMs;

        /// <summary>
        /// 保存模式及其候选参数；不在构造时校验或推进执行状态。
        /// </summary>
        public TriggerExecutionControlPlan(ETriggerExecutionMode mode, int maxExecutions = 0, float cooldownMs = 0f)
        {
            Mode = mode;
            MaxExecutions = maxExecutions;
            CooldownMs = cooldownMs;
        }

        /// <summary>
        /// 检查始终执行模式且没有正冷却、没有显式次数；不等同于所有不受限配置。
        /// </summary>
        public bool IsDefault => Mode == ETriggerExecutionMode.Always && MaxExecutions == 0 && CooldownMs <= 0f;
    }
}
