namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema("remove_area", AuthoringDisplayName = "移除区域", AuthoringCategory = "Action/Area")]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Required, new[] { "area_id", "template_id", "owner_actor_id" },
        "remove_area requires area_id, template_id, or owner_actor_id.", UseLiteralDiagnostic = true)]
    public readonly struct RemoveAreaArgs
    {
        public readonly int AreaId;
        public readonly int TemplateId;
        public readonly int OwnerActorId;
        public readonly bool RemoveAll;
        public readonly MobaActionTargetRequest TargetRequest;

        public RemoveAreaArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "area_id", "areaid", "runtime_area_id", "runtimeareaid", AuthoringRequiredGroup = "area_identity")] int areaId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "template_id", "templateid", "aoe_id", "aoeid", AuthoringRequiredGroup = "area_identity", AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.AreaSemanticId)] int templateId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "owner_actor_id", "owneractorid", "owner_id", "ownerid", "source_actor_id", "sourceactorid", AuthoringRequiredGroup = "area_identity")] int ownerActorId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 1, false, "remove_all", "removeall", "all")] bool removeAll,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest)
        {
            AreaId = areaId;
            TemplateId = templateId;
            OwnerActorId = ownerActorId;
            RemoveAll = removeAll;
            TargetRequest = targetRequest;
        }
    }
}
