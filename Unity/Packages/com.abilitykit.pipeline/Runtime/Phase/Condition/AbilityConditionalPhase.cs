using System.Collections.Generic;

namespace AbilityKit.Pipeline
{
    /// <summary>
    /// 条件分支阶段。
    /// </summary>
    /// <typeparam name="TCtx">管线上下文类型。</typeparam>
    public class AbilityConditionalPhase<TCtx> : AbilityCompositePhase<TCtx>, IDurationalPhase<TCtx>
        where TCtx : IAbilityPipelineContext
    {
        private readonly List<AbilityConditionalBranch<TCtx>> _branches = new List<AbilityConditionalBranch<TCtx>>(4);
        private readonly List<EPipelineDebugConditionResult> _branchResults = new List<EPipelineDebugConditionResult>(4);
        private AbilityConditionalBranch<TCtx>? _currentBranch;
        private int _currentBranchIndex = -1;

        /// <summary>
        /// 返回分支列表的实时只读视图；候选按登记顺序评估。
        /// </summary>
        public IReadOnlyList<AbilityConditionalBranch<TCtx>> Branches => _branches;

        /// <summary>
        /// 返回当前选中的分支索引；尚未选中时为负一。
        /// </summary>
        public int CurrentBranchIndex => _currentBranchIndex;
        /// <summary>
        /// 返回与配置分支逐项对应的最近检查结果；未检查的项为未知。
        /// </summary>
        public IReadOnlyList<EPipelineDebugConditionResult> BranchResults => _branchResults;

        /// <summary>
        /// 设置已选分支和评估结果，不重新执行条件或子阶段；负一表示不选中，结果数须等于分支数。
        /// </summary>
        public void SetBranchProgress(int index, IReadOnlyList<EPipelineDebugConditionResult> results)
        {
            if (index < -1 || index >= _branches.Count) throw new System.ArgumentOutOfRangeException(nameof(index));
            if (results == null || results.Count != _branches.Count)
                throw new System.ArgumentException("Branch result count does not match.", nameof(results));
            _currentBranchIndex = index;
            _currentBranch = index < 0 ? null : _branches[index];
            for (int i = 0; i < results.Count; i++) _branchResults[i] = results[i];
        }

        internal int DebugCurrentBranchIndex => _currentBranchIndex;
        internal IReadOnlyList<EPipelineDebugConditionResult> DebugBranchResults => _branchResults;
        
        /// <summary>
        /// 阶段持续时间；条件阶段通常由子阶段完成时机决定，因此默认返回 -1。
        /// </summary>
        public float Duration => -1f;
        
        /// <summary>
        /// 无条件命中时的行为。
        /// </summary>
        public ENoConditionBehavior NoConditionBehavior { get; set; } = ENoConditionBehavior.Wait;

        /// <summary>
        /// 创建默认条件阶段。
        /// </summary>
        public AbilityConditionalPhase() : base(new AbilityPipelinePhaseId("Conditional"))
        {
        }

        /// <summary>
        /// 使用指定阶段 ID 创建条件阶段。
        /// </summary>
        public AbilityConditionalPhase(AbilityPipelinePhaseId phaseId) : base(phaseId)
        {
        }

        /// <summary>
        /// 添加一个条件分支。
        /// </summary>
        public void AddBranch(IAbilityConditionNode condition, IAbilityPipelinePhase<TCtx> phase)
        {
            var branch = new AbilityConditionalBranch<TCtx>(condition, phase);
            _branches.Add(branch);
            _subPhases.Add(phase);
            _branchResults.Add(EPipelineDebugConditionResult.Unknown);
        }

        /// <summary>
        /// 清除旧分支状态并选择首个满足条件的分支；无匹配时按已配置策略处理。
        /// </summary>
        public override void Execute(TCtx context)
        {
            IsComplete = false;
            _currentBranch = null;
            _currentBranchIndex = -1;
            ResetBranchResults();
            
            if (!EvaluateAndSelectBranch(context))
            {
                HandleNoConditionMet(context);
            }
        }

        /// <summary>
        /// 待选时重新评估分支，执行中仅持续检查配置为连续检查的当前条件，并推进有效子阶段。
        /// </summary>
        public override void OnUpdate(TCtx context, float deltaTime)
        {
            if (IsComplete) return;

            if (_currentBranch == null)
            {
                if (EvaluateAndSelectBranch(context))
                {
                    return;
                }
                
                HandleNoConditionMet(context);
                return;
            }

            if (_currentBranch.Condition.CheckStrategy == EConditionCheckStrategy.Continuous)
            {
                if (!EvaluateBranch(_currentBranchIndex, context))
                {
                    if (!TrySwitchToNewBranch(context))
                    {
                        HandleNoConditionMet(context);
                        return;
                    }
                }
            }

            _currentBranch.Phase.OnUpdate(context, deltaTime);
            if (_currentBranch.Phase.IsComplete)
            {
                IsComplete = true;
            }
        }

        private bool EvaluateAndSelectBranch(TCtx context)
        {
            for (int i = 0; i < _branches.Count; i++)
            {
                var branch = _branches[i];
                if (EvaluateBranch(i, context))
                {
                    ExecuteBranch(i, branch, context);
                    return true;
                }
            }
            return false;
        }

        private bool TrySwitchToNewBranch(TCtx context)
        {
            for (int i = 0; i < _branches.Count; i++)
            {
                var branch = _branches[i];
                if (branch != _currentBranch && EvaluateBranch(i, context))
                {
                    InterruptCurrentBranch(context);
                    ExecuteBranch(i, branch, context);
                    return true;
                }
            }
            return false;
        }

        private bool EvaluateBranch(int index, TCtx context)
        {
            bool matched = _branches[index].Condition.Evaluate(context);
            _branchResults[index] = matched
                ? EPipelineDebugConditionResult.Matched
                : EPipelineDebugConditionResult.Rejected;
            return matched;
        }

        private void ExecuteBranch(int index, AbilityConditionalBranch<TCtx> branch, TCtx context)
        {
            _currentBranch = branch;
            _currentBranchIndex = index;
            branch.Phase.Execute(context);
        }

        private void InterruptCurrentBranch(TCtx context)
        {
            if (_currentBranch?.Phase is IInterruptiblePhase<TCtx> interruptible)
            {
                interruptible.OnInterrupt(context);
            }
        }

        private void HandleNoConditionMet(TCtx context)
        {
            switch (NoConditionBehavior)
            {
                case ENoConditionBehavior.Wait:
                    break;
                
                case ENoConditionBehavior.Complete:
                    IsComplete = true;
                    break;
                    
                case ENoConditionBehavior.Fail:
                    InterruptCurrentBranch(context);
                    IsComplete = true;
                    break;
                    
                case ENoConditionBehavior.Skip:
                    IsComplete = true;
                    break;
            }
        }

        /// <summary>
        /// 为新运行构建分支列表并实例化各子阶段；条件对象沿用定义中的引用。
        /// </summary>
        public override IAbilityPipelinePhase<TCtx> CreateRunPhase()
        {
            var phase = new AbilityConditionalPhase<TCtx>(PhaseId)
            {
                NoConditionBehavior = NoConditionBehavior
            };

            for (int i = 0; i < _branches.Count; i++)
            {
                var branch = _branches[i];
                phase.AddBranch(branch.Condition, AbilityPipelinePhaseRuntime.CreateRunPhase(branch.Phase));
            }

            return phase;
        }

        /// <summary>
        /// 重置子阶段、选中分支和分支评估结果。
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            _currentBranch = null;
            _currentBranchIndex = -1;
            ResetBranchResults();
        }


        private void ResetBranchResults()
        {
            for (int i = 0; i < _branchResults.Count; i++)
            {
                _branchResults[i] = EPipelineDebugConditionResult.Unknown;
            }
        }
    }
}
