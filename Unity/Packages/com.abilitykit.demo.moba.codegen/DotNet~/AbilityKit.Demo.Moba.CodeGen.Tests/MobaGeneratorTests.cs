using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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

    private const string WorldContracts = """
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
                [Flags] public enum WorldServiceProfile { All = -1, Client = 1, Server = 2 }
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
                internal static partial class MobaGeneratedWorldServiceManifest
                {
                    private static partial void AddGenerated(AbilityKit.Ability.World.DI.WorldContainerBuilder builder,
                        AbilityKit.Ability.World.Services.Attributes.WorldServiceProfile profile);
                }
                internal static partial class MobaGeneratedWorldSystemManifest
                {
                    private static partial void AddGenerated(System.Collections.Generic.List<MobaGeneratedWorldSystemDescriptor> descriptors);
                }
                internal readonly struct MobaGeneratedWorldSystemDescriptor { }
            }
            namespace AbilityKit.Demo.Moba.Services
            {
                public interface IService { }
                [AbilityKit.Ability.World.Services.Attributes.WorldService(typeof(IService))] public sealed class ZService : IService { }
                [AbilityKit.Ability.World.Services.Attributes.WorldService(typeof(IService), isDefault: false)] public sealed class AService : IService { }
            }
            """;

    [Fact]
    public void WorldManifest_IsDeterministicAndSorted()
    {
        var first = Run(new MobaWorldManifestGenerator(), WorldContracts);
        var second = Run(new MobaWorldManifestGenerator(), WorldContracts);
        Assert.Empty(first.Diagnostics);
        Assert.Equal(first.GeneratedText, second.GeneratedText);
        CompileReference("World", WorldContracts + first.GeneratedText);
        Assert.True(first.GeneratedText.LastIndexOf("ZService", StringComparison.Ordinal) <
                    first.GeneratedText.LastIndexOf("AService", StringComparison.Ordinal));
        Assert.True(first.GeneratedText.IndexOf("AService", StringComparison.Ordinal) < first.GeneratedText.IndexOf("ZService", StringComparison.Ordinal));
    }

    [Fact]
    public void WorldManifest_UsesIndividualAliasProfiles()
    {
        const string entries = """
            namespace AbilityKit.Demo.Moba.Services
            {
                using AbilityKit.Ability.World.Services.Attributes;
                public interface IClient { }
                public interface IServer { }
                [WorldService(typeof(IClient), profile: WorldServiceProfile.Client)]
                [WorldService(typeof(IServer), profile: WorldServiceProfile.Server)]
                public record Shared : IClient, IServer;
            }
            """;
        var result = Run(new MobaWorldManifestGenerator(), WorldContracts, entries);
        Assert.Empty(result.Diagnostics);
        CompileReference("WithProfiles", WorldContracts + entries + result.GeneratedText);
        var normalized = result.GeneratedText.Replace("\r", "", StringComparison.Ordinal);
        Assert.Contains("& 1) != 0)\n                builder.TryRegister(typeof(global::AbilityKit.Demo.Moba.Services.IClient)", normalized, StringComparison.Ordinal);
        Assert.Contains("& 2) != 0)\n                builder.TryRegister(typeof(global::AbilityKit.Demo.Moba.Services.IServer)", normalized, StringComparison.Ordinal);
    }

    [Fact]
    public void WorldManifest_RejectsInaccessibleSystemConstructorAndMissingServices()
    {
        const string invalid = """
            [AbilityKit.Ability.World.WorldSystem(4)] class BadSystem : Entitas.ISystem
            {
                protected BadSystem(Entitas.IContexts contexts, AbilityKit.Ability.World.DI.IWorldResolver resolver) { }
            }
            """;
        var bad = Run(new MobaWorldManifestGenerator(), WorldContracts, invalid);
        Assert.Equal("AKSG7004", Assert.Single(bad.Diagnostics).Id);
        var empty = Run(new MobaWorldManifestGenerator(), WorldContracts.Replace("Moba.Services", "Moba.Other", StringComparison.Ordinal));
        Assert.Equal("AKSG7001", Assert.Single(empty.Diagnostics).Id);
    }

    private const string RollbackContracts = """
            using System;
            using System.Collections.Generic;
            namespace AbilityKit.Ability.FrameSync.Rollback
            {
                public interface IRollbackStateProvider { }
                public sealed class RollbackRegistry { }
            }
            namespace AbilityKit.Ability.World.DI { public interface IWorldResolver { bool TryResolve<T>(out T provider); } }
            namespace AbilityKit.Demo.Moba.Rollback
            {
                [AttributeUsage(AttributeTargets.Class)] public sealed class MobaRollbackProviderAttribute : Attribute
                { public MobaRollbackProviderAttribute(int key, bool autoResolve = false) { } }
                internal static partial class MobaGeneratedRollbackProviderManifest
                {
                    static void RegisterProvider(AbilityKit.Ability.FrameSync.Rollback.RollbackRegistry registry, AbilityKit.Ability.FrameSync.Rollback.IRollbackStateProvider provider, int key) { }
                    private static partial void AddGeneratedResolved(AbilityKit.Ability.World.DI.IWorldResolver services, AbilityKit.Ability.FrameSync.Rollback.RollbackRegistry registry);
                }
            }
            """;

    [Theory]
    [InlineData("[MobaRollbackProvider(10)]", "AKSG7102")]
    [InlineData("[MobaRollbackProvider(0)]", "AKSG7101")]
    public void RollbackManifest_ReportsDuplicateOrInvalidKeys(string attribute, string expectedId)
    {
        var entries = $$"""
            namespace AbilityKit.Demo.Moba.Rollback
            {
                [MobaRollbackProvider(10)] public sealed class First : AbilityKit.Ability.FrameSync.Rollback.IRollbackStateProvider { }
                {{attribute}} public sealed class Second : AbilityKit.Ability.FrameSync.Rollback.IRollbackStateProvider { }
            }
            """;
        var result = Run(new MobaRegistrationManifestGenerator(), RollbackContracts, entries);
        Assert.Equal(expectedId, Assert.Single(result.Diagnostics).Id);
    }

    [Fact]
    public void RollbackManifest_EmitsOnlyAutoResolvedProvidersWithoutDescriptorTable()
    {
        const string entries = """
            namespace AbilityKit.Demo.Moba.Rollback
            {
                [MobaRollbackProvider(20, true)] public sealed class Later : AbilityKit.Ability.FrameSync.Rollback.IRollbackStateProvider { }
                [MobaRollbackProvider(10, true)] public sealed class Earlier : AbilityKit.Ability.FrameSync.Rollback.IRollbackStateProvider { }
                [MobaRollbackProvider(30)] public sealed class Manual : AbilityKit.Ability.FrameSync.Rollback.IRollbackStateProvider { }
                [System.Obsolete] public sealed class ConditionalManual : AbilityKit.Ability.FrameSync.Rollback.IRollbackStateProvider { }
            }
            """;
        var result = Run(new MobaRegistrationManifestGenerator(), RollbackContracts, entries);
        Assert.Empty(result.Diagnostics);
        Assert.DoesNotContain("Descriptor", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("Manual", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("RegisterProvider(registry, provider0, 10)", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("RegisterProvider(registry, provider1, 20)", result.GeneratedText, StringComparison.Ordinal);
        Assert.True(result.GeneratedText.IndexOf("Earlier", StringComparison.Ordinal) < result.GeneratedText.IndexOf("Later", StringComparison.Ordinal));
        CompileReference("Rollback", RollbackContracts + entries + result.GeneratedText);
    }

    private const string ExplicitContracts = """
        using System;
        namespace AbilityKit.Demo.Moba.Services.EntityConstruction
        {
            public interface IMobaActorInitializerStep { }
            public sealed class MobaActorInitializerAttribute : Attribute
            { public MobaActorInitializerAttribute(string id, int order) { } }
        }
        namespace AbilityKit.Demo.Moba.Services
        {
            public interface IMobaDamagePipelineStage { }
            public sealed class MobaDamageStageAttribute : Attribute
            { public MobaDamageStageAttribute(string id, int order, string evt, bool core = false) { } }
            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
            public sealed class MobaSkillPhaseAttribute : Attribute
            { public MobaSkillPhaseAttribute(int phase) { } }
        }
        """;

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeRegistrations(string body, bool external = false)
    {
        var source = "using AbilityKit.Demo.Moba.Services; using AbilityKit.Demo.Moba.Services.EntityConstruction;\n" + body;
        var compilation = CSharpCompilation.Create("Test", new[] { CSharpSyntaxTree.ParseText(source, ParseOptions) },
            References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        compilation = external ? compilation.AddReferences(CompileReference("Runtime", ExplicitContracts))
            : compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(ExplicitContracts, ParseOptions));
        Assert.DoesNotContain(compilation.GetDiagnostics(), item => item.Severity == DiagnosticSeverity.Error);
        return await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MobaExplicitRegistrationAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
    }

    [Fact]
    public async Task ExplicitRegistrations_ValidateWithoutManifestShellsOrGeneratedOutput()
    {
        const string source = """
            [MobaActorInitializer("base", 1000)] class Model : IMobaActorInitializerStep { }
            [MobaDamageStage("base", 1000, "base", true)] class Base : IMobaDamagePipelineStage { }
            [MobaDamageStage("next", 1001, "next")] class Next : IMobaDamagePipelineStage { }
            [MobaSkillPhase(1000), MobaSkillPhase(2)] class Phase { }
            """;
        Assert.Empty(await AnalyzeRegistrations(source));
        var result = Run(new MobaRegistrationManifestGenerator(), ExplicitContracts,
            "using AbilityKit.Demo.Moba.Services; using AbilityKit.Demo.Moba.Services.EntityConstruction;\n" + source,
            """
            namespace AbilityKit.Demo.Moba.Services.EntityConstruction { static partial class MobaGeneratedActorInitializerManifest { } }
            namespace AbilityKit.Demo.Moba.Services {
                static partial class MobaGeneratedDamageStageManifest { }
                static partial class MobaGeneratedSkillPhaseManifest { }
            }
            """);
        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.GeneratedText);
    }

    [Fact]
    public async Task ExplicitRegistrations_ReportEachConflictingKeyOnceWithBothSites()
    {
        const string source = """
            [MobaActorInitializer("a", 1)] class Step1 : IMobaActorInitializerStep { }
            [MobaActorInitializer("a", 1)] class Step2 : IMobaActorInitializerStep { }
            [MobaDamageStage("b", 1001, "e")] class Damage1 : IMobaDamagePipelineStage { }
            [MobaDamageStage("b", 1002, "e")] class Damage2 : IMobaDamagePipelineStage { }
            [MobaSkillPhase(1), MobaSkillPhase(1)] class Phases { }
            """;
        var diagnostics = await AnalyzeRegistrations(source);
        Assert.Equal(5, diagnostics.Length);
        Assert.All(diagnostics, item =>
        {
            Assert.Equal("AKSG7102", item.Id);
            Assert.True(Assert.Single(item.AdditionalLocations).SourceSpan.Start < item.Location.SourceSpan.Start);
        });
        Assert.Empty(await AnalyzeRegistrations(source, external: true));
    }

    [Fact]
    public async Task ExplicitRegistrations_RejectInvalidContractsAndReservedBoundaries()
    {
        var diagnostics = await AnalyzeRegistrations("""
            [MobaActorInitializer("step", 1)] class MissingInterface { }
            [MobaActorInitializer(" ", 2)] class Empty : IMobaActorInitializerStep { }
            [MobaDamageStage("a", 1001, "")] class EmptyEvent : IMobaDamagePipelineStage { }
            [MobaDamageStage("b", 2000, "e")] class Reserved : IMobaDamagePipelineStage { }
            [MobaDamageStage("c", 4000, "f")] class Last : IMobaDamagePipelineStage { }
            """);
        Assert.Equal(5, diagnostics.Length);
        Assert.All(diagnostics, item => Assert.Equal("AKSG7101", item.Id));
    }

    [Fact]
    public async Task ProjectileEmitterAnalyzer_UsesExternalDiscoveryContractWithoutManifest()
    {
        var runtime = CompileReference("EmitterRuntime", """
            namespace AbilityKit.Demo.Moba.Services.Projectile.Launch
            {
                public interface IMobaProjectileLaunchSequence { }
                public sealed class MobaProjectileEmitterAttribute : System.Attribute
                {
                    public MobaProjectileEmitterAttribute(int kind) { }
                    public int Priority { get; set; }
                    public bool IsDefault { get; set; }
                }
            }
            """);
        const string source = """
            using AbilityKit.Demo.Moba.Services.Projectile.Launch;
            public class Extension
            {
                [MobaProjectileEmitter(1, IsDefault = true)]
                private sealed class First : IMobaProjectileLaunchSequence { public First() { } }
                [MobaProjectileEmitter(1)] public sealed class Second : IMobaProjectileLaunchSequence { }
                [MobaProjectileEmitter(1, Priority = 2)] public sealed class Higher : IMobaProjectileLaunchSequence { }
                [MobaProjectileEmitter(2, IsDefault = true)] public sealed class Other : IMobaProjectileLaunchSequence { }
                [MobaProjectileEmitter(3)] public sealed class Hidden : IMobaProjectileLaunchSequence { internal Hidden() { } }
                [MobaProjectileEmitter(4)] public class DerivedOnly : IMobaProjectileLaunchSequence { protected internal DerivedOnly() { } }
                [MobaProjectileEmitter(5)] public class Optional : IMobaProjectileLaunchSequence { public Optional(int value = 0) { } }
            }
            """;
        var compilation = CSharpCompilation.Create("Extension", new[] { CSharpSyntaxTree.ParseText(source, ParseOptions) },
            References.Append(runtime), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.DoesNotContain(compilation.GetDiagnostics(), item => item.Severity == DiagnosticSeverity.Error);
        var diagnostics = await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MobaProjectileEmitterAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
        Assert.Equal(new[] { "AKSG5001", "AKSG5001", "AKSG5001", "AKSG5002", "AKSG5003" }, diagnostics.Select(item => item.Id).OrderBy(id => id));
        Assert.All(diagnostics.Where(item => item.Id == "AKSG5001"), item =>
            Assert.Contains("public parameterless constructor", item.GetMessage()));
    }

    private const string ArchetypeContract = """
        namespace AbilityKit.Demo.Moba.Services.EntityConstruction
        {
            public enum MobaEntityKind { Unknown, Hero, Minion }
            public sealed class MobaActorArchetypeAttribute : System.Attribute
            { public MobaActorArchetypeAttribute(MobaEntityKind kind) { } }
            public sealed class MobaActorArchetypeRegistry
            {
                public delegate int Factory(int context, in int info);
                public void Register(MobaEntityKind kind, Factory factory) { }
            }
            public static partial class MobaActorArchetypeAssembler
            {
                private static partial void AddGenerated(MobaActorArchetypeRegistry registry);
            }
        }
        """;

    private static string ArchetypeFactory(string kind, string name) => $$"""
        namespace AbilityKit.Demo.Moba.Services.EntityConstruction
        {
            public static partial class MobaActorArchetypeAssembler
            {
                [MobaActorArchetype({{kind}})] private static int {{name}}(int context, in int info) => info;
            }
        }
        """;

    [Fact]
    public void ArchetypeManifest_IsRequiredCompilableAndIndependentOfSourceOrder()
    {
        var hero = ArchetypeFactory("MobaEntityKind.Hero", "CreateHero");
        var minion = ArchetypeFactory("MobaEntityKind.Minion", "CreateMinion");
        var result = Run(new MobaRegistrationManifestGenerator(), ArchetypeContract, minion, hero);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(result.GeneratedText, Run(new MobaRegistrationManifestGenerator(), ArchetypeContract, hero, minion).GeneratedText);
        Assert.Equal(2, result.GeneratedText.Split("registry.Register(").Length - 1);
        var source = ArchetypeContract + "\n" + hero + "\n" + minion;
        var input = CSharpCompilation.Create("Archetypes", new[] { CSharpSyntaxTree.ParseText(source, ParseOptions) },
            References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Contains(input.GetDiagnostics(), item => item.Id == "CS8795");
        CompileReference("GeneratedArchetypes", source + "\n" + result.GeneratedText);
    }

    [Fact]
    public void ArchetypeManifest_ReportsMissingDuplicateAndUnknownKinds()
    {
        var result = Run(new MobaRegistrationManifestGenerator(), ArchetypeContract,
            ArchetypeFactory("MobaEntityKind.Hero", "CreateHero"), ArchetypeFactory("MobaEntityKind.Hero", "Second"),
            ArchetypeFactory("MobaEntityKind.Unknown", "Unknown"), ArchetypeFactory("(MobaEntityKind)99", "Invalid"));
        Assert.Single(result.Diagnostics, item => item.Id == "AKSG7102");
        Assert.Equal(3, result.Diagnostics.Count(item => item.Id == "AKSG7101"));
        Assert.Contains(result.Diagnostics, item => item.Id == "AKSG7101" && item.GetMessage().Contains("Minion"));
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

    private const string PlanActionAuthoringSource = """
            using System;
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                public enum MobaPlanActionArgKind { Int, Float, Bool, BoolNonZero, Enum, BlackboardIntegerOutput, BlackboardNumberOutput, TargetRequest, Magnitude, String, NumericReference, Presence, ResolvedNumberPresence, ConstructorDefault, PositiveIntList, Custom, ConstantBool }
                public enum MobaPlanActionConstantPolicy { None, DomainValidated, ValidateExactAliases }
                public enum MobaPlanActionPresenceRuleKind { MutualExclusion, CoPresence, Dependency, Required, RequiredAll }
                public enum MobaPlanActionPresenceMatch { IndexedAliases, ExactAliases, OrdinalKeys }
                [AttributeUsage(AttributeTargets.Struct, AllowMultiple = true)] public sealed class MobaPlanActionNonEmptyStringAttribute : Attribute
                {
                    public MobaPlanActionNonEmptyStringAttribute(string field, string diagnostic) { }
                    public MobaPlanActionPresenceMatch Match { get; set; }
                }
                [AttributeUsage(AttributeTargets.Struct, AllowMultiple = true)] public sealed class MobaPlanActionConstantRangeAttribute : Attribute
                {
                    public MobaPlanActionConstantRangeAttribute(string field, double min, double max, string diagnostic) { }
                    public MobaPlanActionPresenceMatch Match { get; set; }
                    public bool Integral { get; set; }
                    public bool AllowNumericReferences { get; set; }
                }
                [AttributeUsage(AttributeTargets.Struct, AllowMultiple = true)] public sealed class MobaPlanActionPresenceRuleAttribute : Attribute
                {
                    public MobaPlanActionPresenceRuleAttribute(MobaPlanActionPresenceRuleKind kind, string[] first, string[] second, string message) { }
                    public MobaPlanActionPresenceRuleAttribute(MobaPlanActionPresenceRuleKind kind, string[] fields, string displayName) { }
                    public MobaPlanActionPresenceMatch Match { get; set; }
                    public bool UseLiteralDiagnostic { get; set; }
                    public string[] RequiredAliases { get; set; }
                }
                [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)] public sealed class MobaPlanActionAuthoringFieldAttribute : Attribute
                {
                    public MobaPlanActionAuthoringFieldAttribute(string name, MobaPlanActionArgKind kind, bool required = false) { }
                    public MobaPlanActionConstantPolicy ConstantPolicy { get; set; }
                }
                [AttributeUsage(AttributeTargets.Field)] public sealed class MobaPlanActionOptionAttribute : Attribute
                {
                    public MobaPlanActionOptionAttribute(string displayName) { }
                }
                [AttributeUsage(AttributeTargets.Struct)] public sealed class GenerateMobaPlanActionSchemaAttribute : Attribute
                {
                    public GenerateMobaPlanActionSchemaAttribute(string actionName) { }
                    public string AuthoringDisplayName { get; set; }
                    public bool AdditionalValidation { get; set; }
                    public bool RequireEmptyArguments { get; set; }
                    public bool PresenceAfterAdditionalValidation { get; set; }
                    public string FactoryMethod { get; set; }
                    public bool FactoryUsesParseContext { get; set; }
                    public string[] MagnitudeAlternativeFields { get; set; }
                    public string MagnitudeConflictError { get; set; }
                    public string MagnitudeMissingError { get; set; }
                    public string AuthoringCategory { get; set; }
                    public string AuthoringDisplayAfter { get; set; }
                    public string[] AuthoringDisplayFields { get; set; }
                }
                [AttributeUsage(AttributeTargets.Struct, AllowMultiple = true)] public sealed class MobaPlanActionSchemaVariantAttribute : Attribute
                {
                    public MobaPlanActionSchemaVariantAttribute(string actionName, Type schemaType, string displayName) { }
                    public bool ShareTraceCandidates { get; set; }
                    public string[] AuthoringRequiredFields { get; set; }
                    public string[] AuthoringOptionalFields { get; set; }
                }
                [AttributeUsage(AttributeTargets.Parameter)] public sealed class MobaPlanActionArgAttribute : Attribute
                {
                    public MobaPlanActionArgAttribute(MobaPlanActionArgKind kind, double defaultValue, bool required, params string[] aliases) { }
                    public string DisplayName { get; set; }
                    public double Min { get; set; } = double.NaN;
                    public double Max { get; set; } = double.NaN;
                    public bool ValidateEnum { get; set; } = true;
                    public string ReaderMethod { get; set; }
                    public Type ReaderType { get; set; }
                    public string[] ReaderInputs { get; set; }
                    public bool RequirePresenceOnly { get; set; }
                    public bool UseTargetParseContext { get; set; } = true;
                    public string MagnitudeFallback { get; set; }
                    public bool MagnitudeUseZeroFallback { get; set; }
                    public bool ValidateMagnitudeTerms { get; set; } = true;
                    public string MagnitudeSnapshotCaptureError { get; set; }
                    public bool RequireMagnitudeOrFallback { get; set; }
                    public string AuthoringRequiredGroup { get; set; }
                    public Type AuthoringOptionEnum { get; set; }
                    public bool AuthoringNumericEnum { get; set; }
                    public bool AuthoringHidden { get; set; }
                    public string AuthoringSemanticId { get; set; }
                    public bool AuthoringValidateConstant { get; set; } = true;
                    public bool AuthoringRequired { get; set; }
                    public MobaPlanActionConstantPolicy ConstantPolicy { get; set; }
                }
                public abstract class MobaPlanActionSchemaBase<T> { }
                [GenerateMobaPlanActionSchema("sample")]
                public readonly struct SampleArgs
                {
                    public SampleArgs([MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, true, "value", "legacy_value", Min = 1d)] int value) { }
                }
                public sealed partial class SampleSchema { }
                [GenerateMobaPlanActionSchema("authorable"__AUTHORING__)]
                public readonly struct AuthorableArgs
                {
                    public AuthorableArgs([MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, true, "key", "legacy_key"__KEY__)] int key,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 0d, false, "enabled"__ENABLED__)] bool enabled,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1d, false, "amount")] double amount,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, false, "tail"__TAIL__)] int tail) { }
                }
                public sealed partial class AuthorableSchema { }
            }
            """;

    private const string CompleteAuthoring = ", AuthoringDisplayName = \"Authorable\", AuthoringCategory = \"Action/Test\"";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlanActionSchema_IndexesSharedNumericValidationWithoutChangingPresenceOrder(bool validateEnum)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", ", Min = 1d, Max = 3d").Replace("__ENABLED__", "").Replace("__TAIL__", "")
            .Replace("[MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, false, \"tail\")] int tail",
                $"[MobaPlanActionArg(MobaPlanActionArgKind.Enum, 0d, false, \"tail\", AuthoringNumericEnum = true, ValidateEnum = {(validateEnum ? "true" : "false")})] Mode tail")
            .Replace("public readonly struct AuthorableArgs", "[MobaPlanActionSchemaVariant(\"variant\", typeof(VariantSchema), \"Variant\")] public readonly struct AuthorableArgs")
            .Replace("public sealed partial class AuthorableSchema { }", "public enum Mode { A, B } public partial class AuthorableSchema { } public sealed partial class VariantSchema : AuthorableSchema { }");
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Equal(1, schema.Split(new[] { "ValidateNumericRange(" }, StringSplitOptions.None).Length - 1);
        Assert.Equal(validateEnum ? 1 : 0, schema.Split(new[] { "ValidateEnumValue<" }, StringSplitOptions.None).Length - 1);
        Assert.True(schema.IndexOf("RequireNumericValue(", StringComparison.Ordinal) < schema.IndexOf("if (!ValidateDeclaredValue0(args, out error)", StringComparison.Ordinal));
        Assert.Contains("ValidateDeclaredValue0(args, out var error0)", schema);
        Assert.Contains("\"key\", \"legacy_key\"", schema);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionValidationCatalog.g.cs").SourceText.ToString();
        Assert.Contains("AuthorableSchema.Instance.ValidateNumericConstants", catalog);
        Assert.Contains("VariantSchema.Instance.ValidateNumericConstants", catalog);
        Assert.DoesNotContain("SampleSchema.Instance.ValidateNumericConstants", catalog);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PlanActionSchema_GeneratesConstantRangesAndSharesAuthoringConstraint(bool rangesFirst, bool allowReferences)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring + (rangesFirst ? ", PresenceAfterAdditionalValidation = true" : ""))
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "")
            .Replace("\"tail\")] int tail", "\"tail\", \"legacy_tail\")] int tail")
            .Replace("public readonly struct AuthorableArgs", """
                [MobaPlanActionConstantRange("tail", 0d, 1d, "invalid tail", Integral = true, Match = MobaPlanActionPresenceMatch.OrdinalKeys, AllowNumericReferences = __ALLOW_REFERENCES__)]
                [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.MutualExclusion, new[] { "amount" }, new[] { "tail" }, "conflict")]
                [MobaPlanActionSchemaVariant("variant", typeof(VariantSchema), "Variant")]
                public readonly struct AuthorableArgs
                """)
            .Replace("__ALLOW_REFERENCES__", allowReferences ? "true" : "false")
            .Replace("public sealed partial class AuthorableSchema { }", "public partial class AuthorableSchema { } public sealed partial class VariantSchema : AuthorableSchema { }");
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Equal(1, schema.Split(new[] { "new MobaPlanActionConstantConstraint(" }, StringSplitOptions.None).Length - 1);
        Assert.Contains($"new MobaPlanActionConstantConstraint((MobaPlanActionPresenceMatch)2, \"invalid tail\", new string[] {{ \"tail\", \"legacy_tail\" }}, 0d, 1d, true, {(allowReferences ? "true" : "false")})", schema);
        const string fullValidation = "if (!ValidateConstantArguments(args, ConstantConstraints, MobaPlanActionConstantProjection.All, out error)) return false;";
        Assert.Contains(fullValidation, schema);
        Assert.Equal(rangesFirst, schema.IndexOf(fullValidation, StringComparison.Ordinal) < schema.IndexOf("error = rule.Validate(ActionName, args)", StringComparison.Ordinal));
        Assert.Contains("if (!ValidateConstantArguments(args, ConstantConstraints, MobaPlanActionConstantProjection.Numeric, out var rangeError)) return rangeError;", schema);
        Assert.DoesNotContain("TryValidateAdditionalArgs", schema);
        var authoring = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        Assert.Contains($"(\"tail\", (MobaPlanActionArgKind)0, false, null, false, null, null, {(allowReferences ? "false" : "true")})", authoring);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionValidationCatalog.g.cs").SourceText.ToString();
        Assert.Contains("AuthorableSchema.Instance.ValidateNumericConstants", catalog);
        Assert.Contains("VariantSchema.Instance.ValidateNumericConstants", catalog);
    }

    [Theory]
    [InlineData("DomainValidated")]
    [InlineData("ValidateExactAliases")]
    public void PlanActionSchema_RejectsReferenceRangeWithConstantOnlyPolicy(string policy)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "")
            .Replace("\"tail\")] int tail", $"\"tail\", ConstantPolicy = MobaPlanActionConstantPolicy.{policy})] int tail")
            .Replace("public readonly struct AuthorableArgs", "[MobaPlanActionConstantRange(\"tail\", 0d, 1d, \"invalid tail\", AllowNumericReferences = true)] public readonly struct AuthorableArgs");
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId && diagnostic.GetMessage().Contains("constant range"));
        Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("\"key\", 0d, 1d, \"invalid\"")]
    [InlineData("\"missing\", 0d, 1d, \"invalid\"")]
    [InlineData("\"enabled\", 0d, 1d, \"invalid\"")]
    [InlineData("\"tail\", 1d, 0d, \"invalid\"")]
    [InlineData("\"tail\", double.NaN, 1d, \"invalid\"")]
    [InlineData("\"tail\", 0.1d, 0.9d, \"invalid\", Integral = true")]
    [InlineData("\"tail\", 0d, 1d, \"\"")]
    [InlineData("\"tail\", 0d, 1d, \"invalid\", Match = (MobaPlanActionPresenceMatch)9")]
    public void PlanActionSchema_RejectsInvalidConstantRanges(string declaration)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "")
            .Replace("public readonly struct AuthorableArgs", $"[MobaPlanActionConstantRange({declaration})] public readonly struct AuthorableArgs");
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.GetMessage().Contains("constant range"));
    }

    [Theory]
    [InlineData("tail", false, true)]
    [InlineData("tail", true, false)]
    [InlineData("amount", false, false)]
    [InlineData("missing", false, false)]
    public void PlanActionSchema_ProjectsDeclaredTextOnlyAsConstantSource(string field, bool repeated, bool valid)
    {
        var declaration = $"[MobaPlanActionNonEmptyString(\"{field}\", \"invalid text\")]";
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "")
            .Replace("MobaPlanActionArgKind.Int, 0d, false, \"tail\")] int tail", "MobaPlanActionArgKind.String, 0d, false, \"tail\", \"legacy_tail\")] string tail")
            .Replace("public readonly struct AuthorableArgs", declaration + (repeated ? declaration : "") +
                " [MobaPlanActionSchemaVariant(\"variant\", typeof(VariantSchema), \"Variant\")] public readonly struct AuthorableArgs")
            .Replace("public sealed partial class AuthorableSchema { }", "public partial class AuthorableSchema { } public sealed partial class VariantSchema : AuthorableSchema { }");
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, item => item.Severity == DiagnosticSeverity.Error && item.GetMessage().Contains("non-empty string"));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("new MobaPlanActionConstantConstraint((MobaPlanActionPresenceMatch)1, \"invalid text\", new string[] { \"tail\", \"legacy_tail\" })", schema);
        Assert.Contains("ValidateConstantArguments(args, ConstantConstraints, MobaPlanActionConstantProjection.All, out error)", schema);
        Assert.Contains("ValidateConstantArguments(args, ConstantConstraints, MobaPlanActionConstantProjection.Text, out var error)", schema);
        Assert.DoesNotContain("ValidateNumericConstants", schema);
        var validation = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionValidationCatalog.g.cs").SourceText.ToString();
        Assert.Contains("GetTextLiteralValidator(string actionName)", validation);
        Assert.Contains("AuthorableSchema.Instance.ValidateTextLiterals", validation);
        Assert.Contains("VariantSchema.Instance.ValidateTextLiterals", validation);
        Assert.DoesNotContain("SampleSchema.Instance.ValidateTextLiterals", validation);
        var authoring = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        Assert.Contains("(\"tail\", (MobaPlanActionArgKind)9, false, null, false, null, null, true)", authoring);
    }

    private const string TraceCandidateDeclarations = """
            namespace AbilityKit.Demo.Moba.Services
            {
                public enum MobaExecutionKind : byte { None = 0, BuffApply = 20, ProjectileLaunch = 30, PresentationPlay = 80, PresentationStop = 81 }
            }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                [AttributeUsage(AttributeTargets.Struct, AllowMultiple = true)]
                public sealed class MobaPlanActionTraceCandidateAttribute : Attribute
                {
                    public MobaPlanActionTraceCandidateAttribute(MobaExecutionKind kind, string idField) { }
                    public string RequiredIdField { get; set; }
                    public string NonZeroField { get; set; }
                    public MobaExecutionKind NonZeroKind { get; set; }
                }
            }
            """;

    private static string TraceCandidateInput(string declarations) => PlanActionAuthoringSource
        .Replace("__AUTHORING__", CompleteAuthoring).Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "")
        .Replace("MobaPlanActionArgKind.Bool, 0d", "MobaPlanActionArgKind.BoolNonZero, 0d")
        .Replace("public readonly struct AuthorableArgs", declarations + "\npublic readonly struct AuthorableArgs") + "\n" + TraceCandidateDeclarations;

    private static string PlanActionSource(string name, string action, bool authored = false) => $$"""
        namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
        {
            [GenerateMobaPlanActionSchema("{{action}}"{{(authored ? CompleteAuthoring : "")}})]
            public readonly struct {{name}}Args
            {
                public {{name}}Args([MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, true, "value")] int value) { }
            }
            public sealed partial class {{name}}Schema { }
        }
        """;

    /// <summary>
    /// 变体和主动作共用一组输出；冲突不得让输入顺序决定哪个声明进入目录。
    /// </summary>
    [Theory]
    [InlineData("sample", false, "GenerateMobaPlanActionSchema")]
    [InlineData("authorable", false, "GenerateMobaPlanActionSchema")]
    [InlineData("variant", false, "MobaPlanActionSchemaVariant")]
    [InlineData("VARIANT", true, "MobaPlanActionSchemaVariant")]
    public void PlanActionSchema_RejectsConflictingGroupsRegardlessOfSourceOrder(string action, bool authored, string attribute)
    {
        var input = TraceCandidateInput("""
            [MobaPlanActionTraceCandidate(MobaExecutionKind.BuffApply, "key")]
            [MobaPlanActionSchemaVariant("variant", typeof(VariantSchema), "Variant", ShareTraceCandidates = true)]
            """).Replace("public sealed partial class AuthorableSchema { }",
                "public partial class AuthorableSchema { } public sealed partial class VariantSchema : AuthorableSchema { }");
        var other = PlanActionSource("Other", action, authored);
        var first = Run(new MobaPlanActionSchemaGenerator(), input, other);
        var second = Run(new MobaPlanActionSchemaGenerator(), other, input);
        Assert.Equal(first.GeneratedText, second.GeneratedText);
        var error = Assert.Single(first.Diagnostics);
        Assert.Equal(MobaDiagnosticIds.InvalidPlanActionSchemaRuleId, error.Id);
        Assert.Equal(error.GetMessage(), Assert.Single(second.Diagnostics).GetMessage());
        var locations = new[] { error.Location, Assert.Single(error.AdditionalLocations) };
        Assert.Contains(locations, location => location.SourceTree!.ToString() == input &&
            location.SourceTree.GetText().ToString(location.SourceSpan).StartsWith(attribute, StringComparison.Ordinal));
        Assert.Contains(locations, location => location.SourceTree!.ToString() == other);
        Assert.DoesNotContain("OtherSchema", first.GeneratedText);
        Assert.Equal(action == "sample", first.GeneratedText.Contains("AuthorableSchema", StringComparison.Ordinal));
        Assert.Equal(action == "sample", first.GeneratedText.Contains("\"variant\"", StringComparison.Ordinal));
        Assert.Equal(action != "sample", first.GeneratedText.Contains("\"sample\"", StringComparison.Ordinal));
    }

    /// <summary>
    /// 仅运行时动作继续使用区分大小写的动作键，且不参与作者化输出。
    /// </summary>
    [Fact]
    public void PlanActionSchema_PreservesDistinctRuntimeKeysAndStableCatalogOrder()
    {
        var input = TraceCandidateInput("");
        var other = PlanActionSource("Other", "AUTHORABLE");
        var result = Run(new MobaPlanActionSchemaGenerator(), input, other);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(result.GeneratedText, Run(new MobaPlanActionSchemaGenerator(), other, input).GeneratedText);
        var parameters = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionParameterCatalog.g.cs").SourceText.ToString();
        Assert.Contains("\"AUTHORABLE\"", parameters);
        Assert.True(parameters.IndexOf("\"AUTHORABLE\"", StringComparison.Ordinal) < parameters.IndexOf("\"authorable\"", StringComparison.Ordinal));
        var authoring = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs");
        Assert.DoesNotContain("\"AUTHORABLE\"", authoring.SourceText.ToString());
        CompileReference("RuntimeKeys", input + "\n" + other + "\n" + parameters);
    }

    /// <summary>
    /// 引用契约的程序集只生成本地解析器，不接管声明程序集的目录。
    /// </summary>
    [Fact]
    public void PlanActionSchema_ReferencedContractsDoNotRepublishCatalogs()
    {
        var reference = CompileReference("PlanActionContracts", TraceCandidateInput(""));
        var result = RunWithAdditionalReferences(new MobaPlanActionSchemaGenerator(), new[] { reference }, PlanActionSource("Other", "other"));
        Assert.Empty(result.Diagnostics);
        Assert.EndsWith("OtherArgs.PlanActionSchema.g.cs", Assert.Single(result.GeneratedSources).HintName);
    }

    [Fact]
    public void PlanActionSchema_GeneratesTraceCandidatesForNewActionsAndFactoryFields()
    {
        var input = TraceCandidateInput("""
            [MobaPlanActionTraceCandidate(MobaExecutionKind.ProjectileLaunch, "key", RequiredIdField = "tail")]
            [MobaPlanActionTraceCandidate(MobaExecutionKind.PresentationPlay, "tail", NonZeroField = "enabled", NonZeroKind = MobaExecutionKind.PresentationStop)]
            """)
            .Replace("[GenerateMobaPlanActionSchema(\"sample\")]", "[GenerateMobaPlanActionSchema(\"sample\", FactoryMethod = \"CreateArgs\")] [MobaPlanActionTraceCandidate(MobaExecutionKind.BuffApply, \"value\")]")
            .Replace("public sealed partial class SampleSchema { }", """
                public sealed partial class SampleSchema
                {
                    private static SampleArgs CreateArgs([MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, true, "value")] int value) => new SampleArgs(value);
                }
                """);
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        Assert.Empty(result.Diagnostics);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionTraceCandidateCatalog.g.cs").SourceText.ToString();
        Assert.Contains("yield return (\"authorable\", (global::AbilityKit.Demo.Moba.Services.MobaExecutionKind)30, \"key\", \"tail\", null", catalog);
        Assert.Contains("yield return (\"authorable\", (global::AbilityKit.Demo.Moba.Services.MobaExecutionKind)80, \"tail\", null, \"enabled\", (global::AbilityKit.Demo.Moba.Services.MobaExecutionKind)81)", catalog);
        Assert.Contains("yield return (\"sample\", (global::AbilityKit.Demo.Moba.Services.MobaExecutionKind)20, \"value\", null, null", catalog);
        CompileReference("TraceCandidateCatalogTest", input + "\n" + catalog);
    }

    [Theory]
    [InlineData("MobaExecutionKind.None, \"key\"", "defined nonzero execution kind")]
    [InlineData("(MobaExecutionKind)99, \"key\"", "defined nonzero execution kind")]
    [InlineData("MobaExecutionKind.BuffApply, \"legacy_key\"", "canonical Int or PositiveIntList")]
    [InlineData("MobaExecutionKind.BuffApply, \"amount\"", "canonical Int or PositiveIntList")]
    [InlineData("MobaExecutionKind.BuffApply, \"key\", RequiredIdField = \"key\"", "distinct canonical Int field")]
    [InlineData("MobaExecutionKind.BuffApply, \"key\", RequiredIdField = \"missing\"", "distinct canonical Int field")]
    [InlineData("MobaExecutionKind.BuffApply, \"key\", NonZeroField = \"enabled\"", "canonical BoolNonZero field")]
    [InlineData("MobaExecutionKind.BuffApply, \"key\", NonZeroField = \"amount\", NonZeroKind = MobaExecutionKind.PresentationStop", "canonical BoolNonZero field")]
    [InlineData("MobaExecutionKind.BuffApply, \"key\", NonZeroField = \"enabled\", NonZeroKind = MobaExecutionKind.BuffApply", "alternate kind must differ")]
    public void PlanActionSchema_RejectsInvalidTraceCandidates(string arguments, string message)
    {
        var result = Run(new MobaPlanActionSchemaGenerator(), TraceCandidateInput($"[MobaPlanActionTraceCandidate({arguments})]"));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId && diagnostic.GetMessage().Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void PlanActionSchema_RejectsDuplicateTraceCandidateFields()
    {
        var result = Run(new MobaPlanActionSchemaGenerator(), TraceCandidateInput("""
            [MobaPlanActionTraceCandidate(MobaExecutionKind.BuffApply, "key")]
            [MobaPlanActionTraceCandidate(MobaExecutionKind.ProjectileLaunch, "key")]
            """));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId && diagnostic.GetMessage().Contains("duplicate trace candidate ID field", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void PlanActionSchema_VariantTraceSharingRequiresExplicitDeclaration(bool share, bool primary)
    {
        var declaration = primary ? "[MobaPlanActionTraceCandidate(MobaExecutionKind.BuffApply, \"key\")]" : "";
        declaration += "[MobaPlanActionSchemaVariant(\"variant\", typeof(VariantSchema), \"Variant\"" + (share ? ", ShareTraceCandidates = true)]" : ")]");
        var input = TraceCandidateInput(declaration)
            .Replace("public sealed partial class AuthorableSchema { }", "public partial class AuthorableSchema { } public sealed partial class VariantSchema : AuthorableSchema { }");
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!primary)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId &&
                diagnostic.GetMessage().Contains("variant trace sharing requires primary trace candidates", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionTraceCandidateCatalog.g.cs").SourceText.ToString();
        Assert.Contains("yield return (\"authorable\",", catalog);
        Assert.Equal(share, catalog.Contains("yield return (\"variant\",", StringComparison.Ordinal));
        CompileReference("VariantTraceCandidateCatalogTest", input + "\n" + catalog);
    }

    [Fact]
    public void PlanActionSchema_GeneratesPresenceRulesFromCanonicalFieldsInOrder()
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", ", \"legacy_tail\"")
            .Replace("public readonly struct AuthorableArgs", """
                [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Required, new[] { "tail", "enabled" }, "identity")]
                [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Dependency, new[] { "tail", "enabled" }, new[] { "amount" }, "requires amount")]
                [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.CoPresence, new[] { "tail" }, new[] { "amount" }, "both")]
                [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.MutualExclusion, new[] { "enabled" }, new[] { "amount" }, "exclusive")]
                public readonly struct AuthorableArgs
                """);
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        var required = "new MobaPlanActionPresenceConstraint((MobaPlanActionPresenceRuleKind)3, new string[] { \"tail\", \"legacy_tail\", \"enabled\" }, new string[] {  }, \"identity\", (MobaPlanActionPresenceMatch)0)";
        var dependency = "new MobaPlanActionPresenceConstraint((MobaPlanActionPresenceRuleKind)2, new string[] { \"tail\", \"legacy_tail\", \"enabled\" }, new string[] { \"amount\" }, \"requires amount\", (MobaPlanActionPresenceMatch)0)";
        Assert.Contains(required, schema);
        Assert.Contains(dependency, schema);
        Assert.True(schema.IndexOf(required, StringComparison.Ordinal) < schema.IndexOf(dependency, StringComparison.Ordinal));
        Assert.Contains("new MobaPlanActionPresenceConstraint((MobaPlanActionPresenceRuleKind)1, new string[] { \"tail\"", schema);
        Assert.Contains("new MobaPlanActionPresenceConstraint((MobaPlanActionPresenceRuleKind)0, new string[] { \"enabled\"", schema);
        Assert.Contains("rule.Validate(ActionName, args)", schema);
        Assert.Contains("rule.Validate(ActionName, keys)", schema);
        Assert.Equal(1, schema.Split(new[] { "MobaPlanActionPresenceConstraint[] PresenceRules" }, StringSplitOptions.None).Length - 1);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionValidationCatalog.g.cs").SourceText.ToString();
        Assert.Contains("case \"authorable\": return global::AbilityKit.Demo.Moba.Services.Triggering.PlanActions.AuthorableSchema.Instance.ValidatePresenceKeys;", catalog);
        Assert.DoesNotContain("case \"sample\"", catalog);
        Assert.DoesNotContain("legacy_tail", catalog);
    }

    [Theory]
    [InlineData("new[] { \"missing\" }, new[] { \"amount\" }, \"error\"", "distinct optional canonical fields")]
    [InlineData("new[] { \"legacy_tail\" }, new[] { \"amount\" }, \"error\"", "distinct optional canonical fields")]
    [InlineData("new[] { \"key\" }, new[] { \"amount\" }, \"error\"", "distinct optional canonical fields")]
    [InlineData("new[] { \"tail\", \"tail\" }, new[] { \"amount\" }, \"error\"", "distinct optional canonical fields")]
    [InlineData("new string[0], new[] { \"amount\" }, \"error\"", "distinct optional canonical fields")]
    [InlineData("new[] { \"tail\" }, null, \"error\"", "distinct optional canonical fields")]
    [InlineData("new[] { \"tail\" }, new[] { \"tail\" }, \"error\"", "must not overlap")]
    [InlineData("new[] { \"tail\" }, new[] { \"enabled\" }, \"error\"", "must not overlap")]
    [InlineData("new[] { \"tail\" }, new[] { \"amount\" }, \" \"", "supported relation kind and diagnostic")]
    [InlineData("new[] { \"tail\" }, \"error\"", "supported relation kind and diagnostic")]
    public void PlanActionSchema_RejectsInvalidPresenceRules(string arguments, string message)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", ", \"LEGACY_TAIL_1\"").Replace("__TAIL__", ", \"legacy_tail\"")
            .Replace("public readonly struct AuthorableArgs", $"[MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Dependency, {arguments})] public readonly struct AuthorableArgs");
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        Assert.Contains(result.Diagnostics, item => item.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId && item.GetMessage().Contains(message));
        Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("new[] { \"tail\", \"enabled\", \"amount\" }, \"required fields\", UseLiteralDiagnostic = true", null)]
    [InlineData("new[] { \"tail\" }, \"required fields\"", "at least two fields")]
    [InlineData("new[] { \"tail\", \"tail\" }, \"required fields\"", "distinct optional canonical fields")]
    [InlineData("new[] { \"tail\", \"key\" }, \"required fields\"", "distinct optional canonical fields")]
    [InlineData("new[] { \"tail\", \"enabled\" }, \"required fields\", RequiredAliases = new[] { \"tail\" }", "required aliases")]
    public void PlanActionSchema_LowersRequiredAllToSeparateAliasChecksWithOneDiagnostic(string arguments, string? error)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", ", \"legacy_enabled\"").Replace("__TAIL__", ", \"legacy_tail\"")
            .Replace("public readonly struct AuthorableArgs", $"[MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.RequiredAll, {arguments})] public readonly struct AuthorableArgs");
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (error != null)
        {
            Assert.Contains(result.Diagnostics, item => item.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId && item.GetMessage().Contains(error));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        var checks = schema.Split('\n').Where(line => line.Contains("new MobaPlanActionPresenceConstraint(")).ToArray();
        Assert.Collection(checks,
            line => Assert.Contains("(MobaPlanActionPresenceRuleKind)3, new string[] { \"tail\", \"legacy_tail\" }", line),
            line => Assert.Contains("(MobaPlanActionPresenceRuleKind)3, new string[] { \"enabled\", \"legacy_enabled\" }", line),
            line => Assert.Contains("(MobaPlanActionPresenceRuleKind)3, new string[] { \"amount\" }", line));
        Assert.All(checks, line => Assert.Contains("\"required fields\", (MobaPlanActionPresenceMatch)0, useLiteralDiagnostic: true", line));
    }

    [Theory]
    [InlineData("LEGACY_TAIL_1", 0, false)]
    [InlineData("LEGACY_TAIL_1", 1, true)]
    [InlineData("LEGACY_TAIL_1", 2, true)]
    [InlineData("LEGACY_TAIL_1", 3, false)]
    [InlineData("LEGACY_TAIL", 1, false)]
    [InlineData("LEGACY_TAIL", 2, true)]
    public void PlanActionSchema_ValidatesOverlapUsingDeclaredPresenceMatch(string alias, int match, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", $", \"{alias}\"").Replace("__TAIL__", ", \"legacy_tail\"")
            .Replace("public readonly struct AuthorableArgs", $$"""
                [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.MutualExclusion, new[] { "tail" }, new[] { "enabled" }, "conflict", Match = (MobaPlanActionPresenceMatch){{match}})]
                public readonly struct AuthorableArgs
                """);
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, item => item.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains($"\"conflict\", (MobaPlanActionPresenceMatch){match})", schema);
    }

    [Theory]
    [InlineData("new[] { \"tail\" }", true)]
    [InlineData("new[] { \"legacy_tail\" }", true)]
    [InlineData("new[] { \"unknown\" }", false)]
    [InlineData("new[] { \"LEGACY_TAIL\" }", false)]
    [InlineData("new[] { \"tail\", \"tail\" }", false)]
    [InlineData("new string[0]", false)]
    [InlineData("null", false)]
    public void PlanActionSchema_RestrictsRequiredPresenceToDeclaredAliasSubset(string aliases, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", ", \"legacy_tail\"")
            .Replace("public readonly struct AuthorableArgs", $$"""
                [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Required, new[] { "tail" }, "identity", RequiredAliases = {{aliases}})]
                public readonly struct AuthorableArgs
                """);
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, item => item.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId && item.GetMessage().Contains("required aliases"));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains($"(MobaPlanActionPresenceRuleKind)3, {aliases.Replace("new[]", "new string[]")}, new string[] {{  }}, \"identity\"", schema);
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    public void PlanActionSchema_RequiresEmptyArgumentsOnlyWhenDeclared(bool strict, bool hasParameters, bool hook, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                [GenerateMobaPlanActionSchema("empty_test", AuthoringDisplayName = "Empty", AuthoringCategory = "Action/Test",
                    FactoryMethod = "Create", RequireEmptyArguments = {{(strict ? "true" : "false")}}, AdditionalValidation = {{(hook ? "true" : "false")}})]
                public readonly struct EmptyTestArgs { }
                public sealed partial class EmptyTestSchema
                {
                    private static EmptyTestArgs Create({{(hasParameters ? "[MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, false, \"value\")] int value" : "")}}) => default;
                }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, item => item.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId && item.GetMessage().Contains("RequireEmptyArguments"));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("EmptyTestArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionValidationCatalog.g.cs").SourceText.ToString();
        Assert.Contains("return @Create(", schema);
        Assert.DoesNotContain("TryValidateAdditionalArgs", schema);
        Assert.Contains(strict ? "return args.Length == 0;" : "return true;", schema);
        Assert.Equal(strict, schema.Contains("return keys.Count == 0 ? null : ActionName + \" does not accept arguments\";", StringComparison.Ordinal));
        Assert.Equal(strict, catalog.Contains("EmptyTestSchema.Instance.ValidatePresenceKeys", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", false, true)]
    [InlineData("", true, true)]
    [InlineData("public static int Count;", false, true)]
    [InlineData("public int Value;", false, false)]
    [InlineData("private int value;", true, false)]
    [InlineData("public int Value { get; set; }", false, false)]
    [InlineData("public event Action Changed;", false, false)]
    [InlineData("private ImplicitEmptyArgs(int value) { }", false, false)]
    [InlineData("public int Value; public ImplicitEmptyArgs() { Value = 7; }", false, true)]
    public void PlanActionSchema_AllowsImplicitConstructionOnlyWithoutInstanceState(string members, bool strict, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                [GenerateMobaPlanActionSchema("implicit_empty", AuthoringDisplayName = "Empty", AuthoringCategory = "Action/Test",
                    RequireEmptyArguments = {{(strict ? "true" : "false")}})]
                public struct ImplicitEmptyArgs { {{members}} }
                public sealed partial class ImplicitEmptySchema { }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            Assert.Contains("exactly one public constructor", diagnostic.GetMessage());
            Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("ImplicitEmptyArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("ImplicitEmptyArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("return new global::AbilityKit.Demo.Moba.Services.Triggering.PlanActions.ImplicitEmptyArgs(", schema);
        Assert.DoesNotContain("ReadInt(", schema);
        Assert.Contains(strict ? "return args.Length == 0;" : "return true;", schema);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionValidationCatalog.g.cs").SourceText.ToString();
        Assert.Equal(strict, catalog.Contains("ImplicitEmptySchema.Instance.ValidatePresenceKeys", StringComparison.Ordinal));
    }

    [Fact]
    public void PlanActionSchema_PassesExactTypesAndRefKindsToAnnotatedOverload()
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + """
            namespace AbilityKit.Deterministic { public struct Fixed64 { } }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                [GenerateMobaPlanActionSchema("overloaded", AuthoringDisplayName = "Overloaded", AuthoringCategory = "Action/Test")]
                public struct OverloadedArgs
                {
                    public OverloadedArgs(int[] ids, float amount) { }
                    public OverloadedArgs(System.Collections.Generic.IReadOnlyList<int> ids, AbilityKit.Deterministic.Fixed64 amount) { }
                    public OverloadedArgs(
                        [MobaPlanActionArg(MobaPlanActionArgKind.PositiveIntList, 0, false, "ids")] System.Collections.Generic.IReadOnlyList<int> ids,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "amount")] in AbilityKit.Deterministic.Fixed64 amount) { }
                }
                public sealed partial class OverloadedSchema { }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("OverloadedArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("global::System.Collections.Generic.IReadOnlyList<int> parsedArg0 = ReadPositiveInts(namedArgs, ctx, \"ids\");", schema);
        var readIndex = schema.IndexOf("var parsedArg1 = ReadFloat(namedArgs, ctx, 0f, \"amount\");", StringComparison.Ordinal);
        var convertIndex = schema.IndexOf("var fixedArg1 = global::AbilityKit.Demo.Moba.MobaResourceFixedConvert.ToFixed(parsedArg1);", StringComparison.Ordinal);
        Assert.True(readIndex >= 0 && convertIndex > readIndex);
        Assert.Contains("return new global::AbilityKit.Demo.Moba.Services.Triggering.PlanActions.OverloadedArgs(", schema);
        Assert.Contains("in fixedArg1);", schema);
    }

    private const string OverloadFirstArg = "[MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, \"value\")] int value";

    [Theory]
    [InlineData("int value", "int value, int other", "exactly one public constructor with MobaPlanActionArgAttribute metadata")]
    [InlineData(OverloadFirstArg, OverloadFirstArg + ", int other", "exactly one public constructor with MobaPlanActionArgAttribute metadata")]
    [InlineData("int value", OverloadFirstArg + ", int other", "constructor parameter 'other' is missing MobaPlanActionArgAttribute")]
    [InlineData("int value", OverloadFirstArg + ", [MobaPlanActionArg(MobaPlanActionArgKind.ConstructorDefault, 0, false)] int other = 0", "overloaded constructor cannot omit a ConstructorDefault parameter")]
    public void PlanActionSchema_RejectsUnboundOrIncompleteOverloads(string first, string second, string error)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                [GenerateMobaPlanActionSchema("overloaded")]
                public struct OverloadedArgs
                {
                    public OverloadedArgs({{first}}) { }
                    public OverloadedArgs({{second}}) { }
                }
                public sealed partial class OverloadedSchema { }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
        Assert.Contains(error, diagnostic.GetMessage());
        Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("OverloadedArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, false, true, true)]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public void PlanActionSchema_ControlsAdditionalValidationOrder(bool after, bool hook, bool rules, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring +
                (after ? ", PresenceAfterAdditionalValidation = true" : "") + (hook ? ", AdditionalValidation = true" : ""))
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "")
            .Replace("public readonly struct AuthorableArgs", rules ? "[MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Required, new[] { \"tail\" }, \"identity\")] public readonly struct AuthorableArgs" : "public readonly struct AuthorableArgs")
            .Replace("public sealed partial class AuthorableSchema { }", hook ? "public sealed partial class AuthorableSchema { private bool TryValidateAdditionalArgs(ReadOnlySpan<System.Collections.Generic.KeyValuePair<string, AbilityKit.Triggering.Runtime.Plan.ActionArgValue>> args, out string error) { error = null; return true; } }" : "public sealed partial class AuthorableSchema { }")
            + "\nnamespace AbilityKit.Triggering.Runtime.Plan { public struct ActionArgValue { } }";
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, item => item.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId && item.GetMessage().Contains("presence after additional validation"));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        if (after)
        {
            const string call = "TryValidateAdditionalArgs(args, out error)";
            Assert.Contains("if (!" + call + ") return false;", schema);
            Assert.True(schema.IndexOf(call, StringComparison.Ordinal) < schema.IndexOf("rule.Validate(ActionName, args)", StringComparison.Ordinal));
            Assert.Equal(1, schema.Split(new[] { call }, StringSplitOptions.None).Length - 1);
        }
    }

    [Theory]
    [InlineData("entry", false, true)]
    [InlineData("entry", true, true)]
    [InlineData("both", true, false)]
    [InlineData("by-value", true, false)]
    public void PlanActionSchema_InterleavesDeclaredConstraintsAndPerArgumentValidation(string hook, bool presenceLast, bool valid)
    {
        const string pair = "System.Collections.Generic.KeyValuePair<string, AbilityKit.Triggering.Runtime.Plan.ActionArgValue>";
        var entry = $"private static bool TryValidateAdditionalArgument({(hook == "by-value" ? "" : "in ")}{pair} pair, out string error) {{ error = null; return true; }}";
        var batch = hook == "both" ? $"private bool TryValidateAdditionalArgs(ReadOnlySpan<{pair}> args, out string error) {{ error = null; return true; }}" : "";
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring + ", AdditionalValidation = true" +
                (presenceLast ? ", PresenceAfterAdditionalValidation = true" : ""))
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "")
            .Replace("MobaPlanActionArgKind.Int, 0d, false, \"tail\")] int tail", "MobaPlanActionArgKind.String, 0d, false, \"tail\")] string tail")
            .Replace("public readonly struct AuthorableArgs", """
                [MobaPlanActionNonEmptyString("tail", "invalid text", Match = MobaPlanActionPresenceMatch.OrdinalKeys)]
                [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Required, new[] { "tail" }, "identity")]
                public readonly struct AuthorableArgs
                """)
            .Replace("public sealed partial class AuthorableSchema { }", $"public sealed partial class AuthorableSchema {{ {entry} {batch} }}")
            + "\nnamespace AbilityKit.Triggering.Runtime.Plan { public struct ActionArgValue { } }";
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, item => item.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId && item.GetMessage().Contains("exactly one hook"));
            Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Matches(@"foreach \(ref readonly var pair in args\)\s*\{\s*" +
            @"if \(!ValidateConstantArgument\(in pair, ConstantConstraints, MobaPlanActionConstantProjection\.All, out error\)\) return false;\s*" +
            @"if \(!TryValidateAdditionalArgument\(in pair, out error\)\) return false;", schema);
        var check = schema.IndexOf("TryValidateAdditionalArgument(in pair, out error)", StringComparison.Ordinal);
        var presence = schema.IndexOf("rule.Validate(ActionName, args)", StringComparison.Ordinal);
        Assert.True(presence >= 0);
        Assert.Equal(presenceLast, check < presence);
        Assert.Contains("ValidateConstantArguments(args, ConstantConstraints, MobaPlanActionConstantProjection.Text, out var error)", schema);
    }

    [Theory]
    [InlineData("ValidateExactAliases", "Int", "int", true)]
    [InlineData("ValidateExactAliases", "String", "string", true)]
    [InlineData("ValidateExactAliases", "Bool", "bool", false)]
    [InlineData("DomainValidated", "Int", "int", false)]
    [InlineData("None", "Int", "int", true)]
    public void PlanActionSchema_ProjectsConstantPolicyAndGeneratesOnlyExactAliasValidation(string policy, string kind, string type, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "")
            .Replace("[MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, false, \"tail\")] int tail",
                $"[MobaPlanActionArg(MobaPlanActionArgKind.{kind}, 0d, false, \"tail\", \"legacy_tail\", ConstantPolicy = MobaPlanActionConstantPolicy.{policy})] {type} tail");
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, item => item.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        var constantOnly = policy != "None";
        Assert.Contains($"(\"tail\", (MobaPlanActionArgKind){(kind == "String" ? 9 : 0)}, false, null, false, null, null, {constantOnly.ToString().ToLowerInvariant()})", catalog);
        if (constantOnly)
            Assert.Contains($"{(kind == "String" ? "ValidateOptionalString" : "ValidateOptionalConstantNumber")}(args, \"tail\", out error, \"tail\", \"legacy_tail\")", schema);
        else
            Assert.DoesNotContain("ValidateOptionalConstantNumber", schema);
        CompileReference("ConstantPolicyCatalogTest", input + "\n" + catalog);
    }

    [Theory]
    [InlineData("Int", true, true)]
    [InlineData("Double", false, true)]
    [InlineData("None", true, false)]
    public void PlanActionSchema_GeneratesPayloadReferenceFromParameterDeclaration(string kind, bool allowsZero, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("public enum MobaPlanActionArgKind", "public enum MobaPayloadFieldReadKind { None, Int, Double } public enum MobaPlanActionArgKind")
            .Replace("public bool UseTargetParseContext { get; set; } = true;", "public bool UseTargetParseContext { get; set; } = true; public MobaPayloadFieldReadKind PayloadFieldReadKind { get; set; } public bool PayloadFieldAllowsZero { get; set; }")
            .Replace("__AUTHORING__", CompleteAuthoring).Replace("__KEY__", $", PayloadFieldReadKind = MobaPayloadFieldReadKind.{kind}, PayloadFieldAllowsZero = {allowsZero.ToString().ToLowerInvariant()}")
            .Replace("__ENABLED__", "").Replace("__TAIL__", "");
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.GetMessage().Contains("invalid payload field reference declaration", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var catalog = Assert.Single(result.GeneratedSources, generated => generated.HintName == "MobaGeneratedPlanActionPayloadReferenceCatalog.g.cs").SourceText.ToString();
        var authoring = Assert.Single(result.GeneratedSources, generated => generated.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        Assert.Contains($"yield return (\"authorable\", new string[] {{ \"key\", \"legacy_key\" }}, (MobaPayloadFieldReadKind){(kind == "Int" ? 1 : 2)}, {allowsZero.ToString().ToLowerInvariant()}, null);", catalog);
        Assert.Contains("\"trigger.payload-field-id\", false", authoring);
        CompileReference("PayloadReferenceCatalogTest", input + "\n" + catalog + "\n" + authoring);
    }

    [Theory]
    [InlineData(", FactoryMethod = \"Create\"", "in", true)]
    [InlineData(", FactoryMethod = \"Create\"", "ref", false)]
    [InlineData("", "in", false)]
    public void PlanActionSchema_PassesParseContextOnlyToOptedInFactory(string factory, string modifier, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""
            namespace AbilityKit.Ability.World.DI { public interface IWorldResolver { } }
            namespace AbilityKit.Triggering.Runtime { public struct ExecCtx<T> { } }
            namespace AbilityKit.Triggering.Runtime.Plan { public struct TriggerActionParseContext { } }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                using AbilityKit.Ability.World.DI;
                using AbilityKit.Triggering.Runtime;
                using AbilityKit.Triggering.Runtime.Plan;
                [GenerateMobaPlanActionSchema("contextual", AuthoringDisplayName = "Contextual", AuthoringCategory = "Action/Test", FactoryUsesParseContext = true{{factory}})]
                public readonly struct ContextualArgs { public ContextualArgs(int value) { } }
                public sealed partial class ContextualSchema
                {
                    private static ContextualArgs Create([MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "amount")] int value,
                        ExecCtx<IWorldResolver> ctx, {{modifier}} TriggerActionParseContext parseContext) => new ContextualArgs(value);
                }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("ContextualArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("ContextualArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("return ParseArgs(namedArgs, ctx, default);", schema);
        Assert.Contains("ReadInt(namedArgs, ctx, 0, \"amount\"),", schema);
        Assert.Contains("ctx, in parseContext);", schema);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        Assert.Contains("(\"amount\", (MobaPlanActionArgKind)0, false", catalog);
        Assert.DoesNotContain("\"parseContext\"", catalog);
    }

    [Theory]
    [InlineData("variant", "enabled", "tail", true)]
    [InlineData("AUTHORABLE", "enabled", "tail", false)]
    [InlineData("variant", "missing", "tail", false)]
    [InlineData("variant", "enabled", "key", false)]
    [InlineData("variant", "enabled", "enabled", false)]
    [InlineData("variant", "tail", "tail", false)]
    public void PlanActionSchema_GeneratesSharedParserAndVariantAuthoring(string name, string required, string optional, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", ", AuthoringRequired = true")
            .Replace("public readonly struct AuthorableArgs", $$"""
                [MobaPlanActionSchemaVariant("{{name}}", typeof(VariantSchema), "Variant",
                    AuthoringRequiredFields = new[] { "{{required}}" }, AuthoringOptionalFields = new[] { "{{optional}}" })]
                [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Dependency, new[] { "tail" }, new[] { "amount" }, "requires amount")]
                public readonly struct AuthorableArgs
                """)
            .Replace("public sealed partial class AuthorableSchema { }", "public partial class AuthorableSchema { } public sealed partial class VariantSchema : AuthorableSchema { }");
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("public partial class AuthorableSchema :", schema);
        Assert.Contains("public sealed partial class VariantSchema : AuthorableSchema", schema);
        Assert.Contains("protected override string ActionName => \"variant\";", schema);
        Assert.Equal(1, schema.Split(new[] { " ParseArgs(" }, StringSplitOptions.None).Length - 1);
        Assert.Equal(1, schema.Split(new[] { " TryValidateArgs(" }, StringSplitOptions.None).Length - 1);
        Assert.Equal(1, schema.Split(new[] { "rule.Validate(ActionName, args)" }, StringSplitOptions.None).Length - 1);
        Assert.Equal(1, schema.Split(new[] { " ValidatePresenceKeys(" }, StringSplitOptions.None).Length - 1);
        var presence = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionValidationCatalog.g.cs").SourceText.ToString();
        Assert.Contains("case \"authorable\": return global::AbilityKit.Demo.Moba.Services.Triggering.PlanActions.AuthorableSchema.Instance.ValidatePresenceKeys;", presence);
        Assert.Contains("case \"variant\": return global::AbilityKit.Demo.Moba.Services.Triggering.PlanActions.VariantSchema.Instance.ValidatePresenceKeys;", presence);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        var primaryStart = catalog.IndexOf("yield return (\"authorable\"", StringComparison.Ordinal);
        var primary = catalog.Substring(primaryStart, catalog.IndexOf("yield return (\"variant\"", StringComparison.Ordinal) - primaryStart);
        var variant = catalog.Substring(catalog.IndexOf("yield return (\"variant\"", StringComparison.Ordinal));
        Assert.Contains("(\"enabled\", (MobaPlanActionArgKind)2, false", primary);
        Assert.Contains("(\"tail\", (MobaPlanActionArgKind)0, true", primary);
        Assert.Contains("(\"enabled\", (MobaPlanActionArgKind)2, true", variant);
        Assert.Contains("(\"tail\", (MobaPlanActionArgKind)0, false", variant);
        CompileReference("VariantCatalogTest", input + "\n" + catalog);
        var parameters = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionParameterCatalog.g.cs").SourceText.ToString();
        Assert.Contains("yield return (\"authorable\", \"key\", new string[] { \"key\", \"legacy_key\" }, (MobaPlanActionArgKind)0, 0)", parameters);
        Assert.Contains("yield return (\"variant\", \"key\", new string[] { \"key\", \"legacy_key\" }, (MobaPlanActionArgKind)0, 0)", parameters);
        CompileReference("VariantParameterCatalogTest", input + "\n" + parameters);
    }

    [Theory]
    [InlineData("Create", "ReadGroup", "width", "height", true)]
    [InlineData("Missing", "ReadGroup", "width", "height", false)]
    [InlineData("Create", "Missing", "width", "height", false)]
    [InlineData("Create", "ReadGroup", "group", "height", false)]
    [InlineData("Create", "ReadGroup", "width", "width", false)]
    public void PlanActionSchema_GeneratesFactoryWithTypedReaderAndProjectedFields(string factory, string reader, string dependency, string field, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""
            namespace AbilityKit.Ability.World.DI { public interface IWorldResolver { } }
            namespace AbilityKit.Triggering.Runtime { public struct ExecCtx<T> { } }
            namespace AbilityKit.Triggering.Runtime.Plan { public struct ActionArgValue { } }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                [GenerateMobaPlanActionSchema("factory_test", AuthoringDisplayName = "Factory", AuthoringCategory = "Action/Test", FactoryMethod = "{{factory}}")]
                [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Dependency, new[] { "{{field}}" }, new[] { "width" }, "requires width")]
                public readonly struct FactoryTestArgs { }
                public sealed partial class FactoryTestSchema
                {
                    private static FactoryTestArgs Create(
                        [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "width")] float width,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, "group", ReaderMethod = "{{reader}}", ReaderInputs = new[] { "{{dependency}}" })]
                        int[] group) => default;
                    [MobaPlanActionAuthoringField("{{field}}", MobaPlanActionArgKind.Float, ConstantPolicy = MobaPlanActionConstantPolicy.DomainValidated)]
                    [MobaPlanActionAuthoringField("count", MobaPlanActionArgKind.Int)]
                    private static int[] ReadGroup(System.Collections.Generic.Dictionary<string, AbilityKit.Triggering.Runtime.Plan.ActionArgValue> args,
                        AbilityKit.Triggering.Runtime.ExecCtx<AbilityKit.Ability.World.DI.IWorldResolver> ctx, float width) => null;
                }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("FactoryTestArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("var parsedArg1 = @ReadGroup(namedArgs, ctx, parsedArg0);", schema);
        Assert.Contains("private static class ArgumentAliases", schema);
        Assert.Contains("internal static readonly string[] @width = new string[] { \"width\" };", schema);
        Assert.Contains("return @Create(", schema);
        Assert.Contains("new MobaPlanActionPresenceConstraint((MobaPlanActionPresenceRuleKind)2, new string[] { \"height\" }, new string[] { \"width\" }, \"requires width\", (MobaPlanActionPresenceMatch)0)", schema);
        Assert.Contains("rule.Validate(ActionName, keys)", schema);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        Assert.Contains("(\"height\", (MobaPlanActionArgKind)1, false, null, false, null, null, true)", catalog);
        Assert.DoesNotContain("ValidateOptionalConstantNumber", schema);
        Assert.Contains("(\"count\", (MobaPlanActionArgKind)0, false, null, false, null, null, false)", catalog);
        Assert.DoesNotContain("(\"group\",", catalog);
        CompileReference("FactoryAuthoringCatalogTest", input + "\n" + catalog);
    }

    [Theory]
    [InlineData("internal", "int[]", "Custom", "typeof(SharedGroupReader)", "width", "count", true)]
    [InlineData("private", "int[]", "Custom", "typeof(SharedGroupReader)", "width", "count", false)]
    [InlineData("internal", "float[]", "Custom", "typeof(SharedGroupReader)", "width", "count", false)]
    [InlineData("internal", "int[]", "PositiveIntList", "typeof(SharedGroupReader)", "width", "count", false)]
    [InlineData("internal", "int[]", "Custom", "null", "width", "count", false)]
    [InlineData("internal", "int[]", "Custom", "typeof(SharedGroupReader)", "group", "count", false)]
    [InlineData("internal", "int[]", "Custom", "typeof(SharedGroupReader)", "width", "values", false)]
    public void PlanActionSchema_BindsSharedReaderAndProjectsFieldsForEveryConsumer(string access, string returnType, string kind, string readerType, string dependency, string field, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""
            namespace AbilityKit.Ability.World.DI { public interface IWorldResolver { } }
            namespace AbilityKit.Triggering.Runtime { public struct ExecCtx<T> { } }
            namespace AbilityKit.Triggering.Runtime.Plan { public struct ActionArgValue { } }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                internal static class SharedGroupReader
                {
                    [MobaPlanActionAuthoringField("values", MobaPlanActionArgKind.PositiveIntList)]
                    [MobaPlanActionAuthoringField("{{field}}", MobaPlanActionArgKind.Int, true)]
                    {{access}} static {{returnType}} Read(System.Collections.Generic.Dictionary<string, AbilityKit.Triggering.Runtime.Plan.ActionArgValue> args,
                        AbilityKit.Triggering.Runtime.ExecCtx<AbilityKit.Ability.World.DI.IWorldResolver> ctx, float width) => null;
                }
            }
            """;
        foreach (var consumer in new[] { "First", "Second" })
            input += $$"""
                namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
                {
                    [GenerateMobaPlanActionSchema("{{consumer}}", AuthoringDisplayName = "{{consumer}}", AuthoringCategory = "Action/Test")]
                    public readonly struct {{consumer}}Args
                    {
                        public {{consumer}}Args(
                            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "width")] float width,
                            [MobaPlanActionArg(MobaPlanActionArgKind.{{kind}}, 0, false, "group", ReaderType = {{readerType}}, ReaderMethod = "Read", ReaderInputs = new[] { "{{dependency}}" })] int[] group) { }
                    }
                    public sealed partial class {{consumer}}Schema { }
                }
                """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("FirstArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
            Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("SecondArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        var parameters = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionParameterCatalog.g.cs").SourceText.ToString();
        foreach (var consumer in new[] { "First", "Second" })
        {
            var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith(consumer + "Args.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
            Assert.Contains("global::AbilityKit.Demo.Moba.Services.Triggering.PlanActions.SharedGroupReader.@Read(namedArgs, ctx, parsedArg0)", schema);
            var start = catalog.IndexOf($"yield return (\"{consumer}\"", StringComparison.Ordinal);
            Assert.True(start >= 0);
            var end = catalog.IndexOf("yield return (", start + 1, StringComparison.Ordinal);
            var entry = end < 0 ? catalog.Substring(start) : catalog.Substring(start, end - start);
            var values = entry.IndexOf("(\"values\", (MobaPlanActionArgKind)14, false", StringComparison.Ordinal);
            Assert.True(values >= 0);
            Assert.True(entry.IndexOf("(\"count\", (MobaPlanActionArgKind)0, true", StringComparison.Ordinal) > values);
            Assert.DoesNotContain("(\"group\",", entry);
        }
        Assert.DoesNotContain("\"group\"", parameters);
        Assert.DoesNotContain("\"values\"", parameters);
        Assert.DoesNotContain("\"count\"", parameters);
        CompileReference("SharedReaderCatalogTest", input + "\n" + catalog + "\n" + parameters);
    }

    [Theory]
    [InlineData("", "", true, false)]
    [InlineData("AbilityKit.Triggering.Runtime.ExecCtx<AbilityKit.Ability.World.DI.IWorldResolver> ctx, ", "", true, true)]
    [InlineData("string ctx, ", "", false, false)]
    [InlineData("", "internal static int ReadCount(System.Collections.Generic.Dictionary<string, AbilityKit.Triggering.Runtime.Plan.ActionArgValue> args, AbilityKit.Triggering.Runtime.ExecCtx<AbilityKit.Ability.World.DI.IWorldResolver> ctx, bool present) => 0;", false, false)]
    public void PlanActionSchema_BindsSharedScalarAndContextFreeReaders(string contextParameter, string overload, bool valid, bool usesContext)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""
            namespace AbilityKit.Ability.World.DI { public interface IWorldResolver { } }
            namespace AbilityKit.Triggering.Runtime { public struct ExecCtx<T> { } }
            namespace AbilityKit.Triggering.Runtime.Plan { public struct ActionArgValue { } }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                internal static class SharedReader
                {
                    internal static bool HasValue(System.Collections.Generic.Dictionary<string, AbilityKit.Triggering.Runtime.Plan.ActionArgValue> args) => true;
                    internal static int ReadCount(System.Collections.Generic.Dictionary<string, AbilityKit.Triggering.Runtime.Plan.ActionArgValue> args, {{contextParameter}}bool present) => 0;
                    {{overload}}
                }
                [GenerateMobaPlanActionSchema("shared_scalar", AuthoringDisplayName = "Shared", AuthoringCategory = "Action/Test")]
                public readonly struct SharedScalarArgs
                {
                    public SharedScalarArgs(
                        [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, "present", ReaderType = typeof(SharedReader), ReaderMethod = "HasValue")] bool present,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "count", ReaderType = typeof(SharedReader), ReaderMethod = "ReadCount", ReaderInputs = new[] { "present" })] int count) { }
                }
                public sealed partial class SharedScalarSchema { }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("SharedScalarArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("SharedScalarArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("SharedReader.@HasValue(namedArgs);", schema);
        Assert.Contains("SharedReader.@ReadCount(namedArgs" + (usesContext ? ", ctx" : "") + ", parsedArg0);", schema);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        Assert.Contains("(\"count\", (MobaPlanActionArgKind)0, false", catalog);
        Assert.DoesNotContain("(\"present\",", catalog);
        var parameters = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionParameterCatalog.g.cs").SourceText.ToString();
        Assert.DoesNotContain("yield return (\"shared_scalar\"", parameters);
        CompileReference("SharedScalarReaderCatalogTest", input + "\n" + catalog + "\n" + parameters);
    }

    [Theory]
    [InlineData("", true, false)]
    [InlineData(", MagnitudeSnapshotCaptureError = \"capture required\"", true, true)]
    [InlineData(", MagnitudeSnapshotCaptureError = \" \"", false, false)]
    [InlineData(", MagnitudeSnapshotCaptureError = null", false, false)]
    public void PlanActionSchema_GeneratesSnapshotCaptureConstraintAndGroupedReference(string options, bool valid, bool checkCapture)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""
            namespace AbilityKit.Demo.Moba.Services.Combat.Magnitude { public struct MobaEffectMagnitudeSpec { } }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                [GenerateMobaPlanActionSchema("capture_test", AuthoringDisplayName = "Capture", AuthoringCategory = "Action/Test")]
                public readonly struct CaptureTestArgs
                {
                    public CaptureTestArgs(
                        [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "template_id", AuthoringSemanticId = "test.id", AuthoringRequiredGroup = "identity")] int template,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "instance_id", AuthoringRequiredGroup = "identity")] int instance,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Magnitude, 0, false, "magnitude", MagnitudeUseZeroFallback = true{{options}})] AbilityKit.Demo.Moba.Services.Combat.Magnitude.MobaEffectMagnitudeSpec magnitude) { }
                }
                public sealed partial class CaptureTestSchema { }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("CaptureTestArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Equal(checkCapture, schema.Contains("MobaEffectMagnitudeSchemaReader.RequireSnapshotCapture(in parsedArg2, \"capture required\")", StringComparison.Ordinal));
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        Assert.Contains("(\"template_id\", (MobaPlanActionArgKind)0, false, \"test.id\", true, \"identity\", null, false)", catalog);
        CompileReference("CaptureAuthoringCatalogTest", input + "\n" + catalog);
    }

    [Theory]
    [InlineData("int[]", ", MagnitudeUseZeroFallback = true", true, true)]
    [InlineData("System.Collections.Generic.IReadOnlyList<int>", ", MagnitudeUseZeroFallback = true", true, true)]
    [InlineData("System.Collections.Generic.IReadOnlyList<float>", ", MagnitudeUseZeroFallback = true", false, true)]
    [InlineData("System.Collections.Generic.List<int>", ", MagnitudeUseZeroFallback = true", false, true)]
    [InlineData("int[]", ", MagnitudeUseZeroFallback = true, ValidateMagnitudeTerms = false", true, false)]
    [InlineData("float[]", ", MagnitudeUseZeroFallback = true", false, true)]
    [InlineData("int[]", "", false, true)]
    [InlineData("int[]", ", MagnitudeUseZeroFallback = true, MagnitudeFallback = \"ids\"", false, true)]
    [InlineData("int[]", ", MagnitudeUseZeroFallback = true, RequireMagnitudeOrFallback = true", false, true)]
    public void PlanActionSchema_GeneratesPositiveIntegerListsAndStandaloneMagnitude(string listType, string options, bool valid, bool validateTerms)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""

            namespace AbilityKit.Demo.Moba.Services.Combat.Magnitude { public struct MobaEffectMagnitudeSpec { } }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                [GenerateMobaPlanActionSchema("list_test", AuthoringDisplayName = "List", AuthoringCategory = "Action/Test")]
                public readonly struct ListTestArgs
                {
                    public ListTestArgs(
                        [MobaPlanActionArg(MobaPlanActionArgKind.PositiveIntList, 0, true, "ids", "id", RequirePresenceOnly = true, AuthoringSemanticId = "test.id")] {{listType}} ids,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Magnitude, 0, false, "magnitude"{{options}})] AbilityKit.Demo.Moba.Services.Combat.Magnitude.MobaEffectMagnitudeSpec magnitude) { }
                }
                public sealed partial class ListTestSchema { }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("ListTestArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("ReadPositiveInts(namedArgs, ctx, \"ids\", \"id\")", schema);
        Assert.Contains("RequireAny(args, \"ids\", out error, \"ids\", \"id\")", schema);
        Assert.Contains("MobaEffectMagnitudeSchemaReader.Read(namedArgs, in ctx, 0f, MagnitudeActionAliases)", schema);
        Assert.Equal(validateTerms, schema.Contains("MobaEffectMagnitudeSchemaReader.TryValidateTerms(args, MagnitudeActionAliases, out error)", StringComparison.Ordinal));
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        Assert.Contains("(\"ids\", (MobaPlanActionArgKind)14, true, \"test.id\", true, null, null, false)", catalog);
        CompileReference("ListAuthoringCatalogTest", input + "\n" + catalog);
    }

    [Theory]
    [InlineData("reference", true, true)]
    [InlineData("missing", true, false)]
    [InlineData("reference", false, false)]
    public void PlanActionSchema_GeneratesReferencePresenceAndAdditionalValidation(string companion, bool hook, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""

            namespace AbilityKit.Triggering.Runtime.Plan { public struct NumericValueRef { } public struct ActionArgValue { } }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                [GenerateMobaPlanActionSchema("reference_test", AuthoringDisplayName = "Reference", AuthoringCategory = "Action/Test", AdditionalValidation = true)]
                public readonly struct ReferenceTestArgs
                {
                    public ReferenceTestArgs(
                        [MobaPlanActionArg(MobaPlanActionArgKind.NumericReference, 0d, false, "reference", "legacy_ref")] AbilityKit.Triggering.Runtime.Plan.NumericValueRef reference,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Presence, 0d, false, "{{companion}}")] bool hasReference) { }
                }
                public sealed partial class ReferenceTestSchema
                {
                    {{(hook ? "private bool TryValidateAdditionalArgs(ReadOnlySpan<System.Collections.Generic.KeyValuePair<string, AbilityKit.Triggering.Runtime.Plan.ActionArgValue>> args, out string error) { error = null; return true; }" : "")}}
                }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("ReferenceTestArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        CompileReference("ReferenceAuthoringCatalogTest", input + "\n" + catalog);
        Assert.Contains("(\"reference\", (MobaPlanActionArgKind)10, false, null, false, null, null, false)", catalog);
        Assert.DoesNotContain("(MobaPlanActionArgKind)11", catalog);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("ReferenceTestArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("ReadNumericReference(namedArgs, \"reference\", \"reference\", \"legacy_ref\")", schema);
        Assert.Contains("HasExactArgument(namedArgs, \"reference\", \"legacy_ref\")", schema);
        Assert.Contains("return TryValidateAdditionalArgs(args, out error);", schema);
        Assert.Contains("internal static readonly string[] @reference = new string[] { \"reference\", \"legacy_ref\" };", schema);
    }

    [Theory]
    [InlineData("amount", "", " = null", "", true)]
    [InlineData("missing", "", " = null", "", false)]
    [InlineData("enabled", "", " = null", "", false)]
    [InlineData("amount", ", \"message\"", " = null", "", false)]
    [InlineData("amount", "", "", "", false)]
    [InlineData("amount", "", " = null", ", [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, \"tail\")] int tail = 0", false)]
    public void PlanActionSchema_ResolvesOptionalNumberOnceAndOmitsConstructorDefaults(string companion, string alias, string defaultValue, string tail, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""

            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                [GenerateMobaPlanActionSchema("bounds", AuthoringDisplayName = "Bounds", AuthoringCategory = "Action/Test")]
                public readonly struct BoundsArgs
                {
                    public BoundsArgs(
                        [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "amount", "legacy_amount")] float amount,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 0, false, "enabled")] bool enabled,
                        [MobaPlanActionArg(MobaPlanActionArgKind.ResolvedNumberPresence, 0, false, "{{companion}}")] bool hasAmount,
                        [MobaPlanActionArg(MobaPlanActionArgKind.ConstructorDefault, 0, false{{alias}})] string message{{defaultValue}}{{tail}}) { }
                }
                public sealed partial class BoundsSchema { }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith("BoundsArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("BoundsArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("var resolved0 = TryReadNumber(namedArgs, ctx, out var number0, \"amount\", \"legacy_amount\");", schema);
        Assert.Contains("var parsedArg0 = resolved0 ? (float)number0 : 0f;", schema);
        Assert.Contains("var parsedArg2 = resolved0;", schema);
        Assert.DoesNotContain("ReadFloat(namedArgs", schema);
        Assert.DoesNotContain("parsedArg3", schema);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        CompileReference("BoundsCatalogTest", input + "\n" + catalog);
        Assert.DoesNotContain("(MobaPlanActionArgKind)12", catalog);
        Assert.DoesNotContain("(MobaPlanActionArgKind)13", catalog);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void PlanActionSchema_ConvertsFixedScalarsAfterReads(bool withPresence, bool withReaderInput)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""
            namespace AbilityKit.Deterministic { public struct Fixed64 { } }
            namespace AbilityKit.Triggering.Runtime.Plan { public struct ActionArgValue { } }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                [GenerateMobaPlanActionSchema("fixed_test", AuthoringDisplayName = "Fixed", AuthoringCategory = "Action/Test")]
                public readonly struct FixedTestArgs
                {
                    public FixedTestArgs(
                        [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, "amount", "legacy_amount")] AbilityKit.Deterministic.Fixed64 amount,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "count"{{(withReaderInput ? ", ReaderMethod = \"ReadCount\", ReaderInputs = new[] { \"amount\" }" : "")}})] int count
                        {{(withPresence ? ", [MobaPlanActionArg(MobaPlanActionArgKind.ResolvedNumberPresence, 0, false, \"amount\")] bool hasAmount" : "")}}) { }
                }
                public sealed partial class FixedTestSchema
                {
                    private static int ReadCount(System.Collections.Generic.Dictionary<string, AbilityKit.Triggering.Runtime.Plan.ActionArgValue> args,
                        AbilityKit.Deterministic.Fixed64 amount) => 0;
                }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (withReaderInput)
        {
            var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId);
            Assert.Contains("converted at construction", diagnostic.GetMessage());
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, source => source.HintName.EndsWith("FixedTestArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        var read = withPresence ? "var parsedArg0 = resolved0 ? (float)number0 : 1f;" : "var parsedArg0 = ReadFloat(namedArgs, ctx, 1f, \"amount\", \"legacy_amount\");";
        const string countRead = "var parsedArg1 = ReadInt(namedArgs, ctx, 0, \"count\");";
        const string convert = "global::AbilityKit.Demo.Moba.MobaResourceFixedConvert.ToFixed(parsedArg0)";
        Assert.Contains(read, schema);
        Assert.Contains(countRead, schema);
        Assert.Contains(convert, schema);
        Assert.True(schema.IndexOf(read, StringComparison.Ordinal) < schema.IndexOf(countRead, StringComparison.Ordinal));
        Assert.True(schema.IndexOf(countRead, StringComparison.Ordinal) < schema.IndexOf(convert, StringComparison.Ordinal));
        var catalog = Assert.Single(result.GeneratedSources, source => source.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        Assert.Contains("(\"amount\", (MobaPlanActionArgKind)1, false", catalog);
        CompileReference("FixedReadAuthoringCatalogTest", input + "\n" + catalog);
    }

    [Theory]
    [InlineData("\"amount\", \"factor\"", true)]
    [InlineData("\"amount\", \"missing\"", false)]
    [InlineData("\"amount\", \"amount\"", false)]
    [InlineData("\"result\"", false)]
    public void PlanActionSchema_GeneratesMagnitudeAlternativesAndIndependentOutput(string alternatives, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""

            namespace AbilityKit.Triggering.Runtime.Plan { public struct BlackboardWriteTarget { } }
            namespace AbilityKit.Demo.Moba.Services.Combat.Magnitude { public struct MobaEffectMagnitudeSpec { } }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                public enum Mode { First = 0 }
                [GenerateMobaPlanActionSchema("sources", AuthoringDisplayName = "Sources", AuthoringCategory = "Action/Test",
                    MagnitudeAlternativeFields = new[] { {{alternatives}} }, MagnitudeConflictError = "conflict", MagnitudeMissingError = "missing")]
                public readonly struct SourcesArgs
                {
                    public SourcesArgs(
                        [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "amount", "legacy_amount")] float amount,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "factor")] float factor,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Enum, 0, false, "mode", ValidateEnum = false, AuthoringNumericEnum = true)] Mode mode,
                        [MobaPlanActionArg(MobaPlanActionArgKind.String, 0, true, "label", RequirePresenceOnly = true)] string label,
                        [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardNumberOutput, 0, true, "result", RequirePresenceOnly = true, AuthoringRequired = false)] AbilityKit.Triggering.Runtime.Plan.BlackboardWriteTarget result,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Magnitude, 0, false, "magnitude")] AbilityKit.Demo.Moba.Services.Combat.Magnitude.MobaEffectMagnitudeSpec magnitude) { }
                }
                public sealed partial class SourcesSchema { }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId && diagnostic.GetMessage().Contains("magnitude alternatives"));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("SourcesArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("MobaEffectMagnitudeSchemaReader.Read(namedArgs, in ctx, 0f, MagnitudeActionAliases)", schema);
        Assert.Contains("HasAny(args, \"amount\", \"legacy_amount\", \"factor\")", schema);
        Assert.Contains("if (hasMagnitude && hasAlternative) { error = \"conflict\"", schema);
        Assert.Contains("if (!hasMagnitude && !hasAlternative) { error = \"missing\"", schema);
        Assert.Contains("RequireAny(args, \"result\"", schema);
        Assert.Contains("RequireAny(args, \"label\"", schema);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        CompileReference("SourcesCatalogTest", input + "\n" + catalog);
        Assert.Contains("(\"result\", (MobaPlanActionArgKind)6, false, null, false, null, null, false)", catalog);
        Assert.Contains("(\"mode\", (MobaPlanActionArgKind)4, false, null, false, null, null, false)", catalog);
    }

    [Theory]
    [InlineData("BlackboardIntegerOutput", 5, true)]
    [InlineData("BlackboardNumberOutput", 6, false)]
    public void PlanActionSchema_GeneratesSharedTargetAndOutput(string outputKind, int kind, bool required)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", ", RequirePresenceOnly = true").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""

            namespace AbilityKit.Triggering.Runtime.Plan { public struct BlackboardWriteTarget { } }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                public struct MobaActionTargetRequest { }
                [GenerateMobaPlanActionSchema("combined", AuthoringDisplayName = "Combined", AuthoringCategory = "Action/Test")]
                public readonly struct CombinedArgs
                {
                    public CombinedArgs(
                        [MobaPlanActionArg(MobaPlanActionArgKind.{{outputKind}}, 0d, {{(required ? "true" : "false")}}, "result", "legacy_result")] in AbilityKit.Triggering.Runtime.Plan.BlackboardWriteTarget result,
                        [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0d, false, "target")] in MobaActionTargetRequest target) { }
                }
                public sealed partial class CombinedSchema { }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        Assert.Empty(result.Diagnostics);
        var catalog = Assert.Single(result.GeneratedSources, generated => generated.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        CompileReference("CombinedAuthoringCatalogTest", input + "\n" + catalog);
        Assert.Contains($"(\"result\", (MobaPlanActionArgKind){kind}, {(required ? "true" : "false")}, null, false, null, null, false)", catalog);
        Assert.Contains("(\"target\", (MobaPlanActionArgKind)7, false, null, false, null, null, false)", catalog);
        var schema = Assert.Single(result.GeneratedSources, generated => generated.HintName.EndsWith("CombinedArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("ReadBlackboardTarget(namedArgs, \"result\", \"legacy_result\")", schema);
        Assert.Contains("MobaActionTargetSchemaReader.Read(namedArgs, ctx, in parseContext)", schema);
        Assert.Contains("return ParseArgs(namedArgs, ctx, default);", schema);
        Assert.Equal(required, schema.Contains("RequireBlackboardTarget(args, \"result\"", StringComparison.Ordinal));
        Assert.Contains("RequireAny(args, \"key\"", result.GeneratedText);
    }

    [Theory]
    [InlineData("amount", "amount_group", true)]
    [InlineData("missing", "amount_group", false)]
    [InlineData("amount", "other_group", false)]
    public void PlanActionSchema_GeneratesMagnitudeAndSharedEnumOptions(string fallback, string group, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""

            namespace AbilityKit.Demo.Moba.Services.Combat.Magnitude { public struct MobaEffectMagnitudeSpec { } }
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                public struct MobaActionTargetRequest { }
                public enum SharedChoice { [MobaPlanActionOption("First")] First = 8, Hidden = 9, [MobaPlanActionOption("Last")] Last = 17 }
                [GenerateMobaPlanActionSchema("magnitude_test", AuthoringDisplayName = "Magnitude", AuthoringCategory = "Action/Test")]
                public readonly struct MagnitudeTestArgs
                {
                    public MagnitudeTestArgs(
                        [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0d, false, "amount", "value", AuthoringRequiredGroup = "amount_group")] float amount,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Enum, 8d, false, "choice", ValidateEnum = false, AuthoringOptionEnum = typeof(SharedChoice))] SharedChoice choice,
                        [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0d, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest target,
                        [MobaPlanActionArg(MobaPlanActionArgKind.Magnitude, 0d, false, "magnitude", MagnitudeFallback = "{{fallback}}", RequireMagnitudeOrFallback = true, AuthoringRequiredGroup = "{{group}}")]
                            AbilityKit.Demo.Moba.Services.Combat.Magnitude.MobaEffectMagnitudeSpec magnitude,
                        [MobaPlanActionArg(MobaPlanActionArgKind.String, 0d, false, "label")] string label) { }
                }
                public sealed partial class MagnitudeTestSchema { }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId && diagnostic.GetMessage().Contains("magnitude", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        CompileReference("MagnitudeAuthoringCatalogTest", input + "\n" + catalog);
        Assert.Contains("(8L, \"First\")", catalog);
        Assert.Contains("(17L, \"Last\")", catalog);
        Assert.DoesNotContain("(9L,", catalog);
        Assert.Contains("(\"magnitude\", (MobaPlanActionArgKind)8, false, null, false, \"amount_group\", null, false)", catalog);
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith("MagnitudeTestArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("MobaEffectMagnitudeSchemaReader.Read(namedArgs, in ctx, parsedArg0, MagnitudeActionAliases)", schema);
        Assert.Contains("MobaActionTargetSchemaReader.Read(namedArgs, ctx)", schema);
        Assert.DoesNotContain("in parseContext", schema);
        Assert.Contains("MobaEffectMagnitudeSchemaReader.TryValidateTerms", schema);
        Assert.Contains("!MobaEffectMagnitudeSchemaReader.HasMagnitudeArgs(args) && !RequireAny(args, \"amount\", out error, \"amount\", \"value\")", schema);
        Assert.DoesNotContain("ValidateEnumValue", schema);
        Assert.Contains("MobaEffectMagnitudeSchemaReader.ReadString(namedArgs, in ctx, \"label\")", schema);
    }

    [Theory]
    [InlineData(8, false, true)]
    [InlineData(8, true, true)]
    [InlineData(7, false, false)]
    public void PlanActionSchema_SeparateAuthoringEnumOptionsMustBeRuntimeEnumValues(int optionValue, bool validateEnum, bool valid)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""

            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                public enum RuntimeChoice : byte { First = 8, Alias = 8, RuntimeOnly = 100 }
                public enum EditorChoice { [MobaPlanActionOption("First")] Option = {{optionValue}}, NotAnOption = 123 }
                [GenerateMobaPlanActionSchema("separate_options", AuthoringDisplayName = "Choices", AuthoringCategory = "Action/Test")]
                public readonly struct SeparateOptionsArgs
                {
                    public SeparateOptionsArgs(
                        [MobaPlanActionArg(MobaPlanActionArgKind.Enum, 100d, false, "choice", "op", ValidateEnum = {{(validateEnum ? "true" : "false")}}, AuthoringOptionEnum = typeof(EditorChoice))] RuntimeChoice choice) { }
                }
                public sealed partial class SeparateOptionsSchema { }
            }
            """;
        const string schemaHint = "SeparateOptionsArgs.PlanActionSchema.g.cs";
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId &&
                diagnostic.GetMessage().Contains("authoring option enum for 'choice' contains values not defined by the runtime enum", StringComparison.Ordinal));
            Assert.DoesNotContain(result.GeneratedSources, item => item.HintName.EndsWith(schemaHint, StringComparison.Ordinal));
            return;
        }

        Assert.Empty(result.Diagnostics);
        const string typePrefix = "global::AbilityKit.Demo.Moba.Services.Triggering.PlanActions.";
        var schema = Assert.Single(result.GeneratedSources, item => item.HintName.EndsWith(schemaHint, StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains($"ReadEnum(namedArgs, ctx, ({typePrefix}RuntimeChoice)100, \"choice\", \"op\")", schema);
        Assert.DoesNotContain("EditorChoice", schema);
        Assert.Equal(validateEnum, schema.Contains($"ValidateEnumValue<{typePrefix}RuntimeChoice>", StringComparison.Ordinal));
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        CompileReference("SeparateOptionsCatalogTest", input + "\n" + catalog);
        Assert.Contains($"typeof({typePrefix}EditorChoice)", catalog);
        Assert.DoesNotContain($"typeof({typePrefix}RuntimeChoice)", catalog);
        Assert.Contains("(8L, \"First\")", catalog);
        Assert.DoesNotContain("(100L,", catalog);
        Assert.DoesNotContain("(123L,", catalog);
    }

    [Theory]
    [InlineData("nameof(External.Choice.Last), \"Last\", nameof(External.Choice.First), \"First\"", true)]
    [InlineData("\"Unknown\", \"Missing\"", false)]
    [InlineData("nameof(External.Choice.First), \"First\", nameof(External.Choice.Alias), \"Alias\"", false)]
    [InlineData("nameof(External.Choice.First), \"\"", false)]
    [InlineData("nameof(External.Choice.First)", false)]
    public void PlanActionSchema_ExternalOptionsUseReferencedEnumAndSharedCatalog(string pairs, bool valid)
    {
        var reference = CompileReference("ExternalOptionsDependency",
            "namespace External { public enum Choice { First = 8, Alias = 8, Hidden = 9, Last = 17 } }");
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", ", AuthoringOptionEnum = typeof(External.Choice)")
            .Replace("__ENABLED__", "").Replace("__TAIL__", "");
        var declaration = $$"""
            using System;
            using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
            [assembly: MobaPlanActionExternalOptions(typeof(External.Choice), {{pairs}})]
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
                public sealed class MobaPlanActionExternalOptionsAttribute : Attribute
                {
                    public MobaPlanActionExternalOptionsAttribute(Type enumType, params string[] pairs) { }
                }
            }
            """;
        var result = RunWithAdditionalReferences(new MobaPlanActionSchemaGenerator(), new[] { reference }, input, declaration);
        if (!valid)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId &&
                diagnostic.GetMessage().Contains("invalid or duplicate external authoring option declaration", StringComparison.Ordinal));
            return;
        }
        Assert.Empty(result.Diagnostics);
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        Assert.Contains("typeof(global::External.Choice)", catalog);
        Assert.Contains("(17L, \"Last\")", catalog);
        Assert.Contains("(8L, \"First\")", catalog);
        Assert.True(catalog.IndexOf("(17L, \"Last\")", StringComparison.Ordinal) < catalog.IndexOf("(8L, \"First\")", StringComparison.Ordinal));
        Assert.DoesNotContain("(9L,", catalog);
        var compilation = CSharpCompilation.Create("ExternalOptionsCatalogTest",
            new[] { input, declaration, catalog }.Select(source => CSharpSyntaxTree.ParseText(source, ParseOptions)),
            References.Concat(new[] { reference }), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.DoesNotContain(compilation.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [InlineData("TargetRequest", "MobaActionTargetRequest", "1d, false, \"target\"", "invalid validation or default")]
    [InlineData("TargetRequest", "MobaActionTargetRequest", "0d, true, \"target\"", "invalid validation or default")]
    [InlineData("TargetRequest", "MobaActionTargetRequest", "0d, false, \"custom\"", "invalid validation or default")]
    [InlineData("BlackboardIntegerOutput", "int", "0d, false, \"result\"", "kind is incompatible")]
    public void PlanActionSchema_RejectsInvalidCombinationDeclaration(string kind, string type, string arguments, string error)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "") + $$"""

            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                public struct MobaActionTargetRequest { }
                [GenerateMobaPlanActionSchema("invalid")]
                public readonly struct InvalidArgs
                {
                    public InvalidArgs([MobaPlanActionArg(MobaPlanActionArgKind.{{kind}}, {{arguments}})] {{type}} value) { }
                }
                public sealed partial class InvalidSchema { }
            }
            """;
        var result = Run(new MobaPlanActionSchemaGenerator(), input);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId && diagnostic.GetMessage().Contains(error, StringComparison.Ordinal));
        Assert.DoesNotContain(result.GeneratedSources, generated => generated.HintName.EndsWith("InvalidArgs.PlanActionSchema.g.cs", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlanActionSchema_GeneratesParsingValidationAndOptInAuthoring(bool completeAuthoring)
    {
        var input = PlanActionAuthoringSource.Replace("__AUTHORING__", completeAuthoring ? CompleteAuthoring : ", AuthoringDisplayName = \"Authorable\"", StringComparison.Ordinal)
            .Replace("__KEY__", "").Replace("__ENABLED__", "").Replace("__TAIL__", "");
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
                                names.Add(parameter.Name + parameter.SemanticId + parameter.ValidateConstant);
                        return names.ToArray();
                    }
                }
            }
            """);
        Assert.Contains("ReadInt(namedArgs, ctx, 0, \"value\", \"legacy_value\")", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("RequireNumericValue", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("ValidateNumericRange", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("yield return (\"sample\"", catalog.SourceText.ToString(), StringComparison.Ordinal);
        if (!completeAuthoring)
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId &&
                diagnostic.GetMessage().Contains("both a display name and a category", StringComparison.Ordinal));
            Assert.DoesNotContain("yield return (\"authorable\"", result.GeneratedText, StringComparison.Ordinal);
            return;
        }

        Assert.Empty(result.Diagnostics);
        var parameters = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionParameterCatalog.g.cs").SourceText.ToString();
        Assert.Contains("yield return (\"sample\", \"value\", new string[] { \"value\", \"legacy_value\" }, (MobaPlanActionArgKind)0, 0)", parameters);
        Assert.Contains("yield return (\"authorable\", \"amount\", new string[] { \"amount\" }, (MobaPlanActionArgKind)1, 1f)", parameters);
        Assert.Contains("yield return (\"authorable\", \"enabled\", new string[] { \"enabled\" }, (MobaPlanActionArgKind)2, 0d)", parameters);
        CompileReference("ParameterCatalogTest", input + "\n" + parameters);
        Assert.Contains("yield return (\"authorable\", \"Authorable\", \"Action/Test\"", result.GeneratedText, StringComparison.Ordinal);
        var key = result.GeneratedText.IndexOf("(\"key\", (MobaPlanActionArgKind)0, true, null, false, null, null, false)", StringComparison.Ordinal);
        var enabled = result.GeneratedText.IndexOf("(\"enabled\", (MobaPlanActionArgKind)2, false, null, false, null, null, false)", StringComparison.Ordinal);
        Assert.True(key >= 0 && enabled > key);
        Assert.Contains("ReadInt(namedArgs, ctx, 0, \"key\", \"legacy_key\")", result.GeneratedText, StringComparison.Ordinal);
    }

    [Fact]
    public void PlanActionSchema_ProjectsAuthoringLayoutWithoutChangingRuntimeArguments()
    {
        var source = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring +
                ", AuthoringDisplayAfter = \"key\", AuthoringDisplayFields = new[] { \"tail\" }")
            .Replace("__KEY__", ", AuthoringSemanticId = \"test.payload-field\", AuthoringValidateConstant = false")
            .Replace("__ENABLED__", ", AuthoringHidden = true")
            .Replace("__TAIL__", ", AuthoringSemanticId = \"test.custom-reference\", AuthoringRequired = true");
        var result = Run(new MobaPlanActionSchemaGenerator(), source);
        Assert.Empty(result.Diagnostics);
        var catalog = Assert.Single(result.GeneratedSources, generated => generated.HintName == "MobaGeneratedPlanActionAuthoringCatalog.g.cs").SourceText.ToString();
        CompileReference("AuthoringLayoutTest", source + "\n" + catalog);
        Assert.Contains("(\"key\", (MobaPlanActionArgKind)0, true, \"test.payload-field\", false, null, null, false)", catalog);
        Assert.Contains("(\"tail\", (MobaPlanActionArgKind)0, true, \"test.custom-reference\", true, null, null, false)", catalog);
        Assert.DoesNotContain("\"enabled\"", catalog);
        Assert.True(catalog.IndexOf("\"tail\"", StringComparison.Ordinal) < catalog.IndexOf("\"amount\"", StringComparison.Ordinal));
        var schema = Assert.Single(result.GeneratedSources, generated => generated.HintName.EndsWith("AuthorableArgs.PlanActionSchema.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("\"enabled\"", schema);
        Assert.DoesNotContain("RequireNumericValue(args, \"tail\"", schema);
        Assert.True(schema.IndexOf("\"amount\"", StringComparison.Ordinal) < schema.IndexOf("\"tail\"", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", ", AuthoringHidden = true", "", "", "cannot hide required field")]
    [InlineData("", "", ", AuthoringSemanticId = \"test.reference\"", "", "invalid authoring semantic")]
    [InlineData("", ", AuthoringSemanticId = \" \"", "", "", "invalid authoring semantic")]
    [InlineData("", ", AuthoringSemanticId = null", "", "", "invalid authoring semantic")]
    [InlineData("", ", AuthoringSemanticId = \" test.reference \"", "", "", "invalid authoring semantic")]
    [InlineData("", ", AuthoringValidateConstant = false", "", "", "invalid authoring semantic")]
    [InlineData("", ", AuthoringRequired = false", "", "", "cannot make required runtime field")]
    [InlineData("", ", AuthoringSemanticId = \"test.id\", AuthoringRequiredGroup = \"identity\"", "", "", "invalid authoring required group")]
    [InlineData("", "", "", ", MagnitudeSnapshotCaptureError = \"invalid\"", "invalid validation or default")]
    [InlineData("", "", "", ", AuthoringHidden = true, AuthoringRequired = true", "cannot hide required field")]
    [InlineData("", "", "", ", AuthoringHidden = true, AuthoringSemanticId = \"test.reference\"", "cannot hide required field or field with authoring semantic")]
    [InlineData(", AuthoringDisplayAfter = \"missing\", AuthoringDisplayFields = new[] { \"tail\" }", "", "", "", "unknown or hidden display anchor")]
    [InlineData(", AuthoringDisplayAfter = \"enabled\", AuthoringDisplayFields = new[] { \"tail\" }", "", ", AuthoringHidden = true", "", "unknown or hidden display anchor")]
    [InlineData(", AuthoringDisplayAfter = \"key\", AuthoringDisplayFields = new[] { \"missing\" }", "", "", "", "display field")]
    [InlineData(", AuthoringDisplayAfter = \"key\", AuthoringDisplayFields = new[] { \"enabled\" }", "", ", AuthoringHidden = true", "", "display field")]
    [InlineData(", AuthoringDisplayAfter = \"key\", AuthoringDisplayFields = new[] { \"tail\", \"tail\" }", "", "", "", "display field")]
    [InlineData(", AuthoringDisplayAfter = \"key\", AuthoringDisplayFields = new[] { \"key\" }", "", "", "", "display field")]
    [InlineData(", AuthoringDisplayAfter = \"key\"", "", "", "", "requires both an anchor and fields")]
    public void PlanActionSchema_RejectsInvalidAuthoringMetadata(string layout, string key, string enabled, string tail, string message)
    {
        var source = PlanActionAuthoringSource.Replace("__AUTHORING__", CompleteAuthoring + layout)
            .Replace("__KEY__", key).Replace("__ENABLED__", enabled).Replace("__TAIL__", tail);
        var result = Run(new MobaPlanActionSchemaGenerator(), source);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPlanActionSchemaRuleId &&
            diagnostic.GetMessage().Contains(message, StringComparison.Ordinal));
        Assert.DoesNotContain("yield return (\"authorable\"", result.GeneratedText, StringComparison.Ordinal);
    }

    private const string PlanModuleContracts = """
        namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
        {
            public sealed class PlanActionModuleAttribute : System.Attribute
            {
                public PlanActionModuleAttribute(int order = 0) { }
            }
            public abstract class MobaPlanActionModuleBase<TArgs, TSelf> { }
            internal class MobaPlanActionDescriptor { }
            internal static partial class MobaGeneratedPlanActionManifest
            {
                static partial void AddGenerated(System.Collections.Generic.List<MobaPlanActionDescriptor> descriptors);
                private static void Add<T>(System.Collections.Generic.List<MobaPlanActionDescriptor> descriptors, int order) where T : new() { }
            }
        }
        """;

    private const string PlanModuleNamespace = "namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions";

    /// <summary>
    /// 仅接收实际生成的主动作、变体，混合冲突应指向用户可修改的两处源码。
    /// </summary>
    [Theory]
    [InlineData("authorable", "GenerateMobaPlanActionSchema")]
    [InlineData("variant", "MobaPlanActionSchemaVariant")]
    [InlineData("VARIANT", null)]
    public async Task PlanActionModule_MatchesHandwrittenAndGeneratedNames(string action, string? expectedAttribute)
    {
        var source = TraceCandidateInput("[MobaPlanActionSchemaVariant(\"variant\", typeof(VariantSchema), \"Variant\")]")
            .Replace("public sealed partial class AuthorableSchema { }",
                "public partial class AuthorableSchema { } public sealed partial class VariantSchema : AuthorableSchema { }")
            .Replace("class MobaPlanActionSchemaBase<T> { }", "class MobaPlanActionSchemaBase<T> { protected abstract string ActionName { get; } }");
        var manual = $$"""
            {{PlanModuleNamespace}}
            {
                public sealed class Manual : MobaPlanActionSchemaBase<int>
                {
                    protected override string ActionName { get { return "{{action}}"; } }
                }
                public sealed class Dynamic : MobaPlanActionSchemaBase<int>
                {
                    protected override string ActionName { get { if (System.DateTime.Now.Day == 1) return "other"; return "sample"; } }
                }
            }
            """;
        var compilation = CSharpCompilation.Create("MixedSchemas", new[] { CSharpSyntaxTree.ParseText(source, ParseOptions),
            CSharpSyntaxTree.ParseText(manual, ParseOptions) }, References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new[] { new MobaPlanActionSchemaGenerator() }, parseOptions: ParseOptions);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics);
        Assert.Empty(diagnostics);
        var errors = await generated.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MobaPlanActionModuleAnalyzer())).GetAnalyzerDiagnosticsAsync();
        if (expectedAttribute == null)
        {
            Assert.Empty(errors);
            return;
        }
        var error = Assert.Single(errors);
        Assert.Equal("AK2006", error.Id);
        Assert.Equal(manual, error.Location.SourceTree!.ToString());
        var related = Assert.Single(error.AdditionalLocations);
        Assert.Equal(source, related.SourceTree!.ToString());
        Assert.StartsWith(expectedAttribute, related.SourceTree.GetText().ToString(related.SourceSpan));
    }

    /// <summary>
    /// 无法满足清单泛型约束的模块只诊断源码，不产生无法编译的注册调用。
    /// </summary>
    [Theory]
    [InlineData("[PlanActionModule] class Bad { }", "AK2001")]
    [InlineData("class Outer { [PlanActionModule] private class Bad : MobaPlanActionModuleBase<int, Bad> { } }", "AK2002")]
    [InlineData("[PlanActionModule] abstract class Bad : MobaPlanActionModuleBase<int, Bad> { }", "AK2002")]
    [InlineData("[PlanActionModule] class Bad : MobaPlanActionModuleBase<int, Good> { }", "AK2003")]
    [InlineData("[PlanActionModule] class Bad : MobaPlanActionModuleBase<int, Bad> { internal Bad() { } }", "AK2004")]
    [InlineData("[PlanActionModule] class Bad : MobaPlanActionModuleBase<int, Bad> { public Bad(int value = 0) { } }", "AK2004")]
    [InlineData("[PlanActionModule] class Bad : MobaPlanActionModuleBase<int, Bad> { protected internal Bad() { } }", "AK2004")]
    [InlineData("class Bad : MobaPlanActionModuleBase<int, Bad> { }", "AK2005")]
    public async Task PlanActionModule_AnalyzerAndManifestUseSameEligibility(string declaration, string id)
    {
        var source = PlanModuleContracts + "\n" + PlanModuleNamespace + " { [PlanActionModule] internal class Good : MobaPlanActionModuleBase<int, Good> { } " + declaration + " }";
        var diagnostic = Assert.Single(await AnalyzeManifestSource(new MobaPlanActionModuleAnalyzer(), source));
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal("Bad", diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        var result = Run(new MobaPlanActionManifestGenerator(), source);
        Assert.Empty(result.Diagnostics);
        Assert.Contains(".Good>(descriptors, 0)", result.GeneratedText);
        Assert.DoesNotContain(".Bad>", result.GeneratedText);
        CompileReference("ValidManifest", source + "\n" + result.GeneratedText);
    }

    /// <summary>
    /// 同序模块按完整类型名排序，分部声明只注册一次，引用程序集不重复发布清单。
    /// </summary>
    [Fact]
    public void PlanActionManifest_StableOrderAndLocalOwner()
    {
        const string left = PlanModuleNamespace + " { [PlanActionModule(1)] partial class Beta : MobaPlanActionModuleBase<int, Beta> { } }";
        const string right = PlanModuleNamespace + " { [System.Serializable] partial class Beta { } [PlanActionModule(1)] class Alpha : MobaPlanActionModuleBase<int, Alpha> { } [PlanActionModule(-2)] class Last : MobaPlanActionModuleBase<int, Last> { } }";
        var result = Run(new MobaPlanActionManifestGenerator(), PlanModuleContracts, left, right);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(result.GeneratedText, Run(new MobaPlanActionManifestGenerator(), right, left, PlanModuleContracts).GeneratedText);
        var entries = result.GeneratedText.Split('\n').Where(line => line.Contains("Add<", StringComparison.Ordinal)).ToArray();
        Assert.Collection(entries, line => Assert.Contains(".Last>(descriptors, -2)", line),
            line => Assert.Contains(".Alpha>(descriptors, 1)", line), line => Assert.Contains(".Beta>(descriptors, 1)", line));
        var reference = CompileReference("PlanModules", string.Join("\n", PlanModuleContracts, left, right, result.GeneratedText));
        var other = RunWithAdditionalReferences(new MobaPlanActionManifestGenerator(), new[] { reference },
            PlanModuleNamespace + " { [PlanActionModule] class Extra : MobaPlanActionModuleBase<int, Extra> { } }");
        Assert.Empty(other.Diagnostics);
        Assert.Empty(other.GeneratedSources);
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

    private const string RoutingContracts = """
        namespace AbilityKit.Demo.Moba.Services
        {
            public interface IMobaSnapshotEmitter { }
            public interface IMobaInputCommandHandler { }
            public enum MobaBattleRouteKind { RuntimeInput = 1, RuntimeSnapshot = 2 }
            public sealed class MobaSnapshotEmitterAttribute : System.Attribute
            {
                public MobaSnapshotEmitterAttribute(int priority) { }
            }
            [System.AttributeUsage(System.AttributeTargets.Class, AllowMultiple = true)]
            public class MobaBattleRouteAttribute : System.Attribute
            {
                public MobaBattleRouteAttribute(int code, MobaBattleRouteKind kind) { }
            }
            public sealed class MobaInputCommandHandlerAttribute : MobaBattleRouteAttribute
            {
                public MobaInputCommandHandlerAttribute(int code) : base(code, MobaBattleRouteKind.RuntimeInput) { }
            }
            internal class MobaBattleRouteDescriptor
            {
                public MobaBattleRouteDescriptor(int code, MobaBattleRouteKind kind, System.Type owner,
                    System.Type payload, System.Type handler, string name) { }
            }
            internal class MobaBattleRouteRegistry { public bool Register(MobaBattleRouteDescriptor route) => true; }
            internal class MobaInputCommandHandlerRegistry { public bool TryRegisterGenerated(int code, System.Type type) => true; }
            internal class MobaSnapshotEmitterRegistry { public bool TryRegisterGenerated(int priority, System.Type type) => true; }
            internal static partial class MobaGeneratedSnapshotEmitterManifest
            {
                static partial void AddGenerated(MobaSnapshotEmitterRegistry registry, ref int count);
            }
            internal static partial class MobaGeneratedBattleRouteManifest
            {
                static partial void AddGenerated(MobaBattleRouteRegistry registry, ref int count);
            }
            internal static partial class MobaGeneratedInputCommandHandlerManifest
            {
                static partial void AddGenerated(MobaInputCommandHandlerRegistry registry, ref int count);
            }
        }
        """;

    private const string RoutingEntries = """
        namespace AbilityKit.Demo.Moba.Services
        {
            [MobaSnapshotEmitter(7)] record Alpha : IMobaSnapshotEmitter;
            [MobaInputCommandHandler(10)] class Move : IMobaInputCommandHandler { }
        }
        """;

    [Theory]
    [InlineData(typeof(MobaSnapshotEmitterManifestGenerator), "AKSG8002", "typeof(global::AbilityKit.Demo.Moba.Services.Alpha)")]
    [InlineData(typeof(MobaBattleRouteManifestGenerator), "AKSG9007", "registry.TryRegisterGenerated(10,")]
    public void RoutingManifests_RequireLocalContractsAndProduceStableCompilableBindings(Type generatorType, string emptyId, string binding)
    {
        const string extra = """
            namespace AbilityKit.Demo.Moba.Services
            {
                [MobaSnapshotEmitter(7)] class Beta : IMobaSnapshotEmitter { }
                [MobaBattleRoute(10, MobaBattleRouteKind.RuntimeSnapshot)] class Snapshot { }
            }
            """;
        var generator = (ISourceGenerator)Activator.CreateInstance(generatorType)!;
        var complete = Run(generator, RoutingContracts, RoutingEntries, extra);
        Assert.Empty(complete.Diagnostics);
        Assert.Contains(binding, complete.GeneratedText, StringComparison.Ordinal);
        Assert.Equal(complete.GeneratedText, Run(generator, extra, RoutingEntries, RoutingContracts).GeneratedText);
        CompileReference("CompleteRouting", RoutingContracts + RoutingEntries + extra + complete.GeneratedText);
        var empty = Run(generator, RoutingContracts);
        Assert.Contains(empty.Diagnostics, diagnostic => diagnostic.Id == emptyId);
        if (generator is MobaBattleRouteManifestGenerator)
            Assert.Contains(empty.Diagnostics, diagnostic => diagnostic.Id == "AKSG9008");
        Assert.Contains("throw new", empty.GeneratedText, StringComparison.Ordinal);
        var external = RunWithAdditionalReferences(generator, new[] { CompileReference("Runtime", RoutingContracts) }, RoutingEntries);
        Assert.Empty(external.Diagnostics);
        Assert.Empty(external.GeneratedText);
    }

    [Theory]
    [InlineData(typeof(MobaSnapshotEmitterManifestGenerator), "[MobaSnapshotEmitter(3)] class Bad { }", "AKSG8001")]
    [InlineData(typeof(MobaBattleRouteManifestGenerator), "[MobaInputCommandHandler(11)] class Bad { }", "AKSG9001")]
    [InlineData(typeof(MobaBattleRouteManifestGenerator), "[MobaInputCommandHandler(10)] class Other : IMobaInputCommandHandler { }", "AKSG9002")]
    [InlineData(typeof(MobaBattleRouteManifestGenerator), "[MobaBattleRoute(10, MobaBattleRouteKind.RuntimeInput)] class Other { }", "AKSG9002")]
    [InlineData(typeof(MobaBattleRouteManifestGenerator), "[MobaBattleRoute(0, MobaBattleRouteKind.RuntimeSnapshot)] class Bad { }", "AKSG9004")]
    public async Task RoutingManifests_RejectPartialOutputAndLeaveDeclarationErrorsToAnalyzer(Type generatorType, string entry, string diagnosticId)
    {
        var generator = (ISourceGenerator)Activator.CreateInstance(generatorType)!;
        var extra = "namespace AbilityKit.Demo.Moba.Services { " + entry + " }";
        var result = Run(generator, RoutingContracts, RoutingEntries, extra);
        Assert.Empty(result.Diagnostics);
        Assert.Contains("throw new global::System.InvalidOperationException", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("registry.", result.GeneratedText, StringComparison.Ordinal);
        CompileReference("RejectedRouting", RoutingContracts + RoutingEntries + extra + result.GeneratedText);
        DiagnosticAnalyzer analyzer = generator is MobaBattleRouteManifestGenerator
            ? new MobaBattleRouteAnalyzer() : new MobaSnapshotEmitterAnalyzer();
        var compilation = CSharpCompilation.Create("RoutingTests",
            new[] { CSharpSyntaxTree.ParseText(RoutingContracts + RoutingEntries + extra, ParseOptions) }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var diagnostics = await compilation.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
        Assert.Equal(diagnosticId, Assert.Single(diagnostics).Id);
    }

    [Theory]
    [InlineData("public Move() { }", true)]
    [InlineData("internal Move() { }", false)]
    [InlineData("protected internal Move() { }", false)]
    [InlineData("public Move(int value = 0) { }", false)]
    public async Task InputHandler_ConstructorOnlyAffectsFallbackDiagnostic(string constructor, bool supportsFallback)
    {
        var entries = RoutingEntries.Replace("class Move : IMobaInputCommandHandler { }",
            "class Move : IMobaInputCommandHandler { " + constructor + " }", StringComparison.Ordinal);
        var diagnostics = await AnalyzeManifestSource(new MobaBattleRouteAnalyzer(), RoutingContracts + entries);
        if (supportsFallback)
            Assert.Empty(diagnostics);
        else
            Assert.Equal("AKSG9005", Assert.Single(diagnostics).Id);

        var result = Run(new MobaBattleRouteManifestGenerator(), RoutingContracts, entries);
        Assert.Empty(result.Diagnostics);
        Assert.Contains("registry.TryRegisterGenerated(10,", result.GeneratedText, StringComparison.Ordinal);
        CompileReference("InputHandlerConstructor", RoutingContracts + entries + result.GeneratedText);
    }

    [Fact]
    public void RoutingManifests_DirectRoutesAloneDoNotReplaceRequiredInputs()
    {
        const string direct = "namespace AbilityKit.Demo.Moba.Services { [MobaBattleRoute(1, MobaBattleRouteKind.RuntimeSnapshot)] class Snapshot { } }";
        var result = Run(new MobaBattleRouteManifestGenerator(), RoutingContracts, direct);
        Assert.Equal("AKSG9008", Assert.Single(result.Diagnostics).Id);
        Assert.DoesNotContain("registry.", result.GeneratedText, StringComparison.Ordinal);
    }

    /*
     * 使用最小运行时契约编译生成源码。三个入口都只能消费本程序集的完整声明集，
     * 不能在 Analyzer 未加载时注册合法子集，也不能在仅引用契约时生成第二份清单。
     */
    private const string ManifestContracts = """
        using System;
        namespace AbilityKit.Demo.Moba.Systems
        {
            public enum MobaTriggerPublication { Unknown, TypedOnly, IncludesObject }
            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true)]
            public sealed class MobaTriggerEventAttribute : Attribute
            {
                public MobaTriggerEventAttribute(string key, Type args, bool prefix = false) { }
                public string[] KnownEvents { get; set; }
                public bool GlobalObjectChannel { get; set; }
                public Type GlobalPayloadType { get; set; }
                public string[] KnownGlobalObjectEvents { get; set; }
                public string BindingMember { get; set; }
                public MobaTriggerPublication Publication { get; set; }
            }
            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
            public sealed class MobaTriggerPrefixMemberAttribute : Attribute
            {
                public MobaTriggerPrefixMemberAttribute(string eventName, string bindingMember) { }
                public bool GlobalObjectChannel { get; set; }
                public MobaTriggerPublication Publication { get; set; }
            }
            internal class MobaEventSubscriptionRegistry { }
            internal static partial class MobaGeneratedEventMappingManifest
            {
                static partial void AddGenerated(MobaEventSubscriptionRegistry registry, ref int count);
                static partial void CheckKnownPrefixEvent(string eventName, ref bool known);
                static partial void ResolvePublication(string eventName, ref MobaTriggerPublication publication);
                static partial void AddGlobalObjectEvents(System.Collections.Generic.Dictionary<string, Type> events, ref bool complete);
                static void AddExact<T>(MobaEventSubscriptionRegistry registry, string key, ref int count) => count++;
                static void AddPrefix<T>(MobaEventSubscriptionRegistry registry, string key, ref int count) => count++;
            }
        }
        namespace AbilityKit.Demo.Moba.Systems.Bootstrap.Flow
        {
            public sealed class MobaBootstrapStageAttribute : Attribute { }
            public abstract class MobaBootstrapStageBase { public abstract string Name { get; } }
            internal static partial class MobaGeneratedBootstrapStageManifest
            {
                static partial void AddGenerated(ref int count);
                static void Register(Func<MobaBootstrapStageBase> create, string name, ref int count) => count++;
            }
        }
        namespace AbilityKit.Demo.Moba.Services.Search
        {
            public sealed class MobaTargetSourceProviderAttribute : Attribute { public MobaTargetSourceProviderAttribute(int code) { } }
            public sealed class MobaTargetFilterAttribute : Attribute { public MobaTargetFilterAttribute(int code) { } }
            public sealed class MobaTargetOrderAttribute : Attribute { public MobaTargetOrderAttribute(int code) { } }
            public sealed class MobaTargetSelectAttribute : Attribute { public MobaTargetSelectAttribute(int code) { } }
            public interface IMobaTargetSourceFactory { }
            public interface IMobaTargetFilterFactory { }
            public interface IMobaTargetOrderFactory { }
            public interface IMobaTargetSelectFactory { }
            internal class MobaTargetQueryFactoryRegistry
            {
                public void RegisterSource(int code, IMobaTargetSourceFactory factory) { }
                public void RegisterFilter(int code, IMobaTargetFilterFactory factory) { }
                public void RegisterOrder(int code, IMobaTargetOrderFactory factory) { }
                public void RegisterSelect(int code, IMobaTargetSelectFactory factory) { }
            }
            internal static partial class MobaGeneratedTargetQueryFactoryManifest
            {
                static partial void AddGenerated(MobaTargetQueryFactoryRegistry registry, ref int count);
            }
        }
        """;

    private const string ManifestEntries = """
        namespace AbilityKit.Demo.Moba.Systems
        {
            [MobaTriggerEvent("event.a", typeof(int))] class EventA { }
            [MobaTriggerEvent("event.", typeof(long), true, KnownEvents = new[] { "event.z", "event.b" })] class EventPrefix { }
        }
        namespace AbilityKit.Demo.Moba.Systems.Bootstrap.Flow
        {
            [MobaBootstrapStage] class StageA : MobaBootstrapStageBase { public override string Name => "A"; }
            [MobaBootstrapStage] class StageB : MobaBootstrapStageBase { public override string Name => "B"; }
        }
        namespace AbilityKit.Demo.Moba.Services.Search
        {
            [MobaTargetSourceProvider(1)] class Source : IMobaTargetSourceFactory { }
            [MobaTargetFilter(1)] class Filter : IMobaTargetFilterFactory { }
            [MobaTargetOrder(1)] class Order : IMobaTargetOrderFactory { }
            [MobaTargetSelect(1)] class Select : IMobaTargetSelectFactory { }
        }
        """;

    [Theory]
    [InlineData(typeof(MobaEventMappingManifestGenerator), "AddExact<", "AKSG3003")]
    [InlineData(typeof(MobaBootstrapStageManifestGenerator), "Register(()", "AKSG6003")]
    [InlineData(typeof(MobaTargetQueryFactoryManifestGenerator), "registry.Register", "AKSG4003")]
    public void BuiltInManifest_RequiresCompleteLocalDeclarations(Type generatorType, string registration, string emptyId)
    {
        var generator = (ISourceGenerator)Activator.CreateInstance(generatorType)!;
        var complete = Run(generator, ManifestContracts, ManifestEntries);
        Assert.Empty(complete.Diagnostics);
        Assert.Contains(registration, complete.GeneratedText, StringComparison.Ordinal);
        CompileReference("Complete", ManifestContracts + ManifestEntries + complete.GeneratedText);
        var empty = Run(generator, ManifestContracts);
        Assert.Contains(empty.Diagnostics, diagnostic => diagnostic.Id == emptyId);
        Assert.Contains("throw new", empty.GeneratedText, StringComparison.Ordinal);
        var external = RunWithAdditionalReferences(generator, new[] { CompileReference("Runtime", ManifestContracts) }, ManifestEntries);
        Assert.Empty(external.GeneratedText);
        Assert.Empty(external.Diagnostics);
    }

    [Theory]
    [InlineData(typeof(MobaEventMappingManifestGenerator), "Systems", "[MobaTriggerEvent(\"event.a\", typeof(long))] class Duplicate { }", "AddExact<")]
    [InlineData(typeof(MobaEventMappingManifestGenerator), "Systems", "[MobaTriggerEvent(\"\", typeof(long))] class Invalid { }", "AddPrefix<")]
    [InlineData(typeof(MobaBootstrapStageManifestGenerator), "Systems.Bootstrap.Flow", "[MobaBootstrapStage] class Invalid { }", "Register(()")]
    [InlineData(typeof(MobaBootstrapStageManifestGenerator), "Systems.Bootstrap.Flow", "[MobaBootstrapStage] class Duplicate : MobaBootstrapStageBase { public override string Name => \"A\"; }", "Register(()")]
    [InlineData(typeof(MobaBootstrapStageManifestGenerator), "Systems.Bootstrap.Flow", "class Container { [MobaBootstrapStage] private class Hidden : MobaBootstrapStageBase { public override string Name => nameof(Hidden); } }", "Register(()")]
    [InlineData(typeof(MobaTargetQueryFactoryManifestGenerator), "Services.Search", "class Container<T> { [MobaTargetFilter(2)] public class Nested : IMobaTargetFilterFactory { } }", "registry.Register")]
    [InlineData(typeof(MobaTargetQueryFactoryManifestGenerator), "Services.Search", "[MobaTargetFilter(2)] record Invalid;", "registry.Register")]
    [InlineData(typeof(MobaTargetQueryFactoryManifestGenerator), "Services.Search", "[MobaTargetFilter(1)] class Duplicate : IMobaTargetFilterFactory { }", "registry.Register")]
    public void BuiltInManifest_RejectsInvalidOrDuplicateEntriesBeforeRegistering(Type generatorType, string domain, string entry, string registration)
    {
        var generator = (ISourceGenerator)Activator.CreateInstance(generatorType)!;
        var extra = "namespace AbilityKit.Demo.Moba." + domain + " { " + entry + " }";
        var result = Run(generator, ManifestContracts, ManifestEntries, extra);
        Assert.Contains("throw new global::System.InvalidOperationException", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain(registration, result.GeneratedText, StringComparison.Ordinal);
        Assert.Equal(result.GeneratedText, Run(generator, extra, ManifestEntries, ManifestContracts).GeneratedText);
        CompileReference("Rejected", ManifestContracts + ManifestEntries + extra + result.GeneratedText);
    }

    [Theory]
    [InlineData("public", true)]
    [InlineData("internal", true)]
    [InlineData("protected internal", true)]
    [InlineData("private protected", false)]
    [InlineData("protected", false)]
    [InlineData("private", false)]
    public async Task ConstructedManifests_RespectSameAssemblyConstructorAccess(string access, bool valid)
    {
        var entries = ManifestEntries + $$"""
            namespace AbilityKit.Demo.Moba.Systems.Bootstrap.Flow
            {
                [MobaBootstrapStage] class ExtraStage : MobaBootstrapStageBase
                {
                    {{access}} ExtraStage() { }
                    public override string Name => "Extra";
                }
            }
            namespace AbilityKit.Demo.Moba.Services.Search
            {
                [MobaTargetFilter(2)] class ExtraFilter : IMobaTargetFilterFactory
                {
                    {{access}} ExtraFilter() { }
                }
            }
            """;
        var stages = Run(new MobaBootstrapStageManifestGenerator(), ManifestContracts, entries);
        var factories = Run(new MobaTargetQueryFactoryManifestGenerator(), ManifestContracts, entries);
        Assert.Empty(stages.Diagnostics);
        Assert.Empty(factories.Diagnostics);
        Assert.Equal(valid, stages.GeneratedText.Contains(".ExtraStage()", StringComparison.Ordinal));
        Assert.Equal(valid, factories.GeneratedText.Contains(".ExtraFilter()", StringComparison.Ordinal));
        if (!valid)
        {
            Assert.DoesNotContain("Register(()", stages.GeneratedText, StringComparison.Ordinal);
            Assert.DoesNotContain("registry.Register", factories.GeneratedText, StringComparison.Ordinal);
        }
        CompileReference("ConstructorAccess", ManifestContracts + entries + stages.GeneratedText + factories.GeneratedText);
        await CheckAnalyzer(new MobaBootstrapStageAnalyzer(), "AKSG6001", "ExtraStage");
        await CheckAnalyzer(new MobaTargetQueryFactoryAnalyzer(), "AKSG4001", "ExtraFilter");

        async Task CheckAnalyzer(DiagnosticAnalyzer analyzer, string id, string typeName)
        {
            var diagnostics = await AnalyzeManifestSource(analyzer, ManifestContracts + entries);
            if (valid)
            {
                Assert.Empty(diagnostics);
                return;
            }

            var diagnostic = Assert.Single(diagnostics);
            Assert.Equal(id, diagnostic.Id);
            Assert.True(diagnostic.Location.IsInSource);
            var line = diagnostic.Location.GetLineSpan().StartLinePosition.Line;
            Assert.Contains(typeName, diagnostic.Location.SourceTree!.GetText().Lines[line].ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TargetQueryManifest_ReportsMissingKindEvenWhenOtherKindsAreValid()
    {
        var entries = ManifestEntries.Replace("[MobaTargetSelect(1)]", "", StringComparison.Ordinal);
        var result = Run(new MobaTargetQueryFactoryManifestGenerator(), ManifestContracts, entries);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("AKSG4003", diagnostic.Id);
        Assert.Contains("Select", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("registry.Register", result.GeneratedText, StringComparison.Ordinal);
    }

    [Fact]
    public void EventMappingManifest_KnownEventsDoNotBecomeExactBindings()
    {
        var result = Run(new MobaEventMappingManifestGenerator(), ManifestContracts, ManifestEntries);
        Assert.Empty(result.Diagnostics);
        Assert.Contains("AddPrefix<long>(registry, \"event.\"", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("case \"event.b\":", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("case \"event.z\":", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("case \"event.\":", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("case \"event.a\":", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("(registry, \"event.b\"", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("(registry, \"event.z\"", result.GeneratedText, StringComparison.Ordinal);
        CompileReference("KnownEvents", ManifestContracts + ManifestEntries + result.GeneratedText);
    }

    private const string GeneratedBindingContracts = """
        namespace AbilityKit.Demo.Moba.Services
        {
            internal readonly struct MobaBoundTriggerEvent<T>
            {
                internal MobaBoundTriggerEvent(string name) { }
            }
        }
        """;

    [Fact]
    public void EventMappingManifest_EmitsDomainBindingsFromExactDeclarations()
    {
        const string entries = """
            namespace Domain
            {
                using AbilityKit.Demo.Moba.Systems;
                [MobaTriggerEvent(CombatEvents.Committed, typeof(int), GlobalObjectChannel = true,
                    GlobalPayloadType = typeof(long), BindingMember = nameof(CombatEvents.Committed))]
                [MobaTriggerEvent(CombatEvents.Before, typeof(string), BindingMember = nameof(CombatEvents.Before))]
                public static partial class CombatEvents
                {
                    public const string Committed = "combat.committed";
                    public const string Before = "combat.before";
                    internal static AbilityKit.Demo.Moba.Services.MobaBoundTriggerEvent<int> Get() => Bound.Committed;
                }
            }
            """;
        var generator = new MobaEventMappingManifestGenerator();
        var result = Run(generator, ManifestContracts, GeneratedBindingContracts, entries);
        Assert.Empty(result.Diagnostics);
        Assert.Contains("AddExact<int>(registry, \"combat.committed\"", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("events.Add(\"combat.committed\", typeof(long))", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("MobaBoundTriggerEvent<int> @Committed = new(\"combat.committed\")", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("MobaBoundTriggerEvent<string> @Before", result.GeneratedText, StringComparison.Ordinal);
        Assert.Equal(result.GeneratedText, Run(generator, entries, GeneratedBindingContracts, ManifestContracts).GeneratedText);
        CompileReference("GeneratedBindings", ManifestContracts + GeneratedBindingContracts + entries + result.GeneratedText);
    }

    [Fact]
    public void EventMappingManifest_EmitsDeclaredPublicationCapabilities()
    {
        const string entries = """
            namespace Domain
            {
                using AbilityKit.Demo.Moba.Systems;
                [MobaTriggerEvent("probe.typed", typeof(int), Publication = MobaTriggerPublication.TypedOnly)]
                [MobaTriggerEvent("probe.object", typeof(string), Publication = MobaTriggerPublication.IncludesObject)]
                public static class Producer { }
            }
            """;
        var generator = new MobaEventMappingManifestGenerator();
        var result = Run(generator, ManifestContracts, entries);

        Assert.Empty(result.Diagnostics);
        Assert.Contains("case \"probe.typed\":", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("publication = global::AbilityKit.Demo.Moba.Systems.MobaTriggerPublication.TypedOnly", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("case \"probe.object\":", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("publication = global::AbilityKit.Demo.Moba.Systems.MobaTriggerPublication.IncludesObject", result.GeneratedText, StringComparison.Ordinal);
        Assert.Equal(result.GeneratedText, Run(generator, entries, ManifestContracts).GeneratedText);
        CompileReference("PublicationCapabilities", ManifestContracts + entries + result.GeneratedText);
    }

    [Fact]
    public void EventMappingManifest_EmitsPublicationForFixedPrefixMember()
    {
        const string entries = """
            namespace Domain
            {
                using AbilityKit.Demo.Moba.Systems;
                [MobaTriggerEvent("probe.", typeof(int), true)]
                [MobaTriggerPrefixMember("probe.start", nameof(Producer.Events.Start),
                    Publication = MobaTriggerPublication.IncludesObject)]
                public static partial class Producer
                {
                    public static class Events
                    {
                        public const string Start = "probe.start";
                    }
                }
            }
            """;
        var generator = new MobaEventMappingManifestGenerator();
        var result = Run(generator, ManifestContracts, GeneratedBindingContracts, entries);

        Assert.Empty(result.Diagnostics);
        Assert.Contains("case \"probe.start\":", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("publication = global::AbilityKit.Demo.Moba.Systems.MobaTriggerPublication.IncludesObject", result.GeneratedText, StringComparison.Ordinal);
        CompileReference("PrefixPublication", ManifestContracts + GeneratedBindingContracts + entries + result.GeneratedText);
    }

    [Fact]
    public async Task EventMappingManifest_ReportsConflictingPublicationCapabilities()
    {
        const string entries = """
            namespace Domain
            {
                using AbilityKit.Demo.Moba.Systems;
                [MobaTriggerEvent("probe.start", typeof(int), Publication = MobaTriggerPublication.TypedOnly)]
                public static class First { }
                [MobaTriggerEvent("probe.start", typeof(int), Publication = MobaTriggerPublication.IncludesObject)]
                public static class Second { }
            }
            """;
        var result = Run(new MobaEventMappingManifestGenerator(), ManifestContracts, entries);

        Assert.Contains("Incomplete MOBA EventMapping manifest", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("case \"probe.start\":", result.GeneratedText, StringComparison.Ordinal);
        var diagnostics = await AnalyzeManifestSource(new MobaEventMappingAnalyzer(), ManifestContracts + entries);
        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Id == MobaDiagnosticIds.InvalidEventMappingRuleId &&
            diagnostic.GetMessage().Contains("publication capability for 'probe.start'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("static class", "const string Event = \"probe.start\";", "false, BindingMember = \"Event\"")]
    [InlineData("static partial class", "", "false, BindingMember = \"\"")]
    [InlineData("static partial class", "const string Event = \"probe.start\";", "true, BindingMember = \"Event\"")]
    [InlineData("static partial class", "", "false, BindingMember = \"bad-name\"")]
    [InlineData("static partial class", "", "false, BindingMember = \"@Event\"")]
    [InlineData("partial class", "", "false, BindingMember = \"Event\"")]
    [InlineData("static partial class", "const string Bound = \"probe.start\";", "false, BindingMember = \"Bound\"")]
    public async Task EventMappingManifest_RejectsInvalidGeneratedBindingDeclarations(string ownerKind, string member, string options)
    {
        var entries = "namespace Domain { using AbilityKit.Demo.Moba.Systems; [MobaTriggerEvent(\"probe.start\", typeof(int), " +
            options + ")] " + ownerKind + " Probe { " + member + " } }";
        var result = Run(new MobaEventMappingManifestGenerator(), ManifestContracts, GeneratedBindingContracts, ManifestEntries, entries);
        Assert.Contains("Incomplete MOBA EventMapping manifest", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("AddExact<", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("MobaBoundTriggerEvent<", result.GeneratedText, StringComparison.Ordinal);
        var diagnostic = Assert.Single(await AnalyzeManifestSource(new MobaEventMappingAnalyzer(), ManifestContracts + GeneratedBindingContracts + ManifestEntries + entries));
        Assert.Equal("AKSG3001", diagnostic.Id);
        Assert.Contains("BindingMember", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EventMappingManifest_BindsExternalAndNestedEventNamesWithoutForwardingConstants()
    {
        const string entries = """
            namespace Domain
            {
                using AbilityKit.Demo.Moba.Systems;
                public static class FrameworkEvents { public const string Start = "framework.start"; }
                [MobaTriggerEvent(FrameworkEvents.Start, typeof(int), BindingMember = nameof(FrameworkEvents.Start))]
                public static partial class Executor { }
                [MobaTriggerEvent(Unit.Events.Start, typeof(long), BindingMember = nameof(Unit.Events.Start))]
                public static partial class Unit
                {
                    public static class Events { public const string Start = "unit.start"; }
                }
            }
            """;
        var generator = new MobaEventMappingManifestGenerator();
        var result = Run(generator, ManifestContracts, GeneratedBindingContracts, entries);
        Assert.Empty(result.Diagnostics);
        Assert.Contains("MobaBoundTriggerEvent<int> @Start = new(\"framework.start\")", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("MobaBoundTriggerEvent<long> @Start = new(\"unit.start\")", result.GeneratedText, StringComparison.Ordinal);
        Assert.Equal(result.GeneratedText, Run(generator, entries, GeneratedBindingContracts, ManifestContracts).GeneratedText);
        CompileReference("DomainBindings", ManifestContracts + GeneratedBindingContracts + entries + result.GeneratedText);
        Assert.Empty(await AnalyzeManifestSource(new MobaEventMappingAnalyzer(), ManifestContracts + GeneratedBindingContracts + entries));
    }

    [Fact]
    public async Task EventMappingManifest_RejectsConflictingGeneratedFieldNames()
    {
        const string entries = """
            namespace Domain
            {
                using AbilityKit.Demo.Moba.Systems;
                [MobaTriggerEvent("probe.start", typeof(int), BindingMember = "Event")]
                [MobaTriggerEvent("probe.stop", typeof(long), BindingMember = "Event")]
                public static partial class Probe { }
            }
            """;
        var result = Run(new MobaEventMappingManifestGenerator(), ManifestContracts, GeneratedBindingContracts, entries);
        Assert.Contains("Incomplete MOBA EventMapping manifest", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("AddExact<", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("MobaBoundTriggerEvent<", result.GeneratedText, StringComparison.Ordinal);
        var diagnostic = Assert.Single(await AnalyzeManifestSource(new MobaEventMappingAnalyzer(), ManifestContracts + GeneratedBindingContracts + entries));
        Assert.Equal("AKSG3001", diagnostic.Id);
        Assert.Contains("BindingMember", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Single(diagnostic.AdditionalLocations);
        Assert.NotEqual(diagnostic.Location.SourceSpan, diagnostic.AdditionalLocations[0].SourceSpan);
    }

    [Fact]
    public async Task EventMappingManifest_RejectsBindingOutsideManifestAssembly()
    {
        var reference = CompileReference("ManifestOwner", ManifestContracts);
        const string entries = """
            using AbilityKit.Demo.Moba.Systems;
            [MobaTriggerEvent("probe.start", typeof(int), BindingMember = "Start")]
            public static partial class Probe { }
            [MobaTriggerEvent("probe.external", typeof(int))]
            public static class External { }
            """;
        var diagnostic = Assert.Single(await AnalyzeManifestSource(new MobaEventMappingAnalyzer(), entries, reference));
        Assert.Equal("AKSG3001", diagnostic.Id);
        Assert.Contains("BindingMember", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EventMappingManifest_EmitsKnownPrefixBindingsWithoutExactRegistration()
    {
        const string entries = """
            namespace Domain
            {
                using AbilityKit.Demo.Moba.Systems;
                [MobaTriggerEvent("probe.", typeof(int), true, KnownGlobalObjectEvents = new[] { "probe.object" })]
                [MobaTriggerEvent("probe.sub.", typeof(long), true)]
                [MobaTriggerPrefixMember(Producer.Events.Start, nameof(Producer.Events.Start), GlobalObjectChannel = true)]
                [MobaTriggerPrefixMember(Producer.Events.Sub, nameof(Producer.Events.Sub), GlobalObjectChannel = false)]
                [MobaTriggerEvent("probe.exact", typeof(string), BindingMember = "Exact")]
                public static partial class Producer
                {
                    public static class Events
                    {
                        public const string Start = "probe.start";
                        public const string Sub = "probe.sub.start";
                    }
                }
            }
            """;
        var generator = new MobaEventMappingManifestGenerator();
        var result = Run(generator, ManifestContracts, GeneratedBindingContracts, entries);
        Assert.Empty(result.Diagnostics);
        Assert.Contains("AddPrefix<int>(registry, \"probe.\"", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("AddPrefix<long>(registry, \"probe.sub.\"", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("case \"probe.start\":", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("case \"probe.sub.start\":", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("MobaBoundTriggerEvent<int> @Start = new(\"probe.start\")", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("MobaBoundTriggerEvent<long> @Sub = new(\"probe.sub.start\")", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("MobaBoundTriggerEvent<string> @Exact", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("registry, \"probe.start\"", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("registry, \"probe.sub.start\"", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("events.Add(\"probe.start\", null)", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("events.Add(\"probe.object\", null)", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("events.Add(\"probe.sub.start\"", result.GeneratedText, StringComparison.Ordinal);
        Assert.Equal(result.GeneratedText, Run(generator, entries, GeneratedBindingContracts, ManifestContracts).GeneratedText);
        CompileReference("PrefixBindings", ManifestContracts + GeneratedBindingContracts + entries + result.GeneratedText);
        Assert.Empty(await AnalyzeManifestSource(new MobaEventMappingAnalyzer(), ManifestContracts + GeneratedBindingContracts + entries));
    }

    [Theory]
    [InlineData("[MobaTriggerPrefixMember(\"other.start\", \"Start\")]", "prefix mapping on the same owner", false)]
    [InlineData("[MobaTriggerPrefixMember(\"probe.\", \"Start\")]", "prefix mapping on the same owner", false)]
    [InlineData("[MobaTriggerPrefixMember(\"probe.start\", \"bad-name\")]", "BindingMember", false)]
    [InlineData("[MobaTriggerPrefixMember(\"probe.object\", \"ObjectEvent\")]", "duplicate event", false)]
    [InlineData("[MobaTriggerPrefixMember(\"probe.object\", \"ObjectEvent\", GlobalObjectChannel = true)]", "duplicate event", false)]
    [InlineData("[MobaTriggerPrefixMember(\"probe.start\", \"Start\", GlobalObjectChannel = true)][MobaTriggerPrefixMember(\"probe.start\", \"Other\", GlobalObjectChannel = true)]", "duplicate event", false)]
    [InlineData("[MobaTriggerPrefixMember(\"probe.start\", \"Start\")][MobaTriggerPrefixMember(\"probe.start\", \"Other\")]", "duplicate event", false)]
    [InlineData("[MobaTriggerPrefixMember(\"probe.start\", \"Start\")][MobaTriggerPrefixMember(\"probe.stop\", \"Start\")]", "BindingMember", true)]
    [InlineData("[MobaTriggerPrefixMember(\"probe.start\", \"Start\")][MobaTriggerEvent(\"probe.exact\", typeof(int), BindingMember = \"Start\")]", "BindingMember", true)]
    [InlineData("[MobaTriggerPrefixMember(\"probe.start\", \"Start\")][MobaTriggerEvent(\"probe.start\", typeof(long))]", "shadowed", true)]
    public async Task EventMappingManifest_RejectsInvalidPrefixBindings(string attributes, string message, bool conflict)
    {
        var entries = "namespace Domain { using AbilityKit.Demo.Moba.Systems; " +
            "[MobaTriggerEvent(\"probe.\", typeof(int), true, KnownGlobalObjectEvents = new[] { \"probe.object\" })]" +
            attributes + " public static partial class Probe { } }";
        var result = Run(new MobaEventMappingManifestGenerator(), ManifestContracts, GeneratedBindingContracts, entries);
        Assert.Contains("Incomplete MOBA EventMapping manifest", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("AddPrefix<", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("MobaBoundTriggerEvent<", result.GeneratedText, StringComparison.Ordinal);
        var diagnostic = Assert.Single(await AnalyzeManifestSource(new MobaEventMappingAnalyzer(), ManifestContracts + GeneratedBindingContracts + entries));
        Assert.Equal("AKSG3001", diagnostic.Id);
        Assert.Contains(message, diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Equal(conflict ? 1 : 0, diagnostic.AdditionalLocations.Count);
    }

    [Fact]
    public async Task EventMappingManifest_RejectsPrefixMemberShadowedByOtherOwner()
    {
        const string entries = """
            namespace Domain
            {
                using AbilityKit.Demo.Moba.Systems;
                [MobaTriggerEvent("probe.", typeof(int), true)]
                [MobaTriggerPrefixMember("probe.sub.start", "Start")]
                public static partial class Producer { }
                [MobaTriggerEvent("probe.sub.", typeof(long), true)]
                public static class Narrower { }
            }
            """;
        var result = Run(new MobaEventMappingManifestGenerator(), ManifestContracts, GeneratedBindingContracts, entries);
        Assert.Contains("Incomplete MOBA EventMapping manifest", result.GeneratedText, StringComparison.Ordinal);
        var diagnostic = Assert.Single(await AnalyzeManifestSource(new MobaEventMappingAnalyzer(), ManifestContracts + GeneratedBindingContracts + entries));
        Assert.Equal("AKSG3001", diagnostic.Id);
        Assert.Contains("shadowed", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Single(diagnostic.AdditionalLocations);
    }

    [Fact]
    public async Task EventMappingManifest_RejectsOrphanPrefixMember()
    {
        const string entries = """
            namespace Domain
            {
                using AbilityKit.Demo.Moba.Systems;
                [MobaTriggerEvent("probe.", typeof(int), true)]
                public static class Mapping { }
                [MobaTriggerPrefixMember("probe.start", "Start")]
                public static partial class Producer { }
            }
            """;
        var result = Run(new MobaEventMappingManifestGenerator(), ManifestContracts, GeneratedBindingContracts, entries);
        Assert.Contains("Incomplete MOBA EventMapping manifest", result.GeneratedText, StringComparison.Ordinal);
        var diagnostic = Assert.Single(await AnalyzeManifestSource(new MobaEventMappingAnalyzer(), ManifestContracts + GeneratedBindingContracts + entries));
        Assert.Equal("AKSG3001", diagnostic.Id);
        Assert.Contains("same owner", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("true, GlobalObjectChannel = true", "requires an exact mapping")]
    [InlineData("false, GlobalPayloadType = typeof(long)", "requires GlobalObjectChannel")]
    [InlineData("false, GlobalObjectChannel = true, GlobalPayloadType = null", "closed type")]
    [InlineData("false, KnownGlobalObjectEvents = new[] { \"probe.start\" }", "on a prefix mapping")]
    [InlineData("true, KnownGlobalObjectEvents = new[] { \"other.start\" }", "full event names")]
    [InlineData("true, KnownGlobalObjectEvents = null", "non-null array")]
    [InlineData("true, KnownEvents = new[] { \"probe.start\" }, KnownGlobalObjectEvents = new[] { \"probe.start\" }", "duplicate event")]
    [InlineData("false, KnownEvents = new[] { \"probe.start\" }", "on a prefix mapping")]
    [InlineData("true, KnownEvents = null", "non-null array")]
    [InlineData("true, KnownEvents = new string[] { null }", "full event names")]
    [InlineData("true, KnownEvents = new[] { \"other.start\" }", "full event names")]
    [InlineData("true, KnownEvents = new[] { \"probe.\" }", "with a suffix")]
    [InlineData("true, KnownEvents = new[] { \"probe.start\", \"probe.start\" }", "duplicate event")]
    public async Task EventMappingManifest_RejectsInvalidKnownEvents(string options, string message)
    {
        var extra = "namespace AbilityKit.Demo.Moba.Systems { [MobaTriggerEvent(\"probe.\", typeof(int), " + options + ")] class Probe { } }";
        var result = Run(new MobaEventMappingManifestGenerator(), ManifestContracts, ManifestEntries, extra);
        Assert.Contains("throw new global::System.InvalidOperationException", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("AddPrefix<", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("case \"event.b\":", result.GeneratedText, StringComparison.Ordinal);

        var compilation = CSharpCompilation.Create("InvalidKnownEvents",
            new[] { ManifestContracts, ManifestEntries, extra }.Select(source => CSharpSyntaxTree.ParseText(source, ParseOptions)), References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var diagnostics = await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MobaEventMappingAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidEventMappingRuleId &&
            diagnostic.GetMessage().Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void EventMappingManifest_ProjectsExplicitGlobalObjectEventsWithoutChangingBindings()
    {
        const string entries = """
            namespace AbilityKit.Demo.Moba.Systems
            {
                [MobaTriggerEvent("probe.a", typeof(int), GlobalObjectChannel = true)] class Exact { }
                [MobaTriggerEvent("probe.b", typeof(int), GlobalObjectChannel = true, GlobalPayloadType = typeof(long))] class Projected { }
                [MobaTriggerEvent("probe.", typeof(int), true, KnownGlobalObjectEvents = new[] { "probe.c" }, KnownEvents = new[] { "probe.d" })] class Prefix { }
            }
            """;
        var generator = new MobaEventMappingManifestGenerator();
        var result = Run(generator, ManifestContracts, entries);
        Assert.Empty(result.Diagnostics);
        Assert.Contains("events.Add(\"probe.a\", null);", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("events.Add(\"probe.b\", typeof(long));", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("events.Add(\"probe.c\", null);", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("case \"probe.c\":", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("events.Add(\"probe.d\"", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("(registry, \"probe.c\"", result.GeneratedText, StringComparison.Ordinal);
        Assert.Equal(result.GeneratedText, Run(generator, entries, ManifestContracts).GeneratedText);
        CompileReference("GlobalObjectEvents", ManifestContracts + entries + result.GeneratedText);
    }

    [Fact]
    public async Task EventMappingManifest_RejectsCompetingGlobalObjectDeclarations()
    {
        const string entries = """
            namespace AbilityKit.Demo.Moba.Systems
            {
                [MobaTriggerEvent("probe.a", typeof(int), GlobalObjectChannel = true)] class Exact { }
                [MobaTriggerEvent("probe.", typeof(int), true, KnownGlobalObjectEvents = new[] { "probe.a" })] class Prefix { }
            }
            """;
        var result = Run(new MobaEventMappingManifestGenerator(), ManifestContracts, entries);
        Assert.DoesNotContain("events.Add(", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("AddExact<", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("throw new", result.GeneratedText, StringComparison.Ordinal);
        var diagnosis = Assert.Single(await AnalyzeManifestSource(new MobaEventMappingAnalyzer(), ManifestContracts + entries));
        Assert.Equal(MobaDiagnosticIds.InvalidEventMappingRuleId, diagnosis.Id);
        Assert.Contains("global object channel for 'probe.a'", diagnosis.GetMessage(), StringComparison.Ordinal);
        Assert.True(diagnosis.Location.IsInSource);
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

    private const string ConfigManifestContracts = """
        namespace AbilityKit.Demo.Moba.Config.Core
        {
            [System.AttributeUsage(System.AttributeTargets.Assembly, AllowMultiple = true)]
            public sealed class MobaConfigTableAttribute : System.Attribute
            {
                public MobaConfigTableAttribute(string path, System.Type dto, System.Type mo, string group, int order) { }
            }
            internal static partial class MobaGeneratedConfigTableManifest
            {
                static partial void AddGenerated(System.Collections.Generic.List<MobaConfigTableSpec> specs, ref int count);
            }
            internal class MobaConfigTableSpec
            {
                public MobaConfigTableSpec(string path, System.Type dto, System.Type mo, string group, int order,
                    System.Func<System.Array, object> dtoFactory, System.Func<System.Array, object> moFactory,
                    System.Action<System.Array, System.Collections.Generic.ISet<int>> changed) { }
            }
        }
        namespace AbilityKit.Ability.Config
        {
            public static class ConfigTableFactory
            {
                public static object CreateDtoTable<T>(System.Array source, System.Func<T, int> key) => null;
                public static object CreateEntryTable<T, M>(System.Array source, System.Func<T, int> key, System.Func<T, M> convert) => null;
                public static void CollectChangedIds<T>(System.Array source, System.Collections.Generic.ISet<int> ids, System.Func<T, int> key) { }
            }
        }
        public class Row { public int Id { get; set; } }
        public class Model { public Model(Row row) { } }
        public class OtherRow { public int Code; }
        public class OtherModel { public OtherModel(OtherRow row) { } }
        """;

    private const string ConfigEntry = "[assembly: AbilityKit.Demo.Moba.Config.Core.MobaConfigTable(\"a.json\", typeof(Row), typeof(Model), \"Legacy\", 2)]";

    [Fact]
    public void ConfigManifest_CompilesInStableOrderAndDoesNotRunInConsumers()
    {
        const string other = "[assembly: AbilityKit.Demo.Moba.Config.Core.MobaConfigTable(\"b.json\", typeof(OtherRow), typeof(OtherModel), \"Legacy\", 1)]";
        var generator = new MobaConfigTableManifestGenerator();
        var result = Run(generator, ConfigManifestContracts, ConfigEntry, other);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(result.GeneratedText, Run(generator, other, ConfigEntry, ConfigManifestContracts).GeneratedText);
        Assert.True(result.GeneratedText.IndexOf("b.json", StringComparison.Ordinal) < result.GeneratedText.IndexOf("a.json", StringComparison.Ordinal));
        var owner = CompileReference("ConfigOwner", ConfigEntry + other + ConfigManifestContracts + result.GeneratedText);
        var external = RunWithAdditionalReferences(generator, new[] { owner }, ConfigEntry);
        Assert.Empty(external.GeneratedText);
        Assert.Empty(external.Diagnostics);
        var empty = Run(generator, ConfigManifestContracts);
        Assert.Equal("AKSG1003", Assert.Single(empty.Diagnostics).Id);
        Assert.Contains("throw new", empty.GeneratedText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "AKSG1001")]
    [InlineData("a.json", "AKSG1002")]
    public async Task ConfigManifest_RejectsMixedDeclarationsWithoutPublishingFactories(string path, string expected)
    {
        var other = $"[assembly: AbilityKit.Demo.Moba.Config.Core.MobaConfigTable(\"{path}\", typeof(OtherRow), typeof(OtherModel), \"Legacy\", 1)]";
        var generator = new MobaConfigTableManifestGenerator();
        var result = Run(generator, ConfigManifestContracts, ConfigEntry, other);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(result.GeneratedText, Run(generator, other, ConfigEntry, ConfigManifestContracts).GeneratedText);
        Assert.Contains("throw new", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("specs.Add", result.GeneratedText, StringComparison.Ordinal);
        var source = ConfigEntry + other + ConfigManifestContracts;
        CompileReference("RejectedConfig", source + result.GeneratedText);
        var diagnostics = await AnalyzeManifestSource(new MobaConfigTableAnalyzer(), source);
        Assert.Equal(expected, Assert.Single(diagnostics).Id);
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeManifestSource(DiagnosticAnalyzer analyzer, string source,
        params MetadataReference[] additional)
    {
        var compilation = CSharpCompilation.Create("ManifestContracts",
            new[] { CSharpSyntaxTree.ParseText(source, ParseOptions) }, References.Concat(additional),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return await compilation.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
    }

    [Theory]
    [InlineData("Level", true)]
    [InlineData("Missing", false)]
    public async Task PayloadManifest_RejectsPartialCatalogWithOneLocatedDiagnostic(string member, bool duplicate)
    {
        var extra = $$"""
            namespace AbilityKit.Demo.Moba
            {
                [GeneratePayloadAccessor(typeof(Payload), typeof(Fields), nameof(Fields.Level), "{{member}}", PayloadAccessorValueKind.Int)]
                public sealed partial class OtherAccessor { }
            }
            """;
        var source = PayloadAccessorTestSource + extra;
        var result = Run(new MobaPayloadFieldIdsGenerator(), source);
        Assert.Empty(result.Diagnostics);
        Assert.Contains("Incomplete MOBA payload accessor manifest", result.GeneratedText, StringComparison.Ordinal);
        var diagnostic = Assert.Single(await AnalyzeManifestSource(new MobaPayloadFieldIdsAnalyzer(), source));
        Assert.Equal("AKSG2001", diagnostic.Id);
        Assert.True(diagnostic.Location.IsInSource);
        Assert.Equal(duplicate ? 1 : 0, diagnostic.AdditionalLocations.Count);
        var owner = CompileReference("PayloadOwner", PayloadAccessorTestSource);
        Assert.Empty(await AnalyzeManifestSource(new MobaPayloadFieldIdsAnalyzer(), extra, owner));
        Assert.Empty(RunWithAdditionalReferences(new MobaPayloadFieldIdsGenerator(), new[] { owner }, extra).GeneratedText);
    }

    private const string PayloadAccessorTestSource = """
            using System;
            namespace AbilityKit.Demo.Moba.Config.Core { public sealed class MobaConfigDatabase { } }
            namespace AbilityKit.Triggering.Payload
            {
                public interface IPayloadIntAccessor<T> { bool TryGet(in T args, int fieldId, out int value); }
                public interface IPayloadDoubleAccessor<T> { bool TryGet(in T args, int fieldId, out double value); }
                public sealed class PayloadAccessorRegistry
                {
                    public void RegisterIntAccessor<T>(IPayloadIntAccessor<T> accessor, Func<int, bool> supports) { }
                    public void RegisterDoubleAccessor<T>(IPayloadDoubleAccessor<T> accessor, Func<int, bool> supports) { }
                }
            }
            namespace AbilityKit.Demo.Moba
            {
                public enum PayloadAccessorValueKind { Int, Double, Enum, Bool, Fixed64, ClampMinOneInt, DoubleOnly, NarrowInt64 }
                [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)] public sealed class GeneratePayloadAccessorAttribute : Attribute
                { public GeneratePayloadAccessorAttribute(Type payload, Type catalog, string field, string member, PayloadAccessorValueKind kind, bool legacy = false) { } public string FieldIdLabel { get; set; } public string AvailableWhen { get; set; } public bool AuthoringDirectOnly { get; set; } public bool SourceIsReader { get; set; } }
                [AttributeUsage(AttributeTargets.Class)] public sealed class GeneratePayloadAccessorOptionsAttribute : Attribute
                { public bool ObjectOnly { get; set; } public bool DynamicDoubleFields { get; set; } public bool InstanceDynamicNumericFields { get; set; } public string DynamicFieldPrefix { get; set; } public Type DynamicFieldNamesProvider { get; set; } }
                internal sealed class MobaDynamicPayloadFieldCatalog
                {
                    public MobaDynamicPayloadFieldCatalog(string prefix, Func<Config.Core.MobaConfigDatabase, System.Collections.Generic.IEnumerable<string>> names, Func<string, int> id, PayloadAccessorValueKind kind) { }
                    public Func<int, bool> CreateSupport(Func<Config.Core.MobaConfigDatabase> configs, Func<int, bool> declared) => declared;
                }
                internal static class Names
                {
                    internal static System.Collections.Generic.IEnumerable<string> EnumerateNames(Config.Core.MobaConfigDatabase config) => new[] { "bonus" };
                }
                internal readonly struct MobaPayloadFieldDescriptor
                { public MobaPayloadFieldDescriptor(string path, int id, PayloadAccessorValueKind valueKind, string label, bool authoringDirectOnly) { AuthoringDirectOnly = authoringDirectOnly; } public bool AuthoringDirectOnly { get; } }
                public static class Fields
                {
                    public const string Level = "level";
                    public const string Score = "score";
                    public const string Wave = "wave";
                    public static int FieldId(string value) => value == Level ? 1 : value == Score ? 3 : 4;
                    public static int LegacyFieldId(string value) => 2;
                }
                public sealed class Payload { public int Level { get; set; } public double Score { get; set; } public long Wave { get; set; } }
                [GeneratePayloadAccessor(typeof(Payload), typeof(Fields), nameof(Fields.Level), nameof(Payload.Level), PayloadAccessorValueKind.ClampMinOneInt, true, FieldIdLabel = "Level")]
                [GeneratePayloadAccessor(typeof(Payload), typeof(Fields), nameof(Fields.Score), nameof(Payload.Score), PayloadAccessorValueKind.DoubleOnly)]
                [GeneratePayloadAccessor(typeof(Payload), typeof(Fields), nameof(Fields.Wave), nameof(Payload.Wave), PayloadAccessorValueKind.NarrowInt64)]
                public sealed partial class Accessor { }
            }
            """;

    [Fact]
    public void PayloadAccessor_InstanceDynamicFieldsPreserveFixedContractsAndInstanceIsolation()
    {
        var source = PayloadAccessorTestSource
            .Replace("nameof(Payload.Level), PayloadAccessorValueKind.ClampMinOneInt", "nameof(ReadLevel), PayloadAccessorValueKind.ClampMinOneInt", StringComparison.Ordinal)
            .Replace("true, FieldIdLabel = \"Level\"", "true, FieldIdLabel = \"Level\", SourceIsReader = true", StringComparison.Ordinal)
            .Replace("public sealed partial class Accessor { }", """
                [GeneratePayloadAccessorOptions(InstanceDynamicNumericFields = true, DynamicFieldPrefix = "param.", DynamicFieldNamesProvider = typeof(Names))]
                public sealed partial class Accessor
                {
                    private readonly int _offset;
                    public Accessor(int offset) { _offset = offset; }
                    private bool ReadLevel(in Payload args, out int value) { value = args.Level + _offset; return true; }
                    private partial bool SupportsDynamicNumericField(int fieldId) => fieldId == 8 + _offset || fieldId == 3;
                    private partial bool TryReadDynamicNumeric(in Payload args, int fieldId, out double value)
                    { value = 2.5 + _offset; return SupportsDynamicNumericField(fieldId); }
                }
                public static class Probe
                {
                    public static bool Check()
                    {
                        var first = new Accessor(1);
                        var second = new Accessor(2);
                        var payload = new Payload { Level = 2, Score = 7.25 };
                        return first.TryGet(in payload, 1, out int level) && level == 3
                            && second.TryGet(in payload, 2, out double number) && number == 4
                            && first.SupportsRuntimeField(9) && !second.SupportsRuntimeField(9)
                            && first.TryGet(in payload, 9, out number) && number == 3.5
                            && first.TryGet(in payload, 9, out level) && level == 4
                            && !first.TryGet(in payload, 3, out level) && !first.SupportsRuntimeIntField(3)
                            && first.TryGet(in payload, 3, out number) && number == 7.25
                            && !first.TryGet(in payload, 10, out number) && number == 0
                            && MobaGeneratedPayloadAccessorManifest.TryGetFields(typeof(Payload), out var fields) && fields.Count == 3
                            && MobaGeneratedPayloadAccessorManifest.TryGetFieldSupport(typeof(Payload), out var supports) && supports(1) && !supports(9)
                            && MobaGeneratedPayloadAccessorManifest.TryGetDynamicFields(typeof(Payload), out _)
                            && !MobaGeneratedPayloadAccessorManifest.TryReadDouble(payload, 1, out _, out var handled) && !handled;
                    }
                }
                """, StringComparison.Ordinal);
        var result = Run(new MobaPayloadFieldIdsGenerator(), source);
        Assert.DoesNotContain("new global::AbilityKit.Demo.Moba.Accessor()", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("registry.RegisterDoubleAccessor<global::AbilityKit.Demo.Moba.Payload>(this, SupportsRuntimeField)", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("new MobaDynamicPayloadFieldCatalog(\"param.\", global::AbilityKit.Demo.Moba.Names.EnumerateNames, global::AbilityKit.Demo.Moba.Fields.FieldId, PayloadAccessorValueKind.Double)", result.GeneratedText, StringComparison.Ordinal);
        var compilation = CSharpCompilation.Create("InstancePayloadAccessorProbe",
            new[] { CSharpSyntaxTree.ParseText(source + "\n" + result.GeneratedText, ParseOptions) }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        var assembly = System.Reflection.Assembly.Load(stream.ToArray());
        Assert.Equal(true, assembly.GetType("AbilityKit.Demo.Moba.Probe")!.GetMethod("Check")!.Invoke(null, null));
    }

    [Theory]
    [InlineData("InstanceDynamicNumericFields = true, ObjectOnly = true", "instance dynamic numeric fields cannot combine")]
    [InlineData("InstanceDynamicNumericFields = true, DynamicDoubleFields = true", "instance dynamic numeric fields cannot combine")]
    [InlineData("InstanceDynamicNumericFields = true, DynamicFieldPrefix = \"param.\"", "configured dynamic fields require")]
    [InlineData("InstanceDynamicNumericFields = true, DynamicFieldPrefix = \"param.\", DynamicFieldNamesProvider = typeof(Payload)", "configured dynamic fields require")]
    [InlineData("DynamicFieldPrefix = \"param.\", DynamicFieldNamesProvider = typeof(Names)", "configured dynamic fields require")]
    public async Task PayloadAccessor_RejectsConflictingInstanceOptions(string options, string message)
    {
        var source = PayloadAccessorTestSource.Replace("public sealed partial class Accessor { }",
            "[GeneratePayloadAccessorOptions(" + options + ")] public sealed partial class Accessor { }", StringComparison.Ordinal);
        var compilation = CSharpCompilation.Create("InvalidInstancePayloadAccessor",
            new[] { CSharpSyntaxTree.ParseText(source, ParseOptions) }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var diagnostics = await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MobaPayloadFieldIdsAnalyzer())).GetAnalyzerDiagnosticsAsync();
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPayloadFieldIdsDeclarationRuleId && diagnostic.GetMessage().Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void PayloadAccessor_OptionsPreserveObjectOnlyAndDynamicDoubleContracts()
    {
        var source = PayloadAccessorTestSource.Replace("public double Score", "public int Score", StringComparison.Ordinal)
            .Replace("public sealed partial class Accessor { }", """
                [GeneratePayloadAccessorOptions(ObjectOnly = true, DynamicDoubleFields = true)]
                public sealed partial class Accessor
                {
                    private static partial bool TryReadDynamicDouble(in Payload args, int fieldId, out double value)
                    { value = 99; return fieldId == 8 || fieldId == 3; }
                }
                public static class Probe
                {
                    public static bool Check()
                    {
                        var payload = new Payload { Score = 7 };
                        return !Accessor.SupportsField(8) && !Accessor.SupportsIntField(8) && !Accessor.SupportsIntField(3)
                            && MobaGeneratedPayloadAccessorManifest.TryReadDouble(payload, 3, out var number, out var handled) && handled && number == 7
                            && MobaGeneratedPayloadAccessorManifest.TryReadDouble(payload, 8, out number, out handled) && handled && number == 99
                            && !MobaGeneratedPayloadAccessorManifest.TryReadInt(payload, 8, out _, out handled) && handled
                            && !MobaGeneratedPayloadAccessorManifest.TryReadDouble(payload, 9, out number, out handled) && handled && number == 0;
                    }
                }
                """, StringComparison.Ordinal);
        var result = Run(new MobaPayloadFieldIdsGenerator(), source);
        Assert.DoesNotContain("registry.RegisterIntAccessor<", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("registry.RegisterDoubleAccessor<", result.GeneratedText, StringComparison.Ordinal);
        var compilation = CSharpCompilation.Create("DynamicPayloadAccessorProbe",
            new[] { CSharpSyntaxTree.ParseText(source + "\n" + result.GeneratedText, ParseOptions) }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        var assembly = System.Reflection.Assembly.Load(stream.ToArray());
        Assert.Equal(true, assembly.GetType("AbilityKit.Demo.Moba.Probe")!.GetMethod("Check")!.Invoke(null, null));
    }

    [Fact]
    public async Task PayloadAccessor_GeneratesLegacyAndConversionPaths()
    {
        const string source = PayloadAccessorTestSource;

        var result = Run(new MobaPayloadFieldIdsGenerator(), source);
        Assert.Contains("fieldId == LevelId || fieldId == LevelLegacyId", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("global::System.Math.Max(1, args.Level)", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("ScoreId, (global::AbilityKit.Demo.Moba.PayloadAccessorValueKind)6, null", result.GeneratedText, StringComparison.Ordinal);
        Assert.DoesNotContain("(int)global::System.Math.Round((double)args.Score)", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("MobaGeneratedPayloadAccessorManifest", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("RegisterIntAccessor<global::AbilityKit.Demo.Moba.Payload>(accessor0, global::AbilityKit.Demo.Moba.Accessor.SupportsIntField)", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("RegisterDoubleAccessor<global::AbilityKit.Demo.Moba.Payload>(accessor0, global::AbilityKit.Demo.Moba.Accessor.SupportsField)", result.GeneratedText, StringComparison.Ordinal);
        Assert.Equal(2, result.GeneratedText.Split("unchecked((int)args.Wave)", StringSplitOptions.None).Length - 1);
        var owner = CompileReference("PayloadAccessorGenerated", source + "\n" + result.GeneratedText);
        var consumer = RunWithAdditionalReferences(new MobaPayloadFieldIdsGenerator(), new[] { owner }, "public class Consumer { }");
        Assert.Empty(consumer.GeneratedSources);

        var invalid = source.Replace("PayloadAccessorValueKind.DoubleOnly)]", "PayloadAccessorValueKind.DoubleOnly, FieldIdLabel = \"invalid\")]", StringComparison.Ordinal);
        var compilation = CSharpCompilation.Create("InvalidAccessor", new[] { CSharpSyntaxTree.ParseText(invalid, ParseOptions) }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var diagnostics = await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MobaPayloadFieldIdsAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPayloadFieldIdsDeclarationRuleId &&
            diagnostic.GetMessage().Contains("double-only fields", StringComparison.Ordinal));

        var privateConstructor = source.Replace("partial class Accessor { }", "partial class Accessor { private Accessor() { } }", StringComparison.Ordinal);
        compilation = CSharpCompilation.Create("InvalidRegistration", new[] { CSharpSyntaxTree.ParseText(privateConstructor, ParseOptions) }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        diagnostics = await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MobaPayloadFieldIdsAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPayloadFieldIdsDeclarationRuleId &&
            diagnostic.GetMessage().Contains("accessible parameterless constructor", StringComparison.Ordinal));
        Assert.DoesNotContain("new global::AbilityKit.Demo.Moba.Accessor()", Run(new MobaPayloadFieldIdsGenerator(), privateConstructor).GeneratedText, StringComparison.Ordinal);
    }

    private static string NestedPayloadAccessorSource(string path) => PayloadAccessorTestSource
        .Replace("public sealed class Payload { public int Level { get; set; } public double Score { get; set; } public long Wave { get; set; } }", """
            public abstract class PayloadBase { public int Level { get; set; } }
            public struct Sample { public double Value; public string Text; }
            public sealed class Reading
            {
                public Sample Sample { get; set; }
                private double Hidden => 42;
                public static double Static => 42;
                public double Method() => 42;
                public double PrivateGetter { private get; set; }
            }
            public class Payload : PayloadBase
            {
                public long Wave { get; set; }
                public int Reads { get; private set; }
                public Reading Reading { get; set; }
                public Reading Node { get { Reads++; return Reading; } }
            }
            public sealed class UnregisteredPayload : Payload { }
            public static class Probe
            {
                public static bool Check()
                {
                    var accessor = new Accessor();
                    var payload = new Payload { Level = 8 };
                    if (!accessor.TryGet(in payload, 1, out int level) || level != 8) return false;
                    if (accessor.TryGet(in payload, 3, out double missing) || missing != 0 || payload.Reads != 1) return false;
                    payload.Reading = new Reading { Sample = new Sample { Value = 5.25 } };
                    if (!accessor.TryGet(in payload, 3, out double value) || value != 5.25 || payload.Reads != 2) return false;
                    if (accessor.TryGet(in payload, 3, out int integer) || integer != 0 || payload.Reads != 2) return false;
                    if (!MobaGeneratedPayloadAccessorManifest.TryReadInt(payload, 2, out int legacyLevel, out bool handled) || !handled || legacyLevel != 8) return false;
                    if (!MobaGeneratedPayloadAccessorManifest.TryReadDouble(payload, 3, out double number, out handled) || !handled || number != 5.25 || payload.Reads != 3) return false;
                    if (MobaGeneratedPayloadAccessorManifest.TryReadInt(payload, 3, out integer, out handled) || !handled || integer != 0 || payload.Reads != 3) return false;
                    payload.Reading = null;
                    if (MobaGeneratedPayloadAccessorManifest.TryReadDouble(payload, 3, out number, out handled) || !handled || number != 0 || payload.Reads != 4) return false;
                    if (MobaGeneratedPayloadAccessorManifest.TryReadInt(new object(), 1, out integer, out handled) || handled || integer != 0) return false;
                    if (MobaGeneratedPayloadAccessorManifest.TryReadInt(new UnregisteredPayload { Level = 9 }, 1, out integer, out handled) || handled || integer != 0) return false;
                    if (MobaGeneratedPayloadAccessorManifest.TryReadDouble(null, 3, out number, out handled) || handled || number != 0) return false;
                    return !MobaGeneratedPayloadAccessorManifest.TryReadDouble(payload, 99, out number, out handled) && handled && number == 0;
                }
            }
            """, StringComparison.Ordinal)
        .Replace("nameof(Payload.Score)", "\"" + path + "\"", StringComparison.Ordinal);

    [Fact]
    public void PayloadAccessor_ResolvesInheritedAndNestedMembers()
    {
        var source = NestedPayloadAccessorSource("Node.Sample.Value");
        var result = Run(new MobaPayloadFieldIdsGenerator(), source);
        Assert.Contains("var source0 = args.Node;", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("if (source0 is null) return false;", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("var source1 = source0.Sample;", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("(double)source1.Value", result.GeneratedText, StringComparison.Ordinal);
        var compilation = CSharpCompilation.Create("NestedPayloadAccessorProbe",
            new[] { CSharpSyntaxTree.ParseText(source + "\n" + result.GeneratedText, ParseOptions) }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        var assembly = System.Reflection.Assembly.Load(stream.ToArray());
        Assert.Equal(true, assembly.GetType("AbilityKit.Demo.Moba.Probe")!.GetMethod("Check")!.Invoke(null, null));
    }

    [Theory]
    [InlineData("Node.Missing")]
    [InlineData("Node.Hidden")]
    [InlineData("Node.Static")]
    [InlineData("Node.Method")]
    [InlineData("Node.PrivateGetter")]
    [InlineData("Node.Sample.Text")]
    [InlineData("Node..Sample")]
    public async Task PayloadAccessor_RejectsInvalidNestedMemberPaths(string path)
    {
        var source = NestedPayloadAccessorSource(path);
        var compilation = CSharpCompilation.Create("InvalidNestedPayloadAccessor", new[] { CSharpSyntaxTree.ParseText(source, ParseOptions) }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var diagnostics = await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MobaPayloadFieldIdsAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPayloadFieldIdsDeclarationRuleId &&
            diagnostic.GetMessage().Contains("source member 'Payload." + path + "'", StringComparison.Ordinal));
        Assert.DoesNotContain("public bool TryGet(in global::AbilityKit.Demo.Moba.Payload", Run(new MobaPayloadFieldIdsGenerator(), source).GeneratedText, StringComparison.Ordinal);
    }

    private static string ConditionalPayloadAccessorSource(string path) => PayloadAccessorTestSource
        .Replace("public sealed class Payload { public int Level { get; set; } public double Score { get; set; } public long Wave { get; set; } }", """
            public sealed class GateState
            {
                public bool Ready { get; set; }
                public int Number { get; set; }
                public static bool Static => true;
                public bool Method() => true;
                private bool Hidden => true;
            }
            public sealed class Payload
            {
                public GateState State { get; set; }
                public int GateReads { get; private set; }
                public int ValueReads { get; private set; }
                public GateState Gate { get { GateReads++; return State; } }
                public int Level { get { ValueReads++; return 8; } }
                public double Score { get { ValueReads++; return 3.25; } }
                public long Wave { get; set; }
            }
            public static class Probe
            {
                public static bool Check()
                {
                    var accessor = new Accessor();
                    var payload = new Payload { Wave = 12 };
                    if (!Accessor.SupportsField(1) || !Accessor.SupportsField(3) || Accessor.SupportsIntField(3)) return false;
                    if (Accessor.DeclaredPayloadFields[0].AuthoringDirectOnly || !Accessor.DeclaredPayloadFields[1].AuthoringDirectOnly) return false;
                    if (accessor.TryGet(in payload, 1, out int integer) || integer != 0 || payload.ValueReads != 0) return false;
                    payload.State = new GateState { Ready = false };
                    if (accessor.TryGet(in payload, 1, out double number) || number != 0 || payload.ValueReads != 0) return false;
                    if (accessor.TryGet(in payload, 3, out number) || number != 0 || payload.ValueReads != 0) return false;
                    if (accessor.TryGet(in payload, 3, out integer) || integer != 0 || payload.GateReads != 3) return false;
                    if (!accessor.TryGet(in payload, 4, out integer) || integer != 12 || payload.GateReads != 3) return false;
                    payload.State.Ready = true;
                    if (!MobaGeneratedPayloadAccessorManifest.TryReadInt(payload, 2, out integer, out bool handled) || !handled || integer != 8) return false;
                    if (!accessor.TryGet(in payload, 1, out number) || number != 8) return false;
                    if (!MobaGeneratedPayloadAccessorManifest.TryReadDouble(payload, 3, out number, out handled) || !handled || number != 3.25) return false;
                    if (payload.GateReads != 6 || payload.ValueReads != 3) return false;
                    payload.State.Ready = false;
                    return !MobaGeneratedPayloadAccessorManifest.TryReadDouble(payload, 3, out number, out handled) && handled && number == 0 && payload.ValueReads == 3;
                }
            }
            """, StringComparison.Ordinal)
        .Replace("FieldIdLabel = \"Level\")]", "FieldIdLabel = \"Level\", AvailableWhen = \"" + path + "\")]", StringComparison.Ordinal)
        .Replace("PayloadAccessorValueKind.DoubleOnly)]", "PayloadAccessorValueKind.DoubleOnly, AuthoringDirectOnly = true, AvailableWhen = \"" + path + "\")]", StringComparison.Ordinal);

    [Fact]
    public void PayloadAccessor_ConditionsGateBothNumericPathsWithoutReadingUnavailableValues()
    {
        var source = ConditionalPayloadAccessorSource("Gate.Ready");
        var result = Run(new MobaPayloadFieldIdsGenerator(), source);
        Assert.Contains("var availability0 = args.Gate;", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("if (availability0 is null) return false;", result.GeneratedText, StringComparison.Ordinal);
        Assert.Contains("if (!availability0.Ready) return false;", result.GeneratedText, StringComparison.Ordinal);
        var compilation = CSharpCompilation.Create("ConditionalPayloadAccessorProbe",
            new[] { CSharpSyntaxTree.ParseText(source + "\n" + result.GeneratedText, ParseOptions) }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        var assembly = System.Reflection.Assembly.Load(stream.ToArray());
        Assert.Equal(true, assembly.GetType("AbilityKit.Demo.Moba.Probe")!.GetMethod("Check")!.Invoke(null, null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Gate.Missing")]
    [InlineData("Gate.Number")]
    [InlineData("Gate.Static")]
    [InlineData("Gate.Method")]
    [InlineData("Gate.Hidden")]
    public async Task PayloadAccessor_RejectsInvalidAvailabilityPaths(string path)
    {
        var source = ConditionalPayloadAccessorSource(path);
        var compilation = CSharpCompilation.Create("InvalidConditionalPayloadAccessor", new[] { CSharpSyntaxTree.ParseText(source, ParseOptions) }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var diagnostics = await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MobaPayloadFieldIdsAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == MobaDiagnosticIds.InvalidPayloadFieldIdsDeclarationRuleId &&
            diagnostic.GetMessage().Contains("availability member 'Payload." + path + "'", StringComparison.Ordinal));
        Assert.DoesNotContain("public bool TryGet(in global::AbilityKit.Demo.Moba.Payload", Run(new MobaPayloadFieldIdsGenerator(), source).GeneratedText, StringComparison.Ordinal);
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
            diagnostics.ToArray(), generated);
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
