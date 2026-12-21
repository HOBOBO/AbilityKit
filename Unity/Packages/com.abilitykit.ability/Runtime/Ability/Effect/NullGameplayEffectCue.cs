namespace AbilityKit.Ability.Share.Effect
{
    using AbilityKit.Effect;
    
    /// <summary>
    /// 未配置表现回调时使用的无操作实现。
    /// </summary>
    public sealed class NullGameplayEffectCue : IGameplayEffectCue
    {
        /// <summary>
        /// 可共享的无状态表现实例。
        /// </summary>
        public static readonly NullGameplayEffectCue Instance = new NullGameplayEffectCue();

        private NullGameplayEffectCue() { }

        /// <summary>
        /// 忽略激活通知，不读取或修改实例。
        /// </summary>
        public void OnActive(in EffectExecutionContext context, EffectInstance instance) { }
        /// <summary>
        /// 忽略活动期间的步进通知。
        /// </summary>
        public void WhileActive(in EffectExecutionContext context, EffectInstance instance) { }
        /// <summary>
        /// 忽略移除通知，不执行表现清理。
        /// </summary>
        public void OnRemove(in EffectExecutionContext context, EffectInstance instance) { }
    }
}
