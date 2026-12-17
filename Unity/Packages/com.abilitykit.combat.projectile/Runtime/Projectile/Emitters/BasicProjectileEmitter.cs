using System;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 将单次发射直接交给投射物世界，不经过服务的发射调度和出生通知队列。
    /// </summary>
    public sealed class BasicProjectileEmitter : IProjectileEmitter
    {
        private readonly ProjectileWorld _world;

        /// <summary>
        /// 绑定执行实际生成的投射物世界。
        /// </summary>
        /// <exception cref="ArgumentNullException">未提供投射物世界。</exception>
        public BasicProjectileEmitter(ProjectileWorld world)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
        }

        /// <summary>
        /// 立即提交一份生成参数并返回新弹体标识；不会排入投射物服务的出生通知。
        /// </summary>
        public ProjectileId Emit(in ProjectileSpawnParams spawn)
        {
            return _world.Spawn(in spawn);
        }
    }
}
