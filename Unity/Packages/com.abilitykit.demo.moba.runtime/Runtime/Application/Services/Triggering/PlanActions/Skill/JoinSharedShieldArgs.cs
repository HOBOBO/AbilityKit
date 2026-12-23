using AbilityKit.Deterministic;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 加入共享护盾池所需的池、成员权重、消耗上限与目标请求。
    /// </summary>
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.JoinSharedShield)]
    public readonly struct JoinSharedShieldArgs
    {
        public readonly int PoolId;
        public readonly Fixed64 Weight;
        public readonly Fixed64 MaxConsumeValue;
        public readonly MobaActionTargetRequest TargetRequest;

        /// <summary>
        /// 接收已解析并完成定点转换的成员权重和消耗上限。
        /// </summary>
        public JoinSharedShieldArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "pool_id", "poolid", RequirePresenceOnly = true)] int poolId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, "weight")] Fixed64 weight,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "max_consume", "maxconsume")] Fixed64 maxConsumeValue,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest)
        {
            PoolId = poolId;
            Weight = weight;
            MaxConsumeValue = maxConsumeValue;
            TargetRequest = targetRequest;
        }
    }
}
