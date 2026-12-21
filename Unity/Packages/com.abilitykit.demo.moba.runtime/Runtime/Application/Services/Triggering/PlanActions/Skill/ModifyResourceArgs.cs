using AbilityKit.Demo.Moba.Components;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema("modify_resource", AuthoringDisplayName = "修改资源", AuthoringCategory = "Action/Resource",
        AuthoringDisplayAfter = "amount", AuthoringDisplayFields = new[] { "resource_type" })]
    public readonly struct ModifyResourceArgs
    {
        public readonly ResourceType ResourceType;
        public readonly float Amount;
        public readonly float MinValue;
        public readonly float MaxValue;
        public readonly bool HasMinValue;
        public readonly bool HasMaxValue;
        public readonly MobaActionTargetRequest TargetRequest;

        public ModifyResourceArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)ResourceType.None, false, "resource_type", "resourcetype", "type", ValidateEnum = false, AuthoringOptionEnum = typeof(ResourceType))] ResourceType resourceType,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, true, "amount", "delta", "value", RequirePresenceOnly = true)] float amount,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "min", "min_value", "minvalue")] float minValue,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "max", "max_value", "maxvalue")] float maxValue,
            [MobaPlanActionArg(MobaPlanActionArgKind.ResolvedNumberPresence, 0, false, "min")] bool hasMinValue,
            [MobaPlanActionArg(MobaPlanActionArgKind.ResolvedNumberPresence, 0, false, "max")] bool hasMaxValue,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target")] in MobaActionTargetRequest targetRequest)
        {
            ResourceType = resourceType;
            Amount = amount;
            MinValue = minValue;
            MaxValue = maxValue;
            HasMinValue = hasMinValue;
            HasMaxValue = hasMaxValue;
            TargetRequest = targetRequest;
        }
    }
}
