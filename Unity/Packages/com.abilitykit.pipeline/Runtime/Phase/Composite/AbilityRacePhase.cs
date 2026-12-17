using System.Collections.Generic;

namespace AbilityKit.Pipeline
{
    /// <summary>
    /// 竞争阶段：按配置顺序启动满足条件的子阶段，首个完成者使本阶段结束并中断其余活动项。
    /// </summary>
    public sealed class AbilityRacePhase<TCtx> : AbilityCompositePhase<TCtx>, IInterruptiblePhase<TCtx>
        where TCtx : IAbilityPipelineContext
    {
        private readonly List<int> _activePhases = new List<int>(8);
        private int _debugExecutingPhaseIndex = -1;

        /// <summary>
        /// 返回当前参与竞争且仍待推进的索引列表视图。
        /// </summary>
        public IReadOnlyList<int> ActivePhaseIndices => _activePhases;

        /// <summary>
        /// 校验索引均有效且无重复，再按传入顺序替换活动列表，不启动子阶段。
        /// </summary>
        public void SetActivePhases(IReadOnlyList<int> indices)
        {
            if (indices == null) throw new System.ArgumentNullException(nameof(indices));
            var seen = new HashSet<int>();
            for (int i = 0; i < indices.Count; i++)
                if (indices[i] < 0 || indices[i] >= _subPhases.Count || !seen.Add(indices[i]))
                    throw new System.ArgumentOutOfRangeException(nameof(indices));
            _activePhases.Clear();
            for (int i = 0; i < indices.Count; i++) _activePhases.Add(indices[i]);
            _debugExecutingPhaseIndex = -1;
        }

        /// <summary>
        /// 使用指定标识创建无子阶段的竞争阶段。
        /// </summary>
        public AbilityRacePhase(AbilityPipelinePhaseId phaseId) : base(phaseId)
        {
        }

        internal bool DebugIsChildActive(int index)
        {
            return index == _debugExecutingPhaseIndex || _activePhases.Contains(index);
        }

        /// <summary>
        /// 依次启动满足条件的子阶段；首个同步完成者获胜，后续项不再启动。没有可运行项时立即结束。
        /// </summary>
        public override void Execute(TCtx context)
        {
            IsComplete = false;
            _activePhases.Clear();

            for (var i = 0; i < _subPhases.Count; i++)
            {
                var phase = _subPhases[i];
                if (!phase.ShouldExecute(context)) continue;

                try
                {
                    _debugExecutingPhaseIndex = i;
                    phase.Execute(context);
                }
                finally
                {
                    _debugExecutingPhaseIndex = -1;
                }

                if (phase.IsComplete)
                {
                    CompleteRace(context, i);
                    return;
                }

                _activePhases.Add(i);
            }

            if (_activePhases.Count == 0) OnAllSubPhasesComplete(context);
        }

        /// <summary>
        /// 按活动列表顺序推进，发现首个完成者即停止本轮推进并中断其余活动项。
        /// </summary>
        public override void OnUpdate(TCtx context, float deltaTime)
        {
            if (IsComplete) return;

            for (var i = 0; i < _activePhases.Count; i++)
            {
                var phaseIndex = _activePhases[i];
                var phase = _subPhases[phaseIndex];
                phase.OnUpdate(context, deltaTime);
                if (!phase.IsComplete) continue;

                CompleteRace(context, phaseIndex);
                return;
            }
        }

        /// <summary>
        /// 尚未结束时向可中断的活动子阶段传播中断，并标记本阶段完成。
        /// </summary>
        public void OnInterrupt(TCtx context)
        {
            if (IsComplete) return;
            InterruptActiveChildren(context, winnerIndex: -1);
            IsComplete = true;
        }

        /// <summary>
        /// 创建新的竞争运行阶段，按子阶段实例化规则复制配置，不继承活动索引。
        /// </summary>
        public override IAbilityPipelinePhase<TCtx> CreateRunPhase()
        {
            var phase = new AbilityRacePhase<TCtx>(PhaseId);
            CopySubPhasesTo(phase);
            return phase;
        }

        /// <summary>
        /// 重置复合阶段及其子阶段，并清除活动列表和当前执行标记。
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            _activePhases.Clear();
            _debugExecutingPhaseIndex = -1;
        }


        private void CompleteRace(TCtx context, int winnerIndex)
        {
            InterruptActiveChildren(context, winnerIndex);
            _activePhases.Clear();
            IsComplete = true;
        }

        private void InterruptActiveChildren(TCtx context, int winnerIndex)
        {
            for (var i = 0; i < _activePhases.Count; i++)
            {
                var index = _activePhases[i];
                if (index == winnerIndex) continue;
                InterruptPhase(_subPhases[index], context);
            }
        }

        private static void InterruptPhase(IAbilityPipelinePhase<TCtx> phase, TCtx context)
        {
            if (phase == null || phase.IsComplete) return;
            if (phase is IInterruptiblePhase<TCtx> interruptible)
            {
                interruptible.OnInterrupt(context);
                return;
            }

            var children = phase.SubPhases;
            if (children == null) return;
            for (var i = 0; i < children.Count; i++) InterruptPhase(children[i], context);
        }
    }
}
