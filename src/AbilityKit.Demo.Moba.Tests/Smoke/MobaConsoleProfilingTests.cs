using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Diagnostics;
using AbilityKit.Demo.Moba.Console;
using AbilityKit.Demo.Moba.Console.AutoTest;
using AbilityKit.Demo.Moba.Console.Battle.Config;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Testing;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Smoke;

/// <summary>
/// 冒烟性能分析管线自校验：安装 EditorProfiler → 采集嵌套探针 → 导出火焰图产物。
/// 保证 ABILITYKIT_MOBA_PROFILE=1 的冒烟采样路径（MobaConsoleProfiling + 导出器投影工程）可用。
/// </summary>
[Collection("Moba global profiler")]
public sealed class MobaConsoleProfilingTests
{
    private const int ExcludedTicks = 11;

    [Fact]
    [Trait("Category", "MobaConsole")]
    public void Compare_profiler_overhead_on_identical_skill_ticks() =>
        CompareOverhead("overhead", ["off", "basic", "detail"], compareCapture: false);

    [Fact]
    [Trait("Category", "MobaConsole")]
    public void Compare_capture_overhead_on_identical_skill_ticks() =>
        CompareOverhead("capture-overhead", ["Off", "Metrics", "Events", "Full"], compareCapture: true);

    [Fact]
    [Trait("Category", "MobaConsole")]
    public void Compare_snapshot_intervals_on_identical_skill_ticks() =>
        CompareOverhead("snapshot-intervals", ["Full"], compareCapture: true, intervals: [1, 5, 10, 30]);

    private static void CompareOverhead(string prefix, string[] modes, bool compareCapture, int[]? intervals = null)
    {
        const string warmupKey = "ABILITYKIT_MOBA_PROFILE_WARMUP";
        const string enabledKey = MobaConsoleProfiling.EnabledEnvironmentVariable;
        const string detailKey = MobaConsoleProfiling.DetailEnvironmentVariable;
        const string directoryKey = MobaConsoleProfiling.DirectoryEnvironmentVariable;
        var root = Path.Combine(MobaConsoleProfiling.ResolveArtifactDirectory(), $"{prefix}-{Guid.NewGuid():N}");
        var original = new[] { enabledKey, detailKey, directoryKey, warmupKey, "SYNC_MODE" }
            .ToDictionary(key => key, key => Environment.GetEnvironmentVariable(key));
        var originalDetail = MobaPerformanceProfiling.DetailMarkers;
        Assert.False(ProfilerHub.IsEnabled);
        var rows = new List<object>();
        try
        {
            Environment.SetEnvironmentVariable("SYNC_MODE", "Lockstep");
            Environment.SetEnvironmentVariable(warmupKey, "10");
            var variants = intervals?.Length ?? modes.Length;
            var sizes = intervals == null ? new[] { 0 } : new[] { 1, 3 };
            for (var round = 0; round < variants; round++)
            for (var slot = 0; slot < variants * sizes.Length; slot++)
            {
                var variant = (round + slot / sizes.Length) % variants;
                var teamSize = sizes[(round + slot) % sizes.Length];
                var mode = modes[variant % modes.Length];
                var interval = intervals?[variant] ?? 1;
                var profile = compareCapture ? "off" : mode;
                var capture = compareCapture ? new CaptureProbe(Enum.Parse<BattleDiagnosticCaptureMode>(mode), interval, teamSize) : null;
                var label = intervals == null ? mode : $"{mode}-{teamSize}v{teamSize}-every{interval}";
                var directory = Directory.CreateDirectory(Path.Combine(root, $"{round + 1}-{label}")).FullName;
                Environment.SetEnvironmentVariable(directoryKey, directory);
                Environment.SetEnvironmentVariable(enabledKey, profile == "off" ? "0" : "1");
                Environment.SetEnvironmentVariable(detailKey, profile == "detail" ? "1" : "0");
                MobaPerformanceProfiling.DetailMarkers = false;
                var samples = RunMeasuredScript(profile, capture, teamSize);
                Assert.False(ProfilerHub.IsEnabled);
                var reports = Directory.GetFiles(directory, "*.stages.json");
                if (profile == "off")
                    Assert.Empty(reports);
                else
                {
                    using var document = JsonDocument.Parse(File.ReadAllText(Assert.Single(reports)));
                    var report = document.RootElement;
                    Assert.Equal(profile == "detail", report.GetProperty("detail").GetBoolean());
                    Assert.Equal(samples.Length, report.GetProperty("attempts").GetInt32());
                    foreach (var field in new[] { "samplesDropped", "spansDropped", "metricOperationsDropped" })
                        Assert.Equal(0L, report.GetProperty(field).GetInt64());
                }
                File.WriteAllText(Path.Combine(directory, "outer.json"), JsonSerializer.Serialize(samples));
                var measured = samples.Skip(ExcludedTicks).ToArray();
                var stats = Summarize(measured);
                if (capture != null)
                    capture.WritePeaks(directory, measured);
                if (intervals == null)
                    rows.Add(new { round = round + 1, slot = slot + 1, mode, stats.ticks, stats.meanMs,
                        stats.p95Ms, stats.bytesPerTick, capture = capture?.Evidence });
                else
                    rows.Add(new { round = round + 1, slot = slot + 1, mode, teamSize, interval,
                        all = stats, sampled = Summarize(measured.Where(tick => tick.Sampled == true).ToArray()),
                        unsampled = interval == 1 ? null : Summarize(measured.Where(tick => tick.Sampled == false).ToArray()),
                        capture = capture!.Evidence });
            }
            File.WriteAllText(Path.Combine(root, "summary.json"), JsonSerializer.Serialize(rows));
        }
        finally
        {
            MobaPerformanceProfiling.DetailMarkers = originalDetail;
            foreach (var pair in original) Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }
    }

