using System.Collections.Generic;
using System;
using System.Linq;
using System.IO;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Moba.Console;
using AbilityKit.Demo.Moba.Console.Battle.Config;
using AbilityKit.Context;
using AbilityKit.Core.Eventing;
using AbilityKit.Demo.Moba.Gameplay;
using AbilityKit.Demo.Moba.Gameplay.Structures;
using AbilityKit.Demo.Moba.Minions;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.BattleDemo;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Events.Summon;
using AbilityKit.Demo.Moba.Events.Unit;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.Config;
using AbilityKit.Ability.World.DI;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Console.Bootstrap;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Map;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Pipeline;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Payload;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using AbilityKit.Trace;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Smoke;

public sealed class MobaCompleteBattleLifecycleSmokeTests
{
    [Theory]
    [InlineData(SyncMode.Lockstep)]
    [InlineData(SyncMode.SnapshotAuthority)]
    public void Hero_death_producer_dispatches_each_global_rule_once_in_both_worlds(SyncMode syncMode)
    {
        var config = BattleStartConfig.CreateDefault();
        config.SyncMode = syncMode;
        using var battle = new ConsoleBattleBootstrapper(config);
        StartStateImportBattle(battle);
        for (var step = 0; step < 10; step++) battle.Tick();
        var services = battle.RuntimeServices!;
        var heroes = services.Resolve<MobaActorRegistry>().Entries.Where(entry => entry.Value != null && entry.Value.hasTeam &&
            entry.Value.hasUnitSubType && entry.Value.unitSubType.Value == UnitSubType.Hero &&
            entry.Value.hasAttributeGroup && entry.Value.hasResourceContainer).ToArray();
        var victim = heroes.First(entry => entry.Value.team.Value == Team.Team1);
        var killer = heroes.First(entry => entry.Value.team.Value == Team.Team2);
        var deaths = new GlobalEventRecordingRoot();
        var takedowns = new GlobalEventRecordingRoot();
        var events = services.Resolve<AbilityKit.Triggering.Eventing.IEventBus>();
        var deathEventId = TriggeringIdUtil.GetEventEid(MobaUnitTriggering.Events.Die);
        var typedDeaths = new List<(UnitDieEventPayload Payload, int GlobalCountAtDispatch)>();
        using var typedDeathSubscription = events.Subscribe(new EventKey<UnitDieEventPayload>(deathEventId),
            payload => typedDeaths.Add((payload, deaths.Payloads.Count)));
        var respawnEventId = TriggeringIdUtil.GetEventEid(MobaUnitTriggering.Events.Respawn);
        var typedRespawns = new List<UnitEventPayload>();
        var objectRespawns = new List<object>();
        using var typedRespawnSubscription = events.Subscribe(new EventKey<UnitEventPayload>(respawnEventId), typedRespawns.Add);
        using var objectRespawnSubscription = events.Subscribe(new EventKey<object>(respawnEventId), objectRespawns.Add);
        using var deathRegistration = RegisterGlobalRule(services, 970001, MobaUnitTriggering.Events.Die, deaths);
        using var takedownRegistration = RegisterGlobalRule(services, 970002, MobaUnitTriggering.Events.HeroTakedown, takedowns);
        var damage = services.Resolve<DamagePipelineService>();

        ExecuteLethalDamage(damage, killer.Key, victim.Key, victim.Value.GetMobaAttrs().Hp);

        var death = Assert.IsType<UnitDieEventPayload>(Assert.Single(deaths.Payloads));
        Assert.Equal(victim.Key, death.ActorId);
        Assert.Equal((death, 0), Assert.Single(typedDeaths));
        var takedown = Assert.IsType<HeroTakedownEventPayload>(Assert.Single(takedowns.Payloads));
        Assert.Equal(killer.Key, takedown.ParticipantActorId);
        Assert.Equal(victim.Key, takedown.VictimActorId);
        deathRegistration.Dispose();
        takedownRegistration.Dispose();
        Assert.True(services.Resolve<MobaUnitLifecycleService>().TryRespawn(victim.Key).Succeeded);
        var respawn = Assert.Single(typedRespawns);
        Assert.Equal(victim.Key, respawn.ActorId);
        Assert.Equal(MobaExecutionKind.UnitRespawn, respawn.ExecutionKind);
        Assert.Equal(respawn, Assert.IsType<UnitEventPayload>(Assert.Single(objectRespawns)));
        ExecuteLethalDamage(damage, killer.Key, victim.Key, victim.Value.GetMobaAttrs().Hp);
        Assert.Equal(2, typedDeaths.Count);
        Assert.Single(deaths.Payloads);
        Assert.Single(takedowns.Payloads);
    }

    [Theory]
    [InlineData(SyncMode.Lockstep)]
    [InlineData(SyncMode.SnapshotAuthority)]
    public void Health_commit_and_heal_producers_dispatch_global_payloads_once_and_stop_after_unbinding(SyncMode syncMode)
    {
        var config = BattleStartConfig.CreateDefault();
        config.SyncMode = syncMode;
        using var battle = new ConsoleBattleBootstrapper(config);
        StartStateImportBattle(battle);
        for (var step = 0; step < 10; step++) battle.Tick();
        var services = battle.RuntimeServices!;
        var heroes = services.Resolve<MobaActorRegistry>().Entries.Where(entry => entry.Value != null && entry.Value.hasTeam &&
            entry.Value.hasUnitSubType && entry.Value.unitSubType.Value == UnitSubType.Hero &&
            entry.Value.hasResourceContainer).ToArray();
        var source = heroes.First(entry => entry.Value.team.Value == Team.Team1);
        var target = heroes.First(entry => entry.Value.team.Value == Team.Team2);
        var bus = services.Resolve<AbilityKit.Triggering.Eventing.IEventBus>();
        var typedCommits = new List<MobaHealthChangeResult>();
        var typedBefore = new List<MobaHealRequest>();
        var typedAfter = new List<MobaHealthChangeResult>();
        using var commitObserver = bus.Subscribe(
            new EventKey<MobaHealthChangeResult>(TriggeringIdUtil.GetEventEid(DamagePipelineEvents.HealthCommitted)), typedCommits.Add);
        using var beforeObserver = bus.Subscribe(
            new EventKey<MobaHealRequest>(TriggeringIdUtil.GetEventEid(HealPipelineEvents.BeforeApply)), typedBefore.Add);
        using var afterObserver = bus.Subscribe(
            new EventKey<MobaHealthChangeResult>(TriggeringIdUtil.GetEventEid(HealPipelineEvents.AfterApply)), typedAfter.Add);

        var commitRoot = new GlobalEventRecordingRoot();
        var beforeRoot = new GlobalEventRecordingRoot();
        var afterRoot = new GlobalEventRecordingRoot();
        using (RegisterGlobalRule(services, 970003, DamagePipelineEvents.HealthCommitted, commitRoot))
        using (RegisterGlobalRule(services, 970004, HealPipelineEvents.BeforeApply, beforeRoot))
        using (RegisterGlobalRule(services, 970005, HealPipelineEvents.AfterApply, afterRoot))
        {
            Assert.True(HasObjectSubscriber(DamagePipelineEvents.HealthCommitted));
            Assert.True(HasObjectSubscriber(HealPipelineEvents.BeforeApply));
            Assert.True(HasObjectSubscriber(HealPipelineEvents.AfterApply));
            var heal = DamageThenHeal();
            Assert.Collection(commitRoot.Payloads,
                payload => Assert.Equal(MobaHealthChangeKind.Damage, Assert.IsType<MobaHealthChangeResult>(payload).Kind),
                payload => Assert.Equal(heal, Assert.IsType<MobaHealthChangeResult>(payload)));
            Assert.Equal(typedCommits, commitRoot.Payloads.Cast<MobaHealthChangeResult>());
            Assert.Equal(10f, Assert.Single(typedBefore).Value);
            var transaction = Assert.IsType<MobaHealTransaction>(Assert.Single(beforeRoot.Payloads));
            Assert.Equal(target.Key, transaction.TargetActorId);
            Assert.Equal(heal, Assert.Single(typedAfter));
            Assert.Equal(heal, Assert.IsType<MobaHealthChangeResult>(Assert.Single(afterRoot.Payloads)));
        }

        Assert.False(HasObjectSubscriber(DamagePipelineEvents.HealthCommitted));
        Assert.False(HasObjectSubscriber(HealPipelineEvents.BeforeApply));
        Assert.False(HasObjectSubscriber(HealPipelineEvents.AfterApply));
        DamageThenHeal();
        Assert.Equal(4, typedCommits.Count);
        Assert.Equal(2, typedBefore.Count);
        Assert.Equal(2, typedAfter.Count);
        Assert.Equal(2, commitRoot.Payloads.Count);
        Assert.Single(beforeRoot.Payloads);
        Assert.Single(afterRoot.Payloads);

        bool HasObjectSubscriber(string eventName) =>
            bus.HasSubscribers(new EventKey<object>(TriggeringIdUtil.GetEventEid(eventName)));

        MobaHealthChangeResult DamageThenHeal()
        {
            var attack = new AttackInfo
            {
                AttackerActorId = source.Key,
                TargetActorId = target.Key,
                DamageType = DamageType.True,
                CritType = CritType.None,
                ReasonKind = DamageReasonKind.Skill,
            };
            attack.BaseDamage.BaseValue = 20f;
            Assert.NotNull(services.Resolve<DamagePipelineService>().Execute(attack));
            var heal = services.Resolve<HealPipelineService>().Execute(new MobaHealRequest(source.Key, target.Key, 0, 10f));
            Assert.True(heal.Succeeded);
            return heal;
        }
    }

    [Theory]
    [InlineData(SyncMode.Lockstep)]
    [InlineData(SyncMode.SnapshotAuthority)]
    public void Owner_summon_wait_filters_and_captures_after_typed_dispatch_in_both_worlds(SyncMode syncMode)
    {
        var config = BattleStartConfig.CreateDefault();
        config.SyncMode = syncMode;
        using var battle = new ConsoleBattleBootstrapper(config);
        StartStateImportBattle(battle);
        for (var step = 0; step < 10; step++) battle.Tick();
        var services = battle.RuntimeServices!;
        var actors = services.Resolve<MobaActorRegistry>();
        var owner = actors.Entries.First(entry => entry.Value.hasUnitSubType &&
            entry.Value.unitSubType.Value == UnitSubType.Hero && entry.Value.hasTransform);
        var bus = services.Resolve<AbilityKit.Triggering.Eventing.IEventBus>();
        var accessors = services.Resolve<IPayloadAccessorRegistry>();
        var eventName = MobaSummonTriggering.Events.SpawnedByOwner(owner.Key);
        var eventId = TriggeringIdUtil.GetEventEid(eventName);
        var ownerField = MobaBattlePayloadFields.FieldId("owner_actor_id");
        var summonField = MobaBattlePayloadFields.FieldId("summon_actor_id");
        var aim = Vec3.Zero;
        var forward = Vec3.Forward;
        var castRequest = new SkillCastRequest(1, 1, owner.Key, 0, in aim, in forward, services, bus, null, null);
        var runtimeRequest = new MobaSkillCastRuntimeCreateRequest(1, 1, 1, 1, owner.Key, 0, in aim, in forward, 0L);
        var runtimes = services.Resolve<MobaSkillCastRuntimeService>();
        var handle = runtimes.Create(in runtimeRequest).Handle;
        Assert.True(runtimes.TryGetBlackboard(in handle, out var blackboard));

        const string captureKey = "summon_actor";
        const string rejectedKey = "rejected_summon_actor";
        var acceptedField = CastIntegerKey(captureKey);
        var rejectedField = CastIntegerKey(rejectedKey);
        var (matched, matchedContext) = StartWait(new SkillAwaitEventPhaseDTO
        {
            Filters = new[] { new SkillEventIntFilterDTO { FieldId = ownerField, UseCasterActorId = true } },
            Captures = new[] { new SkillEventCaptureDTO { FieldId = summonField, Key = captureKey } },
        });
        var (rejected, rejectedContext) = StartWait(new SkillAwaitEventPhaseDTO
        {
            Filters = new[] { new SkillEventIntFilterDTO { FieldId = ownerField, ExpectedValue = 0 } },
            Captures = new[] { new SkillEventCaptureDTO { FieldId = summonField, Key = rejectedKey } },
        });
        var trace = new List<string>();
        var typedPayloads = new List<SummonEventPayload>();
        using var typedSubscription = bus.Subscribe(new EventKey<SummonEventPayload>(eventId), payload =>
        {
            trace.Add(blackboard.TryGetInt(in acceptedField, out _) ? "typed:captured" : "typed:not-captured");
            typedPayloads.Add(payload);
        });
        using var objectSubscription = bus.Subscribe(new EventKey<object>(eventId), payload =>
            trace.Add(blackboard.TryGetInt(in acceptedField, out _) ? "object:captured" : "object:not-captured"));

        var position = owner.Value.transform.Value.Position + forward;
        Assert.True(services.Resolve<MobaSummonService>().TrySummon(owner.Key, 30030502, in position, in forward,
            default, out var summonActorId));

        Assert.Equal(new[] { "typed:not-captured", "object:captured" }, trace);
        var payload = Assert.Single(typedPayloads);
        Assert.Equal(owner.Key, payload.OwnerActorId);
        Assert.Equal(owner.Key, payload.RootOwnerActorId);
        Assert.Equal(summonActorId, payload.SummonActorId);
        object boxed = payload;
        foreach (var (field, expected) in new[]
        {
            ("summon_actor_id", summonActorId), ("summon_id", 30030502),
            ("owner_actor_id", owner.Key), ("root_owner_actor_id", owner.Key), ("reason", (int)SummonDespawnReason.None),
        })
        {
            var fieldId = MobaBattlePayloadFields.FieldId(field);
            Assert.True(accessors.TryGetInt(in payload, fieldId, out var typedValue), $"Missing typed field {field}.");
            Assert.True(accessors.TryGetInt(in boxed, fieldId, out var boxedValue), $"Missing object field {field}.");
            Assert.Equal(expected, typedValue);
            Assert.Equal(expected, boxedValue);
            Assert.True(accessors.TryGetDouble(in payload, fieldId, out var typedNumericValue));
            Assert.Equal((double)expected, typedNumericValue);
            Assert.True(accessors.TryGetDouble(in boxed, fieldId, out var numericValue));
            Assert.Equal((double)expected, numericValue);
        }
        var unrelatedField = MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.DamageValue);
        Assert.False(accessors.TryGetInt(in boxed, unrelatedField, out _));

