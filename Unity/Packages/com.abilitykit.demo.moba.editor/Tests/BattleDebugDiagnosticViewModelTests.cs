using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Game.Battle;
using AbilityKit.Game.Editor;
using NUnit.Framework;

namespace AbilityKit.Demo.Moba.Diagnostics.Tests
{
    public sealed class BattleDebugDiagnosticViewModelTests
    {
        [Test]
        public void LiveTriggerSnapshots_HoldRetainsDisplayedFrameAndResumeUsesLatest()
        {
            var scope = new BattleDiagnosticSessionScope("session", "world", 1);
            var monitor = new BattleTriggerAnalysisPage.LiveSnapshots();
            var inspected = EmptyCallbackSnapshot(scope, 41);
            var latest = EmptyCallbackSnapshot(scope, 43);

            monitor.ToggleHold();
            Assert.That(monitor.IsHeld, Is.False);
            monitor.Observe(scope, null, inspected);
            monitor.ToggleHold();
            Assert.That(monitor.Observe(scope, null, latest), Is.False);
            Assert.That(monitor.Callbacks, Is.SameAs(inspected));

            monitor.ToggleHold();
            Assert.That(monitor.IsHeld, Is.False);
            Assert.That(monitor.Callbacks, Is.SameAs(latest));
        }

        [Test]
        public void LiveTriggerSnapshots_ReleaseHoldOnFrameRewindOrWorldSwitch()
        {
            var scope = new BattleDiagnosticSessionScope("session", "world", 1);
            var otherScope = new BattleDiagnosticSessionScope("session", "world", 2);
            var monitor = new BattleTriggerAnalysisPage.LiveSnapshots();
            monitor.Observe(scope, null, EmptyCallbackSnapshot(scope, 43));
            monitor.ToggleHold();
            monitor.Observe(scope, null, null);
            var rewound = EmptyCallbackSnapshot(scope, 29);

            Assert.That(monitor.Observe(scope, null, rewound), Is.True);
            Assert.That(monitor.IsHeld, Is.False);
            Assert.That(monitor.Callbacks, Is.SameAs(rewound));

            monitor.ToggleHold();
            Assert.That(monitor.Observe(otherScope, null, rewound), Is.True);
            Assert.That(monitor.IsHeld, Is.False);
            Assert.That(monitor.Callbacks, Is.Null);
        }

        private static MobaBattleTriggerCallbackSnapshot EmptyCallbackSnapshot(BattleDiagnosticSessionScope scope, int frame) =>
            new(scope, frame, true, true, true, new List<MobaBattleTriggerCallbackSnapshot.Callback>(),
                new Dictionary<long, MobaBattleTriggerCallbackSnapshot.Host>());

        [Test]
        public void EventsFilter_TargetingAndInputUseTheirOwnChannels()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticEventsViewModel
            {
                EventScope = BattleDebugDiagnosticEventScope.Targeting
            };

            viewModel.RefreshIfNeeded(session, 0, false);
            Assert.That(session.LastEventQuery.Filter.Channels,
                Is.EqualTo(BattleDiagnosticEventChannel.Targeting));

            viewModel.EventScope = BattleDebugDiagnosticEventScope.Input;
            viewModel.RefreshIfNeeded(session, 0, false);
            Assert.That(session.LastEventQuery.Filter.Channels,
                Is.EqualTo(BattleDiagnosticEventChannel.Input));
        }

