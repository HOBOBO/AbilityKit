using System;

namespace AbilityKit.Pipeline
{
    /// <summary>
    /// 条件等待阶段：持续等待谓词满足，可选超时后完成或保持等待。
    /// </summary>
    /// <typeparam name="TCtx">管线上下文类型。</typeparam>
    public sealed class AbilityWaitUntilPhase<TCtx> : AbilityDurationalPhaseBase<TCtx>, IAbilityPipelinePhaseInstanceFactory<TCtx>
        where TCtx : IAbilityPipelineContext
    {
        private readonly Func<TCtx, bool> _predicate;
        private readonly bool _completeOnTimeout;

        /// <summary>
        /// 创建条件等待阶段。
        /// </summary>
        public AbilityWaitUntilPhase(Func<TCtx, bool> predicate, float timeout = -1f, bool completeOnTimeout = true)
            : this(new AbilityPipelinePhaseId("WaitUntil"), predicate, timeout, completeOnTimeout)
        {
        }

        /// <summary>
        /// 使用指定阶段 ID 创建条件等待阶段。
        /// </summary>
        public AbilityWaitUntilPhase(AbilityPipelinePhaseId phaseId, Func<TCtx, bool> predicate, float timeout = -1f, bool completeOnTimeout = true)
            : base(phaseId)
        {
            _predicate = predicate ?? throw new ArgumentNullException(nameof(predicate));
            Duration = timeout;
            _completeOnTimeout = completeOnTimeout;
        }

        /// <summary>
        /// 进入时立即检查条件，满足则不等待下一次推进。
        /// </summary>
        protected override void OnExecute(TCtx context)
        {
            if (_predicate.Invoke(context))
            {
                Complete(context);
            }
        }

        /// <summary>
        /// 收到基类推进回调时再次检查条件，满足则完成。
        /// </summary>
        protected override void OnTick(TCtx context, float deltaTime)
        {
            if (_predicate.Invoke(context))
            {
                Complete(context);
            }
        }

        /// <summary>
        /// 未完成且未暂停时优先检查条件；负时长不累计超时，禁用超时完成时会在超时后重置阶段继续等待。
        /// </summary>
        public override void OnUpdate(TCtx context, float deltaTime)
        {
            if (IsComplete || context.IsPaused)
                return;

            if (_predicate.Invoke(context))
            {
                Complete(context);
                return;
            }

            if (Duration < 0f)
                return;

            base.OnUpdate(context, deltaTime);
            if (IsComplete && !_completeOnTimeout)
            {
                Reset();
            }
        }

        /// <summary>
        /// 创建新的等待阶段，复用条件委托和超时配置，不携带经过时间。
        /// </summary>
        public IAbilityPipelinePhase<TCtx> CreateRunPhase()
        {
            return new AbilityWaitUntilPhase<TCtx>(PhaseId, _predicate, Duration, _completeOnTimeout);
        }

        /// <summary>
        /// 创建条件等待阶段。
        /// </summary>
        public static AbilityWaitUntilPhase<TCtx> Create(Func<TCtx, bool> predicate, float timeout = -1f, bool completeOnTimeout = true)
        {
            return new AbilityWaitUntilPhase<TCtx>(predicate, timeout, completeOnTimeout);
        }
    }
}
