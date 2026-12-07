using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.BattleScenario;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.EnvironmentModel;
using Newtonsoft.Json;
using UnityEngine;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// 工作台和预览共用的用例索引；被动由用例显式标注，不从英雄反推。
    /// </summary>
    internal sealed class MobaSkillPreviewIndex
    {
        internal const string PassiveBindingsFile = "passive-preview-bindings.json";
        private readonly Dictionary<(bool Passive, int Id), List<(BattleScenarioCaseEntry Entry, int Count)>> _matches = new();
        private string[] _versions;

        internal void Refresh(string directory)
        {
            try
            {
                var files = Directory.Exists(directory)
                    ? Directory.EnumerateFiles(directory, "*.battlescenario", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal)
                    : Enumerable.Empty<string>();
                var versions = files.Append(Path.Combine(directory, PassiveBindingsFile))
                    .Select(path => $"{path}:{File.GetLastWriteTimeUtc(path).Ticks}").ToArray();
                if (_versions != null && _versions.SequenceEqual(versions)) return;
                Rebuild(directory, BattleScenarioCaseEntry.ReadDirectory(directory));
                _versions = versions;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                _matches.Clear();
                _versions = null;
                Debug.LogWarning($"无法读取技能预览索引：{error.Message}");
            }
        }

        internal void Rebuild(string directory, IEnumerable<BattleScenarioCaseEntry> entries)
        {
            _matches.Clear();
            var path = Path.Combine(directory, PassiveBindingsFile);
            var bindings = new Dictionary<string, int[]>(StringComparer.Ordinal);
            try
            {
                if (File.Exists(path))
                    bindings = JsonConvert.DeserializeObject<Dictionary<string, int[]>>(File.ReadAllText(path)) ?? bindings;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is JsonException)
            {
                Debug.LogWarning($"无法读取被动预览绑定：{error.Message}");
            }
            foreach (var entry in entries.Where(entry => entry.Tags.Contains("skill-presentation")))
            {
                try
                {
                    var passive = entry.Tags.Contains("passive");
                    var ids = passive
                        ? (bindings.TryGetValue(entry.CaseId, out var bound) && bound != null
                            ? bound.Where(id => id > 0).Distinct().ToArray() : Array.Empty<int>())
                        : BattleScenarioCodec.Load(entry.Path).GetOrderedBlocks().OfType<AssertTraceBlock>()
                            .Where(trace => trace.Kind == "SkillCast" && trace.ConfigId > 0 && trace.MinCount > 0)
                            .Select(trace => trace.ConfigId).Distinct().ToArray();
                    foreach (var id in ids)
                    {
                        if (!_matches.TryGetValue((passive, id), out var matches))
                            _matches.Add((passive, id), matches = new());
                        matches.Add((entry, ids.Length));
                    }
                }
                catch (Exception error)
                {
                    Debug.LogWarning($"无法检查技能预览用例 {entry.Path}：{error.Message}");
                }
            }
        }

        internal int Count(int id, bool passive) => _matches.TryGetValue((passive, id), out var entries) ? entries.Count : 0;

        internal BattleScenarioCaseEntry[] Find(int id, bool passive) => _matches.TryGetValue((passive, id), out var entries)
            ? entries.OrderBy(match => match.Entry.Tags.Contains(MobaBattleScenarioCapture.FrameRollbackTag))
                .ThenBy(match => match.Count).ThenBy(match => match.Entry.CaseId.Length)
                .ThenBy(match => match.Entry.CaseId, StringComparer.Ordinal).ThenBy(match => match.Entry.Path, StringComparer.Ordinal)
                .Select(match => match.Entry).ToArray()
            : Array.Empty<BattleScenarioCaseEntry>();
    }
}
