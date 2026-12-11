namespace AbilityKit.Triggering.Runtime.Config.Plans
{
    /// <summary>
    /// 决定计划的注册范围：全局装配或按所有者分别装配。
    /// </summary>
    public enum TriggerPlanScope
    {
        /// <summary>
        /// 规则不依赖某个所有者实例装配。
        /// </summary>
        Global = 0,
        /// <summary>
        /// 由宿主按所有者装配规则及其上下文。
        /// </summary>
        OwnerBound = 1
    }
}
