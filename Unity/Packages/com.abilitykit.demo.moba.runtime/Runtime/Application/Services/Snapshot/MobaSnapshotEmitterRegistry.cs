using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Markers;

/// <summary>
/// 文件名称: MobaSnapshotEmitterRegistry.cs
/// 
/// 功能描述: 扫描并解析基于 Attribute 注册的快照输出器。
/// 
/// 创建日期: 2026-05-27
/// 修改日期: 2026-05-27
/// </summary>
namespace AbilityKit.Demo.Moba.Services
{
    /// <summary>
    /// 快照输出器注册表。
    /// </summary>
    public sealed class MobaSnapshotEmitterRegistry : MobaMarkerRegistryBase<IMobaSnapshotEmitter>
    {
        private static readonly ExternalDescriptorCache ExternalDescriptors = new ExternalDescriptorCache();

        public MobaSnapshotEmitterRegistry() : base(8)
        {
        }

        /// <summary>
        /// 创建默认注册表并扫描已加载程序集。
        /// </summary>
        public static MobaSnapshotEmitterRegistry CreateDefault()
        {
            MobaSnapshotEmitterRegistry registry = new MobaSnapshotEmitterRegistry();
            if (RegisterGeneratedAndExternalEmitters(registry) == 0)
            {
                var reflectionFallbackDisabled =
                    AppContext.TryGetSwitch(
                        "AbilityKit.Moba.DisableSnapshotEmitterReflectionFallback",
                        out var configuredFallbackDisabled) && configuredFallbackDisabled;
#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
                reflectionFallbackDisabled = true;
#endif
                if (reflectionFallbackDisabled)
                {
                    throw new InvalidOperationException(
                        "The generated MOBA snapshot emitter manifest is empty and reflection fallback is disabled.");
                }

                MarkerScanner<MobaSnapshotEmitterAttribute>.Scan(
                    new[] { typeof(MobaSnapshotEmitterRegistry).Assembly },
                    registry);
                return registry;
            }

            return registry;
        }

        private static int RegisterGeneratedAndExternalEmitters(MobaSnapshotEmitterRegistry registry)
        {
            var runtimeAssembly = typeof(MobaSnapshotEmitterRegistry).Assembly;
            var generatedCount = MobaGeneratedSnapshotEmitterManifest.Register(registry);
            var assemblies = MobaRegistryAssemblyDiscovery.GetExternalAssemblies(runtimeAssembly);
            for (int i = 0; i < assemblies.Length; i++)
            {
                ExternalDescriptors.RegisterInto(assemblies[i], registry);
            }

            return generatedCount;
        }

        /// <summary>
        /// 按程序集实例缓存完整扫描的标记描述，不持有世界、注册表或输出器实例。
        /// </summary>
        internal sealed class ExternalDescriptorCache
        {
            private readonly ConditionalWeakTable<Assembly, DescriptorSet> _complete = new();
            private readonly Func<Assembly, Type[]> _readTypes;

            internal ExternalDescriptorCache(Func<Assembly, Type[]> readTypes = null)
            {
                _readTypes = readTypes ?? (assembly => assembly.GetTypes());
            }

            /// <summary>
            /// 按原始发现顺序登记；类型加载不完整时本次使用可用类型，下次重新扫描。
            /// </summary>
            internal void RegisterInto(Assembly assembly, MobaSnapshotEmitterRegistry registry)
            {
                if (_complete.TryGetValue(assembly, out var cached))
                {
                    cached.RegisterInto(registry);
                    return;
                }

                bool complete = true;
                Type[] types;
                try
                {
                    types = _readTypes(assembly);
                }
                catch (ReflectionTypeLoadException exception)
                {
                    types = exception.Types;
                    complete = false;
                }

                if (types == null) return;

                List<(int Priority, Type Type)> entries = null;
                foreach (var type in types)
                {
                    if (type == null || type.IsAbstract || type.IsInterface) continue;

                    foreach (MobaSnapshotEmitterAttribute attribute in type.GetCustomAttributes(typeof(MobaSnapshotEmitterAttribute), false))
                    {
                        registry.Register(attribute.Priority, type);
                        if (complete)
                        {
                            entries ??= new List<(int Priority, Type Type)>();
                            entries.Add((attribute.Priority, type));
                        }
                    }
                }

                if (complete)
                {
                    _complete.GetValue(assembly, _ => entries == null ? DescriptorSet.Empty : new DescriptorSet(entries.ToArray()));
                }
            }

            private sealed class DescriptorSet
            {
                internal static readonly DescriptorSet Empty = new(Array.Empty<(int Priority, Type Type)>());

                private readonly (int Priority, Type Type)[] _entries;

                internal DescriptorSet((int Priority, Type Type)[] entries)
                {
                    _entries = entries;
                }

                internal void RegisterInto(MobaSnapshotEmitterRegistry registry)
                {
                    foreach (var entry in _entries)
                    {
                        registry.Register(entry.Priority, entry.Type);
                    }
                }
            }
        }

        /// <summary>
        /// 注册指定优先级的输出器类型。
        /// </summary>
        public void Register(int priority, Type implType)
        {
            TryRegister(key: priority, implType);
        }

        internal bool TryRegisterGenerated(int priority, Type implType)
        {
            return TryRegister(key: priority, implType);
        }

        internal bool ContainsRegistration(int priority, Type implType)
        {
            var entries = GetEntriesSnapshot(sortByKey: false);
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Key == priority && entries[i].ImplType == implType)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 从世界服务容器解析所有输出器实例。
        /// </summary>
        public List<IMobaSnapshotEmitter> ResolveEmitters(IWorldResolver services)
        {
            List<Entry> sorted = GetEntriesSnapshot(sortByKey: true);

            List<IMobaSnapshotEmitter> emitters = new List<IMobaSnapshotEmitter>(sorted.Count);
            for (int i = 0; i < sorted.Count; i++)
            {
                Entry entry = sorted[i];
                if (services != null && services.TryResolve(entry.ImplType, out object service) && service is IMobaSnapshotEmitter emitter)
                {
                    emitters.Add(emitter);
                }
            }

            return emitters;
        }
    }
}
