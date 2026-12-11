using AbilityKit.Attributes;
using AbilityKit.Attributes.Core;
using Xunit;

namespace AbilityKit.Attributes.Tests;

public sealed class AttributeEffectTests
{
    [Fact] public void Constructor_empty_returns_non_null_entries()
        => Assert.NotNull(new AttributeEffect().Entries);

    [Fact] public void Entry_default_is_struct()
        => Assert.True(default(AttributeEffect.Entry).GetType().IsValueType);

    [Fact]
    public void IsolatedRegistriesCanDefineTheSameNameIndependently()
    {
        IAttributeRegistry first = AttributeRegistry.CreateIsolated();
        IAttributeRegistry second = AttributeRegistry.CreateIsolated();
        var firstId = first.Register(new AttributeDef("Armor", defaultBaseValue: 10));
        first.Freeze();
        Assert.True(first.IsFrozen);
        Assert.False(second.IsFrozen);
        var secondId = second.Register(new AttributeDef("Armor", defaultBaseValue: 20));
        var firstContext = new AttributeContext { Registry = first };
        var secondContext = new AttributeContext { Registry = second };
        Assert.Equal(10f, firstContext.GetValue(firstId));
        Assert.Equal(20f, secondContext.GetValue(secondId));
    }
}
