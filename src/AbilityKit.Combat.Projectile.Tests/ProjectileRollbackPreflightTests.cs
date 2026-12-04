using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.World.DI;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Mathematics;
using MemoryPack;
using Xunit;

namespace AbilityKit.Combat.Projectile.Tests;

public sealed class ProjectileRollbackPreflightTests
{
    [Theory]
    [InlineData(3f, 1)]
    [InlineData(9f, 7)]
    public void Straight_flight_values_rebuild_an_independent_service_and_match_each_future_tick(float speed, int lifetime)
    {
        const int mask = 1 << 24;
        using var sourceCollision = new CollisionService();
        using var targetCollision = new CollisionService();
        using var source = new ProjectileService(sourceCollision);
        using var target = new ProjectileService(targetCollision);
        var spawn = new ProjectileSpawnParams(1, 17, 0, 1, 0, new Vec3(2, 3, 4), new Vec3(3, 0, 4),
            speed, 0, 0f, 0f, lifetime, 30f, mask, ColliderId.Invalid);
        var id = source.Spawn(in spawn);
        source.Tick(1, .0625f);
        DrainNotifications(source);
        var frame = new FrameIndex(1);
        var cut = source.CaptureLocalFlightCut(frame, mask);
        var values = ProjectileService.ExportStraightFlightValues(cut, frame, mask);
        var decoded = ProjectileService.ReadStraightFlightValues(in values, frame, mask);
        target.RestoreLocalFlightCut(frame, decoded, mask);
        Assert.Equal(0, target.PendingNotificationCount);
        Assert.Equal(source.ExportRollback(frame), target.ExportRollback(frame));

        for (var tick = 2; tick <= lifetime + 2; tick++)
        {
            source.Tick(tick, .0625f);
            target.Tick(tick, .0625f);
            var sourceExits = new List<ProjectileExitEvent>();
            var targetExits = new List<ProjectileExitEvent>();
            source.DrainExitEvents(sourceExits);
            target.DrainExitEvents(targetExits);
            Assert.Equal(sourceExits.Select(exit => exit.Projectile), targetExits.Select(exit => exit.Projectile));
            DrainNotifications(source);
            DrainNotifications(target);
            Assert.Equal(source.ExportRollback(new FrameIndex(tick)), target.ExportRollback(new FrameIndex(tick)));
        }
        Assert.False(target.TryGetRuntimeState(id, out _));
        Assert.Equal(source.Spawn(in spawn), target.Spawn(in spawn));
        Assert.Equal(id.Value, values.Flight!.Value.Id);
    }

    [Fact]
    public void Straight_flight_values_preserve_empty_roster_allocators_and_reject_bad_identity_without_mutation()
    {
        const int mask = 1 << 24;
        using var collision = new CollisionService();
        using var source = new ProjectileService(collision);
        using var target = new ProjectileService(collision);
        var spawn = new ProjectileSpawnParams(1, 17, 0, 1, 0, Vec3.Zero, Vec3.Right, 2f, 0, 0f, 0f, 1, 30f,
            mask, ColliderId.Invalid);
        source.Spawn(in spawn);
        source.Tick(1, .25f);
        source.Tick(2, .25f);
        DrainNotifications(source);
        var frame = new FrameIndex(2);
        var values = ProjectileService.ExportStraightFlightValues(source.CaptureLocalFlightCut(frame, mask), frame, mask);
        Assert.Null(values.Flight);
        Assert.Equal(2, values.NextId);
        var wrongId = new ProjectileStraightFlightValues(2, 0, values.NextFilterKey, null);
        var wrongFilter = new ProjectileStraightFlightValues(2, values.NextId, 0, null);
        Assert.Throws<InvalidOperationException>(() => ProjectileService.ReadStraightFlightValues(in wrongId, frame, mask));
        Assert.Throws<InvalidOperationException>(() => ProjectileService.ReadStraightFlightValues(in wrongFilter, frame, mask));
        Assert.Throws<InvalidOperationException>(() => ProjectileService.ReadStraightFlightValues(in values, new FrameIndex(3), mask));
        Assert.Throws<InvalidOperationException>(() => ProjectileService.ReadStraightFlightValues(in values, frame, 0));
        Assert.Equal(0, target.ActiveCount);
        var decoded = ProjectileService.ReadStraightFlightValues(in values, frame, mask);
        target.RestoreLocalFlightCut(frame, decoded, mask);
        Assert.Equal(0, target.PendingNotificationCount);
        Assert.Equal(source.Spawn(in spawn), target.Spawn(in spawn));
    }

