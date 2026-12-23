using AbilityKit.Deterministic;
using AbilityKit.Demo.Moba.Components;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 转移护盾实例所需的来源、策略、比例和目标请求。
    /// </summary>
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.TransferShield)]
    public readonly struct TransferShieldArgs
    {
        public readonly int InstanceId;
        public readonly int SourceActorId;
        public readonly ShieldTransferPolicy Policy;
        public readonly Fixed64 Ratio;
        public readonly MobaActionTargetRequest TargetRequest;

        /// <summary>
        /// 接收已解析并完成定点转换的转移比例。
        /// </summary>
        public TransferShieldArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "instance_id", "instanceid", "shield_instance", RequirePresenceOnly = true)] int instanceId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "source_actor_id", "source", "from_actor")] int sourceActorId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)ShieldTransferPolicy.MoveRemaining, false,
                "transfer_policy", "policy", ValidateEnum = false)] ShieldTransferPolicy policy,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, "transfer_ratio", "ratio")] Fixed64 ratio,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest)
        {
            InstanceId = instanceId;
            SourceActorId = sourceActorId;
            Policy = policy;
            Ratio = ratio;
            TargetRequest = targetRequest;
        }
    }
}
