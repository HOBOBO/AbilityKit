using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 即时模式直接执行子节点；其他模式只登记，不在当前调用执行子节点。
    /// 有效登记返回零计数成功，缺少调度器或登记失败时返回失败。
    /// </summary>
    public sealed class ScheduledTriggerPlanExecutable : TriggerPlanExecutableBase
    {
        /// <summary>
        /// 保存调度参数；非即时模式的准入和时间推进由执行树调度器负责。
        /// </summary>
        public ScheduledTriggerPlanExecutable(
            ITriggerPlanExecutable child,
            EScheduleMode scheduleMode,
            float intervalMs = 0f,
            int maxExecutions = -1,
            bool canBeInterrupted = true,
            ITriggerPlanCondition condition = null,
            float weight = 1f)
            : base(condition, weight)
        {
            Child = child;
            ScheduleMode = scheduleMode;
            IntervalMs = intervalMs;
            MaxExecutions = maxExecutions;
            CanBeInterrupted = canBeInterrupted;
        }

        /// <summary>
        /// 包含调度模式的诊断名称。
        /// </summary>
        public override string Name => $"Scheduled({ScheduleMode})";
        /// <summary>
        /// 标识为执行树调度节点。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Scheduled;

        /// <summary>
        /// 即时执行或提交给调度器的子节点，缺失时执行失败。
        /// </summary>
        public ITriggerPlanExecutable Child { get; }
        /// <summary>
        /// 决定直接执行还是通过调度器登记。
        /// </summary>
        public EScheduleMode ScheduleMode { get; }
        /// <summary>
        /// 提交给调度器的间隔，单位为毫秒。
        /// </summary>
        public float IntervalMs { get; }
        /// <summary>
        /// 传给调度器的执行次数限制；默认负一，由调度器解释。
        /// </summary>
        public int MaxExecutions { get; }
        /// <summary>
        /// 传给调度器的常规可中断标志。
        /// </summary>
        public bool CanBeInterrupted { get; }

        /// <summary>
        /// 立即模式直接调用；其他模式交给执行树调度器登记。
        /// </summary>
        protected override TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
        {
            if (Child == null)
            {
                return TriggerPlanExecutionResult.Failed("Scheduled child is null");
            }

            if (ScheduleMode == EScheduleMode.Transient)
                return Child.Execute(args, in ctx);

            if (ctx.ExecutionScheduler == null)
                return TriggerPlanExecutionResult.Failed("Scheduled execution requires an injected ITriggerExecutionScheduler.");

            var handle = ctx.ExecutionScheduler.Schedule(
                Child,
                args,
                in ctx,
                ScheduleMode,
                IntervalMs,
                MaxExecutions,
                CanBeInterrupted);
            return handle.IsValid
                ? TriggerPlanExecutionResult.None
                : TriggerPlanExecutionResult.Failed("Scheduled execution registration failed.");
        }
    }
}