    [Fact]
    public void Straight_flight_values_do_not_accept_first_hit_recovery()
    {
        const int mask = 1 << 24;
        using var collision = new CollisionService();
        using var source = new ProjectileService(collision);
        var spawn = new ProjectileSpawnParams(1, 17, 0, 1, 0, Vec3.Zero, Vec3.Right, 2f, 0, 7f, 0f, 5, 30f,
            mask, ColliderId.Invalid);
        source.Spawn(in spawn);
        source.Tick(1, .25f);
        DrainNotifications(source);
        var frame = new FrameIndex(1);
        var cut = source.CaptureLocalFlightCut(frame, mask);
        var values = ProjectileService.ExportStraightFlightValues(cut, frame, mask);
        Assert.True(values.Flight!.Value.ReturnSpeedRaw > 0);
        var firstHit = source.CaptureLocalFirstHitFlightCut(frame, mask);
        Assert.Throws<InvalidOperationException>(() => ProjectileService.ExportStraightFlightValues(firstHit, frame, mask));
    }

    [Fact]
    public void Local_type_cut_preserves_the_zero_lifetime_boundary_and_next_id_without_spawning()
    {
        const int mask = 1 << 24;
        using var collisions = new CollisionService();
        using var source = new ProjectileService(collisions);
        using var candidate = new ProjectileService(collisions);
        var spawn = new ProjectileSpawnParams(1, 17, 0, 1, 0, Vec3.Zero, Vec3.Right, 2f, 0, 0f, 0f, 1, 30f,
            mask, ColliderId.Invalid);
        var projectile = source.Spawn(in spawn);
        Assert.Throws<InvalidOperationException>(() => source.CaptureLocalFlightCut(new FrameIndex(0), mask));
        source.Tick(1, .25f);
        DrainNotifications(source);
        var cut = source.CaptureLocalFlightCut(new FrameIndex(1), mask);
        Assert.Equal(0, cut.LifetimeFramesLeft);
        Assert.Throws<InvalidOperationException>(() => candidate.RestoreLocalFlightCut(new FrameIndex(0), cut, mask));
        Assert.Throws<InvalidOperationException>(() => candidate.RestoreLocalFlightCut(new FrameIndex(1), cut, mask >> 1));
        Assert.Equal(0, candidate.ActiveCount);
        candidate.RestoreLocalFlightCut(new FrameIndex(1), cut, mask);
        Assert.Equal(0, candidate.PendingNotificationCount);
        Assert.True(candidate.TryGetRuntimeState(projectile, out var position));
        Assert.True(source.TryGetRuntimeState(projectile, out var reference));
        Assert.Equal(reference.Position, position.Position);
        source.Tick(2, .25f);
        candidate.Tick(2, .25f);
        var exits = new List<ProjectileExitEvent>();
        candidate.DrainExitEvents(exits);
        Assert.Equal(projectile, Assert.Single(exits).Projectile);
        Assert.Equal(0, candidate.ActiveCount);
        Assert.Equal(source.Spawn(in spawn), candidate.Spawn(in spawn));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void First_hit_cut_uses_candidate_collision_and_does_not_reissue_consumed_hits(bool targetOnPath)
    {
        const int layer = 24, mask = 1 << layer;
        using var authorityCollision = new CollisionService();
        using var candidateCollision = new CollisionService();
        using var afterHitCollision = new CollisionService();
        using var authority = new ProjectileService(authorityCollision);
        using var candidate = new ProjectileService(candidateCollision);
        using var afterHit = new ProjectileService(afterHitCollision);
        var authorityTarget = AddTarget(authorityCollision, 0f);
        AddTarget(candidateCollision, 8f);
        var candidateTarget = AddTarget(candidateCollision, targetOnPath ? 0f : 4f);
        AddTarget(afterHitCollision, 0f);
        var spawn = new ProjectileSpawnParams(1, 17, 0, 1, 0, Vec3.Zero, Vec3.Right, 4f, 0, 0f, 0f, 6, 30f,
            mask, ColliderId.Invalid, hitPolicyKind: ProjectileHitPolicyKind.ExitOnHit);
        var projectile = authority.Spawn(in spawn);
        authority.Tick(1, .25f);
        DrainNotifications(authority);
        var before = authority.CaptureLocalFirstHitFlightCut(new FrameIndex(1), mask);
        Assert.Equal(projectile, before.ActiveId);
        Assert.Throws<InvalidOperationException>(() => candidate.RestoreLocalFlightCut(new FrameIndex(1), before, mask));
        Assert.Throws<InvalidOperationException>(() => candidate.RestoreLocalFirstHitFlightCut(new FrameIndex(0), before, mask));
        candidate.RestoreLocalFirstHitFlightCut(new FrameIndex(1), before, mask);
        Assert.Equal(0, candidate.PendingNotificationCount);

        authority.Tick(2, .25f);
        candidate.Tick(2, .25f);
        Assert.Throws<InvalidOperationException>(() => authority.CaptureLocalFirstHitFlightCut(new FrameIndex(2), mask));
        var referenceHits = new List<ProjectileHitEvent>();
        var candidateHits = new List<ProjectileHitEvent>();
        authority.DrainHitEvents(referenceHits);
        candidate.DrainHitEvents(candidateHits);
        Assert.Equal(authorityTarget, Assert.Single(referenceHits).HitCollider);
        if (targetOnPath)
        {
            var hit = Assert.Single(candidateHits);
            Assert.Equal(candidateTarget, hit.HitCollider);
            Assert.Equal(projectile, hit.Projectile);
            Assert.Equal(0, candidate.ActiveCount);
        }
        else
        {
            Assert.Empty(candidateHits);
            Assert.True(candidate.TryGetRuntimeState(projectile, out _));
        }

        DrainNotifications(authority);
        var committed = authority.CaptureLocalFirstHitFlightCut(new FrameIndex(2), mask);
        Assert.Null(committed.ActiveId);
        afterHit.RestoreLocalFirstHitFlightCut(new FrameIndex(2), committed, mask);
        afterHit.Tick(3, .25f);
        Assert.Equal(0, afterHit.PendingNotificationCount);
        Assert.Equal(authority.Spawn(in spawn), afterHit.Spawn(in spawn));

        static ColliderId AddTarget(CollisionService service, float offset) => service.World.Add(
            new Transform3(new Vec3(1.8f, 0f, offset), Quat.Identity, Vec3.One),
            ColliderShape.CreateSphere(Vec3.Zero, .2f), layer);
    }

    [Fact]
    public void Missing_policy_rejects_direct_import_before_clearing_current_projectiles()
    {
        const int kind = 93571;
        var world = new ProjectileWorld(new NaiveCollisionWorld());
        byte[] checkpoint;
        try
        {
            ProjectileHitPolicyFactory.RegisterFactory(kind, _ => new TestPolicy());
            world.Spawn(Spawn((ProjectileHitPolicyKind)kind));
            checkpoint = world.ExportRollback(new FrameIndex(3));
        }
        finally
        {
            ProjectileHitPolicyFactory.UnregisterFactory(kind);
        }
        world.Clear();
        var current = world.Spawn(Spawn());
        var before = world.ExportRollback(new FrameIndex(8));

        Assert.Throws<InvalidOperationException>(() => world.ImportRollback(new FrameIndex(3), checkpoint));

        Assert.Equal(before, world.ExportRollback(new FrameIndex(8)));
        Assert.True(world.TryGetRuntimeState(current, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Failing_filter_resolution_does_not_replace_the_live_world(bool installResolver)
    {
        var collision = new NaiveCollisionWorld();
        var source = new ProjectileWorld(collision);
        var filtered = Spawn(filter: new TestFilter());
        source.Spawn(filtered);
        var checkpoint = source.ExportRollback(new FrameIndex(3));
        var target = new ProjectileWorld(collision);
        if (installResolver) target.SetHitFilterResolver(new MissingFilterResolver());
        target.Spawn(Spawn());
        var before = target.ExportRollback(new FrameIndex(8));

        Assert.Throws<InvalidOperationException>(() => target.ImportRollback(new FrameIndex(3), checkpoint));

        Assert.Equal(before, target.ExportRollback(new FrameIndex(8)));
    }

    [Fact]
    public void Preflight_does_not_invoke_custom_factories()
    {
        const int kind = 93572;
        using var collisions = new CollisionService();
        using var service = new ProjectileService(collisions);
        var calls = 0;
        try
        {
            ProjectileHitPolicyFactory.RegisterFactory(kind, _ => { calls++; return new TestPolicy(); });
            service.Spawn(Spawn((ProjectileHitPolicyKind)kind));
            var frame = new FrameIndex(3);
            var payload = service.ExportRollback(frame);
            calls = 0;

            new ProjectileRollbackProvider(service).ValidateImport(frame, payload);

            Assert.Equal(0, calls);
            Assert.Equal(payload, service.ExportRollback(frame));
        }
        finally
        {
            ProjectileHitPolicyFactory.UnregisterFactory(kind);
        }
    }

    [Fact]
    public void Registered_factory_failure_leaves_current_objects_and_allocator_unchanged()
    {
        const int kind = 93573;
        var fail = false;
        try
        {
            ProjectileHitPolicyFactory.RegisterFactory(kind, _ => fail ? null! : new TestPolicy());
            var source = new ProjectileWorld(new NaiveCollisionWorld());
            source.Spawn(Spawn());
            source.Spawn(Spawn((ProjectileHitPolicyKind)kind));
            var frame = new FrameIndex(3);
            var checkpoint = source.ExportRollback(frame);
            var target = new ProjectileWorld(new NaiveCollisionWorld());
            target.Spawn(Spawn());
            var before = target.ExportRollback(new FrameIndex(8));
            fail = true;

            Assert.Throws<InvalidOperationException>(() => target.ImportRollback(frame, checkpoint));

            Assert.Equal(before, target.ExportRollback(new FrameIndex(8)));
            Assert.Equal(2, target.Spawn(Spawn()).Value);
        }
        finally
        {
            ProjectileHitPolicyFactory.UnregisterFactory(kind);
        }
    }

    [Fact]
    public void Dependency_preflight_does_not_invoke_filter_resolvers()
    {
        var source = new ProjectileWorld(new NaiveCollisionWorld());
        source.Spawn(Spawn(filter: new TestFilter()));
        var snapshot = ProjectileWorld.ReadRollbackSnapshot(source.ExportRollback(default));
        var target = new ProjectileWorld(new NaiveCollisionWorld());
        var resolver = new CountingFilterResolver();
        target.SetHitFilterResolver(resolver);

        target.ValidateRollbackDependencies(snapshot);

        Assert.Equal(0, resolver.Calls);
        Assert.Equal(0, target.ActiveCount);
    }

    [Fact]
    public void Restored_projectiles_share_one_resolved_instance_for_the_same_filter_key()
    {
        var collision = new NaiveCollisionWorld();
        var source = new ProjectileWorld(collision);
        var filter = new TestFilter();
        source.Spawn(Spawn(filter: filter));
        source.Spawn(Spawn(filter: filter));
        var frame = new FrameIndex(3);
        var checkpoint = source.ExportRollback(frame);
        var target = new ProjectileWorld(collision);
        var resolver = new CountingFilterResolver();
        target.SetHitFilterResolver(resolver);

        target.ImportRollback(frame, checkpoint);

        Assert.Equal(1, resolver.Calls);
        Assert.Equal(checkpoint, target.ExportRollback(frame));
    }

    [Fact]
    public void Coordinator_reports_schedule_filter_restore_failure_without_resolving_during_preflight()
    {
        var resolver = new RejectingSnapshotFilterResolver();
        using var container = new WorldContainerBuilder()
            .RegisterInstance<IProjectileHitFilterResolver>(resolver).Build();
        using var scope = container.CreateScope();
        using var collisions = new CollisionService();
        using var source = new ProjectileService(collisions);
        using var target = new ProjectileService(collisions);
        source.OnInit(scope);
        target.OnInit(scope);

        var frame = new FrameIndex(3);
        var area = new AreaSpawnParams(7, Vec3.Zero, 2, 30, -1, 0);
        source.Spawn(Spawn());
        source.SpawnArea(area, frame.Value);
        var snapshotSchedule = source.ScheduleEmit(new SingleShotPattern(), Spawn(filter: new SnapshotTestFilter()),
            ProjectileScheduleParams.Once(10));
        var payload = source.ExportRollback(frame);

        target.Spawn(Spawn());
        var extraProjectile = target.Spawn(Spawn());
        target.SpawnArea(area, frame.Value);
        var extraArea = target.SpawnArea(area, frame.Value);
        var cancelled = target.ScheduleEmit(new SingleShotPattern(), Spawn(), ProjectileScheduleParams.Once(10));
        Assert.True(target.CancelSchedule(cancelled));
        var oldSchedule = target.ScheduleEmit(new SingleShotPattern(), Spawn(), ProjectileScheduleParams.Once(11));
        var liveFrame = new FrameIndex(8);
        var stateBefore = target.ExportRollback(liveFrame);
        var pendingBefore = target.PendingNotificationCount;

        var provider = new ProjectileRollbackProvider(target);
        provider.ValidateImport(frame, payload);
        Assert.Equal(0, resolver.SnapshotCalls);
        var registry = new RollbackRegistry();
        registry.Register(provider);
        var coordinator = new RollbackCoordinator(registry, new RollbackSnapshotRingBuffer(2));
        var snapshot = new WorldRollbackSnapshot(WorldRollbackSnapshotCodec.CurrentVersion, frame,
            new[] { new WorldRollbackSnapshotEntry(provider.Key, payload) });

        Assert.False(coordinator.TryRestore(snapshot, out var result));
        Assert.Equal(RollbackOperationStatus.ProviderFailed, result.Status);
        Assert.Equal(provider.Key, result.ProviderKey);
        Assert.Contains("provider import failed", result.Message);
        Assert.Equal(1, resolver.SnapshotCalls);
        Assert.True(target.TryGetRuntimeState(extraProjectile, out _));
        Assert.True(target.IsAreaActive(extraArea));
        Assert.True(target.HasSchedule(oldSchedule));
        Assert.False(target.HasSchedule(snapshotSchedule));
        Assert.Equal(stateBefore, target.ExportRollback(liveFrame));
        Assert.Equal(pendingBefore, target.PendingNotificationCount);
    }

    [Theory]
    [InlineData("shared", 1, 0, 2)]
    [InlineData("retained", 1, 0, 2)]
    [InlineData("trimmed", 0, 1, 1)]
    [InlineData("unallocated", 1, 0, 1)]
    public void Restored_schedule_filters_preserve_binding_and_allocator_rules(
        string binding, int snapshotCalls, int keyedCalls, int nextKeyBeforeEmit)
    {
        var resolver = new RecordingSnapshotFilterResolver();
        using var container = new WorldContainerBuilder()
            .RegisterInstance<IProjectileHitFilterResolver>(resolver).Build();
        using var scope = container.CreateScope();
        using var collisions = new CollisionService();
        using var source = new ProjectileService(collisions);
        using var target = new ProjectileService(collisions);
        source.OnInit(scope);
        target.OnInit(scope);

        var filter = new SnapshotTestFilter();
        var pending = Spawn(filter: filter);
        if (binding is "shared" or "retained")
        {
            var physical = source.Spawn(pending);
            if (binding == "retained")
            {
                Assert.True(source.Despawn(physical));
                target.Spawn(Spawn(filter: new TestFilter()));
            }
        }
        else if (binding == "trimmed")
        {
            pending = Spawn(filterKey: 1);
            target.Spawn(Spawn(filter: new TestFilter()));
        }
        source.ScheduleEmit(new SingleShotPattern(), pending, ProjectileScheduleParams.Once(4));
        var frame = new FrameIndex(3);

        target.ImportRollback(frame, source.ExportRollback(frame));

        Assert.Equal(snapshotCalls, resolver.SnapshotCalls);
        Assert.Equal(keyedCalls, resolver.KeyedCalls);
        Assert.Equal(0, target.PendingNotificationCount);
        Assert.Equal(nextKeyBeforeEmit, ReadPhysical(target, frame).NextHitFilterKey);
        target.Tick(4, .25f);
        var afterEmit = ReadPhysical(target, new FrameIndex(4));
        Assert.NotEmpty(afterEmit.Items);
        Assert.All(afterEmit.Items, item => Assert.Equal(1, item.HitFilterKey));
        Assert.Equal(2, afterEmit.NextHitFilterKey);
        Assert.Equal(snapshotCalls, resolver.SnapshotCalls);
        Assert.Equal(keyedCalls, resolver.KeyedCalls);

        static ProjectileWorldSnapshotPayload ReadPhysical(ProjectileService service, FrameIndex frame) =>
            ProjectileWorld.ReadRollbackSnapshot(ProjectileService.ReadRollbackSnapshot(frame, service.ExportRollback(frame)).Projectiles);
    }

    [Fact]
    public void Valid_coordinator_restore_replays_physics_identically_without_historical_notifications()
    {
        using var collisions = new CollisionService();
        using var service = new ProjectileService(collisions);
        service.Spawn(Spawn());
        service.SpawnArea(new AreaSpawnParams(7, Vec3.Zero, 2, 4, -1, 0), 0);
        service.Tick(1, .25f);
        DrainNotifications(service);
        var registry = new RollbackRegistry();
        registry.Register(new ProjectileRollbackProvider(service));
        var coordinator = new RollbackCoordinator(registry, new RollbackSnapshotRingBuffer(2));
        var checkpoint = coordinator.Capture(new FrameIndex(1));
        var expected = new List<byte[]>();
        for (var frame = 2; frame <= 5; frame++)
        {
            service.Tick(frame, .25f);
            DrainNotifications(service);
            expected.Add(service.ExportRollback(new FrameIndex(frame)));
        }

        for (var replay = 0; replay < 2; replay++)
        {
            coordinator.Restore(checkpoint);
            Assert.Equal(0, service.PendingNotificationCount);
            for (var frame = 2; frame <= 5; frame++)
            {
                service.Tick(frame, .25f);
                DrainNotifications(service);
                Assert.Equal(expected[frame - 2], service.ExportRollback(new FrameIndex(frame)));
            }
        }
    }

    [Fact]
    public void Schedules_run_and_cancel_without_installing_rollback_providers()
    {
        using var collisions = new CollisionService();
        using var service = new ProjectileService(collisions);
        var id = service.ScheduleEmit(new SingleShotPattern(), Spawn(), ProjectileScheduleParams.Repeat(1, 2, 3));
        var spawns = new List<ProjectileSpawnEvent>();
        service.Tick(0, 0);
        service.DrainSpawnEvents(spawns);
        Assert.Empty(spawns);
        service.Tick(1, 0);
        service.DrainSpawnEvents(spawns);
        service.Tick(2, 0);
        service.DrainSpawnEvents(spawns);
        Assert.Single(spawns);
        service.Tick(3, 0);
        service.DrainSpawnEvents(spawns);
        Assert.Equal(2, spawns.Count);
        Assert.True(service.CancelSchedule(id));
        service.Tick(5, 0);
        service.DrainSpawnEvents(spawns);
        Assert.Equal(2, spawns.Count);
        Assert.False(service.HasSchedule(id));
    }

    private static void DrainNotifications(ProjectileService service)
    {
        service.DrainSpawnEvents(new List<ProjectileSpawnEvent>());
        service.DrainHitEvents(new List<ProjectileHitEvent>());
        service.DrainArrivalEvents(new List<ProjectileArrivalEvent>());
        service.DrainExitEvents(new List<ProjectileExitEvent>());
        service.DrainTickEvents(new List<ProjectileTickEvent>());
        service.DrainAreaSpawnEvents(new List<AreaSpawnEvent>());
        service.DrainAreaEnterEvents(new List<AreaEnterEvent>());
        service.DrainAreaStayEvents(new List<AreaStayEvent>());
        service.DrainAreaExitEvents(new List<AreaExitEvent>());
        service.DrainAreaExpireEvents(new List<AreaExpireEvent>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invalid_area_payload_does_not_clear_areas_or_partially_restore_projectiles(bool throughService)
    {
        using var collisions = new CollisionService();
        using var service = new ProjectileService(collisions);
        var frame = new FrameIndex(3);
        service.Spawn(Spawn());
        var areaParams = new AreaSpawnParams(7, Vec3.Zero, 2, 30, -1, 0);
        service.SpawnArea(areaParams, frame.Value);
        var checkpoint = MemoryPackSerializer.Deserialize<ProjectileServiceRollbackPayload>(service.ExportRollback(frame));
        var areas = MemoryPackSerializer.Deserialize<AreaWorldSnapshot>(checkpoint.Areas);
        var invalid = MemoryPackSerializer.Serialize(new AreaWorldSnapshot(99, frame.Value,
            areas.NextId, areas.Items, areas.NextGroupId, areas.Groups));

        if (throughService)
        {
            service.Spawn(Spawn());
            var before = service.ExportRollback(new FrameIndex(8));
            var notifications = service.PendingNotificationCount;
            var broken = MemoryPackSerializer.Serialize(new ProjectileServiceRollbackPayload(2, checkpoint.Projectiles, invalid));
            Assert.Throws<InvalidOperationException>(() => service.ImportRollback(frame, broken));
            Assert.Equal(before, service.ExportRollback(new FrameIndex(8)));
            Assert.Equal(notifications, service.PendingNotificationCount);
        }
        else
        {
            var world = new AreaWorld(new NaiveCollisionWorld());
            world.ImportRollback(checkpoint.Areas);
            var before = world.ExportRollback(8);
            Assert.Throws<InvalidOperationException>(() => world.ImportRollback(invalid));
            Assert.Equal(before, world.ExportRollback(8));
        }
    }

    [Theory]
    [InlineData("projectile-allocator")]
    [InlineData("area-allocator")]
    [InlineData("area-group")]
    [InlineData("frame")]
    [InlineData("projectile-items")]
    [InlineData("area-items")]
    public void Coordinator_rejects_invalid_physical_payload_before_any_provider_import(string corruption)
    {
        using var collisions = new CollisionService();
        using var service = new ProjectileService(collisions);
        service.Spawn(Spawn());
        var frame = new FrameIndex(3);
        var payload = MemoryPackSerializer.Deserialize<ProjectileServiceRollbackPayload>(service.ExportRollback(frame));
        var projectiles = MemoryPackSerializer.Deserialize<ProjectileWorldSnapshotPayload>(payload.Projectiles);
        var areas = MemoryPackSerializer.Deserialize<AreaWorldSnapshot>(payload.Areas);
        var badProjectiles = MemoryPackSerializer.Serialize(new ProjectileWorldSnapshotPayload(18,
            corruption == "frame" ? new FrameIndex(2) : frame,
            corruption == "projectile-allocator" ? 1 : projectiles.NextId,
            corruption == "projectile-items" ? null! : projectiles.Items, projectiles.NextHitFilterKey));
        var groups = corruption == "area-group"
            ? new[] { new AreaGroupSnapshotItem(1, 100, 7, new[] { 42 }), new AreaGroupSnapshotItem(1, 100, 7, new[] { 43 }) }
            : areas.Groups;
        var badAreas = MemoryPackSerializer.Serialize(new AreaWorldSnapshot(areas.Version, frame.Value,
            corruption == "area-allocator" ? 0 : areas.NextId,
            corruption == "area-items" ? null! : areas.Items,
            corruption == "area-group" ? 2 : areas.NextGroupId, groups));
        var broken = MemoryPackSerializer.Serialize(new ProjectileServiceRollbackPayload(2, badProjectiles, badAreas));
        var sentinel = new ImportCounter();
        var registry = new RollbackRegistry();
        registry.Register(sentinel);
        registry.Register(new ProjectileRollbackProvider(service));
        var coordinator = new RollbackCoordinator(registry, new RollbackSnapshotRingBuffer(2));
        var snapshot = new WorldRollbackSnapshot(WorldRollbackSnapshotCodec.CurrentVersion, frame,
            new[] { new WorldRollbackSnapshotEntry(sentinel.Key, Array.Empty<byte>()),
                new WorldRollbackSnapshotEntry(ProjectileRollbackProvider.DefaultKey, broken) });
        var before = service.ExportRollback(new FrameIndex(8));

        Assert.False(coordinator.TryRestore(snapshot, out _));

        Assert.Equal(0, sentinel.Imports);
        Assert.Equal(before, service.ExportRollback(new FrameIndex(8)));
    }

    private static ProjectileSpawnParams Spawn(ProjectileHitPolicyKind kind = ProjectileHitPolicyKind.ExitOnHit,
        IProjectileHitFilter? filter = null, int filterKey = 0) =>
        new(1, 1, 1, 1, 0, Vec3.Zero, Vec3.Right, 1f, 0, 0f, 0f, 30, 30f, 1,
            ColliderId.Invalid, hitPolicyKind: kind, hitFilter: filter!, hitFilterKey: filterKey);

    private sealed class TestPolicy : IProjectileHitPolicy
    {
        public bool ShouldExitOnHit(in ProjectileHitEvent hit, ref int hitsRemaining) => false;
    }

    private sealed class TestFilter : IProjectileHitFilter
    {
        public bool ShouldHit(int ownerId, ColliderId collider, int frame) => true;
    }

    private sealed class MissingFilterResolver : IProjectileHitFilterResolver
    {
        public IProjectileHitFilter Resolve(int key) => null!;
    }

    private sealed class CountingFilterResolver : IProjectileHitFilterResolver
    {
        public int Calls { get; private set; }
        public IProjectileHitFilter Resolve(int key) { Calls++; return new TestFilter(); }
    }

    private sealed class SnapshotTestFilter : IProjectileHitFilter, IProjectileHitFilterSnapshotSource
    {
        public bool ShouldHit(int ownerId, ColliderId collider, int frame) => true;
        public byte[] CaptureSnapshot() => new byte[] { 1 };
    }

    private sealed class RejectingSnapshotFilterResolver : IProjectileHitFilterSnapshotResolver
    {
        public int SnapshotCalls { get; private set; }
        public IProjectileHitFilter Resolve(int key) => throw new InvalidOperationException("Unexpected keyed filter resolution.");
        public IProjectileHitFilter ResolveSnapshot(byte[] snapshot)
        {
            SnapshotCalls++;
            return null!;
        }
    }

    private sealed class RecordingSnapshotFilterResolver : IProjectileHitFilterSnapshotResolver
    {
        public int SnapshotCalls { get; private set; }
        public int KeyedCalls { get; private set; }

        public IProjectileHitFilter Resolve(int key)
        {
            KeyedCalls++;
            return new TestFilter();
        }

        public IProjectileHitFilter ResolveSnapshot(byte[] snapshot)
        {
            SnapshotCalls++;
            return new SnapshotTestFilter();
        }
    }

    private sealed class ImportCounter : IRollbackStateProvider
    {
        public int Key => 1;
        public int Imports { get; private set; }
        public byte[] Export(FrameIndex frame) => Array.Empty<byte>();
        public void Import(FrameIndex frame, byte[] payload) => Imports++;
    }
}
