using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Explain;
using AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 索引固定发布目录中的可读镜像。缺表、坏表和重复行单独报告，不回退到旧 SO。
    /// </summary>
    internal sealed class MobaExplainPublishedContent
    {
        internal const string Package = "Packages/com.abilitykit.demo.moba.view.runtime/";
        internal const string Triggers = "ability/ability_trigger_plans";
        internal const string Flows = "moba/skill_flows";
        internal const string Luban = "luban/moba/";
        internal const string Heroes = Luban + "characters";
        internal const string Skills = Luban + "skills";
        internal const string Passives = Luban + "passive_skills";
        internal const string Presentation = Luban + "presentation_templates";
        internal const string Vfx = "vfx/vfx";
        internal const string Buffs = Luban + "buffs";
        internal const string Areas = Luban + "aoes";
        internal const string Projectiles = Luban + "projectiles";
        internal const string Launchers = Luban + "projectile_launchers";
        private static readonly string[] Tables = {
            Heroes, Skills, Passives, Luban + "attribute_templates", Luban + "models", Luban + "model_animations",
            Vfx, Presentation, Luban + "skill_level_tables", Luban + "skill_button_templates",
            Luban + "search_query_templates", Luban + "continuous_processes", Flows, Triggers,
            Buffs, Areas, Projectiles, Launchers
        };

        private readonly Dictionary<string, Dictionary<int, JObject>> _rows = new Dictionary<string, Dictionary<int, JObject>>();
        private readonly List<ExplainIssue> _issues = new List<ExplainIssue>();
        private readonly Dictionary<int, string> _rulePaths = new Dictionary<int, string>();
        private string[] _versions;
        private TriggerPlanJsonDatabase _plans;

        internal IReadOnlyList<ExplainIssue> Issues => _issues;

        internal bool TriggerPlansAvailable => _plans != null;

        internal IReadOnlyList<TriggerPlanJsonDatabase.Record> TriggerPlans =>
            _plans?.Records ?? Array.Empty<TriggerPlanJsonDatabase.Record>();

        internal static string PublishedPath(string table) => Package + "Resources/" + table + ".json";

        internal static string Absolute(string path) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", path));

        internal void Refresh()
        {
            var overlays = MobaTriggerPlanLoadProfile.Default.Entries.Where(entry => entry.IsDirectory)
                .SelectMany(entry =>
                {
                    var folder = Package + "Resources/" + entry.Path;
                    var absolute = Absolute(folder);
                    return Directory.Exists(absolute)
                        ? Directory.GetFiles(absolute, "*.json", SearchOption.AllDirectories)
                            .Select(path => folder + "/" + path.Substring(absolute.Length + 1).Replace('\\', '/'))
                        : Enumerable.Empty<string>();
                }).ToArray();
            var versions = Tables.Select(PublishedPath).Concat(overlays).Select(path =>
            {
                var file = new FileInfo(Absolute(path));
                return file.Exists ? $"{path}:{file.LastWriteTimeUtc.Ticks}:{file.Length}" : $"{path}:missing";
            }).ToArray();
            if (_versions != null && _versions.SequenceEqual(versions)) return;
            Load(table => File.ReadAllText(Absolute(PublishedPath(table))), overlays.Select(path =>
                path.Substring((Package + "Resources/").Length)), path => File.ReadAllText(Absolute(Package + "Resources/" + path)));
            _versions = versions;
        }

        internal void Load(Func<string, string> read, IEnumerable<string> overlays = null, Func<string, string> readOverlay = null)
        {
            _versions = null;
            _plans = null;
            _rows.Clear();
            _issues.Clear();
            _rulePaths.Clear();
            var source = new TriggerSnapshot();
            foreach (var table in Tables)
            {
                try
                {
                    var text = read(table);
                    var document = JToken.Parse(text);
                    var records = (table == Triggers ? document["Triggers"] : document) as JArray;
                    if (records == null) throw new InvalidDataException("缺少发布行数组。");
                    var key = table == Triggers ? "TriggerId" : "Id";
                    _rows.Add(table, records.Cast<JObject>().ToDictionary(row => row.Value<int>(key)));
                    if (table == Triggers) source.Texts.Add(MobaTriggerPlanLoadProfile.PublishedAggregatePath, text);
                }
                catch (Exception error) when (IsContentError(error))
                {
                    var issue = ExplainIssue.Create(ExplainSeverity.Error, $"发布数据不可读：{table}", error.Message);
                    issue.NavigateTo = NavigationTarget.OpenFile(PublishedPath(table));
                    _issues.Add(issue);
                }
            }
            var valid = source.Texts.ContainsKey(MobaTriggerPlanLoadProfile.PublishedAggregatePath);
            foreach (var relative in overlays ?? Enumerable.Empty<string>())
            {
                var path = Package + "Resources/" + relative;
                try
                {
                    var text = readOverlay(relative);
                    var row = JObject.Parse(text);
                    var id = row.Value<int>("id");
                    if (id <= 0) throw new InvalidDataException("缺少规则 ID。");
                    source.Texts.Add(relative, text);
                    source.Paths.Add(relative);
                    if (!_rows.TryGetValue(Triggers, out var rules)) _rows[Triggers] = rules = new Dictionary<int, JObject>();
                    rules[id] = row;
                    _rulePaths[id] = path;
                }
                catch (Exception error) when (IsContentError(error))
                {
                    valid = false;
                    var issue = ExplainIssue.Create(ExplainSeverity.Error, $"运行时规则不可读：{path}", error.Message);
                    issue.NavigateTo = NavigationTarget.OpenFile(path);
                    _issues.Add(issue);
                }
            }
            if (!valid) return;
            try
            {
                _plans = MobaTriggerPlanLoader.Load(source, MobaTriggerPlanLoadProfile.Default, cueFactory: null);
            }
            catch (Exception error) when (IsContentError(error))
            {
                var issue = ExplainIssue.Create(ExplainSeverity.Error, "生效触发计划不可读", error.Message);
                issue.NavigateTo = NavigationTarget.OpenFile(PublishedPath(Triggers));
                _issues.Add(issue);
            }
        }

        private static bool IsContentError(Exception error) => error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
            error is JsonException || error is ArgumentException || error is InvalidOperationException ||
            error is InvalidCastException || error is FormatException || error is OverflowException || error is NotSupportedException;

        /// <summary>
        /// 查询同一刷新批次中的生效计划，不以原始行补足无法解析的动作。
        /// </summary>
        internal bool TryGetTriggerPlan(int id, out TriggerPlanJsonDatabase.Record record)
        {
            record = default;
            return _plans != null && _plans.TryGetRecordByTriggerId(id, out record);
        }

        /// <summary>
        /// 将同一批次读取的文本和目录顺序交给运行时加载器，不再次读取资源。
        /// </summary>
        private sealed class TriggerSnapshot : IFileSystemTextLoader
        {
            internal readonly Dictionary<string, string> Texts = new Dictionary<string, string>(StringComparer.Ordinal);
            internal readonly List<string> Paths = new List<string>();

            public bool TryLoad(string id, out string text) => Texts.TryGetValue(id, out text);

            public IEnumerable<string> GetFiles(string directory, string pattern) => Paths.Where(path =>
                path.StartsWith(directory + "/", StringComparison.Ordinal) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        }

        internal string RulePath(int id) => _rulePaths.TryGetValue(id, out var path) ? path : null;

        internal IEnumerable<JObject> Rows(string table) => _rows.TryGetValue(table, out var rows)
            ? (IEnumerable<JObject>)rows.Values : Array.Empty<JObject>();

        internal JObject Find(string table, int id) => _rows.TryGetValue(table, out var rows) && rows.TryGetValue(id, out var row)
            ? row : null;

        internal static IEnumerable<int> Ids(JToken row, string field) => row?[field] is JArray values
            ? values.Values<int>() : Enumerable.Empty<int>();
    }
}
