using AbilityKit.Demo.Moba.Services;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Skill;

public sealed class MobaSnapshotEmitterRegistryTests
{
    [Fact]
    public void GeneratedManifest_ContainsAllRuntimeEmitters()
    {
        var registry = new MobaSnapshotEmitterRegistry();

        var generatedCount = MobaGeneratedSnapshotEmitterManifest.Register(registry);

        Assert.True(generatedCount > 0);
        Assert.Equal(generatedCount, registry.Count);
        Assert.True(registry.ContainsRegistration(91, typeof(MobaGameplayMatchSnapshotService)));

        var runtimeAssembly = typeof(MobaSnapshotEmitterRegistry).Assembly;
        var reflectedEmitters = runtimeAssembly.GetTypes()
            .Select(type => (Type: type, Attribute: type.GetCustomAttributes(typeof(MobaSnapshotEmitterAttribute), false)
                .Cast<MobaSnapshotEmitterAttribute>()
                .FirstOrDefault()))
            .Where(item => item.Attribute != null)
            .ToArray();
        Assert.Equal(reflectedEmitters.Length, generatedCount);
        foreach (var emitter in reflectedEmitters)
        {
            Assert.True(registry.ContainsRegistration(emitter.Attribute!.Priority, emitter.Type));
        }
    }

    [Fact]
    public void GeneratedManifest_RejectsPartialRegistrationButAllowsSharedPriority()
    {
        var registry = new MobaSnapshotEmitterRegistry();
        registry.Register(91, typeof(ExternalSnapshotEmitter));
        MobaGeneratedSnapshotEmitterManifest.Register(registry);
        Assert.True(registry.ContainsRegistration(91, typeof(ExternalSnapshotEmitter)));
        Assert.True(registry.ContainsRegistration(91, typeof(MobaGameplayMatchSnapshotService)));

        var conflict = new MobaSnapshotEmitterRegistry();
        conflict.Register(91, typeof(MobaGameplayMatchSnapshotService));
        Assert.Throws<InvalidOperationException>(() => MobaGeneratedSnapshotEmitterManifest.Register(conflict));
    }

    [Fact]
    public void CreateDefault_WorksWithReflectionFallbackDisabled()
    {
        AppContext.SetSwitch("AbilityKit.Moba.DisableSnapshotEmitterReflectionFallback", true);
        try
        {
            var registry = MobaSnapshotEmitterRegistry.CreateDefault();

            Assert.True(registry.ContainsRegistration(91, typeof(MobaGameplayMatchSnapshotService)));
            Assert.True(registry.ContainsRegistration(999, typeof(ExternalSnapshotEmitter)));
        }
        finally
        {
            AppContext.SetSwitch("AbilityKit.Moba.DisableSnapshotEmitterReflectionFallback", false);
        }
    }

    [MobaSnapshotEmitter(999)]
    private sealed class ExternalSnapshotEmitter : IMobaSnapshotEmitter
    {
        public bool TryGetSnapshot(FrameIndex frame, out WorldStateSnapshot snapshot)
        {
            snapshot = default;
            return false;
        }
    }
}
