using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Runtime.Plan;


namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public sealed partial class AddBuffSchema
    {
        /// <summary>
        /// 按输入顺序检查时长来源的领域值；字段组关系由 Args 声明负责。
        /// </summary>
        private bool TryValidateAdditionalArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            foreach (var pair in args)
            {
                if (MatchesExactAlias(pair.Key, ArgumentAliases.durationMs))
                {
                    if (pair.Value.Kind != ActionArgKind.NumericValue ||
                        pair.Value.Ref.Kind != ENumericValueRefKind.Const ||
                        double.IsNaN(pair.Value.Ref.ConstValue) || double.IsInfinity(pair.Value.Ref.ConstValue) ||
                        pair.Value.Ref.ConstValue < 0 || pair.Value.Ref.ConstValue > int.MaxValue ||
                        pair.Value.Ref.ConstValue != Math.Truncate(pair.Value.Ref.ConstValue))
                    { error = "duration_ms must be a non-negative integer"; return false; }
                }
                if (MatchesExactAlias(pair.Key, ArgumentAliases.durationSkillLevelParameter))
                {
                    if (pair.Value.Kind != ActionArgKind.StringValue || string.IsNullOrWhiteSpace(pair.Value.StringValue))
                    { error = "duration_skill_level_parameter must be a non-empty string"; return false; }
                }
            }
            error = null;
            return true;
        }
    }
}
