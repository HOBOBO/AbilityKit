using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.Explain;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Triggering.Runtime.Plan;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;
using static AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaStaticPlanReader;
using static AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaExplainWorkbench
    {
        private ExplainNode BuildGameplayRelations(ExplainTreeRoot tree, JObject row, bool passive,
            Dictionary<(string Table, int Id), ExplainNode> objectCards, Lazy<string> repository,
            IReadOnlyList<BattleScenarioCaseEntry> cases)
        {
            var root = tree.Root;
            var overview = Node(root.Title, "gameplay_relation", root.NodeId + "/gameplay");
            overview.ReturnAnchor = "overview";
            overview.TechnicalDetailsLabel = "等级与发布配置";
            var skillId = row.Value<int>("Id");
            var revision = passive ? null : PublishedRevision();
            var acceptance = new MobaExplainStepAcceptance.Scope(skillId, passive, root.Title,
                root.Children.Where(node => node.Kind == Heroes).Select(node => node.Title).ToArray(), cases, revision);
            var overviewDetails = MobaExplainSelectionSection.For(overview);
            overviewDetails.Acceptance = acceptance;
            overviewDetails.SkillOverview = true;
            overviewDetails.Location = "技能总览";
            overviewDetails.RuleSource = root.Source;
            overview.Actions.AddRange(root.Actions);
            overview.SummaryLines.Add("根据已发布配置解释玩法，不是实战回放。");
            if (row.Value<int>("CooldownMs") > 0) overview.SummaryLines.Add("基础冷却：" + Seconds(row.Value<int>("CooldownMs")));
            if (row.Value<float>("Range") > 0) overview.SummaryLines.Add($"基础施法距离：{row.Value<float>("Range"):0.##}");
            var levels = root.Children.FirstOrDefault(node => node.Kind == Luban + "skill_level_tables");
            if (levels != null) overview.Actions.AddRange(levels.Actions.Where(action => action.NavigateTo?.Kind == "open_editor"));
            var levelTable = _content.Find(Luban + "skill_level_tables", row.Value<int>("LevelTableId"));
            if (levelTable?["Levels"] is JArray levelRows)
            {
                var index = 0;
                foreach (var level in levelRows.OfType<JObject>())
                    overview.SummaryLines.Add($"等级 {++index}：冷却 {Seconds(level.Value<int>("CooldownMs"))}，消耗 {level["Cost"]}。");
            }

            var active = new HashSet<int>();
            var routes = new Dictionary<int, ExplainAction>();
            var objects = new Dictionary<(string Table, int Id), ExplainRelationObject>();
            var stepPaths = new Dictionary<ExplainNode, string> { [overview] = "" };
            var nextNode = 0;
            var visited = 0;
            var incomplete = false;
            if (passive)
            {
                foreach (var id in Ids(row, "TriggerIds")) AddTrigger(overview, id, "被动触发时", null, 0);
                foreach (var id in Ids(row, "ContinuousProcessIds").Where(id => id > 0))
                {
                    var process = _content.Find(Luban + "continuous_processes", id);
                    var group = Card(overview, process == null ? "持续过程缺失" : "持续过程运行时", anchor: "process:" + id);
                    group.RelationEdgeLabel = "持续";
                    BindRow(group, Luban + "continuous_processes", id);
                    if (process == null) group.Severity = ExplainSeverity.Warning;
                    foreach (var trigger in Ids(process, "TriggerIds")) AddTrigger(group, trigger, "过程绑定的触发规则", null, 0);
                    foreach (var trigger in Ids(process, "IntervalTriggerIds")) AddTrigger(group, trigger, "每次间隔到达时", null, 0);
                    if (!group.HasChildren) group.SummaryLines.Add("没有可直接展开的触发规则；不能从过程绑定推断最终效果。");
                }
            }
            else
            {
                foreach (var flow in root.Children.Where(node => node.Kind == Flows))
                    foreach (var phase in MobaExplainSkillFlowSection.ChildPhases(flow)) AddPhase(overview, phase);
            }

            if (!overview.HasChildren) overview.SummaryLines.Add("没有足够的发布配置解释关键步骤，请查看全部依赖。");
            if (incomplete) overview.SummaryLines.Add("部分分支未展开，请查看对应源规则或全部依赖。");
            foreach (var category in ObjectGroups)
                tree.RelationObjects.AddRange(objects.Where(entry => entry.Key.Table == category.Table).Select(entry => entry.Value));
            return overview;

            string PublishedRevision()
            {
                try
                {
                    return MobaSkillFlowRevision.Compute(skillId, row.Value<int>("PreCastFlowId"), row.Value<int>("CastFlowId"), id =>
                        _content.Find(Flows, id) is JObject flow ? new SkillFlowMO(flow.ToObject<SkillFlowDTO>()) : null);
                }
                catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException)
                {
                    return null;
                }
            }

            void AddPhase(ExplainNode parent, ExplainNode phase)
            {
                if (!MobaExplainSkillFlowSection.TryGetPhase(phase, out var details)) return;
                var flowAction = phase.Actions.FirstOrDefault(action => action.NavigateTo?.EditorId == "moba_workbench/flow");
                var flowId = flowAction?.NavigateTo?.Extra?["value"];
                var stage = Card(parent, MobaExplainSkillFlowSection.PhaseLabel(details.Type), phase.Actions,
                    string.IsNullOrEmpty(details.PhaseId) ? "unidentified-phase" : $"flow:{flowId}:phase:{details.PhaseId}");
                if (string.IsNullOrEmpty(details.PhaseId)) stage.ReturnAnchor = null;
                stage.RelationEdgeLabel = PhaseParentLabel(parent);
                stage.Source = phase.Source;
                var selection = MobaExplainSelectionSection.For(stage);
                selection.RuleSource = phase.Source;
                selection.PrimaryAction = flowAction;
                selection.TimelineAction = phase.Actions.FirstOrDefault(action => action.NavigateTo?.EditorId == "moba_workbench/timeline");
                selection.Evidence = $"Flow 阶段 {details.PhaseId}";
                selection.DurationMs = details.DurationMs;
                selection.TimelinePoints = details.Points.Select(point => point.AtMs).ToArray();
                if (selection.TimelinePoints.Count > 0)
                    selection.Facts.Add(("配置打点", $"{selection.TimelinePoints.Count} 个"));
                foreach (var point in details.RulePoints) AddTrigger(stage, point.TriggerId, point.Boundary, phase, 0,
                    synopsisLead: parent == overview && details.Type == SkillPhaseType.RulePlan ? "" : null);
                foreach (var point in details.Points.OrderBy(point => point.AtMs))
                    AddTrigger(stage, point.TriggerId, point.AtMs == 0 ? "阶段开始时" : $"阶段开始 {Seconds(point.AtMs)}后", phase, 0, point.AtMs,
                        synopsisLead: parent == overview && details.Type == SkillPhaseType.Timeline
                            ? point.AtMs > 0 ? $"此阶段开始 {Seconds(point.AtMs)}后，" : "" : null);
                foreach (var nested in MobaExplainSkillFlowSection.ChildPhases(phase)) AddPhase(stage, nested);
                if (!stage.HasChildren) parent.Children.Remove(stage);

                static string PhaseParentLabel(ExplainNode parent) => parent.Title switch
                {
                    "并行" => "并行分支",
                    "竞争" => "竞争分支",
                    _ => "阶段"
                };
            }

            ExplainNode AddTrigger(ExplainNode parent, int id, string label, ExplainNode phase, int depth, int? pointMs = null,
                string sourceAnchor = null, string synopsisLead = null)
            {
                if (id <= 0) return null;
                if (depth >= 8 || visited++ >= 100 || !active.Add(id)) { incomplete = true; return null; }
                try
                {
                    var trigger = _content.Find(Triggers, id);
                    var rulePath = _content.RulePath(id);
                    if (!routes.TryGetValue(id, out var route))
                        routes.Add(id, route = MobaExplainWorkbenchTools.TriggerSourceAction(id, rulePath));
                    var context = (phase?.Actions ?? Enumerable.Empty<ExplainAction>()).Concat(new[] { route }).ToArray();
                    var group = Card(parent, label, context, $"trigger:{id}:{(pointMs.HasValue ? pointMs.Value + "ms" : label)}{sourceAnchor}");
                    group.RelationEdgeLabel = pointMs.HasValue ? "打点" : "触发";
                    var selection = MobaExplainSelectionSection.For(group);
                    selection.Evidence = $"Trigger #{id}";
                    selection.RuleId = id;
                    selection.IsRuleEntry = true;
                    selection.PrimaryAction = route;
                    selection.TimelineAction = null;
                    selection.RuleSource = rulePath != null ? ExplainSourceRef.File(rulePath) : ExplainSourceRef.TableRow(Triggers, Id(id));
                    if (pointMs.HasValue)
                    {
                        var stage = MobaExplainSelectionSection.For(parent);
                        selection.DurationMs = stage.DurationMs;
                        selection.TimelinePoints = stage.TimelinePoints;
                        selection.PointMs = pointMs;
                        if (stage.TimelineAction?.NavigateTo?.Extra?["value"] is string source)
                            selection.TimelineAction = MobaExplainWorkbenchTools.TimelinePointAction(source, id, pointMs.Value);
                    }
                    if (!_content.TryGetTriggerPlan(id, out var record))
                    {
                        group.Severity = ExplainSeverity.Warning;
                        group.SummaryLines.Add(trigger == null ? $"发布 Trigger #{id} 缺失；不推断效果。" : "生效触发计划不可读；不推断效果。");
                        return group;
                    }
                    selection.Facts.Add(("事件入口", RuleEventLabel(record)));
                    selection.Facts.Add(("计划级条件", RulePredicateLabel(record)));
                    if (synopsisLead != null && TryGetImmediateSequence(record, out _)) selection.SynopsisLead = synopsisLead;
                    if (record.Plan.HasPredicate)
                    {
                        group.Title += " · 条件满足时";
                        stepPaths[group] = Join(stepPaths[parent], group.Title);
                        selection.Location = stepPaths[group];
                        selection.Facts.Add(("触发条件", "有判定规则；此处未静态翻译，请查看对应 Trigger。"));
                    }
                    if (record.ExecutionRoot != null) ReadExecution(record.ExecutionRoot, group, 0, $"trigger[{id}].executionRoot");
                    else if (record.Plan.Actions != null)
                        for (var index = 0; index < record.Plan.Actions.Length; index++)
                            ReadAction(record.Plan.Actions[index], group, $"trigger[{id}].actions[{index}]");
                    if (group.HasChildren || record.Plan.HasPredicate) return group;
                    parent.Children.Remove(group);
                    return null;

                    void ReadExecution(ITriggerPlanExecutable executionNode, ExplainNode target, int nesting, string actionPath)
                    {
                        if (executionNode == null) return;
                        if (nesting >= 12 || visited++ >= 100) { incomplete = true; return; }
                        switch (executionNode)
                        {
                            case ActionCallTriggerPlanExecutable leaf:
                                ReadAction(leaf.Action, target, actionPath);
                                break;
                            case SequenceTriggerPlanExecutable sequence:
                                for (var index = 0; index < sequence.Children.Count; index++)
                                    ReadExecution(sequence.Children[index], target, nesting + 1, $"{actionPath}.children[{index}]");
                                break;
                            case IfTriggerPlanExecutable conditional:
                                var maxDistance = label == "飞行结束时" && IsMaxDistanceCondition(conditional.BranchCondition);
                                AddBranch(conditional.ThenBranch, false, maxDistance ? "飞行达到最远距离时" : "当规则条件满足时",
                                    maxDistance ? "仅投射物因达到最远距离而结束时成立。" : "条件尚未静态翻译，请查看对应 Trigger。");
                                AddBranch(conditional.ElseBranch, true, "否则", "同级条件不成立时进入此分支。");
                                break;
                            default:
                                incomplete = true;
                                var unknown = Card(target, "查看未展开的规则结构", context);
                                unknown.SummaryLines.Add("未静态解释此结构的调度、条件或结果。");
                                break;
                        }

                        void AddBranch(ITriggerPlanExecutable node, bool otherwise, string title, string condition)
                        {
                            if (node == null) return;
                            var branch = Card(target, title, context);
                            branch.RelationEdgeLabel = otherwise ? "否则" : "条件成立";
                            var branchDetails = MobaExplainSelectionSection.For(branch);
                            branchDetails.Evidence = selection.Evidence;
                            branchDetails.Facts.Add(("分支条件", condition));
                            ReadExecution(node, branch, nesting + 1, actionPath + (otherwise ? ".else" : ".then"));
                            if (!branch.HasChildren) target.Children.Remove(branch);
                        }
                    }

                    void ReadAction(ActionCallPlan action, ExplainNode target, string actionPath)
                    {
                        var actionId = action.Id.Value;
                        var displayName = ActionDisplayName(actionId);
                        var references = ReadObjectReferences(action).ToArray();
                        if (DeclaresTraceKind(actionId, MobaExecutionKind.ProjectileLaunch)) AddObject("发射飞行物", Projectiles);
                        else if (DeclaresTraceKind(actionId, MobaExecutionKind.AreaSpawn))
                            AddObject(IsAction(actionId, SpawnArea) ? "生成效果区域" : displayName ?? "生成效果区域", Areas);
                        else if (DeclaresTraceKind(actionId, MobaExecutionKind.BuffApply)) AddObject("施加状态", Buffs);
                        else if (DeclaresTraceKind(actionId, MobaExecutionKind.BuffRemove)) AddObject("移除状态", Buffs);
                        else if (IsAction(actionId, GiveDamage))
                            ActionCard("对符合规则的目标造成伤害", "对规则选中的目标造成伤害。");
                        else if (IsAction(actionId, Pull)) AddMotion(ConstantNumber(action, "direction_mode") == 3
                            ? "将符合规则的目标推离作用中心" : "使符合规则的目标发生强制位移", AbilityKit.Combat.MotionSystem.Core.MotionGroups.Control);
                        else if (IsAction(actionId, AddShield))
                        {
                            var shield = ActionCard("为符合规则的目标添加护盾");
                            var shieldDetails = MobaExplainSelectionSection.For(shield);
                            shieldDetails.Evidence = $"Trigger #{id} · 添加护盾";
                            var frames = ConstantNumber(action, "duration_frames");
                            var milliseconds = ConstantNumber(action, "duration_ms");
                            if (frames is > 0) shieldDetails.Facts.Add(("配置时长", $"{frames:0} 帧"));
                            else if (frames.HasValue && milliseconds is > 0 && milliseconds <= int.MaxValue)
                                shieldDetails.Facts.Add(("配置时长", Seconds((int)milliseconds.Value)));
                        }
                        else if (IsAction(actionId, Dash) || IsAction(actionId, Jump))
                            AddMotion("按规则移动或突进", AbilityKit.Combat.MotionSystem.Core.MotionGroups.Ability);
                        else
                        {
                            var reference = references.FirstOrDefault();
                            if (reference.Table != null) AddObject(displayName ?? reference.Action, reference.Table);
                            else if (displayName != null) ActionCard(displayName);
                        }

                        ExplainNode ActionCard(string title, string synopsis = null)
                        {
                            var card = Card(target, title, context);
                            var details = MobaExplainSelectionSection.For(card);
                            details.PublishedActionPath = actionPath;
                            details.SynopsisText = synopsis ?? $"配置动作：{title}。";
                            details.SynopsisPreferred = synopsis != null;
                            if (DeclaresAuthoringKind(action, MobaPlanActionArgKind.TargetRequest))
                            {
                                var self = ConstantNumber(action.Args, MobaActionTargetSchemaReader.Self.Aliases);
                                details.Facts.Add(("目标", self.HasValue ? self.Value != 0 ? "施法者自身" : "由触发规则选择" : "由规则动态决定"));
                                AddTargetQuery(card, IsAction(actionId, GiveDamage) ? "伤害选敌" : "选敌");
                            }
                            if (HasConfiguredMagnitude(action))
                                details.Facts.Add((IsAction(actionId, AddShield) ? "护盾量" : "效果量", "由规则计算；不是固定结算值。"));
                            return card;
                        }

                        void AddTargetQuery(ExplainNode card, string label)
                        {
                            var details = MobaExplainSelectionSection.For(card);
                            var configured = ConfiguredTargetQueryId(action);
                            if (!configured.HasValue)
                            {
                                details.Facts.Add(($"{label}配置（已发布）", "由规则取值，请查看源规则"));
                                return;
                            }
                            var queryId = configured.Value;
                            if (queryId <= 0) return;
                            const string table = Luban + MobaTargetQueryWorkbook.TableId;
                            var query = _content.Find(table, queryId);
                            if (query == null)
                            {
                                details.Facts.Add(($"{label}配置（已发布）", $"#{queryId} · 发布引用缺失"));
                                return;
                            }
                            details.Facts.Add(($"{label}配置（已发布）", $"#{queryId} · {query.Value<string>("Name")}"));
                            if (query["Rules"] is JArray rules)
                            {
                                var circles = rules.OfType<JObject>().Where(rule => rule.Value<int>("Kind") ==
                                    (int)AbilityKit.Demo.Moba.Share.Config.SearchTargetRuleKind.CircleShape).ToArray();
                                if (circles.Length == 1 && circles[0].Value<float>("Radius") > 0)
                                    details.Facts.Add(($"{label} · 圆形规则半径", FormatRadius(circles[0].Value<float>("Radius"))));
                            }
                            if (!MobaExplainWorkbenchTools.HasWorkbookSource(table, repository)) return;
                            var edit = ExplainAction.Navigate($"编辑{label} / 范围预览",
                                MobaExplainWorkbenchTools.Route("target_query", Id(queryId)));
                            details.PrimaryAction = edit;
                            card.Actions.Add(edit);
                        }

                        void AddMotion(string title, int defaultGroup)
                        {
                            var card = ActionCard(title);
                            var configured = ConstantNumber(action, "motion_group_id");
                            var group = configured is double number && number >= int.MinValue && number <= int.MaxValue && number == Math.Truncate(number)
                                ? number > 0 ? (int)number : defaultGroup : (int?)null;
                            var details = MobaExplainSelectionSection.For(card);
                            details.Facts.Add(("运动组", group.HasValue ? $"#{group.Value} · 控制叠加和压制" : "由规则动态决定"));
                            card.Actions.Add(ExplainAction.Navigate("编辑运动组 / 轨迹预览", MobaExplainWorkbenchTools.Route("motion_group",
                                group?.ToString(System.Globalization.CultureInfo.InvariantCulture))));
                            card.Actions.Add(MobaExplainWorkbenchTools.TriggerSourceAction(id, rulePath));
                        }

                        void AddObject(string title, string table)
                        {
                            var effect = ActionCard(title);
                            var effectDetails = MobaExplainSelectionSection.For(effect);
                            effectDetails.Evidence = selection.Evidence;
                            effectDetails.RuleSource = selection.RuleSource;
                            var primaryConfigs = new List<JObject>();
                            if (!references.Any(reference => reference.Table == table))
                                Warn(effect, "规则没有可静态定位的对象模板。");
                            foreach (var reference in references)
                            {
                                var objectId = reference.Id;
                                var config = objectId > 0 ? _content.Find(reference.Table, objectId) : null;
                                var category = ObjectGroups.First(group => group.Table == reference.Table).Title;
                                if (config == null)
                                {
                                    Warn(effect, objectId > 0 ? $"{category} #{objectId} 的发布引用缺失。" : $"{category}无法静态定位（{reference.Field}），请查看源规则。");
                                    continue;
                                }
                                if (reference.Table == table) primaryConfigs.Add(config);
                                var key = (reference.Table, objectId);
                                if (!objects.TryGetValue(key, out var related))
                                {
                                    if (!objectCards.TryGetValue(key, out var details))
                                        details = CreateObjectDetails(reference.Table, objectId, config, $"{root.NodeId}/object/{reference.Table}/{objectId}", repository);
                                    related = new ExplainRelationObject { Category = category, Details = details };
                                    objects.Add(key, related);
                                }
                                related.Uses.Add(new ExplainRelationObjectUse
                                {
                                    StepNodeId = effect.NodeId,
                                    Label = $"{reference.Role} · {stepPaths[effect]}"
                                });
                                effect.SummaryLines.Add($"{reference.Role}{category}：{related.Details.Title}");
                                effectDetails.Facts.Add(($"{reference.Role}{category}", related.Details.Title));
                                BattleDiagnosticEventKind? observation = reference.TraceKind switch
                                {
                                    MobaExecutionKind.BuffApply => BattleDiagnosticEventKind.BuffAdded,
                                    MobaExecutionKind.AreaSpawn => BattleDiagnosticEventKind.AreaSpawned,
                                    MobaExecutionKind.ProjectileLaunch => BattleDiagnosticEventKind.ProjectileSpawned,
                                    _ => null
                                };
                                if (reference.TraceKind != MobaExecutionKind.None)
                                {
                                    var check = new MobaExplainStepAcceptance.Binding(DiagnosticDefinition(reference.Table), objectId,
                                        reference.TraceKind.ToString(), observation);
                                    effectDetails.Bindings.Add(check);
                                    acceptance.Register(check);
                                }
                                foreach (var edit in related.Details.Actions)
                                    if (edit.NavigateTo?.Kind != "open_file") effect.Actions.Add(edit);
                                if (reference.RadiusSource is string radiusSource)
                                {
                                    effectDetails.Facts.Add(("生成半径来源（已发布规则）", radiusSource));
                                    effectDetails.PrimaryAction = radiusSource != TemplateAreaRadius ? route
                                        : related.Details.Actions.FirstOrDefault(edit => edit.NavigateTo?.Kind == "open_editor") ?? route;
                                }
                                var callbacks = ReadObjectCallbacks(reference.Table, reference.DeclaredKind, config);
                                if (callbacks != null) AddCallbacks(reference.Table, config, related, callbacks);
                            }

                            var synopsis = ObjectSynopsis();
                            if (synopsis != null)
                            {
                                effectDetails.SynopsisText = synopsis;
                                effectDetails.SynopsisPreferred = true;
                            }

                            string ObjectSynopsis()
                            {
                                if (table == Projectiles && primaryConfigs.Count == 1 && DeclaresTraceKind(actionId, MobaExecutionKind.ProjectileLaunch))
                                    return "投出一个飞行物。";
                                if (table == Areas && primaryConfigs.Count == 1 && DeclaresTraceKind(actionId, MobaExecutionKind.AreaSpawn))
                                {
                                    var radiusSource = references.FirstOrDefault(reference => reference.Table == Areas).RadiusSource;
                                    if (radiusSource == null) return null;
                                    var area = primaryConfigs[0];
                                    var radius = area.Value<float>("Radius");
                                    var areaLabel = Ids(area, "OnEnterTriggerIds").Any(value => value > 0) ? "触发区域" : "效果区域";
                                    var radiusNote = radiusSource == TemplateAreaRadius && radius > 0 ? $"模板默认半径：{FormatRadius(radius)}" : radiusSource;
                                    if (!IsAction(actionId, SpawnArea)) return $"{title}（{radiusNote}）。";
                                    return $"布置一个{areaLabel}（{radiusNote}）。";
                                }
                                if (table == Buffs && DeclaresTraceKind(actionId, MobaExecutionKind.BuffApply))
                                {
                                    var count = references.Count(reference => reference.Table == Buffs);
                                    if (count == 0) return null;
                                    if (primaryConfigs.Count != count) return "给规则选中的目标附加状态（部分或全部模板需查看规则）。";
                                    if (count > 1) return $"给规则选中的目标附加 {count} 种状态（分别使用各自模板）。";
                                    var duration = primaryConfigs[0].Value<int>("DurationMs");
                                    return duration > 0 ? $"给规则选中的目标附加状态（模板持续 {Seconds(duration)}）。" : "给规则选中的目标附加状态。";
                                }
                                return null;
                            }

                            void AddCallbacks(string callbackTable, JObject config, ExplainRelationObject related,
                                IEnumerable<(string Field, string Event, string Title, string SynopsisLead, MobaExecutionKind TraceKind, int TriggerId)> callbacks)
                            {
                                if (config.Value<int>("DurationMs") > 0) effect.SummaryLines.Add("模板持续：" + Seconds(config.Value<int>("DurationMs")));
                                if (config.Value<float>("Radius") > 0)
                                {
                                    var radius = FormatRadius(config.Value<float>("Radius"));
                                    effect.SummaryLines.Add($"模板默认半径：{radius}");
                                    effectDetails.Facts.Add(("模板默认半径", radius));
                                }
                                foreach (var callback in callbacks)
                                {
                                    var callbackStep = AddTrigger(effect, callback.TriggerId, callback.Title, phase, depth + 1,
                                        sourceAnchor: $":{callbackTable}:{config.Value<int>("Id")}:{callback.Field}",
                                        synopsisLead: selection.SynopsisLead != null && target == group ? callback.SynopsisLead : null);
                                    if (callbackStep == null) continue;
                                    callbackStep.RelationEdgeLabel = "回调";
                                    MobaExplainSelectionSection.For(callbackStep).Bindings.Add(new MobaExplainStepAcceptance.Binding(
                                        DiagnosticDefinition(callbackTable), config.Value<int>("Id"),
                                        callback.TraceKind == MobaExecutionKind.None ? null : callback.TraceKind.ToString(), null, callback.Event));
                                    related.Uses.Add(new ExplainRelationObjectUse
                                    {
                                        StepNodeId = callbackStep.NodeId,
                                        Label = $"回调 · {stepPaths[callbackStep]}",
                                        IsCallback = true
                                    });
                                }
                            }
                        }
                    }
                }
                finally { active.Remove(id); }
            }

            ExplainNode Card(ExplainNode parent, string title, IEnumerable<ExplainAction> actions = null, string anchor = null)
            {
                var card = Node(title, "gameplay_relation", overview.NodeId + "/step/" + ++nextNode);
                if (parent.ReturnAnchor != null)
                    card.ReturnAnchor = parent.ReturnAnchor + "/" + Uri.EscapeDataString(anchor ?? ("label:" + title));
                card.TechnicalDetailsLabel = "完整配置说明";
                card.RelationEdgeLabel = "结果";
                if (actions != null) card.Actions.AddRange(actions);
                parent.Children.Add(card);
                stepPaths.Add(card, Join(stepPaths[parent], title));
                var details = MobaExplainSelectionSection.For(card);
                var parentDetails = MobaExplainSelectionSection.For(parent);
                details.Location = stepPaths[card];
                details.Acceptance = acceptance;
                details.RuleSource = parentDetails.RuleSource;
                details.Evidence = parentDetails.Evidence;
                details.RuleId = parentDetails.RuleId;
                details.PrimaryAction = parentDetails.PrimaryAction;
                details.TimelineAction = parentDetails.TimelineAction;
                return card;
            }

            void Warn(ExplainNode node, string message)
            {
                node.Severity = ExplainSeverity.Warning;
                node.SummaryLines.Add(message);
            }
        }

        private static bool IsMaxDistanceCondition(ITriggerPlanCondition condition) =>
            condition is PredicateExprTriggerPlanCondition expression && expression.TryGetSingleNode(out var comparison) &&
            comparison.Kind == EBoolExprNodeKind.CompareNumeric &&
            comparison.CompareOp == AbilityKit.Triggering.Runtime.Config.ECompareOp.Equal &&
            comparison.Left.Kind == ENumericValueRefKind.PayloadField && IsUntransformed(comparison.Left) &&
            comparison.Left.FieldId == MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.ProjectileExitReason) &&
            ConstantId(comparison.Right) == (int)ProjectileExitReason.MaxDistance;
    }
}
