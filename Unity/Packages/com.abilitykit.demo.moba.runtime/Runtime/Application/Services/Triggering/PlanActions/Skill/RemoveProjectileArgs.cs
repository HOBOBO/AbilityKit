namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 移除投射物动作没有配置参数；执行模块从触发载荷取目标。
    /// </summary>
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.RemoveProjectile,
        AuthoringDisplayName = "移除投射物", AuthoringCategory = "Action/Projectile", FactoryMethod = "CreateArgs")]
    public readonly struct RemoveProjectileArgs
    {
    }
}
