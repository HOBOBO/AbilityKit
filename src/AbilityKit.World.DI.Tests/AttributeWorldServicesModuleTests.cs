using System;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services.Attributes;
using Xunit;

namespace AbilityKit.World.DI.Tests;

public sealed class AttributeWorldServicesModuleTests
{
    [Fact]
    public void Configure_MultiContractScopedService_ResolvesOneInstancePerScope()
    {
        AttributeWorldServicesModule.ClearCache();
        var builder = new WorldContainerBuilder()
            .AddModule(new AttributeWorldServicesModule(
                WorldServiceProfile.Default,
                new[] { typeof(AttributeWorldServicesModuleTests).Assembly },
                new[] { typeof(AttributeWorldServicesModuleTests).Namespace! }));

        using var container = builder.Build();
        using var firstScope = container.CreateScope();
        using var secondScope = container.CreateScope();

        var primary = firstScope.Resolve<ITestPrimaryPort>();
        var secondary = firstScope.Resolve<ITestSecondaryPort>();
        var implementation = firstScope.Resolve<TestMultiContractService>();
        var fromSecondScope = secondScope.Resolve<ITestPrimaryPort>();

        Assert.Same(primary, secondary);
        Assert.Same(primary, implementation);
        Assert.NotSame(primary, fromSecondScope);

        firstScope.Dispose();
        Assert.Equal(1, implementation.DisposeCount);
        Assert.Equal(0, ((TestMultiContractService)fromSecondScope).DisposeCount);
    }

    [Fact]
    public void Cached_plan_respects_each_builders_overrides_and_disposal_boundary()
    {
        AttributeWorldServicesModule.ClearCache();
        var assemblies = new[] { typeof(AttributeWorldServicesModuleTests).Assembly };
        var prefixes = new[] { typeof(AttributeWorldServicesModuleTests).Namespace! };
        AttributeWorldServicesModule Module() => new(WorldServiceProfile.Default, assemblies, prefixes);

        using var supplied = new TestMultiContractService();
        using var first = new WorldContainerBuilder().RegisterExternalInstance<ITestPrimaryPort>(supplied)
            .AddModule(Module()).Build();
        using var second = new WorldContainerBuilder().AddModule(Module()).Build();
        using var firstScope = first.CreateScope();
        using var secondScope = second.CreateScope();
        var firstService = firstScope.Resolve<TestMultiContractService>();
        var secondService = secondScope.Resolve<TestMultiContractService>();
        Assert.Same(supplied, firstScope.Resolve<ITestPrimaryPort>());
        Assert.Same(firstService, firstScope.Resolve<ITestSecondaryPort>());
        Assert.Same(secondService, secondScope.Resolve<ITestPrimaryPort>());
        Assert.Same(secondService, secondScope.Resolve<ITestSecondaryPort>());
        Assert.NotSame(firstService, secondService);
        firstScope.Dispose();
        first.Dispose();
        Assert.Equal(1, firstService.DisposeCount);
        Assert.Equal(0, supplied.DisposeCount);
        Assert.Equal(0, secondService.DisposeCount);
    }

    [Fact]
    public void Mixed_lifetimes_keep_independent_contracts_and_singletons_local_to_each_container()
    {
        var module = new AttributeWorldServicesModule(WorldServiceProfile.Default,
            new[] { typeof(MixedService).Assembly }, new[] { typeof(MixedService).Namespace! });
        var builder = new WorldContainerBuilder().AddModule(module);
        Assert.DoesNotContain(builder.Registrations, item => item.ServiceType == typeof(MixedService));
        using var first = builder.Build();
        using var second = new WorldContainerBuilder().AddModule(module).Build();
        using var firstScope = first.CreateScope();
        using var nextScope = first.CreateScope();
        using var otherScope = second.CreateScope();
        var singleton = firstScope.Resolve<ISingletonPort>();
        var scoped = firstScope.Resolve<IScopedPort>();
        Assert.NotSame(singleton, scoped);
        Assert.Same(singleton, nextScope.Resolve<ISingletonPort>());
        Assert.NotSame(singleton, otherScope.Resolve<ISingletonPort>());
        Assert.Same(scoped, firstScope.Resolve<IScopedPort>());
        Assert.NotSame(scoped, nextScope.Resolve<IScopedPort>());
    }

    public interface ISingletonPort { }
    public interface IScopedPort { }

    [WorldService(typeof(ISingletonPort), WorldLifetime.Singleton)]
    [WorldService(typeof(IScopedPort), WorldLifetime.Scoped)]
    public sealed class MixedService : ISingletonPort, IScopedPort { }

    public interface ITestPrimaryPort
    {
    }

    public interface ITestSecondaryPort
    {
    }

    [WorldService(typeof(ITestPrimaryPort), WorldLifetime.Scoped)]
    [WorldService(typeof(ITestSecondaryPort), WorldLifetime.Scoped)]
    [WorldService(typeof(TestMultiContractService), WorldLifetime.Scoped)]
    public sealed class TestMultiContractService : ITestPrimaryPort, ITestSecondaryPort, IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }
}
