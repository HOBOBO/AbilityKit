namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 将生成的成员权重与消耗上限由单精度转换为模拟用定点数。
    /// </summary>
    public sealed partial class JoinSharedShieldSchema
    {
        private static JoinSharedShieldArgs CreateArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "pool_id", "poolid", RequirePresenceOnly = true)] int poolId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, "weight")] float weight,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "max_consume", "maxconsume")] float maxConsumeValue,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest)
        {
            return new JoinSharedShieldArgs(poolId, MobaResourceFixedConvert.ToFixed(weight),
                MobaResourceFixedConvert.ToFixed(maxConsumeValue), in targetRequest);
        }
    }
}
