using AbilityKit.Context;
using Xunit;

namespace AbilityKit.Context.Tests;

[CollectionDefinition(nameof(ContextQueryTests), DisableParallelization = true)]
public sealed class ContextQueryCollection;

[Collection(nameof(ContextQueryTests))]
public sealed class ContextQueryTests
{
    [Fact]
    public void Query_combines_presence_filters_before_running_predicates_in_order()
    {
        var registry = new ContextRegistry();
        var first = registry.Create().With(new ValueProperty(1)).Build();
        registry.Create().With(new ValueProperty(9)).With(new ExcludedProperty()).Build();
        registry.Create().Build();
        var last = registry.Create().With(new ValueProperty(2)).Build();
        var calls = new List<(long Id, string Stage)>();

        var query = registry.Query().CreateQuery()
            .Where(id => { calls.Add((id, "id")); return id != first; })
            .Without<ExcludedProperty>()
            .Where<ValueProperty>((id, value) => { calls.Add((id, "value")); return value.Value == 2; })
            .With<ValueProperty>()
            .With<ValueProperty>();

        var result = query.Execute();

        Assert.Equal(new[] { (first, "id"), (last, "id"), (last, "value") }, calls);
        registry.Remove<ValueProperty>(last);
        Assert.Equal(new[] { last }, result);
    }

    [Fact]
    public void Query_freezes_candidates_and_predicate_list_but_typed_predicates_read_live_values()
    {
        var registry = new ContextRegistry();
        var first = registry.Create().With(new ValueProperty(1)).Build();
        var second = registry.Create().With(new ValueProperty(2)).Build();
        var calls = new List<long>();
        var changed = false;
        var query = registry.Query().CreateQuery().With<ValueProperty>();
        query.Where(id =>
        {
            calls.Add(id);
            if (id == first && !changed)
            {
                changed = true;
                registry.Remove<ValueProperty>(second);
                registry.Create().With(new ValueProperty(3)).Build();
                query.Where(_ => false);
            }
            return true;
        }).Where<ValueProperty>((_, value) => value.Value > 0);

        Assert.Equal(new[] { first }, query.Execute());
        Assert.Equal(new[] { first, second }, calls);
        Assert.Empty(query.Execute());
    }

    [Fact]
    public void Selective_query_allocation_does_not_scale_with_unmatched_entities()
    {
        var registry = new ContextRegistry();
        for (var index = 0; index < 256; index++)
        {
            registry.Create().With(new ValueProperty(index)).With(new ExcludedProperty()).Build();
        }
        var expected = registry.Create().With(new ValueProperty(256)).Build();
        var query = registry.Query().CreateQuery().With<ValueProperty>().Without<ExcludedProperty>();
        Assert.Equal(expected, Assert.Single(query.Execute()));

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var iteration = 0; iteration < 32; iteration++)
        {
            query.Execute();
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.InRange(allocated, 0, 4096);
    }

    private sealed class ValueProperty(int value) : IProperty
    {
        public int TypeId => PropertyTypeRegistry.Instance.Register<ValueProperty>().Id;
        public int Value { get; } = value;
    }

    private sealed class ExcludedProperty : IProperty
    {
        public int TypeId => PropertyTypeRegistry.Instance.Register<ExcludedProperty>().Id;
    }
}
