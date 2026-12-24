using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.Share.Effect;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Console.Bootstrap;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Combat.Projectile;
using AbilityKit.Ability.World.DI;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using AbilityKit.Triggering.Payload;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Skill;

public sealed class MobaSkillConfigurationContractTests
{
    private const int SkillId = 9901001;
    private const int LevelTableId = 9902001;
    private const int CastFlowId = 9903001;

    [Fact]
    public void Console_configuration_satisfies_all_skill_resource_contracts()
    {
        var loader = new ConsoleTextAssetLoader();
        var configs = new MobaConfigDatabase(textAssetLoader: loader);
        configs.LoadFromGroups(MobaLubanConfigGroups.Create(loader, Array.Empty<string>()));

        var report = Validate(configs);
        var contractErrors = report.Entries
            .Where(entry => entry.Code.StartsWith("moba.skill.configuration.", StringComparison.Ordinal) ||
                            entry.Code.StartsWith("moba.skill.contract.", StringComparison.Ordinal))
            .ToArray();

        Assert.True(
            contractErrors.Length == 0,
            string.Join(Environment.NewLine, contractErrors.Select(entry => report.FormatEntry(in entry))));
    }

    [Fact]
    public void Negative_skill_level_cost_blocks_startup()
    {
        var configs = CreateConfigDatabase(
            cost: -1,
            phases: CreateResourceContractPhases());

        var report = Validate(configs);

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.configuration.negative_cost");
        Assert.True(error.BlocksStartup);
        Assert.True(report.ShouldBlockStartup);
    }

    [Fact]
    public void Positive_cost_active_skill_without_release_and_commit_blocks_startup()
    {
        var configs = CreateConfigDatabase(
            cost: 10,
            phases: Array.Empty<SkillPhaseDTO>());

        var report = Validate(configs);

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.contract.release_commit_required");
        Assert.True(error.BlocksStartup);
        Assert.True(report.ShouldBlockStartup);
    }

    [Fact]
    public void Duplicate_trigger_reference_in_one_phase_blocks_startup()
    {
        var duplicateTriggerId = 900101011;
        var configs = CreateConfigDatabase(
            cost: 0,
            phases: new[]
            {
                new SkillPhaseDTO
                {
                    Type = (int)SkillPhaseType.RulePlan,
                    PhaseId = "release",
                    RulePlan = new SkillRulePlanPhaseDTO
                    {
                        TriggerIds = new[] { duplicateTriggerId, duplicateTriggerId },
                    },
                },
                CreateRulePlanPhase("commit", 900101012),
            });

        var report = Validate(configs);

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.contract.duplicate_trigger_reference");
        Assert.True(error.BlocksStartup);
        Assert.Equal("skill.9901001.castFlow.9903001.phases[0].rulePlan.triggerIds[1]", error.Path);
        Assert.True(report.ShouldBlockStartup);
    }

    [Fact]
    public void Await_event_requires_a_registered_subscription_event()
    {
        const string eventName = "test.await_event.unregistered";
        var configs = CreateConfigDatabase(
            cost: 0,
            phases: new[]
            {
                new SkillPhaseDTO
                {
                    Type = (int)SkillPhaseType.AwaitEvent,
                    PhaseId = "await",
                    AwaitEvent = new SkillAwaitEventPhaseDTO
                    {
                        EventId = eventName,
                        TimeoutMs = 1000,
                    },
                },
            });

        var report = Validate(configs, eventRegistry: new MobaEventSubscriptionRegistry());

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.configuration.await_event_unregistered");
        Assert.Equal("skill.9901001.castFlow.9903001.phases[0].awaitEvent.eventId", error.Path);
    }

    [Fact]
    public void Await_event_accepts_a_registered_subscription_event()
    {
        const string eventName = "test.await_event.registered";
        var eventRegistry = new MobaEventSubscriptionRegistry();
        eventRegistry.RegisterExact<ProjectileHitArgs>(eventName);
        var configs = CreateConfigDatabase(
            cost: 0,
            phases: new[]
            {
                new SkillPhaseDTO
                {
                    Type = (int)SkillPhaseType.AwaitEvent,
                    PhaseId = "await",
                    AwaitEvent = new SkillAwaitEventPhaseDTO
                    {
                        EventId = eventName,
                        TimeoutMs = 1000,
                    },
                },
            });

        var report = Validate(configs, eventRegistry: eventRegistry);

        Assert.DoesNotContain(report.Entries, entry =>
            entry.Code == "moba.skill.configuration.await_event_unregistered");
    }

    [Fact]
    public void Await_event_rejects_a_declared_typed_only_publisher()
    {
        var eventRegistry = new MobaEventSubscriptionRegistry();
        var configs = CreateConfigDatabase(
            cost: 0,
            phases: new[]
            {
                new SkillPhaseDTO
                {
                    Type = (int)SkillPhaseType.AwaitEvent,
                    PhaseId = "await",
                    AwaitEvent = new SkillAwaitEventPhaseDTO
                    {
                        EventId = ProjectileTriggering.Events.Hit,
                        TimeoutMs = 1000,
                    },
                },
            });

        var report = Validate(configs, eventRegistry: eventRegistry);

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.configuration.await_event_typed_only");
        Assert.Equal("skill.9901001.castFlow.9903001.phases[0].awaitEvent.eventId", error.Path);
    }

