using AbilityKit.Ability.Template;
using AbilityKit.World.Svelto;
using Svelto.ECS;
using Xunit;

namespace AbilityKit.Ability.Template.Tests;

public sealed class BattleSpatialIndexTests
{
    [Fact]
    public void NegativeCellBoundariesTieBreakAndActorReplacementMatchFullScan()
    {
        using var indexed = Create(true);
        using var scanned = Create(false);
        var pair = (indexed, scanned);
        var caster = Spawn(pair, 1, -12, -4, .25f, equipped: true);
        var lowerId = Spawn(pair, 2, -4, -2, 2);
        var higherId = Spawn(pair, 2, -4, -6, 2);
        var onBoundary = Spawn(pair, 2, 0, -4, .25f);
        var outside = Spawn(pair, 2, .01f, -4, .25f);
        AddFarActors(pair);

        Cast(pair, caster, 1, 4, -4);
        StepAndCompare(pair);
        Assert.Equal(lowerId, indexed.GetHit(0).TargetId);

        Remove(pair, lowerId);
        var replacement = Spawn(pair, 2, -8, -4, .25f);
        Cast(pair, caster, 1, 4, -4);
        StepAndCompare(pair);
        Assert.Equal(replacement, indexed.GetHit(0).TargetId);
        Assert.Equal(5L, BuffExpiry(indexed, higherId, caster));
        Assert.Equal(BuffExpiry(scanned, higherId, caster), BuffExpiry(indexed, higherId, caster));
        Assert.Equal(5L, BuffExpiry(indexed, onBoundary, caster));
        Assert.Equal(BuffExpiry(scanned, onBoundary, caster), BuffExpiry(indexed, onBoundary, caster));
        Assert.Equal(0L, BuffExpiry(indexed, outside, caster));
    }

    [Theory]
    [InlineData(0f, 9f, 6f, 1, 20f)]
    [InlineData(0f, 120f, .5f, 2, 121f)]
    [InlineData(5000000f, 5000004f, .5f, 1, 5000020f)]
    public void OversizedActorsAndWideOrOutOfRangeQueriesMatchFullScan(float sourceX, float targetX,
        float targetRadius, int skillId, float aimX)
    {
        using var indexed = Create(true);
        using var scanned = Create(false);
        var pair = (indexed, scanned);
        var caster = Spawn(pair, 1, sourceX, 0, .25f, equipped: true);
        var target = Spawn(pair, 2, targetX, 0, targetRadius);
        var nearby = Spawn(pair, 2, targetX - targetRadius, 1, .25f);
        AddFarActors(pair);

        Cast(pair, caster, skillId, aimX, 0);
        StepAndCompare(pair);
        Assert.Equal(target, indexed.GetHit(0).TargetId);
        StepAndCompare(pair);
        Assert.Equal(5L, BuffExpiry(indexed, nearby, caster));
        Assert.Equal(BuffExpiry(scanned, nearby, caster), BuffExpiry(indexed, nearby, caster));
    }

    [Theory]
    [InlineData(3f)]
    [InlineData(9f)]
    public void ProjectileAndAreaQueriesSeeCurrentPositionWithOrWithoutACellChange(float outsideY)
    {
        using var indexed = Create(true, areaRadius: 1);
        using var scanned = Create(false, areaRadius: 1);
        var pair = (indexed, scanned);
        var caster = Spawn(pair, 1, 0, 0, .25f, equipped: true);
        var anchor = Spawn(pair, 2, 3, 0, .25f);
        var outside = new BattlePoint(2, outsideY);
        var inside = new BattlePoint(2, 0);
        var vitals = new BattleActorVitals(100, 100, 0, 0, moveSpeed: 90);
        var moving = indexed.SpawnActor(2, outside, .25f, vitals, Array.Empty<int>());
        Assert.Equal(moving, scanned.SpawnActor(2, outside, .25f, vitals, Array.Empty<int>()));
        AddFarActors(pair);

        Cast(pair, caster, 1, 4, 0);
        StepAndCompare(pair);
        Assert.Equal(anchor, indexed.GetHit(0).TargetId);
        Assert.Equal(1, indexed.AreaCount);

        Assert.Equal(BattleMoveResult.Accepted, indexed.TryMoveActor(moving, inside));
        Assert.Equal(BattleMoveResult.Accepted, scanned.TryMoveActor(moving, inside));
        Cast(pair, caster, 1, 4, 0);
        StepAndCompare(pair);
        Assert.Equal(moving, indexed.GetHit(0).TargetId);
        Assert.Equal(5L, BuffExpiry(indexed, moving, caster));
        Assert.Equal(BuffExpiry(scanned, moving, caster), BuffExpiry(indexed, moving, caster));

        Assert.Equal(BattleMoveResult.Accepted, indexed.TryMoveActor(moving, outside));
        Assert.Equal(BattleMoveResult.Accepted, scanned.TryMoveActor(moving, outside));
        StepAndCompare(pair);
        Assert.Equal(5L, BuffExpiry(indexed, moving, caster));
        Assert.Equal(BuffExpiry(scanned, moving, caster), BuffExpiry(indexed, moving, caster));
    }

