using AbilityKit.Effect;
using AbilityKit.Ability.Share.Effect;

namespace AbilityKit.Ability.World.Services
{
    /// <summary>
    /// 提供可修改且默认启用的效果事件发布开关，供效果容器从上下文服务读取。
    /// </summary>
    public sealed class DefaultEffectTriggeringSwitch : IEffectTriggeringSwitch
    {
        /// <summary>
        /// 为假时抑制效果容器的默认应用、周期和移除事件，不停止效果组件执行、表现通知或应用观察。
        /// </summary>
        public bool Enabled { get; set; } = true;
    }
}
