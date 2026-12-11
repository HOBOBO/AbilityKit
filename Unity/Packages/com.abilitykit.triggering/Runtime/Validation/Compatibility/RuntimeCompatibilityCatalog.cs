using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Runtime.Compatibility;

namespace AbilityKit.Triggering.Validation
{
    /// <summary>
    /// 区分正式入口与不同阶段的兼容保留项。
    /// </summary>
    public enum ECompatibilityEntryStatus : byte
    {
        /// <summary>
        /// 列为正式使用范围的入口。
        /// </summary>
        Formal = 0,
        /// <summary>
        /// 为已有调用者保留的兼容入口。
        /// </summary>
        Compatibility = 1,
        /// <summary>
        /// 旧入口，列入后续退役候选。
        /// </summary>
        Legacy = 2,
        /// <summary>
        /// 已经废弃但仍保留的入口。
        /// </summary>
        Deprecated = 3,
    }

    /// <summary>
    /// 记录旧入口、替代入口、支持级别与移除条件。
    /// </summary>
    public readonly struct CompatibilityEntry
    {
        /// <summary>
        /// 用于匹配根目录扫描结果的入口路径。
        /// </summary>
        public readonly string EntryPath;
        /// <summary>
        /// 迁移时应使用的替代入口路径。
        /// </summary>
        public readonly string ReplacementPath;
        /// <summary>
        /// 该入口当前的正式或兼容状态。
        /// </summary>
        public readonly ECompatibilityEntryStatus Status;
        /// <summary>
        /// 允许移除前需满足的治理条件说明。
        /// </summary>
        public readonly string RemovalGate;

        /// <summary>
        /// 保存治理条目信息；不会移动或删除实际文件。
        /// </summary>
        public CompatibilityEntry(string entryPath, string replacementPath, ECompatibilityEntryStatus status, string removalGate)
        {
            EntryPath = entryPath;
            ReplacementPath = replacementPath;
            Status = status;
            RemovalGate = removalGate;
        }

        /// <summary>
        /// 仅当状态为旧入口或已废弃时纳入退役候选。
        /// </summary>
        public bool IsRemovalCandidate => Status == ECompatibilityEntryStatus.Deprecated || Status == ECompatibilityEntryStatus.Legacy;
    }

    /// <summary>
    /// 记录清单与扫描输入的一项不一致。
    /// </summary>
    public readonly struct RuntimeCompatibilityScanIssue
    {
        /// <summary>
        /// 用于匹配根目录扫描结果的入口路径。
        /// </summary>
        public readonly string EntryPath;
        /// <summary>
        /// 可供调用方稳定区分问题类别的诊断码。
        /// </summary>
        public readonly string Code;
        /// <summary>
        /// 说明当前入口与治理清单的差异。
        /// </summary>
        public readonly string Message;

        /// <summary>
        /// 创建带路径、诊断码和说明的单条问题。
        /// </summary>
        public RuntimeCompatibilityScanIssue(string entryPath, string code, string message)
        {
            EntryPath = entryPath;
            Code = code;
            Message = message;
        }
    }

    /// <summary>
    /// 根目录兼容清单核对的结果，不修改文件。
    /// </summary>
    public readonly struct RuntimeCompatibilityScanResult
    {
        private readonly RuntimeCompatibilityScanIssue[] _issues;

        /// <summary>
        /// 以给定问题数组构造扫描结果。
        /// </summary>
        public RuntimeCompatibilityScanResult(RuntimeCompatibilityScanIssue[] issues)
        {
            _issues = issues ?? Array.Empty<RuntimeCompatibilityScanIssue>();
        }

        /// <summary>
        /// 返回发现的兼容入口问题；未发现时为空列表。
        /// </summary>
        public IReadOnlyList<RuntimeCompatibilityScanIssue> Issues => _issues ?? Array.Empty<RuntimeCompatibilityScanIssue>();
        /// <summary>
        /// 没有兼容入口核对问题时为真。
        /// </summary>
        public bool IsValid => Issues.Count == 0;

        /// <summary>
        /// 将扫描问题转换为统一校验诊断并附加路径。
        /// </summary>
        public ValidationResult ToValidationResult(string path = "$.runtimeCompatibility")
        {
            var result = ValidationResult.Success;
            for (int i = 0; i < Issues.Count; i++)
            {
                var issue = Issues[i];
                result.AddWarning(issue.Code, issue.Message, $"{path}.{issue.EntryPath}");
            }

            return result;
        }
    }

    /// <summary>
    /// 为运行时根目录的兼容入口清单暴露查询与一致性扫描。
    /// </summary>
    public static class RuntimeCompatibilityCatalog
    {
        /// <summary>
        /// 兼容条目默认采用的移除门槛描述。
        /// </summary>
        public const string DefaultRemovalGate = RootRuntimeCompatibilityCatalog.DefaultRemovalGate;

        /// <summary>
        /// 当前运行时根入口的治理条目清单。
        /// </summary>
        public static IReadOnlyList<CompatibilityEntry> Entries => RootRuntimeCompatibilityCatalog.Entries;

        /// <summary>
        /// 按入口路径查找治理条目，不访问工作区文件。
        /// </summary>
        public static bool TryGetEntry(string entryPath, out CompatibilityEntry entry)
            => RootRuntimeCompatibilityCatalog.TryGetEntry(entryPath, out entry);

        /// <summary>
        /// 比较调用方提供的根入口文件名与登记清单，报告遗漏及过期登记。
        /// </summary>
        public static RuntimeCompatibilityScanResult ScanRootEntries(IEnumerable<string> rootRuntimeFileNames)
            => RootRuntimeCompatibilityCatalog.ScanRootEntries(rootRuntimeFileNames);
    }
}
