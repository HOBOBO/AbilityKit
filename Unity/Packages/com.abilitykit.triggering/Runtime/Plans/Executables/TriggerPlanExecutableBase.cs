using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 统一执行树的进入条件与硬停止检查，具体节点只实现通过检查后的行为。
    /// </summary>
    public abstract class TriggerPlanExecutableBase : ITriggerPlanExecutable
    {
        private readonly ITriggerPlanCondition _condition;

        /// <summary>
        /// 节点的诊断名称。
        /// </summary>
        public abstract string Name { get; }
        /// <summary>
        /// 节点在执行树中的结构类别。
        /// </summary>
        public abstract ETriggerPlanExecutableKind Kind { get; }
        /// <summary>
        /// 供随机父节点选取使用的相对权重。
        /// </summary>
        public float Weight { get; }

        /// <summary>
        /// 静态诊断使用的进入条件存在标记，不对条件求值。
        /// </summary>
        public bool HasEntryCondition => _condition != null;

        /// <summary>
        /// 保存可选的进入条件和相对权重，不在构造时求值；非正权重归一为一。
        /// </summary>
        protected TriggerPlanExecutableBase(ITriggerPlanCondition condition = null, float weight = 1f)
        {
            _condition = condition;
            Weight = weight > 0f ? weight : 1f;
        }

        /// <summary>
        /// 先评估进入条件，再检查计划硬停止；任一检查阻止进入时返回跳过。
        /// </summary>
        public TriggerPlanExecutionResult Execute<TCtx>(object args, in ExecCtx<TCtx> ctx)
            where TCtx : class
        {
            if (!CanExecute(args, in ctx))
                return TriggerPlanExecutionResult.Skipped($"{Name} condition not met");

            if (ShouldStop(in ctx))
                return TriggerPlanExecutionResult.Skipped($"{Name} cancelled");

            return ExecuteCore(args, in ctx);
        }

        /// <summary>
        /// 执行已通过进入条件和停止检查的节点主体；不重复进行进入检查。
        /// </summary>
        protected abstract TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
            where TCtx : class;

        /// <summary>
        /// 检查执行控制是否要求终止后续计划节点；未提供控制时不会停止。
        /// </summary>
        protected static bool ShouldStop<TCtx>(in ExecCtx<TCtx> ctx)
            where TCtx : class
        {
            return ctx.Control != null && ctx.Control.IsPlanStopped;
        }

        private bool CanExecute<TCtx>(object args, in ExecCtx<TCtx> ctx)
            where TCtx : class
        {
            return _condition == null || _condition.Evaluate(args, in ctx);
        }
    }
}