        [Test]
        public void EventsCacheKey_IncludesRevisionAndEveryFilterOrSelectionInput()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticEventsViewModel();

            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.EventQueryCount, Is.EqualTo(1));

            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.EventQueryCount, Is.EqualTo(1));

            session.EventStoreRevision++;
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.EventQueryCount, Is.EqualTo(2));

            viewModel.FilterBySelectedActor = false;
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.EventQueryCount, Is.EqualTo(3));

            viewModel.ActorRelation = BattleDiagnosticActorRelation.Source;
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.EventQueryCount, Is.EqualTo(4));

            viewModel.FailuresOnly = true;
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.EventQueryCount, Is.EqualTo(5));

            viewModel.EventScope = BattleDebugDiagnosticEventScope.All;
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.EventQueryCount, Is.EqualTo(6));

            viewModel.RecentFrameCount = 120;
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.EventQueryCount, Is.EqualTo(7));

            viewModel.SearchText = "damage";
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.EventQueryCount, Is.EqualTo(8));

            viewModel.TriggerStage = BattleDiagnosticTriggerAnalysisStage.Conditions;
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.EventQueryCount, Is.EqualTo(9));
            Assert.That(session.LastEventQuery.Filter.TriggerStage, Is.EqualTo(BattleDiagnosticTriggerAnalysisStage.Conditions));

            viewModel.TriggerResult = BattleDiagnosticTriggerAnalysisResult.Failed;
            viewModel.TriggerContextKind = 2;
            viewModel.TriggerOriginKind = 3;
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.EventQueryCount, Is.EqualTo(10));
            Assert.That(session.LastEventQuery.Filter.TriggerResult, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Failed));
            Assert.That(session.LastEventQuery.Filter.TriggerContextKind, Is.EqualTo(2));
            Assert.That(session.LastEventQuery.Filter.TriggerOriginKind, Is.EqualTo(3));

            viewModel.RefreshIfNeeded(session, 11, true);
            Assert.That(session.EventQueryCount, Is.EqualTo(11));

            viewModel.RefreshIfNeeded(session, 11, false);
            Assert.That(session.EventQueryCount, Is.EqualTo(12));

            viewModel.TriggerValueFilter = BattleDiagnosticTriggerValueFilter.All;
            viewModel.RefreshIfNeeded(session, 11, false);
            Assert.That(session.EventQueryCount, Is.EqualTo(13));
            Assert.That(
                session.LastEventQuery.Filter.TriggerValue,
                Is.EqualTo(BattleDiagnosticTriggerValueFilter.All));
        }

        [Test]
        public void EventsWorkspaceFilter_MergesSharedAndLocalConditionsWithDocumentedPrecedence()
        {
            var viewModel = new BattleDebugDiagnosticEventsViewModel
            {
                FilterBySelectedActor = true,
                ActorRelation = BattleDiagnosticActorRelation.Target,
                FailuresOnly = true,
                EventScope = BattleDebugDiagnosticEventScope.Effects,
                ConfigId = 800,
                SearchText = "local",
                TriggerStage = BattleDiagnosticTriggerAnalysisStage.Conditions,
                TriggerResult = BattleDiagnosticTriggerAnalysisResult.Failed,
                TriggerContextKind = 8,
                TriggerOriginKind = 9
            };
            var shared = new BattleDiagnosticFilter(
                new BattleDiagnosticFrameFilter(10, 20),
                BattleDiagnosticEventChannel.Skill | BattleDiagnosticEventChannel.Effect,
                actorId: 42,
                actorRelation: BattleDiagnosticActorRelation.Source,
                configId: 700,
                rootContextId: 100,
                contextId: 110,
                skillRuntimeId: 120,
                attackId: 130,
                unfinishedOnly: true,
                searchText: "shared",
                triggerStage: BattleDiagnosticTriggerAnalysisStage.Budget,
                triggerResult: BattleDiagnosticTriggerAnalysisResult.Blocked,
                triggerContextKind: 4,
                triggerOriginKind: 5);

            var effective = viewModel.BuildEffectiveFilter(99, true, in shared);

            Assert.That(effective.Frames, Is.EqualTo(shared.Frames));
            Assert.That(effective.Channels, Is.EqualTo(BattleDiagnosticEventChannel.Effect));
            Assert.That(effective.ActorId, Is.EqualTo(42));
            Assert.That(effective.ActorRelation, Is.EqualTo(BattleDiagnosticActorRelation.Source));
            Assert.That(effective.ConfigId, Is.EqualTo(700));
            Assert.That(effective.RootContextId, Is.EqualTo(100));
            Assert.That(effective.ContextId, Is.EqualTo(110));
            Assert.That(effective.SkillRuntimeId, Is.EqualTo(120));
            Assert.That(effective.AttackId, Is.EqualTo(130));
            Assert.That(effective.FailuresOnly, Is.True);
            Assert.That(effective.UnfinishedOnly, Is.True);
            Assert.That(effective.SearchText, Is.EqualTo("shared"));
            Assert.That(effective.TriggerStage, Is.EqualTo(BattleDiagnosticTriggerAnalysisStage.Budget));
            Assert.That(effective.TriggerResult, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Blocked));
            Assert.That(effective.TriggerContextKind, Is.EqualTo(4));
            Assert.That(effective.TriggerOriginKind, Is.EqualTo(5));
        }

        [Test]
        public void EventsWorkspaceFilter_ChangesCacheKeyAndInvalidatesFixedRevisionPaging()
        {
            var events = new List<BattleDiagnosticEvent>();
            for (var frame = 201; frame >= 1; frame--)
            {
                events.Add(new BattleDiagnosticEvent(
                    RecordingSession.Scope,
                    frame,
                    frame,
                    frame,
                    BattleDiagnosticEventKind.Damage,
                    BattleDiagnosticEventChannel.DamageAndHeal,
                    BattleDiagnosticEventOutcome.Succeeded));
            }

            var session = new RecordingSession
            {
                EventStoreRevision = 7,
                Events = events,
                PageEventResults = true
            };
            var viewModel = new BattleDebugDiagnosticEventsViewModel
            {
                FilterBySelectedActor = false,
                EventScope = BattleDebugDiagnosticEventScope.All,
                RecentFrameCount = 0
            };
            var initial = BattleDiagnosticFilter.Default;
            viewModel.RefreshIfNeeded(session, 0, false, in initial);
            viewModel.RefreshIfNeeded(session, 0, false, in initial);
            Assert.That(session.EventQueryCount, Is.EqualTo(1));
            Assert.That(viewModel.HasMore, Is.True);

            var changed = initial.WithSearchText("damage");
            Assert.That(viewModel.LoadMore(session, 0, false, in changed), Is.False);
            Assert.That(session.EventQueryCount, Is.EqualTo(1));
            Assert.That(viewModel.PagingStatusMessage, Does.Contain("筛选条件已变化"));

            viewModel.RefreshIfNeeded(session, 0, false, in changed);
            Assert.That(session.EventQueryCount, Is.EqualTo(2));
            Assert.That(session.LastEventQuery.Filter.SearchText, Is.EqualTo("damage"));
        }

        [Test]
        public void EventsClearLocalFilters_DoesNotMutateWorkspaceFilter()
        {
            var workspace = new BattleDiagnosticWorkspaceState();
            var shared = BattleDiagnosticFilter.Default.WithSearchText("shared");
            workspace.SetFilter(shared);
            var viewModel = new BattleDebugDiagnosticEventsViewModel
            {
                FilterBySelectedActor = true,
                FailuresOnly = true,
                EventScope = BattleDebugDiagnosticEventScope.Effects,
                RecentFrameCount = 600,
                ConfigId = 7,
                SearchText = "local"
            };

            viewModel.ClearLocalFilters();

            Assert.That(workspace.Filter, Is.EqualTo(shared));
            Assert.That(viewModel.HasActiveFilter, Is.False);
            Assert.That(viewModel.RecentFrameCount, Is.Zero);
            var expectedLocal = new BattleDiagnosticFilter(
                BattleDiagnosticFilter.Default.Frames,
                BattleDiagnosticEventChannel.All,
                triggerValue: BattleDiagnosticTriggerValueFilter.Valuable);
            Assert.That(viewModel.BuildLocalFilter(99, true), Is.EqualTo(expectedLocal));
        }

        [Test]
        public void EventsIssueGroups_AggregateStructuredTriggerFailuresAndFocusTheSelectedGroup()
        {
            var first = new BattleDiagnosticTriggerAnalysisPayload(
                7001,
                contextKind: 2,
                originKind: 3,
                BattleDiagnosticTriggerAnalysisStage.Conditions,
                BattleDiagnosticTriggerAnalysisResult.Failed,
                failureKey: "missingMana",
                reason: "Mana is insufficient.");
            var second = new BattleDiagnosticTriggerAnalysisPayload(
                7001,
                contextKind: 2,
                originKind: 3,
                BattleDiagnosticTriggerAnalysisStage.Conditions,
                BattleDiagnosticTriggerAnalysisResult.Failed,
                failureKey: "missingMana",
                reason: "Mana is insufficient.");
            var blocked = new BattleDiagnosticTriggerAnalysisPayload(
                7002,
                contextKind: 2,
                originKind: 3,
                BattleDiagnosticTriggerAnalysisStage.Budget,
                BattleDiagnosticTriggerAnalysisResult.Blocked,
                failureKey: "DepthLimit",
                reason: "Trigger depth limit reached.");
            var session = new RecordingSession
            {
                EventStoreRevision = 3,
                Events = new[]
                {
                    TriggerEvent(frame: 14, sequence: 3, configId: 7002, in blocked),
                    TriggerEvent(frame: 13, sequence: 2, configId: 7001, in second),
                    TriggerEvent(frame: 11, sequence: 1, configId: 7001, in first)
                }
            };
            var viewModel = new BattleDebugDiagnosticEventsViewModel
            {
                FilterBySelectedActor = false,
                EventScope = BattleDebugDiagnosticEventScope.All,
                RecentFrameCount = 0
            };

            viewModel.RefreshIfNeeded(session, 0, false);

            Assert.That(viewModel.IssueGroups, Has.Count.EqualTo(2));
            var missingMana = viewModel.IssueGroups[0];
            Assert.That(missingMana.Count, Is.EqualTo(2));
            Assert.That(missingMana.FirstFrame, Is.EqualTo(11));
            Assert.That(missingMana.LatestFrame, Is.EqualTo(13));
            Assert.That(missingMana.FrameSpan, Is.EqualTo(2));
            Assert.That(missingMana.ConfigId, Is.EqualTo(7001));
            Assert.That(missingMana.SearchText, Is.EqualTo("missingMana"));
            Assert.That(missingMana.TriggerStage, Is.EqualTo(BattleDiagnosticTriggerAnalysisStage.Conditions));
            Assert.That(missingMana.TriggerResult, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Failed));

            viewModel.FocusIssueGroup(in missingMana);
            viewModel.RefreshIfNeeded(session, 0, false);

            Assert.That(viewModel.FilterBySelectedActor, Is.False);
            Assert.That(viewModel.FailuresOnly, Is.True);
            Assert.That(viewModel.EventScope, Is.EqualTo(BattleDebugDiagnosticEventScope.All));
            Assert.That(viewModel.RecentFrameCount, Is.Zero);
            Assert.That(session.LastEventQuery.Filter.ConfigId, Is.EqualTo(7001));
            Assert.That(session.LastEventQuery.Filter.SearchText, Is.EqualTo("missingMana"));
            Assert.That(session.LastEventQuery.Filter.TriggerStage, Is.EqualTo(BattleDiagnosticTriggerAnalysisStage.Conditions));
            Assert.That(session.LastEventQuery.Filter.TriggerResult, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Failed));
        }

        [Test]
        public void EventsTriggerFlows_GroupStagesByRootAndExpandAggregateOccurrences()
        {
            var conditions = new BattleDiagnosticTriggerAnalysisAggregatePayload(
                triggerId: 7001,
                contextKind: 2,
                originKind: 3,
                BattleDiagnosticTriggerAnalysisStage.Conditions,
                BattleDiagnosticTriggerAnalysisResult.Failed,
                detailCode: 11,
                occurrenceCount: 60,
                firstFrame: 11,
                lastFrame: 70,
                firstContextId: 902,
                lastContextId: 961,
                firstRootContextId: 900,
                lastRootContextId: 900,
                failureKey: "predicateMiss",
                sampleReason: "Condition remained false.");
            var events = new[]
            {
                TriggerFlowEvent(72, 4, 7001, 900, 904,
                    BattleDiagnosticTriggerAnalysisStage.Execution,
                    BattleDiagnosticTriggerAnalysisResult.Failed,
                    "executionFailed"),
                TriggerFlowEvent(71, 3, 7001, 900, 903,
                    BattleDiagnosticTriggerAnalysisStage.Plan,
                    BattleDiagnosticTriggerAnalysisResult.Passed),
                TriggerAggregateEvent(70, 2, 7001, 900, 961, in conditions),
                TriggerFlowEvent(10, 1, 7001, 900, 901,
                    BattleDiagnosticTriggerAnalysisStage.Budget,
                    BattleDiagnosticTriggerAnalysisResult.Passed)
            };

            var flows = BattleDebugDiagnosticEventsViewModel.BuildTriggerFlows(events);

            Assert.That(flows, Has.Count.EqualTo(1));
            var flow = flows[0];
            Assert.That(flow.TriggerId, Is.EqualTo(7001));
            Assert.That(flow.RootContextId, Is.EqualTo(900));
            Assert.That(flow.FirstFrame, Is.EqualTo(10));
            Assert.That(flow.LastFrame, Is.EqualTo(72));
            Assert.That(flow.LatestSequence, Is.EqualTo(4));
            Assert.That(flow.Budget.LatestResult, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Passed));
            Assert.That(flow.Conditions.EventCount, Is.EqualTo(1));
            Assert.That(flow.Conditions.OccurrenceCount, Is.EqualTo(60));
            Assert.That(flow.Conditions.FailedCount, Is.EqualTo(60));
            Assert.That(flow.Conditions.FirstFrame, Is.EqualTo(11));
            Assert.That(flow.Conditions.LastFrame, Is.EqualTo(70));
            Assert.That(flow.Plan.LatestResult, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Passed));
            Assert.That(flow.Execution.LatestResult, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Failed));
            Assert.That(flow.Execution.FailureKey, Is.EqualTo("executionFailed"));
        }

        [Test]
        public void EventsTriggerFlows_KeepCrossRootAggregateSeparateFromSingleRootFlow()
        {
            var aggregate = new BattleDiagnosticTriggerAnalysisAggregatePayload(
                triggerId: 7001,
                contextKind: 2,
                originKind: 3,
                BattleDiagnosticTriggerAnalysisStage.Conditions,
                BattleDiagnosticTriggerAnalysisResult.Failed,
                detailCode: 11,
                occurrenceCount: 20,
                firstFrame: 20,
                lastFrame: 39,
                firstContextId: 120,
                lastContextId: 139,
                firstRootContextId: 100,
                lastRootContextId: 200,
                failureKey: "predicateMiss");
            var events = new[]
            {
                TriggerFlowEvent(40, 2, 7001, 200, 140,
                    BattleDiagnosticTriggerAnalysisStage.Execution,
                    BattleDiagnosticTriggerAnalysisResult.Passed),
                TriggerAggregateEvent(39, 1, 7001, 200, 139, in aggregate),
                TriggerFlowEvent(38, 3, 7001, 0, 139,
                    BattleDiagnosticTriggerAnalysisStage.Conditions,
                    BattleDiagnosticTriggerAnalysisResult.Failed)
            };

            var flows = BattleDebugDiagnosticEventsViewModel.BuildTriggerFlows(events);
            var groups = BattleDebugDiagnosticEventsViewModel.GroupTriggerFlows(flows);

            Assert.That(flows, Has.Count.EqualTo(3));
            Assert.That(flows[0].RootContextId, Is.EqualTo(200));
            Assert.That(flows[0].SpansMultipleRoots, Is.False);
            Assert.That(flows[1].RootContextId, Is.Zero);
            Assert.That(flows[1].SpansMultipleRoots, Is.True);
            Assert.That(flows[1].FirstRootContextId, Is.EqualTo(100));
            Assert.That(flows[1].LastRootContextId, Is.EqualTo(200));
            Assert.That(flows[1].Conditions.OccurrenceCount, Is.EqualTo(20));
            Assert.That(flows[1].Conditions.LatestIssueSequence, Is.EqualTo(1));
            Assert.That(flows[1].Execution.IsObserved, Is.False);
            Assert.That(groups, Has.Count.EqualTo(3));
            Assert.That(groups[0].Key, Is.EqualTo((200L, false)));
            Assert.That(groups[1].Key, Is.EqualTo((0L, true)));
            Assert.That(groups[2].Key, Is.EqualTo((0L, false)));
            Assert.That(groups[1].Flows[0].LatestSequence, Is.EqualTo(1));
            Assert.That(groups[2].Flows[0].LatestSequence, Is.EqualTo(3));
        }

        [Test]
        public void EventsTriggerFlowTree_KeepsAllFlowsInTheLoadedWorkset()
        {
            var events = new BattleDiagnosticEvent[15];
            for (var index = 0; index < events.Length; index++)
            {
                events[index] = TriggerFlowEvent(index, index + 1, 7001 + index, 900, 910 + index,
                    BattleDiagnosticTriggerAnalysisStage.Execution, BattleDiagnosticTriggerAnalysisResult.Passed);
            }

            var table = BattleDebugDiagnosticEventsViewModel.BuildTriggerFlows(events);
            var treeFlows = BattleDebugDiagnosticEventsViewModel.BuildTriggerFlows(events, limitToRecent: false);
            var groups = BattleDebugDiagnosticEventsViewModel.GroupTriggerFlows(treeFlows);

            Assert.That(table, Has.Count.EqualTo(12));
            Assert.That(groups, Has.Count.EqualTo(1));
            Assert.That(groups[0].Key, Is.EqualTo((900L, false)));
            Assert.That(groups[0].Flows, Has.Count.EqualTo(15));
            Assert.That(groups[0].Flows[0].LatestSequence, Is.EqualTo(15));
            Assert.That(groups[0].Flows[14].LatestSequence, Is.EqualTo(1));
            Assert.That(groups[0].IssueFlowCount, Is.Zero);
        }

        [Test]
        public void EventsTriggerFlowTree_KeepsIssueEvidenceAfterAStagePasses()
        {
            var events = new[]
            {
                TriggerFlowEvent(12, 4, 7001, 900, 904,
                    BattleDiagnosticTriggerAnalysisStage.Conditions, BattleDiagnosticTriggerAnalysisResult.Passed),
                TriggerFlowEvent(11, 3, 7001, 900, 903,
                    BattleDiagnosticTriggerAnalysisStage.Conditions, BattleDiagnosticTriggerAnalysisResult.Blocked),
                TriggerFlowEvent(10, 2, 7001, 900, 902,
                    BattleDiagnosticTriggerAnalysisStage.Conditions, BattleDiagnosticTriggerAnalysisResult.Failed),
                TriggerFlowEvent(9, 1, 7001, 900, 901,
                    BattleDiagnosticTriggerAnalysisStage.Budget, BattleDiagnosticTriggerAnalysisResult.Blocked)
            };

            var flows = BattleDebugDiagnosticEventsViewModel.BuildTriggerFlows(events, limitToRecent: false);
            var group = BattleDebugDiagnosticEventsViewModel.GroupTriggerFlows(flows)[0];
            var flow = group.Flows[0];

            Assert.That(group.IssueFlowCount, Is.EqualTo(1));
            Assert.That(flow.Conditions.LatestResult, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Passed));
            Assert.That(flow.Conditions.LatestSequence, Is.EqualTo(4));
            Assert.That(flow.Conditions.LatestIssueSequence, Is.EqualTo(3));
            Assert.That(flow.Conditions.FailedCount, Is.EqualTo(1));
            Assert.That(flow.Conditions.BlockedCount, Is.EqualTo(1));
            Assert.That(flow.Execution.IsObserved, Is.False);
            Assert.That(flow.Execution.HasIssue, Is.False);
        }

        [Test]
        public void EventsTriggerAnalysis_SeparatesRetainedEventCountFromAggregateOccurrences()
        {
            var index = new BattleTriggerAnalysisIndex();
            var firstCase = new AbilityKit.Demo.Moba.EnvironmentModel.MobaScenarioRunIndex.Case { caseId = "first" };
            var secondCase = new AbilityKit.Demo.Moba.EnvironmentModel.MobaScenarioRunIndex.Case { caseId = "second" };
            var raw = TriggerFlowEvent(12, 3, 7001, 900, 904,
                BattleDiagnosticTriggerAnalysisStage.Execution, BattleDiagnosticTriggerAnalysisResult.Passed);
            var payload = new BattleDiagnosticTriggerAnalysisAggregatePayload(
                7001, 2, 3, BattleDiagnosticTriggerAnalysisStage.Conditions, BattleDiagnosticTriggerAnalysisResult.Failed,
                detailCode: 1, occurrenceCount: 20, firstFrame: 10, lastFrame: 12, firstContextId: 901, lastContextId: 904,
                firstRootContextId: 901, lastRootContextId: 900);
            var summary = TriggerAggregateEvent(12, 4, 7001, 900, 904, in payload);
            index.AddCase(firstCase, new[] { raw, summary });
            index.AddCase(secondCase, new[] { summary });

            var observed = index.Observed[7001];
            Assert.That(observed.RecordCount, Is.EqualTo(3));
            Assert.That(observed.ObservedCount, Is.EqualTo(41));
            Assert.That(observed.Issues[(BattleDiagnosticTriggerAnalysisStage.Conditions, BattleDiagnosticTriggerAnalysisResult.Failed)], Is.EqualTo(40));
            Assert.That(observed.Cases, Has.Count.EqualTo(2));
            Assert.That(observed.Cases[0].IsRaw, Is.True);
            Assert.That(observed.Cases[0].Event.Sequence, Is.EqualTo(3));
            Assert.That(observed.Cases[1].IsRaw, Is.False);
        }

        [Test]
        public void EventsTriggerTraceLink_ResolvesRecordedNodeWithoutGuessingFromItsRoot()
        {
            var evidence = TriggerFlowEvent(12, 4, 7001, 900, 904,
                BattleDiagnosticTriggerAnalysisStage.Execution, BattleDiagnosticTriggerAnalysisResult.Passed);
            var root = TraceNode(900, 900, 0, "Cast");
            var child = TraceNode(900, 904, 900, "Effect");
            var session = new RecordingSession { TraceNodes = new[] { root, child } };

            Assert.That(BattleDebugNavigation.TryResolveTriggerTraceNode(session, in evidence, out var node), Is.True);
            Assert.That(node.ContextId, Is.EqualTo(904));
            session.TraceNodes = new[] { root };
            Assert.That(BattleDebugNavigation.TryResolveTriggerTraceNode(session, in evidence, out _), Is.False);
            var otherSession = new RecordingSession(worldInstanceId: 2) { TraceNodes = new[] { root, child } };
            Assert.That(BattleDebugNavigation.TryResolveTriggerTraceNode(otherSession, in evidence, out _), Is.False);

            var rootEvidence = TriggerFlowEvent(12, 5, 7001, 900, 0,
                BattleDiagnosticTriggerAnalysisStage.Conditions, BattleDiagnosticTriggerAnalysisResult.Failed);
            Assert.That(BattleDebugNavigation.TryResolveTriggerTraceNode(session, in rootEvidence, out var rootNode), Is.True);
            Assert.That(rootNode.ContextId, Is.EqualTo(900));
        }

        [Test]
        public void EventsTriggerTraceLink_FocusesNodeOrRootAndRejectsAggregateDuringPaging()
        {
            var evidence = TriggerFlowEvent(12, 3, 7001, 900, 904,
                BattleDiagnosticTriggerAnalysisStage.Conditions, BattleDiagnosticTriggerAnalysisResult.Failed);
            var sameRoot = TriggerFlowEvent(11, 2, 7001, 900, 905,
                BattleDiagnosticTriggerAnalysisStage.Execution, BattleDiagnosticTriggerAnalysisResult.Passed);
            var aggregate = new BattleDiagnosticTriggerAnalysisAggregatePayload(
                7001, 2, 3, BattleDiagnosticTriggerAnalysisStage.Conditions, BattleDiagnosticTriggerAnalysisResult.Failed,
                detailCode: 1, occurrenceCount: 2, firstFrame: 10, lastFrame: 12, firstContextId: 901, lastContextId: 904,
                firstRootContextId: 901, lastRootContextId: 900);
            var summary = TriggerAggregateEvent(12, 1, 7001, 900, 904, in aggregate);
            var events = new BattleDiagnosticEvent[201];
            for (var index = 0; index < 199; index++) events[index] = summary;
            events[199] = evidence;
            events[200] = sameRoot;
            var session = new RecordingSession { Events = events, PageEventResults = true, EventStoreRevision = 7 };
            var model = new BattleDebugDiagnosticEventsViewModel();

            Assert.That(BattleDebugNavigation.TryGetTriggerTraceEvidence(RecordingSession.Scope, in summary, out _, out _), Is.False);
            model.FocusTriggerTrace(900, 904);
            Assert.That(model.RefreshIfNeeded(session, 0, false), Is.EqualTo(new[] { evidence }));
            Assert.That(session.LastEventQuery.Filter.RootContextId, Is.EqualTo(900));
            Assert.That(session.LastEventQuery.Filter.ContextId, Is.EqualTo(904));
            Assert.That(model.LoadMore(session, 0, false, BattleDiagnosticFilter.Default), Is.True);
            Assert.That(model.Items, Is.EqualTo(new[] { evidence }));

            model.FocusTriggerTrace(900, 0);
            model.RefreshIfNeeded(session, 0, false);
            Assert.That(session.LastEventQuery.Filter.ContextId, Is.Zero);
            Assert.That(model.LoadMore(session, 0, false, BattleDiagnosticFilter.Default), Is.True);
            Assert.That(model.Items, Is.EqualTo(new[] { evidence, sameRoot }));
            model.ClearCorrelationFocus();
            Assert.That(model.IsTriggerTraceFocus, Is.False);
        }

        [Test]
        public void SkillCastFlows_BridgeCommandTraceAndRuntimeIntoChronologicalTimeline()
        {
            var runtime = new BattleDiagnosticRuntimeHandle(700, 2);
            var inputData = new BattleDiagnosticInputCommandPayload(
                4401, 10, "player-one", 17, true, 0, "accepted", skillSlot: 2);
            var inputPayload = BattleDiagnosticEventPayload.FromInputCommand(in inputData);
            var searchData = new BattleDiagnosticTargetSearchPayload(
                4401, 9, 4, 2, 1, "9", "selected");
            var searchPayload = BattleDiagnosticEventPayload.FromTargetSearch(in searchData);
            var startedData = new BattleDiagnosticSkillExecutionPayload(
                4401, BattleDiagnosticSkillExecutionStage.CastStarted, 2, 3, 17);
            var startedPayload = BattleDiagnosticEventPayload.FromSkillExecution(in startedData);
            var economyData = new BattleDiagnosticSkillExecutionPayload(
                4401, BattleDiagnosticSkillExecutionStage.EconomyCommitted, 2, 3, 17,
                cooldownMs: 800);
            var economyPayload = BattleDiagnosticEventPayload.FromSkillExecution(in economyData);
            var failedData = new BattleDiagnosticSkillExecutionPayload(
                4401, BattleDiagnosticSkillExecutionStage.CastFailed, 2, 3, 17,
                detail: "execution failed");
            var failedPayload = BattleDiagnosticEventPayload.FromSkillExecution(in failedData);
            var otherData = new BattleDiagnosticSkillExecutionPayload(
                4402, BattleDiagnosticSkillExecutionStage.CastCompleted, 1, 1, 18);
            var otherPayload = BattleDiagnosticEventPayload.FromSkillExecution(in otherData);
            var events = new[]
            {
                SkillCastEvent(30, 7, BattleDiagnosticEventKind.SkillRuntimeEnded,
                    BattleDiagnosticEventOutcome.Succeeded, 101, 901, default, in otherPayload),
                SkillCastEvent(15, 6, BattleDiagnosticEventKind.SkillRuntimeEnded,
                    BattleDiagnosticEventOutcome.Failed, 101, 900, runtime, in failedPayload),
                SkillCastEvent(14, 5, BattleDiagnosticEventKind.Damage,
                    BattleDiagnosticEventOutcome.Succeeded, 301, 900, runtime),
                SkillCastEvent(13, 4, BattleDiagnosticEventKind.SkillEconomy,
                    BattleDiagnosticEventOutcome.Succeeded, 101, 900, runtime, in economyPayload),
                SkillCastEvent(12, 3, BattleDiagnosticEventKind.SkillRuntimeStarted,
                    BattleDiagnosticEventOutcome.None, 101, 900, runtime, in startedPayload),
                SkillCastEvent(11, 2, BattleDiagnosticEventKind.TargetSearch,
                    BattleDiagnosticEventOutcome.Succeeded, 101, 900, default, in searchPayload),
                SkillCastEvent(10, 1, BattleDiagnosticEventKind.InputCommand,
                    BattleDiagnosticEventOutcome.Succeeded, 101, 0, default, in inputPayload),
            };

            var flows = BattleDebugDiagnosticEventsViewModel.BuildSkillCastFlows(events);

            Assert.That(flows, Has.Count.EqualTo(2));
            var flow = FindSkillCastFlow(flows, 4401);
            Assert.That(flow.RootContextId, Is.EqualTo(900));
            Assert.That(flow.SkillRuntime, Is.EqualTo(runtime));
            Assert.That(flow.SkillId, Is.EqualTo(101));
            Assert.That(flow.SkillSlot, Is.EqualTo(2));
            Assert.That(flow.SkillLevel, Is.EqualTo(3));
            Assert.That(flow.CastSequence, Is.EqualTo(17));
            Assert.That(flow.FirstFrame, Is.EqualTo(10));
            Assert.That(flow.LastFrame, Is.EqualTo(15));
            Assert.That(flow.LatestSequence, Is.EqualTo(6));
            Assert.That(flow.Outcome, Is.EqualTo(BattleDiagnosticEventOutcome.Failed));
            Assert.That(flow.InputCount, Is.EqualTo(1));
            Assert.That(flow.TargetSearchCount, Is.EqualTo(1));
            Assert.That(flow.SkillStageCount, Is.EqualTo(2));
            Assert.That(flow.EconomyCount, Is.EqualTo(1));
            Assert.That(flow.ConsequenceCount, Is.EqualTo(1));
            Assert.That(flow.Events.Count, Is.EqualTo(6));
            Assert.That(flow.Events[0].Sequence, Is.EqualTo(1));
            Assert.That(flow.Events[5].Sequence, Is.EqualTo(6));
            Assert.That(flow.TryGetTiming(BattleDebugSkillCastPhase.Cast, out var castTiming), Is.True);
            Assert.That(castTiming.DurationFrames, Is.EqualTo(3));
            Assert.That(flow.TryGetTiming(BattleDebugSkillCastPhase.Total, out var totalTiming), Is.True);
            Assert.That(totalTiming.DurationFrames, Is.EqualTo(5));
            var clipboard = BattleDebugDiagnosticEventsPanel.BuildSkillCastClipboardText(in flow);
            StringAssert.Contains("CommandId=4401", clipboard);
            StringAssert.Contains("RootContextId=900", clipboard);
            StringAssert.Contains("Outcome=Failed", clipboard);
            StringAssert.Contains("Event=F10 #1 InputCommand", clipboard);
            StringAssert.Contains("Event=F15 #6 SkillRuntimeEnded", clipboard);
        }

        [Test]
        public void SkillCastFlows_FallBackToTraceAndRuntimeAfterRollbackAndIgnoreUnanchoredTrace()
        {
            var runtime = new BattleDiagnosticRuntimeHandle(55, 3);
            var finalizedData = new BattleDiagnosticSkillExecutionPayload(
                0, BattleDiagnosticSkillExecutionStage.RuntimeFinalized, 2, 3, 17,
                endReason: 1);
            var finalizedPayload = BattleDiagnosticEventPayload.FromSkillExecution(in finalizedData);
            var events = new[]
            {
                SkillCastEvent(8, 3, BattleDiagnosticEventKind.Damage,
                    BattleDiagnosticEventOutcome.Succeeded, 301, 999, default),
                SkillCastEvent(5, 2, BattleDiagnosticEventKind.SkillRuntimeEnded,
                    BattleDiagnosticEventOutcome.Succeeded, 101, 800, runtime, in finalizedPayload),
                SkillCastEvent(4, 1, BattleDiagnosticEventKind.Damage,
                    BattleDiagnosticEventOutcome.Succeeded, 301, 0, runtime),
            };

            var flows = BattleDebugDiagnosticEventsViewModel.BuildSkillCastFlows(events);

            Assert.That(flows, Has.Count.EqualTo(1));
            Assert.That(flows[0].CommandId, Is.Zero);
            Assert.That(flows[0].RootContextId, Is.EqualTo(800));
            Assert.That(flows[0].SkillRuntime, Is.EqualTo(runtime));
            Assert.That(flows[0].Outcome, Is.EqualTo(BattleDiagnosticEventOutcome.Succeeded));
            Assert.That(flows[0].Events.Count, Is.EqualTo(2));
            Assert.That(flows[0].ConsequenceCount, Is.EqualTo(1));
        }

        [Test]
        public void SkillCastComparisons_UseSuccessfulMedianAndFlagSlowPhases()
        {
            var events = new List<BattleDiagnosticEvent>();
            var sequence = 0L;
            AddSuccessfulSkillCast(
                events, 4401, 900, 700, inputFrame: 0, castStartFrame: 1, castEndFrame: 3,
                ref sequence);
            AddSuccessfulSkillCast(
                events, 4402, 901, 701, inputFrame: 10, castStartFrame: 11, castEndFrame: 13,
                ref sequence);
            AddSuccessfulSkillCast(
                events, 4403, 902, 702, inputFrame: 20, castStartFrame: 21, castEndFrame: 31,
                ref sequence);

            var flows = BattleDebugDiagnosticEventsViewModel.BuildSkillCastFlows(events);
            var comparisons = BattleDebugDiagnosticEventsViewModel.BuildSkillCastComparisons(flows);

            Assert.That(flows, Has.Count.EqualTo(3));
            Assert.That(comparisons, Has.Count.EqualTo(1));
            var comparison = comparisons[0];
            Assert.That(comparison.SkillId, Is.EqualTo(101));
            Assert.That(comparison.SkillLevel, Is.EqualTo(3));
            Assert.That(comparison.CastCount, Is.EqualTo(3));
            Assert.That(comparison.BaselineSampleCount, Is.EqualTo(3));
            Assert.That(comparison.HasReliableBaseline, Is.True);
            Assert.That(comparison.MedianTotalFrames, Is.EqualTo(3));
            Assert.That(comparison.ProblemCount, Is.Zero);

            var slowCast = FindSkillCastFlow(flows, 4403);
            Assert.That(TryFindDeviation(
                comparison.Deviations,
                slowCast.Key,
                BattleDebugSkillCastPhase.Cast,
                out var castDeviation), Is.True);
            Assert.That(castDeviation.ActualFrames, Is.EqualTo(10));
            Assert.That(castDeviation.BaselineFrames, Is.EqualTo(2));
            Assert.That(TryFindDeviation(
                comparison.Deviations,
                slowCast.Key,
                BattleDebugSkillCastPhase.Total,
                out var totalDeviation), Is.True);
            Assert.That(totalDeviation.ActualFrames, Is.EqualTo(11));
            Assert.That(totalDeviation.BaselineFrames, Is.EqualTo(3));
        }

        [Test]
        public void EventsIssueGroups_AggregateSkillFailuresByStableFieldsAndFocusCode()
        {
            const string stableCode = "Cast.TargetOutOfRange";
            var firstFailure = new BattleDiagnosticSkillFailurePayload(
                slot: 2,
                source: "Cast",
                stage: "Preparation",
                code: stableCode,
                message: "Target is outside cast range.");
            var secondFailure = new BattleDiagnosticSkillFailurePayload(
                slot: 2,
                source: "Cast",
                stage: "Preparation",
                code: stableCode,
                message: "The selected target moved out of range.");
            var firstPayload = BattleDiagnosticEventPayload.FromSkillFailure(in firstFailure);
            var secondPayload = BattleDiagnosticEventPayload.FromSkillFailure(in secondFailure);
            var session = new RecordingSession
            {
                EventStoreRevision = 4,
                Events = new[]
                {
                    new BattleDiagnosticEvent(
                        RecordingSession.Scope,
                        15,
                        2,
                        2,
                        BattleDiagnosticEventKind.SkillFailure,
                        BattleDiagnosticEventChannel.Skill,
                        BattleDiagnosticEventOutcome.Failed,
                        configId: 101,
                        payloadVersion: BattleDiagnosticSkillFailurePayload.CurrentSchemaVersion,
                        summary: "Second localized summary",
                        payload: secondPayload),
                    new BattleDiagnosticEvent(
                        RecordingSession.Scope,
                        12,
                        1,
                        1,
                        BattleDiagnosticEventKind.SkillFailure,
                        BattleDiagnosticEventChannel.Skill,
                        BattleDiagnosticEventOutcome.Failed,
                        configId: 101,
                        payloadVersion: BattleDiagnosticSkillFailurePayload.CurrentSchemaVersion,
                        summary: "First localized summary",
                        payload: firstPayload)
                }
            };
            var viewModel = new BattleDebugDiagnosticEventsViewModel
            {
                FilterBySelectedActor = false,
                EventScope = BattleDebugDiagnosticEventScope.All,
                RecentFrameCount = 0
            };

            viewModel.RefreshIfNeeded(session, 0, false);

            Assert.That(viewModel.IssueGroups, Has.Count.EqualTo(1));
            var group = viewModel.IssueGroups[0];
            Assert.That(group.Count, Is.EqualTo(2));
            Assert.That(group.FirstFrame, Is.EqualTo(12));
            Assert.That(group.LatestFrame, Is.EqualTo(15));
            Assert.That(group.FrameSpan, Is.EqualTo(3));
            Assert.That(group.ConfigId, Is.EqualTo(101));
            Assert.That(group.Label, Does.Contain(stableCode));
            Assert.That(group.SearchText, Is.EqualTo(stableCode));
            Assert.That(
                group.TriggerStage,
                Is.EqualTo(BattleDiagnosticTriggerAnalysisStage.Unknown));
            Assert.That(
                group.TriggerResult,
                Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Unknown));

            viewModel.FocusIssueGroup(in group);
            viewModel.RefreshIfNeeded(session, 0, false);

            Assert.That(session.LastEventQuery.Filter.SearchText, Is.EqualTo(stableCode));
            Assert.That(session.LastEventQuery.Filter.ConfigId, Is.EqualTo(101));
            Assert.That(
                session.LastEventQuery.Filter.TriggerStage,
                Is.EqualTo(BattleDiagnosticTriggerAnalysisStage.Unknown));
            Assert.That(
                session.LastEventQuery.Filter.TriggerResult,
                Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Unknown));
        }

        [Test]
        public void EventsWorkset_LoadMoreUsesFixedRevisionAndExpandsIssueRange()
        {
            var failure = new BattleDiagnosticTriggerAnalysisPayload(
                7001,
                contextKind: 2,
                originKind: 3,
                BattleDiagnosticTriggerAnalysisStage.Conditions,
                BattleDiagnosticTriggerAnalysisResult.Failed,
                failureKey: "missingMana",
                reason: "Mana is insufficient.");
            var events = new List<BattleDiagnosticEvent>();
            for (var frame = 201; frame >= 1; frame--)
            {
                events.Add(TriggerEvent(frame, frame, 7001, in failure));
            }

            var session = new RecordingSession
            {
                EventStoreRevision = 7,
                Events = events,
                PageEventResults = true
            };
            var viewModel = new BattleDebugDiagnosticEventsViewModel
            {
                FilterBySelectedActor = false,
                EventScope = BattleDebugDiagnosticEventScope.All,
                RecentFrameCount = 0
            };

            viewModel.RefreshIfNeeded(session, 0, false);

            Assert.That(viewModel.LoadedCount, Is.EqualTo(200));
            Assert.That(viewModel.HasMore, Is.True);
            Assert.That(viewModel.WorksetRevision, Is.EqualTo(7));
            Assert.That(session.LastEventQuery.Page.Offset, Is.Zero);
            Assert.That(session.LastEventQuery.Page.Limit, Is.EqualTo(200));
            Assert.That(session.LastEventQuery.Page.StoreRevision, Is.EqualTo(7));

            session.EventStoreRevision = 8;
            Assert.That(viewModel.LoadMore(session, 0, false), Is.True);

            Assert.That(session.LastEventQuery.Page.Offset, Is.EqualTo(200));
            Assert.That(session.LastEventQuery.Page.StoreRevision, Is.EqualTo(7));
            Assert.That(viewModel.LoadedCount, Is.EqualTo(201));
            Assert.That(viewModel.HasMore, Is.False);
            Assert.That(viewModel.Items[0].Frame, Is.EqualTo(201));
            Assert.That(viewModel.Items[200].Frame, Is.EqualTo(1));
            Assert.That(viewModel.IssueGroups, Has.Count.EqualTo(1));
            Assert.That(viewModel.IssueGroups[0].Count, Is.EqualTo(201));
            Assert.That(viewModel.IssueGroups[0].FirstFrame, Is.EqualTo(1));
            Assert.That(viewModel.IssueGroups[0].LatestFrame, Is.EqualTo(201));
            Assert.That(viewModel.IssueGroups[0].FrameSpan, Is.EqualTo(200));
        }

        [Test]
        public void EventsWorkset_LiveRevisionRefreshRebuildsFirstPage()
        {
            var session = new RecordingSession
            {
                EventStoreRevision = 10,
                Events = new[]
                {
                    new BattleDiagnosticEvent(
                        RecordingSession.Scope,
                        10,
                        10,
                        10,
                        BattleDiagnosticEventKind.Damage,
                        BattleDiagnosticEventChannel.DamageAndHeal,
                        BattleDiagnosticEventOutcome.Succeeded,
                        summary: "old")
                },
                PageEventResults = true
            };
            var viewModel = new BattleDebugDiagnosticEventsViewModel
            {
                FilterBySelectedActor = false,
                EventScope = BattleDebugDiagnosticEventScope.All,
                RecentFrameCount = 0
            };
            viewModel.RefreshIfNeeded(session, 0, false);

            session.EventStoreRevision = 11;
            session.Events = new[]
            {
                new BattleDiagnosticEvent(
                    RecordingSession.Scope,
                    20,
                    20,
                    20,
                    BattleDiagnosticEventKind.Damage,
                    BattleDiagnosticEventChannel.DamageAndHeal,
                    BattleDiagnosticEventOutcome.Succeeded,
                    summary: "new")
            };
            viewModel.RefreshIfNeeded(session, 0, false);

            Assert.That(viewModel.WorksetRevision, Is.EqualTo(11));
            Assert.That(viewModel.LoadedCount, Is.EqualTo(1));
            Assert.That(viewModel.Items[0].Summary, Is.EqualTo("new"));
            Assert.That(session.LastEventQuery.Page.Offset, Is.Zero);
            Assert.That(session.LastEventQuery.Page.StoreRevision, Is.EqualTo(11));
        }

        [Test]
        public void EventsWorkset_EvictedRevisionKeepsLoadedItems()
        {
            var events = new List<BattleDiagnosticEvent>();
            for (var frame = 201; frame >= 1; frame--)
            {
                events.Add(new BattleDiagnosticEvent(
                    RecordingSession.Scope,
                    frame,
                    frame,
                    frame,
                    BattleDiagnosticEventKind.Damage,
                    BattleDiagnosticEventChannel.DamageAndHeal,
                    BattleDiagnosticEventOutcome.Succeeded));
            }

            var session = new RecordingSession
            {
                EventStoreRevision = 12,
                Events = events,
                PageEventResults = true
            };
            var viewModel = new BattleDebugDiagnosticEventsViewModel
            {
                FilterBySelectedActor = false,
                EventScope = BattleDebugDiagnosticEventScope.All,
                RecentFrameCount = 0
            };
            viewModel.RefreshIfNeeded(session, 0, false);
            session.EvictedEventRevision = 12;
            session.EventStoreRevision = 13;

            Assert.That(viewModel.LoadMore(session, 0, false), Is.False);

            Assert.That(viewModel.LoadedCount, Is.EqualTo(200));
            Assert.That(viewModel.Items[0].Frame, Is.EqualTo(201));
            Assert.That(viewModel.HasMore, Is.False);
            Assert.That(viewModel.WorksetRevision, Is.EqualTo(12));
            Assert.That(viewModel.PagingStatusMessage, Does.Contain("已被淘汰"));
            Assert.That(viewModel.PagingStatusMessage, Does.Contain("已保留 200 条"));
        }

        [Test]
        public void EventsFailurePresets_BuildExpectedQueries()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticEventsViewModel();

            viewModel.FocusRecentFailures();
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.LastEventQuery.Filter.FailuresOnly, Is.True);
            Assert.That(session.LastEventQuery.Filter.Channels, Is.EqualTo(BattleDiagnosticEventChannel.All));
            Assert.That(session.LastEventQuery.RecentFrameCount, Is.EqualTo(600));

            viewModel.FocusConditionFailures();
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.LastEventQuery.Filter.Channels, Is.EqualTo(BattleDiagnosticEventChannel.Trigger));
            Assert.That(session.LastEventQuery.Filter.TriggerStage, Is.EqualTo(BattleDiagnosticTriggerAnalysisStage.Conditions));
            Assert.That(session.LastEventQuery.Filter.TriggerResult, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Failed));

            viewModel.FocusTriggerBlocks();
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.LastEventQuery.Filter.Channels, Is.EqualTo(BattleDiagnosticEventChannel.Trigger));
            Assert.That(session.LastEventQuery.Filter.TriggerStage, Is.EqualTo(BattleDiagnosticTriggerAnalysisStage.Budget));
            Assert.That(session.LastEventQuery.Filter.TriggerResult, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Blocked));

            viewModel.FocusTriggerFlows();
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.LastEventQuery.Filter.Channels, Is.EqualTo(BattleDiagnosticEventChannel.Trigger));
            Assert.That(session.LastEventQuery.Filter.FailuresOnly, Is.False);
            Assert.That(session.LastEventQuery.Filter.TriggerStage, Is.EqualTo(BattleDiagnosticTriggerAnalysisStage.Unknown));
            Assert.That(session.LastEventQuery.Filter.TriggerResult, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Unknown));
            Assert.That(session.LastEventQuery.Filter.TriggerValue, Is.EqualTo(BattleDiagnosticTriggerValueFilter.Valuable));

            viewModel.TriggerContextKind = 2;
            viewModel.TriggerOriginKind = 3;
            viewModel.FocusSkillCasts();
            viewModel.RefreshIfNeeded(session, 10, true);
            Assert.That(session.LastEventQuery.Filter.Channels, Is.EqualTo(BattleDiagnosticEventChannel.All));
            Assert.That(session.LastEventQuery.Filter.FailuresOnly, Is.False);
            Assert.That(session.LastEventQuery.Filter.TriggerStage, Is.EqualTo(BattleDiagnosticTriggerAnalysisStage.Unknown));
            Assert.That(session.LastEventQuery.Filter.TriggerResult, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Unknown));
            Assert.That(session.LastEventQuery.Filter.TriggerContextKind, Is.Zero);
            Assert.That(session.LastEventQuery.Filter.TriggerOriginKind, Is.Zero);
            Assert.That(session.LastEventQuery.Filter.TriggerValue, Is.EqualTo(BattleDiagnosticTriggerValueFilter.All));
        }

        [Test]
        public void Events_DefaultQuery_FocusesRecentDamageAndEffectsNewestFirst()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticEventsViewModel();

            viewModel.RefreshIfNeeded(session, 12, true);

            Assert.That(session.LastEventQuery.NewestFirst, Is.True);
            Assert.That(session.LastEventQuery.RecentFrameCount, Is.EqualTo(600));
            Assert.That(
                session.LastEventQuery.Filter.Channels,
                Is.EqualTo(BattleDiagnosticEventChannel.DamageAndHeal | BattleDiagnosticEventChannel.Effect));
            Assert.That(session.LastEventQuery.Filter.ActorId, Is.EqualTo(12));
            Assert.That(session.LastEventQuery.Filter.ActorRelation, Is.EqualTo(BattleDiagnosticActorRelation.Either));
        }

        [Test]
        public void EventsOpenEvent_PinsExactEventAndUpdatesWorkspaceSelection()
        {
            var diagnosticEvent = new BattleDiagnosticEvent(
                RecordingSession.Scope,
                42,
                7,
                8,
                BattleDiagnosticEventKind.BuffRemoved,
                BattleDiagnosticEventChannel.Buff,
                BattleDiagnosticEventOutcome.Succeeded,
                targetActorId: 12,
                configId: 13,
                rootContextId: 14,
                contextId: 15);
            var workspace = new BattleDiagnosticWorkspaceState();
            workspace.AttachSession(RecordingSession.Scope, 50);
            var panel = new BattleDebugDiagnosticEventsPanel();

            panel.OpenEvent(in diagnosticEvent, workspace);

            Assert.That(panel.SelectedEvent, Is.EqualTo(diagnosticEvent));
            Assert.That(workspace.Selection.Kind, Is.EqualTo(BattleDiagnosticSelectionKind.Event));
            Assert.That(workspace.Selection.Id, Is.EqualTo(7));
            Assert.That(workspace.Selection.Frame, Is.EqualTo(42));
            Assert.That(workspace.Selection.RelatedId, Is.EqualTo(14));
            Assert.That(workspace.FrameCursor.Frame, Is.EqualTo(42));
            Assert.That(workspace.FrameCursor.FollowsLive, Is.False);
            Assert.That(workspace.Navigation.Count, Is.EqualTo(1));
        }

        [Test]
        public void EventsClipboardText_IncludesNavigationAndCorrelationFields()
        {
            var diagnosticEvent = new BattleDiagnosticEvent(
                RecordingSession.Scope,
                42,
                7,
                8,
                BattleDiagnosticEventKind.Damage,
                BattleDiagnosticEventChannel.DamageAndHeal,
                BattleDiagnosticEventOutcome.Succeeded,
                sourceActorId: 11,
                targetActorId: 12,
                configId: 13,
                rootContextId: 14,
                contextId: 15,
                skillRuntime: new BattleDiagnosticRuntimeHandle(16, 2),
                attackId: 17,
                summary: "damage result");

            var text = BattleDebugDiagnosticEventsPanel.BuildClipboardText(in diagnosticEvent);

            Assert.That(text, Does.Contain("Sequence=7"));
            Assert.That(text, Does.Contain("Frame=42"));
            Assert.That(text, Does.Contain("SourceActorId=11"));
            Assert.That(text, Does.Contain("TargetActorId=12"));
            Assert.That(text, Does.Contain("RootContextId=14"));
            Assert.That(text, Does.Contain("ContextId=15"));
            Assert.That(text, Does.Contain("SkillRuntime=16:2"));
            Assert.That(text, Does.Contain("AttackId=17"));
            Assert.That(text, Does.EndWith("Summary=damage result"));
        }

        [Test]
        public void EventsClipboardText_IncludesTriggerAnalysisPayload()
        {
            var trigger = new BattleDiagnosticTriggerAnalysisPayload(
                701,
                contextKind: 2,
                originKind: 3,
                BattleDiagnosticTriggerAnalysisStage.Conditions,
                BattleDiagnosticTriggerAnalysisResult.Failed,
                detailCode: 11,
                currentDepth: 1,
                currentFrameCount: 2,
                currentRootCount: 3,
                currentSameTriggerCount: 4,
                failureKey: "missingMana",
                reason: "Missing mana for trigger.");
            var payload = BattleDiagnosticEventPayload.FromTriggerAnalysis(in trigger);
            var diagnosticEvent = new BattleDiagnosticEvent(
                RecordingSession.Scope,
                42,
                7,
                8,
                BattleDiagnosticEventKind.TriggerAnalysis,
                BattleDiagnosticEventChannel.Effect,
                BattleDiagnosticEventOutcome.Failed,
                configId: 701,
                payloadVersion: BattleDiagnosticTriggerAnalysisPayload.CurrentSchemaVersion,
                payload: payload);

            var text = BattleDebugDiagnosticEventsPanel.BuildClipboardText(in diagnosticEvent);

            Assert.That(text, Does.Contain("PayloadKind=TriggerAnalysis"));
            Assert.That(text, Does.Contain("TriggerId=701"));
            Assert.That(text, Does.Contain("TriggerStage=Conditions"));
            Assert.That(text, Does.Contain("TriggerResult=Failed"));
            Assert.That(text, Does.Contain("TriggerFailureKey=missingMana"));
            Assert.That(text, Does.Contain("TriggerReason=Missing mana for trigger."));
        }

        [Test]
        public void EventsClipboardText_IncludesSkillFailurePayload()
        {
            var failure = new BattleDiagnosticSkillFailurePayload(
                slot: 2,
                source: "Cast",
                stage: "Preparation",
                code: "Cast.TargetOutOfRange",
                message: "Target is outside cast range.");
            var payload = BattleDiagnosticEventPayload.FromSkillFailure(in failure);
            var diagnosticEvent = new BattleDiagnosticEvent(
                RecordingSession.Scope,
                42,
                7,
                8,
                BattleDiagnosticEventKind.SkillFailure,
                BattleDiagnosticEventChannel.Skill,
                BattleDiagnosticEventOutcome.Failed,
                configId: 701,
                payloadVersion: BattleDiagnosticSkillFailurePayload.CurrentSchemaVersion,
                payload: payload);

            var text = BattleDebugDiagnosticEventsPanel.BuildClipboardText(in diagnosticEvent);

            Assert.That(text, Does.Contain("PayloadKind=SkillFailure"));
            Assert.That(text, Does.Contain("PayloadSchemaVersion=1"));
            Assert.That(text, Does.Contain("SkillFailureSlot=2"));
            Assert.That(text, Does.Contain("SkillFailureSource=Cast"));
            Assert.That(text, Does.Contain("SkillFailureStage=Preparation"));
            Assert.That(text, Does.Contain("SkillFailureCode=Cast.TargetOutOfRange"));
            Assert.That(text, Does.Contain("SkillFailureMessage=Target is outside cast range."));
        }

        [Test]
        public void EventsClipboardText_IncludesBuffLifecyclePayload()
        {
            var lifecycle = new BattleDiagnosticBuffLifecyclePayload(
                BattleDiagnosticBuffLifecycleStage.Removed,
                stackCount: 3,
                previousStackCount: 4,
                durationMilliseconds: 12000,
                remainingMilliseconds: 250,
                intervalRemainingMilliseconds: 750,
                maxStacks: 5,
                modifierBindingCount: 2,
                modifierSourceId: 77,
                removeReason: 9);
            var payload = BattleDiagnosticEventPayload.FromBuffLifecycle(in lifecycle);
            var diagnosticEvent = new BattleDiagnosticEvent(
                RecordingSession.Scope,
                42,
                7,
                8,
                BattleDiagnosticEventKind.BuffRemoved,
                BattleDiagnosticEventChannel.Buff,
                BattleDiagnosticEventOutcome.Succeeded,
                configId: 701,
                payloadVersion: BattleDiagnosticBuffLifecyclePayload.CurrentSchemaVersion,
                payload: payload);

            var text = BattleDebugDiagnosticEventsPanel.BuildClipboardText(in diagnosticEvent);

            Assert.That(text, Does.Contain("PayloadKind=BuffLifecycle"));
            Assert.That(text, Does.Contain("PayloadSchemaVersion=1"));
            Assert.That(text, Does.Contain("BuffLifecycleStage=Removed"));
            Assert.That(text, Does.Contain("BuffLifecycleStackCount=3"));
            Assert.That(text, Does.Contain("BuffLifecyclePreviousStackCount=4"));
            Assert.That(text, Does.Contain("BuffLifecycleDurationMilliseconds=12000"));
            Assert.That(text, Does.Contain("BuffLifecycleRemainingMilliseconds=250"));
            Assert.That(text, Does.Contain("BuffLifecycleIntervalRemainingMilliseconds=750"));
            Assert.That(text, Does.Contain("BuffLifecycleMaxStacks=5"));
            Assert.That(text, Does.Contain("BuffLifecycleModifierBindingCount=2"));
            Assert.That(text, Does.Contain("BuffLifecycleModifierSourceId=77"));
            Assert.That(text, Does.Contain("BuffLifecycleRemoveReason=9"));
        }

        [Test]
        public void EventsFocusRelated_PrefersRootTraceAndResetsCompetingFilters()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticEventsViewModel
            {
                FilterBySelectedActor = true,
                FailuresOnly = true,
                EventScope = BattleDebugDiagnosticEventScope.Warnings,
                RecentFrameCount = 120,
                SearchText = "failed"
            };
            var diagnosticEvent = new BattleDiagnosticEvent(
                RecordingSession.Scope,
                10,
                1,
                1,
                BattleDiagnosticEventKind.SkillRuntimeStarted,
                BattleDiagnosticEventChannel.Skill,
                BattleDiagnosticEventOutcome.Succeeded,
                rootContextId: 100,
                contextId: 110,
                skillRuntime: new BattleDiagnosticRuntimeHandle(120, 0),
                attackId: 130);

            Assert.That(viewModel.FocusRelated(in diagnosticEvent), Is.True);
            viewModel.RefreshIfNeeded(session, 99, true);

            Assert.That(viewModel.CorrelationFocusLabel, Is.EqualTo("根 Trace=100"));
            Assert.That(viewModel.FilterBySelectedActor, Is.False);
            Assert.That(viewModel.FailuresOnly, Is.False);
            Assert.That(viewModel.EventScope, Is.EqualTo(BattleDebugDiagnosticEventScope.All));
            Assert.That(viewModel.RecentFrameCount, Is.Zero);
            Assert.That(viewModel.SearchText, Is.Empty);
            Assert.That(session.LastEventQuery.Filter.RootContextId, Is.EqualTo(100));
            Assert.That(session.LastEventQuery.Filter.ContextId, Is.Zero);
            Assert.That(session.LastEventQuery.Filter.SkillRuntimeId, Is.Zero);
            Assert.That(session.LastEventQuery.Filter.AttackId, Is.Zero);
            Assert.That(session.LastEventQuery.Filter.ActorId, Is.Zero);
        }

        [Test]
        public void EventsFocusRelated_FallsBackThroughRuntimeAttackAndContext()
        {
            var viewModel = new BattleDebugDiagnosticEventsViewModel();
            var runtimeEvent = new BattleDiagnosticEvent(
                RecordingSession.Scope, 10, 1, 1,
                BattleDiagnosticEventKind.SkillRuntimeStarted,
                BattleDiagnosticEventChannel.Skill,
                BattleDiagnosticEventOutcome.Succeeded,
                contextId: 110,
                skillRuntime: new BattleDiagnosticRuntimeHandle(120, 0),
                attackId: 130);
            var attackEvent = new BattleDiagnosticEvent(
                RecordingSession.Scope, 10, 2, 2,
                BattleDiagnosticEventKind.Damage,
                BattleDiagnosticEventChannel.DamageAndHeal,
                BattleDiagnosticEventOutcome.Succeeded,
                contextId: 110,
                attackId: 130);
            var contextEvent = new BattleDiagnosticEvent(
                RecordingSession.Scope, 10, 3, 3,
                BattleDiagnosticEventKind.EffectStarted,
                BattleDiagnosticEventChannel.Effect,
                BattleDiagnosticEventOutcome.Succeeded,
                contextId: 110);

            Assert.That(viewModel.FocusRelated(in runtimeEvent), Is.True);
            Assert.That(viewModel.SkillRuntimeId, Is.EqualTo(120));
            Assert.That(viewModel.AttackId, Is.Zero);
            Assert.That(viewModel.ContextId, Is.Zero);

            Assert.That(viewModel.FocusRelated(in attackEvent), Is.True);
            Assert.That(viewModel.SkillRuntimeId, Is.Zero);
            Assert.That(viewModel.AttackId, Is.EqualTo(130));
            Assert.That(viewModel.ContextId, Is.Zero);

            Assert.That(viewModel.FocusRelated(in contextEvent), Is.True);
            Assert.That(viewModel.AttackId, Is.Zero);
            Assert.That(viewModel.ContextId, Is.EqualTo(110));
        }

        [Test]
        public void EventsCorrelationFocus_NoIdentifierReturnsFalse_AndClearInvalidatesCache()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticEventsViewModel();
            var noCorrelationEvent = new BattleDiagnosticEvent(
                RecordingSession.Scope, 10, 1, 1,
                BattleDiagnosticEventKind.Damage,
                BattleDiagnosticEventChannel.DamageAndHeal,
                BattleDiagnosticEventOutcome.Succeeded);
            var contextEvent = new BattleDiagnosticEvent(
                RecordingSession.Scope, 10, 2, 2,
                BattleDiagnosticEventKind.EffectStarted,
                BattleDiagnosticEventChannel.Effect,
                BattleDiagnosticEventOutcome.Succeeded,
                contextId: 110);

            Assert.That(viewModel.FocusRelated(in noCorrelationEvent), Is.False);
            Assert.That(viewModel.HasCorrelationFocus, Is.False);

            Assert.That(viewModel.FocusRelated(in contextEvent), Is.True);
            viewModel.RefreshIfNeeded(session, 0, false);
            Assert.That(session.EventQueryCount, Is.EqualTo(1));
            Assert.That(session.LastEventQuery.Filter.ContextId, Is.EqualTo(110));

            viewModel.ClearCorrelationFocus();
            Assert.That(viewModel.HasCorrelationFocus, Is.False);
            Assert.That(viewModel.CorrelationFocusLabel, Is.Empty);
            viewModel.RefreshIfNeeded(session, 0, false);

            Assert.That(session.EventQueryCount, Is.EqualTo(2));
            Assert.That(session.LastEventQuery.Filter.HasCorrelationFilter, Is.False);
        }

        [Test]
        public void EventsCache_IgnoresStateRevision()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticEventsViewModel();
            viewModel.RefreshIfNeeded(session, 0, false);

            session.StateStoreRevision++;
            viewModel.RefreshIfNeeded(session, 0, false);

            Assert.That(session.EventQueryCount, Is.EqualTo(1));
        }

        [Test]
        public void StateCacheKey_IncludesStateRevisionAndFrameInput()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticStateViewModel();

            viewModel.RefreshIfNeeded(session);
            Assert.That(session.WorldQueryCount, Is.EqualTo(1));
            Assert.That(session.ActorQueryCount, Is.EqualTo(1));

            viewModel.RefreshIfNeeded(session);
            Assert.That(session.WorldQueryCount, Is.EqualTo(1));

            session.StateStoreRevision++;
            viewModel.RefreshIfNeeded(session);
            Assert.That(session.WorldQueryCount, Is.EqualTo(2));

            viewModel.FrameInput = 5;
            viewModel.RefreshIfNeeded(session);
            Assert.That(session.WorldQueryCount, Is.EqualTo(3));
            Assert.That(session.LastWorldFrame, Is.EqualTo(5));
            Assert.That(session.LastActorFrame, Is.EqualTo(5));
        }

        [Test]
        public void StateCache_IgnoresEventRevisionAndCachesUnavailableResult()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticStateViewModel();
            viewModel.RefreshIfNeeded(session);

            session.EventStoreRevision++;
            viewModel.RefreshIfNeeded(session);

            Assert.That(session.WorldQueryCount, Is.EqualTo(1));
            Assert.That(session.ActorQueryCount, Is.EqualTo(1));
        }

        [Test]
        public void AttributeCacheKey_IncludesAttributeRevisionActorAndFrame()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticAttributesViewModel();

            viewModel.RefreshIfNeeded(session, 11);
            viewModel.RefreshIfNeeded(session, 11);
            Assert.That(session.AttributeQueryCount, Is.EqualTo(1));
            Assert.That(session.ModifierQueryCount, Is.EqualTo(1));

            session.StateStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);
            Assert.That(session.AttributeQueryCount, Is.EqualTo(1));

            session.ActorAttributeStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);
            viewModel.RefreshIfNeeded(session, 12);
            viewModel.RefreshIfNeeded(session, 12, 5);

            Assert.That(session.AttributeQueryCount, Is.EqualTo(4));
            Assert.That(session.ModifierQueryCount, Is.EqualTo(4));
            Assert.That(session.LastAttributeActorId, Is.EqualTo(12));
            Assert.That(session.LastAttributeFrame, Is.EqualTo(5));
        }

        [Test]
        public void ExactAttributeEvidence_SeparatesFrameZeroFromLatestAndDoesNotQueryModifiers()
        {
            var session = new RecordingSession { ReturnAttributes = true, AttributeFrame = 6 };
            var viewModel = new BattleDebugDiagnosticAttributesViewModel();
            viewModel.RefreshIfNeeded(session, 11);
            Assert.That(viewModel.Attributes[0].Frame, Is.EqualTo(6));

            viewModel.RefreshIfNeeded(session, 11, 0, exactEvidence: true);
            Assert.That(viewModel.Attributes, Is.Empty);
            Assert.That(viewModel.AttributeQueryStatus.Availability, Is.EqualTo(BattleDiagnosticDataAvailability.NotCaptured));
            viewModel.RefreshIfNeeded(session, 11, 0, exactEvidence: true);
            Assert.That(session.AttributeQueryCount, Is.EqualTo(2));
            Assert.That(session.ModifierQueryCount, Is.EqualTo(1));

            viewModel.RefreshIfNeeded(session, 11, 6, exactEvidence: true);
            Assert.That(viewModel.Attributes[0].Frame, Is.EqualTo(6));
            session.AttributeFrame = 0;
            session.ActorAttributeStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11, 0, exactEvidence: true);
            Assert.That(viewModel.Attributes[0].Frame, Is.Zero);
            Assert.That(session.ModifierQueryCount, Is.EqualTo(1));
        }

        [Test]
        public void AttributeCurve_RecordsFramesAndReplacesSameFrameWithoutDuplicatingRevision()
        {
            var session = new RecordingSession { ReturnAttributes = true };
            var viewModel = new BattleDebugDiagnosticAttributesViewModel();
            session.ActorAttributeStoreRevision = 1;
            session.AttributeFrame = 10;
            session.AttributeValue = 5;
            viewModel.RefreshIfNeeded(session, 11);
            viewModel.TrackAttribute(session, 11, 1, true);
            viewModel.TrackAttribute(session, 11, 1, true);

            session.ActorAttributeStoreRevision = 2;
            session.AttributeValue = 8;
            viewModel.RefreshIfNeeded(session, 11);
            viewModel.TrackAttribute(session, 11, 1, true);
            Assert.That(viewModel.History.Count, Is.EqualTo(1));
            Assert.That(viewModel.History[0].FinalValue, Is.EqualTo(8));

            session.ActorAttributeStoreRevision = 3;
            session.AttributeFrame = 12;
            viewModel.RefreshIfNeeded(session, 11);
            viewModel.TrackAttribute(session, 11, 1, true);
            Assert.That(viewModel.History.Select(sample => sample.Frame), Is.EqualTo(new[] { 10, 12 }));

            viewModel.ClearHistory(waitForNextRevision: true);
            viewModel.TrackAttribute(session, 11, 1, true);
            Assert.That(viewModel.History, Is.Empty);
            session.ActorAttributeStoreRevision = 4;
            viewModel.RefreshIfNeeded(session, 11);
            viewModel.TrackAttribute(session, 11, 1, true);
            Assert.That(viewModel.History.Count, Is.EqualTo(1));
        }

        [Test]
        public void AttributeCurve_UsesFrameIntervalAndResetsAfterFrameRollback()
        {
            var session = new RecordingSession { ReturnAttributes = true };
            var viewModel = new BattleDebugDiagnosticAttributesViewModel();
            foreach (var frame in new[] { 10, 11, 12, 13, 14, 16 })
            {
                session.ActorAttributeStoreRevision++;
                session.AttributeFrame = frame;
                session.AttributeValue = frame;
                viewModel.RefreshIfNeeded(session, 11);
                viewModel.TrackAttribute(session, 11, 1, true, intervalFrames: 3);
            }
            Assert.That(viewModel.History.Select(sample => sample.Frame), Is.EqualTo(new[] { 10, 13, 16 }));

            session.ActorAttributeStoreRevision++;
            session.AttributeFrame = 16;
            session.AttributeValue = 99;
            viewModel.RefreshIfNeeded(session, 11);
            viewModel.TrackAttribute(session, 11, 1, true, intervalFrames: 3);
            Assert.That(viewModel.History.Count, Is.EqualTo(3));
            Assert.That(viewModel.History[2].FinalValue, Is.EqualTo(99));

            session.ActorAttributeStoreRevision++;
            session.AttributeFrame = 9;
            viewModel.RefreshIfNeeded(session, 11);
            viewModel.TrackAttribute(session, 11, 1, true, intervalFrames: 3);
            Assert.That(viewModel.History.Select(sample => sample.Frame), Is.EqualTo(new[] { 9 }));
        }

        [Test]
        public void AttributeCurve_ResetsOnSelectionSessionOrFrameRollbackAndIgnoresUnavailable()
        {
            var session = new RecordingSession { ReturnAttributes = true, ActorAttributeStoreRevision = 1, AttributeFrame = 10 };
            var viewModel = new BattleDebugDiagnosticAttributesViewModel();
            viewModel.RefreshIfNeeded(session, 11);
            viewModel.TrackAttribute(session, 11, 1, true);
            viewModel.TrackAttribute(session, 11, 2, true);
            Assert.That(viewModel.History, Is.Empty);
            viewModel.TrackAttribute(session, 11, 1, true);

            session.ActorAttributeStoreRevision = 2;
            session.AttributeFrame = 9;
            viewModel.RefreshIfNeeded(session, 11);
            viewModel.TrackAttribute(session, 11, 1, true);
            Assert.That(viewModel.History.Select(sample => sample.Frame), Is.EqualTo(new[] { 9 }));

            var replacement = new RecordingSession { ReturnAttributes = true, ActorAttributeStoreRevision = 2, AttributeFrame = 20 };
            viewModel.RefreshIfNeeded(replacement, 11);
            viewModel.TrackAttribute(replacement, 11, 1, true);
            Assert.That(replacement.AttributeQueryCount, Is.EqualTo(1));
            Assert.That(viewModel.History.Select(sample => sample.Frame), Is.EqualTo(new[] { 20 }));

            replacement.ReturnAttributes = false;
            replacement.ActorAttributeStoreRevision = 3;
            viewModel.RefreshIfNeeded(replacement, 11);
            viewModel.TrackAttribute(replacement, 11, 1, true);
            Assert.That(viewModel.History.Count, Is.EqualTo(1));
            viewModel.TrackAttribute(replacement, 12, 1, true);
            Assert.That(viewModel.History, Is.Empty);
        }

        [Test]
        public void AttributeCurve_KeepsOnlyMostRecent240Samples()
        {
            var session = new RecordingSession { ReturnAttributes = true };
            var viewModel = new BattleDebugDiagnosticAttributesViewModel();
            for (var frame = 1; frame <= 245; frame++)
            {
                session.ActorAttributeStoreRevision = frame;
                session.AttributeFrame = frame;
                viewModel.RefreshIfNeeded(session, 11);
                viewModel.TrackAttribute(session, 11, 1, true);
            }
            Assert.That(viewModel.History.Count, Is.EqualTo(240));
            Assert.That(viewModel.History[0].Frame, Is.EqualTo(6));
            Assert.That(viewModel.History[239].Frame, Is.EqualTo(245));
        }

        [Test]
        public void EntityFilter_UsesReadOnlyAttributeSnapshotsAndFailsClosedWhenUnavailable()
        {
            var id = new BattleDebugEntityId(11);
            Assert.That(BattleDebugEntityFilter.Matches(null, id, "id:11"), Is.True);

            var session = new RecordingSession(
                additionalCapabilities: BattleDiagnosticCapabilities.ActorAttributes)
            {
                ReturnAttributes = true,
                AttributeFrame = 7,
                AttributeValue = 8
            };
            Assert.That(BattleDebugEntityFilter.Matches(session, id, "attr:Health>=8"), Is.True);
            Assert.That(BattleDebugEntityFilter.Matches(session, id, "attr:1>7"), Is.True);
            Assert.That(BattleDebugEntityFilter.Matches(session, id, "attr:Health>8"), Is.False);
            Assert.That(BattleDebugEntityFilter.Matches(session, id, "attr:Unknown>0"), Is.False);
            Assert.That(session.LastAttributeFrame, Is.Zero);
            Assert.That(session.LastAttributeActorId, Is.EqualTo(11));

            session.ReturnAttributes = false;
            Assert.That(BattleDebugEntityFilter.Matches(session, id, "attr:Health>=8"), Is.False);
            Assert.That(BattleDebugEntityFilter.Matches(null, id, "attr:Health>=8"), Is.False);
        }

        [Test]
        public void EntityFilter_EffectEmptySnapshotIsDifferentFromUnavailable()
        {
            var session = new RecordingSession(
                additionalCapabilities: BattleDiagnosticCapabilities.ActorEffects)
            {
                Effects = Array.Empty<BattleDiagnosticActorEffect>()
            };
            var id = new BattleDebugEntityId(11);
            Assert.That(BattleDebugEntityFilter.Matches(session, id, "effect:count==0"), Is.True);
            session.Effects = null;
            Assert.That(BattleDebugEntityFilter.Matches(session, id, "effect:count==0"), Is.False);
            var unsupported = new RecordingSession();
            Assert.That(BattleDebugEntityFilter.Matches(unsupported, id, "effect:count==0"), Is.False);
        }

        [Test]
        public void BuffCacheKey_TracksBuffAndEventRevisionsIndependently()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticBuffsViewModel();

            viewModel.RefreshIfNeeded(session, 11);
            viewModel.RefreshIfNeeded(session, 11);
            Assert.That(session.BuffQueryCount, Is.EqualTo(1));
            Assert.That(session.EventQueryCount, Is.EqualTo(1));

            session.StateStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);
            Assert.That(session.BuffQueryCount, Is.EqualTo(1));
            Assert.That(session.EventQueryCount, Is.EqualTo(1));

            session.ActorBuffStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);
            Assert.That(session.BuffQueryCount, Is.EqualTo(2));
            Assert.That(session.EventQueryCount, Is.EqualTo(1));

            session.EventStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);
            Assert.That(session.BuffQueryCount, Is.EqualTo(2));
            Assert.That(session.EventQueryCount, Is.EqualTo(2));

            viewModel.RefreshIfNeeded(session, 12);
            viewModel.RefreshIfNeeded(session, 12, 5);

            Assert.That(session.BuffQueryCount, Is.EqualTo(4));
            Assert.That(session.EventQueryCount, Is.EqualTo(4));
            Assert.That(session.LastBuffActorId, Is.EqualTo(12));
            Assert.That(session.LastBuffFrame, Is.EqualTo(5));
        }

        [Test]
        public void BuffTimeline_QueriesTargetActorAndKeepsOnlyStructuredLifecycleEvents()
        {
            var lifecycle = new BattleDiagnosticBuffLifecyclePayload(
                BattleDiagnosticBuffLifecycleStage.Applied,
                stackCount: 1,
                previousStackCount: 0,
                durationMilliseconds: 5000,
                remainingMilliseconds: 5000,
                intervalRemainingMilliseconds: 1000,
                maxStacks: 3,
                modifierBindingCount: 2,
                modifierSourceId: 77,
                removeReason: 0);
            var lifecyclePayload = BattleDiagnosticEventPayload.FromBuffLifecycle(in lifecycle);
            var session = new RecordingSession
            {
                EventStoreRevision = 6,
                Events = new[]
                {
                    new BattleDiagnosticEvent(
                        RecordingSession.Scope,
                        10,
                        1,
                        100,
                        BattleDiagnosticEventKind.BuffAdded,
                        BattleDiagnosticEventChannel.Buff,
                        BattleDiagnosticEventOutcome.Succeeded,
                        sourceActorId: 7,
                        targetActorId: 11,
                        configId: 301,
                        payloadVersion: BattleDiagnosticBuffLifecyclePayload.CurrentSchemaVersion,
                        payload: lifecyclePayload),
                    new BattleDiagnosticEvent(
                        RecordingSession.Scope,
                        10,
                        2,
                        101,
                        BattleDiagnosticEventKind.BuffAdded,
                        BattleDiagnosticEventChannel.Buff,
                        BattleDiagnosticEventOutcome.Succeeded,
                        targetActorId: 11),
                    new BattleDiagnosticEvent(
                        RecordingSession.Scope,
                        10,
                        3,
                        102,
                        BattleDiagnosticEventKind.Damage,
                        BattleDiagnosticEventChannel.DamageAndHeal,
                        BattleDiagnosticEventOutcome.Succeeded,
                        targetActorId: 11)
                }
            };
            var viewModel = new BattleDebugDiagnosticBuffsViewModel();

            viewModel.RefreshIfNeeded(session, 11);

            Assert.That(viewModel.TimelineEvents.Count, Is.EqualTo(1));
            Assert.That(viewModel.TimelineEvents[0].Sequence, Is.EqualTo(1));
            Assert.That(session.LastEventQuery.Filter.Channels, Is.EqualTo(BattleDiagnosticEventChannel.Buff));
            Assert.That(session.LastEventQuery.Filter.ActorId, Is.EqualTo(11));
            Assert.That(session.LastEventQuery.Filter.ActorRelation, Is.EqualTo(BattleDiagnosticActorRelation.Target));
            Assert.That(session.LastEventQuery.Page.StoreRevision, Is.EqualTo(6));
            Assert.That(session.LastEventQuery.NewestFirst, Is.True);
        }

        [Test]
        public void BuffTimeline_ScansNextPageForStructuredLifecycleEventsAtFixedRevision()
        {
            const long eventRevision = 9;
            var events = new List<BattleDiagnosticEvent>();
            for (var i = 0; i < 128; i++)
            {
                events.Add(new BattleDiagnosticEvent(
                    RecordingSession.Scope,
                    200 - i,
                    i + 1,
                    1000 + i,
                    BattleDiagnosticEventKind.BuffAdded,
                    BattleDiagnosticEventChannel.Buff,
                    BattleDiagnosticEventOutcome.Succeeded,
                    targetActorId: 11,
                    configId: 301));
            }

            var lifecycle = new BattleDiagnosticBuffLifecyclePayload(
                BattleDiagnosticBuffLifecycleStage.Removed,
                stackCount: 1,
                previousStackCount: 1,
                durationMilliseconds: 5000,
                remainingMilliseconds: 0,
                intervalRemainingMilliseconds: 0,
                maxStacks: 3,
                modifierBindingCount: 2,
                modifierSourceId: 77,
                removeReason: 8);
            var lifecyclePayload = BattleDiagnosticEventPayload.FromBuffLifecycle(in lifecycle);
            events.Add(new BattleDiagnosticEvent(
                RecordingSession.Scope,
                72,
                129,
                1129,
                BattleDiagnosticEventKind.BuffRemoved,
                BattleDiagnosticEventChannel.Buff,
                BattleDiagnosticEventOutcome.Succeeded,
                targetActorId: 11,
                configId: 301,
                payloadVersion: BattleDiagnosticBuffLifecyclePayload.CurrentSchemaVersion,
                payload: lifecyclePayload));
            var session = new RecordingSession
            {
                EventStoreRevision = eventRevision,
                Events = events,
                PageEventResults = true
            };
            var viewModel = new BattleDebugDiagnosticBuffsViewModel();

            viewModel.RefreshIfNeeded(session, 11);

            Assert.That(viewModel.TimelineEvents.Count, Is.EqualTo(1));
            Assert.That(viewModel.TimelineEvents[0].Sequence, Is.EqualTo(129));
            Assert.That(session.EventQueryCount, Is.EqualTo(2));
            Assert.That(session.LastEventQuery.Page.StoreRevision, Is.EqualTo(eventRevision));
            Assert.That(session.LastEventQuery.Page.Offset, Is.EqualTo(128));
            Assert.That(session.LastEventQuery.NewestFirst, Is.True);
            Assert.That(viewModel.EventQueryStatus.Phase, Is.EqualTo(BattleDiagnosticQueryPhase.Ready));
            Assert.That(viewModel.EventStatusMessage, Is.Empty);
        }

        [Test]
        public void TagCacheKey_IncludesTagRevisionActorAndFrame()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticTagsViewModel();

            viewModel.RefreshIfNeeded(session, 11);
            viewModel.RefreshIfNeeded(session, 11);
            Assert.That(session.TagQueryCount, Is.EqualTo(1));

            session.StateStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);
            Assert.That(session.TagQueryCount, Is.EqualTo(1));

            session.ActorTagStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);
            viewModel.RefreshIfNeeded(session, 12);
            viewModel.RefreshIfNeeded(session, 12, 5);

            Assert.That(session.TagQueryCount, Is.EqualTo(4));
            Assert.That(session.LastTagActorId, Is.EqualTo(12));
            Assert.That(session.LastTagFrame, Is.EqualTo(5));
        }

        [Test]
        public void EffectCacheKey_IncludesEffectRevisionActorAndFrame()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticEffectsViewModel();

            viewModel.RefreshIfNeeded(session, 11);
            viewModel.RefreshIfNeeded(session, 11);
            Assert.That(session.EffectQueryCount, Is.EqualTo(1));

            session.StateStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);
            Assert.That(session.EffectQueryCount, Is.EqualTo(1));

            session.ActorEffectStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);
            viewModel.RefreshIfNeeded(session, 12);
            viewModel.RefreshIfNeeded(session, 12, 5);

            Assert.That(session.EffectQueryCount, Is.EqualTo(4));
            Assert.That(session.LastEffectActorId, Is.EqualTo(12));
            Assert.That(session.LastEffectFrame, Is.EqualTo(5));
        }

        [Test]
        public void ActorDtoViewModels_PreserveQueryStatusAndClearItWhenInvalidated()
        {
            var session = new RecordingSession();
            var attributes = new BattleDebugDiagnosticAttributesViewModel();
            var buffs = new BattleDebugDiagnosticBuffsViewModel();
            var tags = new BattleDebugDiagnosticTagsViewModel();
            var effects = new BattleDebugDiagnosticEffectsViewModel();

            attributes.RefreshIfNeeded(session, 11);
            buffs.RefreshIfNeeded(session, 11);
            tags.RefreshIfNeeded(session, 11);
            effects.RefreshIfNeeded(session, 11);

            Assert.That(attributes.AttributeQueryStatus.Availability,
                Is.EqualTo(BattleDiagnosticDataAvailability.NotProduced));
            Assert.That(attributes.ModifierQueryStatus.Availability,
                Is.EqualTo(BattleDiagnosticDataAvailability.NotProduced));
            Assert.That(buffs.QueryStatus.Availability,
                Is.EqualTo(BattleDiagnosticDataAvailability.NotProduced));
            Assert.That(tags.QueryStatus.Availability,
                Is.EqualTo(BattleDiagnosticDataAvailability.NotProduced));
            Assert.That(effects.QueryStatus.Availability,
                Is.EqualTo(BattleDiagnosticDataAvailability.NotProduced));

            attributes.InvalidateCache();
            buffs.InvalidateCache();
            tags.InvalidateCache();
            effects.InvalidateCache();

            Assert.That(attributes.AttributeQueryStatus, Is.EqualTo(default(BattleDiagnosticQueryStatus)));
            Assert.That(attributes.ModifierQueryStatus, Is.EqualTo(default(BattleDiagnosticQueryStatus)));
            Assert.That(buffs.QueryStatus, Is.EqualTo(default(BattleDiagnosticQueryStatus)));
            Assert.That(tags.QueryStatus, Is.EqualTo(default(BattleDiagnosticQueryStatus)));
            Assert.That(effects.QueryStatus, Is.EqualTo(default(BattleDiagnosticQueryStatus)));
        }

        [Test]
        public void OverviewCacheKey_IncludesAllRevisionsActorAndFrame()
        {
            var session = new RecordingSession();
            var viewModel = new BattleDebugDiagnosticOverviewViewModel();

            viewModel.RefreshIfNeeded(session, 11);
            viewModel.RefreshIfNeeded(session, 11);
            Assert.That(session.ActorQueryCount, Is.EqualTo(1));
            Assert.That(session.TagQueryCount, Is.EqualTo(1));
            Assert.That(session.EffectQueryCount, Is.EqualTo(1));

            session.StateStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);
            session.ActorTagStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);
            session.ActorEffectStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);
            viewModel.RefreshIfNeeded(session, 12);
            viewModel.RefreshIfNeeded(session, 12, 5);

            Assert.That(session.ActorQueryCount, Is.EqualTo(6));
            Assert.That(session.TagQueryCount, Is.EqualTo(6));
            Assert.That(session.EffectQueryCount, Is.EqualTo(6));
            Assert.That(session.LastActorFrame, Is.EqualTo(5));
            Assert.That(session.LastTagActorId, Is.EqualTo(12));
            Assert.That(session.LastEffectActorId, Is.EqualTo(12));
        }

        [Test]
        public void Overview_ProjectsSelectedActorCountsAndTagClipboardText()
        {
            var session = new RecordingSession
            {
                Actors = new[]
                {
                    new BattleDiagnosticActorSummary(
                        RecordingSession.Scope, 7, 10, BattleDiagnosticActorKind.Minion,
                        100, 2, 0, 0, 0, 20, 20, true, "Other"),
                    new BattleDiagnosticActorSummary(
                        RecordingSession.Scope, 7, 11, BattleDiagnosticActorKind.Hero,
                        200, 1, 1, 2, 3, 80, 100, true, "Selected")
                },
                Tags = new[]
                {
                    new BattleDiagnosticActorTag(RecordingSession.Scope, 7, 11, 1001, "State.Stunned"),
                    new BattleDiagnosticActorTag(RecordingSession.Scope, 7, 11, 1002)
                },
                Effects = new[]
                {
                    new BattleDiagnosticActorEffect(
                        RecordingSession.Scope, 7, 11, 1,
                        BattleDiagnosticEffectDurationPolicy.Infinite, 1,
                        0, 0, false, 0, false, 0, 0, 0, false)
                }
            };
            var viewModel = new BattleDebugDiagnosticOverviewViewModel();

            viewModel.RefreshIfNeeded(session, 11, 7);

            Assert.That(viewModel.Actor.HasValue, Is.True);
            Assert.That(viewModel.Actor.Value.DisplayName, Is.EqualTo("Selected"));
            Assert.That(viewModel.TagCount, Is.EqualTo(2));
            Assert.That(viewModel.EffectCount, Is.EqualTo(1));
            Assert.That(viewModel.BuildTagList(), Is.EqualTo("State.Stunned\n1002"));
            Assert.That(viewModel.StatusMessage, Is.Empty);
        }

        [Test]
        public void Overview_ProjectsMostRecentActorEvent_AndRefreshesOnEventRevision()
        {
            var session = new RecordingSession
            {
                EventStoreRevision = 3,
                Events = new[]
                {
                    new BattleDiagnosticEvent(
                        RecordingSession.Scope, 4, 7, 7,
                        BattleDiagnosticEventKind.SkillRuntimeStarted,
                        BattleDiagnosticEventChannel.Skill,
                        BattleDiagnosticEventOutcome.Succeeded,
                        sourceActorId: 11,
                        rootContextId: 70,
                        contextId: 71,
                        summary: "Earlier"),
                    new BattleDiagnosticEvent(
                        RecordingSession.Scope, 5, 9, 9,
                        BattleDiagnosticEventKind.SkillRuntimeEnded,
                        BattleDiagnosticEventChannel.Skill,
                        BattleDiagnosticEventOutcome.Failed,
                        targetActorId: 11,
                        rootContextId: 90,
                        contextId: 91,
                        summary: "Latest")
                }
            };
            var viewModel = new BattleDebugDiagnosticOverviewViewModel();

            viewModel.RefreshIfNeeded(session, 11);

            Assert.That(viewModel.RecentEvent.HasValue, Is.True);
            Assert.That(viewModel.RecentEvent.Value.Sequence, Is.EqualTo(9));
            Assert.That(viewModel.RecentEvent.Value.Summary, Is.EqualTo("Latest"));
            Assert.That(session.EventQueryCount, Is.EqualTo(1));

            session.EventStoreRevision++;
            viewModel.RefreshIfNeeded(session, 11);

            Assert.That(session.EventQueryCount, Is.EqualTo(2));
        }

        [Test]
        public void TraceTimelineEventQuery_IsRootScopedBoundedAndCachedByEventRevision()
        {
            var session = new RecordingSession { EventStoreRevision = 12 };
            var timeline = new BattleDebugTraceTimelineEvents();
            timeline.Refresh(session, 100);
            timeline.Refresh(session, 100);
            session.TraceStoreRevision++;
            timeline.Refresh(session, 100);
            Assert.That(session.EventQueryCount, Is.EqualTo(1));
            Assert.That(session.LastEventQuery.Filter.RootContextId, Is.EqualTo(100));
            Assert.That(session.LastEventQuery.Page.Limit, Is.EqualTo(200));
            Assert.That(session.LastEventQuery.Page.StoreRevision, Is.EqualTo(12));
            Assert.That(session.LastEventQuery.NewestFirst, Is.False);
            timeline.Refresh(session, 101);
            Assert.That(session.LastEventQuery.Filter.RootContextId, Is.EqualTo(101));
            session.EventStoreRevision++;
            timeline.Refresh(session, 101);
            Assert.That(session.EventQueryCount, Is.EqualTo(3));
            Assert.That(session.LastEventQuery.Page.StoreRevision, Is.EqualTo(13));
        }

        [Test]
        public void TraceCacheKey_IncludesScopeRevisionAndRootButIgnoresOtherRevisions()
        {
            var session = new RecordingSession { TraceNodes = new[] { TraceNode(100, 100, 0, "Root") } };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();

            viewModel.RefreshIfNeeded(session, 100);
            viewModel.RefreshIfNeeded(session, 100);
            Assert.That(session.TraceQueryCount, Is.EqualTo(1));

            session.EventStoreRevision++;
            session.StateStoreRevision++;
            viewModel.RefreshIfNeeded(session, 100);
            Assert.That(session.TraceQueryCount, Is.EqualTo(1));

            session.TraceStoreRevision++;
            viewModel.RefreshIfNeeded(session, 100);
            viewModel.RefreshIfNeeded(session, 200);

            Assert.That(session.TraceQueryCount, Is.EqualTo(3));
            Assert.That(session.LastTraceRootContextId, Is.EqualTo(200));

            var otherSession = new RecordingSession(2) { TraceNodes = session.TraceNodes };
            viewModel.RefreshIfNeeded(otherSession, 200);
            Assert.That(otherSession.TraceQueryCount, Is.EqualTo(1));
        }

        [Test]
        public void Trace_ProjectsDepthOrphansAndSelectedParentPath()
        {
            var session = new RecordingSession
            {
                TraceNodes = new[]
                {
                    TraceNode(100, 100, 0, "Root"),
                    TraceNode(100, 110, 100, "Skill"),
                    TraceNode(100, 111, 110, "Effect"),
                    TraceNode(100, 120, 999, "Orphan")
                }
            };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();

            viewModel.RefreshIfNeeded(session, 100);

            Assert.That(viewModel.Rows.Count, Is.EqualTo(4));
            Assert.That(viewModel.Rows[0].Depth, Is.EqualTo(0));
            Assert.That(viewModel.Rows[1].Depth, Is.EqualTo(1));
            Assert.That(viewModel.Rows[2].Depth, Is.EqualTo(2));
            Assert.That(viewModel.Rows[3].Depth, Is.EqualTo(0));
            Assert.That(viewModel.Rows[3].IsOrphan, Is.True);
            Assert.That(viewModel.SelectedContextId, Is.EqualTo(100));

            Assert.That(viewModel.SelectContext(111), Is.True);
            Assert.That(viewModel.SelectedPath.Count, Is.EqualTo(3));
            Assert.That(viewModel.SelectedPath[0].ContextId, Is.EqualTo(100));
            Assert.That(viewModel.SelectedPath[1].ContextId, Is.EqualTo(110));
            Assert.That(viewModel.SelectedPath[2].ContextId, Is.EqualTo(111));
            Assert.That(viewModel.SelectContext(999), Is.False);
        }

        [Test]
        public void TraceRevision_WhenSelectedNodeDisappears_FallsBackToRoot()
        {
            var session = new RecordingSession
            {
                TraceNodes = new[]
                {
                    TraceNode(100, 100, 0, "Root"),
                    TraceNode(100, 110, 100, "Child")
                }
            };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();
            viewModel.RefreshIfNeeded(session, 100);
            viewModel.SelectContext(110);

            session.TraceStoreRevision++;
            session.TraceNodes = new[] { TraceNode(100, 100, 0, "Root") };
            viewModel.RefreshIfNeeded(session, 100);

            Assert.That(viewModel.SelectedContextId, Is.EqualTo(100));
            Assert.That(viewModel.SelectedPath.Count, Is.EqualTo(1));
            Assert.That(viewModel.SelectedPath[0].ContextId, Is.EqualTo(100));
        }

        [Test]
        public void TraceUnavailable_ClearsPreviousRowsSelectionAndPath()
        {
            var session = new RecordingSession { TraceNodes = new[] { TraceNode(100, 100, 0, "Root") } };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();
            viewModel.RefreshIfNeeded(session, 100);
            Assert.That(viewModel.Rows.Count, Is.EqualTo(1));

            session.TraceStoreRevision++;
            session.TraceNodes = null;
            session.TraceAvailability = BattleDiagnosticDataAvailability.Evicted;
            viewModel.RefreshIfNeeded(session, 100);

            Assert.That(viewModel.Rows, Is.Empty);
            Assert.That(viewModel.SelectedPath, Is.Empty);
            Assert.That(viewModel.SelectedContextId, Is.Zero);
            Assert.That(viewModel.QueryStatus.Availability,
                Is.EqualTo(BattleDiagnosticDataAvailability.Evicted));
            Assert.That(viewModel.StatusMessage, Is.Not.Empty);
        }

        [Test]
        public void TraceQueryStatus_IsPreservedAndClearedWithCacheInvalidation()
        {
            var session = new RecordingSession
            {
                TraceAvailability = BattleDiagnosticDataAvailability.Evicted
            };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();

            viewModel.RefreshIfNeeded(session, 100);
            Assert.That(viewModel.QueryStatus.Availability,
                Is.EqualTo(BattleDiagnosticDataAvailability.Evicted));

            viewModel.InvalidateCache();
            Assert.That(viewModel.QueryStatus, Is.EqualTo(default(BattleDiagnosticQueryStatus)));
            Assert.That(viewModel.StatusMessage, Is.Empty);
        }

        [Test]
        public void Trace_CyclicParents_DoNotRecurseForever()
        {
            var session = new RecordingSession
            {
                TraceNodes = new[]
                {
                    TraceNode(100, 100, 110, "A"),
                    TraceNode(100, 110, 100, "B")
                }
            };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();

            Assert.DoesNotThrow(() => viewModel.RefreshIfNeeded(session, 100));
            Assert.That(viewModel.Rows.Count, Is.EqualTo(2));
            Assert.That(viewModel.SelectContext(110), Is.True);
            Assert.That(viewModel.SelectedPath.Count, Is.EqualTo(2));
        }

        [Test]
        public void TraceSearch_IncludesMatchesAndAncestors_AndIgnoresCollapse()
        {
            var session = new RecordingSession
            {
                TraceNodes = new[]
                {
                    TraceNode(100, 100, 0, "Root"),
                    TraceNode(100, 110, 100, "Skill"),
                    TraceNode(100, 111, 110, "DamageEffect"),
                    TraceNode(100, 120, 100, "Unrelated")
                }
            };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();
            viewModel.RefreshIfNeeded(session, 100);
            viewModel.ToggleCollapsed(100);

            Assert.That(viewModel.VisibleRows.Count, Is.EqualTo(1));

            viewModel.SetSearchText("damage");

            Assert.That(viewModel.SearchMatchCount, Is.EqualTo(1));
            Assert.That(viewModel.VisibleRows.Count, Is.EqualTo(3));
            Assert.That(viewModel.VisibleRows[0].Node.ContextId, Is.EqualTo(100));
            Assert.That(viewModel.VisibleRows[1].Node.ContextId, Is.EqualTo(110));
            Assert.That(viewModel.VisibleRows[2].Node.ContextId, Is.EqualTo(111));
            Assert.That(viewModel.IsSearchMatch(111), Is.True);
            Assert.That(viewModel.IsSearchMatch(110), Is.False);

            viewModel.SetSearchText(string.Empty);
            Assert.That(viewModel.VisibleRows.Count, Is.EqualTo(1));
        }

        [Test]
        public void TraceSearchNavigation_SelectsDirectMatchesAndWraps()
        {
            var session = new RecordingSession
            {
                TraceNodes = new[]
                {
                    TraceNode(100, 100, 0, "Root"),
                    TraceNode(100, 110, 100, "DamageSkill"),
                    TraceNode(100, 111, 110, "DamageEffect"),
                    TraceNode(100, 120, 100, "Unrelated")
                }
            };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();
            viewModel.RefreshIfNeeded(session, 100);
            viewModel.SetSearchText("damage");

            Assert.That(viewModel.SelectSearchMatch(1), Is.True);
            Assert.That(viewModel.SelectedContextId, Is.EqualTo(110));
            Assert.That(viewModel.SelectSearchMatch(1), Is.True);
            Assert.That(viewModel.SelectedContextId, Is.EqualTo(111));
            Assert.That(viewModel.SelectSearchMatch(1), Is.True);
            Assert.That(viewModel.SelectedContextId, Is.EqualTo(110));
            Assert.That(viewModel.SelectSearchMatch(-1), Is.True);
            Assert.That(viewModel.SelectedContextId, Is.EqualTo(111));
            Assert.That(viewModel.GetVisibleRowIndex(111), Is.EqualTo(2));
        }

        [Test]
        public void TracePanelRegistryCleanup_ReleasesOnlyItsOwnSessionDataAndSelection()
        {
            var firstViewer = new BattleDebugPanelRegistry();
            var otherViewer = new BattleDebugPanelRegistry();
            var panel = firstViewer.GetAll().OfType<BattleDebugDiagnosticTracePanel>().Single();
            var otherPanel = otherViewer.GetAll().OfType<BattleDebugDiagnosticTracePanel>().Single();
            var field = typeof(BattleDebugDiagnosticTracePanel).GetField("_viewModel",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var viewModel = (BattleDebugDiagnosticTraceViewModel)field.GetValue(panel);
            var otherViewModel = (BattleDebugDiagnosticTraceViewModel)field.GetValue(otherPanel);
            var session = new RecordingSession
            {
                TraceNodes = new[] { TraceNode(100, 100, 0, "EffectExecution") }
            };
            viewModel.RefreshIfNeeded(session, 100);
            viewModel.PinSelection();
            otherViewModel.RefreshIfNeeded(session, 100);
            otherViewModel.PinSelection();
            firstViewer.ClearSessionState();
            Assert.That(viewModel.Rows, Is.Empty);
            Assert.That(viewModel.RootSummaries, Is.Empty);
            Assert.That(viewModel.RootContextId, Is.Zero);
            Assert.That(viewModel.SelectedContextId, Is.Zero);
            Assert.That(otherPanel, Is.Not.SameAs(panel));
            Assert.That(otherViewModel.Rows, Is.Not.Empty);

            firstViewer.Refresh();
            Assert.That(otherViewer.GetAll().OfType<BattleDebugDiagnosticTracePanel>().Single(), Is.SameAs(otherPanel));
            Assert.That(otherViewModel.Rows, Is.Not.Empty);
            otherViewer.ClearSessionState();
            Assert.That(viewModel.PinnedContextId, Is.Zero);
        }

        [Test]
        public void TraceSessionReplacement_WithSameScopeAndRevision_DoesNotReuseOldNodesOrDefinitions()
        {
            var first = new DefinitionLookupSession
            {
                TraceNodes = new[] { TraceNode(100, 100, 0, "EffectAction", configId: 41,
                    definitionKind: BattleDiagnosticDefinitionKind.Action) }
            };
            var second = new DefinitionLookupSession
            {
                TraceNodes = new[] { TraceNode(100, 100, 0, "EffectAction", configId: 42,
                    definitionKind: BattleDiagnosticDefinitionKind.Action) }
            };
            var firstReference = first.TraceNodes[0].Definition;
            var secondReference = second.TraceNodes[0].Definition;
            first.Definitions[firstReference] = Definition(in firstReference, "First Action");
            second.Definitions[secondReference] = Definition(in secondReference, "Second Action");
            var viewModel = new BattleDebugDiagnosticTraceViewModel();
            viewModel.RefreshIfNeeded(first, 100);
            viewModel.RefreshIfNeeded(second, 100);
            Assert.That(second.TraceQueryCount, Is.EqualTo(1));
            Assert.That(viewModel.Rows[0].Node.ConfigId, Is.EqualTo(42));
            Assert.That(viewModel.TryGetDefinition(firstReference, out _), Is.False);
            Assert.That(viewModel.GetDefinitionDisplayName(secondReference), Is.EqualTo("Second Action"));
        }

        [Test]
        public void TraceOriginDefinitions_SupportNameAndKindSearch_AndClearWithWindow()
        {
            var origin = BattleDiagnosticDefinitionReference.Create(BattleDiagnosticDefinitionKind.Area, 601);
            var session = new DefinitionLookupSession
            {
                TraceNodes = new[] { TraceNode(100, 100, 0, "EffectExecution",
                    originKind: (int)MobaExecutionKind.AreaStay, originConfigId: 601,
                    originDefinitionKind: BattleDiagnosticDefinitionKind.Area) }
            };
            session.Definitions[origin] = Definition(in origin, "Burning Field");
            var viewModel = new BattleDebugDiagnosticTraceViewModel();
            viewModel.RefreshIfNeeded(session, 100);
            viewModel.SetSearchText("Burning Field");
            Assert.That(viewModel.SearchMatchCount, Is.EqualTo(1));
            viewModel.SetSearchText("AreaStay");
            Assert.That(viewModel.SearchMatchCount, Is.EqualTo(1));
            viewModel.RefreshIfNeeded(session, 100);
            Assert.That(session.DefinitionQueryCount, Is.EqualTo(1));
            viewModel.Clear();
            Assert.That(viewModel.TryGetDefinition(origin, out _), Is.False);
            viewModel.RefreshIfNeeded(session, 100);
            Assert.That(session.DefinitionQueryCount, Is.EqualTo(2));
        }

        [Test]
        public void TraceDefinitions_UnavailableLookupsAreCachedUntilRevisionChanges()
        {
            var session = new DefinitionLookupSession
            {
                DefinitionsUnavailable = true,
                TraceNodes = new[] { TraceNode(100, 100, 0, "EffectAction", configId: -42,
                    definitionKind: BattleDiagnosticDefinitionKind.Action) }
            };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();
            viewModel.RefreshIfNeeded(session, 100);
            viewModel.RefreshIfNeeded(session, 100);
            Assert.That(session.DefinitionQueryCount, Is.EqualTo(1));
            session.DefinitionStoreRevision++;
            viewModel.RefreshIfNeeded(session, 100);
            Assert.That(session.DefinitionQueryCount, Is.EqualTo(2));
        }

        [Test]
        public void TraceDefinitions_ResolveLightweightReferences_CacheByRevision_AndSupportSearch()
        {
            var skillReference = new BattleDiagnosticDefinitionReference(
                BattleDiagnosticDefinitionKind.Skill,
                101);
            var triggerReference = new BattleDiagnosticDefinitionReference(
                BattleDiagnosticDefinitionKind.Trigger,
                701);
            var session = new DefinitionLookupSession
            {
                TraceNodes = new[]
                {
                    TraceNode(
                        100,
                        100,
                        0,
                        "SkillCast",
                        configId: 101,
                        skillId: 101,
                        definitionKind: BattleDiagnosticDefinitionKind.Skill),
                    TraceNode(
                        100,
                        110,
                        100,
                        "EffectExecution",
                        triggerId: 701,
                        configId: 501,
                        definitionKind: BattleDiagnosticDefinitionKind.Effect)
                }
            };
            session.Definitions[skillReference] = Definition(
                in skillReference,
                "Fire Strike",
                BattleDiagnosticDefinitionMetadataEntry.Integer("cooldownMs", 750));
            session.Definitions[triggerReference] = Definition(
                in triggerReference,
                "On Fire Strike");
            var viewModel = new BattleDebugDiagnosticTraceViewModel();

            viewModel.RefreshIfNeeded(session, 100);

            Assert.That(
                viewModel.GetDefinitionDisplayName(skillReference),
                Is.EqualTo("Fire Strike"));
            Assert.That(viewModel.TryGetDefinition(skillReference, out var skill), Is.True);
            Assert.That(skill.Metadata.Count, Is.EqualTo(1));
            Assert.That(session.DefinitionQueryCount, Is.EqualTo(3));

            viewModel.RefreshIfNeeded(session, 100);
            Assert.That(session.DefinitionQueryCount, Is.EqualTo(3));

            viewModel.SetSearchText("fire strike");
            Assert.That(viewModel.SearchMatchCount, Is.EqualTo(2));

            viewModel.SetSearchText("flame strike");
            Assert.That(viewModel.SearchMatchCount, Is.Zero);
            session.DefinitionStoreRevision++;
            session.Definitions[skillReference] = Definition(in skillReference, "Flame Strike");
            viewModel.RefreshIfNeeded(session, 100);

            Assert.That(
                viewModel.GetDefinitionDisplayName(skillReference),
                Is.EqualTo("Flame Strike"));
            Assert.That(viewModel.SearchMatchCount, Is.EqualTo(1));
            Assert.That(session.DefinitionQueryCount, Is.EqualTo(6));
            Assert.That(session.TraceQueryCount, Is.EqualTo(1));
        }

        [Test]
        public void TraceCollapseAll_PreservesSelectedPath_AndExpandAllRestoresRows()
        {
            var session = new RecordingSession
            {
                TraceNodes = new[]
                {
                    TraceNode(100, 100, 0, "Root"),
                    TraceNode(100, 110, 100, "Skill"),
                    TraceNode(100, 111, 110, "SelectedEffect"),
                    TraceNode(100, 120, 100, "OtherBranch"),
                    TraceNode(100, 121, 120, "OtherChild")
                }
            };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();
            viewModel.RefreshIfNeeded(session, 100);
            viewModel.SelectContext(111);

            viewModel.CollapseAllPreservingSelection();

            Assert.That(viewModel.VisibleRows.Count, Is.EqualTo(4));
            Assert.That(viewModel.GetVisibleRowIndex(111), Is.EqualTo(2));
            Assert.That(viewModel.IsCollapsed(100), Is.False);
            Assert.That(viewModel.IsCollapsed(110), Is.False);
            Assert.That(viewModel.IsCollapsed(120), Is.True);
            Assert.That(viewModel.CollapsedBranchCount, Is.EqualTo(1));

            viewModel.ExpandAll();
            Assert.That(viewModel.VisibleRows.Count, Is.EqualTo(5));
            Assert.That(viewModel.CollapsedBranchCount, Is.Zero);
        }

        [Test]
        public void TraceFocusSelectedFlow_KeepsAncestorsAndSelectedSubtreeAndBuildsSummary()
        {
            var session = new RecordingSession
            {
                TraceNodes = new[]
                {
                    TraceNode(100, 100, 0, "SkillCast", BattleDiagnosticTraceNodeState.Ended),
                    TraceNode(100, 110, 100, "SkillPhase", BattleDiagnosticTraceNodeState.Ended),
                    TraceNode(100, 111, 110, "EffectExecution", BattleDiagnosticTraceNodeState.Ended, 7, 9, 701),
                    TraceNode(100, 112, 111, "EffectAction", BattleDiagnosticTraceNodeState.Failed, 7, 9),
                    TraceNode(100, 120, 100, "Unrelated", BattleDiagnosticTraceNodeState.Active)
                }
            };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();
            viewModel.RefreshIfNeeded(session, 100);

            Assert.That(viewModel.Summary.NodeCount, Is.EqualTo(5));
            Assert.That(viewModel.Summary.EffectCount, Is.EqualTo(1));
            Assert.That(viewModel.Summary.ActionCount, Is.EqualTo(1));
            Assert.That(viewModel.Summary.IssueCount, Is.EqualTo(1));
            Assert.That(viewModel.Summary.ActiveCount, Is.EqualTo(1));

            viewModel.SelectContext(111);
            viewModel.SetFocusSelectedFlow(true);

            Assert.That(
                viewModel.VisibleRows.Select(row => row.Node.ContextId),
                Is.EqualTo(new long[] { 100, 110, 111, 112 }));
            Assert.That(viewModel.IsOnSelectedPath(100), Is.True);
            Assert.That(viewModel.IsOnSelectedPath(111), Is.True);
            Assert.That(viewModel.IsOnSelectedPath(112), Is.False);
            Assert.That(viewModel.GetChildCount(111), Is.EqualTo(1));

            viewModel.SetSearchText("701");
            Assert.That(viewModel.SearchMatchCount, Is.EqualTo(1));
            Assert.That(viewModel.VisibleRows.Select(row => row.Node.ContextId),
                Is.EqualTo(new long[] { 100, 110, 111 }));
            viewModel.SetSearchText(string.Empty);

            viewModel.SelectContext(100);
            Assert.That(viewModel.VisibleRows.Count, Is.EqualTo(5));
        }

        [Test]
        public void TracePin_ReturnsToPinnedNode_AndReportsEvictedNodeUnavailable()
        {
            var session = new RecordingSession
            {
                TraceNodes = new[]
                {
                    TraceNode(100, 100, 0, "Root"),
                    TraceNode(100, 110, 100, "Skill")
                }
            };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();
            viewModel.RefreshIfNeeded(session, 100);
            viewModel.SelectContext(110);
            viewModel.PinSelection();
            viewModel.SelectContext(100);

            Assert.That(viewModel.PinnedContextId, Is.EqualTo(110));
            Assert.That(viewModel.SelectPinned(), Is.True);
            Assert.That(viewModel.SelectedContextId, Is.EqualTo(110));

            session.TraceStoreRevision++;
            session.TraceNodes = new[] { TraceNode(100, 100, 0, "Root") };
            viewModel.RefreshIfNeeded(session, 100);

            Assert.That(viewModel.PinnedContextId, Is.EqualTo(110));
            Assert.That(viewModel.IsPinnedContextAvailable, Is.False);
            Assert.That(viewModel.SelectPinned(), Is.False);
        }

        [Test]
        public void TraceEvidenceLink_RequiresExactNodeInTheLoadedScopeAndRoot()
        {
            var scope = RecordingSession.Scope;
            var session = new RecordingSession
            {
                TraceNodes = new[] { TraceNode(100, 100, 0, "Root"), TraceNode(100, 110, 100, "EffectAction") }
            };
            var model = new BattleDebugDiagnosticTraceViewModel();
            model.RefreshIfNeeded(session, 100);

            Assert.That(model.TryGetLinkedNode(scope, 100, 110, out var node), Is.True);
            Assert.That(node.ContextId, Is.EqualTo(110));
            Assert.That(model.TryGetLinkedNode(scope, 100, 100, out _), Is.True);
            Assert.That(model.TryGetLinkedNode(scope, 100, 0, out _), Is.False);
            Assert.That(model.TryGetLinkedNode(scope, 100, 111, out _), Is.False);
            Assert.That(model.TryGetLinkedNode(scope, 200, 110, out _), Is.False);
            Assert.That(model.TryGetLinkedNode(default, 100, 110, out _), Is.False);
            Assert.That(model.SelectedContextId, Is.EqualTo(100));
        }

        [Test]
        public void TraceEvidenceLink_RevealsHiddenSelectionWithoutResettingUnrelatedBranches()
        {
            var session = new RecordingSession
            {
                TraceNodes = new[]
                {
                    TraceNode(100, 100, 0, "Root"), TraceNode(100, 110, 100, "LinkedBranch"),
                    TraceNode(100, 111, 110, "EffectAction"), TraceNode(100, 120, 100, "OtherBranch"),
                    TraceNode(100, 121, 120, "OtherChild")
                }
            };
            var model = new BattleDebugDiagnosticTraceViewModel();
            model.RefreshIfNeeded(session, 100);
            model.ToggleCollapsed(110);
            model.ToggleCollapsed(120);
            model.SetViewMode(BattleDebugTraceViewMode.Issues);
            model.SetSearchText("no match");
            Assert.That(model.SelectContext(111), Is.True);
            Assert.That(model.GetVisibleRowIndex(111), Is.EqualTo(-1));
            model.RevealSelection();
            Assert.That(model.GetVisibleRowIndex(111), Is.GreaterThanOrEqualTo(0));
            Assert.That(model.SearchText, Is.Empty);
            Assert.That(model.ViewMode, Is.EqualTo(BattleDebugTraceViewMode.Flow));
            Assert.That(model.IsCollapsed(120), Is.True);
        }

        [Test]
        public void TraceViewModes_PreserveAncestorsAndUpdateVisibleSummary()
        {
            var session = new RecordingSession
            {
                TraceNodes = new[]
                {
                    TraceNode(100, 100, 0, "Root", BattleDiagnosticTraceNodeState.Ended),
                    TraceNode(100, 110, 100, "SkillPhase", BattleDiagnosticTraceNodeState.Ended),
                    TraceNode(100, 111, 110, "EffectExecution", BattleDiagnosticTraceNodeState.Ended),
                    TraceNode(100, 112, 111, "EffectAction", BattleDiagnosticTraceNodeState.Failed),
                    TraceNode(100, 120, 100, "Tick", BattleDiagnosticTraceNodeState.Active),
                    TraceNode(100, 130, 100, "Unrelated", BattleDiagnosticTraceNodeState.Ended)
                }
            };
            var viewModel = new BattleDebugDiagnosticTraceViewModel();
            viewModel.RefreshIfNeeded(session, 100);

            viewModel.SetViewMode(BattleDebugTraceViewMode.Issues);
            Assert.That(
                viewModel.VisibleRows.Select(row => row.Node.ContextId),
                Is.EqualTo(new long[] { 100, 110, 111, 112 }));
            Assert.That(viewModel.VisibleSummary.NodeCount, Is.EqualTo(4));
            Assert.That(viewModel.VisibleSummary.IssueCount, Is.EqualTo(1));

            viewModel.SetViewMode(BattleDebugTraceViewMode.Active);
            Assert.That(
                viewModel.VisibleRows.Select(row => row.Node.ContextId),
                Is.EqualTo(new long[] { 100, 120 }));
            Assert.That(viewModel.VisibleSummary.ActiveCount, Is.EqualTo(1));

            viewModel.SetViewMode(BattleDebugTraceViewMode.Effects);
            Assert.That(
                viewModel.VisibleRows.Select(row => row.Node.ContextId),
                Is.EqualTo(new long[] { 100, 110, 111, 112 }));
            Assert.That(viewModel.VisibleSummary.EffectCount, Is.EqualTo(1));
            Assert.That(viewModel.VisibleSummary.ActionCount, Is.EqualTo(1));
        }

        [Test]
        public void SelectionInspector_ActorUsesSelectionFrameAndRevisionAwareCache()
        {
            var actor = new BattleDiagnosticActorSummary(
                RecordingSession.Scope,
                27,
                42,
                BattleDiagnosticActorKind.Hero,
                1001,
                1,
                1f,
                2f,
                3f,
                90f,
                100f,
                true,
                "Hero");
            var session = new RecordingSession
            {
                StateStoreRevision = 5,
                Actors = new[] { actor }
            };
            var selection = new BattleDiagnosticSelection(
                session.SessionInfo.Scope,
                BattleDiagnosticSelectionKind.Actor,
                42,
                27);
            var viewModel = new BattleDebugSelectionInspectorViewModel();

            viewModel.RefreshIfNeeded(session, in selection);
            viewModel.RefreshIfNeeded(session, in selection);

            Assert.That(session.ActorQueryCount, Is.EqualTo(1));
            Assert.That(session.LastActorFrame, Is.EqualTo(27));
            Assert.That(viewModel.Actor, Is.EqualTo(actor));

            session.StateStoreRevision++;
            viewModel.RefreshIfNeeded(session, in selection);

            Assert.That(session.ActorQueryCount, Is.EqualTo(2));
        }

        [Test]
        public void SelectionInspector_EventUsesExactFrameAndFixedRevision()
        {
            var diagnosticEvent = new BattleDiagnosticEvent(
                RecordingSession.Scope,
                18,
                99,
                99,
                BattleDiagnosticEventKind.Damage,
                BattleDiagnosticEventChannel.DamageAndHeal,
                BattleDiagnosticEventOutcome.Succeeded,
                summary: "hit");
            var session = new RecordingSession
            {
                EventStoreRevision = 7,
                Events = new[] { diagnosticEvent }
            };
            var selection = new BattleDiagnosticSelection(
                session.SessionInfo.Scope,
                BattleDiagnosticSelectionKind.Event,
                99,
                18);
            var viewModel = new BattleDebugSelectionInspectorViewModel();

            viewModel.RefreshIfNeeded(session, in selection);

            Assert.That(viewModel.Event, Is.EqualTo(diagnosticEvent));
            Assert.That(session.LastEventQuery.Filter.Frames.FirstFrame, Is.EqualTo(18));
            Assert.That(session.LastEventQuery.Filter.Frames.LastFrame, Is.EqualTo(18));
            Assert.That(session.LastEventQuery.Page.StoreRevision, Is.EqualTo(7));
            Assert.That(session.LastEventQuery.NewestFirst, Is.True);
        }

        [Test]
        public void SelectionInspector_EventCanBeRestoredFromSecondPage()
        {
            var events = new List<BattleDiagnosticEvent>();
            for (var i = 0; i <= BattleDiagnosticPageRequest.MaximumPageSize; i++)
            {
                events.Add(new BattleDiagnosticEvent(
                    RecordingSession.Scope,
                    12,
                    i + 1,
                    i + 1,
                    BattleDiagnosticEventKind.Damage,
                    BattleDiagnosticEventChannel.DamageAndHeal,
                    BattleDiagnosticEventOutcome.Succeeded));
            }

            var session = new RecordingSession
            {
                EventStoreRevision = 8,
                Events = events,
                PageEventResults = true
            };
            var selection = new BattleDiagnosticSelection(
                session.SessionInfo.Scope,
                BattleDiagnosticSelectionKind.Event,
                BattleDiagnosticPageRequest.MaximumPageSize + 1,
                12);
            var viewModel = new BattleDebugSelectionInspectorViewModel();

            viewModel.RefreshIfNeeded(session, in selection);

            Assert.That(viewModel.Event.HasValue, Is.True);
            Assert.That(viewModel.Event.Value.Sequence, Is.EqualTo(BattleDiagnosticPageRequest.MaximumPageSize + 1));
            Assert.That(viewModel.EventPagesScanned, Is.EqualTo(2));
            Assert.That(session.EventQueryCount, Is.EqualTo(2));
        }

        [Test]
        public void SelectionInspector_EventLookupStopsAtBoundedScanWindow()
        {
            var count = BattleDebugSelectionInspectorViewModel.MaximumEventPages *
                        BattleDiagnosticPageRequest.MaximumPageSize + 1;
            var events = new List<BattleDiagnosticEvent>(count);
            for (var i = 0; i < count; i++)
            {
                events.Add(new BattleDiagnosticEvent(
                    RecordingSession.Scope,
                    12,
                    i + 1,
                    i + 1,
                    BattleDiagnosticEventKind.Damage,
                    BattleDiagnosticEventChannel.DamageAndHeal,
                    BattleDiagnosticEventOutcome.Succeeded));
            }

            var session = new RecordingSession
            {
                EventStoreRevision = 9,
                Events = events,
                PageEventResults = true
            };
            var selection = new BattleDiagnosticSelection(
                session.SessionInfo.Scope,
                BattleDiagnosticSelectionKind.Event,
                count,
                12);
            var viewModel = new BattleDebugSelectionInspectorViewModel();

            viewModel.RefreshIfNeeded(session, in selection);

            Assert.That(viewModel.Event.HasValue, Is.False);
            Assert.That(viewModel.EventPagesScanned, Is.EqualTo(BattleDebugSelectionInspectorViewModel.MaximumEventPages));
            Assert.That(session.EventQueryCount, Is.EqualTo(BattleDebugSelectionInspectorViewModel.MaximumEventPages));
            Assert.That(viewModel.QueryStatus.Phase, Is.EqualTo(BattleDiagnosticQueryPhase.Partial));
            Assert.That(viewModel.QueryStatus.Availability, Is.EqualTo(BattleDiagnosticDataAvailability.Truncated));
        }

        [Test]
        public void SelectionInspector_EventEvictionRemainsVisible()
        {
            var session = new RecordingSession
            {
                EventStoreRevision = 11,
                EvictedEventRevision = 11
            };
            var selection = new BattleDiagnosticSelection(
                session.SessionInfo.Scope,
                BattleDiagnosticSelectionKind.Event,
                77,
                20);
            var viewModel = new BattleDebugSelectionInspectorViewModel();

            viewModel.RefreshIfNeeded(session, in selection);

            Assert.That(viewModel.Event.HasValue, Is.False);
            Assert.That(viewModel.QueryStatus.Availability, Is.EqualTo(BattleDiagnosticDataAvailability.Evicted));
            Assert.That(viewModel.StatusMessage, Is.Not.Empty);
        }

        [Test]
        public void SelectionInspector_TraceUsesRelatedRootAndMatchesContext()
        {
            var root = TraceNode(100, 100, 0, "Skill");
            var child = TraceNode(100, 110, 100, "Effect");
            var session = new RecordingSession
            {
                TraceStoreRevision = 4,
                TraceNodes = new[] { root, child }
            };
            var selection = new BattleDiagnosticSelection(
                session.SessionInfo.Scope,
                BattleDiagnosticSelectionKind.TraceNode,
                110,
                1,
                100);
            var viewModel = new BattleDebugSelectionInspectorViewModel();

            viewModel.RefreshIfNeeded(session, in selection);

            Assert.That(session.LastTraceRootContextId, Is.EqualTo(100));
            Assert.That(viewModel.TraceNode, Is.EqualTo(child));
        }

        [Test]
        public void SelectionInspector_ConfigSelectionPreservesExactFlowPhase()
        {
            var session = new RecordingSession();
            var sourceSelection = new BattleDiagnosticSelection(
                session.SessionInfo.Scope,
                BattleDiagnosticSelectionKind.TraceNode,
                110,
                1,
                100);
            var reference = new BattleDebugConfigReference(
                BattleDebugConfigKind.SkillFlow,
                7001,
                "cast.release");
            var viewModel = new BattleDebugSelectionInspectorViewModel();

            viewModel.SelectConfig(in reference, in sourceSelection);

            Assert.That(viewModel.HasConfigSelection, Is.True);
            Assert.That(viewModel.ConfigReference, Is.EqualTo(reference));
            Assert.That(viewModel.ConfigReference.PhaseId, Is.EqualTo("cast.release"));
        }

        [Test]
        public void SelectionInspector_ConfigSelectionResolvesAuthoritativeSource()
        {
            var session = new RecordingSession();
            var sourceSelection = new BattleDiagnosticSelection(
                session.SessionInfo.Scope,
                BattleDiagnosticSelectionKind.Event,
                12,
                1);
            var reference = new BattleDebugConfigReference(BattleDebugConfigKind.Skill, 1);
            var viewModel = new BattleDebugSelectionInspectorViewModel();
            viewModel.SelectConfig(in reference, in sourceSelection);

            var active = viewModel.RefreshConfigIfActive(in sourceSelection);

            Assert.That(active, Is.True);
            Assert.That(viewModel.ConfigLocation.HasValue, Is.True, viewModel.ConfigStatusMessage);
            Assert.That(viewModel.ConfigLocation.Value.AssetPath, Does.EndWith("/Resources/moba/skills.json"));
            Assert.That(viewModel.ConfigLocation.Value.LineNumber, Is.GreaterThan(0));
        }

        [Test]
        public void SelectionInspector_ConfigSelectionClearsWhenWorkspaceSelectionChanges()
        {
            var session = new RecordingSession();
            var sourceSelection = new BattleDiagnosticSelection(
                session.SessionInfo.Scope,
                BattleDiagnosticSelectionKind.Event,
                12,
                1);
            var nextSelection = new BattleDiagnosticSelection(
                session.SessionInfo.Scope,
                BattleDiagnosticSelectionKind.Actor,
                27,
                1);
            var reference = new BattleDebugConfigReference(BattleDebugConfigKind.Skill, 1);
            var viewModel = new BattleDebugSelectionInspectorViewModel();
            viewModel.SelectConfig(in reference, in sourceSelection);

            var active = viewModel.RefreshConfigIfActive(in nextSelection);

            Assert.That(active, Is.False);
            Assert.That(viewModel.HasConfigSelection, Is.False);
            Assert.That(viewModel.ConfigLocation.HasValue, Is.False);
        }

        [Test]
        public void EmptyStateProjector_MissingRequiredSelection_TakesPriority()
        {
            var projection = BattleDebugEmptyStateProjector.Project(
                BattleDiagnosticQueryStatus.Ready(1, 1, 0, false),
                requiresSelection: true,
                hasSelection: false,
                subject: "事件");

            Assert.That(projection.Reason, Is.EqualTo(BattleDebugEmptyStateReason.SelectionRequired));
            Assert.That(projection.Severity, Is.EqualTo(BattleDebugEmptyStateSeverity.Info));
        }

        [Test]
        public void EmptyStateProjector_UsesConfiguredSelectionSubject()
        {
            var projection = BattleDebugEmptyStateProjector.Project(
                default,
                requiresSelection: true,
                hasSelection: false,
                subject: "Trace 树",
                selectionSubject: "Root Context");

            Assert.That(projection.Reason, Is.EqualTo(BattleDebugEmptyStateReason.SelectionRequired));
            Assert.That(projection.Title, Does.Contain("Root Context"));
            Assert.That(projection.Message, Does.Contain("Root Context"));
            Assert.That(projection.Message, Does.Not.Contain("Actor"));
        }

        [TestCase(true, (int)BattleDebugEmptyStateReason.FilteredEmpty)]
        [TestCase(false, (int)BattleDebugEmptyStateReason.Empty)]
        public void EmptyStateProjector_EmptyResult_DistinguishesActiveFilters(
            bool hasActiveFilter,
            int expectedReason)
        {
            var projection = BattleDebugEmptyStateProjector.Project(
                BattleDiagnosticQueryStatus.Ready(1, 1, 0, false),
                hasActiveFilter: hasActiveFilter,
                subject: "事件");

            Assert.That(projection.Reason, Is.EqualTo((BattleDebugEmptyStateReason)expectedReason));
            Assert.That(projection.HasValue, Is.True);
        }

        [TestCase(BattleDiagnosticDataAvailability.NotProduced, (int)BattleDebugEmptyStateReason.NotProduced, (int)BattleDebugEmptyStateSeverity.Info)]
        [TestCase(BattleDiagnosticDataAvailability.NotCaptured, (int)BattleDebugEmptyStateReason.NotCaptured, (int)BattleDebugEmptyStateSeverity.Warning)]
        [TestCase(BattleDiagnosticDataAvailability.Evicted, (int)BattleDebugEmptyStateReason.Evicted, (int)BattleDebugEmptyStateSeverity.Warning)]
        [TestCase(BattleDiagnosticDataAvailability.Unsupported, (int)BattleDebugEmptyStateReason.Unsupported, (int)BattleDebugEmptyStateSeverity.Info)]
        [TestCase(BattleDiagnosticDataAvailability.Disconnected, (int)BattleDebugEmptyStateReason.Disconnected, (int)BattleDebugEmptyStateSeverity.Warning)]
        public void EmptyStateProjector_UnavailableResult_MapsReasonAndSeverity(
            BattleDiagnosticDataAvailability availability,
            int expectedReason,
            int expectedSeverity)
        {
            var status = BattleDiagnosticQueryStatus.Unavailable(1, 2, availability, "detail");
            var projection = BattleDebugEmptyStateProjector.Project(status, subject: "状态");

            Assert.That(projection.Reason, Is.EqualTo((BattleDebugEmptyStateReason)expectedReason));
            Assert.That(projection.Severity, Is.EqualTo((BattleDebugEmptyStateSeverity)expectedSeverity));
            Assert.That(projection.Message, Does.Contain("detail"));
        }

        [Test]
        public void EmptyStateProjector_FailedResult_IncludesErrorCode()
        {
            var status = BattleDiagnosticQueryStatus.Failed(1, 2, "Query.Failed", "boom");
            var projection = BattleDebugEmptyStateProjector.Project(status, subject: "事件");

            Assert.That(projection.Reason, Is.EqualTo(BattleDebugEmptyStateReason.Error));
            Assert.That(projection.Severity, Is.EqualTo(BattleDebugEmptyStateSeverity.Error));
            Assert.That(projection.Message, Does.Contain("Query.Failed"));
            Assert.That(projection.Message, Does.Contain("boom"));
        }

        [Test]
        public void EmptyStateProjector_PartialResult_RemainsDisplayable()
        {
            var status = BattleDiagnosticQueryStatus.Partial(
                1,
                2,
                3,
                BattleDiagnosticDataAvailability.Truncated,
                "partial");
            var projection = BattleDebugEmptyStateProjector.Project(status, subject: "事件");

            Assert.That(projection.HasValue, Is.False);
        }

        [Test]
        public void RuntimeObjects_OldSessionAdapter_IsReportedAsUnsupported()
        {
            var viewModel = new BattleDebugRuntimeObjectsViewModel();

            var items = viewModel.RefreshIfNeeded(new RecordingSession());

            Assert.That(items, Is.Empty);
            Assert.That(viewModel.QueryStatus.Phase, Is.EqualTo(BattleDiagnosticQueryPhase.Unavailable));
            Assert.That(
                viewModel.QueryStatus.Availability,
                Is.EqualTo(BattleDiagnosticDataAvailability.Unsupported));
            Assert.That(viewModel.StatusMessage, Is.Not.Empty);
        }

        [Test]
        public void RuntimeObjects_RefreshCachesSummaryAndPageByRevisionAndFilter()
        {
            var session = new RuntimeObjectCatalogSession
            {
                RuntimeObjectStoreRevision = 7,
                RuntimeObjects = new[]
                {
                    RuntimeObject(1),
                    RuntimeObject(
                        2,
                        BattleDiagnosticRuntimeObjectDiscoveryKind.LifecycleEndedOnly,
                        BattleDiagnosticRuntimeObjectState.Ended)
                }
            };
            var viewModel = new BattleDebugRuntimeObjectsViewModel();

            viewModel.RefreshIfNeeded(session);
            viewModel.RefreshIfNeeded(session);

            Assert.That(session.ObjectQueryCount, Is.EqualTo(1));
            Assert.That(session.SummaryQueryCount, Is.EqualTo(1));
            Assert.That(viewModel.Items.Count, Is.EqualTo(2));
            Assert.That(viewModel.Summary.HasValue, Is.True);
            Assert.That(viewModel.Summary.Value.UnreliableCount, Is.EqualTo(1));

            viewModel.Completeness = BattleDiagnosticDataCompleteness.Unreliable;
            viewModel.RefreshIfNeeded(session);
            Assert.That(session.ObjectQueryCount, Is.EqualTo(2));
            Assert.That(
                session.LastObjectQuery.Filter.Completeness,
                Is.EqualTo(BattleDiagnosticDataCompleteness.Unreliable));
            Assert.That(viewModel.Items.Count, Is.EqualTo(1));

            session.RuntimeObjectStoreRevision++;
            viewModel.RefreshIfNeeded(session);
            Assert.That(session.ObjectQueryCount, Is.EqualTo(3));
            Assert.That(session.SummaryQueryCount, Is.EqualTo(3));
        }

        [Test]
        public void RuntimeObjects_LoadMoreUsesFixedRevisionAndRefreshesWhenRevisionChanges()
        {
            var objects = new List<BattleDiagnosticRuntimeObject>();
            for (var i = 1; i <= BattleDebugRuntimeObjectsViewModel.PageSize * 2 + 1; i++)
                objects.Add(RuntimeObject(i));
            var session = new RuntimeObjectCatalogSession
            {
                RuntimeObjectStoreRevision = 9,
                RuntimeObjects = objects
            };
            var viewModel = new BattleDebugRuntimeObjectsViewModel();

            viewModel.RefreshIfNeeded(session);
            Assert.That(viewModel.HasMore, Is.True);
            Assert.That(viewModel.LoadMore(session), Is.True);
            Assert.That(
                viewModel.Items.Count,
                Is.EqualTo(BattleDebugRuntimeObjectsViewModel.PageSize * 2));
            Assert.That(viewModel.HasMore, Is.True);
            Assert.That(session.LastObjectQuery.Page.StoreRevision, Is.EqualTo(9));
            Assert.That(
                session.LastObjectQuery.Page.Offset,
                Is.EqualTo(BattleDebugRuntimeObjectsViewModel.PageSize));

            session.RuntimeObjectStoreRevision = 10;
            session.RuntimeObjects = new[] { RuntimeObject(999) };
            Assert.That(viewModel.LoadMore(session), Is.False);
            Assert.That(viewModel.Items.Count, Is.EqualTo(1));
            Assert.That(viewModel.Items[0].RuntimeId, Is.EqualTo(999));
        }

        [Test]
        public void RuntimeObjects_SelectionNavigationMovesWithinLoadedWorkset()
        {
            var session = new RuntimeObjectCatalogSession
            {
                RuntimeObjectStoreRevision = 11,
                RuntimeObjects = new[]
                {
                    RuntimeObject(1),
                    RuntimeObject(2),
                    RuntimeObject(3)
                }
            };
            var viewModel = new BattleDebugRuntimeObjectsViewModel();
            viewModel.RefreshIfNeeded(session);

            Assert.That(viewModel.SelectAdjacent(1), Is.True);
            Assert.That(viewModel.SelectedIndex, Is.EqualTo(0));
            Assert.That(viewModel.SelectAdjacent(1), Is.True);
            Assert.That(viewModel.Selected.Value.RuntimeId, Is.EqualTo(2));
            Assert.That(viewModel.SelectAdjacent(-1), Is.True);
            Assert.That(viewModel.SelectedIndex, Is.EqualTo(0));
            Assert.That(viewModel.SelectAdjacent(-1), Is.False);
            Assert.That(viewModel.SelectedIndex, Is.EqualTo(0));
        }

        [Test]
        public void RuntimeObjects_RelatedEventFindsNewestSubjectMatch()
        {
            var runtimeObject = RuntimeObject(42, kind: BattleDiagnosticRuntimeObjectKind.Projectile);
            var session = new RuntimeObjectCatalogSession
            {
                EventStoreRevision = 12,
                Events = new[]
                {
                    RuntimeObjectEvent(20, 2, runtimeObject, subjectGeneration: runtimeObject.Generation),
                    RuntimeObjectEvent(30, 3, runtimeObject, subjectGeneration: runtimeObject.Generation),
                    RuntimeObjectEvent(10, 1, RuntimeObject(99), subjectGeneration: 99)
                },
                PageEventResults = true
            };
            var viewModel = new BattleDebugRuntimeObjectsViewModel();

            var found = viewModel.TryFindRelatedEvent(session, in runtimeObject, out var result);

            Assert.That(found, Is.True);
            Assert.That(result.Frame, Is.EqualTo(30));
            Assert.That(session.LastEventQuery.Page.StoreRevision, Is.EqualTo(12));
            Assert.That(session.LastEventQuery.NewestFirst, Is.True);
        }

        [Test]
        public void RuntimeObjects_RelatedEventMatchesActorSourceAndTargetReferences()
        {
            var runtimeObject = RuntimeObject(42, kind: BattleDiagnosticRuntimeObjectKind.Actor);
            var session = new RuntimeObjectCatalogSession
            {
                EventStoreRevision = 12,
                Events = new[]
                {
                    new BattleDiagnosticEvent(
                        RecordingSession.Scope,
                        20,
                        2,
                        2,
                        BattleDiagnosticEventKind.Damage,
                        BattleDiagnosticEventChannel.DamageAndHeal,
                        BattleDiagnosticEventOutcome.Succeeded,
                        sourceActorId: runtimeObject.RuntimeId,
                        sourceActorGeneration: runtimeObject.Generation),
                    new BattleDiagnosticEvent(
                        RecordingSession.Scope,
                        30,
                        3,
                        3,
                        BattleDiagnosticEventKind.Damage,
                        BattleDiagnosticEventChannel.DamageAndHeal,
                        BattleDiagnosticEventOutcome.Succeeded,
                        targetActorId: runtimeObject.RuntimeId,
                        targetActorGeneration: runtimeObject.Generation)
                },
                PageEventResults = true
            };
            var viewModel = new BattleDebugRuntimeObjectsViewModel();

            var found = viewModel.TryFindRelatedEvent(session, in runtimeObject, out var result);

            Assert.That(found, Is.True);
            Assert.That(result.Frame, Is.EqualTo(30));
        }

        [Test]
        public void RuntimeObjects_RelatedEventRequiresExactGenerationUnlessReferenceIsLegacy()
        {
            var runtimeObject = RuntimeObject(42, kind: BattleDiagnosticRuntimeObjectKind.Projectile);
            var wrongGeneration = RuntimeObjectEvent(
                30,
                3,
                runtimeObject,
                subjectGeneration: runtimeObject.Generation + 1);
            var legacy = RuntimeObjectEvent(20, 2, runtimeObject, subjectGeneration: 0);
            var session = new RuntimeObjectCatalogSession
            {
                EventStoreRevision = 13,
                Events = new[] { wrongGeneration, legacy },
                PageEventResults = true
            };
            var viewModel = new BattleDebugRuntimeObjectsViewModel();

            var found = viewModel.TryFindRelatedEvent(session, in runtimeObject, out var result);

            Assert.That(found, Is.True);
            Assert.That(result.Frame, Is.EqualTo(20));
        }

        [Test]
        public void RuntimeObjects_RelatedEventScanIsBoundedToFiveThousandEvents()
        {
            var events = new List<BattleDiagnosticEvent>();
            for (var i = 1; i <= 5500; i++)
            {
                events.Add(RuntimeObjectEvent(
                    i,
                    i,
                    RuntimeObject(i + 10000),
                    subjectGeneration: i + 10000));
            }
            var session = new RuntimeObjectCatalogSession
            {
                EventStoreRevision = 14,
                Events = events,
                PageEventResults = true
            };
            var viewModel = new BattleDebugRuntimeObjectsViewModel();
            var runtimeObject = RuntimeObject(42, kind: BattleDiagnosticRuntimeObjectKind.Projectile);

            var found = viewModel.TryFindRelatedEvent(session, in runtimeObject, out _);

            Assert.That(found, Is.False);
            Assert.That(
                session.EventQueryCount,
                Is.EqualTo(BattleDebugRuntimeObjectsViewModel.RelatedEventScanPageLimit));
            StringAssert.Contains("5000", viewModel.RelatedEventStatusMessage);
        }

        private static BattleDiagnosticRuntimeObject RuntimeObject(
            long runtimeId,
            BattleDiagnosticRuntimeObjectDiscoveryKind discoveryKind =
                BattleDiagnosticRuntimeObjectDiscoveryKind.LifecycleCreated,
            BattleDiagnosticRuntimeObjectState state = BattleDiagnosticRuntimeObjectState.Active,
            BattleDiagnosticRuntimeObjectKind kind = BattleDiagnosticRuntimeObjectKind.Projectile)
        {
            return new BattleDiagnosticRuntimeObject(
                kind,
                runtimeId,
                generation: checked((int)runtimeId),
                BattleDiagnosticDefinitionKind.Projectile,
                definitionId: checked(100 + (int)runtimeId),
                relatedActorId: 1,
                ownerActorId: 2,
                sourceActorId: 3,
                targetActorId: 4,
                createdFrame: 1,
                destroyedFrame: state == BattleDiagnosticRuntimeObjectState.Ended ? 10 : -1,
                rootContextId: 1000 + runtimeId,
                contextId: 2000 + runtimeId,
                state,
                endReason: 0,
                displayName: "object-" + runtimeId,
                discoveryKind);
        }

        private static BattleDiagnosticEvent RuntimeObjectEvent(
            int frame,
            long sequence,
            in BattleDiagnosticRuntimeObject runtimeObject,
            int subjectGeneration)
        {
            return new BattleDiagnosticEvent(
                RecordingSession.Scope,
                frame,
                sequence,
                sequence,
                BattleDiagnosticEventKind.ProjectileHit,
                BattleDiagnosticEventChannel.TemporaryEntity,
                BattleDiagnosticEventOutcome.Succeeded,
                subjectObjectKind: runtimeObject.Kind,
                subjectRuntimeId: runtimeObject.RuntimeId,
                subjectGeneration: subjectGeneration);
        }

        private static BattleDiagnosticEvent TriggerEvent(
            int frame,
            long sequence,
            int configId,
            in BattleDiagnosticTriggerAnalysisPayload payload)
        {
            return new BattleDiagnosticEvent(
                RecordingSession.Scope,
                frame,
                sequence,
                sequence,
                BattleDiagnosticEventKind.TriggerAnalysis,
                BattleDiagnosticEventChannel.Effect,
                BattleDiagnosticEventOutcome.Failed,
                configId: configId,
                payloadVersion: BattleDiagnosticTriggerAnalysisPayload.CurrentSchemaVersion,
                summary: payload.Reason,
                payload: BattleDiagnosticEventPayload.FromTriggerAnalysis(in payload));
        }

        private static BattleDebugSkillCastFlow FindSkillCastFlow(
            IReadOnlyList<BattleDebugSkillCastFlow> flows,
            long commandId)
        {
            for (var i = 0; i < flows.Count; i++)
            {
                if (flows[i].CommandId == commandId) return flows[i];
            }

            Assert.Fail($"Expected skill cast flow for command {commandId}.");
            return default;
        }

        private static bool TryFindDeviation(
            IReadOnlyList<BattleDebugSkillCastDeviation> deviations,
            string castKey,
            BattleDebugSkillCastPhase phase,
            out BattleDebugSkillCastDeviation result)
        {
            for (var i = 0; i < deviations.Count; i++)
            {
                if (deviations[i].CastKey == castKey && deviations[i].Phase == phase)
                {
                    result = deviations[i];
                    return true;
                }
            }
            result = default;
            return false;
        }

        private static void AddSuccessfulSkillCast(
            List<BattleDiagnosticEvent> events,
            long commandId,
            long rootContextId,
            long runtimeId,
            int inputFrame,
            int castStartFrame,
            int castEndFrame,
            ref long sequence)
        {
            var runtime = new BattleDiagnosticRuntimeHandle(runtimeId, 1);
            var inputData = new BattleDiagnosticInputCommandPayload(
                commandId, inputFrame, "player-one", 17, true, 0, "accepted", skillSlot: 2);
            var inputPayload = BattleDiagnosticEventPayload.FromInputCommand(in inputData);
            events.Add(SkillCastEvent(
                inputFrame, ++sequence, BattleDiagnosticEventKind.InputCommand,
                BattleDiagnosticEventOutcome.Succeeded, 101, 0, default, in inputPayload));

            var startedData = new BattleDiagnosticSkillExecutionPayload(
                commandId, BattleDiagnosticSkillExecutionStage.CastStarted, 2, 3, (int)commandId);
            var startedPayload = BattleDiagnosticEventPayload.FromSkillExecution(in startedData);
            events.Add(SkillCastEvent(
                castStartFrame, ++sequence, BattleDiagnosticEventKind.SkillRuntimeStarted,
                BattleDiagnosticEventOutcome.None, 101, rootContextId, runtime, in startedPayload));

            var completedData = new BattleDiagnosticSkillExecutionPayload(
                commandId, BattleDiagnosticSkillExecutionStage.CastCompleted, 2, 3, (int)commandId);
            var completedPayload = BattleDiagnosticEventPayload.FromSkillExecution(in completedData);
            events.Add(SkillCastEvent(
                castEndFrame, ++sequence, BattleDiagnosticEventKind.SkillRuntimeEnded,
                BattleDiagnosticEventOutcome.Succeeded, 101, rootContextId, runtime, in completedPayload));

            var finalizedData = new BattleDiagnosticSkillExecutionPayload(
                commandId, BattleDiagnosticSkillExecutionStage.RuntimeFinalized, 2, 3, (int)commandId,
                endReason: 1);
            var finalizedPayload = BattleDiagnosticEventPayload.FromSkillExecution(in finalizedData);
            events.Add(SkillCastEvent(
                castEndFrame, ++sequence, BattleDiagnosticEventKind.SkillRuntimeEnded,
                BattleDiagnosticEventOutcome.Succeeded, 101, rootContextId, runtime, in finalizedPayload));
        }

        private static BattleDiagnosticEvent SkillCastEvent(
            int frame,
            long sequence,
            BattleDiagnosticEventKind kind,
            BattleDiagnosticEventOutcome outcome,
            int configId,
            long rootContextId,
            BattleDiagnosticRuntimeHandle runtime,
            in BattleDiagnosticEventPayload payload = default)
        {
            return new BattleDiagnosticEvent(
                RecordingSession.Scope,
                frame,
                sequence,
                sequence,
                kind,
                kind == BattleDiagnosticEventKind.Damage
                    ? BattleDiagnosticEventChannel.DamageAndHeal
                    : BattleDiagnosticEventChannel.Skill,
                outcome,
                sourceActorId: 7,
                targetActorId: 9,
                configId: configId,
                rootContextId: rootContextId,
                contextId: rootContextId,
                skillRuntime: runtime,
                payloadVersion: payload.HasValue ? payload.SchemaVersion : 1,
                summary: kind.ToString(),
                payload: payload);
        }

        private static BattleDiagnosticEvent TriggerFlowEvent(
            int frame,
            long sequence,
            int triggerId,
            long rootContextId,
            long contextId,
            BattleDiagnosticTriggerAnalysisStage stage,
            BattleDiagnosticTriggerAnalysisResult result,
            string failureKey = "")
        {
            var payload = new BattleDiagnosticTriggerAnalysisPayload(
                triggerId,
                contextKind: 2,
                originKind: 3,
                stage,
                result,
                failureKey: failureKey,
                reason: failureKey);
            return new BattleDiagnosticEvent(
                RecordingSession.Scope,
                frame,
                sequence,
                sequence,
                BattleDiagnosticEventKind.TriggerAnalysis,
                BattleDiagnosticEventChannel.Trigger,
                result == BattleDiagnosticTriggerAnalysisResult.Passed
                    ? BattleDiagnosticEventOutcome.Succeeded
                    : BattleDiagnosticEventOutcome.Failed,
                sourceActorId: 7,
                targetActorId: 9,
                configId: triggerId,
                rootContextId: rootContextId,
                contextId: contextId,
                payloadVersion: BattleDiagnosticTriggerAnalysisPayload.CurrentSchemaVersion,
                payload: BattleDiagnosticEventPayload.FromTriggerAnalysis(in payload));
        }

        private static BattleDiagnosticEvent TriggerAggregateEvent(
            int frame,
            long sequence,
            int triggerId,
            long rootContextId,
            long contextId,
            in BattleDiagnosticTriggerAnalysisAggregatePayload aggregate)
        {
            return new BattleDiagnosticEvent(
                RecordingSession.Scope,
                frame,
                sequence,
                sequence,
                BattleDiagnosticEventKind.TriggerAnalysisAggregate,
                BattleDiagnosticEventChannel.Trigger,
                BattleDiagnosticEventOutcome.Failed,
                sourceActorId: 7,
                targetActorId: 9,
                configId: triggerId,
                rootContextId: rootContextId,
                contextId: contextId,
                payloadVersion: BattleDiagnosticTriggerAnalysisAggregatePayload.CurrentSchemaVersion,
                payload: BattleDiagnosticEventPayload.FromTriggerAnalysisAggregate(in aggregate));
        }

        private static BattleDiagnosticTraceNodeSummary TraceNode(
            long rootContextId,
            long contextId,
            long parentContextId,
            string kind,
            BattleDiagnosticTraceNodeState state = BattleDiagnosticTraceNodeState.Active,
            long sourceActorId = 0,
            long targetActorId = 0,
            int triggerId = 0,
            int configId = 0,
            int skillId = 0,
            BattleDiagnosticDefinitionKind definitionKind = BattleDiagnosticDefinitionKind.Unknown,
            int originKind = 0,
            int originConfigId = 0,
            BattleDiagnosticDefinitionKind originDefinitionKind = BattleDiagnosticDefinitionKind.Unknown)
        {
            return new BattleDiagnosticTraceNodeSummary(
                RecordingSession.Scope,
                rootContextId,
                contextId,
                parentContextId,
                1,
                -1,
                state,
                actorId: sourceActorId,
                configId: configId,
                kind: kind,
                skillId: skillId,
                targetActorId: targetActorId,
                triggerId: triggerId,
                definitionKind: definitionKind,
                originKind: originKind,
                originConfigId: originConfigId,
                originDefinitionKind: originDefinitionKind);
        }

        private static BattleDiagnosticDefinition Definition(
            in BattleDiagnosticDefinitionReference reference,
            string displayName,
            params BattleDiagnosticDefinitionMetadataEntry[] metadata)
        {
            return new BattleDiagnosticDefinition(
                in reference,
                displayName,
                "test",
                "test-hash",
                "test-source",
                BattleDiagnosticDefinitionResolution.Resolved,
                metadata);
        }

        private sealed class DefinitionLookupSession :
            RecordingSession,
            IBattleDiagnosticDefinitionLookupSession
        {
            public long DefinitionStoreRevision { get; set; } = 1L;
            public int DefinitionQueryCount { get; private set; }
            public bool DefinitionsUnavailable { get; set; }
            public Dictionary<BattleDiagnosticDefinitionReference, BattleDiagnosticDefinition>
                Definitions { get; } =
                    new Dictionary<BattleDiagnosticDefinitionReference, BattleDiagnosticDefinition>();

            public BattleDiagnosticQueryResult<BattleDiagnosticDefinition> QueryDefinition(
                long requestId,
                in BattleDiagnosticDefinitionReference reference)
            {
                DefinitionQueryCount++;
                if (DefinitionsUnavailable)
                {
                    return BattleDiagnosticQueryResult<BattleDiagnosticDefinition>.Unavailable(
                        requestId, DefinitionStoreRevision, BattleDiagnosticDataAvailability.NotCaptured);
                }
                if (Definitions.TryGetValue(reference, out var definition))
                {
                    return BattleDiagnosticQueryResult<BattleDiagnosticDefinition>.FromItems(
                        requestId,
                        DefinitionStoreRevision,
                        new[] { definition },
                        false);
                }

                return BattleDiagnosticQueryResult<BattleDiagnosticDefinition>.FromItems(
                    requestId,
                    DefinitionStoreRevision,
                    new[] { BattleDiagnosticDefinition.Unresolved(in reference) },
                    false);
            }
        }

        private sealed class RuntimeObjectCatalogSession :
            RecordingSession,
            IBattleDiagnosticRuntimeObjectCatalogSession
        {
            public long RuntimeObjectStoreRevision { get; set; }
            public IReadOnlyList<BattleDiagnosticRuntimeObject> RuntimeObjects { get; set; }
            public int ObjectQueryCount { get; private set; }
            public int SummaryQueryCount { get; private set; }
            public BattleDiagnosticRuntimeObjectQuery LastObjectQuery { get; private set; }

            public BattleDiagnosticQueryResult<BattleDiagnosticRuntimeObject> QueryRuntimeObject(
                long requestId,
                in BattleDiagnosticRuntimeObjectReference reference,
                int frame)
            {
                var source = RuntimeObjects ?? Array.Empty<BattleDiagnosticRuntimeObject>();
                for (var i = 0; i < source.Count; i++)
                {
                    var item = source[i];
                    if (item.Kind == reference.Kind &&
                        item.RuntimeId == reference.RuntimeId &&
                        (reference.Generation == 0 || item.Generation == reference.Generation))
                    {
                        return BattleDiagnosticQueryResult<BattleDiagnosticRuntimeObject>.FromItems(
                            requestId,
                            RuntimeObjectStoreRevision,
                            new[] { item },
                            false);
                    }
                }

                return BattleDiagnosticQueryResult<BattleDiagnosticRuntimeObject>.Unavailable(
                    requestId,
                    RuntimeObjectStoreRevision,
                    BattleDiagnosticDataAvailability.NotCaptured);
            }

            public BattleDiagnosticQueryResult<BattleDiagnosticRuntimeObject> QueryRuntimeObjects(
                BattleDiagnosticRuntimeObjectQuery query)
            {
                ObjectQueryCount++;
                LastObjectQuery = query;
                var source = RuntimeObjects ?? Array.Empty<BattleDiagnosticRuntimeObject>();
                var filtered = new List<BattleDiagnosticRuntimeObject>();
                for (var i = 0; i < source.Count; i++)
                {
                    var item = source[i];
                    if (query.Filter.Matches(in item)) filtered.Add(item);
                }

                var page = new List<BattleDiagnosticRuntimeObject>();
                var end = Math.Min(filtered.Count, query.Page.Offset + query.Page.Limit);
                for (var i = query.Page.Offset; i < end; i++) page.Add(filtered[i]);
                return BattleDiagnosticQueryResult<BattleDiagnosticRuntimeObject>.FromItems(
                    query.RequestId,
                    query.Page.StoreRevision,
                    page,
                    end < filtered.Count);
            }

            public BattleDiagnosticQueryResult<BattleDiagnosticRuntimeObjectCatalogSummary>
                QueryRuntimeObjectSummary(long requestId)
            {
                SummaryQueryCount++;
                var source = RuntimeObjects ?? Array.Empty<BattleDiagnosticRuntimeObject>();
                var summary = BattleDiagnosticRuntimeObjectCatalogSummary.Create(
                    source,
                    truncated: false,
                    backfillAttemptCount: 0,
                    backfillFailureCount: 0,
                    lastBackfillFrame: -1);
                return BattleDiagnosticQueryResult<BattleDiagnosticRuntimeObjectCatalogSummary>.FromItems(
                    requestId,
                    RuntimeObjectStoreRevision,
                    new[] { summary },
                    false);
            }
        }

        private class RecordingSession : IBattleDiagnosticReadOnlySession
        {
            internal static readonly BattleDiagnosticSessionScope Scope =
                new BattleDiagnosticSessionScope("test", "world", 1);

            public RecordingSession(
                int worldInstanceId = 1,
                BattleDiagnosticCapabilities additionalCapabilities = BattleDiagnosticCapabilities.None)
            {
                SessionInfo = new BattleDiagnosticSessionInfo(
                    new BattleDiagnosticSessionScope("test", "world", worldInstanceId),
                    "test",
                    string.Empty,
                    1,
                    1,
                    BattleDiagnosticCapabilities.WorldState |
                    BattleDiagnosticCapabilities.ActorState |
                    BattleDiagnosticCapabilities.Events |
                    BattleDiagnosticCapabilities.Trace |
                    additionalCapabilities,
                    BattleDiagnosticConnectionState.Connected,
                    BattleDiagnosticCaptureState.Capturing);
            }

            public BattleDiagnosticSessionInfo SessionInfo { get; }

            public long EventStoreRevision { get; set; }
            public long StateStoreRevision { get; set; }
            public long TraceStoreRevision { get; set; }
            public long ActorAttributeStoreRevision { get; set; }
            public long ActorBuffStoreRevision { get; set; }
            public long ActorTagStoreRevision { get; set; }
            public long ActorEffectStoreRevision { get; set; }
            public IReadOnlyList<BattleDiagnosticActorSummary> Actors { get; set; }
            public IReadOnlyList<BattleDiagnosticEvent> Events { get; set; }
            public bool PageEventResults { get; set; }
            public long EvictedEventRevision { get; set; } = -1;
            public IReadOnlyList<BattleDiagnosticActorTag> Tags { get; set; }
            public bool ReturnAttributes { get; set; }
            public int AttributeFrame { get; set; } = 1;
            public float AttributeValue { get; set; }
            public IReadOnlyList<BattleDiagnosticActorEffect> Effects { get; set; }
            public IReadOnlyList<BattleDiagnosticTraceNodeSummary> TraceNodes { get; set; }
            public BattleDiagnosticDataAvailability TraceAvailability { get; set; } =
                BattleDiagnosticDataAvailability.NotProduced;
            public bool TraceTruncated { get; set; }
            public long StoreRevision => EventStoreRevision;
            public int EventQueryCount { get; private set; }
            public BattleDiagnosticEventQuery LastEventQuery { get; private set; }
            public int WorldQueryCount { get; private set; }
            public int ActorQueryCount { get; private set; }
            public int AttributeQueryCount { get; private set; }
            public int ModifierQueryCount { get; private set; }
            public int BuffQueryCount { get; private set; }
            public int TagQueryCount { get; private set; }
            public int EffectQueryCount { get; private set; }
            public int TraceQueryCount { get; private set; }
            public long LastTraceRootContextId { get; private set; }
            public int LastWorldFrame { get; private set; }
            public int LastActorFrame { get; private set; }
            public int LastAttributeFrame { get; private set; }
            public long LastAttributeActorId { get; private set; }
            public int LastBuffFrame { get; private set; }
            public long LastBuffActorId { get; private set; }
            public int LastTagFrame { get; private set; }
            public long LastTagActorId { get; private set; }
            public int LastEffectFrame { get; private set; }
            public long LastEffectActorId { get; private set; }

            public BattleDiagnosticQueryResult<BattleDiagnosticWorldSummary> QueryWorld(
                long requestId,
                int frame)
            {
                WorldQueryCount++;
                LastWorldFrame = frame;
                return BattleDiagnosticQueryResult<BattleDiagnosticWorldSummary>.Unavailable(
                    requestId,
                    StateStoreRevision,
                    BattleDiagnosticDataAvailability.NotProduced);
            }

            public BattleDiagnosticQueryResult<BattleDiagnosticActorSummary> QueryActors(
                long requestId,
                int frame)
            {
                ActorQueryCount++;
                LastActorFrame = frame;
                if (Actors != null)
                {
                    return BattleDiagnosticQueryResult<BattleDiagnosticActorSummary>.FromItems(
                        requestId, StateStoreRevision, new List<BattleDiagnosticActorSummary>(Actors), false);
                }

                return BattleDiagnosticQueryResult<BattleDiagnosticActorSummary>.Unavailable(
                    requestId,
                    StateStoreRevision,
                    BattleDiagnosticDataAvailability.NotProduced);
            }

            public BattleDiagnosticQueryResult<BattleDiagnosticEvent> QueryEvents(
                BattleDiagnosticEventQuery query)
            {
                EventQueryCount++;
                LastEventQuery = query;
                if (query.Page.StoreRevision == EvictedEventRevision)
                {
                    return BattleDiagnosticQueryResult<BattleDiagnosticEvent>.Unavailable(
                        query.RequestId,
                        query.Page.StoreRevision,
                        BattleDiagnosticDataAvailability.Evicted,
                        "The requested store revision is no longer retained.");
                }

                if (!PageEventResults)
                {
                    return BattleDiagnosticQueryResult<BattleDiagnosticEvent>.FromItems(
                        query.RequestId,
                        EventStoreRevision,
                        Events != null
                            ? new List<BattleDiagnosticEvent>(Events)
                            : new List<BattleDiagnosticEvent>(),
                        false);
                }

                var source = Events ?? Array.Empty<BattleDiagnosticEvent>();
                var page = new List<BattleDiagnosticEvent>();
                var end = Math.Min(source.Count, query.Page.Offset + query.Page.Limit);
                for (var i = query.Page.Offset; i < end; i++)
                {
                    page.Add(source[i]);
                }

                return BattleDiagnosticQueryResult<BattleDiagnosticEvent>.FromItems(
                    query.RequestId,
                    query.Page.StoreRevision,
                    page,
                    end < source.Count);
            }

            public BattleDiagnosticQueryResult<BattleDiagnosticTraceNodeSummary> QueryTrace(
                long requestId,
                long rootContextId)
            {
                TraceQueryCount++;
                LastTraceRootContextId = rootContextId;
                if (TraceNodes != null)
                {
                    return BattleDiagnosticQueryResult<BattleDiagnosticTraceNodeSummary>.FromItems(
                        requestId,
                        TraceStoreRevision,
                        new List<BattleDiagnosticTraceNodeSummary>(TraceNodes),
                        TraceTruncated);
                }

                return BattleDiagnosticQueryResult<BattleDiagnosticTraceNodeSummary>.Unavailable(
                    requestId,
                    TraceStoreRevision,
                    TraceAvailability);
            }

            public BattleDiagnosticQueryResult<BattleDiagnosticActorAttribute> QueryActorAttributes(
                long requestId,
                int frame,
                long actorId)
            {
                AttributeQueryCount++;
                LastAttributeFrame = frame;
                LastAttributeActorId = actorId;
                if (ReturnAttributes)
                {
                    return BattleDiagnosticQueryResult<BattleDiagnosticActorAttribute>.FromItems(
                        requestId, ActorAttributeStoreRevision,
                        new[] { new BattleDiagnosticActorAttribute(
                            SessionInfo.Scope, AttributeFrame, actorId, 1, 2f, AttributeValue, 1, "Health") }, false);
                }
                return BattleDiagnosticQueryResult<BattleDiagnosticActorAttribute>.Unavailable(
                    requestId,
                    ActorAttributeStoreRevision,
                    BattleDiagnosticDataAvailability.NotProduced);
            }

            public BattleDiagnosticQueryResult<BattleDiagnosticActorAttributeModifier> QueryActorAttributeModifiers(
                long requestId,
                int frame,
                long actorId)
            {
                ModifierQueryCount++;
                return BattleDiagnosticQueryResult<BattleDiagnosticActorAttributeModifier>.Unavailable(
                    requestId,
                    ActorAttributeStoreRevision,
                    BattleDiagnosticDataAvailability.NotProduced);
            }

            public BattleDiagnosticQueryResult<BattleDiagnosticActorBuff> QueryActorBuffs(
                long requestId,
                int frame,
                long actorId)
            {
                BuffQueryCount++;
                LastBuffFrame = frame;
                LastBuffActorId = actorId;
                return BattleDiagnosticQueryResult<BattleDiagnosticActorBuff>.Unavailable(
                    requestId,
                    ActorBuffStoreRevision,
                    BattleDiagnosticDataAvailability.NotProduced);
            }

            public BattleDiagnosticQueryResult<BattleDiagnosticActorTag> QueryActorTags(
                long requestId,
                int frame,
                long actorId)
            {
                TagQueryCount++;
                LastTagFrame = frame;
                LastTagActorId = actorId;
                if (Tags != null)
                {
                    return BattleDiagnosticQueryResult<BattleDiagnosticActorTag>.FromItems(
                        requestId, ActorTagStoreRevision, new List<BattleDiagnosticActorTag>(Tags), false);
                }

                return BattleDiagnosticQueryResult<BattleDiagnosticActorTag>.Unavailable(
                    requestId,
                    ActorTagStoreRevision,
                    BattleDiagnosticDataAvailability.NotProduced);
            }

            public BattleDiagnosticQueryResult<BattleDiagnosticActorEffect> QueryActorEffects(
                long requestId,
                int frame,
                long actorId)
            {
                EffectQueryCount++;
                LastEffectFrame = frame;
                LastEffectActorId = actorId;
                if (Effects != null)
                {
                    return BattleDiagnosticQueryResult<BattleDiagnosticActorEffect>.FromItems(
                        requestId, ActorEffectStoreRevision, new List<BattleDiagnosticActorEffect>(Effects), false);
                }

                return BattleDiagnosticQueryResult<BattleDiagnosticActorEffect>.Unavailable(
                    requestId,
                    ActorEffectStoreRevision,
                    BattleDiagnosticDataAvailability.NotProduced);
            }
        }
    }
}
