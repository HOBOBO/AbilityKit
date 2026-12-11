using AbilityKit.Ability.Template;
using Xunit;

namespace AbilityKit.Ability.Template.Tests;

public sealed class BattleResourceAndHealingTests
{
    [Fact]
    public void AllDeliveriesSpendFromOneBalanceAtAcceptance()
    {
        using var world = Definition().CreateWorld();
        var caster = Spawn(world, 1, 0, 10, 6, 7, 8, 9);
        var enemy = Spawn(world, 2, 4, 30, 0);

        Assert.Equal(CastResult.InvalidAim, world.TryCast(caster, 7, new BattlePoint(0, 0)));
        Assert.Equal(CastResult.InvalidTarget, world.TryCastDirectHit(caster, 8, caster));
        Assert.Equal(CastResult.InvalidTarget, world.TryCastDirectHeal(caster, 9, enemy));
        AssertResource(world, caster, 6);
        Assert.Equal(CastResult.Accepted, world.TryCast(caster, 7, new BattlePoint(1, 0)));
        AssertResource(world, caster, 4);
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(caster, 8, enemy));
        AssertResource(world, caster, 1);
        Assert.Equal(CastResult.CoolingDown, world.TryCastDirectHit(caster, 8, enemy));
        AssertResource(world, caster, 1);
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHeal(caster, 9, caster));
        AssertResource(world, caster, 0);
        Assert.Equal(CastResult.InsufficientResource, world.TryCast(caster, 7, new BattlePoint(1, 0)));
        Assert.Equal(0, world.HealCount);
        Assert.Equal(0, world.HitCount);
        world.Step();
        Assert.Equal(2, world.HitCount);
        Assert.Equal(0, world.HealCount);
        AssertResource(world, caster, 0);
    }

    [Fact]
    public void InsufficientResourceDoesNotStartDirectHitOrHealCooldown()
    {
        using var world = Definition(healCost: 2).CreateWorld();
        var caster = Spawn(world, 1, 0, 10, 1, 8, 9);
        var enemy = Spawn(world, 2, 4, 30, 0);
        for (var request = 0; request < 2; request++)
        {
            Assert.Equal(CastResult.InsufficientResource, world.TryCastDirectHit(caster, 8, enemy));
            Assert.Equal(CastResult.InsufficientResource, world.TryCastDirectHeal(caster, 9, caster));
        }
        AssertResource(world, caster, 1);
        world.Step();
        Assert.Equal(0, world.HitCount);
        Assert.Equal(0, world.HealCount);
    }

    [Fact]
    public void HealUsesInclusiveRangeCapsAtMaximumAndReportsOnlyEffectiveAmount()
    {
        using var world = Definition(healAmount: int.MaxValue).CreateWorld();
        var healer = Spawn(world, 1, 0, 10, 3, 9, 10);
        var outside = Spawn(world, 1, 4.1f, 10, 0);
        var ally = world.SpawnActor(1, new BattlePoint(4, 0), .5f, new BattleActorVitals(int.MaxValue, 20), Array.Empty<int>());
        Assert.Equal(CastResult.TargetOutOfRange, world.TryCastDirectHeal(healer, 9, outside));
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHeal(healer, 9, ally));
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHeal(healer, 10, ally));
        Assert.Equal(20, ReadActor(world, ally).Health);
        world.Step();
        Assert.Equal(1, world.HealCount);
        var heal = world.GetHeal(0);
        Assert.Equal((healer, ally, 9, int.MaxValue - 20, int.MaxValue),
            (heal.SourceId, heal.TargetId, heal.SkillId, heal.Amount, heal.HealthAfter));
        Assert.Equal(int.MaxValue, ReadActor(world, ally).MaxHealth);
        Assert.Equal(int.MaxValue, ReadActor(world, ally).Health);
        AssertResource(world, healer, 1);
        world.Step();
        Assert.Equal(0, world.HealCount);
    }

    [Fact]
    public void HealingCannotReviveAUnitKilledEarlierInTheStep()
    {
        using var world = Definition().CreateWorld();
        var ally = Spawn(world, 1, 4, 5, 3);
        var healer = Spawn(world, 1, 0, 10, 1, 9);
        var enemy = Spawn(world, 2, 5, 30, 3, 8);
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHeal(healer, 9, ally));
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(enemy, 8, ally));
        world.Step();
        Assert.Equal(1, world.HitCount);
        Assert.Equal(0, world.HealCount);
        Assert.Equal(0, ReadActor(world, ally).Health);
        Assert.False(world.TryGetActorCastResource(ally, out var deadBalance));
        Assert.Equal(0, deadBalance);
        AssertResource(world, healer, 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AcceptedHealSkipsRemovedTargetButSurvivesSourceRemoval(bool removeTarget)
    {
        using var world = Definition().CreateWorld();
        var healer = Spawn(world, 1, 0, 10, 2, 9);
        var ally = world.SpawnActor(1, new BattlePoint(4, 0), .5f, new BattleActorVitals(20, 5), Array.Empty<int>());
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHeal(healer, 9, ally));
        Assert.True(world.RemoveActor(removeTarget ? ally : healer));
        world.Step();
        Assert.Equal(removeTarget ? 0 : 1, world.HealCount);
        if (removeTarget) AssertResource(world, healer, 1);
        else Assert.Equal(9, ReadActor(world, ally).Health);
    }

    [Fact]
    public void RejectsInvalidVitalsAndHealingDefinitions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BattleActorVitals(10, 11));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BattleActorVitals(10, 10, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DirectHealSkill(8, 4, 0, 4, -1));
        Assert.Throws<ArgumentException>(() => new BattleWorldDefinition(10, directHealSkills: new[] { default(DirectHealSkill) }));
        Assert.Throws<ArgumentException>(() => new BattleWorldDefinition(10,
            directHitSkills: new[] { new DirectHitSkill(8, 4, 0, 5) }, directHealSkills: new[] { new DirectHealSkill(8, 4, 0, 4) }));
    }

    private static BattleWorldDefinition Definition(int healCost = 1, int healAmount = 4) => new(10,
        projectileSkills: new[] { new ProjectileSkill(7, 80, 5, 0, 5, onHitAreaId: 0, resourceCost: 2) },
        directHitSkills: new[] { new DirectHitSkill(8, 4, 2, 5, resourceCost: 3) },
        directHealSkills: new[] { new DirectHealSkill(9, 4, 2, healAmount, healCost), new DirectHealSkill(10, 4, 0, 4, 1) });

    private static uint Spawn(BattleWorld world, int team, float position, int health, int resource, params int[] skills) =>
        world.SpawnActor(team, new BattlePoint(position, 0), .5f, new BattleActorVitals(health, health, resource), skills);

    private static void AssertResource(BattleWorld world, uint id, int expected)
    {
        Assert.True(world.TryGetActorCastResource(id, out var balance));
        Assert.Equal(expected, balance);
    }

    private static BattleActorState ReadActor(BattleWorld world, uint id)
    {
        Assert.True(world.TryGetActor(id, out var state));
        return state;
    }
}
