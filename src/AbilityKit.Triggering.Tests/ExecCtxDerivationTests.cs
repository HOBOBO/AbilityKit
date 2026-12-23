using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Collections;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Payload;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Variables.Numeric;
using AbilityKit.Triggering.Variables.Numeric.Expression;
using Xunit;

namespace AbilityKit.Triggering.Tests;

public sealed class ExecCtxDerivationTests
{
    [Fact]
    public void Scope_derivation_preserves_every_unmodified_field_and_allows_explicit_null()
    {
        using var collections = new TriggerCollectionStore();
        using var replacementCollections = new TriggerCollectionStore();
        var source = CreateContext(collections);
        var replacementBoards = new OwnerBlackboardStore().GetOrCreate(2);
        var replacementContext = new object();

        var owner = source.WithBlackboards(replacementBoards);
        Assert.Same(replacementBoards, owner.Blackboards);
        AssertPreserved(in source, in owner, nameof(source.Blackboards));

        var scoped = owner.WithExecutionScope(replacementContext, replacementBoards, replacementCollections);
        Assert.Same(replacementContext, scoped.Context);
        Assert.Same(replacementBoards, scoped.Blackboards);
        Assert.Same(replacementCollections, scoped.Collections);
        AssertPreserved(in owner, in scoped, nameof(owner.Context), nameof(owner.Collections));

        var cleared = scoped.WithExecutionScope(null!, null!, null!);
        Assert.Null(cleared.Context);
        Assert.Null(cleared.Blackboards);
        Assert.Null(cleared.Collections);
        AssertPreserved(in scoped, in cleared, nameof(scoped.Context), nameof(scoped.Blackboards), nameof(scoped.Collections));
        Assert.NotNull(source.Blackboards);
        Assert.Same(collections, source.Collections);
    }

    [Fact]
    public void Exact_context_cast_preserves_services_and_rejects_different_generic_types()
    {
        using var collections = new TriggerCollectionStore();
        var source = CreateContext(collections);
        Assert.True(ExecCtxTypeHelper<object>.TryCast<object, object>(in source, out var cast));
        AssertPreserved(in source, in cast);
        Assert.False(ExecCtxTypeHelper<object>.TryCast<object, string>(in source, out var rejected));
        Assert.Equal(default, rejected);

        var value = default(ExecCtx<int>).WithExecutionScope(42, null!, null!);
        Assert.True(ExecCtxTypeHelper<int>.TryCast<int, int>(in value, out var valueCast));
        Assert.Equal(42, valueCast.Context);
        Assert.False(ExecCtxTypeHelper<int>.TryCast<int, object>(in value, out _));
    }

    private static ExecCtx<object> CreateContext(ITriggerCollectionResolver collections)
        => new(new object(), new EventBus(), new FunctionRegistry(), new ActionRegistry(),
            new OwnerBlackboardStore().GetOrCreate(1), new PayloadAccessorRegistry(),
            new StronglyTypedPayloadAccessorRegistry(), new IdNameRegistry(), new NumericVarDomainRegistry(),
            new NumericRpnFunctionRegistry(), new ExecPolicy(true, 16, 32), new ExecutionControl(),
            new UnusedFlatScheduler(), collections, new FixedRandom(), new TriggerExecutionScheduler());

    private static void AssertPreserved(in ExecCtx<object> source, in ExecCtx<object> derived, params string[] replaced)
    {
        foreach (var field in typeof(ExecCtx<object>).GetFields())
        {
            if (replaced.Contains(field.Name)) continue;
            var expected = field.GetValue(source);
            Assert.NotNull(expected);
            if (field.FieldType.IsValueType) Assert.Equal(expected, field.GetValue(derived));
            else Assert.Same(expected, field.GetValue(derived));
        }
    }

    private sealed class FixedRandom : ITriggerRandomSource
    {
        public float NextFloat01() => 0.5f;
    }

    private sealed class UnusedFlatScheduler : IFlatActionScheduler
    {
        public IFlatActionScheduleGroup BindPlan(int triggerId, object owner, ReadOnlySpan<ActionCallPlan> actions)
            => throw new NotSupportedException();
    }
}
