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
        private const string RatioKey = "reduction_ratio";
        internal const string ConflictError = "reduction_ratio and reduction_ms are mutually exclusive";
        private static readonly string[] RatioAliases = { RatioKey };

        private static ResetCooldownArgs CreateArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "skill_id", "skillid", "id", AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.SkillSemanticId, AuthoringRequiredGroup = "skill_identity")] int skillId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "skill_slot", "skillslot", "slot", AuthoringRequiredGroup = "skill_identity")] int skillSlot,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "reduction_ms", "reductionms", "reduce_ms", "reducems")] int reductionMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target")] in MobaActionTargetRequest targetRequest,
            [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, RatioKey, ReaderMethod = nameof(ReadReductionRatio))]
            double? ratio)
            => new ResetCooldownArgs(skillId, skillSlot, reductionMs, in targetRequest, ratio);

        [MobaPlanActionAuthoringField(RatioKey, MobaPlanActionArgKind.Float, ConstantPolicy = MobaPlanActionConstantPolicy.DomainValidated)]
        private static double? ReadReductionRatio(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            if (!namedArgs.TryGetValue(RatioKey, out var ratioArg)) return null;
            if (HasAnyNamedKey(namedArgs, ArgumentAliases.reductionMs)) throw new InvalidOperationException(ConflictError);
            if (ratioArg.Kind != ActionArgKind.NumericValue || ratioArg.Ref.Kind != ENumericValueRefKind.Const)
                throw new InvalidOperationException("reduction_ratio requires a constant number");
            return ratioArg.Ref.ConstValue;
        }

        private bool TryValidateAdditionalArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            if (HasAny(args, RatioAliases))
            {
                foreach (var pair in args)
                    if (pair.Key == RatioKey && (pair.Value.Kind != ActionArgKind.NumericValue || pair.Value.Ref.Kind != ENumericValueRefKind.Const ||
                        double.IsNaN(pair.Value.Ref.ConstValue) || double.IsInfinity(pair.Value.Ref.ConstValue) || pair.Value.Ref.ConstValue < 0 || pair.Value.Ref.ConstValue > 1))
                    { error = "reduction_ratio must be a constant in [0,1]"; return false; }
            }
            error = null;
            return true;
        }
    }
}
