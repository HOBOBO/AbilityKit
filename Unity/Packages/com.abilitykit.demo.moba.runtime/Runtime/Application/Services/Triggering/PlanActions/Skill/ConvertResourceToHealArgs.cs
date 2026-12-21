using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema("convert_resource_to_heal", AuthoringDisplayName = "将资源转为治疗", AuthoringCategory = "Action/Resource",
        AuthoringDisplayAfter = "amount", AuthoringDisplayFields = new[] { "resource_type" })]
    public readonly struct ConvertResourceToHealArgs
    {
        public readonly ResourceType ResourceType;
        public readonly float Amount;
        public readonly float HealRatio;
        public readonly float OutOfCombatSeconds;
        public readonly DamageType HealType;
        public readonly int ReasonKind;
        public readonly int ReasonParam;
        public readonly MobaActionTargetRequest TargetRequest;

        public ConvertResourceToHealArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)ResourceType.None, false, "resource_type", "resourcetype", "type", ValidateEnum = false, AuthoringOptionEnum = typeof(ResourceType))] ResourceType resourceType,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, true, "amount", "resource_amount", "resourceamount", "value", RequirePresenceOnly = true)] float amount,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, "heal_ratio", "healratio", "ratio")] float healRatio,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "out_of_combat_seconds", "outofcombatseconds", "out_of_combat", "outofcombat")] float outOfCombatSeconds,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)DamageType.None, false, "heal_type", "healtype", "heal_damage_type", ValidateEnum = false, AuthoringOptionEnum = typeof(DamageType))] DamageType healType,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, (int)DamageReasonKind.Buff, false, "reason_kind", "reasonkind", AuthoringOptionEnum = typeof(DamageReasonKind))] int reasonKind,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "reason_param", "reasonparam")] int reasonParam,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target")] in MobaActionTargetRequest targetRequest)
        {
            ResourceType = resourceType;
            Amount = amount;
            HealRatio = healRatio;
            OutOfCombatSeconds = outOfCombatSeconds;
            HealType = healType;
            ReasonKind = reasonKind;
            ReasonParam = reasonParam;
            TargetRequest = targetRequest;
        }
    }
}
