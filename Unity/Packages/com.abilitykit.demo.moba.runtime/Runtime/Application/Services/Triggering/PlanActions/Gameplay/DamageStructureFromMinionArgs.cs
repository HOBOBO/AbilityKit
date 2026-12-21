namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 小兵伤害建筑动作不接收配置参数，执行所需数据由事件载荷提供。
    /// </summary>
    [GenerateMobaPlanActionSchema("damage_structure_from_minion",
        AuthoringDisplayName = "Damage structure from minion", AuthoringCategory = "Action/Gameplay",
        FactoryMethod = "CreateArgs", AdditionalValidation = true)]
    public readonly struct DamageStructureFromMinionArgs
    {
    }
}
