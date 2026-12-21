namespace AbilityKit.Ability.Share.Effect
{
    /// <summary>
    /// 决定效果实例何时从活动容器移除。
    /// </summary>
    public enum EffectDurationPolicy
    {
        /// <summary>
        /// 完成应用后立即移除，不进入周期处理。
        /// </summary>
        Instant = 0,
        /// <summary>
        /// 按配置时长倒计时，由容器在步进时检查到期并移除。
        /// </summary>
        Duration = 1,
        /// <summary>
        /// 不因时长到期而移除；可以周期执行，通常由调用方主动移除。
        /// </summary>
        Infinite = 2,
    }
}
