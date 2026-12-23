using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using AbilityKit.Diagnostics;
using AbilityKit.Demo.Moba.Console;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Smoke;

/// <summary>
/// 冒烟性能分析管线自校验：安装 EditorProfiler → 采集嵌套探针 → 导出火焰图产物。
/// 保证 ABILITYKIT_MOBA_PROFILE=1 的冒烟采样路径（MobaConsoleProfiling + 导出器投影工程）可用。
/// </summary>
public sealed class MobaConsoleProfilingTests
{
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
