using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 提供服务注册信息的查询视图，不触发实例化。
    /// </summary>
    public interface IWorldServiceContainer
    {
        /// <summary>
        /// 显式注册的服务类型；可解析的内建入口不一定出现在此集合。
        /// </summary>
        IReadOnlyCollection<Type> RegisteredServiceTypes { get; }
        /// <summary>
        /// 检查类型是否有注册或属于实现的内建入口，不保证在当前作用域能成功解析。
        /// </summary>
        bool IsRegistered(Type serviceType);
    }
}
