using System;

namespace AbilityKit.Triggering.Runtime.Config.Schedule
{
    /// <summary>
    /// 调度配置实现（静态配置数据）
    /// </summary>
    [Serializable]
    public struct ScheduleConfig : IScheduleConfig
    {
        /// <summary>
        /// 决定立即执行、间隔推进或等待宿主驱动的方式。
        /// </summary>
        public EScheduleMode Mode { get; set; }
        /// <summary>
        /// 配置的延迟或持续时间，单位为毫秒；解释取决于调度模式。
        /// </summary>
        public float DurationMs { get; set; }
        /// <summary>
        /// 周期或持续推进的毫秒间隔。
        /// </summary>
        public float PeriodMs { get; set; }
        /// <summary>
        /// 推进次数限制；接受无限次的模式以负一表示不限制。
        /// </summary>
        public int MaxExecutions { get; set; }
        /// <summary>
        /// 传给支持中断的调度实现的许可标志。
        /// </summary>
        public bool CanBeInterrupted { get; set; }

        /// <summary>
        /// 构造无需登记调度的即时配置。
        /// </summary>
        public static ScheduleConfig Transient => new ScheduleConfig { Mode = EScheduleMode.Transient };

        /// <summary>
        /// 构造延迟一次执行的配置，延迟以毫秒计。
        /// </summary>
        public static ScheduleConfig Timed(float delayMs) => new ScheduleConfig
        {
            Mode = EScheduleMode.Timed,
            DurationMs = delayMs
        };

        /// <summary>
        /// 构造按毫秒间隔重复推进的配置。
        /// </summary>
        public static ScheduleConfig Periodic(float periodMs, int maxExecutions = -1) => new ScheduleConfig
        {
            Mode = EScheduleMode.Periodic,
            PeriodMs = periodMs,
            MaxExecutions = maxExecutions
        };

        /// <summary>
        /// 同时保存首次延迟和后续周期的配置，两者均以毫秒计。
        /// </summary>
        public static ScheduleConfig TimedPeriodic(float delayMs, float periodMs, int maxExecutions = -1) => new ScheduleConfig
        {
            Mode = EScheduleMode.Periodic,
            DurationMs = delayMs,
            PeriodMs = periodMs,
            MaxExecutions = maxExecutions
        };

        /// <summary>
        /// 外部生命周期控制的持续 tick 行为。
        /// PeriodMs 表示 tick 间隔，0 表示每帧；DurationMs 小于等于 0 表示不由调度配置自动结束。
        /// </summary>
        /// <param name="periodMs">tick 间隔，0=每帧</param>
        /// <param name="maxExecutions">最大 tick 次数，-1=无限</param>
        /// <param name="canBeInterrupted">是否可被中断</param>
        /// <param name="durationMs">最大持续时间，0=无限</param>
        public static ScheduleConfig Continuous(float periodMs = 0, int maxExecutions = -1, bool canBeInterrupted = true, float durationMs = 0) => new ScheduleConfig
        {
            Mode = EScheduleMode.Continuous,
            DurationMs = durationMs,
            PeriodMs = periodMs,
            CanBeInterrupted = canBeInterrupted,
            MaxExecutions = maxExecutions
        };

        /// <summary>
        /// 兼容旧调用：仅声明是否可中断和最大 tick 次数。
        /// </summary>
        public static ScheduleConfig Continuous(bool canBeInterrupted, int maxExecutions = -1) => Continuous(0, maxExecutions, canBeInterrupted);

        /// <summary>
        /// 语义更明确的旧式入口：仅声明是否可中断和最大 tick 次数。
        /// </summary>
        public static ScheduleConfig ContinuousInterruptible(bool canBeInterrupted = true, int maxExecutions = -1) => Continuous(0, maxExecutions, canBeInterrupted);

        /// <summary>
        /// 表示无需按非即时行为装配；默认实现检查即时模式且两项时间为零。
        /// </summary>
        public bool IsEmpty => Mode == EScheduleMode.Transient && DurationMs == 0 && PeriodMs == 0;
    }
}
