using System;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Combat.Collision;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 注册一个作用域投射物服务及其非持有的职责端口，不安装驱动系统。
    /// </summary>
    public sealed class ProjectileWorldModule : IWorldModule
    {
        /// <summary>
        /// 将各端口绑定到聚合接口解析出的同一实例，不创建额外的模拟世界。
        /// </summary>
        public void Configure(WorldContainerBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));

            builder.TryRegister(typeof(IProjectileService), typeof(ProjectileService), WorldLifetime.Scoped, resolver =>
            {
                resolver.TryResolve<AreaSweepCatalog>(out var sweepCatalog);
                return new ProjectileService(resolver.Resolve<ICollisionService>(), sweepCatalog);
            });
            builder.TryRegisterServiceAlias<IProjectileGameplay, IProjectileService>();
            builder.TryRegisterServiceAlias<IProjectileNotifications, IProjectileService>();
            builder.TryRegisterServiceAlias<IProjectileFrameDriver, IProjectileService>();
            builder.TryRegisterServiceAlias<IProjectileRollbackState, IProjectileService>();
        }
    }
}
