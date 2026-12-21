using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Explain.Editor;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Systems;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;
using static AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaExplainWorkbench
    {
        private const int PreviewCaseLimit = 2;
        private const int StageLimit = 5;

        private void BuildGameplayOverview(ExplainTreeRoot tree, JObject row, bool passive, IReadOnlyList<BattleScenarioCaseEntry> cases)
        {
            var root = tree.Root;
            root.TechnicalDetailsLabel = "配置与关联细节";
            var steps = new List<(string Label, string Text, int RuleId, string ActionPath)>();
            var facts = new List<string>();
            if (!passive)
            {
                if (row.Value<int>("CooldownMs") > 0) facts.Add("基础冷却 " + Seconds(row.Value<int>("CooldownMs")));
                if (row.Value<float>("Range") > 0) facts.Add($"基础施法距离 {row.Value<float>("Range"):0.##}");
                var flowIds = new[] { row.Value<int>("PreCastFlowId"), row.Value<int>("CastFlowId") }.Where(id => id > 0).Distinct();
                foreach (var flowId in flowIds)
                {
                    var phases = _content.Find(Flows, flowId)?["Phases"]?.OfType<JObject>();
                    if (phases == null) continue;
                    foreach (var phase in phases)
                    {
                        if (steps.Count >= StageLimit) break;
                        if (phase["Timeline"]?["Events"] is JArray events)
                        {
                            foreach (var point in events.OfType<JObject>().OrderBy(point => point.Value<int>("AtMs")))
                                DescribeTrigger(point.Value<int>("EffectId"), "施放时", point.Value<int>("AtMs") > 0
                                    ? $"此阶段开始 {Seconds(point.Value<int>("AtMs"))}后，" : "", new HashSet<int>(), 0);
                        }
                        else foreach (var id in Ids(phase["RulePlan"], "TriggerIds"))
                            DescribeTrigger(id, "施放时", "", new HashSet<int>(), 0);
                    }
                }
            }
            else if (row.Value<int>("CooldownMs") > 0) facts.Add("基础冷却 " + Seconds(row.Value<int>("CooldownMs")));

            MobaExplainGameplaySection.Attach(root, passive, facts, steps.Select(step => (step.Label, step.Text)).ToArray(), cases);
            MobaExplainGameplaySection.Attach(tree.RelationOverview, passive, Array.Empty<string>(),
                Array.Empty<(string, string)>(), cases, tree.Key.Id);
            var rules = Walk(tree.RelationOverview).Where(node => MobaExplainSelectionSection.For(node).IsRuleEntry)
                .ToLookup(node => MobaExplainSelectionSection.For(node).RuleId);
            foreach (var step in steps)
            {
                var matches = rules[step.RuleId].Take(2).ToArray();
                var rule = matches.Length == 1 ? matches[0] : null;
                var effects = rule?.Children.Where(child => MobaExplainSelectionSection.For(child).PublishedActionPath == step.ActionPath)
                    .Take(2).ToArray();
                tree.RelationHighlights.Add(new ExplainRelationHighlight { Heading = step.Label, Description = step.Text,
                    StepNodeId = effects?.Length == 1 ? effects[0].NodeId : rule?.NodeId });
            }
            if (tree.RelationHighlights.Count == 0)
            {
                foreach (var branch in tree.RelationOverview.Children.Take(StageLimit))
                {
                    var outcomes = branch.Children.Where(child => child.RelationEdgeLabel == "结果").Take(3).Select(child => child.Title).ToArray();
                    tree.RelationHighlights.Add(new ExplainRelationHighlight { Heading = branch.Title,
                        Description = outcomes.Length == 0 ? "需要查看此分支的配置与条件；此处不推断结果。" : string.Join("；", outcomes) + "。",
                        StepNodeId = branch.NodeId });
                }
            }
            if (tree.RelationHighlights.Count == 0)
                tree.RelationHighlights.Add(new ExplainRelationHighlight { Heading = "暂不能从已发布配置解释", Description = "请核对配置引用，或通过已有用例检查具体条件。" });
            tree.RelationSynopsis = passive ? "每个触发或持续过程单独阅读；用例目标不等于被动规则。"
                : "以下是能从配置识别的关键步骤；未列出的条件与分支请展开配置路径。";

            static IEnumerable<ExplainNode> Walk(ExplainNode node)
            {
                yield return node;
                foreach (var child in node.Children)
                    foreach (var descendant in Walk(child)) yield return descendant;
            }

            void DescribeTrigger(int id, string label, string prefix, HashSet<int> stack, int depth)
            {
                if (steps.Count >= StageLimit || depth >= StageLimit || !stack.Add(id)) return;
                try
                {
                    var trigger = _content.Find(Triggers, id);
                    if (trigger == null || trigger["ExecutionRoot"] is JObject || trigger["Actions"] is not JArray ||
                        !_content.TryGetTriggerPlan(id, out var record) || record.Plan.HasPredicate) return;
                    foreach (var (action, actionPath) in MobaEffectiveTriggerActions.Enumerate(record, $"trigger[{id}]"))
                    {
                        if (steps.Count >= StageLimit || action.Args == null ||
                            action.ScheduleMode != AbilityKit.Triggering.Runtime.Config.EActionScheduleMode.Immediate) continue;
                        var actionId = action.Id.Value;
                        if (IsAction(actionId, ShootProjectile))
                        {
                            var projectile = _content.Find(Projectiles, ReadObjectReferences(action).FirstOrDefault(reference => reference.Table == Projectiles).Id);
                            if (projectile == null) continue;
                            Add("投出一个飞行物。", actionPath);
                            Follow(projectile, "OnHitEffectId", "飞行物命中时", "如果飞行物命中，");
                            Follow(projectile, "OnExitTriggerIds", "飞行结束时", "飞行物结束时，");
                        }
                        else if (IsAction(actionId, SpawnArea))
                        {
                            var area = _content.Find(Areas, ReadObjectReferences(action).FirstOrDefault(reference => reference.Table == Areas).Id);
                            if (area == null) continue;
                            var delay = area.Value<int>("DelayMs");
                            var radius = area.Value<float>("Radius");
                            var hasEnter = Ids(area, "OnEnterTriggerIds").Any(value => value > 0);
                            var areaLabel = hasEnter ? "触发区域" : "效果区域";
                            var radiusSource = ReadSpawnAreaRadius(action);
                            var radiusNote = radiusSource == TemplateAreaRadius && radius > 0
                                ? $"模板默认半径：{FormatRadius(radius)}" : radiusSource;
                            Add($"布置一个{areaLabel}（{radiusNote}）。", actionPath);
                            var enter = area.Value<bool>("ConsumeOnFirstEnter") ? "第一个符合条件的单位进入时，" : "有符合条件的单位进入时，";
                            Follow(area, "OnEnterTriggerIds", "符合条件的单位进入时",
                                (delay > 0 ? $"区域布置 {Seconds(delay)}后，" : "") + enter);
                            Follow(area, "OnDelayTriggerIds", "区域延时结束时",
                                delay > 0 ? $"此区域布置 {Seconds(delay)}后，" : "此区域的延时结束时，");
                        }
                        else if (IsAction(actionId, GiveDamage)) Add("对规则选中的目标造成伤害。", actionPath);
                        else if (IsAction(actionId, AddBuff))
                        {
                            var references = ReadObjectReferences(action).Where(reference => reference.Table == Buffs).ToArray();
                            if (references.Length == 0) continue;
                            var statuses = references.Where(reference => reference.Id > 0)
                                .Select(reference => _content.Find(Buffs, reference.Id)).Where(status => status != null).ToArray();
                            if (statuses.Length != references.Length)
                                Add("给规则选中的目标附加状态（部分或全部模板需查看规则）。", actionPath);
                            else if (statuses.Length > 1)
                                Add($"给规则选中的目标附加 {statuses.Length} 种状态（分别使用各自模板）。", actionPath);
                            else
                            {
                                var duration = statuses[0].Value<int>("DurationMs");
                                Add(duration > 0 ? $"给规则选中的目标附加状态（模板持续 {Seconds(duration)}）。" : "给规则选中的目标附加状态。", actionPath);
                            }
                        }
                    }
                }
                finally { stack.Remove(id); }

                void Add(string text, string actionPath) => steps.Add((label, prefix + text, id, actionPath));
                void Follow(JObject owner, string field, string nextLabel, string lead)
                {
                    var ids = owner[field] is JArray ? Ids(owner, field) : new[] { owner.Value<int>(field) };
                    foreach (var next in ids.Where(value => value > 0)) DescribeTrigger(next, nextLabel, lead, stack, depth + 1);
                }
            }
        }

        private static bool IsAction(int id, string name) => id == TriggeringConstants.GetActionId(name).Value;

        private static string Seconds(int milliseconds) => (milliseconds / 1000d).ToString("0.###", CultureInfo.InvariantCulture) + " 秒";

        private void BuildMechanismSummary(ExplainNode root, int id, bool passive, string objectPath)
        {
            var summary = new List<string> { "机制摘要 · 已发布配置" };
            if (passive) SummarizePassive(root, id, summary);
            else SummarizeCast(root, summary);

            if (objectPath != null)
                summary.Add($"配置可达路径（非实测）：{objectPath}。详见「关联对象」。");
            if (passive)
            {
                var cases = _previewIndex.Find(id, passive: true);
                foreach (var entry in cases.Take(PreviewCaseLimit))
                    summary.Add($"用例目标（非实测）：{entry.Label}");
                if (cases.Length > PreviewCaseLimit)
                    summary.Add($"另有 {cases.Length - PreviewCaseLimit} 个场景，在战斗预览中查看。");
            }
            root.SummaryLines.InsertRange(0, summary);
        }

        private void SummarizePassive(ExplainNode root, int id, List<string> summary)
        {
            var passive = _content.Find(Passives, id);
            var triggerIds = Ids(passive, "TriggerIds").Where(value => value > 0).Distinct().ToArray();
            if (triggerIds.Length == 0)
                summary.Add("触发：被动表未直接绑定所有者 Trigger，不能仅凭此表推断触发、消耗或解除条件。");
            else
            {
                var triggers = triggerIds.Take(StageLimit).Select(triggerId =>
                {
                    var row = _content.Find(Triggers, triggerId);
                    if (row == null) return $"#{triggerId}（发布引用缺失）";
                    var eventId = row.Value<string>("EventId");
                    var predicate = row["Predicate"]?.Value<string>("Kind");
                    var eventLabel = string.IsNullOrEmpty(eventId) || eventId == "0" ? "无显式事件" : $"事件 {eventId}";
                    var condition = string.IsNullOrEmpty(predicate) || predicate == "none" ? "无显式条件" : $"条件 {predicate}";
                    return $"#{triggerId}（{eventLabel}，{condition}）";
                });
                summary.Add($"触发：所有者 Trigger {string.Join("、", triggers)}{More(triggerIds.Length, StageLimit)}。");
            }
            var processes = root.Children.Where(node => node.Kind == Luban + "continuous_processes").ToArray();
            if (processes.Length > 0)
            {
                var processIds = Ids(passive, "ContinuousProcessIds").Where(value => value > 0).ToArray();
                summary.Add($"持续过程：{string.Join("、", processIds.Take(StageLimit).Select(value => $"#{value}"))}{More(processIds.Length, StageLimit)}。展开对应节点查看配置，不把过程时长当作效果的解除条件。");
            }
        }

        private static void SummarizeCast(ExplainNode root, List<string> summary)
        {
            var flows = root.Children.Where(node => node.Kind == Flows).ToArray();
            if (flows.Length == 0)
            {
                summary.Add("流程：未绑定预施法或施法 Flow，不推断运行时行为。");
                return;
            }
            foreach (var flow in flows)
            {
                var stages = MobaExplainSkillFlowSection.ChildPhases(flow);
                if (stages.Count == 0)
                {
                    summary.Add($"{flow.Title}：{(flow.Severity == ExplainSeverity.Error ? "发布引用缺失" : "未读取到阶段")}。");
                    continue;
                }

                summary.Add($"{flow.Title}：{string.Join(" → ", stages.Take(StageLimit).Select(StageLabel))}{More(stages.Count, StageLimit)}。");
                var commit = DescendantPhases(flow).FirstOrDefault(stage =>
                    MobaExplainSkillFlowSection.TryGetPhase(stage, out var phase) && phase.Type == SkillPhaseType.CommitPoint);
                if (commit != null)
                    summary.Add($"显式提交点：{commit.Title}。仅在该阶段到达且条件允许时提交。");
            }
            summary.Add("箭头表示顶层配置顺序；分支和等待按各自条件推进。Flow 结束不代表子对象一同结束。");
        }

        private static IEnumerable<ExplainNode> DescendantPhases(ExplainNode parent)
        {
            foreach (var stage in MobaExplainSkillFlowSection.ChildPhases(parent))
            {
                yield return stage;
                foreach (var child in DescendantPhases(stage)) yield return child;
            }
        }

        private static string StageLabel(ExplainNode node)
        {
            if (!MobaExplainSkillFlowSection.TryGetPhase(node, out var phase)) return node.Title;
            var label = MobaExplainSkillFlowSection.PhaseLabel(phase.Type);
            if (phase.DurationMs.HasValue) return $"{label}（阶段 {phase.DurationMs} ms）";
            return phase.Type is SkillPhaseType.Parallel or SkillPhaseType.Race ? $"{label}（分支）" : label;
        }

        private static string More(int count, int limit) => count > limit ? $"等 {count} 项" : "";
    }

    /// <summary>
    /// 首屏只展示玩法、证据来源和用例入口，不从用例名字或对象引用推断实测结论。
    /// </summary>
    internal sealed class MobaExplainGameplaySection : IExplainDetailsSectionProvider
    {
        private sealed class Overview
        {
            internal bool Passive;
            internal IReadOnlyList<string> Facts;
            internal IReadOnlyList<(string Label, string Text)> Steps;
            internal IReadOnlyList<BattleScenarioCaseEntry> Cases;
            internal string SkillId;
        }

        private static readonly ConditionalWeakTable<ExplainNode, Overview> Overviews = new();

        public int Priority => 200;

        internal static void Attach(ExplainNode node, bool passive, IReadOnlyList<string> facts,
            IReadOnlyList<(string Label, string Text)> steps, IReadOnlyList<BattleScenarioCaseEntry> cases, string skillId = null) =>
            Overviews.Add(node, new Overview { Passive = passive, Facts = facts, Steps = steps, Cases = cases, SkillId = skillId });

        public bool CanProvide(ExplainNode node, ExplainDetailsContext context) => node != null && Overviews.TryGetValue(node, out _);

        public void Build(VisualElement container, ExplainNode node, ExplainDetailsContext context)
        {
            if (!Overviews.TryGetValue(node, out var overview)) return;
            var panel = new VisualElement { name = "moba-gameplay-overview", style = { marginBottom = 10,
                paddingLeft = 12, paddingRight = 12, paddingTop = 10, paddingBottom = 8,
                backgroundColor = new Color(0.23f, 0.48f, 0.65f, 0.13f) } };
            panel.Add(Text(overview.SkillId != null ? "选择一个步骤排查" : overview.Passive ? "被动如何生效" : "这个技能怎么打", bold: true, size: 17));
            if (overview.SkillId != null) panel.Add(Text("在玩法流程点「查看依据」，核对规则、修改位置与验证方法。"));
            if (overview.Facts.Count > 0) panel.Add(Text(string.Join("   ·   ", overview.Facts)));
            if (overview.Steps.Count > 0)
            {
                foreach (var step in overview.Steps)
                {
                    panel.Add(Text(step.Label, bold: true));
                    panel.Add(Text(step.Text, size: 14));
                }
                panel.Add(Text("来自已发布配置中可识别的玩法动作。只说明列出的分支，不保证实战触发，也不涵盖全部条件。"));
            }
            else if (overview.SkillId == null && (!overview.Passive || overview.Cases.Count == 0))
                panel.Add(Text("当前没有足够的配置证据解释具体玩法。可查看配置细节" + (overview.Cases.Count > 0 ? "，或从下方用例了解具体场景。" : "。")));

            if (overview.Cases.Count > 0)
            {
                panel.Add(Text(overview.SkillId != null ? "技能级用例" : overview.Passive ? "在什么情况下触发？" : "看一个实战例子", bold: true, size: 14));
                panel.Add(Text(overview.SkillId == null ? "以下是用例目标，不是本次运行结果。" : "用已发布配置运行。技能级用例不一定验证每个步骤。"));
                var idText = overview.SkillId ?? node.NodeId.Substring(node.NodeId.LastIndexOf('/') + 1);
                if (int.TryParse(idText, out var id))
                    foreach (var entry in overview.Cases.Take(overview.Passive ? 3 : 2))
                    {
                        var separator = entry.Label.IndexOf('：');
                        var caption = separator >= 0 && separator < entry.Label.Length - 1 ? entry.Label.Substring(separator + 1) : entry.Label;
                        panel.Add(new Button(() =>
                            {
                                if (overview.SkillId != null && MobaExplainSelectionSection.For(node).Acceptance is { } scope)
                                    scope.SelectedPath = entry.Path;
                                MobaSkillPreviewWindow.OpenSkill(id, overview.Passive, node.Title, casePath: entry.Path,
                                    returnToExplanation: context?.CaptureReturn());
                            })
                            { name = "moba-overview-case-" + entry.CaseId, text = overview.SkillId == null ? caption : "运行用例 · " + caption,
                                tooltip = entry.CaseId, style = { whiteSpace = WhiteSpace.Normal, unityTextAlign = TextAnchor.MiddleLeft } });
                    }
            }
            else if (overview.SkillId != null) panel.Add(Text("这个技能暂无已保存用例。先从步骤的「查看依据」核对配置；没有用例不代表技能失败。"));
            container.Insert(Math.Min(1, container.childCount), panel);
        }

        private static Label Text(string text, bool bold = false, int size = 12) => new(text) { style =
            { whiteSpace = WhiteSpace.Normal, fontSize = size, marginBottom = 4,
                unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal } };
    }
}
