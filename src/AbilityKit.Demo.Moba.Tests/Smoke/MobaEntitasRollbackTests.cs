using System;
using System.Collections.Generic;
using System.Reflection;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Demo.Moba.Services.StateSync;
using AbilityKit.Triggering.Blackboard;
using MemoryPack;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Smoke;

[CollectionDefinition("Moba rollback allocation measurements", DisableParallelization = true)]
public sealed class MobaRollbackAllocationCollection { }

[Collection("Moba rollback allocation measurements")]
public sealed class MobaEntitasRollbackTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void Unchanged_registration_preserves_identity_and_repairs_missing_or_changed_keys()
    {
        var context = new ActorContext();
        using var entities = new MobaEntityManager(null);
        var actor = context.CreateEntity();
        var replacement = context.CreateEntity();
        var owner = new PlayerId("owner");
        bool Register(ActorEntity entity, Team team, PlayerId player) =>
            entities.RegisterSilently(1, entity, team, default, default, player, false);

        Assert.True(Register(actor, (Team)1, owner));
        Assert.False(Register(actor, (Team)1, new PlayerId(new string("owner".ToCharArray()))));
        Assert.Throws<InvalidOperationException>(() => Register(replacement, (Team)1, owner));
        entities.ByTeam.ClearKey(1);
        Assert.False(Register(actor, (Team)1, owner));
        Assert.Contains(1, entities.GetTeam((Team)1));
        Assert.False(Register(actor, (Team)2, default));
        Assert.DoesNotContain(1, entities.GetTeam((Team)1));
        Assert.Contains(1, entities.GetTeam((Team)2));
        Assert.DoesNotContain(1, entities.GetOwner(owner));
        Assert.Contains(1, entities.GetOwner(default));
        Assert.True(entities.UnregisterSilently(1, out var removed, false));
        Assert.Same(actor, removed);
        Assert.True(Register(replacement, (Team)2, default));
        Assert.True(entities.TryGetActorEntity(1, out var current));
        Assert.Same(replacement, current);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(32, 16)]
    public void Entity_roster_steady_state_allocates_only_owned_output(int actors, int casts)
    {
        var context = new ActorContext();
        var ids = new ActorIdAllocator();
        var registry = new MobaActorRegistry();
        var provider = new MobaEntitasEntityRollbackProvider(context, ids, registry, null);
        var frame = new FrameIndex(4);
        var actorIds = new int[actors];
        var castIds = new long[casts];
        var versions = new int[actors];
        context.CreateEntity();
        for (var id = actors; id > 0; id--)
        {
            var actor = context.CreateEntity();
            actor.AddActorId(id);
            registry.Register(id, actor);
            actorIds[id - 1] = id;
            versions[id - 1] = registry.GetEntityVersion(id);
        }
        ids.Reset(actors + 1);
        for (var id = casts; id > 0; id--)
        {
            castIds[id - 1] = (long)int.MaxValue + id;
            context.CreateEntity().AddSkillCastInstanceId(castIds[id - 1]);
        }
        var expected = MemoryPackSerializer.Serialize(new MobaEntitasEntityRollbackPayload(2, ids.NextId, actorIds, castIds, versions));
        var payload = provider.Export(frame);
        Assert.Equal(expected, payload);
        long Measure(string operation, Action action)
        {
            const int iterations = 1024;
            for (var index = 0; index < 256; index++) action();
            var start = GC.GetAllocatedBytesForCurrentThread();
            for (var index = 0; index < iterations; index++) action();
            var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            output.WriteLine($"Roster {actors}/{casts} {operation}: {(double)bytes / iterations:F2} B/op");
            return bytes;
        }
        var export = Measure("export", () => provider.Export(frame));
        var owned = Measure("owned", () => GC.KeepAlive(new byte[payload.Length]));
        var validate = Measure("validate", () => provider.ValidateImport(frame, payload));
        var import = Measure("import", () => provider.Import(frame, payload));
        Assert.Equal(expected, payload);
        Assert.Equal(expected, provider.Export(frame));
        Assert.Equal(owned, export);
        Assert.Equal(0, validate);
        Assert.Equal(0, import);
    }

    [Fact]
    public void Entity_roster_reloads_after_failed_reads_and_does_not_retain_removed_entities()
    {
        var context = new ActorContext();
        var ids = new ActorIdAllocator();
        var registry = new MobaActorRegistry();
        var provider = new MobaEntitasEntityRollbackProvider(context, ids, registry, null);
        var frame = new FrameIndex(1);
        var actor = context.CreateEntity();
        actor.AddActorId(ids.Next());
        registry.Register(1, actor);
        var first = provider.Export(frame);
        var saved = (byte[])first.Clone();
        var cast = context.CreateEntity();
        cast.AddSkillCastInstanceId(21);
        var both = provider.Export(frame);
        byte[] Encode(int version, int actorId, long castId) => MemoryPackSerializer.Serialize(
            new MobaEntitasEntityRollbackPayload(version, 2, new[] { actorId }, new[] { castId }, new[] { 1 }));
        Assert.Throws<InvalidOperationException>(() => provider.Import(frame, Encode(2, 2, 21)));
        Assert.Throws<InvalidOperationException>(() => provider.Import(frame, Encode(2, 1, 22)));
        Assert.Throws<InvalidOperationException>(() => provider.ValidateImport(frame, Encode(3, 1, 21)));
        Assert.ThrowsAny<Exception>(() => provider.Import(frame, both[..^1]));
        Assert.Equal(both, provider.Export(frame));
        provider.Import(frame, MemoryPackSerializer.Serialize(new MobaEntitasEntityRollbackPayload(1, 2, new[] { 1 }, new long[] { 21 })));
        Assert.Equal(both, provider.Export(frame));
        provider.Import(frame, first);
        Assert.False(cast.isEnabled);
        var replacement = context.CreateEntity();
        replacement.AddSkillCastInstanceId(21);
        provider.Import(frame, both);
        Assert.True(replacement.isEnabled);
        Assert.Equal(saved, first);
        Assert.Equal(both, provider.Export(frame));
    }

    [Fact]
    public void Rollback_removes_predicted_actor_and_cast_and_rewinds_actor_ids()
    {
        var context = new ActorContext();
        var ids = new ActorIdAllocator();
        var registry = new MobaActorRegistry();
        var actor = context.CreateEntity();
        actor.AddActorId(ids.Next());
        registry.Register(actor.actorId.Value, actor);
        var provider = new MobaEntitasEntityRollbackProvider(context, ids, registry, null);
        var frame = new FrameIndex(4);
        var payload = provider.Export(frame);

        var predicted = context.CreateEntity();
        predicted.AddActorId(ids.Next());
        registry.Register(predicted.actorId.Value, predicted);
        var cast = context.CreateEntity();
        cast.AddSkillCastInstanceId(101);

        provider.Import(frame, payload);

        Assert.True(actor.isEnabled);
        Assert.False(predicted.isEnabled);
        Assert.False(cast.isEnabled);
        Assert.False(registry.Contains(2));
        Assert.Equal(2, ids.Next());
    }

    [Fact]
    public void Component_snapshot_restores_presence_and_deep_copies_skill_runtime()
    {
        var context = new ActorContext();
        var actor = context.CreateEntity();
        actor.AddActorId(1);
        actor.AddLifetime(100);
        var original = new ActiveSkillRuntime { SkillId = 7, Level = 2, CurrentCharges = 3 };
        actor.AddSkillLoadout(0, new[] { original }, new[] { new PassiveSkillRuntime { PassiveSkillId = 9, Level = 1 } });
        var provider = new MobaEntitasComponentRollbackProvider(context);
        var frame = new FrameIndex(4);
        var payload = provider.Export(frame);

        original.CurrentCharges = 0;
        actor.skillLoadout.PassiveSkills[0].Level = 8;
        actor.ReplaceLifetime(999);
        actor.AddActorDespawnRequest(5, 5, ActorDespawnReason.RollbackCleanup, 0, 0);
        provider.Import(frame, payload);

        Assert.Equal(100, actor.lifetime.EndTimeMs);
        Assert.False(actor.hasActorDespawnRequest);
        Assert.Equal(3, actor.skillLoadout.ActiveSkills[0].CurrentCharges);
        Assert.Equal(1, actor.skillLoadout.PassiveSkills[0].Level);
        Assert.NotSame(original, actor.skillLoadout.ActiveSkills[0]);
    }

    [Fact]
    public void Generated_component_snapshot_is_the_unique_owner_of_transform_and_move_input()
    {
        var context = new ActorContext();
        var actor = context.CreateEntity();
        actor.AddActorId(17);
        var transform = new Transform3(
            new Vec3(3.25f, -2f, 8.5f),
            new Quat(0.2f, -0.3f, 0.4f, 0.7f),
            new Vec3(-2f, 0f, 3.5f));
        actor.AddTransform(transform);
        actor.AddMoveInput(0.75f, -0.25f);
        var provider = new MobaEntitasComponentRollbackProvider(context);
        var frame = new FrameIndex(12);
        var payload = provider.Export(frame);

        actor.RemoveTransform();
        actor.RemoveMoveInput();
        provider.Import(frame, payload);

        Assert.True(actor.hasTransform);
        Assert.Equal(transform, actor.transform.Value);
        Assert.True(actor.hasMoveInput);
        Assert.Equal(0.75f, actor.moveInput.Dx);
        Assert.Equal(-0.25f, actor.moveInput.Dz);
        Assert.Equal(payload, provider.Export(frame));
        Assert.IsAssignableFrom<IMobaStateRecoveryProvider>(provider);

        var legacyComponentPayload = MemoryPackSerializer.Serialize(
            new MobaEntitasComponentRollbackPayload(2, Array.Empty<MobaEntitasComponentRollbackEntry>()));
        Assert.Throws<InvalidOperationException>(() => provider.Import(frame, legacyComponentPayload));
    }

    [Fact]
    public void Actor_motion_provider_rejects_the_previous_v4_layout()
    {
        var provider = new MobaActorMotionRollbackProvider(new MobaActorRegistry());
        var legacyPayload = MemoryPackSerializer.Serialize(
            new MobaActorMotionRollbackPayload(4, Array.Empty<MobaActorMotionRollbackEntry>()));

        Assert.Throws<InvalidOperationException>(() => provider.Import(new FrameIndex(12), legacyPayload));
    }

    [Fact]
    public void Missing_confirmed_actor_fails_preflight_without_mutating_allocator()
    {
        var context = new ActorContext();
        var ids = new ActorIdAllocator();
        var actor = context.CreateEntity();
        actor.AddActorId(ids.Next());
        var provider = new MobaEntitasEntityRollbackProvider(context, ids, new MobaActorRegistry(), null);
        var frame = new FrameIndex(2);
        var payload = provider.Export(frame);
        actor.Destroy();
        ids.Next();

        Assert.Throws<InvalidOperationException>(() => provider.ValidateImport(frame, payload));
        Assert.Equal(3, ids.NextId);
    }

    [Fact]
    public void Actor_command_journal_removes_actor_created_after_checkpoint()
    {
        var context = new ActorContext();
        var ids = new ActorIdAllocator();
        var actors = new MobaActorRegistry();
        var entities = new MobaEntityManager(null);
        var frameTime = CreateFrameTime(10);
        var commands = entities.GetOrCreateActorRollbackCommands(context, actors, frameTime);
        var coordinator = CreateActorCoordinator(context, ids, actors, entities, commands);
        var snapshot = coordinator.Capture(frameTime.Frame);

        frameTime.StepTo(new FrameIndex(11), 1f / 60f);
        var actorId = ids.Next();
        var spec = CreateSpec(actorId);
        var predicted = ActorSpawnPipeline.BuildActorAndRegister(
            context,
            actors,
            entities,
            in spec).Entity;

        Assert.Equal(1, commands.Log.Count);
        Assert.True(actors.Contains(actorId));

        coordinator.Restore(snapshot);

        Assert.False(predicted.isEnabled);
        Assert.False(actors.Contains(actorId));
        Assert.False(entities.TryGetActorEntity(actorId, out _));
        Assert.Equal(0, commands.Log.Count);
        Assert.Equal(actorId, ids.Next());
    }

    [Fact]
    public void Actor_command_journal_restores_destroyed_actor_before_field_providers()
    {
        var context = new ActorContext();
        var ids = new ActorIdAllocator();
        var actors = new MobaActorRegistry();
        var entities = new MobaEntityManager(null);
        var frameTime = CreateFrameTime(20);
        var commands = entities.GetOrCreateActorRollbackCommands(context, actors, frameTime);
        var coordinator = CreateActorCoordinator(context, ids, actors, entities, commands);
        var actorId = ids.Next();
        var spec = CreateSpec(actorId);
        var original = ActorSpawnPipeline.BuildActorAndRegister(
            context,
            actors,
            entities,
            in spec).Entity;
        original.AddLifetime(1234);
        original.AddModelId(9001);
        original.AddOwnerLink(701, 700);
        var snapshot = coordinator.Capture(frameTime.Frame);
        var retainedCommands = commands.Log.Count;

        frameTime.StepTo(new FrameIndex(21), 1f / 60f);
        var removed = new MobaActorSpawnRegistrar(actors, entities).Unregister(
            actorId,
            out var destroyed,
            publishDespawn: false);
        destroyed.Destroy();

        Assert.True(removed);
        Assert.Equal(retainedCommands + 1, commands.Log.Count);
        coordinator.Restore(snapshot);

        Assert.True(actors.TryGet(actorId, out var restored));
        Assert.True(restored.isEnabled);
        Assert.True(entities.TryGetActorEntity(actorId, out var indexed));
        Assert.Same(restored, indexed);
        Assert.Equal(1234, restored.lifetime.EndTimeMs);
        Assert.Equal(9001, restored.modelId.Value);
        Assert.Equal(701, restored.ownerLink.OwnerActorId);
        Assert.Equal(700, restored.ownerLink.RootOwnerActorId);
        Assert.Equal(spec.Info.Transform, restored.transform.Value);
        Assert.Equal(retainedCommands, commands.Log.Count);
    }

    [Fact]
    public void Actor_created_and_destroyed_after_checkpoint_rolls_back_in_reverse_order()
    {
        var context = new ActorContext();
        var ids = new ActorIdAllocator();
        var actors = new MobaActorRegistry();
        var entities = new MobaEntityManager(null);
        var frameTime = CreateFrameTime(25);
        var commands = entities.GetOrCreateActorRollbackCommands(context, actors, frameTime);
        var coordinator = CreateActorCoordinator(context, ids, actors, entities, commands);
        var snapshot = coordinator.Capture(frameTime.Frame);
        var actorId = ids.Next();
        var spec = CreateSpec(actorId);
        var actor = ActorSpawnPipeline.BuildActorAndRegister(
            context,
            actors,
            entities,
            in spec).Entity;
        new MobaActorSpawnRegistrar(actors, entities).Unregister(
            actorId,
            out _,
            publishDespawn: false);
        actor.Destroy();

        Assert.Equal(2, commands.Log.Count);
        coordinator.Restore(snapshot);

        Assert.False(actors.Contains(actorId));
        Assert.False(entities.TryGetActorEntity(actorId, out _));
        Assert.Equal(0, commands.Log.Count);
    }

    [Fact]
    public void Missing_actor_preflight_is_relaxed_only_when_command_restore_is_enabled()
    {
        var context = new ActorContext();
        var ids = new ActorIdAllocator();
        var actor = context.CreateEntity();
        actor.AddActorId(ids.Next());
        var frame = new FrameIndex(30);
        var strict = new MobaEntitasEntityRollbackProvider(
            context,
            ids,
            new MobaActorRegistry(),
            null);
        var payload = strict.Export(frame);
        actor.Destroy();
        var commandAware = new MobaEntitasEntityRollbackProvider(
            context,
            ids,
            new MobaActorRegistry(),
            null,
            allowMissingActorsRestoredByCommands: true);

        Assert.Throws<InvalidOperationException>(() => strict.ValidateImport(frame, payload));
        commandAware.ValidateImport(frame, payload);
    }

    [Fact]
    public void Missing_cast_remains_a_preflight_error_when_actor_commands_are_enabled()
    {
        var context = new ActorContext();
        var ids = new ActorIdAllocator();
        var cast = context.CreateEntity();
        cast.AddSkillCastInstanceId(4001);
        var provider = new MobaEntitasEntityRollbackProvider(
            context,
            ids,
            new MobaActorRegistry(),
            null,
            allowMissingActorsRestoredByCommands: true);
        var frame = new FrameIndex(40);
        var payload = provider.Export(frame);
        cast.Destroy();

        Assert.Throws<InvalidOperationException>(() => provider.ValidateImport(frame, payload));
    }

    [Fact]
    public void Entity_manager_reuses_one_actor_command_journal_per_world_binding()
    {
        var context = new ActorContext();
        var actors = new MobaActorRegistry();
        var entities = new MobaEntityManager(null);
        var frameTime = CreateFrameTime(1);

        var first = entities.GetOrCreateActorRollbackCommands(context, actors, frameTime);
        var second = entities.GetOrCreateActorRollbackCommands(context, actors, frameTime);

        Assert.Same(first, second);
        Assert.Same(first.StateProvider, second.StateProvider);
    }

    [Fact]
    public void Registry_builder_registers_and_reuses_actor_command_provider()
    {
        var contexts = new Contexts();
        var services = new TestWorldResolver();
        services.Add(new ActorIdAllocator());
        services.Add(new MobaActorRegistry());
        services.Add(new MobaEntityManager(null));
        services.Add<IFrameTime>(CreateFrameTime(1));
        using var world = new TestEntitasWorld(contexts, services);

        var first = MobaRollbackRegistryBuilder.Create(world);
        var second = MobaRollbackRegistryBuilder.Create(world);

        Assert.True(first.TryGet(MobaActorRollbackCommandRuntime.RollbackProviderKey, out var firstProvider));
        Assert.True(second.TryGet(MobaActorRollbackCommandRuntime.RollbackProviderKey, out var secondProvider));
        Assert.False(first.TryGet(CommandRollbackStateProvider.DefaultKey, out _));
        Assert.Same(firstProvider, secondProvider);
    }

    [Fact]
    public void Registry_builder_ignores_registered_actors_without_owner_blackboards()
    {
        var contexts = new Contexts();
        var actorRegistry = new MobaActorRegistry();
        var actor = contexts.actor.CreateEntity();
        actor.AddActorId(1);
        actorRegistry.Register(1, actor);
        var services = new TestWorldResolver();
        services.Add(actorRegistry);
        services.Add<IOwnerBlackboardStore>(new OwnerBlackboardStore());
        using var world = new TestEntitasWorld(contexts, services);
        var registry = MobaRollbackRegistryBuilder.Create(world);

        Assert.True(registry.TryGet(MobaOwnerBlackboardRollbackProvider.DefaultKey, out var provider));
        var payload = provider.Export(new FrameIndex(0));
        var preflight = Assert.IsAssignableFrom<IRollbackStatePreflightProvider>(provider);
        preflight.ValidateImport(new FrameIndex(0), payload);
    }

    [Fact]
    public void Battle_registry_rejects_missing_core_providers()
    {
        foreach (var worldType in new[] { "battle", "MobaBattle" })
        {
            using var world = new TestEntitasWorld(new Contexts(), new TestWorldResolver(), worldType);
            var error = Assert.Throws<InvalidOperationException>(() => MobaRollbackRegistryBuilder.Create(world));
            Assert.Contains("Missing provider keys", error.Message);
        }
    }

    [Fact]
    public void Battle_registry_rejects_clock_without_explicit_restore_contract()
    {
        var services = new TestWorldResolver();
        services.Add<IWorldClock>(new NonRestorableClock());
        using var world = new TestEntitasWorld(new Contexts(), services, "MobaBattle");
        var error = Assert.Throws<InvalidOperationException>(() => MobaRollbackRegistryBuilder.Create(world));
        Assert.Contains("requires a restorable WorldClock", error.Message);
        Assert.Contains(nameof(NonRestorableClock), error.Message);
    }

    private sealed class NonRestorableClock : IWorldClock
    {
        public float DeltaTime => 0f;
        public float Time => 0f;
        public void Tick(float deltaTime) { }
    }

    [Fact]
    public void Predicted_summon_owner_tracking_is_pruned_without_touching_confirmed_summons()
    {
        var summons = new MobaSummonService();
        var field = typeof(MobaSummonService).GetField("_summonsByRootOwner", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var tracked = Assert.IsType<Dictionary<int, List<int>>>(field.GetValue(summons));
        tracked[1] = new List<int> { 2, 3 };

        summons.PruneRollbackActors(new[] { 1, 2 });

        Assert.Equal(new[] { 2 }, tracked[1]);
    }

    [Fact]
    public void Coordinator_rollback_prunes_predicted_summon_index_and_keeps_confirmed_actor()
    {
        var context = new ActorContext();
        var ids = new ActorIdAllocator();
        var actors = new MobaActorRegistry();
        var owner = context.CreateEntity();
        owner.AddActorId(ids.Next());
        actors.Register(owner.actorId.Value, owner);
        var confirmedSummon = context.CreateEntity();
        confirmedSummon.AddActorId(ids.Next());
        actors.Register(confirmedSummon.actorId.Value, confirmedSummon);
        var summons = new MobaSummonService();
        var tracked = Assert.IsType<Dictionary<int, List<int>>>(
            typeof(MobaSummonService)
                .GetField("_summonsByRootOwner", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(summons));
        tracked[owner.actorId.Value] = new List<int> { confirmedSummon.actorId.Value };

        var providers = new RollbackRegistry();
        providers.Register(new MobaEntitasEntityRollbackProvider(
            context, ids, actors, entities: null, summons: summons));
        var coordinator = new RollbackCoordinator(providers, new RollbackSnapshotRingBuffer(2));
        var checkpoint = coordinator.Capture(new FrameIndex(0));

        var predictedSummon = context.CreateEntity();
        predictedSummon.AddActorId(ids.Next());
        actors.Register(predictedSummon.actorId.Value, predictedSummon);
        tracked[owner.actorId.Value].Add(predictedSummon.actorId.Value);

        coordinator.Restore(checkpoint);

        Assert.True(owner.isEnabled);
        Assert.True(confirmedSummon.isEnabled);
        Assert.False(predictedSummon.isEnabled);
        Assert.Equal(new[] { confirmedSummon.actorId.Value }, tracked[owner.actorId.Value]);
    }

    [Fact]
    public void Context_registry_rollback_removes_predicted_context_and_reuses_generated_id()
    {
        var contexts = new MobaRuntimeContextService();
        var confirmed = contexts.Registry.Create().Build();
        var provider = new MobaContextEntityRollbackProvider(contexts);
        var frame = new FrameIndex(3);
        var payload = provider.Export(frame);

        var predicted = contexts.Registry.Create().Build();
        contexts.Registry.GenerateId();
        provider.Import(frame, payload);

        Assert.True(contexts.Registry.Exists(confirmed));
        Assert.False(contexts.Registry.Exists(predicted));
        Assert.Equal(predicted, contexts.Registry.GenerateId());
    }

    private static FrameTime CreateFrameTime(int frame)
    {
        var result = new FrameTime();
        result.Reset(new FrameIndex(frame), frame / 60f, 1f / 60f);
        return result;
    }

    private static RollbackCoordinator CreateActorCoordinator(
        ActorContext context,
        ActorIdAllocator ids,
        MobaActorRegistry actors,
        MobaEntityManager entities,
        MobaActorRollbackCommandRuntime commands)
    {
        var registry = new RollbackRegistry();
        registry.Register(new MobaEntitasEntityRollbackProvider(
            context,
            ids,
            actors,
            entities,
            allowMissingActorsRestoredByCommands: true));
        registry.Register(new MobaActorMotionRollbackProvider(actors));
        registry.Register(new MobaEntitasComponentRollbackProvider(
            context,
            allowMissingActorsRestoredByCommands: true));
        registry.Register(commands.StateProvider);
        return new RollbackCoordinator(registry, new RollbackSnapshotRingBuffer(4));
    }

    private static MobaActorBuildSpec CreateSpec(int actorId)
    {
        var transform = new Transform3(
            new Vec3(2f, 0f, 3f),
            Quat.Identity,
            Vec3.One);
        var info = new MobaEntityInfo(
            actorId,
            MobaEntityKind.Hero,
            in transform,
            (Team)1,
            EntityMainType.Unit,
            UnitSubType.Hero,
            new PlayerId("rollback-test"),
            templateId: 1001);
        return new MobaActorBuildSpec(
            in info,
            MobaActorBuildSourceKind.PlayerLoadout,
            sourceId: 1001,
            ownerActorId: 0);
    }

    private sealed class TestWorldResolver : IWorldResolver
    {
        private readonly Dictionary<Type, object> _services = new();

        public void Add<T>(T service) where T : class
        {
            _services[typeof(T)] = service;
            _services[service.GetType()] = service;
        }

        public object Resolve(Type serviceType) => _services[serviceType];

        public T Resolve<T>() => (T)Resolve(typeof(T));

        public bool TryResolve(Type serviceType, out object instance) =>
            _services.TryGetValue(serviceType, out instance);

        public bool TryResolve<T>(out T instance)
        {
            if (_services.TryGetValue(typeof(T), out var service))
            {
                instance = (T)service;
                return true;
            }

            instance = default;
            return false;
        }
    }

    private sealed class TestEntitasWorld : IEntitasWorld
    {
        private readonly string _worldType;

        public TestEntitasWorld(Contexts contexts, IWorldResolver services, string worldType = "moba")
        {
            Contexts = contexts;
            Services = services;
            Systems = new Entitas.Systems();
            _worldType = worldType;
        }

        public WorldId Id => new("moba-actor-rollback-test");
        public string WorldType => _worldType;
        public IWorldResolver Services { get; }
        public Entitas.IContexts Contexts { get; }
        public Entitas.Systems Systems { get; }
        public void Initialize() { }
        public void Tick(float deltaTime) { }
        public void Dispose() { }
    }
}
