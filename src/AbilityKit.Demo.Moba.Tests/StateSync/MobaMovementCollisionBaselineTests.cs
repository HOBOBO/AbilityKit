using System.Buffers.Binary;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Protocol.Room;
using Xunit;
using Host = AbilityKit.Demo.Moba.BattleScenario.Runner.LocalStateSyncMovementHost;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

[Collection("Moba lifecycle preparation")]
public sealed class MobaMovementCollisionBaselineTests
{
    private const int WorldLayer = 2, WorldMask = 4;
    private static readonly Guid Source = Guid.NewGuid();

    [Fact]
    public void Complete_empty_obstacle_set_predicts_and_replays_but_exhausted_input_coverage_requires_new_full_baseline()
    {
        var baseline = new MobaMovementCollisionBaseline(Source, 0, 0, BroadphaseType.Grid, 4, []);
        var decoded = MobaMovementCollisionBaseline.Decode(baseline.Encode());
        Assert.Empty(decoded.Shapes);
        using var authority = new Host.MovementWorld("empty-collision-authority", .05f, collision: decoded);
        using var candidate = new Host(.05f, collision: decoded);
        var initial = authority.Capture();
        var input = new Host.Input(1, 1, 0);
        candidate.Advance(input);
        var delivery = candidate.Receive(new Host.Snapshot(1, 0, initial, 0, decoded))!.Value;
        Assert.Single(delivery.Steps);
        Assert.True(candidate.Current.Pose.Position.X > initial.Pose.Position.X);
        for (var i = 0; i < 40; i++) candidate.Advance();
        delivery = candidate.Receive(new Host.Snapshot(2, 1, initial, 1, decoded))!.Value;
        Assert.Empty(delivery.Steps);
        Assert.True(candidate.RequiresFullBaseline);
        Assert.False(candidate.IsPredicting);
        Assert.Equal(initial, candidate.Current);
        candidate.Advance();
        Assert.Equal(initial, candidate.Current);
        Assert.NotNull(candidate.Receive(new Host.Snapshot(3, candidate.Tick, initial, 1, decoded)));
        Assert.False(candidate.IsPredicting);
    }

    [Fact]
    public void Invalid_geometry_and_grid_reconstruction_budget_are_rejected_before_world_allocation()
    {
        foreach (var position in new[] { new Vec3(float.NaN, 0, 0), new Vec3(float.PositiveInfinity, 0, 0), new Vec3(10001, 0, 0) })
        {
            var shape = new CollisionShapeState(new ColliderId(1), new Transform3(position, Quat.Identity, Vec3.One),
                ColliderShape.CreateSphere(Vec3.Zero, 1), WorldLayer);
            Assert.Throws<ArgumentException>(() => new MobaMovementCollisionBaseline(Source, 0, 0, BroadphaseType.Naive, 4, [shape]));
        }
        var oversized = new CollisionShapeState(new ColliderId(1), Transform3.Identity,
            ColliderShape.CreateObb(Vec3.Zero, Quat.Identity, Vec3.One * 1000), WorldLayer);
        Assert.Throws<ArgumentException>(() => new MobaMovementCollisionBaseline(Source, 0, 0, BroadphaseType.Grid, 1, [oversized]));
    }

