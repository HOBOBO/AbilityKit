using AbilityKit.Benchmarking;
using AbilityKit.Core.Eventing;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using Xunit;

namespace AbilityKit.Runtime.Benchmarks.Tests;

public sealed class BenchmarkScenarioTests
{
    private static readonly BenchmarkRunOptions SingleSample = new(0, 1, 1);

    [Fact]
    public void Arguments_ParseFiltersAndOverrides()
    {
        var arguments = BenchmarkArguments.Parse(new[]
        {
            "--profile", "full",
            "--module", "pipeline",
            "--scope", "capability",
            "--case", "active-runs",
            "--output", "result.json",
            "--warmup", "3",
            "--measurement", "7",
            "--invocations", "11"
        });

        Assert.Equal("full", arguments.Profile);
        Assert.Equal("pipeline", arguments.Module);
        Assert.Equal("capability", arguments.Scope);
        Assert.Equal("active-runs", arguments.CaseFilter);
        Assert.Equal("result.json", arguments.Output);
        Assert.Equal(new BenchmarkRunOptions(3, 7, 11), arguments.CreateOptions());
        Assert.True(arguments.Matches(new PipelineActiveRunsScenario(10)));
        Assert.False(arguments.Matches(new PipelineSynchronousScenario(2)));
        Assert.False(arguments.Matches(new TriggerDispatchScenario(1, false, false)));
    }

