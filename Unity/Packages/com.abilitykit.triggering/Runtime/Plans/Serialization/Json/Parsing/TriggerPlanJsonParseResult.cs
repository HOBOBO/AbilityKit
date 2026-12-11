using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Runtime.Plan.Json
{
    /// <summary>
    /// 表示解析器识别出的输入文档类型。
    /// </summary>
    public enum TriggerPlanJsonFormat
    {
        /// <summary>
        /// 尚不能识别输入结构或格式。
        /// </summary>
        Unknown = 0,
        /// <summary>
        /// 可以转换为运行时数据库描述的已聚合格式。
        /// </summary>
        Runtime = 1,
        /// <summary>
        /// 需要先规范化为运行时描述的编写格式。
        /// </summary>
        Source = 2
    }

    /// <summary>
    /// 区分解析信息、可继续警告与解析错误。
    /// </summary>
    public enum TriggerPlanJsonDiagnosticSeverity
    {
        /// <summary>
        /// 记录辅助定位的信息。
        /// </summary>
        Info = 0,
        /// <summary>
        /// 报告通常可继续、但严格设置可以拒绝的问题。
        /// </summary>
        Warning = 1,
        /// <summary>
        /// 报告解析或转换无法接受的问题。
        /// </summary>
        Error = 2
    }

    /// <summary>
    /// 携带解析问题的来源、路径与严重度，便于目录加载器归档。
    /// </summary>
    public readonly struct TriggerPlanJsonDiagnostic
    {
        /// <summary>
        /// 记录解析器选择的诊断等级。
        /// </summary>
        public readonly TriggerPlanJsonDiagnosticSeverity Severity;
        /// <summary>
        /// 发生问题的逻辑输入名称，可为空。
        /// </summary>
        public readonly string SourceName;
        /// <summary>
        /// 指向文档中的问题位置，不是宿主资源路径。
        /// </summary>
        public readonly string Path;
        /// <summary>
        /// 面向调用方的诊断说明。
        /// </summary>
        public readonly string Message;
        /// <summary>
        /// 如有底层异常，保留其引用供排查。
        /// </summary>
        public readonly Exception Exception;

        /// <summary>
        /// 创建单条诊断，不修改文档或抛出传入的异常。
        /// </summary>
        public TriggerPlanJsonDiagnostic(
            TriggerPlanJsonDiagnosticSeverity severity,
            string message,
            string sourceName = null,
            string path = null,
            Exception exception = null)
        {
            Severity = severity;
            SourceName = sourceName;
            Path = path;
            Message = message;
            Exception = exception;
        }

        /// <summary>
        /// 把诊断来源、路径与内容组织为可读文本。
        /// </summary>
        public override string ToString()
        {
            var location = string.IsNullOrEmpty(SourceName) ? string.Empty : SourceName;
            if (!string.IsNullOrEmpty(Path))
            {
                location = string.IsNullOrEmpty(location) ? Path : location + ":" + Path;
            }

            return string.IsNullOrEmpty(location)
                ? $"[{Severity}] {Message}"
                : $"[{Severity}] {location}: {Message}";
        }
    }

    /// <summary>
    /// 控制输入识别和警告处理的解析设置。
    /// </summary>
    public sealed class TriggerPlanJsonParseOptions
    {
        /// <summary>
        /// 决定是否拒绝仅靠结构推断出的源格式。
        /// </summary>
        public bool RequireExplicitSourceFormat { get; set; }
        /// <summary>
        /// 决定警告是否影响解析成功状态。
        /// </summary>
        public bool TreatWarningsAsErrors { get; set; }

        /// <summary>
        /// 读取时没有提供显式选项所使用的设置。
        /// </summary>
        public static TriggerPlanJsonParseOptions Default { get; } = new TriggerPlanJsonParseOptions();
    }

    /// <summary>
    /// 保存文档格式、转换后的数据与诊断，供上层决定是否发布结果。
    /// </summary>
    internal sealed class TriggerPlanJsonParseResult
    {
        private readonly List<TriggerPlanJsonDiagnostic> _diagnostics;

        public TriggerPlanJsonParseResult(
            bool success,
            TriggerPlanJsonFormat format,
            TriggerPlanJsonDatabase.TriggerPlanDatabaseDto dto,
            List<TriggerPlanJsonDiagnostic> diagnostics)
        {
            Success = success;
            Format = format;
            Dto = dto;
            _diagnostics = diagnostics ?? new List<TriggerPlanJsonDiagnostic>();
        }

        public bool Success { get; }

        public TriggerPlanJsonFormat Format { get; }

        public TriggerPlanJsonDatabase.TriggerPlanDatabaseDto Dto { get; }

        public IReadOnlyList<TriggerPlanJsonDiagnostic> Diagnostics => _diagnostics;

        public TriggerPlanJsonDiagnostic FirstError
        {
            get
            {
                for (int i = 0; i < _diagnostics.Count; i++)
                {
                    if (_diagnostics[i].Severity == TriggerPlanJsonDiagnosticSeverity.Error)
                    {
                        return _diagnostics[i];
                    }
                }

                return default;
            }
        }
    }
}