    [Fact]
    public void Rule_plan_owner_bound_trigger_blocks_startup_with_scope_contract_error()
    {
        const int triggerId = 9904001;
        var configs = CreateConfigDatabase(
            cost: 0,
            phases: new[]
            {
                CreateRulePlanPhase("release", triggerId),
            });
        var triggers = CreateTriggerDatabase(triggerId, TriggerPlanScope.OwnerBound);

        var report = Validate(configs, triggers);

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.contract.invalid_trigger_scope");
        Assert.True(error.BlocksStartup);
        Assert.Equal("skill.9901001.castFlow.9903001.phases[0].rulePlan.triggerIds[0]", error.Path);
        Assert.True(report.ShouldBlockStartup);
    }

    [Fact]
    public void Rule_plan_global_trigger_satisfies_scope_contract()
    {
        const int triggerId = 9904002;
        var configs = CreateConfigDatabase(
            cost: 0,
            phases: new[]
            {
                CreateRulePlanPhase("release", triggerId),
            });
        var triggers = CreateTriggerDatabase(triggerId, TriggerPlanScope.Global);

        var report = Validate(configs, triggers);

        Assert.DoesNotContain(report.Entries, entry =>
            entry.Code == "moba.skill.contract.invalid_trigger_scope");
    }

    [Fact]
    public void Window_trigger_owner_bound_scope_blocks_startup()
    {
        const int triggerId = 9904003;
        var configs = CreateConfigDatabase(
            cost: 0,
            phases: new[]
            {
                new SkillPhaseDTO
                {
                    Type = (int)SkillPhaseType.Window,
                    PhaseId = "charge",
                    Window = new SkillWindowPhaseDTO
                    {
                        WindowId = "charge.primary",
                        Kind = (int)SkillWindowKind.Charge,
                        OpenTriggerIds = new[] { triggerId },
                    },
                },
            });
        var report = Validate(configs, CreateTriggerDatabase(triggerId, TriggerPlanScope.OwnerBound));

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.contract.invalid_trigger_scope");
        Assert.True(error.BlocksStartup);
        Assert.Equal("skill.9901001.castFlow.9903001.phases[0].window.openTriggerIds[0]", error.Path);
    }

    [Fact]
    public void Timeline_effect_owner_bound_scope_blocks_startup()
    {
        const int triggerId = 9904004;
        var configs = CreateConfigDatabase(
            cost: 0,
            phases: new[]
            {
                new SkillPhaseDTO
                {
                    Type = (int)SkillPhaseType.Timeline,
                    PhaseId = "cast",
                    Timeline = new SkillTimelinePhaseDTO
                    {
                        Events = new[]
                        {
                            new SkillTimelineEventDTO
                            {
                                AtMs = 0,
                                EffectId = triggerId,
                                ExecuteMode = (int)EffectExecuteMode.InternalOnly,
                            },
                        },
                    },
                },
            });
        var report = Validate(configs, CreateTriggerDatabase(triggerId, TriggerPlanScope.OwnerBound));

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.contract.invalid_trigger_scope");
        Assert.True(error.BlocksStartup);
        Assert.Equal("skill.9901001.castFlow.9903001.phases[0].timeline.events[0].effectId", error.Path);
    }

    [Fact]
    public void Nested_flow_checks_configured_window_callbacks_and_keeps_timeline_diagnostic_order()
    {
        const int triggerId = 9904004;
        var configs = CreateConfigDatabase(cost: 0, phases: new[]
        {
            new SkillPhaseDTO
            {
                Type = (int)SkillPhaseType.Sequence,
                Children = new[]
                {
                    new SkillPhaseDTO
                    {
                        Type = (int)SkillPhaseType.Repeat,
                        Repeat = new SkillRepeatPhaseDTO
                        {
                            RepeatCount = 2,
                            Phase = new SkillPhaseDTO
                            {
                                Type = (int)SkillPhaseType.Window,
                                Window = new SkillWindowPhaseDTO
                                {
                                    Kind = (int)SkillWindowKind.Timed,
                                    WindowId = "timed",
                                    DurationMs = 100,
                                    TickTriggerIds = new[] { triggerId },
                                },
                            },
                        },
                    },
                    new SkillPhaseDTO
                    {
                        Type = (int)SkillPhaseType.Timeline,
                        Timeline = new SkillTimelinePhaseDTO
                        {
                            DurationMs = 100,
                            Events = new[]
                            {
                                new SkillTimelineEventDTO { RequestCastAction = true, EffectId = triggerId },
                                null,
                                new SkillTimelineEventDTO { AtMs = -1, EffectId = 0 },
                                new SkillTimelineEventDTO { AtMs = 25, EffectId = triggerId },
                            },
                        },
                    },
                    new SkillPhaseDTO
                    {
                        Type = (int)SkillPhaseType.Delay,
                        Delay = new SkillDelayPhaseDTO(),
                        RulePlan = new SkillRulePlanPhaseDTO { TriggerIds = new[] { triggerId } },
                        Children = new[] { CreateRulePlanPhase("inactive", triggerId) },
                    },
                },
            },
        });
        var report = Validate(configs, CreateTriggerDatabase(triggerId, TriggerPlanScope.OwnerBound));
        const string prefix = "skill.9901001.castFlow.9903001.phases[0].children";
        Assert.Equal(new[]
        {
            "[0].repeat.phase.window.tickTriggerIds[0]",
            "[1].timeline.events[0]",
            "[1].timeline.events[2].atMs",
            "[1].timeline.events[2].effectId",
            "[1].timeline.events[3].effectId",
        }, report.Entries.Where(entry => entry.Path.StartsWith(prefix, StringComparison.Ordinal))
            .Select(entry => entry.Path.Substring(prefix.Length)));
    }