    [Theory]
    [InlineData(.25f, -.25f, -3.75f, false)]
    [InlineData(.25f, -.25f, 0f, true)]
    [InlineData(2f, 3.75f, 4f, true)]
    [InlineData(.25f, 4194304f, 4194304.5f, true)]
    [InlineData(.25f, 4194304.5f, 4194304f, true)]
    [InlineData(.25f, -4194304.5f, -4194304f, true)]
    [InlineData(.25f, 4194304.5f, 4194312f, false)]
    [InlineData(2.5f, 3.75f, 4194304.5f, false)]
    public void MoveInvalidatesBuiltIndexOnlyWhenBucketMembershipChanges(float radius, float before, float after,
        bool invalidates)
    {
        using var world = new SveltoWorldContext();
        var group = ActorDescriptor.Group;
        var mover = new ActorComponent { Id = 1, X = before, Radius = radius };
        var initializer = world.EntityFactory.BuildEntity<ActorDescriptor>(mover.Id, group);
        initializer.Init(mover);
        for (uint id = 2; id <= 32; id++)
        {
            var other = world.EntityFactory.BuildEntity<ActorDescriptor>(id, group);
            other.Init(new ActorComponent { Id = id, X = id * 8, Radius = .25f });
        }
        world.SubmitEntities();
        var (actors, count) = world.EntitiesDB.QueryEntities<ActorComponent>(group);
        var index = new ActorSpatialIndex();

        Assert.True(index.QueryCircle(in actors, count, 0, 0, 1).Count < count);
        Assert.True(index.HasSnapshot);
        index.InvalidateForMove(in mover, new BattlePoint(after, 0));
        Assert.Equal(!invalidates, index.HasSnapshot);
    }

    [Fact]
    public void DenseBucketDoesNotTruncateHitOrPulseCandidates()
    {
        using var indexed = Create(true);
        using var scanned = Create(false);
        var pair = (indexed, scanned);
        var caster = Spawn(pair, 1, -5, 0, .25f, equipped: true);
        var targets = Enumerable.Range(0, 96).Select(_ => Spawn(pair, 2, 1, 0, .25f)).ToArray();

        Cast(pair, caster, 1, 2, 0);
        StepAndCompare(pair);
        Assert.Equal(targets[0], indexed.GetHit(0).TargetId);
        StepAndCompare(pair);
        Assert.All(targets, target =>
        {
            Assert.Equal(5L, BuffExpiry(indexed, target, caster));
            Assert.Equal(BuffExpiry(scanned, target, caster), BuffExpiry(indexed, target, caster));
        });
    }

    [Fact]
    public void SeededBattleMatchesHitsHealthBuffsAndExternalEffectOrder()
    {
        var indexedEffect = new RecordingEffect();
        var scannedEffect = new RecordingEffect();
        using var indexed = Create(true, indexedEffect);
        using var scanned = Create(false, scannedEffect);
        var pair = (indexed, scanned);
        var sources = new[] { Spawn(pair, 1, -11, -6, .25f, equipped: true), Spawn(pair, 1, 10, 10, .25f, equipped: true) };
        var random = new Random(9713);
        var targets = new List<uint>();
        for (var index = 0; index < 100; index++)
            targets.Add(Spawn(pair, 2, random.Next(-24, 25), random.Next(-24, 25), index % 11 == 0 ? 3.25f : .75f));

        var hitCount = 0;
        for (var step = 0; step < 24; step++)
        {
            foreach (var source in sources)
                Cast(pair, source, step % 5 == 0 ? 2 : 1, random.Next(-24, 25), random.Next(-24, 25));
            if (step % 3 == 0)
            {
                Remove(pair, targets[step]);
                targets[step] = Spawn(pair, 2, random.Next(-24, 25), random.Next(-24, 25), .5f);
            }

            StepAndCompare(pair);
            hitCount += indexed.HitCount;
            foreach (var target in targets)
            {
                Assert.True(indexed.TryGetActor(target, out var indexedActor));
                Assert.True(scanned.TryGetActor(target, out var scannedActor));
                Assert.Equal(scannedActor.Health, indexedActor.Health);
                foreach (var source in sources)
                    Assert.Equal(BuffExpiry(scanned, target, source), BuffExpiry(indexed, target, source));
            }
        }

        Assert.True(hitCount > 0);
        Assert.NotEmpty(indexedEffect.Calls);
        Assert.Equal(scannedEffect.Calls, indexedEffect.Calls);
    }

