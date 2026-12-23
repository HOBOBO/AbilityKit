using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AbilityKit.Ability.Explain;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Runtime.Plan;
using Newtonsoft.Json.Linq;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;
using static AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaStaticPlanReader;
using static AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaTriggerAuthoringSemanticIds;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaExplainWorkbench
    {
        private static readonly (string Table, string Title, string SemanticId)[] ObjectGroups =
        {
            (Buffs, "Buff", BuffSemanticId), (Areas, "区域（AOE）", AreaSemanticId),
            (Projectiles, "投射物", ProjectileSemanticId), (Launchers, "发射器", ProjectileLauncherSemanticId)
        };

        private string BuildObjectRelations(ExplainNode root, ExplainResolveResult result, int skillId, bool passive,
            IReadOnlyList<BattleScenarioCaseEntry> cases, Lazy<string> repository,
            out Dictionary<(string Table, int Id), ExplainNode> objectCards)
        {
            var summary = Node("关联对象 · 配置推导", "moba_object_relations", root.NodeId + "/objects");
            summary.SummaryLines.Add("这里显示已发布配置中可追溯的引用，不表示所选预览已发生，也不穷举运行时参数替换。");
            var cards = new Dictionary<(string Table, int Id), ExplainNode>();
            objectCards = cards;
            var groups = new Dictionary<string, ExplainNode>();
            var activeTriggers = new HashSet<int>();
            var remaining = 256;
            var limited = false;
            var longest = (Length: 0, Text: (string)null);
            foreach (var child in root.Children) Walk(child, "", null);
            if (cards.Count == 0) summary.SummaryLines.Add("当前没有可静态追溯到的对象模板。可继续查看机制说明或运行对应预览用例。");
            if (limited) summary.SummaryLines.Add("检测到循环，或已达到展开上限；可从对应来源继续检查。");
            summary.Children.AddRange(ObjectGroups.Where(group => groups.ContainsKey(group.Table)).Select(group => groups[group.Table]));
            root.Children.Insert(0, summary);
            if (cases.Count > 0) MobaExplainPreviewSection.Attach(root, skillId, passive, cases, cards.Keys
                .Select(key => (Kind: DiagnosticDefinition(key.Table), key.Id))
                .Where(key => key.Kind != BattleDiagnosticDefinitionKind.Unknown));
            return longest.Text;

            void Walk(ExplainNode node, string prefix, ExplainAction phase)
            {
                if (node.Kind == "phase") phase = node.Actions.FirstOrDefault();
                var path = Join(prefix, node.Title);
                if (node.Kind == Triggers && int.TryParse(node.NodeId.Substring(node.NodeId.LastIndexOf('/') + 1), out var id))
                    ScanTrigger(id, path, phase, 0, "");
                foreach (var child in node.Children) Walk(child, path, phase);
            }

            void ScanTrigger(int id, string path, ExplainAction phase, int depth, string chain)
            {
                if (id <= 0) return;
                if (remaining-- <= 0 || depth >= 10 || !activeTriggers.Add(id)) { limited = true; return; }
                try
                {
                    if (!_content.TryGetTriggerPlan(id, out var rule)) return;
                    foreach (var (action, _) in MobaEffectiveTriggerActions.Enumerate(rule, $"trigger[{id}]"))
                    {
                        foreach (var reference in ReadObjectReferences(action))
                        {
                            var sourcePath = Join(path, reference.Action);
                            var target = reference.Id;
                            if (target == 0)
                            {
                                AddOrigin(summary, $"引用未静态解析：{sourcePath} / {reference.Field}", id, phase);
                                continue;
                            }
                            var card = Card(reference.Table, target);
                            var role = $"{reference.Role} {card.Title}";
                            AddOrigin(card, Join(sourcePath, role), id, phase, reference.RadiusSource);
                            var objectName = ObjectGroups.First(item => item.Table == reference.Table).Title;
                            var linked = Join(chain, $"{reference.Role}{objectName} #{target}");
                            if (reference.Table != Launchers && card.Severity != ExplainSeverity.Error && depth + 1 > longest.Length)
                                longest = (depth + 1, linked);
                            var template = _content.Find(reference.Table, target);
                            var callbacks = ReadObjectCallbacks(reference.Table, reference.DeclaredKind, template);
                            if (callbacks == null) continue;
                            foreach (var callback in callbacks)
                                ScanTrigger(callback.TriggerId, Join(Join(sourcePath, role), $"{callback.Event} · Trigger #{callback.TriggerId} [{callback.Field}]"),
                                    phase, depth + 1, Join(linked, callback.Event));
                        }
                    }
                }
                finally { activeTriggers.Remove(id); }
            }

            ExplainNode Card(string table, int id)
            {
                if (cards.TryGetValue((table, id), out var card)) return card;
                if (!groups.TryGetValue(table, out var group))
                {
                    group = Node(ObjectGroups.First(item => item.Table == table).Title, "moba_object_group", summary.NodeId + "/" + table);
                    groups.Add(table, group);
                }
                var row = _content.Find(table, id);
                card = CreateObjectDetails(table, id, row, group.NodeId + "/" + id, repository);
                group.Children.Add(card);
                cards.Add((table, id), card);
                if (row == null) Missing(result, card, table, id);
                return card;
            }

            void AddOrigin(ExplainNode parent, string path, int id, ExplainAction phase, string radius = null)
            {
                if (radius != null) path = $"{path} · Trigger #{id} · {radius}";
                if (parent.Children.Any(node => node.Title == path)) return;
                var origin = Node(path, "moba_object_origin", parent.NodeId + "/origin/" + parent.Children.Count);
                var overlay = _content.RulePath(id);
                origin.Source = ExplainSourceRef.File(overlay ?? PublishedPath(Triggers));
                if (phase != null) origin.Actions.Add(phase);
                origin.Actions.Add(ExplainAction.Navigate($"定位 Trigger #{id}", overlay == null
                    ? MobaExplainWorkbenchTools.TriggerEditorRoute(id) : NavigationTarget.OpenFile(overlay)));
                parent.Children.Add(origin);
            }
        }

        private static ExplainNode CreateObjectDetails(string table, int id, JObject row, string nodeId, Lazy<string> repository)
        {
            var card = Node($"#{id} {row?.Value<string>("Name")}".TrimEnd(), table, nodeId);
            var path = PublishedPath(table);
            card.Source = ExplainSourceRef.File(path);
            if (row != null && MobaExplainWorkbenchTools.HasWorkbookSource(table, repository))
                MobaExplainWorkbenchTools.AddEditAction(card, table, id, null);
            card.Actions.Add(ExplainAction.Navigate("查看发布 JSON（不在此编辑）", NavigationTarget.OpenFile(path)));
            if (row != null)
            {
                var selection = MobaExplainSelectionSection.For(card);
                selection.Evidence = $"{ObjectGroups.First(group => group.Table == table).Title}模板 #{id}";
                if (card.Actions.Count == 1) selection.Facts.Add(("编辑源", "当前未找到源工作簿，只能查看发布数据。"));
                foreach (var (field, label, milliseconds) in new[]
                {
                    ("DurationMs", "模板持续", true), ("DelayMs", "生效延时", true), ("IntervalMs", "触发间隔", true),
                    ("MaxStacks", "最大层数", false), ("Radius", "模板默认半径", false), ("Speed", "飞行速度", false),
                    ("LifetimeMs", "生命周期", true), ("MaxDistance", "最大距离", false), ("CountPerShot", "单次发射数量", false)
                })
                {
                    if (row[field]?.Type is not (JTokenType.Integer or JTokenType.Float)) continue;
                    card.SummaryLines.Add($"{field}: {row[field]}");
                    if (row.Value<double>(field) > 0)
                        selection.Facts.Add((label, milliseconds ? Seconds(row.Value<int>(field)) : row[field].ToString()));
                }
                card.TechnicalDetailsLabel = "原始参数与出处";
            }
            return card;
        }

        /// <summary>
        /// 对象依赖、玩法关系和摘要共用回调声明；只枚举创建类引用，按字段去重并保留字段来源。
        /// </summary>
        private static IEnumerable<(string Field, string Event, string Title, string SynopsisLead, MobaExecutionKind TraceKind, int TriggerId)>
            ReadObjectCallbacks(string table, MobaExecutionKind kind, JObject template)
        {
            if (template == null) return null;
            var delay = template.Value<int>("DelayMs");
            var enterLead = delay > 0 ? $"区域布置 {Seconds(delay)}后，" : "";
            var firstEnter = template.Value<bool>("ConsumeOnFirstEnter");
            var fields = (table, kind) switch
            {
                (Buffs, MobaExecutionKind.BuffApply) => new[]
                {
                    Field("TriggerIds", "Buff 监听"), Field("OnAddEffects", "施加时"),
                    Field("OnIntervalEffects", "周期"), Field("OnRemoveEffects", "移除时")
                },
                (Areas, MobaExecutionKind.AreaSpawn) => new[]
                {
                    Field("OnDelayTriggerIds", "延时结束", delay > 0 ? $"区域布置 {Seconds(delay)}后" : null,
                        delay > 0 ? $"此区域布置 {Seconds(delay)}后，" : "此区域的延时结束时，"),
                    Field("OnEnterTriggerIds", "进入", firstEnter ? "第一个符合条件的单位进入区域时" : "符合条件的单位进入区域时",
                        enterLead + (firstEnter ? "第一个符合条件的单位进入时，" : "有符合条件的单位进入时，"), MobaExecutionKind.AreaEnter),
                    Field("OnCrossTriggerIds", "穿过"), Field("OnIntervalTriggerIds", "周期"), Field("OnExitTriggerIds", "离开")
                },
                (Projectiles, MobaExecutionKind.ProjectileLaunch) => new[]
                {
                    Field("OnSpawnTriggerIds", "生成"),
                    Field("OnHitEffectId", "命中", "飞行物命中时", "如果飞行物命中，", MobaExecutionKind.ProjectileHit),
                    Field("OnHitTriggerIds", "命中", "飞行物命中时", "如果飞行物命中，", MobaExecutionKind.ProjectileHit),
                    Field("OnArrivalTriggerIds", "到达"), Field("OnExitTriggerIds", "结束", "飞行结束时", "飞行物结束时，")
                },
                _ => null
            };
            return fields?.SelectMany(field => ReadIds(field.Field).Where(id => id > 0).Distinct().Select(id =>
                (field.Field, field.Event, field.Title, field.SynopsisLead, field.TraceKind, id)));

            IEnumerable<int> ReadIds(string field) => template[field]?.Type == JTokenType.Integer
                ? new[] { template.Value<int>(field) } : Ids(template, field);

            static (string Field, string Event, string Title, string SynopsisLead, MobaExecutionKind TraceKind) Field(
                string name, string label, string title = null, string synopsisLead = null, MobaExecutionKind trace = MobaExecutionKind.None)
                => (name, label, title ?? (label.EndsWith("时", StringComparison.Ordinal) ? label : label + "时"), synopsisLead, trace);
        }

        private static IEnumerable<(string Action, string Table, string Role, int Id, string Field, MobaExecutionKind DeclaredKind, MobaExecutionKind TraceKind, string RadiusSource)> ReadObjectReferences(ActionCallPlan action)
        {
            var references = EnumerateConfiguredReferences(action).ToArray();
            var candidates = EnumerateTraceCandidates(action).ToLookup(candidate => (candidate.IdField, candidate.ConfigId));
            foreach (var group in ObjectGroups)
            {
                foreach (var reference in references.Where(item => item.SemanticId == group.SemanticId))
                {
                    var kind = DeclaredTraceKind(action, reference.CanonicalField);
                    var role = kind switch
                    {
                        MobaExecutionKind.BuffApply => "施加",
                        MobaExecutionKind.BuffRemove => "移除",
                        MobaExecutionKind.AreaSpawn => "创建",
                        MobaExecutionKind.ProjectileLaunch => "发射",
                        _ => group.Table == Launchers ? "使用" : "引用"
                    };
                    var traceKind = candidates[(reference.CanonicalField, reference.Id)].SingleOrDefault().Kind;
                    var radiusSource = kind == MobaExecutionKind.AreaSpawn && group.Table == Areas ? ReadSpawnAreaRadius(action) : null;
                    yield return (reference.ActionName, group.Table, role, reference.Id, reference.Field, kind, traceKind, radiusSource);
                }
            }
        }

        internal const string TemplateAreaRadius = "使用模板默认半径";
        internal const string UnknownAreaRadius = "半径由规则取值，请查看规则";

        /// <summary>
        /// 解释声明半径参数的区域生成动作，不求值运行时引用或推断分支已执行。
        /// </summary>
        internal static string ReadSpawnAreaRadius(ActionCallPlan action)
        {
            if (!DeclaresParameter(action, "radius")) return null;
            if (ConstantNumber(action, "radius") is not double number)
                return UnknownAreaRadius;
            var value = (float)number;
            if (float.IsNaN(value) || float.IsInfinity(value)) return UnknownAreaRadius;
            return value > 0 ? $"规则覆盖半径：{FormatRadius(value)}" : TemplateAreaRadius;
        }

        private static string FormatRadius(float radius) => radius.ToString("G", CultureInfo.InvariantCulture);

        private static BattleDiagnosticDefinitionKind DiagnosticDefinition(string table) => table switch
        {
            Buffs => BattleDiagnosticDefinitionKind.Buff,
            Areas => BattleDiagnosticDefinitionKind.Area,
            Projectiles => BattleDiagnosticDefinitionKind.Projectile,
            _ => BattleDiagnosticDefinitionKind.Unknown
        };

        private static string Join(string prefix, string piece) => prefix.Length == 0 ? piece : prefix + " → " + piece;
    }
}
