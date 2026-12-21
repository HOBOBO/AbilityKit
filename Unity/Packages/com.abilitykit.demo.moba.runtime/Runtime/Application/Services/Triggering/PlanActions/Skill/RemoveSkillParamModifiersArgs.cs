namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema(AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions.RemoveSkillParamModifiers,
        AuthoringDisplayName = "移除技能参数修饰", AuthoringCategory = "Action/Skill")]
    public readonly struct RemoveSkillParamModifiersArgs
    {
        public RemoveSkillParamModifiersArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "source_id", "source", RequirePresenceOnly = true)] int sourceId,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target")] in MobaActionTargetRequest targetRequest)
        {
            SourceId = sourceId;
            TargetRequest = targetRequest;
        }

        public int SourceId { get; }
        public MobaActionTargetRequest TargetRequest { get; }
    }
}
