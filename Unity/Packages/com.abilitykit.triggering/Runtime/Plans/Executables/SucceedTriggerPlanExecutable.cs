using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 将子节点正常返回的结果转为成功并保留计数；子节点抛出的异常不转换。
    /// </summary>
    public sealed class SucceedTriggerPlanExecutable : TriggerPlanExecutableBase
    {
        private readonly ITriggerPlanExecutable _child;

        /// <summary>
        /// 显式成功节点的诊断名称。
        /// </summary>
        public override string Name => "Succeed";
        /// <summary>
        /// 标识为显式成功节点。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Succeed;
        /// <summary>
        /// 需运行的可选子节点；为空时返回零计数成功。
        /// </summary>
        public ITriggerPlanExecutable Child => _child;

        /// <summary>
        /// 装配待执行的子节点和外层进入条件，进入条件不通过时仍返回跳过。
        /// </summary>
        public SucceedTriggerPlanExecutable(ITriggerPlanExecutable child, ITriggerPlanCondition condition = null, float weight = 1f)
            : base(condition, weight)
        {
            _child = child;
        }

        /// <summary>
        /// 将已返回的子节点结果转换为成功，保留其计数。
        /// </summary>
        protected override TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
        {
            if (_child == null)
                return TriggerPlanExecutionResult.Success(0);

            var result = _child.Execute(args, in ctx);
            return TriggerPlanExecutionResult.Success(result.ExecutedCount);
        }
    }
}
