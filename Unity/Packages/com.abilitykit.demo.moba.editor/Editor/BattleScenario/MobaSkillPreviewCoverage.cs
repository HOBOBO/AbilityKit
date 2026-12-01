#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.BattleScenario;
using Newtonsoft.Json;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// 读取已人工核对的用例表现证据，只用于预览待办筛选，不替代测试门禁。
    /// </summary>
    internal sealed class MobaSkillPreviewCoverage
    {
        internal const string FileName = "skill-preview-coverage.json";
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

        private sealed class Document
        {
            public int SchemaVersion { get; set; }
            public Entry[] Entries { get; set; }
        }

        private sealed class Entry
        {
            public string CaseId { get; set; }
            public string SourceSha256 { get; set; }
            public string Covered { get; set; }
            public string Pending { get; set; }
            public string Evidence { get; set; }
        }

        internal readonly struct Status
        {
            internal readonly string Label;
            internal readonly string Details;
            internal readonly bool CanSkip;

            internal Status(string label, string details, bool canSkip = false)
            {
                Label = label;
                Details = details;
                CanSkip = canSkip;
            }
        }

        internal static MobaSkillPreviewCoverage Load(string directory, out string error)
        {
            error = null;
            var index = new MobaSkillPreviewCoverage();
            try
            {
                var path = Path.Combine(directory, FileName);
                if (!File.Exists(path)) return index;
                var document = JsonConvert.DeserializeObject<Document>(File.ReadAllText(path));
                if (document?.SchemaVersion != 1 || document.Entries == null)
                    throw new InvalidDataException("不支持的覆盖索引格式。");
                foreach (var entry in document.Entries)
                {
                    if (string.IsNullOrWhiteSpace(entry?.CaseId) || string.IsNullOrWhiteSpace(entry.Covered) ||
                        string.IsNullOrWhiteSpace(entry.Evidence) || !IsSha256(entry.SourceSha256) ||
                        !index._entries.TryAdd(entry.CaseId, entry))
                        throw new InvalidDataException($"覆盖记录无效或用例重复：{entry?.CaseId ?? "(无 ID)"}。");
                }
            }
            catch (Exception failure) when (IsReadFailure(failure))
            {
                index._entries.Clear();
                error = $"未应用技能覆盖索引：{failure.Message}";
            }
            return index;
        }

        internal Status Evaluate(string path, string caseId)
        {
            if (string.IsNullOrEmpty(caseId) || !_entries.TryGetValue(caseId, out var entry))
                return new Status("未登记", "没有已核对的表现覆盖记录；先查历史证据，不表示技能尚未实现。");
            var covered = $"已覆盖：{entry.Covered}\n证据：{entry.Evidence}";
            if (!string.IsNullOrWhiteSpace(entry.Pending)) covered += $"\n待处理：{entry.Pending}";
            try
            {
                if (!string.Equals(entry.SourceSha256, ComputeSourceSha256(path), StringComparison.OrdinalIgnoreCase))
                    return new Status("场景已变更", $"用例或关联场景和登记基线不同。\n历史{covered}");
            }
            catch (Exception failure) when (IsReadFailure(failure))
            {
                return new Status("基线不可读", $"{failure.Message}\n历史{covered}");
            }
            return string.IsNullOrWhiteSpace(entry.Pending)
                ? new Status("已覆盖", covered, canSkip: true)
                : new Status("待补分支", covered);
        }

        /// <summary>
        /// 对已保存用例及其关联场景计算文本指纹，忽略跨平台的换行差异。
        /// </summary>
        internal static string ComputeSourceSha256(string path)
        {
            var source = File.ReadAllText(path);
            var document = BattleScenarioCodec.Parse(source);
            var scene = string.IsNullOrWhiteSpace(document.ScenarioRef) ? "" :
                File.ReadAllText(BattleScenarioCodec.ResolveScenePath(path, document.ScenarioRef));
            using var hash = SHA256.Create();
            var text = source.Replace("\r\n", "\n") + "\0" + scene.Replace("\r\n", "\n");
            return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
        }

        private static bool IsSha256(string hash)
        {
            if (hash == null || hash.Length != 64) return false;
            foreach (var character in hash)
                if (!Uri.IsHexDigit(character)) return false;
            return true;
        }

        private static bool IsReadFailure(Exception error) => error is IOException or UnauthorizedAccessException or
            ArgumentException or JsonException or InvalidOperationException or FormatException or InvalidDataException;
    }
}
#endif
