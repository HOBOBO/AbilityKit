using System.Reflection;
using AbilityKit.Ability.Share.Effect;
using AbilityKit.Ability.World.DI;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Eventing;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Events.Unit;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Runtime.Application.Systems.Projectile;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using AbilityKit.Triggering.Testing;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Triggering;

public sealed class MobaGlobalExecutionRootTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Global_event_runs_published_tree_on_existing_payload_channel(bool useBoxedChannel)
    {
        const int triggerId = 71001;
        const int eventId = 72001;
        using var harness = new TriggeringTestHarness<IWorldResolver>();
        var root = new RecordingRoot();
        var plan = new TriggerPlan<object>(phase: 0, priority: 65, triggerId: triggerId);
        var eventName = useBoxedChannel ? MobaUnitTriggering.Events.Die : "test.global.tree";
        var record = new TriggerPlanJsonDatabase.Record(triggerId, eventName, eventId,
            TriggerPlanScope.Global, in plan, root);
        using var registration = MobaGlobalEventPlanRegistration.Register(harness.Runner,
            useBoxedChannel ? typeof(UnitDieEventPayload) : typeof(TestPayload), in record);

        if (useBoxedChannel)
        {
            var death = new UnitDieEventPayload(10, 20, 0, 0, 0, 1f);
            harness.Publish(new EventKey<UnitDieEventPayload>(eventId), death);
            Assert.Equal(0, root.Count);
            object payload = death;
            harness.Publish(new EventKey<object>(eventId), payload);
            Assert.Same(payload, root.Payload);
        }
        else
        {
            var payload = new TestPayload();
            harness.Publish(new EventKey<object>(eventId), payload);
            Assert.Equal(0, root.Count);
            harness.Publish(new EventKey<TestPayload>(eventId), payload);
            Assert.Same(payload, root.Payload);
        }
        Assert.Equal(1, root.Count);
    }

    [Theory]
    [InlineData(MobaUnitTriggering.Events.Spawn, MobaExecutionKind.UnitSpawn, true)]
    [InlineData(MobaUnitTriggering.Events.Despawn, MobaExecutionKind.UnitDespawn, true)]
    [InlineData(MobaUnitTriggering.Events.Respawn, MobaExecutionKind.UnitRespawn, false)]
    public void Unit_lifecycle_uses_its_global_channel_and_stops_after_unbinding(
        string eventName, MobaExecutionKind executionKind, bool usesObjectChannel)
    {
        const int triggerId = 71003;
        const int actorId = 10;
        using var harness = new TriggeringTestHarness<IWorldResolver>();
        using var manager = new MobaEntityManager(harness.EventBus);
        var actor = new global::Contexts().actor.CreateEntity();
        actor.AddActorId(actorId);
        var eventId = TriggeringIdUtil.GetEventEid(eventName);
        var typedKey = new EventKey<UnitEventPayload>(eventId);
        var objectKey = new EventKey<object>(eventId);
        var root = new RecordingRoot();
        var plan = new TriggerPlan<object>(0, 0, triggerId);
        var record = new TriggerPlanJsonDatabase.Record(triggerId, eventName, eventId,
            TriggerPlanScope.Global, in plan, root);
        Assert.True(MobaEventSubscriptionRegistry.CreateGeneratedOnly().TryGetArgsType(eventName, out var argsType));

        using (MobaGlobalEventPlanRegistration.Register(harness.Runner, argsType, in record))
        {
            Assert.Equal(usesObjectChannel, harness.EventBus.HasSubscribers(objectKey));
            Assert.Equal(!usesObjectChannel, harness.EventBus.HasSubscribers(typedKey));
            RunLifecycle();
            Assert.Equal(1, root.Count);
            var payload = Assert.IsType<UnitEventPayload>(root.Payload);
            Assert.Equal((actorId, executionKind), (payload.ActorId, payload.ExecutionKind));
        }

        Assert.False(harness.EventBus.HasSubscribers(objectKey));
        Assert.False(harness.EventBus.HasSubscribers(typedKey));
        var typed = new List<UnitEventPayload>();
        using var observer = harness.EventBus.Subscribe(typedKey, typed.Add);
        RunLifecycle();
        Assert.Equal(executionKind, Assert.Single(typed).ExecutionKind);
        Assert.Equal(1, root.Count);

        void RunLifecycle()
        {
            manager.Register(actorId, actor, Team.Team1, EntityMainType.Unit, UnitSubType.Hero, default);
            manager.PublishRespawn(actor);
            manager.Unregister(actorId);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Projectile_hit_producer_runs_global_rule_once_and_stops_after_disposal(bool useTree)
    {
        const int triggerId = 71002;
        var eventName = ProjectileTriggering.Events.Hit;
        var eventId = TriggeringIdUtil.GetEventEid(eventName);
        using var harness = new TriggeringTestHarness<IWorldResolver>();
        var builder = new WorldContainerBuilder();
        builder.RegisterInstance<IEventBus>(harness.EventBus);
        using var scope = builder.Build().CreateScope();
        var system = new MobaProjectileSyncSystem(new global::Contexts(), scope);
        system.Initialize();

        var root = new RecordingRoot();
        var flatCount = 0;
        var action = new ActionCallPlan(new ActionId(72002));
        harness.RegisterAction<NamedAction0<ProjectileHitEvent, object, IWorldResolver>>(action.Id,
            (_, _, _) => flatCount++);
        var plan = new TriggerPlan<object>(0, 0, triggerId, actions: new[] { action });
        var record = new TriggerPlanJsonDatabase.Record(triggerId, eventName, eventId,
            TriggerPlanScope.Global, in plan, useTree ? root : null);
        Assert.True(new MobaEventSubscriptionRegistry().TryGetArgsType(eventName, out var argsType));
        using (MobaGlobalEventPlanRegistration.Register(harness.Runner, argsType, in record))
            MobaProjectileStageTriggerExecutor.ExecuteHit(system, default, hitActorId: 10);
        MobaProjectileStageTriggerExecutor.ExecuteHit(system, default, hitActorId: 10);

        Assert.Equal(useTree ? 1 : 0, root.Count);
        Assert.Equal(useTree ? 0 : 1, flatCount);
        if (useTree) Assert.IsType<ProjectileHitEvent>(root.Payload);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Gameplay_binds_only_effective_tree_and_unbinds_it_when_switching_to_flat_plan(bool alsoHasFlatActions)
    {
        const int firstTrigger = 71011;
        const int secondTrigger = 71012;
        var durationEvent = GameplayTriggerEvents.Bound.TimeExpired.Key;
        var staleEvent = GameplayTriggerEvents.Bound.Tick.Key;
        var secondEvent = GameplayTriggerEvents.Bound.Started.Key;
        var endGame = new ActionCallPlan(TriggeringConstants.EndGameId);
        ActionSchemaRegistry.Register<EndGameArgs, IWorldResolver>(EndGameSchema.Instance);

        var db = new TriggerPlanJsonDatabase();
        var flat = new[] { endGame };
        var stalePlan = new TriggerPlan<object>(0, 0, firstTrigger, actions: flat);
        db.AddRecord(new TriggerPlanJsonDatabase.Record(firstTrigger, GameplayTriggerEvents.Tick,
            staleEvent.IntId, TriggerPlanScope.Global, in stalePlan));
        var effectivePlan = new TriggerPlan<object>(0, 0, firstTrigger, actions: alsoHasFlatActions ? flat : null);
        var root = new SequenceTriggerPlanExecutable(new[] { new ActionCallTriggerPlanExecutable(endGame) });
        var overrides = new TriggerPlanJsonDatabase();
        overrides.AddRecord(new TriggerPlanJsonDatabase.Record(firstTrigger, GameplayTriggerEvents.TimeExpired,
            durationEvent.IntId, TriggerPlanScope.Global, in effectivePlan, root));
        db.MergeFrom(overrides, replaceExisting: true);
        var secondPlan = new TriggerPlan<object>(0, 0, secondTrigger, actions: flat);
        db.AddRecord(new TriggerPlanJsonDatabase.Record(secondTrigger, GameplayTriggerEvents.Started,
            secondEvent.IntId, TriggerPlanScope.Global, in secondPlan));

        using var harness = new TriggeringTestHarness<IWorldResolver>();
        var treePayloads = new List<object>();
        var flatPayloads = new List<GameplayLifecycleEventArgs>();
        harness.RegisterAction<NamedAction0<object, object, IWorldResolver>>(endGame.Id, (payload, _, _) => treePayloads.Add(payload));
        harness.RegisterAction<NamedAction0<GameplayLifecycleEventArgs, object, IWorldResolver>>(endGame.Id, (payload, _, _) => flatPayloads.Add(payload));
        var service = new MobaGameplayTriggerBindingService();
        SetDependency(service, "_triggerDb", db);
        SetDependency(service, "_runner", harness.Runner);
        SetDependency(service, "_eventRegistry", new MobaEventSubscriptionRegistry());

        try
        {
            var first = new GameplayMO(new GameplayDTO { Id = 1, DefaultDurationMs = 1000, TriggerIds = new[] { firstTrigger } });
            Assert.True(service.Bind(first), service.LastFailureReason);
            var payload = new GameplayLifecycleEventArgs(10, 1, 0, "time_expired");
            harness.Publish(staleEvent, payload);
            Assert.Empty(treePayloads);
            Assert.Empty(flatPayloads);
            harness.Publish(durationEvent, payload);
            Assert.Same(payload, Assert.Single(treePayloads));
            Assert.Empty(flatPayloads);

            var second = new GameplayMO(new GameplayDTO { Id = 2, TriggerIds = new[] { secondTrigger } });
            Assert.True(service.Bind(second), service.LastFailureReason);
            Assert.Equal(second.Id, service.BoundGameplayId);
            harness.Publish(durationEvent, payload);
            harness.Publish(secondEvent, payload);
            Assert.Single(treePayloads);
            Assert.Same(payload, Assert.Single(flatPayloads));

            service.Unbind();
            harness.Publish(secondEvent, payload);
            Assert.Single(flatPayloads);
        }
        finally
        {
            service.Dispose();
        }
    }

    private static void SetDependency(MobaGameplayTriggerBindingService service, string field, object value) =>
        typeof(MobaGameplayTriggerBindingService).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(service, value);

    private sealed class TestPayload { }

    private sealed class RecordingRoot : ITriggerPlanExecutable
    {
        public string Name => "test tree";
        public ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Sequence;
        public float Weight => 1;
        public int Count { get; private set; }
        public object? Payload { get; private set; }
        public TriggerPlanExecutionResult Execute<TCtx>(object args, in ExecCtx<TCtx> ctx) where TCtx : class
        {
            Count++;
            Payload = args;
            return TriggerPlanExecutionResult.Success();
        }
    }
}
