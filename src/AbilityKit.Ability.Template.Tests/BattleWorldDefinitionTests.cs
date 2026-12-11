using AbilityKit.Ability.Template;
using Xunit;

namespace AbilityKit.Ability.Template.Tests;

public sealed class BattleWorldDefinitionTests
{
    [Fact]
    public void ReusingDefinitionCopiesContentAndKeepsStatePerWorld()
    {
        var skills = new[] { new DirectHitSkill(8, range: 4, cooldownTicks: 2, damage: 12) };
        var definition = new BattleWorldDefinition(ticksPerSecond: 10, directHitSkills: skills);
        skills[0] = new DirectHitSkill(9, range: 4, cooldownTicks: 0, damage: 8);
        using var first = definition.CreateWorld();
        using var second = definition.CreateWorld();
        var firstCaster = SpawnCaster(first);
        var secondCaster = SpawnCaster(second);
        var firstTarget = SpawnTarget(first, armor: 2);
        var secondTarget = SpawnTarget(second, armor: 4);

        Assert.Equal(CastResult.Accepted, first.TryCastDirectHit(firstCaster, 8, firstTarget));
        Assert.Equal(CastResult.CoolingDown, first.TryCastDirectHit(firstCaster, 8, firstTarget));
        Assert.Equal(CastResult.Accepted, second.TryCastDirectHit(secondCaster, 8, secondTarget));
        first.Step();
        Assert.Equal(10, first.GetHit(0).Damage);
        Assert.Equal(0, second.Tick);
        Assert.Equal(0, second.HitCount);
        Assert.True(second.TryGetActor(secondTarget, out var untouched));
        Assert.Equal(20, untouched.Health);

        second.Step();
        Assert.Equal(8, second.GetHit(0).Damage);
    }

    [Fact]
    public void InvalidSkillAreaReferenceFailsBeforeCreatingAWorld()
    {
        var skill = new ProjectileSkill(7, speed: 8, lifetimeTicks: 5, cooldownTicks: 0, damage: 5, onHitAreaId: 3);
        Assert.Throws<ArgumentException>(() => new BattleWorldDefinition(10, projectileSkills: new[] { skill }));
    }

    private static uint SpawnCaster(BattleWorld world) => world.SpawnActor(1, new BattlePoint(0, 0), .5f, 20, new[] { 8 });

    private static uint SpawnTarget(BattleWorld world, int armor) =>
        world.SpawnActor(2, new BattlePoint(4, 0), .5f, 20, Array.Empty<int>(), armor);
}
