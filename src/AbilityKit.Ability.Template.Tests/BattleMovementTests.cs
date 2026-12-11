using AbilityKit.Ability.Template;
using Xunit;

namespace AbilityKit.Ability.Template.Tests;

public sealed class BattleMovementTests
{
    [Fact]
    public void MovesOnlyOnFixedStepsAndClampsToDestination()
    {
        using var world = new BattleWorldDefinition(ticksPerSecond: 2).CreateWorld();
        var actor = SpawnMover(world, new BattlePoint(0, 0), speed: 4);
        Assert.Equal(BattleMoveResult.Accepted, world.TryMoveActor(actor, new BattlePoint(3, 4)));
        Assert.Equal((0f, 0f), Position(world, actor));

        world.Step();
        Assert.Equal((1.2f, 1.6f), Position(world, actor));
        world.Step();
        Assert.Equal((2.4f, 3.2f), Position(world, actor));
        world.Step();
        Assert.Equal((3f, 4f), Position(world, actor));
        Assert.False(world.TryStopActor(actor));
        world.Step();
        Assert.Equal((3f, 4f), Position(world, actor));
    }

    [Fact]
    public void StopAndRetargetPreserveCommittedPositionsAndOtherOrders()
    {
        using var world = new BattleWorldDefinition(ticksPerSecond: 1).CreateWorld();
        var first = SpawnMover(world, new BattlePoint(0, 0), speed: 2);
        var second = SpawnMover(world, new BattlePoint(0, 0), speed: 2);
        Assert.Equal(BattleMoveResult.Accepted, world.TryMoveActor(first, new BattlePoint(10, 0)));
        Assert.Equal(BattleMoveResult.Accepted, world.TryMoveActor(second, new BattlePoint(10, 0)));
        world.Step();

        Assert.True(world.TryStopActor(first));
        Assert.False(world.TryStopActor(first));
        Assert.Equal(BattleMoveResult.Accepted, world.TryMoveActor(second, new BattlePoint(2, 8)));
        world.Step();
        Assert.Equal((2f, 0f), Position(world, first));
        Assert.Equal((2f, 2f), Position(world, second));

        Assert.Equal(BattleMoveResult.Accepted, world.TryMoveActor(second, new BattlePoint(2, 2)));
        Assert.False(world.TryStopActor(second));
        world.Step();
        Assert.Equal((2f, 2f), Position(world, second));
    }

    [Fact]
    public void ReissuingDestinationDoesNotDiscardSubFloatProgress()
    {
        const float origin = 16777216;
        using var world = new BattleWorldDefinition(ticksPerSecond: 2).CreateWorld();
        var actor = SpawnMover(world, new BattlePoint(origin, 0), speed: 1);
        var destination = new BattlePoint(origin + 4, 0);

        for (var step = 0; step < 8; step++)
        {
            Assert.Equal(BattleMoveResult.Accepted, world.TryMoveActor(actor, destination));
            world.Step();
            if (step == 0) Assert.Equal((origin, 0f), Position(world, actor));
        }

        Assert.Equal((origin + 4, 0f), Position(world, actor));
        Assert.False(world.TryStopActor(actor));
    }

    [Theory]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void RejectsInvalidSpeed(float speed) =>
        Assert.Throws<ArgumentOutOfRangeException>("moveSpeed", () => new BattleActorVitals(100, 100, 0, 0, speed));

    [Fact]
    public void RejectsInvalidOrdersWithoutReplacingActiveMove()
    {
        using var world = new BattleWorldDefinition(ticksPerSecond: 1).CreateWorld();
        var mover = SpawnMover(world, new BattlePoint(0, 0), speed: 2);
        var stationary = world.SpawnActor(2, new BattlePoint(0, 0), .5f, 100, Array.Empty<int>());
        Assert.Equal(0f, new BattleActorVitals(100, 100).MoveSpeed);
        Assert.Equal(BattleMoveResult.MovementUnavailable, world.TryMoveActor(stationary, new BattlePoint(10, 0)));
        Assert.Equal(BattleMoveResult.ActorUnavailable, world.TryMoveActor(0, new BattlePoint(10, 0)));
        Assert.Equal(BattleMoveResult.Accepted, world.TryMoveActor(mover, new BattlePoint(10, 0)));
        Assert.Equal(BattleMoveResult.InvalidDestination, world.TryMoveActor(mover, new BattlePoint(float.NaN, 0)));
        Assert.Equal(BattleMoveResult.InvalidDestination, world.TryMoveActor(mover, new BattlePoint(0, float.NegativeInfinity)));

        world.Step();
        Assert.Equal((2f, 0f), Position(world, mover));
        Assert.Equal((0f, 0f), Position(world, stationary));
    }

