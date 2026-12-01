using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Diagnostics.Analysis;
using AbilityKit.Game.Editor;
using AbilityKit.Game.Editor.Diagnostics;
using NUnit.Framework;

namespace AbilityKit.Demo.Moba.Diagnostics.Tests
{
    public sealed class MobaBattleDiagnosticArtifactCodecTests
    {
        private const int Frame = 120;
        private const long EventRevision = 11;
        private BattleDiagnosticSessionScope _scope;

        [SetUp]
        public void SetUp()
        {
            _scope = new BattleDiagnosticSessionScope("offline-session", "battle-world", 3);
        }

        [Test]
        public void IssueBundle_PreservesEvidenceAndReportsFingerprintMismatch()
        {
            var snapshot = CreateSnapshot();
            var package = MobaBattleIssueBundle.Write(snapshot, "captured-config", "1");
            var issue = MobaBattleIssueBundle.Read(package, out var evidence);
            var restored = MobaBattleDiagnosticArtifactCodec.ImportSnapshot(evidence);
            Assert.That(restored.SessionInfo, Is.EqualTo(snapshot.SessionInfo));
            Assert.That(restored.Events.Events, Is.EqualTo(snapshot.Events.Events));
            StringAssert.Contains("关键配置指纹一致", issue.Describe("captured-config", "1"));
            StringAssert.Contains("关键配置指纹不匹配", issue.Describe("another-config", "1"));
            StringAssert.Contains("不可直接回放", issue.Describe(null, "1"));
            Assert.That(MobaBattleIssueBundle.Read(evidence, out var unchanged), Is.Null);
            Assert.That(unchanged, Is.EqualTo(evidence));
            Assert.Throws<System.IO.InvalidDataException>(() => MobaBattleIssueBundle.Read(
                "{\"format\":\"abilitykit.moba.battle-issue\",\"version\":2}", out _));
        }

        [Test]
        public void ExportImportSnapshot_RoundTripsEveryTrackAndStructuredPayload()
        {
            var source = CreateSnapshot();
            var artifact = MobaBattleDiagnosticArtifactCodec.Attach(
                new AbilityKitAnalysisArtifact(),
                source);

            var json = MobaBattleDiagnosticArtifactCodec.ExportToString(artifact);
            var restored = MobaBattleDiagnosticArtifactCodec.ImportSnapshot(json);

            StringAssert.Contains("\"battleDiagnostics\"", json);
            StringAssert.DoesNotContain("\"BattleDiagnostics\"", json);
            Assert.That(restored.SessionInfo, Is.EqualTo(source.SessionInfo));
            Assert.That(restored.CapturedAtTimestamp, Is.EqualTo(source.CapturedAtTimestamp));
            Assert.That(restored.Events.Revision, Is.EqualTo(EventRevision));
            Assert.That(restored.Events.Metrics, Is.EqualTo(source.Events.Metrics));
            Assert.That(restored.Events.Events, Is.EqualTo(source.Events.Events));
            Assert.That(restored.Events.Events[0].Payload.TryGetDamageCalculation(out var damage), Is.True);
            Assert.That(damage.Stage, Is.EqualTo(BattleDiagnosticDamageStage.HealthCommitRejected));
            Assert.That(damage.PlannedHpDamageRaw, Is.EqualTo(2L << 32));
            Assert.That(damage.AppliedHpDamageRaw, Is.Zero);
            Assert.That(restored.Events.Events[2].DefinitionKind, Is.EqualTo(BattleDiagnosticDefinitionKind.Trigger));
            StringAssert.Contains("\"definitionKind\": 2", json);
            Assert.That(restored.State.World, Is.EqualTo(source.State.World));
            Assert.That(restored.State.Actors, Is.EqualTo(source.State.Actors));
            Assert.That(restored.Trace.Nodes, Is.EqualTo(source.Trace.Nodes));
            Assert.That(restored.Trace.Nodes[0].TargetActorId, Is.EqualTo(2));
            Assert.That(restored.Trace.Nodes[0].TriggerId, Is.EqualTo(701));
            Assert.That(restored.Trace.Nodes[0].OriginKind, Is.EqualTo((int)MobaExecutionKind.AreaStay));
            Assert.That(restored.Trace.Nodes[0].OriginDefinition,
                Is.EqualTo(BattleDiagnosticDefinitionReference.Create(BattleDiagnosticDefinitionKind.Area, 601)));
            Assert.That(restored.Trace.Nodes[0].SourceObject.Kind,
                Is.EqualTo(BattleDiagnosticRuntimeObjectKind.Actor));
            Assert.That(restored.Trace.Nodes[0].SourceActorGeneration, Is.EqualTo(3));
            Assert.That(restored.Trace.Nodes[0].TargetActorGeneration, Is.EqualTo(5));
            Assert.That(restored.Trace.Nodes[0].Definition,
                Is.EqualTo(new BattleDiagnosticDefinitionReference(
                    BattleDiagnosticDefinitionKind.Skill,
                    101)));
            Assert.That(restored.Trace.Nodes[0].TriggerDefinition.Kind,
                Is.EqualTo(BattleDiagnosticDefinitionKind.Trigger));
            Assert.That(restored.Trace.Nodes[0].ParentContext.IsValid, Is.False);
            StringAssert.Contains("\"targetActorId\": 2", json);
            StringAssert.Contains("\"triggerId\": 701", json);
            StringAssert.Contains("\"sourceObject\"", json);
            StringAssert.Contains("\"generation\": 3", json);
            StringAssert.Contains("\"definition\"", json);
            StringAssert.Contains("\"definitionId\": 101", json);
            Assert.That(restored.Attributes.Attributes, Is.EqualTo(source.Attributes.Attributes));
            Assert.That(restored.Attributes.Modifiers, Is.EqualTo(source.Attributes.Modifiers));
            Assert.That(restored.Attributes.Modifiers.Single().HasExplanation, Is.True);
            StringAssert.Contains("\"declaredValue\": 2.5", json);
            StringAssert.Contains("\"explanation\": \"Captured on buff apply\"", json);
            Assert.That(restored.Buffs.Items, Is.EqualTo(source.Buffs.Items));
            Assert.That(restored.Buffs.Items.Single().ModifierSourceId, Is.EqualTo(77));
            StringAssert.Contains("\"modifierSourceId\": 77", json);
            Assert.That(restored.Tags.Items, Is.EqualTo(source.Tags.Items));
            Assert.That(restored.Effects.Items, Is.EqualTo(source.Effects.Items));
            Assert.That(restored.Definitions.Revision, Is.EqualTo(19));
            Assert.That(restored.Definitions.Items.Count, Is.EqualTo(3));
            Assert.That(restored.Definitions.UnresolvedCount, Is.EqualTo(1));
            Assert.That(restored.Definitions.Items[0].ContentHash, Is.EqualTo("skill-hash"));
            Assert.That(restored.Definitions.Items[0].Metadata[0].IntegerValue, Is.EqualTo(750));
            Assert.That(restored.Definitions.Items[1].Kind, Is.EqualTo(BattleDiagnosticDefinitionKind.Trigger));
            Assert.That(restored.Definitions.Items[1].DefinitionId, Is.EqualTo(101));
            StringAssert.Contains("\"definitions\"", json);
            StringAssert.Contains("\"contentHash\": \"skill-hash\"", json);
            Assert.That(restored.FrameMetrics.Metrics, Is.EqualTo(source.FrameMetrics.Metrics));
            Assert.That(restored.FrameMetrics.Samples, Is.EqualTo(source.FrameMetrics.Samples));
            StringAssert.Contains("\"frameMetrics\"", json);
            StringAssert.Contains("\"frameMetricProfile\"", json);
            StringAssert.Contains("\"metric\": \"prediction.backlog\"", json);
            var catalogEntry = artifact.Dictionaries.MetricCatalog.Single(entry =>
                entry.Name == BattleDiagnosticFrameMetricKeys.PredictionBacklog);
            Assert.That(catalogEntry.Unit, Is.EqualTo("frames"));
            Assert.That(catalogEntry.Values.Single(value => value.Key == "group").Value,
                Is.EqualTo("prediction.pressure"));
            Assert.That(artifact.ThresholdProfile.Rules.Any(rule =>
                rule.Metric == BattleDiagnosticFrameMetricKeys.PredictionBacklog &&
                rule.Severity == "critical"), Is.True);
            Assert.That(artifact.ThresholdProfile.Rules.Any(rule =>
                rule.Id == "battle.frame_metric.compound.prediction.backlog_stall" &&
                rule.Operator == "all" &&
                rule.Values.Any(value => value.Key == "secondaryMetric" &&
                                         value.Value == BattleDiagnosticFrameMetricKeys.PredictionStalled)), Is.True);
            Assert.That(artifact.ThresholdProfile.Metadata.Single(value =>
                value.Key == "frameMetricProfile").Value, Is.EqualTo("Default"));
            Assert.That(catalogEntry.Values.Single(value =>
                value.Key == "assessmentMode").Value, Is.EqualTo("WindowMaximumHigh"));
            Assert.That(artifact.ThresholdProfile.Rules.Any(rule =>
                rule.Metric == BattleDiagnosticFrameMetricKeys.PredictionBacklog &&
                rule.Severity == "critical" &&
                rule.Operator == "window-max>="), Is.True);

            var capturedProfile = MobaBattleDiagnosticArtifactCodec.FromMetricProfile(
                artifact.BattleDiagnostics.FrameMetricProfile);
            Assert.That(capturedProfile, Is.Not.Null);
            Assert.That(capturedProfile.Name, Is.EqualTo("Default"));
            var metricSession = new BattleDiagnosticOfflineSession(restored, capturedProfile);
            Assert.That(metricSession.MetricProfile, Is.SameAs(capturedProfile));
            var metricResult = metricSession.QueryMetrics(new BattleDiagnosticMetricQuery(
                1,
                new BattleDiagnosticFrameRange(Frame - 2, Frame),
                new BattleDiagnosticPageRequest(0, 0, 10),
                BattleDiagnosticMetricCategory.Prediction));
            Assert.That(metricResult.Status.CanDisplayResults, Is.True);
            Assert.That(metricResult.Items.Single().Value, Is.EqualTo(3d));
            var aggregateResult = metricSession.QueryMetricAggregates(
                new BattleDiagnosticMetricAggregateQuery(
                    2,
                    new BattleDiagnosticFrameRange(Frame - 2, Frame),
                    new BattleDiagnosticPageRequest(0, 0, 10),
                    BattleDiagnosticMetricCategory.Prediction,
                    bucketCount: 2));
            Assert.That(aggregateResult.Status.CanDisplayResults, Is.True);
            Assert.That(aggregateResult.Items.Single().LastValue, Is.EqualTo(3d));
            Assert.That(aggregateResult.Items.Single().SampleCount, Is.EqualTo(1));

            Assert.That(restored.Events.Events[1].Payload.TryGetSyncSnapshotReceived(out var payload), Is.True);
            Assert.That(payload.AuthoritativeFrame, Is.EqualTo(Frame - 1));
            Assert.That(payload.StateHash, Is.EqualTo(0xAABBCCDDU));
            Assert.That(restored.Events.Events[2].Payload.TryGetTriggerAnalysis(out var trigger), Is.True);
            Assert.That(trigger.TriggerId, Is.EqualTo(7001));
            Assert.That(trigger.Stage, Is.EqualTo(BattleDiagnosticTriggerAnalysisStage.Conditions));
            Assert.That(trigger.Result, Is.EqualTo(BattleDiagnosticTriggerAnalysisResult.Failed));
            Assert.That(trigger.FailureKey, Is.EqualTo("missingMana"));
            Assert.That(trigger.Reason, Is.EqualTo("Missing mana for trigger."));
            Assert.That(restored.Events.Events[3].Payload.TryGetSkillFailure(out var failure), Is.True);
            Assert.That(failure.Slot, Is.EqualTo(2));
            Assert.That(failure.Source, Is.EqualTo("Cast"));
            Assert.That(failure.Stage, Is.EqualTo("Preparation"));
            Assert.That(failure.Code, Is.EqualTo("Cast.TargetOutOfRange"));
            Assert.That(failure.Message, Is.EqualTo("Target is outside cast range."));
            Assert.That(failure.CommandId, Is.EqualTo(4401));
            Assert.That(restored.Events.Events[4].Payload.TryGetBuffLifecycle(out var buff), Is.True);
            Assert.That(buff.Stage, Is.EqualTo(BattleDiagnosticBuffLifecycleStage.Removed));
            Assert.That(buff.StackCount, Is.EqualTo(3));
            Assert.That(buff.PreviousStackCount, Is.EqualTo(4));
            Assert.That(buff.DurationMilliseconds, Is.EqualTo(12000));
            Assert.That(buff.RemainingMilliseconds, Is.EqualTo(250));
            Assert.That(buff.IntervalRemainingMilliseconds, Is.EqualTo(750));
            Assert.That(buff.MaxStacks, Is.EqualTo(5));
            Assert.That(buff.ModifierBindingCount, Is.EqualTo(2));
            Assert.That(buff.ModifierSourceId, Is.EqualTo(77));
            Assert.That(buff.RemoveReason, Is.EqualTo(9));
            Assert.That(restored.Events.Events[4].SourceActorId, Is.EqualTo(1));
            Assert.That(restored.Events.Events[4].TargetActorId, Is.EqualTo(2));
            Assert.That(restored.Events.Events[4].RootContextId, Is.EqualTo(900));
            Assert.That(restored.Events.Events[4].ContextId, Is.EqualTo(903));
            Assert.That(restored.Events.Events[4].SkillRuntime, Is.EqualTo(new BattleDiagnosticRuntimeHandle(700, 2)));
            Assert.That(restored.Events.Events[5].Payload.TryGetTriggerAnalysisAggregate(out var triggerAggregate), Is.True);
            Assert.That(triggerAggregate.OccurrenceCount, Is.EqualTo(59));
            Assert.That(triggerAggregate.FirstFrame, Is.EqualTo(Frame - 58));
            Assert.That(triggerAggregate.LastContextId, Is.EqualTo(962));
            Assert.That(restored.Events.Events[6].Payload.TryGetInputCommand(out var input), Is.True);
            Assert.That(input.CommandId, Is.EqualTo(4401));
            Assert.That(input.InputFrame, Is.EqualTo(Frame));
            Assert.That(input.PlayerId, Is.EqualTo("player-one"));
            Assert.That(input.SkillSlot, Is.EqualTo(2));
            Assert.That(input.TargetActorId, Is.EqualTo(2));
            Assert.That(restored.Events.Events[7].Payload.TryGetTargetSearch(out var search), Is.True);
            Assert.That(search.CommandId, Is.EqualTo(input.CommandId));
            Assert.That(search.ExplicitTargetActorId, Is.EqualTo(2));
            Assert.That(search.CandidateCount, Is.EqualTo(4));
            Assert.That(search.EligibleCount, Is.EqualTo(2));
            Assert.That(search.SelectedCount, Is.EqualTo(1));
            Assert.That(search.SelectedActorIds, Is.EqualTo("2"));
            Assert.That(search.DecisionDetails, Is.EqualTo("2:eligible:rank=1;3:rejected:team"));
            Assert.That(failure.CommandId, Is.EqualTo(input.CommandId));
            Assert.That(restored.Events.Events[8].Payload.TryGetSkillExecution(out var execution), Is.True);
            Assert.That(execution.CommandId, Is.EqualTo(input.CommandId));
            Assert.That(execution.Stage, Is.EqualTo(BattleDiagnosticSkillExecutionStage.EconomyCommitted));
            Assert.That(execution.ResourceBeforeRaw, Is.EqualTo(100L << 32));
            Assert.That(execution.ResourceAfterRaw, Is.EqualTo(90L << 32));
            Assert.That(execution.CooldownMs, Is.EqualTo(800));
            Assert.That(execution.Detail, Is.EqualTo("cast.release"));
            StringAssert.Contains("\"buffLifecycleModifierSourceId\": 77", json);
            StringAssert.Contains("\"buffLifecycleRemoveReason\": 9", json);
            StringAssert.Contains("\"inputCommandId\": 4401", json);
            StringAssert.Contains("\"targetSearchCommandId\": 4401", json);
            StringAssert.Contains("\"skillExecutionCommandId\": 4401", json);
        }

