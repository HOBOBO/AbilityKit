using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AbilityKit.Ability.Config;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Explain.Editor;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.BattleScenario;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Scenario;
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
        public void PreviewExecutionEvidence_SourceRequiresMatchingVersionsAndOneStableReference()
        {
            var point = new SkillPhaseDTO
            {
                Type = (int)SkillPhaseType.Timeline, PhaseId = "strike",
                Timeline = new SkillTimelinePhaseDTO { DurationMs = 650, Events = new[] { new SkillTimelineEventDTO { EffectId = 7 } } }
            };
            var sequence = new SkillPhaseDTO { Type = (int)SkillPhaseType.Sequence, PhaseId = "sequence", Children = new[] { point } };
            var cast = Flow(20, sequence);
            var other = Flow(21, new SkillPhaseDTO
            {
                Type = (int)SkillPhaseType.RulePlan, PhaseId = "repeat-rule",
                RulePlan = new SkillRulePlanPhaseDTO { TriggerIds = new[] { 7 } }
            });
            var row = new MobaSkillPreviewEvidence.Row(4, 41, "Rule", MobaSkillPreviewEvidence.Route.Trigger, 7, observedRule: true);
            var source = MobaSkillPreviewEvidence.FindFlowSource(row, "A", "A", "A", null, cast);
            Assert.That((source.FlowId, source.PhaseId), Is.EqualTo((20, "strike")));
            Assert.That(source.Note, Does.Contain("不是本次执行阶段的证明"));
            Assert.That(MobaSkillPreviewEvidence.FindFlowSource(row, "A", "A", "A", cast, cast).PhaseId, Is.EqualTo("strike"));
            Assert.That(MobaSkillPreviewEvidence.FindFlowSource(row, "A", "A", "A", other, cast).FlowId, Is.Zero);
            Assert.That(MobaSkillPreviewEvidence.FindFlowSource(row, "A", "B", "B", null, cast).FlowId, Is.Zero);
            Assert.That(MobaSkillPreviewEvidence.FindFlowSource(row, "A", "A", "B", null, cast).FlowId, Is.Zero);
            Assert.That(MobaSkillPreviewEvidence.FindFlowSource(row, null, "A", "A", null, cast).FlowId, Is.Zero);
            var cue = new MobaSkillPreviewEvidence.Row(4, 41, "Cue", MobaSkillPreviewEvidence.Route.Trigger, 7);
            Assert.That(MobaSkillPreviewEvidence.FindFlowSource(cue, "A", "A", "A", null, cast).FlowId, Is.Zero);
            var unowned = new MobaSkillPreviewEvidence.Row(4, 0, "Rule", MobaSkillPreviewEvidence.Route.Trigger, 7, observedRule: true);
            Assert.That(MobaSkillPreviewEvidence.FindFlowSource(unowned, "A", "A", "A", null, cast).FlowId, Is.Zero);
            point.PhaseId = null;
            Assert.That(MobaSkillPreviewEvidence.FindFlowSource(row, "A", "A", "A", null, cast).FlowId, Is.Zero);

            static SkillFlowMO Flow(int id, SkillPhaseDTO phase) => new(new SkillFlowDTO { Id = id, Phases = new[] { phase } });
        }

        [Test]
        public void PreviewExecutionEvidence_MatchesScopedActorsRootsAndCommandsRatherThanFrames()
        {
            var scope = new BattleDiagnosticSessionScope("case", "world", 1);
            var other = new BattleDiagnosticSessionScope("case", "other", 1);
            var cast = new BattleDiagnosticSkillExecutionPayload(27, BattleDiagnosticSkillExecutionStage.CastStarted, 1, 1, 1);
            var query = new BattleDiagnosticTargetSearchPayload(27, 7, 3, 1, 1, "7", "保留候选与排除记录");
            var unassigned = new BattleDiagnosticTargetSearchPayload(0, 7, 3, 0, 0, "", "未标记命令");
            var damage = new BattleDiagnosticDamageCalculationPayload(BattleDiagnosticDamageStage.Completed, 0, 0, 0, 0, 0, 4294967296L);
            var events = new[]
            {
                new BattleDiagnosticEvent(scope, 2, 1, 0, EventKind.TargetSearch, BattleDiagnosticEventChannel.Targeting,
                    BattleDiagnosticEventOutcome.Succeeded, sourceActorId: 5, configId: 71,
                    payload: BattleDiagnosticEventPayload.FromTargetSearch(in query)),
                new BattleDiagnosticEvent(scope, 3, 2, 0, EventKind.SkillRuntimeStarted, BattleDiagnosticEventChannel.Skill,
                    BattleDiagnosticEventOutcome.None, sourceActorId: 5, configId: 31, rootContextId: 41,
                    payload: BattleDiagnosticEventPayload.FromSkillExecution(in cast)),
                Damage(scope, 3, 5, 41),
                Damage(scope, 4, 6, 41),
                Damage(other, 5, 5, 41),
                Damage(scope, 6, 5, 42),
                new BattleDiagnosticEvent(scope, 4, 7, 0, EventKind.TargetSearch, BattleDiagnosticEventChannel.Targeting,
                    BattleDiagnosticEventOutcome.Failed, sourceActorId: 5, configId: 72,
                    payload: BattleDiagnosticEventPayload.FromTargetSearch(in unassigned))
            };
            var cue = new MobaPresentationCueSnapshotEntry { SourceActorId = 5, RootContextId = 41, TriggerId = 95 };
            var unrelatedCue = new MobaPresentationCueSnapshotEntry { SourceActorId = 5, RootContextId = 42, TriggerId = 96 };
            var rows = MobaSkillPreviewEvidence.Read(31, events, new[] { (4, cue), (4, unrelatedCue) }, 5).ToArray();
            Assert.That(rows, Has.Length.EqualTo(5));
            Assert.That(rows.Single(row => row.ConfigId == 71).Root, Is.EqualTo(41));
            Assert.That(rows.Single(row => row.ConfigId == 72).Root, Is.Zero);
            Assert.That(rows.Single(row => row.Text.Contains("扣除 HP")).Root, Is.EqualTo(41));
            Assert.That(rows.Single(row => row.ConfigId == 95).Editor, Is.EqualTo(MobaSkillPreviewEvidence.Route.Trigger));

            var ambiguous = events.Append(new BattleDiagnosticEvent(scope, 5, 8, 0, EventKind.SkillRuntimeStarted,
                BattleDiagnosticEventChannel.Skill, BattleDiagnosticEventOutcome.None, sourceActorId: 5, configId: 32,
                rootContextId: 42, payload: BattleDiagnosticEventPayload.FromSkillExecution(in cast)));
            var ambiguousRows = MobaSkillPreviewEvidence.Read(31, ambiguous, Array.Empty<(int, MobaPresentationCueSnapshotEntry)>(), 5);
            Assert.That(ambiguousRows.Any(row => row.ConfigId == 71 && row.Root > 0), Is.False);

            BattleDiagnosticEvent Damage(BattleDiagnosticSessionScope eventScope, long sequence, int source, long root) =>
                new(eventScope, 4, sequence, 0, EventKind.Damage, BattleDiagnosticEventChannel.DamageAndHeal,
                    BattleDiagnosticEventOutcome.Succeeded, sourceActorId: source, targetActorId: 7, rootContextId: root,
                    payload: BattleDiagnosticEventPayload.FromDamageCalculation(in damage));
        }

        [Test]
        public void PreviewRuleRerun_MatchesNewFrameAndRootButRejectsAmbiguousCasts()
        {
            var initial = Read(41, 8).Single(row => row.ObservedRule);
            var nextRows = Read(73, 12).Where(row => MobaSkillPreviewEvidence.SameRuleObservation(initial, row)).ToArray();
            var match = MobaSkillPreviewEvidence.FindUniqueRerunMatch(initial, true, nextRows);
            Assert.That((match?.Frame, match?.Root), Is.EqualTo(((int?)12, (long?)73)));
            Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(initial, false, nextRows), Is.Null);
            Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(initial, true, Array.Empty<MobaSkillPreviewEvidence.Row>()), Is.Null);
            Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(initial, true, nextRows.Concat(nextRows).ToArray()), Is.Null);

            var sameTimeOtherStage = Read(73, 12, stage: BattleDiagnosticTriggerAnalysisStage.Plan).Single(row => row.ObservedRule);
            Assert.That(MobaSkillPreviewEvidence.SameRuleObservation(initial, sameTimeOtherStage), Is.False);
            var sameTimeOtherActor = Read(73, 12, actor: 6).Single(row => row.ObservedRule);
            Assert.That(MobaSkillPreviewEvidence.SameRuleObservation(initial, sameTimeOtherActor), Is.False);
            var twoCasts = Read(73, 12, extraCast: true).Where(row => row.ObservedRule).ToArray();
            Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(initial, true, twoCasts), Is.Null,
                "两次施法但只采到一条规则，也不能确认是同一次施法。");
            Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(twoCasts.Single(), true, nextRows), Is.Null);

            static IEnumerable<MobaSkillPreviewEvidence.Row> Read(long root, int frame, long actor = 5, bool extraCast = false,
                BattleDiagnosticTriggerAnalysisStage stage = BattleDiagnosticTriggerAnalysisStage.Execution)
            {
                var scope = new BattleDiagnosticSessionScope("case", "world", 1);
                var rule = new BattleDiagnosticTriggerAnalysisPayload(95, 0, 0, stage, BattleDiagnosticTriggerAnalysisResult.Passed);
                var events = new List<BattleDiagnosticEvent>
                {
                    Cast(frame - 1, root),
                    new(scope, frame, 2, 0, EventKind.TriggerAnalysis, BattleDiagnosticEventChannel.Trigger,
                        BattleDiagnosticEventOutcome.Succeeded, sourceActorId: actor, configId: 95, rootContextId: root,
                        payload: BattleDiagnosticEventPayload.FromTriggerAnalysis(in rule))
                };
                if (extraCast) events.Add(Cast(frame + 1, root + 1));
                return MobaSkillPreviewEvidence.Read(31, events, Array.Empty<(int, MobaPresentationCueSnapshotEntry)>(), frame + 1);

                BattleDiagnosticEvent Cast(int start, long castRoot) => new(scope, start, start, 0, EventKind.SkillRuntimeStarted,
                    BattleDiagnosticEventChannel.Skill, BattleDiagnosticEventOutcome.None, sourceActorId: actor,
                    configId: 31, rootContextId: castRoot);
            }
        }

        [Test]
        public void PreviewRuleRerun_JhinTrapResamplesExactCaseAndSeeksRuleFrame()
        {
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                const string caseId = "jhin-e-delayed-detonation";
                window.FocusSkill(30010301, false, "烬 E");
                window.RefreshLibrary();
                var entry = window.FocusedCases.Single(item => item.CaseId == caseId);
                window.OpenFocusedCase(entry.Path);
                Assert.That(window.LoadPendingPreview(), Is.True);
                var before = MobaSkillPreviewWindow.CurrentObservation.Capture;
                var rows = MobaSkillPreviewEvidence.Read(30010301, before.Observations.Events,
                    Array.Empty<(int, MobaPresentationCueSnapshotEntry)>(), before.Timeline.Frames.Count - 1).ToArray();
                var rule = rows.First(row => row.ConfigId == 30010301 && row.RuleContext.UniqueCast &&
                    rows.Count(candidate => MobaSkillPreviewEvidence.SameRuleObservation(row, candidate)) == 1);
                Assert.That(rule.Frame, Is.GreaterThan(0));

                window.RequestPublishedEvidenceRerun(new MobaSkillPreviewWindow.EvidenceRerun(entry, rule, true), importBeforeRefresh: false);
                window.RefreshLibrary();
                Assert.That(window.LoadPendingPreview(), Is.True);
                var after = MobaSkillPreviewWindow.CurrentObservation;
                Assert.That(window.SelectedPreviewPath, Is.EqualTo(entry.Path));
                Assert.That(after.Capture, Is.Not.SameAs(before));
                Assert.That(window.PlaybackCursor, Is.EqualTo(rule.Frame));
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void PreviewQueryRerun_RejectsUnattributedAndRepeatedQueriesAndComparesSelectedActors()
        {
            var before = Query(8, 41, 5, 71, true, "6,7");
            var after = Query(12, 73, 5, 71, true, "6,8");
            var match = MobaSkillPreviewEvidence.FindUniqueRerunMatch(before, true, new[] { after });
            Assert.That((match?.Frame, match?.Root), Is.EqualTo(((int?)12, (long?)73)));
            Assert.That(MobaSkillPreviewEvidence.SameQuerySelection(before.QueryContext.Search, after.QueryContext.Search), Is.False);
            Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(before, false, new[] { after }), Is.Null);
            Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(before, true, new[] { after, after }), Is.Null);
            Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(before, true, Array.Empty<MobaSkillPreviewEvidence.Row>()), Is.Null);
            Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(before, true, new[] { Query(12, 0, 5, 71, false, "6,8") }), Is.Null);
            Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(before, true, new[] { Query(12, 73, 5, 71, false, "6,8") }), Is.Null);
            Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(before, true, new[] { Query(12, 73, 9, 71, true, "6,8") }), Is.Null);
            Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(before, true, new[] { Query(12, 73, 5, 72, true, "6,8") }), Is.Null);

            static MobaSkillPreviewEvidence.Row Query(int frame, long root, long actor, int id, bool unique, string selected) =>
                new(frame, root, "查询", MobaSkillPreviewEvidence.Route.Query, id, category: MobaSkillPreviewEvidence.Kind.Query,
                    queryContext: (actor, unique, new BattleDiagnosticTargetSearchPayload(0, 0, 4, 3, 2, selected, "")));
        }

        [Test]
        public void PreviewQueryRerun_AnnieResamplesOriginalCaseAndReadsPublishedQuery()
        {
            const int skillId = 30030201;
            const int queryId = 52030101;
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.FocusSkill(skillId, false, "安妮 Q");
                window.RefreshLibrary();
                var entry = window.FocusedCases.Single(item => item.CaseId == "annie-q");
                window.OpenFocusedCase(entry.Path);
                Assert.That(window.LoadPendingPreview(), Is.True);
                var firstCapture = MobaSkillPreviewWindow.CurrentObservation.Capture;
                var firstQueries = Queries(firstCapture);
                Assert.That(firstQueries, Is.Not.Empty);
                var before = firstQueries[0];
                Assert.That(before.QueryContext.UniqueCast, Is.True);
                Assert.That(before.QueryContext.Search.SelectedCount, Is.Positive);
                var revision = firstCapture.QueryRevisions[queryId];
                Assert.That(revision, Has.Length.EqualTo(64));
                var baseline = new MobaSkillPreviewWindow.EvidenceRerun(entry, before, firstQueries.Length == 1, revision);
                Assert.That(baseline.MatchesCase(entry.Path + ".other", entry.CaseId), Is.False);
                Assert.That(baseline.MatchesCase(entry.Path, entry.CaseId + "-other"), Is.False);

                window.RequestPublishedEvidenceRerun(baseline, importBeforeRefresh: false);
                window.RefreshLibrary();
                Assert.That(window.LoadPendingPreview(), Is.True);
                var secondCapture = MobaSkillPreviewWindow.CurrentObservation.Capture;
                var secondQueries = Queries(secondCapture);
                Assert.That(window.SelectedPreviewPath, Is.EqualTo(entry.Path));
                Assert.That(secondCapture, Is.Not.SameAs(firstCapture));
                Assert.That(secondCapture.QueryRevisions[queryId], Is.EqualTo(revision));
                Assert.That(secondQueries, Has.Length.EqualTo(firstQueries.Length));
                Assert.That(window.PlaybackCursor, Is.EqualTo(secondQueries.Length == 1 ? secondQueries[0].Frame : 0));
                for (var index = 0; index < firstQueries.Length; index++)
                    Assert.That(MobaSkillPreviewEvidence.SameQuerySelection(firstQueries[index].QueryContext.Search,
                        secondQueries[index].QueryContext.Search), Is.True);
            }
            finally { Object.DestroyImmediate(window); }

            static MobaSkillPreviewEvidence.Row[] Queries(MobaBattleScenarioCapture.Result capture) =>
                MobaSkillPreviewEvidence.Read(skillId, capture.Observations.Events,
                    Array.Empty<(int, MobaPresentationCueSnapshotEntry)>(), capture.Timeline.Frames.Count - 1)
                    .Where(row => row.Category == MobaSkillPreviewEvidence.Kind.Query && row.ConfigId == queryId && row.Root > 0).ToArray();
        }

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
                var ruleRows = MobaSkillPreviewEvidence.Read(30010301, capture.Observations.Events,
                    Array.Empty<(int, MobaPresentationCueSnapshotEntry)>(), capture.Timeline.Frames.Count - 1).ToArray();
                var castRule = ruleRows.First(row => row.ObservedRule && row.ConfigId == 30010301);
                var castSource = window.ResolveEvidenceFlow(castRule);
                Assert.That((castSource.FlowId, castSource.PhaseId), Is.EqualTo((30010301, "skill_30010301_action")), castSource.Note);
                var callbackRule = ruleRows.First(row => row.ObservedRule && row.ConfigId == 30010311);
                Assert.That(window.ResolveEvidenceFlow(callbackRule).FlowId, Is.Zero);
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
                details.Acceptance.Register(details.Bindings.Single());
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
        public void HfsmTimelineRequest_RecognizesCompiledAndNamedActionsWithoutInferringFromTags()
        {
            var name = TriggeringConstants.Actions.SetHfsmParameter;
            var content = new MobaExplainPublishedContent();
            var aggregate = new JObject { ["Triggers"] = new JArray(HfsmRequestResource.Rule(1),
                new JObject { ["TriggerId"] = 3, ["eventTag"] = name }) };
            content.Load(table => table == Triggers ? aggregate.ToString() : "[]", new[] { "ability/rules/request.json" },
                _ => "{\"id\":2,\"actions\":[{\"type\":\"" + name + "\",\"parameter_id\":4,\"value\":1}]}");
            Assert.That(content.Issues, Is.Empty);
            Assert.That(MobaSkillFlowTimelineBinding.ContainsHfsmRequest(1, content), Is.True);
            Assert.That(MobaSkillFlowTimelineBinding.ContainsHfsmRequest(2, content), Is.True);
            Assert.That(MobaSkillFlowTimelineBinding.ContainsHfsmRequest(3, content), Is.False);
        }

        [Test]
        public void PublishedTriggerSnapshot_UsesExpandedTreeAndDirectoryOverridesAndClearsOnReload()
        {
            var content = new MobaExplainPublishedContent();
            var reference = HfsmRequestResource.Rule(1);
            var leaf = new JObject { ["Kind"] = "Action", ["Action"] = reference["Actions"][0].DeepClone() };
            var root = new JObject { ["Kind"] = "Succeed", ["Children"] = new JArray(new JObject { ["Ref"] = "request" }) };
            var tree = new JObject { ["TriggerId"] = 2, ["ExecutionRoot"] = root };
            var hidden = HfsmRequestResource.Rule(3);
            hidden["ExecutionRoot"] = new JObject { ["Kind"] = "Sequence", ["Children"] = new JArray() };
            var aggregate = new JObject { ["Triggers"] = new JArray(reference, tree, hidden),
                ["Nodes"] = new JObject { ["request"] = leaf } };
            var path = "ability/rules/override.json";
            content.Load(table => table == Triggers ? aggregate.ToString() : "[]", new[] { path },
                _ => "{\"id\":1,\"name\":\"override\",\"actions\":[]}");
            Assert.That(content.Issues, Is.Empty);
            Assert.That(content.RulePath(1), Does.EndWith(path));
            Assert.That(content.Find(Triggers, 1).Value<string>("name"), Is.EqualTo("override"));
            Assert.That(content.TryGetTriggerPlan(1, out _), Is.True);
            Assert.That(MobaSkillFlowTimelineBinding.ContainsHfsmRequest(1, content), Is.False);
            Assert.That(MobaSkillFlowTimelineBinding.ContainsHfsmRequest(2, content), Is.True);
            Assert.That(MobaSkillFlowTimelineBinding.ContainsHfsmRequest(3, content), Is.False);
            content.Load(table => table == Triggers ? aggregate.ToString() : "[]");
            Assert.That(content.RulePath(1), Is.Null);
            Assert.That(MobaSkillFlowTimelineBinding.ContainsHfsmRequest(1, content), Is.True);
            content.Load(table => table == Triggers ? aggregate.ToString() : "[]", new[] { path }, _ => "{");
            Assert.That(content.Issues, Is.Not.Empty);
            Assert.That(content.TryGetTriggerPlan(1, out _), Is.False);
            Assert.That(MobaSkillFlowTimelineBinding.ContainsHfsmRequest(1, content), Is.False);
        }

        [Test]
        public void PublishedTriggerSnapshot_MatchesRuntimeEffectiveActionsAndReusesUnchangedRefresh()
        {
            var content = new MobaExplainPublishedContent();
            content.Refresh();
            var runtime = MobaExplainWorkbenchTools.ReadPublishedTriggerPlans();
            var records = content.TriggerPlans;
            Assert.That(records.Select(record => record.TriggerId), Is.EquivalentTo(runtime.Records.Select(record => record.TriggerId)));
            foreach (var expected in runtime.Records)
            {
                Assert.That(content.TryGetTriggerPlan(expected.TriggerId, out var actual), Is.True);
                Assert.That(MobaEffectiveTriggerActions.Enumerate(actual, "rule").Select(leaf => (leaf.Action.Id.Value, leaf.Path)),
                    Is.EqualTo(MobaEffectiveTriggerActions.Enumerate(expected, "rule").Select(leaf => (leaf.Action.Id.Value, leaf.Path))),
                    $"Trigger #{expected.TriggerId}");
            }
            content.Refresh();
            Assert.That(content.TriggerPlans, Is.SameAs(records));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HfsmTimelineRequest_BattlePreviewSeparatesRequestAndStateAndSkipsCancelledMarker(bool cancelBeforeMarker)
        {
            const int skillId = 30020201;
            const int requestId = 99919001;
            var content = new MobaExplainPublishedContent();
            content.Refresh();
            var castId = content.Find(Skills, skillId).Value<int>("CastFlowId");
            var changedRow = (JObject)content.Find(Flows, castId).DeepClone();
            var logic = JObject.FromObject(new
            {
                schemaVersion = 1, runtimeType = "logic", length = 1.2,
                groups = new[] { new { active = true, tracks = new[] { new { type = "AbilityKit.ActionEditorImpl.SignalTrack",
                    active = true, clips = new[] { new { type = "AbilityKit.ActionEditorImpl.ExecuteEffect",
                        runtimeType = "logic", start = 0.3, args = new { effectId = requestId.ToString() } } } } } } }
            });
            var timeline = MobaActionTimelineCompiler.CompileLogicPhase(logic.ToString());
            Assert.That(timeline.Events.Single().AtMs, Is.EqualTo(300));
            changedRow["Phases"].Single(phase => phase["Timeline"] != null)["Timeline"] = JObject.FromObject(timeline);
            var (configs, _) = MobaExplainWorkbenchTools.ReadPublishedValidationInputs();
            ((IntKeyConfigTable<SkillFlowMO>)configs.GetTable<SkillFlowMO>()).Add(castId, new SkillFlowMO(changedRow.ToObject<SkillFlowDTO>()));

            var cast = new TestTimelineStep { AtMs = 100, Action = "cast_skill", ActorAlias = "caster", Slot = 2,
                Position = new TestVector3(5, 0, 0), Direction = new TestVector3(1, 0, 0) };
            var cancel = new TestTimelineStep { AtMs = 200, Action = "cancel", ActorAlias = "caster", Slot = cast.Slot };
            var scenario = new TestScenario
            {
                CaseId = "hfsm-timeline-request", Seed = 17, Actors = new[] { new TestActor { Alias = "caster", PlayerId = "player_1", TeamId = 1,
                    HeroId = 3002, Position = new TestVector3(0, 0, 0) } },
                Timeline = cancelBeforeMarker ? new[] { cast, cancel } : new[] { cast },
                Execution = new TestExecutionSpec { EndCondition = new TestEndCondition { Kind = TestEndConditionKinds.Duration, DurationMs = 850 } }
            };
            var fixtureRule = HfsmRequestResource.Rule(requestId);
            var capture = MobaBattleScenarioCapture.Capture(scenario, configs, skillId, new HfsmRequestResource(fixtureRule));
            Assert.That(capture.InputRejections, Is.Empty);
            var rows = MobaSkillPreviewEvidence.Read(skillId, capture.Observations.Events,
                Array.Empty<(int, MobaPresentationCueSnapshotEntry)>(), capture.Timeline.Frames.Count - 1,
                capture.HfsmRequestRules.Contains).ToArray();
            var transitions = MobaSkillPreviewEvidence.ReadHfsmTransitions(skillId, capture.Timeline.Frames).ToArray();
            var start = transitions.Single(row => row.Detail.Contains("→ life/alive/action/casting.powpow"));
            var requests = rows.Where(row => row.ConfigId == requestId && row.Category == MobaSkillPreviewEvidence.Kind.Hfsm).ToArray();
            var switches = transitions.Where(row => row.Detail.Contains("→ life/alive/action/casting.fishbones")).ToArray();
            if (cancelBeforeMarker)
            {
                Assert.That(rows.Any(row => row.Text.Contains("施放中断") || row.Text.Contains("施放失败")), Is.True);
                Assert.That(requests, Is.Empty);
                Assert.That(switches, Is.Empty);
            }
            else
            {
                Assert.That(requests.Length, Is.EqualTo(1), string.Join("\n", rows.Select(row => $"F{row.Frame} R{row.Root}: {row.Text} {row.Detail}")));
                Assert.That(switches.Length, Is.EqualTo(1), string.Join("\n", transitions.Select(row => $"F{row.Frame} R{row.Root}: {row.Detail}")));
                var request = requests.Single();
                var transition = switches.Single();
                Assert.That(request.Text, Does.Contain("Plan / Passed"));
                Assert.That(request.Frame, Is.GreaterThan(start.Frame));
                Assert.That(transition.Frame, Is.EqualTo(request.Frame));
                Assert.That(transition.Root, Is.EqualTo(request.Root));
            }
        }

        [Test]
        public void FlowWorkbench_FullPipelineShowsBoundActionEditorPointsAndSource()
        {
            const int skillId = 30010605;
            var window = ScriptableObject.CreateInstance<MobaSkillFlowWorkbench>();
            try
            {
                window.SelectTarget(skillId, skillId, "skill_30010605_reload");
                window.CreateGUI();
                var preview = window.rootVisualElement.Q<VisualElement>("skillflow-actioneditor-preview");
                Assert.That(preview, Is.Not.Null);
                Assert.That(preview.Q<IMGUIContainer>("skillflow-stage-track-preview"), Is.Not.Null);
                var labels = preview.Query<Label>().ToList();
                Assert.That(labels.Any(label => label.text == "2500 ms · 2 个逻辑打点"), Is.True);
                Assert.That(labels.Any(label => label.text.StartsWith("0 ms · ", StringComparison.Ordinal) &&
                    label.tooltip == "Trigger #30010014"), Is.True);
                Assert.That(labels.Any(label => label.text.StartsWith("2500 ms · ", StringComparison.Ordinal) &&
                    label.text.Contains("HFSM 请求") && label.tooltip == "Trigger #30010007"), Is.True);
                var open = preview.Q<Button>("skillflow-open-actioneditor");
                Assert.That(open, Is.Not.Null);
                Assert.That(open.tooltip, Is.EqualTo(MobaSkillFlowTimelineBinding.Folder + "/flow_30010605_reload.json"));
                Assert.That(AssetDatabase.LoadAssetAtPath<TextAsset>(open.tooltip), Is.Not.Null);
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        [Test]
        public void FlowWorkbench_ComplexFlowDrawsOrderedStagesAndKeepsPublishedLianPoContract()
        {
            const int skillId = 10010301;
            var authored = AssetDatabase.LoadAssetAtPath<SkillFlowSO>(MobaSkillPipelineExporter.FlowAsset)
                .dataList.Single(row => row.Id == skillId);
            var content = new MobaExplainPublishedContent();
            content.Refresh();
            Assert.That(JToken.DeepEquals(JToken.FromObject(authored.ToDto()),
                JToken.FromObject(content.Find(Flows, skillId).ToObject<SkillFlowDTO>())), Is.True);
            var window = ScriptableObject.CreateInstance<MobaSkillFlowWorkbench>();
            try
            {
                window.SelectTarget(skillId, 0, null);
                window.CreateGUI();
                var canvas = window.rootVisualElement.Q<ScrollView>("skillflow-canvas");
                var nodes = canvas.Query<Button>("skillflow-stage-node").ToList();
                const string sequence = "lp_skill_3_";
                Assert.That(nodes.Skip(2).Select(node => node.userData), Is.EqualTo(new[] { sequence + "stages",
                    sequence + "stage_1", sequence + "wait_after_stage_1", sequence + "stage_2",
                    sequence + "wait_after_stage_2", sequence + "stage_3" }));
                Assert.That(nodes.Where(node => node.userData is string id && id.Contains("wait_after_stage"))
                    .All(node => node.Query<Label>().ToList().Any(label => label.text.Contains("等槽位 1、2 空闲"))), Is.True);
                var timelines = nodes.Where(node => node.tooltip.StartsWith("双击打开 ActionEditor", StringComparison.Ordinal)).ToArray();
                Assert.That(timelines.Length, Is.EqualTo(3));
                for (var index = 0; index < timelines.Length; index++)
                    Assert.That(timelines[index].tooltip, Does.Contain($"/flow_{skillId}_stage_{index + 1}.json"));
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void FlowWorkbench_StageTracksReloadAtTheSameFrameButDoNotShareTimeAcrossStages()
        {
            const int skillId = 10010301;
            var window = ScriptableObject.CreateInstance<MobaSkillFlowWorkbench>();
            try
            {
                window.SelectTarget(skillId, skillId, "lp_skill_3_stage_2");
                window.CreateGUI();
                var selection = StageCard();
                Assert.That(selection.Q<Button>("skillflow-open-actioneditor").tooltip, Does.EndWith("/flow_10010301_stage_2.json"));
                Assert.That(selection.Query<Label>().ToList().Any(label => label.text.Contains("650 ms · 非战斗实演")), Is.True);
                Assert.That(selection.Q<IMGUIContainer>("skillflow-stage-track-preview"), Is.Not.Null);
                window.SelectedStagePreview.SeekFrame(9);
                Click(selection.Q<Button>("skillflow-stage-reload-export"));
                Assert.That(window.SelectedStagePreview.CurrentFrame, Is.EqualTo(9));
                Assert.That(window.SelectedStagePreview.CurrentTimeMs, Is.EqualTo(300));
                Assert.That(StageCard().Q<Button>("skillflow-open-actioneditor").tooltip, Does.EndWith("/flow_10010301_stage_2.json"));

                var nodes = window.rootVisualElement.Q<ScrollView>("skillflow-canvas").Query<Button>("skillflow-stage-node").ToList();
                Click(nodes.Single(node => Equals(node.userData, "lp_skill_3_stage_3")));
                Assert.That(StageCard().Q<Button>("skillflow-open-actioneditor").tooltip, Does.EndWith("/flow_10010301_stage_3.json"));
                Assert.That(StageCard().Query<Label>().ToList().Any(label => label.text.Contains("300 ms · 非战斗实演")), Is.True);
                Assert.That(window.SelectedStagePreview.CurrentFrame, Is.Zero);
                Assert.That(window.SelectedStagePreview.CurrentTimeMs, Is.Zero);

                Click(nodes.Single(node => Equals(node.userData, "lp_skill_3_wait_after_stage_2")));
                Assert.That(StageCard(), Is.Null);

                VisualElement StageCard() => window.rootVisualElement.Q<VisualElement>("skillflow-actioneditor-preview");
                static void Click(Button button) => typeof(Clickable)
                    .GetMethod("Invoke", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(button.clickable, new object[] { null });
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void HfsmTimelineRequest_PublishedJhinReloadShowsCompletionMarkerAndBattleEvidence()
        {
            const int skillId = 30010605;
            const int completionRule = 30010007;
            var authored = AssetDatabase.LoadAssetAtPath<SkillFlowSO>(MobaSkillPipelineExporter.FlowAsset)
                .dataList.Single(row => row.Id == skillId);
            var authoredPhase = (SkillTimelinePhaseDef)authored.Phases.Single();
            Assert.That(AssetDatabase.GetAssetPath(authoredPhase.MobaLogicTimeline),
                Does.EndWith("/flow_30010605_reload.moba.logic.json"));
            var content = new MobaExplainPublishedContent();
            content.Refresh();
            var flow = content.Find(Flows, content.Find(Skills, skillId).Value<int>("CastFlowId"));
            var timeline = flow["Phases"].Single(phase => phase.Value<string>("PhaseId") == "skill_30010605_reload")
                ["Timeline"].ToObject<SkillTimelinePhaseDTO>();
            Assert.That(JToken.DeepEquals(JToken.FromObject(authoredPhase.ToDto().Timeline), JToken.FromObject(timeline)), Is.True);
            var point = MobaSkillFlowTimelineBinding.ReadHfsmRequests(timeline, content).Single();
            Assert.That(point.AtMs, Is.EqualTo(2500));
            Assert.That(point.EffectId, Is.EqualTo(completionRule));

            var scenario = BattleScenarioCompiler.CompileFile(BattleScenarioFiles.FindCase(
                MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), "jhin-passive-magazine"));
            var (configs, _) = MobaExplainWorkbenchTools.ReadPublishedValidationInputs();
            var capture = MobaBattleScenarioCapture.Capture(scenario, configs, skillId);
            Assert.That(capture.InputRejections, Is.Empty);
            var request = MobaSkillPreviewEvidence.Read(skillId, capture.Observations.Events,
                    Array.Empty<(int, MobaPresentationCueSnapshotEntry)>(), capture.Timeline.Frames.Count - 1,
                    capture.HfsmRequestRules.Contains)
                .Single(row => row.Category == MobaSkillPreviewEvidence.Kind.Hfsm && row.ConfigId == completionRule);
            Assert.That(request.Text, Does.Contain("Plan / Passed"));
            var actions = MobaSkillPreviewEvidence.ReadHfsmTransitions(skillId, capture.Timeline.Frames).ToArray();
            Assert.That(actions.Any(row => row.Frame < request.Frame && row.Root == request.Root), Is.True,
                string.Join("\n", actions.Select(row => $"F{row.Frame} R{row.Root}: {row.Text} {row.Detail}")));
        }

        private sealed class HfsmRequestResource : ITextAssetLoader, ITextAssetDirectoryLoader
        {
            private readonly ResourcesTextAssetLoader _resources = new ResourcesTextAssetLoader();
            private readonly JObject _rule;

            internal HfsmRequestResource(JObject rule) => _rule = rule;

            internal static JObject Rule(int id) => JObject.FromObject(new
            {
                TriggerId = id, Priority = 50, Predicate = new { Kind = "none" },
                Actions = new[] { new { ActionId = TriggeringConstants.GetActionId(TriggeringConstants.Actions.SetHfsmParameter).Value,
                    Arity = 2, Args = new { parameter_id = new { Kind = "Const", ConstValue = 4, Scale = 1 },
                        value = new { Kind = "Const", ConstValue = 1, Scale = 1 } }, MaxExecutions = -1, CanBeInterrupted = true } }
            });

            public bool TryLoadText(string path, out string text)
            {
                if (!_resources.TryLoadText(path, out text)) return false;
                if (path == Triggers || path == Triggers + ".json")
                {
                    var aggregate = JObject.Parse(text);
                    ((JArray)aggregate["Triggers"]).Add(_rule.DeepClone());
                    text = aggregate.ToString();
                }
                return true;
            }

            public bool TryLoadBytes(string path, out byte[] bytes) => _resources.TryLoadBytes(path, out bytes);

            public IEnumerable<string> GetTextAssetPaths(string directory, string pattern) =>
                ((ITextAssetDirectoryLoader)_resources).GetTextAssetPaths(directory, pattern);
        }

        [Test]
        public void FlowRevision_EquatesAbsentAndEmptyTimelineEventTagsButKeepsNamedTags()
        {
            const int skillId = 30010301;
            var content = new MobaExplainPublishedContent();
            content.Refresh();
            var skill = content.Find(Skills, skillId);
            var castId = skill.Value<int>("CastFlowId");
            var preCastId = skill.Value<int>("PreCastFlowId");
            var flow = content.Find(Flows, castId).ToObject<SkillFlowDTO>();
            var point = flow.Phases.SelectMany(phase => phase.Timeline?.Events ?? Array.Empty<SkillTimelineEventDTO>()).First();

            var absent = Revision(null);
            Assert.That(absent, Is.Not.Null);
            Assert.That(Revision(string.Empty), Is.EqualTo(absent));
            Assert.That(Revision("commit"), Is.Not.EqualTo(absent));

            string Revision(string tag)
            {
                point.EventTag = tag;
                return MobaSkillFlowRevision.Compute(skillId, preCastId, castId,
                    id => new SkillFlowMO(id == castId ? flow : content.Find(Flows, id).ToObject<SkillFlowDTO>()));
            }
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
        public void MechanismSummary_PassiveUsesEffectiveEventAndPredicateInsteadOfRawFields()
        {
            var content = new MobaExplainPublishedContent();
            var aggregate = JObject.Parse(@"{'Triggers':[
                {'TriggerId':809,'EventName':'test.passive.named','Predicate':{'Kind':'expr','Nodes':[{'Kind':'Const','ConstValue':true}]}},
                {'TriggerId':810,'EventId':123,'Predicate':{'Kind':'expr','Nodes':[]}},
                {'TriggerId':811,'EventId':456}
            ]}");
            content.Load(table => table switch
            {
                Passives => "[{\"Id\":31,\"TriggerIds\":[809,810,811]}]",
                Triggers => aggregate.ToString(),
                _ => "[]"
            }, new[] { "ability/rules/override.json" }, _ =>
                "{\"id\":811,\"event\":\"test.passive.override\",\"actions\":[{\"type\":\"consume_resource\",\"amount\":1}]}");
            Assert.That(content.Issues, Is.Empty);
            var tree = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("moba_passive", "31")).Forest.Roots.Single();
            var summary = tree.Root.SummaryLines.Single(line => line.StartsWith("触发：所有者 Trigger"));
            Assert.That(summary, Does.Contain("#809（事件 test.passive.named [#").And.Contain("有计划级条件"));
            Assert.That(summary, Does.Contain("#810（事件 #123，无计划级条件）"));
            Assert.That(summary, Does.Contain("#811（事件 test.passive.override [#").And.Not.Contain("事件 #456"));
            var rules = tree.RelationOverview.Children.Select(MobaExplainSelectionSection.For).ToArray();
            var conditional = rules.Single(details => details.RuleId == 809);
            Assert.That(conditional.Facts, Does.Contain(("计划级条件", "有计划级条件")));
            Assert.That(rules.Single(details => details.RuleId == 811).Facts.Any(fact =>
                fact.Label == "事件入口" && fact.Value.Contains("test.passive.override")), Is.True);
        }

        [Test]
        public void MechanismSummary_PassiveDoesNotInferEventWhenEffectivePlanIsUnreadable()
        {
            var content = new MobaExplainPublishedContent();
            content.Load(table => table switch
            {
                Passives => "[{\"Id\":31,\"TriggerIds\":[809]}]",
                Triggers => "{\"Triggers\":[{\"TriggerId\":809,\"EventId\":123,\"Predicate\":{\"Kind\":\"unsupported\"}}]}",
                _ => "[]"
            });
            Assert.That(content.Issues, Is.Not.Empty);
            var tree = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("moba_passive", "31")).Forest.Roots.Single();
            Assert.That(tree.Root.SummaryLines.Single(line => line.StartsWith("触发：所有者 Trigger")),
                Does.Contain("#809（生效触发计划不可读）").And.Not.Contain("事件 #123"));
            Assert.That(tree.RelationOverview.Children.Single().Severity, Is.EqualTo(ExplainSeverity.Warning));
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
        public void GameplayOverview_ProjectsGeneratedActionCardsAndLocatesEachOccurrence()
        {
            var content = new MobaExplainPublishedContent();
            var immediate = ResourceAction();
            var deferred = ResourceAction();
            deferred["ExecutionPolicy"] = "Deferred";
            var aggregate = new JObject
            {
                ["Triggers"] = new JArray(
                    new JObject { ["TriggerId"] = 809, ["ExecutionRoot"] = new JObject
                    {
                        ["Kind"] = "Sequence", ["Children"] = new JArray(new JObject { ["Kind"] = "Action", ["Action"] = immediate })
                    } },
                    new JObject { ["TriggerId"] = 810, ["Actions"] = new JArray(deferred) })
            };
            content.Load(table => table switch
            {
                Skills => "[{\"Id\":31,\"CastFlowId\":801}]",
                Flows => "[{\"Id\":801,\"Phases\":[{\"Type\":2,\"PhaseId\":\"effect\",\"Timeline\":{\"DurationMs\":500,\"Events\":[" +
                    "{\"AtMs\":100,\"EffectId\":809},{\"AtMs\":200,\"EffectId\":809},{\"AtMs\":300,\"EffectId\":810}]}}]}]",
                Triggers => aggregate.ToString(),
                _ => "[]"
            });
            Assert.That(content.Issues, Is.Empty);
            var tree = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("skill", "31")).Forest.Roots.Single();
            var nodes = Flatten(tree.RelationOverview).ToArray();
            var cards = nodes.Where(node => node.Title == "消耗资源").ToArray();
            Assert.That(cards, Has.Length.EqualTo(3));
            Assert.That(tree.RelationHighlights.Select(step => step.StepNodeId), Is.EqualTo(cards.Take(2).Select(node => node.NodeId)));
            Assert.That(tree.RelationHighlights.Select(step => step.Description), Is.EqualTo(new[]
            {
                "此阶段开始 0.1 秒后，配置动作：消耗资源。", "此阶段开始 0.2 秒后，配置动作：消耗资源。"
            }));
            var deferredRule = nodes.Single(node => MobaExplainSelectionSection.For(node).IsRuleEntry && MobaExplainSelectionSection.For(node).RuleId == 810);
            Assert.That(MobaExplainSelectionSection.For(deferredRule).SynopsisLead, Is.Null);

            static JObject ResourceAction() => new JObject
            {
                ["ActionId"] = TriggeringConstants.GetActionId("consume_resource").Value,
                ["Args"] = JObject.Parse("{'amount':{'Kind':'Const','ConstValue':10}}")
            };
        }

        [Test]
        public void GameplayRelations_DeclaredGroupsShareQueryAndMagnitudeFacts()
        {
            var content = new MobaExplainPublishedContent();
            var aggregate = new JObject { ["Triggers"] = new JArray(new JObject { ["TriggerId"] = 809,
                ["Actions"] = new JArray(Action("heal"), Action("consume_resource")) }) };
            content.Load(table => table switch
            {
                Passives => "[{\"Id\":31,\"TriggerIds\":[809]}]",
                Triggers => aggregate.ToString(),
                Luban + "search_query_templates" => "[{\"Id\":11,\"Name\":\"目标查询\"}]",
                _ => "[]"
            });
            var tree = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("moba_passive", "31")).Forest.Roots.Single();
            var cards = tree.RelationOverview.Children.Single().Children;
            var heal = MobaExplainSelectionSection.For(cards.Single(node => node.Title == "治疗"));
            Assert.That(heal.Facts, Does.Contain(("选敌配置（已发布）", "#11 · 目标查询")));
            Assert.That(heal.Facts, Does.Contain(("效果量", "由规则计算；不是固定结算值。")));
            var resource = MobaExplainSelectionSection.For(cards.Single(node => node.Title == "消耗资源"));
            Assert.That(resource.Facts.Any(fact => fact.Label == "选敌配置（已发布）" || fact.Label == "效果量"), Is.False);

            static JObject Action(string name) => new JObject
            {
                ["ActionId"] = TriggeringConstants.GetActionId(name).Value,
                ["Args"] = JObject.Parse("{'target_query_id':{'Kind':'Const','ConstValue':11},'magnitude_value':{'Kind':'Const','ConstValue':4}}")
            };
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

        [TestCase(false, false, null, null, "没有关联用例")]
        [TestCase(true, false, "a", null, "暂无观测")]
        [TestCase(true, true, null, null, "无法核对")]
        [TestCase(true, true, "a", "b", "修订不一致")]
        [TestCase(true, true, "a", "a", "非整体配置版本")]
        public void StepVerification_DistinguishesMissingAndPartialVersionEvidence(bool hasCase, bool hasObservation, string explanation, string observed, string label)
        {
            Assert.That(MobaExplainStepAcceptance.ObservationState(hasCase, hasObservation, explanation, observed), Does.Contain(label));
        }

        [Test]
        public void TimelineRoute_FindsOnlyUniqueActiveTriggerAtPublishedPoint()
        {
            var asset = new AbilityKit.ActionEditorImpl.SkillAsset { Length = 2 };
            var group = new NBC.ActionEditor.Group();
            var track = new AbilityKit.ActionEditorImpl.SignalTrack();
            var first = new AbilityKit.ActionEditorImpl.ExecuteEffect { effectId = 71, StartTime = 0.5f };
            var unrelated = new AbilityKit.ActionEditorImpl.ExecuteEffect { effectId = 72, StartTime = 0.5f };
            asset.groups.Add(group);
            group.Tracks.Add(track);
            track.Clips.Add(first);
            track.Clips.Add(unrelated);
            asset.Init();

            Assert.That(MobaExplainWorkbenchTools.FindTimelinePoint(asset, 71, 500), Is.SameAs(first));
            Assert.That(MobaExplainWorkbenchTools.FindTimelinePoint(asset, 71, 501), Is.Null);
            unrelated.effectId = 71;
            Assert.That(MobaExplainWorkbenchTools.FindTimelinePoint(asset, 71, 500), Is.Null);
        }

        [Test]
        public void GameplayMap_JhinTrapDisclosesBranchesAndMarksOnlySelectedEvidence()
        {
            var result = Resolve(new MobaExplainWorkbench(), new PipelineItemKey("skill", "30010301"));
            var tree = result.Forest.Roots.Single();
            var related = tree.RelationObjects.Single(item => item.Details.Title.StartsWith("#42010301 "));
            var steps = Flatten(tree.RelationOverview).ToDictionary(node => node.NodeId);
            var create = steps[related.Uses.Single(use => !use.IsCallback).StepNodeId];
            var enter = steps[related.Uses.Single(use => use.IsCallback && steps[use.StepNodeId].Title.Contains("进入区域")).StepNodeId];
            var root = new VisualElement();
            var viewType = typeof(AbilityExplainWindow).Assembly.GetType("AbilityKit.Ability.Explain.Editor.AbilityExplainWindowView", true);
            var view = Activator.CreateInstance(viewType, root);
            var context = new ExplainDetailsContext(null, result);
            viewType.GetMethod("SetDetailsContext").Invoke(view, new object[] { context });
            viewType.GetMethod("RenderRelation", new[] { typeof(ExplainForest) }).Invoke(view, new object[] { result.Forest });

            var map = root.Q<VisualElement>("explain-gameplay-map");
            var reading = root.Q<VisualElement>("explain-gameplay-highlights");
            var technical = root.Q<Foldout>("explain-gameplay-technical");
            Assert.That(technical.value, Is.False);
            var description = string.Join("\n", reading.Query<Label>().ToList().Select(label => label.text));
            Assert.That(description, Does.Contain("布置一个触发区域")
                .And.Contain("第一个符合条件的单位").And.Contain("2 秒后").And.Contain("造成伤害"));
            Assert.That(reading.Q<Button>("explain-highlight-evidence"), Is.Not.Null);
            Click(reading.Q<Button>("explain-highlight-evidence"));
            Assert.That(technical.value, Is.True);
            Assert.That(root.Q<Button>("moba-step-primary-action").text, Does.Contain("编辑此步骤规则"));
            Assert.That(root.Q<Foldout>("moba-skill-case-results"), Is.Null);
            var createCard = Card(create);
            var enterCard = Card(enter);
            Assert.That(createCard.Q<Label>("explain-flow-role").text, Is.EqualTo("结果"));
            Assert.That(enterCard.Q<Label>("explain-flow-role").text, Is.EqualTo("回调"));
            var enterFolds = new List<Foldout>();
            for (var parent = enterCard.parent; parent != null; parent = parent.parent)
                if (parent is Foldout fold) enterFolds.Add(fold);
            Assert.That(enterFolds.Any(fold => !fold.value), Is.True);

            Click(createCard.Q<Button>("explain-flow-step"));
            var sidebar = root.Q<VisualElement>("moba-selection-details");
            Assert.That(sidebar.Q<VisualElement>("moba-selection-rules").Q<VisualElement>("explain-node-actions"), Is.Not.Null);
            Assert.That(sidebar.Q<VisualElement>("moba-step-expectations"), Is.Not.Null);
            Assert.That(sidebar.Q<Foldout>("moba-step-expectations").value, Is.False);
            Assert.That(sidebar.Q<VisualElement>("moba-step-observations"), Is.Not.Null);
            context.SetRelationEvidenceFrame(enter, 42);
            Assert.That(enterCard.Q<Label>("explain-flow-evidence").style.display.value, Is.EqualTo(DisplayStyle.None));
            context.SetRelationEvidenceFrame(create, 42);
            var evidence = createCard.Q<Label>("explain-flow-evidence");
            Assert.That(evidence.text, Does.Contain("第 42 帧"));
            Assert.That(evidence.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            context.SetRelationEvidenceFrame(create, null);
            Assert.That(evidence.style.display.value, Is.EqualTo(DisplayStyle.None));
            context.SetRelationEvidenceFrame(create, 42);

            var source = root.Query<Button>().ToList().Single(button => button.text == "↑  " + related.Uses.Single(use => use.StepNodeId == enter.NodeId).Label);
            Click(source);
            Assert.That(enterFolds.All(fold => fold.value), Is.True);
            Assert.That(evidence.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(root.Q<Button>("moba-step-timeline-action"), Is.Null);
            Assert.That(root.Q<Button>("moba-step-evidence-frame"), Is.Null);

            VisualElement Card(ExplainNode node) => map.Query<VisualElement>("explain-flow-card").ToList()
                .Single(card => ReferenceEquals(card.userData, node));

            static void Click(Button button) => typeof(Clickable)
                .GetMethod("Invoke", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(button.clickable, new object[] { null });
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
        public void PublishedStaticList_PreservesRuntimeOrderAndRoundingWithoutGuessingUnknownItems()
        {
            var content = new MobaExplainPublishedContent();
            var actionJson = new JObject
            {
                ["ActionId"] = TriggeringConstants.GetActionId(TriggeringConstants.Actions.AddBuff).Value,
                ["Args"] = JObject.Parse(@"{
                    'buff_ids_2':{'Kind':'Const','ConstValue':12.6},
                    'BUFF_ID':{'Kind':'Const','ConstValue':11},
                    'ids1':{'Kind':'Const','ConstValue':12.5},
                    'id_3':{'Kind':'Const','ConstValue':-1},
                    'buffids_4':{'Kind':'Const','ConstValue':11},
                    'duration_ms':{'Kind':'Const','ConstValue':100}
                }")
            };
            var rule = new JObject { ["TriggerId"] = 809, ["Actions"] = new JArray(actionJson) };
            var aggregate = new JObject { ["Triggers"] = new JArray(rule) };
            var action = LoadAction();
            var ids = MobaStaticPlanReader.ConfiguredIds(action, "buff_ids").ToArray();
            Assert.That(ids.Select(item => item.Id), Is.EqualTo(new[] { 13, 11, 12, 11 }));
            Assert.That(ids.Select(item => item.Id), Is.EqualTo(AddBuffSchema.Instance.ParseArgs(action.Args, default).BuffIds));
            ((JObject)actionJson["Args"])["buff_ids_5"] = JObject.Parse("{'Kind':'PayloadField','FieldId':1,'ConstValue':99}");
            ((JObject)actionJson["Args"])["buff_ids_6"] = JObject.Parse("{'Kind':'Const','ConstValue':20,'Offset':1}");
            ((JObject)actionJson["Args"])["buff_ids_7"] = JObject.Parse("{'Kind':'Const','ConstValue':2147483648}");
            ids = MobaStaticPlanReader.ConfiguredIds(LoadAction(), "buff_ids").ToArray();
            Assert.That(ids.Select(item => item.Id), Is.EqualTo(new[] { 13, 11, 12, 11, 0, 0, 0 }));
            Assert.That(ids.Where(item => item.Id == 0).Select(item => item.Field), Is.EqualTo(new[] { "buff_ids_5", "buff_ids_6", "buff_ids_7" }));
            Assert.That(MobaStaticPlanReader.ConfiguredIds(action, "missing"), Is.Empty);
            var references = MobaStaticPlanReader.EnumerateConfiguredReferences(LoadAction()).ToArray();
            Assert.That(references.Select(item => item.Id), Is.EqualTo(new[] { 13, 11, 12, 0, 0, 0 }));
            Assert.That(references.All(item => item.CanonicalField == "buff_ids" && item.SemanticId == MobaTriggerAuthoringSemanticIds.BuffSemanticId), Is.True);

            AbilityKit.Triggering.Runtime.Plan.ActionCallPlan LoadAction()
            {
                content.Load(table => table == Triggers ? aggregate.ToString() : "[]");
                Assert.That(content.Issues, Is.Empty);
                Assert.That(content.TryGetTriggerPlan(809, out var record), Is.True);
                return MobaEffectiveTriggerActions.Enumerate(record, "rule").Single().Action;
            }
        }

        [Test]
        public void GameplayObjects_CallbackEnumerationDeduplicatesWithinFieldsAndPreservesOrigins()
        {
            var content = new MobaExplainPublishedContent();
            var aggregate = new JObject { ["Triggers"] = new JArray(
                new JObject { ["TriggerId"] = 809, ["Actions"] = new JArray(Action("shoot_projectile", "projectile_id", 22)) },
                new JObject { ["TriggerId"] = 810, ["Actions"] = new JArray(Action("add_buff", "buff_id", 11)) }) };
            content.Load(table => table switch
            {
                Passives => "[{\"Id\":31,\"TriggerIds\":[809]}]",
                Triggers => aggregate.ToString(),
                Projectiles => "[{\"Id\":22,\"Name\":\"飞行物\",\"OnHitEffectId\":810,\"OnHitTriggerIds\":[810,810,0,-1]}]",
                Buffs => "[{\"Id\":11,\"Name\":\"状态\"}]",
                _ => "[]"
            });
            var tree = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("moba_passive", "31")).Forest.Roots.Single();
            var projectile = tree.RelationObjects.Single(item => item.Category == "投射物");
            var nodes = Flatten(tree.RelationOverview).ToDictionary(node => node.NodeId);
            var callbacks = projectile.Uses.Where(use => use.IsCallback).Select(use => nodes[use.StepNodeId]).ToArray();
            Assert.That(callbacks, Has.Length.EqualTo(2));
            Assert.That(callbacks.Select(node => node.ReturnAnchor).Distinct().Count(), Is.EqualTo(2));
            Assert.That(callbacks.All(node => MobaExplainSelectionSection.For(node).Bindings.Any(binding => binding.Trace == "ProjectileHit")), Is.True);
            var buff = tree.RelationObjects.Single(item => item.Category == "Buff");
            Assert.That(buff.Details.Children.Count(origin => origin.Title.Contains("命中 · Trigger #810")), Is.EqualTo(2));
            Assert.That(buff.Details.Children.Any(origin => origin.Title.Contains("[OnHitEffectId]")), Is.True);
            Assert.That(buff.Details.Children.Any(origin => origin.Title.Contains("[OnHitTriggerIds]")), Is.True);

            static JObject Action(string name, string field, int id) => new JObject
            {
                ["ActionId"] = TriggeringConstants.GetActionId(name).Value,
                ["Args"] = new JObject { [field] = new JObject { ["Kind"] = "Const", ["ConstValue"] = id } }
            };
        }

        [Test]
        public void GameplayObjects_ReferenceOnlyAndUnknownCompanionDoNotInventTrace()
        {
            var content = new MobaExplainPublishedContent();
            var document = new JObject
            {
                ["Triggers"] = new JArray(
                    new JObject { ["TriggerId"] = 809, ["Actions"] = new JArray(
                        Action("remove_area", "{'template_id':{'Kind':'Const','ConstValue':11},'runtime_area_id':{'Kind':'Const','ConstValue':888}}"),
                        Action("shoot_projectile", "{'projectile_id':{'Kind':'Const','ConstValue':22},'launcher_id':{'Kind':'PayloadField','FieldId':1}}")) },
                    new JObject { ["TriggerId"] = 810, ["Actions"] = new JArray(Action("give_damage", "{}")) },
                    new JObject { ["TriggerId"] = 811, ["Actions"] = new JArray(Action("give_damage", "{}")) })
            };
            content.Load(table => table switch
            {
                Passives => "[{\"Id\":31,\"TriggerIds\":[809]}]",
                Triggers => document.ToString(),
                Areas => "[{\"Id\":11,\"Name\":\"区域\",\"OnEnterTriggerIds\":[811]}]",
                Projectiles => "[{\"Id\":22,\"Name\":\"飞行物\",\"OnHitTriggerIds\":[810]}]",
                _ => "[]"
            });
            var tree = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("moba_passive", "31")).Forest.Roots.Single();
            var steps = Flatten(tree.RelationOverview).ToDictionary(node => node.NodeId);
            var area = tree.RelationObjects.Single(item => item.Category == "区域（AOE）");
            Assert.That(area.Details.Title, Does.StartWith("#11"));
            Assert.That(area.Uses.Count, Is.EqualTo(1));
            Assert.That(steps[area.Uses.Single().StepNodeId].Title, Is.EqualTo("移除区域"));
            Assert.That(MobaExplainSelectionSection.For(steps[area.Uses.Single().StepNodeId]).Bindings, Is.Empty);
            Assert.That(MobaExplainSelectionSection.For(steps[area.Uses.Single().StepNodeId]).Facts.Any(fact =>
                fact.Label == "生成半径来源（已发布规则）"), Is.False);
            var projectile = tree.RelationObjects.Single(item => item.Category == "投射物");
            var launch = steps[projectile.Uses.Single(use => !use.IsCallback).StepNodeId];
            Assert.That(MobaExplainSelectionSection.For(launch).Bindings, Is.Empty);
            Assert.That(projectile.Uses.Any(use => use.IsCallback), Is.True);
            Assert.That(tree.RelationObjects.Select(item => item.Category), Is.EquivalentTo(new[] { "区域（AOE）", "投射物" }));

            static JObject Action(string name, string arguments) => new JObject
            {
                ["ActionId"] = TriggeringConstants.GetActionId(name).Value,
                ["Args"] = JObject.Parse(arguments)
            };
        }

        [TestCase("spawn_area", "生成效果区域", "{'Kind':'Const','ConstValue':4}", "规则覆盖半径：4")]
        [TestCase("spawn_area_batch", "批量生成区域", "{'Kind':'Const','ConstValue':4}", "规则覆盖半径：4")]
        [TestCase("spawn_area_pattern", "按布局生成区域组", "{'Kind':'PayloadField','FieldId':1}", "半径由规则取值，请查看规则")]
        public void GameplayObjects_AreaCreatorsShareDeclaredRadiusEvidence(string name, string title, string radius, string expected)
        {
            var content = new MobaExplainPublishedContent();
            var aggregate = new JObject { ["Triggers"] = new JArray(new JObject { ["TriggerId"] = 809,
                ["Actions"] = new JArray(new JObject { ["ActionId"] = TriggeringConstants.GetActionId(name).Value,
                    ["Args"] = new JObject { ["area_id"] = JObject.Parse("{'Kind':'Const','ConstValue':11}"),
                        ["radiusOverride_1"] = JObject.Parse(radius) } }) }) };
            content.Load(table => table switch
            {
                Passives => "[{\"Id\":31,\"TriggerIds\":[809]}]",
                Triggers => aggregate.ToString(),
                Areas => "[{\"Id\":11,\"Name\":\"区域\",\"Radius\":3}]",
                _ => "[]"
            });
            Assert.That(content.Issues, Is.Empty);
            var tree = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("moba_passive", "31")).Forest.Roots.Single();
            var area = tree.RelationObjects.Single();
            var effect = Flatten(tree.RelationOverview).Single(node => node.NodeId == area.Uses.Single().StepNodeId);
            Assert.That(effect.Title, Is.EqualTo(title));
            var details = MobaExplainSelectionSection.For(effect);
            Assert.That(details.Facts, Does.Contain(("生成半径来源（已发布规则）", expected)));
            Assert.That(details.SynopsisText, Does.Contain(expected));
            Assert.That(area.Details.Children.Any(origin => origin.Title.Contains(expected)), Is.True);
        }

        [Test]
        public void GameplayObjects_MultipleListReferencesKeepDistinctBindingsAndCallbackOrigins()
        {
            var content = new MobaExplainPublishedContent();
            var action = new JObject
            {
                ["ActionId"] = TriggeringConstants.GetActionId(TriggeringConstants.Actions.AddBuff).Value,
                ["Args"] = JObject.Parse(@"{
                    'buff_ids_1':{'Kind':'Const','ConstValue':11},
                    'buff_ids_2':{'Kind':'Const','ConstValue':12},
                    'buff_ids_3':{'Kind':'Const','ConstValue':11},
                    'buff_ids_4':{'Kind':'PayloadField','FieldId':1},
                    'buff_ids_5':{'Kind':'Const','ConstValue':0}
                }")
            };
            var aggregate = new JObject { ["Triggers"] = new JArray(
                new JObject { ["TriggerId"] = 809, ["Actions"] = new JArray(action) },
                new JObject { ["TriggerId"] = 810, ["Actions"] = new JArray(new JObject
                {
                    ["ActionId"] = TriggeringConstants.GetActionId(TriggeringConstants.Actions.GiveDamage).Value,
                }) }) };
            content.Load(table => table switch
            {
                Passives => "[{\"Id\":31,\"TriggerIds\":[809]}]",
                Triggers => aggregate.ToString(),
                Buffs => "[{\"Id\":11,\"Name\":\"状态一\",\"OnAddEffects\":[810]},{\"Id\":12,\"Name\":\"状态二\",\"OnAddEffects\":[810]}]",
                _ => "[]"
            });
            var tree = Resolve(new MobaExplainWorkbench(content), new PipelineItemKey("moba_passive", "31")).Forest.Roots.Single();
            var step = Flatten(tree.RelationOverview).Single(node => node.Title == "施加状态");
            var details = MobaExplainSelectionSection.For(step);
            Assert.That(details.Bindings.Select(binding => binding.Object.Id), Is.EqualTo(new[] { 11, 12 }));
            Assert.That(details.Bindings.Any(details.Acceptance.IsAmbiguous), Is.False);
            Assert.That(step.SummaryLines, Has.Some.Contains("buff_ids_4"));
            Assert.That(tree.RelationObjects.Count, Is.EqualTo(2));
            Assert.That(tree.RelationObjects.All(item => item.Uses.Count(use => !use.IsCallback) == 1), Is.True);
            var callbacks = step.Children.Where(node => node.RelationEdgeLabel == "回调").ToArray();
            Assert.That(callbacks, Has.Length.EqualTo(2));
            Assert.That(callbacks.Select(node => node.ReturnAnchor).Distinct().Count(), Is.EqualTo(2));
            Assert.That(callbacks.Select(node => MobaExplainSelectionSection.For(node).Bindings.Single().Object.Id), Is.EqualTo(new[] { 11, 12 }));
            var assertions = new MobaBattleScenarioAssertions();
            assertions.MustContain.Add(new MobaTraceAssertion { Kind = "BuffApply", ConfigId = 11 });
            assertions.MustNotContain.Add(new MobaTraceAssertion { Kind = "BuffApply", ConfigId = 12 });
            assertions.MustContain.Add(new MobaTraceAssertion { Kind = "BuffApply", ConfigId = 13 });
            var expectations = MobaExplainStepAcceptance.StepExpectations(assertions, details.Bindings).ToArray();
            Assert.That(expectations, Has.Length.EqualTo(2));
            Assert.That(expectations, Has.Some.Contains("BuffApply #11"));
            Assert.That(expectations, Has.Some.Contains("BuffApply #12"));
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
        public void PassiveReadingOverview_KeepsConsumeAndExpiryAsSeparateCaseGoals()
        {
            var tree = Resolve(new MobaExplainWorkbench(), new PipelineItemKey("moba_passive", "30070000")).Forest.Roots.Single();
            Assert.That(tree.RelationHighlights, Is.Not.Empty);
            Assert.That(tree.RelationSynopsis, Does.Contain("用例目标不等于被动规则"));
            var panel = new VisualElement();
            new MobaExplainGameplaySection().Build(panel, tree.RelationOverview, null);
            Assert.That(panel.Q<Button>("moba-overview-case-lux-passive-illumination").text, Does.Contain("普攻消耗"));
            Assert.That(panel.Q<Button>("moba-overview-case-lux-passive-illumination-expiry").text, Does.Contain("自然到期"));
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
        public void GameplayMap_JhinTrapSeparatesTemplateOverrideAndDamageQuery()
        {
            var tree = Resolve(new MobaExplainWorkbench(), new PipelineItemKey("skill", "30010301")).Forest.Roots.Single();
            var trap = tree.RelationObjects.Single(item => item.Details.Title.StartsWith("#42010301 "));
            var steps = Flatten(tree.RelationOverview).ToDictionary(node => node.NodeId);
            var creation = steps[trap.Uses.Single(use => !use.IsCallback).StepNodeId];
            Assert.That(tree.RelationHighlights.Any(highlight => highlight.StepNodeId == creation.NodeId), Is.True);
            var details = MobaExplainSelectionSection.For(creation);
            Assert.That(details.Facts, Does.Contain(("模板默认半径", "3")));
            Assert.That(details.Facts, Does.Contain(("生成半径来源（已发布规则）", "规则覆盖半径：3")));
            Assert.That(details.PrimaryAction.NavigateTo.Extra["value"], Is.EqualTo("30010312"));
            Assert.That(trap.Details.Children.Any(origin => origin.Title.Contains("规则覆盖半径：3") &&
                origin.Actions.Any(action => action.Name == "定位 Trigger #30010312")), Is.True);
            var damage = steps.Values.Single(node => MobaExplainSelectionSection.For(node).Facts.Any(fact =>
                fact.Label == "伤害选敌配置（已发布）" && fact.Value.StartsWith("#52010301 ·")));
            var query = MobaExplainSelectionSection.For(damage);
            Assert.That(tree.RelationHighlights.Any(highlight => highlight.StepNodeId == damage.NodeId), Is.True);
            Assert.That(query.Facts, Does.Contain(("伤害选敌 · 圆形规则半径", "3")));
            if (MobaExplainWorkbenchTools.FindRepository() != null)
            {
                Assert.That(query.PrimaryAction.NavigateTo.EditorId, Is.EqualTo("moba_workbench/target_query"));
                Assert.That(query.PrimaryAction.NavigateTo.Extra["value"], Is.EqualTo("52010301"));
            }
        }

        [TestCase("{}", "使用模板默认半径")]
        [TestCase("{'radius':{'Kind':'Const'}}", "使用模板默认半径")]
        [TestCase("{'radius':{'Kind':'Const','ConstValue':-1}}", "使用模板默认半径")]
        [TestCase("{'radius_override':{'Kind':'Const','ConstValue':4.25}}", "规则覆盖半径：4.25")]
        [TestCase("{'radius':{'Kind':'PayloadField','FieldId':3}}", "半径由规则取值，请查看规则")]
        [TestCase("{'radius':{'Kind':'Const','ConstValue':3,'HasScale':true,'Scale':2}}", "半径由规则取值，请查看规则")]
        [TestCase("{'radius':{'Kind':'Const','ConstValue':3,'Offset':2}}", "半径由规则取值，请查看规则")]
        [TestCase("{'radius':{'Kind':'Const','ConstValue':3,'HasMax':true,'MaxValue':2}}", "半径由规则取值，请查看规则")]
        [TestCase("{'radius':{'Kind':'Const','ConstValue':3},'radius_override':{'Kind':'Const','ConstValue':4}}", "半径由规则取值，请查看规则")]
        [TestCase("{'radiusOverride_1':{'Kind':'Const','ConstValue':3}}", "规则覆盖半径：3")]
        [TestCase("{'radiusOverride_1':{'Kind':'PayloadField','FieldId':3}}", "半径由规则取值，请查看规则")]
        [TestCase("{'radius_1':{'Kind':'Const','ConstValue':3},'radius_2':{'Kind':'Const','ConstValue':4}}", "半径由规则取值，请查看规则")]
        public void PublishedSpawnAreaRadius_OnlyInterpretsSupportedConstants(string arguments, string expected)
        {
            var content = new MobaExplainPublishedContent();
            var document = new JObject { ["Triggers"] = new JArray(new JObject { ["TriggerId"] = 1,
                ["Actions"] = new JArray(new JObject { ["ActionId"] = TriggeringConstants.GetActionId(TriggeringConstants.Actions.SpawnArea).Value,
                    ["Args"] = JObject.Parse(arguments) }) }) };
            content.Load(table => table == Triggers ? document.ToString() : "[]");
            Assert.That(content.TryGetTriggerPlan(1, out var record), Is.True);
            var action = MobaEffectiveTriggerActions.Enumerate(record, "rule").Single().Action;
            Assert.That(MobaExplainWorkbench.ReadSpawnAreaRadius(action), Is.EqualTo(expected));
        }

        [Test]
        public void PublishedStaticParameters_UseDeclaredDefaultsAndRejectUnknownFields()
        {
            var action = new AbilityKit.Triggering.Runtime.Plan.ActionCallPlan(TriggeringConstants.DashId);
            Assert.That(MobaStaticPlanReader.ConstantNumber(action, "apply_to_caster"), Is.EqualTo(1d));
            Assert.That(MobaStaticPlanReader.ConstantNumber(action, "priority"), Is.EqualTo(10d));
            Assert.That(MobaStaticPlanReader.ConstantNumber(action, "duration_ms"), Is.Zero);
            Assert.That(MobaStaticPlanReader.ConstantNumber(action, "duration"), Is.Null);
            Assert.That(MobaStaticPlanReader.ConstantNumber(action, "misspelled"), Is.Null);
            Assert.That(MobaStaticPlanReader.DeclaresParameter(action, "duration_ms"), Is.True);
            Assert.That(MobaStaticPlanReader.DeclaresParameter(action, "radius"), Is.False);
            Assert.That(MobaExplainWorkbench.ReadSpawnAreaRadius(action), Is.Null);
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
        public void FlowWorkbench_StageOutlineHonorsNestedDiagnosticsAndStableId()
        {
            var first = new SkillDelayPhaseDef { PhaseId = "intro" };
            var child = new SkillTimelinePhaseDef { PhaseId = " hit " };
            var flow = new SkillFlowDef
            {
                Phases = new List<SkillPhaseDef> { first, new SkillParallelPhaseDef { Children = new List<SkillPhaseDef> { child } } }
            };
            var stages = MobaSkillFlowStructure.Read(flow, 0).SelectMany(stage => stage.Flatten()).ToArray();
            var diagnosticPath = "dataList.Array.data[0].Phases.Array.data[1].Children.Array.data[0]";
            Assert.That(MobaSkillFlowWorkbench.FindStage(stages, first, diagnosticPath, "intro")?.Phase, Is.SameAs(child));
            Assert.That(MobaSkillFlowWorkbench.FindStage(stages, null, null, "hit")?.Phase, Is.SameAs(child));
            Assert.That(MobaSkillFlowWorkbench.FindStage(stages, child, null, null)?.Phase, Is.SameAs(child));
            Assert.That(MobaSkillFlowWorkbench.FindStage(stages, null, null, "removed"), Is.Null);
            Assert.That(MobaSkillFlowWorkbench.FindStage(stages, null, "removed", null), Is.Null);
            Assert.That(MobaSkillFlowWorkbench.FindStage(stages, null, null, null)?.Phase, Is.SameAs(first));
        }

        [Test]
        public void FlowWorkbench_StageSummaryDistinguishesInlineAndExternalTimeline()
        {
            var phase = new SkillTimelinePhaseDef
            {
                Timeline = new SkillTimelinePhaseDTO { DurationMs = 900, Events = new[] { new SkillTimelineEventDTO() } }
            };
            Assert.That(MobaSkillFlowWorkbench.DescribeStage(phase, 0), Does.Contain("900 ms · 1 个打点"));
            var external = MobaSkillFlowWorkbench.DescribeStage(phase, 0, "ActionEditor 绑定");
            Assert.That(external, Does.Contain("ActionEditor"));
            Assert.That(external, Does.Not.Contain("900 ms"));
            Assert.That(MobaSkillFlowWorkbench.DescribeStage(new SkillParallelPhaseDef(), 2), Does.Contain("并行执行 · 2 个分支"));
            Assert.That(MobaSkillFlowWorkbench.DescribeStage(new SkillRepeatPhaseDef(), 0), Does.Contain("缺少子阶段"));
        }

        [Test]
        public void FlowWorkbench_MainTimelineAcceptsAnExplicitCastWithOrdinaryPrelude()
        {
            var skill = JObject.Parse("{\"Id\":1,\"CastFlowId\":7}");
            var flow = new SkillFlowDef { Id = 7, Phases = new List<SkillPhaseDef> { new SkillTimelinePhaseDef() } };
            Assert.That(MobaSkillFlowWorkbench.CanSummarizeMainTimeline(skill, flow), Is.True);
            flow.Phases.InsertRange(0, new SkillPhaseDef[] { new SkillChecksPhaseDef(), new SkillEconomyPhaseDef(),
                new SkillRulePlanPhaseDef(), new SkillCommitPointPhaseDef() });
            Assert.That(MobaSkillFlowWorkbench.CanSummarizeMainTimeline(skill, flow), Is.True);
            Assert.That(flow.Phases, Has.Count.EqualTo(5));

            skill["PreCastFlowId"] = 8;
            Assert.That(MobaSkillFlowWorkbench.CanSummarizeMainTimeline(skill, flow), Is.False);
            skill["PreCastFlowId"] = 0;
            skill["CastFlowId"] = 9;
            Assert.That(MobaSkillFlowWorkbench.CanSummarizeMainTimeline(skill, flow), Is.False);
        }

        [TestCase(SkillPhaseType.Timeline, true)]
        [TestCase(SkillPhaseType.Parallel, true)]
        [TestCase(SkillPhaseType.Delay, true)]
        [TestCase(SkillPhaseType.RulePlan, false)]
        public void FlowWorkbench_MainTimelineDoesNotHideComplexOrFollowingStages(SkillPhaseType additionalType, bool before)
        {
            var skill = JObject.Parse("{\"Id\":1,\"CastFlowId\":7}");
            var timeline = new SkillTimelinePhaseDef();
            var flow = new SkillFlowDef { Id = 7, Phases = new List<SkillPhaseDef> { timeline } };
            var extra = SkillPhaseDef.FromDto(new SkillPhaseDTO { Type = (int)additionalType });
            flow.Phases.Insert(before ? 0 : 1, extra);

            Assert.That(MobaSkillFlowWorkbench.CanSummarizeMainTimeline(skill, flow), Is.False);
        }

        [Test]
        public void FlowWorkbench_EditedActionEditorPointMovesDashInReopenedPreview()
        {
            const int dashTrigger = 30050401;
            const int passiveTrigger = 30050001;
            var source = Path.Combine(CreateTimelineTestDirectory(), "timing.json");
            MobaSkillFlowTimelineBinding.WriteTimelineSource(source, new SkillTimelinePhaseDTO
            {
                DurationMs = 1000,
                Events = new[]
                {
                    new SkillTimelineEventDTO { AtMs = 0, EffectId = dashTrigger },
                    new SkillTimelineEventDTO { AtMs = 200, EffectId = passiveTrigger },
                },
            });
            var draft = (NBC.ActionEditor.Asset)NBC.ActionEditor.Json.Deserialize(typeof(NBC.ActionEditor.Asset), File.ReadAllText(source));
            draft.Init();
            var dash = MobaExplainWorkbenchTools.FindTimelinePoint(draft, dashTrigger, 0);
            Assert.That(dash, Is.Not.Null);
            dash.StartTime = 0.35f;
            draft.OnBeforeSerialize();
            File.WriteAllText(source, NBC.ActionEditor.Json.Serialize(draft));
            NBC.ActionEditor.LogicJsonExporter.ExportLogicJson(draft, source);

            var reloaded = MobaSkillFlowTimelineBinding.ReadExport(source);
            Assert.That(reloaded.Events.Select(point => (point.EffectId, point.AtMs)),
                Is.EqualTo(new[] { (passiveTrigger, 200), (dashTrigger, 350) }));
            var content = new MobaExplainPublishedContent();
            content.Refresh();
            var preview = MobaSkillFlowCompositePreview.Build(reloaded, content);
            Assert.That(preview.Motions.Single().StartMs, Is.EqualTo(350));
            Assert.That(MobaSkillFlowCompositePreview.DistanceAt(preview, 349), Is.Zero);
            Assert.That(MobaSkillFlowCompositePreview.DistanceAt(preview, 450), Is.GreaterThan(0f));
        }

        [Test]
        public void FlowWorkbench_DraftOnlyCreatesSourceAndRejectsMissingOrStaleExports()
        {
            var source = Path.Combine(CreateTimelineTestDirectory(), "draft.json");
            MobaSkillFlowTimelineBinding.WriteTimelineSource(source, new SkillTimelinePhaseDTO { DurationMs = 250 });
            MobaSkillFlowTimelineBinding.ValidateSource(source);
            var parsed = JObject.Parse(File.ReadAllText(source));
            Assert.That(parsed.Value<float>("length"), Is.EqualTo(0.25f));
            Assert.That(parsed.Value<bool>("exportMobaRuntime"), Is.True);
            Assert.Throws<IOException>(() => MobaSkillFlowTimelineBinding.WriteTimelineSource(source, new SkillTimelinePhaseDTO { DurationMs = 250 }));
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
        public void FlowWorkbench_ActionEditorMigrationPreservesOrderedMarkersAndPhasePolicy()
        {
            var original = new SkillTimelinePhaseDTO
            {
                DurationMs = 500, RecoveryStartMs = 400, CastGateTagTemplateId = 20, CastGateEndMs = 300,
                Events = new[]
                {
                    new SkillTimelineEventDTO { AtMs = 125, EffectId = 33 },
                    new SkillTimelineEventDTO { AtMs = 125, EffectId = 22, EventTag = "hfsmpoint", AbortOnFailure = true },
                    new SkillTimelineEventDTO { AtMs = 400, EffectId = 44, EventTag = "recovery" }
                }
            };
            var (source, logic) = MobaSkillFlowTimelineBinding.CreateBoundTimeline(99919001, original);
            try
            {
                var phase = new SkillTimelinePhaseDef { Timeline = original, MobaLogicTimeline = logic };
                var exported = phase.ToDto().Timeline;
                Assert.That(exported.DurationMs, Is.EqualTo(500));
                Assert.That(exported.RecoveryStartMs, Is.EqualTo(400));
                Assert.That(exported.CastGateTagTemplateId, Is.EqualTo(20));
                Assert.That(exported.CastGateEndMs, Is.EqualTo(300));
                Assert.That(MobaSkillFlowTimelineBinding.SamePoints(original.Events, exported.Events), Is.True);
                Assert.That(exported.Events.Select(point => point.EffectId), Is.EqualTo(new[] { 33, 22, 44 }));
                var presentationPath = MobaSkillFlowTimelineBinding.PairedPath(source, MobaSkillFlowTimelineBinding.PresentationSuffix);
                Assert.That(JObject.Parse(AssetDatabase.LoadAssetAtPath<TextAsset>(presentationPath).text)["groups"].HasValues, Is.False);
            }
            finally
            {
                AssetDatabase.DeleteAsset(source);
                AssetDatabase.DeleteAsset(MobaSkillFlowTimelineBinding.PairedPath(source, MobaSkillFlowTimelineBinding.LogicSuffix));
                AssetDatabase.DeleteAsset(MobaSkillFlowTimelineBinding.PairedPath(source, MobaSkillFlowTimelineBinding.PresentationSuffix));
            }
        }

        [Test]
        public void FlowWorkbench_ActionEditorMigrationRejectsUnsupportedDurationAndUnsortedMarkers()
        {
            var path = Path.Combine(CreateTimelineTestDirectory(), "unsupported.json");
            var timeline = new SkillTimelinePhaseDTO { DurationMs = 90 };
            Assert.Throws<InvalidDataException>(() => MobaSkillFlowTimelineBinding.WriteTimelineSource(path, timeline));
            timeline.DurationMs = 400;
            timeline.Events = new[] { new SkillTimelineEventDTO { AtMs = 200, EffectId = 1 },
                new SkillTimelineEventDTO { AtMs = 100, EffectId = 2 } };
            Assert.Throws<InvalidDataException>(() => MobaSkillFlowTimelineBinding.WriteTimelineSource(path, timeline));
            Assert.That(File.Exists(path), Is.False);
        }

        [Test]
        public void FlowWorkbench_InlineQuickEditPreservesSameTimeOrderAndSupportsUndo()
        {
            var asset = ScriptableObject.CreateInstance<SkillFlowSO>();
            try
            {
                var phase = new SkillTimelinePhaseDef
                {
                    Timeline = new SkillTimelinePhaseDTO
                    {
                        DurationMs = 300,
                        RecoveryStartMs = 250,
                        Events = new[]
                        {
                            new SkillTimelineEventDTO { AtMs = 100, EffectId = 11, AbortOnFailure = true, EventTag = "hit" },
                            new SkillTimelineEventDTO { AtMs = 100, EffectId = 12 },
                            new SkillTimelineEventDTO { AtMs = 200, EffectId = 13 },
                        }
                    }
                };
                var flow = new SkillFlowDef { Id = 731, Phases = { phase } };
                asset.dataList = new[] { flow };
                var path = MobaSkillFlowStructure.Read(flow, 0).Single().Path;
                using var serialized = new SerializedObject(asset);
                var timeline = MobaSkillFlowWorkbench.InlineTimelineProperty(serialized.FindProperty(path));
                var points = timeline.FindPropertyRelative(nameof(SkillTimelinePhaseDTO.Events));
                Assert.That(MobaSkillFlowWorkbench.SetInlinePointTime(points, 0, 251, 250), Is.False);
                Assert.That(serialized.hasModifiedProperties, Is.False);

                Undo.IncrementCurrentGroup();
                MobaSkillFlowWorkbench.CopyInlinePoint(points, 0);
                Assert.That(MobaSkillFlowWorkbench.SetInlinePointTime(points, 3, 100, 250), Is.True);
                MobaSkillFlowWorkbench.AddInlinePoint(points, 14, 250);
                Assert.That(serialized.ApplyModifiedProperties(), Is.True);
                Undo.FlushUndoRecordObjects();
                Undo.IncrementCurrentGroup();
                var events = ReadTimeline().Events;
                Assert.That(events.Select(point => point.EffectId), Is.EqualTo(new[] { 11, 11, 12, 13, 14 }));
                Assert.That(events.Select(point => point.AtMs), Is.All.EqualTo(100));
                Assert.That(events[1].AbortOnFailure, Is.True);
                Assert.That(events[1].EventTag, Is.EqualTo("hit"));
                Assert.That(events[4].AbortOnFailure, Is.False);
                Assert.That(events[4].EventTag, Is.Null.Or.Empty);
                Assert.That(ReadTimeline().RecoveryStartMs, Is.EqualTo(250));

                Undo.PerformUndo();
                Assert.That(ReadTimeline().Events.Select(point => point.EffectId), Is.EqualTo(new[] { 11, 12, 13 }));
                Assert.That(ReadTimeline().Events.Select(point => point.AtMs), Is.EqualTo(new[] { 100, 100, 200 }));
            }
            finally
            {
                Undo.ClearUndo(asset);
                Object.DestroyImmediate(asset);
            }

            SkillTimelinePhaseDTO ReadTimeline() => ((SkillTimelinePhaseDef)asset.dataList[0].Phases.Single()).Timeline;
        }

        [Test]
        public void FlowWorkbench_TriggerPickerFollowsEffectivePlanScope()
        {
            var content = new MobaExplainPublishedContent();
            var aggregate = "{\"Triggers\":[{\"TriggerId\":17},{\"TriggerId\":18,\"Scope\":0,\"EventId\":23}," +
                "{\"TriggerId\":19,\"Scope\":1},{\"TriggerId\":20,\"Scope\":1}]}";
            var overlays = new Dictionary<string, string>
            {
                ["ability/rules/owner.json"] = "{\"id\":17,\"scope\":\"owner_bound\",\"actions\":[]}",
                ["ability/rules/global.json"] = "{\"id\":20,\"scope\":\"global\",\"actions\":[]}",
                ["ability/rules/new.json"] = "{\"id\":21,\"scope\":\"global\",\"actions\":[]}",
            };
            content.Load(table => table == Triggers ? aggregate : "[]", overlays.Keys, path => overlays[path]);
            Assert.That(content.Issues, Is.Empty);
            Assert.That(content.TriggerPlansAvailable, Is.True);
            Assert.That(MobaSkillFlowWorkbench.PublishedFlowTriggerIds(content), Is.EqualTo(new[] { 18, 20, 21 }));

            overlays["ability/rules/new.json"] = "{";
            content.Load(table => table == Triggers ? aggregate : "[]", overlays.Keys, path => overlays[path]);
            Assert.That(content.Issues, Is.Not.Empty);
            Assert.That(content.TriggerPlansAvailable, Is.False);
            Assert.That(MobaSkillFlowWorkbench.PublishedFlowTriggerIds(content), Is.Empty);
            var entry = MobaSkillFlowWorkbench.DescribeTrigger(content,
                new Dictionary<int, (string Name, string Path)>(), 18, !content.TriggerPlansAvailable);
            Assert.That(entry.Warning, Does.Contain("暂时无法核对"));
        }

        [Test]
        public void FlowWorkbench_RulerDragPreviewsThenCommitsWithOneUndo()
        {
            var asset = ScriptableObject.CreateInstance<SkillFlowSO>();
            try
            {
                var phase = new SkillTimelinePhaseDef
                {
                    Timeline = new SkillTimelinePhaseDTO
                    {
                        DurationMs = 400,
                        RecoveryStartMs = 300,
                        Events = new[]
                        {
                            new SkillTimelineEventDTO { AtMs = 100, EffectId = 11 },
                            new SkillTimelineEventDTO { AtMs = 100, EffectId = 12 },
                            new SkillTimelineEventDTO { AtMs = 200, EffectId = 13, AbortOnFailure = true, EventTag = "hit" },
                        }
                    }
                };
                var flow = new SkillFlowDef { Id = 731, Phases = { phase } };
                asset.dataList = new[] { flow };
                using var serialized = new SerializedObject(asset);
                var path = MobaSkillFlowStructure.Read(flow, 0).Single().Path;
                var timeline = MobaSkillFlowWorkbench.InlineTimelineProperty(serialized.FindProperty(path));
                var drag = MobaSkillFlowWorkbench.InlineRulerDrag.Begin(timeline, 2, 120f, 200f);
                Assert.That(drag, Is.Not.Null);
                drag.Move(121f);
                Assert.That(drag.Commit(timeline), Is.False, "轻微抖动不产生编辑。");
                drag.Move(-200f);
                Assert.That(drag.PreviewTime, Is.Zero);
                drag.Move(300f);
                Assert.That(drag.PreviewTime, Is.EqualTo(300), "不能拖过恢复段起点。");
                drag.Move(70f);
                Assert.That(drag.PreviewTime, Is.EqualTo(100));
                Assert.That(ReadPoints()[2].AtMs, Is.EqualTo(200));
                Assert.That(serialized.hasModifiedProperties, Is.False);

                Assert.That(drag.Commit(timeline), Is.True);
                Undo.FlushUndoRecordObjects();
                Undo.IncrementCurrentGroup();
                Assert.That(ReadPoints().Select(point => point.EffectId), Is.EqualTo(new[] { 11, 12, 13 }));
                Assert.That(ReadPoints().Select(point => point.AtMs), Is.All.EqualTo(100));
                Assert.That(ReadPoints()[2].EventTag, Is.EqualTo("hit"));
                Assert.That(ReadPoints()[2].AbortOnFailure, Is.True);
                Undo.PerformUndo();
                Assert.That(ReadPoints().Select(point => point.AtMs), Is.EqualTo(new[] { 100, 100, 200 }));
            }
            finally
            {
                Undo.ClearUndo(asset);
                Object.DestroyImmediate(asset);
            }

            SkillTimelineEventDTO[] ReadPoints() => ((SkillTimelinePhaseDef)asset.dataList[0].Phases.Single()).Timeline.Events;
        }

        [Test]
        public void FlowWorkbench_RulerDragRejectsStaleTimelineAndReordersAcrossPoints()
        {
            var asset = ScriptableObject.CreateInstance<SkillFlowSO>();
            try
            {
                var phase = new SkillTimelinePhaseDef
                {
                    Timeline = new SkillTimelinePhaseDTO
                    {
                        DurationMs = 400,
                        Events = new[]
                        {
                            new SkillTimelineEventDTO { AtMs = 100, EffectId = 11 },
                            new SkillTimelineEventDTO { AtMs = 200, EffectId = 12 },
                        }
                    }
                };
                var flow = new SkillFlowDef { Id = 731, Phases = { phase } };
                asset.dataList = new[] { flow };
                using var serialized = new SerializedObject(asset);
                var path = MobaSkillFlowStructure.Read(flow, 0).Single().Path;
                var timeline = MobaSkillFlowWorkbench.InlineTimelineProperty(serialized.FindProperty(path));
                Assert.That(MobaSkillFlowWorkbench.InlineRulerDrag.Begin(timeline, 0, 100f, 0f), Is.Null);
                var drag = MobaSkillFlowWorkbench.InlineRulerDrag.Begin(timeline, 0, 100f, 200f);
                drag.Move(200f);
                var points = timeline.FindPropertyRelative(nameof(SkillTimelinePhaseDTO.Events));
                points.GetArrayElementAtIndex(1).FindPropertyRelative(nameof(SkillTimelineEventDTO.EffectId)).intValue = 18;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(drag.Commit(timeline), Is.False);
                Assert.That(serialized.hasModifiedProperties, Is.False);

                var retry = MobaSkillFlowWorkbench.InlineRulerDrag.Begin(timeline, 0, 100f, 200f);
                retry.Move(200f);
                Assert.That(retry.Commit(timeline), Is.True);
                var updated = ((SkillTimelinePhaseDef)asset.dataList[0].Phases.Single()).Timeline.Events;
                Assert.That(updated.Select(point => point.EffectId), Is.EqualTo(new[] { 18, 11 }));
                Assert.That(updated.Select(point => point.AtMs), Is.EqualTo(new[] { 200, 300 }));
            }
            finally
            {
                Undo.ClearUndo(asset);
                Object.DestroyImmediate(asset);
            }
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
            Assert.That(MobaSkillFlowWorkbench.InlineTimelineProperty(phase), Is.Null);

            var bound = MobaSkillFlowWorkbench.TimelineFields(timeline, external: true).Select(field => field.name).ToArray();
            Assert.That(bound, Does.Contain(nameof(SkillTimelinePhaseDTO.RecoveryStartMs)).And.Contain(nameof(SkillTimelinePhaseDTO.Windup)));
            Assert.That(bound, Does.Not.Contain(nameof(SkillTimelinePhaseDTO.DurationMs)).And.Not.Contain(nameof(SkillTimelinePhaseDTO.Events)));
            var inline = MobaSkillFlowWorkbench.TimelineFields(timeline, external: false).Select(field => field.name).ToArray();
            Assert.That(inline, Does.Contain(nameof(SkillTimelinePhaseDTO.DurationMs)).And.Contain(nameof(SkillTimelinePhaseDTO.Events)));
            Assert.That(MobaSkillFlowWorkbench.TimelineMode(null), Is.EqualTo("旧版内联"));
            Assert.That(serialized.hasModifiedProperties, Is.False);
        }

        [Test]
        public void FlowWorkbench_TriggerInspectorUsesPublishedIdsAndDistinguishesMissingReferences()
        {
            var content = new MobaExplainPublishedContent();
            content.Load(table => table == Triggers ? "{\"Triggers\":[{\"TriggerId\":17}]}" : "[]");
            var sources = new Dictionary<int, (string Name, string Path)>
                { [17] = ("施法规则", "source.asset"), [22] = ("未发布规则", "draft.asset") };
            Assert.That(MobaSkillFlowWorkbench.PublishedFlowTriggerIds(content), Is.EqualTo(new[] { 17 }));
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
            Assert.That(MobaSkillFlowComparison.FindDiagnosticTrigger(stage, path), Is.EqualTo(int.MaxValue));
            Assert.That(MobaSkillFlowComparison.FindDiagnosticTrigger(stage, "phases[0].repeat.repeatCount"), Is.Zero);
            Assert.That(paths.Select(File.GetLastWriteTimeUtc), Is.EqualTo(before));
        }

        [TestCase("timeline.events[1].effectId", 21)]
        [TestCase("timeline.events[0].effectId", 0)]
        [TestCase("timeline.events[2]", 0)]
        [TestCase("window.openTriggerIds[0]", 31)]
        [TestCase("window.tickTriggerIds[1]", 33)]
        [TestCase("window.closeTriggerIds[0]", 34)]
        [TestCase("window.tickTriggerIds[2]", 0)]
        [TestCase("window.tickTriggerIds[2147483648]", 0)]
        [TestCase("window.tickTriggerIds[-1]", 0)]
        [TestCase("window.tickTriggerIds[1].unknown", 0)]
        [TestCase("repeat.phase.rulePlan.triggerIds[0]", 0)]
        public void FlowWorkbench_LinksOnlyExactTriggerFieldsOfResolvedStage(string suffix, int expected)
        {
            var stage = new MobaSkillFlowComparison.Stage
            {
                Path = "phases[0].children[1].repeat.phase",
                Phase = new SkillPhaseDTO
                {
                    Type = (int)SkillPhaseType.Timeline,
                    Timeline = new SkillTimelinePhaseDTO { Events = new[]
                    {
                        null,
                        new SkillTimelineEventDTO { EffectId = 21 },
                        new SkillTimelineEventDTO { EffectId = 22, RequestCastAction = true },
                    } },
                    Window = new SkillWindowPhaseDTO
                    {
                        OpenTriggerIds = new[] { 31 }, TickTriggerIds = new[] { 32, 33 }, CloseTriggerIds = new[] { 34 },
                    },
                },
            };
            var path = stage.Path + "." + suffix;
            Assert.That(MobaSkillFlowComparison.FindDiagnosticTrigger(stage, path), Is.EqualTo(expected));
            Assert.That(MobaSkillFlowComparison.FindDiagnosticTrigger(null, path), Is.Zero);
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
