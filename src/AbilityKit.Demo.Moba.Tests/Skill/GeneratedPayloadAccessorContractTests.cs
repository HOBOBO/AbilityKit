using System.Reflection;
using AbilityKit.Demo.Moba.Events.Buff;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Pipeline;
using AbilityKit.Triggering.Payload;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Skill;

public sealed class GeneratedPayloadAccessorContractTests
{
    [Fact]
    public void Numeric_read_support_distinguishes_static_dynamic_and_unknown_payloads()
    {
        var skillId = SkillRulePayloadFields.FieldId("skill.id");
        var dynamicId = SkillRulePayloadFields.FieldId("skill.param.unconfigured_probe");
        var damageId = MobaBattlePayloadFields.FieldId("damage_value");
        var support = new MobaPayloadReadSupport(null);
        Assert.True(support.TryGetSupport(typeof(SkillCastContext), skillId,
            MobaPayloadFieldReadKind.Int, out var supported) && supported);
        Assert.False(support.TryGetSupport(typeof(SkillCastContext), dynamicId,
            MobaPayloadFieldReadKind.Double, out _));
        Assert.True(support.TryGetSupport(typeof(DamageResult), damageId,
            MobaPayloadFieldReadKind.Double, out supported) && supported);
        Assert.True(support.TryGetSupport(typeof(DamageResult), damageId,
            MobaPayloadFieldReadKind.Int, out supported) && !supported);
        Assert.False(support.TryGetSupport(typeof(UndeclaredPipelineContext), damageId,
            MobaPayloadFieldReadKind.Double, out _));
    }

    [Fact]
    public void SkillCastAccessor_DeclaredFieldsMatchFixedReadersAndLegacyIds()
    {
        var accessor = new SkillCastContextPayloadAccessor();
        var context = new SkillCastContext { SkillId = 17, SkillSlot = 2, SkillLevel = 0, CasterActorId = 41, TargetActorId = 42 };
        var expected = new Dictionary<string, int>
        {
            ["skill.id"] = 17, ["skill.slot"] = 2, ["skill.level"] = 1,
            ["caster.actor_id"] = 41, ["target.actor_id"] = 42
        };
        Assert.Equal(expected.Keys.OrderBy(path => path), SkillCastContextPayloadAccessor.DeclaredPayloadFields.Select(field => field.Path).OrderBy(path => path));
        foreach (var field in SkillCastContextPayloadAccessor.DeclaredPayloadFields)
        foreach (var id in new[] { field.Id, SkillRulePayloadFields.LegacyFieldId(field.Path) })
        {
            Assert.True(SkillCastContextPayloadAccessor.SupportsField(id));
            Assert.True(accessor.TryGet(in context, id, out int integer));
            Assert.Equal(expected[field.Path], integer);
            Assert.True(accessor.TryGet(in context, id, out double number));
            Assert.Equal((double)integer, number);
        }
    }

    [Fact]
    public void SkillPipelineAccessor_SupportsEveryDeclaredCurrentAndLegacyField()
    {
        foreach (var fieldName in GetConstantFieldValues(typeof(SkillRulePayloadFields)))
        {
            Assert.True(SkillPipelineContextPayloadAccessor.SupportsField(SkillRulePayloadFields.FieldId(fieldName)));
            Assert.True(SkillPipelineContextPayloadAccessor.SupportsField(SkillRulePayloadFields.LegacyFieldId(fieldName)));
        }
    }

    [Fact]
    public void BattlePayloadCatalog_RecognizesEveryDeclaredField()
    {
        var accessors = typeof(MobaBattlePayloadFields).Assembly.GetTypes()
            .SelectMany(type => type.GetCustomAttributes<GeneratePayloadAccessorAttribute>())
            .Where(attribute => attribute.FieldCatalogType == typeof(MobaBattlePayloadFields))
            .Select(attribute => attribute.PayloadType).Distinct().ToArray();
        foreach (var fieldName in GetConstantFieldValues(typeof(MobaBattlePayloadFields)))
        {
            Assert.Contains(accessors, payload => MobaGeneratedPayloadAccessorManifest.TryGetReadSupport(payload,
                MobaBattlePayloadFields.FieldId(fieldName), false, out var supported) && supported);
        }
    }

