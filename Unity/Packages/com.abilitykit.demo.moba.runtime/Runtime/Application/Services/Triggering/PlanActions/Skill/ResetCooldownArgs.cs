using System;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema("reset_cooldown", AuthoringDisplayName = "重置冷却", AuthoringCategory = "Action/Skill",
        AuthoringDisplayAfter = "reduction_ms", AuthoringDisplayFields = new[] { "reduction_ratio" })]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Required, new[] { "skill_id", "skill_slot" }, "skill")]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.MutualExclusion,
        new[] { "reduction_ratio" }, new[] { "reduction_ms" }, ResetCooldownSchema.ConflictError)]
    [MobaPlanActionConstantRange("reduction_ratio", 0, 1, "reduction_ratio must be a constant in [0,1]",
        Match = MobaPlanActionPresenceMatch.OrdinalKeys)]
    public readonly struct ResetCooldownArgs
    {
        public readonly int SkillId;
        public readonly int SkillSlot;
        public readonly int ReductionMs;
        public readonly double? ReductionRatio;
        public readonly MobaActionTargetRequest TargetRequest;

        public ResetCooldownArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "skill_id", "skillid", "id", AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.SkillSemanticId, AuthoringRequiredGroup = "skill_identity")] int skillId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "skill_slot", "skillslot", "slot", AuthoringRequiredGroup = "skill_identity")] int skillSlot,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "reduction_ms", "reductionms", "reduce_ms", "reducems")] int reductionMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target")] in MobaActionTargetRequest targetRequest,
            [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, ResetCooldownSchema.RatioKey, ReaderMethod = nameof(ResetCooldownSchema.ReadReductionRatio))]
            double? reductionRatio = null)
        {
            if (reductionRatio.HasValue && (double.IsNaN(reductionRatio.Value) || double.IsInfinity(reductionRatio.Value) ||
                reductionRatio.Value < 0 || reductionRatio.Value > 1 || reductionMs != 0))
                throw new ArgumentOutOfRangeException(nameof(reductionRatio));
            ReductionRatio = reductionRatio;
            SkillId = skillId;
            SkillSlot = skillSlot;
            ReductionMs = Math.Max(0, reductionMs);
            TargetRequest = targetRequest;
        }
    }
}
