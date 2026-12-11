using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Triggering.Validation
{
    /// <summary>
    /// 对计划条目携带的可选执行根应用结构校验，不求值节点。
    /// </summary>
    public sealed class ExecutionRootValidator<TCtx> : ITriggerValidator<TCtx>
    {
        private readonly TriggerPlanExecutableValidator _validator = new TriggerPlanExecutableValidator();

        /// <summary>
        /// 该校验器在汇总诊断中的名称。
        /// </summary>
        public string Name => "执行树结构校验";
        /// <summary>
        /// 校验组合器的排序键，不影响规则的运行时调度优先级。
        /// </summary>
        public int Priority => 2;
        /// <summary>
        /// 由校验组合器用于决定能否在该校验失败后继续校验。
        /// </summary>
        public bool IsCritical => true;

        /// <summary>
        /// 对条目附带的可选执行根进行结构预检，不执行节点。
        /// </summary>
        public ValidationResult Validate(in TriggerPlanDatabase<TCtx> database, in ValidationContext<TCtx> context)
        {
            var result = ValidationResult.Success;
            if (database.Plans == null || database.Plans.Length == 0)
            {
                return result;
            }

            for (int i = 0; i < database.Plans.Length; i++)
            {
                var entry = database.Plans[i];
                if (entry.ExecutionRoot == null)
                {
                    continue;
                }

                var path = $"{entry.GetPath()}.executionRoot";
                var rootResult = _validator.Validate(entry.ExecutionRoot, path);
                result.Merge(in rootResult);
            }

            return result;
        }
    }
}