        Assert.True(blackboard.TryGetInt(in acceptedField, out var capturedSummonActorId));
        Assert.Equal(summonActorId, capturedSummonActorId);
        Assert.False(blackboard.TryGetInt(in rejectedField, out _));
        Assert.False(matched.IsComplete);
        matched.OnUpdate(matchedContext, 0f);
        Assert.True(matched.IsComplete);
        Assert.False(matchedContext.IsAborted);
        rejected.OnUpdate(rejectedContext, 0f);
        Assert.False(rejected.IsComplete);
        Assert.False(rejectedContext.IsAborted);
        rejected.OnInterrupt(rejectedContext);

        static MobaSkillRuntimeBlackboardKey CastIntegerKey(string key) =>
            new(BlackboardIdMapper.KeyId($"skill_runtime.cast.{key}"), key, MobaSkillRuntimeValueKind.Int);

        (SkillAwaitEventPhase Phase, SkillPipelineContext Context) StartWait(SkillAwaitEventPhaseDTO specification)
        {
            specification.EventId = eventName;
            specification.TimeoutMs = 1000;
            var context = new SkillPipelineContext();
            context.Initialize(null, in castRequest);
            context.RuntimeHandle = handle;
            var phase = new SkillAwaitEventPhase(new AbilityPipelinePhaseId("summon-owner-wait"), specification);
            phase.Execute(context);
            return (phase, context);
        }
    }

    [Theory]
    [InlineData(SyncMode.Lockstep)]
    [InlineData(SyncMode.SnapshotAuthority)]
    public void Summon_lifecycle_dispatches_fixed_and_owner_channels_in_order(SyncMode syncMode)
    {
        var config = BattleStartConfig.CreateDefault();
        config.SyncMode = syncMode;
        using var battle = new ConsoleBattleBootstrapper(config);
        StartStateImportBattle(battle);
        var services = battle.RuntimeServices!;
        var owner = services.Resolve<MobaActorRegistry>().Entries.First(entry => entry.Value.hasUnitSubType &&
            entry.Value.unitSubType.Value == UnitSubType.Hero && entry.Value.hasTransform);
        var bus = services.Resolve<AbilityKit.Triggering.Eventing.IEventBus>();
        var eventNames = new[]
        {
            MobaSummonTriggering.Events.Spawned, MobaSummonTriggering.Events.SpawnedByOwner(owner.Key),
            MobaSummonTriggering.Events.Died, MobaSummonTriggering.Events.DiedByOwner(owner.Key),
            MobaSummonTriggering.Events.Despawned, MobaSummonTriggering.Events.DespawnedByOwner(owner.Key),
        };
        var received = new List<(string EventName, string Channel, SummonEventPayload Payload)>();
        var subscriptions = new List<IDisposable>();
        try
        {
            foreach (var eventName in eventNames)
            {
                var eventId = TriggeringIdUtil.GetEventEid(eventName);
                subscriptions.Add(bus.Subscribe(new EventKey<SummonEventPayload>(eventId),
                    payload => received.Add((eventName, "typed", payload))));
                subscriptions.Add(bus.Subscribe(new EventKey<object>(eventId),
                    payload => received.Add((eventName, "object", Assert.IsType<SummonEventPayload>(payload)))));
            }
            var wrongOwnerId = TriggeringIdUtil.GetEventEid(MobaSummonTriggering.Events.SpawnedByOwner(owner.Key + 1));
            using var wrongOwner = bus.Subscribe(new EventKey<object>(wrongOwnerId), _ => Assert.Fail("Wrong owner event."));
            var summons = services.Resolve<MobaSummonService>();
            var forward = Vec3.Forward;
            var position = owner.Value.transform.Value.Position + forward;
            Assert.True(summons.TrySummon(owner.Key, 30030502, in position, in forward, default, out var summonActorId));
            Assert.Equal(4, received.Count);
            Assert.True(summons.TryDespawn(summonActorId, SummonDespawnReason.Killed));
            for (var step = 0; step < 8 && received.Count < 12; step++) battle.Tick();

            Assert.Equal(eventNames.SelectMany(name => new[] { (name, "typed"), (name, "object") }),
                received.Select(item => (item.EventName, item.Channel)));
            for (var index = 0; index < received.Count; index += 2)
            {
                var payload = received[index].Payload;
                Assert.Same(payload, received[index + 1].Payload);
                Assert.Equal(owner.Key, payload.OwnerActorId);
                Assert.Equal(owner.Key, payload.RootOwnerActorId);
                Assert.Equal(summonActorId, payload.SummonActorId);
                Assert.Equal(30030502, payload.SummonId);
                Assert.Equal((int)(index < 4 ? SummonDespawnReason.None : SummonDespawnReason.Killed), payload.Reason);
            }
            Assert.NotSame(received[0].Payload, received[2].Payload);
        }
        finally
        {
            foreach (var subscription in subscriptions) subscription.Dispose();
        }
    }

    private static IDisposable RegisterGlobalRule(
        IWorldResolver services, int id, string eventName, GlobalEventRecordingRoot root)
    {
        Assert.True(services.Resolve<MobaEventSubscriptionRegistry>().TryGetArgsType(eventName, out var argsType));
        var plan = new TriggerPlan<object>(0, 0, id);
        var record = new TriggerPlanJsonDatabase.Record(id, eventName, TriggeringIdUtil.GetEventEid(eventName),
            TriggerPlanScope.Global, in plan, root);
        return MobaGlobalEventPlanRegistration.Register(services.Resolve<TriggerRunner<IWorldResolver>>(), argsType, in record);
    }

    private sealed class GlobalEventRecordingRoot : ITriggerPlanExecutable
    {
        public string Name => "global event recording root";
        public ETriggerPlanExecutableKind Kind => ETriggerPlanExecutableKind.Sequence;
        public float Weight => 1f;
        internal List<object> Payloads { get; } = new();

        public TriggerPlanExecutionResult Execute<TCtx>(object args, in ExecCtx<TCtx> ctx) where TCtx : class
        {
            Payloads.Add(args);
            return TriggerPlanExecutionResult.Success();
        }
    }

    [Theory]
    [InlineData(SpawnEntityKind.Minion)]
    [InlineData(SpawnEntityKind.Summon)]
    [InlineData(SpawnEntityKind.Building)]
    public void StateImport_full_candidate_with_unsupported_projection_is_rejected_before_mutating_world(SpawnEntityKind kind)
    {
        ActorProjectionData projection;
        using (var source = CreateLaneBattle())
        {
            StartStateImportBattle(source);
            var services = source.RuntimeServices!;
            var producer = services.Resolve<IActorProjectionProducer>();
            var projections = new List<ActorProjectionData>();
            if (kind == SpawnEntityKind.Minion)
            {
                var waves = services.Resolve<MobaMinionWaveService>();
                for (var step = 0; step < 40 && waves.ActiveCount == 0; step++) source.Tick();
                Assert.True(waves.ActiveCount > 0);
            }
            else if (kind == SpawnEntityKind.Summon)
            {
                producer.ExtractAll(projections);
                var caster = projections.First(actor => actor.Kind == (int)SpawnEntityKind.Character);
                var spawn = new Vec3(caster.PosX + 2f, caster.PosY, caster.PosZ);
                Assert.True(services.Resolve<MobaSummonService>().TrySummon(caster.ActorId, 30030502, in spawn));
            }

            producer.ExtractAll(projections);
            projection = projections.First(actor => actor.Kind == (int)kind);
            AssertImportRejectsBeforeMutating(source, in projection, expectedPresent: true);
        }

        using var target = new ConsoleBattleBootstrapper(BattleStartConfig.CreateDefault());
        StartStateImportBattle(target);
        AssertImportRejectsBeforeMutating(target, in projection, expectedPresent: false);
    }

    [Fact]
    public void Structure_gameplay_events_are_in_the_generated_event_mapping_manifest()
    {
        var registry = new MobaEventSubscriptionRegistry();

        Assert.True(registry.TryGetArgsType(MobaMinionEvents.BaseDamage, out var minionArgsType));
        Assert.Equal(typeof(MobaMinionBaseDamageEvent), minionArgsType);
        Assert.True(registry.TryGetArgsType(MobaStructureEvents.Destroyed, out var structureArgsType));
        Assert.Equal(typeof(MobaStructureEventArgs), structureArgsType);
    }

    [Fact]
    public void Generated_payload_accessors_are_installed_in_the_world_registry()
    {
        using var bootstrapper = CreateLaneBattle();
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var step = 0; step < 8 && bootstrapper.Context.EcsWorld == null; step++) bootstrapper.Tick();
        bootstrapper.SetupBattle();

        var registry = bootstrapper.RuntimeServices!.Resolve<IPayloadAccessorRegistry>();
        var objectAccessor = new MobaObjectPayloadAccessor(Assert.IsType<PayloadAccessorRegistry>(registry));
        var hit = new ProjectileHitArgs
        {
            DistanceTravelled = 42.5f, ElapsedSeconds = 0.75f, ElapsedFrames = 30, SpawnFrame = 120,
            SpawnPosition = new Vec3(1, 2, 3), TargetHp = 50, TargetMaxHp = 200, TargetMissingHealthRatio = 0.75f,
            SkillLevel = 3, TargetActorId = 41
        };
        AssertPayload(hit, ("projectile_distance_travelled", 42.5, false), ("projectile_elapsed_seconds", 0.75, false),
            ("projectile_elapsed_frames", 30, true), ("projectile_spawn_frame", 120, true), ("projectile_spawn_position_x", 1, false),
            ("projectile_spawn_position_y", 2, false), ("projectile_spawn_position_z", 3, false), ("projectile_target_hp", 50, false),
            ("projectile_target_max_hp", 200, false), ("projectile_target_missing_health_ratio", 0.75, false), ("projectile_skill_level", 3, false));
        var configs = bootstrapper.RuntimeServices.Resolve<MobaConfigDatabase>();
        var parameter = configs.GetAllSkills().Where(skill => skill != null && skill.LevelTableId > 0)
            .SelectMany(skill => configs.TryGetSkillLevelTable(skill.LevelTableId, out var table) && table?.ParamNames != null
                ? table.ParamNames : Array.Empty<string>()).First(name => !string.IsNullOrWhiteSpace(name));
        var parameterField = MobaBattlePayloadFields.FieldId("skill_level_" + parameter);
        Assert.True(registry.TryIsFieldSupported(typeof(SkillCastContext), SkillRulePayloadFields.FieldId("skill.param." + parameter), out var castParameterSupported) && castParameterSupported);
        Assert.True(registry.TryIsFieldSupported(typeof(SkillCastContext), SkillRulePayloadFields.FieldId("skill.param.__undeclared_test__"), out var unknownCastParameterSupported) && !unknownCastParameterSupported);
        var fixedField = MobaBattlePayloadFields.FieldId("projectile_skill_level");
        object boxedHit = hit;
        Assert.True(registry.TryIsFieldSupported(typeof(ProjectileHitArgs), parameterField, out var parameterSupported) && parameterSupported);
        Assert.False(registry.TryGetDouble(in boxedHit, parameterField, out _));
        hit.SetSkillParameter(parameterField, 9.25);
        hit.SetSkillParameter(fixedField, 99);
        Assert.True(registry.TryGetDouble(in hit, parameterField, out var parameterValue));
        Assert.Equal(9.25, parameterValue);
        Assert.True(objectAccessor.TryGet(in boxedHit, parameterField, out double boxedParameter));
        Assert.Equal(9.25, boxedParameter);
        Assert.False(registry.TryGetInt(in boxedHit, parameterField, out _));
        Assert.True(registry.TryGetDouble(in boxedHit, fixedField, out var level));
        Assert.Equal(3d, level);
        Assert.False(registry.TryGetInt(in boxedHit, fixedField, out _));
        Assert.False(registry.TryGetDouble(in boxedHit, MobaBattlePayloadFields.FieldId("target_actor_id"), out _));
        var exit = new ProjectileEventArgs { EventId = "projectile.exit", ExitReason = ProjectileExitReason.Blocked };
        object boxedExit = exit;
        var exitField = MobaBattlePayloadFields.FieldId("projectile_exit_reason");
        Assert.False(registry.TryIsFieldSupported(typeof(ProjectileEventArgs), exitField, out _));
        Assert.True(MobaProjectileEventPayloadAccessor.SupportsField(exitField));
        Assert.True(registry.TryGetInt(in boxedExit, exitField, out var exitReason));
        Assert.Equal((int)ProjectileExitReason.Blocked, exitReason);
        Assert.True(objectAccessor.TryGet(in boxedExit, exitField, out double exitNumber));
        Assert.Equal((double)ProjectileExitReason.Blocked, exitNumber);
        exit.EventId = "projectile.tick";
        Assert.False(registry.TryGetDouble(in boxedExit, exitField, out _));
        Assert.False(objectAccessor.TryGet(in boxedExit, exitField, out int _));
        var area = new AreaEventArgs { CrossingDirection = -1, HasResidenceSample = true, ResidenceMs = 125.5f, ResidenceRatio = 0.75f, TargetActorId = 42 };
        AssertPayload(area, ("crossing_direction", -1, true), ("area_residence_ms", 125.5, false), ("area_residence_ratio", 0.75, false));
        object boxedArea = area;
        area.HasResidenceSample = false;
        foreach (var path in new[] { "area_residence_ms", "area_residence_ratio" })
        {
            var fieldId = MobaBattlePayloadFields.FieldId(path);
            Assert.True(registry.TryIsFieldSupported(typeof(AreaEventArgs), fieldId, out var supported) && supported);
            Assert.False(registry.TryGetDouble(in area, fieldId, out var unavailable));
            Assert.Equal(0d, unavailable);
            Assert.False(registry.TryGetDouble(in boxedArea, fieldId, out _));
            Assert.False(objectAccessor.TryGet(in boxedArea, fieldId, out double _));
            Assert.False(objectAccessor.TryGet(in boxedArea, fieldId, out int _));
        }
        Assert.True(registry.TryGetInt(in area, MobaBattlePayloadFields.FieldId("crossing_direction"), out var crossing));
        Assert.Equal(-1, crossing);
        Assert.False(registry.TryGetDouble(in boxedArea, MobaBattlePayloadFields.FieldId("target_actor_id"), out _));
        Assert.False(objectAccessor.TryGet(in boxedArea, MobaBattlePayloadFields.FieldId("target_actor_id"), out int _));
        AreaEventArgs missingArea = null!;
        Assert.False(registry.TryGetDouble(in missingArea, MobaBattlePayloadFields.FieldId("crossing_direction"), out _));
        var buffStage = new BuffTriggerContext { TargetActorId = 41, SourceActorId = 12 };
        AssertPayload(buffStage, ("target_actor_id", 41, true));
        object boxedBuffStage = buffStage;
        var sourceField = MobaBattlePayloadFields.FieldId("source_actor_id");
        Assert.False(registry.TryGetInt(in buffStage, sourceField, out _));
        Assert.False(registry.TryGetDouble(in boxedBuffStage, sourceField, out _));
        Assert.False(objectAccessor.TryGet(in boxedBuffStage, sourceField, out int _));
        var lifecycle = new GameplayLifecycleEventArgs(12, 2.5f, 0.25f, "test", 2, 1, 8.75d);
        AssertPayload(lifecycle, ("frame_index", 12, true), ("elapsed_seconds", 2.5, false),
            ("delta_seconds", 0.25, false), ("win_team_id", 2, true), ("team_id", 1, true), ("score", 8.75, false));
        foreach (var waveId in new[] { (long)int.MaxValue, (long)int.MaxValue + 1, (1L << 32) + 17, long.MaxValue })
        {
            var minion = new MobaMinionBaseDamageEvent(waveId, 42, 1, 2, 8, 13);
            AssertPayload(minion, ("actor_id", 42, true), ("source_team_id", 1, true), ("target_team_id", 2, true),
                ("damage", 8, true), ("wave_id", unchecked((int)waveId), true), ("frame", 13, true));
        }
        var structure = new MobaStructureEventArgs(23, 45, MobaStructureKind.Tower, 1, 42, 8.25f, 19.5f);
        AssertPayload(structure, ("structure_actor_id", 23, true), ("structure_id", 45, true),
            ("structure_kind", (int)MobaStructureKind.Tower, true), ("team_id", 1, true), ("winner_team_id", structure.WinnerTeamId, true),
            ("source_actor_id", 42, true), ("damage", 8.25, false), ("remaining_hp", 19.5, false));
        Assert.False(registry.TryGetInt(new MobaMinionBaseDamageEvent(1, 42, 1, 2, 8, 13), MobaBattlePayloadFields.FieldId("team_id"), out _));

        foreach (var allowDead in new[] { false, true })
        {
            var request = new MobaHealRequest(11, 12, 2, 50.25f, 3, 4, allowDeadTarget: allowDead);
            AssertPayload(request, ("healer_actor_id", 11, true), ("target_actor_id", 12, true),
                ("heal_type", 2, true), ("requested_value", 50.25, false), ("reason_kind", 3, true),
                ("reason_param", 4, true), ("allow_dead_target", allowDead ? 1 : 0, true));
        }
        foreach (var kind in new[] { MobaHealthChangeKind.Heal, MobaHealthChangeKind.Damage, MobaHealthChangeKind.Respawn })
        {
            foreach (var applied in new[] { 20.5f, 50.25f, 60f })
            {
                var health = new MobaHealthChangeResult(kind, 11, 12, 2, 3, 4, 50.25f, applied, 80f, 100f, 125f, default);
                var overheal = kind == MobaHealthChangeKind.Heal ? Math.Max(0d, 50.25f - applied) : 0d;
                AssertPayload(health, ("change_kind", (int)kind, true), ("source_actor_id", 11, true),
                    ("target_actor_id", 12, true), ("value_type", 2, true), ("requested_value", 50.25, false),
                    ("applied_value", applied, false), ("overheal_value", overheal, false), ("old_hp", 80, false),
                    ("target_hp", 100, false), ("target_max_hp", 125, false), ("reason_kind", 3, true), ("reason_param", 4, true));
            }
        }
        AssertPayload(new UnitDieEventPayload(12, 11, 2, 3, 4, 8.25f), ("unit_actor_id", 12, true),
            ("target_actor_id", 12, true), ("killer_actor_id", 11, true), ("attacker_actor_id", 11, true),
            ("damage_type", 2, true), ("reason_kind", 3, true), ("reason_param", 4, true), ("damage_value", 8.25, false));
        var unit = new UnitEventPayload(12, default, default, default, default, 3003);
        AssertPayload(unit, ("unit_actor_id", 12, true));
        foreach (var path in new[] { "team", "main_type", "unit_sub_type", "owner_player_id", "killer_actor_id" })
        {
            Assert.False(registry.TryGetInt(in unit, MobaBattlePayloadFields.FieldId(path), out _));
            Assert.False(registry.TryGetDouble(in unit, MobaBattlePayloadFields.FieldId(path), out _));
        }
        var summon = new SummonEventPayload
        {
            SummonActorId = 12, SummonId = 30030502, OwnerActorId = 11, RootOwnerActorId = 21, Reason = -1
        };
        AssertPayload(summon, ("summon_actor_id", 12, true), ("summon_id", 30030502, true),
            ("owner_actor_id", 11, true), ("root_owner_actor_id", 21, true), ("reason", -1, true));
        SummonEventPayload missingSummon = null!;
        foreach (var path in new[] { "summon_actor_id", "summon_id", "owner_actor_id", "root_owner_actor_id", "reason" })
        {
            var fieldId = MobaBattlePayloadFields.FieldId(path);
            Assert.False(registry.TryGetInt(in missingSummon, fieldId, out _));
            Assert.False(registry.TryGetDouble(in missingSummon, fieldId, out _));
        }
        object boxedSummon = summon;
        foreach (var path in new[] { "source_actor_id", "damage_value" })
        {
            var fieldId = MobaBattlePayloadFields.FieldId(path);
            Assert.False(MobaSummonEventPayloadAccessor.SupportsField(fieldId));
            Assert.False(registry.TryGetInt(in summon, fieldId, out _));
            Assert.False(registry.TryGetDouble(in summon, fieldId, out _));
            Assert.False(registry.TryGetInt(in boxedSummon, fieldId, out _));
            Assert.False(registry.TryGetDouble(in boxedSummon, fieldId, out _));
        }
        var summonTargetField = MobaBattlePayloadFields.FieldId("target_actor_id");
        Assert.False(MobaSummonEventPayloadAccessor.SupportsField(summonTargetField));
        Assert.True(registry.TryIsFieldSupported(typeof(SummonEventPayload), summonTargetField, out var supportsSummonTarget));
        Assert.False(supportsSummonTarget);
        Assert.False(registry.TryGetInt(in summon, summonTargetField, out _));
        Assert.False(registry.TryGetDouble(in summon, summonTargetField, out _));
        Assert.False(registry.TryGetInt(in boxedSummon, summonTargetField, out _));
        Assert.False(registry.TryGetDouble(in boxedSummon, summonTargetField, out _));
        Assert.False(registry.TryGetInt<object>(in boxedSummon, summonTargetField, out _));
        Assert.False(registry.TryGetDouble<object>(in boxedSummon, summonTargetField, out _));
        Assert.False(objectAccessor.TryGet(in boxedSummon, summonTargetField, out int _));
        Assert.False(objectAccessor.TryGet(in boxedSummon, summonTargetField, out double _));
        Assert.False(objectAccessor.TryGet(in boxedSummon, SkillRulePayloadFields.LegacyFieldId("summon_actor_id"), out int _));

        var attack = new AttackInfo
        {
            AttackerActorId = 11, TargetActorId = 12, DamageType = DamageType.True,
            CritType = CritType.None, ReasonKind = DamageReasonKind.Skill, ReasonParam = 4,
            TargetHp = 80.5f, TargetMaxHp = 125f
        };
        attack.BaseDamage.BaseValue = 30f;
        attack.BaseDamage.Apply(new CombatNumberModifier(CombatNumberModifierOp.Add, 5.25f));
        attack.DamageRate.BaseValue = 1.5f;
        attack.FlatBonus.BaseValue = 2.25f;
        attack.FinalDamage.BaseValue = 42.5f;
        AssertPayload(attack, ("attacker_actor_id", 11, true), ("target_actor_id", 12, true),
            ("damage_type", (int)DamageType.True, true), ("crit_type", (int)CritType.None, true),
            ("reason_kind", (int)DamageReasonKind.Skill, true), ("reason_param", 4, true),
            ("base_damage", 35.25, false), ("damage_rate", 1.5, false), ("flat_bonus", 2.25, false),
            ("final_damage", 42.5, false), ("target_hp", 80.5, false), ("target_max_hp", 125, false));
        var damage = new DamageResult
        {
            AttackerActorId = 11, TargetActorId = 12, DamageType = DamageType.True,
            CritType = CritType.None, ReasonKind = DamageReasonKind.Skill, ReasonParam = 4,
            Value = 30.25f, ShieldAbsorb = 5.25f, TargetHp = 50.25f, TargetMaxHp = 125f
        };
        AssertPayload(damage, ("attacker_actor_id", 11, true), ("target_actor_id", 12, true),
            ("damage_type", (int)DamageType.True, true), ("crit_type", (int)CritType.None, true),
            ("reason_kind", (int)DamageReasonKind.Skill, true), ("reason_param", 4, true),
            ("damage_value", 30.25, false), ("shield_absorb", 5.25, false),
            ("target_hp", 50.25, false), ("target_max_hp", 125, false));
        AttackInfo missingAttack = null!;
        DamageResult missingDamage = null!;
        var targetField = MobaBattlePayloadFields.FieldId("target_actor_id");
        var hpField = MobaBattlePayloadFields.FieldId("target_hp");
        Assert.False(registry.TryGetInt(in missingAttack, targetField, out _));
        Assert.False(registry.TryGetDouble(in missingDamage, hpField, out _));
        var calc = new AttackCalcInfo(attack);
        calc.SourceActorId = 91;
        calc.TargetActorId = 92;
        calc.RawDamage.BaseValue = 45.5f;
        calc.MitigatedDamage.BaseValue = 35.5f;
        calc.ShieldAbsorb.BaseValue = 5.25f;
        calc.HpDamage.BaseValue = 30.25f;
        calc.FinalDamage.BaseValue = 60f;
        AssertPayload(calc, ("attacker_actor_id", 11, true), ("target_actor_id", 12, true),
            ("damage_type", (int)DamageType.True, true), ("crit_type", (int)CritType.None, true),
            ("reason_kind", (int)DamageReasonKind.Skill, true), ("reason_param", 4, true),
            ("base_damage", 35.25, false), ("damage_rate", 1.5, false), ("flat_bonus", 2.25, false),
            ("final_damage", 42.5, false), ("raw_damage", 45.5, false), ("mitigated_damage", 35.5, false),
            ("shield_absorb", 5.25, false), ("hp_damage", 30.25, false));
        object boxedCalculation = calc;
        foreach (var path in new[] { "target_hp", "target_max_hp" })
        {
            var fieldId = MobaBattlePayloadFields.FieldId(path);
            Assert.False(MobaAttackCalcInfoPayloadAccessor.SupportsField(fieldId));
            Assert.True(registry.TryIsFieldSupported(typeof(AttackCalcInfo), fieldId, out var supported));
            Assert.False(supported);
            Assert.False(registry.TryGetDouble(in calc, fieldId, out _));
            Assert.False(registry.TryGetInt(in boxedCalculation, fieldId, out _));
            Assert.False(registry.TryGetDouble(in boxedCalculation, fieldId, out _));
            Assert.False(objectAccessor.TryGet(in boxedCalculation, fieldId, out double _));
            Assert.True(registry.TryGetDouble(in attack, fieldId, out _));
            Assert.True(registry.TryGetDouble(in damage, fieldId, out _));
        }
        Assert.True(objectAccessor.TryGet(in boxedCalculation, MobaBattlePayloadFields.FieldId("target_actor_id"), out int calculationTarget));
        Assert.Equal(12, calculationTarget);
        Assert.True(objectAccessor.TryGet(in boxedCalculation, MobaBattlePayloadFields.FieldId("final_damage"), out double calculationFinal));
        Assert.Equal(42.5, calculationFinal);
        var withoutAttack = new AttackCalcInfo(null);
        withoutAttack.RawDamage.BaseValue = 9.5f;
        foreach (var path in new[] { "attacker_actor_id", "target_actor_id", "damage_type", "crit_type", "reason_kind", "reason_param",
                     "base_damage", "damage_rate", "flat_bonus", "final_damage" })
        {
            var fieldId = MobaBattlePayloadFields.FieldId(path);
            Assert.False(registry.TryGetInt(in withoutAttack, fieldId, out _));
            Assert.False(registry.TryGetDouble(in withoutAttack, fieldId, out _));
        }
        Assert.True(registry.TryGetDouble(in withoutAttack, MobaBattlePayloadFields.FieldId("raw_damage"), out var raw));
        Assert.Equal(9.5, raw);
        AttackCalcInfo missingCalculation = null!;
        Assert.False(registry.TryGetInt(in missingCalculation, targetField, out _));
        Assert.False(registry.TryGetDouble(in missingCalculation, MobaBattlePayloadFields.FieldId("raw_damage"), out _));
        object boxedDamage = damage;
        Assert.True(objectAccessor.TryGet(in boxedDamage, MobaBattlePayloadFields.FieldId("damage_value"), out double boxedValue));
        Assert.Equal(30.25, boxedValue);
        Assert.False(objectAccessor.TryGet(in boxedDamage, MobaBattlePayloadFields.FieldId("damage_value"), out int _));
        foreach (var path in new[] { "attacker_actor_id", "target_actor_id", "damage_value", "reason_kind", "reason_param", "source_actor_id" })
        {
            var legacyId = SkillRulePayloadFields.LegacyFieldId(path);
            foreach (object payload in new object[] { attack, calc, damage, buffStage })
            {
                Assert.False(objectAccessor.TryGet(in payload, legacyId, out int _));
                Assert.False(objectAccessor.TryGet(in payload, legacyId, out double _));
                Assert.False(registry.TryGetInt(in payload, legacyId, out _));
                Assert.False(registry.TryGetDouble(in payload, legacyId, out _));
            }
        }

        void AssertPayload<T>(T payload, params (string Path, double Value, bool SupportsInt)[] expected)
        {
            Assert.True(MobaGeneratedPayloadAccessorManifest.TryGetFields(typeof(T), out var fields));
            Assert.Equal(expected.Length, fields.Count);
            Assert.True(MobaGeneratedPayloadAccessorManifest.TryGetFieldSupport(typeof(T), out var supports));
            object boxed = payload!;
            foreach (var (path, value, supportsInt) in expected)
            {
                var field = Assert.Single(fields, candidate => candidate.Path == path);
                Assert.Equal(MobaBattlePayloadFields.FieldId(path), field.Id);
                Assert.Equal(supportsInt, field.SupportsInt);
                Assert.True(supports(field.Id));
                Assert.True(registry.TryIsFieldSupported(typeof(T), field.Id, out var supported) && supported);
                Assert.True(registry.TryGetDouble(in payload, field.Id, out var number));
                Assert.Equal(value, number);
                Assert.True(registry.TryGetDouble(in boxed, field.Id, out number));
                Assert.Equal(value, number);
                Assert.True(registry.TryGetDouble<object>(in boxed, field.Id, out number));
                Assert.Equal(value, number);
                Assert.True(objectAccessor.TryGet(in boxed, field.Id, out double objectNumber));
                Assert.Equal(value, objectNumber);
                Assert.Equal(supportsInt, registry.TryGetInt(in payload, field.Id, out var integer));
                Assert.Equal(supportsInt ? (int)value : 0, integer);
                Assert.Equal(supportsInt, registry.TryGetInt(in boxed, field.Id, out integer));
                Assert.Equal(supportsInt ? (int)value : 0, integer);
                Assert.Equal(supportsInt, registry.TryGetInt<object>(in boxed, field.Id, out integer));
                Assert.Equal(supportsInt ? (int)value : 0, integer);
                Assert.Equal(supportsInt, objectAccessor.TryGet(in boxed, field.Id, out int objectInteger));
                Assert.Equal(supportsInt ? (int)value : 0, objectInteger);
            }
            var unknown = MobaBattlePayloadFields.FieldId("unmapped_test_field");
            Assert.False(supports(unknown));
            Assert.False(registry.TryGetDouble(in payload, unknown, out _));
            Assert.False(registry.TryGetInt(in boxed, unknown, out _));
            Assert.False(objectAccessor.TryGet(in boxed, unknown, out int _));
            Assert.False(objectAccessor.TryGet(in boxed, unknown, out double _));
        }
    }

    [Fact]
    public void Map_gameplay_bootstrap_spawns_first_minion_wave()
    {
        using var bootstrapper = CreateLaneBattle();
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();

        var services = bootstrapper.RuntimeServices!;
        var gameplay = services.Resolve<MobaGameplayService>();
        var maps = services.Resolve<AbilityKit.Demo.Moba.Services.Map.IMobaMapRuntimeService>();
        var waves = services.Resolve<MobaMinionWaveService>();
        Assert.True(gameplay.IsRunning);
        Assert.True(maps.IsLoaded);
        Assert.Equal(gameplay.CurrentGameplay.MapId, maps.CurrentMap.Id);

        for (var i = 0; i < 40 && waves.ActiveCount < 12; i++) bootstrapper.Tick();

        Assert.Equal(1, waves.CommittedWaveCount);
        Assert.True(waves.ActiveCount > 0);
        var spawned = services.Resolve<MobaActorRegistry>().Entries
            .Where(entry => entry.Value != null && entry.Value.hasEntityMainType &&
                entry.Value.hasUnitSubType &&
                entry.Value.entityMainType.Value == EntityMainType.Unit &&
                entry.Value.unitSubType.Value == UnitSubType.Minion)
            .ToArray();
        Assert.Equal(waves.ActiveCount, spawned.Length);
        var runtimes = new List<MobaMinionRuntimeView>();
        Assert.Equal(waves.ActiveCount, waves.CopyActiveRuntimeViews(runtimes));
        Assert.Contains(runtimes, runtime => runtime.Archetype == MobaMinionArchetype.Melee);
        Assert.Contains(runtimes, runtime => runtime.Archetype == MobaMinionArchetype.Ranged);
        Assert.All(spawned, entry =>
        {
            Assert.True(entry.Value.hasTeam);
            Assert.True(entry.Value.hasTransform);
            Assert.True(entry.Value.hasAttributeGroup);
            Assert.True(entry.Value.hasModelId);
            Assert.True(entry.Value.modelId.Value > 0);
        });

        var actorSpawns = services.Resolve<MobaActorSpawnSnapshotService>();
        var minionSpawns = new List<AbilityKit.Protocol.Moba.StateSync.MobaActorSpawnSnapshotEntry>();
        for (var frame = bootstrapper.Context.LastFrame + 1; frame <= bootstrapper.Context.LastFrame + 4; frame++)
        {
            if (!actorSpawns.TryGetSnapshot(new FrameIndex(frame), out var spawnSnapshot)) continue;
            Assert.Equal(AbilityKit.Protocol.Moba.MobaOpCodes.Snapshot.ActorSpawn, spawnSnapshot.OpCode);
            minionSpawns.AddRange(AbilityKit.Protocol.Moba.StateSync.MobaActorSpawnSnapshotCodec
                .Deserialize(spawnSnapshot.Payload)
                .Where(entry => entry.Kind == (int)AbilityKit.Protocol.Moba.StateSync.SpawnEntityKind.Minion));
            if (minionSpawns.Count == 12) break;
        }
        Assert.Equal(12, minionSpawns.Count);
        var actorsById = spawned.ToDictionary(entry => entry.Key, entry => entry.Value);
        Assert.All(minionSpawns, entry =>
        {
            Assert.True(entry.NetId > 0);
            Assert.True(entry.EntityVersion > 0);
            Assert.Contains(entry.Code, new[] { 1101, 1102 });
            Assert.True(actorsById.ContainsKey(entry.NetId));
            Assert.True(maps.IsPositionWalkable(
                new AbilityKit.Core.Mathematics.Vec3(entry.X, entry.Y, entry.Z)));
        });
    }

    [Theory]
    [InlineData(SyncMode.Lockstep)]
    [InlineData(SyncMode.SnapshotAuthority)]
    public void Ranged_minions_chase_and_launch_authoritative_projectiles_when_in_range(SyncMode syncMode)
    {
        using var bootstrapper = CreateLaneBattle(syncMode);
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();

        var services = bootstrapper.RuntimeServices!;
        var waves = services.Resolve<MobaMinionWaveService>();
        var combat = services.Resolve<MobaMinionCombatService>();
        var projectileLinks = services.Resolve<AbilityKit.Demo.Moba.Services.Projectile.MobaProjectileLinkService>();
        var observedRangedAttack = false;
        var observedProjectile = false;
        var attacks = new List<MobaMinionAttackEvent>();
        var actors = services.Resolve<MobaActorRegistry>();
        var events = services.Resolve<AbilityKit.Triggering.Eventing.IEventBus>();
        var eventId = TriggeringIdUtil.GetEventEid(MobaMinionEvents.Attack);
        var published = new List<(string Channel, MobaMinionAttackEvent Payload)>();
        using var typed = events.Subscribe(new EventKey<MobaMinionAttackEvent>(eventId),
            payload => published.Add(("typed", payload)));
        using var boxed = events.Subscribe(new EventKey<object>(eventId),
            payload => published.Add(("object", Assert.IsType<MobaMinionAttackEvent>(payload))));
        for (var frame = 0; frame < 1200 && (!observedRangedAttack || !observedProjectile); frame++)
        {
            bootstrapper.Tick();
            combat.DrainAttacks(attacks);
            Assert.Equal(attacks.SelectMany(payload => new[] { ("typed", payload), ("object", payload) }), published);
            published.Clear();
            observedRangedAttack = attacks.Any(attack => attack.Archetype == MobaMinionArchetype.Ranged);
            observedProjectile |= projectileLinks.ActiveCount > 0 || actors.Entries.Any(entry =>
                entry.Value != null && entry.Value.hasEntityMainType &&
                entry.Value.entityMainType.Value == EntityMainType.Projectile);
        }

        Assert.True(waves.ActiveCount > 0);
        Assert.True(observedRangedAttack, "Ranged minions should enter range and emit their attack event.");
        Assert.True(observedProjectile, "Ranged attacks should use the authoritative projectile actor/link lifecycle.");
    }

    [Theory]
    [InlineData(SyncMode.Lockstep)]
    [InlineData(SyncMode.SnapshotAuthority)]
    public void Minion_death_dispatches_the_kill_payload_in_both_worlds(SyncMode syncMode)
    {
        using var bootstrapper = CreateLaneBattle(syncMode);
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var frame = 0; frame < 8 && bootstrapper.Context.EcsWorld == null; frame++) bootstrapper.Tick();
        bootstrapper.SetupBattle();

        var services = bootstrapper.RuntimeServices!;
        var waves = services.Resolve<MobaMinionWaveService>();
        for (var frame = 0; frame < 40 && waves.ActiveCount < 2; frame++) bootstrapper.Tick();
        var minions = new List<MobaMinionRuntimeView>();
        waves.CopyActiveRuntimeViews(minions);
        var killer = minions.First(runtime => runtime.Team == Team.Team1);
        var victim = minions.First(runtime => runtime.Team == Team.Team2);
        Assert.True(services.Resolve<MobaActorRegistry>().TryGet(victim.ActorId, out var actor));

        var events = services.Resolve<AbilityKit.Triggering.Eventing.IEventBus>();
        var eventId = TriggeringIdUtil.GetEventEid(MobaMinionEvents.Killed);
        var published = new List<(string Channel, MobaMinionKilledEvent Payload)>();
        using var typed = events.Subscribe(new EventKey<MobaMinionKilledEvent>(eventId),
            payload => published.Add(("typed", payload)));
        using var boxed = events.Subscribe(new EventKey<object>(eventId),
            payload => published.Add(("object", Assert.IsType<MobaMinionKilledEvent>(payload))));

        var damage = services.Resolve<DamagePipelineService>();
        var combat = services.Resolve<MobaMinionCombatService>();
        var drained = new List<MobaMinionKilledEvent>();
        Assert.NotNull(ExecuteLethalDamage(damage, killer.ActorId, victim.ActorId, actor.GetMobaAttrs().Hp));
        combat.DrainKills(drained);
        var kill = Assert.Single(drained);
        Assert.Equal(victim.ActorId, kill.ActorId);
        Assert.Equal(killer.ActorId, kill.KillerActorId);
        Assert.Equal(victim.WaveId, kill.WaveId);
        Assert.Equal(victim.Archetype, kill.Archetype);
        Assert.Equal(new[] { ("typed", kill), ("object", kill) }, published);
    }

    [Fact]
    public void Battle_rollback_restores_projectile_link_for_next_tick_consumer()
    {
        using var bootstrapper = CreateLaneBattle();
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();

        var services = bootstrapper.RuntimeServices!;
        var links = services.Resolve<AbilityKit.Demo.Moba.Services.Projectile.MobaProjectileLinkService>();
        var projectiles = services.Resolve<IProjectileService>();
        var actors = services.Resolve<MobaActorRegistry>();
        var diagnostics = new List<AbilityKit.Demo.Moba.Services.Projectile.MobaProjectileLinkDiagnostics>();
        var projectileId = default(ProjectileId);
        var projectileActorId = 0;

        for (var frame = 0; frame < 1200 && projectileActorId == 0; frame++)
        {
            bootstrapper.Tick();
            diagnostics.Clear();
            links.CopyDiagnosticsTo(diagnostics);
            foreach (var entry in diagnostics)
            {
                if (!projectiles.TryGetRuntimeState(entry.ProjectileId, out var state)) continue;
                if (state.SpawnFrame != bootstrapper.Context.LastFrame) continue;
                if (!actors.TryGet(entry.ActorId, out var actor) || actor == null || !actor.isFlyingProjectileTag) continue;
                projectileId = entry.ProjectileId;
                projectileActorId = entry.ActorId;
                break;
            }
        }

        Assert.True(projectileActorId > 0, "A production ranged minion projectile was not observed.");
        Assert.True(projectileId.Value > 0);

        var runtimeWorld = (AbilityKit.Ability.World.Abstractions.IWorld)typeof(ConsoleBattleBootstrapper)
            .GetField("_runtimeWorld", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(bootstrapper)!;
        var registry = MobaRollbackRegistryBuilder.Create(runtimeWorld);
        var coordinator = new RollbackCoordinator(registry, new RollbackSnapshotRingBuffer(4));
        var checkpoint = new FrameIndex(bootstrapper.Context.LastFrame);
        Assert.True(coordinator.CaptureAndStore(checkpoint));

        links.UnlinkByProjectileId(projectileId);
        Assert.False(links.TryGetActorId(projectileId, out _));

        Assert.True(bootstrapper.TryRestoreSimulationFrame(coordinator, checkpoint, out var restoreResult), restoreResult.ToString());
        Assert.True(links.TryGetActorId(projectileId, out var restoredActorId));
        Assert.Equal(projectileActorId, restoredActorId);

        bootstrapper.Tick(0.0001f);

        Assert.True(projectiles.TryGetRuntimeState(projectileId, out _), "The target-frame physical projectile was consumed before the next tick.");
        Assert.True(links.TryGetActorId(projectileId, out restoredActorId));
        Assert.Equal(projectileActorId, restoredActorId);
    }

    [Theory]
    [InlineData(SyncMode.Lockstep)]
    [InlineData(SyncMode.SnapshotAuthority)]
    public void Minion_terminal_producer_dispatches_structure_damage_once_in_both_worlds(SyncMode syncMode)
    {
        using var bootstrapper = CreateLaneBattle(syncMode);
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var frame = 0; frame < 8 && bootstrapper.Context.EcsWorld == null; frame++) bootstrapper.Tick();
        bootstrapper.SetupBattle();

        var services = bootstrapper.RuntimeServices!;
        var waves = services.Resolve<MobaMinionWaveService>();
        var actors = services.Resolve<MobaActorRegistry>();
        var route = services.Resolve<IMobaMinionRouteRuntimeConfig>().DefaultRoute;
        var structures = services.Resolve<MobaStructureService>();
        Assert.Equal(MobaMinionTerminalPolicy.BaseDamageEvent, route.TerminalPolicy);
        for (var frame = 0; frame < 40 && waves.ActiveCount < 2; frame++) bootstrapper.Tick();
        var minions = new List<MobaMinionRuntimeView>();
        waves.CopyActiveRuntimeViews(minions);
        var minion = minions.First(runtime => runtime.Team == Team.Team1);
        Assert.True(actors.TryGet(minion.ActorId, out var actor));
        Assert.True(structures.TryGetNextTarget((int)Team.Team2, out var targetId));
        Assert.True(actors.TryGet(targetId, out var target));
        Assert.Equal(UnitSubType.Tower, target.unitSubType.Value);

        var eventId = TriggeringIdUtil.GetEventEid(MobaMinionEvents.BaseDamage);
        var events = services.Resolve<AbilityKit.Triggering.Eventing.IEventBus>();
        var channels = new List<string>();
        var initialHp = target.GetMobaAttrs().Hp;
        using var typed = events.Subscribe(new EventKey<MobaMinionBaseDamageEvent>(eventId), payload =>
        {
            if (payload.ActorId != minion.ActorId) return;
            channels.Add("typed");
            Assert.Equal(initialHp, target.GetMobaAttrs().Hp);
        });
        using var boxed = events.Subscribe(new EventKey<object>(eventId), payload =>
        {
            if (payload is MobaMinionBaseDamageEvent request && request.ActorId == minion.ActorId)
                channels.Add("object");
        });

        var root = new GlobalEventRecordingRoot();
        using (RegisterGlobalRule(services, 970006, MobaMinionEvents.BaseDamage, root))
            MoveToTerminal(minion, actor);

        var terminalEvents = new List<MobaMinionBaseDamageEvent>();
        waves.DrainBaseDamageEvents(terminalEvents);
        var terminal = Assert.Single(terminalEvents, payload => payload.ActorId == minion.ActorId);
        Assert.Equal((int)Team.Team2, terminal.TargetTeamId);
        Assert.Equal(new[] { "typed", "object" }, channels);
        Assert.Equal(initialHp - terminal.Damage, target.GetMobaAttrs().Hp);
        Assert.Equal(terminal, Assert.IsType<MobaMinionBaseDamageEvent>(Assert.Single(root.Payloads)));

        var otherMinion = minions.First(runtime => runtime.Team == Team.Team2);
        Assert.True(actors.TryGet(otherMinion.ActorId, out var otherActor));
        MoveToTerminal(otherMinion, otherActor);
        terminalEvents.Clear();
        waves.DrainBaseDamageEvents(terminalEvents);
        Assert.Single(terminalEvents, payload => payload.ActorId == otherMinion.ActorId);
        Assert.Single(root.Payloads);

        void MoveToTerminal(MobaMinionRuntimeView runtime, global::ActorEntity entity)
        {
            var waypoints = runtime.Team == Team.Team1 ? route.Waypoints : route.Waypoints.Reverse();
            foreach (var waypoint in waypoints)
            {
                var pose = entity.transform.Value;
                entity.ReplaceTransform(new Transform3(waypoint, pose.Rotation, pose.Scale));
                waves.SetAiState(runtime.ActorId, MobaMinionAiState.FollowingRoute);
                waves.Tick();
                if (!waves.TryGetRuntime(runtime.ActorId, out _)) break;
            }
            waves.Tick();
        }
    }

    [Theory]
    [InlineData(SyncMode.Lockstep, 1, 2)]
    [InlineData(SyncMode.Lockstep, 2, 1)]
    [InlineData(SyncMode.SnapshotAuthority, 1, 2)]
    [InlineData(SyncMode.SnapshotAuthority, 2, 1)]
    public void Minion_push_destroys_tower_then_base_and_publishes_winner(SyncMode syncMode, int sourceTeam, int targetTeam)
    {
        using var bootstrapper = CreateLaneBattle(syncMode);
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();

        var services = bootstrapper.RuntimeServices!;
        var events = services.Resolve<AbilityKit.Triggering.Eventing.IEventBus>();
        var gameplay = services.Resolve<MobaGameplayService>();
        var actorRegistry = services.Resolve<MobaActorRegistry>();
        var teamTwoTower = actorRegistry.Entries.Single(entry => entry.Value != null &&
            entry.Value.hasEntityMainType && entry.Value.entityMainType.Value == EntityMainType.Unit &&
            entry.Value.hasUnitSubType && entry.Value.unitSubType.Value == UnitSubType.Tower &&
            entry.Value.hasTeam && (int)entry.Value.team.Value == targetTeam);
        var damageEventId = TriggeringIdUtil.GetEventEid(MobaStructureEvents.Damaged);
        var destroyEventId = TriggeringIdUtil.GetEventEid(MobaStructureEvents.Destroyed);
        var published = new List<(string Channel, MobaStructureEventArgs Payload)>();
        using var damaged = events.Subscribe(new EventKey<MobaStructureEventArgs>(damageEventId),
            payload => published.Add(("damaged.typed", payload)));
        using var boxedDamaged = events.Subscribe(new EventKey<object>(damageEventId),
            payload => published.Add(("damaged.object", Assert.IsType<MobaStructureEventArgs>(payload))));
        using var destroyed = events.Subscribe(new EventKey<MobaStructureEventArgs>(destroyEventId),
            payload => published.Add(("destroyed.typed", payload)));
        using var boxedDestroyed = events.Subscribe(new EventKey<object>(destroyEventId),
            payload => published.Add(("destroyed.object", Assert.IsType<MobaStructureEventArgs>(payload))));

        void Push(int damage)
        {
            var request = new MobaMinionBaseDamageEvent(1, 90001, sourceTeam, targetTeam, damage, bootstrapper.Context.LastFrame);
            events.Publish(
                new EventKey<MobaMinionBaseDamageEvent>(
                    AbilityKit.Demo.Moba.Services.TriggeringIdUtil.GetEventEid(MobaMinionEvents.BaseDamage)),
                in request);
            object boxedRequest = request;
            events.Publish(
                new EventKey<object>(
                    AbilityKit.Demo.Moba.Services.TriggeringIdUtil.GetEventEid(MobaMinionEvents.BaseDamage)),
                in boxedRequest);
        }

        Push(1000000);
        Assert.Equal(MobaGameplayPhase.Running, gameplay.Phase);
        var towerDamage = published[0].Payload;
        Assert.Equal(teamTwoTower.Key, towerDamage.StructureActorId);
        Assert.Equal(targetTeam, towerDamage.TeamId);
        Assert.Equal(0f, towerDamage.RemainingHp);
        Assert.Equal(new[] { ("damaged.typed", towerDamage), ("damaged.object", towerDamage),
            ("destroyed.typed", towerDamage), ("destroyed.object", towerDamage) }, published);
        boxedDestroyed.Dispose();
        published.Clear();

        bootstrapper.Tick();
        Push(1000000);
        Assert.Equal(MobaGameplayPhase.Ended, gameplay.Phase);
        Assert.Equal("base_destroyed", gameplay.LastResult.Reason);
        Assert.Equal(sourceTeam, gameplay.LastResult.WinTeamId);
        var baseDamage = published[0].Payload;
        Assert.NotEqual(towerDamage.StructureActorId, baseDamage.StructureActorId);
        Assert.Equal(0f, baseDamage.RemainingHp);
        Assert.Equal(new[] { ("damaged.typed", baseDamage), ("damaged.object", baseDamage),
            ("destroyed.typed", baseDamage) }, published);

        var matchSnapshot = new MobaGameplayMatchSnapshotService(
            gameplay, services.Resolve<MobaGameplayVariableService>());
        Assert.True(matchSnapshot.TryGetSnapshot(new FrameIndex(1000), out var endedSnapshot));
        Assert.True(GameplayMatchSnapshotCodec.TryDecode(endedSnapshot.Payload, out var matchData));
        Assert.Equal(GameplayClockPhase.Ended, matchData.Phase);
        Assert.Equal(sourceTeam, matchData.WinTeamId);
        Assert.Equal("base_destroyed", matchData.EndReason);

        published.Clear();
        Push(1000000);
        Assert.Empty(published);
        Assert.Equal(sourceTeam, gameplay.LastResult.WinTeamId);
        Assert.True(teamTwoTower.Value.hasAttributeGroup);
        Assert.Equal(0f, teamTwoTower.Value.GetMobaAttrs().Hp);
    }

    [Fact]
    public void Gameplay_start_rejects_missing_trigger_binding_service()
    {
        using var bootstrapper = new ConsoleBattleBootstrapper(BattleStartConfig.CreateDefault());
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();

        var gameplay = bootstrapper.RuntimeServices!.Resolve<MobaGameplayService>();
        var gameplayId = gameplay.CurrentGameplayId;
        gameplay.Reset();
        var field = typeof(MobaGameplayService).GetField("_triggerBindings",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        field.SetValue(gameplay, null);

        Assert.False(gameplay.TryPrepareStart(gameplayId, out var error));
        Assert.Contains("binding service is missing", error);
        Assert.Equal(MobaGameplayPhase.NotStarted, gameplay.Phase);
    }

    [Fact]
    public void Character_action_snapshot_codec_preserves_actor_identity_and_frame()
    {
        var entries = new[]
        {
            new CharacterActionData(41, 2, 105, "life/alive/action/casting",
                ((long)41 << 32) | 100u, 100, 5, 77, 7001)
        };
        var payload = CharacterActionSnapshotCodec.Encode(entries);
        Assert.True(CharacterActionSnapshotCodec.TryDecode(payload, out var decoded));
        Assert.Single(decoded);
        Assert.Equal(2, decoded[0].EntityVersion);
        Assert.Equal(105, decoded[0].SnapshotFrame);
        Assert.Equal(77, decoded[0].CastInstanceId);
        Assert.False(CharacterActionSnapshotCodec.TryDecode(payload[..^1], out _));
        Assert.Throws<InvalidOperationException>(() => CharacterActionSnapshotCodec.Encode(
            new[] { entries[0], entries[0] }));
    }

    [Fact]
    public void Gameplay_snapshot_codecs_read_v1_and_reject_truncated_v2()
    {
        using var matchStream = new MemoryStream();
        using (var writer = new BinaryWriter(matchStream, System.Text.Encoding.UTF8, true))
        {
            writer.Write(1);
            writer.Write(1);
            writer.Write((int)GameplayClockPhase.Ended);
            writer.Write(3d);
            writer.Write(2d);
            writer.Write(1);
            writer.Write(90);
            writer.Write("score_limit");
        }
        Assert.True(GameplayMatchSnapshotCodec.TryDecode(matchStream.ToArray(), out var oldMatch));
        Assert.Equal(string.Empty, oldMatch.MatchId);
        Assert.Equal(0, oldMatch.SnapshotFrame);

        var current = new GameplayMatchData(1, GameplayClockPhase.Ended, 3, 2, 1, 90,
            "score_limit", "match-42", 95);
        var encoded = GameplayMatchSnapshotCodec.Encode(in current);
        Assert.True(GameplayMatchSnapshotCodec.TryDecode(encoded, out var decoded));
        Assert.Equal("match-42", decoded.MatchId);
        Assert.Equal(95, decoded.SnapshotFrame);
        Assert.False(GameplayMatchSnapshotCodec.TryDecode(encoded[..^1], out _));

        using var clockStream = new MemoryStream();
        using (var writer = new BinaryWriter(clockStream, System.Text.Encoding.UTF8, true))
        {
            writer.Write(1);
            writer.Write(1);
            writer.Write((int)GameplayClockPhase.Ended);
            writer.Write(120000);
            writer.Write(30000);
        }
        Assert.True(GameplayClockSnapshotCodec.TryDecode(clockStream.ToArray(), out var oldClock));
        Assert.Equal(string.Empty, oldClock.MatchId);
        var clock = new GameplayClockData(1, GameplayClockPhase.Ended, 120000, 30000,
            "match-42", 95);
        var encodedClock = GameplayClockSnapshotCodec.Encode(in clock);
        Assert.True(GameplayClockSnapshotCodec.TryDecode(encodedClock, out var decodedClock));
        Assert.Equal("match-42", decodedClock.MatchId);
        Assert.Equal(95, decodedClock.SnapshotFrame);
        Assert.False(GameplayClockSnapshotCodec.TryDecode(encodedClock[..^1], out _));
    }

    [Fact]
    public void Trigger_config_schedules_hero_respawn_and_publishes_remaining_time()
    {
        using var bootstrapper = new ConsoleBattleBootstrapper(BattleStartConfig.CreateDefault());
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();
        for (var i = 0; i < 10; i++) bootstrapper.Tick();

        var services = bootstrapper.RuntimeServices!;
        var actors = services.Resolve<MobaActorRegistry>();
        var heroes = actors.Entries.Where(entry => entry.Value != null && entry.Value.hasTeam &&
            entry.Value.hasUnitSubType && entry.Value.unitSubType.Value == UnitSubType.Hero &&
            entry.Value.hasAttributeGroup && entry.Value.hasResourceContainer).ToArray();
        var victim = heroes.First(entry => entry.Value.team.Value == Team.Team1);
        var killer = heroes.First(entry => entry.Value.team.Value == Team.Team2);
        var respawns = services.Resolve<MobaGameplayRespawnService>();
        var gameplay = services.Resolve<MobaGameplayService>();
        var damage = services.Resolve<DamagePipelineService>();

        ExecuteLethalDamage(damage, killer.Key, victim.Key, victim.Value.GetMobaAttrs().Hp);
        var pending = Assert.Single(respawns.CapturePending());
        Assert.Equal(victim.Key, pending.ActorId);
        Assert.InRange(pending.RemainingMilliseconds, 4999, 5000);

        var emitter = new MobaGameplayRespawnSnapshotService(respawns);
        Assert.True(emitter.TryGetSnapshot(new FrameIndex(10000), out var snapshot));
        Assert.Equal(GameplayRespawnSnapshotCodec.OpCode, snapshot.OpCode);
        Assert.True(GameplayRespawnSnapshotCodec.TryDecode(snapshot.Payload, out var decoded));
        Assert.Equal(victim.Key, Assert.Single(decoded).ActorId);

        gameplay.Tick(5f);
        respawns.Tick();
        Assert.Empty(respawns.CapturePending());
        Assert.True(victim.Value.GetMobaAttrs().Hp > 0f);
        Assert.True(emitter.TryGetSnapshot(new FrameIndex(10001), out var cleared));
        Assert.True(GameplayRespawnSnapshotCodec.TryDecode(cleared.Payload, out var empty));
        Assert.Empty(empty);
    }

    [Theory]
    [InlineData(UnitSubType.None)]
    [InlineData(UnitSubType.Minion)]
    public void Hero_respawns_after_a_nonhero_kill_even_when_kill_score_is_rejected(UnitSubType killerType)
    {
        using var bootstrapper = new ConsoleBattleBootstrapper(BattleStartConfig.CreateDefault());
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();
        for (var i = 0; i < 10; i++) bootstrapper.Tick();
        var services = bootstrapper.RuntimeServices!;
        var heroes = services.Resolve<MobaActorRegistry>().Entries.Where(entry => entry.Value != null &&
            entry.Value.hasTeam && entry.Value.hasUnitSubType && entry.Value.unitSubType.Value == UnitSubType.Hero &&
            entry.Value.hasAttributeGroup && entry.Value.hasResourceContainer).ToArray();
        var victim = heroes.First(entry => entry.Value.team.Value == Team.Team1);
        var killer = heroes.First(entry => entry.Value.team.Value == Team.Team2);
        killer.Value.ReplaceUnitSubType(killerType);
        ExecuteLethalDamage(services.Resolve<DamagePipelineService>(), killer.Key, victim.Key, victim.Value.GetMobaAttrs().Hp);
        Assert.Equal(0d, services.Resolve<MobaGameplayVariableService>().Get(1002));
        var respawns = services.Resolve<MobaGameplayRespawnService>();
        Assert.Equal(victim.Key, Assert.Single(respawns.CapturePending()).ActorId);
        services.Resolve<MobaGameplayService>().Tick(5f);
        respawns.Tick();
        Assert.Empty(respawns.CapturePending());
        Assert.True(victim.Value.GetMobaAttrs().Hp > 0f);
    }

    [Fact]
    public void Damage_context_lifecycle_is_independent_from_optional_trace()
    {
        using var bootstrapper = new ConsoleBattleBootstrapper(
            BattleStartConfig.CreateDefault(),
            additionalModules: new[] { new MobaTraceAdapterModule() });
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++)
        {
            bootstrapper.Tick();
        }

        bootstrapper.SetupBattle();
        for (var i = 0; i < 10; i++)
        {
            bootstrapper.Tick();
        }

        var services = bootstrapper.RuntimeServices!;
        var actors = services.Resolve<MobaActorRegistry>();
        var combatants = actors.Entries
            .Where(entry => entry.Value != null && entry.Value.hasTeam && entry.Value.hasAttributeGroup)
            .ToArray();
        var attacker = combatants.First();
        var target = combatants.First(entry => entry.Value.team.Value != attacker.Value.team.Value);
        var damage = services.Resolve<DamagePipelineService>();
        var contexts = services.Resolve<MobaExecutionContextRegistry>();
        var trace = services.Resolve<MobaTraceRegistry>();

        trace.OnDeinit(services);
        ContextLifecycleEventHandler<MobaExecutionContextNode> failingObserver =
            (in ContextLifecycleEvent<MobaExecutionContextNode> _) => throw new InvalidOperationException("observer failure");
        using var failingSubscription = contexts.Observe(failingObserver, replayExisting: false);
        var withoutTraceStart = contexts.NextContextId;
        var withoutTrace = ExecuteDamage(damage, attacker.Key, target.Key, 1f);
        failingSubscription.Dispose();

        Assert.NotNull(withoutTrace);
        AssertDamageContextChain(contexts, withoutTraceStart, expectPeriodic: true);
        Assert.False(trace.Contains(withoutTraceStart));

        trace.OnInit(services);
        trace.RegistryEvent += _ => throw new InvalidOperationException("trace observer failure");
        var withTraceStart = contexts.NextContextId;
        var withTrace = ExecuteDamage(damage, attacker.Key, target.Key, 1f);

        Assert.NotNull(withTrace);
        Assert.True(withoutTrace.Value > 0f);
        Assert.True(withTrace.Value > 0f);
        AssertDamageContextChain(contexts, withTraceStart, expectPeriodic: true);
        Assert.True(trace.Contains(withTraceStart));
        Assert.True(trace.Contains(withTraceStart + 1));
        Assert.True(trace.Contains(withTraceStart + 2));
    }

    [Fact]
    public void ConsoleWorldCompletesDeathRespawnRedeathAndSettlement()
    {
        using var bootstrapper = new ConsoleBattleBootstrapper(BattleStartConfig.CreateDefault());
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++)
        {
            bootstrapper.Tick();
        }

        bootstrapper.SetupBattle();
        for (var i = 0; i < 10; i++)
        {
            bootstrapper.Tick();
        }

        var services = bootstrapper.RuntimeServices;
        Assert.NotNull(services);
        Assert.False(services.TryResolve<MobaTraceRegistry>(out _));
        var registry = services.Resolve<MobaActorRegistry>();
        var combatants = registry.Entries
            .Where(entry => entry.Value != null && entry.Value.hasTeam && entry.Value.hasAttributeGroup && entry.Value.hasResourceContainer)
            .ToArray();
        var attacker = combatants.First();
        var target = combatants.First(entry => entry.Value.team.Value != attacker.Value.team.Value);

        var lifecycle = services.Resolve<MobaUnitLifecycleService>();
        var damage = services.Resolve<DamagePipelineService>();
        var rules = services.Resolve<MobaCombatRulesService>();
        var gameplay = services.Resolve<MobaGameplayService>();
        Assert.Equal(MobaGameplayPhase.Running, gameplay.Phase);

        var firstDeath = ExecuteLethalDamage(damage, attacker.Key, target.Key, target.Value.GetMobaAttrs().Hp);
        Assert.Equal(0f, firstDeath.TargetHp, 3);
        Assert.Equal(MobaCombatRuleFailure.Dead, rules.CanBeSearchedTarget(attacker.Key, target.Key).Failure);

        var firstRespawn = lifecycle.TryRespawn(target.Key, healthRatio: 0.5f);
        Assert.True(firstRespawn.Succeeded);
        Assert.True(rules.CanBeSearchedTarget(attacker.Key, target.Key).Passed);
        Assert.Equal(MobaUnitRespawnFailure.AlreadyAlive, lifecycle.TryRespawn(target.Key).Failure);

        var secondDeath = ExecuteLethalDamage(damage, attacker.Key, target.Key, firstRespawn.RestoredHp);
        Assert.Equal(0f, secondDeath.TargetHp, 3);
        Assert.True(lifecycle.TryRespawn(target.Key).Succeeded);

        Assert.True(gameplay.End("team_defeated", winTeamId: (int)attacker.Value.team.Value));
        Assert.Equal(MobaGameplayPhase.Ended, gameplay.Phase);
        Assert.Equal((int)attacker.Value.team.Value, gameplay.LastResult.WinTeamId);
    }

    [Fact]
    public void Fifth_enemy_hero_kill_ends_game_for_scoring_team()
    {
        using var bootstrapper = new ConsoleBattleBootstrapper(BattleStartConfig.CreateDefault());
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();
        for (var i = 0; i < 10; i++) bootstrapper.Tick();

        var services = bootstrapper.RuntimeServices!;
        var actors = services.Resolve<MobaActorRegistry>();
        var heroes = actors.Entries.Where(entry => entry.Value != null && entry.Value.hasTeam &&
            entry.Value.hasUnitSubType && entry.Value.unitSubType.Value == UnitSubType.Hero &&
            entry.Value.hasAttributeGroup && entry.Value.hasResourceContainer).ToArray();
        var victim = heroes.First(entry => entry.Value.team.Value == Team.Team1);
        var killer = heroes.First(entry => entry.Value.team.Value == Team.Team2);
        var gameplay = services.Resolve<MobaGameplayService>();
        var scores = services.Resolve<MobaGameplayVariableService>();
        var respawns = services.Resolve<MobaGameplayRespawnService>();
        var killScores = services.Resolve<TeamDeathmatchKillScoreService>();
        var lifecycle = services.Resolve<MobaUnitLifecycleService>();
        var damage = services.Resolve<DamagePipelineService>();
        Assert.Equal(0d, scores.Get(1002));
        var suicide = new UnitDieEventPayload(killer.Key, killer.Key, 0, 0, 0, 1f);
        Assert.False(killScores.TryAwardHeroKill(in suicide, 1000, 1d, out _, out _));
        var ally = heroes.First(entry => entry.Key != killer.Key && entry.Value.team.Value == Team.Team2);
        var friendlyKill = new UnitDieEventPayload(ally.Key, killer.Key, 0, 0, 0, 1f);
        Assert.False(killScores.TryAwardHeroKill(in friendlyKill, 1000, 1d, out _, out _));
        Assert.Equal(0d, scores.Get(1002));
        var deaths = 0;
        var dieEventId = TriggeringIdUtil.GetEventEid(MobaUnitTriggering.Events.Die);
        using var deathSubscription = services.Resolve<AbilityKit.Triggering.Eventing.IEventBus>()
            .Subscribe(new AbilityKit.Core.Eventing.EventKey<object>(dieEventId), _ => deaths++);

        for (var kill = 1; kill <= 5; kill++)
        {
            ExecuteLethalDamage(damage, killer.Key, victim.Key, victim.Value.GetMobaAttrs().Hp);
            if (kill < 5) Assert.Equal(kill, deaths);
            Assert.Equal(kill, scores.Get(1002));
            Assert.Equal(0d, scores.Get(1001));
            if (kill < 5)
            {
                Assert.Equal(MobaGameplayPhase.Running, gameplay.Phase);
                Assert.Equal(victim.Key, Assert.Single(respawns.CapturePending()).ActorId);
                Assert.True(lifecycle.TryRespawn(victim.Key).Succeeded);
                Assert.Empty(respawns.CapturePending());
            }
        }

        Assert.Equal(MobaGameplayPhase.Ended, gameplay.Phase);
        Assert.Empty(respawns.CapturePending());
        Assert.Equal((int)Team.Team2, gameplay.LastResult.WinTeamId);
    }

    [Theory]
    [InlineData(SyncMode.Lockstep)]
    [InlineData(SyncMode.SnapshotAuthority)]
    public void Configured_time_limit_ends_game_as_draw(SyncMode syncMode)
    {
        var startConfig = BattleStartConfig.CreateDefault();
        startConfig.SyncMode = syncMode;
        startConfig.GameplayId = 2;
        using var bootstrapper = new ConsoleBattleBootstrapper(startConfig);
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();
        for (var i = 0; i < 10; i++) bootstrapper.Tick();

        var gameplay = bootstrapper.RuntimeServices!.Resolve<MobaGameplayService>();
        Assert.Equal(MobaGameplayPhase.Running, gameplay.Phase);
        Assert.Equal(600000, gameplay.GetClockState().DurationMilliseconds);
        Assert.Equal(600f - gameplay.ElapsedSeconds, gameplay.GetClockState().RemainingSeconds, 2);
        Assert.True(bootstrapper.RuntimeServices.Resolve<MobaSnapshotRouter>()
            .GetHealth().HasEmitter(typeof(MobaGameplayClockSnapshotService)));
        var clockEmitter = new MobaGameplayClockSnapshotService(gameplay);
        Assert.True(clockEmitter.TryGetSnapshot(new FrameIndex(10000), out var first));
        Assert.Equal(GameplayClockSnapshotCodec.OpCode, first.OpCode);
        Assert.True(GameplayClockSnapshotCodec.TryDecode(first.Payload, out var firstClock));
        Assert.Equal(gameplay.GetClockState().RemainingMilliseconds, firstClock.RemainingMilliseconds);
        Assert.Equal(gameplay.GetClockState().ElapsedMilliseconds, firstClock.ElapsedMilliseconds);
        Assert.False(clockEmitter.TryGetSnapshot(new FrameIndex(10001), out _));
        var bus = bootstrapper.RuntimeServices.Resolve<AbilityKit.Triggering.Eventing.IEventBus>();
        var lifecycleEvents = new List<(string Name, GameplayLifecycleEventArgs Args)>();
        var objectCount = 0;
        var emptyCount = 0;
        using var emptySubscription = bus.Subscribe(new EventKey<GameplayLifecycleEventArgs>(TriggeringIdUtil.GetEventEid(string.Empty)),
            _ => emptyCount++);
        gameplay.PublishGameplayEvent(null!, "ignored");
        gameplay.PublishGameplayEvent(string.Empty, "ignored");
        Assert.Equal(0, emptyCount);
        using var tickSubscription = Subscribe(GameplayTriggerEvents.Tick);
        using var expiredSubscription = Subscribe(GameplayTriggerEvents.TimeExpired);
        using var endedSubscription = Subscribe(GameplayTriggerEvents.Ended);
        using var startedSubscription = Subscribe(GameplayTriggerEvents.Started);
        using var scoreSubscription = Subscribe(GameplayTriggerEvents.ScoreChanged);
        using var tickObject = bus.Subscribe(new EventKey<object>(TriggeringIdUtil.GetEventEid(GameplayTriggerEvents.Tick)), _ => objectCount++);
        const string configuredEvent = "gameplay.rule_expired";
        using var configuredSubscription = Subscribe(configuredEvent);
        using var configuredObjectSubscription = bus.Subscribe(new EventKey<object>(TriggeringIdUtil.GetEventEid(configuredEvent)), _ => objectCount++);
        var timeRule = new MobaTimeLimitRule(1f, configuredEvent);
        timeRule.Start(gameplay);
        timeRule.Tick(1f);
        timeRule.Tick(1f);
        timeRule.Stop();
        Assert.Equal(configuredEvent, Assert.Single(lifecycleEvents).Name);
        Assert.Equal("time_expired", lifecycleEvents[0].Args.Reason);
        Assert.Equal(gameplay.ElapsedSeconds, lifecycleEvents[0].Args.ElapsedSeconds);
        Assert.Equal(0f, lifecycleEvents[0].Args.DeltaSeconds);
        lifecycleEvents.Clear();
        gameplay.PublishScoreChanged("test_score", 1, 2d);
        gameplay.Tick(gameplay.CurrentGameplay.DefaultDurationMs / 1000f);
        Assert.Equal(MobaGameplayPhase.Ended, gameplay.Phase);
        Assert.Equal(0f, gameplay.GetClockState().RemainingSeconds);
        Assert.Equal(0, gameplay.LastResult.WinTeamId);
        Assert.True(clockEmitter.TryGetSnapshot(new FrameIndex(10002), out var ended));
        Assert.True(GameplayClockSnapshotCodec.TryDecode(ended.Payload, out var endedClock));
        Assert.Equal(GameplayClockPhase.Ended, endedClock.Phase);
        Assert.Equal(0, endedClock.RemainingMilliseconds);
        Assert.Equal(new[] { GameplayTriggerEvents.ScoreChanged, GameplayTriggerEvents.Tick,
            GameplayTriggerEvents.Ended, GameplayTriggerEvents.TimeExpired }, lifecycleEvents.Select(item => item.Name));
        Assert.Equal(1, lifecycleEvents[0].Args.TeamId);
        Assert.Equal(2d, lifecycleEvents[0].Args.Score);
        Assert.Equal("time_expired", lifecycleEvents[3].Args.Reason);
        Assert.Equal(0, lifecycleEvents[2].Args.WinTeamId);
        gameplay.PublishGameplayEvent(configuredEvent, "after_end");
        Assert.DoesNotContain(lifecycleEvents, item => item.Name == configuredEvent);
        Assert.Equal(0, objectCount);
        gameplay.Start(gameplay.CurrentGameplayId);
        Assert.Equal(GameplayTriggerEvents.Started, lifecycleEvents.Last().Name);
        Assert.Equal(0f, lifecycleEvents.Last().Args.ElapsedSeconds);
        tickSubscription.Dispose();
        gameplay.Tick(0.1f);
        Assert.Equal(5, lifecycleEvents.Count);
        Assert.Equal(0, objectCount);

        IDisposable Subscribe(string name) => bus.Subscribe(
            new EventKey<GameplayLifecycleEventArgs>(TriggeringIdUtil.GetEventEid(name)),
            args => lifecycleEvents.Add((name, args)));
    }

    [Fact]
    public void Match_state_snapshot_tracks_score_result_and_reset()
    {
        using var bootstrapper = new ConsoleBattleBootstrapper(BattleStartConfig.CreateDefault());
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();
        for (var i = 0; i < 10; i++) bootstrapper.Tick();

        var services = bootstrapper.RuntimeServices!;
        var gameplay = services.Resolve<MobaGameplayService>();
        var variables = services.Resolve<MobaGameplayVariableService>();
        Assert.True(services.Resolve<MobaSnapshotRouter>().GetHealth()
            .HasEmitter(typeof(MobaGameplayMatchSnapshotService)));
        Assert.True(services.Resolve<MobaSnapshotRouter>().GetHealth()
            .HasEmitter(typeof(MobaCharacterActionSnapshotService)));
        var characterActions = new MobaCharacterActionSnapshotService(services.Resolve<MobaActorRegistry>());
        Assert.True(characterActions.TryGetSnapshot(new FrameIndex(100), out var actionSnapshot));
        Assert.Equal(CharacterActionSnapshotCodec.OpCode, actionSnapshot.OpCode);
        Assert.True(CharacterActionSnapshotCodec.TryDecode(actionSnapshot.Payload, out var actionEntries));
        Assert.NotEmpty(actionEntries);
        var emitter = new MobaGameplayMatchSnapshotService(gameplay, variables);

        Assert.True(emitter.TryGetSnapshot(new FrameIndex(100), out var initial));
        Assert.Equal(GameplayMatchSnapshotCodec.OpCode, initial.OpCode);
        Assert.True(GameplayMatchSnapshotCodec.TryDecode(initial.Payload, out var state));
        Assert.Equal(GameplayClockPhase.Running, state.Phase);
        Assert.Equal(BattleStartConfig.CreateDefault().WorldId, state.MatchId);
        Assert.Equal(100, state.SnapshotFrame);
        Assert.Equal(0d, state.Team1Score);
        Assert.False(GameplayMatchSnapshotCodec.TryDecode(initial.Payload[..^1], out _));
        Assert.False(emitter.TryGetSnapshot(new FrameIndex(101), out _));

        variables.Set(GameplayScoreKeys.Team1, 3d);
        Assert.True(emitter.TryGetSnapshot(new FrameIndex(102), out var scored));
        Assert.True(GameplayMatchSnapshotCodec.TryDecode(scored.Payload, out state));
        Assert.Equal(3d, state.Team1Score);
        Assert.Equal(102, state.SnapshotFrame);
        Assert.False(gameplay.End("invalid", -1));
        Assert.Equal(MobaGameplayPhase.Running, gameplay.Phase);
        Assert.True(gameplay.End("score_limit", 1));
        Assert.True(emitter.TryGetSnapshot(new FrameIndex(103), out var ended));
        Assert.True(GameplayMatchSnapshotCodec.TryDecode(ended.Payload, out state));
        Assert.Equal(GameplayClockPhase.Ended, state.Phase);
        Assert.Equal(1, state.WinTeamId);
        Assert.Equal("score_limit", state.EndReason);

        variables.Set(4321, 7d);
        gameplay.Start(gameplay.CurrentGameplayId);
        Assert.Equal(MobaGameplayPhase.Running, gameplay.Phase);
        Assert.False(variables.TryGet(4321, out _));
        Assert.Equal(0d, variables.Get(GameplayScoreKeys.Team1));
        Assert.True(emitter.TryGetSnapshot(new FrameIndex(104), out var restarted));
        Assert.True(GameplayMatchSnapshotCodec.TryDecode(restarted.Payload, out state));
        Assert.Equal(GameplayClockPhase.Running, state.Phase);
        Assert.Equal(0d, state.Team1Score);

        gameplay.Reset();
        Assert.Empty(variables.Capture());
        Assert.False(gameplay.End("invalid", 1));
        Assert.True(emitter.TryGetSnapshot(new FrameIndex(105), out var reset));
        Assert.True(GameplayMatchSnapshotCodec.TryDecode(reset.Payload, out state));
        Assert.Equal(GameplayClockPhase.NotStarted, state.Phase);
        Assert.Equal(0d, state.Team1Score);
        Assert.Equal(0, state.WinTeamId);
    }

    [Fact]
    public void End_notification_failure_still_commits_ended_phase()
    {
        using var bootstrapper = new ConsoleBattleBootstrapper(BattleStartConfig.CreateDefault());
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();
        for (var i = 0; i < 10; i++) bootstrapper.Tick();

        var gameplay = bootstrapper.RuntimeServices!.Resolve<MobaGameplayService>();
        Assert.Equal(MobaGameplayPhase.Running, gameplay.Phase);
        var sinkField = typeof(MobaGameplayService).GetField("_eventSink",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(sinkField);
        sinkField.SetValue(gameplay, new ThrowingGameplayEventSink());

        Assert.Throws<InvalidOperationException>(() => gameplay.End("test", 1));
        Assert.Equal(MobaGameplayPhase.Ended, gameplay.Phase);
        Assert.Equal("test", gameplay.LastResult.Reason);
        Assert.False(gameplay.End("again", 1));
    }

    [Fact]
    public void Prepared_start_notifies_only_after_explicit_publish()
    {
        using var bootstrapper = new ConsoleBattleBootstrapper(BattleStartConfig.CreateDefault());
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();
        for (var i = 0; i < 10; i++) bootstrapper.Tick();

        var gameplay = bootstrapper.RuntimeServices!.Resolve<MobaGameplayService>();
        var gameplayId = gameplay.CurrentGameplayId;
        gameplay.Reset();
        var sink = new RecordingGameplayEventSink();
        var sinkField = typeof(MobaGameplayService).GetField("_eventSink",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(sinkField);
        sinkField.SetValue(gameplay, sink);

        Assert.True(gameplay.TryPrepareStart(gameplayId, "deferred-start", out var error), error);
        Assert.True(gameplay.CommitPreparedStartDeferred());
        Assert.Equal(MobaGameplayPhase.Running, gameplay.Phase);
        Assert.Equal(0, sink.StartedCount);

        gameplay.PublishStarted();
        gameplay.PublishStarted();
        Assert.Equal(1, sink.StartedCount);
    }

    private sealed class RecordingGameplayEventSink : IMobaGameplayEventSink
    {
        public int StartedCount { get; private set; }
        public void OnGameplayStarted(int frameIndex) => StartedCount++;
        public void OnGameplayEnded(in MobaGameplayResult result) { }
    }

    private sealed class ThrowingGameplayEventSink : IMobaGameplayEventSink
    {
        public void OnGameplayStarted(int frameIndex) { }

        public void OnGameplayEnded(in MobaGameplayResult result) =>
            throw new InvalidOperationException("Intentional end notification failure.");
    }

    [Fact]
    public void Timed_gameplay_requires_one_time_expired_rule()
    {
        using var bootstrapper = new ConsoleBattleBootstrapper(BattleStartConfig.CreateDefault());
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();

        var services = bootstrapper.RuntimeServices!;
        var db = services.Resolve<TriggerPlanJsonDatabase>();
        var events = services.Resolve<MobaEventSubscriptionRegistry>();
        var missingTimeout = new GameplayMO(new GameplayDTO
        {
            Id = 1, DefaultDurationMs = 600000, TriggerIds = new[] { 900002 }
        });
        var duplicateTimeout = new GameplayMO(new GameplayDTO
        {
            Id = 1, DefaultDurationMs = 600000, TriggerIds = new[] { 900001, 900001 }
        });

        Assert.False(MobaGameplayTriggerValidator.ValidateGameplay(missingTimeout, db, events));
        Assert.False(MobaGameplayTriggerValidator.ValidateGameplay(duplicateTimeout, db, events));
    }

    [Fact]
    public void Gameplay_snapshot_restores_running_phase_score_and_time()
    {
        using var bootstrapper = new ConsoleBattleBootstrapper(BattleStartConfig.CreateDefault());
        bootstrapper.Initialize();
        bootstrapper.Start();
        for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++) bootstrapper.Tick();
        bootstrapper.SetupBattle();
        for (var i = 0; i < 10; i++) bootstrapper.Tick();

        var services = bootstrapper.RuntimeServices!;
        var gameplay = services.Resolve<MobaGameplayService>();
        var scores = services.Resolve<MobaGameplayVariableService>();
        var provider = new MobaGameplayRollbackProvider(gameplay, scores,
            services.Resolve<MobaUnitDeathSubscriber>());
        var scopedKey = MobaGameplayVariableKeys.ResolveScopedKey(30_000, 1);
        Assert.True(scopedKey < 0);
        scores.Set(1002, 2d);
        scores.Set(scopedKey, 3d);
        gameplay.Tick(0.5f);
        var elapsedRaw = gameplay.ElapsedRaw;
        var frame = new FrameIndex(1);
        var snapshot = provider.Export(frame);

        scores.Set(1002, 4d);
        scores.Set(scopedKey, 5d);
        Assert.True(gameplay.End("test", (int)Team.Team1));
        provider.ValidateImport(frame, snapshot);
        provider.Import(frame, snapshot);

        Assert.Equal(MobaGameplayPhase.Running, gameplay.Phase);
        Assert.Equal(elapsedRaw, gameplay.ElapsedRaw);
        Assert.Equal(0, gameplay.GetClockState().DurationMilliseconds);
        Assert.Equal(0f, gameplay.GetClockState().RemainingSeconds);
        Assert.True(gameplay.GetClockState().ElapsedMilliseconds > 0);
        Assert.Equal(2d, scores.Get(1002));
        Assert.Equal(3d, scores.Get(scopedKey));
        Assert.Equal(0, gameplay.LastResult.WinTeamId);
    }

    [Fact]
    public void Scoped_state_import_only_despawns_previously_managed_actors()
    {
        using var battle = CreateLaneBattle();
        StartStateImportBattle(battle);
        var services = battle.RuntimeServices!;
        var registry = services.Resolve<MobaActorRegistry>();
        var importer = services.Resolve<MobaLogicWorldStateImporter>();
        var projections = new List<ActorProjectionData>();
        services.Resolve<IActorProjectionProducer>().ExtractAll(projections);
        var characters = projections.Where(actor => actor.Kind == (int)SpawnEntityKind.Character).Take(3).ToArray();
        Assert.Equal(3, characters.Length);
        var building = projections.First(actor => actor.Kind == (int)SpawnEntityKind.Building);
        var kept = ToImport(characters[0]);
        var removed = ToImport(characters[1]);
        var frame = battle.Context.LastFrame;
        Assert.True(registry.TryGet(removed.ActorId, out var managedEntity));
        Assert.True(registry.TryGet(characters[2].ActorId, out var unownedCharacter));
        Assert.True(registry.TryGet(building.ActorId, out var unownedBuilding));

        var initial = importer.ImportScopedFullSnapshot(new[] { kept, removed }, frame, Array.Empty<int>());
        Assert.Equal(0, initial.Failed);
        Assert.Equal(2, initial.Updated);
        Assert.Equal(0, initial.Despawned);
        var previous = new[] { kept.ActorId, removed.ActorId };
        var malformed = importer.ImportScopedFullSnapshot(new[] { kept, kept }, frame + 1, previous);
        Assert.Equal(1, malformed.Failed);
        Assert.False(managedEntity.hasActorDespawnRequest);

        var replacement = importer.ImportScopedFullSnapshot(new[] { kept }, frame + 1, previous);
        Assert.Equal(0, replacement.Failed);
        Assert.Equal(1, replacement.Despawned);
        Assert.True(managedEntity.hasActorDespawnRequest);
        Assert.False(unownedCharacter.hasActorDespawnRequest);
        Assert.False(unownedBuilding.hasActorDespawnRequest);
    }

    private static void StartStateImportBattle(ConsoleBattleBootstrapper battle)
    {
        battle.Initialize();
        battle.Start();
        for (var step = 0; step < 8 && battle.Context.EcsWorld == null; step++) battle.Tick();
        battle.SetupBattle();
    }

    private static void AssertImportRejectsBeforeMutating(
        ConsoleBattleBootstrapper battle, in ActorProjectionData unsupported, bool expectedPresent)
    {
        var services = battle.RuntimeServices!;
        var actorRegistry = services.Resolve<MobaActorRegistry>();
        var importer = services.Resolve<MobaLogicWorldStateImporter>();
        var importActorId = expectedPresent ? unsupported.ActorId : actorRegistry.Entries.Max(entry => entry.Key) + 1;
        Assert.Equal(expectedPresent, actorRegistry.TryGet(importActorId, out var original));

        var projections = new List<ActorProjectionData>();
        services.Resolve<IActorProjectionProducer>().ExtractAll(projections);
        var characters = projections.Where(actor => actor.Kind == (int)SpawnEntityKind.Character).Take(2).ToArray();
        Assert.Equal(2, characters.Length);
        Assert.True(actorRegistry.TryGet(characters[0].ActorId, out var updated));
        Assert.True(actorRegistry.TryGet(characters[1].ActorId, out var omitted));
        Assert.False(omitted.hasActorDespawnRequest);
        var positionBefore = updated.transform.Value.Position;
        var update = ToImport(characters[0], offsetX: 100f);
        var frame = battle.Context.LastFrame;

        var unsupportedImport = ToImport(in unsupported, actorId: importActorId);
        var result = importer.Import(new[] { update, unsupportedImport }, frame, isFullSnapshot: true);

        Assert.Equal(1, result.Failed);
        Assert.Equal(0, result.Updated);
        Assert.Equal(0, result.Spawned);
        Assert.Equal(0, result.Despawned);
        Assert.Equal(positionBefore, updated.transform.Value.Position);
        Assert.False(omitted.hasActorDespawnRequest);
        Assert.Equal(expectedPresent, actorRegistry.TryGet(importActorId, out var after));
        if (expectedPresent) Assert.Same(original, after);

        var accepted = importer.Import(new[] { update }, frame, isFullSnapshot: false);
        Assert.Equal(0, accepted.Failed);
        Assert.Equal(1, accepted.Updated);
        Assert.Equal(update.PosX, updated.transform.Value.Position.X);
    }

    private static MobaActorStateImport ToImport(in ActorProjectionData projection, float offsetX = 0f, int? actorId = null)
    {
        var yaw = MathF.Atan2(
            2f * (projection.RotW * projection.RotY + projection.RotX * projection.RotZ),
            1f - 2f * (projection.RotY * projection.RotY + projection.RotZ * projection.RotZ));
        return new MobaActorStateImport(
            actorId ?? projection.ActorId, projection.PosX + offsetX, projection.PosY, projection.PosZ, yaw,
            projection.Hp, projection.HpMax, projection.TeamId, projection.Kind, projection.Code, projection.OwnerNetId);
    }

    private static ConsoleBattleBootstrapper CreateLaneBattle(SyncMode? syncMode = null)
    {
        // Production skill acceptance disables lane modules; these tests opt in
        // through gameplay configuration before map/bootstrap stages run.
        var assets = new LaneGameplayAssets();
        var configs = new MobaConfigDatabase(textAssetLoader: assets);
        configs.LoadFromGroups(MobaLubanConfigGroups.Create(assets,
            MobaRuntimeConfigTableRegistry.Tables
                .Where(table => table.FilePath != MobaConfigPaths.GameplaysFile)
                .Select(table => table.FilePath).ToArray()));
        var config = BattleStartConfig.CreateDefault();
        if (syncMode.HasValue) config.SyncMode = syncMode.Value;
        return new ConsoleBattleBootstrapper(config, mobaConfig: configs);
    }

    private sealed class LaneGameplayAssets : ITextAssetLoader
    {
        private readonly ConsoleTextAssetLoader _inner = new();

        public bool TryLoadText(string path, out string text)
        {
            if (!_inner.TryLoadText(path, out text)) return false;
            if (path == "luban/moba/gameplays.json" || path == "luban/moba/gameplays")
            {
                var gameplays = JArray.Parse(text);
                foreach (var gameplay in gameplays)
                    gameplay["FeatureIds"] = new JArray(MobaGameplayFeatureIds.MinionWaves, MobaGameplayFeatureIds.Structures);
                text = gameplays.ToString();
            }
            return true;
        }

        public bool TryLoadBytes(string path, out byte[] bytes) => _inner.TryLoadBytes(path, out bytes);
    }

    private static DamageResult ExecuteLethalDamage(
        DamagePipelineService damage,
        int attackerActorId,
        int targetActorId,
        float targetHp)
    {
        var attack = new AttackInfo
        {
            AttackerActorId = attackerActorId,
            TargetActorId = targetActorId,
            DamageType = DamageType.Physical,
            CritType = CritType.None,
            ReasonKind = DamageReasonKind.Environment,
        };
        attack.BaseDamage.BaseValue = targetHp * 10f + 1f;
        return damage.Execute(attack);
    }

    private static DamageResult ExecuteDamage(
        DamagePipelineService damage,
        int attackerActorId,
        int targetActorId,
        float value)
    {
        var attack = new AttackInfo
        {
            AttackerActorId = attackerActorId,
            TargetActorId = targetActorId,
            DamageType = DamageType.Physical,
            CritType = CritType.None,
            ReasonKind = DamageReasonKind.Environment,
            CombatFlags = MobaCombatExecutionFlags.PeriodicDamage,
        };
        attack.BaseDamage.BaseValue = value;
        return damage.Execute(attack);
    }

    private static void AssertDamageContextChain(
        MobaExecutionContextRegistry contexts,
        long startContextId,
        bool expectPeriodic)
    {
        Assert.True(contexts.TryGet(startContextId, out var attack));
        Assert.True(contexts.TryGet(startContextId + 1, out var calc));
        Assert.True(contexts.TryGet(startContextId + 2, out var apply));
        Assert.Equal(MobaExecutionKind.DamageAttack, attack.Kind);
        Assert.Equal(MobaExecutionKind.DamageCalc, calc.Kind);
        Assert.Equal(MobaExecutionKind.DamageApply, apply.Kind);
        Assert.Equal(attack.ContextId, calc.ParentContextId);
        Assert.Equal(calc.ContextId, apply.ParentContextId);
        Assert.True(attack.IsEnded);
        Assert.True(calc.IsEnded);
        Assert.True(apply.IsEnded);
        Assert.Equal((int)MobaExecutionEndReason.Completed, attack.EndReason);
        Assert.Equal((int)MobaExecutionEndReason.Completed, calc.EndReason);
        Assert.Equal((int)MobaExecutionEndReason.Completed, apply.EndReason);
        Assert.Equal(expectPeriodic, attack.CombatFacts.IsPeriodicDamage);
        Assert.Equal(attack.CombatFacts, calc.CombatFacts);
        Assert.Equal(calc.CombatFacts, apply.CombatFacts);
    }
}