        [Test]
        public void ExportSnapshotToString_CreatesStandardArtifactRoot()
        {
            var json = MobaBattleDiagnosticArtifactCodec.ExportSnapshotToString(CreateSnapshot());

            StringAssert.Contains("\"schemaVersion\": \"abilitykit-analysis.v1\"", json);
            StringAssert.Contains("\"battleDiagnostics\"", json);
            Assert.That(MobaBattleDiagnosticArtifactCodec.ImportSnapshot(json).State.Actors.Count, Is.EqualTo(2));
        }

        [Test]
        public void ArtifactSerializer_UsesFormatNeutralByteBoundary()
        {
            IBattleDiagnosticArtifactSerializer serializer =
                new MobaBattleDiagnosticJsonArtifactSerializer();

            var bytes = serializer.Serialize(CreateSnapshot());
            var restored = serializer.Deserialize(bytes);

            Assert.That(serializer.FormatId,
                Is.EqualTo(MobaBattleDiagnosticJsonArtifactSerializer.JsonFormatId));
            Assert.That(serializer.MediaType, Is.EqualTo("application/json"));
            Assert.That(bytes.Length, Is.GreaterThan(0));
            Assert.That(restored.Definitions.Items.Count, Is.EqualTo(3));
            Assert.That(restored.Definitions.Items[2].Resolution,
                Is.EqualTo(BattleDiagnosticDefinitionResolution.Unresolved));
        }

        [Test]
        public void ImportSnapshot_LegacyArtifactWithoutDefinitions_UsesEmptyCatalog()
        {
            var artifact = CreateArtifact(CreateSnapshot());
            artifact.BattleDiagnostics.Definitions = null;
            artifact.BattleDiagnostics.Session.Capabilities &=
                ~(long)BattleDiagnosticCapabilities.Definitions;

            var restored = MobaBattleDiagnosticArtifactCodec.ImportSnapshot(
                MobaBattleDiagnosticArtifactCodec.ExportToString(artifact));

            Assert.That(restored.Definitions.Items, Is.Empty);
            Assert.That(restored.SessionInfo.Supports(BattleDiagnosticCapabilities.Definitions),
                Is.False);
        }

        [Test]
        public void FrameMetricProfile_ExportsResolvedOverridesAndContext()
        {
            var context = new BattleDiagnosticMetricProfileContext(
                "AbilityKit.Demo.Moba",
                "ranked",
                "wan",
                "low");
            var layer = new BattleDiagnosticMetricProfileLayer(
                "Ranked Low WAN",
                10,
                new[]
                {
                    new BattleDiagnosticMetricThresholdOverride(
                        BattleDiagnosticFrameMetricKeys.PredictionBacklog,
                        2d,
                        5d,
                        0d,
                        6d)
                },
                project: "AbilityKit.Demo.Moba",
                gameMode: "ranked",
                networkMode: "wan",
                deviceTier: "low");
            var profile = BattleDiagnosticMetricProfileResolver.Resolve(in context, new[] { layer });
            var catalog = new List<AnalysisMetricCatalogEntry>();
            var thresholds = new AnalysisThresholdProfile();

            MobaAnalysisMetricCatalog.AppendFrameMetricsTo(catalog, profile);
            MobaAnalysisMetricCatalog.AppendFrameThresholdsTo(thresholds, profile);

            var entry = catalog.Single(item =>
                item.Name == BattleDiagnosticFrameMetricKeys.PredictionBacklog);
            Assert.That(entry.Values.Single(item => item.Key == "warningThreshold").Value, Is.EqualTo("2"));
            Assert.That(entry.Values.Single(item => item.Key == "suggestedMaximum").Value, Is.EqualTo("6"));
            Assert.That(thresholds.Rules.Single(item =>
                item.Id == "battle.frame_metric.prediction.backlog.warning").Value, Is.EqualTo(2d));
            Assert.That(thresholds.Metadata.Single(item => item.Key == "frameMetricProfile").Value,
                Is.EqualTo("Default + Ranked Low WAN"));
            Assert.That(thresholds.Metadata.Single(item => item.Key == "frameMetricNetworkMode").Value,
                Is.EqualTo("wan"));

            var section = MobaBattleDiagnosticArtifactCodec.ToSection(CreateSnapshot(), profile);
            var json = MobaBattleDiagnosticArtifactCodec.ExportToString(
                new AbilityKitAnalysisArtifact { BattleDiagnostics = section });
            var imported = MobaBattleDiagnosticArtifactCodec.ImportArtifact(json);
            var capturedProfile = MobaBattleDiagnosticArtifactCodec.FromMetricProfile(
                imported.BattleDiagnostics.FrameMetricProfile);

            Assert.That(capturedProfile.Name, Is.EqualTo("Default + Ranked Low WAN"));
            Assert.That(capturedProfile.Context, Is.EqualTo(context));
            Assert.That(capturedProfile.TryGet(
                BattleDiagnosticFrameMetricKeys.PredictionBacklog,
                out var capturedDescriptor), Is.True);
            Assert.That(capturedDescriptor.WarningThreshold, Is.EqualTo(2d));
            Assert.That(capturedDescriptor.CriticalThreshold, Is.EqualTo(5d));
            Assert.That(capturedDescriptor.SuggestedMaximum, Is.EqualTo(6d));
        }

        [Test]
        public void FrameMetricProfile_MissingFromLegacySection_RemainsOptional()
        {
            var section = MobaBattleDiagnosticArtifactCodec.ToSection(CreateSnapshot());
            section.FrameMetricProfile = null;

            var json = MobaBattleDiagnosticArtifactCodec.ExportToString(
                new AbilityKitAnalysisArtifact { BattleDiagnostics = section });
            var imported = MobaBattleDiagnosticArtifactCodec.ImportArtifact(json);
            var snapshot = MobaBattleDiagnosticArtifactCodec.FromSection(imported.BattleDiagnostics);
            var profile = MobaBattleDiagnosticArtifactCodec.FromMetricProfile(
                imported.BattleDiagnostics.FrameMetricProfile);

            Assert.That(profile, Is.Null);
            using (var session = new BattleDiagnosticOfflineSession(snapshot, profile))
                Assert.That(session.MetricProfile, Is.Null);
        }

        [Test]
        public void FromSection_MissingFrameMetrics_RemainsBackwardCompatible()
        {
            var section = MobaBattleDiagnosticArtifactCodec.ToSection(CreateSnapshot());
            section.Session.Capabilities &= ~(long)BattleDiagnosticCapabilities.FrameMetrics;
            section.FrameMetrics = null;

            var restored = MobaBattleDiagnosticArtifactCodec.FromSection(section);
            var offline = new BattleDiagnosticOfflineSession(restored);
            var result = offline.QueryMetrics(new BattleDiagnosticMetricQuery(
                1,
                new BattleDiagnosticFrameRange(0, Frame),
                new BattleDiagnosticPageRequest(0, 0, 10)));
            var aggregateResult = offline.QueryMetricAggregates(
                new BattleDiagnosticMetricAggregateQuery(
                    2,
                    new BattleDiagnosticFrameRange(0, Frame),
                    new BattleDiagnosticPageRequest(0, 0, 10)));

            Assert.That(restored.FrameMetrics.Samples, Is.Empty);
            Assert.That(result.Status.Availability, Is.EqualTo(BattleDiagnosticDataAvailability.Unsupported));
            Assert.That(aggregateResult.Status.Availability, Is.EqualTo(BattleDiagnosticDataAvailability.Unsupported));
        }

        [Test]
        public void DiagnosticSource_OpenAndReturnToLive_SwitchesOfflineStateAndActors()
        {
            using (var source = new BattleDebugDiagnosticSource())
            {
                source.Open(Export(CreateSnapshot()), @"C:\captures\battle.json");

                Assert.That(source.IsOffline, Is.True);
                Assert.That(source.DisplayName, Is.EqualTo("battle.json"));
                Assert.That(source.FilePath, Is.EqualTo(@"C:\captures\battle.json"));
                Assert.That(source.Actors.Select(actor => actor.ActorId), Is.EqualTo(new long[] { 1, 2 }));
                Assert.That(source.Session.SessionInfo.ConnectionState, Is.EqualTo(BattleDiagnosticConnectionState.Disconnected));
                Assert.That(source.Session.SessionInfo.CaptureState, Is.EqualTo(BattleDiagnosticCaptureState.Frozen));
                Assert.That(((IBattleDiagnosticMetricProfileSession)source.Session).MetricProfile, Is.Not.Null);

                source.ReturnToLive();

                Assert.That(source.IsOffline, Is.False);
                Assert.That(source.Session, Is.Null);
                Assert.That(source.Actors, Is.Empty);
                Assert.That(source.FilePath, Is.Empty);
            }
        }

