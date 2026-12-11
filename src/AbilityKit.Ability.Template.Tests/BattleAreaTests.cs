using AbilityKit.Ability.Template;
using Xunit;

namespace AbilityKit.Ability.Template.Tests;

public sealed class BattleAreaTests
{
    [Fact]
    public void LaterPulseCanIntroduceAnEarlierExpiry()
    {
        using var world = CreateWithVariableDuration(lifetimeTicks: 2);
        var caster = Caster(world);
        var existing = Actor(world, 2, 3, 0, health: 100);
        Cast(world, caster);
        world.Step();
        world.Step();
        Assert.Equal(9L, Expiry(world, existing, caster));

        var newcomer = Actor(world, 2, 3, 1);
        world.Step();
        Assert.Equal(4L, Expiry(world, newcomer, caster));
        Assert.Equal(9L, Expiry(world, existing, caster));

        world.Step();
        Assert.False(world.TryGetBuff(newcomer, 12, caster, out _));
        Assert.Equal(9L, Expiry(world, existing, caster));
    }

    [Fact]
    public void RemovingEarliestTargetKeepsOtherBuffsUntilTheirOwnExpiry()
    {
        using var world = CreateWithVariableDuration(lifetimeTicks: 1);
        var caster = Caster(world);
        var survivor = Actor(world, 2, 3, 0, health: 100);
        var earliest = Actor(world, 2, 3, 1);
        Cast(world, caster);
        world.Step();
        world.Step();
        Assert.Equal(4L, Expiry(world, earliest, caster));
        Assert.True(world.RemoveActor(earliest));
        Assert.False(world.TryGetBuff(earliest, 12, caster, out _));

        while (world.Tick < 8)
        {
            world.Step();
            Assert.Equal(9L, Expiry(world, survivor, caster));
        }

        world.Step();
        Assert.False(world.TryGetBuff(survivor, 12, caster, out _));
    }

    [Fact]
    public void PulseCanReapplyBuffOnItsExpiryTick()
    {
        using var world = Create(new BattleAreaDefinition(9, 2, 2, 1, 12, 1));
        var caster = Caster(world);
        var target = Actor(world, 2, 3, 0);
        Cast(world, caster);
        world.Step();
        world.Step();
        Assert.Equal(3L, Expiry(world, target, caster));

        world.Step();
        Assert.Equal(4L, Expiry(world, target, caster));
        world.Step();
        Assert.False(world.TryGetBuff(target, 12, caster, out _));
    }

    [Fact]
    public void ContactSpawnsAreaThenPulsesAtIntervalsAndCleansUpBuff()
    {
        using var world = Create(new BattleAreaDefinition(9, radius: 1, lifetimeTicks: 4, pulseIntervalTicks: 2,
            buffId: 12, buffDurationTicks: 3));
        var caster = Caster(world);
        var victim = Actor(world, 2, 3, 0, radius: .75f);
        var nearContactButNotTargetCenter = Actor(world, 2, 2.25f, .8f);
        var nearTargetCenterButNotContact = Actor(world, 2, 3.9f, 0);
        var ally = Actor(world, 1, 2.25f, .5f);
        Cast(world, caster);
        world.Step();
        Assert.Equal(victim, world.GetHit(0).TargetId);
        Assert.Equal(1, world.AreaCount);
        Assert.False(world.TryGetBuff(victim, 12, caster, out _));

        world.Step();
        Assert.False(world.TryGetBuff(victim, 12, caster, out _));
        world.Step();
        Assert.Equal(6L, Expiry(world, victim, caster));
        Assert.Equal(6L, Expiry(world, nearContactButNotTargetCenter, caster));
        Assert.False(world.TryGetBuff(nearTargetCenterButNotContact, 12, caster, out _));
        Assert.False(world.TryGetBuff(ally, 12, caster, out _));

        world.Step();
        Assert.Equal(6L, Expiry(world, victim, caster));
        world.Step();
        Assert.Equal(0, world.AreaCount);
        Assert.Equal(8L, Expiry(world, victim, caster));
        world.Step();
        world.Step();
        Assert.Equal(8L, Expiry(world, victim, caster));
        world.Step();
        Assert.False(world.TryGetBuff(victim, 12, caster, out var missingExpiry));
        Assert.Equal(0L, missingExpiry);
    }

    [Fact]
    public void LethalImpactCreatesOneAreaButOverkillDoesNotAndNewPulseSkipsDeadActor()
    {
        using var world = Create(new BattleAreaDefinition(9, 2, 1, 1, 12, 3));
        var caster = Caster(world);
        var victim = Actor(world, 2, 3, 0, health: 5);
        var neighbor = Actor(world, 2, 3, 1);
        Cast(world, caster);
        Cast(world, caster);
        world.Step();
        Assert.Equal(1, world.HitCount);
        Assert.Equal(1, world.AreaCount);

        world.Step();
        Assert.Equal(0, world.AreaCount);
        Assert.False(world.TryGetBuff(victim, 12, caster, out _));
        Assert.Equal(5L, Expiry(world, neighbor, caster));
    }

    [Fact]
    public void BuffSourcesAreIndependentAndTargetRemovalCleansUpImmediately()
    {
        using var world = Create(new BattleAreaDefinition(9, 2, 2, 1, 12, 4));
        var first = Caster(world);
        var second = Caster(world, -1);
        var victim = Actor(world, 2, 3, 0);
        Cast(world, first);
        Cast(world, second);
        world.Step();
        Assert.True(world.RemoveActor(first));
        world.Step();
        Assert.Equal(6L, Expiry(world, victim, first));
        Assert.Equal(6L, Expiry(world, victim, second));
        Assert.True(world.RemoveActor(victim));
        Assert.False(world.TryGetBuff(victim, 12, first, out _));
        Assert.False(world.TryGetBuff(victim, 12, second, out _));
        world.Step();
        Assert.Equal(0, world.AreaCount);
        Assert.False(world.TryGetBuff(victim, 12, first, out _));
    }

