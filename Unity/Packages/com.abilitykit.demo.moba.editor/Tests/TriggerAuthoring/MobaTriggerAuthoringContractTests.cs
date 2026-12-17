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
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Editor.TriggerAuthoring;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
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
                var scope = MobaWorkbookTriggerPicker.ResolveField(table, "TriggerIds")?.Scope;
                Assert.That(scope, Is.EqualTo(TriggerPlanScope.OwnerBound));
                Assert.That(MobaWorkbookTriggerPicker.Matches(scope.Value, listener), Is.True);
                Assert.That(MobaWorkbookTriggerPicker.Matches(scope.Value, callback), Is.False);
                var ownerWithoutEvent = new TriggerPlanJsonDatabase.Record(19, null, 0, TriggerPlanScope.OwnerBound, default);
                Assert.That(MobaWorkbookTriggerPicker.Matches(scope.Value, ownerWithoutEvent), Is.False);
            }
            foreach (var column in new[] { "OnAddEffects", "OnRemoveEffects", "OnIntervalEffects" })
            {
                var scope = MobaWorkbookTriggerPicker.ResolveField("buffs", column)?.Scope;
                Assert.That(scope, Is.EqualTo(TriggerPlanScope.Global));
                Assert.That(MobaWorkbookTriggerPicker.Matches(scope.Value, callback), Is.True);
                Assert.That(MobaWorkbookTriggerPicker.Matches(scope.Value, listener), Is.False);
                var globalEvent = new TriggerPlanJsonDatabase.Record(19, listener.EventName, listener.EventId, TriggerPlanScope.Global, default);
                Assert.That(MobaWorkbookTriggerPicker.Matches(scope.Value, globalEvent), Is.True);
            }
            Assert.That(MobaWorkbookTriggerPicker.ResolveField("buff_hud_templates", "TriggerIds"), Is.Null);
        }

        [TestCase("", 23, true, "23")]
        [TestCase("17, 19", 23, true, "17, 19,23")]
        [TestCase("17, 19", 19, false, "17, 19")]
        [TestCase("17,", 19, false, "17,")]
        public void WorkbookTriggerChoices_AppendOnlyToValidDraftLists(string text, int id, bool appended, string expected)
        {
            var binding = MobaWorkbookTriggerPicker.ResolveField("buffs", "OnAddEffects").Value;
            Assert.That(MobaWorkbookTriggerPicker.TryApply(binding, text, id, out var value), Is.EqualTo(appended));
            Assert.That(value, Is.EqualTo(expected));
        }

        [TestCase("OnAddEffects", "Add", 30040000, 30040021)]
        [TestCase("OnRemoveEffects", "Remove", 32010404, 30010420)]
        [TestCase("OnIntervalEffects", "Interval", 10020301, 10020311)]
        public void BuffStageReferenceCheck_ReportsPublishedEntryContract(string column, string stage, int buffId, int id)
        {
            var binding = MobaWorkbookTriggerPicker.ResolveField("buffs", column).Value;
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
            Assert.That(MobaWorkbookTriggerPicker.DescribeBuffStageReference(binding, id, callable, false).Severity, Is.EqualTo(MessageType.Info));
            var eventCheck = MobaWorkbookTriggerPicker.DescribeBuffStageReference(binding, globalEvent.TriggerId, globalEvent, false);
            Assert.That(eventCheck.Severity, Is.EqualTo(MessageType.Warning));
            Assert.That(eventCheck.Message, Does.Contain("不使用订阅载荷"));
            Assert.That(MobaWorkbookTriggerPicker.DescribeBuffStageReference(binding, listener.TriggerId, listener, false).Message, Does.Contain("OwnerBound"));
            Assert.That(MobaWorkbookTriggerPicker.DescribeBuffStageReference(binding, id, callable, true).Message, Does.Contain("重复"));
            Assert.That(MobaWorkbookTriggerPicker.DescribeBuffStageReference(binding, id, default, false).Message, Does.Contain("找不到"));
            Assert.That(MobaWorkbookTriggerPicker.DescribeBuffStageReference(binding, 0, default, false).Message, Does.Contain("正整数"));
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
            var binding = MobaWorkbookTriggerPicker.ResolveField(table, column);
            Assert.That(binding.HasValue, Is.True);
            Assert.That(binding.Value.Scope, Is.EqualTo(TriggerPlanScope.Global));
            Assert.That(binding.Value.StagePayload, Does.Contain(payload).And.Contain(detail));
        }

        [TestCase("projectiles", "OnHitTriggerIds")]
        [TestCase("projectiles", "OnTickTriggerIds")]
        [TestCase("aoes", "OnExpireTriggerIds")]
        public void StageReferenceChoices_DoNotOfferFieldsOutsideProduction(string table, string column) =>
            Assert.That(MobaWorkbookTriggerPicker.ResolveField(table, column), Is.Null);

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
                if (location.Entry == BattleTriggerAnalysisIndex.EntryKind.SkillRulePlan)
                {
                    var content = new MobaExplainPublishedContent();
                    content.Refresh();
                    var rule = MobaSkillFlowWorkbench.DescribeTrigger(content, MobaSkillFlowWorkbench.ReadStageTriggerSources(), triggerId, false);
                    Assert.That(rule.Warning, Is.Null);
                    Assert.That(rule.Rule, Does.EndWith("ability/rules/release/skill_release_default.json"));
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
            var entry = BattleTriggerAnalysisIndex.TableEntry("passive_skills", "TriggerIds");
            var unknownEvent = new TriggerPlanJsonDatabase.Record(17, "unknown.test", 42, TriggerPlanScope.OwnerBound, default);
            var wrongScope = new TriggerPlanJsonDatabase.Record(17, "damage.apply.after", 42, TriggerPlanScope.Global, default);
            Assert.That(BattleTriggerAnalysisIndex.ResolvePayloadType(entry, default), Is.Null);
            Assert.That(BattleTriggerAnalysisIndex.ResolvePayloadType(entry, unknownEvent), Is.Null);
            Assert.That(BattleTriggerAnalysisIndex.ResolvePayloadType(entry, wrongScope), Is.Null);

            var unsupported = BattleTriggerAnalysisIndex.TableEntry("buffs", "OnRemoveEffects");
            Assert.That(unsupported, Is.EqualTo(BattleTriggerAnalysisIndex.EntryKind.Unknown));
            Assert.That(BattleTriggerAnalysisIndex.DescribeEntry(unsupported, wrongScope), Does.Contain("载荷类型未知"));
            Assert.That(BattleTriggerAnalysisIndex.ResolvePayloadType(BattleTriggerAnalysisIndex.EntryKind.ProjectileHit, wrongScope),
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
            var findings = unsupported.Review.Where(item => item.Code == "MOBA-PAYLOAD-UNREADABLE").ToArray();
            Assert.That(findings.Select(item => item.Path), Is.EqualTo(new[] { "条件 / compare / left", "动作 / set_gameplay_var / value" }));
            Assert.That(findings.All(item => item.Message.Contains(payloadType.Name) && item.Message.Contains(unreadableField)), Is.True);
        }

        [Test]
        public void TimelineEffectPayload_UsesSkillFieldsThroughEffectWrapper()
        {
            var context = new SkillPipelineContext();
            var request = new SkillCastRequest(71, 1, 2, 3, default, default, null, null, null, null);
            context.Initialize(null, in request);
            object payload = EffectContextWrapper.Wrap(context);
            var accessor = new SkillPipelineContextObjectPayloadAccessor(new SkillPipelineContextPayloadAccessor((IWorldResolver)null));
            Assert.That(payload, Is.TypeOf<EffectContextWrapper>());
            Assert.That(accessor.TryGet(in payload, SkillRulePayloadFields.FieldId("skill.id"), out double skillId), Is.True);
            Assert.That(skillId, Is.EqualTo(71));
            Assert.That(accessor.TryGet(in payload, SkillRulePayloadFields.FieldId("damage_value"), out double _), Is.False);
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
                Is.EqualTo(Enumerable.Repeat(BattleTriggerAnalysisIndex.EntryKind.Unknown, 4)));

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
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-UNREADABLE").Message, Does.Contain("window.elapsed_ms"));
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

        [TestCase("projectiles", "OnHitTriggerIds", typeof(ProjectileHitArgs))]
        [TestCase("projectiles", "OnTickTriggerIds", typeof(ProjectileEventArgs))]
        [TestCase("aoes", "OnDelayTriggerIds", typeof(AreaEventArgs))]
        [TestCase("aoes", "OnEnterTriggerIds", typeof(AreaEventArgs))]
        [TestCase("aoes", "OnExitTriggerIds", typeof(AreaEventArgs))]
        [TestCase("aoes", "OnIntervalTriggerIds", typeof(AreaEventArgs))]
        [TestCase("aoes", "OnExpireTriggerIds", null)]
        public void StageReferences_ResolvePayloadFromActualCallPath(string table, string field, Type payloadType)
        {
            var entry = BattleTriggerAnalysisIndex.TableEntry(table, field);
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
                    new TriggerArgumentData { Name = "scope_payload_field_id", Value = new TriggerValueRefData { IntegerValue = 247416154 } }
                }
            });
            var locations = new[]
            {
                new BattleTriggerAnalysisIndex.Location("projectiles", 1, "投射物", "OnHitEffectId"),
                new BattleTriggerAnalysisIndex.Location("buffs", 2, "Buff", "OnRemoveEffects")
            };
            var diagnostics = new List<TriggerAuthoringDiagnostic>();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, locations, default, diagnostics);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-UNREADABLE").Path, Does.Contain("否则[1]"));
            Assert.That(diagnostics.Count(item => item.Code == "MOBA-PAYLOAD-UNKNOWN"), Is.EqualTo(2));
            Assert.That(diagnostics.Any(item => item.Code == "MOBA-PAYLOAD-SUPPORTED"), Is.False);

            diagnostics.Clear();
            MobaTriggerAuthoringExtension.ReviewPayloadReads(rule, Array.Empty<BattleTriggerAnalysisIndex.Location>(), default, diagnostics);
            Assert.That(diagnostics.Single(item => item.Code == "MOBA-PAYLOAD-UNKNOWN").Message, Does.Contain("没有可核对"));
        }

        private static TriggerArgumentData PayloadRead(string name, string path) => new TriggerArgumentData
        {
            Name = name,
            Value = new TriggerValueRefData { Source = TriggerValueSource.Payload, Type = TriggerValueType.Number, Path = path }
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
            harness.TriggerPlans.MergeFrom(skillPlans, replaceExisting: true);
            harness.TriggerPlans.MergeFrom(passivePlans, replaceExisting: true);
            harness.TriggerPlans.ConfigureOwnerBlackboards(harness.World.Services.Resolve<IOwnerBlackboardStore>(), releaseExisting: true);
            var subscriptions = harness.World.Services.Resolve<MobaTriggerPlanSubscriptionService>();
            var ownerKeys = new List<long>();
            subscriptions.CopyActiveOwnerKeys(ownerKeys);
            Assert.That(ownerKeys, Is.Empty, "Install the draft before any owner registrations are active.");
            subscriptions.OnInit(harness.World.Services);
            harness.EnterGameAndWarmup(reason: "Veigar Trigger Authoring draft");

            var caster = harness.AssertPlayerActorBound();
            var target = HeroSkillHeadlessContract.SpawnEnemyHero(harness, x: 0f, z: 4f);
            var hpBefore = harness.GetActorHp(target);
            Assert.That(harness.HasActorBuff(caster, growthBuffId), Is.False);
            var hits = new List<DamageType>();
            var events = harness.World.Services.Resolve<IEventBus>();
            using var damageSubscription = events.Subscribe(
                new EventKey<DamageResult>(TriggeringIdUtil.GetEventEid(DamagePipelineEvents.AfterApply)),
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
                var binding = MobaWorkbookTriggerPicker.ResolveField(projectileTable, column).Value;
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

        [Test]
        public void GeneratedEvents_AgreeWithProjectExtensionAndRuntimeResolution()
        {
            var project = LoadProject();
            var declarations = typeof(MobaTriggerEventCatalog).Assembly.GetTypes()
                .SelectMany(type => type.GetCustomAttributes<MobaTriggerEventAttribute>(inherit: false))
                .ToArray();
            Assert.That(declarations, Is.Not.Empty);
            var registry = new MobaEventSubscriptionRegistry();
            Assert.That(MobaGeneratedEventMappingManifest.Register(registry), Is.EqualTo(declarations.Length));

            var editorEvents = TriggerAuthoringExtensionRegistry.GetEvents(project);
            var generatedEvents = declarations.Select(declaration => (
                declaration.EventIdOrPrefix,
                declaration.IsPrefix ? TriggerEventMatchMode.Prefix : TriggerEventMatchMode.Exact,
                declaration.ArgsType.FullName)).ToArray();
            var editorKeys = editorEvents.Select(definition => (definition.Id, definition.MatchMode, definition.PayloadType)).ToArray();
            Assert.That(editorKeys, Is.EquivalentTo(generatedEvents));

            var projectEvents = TriggerEventDescriptorCatalog.FromProject(project);
            foreach (var declaration in declarations)
            {
                var eventName = declaration.IsPrefix
                    ? declaration.EventIdOrPrefix + "__mapping_contract__"
                    : declaration.EventIdOrPrefix;
                Assert.That(registry.TryGetArgsType(eventName, out var argsType), Is.True, eventName);
                Assert.That(argsType, Is.EqualTo(declaration.ArgsType), eventName);
                Assert.That(projectEvents.TryResolve(eventName, out _), Is.True, eventName);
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
            var problems = new List<string>();
            foreach (var descriptor in authored)
            {
                var name = descriptor.Type;
                var actionId = TriggeringConstants.GetActionId(name);
                if (!projectTypes.TryGet(TriggerNodeKind.Action, name, out var visible) || !visible.RuntimeSupported)
                    problems.Add($"{name}: production project descriptor missing");
                if (!moduleNames.Contains(name))
                    problems.Add($"{name}: generated action module missing");
                if (!actions.TryGet<NamedAction0<object, object, IWorldResolver>>(actionId, out _, out _))
                    problems.Add($"{name}: runtime action handler missing");
                if (!ActionSchemaRegistry.TryGet(actionId, out var schema) || !schema.ActionId.Equals(actionId))
                    problems.Add($"{name}: runtime action schema missing or has a different ID");
            }

            foreach (var module in modules)
            {
                var name = module.ActionName;
                if (name == TriggeringConstants.Actions.DebugLog ||
                    !ActionSchemaRegistry.TryGet(TriggeringConstants.GetActionId(name), out var schema) ||
                    schema.ArgsType.GetCustomAttribute<GenerateMobaPlanActionSchemaAttribute>() == null)
                    continue;

                var fields = schema.ArgsType.GetConstructors().Single().GetParameters()
                    .Select(parameter => parameter.GetCustomAttribute<MobaPlanActionArgAttribute>()).ToArray();
                if (fields.Any(field => field.Kind == MobaPlanActionArgKind.Enum))
                    continue;

                if (!mobaTypes.TryGet(TriggerNodeKind.Action, name, out var descriptor))
                {
                    problems.Add($"{name}: generated scalar action has no explicit MOBA authoring registration");
                    continue;
                }

                var canonical = fields.ToDictionary(field => field.Aliases.First(alias => !string.IsNullOrWhiteSpace(alias)),
                    field => field.Required, StringComparer.Ordinal);
                var visibleFields = descriptor.Parameters.ToDictionary(field => field.Name, field => field.Required, StringComparer.Ordinal);
                if (visibleFields.Any(field => !canonical.TryGetValue(field.Key, out var required) || required != field.Value) ||
                    canonical.Any(field => field.Value && !visibleFields.ContainsKey(field.Key)))
                    problems.Add($"{name}: authoring fields differ from the generated schema's canonical names or required flags");
            }

            Assert.That(problems, Is.Empty, string.Join(Environment.NewLine, problems));
        }

        [TestCase("owner_matches_payload_source")]
        [TestCase("owner_matches_payload_target")]
        [TestCase("owner_same_team_as_payload_source")]
        [TestCase("owner_enemy_to_payload_target")]
        [TestCase("target_is_flying_projectile")]
        public void ParameterlessCondition_ExportsExistingFunctionAndBindsDeterministicHandler(string type)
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
                Assert.That(predicate.FunctionId, Is.EqualTo(StableStringId.Get("predicate:" + type)));
                Assert.That(predicate.FunctionArity, Is.EqualTo(2));
                Assert.That(predicate.Left.Kind, Is.EqualTo("Const"));
                Assert.That(predicate.Left.ConstValue, Is.Zero);
                Assert.That(predicate.Right.Kind, Is.EqualTo("Const"));
                Assert.That(predicate.Right.ConstValue, Is.Zero);

                var functions = new FunctionRegistry();
                MobaPlanPredicateFunctions.Register(functions);
                Assert.That(functions.TryGet<Predicate2<object, IWorldResolver>>(
                    new FunctionId(predicate.FunctionId), out _, out var deterministic), Is.True);
                Assert.That(deterministic, Is.True);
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
                var semantic = query ? MobaTriggerAuthoringExtension.SearchQuerySemanticId : MobaTriggerAuthoringExtension.TagRuleGroupSemanticId;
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
                Assert.That(predicate.FunctionId, Is.EqualTo((query ? MobaPlanPredicateFunctions.HasQueryTargetFunctionId :
                    MobaPlanPredicateFunctions.SourceTargetTagRulesFunctionId).Value));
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
            });
        }

        [TestCase(null, 0, 0, false, null)]
        [TestCase(null, 1, 1, true, null)]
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
                Assert.That(descriptor.Parameters[0].SemanticId, Is.EqualTo(MobaTriggerAuthoringExtension.BuffSemanticId));
                Assert.That(descriptor.Parameters[3].Fields.Select(field => field.Name), Is.EqualTo(new[] { "check_stack", "target_mode" }));
                Assert.That(descriptor.Parameters[4].Fields.Select(field => field.Name), Is.EqualTo(new[] { "mode", "target_mode" }));
                foreach (var field in new[] { descriptor.Parameters[2], descriptor.Parameters[3].Fields[1],
                             descriptor.Parameters[4].Fields[0], descriptor.Parameters[4].Fields[1] })
                    Assert.That(field.Options.Select(option => option.Value), Is.EqualTo(new[] { 0L, 1L }));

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
                Assert.That((predicate.Left.Kind, predicate.Left.ConstValue), Is.EqualTo(("Const", (double)(buffId + (firstBuffPath ?? 0)))));
                Assert.That((predicate.Right.Kind, predicate.Right.ConstValue), Is.EqualTo(("Const", checkStack ? 1d : 0d)));
            });

            TriggerArgumentData Mode(string name, int path) => path == firstModePath
                ? diagnosticCode == null ? ConditionInteger(name, mode) : ConditionPayload(name, TriggerValueType.Integer)
                : ConditionInteger(name, mode == 0 ? 1 : 0);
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
                Assert.That(descriptor.Parameters[1].Options.Select(option => option.Value), Is.EqualTo(new[] { 0L, 1L }));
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
                var compile = TriggerAuthoringRuntimeExporter.Build(module, context);
                Assert.That(compile.Success, Is.True, compile.BuildMessage());
                var predicate = compile.Database.Triggers.Single().Predicate.Nodes.Single();
                Assert.That(predicate.Kind, Is.EqualTo("Function"));
                Assert.That(predicate.FunctionArity, Is.EqualTo(2));
                Assert.That(predicate.FunctionId, Is.EqualTo((participant == 0
                    ? MobaPlanPredicateFunctions.PayloadActorTypeFunctionId
                    : MobaPlanPredicateFunctions.PayloadSourceActorTypeFunctionId).Value));
                Assert.That((predicate.Left.Kind, predicate.Left.ConstValue), Is.EqualTo(("Const", (double)mainType)));
                Assert.That((predicate.Right.Kind, predicate.Right.ConstValue), Is.EqualTo(("Const", (double)(subType ?? 0))));
            });
        }

        [TestCase("participant", null, false)]
        [TestCase("participant", 2d, false)]
        [TestCase("participant", 0.5d, false)]
        [TestCase("main_type", null, false)]
        [TestCase("main_type", 0d, false)]
        [TestCase("main_type", 6d, false)]
        [TestCase("main_type", 1.5d, false)]
        [TestCase("unit_sub_type", 0d, false)]
        [TestCase("unit_sub_type", 8d, false)]
        [TestCase("unit_sub_type", 1.5d, false)]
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
                var prevalidated = TriggerAuthoringRuntimeExporter.BuildPrevalidated(module, context, Array.Empty<TriggerAuthoringDiagnostic>());
                Assert.That(prevalidated.Success, Is.False);
                var diagnostics = prevalidated.Diagnostics.Where(item => item.Code == "TRG2027").ToArray();
                Assert.That(diagnostics.Length, Is.EqualTo(1), prevalidated.BuildMessage());
                Assert.That(diagnostics[0].Path, Does.EndWith(".arguments"));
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
        public void GeneratedActionAuthoringCatalog_ContainsOptedInActionsOnly()
        {
            var names = MobaGeneratedPlanActionAuthoringCatalog.Enumerate().Select(entry => entry.Name).ToArray();
            Assert.That(names, Does.Contain(TriggeringConstants.Actions.AddGameplayVar));
            Assert.That(names, Does.Contain(TriggeringConstants.Actions.Blink));
            Assert.That(names, Does.Contain(TriggeringConstants.Actions.ScheduleHeroRespawn));
            Assert.That(names, Does.Not.Contain(TriggeringConstants.Actions.DebugLog));
            Assert.That(names, Is.Unique);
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
        [TestCase(TriggeringConstants.Actions.SetHfsmParameter, null)]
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
            if (name == TriggeringConstants.Actions.SetHfsmParameter)
                baselineTypes.Register(HfsmDescriptorBeforeSchemaProjection());
            Assert.That(baselineTypes.TryGet(TriggerNodeKind.Action, name, out var expected), Is.True);
            Assert.That(actual.DisplayName, Is.EqualTo(mobaDisplayName ?? expected.DisplayName));
            Assert.That(actual.Category, Is.EqualTo(expected.Category));
            var previousFields = actual.Parameters.Where(parameter => parameter.SemanticId != TriggerAuthoringPayloadFieldId.SemanticId);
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
                foreach (var parameter in expected.Parameters)
                {
                    node.Arguments.Add(new TriggerArgumentData
                    {
                        Name = parameter.Name,
                        Value = new TriggerValueRefData
                        {
                            Source = TriggerValueSource.Constant, Type = parameter.Type, IntegerValue = 2, NumberValue = 0.5d,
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
                var call = plan.Actions.Single();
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
            context.Trigger.Event = "gameplay.unpublished_test_event";
            Assert.That(context.ResolveFieldIds(), Is.Empty);

            context.Trigger.EntryMode = TriggerEntryMode.Callable;
            context.Trigger.Event = GameplayTriggerEvents.Started;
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
        public void BuffRemoveFieldIds_MatchPublishedCallerAndReadTheStageTarget()
        {
            var project = LoadProject();
            var types = new TriggerTypeDescriptorCatalog();
            new MobaTriggerAuthoringExtension().Register(new TriggerAuthoringExtensionContext(project, types, null, null, null));
            Assert.That(types.TryGet(TriggerNodeKind.Action, TriggeringConstants.Actions.SetGameplayVar, out var action), Is.True);
            var descriptor = action.Parameters.Single(field => field.Name == "scope_payload_field_id");
            Assert.That(descriptor.SemanticId, Is.EqualTo(TriggerAuthoringPayloadFieldId.SemanticId));
            Assert.That(descriptor.Required, Is.False);

            const int buffId = 32010404;
            const int ruleId = 30010420;
            var index = new BattleTriggerAnalysisIndex();
            index.LoadReferences(MobaExplainWorkbenchTools.ReadPublishedConfig());
            var references = index.References(ruleId);
            var contracts = MobaWorkbookTriggerPicker.ResolveBuffRemoveContracts(references, buffId);
            var field = TriggerAuthoringPayloadFieldId.Intersect(contracts).Single();
            Assert.That(field.Id, Is.EqualTo(247416154));
            var other = references.Concat(new[] { references[0].Field("OnIntervalEffects") }).ToArray();
            Assert.That(MobaWorkbookTriggerPicker.ResolveBuffRemoveContracts(other, buffId), Is.Null);

            object payload = new BuffTriggerContext { BuffId = buffId, TriggerId = ruleId, TargetActorId = 41, SourceActorId = 12 };
            var accessor = new SkillPipelineContextObjectPayloadAccessor(null);
            Assert.That(accessor.TryGet(in payload, field.Id, out int target), Is.True);
            Assert.That(target, Is.EqualTo(41));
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

        [TestCase("unknown", false, "unknown hidden fields")]
        [TestCase("key_id", false, "cannot hide required field")]
        [TestCase("delta", true, "duplicate hidden field")]
        [TestCase("", false, "empty or duplicate hidden field")]
        public void SchemaBackedAction_RejectsInvalidHiddenFields(string field, bool duplicate, string diagnostic)
        {
            var fields = duplicate ? new[] { field, field } : new[] { field };
            var error = Assert.Throws<InvalidOperationException>(() => MobaTriggerAuthoringExtension.ActionFromSchema(
                AddGameplayVarSchema.Instance, "增加玩法变量", "Action/Gameplay", hiddenOptionalFields: fields));
            Assert.That(error.Message, Does.Contain(TriggeringConstants.Actions.AddGameplayVar).And.Contain(diagnostic));
        }

        [Test]
        public void SchemaBackedAction_RejectsSortingAgainstHiddenFields()
        {
            var error = Assert.Throws<InvalidOperationException>(() => MobaTriggerAuthoringExtension.ActionFromSchema(
                SetHfsmParameterSchema.Instance, "设置角色 HFSM 参数", "Action/Gameplay",
                displayAfter: "toggle", displayFields: new[] { "value" }, hiddenOptionalFields: new[] { "toggle" }));
            Assert.That(error.Message, Does.Contain("unknown display anchor 'toggle'"));
        }

        [TestCase("missing", "delta", false, "unknown display anchor")]
        [TestCase("key_id", "missing", false, "display field")]
        [TestCase("key_id", "delta", true, "display field")]
        [TestCase("key_id", "key_id", false, "display field")]
        public void SchemaBackedAction_RejectsInvalidDisplayOrder(string anchor, string field, bool duplicate, string diagnostic)
        {
            var fields = duplicate ? new[] { field, field } : new[] { field };
            var error = Assert.Throws<InvalidOperationException>(() => MobaTriggerAuthoringExtension.ActionFromSchema(
                AddGameplayVarSchema.Instance, "增加玩法变量", "Action/Gameplay", displayAfter: anchor, displayFields: fields));
            Assert.That(error.Message, Does.Contain(TriggeringConstants.Actions.AddGameplayVar).And.Contain(diagnostic));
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
