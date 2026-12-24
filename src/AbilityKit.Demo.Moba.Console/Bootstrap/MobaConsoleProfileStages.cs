using System.Diagnostics;
using System.Text.Json;
using AbilityKit.Diagnostics;
using AbilityKit.Demo.Moba.Services;

namespace AbilityKit.Demo.Moba.Console;

public sealed partial class MobaConsoleProfileSession
{
    private const int MaxSamples = 65536;
    private readonly List<StageSample> _samples = new(MaxSamples);
    private ThreadStage.Receiver? _receive;
    private int _frame;
    private readonly int _warmup = int.TryParse(Environment.GetEnvironmentVariable("ABILITYKIT_MOBA_PROFILE_WARMUP"),
        out var count) && count >= 0 ? count : 0;
    private int _dropped;
    private int _attempt;
    private string? _currentStage;

    private readonly record struct StageSample(string Stage, string? ParentStage, int Attempt, int Frame, int ThreadId,
        double ElapsedMs, long? AllocatedBytes);

    internal StageScope BeginTick(int frame)
    {
        _frame = frame;
        _profiler.FlushPending();
        ProfilerHub.SetFrame(frame);
        _attempt++;
        return Measure("moba.host.tick", frame);
    }

    internal StageScope Measure(string stage, int frame = 0) => new(this, stage, frame);

    private void Receive(string name, string? parent, long ticks, long bytes)
    {
        if (_samples.Count >= MaxSamples)
        {
            _dropped++;
            return;
        }
        var runtime = _currentStage is "moba.simulation.runtime" or "moba.host.flow";
        _samples.Add(new StageSample(name, parent, runtime ? _attempt : 0, runtime ? _frame : 0,
            Environment.CurrentManagedThreadId, ticks * 1000d / Stopwatch.Frequency, bytes));
    }

    internal readonly struct StageScope : IDisposable
    {
        private readonly MobaConsoleProfileSession _owner;
        private readonly ProbeScope _probe;
        private readonly ThreadStage _binding;
        private readonly string _stage;
        private readonly string? _parentStage;
        private readonly int _frame;
        private readonly int _thread;
        private readonly long _bytes;
        private readonly long _start;

        internal StageScope(MobaConsoleProfileSession owner, string stage, int frame)
        {
            _owner = owner;
            _stage = stage;
            _frame = frame;
            _thread = Environment.CurrentManagedThreadId;
            _probe = ProfilerHub.Begin(stage).ToScope();
            _parentStage = owner._currentStage;
            owner._currentStage = stage;
            if (stage is "moba.config.database" or "moba.config.triggerPlans" or "moba.simulation.runtime" or "moba.host.flow")
                _binding = ThreadStage.Bind(stage, owner._receive ??= owner.Receive);
            _bytes = GC.GetAllocatedBytesForCurrentThread();
            _start = Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            var elapsed = Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - _bytes;
            _binding.Dispose();
            _owner._currentStage = _parentStage;
            _probe.Dispose();
            if (_owner._samples.Count == MaxSamples)
            {
                _owner._dropped++;
                return;
            }
            _owner._samples.Add(new StageSample(_stage, _parentStage, _frame == 0 ? 0 : _owner._attempt, _frame, _thread,
                elapsed, _thread == Environment.CurrentManagedThreadId && allocated >= 0 ? allocated : null));
        }
    }

    private string Window(int attempt) => attempt == 0 ? "lifecycle" : attempt == 1 ? "first" :
        attempt - 1 <= _warmup ? "warmup" : "measured";

    private void WriteStages(string path, ProfilerSnapshot snapshot)
    {
        var summary = _samples.GroupBy(sample => new { sample.Stage, sample.ParentStage, Window = Window(sample.Attempt) })
            .Select(group =>
            {
                var times = group.Select(sample => sample.ElapsedMs).Order().ToArray();
                double Percentile(double fraction) => times[(int)Math.Ceiling(times.Length * fraction) - 1];
                long? bytes = group.All(sample => sample.AllocatedBytes.HasValue)
                    ? group.Sum(sample => sample.AllocatedBytes!.Value) : null;
                return new
                {
                    group.Key.Stage, group.Key.ParentStage, group.Key.Window, Hits = times.Length, TotalMs = times.Sum(),
                    MeanMs = times.Average(), P50Ms = Percentile(.50), P95Ms = Percentile(.95),
                    P99Ms = Percentile(.99), MaxMs = times[^1], AllocatedBytes = bytes,
                    BytesPerCall = bytes / (double)times.Length
                };
            }).ToArray();
        var systems = summary.Where(row => row.Window == "measured" && row.Stage.StartsWith("world.system.", StringComparison.Ordinal)).ToArray();
        var measuredTicks = _samples.Count(sample => sample.Stage == "moba.host.tick" && Window(sample.Attempt) == "measured");
        using var stream = File.Create(path);
        JsonSerializer.Serialize(stream, new
        {
            SchemaVersion = 1, snapshot.SessionId, Runtime = Environment.Version.ToString(),
            Detail = MobaPerformanceProfiling.DetailMarkers, WarmupAfterFirst = _warmup,
            Attempts = _attempt, SamplesDropped = _dropped, snapshot.SpansDropped,
            snapshot.MetricOperationsDropped, Summary = summary, Samples = _samples,
            SystemRanking = new
            {
                MeasuredTicks = measuredTicks,
                ByTotalMs = systems.OrderByDescending(row => row.TotalMs),
                ByAllocatedBytes = systems.OrderByDescending(row => row.AllocatedBytes),
                ByHits = systems.OrderByDescending(row => row.Hits)
            }
        }, JsonSerializerOptions.Web);
    }
}
