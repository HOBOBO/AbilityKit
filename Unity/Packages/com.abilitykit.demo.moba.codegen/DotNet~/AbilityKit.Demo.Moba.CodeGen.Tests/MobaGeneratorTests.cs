using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace AbilityKit.Demo.Moba.CodeGen.Tests;

public sealed class MobaGeneratorTests
{
    private static readonly CSharpParseOptions ParseOptions = new CSharpParseOptions(LanguageVersion.CSharp9);
    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(path => MetadataReference.CreateFromFile(path))
        .ToArray();

    [Fact]
    public void WorldManifest_IsDeterministicAndSorted()
    {
        const string source = """
            using System;
            namespace AbilityKit.Ability.World.DI
            {
                public enum WorldLifetime { Scoped, Singleton, Transient }
                public interface IWorldResolver { object Resolve(Type type); }
                public sealed class WorldContainerBuilder
                {
                    public void TryRegisterType(Type service, Type implementation, WorldLifetime lifetime) { }
                    public void TryRegister(Type service, Type implementation, WorldLifetime lifetime, Func<IWorldResolver, object> factory) { }
                }
            }
            namespace AbilityKit.Ability.World.Services.Attributes
            {
                [Flags] public enum WorldServiceProfile { All = -1 }
                [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
                public sealed class WorldServiceAttribute : Attribute
                {
                    public WorldServiceAttribute(Type type, AbilityKit.Ability.World.DI.WorldLifetime lifetime = 0, bool isDefault = true, WorldServiceProfile profile = WorldServiceProfile.All) { }
                }
            }
            namespace AbilityKit.Ability.World
            {
                public enum WorldSystemPhase { PreExecute, Execute, PostExecute }
                [AttributeUsage(AttributeTargets.Class)] public sealed class WorldSystemAttribute : Attribute
                {
                    public WorldSystemAttribute(int order = 0) { }
                    public WorldSystemPhase Phase { get; set; }
                }
            }
            namespace Entitas { public interface ISystem { } public interface IContexts { } }
            namespace AbilityKit.Demo.Moba.Systems
            {
                internal static partial class MobaGeneratedWorldServiceManifest { }
                internal static partial class MobaGeneratedWorldSystemManifest { }
                internal readonly struct MobaGeneratedWorldSystemDescriptor { }
            }
            namespace AbilityKit.Demo.Moba.Services
            {
                public interface IService { }
                [AbilityKit.Ability.World.Services.Attributes.WorldService(typeof(IService))] public sealed class ZService : IService { }
                [AbilityKit.Ability.World.Services.Attributes.WorldService(typeof(IService), isDefault: false)] public sealed class AService : IService { }
            }
            """;

        var first = Run(new MobaWorldManifestGenerator(), source);
        var second = Run(new MobaWorldManifestGenerator(), source);
        Assert.Equal(first.GeneratedText, second.GeneratedText);
        Assert.True(first.GeneratedText.IndexOf("AService", StringComparison.Ordinal) < first.GeneratedText.IndexOf("ZService", StringComparison.Ordinal));
    }