    [Fact]
    public void TargetDeathClearsExistingBuffAndDoesNotReapplyOnTheSameStep()
    {
        using var world = Create(new BattleAreaDefinition(9, 2, 4, 1, 12, 10));
        var caster = Caster(world);
        var victim = Actor(world, 2, 3, 0, health: 10);
        Cast(world, caster);
        world.Step();
        world.Step();
        Assert.Equal(12L, Expiry(world, victim, caster));
        Cast(world, caster);
        world.Step();
        Assert.Equal(2, world.AreaCount);
        Assert.False(world.TryGetBuff(victim, 12, caster, out _));
    }

    [Fact]
    public void ExternalEffectBindsAtLoadAndCanSkipOrAdjustDurationWithoutWorldAccess()
    {
        var extensions = new Dictionary<int, IBattleAreaPulseEffect> { [30] = new ShorterPulseDoesNotShortenBuff() };
        var catalog = new BattleEffectCatalog(new[] { new BattleAreaDefinition(9, 2, 2, 1, 12, 5, pulseEffectId: 30) }, extensions);
        extensions.Clear();
        using var world = new BattleWorld(10, new[] { Skill() }, null, catalog);
        var caster = Caster(world);
        var victim = Actor(world, 2, 3, 0);
        var skipped = Actor(world, 2, 3, 1, health: 25);
        Cast(world, caster);
        world.Step();
        world.Step();
        Assert.Equal(9L, Expiry(world, victim, caster));
        Assert.False(world.TryGetBuff(skipped, 12, caster, out _));
        world.Step();
        Assert.Equal(9L, Expiry(world, victim, caster));
    }

    [Fact]
    public void UnknownAreaOrPulseEffectFailsBeforeSimulationStarts()
    {
        var known = new BattleAreaDefinition(9, 1, 2, 1, 12, 3);
        Assert.Throws<ArgumentException>(() => new BattleWorld(10, new[] { Skill() }));
        Assert.Throws<ArgumentException>(() => new BattleEffectCatalog(new[] { known, known }));
        Assert.Throws<ArgumentException>(() => new BattleEffectCatalog(new[] { default(BattleAreaDefinition) }));
        Assert.Throws<ArgumentException>(() => new BattleEffectCatalog(new[] { new BattleAreaDefinition(9, 1, 2, 1, 12, 3, 30) }));
        Assert.Throws<ArgumentException>(() => new BattleAreaDefinition(9, 1, 1, 2, 12, 3));
    }

    [Fact]
    public void InvalidExtensionResultFaultsWorld()
    {
        var catalog = new BattleEffectCatalog(new[] { new BattleAreaDefinition(9, 2, 2, 1, 12, 5, 30) },
            new Dictionary<int, IBattleAreaPulseEffect> { [30] = new InvalidEffect() });
        using var world = new BattleWorld(10, new[] { Skill() }, null, catalog);
        var caster = Caster(world);
        Actor(world, 2, 3, 0);
        Cast(world, caster);
        world.Step();
        Assert.Throws<InvalidOperationException>(world.Step);
        Assert.Throws<InvalidOperationException>(world.Step);
    }

    private static ProjectileSkill Skill() => new(7, 100, 2, 0, 5, onHitAreaId: 9);

    private static BattleWorld Create(BattleAreaDefinition area) => new(10, new[] { Skill() }, null, new BattleEffectCatalog(new[] { area }));

    private static BattleWorld CreateWithVariableDuration(int lifetimeTicks) => new(10, new[] { Skill() }, null,
        new BattleEffectCatalog(new[] { new BattleAreaDefinition(9, 2, lifetimeTicks, 1, 12, 7, 30) },
            new Dictionary<int, IBattleAreaPulseEffect> { [30] = new VariableDurationEffect() }));

    private static uint Caster(BattleWorld world, float horizontal = 0) => world.SpawnActor(1, new BattlePoint(horizontal, 0), .25f, 20, new[] { 7 });

    private static uint Actor(BattleWorld world, int team, float horizontal, float vertical, float radius = .25f, int health = 20) =>
        world.SpawnActor(team, new BattlePoint(horizontal, vertical), radius, health, Array.Empty<int>());

    private static void Cast(BattleWorld world, uint source) => Assert.Equal(CastResult.Accepted, world.TryCast(source, 7, new BattlePoint(1, 0)));

    private static long Expiry(BattleWorld world, uint target, uint source)
    {
        Assert.True(world.TryGetBuff(target, 12, source, out var expireAt));
        return expireAt;
    }

    private sealed class ShorterPulseDoesNotShortenBuff : IBattleAreaPulseEffect
    {
        public int ResolveBuffDuration(in AreaPulseContext context) => context.Target.Health >= 25 ? 0 :
            context.Tick == 2 ? context.Area.BuffDurationTicks + 2 : 1;
    }

    private sealed class InvalidEffect : IBattleAreaPulseEffect
    {
        public int ResolveBuffDuration(in AreaPulseContext context) => -1;
    }

    private sealed class VariableDurationEffect : IBattleAreaPulseEffect
    {
        public int ResolveBuffDuration(in AreaPulseContext context) => context.Tick == 2
            ? (context.Target.Health > 20 ? 7 : 2)
            : 1;
    }
}
