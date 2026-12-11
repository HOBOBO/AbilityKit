using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 使用上下文注入的随机源，按相对权重选择一个非空子节点。
    /// 抽到的子节点跳过或失败时原样返回，不重抽其他分支。
    /// </summary>
    public sealed class RandomTriggerPlanExecutable : CompositeTriggerPlanExecutableBase
    {
        /// <summary>
        /// 随机节点的诊断名称。
        /// </summary>
        public override string Name => "Random";
        /// <summary>
        /// 标识为随机选择节点。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Random;

        /// <summary>
        /// 保留配置顺序，用于累计权重和定位分支；不创建随机源。
        /// </summary>
        public RandomTriggerPlanExecutable(ITriggerPlanExecutable[] children, ITriggerPlanCondition condition = null, float weight = 1f)
            : base(children, condition, weight)
        {
        }

        /// <summary>
        /// 用当前执行上下文的随机源抽取一个分支；不因选中分支跳过而重新抽取。
        /// </summary>
        protected override TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
        {
            var totalWeight = 0f;
            for (int i = 0; i < Children.Count; i++)
            {
                var child = Children[i];
                if (child != null)
                    totalWeight += child.Weight;
            }

            if (totalWeight <= 0f)
                return TriggerPlanExecutionResult.Skipped("Random has no weighted branch");

            if (ctx.RandomSource == null)
                return TriggerPlanExecutionResult.Failed("Random execution requires an injected ITriggerRandomSource.");

            var selected = ctx.RandomSource.NextFloat01() * totalWeight;
            for (int i = 0; i < Children.Count; i++)
            {
                var child = Children[i];
                if (child == null)
                    continue;

                selected -= child.Weight;
                if (selected <= 0f)
                    return child.Execute(args, in ctx);
            }

            return TriggerPlanExecutionResult.Skipped("Random branch selection failed");
        }
    }
}