    [Fact]
    public void Silent_movement_sampling_uses_the_actual_group_and_does_not_publish_notifications()
    {
        var context = new AbilityKit.Attributes.Core.AttributeContext();
        var id = AbilityKit.Demo.Moba.Attributes.MobaAttributeIds.MOVE_SPEED;
        var group = context.GetOrCreateGroup("moba");
        group.SetBase(id, 6.25f);
        var notices = 0;
        group.AttributeChanged += (_,_,_) => notices++;
        group.GetOrCreate(id).Changed += (_,_,_) => notices++;
        Assert.Equal(6.25f, group.GetValueSilently(id));
        Assert.Equal(0, notices);
        Assert.Equal(6.25f, group.GetValue(id));
        Assert.Equal(0, notices);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shape_capture_preserves_identity_local_values_and_intervening_mutations(bool grid)
    {
        ICollisionWorld world = grid ? new GridCollisionWorld() : new NaiveCollisionWorld();
        var source = Assert.IsAssignableFrom<ICollisionShapeSnapshotSource>(world);
        var list = new List<CollisionShapeState>();
        Assert.Equal(0, source.CaptureShapes(WorldMask, list));
        Assert.Empty(list);
        var unit = world.Add(Transform3.Identity, ColliderShape.CreateSphere(Vec3.Zero, 1), 0);
        Assert.Equal(0, source.CaptureShapes(WorldMask, list));
        var transform = new Transform3(new Vec3(5, 0, 0), Quat.FromAxisAngle(Vec3.Up, .3f), new Vec3(2, 1, 3));
        var shape = ColliderShape.CreateObb(new Vec3(.2f, 0, 1), Quat.Identity, new Vec3(1, 2, 3));
        var wall = world.Add(transform, shape, WorldLayer);
        var first = source.CaptureShapes(WorldMask, list);
        Assert.Equal(wall, Assert.Single(list).Id);
        Assert.Equal(transform, list[0].Transform);
        Assert.Equal(shape, list[0].Shape);
        world.UpdateTransform(wall, transform);
        world.UpdateShape(wall, shape);
        world.UpdateLayer(wall, WorldLayer);
        list.Clear();
        Assert.Equal(first, source.CaptureShapes(WorldMask, list));
        world.UpdateTransform(unit, transform);
        list.Clear(); Assert.Equal(first, source.CaptureShapes(WorldMask, list));
        world.UpdateTransform(wall, Transform3.Identity);
        world.UpdateTransform(wall, transform);
        list.Clear(); var changed = source.CaptureShapes(WorldMask, list);
        Assert.True(changed > first);
        Assert.Equal(transform, Assert.Single(list).Transform);
        world.UpdateLayer(wall, 0);
        list.Clear(); Assert.True(source.CaptureShapes(WorldMask, list) > changed); Assert.Empty(list);
        world.UpdateLayer(wall, WorldLayer);
        world.Remove(wall);
        list.Clear(); Assert.True(source.CaptureShapes(WorldMask, list) > changed); Assert.Empty(list);
    }

    [Fact]
    public void Grid_query_buffer_does_not_hide_obstacles_after_initial_capacity_is_exceeded()
    {
        var world = new GridCollisionWorld(initialCapacity: 4);
        for (var i = 0; i < 80; i++) world.Add(Transform3.Identity, ColliderShape.CreateSphere(Vec3.Zero, .1f), 0);
        var wall = world.Add(Transform3.Identity, ColliderShape.CreateAabb(new Vec3(2, -1, -1), new Vec3(3, 1, 1)), WorldLayer);
        var filter = new LayerFilter(WorldMask);
        Assert.True(world.SweepSphere(Vec3.Zero, Vec3.Right, 5, .5f, filter, out var hit));
        Assert.Equal(wall, hit.Collider);
        Assert.Equal(1.5f, hit.Distance, 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Encoded_baseline_rebuilds_all_shapes_with_gaps_and_identical_sweep_results(bool grid)
    {
        ICollisionWorld world = grid ? new GridCollisionWorld() : new NaiveCollisionWorld();
        world.Add(Transform3.Identity, ColliderShape.CreateSphere(Vec3.Zero, .1f), 0);
        world.Add(Transform3.Identity, ColliderShape.CreateSphere(new Vec3(4, 0, 0), .5f), 2);
        world.Add(Transform3.Identity, ColliderShape.CreateAabb(new Vec3(8, -1, -1), new Vec3(9, 1, 1)), 2);
        world.Add(Transform3.Identity, ColliderShape.CreateCapsule(new Vec3(12, -1, 0), new Vec3(12, 1, 0), .5f), 2);
        world.Add(new Transform3(new Vec3(16, 0, 0), Quat.FromAxisAngle(Vec3.Up, .3f), Vec3.One),
            ColliderShape.CreateObb(Vec3.Zero, Quat.Identity, new Vec3(1, 2, 1)), 2);
        var baseline = Capture(world);
        var decoded = MobaMovementCollisionBaseline.Decode(baseline.Encode());
        Assert.True(baseline.SameDependencies(decoded));
        var rebuilt = decoded.CreateWorld();
        var filter = new LayerFilter(WorldMask);
        for (var x = 0; x < 20; x++)
        {
            var start = new Vec3(x, 0, 0);
            var a = ((ISphereSweepCollisionWorld)world).SweepSphere(start, Vec3.Right, 2, .5f, filter, out var ah);
            var b = ((ISphereSweepCollisionWorld)rebuilt).SweepSphere(start, Vec3.Right, 2, .5f, filter, out var bh);
            Assert.Equal(a, b);
            if (a) { Assert.Equal(ah.Collider, bh.Collider); Assert.Equal(ah.Distance, bh.Distance); Assert.Equal(ah.Normal, bh.Normal); }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pending_replay_hits_wall_slides_reverses_and_converges_through_formal_systems(bool grid)
    {
        var baseline = Wall(grid);
        using var authority = new Host.MovementWorld("collision-authority", .05f, collision: baseline);
        using var candidate = new Host(.05f, collision: baseline);
        var pending = new Host.Input(1, 1, 0);
        var initial = authority.Capture();
        candidate.Advance(pending);
        for (var i = 0; i < 15; i++) candidate.Advance();
        var correction = candidate.Receive(new Host.Snapshot(1, 0, initial, 0, baseline))!.Value;
        Assert.Contains(correction.Steps, step => step.InputCount > 0);
        Assert.Equal(new long[] { 1 }, candidate.PendingSequences);
        for (var tick = 1; tick <= 16; tick++)
        {
            authority.Step(tick == 1 ? [pending] : []);
            Assert.Equal(authority.Capture(), correction.Steps[tick-1].After);
        }
        Assert.InRange(candidate.Current.Pose.Position.X, 4.49f, 4.51f);
        candidate.Receive(new Host.Snapshot(2, 16, authority.Capture(), 1, baseline));
        Assert.Empty(candidate.PendingSequences);
        for (var tick = 17; tick <= 40; tick++)
        {
            var inputs = tick == 17 ? new[] { new Host.Input(2, 1, 1) } :
                tick == 30 ? [new Host.Input(3, -1, 0)] : tick == 36 ? [new Host.Input(4, 0, 0)] : [];
            authority.Step(inputs); candidate.Advance(inputs);
            Assert.Equal(authority.Capture(), candidate.Current);
            if (tick == 28) { Assert.InRange(candidate.Current.Pose.Position.X, 4.49f, 4.51f); Assert.True(candidate.Current.Pose.Position.Z > 9); }
        }
        Assert.True(candidate.Current.Pose.Position.X < 4);
        candidate.Receive(new Host.Snapshot(3, 40, authority.Capture(), 4, baseline));
        Assert.True(candidate.IsPredicting); Assert.Empty(candidate.PendingSequences);
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("missing")]
    [InlineData("foreign")]
    public void Dependency_change_or_missing_history_pauses_without_replay_then_new_full_baseline_can_resume(string defect)
    {
        var baseline = Wall(true);
        using var candidate = new Host(.05f, collision: baseline);
        candidate.Advance(new Host.Input(1, 1, 0)); candidate.Advance();
        var authority = new Host.State(new Transform3(new Vec3(1, 0, 8), Quat.Identity, Vec3.One), 0, 0);
        var changed = defect == "missing" ? null : new MobaMovementCollisionBaseline(
            defect == "foreign" ? Guid.NewGuid() : Source, baseline.Revision + 1, 1, baseline.Backend, baseline.CellSize, baseline.Shapes);
        var result = candidate.Receive(new Host.Snapshot(1, 1, authority, 1, changed))!.Value;
        Assert.True(candidate.RequiresFullBaseline); Assert.False(candidate.IsPredicting);
        Assert.Empty(result.Steps); Assert.Equal(0, result.ReplayedTicks); Assert.Equal(authority, candidate.Current);
        candidate.Advance(new Host.Input(2, 1, 0)); Assert.Equal(authority, candidate.Current);
        var full = changed ?? baseline;
        using var recovered = new Host(.05f, initial: authority, initialTick: 2, initialInputSequence: 2, collision: full);
        Assert.NotNull(recovered.Receive(new Host.Snapshot(2, 2, authority, 2, full)));
        recovered.Advance(new Host.Input(3, 0, 1));
        Assert.True(recovered.IsPredicting); Assert.True(recovered.Current.Pose.Position.Z > authority.Pose.Position.Z);
    }

    [Fact]
    public void Baseline_rejects_corrupt_headers_counts_shapes_and_duplicate_identities()
    {
        var valid = Wall(true);
        foreach (var offset in new[] { 0, 40, 44, 48, 52 })
        {
            var bytes = valid.Encode(); BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset, 4), int.MaxValue);
            Assert.ThrowsAny<Exception>(() => MobaMovementCollisionBaseline.Decode(bytes));
        }
        var duplicate = new[] { valid.Shapes[0], valid.Shapes[0] };
        Assert.Throws<ArgumentException>(() => new MobaMovementCollisionBaseline(Source, 1, 0, valid.Backend, 4, duplicate));
        Assert.ThrowsAny<Exception>(() => MobaMovementCollisionBaseline.Decode(valid.Encode()[..^1]));
        Assert.ThrowsAny<Exception>(() => MobaMovementCollisionBaseline.Decode([..valid.Encode(), 0]));
        Assert.Throws<ArgumentException>(() => new Host(.05f, collision: new MobaMovementCollisionBaseline(Source, 1, 20, valid.Backend, 4, valid.Shapes)));
        var original = valid.Encode(); var mutable = original.ToArray(); mutable[44] = 99;
        Assert.Equal(original, valid.Encode());
    }

    [Fact]
    public void Version_six_payload_is_generated_roundtrips_and_bounds_arrays_before_allocation()
    {
        var value = new WireStateSyncCollisionMovementPayload { FixedBaselinePayload = [1,2,3],
            Proof = new WireStateSyncMovementProof { Tick = 7, ActorId = 2 }, CollisionBaseline = Wall(true).Encode() };
        var bytes = WireRoomGatewayBinary.Serialize(in value).ToArray();
        var result = WireStateSyncCollisionMovementCodec.Decode(bytes);
        Assert.Equal(7, result.Proof.Tick); Assert.Equal(value.CollisionBaseline, result.CollisionBaseline);
        Assert.Equal(value.FixedBaselinePayload, result.FixedBaselinePayload);
        var oversized = bytes.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(oversized.AsSpan(1, 4), int.MaxValue);
        Assert.ThrowsAny<Exception>(() => WireStateSyncCollisionMovementCodec.Decode(oversized));
        Assert.ThrowsAny<Exception>(() => WireStateSyncCollisionMovementCodec.Decode([..bytes, 1]));
    }

    private static MobaMovementCollisionBaseline Wall(bool grid)
    {
        ICollisionWorld world = grid ? new GridCollisionWorld() : new NaiveCollisionWorld();
        world.Add(Transform3.Identity, ColliderShape.CreateAabb(new Vec3(5, -2, -30), new Vec3(6, 2, 30)), 2);
        return Capture(world);
    }
    private static MobaMovementCollisionBaseline Capture(ICollisionWorld world)
    {
        var source = (ICollisionShapeSnapshotSource)world; var shapes = new List<CollisionShapeState>();
        var revision = source.CaptureShapes(WorldMask, shapes); var options = source.CaptureQueryOptions();
        return new MobaMovementCollisionBaseline(Source, revision, 0, options.BroadphaseType, options.GridCellSize, shapes);
    }
}
