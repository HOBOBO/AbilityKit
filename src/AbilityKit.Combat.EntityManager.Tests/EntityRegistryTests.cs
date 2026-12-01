using System;
using System.Collections.Generic;
using AbilityKit.Ability.Battle.EntityManager;
using Xunit;

namespace AbilityKit.Combat.EntityManager.Tests;

public sealed class EntityRegistryTests
{
    [Fact]
    public void Late_index_backfills_existing_ids_and_detaching_preserves_its_contents()
    {
        var registry = new EntityRegistry<int>();
        Assert.Null(registry.GetIndex<RecordingIndex>());
        Assert.Equal(2, registry.AddRange(new[] { 20, 10, 20 }));
        var index = new RecordingIndex();

        registry.AddIndex(index);

        Assert.Same(index, registry.GetIndex<RecordingIndex>());
        Assert.Equal(2, index.Added.Count);
        Assert.Contains(10, index.Added);
        Assert.Contains(20, index.Added);
        Assert.True(registry.RemoveIndex(index));
        Assert.Null(registry.GetIndex<RecordingIndex>());
        Assert.Equal(1, registry.RemoveRange(new[] { 20, 20, 30 }));
        Assert.Empty(index.Removed);
        Assert.Equal(2, index.Added.Count);
    }

    [Fact]
    public void Backfill_exception_propagates_and_leaves_index_attached()
    {
        var registry = new EntityRegistry<int>();
        registry.Add(1);
        var failure = new InvalidOperationException();
        var index = new RecordingIndex { AfterAdd = id => { if (id == 1) throw failure; } };

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => registry.AddIndex(index)));
        Assert.Same(index, registry.GetIndex<RecordingIndex>());
        Assert.True(registry.Add(2));
        Assert.Equal(new[] { 1, 2 }, index.Added);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Range_callback_failure_preserves_committed_items_and_stops_dispatch(bool adding)
    {
        var registry = new EntityRegistry<int>();
        var failure = new InvalidOperationException();
        var first = new RecordingIndex();
        var failing = new RecordingIndex();
        var last = new RecordingIndex();
        if (!adding) registry.AddRange(new[] { 1, 2, 3 });
        registry.AddIndex(first);
        registry.AddIndex(failing);
        registry.AddIndex(last);
        if (adding) failing.AfterAdd = FailAtSecond;
        else failing.AfterRemove = FailAtSecond;

        void ExecuteRange()
        {
            if (adding) registry.AddRange(new[] { 1, 2, 3 });
            else registry.RemoveRange(new[] { 1, 2, 3 });
        }

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(ExecuteRange));
        Assert.Equal(adding, registry.Contains(1));
        Assert.Equal(adding, registry.Contains(2));
        Assert.Equal(!adding, registry.Contains(3));
        Assert.False(adding ? registry.Add(2) : registry.Remove(2));
        Assert.Equal(new[] { 1, 2 }, adding ? first.Added : first.Removed);
        Assert.Equal(new[] { 1, 2 }, adding ? failing.Added : failing.Removed);
        Assert.Equal(new[] { 1 }, adding ? last.Added : last.Removed);

        void FailAtSecond(int id)
        {
            if (id == 2) throw failure;
        }
    }

    [Fact]
    public void Updates_filter_by_type_but_batch_counts_registered_items()
    {
        var registry = new EntityRegistry<int>();
        var index = new RecordingIndex { AcceptedType = 7 };
        registry.AddIndex(index);
        registry.Add(1);
        var accepted = new EntityUpdate(7, "accept");
        var ignored = new EntityUpdate(8, "ignore");

        registry.NotifyUpdated(2, accepted);
        registry.NotifyUpdated(1, ignored);
        registry.NotifyUpdated(1, accepted);
        Assert.Equal(2, registry.NotifyUpdatedBatch(new[] { (1, accepted), (1, ignored), (2, accepted) }));
        Assert.Equal(0, registry.NotifyUpdatedBatch(null));
        Assert.Equal(new[] { (1, 7), (1, 7) }, index.Updated);
    }

    private sealed class RecordingIndex : IUpdateTypeAwareIndex<int>
    {
        internal List<int> Added { get; } = new();
        internal List<int> Removed { get; } = new();
        internal List<(int Id, int Type)> Updated { get; } = new();
        internal Action<int>? AfterAdd { get; set; }
        internal Action<int>? AfterRemove { get; set; }
        internal int? AcceptedType { get; init; }

        public void OnEntityAdded(int id)
        {
            Added.Add(id);
            AfterAdd?.Invoke(id);
        }

        public void OnEntityRemoved(int id)
        {
            Removed.Add(id);
            AfterRemove?.Invoke(id);
        }

        public void OnEntityUpdated(int id, EntityUpdate update) => Updated.Add((id, update.Type));

        public bool Accepts(int updateType) => AcceptedType is null || AcceptedType == updateType;
    }
}
