#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.BattleScenario.Editor;
using Newtonsoft.Json;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// 将英雄展示的代表章节和可选分支解析为预览库中的现有用例。
    /// </summary>
    internal static class MobaHeroShowcaseCatalog
    {
        internal const string FileName = "hero-showcases.json";
        private static readonly string[] ChapterKeys = { "basic-attack", "passive", "q", "w", "e", "r" };
        private static readonly string[] ChapterLabels = { "普攻", "被动", "Q", "W", "E", "R" };

        internal sealed class Hero
        {
            internal string Id { get; }
            internal string Label { get; }
            internal IReadOnlyList<Chapter> Chapters { get; }

            internal Hero(string id, string label, Chapter[] chapters) => (Id, Label, Chapters) = (id, label, chapters);
        }

        internal sealed class Chapter
        {
            internal string Label { get; }
            internal BattleScenarioCaseEntry Main { get; }
            internal IReadOnlyList<BattleScenarioCaseEntry> Variants { get; }

            internal Chapter(string label, BattleScenarioCaseEntry main, BattleScenarioCaseEntry[] variants) =>
                (Label, Main, Variants) = (label, main, variants);
        }

        private sealed class Document
        {
            public int SchemaVersion { get; set; }
            public HeroSource[] Heroes { get; set; }
        }

        private sealed class HeroSource
        {
            public string Id { get; set; }
            public string Label { get; set; }
            public string[] Chapters { get; set; }
        }

        /// <summary>
        /// 加载清单；无效引用不影响原有单技能列表，也不会静默展示其它用例。
        /// </summary>
        internal static Hero[] Load(string directory, IReadOnlyList<BattleScenarioCaseEntry> entries, out string error)
        {
            error = null;
            var path = Path.Combine(directory, FileName);
            if (!File.Exists(path)) return Array.Empty<Hero>();
            try
            {
                var document = JsonConvert.DeserializeObject<Document>(File.ReadAllText(path));
                if (document?.SchemaVersion != 1 || document.Heroes == null || document.Heroes.Length == 0)
                    throw new InvalidDataException("不支持的英雄展示清单格式。");
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var heroes = new List<Hero>();
                foreach (var source in document.Heroes)
                {
                    if (string.IsNullOrWhiteSpace(source?.Id) || string.IsNullOrWhiteSpace(source.Label) ||
                        source.Chapters?.Length != ChapterKeys.Length || !seen.Add(source.Id))
                        throw new InvalidDataException($"英雄展示条目无效或重复：{source?.Id ?? "(无 ID)"}。");

                    var cases = entries.Where(entry => entry.Tags.Contains("skill-presentation") &&
                        entry.Tags.Contains(source.Id) && !string.IsNullOrEmpty(entry.CaseId)).ToArray();
                    var chapters = new Chapter[ChapterKeys.Length];
                    for (var index = 0; index < chapters.Length; index++)
                    {
                        var prefix = source.Id + "-" + ChapterKeys[index];
                        var matches = cases.Where(entry => entry.CaseId == prefix ||
                            entry.CaseId.StartsWith(prefix + "-", StringComparison.Ordinal)).ToArray();
                        var caseId = source.Chapters[index];
                        var main = matches.Where(entry => entry.CaseId == caseId).ToArray();
                        if (main.Length != 1)
                            throw new InvalidDataException($"{source.Label} · {ChapterLabels[index]} 引用缺失或有歧义：{caseId}。");
                        var variants = matches.Where(entry => entry.Path != main[0].Path)
                            .OrderBy(entry => entry.CaseId, StringComparer.Ordinal).ToArray();
                        chapters[index] = new Chapter(ChapterLabels[index], main[0], variants);
                    }
                    heroes.Add(new Hero(source.Id, source.Label, chapters));
                }
                return heroes.ToArray();
            }
            catch (Exception failure) when (failure is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
            {
                error = failure.Message;
                return Array.Empty<Hero>();
            }
        }
    }
}
#endif
