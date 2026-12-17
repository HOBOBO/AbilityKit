using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Mathematics;
using Xunit;

namespace AbilityKit.Combat.Projectile.Tests;

/// <summary>
/// 通过显式安装入口验证投射物服务的步进和时钟契约。
/// </summary>
public sealed class ProjectileTickInstallationTests
{
    [Fact]
    public void Entitas_driver_and_installer_live_outside_the_core_assembly()
    {
        var core = typeof(ProjectileWorldModule).Assembly;
        var adapter = typeof(ProjectileTickSystem).Assembly;

        Assert.Equal("AbilityKit.Combat.Projectile", core.GetName().Name);
        Assert.Equal("AbilityKit.Combat.Projectile.Entitas", adapter.GetName().Name);
        Assert.Same(adapter, typeof(ProjectileSystemsModule).Assembly);
        Assert.DoesNotContain(core.GetReferencedAssemblies(), reference =>
            reference.Name != null && reference.Name.Contains("Entitas", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, 42, 0.125f)]
    [InlineData(false, 1, 0.25f)]
    public void Explicit_installer_advances_once_using_the_configured_clock(
        bool useFrameTime, int expectedFrame, float expectedDelta)
    {
        var module = new ProjectileSystemsModule();
        var clock = new WorldClock();
        var frameTime = new FrameTime();
        var builder = new WorldContainerBuilder()
            .AddModule(module)
            .Register<ICollisionService>(WorldLifetime.Scoped, _ => new CollisionService())
            .RegisterInstance<IWorldClock>(clock);
        if (useFrameTime)
            builder.RegisterInstance<IFrameTime>(frameTime);

        using var container = builder.Build();
        using var scope = container.CreateScope();
        var systems = new Entitas.Systems();
        module.Install(new EmptyContexts(), systems, scope);
        systems.Initialize();

        var projectiles = scope.Resolve<IProjectileGameplay>();
        var notifications = scope.Resolve<IProjectileNotifications>();
        var spawn = new ProjectileSpawnParams(1, 2, 0, 1, 0, Vec3.Zero, Vec3.Forward,
            8f, 0, 0f, 0f, 20, 100f, 0, default);
        var schedule = projectiles.ScheduleEmit(new SingleShotPattern(), spawn, ProjectileScheduleParams.Once(expectedFrame));

        clock.Tick(0.25f);
        frameTime.StepTo(new FrameIndex(42), 0.125f);
        systems.Execute();
        systems.Cleanup();

        var spawns = new List<ProjectileSpawnEvent>();
        notifications.DrainSpawnEvents(spawns);
        var emitted = Assert.Single(spawns);
        Assert.Equal(expectedFrame, emitted.Frame);
        Assert.False(projectiles.HasSchedule(schedule));
        Assert.True(projectiles.TryGetRuntimeState(emitted.Projectile, out var state));
        Assert.Equal(expectedDelta, state.ElapsedSeconds);
        Assert.Equal(expectedDelta * 8f, state.Position.Z);
    }

    [Fact]
    public void Module_ports_share_one_instance_per_scope()
    {
        var builder = new WorldContainerBuilder()
            .AddModule(new ProjectileWorldModule())
            .Register<ICollisionService>(WorldLifetime.Scoped, _ => new CollisionService());
        using var container = builder.Build();
        using var first = container.CreateScope();
        using var second = container.CreateScope();

        var firstDriver = first.Resolve<IProjectileFrameDriver>();
        var secondRollback = second.Resolve<IProjectileRollbackState>();

        Assert.Same(firstDriver, first.Resolve<IProjectileService>());
        Assert.Same(firstDriver, first.Resolve<IProjectileGameplay>());
        Assert.Same(firstDriver, first.Resolve<IProjectileNotifications>());
        Assert.Same(firstDriver, first.Resolve<IProjectileRollbackState>());
        Assert.Same(secondRollback, second.Resolve<IProjectileService>());
        Assert.NotSame(firstDriver, secondRollback);
    }

    private sealed class EmptyContexts : Entitas.IContexts
    {
        public Entitas.IContext[] allContexts => Array.Empty<Entitas.IContext>();

        public void Reset() { }
    }
}
