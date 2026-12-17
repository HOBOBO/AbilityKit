namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 定义来源在同组中的仲裁方式，并标记可触发组间抑制的来源。
    /// </summary>
    public enum MotionStacking
    {
        /// <summary>
        /// 与其他入选来源累加位移，不参与同组非叠加来源的胜者竞争。
        /// </summary>
        Additive = 0,

        /// <summary>
        /// 同组非叠加来源竞争一个执行席位，优先使用优先级最高的来源。
        /// </summary>
        ExclusiveHighestPriority = 1,

        /// <summary>
        /// 参与同组非叠加竞争；胜出时还可按管线策略抑制配置的其他组。
        /// </summary>
        OverrideLowerPriority = 2,
    }
}
