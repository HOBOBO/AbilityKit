namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 退出共享护盾池所需的池标识与目标请求。
    /// </summary>
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.LeaveSharedShield)]
    public readonly struct LeaveSharedShieldArgs
    {
        public readonly int PoolId;
        public readonly MobaActionTargetRequest TargetRequest;
        /// <summary>
        /// 使用指定池标识和目标请求创建退出参数。
        /// </summary>
        public LeaveSharedShieldArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "pool_id", "poolid", RequirePresenceOnly = true)] int poolId,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest)
        {
            PoolId = poolId;
            TargetRequest = targetRequest;
        }
    }
}
