using System.Reflection;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Markers;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Protocol.Moba;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Skill;

public sealed class MobaBattleRouteManifestTests
{
    [Fact]
    public void GeneratedRouteManifest_MatchesLegacyRuntimeAssemblyScan()
    {
        var generated = new MobaBattleRouteRegistry();
        var reflected = new MobaBattleRouteRegistry();

        var generatedCount = MobaGeneratedBattleRouteManifest.Register(generated);
        MarkerScanner<MobaBattleRouteAttribute>.Scan(
            new[] { typeof(MobaBattleRouteRegistry).Assembly },
            reflected);

        Assert.True(generatedCount > 0);
        Assert.Equal(reflected.Count, generatedCount);
        Assert.Equal(reflected.Count, generated.Count);
        foreach (var expected in reflected.Descriptors)
        {
            Assert.True(generated.TryGet(expected.Kind, expected.OpCode, out var actual));
            Assert.Equal(expected.OwnerType, actual.OwnerType);
            Assert.Equal(expected.PayloadType, actual.PayloadType);
            Assert.Equal(expected.HandlerType, actual.HandlerType);
            Assert.Equal(expected.Name, actual.Name);
        }
    }

    [Fact]
    public void GeneratedInputManifest_MatchesLegacyRuntimeAssemblyScan()
    {
        var generated = new MobaInputCommandHandlerRegistry();
        var reflected = new MobaInputCommandHandlerRegistry();

        var generatedCount = MobaGeneratedInputCommandHandlerManifest.Register(generated);
        MarkerScanner<MobaInputCommandHandlerAttribute>.Scan(
            new[] { typeof(MobaInputCommandHandlerRegistry).Assembly },
            reflected);

        Assert.Equal(reflected.DescriptorCount, generatedCount);
        Assert.Equal(reflected.DescriptorCount, generated.DescriptorCount);
        var routes = new MobaBattleRouteRegistry();
        MobaGeneratedBattleRouteManifest.Register(routes);
        var declarations = typeof(MobaInputCommandHandlerRegistry).Assembly.GetTypes()
            .SelectMany(type => type.GetCustomAttributes<MobaInputCommandHandlerAttribute>(inherit: false)
                .Select(attribute => (attribute.OpCode, HandlerType: type))).ToArray();
        Assert.NotEmpty(declarations);
        Assert.Equal(declarations.Length, generatedCount);
        foreach (var declaration in declarations)
        {
            Assert.True(generated.TryGetHandlerDescriptor(declaration.OpCode, out var actual));
            Assert.Equal(declaration.HandlerType, actual.HandlerType);
            Assert.True(routes.TryGet(MobaBattleRouteKind.RuntimeInput, declaration.OpCode, out var route));
            Assert.Equal(declaration.HandlerType, route.OwnerType);
            Assert.Equal(declaration.HandlerType, route.HandlerType);
        }
    }

    [Fact]
    public void GeneratedManifests_RejectPartialRegistrationWhenKeysAreAlreadyTaken()
    {
        var routes = new MobaBattleRouteRegistry();
        var inputs = new MobaInputCommandHandlerRegistry();
        MobaGeneratedBattleRouteManifest.Register(routes);
        inputs.Register(MobaOpCodes.Input.Move, typeof(ConflictingExternalInputCommandHandler));
        Assert.Throws<InvalidOperationException>(() => MobaGeneratedBattleRouteManifest.Register(routes));
        Assert.Throws<InvalidOperationException>(() => MobaGeneratedInputCommandHandlerManifest.Register(inputs));
    }

    [Fact]
    public void DefaultScans_KeepExternalHandlerDiscovery()
    {
        AppContext.SetSwitch("AbilityKit.Moba.DisableBattleRouteReflectionFallback", true);
        AppContext.SetSwitch("AbilityKit.Moba.DisableInputCommandHandlerReflectionFallback", true);
        try
        {
            var routes = MobaBattleRouteRegistry.CreateDefault();
            var inputs = MobaInputCommandHandlerRegistry.CreateScanned();

            Assert.True(routes.TryGet(MobaBattleRouteKind.RuntimeInput, 999, out var route));
            Assert.Equal(typeof(ExternalInputCommandHandler), route.OwnerType);
            Assert.Equal(typeof(ExternalInputCommandHandler), route.HandlerType);
            Assert.True(inputs.TryGetHandlerDescriptor(999, out var input));
            Assert.Equal(typeof(ExternalInputCommandHandler), input.HandlerType);
        }
        finally
        {
            AppContext.SetSwitch("AbilityKit.Moba.DisableBattleRouteReflectionFallback", false);
            AppContext.SetSwitch("AbilityKit.Moba.DisableInputCommandHandlerReflectionFallback", false);
        }
    }

    [Fact]
    public void DefaultScans_KeepGeneratedRoutesWhenExternalAssemblyDeclaresSameKey()
    {
        var routes = MobaBattleRouteRegistry.CreateDefault();
        var inputs = MobaInputCommandHandlerRegistry.CreateScanned();

        Assert.True(routes.TryGet(MobaBattleRouteKind.RuntimeInput, MobaOpCodes.Input.Move, out var route));
        Assert.NotEqual(typeof(ConflictingExternalInputCommandHandler), route.OwnerType);
        Assert.True(inputs.TryGetHandlerDescriptor(MobaOpCodes.Input.Move, out var input));
        Assert.NotEqual(typeof(ConflictingExternalInputCommandHandler), input.HandlerType);
    }

    [Fact]
    public void ReflectionScanner_RegistersEveryDirectRouteAttribute()
    {
        var registry = new MobaBattleRouteRegistry();

        MarkerScanner<MobaBattleRouteAttribute>.Scan(
            new[] { typeof(MobaBattleRouteManifestTests).Assembly },
            registry);

        Assert.True(registry.TryGet(MobaBattleRouteKind.RuntimeSnapshot, 1001, out _));
        Assert.True(registry.TryGet(MobaBattleRouteKind.RuntimeSnapshot, 1002, out _));
    }

    [MobaInputCommandHandler(999)]
    private sealed class ExternalInputCommandHandler : IMobaInputCommandHandler
    {
        public bool Handle(
            MobaInputCommandContext context,
            FrameIndex frame,
            PlayerInputCommand command,
            out MobaInputCommandResult result)
        {
            result = default;
            return false;
        }
    }

    [MobaInputCommandHandler(MobaOpCodes.Input.Move)]
    private sealed class ConflictingExternalInputCommandHandler : IMobaInputCommandHandler
    {
        public bool Handle(
            MobaInputCommandContext context,
            FrameIndex frame,
            PlayerInputCommand command,
            out MobaInputCommandResult result)
        {
            result = default;
            return false;
        }
    }

    [MobaBattleRoute(1001, MobaBattleRouteKind.RuntimeSnapshot)]
    [MobaBattleRoute(1002, MobaBattleRouteKind.RuntimeSnapshot)]
    private sealed class ExternalMultiRoute
    {
    }
}
