using System.Collections;
using System.Globalization;
using System.Reflection;
using AbilityKit.Ability.Config;
using AbilityKit.Demo.Moba.Config.BattleDemo;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Share.Config;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

[Collection("Moba trigger loading settings")]
public sealed class MobaStateSyncConfigValueTemplateTests(Xunit.Abstractions.ITestOutputHelper output)
{
    public static IEnumerable<object[]> Shapes() => LocalCandidateConfigValueSchema.Pins.Keys
        .Where(type => !type.IsAbstract).Select(type => new object[] { type });

    [Theory]
    [MemberData(nameof(Shapes))]
    public void Every_approved_shape_preserves_nondefault_values_and_independent_nested_graphs(Type type)
    {
        Assert.Equal(LocalCandidateConfigValueSchema.Pins[type], LocalCandidateConfigValueCodec.ShapeIdentity(type));
        var source = Array.CreateInstance(type, 2);
        var row = Sample(type, 0);
        source.SetValue(row, 0);
        source.SetValue(row, 1);
        var codec = new LocalCandidateConfigValueCodec(_ => true);
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Success,
            codec.Freeze(source, type, LocalCandidateConfigValueCodec.MaxNodes, out var template));
        var frozen = JsonConvert.SerializeObject(source);
        var first = template.Materialize(type);
        var second = template.Materialize(type);
        Assert.Same(first.GetValue(0), first.GetValue(1));
        Assert.Same(second.GetValue(0), second.GetValue(1));
        Assert.Equal(frozen, JsonConvert.SerializeObject(first));
        Independent(source, first, second, new HashSet<object>(ReferenceEqualityComparer.Instance));
        var field = type.GetFields().FirstOrDefault(f => f.FieldType == typeof(int));
        if (field != null) field.SetValue(first.GetValue(0), -987654);
        source.SetValue(null, 0);
        Assert.Equal(frozen, JsonConvert.SerializeObject(template.Materialize(type)));
        Assert.Equal(frozen, JsonConvert.SerializeObject(second));
    }

    [Fact]
    public void Version_reuses_only_cleared_scratch_across_independent_candidate_loads()
    {
        var assets = new Resources();
        using var holder = new LocalCandidateConfigDescriptionReuse();
        var first = Read(holder, assets);
        var version = typeof(LocalCandidateConfigDescriptionReuse).GetField("_version", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(holder)!;
        var copies = version.GetType().GetField("_copies", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var visiting = version.GetType().GetField("_visiting", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var buffer = Assert.IsType<object[]>(copies.GetValue(version));
        var marks = Assert.IsType<bool[]>(visiting.GetValue(version));
        Assert.NotEmpty(buffer);
        var bytes = holder.RetainedPayloadBytes;
        var second = Read(holder, assets);
        Assert.Equal(first.Count, holder.ValueHits);
        Assert.Equal(bytes, holder.RetainedPayloadBytes);
        Assert.Same(buffer, copies.GetValue(version));
        Assert.Same(marks, visiting.GetValue(version));
        Assert.All(buffer, value => Assert.Null(value));
        Assert.DoesNotContain(true, marks);
        Assert.NotSame(first[typeof(BuffDTO)], second[typeof(BuffDTO)]);
    }

    [Fact]
    public void Array_writes_preserve_aliases_nulls_and_isolation_for_fast_and_fallback_elements()
    {
        var codec = new LocalCandidateConfigValueCodec(_ => true);
        Check(new[] { int.MinValue, 0, int.MaxValue });
        Check(new string?[] { "first", null, "last" });
        Check(new[] { 1.25m, decimal.MinValue });
        Check(new[] { DayOfWeek.Friday, DayOfWeek.Sunday });

        void Check<T>(T[] values)
        {
            var rows = new[] { values, null, values };
            Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Success,
                codec.Freeze(rows, typeof(T[]), 100, out var template));
            var first = (T[][])template.Materialize(typeof(T[]));
            Assert.Same(first[0], first[2]);
            Assert.Null(first[1]);
            Assert.NotSame(values, first[0]);
            Assert.Equal(values, first[0]);
            first[0][0] = default!;
            var second = (T[][])template.Materialize(typeof(T[]));
            Assert.NotSame(first[0], second[0]);
            Assert.Equal(values, second[0]);
        }
    }

    [Fact]
    public void Typed_integer_writes_reject_null_and_invalid_indices_before_unboxing()
    {
        var codec = new LocalCandidateConfigValueCodec(_ => true);
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Success,
            codec.Freeze(new[] { 11, 22 }, typeof(int), 100, out var template));
        var nodes = (Array)template.GetType().GetField("_nodes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(template)!;
        var root = nodes.GetValue(0)!;
        var children = (int[])root.GetType().GetField("Children", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(root)!;
        var original = children[1];
        foreach (var invalid in new[] { -1, 0, nodes.Length })
        {
            children[1] = invalid;
            Assert.Throws<LocalCandidateConfigValueCodec.IntegrityException>(() => template.Materialize(typeof(int)));
        }
        children[1] = original;
        Assert.Equal(new[] { 11, 22 }, (int[])template.Materialize(typeof(int)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reused_field_writer_checks_nested_child_types_and_does_not_retain_partial_rows(bool compile)
    {
        var codec = new LocalCandidateConfigValueCodec(_ => true, compile);
        var rows = new[] { new CharacterDTO { Name = "candidate", SkillIds = new[] { 11, 22 } } };
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Success,
            codec.Freeze(rows, typeof(CharacterDTO), 1000, out var template));
        var nodes = (Array)template.GetType().GetField("_nodes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(template)!;
        var row = nodes.GetValue(1)!;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var shape = row.GetType().GetField("Shape", flags)!.GetValue(row)!;
        var fields = (FieldInfo[])shape.GetType().GetField("Fields", flags)!.GetValue(shape)!;
        var children = (int[])row.GetType().GetField("Children", flags)!.GetValue(row)!;
        var skills = Array.FindIndex(fields, field => field.Name == nameof(CharacterDTO.SkillIds));
        var original = children[skills];
        var first = (CharacterDTO[])template.Materialize(typeof(CharacterDTO));
        first[0].SkillIds[0] = -1;
        children[skills] = children[Array.FindIndex(fields, field => field.Name == nameof(CharacterDTO.Name))];
        Assert.Throws<LocalCandidateConfigValueCodec.IntegrityException>(() => template.Materialize(typeof(CharacterDTO)));
        children[skills] = original;
        var second = (CharacterDTO[])template.Materialize(typeof(CharacterDTO));
        Assert.Equal(rows[0].SkillIds, second[0].SkillIds);
        Assert.NotSame(first[0].SkillIds, second[0].SkillIds);
    }

    [Fact]
    public void Failed_graph_read_releases_partial_copies_before_the_next_materialization()
    {
        var codec = new LocalCandidateConfigValueCodec(_ => true);
        var rows = new[] { new CharacterDTO { Name = "test", SkillIds = new[] { 1, 2 } } };
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Success,
            codec.Freeze(rows, typeof(CharacterDTO), 1000, out var template));
        var copies = new object[template.NodeCount];
        var visiting = new bool[template.NodeCount];
        var nodes = (Array)template.GetType().GetField("_nodes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(template)!;
        var root = nodes.GetValue(0)!;
        var children = (int[])root.GetType().GetField("Children", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(root)!;
        var original = children[0];
        children[0] = 0;
        Assert.Throws<LocalCandidateConfigValueCodec.IntegrityException>(() => template.Materialize(typeof(CharacterDTO), copies, visiting));
        Assert.All(copies, value => Assert.Null(value));
        Assert.DoesNotContain(true, visiting);
        children[0] = original;
        var restored = (CharacterDTO[])template.Materialize(typeof(CharacterDTO), copies, visiting);
        Assert.Equal(rows[0].SkillIds, restored[0].SkillIds);
        Assert.NotSame(rows[0].SkillIds, restored[0].SkillIds);
    }

    [Fact]
    public void Candidate_field_writers_match_reflection_across_all_production_tables()
    {
        var tables = ReadOriginal(new Resources());
        var reflected = Capture(false);
        var compiled = Capture(true);
        foreach (var type in tables.Keys)
        {
            var first = reflected[type].Materialize(type);
            var second = compiled[type].Materialize(type);
            Assert.Equal(JsonConvert.SerializeObject(first), JsonConvert.SerializeObject(second));
            Independent(tables[type], first, second, new HashSet<object>(ReferenceEqualityComparer.Instance));
        }

        var measurements = new List<(double Original, double Optimized)>();
        for (var pass = 0; pass < 16; pass++)
        {
            if (pass % 2 == 0) measurements.Add((Measure(reflected), Measure(compiled)));
            else
            {
                var optimized = Measure(compiled);
                measurements.Add((Measure(reflected), optimized));
            }
        }
        output.WriteLine($"materialization median (ms): reflection={measurements.Select(pair => pair.Original).Order().ElementAt(7):F3}, compiled={measurements.Select(pair => pair.Optimized).Order().ElementAt(7):F3}");

        Dictionary<Type, LocalCandidateConfigValueCodec.Template> Capture(bool compile)
        {
            var codec = new LocalCandidateConfigValueCodec(_ => true, compile);
            var templates = new Dictionary<Type, LocalCandidateConfigValueCodec.Template>();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            foreach (var (type, rows) in tables)
            {
                Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Success,
                    codec.Freeze(rows, type, LocalCandidateConfigValueCodec.MaxNodes, out var template));
                templates.Add(type, template);
            }
            output.WriteLine($"capture compile={compile}: {timer.Elapsed.TotalMilliseconds:F3} ms");
            return templates;
        }

        static double Measure(Dictionary<Type, LocalCandidateConfigValueCodec.Template> templates)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            foreach (var (type, template) in templates) template.Materialize(type);
            return timer.Elapsed.TotalMilliseconds;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Production_all_tables_match_original_and_every_hot_table_is_materialized(bool compileWriters)
    {
        var assets = new Resources();
        var expected = ReadOriginal(assets);
        using var holder = new LocalCandidateConfigDescriptionReuse(LocalCandidateConfigDescriptionReuse.MaxEntries,
            LocalCandidateConfigDescriptionReuse.MaxPayloadBytes, reuseParsedValues: true, compileWriters: compileWriters);
        var first = Read(holder, assets);
        Assert.Equal(0, holder.ValueHits);
        var writers = holder.CompiledWriterCount;
        Assert.Equal(compileWriters && System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled, writers > 0);
        var second = Read(holder, assets);
        Assert.Equal(writers, holder.CompiledWriterCount);
        Assert.Equal(expected.Count, holder.ValueHits);
        Assert.Equal(0, holder.UnsupportedTables);
        Assert.Equal(0, holder.LastDecodeTicks);
        Assert.InRange(holder.RetainedPayloadBytes, 1, LocalCandidateConfigDescriptionReuse.MaxPayloadBytes);
        foreach (var type in expected.Keys)
        {
            Assert.Equal(JsonConvert.SerializeObject(expected[type]), JsonConvert.SerializeObject(first[type]));
            Assert.Equal(JsonConvert.SerializeObject(expected[type]), JsonConvert.SerializeObject(second[type]));
            Independent(expected[type], first[type], second[type], new HashSet<object>(ReferenceEqualityComparer.Instance));
        }
        foreach (var array in first.Values) if (array.Length != 0) array.SetValue(null, 0);
        var third = Read(holder, assets);
        foreach (var type in expected.Keys)
            Assert.Equal(JsonConvert.SerializeObject(expected[type]), JsonConvert.SerializeObject(third[type]));
        holder.Dispose();
        Assert.Equal(0, holder.CompiledWriterCount);
    }

    [Fact]
    public void Cycles_unknown_derived_types_and_wrong_root_are_not_frozen()
    {
        var codec = new LocalCandidateConfigValueCodec(_ => true);
        var phase = new SkillPhaseDTO();
        phase.Children = new[] { phase };
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Unsupported,
            codec.Freeze(new[] { phase }, typeof(SkillPhaseDTO), 1000, out _));
        var unknown = new SkillFlowHandlerConfigDTO { PreCastHandlers = new SkillHandlerDTO[] { new UnknownHandler() } };
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Unsupported,
            codec.Freeze(new[] { unknown }, typeof(SkillFlowHandlerConfigDTO), 1000, out _));
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Unsupported,
            codec.Freeze(new[] { new CharacterDTO() }, typeof(BuffDTO), 1000, out _));
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Unsupported,
            codec.Freeze(Array.Empty<UnknownHandler>(), typeof(UnknownHandler), 1000, out _));
    }

    [Fact]
    public void Null_empty_and_shared_nested_arrays_keep_their_distinct_semantics()
    {
        var shared = new[] { 12, 45 };
        var row = new CharacterDTO { Name = null, SkillIds = shared, PassiveSkillIds = shared };
        var codec = new LocalCandidateConfigValueCodec(_ => true);
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Success,
            codec.Freeze(new[] { row, null }, typeof(CharacterDTO), 1000, out var template));
        var first = (CharacterDTO[])template.Materialize(typeof(CharacterDTO));
        var second = (CharacterDTO[])template.Materialize(typeof(CharacterDTO));
        Assert.Null(first[0].Name);
        Assert.Null(first[1]);
        Assert.Same(first[0].SkillIds, first[0].PassiveSkillIds);
        Assert.NotSame(first[0].SkillIds, second[0].SkillIds);
        first[0].SkillIds[0] = 999;
        shared[1] = 888;
        Assert.Equal(new[] { 12, 45 }, second[0].SkillIds);
        Assert.Equal(new[] { 12, 45 }, ((CharacterDTO[])template.Materialize(typeof(CharacterDTO)))[0].SkillIds);
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Success,
            codec.Freeze(Array.Empty<CharacterDTO>(), typeof(CharacterDTO), 1000, out var empty));
        Assert.Empty(empty.Materialize(typeof(CharacterDTO)));
        Assert.NotSame(empty.Materialize(typeof(CharacterDTO)), empty.Materialize(typeof(CharacterDTO)));
    }

    [Fact]
    public void All_handler_concrete_types_survive_in_one_polymorphic_graph()
    {
        var handlers = typeof(SkillHandlerDTO).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(SkillHandlerDTO)))
            .OrderBy(type => type.Name).Select(type => (SkillHandlerDTO)Sample(type, 0)!).ToArray();
        Assert.Equal(10, handlers.Length);
        var row = new SkillFlowHandlerConfigDTO { PreCastHandlers = handlers, OnFailHandlers = handlers, PostCastHandlers = Array.Empty<SkillHandlerDTO>() };
        var codec = new LocalCandidateConfigValueCodec(_ => true);
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Success,
            codec.Freeze(new[] { row }, typeof(SkillFlowHandlerConfigDTO), 10000, out var template));
        var first = (SkillFlowHandlerConfigDTO[])template.Materialize(typeof(SkillFlowHandlerConfigDTO));
        Assert.Equal(handlers.Select(h => h.GetType()), first[0].PreCastHandlers.Select(h => h.GetType()));
        Assert.Same(first[0].PreCastHandlers, first[0].OnFailHandlers);
        Assert.NotSame(handlers, first[0].PreCastHandlers);
        Assert.Equal(JsonConvert.SerializeObject(row), JsonConvert.SerializeObject(first[0]));
    }

    [Fact]
    public void Dispose_during_load_and_settings_change_inside_callback_do_not_publish()
    {
        var assets = new Resources();
        using var holder = new LocalCandidateConfigDescriptionReuse();
        holder.Load(assets, groups => { Decode(groups); holder.Dispose(); });
        Assert.False(holder.HasRetainedVersion);
        var saved = JsonConvert.DefaultSettings;
        try
        {
            JsonConvert.DefaultSettings = null;
            using var second = new LocalCandidateConfigDescriptionReuse();
            second.Load(assets, groups => { Decode(groups); JsonConvert.DefaultSettings = () => new JsonSerializerSettings(); });
            Assert.False(second.HasRetainedVersion);
        }
        finally { JsonConvert.DefaultSettings = saved; }
    }

    [Fact]
    public void Depth_node_and_metadata_limits_are_explicit_without_partial_templates()
    {
        var phase = new SkillPhaseDTO();
        for (var index = 0; index < 70; index++) phase = new SkillPhaseDTO { Children = new[] { phase } };
        var codec = new LocalCandidateConfigValueCodec(_ => true);
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Limit,
            codec.Freeze(new[] { phase }, typeof(SkillPhaseDTO), LocalCandidateConfigValueCodec.MaxNodes, out var deep));
        Assert.Null(deep);
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Limit,
            codec.Freeze(new CharacterDTO[LocalCandidateConfigValueCodec.MaxNodes], typeof(CharacterDTO), 10, out _));
        Assert.Equal(LocalCandidateConfigValueCodec.FreezeResult.Limit,
            new LocalCandidateConfigValueCodec(_ => false).Freeze(new[] { new CharacterDTO() }, typeof(CharacterDTO), 1000, out _));
    }

    [Theory]
    [InlineData(1, LocalCandidateConfigDescriptionReuse.MaxPayloadBytes)]
    [InlineData(LocalCandidateConfigDescriptionReuse.MaxEntries, 1)]
    public void Unified_capacity_keeps_original_configuration_and_does_not_retain(int entries, int bytes)
    {
        var assets = new Resources();
        using var holder = new LocalCandidateConfigDescriptionReuse(entries, bytes);
        var original = ReadOriginal(assets);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var actual = Read(holder, assets);
            Assert.False(holder.HasRetainedVersion);
            Assert.Equal(0, holder.RetainedPayloadBytes);
            foreach (var type in original.Keys)
                Assert.Equal(JsonConvert.SerializeObject(original[type]), JsonConvert.SerializeObject(actual[type]));
        }
    }

    [Fact]
    public void Changed_flow_content_invalidates_the_entire_version_and_keeps_old_world_independent()
    {
        var assets = new Resources();
        using var holder = new LocalCandidateConfigDescriptionReuse();
        var before = Read(holder, assets);
        Read(holder, assets);
        Assert.Equal(31, holder.ValueHits);
        const string path = "moba/skill_flows.json";
        Assert.True(assets.TryLoadText(path, out var text));
        var data = JArray.Parse(text);
        data[0]["Name"] = "changed local resource";
        assets.Replacements[path] = data.ToString();
        var after = Read(holder, assets);
        Assert.Equal(0, holder.ValueHits);
        Assert.NotEqual(JsonConvert.SerializeObject(before[typeof(SkillFlowDTO)]), JsonConvert.SerializeObject(after[typeof(SkillFlowDTO)]));
        Read(holder, assets);
        Assert.Equal(31, holder.ValueHits);
    }

    [Fact]
    public void Global_settings_bypass_and_retire_values_then_require_a_cold_load()
    {
        var saved = JsonConvert.DefaultSettings;
        try
        {
            JsonConvert.DefaultSettings = null;
            var assets = new Resources();
            using var holder = new LocalCandidateConfigDescriptionReuse();
            Read(holder, assets);
            Read(holder, assets);
            Assert.Equal(31, holder.ValueHits);
            JsonConvert.DefaultSettings = () => new JsonSerializerSettings { Culture = CultureInfo.InvariantCulture };
            var actual = Read(holder, assets);
            Assert.False(holder.HasRetainedVersion);
            Assert.Equal(0, holder.ValueHits);
            var expected = ReadOriginal(assets);
            foreach (var type in expected.Keys)
                Assert.Equal(JsonConvert.SerializeObject(expected[type]), JsonConvert.SerializeObject(actual[type]));
            JsonConvert.DefaultSettings = null;
            Read(holder, assets);
            Assert.Equal(0, holder.ValueHits);
            Read(holder, assets);
            Assert.Equal(31, holder.ValueHits);
        }
        finally { JsonConvert.DefaultSettings = saved; }
    }

    [Fact]
    public void Bad_template_is_evicted_and_original_decode_runs_once_without_an_extra_commit()
    {
        var assets = new Resources();
        using var holder = new LocalCandidateConfigDescriptionReuse();
        var expected = Read(holder, assets);
        var version = typeof(LocalCandidateConfigDescriptionReuse).GetField("_version", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(holder)!;
        var values = (IDictionary)version.GetType().GetProperty("Values", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(version)!;
        var template = values[typeof(BuffDTO)]!;
        template.GetType().GetField("_root", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(template, int.MaxValue);
        var actual = Read(holder, assets);
        Assert.Equal(1, holder.Fallbacks);
        Assert.Equal(30, holder.ValueHits);
        Assert.Equal(JsonConvert.SerializeObject(expected[typeof(BuffDTO)]), JsonConvert.SerializeObject(actual[typeof(BuffDTO)]));
        Read(holder, assets);
        Assert.Equal(0, holder.Fallbacks);
        Assert.Equal(30, holder.ValueHits);
        Read(holder, assets);
        Assert.Equal(31, holder.ValueHits);
    }

    [Fact]
    public void Failure_reentry_and_retirement_never_publish_a_partial_version()
    {
        var assets = new Resources();
        using var holder = new LocalCandidateConfigDescriptionReuse();
        Assert.Throws<InvalidOperationException>(() => holder.Load(assets, groups =>
        {
            Decode(groups);
            throw new InvalidOperationException("callback failure");
        }));
        Assert.False(holder.HasRetainedVersion);
        holder.Load(assets, groups =>
        {
            var reentered = Read(holder, assets);
            Assert.Equal(31, reentered.Count);
            Decode(groups);
        });
        Assert.True(holder.HasRetainedVersion);
        var profile = holder.CreateProfile(assets);
        holder.Dispose();
        var database = new MobaConfigDatabase(textAssetLoader: assets);
        profile.Load(database);
        Assert.False(holder.HasRetainedVersion);
        Assert.NotNull(database.GetCharacter(1001));
        Assert.Equal(0, holder.ValueHits);
    }

    private sealed class UnknownHandler : SkillHandlerDTO { public object? Unowned; }

    private static Dictionary<Type, Array> ReadOriginal(Resources assets) => Decode(MobaLubanConfigGroups.Create(assets,
        MobaRuntimeConfigTableRegistry.Tables.Select(table => table.FilePath).ToArray()));

    private static Dictionary<Type, Array> Read(LocalCandidateConfigDescriptionReuse holder, Resources assets)
    {
        Dictionary<Type, Array>? rows = null;
        holder.Load(assets, groups => rows = Decode(groups));
        return rows!;
    }

    private static Dictionary<Type, Array> Decode(IReadOnlyList<IConfigGroup> groups)
    {
        var result = new Dictionary<Type, Array>();
        foreach (var group in groups)
            foreach (var table in group.Tables)
            {
                Assert.True(group.Loader.TryLoad(table.FilePath, out var bytes, out var text), table.FilePath);
                result.Add(table.DtoType, bytes != null ? group.Deserializer.DeserializeFromBytes(bytes, table.DtoType)
                    : group.Deserializer.DeserializeFromText(text, table.DtoType));
            }
        return result;
    }

    private static object? Sample(Type type, int depth)
    {
        if (type == typeof(string)) return "nondefault-value";
        if (type.IsEnum) return Enum.ToObject(type, 3);
        if (type == typeof(bool)) return true;
        if (type.IsPrimitive || type == typeof(decimal)) return Convert.ChangeType(17, type, CultureInfo.InvariantCulture);
        if (type.IsAbstract) type = typeof(CustomActionDTO);
        if (type.IsArray)
        {
            var array = Array.CreateInstance(type.GetElementType()!, depth > 3 ? 0 : 2);
            for (var index = 0; index < array.Length; index++) array.SetValue(Sample(type.GetElementType()!, depth + 1), index);
            return array;
        }
        if (depth > 4) return null;
        var value = Activator.CreateInstance(type)!;
        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
            field.SetValue(value, Sample(field.FieldType, depth + 1));
        return value;
    }

    private static void Independent(object? source, object? first, object? second, HashSet<object> seen)
    {
        if (source == null) { Assert.Null(first); Assert.Null(second); return; }
        var type = source.GetType();
        if (type.IsValueType || type == typeof(string)) { Assert.Equal(source, first); Assert.Equal(source, second); return; }
        Assert.NotSame(source, first);
        Assert.NotSame(source, second);
        Assert.NotSame(first, second);
        if (!seen.Add(source)) return;
        if (source is Array array)
        {
            Assert.Equal(array.Length, ((Array)first!).Length);
            for (var index = 0; index < array.Length; index++)
                Independent(array.GetValue(index), ((Array)first!).GetValue(index), ((Array)second!).GetValue(index), seen);
        }
        else foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
            Independent(field.GetValue(source), field.GetValue(first), field.GetValue(second), seen);
    }

    private sealed class Resources : ITextAssetLoader
    {
        private readonly string _root;
        internal readonly Dictionary<string, string> Replacements = new();
        internal Resources()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !Directory.Exists(Path.Combine(root.FullName, "Unity/Packages"))) root = root.Parent;
            _root = Path.Combine(root!.FullName, "Unity/Packages/com.abilitykit.demo.moba.view.runtime/Resources");
        }
        public bool TryLoadText(string path, out string text)
        {
            if (Replacements.TryGetValue(path, out text!)) return true;
            var file = Path.Combine(_root, path);
            if (!File.Exists(file)) file += ".json";
            text = File.Exists(file) ? File.ReadAllText(file) : null!;
            return text != null;
        }
        public bool TryLoadBytes(string path, out byte[] bytes)
        {
            var file = Path.Combine(_root, path);
            if (!File.Exists(file)) file += ".bytes";
            bytes = File.Exists(file) ? File.ReadAllBytes(file) : null!;
            return bytes != null;
        }
    }
}
