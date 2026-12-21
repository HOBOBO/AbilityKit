namespace AbilityKit.Ability.Share.Effect
{
    /// <summary>
    /// 从效果上下文服务中读取的可选开关，仅控制容器发布默认效果事件。
    /// </summary>
    public interface IEffectTriggeringSwitch
    {
        /// <summary>
        /// 为假时不发布默认应用、周期及移除事件，不阻止组件执行、表现通知或应用观察。
        /// </summary>
        bool Enabled { get; }
    }
}
