namespace AbilityKit.Ability.Share.Effect
{
    using AbilityKit.Effect;
    
    /// <summary>
    /// 参与效果实例生命周期的执行组件；跨回调的数据可写入实例状态，避免存入共享组件字段。
    /// </summary>
    public interface IEffectComponent
    {
        /// <summary>
        /// 应用时在授予目标标签之后调用，此时实例尚未加入活动列表。
        /// </summary>
        void OnApply(in EffectExecutionContext context, EffectInstance instance);
        /// <summary>
        /// 每次周期执行时调用，包括配置允许的应用时立即执行；不是每帧回调。
        /// </summary>
        void OnTick(in EffectExecutionContext context, EffectInstance instance);
        /// <summary>
        /// 实例从活动列表移除、表现已收到移除通知后调用；此时容器尚未撤回授予标签。
        /// </summary>
        void OnRemove(in EffectExecutionContext context, EffectInstance instance);
    }
}
