using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using AbilityKit.Entitas.CodeGen.Configuration;
using AbilityKit.Entitas.CodeGen.Diagnostics;
using AbilityKit.Entitas.CodeGen.Runner;
using Xunit;

namespace AbilityKit.Entitas.CodeGen.Tests;

public sealed class ManagedDataShapeTests
{
    [Theory]
    [InlineData("public int @class; public int @event; public int @normal;")]
    [InlineData("public int Value; public int value; public int Value_2; public int E; public int R;")]
    [InlineData("public int[] Items; public int ItemsCount; public int ItemsIndex; public int ItemsItem;")]
    [InlineData("public Payload Data; public int DataValue; public int DataValue_2;")]
    public void GeneratedIdentifiers_EntityAndCodecCompileTogether(string fields)
    {
        using var sandbox = new TempSandbox(config => config["scanner"] = "roslyn");
        sandbox.WriteComponent("Baseline", fields);
        const string payload = "namespace Sandbox.Components { public struct Payload { public int @event; public int Value; } }";
        sandbox.WriteFile("Payload.cs", payload);
        CodeGenRunner.Run(new RunOptions(ConfigPath: sandbox.ConfigPath, Write: true,
            OutDir: sandbox.Abs("generated"), ForceGeneratedDir: true), sandbox.Sink);
        Assert.Equal(ExitCodes.Ok, sandbox.Run(out _));
        var api = File.ReadAllText(sandbox.Abs("generated/Actor/Components/ActorBaselineComponent.cs"));
        var codec = File.ReadAllText(sandbox.Abs("generated/Actor/ActorComponentSerialization.cs"));
        var component = File.ReadAllText(sandbox.Abs("components/BaselineComponent.cs"));
        var harness = """
            namespace Entitas { public interface IComponent { } }
            public class ActorAttribute : System.Attribute { }
            public static class ActorComponentsLookup { public const int Baseline = 0; }
            public partial class ActorEntity {
                object GetComponent(int index) => null;
                bool HasComponent(int index) => false;
                object CreateComponent(int index, System.Type type) => null;
                void AddComponent(int index, object component) { }
                void ReplaceComponent(int index, object component) { }
                void RemoveComponent(int index) { }
            }
            """;
        var entity = api[..api.IndexOf("public sealed partial class ActorMatcher", StringComparison.Ordinal)];
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("IdentifierAcceptance",
            new[] { payload, component, entity, codec, harness }.Select(text => CSharpSyntaxTree.ParseText(text)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Theory]
    [InlineData("int*", "指针")]
    [InlineData("int*[]", "指针")]
    [InlineData("delegate*<int, void>", "函数指针")]
    [InlineData("System.Span<int>", "ref struct")]
    [InlineData("Buffer", "ref struct")]
    [InlineData("Hidden", "公开")]
    [InlineData("List<Hidden[]>", "公开")]
    [InlineData("Container.Inner", "公开")]
    [InlineData("Box<Hidden>.Inner", "公开")]
    public void RoslynFieldSafety_RejectsTypesUnsuitableForPublicApi(string type, string reason)
    {
        using var sandbox = new TempSandbox(config => config["scanner"] = "roslyn");
        sandbox.WriteFile("Types.cs", """
            namespace Sandbox.Components;
            public ref struct Buffer { }
            internal struct Hidden { }
            internal class Container { public struct Inner { } }
            public class Box<T> { public struct Inner { } }
            """);
        sandbox.WriteFile("BaselineComponent.cs", $$"""
            using Entitas;
            using System.Collections.Generic;
            namespace Sandbox.Components;
            [Actor] public sealed unsafe class BaselineComponent : IComponent
            {
                public {{type}} Payload;
            }
            """);
        Assert.Equal(ExitCodes.SourceValidation, sandbox.Run(out var sink));
        Assert.Contains(sink.Lines, line => line.Contains("BaselineComponent.cs:6") && line.Contains("Payload") &&
            line.Contains(type) && line.Contains(reason));
    }

    [Fact]
    public void RoslynFieldSafety_AcceptsPublicNestedTypesAndNativeHandles()
    {
        using var sandbox = new TempSandbox(config => config["scanner"] = "roslyn");
        sandbox.WriteFile("Types.cs", "namespace Sandbox.Components; public class Box<T> { public struct Inner { } }");
        sandbox.WriteComponent("Baseline", "public Box<int>.Inner[] Items; public System.IntPtr Handle;");
        var result = new Scanning.RoslynComponentScanner().Scan(new[] { sandbox.Abs("components") });
        Assert.Equal(new[] { "Items", "Handle" }, Assert.Single(result).Fields.Select(field => field.Name));
    }

    [Theory]
    [InlineData("Missing", "无法解析")]
    [InlineData("Missing[]", "无法解析")]
    [InlineData("Dictionary<int, List<Missing[]>>", "无法解析")]
    [InlineData("Outer<Missing>.Inner", "无法解析")]
    [InlineData("Clash", "歧义")]
    [InlineData("List<Clash[]>", "歧义")]
    public void RoslynFieldBinding_RejectsInvalidTypesBeforeGeneration(string type, string reason)
    {
        using var sandbox = new TempSandbox(config => config["scanner"] = "roslyn");
        sandbox.WriteFile("Types.cs", """
            namespace First { public struct Clash { } }
            namespace Second { public struct Clash { } }
            namespace Sandbox.Components { public class Outer<T> { public struct Inner { } } }
            """);
        sandbox.WriteFile("BaselineComponent.cs", $$"""
            using Entitas;
            using System.Collections.Generic;
            using First;
            using Second;
            namespace Sandbox.Components;
            [Actor] public sealed class BaselineComponent : IComponent
            {
                public {{type}} Payload;
            }
            """);
        Assert.Equal(ExitCodes.SourceValidation, sandbox.Run(out var sink));
        Assert.Contains(sink.Lines, line => line.Contains("BaselineComponent.cs:8") && line.Contains("Payload") &&
            line.Contains(type) && line.Contains(reason));
    }

    [Fact]
    public void RoslynFieldBinding_AliasDisambiguatesAndUnrelatedErrorsAreIgnored()
    {
        using var sandbox = new TempSandbox(config => config["scanner"] = "roslyn");
        sandbox.WriteFile("Types.cs", """
            namespace First { public struct Clash { } }
            namespace Second { public struct Clash { } }
            namespace Other { public class Unused { public Missing Unknown; } }
            """);
        sandbox.WriteFile("BaselineComponent.cs", """
            using Entitas;
            using First;
            using Second;
            using Selected = Second.Clash;
            namespace Sandbox.Components;
            [Actor] public sealed class BaselineComponent : IComponent
            {
                public System.Collections.Generic.List<Selected[]> Payload;
            }
            """);
        var components = new Scanning.RoslynComponentScanner().Scan(new[] { sandbox.Abs("components") });
        Assert.Equal("System.Collections.Generic.List<Second.Clash[]>", Assert.Single(Assert.Single(components).Fields).TypeText);
    }

    [Theory]
    [InlineData("[Actor] public sealed class ExtraComponent<T> : Marker { public T Value; }", "泛型")]
    [InlineData("public class Outer { [Actor] public sealed class ExtraComponent : Marker { public int Value; } }", "嵌套")]
    [InlineData("[Actor] public sealed partial class ExtraComponent : Marker { public int Value; }", "partial")]
    public void RoslynComponentShape_RejectsUnsupportedDirectComponents(string declaration, string reason)
    {
        using var sandbox = new TempSandbox(config => config["scanner"] = "roslyn");
        sandbox.WriteFile("Extra.cs", "using Marker = global::Entitas.IComponent;\nnamespace Sandbox.Components;\n" + declaration);
        Assert.Equal(ExitCodes.SourceValidation, sandbox.Run(out var sink));
        Assert.Contains(sink.Lines, line => line.Contains("Extra.cs:3") && line.Contains("ExtraComponent") && line.Contains(reason));
    }

    [Theory]
    [InlineData("Additional.cs")]
    [InlineData("ZAdditional.cs")]
    public void RoslynComponentShape_DoesNotDropFieldsFromAnotherPart(string file)
    {
        using var sandbox = new TempSandbox(config => config["scanner"] = "roslyn");
        sandbox.WriteFile("BaselineComponent.cs", """
            using Entitas;
            namespace Sandbox.Components;
            [Actor]
            public sealed partial class BaselineComponent : IComponent { public int Value; }
            """);
        sandbox.WriteFile(file, "namespace Sandbox.Components; public partial class BaselineComponent { public int Extra; }");
        Assert.Equal(ExitCodes.SourceValidation, sandbox.Run(out var sink));
        Assert.Contains(sink.Lines, line => line.Contains("BaselineComponent.cs:4") && line.Contains("partial"));
    }

    [Fact]
    public void RoslynComponentShape_IgnoresUnrelatedDeclarations()
    {
        using var sandbox = new TempSandbox(config => config["scanner"] = "roslyn");
        sandbox.WriteFile("Other.cs", """
            namespace Other;
            public interface IComponent { }
            public partial class OtherComponent<T> : IComponent { }
            public class Outer { public class NestedComponent : IComponent { } }
            public interface IIndirect : Entitas.IComponent { }
            public partial class IndirectComponent<T> : IIndirect { }
            """);
        Assert.Equal(ExitCodes.Ok, sandbox.Run(out _));
    }

    [Theory]
    [InlineData("using Other;", "IComponent")]
    [InlineData("using Entitas; using IComponent = Other.IComponent;", "IComponent")]
    [InlineData("using Entitas = Other;", "Entitas.IComponent")]
    [InlineData("using Entitas;", "Other.IComponent")]
    [InlineData("using Other; namespace Other { public interface IComponent { } }", "IComponent")]
    public void RoslynDoesNotClaimUnrelatedInterfaces(string imports, string baseType)
    {
        using var sandbox = new TempSandbox(config => config["scanner"] = "roslyn");
        sandbox.WriteFile("Unrelated.cs", $$"""
            {{imports}}
            namespace Sandbox.Components
            {
                public sealed class Unrelated : {{baseType}} { public int Value; }
            }
            """);
        Assert.Equal(ExitCodes.Ok, sandbox.Run(out _));
    }

    [Theory]
    [InlineData("global using Entitas;", "")]
    [InlineData("", "using global::Entitas;")]
    [InlineData("", "using IComponent = Entitas.IComponent;")]
    [InlineData("", "using ComponentMarker = global::Entitas.IComponent;", "ComponentMarker")]
    public void RoslynRecognizesScopedEntitasImports(string globalImport, string localImport, string baseType = "IComponent")
    {
        using var sandbox = new TempSandbox(config => config["scanner"] = "roslyn");
        sandbox.WriteFile("Imports.cs", globalImport);
        sandbox.WriteFile("BaselineComponent.cs", $$"""
            namespace Sandbox.Components
            {
                {{localImport}}
                [Actor] public sealed class BaselineComponent : {{baseType}} { public int Value; }
            }
            """);
        Assert.Equal(ExitCodes.Ok, sandbox.Run(out _));
    }

    [Theory]
    [InlineData("IExtra, IComponent")]
    [InlineData("\n        IComponent")]
    [InlineData("Entitas.IComponent")]
    [InlineData("global::Entitas.IComponent")]
    public void RoslynDiscoversDirectComponentDeclarations(string bases)
    {
        using var sandbox = new TempSandbox(config => config["scanner"] = "roslyn");
        sandbox.WriteFile("BaselineComponent.cs", $$"""
            using Entitas;
            namespace Sandbox.Components
            {
                public interface IExtra { }
                [Actor]
                public sealed class BaselineComponent : {{bases}}
                {
                    public int Value;
                }
            }
            """);
        Assert.Equal(ExitCodes.Ok, sandbox.Run(out _));
    }

    [Theory]
    [InlineData("public int Count { get; set; }")]
    [InlineData("public void Tick() { }")]
    [InlineData("public BaselineComponent() { }")]
    [InlineData("public event System.Action Changed;")]
    public void RoslynRejectsMembersThatWouldBeSilentlySkipped(string member)
    {
        using var sandbox = new TempSandbox(config => config["scanner"] = "roslyn");
        sandbox.WriteComponent("Baseline", "public int Value;\n        " + member);
        Assert.Equal(ExitCodes.SourceValidation, sandbox.Run(out var sink));
        Assert.Contains(sink.Lines, line => line.Contains("BaselineComponent.cs:8"));
    }

    [Theory]
    [InlineData("regex", "public static int Value;")]
    [InlineData("roslyn", "public static int Value;")]
    [InlineData("regex", "public const int Value = 1;")]
    [InlineData("roslyn", "public const int Value = 1;")]
    [InlineData("regex", "public readonly int Value;")]
    [InlineData("roslyn", "public readonly int Value;")]
    public void ComponentFields_MustBeWritableEvenWithoutSerialization(string scanner, string declaration)
    {
        using var sandbox = new TempSandbox(config =>
        {
            config["scanner"] = scanner;
            config["serialization"] = new Dictionary<string, object> { ["mode"] = "off" };
        });
        sandbox.WriteComponent("Baseline", declaration);
        Assert.Equal(ExitCodes.SourceValidation, sandbox.Run(out var sink));
        Assert.Contains(sink.Lines, line => line.Contains("BaselineComponent.cs:7"));
    }

    [Theory]
    [InlineData("regex", "int[][]")]
    [InlineData("roslyn", "int[][]")]
    [InlineData("regex", "int[,]")]
    [InlineData("roslyn", "int[,]")]
    public void NestedArrays_UnsupportedShapesFailWhenSerializationIsSelected(string scanner, string type)
    {
        using var sandbox = Create(scanner, "public sealed class Data\n{\npublic " + type + " Items;\n}");
        Assert.Equal(ExitCodes.SourceValidation, sandbox.Run(out var sink));
        var reason = scanner == "regex" && type == "int[,]" ? "类型解析失败" : "不可序列化字段";
        Assert.Contains(sink.Lines, line => line.Contains(reason));
    }

    public static IEnumerable<object[]> UnsupportedShapes()
    {
        var declarations = new[]
        {
            "public class Data\n{\npublic int Value;\n}",
            "public sealed class Data\n{\nprivate int Hidden;\npublic int Value;\n}",
            "public sealed class Data\n{\npublic int Value;\npublic void Tick() {}\n}",
            "public sealed class Data\n{\npublic int Value;\npublic Data() {}\n}",
            "public sealed class Data : object\n{\npublic int Value;\n}",
            "public sealed partial class Data\n{\npublic int Value;\n}",
            "public sealed class Data\n{\npublic Data Next;\n}",
            "public sealed class Data\n{\npublic Dictionary<string, int> Map;\n}",
            "public sealed class Data\n{\npublic Dictionary<long, int> Map;\n}",
            "public sealed class Data\n{\npublic Dictionary<int, object> Map;\n}",
            "public sealed class Data\n{\npublic int Value = 10;\n}",
            "public sealed class Data\n{\npublic int Left, Right;\n}",
            "public sealed class Data\n{\npublic int Value { get; set; }\n}",
            "public sealed class Data\n{\npublic readonly int Value;\n}",
        };
        foreach (var scanner in new[] { "regex", "roslyn" })
            foreach (var declaration in declarations) yield return new object[] { scanner, declaration };
    }

    [Theory]
    [MemberData(nameof(UnsupportedShapes))]
    public void Hidden_behavior_unsupported_keys_and_cycles_fail_closed(string scanner, string declaration)
    {
        using var sandbox = Create(scanner, declaration);
        var exit = sandbox.Run(out var sink);
        Assert.Equal(ExitCodes.SourceValidation, exit);
        Assert.Contains(sink.Lines, line => line.Contains("不可序列化字段"));
    }

    [Theory]
    [InlineData("regex")]
    [InlineData("roslyn")]
    public void Explicit_pure_data_dictionary_and_nullable_array_generate_in_both_scanners(string scanner)
    {
        using var sandbox = Create(scanner, """
            public enum Key { None, First = -2, Alias = First, Second = 7 }
            public sealed class Item
            {
                public long Raw;
            }
            public sealed class Data
            {
                public Dictionary<Key, Item> Map;
                public Item[] Items;
                public Dictionary<int, int> Counts;
            }
            """);
        CodeGenRunner.Run(new RunOptions(ConfigPath: sandbox.ConfigPath, Write: true,
            OutDir: sandbox.Abs("generated"), ForceGeneratedDir: true), sandbox.Sink);
        Assert.Equal(ExitCodes.Ok, sandbox.Run(out _));
        var generated = File.ReadAllText(sandbox.Abs("generated/Actor/ActorComponentSerialization.cs"));
        Assert.Contains("System.Array.Sort(keysValueMap, 0, countValueMap);", generated);
        Assert.Contains("ArrayPool<int>.Shared.Return(keysValueMap);", generated);
        Assert.DoesNotContain("Enum.IsDefined(", generated);
        Assert.Contains("Duplicate dictionary key.", generated);
        Assert.Contains("Unknown enum value.", generated);
        Assert.Contains("ReadPresence(r) ? new Sandbox.Components.Item() : null", generated);
        CompileAndExercise(sandbox, generated);
    }

    private static void CompileAndExercise(TempSandbox sandbox, string generated)
    {
        var declarations = File.ReadAllText(sandbox.Abs("components/DataComponent.cs"))
            .Replace("using Entitas;", "").Replace("[Actor]", "").Replace("[EntitasBlob]", "")
            .Replace(" : IComponent", "");
        const string harness = """
            using System;
            using System.IO;
            using System.Collections.Generic;
            using Sandbox.Components;
            public sealed class BaselineComponent { public int Value; }
            public sealed class ActorEntity
            {
                public bool hasBaseline, hasData;
                public BaselineComponent baseline = new BaselineComponent();
                public DataComponent data = new DataComponent();
                public void ReplaceBaseline(int value) { hasBaseline = true; baseline.Value = value; }
                public void RemoveBaseline() { hasBaseline = false; }
                public void ReplaceData(Data value) { hasData = true; data.Value = value; }
                public void RemoveData() { hasData = false; }
            }
            public static class CodecAcceptance
            {
                private static byte[] Write(ActorEntity entity)
                {
                    using var stream = new MemoryStream();
                    using var writer = new BinaryWriter(stream);
                    ActorComponentSerialization.Write(entity, writer);
                    return stream.ToArray();
                }
                public static void Run()
                {
                    var source = new ActorEntity();
                    source.ReplaceData(new Data {
                        Map = new Dictionary<Key, Item> { [Key.Second] = null, [Key.First] = new Item { Raw = long.MinValue } },
                        Items = new Item[] { null, new Item { Raw = 0 }, new Item { Raw = long.MaxValue } },
                        Counts = new Dictionary<int, int> { [int.MaxValue] = 0, [int.MinValue] = -1 }
                    });
                    var bytes = Write(source);
                    if (BitConverter.ToInt32(bytes, 7) != (int)Key.Alias) throw new Exception("Signed key order");
                    source.data.Value.Map[(Key)3] = null;
                    try { Write(source); throw new Exception("Invalid enum written"); } catch (InvalidDataException) { }
                    source.data.Value.Map.Remove((Key)3);
                    var invalid = (byte[])bytes.Clone();
                    invalid[7] = 3;
                    try
                    {
                        using var malformed = new BinaryReader(new MemoryStream(invalid));
                        ActorComponentSerialization.Restore(new ActorEntity(), malformed);
                        throw new Exception("Invalid enum read");
                    }
                    catch (InvalidDataException) { }
                    var keys = new HashSet<int>();
                    void Inspect(byte[] input)
                    {
                        using var reader = new BinaryReader(new MemoryStream(input));
                        var temporary = new ActorEntity();
                        ActorComponentSerialization.RestoreForInspection(temporary, reader, typeof(DataComponent), keys);
                        if (temporary.hasData || reader.BaseStream.Position != input.Length)
                            throw new Exception("Inspection materialized data or consumed the wrong length");
                    }
                    try { Inspect(invalid); throw new Exception("Invalid enum accepted"); } catch (InvalidDataException) { }
                    var tooMany = (byte[])bytes.Clone();
                    BitConverter.GetBytes(4).CopyTo(tooMany, 3);
                    try { Inspect(tooMany); throw new Exception("Enum alias inflated inspection capacity"); }
                    catch (InvalidDataException error) when (error.Message == "Too many distinct enum keys.") { }
                    using (var oversized = new BinaryReader(new MemoryStream(tooMany)))
                    {
                        try { ActorComponentSerialization.Restore(new ActorEntity(), oversized); throw new Exception("Enum alias inflated restore capacity"); }
                        catch (InvalidDataException error) when (error.Message == "Too many distinct enum keys.") { }
                    }
                    var duplicate = (byte[])bytes.Clone();
                    Array.Copy(bytes, bytes.Length - 16, duplicate, bytes.Length - 8, sizeof(int));
                    try { Inspect(duplicate); throw new Exception("Duplicate key accepted"); } catch (InvalidDataException) { }
                    try { Inspect(bytes[..^1]); throw new Exception("Truncation accepted"); } catch (EndOfStreamException) { }
                    Inspect(bytes);
                    Inspect(bytes);
                    source.data.Value.Counts = new Dictionary<int, int> { [int.MinValue] = -1, [int.MaxValue] = 0 };
                    if (!System.Linq.Enumerable.SequenceEqual(bytes, Write(source))) throw new Exception("Noncanonical dictionary");
                    var target = new ActorEntity();
                    using (var reader = new BinaryReader(new MemoryStream(bytes))) ActorComponentSerialization.Restore(target, reader);
                    var value = target.data.Value;
                    if (!target.hasData || value.Map[Key.Second] != null || value.Map[Key.First].Raw != long.MinValue ||
                        value.Items.Length != 3 || value.Items[0] != null || value.Items[1].Raw != 0 || value.Items[2].Raw != long.MaxValue ||
                        value.Counts[int.MinValue] != -1 || value.Counts[int.MaxValue] != 0 ||
                        ReferenceEquals(source.data.Value.Items, value.Items) || ReferenceEquals(source.data.Value.Map, value.Map))
                        throw new Exception("Incorrect deep restoration");
                    source.data.Value.Items = null;
                    var nullBytes = Write(source);
                    source.data.Value.Items = Array.Empty<Item>();
                    if (System.Linq.Enumerable.SequenceEqual(nullBytes, Write(source))) throw new Exception("Null/empty conflated");
                    source.data.Value.Counts = new Dictionary<int, int>(new CustomComparer());
                    try { Write(source); } catch (InvalidDataException) { return; }
                    throw new Exception("Custom comparer accepted");
                }
                private sealed class CustomComparer : IEqualityComparer<int>
                {
                    public bool Equals(int x, int y) => x == y;
                    public int GetHashCode(int value) => value;
                }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("ManagedCodec_" + Guid.NewGuid().ToString("N"),
            new[] { CSharpSyntaxTree.ParseText(declarations), CSharpSyntaxTree.ParseText(generated), CSharpSyntaxTree.ParseText(harness) },
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var assembly = new MemoryStream();
        var emitted = compilation.Emit(assembly);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        System.Reflection.Assembly.Load(assembly.ToArray()).GetType("CodecAcceptance")!.GetMethod("Run")!.Invoke(null, null);
    }

    [Theory]
    [InlineData("regex")]
    [InlineData("roslyn")]
    public void Dictionary_without_explicit_managed_marker_is_rejected(string scanner)
    {
        using var sandbox = Create(scanner,
            "public sealed class Data\n{\npublic Dictionary<int, int> Map;\n}", managed: false);
        Assert.Equal(ExitCodes.SourceValidation, sandbox.Run(out var sink));
        Assert.Contains(sink.Lines, line => line.Contains("EntitasBlob"));
    }

    [Theory]
    [InlineData("", "Markers.EntitasBlob", true)]
    [InlineData("", "global::Markers.EntitasBlobAttribute", true)]
    [InlineData("using Managed = Markers.EntitasBlobAttribute;", "Managed", true)]
    [InlineData("global using Managed = Markers.EntitasBlobAttribute;", "Managed", true)]
    [InlineData("using EntitasBlob = Markers.OtherAttribute;", "EntitasBlob", false)]
    [InlineData("using EntitasBlobAttribute = Markers.OtherAttribute;", "EntitasBlobAttribute", false)]
    public void RoslynBlobMarker_UsesBoundAttributeType(string import, string marker, bool managed)
    {
        using var sandbox = Create("roslyn", "public sealed class Data { public Dictionary<int, int> Map; }");
        sandbox.WriteFile("Markers.cs", """
            namespace Markers;
            public sealed class EntitasBlobAttribute : System.Attribute { }
            public sealed class OtherAttribute : System.Attribute { }
            """);
        var source = File.ReadAllText(sandbox.Abs("components/DataComponent.cs"));
        File.WriteAllText(sandbox.Abs("components/DataComponent.cs"), import + "\n" + source.Replace("[EntitasBlob]", $"[{marker}]"));
        var components = new Scanning.RoslynComponentScanner().Scan(new[] { sandbox.Abs("components") });
        var data = Assert.Single(components, component => component.ComponentName == "Data");
        Assert.Equal(managed, data.Attributes.Contains("EntitasBlob"));
        Assert.Contains("Actor", data.Attributes);
        if (managed)
        {
            CodeGenRunner.Run(new RunOptions(ConfigPath: sandbox.ConfigPath, Write: true,
                OutDir: sandbox.Abs("generated"), ForceGeneratedDir: true), sandbox.Sink);
            Assert.Equal(ExitCodes.Ok, sandbox.Run(out _));
            Assert.Contains("System.Array.Sort(keysValueMap, 0, countValueMap);", File.ReadAllText(sandbox.Abs("generated/Actor/ActorComponentSerialization.cs")));
        }
        else
        {
            Assert.Equal(ExitCodes.SourceValidation, sandbox.Run(out var sink));
            Assert.Contains(sink.Lines, line => line.Contains("EntitasBlob"));
        }
    }

    private static TempSandbox Create(string scanner, string declaration, bool managed = true)
    {
        var sandbox = new TempSandbox(config =>
        {
            config["scanner"] = scanner;
            config["typeIndex"] = new Dictionary<string, object> { ["roots"] = new[] { "components" } };
        });
        sandbox.WriteFile("DataComponent.cs", "using Entitas;\nusing System.Collections.Generic;\nnamespace Sandbox.Components\n{\n" +
            declaration + "\n[Actor]\n" + (managed ? "[EntitasBlob]\n" : "") +
            "public sealed class DataComponent : IComponent\n{\npublic Data Value;\n}\n}");
        var pin = JsonSerializer.Deserialize<PinFile>(File.ReadAllText(sandbox.PinPath), TempSandbox.Json)!;
        pin.Contexts["Actor"].Components.Add(new PinFile.PinComponent { Name = "Data", Serialize = true });
        File.WriteAllText(sandbox.PinPath, JsonSerializer.Serialize(pin, TempSandbox.Json));
        return sandbox;
    }
}
