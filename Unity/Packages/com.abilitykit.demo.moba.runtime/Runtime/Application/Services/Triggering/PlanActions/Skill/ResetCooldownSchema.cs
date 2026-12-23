using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public sealed partial class ResetCooldownSchema
    {
        internal const string RatioKey = "reduction_ratio";
        internal const string ConflictError = "reduction_ratio and reduction_ms are mutually exclusive";

        /// <summary>
        /// 读取可缺省的冷却比例，同时保留与固定毫秒数的互斥约束。
        /// </summary>
        [MobaPlanActionAuthoringField(RatioKey, MobaPlanActionArgKind.Float)]
        internal static double? ReadReductionRatio(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            if (!namedArgs.TryGetValue(RatioKey, out var ratioArg)) return null;
            if (HasAnyNamedKey(namedArgs, ArgumentAliases.reductionMs)) throw new InvalidOperationException(ConflictError);
            if (ratioArg.Kind != ActionArgKind.NumericValue || ratioArg.Ref.Kind != ENumericValueRefKind.Const)
                throw new InvalidOperationException("reduction_ratio requires a constant number");
            return ratioArg.Ref.ConstValue;
        }

    }
}
