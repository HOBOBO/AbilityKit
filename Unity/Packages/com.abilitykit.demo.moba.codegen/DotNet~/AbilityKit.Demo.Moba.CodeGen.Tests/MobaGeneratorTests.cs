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

    private const string PlanActionAuthoringSource = """
            using System;
            namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
            {
                public enum MobaPlanActionArgKind { Int, Float, Bool, BoolNonZero, Enum, BlackboardIntegerOutput, BlackboardNumberOutput, TargetRequest, Magnitude, String, NumericReference, Presence, ResolvedNumberPresence, ConstructorDefault, PositiveIntList, Custom, ConstantBool }
                public enum MobaPlanActionConstantPolicy { None, DomainValidated, ValidateExactAliases }
                public enum MobaPlanActionPresenceRuleKind { MutualExclusion, CoPresence, Dependency, Required, RequiredAll }
                public enum MobaPlanActionPresenceMatch { IndexedAliases, ExactAliases, OrdinalKeys }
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
        var catalog = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionPresenceCatalog.g.cs").SourceText.ToString();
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
        var presence = Assert.Single(result.GeneratedSources, item => item.HintName == "MobaGeneratedPlanActionPresenceCatalog.g.cs").SourceText.ToString();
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
