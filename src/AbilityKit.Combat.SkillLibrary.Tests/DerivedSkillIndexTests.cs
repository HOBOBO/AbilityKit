using AbilityKit.Ability.Battle.SkillLibrary;
using Xunit;

namespace AbilityKit.Combat.SkillLibrary.Tests;

public sealed class DerivedSkillIndexTests
{
    [Fact]
    public void Equivalent_single_classification_keeps_the_existing_bucket()
    {
        var library = new SkillLibrary<int, string>();
        var index = library.CreateDerivedKeyedIndex(value => value, StringComparer.OrdinalIgnoreCase);
        Assert.True(library.Add(7, "Fire"));
        var existing = index.Get("Fire");

        Assert.True(library.Update(7, "FIRE", default));

        Assert.Same(existing, index.Get("fire"));
        Assert.Equal(7, Assert.Single(existing));

        Assert.True(library.Update(7, "Frost", default));
        Assert.Empty(existing);
        Assert.Equal(7, Assert.Single(index.Get("frost")));
    }

    [Fact]
    public void Equivalent_skill_key_removes_from_both_factory_indexes()
    {
        var library = new SkillLibrary<string, SkillData>(StringComparer.OrdinalIgnoreCase);
        Assert.True(library.Add("Fireball", new SkillData("Fire", new[] { "Spell", "Ranged" })));
        var single = library.CreateDerivedKeyedIndex(value => value.School);
        var multi = library.CreateDerivedMultiKeyIndex(value => value.Tags);
        Assert.Equal("Fireball", Assert.Single(single.Get("Fire")));
        Assert.Equal("Fireball", Assert.Single(multi.Get("Spell")));

        Assert.True(library.Remove("FIREBALL"));

        Assert.Equal(0, library.Count);
        Assert.Empty(single.Get("Fire"));
        Assert.Empty(multi.Get("Spell"));
        Assert.Empty(multi.Get("Ranged"));
    }

    [Fact]
    public void Equivalent_skill_key_update_removes_old_buckets_and_preserves_overlap()
    {
        var library = new SkillLibrary<string, SkillData>(StringComparer.OrdinalIgnoreCase);
        var single = library.CreateDerivedKeyedIndex(value => value.School);
        var multi = library.CreateDerivedMultiKeyIndex(value => value.Tags, StringComparer.OrdinalIgnoreCase);
        Assert.True(library.Add("Bolt", new SkillData("Fire", new[] { "Spell", "Ranged" })));
        var shared = multi.Get("Spell");

        Assert.True(library.Update("BOLT", new SkillData("Frost", new[] { "SPELL", "Control", "CONTROL" }), default));

        Assert.Empty(single.Get("Fire"));
        Assert.Empty(multi.Get("Ranged"));
        Assert.Same(shared, multi.Get("spell"));
        Assert.Single(shared);
        Assert.Single(single.Get("Frost"));
        Assert.Single(multi.Get("control"));

        Assert.True(library.Remove("bolt"));
        Assert.Empty(shared);
        Assert.Empty(single.Get("Frost"));
        Assert.Empty(multi.Get("control"));
    }

    private sealed record SkillData(string School, string[] Tags);
}
