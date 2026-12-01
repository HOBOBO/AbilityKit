using System;

namespace AbilityKit.Diagnostics
{
    /// <summary>
    /// 提供当前全局探针；替换注册不启动、停止或释放任何探针。
    /// </summary>
    public static class ProfilerHub
    {
        private static volatile IProfiler _instance = NullProfiler.Instance;

        /// <summary>
        /// 无锁读取当前探针；需要让多次操作使用同一实例时，应先保存此引用。
        /// </summary>
        public static IProfiler Current => _instance;

        /// <summary>
        /// 是否启用
        /// </summary>
        public static bool IsEnabled => Current.IsEnabled;

        /// <summary>
        /// 当前注册的 EditorProfiler 是否允许采集，不等同于会话是否启动。
        /// </summary>
        public static bool IsCollecting => GetEditorProfiler()?.IsCollecting == true;

        /// <summary>
        /// 向读取方发布新的探针引用；传入空值时恢复空探针，已取得的引用不变。
        /// </summary>
        public static void SetProfiler(IProfiler profiler)
        {
            _instance = profiler ?? NullProfiler.Instance;
        }

        /// <summary>
        /// 获取编辑器探针（如果需要）
        /// </summary>
        public static EditorProfiler GetEditorProfiler()
        {
            return Current as EditorProfiler;
        }

        /// <summary>
        /// 当当前 Profiler 支持开发期诊断选项时应用配置。
        /// </summary>
        public static void Configure(ProfilerOptions options)
        {
            GetEditorProfiler()?.Configure(options);
        }

        /// <summary>
        /// Starts the registered EditorProfiler session when the optional diagnostics package is
        /// installed. Calling this while another profiler is registered is a no-op.
        /// </summary>
        public static void Start()
        {
            GetEditorProfiler()?.Start();
        }

        /// <summary>
        /// Stops the registered EditorProfiler session.
        /// </summary>
        public static void Stop()
        {
            GetEditorProfiler()?.Stop();
        }

        /// <summary>
        /// 注册用于治理和展示的稳定指标定义。
        /// </summary>
        public static void RegisterMetric(MetricDefinition metric)
        {
            GetEditorProfiler()?.RegisterMetric(metric);
        }

        /// <summary>
        /// 配置耗时阈值规则。
        /// </summary>
        public static void ConfigureDurationThreshold(string name, double warningMilliseconds, double errorMilliseconds = 0d)
        {
            GetEditorProfiler()?.ConfigureDurationThreshold(name, warningMilliseconds, errorMilliseconds);
        }

        /// <summary>
        /// 配置滚动频率阈值规则。
        /// </summary>
        public static void ConfigureRateThreshold(string name, long warningPerSecond, long errorPerSecond = 0L)
        {
            GetEditorProfiler()?.ConfigureRateThreshold(name, warningPerSecond, errorPerSecond);
        }

        /// <summary>
        /// 写入一条通用诊断事件。
        /// </summary>
        public static void EmitEvent(DiagnosticSeverity severity, string category, string name, string message, double value = 0d, double threshold = 0d)
        {
            GetEditorProfiler()?.EmitEvent(severity, category, name, message, value, threshold);
        }

        /// <summary>
        /// 保存当前会话的轻量摘要。
        /// </summary>
        public static DiagnosticsSessionRecord SaveSession(string label = null)
        {
            var profiler = GetEditorProfiler();
            return profiler == null ? default : profiler.SaveSession(label);
        }

        /// <summary>
        /// 开始采样
        /// </summary>
        public static ProbeToken Begin(string name) => Current.Begin(name);

        /// <summary>
        /// 开始携带关联上下文 ID 的采样（用于与 Trace / 分析工件关联）。
        /// </summary>
        public static ProbeToken Begin(string name, long contextId) => Current.Begin(name, contextId);

        /// <summary>
        /// 声明当前逻辑帧号（供时间线导出标注帧轴；仅 EditorProfiler 支持）。
        /// </summary>
        public static void SetFrame(long frame) => GetEditorProfiler()?.SetFrame(frame);

        /// <summary>
        /// 记录耗时
        /// </summary>
        public static void Record(string name, long nanoseconds) => Current.Record(name, nanoseconds);

        /// <summary>
        /// 递增计数器
        /// </summary>
        public static void Increment(string counter) => Current.Increment(counter);

        /// <summary>
        /// 添加计数器
        /// </summary>
        public static void Add(string counter, long value) => Current.Add(counter, value);

        /// <summary>
        /// 设置 Gauge 指标
        /// </summary>
        public static void SetGauge(string name, long value) => Current.SetGauge(name, value);

        /// <summary>
        /// 记录样本
        /// </summary>
        public static void Sample(string name, double value) => Current.Sample(name, value);
    }

    /// <summary>
    /// 静态采样扩展
    /// </summary>
    public static class StaticSampling
    {
        /// <summary>
        /// 使用 using 块进行采样
        /// </summary>
        public static IDisposable Sample(string name) => ProfilerHub.Begin(name).ToScope();
    }
}
