using System;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World;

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

            builder.TryRegisterType<IProjectileService, ProjectileService>(WorldLifetime.Scoped);
            builder.TryRegisterServiceAlias<IProjectileGameplay, IProjectileService>();
            builder.TryRegisterServiceAlias<IProjectileNotifications, IProjectileService>();
            builder.TryRegisterServiceAlias<IProjectileFrameDriver, IProjectileService>();
            builder.TryRegisterServiceAlias<IProjectileRollbackState, IProjectileService>();
        }
    }

    public sealed class ProjectileSystemsModule : IWorldModule, IEntitasSystemsInstaller
    {
        public void Configure(WorldContainerBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            builder.AddModule(new ProjectileWorldModule());
        }

        public void Install(global::Entitas.IContexts contexts, global::Entitas.Systems systems, IWorldResolver services)
        {
            if (contexts == null) throw new ArgumentNullException(nameof(contexts));
            if (systems == null) throw new ArgumentNullException(nameof(systems));
            if (services == null) throw new ArgumentNullException(nameof(services));

            // 即使未使用 AutoSystemInstaller，也确保 ProjectileTickSystem 已安装。
            systems.Add(new ProjectileTickSystem(contexts, services));
        }
    }
}
