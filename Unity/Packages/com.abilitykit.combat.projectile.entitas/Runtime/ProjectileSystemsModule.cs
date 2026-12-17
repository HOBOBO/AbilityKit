using System;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.DI;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 将投射物服务和显式帧驱动接入 Entitas 宿主，不持有弹体或区域状态。
    /// </summary>
    public sealed class ProjectileSystemsModule : IWorldModule, IEntitasSystemsInstaller
    {
        /// <summary>
        /// 注册核心投射物服务及其职责端口；系统由安装阶段加入。
        /// </summary>
        public void Configure(WorldContainerBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            builder.AddModule(new ProjectileWorldModule());
        }

        /// <summary>
        /// 将投射物步进系统加入指定执行树。宿主不得再通过自动发现或手工装配安装同一驱动。
        /// </summary>
        public void Install(global::Entitas.IContexts contexts, global::Entitas.Systems systems, IWorldResolver services)
        {
            if (contexts == null) throw new ArgumentNullException(nameof(contexts));
            if (systems == null) throw new ArgumentNullException(nameof(systems));
            if (services == null) throw new ArgumentNullException(nameof(services));

            systems.Add(new ProjectileTickSystem(contexts, services));
        }
    }
}
