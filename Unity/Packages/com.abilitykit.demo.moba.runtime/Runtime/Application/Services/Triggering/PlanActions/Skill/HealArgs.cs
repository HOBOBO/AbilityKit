using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Services.Combat.Magnitude;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [MobaPlanActionTraceCandidate(MobaExecutionKind.DamageApply, "reason_param")]
    [GenerateMobaPlanActionSchema(AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions.Heal,
        AuthoringDisplayName = "治疗", AuthoringCategory = "Action/Combat",
        AuthoringDisplayAfter = "reason_param", AuthoringDisplayFields = new[] { "magnitude" })]
    public readonly struct HealArgs
    {
        public readonly float Amount;
        public readonly DamageType HealType;
        public readonly int ReasonKind;
        public readonly int ReasonParam;
        public readonly MobaActionTargetRequest TargetRequest;
        public readonly MobaEffectMagnitudeSpec Magnitude;

        public HealArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "amount", "heal_amount", "value", AuthoringRequiredGroup = "heal_amount")] float amount,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)DamageType.None, false, "heal_type", "healtype", "type", ValidateEnum = false, AuthoringOptionEnum = typeof(DamageType))] DamageType healType,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, (int)DamageReasonKind.Buff, false, "reason_kind", "reasonkind", AuthoringOptionEnum = typeof(DamageReasonKind))] int reasonKind,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "reason_param", "reasonparam")] int reasonParam,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest,
            [MobaPlanActionArg(MobaPlanActionArgKind.Magnitude, 0, false, "magnitude", MagnitudeFallback = "amount", RequireMagnitudeOrFallback = true, AuthoringRequiredGroup = "heal_amount")] MobaEffectMagnitudeSpec magnitude = default)
        {
            Amount = amount;
            HealType = healType;
            ReasonKind = reasonKind;
            ReasonParam = reasonParam;
            TargetRequest = targetRequest;
            Magnitude = magnitude;
        }
    }
}
