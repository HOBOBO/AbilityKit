namespace AbilityKit.Demo.Moba.Services.Buffs.Triggering
{
    using System;
    using System.Collections.Generic;
    using AbilityKit.Demo.Moba.Events.Buff;
    using AbilityKit.Demo.Moba.Systems;

    /// <summary>
    /// Buff 触发事件命名集中定义，避免配置、事件发布和表现桥接各自拼接字符串。
    /// </summary>
    [MobaTriggerEvent(MobaBuffTriggering.Prefixes.Buff, typeof(BuffEventArgs), isPrefix: true)]
    [MobaTriggerEvent(MobaBuffTriggering.Events.ApplyOrRefresh, typeof(BuffEventArgs), BindingMember = nameof(MobaBuffTriggering.Events.ApplyOrRefresh))]
    [MobaTriggerEvent(MobaBuffTriggering.Events.Remove, typeof(BuffEventArgs), BindingMember = nameof(MobaBuffTriggering.Events.Remove))]
    [MobaTriggerEvent(MobaBuffTriggering.Events.Interval, typeof(BuffEventArgs), BindingMember = nameof(MobaBuffTriggering.Events.Interval))]
    public static partial class MobaBuffTriggering
    {
        public static class Prefixes
        {
            public const string Buff = "buff.";
        }

        public static class Separators
        {
            public const string EventSegment = ".";
        }

        public static class Events
        {
            public const string ApplyOrRefresh = "buff.apply";
            public const string Apply = ApplyOrRefresh;
            public const string Remove = "buff.remove";
            public const string Interval = "buff.interval";
            public const string Stack = "buff.stack";
            public const string Refresh = "buff.refresh";
            public const string Tick = "buff.tick";
            public const string End = "buff.end";
            public const string Added = "buff.added";
            public const string Removed = "buff.removed";
            public const string StackChanged = "buff.stack_changed";
            public const string EffectTick = "buff.effect_tick";

            /// <summary>
            /// 生成某个具体效果的派生事件名，例如 buff.apply.42。
            /// </summary>
            public static string WithEffect(string baseEventId, int effectId)
            {
                return string.IsNullOrEmpty(baseEventId) || effectId <= 0
                    ? baseEventId
                    : baseEventId + Separators.EventSegment + effectId;
            }
        }

        internal static partial class Bound
        {
            internal static IReadOnlyList<EffectEvent> BindEffects(string eventName, IReadOnlyList<int> effectIds)
            {
                if (effectIds.Count == 0) return Array.Empty<EffectEvent>();
                var events = new List<EffectEvent>(effectIds.Count);
                foreach (var effectId in effectIds)
                {
                    if (effectId <= 0) continue;
                    events.Add(new EffectEvent(effectId, new MobaBoundTriggerEvent<BuffEventArgs>(Events.WithEffect(eventName, effectId))));
                }
                return events;
            }
        }

        internal readonly struct EffectEvent
        {
            internal EffectEvent(int effectId, MobaBoundTriggerEvent<BuffEventArgs> triggerEvent)
            {
                EffectId = effectId;
                Event = triggerEvent;
            }

            internal int EffectId { get; }
            internal MobaBoundTriggerEvent<BuffEventArgs> Event { get; }
        }

        public static class Stages
        {
            public const string ApplyOrRefresh = "apply";
            public const string Add = "add";
            public const string Remove = "remove";
            public const string Interval = "interval";

            public static bool IsRemove(string stage) => stage == Remove;
            public static bool IsInterval(string stage) => stage == Interval;

            /// <summary>
            /// 返回阶段上下文、持久来源和载荷谱系共用的执行类型。
            /// 添加和刷新沿用 BuffApply；移除和周期阶段有独立类型。
            /// </summary>
            internal static MobaExecutionKind ResolveExecutionKind(string stage)
            {
                if (IsRemove(stage)) return MobaExecutionKind.BuffRemove;
                if (IsInterval(stage)) return MobaExecutionKind.BuffTick;
                return MobaExecutionKind.BuffApply;
            }
        }
    }
}
