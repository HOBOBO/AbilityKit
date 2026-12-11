using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 进入后尝试执行可选子节点；正常返回时丢弃其结果并报告本节点失败，不拦截子节点异常。
    /// </summary>
    public sealed class FailTriggerPlanExecutable : TriggerPlanExecutableBase
    {
        private readonly ITriggerPlanExecutable _child;
        private readonly string _reason;

        /// <summary>
        /// 显式失败节点的诊断名称。
        /// </summary>
        public override string Name => "Fail";
        /// <summary>
        /// 标识为显式失败节点。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Fail;
        /// <summary>
        /// 报告失败前执行的可选节点；其副作用不因失败被撤销。
        /// </summary>
        public ITriggerPlanExecutable Child => _child;
        /// <summary>
        /// 子节点正常返回时用于失败结果的原因。
        /// </summary>
        public string Reason => _reason;

        /// <summary>
        /// 指定可选子节点与失败原因；空原因用内置的默认说明。
        /// </summary>
        public FailTriggerPlanExecutable(ITriggerPlanExecutable child = null, string reason = null, ITriggerPlanCondition condition = null, float weight = 1f)
            : base(condition, weight)
        {
            _child = child;
            _reason = string.IsNullOrEmpty(reason) ? "Fail node executed" : reason;
        }

        /// <summary>
        /// 运行可选子节点，正常返回后用本节点的原因报告失败。
        /// </summary>
        protected override TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
        {
            _child?.Execute(args, in ctx);
            return TriggerPlanExecutionResult.Failed(_reason);
        }
    }
}
