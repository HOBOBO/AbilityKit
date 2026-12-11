using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 每轮在执行子节点前检查终止条件，条件首次评估即通过时允许零轮执行。
    /// 达到上限返回累计结果，不视为失败。
    /// </summary>
    public sealed class UntilTriggerPlanExecutable : TriggerPlanExecutableBase
    {
        private readonly ITriggerPlanExecutable _child;
        private readonly ITriggerPlanCondition _untilCondition;
        private readonly int _maxIterations;

        /// <summary>
        /// 条件循环节点的诊断名称。
        /// </summary>
        public override string Name => "Until";
        /// <summary>
        /// 标识为条件循环节点。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Until;
        /// <summary>
        /// 每轮执行的节点；为空时跳过整个循环。
        /// </summary>
        public ITriggerPlanExecutable Child => _child;
        /// <summary>
        /// 每轮执行前评估的终止条件；为空时仅由上限、停止或失败结束循环。
        /// </summary>
        public ITriggerPlanCondition UntilCondition => _untilCondition;
        /// <summary>
        /// 单次调用的轮数上限；构造时非正值归一为一轮。
        /// </summary>
        public int MaxIterations => _maxIterations;

        /// <summary>
        /// 独立装配整个节点的进入条件与循环的终止条件。
        /// </summary>
        public UntilTriggerPlanExecutable(
            ITriggerPlanExecutable child,
            ITriggerPlanCondition untilCondition,
            int maxIterations,
            ITriggerPlanCondition guardCondition = null,
            float weight = 1f)
            : base(guardCondition, weight)
        {
            _child = child;
            _untilCondition = untilCondition;
            _maxIterations = maxIterations > 0 ? maxIterations : 1;
        }

        /// <summary>
        /// 每轮先检查停止状态与终止条件，通过后才执行子节点。
        /// </summary>
        protected override TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
        {
            if (_child == null)
                return TriggerPlanExecutionResult.Skipped("Until child is empty");

            var result = TriggerPlanExecutionResult.None;
            for (int i = 0; i < _maxIterations; i++)
            {
                if (ShouldStop(in ctx))
                    return result;

                if (_untilCondition != null && _untilCondition.Evaluate(args, in ctx))
                    return result;

                var childResult = _child.Execute(args, in ctx);
                if (childResult.IsFailed)
                    return childResult;

                result = result.Merge(childResult);
            }

            return result;
        }
    }
}
