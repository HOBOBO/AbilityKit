using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AbilityKit.Ability.Config;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.BattleScenario;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share.Config;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using Definition = AbilityKit.Demo.Moba.Diagnostics.BattleDiagnosticDefinitionKind;
using EventKind = AbilityKit.Demo.Moba.Diagnostics.BattleDiagnosticEventKind;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario.Tests
{
    /// <summary>
    /// 覆盖工作台从英雄浏览到编辑溯源及只读校验的流程。
    /// </summary>
    public sealed class MobaExplainWorkbenchTests
    {
        [Test]
        public void PreviewObservation_SameFrameAndTemplateAreNotAttribution()
        {
            var scope = new BattleDiagnosticSessionScope("case", "world", 1);
            var otherScope = new BattleDiagnosticSessionScope("other", "world", 1);
            var events = new[]
            {
                Event(scope, 1, EventKind.BuffAdded, 7, 11, 31),
                Event(scope, 2, EventKind.SkillRuntimeStarted, 31, 11, 31),
                Event(scope, 3, EventKind.BuffAdded, 7, 11, 31),
                Event(scope, 4, EventKind.BuffAdded, 7, 12, 31),
                Event(otherScope, 5, EventKind.BuffAdded, 7, 11, 31),
                Event(scope, 6, EventKind.BuffRemoved, 7, 11, 0),
                Event(scope, 7, EventKind.AreaSpawned, 7, 11, 31),
                Event(scope, 8, EventKind.BuffAdded, 7, 11, 31, actorGeneration: 2)
            };
            var keys = new HashSet<(Definition, int)> { (Definition.Buff, 7) };
            var rows = MobaExplainPreviewSection.SelectRows(events, 31, false, keys, 10).ToArray();
            Assert.That(rows.Select(row => row.Event.Sequence), Is.EqualTo(new long[] { 1, 3, 4, 5, 6, 8 }));
            Assert.That(rows.Where(row => row.Attributed).Select(row => row.Event.Sequence), Is.EqualTo(new long[] { 3 }));
            Assert.That(MobaExplainPreviewSection.SelectRows(events, 31, true, keys, 10).Any(row => row.Attributed), Is.False);
            Assert.That(MobaExplainPreviewSection.SelectRows(events, 31, false, keys, 9), Is.Empty);
            var ambiguous = events.Append(Event(scope, 9, EventKind.SkillRuntimeStarted, 32, 11, 31)).ToArray();
            Assert.That(MobaExplainPreviewSection.SelectRows(ambiguous, 31, false, keys, 10).Any(row => row.Attributed), Is.False);

            var stepScope = new MobaExplainStepAcceptance.Scope(31, false, "测试技能", Array.Empty<string>(), Array.Empty<BattleScenarioCaseEntry>(), null);
            var binding = new MobaExplainStepAcceptance.Binding(Definition.Buff, 7, "BuffApply", EventKind.BuffAdded);
            var stepRows = MobaExplainStepAcceptance.SelectEvidence(stepScope, binding, events, 10).ToArray();
            Assert.That(stepRows.Select(row => row.Event.Sequence), Is.EqualTo(new long[] { 1, 3, 4, 5, 8 }));
            Assert.That(stepRows.Single(row => row.Attributed).Event.Sequence, Is.EqualTo(3));
            Assert.That(MobaExplainStepAcceptance.SelectEvidence(stepScope, binding, events, 9), Is.Empty);

            static BattleDiagnosticEvent Event(BattleDiagnosticSessionScope scope, long sequence, EventKind kind, int config,
                long actor, long root, int actorGeneration = 1) => new(scope, 10, sequence, 0, kind,
                    BattleDiagnosticEventChannel.Skill, kind == EventKind.SkillRuntimeStarted ? BattleDiagnosticEventOutcome.None :
                    BattleDiagnosticEventOutcome.Succeeded, actor, configId: config,
                    rootContextId: root, sourceActorGeneration: actorGeneration);
        }

        [Test]
        public void PreviewObservation_JhinTrapRecordsTypedEventsAndClearsOnRefreshOrSkillChange()
        {
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.FocusSkill(30010301, false, "烬 E");
                window.RefreshLibrary();
                Assert.That(MobaSkillPreviewWindow.CurrentObservation, Is.Null);
                var directory = MobaBattleScenarioRunner.DefaultArchivePresetDirectory();
                window.Select(BattleScenarioFiles.FindCase(directory, "jhin-e-delayed-detonation"));
                Assert.That(window.LoadPendingPreview(), Is.True);
                var before = MobaSkillPreviewWindow.CurrentObservation;
                Assert.That(before?.SkillId, Is.EqualTo(30010301));

                var capture = before.Capture;
                Assert.That(capture.FlowRevision, Is.Not.Null);
                Assert.That(capture.Observations, Is.Not.Null);
                var trap = MobaSkillPreviewWindow.DescribeEvidence(before).Single(row => row.Caption.StartsWith("创建区域 #42010301 "));
                Assert.That(trap.Frame, Is.EqualTo(capture.Observations.Events.First(item =>
                    item.Kind == EventKind.AreaSpawned && item.ConfigId == 42010301).Frame));
                var keys = new HashSet<(Definition, int)>
                {
                    (Definition.Projectile, 32010301), (Definition.Area, 42010301),
                    (Definition.Area, 42010302), (Definition.Buff, 32010301)
                };
                var rows = MobaExplainPreviewSection.SelectRows(capture.Observations.Events, 30010301, false, keys,
                    capture.Timeline.Frames.Count - 1).ToArray();
                Assert.That(rows.Any(row => row.Attributed && row.Event.Kind == EventKind.ProjectileEnded), Is.True,
                    string.Join("\n", rows.Select(row => $"{row.Event.Kind} {row.Event.Frame} {row.Event.RootContextId} attributed={row.Attributed}")));
                Assert.That(rows.Where(row => row.Attributed && row.Event.Kind is EventKind.ProjectileEnded or EventKind.AreaSpawned or EventKind.BuffAdded)
                    .Select(row => (row.Event.DefinitionKind, row.Event.ConfigId)).Distinct(), Is.EquivalentTo(keys));

                var tree = Resolve(new MobaExplainWorkbench(), new PipelineItemKey("skill", "30010301")).Forest.Roots.Single();
                var steps = Flatten(tree.RelationOverview).ToDictionary(node => node.NodeId);
                var trapUses = tree.RelationObjects.Single(item => item.Details.Title.StartsWith("#42010301 ")).Uses;
                var create = steps[trapUses.Single(use => !use.IsCallback).StepNodeId];
                var callback = steps[trapUses.Single(use => use.IsCallback && steps[use.StepNodeId].Title.Contains("进入区域")).StepNodeId];
                var details = MobaExplainSelectionSection.For(create);
                var beforeRun = MobaExplainStepAcceptance.Assess(details, before.Case, null);
                Assert.That(beforeRun.Expectations, Has.Some.Contains("AreaSpawn #42010301"));
                Assert.That(beforeRun.ObservationNote, Does.Contain("未运行"));
                Assert.That(beforeRun.Evidence, Is.Empty);
                Assert.That(details.Acceptance.FlowRevision, Is.EqualTo(capture.FlowRevision));
                var report = MobaExplainStepAcceptance.Assess(details, before.Case, before);
                Assert.That(report.Expectations, Is.EqualTo(beforeRun.Expectations));
                Assert.That(report.Evidence.Single(item => item.Jump).Frame, Is.EqualTo(trap.Frame));
                var summary = MobaExplainStepAcceptance.FormatSummary(create, details, before.Case, report);
                Assert.That(summary, Does.Contain("英雄：所属英雄 #").And.Contain("jhin-e-delayed-detonation").And.Contain("Trigger #")
                    .And.Contain($"第 {trap.Frame} 帧").And.Contain("不代表整体配置一致"));
                var panel = new VisualElement();
                new MobaExplainSelectionSection().Build(panel, create, null);
                Assert.That(panel.Q<Button>("moba-step-evidence-frame").text, Does.Contain($"第 {trap.Frame} 帧"));
                Assert.That(panel.Q<Button>("moba-step-copy"), Is.Not.Null);

                var callbackReport = MobaExplainStepAcceptance.Assess(MobaExplainSelectionSection.For(callback), before.Case, before);
                Assert.That(callbackReport.Expectations, Has.Some.Contains("AreaEnter #42010301"));
                Assert.That(callbackReport.ObservationNote, Does.Contain("不能证明此回调执行"));
                Assert.That(callbackReport.Evidence, Is.Empty);
                var otherCase = window.FocusedCases.First(entry => entry.Path != before.Case.Path);
                Assert.That(MobaExplainStepAcceptance.Assess(details, otherCase, before).Evidence, Is.Empty);
                details.Acceptance.Register(details.Binding.Value);
                var duplicate = MobaExplainStepAcceptance.Assess(details, before.Case, before);
                Assert.That(duplicate.Evidence.Single().Jump, Is.False);
                Assert.That(duplicate.ObservationNote, Does.Contain("无法归因到此步骤"));

                window.RequestFocusedRefresh();
                Assert.That(MobaSkillPreviewWindow.CurrentObservation, Is.Null);
                Assert.That(MobaExplainStepAcceptance.Assess(details, before.Case, MobaSkillPreviewWindow.CurrentObservation).Evidence, Is.Empty);
                window.RefreshLibrary();
                Assert.That(window.LoadPendingPreview(), Is.True);
                Assert.That(MobaSkillPreviewWindow.CurrentObservation?.Capture, Is.Not.SameAs(before.Capture));
                Assert.That(MobaSkillPreviewWindow.CurrentObservation?.Case.CaseId, Is.EqualTo(before.Case.CaseId));
                Assert.That(MobaSkillPreviewWindow.CurrentObservation?.Capture.FlowRevision, Is.EqualTo(capture.FlowRevision));
                window.FocusSkill(30070000, true, "拉克丝被动");
                Assert.That(MobaSkillPreviewWindow.CurrentObservation, Is.Null);
            }
            finally { Object.DestroyImmediate(window); }
        }

        [TestCase("lux-passive-illumination", false)]
        [TestCase("lux-passive-illumination-expiry", true)]
        public void PreviewObservation_LuxMarkShowsObservedFramesWithoutAssertingPassiveCausality(string caseId, bool expired)
        {
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                var directory = MobaBattleScenarioRunner.DefaultArchivePresetDirectory();
                window.FocusSkill(30070000, true, "拉克丝被动");
                window.OpenFocusedCase(BattleScenarioFiles.FindCase(directory, caseId));
                window.RefreshLibrary();
                Assert.That(window.LoadPendingPreview(), Is.True);
                var current = MobaSkillPreviewWindow.CurrentObservation;
                Assert.That(current?.Case.CaseId, Is.EqualTo(caseId));
                var capture = current.Capture;
                Assert.That(capture.FlowRevision, Is.Null);
                Assert.That(capture.Observations, Is.Not.Null);
                var keys = new HashSet<(Definition, int)> { (Definition.Buff, 30070090) };
                var rows = MobaExplainPreviewSection.SelectRows(capture.Observations.Events, 30070000, true, keys,
                    capture.Timeline.Frames.Count - 1).ToArray();
                var applied = rows.First(row => row.Event.Kind == EventKind.BuffAdded).Event;
                Assert.That(rows.Any(row => row.Event.Kind == EventKind.BuffRemoved && row.Event.Frame > applied.Frame), Is.True);
                Assert.That(rows.Any(row => row.Attributed), Is.False);

                var tree = Resolve(new MobaExplainWorkbench(), new PipelineItemKey("moba_passive", "30070000")).Forest.Roots.Single();
                var node = tree.Root;
                var panel = new VisualElement();
                var section = new MobaExplainPreviewSection();
                Assert.That(section.CanProvide(node, null), Is.True);
                section.Build(panel, node, null);
                Assert.That(panel.Q<Button>("moba-case-lux-passive-illumination"), Is.Not.Null);
                Assert.That(panel.Q<Button>("moba-case-lux-passive-illumination-expiry"), Is.Not.Null);
                var labels = panel.Query<Label>().ToList().Select(label => label.text).ToArray();
                Assert.That(labels.Any(label => label.Contains("独立用例校验：未校验")), Is.True);
                Assert.That(MobaSkillPreviewWindow.DescribeExpectations(current), Does.Contain(expired
                    ? "不得出现 DamageApply #30070000" : "出现 DamageApply #30070000 · 1–1 次"));
                Assert.That(labels.Any(label => label.Contains("本次读取的已发布 Flow")), Is.False);
                Assert.That(labels.Any(label => label.Contains("30070090") && label.Contains("用例关注对象") && label.Contains("无法归因")), Is.True,
                    string.Join("\n", labels));
                Assert.That(labels.Any(label => label.Contains("Buff 到期移除")), Is.EqualTo(expired), string.Join("\n", labels));

                var details = MobaExplainSelectionSection.For(tree.RelationOverview);
                var report = MobaExplainStepAcceptance.Assess(details, current.Case, current);
                Assert.That(report.Expectations, Does.Contain(expired
                    ? "不得出现 DamageApply #30070000" : "出现 DamageApply #30070000 · 1–1 次"));
                Assert.That(report.Evidence.Any(item => item.Frame == applied.Frame && item.Caption.Contains("30070090")), Is.True);
                Assert.That(report.Evidence.Any(item => item.Jump), Is.False);
                Assert.That(report.Version, Is.Null);
                var summary = MobaExplainStepAcceptance.FormatSummary(tree.RelationOverview, details, current.Case, report);
                Assert.That(summary, Does.Contain(caseId).And.Contain("无法归因").And.Contain("未记录 Flow 修订"));

                var otherPath = window.FocusedCases.Single(entry => entry.CaseId != caseId).Path;
                window.Select(otherPath);
                Assert.That(MobaSkillPreviewWindow.CurrentObservation, Is.Null);
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void CaseAcceptance_UsesCapturedScenarioAndDoesNotAttachOldResultAfterSwitch()
        {
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                var directory = MobaBattleScenarioRunner.DefaultArchivePresetDirectory();
                window.FocusSkill(30070000, true, "拉克丝被动");
                window.OpenFocusedCase(BattleScenarioFiles.FindCase(directory, "lux-passive-illumination-expiry"));
                window.RefreshLibrary();
                Assert.That(window.LoadPendingPreview(), Is.True);
                var first = MobaSkillPreviewWindow.CurrentObservation;
                var pending = new TaskCompletionSource<BattleScenarioRunResult>();
                Assert.That(window.RequestCaseAcceptance(scenario =>
                {
                    Assert.That(scenario, Is.SameAs(first.Capture.Scenario));
                    return pending.Task;
                }), Is.True);
                Assert.That(first.Acceptance.Status, Is.EqualTo("校验中…"));

                window.OpenFocusedCase(BattleScenarioFiles.FindCase(directory, "lux-passive-illumination"));
                Assert.That(window.LoadPendingPreview(), Is.True);
                var second = MobaSkillPreviewWindow.CurrentObservation;
                Assert.That(second.Case.CaseId, Is.EqualTo("lux-passive-illumination"));
                pending.SetResult(new BattleScenarioRunResult { Passed = true });
                window.UpdateCaseAcceptance();
                Assert.That(second.Acceptance.Status, Is.EqualTo("未校验"));
                Assert.That(first.Acceptance.Result, Is.Null);

                var failure = new BattleScenarioAssertionFailure { Expected = "被动伤害出现", Actual = "未达到条件" };
                Assert.That(window.RequestCaseAcceptance(_ => Task.FromResult(new BattleScenarioRunResult
                    { Passed = false, AssertionFailures = new[] { failure } })), Is.True);
                window.UpdateCaseAcceptance();
                Assert.That(second.Acceptance.Status, Is.EqualTo("断言失败"));
                Assert.That(second.Acceptance.Result.AssertionFailures.Single(), Is.SameAs(failure));

                Assert.That(window.RequestCaseAcceptance(_ => Task.FromException<BattleScenarioRunResult>(
                    new InvalidOperationException("运行未完成"))), Is.True);
                window.UpdateCaseAcceptance();
                Assert.That(second.Acceptance.Status, Is.EqualTo("校验未完成"));
                Assert.That(second.Acceptance.Result, Is.Null);
                Assert.That(window.RequestCaseAcceptance(_ => Task.FromResult(new BattleScenarioRunResult { Passed = true })), Is.True);
                window.UpdateCaseAcceptance();
                Assert.That(second.Acceptance.Status, Is.EqualTo("断言通过"));
                window.RequestFocusedRefresh();
                Assert.That(MobaSkillPreviewWindow.CurrentObservation, Is.Null);
                window.RefreshLibrary();
                Assert.That(window.LoadPendingPreview(), Is.True);
                Assert.That(MobaSkillPreviewWindow.CurrentObservation.Case.CaseId, Is.EqualTo(second.Case.CaseId));
                Assert.That(MobaSkillPreviewWindow.CurrentObservation.Acceptance.Status, Is.EqualTo("未校验"));
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void FlowProgress_PreviewChangesOnlyWhenTheEditedFlowIsLoaded()
        {
            const int skillId = 30010301;
            var path = Absolute(PublishedPath(Flows));
            var publishedJson = File.ReadAllText(path);
            var content = new MobaExplainPublishedContent();
            content.Refresh();
            var skill = content.Find(Skills, skillId);
            var castId = skill.Value<int>("CastFlowId");
            var preCastId = skill.Value<int>("PreCastFlowId");
            var published = MobaSkillFlowRevision.Compute(skillId, preCastId, castId,
                id => new SkillFlowMO(content.Find(Flows, id).ToObject<SkillFlowDTO>()));
            var changedRow = (JObject)content.Find(Flows, castId).DeepClone();
            var timeline = changedRow["Phases"].Single(phase => phase.Value<string>("PhaseId") == "skill_30010301_action")["Timeline"];
            timeline["Events"][0]["AtMs"] = 200;
            var changed = new SkillFlowMO(changedRow.ToObject<SkillFlowDTO>());
            var authored = MobaSkillFlowRevision.Compute(skillId, preCastId, castId,
                id => id == castId ? changed : new SkillFlowMO(content.Find(Flows, id).ToObject<SkillFlowDTO>()));
            Assert.That(authored, Is.Not.EqualTo(published));
            var (configs, _) = MobaExplainWorkbenchTools.ReadPublishedValidationInputs();
            var scenario = BattleScenarioCompiler.CompileFile(BattleScenarioFiles.FindCase(
                MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), "jhin-e-delayed-detonation"));

            var before = MobaBattleScenarioCapture.Capture(scenario, configs, skillId);
            Assert.That(before.FlowRevision, Is.EqualTo(published));
            Assert.That(MobaSkillFlowRevision.DescribeProgress(authored, published, before.FlowRevision, true),
                Does.Contain("有未保存修改"));
            Assert.That(MobaSkillFlowRevision.DescribeProgress(authored, published, before.FlowRevision, false),
                Does.Contain("已保存、未发布").And.Contain("预览已重跑"));
            Assert.That(MobaSkillFlowRevision.DescribeProgress(authored, authored, before.FlowRevision, false),
                Does.Contain("预览未重跑"));

            ((IntKeyConfigTable<SkillFlowMO>)configs.GetTable<SkillFlowMO>()).Add(castId, changed);
            var after = MobaBattleScenarioCapture.Capture(scenario, configs, skillId);
            Assert.That(after.FlowRevision, Is.EqualTo(authored));
            Assert.That(after.InputRejections, Is.Empty);
            Assert.That(TrapFrame(after), Is.GreaterThan(TrapFrame(before)));
            Assert.That(MobaSkillFlowRevision.DescribeProgress(authored, authored, after.FlowRevision, false),
                Does.Contain("预览已重跑"));
            Assert.That(File.ReadAllText(path), Is.EqualTo(publishedJson));

            static int TrapFrame(MobaBattleScenarioCapture.Result capture) => capture.Observations.Events
                .First(item => item.Kind == EventKind.AreaSpawned && item.ConfigId == 42010301).Frame;
        }

        [Test]
        public void GlobalTools_AppearOnlyOnHomeAndKeepContextualNavigation()
        {
            var workbench = new MobaExplainWorkbench();
            var home = Resolve(workbench, new PipelineItemKey("moba_workbench", "moba")).Forest.Roots.Single().Root;
            var tools = new[] { "validate", "publication_preview", "preview", "hfsm" }.Select(route => "moba_workbench/" + route).ToArray();
            Assert.That(home.Actions.Select(action => action.NavigateTo.EditorId), Does.Contain(tools[0]).And.Contain(tools[1]).And.Contain(tools[2]).And.Contain(tools[3]));
            var hero = Resolve(workbench, new PipelineItemKey("moba_hero", "3001")).Forest.Roots.Single().Root;
            var skill = Resolve(workbench, new PipelineItemKey("skill", "30010301")).Forest.Roots.Single().Root;
            var passive = Resolve(workbench, new PipelineItemKey("moba_passive", "30070000")).Forest.Roots.Single().Root;
            foreach (var root in new[] { hero, skill, passive })
                Assert.That(Flatten(root).SelectMany(node => node.Actions).Any(action => tools.Contains(action.NavigateTo.EditorId)), Is.False);
            Assert.That(skill.Actions.Select(action => action.NavigateTo.EditorId), Does.Contain("moba_workbench/flow"));
            Assert.That(passive.Actions.Select(action => action.NavigateTo.EditorId), Does.Contain("moba_workbench/skill_preview"));
        }

        [Test]
        public void MechanismSummary_SeparatesCastPathAndPassiveCaseGoalsFromObservedResults()
        {
            var workbench = new MobaExplainWorkbench();
            var trap = Resolve(workbench, new PipelineItemKey("skill", "30010301")).Forest.Roots.Single().Root;
            Assert.That(trap.SummaryLines[0], Is.EqualTo("机制摘要 · 已发布配置"));
            var path = trap.SummaryLines.Single(line => line.StartsWith("配置可达路径（非实测）"));
            Assert.That(path, Does.Contain("投射物 #32010301").And.Contain("结束").And.Contain("#42010301")
                .And.Contain("进入").And.Contain("#42010302").And.Contain("延时结束").And.Contain("Buff #32010301"));
            var mark = Resolve(workbench, new PipelineItemKey("moba_passive", "30070000")).Forest.Roots.Single().Root;
            Assert.That(mark.SummaryLines.Any(line => line.Contains("未直接绑定所有者 Trigger")), Is.True);
            Assert.That(mark.SummaryLines.Any(line => line.Contains("持续过程：#30070010")), Is.True);
            var goals = mark.SummaryLines.Where(line => line.StartsWith("用例目标（非实测）")).ToArray();
            Assert.That(goals, Has.Length.EqualTo(2));
            Assert.That(goals.Any(line => line.Contains("普攻消耗")), Is.True);
            Assert.That(goals.Any(line => line.Contains("自然到期") && line.Contains("不引爆")), Is.True);
        }

        [Test]
        public void GameplayOverview_ShowsTrapLogicAndPassiveBranchesBeforeTechnicalDetails()
        {
            var workbench = new MobaExplainWorkbench();
            var trap = Resolve(workbench, new PipelineItemKey("skill", "30010301")).Forest.Roots.Single().Root;
            var section = new MobaExplainGameplaySection();
            var details = new VisualElement();
            details.Add(new Label("标题"));
            details.Add(new Label("原配置"));
            Assert.That(section.CanProvide(trap, null), Is.True);
            section.Build(details, trap, null);
            Assert.That(details[1].name, Is.EqualTo("moba-gameplay-overview"));
            var notes = string.Join("\n", details[1].Query<Label>().ToList().Select(label => label.text));
            Assert.That(notes, Does.Contain("投出一个飞行物").And.Contain("飞行物结束时").And.Contain("0.5 秒")
                .And.Contain("第一个符合条件的单位").And.Contain("2 秒后").And.Contain("造成伤害").And.Not.Contain("42010301"));
            Assert.That(trap.TechnicalDetailsLabel, Is.EqualTo("配置与关联细节"));
            new MobaExplainSkillFlowSection().Build(details, trap, null);
            Assert.That(details.Q<Foldout>("moba-skill-flow").value, Is.False);

            var mark = Resolve(workbench, new PipelineItemKey("moba_passive", "30070000")).Forest.Roots.Single().Root;
            var passive = new VisualElement();
            section.Build(passive, mark, null);
            var cases = passive.Query<Button>().ToList().Select(button => button.text).ToArray();
            Assert.That(cases, Has.Length.EqualTo(2));
            Assert.That(cases.Any(text => text.Contains("普攻消耗")), Is.True);
            Assert.That(cases.Any(text => text.Contains("自然到期") && text.Contains("不引爆")), Is.True);
            Assert.That(passive.Query<Label>().ToList().Any(label => label.text.Contains("不是本次运行结果")), Is.True);
        }

        [Test]
        public void GameplayRelations_GragasRSeparatesGameplayFromDependenciesAndRoutesToSources()
        {
            var tree = Resolve(new MobaExplainWorkbench(), new PipelineItemKey("skill", "30050501")).Forest.Roots.Single();
            var overview = tree.RelationOverview;
            Assert.That(overview, Is.Not.Null);
            var nodes = Flatten(overview).ToArray();
            Assert.That(nodes.Select(node => node.Title), Has.None.Contains("技能等级"));
            Assert.That(nodes.Select(node => node.Title), Has.None.Contains("按键模板"));
            Assert.That(Flatten(tree.Root).Select(node => node.Title), Has.Some.Contains("技能等级"));
            Assert.That(overview.SummaryLines, Has.Some.Contains("等级 1"));
            var projectile = nodes.Single(node => node.Title == "发射飞行物");
            Assert.That(projectile.Actions.Any(action => action.NavigateTo?.Extra?.ContainsKey("phase") == true &&
                action.NavigateTo.Extra["phase"] == "gragas_30050501_cast"), Is.True);
            var exit = projectile.Children.Single(node => node.Title == "飞行结束时");
            var branch = exit.Children.Single(node => node.Title == "飞行达到最远距离时");
            Assert.That(branch.Children.Select(node => node.Title), Does.Contain("对符合规则的目标造成伤害")
                .And.Contain("将符合规则的目标推离作用中心").And.Contain("生成效果区域"));
            Assert.That(branch.Actions.Any(action => action.Name.Contains("Trigger") || action.Name == "打开规则源"), Is.True);
            Assert.That(projectile.Actions.Any(action => action.Name.Contains("投射物") && action.Name.Contains("32050501") &&
                action.NavigateTo.Extra["value"].EndsWith("J-投射物表.xlsx", StringComparison.Ordinal)), Is.True);
        }

        [Test]
        public void GameplaySelection_LuxWDistinguishesLocalTimelineFromCallbackAndShowsShieldFacts()
        {
            var tree = Resolve(new MobaExplainWorkbench(), new PipelineItemKey("skill", "30070301")).Forest.Roots.Single();
            var steps = Flatten(tree.RelationOverview).ToArray();
            var timelinePoint = steps.Single(node => node.Title == "阶段开始 0.25 秒后");
            var selection = new MobaExplainSelectionSection();
            var timingPanel = Build(timelinePoint);
            Assert.That(timingPanel.Q<VisualElement>("moba-selection-timeline"), Is.Not.Null);
            Assert.That(Text(timingPanel), Does.Contain("阶段局部时间：250 /").And.Contain("Trigger #30070301"));
            var shield = timelinePoint.Children.Single(node => node.Title.Contains("添加护盾"));
            Assert.That(Text(Build(shield)), Does.Contain("施法者自身").And.Contain("2.5 秒").And.Contain("不是固定结算值"));
            var callbackPanel = Build(steps.Single(node => node.Title == "飞行物命中时"));
            Assert.That(callbackPanel.Q<VisualElement>("moba-selection-timeline"), Is.Null);
            Assert.That(Text(callbackPanel), Does.Contain("Trigger #30070311"));
            var projectile = tree.RelationObjects.Single(item => item.Category == "投射物");
            Assert.That(Text(Build(projectile.Details)), Does.Contain("飞行速度").And.Contain("投射物模板 #32070301"));

            VisualElement Build(ExplainNode node)
            {
                var container = new VisualElement();
                Assert.That(selection.CanProvide(node, null), Is.True);
                selection.Build(container, node, null);
                return container.Q<VisualElement>("moba-selection-details");
            }

            static string Text(VisualElement panel) => string.Join("\n", panel.Query<Label>().ToList().Select(label => label.text));
        }

        [Test]
        public void GameplayObjects_LuxWLinksProjectileLauncherAndCallbacksWithoutInventingBuff()
        {
            var tree = Resolve(new MobaExplainWorkbench(), new PipelineItemKey("skill", "30070301")).Forest.Roots.Single();
            Assert.That(tree.RelationObjects.Select(item => item.Category), Is.EquivalentTo(new[] { "投射物", "发射器" }));
            var projectile = tree.RelationObjects.Single(item => item.Category == "投射物");
            var launcher = tree.RelationObjects.Single(item => item.Category == "发射器");
            Assert.That(projectile.Details.Title, Does.StartWith("#32070301"));
            Assert.That(launcher.Details.Title, Does.StartWith("#33070301"));
            var steps = Flatten(tree.RelationOverview).ToDictionary(node => node.NodeId);
            var spawn = projectile.Uses.Single(use => !use.IsCallback);
            Assert.That(steps[spawn.StepNodeId].Title, Is.EqualTo("发射飞行物"));
            Assert.That(launcher.Uses.Single().StepNodeId, Is.EqualTo(spawn.StepNodeId));
            Assert.That(projectile.Uses.Where(use => use.IsCallback).Select(use => steps[use.StepNodeId].Title),
                Is.EquivalentTo(new[] { "飞行物命中时", "飞行结束时" }));
            Assert.That(projectile.Details.Actions.Any(action => action.Name.Contains("Id=32070301") &&
                action.NavigateTo.Extra["value"].EndsWith("J-投射物表.xlsx", StringComparison.Ordinal)), Is.True);
            Assert.That(launcher.Details.Actions.Any(action => action.Name.Contains("投射发射器") && action.Name.Contains("Id=33070301")), Is.True);
            Assert.That(steps.Values.Count(node => node.Title.Contains("添加护盾")), Is.EqualTo(3));
        }

        [Test]
        public void GameplayObjects_DeduplicatesByTableAndIdAndKeepsBothOrigins()
        {
            var content = new MobaExplainPublishedContent();
            content.Load(table => table switch
            {
                Passives => "[{\"Id\":31,\"TriggerIds\":[809]}]",
                Triggers => new JObject
                {
                    ["Triggers"] = new JArray(new JObject
                    {
                        ["TriggerId"] = 809,
                        ["Actions"] = new JArray(
                            Action("add_buff", "BUFF_ID", Constant(11)),
                            Action("spawn_area", "areaid", Constant(11)),
                            Action("add_buff", "buff_id", Constant(11)),
                            Action("add_buff", "buff_id", new JObject { ["Kind"] = "PayloadField", ["FieldId"] = 11 }),
                            Action("add_buff", "buff_id", Constant(12)))
                    })
                }.ToString(),
                Buffs => "[{\"Id\":11,\"Name\":\"状态模板\"}]",
                Areas => "[{\"Id\":11,\"Name\":\"区域模板\"}]",
                _ => "[]"
            });
            var tree = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("moba_passive", "31")).Forest.Roots.Single();
            Assert.That(tree.RelationObjects.Select(item => item.Category), Is.EquivalentTo(new[] { "Buff", "区域（AOE）" }));
            var status = tree.RelationObjects.Single(item => item.Category == "Buff");
            var steps = Flatten(tree.RelationOverview).ToDictionary(node => node.NodeId);
            Assert.That(status.Uses.Select(use => use.StepNodeId).Distinct().Count(), Is.EqualTo(2));
            Assert.That(status.Uses.All(use => steps[use.StepNodeId].Title == "施加状态"), Is.True);
            Assert.That(steps.Values.SelectMany(node => node.SummaryLines), Has.Some.Contains("无法静态定位"));
            Assert.That(steps.Values.SelectMany(node => node.SummaryLines), Has.Some.Contains("#12 的发布引用缺失"));
            var missing = Flatten(tree.Root).Single(node => node.Kind == Buffs && node.Title.StartsWith("#12", StringComparison.Ordinal));
            Assert.That(missing.Actions.Select(action => action.NavigateTo.Kind), Is.EqualTo(new[] { "open_file" }));

            static JObject Constant(int id) => new JObject { ["Kind"] = "Const", ["ConstValue"] = id, ["Scale"] = 1 };
            static JObject Action(string name, string field, JObject value) => new JObject
            {
                ["ActionId"] = AbilityKit.Demo.Moba.Systems.TriggeringConstants.GetActionId(name).Value,
                ["Args"] = new JObject { [field] = value }
            };
        }

        [Test]
        public void GameplayRelations_PassiveMissingTriggerStaysVisibleWithoutInventingAnEffect()
        {
            var content = new MobaExplainPublishedContent();
            content.Load(table => table switch
            {
                Passives => "[{\"Id\":31,\"TriggerIds\":[801]}]",
                Triggers => "{\"Triggers\":[]}",
                _ => "[]"
            });
            var tree = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("moba_passive", "31")).Forest.Roots.Single();
            var unresolved = tree.RelationOverview.Children.Single();
            Assert.That(unresolved.Severity, Is.EqualTo(ExplainSeverity.Warning));
            Assert.That(unresolved.SummaryLines, Has.Some.Contains("不推断效果"));
            Assert.That(unresolved.Children, Is.Empty);
            Assert.That(unresolved.Actions.Single().Name, Is.EqualTo("查看 Trigger 发布 JSON"));
        }

        [Test]
        public void MechanismSummary_LeavesParallelBranchesAndWaitingOutsideFixedTimeline()
        {
            var content = new MobaExplainPublishedContent();
            content.Load(table => table switch
            {
                Skills => "[{\"Id\":31,\"CastFlowId\":801}]",
                Flows => "[{\"Id\":801,\"Phases\":[{\"Type\":11,\"Children\":[{\"Type\":16,\"PhaseId\":\"wait-event\"},{\"Type\":18,\"PhaseId\":\"commit\"}]}]}]",
                Triggers => "{\"Triggers\":[]}",
                _ => "[]"
            });
            var root = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("skill", "31")).Forest.Roots.Single().Root;
            Assert.That(root.SummaryLines.Any(line => line.Contains("并行（分支）")), Is.True);
            Assert.That(root.SummaryLines.Any(line => line.Contains("显式提交点") && line.Contains("条件允许")), Is.True);
            Assert.That(root.SummaryLines.Any(line => line.Contains("分支和等待按各自条件推进")), Is.True);
            Assert.That(root.SummaryLines.Any(line => line.Contains("wait-event →")), Is.False);
            var details = new VisualElement();
            new MobaExplainGameplaySection().Build(details, root, null);
            Assert.That(details.Query<Label>().ToList().Any(label => label.text.Contains("没有足够的配置证据")), Is.True);
        }

        [Test]
        public void HeroFilter_GroupsActiveBasicAndPassiveAndShowsPreviewCoverage()
        {
            var workbench = new MobaExplainWorkbench();
            workbench.SetHeroFilter(3007);
            var groups = workbench.BuildGroups(workbench, workbench.Query("").ToList());
            Assert.That(groups.Single(group => group.Title == "英雄").Items.Select(key => key.Id), Is.EqualTo(new[] { "3007" }));
            Assert.That(groups.Single(group => group.Title == "主动").Items.Select(key => key.Id), Does.Contain("30070301"));
            Assert.That(groups.Single(group => group.Title == "普攻").Items, Is.Not.Empty);
            var passive = groups.Single(group => group.Title == "被动").Items.Single();
            Assert.That(passive.Id, Is.EqualTo("30070000"));
            Assert.That(workbench.GetDisplayName(passive), Does.EndWith("可预览"));
            Assert.That(workbench.Query("30010000"), Is.Empty);
        }

        [Test]
        public void PassivePreviewBinding_IndexesLuxActivationAndExpiryWithoutMatchingActiveCasts()
        {
            var index = new MobaSkillPreviewIndex();
            index.Refresh(MobaBattleScenarioRunner.DefaultArchivePresetDirectory());
            Assert.That(index.Find(30070000, passive: true).Select(entry => entry.CaseId),
                Is.EquivalentTo(new[] { "lux-passive-illumination", "lux-passive-illumination-expiry" }));
            Assert.That(index.Find(30070000, passive: false), Is.Empty);
            Assert.That(index.Find(10010000, passive: true), Is.Empty);
        }

        [Test]
        public void ObjectRelations_JhinTrapTracesProjectileAreaAndBuffBackToPhase()
        {
            var result = Resolve(new MobaExplainWorkbench(), new PipelineItemKey("skill", "30010301"));
            var relations = result.Forest.Roots.Single().Root.Children.Single(node => node.Kind == "moba_object_relations");
            var cards = Flatten(relations).ToArray();
            Assert.That(cards.Any(node => node.Kind == Projectiles && node.Title.StartsWith("#32010301 ")), Is.True);
            Assert.That(cards.Any(node => node.Kind == Areas && node.Title.StartsWith("#42010301 ")), Is.True);
            var fuse = cards.Single(node => node.Kind == Areas && node.Title.StartsWith("#42010302 "));
            Assert.That(fuse.Children.Any(node => node.Title.Contains("进入 · Trigger #30010311") &&
                node.Actions.Any(action => action.NavigateTo.EditorId == "moba_workbench/flow")), Is.True);
            var slow = cards.Single(node => node.Kind == Buffs && node.Title.StartsWith("#32010301 "));
            Assert.That(slow.Children.Any(node => node.Title.Contains("延时结束 · Trigger #30010313") &&
                node.Actions.Any(action => action.Name.Contains("30010313"))), Is.True);
        }

        [Test]
        public void PublishedHero_ConnectsSkillsFlowsTriggerAndModel()
        {
            var workbench = new MobaExplainWorkbench();
            var hero = workbench.Query("1001").Single(key => key.Type == "moba_hero");
            var root = Resolve(workbench, hero).Forest.Roots.Single().Root;
            Assert.That(root.Children.Any(node => node.Kind == Luban + "models" &&
                node.Actions.Any(action => action.NavigateTo.EditorId == "moba_workbench/asset")));
            var active = root.Children.First(node => node.Title.StartsWith("主动技能"));
            Assert.That(active.Actions[0].NavigateTo.EditorId, Is.EqualTo("select_entity"));
            var activeKey = new PipelineItemKey("skill", active.Actions[0].NavigateTo.Extra["id"]);
            var activeResult = Resolve(workbench, activeKey);
            var activeNodes = Flatten(activeResult.Forest.Roots.Single().Root).ToArray();
            Assert.That(activeNodes.Any(node => node.Kind == Flows));
            Assert.That(activeNodes.Any(node => node.Kind == Triggers));
            Assert.That(activeNodes.Any(node => node.Kind == Triggers && node.Source.FilePath.Contains("ability/rules/")));
            Assert.That(activeNodes.Any(node => node.Kind == Heroes && node.Actions[0].NavigateTo.EditorId == "select_entity"));
            var passive = root.Children.First(node => node.Kind == Passives);
            var passiveResult = Resolve(workbench, new PipelineItemKey("moba_passive", passive.Actions[0].NavigateTo.Extra["id"]));
            Assert.That(Flatten(passiveResult.Forest.Roots.Single().Root).Any(node => node.Kind == Triggers));
        }

        [Test]
        public void PublishedHeroAnimations_ProvideModelExportAndReferenceDuration()
        {
            var result = Resolve(new MobaExplainWorkbench(), new PipelineItemKey("moba_hero", "3002"));
            var animations = result.Forest.Roots.Single().Root.Children.Single(node => node.Kind == "model_animations");
            var route = animations.Actions[0].NavigateTo;
            Assert.That(MobaExplainWorkbenchTools.CanNavigate(route), Is.True);
            Assert.That(route.EditorId, Is.EqualTo("moba_workbench/animation_export"));
            Assert.That(route.Extra["value"], Is.EqualTo("3002"));
            var idle = animations.SummaryLines.Single(line => line.StartsWith("Base Layer.Idle_Minigun →"));
            Assert.That(idle, Does.Contain("80 素材帧 / 60 FPS").And.Contain("ms").And.Contain("30 Hz 参考逻辑帧 40"));
            Assert.That(File.Exists(Path.Combine(MobaCharacterAnimationSync.RepositoryRoot,
                "LubanConfig/Moba/tools/character_animation_sync.py")), Is.True);
        }

        [TestCase(80, 60, 40, 5726623061L)]
        [TestCase(1, 24, 2, 178956971L)]
        [TestCase(1, 29.97, 2, 143308885L)]
        public void AnimationDuration_UsesMaterialTimeAndCeilsReferenceTicks(int frames, double rate, long ticks, long raw)
        {
            Assert.That(MobaAnimationDuration.TryCalculate(frames, rate, out var duration), Is.True);
            Assert.That(duration.Milliseconds, Is.EqualTo(1000m * frames / (decimal)rate).Within(0.00000001m));
            Assert.That(duration.LogicFrames, Is.EqualTo(ticks));
            Assert.That(duration.RawSeconds, Is.EqualTo(raw));
        }

        [TestCase(0, 60)]
        [TestCase(-1, 60)]
        [TestCase(80, 0)]
        [TestCase(80, -1)]
        [TestCase(80, double.NaN)]
        [TestCase(80, double.PositiveInfinity)]
        [TestCase(int.MaxValue, 0.5)]
        public void AnimationDuration_RejectsInvalidOrUnrepresentableValues(int frames, double rate)
        {
            Assert.That(MobaAnimationDuration.TryCalculate(frames, rate, out _), Is.False);
        }

        [Test]
        public void AnimationDuration_OnlyUpdatesExplicitlySelectedTransition()
        {
            var transitions = JArray.Parse("[{'id':'finish','fromStateId':'reload','toStateId':'idle','priority':10}," +
                "{'id':'interrupt','fromStateId':'reload','toStateId':'idle','priority':20}]");
            var expected = (JArray)transitions.DeepClone();
            var selected = (JObject)transitions[0];
            Assert.That(MobaAnimationDuration.TryCalculate(80, 60, out var duration), Is.True);
            Assert.That(JToken.DeepEquals(transitions, expected), Is.True, "Preview must not edit the graph.");
            Assert.That(duration.TryApplyTo(selected), Is.True);
            expected[0]["minimumActiveDurationRaw"] = duration.RawSeconds;
            Assert.That(JToken.DeepEquals(transitions, expected), Is.True);
            Assert.That(duration.TryApplyTo(selected), Is.False, "Applying the same value is a no-op.");
        }

        [TestCase("{'fromAnyState':true,'toStateId':'idle'}")]
        [TestCase("{'fromStateId':'reload','toStateId':'idle','forceImmediate':true}")]
        [TestCase("{'fromStateId':'reload','toStateId':'idle','exitMachine':true}")]
        [TestCase("{'fromStateId':'reload','toStateId':'controlled','conditionKey':'controlled'}")]
        [TestCase("{'fromStateId':'alive','toStateId':'dead','conditionKey':'dead'}")]
        [TestCase("{'from':'moving','to':'dead','mode':'onSucceeded'}")]
        public void AnimationDuration_DoesNotEditExcludedTransitions(string json)
        {
            var transition = JObject.Parse(json);
            Assert.That(MobaAnimationDuration.TryCalculate(80, 60, out var duration), Is.True);
            Assert.That(duration.TryApplyTo(transition), Is.False);
            Assert.That(JToken.DeepEquals(transition, JObject.Parse(json)), Is.True);
        }

        [Test]
        public void PublishedSkillFlow_ProjectsStageRulerAndExactSourceRoutes()
        {
            var result = Resolve(new MobaExplainWorkbench(), new PipelineItemKey("skill", "30010201"));
            var root = result.Forest.Roots.Single().Root;
            var stage = Flatten(root).Single(node => node.Kind == "phase" && node.Title.EndsWith("skill_30010201_action"));
            Assert.That(MobaExplainSkillFlowSection.TryGetPhase(stage, out var data), Is.True);
            Assert.That(data.DurationMs, Is.EqualTo(3208));
            var point = data.Points.Single();
            Assert.That(point.AtMs, Is.Zero);
            Assert.That(point.TriggerId, Is.EqualTo(30010201));
            Assert.That(point.Trigger.Actions.Any(action => action.NavigateTo.EditorId == "moba_workbench/trigger" &&
                action.NavigateTo.Extra["value"] == "30010201"), Is.True);
            var flow = stage.Actions.Single(action => action.NavigateTo.EditorId == "moba_workbench/flow").NavigateTo;
            Assert.That(flow.Extra["skill"], Is.EqualTo("30010201"));
            Assert.That(flow.Extra["value"], Is.EqualTo("30010201"));
            Assert.That(flow.Extra["phase"], Is.EqualTo("skill_30010201_action"));
            var rootFlow = root.Actions.Single(action => action.Name == "编辑技能管线").NavigateTo;
            Assert.That(rootFlow.Extra["skill"], Is.EqualTo("30010201"));
            Assert.That(rootFlow.Extra["value"], Is.EqualTo("0"));
            Assert.That(stage.Actions.Single(action => action.NavigateTo.EditorId == "moba_workbench/timeline")
                .NavigateTo.Extra["value"], Does.EndWith("/skill_30010201.json"));

            var section = new MobaExplainSkillFlowSection();
            var container = new VisualElement();
            Assert.That(section.CanProvide(root, null), Is.True);
            section.Build(container, root, null);
            Assert.That(container.Query<Button>("moba-stage-card").ToList().Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(container.Q("moba-logic-ruler").Q<Button>("moba-point-marker"), Is.Not.Null);
            Assert.That(container.Q("moba-point-details").Query<Label>().ToList().Any(label => label.text.Contains("Trigger #30010201")), Is.True);
            Assert.That(container.Q("moba-presentation-ruler"), Is.Not.Null, data.PresentationNote);
        }

        [Test]
        public void PublishedSkillFlow_UsesBranchCardsAndDoesNotGuessPresentationForUnboundStage()
        {
            var content = new MobaExplainPublishedContent();
            content.Load(table => table == Skills ? "[{\"Id\":31,\"Name\":\"测试\",\"CastFlowId\":801}]" :
                table == Flows ? "[{\"Id\":801,\"Phases\":[{\"Type\":11,\"PhaseId\":\"parallel\",\"Children\":[" +
                    "{\"Type\":16,\"PhaseId\":\"wait\"},{\"Type\":2,\"PhaseId\":\"effect\",\"Timeline\":{\"DurationMs\":200}}]}]}]" :
                table == Triggers ? "{\"Triggers\":[]}" : "[]");
            var result = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("skill", "31"));
            var root = result.Forest.Roots.Single().Root;
            var stage = Flatten(root).Single(node => node.Kind == "phase" && node.Title.EndsWith("· effect"));
            Assert.That(MobaExplainSkillFlowSection.TryGetPhase(stage, out var data), Is.True);
            Assert.That(data.BindingLabel, Is.EqualTo("未定位到作者阶段"));
            Assert.That(stage.Actions.Any(action => action.NavigateTo.EditorId == "moba_workbench/timeline"), Is.False);
            var container = new VisualElement();
            new MobaExplainSkillFlowSection().Build(container, root, null);
            var cards = container.Query<Button>("moba-stage-card").ToList().Select(button => button.text).ToArray();
            Assert.That(cards, Is.EqualTo(new[] { "并行", "分支 1 · 等待事件", "分支 2 · 时间轴 · 200 ms" }));
            Assert.That(container.Q("moba-presentation-ruler"), Is.Null);
        }

        [Test]
        public void PublishedPresentation_ConnectsTimelineToEffectTemplateAndPrefab()
        {
            var workbench = new MobaExplainWorkbench();
            var result = Resolve(workbench, new PipelineItemKey("skill", "30010201"));
            var presentation = result.Forest.Roots.Single().Root.Children.Single(node => node.Kind == "presentation_timeline");
            Assert.That(presentation.Actions[0].NavigateTo.Extra["value"], Does.EndWith("/skill_30010201.json"));
            Assert.That(presentation.Children.Any(node => node.Kind == Presentation && node.Title.Contains("90013002")));
            Assert.That(Flatten(presentation).Any(node => node.Kind == Vfx &&
                node.Actions.Any(action => action.NavigateTo.EditorId == "moba_workbench/asset")));
        }

        /// <summary>
        /// 技能详情传递准确的 ID 和主动/被动类型，不依赖技能名称检索用例。
        /// </summary>
        [TestCase("skill", "30010201", "active")]
        [TestCase("moba_passive", "30010000", "passive")]
        public void SkillDetails_ProvideFocusedBattlePreview(string type, string id, string expectedKind)
        {
            var result = Resolve(new MobaExplainWorkbench(), new PipelineItemKey(type, id));
            var route = result.Forest.Roots.Single().Root.Actions.Single(action => action.Name == "打开战斗预览").NavigateTo;
            Assert.That(route.EditorId, Is.EqualTo("moba_workbench/skill_preview"));
            Assert.That(route.Extra["value"], Is.EqualTo(id));
            Assert.That(route.Extra["kind"], Is.EqualTo(expectedKind));
        }

        /// <summary>
        /// 当前技能的用例保持明确归属，刷新丢弃旧采样并回到第零帧，无匹配时不回退到别的技能。
        /// </summary>
        [Test]
        public void FocusedBattlePreview_RecapturesSelectedCaseAndClearsItOnMissingSkill()
        {
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.FocusSkill(30010201, passive: false, "烬 W");
                window.RefreshLibrary();
                Assert.That(window.FocusedCases.Select(entry => entry.CaseId), Does.Contain("jhin-w").And.Not.Contain("jhin-passive-magazine"));
                Assert.That(window.LoadPendingPreview(), Is.True);
                var path = window.SelectedPreviewPath;
                var previous = window.GetPreview(path);
                window.Seek(1);
                Assert.That(window.PlaybackCursor, Is.EqualTo(1));

                window.RequestFocusedRefresh();
                window.RefreshLibrary();
                Assert.That(window.SelectedPreviewPath, Is.EqualTo(path));
                Assert.That(window.LoadPendingPreview(), Is.True);
                Assert.That(window.GetPreview(path), Is.Not.SameAs(previous));
                Assert.That(window.PlaybackCursor, Is.Zero);
                window.AdvancePlayback(1);
                Assert.That(window.PlaybackCursor, Is.Zero, "手动刷新后暂停在开头");

                window.FocusSkill(int.MaxValue, passive: false, "无用例的技能");
                window.RefreshLibrary();
                Assert.That(window.FocusedCases, Is.Empty);
                Assert.That(window.SelectedPreviewPath, Is.Empty);
                Assert.That(window.LoadPendingPreview(), Is.False);
            }
            finally { Object.DestroyImmediate(window); }
        }

        /// <summary>
        /// 被动场景只关联声明了被动演示的用例及唯一拥有该被动的玩家英雄。
        /// </summary>
        [Test]
        public void FocusedBattlePreview_UsesPassivePresentationCases()
        {
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.FocusSkill(30010000, passive: true, "烬 被动");
                window.RefreshLibrary();
                Assert.That(window.FocusedCases.Select(entry => entry.CaseId), Does.Contain("jhin-passive-magazine").And.Not.Contain("jhin-w"));
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void MissingAndInvalidPublishedData_IsReportedWithoutLegacyFallback()
        {
            var content = new MobaExplainPublishedContent();
            content.Load(table => table == Heroes ? "[{\"Id\":31,\"Name\":\"测试\",\"SkillIds\":[801]}]" :
                table == Skills ? "not-json" : table == Triggers ? "{\"Triggers\":[]}" : "[]");
            var result = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("moba_hero", "31"));
            Assert.That(result.Issues.Any(issue => issue.Title.Contains("不可读") && issue.Title.Contains(Skills)));
            Assert.That(result.Issues.Any(issue => issue.Title.Contains("引用缺失") && issue.Title.Contains("801")));
            var missing = result.Forest.Roots.Single().Root.Children.Single(node => node.Kind == Skills);
            Assert.That(missing.Actions.All(action => action.NavigateTo.EditorId != "select_entity"));
        }

        [Test]
        public void Sources_RouteToProductionWorkbenchAndTriggerModule()
        {
            var workbench = new MobaExplainWorkbench();
            var root = Resolve(workbench, workbench.Query("1001").Single(key => key.Type == "moba_hero")).Forest.Roots.Single().Root;
            var repository = MobaExplainWorkbenchTools.FindRepository();
            Assert.That(repository, Is.Not.Null);
            Assert.That(File.Exists(Path.Combine(repository, root.Actions[0].NavigateTo.Extra["value"])));
            Assert.That(MobaExplainWorkbenchTools.FindTriggerModule(6001), Does.EndWith("ability_moba_skills.Module.asset"));
        }

        [Test]
        public void FlowWorkbench_StructuralEditsPreserveNestedTypesIdsAndUndo()
        {
            var asset = ScriptableObject.CreateInstance<SkillFlowSO>();
            Undo.IncrementCurrentGroup();
            try
            {
                var first = new SkillDelayPhaseDef { PhaseId = "first" };
                var repeat = new SkillRepeatPhaseDef { PhaseId = "repeat" };
                var sequence = new SkillSequencePhaseDef { PhaseId = "sequence" };
                sequence.Children.Add(first);
                sequence.Children.Add(repeat);
                var flow = new SkillFlowDef { Id = 731, Phases = { sequence } };
                asset.dataList = new[] { flow };
                var tree = MobaSkillFlowStructure.Read(flow, 0);
                var repeatStage = tree.Single().Children[1];
                var child = new SkillDelayPhaseDef();
                Assert.That(MobaSkillFlowStructure.Add(asset, flow, repeatStage, child), Is.True);
                Assert.That(child.PhaseId, Does.StartWith("flow_731_delay_"));
                Assert.That(MobaSkillFlowStructure.Add(asset, flow, repeatStage, new SkillTimelinePhaseDef()), Is.False);
                tree = MobaSkillFlowStructure.Read(flow, 0);
                var childStage = tree.Single().Children[1].Children.Single();
                using (var serialized = new SerializedObject(asset))
                    Assert.That(serialized.FindProperty(childStage.Path).managedReferenceValue, Is.SameAs(child));
                Assert.That(childStage.Remove(asset), Is.True);
                Assert.That(repeat.Phase, Is.Null);
                Undo.IncrementCurrentGroup();
                Assert.That(tree.Single().Children[1].Move(asset, -1), Is.True);
                Assert.That(sequence.Children.Select(item => item.PhaseId), Is.EqualTo(new[] { "repeat", "first" }));
                Undo.PerformUndo();
                var restored = MobaSkillFlowStructure.Read(asset.dataList.Single(), 0);
                Assert.That(restored.Single().Children.Select(item => item.Phase.PhaseId), Is.EqualTo(new[] { "first", "repeat" }));
            }
            finally
            {
                Undo.ClearUndo(asset);
                Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void FlowWorkbench_SharedFlowIncludesBothBindingRolesWithoutDoubleCounting()
        {
            var rows = JArray.Parse("[{\"Id\":1,\"PreCastFlowId\":7,\"CastFlowId\":7}," +
                "{\"Id\":2,\"PreCastFlowId\":7,\"CastFlowId\":8},{\"Id\":3,\"CastFlowId\":10}]").OfType<JObject>().ToArray();
            Assert.That(MobaSkillFlowWorkbench.DefaultFlow(rows[1]), Is.EqualTo(8));
            Assert.That(MobaSkillFlowWorkbench.Consumers(rows, 7).Select(row => row.Value<int>("Id")), Is.EqualTo(new[] { 1, 2 }));
        }

        [Test]
        public void FlowWorkbench_DraftOnlyCreatesSourceAndRejectsMissingOrStaleExports()
        {
            var source = Path.Combine(CreateTimelineTestDirectory(), "draft.json");
            MobaSkillFlowTimelineBinding.WriteDraft(source, 250);
            MobaSkillFlowTimelineBinding.ValidateSource(source);
            var parsed = JObject.Parse(File.ReadAllText(source));
            Assert.That(parsed.Value<float>("length"), Is.EqualTo(0.25f));
            Assert.That(parsed.Value<bool>("exportMobaRuntime"), Is.True);
            Assert.Throws<IOException>(() => MobaSkillFlowTimelineBinding.WriteDraft(source, 10));
            Assert.Throws<InvalidDataException>(() => MobaSkillFlowTimelineBinding.ReadExport(source));

            var logic = MobaSkillFlowTimelineBinding.PairedPath(source, MobaSkillFlowTimelineBinding.LogicSuffix);
            var visual = MobaSkillFlowTimelineBinding.PairedPath(source, MobaSkillFlowTimelineBinding.PresentationSuffix);
            File.WriteAllText(logic, "{\"schemaVersion\":1,\"runtimeType\":\"logic\",\"length\":0.25,\"groups\":[]}");
            File.WriteAllText(visual, "{\"schemaVersion\":1,\"runtimeType\":\"presentation\",\"length\":0.25,\"groups\":[]}");
            Assert.That(MobaSkillFlowTimelineBinding.ReadExport(source).DurationMs, Is.EqualTo(250));
            File.WriteAllText(visual, "{\"schemaVersion\":1,\"runtimeType\":\"presentation\",\"length\":0.5,\"groups\":[]}");
            Assert.Throws<InvalidDataException>(() => MobaSkillFlowTimelineBinding.ReadExport(source));
            File.WriteAllText(visual, "{\"schemaVersion\":1,\"runtimeType\":\"presentation\",\"length\":0.25,\"groups\":[]}");
            File.SetLastWriteTimeUtc(source, File.GetLastWriteTimeUtc(visual).AddMinutes(1));
            Assert.Throws<InvalidDataException>(() => MobaSkillFlowTimelineBinding.ReadExport(source));
        }

        [Test]
        public void FlowWorkbench_StageInspectorKeepsBoundJhinTimingInActionEditor()
        {
            var asset = AssetDatabase.LoadAssetAtPath<SkillFlowSO>(MobaSkillPipelineExporter.FlowAsset);
            var stage = asset.dataList.SelectMany((flow, index) => MobaSkillFlowStructure.Read(flow, index))
                .Single(item => item.Phase.PhaseId == "skill_30010301_action");
            using var serialized = new SerializedObject(asset);
            var phase = serialized.FindProperty(stage.Path);
            var binding = phase.FindPropertyRelative(nameof(SkillTimelinePhaseDef.MobaLogicTimeline));
            var timeline = phase.FindPropertyRelative(nameof(SkillTimelinePhaseDef.Timeline));
            Assert.That(MobaSkillFlowWorkbench.TimelineMode(binding), Is.EqualTo("ActionEditor 绑定"));

            var bound = MobaSkillFlowWorkbench.TimelineFields(timeline, external: true).Select(field => field.name).ToArray();
            Assert.That(bound, Does.Contain(nameof(SkillTimelinePhaseDTO.RecoveryStartMs)).And.Contain(nameof(SkillTimelinePhaseDTO.Windup)));
            Assert.That(bound, Does.Not.Contain(nameof(SkillTimelinePhaseDTO.DurationMs)).And.Not.Contain(nameof(SkillTimelinePhaseDTO.Events)));
            var inline = MobaSkillFlowWorkbench.TimelineFields(timeline, external: false).Select(field => field.name).ToArray();
            Assert.That(inline, Does.Contain(nameof(SkillTimelinePhaseDTO.DurationMs)).And.Contain(nameof(SkillTimelinePhaseDTO.Events)));
            Assert.That(MobaSkillFlowWorkbench.TimelineMode(null), Is.EqualTo("内联编辑"));
            Assert.That(serialized.hasModifiedProperties, Is.False);
        }

        [Test]
        public void FlowWorkbench_TriggerInspectorUsesPublishedIdsAndDistinguishesMissingReferences()
        {
            var content = new MobaExplainPublishedContent();
            content.Load(table => table == Triggers ? "{\"Triggers\":[{\"TriggerId\":17}]}" : "[]");
            var sources = new Dictionary<int, (string Name, string Path)>
                { [17] = ("施法规则", "source.asset"), [22] = ("未发布规则", "draft.asset") };
            Assert.That(content.Rows(Triggers).Select(MobaSkillFlowWorkbench.PublishedTriggerId), Is.EqualTo(new[] { 17 }));
            Assert.That(MobaSkillFlowWorkbench.PublishedTriggerId(JObject.Parse("{\"id\":31}")), Is.EqualTo(31));
            var published = MobaSkillFlowWorkbench.DescribeTrigger(content, sources, 17, false);
            Assert.That(published.Title, Is.EqualTo("施法规则 · #17"));
            Assert.That(published.Source, Is.EqualTo("source.asset"));
            Assert.That(published.Warning, Is.Null);
            var draft = MobaSkillFlowWorkbench.DescribeTrigger(content, sources, 22, false);
            Assert.That(draft.Source, Is.EqualTo("draft.asset"));
            Assert.That(draft.Warning, Does.Contain("已发布目录找不到"));
            Assert.That(MobaSkillFlowWorkbench.DescribeTrigger(content, sources, 88, true).Warning, Does.Contain("暂时无法核对"));
            Assert.That(MobaSkillFlowWorkbench.DescribeTrigger(content, sources, 0, false).Warning, Does.Contain("必须大于 0"));
        }

        [Test]
        public void FlowWorkbench_TimelineBindingOnlyChangesSelectedReferenceAndSupportsUndo()
        {
            var source = MobaSkillFlowTimelineBinding.Folder + "/skill_30010201.json";
            var logicPath = MobaSkillFlowTimelineBinding.PairedPath(source, MobaSkillFlowTimelineBinding.LogicSuffix);
            Assert.That(MobaSkillFlowTimelineBinding.IsSourcePath(source), Is.True);
            Assert.That(MobaSkillFlowTimelineBinding.IsSourcePath(logicPath), Is.False);
            Assert.That(MobaSkillFlowTimelineBinding.IsSourcePath(MobaSkillFlowTimelineBinding.Folder + "/../outside.json"), Is.False);
            var visualPath = MobaSkillFlowTimelineBinding.PairedPath(source, MobaSkillFlowTimelineBinding.PresentationSuffix);
            var directory = CreateTimelineTestDirectory();
            var sourceCopy = Path.Combine(directory, Path.GetFileName(source));
            foreach (var path in new[] { source, logicPath, visualPath })
            {
                var copy = Path.Combine(directory, Path.GetFileName(path));
                File.Copy(Absolute(path), copy);
                File.SetLastWriteTimeUtc(copy, path == source ? DateTime.UnixEpoch.AddDays(1) : DateTime.UnixEpoch.AddDays(2));
            }
            var compiled = MobaSkillFlowTimelineBinding.ReadExport(sourceCopy);
            var logic = AssetDatabase.LoadAssetAtPath<TextAsset>(logicPath);
            Assert.That(logic, Is.Not.Null);
            var asset = ScriptableObject.CreateInstance<SkillFlowSO>();
            Undo.IncrementCurrentGroup();
            try
            {
                var selected = new SkillTimelinePhaseDef { PhaseId = "selected" };
                selected.Timeline.DurationMs = 800;
                selected.Timeline.RecoveryStartMs = 400;
                var sibling = new SkillTimelinePhaseDef { PhaseId = "sibling" };
                var flow = new SkillFlowDef { Id = 733, Phases = { selected, sibling } };
                asset.dataList = new[] { flow };
                var stages = MobaSkillFlowStructure.Read(flow, 0);
                Assert.That(MobaSkillFlowTimelineBinding.DescribeChange(selected.Timeline, compiled), Does.Contain("800 → 3208 ms"));
                Assert.That(selected.MobaLogicTimeline, Is.Null);
                using var serialized = new SerializedObject(asset);
                Assert.That(MobaSkillFlowTimelineBinding.ApplyBinding(serialized, stages[1].Path, selected, logic), Is.False);
                Assert.That(MobaSkillFlowTimelineBinding.ApplyBinding(serialized, stages[0].Path, selected, logic), Is.True);
                Assert.That(selected.MobaLogicTimeline, Is.SameAs(logic));
                Assert.That(sibling.MobaLogicTimeline, Is.Null);
                Assert.That(selected.Timeline.DurationMs, Is.EqualTo(800));
                Assert.That(selected.ToDto().Timeline.RecoveryStartMs, Is.EqualTo(400));
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                Assert.That(((SkillTimelinePhaseDef)asset.dataList[0].Phases[0]).MobaLogicTimeline, Is.Null);
            }
            finally
            {
                Undo.ClearUndo(asset);
                Object.DestroyImmediate(asset);
            }
        }

        private static string CreateTimelineTestDirectory()
        {
            var run = Environment.GetEnvironmentVariable("ABILITYKIT_TEST_ARTIFACT_ROOT") ??
                Path.Combine(MobaSkillPipelineExporter.RepositoryRoot(), "local/Logs/unity-manual");
            var directory = Path.Combine(run, "timeline-binding-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }

        [Test]
        public void FlowWorkbench_DiffFollowsStableStageIdsAndShowsChangedTimelinePoints()
        {
            var timeline = new SkillTimelinePhaseDef { PhaseId = "shot" };
            timeline.Timeline.DurationMs = 500;
            timeline.Timeline.Events = new[] { new SkillTimelineEventDTO { AtMs = 120, EffectId = 33 } };
            var sequence = new SkillSequencePhaseDef { PhaseId = "nested", Children = { timeline } };
            var delay = new SkillDelayPhaseDef { PhaseId = "wait" };
            var flow = new SkillFlowDef { Id = 7, Phases = { delay, sequence } };
            var published = JObject.FromObject(MobaSkillPipelineExporter.CompileFlow(flow)).ToObject<SkillFlowDTO>();
            Assert.That(MobaSkillFlowComparison.SameFlow(MobaSkillPipelineExporter.CompileFlow(flow), published), Is.True);

            flow.Phases.Reverse();
            timeline.Timeline.DurationMs = 600;
            timeline.Timeline.Events = new[] { new SkillTimelineEventDTO { AtMs = 200, EffectId = 44 } };
            var current = MobaSkillPipelineExporter.CompileFlow(flow);
            Assert.That(MobaSkillFlowComparison.SameFlow(current, published), Is.False);
            Assert.That(MobaSkillFlowComparison.SameFlowFields(current, published), Is.True);
            var changed = MobaSkillFlowComparison.Changes(current, published, 2).Single(change => change.Current?.Id == "shot");
            Assert.That(changed.Published.Path, Is.EqualTo("phases[1].children[0]"));
            Assert.That(changed.Current.AuthorPath, Is.EqualTo("dataList.Array.data[2].Phases.Array.data[0].Children.Array.data[0]"));
            Assert.That(changed.Detail, Does.Contain("500 → 600 ms").And.Contain("120ms / #33").And.Contain("200ms / #44"));
            Assert.That(MobaSkillFlowComparison.Changes(current, current, 2), Is.Empty);
        }

        [Test]
        public void FlowWorkbench_ValidatesDraftAgainstPublishedTriggersAndLocatesNestedStage()
        {
            var paths = new[] { Absolute(PublishedPath(Flows)), Absolute(MobaSkillPipelineExporter.FlowAsset) };
            var before = paths.Select(File.GetLastWriteTimeUtc).ToArray();
            var repeated = new SkillRepeatPhaseDef
            {
                RepeatCount = 2,
                Phase = new SkillRulePlanPhaseDef { PhaseId = "execute", TriggerIds = new[] { int.MaxValue } }
            };
            var current = MobaSkillPipelineExporter.CompileFlow(new SkillFlowDef { Id = 7, Phases = { repeated } });
            var (config, triggers) = MobaExplainWorkbenchTools.ReadPublishedValidationInputs();
            var report = new MobaRuntimeValidationReport();
            MobaBattleConfigReferenceValidator.ValidateSkillFlow(config, triggers, report, new SkillFlowMO(current), "flow", 42);
            Assert.That(report.ErrorCount, Is.EqualTo(1));
            var path = report.Entries.Single().Path.Substring("flow.".Length);
            var stage = MobaSkillFlowComparison.FindDiagnosticStage(MobaSkillFlowComparison.Stages(current, 3), path);
            Assert.That(stage.Id, Is.EqualTo("execute"));
            Assert.That(stage.AuthorPath, Is.EqualTo("dataList.Array.data[3].Phases.Array.data[0].Phase"));
            Assert.That(MobaSkillFlowComparison.FindDiagnosticTrigger(current, path), Is.EqualTo(int.MaxValue));
            Assert.That(MobaSkillFlowComparison.FindDiagnosticTrigger(current, "phases[0].repeat.repeatCount"), Is.Zero);
            Assert.That(paths.Select(File.GetLastWriteTimeUtc), Is.EqualTo(before));
        }

        [Test]
        public void FlowWorkbench_LocalApplicationConfirmsLoadedPublishedFlowAndRejectsDifferentGeneration()
        {
            var json = File.ReadAllText(Absolute(PublishedPath(Flows)));
            var snapshot = MobaLocalBattleFlowApplication.Snapshot.Parse(json);
            var (config, triggers) = MobaExplainWorkbenchTools.ReadPublishedValidationInputs();
            Assert.DoesNotThrow(() => snapshot.Validate(config, triggers));
            Assert.DoesNotThrow(() => snapshot.ConfirmLoaded(config));
            Assert.That(MobaLocalBattleFlowApplication.Snapshot.Parse(JArray.Parse(json).ToString()).Revision, Is.EqualTo(snapshot.Revision));
            var changed = JArray.Parse(json);
            var timeline = changed.Descendants().OfType<JObject>().First(row => row["DurationMs"]?.Type == JTokenType.Integer && row["Events"] is JArray);
            timeline["DurationMs"] = timeline.Value<int>("DurationMs") + 1;
            var modified = MobaLocalBattleFlowApplication.Snapshot.Parse(changed.ToString());
            Assert.That(modified.Revision, Is.Not.EqualTo(snapshot.Revision));
            Assert.Throws<InvalidOperationException>(() => modified.ConfirmLoaded(config));
            Assert.Throws<InvalidDataException>(() => MobaLocalBattleFlowApplication.Snapshot.Parse("[{\"Id\":1},{\"Id\":1}]"));

            var flowId = config.GetAllSkills().First(skill => skill.CastFlowId > 0).CastFlowId;
            var bound = changed.OfType<JObject>().Single(row => row.Value<int>("Id") == flowId);
            bound["PipelineContinuousTagTemplateId"] = int.MaxValue;
            var invalid = MobaLocalBattleFlowApplication.Snapshot.Parse(changed.ToString());
            Assert.That(Assert.Throws<InvalidDataException>(() => invalid.Validate(config, triggers)).Message,
                Does.Contain("pipelineContinuousTagTemplateId"));
            bound.Remove();
            var missing = MobaLocalBattleFlowApplication.Snapshot.Parse(changed.ToString());
            Assert.That(Assert.Throws<InvalidDataException>(() => missing.Validate(config, triggers)).Message,
                Does.Contain($"#{flowId}"));
        }

        [Test]
        public void FlowWorkbench_ValidatesProductionAndCancelsPublishWithoutWriting()
        {
            var paths = new[] { Absolute(PublishedPath(Flows)),
                Path.Combine(MobaSkillPipelineExporter.RepositoryRoot(), "src/AbilityKit.Demo.Moba.Console/Configs/moba/skill_flows.json") };
            Assert.That(paths.All(File.Exists), Is.True);
            var before = paths.Select(File.GetLastWriteTimeUtc).ToArray();
            Assert.That(MobaSkillPipelineExporter.ValidateSavedSource(), Is.GreaterThan(0));
            MobaSkillPipelineExporter.PublishFromInspector(_ => false);
            Assert.That(paths.Select(File.GetLastWriteTimeUtc), Is.EqualTo(before));
        }

        [Test]
        public void RuntimeCheck_LoadsPublishedConfigurationWithoutWritingArtifacts()
        {
            var paths = new[] { PublishedPath(Flows), PublishedPath(Triggers), PublishedPath(Skills) }.Select(Absolute).ToArray();
            var before = paths.Select(File.GetLastWriteTimeUtc).ToArray();
            var report = MobaExplainWorkbenchTools.ValidatePublished();
            Assert.That(report.ErrorCount, Is.Zero, report.FormatAllEntries(20));
            Assert.That(paths.Select(File.GetLastWriteTimeUtc), Is.EqualTo(before));
        }

        private static ExplainResolveResult Resolve(MobaExplainWorkbench workbench, PipelineItemKey key)
        {
            Assert.That(workbench.TryResolve(ExplainResolveRequest.For(key), out var result));
            return result;
        }

        private static IEnumerable<ExplainNode> Flatten(ExplainNode node) =>
            new[] { node }.Concat(node.Children.SelectMany(Flatten));
    }
}
