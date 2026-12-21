using AbilityKit.Ability.World.Services;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Collision
{
    /// <summary>
    /// 碰撞服务实现
    /// </summary>
    public sealed class CollisionService : ICollisionService, IService
    {
        private readonly ICollisionWorld _world;

        /// <summary>
        /// 使用默认配置创建碰撞服务
        /// </summary>
        public CollisionService()
        {
            _world = CollisionWorldFactory.Create();
        }

        /// <summary>
        /// 使用指定配置创建碰撞服务
        /// </summary>
        public CollisionService(CollisionWorldOptions options)
        {
            _world = CollisionWorldFactory.Create(options);
        }

        /// <summary>
        /// 获取服务创建时选定的碰撞世界；多次读取返回同一实例。
        /// </summary>
        public ICollisionWorld World => _world;

        /// <summary>
        /// 当前服务没有额外释放步骤；调用不会清空碰撞世界。
        /// </summary>
        public void Dispose()
        {
        }
    }
}
