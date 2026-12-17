using System.Collections.Generic;

namespace AbilityKit.Pipeline
{
    /// <summary>
    /// 并行阶段：同时执行所有子阶段，全部完成后阶段完成。
    /// </summary>
    /// <typeparam name="TCtx">管线上下文类型。</typeparam>
    public class AbilityParallelPhase<TCtx> : AbilityCompositePhase<TCtx>
        where TCtx : IAbilityPipelineContext
    {
        private readonly List<int> _activePhases = new List<int>(8);
        private int _debugExecutingPhaseIndex = -1;

        /// <summary>
        /// 返回当前待推进子阶段索引的实时只读视图。
        /// </summary>
        public IReadOnlyList<int> ActivePhaseIndices => _activePhases;

        /// <summary>
        /// 校验全部索引均有效且无重复后，按给定顺序替换活动列表，不调用子阶段。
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

        internal bool DebugIsChildActive(int index)
        {
            return index == _debugExecutingPhaseIndex || _activePhases.Contains(index);
        }

        /// <summary>
        /// 使用指定阶段 ID 创建并行阶段。
        /// </summary>
        public AbilityParallelPhase(AbilityPipelinePhaseId phaseId) : base(phaseId)
        {
        }
    
        /// <summary>
        /// 按配置顺序启动满足执行条件的子阶段，只保留尚未完成的索引；无待推进项时结束本阶段。
        /// </summary>
        public override void Execute(TCtx context)
        {
            IsComplete = false;
            _activePhases.Clear();
            
            for (int i = 0; i < _subPhases.Count; i++)
            {
                if (_subPhases[i].ShouldExecute(context))
                {
                    try
                    {
                        _debugExecutingPhaseIndex = i;
                        _subPhases[i].Execute(context);
                    }
                    finally
                    {
                        _debugExecutingPhaseIndex = -1;
                    }
                    
                    if (!_subPhases[i].IsComplete)
                    {
                        _activePhases.Add(i);
                    }
                }
            }
            
            if (_activePhases.Count == 0)
            {
                OnAllSubPhasesComplete(context);
            }
        }

        /// <summary>
        /// 按活动列表的逆序推进并移除已完成项；最后一项完成后结束本阶段。
        /// </summary>
        public override void OnUpdate(TCtx context, float deltaTime)
        {
            if (IsComplete)
                return;

            for (int i = _activePhases.Count - 1; i >= 0; i--)
            {
                int phaseIndex = _activePhases[i];
                var phase = _subPhases[phaseIndex];
                
                phase.OnUpdate(context, deltaTime);
                
                if (phase.IsComplete)
                {
                    _activePhases.RemoveAt(i);
                }
            }
        
            if (_activePhases.Count == 0)
            {
                OnAllSubPhasesComplete(context);
            }
        }

        /// <summary>
        /// 创建新的并行运行阶段，并按子阶段实例化规则复制配置，不复制活动列表。
        /// </summary>
        public override IAbilityPipelinePhase<TCtx> CreateRunPhase()
        {
            var phase = new AbilityParallelPhase<TCtx>(PhaseId);
            CopySubPhasesTo(phase);
            return phase;
        }

        /// <summary>
        /// 重置复合阶段及其子阶段，并清除活动索引和当前执行标记。
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            _activePhases.Clear();
            _debugExecutingPhaseIndex = -1;
        }

    }
}