    [Fact]
    public void Area_direct_trigger_owner_bound_scope_blocks_startup()
    {
        const int triggerId = 9904005;
        var configs = CreateConfigDatabase(
            cost: 0,
            phases: CreateResourceContractPhases(),
            areas: new[]
            {
                new AoeDTO
                {
                    Id = 9905001,
                    DurationMs = 1000,
                    Radius = 1f,
                    OnEnterTriggerIds = new[] { triggerId },
                },
            });

        var report = Validate(configs, CreateTriggerDatabase(triggerId, TriggerPlanScope.OwnerBound));

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.contract.invalid_trigger_scope");
        Assert.True(error.BlocksStartup);
        Assert.Equal("aoe.9905001.onEnterTriggerIds[0]", error.Path);
    }

    [Fact]
    public void Flat_trigger_references_preserve_scope_duplicates_and_scalar_paths()
    {
        const int global = 9904011;
        const int owner = 9904012;
        var configs = new MobaConfigDatabase();
        var result = configs.ReloadFromDtoArrays(new Dictionary<Type, Array>
        {
            [typeof(PassiveSkillDTO)] = new[] { new PassiveSkillDTO { Id = 1, TriggerIds = new[] { global } } },
            [typeof(BuffDTO)] = new[] { new BuffDTO { Id = 2, TriggerIds = new[] { global }, OnAddEffects = new[] { owner }, OnRemoveEffects = new[] { owner }, OnIntervalEffects = new[] { owner } } },
            [typeof(ContinuousProcessDTO)] = new[] { new ContinuousProcessDTO { Id = 3, TriggerIds = new[] { global }, IntervalTriggerIds = new[] { owner } } },
            [typeof(GameplayDTO)] = new[] { new GameplayDTO { Id = 4, TriggerIds = new[] { owner } } },
            [typeof(ProjectileDTO)] = new[]
            {
                new ProjectileDTO { Id = 5, OnHitEffectId = owner, OnSpawnTriggerIds = new[] { owner }, OnHitTriggerIds = new[] { owner, owner }, OnTickTriggerIds = new[] { owner }, OnArrivalTriggerIds = new[] { owner }, OnExitTriggerIds = new[] { owner } },
                new ProjectileDTO { Id = 6, OnHitEffectId = -1 },
            },
            [typeof(AoeDTO)] = new[] { new AoeDTO { Id = 7, OnDelayTriggerIds = new[] { owner }, OnEnterTriggerIds = new[] { owner }, OnExitTriggerIds = new[] { owner }, OnCrossTriggerIds = new[] { owner }, OnIntervalTriggerIds = new[] { owner } } },
        }, strict: false);
        Assert.True(result.Succeeded, result.Error);
        var plans = CreateTriggerDatabase(global, TriggerPlanScope.Global);
        var plan = new TriggerPlan<object>(0, 0, owner);
        plans.AddRecord(new TriggerPlanJsonDatabase.Record(owner, string.Empty, 0, TriggerPlanScope.OwnerBound, in plan));
        var report = Validate(configs, plans);
        var errors = report.Entries.Where(entry => entry.Code == "moba.skill.contract.invalid_trigger_scope").Select(entry => entry.Path).ToArray();
        Assert.Equal(new[]
        {
            "passiveSkill.1.triggerIds[0]", "buff.2.onAddEffects[0]", "buff.2.onRemoveEffects[0]", "buff.2.onIntervalEffects[0]", "buff.2.triggerIds[0]",
            "continuousProcess.3.intervalTriggerIds[0]", "continuousProcess.3.triggerIds[0]",
            "projectile.5.onHitEffectId", "projectile.5.onSpawnTriggerIds[0]", "projectile.5.onHitTriggerIds[0]", "projectile.5.onHitTriggerIds[1]",
            "projectile.5.onTickTriggerIds[0]", "projectile.5.onArrivalTriggerIds[0]", "projectile.5.onExitTriggerIds[0]",
            "aoe.7.onDelayTriggerIds[0]", "aoe.7.onEnterTriggerIds[0]", "aoe.7.onExitTriggerIds[0]", "aoe.7.onCrossTriggerIds[0]", "aoe.7.onIntervalTriggerIds[0]",
            "gameplay.4.triggerIds[0]",
        }, errors);
        Assert.Equal("projectile.5.onHitTriggerIds[1]", Assert.Single(report.Entries, entry => entry.Code == "moba.skill.contract.duplicate_trigger_reference").Path);
        Assert.DoesNotContain(report.Entries, entry => entry.Path == "projectile.6.onHitEffectId");
        Assert.Equal(19, MobaTableTriggerReferenceCatalog.Tables.Sum(table => table.Fields.Count));
    }

