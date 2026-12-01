using AbilityKit.Ability.Battle.EntityManager;
using Xunit;

namespace AbilityKit.Combat.EntityManager.Tests;

public sealed class BuiltInEntityIndexTests
{
    [Fact]
    public void Manager_factories_keep_the_registrys_id_equality_in_both_indexes()
    {
        var manager = new BattleEntityManager<string>(StringComparer.OrdinalIgnoreCase);
        var single = manager.CreateKeyedIndex<string>();
        var multi = manager.CreateMultiKeyIndex<string>();

        manager.Add("Hero");
        single.SetKey("HERO", "Red");
        multi.AddKey("hero", "Ranged");

        manager.Remove("HeRo");

        Assert.Empty(manager.Registry.Entities);
        Assert.Empty(single.Get("Red"));
        Assert.Empty(multi.Get("Ranged"));
        Assert.False(single.TryGetKey("Hero", out _));
        Assert.False(multi.TryGetKeys("Hero", out _));
    }

    [Fact]
    public void Single_key_assignment_uses_bucket_comparer_without_replacing_live_view()
    {
        var index = new KeyedEntityIndex<string, int>(StringComparer.OrdinalIgnoreCase);
        index.SetKey(1, "Red");
        var existing = index.Get("red");

        index.SetKey(1, "RED");

        Assert.Same(existing, index.Get("red"));
        Assert.Equal(1, Assert.Single(existing));
        Assert.True(index.TryGetKey(1, out var key));
        Assert.Equal("Red", key);

        index.SetKey(1, "Blue");
        Assert.Empty(existing);
        Assert.False(index.TryGet("red", out var removed));
        Assert.Null(removed);
        Assert.Equal(1, Assert.Single(index.Get("blue")));
    }

    [Fact]
    public void Single_key_rejects_null_before_changing_either_direction()
    {
        var index = new KeyedEntityIndex<string, int>();
        index.SetKey(1, "red");
        var existing = index.Get("red");

        Assert.Throws<ArgumentNullException>(() => index.SetKey(1, null!));
        Assert.Throws<ArgumentNullException>(() => index.SetKey(2, null!));

        Assert.True(index.TryGetKey(1, out var key));
        Assert.Equal("red", key);
        Assert.False(index.TryGetKey(2, out _));
        Assert.Same(existing, index.Get("red"));
        Assert.Equal(1, Assert.Single(existing));
    }

    [Fact]
    public void Multi_key_rejects_null_before_creating_or_changing_reverse_entries()
    {
        var index = new MultiKeyEntityIndex<string, int>(StringComparer.OrdinalIgnoreCase);
        index.AddKey(1, "Red");

        Assert.Throws<ArgumentNullException>(() => index.AddKey(1, null!));
        Assert.Throws<ArgumentNullException>(() => index.AddKey(2, null!));
        Assert.Throws<ArgumentNullException>(() => index.RemoveKey(1, null!));

        Assert.False(index.TryGetKeys(2, out var missing));
        Assert.Null(missing);
        Assert.True(index.TryGetKeys(1, out var keys));
        Assert.Equal("Red", Assert.Single(keys!));
        Assert.Equal(1, Assert.Single(index.Get("red")));
        index.ClearKeys(1);
        Assert.Empty(index.Get("red"));
    }
}
