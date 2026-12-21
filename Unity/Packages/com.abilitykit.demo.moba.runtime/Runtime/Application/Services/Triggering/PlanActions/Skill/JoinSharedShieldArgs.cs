using AbilityKit.Deterministic;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 加入共享护盾池所需的池、成员权重、消耗上限与目标请求。
    /// </summary>
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.JoinSharedShield, FactoryMethod = "CreateArgs")]
    public readonly struct JoinSharedShieldArgs
    {
        public readonly int PoolId;
        public readonly Fixed64 Weight;
        public readonly Fixed64 MaxConsumeValue;
        public readonly MobaActionTargetRequest TargetRequest;

        public JoinSharedShieldArgs(int poolId, Fixed64 weight, Fixed64 maxConsumeValue, in MobaActionTargetRequest targetRequest)
        {
            PoolId = poolId;
            Weight = weight;
            MaxConsumeValue = maxConsumeValue;
            TargetRequest = targetRequest;
        }
    }
}
