using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.Explain;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Share.Config;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;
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
                foreach (var point in details.RulePoints) AddTrigger(stage, point.TriggerId, point.Boundary, phase, 0);
                foreach (var point in details.Points.OrderBy(point => point.AtMs))
                    AddTrigger(stage, point.TriggerId, point.AtMs == 0 ? "阶段开始时" : $"阶段开始 {Seconds(point.AtMs)}后", phase, 0, point.AtMs);
                foreach (var nested in MobaExplainSkillFlowSection.ChildPhases(phase)) AddPhase(stage, nested);
                if (!stage.HasChildren) parent.Children.Remove(stage);

                static string PhaseParentLabel(ExplainNode parent) => parent.Title switch
                {
                    "并行" => "并行分支",
                    "竞争" => "竞争分支",
                    _ => "阶段"
                };
            }

            ExplainNode AddTrigger(ExplainNode parent, int id, string label, ExplainNode phase, int depth, int? pointMs = null)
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
                    var predicate = trigger?["Predicate"]?.Value<string>("Kind");
                    var group = Card(parent, label, context, $"trigger:{id}:{(pointMs.HasValue ? pointMs.Value + "ms" : label)}");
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
                    if (trigger == null)
                    {
                        group.Severity = ExplainSeverity.Warning;
                        group.SummaryLines.Add($"发布 Trigger #{id} 缺失；不推断效果。");
                        return group;
                    }
                    if (!string.IsNullOrEmpty(predicate) && predicate != "none")
                    {
                        group.Title += " · 条件满足时";
                        stepPaths[group] = Join(stepPaths[parent], group.Title);
                        selection.Location = stepPaths[group];
                        selection.Facts.Add(("触发条件", "有判定规则；此处未静态翻译，请查看对应 Trigger。"));
                    }
                    if (trigger["ExecutionRoot"] is JObject execution) ReadExecution(execution, group, 0);
                    else if (trigger["Actions"] is JArray actions)
                        foreach (var action in actions.OfType<JObject>()) ReadAction(action, group);
                    else if (rulePath != null)
                    {
                        group.SummaryLines.Add("此规则使用独立的运行时规则源，请打开规则源查看条件与结果。");
                        return group;
                    }
                    if (group.HasChildren) return group;
                    parent.Children.Remove(group);
                    return null;

                    void ReadExecution(JObject executionNode, ExplainNode target, int nesting)
                    {
                        if (nesting >= 12 || visited++ >= 100) { incomplete = true; return; }
                        switch (executionNode.Value<string>("Kind"))
                        {
                            case "Action":
                                if (executionNode["Action"] is JObject action) ReadAction(action, target);
                                break;
                            case "Sequence":
                                ReadChildren("Children", target);
                                break;
                            case "If":
                                var maxDistance = label == "飞行结束时" && IsMaxDistanceCondition(executionNode["Condition"]);
                                AddBranch("Children", maxDistance ? "飞行达到最远距离时" : "当规则条件满足时",
                                    maxDistance ? "仅投射物因达到最远距离而结束时成立。" : "条件尚未静态翻译，请查看对应 Trigger。");
                                AddBranch("ElseChildren", "否则", "同级条件不成立时进入此分支。");
                                break;
                            default:
                                incomplete = true;
                                var unknown = Card(target, "查看未展开的规则结构", context);
                                unknown.SummaryLines.Add("未静态解释此结构的调度、条件或结果。");
                                break;
                        }

                        void ReadChildren(string field, ExplainNode branch)
                        {
                            if (executionNode[field] is not JArray children) return;
                            foreach (var child in children.OfType<JObject>()) ReadExecution(child, branch, nesting + 1);
                        }

                        void AddBranch(string field, string title, string condition)
                        {
                            var branch = Card(target, title, context);
                            branch.RelationEdgeLabel = field == "ElseChildren" ? "否则" : "条件成立";
                            var branchDetails = MobaExplainSelectionSection.For(branch);
                            branchDetails.Evidence = selection.Evidence;
                            branchDetails.Facts.Add(("分支条件", condition));
                            ReadChildren(field, branch);
                            if (!branch.HasChildren) target.Children.Remove(branch);
                        }
                    }

                    void ReadAction(JObject action, ExplainNode target)
                    {
                        if (action["ActionId"]?.Type != JTokenType.Integer) return;
                        var actionId = action.Value<int>("ActionId");
                        var args = action["Args"] as JObject;
                        if (IsAction(actionId, ShootProjectile)) AddObject("发射飞行物", Projectiles, ProjectileEvents);
                        else if (IsAction(actionId, SpawnArea)) AddObject("生成效果区域", Areas, AreaEvents);
                        else if (IsAction(actionId, SpawnAreaBatch) || IsAction(actionId, SpawnAreaPattern))
                            AddObject("生成多个效果区域", Areas, AreaEvents);
                        else if (IsAction(actionId, AddBuff)) AddObject("施加状态", Buffs, BuffEvents);
                        else if (IsAction(actionId, RemoveBuff)) AddObject("移除状态", Buffs, null);
                        else if (IsAction(actionId, SourceBuff) && ReadObjectReferences(action).Any())
                            AddObject("检查来源状态", Buffs, null);
                        else if (IsAction(actionId, GiveDamage))
                        {
                            var damage = Card(target, "对符合规则的目标造成伤害", context);
                            MobaExplainSelectionSection.For(damage).PublishedAction = action;
                            AddDamageQuery(damage, args);
                        }
                        else if (IsAction(actionId, Pull)) AddMotion(ConstantId(args?["direction_mode"]) == 3
                            ? "将符合规则的目标推离作用中心" : "使符合规则的目标发生强制位移", AbilityKit.Combat.MotionSystem.Core.MotionGroups.Control);
                        else if (IsAction(actionId, Heal)) Card(target, "为符合规则的目标恢复生命", context);
                        else if (IsAction(actionId, AddShield))
                        {
                            var shield = Card(target, "为符合规则的目标添加护盾", context);
                            var shieldDetails = MobaExplainSelectionSection.For(shield);
                            shieldDetails.Evidence = $"Trigger #{id} · 添加护盾";
                            var self = ConstantNumber(args, "target_self", "targetself", "self");
                            shieldDetails.Facts.Add(("目标", self.HasValue && self.Value != 0 ? "施法者自身" : "由触发规则选择"));
                            var frames = ConstantNumber(args, "duration_frames", "durationframes", "frames");
                            var milliseconds = ConstantNumber(args, "duration_ms", "durationms", "duration", "duration_millis");
                            if (frames is > 0) shieldDetails.Facts.Add(("配置时长", $"{frames:0} 帧"));
                            else if (frames.HasValue && milliseconds is > 0 && milliseconds <= int.MaxValue)
                                shieldDetails.Facts.Add(("配置时长", Seconds((int)milliseconds.Value)));
                            if (args?["magnitude_type"] != null) shieldDetails.Facts.Add(("护盾量", "由规则计算；不是固定结算值。"));
                        }
                        else if (IsAction(actionId, AdvanceGameplayCounter)) Card(target, "推进玩法计数（按规则累积）", context);
                        else if (IsAction(actionId, ConsumeGameplayCounter)) Card(target, "消耗玩法计数", context);
                        else if (IsAction(actionId, Dash) || IsAction(actionId, Jump))
                            AddMotion("按规则移动或突进", AbilityKit.Combat.MotionSystem.Core.MotionGroups.Ability);
                        else if (IsAction(actionId, Blink)) Card(target, "按规则移动或突进", context);

                        void AddDamageQuery(ExplainNode damage, JObject arguments)
                        {
                            if (!TryFindUniqueArgument(arguments, out var configuredQuery, "query_template_id", "querytemplateid",
                                "target_query_id", "targetqueryid", "target_query_template_id", "targetquerytemplateid")) return;
                            var queryId = ConstantId(configuredQuery);
                            if (queryId <= 0) return;
                            const string table = Luban + MobaTargetQueryWorkbook.TableId;
                            var query = _content.Find(table, queryId);
                            if (query == null) return;
                            var details = MobaExplainSelectionSection.For(damage);
                            details.Facts.Add(("伤害选敌配置（已发布）", $"#{queryId} · {query.Value<string>("Name")}"));
                            if (query["Rules"] is JArray rules)
                            {
                                var circles = rules.OfType<JObject>().Where(rule => rule.Value<int>("Kind") ==
                                    (int)AbilityKit.Demo.Moba.Share.Config.SearchTargetRuleKind.CircleShape).ToArray();
                                if (circles.Length == 1 && circles[0].Value<float>("Radius") > 0)
                                    details.Facts.Add(("伤害选敌 · 圆形规则半径", FormatRadius(circles[0].Value<float>("Radius"))));
                            }
                            if (!MobaExplainWorkbenchTools.HasWorkbookSource(table, repository)) return;
                            var edit = ExplainAction.Navigate("编辑伤害选敌 / 范围预览",
                                MobaExplainWorkbenchTools.Route("target_query", Id(queryId)));
                            details.PrimaryAction = edit;
                            damage.Actions.Add(edit);
                        }

                        void AddMotion(string title, int defaultGroup)
                        {
                            var card = Card(target, title, context);
                            var configured = ConstantNumber(args, "motion_group_id", "motiongroupid", "motion_group", "motiongroup", "group_id", "groupid");
                            var group = configured is double number && number >= int.MinValue && number <= int.MaxValue && number == Math.Truncate(number)
                                ? number > 0 ? (int)number : defaultGroup : (int?)null;
                            var details = MobaExplainSelectionSection.For(card);
                            details.Facts.Add(("运动组", group.HasValue ? $"#{group.Value} · 控制叠加和压制" : "由规则动态决定"));
                            card.Actions.Add(ExplainAction.Navigate("编辑运动组 / 轨迹预览", MobaExplainWorkbenchTools.Route("motion_group",
                                group?.ToString(System.Globalization.CultureInfo.InvariantCulture))));
                            card.Actions.Add(MobaExplainWorkbenchTools.TriggerSourceAction(id, rulePath));
                        }

                        void AddObject(string title, string table, (string Field, string Event)[] events)
                        {
                            var effect = Card(target, title, context);
                            var effectDetails = MobaExplainSelectionSection.For(effect);
                            effectDetails.PublishedAction = action;
                            effectDetails.Evidence = selection.Evidence;
                            effectDetails.RuleSource = selection.RuleSource;
                            var references = ReadObjectReferences(action).ToArray();
                            if (!references.Any(reference => reference.Table == table))
                                Warn(effect, "规则没有可静态定位的对象模板。");
                            foreach (var reference in references)
                            {
                                var objectId = reference.Id;
                                var config = objectId > 0 ? _content.Find(reference.Table, objectId) : null;
                                var category = ObjectGroups.First(group => group.Table == reference.Table).Title;
                                if (config == null)
                                {
                                    Warn(effect, objectId > 0 ? $"{category} #{objectId} 的发布引用缺失。" : $"{category}无法静态定位，请查看源规则。");
                                    continue;
                                }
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
                                (BattleDiagnosticEventKind? Event, string Trace) binding = reference.Action switch
                                {
                                    AddBuff => (BattleDiagnosticEventKind.BuffAdded, "BuffApply"),
                                    RemoveBuff => (null, "BuffRemove"),
                                    SpawnArea or SpawnAreaBatch or SpawnAreaPattern => (BattleDiagnosticEventKind.AreaSpawned, "AreaSpawn"),
                                    ShootProjectile when reference.Table == Projectiles => (BattleDiagnosticEventKind.ProjectileSpawned, "ProjectileLaunch"),
                                    _ => default
                                };
                                if (binding.Trace != null)
                                {
                                    var check = new MobaExplainStepAcceptance.Binding(DiagnosticDefinition(reference.Table), objectId,
                                        binding.Trace, binding.Event);
                                    effectDetails.Binding = check;
                                    acceptance.Register(check);
                                }
                                foreach (var edit in related.Details.Actions)
                                    if (edit.NavigateTo?.Kind != "open_file") effect.Actions.Add(edit);
                                if (reference.Action == SpawnArea)
                                {
                                    var radiusSource = ReadSpawnAreaRadius(action);
                                    effectDetails.Facts.Add(("生成半径来源（已发布规则）", radiusSource));
                                    effectDetails.PrimaryAction = radiusSource != TemplateAreaRadius ? route
                                        : related.Details.Actions.FirstOrDefault(edit => edit.NavigateTo?.Kind == "open_editor") ?? route;
                                }
                                if (reference.Table == table && events != null) AddCallbacks(config, related);
                            }

                            void AddCallbacks(JObject config, ExplainRelationObject related)
                            {
                                if (config.Value<int>("DurationMs") > 0) effect.SummaryLines.Add("模板持续：" + Seconds(config.Value<int>("DurationMs")));
                                if (config.Value<float>("Radius") > 0)
                                {
                                    var radius = FormatRadius(config.Value<float>("Radius"));
                                    effect.SummaryLines.Add($"模板默认半径：{radius}");
                                    effectDetails.Facts.Add(("模板默认半径", radius));
                                }
                                foreach (var callback in events)
                                {
                                    var ids = config[callback.Field]?.Type == JTokenType.Integer
                                        ? new[] { config.Value<int>(callback.Field) } : Ids(config, callback.Field);
                                    foreach (var next in ids.Distinct())
                                    {
                                        var callbackStep = AddTrigger(effect, next, (table, callback.Field) switch
                                        {
                                            (Projectiles, "OnExitTriggerIds") => "飞行结束时",
                                            (Projectiles, "OnHitEffectId" or "OnHitTriggerIds") => "飞行物命中时",
                                            (Areas, "OnEnterTriggerIds") when config.Value<bool>("ConsumeOnFirstEnter") => "第一个符合条件的单位进入区域时",
                                            (Areas, "OnEnterTriggerIds") => "符合条件的单位进入区域时",
                                            (Areas, "OnDelayTriggerIds") when config.Value<int>("DelayMs") > 0 => $"区域布置 {Seconds(config.Value<int>("DelayMs"))}后",
                                            _ => callback.Event.EndsWith("时", StringComparison.Ordinal) ? callback.Event : callback.Event + "时"
                                        }, phase, depth + 1);
                                        if (callbackStep == null) continue;
                                        callbackStep.RelationEdgeLabel = "回调";
                                        var trace = (table, callback.Field) switch
                                        {
                                            (Areas, "OnEnterTriggerIds") => "AreaEnter",
                                            (Projectiles, "OnHitEffectId" or "OnHitTriggerIds") => "ProjectileHit",
                                            _ => null
                                        };
                                        MobaExplainSelectionSection.For(callbackStep).Binding = new MobaExplainStepAcceptance.Binding(
                                            DiagnosticDefinition(table), config.Value<int>("Id"), trace, null, callback.Event);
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

        private static double? ConstantNumber(JObject args, params string[] aliases)
        {
            var argument = aliases.Select(alias => args?.GetValue(alias, StringComparison.OrdinalIgnoreCase)).FirstOrDefault(token => token != null);
            if (argument == null) return 0;
            if (argument is not JObject value || value.Value<string>("Kind") != "Const" || (value.Value<double?>("Scale") ?? 1) != 1) return null;
            if (value["ConstValue"] == null) return 0;
            return value["ConstValue"].Type is JTokenType.Float or JTokenType.Integer ? value.Value<double>("ConstValue") : null;
        }

        private static bool IsMaxDistanceCondition(JToken condition) =>
            condition?["Nodes"] is JArray { Count: 1 } nodes && nodes[0] is JObject comparison &&
            condition.Value<string>("Kind") == "expr" && comparison.Value<string>("Kind") == "CompareNumeric" &&
            comparison.Value<string>("CompareOp") == "Equal" && comparison["Left"] is JObject field &&
            field.Value<string>("Kind") == "PayloadField" && field.Value<double?>("Scale") == 1 &&
            field.Value<int>("FieldId") == MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.ProjectileExitReason) &&
            comparison["Right"] is JObject value && value.Value<double?>("Scale") == 1 &&
            ConstantId(value) == (int)ProjectileExitReason.MaxDistance;
    }
}
