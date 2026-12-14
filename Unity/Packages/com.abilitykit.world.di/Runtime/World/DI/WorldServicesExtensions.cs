using System;

namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 提供世界解析器与标准服务提供者之间的适配入口。
    /// </summary>
    public static class WorldServicesExtensions
    {
        /// <summary>
        /// 创建包装当前解析器的适配器，不复制服务或转移解析器所有权。
        /// </summary>
        public static IServiceProvider AsServiceProvider(this IWorldResolver services)
        {
            if (services == null) throw new ArgumentNullException(nameof(services));
            return new WorldServiceProviderAdapter(services);
        }
    }
}