    private sealed record TickStats(int ticks, double meanMs, double p95Ms, double maxMs,
        double bytesPerTick, long maxBytes);

    private static TickStats Summarize(OuterTick[] ticks)
    {
        var times = ticks.Select(tick => tick.ElapsedMs).Order().ToArray();
        return new(ticks.Length, times.Average(), times[(int)Math.Ceiling(times.Length * 0.95) - 1],
            times[^1], ticks.Average(tick => tick.AllocatedBytes), ticks.Max(tick => tick.AllocatedBytes));
    }

    private sealed class CaptureProbe(BattleDiagnosticCaptureMode mode, int interval, int teamSize)
    {
        private MobaBattleDiagnosticEventCollector collector = null!;
        private MobaBattleDiagnosticStateSampler sampler = null!;
        private readonly record struct Counts(long Events, long MetricHistory, long StateRevisions);
        private Counts start;
        private Counts warm;
        private long previousRevision;
        private long measuredEvents;
        public long EventSequence => collector.LastSequence;
        public object? Evidence { get; private set; }

        public void Configure(ConsoleBattleBootstrapper battle)
        {
            var services = battle.RuntimeServices!;
            collector = services.Resolve<MobaBattleDiagnosticEventCollector>();
            sampler = services.Resolve<MobaBattleDiagnosticStateSampler>();
            collector.EnabledChannels = BattleDiagnosticEventChannel.All;
            collector.StateSampleIntervalFrames = interval;
            collector.CaptureMode = mode;
            start = Read();
            previousRevision = start.StateRevisions;
        }

        private Counts Read()
        {
            Assert.False(ProfilerHub.IsEnabled);
            Assert.False(collector.IsFrozen);
            Assert.Equal(mode, collector.CaptureMode);
            Assert.Equal(BattleDiagnosticEventChannel.All, collector.EnabledChannels);
            Assert.Equal(interval, collector.StateSampleIntervalFrames);
            Assert.True(collector.CollectFailureCount == 0, collector.LastCollectError);
            Assert.True(sampler.SampleFailureCount == 0, sampler.LastSampleError);
            Assert.Equal(collector.LastSequence, (long)collector.Store.Count);
            Assert.Equal(collector.MetricStore.LastSequence, (long)collector.MetricStore.Count);
            return new(collector.LastSequence, collector.MetricStore.LastSequence, collector.StateStore.Revision);
        }

