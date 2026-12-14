using System;

namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 将世界解析入口适配为标准服务提供者，不接管解析器的生命周期。
    /// </summary>
    public sealed class WorldServiceProviderAdapter : IServiceProvider
    {
        private readonly IWorldResolver _services;

        /// <summary>
        /// 绑定非空世界解析器；后续查询委托给同一个实例。
        /// </summary>
        public WorldServiceProviderAdapter(IWorldResolver services)
        {
            _services = services ?? throw new ArgumentNullException(nameof(services));
        }

        /// <summary>
        /// 空类型或尝试解析失败时返回空引用；解析器抛出的异常继续传播。
        /// </summary>
        public object GetService(Type serviceType)
        {
            if (serviceType == null) return null;
            return _services.TryResolve(serviceType, out var instance) ? instance : null;
        }
    }
}
