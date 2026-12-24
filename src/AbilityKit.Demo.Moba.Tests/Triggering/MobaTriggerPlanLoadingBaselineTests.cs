using AbilityKit.Ability.Config;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Console.Bootstrap;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Predicates;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Payload;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Behavior.Predicates;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;
using Xunit.Abstractions;

namespace AbilityKit.Demo.Moba.Tests.Triggering;

[Collection("Moba trigger loading settings")]
public sealed class MobaTriggerPlanLoadingBaselineTests(ITestOutputHelper output)
{
    private const string AggregatePath = "ability/ability_trigger_plans.json";
    private const string RuleDirectory = "ability/rules";
    private const string RulePath = RuleDirectory + "/nested/override.json";

    [Fact]
    public void Published_revision_matches_legacy_token_tree()
    {
        Assert.True(new ConsoleTextAssetLoader().TryLoadText("luban/" + AggregatePath, out var json));
        var database = new TriggerPlanJsonDatabase();
        database.LoadFromJson(json);
        var canonical = AssertCanonicalRevision(json);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(canonical))), database.ContentRevision);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"Strings":{"2":"二","10":"十","-1":null},"Templates":{"z":{},"A":{"Defaults":{"中":{"ConstValue":-0.125},"a":null}}}}""")]
    [InlineData("""{"Triggers":[{"TriggerId":3,"EventName":"a\n\"b","Scope":1,"Actions":[{"Args":{"b":{"ConstValue":1e-15},"A":{"ConstValue":-0.0}}}]},{"TriggerId":1}]}""")]
    public void Revision_preserves_nested_keys_defaults_and_arrays(string json) => AssertCanonicalRevision(json);

    private static string AssertCanonicalRevision(string json)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic;
        var database = typeof(TriggerPlanJsonDatabase);
        var dto = JsonConvert.DeserializeObject(json, database.GetNestedType("TriggerPlanDatabaseDto", flags)!)!;
        var expected = (string)database.GetMethod("RenderCanonicalRevision", flags | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { JToken.FromObject(dto, new JsonSerializer()) })!;
        var actual = (string)database.GetMethod("SerializeRevision", flags | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new[] { dto })!;
        Assert.Equal(expected, actual);
        return actual;
    }

    [Fact]
    public void Revision_render_preserves_legacy_ordinal_order_and_nested_array_order()
    {
        var render = typeof(TriggerPlanJsonDatabase).GetMethod("RenderCanonicalRevision",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var source = JObject.Parse("""{"z":{},"a":[{"中":"值\n","B":null,"A":true},2,1],"Z":[],"10":0.25,"2":-1}""");
        var original = source.ToString(Formatting.None);
        Assert.Equal("""{"10":0.25,"2":-1,"Z":[],"a":[{"A":true,"B":null,"中":"值\n"},2,1],"z":{}}""",
            (string)render.Invoke(null, new object[] { source })!);
        Assert.Equal(original, source.ToString(Formatting.None));
    }

    [Theory]
    [InlineData("give_damage", true)]
    [InlineData("add_shield", true)]
    [InlineData("heal", true)]
    [InlineData("consume_resource", false)]
    public void Static_composite_parameters_are_read_only_for_declared_action_groups(string name, bool supported)
    {
        var database = new TriggerPlanJsonDatabase();
        database.LoadFromJson($$"""
            {"Triggers":[{"TriggerId":1,"Actions":[{"ActionId":{{TriggeringConstants.GetActionId(name).Value}},
              "Args":{"target_query_id":{"Kind":"Const","ConstValue":11},"magnitude_value":{"Kind":"Const","ConstValue":4} } }] } ] }
            """);
        Assert.True(database.TryGetRecordByTriggerId(1, out var record));
        var action = Assert.Single(record.Plan.Actions);
        Assert.Equal(supported, MobaStaticPlanReader.DeclaresAuthoringKind(action, MobaPlanActionArgKind.TargetRequest));
        Assert.Equal(supported ? 11 : (int?)null, MobaStaticPlanReader.ConfiguredTargetQueryId(action));
        Assert.Equal(supported, MobaStaticPlanReader.HasConfiguredMagnitude(action));
    }

    [Theory]
    [InlineData("{}", 0)]
    [InlineData("{'query_template_id':{'Kind':'PayloadField','FieldId':1}}", null)]
    [InlineData("{'query_template_id':{'Kind':'Const','ConstValue':11},'target_query_id':{'Kind':'Const','ConstValue':12}}", null)]
    [InlineData("{'target_query_id':{'Kind':'Const','ConstValue':11,'Offset':1}}", null)]
    public void Static_target_query_does_not_guess_dynamic_or_ambiguous_references(string arguments, int? expected)
    {
        var database = new TriggerPlanJsonDatabase();
        var aggregate = new JObject { ["Triggers"] = new JArray(new JObject { ["TriggerId"] = 1,
            ["Actions"] = new JArray(new JObject { ["ActionId"] = TriggeringConstants.GetActionId("give_damage").Value,
                ["Args"] = JObject.Parse(arguments) }) }) };
        database.LoadFromJson(aggregate.ToString());
        Assert.True(database.TryGetRecordByTriggerId(1, out var record));
        Assert.Equal(expected, MobaStaticPlanReader.ConfiguredTargetQueryId(Assert.Single(record.Plan.Actions)));
    }

    [Theory]
    [InlineData("spawn_area", true)]
    [InlineData("spawn_area_batch", true)]
    [InlineData("spawn_area_pattern", true)]
    [InlineData("remove_area", false)]
    public void Static_parameter_declaration_distinguishes_shared_area_radius_from_unsupported_fields(string name, bool declaresRadius)
    {
        var database = new TriggerPlanJsonDatabase();
        database.LoadFromJson($$"""
            {"Triggers":[{"TriggerId":1,"Actions":[{"ActionId":{{TriggeringConstants.GetActionId(name).Value}},
              "Args":{"radiusOverride_1":{"Kind":"Const","ConstValue":4} } }] } ] }
            """);
        Assert.True(database.TryGetRecordByTriggerId(1, out var record));
        var action = Assert.Single(record.Plan.Actions);
        Assert.Equal(declaresRadius, MobaStaticPlanReader.DeclaresParameter(action, "radius"));
        Assert.Equal(declaresRadius ? 4d : (double?)null, MobaStaticPlanReader.ConstantNumber(action, "radius"));
    }

    [Fact]
    public void Effective_event_and_predicate_metadata_reflect_compiled_and_source_records()
    {
        var database = new TriggerPlanJsonDatabase();
        database.LoadFromJson("""
            {"Triggers":[
              {"TriggerId":809,"EventName":"test.passive.named","Predicate":{"Kind":"expr","Nodes":[{"Kind":"Const","ConstValue":true}]}},
              {"TriggerId":810,"EventId":123,"Predicate":{"Kind":"expr","Nodes":[]}},
              {"TriggerId":811,"EventId":456}
            ]}
            """);
        var overlay = new TriggerPlanJsonDatabase();
        overlay.LoadFromJson("""
            {"id":811,"event":"test.passive.override","actions":[{"type":"consume_resource","amount":1}]}
            """, RulePath);
        database.MergeFrom(overlay, replaceExisting: true);
        Assert.True(database.TryGetRecordByTriggerId(809, out var named));
        Assert.Equal("test.passive.named", named.EventName);
        Assert.NotEqual(0, named.EventId);
        Assert.True(named.Plan.HasPredicate);
        Assert.True(database.TryGetRecordByTriggerId(810, out var empty));
        Assert.Equal(123, empty.EventId);
        Assert.False(empty.Plan.HasPredicate);
        Assert.True(database.TryGetRecordByTriggerId(811, out var replaced));
        Assert.Equal("test.passive.override", replaced.EventName);
        Assert.NotEqual(456, replaced.EventId);
    }

    [Fact]
    public void Moba_plan_conditions_do_not_require_object_predicate_subclasses()
    {
        Assert.DoesNotContain(typeof(MobaPlanPredicateFunctions).Assembly.GetTypes(),
            type => !type.IsAbstract && typeof(AutoPredicate).IsAssignableFrom(type));
    }

    [Fact]
    public void Integrity_rejects_event_id_that_does_not_match_event_name()
    {
        const string eventName = "test.event_id.contract";
        const int triggerId = 990100;
        var events = new MobaEventSubscriptionRegistry();
        events.RegisterExact<ProjectileHitArgs>(eventName);
        var plan = new TriggerPlan<object>(0, 0, triggerId);
        var database = new TriggerPlanJsonDatabase();
        database.AddRecord(new TriggerPlanJsonDatabase.Record(
            triggerId,
            eventName,
            TriggeringIdUtil.GetEventEid(eventName) + 1,
            TriggerPlanScope.Global,
            in plan));

        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, events, new PayloadAccessorRegistry(), report);

        var diagnostic = Assert.Single(report.Entries,
            entry => entry.Code == "moba.trigger.plan.event_id_mismatch");
        Assert.EndsWith(".eventId", diagnostic.Path);
    }

    [Fact]
    public void Integrity_accepts_event_id_derived_from_event_name()
    {
        const string eventName = "test.event_id.contract.valid";
        const int triggerId = 990099;
        var events = new MobaEventSubscriptionRegistry();
        events.RegisterExact<ProjectileHitArgs>(eventName);
        var plan = new TriggerPlan<object>(0, 0, triggerId);
        var database = new TriggerPlanJsonDatabase();
        database.AddRecord(new TriggerPlanJsonDatabase.Record(
            triggerId,
            eventName,
            TriggeringIdUtil.GetEventEid(eventName),
            TriggerPlanScope.Global,
            in plan));

        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, events, new PayloadAccessorRegistry(), report);

        Assert.DoesNotContain(report.Entries,
            entry => entry.Code == "moba.trigger.plan.event_id_mismatch");
    }

    [Theory]
    [InlineData(CombatPredicateContracts.Function.HasBuff, 123, 1)]
    [InlineData(CombatPredicateContracts.Function.HasBuffOwner, 123, 1)]
    [InlineData(CombatPredicateContracts.Function.OwnerMatchesPayloadSource, 0, 0)]
    [InlineData(CombatPredicateContracts.Function.OwnerMatchesPayloadTarget, 0, 0)]
    [InlineData(CombatPredicateContracts.Function.TargetIsFlyingProjectile, 0, 0)]
    public void Runtime_conditions_load_as_registered_plan_functions_and_payload_comparisons(string functionKey, int left, int right)
    {
        const int triggerId = 990101;
        var database = new TriggerPlanJsonDatabase();
        database.LoadFromJson($$"""
            {
              "FormatVersion": 1,
              "Triggers": [{
                "TriggerId": {{triggerId}}, "EventName": "damage.attack.before_calc", "Scope": 1,
                "Predicate": {"Kind": "expr", "Nodes": [
                  {"Kind": "Function", "FunctionId": {{StableStringId.Get(functionKey)}}, "FunctionArity": 2,
                   "Left": {"Kind": "Const", "ConstValue": {{left}} }, "Right": {"Kind": "Const", "ConstValue": {{right}} } },
                  {"Kind": "CompareNumeric", "CompareOp": "LessThan",
                   "Left": {"Kind": "PayloadField", "FieldId": {{MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.TargetHp)}} },
                   "Right": {"Kind": "PayloadField", "FieldId": {{MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.TargetMaxHp)}}, "HasScale": true, "Scale": 0.35} },
                  {"Kind": "And"}
                ]}
              }]
            }
            """, "predicate-runtime-contract");

        Assert.True(database.TryGetRecordByTriggerId(triggerId, out var record));
        Assert.Equal(TriggerPlanScope.OwnerBound, record.Scope);
        var nodes = record.Plan.PredicateExpr.Nodes;
        Assert.Equal(new[] { EBoolExprNodeKind.Function, EBoolExprNodeKind.CompareNumeric, EBoolExprNodeKind.And },
            nodes.Select(node => node.Kind));
        var function = nodes[0];
        Assert.Equal(StableStringId.Get(functionKey), function.FunctionId.Value);
        Assert.Equal(2, function.FunctionArity);
        Assert.Equal((double)left, function.Left.ConstValue);
        Assert.Equal((double)right, function.Right.ConstValue);
        var functions = new FunctionRegistry();
        MobaPlanPredicateFunctions.Register(functions);
        Assert.True(functions.TryGet<Predicate2<object, IWorldResolver>>(function.FunctionId, out _, out var deterministic));
        Assert.True(deterministic);
        var comparison = nodes[1];
        Assert.Equal(AbilityKit.Triggering.Runtime.Config.ECompareOp.LessThan, comparison.CompareOp);
        Assert.Equal(MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.TargetHp), comparison.Left.FieldId);
        Assert.Equal(MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.TargetMaxHp), comparison.Right.FieldId);
        Assert.True(comparison.Right.HasScale);
        Assert.Equal(0.35d, comparison.Right.Scale);
    }

    [Theory]
    [InlineData("health_percent")]
    [InlineData("has_buff")]
    [InlineData("owner_matches_payload_source")]
    [InlineData("owner_matches_payload_target")]
    [InlineData("target_is_flying_projectile")]
    public void Legacy_moba_source_conditions_do_not_reintroduce_runtime_conversion(string type)
    {
        var database = new TriggerPlanJsonDatabase();
        database.LoadFromJson(Plan(7));
        var previousRecords = database.Records;
        var error = Assert.Throws<InvalidOperationException>(() => database.LoadFromJson($$"""
            {"triggers": [{"id": 990101, "event": "damage.attack.before_calc", "scope": "owner",
                "conditions": [{"type": "{{type}}", "buff_id": 123}],
                "actions": [{"type": "debug_log", "message": "legacy"}]}]}
            """, "retired-moba-source"));

        Assert.Contains($"Unsupported condition type: {type}", error.Message);
        Assert.Same(previousRecords, database.Records);
    }

    [Theory]
    [InlineData("set_gameplay_var", "field_id_2", "base_damage", "damage.attack.before_calc", true)]
    [InlineData("set_gameplay_var", "scopePayloadFieldId", "attacker_actor_id", "damage.attack.before_calc", false)]
    [InlineData("set_gameplay_var", "scope_payload_field_id", "unknown_field", "damage.attack.before_calc", true)]
    [InlineData("set_gameplay_var", "scope_payload_field_id", "unknown_field", "", false)]
    [InlineData("set_gameplay_var", "scope_payload_field_id", "", "damage.attack.before_calc", false)]
    [InlineData("advance_gameplay_counter", "scope_field_id", "base_damage", "damage.attack.before_calc", false)]
    [InlineData("advance_gameplay_counter", "scope_field_id", "", "damage.attack.before_calc", true)]
    [InlineData("add_buff", "target_actor_payload_field_id", "base_damage", "damage.attack.before_calc", false)]
    [InlineData("add_buff", "target_payload_field_id", "unknown_field", "damage.attack.before_calc", true)]
    [InlineData("add_buff", "target_payload_field_id", "", "damage.attack.before_calc", false)]
    [InlineData("consume_gameplay_counter", "scope_field_id", "unknown_field", "skill.cast.start", false)]
    [InlineData("consume_gameplay_counter", "scope_field_id", "unknown_field", "damage.apply.after", true)]
    public void Integrity_checks_indirect_field_contracts(string actionName, string alias, string fieldName, string eventName, bool reject)
    {
        ActionSchemaRegistry.Register<SetGameplayVarArgs, IWorldResolver>(SetGameplayVarSchema.Instance);
        ActionSchemaRegistry.Register<AdvanceGameplayCounterArgs, IWorldResolver>(AdvanceGameplayCounterSchema.Instance);
        ActionSchemaRegistry.Register<AddBuffArgs, IWorldResolver>(AddBuffSchema.Instance);
        ActionSchemaRegistry.Register<ConsumeGameplayCounterArgs, IWorldResolver>(ConsumeGameplayCounterSchema.Instance);
        var fieldId = fieldName.Length == 0 ? 0 : MobaBattlePayloadFields.FieldId(fieldName);
        var action = ActionCallPlan.WithArgs(TriggeringConstants.GetActionId(actionName), new Dictionary<string, ActionArgValue>
        {
            [alias] = ActionArgValue.OfConst(fieldId, alias),
            ["key_id"] = ActionArgValue.OfConst(1001, "key_id"),
            ["threshold"] = ActionArgValue.OfConst(3, "threshold"),
            ["trigger_id"] = ActionArgValue.OfConst(990102, "trigger_id"),
            ["buff_id"] = ActionArgValue.OfConst(1, "buff_id"),
        });
        const int triggerId = 990101;
        var plan = new TriggerPlan<object>(0, 0, triggerId, actions: new[] { action });
        var database = new TriggerPlanJsonDatabase();
        database.AddRecord(new TriggerPlanJsonDatabase.Record(triggerId, eventName,
            eventName.Length == 0 ? 0 : TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.OwnerBound, in plan));
        foreach (var registerAccessors in new[] { false, true })
        {
            var registry = new PayloadAccessorRegistry();
            if (registerAccessors) MobaGeneratedPayloadAccessorManifest.Register(registry);
            var report = new MobaRuntimeValidationReport();
            MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, new MobaEventSubscriptionRegistry(), registry, report);
            var failures = report.Entries.Where(entry => entry.Code.StartsWith("moba.trigger.plan.indirect_payload_field_", StringComparison.Ordinal)).ToArray();
            Assert.Equal(reject ? 1 : 0, failures.Length);
            if (reject) Assert.EndsWith(".args." + alias, failures[0].Path);
        }
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("configured", false)]
    [InlineData("other", true)]
    public void Validators_use_current_config_for_dynamic_payload_reads(string parameterName, bool reject)
    {
        MobaConfigDatabase CreateConfigs(string name)
        {
            var configs = new MobaConfigDatabase();
            var result = configs.ReloadFromDtoArrays(new Dictionary<Type, Array>
            {
                [typeof(SkillDTO)] = new[] { new SkillDTO { Id = 1, LevelTableId = 1 } },
                [typeof(SkillLevelTableDTO)] = new[] { new SkillLevelTableDTO { Id = 1, ParamNames = new[] { name }, Levels = new[] { new SkillLevelDTO { Params = new[] { 3f } } } } }
            }, strict: false);
            Assert.True(result.Succeeded, result.Error);
            return configs;
        }

        var configs = parameterName == null ? null : CreateConfigs(parameterName);
        var events = new MobaEventSubscriptionRegistry();
        const string eventName = "gameplay.test_dynamic_payload";
        events.RegisterExact<ProjectileHitArgs>(eventName);
        ActionSchemaRegistry.Register<SpawnAreaArgs, IWorldResolver>(SpawnAreaSchema.Instance);
        ActionSchemaRegistry.Register<SetGameplayVarArgs, IWorldResolver>(SetGameplayVarSchema.Instance);
        var fieldId = MobaBattlePayloadFields.FieldId("skill_level_configured");
        var action = ActionCallPlan.WithArgs(TriggeringConstants.SpawnAreaId, new Dictionary<string, ActionArgValue>
        {
            ["area_id"] = ActionArgValue.Of(NumericValueRefDsl.Payload(fieldId), "area_id"),
        });
        var indirect = ActionCallPlan.WithArgs(TriggeringConstants.GetActionId("set_gameplay_var"), new Dictionary<string, ActionArgValue>
        {
            ["scope_payload_field_id"] = ActionArgValue.OfConst(fieldId, "scope_payload_field_id"),
            ["key_id"] = ActionArgValue.OfConst(1001, "key_id"),
        });
        var plan = new TriggerPlan<object>(0, 0, 990104, actions: new[] { action, indirect });
        var database = new TriggerPlanJsonDatabase();
        database.AddRecord(new TriggerPlanJsonDatabase.Record(990104, eventName,
            TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.Global, in plan));
        var registry = new PayloadAccessorRegistry();
        var foreign = configs == null ? null : CreateConfigs(reject ? "configured" : "other");
        MobaGeneratedPayloadAccessorManifest.Register(registry, foreign == null ? null : () => foreign);
        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, events, registry, report, configs);
        Assert.Equal(reject, report.Entries.Any(entry => entry.Code == "moba.trigger.plan.payload_field_incompatible"));
        Assert.Contains(report.Entries, entry => entry.Code == "moba.trigger.plan.indirect_payload_field_incompatible");

        var gameplayReport = new MobaRuntimeValidationReport();
        MobaGameplayTriggerValidator.ValidateDatabase(database, events, gameplayReport, configs);
        Assert.Equal(reject, gameplayReport.Entries.Any(entry => entry.Message.Contains("unknown gameplay/battle payload field id=")));
    }

    [Theory]
    [InlineData("buff.apply", true)]
    [InlineData("projectile.hit", true)]
    [InlineData("presentation.play", true)]
    [InlineData("test.external.payload", false)]
    public void Integrity_rejects_fields_for_known_fieldless_subscriptions(string eventName, bool rejected)
    {
        var events = new MobaEventSubscriptionRegistry();
        events.RegisterExact<int>("test.external.payload");
        var id = TriggeringConstants.SpawnAreaId;
        ActionSchemaRegistry.Register<SpawnAreaArgs, IWorldResolver>(SpawnAreaSchema.Instance);
        var action = ActionCallPlan.WithArgs(id, new Dictionary<string, ActionArgValue>
        {
            ["area_id"] = ActionArgValue.Of(NumericValueRefDsl.Payload(987654321), "area_id")
        });
        var plan = new TriggerPlan<object>(0, 0, 990103, actions: new[] { action });
        var database = new TriggerPlanJsonDatabase();
        database.AddRecord(new TriggerPlanJsonDatabase.Record(990103, eventName,
            TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.Global, in plan));
        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, events, new PayloadAccessorRegistry(), report);
        Assert.Equal(rejected, report.Entries.Any(entry => entry.Code == "moba.trigger.plan.payload_field_incompatible"));
        Assert.DoesNotContain(report.Entries, entry => entry.Code == "moba.trigger.plan.event_unregistered");
    }

    [Fact]
    public void Heal_before_integrity_checks_the_payload_of_each_subscription_scope()
    {
        var events = MobaEventSubscriptionRegistry.CreateGeneratedOnly();
        Assert.True(events.TryGetArgsType(HealPipelineEvents.BeforeApply, out var argsType));
        Assert.Equal(typeof(MobaHealRequest), argsType);
        var actionId = TriggeringConstants.AdvanceGameplayCounterId;
        ActionSchemaRegistry.Register<AdvanceGameplayCounterArgs, IWorldResolver>(AdvanceGameplayCounterSchema.Instance);
        var call = ActionCallPlan.WithArgs(actionId, new Dictionary<string, ActionArgValue>
        {
            ["threshold"] = ActionArgValue.Of(NumericValueRefDsl.Payload(MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.RequestedValue)), "threshold")
        });
        var database = new TriggerPlanJsonDatabase();
        AddRule(990106, HealPipelineEvents.BeforeApply, TriggerPlanScope.Global);
        AddRule(990107, HealPipelineEvents.BeforeApply, TriggerPlanScope.OwnerBound);
        AddRule(990108, HealPipelineEvents.AfterApply, TriggerPlanScope.Global);
        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, events, new PayloadAccessorRegistry(), report);
        var diagnostic = Assert.Single(report.Entries, entry => entry.Code == "moba.trigger.plan.payload_field_incompatible");
        Assert.Contains("990106", diagnostic.Path);
        Assert.DoesNotContain(report.Entries, entry => entry.Code == "moba.trigger.plan.event_unregistered");

        void AddRule(int id, string name, TriggerPlanScope scope)
        {
            var plan = new TriggerPlan<object>(0, 0, id, actions: new[] { call });
            database.AddRecord(new TriggerPlanJsonDatabase.Record(id, name, TriggeringIdUtil.GetEventEid(name), scope, in plan));
        }
    }

    [Fact]
    public void Validation_does_not_expose_previous_arguments_when_the_next_action_is_shorter()
    {
        var id = TriggeringConstants.SpawnAreaId;
        ActionSchemaRegistry.Register<SpawnAreaArgs, IWorldResolver>(SpawnAreaSchema.Instance);
        var wide = ActionCallPlan.WithArgs(id, new Dictionary<string, ActionArgValue>
        {
            ["area_id"] = ActionArgValue.OfConst(1, "area_id"),
            ["extra"] = ActionArgValue.Of(NumericValueRefDsl.Payload(987654321), "extra")
        });
        var narrow = ActionCallPlan.WithArgs(id, new Dictionary<string, ActionArgValue>
        {
            ["area_id"] = ActionArgValue.OfConst(2, "area_id")
        });
        var database = new TriggerPlanJsonDatabase();
        var plan = new TriggerPlan<object>(0, 0, 990102, actions: new[] { wide, narrow, new ActionCallPlan(id) });
        var eventName = GameplayTriggerEvents.Started;
        database.AddRecord(new TriggerPlanJsonDatabase.Record(990102, eventName,
            TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.Global, in plan));
        var payloads = new PayloadAccessorRegistry();
        payloads.RegisterIntAccessor(new GameplayLifecyclePayloadAccessor(), GameplayLifecyclePayloadAccessor.SupportsField);
        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, new MobaEventSubscriptionRegistry(), payloads, report);
        Assert.EndsWith(".actions[0].args.extra", Assert.Single(report.Entries,
            entry => entry.Code == "moba.trigger.plan.payload_field_incompatible").Path);
        Assert.Contains(report.Entries, entry => entry.Code == "moba.trigger.plan.action_args_invalid"
            && entry.Path.EndsWith(".actions[2].args"));
    }

    [Theory]
    [InlineData("magnitude_value_1", "MAGNITUDE_CURVE_32")]
    [InlineData("magnitude_base_value", "MAGNITUDE_SECONDARY_CURVE31")]
    public void Integrity_rejects_unknown_magnitude_keys_in_flat_actions_and_effective_tree_leaves(string flatKey, string treeKey)
    {
        ActionSchemaRegistry.Register<GiveDamageArgs, IWorldResolver>(GiveDamageSchema.Instance);
        var database = new TriggerPlanJsonDatabase();
        const string eventName = GameplayTriggerEvents.Started;

        ActionCallPlan MakeAction(string key) => ActionCallPlan.WithArgs(TriggeringConstants.GiveDamageId,
            new Dictionary<string, ActionArgValue>
            {
                [key] = ActionArgValue.OfConst(5, key),
                ["damage_value"] = ActionArgValue.OfConst(13, "damage_value"),
                ["damage_min"] = ActionArgValue.OfConst(-1, "damage_min")
            });

        var flat = new TriggerPlan<object>(0, 0, 990103, actions: new[] { MakeAction(flatKey) });
        var tree = new TriggerPlan<object>(0, 0, 990104, actions: new[] { MakeAction("magnitude_shadowed") });
        database.AddRecord(new TriggerPlanJsonDatabase.Record(990103, eventName,
            TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.Global, in flat));
        database.AddRecord(new TriggerPlanJsonDatabase.Record(990104, eventName,
            TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.Global, in tree,
            new ActionCallTriggerPlanExecutable(MakeAction(treeKey))));

        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, new MobaEventSubscriptionRegistry(), new PayloadAccessorRegistry(), report);
        var errors = report.Entries.Where(entry => entry.Code == "moba.trigger.plan.action_args_invalid").ToArray();
        Assert.Equal(2, errors.Length);
        Assert.Contains(errors, entry => entry.BlocksStartup && entry.Path.EndsWith(".actions[0].args") &&
            entry.Message.Contains($"give_damage has an unknown magnitude parameter '{flatKey}'."));
        Assert.Contains(errors, entry => entry.BlocksStartup && entry.Path.EndsWith(".executionRoot.args") &&
            entry.Message.Contains($"give_damage has an unknown magnitude parameter '{treeKey}'."));
    }

    [Theory]
    [InlineData("[{\"value\":5}]", null)]
    [InlineData("invalid", "Invalid magnitude_terms JSON array.")]
    [InlineData("[]", "magnitude_terms must not be empty.")]
    public void Integrity_validates_source_buff_terms_with_output_after_string_table_resolution(string terms, string? expectedError)
    {
        const int triggerId = 990105;
        const int stringTableId = 990205;
        const string eventName = GameplayTriggerEvents.Started;
        ActionSchemaRegistry.Register<SourceBuffArgs, IWorldResolver>(SourceBuffSchema.Instance);
        var output = new BlackboardWriteTarget(1, 4, BlackboardKeyType.Double, "test");
        var call = ActionCallPlan.WithArgs(SourceBuffSchema.Instance.ActionId, new Dictionary<string, ActionArgValue>
        {
            ["buff_id"] = ActionArgValue.OfConst(7, "buff_id"),
            ["magnitude_terms"] = ActionArgValue.OfConst(stringTableId, "magnitude_terms"),
            ["magnitude_result"] = ActionArgValue.OfBlackboardTarget(output, "magnitude_result")
        });
        var plan = new TriggerPlan<object>(0, 0, triggerId, actions: new[] { call });
        var database = new TriggerPlanJsonDatabase();
        database.AddString(stringTableId, terms);
        database.AddRecord(new TriggerPlanJsonDatabase.Record(triggerId, eventName,
            TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.Global, in plan,
            new ActionCallTriggerPlanExecutable(call)));

        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, new MobaEventSubscriptionRegistry(), new PayloadAccessorRegistry(), report);
        var issues = report.Entries.Where(entry => entry.Code == "moba.trigger.plan.action_args_invalid");
        if (expectedError == null)
        {
            Assert.Empty(issues);
            return;
        }

        var issue = Assert.Single(issues);
        Assert.True(issue.BlocksStartup);
        Assert.EndsWith(".executionRoot.args", issue.Path);
        Assert.Contains(expectedError, issue.Message);
    }

    [Fact]
    public void Integrity_checks_both_tree_branches_and_ignores_shadowed_flat_actions()
    {
        const int triggerId = 990101;
        var eventName = GameplayTriggerEvents.Started;
        var actionId = TriggeringConstants.SpawnAreaId;
        ActionSchemaRegistry.Register<SpawnAreaArgs, IWorldResolver>(SpawnAreaSchema.Instance);
        var missingArgs = new ActionCallPlan(actionId);
        var badPayload = ActionCallPlan.WithArgs(actionId, new Dictionary<string, ActionArgValue>
        {
            ["area_id"] = ActionArgValue.Of(NumericValueRefDsl.Payload(987654321), "area_id"),
        });
        var root = new IfTriggerPlanExecutable(null, new ActionCallTriggerPlanExecutable(missingArgs),
            new SequenceTriggerPlanExecutable(new[] { new ActionCallTriggerPlanExecutable(badPayload) }));
        var plan = new TriggerPlan<object>(0, 0, triggerId, actions: new[] { default(ActionCallPlan) });
        var database = new TriggerPlanJsonDatabase();
        database.AddRecord(new TriggerPlanJsonDatabase.Record(triggerId, eventName,
            TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.Global, in plan, root));

        var payloads = new PayloadAccessorRegistry();
        payloads.RegisterIntAccessor(new GameplayLifecyclePayloadAccessor(), GameplayLifecyclePayloadAccessor.SupportsField);
        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, new MobaEventSubscriptionRegistry(), payloads, report);
        Assert.Contains(report.Entries, entry => entry.Code == "moba.trigger.plan.action_args_invalid"
            && entry.Path.EndsWith(".executionRoot.then.args"));
        Assert.Contains(report.Entries, entry => entry.Code == "moba.trigger.plan.payload_field_incompatible"
            && entry.Path.EndsWith(".executionRoot.else.children[0].args.area_id"));
        Assert.DoesNotContain(report.Entries, entry => entry.Code == "moba.trigger.plan.action_id_missing");
    }

    [Theory]
    [InlineData("execute_trigger", "trigger_id")]
    [InlineData("execute_trigger", "triggerId")]
    [InlineData("resolve_cast_area", "terminal_trigger_id")]
    [InlineData("consume_buff_qualification", "hit_trigger_id")]
    [InlineData("set_gameplay_var", "key_id")]
    [InlineData("set_gameplay_var", "keyid")]
    [InlineData("set_gameplay_var", "id")]
    [InlineData("start_cooldown", "cooldown_ms")]
    [InlineData("start_cooldown", "cooldownms")]
    [InlineData("start_cooldown", "duration_ms")]
    [InlineData("start_cooldown", "durationms")]
    public void Integrity_requires_numeric_action_arguments(string actionName, string field)
    {
        const int triggerId = 990101;
        const int stringTableId = 990201;
        const string eventName = GameplayTriggerEvents.Started;
        var actionId = TriggeringConstants.GetActionId(actionName);
        ActionSchemaRegistry.Register<ExecuteTriggerArgs, IWorldResolver>(ExecuteTriggerSchema.Instance);
        ActionSchemaRegistry.Register<ResolveCastAreaArgs, IWorldResolver>(ResolveCastAreaSchema.Instance);
        ActionSchemaRegistry.Register<ConsumeBuffQualificationArgs, IWorldResolver>(ConsumeBuffQualificationSchema.Instance);
        ActionSchemaRegistry.Register<SetGameplayVarArgs, IWorldResolver>(SetGameplayVarSchema.Instance);
        ActionSchemaRegistry.Register<StartCooldownArgs, IWorldResolver>(StartCooldownSchema.Instance);

        var actions = new[]
        {
            WithField(ActionArgValue.OfConst(triggerId, field)),
            WithField(ActionArgValue.OfConst(0, field)),
            WithField(ActionArgValue.Of(NumericValueRefDsl.Payload(GameplayTriggerEvents.FrameIndexField), field)),
            new ActionCallPlan(actionId),
            WithField(ActionArgValue.OfString("990101", field)),
            WithField(ActionArgValue.OfBool(true, field)),
            WithField(ActionArgValue.OfConst(stringTableId, field)),
        };
        var plan = new TriggerPlan<object>(0, 0, triggerId, actions: actions);
        var database = new TriggerPlanJsonDatabase();
        database.AddString(stringTableId, "990101");
        database.AddRecord(new TriggerPlanJsonDatabase.Record(triggerId, eventName,
            TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.Global, in plan));

        var payloads = new PayloadAccessorRegistry();
        payloads.RegisterIntAccessor(new GameplayLifecyclePayloadAccessor(), GameplayLifecyclePayloadAccessor.SupportsField);
        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, new MobaEventSubscriptionRegistry(), payloads, report);

        Assert.Equal(4, report.ErrorCount);
        Assert.Equal(new[] { 3, 4, 5, 6 }.Select(index => $"trigger.records[0].{triggerId}.plan.actions[{index}].args"),
            report.Entries.Where(entry => entry.Code == "moba.trigger.plan.action_args_invalid" && entry.BlocksStartup)
                .Select(entry => entry.Path));

        ActionCallPlan WithField(ActionArgValue value) =>
            ActionCallPlan.WithArgs(actionId, new Dictionary<string, ActionArgValue> { [field] = value });
    }

    [Fact]
    public void Set_gameplay_var_generated_schema_preserves_defaults()
    {
        var parsed = SetGameplayVarSchema.Instance.ParseArgs(new Dictionary<string, ActionArgValue>
        {
            ["key_id"] = ActionArgValue.OfConst(1001, "key_id"),
        }, default);

        Assert.Equal(1001, parsed.KeyId);
        Assert.Equal(0d, parsed.Value);
        Assert.Equal(0, parsed.ScopePayloadFieldId);
        Assert.Equal(1001, parsed.ResolveKey(17));
    }

    [Theory]
    [InlineData("scope_payload_field_id")]
    [InlineData("scopePayloadFieldId")]
    [InlineData("scope_field_id")]
    [InlineData("field_id")]
    public void Set_gameplay_var_generated_schema_preserves_aliases_and_float_precision(string scopeField)
    {
        const int scopePayloadFieldId = 247416154;
        const double amount = 0.123456789d;
        var parsed = SetGameplayVarSchema.Instance.ParseArgs(new Dictionary<string, ActionArgValue>
        {
            ["id"] = ActionArgValue.OfConst(1001, "id"),
            ["amount"] = ActionArgValue.OfConst(amount, "amount"),
            [scopeField] = ActionArgValue.OfConst(scopePayloadFieldId, scopeField),
        }, default);

        Assert.Equal(1001, parsed.KeyId);
        Assert.Equal((double)(float)amount, parsed.Value);
        Assert.Equal(scopePayloadFieldId, parsed.ScopePayloadFieldId);
    }

    [Theory]
    [InlineData(true, "executionRoot.children[0]")]
    [InlineData(false, "actions[1]")]
    public void Area_timing_diagnostic_points_to_effective_leaf(bool useTree, string expectedLeaf)
    {
        const int triggerId = 990101;
        const int areaId = 990201;
        var action = ActionCallPlan.WithArgs(TriggeringConstants.SpawnAreaId, new Dictionary<string, ActionArgValue>
        {
            ["area_id"] = ActionArgValue.OfConst(areaId, "area_id"),
            ["duration_ms"] = ActionArgValue.OfConst(100, "duration_ms"),
        });
        var root = new SequenceTriggerPlanExecutable(new[] { new ActionCallTriggerPlanExecutable(action) });
        var plan = new TriggerPlan<object>(0, 0, triggerId, actions: new[] { default(ActionCallPlan), action });
        var database = new TriggerPlanJsonDatabase();
        database.AddRecord(new TriggerPlanJsonDatabase.Record(triggerId, "", 0,
            TriggerPlanScope.OwnerBound, in plan, useTree ? root : null));
        var area = new AoeMO(new AoeDTO { Id = areaId, DurationMs = 800, DelayMs = 600, OnDelayTriggerIds = new[] { 990102 } });
        var report = new MobaRuntimeValidationReport();
        MobaBattleConfigReferenceValidator.ValidateSpawnAreaEffectiveTimings(database, id => id == areaId ? area : null, report);

        var error = Assert.Single(report.Entries);
        Assert.Equal("moba.trigger.plan.spawn_area_effective_duration_before_delay", error.Code);
        Assert.Equal($"trigger.{triggerId}.plan.{expectedLeaf}.args.duration_ms", error.Path);
    }

    [Fact]
    public void Candidate_documents_keep_factory_equivalence_and_invalidate_resource_directory_and_session_changes()
    {
        using var input = new FixtureDirectory();
        using var documents = new LocalCandidateTriggerDocumentReuse();
        input.Write(AggregatePath, Plan(1));
        input.Write(RulePath, Plan(7));
        var loader = new ResourceTreeInput(input.Root);
        Check(0);
        Check(1);
        input.Write(RulePath, Plan(8)); Check(0); Check(1);
        input.Write(RuleDirectory + "/new.json", Plan(9)); Check(0); Check(1);
        File.Delete(Path.Combine(input.Root, RulePath)); Check(0); Check(1);
        input.Write(AggregatePath, "{invalid");
        Assert.Throws<InvalidOperationException>(() => LoadMobaFactory(loader, documents));
        Assert.False(documents.HasRetainedVersion);
        input.Write(AggregatePath, Plan(2)); Check(0); Check(1);
        File.Delete(Path.Combine(input.Root, AggregatePath));
        Assert.Throws<InvalidOperationException>(() => LoadMobaFactory(loader, documents));
        Assert.False(documents.HasRetainedVersion);
        input.Write(AggregatePath, Plan(3)); Check(0);
        documents.Dispose();
        Assert.False(documents.HasRetainedVersion);
        Check(0);

        void Check(int hits)
        {
            var expected = LoadMobaFactory(loader);
            var actual = LoadMobaFactory(loader, documents);
            Assert.Equal(expected.ContentRevision, actual.ContentRevision);
            Assert.Equal(expected.Records.Select(Describe), actual.Records.Select(Describe));
            Assert.Equal(hits, documents.Hits);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Candidate_documents_preserve_default_directory_pattern_and_source_order(string? pattern)
    {
        using var input = new FixtureDirectory();
        using var documents = new LocalCandidateTriggerDocumentReuse();
        input.Write(AggregatePath, Plan(1));
        input.Write(RulePath, Plan(7));
        var source = new BaselineFileSystem(new ResourceTreeInput(input.Root));
        var file = TriggerPlanLoadEntry.File("aggregate", AggregatePath);
        var directory = TriggerPlanLoadEntry.Directory("rules", RuleDirectory, pattern!);
        var forward = new MobaTriggerPlanLoadProfile(new[] { file, directory }, true);
        var reverse = new MobaTriggerPlanLoadProfile(new[] { directory, file }, true);
        Check(forward, 0, 7); Check(forward, 1, 7);
        Check(reverse, 0, 1); Check(reverse, 1, 1);

        void Check(MobaTriggerPlanLoadProfile profile, int hits, int priority)
        {
            var expected = MobaTriggerPlanLoader.Load(source, profile, null);
            var actual = documents.Load(source, profile, null);
            Assert.Equal(expected.ContentRevision, actual.ContentRevision);
            Assert.Equal(expected.Records.Select(Describe), actual.Records.Select(Describe));
            Assert.True(actual.TryGetRecordByTriggerId(101, out var record));
            Assert.Equal(priority, record.Plan.Priority);
            Assert.Equal(hits, documents.Hits);
        }
    }

    [Fact]
    public void Candidate_first_file_normalizes_duplicates_without_reusing_runtime_objects()
    {
        using var input = new FixtureDirectory();
        using var documents = new LocalCandidateTriggerDocumentReuse();
        input.Write(AggregatePath, """
            {"FormatVersion":1,"Strings":{"0":"ignored","7":"value"},
             "Blackboards":[{"BoardId":3},{"BoardId":0},{"BoardId":4},{"BoardId":3}],
             "Triggers":[{"TriggerId":12,"Actions":[{"ActionId":1}]},
                         {"TriggerId":11,"Actions":[{"ActionId":2}]},
                         {"TriggerId":12,"Priority":8}]}
            """);
        var source = new BaselineFileSystem(new ResourceTreeInput(input.Root));
        var profile = new MobaTriggerPlanLoadProfile(new[] { TriggerPlanLoadEntry.File("main", AggregatePath) });
        var expected = MobaTriggerPlanLoader.Load(source, profile, null);
        var cold = documents.Load(source, profile, null);
        var hot = documents.Load(source, profile, null);
        Assert.Equal(1, documents.Hits);
        foreach (var actual in new[] { cold, hot })
        {
            Assert.Equal(expected.ContentRevision, actual.ContentRevision);
            Assert.Equal(expected.MutationVersion, actual.MutationVersion);
            Assert.Equal(expected.Records.Select(Describe), actual.Records.Select(Describe));
            Assert.Equal(new[] { 12, 11 }, actual.Records.Select(record => record.TriggerId));
            Assert.True(actual.TryGetRecordByTriggerId(12, out var last));
            Assert.Equal(8, last.Plan.Priority);
            Assert.False(actual.TryGetExecutionRootByTriggerId(12, out _));
            Assert.True(actual.TryGetExecutionRootByTriggerId(11, out _));
            Assert.Equal(new[] { 3, 4 }, actual.Blackboards.Select(board => board.BoardId));
            Assert.True(actual.TryGetString(7, out var value));
            Assert.Equal("value", value);
        }
        Assert.NotSame(cold.Blackboards[0], hot.Blackboards[0]);
        Assert.NotSame(cold.Records[1].ExecutionRoot, hot.Records[1].ExecutionRoot);
        Assert.NotSame(cold.Records[1].Plan.Actions, hot.Records[1].Plan.Actions);
    }

    [Fact]
    public void Candidate_warm_first_file_owns_arguments_execution_roots_and_blackboard_keys()
    {
        using var input = new FixtureDirectory();
        using var documents = new LocalCandidateTriggerDocumentReuse();
        input.Write(AggregatePath, """
            {"FormatVersion":1,"Triggers":[{"TriggerId":1,"Actions":[{"ActionId":2,
             "Args":{"amount":{"Kind":"Const","ConstValue":4}}}]}],
             "Blackboards":[{"BoardId":1,"Scope":"global","Keys":[{"KeyId":2,"Type":"Int","IntValue":4}]}]}
            """);
        var source = new BaselineFileSystem(new ResourceTreeInput(input.Root));
        var profile = new MobaTriggerPlanLoadProfile(new[] { TriggerPlanLoadEntry.File("main", AggregatePath) });
        var cold = documents.Load(source, profile, null);
        var hot = documents.Load(source, profile, null);
        Assert.Equal(1, documents.LastParsedLoad.Hits);
        var record = Assert.Single(hot.Records);
        var executable = GetAction(record);
        record.Plan.Actions[0].Args.Clear();
        Assert.True(executable.Action.Args.ContainsKey("AMOUNT"));
        executable.Action.Args.Clear();
        hot.Blackboards[0].Keys[0].IntValue = 99;
        var next = documents.Load(source, profile, null);
        Assert.Equal(1, documents.LastParsedLoad.Hits);
        foreach (var other in new[] { cold, next })
        {
            Assert.Equal(hot.ContentRevision, other.ContentRevision);
            Assert.Equal(4, other.Blackboards[0].Keys[0].IntValue);
            var row = Assert.Single(other.Records);
            Assert.True(row.Plan.Actions[0].Args.ContainsKey("amount"));
            Assert.True(GetAction(row).Action.Args.ContainsKey("amount"));
        }

        static ActionCallTriggerPlanExecutable GetAction(TriggerPlanJsonDatabase.Record row)
        {
            var sequence = Assert.IsType<SequenceTriggerPlanExecutable>(row.ExecutionRoot);
            return Assert.IsType<ActionCallTriggerPlanExecutable>(Assert.Single(sequence.Children));
        }
    }

    [Fact]
    public void Published_first_file_matches_separate_merge_on_the_same_warm_document()
    {
        var resources = Path.Combine(FindRepositoryRoot(), "Unity", "Packages", "com.abilitykit.demo.moba.view.runtime", "Resources");
        var source = new BaselineFileSystem(new ResourceTreeInput(resources));
        var raw = new TriggerPlanJsonDatabase();
        raw.Load(source, AggregatePath, null, out var document);
        Assert.NotNull(document);
        var expected = new TriggerPlanJsonDatabase();
        expected.MergeFrom(raw);
        var expectedRows = expected.Records.Select(Describe).ToArray();
        var samples = new List<(bool FirstMerge, double Milliseconds, long Bytes)>();
        for (var round = 0; round < 13; round++)
        {
            Measure(round % 2 == 0, round != 0);
            Measure(round % 2 != 0, round != 0);
        }
        foreach (var group in samples.GroupBy(sample => sample.FirstMerge))
        {
            var times = group.Select(sample => sample.Milliseconds).Order().ToArray();
            var bytes = group.Select(sample => sample.Bytes).Order().ToArray();
            output.WriteLine("first merge={0}, samples={1}, median={2:F3} ms, {3} bytes", group.Key, times.Length,
                (times[5] + times[6]) / 2, (bytes[5] + bytes[6]) / 2);
        }

        void Measure(bool firstMerge, bool measured)
        {
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var target = new TriggerPlanJsonDatabase();
            TriggerPlanJsonDatabase.RuntimeDocument validated;
            var loaded = firstMerge ? target : new TriggerPlanJsonDatabase();
            if (firstMerge) loaded.LoadFirstMergedDocument(source, AggregatePath, document, out validated);
            else
            {
                loaded.Load(source, AggregatePath, document, out validated);
                target.MergeFrom(loaded);
            }
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (measured) samples.Add((firstMerge, elapsed, bytes));
            Assert.Same(document, validated);
            Assert.True(loaded.LastDocumentLoadTiming?.TemplateHit);
            Assert.Equal(expected.ContentRevision, target.ContentRevision);
            Assert.Equal(expected.MutationVersion, target.MutationVersion);
            Assert.Equal(expectedRows, target.Records.Select(Describe));
        }
    }

    private sealed class BaselineFileSystem(ResourceTreeInput input) : IFileSystemTextLoader
    {
        public bool TryLoad(string id, out string text) => input.TryLoadText(id, out text);
        public IEnumerable<string> GetFiles(string directory, string pattern) => input.GetTextAssetPaths(directory, pattern);
    }

    [Fact]
    public void Candidate_documents_drop_retained_version_for_custom_json_settings()
    {
        using var input = new FixtureDirectory();
        using var documents = new LocalCandidateTriggerDocumentReuse();
        input.Write(AggregatePath, Plan(1));
        var loader = new ResourceTreeInput(input.Root);
        LoadMobaFactory(loader, documents);
        LoadMobaFactory(loader, documents);
        Assert.Equal(1, documents.Hits);
        var original = JsonConvert.DefaultSettings;
        try
        {
            JsonConvert.DefaultSettings = () => new JsonSerializerSettings();
            var expected = LoadMobaFactory(loader);
            var actual = LoadMobaFactory(loader, documents);
            Assert.Equal(expected.ContentRevision, actual.ContentRevision);
            Assert.Equal(expected.Records.Select(Describe), actual.Records.Select(Describe));
            Assert.False(documents.HasRetainedVersion);
            Assert.Equal(0, documents.Hits);
        }
        finally { JsonConvert.DefaultSettings = original; }
        LoadMobaFactory(loader, documents);
        Assert.Equal(0, documents.Hits);
        LoadMobaFactory(loader, documents);
        Assert.Equal(1, documents.Hits);
    }

    [Theory]
    [InlineData(1, 8388608)]
    [InlineData(256, 1)]
    public void Candidate_documents_release_version_when_capacity_is_exceeded(int entries, int bytes)
    {
        using var input = new FixtureDirectory();
        input.Write(AggregatePath, Plan(1));
        using var documents = new LocalCandidateTriggerDocumentReuse(entries, bytes);
        var loader = new ResourceTreeInput(input.Root);
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(LoadMobaFactory(loader).ContentRevision, LoadMobaFactory(loader, documents).ContentRevision);
            Assert.False(documents.HasRetainedVersion);
            Assert.Equal(0, documents.Hits);
        }
    }

    [Fact]
    public void Candidate_document_budget_includes_private_parsed_values()
    {
        using var input = new FixtureDirectory();
        input.Write(AggregatePath, Plan(1));
        var loader = new ResourceTreeInput(input.Root);
        using var full = new LocalCandidateTriggerDocumentReuse();
        var expected = LoadMobaFactory(loader, full);
        var retained = full.RetainedPayloadBytes;
        Assert.True(retained > 0);
        LoadMobaFactory(loader, full);
        Assert.Equal(1, full.LastParsedLoad.Hits);
        using var limited = new LocalCandidateTriggerDocumentReuse(256, checked((int)retained - 1));
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(expected.ContentRevision, LoadMobaFactory(loader, limited).ContentRevision);
            Assert.False(limited.HasRetainedVersion);
            Assert.Equal(0, limited.RetainedPayloadBytes);
            Assert.Equal(0, limited.Hits);
            Assert.Equal(0, limited.LastParsedLoad.Hits);
        }
    }

    [Fact]
    public void Required_aggregate_is_missing_even_when_rules_exist()
    {
        using var input = new FixtureDirectory();
        input.Write(RulePath, Plan(7));
        input.Write("ability/ability_trigger_plans_source.json", Plan(9));

        var factoryError = Assert.Throws<InvalidOperationException>(() =>
            LoadMobaFactory(new ResourceTreeInput(input.Root)));
        Assert.Contains(AggregatePath, factoryError.Message);

        input.Write("luban/" + RulePath, Plan(7));
        input.Write("luban/ability/ability_trigger_plans_source.json", Plan(9));
        var consoleError = Assert.ThrowsAny<Exception>(() => LoadConsole(input.Root));
        Assert.Contains("luban/" + AggregatePath, consoleError.ToString());
    }

    [Fact]
    public void Default_hosts_and_candidate_only_consume_aggregate_and_rules()
    {
        using var input = new FixtureDirectory();
        const string sharedRule = """
            {"id":101,"priority":7,"event":"","conditions":[],"actions":[]}
            """;
        const string legacyRule = """
            {"id":101,"priority":9,"event":"","conditions":[],"actions":[]}
            """;
        foreach (var prefix in new[] { "", "luban/" })
        {
            input.Write(prefix + AggregatePath, Plan(1));
            input.Write(prefix + RulePath, sharedRule);
            input.Write(prefix + "ability/ability_triggers.json", Plan(9));
            input.Write(prefix + "ability/ability_trigger_plans_source.json", legacyRule);
            input.Write(prefix + "ability/triggers/skills/trigger_101.json", legacyRule);
            input.Write(prefix + "ability/trigger_source_manifest.json", """
                {"entries":[{"trigger_id":101,"category":"skills"}]}
                """);
            input.Write(prefix + "ability/trigger_manifest.json", """
                {"entries":[{"trigger_id":101,"path":"skills/trigger_101.json","category":"skills"}]}
                """);
        }
        var loader = new ResourceTreeInput(input.Root);
        using var documents = new LocalCandidateTriggerDocumentReuse();

        foreach (var database in new[] { LoadMobaFactory(loader), LoadConsole(input.Root),
            LoadMobaFactory(loader, documents), LoadMobaFactory(loader, documents) })
        {
            var record = Assert.Single(database.Records);
            Assert.Equal(101, record.TriggerId);
            Assert.Equal(7, record.Plan.Priority);
        }

        input.Write("ability/triggers/skills/trigger_101.json", Plan(10));
        Assert.Equal(7, Assert.Single(LoadMobaFactory(loader, documents).Records).Plan.Priority);
        Assert.Equal(1, documents.Hits);
    }

    [Theory]
    [InlineData("unsupported")]
    [InlineData("missing")]
    [InlineData("empty")]
    public void Default_moba_factory_keeps_aggregate_when_enumeration_has_no_results(string mode)
    {
        using var input = new FixtureDirectory();
        input.Write(AggregatePath, Plan(1));
        if (mode == "empty") input.CreateDirectory(RuleDirectory);
        if (mode == "unsupported") input.Write(RulePath, Plan(7));

        var loader = mode == "unsupported" ? new FileInput(input.Root) : new ResourceTreeInput(input.Root);
        var record = Assert.Single(LoadMobaFactory(loader).Records);

        Assert.Equal(101, record.TriggerId);
        Assert.Equal(1, record.Plan.Priority);
    }

    [Fact]
    public void Console_uses_explicit_aggregate_path_and_keeps_its_rule_directory()
    {
        using var input = new FixtureDirectory();
        const string customPath = "custom/trigger_plans.json";
        input.Write(customPath, """
            {"FormatVersion":1,"Triggers":[{"TriggerId":101,"Priority":1},{"TriggerId":202,"Priority":2}]}
            """);
        input.Write("luban/" + RulePath, Plan(7));

        var records = LoadConsole(input.Root, customPath).Records;

        Assert.Equal(2, records.Count);
        Assert.Equal(7, Assert.Single(records, record => record.TriggerId == 101).Plan.Priority);
        Assert.Equal(2, Assert.Single(records, record => record.TriggerId == 202).Plan.Priority);
    }

    [Fact]
    public void Same_invalid_rule_aborts_default_moba_factory_but_console_keeps_valid_override()
    {
        using var input = new FixtureDirectory();
        const string invalidPath = RuleDirectory + "/broken.json";
        foreach (var prefix in new[] { "", "luban/" })
        {
            input.Write(prefix + AggregatePath, Plan(1));
            input.Write(prefix + RulePath, Plan(7));
            input.Write(prefix + invalidPath, "{ not json");
        }

        var strictError = Assert.Throws<InvalidOperationException>(() =>
            LoadMobaFactory(new ResourceTreeInput(input.Root)));
        Assert.Contains(invalidPath, strictError.Message);

        var console = LoadConsole(input.Root);
        Assert.Equal(7, Assert.Single(console.Records).Plan.Priority);
    }

    [Fact]
    public void Override_is_applied_before_integrity_validation_on_both_host_paths()
    {
        using var input = new FixtureDirectory();
        foreach (var prefix in new[] { "", "luban/" })
        {
            input.Write(prefix + AggregatePath, Plan(1));
            input.Write(prefix + RulePath, Plan(7, "load-baseline.unregistered"));
        }

        foreach (var database in new[] { LoadMobaFactory(new ResourceTreeInput(input.Root)), LoadConsole(input.Root) })
        {
            var record = Assert.Single(database.Records);
            Assert.Equal(7, record.Plan.Priority);
            var diagnostics = ValidateIntegrity(database);
            Assert.Equal(1, diagnostics.ErrorCount);
            Assert.Equal(1, diagnostics.WarningCount);
            var error = Assert.Single(diagnostics.Entries, entry => entry.Code == "moba.trigger.plan.event_unregistered");
            Assert.Equal(101L, error.BusinessNumericId);
            Assert.True(error.BlocksStartup);
            Assert.Contains(diagnostics.Entries, entry => entry.Code == "moba.trigger.plan.no_actions" && !entry.BlocksStartup);
        }
    }

    [Fact]
    public void Published_resource_tree_and_console_use_equal_inputs_and_effective_records()
    {
        var root = FindRepositoryRoot();
        var unityResources = Path.Combine(root, "Unity", "Packages", "com.abilitykit.demo.moba.view.runtime", "Resources");
        var consoleConfigs = Path.Combine(root, "src", "AbilityKit.Demo.Moba.Console", "Configs");
        var resourceInput = new ResourceTreeInput(unityResources);
        var consoleInput = new ResourceTreeInput(Path.Combine(consoleConfigs, "luban"));
        var resourcePaths = SourcePaths(resourceInput);
        var consolePaths = SourcePaths(consoleInput);
        Assert.Equal(resourcePaths, consolePaths);

        var sourcesById = new Dictionary<int, List<string>>();
        foreach (var path in resourcePaths)
        {
            Assert.True(resourceInput.TryLoadText(path, out var resourceJson), path);
            Assert.True(consoleInput.TryLoadText(path, out var consoleJson), path);
            var resourceDocument = JToken.Parse(resourceJson);
            Assert.True(JToken.DeepEquals(resourceDocument, JToken.Parse(consoleJson)), $"Published source differs: {path}");
            if (path == AggregatePath)
            {
                var aggregate = Assert.IsType<JObject>(resourceDocument);
                Assert.NotNull(aggregate["FormatVersion"]);
                Assert.IsType<JArray>(aggregate["Triggers"]);
            }
            else
            {
                var document = Assert.IsAssignableFrom<JContainer>(resourceDocument);
                var legacyNodes = document.DescendantsAndSelf().OfType<JObject>().Where(node =>
                    node["type"] is JValue { Type: JTokenType.String } type && type.Value<string>() is
                        "health_percent" or "has_buff" or "owner_matches_payload_source" or
                        "owner_matches_payload_target" or "target_is_flying_projectile").ToArray();
                Assert.True(legacyNodes.Length == 0, $"Rule {path} uses a legacy MOBA-specific Source condition; compile it with project authoring instead.");
            }

            var sourceDatabase = new TriggerPlanJsonDatabase();
            sourceDatabase.LoadFromJson(resourceJson, path);
            foreach (var record in sourceDatabase.Records)
            {
                if (!sourcesById.TryGetValue(record.TriggerId, out var sources))
                    sourcesById.Add(record.TriggerId, sources = new List<string>());
                sources.Add(path);
            }
        }

        var resourceDb = LoadMobaFactory(resourceInput);
        var consoleDb = LoadConsole(consoleConfigs);
        foreach (var defaultRuleId in new[] { 900101011, 900101012 })
            Assert.Equal(new[] { AggregatePath }, sourcesById[defaultRuleId]);
        var expectedIds = sourcesById.Keys.OrderBy(id => id).ToArray();
        Assert.Equal(expectedIds, resourceDb.Records.Select(record => record.TriggerId).OrderBy(id => id));
        Assert.Equal(expectedIds, consoleDb.Records.Select(record => record.TriggerId).OrderBy(id => id));
        foreach (var id in expectedIds)
        {
            Assert.True(resourceDb.TryGetRecordByTriggerId(id, out var resourceRecord));
            Assert.True(consoleDb.TryGetRecordByTriggerId(id, out var consoleRecord));
            var origins = string.Join(", ", sourcesById[id]);
            Assert.True(Describe(resourceRecord) == Describe(consoleRecord),
                $"Trigger {id} differs ({origins}): resources={Describe(resourceRecord)}, console={Describe(consoleRecord)}");
            output.WriteLine("Trigger {0}: sources=[{1}], effective={2}", id, origins, Describe(resourceRecord));
        }
    }

    private static string Describe(TriggerPlanJsonDatabase.Record record) =>
        $"{record.Scope}:{record.EventName}:{record.EventId}:phase={record.Plan.Phase}:priority={record.Plan.Priority}:" +
        $"root={record.ExecutionRoot?.GetType().Name}:actions={string.Join(",", record.Plan.Actions.Select(action => action.Id.Value))}";

    private static string Plan(int priority, string eventName = "") =>
        $$"""{"FormatVersion":1,"Triggers":[{"TriggerId":101,"Priority":{{priority}},"EventName":"{{eventName}}"}]}""";

    private static MobaRuntimeValidationReport ValidateIntegrity(TriggerPlanJsonDatabase database)
    {
        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, new MobaEventSubscriptionRegistry(), new PayloadAccessorRegistry(), report);
        return report;
    }

    private static TriggerPlanJsonDatabase LoadMobaFactory(ITextAssetLoader loader, LocalCandidateTriggerDocumentReuse? documents = null)
    {
        var builder = new WorldContainerBuilder();
        var blackboards = new DictionaryBlackboardResolver();
        builder.RegisterInstance(loader);
        builder.RegisterInstance(MobaTriggerPlanLoadProfile.Default);
        builder.RegisterInstance<IBlackboardResolver>(blackboards);
        builder.RegisterInstance<IOwnerBlackboardStore>(new OwnerBlackboardStore(blackboards));
        RegisterCueService(builder);
        using var scope = builder.Build().CreateScope();
        return (documents == null ? new MobaTriggerPlanDatabaseFactory() : new MobaTriggerPlanDatabaseFactory(documents)).Create(scope);
    }

    private static TriggerPlanJsonDatabase LoadConsole(string root, string aggregatePath = "luban/" + AggregatePath)
    {
        var builder = new WorldContainerBuilder();
        new ConsoleConfigModule(triggerPlansPath: aggregatePath).Configure(builder);
        builder.Register<ITextAssetLoader>(WorldLifetime.Singleton, _ => new ConsoleTextAssetLoader(root));
        RegisterCueService(builder);
        using var scope = builder.Build().CreateScope();
        return scope.Resolve<TriggerPlanJsonDatabase>();
    }

    private static void RegisterCueService(WorldContainerBuilder builder) =>
        builder.RegisterInstance(new MobaPresentationCueSnapshotService(new MobaLogicWorldRunGateService()));

    private static string[] SourcePaths(ResourceTreeInput input) =>
        new[] { AggregatePath }.Concat(input.GetTextAssetPaths(RuleDirectory, "**/*.json").OrderBy(path => path, StringComparer.Ordinal)).ToArray();

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Unity", "Packages"))) return dir.FullName;
        }
        throw new DirectoryNotFoundException("Cannot locate AbilityKit repository root for published trigger loading test.");
    }

    private class FileInput(string root) : ITextAssetLoader
    {
        protected string Root { get; } = root;

        public bool TryLoadText(string path, out string text)
        {
            var file = Path.Combine(Root, path);
            text = File.Exists(file) ? File.ReadAllText(file) : null!;
            return !string.IsNullOrEmpty(text);
        }

        public bool TryLoadBytes(string path, out byte[] bytes) => throw new NotSupportedException();
    }

    private sealed class ResourceTreeInput(string root) : FileInput(root), ITextAssetDirectoryLoader
    {
        public IEnumerable<string> GetTextAssetPaths(string directory, string pattern)
        {
            var fullPath = Path.Combine(Root, directory);
            var searchPattern = pattern.Replace("**/", "");
            return Directory.Exists(fullPath)
                ? Directory.EnumerateFiles(fullPath, searchPattern, SearchOption.AllDirectories)
                    .Select(file => Path.GetRelativePath(Root, file).Replace('\\', '/'))
                : Array.Empty<string>();
        }
    }

    private sealed class FixtureDirectory : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("abilitykit-trigger-load-").FullName;

        public void CreateDirectory(string relativePath) => Directory.CreateDirectory(Path.Combine(Root, relativePath));

        public void Write(string relativePath, string content)
        {
            CreateDirectory(Path.GetDirectoryName(relativePath)!);
            File.WriteAllText(Path.Combine(Root, relativePath), content);
        }

        public void Dispose()
        {
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)) File.Delete(file);
            foreach (var directory in Directory.GetDirectories(Root, "*", SearchOption.AllDirectories).OrderByDescending(path => path.Length))
                Directory.Delete(directory);
            Directory.Delete(Root);
        }
    }
}

[CollectionDefinition("Moba trigger loading settings", DisableParallelization = true)]
public sealed class MobaTriggerLoadingSettingsCollection;
