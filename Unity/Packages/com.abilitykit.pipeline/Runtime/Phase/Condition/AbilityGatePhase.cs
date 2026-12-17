namespace AbilityKit.Pipeline
{
    /// <summary>
    /// 条件门控阶段：进入时判断条件，满足则立即完成，不满足则中止上下文。
    /// </summary>
    /// <typeparam name="TCtx">管线上下文类型。</typeparam>
    public sealed class AbilityGatePhase<TCtx> : AbilityInstantPhaseBase<TCtx>, IAbilityPipelinePhaseInstanceFactory<TCtx>
        where TCtx : IAbilityPipelineContext
    {
        private readonly IAbilityConditionNode _condition;

        /// <summary>
        /// 返回执行时用于判定是否允许管线继续的条件对象。
        /// </summary>
        public IAbilityConditionNode Condition => _condition;

        /// <summary>
        /// 创建条件门控阶段。
        /// </summary>
        public AbilityGatePhase(IAbilityConditionNode condition) : this(new AbilityPipelinePhaseId("Gate"), condition)
        {
        }

        /// <summary>
        /// 使用指定阶段 ID 创建条件门控阶段。
        /// </summary>
        public AbilityGatePhase(AbilityPipelinePhaseId phaseId, IAbilityConditionNode condition) : base(phaseId)
        {
            _condition = condition ?? throw new System.ArgumentNullException(nameof(condition));
        }

        /// <summary>
        /// 同步检查条件；不满足时设置上下文的中止标记。
        /// </summary>
        protected override void OnInstantExecute(TCtx context)
        {
            if (!_condition.Evaluate(context))
            {
                context.IsAborted = true;
            }
        }

        /// <summary>
        /// 创建新的门控运行阶段，沿用原条件对象。
        /// </summary>
        public IAbilityPipelinePhase<TCtx> CreateRunPhase()
        {
            return new AbilityGatePhase<TCtx>(PhaseId, _condition);
        }

        /// <summary>
        /// 创建条件门控阶段。
        /// </summary>
        public static AbilityGatePhase<TCtx> Create(IAbilityConditionNode condition)
        {
            return new AbilityGatePhase<TCtx>(condition);
        }
    }
}
