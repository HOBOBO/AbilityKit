using System;
using System.Linq;
using System.Reflection;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Smoke;

/// <summary>
/// 从实际默认注册入口核对所有原型的工厂绑定和实例隔离。
/// </summary>
public sealed class MobaActorArchetypeRegistrationTests
{
    [Fact]
    public void Defaults_bind_each_kind_to_its_declared_factory()
    {
        var registry = MobaActorArchetypeRegistry.CreateDefault();
        var factories = typeof(MobaActorArchetypeAssembler)
            .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(method => (Method: method, Attribute: method.GetCustomAttribute<MobaActorArchetypeAttribute>()))
            .Where(entry => entry.Attribute != null)
            .ToDictionary(entry => entry.Attribute!.Kind, entry => entry.Method);
        Assert.False(registry.TryGet(MobaEntityKind.Unknown, out _));
        foreach (var kind in Enum.GetValues<MobaEntityKind>().Where(value => value != MobaEntityKind.Unknown))
        {
            Assert.True(registry.TryGet(kind, out var handler), kind.ToString());
            Assert.Equal(factories[kind], handler.Method);
        }
    }

    [Fact]
    public void Explicit_override_is_local_and_defaults_can_be_reapplied()
    {
        var registry = MobaActorArchetypeRegistry.CreateDefault();
        Assert.True(registry.TryGet(MobaEntityKind.Hero, out var original));
        Assert.True(registry.TryGet(MobaEntityKind.Minion, out var replacement));
        registry.Register(MobaEntityKind.Hero, replacement);
        Assert.True(registry.TryGet(MobaEntityKind.Hero, out var overridden));
        Assert.Equal(replacement, overridden);
        Assert.True(MobaActorArchetypeRegistry.CreateDefault().TryGet(MobaEntityKind.Hero, out var isolated));
        Assert.Equal(original, isolated);
        MobaActorArchetypeAssembler.RegisterDefaults(registry);
        Assert.True(registry.TryGet(MobaEntityKind.Hero, out var restored));
        Assert.Equal(original, restored);
    }
}
