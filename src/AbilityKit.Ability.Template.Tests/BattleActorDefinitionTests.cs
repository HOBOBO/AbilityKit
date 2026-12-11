using AbilityKit.Ability.Template;
using AbilityKit.Samples.Template;
using Xunit;

namespace AbilityKit.Ability.Template.Tests;

public sealed class BattleActorDefinitionTests
{
    private static BattleActorVitals Vitals => new(20, 18, castResource: 2, armor: 3, moveSpeed: 10);

    [Fact]
    public void RejectsInvalidUnitConfiguration()
    {
        Assert.Throws<ArgumentOutOfRangeException>("id", () => new BattleActorDefinition(0, 0.5f, Vitals));
        Assert.Throws<ArgumentOutOfRangeException>("radius", () => new BattleActorDefinition(1, float.NaN, Vitals));
        Assert.Throws<ArgumentOutOfRangeException>("radius", () => new BattleActorDefinition(1, float.PositiveInfinity, Vitals));
        Assert.Throws<ArgumentException>("vitals", () => new BattleActorDefinition(1, 0.5f, default));
        Assert.Throws<ArgumentException>("skillIds", () => new BattleActorDefinition(1, 0.5f, Vitals, new[] { 0 }));
        Assert.Throws<ArgumentException>("skillIds", () => new BattleActorDefinition(1, 0.5f, Vitals, new[] { 8, 8 }));
    }

    [Fact]
    public void RejectsBrokenCatalogBeforeWorldCreation()
    {
        var unknownSkill = new BattleActorDefinition(3, 0.5f, Vitals, new[] { 99 });
        var error = Assert.Throws<ArgumentException>("actorDefinitions", () =>
            new BattleWorldDefinition(10, actorDefinitions: new[] { unknownSkill }));
        Assert.Contains("Actor definition 3 references an unknown skill: 99", error.Message);

        var valid = new BattleActorDefinition(3, 0.5f, Vitals);
        Assert.Throws<ArgumentException>("actorDefinitions", () =>
            new BattleWorldDefinition(10, actorDefinitions: new[] { valid, valid }));
        Assert.Throws<ArgumentException>("actorDefinitions", () =>
            new BattleWorldDefinition(10, actorDefinitions: new BattleActorDefinition[] { null! }));
    }

    [Fact]
    public void InvalidSpawnDoesNotAllocateAnActorId()
    {
        var definition = new BattleWorldDefinition(10, actorDefinitions: new[] { new BattleActorDefinition(5, 0.5f, Vitals) });
        using var world = definition.CreateWorld();
        Assert.Throws<ArgumentException>("actorDefinitionId", () => world.SpawnActor(6, 1, new BattlePoint(0, 0)));
        Assert.Throws<ArgumentException>("position", () => world.SpawnActor(5, 1, new BattlePoint(float.NaN, 0)));
        Assert.False(world.TryGetActor(1, out _));
        Assert.Equal(1u, world.SpawnActor(5, 1, new BattlePoint(0, 0)));
    }

    [Fact]
    public void ReusedUnitDefinitionKeepsLoadoutResourcesAndHealthPerInstanceAndWorld()
    {
        var skillIds = new List<int> { 8 };
        var unit = new BattleActorDefinition(5, 0.5f, Vitals, skillIds);
        var catalog = new[] { unit };
        var definition = new BattleWorldDefinition(10, directHitSkills: new[]
        {
            new DirectHitSkill(8, range: 4, cooldownTicks: 2, damage: 8, resourceCost: 1)
        }, actorDefinitions: catalog);

        skillIds[0] = 99;
        catalog[0] = new BattleActorDefinition(6, 0.5f, Vitals);
        Assert.Equal(8, Assert.Single(unit.SkillIds));

        using var first = definition.CreateWorld();
        using var second = definition.CreateWorld();
        var firstActor = first.SpawnActor(5, 1, new BattlePoint(0, 0));
        var firstTarget = first.SpawnActor(5, 2, new BattlePoint(2, 0));
        var secondActor = second.SpawnActor(5, 1, new BattlePoint(0, 0));
        var secondTarget = second.SpawnActor(5, 2, new BattlePoint(2, 0));

        Assert.Equal(CastResult.Accepted, first.TryCastDirectHit(firstActor, 8, firstTarget));
        Assert.Equal(CastResult.CoolingDown, first.TryCastDirectHit(firstActor, 8, firstTarget));
        Assert.Equal(BattleMoveResult.Accepted, first.TryMoveActor(firstActor, new BattlePoint(1, 0)));
        first.Step();

        Assert.Equal(5, first.GetHit(0).Damage);
        Assert.True(first.TryGetActor(firstActor, out var moved));
        Assert.Equal(1f, moved.Position.X);
        Assert.True(first.TryGetActor(firstTarget, out var damaged));
        Assert.Equal(2, damaged.Team);
        Assert.Equal(20, damaged.MaxHealth);
        Assert.Equal(13, damaged.Health);
        Assert.True(first.TryGetActorCastResource(firstActor, out var spent));
        Assert.Equal(1, spent);
        Assert.True(first.TryGetActorCastResource(firstTarget, out var allyBalance));
        Assert.Equal(2, allyBalance);
        Assert.Equal(CastResult.Accepted, first.TryCastDirectHit(firstTarget, 8, firstActor));

        Assert.Equal(0, second.Tick);
        Assert.Equal(0, second.HitCount);
        Assert.True(second.TryGetActor(secondTarget, out var untouched));
        Assert.Equal(18, untouched.Health);
        Assert.True(second.TryGetActorCastResource(secondActor, out var unspent));
        Assert.Equal(2, unspent);
        Assert.Equal(CastResult.Accepted, second.TryCastDirectHit(secondActor, 8, secondTarget));

        second.Step();
        Assert.Equal(13, second.GetHit(0).RemainingHealth);
        Assert.True(second.TryGetActor(secondActor, out var stationary));
        Assert.Equal(0f, stationary.Position.X);
    }

    [Theory]
    [InlineData(3, 12, 15, 3)]
    [InlineData(5, 10, 17, 7)]
    public void SquadSampleCompletesWithOnlyContentChanges(int armor, int damage, int firstRemaining, int finalDamage)
    {
        var trace = new List<string>();
        SquadEncounterQuickstart.Run(trace.Add, sentinelArmor: armor);

        Assert.Equal(new[]
        {
            $"SquadEncounter tick=1 hit=1->4 damage={damage} hp={firstRemaining}",
            "SquadEncounter tick=1 hit=4->1 damage=9 hp=11",
            "SquadEncounter tick=1 heal=3->1 amount=6 hp=17",
            $"SquadEncounter tick=2 hit=2->4 damage={damage} hp={finalDamage}",
            $"SquadEncounter tick=3 hit=1->4 damage={finalDamage} hp=0",
            "SquadEncounter end leadHp=17 sentinelHp=0 leadResource=0 wingResource=1"
        }, trace);
    }
}
