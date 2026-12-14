using System;

namespace AbilityKit.Ability.World.DI
{
    /// <summary>
    /// 在根容器之下解析和缓存作用域服务；使用方应先释放作用域，再释放根容器。
    /// </summary>
    public interface IWorldScope : IWorldResolver, IDisposable
    {
        /// <summary>
        /// 返回关联的根解析器；通过该入口解析不会使用当前作用域的缓存或播种实例。
        /// </summary>
        IWorldResolver Root { get; }
    }
}
