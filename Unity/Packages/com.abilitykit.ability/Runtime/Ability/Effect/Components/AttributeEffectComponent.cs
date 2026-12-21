using System;
using AbilityKit.Attributes;
using AbilityKit.Attributes.Core;
using AbilityKit.Effect;

namespace AbilityKit.Ability.Share.Effect.Components
{
    /// <summary>
    /// 属性效果组件。
    /// 应用属性效果并在移除时自动清理。
    /// </summary>
    public sealed class AttributeEffectComponent : IEffectComponent
    {
        private readonly AttributeEffect _effect;

        /// <summary>
        /// 绑定待应用的属性效果；参数为空时应用回调不执行操作。
        /// </summary>
        public AttributeEffectComponent(AttributeEffect effect)
        {
            _effect = effect;
        }

        /// <summary>
        /// 将属性效果交给目标属性上下文，并在实例状态中记录非零的属性修饰来源标识。
        /// </summary>
        public void OnApply(in EffectExecutionContext context, EffectInstance instance)
        {
            if (_effect == null) return;
            if (instance == null) throw new ArgumentNullException(nameof(instance));

            var attrs = context.TargetAttributes;
            if (attrs == null) return;

            var sourceId = attrs.ApplyEffect(_effect);
            if (sourceId != 0)
            {
                instance.SetState("AttributeEffectSourceId", sourceId);
            }
        }

        /// <summary>
        /// 不在周期回调中重新应用属性效果。
        /// </summary>
        public void OnTick(in EffectExecutionContext context, EffectInstance instance)
        {
        }

        /// <summary>
        /// 按此实例记录的来源标识移除目标的属性修饰，并清除记录；不会撤销已提交的即时属性变更。
        /// </summary>
        public void OnRemove(in EffectExecutionContext context, EffectInstance instance)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));

            if (instance.TryGetState<int>("AttributeEffectSourceId", out var sourceId) && sourceId != 0)
            {
                var attrs = context.TargetAttributes;
                attrs?.ClearModifiers(sourceId);
                instance.RemoveState("AttributeEffectSourceId");
            }
        }
    }
}
