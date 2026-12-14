using System;

namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 按类型解析世界服务；实际可用服务和实例生命周期取决于解析器所在层级。
    /// </summary>
    public interface IWorldResolver
    {
        /// <summary>
        /// 按运行时类型请求服务；不能解析时使用实现约定的异常报告失败。
        /// </summary>
        object Resolve(Type serviceType);
        /// <summary>
        /// 按泛型契约请求服务并返回相应类型的实例。
        /// </summary>
        T Resolve<T>();
        /// <summary>
        /// 尝试按运行时类型取得服务；返回假时不得使用输出，部分解析错误仍可抛出。
        /// </summary>
        bool TryResolve(Type serviceType, out object instance);
        /// <summary>
        /// 尝试取得可赋值给泛型契约的服务；并不保证吞掉工厂或解析异常。
        /// </summary>
        bool TryResolve<T>(out T instance);
    }
}
