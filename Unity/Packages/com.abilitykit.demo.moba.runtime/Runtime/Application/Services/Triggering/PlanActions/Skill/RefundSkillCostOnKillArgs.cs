namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema(AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions.RefundSkillCostOnKill,
        AuthoringDisplayName = "技能击杀返还实际消耗", AuthoringCategory = "Action/Resource")]
    public readonly struct RefundSkillCostOnKillArgs
    {
        public readonly int SkillId;
        public RefundSkillCostOnKillArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, false, "skill_id", "skillid", AuthoringRequired = true,
                AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.SkillSemanticId)] int skillId) { SkillId = skillId; }
    }
}
