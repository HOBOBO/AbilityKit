using System;
using System.Collections.Generic;

namespace AbilityKit.Demo.Moba.Systems
{
    internal static partial class MobaGeneratedEventMappingManifest
    {
        public static int Register(MobaEventSubscriptionRegistry registry)
        {
            var count = 0;
            AddGenerated(registry, ref count);
            return count;
        }

        static partial void AddGenerated(MobaEventSubscriptionRegistry registry, ref int count);

        private static readonly Lazy<Dictionary<string, Type>> GlobalObjectEvents =
            new Lazy<Dictionary<string, Type>>(CreateGlobalObjectEvents);

        /// <summary>
        /// 查询固定全局 object 通道；空载荷覆盖表示沿用订阅映射的类型。
        /// </summary>
        internal static bool TryGetGlobalObjectPayload(string eventName, out Type payloadType)
        {
            payloadType = null;
            return eventName != null && GlobalObjectEvents.Value.TryGetValue(eventName, out payloadType);
        }

        /// <summary>
        /// 查询是否存在独立于普通类型通道的实际全局载荷。
        /// </summary>
        internal static bool HasGlobalPayloadType(Type payloadType) =>
            payloadType != null && GlobalObjectEvents.Value.ContainsValue(payloadType);

        private static Dictionary<string, Type> CreateGlobalObjectEvents()
        {
            var events = new Dictionary<string, Type>(StringComparer.Ordinal);
            var complete = false;
            AddGlobalObjectEvents(events, ref complete);
            if (complete) return events;
            throw new InvalidOperationException("The generated MOBA global event channel manifest is missing. Build and load the MOBA CodeGen before resolving global subscriptions.");
        }

        static partial void AddGlobalObjectEvents(Dictionary<string, Type> events, ref bool complete);

        /// <summary>
        /// 查询仅由本程序集正式前缀声明确认的固定事件名，不检查或改变订阅匹配。
        /// </summary>
        internal static bool IsKnownPrefixEvent(string eventName)
        {
            var known = false;
            CheckKnownPrefixEvent(eventName, ref known);
            return known;
        }

        static partial void CheckKnownPrefixEvent(string eventName, ref bool known);

        internal static bool TryGetPublication(string eventName, out MobaTriggerPublication publication)
        {
            publication = MobaTriggerPublication.Unknown;
            if (string.IsNullOrEmpty(eventName)) return false;
            ResolvePublication(eventName, ref publication);
            return publication != MobaTriggerPublication.Unknown;
        }

        static partial void ResolvePublication(string eventName, ref MobaTriggerPublication publication);

        private static void AddExact<TArgs>(
            MobaEventSubscriptionRegistry registry,
            string eventId,
            ref int count)
        {
            registry.RegisterExact<TArgs>(eventId);
            count++;
        }

        private static void AddPrefix<TArgs>(
            MobaEventSubscriptionRegistry registry,
            string prefix,
            ref int count)
        {
            registry.RegisterPrefix<TArgs>(prefix);
            count++;
        }
    }
}
