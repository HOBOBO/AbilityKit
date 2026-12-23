using AbilityKit.Demo.Moba.Services.Projectile.Launch;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Skill;

public sealed class MobaProjectileEmitterRegistryTests
{
    [Fact]
    public void All_runtime_entry_points_create_fresh_linear_sequences()
    {
        var runtime = typeof(MobaProjectileEmitterRegistry).Assembly;
        var explicitRegistry = new MobaProjectileEmitterRegistry();
        explicitRegistry.RegisterFromAssembly(runtime);
        foreach (var registry in new[] { MobaProjectileEmitterRegistry.CreateDefault(),
                     MobaProjectileEmitterRegistry.CreateDefault(runtime), new MobaProjectileEmitterRegistry(runtime), explicitRegistry })
        {
            Assert.Equal(1, registry.Count);
            Assert.Equal(ProjectileEmitterType.Linear, registry.DefaultEmitterType);
            Assert.False(registry.TryCreate(ProjectileEmitterType.None, out _));
            Assert.True(registry.TryCreate(ProjectileEmitterType.Linear, out var sequence));
            Assert.True(registry.TryCreateDefault(out var defaultSequence));
            Assert.IsType<RepeatProjectileLaunchSequence>(sequence);
            Assert.IsType<RepeatProjectileLaunchSequence>(defaultSequence);
            Assert.NotSame(sequence, defaultSequence);
        }
    }

    [Fact]
    public void External_assembly_is_isolated_and_can_explicitly_override_the_default()
    {
        var assembly = typeof(ExternalSequence).Assembly;
        var external = MobaProjectileEmitterRegistry.CreateDefault(assembly);
        Assert.Equal(1, external.Count);
        Assert.True(external.TryCreate(ProjectileEmitterType.Linear, out var sequence));
        Assert.IsType<ExternalSequence>(sequence);
        Assert.False(external.TryCreateDefault(out _));

        var combined = MobaProjectileEmitterRegistry.CreateDefault();
        combined.RegisterFromAssembly(assembly);
        Assert.True(combined.TryCreateDefault(out var selected));
        Assert.IsType<ExternalSequence>(selected);
        Assert.False(combined.TryRegister(ProjectileEmitterType.Linear, () => new RepeatProjectileLaunchSequence(), -1));
        Assert.True(combined.TryCreateDefault(out var retained));
        Assert.IsType<ExternalSequence>(retained);
        Assert.Throws<InvalidOperationException>(() => combined.RegisterFromAssembly(assembly));
    }

    /// <summary>
    /// 位于独立测试程序集，仅用于验证外部发现，不执行实际发射。
    /// </summary>
    [MobaProjectileEmitter(ProjectileEmitterType.Linear, Priority = 10)]
    private sealed class ExternalSequence : IMobaProjectileLaunchSequence
    {
        public ExternalSequence() { }

        public bool TryStart(in MobaProjectileLaunchContext context, out MobaProjectileLaunchResult result)
            => throw new NotSupportedException();
        public bool IsComplete(in MobaProjectileLaunchResult result) => throw new NotSupportedException();
        public void Stop(in MobaProjectileLaunchResult result, AbilityKit.Continuous.ContinuousEndReason reason)
            => throw new NotSupportedException();
    }

    [Fact]
    public void Register_RejectsAmbiguousPriority()
    {
        var registry = new MobaProjectileEmitterRegistry();
        registry.Register(ProjectileEmitterType.Linear, () => new RepeatProjectileLaunchSequence(), priority: 5);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            registry.Register(ProjectileEmitterType.Linear, () => new RepeatProjectileLaunchSequence(), priority: 5));

        Assert.Contains("Ambiguous MOBA projectile emitter", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Register_RejectsDifferentDefaultEmitterTypes()
    {
        var registry = new MobaProjectileEmitterRegistry();
        registry.Register(
            ProjectileEmitterType.Linear,
            () => new RepeatProjectileLaunchSequence(),
            isDefault: true);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            registry.Register(
                (ProjectileEmitterType)999,
                () => new RepeatProjectileLaunchSequence(),
                isDefault: true));

        Assert.Contains("Ambiguous default MOBA projectile emitter", exception.Message, StringComparison.Ordinal);
    }
}
