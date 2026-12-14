using AbilityKit.Ability.World.DI;

namespace AbilityKit.Ability.World.Abstractions
{
    /// <summary>
    /// 为世界内部对象提供世界标识和服务解析入口；不提供初始化、推进或销毁操作。
    /// </summary>
    public interface IWorldContext
    {
        /// <summary>
        /// 当前世界的身份标识。
        /// </summary>
        WorldId Id { get; }
        /// <summary>
        /// 当前世界的实现类型标识。
        /// </summary>
        string WorldType { get; }
        /// <summary>
        /// 由世界提供的服务解析器，其生命周期由世界管理。
        /// </summary>
        IWorldResolver Services { get; }
    }
}
