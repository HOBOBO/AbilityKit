namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema("remove_shield", AuthoringDisplayName = "移除护盾", AuthoringCategory = "Action/Shield")]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Required, new[] { "instance_id", "shield_id" },
        "remove_shield requires instance_id or shield_id.", UseLiteralDiagnostic = true)]
    public readonly struct RemoveShieldArgs
    {
        public readonly int ShieldId;
        public readonly int InstanceId;
        public readonly int SourceActorId;
        public readonly bool RemoveAll;
        public readonly MobaActionTargetRequest TargetRequest;

        public RemoveShieldArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "shield_id", "shieldid", "id", AuthoringRequiredGroup = "shield_identity")] int shieldId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "instance_id", "instanceid", "shield_instance_id", "shieldinstanceid", AuthoringRequiredGroup = "shield_identity")] int instanceId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "source_actor_id", "sourceactorid", "source_id", "sourceid")] int sourceActorId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 1, false, "remove_all", "removeall", "all")] bool removeAll,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest)
        {
            ShieldId = shieldId;
            InstanceId = instanceId;
            SourceActorId = sourceActorId;
            RemoveAll = removeAll;
            TargetRequest = targetRequest;
        }
    }
}
