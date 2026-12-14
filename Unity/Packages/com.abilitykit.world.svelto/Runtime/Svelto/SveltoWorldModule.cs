using System;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using Svelto.ECS;
using Svelto.ECS.Schedulers;

namespace AbilityKit.World.Svelto
{
    /// <summary>
    /// 为世界容器补齐 Svelto 单例及非拥有访问入口，不创建世界或推进实体提交。
    /// </summary>
    public sealed class SveltoWorldModule : IWorldModule, IWorldModuleInfo
    {
        /// <summary>
        /// 用于模块排序规划时识别重复配置的稳定标识。
        /// </summary>
        public string Id => "abilitykit.world.svelto";
        /// <summary>
        /// 未受依赖约束时的排序值，使本模块早于默认顺序的模块配置。
        /// </summary>
        public int Order => -1000;
        /// <summary>
        /// 不声明必须先配置的其他模块。
        /// </summary>
        public Type[] DependsOn => Array.Empty<Type>();
        /// <summary>
        /// 不声明与本模块互斥的其他模块。
        /// </summary>
        public Type[] ConflictsWith => Array.Empty<Type>();

        /// <summary>
        /// 保留各服务键的已有注册；缺少时加入由容器持有的上下文，及不单独管理生命周期的访问入口。
        /// </summary>
        public void Configure(WorldContainerBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));

            builder.TryRegister<SveltoWorldContext>(WorldLifetime.Singleton, _ => new SveltoWorldContext());
            builder.TryRegisterAlias(typeof(ISveltoWorldContext), typeof(SveltoWorldContext), WorldLifetime.Singleton);
            builder.TryRegisterNonOwning<EnginesRoot>(WorldLifetime.Singleton, r => r.Resolve<SveltoWorldContext>().EnginesRoot);
            builder.TryRegisterNonOwning<EntitiesSubmissionScheduler>(WorldLifetime.Singleton, r => r.Resolve<SveltoWorldContext>().Scheduler);
            builder.TryRegisterNonOwning<EntitiesDB>(WorldLifetime.Singleton, r => r.Resolve<SveltoWorldContext>().EntitiesDB);
            builder.TryRegisterNonOwning<IEntityFactory>(WorldLifetime.Singleton, r => r.Resolve<SveltoWorldContext>().EntityFactory);
            builder.TryRegisterNonOwning<IEntityFunctions>(WorldLifetime.Singleton, r => r.Resolve<SveltoWorldContext>().EntityFunctions);
        }
    }
}