    private static BattleWorld Create(bool indexed, IBattleAreaPulseEffect? effect = null, float areaRadius = 4)
    {
        var skills = new[] { new ProjectileSkill(1, 100, 3, 0, 5, 9), new ProjectileSkill(2, 4000, 1, 0, 5, 10) };
        var areas = new[] { new BattleAreaDefinition(9, areaRadius, 3, 1, 12, 3, effect == null ? 0 : 1),
            new BattleAreaDefinition(10, 150, 2, 1, 12, 3) };
        var catalog = new BattleEffectCatalog(areas, effect == null ? null : new Dictionary<int, IBattleAreaPulseEffect> { [1] = effect });
        return new BattleWorld(10, skills, null, catalog, indexed);
    }

    private static uint Spawn((BattleWorld Indexed, BattleWorld Scanned) pair, int team, float horizontal, float vertical,
        float radius, bool equipped = false)
    {
        var skills = equipped ? new[] { 1, 2 } : Array.Empty<int>();
        var position = new BattlePoint(horizontal, vertical);
        var actor = pair.Indexed.SpawnActor(team, position, radius, 100, skills);
        Assert.Equal(actor, pair.Scanned.SpawnActor(team, position, radius, 100, skills));
        return actor;
    }

    private static void AddFarActors((BattleWorld, BattleWorld) pair)
    {
        for (var index = 0; index < 64; index++) Spawn(pair, 2, 1000 + 7 * index, -4000, .5f);
    }

    private static void Remove((BattleWorld Indexed, BattleWorld Scanned) pair, uint actor)
    {
        Assert.True(pair.Indexed.RemoveActor(actor));
        Assert.True(pair.Scanned.RemoveActor(actor));
    }

    private static void Cast((BattleWorld Indexed, BattleWorld Scanned) pair, uint caster, int skill, float horizontal, float vertical)
    {
        var point = new BattlePoint(horizontal, vertical);
        Assert.Equal(CastResult.Accepted, pair.Indexed.TryCast(caster, skill, point));
        Assert.Equal(CastResult.Accepted, pair.Scanned.TryCast(caster, skill, point));
    }

    private static void StepAndCompare((BattleWorld Indexed, BattleWorld Scanned) pair)
    {
        pair.Indexed.Step();
        pair.Scanned.Step();
        Assert.Equal(pair.Scanned.HitCount, pair.Indexed.HitCount);
        Assert.Equal(pair.Scanned.ProjectileCount, pair.Indexed.ProjectileCount);
        Assert.Equal(pair.Scanned.AreaCount, pair.Indexed.AreaCount);
        for (var index = 0; index < pair.Indexed.HitCount; index++)
        {
            var indexed = pair.Indexed.GetHit(index);
            var scanned = pair.Scanned.GetHit(index);
            Assert.Equal((scanned.SourceId, scanned.TargetId, scanned.SkillId, scanned.Damage, scanned.RemainingHealth),
                (indexed.SourceId, indexed.TargetId, indexed.SkillId, indexed.Damage, indexed.RemainingHealth));
        }
    }

    private static long BuffExpiry(BattleWorld world, uint target, uint source)
    {
        world.TryGetBuff(target, 12, source, out var expires);
        return expires;
    }

    private sealed class RecordingEffect : IBattleAreaPulseEffect
    {
        internal readonly List<(long Tick, uint Source, uint Target)> Calls = new();

        public int ResolveBuffDuration(in AreaPulseContext context)
        {
            Calls.Add((context.Tick, context.SourceId, context.Target.Id));
            return context.Target.Id % 3 == 0 ? 0 : 4;
        }
    }
}
