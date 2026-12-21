namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 启动辅助技能动作的强类型参数与作者化声明。
    /// </summary>
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.StartAuxiliarySkill,
        AuthoringDisplayName = "启动辅助技能", AuthoringCategory = "Action/Skill")]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Required, new[] { StartAuxiliarySkillArgs.SkillIdKey },
        "skill_id is required.", Match = MobaPlanActionPresenceMatch.OrdinalKeys, UseLiteralDiagnostic = true)]
    public readonly struct StartAuxiliarySkillArgs
    {
        internal const string SkillIdKey = "skill_id";

        public readonly int SkillId;

        public StartAuxiliarySkillArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, SkillIdKey, AuthoringRequired = true,
                AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.SkillSemanticId)] int skillId)
        {
            SkillId = skillId;
        }
    }
}