    [Fact]
    public void Unsupported_phase_type_blocks_startup_before_runtime_construction()
    {
        var configs = CreateConfigDatabase(
            cost: 0,
            phases: new[]
            {
                new SkillPhaseDTO { Type = 9999, PhaseId = "unsupported" },
            });

        var report = Validate(configs);

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.configuration.unsupported_phase");
        Assert.True(error.BlocksStartup);
        Assert.True(report.ShouldBlockStartup);
    }

    [Fact]
    public void Empty_composite_phase_blocks_startup_before_runtime_construction()
    {
        var configs = CreateConfigDatabase(
            cost: 0,
            phases: new[]
            {
                new SkillPhaseDTO
                {
                    Type = (int)SkillPhaseType.Sequence,
                    PhaseId = "empty_sequence",
                    Children = Array.Empty<SkillPhaseDTO>(),
                },
            });

        var report = Validate(configs);

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.configuration.empty_composite_phase");
        Assert.True(error.BlocksStartup);
        Assert.True(report.ShouldBlockStartup);
    }

    [Fact]
    public void Empty_skill_flow_blocks_startup_before_runtime_construction()
    {
        var configs = CreateConfigDatabase(cost: 0, phases: Array.Empty<SkillPhaseDTO>());

        var report = Validate(configs);

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.configuration.empty_flow");
        Assert.True(error.BlocksStartup);
        Assert.True(report.ShouldBlockStartup);
    }

