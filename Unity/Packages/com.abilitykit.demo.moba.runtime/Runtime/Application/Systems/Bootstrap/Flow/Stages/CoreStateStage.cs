using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Demo.Moba.Rollback;

namespace AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages
{
    /// <summary>
    /// CoreState 阶段。
    /// 注册核心状态服务和基础服务。
    /// </summary>
    [MobaBootstrapStage]
    public sealed class CoreStateStage : MobaBootstrapStageBase
    {
        public override string Name => MobaBootstrapStageNames.CoreState;

        /// <summary>
        /// 每个世界独立注册基础服务与可回滚随机源，不清除其他世界可复用的特性扫描计划。
        /// </summary>
        protected internal override void Configure(WorldContainerBuilder builder)
        {
            builder.AddModule(new DefaultWorldServicesModule());
            builder.Register<IWorldRandom>(WorldLifetime.Scoped, _ => new RollbackWorldRandom());
        }
    }
}
