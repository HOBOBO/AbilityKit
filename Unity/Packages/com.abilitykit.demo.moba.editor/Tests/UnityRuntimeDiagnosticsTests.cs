using System.Collections.Generic;
using AbilityKit.Diagnostics;
using NUnit.Framework;

namespace AbilityKit.Demo.Moba.Diagnostics.Tests
{
    /// <summary>
    /// 验证 Unity 诊断适配器切换探针时保留每个实例的指标定义。
    /// </summary>
    public sealed class UnityRuntimeDiagnosticsTests
    {
        private const string DeltaMetric = "unity.frame.delta_ms";
        private const string UnscaledDeltaMetric = "unity.frame.unscaled_delta_ms";
        private const string FrameMetric = "unity.frame.index";
        private const string MemoryMetric = "unity.memory.gc_allocated_bytes";

        /// <summary>
        /// 空探针不消耗注册机会，每个实例首次采样都获得标准定义，切回实例不覆盖自定义定义。
        /// </summary>
        [Test]
        public void CollectFrame_RegistersMetricsPerProfilerWithoutOverwritingPreviousDefinitions()
        {
            var previous = ProfilerHub.Current;
            var first = new EditorProfiler();
            var second = new EditorProfiler();
            try
            {
                ProfilerHub.SetProfiler(null);
                UnityRuntimeDiagnostics.RegisterMetrics();

                ProfilerHub.SetProfiler(first);
                first.Start();
                UnityRuntimeDiagnostics.CollectFrame(0.125f, 0.25f, -1);
                var firstSnapshot = first.GetSnapshot();
                Assert.That(firstSnapshot.Metrics[DeltaMetric].Unit, Is.EqualTo("ms"));
                Assert.That(firstSnapshot.Samples[UnscaledDeltaMetric], Is.EqualTo(new[] { 250d }));
                Assert.That(firstSnapshot.Metrics[MemoryMetric].Unit, Is.EqualTo("bytes"));
                Assert.That(firstSnapshot.Gauges.ContainsKey(MemoryMetric), Is.False);
                var firstFrame = firstSnapshot.Gauges[FrameMetric].Value;
                first.RegisterMetric(new MetricDefinition { Name = DeltaMetric, Kind = MetricKind.Sample, Unit = "custom" });

                ProfilerHub.SetProfiler(second);
                UnityRuntimeDiagnostics.CollectFrame(0.5f, 0.5f, 999);
                Assert.That(second.GetSnapshot().Gauges, Is.Empty);
                second.Start();
                UnityRuntimeDiagnostics.CollectFrame(0.25f, 0.5f, 1024);
                var secondSnapshot = second.GetSnapshot();
                Assert.That(secondSnapshot.Metrics[DeltaMetric].Unit, Is.EqualTo("ms"));
                Assert.That(secondSnapshot.Samples[DeltaMetric], Is.EqualTo(new[] { 250d }));
                Assert.That(secondSnapshot.Gauges[MemoryMetric].Value, Is.EqualTo(1024L));
                Assert.That(secondSnapshot.Gauges[FrameMetric].Value, Is.EqualTo(firstFrame + 1L));
                Assert.That(first.GetSnapshot().Samples[DeltaMetric], Is.EqualTo(new[] { 125d }));

                ProfilerHub.SetProfiler(first);
                UnityRuntimeDiagnostics.CollectFrame(0.5f, 0.5f, -1);
                firstSnapshot = first.GetSnapshot();
                Assert.That(firstSnapshot.Metrics[DeltaMetric].Unit, Is.EqualTo("custom"));
                Assert.That(firstSnapshot.Samples[DeltaMetric], Is.EqualTo(new[] { 125d, 500d }));
            }
            finally
            {
                first.Stop();
                second.Stop();
                ProfilerHub.SetProfiler(previous);
            }
        }

        /// <summary>
        /// 采样回调更换全局探针时，当前帧仍交给原实例，下一帧才使用新实例。
        /// </summary>
        [Test]
        public void CollectFrame_KeepsOneProfilerWhenTheGlobalRegistrationChangesMidFrame()
        {
            var previous = ProfilerHub.Current;
            var next = new RecordingProfiler();
            var first = new RecordingProfiler(next);
            var expectedMetrics = new[] { DeltaMetric, UnscaledDeltaMetric, FrameMetric, MemoryMetric };
            try
            {
                ProfilerHub.SetProfiler(first);
                UnityRuntimeDiagnostics.CollectFrame(0.125f, 0.25f, 1024);
                Assert.That(ProfilerHub.Current, Is.SameAs(next));
                Assert.That(first.Metrics, Is.EqualTo(expectedMetrics));
                Assert.That(next.Metrics, Is.Empty);

                UnityRuntimeDiagnostics.CollectFrame(0.125f, 0.25f, 1024);
                Assert.That(next.Metrics, Is.EqualTo(expectedMetrics));
            }
            finally
            {
                ProfilerHub.SetProfiler(previous);
            }
        }

        /// <summary>
        /// 记录帧指标调用，并可在收到第一项样本时切换全局探针。
        /// </summary>
        private sealed class RecordingProfiler : IProfiler
        {
            private readonly IProfiler _next;

            public RecordingProfiler(IProfiler next = null) => _next = next;

            public List<string> Metrics { get; } = new();
            public bool IsEnabled => true;
            public ProbeToken Begin(string name) => default;
            public ProbeToken Begin(string name, long contextId) => default;
            public void Complete(ProbeToken token) { }
            public void Record(string name, long nanoseconds) { }
            public void Increment(string counter) { }
            public void Add(string counter, long value) { }
            public void SetGauge(string name, long value) => Metrics.Add(name);

            public void Sample(string name, double value)
            {
                if (Metrics.Count == 0 && _next != null)
                {
                    ProfilerHub.SetProfiler(_next);
                }

                Metrics.Add(name);
            }
        }
    }
}
