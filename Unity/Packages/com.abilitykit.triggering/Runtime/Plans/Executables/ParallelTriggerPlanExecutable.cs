using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 按子节点顺序在同一调用内执行，不创建并发任务。
    /// 失败立即返回，停止时返回累计结果；不存在并发等待或回滚步骤。
    /// </summary>
    public sealed class ParallelTriggerPlanExecutable : CompositeTriggerPlanExecutableBase
    {
        /// <summary>
        /// 并列节点的诊断名称。
        /// </summary>
        public override string Name => "Parallel";
        /// <summary>
        /// 标识为并列节点；该分类不表示线程并行。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Parallel;

        /// <summary>
        /// 保存按配置排列的子节点，没有子节点时返回零计数成功。
        /// </summary>
        public ParallelTriggerPlanExecutable(ITriggerPlanExecutable[] children, ITriggerPlanCondition condition = null, float weight = 1f)
            : base(children, condition, weight)
        {
        }

        /// <summary>
        /// 在当前调用内顺序汇总并列子节点的结果，不并发派发。
        /// </summary>
        protected override TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
        {
            var result = TriggerPlanExecutionResult.None;
            for (int i = 0; i < Children.Count; i++)
            {
                if (ShouldStop(in ctx))
                    return result;

                var child = Children[i];
                if (child == null)
                    continue;

                var childResult = child.Execute(args, in ctx);
                if (childResult.IsFailed)
                    return childResult;

                result = result.Merge(childResult);
            }

            return result;
        }
    }
}
