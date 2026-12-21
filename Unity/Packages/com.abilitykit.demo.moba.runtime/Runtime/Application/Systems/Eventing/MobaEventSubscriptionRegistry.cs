using System;
using System.Collections.Generic;
using System.Reflection;
using AbilityKit.Core.Logging;
using AbilityKit.Core.Eventing;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.Services.Attributes;

namespace AbilityKit.Demo.Moba.Systems
{
    [WorldService(typeof(MobaEventSubscriptionRegistry))]
    public sealed class MobaEventSubscriptionRegistry : IService
    {
        private readonly Dictionary<string, Type> _exact = new Dictionary<string, Type>(StringComparer.Ordinal);
        private readonly List<PrefixEntry> _prefixes = new List<PrefixEntry>(8);

        public MobaEventSubscriptionRegistry() : this(generatedOnly: false)
        {
        }

        /// <summary>
        /// 作者化目录只消费正式生成映射，不受动态发现或开发期反射回退开关影响。
        /// </summary>
        internal static MobaEventSubscriptionRegistry CreateGeneratedOnly() => new MobaEventSubscriptionRegistry(generatedOnly: true);

        private MobaEventSubscriptionRegistry(bool generatedOnly)
        {
            if (MobaGeneratedEventMappingManifest.Register(this) > 0)
            {
                if (!generatedOnly && AppContext.TryGetSwitch(
                        "AbilityKit.Moba.EnableDynamicEventMappingDiscovery",
                        out var dynamicDiscoveryEnabled) && dynamicDiscoveryEnabled)
                {
                    DiscoverAndRegister();
                }

                return;
            }

            var reflectionFallbackDisabled =
                AppContext.TryGetSwitch(
                    "AbilityKit.Moba.DisableEventMappingReflectionFallback",
                    out var configuredFallbackDisabled) && configuredFallbackDisabled;
#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
            reflectionFallbackDisabled = true;
#endif
            if (generatedOnly || reflectionFallbackDisabled)
            {
                throw new InvalidOperationException(
                    "The generated MOBA event mapping manifest is empty and reflection fallback is disabled.");
            }

            DiscoverAndRegister();
        }

        /// <summary>
        /// 枚举实际登记的精确与前缀绑定，不展开运行时事件后缀，也不暴露可修改集合。
        /// </summary>
        internal IEnumerable<(string EventIdOrPrefix, Type ArgsType, bool IsPrefix)> EnumerateMappings()
        {
            foreach (var mapping in _exact)
                yield return (mapping.Key, mapping.Value, false);
            foreach (var mapping in _prefixes)
                yield return (mapping.Prefix, mapping.ArgsType, true);
        }

        private readonly struct PrefixEntry
        {
            public readonly string Prefix;
            public readonly Type ArgsType;

            public PrefixEntry(string prefix, Type argsType)
            {
                Prefix = prefix;
                ArgsType = argsType;
            }
        }

        public void RegisterExact<TArgs>(string eventId)
        {
            RegisterExact(eventId, typeof(TArgs));
        }

        public void RegisterPrefix<TArgs>(string prefix)
        {
            RegisterPrefix(prefix, typeof(TArgs));
        }

        public void RegisterExact(string eventId, Type argsType)
        {
            if (string.IsNullOrEmpty(eventId)) throw new ArgumentException(nameof(eventId));
            if (argsType == null) throw new ArgumentNullException(nameof(argsType));
            if (_exact.TryGetValue(eventId, out var existingType))
            {
                if (existingType != argsType)
                {
                    throw new InvalidOperationException(
                        $"Duplicate MOBA event mapping '{eventId}' uses both '{existingType.FullName}' and '{argsType.FullName}'.");
                }

                return;
            }

            _exact.Add(eventId, argsType);
        }