    [Fact]
    public void Explicit_reservation_inside_race_cannot_be_guaranteed_by_a_later_commit()
    {
        var reserve = new SkillPhaseDTO
        {
            Type = (int)SkillPhaseType.Economy,
            Economy = new SkillEconomyPhaseDTO { RequireExplicitCommit = true },
        };
        var commit = new SkillPhaseDTO
        {
            Type = (int)SkillPhaseType.CommitPoint,
            CommitPoint = new SkillCommitPointPhaseDTO { RequireEconomyReservation = true },
        };
        var configs = CreateConfigDatabase(0, new[]
        {
            new SkillPhaseDTO { Type = (int)SkillPhaseType.Race, Children = new[] { reserve,
                new SkillPhaseDTO { Type = (int)SkillPhaseType.Delay,
                    Delay = new SkillDelayPhaseDTO { DelayMs = 100 } } } },
            commit,
        });

        var report = Validate(configs);
        Assert.Contains(report.Entries, entry => entry.Code == "moba.skill.contract.explicit_commit_order");
        Assert.True(report.ShouldBlockStartup);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    public void Positive_cost_explicit_commit_requires_a_prior_explicit_reservation(bool reserve, bool reverse, bool blocked)
    {
        var reservation = new SkillPhaseDTO { Type = (int)SkillPhaseType.Economy, PhaseId = "reserve",
            Economy = new SkillEconomyPhaseDTO { RequireExplicitCommit = reserve } };
        var commit = new SkillPhaseDTO { Type = (int)SkillPhaseType.CommitPoint, PhaseId = "commit",
            CommitPoint = new SkillCommitPointPhaseDTO { CommitId = "cast", RequireEconomyReservation = true } };
        var phases = reverse ? new[] { commit, reservation } : new[] { reservation, commit };
        var configs = CreateConfigDatabase(10, new[] { CreateRulePlanPhase("release", 900101011) }.Concat(phases).ToArray());
        var report = Validate(configs);
        Assert.Equal(blocked, report.Entries.Any(e => e.Code == "moba.skill.contract.release_commit_required"));
    }

    [Fact]
    public void Reacquire_without_search_query_or_range_blocks_startup()
    {
        var configs = CreateConfigDatabase(0, CreateResourceContractPhases(),
            skill => skill.TargetLostPolicy = (int)SkillTargetLostPolicy.Reacquire);

        var report = Validate(configs);
        Assert.Contains(report.Entries, entry => entry.Code == "moba.skill.contract.invalid_cast_policy");
        Assert.True(report.ShouldBlockStartup);
    }

    [Theory]
    [InlineData(new[] { "damage" }, new float[0])]
    [InlineData(new[] { "damage", "DAMAGE" }, new[] { 10f, 20f })]
    [InlineData(new[] { "damage" }, new[] { float.NaN })]
    [InlineData(new string[0], new[] { 10f })]
    public void Invalid_named_skill_level_parameters_block_startup(string[] paramNames, float[] values)
    {
        var configs = CreateConfigDatabase(
            cost: 0,
            phases: CreateResourceContractPhases(),
            paramNames: paramNames,
            paramsValues: values);

        var report = Validate(configs);

        var error = Assert.Single(report.Entries, entry =>
            entry.Code == "moba.skill.configuration.invalid_level_parameters");
        Assert.True(error.BlocksStartup);
        Assert.True(report.ShouldBlockStartup);
        Assert.Contains("skillId=", error.Message);
    }

    [Fact]
    public void Pipeline_payload_uses_the_frozen_cast_configuration_snapshot()
    {
        var aimPos = Vec3.Zero;
        var aimDir = Vec3.Forward;
        var request = new SkillCastRequest(
            SkillId,
            skillSlot: 2,
            casterActorId: 101,
            targetActorId: 202,
            in aimPos,
            in aimDir,
            worldServices: null,
            eventBus: null,
            casterUnit: null,
            targetUnit: null);
        var castContext = new SkillCastContext();
        castContext.Initialize(in request, skillLevel: 2);
        castContext.ResolvedConfiguration = new ResolvedSkillCastConfiguration(
            SkillId,
            skillLevel: 2,
            ResourceType.Mana,
            resourceCost: 35,
            cooldownMs: 2400,
            hasLevelConfiguration: true);
        var pipelineContext = new SkillPipelineContext();
        pipelineContext.Initialize(new object(), in request, castContext);

        castContext.ResolvedConfiguration = new ResolvedSkillCastConfiguration(
            SkillId,
            skillLevel: 2,
            ResourceType.Mana,
            resourceCost: 99,
            cooldownMs: 9900,
            hasLevelConfiguration: true);

        var accessor = new SkillPipelineContextPayloadAccessor(
            configs: null,
            actors: null);
        var costField = SkillRulePayloadFields.FieldId(SkillRulePayloadFields.SkillCost);
        var cooldownField = SkillRulePayloadFields.FieldId(SkillRulePayloadFields.SkillCooldownMs);

        Assert.True(accessor.TryGet(in pipelineContext, costField, out int cost));
        Assert.True(accessor.TryGet(in pipelineContext, cooldownField, out int cooldownMs));
        Assert.Equal(35, cost);
        Assert.Equal(2400, cooldownMs);
    }

    [Fact]
    public void Generated_dynamic_field_catalog_uses_current_config_not_process_registration()
    {
        var first = CreateConfigDatabase(0, Array.Empty<SkillPhaseDTO>(), paramNames: new[] { "review_catalog_first" }, paramsValues: new[] { 3f });
        var second = CreateConfigDatabase(0, Array.Empty<SkillPhaseDTO>(), paramNames: new[] { "review_catalog_second" }, paramsValues: new[] { 4f });
        var unknownSupport = new MobaPayloadReadSupport(null);
        var firstSupport = new MobaPayloadReadSupport(first);
        var secondSupport = new MobaPayloadReadSupport(second);
        foreach (var payload in new[] { typeof(SkillPipelineContext), typeof(SkillCastContext), typeof(ProjectileHitArgs) })
        {
            Assert.True(MobaGeneratedPayloadAccessorManifest.TryGetDynamicFields(payload, out var catalog));
            var firstId = SkillRulePayloadFields.FieldId(catalog.Prefix + "review_catalog_first");
            var secondId = SkillRulePayloadFields.FieldId(catalog.Prefix + "review_catalog_second");
            var firstFields = catalog.CollectFieldIds(first);
            var secondFields = catalog.CollectFieldIds(second);
            var descriptor = Assert.Single(catalog.EnumerateFields(second));
            Assert.Equal(catalog.Prefix + "review_catalog_second", descriptor.Path);
            Assert.Equal(secondId, descriptor.Id);
            Assert.Equal(payload != typeof(ProjectileHitArgs), descriptor.SupportsInt);
            Assert.Null(descriptor.FieldIdLabel);
            Assert.Contains(firstId, firstFields);
            Assert.DoesNotContain(firstId, secondFields);
            Assert.Contains(secondId, secondFields);
            Assert.False(unknownSupport.TryGetSupport(payload, firstId, MobaPayloadFieldReadKind.Double, out _));
            Assert.True(firstSupport.TryGetSupport(payload, firstId, MobaPayloadFieldReadKind.Double, out var supported) && supported);
            Assert.True(secondSupport.TryGetSupport(payload, firstId, MobaPayloadFieldReadKind.Double, out supported) && !supported);
            Assert.True(secondSupport.TryGetSupport(payload, secondId, MobaPayloadFieldReadKind.Double, out supported) && supported);
            Assert.True(secondSupport.TryGetSupport(payload, secondId, MobaPayloadFieldReadKind.Int, out supported));
            Assert.Equal(payload != typeof(ProjectileHitArgs), supported);
        }
        Assert.False(MobaProjectileHitPayloadAccessor.SupportsField(MobaBattlePayloadFields.FieldId("skill_level_review_catalog_first")));
    }

    [Fact]
    public void Projectile_dynamic_support_is_world_local_and_reloadable_without_changing_snapshot_reads()
    {
        var first = CreateConfigDatabase(0, Array.Empty<SkillPhaseDTO>(), paramNames: new[] { "first" }, paramsValues: new[] { 3f });
        var second = CreateConfigDatabase(0, Array.Empty<SkillPhaseDTO>(), paramNames: new[] { "second" }, paramsValues: new[] { 4f });
        var firstRegistry = new PayloadAccessorRegistry();
        var secondRegistry = new PayloadAccessorRegistry();
        MobaGeneratedPayloadAccessorManifest.Register(firstRegistry, () => first);
        MobaGeneratedPayloadAccessorManifest.Register(secondRegistry, () => second);
        var firstId = MobaBattlePayloadFields.FieldId("skill_level_first");
        var secondId = MobaBattlePayloadFields.FieldId("skill_level_second");
        Assert.True(firstRegistry.TryIsFieldSupported(typeof(ProjectileHitArgs), firstId, out var supported) && supported);
        Assert.True(secondRegistry.TryIsFieldSupported(typeof(ProjectileHitArgs), firstId, out supported) && !supported);
        Assert.True(secondRegistry.TryIsFieldSupported(typeof(ProjectileHitArgs), secondId, out supported) && supported);
        Assert.True(firstRegistry.TryIsIntFieldSupported(typeof(ProjectileHitArgs), firstId, out supported) && !supported);
        var payload = new ProjectileHitArgs();
        payload.SetSkillParameter(firstId, 3.5d);
        Assert.True(firstRegistry.TryGetDouble(in payload, firstId, out var value));
        Assert.Equal(3.5d, value);
        var result = first.ReloadFromDtoArrays(new Dictionary<Type, Array>
        {
            [typeof(SkillDTO)] = new[] { new SkillDTO { Id = SkillId, LevelTableId = LevelTableId } },
            [typeof(SkillLevelTableDTO)] = new[] { new SkillLevelTableDTO { Id = LevelTableId, ParamNames = new[] { "second" }, Levels = new[] { new SkillLevelDTO { Params = new[] { 4f } } } } }
        }, strict: false);
        Assert.True(result.Succeeded, result.Error);
        Assert.True(firstRegistry.TryIsFieldSupported(typeof(ProjectileHitArgs), firstId, out supported) && !supported);
        Assert.True(firstRegistry.TryIsFieldSupported(typeof(ProjectileHitArgs), secondId, out supported) && supported);
        Assert.True(firstRegistry.TryGetDouble(in payload, firstId, out value));
        Assert.Equal(3.5d, value);
        Assert.False(firstRegistry.TryGetInt(in payload, firstId, out _));
        Assert.False(secondRegistry.TryGetDouble(in payload, secondId, out _));
        var noConfig = new PayloadAccessorRegistry();
        MobaGeneratedPayloadAccessorManifest.Register(noConfig);
        Assert.False(noConfig.TryIsFieldSupported(typeof(ProjectileHitArgs), firstId, out _));
        Assert.False(new MobaPayloadReadSupport(null, noConfig).IsUnsupported(typeof(ProjectileHitArgs), firstId));
        Assert.True(new MobaPayloadReadSupport(first).IsUnsupported(typeof(ProjectileHitArgs), firstId));
        Assert.False(new MobaPayloadReadSupport(first).IsUnsupported(typeof(ProjectileHitArgs), secondId));
    }

    [Fact]
    public void Generated_skill_payloads_share_config_parameter_contract_across_typed_and_wrapped_reads()
    {
        var configs = CreateConfigDatabase(0, Array.Empty<SkillPhaseDTO>(), paramNames: new[] { "sample" }, paramsValues: new[] { 3.5f });
        var services = new TestWorldResolver(configs);
        var pipelineAccessor = new SkillPipelineContextPayloadAccessor(services);
        var castAccessor = new SkillCastContextPayloadAccessor(services);
        var registry = new PayloadAccessorRegistry();
        pipelineAccessor.Register(registry);
        castAccessor.Register(registry);
        var objectAccessor = new MobaObjectPayloadAccessor(registry);
        objectAccessor.Register();
        var fieldId = SkillRulePayloadFields.FieldId("skill.param.sample");
        var unknownId = SkillRulePayloadFields.FieldId("skill.param.missing");
        foreach (var payloadType in new[] { typeof(SkillPipelineContext), typeof(SkillCastContext) })
        {
            Assert.True(registry.TryIsFieldSupported(payloadType, fieldId, out var supported) && supported);
            Assert.True(registry.TryIsFieldSupported(payloadType, unknownId, out supported) && !supported);
            Assert.True(MobaGeneratedPayloadAccessorManifest.TryGetFields(payloadType, out var fields));
            Assert.Equal(payloadType == typeof(SkillPipelineContext) ? 13 : 5, fields.Count);
            Assert.DoesNotContain(fields, field => field.Id == fieldId);
        }
        var request = new SkillCastRequest(SkillId, 2, 101, 202, Vec3.Zero, Vec3.Forward,
            services, null, null, null);
        var cast = new SkillCastContext();
        cast.Initialize(in request, skillLevel: 1);
        var pipeline = new SkillPipelineContext();
        pipeline.Initialize(new object(), in request, cast);
        Assert.True(registry.TryGetDouble(in cast, fieldId, out var castNumber));
        Assert.True(registry.TryGetDouble(in pipeline, fieldId, out var pipelineNumber));
        Assert.Equal(3.5d, castNumber);
        Assert.Equal(castNumber, pipelineNumber);
        foreach (var payload in new object[] { cast, pipeline, EffectContextWrapper.Wrap(pipeline) })
        {
            Assert.True(registry.TryGetDouble<object>(in payload, fieldId, out var number));
            Assert.Equal(3.5d, number);
            Assert.True(registry.TryGetInt<object>(in payload, fieldId, out var integer));
            Assert.Equal(4, integer);
            Assert.False(registry.TryGetDouble<object>(in payload, unknownId, out _));
        }
        Assert.False(pipelineAccessor.TryGet(in pipeline, SkillRulePayloadFields.FieldId(SkillRulePayloadFields.SkillCost), out double _));
        Assert.False(pipelineAccessor.TryGet(in pipeline, SkillRulePayloadFields.FieldId(SkillRulePayloadFields.CasterMana), out int _));
        var result = configs.ReloadFromDtoArrays(new Dictionary<Type, Array>
        {
            [typeof(SkillDTO)] = new[] { new SkillDTO { Id = SkillId, LevelTableId = LevelTableId } },
            [typeof(SkillLevelTableDTO)] = new[] { new SkillLevelTableDTO { Id = LevelTableId, ParamNames = new[] { "replacement" }, Levels = new[] { new SkillLevelDTO { Params = new[] { 8.25f } } } } },
        }, strict: false);
        Assert.True(result.Succeeded, result.Error);
        var replacementId = SkillRulePayloadFields.FieldId("skill.param.replacement");
        Assert.False(castAccessor.SupportsRuntimeField(fieldId));
        Assert.False(pipelineAccessor.SupportsRuntimeField(fieldId));
        Assert.True(castAccessor.SupportsRuntimeField(replacementId));
        Assert.True(pipelineAccessor.SupportsRuntimeField(replacementId));
        Assert.True(registry.TryGetDouble(in cast, replacementId, out castNumber));
        Assert.True(registry.TryGetDouble(in pipeline, replacementId, out pipelineNumber));
        Assert.Equal(8.25d, castNumber);
        Assert.Equal(castNumber, pipelineNumber);
    }

    [Theory]
    [InlineData(ProjectileHitPolicyKind.ExitOnHit, 0, 0, 1)]
    [InlineData(ProjectileHitPolicyKind.Pierce, 3, 3, 0)]
    [InlineData(ProjectileHitPolicyKind.Pierce, -1, -1, 0)]
    [InlineData(ProjectileHitPolicyKind.Bounce, 3, 3, 3)]
    public void Projectile_hit_policy_resolves_authored_values_to_runtime_contract(
        ProjectileHitPolicyKind policy, int authoredHits, int expectedPolicyParam, int expectedHitsRemaining)
    {
        var projectile = new ProjectileMO(new ProjectileDTO
        {
            Id = 9001,
            HitPolicyKind = (int)policy,
            HitsRemaining = authoredHits,
        });

        Assert.True(projectile.TryResolveRuntimeSettings(out var resolvedPolicy, out var policyParam,
            out var hitsRemaining, out var error), error);
        Assert.Equal(policy, resolvedPolicy);
        Assert.Equal(expectedPolicyParam, policyParam);
        Assert.Equal(expectedHitsRemaining, hitsRemaining);
    }

    [Theory]
    [InlineData(ProjectileHitPolicyKind.Pierce, 0)]
    [InlineData(ProjectileHitPolicyKind.Bounce, 0)]
    [InlineData((ProjectileHitPolicyKind)9876, 1)]
    public void Invalid_projectile_hit_policy_is_rejected_by_runtime_config_validation(
        ProjectileHitPolicyKind policy, int authoredHits)
    {
        var configs = new MobaConfigDatabase();
        var result = configs.ReloadFromDtoArrays(
            new Dictionary<Type, Array>
            {
                [typeof(ProjectileDTO)] = new[]
                {
                    new ProjectileDTO
                    {
                        Id = 9002,
                        HitPolicyKind = (int)policy,
                        HitsRemaining = authoredHits,
                    },
                },
            },
            strict: false);
        Assert.True(result.Succeeded, result.Error);

        var report = Validate(configs);

        var error = Assert.Single(report.Entries, entry =>
            entry.Path == "projectile.9002.hitPolicy");
        Assert.True(error.BlocksStartup);
        Assert.True(report.ShouldBlockStartup);
    }

    [Fact]
    public void Non_finite_projectile_arc_configuration_is_rejected()
    {
        var projectile = new ProjectileMO(new ProjectileDTO
        {
            Id = 9003,
            TrackingArcHeightPerUnit = float.NaN,
        });

        Assert.False(projectile.TryResolveRuntimeSettings(out _, out _, out _, out var error));
        Assert.Contains("TrackingArcHeightPerUnit", error);
    }

    [Fact]
    public void Projectile_hit_unit_subtype_defaults_to_any_and_rejects_negative_values()
    {
        var anyUnit = new ProjectileMO(new ProjectileDTO { Id = 9004 });
        Assert.True(anyUnit.TryResolveRuntimeSettings(out _, out _, out _, out var anyError), anyError);
        Assert.Equal(0, anyUnit.HitUnitSubType);

        var heroOnly = new ProjectileMO(new ProjectileDTO { Id = 9005, HitUnitSubType = (int)UnitSubType.Hero });
        Assert.True(heroOnly.TryResolveRuntimeSettings(out _, out _, out _, out var heroError), heroError);
        Assert.Equal((int)UnitSubType.Hero, heroOnly.HitUnitSubType);

        var invalid = new ProjectileMO(new ProjectileDTO { Id = 9006, HitUnitSubType = -1 });
        Assert.False(invalid.TryResolveRuntimeSettings(out _, out _, out _, out var error));
        Assert.Contains("HitUnitSubType", error);
    }

    private static MobaRuntimeValidationReport Validate(
        MobaConfigDatabase configs,
        TriggerPlanJsonDatabase triggers = null,
        MobaEventSubscriptionRegistry eventRegistry = null)
    {
        var report = new MobaRuntimeValidationReport();
        var context = new MobaRuntimeValidationContext(
            new TestWorldResolver(configs, triggers, eventRegistry),
            "test",
            MobaRuntimeValidationInvocation.Manual);
        new MobaBattleConfigReferenceValidator().Validate(in context, report);
        return report;
    }

    private static TriggerPlanJsonDatabase CreateTriggerDatabase(int triggerId, TriggerPlanScope scope)
    {
        var plans = new TriggerPlanJsonDatabase();
        var plan = new TriggerPlan<object>(phase: 0, priority: 0, triggerId: triggerId);
        plans.AddRecord(new TriggerPlanJsonDatabase.Record(
            triggerId,
            eventName: string.Empty,
            eventId: 0,
            scope: scope,
            in plan));
        return plans;
    }

    private static MobaConfigDatabase CreateConfigDatabase(
        int cost,
        SkillPhaseDTO[] phases,
        Action<SkillDTO> configureSkill = null,
        string[] paramNames = null,
        float[] paramsValues = null,
        AoeDTO[] areas = null)
    {
        var configs = new MobaConfigDatabase();
        var skill = new SkillDTO
        {
            Id = SkillId,
            Name = "contract_test_skill",
            CooldownMs = 1000,
            SkillType = (int)SkillType.Active,
            Tags = Array.Empty<int>(),
            LevelTableId = LevelTableId,
            CastFlowId = CastFlowId,
        };
        configureSkill?.Invoke(skill);
        var result = configs.ReloadFromDtoArrays(
            new Dictionary<Type, Array>
            {
                [typeof(SkillDTO)] = new[] { skill },
                [typeof(SkillLevelTableDTO)] = new[]
                {
                    new SkillLevelTableDTO
                    {
                        Id = LevelTableId,
                        Levels = new[]
                        {
                        new SkillLevelDTO
                        {
                            CooldownMs = 1000,
                            Cost = cost,
                            Params = paramsValues ?? Array.Empty<float>(),
                        },
                    },
                    ParamNames = paramNames ?? Array.Empty<string>(),
                },
                },
                [typeof(SkillFlowDTO)] = new[]
                {
                    new SkillFlowDTO
                    {
                        Id = CastFlowId,
                        Name = "contract_test_flow",
                        Phases = phases,
                    },
                },
                [typeof(AoeDTO)] = areas ?? Array.Empty<AoeDTO>(),
            },
            strict: false);

        Assert.True(result.Succeeded, result.Error);
        return configs;
    }

    private static SkillPhaseDTO[] CreateResourceContractPhases()
    {
        return new[]
        {
            CreateRulePlanPhase("release", 900101011),
            CreateRulePlanPhase("commit", 900101012),
        };
    }

    private static SkillPhaseDTO CreateRulePlanPhase(string phaseId, int triggerId)
    {
        return new SkillPhaseDTO
        {
            Type = (int)SkillPhaseType.RulePlan,
            PhaseId = phaseId,
            RulePlan = new SkillRulePlanPhaseDTO
            {
                TriggerIds = new[] { triggerId },
                AbortOnFailure = true,
            },
        };
    }

    private sealed class TestWorldResolver : IWorldResolver
    {
        private readonly Dictionary<Type, object> _services = new();

        public TestWorldResolver(
            MobaConfigDatabase configs,
            TriggerPlanJsonDatabase triggers = null,
            MobaEventSubscriptionRegistry eventRegistry = null)
        {
            _services[typeof(MobaConfigDatabase)] = configs;
            if (triggers != null)
            {
                _services[typeof(TriggerPlanJsonDatabase)] = triggers;
            }
            if (eventRegistry != null)
            {
                _services[typeof(MobaEventSubscriptionRegistry)] = eventRegistry;
            }
        }

        public object Resolve(Type serviceType)
        {
            return _services[serviceType];
        }

        public T Resolve<T>()
        {
            return (T)Resolve(typeof(T));
        }

        public bool TryResolve(Type serviceType, out object instance)
        {
            return _services.TryGetValue(serviceType, out instance);
        }

        public bool TryResolve<T>(out T instance)
        {
            if (_services.TryGetValue(typeof(T), out var value))
            {
                instance = (T)value;
                return true;
            }

            instance = default;
            return false;
        }
    }
}
