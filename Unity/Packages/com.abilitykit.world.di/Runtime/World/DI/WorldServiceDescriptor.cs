using System;

namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 描述单个服务键的创建工厂、缓存层级及实例归属。
    /// </summary>
    public sealed class WorldServiceDescriptor
    {
        /// <summary>
        /// 用于精确匹配解析请求的服务类型。
        /// </summary>
        public readonly Type ServiceType;
        /// <summary>
        /// 登记的实现类型；工厂注册未明确实现类型时可等于服务类型。
        /// </summary>
        public readonly Type ImplType;
        /// <summary>
        /// 决定工厂执行和缓存层级的生命周期。
        /// </summary>
        public readonly WorldLifetime Lifetime;
        /// <summary>
        /// 表明容器是否管理实例生命周期；还需结合缓存层级判断。
        /// </summary>
        public readonly WorldServiceOwnership Ownership;
        /// <summary>
        /// 解析时由容器调用的实例工厂，参数为本次创建所使用的解析器。
        /// </summary>
        public readonly Func<IWorldResolver, object> Factory;

        /// <summary>
        /// 保存服务契约及工厂；没有实现类型时以服务类型填充诊断字段。
        /// </summary>
        public WorldServiceDescriptor(
            Type serviceType,
            Type implType,
            WorldLifetime lifetime,
            Func<IWorldResolver, object> factory,
            WorldServiceOwnership ownership = WorldServiceOwnership.Container)
        {
            ServiceType = serviceType ?? throw new ArgumentNullException(nameof(serviceType));
            ImplType = implType ?? serviceType;
            Lifetime = lifetime;
            Ownership = ownership;
            Factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        /// <summary>
        /// 使用服务类型作为实现类型的诊断值；解析时仍由工厂决定实际实例。
        /// </summary>
        public WorldServiceDescriptor(
            Type serviceType,
            WorldLifetime lifetime,
            Func<IWorldResolver, object> factory,
            WorldServiceOwnership ownership = WorldServiceOwnership.Container)
            : this(serviceType, serviceType, lifetime, factory, ownership)
        {
        }
    }
}