        public void RegisterPrefix(string prefix, Type argsType)
        {
            if (string.IsNullOrEmpty(prefix)) throw new ArgumentException(nameof(prefix));
            if (argsType == null) throw new ArgumentNullException(nameof(argsType));

            for (int i = 0; i < _prefixes.Count; i++)
            {
                var existing = _prefixes[i];
                if (!string.Equals(existing.Prefix, prefix, StringComparison.Ordinal)) continue;
                if (existing.ArgsType != argsType)
                {
                    throw new InvalidOperationException(
                        $"Duplicate MOBA event prefix '{prefix}' uses both '{existing.ArgsType.FullName}' and '{argsType.FullName}'.");
                }

                return;
            }

            // Keep the most specific prefix first so registration order is irrelevant.
            var insertAt = _prefixes.Count;
            for (int i = 0; i < _prefixes.Count; i++)
            {
                var existing = _prefixes[i];
                var lengthCompare = prefix.Length.CompareTo(existing.Prefix.Length);
                if (lengthCompare > 0 ||
                    (lengthCompare == 0 && string.CompareOrdinal(prefix, existing.Prefix) < 0))
                {
                    insertAt = i;
                    break;
                }
            }

            _prefixes.Insert(insertAt, new PrefixEntry(prefix, argsType));
        }

        public void DiscoverAndRegister(Assembly assembly = null)
        {
            if (assembly != null)
            {
                RegisterAssemblyMappings(assembly);
                return;
            }

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < assemblies.Length; i++)
            {
                RegisterAssemblyMappings(assemblies[i]);
            }
        }
        private void RegisterAssemblyMappings(Assembly assembly)
        {
            if (assembly == null) return;

            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types;
            }

            if (types == null) return;

            for (var i = 0; i < types.Length; i++)
            {
                var type = types[i];
                if (type == null) continue;

                var attrs = type.GetCustomAttributes<MobaTriggerEventAttribute>(inherit: false);
                foreach (var attr in attrs)
                {
                    if (attr == null || attr.ArgsType == null || string.IsNullOrEmpty(attr.EventIdOrPrefix))
                    {
                        continue;
                    }

                    if (attr.IsPrefix)
                    {
                        RegisterPrefix(attr.EventIdOrPrefix, attr.ArgsType);
                    }
                    else
                    {
                        RegisterExact(attr.EventIdOrPrefix, attr.ArgsType);
                    }
                }
            }
        }

        public bool TryGetArgsType(string eventId, out Type argsType)
        {
            argsType = null;
            if (string.IsNullOrEmpty(eventId)) return false;

            if (_exact.TryGetValue(eventId, out argsType) && argsType != null)
            {
                return true;
            }

            for (int i = 0; i < _prefixes.Count; i++)
            {
                var p = _prefixes[i];
                if (eventId.StartsWith(p.Prefix, StringComparison.Ordinal))
                {
                    argsType = p.ArgsType;
                    return argsType != null;
                }
            }

            return false;
        }

        public bool TrySubscribe<TArgs>(IEventBus eventBus, string eventId, Action<TArgs> handler, out IDisposable sub)
        {
            sub = null;
            if (eventBus == null) return false;
            if (string.IsNullOrEmpty(eventId)) return false;

            if (!TryGetArgsType(eventId, out var mappedType) || mappedType == null)
            {
                Log.Warning($"[MobaEventSubscriptionRegistry] Unsupported eventId (no mapping): {eventId}");
                return false;
            }

            if (mappedType != typeof(TArgs))
            {
                Log.Warning($"[MobaEventSubscriptionRegistry] eventId payload type mismatch: eventId={eventId}, mapped={mappedType.Name}, requested={typeof(TArgs).Name}");
                return false;
            }

            var eid = AbilityKit.Demo.Moba.Services.TriggeringIdUtil.GetEventEid(eventId);
            var key = new EventKey<TArgs>(eid);
            sub = eventBus.Subscribe(key, handler);
            return true;
        }

        public void Dispose()
        {
        }
    }
}
