using AbilityKit.Combat.Collision;
using AbilityKit.Combat.Projectile;
using AbilityKit.Combat.Projectile.AreaSweeps;
using AbilityKit.Core.Mathematics;
using AbilityKit.Ability.FrameSync;
using MemoryPack;
using Xunit;

namespace AbilityKit.Combat.Projectile.Tests;

public sealed class AreaArmingAndConsumptionTests
{
    private static AreaSweepCatalog RotationCatalog() => new(new EndpointRotationSweepExtension());

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(true, -1)]
    public void Rotation_sweep_detects_between_poses_and_restores_accepted_targets(bool grid, int direction)
    {
        ICollisionWorld collision = grid ? new GridCollisionWorld() : new NaiveCollisionWorld();
        var pivot = new Vec3(12, 0, -7);
        var sphere = ColliderShape.CreateSphere(Vec3.Zero, .02f);
        var end = Add(4 * direction, 0);
        var late = Add(3.7f * direction, 1.5f);
        var early = Add(1.5f * direction, 3.7f);
        Add(-3 * direction, -3);
        var world = new AreaWorld(collision, RotationCatalog());
        var parameters = new AreaSpawnParams(1, pivot, 5, 8, -1, 1, OverlapShapeKind.Rectangle, Vec3.Forward,
            width: .15f, length: 5, armDelayFrames: 1, rotationSweep: new AreaRotationSweep(90 * direction, 2));
        var area = world.Spawn(parameters, 0, new());
        Assert.Empty(Tick(0));
        Assert.Empty(Tick(1));
        Assert.Equal(early, Assert.Single(Tick(2)).Collider);
        Assert.True(world.TryAcceptEnter(area, 42));
        var checkpoint = world.ExportRollback(2);

        var enters = Tick(3);
        Assert.Equal(new[] { late, end }, enters.Select(evt => evt.Collider));
        Assert.All(enters, evt => Assert.Equal(0, evt.CrossingDirection));
        Assert.False(world.TryAcceptEnter(area, 42));
        Assert.True(world.TryAcceptEnter(area, 43));
        var settled = world.ExportRollback(3);
        world.ImportRollback(checkpoint);
        Assert.Equal(enters, Tick(3));
        Assert.False(world.TryAcceptEnter(area, 42));
        Assert.True(world.TryAcceptEnter(area, 43));
        Assert.Equal(settled, world.ExportRollback(3));
        Assert.Empty(Tick(4));

        ColliderId Add(float offsetX, float offsetZ) => collision.Add(
            new Transform3(pivot + new Vec3(offsetX, 0, offsetZ), Quat.Identity, Vec3.One), sphere, 0);

        List<AreaEnterEvent> Tick(int frame)
        {
            var events = new List<AreaEnterEvent>();
            var stays = new List<AreaStayEvent>();
            world.Tick(frame, events, stays, new(), new());
            if (frame == 2) Assert.Empty(stays);
            return events;
        }
    }

    [Fact]
    public void Rotation_sweep_interpolates_a_followed_pivot_without_rotating_its_offset()
    {
        var collision = new GridCollisionWorld();
        var target = collision.Add(new Transform3(new Vec3(3.8f, 0, 2.8f), Quat.Identity, Vec3.One),
            ColliderShape.CreateSphere(Vec3.Zero, .02f), 0);
        var world = new AreaWorld(collision, RotationCatalog());
        var provider = new MutablePositionProvider { Position = new Vec3(-1, 0, 0) };
        world.SetTrackingTargetProvider(provider);
        world.Spawn(new AreaSpawnParams(1, Vec3.Zero, 5, 4, -1, 0, OverlapShapeKind.Rectangle, Vec3.Forward,
            width: .15f, length: 5, followOwner: true, sweepExtension: new AreaRotationSweep(90, 1).ToDefinition()), 0, new());
        var enters = new List<AreaEnterEvent>();
        world.Tick(0, enters, new(), new(), new());
        Assert.Empty(enters);
        provider.Position = new Vec3(1, 0, 0);
        world.Tick(1, enters, new(), new(), new());
        Assert.Equal(target, Assert.Single(enters).Collider);
    }

    [Fact]
    public void Rotation_sweep_rejects_a_center_pivot_and_growth_before_allocating()
    {
        var world = new AreaWorld(new GridCollisionWorld(), RotationCatalog());
        var rotation = new AreaRotationSweep(120, 4);
        var baseline = world.ExportRollback(0);
        foreach (var centerPivot in new[] { false, true })
        {
            var parameters = new AreaSpawnParams(1, Vec3.Zero, 4, 8, -1, 0, OverlapShapeKind.Rectangle,
                width: 2, length: 4, anchorAtOrigin: !centerPivot,
                rectangleGrowth: centerPivot ? default : new AreaRectangleGrowth(1, 2, 4), rotationSweep: rotation);
            Assert.Throws<InvalidOperationException>(() => world.Spawn(parameters, 0, new()));
        }
        Assert.Equal(baseline, world.ExportRollback(0));
    }

    [Fact]
    public void Sweep_extension_requires_world_installation_and_rejects_an_unknown_version()
    {
        var collision = new GridCollisionWorld();
        var installed = new AreaWorld(collision, RotationCatalog());
        var uninstalled = new AreaWorld(collision);
        var parameters = new AreaSpawnParams(1, Vec3.Zero, 4, 8, -1, 0, OverlapShapeKind.Rectangle,
            width: 2, length: 4, rotationSweep: new AreaRotationSweep(120, 4));
        installed.Spawn(parameters, 0, new());
        Assert.Contains("Missing Area sweep extension", Assert.Throws<InvalidOperationException>(() => uninstalled.Spawn(parameters, 0, new())).Message);
        var before = uninstalled.ExportRollback(0);
        Assert.Contains("Missing Area sweep extension", Assert.Throws<InvalidOperationException>(() =>
            uninstalled.ImportRollback(installed.ExportRollback(0))).Message);
        Assert.Equal(before, uninstalled.ExportRollback(0));
        var occupied = installed.ExportRollback(0);
        var extension = new EndpointRotationSweepExtension();
        var definition = parameters.RotationSweep.ToDefinition();
        var newer = new AreaSweepDefinition(definition.Key, definition.Version + 1, definition.Payload);
        var invalid = new AreaSpawnParams(1, Vec3.Zero, 4, 8, -1, 0, OverlapShapeKind.Rectangle,
            width: 2, length: 4, sweepExtension: newer);
        Assert.Throws<InvalidOperationException>(() => installed.Spawn(invalid, 0, new()));
        Assert.Equal(occupied, installed.ExportRollback(0));
        Assert.Throws<ArgumentException>(() => new AreaSweepCatalog(extension, extension));
    }

    [Fact]
    public void Version_seven_rotation_restores_through_the_installed_extension()
    {
        var item = new AreaSnapshotItem(1, 1, 0, 0, 0, Bits(5), Bits(5), 0, (int)OverlapShapeKind.Rectangle,
            0, 0, Bits(1), 0, Bits(.15f), Bits(5), 1, 7, -1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0,
            Array.Empty<int>(), sweepReady: true, rotationYaw: Bits(90), rotationDurationFrames: 2,
            rotationElapsedFrames: 1, rotationClaims: new[] { 42 });
        var payload = MemoryPackSerializer.Serialize(new AreaWorldSnapshot(7, 2, 2, new[] { item }));
        var collision = new GridCollisionWorld();
        var collider = collision.Add(new Transform3(new Vec3(4, 0, 0), Quat.Identity, Vec3.One), ColliderShape.CreateSphere(Vec3.Zero, .02f), 0);
        var restored = new AreaWorld(collision, RotationCatalog());
        restored.ImportRollback(payload);
        Assert.False(restored.TryAcceptEnter(new AreaId(1), 42));
        var enters = new List<AreaEnterEvent>();
        restored.Tick(3, enters, new(), new(), new());
        Assert.Equal(collider, Assert.Single(enters).Collider);
        var current = AreaWorld.ReadRollbackSnapshot(restored.ExportRollback(3));
        Assert.Equal(8, current.Version);
        Assert.Equal(2, Assert.Single(current.Items).SweepElapsedFrames);

        static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
    }

    [Theory]
    [InlineData(false, false, false, 2)]
    [InlineData(true, false, false, 2)]
    [InlineData(false, true, false, 1)]
    [InlineData(true, true, false, 1)]
    [InlineData(false, true, true, 1)]
    [InlineData(true, true, true, 1)]
    public void Rectangle_growth_keeps_the_configured_anchor_and_replays_the_same_enters(
        bool grid, bool frontAnchor, bool rotatedAndOffset, int forwardEnterFrame)
    {
        ICollisionWorld collision = grid ? new GridCollisionWorld() : new NaiveCollisionWorld();
        var anchor = rotatedAndOffset ? new Vec3(12, 0, -7) : Vec3.Zero;
        var direction = rotatedAndOffset ? new Vec3(0.6f, 0, 0.8f) : Vec3.Forward;
        var right = new Vec3(direction.Z, 0, -direction.X);
        var sphere = ColliderShape.CreateSphere(Vec3.Zero, .05f);
        var forward = collision.Add(new Transform3(anchor + direction * 2.8f, Quat.Identity, Vec3.One), sphere, 0);
        var side = collision.Add(new Transform3(anchor + right * 2.8f, Quat.Identity, Vec3.One), sphere, 0);
        var behind = collision.Add(new Transform3(anchor - direction * 2.8f, Quat.Identity, Vec3.One), sphere, 0);
        var world = new AreaWorld(collision);
        var parameters = new AreaSpawnParams(1, Vec3.Zero, 10, 10, -1, 0, OverlapShapeKind.Rectangle, direction,
            width: 6, length: 6, anchorAtOrigin: frontAnchor, rectangleGrowth: new AreaRectangleGrowth(2, 2, 2));
        world.Spawn(parameters.WithCenter(anchor), 0, new());
        Assert.Empty(Tick(0));
        var checkpoint = world.ExportRollback(0);

        var actual = Tick(1).Concat(Tick(2)).ToArray();
        Assert.Equal(forwardEnterFrame, Assert.Single(actual, evt => evt.Collider == forward).Frame);
        Assert.Equal(2, Assert.Single(actual, evt => evt.Collider == side).Frame);
        Assert.Equal(!frontAnchor, actual.Any(evt => evt.Collider == behind));
        Assert.All(actual, evt => Assert.Equal(0, evt.CrossingDirection));
        var settled = world.ExportRollback(2);
        world.ImportRollback(checkpoint);
        Assert.Equal(actual, Tick(1).Concat(Tick(2)).ToArray());
        Assert.Equal(settled, world.ExportRollback(2));
        Assert.Empty(Tick(3));

        List<AreaEnterEvent> Tick(int frame)
        {
            var enters = new List<AreaEnterEvent>();
            world.Tick(frame, enters, new(), new(), new());
            return enters;
        }
    }

    [Fact]
    public void Rectangle_growth_rejects_sweep_before_allocating_an_area()
    {
        var world = new AreaWorld(new GridCollisionWorld());
        var parameters = new AreaSpawnParams(1, Vec3.Zero, 10, 10, -1, 0, OverlapShapeKind.Rectangle, Vec3.Forward,
            width: 6, length: 6, boundarySweep: true, rectangleGrowth: new AreaRectangleGrowth(2, 2, 2));
        var before = world.ExportRollback(0);
        var events = new List<AreaSpawnEvent>();
        Assert.Throws<InvalidOperationException>(() => world.Spawn(parameters, 0, events));
        Assert.Empty(events);
        Assert.Equal(before, world.ExportRollback(0));
    }

    [Theory]
    [InlineData(OverlapShapeKind.Sector, false)]
    [InlineData(OverlapShapeKind.Rectangle, false)]
    [InlineData(OverlapShapeKind.Ring, false)]
    [InlineData(OverlapShapeKind.Rectangle, true)]
    public void Shape_preflight_spawn_and_direct_import_reject_before_writing(OverlapShapeKind shape, bool sweep)
    {
        var parameters = ShapeArea(shape, sweep);
        var source = new AreaWorld(new GridCollisionWorld());
        source.Spawn(parameters, 0, new());
        var collision = new BoundsOnlyCollisionWorld();
        using var target = new ProjectileService(new TestCollisionService(collision));
        var frame = new FrameIndex(0);
        var before = target.ExportRollback(frame);

        Assert.False(target.TryValidateAreaSpawn(shape, sweep, out var rejection));
        Assert.Contains("IShapeOverlapCollisionWorld", rejection);
        Assert.Equal(rejection, Assert.Throws<InvalidOperationException>(() => target.SpawnArea(parameters, 0)).Message);
        Assert.Equal(before, target.ExportRollback(frame));
        Assert.Equal(0, target.PendingNotificationCount);

        Assert.True(target.TryValidateAreaSpawn(OverlapShapeKind.Circle, false, out _));
        Assert.Equal(1, target.SpawnArea(ShapeArea(OverlapShapeKind.Circle, false), 0).Value);
        var world = new AreaWorld(collision);
        world.Spawn(ShapeArea(OverlapShapeKind.Circle, false), 0, new());
        var original = world.ExportRollback(0);
        Assert.Equal(rejection, Assert.Throws<InvalidOperationException>(() => world.ImportRollback(source.ExportRollback(0))).Message);
        Assert.Equal(original, world.ExportRollback(0));
    }

    [Fact]
    public void Area_rollback_rejects_sweep_without_bounds_before_replacing_the_live_world()
    {
        var source = new AreaWorld(new NaiveCollisionWorld());
        source.Spawn(SweepArea(), 0, new());

        var target = new AreaWorld(new MutableCollisionWorld());
        var area = target.Spawn(new AreaSpawnParams(7, Vec3.Zero, 2, 10, -1, 0,
            rootContextId: 12, groupKey: 4, claimTargetsWithinGroup: true), 0, new());
        Assert.True(target.TryAcceptEnter(area, 8));
        var before = target.ExportRollback(0);

        Assert.Contains("authoritative collider bounds", Assert.Throws<InvalidOperationException>(
            () => target.ImportRollback(source.ExportRollback(0))).Message);
        Assert.Equal(before, target.ExportRollback(0));
        Assert.False(target.TryAcceptEnter(area, 8));
    }

    [Fact]
    public void Area_rollback_rejects_non_rectangular_sweep_even_with_bounds()
    {
        var invalidSweep = new AreaSnapshotItem(id: 1, ownerId: 1, centerX: 0, centerY: 0, centerZ: 0,
            radius: BitConverter.SingleToInt32Bits(2), maxRadius: BitConverter.SingleToInt32Bits(2), radiusGrowth: 0,
            shapeKind: (int)OverlapShapeKind.Circle, forwardX: 0, forwardY: 0, forwardZ: BitConverter.SingleToInt32Bits(1),
            halfAngle: 0, width: 0, length: 0, anchorAtOrigin: 0, lifetimeFramesLeft: 10, layerMask: -1,
            stayIntervalFrames: 0, nextStayFrame: 0, armFrame: 0, isArmed: 1, consumeOnFirstEnter: 0, enterConsumed: 0,
            followOwner: 0, followOffsetX: 0, followOffsetY: 0, followOffsetZ: 0, followActorId: 0, overlaps: [],
            boundarySweep: true);
        var payload = MemoryPackSerializer.Serialize(new AreaWorldSnapshot(5, 0, 2, [invalidSweep]));
        var target = new AreaWorld(new NaiveCollisionWorld());
        var before = target.ExportRollback(0);

        Assert.Contains("requires a Rectangle", Assert.Throws<InvalidOperationException>(
            () => target.ImportRollback(payload)).Message);
        Assert.Equal(before, target.ExportRollback(0));
    }

    [Theory]
    [InlineData(true, "authoritative collider bounds")]
    [InlineData(false, "IShapeOverlapCollisionWorld")]
    public void Projectile_rollback_preflight_and_import_reject_unsupported_shape_before_writing(bool sweep, string rejection)
    {
        var frame = new FrameIndex(0);
        using var source = new ProjectileService(new TestCollisionService(new NaiveCollisionWorld()));
        source.SpawnArea(ShapeArea(OverlapShapeKind.Rectangle, sweep), frame.Value);
        var payload = source.ExportRollback(frame);
        Assert.Equal(sweep, Assert.Single(ProjectileRollbackProvider.ReadAreaSnapshot(payload, frame).Items).BoundarySweep);

        using var target = new ProjectileService(new TestCollisionService(new MutableCollisionWorld()));
        var targetArea = target.SpawnArea(new AreaSpawnParams(7, Vec3.Zero, 2, 10, -1, 0), frame.Value);
        target.Spawn(ProjectileScheduleRollbackTests.Spawn());
        var schedule = target.ScheduleEmit(new SingleShotPattern(), ProjectileScheduleRollbackTests.Spawn(),
            ProjectileScheduleParams.Once(2));
        var before = target.ExportRollback(frame);
        var pending = target.PendingNotificationCount;
        Assert.True(pending > 0);
        var provider = new ProjectileRollbackProvider(target);

        Assert.Contains(rejection, Assert.Throws<InvalidOperationException>(
            () => provider.ValidateImport(frame, payload)).Message);
        Assert.Equal(before, target.ExportRollback(frame));
        Assert.Equal(pending, target.PendingNotificationCount);
        Assert.Contains(rejection, Assert.Throws<InvalidOperationException>(
            () => provider.Import(frame, payload)).Message);
        Assert.Equal(before, target.ExportRollback(frame));
        Assert.True(target.HasSchedule(schedule));
        Assert.Equal(pending, target.PendingNotificationCount);
        var spawns = new List<AreaSpawnEvent>();
        target.DrainAreaSpawnEvents(spawns);
        Assert.Equal(targetArea, Assert.Single(spawns).Area);
    }

    [Theory]
    [InlineData(true, "authoritative collider bounds")]
    [InlineData(false, "IShapeOverlapCollisionWorld")]
    public void Local_area_cut_rejects_candidate_without_required_shape_capabilities(bool sweep, string rejection)
    {
        var frame = new FrameIndex(0);
        using var source = new ProjectileService(new TestCollisionService(new NaiveCollisionWorld()));
        var area = source.SpawnArea(ShapeArea(OverlapShapeKind.Rectangle, sweep), frame.Value);
        source.DrainAreaSpawnEvents(new());
        var metadata = new Dictionary<int, (int Owner, int LayerMask, long RootContext, int? ClaimGroup)>
            { [area.Value] = (1, -1, 0, null) };
        var noBindings = new Dictionary<int, int>();
        var cut = source.CaptureLocalAreaCut(frame, metadata, noBindings, actor => actor == 1);
        using var target = new ProjectileService(new TestCollisionService(new MutableCollisionWorld()));
        var before = target.ExportRollback(frame);

        Assert.Contains(rejection, Assert.Throws<InvalidOperationException>(
            () => target.RestoreLocalAreaCut(frame, cut, noBindings)).Message);
        Assert.Equal(before, target.ExportRollback(frame));
        Assert.Equal(0, target.PendingNotificationCount);

        using var compatible = new ProjectileService(new TestCollisionService(new NaiveCollisionWorld()));
        compatible.RestoreLocalAreaCut(frame, cut, noBindings);
        Assert.Equal(source.ExportRollback(frame), compatible.ExportRollback(frame));
        Assert.Equal(0, compatible.PendingNotificationCount);
    }

    private static AreaSpawnParams SweepArea() => ShapeArea(OverlapShapeKind.Rectangle, true);

    private static AreaSpawnParams ShapeArea(OverlapShapeKind shape, bool sweep) => new(1, Vec3.Zero, 4, 10, -1, 0,
        shape, Vec3.Forward, halfAngleDeg: 30, width: 1, length: 4, innerRadius: 1, boundarySweep: sweep);

    [Fact]
    public void Cancel_removes_area_without_emitting_expire_event()
    {
        var collision = new MutableCollisionWorld();
        var world = new AreaWorld(collision);
        var spawnEvents = new List<AreaSpawnEvent>();
        var expires = new List<AreaExpireEvent>();
        var center = Vec3.Zero;
        var parameters = new AreaSpawnParams(7, in center, 2, 10, -1, 0);
        var areaId = world.Spawn(in parameters, 1, spawnEvents);

        Assert.True(world.Cancel(areaId));
        Assert.False(world.Cancel(areaId));
        Assert.Equal(0, world.ActiveCount);
        Assert.Empty(expires);
    }

    [Fact]
    public void DelayedArea_DoesNotEnterBeforeArm_ThenEntersForTargetAlreadyInside()
    {
        var collision = new MutableCollisionWorld(new ColliderId(7));
        var world = new AreaWorld(collision);
        var spawnEvents = new List<AreaSpawnEvent>();
        var enters = new List<AreaEnterEvent>();
        var stays = new List<AreaStayEvent>();
        var exits = new List<AreaExitEvent>();
        var expires = new List<AreaExpireEvent>();
        var center = Vec3.Zero;
        var parameters = new AreaSpawnParams(1, in center, 3, 10, -1, 0, armDelayFrames: 2);
        var areaId = world.Spawn(in parameters, 0, spawnEvents);

        world.Tick(0, enters, stays, exits, expires);
        world.Tick(1, enters, stays, exits, expires);
        Assert.Empty(enters);

        world.Tick(2, enters, stays, exits, expires);
        Assert.Single(enters);
        Assert.Equal(new ColliderId(7), enters[0].Collider);
    }

    [Fact]
    public void OneShotArea_ConsumesOnlyFirstEnter_AndRemainsActiveUntilExplicitDespawn()
    {
        var collision = new MutableCollisionWorld(new ColliderId(9), new ColliderId(3));
        var world = new AreaWorld(collision);
        var spawnEvents = new List<AreaSpawnEvent>();
        var enters = new List<AreaEnterEvent>();
        var stays = new List<AreaStayEvent>();
        var exits = new List<AreaExitEvent>();
        var expires = new List<AreaExpireEvent>();
        var center = Vec3.Zero;
        var parameters = new AreaSpawnParams(1, in center, 3, 10, -1, 0, consumeOnFirstEnter: true);
        var areaId = world.Spawn(in parameters, 0, spawnEvents);
        var stageStates = new List<AreaStageState>();
        world.CopyStageStates(stageStates);
        Assert.False(Assert.Single(stageStates).EnterConsumed);

        world.Tick(0, enters, stays, exits, expires);
        Assert.Equal(2, enters.Count);
        var acceptedEffects = 0;
        foreach (var _ in enters)
        {
            if (world.TryConsumeEnter(areaId)) acceptedEffects++;
        }
        Assert.Equal(1, acceptedEffects);
        enters.Clear();
        world.Tick(1, enters, stays, exits, expires);
        Assert.Empty(enters);
        Assert.Equal(1, world.ActiveCount);
        world.CopyStageStates(stageStates);
        var consumed = Assert.Single(stageStates);
        Assert.Equal(areaId, consumed.Id);
        Assert.True(consumed.EnterConsumed);
        Assert.True(world.Cancel(areaId));
        world.CopyStageStates(stageStates);
        Assert.Empty(stageStates);
    }

    [Fact]
    public void GroupClaim_RejectsRepeatedTargetWithoutConsumingNextArea()
    {
        var collision = new MutableCollisionWorld(new ColliderId(7));
        var world = new AreaWorld(collision);
        var spawnEvents = new List<AreaSpawnEvent>();
        var enters = new List<AreaEnterEvent>();
        var stays = new List<AreaStayEvent>();
        var exits = new List<AreaExitEvent>();
        var expires = new List<AreaExpireEvent>();
        var center = Vec3.Zero;
        var parameters = new AreaSpawnParams(1, in center, 3, 10, -1, 0,
            consumeOnFirstEnter: true, rootContextId: 55, groupKey: 1, claimTargetsWithinGroup: true);
        var firstArea = world.Spawn(in parameters, 0, spawnEvents);
        var secondArea = world.Spawn(in parameters, 0, spawnEvents);

        world.Tick(0, enters, stays, exits, expires);
        Assert.Equal(2, enters.Count);
        Assert.True(world.TryAcceptEnter(firstArea, 7));
        Assert.False(world.TryAcceptEnter(secondArea, 7));

        enters.Clear();
        collision.SetOverlaps(new ColliderId(8));
        world.Tick(1, enters, stays, exits, expires);
        Assert.Single(enters);
        Assert.Equal(new ColliderId(8), enters[0].Collider);
        Assert.True(world.TryAcceptEnter(secondArea, 8));
        Assert.Equal(2, world.ActiveCount);
    }

    [Fact]
    public void GroupClaim_AllowsOneAreaToAffectMultipleDistinctTargets()
    {
        var world = new AreaWorld(new MutableCollisionWorld());
        var spawnEvents = new List<AreaSpawnEvent>();
        var center = Vec3.Zero;
        var parameters = new AreaSpawnParams(1, in center, 3, 10, -1, 0,
            rootContextId: 55, groupKey: 1, claimTargetsWithinGroup: true);
        var area = world.Spawn(in parameters, 0, spawnEvents);

        Assert.True(world.TryAcceptEnter(area, 7));
        Assert.True(world.TryAcceptEnter(area, 8));
        Assert.False(world.TryAcceptEnter(area, 7));
        Assert.Equal(1, world.ActiveCount);
    }

    [Fact]
    public void GroupClaim_SameFrameCollisionUsesStableAreaOrderAndKeepsOtherAreaAvailable()
    {
        var collision = new MutableCollisionWorld(new ColliderId(7));
        var world = new AreaWorld(collision);
        var spawnEvents = new List<AreaSpawnEvent>();
        var enters = new List<AreaEnterEvent>();
        var stays = new List<AreaStayEvent>();
        var exits = new List<AreaExitEvent>();
        var expires = new List<AreaExpireEvent>();
        var center = Vec3.Zero;
        var parameters = new AreaSpawnParams(1, in center, 3, 10, -1, 0,
            consumeOnFirstEnter: true, rootContextId: 55, groupKey: 1, claimTargetsWithinGroup: true);
        var lowerAreaId = world.Spawn(in parameters, 0, spawnEvents);
        var higherAreaId = world.Spawn(in parameters, 0, spawnEvents);

        world.Tick(0, enters, stays, exits, expires);
        enters.Sort((left, right) =>
        {
            var areaOrder = left.Area.Value.CompareTo(right.Area.Value);
            return areaOrder != 0 ? areaOrder : left.Collider.Value.CompareTo(right.Collider.Value);
        });

        Assert.Equal(2, enters.Count);
        Assert.Equal(lowerAreaId, enters[0].Area);
        Assert.Equal(higherAreaId, enters[1].Area);
        Assert.True(world.TryAcceptEnter(enters[0].Area, 7));
        Assert.False(world.TryAcceptEnter(enters[1].Area, 7));
        Assert.True(world.TryAcceptEnter(higherAreaId, 8));
    }

    [Fact]
    public void GroupClaim_RequiresValidRootAndPositiveKey_AndRejectsInvalidTargets()
    {
        var collision = new MutableCollisionWorld();
        var world = new AreaWorld(collision);
        var spawnEvents = new List<AreaSpawnEvent>();
        var center = Vec3.Zero;
        var missingRoot = new AreaSpawnParams(1, in center, 3, 10, -1, 0,
            consumeOnFirstEnter: true, groupKey: 1, claimTargetsWithinGroup: true);
        var missingKey = new AreaSpawnParams(1, in center, 3, 10, -1, 0,
            consumeOnFirstEnter: true, rootContextId: 55, claimTargetsWithinGroup: true);

        Assert.Throws<ArgumentOutOfRangeException>(() => world.Spawn(in missingRoot, 0, spawnEvents));
        Assert.Throws<ArgumentOutOfRangeException>(() => world.Spawn(in missingKey, 0, spawnEvents));

        var valid = new AreaSpawnParams(1, in center, 3, 10, -1, 0,
            rootContextId: 55, groupKey: 1, claimTargetsWithinGroup: true);
        var area = world.Spawn(in valid, 0, spawnEvents);
        Assert.False(world.TryAcceptEnter(area, 0));
        Assert.False(world.TryAcceptEnter(area, -1));
        Assert.True(world.TryAcceptEnter(area, 7));
    }

    [Fact]
    public void GroupClaims_AreIsolatedByKeyAndRestoredByRollback()
    {
        var collision = new MutableCollisionWorld(new ColliderId(7));
        var world = new AreaWorld(collision);
        var spawnEvents = new List<AreaSpawnEvent>();
        var enters = new List<AreaEnterEvent>();
        var stays = new List<AreaStayEvent>();
        var exits = new List<AreaExitEvent>();
        var expires = new List<AreaExpireEvent>();
        var center = Vec3.Zero;
        var groupOne = new AreaSpawnParams(1, in center, 3, 10, -1, 0,
            consumeOnFirstEnter: true, rootContextId: 55, groupKey: 1, claimTargetsWithinGroup: true);
        var groupTwo = new AreaSpawnParams(1, in center, 3, 10, -1, 0,
            consumeOnFirstEnter: true, rootContextId: 55, groupKey: 2, claimTargetsWithinGroup: true);
        var firstArea = world.Spawn(in groupOne, 0, spawnEvents);
        var secondArea = world.Spawn(in groupOne, 0, spawnEvents);
        var independentArea = world.Spawn(in groupTwo, 0, spawnEvents);
        world.Tick(0, enters, stays, exits, expires);
        Assert.True(world.TryAcceptEnter(firstArea, 7));

        var snapshot = world.ExportRollback(0);
        var restored = new AreaWorld(collision);
        restored.ImportRollback(snapshot);
        Assert.False(restored.TryAcceptEnter(secondArea, 7));
        Assert.True(restored.TryAcceptEnter(independentArea, 7));
    }

    [Fact]
    public void Rollback_preserves_enter_order_after_swap_back_removal()
    {
        var collision = new MutableCollisionWorld(new ColliderId(7));
        var world = new AreaWorld(collision);
        var parameters = new AreaSpawnParams(1, Vec3.Zero, 3, 10, -1, 0);
        var spawns = new List<AreaSpawnEvent>();
        var removed = world.Spawn(in parameters, 0, spawns);
        var earlier = world.Spawn(in parameters, 0, spawns);
        var later = world.Spawn(in parameters, 0, spawns);
        Assert.True(world.Cancel(removed));
        var checkpoint = world.ExportRollback(0);
        var enters = new List<AreaEnterEvent>();

        world.Tick(1, enters, new(), new(), new());
        Assert.Equal(new[] { later, earlier }, enters.ConvertAll(entry => entry.Area));

        world.ImportRollback(checkpoint);
        Assert.Equal(checkpoint, world.ExportRollback(0));
        enters.Clear();
        world.Tick(1, enters, new(), new(), new());
        Assert.Equal(new[] { later, earlier }, enters.ConvertAll(entry => entry.Area));
    }

    [Fact]
    public void GroupClaims_AreClearedAfterLastAreaIsRemoved()
    {
        var collision = new MutableCollisionWorld(new ColliderId(7));
        var world = new AreaWorld(collision);
        var spawnEvents = new List<AreaSpawnEvent>();
        var expires = new List<AreaExpireEvent>();
        var center = Vec3.Zero;
        var parameters = new AreaSpawnParams(1, in center, 3, 10, -1, 0,
            consumeOnFirstEnter: true, rootContextId: 55, groupKey: 1, claimTargetsWithinGroup: true);
        var firstArea = world.Spawn(in parameters, 0, spawnEvents);
        var secondArea = world.Spawn(in parameters, 0, spawnEvents);

        Assert.True(world.TryAcceptEnter(firstArea, 7));
        Assert.True(world.Despawn(firstArea, 1, expires));
        Assert.False(world.TryAcceptEnter(secondArea, 7));
        Assert.True(world.Despawn(secondArea, 1, expires));

        var nextCastArea = world.Spawn(in parameters, 2, spawnEvents);
        Assert.True(world.TryAcceptEnter(nextCastArea, 7));
    }

    [Fact]
    public void DefaultArea_AllowsReenterAfterExit()
    {
        var collision = new MutableCollisionWorld(new ColliderId(4));
        var world = new AreaWorld(collision);
        var spawnEvents = new List<AreaSpawnEvent>();
        var enters = new List<AreaEnterEvent>();
        var stays = new List<AreaStayEvent>();
        var exits = new List<AreaExitEvent>();
        var expires = new List<AreaExpireEvent>();
        var center = Vec3.Zero;
        var parameters = new AreaSpawnParams(1, in center, 3, 10, -1, 0);
        world.Spawn(in parameters, 0, spawnEvents);
        world.Tick(0, enters, stays, exits, expires);
        Assert.Single(enters);

        collision.SetOverlaps();
        world.Tick(1, enters, stays, exits, expires);
        collision.SetOverlaps(new ColliderId(4));
        world.Tick(2, enters, stays, exits, expires);
        Assert.Equal(2, enters.Count);
    }

    [Fact]
    public void Snapshot_RestoresDelayedArmConsumptionOverlapAndIdAllocator()
    {
        var collision = new MutableCollisionWorld(new ColliderId(7));
        var world = new AreaWorld(collision);
        var spawnEvents = new List<AreaSpawnEvent>();
        var enters = new List<AreaEnterEvent>();
        var stays = new List<AreaStayEvent>();
        var exits = new List<AreaExitEvent>();
        var expires = new List<AreaExpireEvent>();
        var center = Vec3.Zero;
        var parameters = new AreaSpawnParams(1, in center, 3, 10, -1, 0, armDelayFrames: 2, consumeOnFirstEnter: true);
        var id = world.Spawn(in parameters, 0, spawnEvents);
        world.Tick(0, enters, stays, exits, expires);
        var snapshot = world.ExportRollback(0);

        var restored = new AreaWorld(collision);
        restored.ImportRollback(snapshot);
        enters.Clear();
        restored.Tick(1, enters, stays, exits, expires);
        Assert.Empty(enters);
        restored.Tick(2, enters, stays, exits, expires);
        Assert.Single(enters);
        Assert.Equal(id, enters[0].Area);
        Assert.True(restored.TryConsumeEnter(id));
        enters.Clear();
        restored.Tick(3, enters, stays, exits, expires);
        Assert.Empty(enters);

        var nextId = restored.Spawn(in parameters, 4, spawnEvents);
        Assert.Equal(id.Value + 1, nextId.Value);
    }

    [Fact]
    public void ProjectileRollbackProvider_RestoresAreaStateThroughServicePayload()
    {
        var collision = new MutableCollisionWorld(new ColliderId(7));
        var service = new ProjectileService(new TestCollisionService(collision));
        var provider = new ProjectileRollbackProvider(service);
        var spawnEvents = new List<AreaSpawnEvent>();
        var enters = new List<AreaEnterEvent>();
        var stays = new List<AreaStayEvent>();
        var exits = new List<AreaExitEvent>();
        var expires = new List<AreaExpireEvent>();
        var center = Vec3.Zero;
        var parameters = new AreaSpawnParams(1, in center, 3, 10, -1, 0, armDelayFrames: 2, consumeOnFirstEnter: true);
        var areaId = service.SpawnArea(in parameters, 0);
        var frame = new FrameIndex(0);
        var payload = provider.Export(frame);

        service.Tick(1, 1f / 60f);
        service.DrainAreaEnterEvents(enters);
        Assert.Empty(enters);
        provider.Import(frame, payload);

        service.Tick(1, 1f / 60f);
        service.DrainAreaEnterEvents(enters);
        Assert.Empty(enters);
        service.Tick(2, 1f / 60f);
        service.DrainAreaEnterEvents(enters);
        Assert.Single(enters);
        Assert.Equal(areaId, enters[0].Area);
        Assert.True(service.TryConsumeAreaEnter(areaId));

        var nextAreaId = service.SpawnArea(in parameters, 3);
        Assert.Equal(areaId.Value + 1, nextAreaId.Value);
    }

    [Fact]
    public void FollowingArea_TracksActorOffsetAndRestoresAnchorThroughRollback()
    {
        var collision = new MutableCollisionWorld();
        var world = new AreaWorld(collision);
        var positions = new MutablePositionProvider { Position = new Vec3(10, 0, 0) };
        world.SetTrackingTargetProvider(positions);
        var spawnEvents = new List<AreaSpawnEvent>();
        var enters = new List<AreaEnterEvent>();
        var stays = new List<AreaStayEvent>();
        var exits = new List<AreaExitEvent>();
        var expires = new List<AreaExpireEvent>();
        var center = new Vec3(12, 1, 0);
        var parameters = new AreaSpawnParams(1, in center, 3, 10, -1, 0, followOwner: true);
        var id = world.Spawn(in parameters, 0, spawnEvents);

        positions.Position = new Vec3(20, 0, 0);
        world.Tick(1, enters, stays, exits, expires);
        Assert.Equal(new Vec3(22, 1, 0), collision.LastQueriedCenter);

        var snapshot = world.ExportRollback(1);
        var restored = new AreaWorld(collision);
        restored.SetTrackingTargetProvider(positions);
        restored.ImportRollback(snapshot);
        positions.Position = new Vec3(30, 0, 0);
        restored.Tick(2, enters, stays, exits, expires);
        Assert.Equal(new Vec3(32, 1, 0), collision.LastQueriedCenter);
        Assert.Empty(expires);

        positions.Available = false;
        restored.Tick(3, enters, stays, exits, expires);
        Assert.Equal(0, restored.ActiveCount);
        Assert.Single(expires);
        Assert.Equal(id, expires[0].Area);
    }

    private class MutableCollisionWorld : ICollisionWorld
    {
        private readonly List<ColliderId> _overlaps = new();
        public MutableCollisionWorld(params ColliderId[] overlaps) => SetOverlaps(overlaps);
        public Vec3 LastQueriedCenter { get; private set; }
        public void SetOverlaps(params ColliderId[] overlaps)
        {
            _overlaps.Clear();
            _overlaps.AddRange(overlaps);
        }
        public ColliderId Add(in Transform3 transform, in ColliderShape localShape, int layerId) => throw new NotSupportedException();
        public bool Remove(ColliderId id) => throw new NotSupportedException();
        public bool UpdateTransform(ColliderId id, in Transform3 transform) => throw new NotSupportedException();
        public bool UpdateShape(ColliderId id, in ColliderShape localShape) => throw new NotSupportedException();
        public bool UpdateLayer(ColliderId id, int layerId) => throw new NotSupportedException();
        public bool Update(ColliderId id, in Transform3 transform, in ColliderShape localShape) => throw new NotSupportedException();
        public bool Raycast(in Ray3 ray, float maxDistance, in LayerFilter filter, out RaycastHit hit) { hit = default; return false; }
        public int OverlapSphere(in Sphere sphere, in LayerFilter filter, List<ColliderId> results)
        {
            LastQueriedCenter = sphere.Center;
            results.AddRange(_overlaps);
            return _overlaps.Count;
        }
        public bool ShouldCollide(int layerA, int layerB) => true;
        public bool GetLayer(ColliderId id, out int layerId) { layerId = 0; return true; }
    }

    private sealed class BoundsOnlyCollisionWorld : MutableCollisionWorld, IColliderBoundsSource
    {
        public void CopyColliderBounds(List<ColliderBounds> results) { }
    }

    private sealed class MutablePositionProvider : IProjectileTrackingTargetProvider
    {
        public Vec3 Position;
        public bool Available = true;
        public bool TryGetTrackingTargetPosition(int targetActorId, out Vec3 position)
        {
            position = Position;
            return Available && targetActorId > 0;
        }
        public void Dispose() { }
    }

    private sealed class TestCollisionService : ICollisionService
    {
        public TestCollisionService(ICollisionWorld world) => World = world;
        public ICollisionWorld World { get; }
        public void Dispose() { }
    }
}
