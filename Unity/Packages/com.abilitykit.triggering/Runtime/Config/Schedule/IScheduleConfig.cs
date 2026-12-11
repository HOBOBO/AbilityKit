namespace AbilityKit.Triggering.Runtime.Config.Schedule
{
    /// <summary>
    /// 调度配置接口（静态配置数据）
    /// </summary>
    public interface IScheduleConfig
    {
        /// <summary>
        /// 决定立即执行、间隔推进或等待宿主驱动的方式。
        /// </summary>
        EScheduleMode Mode { get; }
        /// <summary>
        /// 配置的延迟或持续时间，单位为毫秒；解释取决于调度模式。
        /// </summary>
        float DurationMs { get; }
        /// <summary>
        /// 周期或持续推进的毫秒间隔。
        /// </summary>
        float PeriodMs { get; }
        /// <summary>
        /// 推进次数限制；接受无限次的模式以负一表示不限制。
        /// </summary>
        int MaxExecutions { get; }
        /// <summary>
        /// 传给支持中断的调度实现的许可标志。
        /// </summary>
        bool CanBeInterrupted { get; }
        /// <summary>
        /// 表示无需按非即时行为装配；默认实现检查即时模式且两项时间为零。
        /// </summary>
        bool IsEmpty { get; }
    }
}
