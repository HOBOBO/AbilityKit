using System;

namespace AbilityKit.Pipeline
{
    /// <summary>
    /// 动作阶段：执行一个同步回调后立即完成。
    /// </summary>
    /// <typeparam name="TCtx">管线上下文类型。</typeparam>
    public sealed class AbilityActionPhase<TCtx> : AbilityInstantPhaseBase<TCtx>, IAbilityPipelinePhaseInstanceFactory<TCtx>
        where TCtx : IAbilityPipelineContext
    {
        private readonly Action<TCtx> _action;

        /// <summary>
        /// 创建动作阶段。
        /// </summary>
        public AbilityActionPhase(Action<TCtx> action) : this(new AbilityPipelinePhaseId("Action"), action)
        {
        }

        /// <summary>
        /// 使用指定阶段 ID 创建动作阶段。
        /// </summary>
        public AbilityActionPhase(AbilityPipelinePhaseId phaseId, Action<TCtx> action) : base(phaseId)
        {
            _action = action ?? throw new ArgumentNullException(nameof(action));
        }

        /// <summary>
        /// 同步调用构造时提供的动作委托。
        /// </summary>
        protected override void OnInstantExecute(TCtx context)
        {
            _action.Invoke(context);
        }

        /// <summary>
        /// 创建新的瞬时动作阶段，沿用同一个动作委托。
        /// </summary>
        public IAbilityPipelinePhase<TCtx> CreateRunPhase()
        {
            return new AbilityActionPhase<TCtx>(PhaseId, _action);
        }

        /// <summary>
        /// 创建动作阶段。
        /// </summary>
        public static AbilityActionPhase<TCtx> Create(Action<TCtx> action)
        {
            return new AbilityActionPhase<TCtx>(action);
        }
    }
}
