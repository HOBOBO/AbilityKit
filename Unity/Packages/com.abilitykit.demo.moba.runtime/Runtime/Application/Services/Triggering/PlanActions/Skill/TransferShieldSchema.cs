using AbilityKit.Demo.Moba.Components;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 将生成的单精度转移比例转换为模拟用定点数。
    /// </summary>
    public sealed partial class TransferShieldSchema
    {
        private static TransferShieldArgs CreateArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "instance_id", "instanceid", "shield_instance", RequirePresenceOnly = true)] int instanceId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "source_actor_id", "source", "from_actor")] int sourceActorId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)ShieldTransferPolicy.MoveRemaining, false,
                "transfer_policy", "policy", ValidateEnum = false)] ShieldTransferPolicy policy,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, "transfer_ratio", "ratio")] float ratio,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest)
        {
            return new TransferShieldArgs(instanceId, sourceActorId, policy, MobaResourceFixedConvert.ToFixed(ratio), in targetRequest);
        }
    }
}
