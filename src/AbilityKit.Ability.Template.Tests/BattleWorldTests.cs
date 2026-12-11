using AbilityKit.Ability.Template;
using Xunit;

namespace AbilityKit.Ability.Template.Tests;

public sealed class BattleWorldTests
{
    [Fact]
    public void ConfiguredSkillSweepsPastAllyAndStopsAtFirstEnemy()
    {
        var definition = new[] { new ProjectileSkill(7, speed: 100, lifetimeTicks: 2, cooldownTicks: 2, damage: 8) };
        using var world = new BattleWorld(10, definition);
        definition[0] = new ProjectileSkill(7, 100, 2, 2, 99);
        var equipped = new[] { 7 };
        var caster = world.SpawnActor(1, default, .25f, 20, equipped);
        equipped[0] = 99;
        var ally = world.SpawnActor(1, new BattlePoint(1, 0), .25f, 20, Array.Empty<int>());
        var farther = Enemy(world, 5);
        var near = Enemy(world, 3);

        Assert.Equal(CastResult.Accepted, world.TryCast(caster, 7, new BattlePoint(1, 0)));
        Assert.Equal(1, world.ProjectileCount);
        Assert.Equal(0, world.HitCount);
        world.Step();

        Assert.Equal(1L, world.Tick);
        Assert.Equal(0, world.ProjectileCount);
        Assert.Equal(1, world.HitCount);
        var hit = world.GetHit(0);
        Assert.Equal((caster, near, 7, 8, 12), (hit.SourceId, hit.TargetId, hit.SkillId, hit.Damage, hit.RemainingHealth));
        Assert.Equal(12, Health(world, near));
        Assert.Equal(20, Health(world, ally));
        Assert.Equal(20, Health(world, farther));
        Assert.Equal(CastResult.CoolingDown, world.TryCast(caster, 7, new BattlePoint(1, 0)));
        world.Step();
        Assert.Equal(0, world.HitCount);
        Assert.Equal(CastResult.Accepted, world.TryCast(caster, 7, new BattlePoint(1, 0)));
    }

    [Fact]
    public void SimultaneousImpactsUseStableOrderAndConsumeOverkillWithoutARetarget()
    {
        using var world = NewWorld();
        var caster = Caster(world);
        var victim = Enemy(world, 2, health: 7);
        var tied = Enemy(world, 2);
        var farther = Enemy(world, 4);
        for (var index = 0; index < 3; index++)
            Assert.Equal(CastResult.Accepted, world.TryCast(caster, 7, new BattlePoint(1, 0)));

        world.Step();

        Assert.Equal(0, world.ProjectileCount);
        Assert.Equal(2, world.HitCount);
        Assert.Equal((victim, 5, 2), (world.GetHit(0).TargetId, world.GetHit(0).Damage, world.GetHit(0).RemainingHealth));
        Assert.Equal((victim, 2, 0), (world.GetHit(1).TargetId, world.GetHit(1).Damage, world.GetHit(1).RemainingHealth));
        Assert.Equal(20, Health(world, tied));
        Assert.Equal(20, Health(world, farther));
        Assert.Equal(CastResult.CasterUnavailable, world.TryCast(victim, 7, new BattlePoint(0, 0)));
    }

    [Fact]
    public void PendingProjectileSurvivesSourceRemovalAndExpiresAfterItsLastProbe()
    {
        using var world = new BattleWorld(10, new[] { new ProjectileSkill(7, 10, 2, 0, 5) });
        var caster = Caster(world);
        var victim = Enemy(world, 2);
        var farther = Enemy(world, 3);
        Assert.Equal(CastResult.Accepted, world.TryCast(caster, 7, new BattlePoint(1, 0)));
        Assert.Equal(CastResult.Accepted, world.TryCast(caster, 7, new BattlePoint(-1, 0)));
        Assert.True(world.RemoveActor(caster));
        Assert.False(world.TryGetActor(caster, out _));
        world.Step();
        Assert.Equal(2, world.ProjectileCount);
        world.Step();
        Assert.Equal(0, world.ProjectileCount);
        Assert.Equal(1, world.HitCount);
        Assert.Equal((caster, victim), (world.GetHit(0).SourceId, world.GetHit(0).TargetId));
        Assert.Equal(20, Health(world, farther));
    }

