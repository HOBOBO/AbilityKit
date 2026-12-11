using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 在同一次调用中重复执行子节点；子节点跳过不会结束循环，失败会立即结束。
    /// </summary>
    public sealed class RepeatTriggerPlanExecutable : TriggerPlanExecutableBase
    {
        private readonly ITriggerPlanExecutable _child;
        private readonly int _count;

        /// <summary>
        /// 固定次数循环的诊断名称。
        /// </summary>
        public override string Name => "Repeat";
        /// <summary>
        /// 标识为固定次数循环节点。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Repeat;
        /// <summary>
        /// 每轮执行的节点；为空时跳过整个循环。
        /// </summary>
        public ITriggerPlanExecutable Child => _child;
        /// <summary>
        /// 最大调用轮数；构造时传入非正数会归一为一次。
        /// </summary>
        public int Count => _count;

        /// <summary>
        /// 创建同步循环，不登记定时执行；每轮前检查停止状态。
        /// </summary>
        public RepeatTriggerPlanExecutable(ITriggerPlanExecutable child, int count, ITriggerPlanCondition condition = null, float weight = 1f)
            : base(condition, weight)
        {
            _child = child;
            _count = count > 0 ? count : 1;
        }

        /// <summary>
        /// 重复执行子节点直至次数耗尽、失败或计划停止。
        /// </summary>
        protected override TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
        {
            if (_child == null)
                return TriggerPlanExecutionResult.Skipped("Repeat child is empty");

            var result = TriggerPlanExecutionResult.None;
            for (int i = 0; i < _count; i++)
            {
                if (ShouldStop(in ctx))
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
