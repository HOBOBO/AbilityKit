namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [MobaPlanActionTraceCandidate(MobaExecutionKind.BuffApply, "buff_ids")]
    [GenerateMobaPlanActionSchema("add_buff", AuthoringDisplayName = "添加增益效果", AuthoringCategory = "Action/Buff",
        PresenceAfterAdditionalValidation = true,
        AuthoringDisplayAfter = "duration_skill_level_parameter", AuthoringDisplayFields = new[] { "target" })]
    [MobaPlanActionConstantRange("duration_ms", 0, int.MaxValue, "duration_ms must be a non-negative integer", Integral = true)]
    [MobaPlanActionNonEmptyString("duration_skill_level_parameter", "duration_skill_level_parameter must be a non-empty string")]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.MutualExclusion, new[] { "duration_ms" },
        new[] { "duration_skill_level_parameter" }, "duration_ms and duration_skill_level_parameter are mutually exclusive",
        Match = MobaPlanActionPresenceMatch.ExactAliases)]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Required, new[] { "buff_ids" }, "buffIds",
        RequiredAliases = new[] { "buff_ids", "buffids", "buffid", "buff_id" })]
    public struct AddBuffArgs
    {
        public int[] BuffIds;
        public int DurationMs;
        public string DurationSkillLevelParameter;
        public MobaActionTargetRequest TargetRequest;

        public AddBuffArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.PositiveIntList, 0, false, "buff_ids", "buffids", "buffid", "buff_id", "id", "ids",
                AuthoringRequired = true, AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.BuffSemanticId)] int[] buffIds,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target")] in MobaActionTargetRequest targetRequest,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "duration_ms")] int durationMs = 0,
            [MobaPlanActionArg(MobaPlanActionArgKind.String, 0, false, "duration_skill_level_parameter")] string durationSkillLevelParameter = null)
        {
            BuffIds = buffIds;
            DurationMs = durationMs;
            DurationSkillLevelParameter = durationSkillLevelParameter;
            TargetRequest = targetRequest;
        }
    }
}