    [Fact]
    public void ExternalAssemblyCanReplaceTargetPolicyWithoutChangingRuntime()
    {
        using var world = NewWorld(new AllyOnly());
        var caster = Caster(world);
        var enemy = Enemy(world, 1);
        var ally = world.SpawnActor(1, new BattlePoint(2, 0), .25f, 20, Array.Empty<int>());
        Assert.Equal(CastResult.Accepted, world.TryCast(caster, 7, new BattlePoint(1, 0)));

        world.Step();

        Assert.Equal(1, world.HitCount);
        Assert.Equal(ally, world.GetHit(0).TargetId);
        Assert.Equal(20, Health(world, enemy));
        Assert.Equal(15, Health(world, ally));
    }

    [Fact]
    public void InvalidContentAndCastAreRejectedWithoutCreatingState()
    {
        var valid = new ProjectileSkill(7, 10, 1, 0, 5);
        Assert.Throws<ArgumentException>(() => new BattleWorld(10, new[] { valid, valid }));
        Assert.Throws<ArgumentException>(() => new BattleWorld(10, new[] { default(ProjectileSkill) }));
        Assert.Throws<ArgumentException>(() => new ProjectileSkill(7, float.NaN, 1, 0, 1));
        using var world = NewWorld();
        Assert.Throws<ArgumentException>(() => world.SpawnActor(1, default, .25f, 20, new[] { 99 }));
        var source = Caster(world);
        Assert.Equal(1u, source);
        Assert.Equal(CastResult.SkillUnavailable, world.TryCast(source, 99, new BattlePoint(1, 0)));
        Assert.Equal(CastResult.InvalidAim, world.TryCast(source, 7, default));
        Assert.Equal(CastResult.InvalidAim, world.TryCast(source, 7, new BattlePoint(1, float.PositiveInfinity)));
        Assert.Equal(0, world.ProjectileCount);
        world.Step();
        Assert.Equal(0, world.HitCount);
    }

    [Fact]
    public void WorldInstancesOwnTheirStateIndependently()
    {
        using var first = NewWorld();
        using var second = NewWorld();
        var caster = Caster(first);
        Assert.Equal(caster, Caster(second));
        var victim = Enemy(first, 2);
        Assert.Equal(victim, Enemy(second, 2));
        Assert.Equal(CastResult.Accepted, first.TryCast(caster, 7, new BattlePoint(1, 0)));
        first.Step();
        Assert.Equal(15, Health(first, victim));
        Assert.Equal(20, Health(second, victim));
        Assert.Equal(0L, second.Tick);
    }

    [Fact]
    public void ReentrantFilterFailsClosed()
    {
        var filter = new ReentrantFilter();
        using var world = NewWorld(filter);
        filter.World = world;
        var source = Caster(world);
        Enemy(world, 2);
        Assert.Equal(CastResult.Accepted, world.TryCast(source, 7, new BattlePoint(1, 0)));
        Assert.Throws<InvalidOperationException>(world.Step);
        Assert.Throws<InvalidOperationException>(() => world.TryGetActor(source, out _));
    }

    private static BattleWorld NewWorld(IBattleTargetFilter? filter = null) =>
        new(10, new[] { new ProjectileSkill(7, 100, 2, 0, 5) }, filter);

    private static uint Caster(BattleWorld world) => world.SpawnActor(1, default, .25f, 20, new[] { 7 });
    private static uint Enemy(BattleWorld world, float position, int health = 20) =>
        world.SpawnActor(2, new BattlePoint(position, 0), .25f, health, Array.Empty<int>());

    private static int Health(BattleWorld world, uint id)
    {
        Assert.True(world.TryGetActor(id, out var state));
        return state.Health;
    }

    private sealed class AllyOnly : IBattleTargetFilter
    {
        public bool CanHit(uint sourceId, int sourceTeam, int skillId, in BattleActorState candidate) => candidate.Team == sourceTeam;
    }

    private sealed class ReentrantFilter : IBattleTargetFilter
    {
        public BattleWorld? World { get; set; }

        public bool CanHit(uint sourceId, int sourceTeam, int skillId, in BattleActorState candidate)
        {
            World!.RemoveActor(candidate.Id);
            return true;
        }
    }
}
