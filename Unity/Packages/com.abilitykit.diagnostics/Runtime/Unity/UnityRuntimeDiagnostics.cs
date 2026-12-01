using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Profiling;

namespace AbilityKit.Diagnostics
{
    /// <summary>
    /// 将帧耗时和托管内存采样写入当前诊断探针，由 Unity 主线程的宿主显式调用。
    /// </summary>
    public static class UnityRuntimeDiagnostics
    {
        private const string DeltaMetric = "unity.frame.delta_ms";
        private const string UnscaledDeltaMetric = "unity.frame.unscaled_delta_ms";
        private const string FrameMetric = "unity.frame.index";
        private const string MemoryMetric = "unity.memory.gc_allocated_bytes";
        private static readonly ConditionalWeakTable<EditorProfiler, object> RegisteredProfilers = new();
        private static readonly object RegistrationMarker = new();
        private static long _frameIndex;

        /// <summary>
        /// 向当前 EditorProfiler 注册标准 Unity 指标定义，每个实例仅注册一次；其他探针不处理。
        /// </summary>
        public static void RegisterMetrics()
        {
            RegisterMetrics(ProfilerHub.Current as EditorProfiler);
        }

        private static void RegisterMetrics(EditorProfiler profiler)
        {
            if (profiler == null || RegisteredProfilers.TryGetValue(profiler, out _))
            {
                return;
            }

            profiler.RegisterMetric(new MetricDefinition { Name = DeltaMetric, Category = "unity", Kind = MetricKind.Sample, Unit = "ms", Description = "Scaled frame delta time", Tags = new[] { "unity", "frame" } });
            profiler.RegisterMetric(new MetricDefinition { Name = UnscaledDeltaMetric, Category = "unity", Kind = MetricKind.Sample, Unit = "ms", Description = "Unscaled frame delta time", Tags = new[] { "unity", "frame" } });
            profiler.RegisterMetric(new MetricDefinition { Name = FrameMetric, Category = "unity", Kind = MetricKind.Gauge, Unit = "frame", Description = "Observed frame index", Tags = new[] { "unity", "frame" } });
            profiler.RegisterMetric(new MetricDefinition { Name = MemoryMetric, Category = "unity", Kind = MetricKind.Gauge, Unit = "bytes", Description = "Total managed memory reported by Unity profiler", Tags = new[] { "unity", "memory" } });
            RegisteredProfilers.Add(profiler, RegistrationMarker);
        }

        /// <summary>
        /// 在入口处取得已启用的探针后读取 Unity 帧时间和内存统计，并将整帧写入该实例。
        /// </summary>
        public static void CollectFrame()
        {
            var profiler = ProfilerHub.Current;
            if (!profiler.IsEnabled)
            {
                return;
            }

            CollectFrame(profiler, Time.deltaTime, Time.unscaledDeltaTime, Profiler.GetTotalAllocatedMemoryLong());
        }

        /// <summary>
        /// 将宿主提供的整帧数据写入入口捕获的探针；未启用时不写入，也不递增采样序号。
        /// </summary>
        /// <param name="deltaTime">缩放后的帧间隔，单位为秒。</param>
        /// <param name="unscaledDeltaTime">未缩放的帧间隔，单位为秒。</param>
        /// <param name="allocatedBytes">已分配内存的字节数；负值不写入内存指标。</param>
        public static void CollectFrame(float deltaTime, float unscaledDeltaTime, long allocatedBytes)
        {
            var profiler = ProfilerHub.Current;
            if (!profiler.IsEnabled)
            {
                return;
            }

            CollectFrame(profiler, deltaTime, unscaledDeltaTime, allocatedBytes);
        }

        private static void CollectFrame(IProfiler profiler, float deltaTime, float unscaledDeltaTime, long allocatedBytes)
        {
            RegisterMetrics(profiler as EditorProfiler);
            _frameIndex++;
            profiler.Sample(DeltaMetric, deltaTime * 1000d);
            profiler.Sample(UnscaledDeltaMetric, unscaledDeltaTime * 1000d);
            profiler.SetGauge(FrameMetric, _frameIndex);
            if (allocatedBytes >= 0L)
            {
                profiler.SetGauge(MemoryMetric, allocatedBytes);
            }
        }
    }
}