    [Fact]
    public void RollbackManifest_ReportsDuplicateKeys()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            namespace AbilityKit.Ability.FrameSync.Rollback
            {
                public interface IRollbackStateProvider { }
                public sealed class RollbackRegistry { }
            }
            namespace AbilityKit.Ability.World.DI { public interface IWorldResolver { } }
            namespace AbilityKit.Demo.Moba.Rollback
            {
                [AttributeUsage(AttributeTargets.Class)] public sealed class MobaRollbackProviderAttribute : Attribute
                { public MobaRollbackProviderAttribute(int key, bool autoResolve = false) { } }
                public readonly struct MobaGeneratedRollbackProviderDescriptor { }
                internal static partial class MobaGeneratedRollbackProviderManifest
                {
                    static partial void AddGeneratedDescriptors(List<MobaGeneratedRollbackProviderDescriptor> descriptors);
                    static partial void AddGeneratedResolved(AbilityKit.Ability.World.DI.IWorldResolver services, AbilityKit.Ability.FrameSync.Rollback.RollbackRegistry registry);
                }
                [MobaRollbackProvider(10)] public sealed class First : AbilityKit.Ability.FrameSync.Rollback.IRollbackStateProvider { }
                [MobaRollbackProvider(10)] public sealed class Second : AbilityKit.Ability.FrameSync.Rollback.IRollbackStateProvider { }
            }
            """;

        var result = Run(new MobaRegistrationManifestGenerator(), source);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.DuplicateRegistrationManifestKeyRuleId);
    }

    [Fact]
    public void RegistrationManifest_DoesNotGenerateForReferencedRuntimeAssembly()
    {
        const string runtimeSource = """
            using System;
            namespace AbilityKit.Demo.Moba.Services.EntityConstruction
            {
                public enum MobaEntityKind { Unknown, Hero }
                public sealed class MobaActorArchetypeRegistry { }
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class MobaActorArchetypeAttribute : Attribute
                { public MobaActorArchetypeAttribute(MobaEntityKind kind) { } }
                public static partial class MobaActorArchetypeAssembler
                {
                    static partial void AddGenerated(MobaActorArchetypeRegistry registry);
                }
            }
            """;
        var runtimeReference = CompileReference("ReferencedMobaRuntime", runtimeSource);

        var result = RunWithAdditionalReferences(
            new MobaRegistrationManifestGenerator(),
            new[] { runtimeReference },
            "public sealed class Consumer { }");

        Assert.Empty(result.GeneratedText);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlanActionSchema_GeneratesParsingValidationAndOptInAuthoring(bool completeAuthoring)
    {
        const string source = """
            using System;
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                public enum MobaPlanActionArgKind { Int, Float, Bool, BoolNonZero, Enum }
                [AttributeUsage(AttributeTargets.Struct)] public sealed class GenerateMobaPlanActionSchemaAttribute : Attribute
                {
                    public GenerateMobaPlanActionSchemaAttribute(string actionName) { }
                    public string AuthoringDisplayName { get; set; }
                    public string AuthoringCategory { get; set; }
                }
                [AttributeUsage(AttributeTargets.Parameter)] public sealed class MobaPlanActionArgAttribute : Attribute
                {
                    public MobaPlanActionArgAttribute(MobaPlanActionArgKind kind, double defaultValue, bool required, params string[] aliases) { }
                    public string DisplayName { get; set; }
                    public double Min { get; set; } = double.NaN;
                    public double Max { get; set; } = double.NaN;
                    public bool ValidateEnum { get; set; } = true;
                }
                public abstract class MobaPlanActionSchemaBase<T> { }
                [GenerateMobaPlanActionSchema("sample")]
                public readonly struct SampleArgs
                {
                    public SampleArgs([MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, true, "value", "legacy_value", Min = 1d)] int value) { }
                }
                public sealed partial class SampleSchema { }
                [GenerateMobaPlanActionSchema("authorable", AuthoringDisplayName = "Authorable"__CATEGORY__)]
                public readonly struct AuthorableArgs
                {
                    public AuthorableArgs([MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, true, "key", "legacy_key")] int key,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 0d, false, "enabled")] bool enabled) { }
                }
                public sealed partial class AuthorableSchema { }
            }
            """;

        var input = source.Replace("__CATEGORY__", completeAuthoring ? ", AuthoringCategory = \"Action/Test\"" : "", StringComparison.Ordinal);
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        var catalog = Assert.Single(result.GeneratedSources, generated => generated.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs");
        CompileReference("AuthoringCatalogTest", input + "\n" + catalog.SourceText + """

            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                internal static class AuthoringCatalogConsumer
                {
                    internal static string[] FieldNames()
                    {
                        var names = new System.Collections.Generic.List<string>();
                        foreach (var entry in MobaGeneratedPlanActionAuthoringCatalog.Enumerate())
                            foreach (var parameter in entry.Parameters)
                                names.Add(parameter.Name);
                        return names.ToArray();
                    }
                }
            }
            """);
        Assert.Contains("ReadInt(namedArgs, ctx, 0, \"value\", \"legacy_value\")", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("RequireNumericValue", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("ValidateNumericRange", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("yield return (\"sample\"", result.GeneratedText, StringComparison.Ordinal);
        if (!completeAuthoring)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId &&
                diagnostic.GetMessage().Contains("both a display name and a category", StringComparison.Ordinal));
            Assert.DoesNotContain("yield return (\"authorable\"", result.GeneratedText, StringComparison.Ordinal);
            return;
        }

        Assert.Empty(result.Diagnostics);
        Assert.Contains("yield return (\"authorable\", \"Authorable\", \"Action/Test\"", result.GeneratedText, StringComparison.Ordinal);
        var key = result.GeneratedText.IndexOf("(\"key\", (MobaPlanActionArgKind)0, true)", StringComparison.Ordinal);
        var enabled = result.GeneratedText.IndexOf("(\"enabled\", (MobaPlanActionArgKind)2, false)", StringComparison.Ordinal);
        Assert.True(key >= 0 && enabled > key);
        Assert.Contains("ReadInt(namedArgs, ctx, 0, \"key\", \"legacy_key\")", result.GeneratedText, StringComparison.Ordinal);
    }

    [Fact]
    public void PlanActionManifest_ReportsEmptyManifestWhenRuntimeContractExists()
    {
        const string source = """
            using System;
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                public interface IWorldResolver { }
                public abstract class NamedArgsPlanActionModuleBase<TArgs, TContext, TModule> { }
                public interface IMobaPlanActionMetadata { string ActionName { get; } }
                public abstract class MobaPlanActionModuleBase<TArgs, TModule> :
                    NamedArgsPlanActionModuleBase<TArgs, IWorldResolver, TModule>, IMobaPlanActionMetadata
                {
                    public string ActionName => "sample";
                }
                [AttributeUsage(AttributeTargets.Class)] public sealed class PlanActionModuleAttribute : Attribute { }
                public readonly struct MobaPlanActionDescriptor { }
                internal static partial class MobaGeneratedPlanActionManifest { }
            }
            """;

        var result = Run(new MobaPlanActionManifestGenerator(), source);

        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Id == MobaDiagnosticIds.EmptyPlanActionManifestRuleId);
    }

    [Fact]
    public void EventMappingManifest_ReportsEmptyManifestWhenRuntimeContractExists()
    {
        const string source = """
            using System;
            namespace AbilityKit.Demo.Moba.Systems
            {
                [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true)]
                public sealed class MobaTriggerEventAttribute : Attribute
                {
                    public MobaTriggerEventAttribute(string eventId, Type argsType, bool isPrefix = false) { }
                }
                internal static partial class MobaGeneratedEventMappingManifest { }
            }
            """;

        var result = Run(new MobaEventMappingManifestGenerator(), source);

        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Id == MobaDiagnosticIds.EmptyEventMappingManifestRuleId);
    }

    [Fact]
    public void EventMappingManifest_AcceptsOmittedOptionalMappingKind()
    {
        const string source = """
            using System;
            namespace AbilityKit.Demo.Moba.Systems
            {
                [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true)]
                public sealed class MobaTriggerEventAttribute : Attribute
                {
                    public MobaTriggerEventAttribute(string eventId, Type argsType, bool isPrefix = false) { }
                }
                internal static partial class MobaGeneratedEventMappingManifest { }
                [MobaTriggerEvent("structure.destroyed", typeof(StructureArgs))]
                [MobaTriggerEvent("minion.", typeof(MinionArgs), true)]
                internal static class EventMappings { }
                internal sealed class StructureArgs { }
                internal sealed class MinionArgs { }
            }
            """;

        var result = Run(new MobaEventMappingManifestGenerator(), source);

        Assert.Contains("AddExact<global::AbilityKit.Demo.Moba.Systems.StructureArgs>(registry, \"structure.destroyed\"", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("AddPrefix<global::AbilityKit.Demo.Moba.Systems.MinionArgs>(registry, \"minion.\"", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.EmptyEventMappingManifestRuleId);
    }

    [Fact]
    public void PayloadAccessor_GeneratesLegacyAndConversionPaths()
    {
        const string source = """
            using System;
            namespace AbilityKit.Demo.Moba
            {
                public enum PayloadAccessorValueKind { Int, Double, Enum, Bool, Fixed64, ClampMinOneInt }
                [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)] public sealed class GeneratePayloadFieldIdsAttribute : Attribute
                { public GeneratePayloadFieldIdsAttribute(Type catalog, string method, bool legacy, params string[] fields) { } }
                [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)] public sealed class GeneratePayloadAccessorAttribute : Attribute
                { public GeneratePayloadAccessorAttribute(Type payload, Type catalog, string field, string member, PayloadAccessorValueKind kind, bool legacy = false) { } }
                public static class Fields
                {
                    public const string Level = "level";
                    public static int FieldId(string value) => 1;
                    public static int LegacyFieldId(string value) => 2;
                }
                public sealed class Payload { public int Level { get; set; } }
                [GeneratePayloadFieldIds(typeof(Fields), "SupportsField", true, nameof(Fields.Level))]
                [GeneratePayloadAccessor(typeof(Payload), typeof(Fields), nameof(Fields.Level), nameof(Payload.Level), PayloadAccessorValueKind.ClampMinOneInt, true)]
                public sealed partial class Accessor { }
            }
            """;

        var result = Run(new MobaPayloadFieldIdsGenerator(), source);
        Assert.Contains("fieldId == LevelId || fieldId == LevelLegacyId", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("global::System.Math.Max(1, args.Level)", result.GeneratedText, StringComparison.Ordinal);
    }

    private static GeneratorResult Run(ISourceGenerator generator, params string[] sources)
    {
        return RunWithAdditionalReferences(generator, Array.Empty<MetadataReference>(), sources);
    }

    private static GeneratorResult RunWithAdditionalReferences(
        ISourceGenerator generator,
        IReadOnlyList<MetadataReference> additionalReferences,
        params string[] sources)
    {
        var trees = sources.Select(source => CSharpSyntaxTree.ParseText(source, ParseOptions)).ToArray();
        var compilation = CSharpCompilation.Create(
            "GeneratorTests",
            trees,
            References.Concat(additionalReferences),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new[] { generator }, parseOptions: ParseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);
        var runResult = driver.GetRunResult();
        var generated = runResult.Results.SelectMany(result => result.GeneratedSources).ToArray();
        return new GeneratorResult(string.Join("\n", generated.Select(source => source.SourceText.ToString())),
            diagnostics.Concat(runResult.Diagnostics).ToArray(), generated);
    }

    private static MetadataReference CompileReference(string assemblyName, string source)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName,
            new[] { CSharpSyntaxTree.ParseText(source, ParseOptions) },
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success)
            throw new InvalidOperationException(string.Join(Environment.NewLine, result.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private sealed record GeneratorResult(string GeneratedText, IReadOnlyList<Diagnostic> Diagnostics,
        IReadOnlyList<GeneratedSourceResult> GeneratedSources);
}
