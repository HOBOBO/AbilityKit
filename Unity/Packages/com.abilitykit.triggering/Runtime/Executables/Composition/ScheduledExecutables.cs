using System;
using AbilityKit.Triggering.Runtime.Context;

namespace AbilityKit.Triggering.Runtime.Executable
{
    /// <summary>
    /// 提供一次定时调用的调度元数据；节点执行只转发到主体。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.Timed, "Timed", isComposite: false, isScheduled: true, defaultDurationMs: 1000f)]
    public sealed class TimedExecutable : ISimpleExecutable, IScheduledExecutable
    {
        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "Timed";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.Timed, "Timed", isScheduled: true, defaultDurationMs: DurationMs);
        /// <summary>
        /// 包装节点被调用时转发到的内部可执行对象。
        /// </summary>
        public ISimpleExecutable Inner { get; set; }
        /// <summary>
        /// 向外部调度声明此包装对象预期的推进方式。
        /// </summary>
        public Config.EScheduleMode ScheduleMode => Config.EScheduleMode.Timed;
        /// <summary>
        /// 向调用方标明该包装对象是否声明周期执行。
        /// </summary>
        public bool IsPeriodic => false;
        /// <summary>
        /// 提供给外部调度的周期毫秒值；非周期包装节点返回零。
        /// </summary>
        public float PeriodMs => 0f;
        /// <summary>
        /// 描述该节点期望的持续或延迟毫秒数，不会自行计时。
        /// </summary>
        public float DurationMs { get; set; } = 1000f;
        /// <summary>
        /// 供外部调度器判断是否允许常规中断。
        /// </summary>
        public bool CanBeInterrupted { get; set; } = true;

        /// <summary>
        /// 调用已有主体；无主体时跳过。延迟时间由外部调度解释。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            return Inner?.Execute(ctx) ?? ExecutionResult.Skipped("No inner executable");
        }
    }

    /// <summary>
    /// 带周期元数据及完成通知的兼容包装器；外部调用决定推进时机。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.Periodic, "Periodic", isComposite: false, isScheduled: true, defaultPeriodMs: 100f)]
    public class PeriodicExecutable : ISimpleExecutable, IScheduledExecutable
    {
        /// <summary>
        /// 每次主体正常返回后同步通知；无主体时也会通知，不隔离订阅异常。
        /// </summary>
        public event Action<ActionContext> OnPeriodExecuted;

        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "Periodic";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.Periodic, "Periodic", isScheduled: true, defaultPeriodMs: PeriodMs);
        /// <summary>
        /// 包装节点被调用时转发到的内部可执行对象。
        /// </summary>
        public ISimpleExecutable Inner { get; set; }
        /// <summary>
        /// 向外部调度声明此包装对象预期的推进方式。
        /// </summary>
        public Config.EScheduleMode ScheduleMode => Config.EScheduleMode.Periodic;
        /// <summary>
        /// 向调用方标明该包装对象是否声明周期执行。
        /// </summary>
        public bool IsPeriodic => true;
        /// <summary>
        /// 提供给外部调度的周期毫秒值；非周期包装节点返回零。
        /// </summary>
        public float PeriodMs { get; set; } = 100f;
        /// <summary>
        /// 描述该节点期望的持续或延迟毫秒数，不会自行计时。
        /// </summary>
        public float DurationMs { get; set; } = 0f;
        /// <summary>
        /// 供外部调度器判断是否允许常规中断。
        /// </summary>
        public bool CanBeInterrupted { get; set; } = true;

        /// <summary>
        /// 调用主体并通知一次周期执行；结果为失败或跳过仍会通知正常返回的调用。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            var result = Inner?.Execute(ctx) ?? ExecutionResult.Skipped("No inner executable");
            OnPeriodExecuted?.Invoke(ctx);
            return result;
        }
    }

    /// <summary>
    /// 标记由外部驱动的兼容包装节点，不维护本地计时进度。
    /// </summary>
    [ExecutableTypeId(TypeIdRegistry.Executable.External, "External", isComposite: false, isScheduled: true)]
    public sealed class ExternalControlledExecutable : ISimpleExecutable, IScheduledExecutable
    {
        /// <summary>
        /// 供兼容执行器诊断与类型识别的固定名称。
        /// </summary>
        public string Name => "External";
        /// <summary>
        /// 报告本节点的类型标识及组合或调度能力，不代表本次结果。
        /// </summary>
        public ExecutableMetadata Metadata => new(TypeIdRegistry.Executable.External, "External", isScheduled: true, defaultDurationMs: DurationMs);
        /// <summary>
        /// 包装节点被调用时转发到的内部可执行对象。
        /// </summary>
        public ISimpleExecutable Inner { get; set; }
        /// <summary>
        /// 向外部调度声明此包装对象预期的推进方式。
        /// </summary>
        public Config.EScheduleMode ScheduleMode => Config.EScheduleMode.External;
        /// <summary>
        /// 向调用方标明该包装对象是否声明周期执行。
        /// </summary>
        public bool IsPeriodic => false;
        /// <summary>
        /// 提供给外部调度的周期毫秒值；非周期包装节点返回零。
        /// </summary>
        public float PeriodMs => 0f;
        /// <summary>
        /// 描述该节点期望的持续或延迟毫秒数，不会自行计时。
        /// </summary>
        public float DurationMs { get; set; }
        /// <summary>
        /// 供外部调度器判断是否允许常规中断。
        /// </summary>
        public bool CanBeInterrupted { get; set; } = true;

        /// <summary>
        /// 在宿主显式调用时执行主体；无主体时跳过。
        /// </summary>
        public ExecutionResult Execute(ActionContext ctx)
        {
            return Inner?.Execute(ctx) ?? ExecutionResult.Skipped("No inner executable");
        }
    }

    /// <summary>
    /// 为旧式可执行对象补充调度元数据，不把它加入调度器。
    /// </summary>
    public static class ScheduledExecutableFactory
    {
        /// <summary>
        /// 包装一次延迟执行并记录毫秒时长，不登记实际任务。
        /// </summary>
        public static IScheduledExecutable WrapTimed(ISimpleExecutable inner, float durationMs)
        {
            return new TimedExecutable { Inner = inner, DurationMs = durationMs };
        }

        /// <summary>
        /// 包装按毫秒间隔执行的主体；保留次数参数以兼容签名，目前不写入包装对象。
        /// </summary>
        public static IScheduledExecutable WrapPeriodic(ISimpleExecutable inner, float periodMs, int maxExecutions = 0)
        {
            return new PeriodicExecutable { Inner = inner, PeriodMs = periodMs };
        }

        /// <summary>
        /// 包装需由宿主显式调用的主体，不自动执行。
        /// </summary>
        public static IScheduledExecutable WrapExternal(ISimpleExecutable inner)
        {
            return new ExternalControlledExecutable { Inner = inner };
        }
    }
}
