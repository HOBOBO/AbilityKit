using AbilityKit.Ability.Template;
using Xunit;

namespace AbilityKit.Ability.Template.Tests;

public sealed class BattleDirectHitTests
{
    [Fact]
    public void ChecksTargetAndInclusiveCenterRangeWithoutConsumingCooldownOnRejection()
    {
        using var world = CreateWorld();
        var caster = Spawn(world, 1, 0, 20, 7, 8);
        var ally = Spawn(world, 1, 1, 20);
        var blocker = Spawn(world, 2, 2, 20);
        var onBoundary = Spawn(world, 2, 5, 20);
        var outside = Spawn(world, 2, 5.1f, 20);

        Assert.Equal(CastResult.CasterUnavailable, world.TryCastDirectHit(0, 8, onBoundary));
        Assert.Equal(CastResult.SkillUnavailable, world.TryCastDirectHit(caster, 7, onBoundary));
        Assert.Equal(CastResult.SkillUnavailable, world.TryCast(caster, 8, new BattlePoint(1, 0)));
        Assert.Equal(CastResult.InvalidTarget, world.TryCastDirectHit(caster, 8, caster));
        Assert.Equal(CastResult.InvalidTarget, world.TryCastDirectHit(caster, 8, 0));
        Assert.Equal(CastResult.InvalidTarget, world.TryCastDirectHit(caster, 8, ally));
        Assert.Equal(CastResult.TargetOutOfRange, world.TryCastDirectHit(caster, 8, outside));
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(caster, 8, onBoundary));
        Assert.Equal(CastResult.CoolingDown, world.TryCastDirectHit(caster, 8, onBoundary));
        Assert.Equal(0, world.ProjectileCount);
        Assert.Equal(0, world.HitCount);
        Assert.True(world.TryGetActor(onBoundary, out var unchanged));
        Assert.Equal(20, unchanged.Health);

