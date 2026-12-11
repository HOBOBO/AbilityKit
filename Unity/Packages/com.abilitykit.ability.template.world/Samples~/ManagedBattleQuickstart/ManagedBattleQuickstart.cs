#nullable enable
using System;
using AbilityKit.Ability.Template;
using AbilityKit.Ability.Template.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Management;

namespace AbilityKit.Samples.Template.World
{
    internal static class ManagedBattleQuickstart
    {
        private const int Strike = 1;
        private const string WorldType = "managed-battle-quickstart";

        internal static void Run(Action<string> writeLine)
        {
            var definition = new BattleWorldDefinition(ticksPerSecond: 20,
                directHitSkills: new[] { new DirectHitSkill(Strike, range: 4, cooldownTicks: 0, damage: 25) });
            var setup = new BattleWorldSetup(definition, (battle, services) =>
            {
                var roster = services.Resolve<Roster>();
                roster.Caster = battle.SpawnActor(1, default, .5f, 100, new[] { Strike });
                roster.Target = battle.SpawnActor(2, new BattlePoint(4, 0), .5f, 100, Array.Empty<int>());
            });
            var registry = new WorldTypeRegistry().RegisterBattleTemplate(WorldType);
            var manager = new WorldManager(new RegistryWorldFactory(registry));
            try
            {
                var red = Create(manager, setup, "red", permit: true);
                var blue = Create(manager, setup, "blue", permit: false);
                var redRoster = red.Services.Resolve<Roster>();
                var blueRoster = blue.Services.Resolve<Roster>();
                Require(!ReferenceEquals(redRoster, blueRoster) && redRoster.Caster == blueRoster.Caster &&
                    redRoster.Target == blueRoster.Target, "角色编号应随世界复用，服务实例应按局隔离。");
                Require(ReferenceEquals(definition, blue.Services.Resolve<BattleWorldDefinition>()), "两局应共享同一份定义。");
                Require(red.Battle.TryCastDirectHit(redRoster.Caster, Strike, redRoster.Target) == CastResult.Accepted &&
                    blue.Battle.TryCastDirectHit(blueRoster.Caster, Strike, blueRoster.Target) == CastResult.InvalidTarget,
                    "两局应独立使用各自的筛选策略。");
                manager.Tick(setup.FixedDeltaTime);
                Require(red.Battle.Tick == 1 && blue.Battle.Tick == 1 && Health(red, redRoster) == 75 && Health(blue, blueRoster) == 100,
                    "只应对允许命中的对局结算伤害。");
                writeLine("ManagedBattleQuickstart tick=1 redHealth=75 blueHealth=100");

                var redFilter = (MatchFilter)red.Services.Resolve<IBattleTargetFilter>();
                var blueFilter = (MatchFilter)blue.Services.Resolve<IBattleTargetFilter>();
                Require(manager.Destroy(red.Id) && !manager.TryGet(red.Id, out _) && redFilter.Disposed && !blueFilter.Disposed,
                    "销毁 red 不应释放 blue 的服务。");
                manager.Tick(setup.FixedDeltaTime);
                Require(blue.Battle.Tick == 2 && Health(blue, blueRoster) == 100, "blue 应继续运行。");
                writeLine("ManagedBattleQuickstart tick=2 redDisposed=true blueHealth=100");

                manager.DisposeAll();
                Require(blueFilter.Disposed && manager.Worlds.Count == 0, "批量关闭应释放剩余世界及服务。");
                writeLine("ManagedBattleQuickstart closed=true worlds=0");
            }
            finally { manager.DisposeAll(); }
        }

        private static ManagedBattleWorld Create(WorldManager manager, BattleWorldSetup setup, string id, bool permit)
        {
            var options = setup.CreateOptions(new WorldId(id), WorldType);
            options.ServiceBuilder.Register<Roster>(WorldLifetime.Scoped, _ => new Roster());
            options.ServiceBuilder.Register<IBattleTargetFilter>(WorldLifetime.Scoped, _ => new MatchFilter(permit));
            return (ManagedBattleWorld)manager.Create(options);
        }

        private static int Health(ManagedBattleWorld world, Roster roster) =>
            world.Battle.TryGetActor(roster.Target, out var actor) ? actor.Health : throw new InvalidOperationException("Missing target.");

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private sealed class Roster
        {
            internal uint Caster, Target;
        }

        private sealed class MatchFilter : IBattleTargetFilter, IDisposable
        {
            private readonly bool _permit;
            internal MatchFilter(bool permit) => _permit = permit;
            internal bool Disposed { get; private set; }
            public bool CanHit(uint sourceId, int sourceTeam, int skillId, in BattleActorState candidate) => _permit;
            public void Dispose() => Disposed = true;
        }
    }
}
