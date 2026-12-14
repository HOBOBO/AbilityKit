using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Effect;
using AbilityKit.Demo.Moba.Events.Buff;

using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs.Core;
using AbilityKit.Demo.Moba.Services.Buffs.Runtime;
using AbilityKit.Demo.Moba.Services.Buffs.Presentation;
using AbilityKit.Demo.Moba.Services.Buffs.Triggering;

namespace AbilityKit.Demo.Moba.Services.Buffs {
    /// <summary>
    /// Buff 事件发布器：把生命周期阶段转换成 Triggering EventBus 可消费的 BuffEventArgs。
    /// </summary>
    internal sealed class BuffEventPublisher
    {
        private readonly AbilityKit.Triggering.Eventing.IEventBus _eventBus;

        public BuffEventPublisher(AbilityKit.Triggering.Eventing.IEventBus eventBus)
        {
            _eventBus = eventBus;
        }

        public void PublishApplyOrRefresh(BuffMO buff, int sourceActorId, int targetActorId, float durationSeconds, BuffRuntime runtime)
        {
            if (_eventBus == null) return;
            if (buff == null) return;

            PublishEvent(MobaBuffTriggering.Bound.ApplyOrRefresh, buff.Id, 0, null, sourceActorId, targetActorId, durationSeconds, MobaExecutionEndReason.None, runtime);
        }

        public void PublishRemove(BuffMO buff, int sourceActorId, int targetActorId, BuffRuntime runtime, MobaExecutionEndReason reason)
        {
            if (_eventBus == null) return;
            if (buff == null) return;

            PublishEvent(MobaBuffTriggering.Bound.Remove, buff.Id, 0, MobaBuffTriggering.Stages.Remove, sourceActorId, targetActorId, 0f, reason, runtime);
            PublishPerEffect(buff.OnRemoveEvents, MobaBuffTriggering.Stages.Remove, buff.Id, sourceActorId, targetActorId, runtime, reason);
        }

        /// <summary>
        /// 为每个配置效果额外发布带 effectId 后缀的事件，便于触发器按具体效果订阅。
        /// </summary>
        public void PublishAddEffects(BuffMO buff, int sourceActorId, int targetActorId, BuffRuntime runtime)
        {
            if (_eventBus == null || buff == null) return;
            PublishPerEffect(buff.OnAddEvents, MobaBuffTriggering.Stages.Add, runtime != null ? runtime.BuffId : 0,
                sourceActorId, targetActorId, runtime, MobaExecutionEndReason.None);
        }

        public void PublishInterval(BuffMO buff, int sourceActorId, int targetActorId, BuffRuntime runtime)
        {
            if (_eventBus == null) return;
            if (buff == null) return;

            PublishEvent(MobaBuffTriggering.Bound.Interval, runtime != null ? runtime.BuffId : 0, 0, MobaBuffTriggering.Stages.Interval,
                sourceActorId, targetActorId, 0f, MobaExecutionEndReason.None, runtime);
        }

        private void PublishPerEffect(IReadOnlyList<MobaBuffTriggering.EffectEvent> events, string stage, int buffId,
            int sourceActorId, int targetActorId, BuffRuntime runtime, MobaExecutionEndReason reason)
        {
            for (var index = 0; index < events.Count; index++)
            {
                var effectEvent = events[index];
                PublishEvent(effectEvent.Event, buffId, effectEvent.EffectId, stage, sourceActorId, targetActorId, 0f, reason, runtime);
            }
        }

        private static BuffEventArgs CreateArgs(string eventId, int buffId, int effectId, string stage, int sourceActorId, int targetActorId, float durationSeconds, MobaExecutionEndReason reason, BuffRuntime runtime)
        {
            return new BuffEventArgs
            {
                EventId = eventId,
                SourceActorId = sourceActorId,
                TargetActorId = targetActorId,
                BuffId = buffId,
                EffectId = effectId,
                Stage = stage,
                StackCount = runtime != null ? runtime.StackCount : 0,
                DurationSeconds = durationSeconds,
                RemoveReason = reason,
                SourceContextId = runtime != null ? runtime.SourceContextId : 0,
                RuntimeContextId = runtime != null ? runtime.RuntimeContextId : 0L,
                RuntimeContextVersion = runtime != null ? runtime.RuntimeContextVersion : 0L,
                RuntimeContextIdentity = runtime != null ? runtime.RuntimeContextIdentity : default,
                Runtime = runtime,
            };
        }

        /// <summary>
        /// 同时发布强类型和 object 事件，兼容不同触发器监听方式。
        /// </summary>
        private void PublishEvent(MobaBoundTriggerEvent<BuffEventArgs> triggerEvent, int buffId, int effectId, string stage,
            int sourceActorId, int targetActorId, float durationSeconds, MobaExecutionEndReason reason, BuffRuntime runtime)
        {
            var args = CreateArgs(triggerEvent.Name, buffId, effectId, stage, sourceActorId, targetActorId, durationSeconds, reason, runtime);
            _eventBus.Publish(triggerEvent.Key, in args);
            var objectKey = triggerEvent.ObjectKey;
            if (_eventBus.HasSubscribers(objectKey))
            {
                object boxed = args;
                _eventBus.Publish(objectKey, in boxed);
            }
        }
    }
}