    [Fact]
    public void DeathAndRemovalClearActiveMovement()
    {
        using var world = new BattleWorldDefinition(ticksPerSecond: 1,
            directHitSkills: new[] { new DirectHitSkill(1, range: 4, cooldownTicks: 0, damage: 100) }).CreateWorld();
        var caster = world.SpawnActor(1, new BattlePoint(0, 0), .5f, 100, new[] { 1 });
        var target = SpawnMover(world, new BattlePoint(3, 0), speed: 2);
        var removed = SpawnMover(world, new BattlePoint(6, 0), speed: 2);
        Assert.Equal(BattleMoveResult.Accepted, world.TryMoveActor(target, new BattlePoint(10, 0)));
        Assert.Equal(BattleMoveResult.Accepted, world.TryMoveActor(removed, new BattlePoint(10, 0)));
        Assert.True(world.RemoveActor(removed));
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(caster, 1, target));

        world.Step();
        Assert.Equal(target, world.GetHit(0).TargetId);
        Assert.Equal((5f, 0f), Position(world, target));
        Assert.Equal(BattleMoveResult.ActorUnavailable, world.TryMoveActor(target, new BattlePoint(8, 0)));
        Assert.Equal(BattleMoveResult.ActorUnavailable, world.TryMoveActor(removed, new BattlePoint(8, 0)));
        Assert.False(world.TryStopActor(target));
        Assert.False(world.TryStopActor(removed));
        world.Step();
        Assert.Equal((5f, 0f), Position(world, target));
        Assert.False(world.TryGetActor(removed, out _));
    }

    [Fact]
    public void DirectHitReadsCommittedPositionBeforeAcceptingAndDoesNotRecheckRange()
    {
        using var world = new BattleWorldDefinition(ticksPerSecond: 1,
            directHitSkills: new[] { new DirectHitSkill(1, range: 4, cooldownTicks: 0, damage: 10) }).CreateWorld();
        var caster = world.SpawnActor(1, new BattlePoint(0, 0), .5f, 100, new[] { 1 });
        var target = SpawnMover(world, new BattlePoint(6, 0), speed: 2);
        Assert.Equal(BattleMoveResult.Accepted, world.TryMoveActor(target, new BattlePoint(4, 0)));
        Assert.Equal(CastResult.TargetOutOfRange, world.TryCastDirectHit(caster, 1, target));
        world.Step();
        Assert.Equal((4f, 0f), Position(world, target));

        Assert.Equal(BattleMoveResult.Accepted, world.TryMoveActor(target, new BattlePoint(6, 0)));
        Assert.Equal(CastResult.Accepted, world.TryCastDirectHit(caster, 1, target));
        world.Step();
        Assert.Equal((6f, 0f), Position(world, target));
        Assert.Equal(1, world.HitCount);
        Assert.Equal(target, world.GetHit(0).TargetId);
        Assert.Equal(CastResult.TargetOutOfRange, world.TryCastDirectHit(caster, 1, target));
    }

    [Fact]
    public void ProjectileKeepsLaunchPointWhenCasterMovesThatStep()
    {
        using var world = new BattleWorldDefinition(ticksPerSecond: 1,
            projectileSkills: new[] { new ProjectileSkill(1, speed: 8, lifetimeTicks: 1, cooldownTicks: 0, damage: 10) }).CreateWorld();
        var caster = world.SpawnActor(1, new BattlePoint(0, 0), .5f, new BattleActorVitals(100, 100, 0, 0, 8), new[] { 1 });
        var target = world.SpawnActor(2, new BattlePoint(4, 0), .5f, 100, Array.Empty<int>());
        Assert.Equal(BattleMoveResult.Accepted, world.TryMoveActor(caster, new BattlePoint(0, 8)));
        Assert.Equal(CastResult.Accepted, world.TryCast(caster, 1, new BattlePoint(1, 0)));

        world.Step();
        Assert.Equal((0f, 8f), Position(world, caster));
        Assert.Equal(1, world.HitCount);
        Assert.Equal(target, world.GetHit(0).TargetId);
    }

    private static uint SpawnMover(BattleWorld world, BattlePoint position, float speed) =>
        world.SpawnActor(2, position, .5f, new BattleActorVitals(100, 100, 0, 0, speed), Array.Empty<int>());

    private static (float X, float Y) Position(BattleWorld world, uint actorId)
    {
        Assert.True(world.TryGetActor(actorId, out var actor));
        return (actor.Position.X, actor.Position.Y);
    }
}
