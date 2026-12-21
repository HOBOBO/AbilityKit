namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 移除共享护盾池所需的池标识。
    /// </summary>
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.RemoveSharedShield)]
    public readonly struct RemoveSharedShieldArgs
    {
        public readonly int PoolId;
        /// <summary>
        /// 使用指定池标识创建移除参数。
        /// </summary>
        public RemoveSharedShieldArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "pool_id", "poolid", RequirePresenceOnly = true)] int poolId)
        {
            PoolId = poolId;
        }
    }
}
