using AbilityKit.Ability.Template;
using Xunit;

namespace AbilityKit.Ability.Template.Tests;

public sealed class BattleAttributeTests
{
    [Fact]
    public void DamageUsesArmorBeforePulseAndAfterExpiryOnThoseSameTicks()
    {
        using var world = CreateWorld(lifetime: 2, duration: 2);
        var caster = SpawnCaster(world);
        var target = SpawnTarget(world);

        Assert.Equal(15, Hit(world, caster, 7));
        Assert.Equal(15, Hit(world, caster, 8));
        AssertArmor(world, target, 4f);
        Assert.Equal(21, Hit(world, caster, 8));
        AssertArmor(world, target, 4f);
        Assert.True(world.TryGetBuff(target, 12, caster, out var expiry));
        Assert.Equal(5L, expiry);
        Assert.Equal(21, Hit(world, caster, 8));
        Assert.Equal(15, Hit(world, caster, 8));
        AssertArmor(world, target, 10f);
        Assert.False(world.TryGetBuff(target, 12, caster, out _));
    }

    [Fact]
    public void SourcesStackAndExpireIndependentlyEvenAfterSourceLeaves()
    {
        using var world = CreateWorld(lifetime: 1, duration: 3);
        var first = SpawnCaster(world);
        var second = SpawnCaster(world);
        var target = SpawnTarget(world, armor: 15);
        Assert.Equal(10, Hit(world, first, 7));
        Assert.Equal(10, Hit(world, second, 7));
        Assert.True(world.RemoveActor(first));
        AssertArmor(world, target, 9f);
        Assert.Equal(16, Hit(world, second, 8));
        AssertArmor(world, target, 3f);
        Assert.Equal(22, Hit(world, second, 8));
        Assert.Equal(16, Hit(world, second, 8));
        Assert.False(world.TryGetBuff(target, 12, first, out _));
        Assert.True(world.TryGetBuff(target, 12, second, out _));
        Assert.Equal(10, Hit(world, second, 8));
        AssertArmor(world, target, 15f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeathOrRemovalCleansUpActiveArmorBuff(bool remove)
    {
        using var world = CreateWorld(lifetime: 1, duration: 5);
        var caster = SpawnCaster(world);
        var target = SpawnTarget(world, health: 20);
        Assert.Equal(15, Hit(world, caster, 7));
        world.Step();
        Assert.True(world.TryGetBuff(target, 12, caster, out _));
        if (remove) Assert.True(world.RemoveActor(target));
        else Assert.Equal(5, Hit(world, caster, 8));

        Assert.False(world.TryGetActorArmor(target, out var armor));
        Assert.Equal(0f, armor);
        Assert.False(world.TryGetBuff(target, 12, caster, out _));
        world.Step();
        var newcomer = SpawnTarget(world);
        AssertArmor(world, newcomer, 10f);
    }

    [Theory]
    [InlineData(0, 25)]
    [InlineData(2, 25)]
    [InlineData(int.MaxValue, 1)]
    public void EffectiveArmorIsNonnegativeAndALiveHitDoesAtLeastOneDamage(int armor, int damage)
    {
        using var world = CreateWorld(lifetime: 1, duration: 3);
        var caster = SpawnCaster(world);
        var target = SpawnTarget(world, armor);
        Hit(world, caster, 7);
        world.Step();
        AssertArmor(world, target, Math.Max(0f, (float)armor - 6f));
        Assert.Equal(damage, Hit(world, caster, 8));
    }

    [Fact]
    public void RejectsDuplicateOrDefaultBuffDefinitions()
    {
        var buff = new BattleBuffDefinition(12, -6);
        Assert.Throws<ArgumentException>(() => new BattleEffectCatalog(Array.Empty<BattleAreaDefinition>(), null, new[] { buff, buff }));
        Assert.Throws<ArgumentException>(() => new BattleEffectCatalog(Array.Empty<BattleAreaDefinition>(), null, new BattleBuffDefinition[1]));
    }

    private static BattleWorld CreateWorld(int lifetime, int duration) => new(10, new[]
    {
        new ProjectileSkill(7, 80, 5, 0, 25, onHitAreaId: 9),
        new ProjectileSkill(8, 80, 5, 0, 25)
    }, null, new BattleEffectCatalog(new[]
    {
        new BattleAreaDefinition(9, 1, lifetime, 1, 12, duration)
    }, null, new[] { new BattleBuffDefinition(12, -6) }));

    private static uint SpawnCaster(BattleWorld world) => world.SpawnActor(1, new BattlePoint(0, 0), 0.5f, 100, new[] { 7, 8 });

    private static uint SpawnTarget(BattleWorld world, int armor = 10, int health = 200) =>
        world.SpawnActor(2, new BattlePoint(4, 0), 0.5f, health, Array.Empty<int>(), armor);

    private static int Hit(BattleWorld world, uint caster, int skill)
    {
        Assert.Equal(CastResult.Accepted, world.TryCast(caster, skill, new BattlePoint(1, 0)));
        world.Step();
        Assert.Equal(1, world.HitCount);
        return world.GetHit(0).Damage;
    }

    private static void AssertArmor(BattleWorld world, uint target, float expected)
    {
        Assert.True(world.TryGetActorArmor(target, out var armor));
        Assert.Equal(expected, armor);
    }
}
