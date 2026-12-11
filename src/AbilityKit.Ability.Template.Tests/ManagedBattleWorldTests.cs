using AbilityKit.Ability.Template.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Management;
using AbilityKit.Samples.Template.World;
using Xunit;

namespace AbilityKit.Ability.Template.Tests;

public sealed class ManagedBattleWorldTests
{
    private const string WorldType = "test-battle";
    private static readonly WorldId Id = new("test");

    [Fact]
    public void QuickstartIsolatesTwoWorldsAndReleasesTheirServices()
    {
        var trace = new List<string>();
        ManagedBattleQuickstart.Run(trace.Add);
        Assert.Equal(new[] { "ManagedBattleQuickstart tick=1 redHealth=75 blueHealth=100",
            "ManagedBattleQuickstart tick=2 redDisposed=true blueHealth=100",
            "ManagedBattleQuickstart closed=true worlds=0" }, trace);
    }

    [Fact]
    public void InvalidDeltaDoesNotAdvanceAndAValidDeltaAdvancesOneStep()
    {
        var setup = new BattleWorldSetup(new BattleWorldDefinition(30));
        var manager = CreateManager();
        try
        {
            var world = (ManagedBattleWorld)manager.Create(setup.CreateOptions(Id, WorldType));
            foreach (var invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, 1f / 60f, 2 * setup.FixedDeltaTime })
                Assert.Throws<ArgumentOutOfRangeException>(() => world.Tick(invalid));
            Assert.Equal(0, world.Battle.Tick);
            world.Tick(setup.FixedDeltaTime);
            Assert.Equal(1, world.Battle.Tick);
            var borrowed = world.Battle;
            Assert.True(manager.Destroy(Id));
            world.Dispose();
            Assert.Throws<ObjectDisposedException>(() => world.Tick(setup.FixedDeltaTime));
            Assert.Throws<ObjectDisposedException>(() => world.Services);
            Assert.Throws<ObjectDisposedException>(() => borrowed.Tick);
        }
        finally { manager.DisposeAll(); }
    }

    [Fact]
    public void FailedSetupDisposesPartialWorldAndLetsManagerReuseId()
    {
        var definition = new BattleWorldDefinition(20);
        var expectedError = new InvalidOperationException("startup failed");
        var filter = new TrackingFilter();
        var singleton = new LifetimeProbe();
        BattleWorld? partial = null;
        var setup = new BattleWorldSetup(definition, (battle, services) =>
        {
            partial = battle;
            Assert.Equal(Id, services.Resolve<WorldId>());
            Assert.Same(singleton, services.Resolve<LifetimeProbe>());
            throw expectedError;
        });
        var options = setup.CreateOptions(Id, WorldType);
        options.Modules.Add(new FilterModule(filter));
        options.ServiceBuilder.Register<LifetimeProbe>(WorldLifetime.Singleton, _ => singleton);
        var manager = CreateManager();
        try
        {
            Assert.Same(expectedError, Assert.Throws<InvalidOperationException>(() => manager.Create(options)));
            Assert.False(manager.TryGet(Id, out _));
            Assert.Equal(1, filter.DisposeCount);
            Assert.Equal(1, singleton.DisposeCount);
            Assert.NotNull(partial);
            Assert.Throws<ObjectDisposedException>(() => partial.Tick);
            Assert.IsType<ManagedBattleWorld>(manager.Create(new BattleWorldSetup(definition).CreateOptions(Id, WorldType)));
        }
        finally { manager.DisposeAll(); }
    }

    [Fact]
    public void RegisteredFilterFailuresAreNotTreatedAsAnAbsentFilter()
    {
        var manager = CreateManager();
        var setup = new BattleWorldSetup(new BattleWorldDefinition(20));
        var options = setup.CreateOptions(Id, WorldType);
        var expectedError = new InvalidOperationException("filter construction failed");
        options.ServiceBuilder.Register<IBattleTargetFilter>(WorldLifetime.Scoped, _ => throw expectedError);
        var failure = Assert.ThrowsAny<Exception>(() => manager.Create(options));
        Assert.Same(expectedError, failure.GetBaseException());
        Assert.Empty(manager.Worlds);
    }

    [Fact]
    public void ExternallyOwnedFilterIsNotDisposedByWorld()
    {
        using var filter = new TrackingFilter();
        var manager = CreateManager();
        try
        {
            var options = new BattleWorldSetup(new BattleWorldDefinition(20)).CreateOptions(Id, WorldType);
            options.ServiceBuilder.RegisterExternalInstance<IBattleTargetFilter>(filter);
            var world = manager.Create(options);
            Assert.Same(filter, world.Services.Resolve<IBattleTargetFilter>());
            manager.DisposeAll();
            Assert.Equal(0, filter.DisposeCount);
        }
        finally { manager.DisposeAll(); }
    }

    private static WorldManager CreateManager() => new(new RegistryWorldFactory(new WorldTypeRegistry().RegisterBattleTemplate(WorldType)));

    private class LifetimeProbe : IDisposable
    {
        internal int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    private sealed class TrackingFilter : LifetimeProbe, IBattleTargetFilter
    {
        public bool CanHit(uint sourceId, int sourceTeam, int skillId, in BattleActorState candidate) => true;
    }

    private sealed class FilterModule(TrackingFilter filter) : IWorldModule
    {
        public void Configure(WorldContainerBuilder builder) =>
            builder.Register<IBattleTargetFilter>(WorldLifetime.Scoped, _ => filter);
    }
}
