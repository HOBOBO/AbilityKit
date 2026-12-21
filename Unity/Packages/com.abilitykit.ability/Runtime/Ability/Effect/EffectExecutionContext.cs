using System;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Attributes.Core;
using AbilityKit.Ability.Share.ECS;
using AbilityKit.Triggering.Eventing;
using AbilityKit.ECS;
using GameplayTagContainer = AbilityKit.GameplayTags.GameplayTagContainer;

namespace AbilityKit.Effect
{
    /// <summary>
    /// 可选的效果应用观察端口。只读观察新实例与应用上下文，不参与应用判定和恢复。
    /// </summary>
    public interface IEffectApplicationObserver
    {
        /// <summary>
        /// 在通过应用要求并分配实例后调用；不得修改效果或战斗状态。
        /// </summary>
        void OnApplication(AbilityKit.Ability.Share.Effect.EffectInstance instance, in EffectExecutionContext context);
    }

    /// <summary>
    /// 一次效果操作的只读参数集合；其中的目标、服务和事件总线仍是运行时引用。
    /// </summary>
    public readonly struct EffectExecutionContext
    {
        /// <summary>
        /// 用于查找应用观察方与默认事件开关等可选服务；可为空。
        /// </summary>
        public readonly IServiceProvider Services;
        /// <summary>
        /// 当前帧的时间来源；容器应用与步进要求非空，步进读取其帧步长。
        /// </summary>
        public readonly IFrameTime Time;

        /// <summary>
        /// 调用方传入的来源对象，原样交给事件和组件；不用于解析目标单位。
        /// </summary>
        public readonly object Source;
        /// <summary>
        /// 调用方传入的目标对象，原样交给事件和组件；可与目标单位接口不同。
        /// </summary>
        public readonly object Target;
        /// <summary>
        /// 调用方传递的来源执行上下文标识，用于关联本次应用与上游执行。
        /// </summary>
        public readonly long SourceContextId;

        /// <summary>
        /// 供效果访问目标标签及属性的单位接口，正常构造时必须提供。
        /// </summary>
        public readonly IUnitFacade TargetUnit;

        /// <summary>
        /// 读取目标单位当前的标签容器，不复制标签。
        /// </summary>
        public GameplayTagContainer TargetTags => TargetUnit.Tags;
        /// <summary>
        /// 读取目标单位当前的属性上下文，属性组件通过此对象应用或清理修饰。
        /// </summary>
        public AttributeContext TargetAttributes => TargetUnit.Attributes;
        /// <summary>
        /// 可选的默认效果事件发布端口；为空时不发布默认事件。
        /// </summary>
        public readonly IEventBus EventBus;

        /// <summary>
        /// 组装一次效果操作的上下文，保存给定引用，不建立或接管来源上下文生命周期。
        /// </summary>
        /// <param name="services">可选的服务提供者。</param>
        /// <param name="time">帧时间来源，容器应用和步进时要求非空。</param>
        /// <param name="source">供事件及组件使用的来源对象。</param>
        /// <param name="target">供事件及组件使用的目标对象。</param>
        /// <param name="sourceContextId">用于关联上游执行的上下文标识。</param>
        /// <param name="targetUnit">用于读取目标标签与属性的单位接口。</param>
        /// <param name="eventBus">可选的默认事件总线。</param>
        /// <exception cref="ArgumentNullException">目标单位接口为空。</exception>
        public EffectExecutionContext(
            IServiceProvider services,
            IFrameTime time,
            object source,
            object target,
            long sourceContextId,
            IUnitFacade targetUnit,
            IEventBus eventBus)
        {
            Services = services;
            Time = time;
            Source = source;
            Target = target;
            SourceContextId = sourceContextId;
            TargetUnit = targetUnit ?? throw new ArgumentNullException(nameof(targetUnit));
            EventBus = eventBus;
        }

        /// <summary>
        /// 返回仅替换来源上下文标识的新值，保留其他引用且不修改原值。
        /// </summary>
        public EffectExecutionContext WithSourceContextId(long sourceContextId)
        {
            return new EffectExecutionContext(
                Services, Time, Source, Target, sourceContextId, TargetUnit, EventBus);
        }
    }
}
