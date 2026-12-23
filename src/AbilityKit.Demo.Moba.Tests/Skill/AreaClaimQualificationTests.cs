using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Triggering.Variables.Numeric;
using AbilityKit.Triggering.Runtime.Plan;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Skill;

public sealed class AreaClaimQualificationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(127)]
    public void Area_and_pattern_schemas_preserve_explicit_claim_selection(int mask)
    {
        var args = new Dictionary<string,ActionArgValue>
        {
            ["area_id"]=ActionArgValue.OfConst(4001,"area_id"),
            ["claim_unit_sub_type_mask"]=ActionArgValue.OfConst(mask,"claim_unit_sub_type_mask")
        };
        var array=args.ToArray();
        Assert.True(SpawnAreaSchema.Instance.TryValidateArgs(array,out var error),error);
        Assert.True(SpawnAreaBatchSchema.Instance.TryValidateArgs(array,out error),error);
        Assert.True(SpawnAreaPatternSchema.Instance.TryValidateArgs(array,out error),error);
        Assert.Equal(mask,SpawnAreaSchema.Instance.ParseArgs(args,default).ClaimUnitSubTypeMask);
        var batch=SpawnAreaBatchSchema.Instance.ParseArgs(args,default);
        Assert.Equal(mask,batch.ClaimUnitSubTypeMask);
        Assert.Equal(mask,batch.ToAreaArgs(1,1,false).ClaimUnitSubTypeMask);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(128)]
    [InlineData(1.5)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Invalid_claim_masks_fail_both_authoring_and_runtime_parse(double mask)
    {
        var args = new Dictionary<string,ActionArgValue>
        {
            ["area_id"]=ActionArgValue.OfConst(4001,"area_id"),
            ["claim_unit_sub_type_mask"]=ActionArgValue.OfConst(mask,"claim_unit_sub_type_mask")
        };
        Assert.False(SpawnAreaSchema.Instance.TryValidateArgs(args.ToArray(),out _));
        Assert.False(SpawnAreaBatchSchema.Instance.TryValidateArgs(args.ToArray(),out _));
        Assert.False(SpawnAreaPatternSchema.Instance.TryValidateArgs(args.ToArray(),out _));
        Assert.ThrowsAny<Exception>(()=>SpawnAreaSchema.Instance.ParseArgs(args,default));
        Assert.ThrowsAny<Exception>(()=>SpawnAreaBatchSchema.Instance.ParseArgs(args,default));
    }

    [Theory]
    [InlineData("claim_unit_sub_type_mask", false)]
    [InlineData("CLAIM_UNIT_SUB_TYPE_MASK", true)]
    [InlineData("claim_unit_sub_type_mask_0", true)]
    public void Claim_mask_validation_preserves_numeric_references_and_ordinal_keys(string key, bool acceptsInvalid)
    {
        const string errorMessage = "claim_unit_sub_type_mask must be an integer selecting only defined UnitSubType bits.";
        var identity = new KeyValuePair<string, ActionArgValue>("area_id", ActionArgValue.OfConst(1, "area_id"));
        var schemas = new Func<KeyValuePair<string, ActionArgValue>[], string>[]
        {
            args => SpawnAreaSchema.Instance.TryValidateArgs(args, out var error) ? null : error,
            args => SpawnAreaBatchSchema.Instance.TryValidateArgs(args, out var error) ? null : error,
            args => SpawnAreaPatternSchema.Instance.TryValidateArgs(args, out var error) ? null : error
        };
        var dynamicValue = new KeyValuePair<string, ActionArgValue>(key, ActionArgValue.Of(NumericValueRef.Blackboard(1, 2), key));
        var invalidNumber = new KeyValuePair<string, ActionArgValue>(key, ActionArgValue.OfConst(-1, key));
        var invalidText = new KeyValuePair<string, ActionArgValue>(key, ActionArgValue.OfString("1", key));
        foreach (var validate in schemas)
        {
            Assert.Null(validate(new[] { identity }));
            Assert.Null(validate(new[] { identity, dynamicValue }));
            Assert.Equal(acceptsInvalid ? null : errorMessage, validate(new[] { identity, invalidNumber }));
            Assert.Equal(acceptsInvalid ? null : errorMessage, validate(new[] { identity, invalidText }));
        }
        foreach (var action in new[] { "spawn_area", "spawn_area_batch", "spawn_area_pattern" })
        {
            var validate = MobaGeneratedPlanActionValidationCatalog.GetNumericConstantValidator(action);
            Assert.NotNull(validate);
            Assert.Equal(acceptsInvalid ? null : errorMessage, validate(new[] { invalidNumber }));
        }
    }
}