        public void EndWarmup() => warm = Read();

        public bool ObserveSnapshot(int frame)
        {
            var store = collector.StateStore;
            var revision = store.Revision;
            var delta = revision - previousRevision;
            previousRevision = revision;
            var expected = mode == BattleDiagnosticCaptureMode.Full && frame % interval == 0;
            if (delta != (expected ? 1 : 0) ||
                (delta == 1 && (store.SnapshotFrame != frame || (teamSize > 0 && store.ActorCount != teamSize * 2) ||
                                sampler.LastSuccessfulSampleFrame != frame)))
                throw new InvalidOperationException($"{teamSize}v{teamSize} interval={interval} frame={frame}: " +
                    $"revision delta={delta}, snapshot={store.SnapshotFrame}, actors={store.ActorCount}");
            return delta == 1;
        }

        public void WritePeaks(string directory, OuterTick[] measured)
        {
            Assert.All(measured, tick => Assert.True(tick.EventWrites >= 0 && tick.Action.HasValue && tick.Sampled.HasValue));
            Assert.Equal(measuredEvents, measured.Sum(tick => tick.EventWrites!.Value));
            var report = new
            {
                byAllocation = measured.OrderByDescending(tick => tick.AllocatedBytes).ThenBy(tick => tick.Frame).Take(5),
                byElapsed = measured.OrderByDescending(tick => tick.ElapsedMs).ThenBy(tick => tick.Frame).Take(5),
                groups = measured.GroupBy(tick => new { action = tick.Action.ToString(), sampled = tick.Sampled,
                    hasEvents = tick.EventWrites > 0 }).Select(group => new
                    {
                        group.Key.action, group.Key.sampled, group.Key.hasEvents,
                        eventWrites = group.Sum(tick => tick.EventWrites!.Value), stats = Summarize(group.ToArray())
                    })
            };
            File.WriteAllText(Path.Combine(directory, "peaks.json"), JsonSerializer.Serialize(report));
        }

        public void Verify(int ticks)
        {
            var end = Read();
            var events = end.Events - warm.Events;
            measuredEvents = events;
            var metricHistory = end.MetricHistory - warm.MetricHistory;
            var snapshots = end.StateRevisions - warm.StateRevisions;
            if (mode is BattleDiagnosticCaptureMode.Events or BattleDiagnosticCaptureMode.Full)
                Assert.True(events > 0, $"{mode}: no events in measured window");
            else
                Assert.Equal(start.Events, end.Events);
            if (mode == BattleDiagnosticCaptureMode.Full)
            {
                Assert.Equal(ticks / interval - ExcludedTicks / interval, snapshots);
                Assert.True(collector.StateStore.ActorCount > 0);
                Assert.Equal(sampler.LastSuccessfulSampleFrame, collector.StateStore.SnapshotFrame);
            }
            else
            {
                Assert.Equal(start.StateRevisions, end.StateRevisions);
                Assert.Equal(start.MetricHistory, end.MetricHistory);
            }
            Evidence = new { start, warm, end, events, metricHistory, snapshots,
                snapshotFrame = collector.StateStore.SnapshotFrame, actors = collector.StateStore.ActorCount };
        }
    }

