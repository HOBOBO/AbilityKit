using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Events.Summon;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Combat.Magnitude;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Modifiers;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Payload;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Config;

public sealed class MobaEffectMagnitudeSchemaReaderTests
{
    [Theory]
    [InlineData("id_1")]
    [InlineData("field_id")]
    [InlineData("limit")]
    public void Generated_counter_actions_preserve_grouped_presence_only_validation(string missingKey)
    {
        var damage = GameplayCounterDamageSchema.Instance;
        var consume = ConsumeGameplayCounterSchema.Instance;
        var validateDamage = MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(damage.ConfigActionName);
        var validateConsume = MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(consume.ConfigActionName);
        var args = new Dictionary<string, ActionArgValue>
        {
            ["id_1"] = ActionArgValue.OfString("invalid", "id_1"),
            ["field_id"] = ActionArgValue.OfString("invalid", "field_id"),
            ["limit"] = ActionArgValue.OfString("invalid", "limit"),
        };
        Assert.True(damage.TryValidateArgs(args.ToArray(), out var error), error);
        Assert.True(consume.TryValidateArgs(args.ToArray(), out error), error);
        Assert.Null(validateDamage(args.Keys));
        Assert.Null(validateConsume(args.Keys));

        args.Remove(missingKey);
        Assert.False(damage.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("adjust_damage_from_gameplay_counter requires key_id, scope_payload_field_id and threshold.", error);
        Assert.Equal(error, validateDamage(args.Keys));
        Assert.False(consume.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("consume_gameplay_counter requires key_id, scope_payload_field_id and threshold.", error);
        Assert.Equal(error, validateConsume(args.Keys));
    }

    [Theory]
    [InlineData("RUNTIMEAREAID_1", true)]
    [InlineData("AOEID1", true)]
    [InlineData("SOURCEACTORID", true)]
    [InlineData("target_actor_id", false)]
    [InlineData("RUNTIMEAREAID_", false)]
    public void Remove_area_requires_any_identity_alias(string key, bool valid)
        => VerifyIdentityPresence(RemoveAreaSchema.Instance, key, valid, "remove_area requires area_id, template_id, or owner_actor_id.");

    [Theory]
    [InlineData("SHIELDINSTANCEID2", true)]
    [InlineData("ID_1", true)]
    [InlineData("source_actor_id", false)]
    public void Remove_shield_requires_any_identity_alias(string key, bool valid)
        => VerifyIdentityPresence(RemoveShieldSchema.Instance, key, valid, "remove_shield requires instance_id or shield_id.");

    [Fact]
    public void Area_actions_share_required_identity_with_their_own_action_name()
    {
        VerifyAreaIdentity(SpawnAreaSchema.Instance);
        VerifyAreaIdentity(SpawnAreaBatchSchema.Instance);
        VerifyAreaIdentity(SpawnAreaPatternSchema.Instance);
    }

    private static void VerifyAreaIdentity<TArgs>(MobaPlanActionSchemaBase<TArgs> schema)
    {
        var missing = $"{schema.ConfigActionName} is missing required parameter 'area_id'";
        VerifyIdentityPresence(schema, "AOEID_1", true, missing);
        VerifyIdentityPresence(schema, "pattern_edge_length", false, missing);
    }

    private static void VerifyIdentityPresence<TArgs>(MobaPlanActionSchemaBase<TArgs> schema, string key, bool valid, string missing)
    {
        var args = new[] { new KeyValuePair<string, ActionArgValue>(key, ActionArgValue.OfConst(0, key)) };
        Assert.Equal(valid, schema.TryValidateArgs(args, out var error));
        Assert.Equal(valid ? null : missing, error);
        Assert.Equal(error, MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(schema.ConfigActionName)(new[] { key }));
    }

    [Fact]
    public void Generated_counter_actions_preserve_defaults_aliases_and_float_precision()
    {
        var args = new Dictionary<string, ActionArgValue>();
        var damage = GameplayCounterDamageSchema.Instance.ParseArgs(args, default);
        var consume = ConsumeGameplayCounterSchema.Instance.ParseArgs(args, default);
        Assert.Equal((1d, 1d, DamageReasonKind.None, DamageNumberSlot.BaseDamage, CombatNumberModifierOp.Mul),
            (damage.Threshold, damage.Value, damage.ReasonKind, damage.NumberSlot, damage.Op));
        Assert.Equal((1d, 0d, DamageReasonKind.BasicAttack, 0, false),
            (consume.Threshold, consume.ResetValue, consume.ReasonKind, consume.TriggerId, consume.PerSkillCast));

        args["id"] = ActionArgValue.OfConst(7, "id");
        args["field_id"] = ActionArgValue.OfConst(19, "field_id");
        args["limit"] = ActionArgValue.OfConst(0.123456789, "limit");
        args["modifier_value"] = ActionArgValue.OfConst(1.123456789, "modifier_value");
        args["reset"] = ActionArgValue.OfConst(0.987654321, "reset");
        args["on_consume_trigger_id"] = ActionArgValue.OfConst(702, "on_consume_trigger_id");
        args["cast_scoped"] = ActionArgValue.OfConst(1, "cast_scoped");
        args["modifier_op"] = ActionArgValue.OfConst(99, "modifier_op");
        damage = GameplayCounterDamageSchema.Instance.ParseArgs(args, default);
        consume = ConsumeGameplayCounterSchema.Instance.ParseArgs(args, default);
        Assert.Equal((7, 19, (double)0.123456789f, (double)1.123456789f, (CombatNumberModifierOp)99),
            (damage.KeyId, damage.ScopePayloadFieldId, damage.Threshold, damage.Value, damage.Op));
        Assert.Equal((7, 19, (double)0.123456789f, (double)0.987654321f, 702, true),
            (consume.KeyId, consume.ScopePayloadFieldId, consume.Threshold, consume.ResetValue, consume.TriggerId, consume.PerSkillCast));
        Assert.True(GameplayCounterDamageSchema.Instance.TryValidateArgs(args.ToArray(), out var error), error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("SKILL_ID")]
    [InlineData("skill_id_1")]
    [InlineData("skillid")]
    public void Generated_start_auxiliary_skill_requires_the_exact_key(string key)
    {
        var schema = StartAuxiliarySkillSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>();
        if (key != null) args[key] = ActionArgValue.OfConst(701, key);

        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal("skill_id is required.", error);
    }

    [Fact]
    public void Generated_start_auxiliary_skill_preserves_integer_reading_and_presence_only_validation()
    {
        var schema = StartAuxiliarySkillSchema.Instance;
        Assert.Equal("start_auxiliary_skill", schema.ConfigActionName);
        var args = new Dictionary<string, ActionArgValue>
        {
            ["skill_id"] = ActionArgValue.OfString("invalid", "skill_id")
        };
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        Assert.Equal(0, schema.ParseArgs(args, default).SkillId);

        args["skill_id"] = ActionArgValue.OfConst(701, "skill_id");
        Assert.Equal(701, schema.ParseArgs(args, default).SkillId);
    }

    [Theory]
    [InlineData("skill_id", true)]
    [InlineData("SKILL_ID", false)]
    [InlineData("skill_id_1", false)]
    [InlineData("skill_id1", false)]
    [InlineData("skillid", false)]
    [InlineData(null, false)]
    public void Auxiliary_skill_required_presence_matches_the_ordinal_key_only(string? key, bool valid)
    {
        var schema = StartAuxiliarySkillSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>(StringComparer.OrdinalIgnoreCase);
        if (key != null) args[key] = ActionArgValue.OfConst(0, key);

        Assert.Equal(valid, schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal(valid ? null : "skill_id is required.", error);
        Assert.Equal(error, MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(schema.ConfigActionName)(args.Keys));
    }

    [Fact]
    public void Generated_skill_param_modifier_validates_presence_in_original_order()
    {
        var schema = AddSkillParamModifierSchema.Instance;
        Assert.Equal("add_skill_param_modifier", schema.ConfigActionName);
        var args = new Dictionary<string, ActionArgValue>();
        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal("add_skill_param_modifier is missing required parameter 'parameter_id'", error);

        args["param_id"] = ActionArgValue.OfString("invalid", "param_id");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("add_skill_param_modifier is missing required parameter 'value'", error);

        args["amount"] = ActionArgValue.OfString("invalid", "amount");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("add_skill_param_modifier is missing required parameter 'source_id'", error);

        args["source"] = ActionArgValue.OfString("invalid", "source");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        var parsed = schema.ParseArgs(args, default);
        Assert.Equal(0, parsed.ParameterId);
        Assert.Equal(0f, parsed.Value);
        Assert.Equal(0, parsed.SourceId);
        Assert.Equal(ModifierOp.Add, parsed.Operation);
        Assert.Equal(10, parsed.Priority);
    }

    [Theory]
    [InlineData("operation", ModifierOp.Mul)]
    [InlineData("op", ModifierOp.Custom)]
    [InlineData("op", (ModifierOp)101)]
    public void Generated_skill_param_modifier_preserves_aliases_enum_and_target_payload(string operationKey, ModifierOp operation)
    {
        var schema = AddSkillParamModifierSchema.Instance;
        var payloads = new PayloadAccessorRegistry();
        payloads.RegisterDoubleAccessor<SkillCastContext>(new SkillCastContextPayloadAccessor());
        var ctx = new ExecCtx<IWorldResolver>(null, null, null, null, null, payloads, null, null, null, default, default);
        var parseContext = new TriggerActionParseContext(new SkillCastContext { TargetActorId = 42 });
        var args = new Dictionary<string, ActionArgValue>
        {
            ["parameter"] = ActionArgValue.OfConst(3, "parameter"),
            ["amount"] = ActionArgValue.OfConst(1.25, "amount"),
            ["source"] = ActionArgValue.OfConst(7, "source"),
            [operationKey] = ActionArgValue.OfConst((int)operation, operationKey),
            ["priority"] = ActionArgValue.OfConst(20, "priority"),
            ["target_payload_field_id"] = ActionArgValue.OfConst(SkillRulePayloadFields.FieldId(SkillRulePayloadFields.TargetActorId), "target_payload_field_id")
        };
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        var parsed = schema.ParseArgs(args, ctx, in parseContext);
        Assert.Equal(3, parsed.ParameterId);
        Assert.Equal(1.25f, parsed.Value);
        Assert.Equal(7, parsed.SourceId);
        Assert.Equal(operation, parsed.Operation);
        Assert.Equal(20, parsed.Priority);
        Assert.Equal(42, parsed.TargetRequest.TargetPayloadActorId);
        Assert.Equal(MobaActionTargetSourceCode.ExplicitActor, parsed.TargetRequest.SourceCode);
        Assert.Equal(0, schema.ParseArgs(args, ctx).TargetRequest.TargetPayloadActorId);
    }

    [Fact]
    public void Generated_remove_projectile_is_parameterless_and_keeps_action_identity()
    {
        var schema = RemoveProjectileSchema.Instance;
        Assert.Equal("remove_projectile", schema.ConfigActionName);
        Assert.True(schema.TryValidateArgs(Array.Empty<KeyValuePair<string, ActionArgValue>>(), out var error), error);
        var ignored = new Dictionary<string, ActionArgValue>
        {
            ["target_actor_id"] = ActionArgValue.OfString("unused", "target_actor_id")
        };
        Assert.True(schema.TryValidateArgs(ignored.ToArray(), out error), error);
        Assert.Equal(default(RemoveProjectileArgs), schema.ParseArgs(ignored, default));
    }

    [Fact]
    public void Generated_damage_structure_from_minion_rejects_extra_args_without_changing_action_identity()
    {
        const string actionName = "damage_structure_from_minion";
        var schema = DamageStructureFromMinionSchema.Instance;
        Assert.Equal(actionName, schema.ConfigActionName);
        Assert.Equal(TriggeringConstants.GetActionId(actionName), schema.ActionId);

        var args = new Dictionary<string, ActionArgValue>();
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Null(error);
        Assert.Equal(default(DamageStructureFromMinionArgs), schema.ParseArgs(args, default));

        args["damage"] = ActionArgValue.OfConst(5, "damage");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Null(error);
        Assert.Equal(default(DamageStructureFromMinionArgs), schema.ParseArgs(args, default));
    }

    [Fact]
    public void Generated_remove_projectile_preserves_permissive_parameterless_contract()
    {
        var schema = RemoveProjectileSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>();
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Null(error);
        args["unused"] = ActionArgValue.OfConst(5, "unused");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Null(error);
        Assert.Equal(default(RemoveProjectileArgs), schema.ParseArgs(args, default));
    }

    [Fact]
    public void Generated_cancel_skill_preserves_defaults_aliases_and_target_context_policy()
    {
        var schema = CancelSkillSchema.Instance;
        Assert.Equal("cancel_skill", schema.ConfigActionName);
        var args = new Dictionary<string, ActionArgValue>();
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        var defaults = schema.ParseArgs(args, default);
        Assert.Equal(CancelSkillMode.Auto, defaults.Mode);
        Assert.Equal(0, defaults.SkillId);
        Assert.Equal(0, defaults.SkillSlot);
        Assert.True(defaults.RemoveAll);
        Assert.Equal(MobaActionTargetSourceCode.ContextTarget, defaults.TargetRequest.SourceCode);

        var payloads = new PayloadAccessorRegistry();
        payloads.RegisterDoubleAccessor<SkillCastContext>(new SkillCastContextPayloadAccessor());
        var ctx = new ExecCtx<IWorldResolver>(null, null, null, null, null, payloads, null, null, null, default, default);
        var parseContext = new TriggerActionParseContext(new SkillCastContext { TargetActorId = 42 });
        args["cancel_mode"] = ActionArgValue.OfConst(99, "cancel_mode");
        args["id"] = ActionArgValue.OfConst(702, "id");
        args["slot"] = ActionArgValue.OfConst(2, "slot");
        args["all"] = ActionArgValue.OfConst(0, "all");
        args["target_payload_field_id"] = ActionArgValue.OfConst(SkillRulePayloadFields.FieldId(SkillRulePayloadFields.TargetActorId), "target_payload_field_id");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        var parsed = schema.ParseArgs(args, ctx, in parseContext);
        Assert.Equal((CancelSkillMode)99, parsed.Mode);
        Assert.Equal(702, parsed.SkillId);
        Assert.Equal(2, parsed.SkillSlot);
        Assert.False(parsed.RemoveAll);
        Assert.Equal(0, parsed.TargetRequest.TargetPayloadActorId);
        Assert.Equal(MobaActionTargetSourceCode.ContextTarget, parsed.TargetRequest.SourceCode);

        args["target_actor_id"] = ActionArgValue.OfConst(17, "target_actor_id");
        parsed = schema.ParseArgs(args, ctx, in parseContext);
        Assert.Equal(17, parsed.TargetRequest.TargetActorId);
        Assert.Equal(MobaActionTargetSourceCode.ExplicitActor, parsed.TargetRequest.SourceCode);
    }

    [Fact]
    public void Pull_preserves_target_resolution_without_current_payload()
    {
        var payloads = new PayloadAccessorRegistry();
        payloads.RegisterDoubleAccessor<SkillCastContext>(new SkillCastContextPayloadAccessor());
        var ctx = new ExecCtx<IWorldResolver>(null, null, null, null, null, payloads, null, null, null, default, default);
        var parseContext = new TriggerActionParseContext(new SkillCastContext { TargetActorId = 42 });
        const string payloadField = "target_payload_field_id";
        var args = new Dictionary<string, ActionArgValue>
        {
            [payloadField] = ActionArgValue.OfConst(SkillRulePayloadFields.FieldId(SkillRulePayloadFields.TargetActorId), payloadField),
        };

        var target = PullSchema.Instance.ParseArgs(args, ctx, in parseContext).TargetRequest;
        Assert.Equal(MobaActionTargetSourceCode.ContextTarget, target.SourceCode);
        Assert.Equal(0, target.TargetPayloadActorId);

        const string explicitActor = "target_actor_id";
        args[explicitActor] = ActionArgValue.OfConst(17, explicitActor);
        target = PullSchema.Instance.ParseArgs(args, ctx, in parseContext).TargetRequest;
        Assert.Equal(MobaActionTargetSourceCode.ExplicitActor, target.SourceCode);
        Assert.Equal(17, target.TargetActorId);
        Assert.Equal(0, target.TargetPayloadActorId);
    }

    [Fact]
    public void Pull_validates_dynamic_scale_after_resolution()
    {
        const string reference = "distance_scale_reference";
        const string near = "distance_scale_near";
        var board = new DictionaryBlackboard();
        board.SetDouble(2, 8d);
        var blackboards = new DictionaryBlackboardResolver();
        blackboards.Register(1, board);
        var ctx = new ExecCtx<IWorldResolver>(null, null, null, null, blackboards, null, null, null, null, default, default);
        var args = new Dictionary<string, ActionArgValue>
        {
            [reference] = ActionArgValue.Of(NumericValueRef.Blackboard(1, 2), reference),
            [near] = ActionArgValue.OfConst(0.5d, near),
        };

        var schema = PullSchema.Instance;
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        Assert.Equal(0.75f, schema.ParseArgs(args, ctx).ResolveDistanceScale(4f));
        board.SetDouble(2, 0d);
        Assert.Equal("distanceScaleReference", Assert.Throws<ArgumentOutOfRangeException>(() => schema.ParseArgs(args, ctx)).ParamName);
    }

    [Theory]
    [InlineData(702, 2, 702, 2)]
    [InlineData(702, -1, 702, 3)]
    [InlineData(null, 2, 701, 2)]
    [InlineData(0, null, 701, 3)]
    [InlineData(-1, 0, 701, 3)]
    public void Generated_start_cooldown_uses_explicit_identity_before_payload_fallback(
        int? configuredId, int? configuredSlot, int expectedId, int expectedSlot)
    {
        var schema = StartCooldownSchema.Instance;
        var payloads = new PayloadAccessorRegistry();
        var accessor = new RecordingSkillCastPayloadAccessor();
        payloads.RegisterDoubleAccessor<SkillCastContext>(accessor);
        var ctx = new ExecCtx<IWorldResolver>(null, null, null, null, null, payloads, null, null, null, default, default);
        var parseContext = new TriggerActionParseContext(new SkillCastContext { SkillId = 701, SkillSlot = 3 });
        var args = new Dictionary<string, ActionArgValue>
        {
            ["durationms_1"] = ActionArgValue.OfConst(500, "durationms_1")
        };
        if (configuredId.HasValue) args["skillid"] = ActionArgValue.OfConst(configuredId.Value, "skillid");
        if (configuredSlot.HasValue) args["slot"] = ActionArgValue.OfConst(configuredSlot.Value, "slot");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        var parsed = schema.ParseArgs(args, ctx, in parseContext);
        Assert.Equal(expectedId, parsed.SkillId);
        Assert.Equal(expectedSlot, parsed.SkillSlot);
        Assert.Equal(500, parsed.CooldownMs);
        var expectedFields = new List<int>();
        if (expectedId == 701) expectedFields.Add(SkillRulePayloadFields.FieldId(SkillRulePayloadFields.SkillId));
        if (expectedSlot == 3) expectedFields.Add(SkillRulePayloadFields.FieldId(SkillRulePayloadFields.SkillSlot));
        Assert.Equal(expectedFields, accessor.ReadFields);

        var withoutPayload = new StartCooldownArgs(Math.Max(0, configuredId ?? 0), Math.Max(0, configuredSlot ?? 0), 500);
        accessor.ReadFields.Clear();
        Assert.Equal(withoutPayload, schema.ParseArgs(args, ctx));
        Assert.Equal(withoutPayload, schema.ParseArgs(args, default, in parseContext));
        Assert.Empty(accessor.ReadFields);
        args["durationms_1"] = ActionArgValue.OfString("invalid", "durationms_1");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out _));
    }

    private sealed class RecordingSkillCastPayloadAccessor : IPayloadDoubleAccessor<SkillCastContext>
    {
        private readonly SkillCastContextPayloadAccessor _inner = new();
        public List<int> ReadFields { get; } = new();

        public bool TryGet(in SkillCastContext args, int fieldId, out double value)
        {
            ReadFields.Add(fieldId);
            return _inner.TryGet(in args, fieldId, out value);
        }
    }

    [Fact]
    public void Generated_reset_cooldown_preserves_nullable_ratio_target_payload_and_validation_order()
    {
        var schema = ResetCooldownSchema.Instance;
        var payloads = new PayloadAccessorRegistry();
        payloads.RegisterDoubleAccessor<SkillCastContext>(new SkillCastContextPayloadAccessor());
        var ctx = new ExecCtx<IWorldResolver>(null, null, null, null, null, payloads, null, null, null, default, default);
        var parseContext = new TriggerActionParseContext(new SkillCastContext { TargetActorId = 42 });
        const string ratio = "reduction_ratio";
        var args = new Dictionary<string, ActionArgValue>
        {
            [ratio] = ActionArgValue.OfConst(1.5, ratio),
            ["reducems"] = ActionArgValue.OfConst(0, "reducems")
        };
        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal("reset_cooldown is missing required parameter 'skill'", error);
        args["slot_1"] = ActionArgValue.OfConst(2, "slot_1");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("reduction_ratio and reduction_ms are mutually exclusive", error);
        Assert.Equal(error, Assert.Throws<InvalidOperationException>(() => schema.ParseArgs(args, ctx)).Message);
        args.Remove("reducems");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("reduction_ratio must be a constant in [0,1]", error);
        Assert.Throws<ArgumentOutOfRangeException>(() => schema.ParseArgs(args, ctx));
        args[ratio] = ActionArgValue.OfConst(0, ratio);
        args["target_payload_field_id"] = ActionArgValue.OfConst(SkillRulePayloadFields.FieldId(SkillRulePayloadFields.TargetActorId), "target_payload_field_id");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        var parsed = schema.ParseArgs(args, ctx, in parseContext);
        Assert.Equal(2, parsed.SkillSlot);
        Assert.Equal(0d, parsed.ReductionRatio);
        Assert.Equal(42, parsed.TargetRequest.TargetPayloadActorId);
        args.Remove(ratio);
        Assert.Null(schema.ParseArgs(args, ctx).ReductionRatio);
    }

    [Theory]
    [InlineData(0, true, true)]
    [InlineData(1, true, true)]
    [InlineData(0.5, false, true)]
    [InlineData(-0.1, false, false)]
    [InlineData(1.1, false, false)]
    [InlineData(double.NaN, false, false)]
    [InlineData(double.PositiveInfinity, false, false)]
    [InlineData(double.NegativeInfinity, false, false)]
    public void Declared_constant_ranges_preserve_exact_numeric_contracts(double value, bool dashValid, bool cooldownValid)
    {
        const string collision = "collision_selection";
        const string ratio = "reduction_ratio";
        var dash = DashSchema.Instance;
        var cooldown = ResetCooldownSchema.Instance;
        var dashArgs = new Dictionary<string, ActionArgValue> { [collision] = ActionArgValue.OfConst(value, collision) };
        var cooldownArgs = new Dictionary<string, ActionArgValue>
        {
            ["skillid"] = ActionArgValue.OfConst(1, "skillid"),
            [ratio] = ActionArgValue.OfConst(value, ratio)
        };
        Assert.Equal(dashValid, dash.TryValidateArgs(dashArgs.ToArray(), out var dashError));
        Assert.Equal(cooldownValid, cooldown.TryValidateArgs(cooldownArgs.ToArray(), out var cooldownError));
        Assert.Equal(dashValid ? null : "collision_selection must be 0 (default) or 1 (living enemies)", dashError);
        Assert.Equal(cooldownValid ? null : "reduction_ratio must be a constant in [0,1]", cooldownError);
        Assert.Equal(dashError, MobaGeneratedPlanActionValidationCatalog.GetNumericConstantValidator(dash.ConfigActionName)(dashArgs.ToArray()));
        Assert.Equal(cooldownError, MobaGeneratedPlanActionValidationCatalog.GetNumericConstantValidator(cooldown.ConfigActionName)(cooldownArgs.ToArray()));

        dashArgs.Clear();
        cooldownArgs.Remove(ratio);
        Assert.True(dash.TryValidateArgs(dashArgs.ToArray(), out dashError));
        Assert.True(cooldown.TryValidateArgs(cooldownArgs.ToArray(), out cooldownError));
        dashArgs["COLLISION_SELECTION"] = ActionArgValue.OfConst(value, "COLLISION_SELECTION");
        dashArgs["collision_selection2"] = ActionArgValue.OfConst(value, "collision_selection2");
        cooldownArgs["REDUCTION_RATIO"] = ActionArgValue.OfConst(value, "REDUCTION_RATIO");
        cooldownArgs["reduction_ratio2"] = ActionArgValue.OfConst(value, "reduction_ratio2");
        Assert.True(dash.TryValidateArgs(dashArgs.ToArray(), out dashError), dashError);
        Assert.True(cooldown.TryValidateArgs(cooldownArgs.ToArray(), out cooldownError), cooldownError);
    }

    [Fact]
    public void Declared_constant_ranges_reject_dynamic_sources_and_typed_values()
    {
        const string collision = "collision_selection";
        const string ratio = "reduction_ratio";
        foreach (var argument in new[] { ActionArgValue.Of(NumericValueRef.Blackboard(1, 2), collision), ActionArgValue.OfString("1", collision) })
        {
            Assert.False(DashSchema.Instance.TryValidateArgs(new[] { new KeyValuePair<string, ActionArgValue>(collision, argument) }, out var error));
            Assert.Equal("collision_selection must be 0 (default) or 1 (living enemies)", error);
            Assert.False(ResetCooldownSchema.Instance.TryValidateArgs(new[]
            {
                new KeyValuePair<string, ActionArgValue>("skillid", ActionArgValue.OfConst(1, "skillid")),
                new KeyValuePair<string, ActionArgValue>(ratio, argument)
            }, out error));
            Assert.Equal("reduction_ratio must be a constant in [0,1]", error);
        }
    }

    [Theory]
    [InlineData("reduction_ratio", "reducems", true)]
    [InlineData("REDUCTION_RATIO_1", "REDUCEMS2", true)]
    [InlineData("reduction_ratio_extra", "reducems", false)]
    public void Generated_cooldown_relation_preserves_indexed_alias_presence(string ratio, string reduction, bool conflict)
    {
        var schema = ResetCooldownSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>
        {
            ["skillid"] = ActionArgValue.OfConst(1, "skillid"),
            [ratio] = ActionArgValue.OfConst(0, ratio),
            [reduction] = ActionArgValue.OfConst(0, reduction)
        };
        Assert.Equal(!conflict, schema.TryValidateArgs(args.ToArray(), out var error));
        var validateKeys = MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(schema.ConfigActionName);
        Assert.Equal(error, validateKeys(args.Keys));
        if (conflict) Assert.Equal("reduction_ratio and reduction_ms are mutually exclusive", error);
        args.Remove(reduction);
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        Assert.Null(validateKeys(args.Keys));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("VALUE_1", true)]
    [InlineData("ATTACKRATIO1", true)]
    [InlineData("damage_value_ref", true)]
    [InlineData("damage_value_skill_level_parameter", true)]
    [InlineData("target_missing_hp_ratio_coefficient", true)]
    [InlineData("target_missing_hp_ratio_skill_level_parameter", true)]
    [InlineData("magnitude_type", true)]
    [InlineData("MAGNITUDE_TYPE", true)]
    [InlineData("magnitude", false)]
    [InlineData("target_max_hp_ratio_coefficient", false)]
    public void Give_damage_preserves_source_presence_for_admitted_keys(string? key, bool valid)
    {
        var args = new Dictionary<string, ActionArgValue>();
        if (key != null)
            args[key] = key.EndsWith("skill_level_parameter", StringComparison.Ordinal)
                ? ActionArgValue.OfString("scale", key)
                : ActionArgValue.OfConst(0, key);
        var schema = GiveDamageSchema.Instance;
        Assert.Equal(valid, schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal(valid ? null : "give_damage is missing required parameter 'damage_value/source_attack_ratio/damage_value_ref/damage_value_skill_level_parameter'", error);
    }

    [Theory]
    [InlineData("damage_value", null, true)]
    [InlineData("damage_value_ref", "damage_value_ref cannot be combined with magnitude_*", false)]
    [InlineData("damage_value_skill_level_parameter", "damage value must use either a fixed value, a skill level parameter, or magnitude_*", true)]
    public void Give_damage_preserves_formula_conflicts_and_range_diagnostic_order(string key, string? error, bool conflictBeforeRange)
    {
        var args = new Dictionary<string, ActionArgValue>
        {
            ["magnitude_type"] = ActionArgValue.OfConst(0, "magnitude_type"),
            [key] = key.EndsWith("skill_level_parameter", StringComparison.Ordinal)
                ? ActionArgValue.OfString("scale", key) : ActionArgValue.OfConst(0, key)
        };
        var schema = GiveDamageSchema.Instance;
        Assert.Equal(error == null, schema.TryValidateArgs(args.ToArray(), out var actual));
        Assert.Equal(error, actual);
        args["damage_min"] = ActionArgValue.OfConst(-1, "damage_min");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out actual));
        Assert.Equal(conflictBeforeRange && error != null ? error : "damage_min must be non-negative", actual);
    }

    [Theory]
    [InlineData("damage_min", "DAMAGEMAX", "damage_max must be non-negative and greater than or equal to damage_min")]
    [InlineData("target_missing_hp_bonus_min", "TARGETMISSINGHPBONUSMAX", "target_missing_hp_bonus_max must be greater than or equal to target_missing_hp_bonus_min")]
    public void Give_damage_compares_explicit_constant_bounds_without_defaulting_missing_or_indexed_keys(string lower, string upper, string invertedError)
    {
        var args = new Dictionary<string, ActionArgValue>
        {
            ["damage_value"] = ActionArgValue.OfConst(5, "damage_value"),
            [lower] = ActionArgValue.OfConst(3, lower),
            [upper] = ActionArgValue.OfConst(2, upper)
        };
        if (lower == "target_missing_hp_bonus_min")
            args["target_missing_hp_ratio_coefficient"] = ActionArgValue.OfConst(0.25, "target_missing_hp_ratio_coefficient");
        var schema = GiveDamageSchema.Instance;
        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal(invertedError, error);
        args[upper] = ActionArgValue.OfConst(3, upper);
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        args.Remove(upper);
        args[upper + "_1"] = ActionArgValue.OfConst(2, upper + "_1");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        args.Remove(lower);
        args[upper] = ActionArgValue.OfConst(0, upper);
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
    }

    [Fact]
    public void Generated_damage_relations_preserve_optional_groups_aliases_and_diagnostics()
    {
        var schema = GiveDamageSchema.Instance;
        var validateKeys = MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(schema.ConfigActionName);
        var args = new Dictionary<string, ActionArgValue> { ["damage_value"] = ActionArgValue.OfConst(5, "damage_value") };
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        Assert.Null(validateKeys(args.Keys));
        const string coefficient = "target_missing_hp_damage_scale_coefficient";
        const string maxBonus = "target_missing_hp_damage_scale_max_bonus";
        args[coefficient] = ActionArgValue.OfConst(0, coefficient);
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("missing HP damage scale requires both coefficient and max bonus", error);
        Assert.Equal(error, validateKeys(args.Keys));
        args[maxBonus] = ActionArgValue.OfConst(0, maxBonus);
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        Assert.Null(validateKeys(args.Keys));
        args.Remove(coefficient);
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("missing HP damage scale requires both coefficient and max bonus", error);
        Assert.Equal(error, validateKeys(args.Keys));
        args.Remove(maxBonus);

        const string refLevel = "DAMAGEVALUEREFSKILLLEVELPARAMETER_2";
        args[refLevel] = ActionArgValue.OfString("scale", refLevel);
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("damage_value_ref_skill_level_parameter requires damage_value_ref", error);
        Assert.Equal(error, validateKeys(args.Keys));
        args["DAMAGEVALUEREF"] = ActionArgValue.OfConst(0, "DAMAGEVALUEREF");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        Assert.Null(validateKeys(args.Keys));
        args.Remove(refLevel);
        args.Remove("DAMAGEVALUEREF");

        foreach (var limit in new[] { "targetmissinghpbonusmin", "targetmissinghpbonusmax" })
        {
            args[limit] = ActionArgValue.OfConst(0, limit);
            Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
            Assert.Equal("target missing HP bonus limits require a target missing HP ratio coefficient", error);
            Assert.Equal(error, validateKeys(args.Keys));
            const string ratio = "targetmissinghpratiocoefficient";
            const string level = "targetmissinghpratioskilllevelparameter";
            args[ratio] = ActionArgValue.OfConst(0, ratio);
            Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
            args[level] = ActionArgValue.OfString("scale", level);
            Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
            Assert.Equal("target missing HP coefficient must use either a fixed coefficient or a skill level parameter", error);
            Assert.Equal(error, validateKeys(args.Keys));
            args.Remove(ratio);
            Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
            Assert.Null(validateKeys(args.Keys));
            args.Remove(level);
            args.Remove(limit);
        }
        args["DAMAGESCALE_1"] = ActionArgValue.OfConst(0, "DAMAGESCALE_1");
        args["damage_scale_skill_level_parameter"] = ActionArgValue.OfString("scale", "damage_scale_skill_level_parameter");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("damage scale must use either a fixed value or a skill level parameter", error);
        Assert.Equal(error, validateKeys(args.Keys));
        args.Remove("DAMAGESCALE_1");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        Assert.Null(validateKeys(args.Keys));
    }

    [Fact]
    public void Generated_area_variants_share_runtime_defaults_aliases_and_outputs()
    {
        var batch = SpawnAreaBatchSchema.Instance;
        var pattern = SpawnAreaPatternSchema.Instance;
        Assert.NotEqual(batch.ActionId, pattern.ActionId);
        Assert.Equal("spawn_area_batch", batch.ConfigActionName);
        Assert.Equal("spawn_area_pattern", pattern.ConfigActionName);
        var args = new Dictionary<string, ActionArgValue>();
        var defaults = batch.ParseArgs(args, default);
        Assert.Equal(defaults, pattern.ParseArgs(args, default));
        Assert.Equal(2, defaults.ShapeKind);
        Assert.False(defaults.AnchorAtOrigin);
        Assert.False(defaults.HasTargetRequest);
        Assert.False(batch.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal("spawn_area_batch is missing required parameter 'area_id'", error);
        Assert.False(pattern.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("spawn_area_pattern is missing required parameter 'area_id'", error);
        args["aoeid_2"] = ActionArgValue.OfConst(7, "aoeid_2");
        Assert.True(batch.TryValidateArgs(args.ToArray(), out error), error);
        Assert.True(pattern.TryValidateArgs(args.ToArray(), out error), error);
        args["layoutkind"] = ActionArgValue.OfConst(1, "layoutkind");
        args["count"] = ActionArgValue.OfConst(4, "count");
        args["apothem"] = ActionArgValue.OfConst(2.5, "apothem");
        args["start_angle_deg"] = ActionArgValue.OfConst(10, "start_angle_deg");
        args["angle_step_deg"] = ActionArgValue.OfConst(60, "angle_step_deg");
        args["edge_width"] = ActionArgValue.OfConst(3, "edge_width");
        args["edge_length"] = ActionArgValue.OfConst(5, "edge_length");
        args["claim_unit_sub_type_mask"] = ActionArgValue.OfConst(15, "claim_unit_sub_type_mask");
        args["front_anchor"] = ActionArgValue.OfConst(-1, "front_anchor");
        args["targetactorid"] = ActionArgValue.OfConst(42, "targetactorid");
        var output = new BlackboardWriteTarget(1, 2, BlackboardKeyType.Int, "local");
        var countOutput = new BlackboardWriteTarget(1, 3, BlackboardKeyType.Int, "local");
        args["area_result"] = ActionArgValue.OfBlackboardTarget(in output, "area_result");
        args["spawn_count"] = ActionArgValue.OfBlackboardTarget(in countOutput, "spawn_count");
        var parsed = pattern.ParseArgs(args, default);
        Assert.Equal(parsed, batch.ParseArgs(args, default));
        Assert.Equal(7, parsed.AreaId);
        Assert.Equal(1, parsed.PatternKind);
        Assert.Equal(4, parsed.PatternCount);
        Assert.Equal(2.5f, parsed.PatternApothem);
        Assert.Equal(10f, parsed.PatternStartAngleDeg);
        Assert.Equal(60f, parsed.PatternAngleStepDeg);
        Assert.Equal(3f, parsed.PatternEdgeWidth);
        Assert.Equal(5f, parsed.PatternEdgeLength);
        Assert.Equal(15, parsed.ClaimUnitSubTypeMask);
        Assert.True(parsed.AnchorAtOrigin);
        Assert.True(parsed.HasTargetRequest);
        Assert.Equal(42, parsed.TargetRequest.TargetActorId);
        Assert.Equal(output, parsed.ResultTarget);
        Assert.Equal(countOutput, parsed.ResultCountTarget);
        args.Remove("targetactorid");
        args["targetactorid_1"] = ActionArgValue.OfConst(42, "targetactorid_1");
        Assert.False(pattern.ParseArgs(args, default).HasTargetRequest);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Generated_area_variants_preserve_unsupported_fields_and_diagnostic_order(bool usePattern)
    {
        var schema = usePattern ? SpawnAreaPatternSchema.Instance : SpawnAreaBatchSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>
        {
            ["initial_width"] = ActionArgValue.OfConst(2, "initial_width"),
            ["rotation_frames"] = ActionArgValue.OfConst(10, "rotation_frames"),
            ["claim_unit_sub_type_mask"] = ActionArgValue.OfConst(-1, "claim_unit_sub_type_mask")
        };
        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.StartsWith("claim_unit_sub_type_mask", error);
        Assert.Equal("Rectangle growth is only supported by spawn_area.", Assert.Throws<ArgumentException>(() => schema.ParseArgs(args, default)).Message);
        args.Remove("initial_width");
        Assert.Equal("Rotation sweep is only supported by spawn_area.", Assert.Throws<ArgumentException>(() => schema.ParseArgs(args, default)).Message);
        args.Remove("rotation_frames");
        Assert.Equal(error, Assert.Throws<ArgumentException>(() => schema.ParseArgs(args, default)).Message);
        args["claim_unit_sub_type_mask"] = ActionArgValue.OfConst(15, "claim_unit_sub_type_mask");
        Assert.Equal(15, schema.ParseArgs(args, default).ClaimUnitSubTypeMask);
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal($"{schema.ConfigActionName} is missing required parameter 'area_id'", error);
    }

    [Fact]
    public void Generated_summon_preserves_defaults_aliases_and_birth_attributes()
    {
        var schema = SpawnSummonSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>();
        var parsed = schema.ParseArgs(args, default);
        Assert.Equal(0, parsed.SummonId);
        Assert.Equal(0f, parsed.DurationMs);
        Assert.Equal(string.Empty, parsed.DurationSkillLevelParameter);
        Assert.Null(parsed.BirthAttributes);
        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal("spawn_summon is missing required parameter 'summon_id'", error);
        args["summonid_1"] = ActionArgValue.OfConst(7, "summonid_1");
        args["position"] = ActionArgValue.OfConst(1, "position");
        args["rotation"] = ActionArgValue.OfConst(2, "rotation");
        args["intervalms"] = ActionArgValue.OfConst(125.5, "intervalms");
        args["duration_skill_level_parameter"] = ActionArgValue.OfString("lifetime", "duration_skill_level_parameter");
        args["birth_attributes"] = ActionArgValue.OfString("[{\"attribute\":1,\"magnitude_terms\":[{\"value\":25}]}]", "birth_attributes");
        args["count"] = ActionArgValue.OfConst(3, "count");
        args["query_id"] = ActionArgValue.OfConst(42, "query_id");
        args["target"] = ActionArgValue.OfConst(4, "target");
        var output = new BlackboardWriteTarget(1, 2, BlackboardKeyType.Int, "local");
        var countOutput = new BlackboardWriteTarget(1, 3, BlackboardKeyType.Int, "local");
        args["summon_result"] = ActionArgValue.OfBlackboardTarget(in output, "summon_result");
        args["summon_count"] = ActionArgValue.OfBlackboardTarget(in countOutput, "summon_count");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        parsed = schema.ParseArgs(args, default);
        Assert.Equal(7, parsed.SummonId);
        Assert.Equal(1, parsed.PositionMode);
        Assert.Equal(2, parsed.RotationMode);
        Assert.Equal(125.5f, parsed.IntervalMs);
        Assert.Equal(0f, parsed.DurationMs);
        Assert.Equal("lifetime", parsed.DurationSkillLevelParameter);
        Assert.Equal(BattleAttributeType.HP, Assert.Single(parsed.BirthAttributes).Attribute);
        Assert.Equal(3, parsed.TotalCount);
        Assert.Equal(42, parsed.QueryTemplateId);
        Assert.Equal(4, parsed.TargetMode);
        Assert.Equal(output, parsed.ResultTarget);
        Assert.Equal(countOutput, parsed.ResultCountTarget);
        args["birth_attributes"] = ActionArgValue.OfString("[]", "birth_attributes");
        Assert.Empty(schema.ParseArgs(args, default).BirthAttributes);
        args["birth_attributes"] = ActionArgValue.OfString("", "birth_attributes");
        Assert.Null(schema.ParseArgs(args, default).BirthAttributes);
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("birth_attributes requires constant JSON", error);
    }

    [Fact]
    public void Direct_summon_construction_keeps_single_parameter_signature_and_defaults()
    {
        Assert.NotNull(typeof(SpawnSummonArgs).GetConstructor(new[] { typeof(int) }));
        var direct = new SpawnSummonArgs(7);
        var parsed = SpawnSummonSchema.Instance.ParseArgs(new Dictionary<string, ActionArgValue>
        {
            ["summon_id"] = ActionArgValue.OfConst(7, "summon_id")
        }, default);

        Assert.Equal(7, direct.SummonId);
        Assert.Null(direct.DurationSkillLevelParameter);
        Assert.Equal(string.Empty, parsed.DurationSkillLevelParameter);
        parsed.DurationSkillLevelParameter = null;
        Assert.Equal(direct, parsed);
    }

    [Fact]
    public void Generated_summon_preserves_exact_validation_keys_and_diagnostic_order()
    {
        var schema = SpawnSummonSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>
        {
            ["durationms"] = ActionArgValue.OfConst(100, "durationms"),
            ["duration_skill_level_parameter"] = ActionArgValue.OfString("lifetime", "duration_skill_level_parameter")
        };
        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal("summon duration must select a fixed value or skill level parameter", error);
        args["birth_attributes"] = ActionArgValue.OfString("invalid", "birth_attributes");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.NotEqual("summon duration must select a fixed value or skill level parameter", error);
        args.Clear();
        args["id"] = ActionArgValue.OfConst(7, "id");
        args["BIRTH_ATTRIBUTES"] = ActionArgValue.OfConst(1, "BIRTH_ATTRIBUTES");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
    }

    [Theory]
    [InlineData("duration_ms", "duration_skill_level_parameter", true)]
    [InlineData("durationms", "duration_skill_level_parameter", true)]
    [InlineData("DURATION_MS", "duration_skill_level_parameter", false)]
    [InlineData("duration_ms", "DURATION_SKILL_LEVEL_PARAMETER", false)]
    [InlineData("duration_ms_1", "duration_skill_level_parameter", false)]
    [InlineData("durationms1", "duration_skill_level_parameter", false)]
    [InlineData("duration_ms", "duration_skill_level_parameter1", false)]
    public void Summon_duration_presence_uses_ordinal_keys(string durationKey, string parameterKey, bool conflict)
    {
        var schema = SpawnSummonSchema.Instance;
        var validate = MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(schema.ConfigActionName);
        var args = new Dictionary<string, ActionArgValue>(StringComparer.OrdinalIgnoreCase)
        {
            [durationKey] = ActionArgValue.OfConst(0, durationKey),
            [parameterKey] = ActionArgValue.OfString("lifetime", parameterKey),
            ["SUMMONID_1"] = ActionArgValue.OfConst(7, "SUMMONID_1")
        };
        var expected = conflict ? "summon duration must select a fixed value or skill level parameter" : null;
        Assert.Equal(expected, validate(args.Keys));
        Assert.Equal(!conflict, schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal(expected, error);
        args.Remove("SUMMONID_1");
        expected ??= "spawn_summon is missing required parameter 'summon_id'";
        Assert.Equal(expected, validate(args.Keys));
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal(expected, error);
    }

    [Theory]
    [InlineData(true, null, "duration_skill_level_parameter requires a non-empty constant name")]
    [InlineData(false, null, "birth_attributes requires constant JSON")]
    [InlineData(true, "[{}]", "duration_skill_level_parameter requires a non-empty constant name")]
    [InlineData(false, "[{}]", "birth_attributes entries require attribute and magnitude_terms.")]
    public void Summon_domain_validation_retains_input_order_before_presence(bool parameterFirst, string birthJson, string expected)
    {
        var schema = SpawnSummonSchema.Instance;
        var parameter = new KeyValuePair<string, ActionArgValue>("duration_skill_level_parameter", ActionArgValue.OfString(" ", "duration_skill_level_parameter"));
        var birth = new KeyValuePair<string, ActionArgValue>("birth_attributes", birthJson == null
            ? ActionArgValue.OfConst(1, "birth_attributes") : ActionArgValue.OfString(birthJson, "birth_attributes"));
        var duration = new KeyValuePair<string, ActionArgValue>("durationms", ActionArgValue.OfConst(0, "durationms"));
        var args = parameterFirst ? new[] { duration, parameter, birth } : new[] { duration, birth, parameter };
        Assert.False(schema.TryValidateArgs(args, out var error));
        Assert.Equal(expected, error);
        Assert.Equal("summon duration must select a fixed value or skill level parameter",
            MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(schema.ConfigActionName)(args.Select(pair => pair.Key).ToArray()));
    }

    [Theory]
    [InlineData("duration_skill_level_parameter", false)]
    [InlineData("DURATION_SKILL_LEVEL_PARAMETER", true)]
    [InlineData("duration_skill_level_parameter_1", true)]
    public void Summon_duration_text_validation_preserves_ordinal_keys(string key, bool valid)
    {
        const string expected = "duration_skill_level_parameter requires a non-empty constant name";
        var schema = SpawnSummonSchema.Instance;
        var identity = new KeyValuePair<string, ActionArgValue>("summon_id", ActionArgValue.OfConst(1, "summon_id"));
        var text = new KeyValuePair<string, ActionArgValue>(key, ActionArgValue.OfString(" ", key));
        Assert.Equal(valid, schema.TryValidateArgs(new[] { identity, text }, out var error));
        Assert.Equal(valid ? null : expected, error);
        Assert.Equal(valid ? null : expected, MobaGeneratedPlanActionValidationCatalog.GetTextLiteralValidator(schema.ConfigActionName)(new[] { text }));
        var numericId = new KeyValuePair<string, ActionArgValue>(key, ActionArgValue.OfConst(1, key));
        Assert.Equal(valid, schema.TryValidateArgs(new[] { identity, numericId }, out error));
        Assert.Equal(valid ? null : expected, error);
    }

    [Fact]
    public void Generated_area_preserves_optional_target_presence_and_replacement()
    {
        var schema = SpawnAreaSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>();
        var parsed = schema.ParseArgs(args, default);
        Assert.True(parsed.AnchorAtOrigin);
        Assert.False(parsed.HasTargetRequest);
        Assert.Equal(default(MobaActionTargetRequest), parsed.TargetRequest);
        args["aoeid_1"] = ActionArgValue.OfConst(8, "aoeid_1");
        args["inner_radius"] = ActionArgValue.OfConst(2, "inner_radius");
        args["targetactorid_1"] = ActionArgValue.OfConst(42, "targetactorid_1");
        args["replace_event_area"] = ActionArgValue.OfBool(true, "replace_event_area");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        parsed = schema.ParseArgs(args, default);
        Assert.Equal(8, parsed.AreaId);
        Assert.Equal(2f, parsed.InnerRadius);
        Assert.True(parsed.ReplaceEventArea);
        Assert.False(parsed.HasTargetRequest);
        args["target_actor_id"] = ActionArgValue.OfConst(42, "target_actor_id");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("replace_event_area requires a single position, without a target request.", error);
        Assert.Equal(error, Assert.Throws<ArgumentException>(() => schema.ParseArgs(args, default)).Message);
        args["replace_event_area"] = ActionArgValue.OfConst(0, "replace_event_area");
        parsed = schema.ParseArgs(args, default);
        Assert.True(parsed.HasTargetRequest);
        Assert.Equal(42, parsed.TargetRequest.TargetActorId);
        Assert.False(parsed.ReplaceEventArea);
        args["capture_cast_frame"] = ActionArgValue.OfConst(1, "capture_cast_frame");
        Assert.Equal("capture_cast_frame requires a single position, without a target request.",
            Assert.Throws<ArgumentException>(() => schema.ParseArgs(args, default)).Message);
        var uppercase = new Dictionary<string, ActionArgValue> { ["TARGET_ACTOR_ID"] = ActionArgValue.OfConst(42, "TARGET_ACTOR_ID") };
        Assert.False(schema.ParseArgs(uppercase, default).HasTargetRequest);
        Assert.True(schema.ParseArgs(new Dictionary<string, ActionArgValue>(uppercase, StringComparer.OrdinalIgnoreCase), default).HasTargetRequest);
    }

    [Fact]
    public void Generated_area_preserves_compound_reader_dependencies_and_validation_order()
    {
        var schema = SpawnAreaSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>
        {
            ["shape_kind"] = ActionArgValue.OfConst(2, "shape_kind"),
            ["forward_yaw_deg"] = ActionArgValue.OfConst(30, "forward_yaw_deg"),
            ["direction_offset"] = ActionArgValue.OfConst(1, "direction_offset"),
            ["lateral_offset"] = ActionArgValue.OfConst(2, "lateral_offset"),
            ["capture_cast_frame"] = ActionArgValue.OfConst(1, "capture_cast_frame"),
            ["width"] = ActionArgValue.OfConst(4, "width"),
            ["length"] = ActionArgValue.OfConst(6, "length"),
            ["initial_width"] = ActionArgValue.OfConst(2, "initial_width"),
            ["initial_length"] = ActionArgValue.OfConst(3, "initial_length"),
            ["rectangle_growth_frames"] = ActionArgValue.OfConst(5, "rectangle_growth_frames")
        };
        var parsed = schema.ParseArgs(args, default);
        Assert.Equal(30f, parsed.ForwardYawDeg);
        Assert.Equal(1f, parsed.DirectionOffset);
        Assert.Equal(2f, parsed.LateralOffset);
        Assert.True(parsed.CaptureCastFrame);
        Assert.Equal(2f, parsed.RectangleGrowth.InitialWidth);
        Assert.Equal(5, parsed.RectangleGrowth.DurationFrames);
        args["rotation_yaw_deg"] = ActionArgValue.OfConst(90, "rotation_yaw_deg");
        args["rotation_frames"] = ActionArgValue.OfConst(10, "rotation_frames");
        Assert.Contains("no growth", Assert.Throws<ArgumentException>(() => schema.ParseArgs(args, default)).Message);
        args.Remove("initial_width");
        args["forward_yaw_deg"] = ActionArgValue.OfConst(double.PositiveInfinity, "forward_yaw_deg");
        Assert.Equal("forward_yaw_deg must be finite.", Assert.Throws<ArgumentException>(() => schema.ParseArgs(args, default)).Message);
        args.Remove("forward_yaw_deg");
        Assert.Contains("Rectangle growth requires", Assert.Throws<ArgumentException>(() => schema.ParseArgs(args, default)).Message);
        args.Remove("initial_length");
        args.Remove("rectangle_growth_frames");
        parsed = schema.ParseArgs(args, default);
        Assert.Equal(90f, parsed.RotationSweep.YawDegrees);
        Assert.Equal(10, parsed.RotationSweep.DurationFrames);
        args["replace_event_area"] = ActionArgValue.OfConst(2, "replace_event_area");
        args["claim_unit_sub_type_mask"] = ActionArgValue.OfConst(-1, "claim_unit_sub_type_mask");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.StartsWith("claim_unit_sub_type_mask", error);
        Assert.Equal(error, Assert.Throws<ArgumentException>(() => schema.ParseArgs(args, default)).Message);
        args.Remove("claim_unit_sub_type_mask");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("replace_event_area requires a Boolean constant.", error);
        args["replace_event_area"] = ActionArgValue.OfConst(1, "replace_event_area");
        Assert.True(schema.ParseArgs(args, default).ReplaceEventArea);
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("spawn_area is missing required parameter 'area_id'", error);
    }

    [Fact]
    public void Object_removal_preserves_identity_aliases_defaults_and_loose_validation()
    {
        var area = RemoveAreaSchema.Instance;
        var summon = RemoveSummonSchema.Instance;
        Assert.False(area.TryValidateArgs(Array.Empty<KeyValuePair<string, ActionArgValue>>(), out var error));
        Assert.Equal("remove_area requires area_id, template_id, or owner_actor_id.", error);
        Assert.True(summon.TryValidateArgs(Array.Empty<KeyValuePair<string, ActionArgValue>>(), out error), error);
        var defaults = summon.ParseArgs(new Dictionary<string, ActionArgValue>(), default);
        Assert.True(defaults.RemoveAll);
        Assert.Equal(SummonDespawnReason.ManualRemove, defaults.Reason);

        var args = new Dictionary<string, ActionArgValue>
        {
            ["runtimeareaid_1"] = ActionArgValue.OfConst(3, "runtimeareaid_1"),
            ["aoeid"] = ActionArgValue.OfConst(4, "aoeid"),
            ["sourceactorid"] = ActionArgValue.OfConst(5, "sourceactorid"),
            ["targetactorid"] = ActionArgValue.OfConst(42, "targetactorid"),
        };
        Assert.True(area.TryValidateArgs(args.ToArray(), out error), error);
        var removed = area.ParseArgs(args, default);
        Assert.Equal(3, removed.AreaId);
        Assert.Equal(4, removed.TemplateId);
        Assert.Equal(5, removed.OwnerActorId);
        Assert.Equal(42, removed.TargetRequest.TargetActorId);
        Assert.True(removed.RemoveAll);
        args.Clear();
        args["aoeid"] = ActionArgValue.OfString("not numeric", "aoeid");
        Assert.True(area.TryValidateArgs(args.ToArray(), out error), error);
        args.Clear();
        args["id"] = ActionArgValue.OfConst(8, "id");
        args["actorid"] = ActionArgValue.OfConst(9, "actorid");
        args["ownerid"] = ActionArgValue.OfConst(10, "ownerid");
        args["all"] = ActionArgValue.OfConst(0, "all");
        args["despawnreason"] = ActionArgValue.OfConst(99, "despawnreason");
        Assert.True(summon.TryValidateArgs(args.ToArray(), out error), error);
        var despawn = summon.ParseArgs(args, default);
        Assert.Equal(8, despawn.SummonId);
        Assert.Equal(9, despawn.SummonActorId);
        Assert.Equal(10, despawn.RootOwnerActorId);
        Assert.False(despawn.RemoveAll);
        Assert.Equal((SummonDespawnReason)99, despawn.Reason);
    }

    [Fact]
    public void Projectile_schema_preserves_defaults_presence_checks_and_term_diagnostic_order()
    {
        var schema = ShootProjectileSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>();
        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal("shoot_projectile is missing required parameter 'launcher_id'", error);
        args["magnitude_terms"] = ActionArgValue.OfString("invalid", "magnitude_terms");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("Invalid magnitude_terms JSON array.", error);
        args.Clear();
        args["launcher"] = ActionArgValue.OfString("not numeric", "launcher");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("shoot_projectile is missing required parameter 'projectile_id'", error);
        args["projectile"] = ActionArgValue.OfConst(4, "projectile");
        args["continuousid"] = ActionArgValue.OfConst(5, "continuousid");
        args["homing"] = ActionArgValue.OfConst(-1, "homing");
        var result = new BlackboardWriteTarget(1, 2, BlackboardKeyType.Int, "local");
        var count = new BlackboardWriteTarget(1, 3, BlackboardKeyType.Int, "local");
        args["launcher_result"] = ActionArgValue.OfBlackboardTarget(in result, "launcher_result");
        args["projectile_count"] = ActionArgValue.OfBlackboardTarget(in count, "projectile_count");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        var parsed = schema.ParseArgs(args, default);
        Assert.Equal(0, parsed.LauncherId);
        Assert.Equal(4, parsed.ProjectileId);
        Assert.Equal(5, parsed.ContinuousProcessId);
        Assert.True(parsed.TrackTarget);
        Assert.True(parsed.UseAimDistance);
        Assert.False(parsed.LaunchMagnitude.Enabled);
        Assert.Equal(result, parsed.ResultTarget);
        Assert.Equal(count, parsed.ResultCountTarget);
    }

    [Theory]
    [InlineData(false, false, 0, 0, false)]
    [InlineData(false, false, 1, 2, false)]
    [InlineData(false, true, 0, 2, false)]
    [InlineData(false, true, 1, 0, false)]
    [InlineData(false, true, 1, 2, true)]
    [InlineData(true, false, 1, 2, false)]
    [InlineData(true, true, 0, 0, false)]
    [InlineData(true, true, 1, 2, true)]
    public void Projectile_magnitude_requires_snapshot_and_configured_capture_only_at_parse_time(bool terms, bool snapshot, int boardId, int keyId, bool valid)
    {
        var schema = ShootProjectileSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>
        {
            ["launcher_id"] = ActionArgValue.OfConst(1, "launcher_id"),
            ["projectile_id"] = ActionArgValue.OfConst(2, "projectile_id"),
            ["magnitude_evaluation"] = ActionArgValue.OfConst(snapshot ? 1 : 0, "magnitude_evaluation"),
            ["use_aim_distance"] = ActionArgValue.OfConst(0, "use_aim_distance"),
        };
        if (terms)
            args["magnitude_terms"] = ActionArgValue.OfString("[{\"type\":0,\"value\":12}]", "magnitude_terms");
        else
            args["magnitude_value"] = ActionArgValue.OfConst(12, "magnitude_value");
        if (boardId != 0 || keyId != 0)
        {
            var capture = new BlackboardWriteTarget(boardId, keyId, BlackboardKeyType.Float, "local");
            args["magnitude_capture"] = ActionArgValue.OfBlackboardTarget(in capture, "magnitude_capture");
        }
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        if (!valid)
        {
            Assert.Equal("Projectile launch magnitude requires Snapshot and a capture target.", Assert.Throws<InvalidOperationException>(() => schema.ParseArgs(args, default)).Message);
            return;
        }
        var parsed = schema.ParseArgs(args, default);
        Assert.False(parsed.UseAimDistance);
        Assert.True(parsed.LaunchMagnitude.Enabled);
        Assert.Equal(MobaEffectEvaluationPolicy.Snapshot, parsed.LaunchMagnitude.EvaluationPolicy);
        Assert.Equal(boardId, parsed.LaunchMagnitude.CaptureTarget.BoardId);
        Assert.Equal(keyId, parsed.LaunchMagnitude.CaptureTarget.KeyId);
        Assert.Equal(12f, terms ? parsed.LaunchMagnitude.Terms[0].BaseSource.Data0 : parsed.LaunchMagnitude.BaseSource.Data0);
    }

    [Fact]
    public void Add_buff_list_preserves_indexed_aliases_and_presence_contract()
    {
        var schema = AddBuffSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>
        {
            ["ids_2"] = ActionArgValue.OfConst(7, "ids_2"),
            ["BUFF_IDS_1"] = ActionArgValue.OfConst(0, "BUFF_IDS_1"),
            ["buffid"] = ActionArgValue.OfConst(-1, "buffid"),
            ["buff_ids_0"] = ActionArgValue.OfConst(4, "buff_ids_0"),
            ["id"] = ActionArgValue.OfConst(7, "id"),
            ["buff_ids_3"] = ActionArgValue.OfConst(4, "buff_ids_3")
        };
        Assert.Equal(new[] { 7, 4, 7, 4 }, schema.ParseArgs(args, default).BuffIds);
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        args.Clear();
        args["id"] = ActionArgValue.OfConst(7, "id");
        Assert.Equal(new[] { 7 }, schema.ParseArgs(args, default).BuffIds);
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("add_buff is missing required parameter 'buffIds'", error);
        args.Clear();
        args["buff_ids"] = ActionArgValue.OfConst(0, "buff_ids");
        Assert.Null(schema.ParseArgs(args, default).BuffIds);
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
    }

    [Fact]
    public void Add_buff_duration_preserves_exact_names_and_diagnostic_order()
    {
        var schema = AddBuffSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>
        {
            ["DURATION_SKILL_LEVEL_PARAMETER"] = ActionArgValue.OfString(" ", "DURATION_SKILL_LEVEL_PARAMETER"),
            ["duration_ms"] = ActionArgValue.OfConst(1.5, "duration_ms")
        };
        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal("duration_skill_level_parameter must be a non-empty string", error);
        Assert.False(schema.TryValidateArgs(args.Reverse().ToArray(), out error));
        Assert.Equal("duration_ms must be a non-negative integer", error);
        args["DURATION_SKILL_LEVEL_PARAMETER"] = ActionArgValue.OfString("duration", "DURATION_SKILL_LEVEL_PARAMETER");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("duration_ms must be a non-negative integer", error);
        args["duration_ms"] = ActionArgValue.OfConst(0, "duration_ms");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("duration_ms and duration_skill_level_parameter are mutually exclusive", error);
        args.Remove("duration_ms");
        args["duration_ms_1"] = ActionArgValue.OfConst(25, "duration_ms_1");
        args["buff_id"] = ActionArgValue.OfConst(4, "buff_id");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        var parsed = schema.ParseArgs(args, default);
        Assert.Equal(25, parsed.DurationMs);
        Assert.Equal("duration", parsed.DurationSkillLevelParameter);
    }

    [Theory]
    [InlineData(0d, true)]
    [InlineData((double)int.MaxValue, true)]
    [InlineData(int.MaxValue + 1d, false)]
    [InlineData(-1d, false)]
    [InlineData(1.5d, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void Add_buff_duration_range_matches_static_projection(double duration, bool valid)
    {
        const string key = "DURATION_MS";
        var schema = AddBuffSchema.Instance;
        var args = new[] { KeyValuePair.Create(key, ActionArgValue.OfConst(duration, key)),
            KeyValuePair.Create("buff_id", ActionArgValue.OfConst(4, "buff_id")) };
        Assert.Equal(valid, schema.TryValidateArgs(args, out var error));
        Assert.Equal(valid ? null : "duration_ms must be a non-negative integer", error);
        var validateNumbers = MobaGeneratedPlanActionValidationCatalog.GetNumericConstantValidator(schema.ConfigActionName);
        Assert.Equal(error, validateNumbers(args));
        const string textKey = "duration_skill_level_parameter";
        var text = new[] { KeyValuePair.Create(textKey, ActionArgValue.OfString(" ", textKey)), args[1] };
        Assert.False(schema.TryValidateArgs(text, out error));
        Assert.Equal("duration_skill_level_parameter must be a non-empty string", error);
        Assert.Null(validateNumbers(new[] { KeyValuePair.Create(textKey, ActionArgValue.OfConst(5, textKey)), args[1] }));
    }

    [Theory]
    [InlineData("duration_ms", "duration_skill_level_parameter", true)]
    [InlineData("DURATION_MS", "DURATION_SKILL_LEVEL_PARAMETER", true)]
    [InlineData("duration_ms_1", "duration_skill_level_parameter", false)]
    [InlineData("duration_ms1", "duration_skill_level_parameter", false)]
    [InlineData("duration_ms", "duration_skill_level_parameter_1", false)]
    [InlineData("duration_ms", "duration_skill_level_parameter1", false)]
    public void Add_buff_duration_presence_uses_complete_case_insensitive_aliases(string durationKey, string parameterKey, bool conflict)
    {
        var schema = AddBuffSchema.Instance;
        var validate = MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(schema.ConfigActionName);
        var args = new Dictionary<string, ActionArgValue>
        {
            [durationKey] = ActionArgValue.OfConst(0, durationKey),
            [parameterKey] = ActionArgValue.OfString("lifetime", parameterKey),
            ["BUFF_IDS_1"] = ActionArgValue.OfConst(7, "BUFF_IDS_1")
        };
        var expected = conflict ? "duration_ms and duration_skill_level_parameter are mutually exclusive" : null;
        Assert.Equal(expected, validate(args.Keys));
        Assert.Equal(!conflict, schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal(expected, error);
        args.Remove("BUFF_IDS_1");
        args["id"] = ActionArgValue.OfConst(7, "id");
        expected ??= "add_buff is missing required parameter 'buffIds'";
        Assert.Equal(expected, validate(args.Keys));
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal(expected, error);
    }

    [Theory]
    [InlineData("buff_ids", true)]
    [InlineData("buffids", true)]
    [InlineData("buffid", true)]
    [InlineData("BUFF_ID2", true)]
    [InlineData("id", false)]
    [InlineData("ids_1", false)]
    public void Add_buff_required_presence_is_independent_of_reader_aliases(string key, bool valid)
    {
        var schema = AddBuffSchema.Instance;
        var args = new Dictionary<string, ActionArgValue> { [key] = ActionArgValue.OfConst(7, key) };
        Assert.Equal(new[] { 7 }, schema.ParseArgs(args, default).BuffIds);
        var expected = valid ? null : "add_buff is missing required parameter 'buffIds'";
        Assert.Equal(expected, MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(schema.ConfigActionName)(args.Keys));
        Assert.Equal(valid, schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal(expected, error);
    }

    [Fact]
    public void Source_buff_preserves_zero_fallback_outputs_and_load_time_validation()
    {
        var schema = SourceBuffSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>();
        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal("source_buff is missing required parameter 'source Buff'", error);
        Assert.False(schema.ParseArgs(args, default).Magnitude.Enabled);
        args["buff_id"] = ActionArgValue.OfString("not numeric", "buff_id");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        args["buff_id"] = ActionArgValue.OfConst(7, "buff_id");
        args["claim"] = ActionArgValue.OfConst(1, "claim");
        args["magnitude_evaluation"] = ActionArgValue.OfConst(0, "magnitude_evaluation");
        args["target_actor_id"] = ActionArgValue.OfConst(42, "target_actor_id");
        var result = new BlackboardWriteTarget(1, 2, BlackboardKeyType.Int, "local");
        var eligible = new BlackboardWriteTarget(1, 3, BlackboardKeyType.Int, "local");
        var magnitude = new BlackboardWriteTarget(1, 4, BlackboardKeyType.Int, "local");
        args["result"] = ActionArgValue.OfBlackboardTarget(in result, "result");
        args["eligible_result"] = ActionArgValue.OfBlackboardTarget(in eligible, "eligible_result");
        args["magnitude_result"] = ActionArgValue.OfBlackboardTarget(in magnitude, "magnitude_result");
        var parsed = schema.ParseArgs(args, default);
        Assert.Equal(7, parsed.BuffId);
        Assert.True(parsed.Claim);
        Assert.Equal(42, parsed.TargetRequest.TargetActorId);
        Assert.True(parsed.Magnitude.Enabled);
        Assert.Equal(0f, parsed.Magnitude.BaseSource.Data0);
        Assert.Equal(result, parsed.Result);
        Assert.Equal(eligible, parsed.EligibleResult);
        Assert.Equal(magnitude, parsed.MagnitudeResult);
    }

    [Fact]
    public void Resource_bounds_follow_successful_resolution_not_field_presence()
    {
        var schema = ModifyResourceSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>
        {
            ["delta"] = ActionArgValue.OfConst(2, "delta"),
            ["min_value"] = ActionArgValue.OfConst(0, "min_value"),
            ["max_1"] = ActionArgValue.OfConst(7, "max_1"),
            ["targetactorid"] = ActionArgValue.OfConst(42, "targetactorid")
        };
        var parsed = schema.ParseArgs(args, default);
        Assert.True(parsed.HasMinValue);
        Assert.True(parsed.HasMaxValue);
        Assert.Equal(0f, parsed.MinValue);
        Assert.Equal(7f, parsed.MaxValue);
        Assert.Equal(2f, parsed.Amount);
        Assert.Equal(42, parsed.TargetRequest.TargetActorId);

        args["min_value"] = ActionArgValue.OfString("invalid", "min_value");
        args["max_1"] = ActionArgValue.Of(NumericValueRef.PayloadField(920031), "max_1");
        parsed = schema.ParseArgs(args, default);
        Assert.False(parsed.HasMinValue);
        Assert.False(parsed.HasMaxValue);
        Assert.Equal(0f, parsed.MinValue);
        Assert.Equal(0f, parsed.MaxValue);
        args["max_1"] = ActionArgValue.Of(NumericValueRef.PayloadField(920031).WithFallback(3), "max_1");
        parsed = schema.ParseArgs(args, default);
        Assert.True(parsed.HasMaxValue);
        Assert.Equal(3f, parsed.MaxValue);
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        Assert.False(schema.TryValidateArgs(Array.Empty<KeyValuePair<string, ActionArgValue>>(), out _));
    }

    [Fact]
    public void Resource_consumption_and_conversion_keep_defaults_and_internal_message()
    {
        var args = new Dictionary<string, ActionArgValue>
        {
            ["cost"] = ActionArgValue.OfConst(4, "cost"),
            ["fail_message_key"] = ActionArgValue.OfString("ignored", "fail_message_key")
        };
        var consumed = ConsumeResourceSchema.Instance.ParseArgs(args, default);
        Assert.Equal(ResourceType.Mana, consumed.ResourceType);
        Assert.Equal(4f, consumed.Amount);
        Assert.Equal("not_enough_resource", consumed.FailMessageKey);
        Assert.True(ConsumeResourceSchema.Instance.TryValidateArgs(Array.Empty<KeyValuePair<string, ActionArgValue>>(), out _));

        args.Clear();
        args["resourceamount"] = ActionArgValue.OfConst(5, "resourceamount");
        args["type"] = ActionArgValue.OfConst((int)ResourceType.Energy, "type");
        var conversion = ConvertResourceToHealSchema.Instance.ParseArgs(args, default);
        Assert.Equal(ResourceType.Energy, conversion.ResourceType);
        Assert.Equal(5f, conversion.Amount);
        Assert.Equal(1f, conversion.HealRatio);
        Assert.Equal(0f, conversion.OutOfCombatSeconds);
        Assert.Equal((int)DamageReasonKind.Buff, conversion.ReasonKind);
        Assert.True(ConvertResourceToHealSchema.Instance.TryValidateArgs(args.ToArray(), out var error), error);
        Assert.False(ConvertResourceToHealSchema.Instance.TryValidateArgs(Array.Empty<KeyValuePair<string, ActionArgValue>>(), out _));
    }

    [Fact]
    public void Removal_defaults_and_multi_field_identity_keep_runtime_contract()
    {
        var args = new Dictionary<string, ActionArgValue>
        {
            ["id"] = ActionArgValue.OfConst(4, "id"),
            ["sourceid"] = ActionArgValue.OfConst(3, "sourceid"),
            ["tagid"] = ActionArgValue.OfConst(5, "tagid"),
            ["targetactorid"] = ActionArgValue.OfConst(42, "targetactorid")
        };
        var buff = RemoveBuffSchema.Instance.ParseArgs(args, default);
        Assert.Equal(4, buff.BuffId);
        Assert.Equal(3, buff.SourceActorId);
        Assert.Equal(5, buff.TagId);
        Assert.True(buff.RemoveAll);
        Assert.Equal(MobaExecutionEndReason.Dispelled, buff.Reason);
        Assert.Equal(42, buff.TargetRequest.TargetActorId);
        Assert.True(RemoveBuffSchema.Instance.TryValidateArgs(Array.Empty<KeyValuePair<string, ActionArgValue>>(), out _));

        var schema = RemoveShieldSchema.Instance;
        Assert.False(schema.TryValidateArgs(Array.Empty<KeyValuePair<string, ActionArgValue>>(), out var missing));
        Assert.Equal("remove_shield requires instance_id or shield_id.", missing);
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        args["shieldinstanceid"] = ActionArgValue.OfConst(8, "shieldinstanceid");
        var shield = schema.ParseArgs(args, default);
        Assert.Equal(4, shield.ShieldId);
        Assert.Equal(8, shield.InstanceId);
        Assert.True(shield.RemoveAll);
        Assert.Equal(42, shield.TargetRequest.TargetActorId);
        args.Remove("id");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
    }

    [Theory]
    [InlineData("value")]
    [InlineData("modifiervalue")]
    [InlineData("decay_factor")]
    [InlineData("missinghpratiocoefficient")]
    public void Damage_modifier_sources_preserve_aliases_and_formula_exclusion(string field)
    {
        var legacy = new KeyValuePair<string, ActionArgValue>(field, ActionArgValue.OfConst(0, field));
        var formula = new KeyValuePair<string, ActionArgValue>("magnitude_value", ActionArgValue.OfConst(2, "magnitude_value"));
        var schema = AdjustDamageNumberSchema.Instance;
        Assert.True(schema.TryValidateArgs(new[] { legacy }, out var legacyError), legacyError);
        Assert.True(schema.TryValidateArgs(new[] { formula }, out var formulaError), formulaError);
        Assert.False(schema.TryValidateArgs(new[] { legacy, formula }, out var conflict));
        Assert.Equal("adjust_damage_number magnitude inputs cannot be combined with value, repeat decay or missing-health inputs.", conflict);
        Assert.False(schema.TryValidateArgs(Array.Empty<KeyValuePair<string, ActionArgValue>>(), out var missing));
        Assert.Equal("adjust_damage_number requires value, repeat_target_decay_factor, or target_missing_hp_ratio_coefficient.", missing);
        var parsed = schema.ParseArgs(new Dictionary<string, ActionArgValue> { [field] = legacy.Value }, default);
        Assert.False(parsed.Magnitude.Enabled);
        Assert.True(parsed.RequireSkillRuntime);
        Assert.True(parsed.SkipFirstHit);
        Assert.Equal(1200000, parsed.TargetHitCountKeyBase);
        var fixedFormula = schema.ParseArgs(new Dictionary<string, ActionArgValue> { [formula.Key] = formula.Value }, default);
        Assert.True(fixedFormula.Magnitude.Enabled);
        Assert.Equal(2f, fixedFormula.Magnitude.BaseSource.Data0);
    }

    [Fact]
    public void Generated_optional_authoring_outputs_keep_runtime_presence_contract()
    {
        var skill = new KeyValuePair<string, ActionArgValue>("skill_id", ActionArgValue.OfConst(1, "skill_id"));
        var parameter = new KeyValuePair<string, ActionArgValue>("parameter", ActionArgValue.OfString("damage", "parameter"));
        var resource = new KeyValuePair<string, ActionArgValue>("resource_type", ActionArgValue.OfConst(2, "resource_type"));
        var amount = new KeyValuePair<string, ActionArgValue>("amount", ActionArgValue.OfConst(3, "amount"));
        var result = new KeyValuePair<string, ActionArgValue>("result", ActionArgValue.OfConst(0, "result"));
        Assert.False(SampleSkillParameterSchema.Instance.TryValidateArgs(new[] { skill, parameter }, out var missingSample));
        Assert.Equal("sample_skill_parameter is missing required parameter 'result'", missingSample);
        Assert.False(TryConsumeResourceSchema.Instance.TryValidateArgs(new[] { resource, amount }, out var missingPayment));
        Assert.Equal("try_consume_resource is missing required parameter 'result'", missingPayment);
        Assert.True(SampleSkillParameterSchema.Instance.TryValidateArgs(new[] { skill, parameter, result }, out var sampleError), sampleError);
        Assert.True(TryConsumeResourceSchema.Instance.TryValidateArgs(new[] { resource, amount, result }, out var paymentError), paymentError);
    }

    [Theory]
    [InlineData("duration_skill_level_parameter", " ")]
    [InlineData("birth_attributes", "[{\"attribute\":0,\"magnitude_terms\":[{\"value\":1}]}]")]
    [InlineData("birth_attributes", "[{\"attribute\":1,\"magnitude_terms\":[{\"type\":6,\"parameter\":\"\"}]}]")]
    [InlineData("birth_attributes", "[{\"attribute\":1,\"magnitude_terms\":[{\"value\":1}]},{\"attribute\":1,\"magnitude_terms\":[{\"value\":2}]}]")]
    public void Invalid_summon_parameterization_fails_schema_validation(string key, string json)
    {
        var args = new[]
        {
            new KeyValuePair<string, ActionArgValue>("summon_id", ActionArgValue.OfConst(1, "summon_id")),
            new KeyValuePair<string, ActionArgValue>(key, ActionArgValue.OfString(json, key))
        };
        Assert.False(SpawnSummonSchema.Instance.TryValidateArgs(args, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[{\"type\":99}]")]
    [InlineData("[{\"type\":256}]")]
    [InlineData("[{\"type\":2.5,\"attribute\":4}]")]
    [InlineData("[{\"type\":2,\"attribute\":99999}]")]
    [InlineData("[{\"type\":2,\"attribute\":4,\"source_role\":256}]")]
    [InlineData("[{\"type\":6,\"parameter\":\"\"}]")]
    [InlineData("[{\"type\":2,\"attribute\":0}]")]
    [InlineData("[{\"value\":1,\"unexpected\":2}]")]
    public void Invalid_terms_fail_schema_validation_before_execution(string json)
    {
        var args = new[] { new KeyValuePair<string, ActionArgValue>("magnitude_terms", ActionArgValue.OfString(json, "magnitude_terms")) };
        Assert.False(GiveDamageSchema.Instance.TryValidateArgs(args, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Ordered_terms_cannot_silently_mix_with_legacy_sources()
    {
        var args = new Dictionary<string, ActionArgValue>
        {
            ["magnitude_terms"] = ActionArgValue.OfString("[{\"type\":0,\"value\":10}]", "magnitude_terms"),
            ["magnitude_value"] = ActionArgValue.OfConst(99, "magnitude_value")
        };
        Assert.Throws<InvalidOperationException>(() => MobaEffectMagnitudeSchemaReader.Read(args, default, 0));
    }

    [Fact]
    public void Source_buff_output_is_independent_of_formula_enablement_and_terms()
    {
        var schema = SourceBuffSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>
        {
            ["buff_id"] = ActionArgValue.OfConst(7, "buff_id")
        };
        Assert.False(schema.ParseArgs(args, default).Magnitude.Enabled);

        var output = new BlackboardWriteTarget(1, 4, BlackboardKeyType.Float, "local");
        args["magnitude_result"] = ActionArgValue.OfBlackboardTarget(in output, "magnitude_result");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out var error), error);
        var parsed = schema.ParseArgs(args, default);
        Assert.Equal(output, parsed.MagnitudeResult);
        Assert.False(parsed.Magnitude.Enabled);
        Assert.False(MobaEffectMagnitudeSchemaReader.HasMagnitudeArgs(args.ToArray()));
        Assert.Equal(default(BlackboardWriteTarget), parsed.Magnitude.CaptureTarget);

        args["magnitude_terms"] = ActionArgValue.OfString("[{\"value\":5}]", "magnitude_terms");
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error), error);
        parsed = schema.ParseArgs(args, default);
        Assert.True(parsed.Magnitude.Enabled);
        Assert.Equal(output, parsed.MagnitudeResult);
        Assert.Equal(5f, Assert.Single(parsed.Magnitude.Terms).BaseSource.Data0);

        args["MAGNITUDE_VALUE"] = ActionArgValue.OfConst(7, "MAGNITUDE_VALUE");
        Assert.False(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Equal("magnitude_terms cannot be mixed with legacy magnitude sources.", error);
        var exception = Assert.Throws<InvalidOperationException>(() => schema.ParseArgs(args, default));
        Assert.Equal(error, exception.Message);
    }

    [Theory]
    [InlineData("magnitude_evaluation", true)]
    [InlineData("magnitude_evaluation_policy", false)]
    [InlineData("MAGNITUDE_EVALUATION", false)]
    [InlineData("magnitude_unregistered", false)]
    public void Heal_terms_validate_canonical_metadata_without_admitting_legacy_keys(string key, bool accepted)
    {
        var schema = HealSchema.Instance;
        var args = new Dictionary<string, ActionArgValue>
        {
            ["amount"] = ActionArgValue.OfConst(11, "amount"),
            ["magnitude_terms"] = ActionArgValue.OfString("[{\"value\":5}]", "magnitude_terms"),
            [key] = ActionArgValue.OfConst((int)MobaEffectEvaluationPolicy.Snapshot, key)
        };
        Assert.Equal(accepted, schema.TryValidateArgs(args.ToArray(), out var error));
        if (!accepted)
        {
            Assert.Equal(key is "magnitude_unregistered" or "magnitude_evaluation_policy"
                ? $"heal has an unknown magnitude parameter '{key}'."
                : "magnitude_terms cannot be mixed with legacy magnitude sources.", error);
            return;
        }

        var parsed = schema.ParseArgs(args, default);
        Assert.Equal(11f, parsed.Amount);
        Assert.Equal(MobaEffectEvaluationPolicy.Snapshot, parsed.Magnitude.EvaluationPolicy);
        Assert.Equal(5f, Assert.Single(parsed.Magnitude.Terms).BaseSource.Data0);
        Assert.Equal(0f, parsed.Magnitude.BaseSource.Data0);
    }

    [Fact]
    public void Named_curves_preserve_canonical_case_insensitivity_and_stop_at_the_first_gap()
    {
        var args = new Dictionary<string, ActionArgValue>
        {
            ["magnitude_type"] = ActionArgValue.OfConst((int)MagnitudeSourceType.Scalable, "magnitude_type"),
            ["magnitude_curve_0"] = ActionArgValue.OfConst(2, "magnitude_curve_0"),
            ["MAGNITUDE_CURVE_1"] = ActionArgValue.OfConst(3, "MAGNITUDE_CURVE_1"),
            ["magnitude_curve_3"] = ActionArgValue.OfConst(5, "magnitude_curve_3")
        };
        var spec = MobaEffectMagnitudeSchemaReader.Read(args, default, 0);
        Assert.Equal(new[] { 2f, 3f }, spec.BaseSource.CurveData);

        args.Remove("magnitude_curve_3");
        args["magnitude_curve_02"] = ActionArgValue.OfConst(99, "magnitude_curve_02");
        for (var index = 2; index <= 32; index++)
        {
            var key = $"magnitude_curve_{index}";
            args[key] = ActionArgValue.OfConst(index + 2, key);
        }

        Assert.Equal(Enumerable.Range(2, 32).Select(value => (float)value),
            MobaEffectMagnitudeSchemaReader.Read(args, default, 0).BaseSource.CurveData);
    }

    [Theory]
    [MemberData(nameof(RetiredMagnitudeKeys))]
    public void Retired_magnitude_keys_are_rejected_and_do_not_enable_formula(string key)
    {
        var args = new Dictionary<string, ActionArgValue> { [key] = ActionArgValue.OfConst(5, key) };
        var schema = GiveDamageSchema.Instance;
        var expected = $"give_damage has an unknown magnitude parameter '{key}'.";
        Assert.False(schema.TryValidateArgs(args.ToArray(), out var error));
        Assert.Equal(expected, error);
        Assert.Equal(expected, MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(schema.ConfigActionName)(args.Keys));
        Assert.False(schema.ParseArgs(args, default).Magnitude.Enabled);
    }

    public static IEnumerable<object[]> RetiredMagnitudeKeys()
    {
        foreach (var suffix in new[] { "role", "evaluation_policy", "capture_target" })
            yield return new object[] { "magnitude_" + suffix };
        foreach (var prefix in new[] { "magnitude_", "magnitude_secondary_" })
        {
            foreach (var suffix in new[] { "source_type", "base_value", "attribute_type", "decay_type" })
                yield return new object[] { prefix + suffix };
            for (var index = 0; index < 32; index++)
                yield return new object[] { prefix + "curve" + index };
        }
    }

    [Fact]
    public void Ordered_terms_sum_before_returning_one_magnitude_and_preserve_snapshot_capture()
    {
        var args = new Dictionary<string, ActionArgValue>
        {
            ["magnitude_terms"] = ActionArgValue.OfString("[{\"type\":0,\"value\":20,\"coefficient\":2},{\"type\":0,\"value\":60},{\"type\":0,\"value\":25}]", "magnitude_terms"),
            ["magnitude_evaluation"] = ActionArgValue.OfConst(1, "magnitude_evaluation")
        };
        var spec = MobaEffectMagnitudeSchemaReader.Read(args, default, 0);
        Assert.True(AbilityKit.Demo.Moba.Services.Combat.Magnitude.MobaEffectMagnitudeResolver.TryEvaluate(
            spec, default, default, 0, 0, 0, default, out var value, out var capture, out var failure), failure);
        Assert.Equal(125, value);
        Assert.True(capture.IsValid);
        Assert.True(AbilityKit.Demo.Moba.Services.Combat.Magnitude.MobaEffectMagnitudeResolver.TryEvaluate(
            spec, default, default, 0, 0, 0, capture, out var frozen, out _, out failure), failure);
        Assert.Equal(value, frozen);
    }

    [Fact]
    public void Skill_parameter_action_args_map_to_typed_magnitude_spec()
    {
        var args = new Dictionary<string, ActionArgValue>(StringComparer.OrdinalIgnoreCase)
        {
            ["magnitude_type"] = ActionArgValue.OfConst((int)MagnitudeSourceType.SkillLevelParameter, "magnitude_type"),
            ["magnitude_parameter"] = ActionArgValue.OfString("damage", "magnitude_parameter"),
            ["magnitude_coefficient"] = ActionArgValue.OfConst(1.5, "magnitude_coefficient")
        };

        var ctx = default(ExecCtx<IWorldResolver>);
        var spec = MobaEffectMagnitudeSchemaReader.Read(args, in ctx, fallbackValue: 9f);

        Assert.True(spec.Enabled);
        Assert.Equal(MagnitudeSourceType.SkillLevelParameter, spec.BaseSource.Type);
        Assert.Equal(1.5f, spec.BaseSource.Coefficient);
        Assert.Equal("damage", spec.BaseSkillLevelParameter);
    }

    [Fact]
    public void Hero_level_skill_parameter_maps_to_a_named_growth_column()
    {
        var args = new Dictionary<string, ActionArgValue>(StringComparer.OrdinalIgnoreCase)
        {
            ["magnitude_type"] = ActionArgValue.OfConst((int)MagnitudeSourceType.HeroLevelSkillParameter, "magnitude_type"),
            ["magnitude_parameter"] = ActionArgValue.OfString("SummonHealth", "magnitude_parameter"),
            ["magnitude_coefficient"] = ActionArgValue.OfConst(0.5, "magnitude_coefficient")
        };

        var ctx = default(ExecCtx<IWorldResolver>);
        var spec = MobaEffectMagnitudeSchemaReader.Read(args, in ctx, fallbackValue: 9f);

        Assert.Equal(MagnitudeSourceType.HeroLevelSkillParameter, spec.BaseSource.Type);
        Assert.Equal(0.5f, spec.BaseSource.Coefficient);
        Assert.Equal("SummonHealth", spec.BaseSkillLevelParameter);
    }

    [Fact]
    public void Skill_parameter_name_is_rejected_for_a_different_source_type()
    {
        var args = new Dictionary<string, ActionArgValue>(StringComparer.OrdinalIgnoreCase)
        {
            ["magnitude_type"] = ActionArgValue.OfConst((int)MagnitudeSourceType.Fixed, "magnitude_type"),
            ["magnitude_parameter"] = ActionArgValue.OfString("damage", "magnitude_parameter")
        };

        var ctx = default(ExecCtx<IWorldResolver>);
        var error = Assert.Throws<InvalidOperationException>(
            () => MobaEffectMagnitudeSchemaReader.Read(args, in ctx, fallbackValue: 9f));

        Assert.Contains("supplies a skill level parameter", error.Message);
    }

    [Fact]
    public void Empty_skill_parameter_name_is_rejected()
    {
        var args = new Dictionary<string, ActionArgValue>(StringComparer.OrdinalIgnoreCase)
        {
            ["magnitude_type"] = ActionArgValue.OfConst((int)MagnitudeSourceType.SkillLevelParameter, "magnitude_type"),
            ["magnitude_parameter"] = ActionArgValue.OfString("  ", "magnitude_parameter")
        };

        var ctx = default(ExecCtx<IWorldResolver>);
        var error = Assert.Throws<InvalidOperationException>(
            () => MobaEffectMagnitudeSchemaReader.Read(args, in ctx, fallbackValue: 9f));

        Assert.Contains("non-empty", error.Message);
    }

    [Fact]
    public void Fixed_literal_and_context_float_action_args_keep_existing_mapping()
    {
        var fixedArgs = new Dictionary<string, ActionArgValue>(StringComparer.OrdinalIgnoreCase)
        {
            ["magnitude_type"] = ActionArgValue.OfConst((int)MagnitudeSourceType.Fixed, "magnitude_type"),
            ["magnitude_value"] = ActionArgValue.OfConst(27, "magnitude_value")
        };
        var contextArgs = new Dictionary<string, ActionArgValue>(StringComparer.OrdinalIgnoreCase)
        {
            ["magnitude_type"] = ActionArgValue.OfConst((int)MagnitudeSourceType.ContextFloat, "magnitude_type"),
            ["magnitude_context_key"] = ActionArgValue.OfString("legacy:key", "magnitude_context_key"),
            ["magnitude_value"] = ActionArgValue.OfConst(12, "magnitude_value"),
            ["magnitude_coefficient"] = ActionArgValue.OfConst(3, "magnitude_coefficient")
        };

        var ctx = default(ExecCtx<IWorldResolver>);
        var fixedSpec = MobaEffectMagnitudeSchemaReader.Read(fixedArgs, in ctx, fallbackValue: 9f);
        var contextSpec = MobaEffectMagnitudeSchemaReader.Read(contextArgs, in ctx, fallbackValue: 9f);

        Assert.Equal(MagnitudeSourceType.Fixed, fixedSpec.BaseSource.Type);
        Assert.Equal(27f, fixedSpec.BaseSource.Data0);
        Assert.Equal(MagnitudeSourceType.ContextFloat, contextSpec.BaseSource.Type);
        Assert.Equal("legacy:key", contextSpec.BaseSource.ContextFloatKey);
        Assert.Equal(12f, contextSpec.BaseSource.Data0);
        Assert.Equal(3f, contextSpec.BaseSource.Coefficient);
    }
}
