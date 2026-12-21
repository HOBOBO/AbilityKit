using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AbilityKit.Ability.World.DI;

namespace AbilityKit.Ability.World.Services.Attributes
{
    /// <summary>
    /// 扫描服务特性并在不替换已有注册的前提下补齐服务；同一实现的契约可转发到同一实现注册。
    /// </summary>
    public sealed class AttributeWorldServicesModule : IWorldModule
    {
        private readonly bool _scanAllLoadedAssemblies;
        private readonly WorldServiceProfile _profile;
        private readonly Assembly[] _assemblies;
        private readonly string[] _namespacePrefixes;

        /// <summary>
        /// 以扫描配置和集合摘要标识缓存结果，不保存程序集或前缀数组本身。
        /// </summary>
        private readonly struct CacheKey : IEquatable<CacheKey>
        {
            public readonly WorldServiceProfile Profile;
            public readonly bool ScanAll;
            public readonly int AssembliesHash;
            public readonly int NamespacePrefixesHash;

            public CacheKey(WorldServiceProfile profile, bool scanAll, int assembliesHash, int namespacePrefixesHash)
            {
                Profile = profile;
                ScanAll = scanAll;
                AssembliesHash = assembliesHash;
                NamespacePrefixesHash = namespacePrefixesHash;
            }

            public bool Equals(CacheKey other)
            {
                return Profile == other.Profile && ScanAll == other.ScanAll && AssembliesHash == other.AssembliesHash && NamespacePrefixesHash == other.NamespacePrefixesHash;
            }

            public override bool Equals(object obj)
            {
                return obj is CacheKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = (int)Profile;
                    hash = (hash * 397) ^ (ScanAll ? 1 : 0);
                    hash = (hash * 397) ^ AssembliesHash;
                    hash = (hash * 397) ^ NamespacePrefixesHash;
                    return hash;
                }
            }
        }

        /// <summary>
        /// 只保存类型和注册方式；每次应用仍由目标构建器决定是否保留已有注册。
        /// </summary>
        private readonly struct Registration
        {
            public readonly Type ServiceType;
            public readonly Type ImplType;
            public readonly WorldLifetime Lifetime;
            public readonly bool IsAlias;

            public Registration(Type serviceType, Type implType, WorldLifetime lifetime, bool isAlias = false)
            {
                ServiceType = serviceType;
                ImplType = implType;
                Lifetime = lifetime;
                IsAlias = isAlias;
            }
        }

        private static readonly Dictionary<CacheKey, Registration[]> Cache = new Dictionary<CacheKey, Registration[]>();
        private static readonly object CacheLock = new object();

        /// <summary>
        /// 清除进程内缓存的扫描结果；不影响已应用的注册或已创建的容器。
        /// </summary>
        public static void ClearCache()
        {
            lock (CacheLock)
            {
                Cache.Clear();
            }
        }
 
        /// <summary>
        /// 使用指定程序集与可选命名空间前缀；保存传入数组引用，扫描时才读取。
        /// </summary>
        public AttributeWorldServicesModule(WorldServiceProfile profile, Assembly[] assemblies, string[] namespacePrefixes)
        {
            _profile = profile;
            _assemblies = assemblies;
            _namespacePrefixes = namespacePrefixes;
            _scanAllLoadedAssemblies = false;
        }

        /// <summary>
        /// 按开关选择扫描配置时已加载的程序集，或不扫描；前缀筛选区分大小写。
        /// </summary>
        public AttributeWorldServicesModule(WorldServiceProfile profile, bool scanAllLoadedAssemblies, string[] namespacePrefixes)
        {
            _profile = profile;
            _assemblies = null;
            _scanAllLoadedAssemblies = scanAllLoadedAssemblies;
            _namespacePrefixes = namespacePrefixes;
        }

