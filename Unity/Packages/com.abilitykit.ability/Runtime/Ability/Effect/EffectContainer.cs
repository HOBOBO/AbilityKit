using System;
using System.Collections.Generic;
using AbilityKit.Core.Eventing;
using AbilityKit.Core.Logging;
using AbilityKit.Deterministic;
using AbilityKit.Ability.Share.ECS;
using AbilityKit.Ability.Share.Effect;
using AbilityKit.ECS;
using AbilityKit.Triggering.Eventing;
using GameplayEffectSpec = AbilityKit.Ability.Share.Effect.GameplayEffectSpec;
using EffectInstance = AbilityKit.Ability.Share.Effect.EffectInstance;
using EffectExecutionContext = AbilityKit.Effect.EffectExecutionContext;

namespace AbilityKit.Ability.Share.Effect
{
    /// <summary>
    /// 管理目标上的效果实例，负责应用要求、实例计时、周期执行及移除；每次操作使用调用方提供的上下文。
    /// </summary>
    public sealed class EffectContainer
    {
        private readonly List<EffectInstance> _active = new List<EffectInstance>(16);
        private int _nextId = 1;

        /// <summary>
        /// 当前活动实例的实时只读视图，不是快照；瞬时效果在应用调用返回前已被移除。
        /// </summary>
        public IReadOnlyList<EffectInstance> Active => _active;

        /// <summary>
        /// 检查目标标签要求，创建并应用效果；瞬时效果在同一次调用内完成移除。
        /// </summary>
        /// <param name="spec">非空的效果定义。</param>
        /// <param name="context">本次应用的来源和目标上下文，必须提供帧时间。</param>
        /// <returns>创建的实例，即使它是已移除的瞬时效果；标签要求不满足时返回空引用。</returns>
        /// <remarks>先通知应用观察方并尝试发布默认应用事件，再授予标签、调用组件和表现。周期效果可按定义在应用时立即执行一次。</remarks>
        public EffectInstance Apply(GameplayEffectSpec spec, in EffectExecutionContext context)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (context.Time == null) throw new ArgumentNullException(nameof(context.Time));

            var targetTags = context.TargetTags;
            if (spec.ApplicationRequirements.Required != null || spec.ApplicationRequirements.Blocked != null)
            {
                if (targetTags == null) return null;
                if (!spec.ApplicationRequirements.IsSatisfiedBy(targetTags)) return null;
            }

            var inst = new EffectInstance(_nextId++, spec);
            ObserveApplication(inst, in context);

            PublishDefaultEvent(context.EventBus, EffectTriggering.Events.Apply, in context, inst);

            if (targetTags != null && spec.GrantedTags != null)
            {
                foreach (var tag in spec.GrantedTags)
                {
                    targetTags.Add(tag);
                }
            }

            var components = spec.Components;
            for (int i = 0; i < components.Count; i++)
            {
                components[i]?.OnApply(in context, inst);
            }

            (spec.Cue ?? NullGameplayEffectCue.Instance).OnActive(in context, inst);

            _active.Add(inst);

            if (spec.DurationPolicy == EffectDurationPolicy.Instant)
            {
                Remove(inst.Id, in context);
                return inst;
            }

            if (spec.PeriodSeconds > 0f && spec.ExecutePeriodicOnApply)
            {
                TickInstance(inst, in context);
            }

            if (spec.PeriodSeconds > 0f)
            {
                inst.NextTickRaw = Fixed64.FromSingle(System.Math.Max(0f, spec.PeriodSeconds)).RawValue;
            }

            return inst;
        }

        /// <summary>
        /// 按容器内的实例标识查找并移除效果；不存在时返回假。
        /// </summary>
        /// <remarks>先从活动列表摘除，再尝试发布默认移除事件，随后调用表现、组件并移除授予的标签。调用方应提供对应目标的上下文。</remarks>
        public bool Remove(int instanceId, in EffectExecutionContext context)
        {
            for (int i = 0; i < _active.Count; i++)
            {
                var inst = _active[i];
                if (inst == null || inst.Id != instanceId) continue;

                RemoveAt(i, in context);
                return true;
            }

            return false;
        }

