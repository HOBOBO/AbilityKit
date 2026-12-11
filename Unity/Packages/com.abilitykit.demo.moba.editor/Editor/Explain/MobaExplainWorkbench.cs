using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Explain.Editor;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Share.Config;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine.UIElements;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 从英雄、主动和被动三个入口投影已发布引用，不执行技能或修改配置。
    /// </summary>
    internal sealed partial class MobaExplainWorkbench : IEntityProvider, IEntityProviderEx, IExplainResolver,
        IExplainResolverEx, IExplainEntityListModule, INavigator
    {
        private const string Hero = "moba_hero";
        private const string Skill = "skill";
        private const string Passive = "moba_passive";
        private const string Home = "moba_workbench";
        private readonly MobaExplainPublishedContent _content;
        private readonly bool _autoRefresh;
        private readonly MobaSkillPreviewIndex _previewIndex = new();
        private int _heroFilter;

        internal MobaExplainWorkbench(MobaExplainPublishedContent content = null)
        {
            _autoRefresh = content == null;
            _content = content ?? new MobaExplainPublishedContent();
        }

        public int Priority => 10;
        public bool CanProvide(string searchText) => true;
        public bool CanResolve(ExplainResolveRequest request) => request != null &&
            (request.Key.Type == Home || Table(request.Key.Type) != null);
        public bool CanExpand(ExplainExpandRequest request) => false;
        public bool TryExpandDiscoveredRoot(ExplainExpandRequest request, out ExplainTreeRoot root)
        {
            root = null;
            return false;
        }

        public bool CanHandle(IEntityProvider provider) => ReferenceEquals(this, provider);
        public VisualElement BuildFilters(ExplainEntityListModuleContext context)
        {
            var choices = _content.Rows(Heroes).OrderBy(row => row.Value<int>("Id")).Select(row => row.Value<int>("Id")).Prepend(0).ToList();
            var filter = new PopupField<int>("英雄", choices, choices.IndexOf(_heroFilter), HeroLabel, HeroLabel);
            filter.RegisterValueChangedCallback(change =>
            {
                SetHeroFilter(change.newValue);
                context.RequestRefresh?.Invoke();
            });
            return filter;

            string HeroLabel(int id) => id == 0 ? "全部英雄" : $"#{id} {_content.Find(Heroes, id)?.Value<string>("Name")}";
        }

        internal void SetHeroFilter(int id) => _heroFilter = id;

        public List<ExplainEntityListGroup> BuildGroups(IEntityProvider provider, List<PipelineItemKey> entities) =>
            new List<ExplainEntityListGroup>
            {
                Group("英雄", Hero, entities),
                Group("主动", Skill, entities.Where(key => !IsBasicAttack(key))),
                Group("普攻", Skill, entities.Where(IsBasicAttack)),
                Group("被动", Passive, entities), Group("工具", Home, entities)
            };

        private bool IsBasicAttack(PipelineItemKey key) => key.Type == Skill && int.TryParse(key.Id, out var id) &&
            _content.Find(Skills, id)?.Value<int>("SkillType") == (int)SkillType.NormalAttack;

        private static ExplainEntityListGroup Group(string label, string type, IEnumerable<PipelineItemKey> entities) =>
            new ExplainEntityListGroup { Title = label, Items = entities.Where(key => key.Type == type).ToList() };

        private static string Table(string type) => type == Hero ? Heroes : type == Skill ? Skills : type == Passive ? Passives : null;
        private static string Id(int value) => value.ToString(CultureInfo.InvariantCulture);

        public IEnumerable<PipelineItemKey> Query(string searchText)
        {
            if (_autoRefresh) _content.Refresh();
            RefreshPreviewIndex();
            var hero = _content.Find(Heroes, _heroFilter);
            if (hero == null) _heroFilter = 0;
            var allowedSkills = hero == null ? null : Ids(hero, "SkillIds").Concat(Ids(hero, "AdditionalSkillSlots"))
                .Append(BasicAttack(hero)).ToHashSet();
            var allowedPassives = hero == null ? null : Ids(hero, "PassiveSkillIds").ToHashSet();
            var search = (searchText ?? string.Empty).Trim();
            foreach (var type in new[] { Hero, Skill, Passive })
                foreach (var row in _content.Rows(Table(type)).OrderBy(row => row.Value<int>("Id")))
                {
                    var id = row.Value<int>("Id");
                    if (_heroFilter > 0 && (type == Hero ? id != _heroFilter : type == Skill ? !allowedSkills.Contains(id) : !allowedPassives.Contains(id))) continue;
                    var key = new PipelineItemKey(type, Id(id));
                    if (Name(key).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) yield return key;
                }
            if (_content.Issues.Count > 0 || "MOBA 战斗工作台".IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                yield return new PipelineItemKey(Home, "moba");
        }

        public string GetDisplayName(in PipelineItemKey key)
        {
            var name = Name(key);
            if ((key.Type == Skill || key.Type == Passive) && int.TryParse(key.Id, out var id))
                name += _previewIndex.Count(id, key.Type == Passive) > 0 ? " · 可预览" : " · 预览未覆盖";
            return name;
        }

        private string Name(in PipelineItemKey key) => key.Type == Home ? "MOBA 战斗工作台" :
            int.TryParse(key.Id, out var id) ? $"#{key.Id} {_content.Find(Table(key.Type) ?? string.Empty, id)?.Value<string>("Name")}" : key.ToString();

        private void RefreshPreviewIndex()
        {
            if (_autoRefresh) _previewIndex.Refresh(MobaBattleScenarioRunner.DefaultArchivePresetDirectory());
        }

        private int BasicAttack(JObject hero) => _content.Find(Luban + "attribute_templates", hero.Value<int>("AttributeTemplateId"))
            ?.Value<int>("BasicAttackSkillId") ?? 0;

        public bool TryResolve(ExplainResolveRequest request, out ExplainResolveResult result)
        {
            result = null;
            if (!CanResolve(request)) return false;
            if (_autoRefresh) _content.Refresh();
            RefreshPreviewIndex();
            var key = request.Key;
            var root = Node(Name(key), key.Type, $"{key.Type}/{key.Id}");
            root.SummaryLines.Add("查看已发布 JSON 镜像；编辑源可能未发布，不能视为当前运行时结果。");
            result = ExplainResolveResult.FromForest(new ExplainForest());
            result.Issues.AddRange(_content.Issues);
            var tree = new ExplainTreeRoot { Kind = key.Type, Key = key, Title = root.Title, Root = root };
            result.Forest.Roots.Add(tree);
            var timeline = new ExplainTimeline();
            if (key.Type == Home) MobaExplainWorkbenchTools.BuildHome(root, result.Issues.Count);
            else if (int.TryParse(key.Id, out var id) && Table(key.Type) is string table)
            {
                BindRow(root, table, id);
                var row = _content.Find(table, id);
                if (row == null) Missing(result, root, table, id);
                else if (key.Type == Hero) BuildHero(row, root, result);
                else if (key.Type == Skill)
                {
                    BuildSkill(row, root, result, timeline, request.Options?.MaxDepth > 0 ? request.Options.MaxDepth : 8);
                    if (request.Context?.Modifiers?.Count > 0)
                        root.Children.Add(MobaSkillExplainIntegration.BuildModifierPreviewNode(row.ToObject<SkillDTO>(), request.Context.Modifiers));
                }
                else BuildPassive(row, root, result);
                if (key.Type != Hero)
                {
                    AddOwners(key.Type, id, root, result);
                    if (row != null)
                    {
                        var cases = _previewIndex.Find(id, key.Type == Passive);
                        var count = cases.Length;
                        root.SummaryLines.Add(count > 0 ? $"战斗预览 · {count} 个用例（仅展示用例实际分支）" : "战斗预览 · 未覆盖（仍可查看发布配置说明）");
                        root.Actions.Insert(0, ExplainAction.Navigate("打开战斗预览", MobaExplainWorkbenchTools.SkillPreviewRoute(id, key.Type == Passive, root.Title)));
                        var repository = new Lazy<string>(MobaExplainWorkbenchTools.FindRepository);
                        var objectPath = BuildObjectRelations(root, result, id, key.Type == Passive, cases, repository, out var objects);
                        BuildMechanismSummary(root, id, key.Type == Passive, objectPath);
                        tree.RelationOverview = BuildGameplayRelations(tree, row, key.Type == Passive, objects, repository, cases);
                        BuildGameplayOverview(tree, row, key.Type == Passive, cases);
                    }
                }
            }
            if (timeline.Events.Count > 0) result.Timeline = timeline;
            return true;
        }

        private void BuildHero(JObject row, ExplainNode root, ExplainResolveResult result)
        {
            var modelId = row.Value<int>("ModelId");
            Resource(root, result, "模型", Luban + "models", modelId, "PrefabPath");
            var animations = _content.Rows(Luban + "model_animations").Where(item => item.Value<int>("ModelId") == modelId).ToArray();
            var animation = Node($"动画配置 · {animations.Length} 条", "model_animations", root.NodeId + "/animations");
            BindRow(animation, Luban + "model_animations", modelId);
            if (modelId > 0)
                animation.Actions.Insert(0, ExplainAction.Navigate("打开当前模型的动作导出",
                    MobaExplainWorkbenchTools.Route("animation_export", modelId.ToString(CultureInfo.InvariantCulture))));
            foreach (var item in animations)
            {
                var timing = MobaAnimationDuration.TryCalculate(item, out var duration) ? duration.Summary : "时长无效";
                animation.SummaryLines.Add($"{item["ActionKey"]} → {item["AnimatorState"]} · " +
                    $"{item["FrameCount"]} 素材帧 / {item["FrameRate"]} FPS · {timing}");
            }
            root.Children.Add(animation);

            var attributes = Reference(root, result, "属性模板", Luban + "attribute_templates", row.Value<int>("AttributeTemplateId"));
            var basic = attributes?.Value<int>("BasicAttackSkillId") ?? 0;
            if (basic > 0) Reference(root, result, "普通攻击", Skills, basic, Skill);
            AddSkillSlots(root, result, row, "SkillIds", "主动技能");
            AddSkillSlots(root, result, row, "AdditionalSkillSlots", "额外技能槽");
            foreach (var passive in Ids(row, "PassiveSkillIds")) Reference(root, result, "被动技能", Passives, passive, Passive);
        }

        private void AddSkillSlots(ExplainNode root, ExplainResolveResult result, JObject row, string field, string label)
        {
            var index = 0;
            foreach (var id in Ids(row, field)) Reference(root, result, $"{label} {++index}", Skills, id, Skill);
        }

        private void AddOwners(string type, int id, ExplainNode root, ExplainResolveResult result)
        {
            foreach (var hero in _content.Rows(Heroes))
            {
                var owns = type == Passive ? Ids(hero, "PassiveSkillIds").Contains(id) :
                    Ids(hero, "SkillIds").Concat(Ids(hero, "AdditionalSkillSlots")).Contains(id) ||
                    BasicAttack(hero) == id;
                if (owns) Reference(root, result, "所属英雄", Heroes, hero.Value<int>("Id"), Hero);
            }
        }

        private void BuildSkill(JObject row, ExplainNode root, ExplainResolveResult result, ExplainTimeline timeline, int maxDepth)
        {
            var skillId = row.Value<int>("Id");
            root.Actions.Add(MobaExplainWorkbenchTools.FlowAction(skillId));
            root.SummaryLines.Add($"基础冷却 {row["CooldownMs"]} ms · 距离 {row["Range"]} · 类型 {(SkillType)row.Value<int>("SkillType")}");
            Reference(root, result, "技能等级", Luban + "skill_level_tables", row.Value<int>("LevelTableId"));
            Reference(root, result, "按键模板", Luban + "skill_button_templates", row.Value<int>("SkillButtonTemplateId"));
            Reference(root, result, "目标查询", Luban + "search_query_templates", row.Value<int>("RequiredTargetQueryId"));
            Resource(root, result, "预览特效", Vfx, row.Value<int>("PreviewVfxId"), "Resource");
            BuildPresentation(row.Value<int>("Id"), root, result);
            foreach (var route in new[] { (Field: "PreCastFlowId", Label: "预施法"), (Field: "CastFlowId", Label: "施法") })
            {
                var flowId = row.Value<int>(route.Field);
                var flow = Reference(root, result, route.Label, Flows, flowId, out var flowNode);
                if (flowNode != null)
                {
                    flowNode.Actions.RemoveAll(action => action.NavigateTo?.EditorId == "moba_workbench/flow");
                    flowNode.Actions.Insert(0, MobaExplainWorkbenchTools.FlowAction(skillId, flowId));
                }
                if (!(flow?["Phases"] is JArray phases)) continue;
                foreach (var phase in phases.OfType<JObject>()) BuildPhase(phase, flowNode, skillId, flowId, result, timeline, Math.Max(1, maxDepth));
            }
        }

        private void BuildPresentation(int id, ExplainNode root, ExplainResolveResult result)
        {
            var source = Package + $"Resources/moba/action_timeline/skill_{id}.json";
            var published = source.Substring(0, source.Length - ".json".Length) + ".moba.presentation.json";
            if (!File.Exists(Absolute(published))) return;
            var node = Node("演出 Timeline", "presentation_timeline", root.NodeId + "/presentation");
            node.Source = ExplainSourceRef.File(published);
            if (File.Exists(Absolute(source))) node.Actions.Add(ExplainAction.Navigate("编辑 Timeline 源", MobaExplainWorkbenchTools.Route("timeline", source)));
            node.Actions.Add(ExplainAction.Navigate("查看演出发布 JSON", NavigationTarget.OpenFile(published)));
            root.Children.Add(node);
            try
            {
                var document = JObject.Parse(File.ReadAllText(Absolute(published)));
                node.SummaryLines.Add($"技能级演出入口 · 发布时长 {document["length"]} 秒；不表示绑定到某一阶段。");
                foreach (var clip in document.SelectTokens("groups[*].tracks[*].clips[*]").OfType<JObject>())
                {
                    if (!int.TryParse(clip["args"]?.Value<string>("presentationTemplateId"), out var templateId) || templateId <= 0) continue;
                    var template = Reference(node, result, $"{clip["start"]} 秒 · 演出模板", Presentation, templateId, out var clipNode);
                    if (template == null) continue;
                    var assetId = template.Value<int>("AssetId");
                    var vfx = Reference(clipNode, result, "特效资源", Vfx, assetId > 0 ? assetId : templateId, out var vfxNode);
                    if (vfx == null) continue;
                    var resource = new[] { template.Value<string>("ResourceKey"), vfx.Value<string>("ResourceKey"), vfx.Value<string>("Resource") }
                        .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                    vfxNode.SummaryLines.Add($"资源键：{resource}");
                    MobaExplainWorkbenchTools.BindPrefab(vfxNode, result, resource);
                }
            }
            catch (Exception error) when (error is IOException || error is JsonException || error is UnauthorizedAccessException)
            {
                node.Severity = ExplainSeverity.Error;
                var issue = ExplainIssue.Create(ExplainSeverity.Error, "演出 Timeline 不可读", error.Message);
                issue.NodeId = node.NodeId;
                result.Issues.Add(issue);
            }
        }

        private void BuildPassive(JObject row, ExplainNode root, ExplainResolveResult result)
        {
            root.SummaryLines.Add($"冷却 {row["CooldownMs"]} ms");
            foreach (var id in Ids(row, "TriggerIds")) Reference(root, result, "所有者触发器", Triggers, id);
            foreach (var id in Ids(row, "ContinuousProcessIds"))
            {
                var process = Reference(root, result, "持续过程", Luban + "continuous_processes", id, out var processNode);
                foreach (var trigger in Ids(process, "TriggerIds")) Reference(processNode, result, "持续过程触发器", Triggers, trigger);
                foreach (var trigger in Ids(process, "IntervalTriggerIds")) Reference(processNode, result, "间隔触发器", Triggers, trigger);
            }
        }

        private void BuildPhase(JObject phase, ExplainNode parent, int skillId, int flowId, ExplainResolveResult result, ExplainTimeline timeline, int depth)
        {
            var phaseId = phase.Value<string>("PhaseId");
            var label = (SkillPhaseType)phase.Value<int>("Type");
            var node = Node($"{MobaExplainSkillFlowSection.PhaseLabel(label)} · {phaseId}", "phase", parent.NodeId + "/phase/" + parent.Children.Count);
            node.Source = ExplainSourceRef.File(PublishedPath(Flows));
            node.Actions.Add(MobaExplainWorkbenchTools.FlowAction(skillId, flowId, phaseId));
            node.Actions.Add(ExplainAction.Navigate("查看发布 JSON（不在此编辑）", NavigationTarget.OpenFile(PublishedPath(Flows))));
            parent.Children.Add(node);
            var diagram = new MobaExplainPhaseDetails(label, phaseId);
            MobaExplainSkillFlowSection.Attach(node, diagram);
            foreach (var field in phase.Properties().Where(field => field.Name != "Children" && field.Name != "Repeat" && field.Name != "Timeline"))
                node.SummaryLines.Add($"{field.Name}: {field.Value.ToString(Formatting.None)}");
            foreach (var id in Ids(phase["RulePlan"], "TriggerIds"))
            {
                Reference(node, result, "规则触发器", Triggers, id);
                diagram.RulePoints.Add((id, "阶段规则触发时"));
            }
            foreach (var field in (phase["Window"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
                if (field.Name.EndsWith("TriggerIds", StringComparison.Ordinal))
                    foreach (var id in Ids(phase["Window"], field.Name))
                    {
                        Reference(node, result, field.Name, Triggers, id);
                        diagram.RulePoints.Add((id, field.Name switch
                        {
                            "OnOpenTriggerIds" => "窗口开启时",
                            "OnCloseTriggerIds" => "窗口关闭时",
                            _ => "窗口规则触发时"
                        }));
                    }
            if (phase["Timeline"] is JObject track)
            {
                diagram.BindTimeline(node, MobaExplainWorkbenchTools.FindAuthoredTimeline(flowId, phaseId),
                    track.ToObject<SkillTimelinePhaseDTO>());
                node.SummaryLines.Add($"阶段局部时间：{diagram.DurationMs} ms（非整场时间） · {diagram.BindingLabel}");
                foreach (var evt in (track["Events"] as JArray ?? new JArray()).OfType<JObject>())
                {
                    var id = evt.Value<int>("EffectId");
                    var atMs = evt.Value<int>("AtMs");
                    Reference(node, result, $"{atMs} ms · Timeline 触发器", Triggers, id, out var trigger);
                    diagram.Points.Add(new MobaExplainPhaseDetails.Point(atMs, id, evt.Value<string>("EventTag"),
                        evt.Value<bool>("AbortOnFailure"), trigger));
                    var entry = ExplainTimelineEvent.Create(node.NodeId, atMs / 1000f, $"{phaseId} · Trigger #{id}");
                    entry.NavigateTo = trigger?.Actions.FirstOrDefault()?.NavigateTo;
                    entry.Severity = trigger?.Severity ?? ExplainSeverity.None;
                    timeline.Events.Add(entry);
                }
            }
            var children = (phase["Children"] as JArray ?? new JArray()).OfType<JObject>().ToList();
            if (phase["Repeat"]?["Phase"] is JObject repeated) children.Add(repeated);
            if (depth <= 1 && children.Count > 0) node.SummaryLines.Add("已达到展开深度，增大窗口深度可继续查看。");
            else foreach (var child in children) BuildPhase(child, node, skillId, flowId, result, timeline, depth - 1);
        }

        private void Resource(ExplainNode parent, ExplainResolveResult result, string label, string table, int id, string field)
        {
            var row = Reference(parent, result, label, table, id, out var node);
            if (row == null) return;
            var resource = (table == Vfx ? row.Value<string>("ResourceKey") : null) ?? row.Value<string>(field);
            node.SummaryLines.Add($"Resources: {resource}");
            MobaExplainWorkbenchTools.BindPrefab(node, result, resource);
        }

        private JObject Reference(ExplainNode parent, ExplainResolveResult result, string label, string table, int id, string entity = null) =>
            Reference(parent, result, label, table, id, out _, entity);

        private JObject Reference(ExplainNode parent, ExplainResolveResult result, string label, string table, int id,
            out ExplainNode node, string entity = null)
        {
            node = null;
            if (id <= 0) return null;
            var row = _content.Find(table, id);
            node = Node($"{label} #{id} {row?.Value<string>("Name") ?? row?.Value<string>("name")}", table, $"{parent.NodeId}/ref/{parent.Children.Count}");
            if (table == Triggers) node.NodeId += "/" + Id(id);
            if (entity != null && row != null)
                node.Actions.Add(ExplainAction.Navigate("查看说明", NavigationTarget.SelectEntity(new PipelineItemKey(entity, Id(id)))));
            var rulePath = table == Triggers ? _content.RulePath(id) : null;
            if (rulePath == null) BindRow(node, table, id);
            else
            {
                node.Source = ExplainSourceRef.File(rulePath);
                node.Actions.Add(ExplainAction.Navigate("打开共享运行时规则源", NavigationTarget.OpenFile(rulePath)));
            }
            parent.Children.Add(node);
            if (row == null) Missing(result, node, table, id);
            else if (entity == null)
                foreach (var field in row.Properties().Where(field => field.Name != "Phases" && field.Name != "Id"))
                    node.SummaryLines.Add($"{field.Name}: {field.Value.ToString(Formatting.None)}");
            return row;
        }

        private static void BindRow(ExplainNode node, string table, int id, string phaseId = null)
        {
            var path = PublishedPath(table);
            node.Source = ExplainSourceRef.File(path);
            MobaExplainWorkbenchTools.AddEditAction(node, table, id, phaseId);
            node.Actions.Add(ExplainAction.Navigate("查看发布 JSON（不在此编辑）", NavigationTarget.OpenFile(path)));
        }

        private static void Missing(ExplainResolveResult result, ExplainNode node, string table, int id)
        {
            node.Severity = ExplainSeverity.Error;
            var issue = ExplainIssue.Create(ExplainSeverity.Error, $"发布引用缺失：{table} #{id}", node.Title);
            issue.NodeId = node.NodeId;
            issue.NavigateTo = node.Actions.FirstOrDefault()?.NavigateTo;
            result.Issues.Add(issue);
        }

        private static ExplainNode Node(string title, string kind, string id)
        {
            var node = ExplainNode.Create(title);
            node.Kind = kind;
            node.NodeId = id;
            return node;
        }

        public bool CanNavigate(NavigationTarget target) => MobaExplainWorkbenchTools.CanNavigate(target);
        public void Navigate(NavigationTarget target) => MobaExplainWorkbenchTools.Navigate(target);
    }
}
