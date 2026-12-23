using System.Reflection;
using AbilityKit.Demo.Moba.Services.Search;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Skill;

public sealed class MobaTargetQueryFactoryRegistryTests
{
    [Fact]
    public void GeneratedManifest_RegistersEveryDeclaredMappingAndReportsActualCount()
    {
        var registry = new MobaTargetQueryFactoryRegistry();
        var count = MobaGeneratedTargetQueryFactoryManifest.Register(registry);
        Assert.Equal(registry.SourceCount + registry.FilterCount + registry.OrderCount + registry.SelectCount, count);
        AssertCompleteMappings(registry);
    }

    [Fact]
    public void CreateDefault_CachesTheCompleteRegistry()
    {
        var registry = MobaTargetQueryFactoryRegistry.CreateDefault();
        Assert.Same(registry, MobaTargetQueryFactoryRegistry.CreateDefault());
        AssertCompleteMappings(registry);
    }

    [Fact]
    public void Registration_RejectsDuplicatesWithinOneKindOnly()
    {
        var registry = new MobaTargetQueryFactoryRegistry();
        registry.RegisterSource(1, new AllActorsTargetSourceFactory());
        registry.RegisterFilter(1, new RequireValidIdTargetFilterFactory());
        var error = Assert.Throws<InvalidOperationException>(() => registry.RegisterSource(1, new CasterTargetSourceFactory()));
        Assert.Contains(nameof(AllActorsTargetSourceFactory), error.Message);
        Assert.Contains(nameof(CasterTargetSourceFactory), error.Message);
        Assert.Equal(1, registry.SourceCount);
        Assert.Equal(1, registry.FilterCount);
    }

    [Fact]
    public void CompleteRegistration_RejectsPartialManifestWithoutScanning()
    {
        var registry = new MobaTargetQueryFactoryRegistry();
        registry.RegisterSource(1, new AllActorsTargetSourceFactory());
        registry.RegisterFilter(1, new RequireValidIdTargetFilterFactory());
        registry.RegisterOrder(1, new ZeroTargetOrderFactory());
        Assert.Contains("Select=0", Assert.Throws<InvalidOperationException>(() => registry.CompleteRegistration(3)).Message);
        Assert.Contains("count mismatch", Assert.Throws<InvalidOperationException>(() => registry.CompleteRegistration(0)).Message);
        Assert.Equal(0, registry.SelectCount);
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [Fact]
    public void MissingManifest_DevelopmentFallbackRegistersEveryDeclaredMapping()
    {
        var registry = new MobaTargetQueryFactoryRegistry();
        registry.CompleteRegistration(0);
        AssertCompleteMappings(registry);
    }

    [Fact]
    public void Reflection_RespectsGeneratedCodeAccessibilityAndInterface()
    {
        Assert.IsType<InternalConstructor>(MobaTargetQueryFactoryRegistry.CreateReflectedFactory<IDisposable>(typeof(InternalConstructor)));
        Assert.Throws<InvalidOperationException>(() => MobaTargetQueryFactoryRegistry.CreateReflectedFactory<IDisposable>(typeof(PrivateConstructor)));
        Assert.Throws<InvalidOperationException>(() => MobaTargetQueryFactoryRegistry.CreateReflectedFactory<IDisposable>(typeof(HiddenType)));
        Assert.Throws<InvalidOperationException>(() => MobaTargetQueryFactoryRegistry.CreateReflectedFactory<IMobaTargetSelectFactory>(typeof(InternalConstructor)));
    }

    [Fact]
    public void Reflection_DistinguishesAssemblyAccessFromDerivedTypeAccess()
    {
        Assert.IsType<ProtectedInternalConstructor>(
            MobaTargetQueryFactoryRegistry.CreateReflectedFactory<IDisposable>(typeof(ProtectedInternalConstructor)));
        Assert.Throws<InvalidOperationException>(() =>
            MobaTargetQueryFactoryRegistry.CreateReflectedFactory<IDisposable>(typeof(PrivateProtectedConstructor)));
        Assert.Throws<InvalidOperationException>(() =>
            MobaTargetQueryFactoryRegistry.CreateReflectedFactory<IDisposable>(typeof(HiddenContainer.NestedFactory)));
    }

    [Fact]
    public void Reflection_ReportsFactoryTypeAndOriginalConstructorFailure()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            MobaTargetQueryFactoryRegistry.CreateReflectedFactory<IDisposable>(typeof(ThrowingFactory)));
        Assert.Contains("target query factory", error.Message);
        Assert.Contains(typeof(ThrowingFactory).FullName!, error.Message);
        Assert.IsType<FormatException>(error.InnerException);
    }

    internal class ProtectedInternalConstructor : IDisposable
    {
        protected internal ProtectedInternalConstructor() { }
        public void Dispose() { }
    }

    internal class PrivateProtectedConstructor : IDisposable
    {
        private protected PrivateProtectedConstructor() { }
        public void Dispose() { }
    }

    private static class HiddenContainer
    {
        public sealed class NestedFactory : IDisposable { public void Dispose() { } }
    }

    internal sealed class ThrowingFactory : IDisposable
    {
        internal ThrowingFactory() => throw new FormatException();
        public void Dispose() { }
    }

    internal sealed class InternalConstructor : IDisposable
    {
        internal InternalConstructor() { }
        public void Dispose() { }
    }

    internal sealed class PrivateConstructor : IDisposable
    {
        private PrivateConstructor() { }
        public void Dispose() { }
    }

    private sealed class HiddenType : IDisposable
    {
        public void Dispose() { }
    }
#else
    [Fact]
    public void MissingManifest_ProductionRejectsReflectionFallback()
    {
        var registry = new MobaTargetQueryFactoryRegistry();
        var error = Assert.Throws<InvalidOperationException>(() => registry.CompleteRegistration(0));
        Assert.Contains("reflection fallback is disabled", error.Message);
    }
#endif

    private static void AssertCompleteMappings(MobaTargetQueryFactoryRegistry registry)
    {
        var types = typeof(MobaTargetQueryFactoryRegistry).Assembly.GetTypes();
        AssertFactories<MobaTargetSourceProviderAttribute, IMobaTargetSourceFactory>("_sources", attr => attr.Code);
        AssertFactories<MobaTargetFilterAttribute, IMobaTargetFilterFactory>("_filters", attr => attr.Code);
        AssertFactories<MobaTargetOrderAttribute, IMobaTargetOrderFactory>("_orders", attr => attr.Code);
        AssertFactories<MobaTargetSelectAttribute, IMobaTargetSelectFactory>("_selects", attr => attr.Code);

        /*
         * 仅测试读取实际注册表，避免为验证工厂类型而给生产代码增加可变集合入口。
         */
        void AssertFactories<TAttribute, TFactory>(string fieldName, Func<TAttribute, int> getCode)
            where TAttribute : Attribute
            where TFactory : class
        {
            var expected = types.SelectMany(type => type.GetCustomAttributes<TAttribute>(inherit: false)
                .Select(attribute => (Code: getCode(attribute), Type: type))).OrderBy(entry => entry.Code);
            var field = typeof(MobaTargetQueryFactoryRegistry).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            var factories = Assert.IsType<Dictionary<int, TFactory>>(field?.GetValue(registry));
            Assert.NotEmpty(expected);
            Assert.Equal(factories.Count, factories.Values.Distinct(ReferenceEqualityComparer.Instance).Count());
            Assert.Equal(expected, factories.OrderBy(pair => pair.Key).Select(pair => (pair.Key, pair.Value!.GetType())));
        }
    }
}
