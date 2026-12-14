using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AbilityKit.Ability.Explain;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Systems;
using Newtonsoft.Json.Linq;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;
using static AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaExplainWorkbench
    {
        private static readonly (string Table, string Title)[] ObjectGroups =
            { (Buffs, "Buff"), (Areas, "区域（AOE）"), (Projectiles, "投射物"), (Launchers, "发射器") };

        private static readonly (string Action, string Table, string Role, string[] Args)[] ObjectActions =
        {
            (AddBuff, Buffs, "施加", new[] { "buffids", "buff_ids", "buffid", "buff_id", "id", "ids" }),
            (RemoveBuff, Buffs, "移除", new[] { "buff_id", "buffid", "id" }),
            (SourceBuff, Buffs, "读取 / 按条件消耗来源 Buff", new[] { "buff_id" }),
            (SpawnArea, Areas, "创建", new[] { "area_id", "areaid", "aoe_id", "aoeid", "id" }),
            (SpawnAreaBatch, Areas, "批量创建", new[] { "area_id", "areaid", "aoe_id", "aoeid", "id" }),
            (SpawnAreaPattern, Areas, "图案创建", new[] { "area_id", "areaid", "aoe_id", "aoeid", "id" }),
            (ShootProjectile, Projectiles, "发射", new[] { "projectile_id", "projectileid", "projectile" }),
            (ShootProjectile, Launchers, "使用", new[] { "launcher_id", "launcherid", "launcher" })
        };

        private static readonly (string Field, string Event)[] BuffEvents =
            { ("TriggerIds", "Buff 监听"), ("OnAddEffects", "施加时"), ("OnIntervalEffects", "周期"), ("OnRemoveEffects", "移除时") };
        private static readonly (string Field, string Event)[] AreaEvents =
            { ("OnDelayTriggerIds", "延时结束"), ("OnEnterTriggerIds", "进入"), ("OnCrossTriggerIds", "穿过"),
                ("OnIntervalTriggerIds", "周期"), ("OnExitTriggerIds", "离开") };
        private static readonly (string Field, string Event)[] ProjectileEvents =
            { ("OnSpawnTriggerIds", "生成"), ("OnHitEffectId", "命中"), ("OnHitTriggerIds", "命中"),
                ("OnArrivalTriggerIds", "到达"), ("OnExitTriggerIds", "结束") };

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
                    var row = _content.Find(Triggers, id);
                    if (row == null) return;
                    var actions = row["ExecutionRoot"] is JObject execution
                        ? execution.Descendants().OfType<JObject>().Where(item => item["ActionId"] != null)
                        : (row["Actions"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>();
                    foreach (var action in actions)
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
                            var radius = reference.Action == SpawnArea ? ReadSpawnAreaRadius(action) : null;
                            AddOrigin(card, Join(sourcePath, role), id, phase, radius);
                            var objectName = ObjectGroups.First(item => item.Table == reference.Table).Title;
                            var linked = Join(chain, $"{reference.Role}{objectName} #{target}");
                            if (reference.Table != Launchers && card.Severity != ExplainSeverity.Error && depth + 1 > longest.Length)
                                longest = (depth + 1, linked);
                            if (reference.Action != AddBuff && reference.Action != ShootProjectile &&
                                reference.Action != SpawnArea && reference.Action != SpawnAreaBatch && reference.Action != SpawnAreaPattern) continue;
                            var events = reference.Table == Buffs ? BuffEvents : reference.Table == Areas ? AreaEvents :
                                reference.Table == Projectiles ? ProjectileEvents : Array.Empty<(string Field, string Event)>();
                            var template = _content.Find(reference.Table, target);
                            if (template == null) continue;
                            foreach (var evt in events)
                            {
                                var ids = template[evt.Field]?.Type == JTokenType.Integer
                                    ? new[] { template.Value<int>(evt.Field) } : Ids(template, evt.Field);
                                foreach (var next in ids.Where(next => next > 0))
                                    ScanTrigger(next, Join(Join(sourcePath, role), $"{evt.Event} · Trigger #{next}"), phase, depth + 1,
                                        Join(linked, evt.Event));
                            }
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

        private static IEnumerable<(string Action, string Table, string Role, int Id, string Field)> ReadObjectReferences(JObject action)
        {
            if (action["Args"] is not JObject args || action["ActionId"]?.Type != JTokenType.Integer) yield break;
            var actionId = action.Value<int>("ActionId");
            foreach (var reference in ObjectActions)
            {
                if (actionId != TriggeringConstants.GetActionId(reference.Action).Value) continue;
                var field = reference.Args.FirstOrDefault(name => args.GetValue(name, StringComparison.OrdinalIgnoreCase) != null);
                if (field == null) continue;
                yield return (reference.Action, reference.Table, reference.Role,
                    ConstantId(args.GetValue(field, StringComparison.OrdinalIgnoreCase)), field);
            }
        }

        private static int ConstantId(JToken token)
        {
            if (token is not JObject argument || argument.Value<string>("Kind") != "Const" ||
                argument["ConstValue"]?.Type is not (JTokenType.Integer or JTokenType.Float)) return 0;
            if ((argument.Value<double?>("Scale") ?? 1) != 1) return 0;
            var value = argument.Value<double>("ConstValue");
            return value > 0 && value < int.MaxValue && value == Math.Truncate(value) ? (int)value : 0;
        }

        internal const string TemplateAreaRadius = "使用模板默认半径";
        internal const string UnknownAreaRadius = "半径由规则取值，请查看规则";

        /// <summary>
        /// 只解释单次 spawn_area 的发布参数，不求值运行时引用或推断分支已执行。
        /// </summary>
        internal static string ReadSpawnAreaRadius(JObject action)
        {
            if (action["Args"] is not JObject args ||
                !TryFindUniqueArgument(args, out _, "radius", "radius_override", "radiusoverride") ||
                ConstantNumber(args, "radius", "radius_override", "radiusoverride") is not double number)
                return UnknownAreaRadius;
            var value = (float)number;
            if (float.IsNaN(value) || float.IsInfinity(value)) return UnknownAreaRadius;
            return value > 0 ? $"规则覆盖半径：{FormatRadius(value)}" : TemplateAreaRadius;
        }

        private static string FormatRadius(float radius) => radius.ToString("G", CultureInfo.InvariantCulture);

        private static bool TryFindUniqueArgument(JObject args, out JToken value, params string[] aliases)
        {
            value = null;
            if (args == null) return false;
            foreach (var property in args.Properties())
            {
                if (!aliases.Contains(property.Name, StringComparer.OrdinalIgnoreCase)) continue;
                if (value != null) return false;
                value = property.Value;
            }
            return true;
        }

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
