using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Triggering.Runtime.Plan;
using System.Reflection;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Skill;

public sealed class PlanActionModuleRegistryTests
{
    /// <summary>
    /// 独立核对全部直接标注的类型，避免清单漏项被等量替换或回退扫描掩盖。
    /// </summary>
    [Fact]
    public void CreateDefault_UsesCompleteGeneratedManifestInStableOrder()
    {
        var declared = typeof(PlanActionModuleRegistry).Assembly.GetTypes()
            .Select(type => (Type: type, Attribute: type.GetCustomAttribute<PlanActionModuleAttribute>(inherit: false)))
            .Where(item => item.Attribute != null)
            .OrderBy(item => item.Attribute!.Order)
            .ThenBy(item => item.Type.FullName, StringComparer.Ordinal)
            .ToArray();
        var generated = MobaGeneratedPlanActionManifest.CreateDescriptors();
        using var registry = PlanActionModuleRegistry.CreateDefault();
        Assert.NotEmpty(declared);
        Assert.Equal(declared.Length, generated.Length);
        Assert.Equal(declared.Length, registry.Descriptors.Length);
        Assert.Equal(declared.Length, registry.Modules.Length);
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < declared.Length; index++)
        {
            var (type, attribute) = declared[index];
            var descriptor = registry.Descriptors[index];
            Assert.Equal(type, generated[index].Module.GetType());
            Assert.Equal(type.FullName, generated[index].ModuleName);
            Assert.Equal(attribute!.Order, generated[index].Order);
            Assert.Equal(generated[index].Order, descriptor.Order);
            Assert.Equal(generated[index].ModuleName, descriptor.ModuleName);
            Assert.Equal(generated[index].ActionName, descriptor.ActionName);
            Assert.Equal(type, descriptor.Module.GetType());
            Assert.Same(registry.Modules[index], descriptor.Module);
            Assert.Equal(Assert.IsAssignableFrom<IMobaPlanActionMetadata>(descriptor.Module).ActionName, descriptor.ActionName);
            Assert.False(string.IsNullOrWhiteSpace(descriptor.ActionName));
            Assert.True(names.Add(descriptor.ActionName), descriptor.ActionName);
        }
    }

    [Fact]
    public void EmptyManifest_RespectsBuildBoundary()
    {
        var empty = Array.Empty<MobaPlanActionDescriptor>();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!AppContext.TryGetSwitch("AbilityKit.Moba.DisablePlanActionReflectionFallback", out var disabled) || !disabled)
        {
            var reflected = PlanActionModuleRegistry.ResolveDefaultDescriptors(empty);
            var generated = MobaGeneratedPlanActionManifest.CreateDescriptors();
            Assert.NotEmpty(reflected);
            Assert.Equal(generated.Select(item => (item.Order, item.ModuleName, item.ActionName)),
                reflected.Select(item => (item.Order, item.ModuleName, item.ActionName)));
            return;
        }
#endif
        var error = Assert.Throws<InvalidOperationException>(() => PlanActionModuleRegistry.ResolveDefaultDescriptors(empty));
        Assert.Contains("reflection fallback is disabled", error.Message);
    }

    [Fact]
    public void InvalidManifest_ReportsBothOwnersWithoutFallingBack()
    {
        var module = MobaGeneratedPlanActionManifest.CreateDescriptors()[0].Module;
        var descriptors = new[]
        {
            new MobaPlanActionDescriptor(0, "First", "dynamic", module),
            new MobaPlanActionDescriptor(1, "Second", "dynamic", module)
        };
        var error = Assert.Throws<InvalidOperationException>(() => PlanActionModuleRegistry.ResolveDefaultDescriptors(descriptors));
        Assert.Contains("generated manifest", error.Message);
        Assert.Contains("dynamic", error.Message);
        Assert.Contains("First", error.Message);
        Assert.Contains("Second", error.Message);
        descriptors[1] = new MobaPlanActionDescriptor(1, "Second", "Dynamic", module);
        Assert.Same(descriptors, PlanActionModuleRegistry.ResolveDefaultDescriptors(descriptors));
    }

    [Theory]
    [InlineData(true, "no module instance")]
    [InlineData(false, "empty action name")]
    public void InvalidManifest_RejectsMissingInstanceOrName(bool missingModule, string reason)
    {
        var module = missingModule ? null : MobaGeneratedPlanActionManifest.CreateDescriptors()[0].Module;
        var invalid = new MobaPlanActionDescriptor(0, "Bad", missingModule ? "action" : "  ", module!);
        var error = Assert.Throws<InvalidOperationException>(() => PlanActionModuleRegistry.ResolveDefaultDescriptors(new[] { invalid }));
        Assert.Contains(reason, error.Message);
        Assert.Contains("Bad", error.Message);
    }

    [Fact]
    public void ExplicitModules_PreserveCallerOrderAndDoNotDiscoverDefaults()
    {
        var generated = MobaGeneratedPlanActionManifest.CreateDescriptors();
        var modules = new[] { generated[^1].Module, generated[0].Module };
        using var registry = new PlanActionModuleRegistry(modules);
        Assert.Equal(2, registry.Descriptors.Length);
        Assert.Same(modules[0], registry.Descriptors[0].Module);
        Assert.Same(modules[1], registry.Descriptors[1].Module);
        using var empty = new PlanActionModuleRegistry(Array.Empty<IPlanActionModule>());
        Assert.Empty(empty.Modules);
        Assert.Empty(empty.Descriptors);
    }
}
