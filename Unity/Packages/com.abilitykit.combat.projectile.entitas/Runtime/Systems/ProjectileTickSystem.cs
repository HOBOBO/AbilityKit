using System;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Services;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 将 Entitas 的执行阶段接到核心包的投射物帧驱动端口，不查询或更新投射物实体组件。
    /// </summary>
    [WorldSystem(WorldSystemOrder.CoreBase + 2000 + WorldSystemOrder.Normal, Phase = WorldSystemPhase.Execute)]
    public sealed class ProjectileTickSystem : WorldSystemBase
    {
        private readonly IProjectileFrameDriver _projectiles;
        private readonly IWorldClock _clock;
        private readonly IFrameTime _frameTime;
        private int _fallbackFrame;

        /// <summary>
        /// 从当前世界解析帧驱动和时钟；优先解析专用驱动端口，未注册时使用聚合服务接口。
        /// </summary>
        public ProjectileTickSystem(global::Entitas.IContexts contexts, IWorldResolver services)
            : base(contexts, services)
        {
            _projectiles = services.TryResolve<IProjectileFrameDriver>(out var driver)
                ? driver
                : services.Resolve<IProjectileService>();
            _clock = services.Resolve<IWorldClock>();
            services.TryResolve<IFrameTime>(out _frameTime);
        }

        /// <summary>
        /// 在当前执行阶段推进一次投射物服务；优先使用世界帧时间，未提供时将本地递增帧号与世界时钟步长配对。
        /// </summary>
        protected override void OnExecute()
        {
            if (_projectiles == null) return;
            if (_clock == null) return;

            if (_frameTime != null)
            {
                _projectiles.Tick(_frameTime.Frame.Value, _frameTime.DeltaTime);
                return;
            }

            _fallbackFrame++;
            _projectiles.Tick(_fallbackFrame, _clock.DeltaTime);
        }
    }
}