    private static OuterTick[] RunMeasuredScript(string mode, CaptureProbe? capture, int teamSize)
    {
        var config = BattleStartConfig.CreateDefault();
        if (teamSize > 0)
        {
            config.Players = config.Players.GroupBy(player => player.TeamId)
                .SelectMany(team => team.Take(teamSize)).ToList();
            Assert.Equal(teamSize * 2, config.Players.Count);
            Assert.Contains(config.Players, player => player.PlayerId == config.PlayerId);
        }
        Assert.Equal(AbilityKit.Demo.Moba.Share.SyncMode.Lockstep, config.SyncMode);
        using var battle = new ConsoleBattleBootstrapper(config, enableInteractiveInput: false);
        battle.Initialize();
        Assert.Equal(mode != "off", ProfilerHub.IsEnabled);
        Assert.Equal(mode == "detail", MobaPerformanceProfiling.DetailMarkers);
        battle.Start();
        battle.SetupBattle();
        var input = new AutoTestInputFeature();
        battle.SetAutoTestInput(input);
        try
        {
            var script = new SkillCastScenario { SkillSlot = 1, Repeats = 5 }.CreateScript();
            Assert.Equal(155, script.TotalDurationTicks);
            var driver = new ConsoleBattleTestScriptDriver(battle, input, new AutoTestConfig { TickIntervalMs = 0 });
            var samples = new OuterTick[script.TotalDurationTicks];
            capture?.Configure(battle);
            var result = new BattleTestScriptRunner().Run(script, new OuterDriver(driver, battle, samples, capture));
            Assert.True(result.Completed, result.ErrorMessage);
            Assert.Equal(samples.Length, result.TickCount);
            Assert.Equal("InMatch", battle.Flow.CurrentPhase);
            Assert.Equal(Enumerable.Range(1, samples.Length), samples.Select(sample => sample.Frame));
            if (capture != null)
            {
                capture.Verify(samples.Length);
                Assert.Equal(script.Steps.SelectMany(step => Enumerable.Repeat(step.Kind, step.DurationTicks)),
                    samples.Select(tick => tick.Action!.Value));
            }
            return samples;
        }
        finally
        {
            battle.SetAutoTestInput(null);
            battle.Stop();
        }
    }

