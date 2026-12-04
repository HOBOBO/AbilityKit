using System.Collections.Generic;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Scenario;

namespace AbilityKit.Game.Battle.Testing
{
    /// <summary>
    /// 在角色引导完成、首帧及首个检查点之前执行场景布置。
    /// 仅由拥有模拟的测试宿主显式安装，状态同步客户端不得自行应用。
    /// </summary>
    public sealed class MobaScenarioSetupModule : IWorldModule, IEntitasSystemsInstaller, IWorldModuleInfo
    {
        private readonly TestScenario _scenario;
        private readonly IReadOnlyDictionary<string, PlayerId> _players;

        /// <summary>
        /// 绑定本次世界的场景及角色玩家身份，不使用静态待执行状态。
        /// </summary>
        public MobaScenarioSetupModule(TestScenario scenario, IReadOnlyDictionary<string, PlayerId> players)
        {
            _scenario = scenario;
            _players = players;
        }

        /// <inheritdoc />
        public void Configure(WorldContainerBuilder builder) { }

        /// <inheritdoc />
        public string Id => typeof(MobaScenarioSetupModule).FullName;
        /// <inheritdoc />
        public int Order => 0;
        /// <inheritdoc />
        public System.Type[] DependsOn => new[] { typeof(AbilityKit.Demo.Moba.Systems.MobaWorldBootstrapModule) };
        /// <inheritdoc />
        public System.Type[] ConflictsWith => System.Array.Empty<System.Type>();

        /// <inheritdoc />
        public void Install(Entitas.IContexts contexts, Entitas.Systems systems, IWorldResolver services)
        {
            var map = services.Resolve<MobaPlayerActorMapService>();
            var targets = new Dictionary<string, int>();
            foreach (var pair in _players)
            {
                if (!map.TryGetActorId(pair.Value, out var id))
                    throw new System.InvalidOperationException("Scenario actor is missing: " + pair.Key);
                targets.Add(pair.Key, id);
            }
            MobaBattleScenarioFrameInputs.ApplySetup(_scenario, services.Resolve<MobaActorRegistry>(), targets,
                services.Resolve<MobaConfigDatabase>());
        }
    }
}
