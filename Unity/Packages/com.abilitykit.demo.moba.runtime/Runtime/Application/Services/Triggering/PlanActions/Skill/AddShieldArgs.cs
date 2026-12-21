using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services.Combat.Magnitude;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema(AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions.AddShield,
        AuthoringDisplayName = "添加护盾", AuthoringCategory = "Action/Shield",
        AuthoringDisplayAfter = "absorb_ratio", AuthoringDisplayFields = new[] { "retaliation_skill_level_parameter", "retaliation_magic_ratio",
            "priority", "damage_type_mask", "duration_frames", "duration_ms", "stacking_policy", "consume_policy", "result", "result_count", "magnitude", "target" })]
    public readonly struct AddShieldArgs
    {
        public readonly int ShieldId;
        public readonly float Value;
        public readonly float AbsorbRatio;
        public readonly int Priority;
        public readonly int DamageTypeMask;
        public readonly int DurationFrames;
        public readonly int DurationMs;
        public readonly ShieldStackingPolicy StackingPolicy;
        public readonly ShieldConsumePolicy ConsumePolicy;
        public readonly ShieldSharePolicy SharePolicy;
        public readonly ShieldTransferPolicy TransferPolicy;
        public readonly MobaActionTargetRequest TargetRequest;
        public readonly MobaEffectMagnitudeSpec Magnitude;
        public readonly BlackboardWriteTarget ResultTarget;
        public readonly BlackboardWriteTarget ResultCountTarget;
        internal readonly string RetaliationLevelParameter;
        internal readonly float RetaliationMagicRatio;

        public AddShieldArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "shield_id", "shieldid", "id")] int shieldId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "shield_value", "value", "amount", AuthoringRequiredGroup = "shield_amount")] float value,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, "absorb_ratio", "absorbratio", "ratio")] float absorbRatio,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "priority")] int priority,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "damage_type_mask", "damagetypemask", "damage_mask", "damagemask")] int damageTypeMask,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "duration_frames", "durationframes", "frames")] int durationFrames,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "duration_ms", "durationms", "duration", "duration_millis")] int durationMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)ShieldStackingPolicy.Independent, false, "stacking_policy", "stackingpolicy", ValidateEnum = false, AuthoringOptionEnum = typeof(ShieldStackingPolicy))] ShieldStackingPolicy stackingPolicy,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)ShieldConsumePolicy.PriorityThenOldest, false, "consume_policy", "consumepolicy", ValidateEnum = false, AuthoringOptionEnum = typeof(ShieldConsumePolicy))] ShieldConsumePolicy consumePolicy,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)ShieldSharePolicy.None, false, "share_policy", "sharepolicy", ValidateEnum = false, AuthoringHidden = true)] ShieldSharePolicy sharePolicy,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)ShieldTransferPolicy.None, false, "transfer_policy", "transferpolicy", ValidateEnum = false, AuthoringHidden = true)] ShieldTransferPolicy transferPolicy,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest,
            [MobaPlanActionArg(MobaPlanActionArgKind.Magnitude, 0, false, "magnitude", MagnitudeFallback = "shield_value", RequireMagnitudeOrFallback = true, AuthoringRequiredGroup = "shield_amount")] MobaEffectMagnitudeSpec magnitude = default,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, false, "result", "result_id", "shield_result")] BlackboardWriteTarget resultTarget = default,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, false, "result_count", "shield_count")] BlackboardWriteTarget resultCountTarget = default,
            [MobaPlanActionArg(MobaPlanActionArgKind.String, 0, false, "retaliation_skill_level_parameter")] string retaliationLevelParameter = null,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "retaliation_magic_ratio")] float retaliationMagicRatio = 0f)
        {
            ShieldId = shieldId;
            RetaliationLevelParameter = retaliationLevelParameter;
            RetaliationMagicRatio = retaliationMagicRatio;
            Value = value;
            AbsorbRatio = absorbRatio;
            Priority = priority;
            DamageTypeMask = damageTypeMask;
            DurationFrames = durationFrames;
            DurationMs = durationMs;
            StackingPolicy = stackingPolicy;
            ConsumePolicy = consumePolicy;
            SharePolicy = sharePolicy;
            TransferPolicy = transferPolicy;
            TargetRequest = targetRequest;
            Magnitude = magnitude;
            ResultTarget = resultTarget;
            ResultCountTarget = resultCountTarget;
        }
    }
}