        /// <summary>
        /// 读取或生成扫描结果后写入默认注册；同一实现声明了不同生命周期时按契约分别注册。
        /// </summary>
        public void Configure(WorldContainerBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));

            var assemblies = _assemblies;
            if (assemblies == null || assemblies.Length == 0)
            {
                if (!_scanAllLoadedAssemblies)
                {
                    return;
                }

                assemblies = AppDomain.CurrentDomain.GetAssemblies();
            }

            var assembliesHash = 0;
            for (int i = 0; i < assemblies.Length; i++)
            {
                var asm = assemblies[i];
                if (asm == null) continue;
                var name = asm.FullName;
                if (string.IsNullOrEmpty(name)) continue;
                assembliesHash = (assembliesHash * 397) ^ name.GetHashCode();
            }

            var namespacePrefixesHash = 0;
            if (_namespacePrefixes != null)
            {
                for (int i = 0; i < _namespacePrefixes.Length; i++)
                {
                    var p = _namespacePrefixes[i];
                    if (string.IsNullOrEmpty(p)) continue;
                    namespacePrefixesHash = (namespacePrefixesHash * 397) ^ p.GetHashCode();
                }
            }

            var key = new CacheKey(_profile, _scanAllLoadedAssemblies, assembliesHash, namespacePrefixesHash);
            Registration[] registrations;
            lock (CacheLock)
            {
                if (!Cache.TryGetValue(key, out registrations))
                {
                    registrations = BuildRegistrationPlan(assemblies, _profile, _namespacePrefixes);
                    Cache[key] = registrations;
                }
            }

            foreach (var registration in registrations)
            {
                if (registration.IsAlias)
                    builder.TryRegisterAlias(registration.ServiceType, registration.ImplType, registration.Lifetime);
                else
                    builder.TryRegisterType(registration.ServiceType, registration.ImplType, registration.Lifetime);
            }
        }

        /// <summary>
        /// 按实现首次出现的顺序及组内声明顺序生成操作。生命周期混用时逐契约独立注册，
        /// 一致时先注册实现再补别名；缓存不持有构建器、工厂或服务实例。
        /// </summary>
        private static Registration[] BuildRegistrationPlan(Assembly[] assemblies, WorldServiceProfile profile, string[] namespacePrefixes)
        {
            var plan = new List<Registration>(64);
            var declarations = ScanDeclarations(assemblies, profile, namespacePrefixes);
            foreach (var group in declarations.GroupBy(item => item.ImplType))
            {
                var lifetime = group.First().Lifetime;
                if (group.Any(item => item.Lifetime != lifetime))
                {
                    plan.AddRange(group);
                    continue;
                }

                plan.Add(new Registration(group.Key, group.Key, lifetime));
                foreach (var item in group)
                {
                    if (item.ServiceType != group.Key)
                        plan.Add(new Registration(item.ServiceType, group.Key, lifetime, isAlias: true));
                }
            }

            return plan.ToArray();
        }

        private static IEnumerable<Registration> ScanDeclarations(Assembly[] assemblies, WorldServiceProfile profile, string[] namespacePrefixes)
        {

            for (int a = 0; a < assemblies.Length; a++)
            {
                var asm = assemblies[a];
                if (asm == null) continue;
                Type[] types;
                try
                {
                    types = asm.GetTypes();
                }
                catch (ReflectionTypeLoadException e)
                {
                    types = e.Types;
                }

                if (types == null) continue;

                for (int i = 0; i < types.Length; i++)
                {
                    var t = types[i];
                    if (t == null) continue;
                    if (t.IsAbstract) continue;
                    if (t.IsInterface) continue;

                    if (namespacePrefixes != null && namespacePrefixes.Length > 0)
                    {
                        var ns = t.Namespace;
                        if (string.IsNullOrEmpty(ns)) continue;

                        var ok = false;
                        for (int p = 0; p < namespacePrefixes.Length; p++)
                        {
                            var prefix = namespacePrefixes[p];
                            if (string.IsNullOrEmpty(prefix)) continue;
                            if (ns.StartsWith(prefix, StringComparison.Ordinal))
                            {
                                ok = true;
                                break;
                            }
                        }

                        if (!ok) continue;
                    }

                    var attributes = CustomAttributeData.GetCustomAttributes(t);
                    for (int k = 0; k < attributes.Count; k++)
                    {
                        var attribute = attributes[k];
                        if (attribute.AttributeType != typeof(WorldServiceAttribute)) continue;
                        if (attribute.ConstructorArguments.Count != 4) continue;

                        var serviceType = attribute.ConstructorArguments[0].Value as Type;
                        var lifetime = (WorldLifetime)(int)attribute.ConstructorArguments[1].Value;
                        var attributeProfile = (WorldServiceProfile)(int)attribute.ConstructorArguments[3].Value;
                        if (serviceType == null) continue;
                        if ((attributeProfile & profile) == 0) continue;
                        if (!serviceType.IsAssignableFrom(t)) continue;

                        yield return new Registration(serviceType, t, lifetime);
                    }
                }
            }

        }
    }
}
