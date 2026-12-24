using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AbilityKit.Ability.Config.Authoring;
using AbilityKit.Ability.Editor;
using AbilityKit.Ability.Editor.Inspectors;
using AbilityKit.Ability.Editor.Utilities;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Eventing;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Editor.TriggerAuthoring;
using AbilityKit.Demo.Moba.Gameplay;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Events.Buff;
using AbilityKit.Demo.Moba.Events.Summon;
using AbilityKit.Demo.Moba.Events.Unit;
using AbilityKit.Demo.Moba.Gameplay.Structures;
using AbilityKit.Demo.Moba.Minions;
using AbilityKit.Demo.Moba.Predicates;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Game.Test.UnitTest;
using AbilityKit.Game.Editor;
using AbilityKit.Trace;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;

namespace AbilityKit.Demo.Moba.Diagnostics.Tests.TriggerAuthoring
{
    /// <summary>
    /// 检查生产项目的作者化目录与运行时生成清单，不用编辑器或运行时兜底目录代替正式接线。
    /// </summary>
    public sealed class MobaTriggerAuthoringContractTests
    {
        [Test]
        public void DefaultSkillCommitRule_CanCompileAsGlobalCallableWithoutChangingActions()
        {
            const int ruleId = 900101012;
            var project = LoadProject();
            var module = ReadProductionSource("moba-skills.trigger.json", ruleId);
            var compiled = BuildProductionDraft(project, module);
            var published = MobaExplainWorkbenchTools.ReadPublishedTriggerPlans();
            Assert.That(compiled.TryGetRecordByTriggerId(ruleId, out var actual), Is.True);
            Assert.That(published.TryGetRecordByTriggerId(ruleId, out var expected), Is.True);
            Assert.That((actual.Scope, actual.EventId, actual.Plan.Phase, actual.Plan.Priority, actual.Plan.HasPredicate,
                actual.Plan.ExecutionControl), Is.EqualTo((expected.Scope, expected.EventId, expected.Plan.Phase,
                expected.Plan.Priority, expected.Plan.HasPredicate, expected.Plan.ExecutionControl)));
            var actualActions = MobaEffectiveTriggerActions.Enumerate(actual, "commit").Select(leaf => leaf.Action).ToArray();
            var expectedActions = MobaEffectiveTriggerActions.Enumerate(expected, "commit").Select(leaf => leaf.Action).ToArray();
            Assert.That(actualActions.Select(action => action.Id), Is.EqualTo(expectedActions.Select(action => action.Id)));
            Assert.That(actualActions, Has.Length.EqualTo(2));
            Assert.That(actual.Scope, Is.EqualTo(TriggerPlanScope.Global));
            Assert.That(actual.EventId, Is.Zero);
            Assert.That(actual.Plan.HasPredicate, Is.False);
            Assert.That(actualActions[0].Id, Is.EqualTo(TriggeringConstants.GetActionId("consume_resource")));
            Assert.That(actualActions[1].Id, Is.EqualTo(TriggeringConstants.GetActionId("start_cooldown")));
            Assert.That(actualActions[0].Args["resource_type"].Ref, Is.EqualTo(NumericValueRef.Const(2)));
            Assert.That(actualActions[0].Args["amount"].Ref, Is.EqualTo(NumericValueRef.PayloadField(MobaBattlePayloadFields.FieldId("skill.cost"))));
            Assert.That(actualActions[1].Args["cooldown_ms"].Ref, Is.EqualTo(NumericValueRef.PayloadField(MobaBattlePayloadFields.FieldId("skill.cooldown_ms"))));
            for (int index = 0; index < actualActions.Length; index++)
            {
                Assert.That(actualActions[index].Args.Keys, Is.EquivalentTo(expectedActions[index].Args.Keys));
                foreach (var argument in expectedActions[index].Args)
                    Assert.That(actualActions[index].Args[argument.Key].Ref, Is.EqualTo(argument.Value.Ref), argument.Key);
                Assert.That(actualActions[index].ScheduleMode, Is.EqualTo(expectedActions[index].ScheduleMode));
            }
        }

        [Test]
        public void DefaultSkillReleaseRule_CanCompileAsGlobalCallableWithoutChangingPredicate()
        {
            const int ruleId = 900101011;
            var project = LoadProject();
            var module = ReadProductionSource("moba-skills.trigger.json", ruleId);
            var published = MobaExplainWorkbenchTools.ReadPublishedTriggerPlans();
            Assert.That(published.TryGetRecordByTriggerId(ruleId, out var record), Is.True);
            Assert.That(record.Plan.HasPredicate, Is.True);
            Assert.That(MobaEffectiveTriggerActions.Enumerate(record, "release"), Is.Empty);
            var asset = project.Modules.Single(candidate => candidate.Module.ModuleId == module.ModuleId);
            var context = TriggerAuthoringValidationContext.Create(asset);
            var result = TriggerAuthoringRuntimeExporter.Build(module, context);
            Assert.That(result.Success, Is.True, result.BuildMessage());
            var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
            Assert.That(prevalidated.Success, Is.True, prevalidated.BuildMessage());
            var json = TriggerAuthoringRuntimeExporter.Serialize(result.Database);
            Assert.That(TriggerAuthoringRuntimeExporter.Serialize(prevalidated.Database), Is.EqualTo(json));
            var compiled = new TriggerPlanJsonDatabase();
            compiled.LoadFromJson(json);
            Assert.That(compiled.TryGetRecordByTriggerId(ruleId, out var actual), Is.True);
            Assert.That((actual.Scope, actual.EventId, actual.Plan.Phase, actual.Plan.Priority, actual.Plan.HasPredicate,
                actual.Plan.ExecutionControl), Is.EqualTo((record.Scope, record.EventId, record.Plan.Phase,
                record.Plan.Priority, record.Plan.HasPredicate, record.Plan.ExecutionControl)));
            Assert.That(MobaEffectiveTriggerActions.Enumerate(actual, "release"), Is.Empty);
            var expectedNodes = record.Plan.PredicateExpr.Nodes;
            var actualNodes = actual.Plan.PredicateExpr.Nodes;
            Assert.That(actualNodes, Has.Length.EqualTo(expectedNodes.Length));
            Assert.That(actual.Scope, Is.EqualTo(TriggerPlanScope.Global));
            Assert.That(actual.EventId, Is.Zero);
            Assert.That(actualNodes.Select(node => node.Kind), Is.EqualTo(new[]
                { EBoolExprNodeKind.CompareNumeric, EBoolExprNodeKind.CompareNumeric, EBoolExprNodeKind.And }));
            Assert.That(actualNodes[0].CompareOp.ToString(), Is.EqualTo("GreaterThanOrEqual"));
            Assert.That(actualNodes[0].Left, Is.EqualTo(NumericValueRef.PayloadField(MobaBattlePayloadFields.FieldId("caster.resource.2"))));
            Assert.That(actualNodes[0].Right, Is.EqualTo(NumericValueRef.PayloadField(MobaBattlePayloadFields.FieldId("skill.cost"))));
            Assert.That(actualNodes[1].CompareOp.ToString(), Is.EqualTo("LessThanOrEqual"));
            Assert.That(actualNodes[1].Left, Is.EqualTo(NumericValueRef.PayloadField(MobaBattlePayloadFields.FieldId("skill.cooldown_remaining_ms"))));
            Assert.That(actualNodes[1].Right, Is.EqualTo(NumericValueRef.Const(0)));
            for (var index = 0; index < expectedNodes.Length; index++)
            {
                Assert.That((actualNodes[index].Kind, actualNodes[index].CompareOp, actualNodes[index].Left, actualNodes[index].Right),
                    Is.EqualTo((expectedNodes[index].Kind, expectedNodes[index].CompareOp, expectedNodes[index].Left, expectedNodes[index].Right)));
            }
        }

        [Test]
        public void WorkbookTriggerChoices_FollowBindingAndDirectCallContracts()
        {
            var plans = MobaExplainWorkbenchTools.ReadPublishedTriggerPlans();
            Assert.That(plans.TryGetRecordByTriggerId(30040001, out var listener), Is.True);
            Assert.That(plans.TryGetRecordByTriggerId(30040021, out var callback), Is.True);
            var events = TriggerEventDescriptorCatalog.FromProject(LoadProject());
            Assert.That(events.TryResolve(listener.EventName, out var definition), Is.True);
            Assert.That(definition.PayloadFields, Is.Not.Empty);
            var payload = MobaWorkbookTriggerPicker.DescribeEventPayload(events, listener);
            Assert.That(payload, Does.Contain(definition.PayloadType));
            Assert.That(payload, Does.Contain(definition.PayloadFields.First().Path));
            Assert.That(MobaWorkbookTriggerPicker.DescribeEventPayload(null, listener), Does.Contain("未提供"));
            Assert.That(MobaWorkbookTriggerPicker.DescribeEventPayload(events, callback), Is.EqualTo("不订阅事件。"));

            foreach (var table in new[] { "passive_skills", "buffs" })
            {
                var scope = MobaTableTriggerReferences.EditableField(table, "TriggerIds")?.Scope;
                Assert.That(scope, Is.EqualTo(TriggerPlanScope.OwnerBound));
                Assert.That(MobaWorkbookTriggerPicker.Matches(scope.Value, listener), Is.True);
                Assert.That(MobaWorkbookTriggerPicker.Matches(scope.Value, callback), Is.False);
                var ownerWithoutEvent = new TriggerPlanJsonDatabase.Record(19, null, 0, TriggerPlanScope.OwnerBound, default);
                Assert.That(MobaWorkbookTriggerPicker.Matches(scope.Value, ownerWithoutEvent), Is.False);
            }
            foreach (var column in new[] { "OnAddEffects", "OnRemoveEffects", "OnIntervalEffects" })
            {
                var scope = MobaTableTriggerReferences.EditableField("buffs", column)?.Scope;
                Assert.That(scope, Is.EqualTo(TriggerPlanScope.Global));
                Assert.That(MobaWorkbookTriggerPicker.Matches(scope.Value, callback), Is.True);
                Assert.That(MobaWorkbookTriggerPicker.Matches(scope.Value, listener), Is.False);
                var globalEvent = new TriggerPlanJsonDatabase.Record(19, listener.EventName, listener.EventId, TriggerPlanScope.Global, default);
                Assert.That(MobaWorkbookTriggerPicker.Matches(scope.Value, globalEvent), Is.True);
            }
            Assert.That(MobaTableTriggerReferences.EditableField("buff_hud_templates", "TriggerIds"), Is.Null);
        }

        [TestCase("", 23, true, "23")]
        [TestCase("17, 19", 23, true, "17, 19,23")]
        [TestCase("17, 19", 19, false, "17, 19")]
        [TestCase("17,", 19, false, "17,")]
        public void WorkbookTriggerChoices_AppendOnlyToValidDraftLists(string text, int id, bool appended, string expected)
        {
            var binding = MobaTableTriggerReferences.EditableField("buffs", "OnAddEffects").Value;
            Assert.That(MobaWorkbookTriggerPicker.TryApply(binding, text, id, out var value), Is.EqualTo(appended));
            Assert.That(value, Is.EqualTo(expected));
        }

        [TestCase("OnAddEffects", "Add", 30040000, 30040021)]
        [TestCase("OnRemoveEffects", "Remove", 32010404, 30010420)]
        [TestCase("OnIntervalEffects", "Interval", 10020301, 10020311)]
        public void BuffStageReferenceCheck_ReportsPublishedEntryContract(string column, string stage, int buffId, int id)
        {
            var binding = MobaTableTriggerReferences.EditableField("buffs", column).Value;
            Assert.That(binding.Stage.ToString(), Is.EqualTo(stage));
            Assert.That(binding.StagePayload, Does.Contain("BuffTriggerContext"));
            Assert.That(MobaWorkbookTriggerPicker.PickerLabel(binding), Does.Contain("阶段触发器"));
            Assert.That(MobaWorkbookTriggerPicker.TryApply(binding, "", id, out var draft), Is.True);
            Assert.That(draft, Is.EqualTo(id.ToString()));

            var index = new BattleTriggerAnalysisIndex();
            index.LoadReferences(MobaExplainWorkbenchTools.ReadPublishedConfig());
            Assert.That(index.References(id).Any(reference =>
                reference.Table == "buffs" && reference.RowId == buffId && reference.FieldPath == column), Is.True);
            var plans = MobaExplainWorkbenchTools.ReadPublishedTriggerPlans();
            Assert.That(plans.TryGetRecordByTriggerId(id, out var callable), Is.True);
            Assert.That(plans.TryGetRecordByTriggerId(30040001, out var listener), Is.True);
            var globalEvent = new TriggerPlanJsonDatabase.Record(listener.TriggerId, listener.EventName,
                listener.EventId, TriggerPlanScope.Global, default);
            Assert.That(MobaWorkbookTriggerPicker.DescribeReference(binding, id, callable, false).Severity, Is.EqualTo(MessageType.Info));
            var eventCheck = MobaWorkbookTriggerPicker.DescribeReference(binding, globalEvent.TriggerId, globalEvent, false);
            Assert.That(eventCheck.Severity, Is.EqualTo(MessageType.Warning));
            Assert.That(eventCheck.Message, Does.Contain("不使用订阅载荷"));
            Assert.That(MobaWorkbookTriggerPicker.DescribeReference(binding, listener.TriggerId, listener, false).Message, Does.Contain("OwnerBound"));
            Assert.That(MobaWorkbookTriggerPicker.DescribeReference(binding, id, callable, true).Message, Does.Contain("重复"));
            Assert.That(MobaWorkbookTriggerPicker.DescribeReference(binding, id, default, false).Message, Does.Contain("找不到"));
            Assert.That(MobaWorkbookTriggerPicker.DescribeReference(binding, 0, default, false).Message, Does.Contain("正整数"));
        }

        /// <summary>
        /// 手填阶段引用沿用同一载荷提示，未发布引用只提示、不阻断源表保存。
        /// </summary>
        [TestCase("buffs", "OnAddEffects")]
        [TestCase("projectiles", "OnHitEffectId")]
        [TestCase("aoes", "OnDelayTriggerIds")]
        public void DraftReferenceIssues_WarnAboutEventPayloadAndUnpublishedId(string table, string column)
        {
            const int globalEventId = 900001;
            const int unpublishedId = int.MaxValue;
            var plans = MobaExplainWorkbenchTools.ReadPublishedTriggerPlans();
            Assert.That(plans.TryGetRecordByTriggerId(unpublishedId, out _), Is.False);
            var binding = MobaTableTriggerReferences.EditableField(table, column).Value;
            var issues = new[] { globalEventId, unpublishedId }.SelectMany(id =>
                MobaWorkbookTriggerPicker.DraftReferenceIssues(binding, new[] { id }, () => plans)).ToArray();

            Assert.That(issues.Select(issue => issue.Severity), Is.EqualTo(new[] { MessageType.Warning, MessageType.Warning }));
            Assert.That(issues[0].Message, Does.Contain($"#{globalEventId}").And.Contain("不使用订阅载荷"));
            Assert.That(issues[1].Message, Does.Contain($"#{unpublishedId}").And.Contain("可先保存源表"));
        }

        [TestCase("projectiles", "OnSpawnTriggerIds", "ProjectileEventArgs", "无单目标 Actor")]
        [TestCase("projectiles", "OnHitEffectId", "ProjectileHitArgs", "包含命中目标")]
        [TestCase("projectiles", "OnArrivalTriggerIds", "ProjectileEventArgs", "SuspendAtDestination")]
        [TestCase("projectiles", "OnExitTriggerIds", "ProjectileEventArgs", "退场位置和原因")]
        [TestCase("aoes", "OnDelayTriggerIds", "AreaEventArgs", "无单目标 Actor")]
        [TestCase("aoes", "OnEnterTriggerIds", "AreaEventArgs", "穿越方向为 0")]
        [TestCase("aoes", "OnCrossTriggerIds", "AreaEventArgs", "非零穿越方向")]
        [TestCase("aoes", "OnExitTriggerIds", "AreaEventArgs", "不是区域到期事件")]
        [TestCase("aoes", "OnIntervalTriggerIds", "AreaEventArgs", "分别派发")]
        public void StageReferenceChoices_FollowDirectCallPayload(string table, string column, string payload, string detail)
        {
            var binding = MobaTableTriggerReferences.EditableField(table, column);
            Assert.That(binding.HasValue, Is.True);
            Assert.That(binding.Value.Scope, Is.EqualTo(TriggerPlanScope.Global));
            Assert.That(binding.Value.StagePayload, Does.Contain(payload).And.Contain(detail));
        }

        [TestCase("projectiles", "OnHitTriggerIds")]
        [TestCase("projectiles", "OnTickTriggerIds")]
        [TestCase("aoes", "OnExpireTriggerIds")]
        [TestCase("continuous_processes", "TriggerIds")]
        [TestCase("continuous_processes", "IntervalTriggerIds")]
        [TestCase("gameplays", "TriggerIds")]
        public void StageReferenceChoices_DoNotOfferFieldsOutsideProduction(string table, string column) =>
            Assert.That(MobaTableTriggerReferences.EditableField(table, column), Is.Null);

        [TestCase("projectiles", 32040101)]
        [TestCase("aoes", 42050201)]
        public void StageExplanation_OpensTheMappedProductionRow(string table, int id)
        {
            var node = ExplainNode.Create("阶段引用");
            MobaExplainWorkbenchTools.AddEditAction(node, MobaExplainPublishedContent.Luban + table, id, null);

            var target = node.Actions.Single(action => action.Name == "编辑 Trigger 引用").NavigateTo;
            Assert.That(target.EditorId, Is.EqualTo("moba_workbench/trigger_workbook"));
            Assert.That(target.Extra["phase"], Is.EqualTo(table));
            Assert.That(target.Extra["value"], Is.EqualTo(id.ToString()));
        }

        [Test]
        public void FlowDraft_UsesProjectIdAllocatorAndCompilesWithoutAnEventBinding()
        {
            var project = LoadProject();
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(project);
                module.Module.ModuleId = "flow_draft_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                var expectedId = TriggerAuthoringTriggerIdRefactor.NextAvailableId(module);
                var id = drawer.AddGlobalCallableDraft();
                var draft = module.Module.Triggers.Single();
                Assert.That(id, Is.EqualTo(expectedId));
                Assert.That(draft.Id, Is.EqualTo(id));
                Assert.That(draft.EntryMode, Is.EqualTo(TriggerEntryMode.Callable));
                Assert.That(draft.Scope, Is.EqualTo("global"));
                Assert.That(draft.Event, Is.Null.Or.Empty);
                Assert.That(draft.Actions.Type, Is.EqualTo("seq"));

                var original = project.Modules.SelectMany(asset => asset.Module.Triggers).Single(rule => rule.Id == 30040201);
                draft.Actions = UnityEngine.JsonUtility.FromJson<TriggerNodeData>(UnityEngine.JsonUtility.ToJson(original.Actions));
                var compile = TriggerAuthoringRuntimeExporter.Build(module.Module, TriggerAuthoringValidationContext.Create(module));
                Assert.That(compile.Success, Is.True, compile.BuildMessage());
                var compiled = compile.Database.Triggers.Single();
                Assert.That(compiled.EventId, Is.Zero);
                Assert.That(compiled.Scope, Is.EqualTo((int)AbilityKit.Triggering.Runtime.Config.Plans.TriggerPlanScope.Global));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(module);
            }
        }

