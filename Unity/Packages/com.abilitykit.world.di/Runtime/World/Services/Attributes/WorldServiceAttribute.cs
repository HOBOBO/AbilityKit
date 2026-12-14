using System;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Markers;

namespace AbilityKit.Ability.World.Services.Attributes
{
    /// <summary>
    /// 为实现类声明供扫描模块读取的服务注册元数据；同一个类可声明多个契约。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class WorldServiceAttribute : MarkerAttribute
    {
        /// <summary>
        /// 扫描时登记的契约类型；实现类须可赋值给该类型。
        /// </summary>
        public Type ServiceType { get; }
        /// <summary>
        /// 指定服务实例的缓存层级。
        /// </summary>
        public WorldLifetime Lifetime { get; }
        /// <summary>
        /// 保存声明方提供的默认标志；当前特性扫描不据此改变注册优先级。
        /// </summary>
        public bool IsDefault { get; }
        /// <summary>
        /// 启用此声明的扫描配置位；与扫描选项有交集才会纳入注册。
        /// </summary>
        public WorldServiceProfile Profile { get; }

        /// <summary>
        /// 保存扫描元数据；默认采用作用域生命周期并匹配所有已定义配置位。
        /// </summary>
        public WorldServiceAttribute(Type serviceType, WorldLifetime lifetime = WorldLifetime.Scoped, bool isDefault = true, WorldServiceProfile profile = WorldServiceProfile.All)
        {
            ServiceType = serviceType;
            Lifetime = lifetime;
            IsDefault = isDefault;
            Profile = profile;
        }
    }
}
