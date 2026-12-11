using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 顺序执行全部非空子节点。遇到失败立即返回；跳过不会阻止后续节点。
    /// 遍历中停止时返回已累计结果；空序列为零计数成功。
    /// </summary>
    public sealed class SequenceTriggerPlanExecutable : CompositeTriggerPlanExecutableBase
    {
        /// <summary>
        /// 序列节点的诊断名称。
        /// </summary>
        public override string Name => "Sequence";
        /// <summary>
        /// 标识为序列节点。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Sequence;

        /// <summary>
        /// 按原数组的顺序执行，空数组或空引用都允许构造空序列。
        /// </summary>
        public SequenceTriggerPlanExecutable(ITriggerPlanExecutable[] children, ITriggerPlanCondition condition = null, float weight = 1f)
            : base(children, condition, weight)
        {
        }

        /// <summary>
        /// 按顺序执行，跳过不终止，失败提前返回。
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