        [TestCase("gameplay.time_expired", "global")]
        [TestCase("damage.apply.after", "owner")]
        public void AddSameEventRule_PreservesCatalogEventAndScopeWithoutCopyingLogic(string eventId, string scope)
        {
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(LoadProject());
                module.Module.ModuleId = "event_draft_contract";
                Assert.That(TriggerAuthoringValidationContext.Create(module).Events.TryResolve(eventId, out _), Is.True);
                var source = new TriggerDefinitionData
                {
                    Id = TriggerAuthoringTriggerIdRefactor.NextAvailableId(module), Event = eventId, Scope = scope,
                    Condition = new TriggerNodeData(), Actions = new TriggerNodeData(), Priority = 23
                };
                module.Module.Triggers.Add(source);
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                var draft = drawer.AddRuleForEvent(source);

                Assert.That(module.Module.Triggers, Is.EqualTo(new[] { source, draft }));
                Assert.That(draft.Id, Is.Not.EqualTo(source.Id));
                Assert.That(draft.EntryMode, Is.EqualTo(TriggerEntryMode.Event));
                Assert.That(draft.Event, Is.EqualTo(eventId));
                Assert.That(draft.Scope, Is.EqualTo(scope));
                Assert.That(draft.Condition, Is.Null);
                Assert.That(draft.Actions, Is.Not.SameAs(source.Actions));
                Assert.That(draft.Priority, Is.Zero);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(module);
            }
        }

        [TestCase(30040201, "技能 #30040201", ".EffectId", "open_editor", "moba/action_timeline/skill_30040201.json", typeof(SkillPipelineContext))]
        [TestCase(30040211, "投射物 #32040101", "OnHitEffectId", "open_file", "luban/moba/projectiles.json", typeof(ProjectileHitArgs))]
        [TestCase(30050511, "投射物 #32050501", "OnExitTriggerIds", "open_file", "luban/moba/projectiles.json", typeof(ProjectileEventArgs))]
        [TestCase(30060311, "区域 #42060301", "OnCrossTriggerIds", "open_file", "luban/moba/aoes.json", typeof(AreaEventArgs))]
        [TestCase(30040001, "被动 #30040000", "TriggerIds", "open_file", "luban/moba/passive_skills.json", typeof(DamageResult))]
        [TestCase(900101011, "技能 #10010101", ".RulePlan.TriggerIds", "open_file", "moba/skill_flows.json", typeof(SkillPipelineContext))]
        public void ExternalReferenceQuery_FindsPublishedCallers(int triggerId, string caller, string field, string kind, string path, Type payloadType)
        {
            var result = TriggerAuthoringExtensionRegistry.FindExternalTriggerReferences(LoadProject(), triggerId);

            Assert.That(result.Available, Is.True);
            Assert.That(result.Errors, Is.Empty);
            var reference = result.Locations.Single(location => location.Label.Contains(caller) && location.Label.Contains(field));
            Assert.That(reference.Navigate, Is.Not.Null);
            var index = new BattleTriggerAnalysisIndex();
            var (config, plans) = MobaExplainWorkbenchTools.ReadPublishedValidationInputs();
            index.LoadReferences(config);
            var location = index.References(triggerId).Single(item => item.Label == reference.Label);
            Assert.That(plans.TryGetRecordByTriggerId(triggerId, out var record), Is.True);
            Assert.That(BattleTriggerAnalysisIndex.ResolvePayloadType(location.Entry, record), Is.EqualTo(payloadType));
            Assert.That(reference.Note, Is.EqualTo(BattleTriggerAnalysisIndex.DescribeEntry(location.Entry, record)));
            Assert.That(reference.Note, Does.Contain(payloadType?.Name ?? "载荷类型未知"));
            var (action, note) = MobaTriggerAuthoringExtension.ResolveExternalReference(location, triggerId, new Dictionary<string, JArray>());
            Assert.That(note, Is.Null);
            Assert.That(reference.NavigationLabel, Is.EqualTo(action.Name));
            var target = action.NavigateTo;
            Assert.That(target.Kind, Is.EqualTo(kind));
            var expectedPath = MobaExplainPublishedContent.Package + "Resources/" + path;
            if (kind == "open_editor")
            {
                Assert.That(target.EditorId, Is.EqualTo("moba_workbench/timeline"));
                Assert.That(target.Extra["value"], Is.EqualTo(expectedPath));
                Assert.That(target.Extra["trigger"], Is.EqualTo(triggerId.ToString()));
                Assert.That(target.Extra["atMs"], Is.EqualTo("0"));
                Assert.That(location.PhaseId, Is.EqualTo("veigar_q_cast"));
            }
            else
            {
                Assert.That(target.FilePath, Is.EqualTo(expectedPath));
                Assert.That(target.Line, Is.GreaterThan(1));
                var line = File.ReadLines(MobaExplainPublishedContent.Absolute(target.FilePath)).ElementAt(target.Line - 1);
                Assert.That(line, Does.Contain($"\"{field.Split('.').Last()}\""));
                if (location.Entry == MobaTriggerEntryKind.SkillRulePlan)
                {
                    var content = new MobaExplainPublishedContent();
                    content.Refresh();
                    var rule = MobaSkillFlowWorkbench.DescribeTrigger(content, MobaSkillFlowWorkbench.ReadStageTriggerSources(), triggerId, false);
                    Assert.That(rule.Warning, Is.Null);
                    Assert.That(rule.Rule, Is.Null);
                    Assert.That(rule.Source, Does.EndWith("ability_moba_skills.Module.asset"));
                }
                else
                {
                    Assert.That(MobaExplainWorkbenchTools.TriggerSourceAction(triggerId, null).NavigateTo.Kind, Is.EqualTo("open_editor"));
                }
            }
        }

        [Test]
        public void ExternalReferenceQuery_DoesNotInferPayloadFromAnUnverifiedEntryOrEvent()
        {
            var entry = MobaTableTriggerReferences.Entry("passive_skills", "TriggerIds");
            var unknownEvent = new TriggerPlanJsonDatabase.Record(17, "unknown.test", 42, TriggerPlanScope.OwnerBound, default);
            var wrongScope = new TriggerPlanJsonDatabase.Record(17, "damage.apply.after", 42, TriggerPlanScope.Global, default);
            Assert.That(BattleTriggerAnalysisIndex.ResolvePayloadType(entry, default), Is.Null);
            Assert.That(BattleTriggerAnalysisIndex.ResolvePayloadType(entry, unknownEvent), Is.Null);
            Assert.That(BattleTriggerAnalysisIndex.ResolvePayloadType(entry, wrongScope), Is.Null);

            Assert.That(MobaTableTriggerReferences.Entry("buffs", "OnRemoveEffects"), Is.EqualTo(MobaTriggerEntryKind.BuffStage));
            var unsupported = MobaTableTriggerReferences.Entry("buffs", "TriggerIds");
            Assert.That(unsupported, Is.EqualTo(MobaTriggerEntryKind.Unknown));
            Assert.That(BattleTriggerAnalysisIndex.DescribeEntry(unsupported, wrongScope), Does.Contain("载荷类型未知"));
            Assert.That(BattleTriggerAnalysisIndex.ResolvePayloadType(MobaTriggerEntryKind.ProjectileHit, wrongScope),
                Is.EqualTo(typeof(ProjectileHitArgs)));
        }

        [TestCase(30040211, "global", null, "projectile_skill_level", "target_actor_id", typeof(ProjectileHitArgs))]
        [TestCase(30050511, "global", null, "projectile_exit_reason", "projectile_skill_level", typeof(ProjectileEventArgs))]
        [TestCase(30010311, "global", null, "crossing_direction", "target_actor_id", typeof(AreaEventArgs))]
        [TestCase(30040001, "owner", "damage.apply.after", "damage_value", "skill.id", typeof(DamageResult))]
        [TestCase(900101011, "global", null, "skill.id", "damage_value", typeof(SkillPipelineContext))]
        [TestCase(30040201, "global", null, "skill.id", "damage_value", typeof(SkillPipelineContext))]
        public void ExternalReferenceQuery_ReviewsConditionAndActionFieldsAgainstPublishedEntry(int id, string scope,
            string eventName, string supportedField, string unreadableField, Type payloadType)
        {
            var rule = new TriggerDefinitionData
            {
                Id = id,
                Scope = scope,
                EntryMode = eventName == null ? TriggerEntryMode.Callable : TriggerEntryMode.Event,
                Event = eventName,
                Condition = new TriggerNodeData { Type = "compare", Arguments = { PayloadRead("left", supportedField) } },
                Actions = new TriggerNodeData { Type = "set_gameplay_var", Arguments = { PayloadRead("value", supportedField) } }
            };
            rule.Actions.Children.Add(new TriggerNodeData { Type = "disabled", Enabled = false, Arguments = { PayloadRead("value", unreadableField) } });
            var supported = TriggerAuthoringExtensionRegistry.FindExternalTriggerReferences(LoadProject(), id, rule);
            Assert.That(supported.Errors, Is.Empty);
            Assert.That(supported.Review.Any(item => item.Code == "MOBA-PAYLOAD-SUPPORTED" &&
                item.Message.Contains(payloadType.Name) && item.Message.Contains("2 处")), Is.True);

            rule.Condition.Arguments[0].Value.Path = unreadableField;
            rule.Actions.Arguments[0].Value.Path = unreadableField;
            var unsupported = TriggerAuthoringExtensionRegistry.FindExternalTriggerReferences(LoadProject(), id, rule);
            var findings = unsupported.Review.Where(item => item.Code == "MOBA-PAYLOAD-UNREADABLE" && item.Message.Contains(unreadableField)).ToArray();
            Assert.That(findings.Select(item => item.Path), Is.EqualTo(new[] { "条件 / compare / left", "动作 / set_gameplay_var / value" }));
            Assert.That(findings.All(item => item.Message.Contains(unreadableField)), Is.True);
        }

        [Test]
        public void TimelineEffectPayload_UsesSkillFieldsThroughEffectWrapper()
        {
            var context = new SkillPipelineContext();
            var request = new SkillCastRequest(71, 1, 2, 3, default, default, null, null, null, null);
            context.Initialize(null, in request);
            object payload = EffectContextWrapper.Wrap(context);
            var registry = new AbilityKit.Triggering.Payload.PayloadAccessorRegistry();
            new SkillPipelineContextPayloadAccessor((IWorldResolver)null).Register(registry);
            var accessor = new MobaObjectPayloadAccessor(registry);
            Assert.That(payload, Is.TypeOf<EffectContextWrapper>());
            Assert.That(accessor.TryGet(in payload, SkillRulePayloadFields.FieldId("skill.id"), out double skillId), Is.True);
            Assert.That(skillId, Is.EqualTo(71));
            Assert.That(accessor.TryGet(in payload, SkillRulePayloadFields.FieldId("damage_value"), out double _), Is.False);
        }

        [Test]
        public void TimelineReferences_KeepCastRequestResidueWithoutAdvertisingAnEntry()
        {
            const int triggerId = 913577;
            var configs = new MobaConfigDatabase();
            var reload = configs.ReloadFromDtoArrays(new Dictionary<Type, Array>
            {
                [typeof(SkillDTO)] = new[] { new SkillDTO { Id = 1, CastFlowId = 2 } },
                [typeof(SkillFlowDTO)] = new[]
                {
                    new SkillFlowDTO
                    {
                        Id = 2,
                        Phases = new[]
                        {
                            new SkillPhaseDTO
                            {
                                Type = (int)SkillPhaseType.Timeline,
                                PhaseId = "cast",
                                Timeline = new SkillTimelinePhaseDTO
                                {
                                    DurationMs = 100,
                                    Events = new[]
                                    {
                                        new SkillTimelineEventDTO { RequestCastAction = true, EffectId = triggerId },
                                        null,
                                        new SkillTimelineEventDTO { AtMs = 20, EffectId = triggerId },
                                        new SkillTimelineEventDTO { AtMs = 40 },
                                    },
                                },
                            },
                        },
                    },
                },
            }, strict: false);
            Assert.That(reload.Succeeded, Is.True, reload.Error);
            var index = new BattleTriggerAnalysisIndex();
            index.LoadReferences(configs);

            var locations = index.References(triggerId);
            Assert.That(locations.Select(location => location.FieldPath), Is.EqualTo(new[]
            {
                "Phases[0].Timeline.Events[0].EffectId", "Phases[0].Timeline.Events[2].EffectId",
            }));
            Assert.That(locations.Select(location => location.PhaseId), Is.EqualTo(new[] { "cast", "cast" }));
            Assert.That(locations.Select(location => location.AtMs), Is.EqualTo(new[] { 0, 20 }));
            Assert.That(locations.Select(location => location.Entry), Is.EqualTo(new[] { MobaTriggerEntryKind.Unknown, MobaTriggerEntryKind.SkillTimeline }));
            Assert.That(index.ReferencedIds, Is.EqualTo(new[] { triggerId }));
        }

        [TestCase(SkillWindowKind.Channel, 50, true)]
        [TestCase(SkillWindowKind.Channel, 0, false)]
        [TestCase(SkillWindowKind.Timed, 50, false)]
        public void WindowReferences_ReviewOnlyCallbacksConsumedByThePhase(SkillWindowKind kind, int intervalMs, bool tickEnabled)
        {
            const int triggerId = 17;
            var window = new SkillWindowPhaseDTO
            {
                WindowId = "example-window",
                Kind = (int)kind,
                DurationMs = 100,
                ChannelIntervalMs = intervalMs,
                OpenTriggerIds = new[] { triggerId },
                TickTriggerIds = new[] { triggerId },
                CloseTriggerIds = new[] { triggerId }
            };
            var flow = new SkillFlowDTO
            {
                Id = 2,
                Phases = new[]
                {
                    new SkillPhaseDTO
                    {
                        Type = (int)SkillPhaseType.Sequence,
                        Children = new[]
                        {
                            new SkillPhaseDTO
                            {
                                Type = (int)SkillPhaseType.Repeat,
                                Repeat = new SkillRepeatPhaseDTO
                                {
                                    RepeatCount = 2,
                                    Phase = new SkillPhaseDTO { Type = (int)SkillPhaseType.Window, PhaseId = "window", Window = window }
                                }
                            }
                        }
                    },
                    new SkillPhaseDTO
                    {
                        Type = (int)SkillPhaseType.Delay,
                        Delay = new SkillDelayPhaseDTO { DelayMs = 10 },
                        PhaseId = "inactive-window",
                        Window = new SkillWindowPhaseDTO { OpenTriggerIds = new[] { triggerId } },
                        Children = new[]
                        {
                            new SkillPhaseDTO { Type = (int)SkillPhaseType.Window, PhaseId = "inactive-child", Window = window }
                        }
                    }
                }
            };
            var configs = new MobaConfigDatabase();
            var reload = configs.ReloadFromDtoArrays(new Dictionary<Type, Array>
            {
                [typeof(SkillDTO)] = new[] { new SkillDTO { Id = 1, CastFlowId = flow.Id } },
                [typeof(SkillFlowDTO)] = new[] { flow }
            }, strict: false);
            Assert.That(reload.Succeeded, Is.True, reload.Error);
            var index = new BattleTriggerAnalysisIndex();
            index.LoadReferences(configs);
            var locations = index.References(triggerId);
            var active = locations.Where(location => location.PhaseId == "window").ToArray();
            Assert.That(active.Select(location => location.FieldPath), Is.EqualTo(new[] { "Open", "Tick", "Close" }
                .Select(stage => $"Phases[0].Children[0].Repeat.Phase.Window.{stage}TriggerIds")));
            Assert.That(active.Select(location => BattleTriggerAnalysisIndex.ResolvePayloadType(location.Entry, default)),
                Is.EqualTo(new[] { typeof(SkillPipelineContext), tickEnabled ? typeof(SkillPipelineContext) : null, typeof(SkillPipelineContext) }));
            Assert.That(locations.Where(location => location.PhaseId != "window").Select(location => location.Entry),
                Is.EqualTo(Enumerable.Repeat(MobaTriggerEntryKind.Unknown, 4)));

            var rule = new TriggerDefinitionData
            {
                Id = triggerId,
                Scope = "global",
                EntryMode = TriggerEntryMode.Callable,
                Actions = new TriggerNodeData { Type = "set_num_var", Arguments = { PayloadRead("value", "skill.id") } }
            };
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-SUPPORTED").Path,
                Does.Contain($"等 {(tickEnabled ? 3 : 2)} 处"));
            Assert.That(diagnostics.Count(item => item.Code == "MOBA-PAYLOAD-UNKNOWN"), Is.EqualTo(1));
            diagnostics.Clear();
            rule.Actions.Arguments[0].Value.Path = "window.elapsed_ms";
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics);
            Assert.That(diagnostics.Any(item => item.Code == "MOBA-PAYLOAD-UNKNOWN" && item.Message.Contains("window.elapsed_ms")), Is.True);
        }

        [Test]
        public void PayloadReadReview_DoesNotTreatSamePayloadTypeAsSameStageContract()
        {
            var rule = new TriggerDefinitionData
            {
                Id = 17,
                Scope = "global",
                EntryMode = TriggerEntryMode.Callable,
                Actions = new TriggerNodeData { Type = "set_num_var", Arguments = { PayloadRead("value", "projectile_exit_reason") } }
            };
            var locations = new[]
            {
                new BattleTriggerAnalysisIndex.Location("projectiles", 1, "投射物 #1", "OnSpawnTriggerIds"),
                new BattleTriggerAnalysisIndex.Location("projectiles", 1, "投射物 #1", "OnArrivalTriggerIds"),
                new BattleTriggerAnalysisIndex.Location("projectiles", 1, "投射物 #1", "OnTickTriggerIds"),
                new BattleTriggerAnalysisIndex.Location("projectiles", 1, "投射物 #1", "OnExitTriggerIds")
            };
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-SUPPORTED").Path, Does.Contain("OnExitTriggerIds"));
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-UNREADABLE").Message,
                Does.Contain("OnSpawnTriggerIds").And.Contain("等 3 处").And.Contain("只在投射物退场"));
            Assert.That(diagnostics.Any(item => item.Code == "MOBA-PAYLOAD-UNKNOWN"), Is.False);
        }

        [TestCase("area_residence_ms")]
        [TestCase("area_residence_ratio")]
        public void ExternalReferenceQuery_ReportsNoResidenceSampleForAreaStageCalls(string field)
        {
            const int id = 30060311;
            var rule = new TriggerDefinitionData
            {
                Id = id,
                Scope = "global",
                EntryMode = TriggerEntryMode.Callable,
                Actions = new TriggerNodeData { Type = "set_num_var", Arguments = { PayloadRead("value", field) } }
            };
            var result = TriggerAuthoringExtensionRegistry.FindExternalTriggerReferences(LoadProject(), id, rule);
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Review.Single(item => item.Code == "MOBA-PAYLOAD-UNREADABLE").Message,
                Does.Contain(field).And.Contain("区域阶段直调没有停留采样"));
            Assert.That(result.Review.Any(item => item.Code == "MOBA-PAYLOAD-SUPPORTED"), Is.False);
        }

        /// <summary>
        /// 诊断保留只读的发布引用；同一投射物的命中单值和命中列表必须分别定位。
        /// 共用目录沿用运行时先执行命中单值、再执行命中列表的顺序。
        /// </summary>
        [Test]
        public void PublishedTableReferences_IndexEditableAndDiagnosticOnlyFieldsWithoutConflatingThem()
        {
            const int triggerId = 17;
            var config = new MobaConfigDatabase();
            var reload = config.ReloadFromDtoArrays(new Dictionary<Type, Array>
            {
                [typeof(ProjectileDTO)] = new[]
                {
                    new ProjectileDTO { Id = 1, OnHitEffectId = triggerId, OnHitTriggerIds = new[] { triggerId, triggerId },
                        OnTickTriggerIds = new[] { triggerId } },
                    new ProjectileDTO { Id = 2, OnHitEffectId = 0 }
                }
            }, strict: false);
            Assert.That(reload.Succeeded, Is.True, reload.Error);
            var index = new BattleTriggerAnalysisIndex();
            index.LoadReferences(config);
            var locations = index.References(triggerId);

            Assert.That(index.ReferencedIds, Is.EquivalentTo(new[] { triggerId }));
            Assert.That(locations.Select(location => (location.Table, location.RowId, location.FieldPath, location.Entry)), Is.EqualTo(new[]
            {
                ("projectiles", 1, "OnHitEffectId", MobaTriggerEntryKind.ProjectileHit),
                ("projectiles", 1, "OnHitTriggerIds", MobaTriggerEntryKind.ProjectileHit),
                ("projectiles", 1, "OnTickTriggerIds", MobaTriggerEntryKind.ProjectileLifecycle)
            }));
            Assert.That(locations.Where(location => MobaTableTriggerReferences.EditableField(location.Table, location.FieldPath).HasValue)
                .Select(location => location.FieldPath), Is.EqualTo(new[] { "OnHitEffectId" }));
        }

        [TestCase("projectiles", "OnHitTriggerIds", typeof(ProjectileHitArgs))]
        [TestCase("projectiles", "OnTickTriggerIds", typeof(ProjectileEventArgs))]
        [TestCase("aoes", "OnDelayTriggerIds", typeof(AreaEventArgs))]
        [TestCase("aoes", "OnEnterTriggerIds", typeof(AreaEventArgs))]
        [TestCase("aoes", "OnExitTriggerIds", typeof(AreaEventArgs))]
        [TestCase("aoes", "OnIntervalTriggerIds", typeof(AreaEventArgs))]
        [TestCase("aoes", "OnExpireTriggerIds", null)]
        public void StageReferences_ResolvePayloadFromActualCallPath(string table, string field, Type payloadType)
        {
            var entry = MobaTableTriggerReferences.Entry(table, field);
            Assert.That(BattleTriggerAnalysisIndex.ResolvePayloadType(entry, default), Is.EqualTo(payloadType));
        }

        [Test]
        public void PayloadReadReview_DistinguishesUnreadableAndUnknownInTheSameRule()
        {
            var rule = new TriggerDefinitionData
            {
                Id = 17,
                Scope = "global",
                EntryMode = TriggerEntryMode.Callable,
                Actions = new TriggerNodeData { Type = "if" }
            };
            rule.Actions.ElseChildren.Add(new TriggerNodeData
            {
                Type = "set_gameplay_var",
                Arguments =
                {
                    PayloadRead("value", "skill.id"),
                    PayloadRead("another", "skill_level_not_statically_known"),
                    IndirectField("scope_payload_field_id", MobaBattlePayloadFields.FieldId("skill.id"))
                }
            });
            var locations = new[]
            {
                new BattleTriggerAnalysisIndex.Location("projectiles", 1, "投射物", "OnHitEffectId"),
                new BattleTriggerAnalysisIndex.Location("buffs", 2, "Buff", "OnRemoveEffects")
            };
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics);
            var unreadable = diagnostics.Where(item => item.Code == "MOBA-PAYLOAD-UNREADABLE").ToArray();
            Assert.That(unreadable.Length, Is.EqualTo(4));
            Assert.That(unreadable.All(item => item.Path.Contains("否则[1]")), Is.True);
            Assert.That(unreadable.Count(item => item.Message.Contains("BuffTriggerContext")), Is.EqualTo(3));
            Assert.That(diagnostics.Count(item => item.Code == "MOBA-PAYLOAD-UNKNOWN"), Is.EqualTo(2));
            Assert.That(diagnostics.Any(item => item.Code == "MOBA-PAYLOAD-UNKNOWN" && item.Message.Contains("skill_level_not_statically_known")), Is.True);
            Assert.That(diagnostics.Any(item => item.Code == "MOBA-PAYLOAD-SUPPORTED"), Is.False);

            diagnostics.Clear();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, Array.Empty<BattleTriggerAnalysisIndex.Location>(), default, diagnostics);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-UNKNOWN").Message, Does.Contain("没有可核对"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PayloadReadReview_IndirectTargetsUseActualEntryAndFlattenedArguments(bool nested)
        {
            var fieldId = MobaBattlePayloadFields.FieldId("area_residence_ms");
            var argument = nested
                ? new TriggerArgumentData { Name = "target", Value = new TriggerValueRefData { Type = TriggerValueType.Object, Fields = { IndirectField("payload_field_id", fieldId) } } }
                : IndirectField("target_payload_field_id", fieldId);
            var rule = new TriggerDefinitionData
            {
                Id = 17, Scope = "global", EntryMode = TriggerEntryMode.Callable,
                Actions = new TriggerNodeData { Type = "add_buff", Arguments = { argument } }
            };
            var locations = new[]
            {
                new BattleTriggerAnalysisIndex.Location("areas", 1, "区域", entry: MobaTriggerEntryKind.AreaStage),
                new BattleTriggerAnalysisIndex.Location("buffs", 2, "Buff", entry: MobaTriggerEntryKind.BuffStage),
                new BattleTriggerAnalysisIndex.Location("skills", 3, "技能", entry: MobaTriggerEntryKind.SkillRulePlan)
            };
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics);
            Assert.That(diagnostics.Count(item => item.Code == "MOBA-PAYLOAD-UNREADABLE"), Is.EqualTo(2));
            Assert.That(diagnostics.Any(item => item.Code == "MOBA-PAYLOAD-UNREADABLE" && item.Message.Contains("没有停留采样")), Is.True);
            Assert.That(diagnostics.Any(item => item.Code == "MOBA-PAYLOAD-UNKNOWN" && item.Message.Contains("技能")), Is.True);

            diagnostics.Clear();
            rule.Actions.Enabled = false;
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics);
            Assert.That(diagnostics.Select(item => item.Code), Is.EqualTo(new[] { "MOBA-PAYLOAD-SCOPE" }));
        }

        [Test]
        public void PayloadReadReview_IndirectContractsDistinguishReadKindAndReadOn()
        {
            const string eventName = "damage.apply.after";
            var rule = new TriggerDefinitionData
            {
                Id = 17, Scope = "owner", EntryMode = TriggerEntryMode.Event, Event = eventName,
                Actions = new TriggerNodeData { Type = "set_gameplay_var", Arguments = { IndirectField("scope_payload_field_id", MobaBattlePayloadFields.FieldId("damage_value")) } }
            };
            var plan = new TriggerPlan<object>(0, 0, rule.Id);
            var record = new TriggerPlanJsonDatabase.Record(rule.Id, eventName, TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.OwnerBound, in plan);
            var locations = new[] { new BattleTriggerAnalysisIndex.Location("passives", 1, "订阅", entry: MobaTriggerEntryKind.PassiveSubscription) };
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, record, diagnostics);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-UNREADABLE").Message, Does.Contain("整数访问器"));

            rule.Actions.Type = "advance_gameplay_counter";
            diagnostics.Clear();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, record, diagnostics);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-SUPPORTED").Message, Does.Contain("1 处"));

            rule.Actions.Type = "consume_gameplay_counter";
            rule.Event = "skill.cast.start";
            var skillRecord = new TriggerPlanJsonDatabase.Record(rule.Id, rule.Event, TriggeringIdUtil.GetEventEid(rule.Event), TriggerPlanScope.OwnerBound, in plan);
            diagnostics.Clear();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, skillRecord, diagnostics);
            Assert.That(diagnostics.Select(item => item.Code), Is.EqualTo(new[] { "MOBA-PAYLOAD-SCOPE" }));
        }

        [Test]
        public void PayloadReadReview_ConfiguredDynamicFieldsUseCurrentConfiguration()
        {
            var configs = new MobaConfigDatabase();
            var result = configs.ReloadFromDtoArrays(new Dictionary<Type, Array>
            {
                [typeof(SkillDTO)] = new[] { new SkillDTO { Id = 901, LevelTableId = 902 } },
                [typeof(SkillLevelTableDTO)] = new[] { new SkillLevelTableDTO { Id = 902, ParamNames = new[] { "review_probe" }, Levels = new[] { new SkillLevelDTO { Params = new[] { 7f } } } } }
            }, strict: false);
            Assert.That(result.Succeeded, Is.True, result.Error);
            var rule = new TriggerDefinitionData
            {
                Id = 17, Scope = "global", EntryMode = TriggerEntryMode.Callable,
                Actions = new TriggerNodeData { Type = "advance_gameplay_counter", Arguments =
                {
                    PayloadRead("value", "skill.param.review_probe"),
                    IndirectField("scope_payload_field_id", SkillRulePayloadFields.FieldId("skill.param.review_probe"))
                } }
            };
            var locations = new[]
            {
                new BattleTriggerAnalysisIndex.Location("skills", 1, "技能", entry: MobaTriggerEntryKind.SkillRulePlan),
                new BattleTriggerAnalysisIndex.Location("projectiles", 2, "投射物", entry: MobaTriggerEntryKind.ProjectileHit)
            };
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics, configs);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-SUPPORTED").Path, Does.Contain("技能"));
            Assert.That(diagnostics.Count(item => item.Code == "MOBA-PAYLOAD-UNREADABLE"), Is.EqualTo(2));
            diagnostics.Clear();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics);
            Assert.That(diagnostics.Count(item => item.Code == "MOBA-PAYLOAD-UNKNOWN"), Is.EqualTo(4));
            result = configs.ReloadFromDtoArrays(new Dictionary<Type, Array>
            {
                [typeof(SkillDTO)] = new[] { new SkillDTO { Id = 901, LevelTableId = 902 } },
                [typeof(SkillLevelTableDTO)] = new[] { new SkillLevelTableDTO { Id = 902, ParamNames = new[] { "replacement" }, Levels = new[] { new SkillLevelDTO { Params = new[] { 8f } } } } }
            }, strict: false);
            Assert.That(result.Succeeded, Is.True, result.Error);
            diagnostics.Clear();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics, configs);
            Assert.That(diagnostics.Count(item => item.Code == "MOBA-PAYLOAD-UNREADABLE"), Is.EqualTo(4));
            Assert.That(diagnostics.Any(item => item.Code == "MOBA-PAYLOAD-UNKNOWN"), Is.False);
        }

        [Test]
        public void PayloadReadReview_IndirectAliasesAndDuplicateExpansionFollowCompilerShape()
        {
            var rule = new TriggerDefinitionData
            {
                Id = 17, Scope = "global", EntryMode = TriggerEntryMode.Callable,
                Actions = new TriggerNodeData { Type = "set_gameplay_var", Arguments =
                {
                    IndirectField("scope_payload_field_id", SkillRulePayloadFields.FieldId("unknown_review_probe")),
                    IndirectField("field_id", SkillRulePayloadFields.FieldId("skill.id"))
                } }
            };
            var locations = new[] { new BattleTriggerAnalysisIndex.Location("skills", 1, "技能", entry: MobaTriggerEntryKind.SkillRulePlan) };
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-SUPPORTED").Message, Does.Contain("1 处"));
            rule.Actions.Arguments[1].Value = new TriggerValueRefData { Type = TriggerValueType.Integer, Source = TriggerValueSource.Payload, Path = "skill.id" };
            diagnostics.Clear();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-UNKNOWN").Path, Does.Contain("field_id"));
            Assert.That(diagnostics.Any(item => item.Code == "MOBA-PAYLOAD-SUPPORTED"), Is.False);

            rule.Actions.Type = "add_buff";
            rule.Actions.Arguments.Clear();
            var id = SkillRulePayloadFields.FieldId("skill.id");
            rule.Actions.Arguments.Add(IndirectField("target_payload_field_id", id));
            rule.Actions.Arguments.Add(new TriggerArgumentData { Name = "target", Value = new TriggerValueRefData
            { Type = TriggerValueType.Object, Fields = { IndirectField("payload_field_id", id) } } });
            diagnostics.Clear();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics);
            Assert.That(diagnostics.Count(item => item.Code == "MOBA-PAYLOAD-UNKNOWN"), Is.EqualTo(1));
            Assert.That(diagnostics.Any(item => item.Code == "MOBA-PAYLOAD-SUPPORTED"), Is.False);
        }

        private static TriggerArgumentData IndirectField(string name, int id) => new TriggerArgumentData
        {
            Name = name,
            Value = new TriggerValueRefData { Type = TriggerValueType.Integer, IntegerValue = id }
        };

        private static TriggerArgumentData PayloadRead(string name, string path, TriggerValueType type = TriggerValueType.Number) => new TriggerArgumentData
        {
            Name = name,
            Value = new TriggerValueRefData { Source = TriggerValueSource.Payload, Type = type, Path = path }
        };

        [TestCase(false)]
        [TestCase(true)]
        public void ExternalReferenceQuery_FallsBackToPublishedPointWithoutUniqueAuthorPoint(bool duplicate)
        {
            const string field = "Phases[0].Timeline.Events[0].EffectId";
            const string point = "{ \"AtMs\": 42, \"EffectId\": 17 }";
            var events = duplicate ? point + ", " + point : point;
            var path = MobaExplainPublishedContent.PublishedPath(MobaExplainPublishedContent.Flows);
            var tables = new Dictionary<string, JArray>
            {
                [path] = JArray.Parse("[{ \"Id\": 2147483647, \"Phases\": [{ \"PhaseId\": \"test\", \"Timeline\": { \"Events\": [" + events + "] }}] }]")
            };
            var location = new BattleTriggerAnalysisIndex.Location("skill_flows", int.MaxValue, "test", field, "test", 42);
            var (action, note) = MobaTriggerAuthoringExtension.ResolveExternalReference(location, 17, tables);
            Assert.That(action.NavigateTo.Kind, Is.EqualTo("open_file"));
            Assert.That(action.NavigateTo.FilePath, Is.EqualTo(path));
            Assert.That(note, Does.Contain(duplicate ? "发布打点" : "作者打点"));

            var (mismatch, mismatchNote) = MobaTriggerAuthoringExtension.ResolveExternalReference(location, 18, tables);
            Assert.That(mismatch, Is.Null);
            Assert.That(mismatchNote, Does.Contain("未提供定位"));
        }

        [Test]
        public void ExternalReferenceQuery_DistinguishesNoMatchesFromNoProvider()
        {
            var noMatches = TriggerAuthoringExtensionRegistry.FindExternalTriggerReferences(LoadProject(), int.MaxValue);
            Assert.That(noMatches.Available, Is.True);
            Assert.That(noMatches.Locations, Is.Empty);
            Assert.That(noMatches.Errors, Is.Empty);

            var otherProject = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            try
            {
                var noProvider = TriggerAuthoringExtensionRegistry.FindExternalTriggerReferences(otherProject, 30040201);
                Assert.That(noProvider.Available, Is.False);
                Assert.That(noProvider.Locations, Is.Empty);
                Assert.That(noProvider.Errors, Is.Empty);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(otherProject);
            }
        }

        /// <summary>
        /// ???????????????????????????????????
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ProductionSourceDraft_DrivesVeigarQAndPassive(bool editDraft)
        {
            const int heroId = 3004;
            const int skillId = 30040201;
            const int hitEffectId = 30040211;
            const int growthTriggerId = 30040001;
            const int growthBuffId = 30040000;
            var project = LoadProject();
            var skillModule = ReadProductionSource("moba-skills.trigger.json", skillId, hitEffectId);
            var passiveModule = ReadProductionSource("moba-passives.trigger.json", growthTriggerId);
            if (editDraft)
            {
                var hit = skillModule.Triggers.Single(trigger => trigger.Id == hitEffectId);
                hit.Actions.Arguments.Single(argument => argument.Name == "damage_type").Value.IntegerValue = (int)DamageType.True;
                var growth = passiveModule.Triggers.Single();
                var reason = growth.Condition.Children.Single(node => node.Type == "arg_eq" &&
                    node.Arguments.Any(argument => argument.Name == "left" && argument.Value.Path == "reason_kind"));
                reason.Arguments.Single(argument => argument.Name == "right").Value.IntegerValue = (int)DamageReasonKind.BasicAttack;
            }

            var skillPlans = BuildProductionDraft(project, skillModule);
            var passivePlans = BuildProductionDraft(project, passiveModule);
            var hero = new HeroSkillContract("Veigar", heroId, heroId, new[] { 30040101, skillId, 30040301, 30040401, 30040501 });
            using var harness = HeroSkillHeadlessContract.CreateHarness(hero, $"veigar_authoring_draft_{editDraft}");
            var subscriptions = InstallTriggerDraftsBeforeOwnerBinding(harness, skillPlans, passivePlans);
            var ownerKeys = new List<long>();
            harness.EnterGameAndWarmup(reason: "Veigar Trigger Authoring draft");

            var caster = harness.AssertPlayerActorBound();
            var target = HeroSkillHeadlessContract.SpawnEnemyHero(harness, x: 0f, z: 4f);
            var hpBefore = harness.GetActorHp(target);
            Assert.That(harness.HasActorBuff(caster, growthBuffId), Is.False);
            var hits = new List<DamageType>();
            var events = harness.World.Services.Resolve<IEventBus>();
            using var damageSubscription = events.Subscribe(
                DamagePipelineEvents.Bound.AfterApply.Key,
                result =>
                {
                    if (result.AttackerActorId == caster && result.TargetActorId == target && result.ReasonParam == skillId)
                        hits.Add(result.DamageType);
                });
            var cast = harness.World.Services.Resolve<SkillCastCoordinator>().TryCastBySlot(caster, 1, Vec3.Zero, Vec3.Forward, target);
            Assert.That(cast.Success, Is.True, $"Veigar Q cast failed: {cast.FailReason}");
            harness.TickUntilTraceNode(MobaExecutionKind.DamageApply, skillId, maxTicks: 80,
                message: "Veigar Q did not hit through the authored projectile rule.");
            harness.Tick(3);

            Assert.That(hits, Is.EqualTo(new[] { editDraft ? DamageType.True : DamageType.Magic }));
            Assert.That(harness.GetActorHp(target), Is.LessThan(hpBefore));
            subscriptions.CopyOwnerKeysForTrigger(growthTriggerId, ownerKeys);
            Assert.That(ownerKeys, Has.Count.EqualTo(1));
            Assert.That(subscriptions.TryGetLastEvaluation(ownerKeys[0], growthTriggerId, out var evaluation), Is.True);
            Assert.That(evaluation.Count, Is.EqualTo(1));
            Assert.That(evaluation.GatePassed && evaluation.SourceResolved, Is.True);
            Assert.That(evaluation.PlanPassed, Is.EqualTo(!editDraft));
            harness.TryGetActorBuffStackCount(caster, growthBuffId, out var stacks);
            Assert.That(stacks, Is.EqualTo(editDraft ? 0 : 1));
        }

        [Test]
        public void NewOwnerRule_CombinesGeneratedEventPredicateAndActionThroughProductionBinding()
        {
            const int heroId = 3004;
            const int ruleId = 30040001;
            const int variableKey = 9876;
            var module = ReadProductionSource("moba-passives.trigger.json", ruleId);
            var rule = module.Triggers.Single();
            rule.EntryMode = TriggerEntryMode.Event;
            rule.Event = DamagePipelineEvents.AfterApply;
            rule.Scope = "owner";
            rule.Condition = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Condition, Type = "owner_matches_payload_source"
            };
            rule.Actions = new TriggerNodeData
            {
                Kind = TriggerNodeKind.Action, Type = "set_gameplay_var",
                Arguments =
                {
                    IntegerArgument("key_id", variableKey),
                    PayloadRead("value", "damage_value"),
                    IntegerArgument("scope_payload_field_id", MobaBattlePayloadFields.FieldId("target_actor_id"))
                }
            };

            var plans = BuildProductionDraft(LoadProject(), module);
            Assert.That(plans.TryGetRecordByTriggerId(ruleId, out var record), Is.True);
            Assert.That(record.Scope, Is.EqualTo(TriggerPlanScope.OwnerBound));
            Assert.That(record.EventId, Is.EqualTo(DamagePipelineEvents.Bound.AfterApply.Id));
            var hero = new HeroSkillContract("Veigar", heroId, heroId, new[] { 30040101, 30040201, 30040301, 30040401, 30040501 });
            using var harness = HeroSkillHeadlessContract.CreateHarness(hero, "generated_owner_rule_draft");
            var subscriptions = InstallTriggerDraftsBeforeOwnerBinding(harness, plans);
            var ownerKeys = new List<long>();
            harness.EnterGameAndWarmup(reason: "Generated owner rule draft");

            var caster = harness.AssertPlayerActorBound();
            var target = HeroSkillHeadlessContract.SpawnEnemyHero(harness, x: 0f, z: 4f);
            var other = HeroSkillHeadlessContract.SpawnEnemyHero(harness, alias: "other_source", actorId: 9002, x: 4f, z: 0f);
            subscriptions.CopyOwnerKeysForTrigger(ruleId, ownerKeys);
            Assert.That(ownerKeys, Has.Count.EqualTo(1));
            var ownerKey = ownerKeys[0];
            var variables = harness.World.Services.Resolve<MobaGameplayVariableService>();
            var scopedKey = MobaGameplayVariableKeys.ResolveScopedKey(variableKey, target);
            Assert.That(variables.TryGet(scopedKey, out _), Is.False);

            var matched = HeroSkillHeadlessContract.ExecuteDamage(harness, caster, target, 10f, DamageReasonKind.Skill, damageType: DamageType.True);
            Assert.That(matched, Is.Not.Null);
            Assert.That(matched.Value, Is.GreaterThan(0f));
            Assert.That(variables.TryGet(scopedKey, out var written), Is.True);
            Assert.That(written, Is.EqualTo((double)matched.Value).Within(0.0001d));
            Assert.That(variables.TryGet(variableKey, out _), Is.False);
            AssertEvaluation(1, true);

            var unmatched = HeroSkillHeadlessContract.ExecuteDamage(harness, other, target, 20f, DamageReasonKind.Skill, damageType: DamageType.True);
            Assert.That(unmatched, Is.Not.Null);
            Assert.That(unmatched.Value, Is.GreaterThan(0f));
            Assert.That(unmatched.Value, Is.Not.EqualTo(matched.Value));
            Assert.That(variables.Get(scopedKey), Is.EqualTo(written));
            AssertEvaluation(2, false);

            void AssertEvaluation(int count, bool passed)
            {
                Assert.That(subscriptions.TryGetLastEvaluation(ownerKey, ruleId, out var evaluation), Is.True);
                Assert.That(evaluation.Count, Is.EqualTo(count));
                Assert.That(evaluation.GatePassed && evaluation.SourceResolved, Is.True);
                Assert.That(evaluation.PlanPassed, Is.EqualTo(passed));
            }
        }

        [TestCase("applied", BattleDiagnosticTriggerAnalysisResult.Passed, "", "")]
        [TestCase("predicate-miss", BattleDiagnosticTriggerAnalysisResult.Skipped, "predicateMiss", "Plan predicate did not match; actions were not run.")]
        [TestCase("action-rejected", BattleDiagnosticTriggerAnalysisResult.Failed, "actionRejected", "duration requires a valid original Cast level parameter.")]
        public void NewProjectileRule_RunsFromCopiedProductionBinding(string trial, BattleDiagnosticTriggerAnalysisResult expectedPlan,
            string expectedKey, string expectedReason)
        {
            const int skillId = 30040201;
            const int projectileId = 32040101;
            const int oldRuleId = 30040211;
            const string column = "OnHitEffectId";
            const string projectileTable = "projectiles";
            const string publishedPath = "luban/moba/projectiles.json";
            var project = LoadProject();
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(project);
                module.Module.ModuleId = "projectile_binding_trial";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                var ruleId = drawer.AddGlobalCallableDraft();
                var rule = module.Module.Triggers.Single();
                rule.Condition = new TriggerNodeData
                {
                    Kind = TriggerNodeKind.Condition, Type = "arg_eq",
                    Arguments = { IntegerArgument("left", 1), IntegerArgument("right", trial == "predicate-miss" ? 0 : 1) }
                };
                rule.Actions = trial == "action-rejected"
                    ? new TriggerNodeData
                    {
                        Kind = TriggerNodeKind.Action, Type = "add_buff",
                        Arguments =
                        {
                            new TriggerArgumentData { Name = "buff_ids", Value = new TriggerValueRefData
                                { Type = TriggerValueType.IntegerList, IntegerListValue = { 30040000 } } },
                            IntegerArgument("target_mode", 2),
                            new TriggerArgumentData { Name = "duration_skill_level_parameter", Value = new TriggerValueRefData
                                { Type = TriggerValueType.String, StringValue = "__missing_trial_parameter__" } }
                        }
                    }
                    : ReadProductionSource("moba-skills.trigger.json", oldRuleId).Triggers.Single().Actions;
                var compiled = TriggerAuthoringRuntimeExporter.Build(module.Module, TriggerAuthoringValidationContext.Create(module));
                Assert.That(compiled.Success, Is.True, compiled.BuildMessage());
                var plans = new TriggerPlanJsonDatabase();
                plans.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(compiled.Database), module.Module.ModuleId);
                Assert.That(plans.TryGetRecordByTriggerId(ruleId, out var record), Is.True);
                var binding = MobaTableTriggerReferences.EditableField(projectileTable, column).Value;
                Assert.That(record.EventId, Is.Zero);
                Assert.That(MobaWorkbookTriggerPicker.Matches(binding.Scope, record), Is.True);

                var root = MobaEditorRepository.FindContaining(MobaMappedWorkbook.MappingPath);
                Assert.That(root, Is.Not.Null);
                var copy = Path.Combine(root, "local", "Logs", "moba-workbook-rule-trial", Guid.NewGuid().ToString("N"));
                foreach (var relative in new[] { MobaMappedWorkbook.MappingPath, "LubanConfig/Moba/Production/Datas/__tables__.xlsx",
                    "LubanConfig/Moba/Production/Datas/J-投射物表.xlsx" })
                {
                    var destination = Path.Combine(copy, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    File.Copy(Path.Combine(root, relative), destination);
                }
                var definition = MobaMappedWorkbook.LoadCatalog(copy).Tables.Single(table => table.Id == projectileTable);
                var book = new MobaMappedWorkbook(copy, definition);
                var row = book.Rows.Single(candidate => candidate.Key == projectileId.ToString());
                var index = Array.FindIndex(definition.Fields, field => field.Column == column);
                var draft = (string[])row.Values.Clone();
                Assert.That(draft[index], Is.EqualTo(oldRuleId.ToString()));
                Assert.That(MobaWorkbookTriggerPicker.TryApply(binding, draft[index], ruleId, out draft[index]), Is.True);
                book.Save(row, draft);
                var saved = new MobaMappedWorkbook(copy, definition).Rows.Single(candidate => candidate.Key == row.Key);
                Assert.That(int.TryParse(saved.Values[index], out var savedRuleId), Is.True);
                Assert.That(savedRuleId, Is.EqualTo(ruleId));

                var hero = new HeroSkillContract("Veigar", 3004, 3004, new[] { 30040101, skillId, 30040301, 30040401, 30040501 });
                using var harness = HeroSkillHeadlessContract.CreateHarness(hero, "projectile_binding_" + trial);
                Assert.That(harness.TriggerPlans.TryGetRecordByTriggerId(ruleId, out _), Is.False);
                harness.TriggerPlans.MergeFrom(plans, replaceExisting: false);
                var loader = new ResourcesTextAssetLoader();
                Assert.That(loader.TryLoadText(publishedPath, out var json), Is.True);
                var projectiles = JArray.Parse(json);
                var candidateRow = projectiles.Single(entry => entry.Value<int>("Id") == projectileId);
                Assert.That(candidateRow.Value<int>(column), Is.EqualTo(oldRuleId));
                candidateRow[column] = savedRuleId;
                harness.Config.ReplacePublishedLocalBattleTables(null, projectiles.ToString(), null, null);
                Assert.That(harness.Config.TryGetProjectile(projectileId, out var liveProjectile), Is.True);
                Assert.That(liveProjectile.OnHitEffectId, Is.EqualTo(ruleId));
                var diagnostics = harness.World.Services.Resolve<MobaBattleDiagnosticEventCollector>();
                diagnostics.CaptureMode = BattleDiagnosticCaptureMode.Events;
                diagnostics.EnabledChannels = BattleDiagnosticEventChannel.All;
                harness.EnterGameAndWarmup(reason: "隔离投射物规则绑定");
                var caster = harness.AssertPlayerActorBound();
                var target = HeroSkillHeadlessContract.SpawnEnemyHero(harness, x: 0f, z: 4f);
                var hp = harness.GetActorHp(target);
                var cast = harness.World.Services.Resolve<SkillCastCoordinator>().TryCastBySlot(caster, 1, Vec3.Zero, Vec3.Forward, target);
                Assert.That(cast.Success, Is.True);
                harness.TickUntilTraceNode(MobaExecutionKind.ProjectileHit, projectileId, maxTicks: 80,
                    message: "必须通过真实投射物命中调用新规则。");
                harness.Tick(3);

                var observations = diagnostics.Store.CaptureEventSnapshot().Events;
                var plan = observations.Select(item => (Item: item, Analysis: item.Payload.TryGetTriggerAnalysis(out var analysis) ? analysis : default))
                    .Single(pair => pair.Analysis.TriggerId == ruleId && pair.Analysis.Stage == BattleDiagnosticTriggerAnalysisStage.Plan);
                Assert.That(plan.Item.RootContextId, Is.Positive);
                Assert.That(plan.Item.SourceActorId, Is.EqualTo(caster));
                Assert.That(plan.Item.TargetActorId, Is.EqualTo(target));
                Assert.That(plan.Analysis.Result, Is.EqualTo(expectedPlan));
                Assert.That(plan.Analysis.FailureKey, Is.EqualTo(expectedKey));
                Assert.That(plan.Analysis.Reason, Is.EqualTo(expectedReason));
                Assert.That(harness.GetActorHp(target), trial == "applied" ? Is.LessThan(hp) : Is.EqualTo(hp));
                TestContext.WriteLine($"{trial}: {projectileTable}#{projectileId}.{column} → #{ruleId}; F{plan.Item.Frame} root={plan.Item.RootContextId} Plan/{plan.Analysis.Result}: {plan.Analysis.Reason}; HP {hp} → {harness.GetActorHp(target)}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(module);
            }
        }

        private static TriggerArgumentData IntegerArgument(string name, int value) => new TriggerArgumentData
        {
            Name = name, Value = new TriggerValueRefData { Type = TriggerValueType.Integer, IntegerValue = value }
        };

        private static TriggerAuthoringModuleData ReadProductionSource(string fileName, params int[] triggerIds)
        {
            var sourceDirectory = Path.Combine(Path.GetDirectoryName(TriggerAuthoringMobaMigration.ProjectAssetPath), "Sources");
            var path = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", sourceDirectory, fileName));
            var module = TriggerAuthoringSourceCodec.ReadFile(path).Module;
            module.Triggers.RemoveAll(trigger => !triggerIds.Contains(trigger.Id));
            Assert.That(module.Triggers.Select(trigger => trigger.Id), Is.EquivalentTo(triggerIds), fileName);
            return module;
        }

        private static TriggerPlanJsonDatabase BuildProductionDraft(TriggerAuthoringProjectAsset project, TriggerAuthoringModuleData module)
        {
            var asset = project.Modules.Single(candidate => candidate.Module.ModuleId == module.ModuleId);
            var compile = TriggerAuthoringRuntimeExporter.Build(module, TriggerAuthoringValidationContext.Create(asset));
            Assert.That(compile.Success, Is.True, compile.BuildMessage());
            var database = new TriggerPlanJsonDatabase();
            database.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(compile.Database), module.ModuleId);
            foreach (var trigger in module.Triggers)
                Assert.That(database.TryGetExecutionRootByTriggerId(trigger.Id, out _), Is.True, $"Trigger {trigger.Id}");
            return database;
        }

        private static MobaTriggerPlanSubscriptionService InstallTriggerDraftsBeforeOwnerBinding(
            MobaSkillConfigTestHarness harness, params TriggerPlanJsonDatabase[] drafts)
        {
            var subscriptions = harness.World.Services.Resolve<MobaTriggerPlanSubscriptionService>();
            var ownerKeys = new List<long>();
            subscriptions.CopyActiveOwnerKeys(ownerKeys);
            Assert.That(ownerKeys, Is.Empty, "Install the draft before any owner registrations are active.");
            foreach (var draft in drafts)
                harness.TriggerPlans.MergeFrom(draft, replaceExisting: true);
            harness.TriggerPlans.ConfigureOwnerBlackboards(harness.World.Services.Resolve<IOwnerBlackboardStore>(), releaseExisting: true);
            subscriptions.OnInit(harness.World.Services);
            return subscriptions;
        }

        private const string ExternalEventName = "moba_catalog_contract.external_only";

        [MobaTriggerEvent(ExternalEventName, typeof(DamageResult))]
        private sealed class ExternalEventDeclaration { }

        [Test]
        public void GeneratedEvents_AgreeWithProjectExtensionAndRuntimeResolution()
        {
            var project = LoadProject();
            var declarations = typeof(MobaTriggerEventCatalog).Assembly.GetTypes()
                .SelectMany(type => type.GetCustomAttributes<MobaTriggerEventAttribute>(inherit: false))
                .ToArray();
            Assert.That(declarations, Is.Not.Empty);
            var registry = MobaEventSubscriptionRegistry.CreateGeneratedOnly();
            Assert.That(MobaTriggerEventCatalog.EnumerateDeclaredMappings(), Is.EquivalentTo(registry.EnumerateMappings()));
            Assert.That(registry.EnumerateMappings(), Is.EquivalentTo(declarations.Select(declaration =>
                (declaration.EventIdOrPrefix, declaration.ArgsType, declaration.IsPrefix))));

            var editorEvents = TriggerAuthoringExtensionRegistry.GetEvents(project);
            var generatedEvents = declarations.Select(declaration => (
                declaration.EventIdOrPrefix,
                declaration.IsPrefix ? TriggerEventMatchMode.Prefix : TriggerEventMatchMode.Exact,
                declaration.ArgsType.FullName)).ToArray();
            var editorKeys = editorEvents.Select(definition => (definition.Id, definition.MatchMode, definition.PayloadType)).ToArray();
            Assert.That(editorKeys, Is.EquivalentTo(generatedEvents));
            Assert.That(TypeCache.GetTypesWithAttribute<MobaTriggerEventAttribute>(), Does.Contain(typeof(ExternalEventDeclaration)));
            Assert.That(editorEvents.Select(definition => definition.Id), Does.Not.Contain(ExternalEventName));
            Assert.That(registry.TryGetArgsType(ExternalEventName, out _), Is.False);

            var generatedCatalog = new TriggerEventDescriptorCatalog(editorEvents);
            var projectEvents = TriggerEventDescriptorCatalog.FromProject(project);
            foreach (var declaration in declarations)
            {
                var eventName = declaration.IsPrefix
                    ? declaration.EventIdOrPrefix + "__mapping_contract__"
                    : declaration.EventIdOrPrefix;
                Assert.That(registry.TryGetArgsType(eventName, out var argsType), Is.True, eventName);
                Assert.That(argsType, Is.EqualTo(declaration.ArgsType), eventName);
                Assert.That(MobaTriggerEventCatalog.ResolveConfirmedEventType(eventName),
                    Is.EqualTo(declaration.IsPrefix ? null : argsType), eventName);
                foreach (var knownEvent in declaration.KnownEvents.Concat(declaration.KnownGlobalObjectEvents))
                {
                    Assert.That(registry.TryGetArgsType(knownEvent, out var knownType), Is.True, knownEvent);
                    Assert.That(MobaTriggerEventCatalog.ResolveConfirmedEventType(knownEvent), Is.EqualTo(knownType), knownEvent);
                }
                Assert.That(generatedCatalog.TryResolve(eventName, out var definition), Is.True, eventName);
                Assert.That(definition.PayloadType, Is.EqualTo(argsType.FullName), eventName);
                Assert.That(projectEvents.TryResolve(eventName, out var projectDefinition), Is.True, eventName);
                Assert.That(projectDefinition.PayloadType, Is.EqualTo(argsType.FullName).Or.EqualTo(argsType.Name), eventName);
                Assert.That(MobaTriggerEventCatalog.TryGetPayloadFields(argsType, out var fields), Is.True, eventName);
                Assert.That(definition.PayloadFields.Select(field => field.Path), Is.EquivalentTo(fields.Where(field => !field.AuthoringDirectOnly).Select(field => field.Path)), eventName);
                Assert.That(projectDefinition.PayloadFields.Select(field => field.Path), Is.EquivalentTo(definition.PayloadFields.Select(field => field.Path)), eventName);
            }
            foreach (var definition in projectEvents.Definitions)
                if (registry.TryGetArgsType(definition.Id, out var argsType))
                    Assert.That(definition.PayloadType, Is.EqualTo(argsType.FullName).Or.EqualTo(argsType.Name), definition.Id);
            var prefixMembers = typeof(MobaTriggerEventCatalog).Assembly.GetTypes()
                .SelectMany(type => type.GetCustomAttributes<MobaTriggerPrefixMemberAttribute>(inherit: false)).ToArray();
            Assert.That(prefixMembers, Is.Not.Empty);
            foreach (var member in prefixMembers)
            {
                Assert.That(registry.TryGetExactArgsType(member.EventName, out _), Is.False, member.EventName);
                Assert.That(registry.TryGetArgsType(member.EventName, out var payloadType), Is.True, member.EventName);
                Assert.That(MobaTriggerEventCatalog.ResolveConfirmedEventType(member.EventName), Is.EqualTo(payloadType), member.EventName);
                var (channelType, globalPayloadType) = MobaTriggerEventCatalog.ResolveGlobalSubscription(member.EventName, payloadType);
                Assert.That(channelType, Is.EqualTo(member.GlobalObjectChannel ? typeof(object) : payloadType), member.EventName);
                Assert.That(globalPayloadType, Is.EqualTo(payloadType), member.EventName);
                Assert.That(generatedCatalog.TryResolve(member.EventName, out var definition), Is.True, member.EventName);
                Assert.That(definition.PayloadType, Is.EqualTo(payloadType.FullName), member.EventName);
            }
        }

        [TestCase("buff.apply")]
        [TestCase("presentation.play")]
        [TestCase("projectile.hit")]
        [TestCase("unit.hero.takedown")]
        public void GeneratedEvents_FieldlessSubscriptionsDoNotExposeClrMembers(string eventName)
        {
            var project = LoadProject();
            var catalog = TriggerEventDescriptorCatalog.FromProject(project);
            Assert.That(catalog.TryResolve(eventName, out var definition), Is.True);
            Assert.That(definition.PayloadFields, Is.Empty);
        }

        [Test]
        public void GeneratedEvents_SkillCastStaticCatalogHasOnlyReadableFixedFields()
        {
            var project = LoadProject();
            var context = new TriggerAuthoringValueRefEditorContext
            {
                Project = project,
                Events = TriggerEventDescriptorCatalog.FromProject(project),
                Trigger = new TriggerDefinitionData { EntryMode = TriggerEntryMode.Event, Event = "skill.cast.start" }
            };
            Assert.That(context.ResolveEventDefinition().PayloadFields.Select(field => field.Path), Is.EquivalentTo(
                new[] { "skill.id", "skill.slot", "skill.level", "caster.actor_id", "target.actor_id" }));
            Assert.That(context.ResolveFieldIds().Select(field => field.Path), Is.EquivalentTo(new[] { "caster.actor_id", "target.actor_id" }));
        }

        [Test]
        public void GeneratedEvents_ConfiguredFieldsShareValueExpressionAndValidationOptions()
        {
            var project = LoadProject();
            var events = TriggerEventDescriptorCatalog.FromProject(project);
            var rule = new TriggerDefinitionData { Id = 1, EntryMode = TriggerEntryMode.Event, Event = "skill.cast.start", Scope = "owner" };
            var context = new TriggerAuthoringValueRefEditorContext { Project = project, Events = events, Trigger = rule };
            Assert.That(MobaGeneratedPayloadAccessorManifest.TryGetDynamicFields(typeof(SkillCastContext), out var dynamicCatalog), Is.True);
            var expected = dynamicCatalog.EnumerateFields(MobaExplainWorkbenchTools.ReadPublishedConfig()).Select(field => field.Path).ToArray();
            Assert.That(expected, Is.Not.Empty);
            Assert.That(TriggerAuthoringValueRefEditor.CollectPathOptions(TriggerValueSource.Payload, TriggerValueType.Number,
                TriggerParameterAccess.Read, context).Where(field => field.Path.StartsWith(dynamicCatalog.Prefix, StringComparison.Ordinal)).Select(field => field.Path), Is.EquivalentTo(expected));
            Assert.That(TriggerAuthoringValueRefEditor.CollectExpressionReferences(context).Where(field => field.Expression.StartsWith("payload." + dynamicCatalog.Prefix, StringComparison.Ordinal)).Select(field => field.Expression), Is.EquivalentTo(expected.Select(path => "payload." + path)));
            Assert.That(events.TryResolveForAuthoring(rule, out var authoring), Is.True);
            Assert.That(authoring.PayloadFields.Select(field => field.Path), Does.Contain(expected[0]));
            Assert.That(context.ResolveEventDefinition().PayloadFields.Select(field => field.Path), Does.Not.Contain(expected[0]));
            Assert.That(context.ResolveFieldIds().Select(field => field.Path), Does.Not.Contain(expected[0]));

            rule.Actions = new TriggerNodeData { Type = "advance_gameplay_counter", Arguments = { IndirectField("key_id", 1), PayloadRead("threshold", expected[0]) } };
            var module = new TriggerAuthoringModuleData { ModuleId = "dynamic-field-test", Triggers = { rule } };
            var validation = new TriggerAuthoringValidationContext { Events = events, Types = TriggerTypeDescriptorCatalog.CreateForProject(project) };
            Assert.That(TriggerAuthoringValidator.Validate(module, validation).Any(item => item.Code == "TRG1307"), Is.False);
            rule.Actions.Arguments[1].Value.Path = dynamicCatalog.Prefix + "not_a_published_parameter_probe";
            Assert.That(TriggerAuthoringValidator.Validate(module, validation).Any(item => item.Code == "TRG1307"), Is.True);
            rule.Event = "skill.unpublished_test_event";
            Assert.That(context.ResolveEventDefinition().PayloadType, Is.EqualTo(typeof(SkillCastContext).FullName));
            Assert.That(context.ResolveFieldIds(), Is.Empty);
            Assert.That(context.ResolveReadablePayloadFields().Any(field => expected.Contains(field.Path)), Is.False);
            rule.EntryMode = TriggerEntryMode.Callable;
            Assert.That(context.ResolveReadablePayloadFields(), Is.Empty);
        }

        [Test]
        public void HealBefore_RuleScopeSelectsActualPayloadForOptionsAndValidation()
        {
            var project = LoadProject();
            var events = TriggerEventDescriptorCatalog.FromProject(project);
            var rule = new TriggerDefinitionData
            {
                Id = 1, EntryMode = TriggerEntryMode.Event, Event = HealPipelineEvents.BeforeApply, Scope = "owner",
                Actions = new TriggerNodeData
                {
                    Type = "advance_gameplay_counter",
                    Arguments = { IndirectField("key_id", 1), PayloadRead("threshold", MobaBattlePayloadFields.RequestedValue) }
                }
            };
            var context = new TriggerAuthoringValueRefEditorContext { Project = project, Events = events, Trigger = rule };
            var module = new TriggerAuthoringModuleData { ModuleId = "heal-before-scope", Triggers = { rule } };
            var validation = new TriggerAuthoringValidationContext { Events = events, Types = TriggerTypeDescriptorCatalog.CreateForProject(project) };

            Assert.That(context.ResolveEventDefinition().PayloadType, Is.EqualTo(typeof(MobaHealRequest).FullName));
            Assert.That(context.ResolveReadablePayloadFields().Select(field => field.Path), Does.Contain(MobaBattlePayloadFields.RequestedValue));
            Assert.That(TriggerAuthoringValidator.Validate(module, validation).Any(item => item.Code == "TRG1307"), Is.False);

            rule.Scope = "global";
            Assert.That(context.ResolveEventDefinition().PayloadType, Is.EqualTo(typeof(MobaHealTransaction).FullName));
            Assert.That(context.ResolveReadablePayloadFields(), Is.Empty);
            Assert.That(context.ResolveFieldIds(), Is.Empty);
            Assert.That(TriggerAuthoringValueRefEditor.CollectExpressionReferences(context).Select(field => field.Expression),
                Does.Not.Contain("payload." + MobaBattlePayloadFields.RequestedValue));
            Assert.That(TriggerAuthoringValidator.Validate(module, validation).Any(item => item.Code == "TRG1307"), Is.True);

            Assert.That(events.TryResolve(rule.Event, out var directoryEntry), Is.True);
            Assert.That(directoryEntry.PayloadType, Is.EqualTo(typeof(MobaHealRequest).FullName));
            rule.Event = HealPipelineEvents.AfterApply;
            Assert.That(context.ResolveEventDefinition().PayloadType, Is.EqualTo(typeof(MobaHealthChangeResult).FullName));
            Assert.That(context.ResolveReadablePayloadFields().Select(field => field.Path), Does.Contain(MobaBattlePayloadFields.RequestedValue));
        }

        [Test]
        public void GeneratedEvents_GameplayFieldsMatchRuntimeReadersAndOverrideContract()
        {
            var project = LoadProject();
            var catalog = TriggerEventDescriptorCatalog.FromProject(project);
            Assert.That(MobaGeneratedPayloadAccessorManifest.TryGetFields(typeof(GameplayLifecycleEventArgs), out var fields), Is.True);
            Assert.That(fields.Count, Is.EqualTo(6));
            Assert.That(catalog.TryResolve(GameplayTriggerEvents.ScoreChanged, out var definition), Is.True);
            Assert.That(definition.PayloadFields.Select(field => (field.Path, field.Type)), Is.EquivalentTo(
                fields.Select(field => (field.Path, field.SupportsInt ? TriggerValueType.Integer : TriggerValueType.Number))));
            var args = new GameplayLifecycleEventArgs(12, 2.5f, 0.25f, "test", 3, 4, 8.75d);
            var accessor = new GameplayLifecyclePayloadAccessor();
            var expected = new Dictionary<string, double>
            {
                [GameplayTriggerEvents.FrameIndexField] = 12,
                [GameplayTriggerEvents.ElapsedSecondsField] = 2.5,
                [GameplayTriggerEvents.DeltaSecondsField] = 0.25,
                [GameplayTriggerEvents.WinTeamIdField] = 3,
                [GameplayTriggerEvents.TeamIdField] = 4,
                [GameplayTriggerEvents.ScoreField] = 8.75,
            };
            foreach (var field in fields)
            {
                Assert.That(field.Id, Is.EqualTo(GameplayTriggerEvents.FieldId(field.Path)));
                Assert.That(GameplayLifecyclePayloadAccessor.SupportsField(field.Id), Is.True);
                Assert.That(accessor.TryGet(in args, field.Id, out double number), Is.True);
                Assert.That(number, Is.EqualTo(expected[field.Path]));
                Assert.That(accessor.TryGet(in args, field.Id, out int integer), Is.EqualTo(field.SupportsInt));
                if (field.SupportsInt) Assert.That(integer, Is.EqualTo((int)expected[field.Path]));
                else Assert.That(integer, Is.Zero);
            }
            var reasonId = GameplayTriggerEvents.FieldId("reason");
            Assert.That(GameplayLifecyclePayloadAccessor.SupportsField(reasonId), Is.False);
            Assert.That(accessor.TryGet(in args, reasonId, out double _), Is.False);
            Assert.That(accessor.TryGet(in args, reasonId, out int _), Is.False);
            var temporaryProject = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringProjectAsset>();
            var asset = UnityEngine.ScriptableObject.CreateInstance<TriggerEventCatalogAsset>();
            try
            {
                var stale = new TriggerEventDefinitionData
                {
                    Id = GameplayTriggerEvents.ScoreChanged,
                    PayloadType = nameof(GameplayLifecycleEventArgs),
                    DisplayName = "自定义名称",
                    PayloadFields = new List<TriggerPayloadFieldData> { new TriggerPayloadFieldData { Path = "reason", Type = TriggerValueType.Integer } },
                };
                asset.Events.Add(stale);
                temporaryProject.SetCatalogs(asset, null);
                temporaryProject.SetExtensionIds(new[] { MobaTriggerAuthoringExtension.ExtensionId });
                Assert.That(TriggerEventDescriptorCatalog.FromProject(temporaryProject).TryResolve(stale.Id, out var merged), Is.True);
                Assert.That(merged.PayloadFields.Select(field => field.Path), Is.EquivalentTo(expected.Keys));
                Assert.That(merged.DisplayName, Is.EqualTo(stale.DisplayName));
                Assert.That(stale.PayloadFields.Single().Path, Is.EqualTo("reason"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temporaryProject);
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [TestCase(MobaMinionEvents.BaseDamage, typeof(MobaMinionBaseDamageEvent), 6)]
        [TestCase(MobaStructureEvents.Damaged, typeof(MobaStructureEventArgs), 8)]
        [TestCase(MobaStructureEvents.Destroyed, typeof(MobaStructureEventArgs), 8)]
        [TestCase("heal.apply.before", typeof(MobaHealRequest), 7)]
        [TestCase("heal.apply.after", typeof(MobaHealthChangeResult), 12)]
        [TestCase("health.change.committed", typeof(MobaHealthChangeResult), 12)]
        [TestCase("unit.die", typeof(UnitDieEventPayload), 8)]
        [TestCase("unit.spawn", typeof(UnitEventPayload), 1)]
        [TestCase("unit.despawn", typeof(UnitEventPayload), 1)]
        [TestCase("unit.respawn", typeof(UnitEventPayload), 1)]
        [TestCase("damage.attack.created", typeof(AttackInfo), 12)]
        [TestCase("damage.attack.before_calc", typeof(AttackInfo), 12)]
        [TestCase("damage.apply.after", typeof(DamageResult), 10)]
        [TestCase("damage.calc.begin", typeof(AttackCalcInfo), 14)]
        [TestCase("damage.calc.after_base", typeof(AttackCalcInfo), 14)]
        [TestCase("damage.calc.after_mitigate", typeof(AttackCalcInfo), 14)]
        [TestCase("damage.calc.after_shield", typeof(AttackCalcInfo), 14)]
        [TestCase("damage.calc.final", typeof(AttackCalcInfo), 14)]
        [TestCase("damage.apply.before", typeof(AttackCalcInfo), 14)]
        [TestCase("summon.spawn", typeof(SummonEventPayload), 5)]
        [TestCase("summon.despawn", typeof(SummonEventPayload), 5)]
        [TestCase("summon.die", typeof(SummonEventPayload), 5)]
        [TestCase("summon.", typeof(SummonEventPayload), 5)]
        [TestCase("area.", typeof(AreaEventArgs), 3)]
        [TestCase("area.spawn", typeof(AreaEventArgs), 3)]
        [TestCase("area.tick", typeof(AreaEventArgs), 3)]
        [TestCase("area.enter", typeof(AreaEventArgs), 3)]
        [TestCase("area.cross", typeof(AreaEventArgs), 3)]
        [TestCase("area.exit", typeof(AreaEventArgs), 3)]
        [TestCase("area.end", typeof(AreaEventArgs), 3)]
        public void GeneratedEvents_BattlePayloadFieldsComeFromCompleteAccessors(string eventName, Type payload, int count)
        {
            var project = LoadProject();
            var authored = project.EventCatalog.Events.Single(item => item.Id == eventName);
            Assert.That(authored.PayloadType, Is.Empty);
            Assert.That(authored.PayloadFields, Is.Empty);
            Assert.That(MobaGeneratedPayloadAccessorManifest.TryGetFields(payload, out var fields), Is.True);
            Assert.That(fields.Count, Is.EqualTo(count));
            Assert.That(TriggerEventDescriptorCatalog.FromProject(project).TryResolve(eventName, out var actual), Is.True);
            Assert.That(actual.PayloadType, Is.EqualTo(payload.FullName));
            Assert.That(actual.PayloadFields.Select(field => (field.Path, field.Type)), Is.EquivalentTo(
                fields.Where(field => !field.AuthoringDirectOnly).Select(field => (field.Path, field.ValueKind == PayloadAccessorValueKind.Bool
                    ? TriggerValueType.Boolean : field.SupportsInt ? TriggerValueType.Integer : TriggerValueType.Number))));
            Assert.That(actual.DisplayName, Is.EqualTo(authored.DisplayName));
            var selectable = fields.Where(field => !string.IsNullOrEmpty(field.FieldIdLabel)).ToArray();
            if (payload == typeof(DamageResult))
            {
                Assert.That(selectable.Single().Path, Is.EqualTo(MobaBattlePayloadFields.TargetActorId));
                Assert.That(selectable.Single().FieldIdLabel, Is.EqualTo("目标 Actor"));
            }
            else Assert.That(selectable, Is.Empty);
        }

        [TestCase(GameplayTriggerEvents.Started, GameplayTriggerEvents.FrameIndexField, "reason")]
        [TestCase(MobaMinionEvents.BaseDamage, "wave_id", "team_id")]
        [TestCase(MobaStructureEvents.Damaged, "remaining_hp", "wave_id")]
        [TestCase("heal.apply.before", "allow_dead_target", "applied_value")]
        [TestCase("heal.apply.after", "overheal_value", "allow_dead_target")]
        [TestCase("health.change.committed", "target_hp", "heal_type")]
        [TestCase("unit.die", "damage_value", "team")]
        [TestCase("unit.spawn", "unit_actor_id", "killer_actor_id")]
        [TestCase("damage.attack.created", "base_damage", "shield_absorb")]
        [TestCase("damage.attack.before_calc", "target_hp", "damage_value")]
        [TestCase("damage.apply.after", "shield_absorb", "raw_damage")]
        [TestCase("damage.calc.begin", "base_damage", "target_hp")]
        [TestCase("damage.calc.after_base", "raw_damage", "target_max_hp")]
        [TestCase("damage.calc.after_mitigate", "mitigated_damage", "target_hp")]
        [TestCase("damage.calc.after_shield", "shield_absorb", "target_max_hp")]
        [TestCase("damage.calc.final", "final_damage", "target_hp")]
        [TestCase("damage.apply.before", "hp_damage", "target_max_hp")]
        [TestCase("summon.spawn", "summon_actor_id", "source_actor_id")]
        [TestCase("summon.despawn", "reason", "target_actor_id")]
        [TestCase("summon.die", "root_owner_actor_id", "damage_value")]
        [TestCase("summon.spawn.owner.1234", "owner_actor_id", "target_actor_id")]
        [TestCase("area.cross", "crossing_direction", "target_actor_id")]
        [TestCase("area.tick", "crossing_direction", "area_residence_ratio")]
        public void GeneratedEvents_PayloadReadReviewUsesCompleteAccessorContract(string eventName, string supported, string unreadable)
        {
            const int ruleId = 990101;
            var rule = new TriggerDefinitionData
            {
                Id = ruleId,
                Scope = "owner",
                Event = eventName,
                EntryMode = TriggerEntryMode.Event,
                Actions = new TriggerNodeData { Type = "set_num_var", Arguments = { PayloadRead("value", supported) } }
            };
            var plan = new TriggerPlan<object>(0, 0, ruleId);
            var record = new TriggerPlanJsonDatabase.Record(ruleId, eventName, TriggeringIdUtil.GetEventEid(eventName), TriggerPlanScope.OwnerBound, in plan);
            var locations = new[] { new BattleTriggerAnalysisIndex.Location("passives", 1, "测试订阅", entry: MobaTriggerEntryKind.PassiveSubscription) };
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, record, diagnostics);
            Assert.That(diagnostics.Count(item => item.Code == "MOBA-PAYLOAD-SUPPORTED"), Is.EqualTo(1));
            rule.Actions.Arguments[0].Value.Path = unreadable;
            diagnostics.Clear();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, record, diagnostics);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-UNREADABLE").Message, Does.Contain(unreadable));
        }

        [TestCase("projectile.hit")]
        [TestCase("projectile.spawn")]
        [TestCase("projectile.tick")]
        [TestCase("projectile.exit")]
        public void GeneratedEvents_ProjectileSubscriptionDoesNotUseStagePayload(string eventName)
        {
            var project = LoadProject();
            var authored = project.EventCatalog.Events.Single(definition => definition.Id == eventName);
            Assert.That(authored.PayloadType, Is.Null.Or.Empty);
            Assert.That(authored.PayloadFields, Is.Empty);
            var catalog = TriggerEventDescriptorCatalog.FromProject(project);
            var generated = new TriggerEventDescriptorCatalog(TriggerAuthoringExtensionRegistry.GetEvents(project));
            Assert.That(generated.TryResolve(eventName, out var subscription), Is.True);
            Assert.That(catalog.TryResolve(eventName, out var actual), Is.True);
            Assert.That(actual.PayloadType, Is.EqualTo(subscription.PayloadType));
            Assert.That(actual.PayloadFields.Select(field => (field.Path, field.Type)),
                Is.EquivalentTo(subscription.PayloadFields.Select(field => (field.Path, field.Type))));
            Assert.That(actual.PayloadFields.Select(field => field.Path), Does.Not.Contain("source_actor_id"));
            Assert.That(actual.DisplayName, Is.EqualTo(authored.DisplayName));
            Assert.That(catalog.TryResolve("projectile.__unregistered__", out _), Is.False);
        }

        [Test]
        public void GeneratedEvents_ProjectileArrivalIsStageOnly()
        {
            const string stageName = "projectile.arrival";
            var catalog = TriggerEventDescriptorCatalog.FromProject(LoadProject());
            Assert.That(catalog.TryResolve(stageName, out _), Is.False);
            Assert.That(MobaEventSubscriptionRegistry.CreateGeneratedOnly().TryGetArgsType(stageName, out _), Is.False);
        }

        [Test]
        public void GeneratedEvents_AuthoringCatalogDoesNotImportDynamicallyDiscoveredMappings()
        {
            var generated = MobaEventSubscriptionRegistry.CreateGeneratedOnly();
            var dynamicRegistry = new MobaEventSubscriptionRegistry();
            dynamicRegistry.DiscoverAndRegister(typeof(ExternalEventDeclaration).Assembly);
            Assert.That(dynamicRegistry.TryGetArgsType(ExternalEventName, out var argsType), Is.True);
            Assert.That(argsType, Is.EqualTo(typeof(DamageResult)));
            Assert.That(generated.TryGetArgsType(ExternalEventName, out _), Is.False);
            Assert.That(TriggerAuthoringExtensionRegistry.GetEvents(LoadProject()).Select(definition => definition.Id),
                Does.Not.Contain(ExternalEventName));
        }

        [TestCase(TriggeringConstants.Actions.Dash)]
        [TestCase(TriggeringConstants.Actions.Jump)]
        [TestCase(TriggeringConstants.Actions.Pull)]
        public void MotionActions_PreserveContinuousAuthoringFieldsThroughRuntimeExport(string name)
        {
            var generated = MobaGeneratedPlanActionAuthoringCatalog.Enumerate().Single(entry => entry.Name == name);
            Assert.That(generated.Category, Is.EqualTo("Action/Motion"));
            var fields = new[]
            {
                (Name: "continuous_process_id", Type: TriggerValueType.Integer, Values: new long[] { 101 }),
                (Name: "continuous_tag_template_id", Type: TriggerValueType.Integer, Values: new long[] { 102 }),
                (Name: "trigger_ids", Type: TriggerValueType.IntegerList, Values: new long[] { 301, 302, 301 }),
                (Name: "interval_ms", Type: TriggerValueType.Integer, Values: new long[] { 250 }),
                (Name: "interval_trigger_ids", Type: TriggerValueType.IntegerList, Values: new long[] { 401, 402 })
            };
            var project = LoadProject();
            var mobaTypes = new TriggerTypeDescriptorCatalog();
            new MobaTriggerAuthoringExtension().Register(new TriggerAuthoringExtensionContext(project, mobaTypes, null, null, null));
            Assert.That(mobaTypes.TryGet(TriggerNodeKind.Action, name, out var descriptor), Is.True);
            Assert.That(descriptor.RuntimeSupported, Is.True);
            Assert.That((descriptor.DisplayName, descriptor.Category), Is.EqualTo((generated.DisplayName, generated.Category)));
            var fieldNames = new HashSet<string>(fields.Select(field => field.Name), StringComparer.Ordinal);
            var authoredFields = descriptor.Parameters.Where(parameter => fieldNames.Contains(parameter.Name)).ToArray();
            Assert.That(authoredFields.Select(field => (field.Name, field.Type)), Is.EqualTo(fields.Select(field => (field.Name, field.Type))));
            Assert.That(authoredFields.All(field => !field.Required && field.Access == TriggerParameterAccess.Read &&
                field.AllowedSources == TriggerValueSourceMask.All && string.IsNullOrEmpty(field.SemanticId)), Is.True);

            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(project);
                module.Module.ModuleId = "continuous_motion_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                var id = drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = name, NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;
                foreach (var field in fields)
                    node.Arguments.Add(new TriggerArgumentData
                    {
                        Name = field.Name,
                        Value = new TriggerValueRefData
                        {
                            Source = TriggerValueSource.Constant,
                            Type = field.Type,
                            IntegerValue = field.Type == TriggerValueType.Integer ? field.Values[0] : 0,
                            IntegerListValue = field.Type == TriggerValueType.IntegerList ? field.Values.ToList() : new List<long>(),
                        },
                    });

                var build = TriggerAuthoringRuntimeExporter.Build(module.Module, TriggerAuthoringValidationContext.Create(module));
                Assert.That(build.Success, Is.True, build.BuildMessage());
                var database = new TriggerPlanJsonDatabase();
                database.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(build.Database), module.Module.ModuleId);
                Assert.That(database.TryGetPlanByTriggerId(id, out var plan), Is.True);
                var call = plan.Actions.Single();
                Assert.That(call.Id, Is.EqualTo(TriggeringConstants.GetActionId(name)));
                var args = call.Args.ToDictionary(pair => pair.Key, pair => pair.Value);
                AbilityKit.Demo.Moba.Services.Motion.MobaMotionContinuousSettings ParseContinuous(Dictionary<string, ActionArgValue> namedArgs) => name switch
                {
                    TriggeringConstants.Actions.Dash => DashSchema.Instance.ParseArgs(namedArgs, default).Continuous,
                    TriggeringConstants.Actions.Jump => JumpSchema.Instance.ParseArgs(namedArgs, default).Continuous,
                    TriggeringConstants.Actions.Pull => PullSchema.Instance.ParseArgs(namedArgs, default).Continuous,
                    _ => throw new ArgumentOutOfRangeException(nameof(name)),
                };
                var continuous = ParseContinuous(args);
                Assert.That(continuous.ContinuousProcessId, Is.EqualTo(101));
                Assert.That(continuous.ContinuousTagTemplateId, Is.EqualTo(102));
                Assert.That(continuous.TriggerIds, Is.EqualTo(new[] { 301, 302, 301 }));
                Assert.That(continuous.IntervalMs, Is.EqualTo(250));
                Assert.That(continuous.IntervalTriggerIds, Is.EqualTo(new[] { 401, 402 }));

                var aliasArgs = new Dictionary<string, ActionArgValue>();
                foreach (var pair in new (string Key, int Value)[]
                {
                    ("continuous_id", 101), ("tag_template_id", 102), ("owner_trigger_ids_0", 301),
                    ("owner_trigger_ids_1", -1), ("owner_trigger_ids_2", 302), ("owner_trigger_ids_3", 301),
                    ("interval", 250), ("interval_effect_ids_0", 401), ("interval_effect_ids_1", 402)
                })
                    aliasArgs.Add(pair.Key, ActionArgValue.OfConst(pair.Value, pair.Key));
                var aliases = ParseContinuous(aliasArgs);
                Assert.That(aliases.ContinuousProcessId, Is.EqualTo(continuous.ContinuousProcessId));
                Assert.That(aliases.ContinuousTagTemplateId, Is.EqualTo(continuous.ContinuousTagTemplateId));
                Assert.That(aliases.TriggerIds, Is.EqualTo(continuous.TriggerIds));
                Assert.That(aliases.IntervalMs, Is.EqualTo(continuous.IntervalMs));
                Assert.That(aliases.IntervalTriggerIds, Is.EqualTo(continuous.IntervalTriggerIds));

                var defaults = ParseContinuous(new Dictionary<string, ActionArgValue>());
                Assert.That(defaults.ContinuousProcessId, Is.Zero);
                Assert.That(defaults.ContinuousTagTemplateId, Is.Zero);
                Assert.That(defaults.TriggerIds, Is.Empty);
                Assert.That(defaults.IntervalMs, Is.Zero);
                Assert.That(defaults.IntervalTriggerIds, Is.Empty);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(module);
            }
        }

        [Test]
        public void RuntimeActions_UseGeneratedModulesAndExposeSchemasToEditor()
        {
            var project = LoadProject();
            var mobaTypes = new TriggerTypeDescriptorCatalog();
            new MobaTriggerAuthoringExtension().Register(new TriggerAuthoringExtensionContext(project, mobaTypes, null, null, null));
            var projectTypes = TriggerTypeDescriptorCatalog.CreateForProject(project);
            var authored = mobaTypes.GetAll(TriggerNodeKind.Action).Where(action => action.RuntimeSupported).ToArray();
            Assert.That(authored, Is.Not.Empty);

            var modules = MobaGeneratedPlanActionManifest.CreateDescriptors();
            Assert.That(modules, Is.Not.Empty);
            var actions = RegisterActions(modules);
            var moduleNames = new HashSet<string>(modules.Select(module => module.ActionName), StringComparer.Ordinal);
            var generatedNames = MobaGeneratedPlanActionAuthoringCatalog.Enumerate().Select(entry => entry.Name).ToArray();
            Assert.That(generatedNames, Is.Unique);
            Assert.That(generatedNames, Does.Not.Contain(TriggeringConstants.Actions.DebugLog));
            var generatedAuthoringNames = new HashSet<string>(generatedNames, StringComparer.Ordinal);
            var problems = new List<string>();
            foreach (var name in generatedAuthoringNames.Except(moduleNames))
                problems.Add($"{name}: generated authoring entry has no runtime module");

            foreach (var descriptor in authored)
            {
                var name = descriptor.Type;
                if (!projectTypes.TryGet(TriggerNodeKind.Action, name, out var visible) || !visible.RuntimeSupported)
                    problems.Add($"{name}: production project descriptor missing");
                if (!moduleNames.Contains(name))
                    problems.Add($"{name}: generated action module missing");
            }

            foreach (var module in modules)
            {
                var name = module.ActionName;
                var actionId = TriggeringConstants.GetActionId(name);
                if (!actions.TryGet<NamedAction0<object, object, IWorldResolver>>(actionId, out _, out _))
                    problems.Add($"{name}: runtime action handler missing");
                if (!ActionSchemaRegistry.TryGet(actionId, out var schema) || !schema.ActionId.Equals(actionId))
                {
                    problems.Add($"{name}: runtime action schema missing or has a different ID");
                    continue;
                }

                var declaration = schema.ArgsType.GetCustomAttribute<GenerateMobaPlanActionSchemaAttribute>();
                var declaresAuthoring = declaration != null &&
                    !string.IsNullOrWhiteSpace(declaration.AuthoringDisplayName) && !string.IsNullOrWhiteSpace(declaration.AuthoringCategory);
                if (generatedAuthoringNames.Contains(name) != declaresAuthoring)
                    problems.Add($"{name}: generated catalog inclusion does not match the schema's authoring declaration");
                if (!declaresAuthoring)
                    continue;

                if (!mobaTypes.TryGet(TriggerNodeKind.Action, name, out var descriptor) || !descriptor.RuntimeSupported)
                {
                    problems.Add($"{name}: authored schema has no runtime-supported MOBA authoring registration");
                    continue;
                }

                var argsType = schema.ArgsType;
                var schemaName = argsType.Name.EndsWith("Args", StringComparison.Ordinal)
                    ? argsType.Name.Substring(0, argsType.Name.Length - 4) + "Schema"
                    : argsType.Name + "Schema";
                var schemaType = argsType.Assembly.GetType(argsType.Namespace + "." + schemaName);
                Assert.That(schemaType, Is.Not.Null, $"{name}: schema type missing");
                ParameterInfo[] parameters;
                if (declaration.FactoryMethod == null)
                {
                    var constructors = argsType.GetConstructors();
                    if (constructors.Length == 0)
                    {
                        const BindingFlags instanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                        Assert.That(argsType.IsValueType && !argsType.IsByRefLike, Is.True, name);
                        Assert.That(argsType.GetConstructors(instanceMembers), Is.Empty, name);
                        Assert.That(argsType.GetMembers(instanceMembers).Where(member => member is FieldInfo || member is PropertyInfo || member is EventInfo), Is.Empty, name);
                        parameters = Array.Empty<ParameterInfo>();
                    }
                    else if (constructors.Length == 1)
                    {
                        parameters = constructors[0].GetParameters();
                    }
                    else
                    {
                        var annotated = constructors.Select(constructor => constructor.GetParameters())
                            .Where(overload => overload.Any(parameter => parameter.IsDefined(typeof(MobaPlanActionArgAttribute), false)))
                            .ToArray();
                        Assert.That(annotated, Has.Length.EqualTo(1), $"{name}: expected one constructor with argument metadata");
                        parameters = annotated[0];
                    }
                }
                else
                {
                    var factory = schemaType.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                        .Single(method => method.Name == declaration.FactoryMethod && !method.IsGenericMethod && method.ReturnType == argsType);
                    parameters = factory.GetParameters();
                    if (declaration.FactoryUsesParseContext) parameters = parameters.Take(parameters.Length - 2).ToArray();
                }
                var fields = parameters.Select(parameter => parameter.GetCustomAttribute<MobaPlanActionArgAttribute>()).ToArray();
                Assert.That(fields, Is.All.Not.Null, $"{name}: construction parameters must declare argument metadata");

                var canonical = fields.Where(field => !field.AuthoringHidden && field.Kind != MobaPlanActionArgKind.TargetRequest && field.Kind != MobaPlanActionArgKind.Magnitude && field.Kind != MobaPlanActionArgKind.Presence && field.Kind != MobaPlanActionArgKind.ResolvedNumberPresence && field.Kind != MobaPlanActionArgKind.ConstructorDefault && field.Kind != MobaPlanActionArgKind.Custom).ToDictionary(field => field.Aliases.First(alias => !string.IsNullOrWhiteSpace(alias)),
                    field => field.AuthoringRequired, StringComparer.Ordinal);
                for (var index = 0; index < fields.Length; index++)
                {
                    var custom = fields[index];
                    if (custom.Kind != MobaPlanActionArgKind.Custom) continue;
                    var readerInputs = (custom.ReaderInputs ?? Array.Empty<string>()).Select(input =>
                        parameters.Take(index).Single(parameter => parameter.Name == input).ParameterType).ToArray();
                    var contextualTypes = new[] { typeof(Dictionary<string, ActionArgValue>), typeof(ExecCtx<IWorldResolver>) }.Concat(readerInputs).ToArray();
                    var contextFreeTypes = new[] { typeof(Dictionary<string, ActionArgValue>) }.Concat(readerInputs).ToArray();
                    var reader = (custom.ReaderType ?? schemaType).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                        .Single(method =>
                        {
                            if (method.Name != custom.ReaderMethod || method.IsGenericMethod || method.ReturnType != parameters[index].ParameterType) return false;
                            var readerTypes = method.GetParameters().Select(parameter => parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType() : parameter.ParameterType).ToArray();
                            return readerTypes.SequenceEqual(contextualTypes) || readerTypes.SequenceEqual(contextFreeTypes);
                        });
                    foreach (var field in reader.GetCustomAttributes<MobaPlanActionAuthoringFieldAttribute>())
                        canonical.Add(field.Name, field.Required);
                }
                if (fields.Any(field => field.Kind == MobaPlanActionArgKind.TargetRequest))
                {
                    Assert.That(mobaTypes.TryGet(TriggerNodeKind.Action, "remove_buff", out var reference), Is.True);
                    foreach (var field in reference.Parameters.SkipWhile(field => field.Name != "target"))
                        canonical.Add(field.Name, field.Required);
                }
                if (fields.Any(field => field.Kind == MobaPlanActionArgKind.Magnitude))
                {
                    Assert.That(mobaTypes.TryGet(TriggerNodeKind.Action, "give_damage", out var reference), Is.True);
                    foreach (var field in reference.Parameters.SkipWhile(field => field.Name != "magnitude_terms").TakeWhile(field => field.Name != "target"))
                        canonical.Add(field.Name, field.Required);
                }
                if (name != declaration.ActionName)
                {
                    var variant = schema.ArgsType.GetCustomAttributes<MobaPlanActionSchemaVariantAttribute>().Single(item => item.ActionName == name);
                    foreach (var field in variant.AuthoringRequiredFields ?? Array.Empty<string>()) canonical[field] = true;
                    foreach (var field in variant.AuthoringOptionalFields ?? Array.Empty<string>()) canonical[field] = false;
                }
                var visibleFields = descriptor.Parameters.ToDictionary(field => field.Name, field => field.Required, StringComparer.Ordinal);
                if (visibleFields.Any(field => !canonical.TryGetValue(field.Key, out var required) || required != field.Value) ||
                    canonical.Any(field => !visibleFields.ContainsKey(field.Key)))
                    problems.Add($"{name}: authoring fields differ from the generated schema's canonical names or required flags");
            }

            Assert.That(problems, Is.Empty, string.Join(Environment.NewLine, problems));
        }

        [Test]
        public void PlanPredicateCatalog_RegistersEveryDeclaredFunctionWithStableIdAndHandler()
        {
            Assert.That(typeof(MobaPlanPredicateFunctions).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.FieldType == typeof(FunctionId)), Is.Empty,
                "Obtain IDs from the canonical function keys, not per-function alias fields.");
            var predicates = MobaPlanPredicateFunctions.Predicates;
            var keys = typeof(CombatPredicateContracts.Function).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.IsLiteral && field.FieldType == typeof(string))
                .Select(field => (string)field.GetRawConstantValue()).ToArray();
            Assert.That(predicates.Select(predicate => predicate.FunctionKey), Is.EquivalentTo(keys));
            Assert.That(predicates.Select(predicate => predicate.Id.Value).Distinct().Count(), Is.EqualTo(predicates.Count));
            var functions = new FunctionRegistry();
            MobaPlanPredicateFunctions.Register(functions);
            Assert.That(functions.RegistrationVersion, Is.EqualTo(predicates.Count));
            foreach (var predicate in predicates)
            {
                Assert.That(predicate.Id.Value, Is.EqualTo(StableStringId.Get(predicate.FunctionKey)));
                Assert.That(functions.TryGet<Predicate2<object, IWorldResolver>>(predicate.Id, out var handler, out var deterministic),
                    Is.True, predicate.FunctionKey);
                Assert.That(handler, Is.EqualTo(predicate.Evaluate), predicate.FunctionKey);
                Assert.That(deterministic, Is.True, predicate.FunctionKey);
            }
        }

        private static void AssertRegisteredPredicateFunction(int functionId)
        {
            var functions = new FunctionRegistry();
            MobaPlanPredicateFunctions.Register(functions);
            Assert.That(functions.TryGet<Predicate2<object, IWorldResolver>>(new FunctionId(functionId), out _, out var deterministic), Is.True);
            Assert.That(deterministic, Is.True);
        }

        [Test]
        public void PlanPredicateCatalog_DirectAuthoringPreservesNodeTypesAndEditorFields()
        {
            var direct = MobaPlanPredicateFunctions.DirectAuthoringPredicates.ToArray();
            Assert.That(direct.Select(predicate => predicate.NodeType), Is.SupersetOf(new[]
            {
                "has_query_target", "source_target_tag_rules", "owner_matches_payload_source", "owner_matches_payload_target",
                "owner_same_team_as_payload_source", "owner_enemy_to_payload_target", "target_is_flying_projectile",
            }));
            foreach (var predicate in direct)
            {
                VerifyConditionExport(predicate.NodeType, new List<TriggerArgumentData>(), (_, _, descriptor) =>
                {
                    Assert.That((descriptor.DisplayName, descriptor.Category), Is.EqualTo((predicate.DisplayName, predicate.Category)));
                    var slots = new[] { predicate.Left, predicate.Right }.Where(slot => slot != null).ToArray();
                    Assert.That(descriptor.Parameters.Select(field => (field.Name, field.Required, field.SemanticId)),
                        Is.EqualTo(slots.Select(slot => (slot.Name, slot.Required, slot.SemanticId))));
                    Assert.That(descriptor.Parameters.All(field => field.Type == TriggerValueType.Integer &&
                        field.AllowedSources == TriggerValueSourceMask.Constant && field.Access == TriggerParameterAccess.Read), Is.True);
                });
            }
        }

        [Test]
        public void PlanPredicateCatalog_AllAuthoringNodesRoundTripToDeclaredRuntimeFunctions()
        {
            var project = LoadProject();
            var types = new TriggerTypeDescriptorCatalog();
            new MobaTriggerAuthoringExtension().Register(new TriggerAuthoringExtensionContext(project, types, null, null, null));
            var references = TriggerAuthoringReferenceCatalog.CreateForProject(project);
            var functions = new FunctionRegistry();
            MobaPlanPredicateFunctions.Register(functions);
            var coveredTypes = new HashSet<string>(StringComparer.Ordinal);
            var coveredFunctions = new HashSet<int>();

            foreach (var predicate in MobaPlanPredicateFunctions.DirectAuthoringPredicates)
            {
                var arguments = new List<TriggerArgumentData>();
                var left = AddSlot(predicate.Left);
                var right = AddSlot(predicate.Right);
                VerifyFunction(predicate.NodeType, predicate.FunctionKey, arguments, left, right);

                int AddSlot(MobaPlanPredicateFunctions.ConstantIdSlot slot)
                {
                    if (slot == null) return 0;
                    var id = PickReference(slot.SemanticId);
                    arguments.Add(ConditionInteger(slot.Name, id));
                    return id;
                }
            }

            var buffId = PickReference(MobaTriggerAuthoringSemanticIds.BuffSemanticId);
            foreach (var (mode, buffFunction, actorFunction) in new[]
            {
                (CombatPredicateTargetMode.Target, CombatPredicateContracts.Function.HasBuff, CombatPredicateContracts.Function.PayloadActorType),
                (CombatPredicateTargetMode.Source, CombatPredicateContracts.Function.HasBuffOwner, CombatPredicateContracts.Function.PayloadSourceActorType),
            })
            {
                VerifyFunction(CombatPredicateContracts.Type.HasBuff, buffFunction, new List<TriggerArgumentData>
                {
                    ConditionInteger(CombatPredicateContracts.Argument.BuffId, buffId),
                    ConditionBoolean(CombatPredicateContracts.Argument.CheckStack, true),
                    ConditionInteger(CombatPredicateContracts.Argument.TargetMode, (int)mode),
                }, buffId, 1d);
                VerifyFunction(CombatPredicateContracts.Type.PayloadActorType, actorFunction, new List<TriggerArgumentData>
                {
                    ConditionInteger(CombatPredicateContracts.Argument.Participant, (int)mode),
                    ConditionInteger(CombatPredicateContracts.Argument.MainType, (int)EntityMainType.Unit),
                    ConditionInteger(CombatPredicateContracts.Argument.UnitSubType, (int)UnitSubType.Hero),
                }, (int)EntityMainType.Unit, (int)UnitSubType.Hero);
            }

            foreach (var (mode, compareOp) in new[]
            {
                (HealthPercentCompareType.LessThan, "LessThan"),
                (HealthPercentCompareType.GreaterThan, "GreaterThan"),
            })
            {
                var node = RoundTrip(CombatPredicateContracts.Type.HealthPercent, new List<TriggerArgumentData>
                {
                    ConditionNumber(CombatPredicateContracts.Argument.Threshold, 35.5d),
                    ConditionInteger(CombatPredicateContracts.Argument.CompareType, (int)mode),
                });
                Assert.That((node.Kind, node.CompareOp.ToString()), Is.EqualTo((EBoolExprNodeKind.CompareNumeric, compareOp)));
                Assert.That((node.Left.Kind, node.Left.FieldId, node.Left.HasScale),
                    Is.EqualTo((ENumericValueRefKind.PayloadField, StableStringId.Get("payload:target_hp"), false)));
                Assert.That((node.Right.Kind, node.Right.FieldId, node.Right.HasScale, node.Right.Scale),
                    Is.EqualTo((ENumericValueRefKind.PayloadField, StableStringId.Get("payload:target_max_hp"), true, 35.5d / 100d)));
            }

            Assert.That(coveredTypes, Is.EquivalentTo(types.GetAll(TriggerNodeKind.Condition).Select(type => type.Type)),
                "Every MOBA authoring condition must have a successful export sample.");
            Assert.That(coveredFunctions, Is.EquivalentTo(MobaPlanPredicateFunctions.Predicates.Select(predicate => predicate.Id.Value)),
                "Every declared MOBA predicate function must be reachable from an authoring sample.");

            int PickReference(string semanticId)
            {
                var id = references.GetOptions(semanticId, TriggerValueType.Integer)
                    .Select(option => option.Value).Where(value => value > 0 && value <= int.MaxValue).OrderBy(value => value).FirstOrDefault();
                Assert.That(id, Is.Positive, "No valid authoring reference for " + semanticId);
                return (int)id;
            }

            void VerifyFunction(string type, string functionKey, List<TriggerArgumentData> arguments, double left, double right)
            {
                var node = RoundTrip(type, arguments);
                Assert.That((node.Kind, node.FunctionId.Value, (int)node.FunctionArity),
                    Is.EqualTo((EBoolExprNodeKind.Function, StableStringId.Get(functionKey), 2)), type);
                Assert.That((node.Left.Kind, node.Left.ConstValue, node.Right.Kind, node.Right.ConstValue),
                    Is.EqualTo((ENumericValueRefKind.Const, left, ENumericValueRefKind.Const, right)), type);
                Assert.That(functions.TryGet<Predicate2<object, IWorldResolver>>(node.FunctionId, out _, out var deterministic), Is.True, functionKey);
                Assert.That(deterministic, Is.True, functionKey);
                coveredFunctions.Add(node.FunctionId.Value);
            }

            BoolExprNode RoundTrip(string type, List<TriggerArgumentData> arguments)
            {
                BoolExprNode node = default;
                VerifyConditionExport(type, arguments, (module, context, _) =>
                {
                    var validated = TriggerAuthoringRuntimeExporter.Build(module, context);
                    Assert.That(validated.Success, Is.True, type + ": " + validated.BuildMessage());
                    var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                    Assert.That(prevalidated.Success, Is.True, type + ": " + prevalidated.BuildMessage());
                    var json = TriggerAuthoringRuntimeExporter.Serialize(validated.Database);
                    Assert.That(TriggerAuthoringRuntimeExporter.Serialize(prevalidated.Database), Is.EqualTo(json), type);

                    var database = new TriggerPlanJsonDatabase();
                    database.LoadFromJson(json, "predicate-catalog-" + type);
                    Assert.That(database.TryGetPlanByTriggerId(validated.Database.Triggers.Single().TriggerId, out var plan), Is.True, type);
                    node = plan.PredicateExpr.Nodes.Single();
                });
                coveredTypes.Add(type);
                return node;
            }
        }

        private static IEnumerable<TestCaseData> ParameterlessConditionCases() => MobaPlanPredicateFunctions.DirectAuthoringPredicates
            .Where(predicate => predicate.Left == null)
            .Select(predicate => new TestCaseData(predicate.NodeType, predicate.FunctionKey));

        [TestCaseSource(nameof(ParameterlessConditionCases))]
        public void ParameterlessCondition_ExportsExistingFunctionAndBindsDeterministicHandler(string type, string functionKey)
        {
            var project = LoadProject();
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(project);
                module.Module.ModuleId = "parameterless_condition_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                drawer.AddGlobalCallableDraft();
                var draft = module.Module.Triggers.Single();
                var original = project.Modules.SelectMany(asset => asset.Module.Triggers).Single(rule => rule.Id == 30040201);
                draft.Actions = UnityEngine.JsonUtility.FromJson<TriggerNodeData>(UnityEngine.JsonUtility.ToJson(original.Actions));
                draft.Condition = new TriggerNodeData { Kind = TriggerNodeKind.Condition, Type = type, NodeId = TriggerAuthoringNodeIdentity.Create() };

                var compile = TriggerAuthoringRuntimeExporter.Build(module.Module, TriggerAuthoringValidationContext.Create(module));
                Assert.That(compile.Success, Is.True, compile.BuildMessage());
                var predicate = compile.Database.Triggers.Single().Predicate.Nodes.Single();
                Assert.That(predicate.Kind, Is.EqualTo("Function"));
                Assert.That(predicate.FunctionId, Is.EqualTo(StableStringId.Get(functionKey)));
                Assert.That(predicate.FunctionArity, Is.EqualTo(2));
                Assert.That(predicate.Left.Kind, Is.EqualTo("Const"));
                Assert.That(predicate.Left.ConstValue, Is.Zero);
                Assert.That(predicate.Right.Kind, Is.EqualTo("Const"));
                Assert.That(predicate.Right.ConstValue, Is.Zero);

                AssertRegisteredPredicateFunction(predicate.FunctionId);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(module);
            }
        }

        [TestCase(true, 50010201, null, null, null)]
        [TestCase(false, 2004, null, null, null)]
        [TestCase(false, null, 2005, null, null)]
        [TestCase(false, 2004, 2005, null, null)]
        [TestCase(false, null, null, "TRG2024", ".arguments")]
        [TestCase(false, 0, 2005, "TRG2025", ".arguments.source_rule_group_id")]
        [TestCase(false, 2004, -1, "TRG2025", ".arguments.target_rule_group_id")]
        public void PositionalConditions_PreservePickersValidationAndFunctionSlots(bool query, int? leftId, int? rightId,
            string errorCode, string errorPath)
        {
            var leftName = query ? "query_template_id" : "source_rule_group_id";
            const string rightName = "target_rule_group_id";
            var project = LoadProject();
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(project);
                module.Module.ModuleId = "positional_condition_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                drawer.AddGlobalCallableDraft();
                var draft = module.Module.Triggers.Single();
                var original = project.Modules.SelectMany(asset => asset.Module.Triggers).Single(rule => rule.Id == 30040201);
                draft.Actions = UnityEngine.JsonUtility.FromJson<TriggerNodeData>(UnityEngine.JsonUtility.ToJson(original.Actions));
                draft.Condition = new TriggerNodeData
                {
                    Kind = TriggerNodeKind.Condition,
                    Type = query ? CombatPredicateContracts.Type.HasQueryTarget : "source_target_tag_rules",
                    NodeId = TriggerAuthoringNodeIdentity.Create()
                };
                if (rightId.HasValue) draft.Condition.Arguments.Add(ConstantId(rightName, rightId.Value));
                if (leftId.HasValue) draft.Condition.Arguments.Add(ConstantId(leftName, leftId.Value));

                var context = TriggerAuthoringValidationContext.Create(module);
                Assert.That(context.Types.TryGet(TriggerNodeKind.Condition, draft.Condition.Type, out var descriptor), Is.True);
                Assert.That(descriptor.Parameters.Select(field => field.Name), Is.EqualTo(query ? new[] { leftName } : new[] { leftName, rightName }));
                var semantic = query ? MobaTriggerAuthoringSemanticIds.SearchQuerySemanticId : MobaTriggerAuthoringSemanticIds.TagRuleGroupSemanticId;
                foreach (var field in descriptor.Parameters)
                    Assert.That((field.Type, field.Required, field.SemanticId, field.AllowedSources, field.Access),
                        Is.EqualTo((TriggerValueType.Integer, query, semantic, TriggerValueSourceMask.Constant, TriggerParameterAccess.Read)));

                var compile = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                if (errorCode != null)
                {
                    if (errorCode == "TRG2025")
                    {
                        Assert.That(compile.Success, Is.False);
                        Assert.That(compile.Diagnostics.Any(item => item.Code == "TRG1326" &&
                            item.Path.EndsWith(errorPath + ".integerValue", StringComparison.Ordinal)), Is.True, compile.BuildMessage());
                        compile = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module.Module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                    }
                    Assert.That(compile.Success, Is.False);
                    Assert.That(compile.Diagnostics.Any(item => item.Code == errorCode && item.Path.EndsWith(errorPath, StringComparison.Ordinal)),
                        Is.True, compile.BuildMessage());
                    return;
                }
                Assert.That(compile.Success, Is.True, compile.BuildMessage());
                var predicate = compile.Database.Triggers.Single().Predicate.Nodes.Single();
                Assert.That(predicate.Kind, Is.EqualTo("Function"));
                Assert.That(predicate.FunctionId, Is.EqualTo(StableStringId.Get(query ? CombatPredicateContracts.Function.HasQueryTarget :
                    CombatPredicateContracts.Function.SourceTargetTagRules)));
                AssertRegisteredPredicateFunction(predicate.FunctionId);
                Assert.That(predicate.FunctionArity, Is.EqualTo(2));
                Assert.That((predicate.Left.Kind, predicate.Left.ConstValue), Is.EqualTo(("Const", (double)(leftId ?? 0))));
                Assert.That((predicate.Right.Kind, predicate.Right.ConstValue), Is.EqualTo(("Const", (double)(rightId ?? 0))));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(module);
            }

            static TriggerArgumentData ConstantId(string name, int id) => new()
            {
                Name = name,
                Value = new TriggerValueRefData { Source = TriggerValueSource.Constant, Type = TriggerValueType.Integer, IntegerValue = id }
            };
        }

        [TestCase(CombatPredicateContracts.Type.HasQueryTarget, "query_template_id", "TRG2026")]
        [TestCase("source_target_tag_rules", "source_rule_group_id", "TRG2025")]
        [TestCase("source_target_tag_rules", "target_rule_group_id", "TRG2025")]
        public void PositionalConditions_RejectDynamicIdSourcesWithSameDiagnosticInBothExportPaths(string type, string field, string code)
        {
            VerifyConditionExport(type, new List<TriggerArgumentData>
            {
                new()
                {
                    Name = field,
                    Value = new TriggerValueRefData
                    {
                        Source = TriggerValueSource.Context, Type = TriggerValueType.Integer, Path = "id",
                    },
                },
            }, (module, context, _) =>
            {
                var validated = TriggerAuthoringRuntimeExporter.Build(module, context);
                AssertConditionDiagnostic(validated, code, field);
                var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                AssertConditionDiagnostic(prevalidated, code, field);
                var validationError = validated.Diagnostics.Single(item => item.Code == code);
                var compilationError = prevalidated.Diagnostics.Single(item => item.Code == code);
                Assert.That((validationError.Path, validationError.Message), Is.EqualTo((compilationError.Path, compilationError.Message)));
            });
        }

        [TestCase(0, -1, "source_rule_group_id")]
        [TestCase(null, -1, "target_rule_group_id")]
        public void PositionalConditions_StopAtFirstInvalidConstantSlot(int? sourceId, int targetId, string field)
        {
            var arguments = new List<TriggerArgumentData> { ConditionInteger("target_rule_group_id", targetId) };
            if (sourceId.HasValue) arguments.Add(ConditionInteger("source_rule_group_id", sourceId.Value));

            VerifyConditionExport(CombatPredicateContracts.Type.SourceTargetTagRules, arguments, (module, context, _) =>
            {
                var compile = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                AssertConditionDiagnostic(compile, "TRG2025", field);
                Assert.That(compile.Diagnostics.Count(item => item.Code == "TRG2025"), Is.EqualTo(1));
                Assert.That(compile.Diagnostics.Any(item => item.Code == "TRG2024"), Is.False);
            });
        }

        [TestCase(null, "TRG1212", ".arguments")]
        [TestCase(0, "TRG1326", ".arguments.query_template_id.integerValue")]
        public void QueryTarget_SeparatesReferenceValidationFromNumericCompilation(int? queryId, string code, string path)
        {
            const string field = "query_template_id";
            var arguments = new List<TriggerArgumentData>();
            if (queryId.HasValue) arguments.Add(ConditionInteger(field, queryId.Value));

            VerifyConditionExport(CombatPredicateContracts.Type.HasQueryTarget, arguments, (module, context, _) =>
            {
                var validated = TriggerAuthoringRuntimeExporter.Build(module, context);
                Assert.That(validated.Success, Is.False);
                Assert.That(validated.Diagnostics.Single(item => item.Code == code).Path, Does.EndWith(path));
                Assert.That(validated.Diagnostics.Any(item => item.Code == "TRG2026"), Is.False);

                var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                AssertConditionDiagnostic(prevalidated, "TRG2026", field);
            });
        }

        [TestCase(null, 0, 0, false, null)]
        [TestCase(null, 1, 1, true, null)]
        [TestCase(null, 0, 2, true, null)]
        [TestCase(null, 0, -1, true, null)]
        [TestCase(null, -1, 0, false, null)]
        [TestCase(0, 0, 1, true, null)]
        [TestCase(1, 1, 0, false, null)]
        [TestCase(2, 2, 1, true, null)]
        [TestCase(3, 3, 2, true, null)]
        [TestCase(4, 3, 1, true, null)]
        [TestCase(4, 1, 0, false, "TRG2021")]
        public void HasBuff_PreservesEditorFieldsAliasPriorityAndPredicateSlots(int? firstBuffPath, int firstModePath,
            int mode, bool owner, string diagnosticCode)
        {
            const int buffId = 30020012;
            var checkStack = firstModePath > 0;
            var arguments = new List<TriggerArgumentData>();
            var buff = new List<TriggerArgumentData>();
            var options = new List<TriggerArgumentData>();
            var target = new List<TriggerArgumentData>();
            if ((firstBuffPath ?? 0) == 0) arguments.Add(ConditionInteger("buff_id", buffId));
            if (firstBuffPath is <= 2)
            {
                if (firstBuffPath <= 1) buff.Add(ConditionInteger("id", buffId + 1));
                buff.Add(ConditionInteger("buff_id", buffId + 2));
            }
            if (firstBuffPath is <= 3) options.Add(ConditionInteger("id", buffId + 3));
            if (firstBuffPath.HasValue) options.Add(ConditionInteger("buff_id", buffId + 4));

            if (firstModePath >= 0)
            {
                if (firstModePath == 0) arguments.Add(Mode("target_mode", 0));
                if (firstModePath <= 1) options.Add(Mode("target_mode", 1));
                if (firstModePath <= 2) target.Add(Mode("mode", 2));
                target.Add(Mode("target_mode", 3));
                options.Add(ConditionBoolean("check_stack", true));
                if (!checkStack) arguments.Add(ConditionBoolean("check_stack", false));
            }
            if (target.Count != 0) arguments.Insert(0, ConditionObject("target", target));
            if (options.Count != 0) arguments.Insert(0, ConditionObject("options", options));
            if (buff.Count != 0) arguments.Insert(0, ConditionObject("buff", buff));

            VerifyConditionExport(CombatPredicateContracts.Type.HasBuff, arguments, (module, context, descriptor) =>
            {
                Assert.That(descriptor.Parameters.Select(field => (field.Name, field.Type, field.Required)), Is.EqualTo(new[]
                {
                    ("buff_id", TriggerValueType.Integer, true), ("check_stack", TriggerValueType.Boolean, false),
                    ("target_mode", TriggerValueType.Integer, false), ("options", TriggerValueType.Object, false),
                    ("target", TriggerValueType.Object, false),
                }));
                Assert.That(descriptor.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.BuffSemanticId));
                Assert.That(descriptor.Parameters[3].Fields.Select(field => field.Name), Is.EqualTo(new[] { "check_stack", "target_mode" }));
                Assert.That(descriptor.Parameters[4].Fields.Select(field => field.Name), Is.EqualTo(new[] { "mode", "target_mode" }));
                foreach (var field in new[] { descriptor.Parameters[2], descriptor.Parameters[3].Fields[1],
                             descriptor.Parameters[4].Fields[0], descriptor.Parameters[4].Fields[1] })
                {
                    Assert.That(field.AllowedSources, Is.EqualTo(TriggerValueSourceMask.Constant));
                    Assert.That(field.Options.Select(option => (option.Value, option.DisplayName)), Is.EqualTo(new[]
                    {
                        ((long)CombatPredicateTargetMode.Target, "目标"), ((long)CombatPredicateTargetMode.Source, "来源"),
                    }));
                }
                Assert.That(descriptor.Parameters.Take(2).Select(field => field.AllowedSources), Is.All.EqualTo(TriggerValueSourceMask.All));
                Assert.That(descriptor.Parameters[3].Fields[0].AllowedSources, Is.EqualTo(TriggerValueSourceMask.All));

                var compile = !firstBuffPath.HasValue
                    ? TriggerAuthoringRuntimeExporter.Build(module, context)
                    : TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                if (diagnosticCode != null)
                {
                    AssertConditionDiagnostic(compile, diagnosticCode, "target_mode");
                    return;
                }
                Assert.That(compile.Success, Is.True, compile.BuildMessage());
                var predicate = compile.Database.Triggers.Single().Predicate.Nodes.Single();
                Assert.That((predicate.Kind, predicate.FunctionArity), Is.EqualTo(("Function", 2)));
                Assert.That(predicate.FunctionId, Is.EqualTo(StableStringId.Get(owner
                    ? CombatPredicateContracts.Function.HasBuffOwner : CombatPredicateContracts.Function.HasBuff)));
                AssertRegisteredPredicateFunction(predicate.FunctionId);
                Assert.That((predicate.Left.Kind, predicate.Left.ConstValue), Is.EqualTo(("Const", (double)(buffId + (firstBuffPath ?? 0)))));
                Assert.That((predicate.Right.Kind, predicate.Right.ConstValue), Is.EqualTo(("Const", checkStack ? 1d : 0d)));
            });

            TriggerArgumentData Mode(string name, int path) => path == firstModePath
                ? diagnosticCode == null ? ConditionInteger(name, mode) : ConditionPayload(name, TriggerValueType.Integer)
                : ConditionInteger(name, mode == 0 ? 1 : 0);
        }

        [TestCase(null, "target_mode")]
        [TestCase("options", "target_mode")]
        [TestCase("target", "mode")]
        [TestCase("target", "target_mode")]
        public void HasBuff_RejectsDynamicSelectorInEveryVisibleLayout(string objectName, string memberName)
        {
            var field = ConditionPayload(memberName, TriggerValueType.Integer);
            VerifyConditionExport(CombatPredicateContracts.Type.HasBuff, new List<TriggerArgumentData>
            {
                ConditionInteger("buff_id", 30020012),
                objectName == null ? field : ConditionObject(objectName, new List<TriggerArgumentData> { field }),
            }, (module, context, _) =>
            {
                var validated = TriggerAuthoringRuntimeExporter.Build(module, context);
                var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(validated.Success, Is.False);
                var diagnostic = validated.Diagnostics.Single(item => item.Code == "TRG2021");
                Assert.That(diagnostic.Path, Does.EndWith(objectName == null
                    ? ".arguments.target_mode" : ".arguments." + objectName + ".fields[0].value"));
                AssertConditionDiagnostic(prevalidated, "TRG2021", "target_mode");
                Assert.That(diagnostic.Message, Is.EqualTo(prevalidated.Diagnostics.Single(item => item.Code == "TRG2021").Message));
            });
        }

        [Test]
        public void HasBuff_EditorRejectsInvalidShadowedFieldWithoutChangingCompilerAliasPriority()
        {
            VerifyConditionExport(CombatPredicateContracts.Type.HasBuff, new List<TriggerArgumentData>
            {
                ConditionInteger("buff_id", 30020012), ConditionInteger("target_mode", 0),
                ConditionObject("target", new List<TriggerArgumentData> { ConditionPayload("mode", TriggerValueType.Integer) }),
            }, (module, context, _) =>
            {
                var validated = TriggerAuthoringRuntimeExporter.Build(module, context);
                Assert.That(validated.Success, Is.False);
                Assert.That(validated.Diagnostics.Single(item => item.Code == "TRG2021").Path, Does.EndWith(".arguments.target.fields[0].value"));
                var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(prevalidated.Success, Is.True, prevalidated.BuildMessage());
                Assert.That(prevalidated.Database.Triggers.Single().Predicate.Nodes.Single().FunctionId,
                    Is.EqualTo(StableStringId.Get(CombatPredicateContracts.Function.HasBuff)));
            });
        }

        [TestCase(0d, CombatPredicateContracts.Function.HasBuff)]
        [TestCase(0.5d, CombatPredicateContracts.Function.HasBuffOwner)]
        [TestCase(-0.5d, CombatPredicateContracts.Function.HasBuffOwner)]
        public void HasBuff_PrevalidatedNumericSelectorPreservesFallback(double mode, string functionKey)
        {
            VerifyConditionExport(CombatPredicateContracts.Type.HasBuff, new List<TriggerArgumentData>
            {
                ConditionInteger("buff_id", 30020012), ConditionNumber("target_mode", mode),
            }, (module, context, _) =>
            {
                var compile = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(compile.Success, Is.True, compile.BuildMessage());
                var predicate = compile.Database.Triggers.Single().Predicate.Nodes.Single();
                Assert.That(predicate.FunctionId, Is.EqualTo(StableStringId.Get(functionKey)));
                Assert.That((predicate.Left.ConstValue, predicate.Right.ConstValue), Is.EqualTo((30020012d, 0d)));
            });
        }

        [Test]
        public void HasBuff_ExportsPayloadBuffIdWithNestedOptions()
        {
            VerifyConditionExport(CombatPredicateContracts.Type.HasBuff, new List<TriggerArgumentData>
            {
                new() { Name = "buff_id", Value = new TriggerValueRefData
                    { Source = TriggerValueSource.Payload, Type = TriggerValueType.Integer, Path = "buff_id" } },
                ConditionObject("options", new List<TriggerArgumentData> { ConditionBoolean("check_stack", true) }),
                ConditionObject("target", new List<TriggerArgumentData> { ConditionInteger("mode", 1) }),
            }, (module, context, _) =>
            {
                var compile = TriggerAuthoringRuntimeExporter.Build(module, context);
                Assert.That(compile.Success, Is.True, compile.BuildMessage());
                var predicate = compile.Database.Triggers.Single().Predicate.Nodes.Single();
                Assert.That(predicate.FunctionId, Is.EqualTo(StableStringId.Get(CombatPredicateContracts.Function.HasBuffOwner)));
                Assert.That(predicate.Left.Kind, Is.EqualTo("PayloadField"));
                Assert.That(predicate.Right.ConstValue, Is.EqualTo(1d));
                var database = new TriggerPlanJsonDatabase();
                Assert.DoesNotThrow(() => database.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(compile.Database), "composite-condition"));
            });
        }

        [Test]
        public void HasBuff_RejectsNonConstantObjectContainerDuringExport()
        {
            var target = ConditionObject("target", new List<TriggerArgumentData> { ConditionInteger("mode", 1) });
            target.Value.Source = TriggerValueSource.Payload;
            target.Value.Path = "target";
            VerifyConditionExport(CombatPredicateContracts.Type.HasBuff, new List<TriggerArgumentData>
            {
                ConditionInteger("buff_id", 11), target,
            }, (module, context, _) =>
            {
                var compile = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                AssertConditionDiagnostic(compile, "TRG2080", "target.source");
            });
        }

        [Test]
        public void HasBuff_ReportsSlotErrorBeforeSelectorError()
        {
            VerifyConditionExport(CombatPredicateContracts.Type.HasBuff, new List<TriggerArgumentData>
            {
                ConditionPayload("target_mode", TriggerValueType.Integer),
            }, (module, context, _) =>
            {
                var compile = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                AssertConditionDiagnostic(compile, "TRG2090", "buff_id");
                AssertConditionDiagnostic(compile, "TRG2021", "target_mode");
                Assert.That(compile.Diagnostics.Where(item => item.Code == "TRG2090" || item.Code == "TRG2021")
                    .Select(item => item.Code), Is.EqualTo(new[] { "TRG2090", "TRG2021" }));
            });
        }

        [TestCase(35.5, null, "LessThan")]
        [TestCase(0d, 0, "LessThan")]
        [TestCase(125d, 1, "GreaterThan")]
        public void HealthPercent_ExportsPayloadComparisonWithScaledMaximum(double threshold, int? compareType, string compareOp)
        {
            var arguments = new List<TriggerArgumentData> { ConditionNumber("threshold", threshold) };
            if (compareType.HasValue) arguments.Add(ConditionInteger("compare_type", compareType.Value));
            VerifyConditionExport(CombatPredicateContracts.Type.HealthPercent, arguments, (module, context, descriptor) =>
            {
                Assert.That(descriptor.Parameters.Select(field => (field.Name, field.Type, field.Required)), Is.EqualTo(new[]
                {
                    ("threshold", TriggerValueType.Number, true), ("compare_type", TriggerValueType.Integer, false),
                }));
                Assert.That(descriptor.Parameters[1].Options.Select(option => (option.Value, option.DisplayName)), Is.EqualTo(new[]
                {
                    ((long)HealthPercentCompareType.LessThan, "小于"), ((long)HealthPercentCompareType.GreaterThan, "大于"),
                }));
                Assert.That(descriptor.Parameters.Select(field => field.AllowedSources), Is.All.EqualTo(TriggerValueSourceMask.Constant));
                var compile = TriggerAuthoringRuntimeExporter.Build(module, context);
                Assert.That(compile.Success, Is.True, compile.BuildMessage());
                var predicate = compile.Database.Triggers.Single().Predicate.Nodes.Single();
                Assert.That((predicate.Kind, predicate.CompareOp), Is.EqualTo(("CompareNumeric", compareOp)));
                Assert.That((predicate.Left.Kind, predicate.Left.FieldId, predicate.Left.HasScale),
                    Is.EqualTo(("PayloadField", StableStringId.Get("payload:target_hp"), false)));
                Assert.That((predicate.Right.Kind, predicate.Right.FieldId, predicate.Right.HasScale),
                    Is.EqualTo(("PayloadField", StableStringId.Get("payload:target_max_hp"), true)));
                Assert.That(predicate.Right.Scale, Is.EqualTo(threshold / 100d));
            });
        }

        [TestCase("threshold", false, "TRG2022")]
        [TestCase("threshold", true, "TRG2022")]
        [TestCase("compare_type", true, "TRG2023")]
        [TestCase("compare_type", false, "TRG2024")]
        public void HealthPercent_PreservesConstantDiagnostics(string field, bool usePayload, string diagnosticCode)
        {
            var arguments = new List<TriggerArgumentData>();
            if (field == "compare_type")
            {
                arguments.Add(ConditionInteger("threshold", 35));
                arguments.Add(usePayload ? ConditionPayload(field, TriggerValueType.Integer) : ConditionInteger(field, 2));
            }
            else if (usePayload)
            {
                arguments.Add(ConditionPayload(field, TriggerValueType.Number));
            }
            VerifyConditionExport(CombatPredicateContracts.Type.HealthPercent, arguments, (module, context, descriptor) =>
            {
                var compile = TriggerAuthoringRuntimeExporter.Build(module, context);
                Assert.That(compile.Success, Is.False);
                if (usePayload) AssertConditionDiagnostic(compile, diagnosticCode, field);
                var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                AssertConditionDiagnostic(prevalidated, diagnosticCode, field);
            });
        }

        [TestCase(0, 1, null)]
        [TestCase(0, 1, 1)]
        [TestCase(1, 5, null)]
        [TestCase(1, 5, 7)]
        public void PayloadActorType_ExportsParticipantFunctionAndFixedTypeSlots(int participant, int mainType, int? subType)
        {
            var arguments = new List<TriggerArgumentData>();
            if (subType.HasValue) arguments.Add(ConditionInteger("unit_sub_type", subType.Value));
            arguments.Add(ConditionInteger("main_type", mainType));
            arguments.Add(ConditionInteger("participant", participant));
            VerifyConditionExport("payload_actor_type", arguments, (module, context, descriptor) =>
            {
                Assert.That(descriptor.Parameters.Select(field => (field.Name, field.Type, field.Required)), Is.EqualTo(new[]
                {
                    ("participant", TriggerValueType.Integer, true), ("main_type", TriggerValueType.Integer, true),
                    ("unit_sub_type", TriggerValueType.Integer, false),
                }));
                Assert.That(descriptor.Parameters[0].Options.Select(option => (option.Value, option.DisplayName)), Is.EqualTo(new[]
                {
                    ((long)CombatPredicateTargetMode.Target, "目标"), ((long)CombatPredicateTargetMode.Source, "来源"),
                }));
                Assert.That(descriptor.Parameters.Select(field => field.AllowedSources), Is.All.EqualTo(TriggerValueSourceMask.Constant));
                var compile = TriggerAuthoringRuntimeExporter.Build(module, context);
                Assert.That(compile.Success, Is.True, compile.BuildMessage());
                var predicate = compile.Database.Triggers.Single().Predicate.Nodes.Single();
                Assert.That(predicate.Kind, Is.EqualTo("Function"));
                Assert.That(predicate.FunctionArity, Is.EqualTo(2));
                Assert.That(predicate.FunctionId, Is.EqualTo(StableStringId.Get(participant == 0
                    ? CombatPredicateContracts.Function.PayloadActorType
                    : CombatPredicateContracts.Function.PayloadSourceActorType)));
                AssertRegisteredPredicateFunction(predicate.FunctionId);
                Assert.That((predicate.Left.Kind, predicate.Left.ConstValue), Is.EqualTo(("Const", (double)mainType)));
                Assert.That((predicate.Right.Kind, predicate.Right.ConstValue), Is.EqualTo(("Const", (double)(subType ?? 0))));
            });
        }

        [Test]
        public void PayloadActorType_AcceptsAllNonZeroSharedClassificationValues()
        {
            foreach (var mainType in Enum.GetValues(typeof(EntityMainType)).Cast<EntityMainType>()
                         .Where(value => value != EntityMainType.None))
            {
                VerifyConditionExport("payload_actor_type", new List<TriggerArgumentData>
                {
                    ConditionInteger("participant", 0),
                    ConditionInteger("main_type", (int)mainType),
                    ConditionInteger("unit_sub_type", (int)UnitSubType.Hero),
                }, (module, context, _) =>
                {
                    var compile = TriggerAuthoringRuntimeExporter.Build(module, context);
                    Assert.That(compile.Success, Is.True, compile.BuildMessage());
                });
            }

            foreach (var unitSubType in Enum.GetValues(typeof(UnitSubType)).Cast<UnitSubType>()
                         .Where(value => value != UnitSubType.None))
            {
                VerifyConditionExport("payload_actor_type", new List<TriggerArgumentData>
                {
                    ConditionInteger("participant", 0),
                    ConditionInteger("main_type", (int)EntityMainType.Unit),
                    ConditionInteger("unit_sub_type", (int)unitSubType),
                }, (module, context, _) =>
                {
                    var compile = TriggerAuthoringRuntimeExporter.Build(module, context);
                    Assert.That(compile.Success, Is.True, compile.BuildMessage());
                });
            }
        }

        [TestCase("participant", null, false)]
        [TestCase("participant", 2d, false)]
        [TestCase("participant", -1d, false)]
        [TestCase("participant", 0.5d, false)]
        [TestCase("main_type", null, false)]
        [TestCase("main_type", 0d, false)]
        [TestCase("main_type", 6d, false)]
        [TestCase("main_type", 1.5d, false)]
        [TestCase("unit_sub_type", 0d, false)]
        [TestCase("unit_sub_type", 8d, false)]
        [TestCase("unit_sub_type", 1.5d, false)]
        [TestCase("participant", null, true)]
        [TestCase("main_type", null, true)]
        [TestCase("unit_sub_type", null, true)]
        public void PayloadActorType_ReportsGroupDiagnosticForInvalidClassification(string field, double? invalidValue, bool usePayload)
        {
            var arguments = new List<TriggerArgumentData>
            {
                ConditionInteger("participant", 0), ConditionInteger("main_type", 1), ConditionInteger("unit_sub_type", 1),
            };
            arguments.RemoveAll(argument => argument.Name == field);
            if (usePayload)
                arguments.Add(ConditionPayload(field, TriggerValueType.Integer));
            else if (invalidValue.HasValue)
                arguments.Add(Math.Truncate(invalidValue.Value) == invalidValue.Value
                    ? ConditionInteger(field, (int)invalidValue.Value)
                    : ConditionNumber(field, invalidValue.Value));

            VerifyConditionExport("payload_actor_type", arguments, (module, context, _) =>
            {
                var compile = TriggerAuthoringRuntimeExporter.Build(module, context);
                Assert.That(compile.Success, Is.False);
                if (usePayload)
                    Assert.That(compile.Diagnostics.Single(item => item.Code == "TRG2027").Path, Does.EndWith(".arguments"));
                var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(prevalidated.Success, Is.False);
                var diagnostics = prevalidated.Diagnostics.Where(item => item.Code == "TRG2027").ToArray();
                Assert.That(diagnostics.Length, Is.EqualTo(1), prevalidated.BuildMessage());
                Assert.That(diagnostics[0].Path, Does.EndWith(".arguments"));
            });
        }

        [TestCase("health_percent", "TRG2024", ".arguments.compare_type")]
        [TestCase("payload_actor_type", "TRG2027", ".arguments")]
        [TestCase("source_target_tag_rules", "TRG2024", ".arguments")]
        public void ConditionValueConstraints_AreValidatedBeforeExportAndInTemplates(string type, string code, string pathSuffix)
        {
            var arguments = type switch
            {
                "health_percent" => new List<TriggerArgumentData> { ConditionNumber("threshold", 35), ConditionInteger("compare_type", 2) },
                "payload_actor_type" => new List<TriggerArgumentData> { ConditionInteger("participant", 0), ConditionInteger("main_type", 6) },
                _ => new List<TriggerArgumentData>(),
            };
            VerifyConditionExport(type, arguments, (module, context, _) =>
            {
                var normal = TriggerAuthoringValidator.Validate(module, context).Single(item => item.Code == code);
                var template = TriggerAuthoringTemplateValidator.Validate(new TriggerAuthoringTemplateData
                {
                    TemplateId = "test.condition.constraints",
                    Definition = TriggerAuthoringTemplateDefinition.CloneDefinition(module.Triggers.Single()),
                }, context).Single(item => item.Code == code);
                var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(prevalidated.Success, Is.False);
                var compiled = prevalidated.Diagnostics.Single(item => item.Code == code);
                Assert.That(normal.Path, Does.EndWith(pathSuffix));
                Assert.That(compiled.Path, Is.EqualTo(normal.Path));
                Assert.That(template.Path, Does.StartWith("template.definition").And.EndWith(pathSuffix));
                Assert.That(normal.Severity, Is.EqualTo(TriggerAuthoringDiagnosticSeverity.Error));
                Assert.That(template.Message, Is.EqualTo(normal.Message));
                Assert.That(compiled.Message, Is.EqualTo(normal.Message));
            });
        }

        [Test]
        public void PayloadActorType_MultipleDynamicFieldsReportOneGroupDiagnostic()
        {
            VerifyConditionExport(CombatPredicateContracts.Type.PayloadActorType, new List<TriggerArgumentData>
            {
                ConditionPayload("participant", TriggerValueType.Integer),
                ConditionPayload("main_type", TriggerValueType.Integer),
                ConditionPayload("unit_sub_type", TriggerValueType.Integer),
            }, (module, context, _) =>
            {
                var validated = TriggerAuthoringRuntimeExporter.Build(module, context);
                var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(validated.Success, Is.False);
                Assert.That(prevalidated.Success, Is.False);
                var normal = validated.Diagnostics.Single(item => item.Code == "TRG2027");
                var compiled = prevalidated.Diagnostics.Single(item => item.Code == "TRG2027");
                Assert.That(normal.Path, Does.EndWith(".arguments"));
                Assert.That(normal.Message, Is.EqualTo(compiled.Message));
                Assert.That(normal.Path, Is.EqualTo(compiled.Path));
            });
        }

        [TestCase(0d, CombatPredicateContracts.Function.PayloadActorType)]
        [TestCase(1d, CombatPredicateContracts.Function.PayloadSourceActorType)]
        [TestCase(0.5d, null)]
        public void PayloadActorType_PrevalidatedNumericSelectorRequiresExactMapping(double participant, string functionKey)
        {
            VerifyConditionExport(CombatPredicateContracts.Type.PayloadActorType, new List<TriggerArgumentData>
            {
                ConditionNumber("participant", participant), ConditionInteger("main_type", (int)EntityMainType.Unit),
            }, (module, context, _) =>
            {
                var compile = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                if (functionKey == null)
                {
                    Assert.That(compile.Success, Is.False);
                    Assert.That(compile.Diagnostics.Single(item => item.Code == "TRG2027").Path, Does.EndWith(".arguments"));
                    return;
                }
                Assert.That(compile.Success, Is.True, compile.BuildMessage());
                var predicate = compile.Database.Triggers.Single().Predicate.Nodes.Single();
                Assert.That(predicate.FunctionId, Is.EqualTo(StableStringId.Get(functionKey)));
                Assert.That((predicate.Left.ConstValue, predicate.Right.ConstValue), Is.EqualTo(((double)EntityMainType.Unit, 0d)));
            });
        }

        [Test]
        public void PayloadActorType_RejectsInvalidGroupBeforeCompilingMissingSlots()
        {
            VerifyConditionExport(CombatPredicateContracts.Type.PayloadActorType, new List<TriggerArgumentData>
            {
                ConditionInteger("participant", 2),
            }, (module, context, _) =>
            {
                var compile = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(compile.Success, Is.False);
                Assert.That(compile.Diagnostics.Count(item => item.Code == "TRG2027"), Is.EqualTo(1), compile.BuildMessage());
                Assert.That(compile.Diagnostics.Any(item => item.Code == "TRG2090"), Is.False, compile.BuildMessage());
            });
        }

        private static void VerifyConditionExport(string type, List<TriggerArgumentData> arguments,
            Action<TriggerAuthoringModuleData, TriggerAuthoringValidationContext, TriggerTypeDescriptor> verify)
        {
            var project = LoadProject();
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(project);
                module.Module.ModuleId = "condition_argument_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                drawer.AddGlobalCallableDraft();
                var draft = module.Module.Triggers.Single();
                var original = project.Modules.SelectMany(asset => asset.Module.Triggers).Single(rule => rule.Id == 30040201);
                draft.Actions = UnityEngine.JsonUtility.FromJson<TriggerNodeData>(UnityEngine.JsonUtility.ToJson(original.Actions));
                draft.Condition = new TriggerNodeData
                {
                    Kind = TriggerNodeKind.Condition, Type = type, NodeId = TriggerAuthoringNodeIdentity.Create(), Arguments = arguments,
                };
                var context = TriggerAuthoringValidationContext.Create(module);
                Assert.That(context.Types.TryGet(TriggerNodeKind.Condition, type, out var descriptor), Is.True);
                verify(module.Module, context, descriptor);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(module);
            }
        }

        private static void AssertConditionDiagnostic(TriggerAuthoringRuntimeCompileResult compile, string code, string field)
        {
            Assert.That(compile.Success, Is.False);
            Assert.That(compile.Diagnostics.Any(item => item.Code == code &&
                item.Path.EndsWith(".arguments." + field, StringComparison.Ordinal)), Is.True, compile.BuildMessage());
        }

        private static TriggerArgumentData ConditionInteger(string name, int value) => new()
        {
            Name = name, Value = new TriggerValueRefData { Type = TriggerValueType.Integer, IntegerValue = value },
        };

        private static TriggerArgumentData ConditionNumber(string name, double value) => new()
        {
            Name = name, Value = new TriggerValueRefData { Type = TriggerValueType.Number, NumberValue = value },
        };

        private static TriggerArgumentData ConditionBoolean(string name, bool value) => new()
        {
            Name = name, Value = new TriggerValueRefData { Type = TriggerValueType.Boolean, BooleanValue = value },
        };

        private static TriggerArgumentData ConditionObject(string name, List<TriggerArgumentData> fields) => new()
        {
            Name = name, Value = new TriggerValueRefData { Type = TriggerValueType.Object, Fields = fields },
        };

        private static TriggerArgumentData ConditionPayload(string name, TriggerValueType type) => new()
        {
            Name = name, Value = new TriggerValueRefData { Source = TriggerValueSource.Payload, Type = type, Path = "target_hp" },
        };

        [Test]
        public void GeneratedGameplayVariableSchema_ProvidesTheMobaExtensionParameters()
        {
            var types = new TriggerTypeDescriptorCatalog();
            new MobaTriggerAuthoringExtension().Register(new TriggerAuthoringExtensionContext(LoadProject(), types, null, null, null));
            var name = TriggeringConstants.Actions.AddGameplayVar;
            Assert.That(types.TryGet(TriggerNodeKind.Action, name, out var descriptor), Is.True);
            Assert.That(descriptor.Parameters.Select(parameter => (parameter.Name, parameter.Type, parameter.Required)), Is.EqualTo(new[]
            {
                ("key_id", TriggerValueType.Integer, true),
                ("delta", TriggerValueType.Number, false),
            }));

            var modules = MobaGeneratedPlanActionManifest.CreateDescriptors();
            RegisterActions(new[] { modules.Single(module => module.ActionName == name) });
            Assert.That(ActionSchemaRegistry.TryGet(TriggeringConstants.GetActionId(name), out var schema), Is.True);
            Assert.That(schema.TryValidateArgs(Array.Empty<KeyValuePair<string, ActionArgValue>>(), out _), Is.False);
            var valid = new KeyValuePair<string, ActionArgValue>("key_id", ActionArgValue.OfConst(1, "key_id"));
            Assert.That(schema.TryValidateArgs(new[] { valid }, out var error), Is.True, error);
            var invalid = new KeyValuePair<string, ActionArgValue>("key_id", ActionArgValue.OfConst(0, "key_id"));
            Assert.That(schema.TryValidateArgs(new[] { invalid }, out _), Is.False);
            var aliasArgs = new Dictionary<string, ActionArgValue> { ["id"] = ActionArgValue.OfConst(1, "id") };
            Assert.That(schema.TryValidateArgs(aliasArgs.ToArray(), out error), Is.True, error);
            var parsed = AddGameplayVarSchema.Instance.ParseArgs(aliasArgs, default);
            Assert.That(parsed.KeyId, Is.EqualTo(1));
            Assert.That(parsed.Delta, Is.Zero);
        }

        [Test]
        public void GeneratedGameplayVariableDescriptor_ValidatesAndExportsCallableAction()
        {
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(LoadProject());
                module.Module.ModuleId = "schema_action_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                drawer.AddGlobalCallableDraft();
                var name = TriggeringConstants.Actions.AddGameplayVar;
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = name, NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;

                var missing = TriggerAuthoringRuntimeExporter.Build(module.Module, TriggerAuthoringValidationContext.Create(module));
                Assert.That(missing.Success, Is.False);
                Assert.That(missing.Diagnostics.Any(item => item.Code == "TRG1212" && item.Message.Contains("key_id")), Is.True, missing.BuildMessage());

                node.Arguments.Add(new TriggerArgumentData
                {
                    Name = "key_id",
                    Value = new TriggerValueRefData { Source = TriggerValueSource.Constant, Type = TriggerValueType.Integer, IntegerValue = 1 },
                });
                var valid = TriggerAuthoringRuntimeExporter.Build(module.Module, TriggerAuthoringValidationContext.Create(module));
                Assert.That(valid.Success, Is.True, valid.BuildMessage());
                var action = valid.Database.Triggers.Single().Actions.Single();
                Assert.That(action.ActionId, Is.EqualTo(TriggeringConstants.GetActionId(name).Value));
                Assert.That(action.Args.Keys, Is.EquivalentTo(new[] { "key_id" }));
                Assert.That(action.Args["key_id"].ConstValue, Is.EqualTo(1d));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(module);
            }
        }

        [Test]
        public void GameplayEndGame_ExportsBooleanAuthoringAsExistingNumericArguments()
        {
            const string flagName = "win_team_from_event";
            var project = LoadProject();
            var module = project.Modules.Single(asset => asset.Module.ModuleId == "gameplay.moba.rules");
            var context = TriggerAuthoringValidationContext.Create(module);
            Assert.That(context.Types.TryGet(TriggerNodeKind.Action, TriggeringConstants.Actions.EndGame, out var descriptor), Is.True);
            var parameter = descriptor.Parameters.Single(field => field.Name == flagName);
            Assert.That(parameter.Type, Is.EqualTo(TriggerValueType.Boolean));
            Assert.That(parameter.Required, Is.False);

            var compiled = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
            Assert.That(compiled.Success, Is.True, compiled.BuildMessage());
            var database = new TriggerPlanJsonDatabase();
            database.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(compiled.Database), module.Module.ModuleId);
            foreach (var (triggerId, eventWinner) in new[] { (900001, false), (900004, true), (900006, true) })
            {
                var rule = module.Module.Triggers.Single(trigger => trigger.Id == triggerId);
                var authored = rule.Actions.Arguments.SingleOrDefault(argument => argument.Name == flagName);
                if (eventWinner)
                {
                    Assert.That(authored.Value.Type, Is.EqualTo(TriggerValueType.Boolean), $"rule {triggerId}");
                    Assert.That(authored.Value.BooleanValue, Is.True, $"rule {triggerId}");
                }
                else
                {
                    Assert.That(authored, Is.Null, $"rule {triggerId}");
                }

                Assert.That(database.TryGetPlanByTriggerId(triggerId, out var plan), Is.True, $"rule {triggerId}");
                var args = plan.Actions.Single(action => action.Id.Equals(TriggeringConstants.EndGameId)).Args
                    .ToDictionary(argument => argument.Key, argument => argument.Value);
                Assert.That(args.ContainsKey(flagName), Is.EqualTo(eventWinner), $"rule {triggerId}");
                if (eventWinner)
                {
                    Assert.That(args[flagName].Kind, Is.EqualTo(ActionArgKind.NumericValue));
                    Assert.That(args[flagName].Ref.ConstValue, Is.EqualTo(1d));
                }
                Assert.That(EndGameSchema.Instance.ParseArgs(args, default).WinTeamFromEvent,
                    Is.EqualTo(eventWinner), $"rule {triggerId}");
            }

            var fixedWinner = EndGameSchema.Instance.ParseArgs(new Dictionary<string, ActionArgValue>
            {
                ["team_id"] = ActionArgValue.OfConst(2d, "team_id"),
                [flagName] = ActionArgValue.OfConst(0d, flagName),
            }, default);
            Assert.That((fixedWinner.WinTeamId, fixedWinner.WinTeamFromEvent), Is.EqualTo((2, false)));
        }

        [Test]
        public void GeneratedMinionStructureDamageAction_PreservesParameterlessProductionExport()
        {
            const string name = "damage_structure_from_minion";
            const int ruleId = 900005;
            var project = LoadProject();
            var types = TriggerTypeDescriptorCatalog.CreateForProject(project);
            Assert.That(types.TryGet(TriggerNodeKind.Action, name, out var descriptor), Is.True);
            Assert.That((descriptor.DisplayName, descriptor.Category), Is.EqualTo(("Damage structure from minion", "Action/Gameplay")));
            Assert.That(descriptor.Parameters, Is.Empty);

            var draft = ReadProductionSource("moba-gameplay.trigger.json", ruleId);
            var database = BuildProductionDraft(project, draft);
            Assert.That(database.TryGetRecordByTriggerId(ruleId, out var record), Is.True);
            Assert.That(record.Scope, Is.EqualTo(TriggerPlanScope.Global));
            Assert.That(record.EventName, Is.EqualTo(MobaMinionEvents.BaseDamage));
            Assert.That(record.EventId, Is.EqualTo(MobaMinionEvents.Bound.BaseDamage.Id));
            Assert.That(TriggerEventDescriptorCatalog.FromProject(project).TryResolve(record.EventName, out var triggerEvent), Is.True);
            Assert.That(triggerEvent.PayloadType, Is.EqualTo(typeof(MobaMinionBaseDamageEvent).FullName));
            Assert.That(database.TryGetPlanByTriggerId(ruleId, out var plan), Is.True);
            var action = plan.Actions.Single();
            Assert.That(action.Id, Is.EqualTo(TriggeringConstants.GetActionId(name)));
            Assert.That(action.Arity, Is.Zero);
            Assert.That(action.Args, Is.Null);
        }

        [Test]
        public void GeneratedEmptyArgumentPolicy_RejectsExtraRuntimeKeysInAllAuthoringPaths()
        {
            var asset = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                asset.SetProject(LoadProject());
                asset.Module.ModuleId = "action_empty_arguments";
                using var drawer = new TriggerAuthoringModuleDrawer(asset);
                drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "damage_structure_from_minion", NodeId = TriggerAuthoringNodeIdentity.Create() };
                asset.Module.Triggers.Single().Actions = node;
                var context = TriggerAuthoringValidationContext.Create(asset);
                Assert.That(TriggerAuthoringRuntimeExporter.Build(asset.Module, context).Success, Is.True);
                node.Arguments.Add(ConditionNumber("unused", 0));
                const string message = "damage_structure_from_minion does not accept arguments";
                var ordinary = TriggerAuthoringValidator.Validate(asset.Module, context);
                var template = TriggerAuthoringTemplateValidator.Validate(new TriggerAuthoringTemplateData
                {
                    TemplateId = "test.action.empty",
                    Definition = TriggerAuthoringTemplateDefinition.CloneDefinition(asset.Module.Triggers.Single()),
                }, context);
                var build = TriggerAuthoringRuntimeExporter.Build(asset.Module, context);
                var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(asset.Module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(build.Success, Is.False);
                Assert.That(prevalidated.Success, Is.False);
                foreach (var diagnostics in new[] { ordinary, template, build.Diagnostics, prevalidated.Diagnostics })
                    Assert.That(diagnostics.Single(item => item.Code == "TRG1215").Message, Is.EqualTo(message));
                node.Type = "remove_projectile";
                Assert.That(TriggerAuthoringValidator.Validate(asset.Module, context).Any(item => item.Code == "TRG1215"), Is.False);
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [Test]
        public void GeneratedPlayPresentation_PreservesAuthoringShapeAndProductionExport()
        {
            var project = LoadProject();
            var types = TriggerTypeDescriptorCatalog.CreateForProject(project);
            Assert.That(types.TryGet(TriggerNodeKind.Action, TriggeringConstants.Actions.PlayPresentation, out var descriptor), Is.True);
            Assert.That((descriptor.DisplayName, descriptor.Category), Is.EqualTo(("播放表现", "Action/Presentation")));
            Assert.That(descriptor.Parameters.Select(field => (field.Name, field.Type, field.Required)), Is.EqualTo(new[]
            {
                ("template_id", TriggerValueType.Integer, true), ("target_mode", TriggerValueType.Integer, false),
                ("duration_ms", TriggerValueType.Integer, false), ("stop", TriggerValueType.Boolean, false),
                ("x", TriggerValueType.Number, false), ("y", TriggerValueType.Number, false),
                ("z", TriggerValueType.Number, false), ("scale", TriggerValueType.Number, false), ("radius", TriggerValueType.Number, false),
            }));
            Assert.That(descriptor.Parameters.Select(field => (field.AllowedSources, field.Access, field.Options.Count)),
                Is.All.EqualTo((TriggerValueSourceMask.All, TriggerParameterAccess.Read, 0)));

            foreach (var (fileName, ruleId, templateId, targetMode) in new[]
            {
                ("moba-buffs.trigger.json", 30040021, 90034021, PresentationTargetMode.Target),
                ("moba-skills.trigger.json", 30020404, 90032028, PresentationTargetMode.ProjectileLaunchPose),
            })
            {
                var database = BuildProductionDraft(project, ReadProductionSource(fileName, ruleId));
                Assert.That(database.TryGetPlanByTriggerId(ruleId, out var plan), Is.True);
                var action = plan.Actions.Single();
                Assert.That(action.Id, Is.EqualTo(TriggeringConstants.PlayPresentationId));
                Assert.That(action.Args.Keys, Is.EquivalentTo(new[] { "template_id", "target_mode" }));
                var args = PlayPresentationSchema.Instance.ParseArgs(action.Args.ToDictionary(pair => pair.Key, pair => pair.Value), default);
                Assert.That((args.TemplateId, args.TargetMode, args.Scale, args.Stop),
                    Is.EqualTo((templateId, (int)targetMode, 1f, false)));
            }
        }

        [Test]
        public void GeneratedTargetActions_PreserveSharedAuthoringFieldsAndOutputBinding()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "add_buff", out var reference), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "query_target_collection", out var query), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "remove_skill_param_modifiers", out var remove), Is.True);
            var expected = reference.Parameters.SkipWhile(field => field.Name != "target").Select(DescribeParameter).ToArray();
            Assert.That(expected, Is.Not.Empty);
            Assert.That(query.Parameters.Skip(1).Select(DescribeParameter), Is.EqualTo(expected));
            Assert.That(remove.Parameters.Skip(1).Select(DescribeParameter), Is.EqualTo(expected));
            var output = query.Parameters[0];
            Assert.That((output.Name, output.Type, output.Required, output.Access, output.AllowedSources), Is.EqualTo(("result", TriggerValueType.Integer, true,
                TriggerParameterAccess.Output, TriggerValueSourceMask.Context | TriggerValueSourceMask.LocalBlackboard | TriggerValueSourceMask.GlobalBlackboard)));
            Assert.That((remove.Parameters[0].Name, remove.Parameters[0].Type, remove.Parameters[0].Required), Is.EqualTo(("source_id", TriggerValueType.Integer, true)));
        }

        /// <summary>
        /// 比较复合描述的字段、来源、引用及选项，防止组展开丢失编辑器契约。
        /// </summary>
        private static string DescribeParameter(TriggerParameterDescriptor field) => DescribeParameter(field, false);

        private static string DescribeParameter(TriggerParameterDescriptor field, bool ignorePayloadSemantic)
        {
            var semantic = ignorePayloadSemantic && field.SemanticId == TriggerAuthoringSemanticIds.PayloadFieldId ? string.Empty : field.SemanticId;
            return $"{field.Name}:{field.Type}:{field.Required}:{field.Access}:{field.AllowedSources}:{field.RequiredGroup}:{semantic}:{field.SemanticPolicy}" +
                $"[{string.Join(",", field.Options.Select(option => $"{option.Value}:{option.DisplayName}"))}]" +
                $"({string.Join(",", field.Fields.Select(child => DescribeParameter(child, ignorePayloadSemantic)))})";
        }

        [Test]
        public void GeneratedTargetActions_PreserveRuntimeAliasesAndValidation()
        {
            var query = QueryTargetCollectionSchema.Instance;
            var remove = RemoveSkillParamModifiersSchema.Instance;
            var args = new Dictionary<string, ActionArgValue>();
            Assert.That(query.TryValidateArgs(args.ToArray(), out _), Is.False);
            Assert.That(remove.TryValidateArgs(args.ToArray(), out _), Is.False);
            args["result"] = ActionArgValue.OfConst(3, "result");
            Assert.That(query.TryValidateArgs(args.ToArray(), out _), Is.False);
            Assert.That(query.ParseArgs(args, default).ResultTarget, Is.EqualTo(default(BlackboardWriteTarget)));
            args.Clear();
            var target = new BlackboardWriteTarget(1, 2, BlackboardKeyType.Int, "local");
            args["collection"] = ActionArgValue.OfBlackboardTarget(in target, "collection");
            args["targetactorid"] = ActionArgValue.OfConst(42, "targetactorid");
            args["source"] = ActionArgValue.OfString("not numeric", "source");
            Assert.That(query.TryValidateArgs(args.ToArray(), out var error), Is.True, error);
            Assert.That(query.ParseArgs(args, default).ResultTarget, Is.EqualTo(target));
            Assert.That(query.ParseArgs(args, default).TargetRequest.TargetActorId, Is.EqualTo(42));
            Assert.That(remove.TryValidateArgs(args.ToArray(), out error), Is.True, error);
            Assert.That(remove.ParseArgs(args, default).SourceId, Is.Zero);
            args["source"] = ActionArgValue.OfConst(7, "source");
            var parsed = remove.ParseArgs(args, default);
            Assert.That(parsed.SourceId, Is.EqualTo(7));
            Assert.That(parsed.TargetRequest.TargetActorId, Is.EqualTo(42));
        }

        [Test]
        public void GeneratedBuffActions_PreserveListReferencesAndGroupOrder()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "add_buff", out var add), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "source_buff", out var source), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "remove_buff", out var remove), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "shoot_projectile", out var projectile), Is.True);
            Assert.That(add.Parameters.Take(3).Select(field => field.Name), Is.EqualTo(new[] { "buff_ids", "duration_ms", "duration_skill_level_parameter" }));
            Assert.That(add.Parameters[0].Type, Is.EqualTo(TriggerValueType.IntegerList));
            Assert.That(add.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.BuffSemanticId));
            Assert.That(add.Parameters[0].Required, Is.True);
            Assert.That(source.Parameters.Take(5).Select(field => field.Name), Is.EqualTo(new[] { "buff_id", "claim", "result", "eligible_result", "magnitude_result" }));
            Assert.That(source.Parameters[0].Required, Is.True);
            Assert.That(source.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.BuffSemanticId));
            var targets = remove.Parameters.SkipWhile(field => field.Name != "target").Select(DescribeParameter).ToArray();
            Assert.That(add.Parameters.Skip(3).Select(field => DescribeParameter(field, true)), Is.EqualTo(targets));
            Assert.That(source.Parameters.Skip(5).Select(DescribeParameter), Is.EqualTo(projectile.Parameters.SkipWhile(field => field.Name != "magnitude_terms").Select(DescribeParameter)));
        }

        [Test]
        public void GeneratedObjectActions_PreserveIdentityReferencesAndCaptureFields()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "remove_area", out var area), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "remove_summon", out var summon), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "shoot_projectile", out var projectile), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "remove_buff", out var reference), Is.True);
            Assert.That(area.Parameters.Take(4).Select(field => field.Name), Is.EqualTo(new[] { "area_id", "template_id", "owner_actor_id", "remove_all" }));
            Assert.That(area.Parameters.Where(field => field.RequiredGroup == "area_identity").Select(field => field.Name), Is.EqualTo(new[] { "area_id", "template_id", "owner_actor_id" }));
            Assert.That(area.Parameters[0].SemanticId, Is.Empty);
            Assert.That(area.Parameters[1].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.AreaSemanticId));
            Assert.That(area.Parameters[1].Required, Is.False);
            Assert.That(area.Parameters[1].SemanticPolicy, Is.EqualTo(TriggerParameterSemanticPolicy.ValidateConstant));
            Assert.That(summon.Parameters.Take(5).Select(field => field.Name), Is.EqualTo(new[] { "summon_id", "summon_actor_id", "root_owner_actor_id", "remove_all", "reason" }));
            Assert.That(summon.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.SummonSemanticId));
            Assert.That(summon.Parameters[4].Options, Is.Empty);
            Assert.That(projectile.Parameters.Take(7).Select(field => field.Name), Is.EqualTo(new[] { "launcher_id", "projectile_id", "continuous_process_id", "track_target", "use_aim_distance", "result", "result_count" }));
            Assert.That(projectile.Parameters[0].Required, Is.True);
            Assert.That(projectile.Parameters[1].Required, Is.True);
            Assert.That(projectile.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.ProjectileLauncherSemanticId));
            Assert.That(projectile.Parameters[1].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.ProjectileSemanticId));
            Assert.That(projectile.Parameters.Single(field => field.Name == "magnitude_capture").Access, Is.EqualTo(TriggerParameterAccess.Output));
            var targets = reference.Parameters.SkipWhile(field => field.Name != "target").Select(DescribeParameter).ToArray();
            Assert.That(area.Parameters.Skip(4).Select(DescribeParameter), Is.EqualTo(targets));
            Assert.That(summon.Parameters.Skip(5).Select(DescribeParameter), Is.EqualTo(targets));
            Assert.That(projectile.Parameters.SkipWhile(field => field.Name != "target").Select(DescribeParameter), Is.EqualTo(targets));
        }

        [Test]
        public void GeneratedResourceAndRemovalActions_PreserveAuthoringShape()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "modify_resource", out var modify), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "consume_resource", out var consume), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "convert_resource_to_heal", out var convert), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "remove_buff", out var remove), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "remove_shield", out var shield), Is.True);
            Assert.That(modify.Parameters.Take(4).Select(field => field.Name), Is.EqualTo(new[] { "amount", "resource_type", "min", "max" }));
            Assert.That(consume.Parameters.Select(field => field.Name), Is.EqualTo(new[] { "amount", "resource_type" }));
            Assert.That(convert.Parameters.Take(7).Select(field => field.Name), Is.EqualTo(new[] { "amount", "resource_type", "heal_ratio", "out_of_combat_seconds", "heal_type", "reason_kind", "reason_param" }));
            Assert.That(remove.Parameters.Take(5).Select(field => field.Name), Is.EqualTo(new[] { "buff_id", "source_actor_id", "remove_all", "tag_id", "reason" }));
            Assert.That(shield.Parameters.Take(4).Select(field => field.Name), Is.EqualTo(new[] { "shield_id", "instance_id", "source_actor_id", "remove_all" }));
            Assert.That(modify.Parameters[0].Required, Is.True);
            Assert.That(convert.Parameters[0].Required, Is.True);
            Assert.That(consume.Parameters[0].Required, Is.False);
            var resource = DescribeParameter(modify.Parameters[1]);
            Assert.That(DescribeParameter(consume.Parameters[1]), Is.EqualTo(resource));
            Assert.That(DescribeParameter(convert.Parameters[1]), Is.EqualTo(resource));
            Assert.That(remove.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.BuffSemanticId));
            Assert.That(remove.Parameters[3].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.ActiveGameplayTagSemanticId));
            Assert.That(remove.Parameters[4].Options, Is.Empty);
            Assert.That(shield.Parameters.Where(field => field.RequiredGroup == "shield_identity").Select(field => field.Name), Is.EqualTo(new[] { "shield_id", "instance_id" }));
            var target = remove.Parameters.Skip(5).Select(DescribeParameter).ToArray();
            Assert.That(modify.Parameters.Skip(4).Select(field => DescribeParameter(field, true)), Is.EqualTo(target));
            Assert.That(convert.Parameters.Skip(7).Select(field => DescribeParameter(field, true)), Is.EqualTo(target));
            Assert.That(shield.Parameters.Skip(4).Select(DescribeParameter), Is.EqualTo(target));
        }

        [Test]
        public void GeneratedAlternativeAndOutputActions_PreserveAuthoringShape()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "adjust_damage_number", out var adjust), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "sample_skill_parameter", out var sample), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "try_consume_resource", out var payment), Is.True);
            Assert.That(adjust.Parameters.Take(11).Select(field => field.Name), Is.EqualTo(new[] { "value", "repeat_target_decay_factor", "target_missing_hp_ratio_coefficient", "number_slot", "op", "source_id", "reason_kind", "reason_param", "require_skill_runtime", "skip_first_hit", "target_hit_count_key_base" }));
            Assert.That(adjust.Parameters.Where(field => field.RequiredGroup == "damage_modifier").Select(field => field.Name), Is.EqualTo(new[] { "value", "repeat_target_decay_factor", "target_missing_hp_ratio_coefficient", "magnitude_terms", "magnitude_value", "magnitude_parameter" }));
            Assert.That(adjust.Parameters.Single(field => field.Name == "number_slot").Options, Is.Empty);
            Assert.That(adjust.Parameters.Single(field => field.Name == "op").Options, Is.Empty);
            Assert.That(sample.Parameters.Select(field => field.Name), Is.EqualTo(new[] { "skill_id", "parameter", "result" }));
            Assert.That(payment.Parameters.Select(field => field.Name), Is.EqualTo(new[] { "amount", "resource_type", "death_cast_skill_id", "result" }));
            Assert.That(sample.Parameters[0].Required, Is.True);
            Assert.That(sample.Parameters[1].Required, Is.True);
            Assert.That(payment.Parameters[0].Required, Is.True);
            Assert.That(payment.Parameters[1].Required, Is.False);
            Assert.That(payment.Parameters[1].Options.Select(option => (option.Value, option.DisplayName)), Is.EqualTo(new[] { (0L, "无"), (1L, "生命值"), (2L, "法力"), (3L, "怒气"), (4L, "能量"), (5L, "弹药"), (6L, "连击点") }));
            foreach (var output in new[] { sample.Parameters[2], payment.Parameters[3] })
                Assert.That((output.Required, output.Access, output.AllowedSources), Is.EqualTo((false, TriggerParameterAccess.Output, TriggerValueSourceMask.Context | TriggerValueSourceMask.LocalBlackboard | TriggerValueSourceMask.GlobalBlackboard)));
            Assert.That(sample.Parameters[2].Type, Is.EqualTo(TriggerValueType.Number));
            Assert.That(payment.Parameters[3].Type, Is.EqualTo(TriggerValueType.Integer));
        }

        [Test]
        public void GeneratedCounterActions_PreserveAuthoringShapeAndExportProductionRules()
        {
            var project = LoadProject();
            var types = TriggerTypeDescriptorCatalog.CreateForProject(project);
            Assert.That(types.TryGet(TriggerNodeKind.Action, TriggeringConstants.Actions.AdjustDamageFromGameplayCounter, out var adjust), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, TriggeringConstants.Actions.ConsumeGameplayCounter, out var consume), Is.True);
            Assert.That((adjust.DisplayName, adjust.Category), Is.EqualTo(("Set attack critical", "Action/Gameplay")));
            Assert.That((consume.DisplayName, consume.Category), Is.EqualTo(("Consume gameplay counter", "Action/Gameplay")));
            Assert.That(adjust.Parameters.Select(field => field.Name), Is.EqualTo(new[]
                { "key_id", "scope_payload_field_id", "threshold", "value", "source_id", "reason_kind", "reason_param", "number_slot", "op" }));
            Assert.That(consume.Parameters.Select(field => field.Name), Is.EqualTo(new[]
                { "key_id", "scope_payload_field_id", "threshold", "reset_value", "reason_kind", "reason_param", "trigger_id", "per_skill_cast" }));
            foreach (var descriptor in new[] { adjust, consume })
            {
                Assert.That(descriptor.Parameters.Where(field => field.Required).Select(field => field.Name),
                    Is.EqualTo(new[] { "key_id", "scope_payload_field_id", "threshold" }));
                Assert.That(descriptor.Parameters.Where(field => field.Name is "reason_kind" or "number_slot" or "op")
                    .Select(field => (field.Type, !field.Options.Any())), Is.All.EqualTo((TriggerValueType.Integer, true)));
            }

            var draft = ReadProductionSource("moba-passives.trigger.json", 30010002, 30030004, 30030006);
            var asset = project.Modules.Single(candidate => candidate.Module.ModuleId == draft.ModuleId);
            var build = TriggerAuthoringRuntimeExporter.Build(draft, TriggerAuthoringValidationContext.Create(asset));
            Assert.That(build.Success, Is.True, build.BuildMessage());
        }

        [Test]
        public void GeneratedStartAuxiliarySkill_PreservesSkillReferenceAndProductionExport()
        {
            var project = LoadProject();
            var name = TriggeringConstants.Actions.StartAuxiliarySkill;
            var types = TriggerTypeDescriptorCatalog.CreateForProject(project);
            Assert.That(types.TryGet(TriggerNodeKind.Action, name, out var start), Is.True);
            Assert.That((start.DisplayName, start.Category), Is.EqualTo(("启动辅助技能", "Action/Skill")));
            var parameter = start.Parameters.Single();
            Assert.That((parameter.Name, parameter.Type, parameter.Required), Is.EqualTo(("skill_id", TriggerValueType.Integer, true)));
            Assert.That(parameter.SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.SkillSemanticId));
            Assert.That(parameter.AllowedSources, Is.EqualTo(TriggerValueSourceMask.All));

            var draft = ReadProductionSource("moba-passives.trigger.json", 30010006);
            var asset = project.Modules.Single(candidate => candidate.Module.ModuleId == draft.ModuleId);
            var result = TriggerAuthoringRuntimeExporter.Build(draft, TriggerAuthoringValidationContext.Create(asset));
            Assert.That(result.Success, Is.True, result.BuildMessage());
            var action = result.Database.Triggers.Single().Actions.Single();
            Assert.That(action.ActionId, Is.EqualTo(TriggeringConstants.GetActionId(name).Value));
            Assert.That(action.Args.Keys, Is.EquivalentTo(new[] { "skill_id" }));
            Assert.That(action.Args["skill_id"].ConstValue, Is.EqualTo(30010605d));
        }

        [Test]
        public void GeneratedSkillParamModifier_PreservesAuthoringShape()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "add_skill_param_modifier", out var modifier), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "add_buff", out var reference), Is.True);
            Assert.That((modifier.DisplayName, modifier.Category), Is.EqualTo(("添加技能参数修饰", "Action/Skill")));
            Assert.That(modifier.Parameters.Take(5).Select(field => (field.Name, field.Type, field.Required)),
                Is.EqualTo(new[] { ("parameter_id", TriggerValueType.Integer, true), ("operation", TriggerValueType.Integer, false),
                    ("value", TriggerValueType.Number, true), ("source_id", TriggerValueType.Integer, true), ("priority", TriggerValueType.Integer, false) }));
            Assert.That(modifier.Parameters.Take(5).Select(field => field.AllowedSources), Is.All.EqualTo(TriggerValueSourceMask.All));
            Assert.That(modifier.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.ModifierParameterSemanticId));
            Assert.That(modifier.Parameters[1].Options.Select(option => (option.Value, option.DisplayName)),
                Is.EqualTo(new[] { (0L, "加法"), (1L, "乘法"), (2L, "覆盖"), (3L, "百分比加成") }));
            Assert.That(modifier.Parameters.Skip(5).Select(DescribeParameter),
                Is.EqualTo(reference.Parameters.SkipWhile(field => field.Name != "target").Select(DescribeParameter)));
        }

        [Test]
        public void GeneratedProjectileRemovalAndCancelSkill_PreserveAuthoringShape()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "remove_projectile", out var remove), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "cancel_skill", out var cancel), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "remove_buff", out var reference), Is.True);
            Assert.That((remove.DisplayName, remove.Category), Is.EqualTo(("移除投射物", "Action/Projectile")));
            Assert.That(remove.Parameters, Is.Empty);
            Assert.That((cancel.DisplayName, cancel.Category), Is.EqualTo(("取消技能", "Action/Skill")));
            Assert.That(cancel.Parameters.Take(4).Select(field => (field.Name, field.Type, field.Required)),
                Is.EqualTo(new[] { ("mode", TriggerValueType.Integer, false), ("skill_id", TriggerValueType.Integer, false),
                    ("skill_slot", TriggerValueType.Integer, false), ("remove_all", TriggerValueType.Boolean, false) }));
            Assert.That(cancel.Parameters[0].AllowedSources, Is.EqualTo(TriggerValueSourceMask.All));
            Assert.That(cancel.Parameters[0].Options.Select(option => (option.Value, option.DisplayName)),
                Is.EqualTo(new[] { (0L, "自动"), (1L, "全部"), (2L, "技能槽位"), (3L, "技能 ID") }));
            Assert.That(cancel.Parameters[1].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.SkillSemanticId));
            Assert.That(cancel.Parameters.Skip(4).Select(DescribeParameter),
                Is.EqualTo(reference.Parameters.SkipWhile(field => field.Name != "target").Select(DescribeParameter)));
        }

        [Test]
        public void GeneratedCooldownActions_PreserveAuthoringFieldsAndIdentityGroup()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "start_cooldown", out var start), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "reset_cooldown", out var reset), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "add_buff", out var reference), Is.True);
            Assert.That(start.Parameters.Select(field => (field.Name, field.Required)),
                Is.EqualTo(new[] { ("skill_id", false), ("skill_slot", false), ("cooldown_ms", true) }));
            Assert.That(start.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.SkillSemanticId));
            Assert.That(reset.Parameters.Take(4).Select(field => field.Name),
                Is.EqualTo(new[] { "skill_id", "skill_slot", "reduction_ms", "reduction_ratio" }));
            Assert.That(reset.Parameters.Take(2).Select(field => (field.RequiredGroup, field.Required)),
                Is.EqualTo(new[] { ("skill_identity", false), ("skill_identity", false) }));
            Assert.That(reset.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.SkillSemanticId));
            Assert.That((reset.Parameters[3].Type, reset.Parameters[3].AllowedSources), Is.EqualTo((TriggerValueType.Number, TriggerValueSourceMask.Constant)));
            Assert.That(reset.Parameters.Skip(4).Select(DescribeParameter),
                Is.EqualTo(reference.Parameters.SkipWhile(field => field.Name != "target").Select(DescribeParameter)));
        }

        [Test]
        public void GeneratedConstantPolicies_AlignSourcesWithoutRestrictingDynamicFields()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            foreach (var item in new (string Action, string[] ConstantFields, string DynamicField)[]
            {
                ("reset_cooldown", new[] { "reduction_ratio" }, "reduction_ms"),
                ("spawn_summon", new[] { "birth_attributes", "duration_skill_level_parameter" }, "duration_ms"),
                ("add_buff", new[] { "duration_ms", "duration_skill_level_parameter" }, "buff_ids"),
                ("spawn_area", new[] { "replace_event_area" }, "initial_width"),
                ("give_damage", new[] { "damage_scale", "damage_value_skill_level_parameter", "target_missing_hp_ratio_coefficient",
                    "target_missing_hp_bonus_min", "damage_min", "projectile_impact_kill_bonus" }, "damage_value_ref")
            })
            {
                Assert.That(types.TryGet(TriggerNodeKind.Action, item.Action, out var descriptor), Is.True);
                foreach (var field in item.ConstantFields)
                    Assert.That(descriptor.Parameters.Single(parameter => parameter.Name == field).AllowedSources, Is.EqualTo(TriggerValueSourceMask.Constant), item.Action + "." + field);
                Assert.That(descriptor.Parameters.Single(parameter => parameter.Name == item.DynamicField).AllowedSources, Is.EqualTo(TriggerValueSourceMask.All));
            }
        }

        [Test]
        public void GeneratedConstantPolicies_RejectDynamicSourceAndExportConstant()
        {
            var project = LoadProject();
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(project);
                module.Module.ModuleId = "constant_policy_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                var id = drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "give_damage", NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;
                node.Arguments.Add(ConditionNumber("damage_value", 5));
                var scale = ConditionNumber("damage_scale", 2);
                node.Arguments.Add(scale);
                scale.Value.Source = TriggerValueSource.Expression;
                scale.Value.Expression = "2";
                var rejected = TriggerAuthoringRuntimeExporter.Build(module.Module, TriggerAuthoringValidationContext.Create(module));
                Assert.That(rejected.Success, Is.False);
                Assert.That(rejected.Diagnostics.Any(item => item.Code == "TRG1302"), Is.True, rejected.BuildMessage());
                scale.Value.Source = TriggerValueSource.Constant;
                var build = TriggerAuthoringRuntimeExporter.Build(module.Module, TriggerAuthoringValidationContext.Create(module));
                Assert.That(build.Success, Is.True, build.BuildMessage());
                var database = new TriggerPlanJsonDatabase();
                database.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(build.Database), module.Module.ModuleId);
                Assert.That(database.TryGetPlanByTriggerId(id, out var plan), Is.True);
                var arguments = plan.Actions.Single().Args.ToDictionary(pair => pair.Key, pair => pair.Value);
                Assert.That(GiveDamageSchema.Instance.TryValidateArgs(arguments.ToArray(), out var error), Is.True, error);
                Assert.That(GiveDamageSchema.Instance.ParseArgs(arguments, default).DamageScale, Is.EqualTo(2f));
                arguments["DAMAGESCALE"] = ActionArgValue.OfString("invalid", "DAMAGESCALE");
                Assert.That(GiveDamageSchema.Instance.TryValidateArgs(arguments.ToArray(), out error), Is.False);
                Assert.That(error, Is.EqualTo("damage_scale must be a constant number"));
                arguments.Remove("DAMAGESCALE");
                arguments["DAMAGE_SCALE_0"] = ActionArgValue.OfString("invalid", "DAMAGE_SCALE_0");
                Assert.That(GiveDamageSchema.Instance.TryValidateArgs(arguments.ToArray(), out error), Is.True, error);
                arguments["damagevalueskilllevelparameter"] = ActionArgValue.OfString(" ", "damagevalueskilllevelparameter");
                Assert.That(GiveDamageSchema.Instance.TryValidateArgs(arguments.ToArray(), out error), Is.False);
                Assert.That(error, Is.EqualTo("damage_value_skill_level_parameter must be a non-empty string"));
            }
            finally { UnityEngine.Object.DestroyImmediate(module); }
        }

        [Test]
        public void GeneratedPresenceRules_ShareExportedArgumentsAndRuntimeIntegrityValidation()
        {
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(LoadProject());
                module.Module.ModuleId = "presence_rule_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                var id = drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "give_damage", NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;
                node.Arguments.Add(ConditionNumber("damage_value", 5));
                node.Arguments.Add(ConditionNumber("target_missing_hp_damage_scale_coefficient", 0));
                var context = TriggerAuthoringValidationContext.Create(module);
                const string relationError = "missing HP damage scale requires both coefficient and max bonus";
                var diagnostics = TriggerAuthoringValidator.Validate(module.Module, context);
                Assert.That(diagnostics.Single(item => item.Code == "TRG1215").Message, Is.EqualTo(relationError));
                var rejected = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                Assert.That(rejected.Success, Is.False);
                Assert.That(rejected.Diagnostics.Single(item => item.Code == "TRG1215").Message, Is.EqualTo(relationError));
                rejected = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module.Module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(rejected.Success, Is.False);
                Assert.That(rejected.Diagnostics.Single(item => item.Code == "TRG1215").Message, Is.EqualTo(relationError));
                node.Arguments.Add(ConditionNumber("target_missing_hp_damage_scale_max_bonus", 0));
                var build = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                Assert.That(build.Success, Is.True, build.BuildMessage());
                var database = new TriggerPlanJsonDatabase();
                database.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(build.Database), module.Module.ModuleId);
                ActionSchemaRegistry.Register<GiveDamageArgs, IWorldResolver>(GiveDamageSchema.Instance);
                var report = new MobaRuntimeValidationReport();
                var events = MobaEventSubscriptionRegistry.CreateGeneratedOnly();
                var payloads = new AbilityKit.Triggering.Payload.PayloadAccessorRegistry();
                MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, events, payloads, report);
                const string invalid = "moba.trigger.plan.action_args_invalid";
                Assert.That(report.Entries.Any(entry => entry.Code == invalid), Is.False);
                Assert.That(database.TryGetPlanByTriggerId(id, out var plan), Is.True);
                var args = plan.Actions.Single().Args.ToDictionary(pair => pair.Key, pair => pair.Value);
                Assert.That(GiveDamageSchema.Instance.ParseArgs(args, default).TargetMissingHpDamageScaleCoefficient, Is.Zero);
                args.Remove("target_missing_hp_damage_scale_max_bonus");
                var action = ActionCallPlan.WithArgs(TriggeringConstants.GetActionId("give_damage"), args);
                var brokenPlan = new TriggerPlan<object>(0, 0, id, actions: new[] { action });
                var brokenDatabase = new TriggerPlanJsonDatabase();
                brokenDatabase.AddRecord(new TriggerPlanJsonDatabase.Record(id, "", 0, TriggerPlanScope.OwnerBound, in brokenPlan));
                report = new MobaRuntimeValidationReport();
                MobaTriggerPlanIntegrityValidator.ValidateDatabase(brokenDatabase, events, payloads, report);
                Assert.That(report.Entries.Single(entry => entry.Code == invalid).Message,
                    Does.Contain(relationError));
            }
            finally { UnityEngine.Object.DestroyImmediate(module); }
        }

        [Test]
        public void GeneratedPresenceRules_ReportDependenciesAndCustomFieldsWithoutEvaluatingValues()
        {
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(LoadProject());
                module.Module.ModuleId = "presence_rules_dependencies";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "give_damage", NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;
                node.Arguments.Add(ConditionNumber("damage_value", 5));
                node.Arguments.Add(new TriggerArgumentData
                {
                    Name = "damage_value_ref_skill_level_parameter",
                    Value = new TriggerValueRefData { Type = TriggerValueType.String, Source = TriggerValueSource.Constant, StringValue = "scale" }
                });
                var context = TriggerAuthoringValidationContext.Create(module);
                Assert.That(TriggerAuthoringValidator.Validate(module.Module, context).Single(item => item.Code == "TRG1215").Message,
                    Is.EqualTo("damage_value_ref_skill_level_parameter requires damage_value_ref"));
                var reference = ConditionNumber("damage_value_ref", 0);
                reference.Value.Source = TriggerValueSource.Expression;
                reference.Value.Expression = "0";
                node.Arguments.Add(reference);
                var build = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                Assert.That(build.Success, Is.True, build.BuildMessage());

                node.Type = "reset_cooldown";
                node.Arguments.Clear();
                node.Arguments.Add(ConditionInteger("skill_slot", 1));
                node.Arguments.Add(ConditionNumber("reduction_ratio", 0));
                var reduction = ConditionInteger("reduction_ms", 0);
                reduction.Value.Source = TriggerValueSource.Expression;
                reduction.Value.Expression = "0";
                node.Arguments.Add(reduction);
                const string conflict = "reduction_ratio and reduction_ms are mutually exclusive";
                Assert.That(TriggerAuthoringValidator.Validate(module.Module, context).Single(item => item.Code == "TRG1215").Message, Is.EqualTo(conflict));
                var rejected = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module.Module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(rejected.Success, Is.False);
                Assert.That(rejected.Diagnostics.Single(item => item.Code == "TRG1215").Message, Is.EqualTo(conflict));
                node.Arguments.Remove(reduction);
                build = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                Assert.That(build.Success, Is.True, build.BuildMessage());
                node.Arguments.RemoveAt(0);
                Assert.That(TriggerAuthoringValidator.Validate(module.Module, context).Single(item => item.Code == "TRG1215").Message,
                    Is.EqualTo("reset_cooldown is missing required parameter 'skill'"));
            }
            finally { UnityEngine.Object.DestroyImmediate(module); }
        }

        [TestCase("add_buff", "duration_ms and duration_skill_level_parameter are mutually exclusive", "add_buff is missing required parameter 'buffIds'")]
        [TestCase("spawn_summon", "summon duration must select a fixed value or skill level parameter", "spawn_summon is missing required parameter 'summon_id'")]
        public void GeneratedDurationPresenceRules_ShareAuthoringAndExportDiagnostics(string actionName, string conflict, string missing)
        {
            var project = LoadProject();
            var references = TriggerAuthoringReferenceCatalog.CreateForProject(project);
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(project);
                module.Module.ModuleId = "presence_rules_duration";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = actionName, NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;
                TriggerArgumentData identity;
                if (actionName == "add_buff")
                {
                    var id = references.GetOptions(MobaTriggerAuthoringSemanticIds.BuffSemanticId, TriggerValueType.IntegerList).First().Value;
                    identity = new TriggerArgumentData { Name = "buff_ids", Value = new TriggerValueRefData
                        { Type = TriggerValueType.IntegerList, IntegerListValue = new List<long> { id } } };
                }
                else
                {
                    var id = references.GetOptions(MobaTriggerAuthoringSemanticIds.SummonSemanticId, TriggerValueType.Integer).First().Value;
                    identity = ConditionInteger("summon_id", checked((int)id));
                }
                node.Arguments.Add(identity);
                var duration = actionName == "add_buff" ? ConditionInteger("duration_ms", 0) : ConditionNumber("duration_ms", 0);
                node.Arguments.Add(duration);
                node.Arguments.Add(new TriggerArgumentData { Name = "duration_skill_level_parameter", Value = new TriggerValueRefData
                    { Type = TriggerValueType.String, Source = TriggerValueSource.Constant, StringValue = "lifetime" } });
                var context = TriggerAuthoringValidationContext.Create(module);
                Assert.That(TriggerAuthoringValidator.Validate(module.Module, context).Single(item => item.Code == "TRG1215").Message, Is.EqualTo(conflict));
                var build = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                Assert.That(build.Success, Is.False);
                Assert.That(build.Diagnostics.Single(item => item.Code == "TRG1215").Message, Is.EqualTo(conflict));
                build = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module.Module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(build.Success, Is.False);
                Assert.That(build.Diagnostics.Single(item => item.Code == "TRG1215").Message, Is.EqualTo(conflict));
                node.Arguments.Remove(duration);
                build = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                Assert.That(build.Success, Is.True, build.BuildMessage());
                node.Arguments.Remove(identity);
                Assert.That(TriggerAuthoringValidator.Validate(module.Module, context).Single(item => item.Code == "TRG1215").Message, Is.EqualTo(missing));
            }
            finally { UnityEngine.Object.DestroyImmediate(module); }
        }

        [TestCase("remove_area", "remove_area requires area_id, template_id, or owner_actor_id.")]
        [TestCase("remove_shield", "remove_shield requires instance_id or shield_id.")]
        [TestCase("adjust_damage_from_gameplay_counter", "adjust_damage_from_gameplay_counter requires key_id, scope_payload_field_id and threshold.")]
        [TestCase("consume_gameplay_counter", "consume_gameplay_counter requires key_id, scope_payload_field_id and threshold.")]
        [TestCase("spawn_area", "spawn_area is missing required parameter 'area_id'")]
        [TestCase("spawn_area_batch", "spawn_area_batch is missing required parameter 'area_id'")]
        [TestCase("spawn_area_pattern", "spawn_area_pattern is missing required parameter 'area_id'")]
        [TestCase("start_auxiliary_skill", "skill_id is required.")]
        public void GeneratedRequiredPresenceRules_BlockAuthoringAndPrevalidatedExport(string actionName, string missing)
        {
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(LoadProject());
                module.Module.ModuleId = "presence_rules_required_groups";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = actionName, NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;
                if (actionName == "adjust_damage_from_gameplay_counter" || actionName == "consume_gameplay_counter")
                {
                    node.Arguments.Add(ConditionInteger("key_id", 1));
                    node.Arguments.Add(ConditionNumber("threshold", 0));
                }
                var context = TriggerAuthoringValidationContext.Create(module);
                Assert.That(TriggerAuthoringValidator.Validate(module.Module, context).Single(item => item.Code == "TRG1215").Message, Is.EqualTo(missing));
                var build = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module.Module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(build.Success, Is.False);
                Assert.That(build.Diagnostics.Single(item => item.Code == "TRG1215").Message, Is.EqualTo(missing));
            }
            finally { UnityEngine.Object.DestroyImmediate(module); }
        }

        [Test]
        public void GeneratedAreaVariants_PreserveSharedLayoutAndRequiredDifferences()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "spawn_area_batch", out var batch), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "spawn_area_pattern", out var pattern), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "remove_buff", out var reference), Is.True);
            var fields = new[]
            {
                "area_id", "position_mode", "radius", "duration_frames", "duration_ms", "stay_interval_frames", "collision_layer_mask",
                "offset_x", "offset_y", "offset_z", "direction_offset", "lateral_offset", "shape_kind", "width", "length", "initial_radius",
                "radius_growth_per_frame", "anchor_at_origin", "area_group_key", "claim_targets_within_group", "claim_unit_sub_type_mask",
                "pattern_kind", "pattern_count", "pattern_apothem", "pattern_start_angle_deg", "pattern_angle_step_deg", "pattern_edge_width",
                "pattern_edge_length", "result", "result_count"
            };
            Assert.That(batch.Parameters.Take(fields.Length).Select(field => field.Name), Is.EqualTo(fields));
            Assert.That(batch.Parameters.Skip(fields.Length).Select(DescribeParameter),
                Is.EqualTo(reference.Parameters.SkipWhile(field => field.Name != "target").Select(DescribeParameter)));
            Assert.That(pattern.Parameters.Select(field => field.Name), Is.EqualTo(batch.Parameters.Select(field => field.Name)));
            Assert.That(batch.Parameters.Take(fields.Length).Where(field => field.Required).Select(field => field.Name),
                Is.EqualTo(new[] { "area_id", "pattern_count", "pattern_apothem", "pattern_edge_width" }));
            Assert.That(pattern.Parameters.Take(fields.Length).Where(field => field.Required).Select(field => field.Name),
                Is.EqualTo(new[] { "area_id", "pattern_kind", "pattern_count", "pattern_apothem" }));
            Assert.That(pattern.Parameters.Where(field => field.Name != "pattern_kind" && field.Name != "pattern_edge_width").Select(DescribeParameter),
                Is.EqualTo(batch.Parameters.Where(field => field.Name != "pattern_kind" && field.Name != "pattern_edge_width").Select(DescribeParameter)));
            Assert.That(batch.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.AreaSemanticId));
            Assert.That(pattern.Parameters.Single(field => field.Name == "pattern_kind").Type, Is.EqualTo(TriggerValueType.Integer));
            Assert.That(pattern.Parameters.Single(field => field.Name == "pattern_edge_width").Type, Is.EqualTo(TriggerValueType.Number));
            foreach (var output in batch.Parameters.Concat(pattern.Parameters).Where(field => field.Name == "result" || field.Name == "result_count"))
                Assert.That(output.Access, Is.EqualTo(TriggerParameterAccess.Output));
        }

        [Test]
        public void GeneratedSpawnActions_PreserveAuthoringLayoutReferencesAndSources()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "spawn_summon", out var summon), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "spawn_area", out var area), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "remove_buff", out var reference), Is.True);
            Assert.That(summon.Parameters.Select(field => field.Name), Is.EqualTo(new[]
            {
                "summon_id", "duration_skill_level_parameter", "birth_attributes", "position_mode", "rotation_mode",
                "interval_ms", "duration_ms", "total_count", "query_template_id", "target_mode", "result", "result_count"
            }));
            var areaFields = new[]
            {
                "area_id", "replace_event_area", "forward_yaw_deg", "capture_cast_frame", "position_mode", "radius", "duration_frames", "duration_ms",
                "stay_interval_frames", "collision_layer_mask", "offset_x", "offset_y", "offset_z", "direction_offset", "lateral_offset",
                "shape_kind", "half_angle_deg", "width", "length", "initial_width", "initial_length", "rectangle_growth_frames",
                "rotation_yaw_deg", "rotation_frames", "initial_radius", "radius_growth_per_frame", "anchor_at_origin", "area_group_key",
                "claim_targets_within_group", "claim_unit_sub_type_mask", "result", "result_count"
            };
            Assert.That(area.Parameters.Take(areaFields.Length).Select(field => field.Name), Is.EqualTo(areaFields));
            Assert.That(area.Parameters.Skip(areaFields.Length).Select(DescribeParameter),
                Is.EqualTo(reference.Parameters.SkipWhile(field => field.Name != "target").Select(DescribeParameter)));
            Assert.That(area.Parameters.Select(field => field.Name), Does.Not.Contain("inner_radius"));
            Assert.That(area.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.AreaSemanticId));
            Assert.That(summon.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.SummonSemanticId));
            Assert.That(summon.Parameters.Single(field => field.Name == "query_template_id").SemanticId, Is.EqualTo(MobaTriggerAuthoringSemanticIds.SearchQuerySemanticId));
            var replace = area.Parameters.Single(field => field.Name == "replace_event_area");
            Assert.That((replace.Type, replace.AllowedSources), Is.EqualTo((TriggerValueType.Boolean, TriggerValueSourceMask.Constant)));
            foreach (var output in area.Parameters.Concat(summon.Parameters).Where(field => field.Name == "result" || field.Name == "result_count"))
                Assert.That(output.Access, Is.EqualTo(TriggerParameterAccess.Output));
        }

        [Test]
        public void GeneratedDamageAction_PreservesAuthoringShape()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "give_damage", out var damage), Is.True);
            Assert.That(damage.Parameters.Take(22).Select(field => field.Name), Is.EqualTo(new[] { "damage_value", "source_attack_ratio", "damage_value_skill_level_parameter",
                "damage_value_ref", "damage_value_ref_skill_level_parameter", "target_missing_hp_ratio_coefficient", "target_max_hp_ratio_coefficient",
                "target_max_hp_ratio_skill_level_parameter", "target_missing_hp_ratio_skill_level_parameter", "target_missing_hp_bonus_min", "target_missing_hp_bonus_max",
                "target_missing_hp_damage_scale_coefficient", "target_missing_hp_damage_scale_max_bonus", "projectile_impact_kill_bonus", "damage_scale", "damage_scale_skill_level_parameter",
                "damage_min", "damage_max", "damage_type", "reason_kind", "reason_param", "attribute_source" }));
            Assert.That(damage.Parameters[22].Name, Is.EqualTo("magnitude_terms"));
            Assert.That(damage.Parameters.Where(field => field.RequiredGroup == "damage_amount").Select(field => field.Name),
                Is.EqualTo(new[] { "damage_value", "source_attack_ratio", "damage_value_skill_level_parameter", "magnitude_terms", "magnitude_value", "magnitude_parameter" }));
            var reference = damage.Parameters.Single(field => field.Name == "damage_value_ref");
            Assert.That((reference.Type, reference.Required, reference.AllowedSources, reference.Access), Is.EqualTo((TriggerValueType.Number, false, TriggerValueSourceMask.All, TriggerParameterAccess.Read)));
            Assert.That(damage.Parameters.Single(field => field.Name == "attribute_source").Options.Select(option => (option.Value, option.DisplayName)),
                Is.EqualTo(new[] { (0L, "归属实体"), (1L, "触发器所有者") }));
            Assert.That(damage.Parameters.Select(field => field.Name), Does.Not.Contain("max_target_hits"));
            Assert.That(damage.Parameters.Select(field => field.Name), Does.Not.Contain("target_hit_count_key_base"));
        }

        [Test]
        public void GeneratedMagnitudeActions_PreserveAuthoringGroupsOptionsAndOrder()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "give_damage", out var damage), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "heal", out var heal), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "add_shield", out var shield), Is.True);
            Assert.That(heal.Parameters.Take(4).Select(field => field.Name), Is.EqualTo(new[] { "amount", "heal_type", "reason_kind", "reason_param" }));
            Assert.That(shield.Parameters.Take(12).Select(field => field.Name), Is.EqualTo(new[] { "shield_id", "shield_value", "absorb_ratio", "retaliation_skill_level_parameter",
                "retaliation_magic_ratio", "priority", "damage_type_mask", "duration_frames", "duration_ms", "stacking_policy", "consume_policy", "result" }));
            Assert.That(shield.Parameters[12].Name, Is.EqualTo("result_count"));
            var common = damage.Parameters.SkipWhile(field => field.Name != "magnitude_terms").Select(DescribeParameter).ToArray();
            Assert.That(heal.Parameters.Skip(4).Select(DescribeParameter), Is.EqualTo(common.Select(value => value.Replace("damage_amount", "heal_amount"))));
            Assert.That(shield.Parameters.Skip(13).Select(DescribeParameter), Is.EqualTo(common.Select(value => value.Replace("damage_amount", "shield_amount"))));
            Assert.That(heal.Parameters.Where(field => field.RequiredGroup == "heal_amount").Select(field => field.Name),
                Is.EqualTo(new[] { "amount", "magnitude_terms", "magnitude_value", "magnitude_parameter" }));
            Assert.That(shield.Parameters.Where(field => field.RequiredGroup == "shield_amount").Select(field => field.Name),
                Is.EqualTo(new[] { "shield_value", "magnitude_terms", "magnitude_value", "magnitude_parameter" }));
            Assert.That(heal.Parameters.Single(field => field.Name == "heal_type").Options.Select(option => (option.Value, option.DisplayName)),
                Is.EqualTo(new[] { (0L, "无"), (1L, "物理"), (2L, "魔法"), (4L, "真实") }));
            Assert.That(heal.Parameters.Single(field => field.Name == "reason_kind").Options.Select(option => option.Value), Is.EqualTo(new[] { 0L, 1L, 2L, 3L, 4L, 5L }));
            Assert.That(shield.Parameters.Single(field => field.Name == "stacking_policy").Options.Select(option => option.Value), Is.EqualTo(new[] { 0L, 1L, 2L, 3L, 4L }));
            Assert.That(shield.Parameters.Single(field => field.Name == "consume_policy").Options.Select(option => option.Value), Is.EqualTo(new[] { 0L, 1L, 2L, 3L }));
            Assert.That(shield.Parameters.Single(field => field.Name == "result").Access, Is.EqualTo(TriggerParameterAccess.Output));
            Assert.That(shield.Parameters.Select(field => field.Name), Does.Not.Contain("share_policy"));
            Assert.That(shield.Parameters.Select(field => field.Name), Does.Not.Contain("transfer_policy"));
        }

        [Test]
        public void GeneratedMagnitudeActions_PreserveFallbackValidationAndRuntimeDefaults()
        {
            var heal = HealSchema.Instance;
            var shield = AddShieldSchema.Instance;
            var args = new Dictionary<string, ActionArgValue>();
            Assert.That(heal.TryValidateArgs(args.ToArray(), out _), Is.False);
            Assert.That(shield.TryValidateArgs(args.ToArray(), out _), Is.False);
            args["value"] = ActionArgValue.OfConst(17, "value");
            Assert.That(heal.TryValidateArgs(args.ToArray(), out var error), Is.True, error);
            Assert.That(shield.TryValidateArgs(args.ToArray(), out error), Is.True, error);
            Assert.That(heal.ParseArgs(args, default).Amount, Is.EqualTo(17));
            Assert.That(shield.ParseArgs(args, default).AbsorbRatio, Is.EqualTo(1));
            args["magnitude_type"] = ActionArgValue.OfConst(0, "magnitude_type");
            Assert.That(heal.ParseArgs(args, default).Magnitude.BaseSource.Data0, Is.EqualTo(17));
            Assert.That(shield.ParseArgs(args, default).Magnitude.BaseSource.Data0, Is.EqualTo(17));
            args["magnitude_value"] = ActionArgValue.OfConst(23, "magnitude_value");
            Assert.That(heal.TryValidateArgs(args.ToArray(), out error), Is.True, error);
            Assert.That(shield.TryValidateArgs(args.ToArray(), out error), Is.True, error);
            Assert.That(heal.ParseArgs(args, default).Magnitude.BaseSource.Data0, Is.EqualTo(23));
            args.Clear();
            args["magnitude_terms"] = ActionArgValue.OfString("invalid", "magnitude_terms");
            Assert.That(heal.TryValidateArgs(args.ToArray(), out _), Is.False);
            Assert.That(shield.TryValidateArgs(args.ToArray(), out _), Is.False);
            args.Clear();
            args["value"] = ActionArgValue.OfString("not numeric", "value");
            args["stacking_policy"] = ActionArgValue.OfConst(99, "stacking_policy");
            Assert.That(shield.TryValidateArgs(args.ToArray(), out error), Is.True, error);
            Assert.That((int)shield.ParseArgs(args, default).StackingPolicy, Is.EqualTo(99));
            Assert.That(shield.ParseArgs(args, default).Value, Is.Zero);
            Assert.That(heal.TryValidateArgs(args.ToArray(), out error), Is.True, error);
        }

        [Test]
        public void CompositeOptions_PreserveAuthoringOrderAndSelectableValues()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, "add_buff", out var buff), Is.True);
            Assert.That(types.TryGet(TriggerNodeKind.Action, "heal", out var heal), Is.True);
            var group = buff.Parameters.Single(field => field.Name == "target");
            foreach (var item in new[]
            {
                (MobaActionTargetSchemaReader.Source, new long[] { 3, 4, 2, 1, 5, 6, 7, 8, 9, 1000 }),
                (MobaActionTargetSchemaReader.Filter, new long[] { 0, 0x0204, 0x0205, 0x0101, 0x0102, 0x0301, 0x0302, 0x0201, 0x0202 }),
                (MobaActionTargetSchemaReader.Order, new long[] { 0, 0x2001, 0x2002, 0x2004, 0x2005 }),
                (MobaActionTargetSchemaReader.Select, new long[] { 0x1001, 0x1002 })
            })
            {
                var flat = buff.Parameters.Single(field => field.Name == item.Item1.Name);
                var nested = group.Fields.Single(field => field.Name == MobaActionTargetSchemaReader.MemberName(item.Item1));
                Assert.That(flat.Options.Select(option => option.Value), Is.EqualTo(item.Item2));
                Assert.That(flat.Options.Select(option => (option.Value, option.DisplayName)),
                    Is.EqualTo(MobaGeneratedPlanActionAuthoringCatalog.GetOptions(item.Item1.OptionEnum)));
                Assert.That(nested.Options.Select(option => (option.Value, option.DisplayName)),
                    Is.EqualTo(flat.Options.Select(option => (option.Value, option.DisplayName))));
            }
            foreach (var field in new[] { "magnitude_type", "magnitude_secondary_type" })
                Assert.That(heal.Parameters.Single(parameter => parameter.Name == field).Options.Select(option => option.Value),
                    Is.EqualTo(new long[] { 0, 1, 2, 3, 5, 6 }));
            foreach (var field in new[] { "magnitude_decay", "magnitude_secondary_decay" })
                Assert.That(heal.Parameters.Single(parameter => parameter.Name == field).Options.Select(option => option.Value),
                    Is.EqualTo(new long[] { 0, 1, 2, 3, 4, 5 }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CompositeTargetFields_CompileNestedAndFlatReferences(bool nested)
        {
            var project = LoadProject();
            var references = TriggerAuthoringReferenceCatalog.CreateForProject(project);
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(project);
                module.Module.ModuleId = "target_composite_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                var id = drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "add_buff", NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;
                var buffId = references.GetOptions(MobaTriggerAuthoringSemanticIds.BuffSemanticId, TriggerValueType.IntegerList).First().Value;
                var queryId = references.GetOptions(MobaTriggerAuthoringSemanticIds.SearchQuerySemanticId, TriggerValueType.Integer).First().Value;
                node.Arguments.Add(new TriggerArgumentData { Name = "buff_ids", Value = new TriggerValueRefData
                    { Type = TriggerValueType.IntegerList, IntegerListValue = new List<long> { buffId } } });
                var queryField = ConditionInteger("query_template_id", checked((int)queryId));
                var radiusField = ConditionNumber(nested ? "radius" : "target_radius", 5.5);
                if (nested) node.Arguments.Add(ConditionObject("target", new List<TriggerArgumentData> { queryField, radiusField }));
                else { node.Arguments.Add(queryField); node.Arguments.Add(radiusField); }
                var context = TriggerAuthoringValidationContext.Create(module);
                Assert.That(context.Types.TryGet(TriggerNodeKind.Action, "add_buff", out var descriptor), Is.True);
                var parameter = nested ? descriptor.Parameters.Single(field => field.Name == "target").Fields.Single(field => field.Name == queryField.Name)
                    : descriptor.Parameters.Single(field => field.Name == queryField.Name);
                Assert.That(references.TryResolve(parameter.SemanticId, parameter.Type, queryId, out _), Is.True);
                Assert.That(references.TryGetTarget(parameter.SemanticId, parameter.Type, queryId, out var target), Is.True);
                Assert.That(target, Is.Not.Null);
                var build = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                Assert.That(build.Success, Is.True, build.BuildMessage());
                var database = new TriggerPlanJsonDatabase();
                database.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(build.Database), module.Module.ModuleId);
                Assert.That(database.TryGetPlanByTriggerId(id, out var plan), Is.True);
                var args = plan.Actions.Single().Args.ToDictionary(pair => pair.Key, pair => pair.Value);
                Assert.That(args.Keys, Does.Contain(nested ? "target_query_template_id" : "query_template_id"));
                var parsed = AddBuffSchema.Instance.ParseArgs(args, default);
                Assert.That(parsed.TargetRequest.QueryTemplateId, Is.EqualTo(queryId));
                Assert.That(parsed.TargetRequest.Radius, Is.EqualTo(5.5f));
                Assert.That(parsed.TargetRequest.SourceCode, Is.EqualTo(MobaActionTargetSourceCode.SearchQueryTemplate));
                if (nested)
                {
                    node.Arguments.Add(ConditionNumber("target_radius", 7));
                    var conflict = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module.Module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                    Assert.That(conflict.Success, Is.False);
                    Assert.That(conflict.Diagnostics.Any(item => item.Code == "TRG2081" && item.Path.EndsWith(".target_radius")), Is.True, conflict.BuildMessage());
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(module); }
        }

        [TestCase("damage_value", false, 13, null, false)]
        [TestCase("magnitude_type", true, 13, 13, false)]
        [TestCase("magnitude_value", true, 13, 7, false)]
        [TestCase("magnitude_value", false, 0, 7, false)]
        [TestCase("magnitude_terms", true, 13, 7, false)]
        [TestCase("extra_non_formula_key", true, 13, null, true)]
        public void GiveDamage_ExportsSourceKeysAndReadsFormulaFallback(string sourceKey, bool withFixedDamage,
            double expectedFixedDamage, double? expectedFormula, bool unknownParameter)
        {
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(LoadProject());
                module.Module.ModuleId = "give_damage_source_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                var id = drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "give_damage", NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;
                if (withFixedDamage) node.Arguments.Add(ConditionNumber("damage_value", 13));
                node.Arguments.Add(sourceKey switch
                {
                    "damage_value" => ConditionNumber(sourceKey, 13),
                    "magnitude_type" => ConditionInteger(sourceKey, (int)AbilityKit.Modifiers.MagnitudeSourceType.Fixed),
                    "magnitude_terms" => new TriggerArgumentData { Name = sourceKey, Value = new TriggerValueRefData
                        { Type = TriggerValueType.String, Source = TriggerValueSource.Constant, StringValue = "[{\"type\":0,\"value\":7}]" } },
                    _ => ConditionNumber(sourceKey, 7)
                });

                var context = TriggerAuthoringValidationContext.Create(module);
                var build = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                Assert.That(build.Success, Is.True, build.BuildMessage());
                Assert.That(build.Diagnostics.Any(diagnostic => diagnostic.Code == "TRG1214" && diagnostic.Message.Contains(sourceKey)),
                    Is.EqualTo(unknownParameter), build.BuildMessage());
                var database = new TriggerPlanJsonDatabase();
                database.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(build.Database), module.Module.ModuleId);
                Assert.That(database.TryGetPlanByTriggerId(id, out var plan), Is.True);
                var args = plan.Actions.Single().Args.ToDictionary(pair => pair.Key, pair => pair.Value);
                Assert.That(args.Keys, Is.EquivalentTo(node.Arguments.Select(argument => argument.Name)));
                ActionSchemaRegistry.Register<GiveDamageArgs, IWorldResolver>(GiveDamageSchema.Instance);
                var report = new MobaRuntimeValidationReport();
                MobaTriggerPlanIntegrityValidator.ValidateDatabase(database, MobaEventSubscriptionRegistry.CreateGeneratedOnly(),
                    new AbilityKit.Triggering.Payload.PayloadAccessorRegistry(), report);
                Assert.That(report.Entries.Where(entry => entry.Code == "moba.trigger.plan.action_args_invalid").Select(entry => entry.Message), Is.Empty);
                using var world = new WorldContainer(new[]
                {
                    new WorldServiceDescriptor(typeof(TriggerPlanJsonDatabase), WorldLifetime.Singleton, _ => database)
                });
                var execution = new ExecCtx<IWorldResolver>(world, null, null, null, null, null, null, null, null, default, null);
                var parsed = GiveDamageSchema.Instance.ParseArgs(args, execution);
                Assert.That(parsed.DamageValue, Is.EqualTo(expectedFixedDamage));
                Assert.That(parsed.Magnitude.Enabled, Is.EqualTo(expectedFormula.HasValue));
                if (expectedFormula.HasValue)
                {
                    var magnitude = sourceKey == "magnitude_terms" ? parsed.Magnitude.Terms.Single() : parsed.Magnitude;
                    Assert.That(magnitude.BaseSource.Data0, Is.EqualTo(expectedFormula.Value));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(module); }
        }

        [TestCase("magnitude_value_1")]
        [TestCase("magnitude_base_value")]
        [TestCase("MAGNITUDE_SECONDARY_CURVE31")]
        public void MagnitudeAuthoring_BlocksUnregisteredNamesOnlyForFormulaActions(string key)
        {
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(LoadProject());
                module.Module.ModuleId = "magnitude_unknown_key_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "give_damage", NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;
                node.Arguments.Add(ConditionNumber("damage_value", 13));
                node.Arguments.Add(ConditionNumber(key, 7));
                var context = TriggerAuthoringValidationContext.Create(module);
                var build = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                Assert.That(build.Success, Is.False);
                var error = build.Diagnostics.Single(diagnostic => diagnostic.Code == "TRG1215");
                Assert.That(error.Message, Is.EqualTo($"give_damage has an unknown magnitude parameter '{key}'."));
                Assert.That(error.Path, Does.EndWith(".arguments"));

                var entries = MobaGeneratedPlanActionAuthoringCatalog.Enumerate()
                    .Where(entry => entry.Parameters.Any(parameter => parameter.Kind == MobaPlanActionArgKind.Magnitude)).ToArray();
                Assert.That(entries, Has.Length.EqualTo(6));
                foreach (var entry in entries)
                {
                    var validate = MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator(entry.Name);
                    Assert.That(validate, Is.Not.Null, entry.Name);
                    Assert.That(validate(new[] { "magnitude_" }), Does.Contain("unknown magnitude parameter 'magnitude_'"), entry.Name);
                }
                var validateSummon = MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator("spawn_summon");
                Assert.That(validateSummon(new[] { "summon_id", "magnitude_" }), Is.Null);
                Assert.That(MobaGeneratedPlanActionValidationCatalog.GetPresenceValidator("source_buff")(new[] { "magnitude_result" }), Is.Null);
            }
            finally { UnityEngine.Object.DestroyImmediate(module); }
        }

        [Test]
        public void SourceBuffSchema_SeparatesActionOutputFromMagnitudeInputs()
        {
            var schema = SourceBuffSchema.Instance;
            var output = new BlackboardWriteTarget(1, 4, BlackboardKeyType.Double, "local");
            var args = new Dictionary<string, ActionArgValue>
            {
                ["buff_id"] = ActionArgValue.OfConst(7, "buff_id"),
                ["magnitude_result"] = ActionArgValue.OfBlackboardTarget(output, "magnitude_result"),
            };
            Assert.That(schema.ParseArgs(args, default).Magnitude.Enabled, Is.False);
            args["magnitude_terms"] = ActionArgValue.OfString("[{\"value\":5}]", "magnitude_terms");
            Assert.That(schema.TryValidateArgs(args.ToArray(), out var error), Is.True, error);
            var parsed = schema.ParseArgs(args, default);
            Assert.That(parsed.Magnitude.Terms.Single().BaseSource.Data0, Is.EqualTo(5));
            Assert.That(parsed.MagnitudeResult, Is.EqualTo(output));

            args["magnitude_terms"] = ActionArgValue.OfString("[]", "magnitude_terms");
            Assert.That(schema.TryValidateArgs(args.ToArray(), out error), Is.False);
            Assert.That(error, Is.EqualTo("magnitude_terms must not be empty."));
        }

        [TestCase("take_damage", "rate", -1, false)]
        [TestCase("take_damage", "damage_rate2", -1, false)]
        [TestCase("take_damage", "rate", 0, true)]
        [TestCase("pull", "origin_source", 9, false)]
        [TestCase("pull", "origin_source", 0, true)]
        public void DeclaredActionNumericConstraints_MatchEditorTemplateExportAndSchema(string action, string field, int value, bool valid)
        {
            var asset = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                asset.SetProject(LoadProject());
                asset.Module.ModuleId = "action_numeric_constraint";
                using var drawer = new TriggerAuthoringModuleDrawer(asset);
                drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = action, NodeId = TriggerAuthoringNodeIdentity.Create() };
                node.Arguments.Add(action == "pull" ? ConditionInteger(field, value) : ConditionNumber(field, value));
                asset.Module.Triggers.Single().Actions = node;
                var context = TriggerAuthoringValidationContext.Create(asset);
                var args = new[] { new KeyValuePair<string, ActionArgValue>(field, ActionArgValue.OfConst(value, field)) };
                var runtimeValid = action == "pull" ? PullSchema.Instance.TryValidateArgs(args, out var runtimeError) :
                    TakeDamageSchema.Instance.TryValidateArgs(args, out runtimeError);
                Assert.That(runtimeValid, Is.EqualTo(valid), runtimeError);
                var ordinary = TriggerAuthoringValidator.Validate(asset.Module, context);
                var template = TriggerAuthoringTemplateValidator.Validate(new TriggerAuthoringTemplateData
                {
                    TemplateId = "test.action.numeric",
                    Definition = TriggerAuthoringTemplateDefinition.CloneDefinition(asset.Module.Triggers.Single()),
                }, context);
                var build = TriggerAuthoringRuntimeExporter.BuildPrevalidated(asset.Module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(build.Success, Is.EqualTo(valid), build.BuildMessage());
                foreach (var diagnostics in new[] { ordinary, template, build.Diagnostics })
                {
                    var errors = diagnostics.Where(item => item.Code == "TRG1216").ToArray();
                    Assert.That(errors.Length, Is.EqualTo(valid ? 0 : 1), string.Join("\n", diagnostics.Select(item => item.Message)));
                    if (!valid) Assert.That(errors.Single().Message, Is.EqualTo(runtimeError));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [TestCase("dash", "collision_selection", -1, false)]
        [TestCase("dash", "collision_selection", 0, true)]
        [TestCase("dash", "collision_selection", 1, true)]
        [TestCase("dash", "collision_selection", 2, false)]
        [TestCase("reset_cooldown", "reduction_ratio", -0.1, false)]
        [TestCase("reset_cooldown", "reduction_ratio", 0.5, true)]
        [TestCase("reset_cooldown", "reduction_ratio", 1, true)]
        [TestCase("reset_cooldown", "reduction_ratio", 1.1, false)]
        [TestCase("add_buff", "duration_ms", -1, false)]
        [TestCase("add_buff", "duration_ms", 0, true)]
        [TestCase("add_buff", "duration_ms", 2147483648d, false)]
        public void DeclaredConstantRanges_ShareEditorTemplateExportAndSchema(string action, string field, double value, bool valid)
        {
            var asset = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                asset.SetProject(LoadProject());
                asset.Module.ModuleId = "action_constant_range";
                using var drawer = new TriggerAuthoringModuleDrawer(asset);
                drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = action, NodeId = TriggerAuthoringNodeIdentity.Create() };
                if (action == "reset_cooldown") node.Arguments.Add(ConditionInteger("skill_slot", 1));
                var buffId = action == "add_buff" ? TriggerAuthoringReferenceCatalog.CreateForProject(asset.Project)
                    .GetOptions(MobaTriggerAuthoringSemanticIds.BuffSemanticId, TriggerValueType.IntegerList).First().Value : 0;
                if (action == "add_buff")
                    node.Arguments.Add(new TriggerArgumentData { Name = "buff_ids", Value = new TriggerValueRefData
                        { Type = TriggerValueType.IntegerList, IntegerListValue = new List<long> { buffId } } });
                node.Arguments.Add(action == "reset_cooldown" ? ConditionNumber(field, value) : new TriggerArgumentData
                {
                    Name = field,
                    Value = new TriggerValueRefData { Source = TriggerValueSource.Constant, Type = TriggerValueType.Integer, IntegerValue = (long)value }
                });
                asset.Module.Triggers.Single().Actions = node;
                var context = TriggerAuthoringValidationContext.Create(asset);
                Assert.That(context.Types.TryGet(TriggerNodeKind.Action, action, out var descriptor), Is.True);
                Assert.That(descriptor.Parameters.Single(parameter => parameter.Name == field).AllowedSources, Is.EqualTo(TriggerValueSourceMask.Constant));
                if (action == "add_buff")
                    Assert.That(descriptor.Parameters.Single(parameter => parameter.Name == "duration_skill_level_parameter").AllowedSources,
                        Is.EqualTo(TriggerValueSourceMask.Constant));
                var args = new[] { new KeyValuePair<string, ActionArgValue>(field, ActionArgValue.OfConst(value, field)),
                    new KeyValuePair<string, ActionArgValue>("skill_slot", ActionArgValue.OfConst(1, "skill_slot")),
                    new KeyValuePair<string, ActionArgValue>("buff_ids_0", ActionArgValue.OfConst(buffId, "buff_ids_0")) };
                var runtimeValid = action == "dash" ? DashSchema.Instance.TryValidateArgs(args, out var runtimeError) :
                    action == "add_buff" ? AddBuffSchema.Instance.TryValidateArgs(args, out runtimeError) :
                    ResetCooldownSchema.Instance.TryValidateArgs(args, out runtimeError);
                Assert.That(runtimeValid, Is.EqualTo(valid), runtimeError);
                var ordinary = TriggerAuthoringValidator.Validate(asset.Module, context);
                var template = TriggerAuthoringTemplateValidator.Validate(new TriggerAuthoringTemplateData
                {
                    TemplateId = "test.action.constant.range",
                    Definition = TriggerAuthoringTemplateDefinition.CloneDefinition(asset.Module.Triggers.Single())
                }, context);
                var build = TriggerAuthoringRuntimeExporter.BuildPrevalidated(asset.Module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(build.Success, Is.EqualTo(valid), build.BuildMessage());
                foreach (var diagnostics in new[] { ordinary, template, build.Diagnostics })
                {
                    var errors = diagnostics.Where(item => item.Code == "TRG1216").ToArray();
                    Assert.That(errors.Length, Is.EqualTo(valid ? 0 : 1), string.Join("\n", diagnostics.Select(item => item.Message)));
                    if (!valid) Assert.That(errors.Single().Message, Is.EqualTo(runtimeError));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [TestCase("add_buff", "", false)]
        [TestCase("add_buff", " \t", false)]
        [TestCase("add_buff", "lifetime", true)]
        [TestCase("add_buff", null, true)]
        [TestCase("spawn_summon", "", false)]
        [TestCase("spawn_summon", " \t", false)]
        [TestCase("spawn_summon", "lifetime", true)]
        [TestCase("spawn_summon", null, true)]
        public void DeclaredNonEmptyText_SharesEditorTemplateExportAndSchema(string action, string value, bool valid)
        {
            const string field = "duration_skill_level_parameter";
            var asset = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                asset.SetProject(LoadProject());
                asset.Module.ModuleId = "action_non_empty_text";
                using var drawer = new TriggerAuthoringModuleDrawer(asset);
                drawer.AddGlobalCallableDraft();
                var references = TriggerAuthoringReferenceCatalog.CreateForProject(asset.Project);
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = action, NodeId = TriggerAuthoringNodeIdentity.Create() };
                var args = new List<KeyValuePair<string, ActionArgValue>>();
                if (action == "spawn_summon")
                {
                    var id = references.GetOptions(MobaTriggerAuthoringSemanticIds.SummonSemanticId, TriggerValueType.Integer).First().Value;
                    node.Arguments.Add(ConditionInteger("summon_id", checked((int)id)));
                    args.Add(new KeyValuePair<string, ActionArgValue>("summon_id", ActionArgValue.OfConst(id, "summon_id")));
                }
                else
                {
                    var id = references.GetOptions(MobaTriggerAuthoringSemanticIds.BuffSemanticId, TriggerValueType.IntegerList).First().Value;
                    node.Arguments.Add(new TriggerArgumentData { Name = "buff_ids", Value = new TriggerValueRefData
                        { Type = TriggerValueType.IntegerList, IntegerListValue = new List<long> { id } } });
                    args.Add(new KeyValuePair<string, ActionArgValue>("buff_ids_0", ActionArgValue.OfConst(id, "buff_ids_0")));
                }
                if (value != null)
                {
                    node.Arguments.Add(new TriggerArgumentData { Name = field, Value = new TriggerValueRefData
                        { Source = TriggerValueSource.Constant, Type = TriggerValueType.String, StringValue = value } });
                    args.Add(new KeyValuePair<string, ActionArgValue>(field, ActionArgValue.OfString(value, field)));
                }
                asset.Module.Triggers.Single().Actions = node;
                var context = TriggerAuthoringValidationContext.Create(asset);
                Assert.That(context.Types.TryGet(TriggerNodeKind.Action, action, out var descriptor), Is.True);
                Assert.That(descriptor.Parameters.Single(parameter => parameter.Name == field).AllowedSources, Is.EqualTo(TriggerValueSourceMask.Constant));
                var runtimeArgs = args.ToArray();
                var runtimeValid = action == "spawn_summon" ? SpawnSummonSchema.Instance.TryValidateArgs(runtimeArgs, out var runtimeError) :
                    AddBuffSchema.Instance.TryValidateArgs(runtimeArgs, out runtimeError);
                Assert.That(runtimeValid, Is.EqualTo(valid), runtimeError);
                var ordinary = TriggerAuthoringValidator.Validate(asset.Module, context);
                var template = TriggerAuthoringTemplateValidator.Validate(new TriggerAuthoringTemplateData
                {
                    TemplateId = "test.action.nonempty.text",
                    Definition = TriggerAuthoringTemplateDefinition.CloneDefinition(asset.Module.Triggers.Single())
                }, context);
                var build = TriggerAuthoringRuntimeExporter.BuildPrevalidated(asset.Module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(build.Success, Is.EqualTo(valid), build.BuildMessage());
                foreach (var diagnostics in new[] { ordinary, template, build.Diagnostics })
                {
                    var errors = diagnostics.Where(item => item.Severity == TriggerAuthoringDiagnosticSeverity.Error).ToArray();
                    Assert.That(errors.Length, Is.EqualTo(valid ? 0 : 1), string.Join("\n", errors.Select(item => item.Message)));
                    if (!valid)
                    {
                        Assert.That(errors[0].Code, Is.EqualTo("TRG1216"));
                        Assert.That(errors[0].Message, Is.EqualTo(runtimeError));
                    }
                }
                if (!valid) return;
                var compiled = build.Database.Triggers.Single().Actions.Single().Args;
                if (value == null)
                    Assert.That(compiled.ContainsKey(field), Is.False);
                else
                {
                    var stringId = StableStringId.Get("str:" + value);
                    Assert.That(compiled[field].Kind, Is.EqualTo("Const"));
                    Assert.That(compiled[field].ConstValue, Is.EqualTo(stringId));
                    Assert.That(build.Database.Strings[stringId], Is.EqualTo(value));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [TestCase("spawn_area", -1, false, false)]
        [TestCase("spawn_area", 127, false, true)]
        [TestCase("spawn_area", -1, true, true)]
        [TestCase("spawn_area_batch", -1, false, false)]
        [TestCase("spawn_area_batch", 0, false, true)]
        [TestCase("spawn_area_batch", -1, true, true)]
        [TestCase("spawn_area_pattern", 128, false, false)]
        [TestCase("spawn_area_pattern", 15, false, true)]
        [TestCase("spawn_area_pattern", -1, true, true)]
        public void DeclaredClaimMask_SharesEditorTemplateExportAndSchema(string action, int value, bool dynamic, bool valid)
        {
            const string field = "claim_unit_sub_type_mask";
            var asset = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                asset.SetProject(LoadProject());
                asset.Module.ModuleId = "area_claim_mask_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(asset);
                var id = drawer.AddGlobalCallableDraft();
                var areaId = TriggerAuthoringReferenceCatalog.CreateForProject(asset.Project)
                    .GetOptions(MobaTriggerAuthoringSemanticIds.AreaSemanticId, TriggerValueType.Integer).First().Value;
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = action, NodeId = TriggerAuthoringNodeIdentity.Create() };
                node.Arguments.Add(ConditionInteger("area_id", checked((int)areaId)));
                if (action != "spawn_area")
                {
                    node.Arguments.Add(ConditionInteger("pattern_kind", 1));
                    node.Arguments.Add(ConditionInteger("pattern_count", 4));
                    node.Arguments.Add(ConditionNumber("pattern_apothem", 2));
                    if (action == "spawn_area_batch") node.Arguments.Add(ConditionNumber("pattern_edge_width", 1));
                }
                var mask = ConditionInteger(field, value);
                if (dynamic)
                {
                    mask.Value.Source = TriggerValueSource.Expression;
                    mask.Value.Expression = "-1";
                }
                node.Arguments.Add(mask);
                asset.Module.Triggers.Single().Actions = node;
                var context = TriggerAuthoringValidationContext.Create(asset);
                Assert.That(context.Types.TryGet(TriggerNodeKind.Action, action, out var descriptor), Is.True);
                Assert.That(descriptor.Parameters.Single(parameter => parameter.Name == field).AllowedSources & TriggerValueSourceMask.Expression,
                    Is.EqualTo(TriggerValueSourceMask.Expression));
                var ordinary = TriggerAuthoringValidator.Validate(asset.Module, context);
                var template = TriggerAuthoringTemplateValidator.Validate(new TriggerAuthoringTemplateData
                {
                    TemplateId = "test.area.claim.mask",
                    Definition = TriggerAuthoringTemplateDefinition.CloneDefinition(asset.Module.Triggers.Single())
                }, context);
                var build = TriggerAuthoringRuntimeExporter.BuildPrevalidated(asset.Module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(build.Success, Is.EqualTo(valid), build.BuildMessage());
                foreach (var diagnostics in new[] { ordinary, template, build.Diagnostics })
                {
                    var errors = diagnostics.Where(item => item.Severity == TriggerAuthoringDiagnosticSeverity.Error).ToArray();
                    Assert.That(errors.Length, Is.EqualTo(valid ? 0 : 1), string.Join("\n", errors.Select(item => item.Message)));
                    if (!valid)
                    {
                        Assert.That(errors[0].Code, Is.EqualTo("TRG1216"));
                        Assert.That(errors[0].Message, Does.StartWith(field));
                    }
                }
                if (!valid) return;
                var database = new TriggerPlanJsonDatabase();
                database.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(build.Database), asset.Module.ModuleId);
                Assert.That(database.TryGetPlanByTriggerId(id, out var plan), Is.True);
                var args = plan.Actions.Single().Args.ToArray();
                var runtimeValid = action == "spawn_area" ? SpawnAreaSchema.Instance.TryValidateArgs(args, out var error) :
                    action == "spawn_area_batch" ? SpawnAreaBatchSchema.Instance.TryValidateArgs(args, out error) : SpawnAreaPatternSchema.Instance.TryValidateArgs(args, out error);
                Assert.That(runtimeValid, Is.True, error);
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [Test]
        public void DeclaredActionNumericConstraints_DoNotEvaluateDynamicReferencesOrInferEnumLimits()
        {
            var asset = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                asset.SetProject(LoadProject());
                asset.Module.ModuleId = "action_dynamic_numeric_constraint";
                using var drawer = new TriggerAuthoringModuleDrawer(asset);
                var id = drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "take_damage", NodeId = TriggerAuthoringNodeIdentity.Create() };
                node.Arguments.Add(new TriggerArgumentData { Name = "rate", Value = new TriggerValueRefData
                    { Type = TriggerValueType.Number, Source = TriggerValueSource.Expression, Expression = "-1" } });
                asset.Module.Triggers.Single().Actions = node;
                var build = TriggerAuthoringRuntimeExporter.Build(asset.Module, TriggerAuthoringValidationContext.Create(asset));
                Assert.That(build.Success, Is.True, build.BuildMessage());
                var database = new TriggerPlanJsonDatabase();
                database.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(build.Database), asset.Module.ModuleId);
                Assert.That(database.TryGetPlanByTriggerId(id, out var plan), Is.True);
                Assert.That(TakeDamageSchema.Instance.TryValidateArgs(plan.Actions.Single().Args.ToArray(), out var error), Is.True, error);
                Assert.That(MobaGeneratedPlanActionValidationCatalog.GetNumericConstantValidator("add_shield"), Is.Null);
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [Test]
        public void GiveDamage_RequiresAnAuthoredAmountEvenWhenMetadataActivatesTheReader()
        {
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(LoadProject());
                module.Module.ModuleId = "give_damage_amount_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "give_damage", NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;
                node.Arguments.Add(ConditionInteger("magnitude_type", (int)AbilityKit.Modifiers.MagnitudeSourceType.Fixed));
                var context = TriggerAuthoringValidationContext.Create(module);
                var build = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                Assert.That(build.Success, Is.False);
                Assert.That(build.Diagnostics.Any(diagnostic => diagnostic.Code == "TRG1213" && diagnostic.Message.Contains("damage_amount")),
                    Is.True, build.BuildMessage());
            }
            finally { UnityEngine.Object.DestroyImmediate(module); }
        }

        [Test]
        public void CompositeMagnitudeFields_CompileAmountAlternativesAndSecondaryCurve()
        {
            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(LoadProject());
                module.Module.ModuleId = "magnitude_composite_contract";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                var id = drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = "heal", NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;
                var context = TriggerAuthoringValidationContext.Create(module);
                node.Arguments.Add(ConditionInteger("magnitude_type", 0));
                var missing = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                Assert.That(missing.Success, Is.False);
                Assert.That(missing.Diagnostics.Any(item => item.Code == "TRG1213" && item.Message.Contains("heal_amount")), Is.True, missing.BuildMessage());
                node.Arguments.Add(ConditionNumber("magnitude_value", 12));
                node.Arguments.Add(ConditionInteger("magnitude_secondary_type", 1));
                node.Arguments.Add(ConditionNumber("magnitude_secondary_value", 3));
                node.Arguments.Add(ConditionNumber("magnitude_secondary_curve_0", 2));
                node.Arguments.Add(ConditionNumber("magnitude_secondary_curve_1", 4));
                var build = TriggerAuthoringRuntimeExporter.Build(module.Module, context);
                Assert.That(build.Success, Is.True, build.BuildMessage());
                var database = new TriggerPlanJsonDatabase();
                database.LoadFromJson(TriggerAuthoringRuntimeExporter.Serialize(build.Database), module.Module.ModuleId);
                Assert.That(database.TryGetPlanByTriggerId(id, out var plan), Is.True);
                var args = plan.Actions.Single().Args.ToDictionary(pair => pair.Key, pair => pair.Value);
                Assert.That(HealSchema.Instance.TryValidateArgs(args.ToArray(), out var error), Is.True, error);
                var magnitude = HealSchema.Instance.ParseArgs(args, default).Magnitude;
                Assert.That(magnitude.BaseSource.Data0, Is.EqualTo(12));
                Assert.That(magnitude.SecondarySource.Data0, Is.EqualTo(3));
                Assert.That(magnitude.SecondarySource.CurveData, Is.EqualTo(new[] { 2f, 4f }));
            }
            finally { UnityEngine.Object.DestroyImmediate(module); }
        }

        [Test]
        public void CompositeTargetFields_ProjectEveryGeneratedTargetSlot()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            foreach (var entry in MobaGeneratedPlanActionAuthoringCatalog.Enumerate()
                         .Where(entry => entry.Parameters.Any(parameter => parameter.Kind == MobaPlanActionArgKind.TargetRequest)))
            {
                Assert.That(types.TryGet(TriggerNodeKind.Action, entry.Name, out var descriptor), Is.True);
                var group = descriptor.Parameters.Single(field => field.Name == MobaActionTargetSchemaReader.GroupName);
                var fields = MobaActionTargetSchemaReader.AuthoringFields;
                Assert.That(group.Fields.Select(field => field.Name), Is.EqualTo(fields.Select(MobaActionTargetSchemaReader.MemberName)), entry.Name);
                foreach (var field in fields)
                {
                    var flat = descriptor.Parameters.Single(parameter => parameter.Name == field.Name);
                    var nested = group.Fields.Single(parameter => parameter.Name == MobaActionTargetSchemaReader.MemberName(field));
                    Assert.That(flat.Type, Is.EqualTo(CompositeFieldType(field)), field.Name);
                    Assert.That(nested.Type, Is.EqualTo(flat.Type));
                    Assert.That(nested.SemanticId, Is.EqualTo(flat.SemanticId));
                    Assert.That(nested.SemanticPolicy, Is.EqualTo(flat.SemanticPolicy));
                    Assert.That(nested.Options.Select(option => (option.Value, option.DisplayName)),
                        Is.EqualTo(flat.Options.Select(option => (option.Value, option.DisplayName))));
                    Assert.That(MobaPlanActionSchemaBase<object>.IsAlias("target_" + nested.Name, field.Aliases), Is.True, field.Name);
                }
            }
        }

        [Test]
        public void CompositeTargetFields_PreserveExactOptionalPresenceAndIndexedRead()
        {
            var args = new Dictionary<string, ActionArgValue>();
            args.Add("target_radius_0", ActionArgValue.OfConst(3, "target_radius_0"));
            Assert.That(MobaActionTargetSchemaReader.HasExplicitRequest(args), Is.False);
            Assert.That(MobaActionTargetSchemaReader.Read(args, default).Radius, Is.EqualTo(3));
            args.Clear();
            args.Add("self", ActionArgValue.OfConst(1, "self"));
            Assert.That(MobaActionTargetSchemaReader.HasExplicitRequest(args), Is.False);
            Assert.That(MobaActionTargetSchemaReader.Read(args, default).SourceCode, Is.EqualTo(MobaActionTargetSourceCode.Self));
            args.Clear();
            args.Add("target_query_template_id", ActionArgValue.OfConst(42, "target_query_template_id"));
            Assert.That(MobaActionTargetSchemaReader.HasExplicitRequest(args), Is.True);
            Assert.That(MobaActionTargetSchemaReader.Read(args, default).QueryTemplateId, Is.EqualTo(42));
        }

        [TestCase("spawn_area")]
        [TestCase("spawn_area_batch")]
        [TestCase("spawn_area_pattern")]
        public void AreaActions_SharedReadersPreserveOptionalTargetAndClaimMask(string name)
        {
            (bool HasTarget, int QueryId, int ClaimMask) Parse(Dictionary<string, ActionArgValue> args)
            {
                if (name == "spawn_area")
                {
                    var area = SpawnAreaSchema.Instance.ParseArgs(args, default);
                    return (area.HasTargetRequest, area.TargetRequest.QueryTemplateId, area.ClaimUnitSubTypeMask);
                }
                var batch = name == "spawn_area_batch" ? SpawnAreaBatchSchema.Instance.ParseArgs(args, default) : SpawnAreaPatternSchema.Instance.ParseArgs(args, default);
                return (batch.HasTargetRequest, batch.TargetRequest.QueryTemplateId, batch.ClaimUnitSubTypeMask);
            }

            var arguments = new Dictionary<string, ActionArgValue>(StringComparer.Ordinal);
            void Set(string key, double value) => arguments[key] = ActionArgValue.OfConst(value, key);
            Set("area_id", 1);
            Set("target_radius_0", 3);
            Set("self", 1);
            Set("has_target_request", 1);
            Set("TARGET_QUERY_TEMPLATE_ID", 42);
            Set("claim_unit_sub_type_mask_0", 1);
            Assert.That(Parse(arguments), Is.EqualTo((false, 0, 0)));
            Set("target_query_template_id", 42);
            Set("claim_unit_sub_type_mask", 1);
            arguments.Remove("claim_unit_sub_type_mask_0");
            Assert.That(Parse(arguments), Is.EqualTo((true, 42, 1)));
            Set("claim_unit_sub_type_mask", -1);
            Assert.Throws<ArgumentException>(() => Parse(arguments));
            arguments.Remove("claim_unit_sub_type_mask");
            arguments.Remove("target_query_template_id");
            Set("target_self", 0);
            Assert.That(Parse(arguments).HasTarget, Is.True);
            arguments.Remove("target_self");
            Assert.That(Parse(new Dictionary<string, ActionArgValue>(arguments, StringComparer.OrdinalIgnoreCase)).HasTarget, Is.True);
        }

        [Test]
        public void AreaActions_SharedGroupPresencePreservesSingleAndBatchRestrictions()
        {
            var arguments = new Dictionary<string, ActionArgValue>(StringComparer.Ordinal);
            void Set(string key, double value) => arguments[key] = ActionArgValue.OfConst(value, key);
            Set("area_id", 1);
            Set("shape_kind", (int)OverlapShapeKind.Rectangle);
            Set("width", 6);
            Set("length", 8);
            Set("initial_width_0", 2);
            Set("ROTATION_FRAMES", 3);
            Assert.That(SpawnAreaSchema.Instance.ParseArgs(arguments, default).RectangleGrowth.DurationFrames, Is.Zero);
            Assert.That(SpawnAreaSchema.Instance.ParseArgs(arguments, default).RotationSweep.DurationFrames, Is.Zero);
            Assert.DoesNotThrow(() => SpawnAreaBatchSchema.Instance.ParseArgs(arguments, default));
            arguments.Remove("initial_width_0");
            arguments.Remove("ROTATION_FRAMES");
            Set("initial_width", 2);
            Assert.Throws<ArgumentException>(() => SpawnAreaSchema.Instance.ParseArgs(arguments, default));
            Assert.Throws<ArgumentException>(() => SpawnAreaBatchSchema.Instance.ParseArgs(arguments, default));
            Assert.Throws<ArgumentException>(() => SpawnAreaPatternSchema.Instance.ParseArgs(arguments, default));
            Set("initial_length", 4);
            Set("rectangle_growth_frames", 3);
            var growth = SpawnAreaSchema.Instance.ParseArgs(arguments, default).RectangleGrowth;
            Assert.That((growth.InitialWidth, growth.InitialLength, growth.DurationFrames), Is.EqualTo((2f, 4f, 3)));
            arguments.Remove("initial_width");
            arguments.Remove("initial_length");
            arguments.Remove("rectangle_growth_frames");
            Set("rotation_yaw_deg", -90);
            Assert.Throws<ArgumentException>(() => SpawnAreaSchema.Instance.ParseArgs(arguments, default));
            Assert.Throws<ArgumentException>(() => SpawnAreaBatchSchema.Instance.ParseArgs(arguments, default));
            Assert.Throws<ArgumentException>(() => SpawnAreaPatternSchema.Instance.ParseArgs(arguments, default));
            Set("rotation_frames", 3);
            var sweep = SpawnAreaSchema.Instance.ParseArgs(arguments, default).RotationSweep;
            Assert.That((sweep.YawDegrees, sweep.DurationFrames), Is.EqualTo((-90f, 3)));
        }

        [Test]
        public void CompositeMagnitudeFields_ProjectCurvesAndPreserveExactReads()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            var fields = MobaEffectMagnitudeSchemaReader.Fields;
            var canonicalNames = fields.Select(definition => definition.Field.Name).ToArray();
            foreach (var entry in MobaGeneratedPlanActionAuthoringCatalog.Enumerate()
                         .Where(entry => entry.Parameters.Any(parameter => parameter.Kind == MobaPlanActionArgKind.Magnitude)))
            {
                Assert.That(types.TryGet(TriggerNodeKind.Action, entry.Name, out var descriptor), Is.True);
                var names = descriptor.Parameters.Select(parameter => parameter.Name).ToArray();
                Assert.That(names.Where(canonicalNames.Contains), Is.EqualTo(canonicalNames), entry.Name);
                Assert.That(names, Does.Not.Contain("magnitude_coefficient_parameter"), entry.Name);
                var magnitude = entry.Parameters.Single(parameter => parameter.Kind == MobaPlanActionArgKind.Magnitude);
                foreach (var definition in fields)
                {
                    var field = definition.Field;
                    var parameter = descriptor.Parameters.Single(candidate => candidate.Name == field.Name);
                    Assert.That(parameter.Type, Is.EqualTo(CompositeFieldType(field)), entry.Name + "." + field.Name);
                    Assert.That(parameter.Access, Is.EqualTo(field == MobaEffectMagnitudeSchemaReader.Capture
                        ? TriggerParameterAccess.Output : TriggerParameterAccess.Read));
                    Assert.That(parameter.RequiredGroup, Is.EqualTo(definition.SuppliesAuthoringAmount
                        ? magnitude.RequiredGroup ?? string.Empty : string.Empty), entry.Name + "." + field.Name);
                }
            }
            var args = new Dictionary<string, ActionArgValue>
            {
                ["magnitude_type"] = ActionArgValue.OfConst(1, "magnitude_type"),
                ["magnitude_value"] = ActionArgValue.OfConst(5, "magnitude_value"),
                ["magnitude_curve_0"] = ActionArgValue.OfConst(2, "magnitude_curve_0"),
                ["magnitude_curve_1"] = ActionArgValue.OfConst(3, "magnitude_curve_1"),
                ["magnitude_curve_3"] = ActionArgValue.OfConst(9, "magnitude_curve_3"),
                ["magnitude_secondary_value"] = ActionArgValue.OfConst(7, "magnitude_secondary_value")
            };
            var spec = MobaEffectMagnitudeSchemaReader.Read(args, default, 11);
            Assert.That(spec.BaseSource.Data0, Is.EqualTo(5));
            Assert.That(spec.BaseSource.CurveData, Is.EqualTo(new[] { 2f, 3f }));
            Assert.That(spec.SecondarySource.Data0, Is.EqualTo(7));
            args.Clear();
            args.Add("magnitude_value_1", ActionArgValue.OfConst(5, "magnitude_value_1"));
            Assert.That(MobaEffectMagnitudeSchemaReader.Read(args, default, 11).Enabled, Is.False);
            args.Add("magnitude_type", ActionArgValue.OfConst((int)AbilityKit.Modifiers.MagnitudeSourceType.Fixed, "magnitude_type"));
            Assert.That(MobaEffectMagnitudeSchemaReader.Read(args, default, 11).BaseSource.Data0, Is.EqualTo(11));
        }

        private static TriggerValueType CompositeFieldType(MobaPlanActionCompositeField field) => field.Kind switch
        {
            MobaPlanActionArgKind.Int or MobaPlanActionArgKind.Enum => TriggerValueType.Integer,
            MobaPlanActionArgKind.Float or MobaPlanActionArgKind.BlackboardNumberOutput => TriggerValueType.Number,
            MobaPlanActionArgKind.String => TriggerValueType.String,
            MobaPlanActionArgKind.BoolNonZero => TriggerValueType.Boolean,
            _ => throw new InvalidOperationException(field.Name)
        };

        [Test]
        public void GeneratedActionAuthoringCatalog_ProjectsIndirectFieldContracts()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            foreach (var name in new[] { TriggeringConstants.Actions.SetGameplayVar, TriggeringConstants.Actions.AdvanceGameplayCounter,
                         TriggeringConstants.Actions.AdjustDamageFromGameplayCounter, TriggeringConstants.Actions.ConsumeGameplayCounter })
            {
                Assert.That(types.TryGet(TriggerNodeKind.Action, name, out var descriptor), Is.True);
                var field = descriptor.Parameters.Single(parameter => parameter.Name == "scope_payload_field_id");
                Assert.That(field.SemanticId, Is.EqualTo(TriggerAuthoringSemanticIds.PayloadFieldId));
                Assert.That(field.SemanticPolicy, Is.EqualTo(TriggerParameterSemanticPolicy.None));
                Assert.That(field.PayloadFieldReadType, Is.EqualTo(name == TriggeringConstants.Actions.AdvanceGameplayCounter ? TriggerValueType.Number : TriggerValueType.Integer));
                Assert.That(field.PayloadFieldReadOn, Is.EqualTo(name == TriggeringConstants.Actions.ConsumeGameplayCounter ? typeof(DamageResult) : null));
            }
            foreach (var name in new[] { TriggeringConstants.Actions.AddBuff, TriggeringConstants.Actions.GiveDamage,
                         TriggeringConstants.Actions.RemoveBuff, TriggeringConstants.Actions.ResetCooldown, TriggeringConstants.Actions.AddSkillParamModifier })
            {
                Assert.That(types.TryGet(TriggerNodeKind.Action, name, out var descriptor), Is.True);
                var usesPayloadField = name == TriggeringConstants.Actions.AddBuff || name == TriggeringConstants.Actions.ResetCooldown ||
                    name == TriggeringConstants.Actions.AddSkillParamModifier;
                var expected = usesPayloadField ? TriggerAuthoringSemanticIds.PayloadFieldId : string.Empty;
                Assert.That(descriptor.Parameters.Single(parameter => parameter.Name == "target_payload_field_id").SemanticId, Is.EqualTo(expected));
                Assert.That(descriptor.Parameters.Single(parameter => parameter.Name == "target").Fields.Single(field => field.Name == "payload_field_id").SemanticId, Is.EqualTo(expected));
                if (usesPayloadField)
                {
                    Assert.That(descriptor.Parameters.Single(parameter => parameter.Name == "target_payload_field_id").PayloadFieldReadType, Is.EqualTo(TriggerValueType.Number));
                    Assert.That(descriptor.Parameters.Single(parameter => parameter.Name == "target").Fields.Single(field => field.Name == "payload_field_id").PayloadFieldReadType, Is.EqualTo(TriggerValueType.Number));
                }
            }
        }

        [Test]
        public void GeneratedActionAuthoringCatalog_AllPayloadReferencesMatchRuntimeParameterPaths()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            foreach (var entry in MobaGeneratedPlanActionAuthoringCatalog.Enumerate())
            {
                Assert.That(types.TryGet(TriggerNodeKind.Action, entry.Name, out var descriptor), Is.True);
                var contracts = MobaPlanActionPayloadReferences.ForAction(TriggeringConstants.GetActionId(entry.Name)).ToArray();
                var fields = EnumerateFields(descriptor.Parameters).ToArray();
                foreach (var field in fields)
                {
                    var matches = contracts.Where(contract => MobaPlanActionSchemaBase<object>.IsAlias(field.RuntimeName, contract.Aliases)).ToArray();
                    var label = entry.Name + "." + field.RuntimeName;
                    Assert.That(matches.Length, Is.LessThanOrEqualTo(1), label);
                    Assert.That(field.Descriptor.SemanticId == TriggerAuthoringSemanticIds.PayloadFieldId, Is.EqualTo(matches.Length == 1), label);
                    if (matches.Length == 0) continue;
                    var contract = matches[0];
                    Assert.That(field.Descriptor.SemanticPolicy, Is.EqualTo(TriggerParameterSemanticPolicy.None), label);
                    Assert.That(field.Descriptor.PayloadFieldReadType, Is.EqualTo(contract.ReadKind == MobaPayloadFieldReadKind.Double
                        ? TriggerValueType.Number : TriggerValueType.Integer), label);
                    Assert.That(field.Descriptor.PayloadFieldReadOn, Is.EqualTo(contract.ReadOn), label);
                }
                foreach (var contract in contracts)
                    Assert.That(fields.Any(field => MobaPlanActionSchemaBase<object>.IsAlias(field.RuntimeName, contract.Aliases)), Is.True,
                        $"{entry.Name}: no authoring field for {string.Join(" / ", contract.Aliases)}");
            }

            static IEnumerable<(string RuntimeName, TriggerParameterDescriptor Descriptor)> EnumerateFields(
                IReadOnlyList<TriggerParameterDescriptor> parameters, string prefix = null)
            {
                foreach (var parameter in parameters)
                {
                    var name = TriggerAuthoringArgumentPathResolver.ComposeRuntimeArgumentName(prefix, parameter.Name);
                    if (parameter.Type == TriggerValueType.Object)
                    {
                        foreach (var field in EnumerateFields(parameter.Fields, name)) yield return field;
                    }
                    else yield return (name, parameter);
                }
            }
        }

        [Test]
        public void GeneratedActionAuthoringCatalog_ReferencesRegisteredProviders()
        {
            var project = LoadProject();
            var references = TriggerAuthoringReferenceCatalog.CreateForProject(project);
            var types = TriggerTypeDescriptorCatalog.CreateForProject(project);
            foreach (var entry in MobaGeneratedPlanActionAuthoringCatalog.Enumerate())
            {
                Assert.That(types.TryGet(TriggerNodeKind.Action, entry.Name, out var descriptor), Is.True);
                foreach (var parameter in entry.Parameters.Where(parameter => parameter.SemanticId != null))
                {
                    var field = descriptor.Parameters.Single(field => field.Name == parameter.Name);
                    Assert.That(field.SemanticId, Is.EqualTo(parameter.SemanticId));
                    Assert.That(field.Type, Is.EqualTo(parameter.Kind == MobaPlanActionArgKind.PositiveIntList ? TriggerValueType.IntegerList : TriggerValueType.Integer));
                    Assert.That(field.SemanticPolicy, Is.EqualTo(parameter.ValidateConstant
                        ? TriggerParameterSemanticPolicy.ValidateConstant : TriggerParameterSemanticPolicy.None));
                    if (parameter.SemanticId == TriggerAuthoringSemanticIds.PayloadFieldId)
                        Assert.That(parameter.ValidateConstant, Is.False);
                    else
                        Assert.That(references.TryGetProvider(field.SemanticId, field.Type, out _), Is.True,
                            $"{entry.Name}.{field.Name}: missing reference provider '{field.SemanticId}'");
                }
            }
        }

        [Test]
        public void GeneratedActionAuthoringCatalog_ProjectsScalarCreationDefaultsAndOptions()
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            var defaults = MobaGeneratedPlanActionParameterCatalog.Enumerate()
                .Where(parameter => parameter.DefaultValue.HasValue)
                .ToDictionary(parameter => (parameter.ActionName, parameter.Name, parameter.Kind), parameter => parameter.DefaultValue.Value);
            var projected = 0;
            var nonZero = 0;
            foreach (var entry in MobaGeneratedPlanActionAuthoringCatalog.Enumerate())
            {
                Assert.That(types.TryGet(TriggerNodeKind.Action, entry.Name, out var descriptor), Is.True);
                foreach (var field in descriptor.Parameters)
                {
                    var label = $"{entry.Name}.{field.Name}";
                    var declarations = entry.Parameters.Where(parameter => parameter.Name == field.Name &&
                        parameter.Kind != MobaPlanActionArgKind.TargetRequest && parameter.Kind != MobaPlanActionArgKind.Magnitude).ToArray();
                    double? expected = null;
                    if (declarations.Length == 1)
                    {
                        var parameter = declarations[0];
                        if (!parameter.Required && parameter.SemanticId == null && parameter.RequiredGroup == null &&
                            field.Access == TriggerParameterAccess.Read &&
                            defaults.TryGetValue((entry.Name, parameter.Name, parameter.Kind), out var initial))
                            expected = initial;
                        if (parameter.OptionEnum != null)
                            Assert.That(field.Options.Select(option => (option.Value, option.DisplayName)),
                                Is.EqualTo(MobaGeneratedPlanActionAuthoringCatalog.GetOptions(parameter.OptionEnum)), label);
                    }
                    Assert.That(field.NumericCreationDefault, Is.EqualTo(expected), label);
                    if (!expected.HasValue) continue;
                    projected++;
                    if (expected.Value != 0d) nonZero++;
                    var value = TriggerAuthoringValueRefEditor.CreateDefaultValue(field);
                    Assert.That(value.Source, Is.EqualTo(TriggerValueSource.Constant), label);
                    Assert.That(field.Type switch
                    {
                        TriggerValueType.Integer => (double)value.IntegerValue,
                        TriggerValueType.Boolean => value.BooleanValue ? 1d : 0d,
                        TriggerValueType.Number => value.NumberValue,
                        _ => double.NaN
                    }, Is.EqualTo(expected.Value), label);
                }
            }
            Assert.That(projected, Is.GreaterThan(0));
            Assert.That(nonZero, Is.GreaterThan(0));
            TestContext.WriteLine($"Projected scalar defaults: {projected}; non-zero: {nonZero}");
        }

        [TestCase("add_shield", "absorb_ratio", 1d)]
        [TestCase("dash", "priority", 10d)]
        [TestCase("blink", "apply_to_caster", 1d)]
        public void GeneratedActionAuthoringCatalog_PreservesKnownNonZeroDefaults(string action, string name, double expected)
        {
            var types = TriggerTypeDescriptorCatalog.CreateForProject(LoadProject());
            Assert.That(types.TryGet(TriggerNodeKind.Action, action, out var descriptor), Is.True);
            Assert.That(descriptor.Parameters.Single(parameter => parameter.Name == name).NumericCreationDefault, Is.EqualTo(expected));
        }

        [Test]
        public void GeneratedRefundSkillSchema_PreservesPermissiveRuntimeValidation()
        {
            var schema = RefundSkillCostOnKillSchema.Instance;
            var args = new Dictionary<string, ActionArgValue>();
            Assert.That(schema.TryValidateArgs(args.ToArray(), out var error), Is.True, error);
            Assert.That(schema.ParseArgs(args, default).SkillId, Is.Zero);
            args["skill_id"] = ActionArgValue.OfString("invalid", "skill_id");
            Assert.That(schema.TryValidateArgs(args.ToArray(), out error), Is.True, error);
            Assert.That(schema.ParseArgs(args, default).SkillId, Is.Zero);
            args.Clear();
            args["skillid"] = ActionArgValue.OfConst(42, "skillid");
            Assert.That(schema.TryValidateArgs(args.ToArray(), out error), Is.True, error);
            Assert.That(schema.ParseArgs(args, default).SkillId, Is.EqualTo(42));
        }

        [TestCase(TriggeringConstants.Actions.AddGameplayVar, null)]
        [TestCase(TriggeringConstants.Actions.SetGameplayVar, null)]
        [TestCase(TriggeringConstants.Actions.SetAttackCritical, null)]
        [TestCase(TriggeringConstants.Actions.TakeDamage, null)]
        [TestCase(TriggeringConstants.Actions.Emit, null)]
        [TestCase(TriggeringConstants.Actions.AdvanceGameplayCounter, null)]
        [TestCase(TriggeringConstants.Actions.AwardTeamKillScore, "英雄击杀计分")]
        [TestCase(TriggeringConstants.Actions.ScheduleHeroRespawn, "安排英雄复活")]
        [TestCase(TriggeringConstants.Actions.Blink, null)]
        [TestCase(TriggeringConstants.Actions.Jump, null)]
        [TestCase(TriggeringConstants.Actions.Dash, null)]
        [TestCase(TriggeringConstants.Actions.Pull, null)]
        [TestCase(TriggeringConstants.Actions.SetHfsmParameter, null)]
        [TestCase(TriggeringConstants.Actions.RefundSkillCostOnKill, null)]
        [TestCase(TriggeringConstants.Actions.ExecuteTrigger, "执行触发器")]
        [TestCase("resolve_cast_area", null)]
        [TestCase("consume_buff_qualification", null)]
        public void SchemaBackedAction_PreservesAuthoringShapeAndRuntimePlan(string name, string mobaDisplayName)
        {
            var project = LoadProject();
            var mobaTypes = new TriggerTypeDescriptorCatalog();
            new MobaTriggerAuthoringExtension().Register(new TriggerAuthoringExtensionContext(project, mobaTypes, null, null, null));
            Assert.That(mobaTypes.TryGet(TriggerNodeKind.Action, name, out var actual), Is.True);
            var baselineTypes = TriggerTypeDescriptorCatalog.CreateProjectDefaults();
            if (name == TriggeringConstants.Actions.AdvanceGameplayCounter)
                baselineTypes.Register(CounterDescriptorBeforeSchemaProjection());
            if (name == TriggeringConstants.Actions.Blink)
                baselineTypes.Register(BlinkDescriptorBeforeSchemaProjection());
            if (name == TriggeringConstants.Actions.Dash)
            {
                Assert.That(baselineTypes.TryGet(TriggerNodeKind.Action, name, out var originalDash), Is.True);
                var collisionFields = new[]
                {
                    new TriggerParameterDescriptor("collision_selection", TriggerValueType.Integer, false, TriggerValueSourceMask.Constant),
                    new TriggerParameterDescriptor("stop_on_collision", TriggerValueType.Boolean, false),
                };
                var fields = originalDash.Parameters.Take(6).Concat(collisionFields).Concat(originalDash.Parameters.Skip(6)).ToArray();
                baselineTypes.Register(new TriggerTypeDescriptor(TriggerNodeKind.Action, name, originalDash.DisplayName,
                    originalDash.Category, 0, 0, true, fields));
            }
            if (name == TriggeringConstants.Actions.SetHfsmParameter)
                baselineTypes.Register(HfsmDescriptorBeforeSchemaProjection());
            if (name == TriggeringConstants.Actions.Pull)
            {
                Assert.That(baselineTypes.TryGet(TriggerNodeKind.Action, name, out var originalPull), Is.True);
                Assert.That(mobaTypes.TryGet(TriggerNodeKind.Action, "remove_buff", out var targetReference), Is.True);
                var scalarAndContinuousFields = new (string Name, TriggerValueType Type)[]
                {
                    ("speed", TriggerValueType.Number), ("duration_ms", TriggerValueType.Number),
                    ("origin_source", TriggerValueType.Integer), ("direction_mode", TriggerValueType.Integer),
                    ("target_distance", TriggerValueType.Number), ("distance_scale_reference", TriggerValueType.Number),
                    ("distance_scale_near", TriggerValueType.Number), ("distance_scale_far", TriggerValueType.Number),
                    ("priority", TriggerValueType.Integer), ("motion_group_id", TriggerValueType.Integer),
                    ("continuous_process_id", TriggerValueType.Integer), ("continuous_tag_template_id", TriggerValueType.Integer),
                    ("trigger_ids", TriggerValueType.IntegerList), ("interval_ms", TriggerValueType.Integer),
                    ("interval_trigger_ids", TriggerValueType.IntegerList),
                };
                var fields = scalarAndContinuousFields.Select(field => new TriggerParameterDescriptor(field.Name, field.Type, false))
                    .Concat(targetReference.Parameters.SkipWhile(field => field.Name != "target")).ToArray();
                baselineTypes.Register(new TriggerTypeDescriptor(TriggerNodeKind.Action, name, originalPull.DisplayName,
                    originalPull.Category, 0, 0, true, fields));
            }
            if (name == TriggeringConstants.Actions.RefundSkillCostOnKill)
                baselineTypes.Register(new TriggerTypeDescriptor(TriggerNodeKind.Action, name, "技能击杀返还实际消耗", "Action/Resource", 0, 0, true,
                    new TriggerParameterDescriptor("skill_id", TriggerValueType.Integer, MobaTriggerAuthoringSemanticIds.SkillSemanticId)));
            if (name == TriggeringConstants.Actions.ExecuteTrigger)
                baselineTypes.Register(new TriggerTypeDescriptor(TriggerNodeKind.Action, name, "执行触发器", "Action/Flow", 0, 0, true,
                    new TriggerParameterDescriptor("trigger_id", TriggerValueType.Integer)));
            if (name == "resolve_cast_area")
                baselineTypes.Register(new TriggerTypeDescriptor(TriggerNodeKind.Action, name, "结算施法区域", "Action/Skill", 0, 0, true,
                    new TriggerParameterDescriptor("terminal_trigger_id", TriggerValueType.Integer),
                    new TriggerParameterDescriptor("maturation_ms", TriggerValueType.Integer, false),
                    new TriggerParameterDescriptor("pending_only", TriggerValueType.Boolean, false),
                    new TriggerParameterDescriptor("owned_area", TriggerValueType.Boolean, false)));
            if (name == "consume_buff_qualification")
                baselineTypes.Register(new TriggerTypeDescriptor(TriggerNodeKind.Action, name, "消费来源强化资格", "Action/Skill", 0, 0, true,
                    new TriggerParameterDescriptor("hit_trigger_id", TriggerValueType.Integer)));
            Assert.That(baselineTypes.TryGet(TriggerNodeKind.Action, name, out var expected), Is.True);
            Assert.That(actual.DisplayName, Is.EqualTo(mobaDisplayName ?? expected.DisplayName));
            Assert.That(actual.Category, Is.EqualTo(expected.Category));
            if (name == TriggeringConstants.Actions.RefundSkillCostOnKill)
            {
                Assert.That(actual.Parameters.Single().SemanticId, Is.EqualTo(expected.Parameters.Single().SemanticId));
                Assert.That(actual.Parameters.Single().SemanticPolicy, Is.EqualTo(expected.Parameters.Single().SemanticPolicy));
            }
            var previousFields = actual.Parameters.Where(parameter => parameter.SemanticId != TriggerAuthoringSemanticIds.PayloadFieldId ||
                expected.Parameters.Any(field => field.Name == parameter.Name));
            Assert.That(previousFields.Select(parameter => (parameter.Name, parameter.Type, parameter.Required, parameter.AllowedSources, parameter.Access)),
                Is.EqualTo(expected.Parameters.Select(parameter => (parameter.Name, parameter.Type, parameter.Required, parameter.AllowedSources, parameter.Access))));

            var module = UnityEngine.ScriptableObject.CreateInstance<TriggerAuthoringModuleAsset>();
            try
            {
                module.SetProject(project);
                module.Module.ModuleId = "schema_action_parity";
                using var drawer = new TriggerAuthoringModuleDrawer(module);
                var id = drawer.AddGlobalCallableDraft();
                var node = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = name, NodeId = TriggerAuthoringNodeIdentity.Create() };
                module.Module.Triggers.Single().Actions = node;
                var targetTriggerId = 0;
                if (name == TriggeringConstants.Actions.ExecuteTrigger)
                {
                    targetTriggerId = drawer.AddGlobalCallableDraft();
                    var target = new TriggerNodeData { Kind = TriggerNodeKind.Action, Type = TriggeringConstants.Actions.Emit, NodeId = TriggerAuthoringNodeIdentity.Create() };
                    target.Arguments.Add(new TriggerArgumentData
                    {
                        Name = "emitter_id",
                        Value = new TriggerValueRefData { Source = TriggerValueSource.Constant, Type = TriggerValueType.Integer, IntegerValue = 1 },
                    });
                    module.Module.Triggers.Single(trigger => trigger.Id == targetTriggerId).Actions = target;
                }
                var sampleParameters = name == TriggeringConstants.Actions.Pull
                    ? expected.Parameters.TakeWhile(parameter => parameter.Name != "target")
                        .Append(expected.Parameters.Single(parameter => parameter.Name == "target_actor_id"))
                    : expected.Parameters;
                foreach (var parameter in sampleParameters)
                {
                    var integer = string.IsNullOrEmpty(parameter.SemanticId) ? 2L :
                        TriggerAuthoringReferenceCatalog.CreateForProject(project).GetOptions(parameter.SemanticId, parameter.Type).First().Value;
                    if (name == TriggeringConstants.Actions.ExecuteTrigger && parameter.Name == "trigger_id")
                        integer = targetTriggerId;
                    if (name == TriggeringConstants.Actions.Dash && parameter.Name == "collision_selection")
                        integer = 1;
                    node.Arguments.Add(new TriggerArgumentData
                    {
                        Name = parameter.Name,
                        Value = new TriggerValueRefData
                        {
                            Source = TriggerValueSource.Constant, Type = parameter.Type, IntegerValue = integer, NumberValue = 0.5d,
                            IntegerListValue = parameter.Type == TriggerValueType.IntegerList ? new List<long> { 11, 12, 11 } : new List<long>(),
                        },
                    });
                }
                const string scopeField = "scope_payload_field_id";
                const int targetActorFieldId = 247416154;
                if (name == TriggeringConstants.Actions.SetGameplayVar)
                {
                    node.Arguments.Add(new TriggerArgumentData
                    {
                        Name = scopeField,
                        Value = new TriggerValueRefData
                        {
                            Source = TriggerValueSource.Constant, Type = TriggerValueType.Integer, IntegerValue = targetActorFieldId,
                        },
                    });
                }

                var baseline = TriggerAuthoringValidationContext.Create(module);
                baseline.Types = baselineTypes;
                var expectedBuild = TriggerAuthoringRuntimeExporter.Build(module.Module, baseline);
                var actualBuild = TriggerAuthoringRuntimeExporter.Build(module.Module, TriggerAuthoringValidationContext.Create(module));
                Assert.That(expectedBuild.Success, Is.True, expectedBuild.BuildMessage());
                Assert.That(actualBuild.Success, Is.True, actualBuild.BuildMessage());
                var json = TriggerAuthoringRuntimeExporter.Serialize(actualBuild.Database);
                Assert.That(json, Is.EqualTo(TriggerAuthoringRuntimeExporter.Serialize(expectedBuild.Database)));

                var loaded = new TriggerPlanJsonDatabase();
                loaded.LoadFromJson(json, module.Module.ModuleId);
                Assert.That(loaded.TryGetPlanByTriggerId(id, out var plan), Is.True);
                ActionCallPlan call;
                if (name == TriggeringConstants.Actions.ExecuteTrigger)
                {
                    Assert.That(loaded.TryGetExecutionRootByTriggerId(id, out var root), Is.True);
                    Assert.That(root, Is.TypeOf<ActionCallTriggerPlanExecutable>());
                    call = ((ActionCallTriggerPlanExecutable)root).Action;
                    Assert.That(call.Args["trigger_id"].Ref.ConstValue, Is.EqualTo((double)targetTriggerId));
                }
                else call = plan.Actions.Single();
                if (name == TriggeringConstants.Actions.SetGameplayVar)
                {
                    Assert.That(call.Args[scopeField].Ref.Kind, Is.EqualTo(ENumericValueRefKind.Const));
                    Assert.That(call.Args[scopeField].Ref.ConstValue, Is.EqualTo((double)targetActorFieldId));
                }
                var actionId = TriggeringConstants.GetActionId(name);
                Assert.That(call.Id, Is.EqualTo(actionId));
                var actions = RegisterActions(MobaGeneratedPlanActionManifest.CreateDescriptors().Where(descriptor => descriptor.ActionName == name));
                Assert.That(actions.TryGet<NamedAction0<object, object, IWorldResolver>>(actionId, out _, out _), Is.True);
                Assert.That(ActionSchemaRegistry.TryGet(actionId, out var schema), Is.True);
                Assert.That(schema.TryValidateArgs(call.Args.ToArray(), out var error), Is.True, error);
                if (name == TriggeringConstants.Actions.Jump)
                {
                    var parsed = JumpSchema.Instance.ParseArgs(call.Args.ToDictionary(pair => pair.Key, pair => pair.Value), default);
                    Assert.That((parsed.Height, parsed.DurationMs, parsed.Priority, parsed.ApplyToCaster, parsed.MotionGroupId),
                        Is.EqualTo((0.5f, 0.5f, 2, false, 2)));
                    Assert.That(parsed.LandingTriggerIds, Is.EqualTo(new[] { 11, 12, 11 }));
                }
                if (name == TriggeringConstants.Actions.Dash)
                {
                    var parsed = DashSchema.Instance.ParseArgs(call.Args.ToDictionary(pair => pair.Key, pair => pair.Value), default);
                    Assert.That((parsed.Speed, parsed.DurationMs, parsed.Priority, parsed.CollisionSelection), Is.EqualTo((0.5f, 0.5f, 2, 1)));
                }
                if (name == TriggeringConstants.Actions.Pull)
                {
                    var parsed = PullSchema.Instance.ParseArgs(call.Args.ToDictionary(pair => pair.Key, pair => pair.Value), default);
                    Assert.That((parsed.OriginSource, parsed.DistanceScaleReference, parsed.DistanceScaleNear, parsed.DistanceScaleFar),
                        Is.EqualTo((MobaMotionOriginSource.ContextPoint, 0.5f, 0.5f, 0.5f)));
                    Assert.That(parsed.TargetRequest.SourceCode, Is.EqualTo(MobaActionTargetSourceCode.ExplicitActor));
                    Assert.That(parsed.TargetRequest.TargetActorId, Is.EqualTo(2));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(module);
            }
        }

        [Test]
        public void PayloadFieldIdOptions_KeepSubscriptionAndDirectContractsSeparate()
        {
            var project = LoadProject();
            var context = new TriggerAuthoringValueRefEditorContext
            {
                Project = project,
                Events = TriggerEventDescriptorCatalog.FromProject(project),
                Trigger = new TriggerDefinitionData { EntryMode = TriggerEntryMode.Event, Event = GameplayTriggerEvents.Started },
            };
            Assert.That(context.ResolveFieldIds().Select(field => field.Path), Does.Contain(GameplayTriggerEvents.FrameIndexField));
            Assert.That(context.ResolveFieldIds().Select(field => field.Path), Does.Not.Contain(GameplayTriggerEvents.ScoreField));
            Assert.That(TriggerAuthoringValueRefEditor.CollectPathOptions(TriggerValueSource.Payload,
                TriggerValueType.Integer, TriggerParameterAccess.Read, context), Is.Not.Empty);
            Assert.That(TriggerAuthoringValueRefEditor.CollectExpressionReferences(context).Any(reference =>
                reference.Expression.StartsWith("payload.", StringComparison.Ordinal)), Is.True);
            context.Trigger.Event = "gameplay.unpublished_test_event";
            Assert.That(context.ResolveFieldIds(), Is.Empty);

            foreach (var eventName in new[] { "summon.spawn", "summon.spawn.owner.1234" })
            {
                context.Trigger.Event = eventName;
                Assert.That(context.ResolveEventDefinition().PayloadFields.Select(field => field.Path), Is.EquivalentTo(
                    new[] { "summon_actor_id", "summon_id", "owner_actor_id", "root_owner_actor_id", "reason" }));
                Assert.That(context.ResolveFieldIds(), Is.Empty);
            }

            context.Trigger.Event = "area.cross";
            Assert.That(context.ResolveEventDefinition().PayloadFields.Select(field => field.Path), Is.EquivalentTo(
                new[] { "crossing_direction" }));
            Assert.That(context.ResolveFieldIds(), Is.Empty);

            context.Trigger.EntryMode = TriggerEntryMode.Callable;
            context.Trigger.Event = GameplayTriggerEvents.Started;
            Assert.That(context.ResolveEventDefinition(), Is.Null);
            Assert.That(TriggerAuthoringValueRefEditor.CollectPathOptions(TriggerValueSource.Payload,
                TriggerValueType.Integer, TriggerParameterAccess.Read, context), Is.Empty);
            Assert.That(TriggerAuthoringValueRefEditor.CollectExpressionReferences(context).Any(reference =>
                reference.Expression.StartsWith("payload.", StringComparison.Ordinal)), Is.False);
            Assert.That(context.ResolveFieldIds(), Is.Empty);
            var direct = MobaTriggerAuthoringExtension.BuffRemoveFieldIds;
            context.DirectFieldIdContracts = new[] { direct, direct };
            Assert.That(context.ResolveFieldIds().Single().Id, Is.EqualTo(247416154));
            context.DirectFieldIdContracts = new[] { direct, null };
            Assert.That(context.ResolveFieldIds(), Is.Empty);
            context.DirectFieldIdContracts = new[] { direct, new[]
            {
                new TriggerAuthoringPayloadFieldId(direct[0].Path, "不兼容语义"),
            } };
            Assert.That(context.ResolveFieldIds(), Is.Empty);
        }

        [Test]
        public void PayloadFieldIdOptions_FilterEachEntryByActualReadKindAndPayloadType()
        {
            var integer = new TriggerAuthoringPayloadFieldId("scope", "测试作用域", true, typeof(DamageResult));
            var number = new TriggerAuthoringPayloadFieldId("scope", "测试作用域", false, typeof(ProjectileHitArgs));
            var parameter = new TriggerParameterDescriptor("field", TriggerValueType.Integer);
            var contracts = new[] { new[] { integer }, new[] { number } };
            Assert.That(TriggerAuthoringPayloadFieldId.Intersect(contracts, parameter), Is.Empty);
            parameter.PayloadFieldReadType = TriggerValueType.Number;
            Assert.That(TriggerAuthoringPayloadFieldId.Intersect(contracts, parameter).Single().Path, Is.EqualTo("scope"));
            parameter.PayloadFieldReadOn = typeof(DamageResult);
            Assert.That(TriggerAuthoringPayloadFieldId.Intersect(contracts, parameter), Is.Empty);
            Assert.That(TriggerAuthoringPayloadFieldId.Intersect(new[] { new[] { integer } }, parameter), Has.Length.EqualTo(1));
        }

        [Test]
        public void BuffRemoveFieldIds_MatchPublishedCallerAndReadTheStageTarget()
        {
            var project = LoadProject();
            var types = new TriggerTypeDescriptorCatalog();
            new MobaTriggerAuthoringExtension().Register(new TriggerAuthoringExtensionContext(project, types, null, null, null));
            Assert.That(types.TryGet(TriggerNodeKind.Action, TriggeringConstants.Actions.SetGameplayVar, out var action), Is.True);
            var descriptor = action.Parameters.Single(field => field.Name == "scope_payload_field_id");
            Assert.That(descriptor.SemanticId, Is.EqualTo(TriggerAuthoringSemanticIds.PayloadFieldId));
            Assert.That(descriptor.Required, Is.False);

            const int buffId = 32010404;
            const int ruleId = 30010420;
            var index = new BattleTriggerAnalysisIndex();
            index.LoadReferences(MobaExplainWorkbenchTools.ReadPublishedConfig());
            var references = index.References(ruleId);
            var contracts = MobaWorkbookTriggerPicker.ResolveBuffRemoveContracts(references, buffId);
            var field = TriggerAuthoringPayloadFieldId.Intersect(contracts).Single();
            Assert.That(field.Id, Is.EqualTo(247416154));
            Assert.That(MobaGeneratedPayloadAccessorManifest.TryGetFields(typeof(BuffTriggerContext), out var fields), Is.True);
            var declared = fields.Single();
            Assert.That(declared.Id, Is.EqualTo(field.Id));
            Assert.That(declared.SupportsInt, Is.True);
            Assert.That(declared.FieldIdLabel, Is.EqualTo("目标 Actor"));
            Assert.That(references.All(reference => reference.Entry == MobaTriggerEntryKind.BuffStage), Is.True);
            var other = references.Concat(new[] { references[0].Field("OnIntervalEffects") }).ToArray();
            Assert.That(MobaWorkbookTriggerPicker.ResolveBuffRemoveContracts(other, buffId), Is.Null);

            object payload = new BuffTriggerContext { BuffId = buffId, TriggerId = ruleId, TargetActorId = 41, SourceActorId = 12 };
            var accessor = new MobaObjectPayloadAccessor(new AbilityKit.Triggering.Payload.PayloadAccessorRegistry());
            Assert.That(accessor.TryGet(in payload, field.Id, out int target), Is.True);
            Assert.That(target, Is.EqualTo(41));
            Assert.That(accessor.TryGet(in payload, field.Id, out double numericTarget), Is.True);
            Assert.That(numericTarget, Is.EqualTo(41d));
            Assert.That(accessor.TryGet(in payload, MobaBattlePayloadFields.FieldId("source_actor_id"), out double _), Is.False);

            object subscription = new BuffEventArgs { BuffId = buffId, TargetActorId = 41, SourceActorId = 12 };
            Assert.That(MobaGeneratedPayloadAccessorManifest.TryGetFields(typeof(BuffEventArgs), out _), Is.False);
            Assert.That(accessor.TryGet(in subscription, field.Id, out int _), Is.False);
            Assert.That(accessor.TryGet(in subscription, field.Id, out double _), Is.False);
        }

        [TestCase("OnAddEffects")]
        [TestCase("OnRemoveEffects")]
        [TestCase("OnIntervalEffects")]
        public void PayloadReadReview_UsesDeclaredBuffStageContract(string column)
        {
            var location = new BattleTriggerAnalysisIndex.Location(MobaConfigPaths.BuffsFile, 1, "Buff #1", column);
            Assert.That(BattleTriggerAnalysisIndex.ResolvePayloadType(location.Entry, default), Is.EqualTo(typeof(BuffTriggerContext)));
            Assert.That(BattleTriggerAnalysisIndex.ResolvePayloadType(location.Field("TriggerIds").Entry, default), Is.Null);
            var rule = new TriggerDefinitionData
            {
                Id = 17,
                Scope = "global",
                EntryMode = TriggerEntryMode.Callable,
                Actions = new TriggerNodeData { Type = "set_num_var", Arguments = { PayloadRead("value", "target_actor_id") } }
            };
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, new[] { location }, default, diagnostics);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-SUPPORTED").Path, Does.Contain(column));
            Assert.That(diagnostics.Any(item => item.Code == "MOBA-PAYLOAD-UNKNOWN"), Is.False);
            diagnostics.Clear();
            rule.Actions.Arguments[0].Value.Path = "source_actor_id";
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, new[] { location }, default, diagnostics);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-UNREADABLE").Message, Does.Contain("source_actor_id"));
        }

        [TestCase(TriggeringConstants.Actions.AwardTeamKillScore, "key_base_id")]
        [TestCase(TriggeringConstants.Actions.ScheduleHeroRespawn, "delay_ms")]
        public void GeneratedScoringAndRespawnSchemas_PreserveRequiredNumericValidation(string name, string required)
        {
            RegisterActions(MobaGeneratedPlanActionManifest.CreateDescriptors().Where(descriptor => descriptor.ActionName == name));
            Assert.That(ActionSchemaRegistry.TryGet(TriggeringConstants.GetActionId(name), out var schema), Is.True);

            Assert.That(schema.TryValidateArgs(Array.Empty<KeyValuePair<string, ActionArgValue>>(), out var error), Is.False);
            Assert.That(error, Is.EqualTo($"{name} is missing required parameter '{required}'"));

            var text = new KeyValuePair<string, ActionArgValue>(required, ActionArgValue.OfString("1", required));
            Assert.That(schema.TryValidateArgs(new[] { text }, out error), Is.False);
            Assert.That(error, Is.EqualTo($"{name} parameter '{required}' must be numeric"));

            var zero = new KeyValuePair<string, ActionArgValue>(required, ActionArgValue.OfConst(0, required));
            Assert.That(schema.TryValidateArgs(new[] { zero }, out error), Is.True, error);
        }

        [Test]
        public void GeneratedKillScoreSchema_PreservesDefaultsAndFloatPrecision()
        {
            var schema = AwardTeamKillScoreSchema.Instance;
            var args = new Dictionary<string, ActionArgValue>();
            var defaults = schema.ParseArgs(args, default);
            Assert.That((defaults.KeyBaseId, defaults.Points), Is.EqualTo((0, 1d)));

            args["key_base_id"] = ActionArgValue.OfConst(42, "key_base_id");
            args["points"] = ActionArgValue.OfConst(0.1d, "points");
            var explicitValues = schema.ParseArgs(args, default);
            Assert.That((explicitValues.KeyBaseId, explicitValues.Points), Is.EqualTo((42, (double)0.1f)));
        }

        [Test]
        public void GeneratedHeroRespawnSchema_PreservesDefaultsAndExplicitValues()
        {
            var schema = ScheduleHeroRespawnSchema.Instance;
            var args = new Dictionary<string, ActionArgValue>();
            var defaults = schema.ParseArgs(args, default);
            Assert.That((defaults.DelayMilliseconds, defaults.SpawnIndex, defaults.HealthRatio, defaults.MaxRespawns),
                Is.EqualTo((5000, 0, 1f, 0)));

            args["delay_ms"] = ActionArgValue.OfConst(2000, "delay_ms");
            args["spawn_index"] = ActionArgValue.OfConst(2, "spawn_index");
            args["health_ratio"] = ActionArgValue.OfConst(0.75d, "health_ratio");
            args["max_respawns"] = ActionArgValue.OfConst(3, "max_respawns");
            var explicitValues = schema.ParseArgs(args, default);
            Assert.That((explicitValues.DelayMilliseconds, explicitValues.SpawnIndex, explicitValues.HealthRatio, explicitValues.MaxRespawns),
                Is.EqualTo((2000, 2, 0.75f, 3)));
        }

        private static TriggerTypeDescriptor CounterDescriptorBeforeSchemaProjection()
        {
            return new TriggerTypeDescriptor(TriggerNodeKind.Action, TriggeringConstants.Actions.AdvanceGameplayCounter,
                "推进玩法计数器", "Action/Gameplay", 0, 0, true,
                new TriggerParameterDescriptor("key_id", TriggerValueType.Integer),
                new TriggerParameterDescriptor("scope_payload_field_id", TriggerValueType.Integer),
                new TriggerParameterDescriptor("threshold", TriggerValueType.Number),
                new TriggerParameterDescriptor("delta", TriggerValueType.Number, false),
                new TriggerParameterDescriptor("reset_value", TriggerValueType.Number, false),
                new TriggerParameterDescriptor("trigger_id", TriggerValueType.Integer),
                new TriggerParameterDescriptor("hfsm_parameter_id", TriggerValueType.Integer, false),
                new TriggerParameterDescriptor("hfsm_value_scale", TriggerValueType.Number, false),
                new TriggerParameterDescriptor("hfsm_value_offset", TriggerValueType.Number, false),
                new TriggerParameterDescriptor("clear_hfsm_source_on_threshold", TriggerValueType.Boolean, false),
                new TriggerParameterDescriptor("preserve_threshold", TriggerValueType.Boolean, false),
                new TriggerParameterDescriptor("ready_presentation_template_id", TriggerValueType.Integer, false));
        }

        private static TriggerTypeDescriptor BlinkDescriptorBeforeSchemaProjection()
        {
            return new TriggerTypeDescriptor(TriggerNodeKind.Action, TriggeringConstants.Actions.Blink,
                "闪现", "Action/Motion", 0, 0, true,
                new TriggerParameterDescriptor("distance", TriggerValueType.Number, false),
                new TriggerParameterDescriptor("direction_mode", TriggerValueType.Integer, false),
                new TriggerParameterDescriptor("priority", TriggerValueType.Integer, false),
                new TriggerParameterDescriptor("apply_to_caster", TriggerValueType.Boolean, false),
                new TriggerParameterDescriptor("pass_through_walls", TriggerValueType.Boolean, false),
                new TriggerParameterDescriptor("project_to_nearest_free", TriggerValueType.Boolean, false));
        }

        private static TriggerTypeDescriptor HfsmDescriptorBeforeSchemaProjection()
        {
            return new TriggerTypeDescriptor(TriggerNodeKind.Action, TriggeringConstants.Actions.SetHfsmParameter,
                "设置角色 HFSM 参数", "Action/Gameplay", 0, 0, true,
                new TriggerParameterDescriptor("parameter_id", TriggerValueType.Integer),
                new TriggerParameterDescriptor("value", TriggerValueType.Number),
                new TriggerParameterDescriptor("priority", TriggerValueType.Integer, false),
                new TriggerParameterDescriptor("source_id", TriggerValueType.Integer, false));
        }

        [Test]
        public void GeneratedBlinkSchema_PreservesDefaultsAndExistingAliases()
        {
            var schema = BlinkSchema.Instance;
            var args = new Dictionary<string, ActionArgValue>();
            var defaults = schema.ParseArgs(args, default);
            Assert.That((defaults.Distance, defaults.DirectionMode, defaults.Priority, defaults.ApplyToCaster,
                defaults.PassThroughWalls, defaults.ProjectToNearestFree), Is.EqualTo((0f, 0, 15, true, false, false)));

            args["dist"] = ActionArgValue.OfConst(12.5, "dist");
            args["dir_mode"] = ActionArgValue.OfConst(1, "dir_mode");
            args["priority"] = ActionArgValue.OfConst(7, "priority");
            args["applytocaster"] = ActionArgValue.OfConst(0, "applytocaster");
            args["pass_walls"] = ActionArgValue.OfConst(1, "pass_walls");
            args["project_to_nearest_free"] = ActionArgValue.OfConst(1, "project_to_nearest_free");
            Assert.That(schema.TryValidateArgs(args.ToArray(), out var error), Is.True, error);
            var parsed = schema.ParseArgs(args, default);
            Assert.That((parsed.Distance, parsed.DirectionMode, parsed.Priority, parsed.ApplyToCaster,
                parsed.PassThroughWalls, parsed.ProjectToNearestFree), Is.EqualTo((12.5f, 1, 7, false, true, true)));
        }

        private static ActionRegistry RegisterActions(IEnumerable<MobaPlanActionDescriptor> modules)
        {
            var actions = new ActionRegistry();
            foreach (var module in modules)
                module.Module.Register(actions, null);
            return actions;
        }

        private static TriggerAuthoringProjectAsset LoadProject()
        {
            var project = AssetDatabase.LoadAssetAtPath<TriggerAuthoringProjectAsset>(TriggerAuthoringMobaMigration.ProjectAssetPath);
            Assert.That(project, Is.Not.Null);
            return project;
        }
    }
}
