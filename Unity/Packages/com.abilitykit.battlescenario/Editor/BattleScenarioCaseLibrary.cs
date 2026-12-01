#if UNITY_EDITOR
#nullable enable annotations
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 已保存用例的展示与查询元数据；运行和证据定位仍使用磁盘路径与原有标识。
    /// </summary>
    internal sealed class BattleScenarioCaseEntry
    {
        private readonly List<string> _terms = new List<string>();

        internal string Path { get; }
        internal string FileName { get; }
        internal string Source { get; }
        internal string Group { get; }
        internal string DirectoryPath => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;
        internal IReadOnlyList<string> Tags { get; private set; } = Array.Empty<string>();
        internal string CaseId { get; private set; } = string.Empty;
        internal string Label { get; private set; }
        internal string Metadata { get; private set; }
        internal string Tooltip { get; private set; }

        private BattleScenarioCaseEntry(string path, string source)
        {
            Path = path;
            FileName = System.IO.Path.GetFileNameWithoutExtension(path);
            Source = source.Replace('\\', '/');
            Group = System.IO.Path.GetDirectoryName(Source)?.Replace('\\', '/') ?? string.Empty;
            Label = Metadata = FileName;
            Tooltip = path;
            _terms.Add(FileName);
            _terms.Add(Source);
        }

        internal static BattleScenarioCaseEntry Read(string path, string source)
        {
            var entry = new BattleScenarioCaseEntry(path, source);
            try
            {
                var document = BattleScenarioCodec.Load(path);
                entry.CaseId = document.CaseId;
                if (!string.IsNullOrWhiteSpace(document.DisplayName)) entry.Label = document.DisplayName;
                entry._terms.AddRange(new[] { entry.Label, entry.CaseId });
                var titleSeparator = entry.Label.IndexOf('：');
                if (titleSeparator > 0)
                    entry._terms.Add(string.Concat(SplitQuery(entry.Label.Substring(0, titleSeparator))));
                entry._terms.AddRange(document.Tags);
                entry.Tags = document.Tags.ToArray();
                var tags = string.Join(" · ", document.Tags);
                entry.Metadata = tags.Length == 0 ? entry.FileName : $"{entry.FileName}  ·  {tags}";
                entry.Tooltip = $"{entry.Label}\n{entry.Path}\n用例 ID：{entry.CaseId}\n{tags}";
                try
                {
                    if (BattleScenarioEditorIntegration.SearchTerms != null)
                        entry._terms.AddRange(BattleScenarioEditorIntegration.SearchTerms(document));
                }
                catch (Exception error)
                {
                    entry.Tooltip += "\n项目搜索词不可用：" + error.Message;
                }
            }
            catch (Exception error)
            {
                entry.Label += "（读取失败）";
                entry.Tooltip += "\n" + error.Message;
            }
            return entry;
        }

        internal bool Matches(string[] query) => query.All(token => _terms.Any(term => !string.IsNullOrEmpty(term) &&
            (token.Length == 1 && char.IsLetter(token[0]) && token[0] <= 127
                ? term.Split(' ', '-', '_', '/', '.', '：').Contains(token, StringComparer.OrdinalIgnoreCase)
                : term.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)));

        internal static string[] SplitQuery(string search) => search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        internal static IEnumerable<BattleScenarioCaseEntry> ReadDirectory(string directory)
        {
            var root = new DirectoryInfo(directory);
            if (!root.Exists) yield break;
            foreach (var path in Directory.EnumerateFiles(root.FullName, "*.battlescenario", SearchOption.AllDirectories))
                yield return Read(path, System.IO.Path.Combine(root.Name, System.IO.Path.GetRelativePath(root.FullName, path)));
        }

        internal static IEnumerable<BattleScenarioCaseEntry> Filter(IEnumerable<BattleScenarioCaseEntry> entries, string search,
            string directory = "", string tag = "")
        {
            var query = SplitQuery(search);
            return entries.Where(entry => InDirectory(entry.DirectoryPath, directory) &&
                    (tag.Length == 0 || entry.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) && entry.Matches(query))
                .OrderBy(entry => entry.Group, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.FileName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Path, StringComparer.Ordinal);
        }

        private static bool InDirectory(string path, string directory) => directory.Length == 0 ||
            string.Equals(path, directory, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(directory + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 统一显示用例分组、中文主标题与辅助标识；调用方管理选择、滚动及执行动作。
    /// </summary>
    internal static class BattleScenarioCaseLibraryView
    {
        private static GUIStyle? _title;
        private static GUIStyle? _metadata;

        internal static string DrawSearch(string search)
        {
            GUILayout.Label(new GUIContent("搜索", "名称 / 英雄 / 技能槽位 / 标签 / 文件名或 ID"), GUILayout.Width(30));
            return EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField, GUILayout.MinWidth(0));
        }

        internal static bool DrawFilters(IReadOnlyList<BattleScenarioCaseEntry> entries, ref string directory, ref string tag)
        {
            var directories = entries.SelectMany(EnumerateGroups)
                .GroupBy(item => item.DirectoryPath, StringComparer.OrdinalIgnoreCase).Select(group => group.First())
                .OrderBy(item => item.Group, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.DirectoryPath, StringComparer.OrdinalIgnoreCase).ToArray();
            var tags = entries.SelectMany(entry => entry.Tags).Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToArray();
            var chosenDirectory = DrawFilter("目录", "全部目录", directory,
                directories.Select(item => item.DirectoryPath).ToArray(),
                directories.Select(item => string.IsNullOrEmpty(item.Group) ? item.DirectoryPath : item.Group.Replace('/', '／')).ToArray());
            var chosenTag = DrawFilter("标签", "全部标签", tag, tags, tags);
            if (chosenDirectory == directory && chosenTag == tag) return false;
            directory = chosenDirectory;
            tag = chosenTag;
            return true;
        }

        internal static IEnumerable<(string DirectoryPath, string Group)> EnumerateGroups(BattleScenarioCaseEntry entry)
        {
            var path = entry.DirectoryPath;
            var group = entry.Group;
            if (path.Length == 0) yield break;
            if (group.Length == 0)
            {
                yield return (path, path);
                yield break;
            }
            while (true)
            {
                yield return (path, group);
                var separator = group.LastIndexOf('/');
                if (separator < 0) yield break;
                path = System.IO.Path.GetDirectoryName(path) ?? string.Empty;
                if (path.Length == 0) yield break;
                group = group.Substring(0, separator);
            }
        }

        private static string DrawFilter(string label, string all, string selected, string[] values, string[] labels)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            GUILayout.Label(label, GUILayout.Width(30f));
            var index = Array.FindIndex(values, value => string.Equals(value, selected, StringComparison.OrdinalIgnoreCase)) + 1;
            var choice = EditorGUILayout.Popup(index, new[] { all }.Concat(labels).ToArray(), GUILayout.MinWidth(0f));
            return choice == 0 ? string.Empty : values[choice - 1];
        }

        internal static void DrawEntries(IReadOnlyList<BattleScenarioCaseEntry> visible, Action<BattleScenarioCaseEntry> drawRow)
        {
            if (visible.Count == 0)
                EditorGUILayout.LabelField("没有匹配的用例。", EditorStyles.wordWrappedMiniLabel);
            foreach (var group in visible.GroupBy(entry => entry.DirectoryPath, StringComparer.OrdinalIgnoreCase))
            {
                var name = group.First().Group;
                var label = name.Length == 0 ? System.IO.Path.GetFileName(group.Key) : name;
                EditorGUILayout.LabelField(new GUIContent($"{label}  ({group.Count()})", group.Key), EditorStyles.wordWrappedMiniLabel);
                foreach (var entry in group) drawRow(entry);
            }
        }

        internal static bool DrawRow(string title, string metadata, string tooltip, bool selected, bool multiSelect = false)
        {
            _title ??= new GUIStyle(EditorStyles.boldLabel) { clipping = TextClipping.Clip };
            _metadata ??= new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip };
            var rect = GUILayoutUtility.GetRect(0f, 1000f, 36f, 36f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                if (selected)
                {
                    var color = EditorGUIUtility.isProSkin ? new Color(0.24f, 0.49f, 0.8f, 0.22f) : new Color(0.13f, 0.39f, 0.75f, 0.16f);
                    EditorGUI.DrawRect(rect, color);
                    EditorGUI.DrawRect(new Rect(rect.x, rect.y, 2, rect.height), new Color(0.23f, 0.52f, 0.87f));
                }
                EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1, rect.width, 1), new Color(0.5f, 0.5f, 0.5f, 0.18f));
                if (multiSelect)
                    EditorStyles.toggle.Draw(new Rect(rect.x + 4, rect.y + 10, 16, 16), GUIContent.none, rect.Contains(Event.current.mousePosition), false, selected, false);
            }
            var inset = multiSelect ? 23 : 6;
            var width = Mathf.Max(0, rect.width - inset - 4);
            GUI.Label(new Rect(rect.x + inset, rect.y + 1, width, 18), new GUIContent(title, tooltip), _title);
            GUI.Label(new Rect(rect.x + inset, rect.y + 18, width, 16), new GUIContent(metadata, tooltip), _metadata);
            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }
    }
}
#endif
