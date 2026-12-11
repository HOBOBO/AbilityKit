using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 按顺序查找有效分支；只有跳过时继续尝试。
    /// 第一个成功或失败结束选择，全部跳过时返回跳过。
    /// </summary>
    public sealed class SelectorTriggerPlanExecutable : CompositeTriggerPlanExecutableBase
    {
        /// <summary>
        /// 选择节点的诊断名称。
        /// </summary>
        public override string Name => "Selector";
        /// <summary>
        /// 标识为选择节点。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Selector;

        /// <summary>
        /// 保留分支顺序作为尝试顺序；空选择不执行分支。
        /// </summary>
        public SelectorTriggerPlanExecutable(ITriggerPlanExecutable[] children, ITriggerPlanCondition condition = null, float weight = 1f)
            : base(children, condition, weight)
        {
        }

        /// <summary>
        /// 仅在跳过后尝试下一分支，遇到成功或失败即返回。
        /// </summary>
        protected override TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
        {
            for (int i = 0; i < Children.Count; i++)
            {
                if (ShouldStop(in ctx))
                    return TriggerPlanExecutionResult.Skipped("Selector cancelled");

                var child = Children[i];
                if (child == null)
                    continue;

                var result = child.Execute(args, in ctx);
                if (result.IsSuccess)
                    return result;

                if (result.IsFailed)
                    return result;
            }

            return TriggerPlanExecutionResult.Skipped("Selector found no executable branch");
        }
    }
}
