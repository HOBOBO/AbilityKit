using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 在通过外层进入条件后，只执行选择出的单个分支；所选分支为空时跳过。
    /// </summary>
    public sealed class IfTriggerPlanExecutable : TriggerPlanExecutableBase
    {
        private readonly ITriggerPlanCondition _branchCondition;
        private readonly ITriggerPlanExecutable _thenBranch;
        private readonly ITriggerPlanExecutable _elseBranch;

        /// <summary>
        /// 条件分支节点的诊断名称。
        /// </summary>
        public override string Name => "If";
        /// <summary>
        /// 标识为条件分支节点。
        /// </summary>
        public override ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.If;
        /// <summary>
        /// 在两个分支之间作选择，不用来决定是否进入整个节点。
        /// </summary>
        public ITriggerPlanCondition BranchCondition => _branchCondition;
        /// <summary>
        /// 分支条件通过或未提供时选择的节点。
        /// </summary>
        public ITriggerPlanExecutable ThenBranch => _thenBranch;
        /// <summary>
        /// 分支条件不通过时选择的节点，可为空。
        /// </summary>
        public ITriggerPlanExecutable ElseBranch => _elseBranch;

        /// <summary>
        /// 分别保存节点进入条件和分支选择条件，二者不相互替代。
        /// </summary>
        public IfTriggerPlanExecutable(
            ITriggerPlanCondition branchCondition,
            ITriggerPlanExecutable thenBranch,
            ITriggerPlanExecutable elseBranch = null,
            ITriggerPlanCondition guardCondition = null,
            float weight = 1f)
            : base(guardCondition, weight)
        {
            _branchCondition = branchCondition;
            _thenBranch = thenBranch;
            _elseBranch = elseBranch;
        }

        /// <summary>
        /// 根据分支条件只选择一侧，所选侧无节点时返回跳过。
        /// </summary>
        protected override TriggerPlanExecutionResult ExecuteCore<TCtx>(object args, in ExecCtx<TCtx> ctx)
        {
            var branch = _branchCondition == null || _branchCondition.Evaluate(args, in ctx)
                ? _thenBranch
                : _elseBranch;

            return branch != null
                ? branch.Execute(args, in ctx)
                : TriggerPlanExecutionResult.Skipped("If branch is empty");
        }
    }
}
