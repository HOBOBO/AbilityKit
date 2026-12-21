using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 保留小兵伤害建筑动作只接受空参数列表的校验契约。
    /// </summary>
    public sealed partial class DamageStructureFromMinionSchema
    {
        private static DamageStructureFromMinionArgs CreateArgs() => default;

        private bool TryValidateAdditionalArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            error = null;
            return args.Length == 0;
        }
    }
}