    private readonly record struct OuterTick(int Frame, double ElapsedMs, long AllocatedBytes,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Sampled,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull), JsonConverter(typeof(JsonStringEnumConverter))]
        BattleTestStepKind? Action,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? EventWrites);

    private sealed class OuterDriver(ConsoleBattleTestScriptDriver driver, ConsoleBattleBootstrapper battle,
        OuterTick[] samples, CaptureProbe? capture) : IBattleTestScriptDriver, IBattleTestScriptDriverLifecycle
    {
        public void BeginScript(BattleTestScript script) => driver.BeginScript(script);
        private BattleTestStepKind? action;

        public void Apply(BattleTestStep step)
        {
            driver.Apply(step);
            if (capture != null) action = step.Kind;
        }
        public void EndScript(BattleTestScript script, BattleTestScriptRunResult result) => driver.EndScript(script, result);

        public void Tick()
        {
            var index = driver.TickCount;
            var sequence = capture?.EventSequence;
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            driver.Tick();
            var elapsed = Stopwatch.GetElapsedTime(start);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            var frame = battle.Context.LastFrame;
            samples[index] = new OuterTick(frame, elapsed.TotalMilliseconds, bytes, capture?.ObserveSnapshot(frame),
                action, capture?.EventSequence - sequence);
            action = null;
            if (index + 1 == ExcludedTicks) capture?.EndWarmup();
        }
    }

    [Fact]
    [Trait("Gate", "MobaConsoleSmoke")]
    [Trait("Category", "MobaConsole")]
    [Trait("Category", "Smoke")]
    public void Profile_session_exports_flame_graph_artifacts()
    {
        var directory = Path.Combine(Path.GetTempPath(), "abilitykit-moba-profile-tests", Path.GetRandomFileName());
        using var session = MobaConsoleProfileSession.Begin("unit-test", directory);

        Assert.True(ProfilerHub.IsEnabled);
        using (ProfilerHub.Begin("moba.unit.outer").ToScope())
        {
            using (ProfilerHub.Begin("moba.unit.inner").ToScope()) { }
            ProfilerHub.Increment("moba.unit.counter");
            ProfilerHub.Record("moba.unit.standalone", 250000);
        }

        var export = session.Export();

        Assert.Equal(5, export.Files.Count);
        foreach (var file in export.Files)
        {
            Assert.True(File.Exists(file), file);
        }

        var flameSvg = File.ReadAllText(FirstFile(export, ".flame.svg"));
        Assert.StartsWith("<svg", flameSvg);
        Assert.Contains("moba.unit.outer", flameSvg);

        var folded = File.ReadAllText(FirstFile(export, ".folded"));
        Assert.Contains("moba.unit.outer;moba.unit.inner", folded);

        using var speedscope = JsonDocument.Parse(File.ReadAllText(FirstFile(export, ".speedscope.json")));
        Assert.True(speedscope.RootElement.GetProperty("shared").GetProperty("frames").GetArrayLength() > 0);

        Assert.True(export.FlameNodeCount > 0);
        Assert.True(export.CounterCount > 0);
        Assert.True(export.DurationCount > 0);
    }

    [Fact]
    [Trait("Gate", "MobaConsoleSmoke")]
    [Trait("Category", "MobaConsole")]
    public void Profile_session_dispose_restores_null_profiler()
    {
        var directory = Path.Combine(Path.GetTempPath(), "abilitykit-moba-profile-tests", Path.GetRandomFileName());
        var session = MobaConsoleProfileSession.Begin("unit-test-teardown", directory);

        Assert.True(ProfilerHub.IsEnabled);
        session.Dispose();

        Assert.False(ProfilerHub.IsEnabled);
        Assert.True(Directory.GetFiles(directory).Length > 0, "Dispose must still export artifacts before restoring the null profiler.");
    }

    [Fact]
    [Trait("Gate", "MobaConsoleSmoke")]
    [Trait("Category", "MobaConsole")]
    public void Stage_report_splits_first_warmup_and_measured_ticks_without_losing_buffered_events()
    {
        var directory = Path.Combine(MobaConsoleProfiling.ResolveArtifactDirectory(), Guid.NewGuid().ToString("N"));
        const string variable = "ABILITYKIT_MOBA_PROFILE_WARMUP";
        var previous = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, "2");
            using var session = MobaConsoleProfileSession.Begin("stage-test", directory);
            using (session.Measure("moba.host.configure"))
            {
                using (session.Measure("moba.build.resolveConfig"))
                using (session.Measure("moba.config.database"))
                    GC.KeepAlive(new byte[256]);
                using (session.Measure("moba.build.runtimeWorld")) { }
            }
            for (var frame = 1; frame <= 300; frame++)
            {
                using var tick = session.BeginTick(frame);
                using var flow = session.Measure("moba.host.flow", frame);
                ProfilerHub.Increment("moba.unit.tick");
                GC.KeepAlive(new byte[64]);
            }

            var export = session.Export();
            using var report = JsonDocument.Parse(File.ReadAllText(FirstFile(export, ".stages.json")));
            var root = report.RootElement;
            Assert.Equal(604, root.GetProperty("samples").GetArrayLength());
            foreach (var section in new[] { "samples", "summary" })
            {
                var lifecycle = root.GetProperty(section).EnumerateArray().Take(4)
                    .ToDictionary(row => row.GetProperty("stage").GetString()!);
                Assert.Null(lifecycle["moba.host.configure"].GetProperty("parentStage").GetString());
                Assert.Equal("moba.host.configure", lifecycle["moba.build.runtimeWorld"].GetProperty("parentStage").GetString());
                Assert.Equal("moba.build.resolveConfig", lifecycle["moba.config.database"].GetProperty("parentStage").GetString());
                var databaseBytes = lifecycle["moba.config.database"].GetProperty("allocatedBytes").GetInt64();
                Assert.True(databaseBytes >= 256);
                Assert.True(lifecycle["moba.build.resolveConfig"].GetProperty("allocatedBytes").GetInt64() >= databaseBytes);
            }
            foreach (var field in new[] { "samplesDropped", "spansDropped", "metricOperationsDropped" })
                Assert.Equal(0, root.GetProperty(field).GetInt64());
            var ticks = root.GetProperty("summary").EnumerateArray()
                .Where(row => row.GetProperty("stage").GetString() == "moba.host.tick")
                .ToDictionary(row => row.GetProperty("window").GetString()!);
            Assert.Equal(1, ticks["first"].GetProperty("hits").GetInt32());
            Assert.Equal(2, ticks["warmup"].GetProperty("hits").GetInt32());
            var measured = ticks["measured"];
            Assert.Equal(297, measured.GetProperty("hits").GetInt32());
            Assert.True(measured.GetProperty("bytesPerCall").GetDouble() >= 64);
            Assert.True(measured.GetProperty("p95Ms").GetDouble() <= measured.GetProperty("maxMs").GetDouble());
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
        }
    }

    [Fact]
    [Trait("Gate", "MobaConsoleSmoke")]
    public void Nested_measurements_restore_parents_and_rank_only_measured_system_calls()
    {
        var directory = Path.Combine(MobaConsoleProfiling.ResolveArtifactDirectory(), Guid.NewGuid().ToString("N"));
        const string variable = "ABILITYKIT_MOBA_PROFILE_WARMUP";
        var previous = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, "0");
            using var session = MobaConsoleProfileSession.Begin("system-test", directory);
            using (session.Measure("moba.config.triggerPlans"))
            {
                using (ThreadStage.Begin("trigger.build"))
                using (ThreadStage.Begin("trigger.appendIndex")) { }
                using (ThreadStage.Begin("trigger.revision")) { }
            }
            using (ThreadStage.Begin("outside")) { }
            for (var frame = 1; frame <= 3; frame++)
            {
                using var tick = session.BeginTick(frame);
                using (session.Measure("moba.host.flow", frame))
                using (ThreadStage.Begin("moba.flow.input"))
                using (ThreadStage.Begin("moba.input.skill")) { }
                using (ThreadStage.Begin("outside")) { }
                using var runtime = session.Measure("moba.simulation.runtime", frame);
                using (ThreadStage.Begin("world.system.Frequent"))
                using (ThreadStage.Begin("moba.skill.step")) { }
                if (frame == 1)
                {
                    using (ThreadStage.Begin("world.system.Cold")) { }
                }
                if (frame == 2)
                {
                    using (ThreadStage.Begin("world.system.Heavy")) GC.KeepAlive(new byte[8192]);
                }
            }
            using var report = JsonDocument.Parse(File.ReadAllText(FirstFile(session.Export(), ".stages.json")));
            var samples = report.RootElement.GetProperty("samples").EnumerateArray().ToArray();
            Assert.DoesNotContain(samples, row => row.GetProperty("stage").GetString() == "outside");
            Assert.Equal("trigger.build", samples[0].GetProperty("parentStage").GetString());
            Assert.Equal("moba.config.triggerPlans", samples[2].GetProperty("parentStage").GetString());
            var inputs = samples.Where(row => row.GetProperty("stage").GetString() == "moba.flow.input").ToArray();
            Assert.Equal(new[] { 1, 2, 3 }, inputs.Select(row => row.GetProperty("attempt").GetInt32()));
            Assert.Equal(new[] { 1, 2, 3 }, inputs.Select(row => row.GetProperty("frame").GetInt32()));
            Assert.All(inputs, row => Assert.Equal("moba.host.flow", row.GetProperty("parentStage").GetString()));
            var children = samples.Where(row => row.GetProperty("stage").GetString() == "moba.skill.step").ToArray();
            Assert.Equal(new[] { 1, 2, 3 }, children.Select(row => row.GetProperty("attempt").GetInt32()));
            Assert.Equal(new[] { 1, 2, 3 }, children.Select(row => row.GetProperty("frame").GetInt32()));
            Assert.All(children, row => Assert.Equal("world.system.Frequent", row.GetProperty("parentStage").GetString()));
            var ranking = report.RootElement.GetProperty("systemRanking");
            Assert.Equal(2, ranking.GetProperty("measuredTicks").GetInt32());
            Assert.Equal(2, ranking.GetProperty("byTotalMs").GetArrayLength());
            Assert.Equal("world.system.Heavy", ranking.GetProperty("byAllocatedBytes")[0].GetProperty("stage").GetString());
            Assert.Equal(2, ranking.GetProperty("byHits")[0].GetProperty("hits").GetInt32());
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
        }
    }

    private static string FirstFile(MobaConsoleProfileExport export, string suffix)
    {
        return export.Files.First(f => f.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }
}