    [Fact]
    public void Object_payload_reader_does_not_infer_numeric_fields_from_CLR_members()
    {
        var registry = new PayloadAccessorRegistry();
        MobaGeneratedPayloadAccessorManifest.Register(registry);
        var accessor = new MobaObjectPayloadAccessor(registry);
        accessor.Register();
        var lookalike = new UndeclaredPipelineContext();
        var hit = new MobaMotionHitArgs { TargetActorId = 42 };
        var landing = new MobaMotionLandingArgs { TargetActorId = 43 };
        object[] payloads =
        {
            new BuffEventArgs { TargetActorId = 41 }, hit, landing,
            lookalike, EffectContextWrapper.Wrap(lookalike), null!
        };
        foreach (var payload in payloads)
        foreach (var path in new[] { "damage_value", "reason_kind", "reason_param", "attacker_actor_id", "target_actor_id" })
        {
            var fieldId = MobaBattlePayloadFields.FieldId(path);
            Assert.False(accessor.TryGet(in payload, fieldId, out int integer));
            Assert.Equal(0, integer);
            Assert.False(accessor.TryGet(in payload, fieldId, out double number));
            Assert.Equal(0d, number);
            Assert.False(registry.TryGetInt(in payload, fieldId, out integer));
            Assert.Equal(0, integer);
            Assert.False(registry.TryGetDouble(in payload, fieldId, out number));
            Assert.Equal(0d, number);
            Assert.False(registry.TryGetInt<object>(in payload, fieldId, out _));
            Assert.False(registry.TryGetDouble<object>(in payload, fieldId, out _));
        }
        Assert.True(hit.TryGetTargetActorId(out var hitTarget));
        Assert.Equal(42, hitTarget);
        Assert.True(landing.TryGetTargetActorId(out var landingTarget));
        Assert.Equal(43, landingTarget);
    }

    private sealed class UndeclaredPipelineContext : AAbilityPipelineContext
    {
        public double Value => throw new InvalidOperationException("Undeclared getter must not be called.");
        public int ReasonKind => throw new InvalidOperationException("Undeclared getter must not be called.");
        public int ReasonParam => throw new InvalidOperationException("Undeclared getter must not be called.");
        public int AttackerActorId => throw new InvalidOperationException("Undeclared getter must not be called.");
        public int TargetActorId => throw new InvalidOperationException("Undeclared getter must not be called.");
    }

    [Fact]
    public void Wrapped_payload_reader_reuses_registered_instances_without_type_specific_dispatch()
    {
        var first = new PayloadAccessorRegistry();
        var second = new PayloadAccessorRegistry();
        var firstReader = new TestInstanceReader(11);
        var secondReader = new TestInstanceReader(29);
        first.RegisterIntAccessor<UndeclaredPipelineContext>(firstReader);
        first.RegisterDoubleAccessor<UndeclaredPipelineContext>(firstReader);
        second.RegisterIntAccessor<UndeclaredPipelineContext>(secondReader);
        second.RegisterDoubleAccessor<UndeclaredPipelineContext>(secondReader);
        var firstObject = new MobaObjectPayloadAccessor(first);
        var secondObject = new MobaObjectPayloadAccessor(second);
        firstObject.Register();
        secondObject.Register();
        var payload = new UndeclaredPipelineContext();
        object wrapped = EffectContextWrapper.Wrap(payload);
        Assert.True(first.TryGetInt(in payload, 1, out var integer));
        Assert.Equal(11, integer);
        Assert.True(firstObject.TryGet(in wrapped, 1, out integer));
        Assert.Equal(11, integer);
        Assert.True(second.TryGetInt(in wrapped, 1, out integer));
        Assert.Equal(29, integer);
        Assert.True(firstObject.TryGet(in wrapped, 1, out double number));
        Assert.Equal(11.5, number);
        Assert.True(second.TryGetDouble(in wrapped, 1, out number));
        Assert.Equal(29.5, number);
        Assert.False(firstObject.TryGet(in wrapped, 99, out integer));
        Assert.Equal(0, integer);
        Assert.False(firstObject.TryGet(in wrapped, 99, out number));
        Assert.Equal(0, number);
        Assert.False(first.TryIsFieldSupported(typeof(object), 1, out _));
        Assert.False(first.TryGetExactInt(new object(), 1, out _, out var handled));
        Assert.False(handled);
        Assert.False(first.TryGetExactDouble(payload, 99, out _, out handled));
        Assert.True(handled);
        object unknown = new object();
        Assert.False(first.TryGetInt(in unknown, 1, out _));
        Assert.False(first.TryGetDouble(in unknown, 1, out _));
    }

    private sealed class TestInstanceReader : IPayloadIntAccessor<UndeclaredPipelineContext>, IPayloadDoubleAccessor<UndeclaredPipelineContext>
    {
        private readonly int _value;

        public TestInstanceReader(int value) => _value = value;

        public bool TryGet(in UndeclaredPipelineContext args, int fieldId, out int value)
        {
            value = fieldId == 1 ? _value : 0;
            return fieldId == 1;
        }

        public bool TryGet(in UndeclaredPipelineContext args, int fieldId, out double value)
        {
            value = fieldId == 1 ? _value + 0.5 : 0;
            return fieldId == 1;
        }
    }

    private static IEnumerable<string> GetConstantFieldValues(Type catalogType)
    {
        return catalogType
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && !field.IsInitOnly && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!);
    }
}