        /// <summary>
        /// 按上下文的正帧步长推进所有活动实例，执行到期的周期回调并移除已耗尽时长的效果。
        /// </summary>
        /// <remarks>同一步可以补执行多个到期周期；周期处理先于持续时间到期移除。实例不保存应用时的上下文，本步回调收到的是当前传入的上下文。</remarks>
        public void Step(in EffectExecutionContext context)
        {
            if (context.Time == null) throw new ArgumentNullException(nameof(context.Time));

            var dt = context.Time.DeltaTime;
            if (dt <= 0f) return;

            /*
             * 帧步长仅换算一次；各实例直接用定点原始值累加或扣减计时。
             */
            var dtRaw = Fixed64.FromSingle(dt).RawValue;
            var minTickRaw = Fixed64.FromSingle(0.0001f).RawValue;

            for (int i = _active.Count - 1; i >= 0; i--)
            {
                var inst = _active[i];
                if (inst == null)
                {
                    _active.RemoveAt(i);
                    continue;
                }

                var spec = inst.Spec;

                inst.ElapsedRaw += dtRaw;

                (spec.Cue ?? NullGameplayEffectCue.Instance).WhileActive(in context, inst);

                if (spec.DurationPolicy == EffectDurationPolicy.Duration)
                {
                    inst.RemainingRaw -= dtRaw;
                }

                if (spec.PeriodSeconds > 0f)
                {
                    inst.NextTickRaw -= dtRaw;
                    var periodRaw = Fixed64.FromSingle(spec.PeriodSeconds).RawValue;
                    var tickStepRaw = periodRaw < minTickRaw ? minTickRaw : periodRaw;
                    while (inst.NextTickRaw <= 0L)
                    {
                        TickInstance(inst, in context);
                        inst.NextTickRaw += tickStepRaw;
                    }
                }

                if (spec.DurationPolicy == EffectDurationPolicy.Duration && inst.RemainingRaw <= 0L)
                {
                    RemoveAt(i, in context);
                }
            }
        }

        private static void ObserveApplication(EffectInstance instance, in EffectExecutionContext context)
        {
            if (context.Services == null) return;
            try
            {
                if (context.Services.GetService(typeof(AbilityKit.Effect.IEffectApplicationObserver)) is
                    AbilityKit.Effect.IEffectApplicationObserver observer)
                    observer.OnApplication(instance, in context);
            }
            catch (Exception exception)
            {
                Log.Exception(exception, "[EffectContainer] application observation failed");
            }
        }

        private void TickInstance(EffectInstance inst, in EffectExecutionContext context)
        {
            PublishDefaultEvent(context.EventBus, EffectTriggering.Events.Tick, in context, inst);

            var components = inst.Spec.Components;
            for (int i = 0; i < components.Count; i++)
            {
                components[i]?.OnTick(in context, inst);
            }
        }

        private void RemoveAt(int index, in EffectExecutionContext context)
        {
            var inst = _active[index];
            _active.RemoveAt(index);
            if (inst == null) return;

            PublishDefaultEvent(context.EventBus, EffectTriggering.Events.Remove, in context, inst);

            (inst.Spec.Cue ?? NullGameplayEffectCue.Instance).OnRemove(in context, inst);

            var components = inst.Spec.Components;
            for (int i = 0; i < components.Count; i++)
            {
                components[i]?.OnRemove(in context, inst);
            }

            var targetTags = context.TargetTags;
            if (targetTags != null && inst.Spec.GrantedTags != null)
            {
                foreach (var tag in inst.Spec.GrantedTags)
                {
                    targetTags.Remove(tag);
                }
            }
        }

        private static void PublishDefaultEvent(IEventBus bus, EventKey<EffectEventArgs> eventKey, in EffectExecutionContext context, EffectInstance instance)
        {
            if (bus == null) return;

            if (context.Services != null)
            {
                try
                {
                    var sw = context.Services.GetService(typeof(IEffectTriggeringSwitch));
                    if (sw is IEffectTriggeringSwitch s && !s.Enabled)
                    {
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Log.Exception(ex, "[EffectContainer] read IEffectTriggeringSwitch failed");
                }
            }

            var args = new EffectEventArgs(context.Source, context.Target, instance);
            bus.Publish(eventKey, in args);
        }
    }
}
