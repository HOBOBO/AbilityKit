using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Payload;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Triggering;

public sealed class MobaSharedShieldSchemaTests
{
    [Fact]
    public void Required_identity_checks_alias_presence_and_preserves_diagnostics()
    {
        AssertRequiredIdentity(JoinSharedShieldSchema.Instance, "join_shared_shield", "pool_id", "poolid");
        AssertRequiredIdentity(LeaveSharedShieldSchema.Instance, "leave_shared_shield", "pool_id", "poolid");
        AssertRequiredIdentity(RemoveSharedShieldSchema.Instance, "remove_shared_shield", "pool_id", "poolid");
        AssertRequiredIdentity(TransferShieldSchema.Instance, "transfer_shield", "instance_id", "shield_instance");
    }

    [Fact]
    public void Parse_preserves_fixed_point_conversion_and_accepts_undefined_transfer_policy()
    {
        var args = new Dictionary<string, ActionArgValue>
        {
            ["poolid"] = ActionArgValue.OfConst(12, "poolid"),
            ["weight"] = ActionArgValue.OfConst(0.1, "weight"),
            ["maxconsume"] = ActionArgValue.OfConst(0.2, "maxconsume"),
            ["shield_instance"] = ActionArgValue.OfConst(21, "shield_instance"),
            ["from_actor"] = ActionArgValue.OfConst(25, "from_actor"),
            ["policy"] = ActionArgValue.OfConst(99, "policy"),
            ["ratio"] = ActionArgValue.OfConst(0.3, "ratio"),
            ["targetactorid"] = ActionArgValue.OfConst(42, "targetactorid"),
        };

        var join = JoinSharedShieldSchema.Instance.ParseArgs(args, default);
        var leave = LeaveSharedShieldSchema.Instance.ParseArgs(args, default);
        var remove = RemoveSharedShieldSchema.Instance.ParseArgs(args, default);
        Assert.Equal((12, 12, 12), (join.PoolId, leave.PoolId, remove.PoolId));
        Assert.Equal(MobaResourceFixedConvert.ToFixed(0.1f).RawValue, join.Weight.RawValue);
        Assert.Equal(MobaResourceFixedConvert.ToFixed(0.2f).RawValue, join.MaxConsumeValue.RawValue);

        var transferSchema = TransferShieldSchema.Instance;
        Assert.True(transferSchema.TryValidateArgs(args.ToArray(), out var error), error);
        var transfer = transferSchema.ParseArgs(args, default);
        Assert.Equal((21, 25, (ShieldTransferPolicy)99), (transfer.InstanceId, transfer.SourceActorId, transfer.Policy));
        Assert.Equal(MobaResourceFixedConvert.ToFixed(0.3f).RawValue, transfer.Ratio.RawValue);
        foreach (var target in new[] { join.TargetRequest, leave.TargetRequest, transfer.TargetRequest })
        {
            Assert.Equal(MobaActionTargetSourceCode.ExplicitActor, target.SourceCode);
            Assert.Equal(42, target.TargetActorId);
        }
    }

    [Fact]
    public void Omitted_values_keep_defaults_and_target_reading_ignores_the_parse_payload()
    {
        var payloads = new PayloadAccessorRegistry();
        payloads.RegisterDoubleAccessor<SkillCastContext>(new SkillCastContextPayloadAccessor());
        var context = new ExecCtx<IWorldResolver>(null, null, null, null, null, payloads, null, null, null, default, default);
        var parseContext = new TriggerActionParseContext(new SkillCastContext { TargetActorId = 42 });
        var args = new Dictionary<string, ActionArgValue>
        {
            ["target_payload_field_id"] = ActionArgValue.OfConst(
                SkillRulePayloadFields.FieldId(SkillRulePayloadFields.TargetActorId), "target_payload_field_id"),
        };

        var explicitPayload = MobaActionTargetSchemaReader.Read(args, context, in parseContext);
        Assert.Equal(42, explicitPayload.TargetPayloadActorId);
        var join = JoinSharedShieldSchema.Instance.ParseArgs(args, context, in parseContext);
        var leave = LeaveSharedShieldSchema.Instance.ParseArgs(args, context, in parseContext);
        var transfer = TransferShieldSchema.Instance.ParseArgs(args, context, in parseContext);
        var remove = RemoveSharedShieldSchema.Instance.ParseArgs(args, context);
        Assert.Equal((0, 0, 0, 0, 0), (join.PoolId, leave.PoolId, remove.PoolId, transfer.InstanceId, transfer.SourceActorId));
        Assert.Equal(MobaResourceFixedConvert.ToFixed(1f).RawValue, join.Weight.RawValue);
        Assert.Equal(0L, join.MaxConsumeValue.RawValue);
        Assert.Equal(ShieldTransferPolicy.MoveRemaining, transfer.Policy);
        Assert.Equal(MobaResourceFixedConvert.ToFixed(1f).RawValue, transfer.Ratio.RawValue);
        foreach (var target in new[] { join.TargetRequest, leave.TargetRequest, transfer.TargetRequest })
        {
            Assert.Equal(0, target.TargetPayloadActorId);
            Assert.Equal(MobaActionTargetSourceCode.ContextTarget, target.SourceCode);
        }
    }

    private static void AssertRequiredIdentity<TArgs>(
        MobaPlanActionSchemaBase<TArgs> schema, string actionName, string canonicalName, string alias)
    {
        Assert.Equal(actionName, schema.ConfigActionName);
        Assert.Equal(TriggeringConstants.GetActionId(actionName), schema.ActionId);
        Assert.False(schema.TryValidateArgs(Array.Empty<KeyValuePair<string, ActionArgValue>>(), out var error));
        Assert.Equal($"{actionName} is missing required parameter '{canonicalName}'", error);
        var args = new Dictionary<string, ActionArgValue> { [alias] = ActionArgValue.OfString("not numeric", alias) };
        Assert.True(schema.TryValidateArgs(args.ToArray(), out error));
        Assert.Null(error);
    }
}
