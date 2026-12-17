using System;
using System.Collections.Generic;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 按数字种类创建投射物命中策略；内置命中退出、穿透和弹射，项目侧可另行注册扩展。
    /// 弹射策略只提供命中预算，目标筛选和改向由投射物世界负责。找不到种类或工厂返回空策略时显式失败。
    /// </summary>
    public static class ProjectileHitPolicyFactory
    {
        private static readonly object SyncRoot = new object();
        private static readonly Dictionary<int, Func<int, IProjectileHitPolicy>> Factories =
            new Dictionary<int, Func<int, IProjectileHitPolicy>>();
        private static readonly Dictionary<int, Type> MarkedTypes = new Dictionary<int, Type>();

        private static readonly Dictionary<int, PierceHitPolicy> PierceCache = new Dictionary<int, PierceHitPolicy>(16);
        private static readonly Dictionary<int, PierceHitPolicy> BounceCache = new Dictionary<int, PierceHitPolicy>(16);
        private static readonly IProjectileHitPolicy InfinitePierce = new InfinitePierceHitPolicy();

        /// <summary>
        /// 当前构造入口表里的种类数，不包括内置策略以及仅保留标记类型的种类。
        /// </summary>
        public static int RegisteredKindCount
        {
            get { lock (SyncRoot) return Factories.Count; }
        }

        /// <summary>
        /// 注册一个命中策略构造入口。同一 kind 重复注册时保留首次注册的实现。
        /// </summary>
        public static void RegisterFactory(int kind, Func<int, IProjectileHitPolicy> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            if (IsBuiltInKind(kind))
                throw new InvalidOperationException($"Projectile hit policy kind {kind} is built in and cannot be replaced.");
            lock (SyncRoot)
            {
                if (!Factories.ContainsKey(kind)) Factories[kind] = factory;
            }
        }

        /// <summary>
        /// 移除自定义构造入口，不能移除内置种类；已登记的标记类型仍可作为后备构造来源。
        /// </summary>
        public static bool UnregisterFactory(int kind)
        {
            if (kind == (int)ProjectileHitPolicyKind.ExitOnHit ||
                kind == (int)ProjectileHitPolicyKind.Pierce ||
                kind == (int)ProjectileHitPolicyKind.Bounce)
                return false;
            lock (SyncRoot)
            {
                return Factories.Remove(kind);
            }
        }

        /// <summary>
        /// 扫描程序集，按 <see cref="ProjectileHitPolicyAttribute"/> 注册命中策略。
        /// </summary>
        public static void Scan(params System.Reflection.Assembly[] assemblies)
        {
            if (assemblies == null) return;
            for (var i = 0; i < assemblies.Length; i++)
            {
                if (assemblies[i] == null) continue;
                Type[] types;
                try { types = assemblies[i].GetTypes(); }
                catch (System.Reflection.ReflectionTypeLoadException e)
                {
                    types = e.Types;
                }

                for (var t = 0; t < types.Length; t++)
                {
                    var type = types[t];
                    if (type == null || type.IsAbstract || type.IsInterface) continue;
                    if (!typeof(IProjectileHitPolicy).IsAssignableFrom(type)) continue;
                    var attr = (ProjectileHitPolicyAttribute)Attribute.GetCustomAttribute(
                        type, typeof(ProjectileHitPolicyAttribute));
                    if (attr == null) continue;
                    RegisterMarkedType(attr.Kind, type);
                }
            }
        }

        /// <summary>
        /// 显式登记策略类型，无需扫描程序集；要求类型可实例化且具有公开无参构造。
        /// </summary>
        public static void RegisterType(int kind, Type policyType)
        {
            if (policyType == null) throw new ArgumentNullException(nameof(policyType));
            if (!typeof(IProjectileHitPolicy).IsAssignableFrom(policyType) ||
                policyType.IsAbstract || policyType.IsInterface)
                throw new ArgumentException("Policy type must be a concrete IProjectileHitPolicy.", nameof(policyType));
            if (policyType.GetConstructor(Type.EmptyTypes) == null)
                throw new ArgumentException("Policy type must have a public parameterless constructor; use RegisterFactory otherwise.", nameof(policyType));
            RegisterMarkedType(kind, policyType);
        }

        /// <summary>
        /// 按种类和参数获取策略；退出策略共享实例，负穿透参数使用无限穿透，弹射参数最少按一次命中处理。
        /// 未注册的种类或返回空策略的工厂会显式失败。
        /// </summary>
        public static IProjectileHitPolicy Create(ProjectileHitPolicyKind kind, int param)
        {
            return Create((int)kind, param);
        }

        /// <summary>
        /// 按整数种类获取策略。显式工厂接收配置参数，按标记类型构造时只调用无参构造。
        /// </summary>
        public static IProjectileHitPolicy Create(int kind, int param)
        {
            /*
             * 内置种类优先使用对应分支；有限穿透和弹射各自按预算缓存，负穿透参数返回无限穿透单例。
             */
            if (kind == (int)ProjectileHitPolicyKind.Pierce)
                return CreatePierce(param);
            if (kind == (int)ProjectileHitPolicyKind.ExitOnHit)
                return ExitOnHitPolicy.Instance;
            if (kind == (int)ProjectileHitPolicyKind.Bounce)
                return CreateBounce(param);

            Func<int, IProjectileHitPolicy> factory = null;
            Type markedType = null;
            lock (SyncRoot)
            {
                if (!Factories.TryGetValue(kind, out factory))
                    MarkedTypes.TryGetValue(kind, out markedType);
            }

            if (factory != null)
            {
                var policy = factory(param);
                if (policy == null)
                    throw new InvalidOperationException($"Projectile hit policy factory for kind {kind} returned null.");
                return policy;
            }

            if (markedType != null && markedType.GetConstructor(Type.EmptyTypes) != null &&
                Activator.CreateInstance(markedType) is IProjectileHitPolicy created && created != null)
                return created;

            throw new InvalidOperationException($"Projectile hit policy kind {kind} is not registered.");
        }

        private static void RegisterMarkedType(int kind, Type policyType)
        {
            if (IsBuiltInKind(kind))
                throw new InvalidOperationException($"Projectile hit policy kind {kind} is built in and cannot be replaced.");
            if (!typeof(IProjectileHitPolicy).IsAssignableFrom(policyType) ||
                policyType.IsAbstract || policyType.IsInterface || policyType.GetConstructor(Type.EmptyTypes) == null)
                throw new ArgumentException("Marked policy type must be concrete, implement IProjectileHitPolicy, and have a public parameterless constructor.", nameof(policyType));
            lock (SyncRoot)
            {
                if (MarkedTypes.ContainsKey(kind)) return;
                MarkedTypes[kind] = policyType;
                if (!Factories.ContainsKey(kind)) Factories[kind] = new ActivatorFactory(policyType).Create;
            }
        }

        /// <summary>
        /// 检查种类是否可由内置分支、已注册工厂或标记类型解析；不调用构造入口。
        /// </summary>
        internal static void ValidateRegisteredKind(ProjectileHitPolicyKind kind)
        {
            if (IsBuiltInKind((int)kind)) return;
            lock (SyncRoot)
            {
                if (Factories.ContainsKey((int)kind) || MarkedTypes.ContainsKey((int)kind)) return;
            }
            throw new InvalidOperationException($"Projectile hit policy kind {(int)kind} is not registered.");
        }

        private static bool IsBuiltInKind(int kind)
        {
            return kind == (int)ProjectileHitPolicyKind.ExitOnHit ||
                   kind == (int)ProjectileHitPolicyKind.Pierce ||
                   kind == (int)ProjectileHitPolicyKind.Bounce;
        }

        private static IProjectileHitPolicy CreatePierce(int param)
        {
            if (param < 0) return InfinitePierce;
            var n = Math.Max(1, param);
            lock (SyncRoot)
            {
                if (PierceCache.TryGetValue(n, out var cached) && cached != null) return cached;
                var created = new PierceHitPolicy(n);
                PierceCache[n] = created;
                return created;
            }
        }

        private static IProjectileHitPolicy CreateBounce(int param)
        {
            var n = Math.Max(1, param);
            lock (SyncRoot)
            {
                if (BounceCache.TryGetValue(n, out var cached) && cached != null) return cached;
                var created = new PierceHitPolicy(n);
                BounceCache[n] = created;
                return created;
            }
        }

        /// <summary>
        /// 将策略类型的公开无参构造适配为工厂委托，配置参数不参与实例化。
        /// </summary>
        private sealed class ActivatorFactory
        {
            private readonly Type _type;

            public ActivatorFactory(Type type) { _type = type; }

            public IProjectileHitPolicy Create(int param)
            {
                if (_type.GetConstructor(Type.EmptyTypes) == null) return null;
                return Activator.CreateInstance(_type) as IProjectileHitPolicy;
            }
        }

        /// <summary>
        /// 无限穿透策略，不扣除剩余预算，也不因策略判断而退出。
        /// </summary>
        private sealed class InfinitePierceHitPolicy : IProjectileHitPolicy
        {
            public bool ShouldExitOnHit(in ProjectileHitEvent hit, ref int hitsRemaining)
            {
                return false;
            }
        }
    }
}