        [Test]
        public void DiagnosticSource_SuggestedTrace_OpensRetainedEvidenceAtTheRecordedFrame()
        {
            using var source = new BattleDebugDiagnosticSource();
            source.Open(Export(CreateSnapshot(includeBackgroundTrace: true)), "with-trace.json");
            var catalog = (IBattleDiagnosticTraceRootSession)source.Session;
            var defaultRank = catalog.QueryTraceRoots(new BattleDiagnosticTraceRootQuery(
                1, new BattleDiagnosticPageRequest(0, 0, 1)));
            Assert.That(defaultRank.Items[0].RootContextId, Is.EqualTo(960));
            Assert.That(source.TryGetSuggestedTrace(out var root), Is.True);
            Assert.That(root.RootContextId, Is.EqualTo(900));
            var node = root.Root;
            var workspace = new BattleDiagnosticWorkspaceState();
            workspace.AttachSession(source.Session.SessionInfo.Scope, source.LatestCompleteFrame);
            workspace.Select(BattleDebugNavigation.CreateTraceSelection(in node));
            Assert.That(workspace.FrameCursor.Frame, Is.EqualTo(Frame - 2));

            var trace = new BattleDebugDiagnosticTraceViewModel();
            trace.RefreshIfNeeded(source.Session, root.RootContextId);
            Assert.That(trace.SelectContext(node.ContextId), Is.True);
            Assert.That(trace.Rows.Count, Is.EqualTo(2));
            var panel = new BattleDebugDiagnosticTracePanel();
            var context = new BattleDebugContext(null, default, null, null,
                diagnosticSession: source.Session, isOffline: true, workspaceState: workspace);
            panel.LoadRoot(in context, source.Session, 960);
            Assert.That(workspace.Selection.Id, Is.EqualTo(960));
            Assert.That(workspace.FrameCursor.Frame, Is.EqualTo(Frame - 10));
            Assert.That(workspace.GoBack(), Is.True);
            Assert.That(workspace.Selection.Id, Is.EqualTo(node.ContextId));
            Assert.That(workspace.FrameCursor.Frame, Is.EqualTo(node.StartFrame));
            Assert.That(workspace.GoForward(), Is.True);
            Assert.That(workspace.Selection.Id, Is.EqualTo(960));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DiagnosticSource_NoRetainedTrace_LeavesEventsAvailable(bool traceSupported)
        {
            using var source = new BattleDebugDiagnosticSource();
            source.Open(Export(CreateSnapshot()), "with-trace.json");
            source.Open(Export(CreateSnapshot(includeTrace: false, traceSupported: traceSupported)), "no-trace.json");

            Assert.That(source.TryGetSuggestedTrace(out _), Is.False);
            Assert.That(source.HasEvents, Is.True);
            Assert.That(source.Actors.Count, Is.EqualTo(2));
        }

        [Test]
        public void OfflineTraceTimeline_ReadsSameRootEventsBeyondFrameZero()
        {
            using var source = new BattleDebugDiagnosticSource();
            source.Open(Export(CreateSnapshot()), "timeline.json");
            var timeline = new BattleDebugTraceTimelineEvents();
            timeline.Refresh(source.Session, 900);

            Assert.That(timeline.Items, Is.Not.Empty);
            Assert.That(timeline.Items.All(item => item.RootContextId == 900 && item.Frame == Frame), Is.True);

            var trace = new BattleDebugDiagnosticTraceViewModel();
            trace.RefreshIfNeeded(source.Session, 900);
            Assert.That(timeline.Items.Any(item => trace.TryGetLinkedNode(item.Scope, item.RootContextId, item.ContextId, out _)), Is.True);
            Assert.That(timeline.Items.Any(item => item.ContextId == 902 &&
                !trace.TryGetLinkedNode(item.Scope, item.RootContextId, item.ContextId, out _)), Is.True);
        }

        [Test]
        public void DiagnosticSource_InvalidReplacement_PreservesCurrentOfflineArtifact()
        {
            using (var source = new BattleDebugDiagnosticSource())
            {
                source.Open(Export(CreateSnapshot()), "valid.json");
                var currentSession = source.Session;

                var exception = Assert.Throws<MobaBattleDiagnosticArtifactException>(
                    () => source.Open("{broken", "broken.json"));

                Assert.That(exception.ErrorCode, Is.EqualTo("Artifact.MalformedJson"));
                Assert.That(source.IsOffline, Is.True);
                Assert.That(source.Session, Is.SameAs(currentSession));
                Assert.That(source.DisplayName, Is.EqualTo("valid.json"));
                Assert.That(source.Actors.Count, Is.EqualTo(2));
            }
        }

        [Test]
        public void ImportSnapshot_UnknownFieldsAtRootSectionAndTrack_AreIgnored()
        {
            var json = MobaBattleDiagnosticArtifactCodec.ExportSnapshotToString(CreateSnapshot());
            json = InsertObjectProperty(json, null, "\"futureRoot\":true");
            json = InsertObjectProperty(json, "battleDiagnostics", "\"futureSection\":\"value\"");
            json = InsertObjectProperty(json, "state", "\"futureStateTrack\":42");

            var restored = MobaBattleDiagnosticArtifactCodec.ImportSnapshot(json);

            Assert.That(restored.SessionInfo.Scope, Is.EqualTo(_scope));
            Assert.That(restored.State.Frame, Is.EqualTo(Frame));
            Assert.That(restored.State.Actors.Count, Is.EqualTo(2));
        }

        [Test]
        public void FromSection_LegacyTraceFields_RebuildTypedReferences()
        {
            var section = MobaBattleDiagnosticArtifactCodec.ToSection(CreateSnapshot());
            foreach (var node in section.Trace.Nodes)
            {
                node.RootContext = null;
                node.Context = null;
                node.ParentContext = null;
                node.SourceObject = null;
                node.TargetObject = null;
                node.Definition = null;
                node.TriggerDefinition = null;
                node.SkillDefinition = null;
                node.OriginDefinition = null;
                node.OriginKind = 0;
                node.SourceActorGeneration = 0;
                node.TargetActorGeneration = 0;
                node.DefinitionKind = 0;
            }

            var restored = MobaBattleDiagnosticArtifactCodec.FromSection(section);
            var first = restored.Trace.Nodes[0];
            var second = restored.Trace.Nodes[1];

            Assert.That(first.Context.ContextId, Is.EqualTo(900));
            Assert.That(first.SourceObject.Kind,
                Is.EqualTo(BattleDiagnosticRuntimeObjectKind.Actor));
            Assert.That(first.SourceActorId, Is.EqualTo(1));
            Assert.That(first.SourceActorGeneration, Is.Zero);
            Assert.That(first.TargetActorId, Is.EqualTo(2));
            Assert.That(first.TargetActorGeneration, Is.Zero);
            Assert.That(first.Definition.DefinitionId, Is.EqualTo(101));
            Assert.That(first.Definition.Kind,
                Is.EqualTo(BattleDiagnosticDefinitionKind.Unknown));
            Assert.That(first.TriggerDefinition.DefinitionId, Is.EqualTo(701));
            Assert.That(first.SkillDefinition.DefinitionId, Is.EqualTo(101));
            Assert.That(second.ParentContext.ContextId, Is.EqualTo(900));
            Assert.That(first.HasOrigin, Is.False);
            Assert.That(first.OriginConfigId, Is.Zero);
        }

        [Test]
        [TestCase(true)]
        [TestCase(false)]
        public void FromSection_LegacyActionDefinition_IsMigratedWithoutTreatingItAsEffect(bool typed)
        {
            var section = MobaBattleDiagnosticArtifactCodec.ToSection(CreateSnapshot());
            var action = section.Trace.Nodes[1];
            action.Kind = "EffectAction";
            action.ConfigId = -42;
            action.DefinitionKind = (int)BattleDiagnosticDefinitionKind.Effect;
            if (typed)
            {
                action.Definition.Kind = (int)BattleDiagnosticDefinitionKind.Effect;
                action.Definition.DefinitionId = -42;
            }
            else action.Definition = null;

            var restored = MobaBattleDiagnosticArtifactCodec.FromSection(section);
            Assert.That(restored.Trace.Nodes[1].Definition,
                Is.EqualTo(BattleDiagnosticDefinitionReference.Create(BattleDiagnosticDefinitionKind.Action, -42)));
        }

        [Test]
        public void ImportArtifact_LegacyArtifactWithoutBattleSection_RemainsValid()
        {
            const string json = "{\"schemaVersion\":\"abilitykit-analysis.v1\",\"futureRoot\":true}";

            var artifact = MobaBattleDiagnosticArtifactCodec.ImportArtifact(json);

            Assert.That(artifact.BattleDiagnostics, Is.Null);
            var exception = Assert.Throws<MobaBattleDiagnosticArtifactException>(
                () => MobaBattleDiagnosticArtifactCodec.ImportSnapshot(json));
            Assert.That(exception.ErrorCode, Is.EqualTo("BattleDiagnostics.Missing"));
        }

        [TestCase("", "Artifact.Empty")]
        [TestCase("{broken", "Artifact.MalformedJson")]
        [TestCase("{\"schemaVersion\":\"abilitykit-analysis.v2\"}", "Artifact.SchemaVersion")]
        public void ImportArtifact_InvalidRoot_ReturnsStableErrorCode(string json, string expectedErrorCode)
        {
            var exception = Assert.Throws<MobaBattleDiagnosticArtifactException>(
                () => MobaBattleDiagnosticArtifactCodec.ImportArtifact(json));

            Assert.That(exception.ErrorCode, Is.EqualTo(expectedErrorCode));
        }

        [Test]
        public void ImportSnapshot_RejectsUnsupportedSectionVersion()
        {
            var json = Export(CreateSnapshot()).Replace(
                AnalysisBattleDiagnosticSchema.Version,
                "abilitykit-battle-diagnostics.v1");

            var exception = Assert.Throws<MobaBattleDiagnosticArtifactException>(
                () => MobaBattleDiagnosticArtifactCodec.ImportSnapshot(json));

            Assert.That(exception.ErrorCode, Is.EqualTo("BattleDiagnostics.SchemaVersion"));
        }

        [Test]
        public void ImportSnapshot_RejectsInconsistentEventMetricsAndSequence()
        {
            var countArtifact = CreateArtifact(CreateSnapshot());
            countArtifact.BattleDiagnostics.Events.Metrics.Count = 1;
            var countException = Assert.Throws<MobaBattleDiagnosticArtifactException>(
                () => MobaBattleDiagnosticArtifactCodec.ImportSnapshot(
                    MobaBattleDiagnosticArtifactCodec.ExportToString(countArtifact)));
            Assert.That(countException.ErrorCode, Is.EqualTo("BattleDiagnostics.EventMetrics"));

            var sequenceArtifact = CreateArtifact(CreateSnapshot());
            sequenceArtifact.BattleDiagnostics.Events.Items[1].Sequence = 1;
            var sequenceException = Assert.Throws<MobaBattleDiagnosticArtifactException>(
                () => MobaBattleDiagnosticArtifactCodec.ImportSnapshot(
                    MobaBattleDiagnosticArtifactCodec.ExportToString(sequenceArtifact)));
            Assert.That(sequenceException.ErrorCode, Is.EqualTo("BattleDiagnostics.EventSequence"));
        }

        [Test]
        public void OfflineSession_UsesFrozenDisconnectedIdentityAndTrackRevisions()
        {
            using (var session = new BattleDiagnosticOfflineSession(CreateSnapshot()))
            {
                Assert.That(session.SessionInfo.ConnectionState, Is.EqualTo(BattleDiagnosticConnectionState.Disconnected));
                Assert.That(session.SessionInfo.CaptureState, Is.EqualTo(BattleDiagnosticCaptureState.Frozen));
                Assert.That(session.EventStoreRevision, Is.EqualTo(EventRevision));
                Assert.That(session.StateStoreRevision, Is.EqualTo(12));
                Assert.That(session.TraceStoreRevision, Is.EqualTo(13));
                Assert.That(session.ActorAttributeStoreRevision, Is.EqualTo(14));
                Assert.That(session.ActorBuffStoreRevision, Is.EqualTo(15));
                Assert.That(session.ActorTagStoreRevision, Is.EqualTo(16));
                Assert.That(session.ActorEffectStoreRevision, Is.EqualTo(17));
                Assert.That(session.DefinitionStoreRevision, Is.EqualTo(19));
                var skill = session.QueryDefinition(
                    100,
                    new BattleDiagnosticDefinitionReference(
                        BattleDiagnosticDefinitionKind.Skill,
                        101));
                var trigger = session.QueryDefinition(
                    101,
                    new BattleDiagnosticDefinitionReference(
                        BattleDiagnosticDefinitionKind.Trigger,
                        101));
                Assert.That(skill.Items.Single().DisplayName, Is.EqualTo("Fire Strike"));
                Assert.That(trigger.Items.Single().DisplayName, Is.EqualTo("On Fire Strike"));
            }
        }

        [Test]
        public void OfflineSession_QueryEvents_AppliesFilterPagingAndFixedRevision()
        {
            using (var session = new BattleDiagnosticOfflineSession(CreateSnapshot()))
            {
                var filter = new BattleDiagnosticFilter(
                    new BattleDiagnosticFrameFilter(Frame, Frame),
                    BattleDiagnosticEventChannel.DamageAndHeal,
                    actorId: 2,
                    actorRelation: BattleDiagnosticActorRelation.Target,
                    failuresOnly: true,
                    searchText: "fire strike");
                var filtered = session.QueryEvents(new BattleDiagnosticEventQuery(
                    1,
                    filter,
                    new BattleDiagnosticPageRequest(0, 0, 10)));

                Assert.That(filtered.Status.Phase, Is.EqualTo(BattleDiagnosticQueryPhase.Ready));
                Assert.That(filtered.Items.Count, Is.EqualTo(1));
                Assert.That(filtered.Items[0].Sequence, Is.EqualTo(1));

                var firstPage = session.QueryEvents(new BattleDiagnosticEventQuery(
                    2,
                    BattleDiagnosticFilter.Default,
                    new BattleDiagnosticPageRequest(0, 0, 1)));
                Assert.That(firstPage.Items.Count, Is.EqualTo(1));
                Assert.That(firstPage.Status.HasMore, Is.True);

                var stale = session.QueryEvents(new BattleDiagnosticEventQuery(
                    3,
                    BattleDiagnosticFilter.Default,
                    new BattleDiagnosticPageRequest(EventRevision + 1, 0, 1)));
                Assert.That(stale.Status.Phase, Is.EqualTo(BattleDiagnosticQueryPhase.Unavailable));
                Assert.That(stale.Status.Availability, Is.EqualTo(BattleDiagnosticDataAvailability.Evicted));
            }
        }

        [Test]
        public void OfflineSession_QueryEvents_AppliesTriggerAnalysisFiltersAndSearch()
        {
            using (var session = new BattleDiagnosticOfflineSession(CreateSnapshot()))
            {
                var filter = BattleDiagnosticFilter.Default
                    .WithTriggerAnalysis(
                        BattleDiagnosticTriggerAnalysisStage.Conditions,
                        BattleDiagnosticTriggerAnalysisResult.Failed,
                        contextKind: 2,
                        originKind: 3)
                    .WithSearchText("missingMana");

                var filtered = session.QueryEvents(new BattleDiagnosticEventQuery(
                    10,
                    filter,
                    new BattleDiagnosticPageRequest(0, 0, 10)));

                Assert.That(filtered.Status.Phase, Is.EqualTo(BattleDiagnosticQueryPhase.Ready));
                Assert.That(filtered.Items.Select(item => item.Sequence), Is.EqualTo(new long[] { 3, 6 }));
            }
        }

        [Test]
        public void OfflineSession_QueryLatestTracks_HandlesLatestFrameAndMissingActor()
        {
            using (var session = new BattleDiagnosticOfflineSession(CreateSnapshot()))
            {
                var world = session.QueryWorld(1, 0);
                var actors = session.QueryActors(2, Frame);
                var attributes = session.QueryActorAttributes(3, 0, 1);
                var modifiers = session.QueryActorAttributeModifiers(4, Frame, 1);
                var buffs = session.QueryActorBuffs(5, 0, 1);
                var tags = session.QueryActorTags(6, 0, 1);
                var effects = session.QueryActorEffects(7, 0, 1);
                var wrongFrame = session.QueryActorBuffs(8, Frame - 1, 1);
                var missingActor = session.QueryActorTags(9, Frame, 99);

                Assert.That(world.Items.Single().Frame, Is.EqualTo(Frame));
                Assert.That(actors.Items.Count, Is.EqualTo(2));
                Assert.That(attributes.Items.Single().Name, Is.EqualTo("Attack"));
                Assert.That(modifiers.Items.Single().Magnitude, Is.EqualTo(5f));
                Assert.That(modifiers.Items.Single().HasExplanation, Is.True);
                Assert.That(modifiers.Items.Single().CapturedValue, Is.EqualTo(4.75f));
                Assert.That(modifiers.Items.Single().Explanation, Is.EqualTo("Captured on buff apply"));
                Assert.That(buffs.Items.Single().Name, Is.EqualTo("Power"));
                Assert.That(tags.Items.Single().Name, Is.EqualTo("Empowered"));
                Assert.That(effects.Items.Single().InstanceId, Is.EqualTo(501));
                Assert.That(wrongFrame.Status.Availability, Is.EqualTo(BattleDiagnosticDataAvailability.NotCaptured));
                Assert.That(missingActor.Status.Availability, Is.EqualTo(BattleDiagnosticDataAvailability.NotCaptured));
            }
        }

        [Test]
        public void OfflineSession_QueryTrace_ReportsReadyOrPartialFromSnapshotStability()
        {
            using (var stable = new BattleDiagnosticOfflineSession(CreateSnapshot()))
            using (var unstable = new BattleDiagnosticOfflineSession(CreateSnapshot(traceStable: false)))
            {
                var ready = stable.QueryTrace(1, 900);
                var partial = unstable.QueryTrace(2, 900);
                var empty = stable.QueryTrace(3, 999);

                Assert.That(ready.Status.Phase, Is.EqualTo(BattleDiagnosticQueryPhase.Ready));
                Assert.That(ready.Items.Count, Is.EqualTo(2));
                Assert.That(partial.Status.Phase, Is.EqualTo(BattleDiagnosticQueryPhase.Partial));
                Assert.That(partial.Status.Availability, Is.EqualTo(BattleDiagnosticDataAvailability.Truncated));
                Assert.That(empty.Status.Phase, Is.EqualTo(BattleDiagnosticQueryPhase.Empty));
            }
        }

        private static string InsertObjectProperty(
            string json,
            string objectPropertyName,
            string serializedProperty)
        {
            var searchStart = 0;
            if (!string.IsNullOrEmpty(objectPropertyName))
            {
                var propertyToken = "\"" + objectPropertyName + "\"";
                var propertyIndex = json.IndexOf(propertyToken, StringComparison.Ordinal);
                Assert.That(propertyIndex, Is.GreaterThanOrEqualTo(0),
                    "Expected JSON object property was not found: " + objectPropertyName);
                searchStart = propertyIndex + propertyToken.Length;
            }

            var objectStart = json.IndexOf('{', searchStart);
            Assert.That(objectStart, Is.GreaterThanOrEqualTo(0),
                "Expected JSON object opening brace was not found.");
            return json.Insert(objectStart + 1, serializedProperty + ",");
        }

        private AbilityKitAnalysisArtifact CreateArtifact(BattleDiagnosticSessionSnapshot snapshot)
        {
            return MobaBattleDiagnosticArtifactCodec.Attach(new AbilityKitAnalysisArtifact(), snapshot);
        }

        private string Export(BattleDiagnosticSessionSnapshot snapshot)
        {
            return MobaBattleDiagnosticArtifactCodec.ExportToString(CreateArtifact(snapshot));
        }

        [Test]
        public void OfflineRelations_RoundTripTypesAndKeepReusedIdsSeparate()
        {
            var records = new[]
            {
                ActorRecord(1, 2, BattleDiagnosticActorKind.Minion, 201, 20, 60),
                ActorRecord(1, 3, BattleDiagnosticActorKind.Hero, 101, 60, -1),
                new BattleDiagnosticRuntimeObject(BattleDiagnosticRuntimeObjectKind.Projectile, 1, 2,
                    BattleDiagnosticDefinitionKind.Projectile, 901, 0, 2, 1, 2, 40, 50, 101, 103,
                    BattleDiagnosticRuntimeObjectState.Ended, 0, "Projectile"),
                new BattleDiagnosticRuntimeObject(BattleDiagnosticRuntimeObjectKind.Actor, 3, 1,
                    BattleDiagnosticDefinitionKind.Actor, 301, 3, 0, 0, 0, -1, -1, 0, 0,
                    BattleDiagnosticRuntimeObjectState.Active, 0, "Backfilled",
                    BattleDiagnosticRuntimeObjectDiscoveryKind.ActiveBackfill, 100)
            };
            var source = CreateSnapshot(objects: new BattleDiagnosticObjectCatalogSnapshot(_scope, 20, false, records));
            var snapshot = MobaBattleDiagnosticArtifactCodec.ImportSnapshot(
                MobaBattleDiagnosticArtifactCodec.ExportSnapshotToString(source));
            using var session = new BattleDiagnosticOfflineSession(snapshot);

            var oldActor = new BattleDiagnosticRuntimeObjectReference(BattleDiagnosticRuntimeObjectKind.Actor, 1, 2);
            var historical = session.ResolveRelation(_scope, in oldActor, Frame);
            Assert.That(historical.CatalogEntry.Value.ActorKind, Is.EqualTo(BattleDiagnosticActorKind.Minion));
            Assert.That(historical.CatalogEntry.Value.DefinitionId, Is.EqualTo(201));
            Assert.That(historical.ActorSnapshot, Is.Null, "an exact lifetime ref is not a snapshot of a later generation");
            Assert.That(BattleDebugOfflineRelations.Caption(session, _scope, in oldActor, Frame), Is.EqualTo("小兵 配置201 #1"));

            var newActor = snapshot.Trace.Nodes[0].SourceObject;
            var current = session.ResolveRelation(_scope, in newActor, Frame);
            Assert.That(current.ActorSnapshot.Value.Generation, Is.EqualTo(3));
            Assert.That(current.ActorSnapshot.Value.Health, Is.EqualTo(90f));
            var actor = current.ActorSnapshot.Value;
            Assert.That(BattleDebugOfflineRelations.Caption(session, _scope, in newActor, Frame), Does.Contain(actor.DisplayName));
            Assert.That(BattleDebugOfflineRelations.Caption(session, _scope, in newActor, Frame), Does.Contain("英雄"));
            Assert.That(session.ResolveRelation(_scope, in newActor, Frame - 1).ActorSnapshot, Is.Null);

            var bare = new BattleDiagnosticRuntimeObjectReference(BattleDiagnosticRuntimeObjectKind.Actor, 1, 0);
            Assert.That(session.ResolveRelation(_scope, in bare, 60).IsAmbiguous, Is.True);
            Assert.That(BattleDebugOfflineRelations.Caption(session, _scope, in bare, 60), Is.EqualTo("#1（代次不明）"));
            Assert.That(BattleDebugOfflineRelations.Caption(session, _scope, in bare, -1), Is.EqualTo("#1（仅引用）"));
            Assert.That(session.ResolveRelation(_scope, in bare, 40).CatalogEntry.Value.Generation, Is.EqualTo(2));
            Assert.That(session.ResolveRelation(_scope, in bare, -1).CatalogEntry, Is.Null);
            var other = new BattleDiagnosticSessionScope("other-session", _scope.WorldId, _scope.WorldEpoch);
            Assert.That(session.ResolveRelation(other, in oldActor, 40).CatalogEntry, Is.Null);

            var projectile = records[2].Reference;
            var subject = session.ResolveRelation(_scope, in projectile, 40).CatalogEntry.Value;
            Assert.That((subject.SourceActorId, subject.OwnerActorId, subject.TargetActorId), Is.EqualTo((1L, 2L, 2L)));
            Assert.That(BattleDebugOfflineRelations.ObjectRoute(session, in subject), Does.StartWith("来源：小兵 配置201 #1"));
            Assert.That(BattleDebugOfflineRelations.ObjectRoute(session, in subject), Does.Contain("所有者："));
            Assert.That(subject.ContextId, Is.EqualTo(103));
            var backfilled = new BattleDiagnosticRuntimeObjectReference(BattleDiagnosticRuntimeObjectKind.Actor, 3, 0);
            Assert.That(session.ResolveRelation(_scope, in backfilled, 99).CatalogEntry, Is.Null);
            Assert.That(session.ResolveRelation(_scope, in backfilled, 100).CatalogEntry, Is.Not.Null);
        }

        private static BattleDiagnosticRuntimeObject ActorRecord(long id, int generation, BattleDiagnosticActorKind kind,
            int config, int firstFrame, int lastFrame)
        {
            return new BattleDiagnosticRuntimeObject(BattleDiagnosticRuntimeObjectKind.Actor, id, generation,
                BattleDiagnosticDefinitionKind.Actor, config, id, 0, 0, 0, firstFrame, lastFrame, 0, 0,
                lastFrame < 0 ? BattleDiagnosticRuntimeObjectState.Active : BattleDiagnosticRuntimeObjectState.Ended,
                0, string.Empty, actorKind: kind);
        }

        [Test]
        public void OfflineInvestigation_UsesFrameOrderAndRetainedContextInsteadOfGuessingByFrame()
        {
            using var source = new BattleDebugDiagnosticSource();
            source.Open(Export(CreateSnapshot()), "investigate.json");
            var model = source.CreateInvestigation();
            Assert.That(model.InitialFilter, Is.EqualTo(BattleOfflineInvestigation.Filter.Focus));
            var all = model.Find(0, BattleOfflineInvestigation.Filter.All, string.Empty);
            Assert.That(all.Select(item => item.Frame), Is.Ordered);
            var named = model.Find(900, BattleOfflineInvestigation.Filter.Attention, "Mage F120 生命值");
            Assert.That(named.Single().Event.Value.Sequence, Is.EqualTo(1));
            Assert.That(named.Single().LinkedContextId, Is.EqualTo(901));
            Assert.That(named.Single().Source, Does.Contain("Mage"));
            Assert.That(named.Single().Target, Does.Contain("Target"));
            var clues = model.Find(900, BattleOfflineInvestigation.Filter.Attention, string.Empty);
            Assert.That(clues.Single(item => item.Event?.Sequence == 3).LinkedContextId, Is.EqualTo(900),
                "missing child falls back to the retained chain, not another child at the same frame");
            Assert.That(clues.Any(item => item.Event?.Sequence == 6), Is.False);
            Assert.That(all.Single(item => item.Event?.Sequence == 6).LinkedContextId, Is.Zero);
            Assert.That(model.Find(900, BattleOfflineInvestigation.Filter.Impact, string.Empty).Single().Event.Value.Sequence, Is.EqualTo(5));
        }

        [Test]
        public void AnalysisPresentation_DistinguishesMissingVerdictAndPrioritizesResultsNeedingReview()
        {
            Assert.That(BattleAnalysisVisuals.Verdict(null), Is.EqualTo("未提供验收结果"));
            Assert.That(BattleAnalysisVisuals.Verdict("no-assertions"), Is.EqualTo("无断言"));
            Assert.That(BattleAnalysisVisuals.StatusTone("unknown"), Is.EqualTo(BattleAnalysisVisuals.Tone.Neutral));
            var priorities = new[]
            {
                BattleAnalysisVisuals.ResultPriority("error", false),
                BattleAnalysisVisuals.ResultPriority("failed", true),
                BattleAnalysisVisuals.ResultPriority("passed", false),
                BattleAnalysisVisuals.ResultPriority("passed", true)
            };
            Assert.That(priorities, Is.EqualTo(new[] { 0, 1, 2, 3 }));
        }

        [Test]
        public void OfflineTraceNodeInspector_DoesNotPresentAnOpenRecordAsLiveOrInventAFinishFrame()
        {
            var open = new BattleDiagnosticTraceNodeSummary(_scope, 900, 900, 0, Frame,
                BattleDiagnosticFrames.Invalid, BattleDiagnosticTraceNodeState.Active);
            var closed = new BattleDiagnosticTraceNodeSummary(_scope, 900, 901, 900, Frame, Frame,
                BattleDiagnosticTraceNodeState.Failed, endReason: "engine-specific reason");
            Assert.That(BattleDebugOfflineTraceNodeInspector.FormatState(in open), Is.EqualTo("未记录结束状态"));
            Assert.That(BattleDebugOfflineTraceNodeInspector.FormatFrames(in open), Is.EqualTo("F120 起 · 未记录结束帧"));
            Assert.That(BattleDebugOfflineTraceNodeInspector.FormatFrames(in closed), Is.EqualTo("F120 · 同帧"));
            Assert.That(BattleDebugOfflineTraceNodeInspector.FormatState(in closed), Does.Not.Contain(closed.EndReason));
        }

        [Test]
        public void OfflineTraceNodeInspector_ParentShortcutRequiresExactRetainedParentInSameChain()
        {
            var parent = new BattleDiagnosticTraceNodeSummary(_scope, 900, 900, 0, Frame, Frame, BattleDiagnosticTraceNodeState.Ended);
            var child = new BattleDiagnosticTraceNodeSummary(_scope, 900, 901, 900, Frame, Frame, BattleDiagnosticTraceNodeState.Ended);
            var otherChain = new BattleDiagnosticTraceNodeSummary(_scope, 999, 900, 0, Frame, Frame, BattleDiagnosticTraceNodeState.Ended);
            Assert.That(BattleDebugOfflineTraceNodeInspector.IsRetainedParent(new[] { parent, child }, in child), Is.True);
            Assert.That(BattleDebugOfflineTraceNodeInspector.IsRetainedParent(new[] { child }, in child), Is.False);
            Assert.That(BattleDebugOfflineTraceNodeInspector.IsRetainedParent(new[] { otherChain, child }, in child), Is.False);
        }

        [Test]
        public void OfflineInvestigation_FocusShowsCommittedResultsAndKeepsProcessSearchable()
        {
            var committed = new BattleDiagnosticDamageCalculationPayload(BattleDiagnosticDamageStage.Completed,
                80L << 32, 80L << 32, 75L << 32, 15L << 32, 60L << 32, 42L << 32);
            var rejected = new BattleDiagnosticDamageCalculationPayload(BattleDiagnosticDamageStage.ShieldCommitRejected,
                80L << 32, 80L << 32, 75L << 32, 15L << 32, 60L << 32, 0);
            var interrupted = new BattleDiagnosticSkillExecutionPayload(801, BattleDiagnosticSkillExecutionStage.CastInterrupted,
                2, 1, 1, endReason: 2);
            var events = new[]
            {
                new BattleDiagnosticEvent(_scope, Frame, 1, 1, BattleDiagnosticEventKind.Damage, BattleDiagnosticEventChannel.DamageAndHeal,
                    BattleDiagnosticEventOutcome.Succeeded, 1, 2, 101, summary: "raw-damage-marker",
                    payload: BattleDiagnosticEventPayload.FromDamageCalculation(in committed), definitionKind: BattleDiagnosticDefinitionKind.Skill),
                new BattleDiagnosticEvent(_scope, Frame, 2, 2, BattleDiagnosticEventKind.Damage, BattleDiagnosticEventChannel.DamageAndHeal,
                    BattleDiagnosticEventOutcome.Failed, 1, 2, 101,
                    payload: BattleDiagnosticEventPayload.FromDamageCalculation(in rejected), definitionKind: BattleDiagnosticDefinitionKind.Skill),
                new BattleDiagnosticEvent(_scope, Frame, 3, 3, BattleDiagnosticEventKind.Sync, BattleDiagnosticEventChannel.Skill,
                    BattleDiagnosticEventOutcome.Succeeded, summary: "process-marker"),
                new BattleDiagnosticEvent(_scope, Frame, 4, 4, BattleDiagnosticEventKind.SkillRuntimeEnded, BattleDiagnosticEventChannel.Skill,
                    BattleDiagnosticEventOutcome.Interrupted, 1, 2, 101,
                    payload: BattleDiagnosticEventPayload.FromSkillExecution(in interrupted), definitionKind: BattleDiagnosticDefinitionKind.Skill)
            };
            var snapshot = InvestigationSnapshot(events);
            using var session = new BattleDiagnosticOfflineSession(snapshot);
            var model = new BattleOfflineInvestigation(snapshot, session);
            var focus = model.Find(0, BattleOfflineInvestigation.Filter.Focus, string.Empty);
            Assert.That(focus.Select(clue => clue.Event.Value.Sequence), Is.EqualTo(new[] { 1L, 2L, 4L }));
            Assert.That(focus[0].Detail, Is.EqualTo("实际扣血 42 · 护盾吸收 15"));
            Assert.That(focus[0].Title, Is.EqualTo("伤害 · Fire Strike"));
            Assert.That(focus[0].Route, Is.EqualTo("Mage（英雄） → Target（英雄）"));
            Assert.That(focus[0].Technical, Does.Contain("#1").And.Contain("101"));
            Assert.That(model.Find(0, BattleOfflineInvestigation.Filter.Focus, "Fire #1 101 raw-damage-marker").Single(), Is.SameAs(focus[0]));
            Assert.That(focus[1].Detail, Is.EqualTo("护盾变更未获提交"));
            Assert.That(focus[2].Detail, Is.EqualTo("结束原因：已取消"));
            Assert.That(model.Find(0, BattleOfflineInvestigation.Filter.All, "process-marker").Single().Event.Value.Sequence, Is.EqualTo(3));
            var state = new BattleOfflineInvestigationBrowseState();
            state.Reset(model);
            Assert.That(state.Count(BattleOfflineInvestigation.Filter.Focus), Is.EqualTo(3));
            Assert.That(state.Count(BattleOfflineInvestigation.Filter.All), Is.EqualTo(4));
        }

        [Test]
        public void OfflineInvestigation_DistinguishesSharedNamesAndDoesNotUseEndStateForEarlierEvents()
        {
            var objects = new[]
            {
                new BattleDiagnosticRuntimeObject(BattleDiagnosticRuntimeObjectKind.Actor, 11, 2,
                    BattleDiagnosticDefinitionKind.Actor, 101, 11, 0, 0, 0, 0, -1, 0, 0,
                    BattleDiagnosticRuntimeObjectState.Active, 0, "Mage", actorKind: BattleDiagnosticActorKind.Hero),
                new BattleDiagnosticRuntimeObject(BattleDiagnosticRuntimeObjectKind.Projectile, 55, 1,
                    BattleDiagnosticDefinitionKind.Projectile, 701, 0, 1, 1, 2, 0, -1, 0, 0,
                    BattleDiagnosticRuntimeObjectState.Active, 0, "烈焰弹")
            };
            var events = new[]
            {
                new BattleDiagnosticEvent(_scope, Frame - 1, 1, 1, BattleDiagnosticEventKind.ProjectileHit,
                    BattleDiagnosticEventChannel.TemporaryEntity, BattleDiagnosticEventOutcome.Succeeded, 1, 2,
                    subjectObjectKind: BattleDiagnosticRuntimeObjectKind.Projectile, subjectRuntimeId: 55, subjectGeneration: 1),
                new BattleDiagnosticEvent(_scope, Frame, 2, 2, BattleDiagnosticEventKind.ProjectileHit,
                    BattleDiagnosticEventChannel.TemporaryEntity, BattleDiagnosticEventOutcome.Succeeded, 1, 11,
                    subjectObjectKind: BattleDiagnosticRuntimeObjectKind.Projectile, subjectRuntimeId: 55, subjectGeneration: 1)
            };
            var snapshot = InvestigationSnapshot(events, new BattleDiagnosticObjectCatalogSnapshot(_scope, 20, false, objects));
            using var session = new BattleDiagnosticOfflineSession(snapshot);
            var model = new BattleOfflineInvestigation(snapshot, session);
            var clues = model.Find(0, BattleOfflineInvestigation.Filter.Focus, "烈焰弹 #55");
            Assert.That(clues.Length, Is.EqualTo(2));
            Assert.That(clues[0].Source, Does.Contain("仅引用").And.Not.Contain("Mage"));
            Assert.That(clues[1].Source, Is.EqualTo("Mage（英雄） #1:3"));
            Assert.That(clues[1].Target, Is.EqualTo("Mage（英雄） #11:2"));
            Assert.That(clues[1].Object, Is.EqualTo("烈焰弹（投射物）"));
            Assert.That(clues[1].Detail, Is.EqualTo("已命中 · 伤害另见结算记录"));
        }

        [Test]
        public void OfflineEffectDetails_ReadsArchivedConfigurationAndUsesSameFrameTargetNames()
        {
            var reference = new BattleDiagnosticDefinitionReference(BattleDiagnosticDefinitionKind.Buff, 301);
            var definition = new BattleDiagnosticDefinition(in reference, "灼烧", "archive", "hash", "moba.buffs",
                BattleDiagnosticDefinitionResolution.Resolved, new[]
                {
                    BattleDiagnosticDefinitionMetadataEntry.Integer("durationMs", 4000),
                    BattleDiagnosticDefinitionMetadataEntry.Integer("intervalMs", 1000),
                    BattleDiagnosticDefinitionMetadataEntry.Integer("maxStacks", 3),
                    BattleDiagnosticDefinitionMetadataEntry.Integer("stackingPolicy", 2)
                });
            var snapshot = InvestigationSnapshot(Array.Empty<BattleDiagnosticEvent>(), definitions:
                new BattleDiagnosticDefinitionCatalogSnapshot(_scope, 19, new[] { definition }));
            using var session = new BattleDiagnosticOfflineSession(snapshot);
            var ev = new BattleDiagnosticEvent(_scope, Frame, 1, 1, BattleDiagnosticEventKind.BuffAdded,
                BattleDiagnosticEventChannel.Buff, BattleDiagnosticEventOutcome.Succeeded, 1, 2, 301);
            var details = BattleOfflineEffectDetails.Read(session, in ev);
            Assert.That(details.Target, Is.EqualTo("Target（英雄）"));
            Assert.That(details.Title, Does.Contain("灼烧").And.Not.Contain("301"));
            Assert.That(details.Configuration, Is.EqualTo(new[] { ("持续", "4 秒"), ("触发间隔", "1 秒"), ("叠层上限", "3 层") }));
            var older = new BattleDiagnosticEvent(_scope, Frame - 1, 2, 2, BattleDiagnosticEventKind.BuffAdded,
                BattleDiagnosticEventChannel.Buff, BattleDiagnosticEventOutcome.Succeeded, 1, 2, 999);
            var missing = BattleOfflineEffectDetails.Read(session, in older);
            Assert.That(missing.Target, Does.Contain("仅引用").And.Not.Contain("Target"));
            Assert.That(missing.Configuration, Is.Empty);
            Assert.That(missing.ParameterAvailability, Does.Contain("未留存"));
        }

        [Test]
        public void OfflineEffectDetails_SeparatesRequestedValuesFromActualCommitsAndResolvesRecipients()
        {
            var snapshot = CreateSnapshot();
            using var session = new BattleDiagnosticOfflineSession(snapshot);
            var facts = new BattleDiagnosticActionExecutionFacts(BattleDiagnosticDataAvailability.Available,
                frame: Frame, hasAfter: true, endFrame: Frame, commitsComplete: true, commits: new[]
                {
                    new BattleDiagnosticActionHealthCommit(0, 1, 2, 0, 0, 0, 100, 30, 100, 70, 100, 901)
                });
            var node = new BattleDiagnosticTraceNodeSummary(_scope, 900, 901, 900, Frame, Frame,
                BattleDiagnosticTraceNodeState.Ended, actorId: 1, targetActorId: 1, kind: "EffectAction", actionFacts: facts);
            var action = BattleOfflineEffectDetails.Read(session, in node);
            Assert.That(action.Target, Is.EqualTo("Mage（英雄）"));
            Assert.That(action.Execution.Single().Value, Is.EqualTo("Target（英雄） · 实际值 30 · 生命值 100 → 70"));

            var rejected = snapshot.Events.Events.Single(item => item.Sequence == 1);
            var result = BattleOfflineEffectDetails.Read(session, in rejected);
            Assert.That(result.Execution, Does.Contain(("伤害结算", "生命值变更未获提交")));
            Assert.That(result.Execution.Any(row => row.Label == "实际扣血" || row.Label == "护盾吸收"), Is.False);
        }

        [Test]
        public void OfflineEffectDetails_TargetSearchNamesTheSelectedActors()
        {
            using var session = new BattleDiagnosticOfflineSession(CreateSnapshot());
            var selection = new BattleDiagnosticTargetSearchPayload(1, 0, 3, 2, 2, "2,1", "");
            var ev = new BattleDiagnosticEvent(_scope, Frame, 1, 1, BattleDiagnosticEventKind.TargetSearch,
                BattleDiagnosticEventChannel.Targeting, BattleDiagnosticEventOutcome.Succeeded,
                payload: BattleDiagnosticEventPayload.FromTargetSearch(in selection));
            Assert.That(BattleOfflineEffectDetails.Read(session, in ev).Target, Is.EqualTo("Target（英雄）、Mage（英雄）"));
        }

        [Test]
        public void OfflineObjectIndex_SeparatesConfirmedCreationsFromSameChainAndReusedActors()
        {
            var source = ActorRecord(21, 1, BattleDiagnosticActorKind.Hero, 31, 1, 35);
            var reused = ActorRecord(21, 2, BattleDiagnosticActorKind.Minion, 35, 35, -1);
            var proxy = ActorRecord(22, 1, BattleDiagnosticActorKind.Projectile, 44, 30, 34);
            var projectile = new BattleDiagnosticRuntimeObject(BattleDiagnosticRuntimeObjectKind.Projectile, 80, 1,
                BattleDiagnosticDefinitionKind.Projectile, 44, 22, 21, 21, 0, 30, 34, 101, 102,
                BattleDiagnosticRuntimeObjectState.Ended, 0, "火球");
            var area = new BattleDiagnosticRuntimeObject(BattleDiagnosticRuntimeObjectKind.Area, 81, 1,
                BattleDiagnosticDefinitionKind.Area, 48, 0, 21, 22, 0, 32, -1, 101, 104,
                BattleDiagnosticRuntimeObjectState.Active, 0, "火区");
            var sameChainOnly = new BattleDiagnosticRuntimeObject(BattleDiagnosticRuntimeObjectKind.Projectile, 82, 1,
                BattleDiagnosticDefinitionKind.Projectile, 49, 0, 0, 21, 0, 35, -1, 101, 108,
                BattleDiagnosticRuntimeObjectState.Active, 0, "同根对象");
            BattleDiagnosticEvent Spawn(int frame, long sequence, long actorId, BattleDiagnosticEventKind kind,
                BattleDiagnosticRuntimeObject subject) => new BattleDiagnosticEvent(_scope, frame, sequence, sequence, kind,
                    BattleDiagnosticEventChannel.TemporaryEntity, BattleDiagnosticEventOutcome.Succeeded, sourceActorId: actorId,
                    subjectObjectKind: subject.Kind, subjectRuntimeId: subject.RuntimeId, subjectGeneration: subject.Generation);
            var events = new[]
            {
                Spawn(30, 1, 21, BattleDiagnosticEventKind.ProjectileSpawned, projectile),
                Spawn(32, 2, 22, BattleDiagnosticEventKind.AreaSpawned, area),
                Spawn(35, 3, 21, BattleDiagnosticEventKind.ProjectileSpawned, sameChainOnly)
            };
            var snapshot = InvestigationSnapshot(events, new BattleDiagnosticObjectCatalogSnapshot(_scope, 20, false,
                new[] { source, reused, proxy, projectile, area, sameChainOnly }));
            using var session = new BattleDiagnosticOfflineSession(snapshot);
            var index = new BattleOfflineObjectIndex(snapshot, session);

            Assert.That(index.CreatedBy(in source).Count, Is.EqualTo(1));
            Assert.That(index.CreatedBy(in reused), Is.Empty);
            Assert.That(index.CreatedBy(in projectile).Count, Is.EqualTo(1));
            Assert.That(index.CreatedBy(in projectile)[0].SubjectObject, Is.EqualTo(area.Reference));
            Assert.That(index.Chain(in projectile).Count, Is.EqualTo(3));
            Assert.That(index.Representations(in proxy)[0].Reference, Is.EqualTo(projectile.Reference));
            Assert.That(index.Find(new BattleDiagnosticRuntimeObjectFilter(BattleDiagnosticRuntimeObjectKind.Projectile),
                "火球 80:1 英雄")[0].Reference, Is.EqualTo(projectile.Reference));
        }

        [Test]
        public void OfflineObjectSelection_KeepsExactGenerationOutsideListAndRestoresHistory()
        {
            var oldActor = ActorRecord(21, 1, BattleDiagnosticActorKind.Hero, 31, 1, 35);
            var newActor = ActorRecord(21, 2, BattleDiagnosticActorKind.Minion, 35, 35, -1);
            var snapshot = InvestigationSnapshot(Array.Empty<BattleDiagnosticEvent>(),
                new BattleDiagnosticObjectCatalogSnapshot(_scope, 20, false, new[] { oldActor, newActor }));
            using var session = new BattleDiagnosticOfflineSession(snapshot);
            var vm = new BattleDebugRuntimeObjectsViewModel { Kind = BattleDiagnosticRuntimeObjectKind.Projectile };
            var state = new BattleDiagnosticWorkspaceState();
            state.AttachSession(_scope, Frame);
            state.Select(BattleDebugNavigation.CreateObjectSelection(_scope, oldActor.Reference, 30));
            state.Select(BattleDebugNavigation.CreateObjectSelection(_scope, newActor.Reference, 40));
            Assert.That(state.GoBack(), Is.True);
            Assert.That(BattleDebugNavigation.ObjectReference(state.Selection), Is.EqualTo(oldActor.Reference));
            Assert.That(vm.FocusOfflineSelection(session, state.Selection), Is.True);
            vm.RefreshIfNeeded(session);
            Assert.That(vm.SelectedIndex, Is.EqualTo(-1));
            Assert.That(vm.Selected.Value.Reference, Is.EqualTo(oldActor.Reference));
            Assert.That(state.FrameCursor.Frame, Is.EqualTo(30));
            Assert.That(state.GoForward(), Is.True);
            Assert.That(vm.FocusOfflineSelection(session, state.Selection), Is.True);
            Assert.That(vm.Selected.Value.Reference, Is.EqualTo(newActor.Reference));
        }

        [Test]
        public void OfflineTraceSequence_KeepsDenseFrameOrderAcrossRootsAndFilter()
        {
            const int count = 237;
            var events = new BattleDiagnosticEvent[count + 2];
            var trigger = new BattleDiagnosticTriggerAnalysisPayload(14, 1, 2,
                BattleDiagnosticTriggerAnalysisStage.Execution, BattleDiagnosticTriggerAnalysisResult.Passed, 0);
            var payload = BattleDiagnosticEventPayload.FromTriggerAnalysis(in trigger);
            var aggregate = new BattleDiagnosticTriggerAnalysisAggregatePayload(14, 1, 2,
                BattleDiagnosticTriggerAnalysisStage.Execution, BattleDiagnosticTriggerAnalysisResult.Passed, 0,
                100, Frame - 2, Frame, 401, 401, 400, 400);
            var summary = BattleDiagnosticEventPayload.FromTriggerAnalysisAggregate(in aggregate);
            for (var offset = 0; offset < count; offset++)
            {
                var sequence = offset + 2;
                var isTrigger = offset % 2 == 0;
                events[offset] = new BattleDiagnosticEvent(_scope, Frame, sequence, sequence,
                    isTrigger ? BattleDiagnosticEventKind.TriggerAnalysis : BattleDiagnosticEventKind.ProjectileHit,
                    isTrigger ? BattleDiagnosticEventChannel.Trigger : BattleDiagnosticEventChannel.TemporaryEntity,
                    BattleDiagnosticEventOutcome.Succeeded, rootContextId: isTrigger ? 400 : 500, contextId: isTrigger ? 401 : 501,
                    payloadVersion: isTrigger ? payload.SchemaVersion : 1, payload: isTrigger ? payload : default);
            }
            events[count] = new BattleDiagnosticEvent(_scope, Frame, count + 2, 1,
                BattleDiagnosticEventKind.TriggerAnalysisAggregate, BattleDiagnosticEventChannel.Trigger,
                BattleDiagnosticEventOutcome.Succeeded, rootContextId: 400, contextId: 401, payloadVersion: summary.SchemaVersion, payload: summary);
            events[count + 1] = new BattleDiagnosticEvent(_scope, Frame - 5, 1, 2, BattleDiagnosticEventKind.Damage,
                BattleDiagnosticEventChannel.DamageAndHeal, BattleDiagnosticEventOutcome.Succeeded);
            Array.Reverse(events);
            var model = new BattleOfflineTraceSequence(InvestigationSnapshot(events));
            var whole = model.Group(0, Frame).Events(false);
            var root = model.Group(400, Frame).Events(false);
            var triggers = model.Group(0, Frame).Events(true);

            Assert.That(model.Frames(0), Is.EqualTo(new[] { Frame - 5, Frame }));
            Assert.That(BattleOfflineTraceSequence.NearestFrameIndex(model.Frames(0), Frame - 1), Is.EqualTo(1));
            Assert.That(whole.Count, Is.EqualTo(count + 1));
            Assert.That(root.Count, Is.EqualTo(triggers.Count));
            Assert.That(root[0].FrameOrder, Is.EqualTo(1));
            Assert.That(root[1].FrameOrder, Is.EqualTo(3));
            Assert.That(root[root.Count - 1].FrameOrder, Is.EqualTo(count + 1));
            Assert.That(root[root.Count - 1].Event.Kind, Is.EqualTo(BattleDiagnosticEventKind.TriggerAnalysisAggregate));
        }

        [Test]
        public void OfflineTraceSequence_ResolvesOriginAndParentOnlyInsideRecordedTrace()
        {
            var snapshot = CreateSnapshot();
            var model = new BattleOfflineTraceSequence(snapshot);
            var node = snapshot.Trace.Nodes[1];
            Assert.That(model.TryGetNode(_scope, node.RootContextId, node.ContextId, out var recorded), Is.True);
            Assert.That(recorded, Is.EqualTo(node));
            Assert.That(model.TryGetNode(_scope, node.RootContextId, recorded.ParentContextId, out var parent), Is.True);
            Assert.That(parent.ContextId, Is.EqualTo(recorded.ParentContextId));
            Assert.That(model.TryGetNode(_scope, node.RootContextId + 100, node.ContextId, out _), Is.False);
            Assert.That(model.TryGetNode(new BattleDiagnosticSessionScope("other", "world", 1),
                node.RootContextId, node.ContextId, out _), Is.False);
        }

        private BattleDiagnosticSessionSnapshot InvestigationSnapshot(BattleDiagnosticEvent[] events,
            BattleDiagnosticObjectCatalogSnapshot objects = null, BattleDiagnosticDefinitionCatalogSnapshot definitions = null)
        {
            var snapshot = CreateSnapshot(objects: objects, includeTrace: false);
            var metrics = new BattleDiagnosticStoreMetrics(Math.Max(1, events.Length), events.Length, EventRevision, events.Length, 0, 0, true);
            return new BattleDiagnosticSessionSnapshot(snapshot.SessionInfo, snapshot.CapturedAtTimestamp,
                new BattleDiagnosticEventTrackSnapshot(EventRevision, in metrics, events), snapshot.State, snapshot.Trace,
                snapshot.Attributes, snapshot.Buffs, snapshot.Tags, snapshot.Effects, objects: objects, definitions: definitions ?? snapshot.Definitions);
        }

        [Test]
        public void OfflineInvestigation_KeepsEventsInspectableWithoutTraceAndResetsPerDocument()
        {
            using var source = new BattleDebugDiagnosticSource();
            source.Open(Export(CreateSnapshot(includeTrace: false, traceSupported: false)), "events-only.json");
            var model = source.CreateInvestigation();
            Assert.That(model.Roots, Is.Empty);
            var events = model.Find(0, BattleOfflineInvestigation.Filter.All, string.Empty);
            Assert.That(events.Length, Is.EqualTo(model.EventCount));
            Assert.That(events.All(item => item.Event.HasValue && item.LinkedContextId == 0), Is.True);
            Assert.That(model.RejectedEvents, Is.EqualTo(1));
            source.ReturnToLive();
            Assert.That(source.CreateInvestigation(), Is.Null);
        }

        [Test]
        public void OfflineInvestigation_BrowseRetainsMatchingSelectionAndCountsOtherCategories()
        {
            using var source = new BattleDebugDiagnosticSource();
            source.Open(Export(CreateSnapshot()), "investigate.json");
            var state = new BattleOfflineInvestigationBrowseState();
            state.Reset(source.CreateInvestigation());
            state.SetCriteria(1, "Mage F120", BattleOfflineInvestigation.Filter.All);
            Assert.That(state.Count(BattleOfflineInvestigation.Filter.Impact), Is.EqualTo(1));
            var index = state.Visible.ToList().FindIndex(item => item.Event?.Sequence == 4);
            Assert.That(state.Select(index), Is.True);
            var selected = state.Selected;
            state.SetCriteria(1, "Mage F120", BattleOfflineInvestigation.Filter.Attention);
            Assert.That(state.Selected, Is.SameAs(selected));
            state.SetCriteria(1, "不存在的线索", BattleOfflineInvestigation.Filter.Attention);
            Assert.That(state.Selected, Is.Null);
            Assert.That(state.Count(BattleOfflineInvestigation.Filter.All), Is.Zero);
            Assert.That(state.ChangePage(1), Is.False);
        }

        [Test]
        public void OfflineInvestigation_BrowseSelectionFollowsAcrossPageBoundaries()
        {
            var snapshot = CreateSnapshot();
            var pageSize = BattleOfflineInvestigationBrowseState.PageSize;
            var events = Enumerable.Range(1, pageSize * 2 + 1).Select(sequence => new BattleDiagnosticEvent(
                _scope, Frame, sequence, sequence, BattleDiagnosticEventKind.Warning, BattleDiagnosticEventChannel.Skill,
                BattleDiagnosticEventOutcome.None)).ToArray();
            var metrics = new BattleDiagnosticStoreMetrics(events.Length, events.Length, EventRevision, events.Length, 0, 0, true);
            var eventTrack = new BattleDiagnosticEventTrackSnapshot(EventRevision, in metrics, events);
            var eventSnapshot = new BattleDiagnosticSessionSnapshot(snapshot.SessionInfo, snapshot.CapturedAtTimestamp,
                eventTrack, snapshot.State, new BattleDiagnosticTraceTrackSnapshot(13, null, false, true),
                snapshot.Attributes, snapshot.Buffs, snapshot.Tags, snapshot.Effects);
            using var session = new BattleDiagnosticOfflineSession(eventSnapshot);
            var state = new BattleOfflineInvestigationBrowseState();
            state.Reset(new BattleOfflineInvestigation(eventSnapshot, session));
            Assert.That(state.PageCount, Is.EqualTo(3));
            Assert.That(state.Select(pageSize - 1), Is.True);
            Assert.That(state.Page, Is.Zero);
            Assert.That(state.Select(state.SelectedIndex + 1), Is.True);
            Assert.That(state.Page, Is.EqualTo(1));
            Assert.That(state.Selected.Event.Value.Sequence, Is.EqualTo(pageSize + 1));
            Assert.That(state.ChangePage(2), Is.True);
            Assert.That(state.SelectedIndex, Is.EqualTo(pageSize * 2));
            Assert.That(state.Select(state.SelectedIndex + 1), Is.False);
        }

        private BattleDiagnosticSessionSnapshot CreateSnapshot(bool traceStable = true,
            BattleDiagnosticObjectCatalogSnapshot objects = null, bool includeTrace = true, bool traceSupported = true,
            bool includeBackgroundTrace = false)
        {
            var info = new BattleDiagnosticSessionInfo(
                _scope,
                "Offline Battle",
                "build-42",
                1,
                TimeSpan.TicksPerSecond,
                BattleDiagnosticCapabilities.WorldState |
                BattleDiagnosticCapabilities.ActorState |
                BattleDiagnosticCapabilities.Events |
                (traceSupported ? BattleDiagnosticCapabilities.Trace : BattleDiagnosticCapabilities.None) |
                BattleDiagnosticCapabilities.ActorAttributes |
                BattleDiagnosticCapabilities.ActorBuffs |
                BattleDiagnosticCapabilities.ActorTags |
                BattleDiagnosticCapabilities.ActorEffects |
                (objects == null ? BattleDiagnosticCapabilities.None : BattleDiagnosticCapabilities.RuntimeObjects) |
                BattleDiagnosticCapabilities.FrameMetrics |
                BattleDiagnosticCapabilities.Definitions |
                BattleDiagnosticCapabilities.Export,
                BattleDiagnosticConnectionState.Connected,
                BattleDiagnosticCaptureState.Capturing);

            var syncData = new BattleDiagnosticSyncSnapshotReceivedPayload(Frame - 1, 0xAABBCCDDU);
            var syncPayload = BattleDiagnosticEventPayload.FromSyncSnapshotReceived(in syncData);
            var triggerData = new BattleDiagnosticTriggerAnalysisPayload(
                7001,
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
            var triggerPayload = BattleDiagnosticEventPayload.FromTriggerAnalysis(in triggerData);
            var triggerAggregateData = new BattleDiagnosticTriggerAnalysisAggregatePayload(
                7001,
                contextKind: 2,
                originKind: 3,
                BattleDiagnosticTriggerAnalysisStage.Conditions,
                BattleDiagnosticTriggerAnalysisResult.Failed,
                detailCode: 11,
                occurrenceCount: 59,
                firstFrame: Frame - 58,
                lastFrame: Frame,
                firstContextId: 904,
                lastContextId: 962,
                firstRootContextId: 900,
                lastRootContextId: 960,
                failureKey: "missingMana",
                sampleReason: "Missing mana for trigger.");
            var triggerAggregatePayload = BattleDiagnosticEventPayload.FromTriggerAnalysisAggregate(in triggerAggregateData);
            var failureData = new BattleDiagnosticSkillFailurePayload(
                slot: 2,
                source: "Cast",
                stage: "Preparation",
                code: "Cast.TargetOutOfRange",
                message: "Target is outside cast range.",
                commandId: 4401);
            var failurePayload = BattleDiagnosticEventPayload.FromSkillFailure(in failureData);
            var buffData = new BattleDiagnosticBuffLifecyclePayload(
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
            var buffPayload = BattleDiagnosticEventPayload.FromBuffLifecycle(in buffData);
            var damageData = new BattleDiagnosticDamageCalculationPayload(
                BattleDiagnosticDamageStage.HealthCommitRejected, 1L << 32, 2L << 32,
                3L << 32, 1L << 32, 2L << 32, 0L);
            var damagePayload = BattleDiagnosticEventPayload.FromDamageCalculation(in damageData);
            var inputData = new BattleDiagnosticInputCommandPayload(
                4401, Frame, "player-one", 17, true, 0, "Skill input accepted.", 2, 1, 2);
            var inputPayload = BattleDiagnosticEventPayload.FromInputCommand(in inputData);
            var searchData = new BattleDiagnosticTargetSearchPayload(
                4401, 2, 4, 2, 1, "2", "2:eligible:rank=1;3:rejected:team");
            var searchPayload = BattleDiagnosticEventPayload.FromTargetSearch(in searchData);
            var executionData = new BattleDiagnosticSkillExecutionPayload(
                4401, BattleDiagnosticSkillExecutionStage.EconomyCommitted,
                2, 3, 17, resourceType: 4,
                resourceAmountRaw: 10L << 32,
                resourceBeforeRaw: 100L << 32,
                resourceAfterRaw: 90L << 32,
                chargeCost: 1,
                cooldownMs: 800,
                sharedCooldownMs: 600,
                globalCooldownMs: 300,
                detail: "cast.release");
            var executionPayload = BattleDiagnosticEventPayload.FromSkillExecution(in executionData);
            var events = new[]
            {
                new BattleDiagnosticEvent(
                    _scope,
                    Frame,
                    1,
                    1000,
                    BattleDiagnosticEventKind.Damage,
                    BattleDiagnosticEventChannel.DamageAndHeal,
                    BattleDiagnosticEventOutcome.Failed,
                    sourceActorId: 1,
                    targetActorId: 2,
                    configId: 101,
                    rootContextId: 900,
                    contextId: 901,
                    skillRuntime: new BattleDiagnosticRuntimeHandle(700, 2),
                    attackId: 800,
                    summary: "Fire Strike failed",
                    payload: damagePayload),
                new BattleDiagnosticEvent(
                    _scope,
                    Frame,
                    2,
                    1010,
                    BattleDiagnosticEventKind.Sync,
                    BattleDiagnosticEventChannel.Sync,
                    BattleDiagnosticEventOutcome.Succeeded,
                    sourceActorId: 1,
                    payloadVersion: BattleDiagnosticSyncSnapshotReceivedPayload.CurrentSchemaVersion,
                    summary: "Snapshot received",
                    payload: syncPayload),
                new BattleDiagnosticEvent(
                    _scope,
                    Frame,
                    3,
                    1020,
                    BattleDiagnosticEventKind.TriggerAnalysis,
                    BattleDiagnosticEventChannel.Trigger,
                    BattleDiagnosticEventOutcome.Failed,
                    sourceActorId: 1,
                    targetActorId: 2,
                    configId: 7001,
                    rootContextId: 900,
                    contextId: 902,
                    payloadVersion: BattleDiagnosticTriggerAnalysisPayload.CurrentSchemaVersion,
                    summary: "Missing mana for trigger.",
                    payload: triggerPayload),
                new BattleDiagnosticEvent(
                    _scope,
                    Frame,
                    4,
                    1025,
                    BattleDiagnosticEventKind.SkillFailure,
                    BattleDiagnosticEventChannel.Skill,
                    BattleDiagnosticEventOutcome.Failed,
                    sourceActorId: 1,
                    targetActorId: 2,
                    configId: 101,
                    rootContextId: 900,
                    contextId: 900,
                    skillRuntime: new BattleDiagnosticRuntimeHandle(700, 2),
                    payloadVersion: BattleDiagnosticSkillFailurePayload.CurrentSchemaVersion,
                    summary: "Structured cast failure",
                    payload: failurePayload),
                new BattleDiagnosticEvent(
                    _scope,
                    Frame,
                    5,
                    1030,
                    BattleDiagnosticEventKind.BuffRemoved,
                    BattleDiagnosticEventChannel.Buff,
                    BattleDiagnosticEventOutcome.Succeeded,
                    sourceActorId: 1,
                    targetActorId: 2,
                    configId: 301,
                    rootContextId: 900,
                    contextId: 903,
                    skillRuntime: new BattleDiagnosticRuntimeHandle(700, 2),
                    payloadVersion: BattleDiagnosticBuffLifecyclePayload.CurrentSchemaVersion,
                    summary: "Buff removed",
                    payload: buffPayload),
                new BattleDiagnosticEvent(
                    _scope,
                    Frame,
                    6,
                    1035,
                    BattleDiagnosticEventKind.TriggerAnalysisAggregate,
                    BattleDiagnosticEventChannel.Trigger,
                    BattleDiagnosticEventOutcome.Failed,
                    sourceActorId: 1,
                    targetActorId: 2,
                    configId: 7001,
                    rootContextId: 960,
                    contextId: 962,
                    payloadVersion: BattleDiagnosticTriggerAnalysisAggregatePayload.CurrentSchemaVersion,
                    summary: "Repeated trigger condition miss.",
                    payload: triggerAggregatePayload),
                new BattleDiagnosticEvent(
                    _scope,
                    Frame,
                    7,
                    1040,
                    BattleDiagnosticEventKind.InputCommand,
                    BattleDiagnosticEventChannel.Input,
                    BattleDiagnosticEventOutcome.Succeeded,
                    sourceActorId: 1,
                    targetActorId: 2,
                    configId: 101,
                    rootContextId: 900,
                    contextId: 900,
                    skillRuntime: new BattleDiagnosticRuntimeHandle(700, 2),
                    payloadVersion: BattleDiagnosticInputCommandPayload.CurrentSchemaVersion,
                    summary: "Skill input accepted",
                    payload: inputPayload),
                new BattleDiagnosticEvent(
                    _scope,
                    Frame,
                    8,
                    1045,
                    BattleDiagnosticEventKind.TargetSearch,
                    BattleDiagnosticEventChannel.Targeting,
                    BattleDiagnosticEventOutcome.Succeeded,
                    sourceActorId: 1,
                    targetActorId: 2,
                    configId: 101,
                    rootContextId: 900,
                    contextId: 900,
                    skillRuntime: new BattleDiagnosticRuntimeHandle(700, 2),
                    payloadVersion: BattleDiagnosticTargetSearchPayload.CurrentSchemaVersion,
                    summary: "Target selected",
                    payload: searchPayload),
                new BattleDiagnosticEvent(
                    _scope,
                    Frame,
                    9,
                    1050,
                    BattleDiagnosticEventKind.SkillEconomy,
                    BattleDiagnosticEventChannel.Skill,
                    BattleDiagnosticEventOutcome.Succeeded,
                    sourceActorId: 1,
                    targetActorId: 2,
                    configId: 101,
                    rootContextId: 900,
                    contextId: 900,
                    skillRuntime: new BattleDiagnosticRuntimeHandle(700, 2),
                    payloadVersion: BattleDiagnosticSkillExecutionPayload.CurrentSchemaVersion,
                    summary: "Economy committed",
                    payload: executionPayload)
            };
            var metrics = new BattleDiagnosticStoreMetrics(16, events.Length, EventRevision, 2, 0, 1, true);
            var actors = new[]
            {
                new BattleDiagnosticActorSummary(_scope, Frame, 1, BattleDiagnosticActorKind.Hero, 101, 1, 1f, 2f, 3f, 90f, 100f, true, "Mage", generation: 3),
                new BattleDiagnosticActorSummary(_scope, Frame, 2, BattleDiagnosticActorKind.Hero, 102, 2, 4f, 5f, 6f, 70f, 100f, true, "Target")
            };
            var traces = new List<BattleDiagnosticTraceNodeSummary>
            {
                new BattleDiagnosticTraceNodeSummary(_scope, 900, 900, 0, Frame - 2, Frame, BattleDiagnosticTraceNodeState.Ended, 1, 101, "SkillCast", "Completed", 101, 7001, "cast.release", 2, 701, 3, 5, BattleDiagnosticDefinitionKind.Skill, (int)MobaExecutionKind.AreaStay, 601, BattleDiagnosticDefinitionKind.Area),
                new BattleDiagnosticTraceNodeSummary(_scope, 900, 901, 900, Frame - 1, Frame, BattleDiagnosticTraceNodeState.Ended, 2, 201, "Damage", "Failed")
            };
            var attributes = new[]
            {
                new BattleDiagnosticActorAttribute(_scope, Frame, 1, 10, 20f, 25f, 1, "Attack")
            };
            var modifiers = new[]
            {
                new BattleDiagnosticActorAttributeModifier(
                    _scope,
                    Frame,
                    1,
                    10,
                    1,
                    5f,
                    10,
                    77,
                    2,
                    declaredValue: 2.5f,
                    stackedValue: 5f,
                    projectedValue: 4.75f,
                    currentValue: 5.25f,
                    hasCurrentValue: true,
                    capturedValue: 4.75f,
                    hasCapturedValue: true,
                    evaluationPolicy: 1,
                    stackCount: 2,
                    captureMode: "OnApplySnapshot",
                    explanation: "Captured on buff apply")
            };
            var buffs = new[]
            {
                new BattleDiagnosticActorBuff(_scope, Frame, 1, 301, 1, 2, 4f, 1f, 901, 902, 1, new BattleDiagnosticRuntimeHandle(700, 2), 900, 1, 3, "Power", 77)
            };
            var tags = new[]
            {
                new BattleDiagnosticActorTag(_scope, Frame, 1, 401, "Empowered")
            };
            var effects = new[]
            {
                new BattleDiagnosticActorEffect(_scope, Frame, 1, 501, BattleDiagnosticEffectDurationPolicy.Duration, 1, 1f, 4f, true, 0.5f, true, 5f, 1f, 2, true)
            };
            var world = new BattleDiagnosticWorldSummary(_scope, Frame, 1020, actors.Length, 1, 1, "state-hash");
            var frameMetricSamples = new[]
            {
                new BattleDiagnosticMetricSample(
                    _scope,
                    1,
                    Frame,
                    1025,
                    BattleDiagnosticMetricCategory.Prediction,
                    BattleDiagnosticMetricValueKind.Gauge,
                    "prediction.backlog",
                    3d,
                    "local")
            };
            if (includeBackgroundTrace)
                traces.Add(new BattleDiagnosticTraceNodeSummary(_scope, 960, 960, 0, Frame - 10,
                    BattleDiagnosticFrames.Invalid, BattleDiagnosticTraceNodeState.Active, 2, 201, "SkillEffect", string.Empty));
            var frameMetricStoreMetrics = new BattleDiagnosticStoreMetrics(
                64,
                frameMetricSamples.Length,
                18,
                1,
                0,
                0,
                true);
            var skillReference = new BattleDiagnosticDefinitionReference(
                BattleDiagnosticDefinitionKind.Skill,
                101);
            var triggerReference = new BattleDiagnosticDefinitionReference(
                BattleDiagnosticDefinitionKind.Trigger,
                101);
            var unresolvedReference = new BattleDiagnosticDefinitionReference(
                BattleDiagnosticDefinitionKind.Effect,
                999);
            var definitions = new BattleDiagnosticDefinitionCatalogSnapshot(
                _scope,
                19,
                new[]
                {
                    new BattleDiagnosticDefinition(
                        in skillReference,
                        "Fire Strike",
                        "config-7",
                        "skill-hash",
                        "moba.skills",
                        BattleDiagnosticDefinitionResolution.Resolved,
                        new[]
                        {
                            BattleDiagnosticDefinitionMetadataEntry.Integer("cooldownMs", 750),
                            BattleDiagnosticDefinitionMetadataEntry.Number("range", 6.5d),
                            BattleDiagnosticDefinitionMetadataEntry.Boolean("requiresTarget", true)
                        }),
                    new BattleDiagnosticDefinition(
                        in triggerReference,
                        "On Fire Strike",
                        "trigger-3",
                        "trigger-hash",
                        "trigger-plans",
                        BattleDiagnosticDefinitionResolution.Resolved,
                        new[]
                        {
                            BattleDiagnosticDefinitionMetadataEntry.String("eventName", "skill.fire")
                        }),
                    BattleDiagnosticDefinition.Unresolved(in unresolvedReference)
                });

            return new BattleDiagnosticSessionSnapshot(
                in info,
                1030,
                new BattleDiagnosticEventTrackSnapshot(EventRevision, in metrics, events),
                new BattleDiagnosticStateTrackSnapshot(12, Frame, world, actors),
                new BattleDiagnosticTraceTrackSnapshot(13, includeTrace ? traces : null, false, traceStable),
                new BattleDiagnosticAttributeTrackSnapshot(14, Frame, attributes, modifiers),
                new BattleDiagnosticLatestTrackSnapshot<BattleDiagnosticActorBuff>(15, Frame, buffs),
                new BattleDiagnosticLatestTrackSnapshot<BattleDiagnosticActorTag>(16, Frame, tags),
                new BattleDiagnosticLatestTrackSnapshot<BattleDiagnosticActorEffect>(17, Frame, effects),
                objects: objects,
                frameMetrics: new BattleDiagnosticMetricTrackSnapshot(
                    18,
                    in frameMetricStoreMetrics,
                    frameMetricSamples),
                definitions: definitions);
        }
    }
}
