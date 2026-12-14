using System;

namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 在创建作用域时注入外部实例；实例只参与当前作用域解析，不改写根容器的注册。
    /// 同类型的播种实例优先于容器注册，且仍由调用方负责其生命周期。
    /// </summary>
    public interface IWorldScopeSeeder
    {
        /// <summary>
        /// 按指定类型播种非空且兼容的实例；覆盖同键的旧播种值，返回播种器以继续配置。
        /// </summary>
        IWorldScopeSeeder Seed(Type serviceType, object instance);

        /// <summary>
        /// 以泛型参数作为播种键，而不是使用实例的运行时类型。
        /// </summary>
        IWorldScopeSeeder Seed<TService>(TService instance);
    }
}
