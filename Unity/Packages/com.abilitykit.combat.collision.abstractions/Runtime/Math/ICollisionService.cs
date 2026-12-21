using AbilityKit.Ability.World.Services;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Collision
{
    /// <summary>
    /// 为运行时消费者提供碰撞世界的服务契约。
    /// </summary>
    public interface ICollisionService : IService
    {
        /// <summary>
        /// 获取供调用方注册碰撞体和执行查询的碰撞世界。
        /// </summary>
        ICollisionWorld World { get; }
    }
}
