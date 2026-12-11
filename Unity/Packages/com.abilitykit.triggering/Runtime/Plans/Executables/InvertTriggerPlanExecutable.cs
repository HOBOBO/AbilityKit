using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 反转子节点返回的成功与失败，保留跳过及其原因；不捕获异常或撤销副作用。
    /// </summary>
    public sealed class InvertTriggerPlanExecutable : TriggerPlanExecutableBase
    {
        private readonly ITriggerPlanExecutable _child;

        /// <summary>
        /// 结果反转节点的诊断名称。
        /// </summary>
        public override string Name => "Invert";
        /// <summary>
        /// 标识为结果反转节点。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Invert;
        /// <summary>
        /// 待反转结果的节点；为空时跳过。
        /// </summary>
        public ITriggerPlanExecutable Child => _child;

        /// <summary>
        /// 装配待执行的子节点和外层进入条件。
        /// </summary>
        public InvertTriggerPlanExecutable(ITriggerPlanExecutable child, ITriggerPlanCondition condition = null, float weight = 1f)
            : base(condition, weight)
        {
            _child = child;
        }

        /// <summary>
        /// 互换成功与失败，并将跳过结果连同原因保留。
        /// </summary>
        protected override TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
        {
            if (_child == null)
                return TriggerPlanExecutionResult.Skipped("Invert child is empty");

            var result = _child.Execute(args, in ctx);
            if (result.IsFailed)
                return TriggerPlanExecutionResult.Success();

            if (result.IsSuccess)
                return TriggerPlanExecutionResult.Failed("Invert child succeeded");

            return TriggerPlanExecutionResult.Skipped(result.Reason);
        }
    }
}
