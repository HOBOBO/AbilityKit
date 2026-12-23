using System.Linq;
using System.Threading;
using AbilityKit.Diagnostics;
using Xunit;

namespace AbilityKit.Diagnostics.Tests;

/// <summary>
/// 时间线 span 环形缓冲（L2 时间维度 + L3 关联上下文）契约：
/// 完成/外部测量都进缓冲、帧号与 ContextId 正确透传、环形覆盖最旧记录并计数丢弃。
/// </summary>
public sealed class SpanLogTests
{
    [Fact]
    public void FlushPending_drains_completed_batches_without_closing_the_outer_scope()
    {
        var profiler = new EditorProfiler();
        profiler.Start();
        using (profiler.Begin("outer").ToScope())
        {
            for (var batch = 0; batch < 3; batch++)
            {
                for (var index = 0; index < 128; index++)
                {
                    using var inner = profiler.Begin("inner").ToScope();
                    profiler.Increment("work");
                }
                profiler.FlushPending();
            }
        }
        profiler.Stop();
        var snapshot = profiler.GetSnapshot();
        Assert.Equal(385, snapshot.Spans.Count);
        Assert.Equal("outer", snapshot.Spans.Last().Name);
        Assert.Equal(0L, snapshot.SpansDropped);
        Assert.Equal(0L, snapshot.MetricOperationsDropped);
    }

    [Fact]
    public void Completed_scopes_are_recorded_with_context_and_frame()
    {
        var profiler = new EditorProfiler();
        profiler.Start();

        profiler.SetFrame(41);
        using (profiler.Begin("world.tick", 1234L).ToScope())
        {
            using (profiler.Begin("moba.effect.action", 5678L).ToScope()) { }
        }
        profiler.Stop();

        var snapshot = profiler.GetSnapshot();
        Assert.Equal(2, snapshot.Spans.Count);

        var action = snapshot.Spans.First(s => s.Name == "moba.effect.action");
        Assert.Equal(5678L, action.ContextId);
        Assert.Equal(41, action.Frame);
        Assert.True(action.DurationNanoseconds >= 0L);

        var tick = snapshot.Spans.First(s => s.Name == "world.tick");
        Assert.Equal(1234L, tick.ContextId);
        Assert.True(tick.DurationNanoseconds >= action.DurationNanoseconds, "外层作用域时长应不小于内层");
    }

    [Fact]
    public void External_record_adds_span_with_synthesized_start()
    {
        var profiler = new EditorProfiler();
        profiler.Start();

        profiler.SetFrame(7);
        profiler.Record("moba.damage.pipeline", 2_500_000L);
        profiler.Stop();

        var snapshot = profiler.GetSnapshot();
        var span = Assert.Single(snapshot.Spans);
        Assert.Equal("moba.damage.pipeline", span.Name);
        Assert.Equal(2_500_000L, span.DurationNanoseconds);
        Assert.Equal(7, span.Frame);
        Assert.Equal(0L, span.ContextId);
    }

    [Fact]
    public void Ring_buffer_overwrites_oldest_and_counts_dropped()
    {
        var profiler = new EditorProfiler();
        profiler.Configure(new ProfilerOptions { Enabled = true, MaxSpanEvents = 2 });
        profiler.Start();

        foreach (var index in new[] { 1, 2, 3, 4, 5 })
        {
            using (profiler.Begin("span." + index).ToScope()) { }
        }
        profiler.Stop();

        var snapshot = profiler.GetSnapshot();
        Assert.Equal(2, snapshot.Spans.Count);
        Assert.Equal(3, snapshot.SpansDropped);
        Assert.Equal("span.4", snapshot.Spans[0].Name);
        Assert.Equal("span.5", snapshot.Spans[1].Name);
    }

    [Fact]
    public void Zero_capacity_disables_span_log()
    {
        var profiler = new EditorProfiler();
        profiler.Configure(new ProfilerOptions { Enabled = true, MaxSpanEvents = 0 });
        profiler.Start();

        using (profiler.Begin("no.span").ToScope()) { }
        profiler.Stop();

        var snapshot = profiler.GetSnapshot();
        Assert.Empty(snapshot.Spans);
    }

    [Fact]
    public void Clear_discards_pending_thread_local_spans()
    {
        var profiler = new EditorProfiler();
        profiler.Start();
        profiler.Record("pending.span", 1_000_000L);

        profiler.Clear();

        Assert.Empty(profiler.GetSnapshot().Spans);
        Assert.Equal(0L, profiler.GetSnapshot().SpansDropped);
    }

    [Fact]
    public void Concurrent_span_writes_are_merged_from_thread_local_buffers()
    {
        var profiler = new EditorProfiler();
        profiler.Start();

        var workers = Enumerable.Range(0, 4).Select(worker => new Thread(() =>
        {
            for (var index = 0; index < 100; index++)
            {
                profiler.Record($"worker.{worker}", 1_000L);
            }
        })).ToArray();
        foreach (var worker in workers)
        {
            worker.Start();
        }
        foreach (var worker in workers)
        {
            worker.Join();
        }

        var snapshot = profiler.GetSnapshot();
        Assert.Equal(400, snapshot.Spans.Count);
        Assert.Equal(0L, snapshot.SpansDropped);
    }

    [Fact]
    public void Stop_racing_with_completion_keeps_measurements_and_spans_consistent()
    {
        var profiler = new EditorProfiler();
        profiler.Start();
        using var ready = new Barrier(2);
        var tokens = Enumerable.Range(1, 64).Select(id => profiler.Begin("span.stop", id)).ToArray();
        var worker = new Thread(() =>
        {
            ready.SignalAndWait();
            foreach (var token in tokens.Reverse())
            {
                profiler.Complete(token);
            }
        });
        worker.Start();
        ready.SignalAndWait();
        profiler.Stop();
        worker.Join();

        var stopped = profiler.GetSnapshot();
        var measurements = stopped.Durations.TryGetValue("span.stop", out var summary) ? summary.Count : 0L;
        Assert.Equal(measurements, stopped.Spans.Count);

        profiler.Start();
        Assert.Empty(profiler.GetSnapshot().Spans);
        Assert.Empty(profiler.GetDurationSummaries());
    }
}