        world.Step();
        Assert.Equal((onBoundary, 5), (world.GetHit(0).TargetId, world.GetHit(0).Damage));
        Assert.True(world.TryGetActor(blocker, out var stillAlive));
        Assert.Equal(20, stillAlive.Health);
        Assert.Equal(CastResult.CoolingDown, world.TryCastDirectHit(caster, 8, onBoundary));
        world.Step();
        Assert.Equal(0, world.HitCount);
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(caster, 8, onBoundary));
    }

    [Fact]
    public void ProjectileCommitsBeforeDirectHitsWhichKeepAcceptanceOrderAndSkipDeadTarget()
    {
        using var world = CreateWorld();
        var caster = Spawn(world, 1, 0, 20, 7, 8, 9);
        var target = Spawn(world, 2, 4, 12);
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(caster, 9, target));
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(caster, 8, target));
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(caster, 9, target));
        Assert.Equal(CastResult.Accepted, world.TryCast(caster, 7, new BattlePoint(1, 0)));

        world.Step();
        Assert.Equal(3, world.HitCount);
        Assert.Equal((7, 5, 7), (world.GetHit(0).SkillId, world.GetHit(0).Damage, world.GetHit(0).RemainingHealth));
        Assert.Equal((9, 5, 2), (world.GetHit(1).SkillId, world.GetHit(1).Damage, world.GetHit(1).RemainingHealth));
        Assert.Equal((8, 2, 0), (world.GetHit(2).SkillId, world.GetHit(2).Damage, world.GetHit(2).RemainingHealth));
        Assert.Equal(0, world.ProjectileCount);
        Assert.Equal(0, world.AreaCount);
        Assert.Equal(CastResult.InvalidTarget, world.TryCastDirectHit(caster, 9, target));
    }

    [Fact]
    public void RemovedTargetDoesNotRetargetOrRefundAcceptedCast()
    {
        using var world = CreateWorld();
        var caster = Spawn(world, 1, 0, 20, 8);
        var target = Spawn(world, 2, 4, 20);
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(caster, 8, target));
        Assert.True(world.RemoveActor(target));
        var replacement = Spawn(world, 2, 4, 20);
        world.Step();
        Assert.Equal(0, world.HitCount);
        Assert.Equal(CastResult.CoolingDown, world.TryCastDirectHit(caster, 8, replacement));
    }

    [Fact]
    public void AcceptedDirectHitSurvivesSourceRemoval()
    {
        using var world = CreateWorld();
        var caster = Spawn(world, 1, 0, 20, 8);
        var target = Spawn(world, 2, 4, 20);
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(caster, 8, target));
        Assert.True(world.RemoveActor(caster));
        world.Step();
        Assert.Equal(1, world.HitCount);
        Assert.Equal((caster, target), (world.GetHit(0).SourceId, world.GetHit(0).TargetId));
    }

    [Fact]
    public void ProjectileAndDirectHitShareCurrentArmorAndExpiryTiming()
    {
        var effects = new BattleEffectCatalog(new[] { new BattleAreaDefinition(3, 1, 1, 1, 12, 2) },
            null, new[] { new BattleBuffDefinition(12, -6) });
        using var world = new BattleWorld(10,
            new[] { new ProjectileSkill(7, 80, 5, 0, 25, 3), new ProjectileSkill(10, 80, 5, 0, 25) },
            null, effects, new[] { new DirectHitSkill(8, 5, 0, 25) });
        var caster = Spawn(world, 1, 0, 100, 7, 8, 10);
        var target = world.SpawnActor(2, new BattlePoint(4, 0), .5f, 200, Array.Empty<int>(), armor: 10);
        for (var step = 1; step <= 4; step++)
        {
            Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(caster, 8, target));
            Assert.Equal(CastResult.Accepted, world.TryCast(caster, step == 1 ? 7 : 10, new BattlePoint(1, 0)));
            world.Step();
            Assert.Equal(2, world.HitCount);
            var expectedDamage = step == 3 ? 21 : 15;
            Assert.Equal(expectedDamage, world.GetHit(0).Damage);
            Assert.Equal(expectedDamage, world.GetHit(1).Damage);
            Assert.Equal(target, world.GetHit(1).TargetId);
        }
    }

    [Fact]
    public void DirectFilterReplacesTeamRuleAndCannotReenterWorld()
    {
        var filter = new TargetFilter();
        using var world = CreateWorld(filter);
        var caster = Spawn(world, 1, 0, 20, 8);
        var ally = Spawn(world, 1, 4, 20);
        filter.Test = () => world.RemoveActor(ally);
        Assert.Throws<InvalidOperationException>(() => world.TryCastDirectHit(caster, 8, ally));
        filter.Test = () => false;
        Assert.Equal(CastResult.InvalidTarget, world.TryCastDirectHit(caster, 8, ally));
        filter.Test = () => true;
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(caster, 8, ally));
        filter.Test = () => throw new InvalidOperationException("直击提交时不应重复筛选目标。");
        world.Step();
        Assert.Equal(ally, world.GetHit(0).TargetId);
    }

    [Fact]
    public void RejectsInvalidAndDuplicateSkillDefinitionsAcrossDeliveryTypes()
    {
        var projectile = new ProjectileSkill(7, 80, 5, 0, 5);
        var direct = new DirectHitSkill(8, 5, 0, 5);
        Assert.Throws<ArgumentException>(() => new DirectHitSkill(8, float.NaN, 0, 5));
        Assert.Throws<ArgumentException>(() => new BattleWorld(10, new[] { projectile }, null, null, new[] { default(DirectHitSkill) }));
        Assert.Throws<ArgumentException>(() => new BattleWorld(10, new[] { projectile }, null, null, new[] { direct, direct }));
        Assert.Throws<ArgumentException>(() => new BattleWorld(10, new[] { projectile }, null, null, new[] { new DirectHitSkill(7, 5, 0, 5) }));
    }

    private static BattleWorld CreateWorld(IBattleTargetFilter? filter = null) => new(10,
        new[] { new ProjectileSkill(7, 80, 5, 0, 5) }, filter, null,
        new[] { new DirectHitSkill(8, 5, 2, 5), new DirectHitSkill(9, 5, 0, 5) });

    private static uint Spawn(BattleWorld world, int team, float position, int health, params int[] skills) =>
        world.SpawnActor(team, new BattlePoint(position, 0), .5f, health, skills);

    private sealed class TargetFilter : IBattleTargetFilter
    {
        public Func<bool> Test { get; set; } = () => false;

        public bool CanHit(uint sourceId, int sourceTeam, int skillId, in BattleActorState candidate) => Test();
    }
}
