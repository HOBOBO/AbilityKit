using AbilityKit.Ability.Config;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Console.Bootstrap;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Payload;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;
using Xunit.Abstractions;

namespace AbilityKit.Demo.Moba.Tests.Triggering;

[Collection("Moba trigger loading settings")]
public sealed class MobaTriggerPlanLoadingBaselineTests(ITestOutputHelper output)
{
    private const string AggregatePath = "ability/ability_trigger_plans.json";
    private const string RuleDirectory = "ability/rules";
    private const string RulePath = RuleDirectory + "/nested/override.json";

    [Fact]
    public void Integrity_checks_both_tree_branches_and_ignores_shadowed_flat_actions()
    {
        const int triggerId = 990101;
        var eventName = GameplayTriggerEvents.Started;
        var actionId = TriggeringConstants.SpawnAreaId;
        ActionSchemaRegistry.Register<SpawnAreaArgs, IWorldResolver>(SpawnAreaSchema.Instance);
        var missingArgs = new ActionCallPlan(actionId);
        var badPayload = ActionCallPlan.WithArgs(actionId, new Dictionary<string, ActionArgValue>
        {
            ["area_id"] = ActionArgValue.Of(NumericValueRefDsl.Payload(987654321), "area_id"),
        });
        var root = new IfTriggerPlanExecutable(null, new ActionCallTriggerPlanExecutable(missingArgs),
            new SequenceTriggerPlanExecutable(new[] { new ActionCallTriggerPlanExecutable(badPayload) }));
        var plan = new TriggerPlan<object>(0, 0, triggerId, actions: new[] { default(ActionCallPlan) });
        var database = new TriggerPlanJsonDatabase();
        database.AddRecord(new TriggerPlanJsonDatabase.Record(triggerId, eventName,
            TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.Global, in plan, root));

        var payloads = new PayloadAccessorRegistry();
        payloads.RegisterIntAccessor(new GameplayLifecyclePayloadAccessor(), GameplayLifecyclePayloadAccessor.SupportsField);
        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, new MobaEventSubscriptionRegistry(), payloads, report);
        Assert.Contains(report.Entries, entry => entry.Code == "moba.trigger.plan.action_args_invalid"
            && entry.Path.EndsWith(".executionRoot.then.args"));
        Assert.Contains(report.Entries, entry => entry.Code == "moba.trigger.plan.payload_field_incompatible"
            && entry.Path.EndsWith(".executionRoot.else.children[0].args.area_id"));
        Assert.DoesNotContain(report.Entries, entry => entry.Code == "moba.trigger.plan.action_id_missing");
    }

    [Theory]
    [InlineData("execute_trigger", "trigger_id")]
    [InlineData("execute_trigger", "triggerId")]
    [InlineData("resolve_cast_area", "terminal_trigger_id")]
    [InlineData("consume_buff_qualification", "hit_trigger_id")]
    [InlineData("set_gameplay_var", "key_id")]
    [InlineData("set_gameplay_var", "keyid")]
    [InlineData("set_gameplay_var", "id")]
    [InlineData("start_cooldown", "cooldown_ms")]
    [InlineData("start_cooldown", "cooldownms")]
    [InlineData("start_cooldown", "duration_ms")]
    [InlineData("start_cooldown", "durationms")]
    public void Integrity_requires_numeric_action_arguments(string actionName, string field)
    {
        const int triggerId = 990101;
        const int stringTableId = 990201;
        const string eventName = GameplayTriggerEvents.Started;
        var actionId = TriggeringConstants.GetActionId(actionName);
        ActionSchemaRegistry.Register<ExecuteTriggerArgs, IWorldResolver>(ExecuteTriggerSchema.Instance);
        ActionSchemaRegistry.Register<ResolveCastAreaArgs, IWorldResolver>(ResolveCastAreaSchema.Instance);
        ActionSchemaRegistry.Register<ConsumeBuffQualificationArgs, IWorldResolver>(ConsumeBuffQualificationSchema.Instance);
        ActionSchemaRegistry.Register<SetGameplayVarArgs, IWorldResolver>(SetGameplayVarSchema.Instance);
        ActionSchemaRegistry.Register<StartCooldownArgs, IWorldResolver>(StartCooldownSchema.Instance);

        var actions = new[]
        {
            WithField(ActionArgValue.OfConst(triggerId, field)),
            WithField(ActionArgValue.OfConst(0, field)),
            WithField(ActionArgValue.Of(NumericValueRefDsl.Payload(GameplayTriggerEvents.FrameIndexField), field)),
            new ActionCallPlan(actionId),
            WithField(ActionArgValue.OfString("990101", field)),
            WithField(ActionArgValue.OfBool(true, field)),
            WithField(ActionArgValue.OfConst(stringTableId, field)),
        };
        var plan = new TriggerPlan<object>(0, 0, triggerId, actions: actions);
        var database = new TriggerPlanJsonDatabase();
        database.AddString(stringTableId, "990101");
        database.AddRecord(new TriggerPlanJsonDatabase.Record(triggerId, eventName,
            TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.Global, in plan));

        var payloads = new PayloadAccessorRegistry();
        payloads.RegisterIntAccessor(new GameplayLifecyclePayloadAccessor(), GameplayLifecyclePayloadAccessor.SupportsField);
        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, new MobaEventSubscriptionRegistry(), payloads, report);

        Assert.Equal(4, report.ErrorCount);
        Assert.Equal(new[] { 3, 4, 5, 6 }.Select(index => $"trigger.records[0].{triggerId}.plan.actions[{index}].args"),
            report.Entries.Where(entry => entry.Code == "moba.trigger.plan.action_args_invalid" && entry.BlocksStartup)
                .Select(entry => entry.Path));

        ActionCallPlan WithField(ActionArgValue value) =>
            ActionCallPlan.WithArgs(actionId, new Dictionary<string, ActionArgValue> { [field] = value });
    }

    [Fact]
    public void Set_gameplay_var_generated_schema_preserves_defaults()
    {
        var parsed = SetGameplayVarSchema.Instance.ParseArgs(new Dictionary<string, ActionArgValue>
        {
            ["key_id"] = ActionArgValue.OfConst(1001, "key_id"),
        }, default);

        Assert.Equal(1001, parsed.KeyId);
        Assert.Equal(0d, parsed.Value);
        Assert.Equal(0, parsed.ScopePayloadFieldId);
        Assert.Equal(1001, parsed.ResolveKey(17));
    }

    [Theory]
    [InlineData("scope_payload_field_id")]
    [InlineData("scopePayloadFieldId")]
    [InlineData("scope_field_id")]
    [InlineData("field_id")]
    public void Set_gameplay_var_generated_schema_preserves_aliases_and_float_precision(string scopeField)
    {
        const int scopePayloadFieldId = 247416154;
        const double amount = 0.123456789d;
        var parsed = SetGameplayVarSchema.Instance.ParseArgs(new Dictionary<string, ActionArgValue>
        {
            ["id"] = ActionArgValue.OfConst(1001, "id"),
            ["amount"] = ActionArgValue.OfConst(amount, "amount"),
            [scopeField] = ActionArgValue.OfConst(scopePayloadFieldId, scopeField),
        }, default);

        Assert.Equal(1001, parsed.KeyId);
        Assert.Equal((double)(float)amount, parsed.Value);
        Assert.Equal(scopePayloadFieldId, parsed.ScopePayloadFieldId);
    }

    [Fact]
    public void Area_timing_diagnostic_points_to_effective_tree_leaf()
    {
        const int triggerId = 990101;
        const int areaId = 990201;
        var action = ActionCallPlan.WithArgs(TriggeringConstants.SpawnAreaId, new Dictionary<string, ActionArgValue>
        {
            ["area_id"] = ActionArgValue.OfConst(areaId, "area_id"),
            ["duration_ms"] = ActionArgValue.OfConst(100, "duration_ms"),
        });
        var root = new SequenceTriggerPlanExecutable(new[] { new ActionCallTriggerPlanExecutable(action) });
        var plan = new TriggerPlan<object>(0, 0, triggerId, actions: new[] { action });
        var database = new TriggerPlanJsonDatabase();
        database.AddRecord(new TriggerPlanJsonDatabase.Record(triggerId, "", 0,
            TriggerPlanScope.OwnerBound, in plan, root));
        var area = new AoeMO(new AoeDTO { Id = areaId, DurationMs = 800, DelayMs = 600, OnDelayTriggerIds = new[] { 990102 } });
        var report = new MobaRuntimeValidationReport();
        MobaBattleConfigReferenceValidator.ValidateSpawnAreaEffectiveTimings(database, id => id == areaId ? area : null, report);

        var error = Assert.Single(report.Entries);
        Assert.Equal("moba.trigger.plan.spawn_area_effective_duration_before_delay", error.Code);
        Assert.Equal($"trigger.{triggerId}.plan.executionRoot.children[0].args.duration_ms", error.Path);
    }

    [Fact]
    public void Candidate_documents_keep_factory_equivalence_and_invalidate_resource_directory_and_session_changes()
    {
        using var input = new FixtureDirectory();
        using var documents = new LocalCandidateTriggerDocumentReuse();
        input.Write(AggregatePath, Plan(1));
        input.Write(RulePath, Plan(7));
        var loader = new ResourceTreeInput(input.Root);
        Check(0);
        Check(1);
        input.Write(RulePath, Plan(8)); Check(0); Check(1);
        input.Write(RuleDirectory + "/new.json", Plan(9)); Check(0); Check(1);
        File.Delete(Path.Combine(input.Root, RulePath)); Check(0); Check(1);
        input.Write(AggregatePath, "{invalid");
        Assert.Throws<InvalidOperationException>(() => LoadMobaFactory(loader, documents));
        Assert.False(documents.HasRetainedVersion);
        input.Write(AggregatePath, Plan(2)); Check(0); Check(1);
        File.Delete(Path.Combine(input.Root, AggregatePath));
        Assert.Throws<InvalidOperationException>(() => LoadMobaFactory(loader, documents));
        Assert.False(documents.HasRetainedVersion);
        input.Write(AggregatePath, Plan(3)); Check(0);
        documents.Dispose();
        Assert.False(documents.HasRetainedVersion);
        Check(0);

        void Check(int hits)
        {
            var expected = LoadMobaFactory(loader);
            var actual = LoadMobaFactory(loader, documents);
            Assert.Equal(expected.ContentRevision, actual.ContentRevision);
            Assert.Equal(expected.Records.Select(Describe), actual.Records.Select(Describe));
            Assert.Equal(hits, documents.Hits);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Candidate_documents_preserve_default_directory_pattern_and_source_order(string? pattern)
    {
        using var input = new FixtureDirectory();
        using var documents = new LocalCandidateTriggerDocumentReuse();
        input.Write(AggregatePath, Plan(1));
        input.Write(RulePath, Plan(7));
        var source = new BaselineFileSystem(new ResourceTreeInput(input.Root));
        var file = TriggerPlanLoadEntry.File("aggregate", AggregatePath);
        var directory = TriggerPlanLoadEntry.Directory("rules", RuleDirectory, pattern!);
        var forward = new MobaTriggerPlanLoadProfile(new[] { file, directory }, true);
        var reverse = new MobaTriggerPlanLoadProfile(new[] { directory, file }, true);
        Check(forward, 0, 7); Check(forward, 1, 7);
        Check(reverse, 0, 1); Check(reverse, 1, 1);

        void Check(MobaTriggerPlanLoadProfile profile, int hits, int priority)
        {
            var expected = MobaTriggerPlanLoader.Load(source, profile, null);
            var actual = documents.Load(source, profile, null);
            Assert.Equal(expected.ContentRevision, actual.ContentRevision);
            Assert.Equal(expected.Records.Select(Describe), actual.Records.Select(Describe));
            Assert.True(actual.TryGetRecordByTriggerId(101, out var record));
            Assert.Equal(priority, record.Plan.Priority);
            Assert.Equal(hits, documents.Hits);
        }
    }

    private sealed class BaselineFileSystem(ResourceTreeInput input) : IFileSystemTextLoader
    {
        public bool TryLoad(string id, out string text) => input.TryLoadText(id, out text);
        public IEnumerable<string> GetFiles(string directory, string pattern) => input.GetTextAssetPaths(directory, pattern);
    }

    [Fact]
    public void Candidate_documents_drop_retained_version_for_custom_json_settings()
    {
        using var input = new FixtureDirectory();
        using var documents = new LocalCandidateTriggerDocumentReuse();
        input.Write(AggregatePath, Plan(1));
        var loader = new ResourceTreeInput(input.Root);
        LoadMobaFactory(loader, documents);
        LoadMobaFactory(loader, documents);
        Assert.Equal(1, documents.Hits);
        var original = JsonConvert.DefaultSettings;
        try
        {
            JsonConvert.DefaultSettings = () => new JsonSerializerSettings();
            var expected = LoadMobaFactory(loader);
            var actual = LoadMobaFactory(loader, documents);
            Assert.Equal(expected.ContentRevision, actual.ContentRevision);
            Assert.Equal(expected.Records.Select(Describe), actual.Records.Select(Describe));
            Assert.False(documents.HasRetainedVersion);
            Assert.Equal(0, documents.Hits);
        }
        finally { JsonConvert.DefaultSettings = original; }
        LoadMobaFactory(loader, documents);
        Assert.Equal(0, documents.Hits);
        LoadMobaFactory(loader, documents);
        Assert.Equal(1, documents.Hits);
    }

    [Theory]
    [InlineData(1, 8388608)]
    [InlineData(256, 1)]
    public void Candidate_documents_release_version_when_capacity_is_exceeded(int entries, int bytes)
    {
        using var input = new FixtureDirectory();
        input.Write(AggregatePath, Plan(1));
        using var documents = new LocalCandidateTriggerDocumentReuse(entries, bytes);
        var loader = new ResourceTreeInput(input.Root);
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(LoadMobaFactory(loader).ContentRevision, LoadMobaFactory(loader, documents).ContentRevision);
            Assert.False(documents.HasRetainedVersion);
            Assert.Equal(0, documents.Hits);
        }
    }

    [Fact]
    public void Required_aggregate_is_missing_even_when_rules_exist()
    {
        using var input = new FixtureDirectory();
        input.Write(RulePath, Plan(7));

        var factoryError = Assert.Throws<InvalidOperationException>(() =>
            LoadMobaFactory(new ResourceTreeInput(input.Root)));
        Assert.Contains(AggregatePath, factoryError.Message);

        input.Write("luban/" + RulePath, Plan(7));
        var consoleError = Assert.ThrowsAny<Exception>(() => LoadConsole(input.Root));
        Assert.Contains("luban/" + AggregatePath, consoleError.ToString());
    }

    [Theory]
    [InlineData("unsupported")]
    [InlineData("missing")]
    [InlineData("empty")]
    public void Default_moba_factory_keeps_aggregate_when_enumeration_has_no_results(string mode)
    {
        using var input = new FixtureDirectory();
        input.Write(AggregatePath, Plan(1));
        if (mode == "empty") input.CreateDirectory(RuleDirectory);
        if (mode == "unsupported") input.Write(RulePath, Plan(7));

        var loader = mode == "unsupported" ? new FileInput(input.Root) : new ResourceTreeInput(input.Root);
        var record = Assert.Single(LoadMobaFactory(loader).Records);

        Assert.Equal(101, record.TriggerId);
        Assert.Equal(1, record.Plan.Priority);
    }

    [Fact]
    public void Console_uses_explicit_aggregate_path_and_keeps_its_rule_directory()
    {
        using var input = new FixtureDirectory();
        const string customPath = "custom/trigger_plans.json";
        input.Write(customPath, """
            {"FormatVersion":1,"Triggers":[{"TriggerId":101,"Priority":1},{"TriggerId":202,"Priority":2}]}
            """);
        input.Write("luban/" + RulePath, Plan(7));

        var records = LoadConsole(input.Root, customPath).Records;

        Assert.Equal(2, records.Count);
        Assert.Equal(7, Assert.Single(records, record => record.TriggerId == 101).Plan.Priority);
        Assert.Equal(2, Assert.Single(records, record => record.TriggerId == 202).Plan.Priority);
    }

    [Fact]
    public void Same_invalid_rule_aborts_default_moba_factory_but_console_keeps_valid_override()
    {
        using var input = new FixtureDirectory();
        const string invalidPath = RuleDirectory + "/broken.json";
        foreach (var prefix in new[] { "", "luban/" })
        {
            input.Write(prefix + AggregatePath, Plan(1));
            input.Write(prefix + RulePath, Plan(7));
            input.Write(prefix + invalidPath, "{ not json");
        }

        var strictError = Assert.Throws<InvalidOperationException>(() =>
            LoadMobaFactory(new ResourceTreeInput(input.Root)));
        Assert.Contains(invalidPath, strictError.Message);

        var console = LoadConsole(input.Root);
        Assert.Equal(7, Assert.Single(console.Records).Plan.Priority);
    }

    [Fact]
    public void Override_is_applied_before_integrity_validation_on_both_host_paths()
    {
        using var input = new FixtureDirectory();
        foreach (var prefix in new[] { "", "luban/" })
        {
            input.Write(prefix + AggregatePath, Plan(1));
            input.Write(prefix + RulePath, Plan(7, "load-baseline.unregistered"));
        }

        foreach (var database in new[] { LoadMobaFactory(new ResourceTreeInput(input.Root)), LoadConsole(input.Root) })
        {
            var record = Assert.Single(database.Records);
            Assert.Equal(7, record.Plan.Priority);
            var diagnostics = ValidateIntegrity(database);
            Assert.Equal(1, diagnostics.ErrorCount);
            Assert.Equal(1, diagnostics.WarningCount);
            var error = Assert.Single(diagnostics.Entries, entry => entry.Code == "moba.trigger.plan.event_unregistered");
            Assert.Equal(101L, error.BusinessNumericId);
            Assert.True(error.BlocksStartup);
            Assert.Contains(diagnostics.Entries, entry => entry.Code == "moba.trigger.plan.no_actions" && !entry.BlocksStartup);
        }
    }

    [Fact]
    public void Published_resource_tree_and_console_use_equal_inputs_and_effective_records()
    {
        var root = FindRepositoryRoot();
        var unityResources = Path.Combine(root, "Unity", "Packages", "com.abilitykit.demo.moba.view.runtime", "Resources");
        var consoleConfigs = Path.Combine(root, "src", "AbilityKit.Demo.Moba.Console", "Configs");
        var resourceInput = new ResourceTreeInput(unityResources);
        var consoleInput = new ResourceTreeInput(Path.Combine(consoleConfigs, "luban"));
        var resourcePaths = SourcePaths(resourceInput);
        var consolePaths = SourcePaths(consoleInput);
        Assert.Equal(resourcePaths, consolePaths);
        Assert.NotEmpty(resourcePaths.Skip(1));

        var sourcesById = new Dictionary<int, List<string>>();
        foreach (var path in resourcePaths)
        {
            Assert.True(resourceInput.TryLoadText(path, out var resourceJson), path);
            Assert.True(consoleInput.TryLoadText(path, out var consoleJson), path);
            Assert.True(JToken.DeepEquals(JToken.Parse(resourceJson), JToken.Parse(consoleJson)), $"Published source differs: {path}");

            var sourceDatabase = new TriggerPlanJsonDatabase();
            sourceDatabase.LoadFromJson(resourceJson, path);
            foreach (var record in sourceDatabase.Records)
            {
                if (!sourcesById.TryGetValue(record.TriggerId, out var sources))
                    sourcesById.Add(record.TriggerId, sources = new List<string>());
                sources.Add(path);
            }
        }

        var resourceDb = LoadMobaFactory(resourceInput);
        var consoleDb = LoadConsole(consoleConfigs);
        var expectedIds = sourcesById.Keys.OrderBy(id => id).ToArray();
        Assert.Equal(expectedIds, resourceDb.Records.Select(record => record.TriggerId).OrderBy(id => id));
        Assert.Equal(expectedIds, consoleDb.Records.Select(record => record.TriggerId).OrderBy(id => id));
        foreach (var id in expectedIds)
        {
            Assert.True(resourceDb.TryGetRecordByTriggerId(id, out var resourceRecord));
            Assert.True(consoleDb.TryGetRecordByTriggerId(id, out var consoleRecord));
            var origins = string.Join(", ", sourcesById[id]);
            Assert.True(Describe(resourceRecord) == Describe(consoleRecord),
                $"Trigger {id} differs ({origins}): resources={Describe(resourceRecord)}, console={Describe(consoleRecord)}");
            output.WriteLine("Trigger {0}: sources=[{1}], effective={2}", id, origins, Describe(resourceRecord));
        }
    }

    private static string Describe(TriggerPlanJsonDatabase.Record record) =>
        $"{record.Scope}:{record.EventName}:{record.EventId}:phase={record.Plan.Phase}:priority={record.Plan.Priority}:" +
        $"root={record.ExecutionRoot?.GetType().Name}:actions={string.Join(",", record.Plan.Actions.Select(action => action.Id.Value))}";

    private static string Plan(int priority, string eventName = "") =>
        $$"""{"FormatVersion":1,"Triggers":[{"TriggerId":101,"Priority":{{priority}},"EventName":"{{eventName}}"}]}""";

    private static MobaRuntimeValidationReport ValidateIntegrity(TriggerPlanJsonDatabase database)
    {
        var report = new MobaRuntimeValidationReport();
        MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, new MobaEventSubscriptionRegistry(), new PayloadAccessorRegistry(), report);
        return report;
    }

    private static TriggerPlanJsonDatabase LoadMobaFactory(ITextAssetLoader loader, LocalCandidateTriggerDocumentReuse? documents = null)
    {
        var builder = new WorldContainerBuilder();
        var blackboards = new DictionaryBlackboardResolver();
        builder.RegisterInstance(loader);
        builder.RegisterInstance(MobaTriggerPlanLoadProfile.Default);
        builder.RegisterInstance<IBlackboardResolver>(blackboards);
        builder.RegisterInstance<IOwnerBlackboardStore>(new OwnerBlackboardStore(blackboards));
        RegisterCueService(builder);
        using var scope = builder.Build().CreateScope();
        return (documents == null ? new MobaTriggerPlanDatabaseFactory() : new MobaTriggerPlanDatabaseFactory(documents)).Create(scope);
    }

    private static TriggerPlanJsonDatabase LoadConsole(string root, string aggregatePath = "luban/" + AggregatePath)
    {
        var builder = new WorldContainerBuilder();
        new ConsoleConfigModule(triggerPlansPath: aggregatePath).Configure(builder);
        builder.Register<ITextAssetLoader>(WorldLifetime.Singleton, _ => new ConsoleTextAssetLoader(root));
        RegisterCueService(builder);
        using var scope = builder.Build().CreateScope();
        return scope.Resolve<TriggerPlanJsonDatabase>();
    }

    private static void RegisterCueService(WorldContainerBuilder builder) =>
        builder.RegisterInstance(new MobaPresentationCueSnapshotService(new MobaLogicWorldRunGateService()));

    private static string[] SourcePaths(ResourceTreeInput input) =>
        new[] { AggregatePath }.Concat(input.GetTextAssetPaths(RuleDirectory, "**/*.json").OrderBy(path => path, StringComparer.Ordinal)).ToArray();

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Unity", "Packages"))) return dir.FullName;
        }
        throw new DirectoryNotFoundException("Cannot locate AbilityKit repository root for published trigger loading test.");
    }

    private class FileInput(string root) : ITextAssetLoader
    {
        protected string Root { get; } = root;

        public bool TryLoadText(string path, out string text)
        {
            var file = Path.Combine(Root, path);
            text = File.Exists(file) ? File.ReadAllText(file) : null!;
            return !string.IsNullOrEmpty(text);
        }

        public bool TryLoadBytes(string path, out byte[] bytes) => throw new NotSupportedException();
    }

    private sealed class ResourceTreeInput(string root) : FileInput(root), ITextAssetDirectoryLoader
    {
        public IEnumerable<string> GetTextAssetPaths(string directory, string pattern)
        {
            var fullPath = Path.Combine(Root, directory);
            var searchPattern = pattern.Replace("**/", "");
            return Directory.Exists(fullPath)
                ? Directory.EnumerateFiles(fullPath, searchPattern, SearchOption.AllDirectories)
                    .Select(file => Path.GetRelativePath(Root, file).Replace('\\', '/'))
                : Array.Empty<string>();
        }
    }

    private sealed class FixtureDirectory : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("abilitykit-trigger-load-").FullName;

        public void CreateDirectory(string relativePath) => Directory.CreateDirectory(Path.Combine(Root, relativePath));

        public void Write(string relativePath, string content)
        {
            CreateDirectory(Path.GetDirectoryName(relativePath)!);
            File.WriteAllText(Path.Combine(Root, relativePath), content);
        }

        public void Dispose()
        {
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)) File.Delete(file);
            foreach (var directory in Directory.GetDirectories(Root, "*", SearchOption.AllDirectories).OrderByDescending(path => path.Length))
                Directory.Delete(directory);
            Directory.Delete(Root);
        }
    }
}

[CollectionDefinition("Moba trigger loading settings", DisableParallelization = true)]
public sealed class MobaTriggerLoadingSettingsCollection;