    [Fact]
    public void Catalog_HasStableUniqueIdsAndExpectedModules()
    {
        var smoke = BenchmarkScenarioCatalog.Create("smoke");
        var full = BenchmarkScenarioCatalog.Create("full");

        Assert.Equal(34, smoke.Count);
        Assert.Equal(51, full.Count);
        Assert.Equal(smoke.Count, smoke.Select(item => item.Descriptor.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(full.Count, full.Select(item => item.Descriptor.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            new[] { "attributes", "collision", "core-collections", "event-dispatcher", "modifiers", "pipeline", "record", "targeting", "triggering" },
            smoke.Select(item => item.Descriptor.Module).Distinct().Order().ToArray());
        Assert.Equal(
            new[] { "attributes", "collision", "core-collections", "event-dispatcher", "modifiers", "pipeline", "record", "targeting", "triggering" },
            BenchmarkScenarioCatalog.Modules.Order().ToArray());
        Assert.All(smoke, item =>
        {
            Assert.True(item.Descriptor.Workload.TryGetValue(BenchmarkWorkloadDimensions.Scope, out var scope));
            Assert.Contains(scope, BenchmarkScenarioScopes.All);
        });
    }

    [Fact]
    public void Arguments_ScopeFilterSeparatesPackageAndCapabilityScenarios()
    {
        var packageArguments = BenchmarkArguments.Parse(new[] { "--scope", "package" });
        var capabilityArguments = BenchmarkArguments.Parse(new[] { "--scope", "capability" });
        var scenarios = BenchmarkScenarioCatalog.Create("smoke");

        Assert.Equal(new[] { "attributes", "collision", "core-collections", "modifiers", "record", "targeting" }, scenarios.Where(packageArguments.Matches)
            .Select(item => item.Descriptor.Module).Distinct().Order().ToArray());
        Assert.Equal(new[] { "event-dispatcher", "pipeline", "triggering" }, scenarios.Where(capabilityArguments.Matches)
            .Select(item => item.Descriptor.Module).Distinct().Order().ToArray());
    }

    [Theory]
    [InlineData("smoke", 9)]
    [InlineData("full", 13)]
    public void Collision_cases_validate_candidates_updates_and_overlap_parity(string profile, int count)
    {
        var arguments = BenchmarkArguments.Parse(["--profile", profile, "--module", "collision"]);
        var cases = BenchmarkScenarioCatalog.Create(profile).Where(arguments.Matches).ToArray();
        Assert.Equal(count, cases.Length);
        var results = cases.Select(item => BenchmarkRunner.RunScenario(item, SingleSample))
            .ToDictionary(result => result.Descriptor.Id, result => result.DeterminismDigest);
        foreach (var item in results.Where(item => item.Key.StartsWith("collision-world-overlap-grid-", StringComparison.Ordinal)))
            Assert.Equal(results[item.Key.Replace("-grid-", "-naive-", StringComparison.Ordinal)], item.Value);
    }

    [Theory]
    [InlineData("--unknown", "value")]
    [InlineData("--module", "other")]
    [InlineData("--scope", "other")]
    public void Arguments_RejectUnsupportedInput(string name, string value)
    {
        Assert.Throws<ArgumentException>(() => BenchmarkArguments.Parse(new[] { name, value }));
    }

    [Fact]
    public void RecordIdHashScenario_HashesEveryNameDeterministically()
    {
        var result = BenchmarkRunner.RunScenario(
            new RecordIdHashScenario(nameLength: 16, batchSize: 4),
            new BenchmarkRunOptions(0, 2, 3));

        Assert.Equal(24, result.Summary.TotalOperations);
        Assert.StartsWith("operations=12;checksum=", result.DeterminismDigest);
        Assert.Equal(BenchmarkScenarioScopes.Package,
            result.Descriptor.Workload[BenchmarkWorkloadDimensions.Scope]);
    }

    [Fact]
    public void SortedIntSetFrameIndexScenario_matches_legacy_and_avoids_steady_state_allocation()
    {
        var options = new BenchmarkRunOptions(1, 1, 1);

        var legacy = BenchmarkRunner.RunScenario(new LegacyFrameIndexScenario(128, batchSize: 1), options);
        var optimized = BenchmarkRunner.RunScenario(new SortedIntSetFrameIndexScenario(128, batchSize: 1), options);

        Assert.Equal(legacy.DeterminismDigest, optimized.DeterminismDigest);
        Assert.True(legacy.Summary.TotalThreadAllocatedBytes > 0);
        Assert.Equal(0, optimized.Summary.TotalThreadAllocatedBytes);
    }

    [Fact]
    public void AttributeRecomputeScenario_RecomputesDeterministically()
    {
        var result = BenchmarkRunner.RunScenario(
            new AttributeRecomputeScenario(modifierCount: 2, batchSize: 4),
            SingleSample);

        Assert.Equal(4, result.Summary.TotalOperations);
        Assert.Equal("recomputes=4;checksum=414.000", result.DeterminismDigest);
        Assert.Equal(BenchmarkScenarioScopes.Package,
            result.Descriptor.Workload[BenchmarkWorkloadDimensions.Scope]);
    }

    [Fact]
    public void ModifierComposeSortedScenario_ComposesDeterministically()
    {
        var result = BenchmarkRunner.RunScenario(
            new ModifierComposeSortedScenario(modifierCount: 3, batchSize: 4),
            SingleSample);

        Assert.Equal(4, result.Summary.TotalOperations);
        Assert.StartsWith("compositions=4;checksum=", result.DeterminismDigest);
        Assert.Equal(BenchmarkScenarioScopes.Package,
            result.Descriptor.Workload[BenchmarkWorkloadDimensions.Scope]);
    }

    [Theory]
    [InlineData(false, "buffered-top-k")]
    [InlineData(true, "streaming-top-k")]
    public void TargetingTopKScenario_EvaluatesEveryCandidateDeterministically(bool streaming, string selectorName)
    {
        var result = BenchmarkRunner.RunScenario(
            new TargetingTopKScenario(candidateCount: 4, topK: 2, streaming: streaming, batchSize: 2),
            SingleSample);

        Assert.Equal(8, result.Summary.TotalOperations);
        Assert.Equal("searches=2;results=4;checksum=14", result.DeterminismDigest);
        Assert.Equal($"targeting.{selectorName}.candidates-4.top-2", result.Descriptor.Id);
        Assert.Equal(selectorName, result.Descriptor.Workload["selector"]);
        Assert.Equal(BenchmarkScenarioScopes.Package,
            result.Descriptor.Workload[BenchmarkWorkloadDimensions.Scope]);
    }

    [Fact]
    public void EventDispatcherPublishScenario_InvokesEverySubscriberDeterministically()
    {
        var result = BenchmarkRunner.RunScenario(
            new EventDispatcherPublishScenario(fanout: 4, batchSize: 2),
            SingleSample);

        Assert.Equal(8, result.Summary.TotalOperations);
        Assert.Equal("events=2;executions=8;checksum=12", result.DeterminismDigest);
        Assert.Equal(BenchmarkScenarioScopes.Capability,
            result.Descriptor.Workload[BenchmarkWorkloadDimensions.Scope]);
    }

    [Fact]
    public void PipelineSynchronousScenario_CompletesAllPhasesAndUnregistersRuns()
    {
        var result = BenchmarkRunner.RunScenario(new PipelineSynchronousScenario(phaseCount: 2, batchSize: 2), SingleSample);

        Assert.Equal(4, result.Summary.TotalOperations);
        Assert.Equal("runs=2;phases=4", result.DeterminismDigest);
    }

    [Fact]
    public void PipelineActiveRunsScenario_KeepsRunsActiveAcrossTicks()
    {
        var result = BenchmarkRunner.RunScenario(new PipelineActiveRunsScenario(activeRunCount: 10), SingleSample);

        Assert.Equal(10, result.Summary.TotalOperations);
        Assert.Equal("active=10;ticks=10", result.DeterminismDigest);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void TriggerDispatchScenario_ExecutesEveryFanout(bool queued, bool reuseControl)
    {
        var result = BenchmarkRunner.RunScenario(
            new TriggerDispatchScenario(fanout: 4, queued, reuseControl, batchSize: 2),
            SingleSample);

        Assert.Equal(8, result.Summary.TotalOperations);
        Assert.StartsWith("executions=8;checksum=", result.DeterminismDigest);
    }

    [Fact]
    public void TriggerDispatchScenario_NameLookupAndPrebindingDispatchTheSameEvents()
    {
        var variants = new[]
        {
            TriggerEventBindingMode.FixedNameLookup,
            TriggerEventBindingMode.FixedNameBound,
            TriggerEventBindingMode.EffectNameLookup,
            TriggerEventBindingMode.EffectNameBound,
        };
        var results = variants.Select(binding => BenchmarkRunner.RunScenario(
            new TriggerDispatchScenario(1, queued: false, reuseControl: true, batchSize: 4, binding: binding),
            SingleSample)).ToArray();

        Assert.All(results, result => Assert.Equal(4, result.Summary.TotalOperations));
        Assert.Single(results.Select(result => result.DeterminismDigest).Distinct());
    }

    [Fact]
    public void TriggerRunner_CustomCueStillReceivesLifecycleCallbacks()
    {
        var eventBus = new EventBus();
        var runner = new TriggerRunner<TriggerBenchmarkContext>(eventBus, new FunctionRegistry(), new ActionRegistry());
        var cue = new CountingCue();
        var trigger = new CueTrigger(cue);
        var key = new EventKey<BenchmarkTriggerEvent>(42);
        using var registration = runner.Register(key, trigger);
        var evt = new BenchmarkTriggerEvent(7);

        eventBus.Publish(key, in evt, new ExecutionControl());

        Assert.Equal(1, trigger.ExecuteCount);
        Assert.Equal(1, cue.ConditionPassedCount);
        Assert.Equal(1, cue.BeforeActionCount);
        Assert.Equal(1, cue.ExecutedCount);
    }

    private sealed class CueTrigger : ITrigger<BenchmarkTriggerEvent, TriggerBenchmarkContext>
    {
        public CueTrigger(ITriggerCue cue)
        {
            Cue = cue;
        }

        public ITriggerCue Cue { get; }

        public int ExecuteCount { get; private set; }

        public bool Evaluate(in BenchmarkTriggerEvent args, in ExecCtx<TriggerBenchmarkContext> ctx) => true;

        public void Execute(in BenchmarkTriggerEvent args, in ExecCtx<TriggerBenchmarkContext> ctx) => ExecuteCount++;
    }

    private sealed class CountingCue : ITriggerCue
    {
        public int ConditionPassedCount { get; private set; }

        public int BeforeActionCount { get; private set; }

        public int ExecutedCount { get; private set; }

        public void OnConditionPassed(in TriggerCueContext context) => ConditionPassedCount++;

        public void OnConditionFailed(in TriggerCueContext context)
        {
        }

        public void OnBeforeAction(in TriggerCueContext context, int actionIndex) => BeforeActionCount++;

        public void OnExecuted(in TriggerCueContext context) => ExecutedCount++;

        public void OnInterrupted(in TriggerCueContext context)
        {
        }

        public void OnSkipped(in TriggerCueContext context)
        {
        }
    }
}
