using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Runtime.Plan.Json
{
    /// <summary>
    /// 控制批量文档读取时的严格度、表现构造和诊断收集。
    /// </summary>
    public sealed class TriggerPlanDirectoryLoadOptions
    {
        /// <summary>
        /// 控制单文件解析失败时是否中止目录装配。
        /// </summary>
        public bool ThrowOnFileParseError { get; set; }

        /// <summary>
        /// 要求源格式通过显式标记而不是结构推断来识别。
        /// </summary>
        public bool RequireExplicitSourceFormat { get; set; }

        /// <summary>
        /// 将读取阶段的警告按错误处理。
        /// </summary>
        public bool TreatWarningsAsErrors { get; set; }

        /// <summary>
        /// 转换表现描述时使用的可选工厂。
        /// </summary>
        public TriggerPlanJsonDatabase.ICueFactory CueFactory { get; set; }

        /// <summary>
        /// 供加载器追加解析诊断的可选集合。
        /// </summary>
        public IList<TriggerPlanJsonDiagnostic> Diagnostics { get; set; }

        /// <summary>
        /// 返回普通目录读取入口使用的缺省选项。
        /// </summary>
        public static TriggerPlanDirectoryLoadOptions Default { get; } = new TriggerPlanDirectoryLoadOptions();

        internal TriggerPlanJsonParseOptions ToParseOptions()
        {
            return new TriggerPlanJsonParseOptions
            {
                RequireExplicitSourceFormat = RequireExplicitSourceFormat,
                TreatWarningsAsErrors = TreatWarningsAsErrors
            };
        }

        internal void AddDiagnostic(TriggerPlanJsonDiagnostic diagnostic)
        {
            Diagnostics?.Add(diagnostic);
        }

        internal void AddDiagnostics(IEnumerable<TriggerPlanJsonDiagnostic> diagnostics)
        {
            if (Diagnostics == null || diagnostics == null)
            {
                return;
            }

            foreach (var diagnostic in diagnostics)
            {
                Diagnostics.Add(diagnostic);
            }
        }
    }
}
