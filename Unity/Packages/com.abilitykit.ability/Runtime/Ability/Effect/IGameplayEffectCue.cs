namespace AbilityKit.Ability.Share.Effect
{
    using AbilityKit.Effect;
    
    /// <summary>
    /// 效果实例的表现回调，不负责实例计时或应用资格判断。
    /// </summary>
    public interface IGameplayEffectCue
    {
        /// <summary>
        /// 在组件应用之后、实例加入活动列表之前发送激活通知。
        /// </summary>
        void OnActive(in EffectExecutionContext context, EffectInstance instance);
        /// <summary>
        /// 正步长推进活动实例时调用；已流逝时间已更新，本步的剩余时长与周期尚未扣减。
        /// </summary>
        void WhileActive(in EffectExecutionContext context, EffectInstance instance);
        /// <summary>
        /// 实例从活动列表摘除后调用，早于组件清理和撤回标签。
        /// </summary>
        void OnRemove(in EffectExecutionContext context, EffectInstance instance);
    }
}
