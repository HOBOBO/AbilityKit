using System;
using System.Linq;
using AbilityKit.Demo.Moba.Systems.Bootstrap.Flow;
using AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Smoke;

public sealed class MobaBootstrapStagePlanTests
{
    [Fact]
    public void Initialize_UsesCompleteGeneratedManifest()
    {
        MobaBootstrapStageInitializer.Initialize();
        var stages = MobaBootstrapStageRegistry.GetAllStages().ToArray();
        var declared = typeof(MobaBootstrapStageInitializer).Assembly.GetTypes()
            .Where(type => type.IsDefined(typeof(MobaBootstrapStageAttribute), inherit: false))
            .OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(declared);
        Assert.Equal(declared, stages.Select(stage => stage.GetType()));
        MobaBootstrapFlowModule.EnsureInitialized();
        MobaBootstrapStageInitializer.Initialize();
        Assert.Equal(stages.Length, MobaBootstrapStageRegistry.Count);
        Assert.All(stages.Zip(MobaBootstrapStageRegistry.GetAllStages()), pair => Assert.Same(pair.First, pair.Second));
        Assert.DoesNotContain(stages, stage => stage is TemplateFeatureStage);
        Assert.Equal(declared.Length, MobaBootstrapStagePlan.Create(stages).OrderedStages.Count);
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [Fact]
    public void Reflection_UsesGeneratedOrderRegardlessOfDiscoveryOrder()
    {
        MobaBootstrapStageInitializer.Initialize();
        var types = typeof(MobaBootstrapStageInitializer).Assembly.GetTypes().OrderByDescending(type => type.FullName, StringComparer.Ordinal);
        var reflected = MobaBootstrapStageInitializer.CreateReflectedStages(types);
        Assert.Equal(MobaBootstrapStageRegistry.GetAllStages().Select(stage => stage.GetType()), reflected.Select(stage => stage.GetType()));
        Assert.IsType<InternalStage>(Assert.Single(MobaBootstrapStageInitializer.CreateReflectedStages(new[] { typeof(InternalStage) })));
    }

    [Theory]
    [InlineData(typeof(InvalidStage))]
    [InlineData(typeof(PrivateConstructorStage))]
    [InlineData(typeof(HiddenStage))]
    [InlineData(typeof(AbstractStage))]
    [InlineData(typeof(GenericStage<>))]
    public void Reflection_RejectsInvalidDeclarationsInsteadOfSkippingThem(Type invalid)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            MobaBootstrapStageInitializer.CreateReflectedStages(new[] { typeof(InternalStage), invalid }));
        Assert.Contains(invalid.FullName!, error.Message);
    }

    [MobaBootstrapStage]
    internal sealed class InternalStage : MobaBootstrapStageBase { internal InternalStage() { } }
    [MobaBootstrapStage]
    internal sealed class InvalidStage { }
    [MobaBootstrapStage]
    internal sealed class PrivateConstructorStage : MobaBootstrapStageBase { private PrivateConstructorStage() { } }
    [MobaBootstrapStage]
    private sealed class HiddenStage : MobaBootstrapStageBase { }
    [MobaBootstrapStage]
    internal abstract class AbstractStage : MobaBootstrapStageBase { }
    [MobaBootstrapStage]
    internal sealed class GenericStage<T> : MobaBootstrapStageBase { }

    [Fact]
    public void Reflection_ReportsStageTypeAndOriginalConstructorFailure()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            MobaBootstrapStageInitializer.CreateReflectedStages(new[] { typeof(ThrowingStage) }));
        Assert.Contains("bootstrap stage", error.Message);
        Assert.Contains(typeof(ThrowingStage).FullName!, error.Message);
        Assert.IsType<FormatException>(error.InnerException);
    }

    [MobaBootstrapStage]
    internal sealed class ThrowingStage : MobaBootstrapStageBase
    {
        internal ThrowingStage() => throw new FormatException();
    }
#endif

    [Fact]
    public void Freeze_UsesOnePlanAndRejectsLateRegistrations()
    {
        MobaBootstrapStageInitializer.Initialize();
        var first = MobaBootstrapStageRegistry.Freeze();
        var second = MobaBootstrapStageRegistry.Freeze();

        Assert.Same(first, second);
        Assert.Equal(first.OrderedStages, MobaBootstrapStageRegistry.GetInstallStages());
        Assert.Throws<InvalidOperationException>(() =>
            MobaBootstrapStageRegistry.Register(new TestStage("late")));
    }

    [Fact]
    public void Create_PreservesSourceOrderForIndependentStages()
    {
        var first = new TestStage("first");
        var second = new TestStage("second");
        var third = new TestStage("third");

        var plan = MobaBootstrapStagePlan.Create(new[] { first, second, third });

        Assert.Equal(new[] { first, second, third }, plan.OrderedStages);
    }

    [Fact]
    public void Create_OrdersDependenciesAndRetainsOriginalStageInstances()
    {
        var start = new TestStage("start", "world");
        var core = new TestStage("core");
        var world = new TestStage("world", "core");

        var plan = MobaBootstrapStagePlan.Create(new[] { start, core, world });

        Assert.Equal(new[] { core, world, start }, plan.OrderedStages);
        Assert.Same(core, plan.OrderedStages[0]);
        Assert.Same(world, plan.OrderedStages[1]);
        Assert.Same(start, plan.OrderedStages[2]);
    }

    [Fact]
    public void Create_RejectsMissingDependency()
    {
        var stage = new TestStage("start", "missing");

        var exception = Assert.Throws<InvalidOperationException>(
            () => MobaBootstrapStagePlan.Create(new[] { stage }));

        Assert.Contains("missing prerequisite 'missing'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_RejectsDependencyCycle()
    {
        var first = new TestStage("first", "second");
        var second = new TestStage("second", "first");

        var exception = Assert.Throws<InvalidOperationException>(
            () => MobaBootstrapStagePlan.Create(new[] { first, second }));

        Assert.Contains("dependency cycle", exception.Message, StringComparison.Ordinal);
        Assert.Contains("first", exception.Message, StringComparison.Ordinal);
        Assert.Contains("second", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_RejectsDuplicateStageNames()
    {
        var stages = Enumerable.Range(0, 2)
            .Select(_ => new TestStage("duplicate"))
            .ToArray();

        var exception = Assert.Throws<InvalidOperationException>(
            () => MobaBootstrapStagePlan.Create(stages));

        Assert.Contains("Duplicate MOBA bootstrap stage name 'duplicate'", exception.Message, StringComparison.Ordinal);
    }

    private sealed class TestStage : MobaBootstrapStageBase
    {
        private readonly string _name;
        private readonly string[] _dependencies;

        public TestStage(string name, params string[] dependencies)
        {
            _name = name;
            _dependencies = dependencies;
        }

        public override string Name => _name;

        public override string[] Dependencies => _dependencies;
    }
}
