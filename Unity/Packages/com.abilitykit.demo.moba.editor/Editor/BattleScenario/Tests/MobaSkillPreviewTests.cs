using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.BattleScenario;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using AssetDatabase = UnityEditor.AssetDatabase;
using CharacterActionData = AbilityKit.Demo.Moba.Share.CharacterActionData;
using PredictionInput = AbilityKit.Demo.Moba.Editor.BattleScenario.MobaBattleScenarioCapture.PredictionInput;
using RollbackPhase = AbilityKit.Demo.Moba.Editor.BattleScenario.MobaBattleScenarioCapture.RollbackPhase;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario.Tests
{
    /// <summary>
    /// 验证正式用例的编辑模式采样、同一视口中的资源和切换清理。
    /// </summary>
    public sealed class MobaSkillPreviewTests
    {
        [Test]
        public void ProjectileDraftTemplate_PickerReadsPublishedPlansAndPrioritizesShootingRules()
        {
            var rules = MobaProjectileDraft.ReadPublishedRules();
            var published = MobaExplainWorkbenchTools.ReadPublishedTriggerPlans();
            Assert.That(rules.Select(rule => rule.Id), Is.EquivalentTo(published.Records.Where(record => record.TriggerId > 0)
                .Select(record => record.TriggerId)));
            Assert.That(rules.Select(rule => rule.Id).Distinct().Count(), Is.EqualTo(rules.Length));
            Assert.That(rules.First().HasShot, Is.True);
            Assert.That(rules.First().Actions, Does.Contain("shoot_projectile"));
            Assert.That(rules.Any(rule => !rule.HasShot), Is.True);
            Assert.That(rules.Any(rule => rule.CanEdit && rule.Name != "Trigger"), Is.True);
            Assert.That(rules.Where(rule => !rule.CanEdit).All(rule => !string.IsNullOrEmpty(rule.PublishedPath)), Is.True);
        }

        [Test]
        public void ProjectileDraftTemplate_PickerSummarizesExecutionTreeNotFlatFallback()
        {
            var shoot = new ActionCallPlan(TriggeringConstants.ShootProjectileId);
            var damage = new ActionCallPlan(TriggeringConstants.GetActionId(TriggeringConstants.Actions.GiveDamage));
            var plan = new TriggerPlan<object>(0, 0, 77, actions: new[] { shoot });
            var flat = new TriggerPlanJsonDatabase.Record(77, "", 0, default, in plan);
            var root = new SequenceTriggerPlanExecutable(new ITriggerPlanExecutable[]
            {
                new RepeatTriggerPlanExecutable(new SucceedTriggerPlanExecutable(new ActionCallTriggerPlanExecutable(damage)), 2),
                new FailTriggerPlanExecutable(new ActionCallTriggerPlanExecutable(damage))
            });
            var tree = new TriggerPlanJsonDatabase.Record(77, "", 0, default, in plan, root);
            var names = new Dictionary<int, string> { [shoot.Id.Value] = "shoot_projectile", [damage.Id.Value] = "give_damage" };
            var flatChoice = MobaProjectileDraft.DescribeRule(flat, null, names, false, null);
            var treeChoice = MobaProjectileDraft.DescribeRule(tree, null, names, false, null);
            Assert.That(flatChoice.HasShot, Is.True);
            Assert.That(treeChoice.HasShot, Is.False);
            Assert.That(treeChoice.Actions, Is.EqualTo("造成伤害 (give_damage)"));
            var branch = new IfTriggerPlanExecutable(null, new SucceedTriggerPlanExecutable(new ActionCallTriggerPlanExecutable(damage)),
                new FailTriggerPlanExecutable(new ActionCallTriggerPlanExecutable(shoot)));
            var branched = new TriggerPlanJsonDatabase.Record(77, "", 0, default, in plan, branch);
            var branchChoice = MobaProjectileDraft.DescribeRule(branched, null, names, false, null);
            Assert.That(branchChoice.HasShot, Is.True);
            Assert.That(branchChoice.Actions, Is.EqualTo("发射投射物 (shoot_projectile)、造成伤害 (give_damage)"));
        }

        [Test]
        public void HfsmRequestRules_UseEffectiveTreeAndOnlyObservedRuleIds()
        {
            var request = new ActionCallPlan(TriggeringConstants.GetActionId(TriggeringConstants.Actions.SetHfsmParameter));
            var damage = new ActionCallPlan(TriggeringConstants.GetActionId(TriggeringConstants.Actions.GiveDamage));
            var rules = new TriggerPlanJsonDatabase();
            Add(71, request);
            Add(72, request, new ActionCallTriggerPlanExecutable(damage));
            Add(73, damage, new IfTriggerPlanExecutable(null, new ActionCallTriggerPlanExecutable(damage),
                new RepeatTriggerPlanExecutable(new FailTriggerPlanExecutable(new ActionCallTriggerPlanExecutable(request)), 2)));
            Add(74, request);

            Assert.That(MobaBattleScenarioCapture.FindHfsmRequestRules(rules, new[] { 0, 71, 72, 73, 73, 999 }),
                Is.EqualTo(new[] { 71, 73 }));
            Assert.That(MobaBattleScenarioCapture.FindHfsmRequestRules(rules, Array.Empty<int>()), Is.Empty);

            void Add(int id, ActionCallPlan action, ITriggerPlanExecutable root = null)
            {
                var plan = new TriggerPlan<object>(0, 0, id, actions: new[] { action });
                rules.AddRecord(new TriggerPlanJsonDatabase.Record(id, "", 0, default, in plan, root));
            }
        }

        [Test]
        public void ProjectileDraftTemplate_ProducesOneUnappliedStageAndOppositeCaseAssertions()
        {
            var target = new SkillFlowDef { Id = 8 };
            var phase = MobaProjectileDraft.BuildPhase(77, 800, 250);
            Assert.That(target.PreviewAppend(phase).Phases.Single(), Is.SameAs(phase));
            Assert.That(target.Phases, Is.Empty);
            Assert.That(phase.Timeline.Events.Single().EffectId, Is.EqualTo(77));
            Assert.That(phase.Timeline.Events.Single().AtMs, Is.EqualTo(250));
            Assert.Throws<ArgumentException>(() => MobaProjectileDraft.BuildPhase(77, 250, 250));
            Assert.Throws<ArgumentException>(() => MobaProjectileDraft.BuildPhase(77, 99, 80));
            Assert.DoesNotThrow(() => MobaProjectileDraft.BuildPhase(77, 100, 0));
            Assert.Throws<ArgumentException>(() => MobaProjectileDraft.BuildCaseDsl(31, "caster", 2, 123, Vector3.right, Vector3.right, true));

            var hit = Parse(expectHit: true);
            var miss = Parse(expectHit: false);
            Assert.That(hit.CaseId, Is.Not.EqualTo(miss.CaseId));
            Assert.That(hit.Sections.Assertions.OfType<AssertTraceBlock>().Select(row => row.ConfigId), Is.EqualTo(new[] { 31, 123 }));
            Assert.That(miss.Sections.Assertions.OfType<AssertTraceBlock>().Single().ConfigId, Is.EqualTo(31));
            Assert.That(miss.Sections.Assertions.OfType<AssertNoTraceBlock>().Single().ConfigId, Is.EqualTo(123));
            var first = hit.Sections.Timeline.OfType<TimelineStepBlock>().Single();
            var second = miss.Sections.Timeline.OfType<TimelineStepBlock>().Single();
            Assert.That(first.Slot, Is.EqualTo(2));
            Assert.That(first.Direction, Is.Not.EqualTo(second.Direction));

            static BattleScenarioDocument Parse(bool expectHit) => MobaBattleScenarioDslParser.ParseDocument("draft",
                MobaProjectileDraft.BuildCaseDsl(31, "caster", 2, 123, Vector3.forward, Vector3.right, expectHit));
        }

        [Test]
        public void ProjectileDraftTemplate_ExportsOneTrackPointAndFollowsMovedButNotRepeatedTrigger()
        {
            const int triggerId = 77;
            var phase = MobaProjectileDraft.BuildPhase(triggerId, 800, 250);
            var (source, logic) = MobaSkillFlowTimelineBinding.CreateBoundTimeline(99919002, phase.Timeline);
            try
            {
                phase.MobaLogicTimeline = logic;
                var sourceAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(source);
                var timeline = NBC.ActionEditor.Json.Deserialize(typeof(NBC.ActionEditor.Asset), sourceAsset.text) as NBC.ActionEditor.Asset;
                Assert.That(timeline, Is.Not.Null);
                timeline.Init();
                var clip = MobaExplainWorkbenchTools.FindTimelinePoint(timeline, triggerId);
                Assert.That(clip.StartTime, Is.EqualTo(0.25f));
                var exported = phase.ToDto().Timeline;
                Assert.That(MobaProjectileDraft.FindUniqueEffectPoint(exported, triggerId).AtMs, Is.EqualTo(250));
                clip.StartTime = 0.425f;
                Assert.That(MobaExplainWorkbenchTools.FindTimelinePoint(timeline, triggerId, 250), Is.Null);
                Assert.That(MobaExplainWorkbenchTools.FindTimelinePoint(timeline, triggerId), Is.SameAs(clip));
                var absolute = MobaExplainPublishedContent.Absolute(source);
                NBC.ActionEditor.LogicJsonExporter.ExportLogicJson(timeline, absolute);
                exported = MobaSkillFlowTimelineBinding.ReadExport(absolute);
                Assert.That(MobaProjectileDraft.FindUniqueEffectPoint(exported, triggerId).AtMs, Is.EqualTo(425));
                var track = timeline.groups.Single().Tracks.Single();
                track.Clips.Add(new AbilityKit.ActionEditorImpl.ExecuteEffect { effectId = triggerId, StartTime = 0.5f });
                Assert.That(MobaExplainWorkbenchTools.FindTimelinePoint(timeline, triggerId), Is.Null);
                NBC.ActionEditor.LogicJsonExporter.ExportLogicJson(timeline, absolute);
                exported = MobaSkillFlowTimelineBinding.ReadExport(absolute);
                Assert.That(MobaProjectileDraft.FindUniqueEffectPoint(exported, triggerId), Is.Null);
                Assert.That(MobaProjectileDraft.FindUniqueEffectPoint(exported, triggerId + 1), Is.Null);
            }
            finally
            {
                AssetDatabase.DeleteAsset(source);
                AssetDatabase.DeleteAsset(MobaSkillFlowTimelineBinding.PairedPath(source, MobaSkillFlowTimelineBinding.LogicSuffix));
                AssetDatabase.DeleteAsset(MobaSkillFlowTimelineBinding.PairedPath(source, MobaSkillFlowTimelineBinding.PresentationSuffix));
            }
        }

        [Test]
        public void FlowDraftPreview_ShiftsProjectileInSameScenarioWithoutPublishing()
        {
            const int skillId = 30070201;
            var assets = new ResourcesTextAssetLoader();
            var published = AbilityKit.Game.Battle.Moba.Config.MobaConfigLoader.LoadDefault();
            Assert.That(published.TryGetSkill(skillId, out var skill), Is.True);
            Assert.That(assets.TryLoadText(MobaFlowDraftPreview.FlowPath, out var json), Is.True);
            var table = JArray.Parse(json);
            var ids = new[] { skill.PreCastFlowId, skill.CastFlowId }.Where(id => id > 0).ToHashSet();
            var drafts = table.Where(row => ids.Contains(row.Value<int>("Id")))
                .Select(row => SkillFlowDef.FromDto(row.ToObject<SkillFlowDTO>())).ToArray();
            var cast = drafts.Single(flow => flow.Id == skill.CastFlowId);
            var timeline = cast.Phases.OfType<SkillTimelinePhaseDef>().Single().Timeline;
            var eventPoint = timeline.Events.Single(point => point.EffectId > 0);
            eventPoint.AtMs += 300;
            var snapshot = MobaFlowDraftPreview.Compile(skillId, skill.PreCastFlowId, skill.CastFlowId, drafts);
            eventPoint.AtMs += 100;
            var reloaded = snapshot.Recompile(drafts);
            var replacement = JArray.Parse(snapshot.ReplaceRows(json));
            Assert.That(JToken.DeepEquals(new JArray(replacement.Where(row => !ids.Contains(row.Value<int>("Id")))),
                new JArray(table.Where(row => !ids.Contains(row.Value<int>("Id"))))), Is.True);

            var path = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), "lux-q");
            var compared = new ScenarioPreviewCache<(MobaBattleScenarioCapture.Result Published, MobaBattleScenarioCapture.Result Draft,
                    MobaBattleScenarioCapture.Result Rerun)>(1)
                .GetOrCreate(path, (_, scenario) => (MobaBattleScenarioCapture.Capture(scenario, published, skillId),
                    MobaBattleScenarioCapture.Capture(scenario, snapshot.LoadCandidate(published, assets), skillId),
                    MobaBattleScenarioCapture.Capture(scenario, reloaded.LoadCandidate(published, assets), skillId)));
            Assert.That(compared.Draft.FlowRevision, Is.EqualTo(snapshot.Revision).And.Not.EqualTo(compared.Published.FlowRevision));
            Assert.That(compared.Rerun.FlowRevision, Is.EqualTo(reloaded.Revision).And.Not.EqualTo(compared.Draft.FlowRevision));
            Assert.That(compared.Published.InputRejections, Is.Empty);
            Assert.That(compared.Draft.InputRejections, Is.Empty);
            Assert.That(compared.Rerun.InputRejections, Is.Empty);
            Assert.That(FirstProjectileFrame(compared.Draft), Is.GreaterThan(FirstProjectileFrame(compared.Published)));
            Assert.That(FirstProjectileFrame(compared.Rerun), Is.GreaterThan(FirstProjectileFrame(compared.Draft)));
            Assert.That(MobaSkillFlowRevision.FromLoaded(published, skillId), Is.EqualTo(compared.Published.FlowRevision));
            Assert.That(new ResourcesTextAssetLoader().TryLoadText(MobaFlowDraftPreview.FlowPath, out var after), Is.True);
            Assert.That(after, Is.EqualTo(json));

            static int FirstProjectileFrame(MobaBattleScenarioCapture.Result track) => track.Timeline.Frames
                .Select((frame, index) => (frame, index)).First(sample => sample.frame.Projectiles.Length != 0).index;
        }

        [Test]
        public void FlowDraftPreview_RejectsMissingOrDuplicateAuthorRows()
        {
            const int flowId = 7;
            var row = new SkillFlowDef { Id = flowId };
            Assert.Throws<InvalidDataException>(() => MobaFlowDraftPreview.Compile(1, 0, flowId, Array.Empty<SkillFlowDef>()));
            Assert.Throws<InvalidDataException>(() => MobaFlowDraftPreview.Compile(1, 0, flowId, new[] { row, row }));
        }

        [TestCase("gragas-e", 30050401, 30050401, false)]
        [TestCase("jinx-w", 30020201, 30020203, false)]
        [TestCase("jinx-w-interrupted", 30020201, 30020203, true)]
        public void TimelinePointTrial_ResamplesOnlyMovedEffect(string caseId, int skillId, int effectId, bool interrupted)
        {
            var assets = new ResourcesTextAssetLoader();
            var published = AbilityKit.Game.Battle.Moba.Config.MobaConfigLoader.LoadDefault();
            Assert.That(published.TryGetSkill(skillId, out var skill), Is.True);
            Assert.That(assets.TryLoadText(MobaFlowDraftPreview.FlowPath, out var json), Is.True);
            var drafts = JArray.Parse(json).Where(row => row.Value<int>("Id") == skill.PreCastFlowId || row.Value<int>("Id") == skill.CastFlowId)
                .Select(row => SkillFlowDef.FromDto(row.ToObject<SkillFlowDTO>())).ToArray();
            var phase = drafts.Single(flow => flow.Id == skill.CastFlowId).Phases.OfType<SkillTimelinePhaseDef>().Single();
            var point = phase.Timeline.Events.Single(item => item.EffectId == effectId);
            var before = point.AtMs;
            var baseline = MobaFlowDraftPreview.ReadPublished(skillId, skill.PreCastFlowId, skill.CastFlowId, assets);
            Assert.That(baseline.Revision, Is.EqualTo(MobaSkillFlowRevision.FromLoaded(published, skillId)));
            Assert.Throws<InvalidDataException>(() => baseline.CompareTimelinePoint(baseline.Recompile(drafts), skill.CastFlowId, phase.PhaseId, effectId));
            point.AtMs += 100;
            var candidate = baseline.Recompile(drafts);
            Assert.That(baseline.CompareTimelinePoint(candidate, skill.CastFlowId, phase.PhaseId, effectId), Is.EqualTo((before, before + 100)));
            phase.Timeline.Events.Single(item => item.RequestCastAction).AtMs += 1;
            Assert.Throws<InvalidDataException>(() => baseline.CompareTimelinePoint(baseline.Recompile(drafts), skill.CastFlowId, phase.PhaseId, effectId));

            var path = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), caseId);
            var tracks = new ScenarioPreviewCache<(MobaBattleScenarioCapture.Result Before, MobaBattleScenarioCapture.Result After)>(1)
                .GetOrCreate(path, (_, scenario) => (MobaBattleScenarioCapture.Capture(scenario, published, skillId),
                    MobaBattleScenarioCapture.Capture(scenario, candidate.LoadCandidate(published, assets), skillId)));
            var beforeRows = Read(tracks.Before);
            var afterRows = Read(tracks.After);
            if (interrupted)
            {
                Assert.That(beforeRows, Is.Empty);
                Assert.That(afterRows, Is.Empty);
                Assert.That(tracks.After.Observations.Events.Any(item => item.ConfigId == skillId &&
                    item.Payload.TryGetSkillExecution(out var execution) && execution.Stage == BattleDiagnosticSkillExecutionStage.CastInterrupted), Is.True);
            }
            else
            {
                var first = beforeRows.Single();
                var matches = MobaSkillPreviewWindow.FindRuleObservations(tracks.After, first, skillId);
                var match = MobaSkillPreviewEvidence.FindUniqueRerunMatch(first, true, matches);
                Assert.That(match.HasValue, Is.True);
                Assert.That(match.Value.Frame, Is.GreaterThan(first.Frame));
                Assert.That(MobaSkillPreviewEvidence.FindUniqueRerunMatch(first, true, matches.Concat(matches).ToArray()), Is.Null);
            }
            Assert.That(assets.TryLoadText(MobaFlowDraftPreview.FlowPath, out var unchanged), Is.True);
            Assert.That(unchanged, Is.EqualTo(json));

            MobaSkillPreviewEvidence.Row[] Read(MobaBattleScenarioCapture.Result capture) =>
                MobaSkillPreviewEvidence.Read(skillId, capture.Observations.Events, Array.Empty<(int, MobaPresentationCueSnapshotEntry)>(),
                    capture.Timeline.Frames.Count - 1).Where(row => row.ObservedRule && row.ConfigId == effectId &&
                    row.RuleContext.Stage == BattleDiagnosticTriggerAnalysisStage.Plan).ToArray();
        }

        [Test]
        public void BuffPreview_ObservesPublishedStackingAndRemovalWithoutForcingLayers()
        {
            var configs = AbilityKit.Game.Battle.Moba.Config.MobaConfigLoader.LoadDefault();
            var preview = MobaBattleScenarioCapture.CaptureBuff(configs, 10050000, 1001, 1002, 3);
            Assert.That(preview.Buffs.Count, Is.EqualTo(preview.Playback.Timeline.Frames.Count));
            Assert.That(preview.Buffs[0].Stacks, Is.Zero);
            Assert.That(preview.Steps.Select(step => preview.Buffs[step.Frame].Stacks), Is.EqualTo(new[] { 1, 2, 3, 0 }));
            Assert.That(preview.Steps.All(step => step.Changed), Is.True);
        }

        [Test]
        public void BuffPreview_ReusesViewStageForPublishedEffectAndClearsOnSeek()
        {
            using var stage = new BattlePreviewStage();
            var preview = MobaBattleScenarioCapture.CaptureBuff(stage.Configs, 30030402, 1001, 1002, 2);
            stage.Load(preview.Playback.Timeline);
            stage.Advance(preview.Steps[0].Frame);
            Assert.That(stage.ActiveEffects, Is.GreaterThan(0));
            Assert.That(preview.Steps.Take(2).Select(step => preview.Buffs[step.Frame].Stacks), Is.EqualTo(new[] { 1, 1 }));
            stage.Advance(preview.Steps.Last().Frame);
            Assert.That(stage.ActiveEffects, Is.Zero);
            stage.Advance(preview.Steps[0].Frame);
            Assert.That(stage.ActiveEffects, Is.GreaterThan(0));
            stage.Advance(0);
            Assert.That(stage.ActiveEffects, Is.Zero);
        }

        private static readonly (string CaseId, string Prediction)[] FrameRollbackCases =
        {
            ("lux-q-frame-rollback", "LateRemote"),
            ("lux-q-frame-rollback", "Match"),
            ("lux-q-frame-rollback", "OmitCast"),
            ("lux-q-dodge-frame-rollback", "LateRemote"),
            ("gragas-q", "LateRemote"),
            ("gragas-q-frame-enemy-detonation", "LateRemote"),
            ("gragas-e-miss", "Match"),
            ("gragas-e-miss", "OmitActiveCast"),
            ("gragas-r-frame-knockback", "LateRemote"),
            ("annie-r-tibbers-follow", "LateRemote"),
            ("annie-r-tibbers-follow", "Match"),
            ("annie-r-tibbers-follow", "OppositeMovement"),
            ("annie-r-frame-enemy-summon", "LateRemote"),
            ("annie-r-frame-enemy-summon-killed", "LateRemote"),
            ("karthus-e", "LateRemote"),
            ("jhin-e", "LateRemote"),
            ("jhin-r-frame-aiming", "LateRemote"),
            ("jhin-r", "LateRemote"),
            ("jhin-r-angled-shots", "LateRemote"),
            ("jhin-e-charges", "LateRemote"),
            ("jhin-e-charges", "Match"),
            ("karthus-r-interrupted", "LateRemote"),
            ("annie-w-gragas-e-frame-miss", "LateRemote"),
            ("jinx-e", "LateRemote"),
            ("veigar-e", "LateRemote"),
            ("lux-gm-position-health-frame-rollback", "LateRemote"),
            ("lux-gm-position-health-frame-rollback", "Match"),
        };

        private static IEnumerable<TestCaseData> FrameRollbackWithReceiveDelay()
        {
            foreach (var group in FrameRollbackCases.GroupBy(entry => entry.CaseId))
            {
                var prediction = group.Select(entry => entry.Prediction)
                    .FirstOrDefault(mode => mode == "LateRemote" || mode == "OmitActiveCast") ?? group.First().Prediction;
                foreach (var delayMs in new[] { 500, 1000 })
                    yield return new TestCaseData(group.Key, prediction, delayMs)
                        .SetName($"FrameSyncExamples_ReceiveDelay{delayMs}ms({group.Key},{prediction})");
            }
        }

        [TestCaseSource(nameof(FrameRollbackWithReceiveDelay))]
        public void FrameSyncExamples_ReceiveDelay(string caseId, string prediction, int delayMs) =>
            CompareFrameRollbackProgress(caseId, prediction, delayMs);

        private static IEnumerable<TestCaseData> DefaultFrameRollbackCases() =>
            FrameRollbackCases.Select(entry => new TestCaseData(entry.CaseId, entry.Prediction));

        [TestCaseSource(nameof(DefaultFrameRollbackCases))]
        public void FrameSyncExamples_CompareRuntimeProgressAcrossCorrectionAndConfirmedCleanup(string caseId, string prediction) =>
            CompareFrameRollbackProgress(caseId, prediction, null);

        private static void CompareFrameRollbackProgress(string caseId, string prediction, int? receiveDelayMs)
        {
            using var stage = new BattlePreviewStage();
            var path = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), caseId);
            var tags = BattleScenarioCodec.Load(path).Tags;
            var providers = new Dictionary<IWorld, IRollbackStateProvider[]>();
            var authority = new Dictionary<int, byte[][]>();
            var authorityActors = new Dictionary<int, int[]>();
            var compared = 0;
            var deferredCleanupFrames = 0;
            var pendingCleanupActors = 0;
            var preview = MobaBattleScenarioCapture.CaptureFrameRollback(
                BattleScenarioCompiler.CompileFile(path), stage.Configs,
                tags.Contains(MobaBattleScenarioCapture.LiveCheckpointTag),
                (PredictionInput)Enum.Parse(typeof(PredictionInput), prediction),
                tags.Contains(MobaBattleScenarioCapture.OverlapLocalInputTag),
                captureCharges: tags.Contains(MobaBattleScenarioCapture.CompareChargesTag),
                useLastInput: tags.Contains(MobaBattleScenarioCapture.LastInputTag),
                useExtendedDelay: tags.Contains(MobaBattleScenarioCapture.ExtendedDelayTag),
                verifySettledFrame: Verify, receiveDelayMs: receiveDelayMs);
            if (receiveDelayMs.HasValue)
            {
                Assert.That(preview.Rollback.ReplayTarget - preview.Rollback.LateInputFrame + 1,
                    Is.EqualTo((int)Math.Ceiling(receiveDelayMs.Value * preview.Timeline.TickRate / 1000d)));
                VerifyQuickCorrectionPlayback(preview);
            }
            Assert.That(compared, Is.GreaterThan(preview.Rollback.ReplayTarget));
            Assert.That(pendingCleanupActors, Is.Zero, "用例结束前应完成确认清理并恢复所有探针的严格对账。");
            TestContext.WriteLine($"{caseId}/{prediction}：对账 {compared} 帧，等待确认清理 {deferredCleanupFrames} 帧。");

            void Verify(IWorld world, FrameIndex frame, bool isAuthority, int cleanupConfirmedFrame)
            {
                if (!providers.TryGetValue(world, out var probes))
                {
                    var actorRegistry = world.Services.Resolve<MobaActorRegistry>();
                    probes = new IRollbackStateProvider[]
                    {
                        new MobaSkillPipelineRollbackProvider(world.Services.Resolve<SkillCastCoordinator>()),
                        world.Services.Resolve<MobaTriggerExecutionRuntimeService>(),
                        new MobaActorMotionRollbackProvider(actorRegistry),
                        new MobaMotionRuntimeDependencyRollbackProvider(actorRegistry,
                            world.Services.Resolve<MobaMotionRuntimeDependencyService>())
                    };
                    providers.Add(world, probes);
                }
                var actual = probes.Select(probe => probe.Export(frame)).ToArray();
                if (isAuthority)
                {
                    authority.Add(frame.Value, actual);
                    authorityActors.Add(frame.Value, world.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder().ToArray());
                    return;
                }
                var actors = world.Services.Resolve<MobaActorRegistry>();
                var expectedActors = authorityActors[frame.Value];
                var extras = actors.CopyActorIdsInOrder().Except(expectedActors).ToArray();
                pendingCleanupActors = extras.Length;
                Assert.That(expectedActors.All(id => actors.TryGet(id, out _)), Is.True,
                    $"{caseId} 第 {frame.Value} 帧缺失权威实体。");
                foreach (var id in extras)
                    Assert.That(actors.TryGet(id, out var entity) && entity.hasActorDespawnRequest &&
                                entity.actorDespawnRequest.RequestFrame <= frame.Value &&
                                entity.actorDespawnRequest.MinConfirmedFrame > cleanupConfirmedFrame, Is.True,
                        $"{caseId} 第 {frame.Value} 帧的额外实体 {id} 不属于等待确认的删除请求。");
                var expected = authority[frame.Value];
                for (var index = 0; index < probes.Length; index++)
                {
                    /*
                     * 客户端确认栅栏保留待删除 Actor 及其关联进度；全名单载荷在正常清理帧再严格比较。
                     * 调度器不随 Actor 名单投影，仍逐帧比较；角色的动作和值另由执行器逐帧核验。
                     */
                    if (extras.Length != 0 && !(probes[index] is MobaTriggerExecutionRuntimeService)) continue;
                    Assert.That(actual[index], Is.EqualTo(expected[index]),
                        $"{caseId} 第 {frame.Value} 帧的 {probes[index].GetType().Name} 状态不同。");
                }
                if (extras.Length != 0) deferredCleanupFrames++;
                compared++;
            }
        }

        private static void VerifyQuickCorrectionPlayback(MobaBattleScenarioCapture.Result preview)
        {
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.LoadPlayback(preview);
                window.SetQuickCorrection(true);
                window.SetSameFrame(true);
                var steps = window.ComparisonSteps.ToList();
                var lastPrediction = steps.FindLastIndex(step => step.Phase == RollbackPhase.Prediction);
                var caughtUp = steps.FindIndex(step => step.Phase == RollbackPhase.CaughtUp);
                Assert.That(lastPrediction, Is.GreaterThanOrEqualTo(0));
                Assert.That(caughtUp, Is.EqualTo(lastPrediction + 1));
                window.Seek(lastPrediction);
                Assert.That(window.ComparisonFrames, Is.EqualTo((preview.Rollback.ReplayTarget, preview.Rollback.ReplayTarget)));
                window.Seek(caughtUp);
                var settledFrame = steps[caughtUp].LogicFrame;
                Assert.That(settledFrame, Is.GreaterThanOrEqualTo(preview.Rollback.ReplayTarget),
                    "追帧后的显示不能落回迟到输入所在的旧帧。");
                Assert.That(window.ComparisonFrames, Is.EqualTo((settledFrame, settledFrame)));
                var clientActors = preview.Timeline.Frames[settledFrame].Actors.ToDictionary(actor => actor.Projection.ActorId);
                foreach (var expected in preview.Rollback.Authority.Frames[settledFrame].Actors)
                {
                    Assert.That(clientActors.TryGetValue(expected.Projection.ActorId, out var actual), Is.True,
                        $"追到第 {settledFrame} 帧后缺失实体 {expected.Projection.ActorId}。");
                    Assert.That(actual.Projection, Is.EqualTo(expected.Projection),
                        $"追到第 {settledFrame} 帧后，实体 {expected.Projection.ActorId} 的投影未对齐。");
                    Assert.That(actual.Action, Is.EqualTo(expected.Action),
                        $"追到第 {settledFrame} 帧后，实体 {expected.Projection.ActorId} 的动作进度未对齐。");
                }
                window.Seek(steps.Count - 1);
                var finalFrame = steps[steps.Count - 1].LogicFrame;
                Assert.That(window.ComparisonFrames, Is.EqualTo((finalFrame, finalFrame)));
                Assert.That(MobaBattleScenarioCapture.RoleProjectionsMatch(
                    preview.Timeline.Frames[finalFrame], preview.Rollback.Authority.Frames[finalFrame]), Is.True);
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        [Test]
        public void FrameSyncPreview_OnlyAuthorityModelsUseGrayMaterialAcrossSeek()
        {
            const string floorName = "Skill preview floor";
            var path = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), "lux-q-frame-rollback");
            var existingFloors = FindPreviewEffects(floorName).ToArray();
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            Material gray = null;
            try
            {
                var ordinary = window.GetPreview(path);
                window.LoadPlayback(ordinary);
                var clientFloor = FindPreviewEffects(floorName).Except(existingFloors).Single();
                var originals = ModelMaterials(clientFloor);
                Assert.That(originals, Is.Not.Empty);

                var preview = window.GetPreview(path, frameRollback: true);
                window.LoadPlayback(preview);
                var authorityFloor = FindPreviewEffects(floorName).Except(existingFloors).Single(floor => floor != clientFloor);
                var authorityMaterials = ModelMaterials(authorityFloor);
                gray = authorityMaterials.Distinct().Single();
                Assert.That(gray.color, Is.EqualTo(Color.gray));
                Assert.That(originals.Contains(gray), Is.False);
                Assert.That(ModelMaterials(clientFloor), Is.EquivalentTo(originals));
                Assert.That(authorityFloor.GetComponent<Renderer>().sharedMaterial.color,
                    Is.EqualTo(clientFloor.GetComponent<Renderer>().sharedMaterial.color));

                var restore = preview.Rollback.Steps.ToList().FindIndex(step => step.Phase == RollbackPhase.Restore);
                Assert.That(restore, Is.GreaterThanOrEqualTo(0));
                window.Seek(restore);
                Assert.That(window.ComparisonFrames.Authority, Is.GreaterThan(window.ComparisonFrames.Client));
                window.SetSameFrame(true);
                Assert.That(window.ComparisonFrames.Authority, Is.EqualTo(window.ComparisonFrames.Client));
                Assert.That(ModelMaterials(authorityFloor), Is.EquivalentTo(authorityMaterials));
                Assert.That(ModelMaterials(clientFloor), Is.EquivalentTo(originals));

                window.LoadPlayback(ordinary);
                Assert.That(ModelMaterials(authorityFloor), Is.Empty);
                Assert.That(ModelMaterials(clientFloor), Is.EquivalentTo(originals));
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }

            Assert.That(gray == null, Is.True, "关闭预览时应释放临时灰色材质。");

            static Material[] ModelMaterials(Transform floor) => floor.gameObject.scene.GetRootGameObjects()
                .Where(root => root != floor.gameObject)
                .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                .Where(renderer => renderer is MeshRenderer or SkinnedMeshRenderer)
                .SelectMany(renderer => renderer.sharedMaterials)
                .Where(material => material != null).ToArray();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FrameSyncActiveDisplacement_GragasEPredictsDashBeforeAuthority(bool authorityOmitsCast)
        {
            var path = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), "gragas-e-miss");
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                var input = authorityOmitsCast ? PredictionInput.OmitActiveCast : PredictionInput.Match;
                var preview = window.GetPreview(path, frameRollback: true, input);
                var rollback = preview.Rollback;
                float PositionZ(BattlePresentationFrame frame) => frame.Actors
                    .Single(actor => actor.Projection.ActorId == rollback.LocalActorId).Projection.PosZ;

                var initial = PositionZ(rollback.Prediction.Frames[rollback.LateInputFrame - 1]);
                var predicted = PositionZ(rollback.Prediction.Frames[rollback.ReplayTarget]);
                var authoritative = PositionZ(rollback.Authority.Frames[rollback.ReplayTarget]);
                Assert.That(predicted - initial, Is.GreaterThan(1f), "迟到窗口内必须真的发生位移，而非只有前摇。");
                Assert.That(rollback.FirstFeedbackFrame, Is.InRange(rollback.LocalInputFrame, rollback.ReplayTarget - 1));
                Assert.That(rollback.AuthorityCommandCount, Is.EqualTo(authorityOmitsCast ? 0 : 1));
                Assert.That(authoritative, Is.EqualTo(authorityOmitsCast ? initial : predicted).Within(0.001f));
                Assert.That(PositionZ(preview.Timeline.Frames[rollback.ReplayTarget]), Is.EqualTo(authoritative).Within(0.001f));
                Assert.That(rollback.Steps.Any(step => step.Phase == RollbackPhase.Restore), Is.EqualTo(authorityOmitsCast));

                window.LoadPlayback(preview);
                window.SetQuickCorrection(true);
                var quick = window.ComparisonSteps.ToList();
                var predictionEnd = quick.FindLastIndex(step => step.Phase == RollbackPhase.Prediction);
                var caughtUp = quick.FindIndex(step => step.Phase == RollbackPhase.CaughtUp);
                Assert.That(predictionEnd, Is.GreaterThanOrEqualTo(0));
                Assert.That(caughtUp, Is.EqualTo(predictionEnd + (authorityOmitsCast ? 1 : 2)));
                Assert.That(quick.Any(step => step.Phase is RollbackPhase.LateAuthority or RollbackPhase.Restore or RollbackPhase.Replay), Is.False);
                window.Seek(predictionEnd);
                Assert.That(window.ComparisonFrames, Is.EqualTo((rollback.ReplayTarget, rollback.ReplayTarget)));
                window.Seek(caughtUp);
                Assert.That(window.ComparisonFrames, Is.EqualTo((rollback.ReplayTarget, rollback.ReplayTarget)));

                window.SetQuickCorrection(false);
                Assert.That(window.ComparisonSteps, Is.SameAs(rollback.Steps));
                if (authorityOmitsCast)
                {
                    window.Seek(rollback.Steps.ToList().FindIndex(step => step.Phase == RollbackPhase.Restore));
                    Assert.That(window.ComparisonFrames.Client, Is.EqualTo(rollback.CheckpointFrame));
                    window.SetQuickCorrection(true);
                    Assert.That(window.ComparisonFrames.Client, Is.EqualTo(rollback.ReplayTarget));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        [Test]
        public void FrameSyncEnemyLifecycle_AnnieRQuickCorrectionCreatesOneSummon()
        {
            const string caseId = "annie-r-frame-enemy-summon";
            const string modelName = "Void_Annie_Tibbers_Model";
            var existing = FindPreviewEffects(modelName).ToArray();
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                var preview = LoadEnemyLifecyclePreview(window, caseId);
                var rollback = preview.Rollback;
                var frontier = rollback.ReplayTarget;
                var authority = Summons(rollback.Authority.Frames[frontier]).Single().Projection;
                Assert.That(Summons(rollback.Authority.Frames[rollback.CheckpointFrame]), Is.Empty);
                Assert.That(rollback.Prediction.Frames.SelectMany(Summons), Is.Empty);
                var corrected = Summons(preview.Timeline.Frames[frontier]).Single().Projection;
                Assert.That(corrected.ActorId, Is.EqualTo(authority.ActorId));

                var predictionEnd = SeekBeforeEnemyLifecycleCorrection(window, preview);
                var authorityModel = FindPreviewEffects(modelName).Except(existing).Single();
                window.Seek(predictionEnd + 1);
                Assert.That(window.ComparisonFrames, Is.EqualTo((frontier, frontier)));
                var models = FindPreviewEffects(modelName).Except(existing).ToArray();
                Assert.That(models, Has.Length.EqualTo(2));
                Assert.That(models, Does.Contain(authorityModel));
                Assert.That(Vector3.Distance(models.Single(model => model != authorityModel).position, authorityModel.position),
                    Is.LessThan(0.001f));

                window.Seek(predictionEnd);
                Assert.That(FindPreviewEffects(modelName).Except(existing).Count(), Is.EqualTo(1));
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }

            static IEnumerable<BattlePresentationFrame.ActorSample> Summons(BattlePresentationFrame frame) =>
                frame.Actors.Where(actor => actor.Projection.Code == 30030502 && actor.Projection.TeamId == 2);
        }

        [Test]
        public void FrameSyncEnemyLifecycle_GragasQQuickCorrectionRemovesRetainedBarrel()
        {
            const string caseId = "gragas-q-frame-enemy-detonation";
            const string modelName = "Q_Barrel";
            var existing = FindPreviewEffects(modelName).ToArray();
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                var preview = LoadEnemyLifecyclePreview(window, caseId);
                var rollback = preview.Rollback;
                window.LoadPlayback(preview);
                window.SetSameFrame(true);
                window.Seek(rollback.Steps.ToList().FindIndex(step => step.Phase == RollbackPhase.Restore));
                var checkpoint = window.GetComparisonProjectileLifecycle().Single();
                Assert.That(checkpoint.Client, Is.EqualTo((true, (int?)null)));
                Assert.That(checkpoint.Authority, Is.EqualTo(checkpoint.Client));
                Assert.That(FindPreviewEffects(modelName).Except(existing).Count(), Is.EqualTo(2));

                var predictionEnd = SeekBeforeEnemyLifecycleCorrection(window, preview);
                var mismatch = window.GetComparisonProjectileLifecycle().Single();
                Assert.That((mismatch.ActorId, mismatch.ProjectileId), Is.EqualTo((checkpoint.ActorId, checkpoint.ProjectileId)));
                Assert.That(mismatch.Client, Is.EqualTo(checkpoint.Client));
                Assert.That(mismatch.Authority.ActorProjected, Is.False);
                Assert.That(mismatch.Authority.ExitFrame, Is.InRange(rollback.LateInputFrame, rollback.ReplayTarget));
                var staleModel = FindPreviewEffects(modelName).Except(existing).Single();

                window.Seek(predictionEnd + 1);
                Assert.That(window.ComparisonFrames, Is.EqualTo((rollback.ReplayTarget, rollback.ReplayTarget)));
                var corrected = window.GetComparisonProjectileLifecycle().Single();
                Assert.That(corrected.Client.ExitFrame, Is.EqualTo(mismatch.Authority.ExitFrame));
                Assert.That(corrected.Authority, Is.EqualTo(mismatch.Authority));
                Assert.That(staleModel == null, Is.True);
                Assert.That(FindPreviewEffects(modelName).Except(existing), Is.Empty);

                window.Seek(predictionEnd + 2);
                var settled = window.GetComparisonProjectileLifecycle().Single();
                Assert.That(settled.Client, Is.EqualTo(mismatch.Authority), "确认后的正常结算帧应完成弹体 Actor 投影清理。");
                Assert.That(FindPreviewEffects(modelName).Except(existing), Is.Empty);
                Assert.That(preview.Timeline.Frames.SelectMany(frame => frame.Projectiles).Count(entry =>
                    entry.ProjectileId == checkpoint.ProjectileId && entry.Kind == (int)ProjectileEventKind.Exit), Is.EqualTo(1));
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        [Test]
        public void FrameSyncEnemyLifecycle_TibbersQuickCorrectionRemovesKilledSummon()
        {
            const string caseId = "annie-r-frame-enemy-summon-killed";
            const string modelName = "Void_Annie_Tibbers_Model";
            const string deathState = "Void_Annie_Tibbers_Death";
            const byte killed = (byte)AbilityKit.Demo.Moba.Share.ActorDespawnReason.SummonKilled;
            var existing = FindPreviewEffects(modelName).ToArray();
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                var preview = LoadEnemyLifecyclePreview(window, caseId);
                var rollback = preview.Rollback;
                var checkpoint = rollback.CheckpointFrame;
                var frontier = rollback.ReplayTarget;
                var actorId = EnemySummonIds(rollback.Authority.Frames[checkpoint]).Single();
                Assert.That(EnemySummonIds(preview.Timeline.Frames[checkpoint]), Is.EqualTo(new[] { actorId }));
                Assert.That(EnemySummonIds(rollback.Prediction.Frames[frontier]), Is.EqualTo(new[] { actorId }));
                Assert.That(DespawnFrames(rollback.Prediction, actorId), Is.Empty);
                var deathFrame = DespawnFrames(rollback.Authority, actorId).Single();
                Assert.That(deathFrame, Is.InRange(rollback.LateInputFrame, frontier));
                Assert.That(rollback.Authority.Frames.Skip(deathFrame).SelectMany(EnemySummonIds), Is.Empty);
                var caughtUpActor = preview.Timeline.Frames[frontier].Actors.Single(actor => actor.Projection.ActorId == actorId);
                Assert.That(caughtUpActor.Projection.Hp, Is.Zero);
                var cleanupFrame = DespawnFrames(preview.Timeline, actorId).Single();
                Assert.That(cleanupFrame, Is.EqualTo(frontier + 1));
                Assert.That(preview.Timeline.Frames.Skip(cleanupFrame).SelectMany(EnemySummonIds), Is.Empty);

                var predictionEnd = SeekBeforeEnemyLifecycleCorrection(window, preview);
                var mismatched = Models();
                Assert.That(mismatched, Has.Length.EqualTo(2));
                var authority = mismatched.Single(model => Animation(model).shortNameHash == Animator.StringToHash(deathState));
                var livingPrediction = mismatched.Single(model => model != authority);
                var deathProgress = Animation(authority).normalizedTime;
                Assert.That(deathProgress, Is.InRange(.01f, .99f));

                window.Seek(predictionEnd + 1);
                Assert.That(window.ComparisonFrames, Is.EqualTo((frontier, frontier)));
                Assert.That(livingPrediction == null, Is.True);
                var corrected = Models();
                Assert.That(corrected, Has.Length.EqualTo(2));
                Assert.That(corrected, Does.Contain(authority));
                var correctedModel = corrected.Single(model => model != authority);
                AssertPreviewAnimation(correctedModel.GetComponentInChildren<Animator>(), deathState);
                var correctedProgress = Animation(correctedModel).normalizedTime;
                Assert.That(correctedProgress, Is.EqualTo(deathProgress).Within(.02f));
                window.Seek(predictionEnd + 2);
                Assert.That(window.ComparisonFrames, Is.EqualTo((cleanupFrame, cleanupFrame)));
                Assert.That(Models(), Is.EquivalentTo(new[] { correctedModel, authority }));
                AssertPreviewAnimation(correctedModel.GetComponentInChildren<Animator>(), deathState);
                Assert.That(Animation(correctedModel).normalizedTime, Is.GreaterThan(correctedProgress));

                window.Seek(window.ComparisonSteps.Count - 1);
                Assert.That(Models(), Is.Empty);
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }

            Transform[] Models() => FindPreviewEffects(modelName).Except(existing).ToArray();

            static AnimatorStateInfo Animation(Transform model) => model.GetComponentInChildren<Animator>().GetCurrentAnimatorStateInfo(0);

            static IEnumerable<int> EnemySummonIds(BattlePresentationFrame frame) => frame.Actors
                .Where(actor => actor.Projection.Code == 30030502 && actor.Projection.TeamId == 2)
                .Select(actor => actor.Projection.ActorId);

            static IEnumerable<int> DespawnFrames(PreviewTimeline<BattlePresentationFrame> timeline, int actorId) =>
                timeline.Frames.SelectMany((frame, index) => frame.Despawns
                    .Where(entry => entry.ActorId == actorId && entry.Reason == killed).Select(_ => index));
        }

        private static MobaBattleScenarioCapture.Result LoadEnemyLifecyclePreview(MobaSkillPreviewWindow window, string caseId)
        {
            window.RefreshLibrary();
            var entry = window.GetRollbackExamples().Single(item => item.CaseId == caseId);
            Assert.That(BattleScenarioEditorIntegration.AlternateSkillPreview?.Invoke(entry.Tags)?.Label, Is.EqualTo("帧同步回滚"));
            return window.GetPreview(entry.Path, frameRollback: true);
        }

        private static int SeekBeforeEnemyLifecycleCorrection(MobaSkillPreviewWindow window, MobaBattleScenarioCapture.Result preview)
        {
            window.LoadPlayback(preview);
            window.SetQuickCorrection(true);
            var steps = window.ComparisonSteps.ToList();
            var predictionEnd = steps.FindLastIndex(step => step.Phase == RollbackPhase.Prediction);
            Assert.That(predictionEnd, Is.GreaterThanOrEqualTo(0));
            Assert.That(steps[predictionEnd + 1].Phase, Is.EqualTo(RollbackPhase.CaughtUp));
            window.Seek(predictionEnd);
            window.SetSameFrame(true);
            var frontier = preview.Rollback.ReplayTarget;
            Assert.That(window.ComparisonFrames, Is.EqualTo((frontier, frontier)));
            return predictionEnd;
        }

        [Test]
        public void FrameSyncEnemyKnockback_GragasRQuickCorrectionSnapsLocalModelToAuthority()
        {
            const string caseId = "gragas-r-frame-knockback";
            const string modelName = "Void_Annie_Model";
            var path = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), caseId);
            var existing = FindPreviewEffects(modelName).ToArray();
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                var preview = window.GetPreview(path, frameRollback: true);
                var rollback = preview.Rollback;
                var initial = LocalRole(rollback.Prediction.Frames[rollback.CheckpointFrame]);
                var predicted = LocalRole(rollback.Prediction.Frames[rollback.ReplayTarget]);
                var authority = LocalRole(rollback.Authority.Frames[rollback.ReplayTarget]);
                Assert.That(predicted.PosZ, Is.EqualTo(initial.PosZ).Within(0.001f));
                Assert.That(predicted.Hp, Is.EqualTo(initial.Hp));
                Assert.That(authority.PosZ - predicted.PosZ, Is.GreaterThan(4f));
                Assert.That(authority.Hp, Is.LessThan(predicted.Hp));
                Assert.That(rollback.Authority.Frames.Skip(rollback.ReplayTarget).Select(frame => LocalRole(frame).PosZ),
                    Is.All.EqualTo(authority.PosZ).Within(0.001f), "快速纠正应切到击退已结束的位置。");
                Assert.That(rollback.Steps.Any(step => step.Phase == RollbackPhase.Replay), Is.True);

                window.LoadPlayback(preview);
                window.SetQuickCorrection(true);
                var steps = window.ComparisonSteps.ToList();
                var predictionEnd = steps.FindLastIndex(step => step.Phase == RollbackPhase.Prediction);
                Assert.That(predictionEnd, Is.GreaterThanOrEqualTo(0));
                Assert.That(steps[predictionEnd + 1].Phase, Is.EqualTo(RollbackPhase.CaughtUp));
                window.Seek(predictionEnd);
                window.SetSameFrame(true);
                Assert.That(window.ComparisonFrames, Is.EqualTo((rollback.ReplayTarget, rollback.ReplayTarget)));
                Assert.That(ModelPositions(), Is.EqualTo(new[] { predicted.PosZ, authority.PosZ }).Within(0.001f));

                window.Seek(predictionEnd + 1);
                Assert.That(window.ComparisonFrames, Is.EqualTo((rollback.ReplayTarget, rollback.ReplayTarget)));
                Assert.That(ModelPositions(), Is.EqualTo(new[] { authority.PosZ, authority.PosZ }).Within(0.001f));
                var health = window.GetComparisonHealth().Single(row => row.ActorId == initial.ActorId);
                Assert.That((health.Client, health.Authority), Is.EqualTo((authority.Hp, authority.Hp)));
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }

            static AbilityKit.Network.Battle.Projection.ActorProjectionData LocalRole(BattlePresentationFrame frame) =>
                frame.Actors.Single(actor => actor.Projection.Code == 3003 && actor.Projection.TeamId == 1).Projection;

            float[] ModelPositions() => FindPreviewEffects(modelName).Except(existing)
                .Select(model => model.position.z).OrderBy(position => position).ToArray();
        }

        [Test]
        public void FrameSyncLuxQ_LateAuthorityRestoresAndReplaysWithoutDuplicateHit()
        {
            var path = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), "lux-q-frame-rollback");
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            using var stage = new BattlePreviewStage();
            try
            {
                var preview = window.GetPreview(path, frameRollback: true);
                Assert.That(window.GetPreview(path, frameRollback: true), Is.SameAs(preview));
                var rollback = preview.Rollback;
                Assert.That(rollback, Is.Not.Null);
                var phases = rollback.Steps;
                var late = phases.Single(item => item.Phase == MobaBattleScenarioCapture.RollbackPhase.LateAuthority);
                var restore = phases.Single(item => item.Phase == MobaBattleScenarioCapture.RollbackPhase.Restore);
                var caughtUp = phases.Single(item => item.Phase == MobaBattleScenarioCapture.RollbackPhase.CaughtUp);
                Assert.That(late.LogicFrame, Is.EqualTo(rollback.ReplayTarget));
                Assert.That(late.ConfirmedFrame, Is.EqualTo(rollback.LateInputFrame - 1));
                Assert.That(restore.LogicFrame, Is.EqualTo(late.ConfirmedFrame));
                Assert.That(restore.UsesPredictionTrack, Is.False);
                Assert.That(rollback.AuthorityCommandCount, Is.EqualTo(1));
                Assert.That(phases.Where(item => item.Phase == MobaBattleScenarioCapture.RollbackPhase.Replay)
                    .Select(item => item.LogicFrame), Is.EqualTo(Enumerable.Range(rollback.LateInputFrame,
                        rollback.ReplayTarget - rollback.LateInputFrame + 1)));
                Assert.That(caughtUp.ConfirmedFrame, Is.EqualTo(caughtUp.LogicFrame).And.EqualTo(late.LogicFrame));
                Assert.That(rollback.Prediction.Frames.SelectMany(sample => sample.Projectiles), Is.Empty);
                Assert.That(preview.Timeline.Frames.SelectMany(sample => sample.Projectiles)
                    .Count(entry => entry.Kind == (int)ProjectileEventKind.Hit), Is.EqualTo(1));
                int spawn = FindFrame(preview.Timeline, sample => sample.Projectiles.Any(entry => entry.Kind == (int)ProjectileEventKind.Spawn));
                Assert.That(spawn, Is.InRange(rollback.LateInputFrame, rollback.ReplayTarget));
                var startHp = TargetHp(preview.Timeline.Frames[0]);
                Assert.That(TargetHp(rollback.Prediction.Frames[late.LogicFrame]), Is.EqualTo(startHp));
                Assert.That(TargetHp(preview.Timeline.Frames.Last()), Is.LessThan(startHp));

                stage.Load(rollback.Prediction);
                stage.Advance(late.LogicFrame);
                stage.Load(preview.Timeline);
                stage.Advance(restore.LogicFrame);
                Assert.That(stage.ActiveEffects, Is.Zero);
                stage.Advance(spawn);
                Assert.That(stage.ActiveEffects, Is.GreaterThan(0));
                stage.Advance(restore.LogicFrame);
                Assert.That(stage.ActiveEffects, Is.Zero, "回看检查点不能保留重演产生的特效。");
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }

            float TargetHp(BattlePresentationFrame sample) => sample.Actors.Single(actor => actor.Projection.TeamId == 2).Projection.Hp;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FrameSyncLocalMovement_ShowsImmediateResponseAndAuthorityComparison(bool mismatch)
        {
            var path = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), "annie-r-tibbers-follow");
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                var input = mismatch ? PredictionInput.OppositeMovement : PredictionInput.Match;
                var preview = window.GetPreview(path, frameRollback: true, input);
                Assert.That(window.GetPreview(path, frameRollback: true, input), Is.SameAs(preview));
                var rollback = preview.Rollback;
                Assert.That(rollback.Authority, Is.Not.SameAs(preview.Timeline));
                var initial = PositionZ(rollback.Prediction.Frames[rollback.LateInputFrame - 1]);
                Assert.That(rollback.FirstFeedbackFrame, Is.InRange(rollback.LateInputFrame, rollback.ReplayTarget - 1));
                Assert.That(PositionZ(rollback.Prediction.Frames[rollback.FirstFeedbackFrame]), Is.LessThan(initial));
                var frontier = rollback.ReplayTarget;
                var authority = rollback.Authority.Frames[frontier];
                Assert.That(PositionZ(authority), mismatch ? Is.GreaterThan(initial) : Is.LessThan(initial));
                Assert.That(MobaBattleScenarioCapture.RoleProjectionsMatch(rollback.Prediction.Frames[frontier], authority), Is.EqualTo(!mismatch));
                Assert.That(MobaBattleScenarioCapture.RoleProjectionsMatch(preview.Timeline.Frames[frontier], authority), Is.True);
                Assert.That(rollback.Steps.Select(step => step.AuthorityFrame), Is.Ordered);
                Assert.That(rollback.Steps.Any(step => step.Phase == RollbackPhase.Restore), Is.EqualTo(mismatch));

                window.LoadPlayback(preview);
                var steps = rollback.Steps.ToList();
                var compare = steps.FindIndex(step => step.Phase == (mismatch ? RollbackPhase.Restore : RollbackPhase.AuthorityMatch));
                window.Seek(compare);
                var clientFrame = mismatch ? rollback.CheckpointFrame : frontier;
                Assert.That(window.ComparisonFrames, Is.EqualTo((clientFrame, frontier)));
                window.SetSameFrame(true);
                Assert.That(window.ComparisonFrames, Is.EqualTo((clientFrame, clientFrame)));
                window.SetSameFrame(false);
                Assert.That(window.ComparisonFrames, Is.EqualTo((clientFrame, frontier)));
                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.CaughtUp));
                Assert.That(window.ComparisonFrames, Is.EqualTo((frontier, frontier)));

                float PositionZ(BattlePresentationFrame sample) =>
                    sample.Actors.Single(actor => actor.Projection.ActorId == rollback.LocalActorId).Projection.PosZ;
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        [Test]
        public void PreviewFloor_RendersOriginalColorAfterTemporaryMaterialIsLost()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("需要图形设备校验地面的实际渲染颜色。");

            var existingRenderers = Resources.FindObjectsOfTypeAll<MeshRenderer>().ToHashSet();
            using var stage = new BattlePreviewStage();
            var floor = Resources.FindObjectsOfTypeAll<MeshRenderer>().Single(renderer =>
                !existingRenderers.Contains(renderer) && EditorSceneManager.IsPreviewSceneObject(renderer) &&
                renderer.name == "Skill preview floor");
            var frames = new List<BattlePresentationFrame>
            {
                new(Array.Empty<BattlePresentationFrame.ActorSample>(), Array.Empty<CharacterActionData>(),
                    Array.Empty<MobaPresentationCueSnapshotEntry>(), Array.Empty<MobaProjectileEventSnapshotEntry>(),
                    Array.Empty<MobaActorDespawnSnapshotEntry>()),
            };
            stage.Load(new PreviewTimeline<BattlePresentationFrame>(30, frames), new Bounds(Vector3.zero, new Vector3(8f, 0f, 8f)));

            var originalColor = ReadFloorColor();
            Assert.That(originalColor.r, Is.GreaterThan(45), "视口中心应采到蓝灰色地面，不是背景。");
            Assert.That(originalColor.r, Is.LessThan(originalColor.g));
            Assert.That(originalColor.g, Is.LessThan(originalColor.b));

            UnityEngine.Object.DestroyImmediate(floor.sharedMaterial);
            Assert.That(floor.sharedMaterial == null, Is.True);
            Assert.That(ReadFloorColor(), Is.EqualTo(originalColor), "材质失效后也应恢复为原来的地面颜色。");
            Assert.That(floor.sharedMaterial.hideFlags.HasFlag(HideFlags.DontUnloadUnusedAsset), Is.True);

            Color32 ReadFloorColor()
            {
                var image = stage.RenderStill(new Rect(0, 0, 320, 180));
                try { return image.GetPixel(image.width / 2, image.height / 2); }
                finally { UnityEngine.Object.DestroyImmediate(image); }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FrameSyncLocalCast_ShowsWindupThenKeepsOneFlightOrWithdrawsWindup(bool omitted)
        {
            var path = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), "lux-q-frame-rollback");
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            using var stage = new BattlePreviewStage();
            try
            {
                var preview = window.GetPreview(path, frameRollback: true, omitted ? PredictionInput.OmitCast : PredictionInput.Match);
                var rollback = preview.Rollback;
                var windup = rollback.FirstFeedbackFrame;
                var spawn = FindFrame(rollback.Prediction, frame => frame.Projectiles.Any(entry => entry.Kind == (int)ProjectileEventKind.Spawn));
                Assert.That(windup, Is.InRange(rollback.LateInputFrame, rollback.ReplayTarget - 1));
                if (omitted) Assert.That(spawn, Is.EqualTo(-1), "应在预测投射物创建前撤销前摇。");
                else Assert.That(spawn, Is.InRange(windup + 1, rollback.ReplayTarget));
                Assert.That(ActionAt(rollback.Prediction.Frames[windup]), Is.EqualTo(30070201));
                Assert.That(ActionAt(rollback.Authority.Frames[windup]), Is.EqualTo(omitted ? 0 : 30070201));
                Assert.That(rollback.Steps.Any(step => step.Phase == RollbackPhase.Restore), Is.EqualTo(omitted));
                Assert.That(rollback.AuthorityCommandCount, Is.EqualTo(omitted ? 0 : 1));
                foreach (var track in new[] { preview.Timeline, rollback.Authority })
                {
                    Assert.That(track.Frames.SelectMany(frame => frame.Projectiles).Count(entry => entry.Kind == (int)ProjectileEventKind.Spawn),
                        Is.EqualTo(omitted ? 0 : 1));
                    Assert.That(track.Frames.SelectMany(frame => frame.Projectiles).Count(entry => entry.Kind == (int)ProjectileEventKind.Hit),
                        Is.EqualTo(omitted ? 0 : 1));
                }
                if (omitted)
                {
                    Assert.That(ActionAt(preview.Timeline.Frames[windup]), Is.Zero);
                    var framing = stage.MeasureFraming(true, rollback.Prediction, preview.Timeline);
                    stage.Load(rollback.Prediction, framing);
                    stage.Advance(rollback.ReplayTarget);
                    if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                    {
                        var rect = new Rect(0, 0, 480, 270);
                        Texture2D before = null, after = null;
                        try
                        {
                            before = stage.RenderStill(rect);
                            stage.Load(preview.Timeline, framing);
                            stage.Advance(rollback.ReplayTarget);
                            after = stage.RenderStill(rect);
                            Assert.That(before.GetPixels32().Zip(after.GetPixels32(), (left, right) => !left.Equals(right))
                                .Count(changed => changed), Is.GreaterThan(40));
                            Assert.That(stage.ActiveEffects, Is.Zero);
                        }
                        finally
                        {
                            UnityEngine.Object.DestroyImmediate(before);
                            UnityEngine.Object.DestroyImmediate(after);
                        }
                    }
                }
                else
                {
                    stage.Load(rollback.Prediction);
                    stage.Advance(spawn);
                    Assert.That(stage.ActiveEffects, Is.GreaterThan(0));
                }

                int ActionAt(BattlePresentationFrame sample) =>
                    sample.Actors.Single(actor => actor.Projection.ActorId == rollback.LocalActorId).Action.SkillId;
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        [Test]
        public void FrameSyncProjectileDodge_ReplaysInFlightProjectileAndWithdrawsPredictedDamage()
        {
            const string impactName = "Lux_DarkStar_Q_Hit";
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.RefreshLibrary();
                var entry = window.GetRollbackExamples().Single(item => item.CaseId == "lux-q-dodge-frame-rollback");
                Assert.That(BattleScenarioEditorIntegration.AlternateSkillPreview?.Invoke(entry.Tags)?.Label, Is.EqualTo("帧同步回滚"));
                var preview = window.GetPreview(entry.Path, frameRollback: true);
                var rollback = preview.Rollback;
                Assert.That(rollback.AuthorityCommandCount, Is.EqualTo(1));
                Assert.That(rollback.Steps.Count(step => step.Phase == RollbackPhase.Restore), Is.EqualTo(1));
                var launch = rollback.Prediction.Frames.SelectMany(frame => frame.Projectiles)
                    .Single(projectile => projectile.Kind == (int)ProjectileEventKind.Spawn);
                Assert.That(FindFrame(rollback.Prediction, frame => frame.Projectiles.Any(projectile =>
                    projectile.Kind == (int)ProjectileEventKind.Spawn)), Is.InRange(1, rollback.CheckpointFrame));
                Assert.That(rollback.Prediction.Frames[rollback.CheckpointFrame].Actors.Any(actor =>
                    actor.Projection.ActorId == launch.ProjectileActorId && actor.Projection.Kind == (int)SpawnEntityKind.Projectile), Is.True);
                var initialTarget = Target(rollback.Authority.Frames[0]);
                var hp = initialTarget.Hp;
                Assert.That(Count(rollback.Prediction, ProjectileEventKind.Hit), Is.EqualTo(1));
                Assert.That(Target(rollback.Prediction.Frames[rollback.ReplayTarget]).Hp, Is.LessThan(hp));
                foreach (var track in new[] { preview.Timeline, rollback.Authority })
                {
                    Assert.That(Count(track, ProjectileEventKind.Spawn), Is.EqualTo(1));
                    Assert.That(Count(track, ProjectileEventKind.Hit), Is.Zero);
                    Assert.That(Count(track, ProjectileEventKind.Exit), Is.EqualTo(1));
                    Assert.That(track.Frames.Select(frame => Target(frame).Hp), Is.All.EqualTo(hp));
                    Assert.That(Target(track.Frames[rollback.ReplayTarget]).PosX,
                        Is.GreaterThan(Target(rollback.Prediction.Frames[rollback.ReplayTarget]).PosX));
                }

                window.LoadPlayback(preview);
                var steps = rollback.Steps.ToList();
                var late = steps.FindIndex(step => step.Phase == RollbackPhase.LateAuthority);
                var restore = steps.FindIndex(step => step.Phase == RollbackPhase.Restore);
                Assert.That(restore, Is.EqualTo(late + 1));
                var predictedHit = FindFrame(rollback.Prediction, frame => frame.Projectiles.Any(projectile =>
                    projectile.ProjectileId == launch.ProjectileId && projectile.Kind == (int)ProjectileEventKind.Hit));
                var predictionStep = steps.FindIndex(step => step.Phase == RollbackPhase.Prediction && step.LogicFrame == predictedHit);
                Assert.That(predictionStep, Is.GreaterThanOrEqualTo(0));
                window.Seek(predictionStep);
                var predictedImpact = FindPreviewEffect(impactName);
                Assert.That(predictedImpact, Is.Not.Null, "命中当帧应创建且仅创建一份预测命中特效。");
                window.Seek(late);
                Assert.That(window.ComparisonFrames, Is.EqualTo((rollback.ReplayTarget, rollback.ReplayTarget)));
                var mismatch = window.GetComparisonHealth().Single(row => row.ActorId == initialTarget.ActorId);
                Assert.That(mismatch.Client, Is.LessThan(mismatch.Authority));
                window.Seek(restore);
                Assert.That(predictedImpact == null, Is.True, "切到恢复轨时必须销毁旧的命中特效实例。");
                Assert.That(FindPreviewEffects(impactName), Is.Empty);
                Assert.That(window.ComparisonFrames, Is.EqualTo((rollback.CheckpointFrame, rollback.ReplayTarget)));
                Assert.That(window.GetComparisonHealth().Single(row => row.ActorId == initialTarget.ActorId).Client, Is.EqualTo(hp));
                for (var index = restore + 1; index < steps.Count && steps[index].Phase == RollbackPhase.Replay; index++)
                {
                    window.Seek(index);
                    Assert.That(FindPreviewEffects(impactName), Is.Empty, $"重演帧 {steps[index].LogicFrame} 不应补播旧命中特效。");
                }
                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.CaughtUp));
                Assert.That(window.ComparisonFrames, Is.EqualTo((rollback.ReplayTarget, rollback.ReplayTarget)));
                var caughtUp = window.GetComparisonHealth().Single(row => row.ActorId == initialTarget.ActorId);
                Assert.That((caughtUp.Client, caughtUp.Authority), Is.EqualTo((hp, hp)));
                Assert.That(FindPreviewEffects(impactName), Is.Empty);
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }

            AbilityKit.Network.Battle.Projection.ActorProjectionData Target(BattlePresentationFrame frame) =>
                frame.Actors.Single(actor => actor.Projection.Code == 1001 && actor.Projection.Kind != (int)SpawnEntityKind.Projectile).Projection;
            int Count(PreviewTimeline<BattlePresentationFrame> track, ProjectileEventKind kind) =>
                track.Frames.SelectMany(frame => frame.Projectiles).Count(projectile => projectile.Kind == (int)kind);
        }

        [Test]
        public void FrameSyncProjectileLifecycle_AlignsBarrelExitAfterReplay()
        {
            const string barrelName = "Q_Barrel";
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.RefreshLibrary();
                var entry = window.GetRollbackExamples().Single(item => item.CaseId == "gragas-q");
                var preview = window.GetPreview(entry.Path, frameRollback: true);
                var steps = preview.Rollback.Steps.ToList();
                var launch = preview.Rollback.Prediction.Frames.SelectMany(frame => frame.Projectiles)
                    .Single(item => item.Kind == (int)ProjectileEventKind.Spawn && item.TemplateId == 32050201);
                var exit = FindFrame(preview.Rollback.Authority, frame => frame.Projectiles.Any(item =>
                    item.Kind == (int)ProjectileEventKind.Exit && item.ProjectileId == launch.ProjectileId));
                Assert.That(exit, Is.InRange(preview.Rollback.LateInputFrame, preview.Rollback.ReplayTarget));
                window.LoadPlayback(preview);

                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.LateAuthority));
                var mismatch = window.GetComparisonProjectileLifecycle().Single();
                Assert.That((mismatch.ActorId, mismatch.ProjectileId), Is.EqualTo((launch.ProjectileActorId, launch.ProjectileId)));
                Assert.That(mismatch.Client, Is.EqualTo((true, (int?)null)));
                Assert.That(mismatch.Authority.ExitFrame, Is.EqualTo(exit));
                Assert.That(FindPreviewEffects(barrelName).Count(), Is.EqualTo(1), "权威已退场，只剩预测视口的酒桶。");

                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.Restore));
                Assert.That(window.GetComparisonProjectileLifecycle().Single().Authority.ExitFrame, Is.EqualTo(exit));
                window.SetSameFrame(true);
                var checkpoint = window.GetComparisonProjectileLifecycle().Single();
                Assert.That(checkpoint.Client, Is.EqualTo((true, (int?)null)));
                Assert.That(checkpoint.Authority, Is.EqualTo(checkpoint.Client));
                Assert.That(FindPreviewEffects(barrelName).Count(), Is.EqualTo(2), "回看同一检查点时两侧的酒桶都应在场。");

                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.CaughtUp));
                var caughtUp = window.GetComparisonProjectileLifecycle().Single();
                Assert.That(caughtUp.Client.ExitFrame, Is.EqualTo(exit));
                Assert.That(caughtUp.Authority.ExitFrame, Is.EqualTo(exit));
                var (clientFrame, authorityFrame) = window.ComparisonFrames;
                Assert.That(clientFrame, Is.EqualTo(authorityFrame));
                Assert.That(caughtUp.Client.ActorProjected, Is.EqualTo(IsProjected(preview.Timeline.Frames[clientFrame])));
                Assert.That(caughtUp.Authority.ActorProjected, Is.EqualTo(IsProjected(preview.Rollback.Authority.Frames[authorityFrame])));
                Assert.That(FindPreviewEffects(barrelName), Is.Empty, "追平后两侧都已退场。");
                window.Seek(steps.Count - 1);
                var settled = window.GetComparisonProjectileLifecycle().Single();
                Assert.That(settled.Client.ExitFrame, Is.EqualTo(exit));
                Assert.That(settled.Authority.ExitFrame, Is.EqualTo(exit));
                Assert.That(FindPreviewEffects(barrelName), Is.Empty);

                bool IsProjected(BattlePresentationFrame frame) => frame.Actors.Any(actor =>
                    actor.Projection.ActorId == launch.ProjectileActorId);
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        [Test]
        public void FrameSyncOpponentOverlap_ReplaysRemoteDashWithoutDuplicatingLocalCast()
        {
            const int spell = 30030301;
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.RefreshLibrary();
                var entry = window.GetRollbackExamples().Single(item => item.CaseId == "annie-w-gragas-e-frame-miss");
                Assert.That(BattleScenarioEditorIntegration.AlternateSkillPreview?.Invoke(entry.Tags)?.Label, Is.EqualTo("帧同步回滚"));
                var preview = window.GetPreview(entry.Path, frameRollback: true);
                var rollback = preview.Rollback;
                Assert.That(rollback.HasOverlappingLocalInput, Is.True);
                Assert.That(rollback.FirstFeedbackFrame, Is.EqualTo(rollback.LocalInputFrame));
                Assert.That(rollback.FirstFeedbackFrame, Is.LessThan(rollback.ReplayTarget));
                Assert.That(LocalActor(rollback.Prediction.Frames[rollback.FirstFeedbackFrame]).Action.SkillId, Is.EqualTo(spell));
                Assert.That(rollback.LocalAuthorityDisposition, Is.EqualTo(AbilityKit.Demo.Moba.Services.MobaFrameInputDisposition.Executed));
                Assert.That(rollback.Steps.Count(step => step.Phase == RollbackPhase.Restore), Is.EqualTo(1));
                var authority = rollback.Authority.Frames[rollback.ReplayTarget];
                Assert.That(OpponentX(authority), Is.GreaterThan(OpponentX(rollback.Prediction.Frames[rollback.ReplayTarget])));
                Assert.That(MobaBattleScenarioCapture.RoleProjectionsMatch(preview.Timeline.Frames[rollback.ReplayTarget], authority), Is.True);

                var baselineHp = LocalActor(rollback.Authority.Frames[0]).Projection.Hp;
                Assert.That(FindFrame(rollback.Authority, frame => LocalActor(frame).Projection.Hp < baselineHp), Is.EqualTo(-1));
                var baselineTargetHp = TargetHp(rollback.Authority.Frames[0]);
                foreach (var track in new[] { preview.Timeline, rollback.Authority })
                {
                    var casting = track.Frames.Select(frame => LocalActor(frame).Action.SkillId == spell).ToArray();
                    Assert.That(casting.Skip(1).Where((active, index) => active && !casting[index]).Count(), Is.EqualTo(1));
                    var targetHp = track.Frames.Select(TargetHp).ToArray();
                    Assert.That(targetHp.Last(), Is.LessThan(baselineTargetHp));
                    Assert.That(targetHp.Skip(1).Where((hp, index) => hp < targetHp[index]).Count(), Is.EqualTo(1));
                }

                window.LoadPlayback(preview);
                var steps = rollback.Steps.ToList();
                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.Restore));
                Assert.That(window.ComparisonFrames, Is.EqualTo((rollback.CheckpointFrame, rollback.ReplayTarget)));
                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.CaughtUp));
                Assert.That(window.ComparisonFrames, Is.EqualTo((rollback.ReplayTarget, rollback.ReplayTarget)));

                BattlePresentationFrame.ActorSample LocalActor(BattlePresentationFrame frame) =>
                    frame.Actors.Single(actor => actor.Projection.ActorId == rollback.LocalActorId);
                float TargetHp(BattlePresentationFrame frame) => frame.Actors.Single(actor => actor.Projection.Code == 1001).Projection.Hp;
                float OpponentX(BattlePresentationFrame frame) => frame.Actors.Single(actor => actor.Projection.Code == 3005).Projection.PosX;
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        /// <summary>
        /// 验证架枪后迟到的开火输入重演同一动作，并且只提交一次枪口表现和弹体。
        /// </summary>
        /// <summary>
        /// 验证保留最后一发仍会自然关镜，清理扇形并恢复移动和普攻，回拖能重现退出。
        /// </summary>
        [Test]
        public void JhinR_PreviewPartialExpiryClearsAimAndResumesMovement()
        {
            const int modeVfx = 90013021;
            const string aimGround = "Jhin_Battlecast_R_Ground";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("jhin-r-partial-expiry", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var start = FindFrame(timeline, sample => sample.Cues.Any(cue =>
                cue.VfxId == modeVfx && cue.Stage == (int)PresentationCueStage.Started));
            var expiry = FindFrame(timeline, sample => sample.Cues.Any(cue =>
                cue.VfxId == modeVfx && cue.Stage == (int)PresentationCueStage.Expired));
            Assert.That(start, Is.Positive);
            Assert.That(expiry - start, Is.EqualTo(15 * timeline.TickRate).Within(1));
            var shots = timeline.Frames.SelectMany((sample, frame) => sample.Projectiles
                .Where(entry => entry.Kind == (int)ProjectileEventKind.Spawn && entry.TemplateId is 32010401 or 32010402)
                .Select(entry => (Frame: frame, entry.TemplateId))).ToArray();
            Assert.That(shots.Select(shot => shot.TemplateId), Is.EqualTo(new[] { 32010401, 32010401, 32010401 }));
            Assert.That(shots[^1].Frame, Is.LessThan(expiry));
            var attack = FindFrame(timeline, sample => Actor(sample).Action.SkillId == 30010601);
            Assert.That(attack, Is.GreaterThan(expiry));
            var moveInput = Mathf.RoundToInt(15f * timeline.TickRate);
            var afterExpiry = expiry + Mathf.RoundToInt(.2f * timeline.TickRate);
            Assert.That(Actor(timeline.Frames[expiry - 1]).Projection.PosX,
                Is.EqualTo(Actor(timeline.Frames[moveInput]).Projection.PosX));
            Assert.That(Actor(timeline.Frames[afterExpiry]).Projection.PosX,
                Is.GreaterThan(Actor(timeline.Frames[expiry - 1]).Projection.PosX));
            Assert.That(Actor(timeline.Frames[attack]).Action.ModeId, Is.EqualTo("normal"));

            stage.Load(timeline);
            stage.Advance(expiry - 1);
            Assert.That(FindPreviewEffect(aimGround), Is.Not.Null);
            stage.Advance(expiry);
            Assert.That(FindPreviewEffect(aimGround), Is.Null);
            stage.Advance(attack);
            Assert.That(FindPreviewEffect(aimGround), Is.Null);
            stage.Advance(expiry - 1);
            Assert.That(FindPreviewEffect(aimGround), Is.Not.Null);
            stage.Advance(expiry);
            Assert.That(FindPreviewEffect(aimGround), Is.Null);
            Assert.That(stage.MissingResources, Is.Zero);

            BattlePresentationFrame.ActorSample Actor(BattlePresentationFrame sample) =>
                sample.Actors.Single(actor => actor.Projection.Code == 3001);
        }

        [Test]
        public void FrameSyncEnemyAim_JhinRQuickCorrectionSnapsToAimingAnimation()
        {
            const string aimPath = "life/alive/action/r.aiming";
            const string modelName = "Jhin_Battlecast_Model";
            var existing = FindPreviewEffects(modelName).ToArray();
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.RefreshLibrary();
                var entry = window.GetRollbackExamples().Single(item => item.CaseId == "jhin-r-frame-aiming");
                Assert.That(BattleScenarioEditorIntegration.AlternateSkillPreview?.Invoke(entry.Tags)?.Label, Is.EqualTo("帧同步回滚"));
                var preview = window.GetPreview(entry.Path, frameRollback: true);
                var rollback = preview.Rollback;
                var frontier = rollback.ReplayTarget;
                var predicted = EnemyAction(rollback.Prediction.Frames[frontier]);
                var authority = EnemyAction(rollback.Authority.Frames[frontier]);
                var corrected = EnemyAction(preview.Timeline.Frames[frontier]);
                Assert.That(predicted.Path, Is.EqualTo(EnemyAction(rollback.Prediction.Frames[rollback.CheckpointFrame]).Path));
                Assert.That(predicted.Path, Is.Not.EqualTo(aimPath));
                Assert.That(authority.Path, Is.EqualTo(aimPath));
                Assert.That((corrected.ModeId, corrected.Path, corrected.LocalFrame),
                    Is.EqualTo((authority.ModeId, authority.Path, authority.LocalFrame)));
                Assert.That(rollback.Steps.Any(step => step.Phase == RollbackPhase.Replay), Is.True);
                foreach (var track in new[] { rollback.Prediction, rollback.Authority, preview.Timeline })
                    Assert.That(track.Frames.SelectMany(frame => frame.Projectiles), Is.Empty);

                window.LoadPlayback(preview);
                window.SetQuickCorrection(true);
                var steps = window.ComparisonSteps.ToList();
                var predictionEnd = steps.FindLastIndex(step => step.Phase == RollbackPhase.Prediction);
                Assert.That(predictionEnd, Is.GreaterThanOrEqualTo(0));
                Assert.That(steps[predictionEnd + 1].Phase, Is.EqualTo(RollbackPhase.CaughtUp));
                window.Seek(predictionEnd);
                window.SetSameFrame(true);
                Assert.That(window.ComparisonFrames, Is.EqualTo((frontier, frontier)));
                Assert.That(AimingModels(), Is.EqualTo(1), "纠正前只有权威侧模型在架狙。");

                window.Seek(predictionEnd + 1);
                Assert.That(window.ComparisonFrames, Is.EqualTo((frontier, frontier)));
                Assert.That(AimingModels(), Is.EqualTo(2), "紧接预测末步，两侧模型都应直接处于架狙动画。");
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }

            static AbilityKit.Demo.Moba.Services.StateMachine.MobaCharacterActionState EnemyAction(BattlePresentationFrame frame) =>
                frame.Actors.Single(actor => actor.Projection.Code == 3001 && actor.Projection.TeamId == 2).Action;

            int AimingModels()
            {
                var models = FindPreviewEffects(modelName).Except(existing).ToArray();
                Assert.That(models, Has.Length.EqualTo(2));
                var aimHash = Animator.StringToHash("Spell_R_Idle");
                return models.Count(model => model.GetComponentInChildren<Animator>(true).GetCurrentAnimatorStateInfo(0).shortNameHash == aimHash);
            }
        }

        [TestCase("jhin-r-angled-shots", 30010501, 90013004, 32010401, "Jhin_Battlecast_R_Cast", 2)]
        [TestCase("jhin-r", 30010502, 90031010, 32010402, "Jhin_Battlecast_R_Last_Cast", 1)]
        public void FrameSyncAimedShot_ReplaysActionAndLaunchOnce(string caseId, int shotSkill, int muzzleCue,
            int projectile, string muzzleResource, int totalShots)
        {
            var muzzleName = ResourceRoot($"ChampionVfx/13.Jhin_Battlecast/{muzzleResource}");
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.RefreshLibrary();
                var entry = window.GetRollbackExamples().Single(item => item.CaseId == caseId);
                Assert.That(BattleScenarioEditorIntegration.AlternateSkillPreview?.Invoke(entry.Tags)?.Label, Is.EqualTo("帧同步回滚"));
                var preview = window.GetPreview(entry.Path, frameRollback: true);
                var rollback = preview.Rollback;
                var authority = rollback.Authority;
                var aim = Action(authority.Frames[rollback.CheckpointFrame]);
                Assert.That(aim.Path, Is.Not.Null.And.Not.Empty);
                Assert.That(aim.SkillId, Is.Not.EqualTo(shotSkill));
                var shot = FindFrame(authority, frame => Action(frame).SkillId == shotSkill);
                var launch = FindFrame(authority, frame => frame.Projectiles.Any(IsLaunch));
                var muzzle = FindFrame(authority, frame => frame.Cues.Any(IsMuzzle));
                Assert.That(shot, Is.InRange(rollback.LateInputFrame, rollback.ReplayTarget));
                Assert.That(launch, Is.InRange(shot, rollback.ReplayTarget));
                Assert.That(muzzle, Is.InRange(shot, rollback.ReplayTarget));
                Assert.That(Action(rollback.Prediction.Frames[shot]).Path, Is.EqualTo(aim.Path));
                Assert.That(Action(rollback.Prediction.Frames[shot]).ModeId, Is.EqualTo(aim.ModeId));
                Assert.That(Action(authority.Frames[shot]).Path, Is.Not.EqualTo(aim.Path));
                Assert.That(rollback.Prediction.Frames.SelectMany(frame => frame.Projectiles).Any(IsLaunch), Is.False);
                Assert.That(rollback.Prediction.Frames.SelectMany(frame => frame.Cues).Any(IsMuzzle), Is.False);

                window.LoadPlayback(preview);
                var steps = rollback.Steps.ToList();
                window.SetSameFrame(true);
                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.Prediction && step.LogicFrame == shot));
                Assert.That(window.ComparisonFrames, Is.EqualTo((shot, shot)));
                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.Replay && step.LogicFrame == shot));
                Assert.That(window.ComparisonFrames, Is.EqualTo((shot, shot)));
                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.Prediction && step.LogicFrame == muzzle));
                Assert.That(window.ComparisonFrames, Is.EqualTo((muzzle, muzzle)));
                Assert.That(FindPreviewEffects(muzzleName).Count(), Is.EqualTo(1), "此时只有权威侧已开火。");
                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.Replay && step.LogicFrame == muzzle));
                Assert.That(window.ComparisonFrames, Is.EqualTo((muzzle, muzzle)));
                Assert.That(FindPreviewEffects(muzzleName).Count(), Is.EqualTo(2), "重演到同一帧，两侧各有一次枪口特效。");
                foreach (var frame in Enumerable.Range(shot, rollback.ReplayTarget - shot + 1))
                {
                    var left = Action(preview.Timeline.Frames[frame]);
                    var right = Action(authority.Frames[frame]);
                    Assert.That((left.ModeId, left.Path, left.SkillId, left.LocalFrame),
                        Is.EqualTo((right.ModeId, right.Path, right.SkillId, right.LocalFrame)), $"动作对账帧 {frame}");
                }
                foreach (var track in new[] { preview.Timeline, authority })
                {
                    var throughReplay = track.Frames.Take(rollback.ReplayTarget + 1).ToArray();
                    Assert.That(throughReplay.SelectMany(frame => frame.Projectiles).Count(IsLaunch), Is.EqualTo(1));
                    Assert.That(throughReplay.SelectMany(frame => frame.Cues).Count(IsMuzzle), Is.EqualTo(1));
                    Assert.That(FindFrame(track, frame => frame.Projectiles.Any(IsLaunch)), Is.EqualTo(launch));
                    Assert.That(track.Frames.SelectMany(frame => frame.Projectiles).Count(IsLaunch), Is.EqualTo(totalShots));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }

            static AbilityKit.Demo.Moba.Services.StateMachine.MobaCharacterActionState Action(BattlePresentationFrame frame) =>
                frame.Actors.Single(actor => actor.Projection.Code == 3001).Action;
            bool IsLaunch(MobaProjectileEventSnapshotEntry entry) =>
                entry.TemplateId == projectile && entry.Kind == (int)ProjectileEventKind.Spawn;
            bool IsMuzzle(MobaPresentationCueSnapshotEntry entry) =>
                (entry.VfxId == muzzleCue || entry.TemplateId == muzzleCue) &&
                entry.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed;
        }

        [Test]
        public void FrameSyncChannelCancel_EndsActionAndWarningsWithoutStrike()
        {
            const int channelSkill = 30060501;
            const int warningId = 90036013;
            const int impactId = 90036012;
            var warningName = ResourceRoot("moba/presentation/karthus/R_Warning");
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.RefreshLibrary();
                var entry = window.GetRollbackExamples().Single(item => item.CaseId == "karthus-r-interrupted");
                Assert.That(BattleScenarioEditorIntegration.AlternateSkillPreview?.Invoke(entry.Tags)?.Label, Is.EqualTo("帧同步回滚"));
                var preview = window.GetPreview(entry.Path, frameRollback: true);
                var rollback = preview.Rollback;
                var steps = rollback.Steps.ToList();
                Assert.That(Action(rollback.Authority.Frames[rollback.CheckpointFrame]), Is.EqualTo(channelSkill));
                var release = FindFrame(rollback.Authority, frame => frame.Cues.Any(cue =>
                    (cue.VfxId == warningId || cue.TemplateId == warningId) &&
                    cue.Stage is (int)PresentationCueStage.Removed or (int)PresentationCueStage.Expired));
                Assert.That(release, Is.InRange(rollback.LateInputFrame, rollback.ReplayTarget));
                Assert.That(Action(rollback.Prediction.Frames[rollback.ReplayTarget]), Is.EqualTo(channelSkill));
                Assert.That(Action(rollback.Authority.Frames[rollback.ReplayTarget]), Is.Not.EqualTo(channelSkill));
                window.LoadPlayback(preview);
                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.LateAuthority));
                var warnings = FindPreviewEffects(warningName).ToArray();
                Assert.That(warnings, Has.Length.EqualTo(2), "权威已取消，仅预测侧仍显示两个预警。");
                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.CaughtUp));
                Assert.That(Action(preview.Timeline.Frames[rollback.ReplayTarget]),
                    Is.EqualTo(Action(rollback.Authority.Frames[rollback.ReplayTarget])));
                Assert.That(FindPreviewEffects(warningName), Is.Empty);
                foreach (var track in new[] { preview.Timeline, rollback.Authority })
                {
                    Assert.That(track.Frames.SelectMany(frame => frame.Cues).Any(cue =>
                        cue.VfxId == impactId && cue.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed), Is.False);
                    Assert.That(track.Frames.SelectMany(frame => frame.Actors).Where(actor => actor.Projection.TeamId == 2)
                        .Select(actor => actor.Projection.Hp), Is.All.EqualTo(50000f));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }

            int Action(BattlePresentationFrame frame) => frame.Actors.Single(actor => actor.Projection.Code == 3006).Action.SkillId;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FrameSyncChargePrediction_ConfirmsOnceOrReplaysLateCast(bool lateRemote)
        {
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.RefreshLibrary();
                var entry = window.GetRollbackExamples().Single(item => item.CaseId == "jhin-e-charges");
                Assert.That(BattleScenarioEditorIntegration.AlternateSkillPreview?.Invoke(entry.Tags)?.Label, Is.EqualTo("帧同步回滚"));
                var input = lateRemote ? PredictionInput.LateRemote : PredictionInput.Match;
                Assert.That(MobaSkillPreviewWindow.GetPredictionInputs(entry.Tags), Is.EqualTo(new[] { PredictionInput.LateRemote, PredictionInput.Match }));
                var preview = window.GetPreview(entry.Path, frameRollback: true, input);
                var rollback = preview.Rollback;
                var steps = rollback.Steps.ToList();
                Assert.That(steps.Count(step => step.Phase == RollbackPhase.Restore), Is.EqualTo(lateRemote ? 1 : 0));
                var baseline = Charge(rollback.Authority.Frames[rollback.LateInputFrame - 1]);
                Assert.That(baseline.Count, Is.EqualTo(1));
                Assert.That(baseline.Remaining, Is.Positive);
                window.LoadPlayback(preview);
                window.Seek(steps.FindIndex(step => step.Phase == (lateRemote ? RollbackPhase.LateAuthority : RollbackPhase.AuthorityMatch)));
                var (client, authority) = window.GetComparisonCharges().Single();
                Assert.That((client.Current, authority.Current), Is.EqualTo((lateRemote ? 1 : 0, 0)));
                Assert.That(client.RecoveryRemainingMs, Is.Positive);
                Assert.That(authority.RecoveryRemainingMs, Is.EqualTo(client.RecoveryRemainingMs));
                window.Seek(steps.FindIndex(step => step.Phase == RollbackPhase.CaughtUp));
                (client, authority) = window.GetComparisonCharges().Single();
                Assert.That((client.Current, client.RecoveryRemainingMs), Is.EqualTo((authority.Current, authority.RecoveryRemainingMs)));
                Assert.That(client.Current, Is.Zero);
                var charges = preview.Timeline.Frames.Skip(rollback.LateInputFrame - 1).Select(Charge).ToArray();
                Assert.That(charges, Is.EqualTo(rollback.Authority.Frames.Skip(rollback.LateInputFrame - 1).Select(Charge).ToArray()));
                var recoveries = charges.Zip(charges.Skip(1), (before, after) => after.Count - before.Count)
                    .Where(change => change > 0).ToArray();
                Assert.That(recoveries, Is.Not.Empty);
                Assert.That(recoveries, Is.All.EqualTo(1));
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }

            static (int Count, long Remaining) Charge(BattlePresentationFrame frame)
            {
                var sample = frame.Charges.Single(charge => charge.Slot == 3);
                return (sample.Current, sample.RecoveryRemainingMs);
            }
        }

        [TestCase("annie-r-tibbers-follow", true)]
        [TestCase("gragas-q", true)]
        [TestCase("jhin-e", false)]
        [TestCase("jinx-e", false)]
        [TestCase("karthus-e", true)]
        [TestCase("veigar-e", false)]
        public void FrameSyncExamples_RestoreAndRetainDistinctSkillMechanisms(string caseId, bool liveCheckpoint)
        {
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.RefreshLibrary();
                var example = window.GetRollbackExamples().Single(entry => entry.CaseId == caseId);
                Assert.That(BattleScenarioEditorIntegration.AlternateSkillPreview?.Invoke(example.Tags)?.Label, Is.EqualTo("帧同步回滚"));
                var preview = window.GetPreview(example.Path, frameRollback: true);
                var rollback = preview.Rollback;
                var timeline = preview.Timeline;
                var checkpoint = rollback.CheckpointFrame;
                var caughtUp = rollback.Steps.Single(step => step.Phase == MobaBattleScenarioCapture.RollbackPhase.CaughtUp);
                Assert.That(rollback.CheckpointFrame, Is.EqualTo(rollback.LateInputFrame - 1));
                Assert.That(caughtUp.ConfirmedFrame, Is.EqualTo(rollback.ReplayTarget));
                Assert.That(rollback.Steps.Count(step => step.Phase == MobaBattleScenarioCapture.RollbackPhase.Replay), Is.EqualTo(20));
                Assert.That(rollback.AuthorityCommandCount, Is.EqualTo(1));
                Assert.That(checkpoint > 18, Is.EqualTo(liveCheckpoint));

                switch (caseId)
                {
                    case "annie-r-tibbers-follow":
                        Assert.That(timeline.Frames.Skip(checkpoint).All(frame => frame.Actors.Count(actor => actor.Projection.Code == 30030502) == 1), Is.True);
                        Assert.That(timeline.Frames[rollback.ReplayTarget].Actors.Single(actor => actor.Projection.Code == 3003).Projection.PosZ,
                            Is.LessThan(rollback.Prediction.Frames.Last().Actors.Single(actor => actor.Projection.Code == 3003).Projection.PosZ));
                        break;
                    case "gragas-q":
                        int deployed = FindFrame(timeline, sample => sample.Projectiles.Any(projectile =>
                            projectile.TemplateId == 32050201 && projectile.StatePath == "/deployed"));
                        int detonation = FindFrame(timeline, sample => sample.Projectiles.Any(projectile =>
                            projectile.TemplateId == 32050201 && projectile.StatePath == "/detonating"));
                        Assert.That(deployed, Is.InRange(1, checkpoint));
                        Assert.That(detonation, Is.InRange(rollback.LateInputFrame, rollback.ReplayTarget));
                        Assert.That(timeline.Frames.SelectMany(frame => frame.Projectiles).Count(projectile =>
                            projectile.TemplateId == 32050201 && projectile.Kind == (int)ProjectileEventKind.Exit), Is.EqualTo(1));
                        break;
                    case "jhin-e":
                        Assert.That(Started(90013019), Is.EqualTo(1));
                        Assert.That(Started(90031011), Is.EqualTo(1));
                        Assert.That(Started(90013018), Is.EqualTo(1));
                        break;
                    case "jinx-e":
                        foreach (var trap in new[] { 90032007, 90032008, 90032009 }) Assert.That(Started(trap), Is.EqualTo(1));
                        foreach (var hit in new[] { 90032010, 90032011, 90032012 }) Assert.That(Started(hit), Is.EqualTo(1));
                        break;
                    case "karthus-e":
                        Assert.That(FindCueStart(timeline, 90036005), Is.InRange(1, checkpoint));
                        Assert.That(Started(90036005), Is.EqualTo(1));
                        Assert.That(timeline.Frames.SelectMany(frame => frame.Cues).Count(cue => cue.VfxId == 90036005 &&
                            cue.Stage is (int)PresentationCueStage.Removed or (int)PresentationCueStage.Expired), Is.EqualTo(1));
                        break;
                    case "veigar-e":
                        Assert.That(Started(90034017), Is.EqualTo(1));
                        using (var stage = new BattlePreviewStage())
                        {
                            stage.Load(timeline);
                            var start = FindCueStart(timeline, 90034017);
                            stage.Advance(start + timeline.TickRate / 4);
                            var cage = FindPreviewEffect("E_Area");
                            Assert.That(cage.Find("Warning").gameObject.activeInHierarchy, Is.True);
                            stage.Advance(start + timeline.TickRate);
                            Assert.That(FindPreviewEffect("E_Area"), Is.SameAs(cage));
                            Assert.That(cage.Find("Boundary").gameObject.activeInHierarchy, Is.True);
                            stage.Advance(timeline.Frames.Count - 1);
                            Assert.That(FindPreviewEffect("E_Area"), Is.Null);
                        }
                        break;
                }

                int Started(int vfxId) => timeline.Frames.SelectMany(frame => frame.Cues)
                    .Count(cue => cue.VfxId == vfxId && cue.Stage == (int)PresentationCueStage.Started);
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        [Test]
        public void GragasR_PreviewFollowsOneArcingBarrelIntoOneShockwave()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("gragas-r-two-targets", stage);
            const string barrelName = "Gragas_StarGuardian_R_Projectile";
            var launch = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == 32050501 && entry.Kind == (int)ProjectileEventKind.Spawn));
            var arrival = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == 32050501 && entry.Kind == (int)ProjectileEventKind.Exit));
            Assert.That(launch, Is.GreaterThanOrEqualTo(0));
            Assert.That(arrival, Is.GreaterThan(launch + 2));
            var exit = timeline.Frames[arrival].Projectiles.Single(entry =>
                entry.TemplateId == 32050501 && entry.Kind == (int)ProjectileEventKind.Exit);
            var point = new Vector3(exit.X, exit.Y, exit.Z);

            stage.Load(timeline);
            stage.Advance(launch + (arrival - launch) / 2);
            var barrel = FindPreviewEffect(barrelName);
            Assert.That(barrel, Is.Not.Null);
            Assert.That(barrel.position.y, Is.GreaterThan(point.y + 0.5f));
            WriteViewport(stage, "gragas-r-arc");
            stage.Advance(arrival - 1);
            Assert.That(FindPreviewEffect(barrelName), Is.SameAs(barrel));
            Assert.That(FindPreviewEffect("R_Impact"), Is.Null);
            var last = barrel.position;
            Assert.That(stage.InterpolateProjectileFlights(0.5f), Is.True);
            Assert.That(Vector3.Distance(barrel.position, Vector3.Lerp(last, point, 0.5f)), Is.LessThan(0.001f));

            stage.Advance(arrival);
            Assert.That(FindPreviewEffect(barrelName), Is.Null);
            var impact = FindPreviewEffect("R_Impact");
            Assert.That(impact, Is.Not.Null);
            Assert.That(Vector3.Distance(impact.position, point), Is.LessThan(0.01f));
            Assert.That(impact.GetComponentsInChildren<Transform>(true).Count(node => node.name == "BeerShockwave_1"), Is.EqualTo(1));
            WriteViewport(stage, "gragas-r-shockwave");
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(stage.ActiveEffects, Is.Zero);
        }

        /// <summary>
        /// 验证没有敌方目标时，酒桶仍在指定落点产生一次冲击波并退场。
        /// </summary>
        [Test]
        public void GragasR_PreviewEmptyGroundStillPlaysOneShockwave()
        {
            const int projectileId = 32050501;
            const string barrelName = "Gragas_StarGuardian_R_Projectile";
            const string impactName = "R_Impact";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("gragas-r-empty-ground", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var arrival = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == projectileId && entry.Kind == (int)ProjectileEventKind.Exit));
            Assert.That(arrival, Is.Positive);
            var exit = timeline.Frames[arrival].Projectiles.Single(entry =>
                entry.TemplateId == projectileId && entry.Kind == (int)ProjectileEventKind.Exit);
            Assert.That(new Vector2(exit.X, exit.Z), Is.EqualTo(new Vector2(7f, 2f)));

            stage.Load(timeline);
            stage.Advance(arrival - 1);
            Assert.That(FindPreviewEffect(barrelName), Is.Not.Null);
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            stage.Advance(arrival);
            Assert.That(FindPreviewEffect(barrelName), Is.Null);
            var impact = FindPreviewEffect(impactName);
            Assert.That(impact, Is.Not.Null);
            Assert.That(Vector3.Distance(impact.position, new Vector3(exit.X, exit.Y, exit.Z)), Is.LessThan(.01f));
            Assert.That(impact.GetComponentsInChildren<Transform>(true).Count(node => node.name == "BeerShockwave_1"), Is.EqualTo(1));
            stage.Advance(arrival + 2);
            Assert.That(FindPreviewEffect(impactName), Is.SameAs(impact));
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            stage.Advance(arrival - 1);
            Assert.That(FindPreviewEffect(barrelName), Is.Not.Null);
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            stage.Advance(arrival);
            Assert.That(FindPreviewEffect(impactName), Is.Not.Null);
        }

        [Test]
        public void JinxR_PreviewPairsSnapshotHitWithCueAtOneImpactPoint()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("jinx-r-splash", stage);
            const string explosionName = "Jinx_Arcanist_R_Hit";
            var frame = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == 32020403 && entry.Kind == (int)ProjectileEventKind.Hit));
            Assert.That(frame, Is.Positive);
            var hit = timeline.Frames[frame].Projectiles.Single(entry =>
                entry.TemplateId == 32020403 && entry.Kind == (int)ProjectileEventKind.Hit);
            var point = new Vector3(hit.X, hit.Y, hit.Z);
            var cueFrame = FindFrame(timeline, sample => sample.Cues.Any(entry =>
                entry.VfxId == 90032026 && entry.InstanceId == hit.ProjectileId && entry.Stage == (int)PresentationCueStage.Executed));
            Assert.That(cueFrame, Is.GreaterThanOrEqualTo(frame), "The scenario must exercise both impact sources.");

            stage.Load(timeline);
            stage.Advance(frame - 1);
            Assert.That(FindPreviewEffect(explosionName), Is.Null);
            stage.Advance(frame);
            var explosion = FindPreviewEffect(explosionName);
            Assert.That(explosion, Is.Not.Null);
            Assert.That(Vector3.Distance(explosion.position, point), Is.LessThan(0.01f));
            stage.Advance(cueFrame);
            Assert.That(FindPreviewEffect(explosionName), Is.SameAs(explosion));
            WriteViewport(stage, "jinx-r-single-explosion");
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(stage.ActiveEffects, Is.Zero);
            stage.Advance(frame);
            Assert.That(FindPreviewEffect(explosionName), Is.Not.Null);
        }

        [TestCase("jinx-r-long-hit", true)]
        [TestCase("jinx-r-max-range", false)]
        public void JinxR_PreviewKeepsLateFlightInViewUntilRecordedExit(string caseId, bool expectImpact)
        {
            const int templateId = 32020403;
            const string flightName = "R_Projectile";
            const string impactName = "Jinx_Arcanist_R_Hit";
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var launch = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == templateId && entry.Kind == (int)ProjectileEventKind.Spawn));
            Assert.That(launch, Is.Positive);
            var spawn = timeline.Frames[launch].Projectiles.Single(entry =>
                entry.TemplateId == templateId && entry.Kind == (int)ProjectileEventKind.Spawn);
            var exitFrame = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.ProjectileId == spawn.ProjectileId && entry.Kind == (int)ProjectileEventKind.Exit));
            Assert.That(exitFrame, Is.GreaterThan(launch + 2));

            stage.Load(timeline);
            stage.Advance(launch + 2);
            var rocket = FindPreviewEffect(flightName);
            Assert.That(rocket, Is.Not.Null);
            var branch = rocket.Find("Missile_Rocket");
            Assert.That(branch, Is.Not.Null);
            Assert.That(branch.Find("PS_ElectricityMissile/SE_Missile_SmokeTrails")?.GetComponent<ParticleSystem>(), Is.Not.Null);
            var lateFrame = exitFrame - 2;
            stage.Advance(lateFrame);
            Assert.That(FindPreviewEffect(flightName), Is.SameAs(rocket));
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            Assert.That(rocket.position.x - spawn.X, Is.GreaterThan(expectImpact ? 78f : 230f));
            WriteViewport(stage, caseId + "-late-flight", branch);

            stage.Advance(exitFrame);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            if (expectImpact)
            {
                var impact = FindPreviewEffect(impactName);
                Assert.That(impact, Is.Not.Null);
                WriteViewport(stage, caseId + "-impact", impact);
            }
            else
            {
                Assert.That(FindPreviewEffect(impactName), Is.Null);
                WriteViewport(stage, caseId + "-no-impact");
            }

            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(stage.ActiveEffects, Is.Zero);
            stage.Advance(lateFrame);
            Assert.That(FindPreviewEffect(flightName), Is.Not.Null);
        }

        /// <summary>
        /// 验证同一弹体在首个爆点后继续飞行，第二个爆点后退出。
        /// </summary>
        [Test]
        public void VeigarQ_PreviewKeepsDistinctImpactsForBothTargets()
        {
            const string caseId = "veigar-q-two-targets";
            const int templateId = 32040101;
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var events = timeline.Frames.SelectMany((sample, frame) => sample.Projectiles
                .Where(entry => entry.TemplateId == templateId).Select(entry => (Frame: frame, Entry: entry))).ToArray();
            var spawn = events.Single(item => item.Entry.Kind == (int)ProjectileEventKind.Spawn);
            var hits = events.Where(item => item.Entry.ProjectileId == spawn.Entry.ProjectileId &&
                item.Entry.Kind == (int)ProjectileEventKind.Hit).ToArray();
            var retire = events.Single(item => item.Entry.ProjectileId == spawn.Entry.ProjectileId &&
                item.Entry.Kind == (int)ProjectileEventKind.Exit);
            Assert.That(hits, Has.Length.EqualTo(2));
            Assert.That(hits[0].Frame, Is.GreaterThan(spawn.Frame));
            Assert.That(hits[1].Frame - hits[0].Frame, Is.GreaterThan(1));
            Assert.That(retire.Frame, Is.GreaterThanOrEqualTo(hits[1].Frame));
            Assert.That(hits[1].Entry.Z - hits[0].Entry.Z, Is.GreaterThan(1f));

            stage.Load(timeline);
            stage.Advance(spawn.Frame);
            var flight = FindPreviewEffect("Q_Projectile");
            Assert.That(flight, Is.Not.Null);
            Assert.That(FindPreviewEffect("Q_Hit"), Is.Null);
            stage.Advance(hits[0].Frame + 1);
            var first = FindPreviewEffect("Q_Hit");
            Assert.That(first, Is.Not.Null);
            Assert.That(first.position.z, Is.EqualTo(hits[0].Entry.Z).Within(.02f));
            Assert.That(FindPreviewEffect("Q_Projectile"), Is.SameAs(flight));
            WriteViewport(stage, caseId + "-first-hit", first);

            stage.Advance(Math.Max(hits[1].Frame + 1, retire.Frame));
            var impacts = FindPreviewEffects("Q_Hit").ToArray();
            Assert.That(impacts, Has.Length.EqualTo(2));
            var second = impacts.Single(effect => effect != first);
            Assert.That(second.position.z, Is.EqualTo(hits[1].Entry.Z).Within(.02f));
            Assert.That(FindPreviewEffect("Q_Projectile"), Is.Null);
            WriteViewport(stage, caseId + "-second-hit", second);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect("Q_Projectile"), Is.Null);
            Assert.That(FindPreviewEffects("Q_Hit"), Is.Empty);
        }

        /// <summary>
        /// 验证命中触发的成长特效留在施法者处，并随预览时间轴清理与恢复。
        /// </summary>
        [Test]
        public void VeigarPassive_PreviewReplaysGrowthOnCasterOnlyAfterHit()
        {
            const string caseId = "veigar-passive-growth";
            const string growthName = "Veigar_Hextech_Passive_Growth";
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var hit = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == 32040101 && entry.Kind == (int)ProjectileEventKind.Hit));
            Assert.That(hit, Is.Positive);
            var projectileHit = timeline.Frames[hit].Projectiles.Single(entry =>
                entry.TemplateId == 32040101 && entry.Kind == (int)ProjectileEventKind.Hit);
            var growthCues = timeline.Frames.SelectMany((sample, frame) => sample.Cues
                .Where(entry => entry.VfxId == 90034021 &&
                    entry.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed)
                .Select(entry => (Frame: frame, Entry: entry))).ToArray();
            Assert.That(growthCues, Has.Length.EqualTo(1));
            var (growthFrame, cue) = growthCues[0];
            TestContext.WriteLine($"Growth frame {growthFrame}: stage {cue.Stage}, duration {cue.DurationMsOverride}, " +
                $"source {cue.SourceActorId}, target {cue.TargetActorId}; Q hit frame {hit}: owner {projectileHit.OwnerActorId}");
            Assert.That(growthFrame, Is.InRange(hit, hit + 1));

            stage.Load(timeline);
            stage.Advance(hit - 1);
            Assert.That(FindPreviewEffect(growthName), Is.Null);
            var visibleFrame = growthFrame + 2;
            stage.Advance(visibleFrame);
            var growth = FindPreviewEffect(growthName);
            Assert.That(growth, Is.Not.Null);
            var origin = growth.position;
            var caster = timeline.Frames[visibleFrame].Actors.Single(actor =>
                actor.Projection.ActorId == projectileHit.OwnerActorId).Projection;
            Assert.That(Vector2.Distance(new Vector2(origin.x, origin.z), new Vector2(caster.PosX, caster.PosZ)), Is.LessThan(.15f));
            WriteViewport(stage, caseId, growth);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(growthName), Is.Null);
            stage.Advance(visibleFrame);
            var restored = FindPreviewEffect(growthName);
            Assert.That(restored, Is.Not.Null);
            Assert.That(Vector3.Distance(restored.position, origin), Is.LessThan(.01f));
        }

        [Test]
        public void VeigarR_PreviewFollowsDisplacedTargetAndReplaysOneImpact()
        {
            const string caseId = "veigar-r-track-displaced-target";
            const int templateId = 32040501;
            const string flightName = "R_Projectile";
            const string impactName = "R_Hit";
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var launch = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == templateId && entry.Kind == (int)ProjectileEventKind.Spawn));
            Assert.That(launch, Is.Positive);
            var spawn = timeline.Frames[launch].Projectiles.Single(entry =>
                entry.TemplateId == templateId && entry.Kind == (int)ProjectileEventKind.Spawn);
            bool Match(MobaProjectileEventSnapshotEntry entry, ProjectileEventKind kind) =>
                entry.ProjectileId == spawn.ProjectileId && entry.Kind == (int)kind;
            var hitFrame = FindFrame(timeline, sample => sample.Projectiles.Any(entry => Match(entry, ProjectileEventKind.Hit)));
            var exitFrame = FindFrame(timeline, sample => sample.Projectiles.Any(entry => Match(entry, ProjectileEventKind.Exit)));
            Assert.That(hitFrame, Is.GreaterThan(launch + 3));
            Assert.That(exitFrame, Is.GreaterThanOrEqualTo(hitFrame));
            var hit = timeline.Frames[hitFrame].Projectiles.Single(entry => Match(entry, ProjectileEventKind.Hit));
            var hitPoint = new Vector3(hit.X, hit.Y, hit.Z);
            var targetAtStart = timeline.Frames[0].Actors.Single(actor => Mathf.Abs(actor.Projection.PosZ - 1.5f) < .01f).Projection;
            var targetAtHit = timeline.Frames[hitFrame].Actors.Single(actor => actor.Projection.ActorId == targetAtStart.ActorId).Projection;
            Assert.That(targetAtHit.PosX - targetAtStart.PosX, Is.GreaterThan(1f));
            Assert.That(Vector2.Distance(new Vector2(hit.X, hit.Z), new Vector2(targetAtHit.PosX, targetAtHit.PosZ)), Is.LessThan(1f));

            stage.Load(timeline);
            stage.Advance(launch + 1);
            var flight = FindPreviewEffect(flightName);
            Assert.That(flight, Is.Not.Null);
            var start = flight.position;
            var lateFrame = hitFrame - 2;
            stage.Advance(lateFrame);
            Assert.That(FindPreviewEffect(flightName), Is.SameAs(flight));
            var previous = flight.position;
            Assert.That(stage.InterpolateProjectileFlights(.5f), Is.True);
            var midpoint = flight.position;
            stage.Advance(lateFrame + 1);
            Assert.That(FindPreviewEffect(flightName), Is.SameAs(flight));
            Assert.That(flight.position.x - start.x, Is.GreaterThan(1f));
            Assert.That(flight.position.x, Is.GreaterThan(previous.x));
            Assert.That(Vector3.Distance(midpoint, Vector3.Lerp(previous, flight.position, .5f)), Is.LessThan(.01f));
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            var missile = flight.Find("Fx_R_MainMissile");
            Assert.That(missile, Is.Not.Null);
            WriteViewport(stage, caseId + "-flight", missile);

            stage.Advance(hitFrame);
            var impact = FindPreviewEffect(impactName);
            Assert.That(impact, Is.Not.Null);
            Assert.That(Vector3.Distance(impact.position, hitPoint), Is.LessThan(.02f));
            stage.Advance(exitFrame);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            Assert.That(FindPreviewEffect(impactName), Is.SameAs(impact));
            var explosion = impact.Find("Fx_SpellR_Explosion");
            Assert.That(explosion, Is.Not.Null);
            WriteViewport(stage, caseId + "-impact", explosion);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(stage.ActiveEffects, Is.Zero);

            stage.Advance(lateFrame);
            var restoredFlight = FindPreviewEffect(flightName);
            Assert.That(restoredFlight, Is.Not.Null);
            Assert.That(Vector3.Distance(restoredFlight.position, previous), Is.LessThan(.01f));
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            stage.Advance(hitFrame);
            var restoredImpact = FindPreviewEffect(impactName);
            Assert.That(restoredImpact, Is.Not.Null);
            Assert.That(Vector3.Distance(restoredImpact.position, hitPoint), Is.LessThan(.02f));
        }

        /// <summary>
        /// 验证锁定弹体穿过地图阻挡和路过单位，且只在锁定目标处爆炸。
        /// </summary>
        [Test]
        public void VeigarR_PreviewCrossesTerrainAndOnlyHitsLockedTarget()
        {
            const int projectileTemplate = 32040501;
            const string flightName = "R_Projectile";
            const string impactName = "R_Hit";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("veigar-r-through-terrain", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var spawn = timeline.Frames.SelectMany(sample => sample.Projectiles).Single(entry =>
                entry.TemplateId == projectileTemplate && entry.Kind == (int)ProjectileEventKind.Spawn);
            var launchFrame = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.ProjectileId == spawn.ProjectileId && entry.Kind == (int)ProjectileEventKind.Spawn));
            var hitFrame = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.ProjectileId == spawn.ProjectileId && entry.Kind == (int)ProjectileEventKind.Hit));
            var exitFrame = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.ProjectileId == spawn.ProjectileId && entry.Kind == (int)ProjectileEventKind.Exit));
            Assert.That(launchFrame, Is.Positive);
            Assert.That(hitFrame, Is.GreaterThan(launchFrame + 1));
            Assert.That(exitFrame, Is.GreaterThanOrEqualTo(hitFrame));
            var hit = timeline.Frames.SelectMany(sample => sample.Projectiles).Single(entry =>
                entry.ProjectileId == spawn.ProjectileId && entry.Kind == (int)ProjectileEventKind.Hit);
            var target = timeline.Frames[hitFrame].Actors.Single(actor => Mathf.Abs(actor.Projection.PosX - 6f) < .02f).Projection;
            Assert.That(Vector2.Distance(new Vector2(hit.X, hit.Z), new Vector2(target.PosX, target.PosZ)), Is.LessThan(1f));

            stage.Load(timeline);
            stage.Advance(launchFrame + 1);
            var flight = FindPreviewEffect(flightName);
            Assert.That(flight, Is.Not.Null);
            var wallFrame = -1;
            for (var frame = launchFrame + 1; frame < hitFrame; frame++)
            {
                stage.Advance(frame);
                Assert.That(FindPreviewEffect(impactName), Is.Null);
                Assert.That(FindPreviewEffect(flightName), Is.SameAs(flight));
                if (flight.position.x is > 3.5f and < 4.5f) wallFrame = frame;
            }
            Assert.That(wallFrame, Is.Positive);
            stage.Advance(hitFrame);
            var impact = FindPreviewEffect(impactName);
            Assert.That(impact, Is.Not.Null);
            Assert.That(Vector3.Distance(impact.position, new Vector3(hit.X, hit.Y, hit.Z)), Is.LessThan(.02f));
            stage.Advance(exitFrame);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(stage.ActiveEffects, Is.Zero);
            stage.Advance(wallFrame);
            Assert.That(FindPreviewEffect(flightName), Is.Not.Null);
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            Assert.That(stage.MissingResources, Is.Zero);
        }

        [TestCase("jinx-w-map-blocker", 32020203, "W_Projectile", "ChampionVfx/08.Jinx_Arcanist/Jinx_Arcanist_W_Hit")]
        [TestCase("lux-e", 32070401, "E_Projectile", "moba/presentation/lux/E_Charge")]
        public void PreviewStraightFlightInterpolatesToTheRecordedEndpoint(string caseId, int templateId, string flightName,
            string arrivalResource)
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage);
            var launch = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == templateId && entry.Kind == (int)ProjectileEventKind.Spawn));
            Assert.That(launch, Is.Positive);
            var spawn = timeline.Frames[launch].Projectiles.Single(entry =>
                entry.TemplateId == templateId && entry.Kind == (int)ProjectileEventKind.Spawn);
            var arrival = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.ProjectileId == spawn.ProjectileId && entry.Kind == (int)ProjectileEventKind.Exit));
            Assert.That(arrival, Is.GreaterThan(launch + 1));
            var exit = timeline.Frames[arrival].Projectiles.Single(entry =>
                entry.ProjectileId == spawn.ProjectileId && entry.Kind == (int)ProjectileEventKind.Exit);
            var endpoint = new Vector3(exit.X, exit.Y, exit.Z);
            var arrivalPrefab = Resources.Load<GameObject>(arrivalResource);
            Assert.That(arrivalPrefab, Is.Not.Null, arrivalResource);
            var arrivalName = arrivalPrefab.name;

            stage.Load(timeline);
            stage.Advance(arrival - 1);
            var projectile = FindPreviewEffect(flightName);
            Assert.That(projectile, Is.Not.Null);
            var prior = projectile.position;
            Assert.That(Vector3.Distance(prior, endpoint), Is.GreaterThan(.01f));
            Assert.That(stage.InterpolateProjectileFlights(.5f), Is.True);
            Assert.That(Vector3.Distance(projectile.position, Vector3.Lerp(prior, endpoint, .5f)), Is.LessThan(.01f));
            Assert.That(FindPreviewEffect(arrivalName), Is.Null);
            WriteViewport(stage, caseId + "-flight-half-frame");

            stage.Advance(arrival);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            var arrivalEffect = FindPreviewEffect(arrivalName);
            Assert.That(arrivalEffect, Is.Not.Null, $"{arrivalName} at frame {arrival}; missing assets: {stage.MissingResources}; " +
                $"events: {string.Join(",", timeline.Frames[arrival].Projectiles.Select(entry => entry.Kind))}; " +
                $"cues: {string.Join(",", timeline.Frames[arrival].Cues.Select(entry => entry.VfxId))}");
            Assert.That(Vector2.Distance(new Vector2(arrivalEffect.position.x, arrivalEffect.position.z),
                new Vector2(endpoint.x, endpoint.z)), Is.LessThan(.15f));
            WriteViewport(stage, caseId + "-arrival");
        }

        [TestCase("lux-e")]
        [TestCase("lux-e-natural-expiry")]
        public void LuxE_PreviewReplacesChargedFieldWithOneExplosionAndRetiresIt(string caseId)
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var chargeFrame = FindFrame(timeline, sample => sample.Cues.Any(cue =>
                cue.VfxId == 90037004 && cue.Stage == (int)PresentationCueStage.Started));
            var explosionFrame = FindFrame(timeline, sample => sample.Cues.Any(cue =>
                cue.VfxId == 90037005 && cue.Stage == (int)PresentationCueStage.Started));
            Assert.That(chargeFrame, Is.GreaterThanOrEqualTo(0));
            Assert.That(explosionFrame, Is.GreaterThan(chargeFrame + 1));

            stage.Load(timeline);
            stage.Advance(explosionFrame - 1);
            var field = FindPreviewEffect("E_Charge");
            Assert.That(field, Is.Not.Null);
            Assert.That(FindPreviewEffect("E_Explosion"), Is.Null);
            var center = field.position;

            stage.Advance(explosionFrame + 2);
            Assert.That(FindPreviewEffect("E_Charge"), Is.Null);
            var explosion = FindPreviewEffect("E_Explosion");
            Assert.That(explosion, Is.Not.Null);
            Assert.That(Vector3.Distance(center, explosion.position), Is.LessThan(.1f));
            var sphere = explosion.Find("FX_E_Explosion/PS_MainSphere");
            Assert.That(sphere, Is.Not.Null);
            Assert.That(sphere.gameObject.activeInHierarchy, Is.True);
            WriteViewport(stage, caseId + "-explosion", explosion);

            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect("E_Charge"), Is.Null);
            Assert.That(FindPreviewEffect("E_Explosion"), Is.Null);
            Assert.That(stage.MissingResources, Is.Zero);
            stage.Advance(explosionFrame - 1);
            Assert.That(FindPreviewEffect("E_Charge"), Is.Not.Null);
            Assert.That(FindPreviewEffect("E_Explosion"), Is.Null);
        }

        /// <summary>
        /// 验证飞行中预约不会提前退场或引爆，抵达后只在终点爆炸一次。
        /// </summary>
        [Test]
        public void LuxE_PreviewQueuedDetonationExplodesOnlyOnArrival()
        {
            const int projectileTemplate = 32070401;
            const string flightName = "E_Projectile";
            const string fieldName = "E_Charge";
            const string explosionName = "E_Explosion";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("lux-e-queued-detonation", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var launch = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == projectileTemplate && entry.Kind == (int)ProjectileEventKind.Spawn));
            Assert.That(launch, Is.Positive);
            var spawn = timeline.Frames.SelectMany(sample => sample.Projectiles).Single(entry =>
                entry.TemplateId == projectileTemplate && entry.Kind == (int)ProjectileEventKind.Spawn);
            var arrival = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.ProjectileId == spawn.ProjectileId && entry.Kind == (int)ProjectileEventKind.Exit));
            Assert.That(arrival, Is.GreaterThan(launch + 3));
            var explosion = FindCueStart(timeline, 90037005);
            Assert.That(explosion, Is.InRange(arrival, arrival + 1));
            Assert.That(timeline.Frames.SelectMany(sample => sample.Cues).Count(cue =>
                cue.VfxId == 90037005 && cue.Stage == (int)PresentationCueStage.Started), Is.EqualTo(1));

            stage.Load(timeline);
            stage.Advance(launch + 1);
            var flight = FindPreviewEffect(flightName);
            Assert.That(flight, Is.Not.Null);
            stage.Advance(arrival - 1);
            Assert.That(FindPreviewEffect(flightName), Is.SameAs(flight));
            Assert.That(FindPreviewEffect(fieldName), Is.Null);
            Assert.That(FindPreviewEffect(explosionName), Is.Null);
            stage.Advance(explosion + 2);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            Assert.That(FindPreviewEffect(fieldName), Is.Null);
            var impact = FindPreviewEffect(explosionName);
            Assert.That(impact, Is.Not.Null);
            Assert.That(Vector2.Distance(new Vector2(impact.position.x, impact.position.z), new Vector2(7f, 5f)), Is.LessThan(.15f));
            Assert.That(impact.Find("FX_E_Explosion/PS_MainSphere").gameObject.activeInHierarchy, Is.True);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(explosionName), Is.Null);
            stage.Advance(arrival - 1);
            Assert.That(FindPreviewEffect(flightName), Is.Not.Null);
            Assert.That(FindPreviewEffect(explosionName), Is.Null);
            Assert.That(stage.MissingResources, Is.Zero);
        }

        /// <summary>
        /// 验证阵亡会清理已落地的光球，不播放引爆，回拖仍能重现光球与清理。
        /// </summary>
        [Test]
        public void LuxE_PreviewOwnerDeathClearsFieldWithoutExplosion()
        {
            const string fieldName = "E_Charge";
            const string explosionName = "E_Explosion";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("lux-e-owner-death-deployed", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var charge = FindCueStart(timeline, 90037004);
            var death = FindFrame(timeline, sample => sample.Actors.Any(actor =>
                actor.Projection.Code == 3007 && actor.Projection.Hp <= 0f));
            Assert.That(charge, Is.Positive);
            Assert.That(death, Is.GreaterThan(charge + 3));
            Assert.That(timeline.Frames.SelectMany(sample => sample.Cues).Any(cue =>
                cue.VfxId == 90037005 && cue.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed), Is.False);

            stage.Load(timeline);
            stage.Advance(charge + 2);
            var field = FindPreviewEffect(fieldName);
            Assert.That(field, Is.Not.Null);
            stage.Advance(death - 1);
            Assert.That(FindPreviewEffect(fieldName), Is.SameAs(field));
            stage.Advance(death + 2);
            Assert.That(FindPreviewEffect(fieldName), Is.Null);
            Assert.That(FindPreviewEffect(explosionName), Is.Null);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(fieldName), Is.Null);
            Assert.That(FindPreviewEffect(explosionName), Is.Null);
            stage.Advance(death - 1);
            Assert.That(FindPreviewEffect(fieldName), Is.Not.Null);
            stage.Advance(death + 2);
            Assert.That(FindPreviewEffect(fieldName), Is.Null);
            Assert.That(stage.MissingResources, Is.Zero);
        }

        /// <summary>
        /// 验证完整施法落空时预警交接给弹道，射程结束不播放命中特效。
        /// </summary>
        [Test]
        public void JinxW_PreviewMissClearsWindupAndRetiresWithoutImpact()
        {
            const int projectileId = 32020203;
            const int hitVfxId = 90032024;
            const string flightName = "W_Projectile";
            var windupName = ResourceRoot("MobaVfx/Jinx/W_ZapRange");
            var impactName = ResourceRoot("ChampionVfx/08.Jinx_Arcanist/Jinx_Arcanist_W_Hit");
            using var stage = new BattlePreviewStage();
            var timeline = Capture("jinx-w-miss", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var events = timeline.Frames.SelectMany((sample, frame) => sample.Projectiles
                .Where(entry => entry.TemplateId == projectileId).Select(entry => (Frame: frame, Entry: entry))).ToArray();
            var launch = events.Single(item => item.Entry.Kind == (int)ProjectileEventKind.Spawn);
            var exit = events.Single(item => item.Entry.Kind == (int)ProjectileEventKind.Exit);
            Assert.That(exit.Entry.ProjectileId, Is.EqualTo(launch.Entry.ProjectileId));
            Assert.That(exit.Frame, Is.GreaterThan(launch.Frame + 2));
            Assert.That(events.Any(item => item.Entry.Kind == (int)ProjectileEventKind.Hit), Is.False);
            Assert.That(timeline.Frames.SelectMany(sample => sample.Cues)
                .Any(entry => entry.VfxId == hitVfxId || entry.TemplateId == hitVfxId), Is.False);

            stage.Load(timeline);
            stage.Advance(launch.Frame - 1);
            var warning = FindPreviewEffect(windupName);
            Assert.That(warning?.Find("ZapRange")?.GetComponent<MeshRenderer>()?.enabled, Is.True);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            stage.Advance(launch.Frame);
            Assert.That(FindPreviewEffect(windupName), Is.Null);
            var flight = FindPreviewEffect(flightName);
            Assert.That(flight, Is.Not.Null);
            stage.Advance(exit.Frame - 1);
            Assert.That(FindPreviewEffect(flightName), Is.SameAs(flight));
            Assert.That(flight.position.z - launch.Entry.Z, Is.InRange(12f, 16f));
            stage.Advance(exit.Frame);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(impactName), Is.Null);
        }

        /// <summary>
        /// 验证饮酒取消后终止动作和特效、恢复移动，但不提前结束独立减伤计时。
        /// </summary>
        [Test]
        public void GragasW_PreviewCancelClearsDrinkAndPreservesReduction()
        {
            const string drink = "Gragas_StarGuardian_W_Cast";
            const string empoweredHit = "Gragas_StarGuardian_AA_Impact";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("gragas-w-drink-cancel", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var reduction = timeline.Frames.SelectMany((sample, frame) => sample.Cues
                .Where(cue => cue.InstanceKey?.Contains(":30050381:") == true)
                .Select(cue => (Frame: frame, cue.Stage))).ToArray();
            Assert.That(reduction.Select(item => item.Stage), Is.EqualTo(new[]
            {
                (int)PresentationCueStage.Started, (int)PresentationCueStage.Expired
            }));
            Assert.That(reduction[1].Frame - reduction[0].Frame,
                Is.EqualTo(Mathf.RoundToInt(2.5f * timeline.TickRate)).Within(1));

            var movingInput = FrameAt(.9f);
            var beforeCancel = FrameAt(1.1f) - 1;
            var afterCancel = FrameAt(1.3f);
            Assert.That(afterCancel, Is.LessThan(reduction[1].Frame));
            Assert.That(ActorAt(beforeCancel).Action.SkillId, Is.EqualTo(30050301));
            Assert.That(ActorAt(afterCancel).Action.SkillId, Is.Not.EqualTo(30050301));
            Assert.That(ActorAt(beforeCancel).Projection.PosX, Is.EqualTo(ActorAt(movingInput).Projection.PosX));
            Assert.That(ActorAt(afterCancel).Projection.PosX, Is.GreaterThan(ActorAt(beforeCancel).Projection.PosX));
            var attack = FindFrame(timeline, sample => sample.Actors.Any(actor => actor.Action.SkillId == 30050101));
            Assert.That(attack, Is.GreaterThan(afterCancel));
            Assert.That(timeline.Frames.SelectMany(sample => sample.Cues).Any(cue => cue.VfxId == 90035002), Is.False);

            stage.Load(timeline);
            stage.Advance(beforeCancel);
            Assert.That(FindPreviewEffect(drink), Is.Not.Null);
            stage.Advance(afterCancel);
            Assert.That(FindPreviewEffect(drink), Is.Null);
            stage.Advance(attack);
            Assert.That(FindPreviewEffect(empoweredHit), Is.Null);
            stage.Advance(beforeCancel);
            Assert.That(FindPreviewEffect(drink), Is.Not.Null);
            stage.Advance(afterCancel);
            Assert.That(FindPreviewEffect(drink), Is.Null);
            Assert.That(stage.MissingResources, Is.Zero);

            int FrameAt(float seconds) => Mathf.RoundToInt(seconds * timeline.TickRate);
            BattlePresentationFrame.ActorSample ActorAt(int frame) => timeline.Frames[frame].Actors
                .Single(actor => actor.Projection.Code == 3005);
        }

        [TestCase("jinx-w-interrupted", true)]
        [TestCase("jinx-w-map-blocker", false)]
        public void JinxW_PreviewSamplesWindupAndClearsItOnCancelOrLaunch(string caseId, bool interrupted)
        {
            const int skillId = 30020201;
            const int projectile = 32020203;
            var windupName = ResourceRoot("MobaVfx/Jinx/W_ZapRange");
            var impactName = ResourceRoot("ChampionVfx/08.Jinx_Arcanist/Jinx_Arcanist_W_Hit");
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var cast = FindFrame(timeline, sample => sample.Actors.Any(actor => actor.Action.SkillId == skillId &&
                actor.Action.CastInstanceId > 0));
            var launch = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == projectile && entry.Kind == (int)ProjectileEventKind.Spawn));
            var hit = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == projectile && entry.Kind == (int)ProjectileEventKind.Hit));
            Assert.That(cast, Is.Positive);
            Assert.That(launch, interrupted ? Is.EqualTo(-1) : Is.GreaterThan(cast));
            Assert.That(hit, interrupted ? Is.EqualTo(-1) : Is.GreaterThan(launch));

            stage.Load(timeline);
            stage.Advance(cast - 1);
            Assert.That(FindPreviewEffect(windupName), Is.Null);
            var firstVisible = -1;
            var lastVisible = -1;
            var firstWidth = 0f;
            var lastWidth = 0f;
            var expectedAim = interrupted ? Vector3.forward : Vector3.right;
            for (var frame = cast; frame < (interrupted ? timeline.Frames.Count : launch); frame++)
            {
                stage.Advance(frame);
                var windup = FindPreviewEffect(windupName);
                var line = windup?.Find("ZapRange");
                Assert.That(FindPreviewEffect("W_Projectile"), Is.Null);
                Assert.That(FindPreviewEffect(impactName), Is.Null);
                if (line == null || !line.GetComponent<MeshRenderer>().enabled) continue;
                if (firstVisible < 0)
                {
                    firstVisible = frame;
                    firstWidth = line.localScale.x;
                    WriteViewport(stage, caseId + "-windup");
                }
                else Assert.That(frame, Is.EqualTo(lastVisible + 1));
                lastVisible = frame;
                lastWidth = line.localScale.x;
                if (frame >= cast + 3)
                {
                    var direction = Vector3.ProjectOnPlane(line.position - windup.position, Vector3.up).normalized;
                    Assert.That(Vector3.Dot(direction, expectedAim), Is.GreaterThan(.99f), $"frame {frame}");
                }
            }
            Assert.That(firstVisible, Is.InRange(cast, cast + 2));
            Assert.That(lastVisible - firstVisible, Is.GreaterThanOrEqualTo(2));
            Assert.That(lastWidth, Is.LessThan(firstWidth * .85f));

            if (interrupted)
            {
                var cancel = FindFrame(timeline, sample => sample.Actors.All(actor => actor.Action.SkillId != skillId), cast + 1);
                Assert.That(cancel, Is.GreaterThan(lastVisible));
                Assert.That(lastVisible, Is.EqualTo(cancel - 1));
                stage.Advance(cancel);
                Assert.That(FindPreviewEffect(windupName), Is.Null);
                WriteViewport(stage, caseId + "-cleared");
            }
            else
            {
                stage.Advance(launch);
                Assert.That(FindPreviewEffect(windupName), Is.Null);
                var flight = FindPreviewEffect("W_Projectile");
                Assert.That(flight, Is.Not.Null);
                Assert.That(flight.position.x, Is.LessThan(2.2f));
                stage.Advance(hit - 1);
                Assert.That(FindPreviewEffect("W_Projectile"), Is.SameAs(flight));
                Assert.That(flight.position.x, Is.GreaterThan(7.85f));
                Assert.That(flight.position.z, Is.EqualTo(2f).Within(.25f));
                Assert.That(FindPreviewEffect(impactName), Is.Null);
                WriteViewport(stage, caseId + "-past-wall");
                stage.Advance(hit);
                var impact = FindPreviewEffect(impactName);
                Assert.That(impact, Is.Not.Null);
                Assert.That(Vector2.Distance(new Vector2(impact.position.x, impact.position.z), new Vector2(11f, 2f)), Is.LessThan(1.3f));
                WriteViewport(stage, caseId + "-target-impact");
            }

            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(windupName), Is.Null);
            Assert.That(FindPreviewEffect("W_Projectile"), Is.Null);
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            stage.Advance(firstVisible);
            var restored = FindPreviewEffect(windupName)?.Find("ZapRange");
            Assert.That(restored, Is.Not.Null);
            Assert.That(restored.GetComponent<MeshRenderer>().enabled, Is.True);
            Assert.That(restored.localScale.x, Is.EqualTo(firstWidth).Within(.0001f));
            Assert.That(stage.MissingResources, Is.Zero);
        }

        [Test]
        public void JhinE_PreviewKeepsTheTrapBodyScaleThroughTheFuse()
        {
            const string caseId = "jhin-e-delayed-detonation";
            const int templateId = 32010301;
            const string flightName = "Jhin_Battlecast_E_Projectile";
            const string groundName = "Jhin_Battlecast_E_Trap";
            var fuseName = ResourceRoot("MobaVfx/Jhin/E_Charge");
            var explosionName = ResourceRoot("ChampionVfx/13.Jhin_Battlecast/Jhin_Battlecast_E_Hit");
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage);
            var flightFrame = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == templateId && entry.Kind == (int)ProjectileEventKind.Spawn));
            var ground = FindCueStart(timeline, 90013019);
            var fuse = FindCueStart(timeline, 90031011);
            var explosion = FindCueStart(timeline, 90013018);
            Assert.That(flightFrame, Is.GreaterThanOrEqualTo(0));
            Assert.That(ground, Is.GreaterThan(flightFrame + 1));
            Assert.That(fuse, Is.GreaterThan(ground));
            Assert.That(explosion, Is.GreaterThan(fuse));

            stage.Load(timeline);
            stage.Advance(flightFrame + (ground - flightFrame) / 2);
            var flight = FindPreviewEffect(flightName);
            Assert.That(flight, Is.Not.Null);
            var prior = flight.position;
            Assert.That(stage.InterpolateProjectileFlights(.5f), Is.True);
            Assert.That(Vector3.Distance(flight.position, prior), Is.GreaterThan(.001f));
            WriteViewport(stage, caseId + "-flight");

            stage.Advance(fuse - 1);
            var trap = FindPreviewEffect(groundName);
            var bodyScale = ReadVisibleMeshScale(trap, "Trap_1/pCylinder1");
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            Assert.That(FindPreviewEffect(fuseName), Is.Null);
            var center = trap.position;
            WriteViewport(stage, caseId + "-armed");

            stage.Advance(fuse + (explosion - fuse) / 2);
            var charged = FindPreviewEffect(fuseName);
            var chargedScale = ReadVisibleMeshScale(charged, "FX_E_Charge/Trap_1/pCylinder1");
            Assert.That(Vector3.Distance(chargedScale, bodyScale), Is.LessThan(.001f),
                $"The fuse must not resize the trap model: {bodyScale:F4} -> {chargedScale:F4}.");
            Assert.That(Vector3.Distance(charged.position, center), Is.LessThan(.05f));
            Assert.That(FindPreviewEffect(groundName), Is.Null);
            Assert.That(FindPreviewEffect(explosionName), Is.Null);
            WriteViewport(stage, caseId + "-fuse");

            stage.Advance(explosion + 2);
            var impact = FindPreviewEffect(explosionName);
            Assert.That(impact, Is.Not.Null);
            Assert.That(FindPreviewEffect(fuseName), Is.Null);
            Assert.That(Vector3.Distance(impact.position, center), Is.LessThan(.05f));
            Assert.That(impact.GetComponentsInChildren<Transform>(true).Single(node => node.name == "FX_E_Explosion")
                .gameObject.activeInHierarchy, Is.True);
            WriteViewport(stage, caseId + "-explosion");

            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(stage.ActiveEffects, Is.Zero);
            stage.Advance(fuse - 1);
            Assert.That(FindPreviewEffect(groundName), Is.Not.Null);
            Assert.That(FindPreviewEffect(fuseName), Is.Null);
            Assert.That(FindPreviewEffect(explosionName), Is.Null);
            Assert.That(stage.MissingResources, Is.Zero);
        }

        [TestCase("jinx-e", true)]
        [TestCase("jinx-e-miss", false)]
        public void JinxE_PreviewDeploysThreeTrapsAndOnlyExplodesOnTrigger(string caseId, bool expectHit)
        {
            var sides = new[] { "left", "center", "right" };
            var trapIds = new[] { 90032008, 90032007, 90032009 };
            var hitIds = new[] { 90032011, 90032010, 90032012 };
            var trapNames = sides.Select(side => ResourceRoot("MobaVfx/Jinx/E_Trap" +
                (side == "center" ? "" : "_" + side))).ToArray();
            var hitNames = sides.Select(side => ResourceRoot("MobaVfx/Jinx/E_Hit_" + side)).ToArray();
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage);
            var deployment = trapIds.Select(id => FindCueStart(timeline, id)).ToArray();
            Assert.That(deployment, Has.All.GreaterThanOrEqualTo(0));
            var impacts = hitIds.Select(id => FindCueStart(timeline, id)).ToArray();
            if (expectHit) Assert.That(impacts.Min(), Is.GreaterThan(deployment.Max()));
            else Assert.That(impacts, Has.All.EqualTo(-1));

            stage.Load(timeline);
            stage.Advance(deployment.Max() + timeline.TickRate / 4);
            var traps = trapNames.Select(FindPreviewEffect).ToArray();
            var centers = sides.Select((_, index) => new Vector3(9f + index * 2f, 0f, 1f)).ToArray();
            for (var index = 0; index < sides.Length; index++)
            {
                Assert.That(traps[index], Is.Not.Null, sides[index]);
                Assert.That(Vector3.Distance(traps[index].position, centers[index]), Is.LessThan(.05f));
                var activationName = "PS_ChompersCircle_Activation_" + sides[index];
                Assert.That(traps[index].GetComponentsInChildren<ParticleSystem>(true)
                    .Any(particle => particle.name == activationName && particle.gameObject.activeInHierarchy), Is.True, activationName);
            }
            WriteViewport(stage, caseId + "-deploy");

            var armedFrame = expectHit ? impacts.Min() - 1 : deployment.Max() + timeline.TickRate * 7 / 6;
            Assert.That(armedFrame, Is.GreaterThan(deployment.Max() + timeline.TickRate / 4));
            stage.Advance(armedFrame);
            for (var index = 0; index < sides.Length; index++)
            {
                Assert.That(FindPreviewEffect(trapNames[index]), Is.SameAs(traps[index]));
                Assert.That(FindPreviewEffect(hitNames[index]), Is.Null);
            }
            WriteViewport(stage, caseId + "-armed");

            if (expectHit)
            {
                for (var index = 0; index < sides.Length; index++)
                {
                    stage.Advance(impacts[index] + 2);
                    var impact = FindPreviewEffect(hitNames[index]);
                    Assert.That(impact, Is.Not.Null, sides[index]);
                    Assert.That(Vector3.Distance(impact.position, centers[index]), Is.LessThan(.05f));
                    var particles = impact.GetComponentsInChildren<ParticleSystem>()
                        .Select(particle => particle.name);
                    Assert.That(particles, Does.Contain("PS_ExplosionChomper_" + sides[index]));
                    Assert.That(particles, Does.Contain("PS_SummonCircle"));
                    WriteViewport(stage, caseId + "-hit-" + sides[index]);
                }
            }

            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(stage.ActiveEffects, Is.Zero);
            WriteViewport(stage, caseId + "-cleanup");
            stage.Advance(deployment.Max() + timeline.TickRate / 4);
            Assert.That(trapNames.Select(FindPreviewEffect), Has.All.Not.Null);
            Assert.That(hitNames.Select(FindPreviewEffect), Has.All.Null);
            Assert.That(stage.MissingResources, Is.Zero);
        }

        /// <summary>
        /// 验证光芒标记自然到期后退场，随后普攻只播放普通命中，回拖可重现标记。
        /// </summary>
        [Test]
        public void LuxPassive_PreviewExpiresMarkWithoutBurstBeforeAttack()
        {
            const int markVfxId = 90037008;
            const int burstVfxId = 90037007;
            const int attackProjectileId = 32070101;
            const string markName = "Passive_Mark";
            const string burstName = "Passive_Hit";
            const string attackImpactName = "Lux_DarkStar_AA_Hit";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("lux-passive-illumination-expiry", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var markEvents = timeline.Frames.SelectMany((sample, frame) => sample.Cues
                .Where(entry => entry.VfxId == markVfxId || entry.TemplateId == markVfxId)
                .Select(entry => (Frame: frame, Entry: entry))).ToArray();
            var start = markEvents.Single(item => item.Entry.Stage == (int)PresentationCueStage.Started).Frame;
            var end = markEvents.Single(item => item.Entry.Stage is (int)PresentationCueStage.Removed or (int)PresentationCueStage.Expired).Frame;
            Assert.That(end - start, Is.EqualTo(6 * timeline.TickRate).Within(1));
            var attack = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == attackProjectileId && entry.Kind == (int)ProjectileEventKind.Spawn));
            Assert.That(attack, Is.GreaterThan(end));
            var hit = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == attackProjectileId && entry.Kind == (int)ProjectileEventKind.Hit), attack + 1);
            Assert.That(hit, Is.GreaterThan(attack));
            Assert.That(timeline.Frames.SelectMany(sample => sample.Cues)
                .Any(entry => entry.VfxId == burstVfxId || entry.TemplateId == burstVfxId), Is.False);

            stage.Load(timeline);
            stage.Advance(start - 1);
            Assert.That(FindPreviewEffect(markName), Is.Null);
            stage.Advance(start + 1);
            var mark = FindPreviewEffect(markName);
            Assert.That(mark, Is.Not.Null);
            var target = timeline.Frames[start + 1].Actors.Single(actor => actor.Projection.TeamId == 2).Projection;
            Assert.That(Vector2.Distance(new Vector2(mark.position.x, mark.position.z),
                new Vector2(target.PosX, target.PosZ)), Is.LessThan(.15f));
            stage.Advance(end - 1);
            Assert.That(FindPreviewEffect(markName), Is.SameAs(mark));
            stage.Advance(end);
            Assert.That(FindPreviewEffect(markName), Is.Null);
            Assert.That(FindPreviewEffect(burstName), Is.Null);
            stage.Advance(hit + 1);
            Assert.That(FindPreviewEffect(attackImpactName), Is.Not.Null);
            Assert.That(FindPreviewEffect(markName), Is.Null);
            Assert.That(FindPreviewEffect(burstName), Is.Null);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(attackImpactName), Is.Null);
            stage.Advance(start + 1);
            Assert.That(FindPreviewEffect(markName), Is.Not.Null);
        }

        private static int FindCueStart(PreviewTimeline<BattlePresentationFrame> timeline, int vfxId) =>
            FindFrame(timeline, sample => sample.Cues.Any(entry =>
                entry.VfxId == vfxId && entry.Stage == (int)PresentationCueStage.Started));

        private static string ResourceRoot(string path)
        {
            var prefab = Resources.Load<GameObject>(path);
            Assert.That(prefab, Is.Not.Null, path);
            return prefab.name;
        }

        private static Vector3 ReadVisibleMeshScale(Transform instance, string path)
        {
            Assert.That(instance, Is.Not.Null, path);
            var body = instance.Find(path);
            Assert.That(body, Is.Not.Null, path);
            Assert.That(body.gameObject.activeInHierarchy && body.TryGetComponent<MeshRenderer>(out var mesh) && mesh.enabled,
                Is.True, path);
            return body.lossyScale;
        }

        /// <summary>
        /// 验证烬 W 落空时原弹道仍可播放到射程末端，退场不产生假命中。
        /// </summary>
        [Test]
        public void JhinW_PreviewMissReachesRangeAndRetiresWithoutImpact()
        {
            const int templateId = 32010201;
            const int impactVfxId = 90013017;
            const string impactName = "Jhin_Battlecast_W_Hit";
            var flightName = ResourceRoot("ChampionVfx/13.Jhin_Battlecast/Jhin_Battlecast_W_Projectile");
            using var stage = new BattlePreviewStage();
            var timeline = Capture("jhin-w-miss", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var events = timeline.Frames.SelectMany((sample, frame) => sample.Projectiles
                .Where(entry => entry.TemplateId == templateId).Select(entry => (Frame: frame, Entry: entry))).ToArray();
            var launch = events.Single(item => item.Entry.Kind == (int)ProjectileEventKind.Spawn);
            var exit = events.Single(item => item.Entry.Kind == (int)ProjectileEventKind.Exit);
            Assert.That(exit.Entry.ProjectileId, Is.EqualTo(launch.Entry.ProjectileId));
            Assert.That(exit.Frame, Is.GreaterThan(launch.Frame + 4));
            Assert.That(events.Any(item => item.Entry.Kind == (int)ProjectileEventKind.Hit), Is.False);
            Assert.That(timeline.Frames.SelectMany(sample => sample.Cues).Any(entry => entry.VfxId == impactVfxId), Is.False);

            stage.Load(timeline);
            stage.Advance(launch.Frame + 2);
            var flight = FindPreviewEffect(flightName);
            Assert.That(flight, Is.Not.Null);
            Assert.That(flight.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled), Is.True);
            stage.Advance(exit.Frame - 1);
            Assert.That(FindPreviewEffect(flightName), Is.SameAs(flight));
            var latePosition = flight.position;
            Assert.That(latePosition.x - launch.Entry.X, Is.InRange(23f, 26f));
            Assert.That(latePosition.z, Is.EqualTo(launch.Entry.Z).Within(.05f));
            stage.Advance(exit.Frame);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            stage.Advance(exit.Frame - 1);
            Assert.That(Vector3.Distance(FindPreviewEffect(flightName).position, latePosition), Is.LessThan(.02f));
        }

        [TestCase("jhin-q-four-hits", 4)]
        [TestCase("jhin-q-short-chain", 1)]
        public void JhinQ_PreviewInterpolatesIntoEachCollisionBeforePlayingImpact(string caseId, int expectedHits)
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage);
            var projectileId = timeline.Frames.SelectMany(sample => sample.Projectiles)
                .Single(entry => entry.TemplateId == 32010101 && entry.Kind == (int)ProjectileEventKind.Spawn).ProjectileId;
            var hits = timeline.Frames.SelectMany((sample, frame) => sample.Projectiles
                .Where(entry => entry.TemplateId == 32010101 && entry.Kind == (int)ProjectileEventKind.Hit)
                .Select(entry => (Frame: frame, Point: new Vector3(entry.X, entry.Y, entry.Z)))).ToArray();
            Assert.That(hits, Has.Length.EqualTo(expectedHits));
            stage.Load(timeline);
            Transform flight = null;
            for (var index = 0; index < hits.Length; index++)
            {
                var hit = hits[index];
                var explosion = $"Jhin_Battlecast_Q_Hit_{index + 1}";
                stage.Advance(hit.Frame - 1);
                var current = stage.GetProjectileFlight(projectileId);
                Assert.That(current, Is.Not.Null);
                if (flight != null) Assert.That(current, Is.SameAs(flight));
                flight = current;
                var previous = flight.position;
                Assert.That(Vector3.Distance(previous, hit.Point), Is.GreaterThan(0.01f));
                Assert.That(stage.InterpolateProjectileFlights(0.5f), Is.True);
                Assert.That(Vector3.Distance(flight.position, Vector3.Lerp(previous, hit.Point, 0.5f)), Is.LessThan(0.001f));
                Assert.That(FindPreviewEffect(explosion), Is.Null);

                stage.Advance(hit.Frame);
                var impact = FindPreviewEffect(explosion);
                Assert.That(impact, Is.Not.Null);
                Assert.That(stage.GetProjectileFlight(projectileId), Is.SameAs(flight));
                Assert.That(Vector3.Distance(flight.position, hit.Point), Is.LessThan(0.001f));
                Assert.That(Vector3.Distance(impact.position, hit.Point), Is.LessThan(0.001f));
                WriteViewport(stage, $"{caseId}-hit-{index + 1}");
            }

            stage.Advance(hits[^1].Frame + 1);
            Assert.That(flight == null, Is.True);
            stage.Advance(hits[0].Frame - 1);
            Assert.That(stage.GetProjectileFlight(projectileId), Is.Not.Null);
            Assert.That(FindPreviewEffect("Jhin_Battlecast_Q_Hit_1"), Is.Null);
            Assert.That(stage.MissingResources, Is.Zero);
        }

        [TestCase("annie-r-tibbers-follow", AbilityKit.Demo.Moba.Share.ActorDespawnReason.Unknown)]
        [TestCase("annie-r-tibbers-timeout", AbilityKit.Demo.Moba.Share.ActorDespawnReason.SummonTimeout)]
        [TestCase("annie-r-tibbers-killed", AbilityKit.Demo.Moba.Share.ActorDespawnReason.SummonKilled)]
        [TestCase("annie-r-frame-enemy-summon-killed", AbilityKit.Demo.Moba.Share.ActorDespawnReason.SummonKilled)]
        public void AnnieR_PreviewRendersSummonFollowAndRetirement(string caseId, AbilityKit.Demo.Moba.Share.ActorDespawnReason reason)
        {
            const int summonCode = 30030502;
            const string summonName = "Void_Annie_Tibbers_Model";
            var landingName = ResourceRoot("MobaVfx/Annie/Tibbers_Spawn");
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var spawn = FindFrame(timeline, sample => sample.Actors.Any(actor => actor.Projection.Code == summonCode));
            var landing = FindFrame(timeline, sample => sample.Cues.Any(entry => entry.VfxId == 90033006 &&
                entry.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed));
            Assert.That(spawn, Is.Positive);
            Assert.That(landing, Is.InRange(spawn, spawn + 4));
            var petId = timeline.Frames[spawn].Actors.Single(actor => actor.Projection.Code == summonCode).Projection.ActorId;
            stage.Load(timeline);
            stage.Advance(landing + 2);
            var pet = FindPreviewEffect(summonName);
            Assert.That(pet, Is.Not.Null);
            var effect = FindPreviewEffect(landingName);
            Assert.That(effect, Is.Not.Null);
            Assert.That(Vector2.Distance(new Vector2(effect.position.x, effect.position.z), new Vector2(7f, 1f)), Is.LessThan(.15f));
            WriteViewport(stage, caseId + "-landing");

            var animator = pet.GetComponentInChildren<Animator>();
            Assert.That(animator, Is.Not.Null);
            if (reason != AbilityKit.Demo.Moba.Share.ActorDespawnReason.Unknown)
            {
                var despawn = FindFrame(timeline, sample => sample.Despawns.Any(entry => entry.ActorId == petId &&
                    entry.Reason == (byte)reason));
                Assert.That(despawn, Is.GreaterThan(spawn));
                Assert.That(timeline.Frames[despawn].Actors.Any(actor => actor.Projection.ActorId == petId), Is.False);
                stage.Advance(despawn - 1);
                Assert.That(FindPreviewEffect(summonName), Is.SameAs(pet));
                if (reason == AbilityKit.Demo.Moba.Share.ActorDespawnReason.SummonTimeout)
                    AssertPreviewAnimation(animator, "Void_Annie_Tibbers_Idle");
                var lastPosition = pet.position;
                var deathFrame = despawn + timeline.TickRate / 2;
                stage.Advance(deathFrame);
                Assert.That(FindPreviewEffect(summonName), Is.SameAs(pet));
                AssertPreviewAnimation(animator, "Void_Annie_Tibbers_Death");
                Assert.That(animator.GetCurrentAnimatorStateInfo(0).normalizedTime, Is.InRange(.01f, .99f));
                Assert.That(Vector3.Distance(lastPosition, pet.position), Is.LessThan(.001f));
                WriteViewport(stage, caseId + "-retiring");
                stage.Advance(timeline.Frames.Count - 1);
                Assert.That(FindPreviewEffect(summonName), Is.Null);
                stage.Advance(deathFrame);
                AssertPreviewAnimation(FindPreviewEffect(summonName).GetComponentInChildren<Animator>(), "Void_Annie_Tibbers_Death");
            }
            else
            {
                var running = FindFrame(timeline, sample => sample.Actors.Any(actor => actor.Projection.ActorId == petId &&
                    actor.Action.Path == "life/alive/action/moving"));
                Assert.That(running, Is.GreaterThan(spawn));
                stage.Advance(running + 3);
                Assert.That(FindPreviewEffect(summonName), Is.SameAs(pet));
                AssertPreviewAnimation(animator, "Void_Annie_Tibbers_Run");
                WriteViewport(stage, caseId + "-running");
                stage.Advance(timeline.Frames.Count - 1);
                AssertPreviewAnimation(animator, "Void_Annie_Tibbers_Idle");
                Assert.That(pet.position.x, Is.GreaterThan(9f));
                var settledPosition = pet.position;
                stage.Advance(timeline.Frames.Count - 10);
                var settledPet = FindPreviewEffect(summonName);
                Assert.That(settledPet, Is.Not.Null);
                Assert.That(Vector3.Distance(settledPet.position, settledPosition), Is.LessThan(.01f));
                AssertPreviewAnimation(settledPet.GetComponentInChildren<Animator>(), "Void_Annie_Tibbers_Idle");
                WriteViewport(stage, caseId + "-settled");
            }
            Assert.That(stage.MissingResources, Is.Zero);
        }

        [Test]
        public void AnnieR_PreviewKeepsTibbersFacingAndAttackProgressContinuous()
        {
            const string caseId = "annie-r-tibbers-target-retention";
            const string summonName = "Void_Annie_Tibbers_Model";
            const int attackSkill = 30030102;
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var start = FindFrame(timeline, sample => sample.Actors.Any(actor => actor.Projection.Code == 30030502));
            Assert.That(start, Is.Positive);
            var petId = timeline.Frames[start].Actors.Single(actor => actor.Projection.Code == 30030502).Projection.ActorId;
            var attackActions = new Dictionary<long, long>();
            var lastSharpTurn = -100;
            var lastProgress = 0f;
            var peakProgress = 0f;
            var lastCast = 0L;
            stage.Load(timeline);
            stage.Advance(start);
            var pet = FindPreviewEffect(summonName);
            Assert.That(pet, Is.Not.Null);
            var animator = pet.GetComponentInChildren<Animator>();
            Assert.That(animator, Is.Not.Null);
            var previousYaw = pet.eulerAngles.y;
            for (var frame = start + 1; frame < timeline.Frames.Count; frame++)
            {
                stage.Advance(frame);
                Assert.That(FindPreviewEffect(summonName), Is.SameAs(pet), $"frame {frame}");
                var yaw = pet.eulerAngles.y;
                if (Mathf.Abs(Mathf.DeltaAngle(previousYaw, yaw)) >= 90f)
                {
                    Assert.That(frame - lastSharpTurn, Is.GreaterThan(4), $"frame {frame}");
                    lastSharpTurn = frame;
                }
                previousYaw = yaw;

                var action = timeline.Frames[frame].Actors.Single(actor => actor.Projection.ActorId == petId).Action;
                if (action.SkillId != attackSkill || action.CastInstanceId <= 0) continue;
                AssertPreviewAnimation(animator, "Void_Annie_Tibbers_Attack1");
                if (attackActions.TryGetValue(action.CastInstanceId, out var actionId))
                    Assert.That(action.InstanceId, Is.EqualTo(actionId), $"frame {frame}");
                else
                    attackActions.Add(action.CastInstanceId, action.InstanceId);

                var progress = animator.GetCurrentAnimatorStateInfo(0).normalizedTime;
                if (action.CastInstanceId == lastCast)
                    Assert.That(progress, Is.GreaterThanOrEqualTo(lastProgress - .002f), $"frame {frame}");
                if (peakProgress <= .35f && progress > .35f) WriteViewport(stage, caseId + "-attack");
                peakProgress = Mathf.Max(peakProgress, progress);
                lastProgress = progress;
                lastCast = action.CastInstanceId;
            }
            Assert.That(attackActions.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(peakProgress, Is.GreaterThan(.35f));
            Assert.That(stage.MissingResources, Is.Zero);
        }

        [TestCase("karthus-r-multi-target", false)]
        [TestCase("karthus-r-stun-interrupt", true)]
        public void KarthusR_PreviewReleasesBothWarningsAndOnlyStrikesOnCompletion(string caseId, bool interrupted)
        {
            const int warningId = 90036013;
            const int impactId = 90036012;
            var warningName = ResourceRoot("moba/presentation/karthus/R_Warning");
            var impactName = ResourceRoot("moba/presentation/karthus/R_Hit");
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage);
            var start = FindFrame(timeline, sample => sample.Cues.Any(entry =>
                (entry.VfxId == warningId || entry.TemplateId == warningId) && entry.Stage == (int)PresentationCueStage.Started));
            var release = FindFrame(timeline, sample => sample.Cues.Any(entry =>
                (entry.VfxId == warningId || entry.TemplateId == warningId) &&
                entry.Stage is (int)PresentationCueStage.Removed or (int)PresentationCueStage.Expired));
            var impact = FindFrame(timeline, sample => sample.Cues.Any(entry => entry.VfxId == impactId &&
                entry.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed));
            Assert.That(start, Is.Positive);
            Assert.That(release, Is.GreaterThan(start + 2));
            var targets = timeline.Frames[start].Cues.Where(entry => (entry.VfxId == warningId || entry.TemplateId == warningId) &&
                entry.Stage == (int)PresentationCueStage.Started).Select(entry => entry.TargetActorId).Distinct().ToArray();
            Assert.That(targets, Has.Length.EqualTo(2));
            var sampleFrame = start + (release - start) / 2;
            stage.Load(timeline);
            stage.Advance(sampleFrame);
            var warnings = FindPreviewEffects(warningName).ToArray();
            Assert.That(warnings, Has.Length.EqualTo(2));
            foreach (var actor in timeline.Frames[sampleFrame].Actors.Where(actor => targets.Contains(actor.Projection.ActorId)))
            {
                var point = new Vector2(actor.Projection.PosX, actor.Projection.PosZ);
                Assert.That(warnings.Count(effect => Vector2.Distance(point, new Vector2(effect.position.x, effect.position.z)) < .15f),
                    Is.EqualTo(1));
            }
            foreach (var effect in warnings) AssertPreviewParticle(effect, "R_Channel/Fx_R/PS_SeekingBeam/PS_GlowSeekingBeam");
            Assert.That(FindPreviewEffects(impactName), Is.Empty);
            WriteViewport(stage, caseId + "-warning");

            if (interrupted)
            {
                Assert.That(impact, Is.EqualTo(-1));
                stage.Advance(release + 2);
                Assert.That(FindPreviewEffects(impactName), Is.Empty);
                WriteViewport(stage, caseId + "-cleared");
            }
            else
            {
                Assert.That(impact, Is.GreaterThan(start));
                stage.Advance(Math.Max(release, impact) + 4);
                var strikes = FindPreviewEffects(impactName).ToArray();
                Assert.That(strikes, Has.Length.EqualTo(2));
                foreach (var point in new[] { new Vector2(7, 5), new Vector2(11, 2) })
                    Assert.That(strikes.Count(effect => Vector2.Distance(point, new Vector2(effect.position.x, effect.position.z)) < .15f),
                        Is.EqualTo(1));
                foreach (var effect in strikes)
                {
                    AssertPreviewParticle(effect, "R_Channel/Fx_R/PS_GlowBeam");
                    AssertPreviewParticle(effect, "Fx_SpellR_Explosion/PS_Glow_Ground_Impact");
                    var beamFlash = effect.Find("R_Channel/Fx_R/PS_BeamFlash");
                    Assert.That(beamFlash == null || !beamFlash.gameObject.activeInHierarchy, Is.True);
                }
                WriteViewport(stage, caseId + "-impact");
            }
            Assert.That(FindPreviewEffects(warningName), Is.Empty);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffects(impactName), Is.Empty);
            stage.Advance(sampleFrame);
            Assert.That(FindPreviewEffects(warningName).Count(), Is.EqualTo(2));
            Assert.That(FindPreviewEffects(impactName), Is.Empty);
            Assert.That(stage.MissingResources, Is.Zero);
        }

        /// <summary>
        /// 验证录制的主动取消会在独立预览中结束引导，并同步清空两名敌人的预警。
        /// </summary>
        [Test]
        public void KarthusR_PreviewCancelClearsWarningsAndReturnsToIdle()
        {
            const int warningId = 90036013;
            const int impactId = 90036012;
            var warningName = ResourceRoot("moba/presentation/karthus/R_Warning");
            var impactName = ResourceRoot("moba/presentation/karthus/R_Hit");
            using var stage = new BattlePreviewStage();
            var timeline = Capture("karthus-r-interrupted", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var start = FindFrame(timeline, frame => frame.Cues.Any(cue => IsWarning(cue) &&
                cue.Stage == (int)PresentationCueStage.Started));
            Assert.That(start, Is.Positive);
            var cancel = FindFrame(timeline, frame => frame.Actors.Any(actor => actor.Projection.Code == 3006 &&
                actor.Action.CastInstanceId == 0), start + 1);
            Assert.That(cancel, Is.GreaterThan(start + 2));
            var expectedTargets = timeline.Frames[start].Actors.Where(actor => actor.Projection.TeamId == 2)
                .Select(actor => actor.Projection.ActorId).ToArray();
            Assert.That(expectedTargets, Has.Length.EqualTo(2));
            var releasedTargets = timeline.Frames[cancel].Cues.Where(cue => IsWarning(cue) &&
                cue.Stage is (int)PresentationCueStage.Removed or (int)PresentationCueStage.Expired)
                .Select(cue => cue.TargetActorId).ToArray();
            Assert.That(releasedTargets, Is.EquivalentTo(expectedTargets));
            Assert.That(timeline.Frames.SelectMany(frame => frame.Cues).Any(cue => cue.VfxId == impactId), Is.False);

            stage.Load(timeline);
            stage.Advance(cancel - 1);
            Assert.That(FindPreviewEffects(warningName).Count(), Is.EqualTo(2));
            AssertPreviewAnimation(FindPreviewEffect("Karthus_Project_Model").GetComponentInChildren<Animator>(), "Karthus_Model_SpellR");
            stage.Advance(cancel);
            Assert.That(FindPreviewEffects(warningName), Is.Empty);
            AssertPreviewAnimation(FindPreviewEffect("Karthus_Project_Model").GetComponentInChildren<Animator>(), "Karthus_Model_Idle");
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffects(warningName), Is.Empty);
            Assert.That(FindPreviewEffects(impactName), Is.Empty);
            stage.Advance(cancel - 1);
            Assert.That(FindPreviewEffects(warningName).Count(), Is.EqualTo(2));

            static bool IsWarning(MobaPresentationCueSnapshotEntry cue) => cue.VfxId == warningId || cue.TemplateId == warningId;
        }

        /// <summary>
        /// 单目标预设只在同一敌人位置各实例化一次预警与落雷。
        /// </summary>
        [Test]
        public void KarthusR_PreviewSingleTargetGetsOneWarningAndStrike()
        {
            const int warningId = 90036013;
            const int impactId = 90036012;
            var warningName = ResourceRoot("moba/presentation/karthus/R_Warning");
            var impactName = ResourceRoot("moba/presentation/karthus/R_Hit");
            using var stage = new BattlePreviewStage();
            var timeline = Capture("karthus-r", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var warningFrame = FindFrame(timeline, frame => frame.Cues.Any(cue =>
                (cue.VfxId == warningId || cue.TemplateId == warningId) && cue.Stage == (int)PresentationCueStage.Started));
            Assert.That(warningFrame, Is.Positive);
            var strikeFrame = FindFrame(timeline, frame => frame.Cues.Any(cue => cue.VfxId == impactId &&
                cue.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed));
            Assert.That(strikeFrame, Is.GreaterThan(warningFrame + 4));

            stage.Load(timeline);
            stage.Advance(warningFrame + 4);
            AssertOnOnlyEnemy(warningName, warningFrame + 4);
            Assert.That(FindPreviewEffects(impactName), Is.Empty);
            stage.Advance(strikeFrame + 4);
            Assert.That(FindPreviewEffects(warningName), Is.Empty);
            AssertOnOnlyEnemy(impactName, strikeFrame + 4);

            void AssertOnOnlyEnemy(string effectName, int frame)
            {
                var target = timeline.Frames[frame].Actors.Single(actor => actor.Projection.TeamId == 2).Projection;
                var effect = FindPreviewEffect(effectName);
                Assert.That(effect, Is.Not.Null, effectName);
                Assert.That(Vector2.Distance(new Vector2(target.PosX, target.PosZ),
                    new Vector2(effect.position.x, effect.position.z)), Is.LessThan(.15f), effectName);
            }
        }

        private static void AssertPreviewAnimation(Animator animator, string name) =>
            Assert.That(animator.GetCurrentAnimatorStateInfo(0).shortNameHash, Is.EqualTo(Animator.StringToHash(name)), name);

        private static void AssertPreviewParticle(Transform effect, string path)
        {
            var child = effect.Find(path);
            Assert.That(child, Is.Not.Null, path);
            Assert.That(child.gameObject.activeInHierarchy && child.GetComponent<ParticleSystem>().emission.enabled, Is.True, path);
        }

        /// <summary>
        /// 验证普通攻击的动作、弹道前进、命中切换和回拖复现。
        /// </summary>
        [Test]
        public void KarthusBasicAttack_PreviewAdvancesMissileUntilSingleImpact()
        {
            const int projectileId = 32060101;
            const string flightName = "AA_Projectile";
            const string impactName = "Karthus_Project_AA_Hit";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("karthus-basic-attack", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var launch = FindFrame(timeline, frame => frame.Projectiles.Any(entry =>
                entry.TemplateId == projectileId && entry.Kind == (int)ProjectileEventKind.Spawn));
            Assert.That(launch, Is.Positive);
            var missile = timeline.Frames[launch].Projectiles.Single(entry =>
                entry.TemplateId == projectileId && entry.Kind == (int)ProjectileEventKind.Spawn);
            var contact = FindFrame(timeline, frame => frame.Projectiles.Any(entry =>
                entry.ProjectileId == missile.ProjectileId && entry.Kind == (int)ProjectileEventKind.Hit), launch + 1);
            Assert.That(contact, Is.GreaterThan(launch + 2));
            var hit = timeline.Frames[contact].Projectiles.Single(entry =>
                entry.ProjectileId == missile.ProjectileId && entry.Kind == (int)ProjectileEventKind.Hit);
            var endpoint = new Vector3(hit.X, hit.Y, hit.Z);
            var target = timeline.Frames[contact].Actors.Single(actor => actor.Projection.TeamId == 2).Projection;
            var targetPosition = new Vector3(target.PosX, target.PosY, target.PosZ);

            stage.Load(timeline);
            stage.Advance(launch - 1);
            var animator = FindPreviewEffect("Karthus_Project_Model").GetComponentInChildren<Animator>();
            AssertPreviewAnimation(animator, "Karthus_Model_AutoAttack");
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            Assert.That(FindPreviewEffect(impactName), Is.Null);

            stage.Advance(launch);
            var flight = FindPreviewEffect(flightName);
            Assert.That(flight, Is.Not.Null);
            var initialDistance = Vector3.Distance(flight.position, endpoint);
            var midpoint = launch + (contact - launch) / 2;
            stage.Advance(midpoint);
            Assert.That(FindPreviewEffect(flightName), Is.SameAs(flight));
            var midPosition = flight.position;
            Assert.That(Vector3.Distance(midPosition, endpoint), Is.LessThan(initialDistance - .1f));
            Assert.That(flight.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled), Is.True);
            Assert.That(FindPreviewEffect(impactName), Is.Null);

            stage.Advance(contact);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            var impact = FindPreviewEffect(impactName);
            Assert.That(impact, Is.Not.Null);
            Assert.That(Vector3.Distance(impact.position, targetPosition), Is.LessThan(.02f));
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            stage.Advance(midpoint);
            Assert.That(Vector3.Distance(FindPreviewEffect(flightName).position, midPosition), Is.LessThan(.02f));
            Assert.That(FindPreviewEffect(impactName), Is.Null);
        }

        /// <summary>
        /// 验证灵体期间可以采样施法动作，而灵体及光环在复活时从视口同步退场。
        /// </summary>
        [Test]
        public void KarthusPassive_PreviewKeepsSpiritThroughDeathCastAndClearsOnRespawn()
        {
            const string modelName = "Karthus_Project_Model";
            const string spiritName = "Karthus_Project_Death";
            const string auraName = "E_Aura";
            const string flareName = "Karthus_Project_Q_HandFlare";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("karthus-passive-respawn", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var spiritStart = FindFrame(timeline, frame => frame.Actors.Any(actor => actor.Projection.Code == 3006 &&
                actor.Action.Path == "life/dead/death/spirit.ready"));
            Assert.That(spiritStart, Is.Positive);
            var cast = FindFrame(timeline, frame => frame.Actors.Any(actor => actor.Projection.Code == 3006 &&
                actor.Action.Path == "life/dead/death/spirit.casting" && actor.Action.SkillId == 30060602), spiritStart + 1);
            Assert.That(cast, Is.GreaterThan(spiritStart + 3));
            var respawn = FindFrame(timeline, frame => frame.Actors.Any(actor => actor.Projection.Code == 3006 &&
                actor.Action.Path?.StartsWith("life/alive/", StringComparison.Ordinal) == true), cast + 1);
            Assert.That(respawn, Is.GreaterThan(cast + 4));

            stage.Load(timeline);
            stage.Advance(spiritStart - 1);
            Assert.That(FindPreviewEffect(spiritName), Is.Null);
            stage.Advance(spiritStart + 2);
            var spirit = FindPreviewEffect(spiritName);
            var aura = FindPreviewEffect(auraName);
            Assert.That(spirit, Is.Not.Null);
            Assert.That(aura, Is.Not.Null);
            var deathPosition = spirit.position;

            stage.Advance(cast + 3);
            AssertPreviewAnimation(FindPreviewEffect(modelName).GetComponentInChildren<Animator>(), "Karthus_Model_SpellQ");
            Assert.That(FindPreviewEffect(flareName), Is.Not.Null);
            Assert.That(FindPreviewEffect(spiritName), Is.SameAs(spirit));
            stage.Advance(respawn - 1);
            Assert.That(FindPreviewEffect(spiritName), Is.SameAs(spirit));
            Assert.That(FindPreviewEffect(auraName), Is.SameAs(aura));
            Assert.That(Vector3.Distance(deathPosition, spirit.position), Is.LessThan(.02f));

            stage.Advance(respawn);
            AssertPreviewAnimation(FindPreviewEffect(modelName).GetComponentInChildren<Animator>(), "Karthus_Model_Idle");
            Assert.That(FindPreviewEffect(spiritName), Is.Null);
            Assert.That(FindPreviewEffect(auraName), Is.Null);
            Assert.That(FindPreviewEffect(flareName), Is.Null);
            stage.Advance(cast + 3);
            Assert.That(Vector3.Distance(FindPreviewEffect(spiritName).position, deathPosition), Is.LessThan(.02f));
            Assert.That(FindPreviewEffect(auraName), Is.Not.Null);
            Assert.That(FindPreviewEffect(flareName), Is.Not.Null);
        }

        /// <summary>
        /// 验证已提交的地面预警跨越施法者阵亡，并在原位置只爆炸一次。
        /// </summary>
        [Test]
        public void KarthusQ_PreviewCommittedWarningSurvivesOwnerDeath()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("karthus-q-committed-before-death", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var death = FindFrame(timeline, sample => sample.Actors.Any(actor =>
                actor.Projection.Code == 3006 && actor.Projection.Hp <= 0f));
            var warning = FindFrame(timeline, sample => sample.Cues.Any(cue => Plays(cue.VfxId, cue.Stage, 90036006)));
            var impacts = timeline.Frames.SelectMany((sample, frame) => sample.Cues
                .Where(cue => Plays(cue.VfxId, cue.Stage, 90036008)).Select(_ => frame)).ToArray();
            Assert.That(warning, Is.Positive);
            Assert.That(death, Is.GreaterThan(warning));
            Assert.That(impacts, Has.Length.EqualTo(1));
            var impact = impacts[0];
            Assert.That(impact, Is.GreaterThan(death));

            stage.Load(timeline);
            stage.Advance(death - 1);
            var preDeathWarning = FindPreviewEffect("Q_Warning");
            Assert.That(preDeathWarning, Is.Not.Null);
            var center = preDeathWarning.position;
            stage.Advance(impact - 1);
            Assert.That(FindPreviewEffect("Q_Warning"), Is.SameAs(preDeathWarning));
            Assert.That(FindPreviewEffect("Q_Explosion"), Is.Null);
            stage.Advance(impact + 2);
            var explosion = FindPreviewEffect("Q_Explosion");
            Assert.That(explosion, Is.Not.Null);
            Assert.That(Vector2.Distance(new Vector2(center.x, center.z), new Vector2(explosion.position.x, explosion.position.z)),
                Is.LessThan(.15f));
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect("Q_Explosion"), Is.Null);
            stage.Advance(impact - 1);
            Assert.That(FindPreviewEffect("Q_Warning"), Is.Not.Null);
            stage.Advance(impact + 2);
            Assert.That(FindPreviewEffect("Q_Explosion"), Is.Not.Null);
            Assert.That(stage.MissingResources, Is.Zero);

            static bool Plays(int vfx, int cueStage, int expected) => vfx == expected &&
                cueStage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed;
        }

        /// <summary>
        /// 验证灵体 E 的关闭输入不会重建或隐藏光环，复活才清理，回拖重现同一过程。
        /// </summary>
        [Test]
        public void KarthusE_PreviewSpiritAuraIgnoresToggleAndClearsOnRespawn()
        {
            const string auraName = "E_Aura";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("karthus-e-spirit-toggle", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var death = FindFrame(timeline, sample => Hp(sample) <= 0f);
            Assert.That(death, Is.Positive);
            var respawn = FindFrame(timeline, sample => Hp(sample) > 0f, death + 1);
            var beforeToggle = Mathf.RoundToInt(2.3f * timeline.TickRate);
            var afterToggle = Mathf.RoundToInt(3.2f * timeline.TickRate);
            Assert.That(beforeToggle, Is.GreaterThan(death));
            Assert.That(respawn, Is.GreaterThan(afterToggle));

            stage.Load(timeline);
            stage.Advance(death - 1);
            Assert.That(FindPreviewEffect(auraName), Is.Null);
            stage.Advance(beforeToggle);
            var aura = FindPreviewEffect(auraName);
            Assert.That(aura, Is.Not.Null);
            stage.Advance(afterToggle);
            Assert.That(FindPreviewEffect(auraName), Is.SameAs(aura));
            stage.Advance(respawn - 1);
            Assert.That(FindPreviewEffect(auraName), Is.SameAs(aura));
            stage.Advance(respawn);
            Assert.That(FindPreviewEffect(auraName), Is.Null);
            stage.Advance(beforeToggle);
            Assert.That(FindPreviewEffect(auraName), Is.Not.Null);
            stage.Advance(respawn);
            Assert.That(FindPreviewEffect(auraName), Is.Null);
            Assert.That(stage.MissingResources, Is.Zero);

            float Hp(BattlePresentationFrame sample) => sample.Actors.Single(actor => actor.Projection.Code == 3006).Projection.Hp;
        }

        /// <summary>
        /// 验证 Q 的施法粒子在地面预警之前随右手动作采样。
        /// </summary>
        [Test]
        public void KarthusQ_PreviewSamplesHandFlareBeforeGroundWarning()
        {
            const string effectName = "Karthus_Project_Q_HandFlare";
            const string socketPath = "Root/Spine1/Spine2/Spine3/R_Clavicle/R_Shoulder/R_Elbow/R_Hand";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("karthus-q", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var cast = FindFrame(timeline, sample => sample.Actors.Any(actor =>
                actor.Action.SkillId == 30060201 && actor.Action.CastInstanceId > 0));
            Assert.That(cast, Is.Positive);
            var warning = FindFrame(timeline, sample => sample.Cues.Any(entry => entry.VfxId == 90036006 &&
                entry.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed));
            Assert.That(warning, Is.GreaterThan(cast + 3));
            var early = cast + (warning - cast) / 2;
            var late = warning - 1;
            stage.Load(timeline);
            stage.Advance(cast - 1);
            Assert.That(FindPreviewEffect(effectName), Is.Null);
            stage.Advance(early);
            var model = FindPreviewEffect("Karthus_Project_Model");
            var hand = model?.Find(socketPath);
            Assert.That(hand, Is.Not.Null);
            var animator = model.GetComponentInChildren<Animator>();
            Assert.That(animator.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Karthus_Model_SpellQ"), Is.True);
            var flare = FindPreviewEffect(effectName);
            Assert.That(flare, Is.Not.Null);
            var position = hand.position;
            Assert.That(Vector3.Distance(position, flare.position), Is.LessThan(.02f));
            stage.Advance(late);
            Assert.That(FindPreviewEffect(effectName), Is.SameAs(flare));
            Assert.That(Vector3.Distance(position, hand.position), Is.GreaterThan(.01f));
            Assert.That(Vector3.Distance(hand.position, flare.position), Is.LessThan(.02f));
            Assert.That(flare.GetComponentsInChildren<ParticleSystem>().Any(system =>
                system.particleCount > 0 && system.GetComponent<ParticleSystemRenderer>().enabled), Is.True);
            var castEnd = FindFrame(timeline, sample => !sample.Actors.Any(actor =>
                actor.Action.SkillId == 30060201 && actor.Action.CastInstanceId > 0), warning);
            Assert.That(castEnd, Is.GreaterThan(warning));
            stage.Advance(castEnd);
            Assert.That(FindPreviewEffect(effectName), Is.Null);
            stage.Advance(early);
            var replayHand = FindPreviewEffect("Karthus_Project_Model").Find(socketPath);
            Assert.That(Vector3.Distance(position, replayHand.position), Is.LessThan(.02f));
            Assert.That(Vector3.Distance(replayHand.position, FindPreviewEffect(effectName).position), Is.LessThan(.02f));
        }

        /// <summary>
        /// 验证双目标共用一个落点和一次可见爆炸，不重复验证伤害数值。
        /// </summary>
        [Test]
        public void KarthusQ_PreviewPlaysOneBlastAtTheSharedCastPoint()
        {
            const string caseId = "karthus-q-two-targets";
            const string warningName = "Q_Warning";
            const string blastName = "Q_Explosion";
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var warningFrame = FindFrame(timeline, sample => sample.Cues.Any(entry => entry.VfxId == 90036006 &&
                entry.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed));
            var blasts = timeline.Frames.SelectMany((sample, frame) => sample.Cues.Where(entry => entry.VfxId == 90036008 &&
                entry.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed).Select(_ => frame)).ToArray();
            Assert.That(warningFrame, Is.Positive);
            Assert.That(blasts, Has.Length.EqualTo(1));
            var impactFrame = blasts[0];
            Assert.That(impactFrame, Is.GreaterThan(warningFrame + 2));

            stage.Load(timeline);
            stage.Advance(impactFrame - 1);
            var warning = FindPreviewEffect(warningName);
            Assert.That(warning, Is.Not.Null);
            var center = new Vector2(warning.position.x, warning.position.z);
            Assert.That(Vector2.Distance(center, new Vector2(7f, 0f)), Is.LessThan(.15f));
            Assert.That(FindPreviewEffect(blastName), Is.Null);
            stage.Advance(impactFrame + 3);
            var blast = FindPreviewEffect(blastName);
            Assert.That(blast, Is.Not.Null);
            Assert.That(Vector2.Distance(center, new Vector2(blast.position.x, blast.position.z)), Is.LessThan(.15f));
            WriteViewport(stage, caseId + "-one-blast", blast);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(warningName), Is.Null);
            Assert.That(FindPreviewEffect(blastName), Is.Null);
        }

        /// <summary>
        /// 验证主动开关分支保持同一光环随施法者移动，并在移动后的地点关闭。
        /// </summary>
        [Test]
        public void KarthusE_PreviewKeepsOneAuraWhileMovingBeforeManualStop()
        {
            const int auraId = 90036005;
            const string auraName = "E_Aura";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("karthus-e", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            bool IsAura(MobaPresentationCueSnapshotEntry entry) => entry.VfxId == auraId || entry.TemplateId == auraId;
            var start = FindFrame(timeline, sample => sample.Cues.Any(entry => IsAura(entry) &&
                entry.Stage == (int)PresentationCueStage.Started));
            Assert.That(start, Is.Positive);
            var release = FindFrame(timeline, sample => sample.Cues.Any(entry => IsAura(entry) &&
                entry.Stage is (int)PresentationCueStage.Removed or (int)PresentationCueStage.Expired), start + 1);
            Assert.That(release, Is.GreaterThan(start + 2 * timeline.TickRate));
            var stopFrame = FindFrame(timeline, sample => sample.Cues.Any(entry => entry.VfxId == 90036018 &&
                entry.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed), start + 1);
            Assert.That(stopFrame, Is.InRange(release - 1, release + 2));

            stage.Load(timeline);
            stage.Advance(start + 1);
            var aura = FindPreviewEffect(auraName);
            Assert.That(aura, Is.Not.Null);
            Assert.That(aura.position.z, Is.LessThan(-2f));
            stage.Advance(release - 1);
            var caster = timeline.Frames[release - 1].Actors.Single(actor => actor.Projection.Code == 3006).Projection;
            var destination = new Vector2(caster.PosX, caster.PosZ);
            Assert.That(destination.y, Is.GreaterThan(2f));
            Assert.That(FindPreviewEffect(auraName), Is.SameAs(aura));
            Assert.That(Vector2.Distance(new Vector2(aura.position.x, aura.position.z), destination), Is.LessThan(.15f));
            stage.Advance(Math.Max(release, stopFrame));
            Assert.That(FindPreviewEffect(auraName), Is.Null);
            var stop = FindPreviewEffect("E_Deactivation");
            Assert.That(stop, Is.Not.Null);
            Assert.That(Vector2.Distance(new Vector2(stop.position.x, stop.position.z), destination), Is.LessThan(.15f));
        }

        /// <summary>
        /// 验证法力耗尽时移除常驻光环，仅播放一次关闭特效，回拖后可重播。
        /// </summary>
        [Test]
        public void KarthusE_PreviewReleasesAuraOnManaDepletion()
        {
            const string caseId = "karthus-e-mana-depleted";
            const int auraId = 90036005;
            const int deactivationId = 90036018;
            const string auraName = "E_Aura";
            const string deactivationName = "E_Deactivation";
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var start = FindFrame(timeline, sample => sample.Cues.Any(entry =>
                (entry.VfxId == auraId || entry.TemplateId == auraId) && entry.Stage == (int)PresentationCueStage.Started));
            var release = FindFrame(timeline, sample => sample.Cues.Any(entry =>
                (entry.VfxId == auraId || entry.TemplateId == auraId) &&
                entry.Stage is (int)PresentationCueStage.Removed or (int)PresentationCueStage.Expired));
            var deactivations = timeline.Frames.SelectMany((sample, frame) => sample.Cues.Where(entry =>
                entry.VfxId == deactivationId && entry.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed)
                .Select(_ => frame)).ToArray();
            Assert.That(start, Is.Positive);
            Assert.That(release, Is.GreaterThan(start + 1));
            Assert.That(deactivations, Has.Length.EqualTo(1));
            Assert.That(deactivations[0], Is.InRange(release - 1, release + 2));

            var lastActive = Math.Min(release, deactivations[0]) - 1;
            var stopSample = Math.Max(release, deactivations[0]) + Mathf.CeilToInt(.13f * timeline.TickRate);
            TestContext.WriteLine($"光环开始 {start}，移除 {release}，关闭特效 {deactivations[0]}，关闭取证 {stopSample}。");
            stage.Load(timeline);
            stage.Advance(lastActive);
            var aura = FindPreviewEffect(auraName);
            Assert.That(aura, Is.Not.Null);
            Assert.That(FindPreviewEffect(deactivationName), Is.Null);
            var origin = aura.position;
            WriteViewport(stage, caseId + "-aura", aura);

            stage.Advance(release);
            Assert.That(FindPreviewEffect(auraName), Is.Null);
            stage.Advance(stopSample);
            var stop = FindPreviewEffect(deactivationName);
            Assert.That(stop, Is.Not.Null);
            Assert.That(Vector2.Distance(new Vector2(origin.x, origin.z), new Vector2(stop.position.x, stop.position.z)),
                Is.LessThan(.15f));
            WriteViewport(stage, caseId + "-deactivation", stop);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(auraName), Is.Null);
            Assert.That(FindPreviewEffect(deactivationName), Is.Null);
            stage.Advance(lastActive);
            Assert.That(FindPreviewEffect(auraName), Is.Not.Null);
            Assert.That(FindPreviewEffect(deactivationName), Is.Null);
            stage.Advance(stopSample);
            Assert.That(FindPreviewEffect(auraName), Is.Null);
            Assert.That(FindPreviewEffect(deactivationName), Is.Not.Null);
            Assert.That(stage.MissingResources, Is.Zero);
        }

        [Test]
        public void KarthusW_PreviewUsesTheAreaLengthAndRetiresTheWall()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("karthus-w-rank-one-edge", stage);
            var frame = FindFrame(timeline, sample => sample.Cues.Any(entry =>
                entry.VfxId == 90036015 && entry.Stage == (int)PresentationCueStage.Started));
            Assert.That(frame, Is.Positive);

            stage.Load(timeline);
            stage.Advance(frame - 1);
            Assert.That(FindPreviewEffect("W_Area"), Is.Null);
            stage.Advance(frame + timeline.TickRate);
            var wall = FindPreviewEffect("W_Area");
            Assert.That(wall, Is.Not.Null);
            var pillars = wall.GetComponentsInChildren<Transform>(true)
                .Where(node => node.name == "pCylinder8").ToArray();
            Assert.That(pillars.Length, Is.EqualTo(2));
            Assert.That(Vector3.Distance(pillars[0].position, pillars[1].position), Is.EqualTo(8f).Within(.05f));
            Assert.That(wall.lossyScale.y, Is.EqualTo(6f).Within(.01f));
            var animator = wall.GetComponentsInChildren<Animator>(true).Single(item => item.runtimeAnimatorController != null);
            Assert.That(animator.GetCurrentAnimatorStateInfo(0).normalizedTime, Is.GreaterThan(0f));
            WriteViewport(stage, "karthus-w-rank-one");

            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect("W_Area"), Is.Null);
        }

        /// <summary>
        /// 验证保存的初始技能等级能驱动独立预览中的墙体长度与退场。
        /// </summary>
        [Test]
        public void KarthusW_PreviewLoadsRankFiveFromTheScenario()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("karthus-w-rank-five-edge", stage);
            var frame = FindFrame(timeline, sample => sample.Cues.Any(entry =>
                entry.VfxId == 90036015 && entry.Stage == (int)PresentationCueStage.Started));
            Assert.That(frame, Is.Positive);

            stage.Load(timeline);
            stage.Advance(frame + timeline.TickRate);
            var wall = FindPreviewEffect("W_Area");
            Assert.That(wall, Is.Not.Null);
            var pillars = wall.GetComponentsInChildren<Transform>(true)
                .Where(node => node.name == "pCylinder8").ToArray();
            Assert.That(pillars.Length, Is.EqualTo(2));
            var endOffsets = pillars.Select(node => node.position.x - wall.position.x).OrderBy(offset => offset).ToArray();
            Assert.That(endOffsets[0], Is.EqualTo(-6f).Within(.03f));
            Assert.That(endOffsets[1], Is.EqualTo(6f).Within(.03f));
            Assert.That(Vector3.Distance(pillars[0].position, pillars[1].position), Is.EqualTo(12f).Within(.05f));
            Assert.That(wall.lossyScale.x, Is.EqualTo(6f).Within(.01f));
            Assert.That(wall.lossyScale.y, Is.EqualTo(6f).Within(.01f));

            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect("W_Area"), Is.Null);
        }

        /// <summary>
        /// 验证已保存的走位能穿过同一道墙，敌方折返不重播墙体。
        /// </summary>
        [Test]
        public void KarthusW_PreviewPlaysBothCrossingsAndEnemyReturnAroundOneWall()
        {
            const float wallZ = -6f;
            const string wallName = "W_Area";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("karthus-w", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var start = FindFrame(timeline, frame => frame.Cues.Any(cue =>
                cue.VfxId == 90036015 && cue.Stage == (int)PresentationCueStage.Started));
            Assert.That(start, Is.Positive);
            var wallCue = timeline.Frames[start].Cues.Single(cue =>
                cue.VfxId == 90036015 && cue.Stage == (int)PresentationCueStage.Started);
            var enemyId = timeline.Frames[start].Actors.Single(actor => actor.Projection.TeamId == 2).Projection.ActorId;
            var allyId = timeline.Frames[start].Actors.Single(actor => actor.Projection.TeamId == 1 &&
                actor.Projection.Code != 3006).Projection.ActorId;
            Assert.That(PositionZ(timeline.Frames[start], enemyId), Is.LessThan(wallZ - .8f));
            Assert.That(PositionZ(timeline.Frames[start], allyId), Is.LessThan(wallZ - .8f));
            var crossed = FindFrame(timeline, frame => PositionZ(frame, enemyId) > wallZ + .8f &&
                PositionZ(frame, allyId) > wallZ + .8f, start + 1);
            Assert.That(crossed, Is.GreaterThan(start));
            var returned = FindFrame(timeline, frame => PositionZ(frame, enemyId) < wallZ - .8f &&
                PositionZ(frame, allyId) > wallZ + .8f, crossed + 1);
            Assert.That(returned, Is.GreaterThan(crossed));
            var expired = FindFrame(timeline, frame => frame.Cues.Any(cue => cue.VfxId == wallCue.VfxId &&
                cue.InstanceId == wallCue.InstanceId && cue.Stage == (int)PresentationCueStage.Completed), returned + 1);
            Assert.That(expired, Is.GreaterThan(returned));

            stage.Load(timeline);
            stage.Advance(start);
            var wall = FindPreviewEffect(wallName);
            Assert.That(wall, Is.Not.Null);
            Assert.That(wall.position.z, Is.EqualTo(wallZ).Within(.02f));
            stage.Advance(crossed);
            Assert.That(FindPreviewEffect(wallName), Is.SameAs(wall));
            stage.Advance(returned);
            Assert.That(FindPreviewEffect(wallName), Is.SameAs(wall));
            stage.Advance(expired);
            Assert.That(FindPreviewEffect(wallName), Is.Null);
            stage.Advance(crossed);
            Assert.That(FindPreviewEffect(wallName), Is.Not.Null);

            static float PositionZ(BattlePresentationFrame frame, int id) =>
                frame.Actors.Single(actor => actor.Projection.ActorId == id).Projection.PosZ;
        }

        /// <summary>
        /// 验证 Q 蓄力随施法动作挂在掌心，并在发布片段结束时退场。
        /// </summary>
        [Test]
        public void VeigarQ_PreviewSamplesPalmChargeThroughCastWindow()
        {
            const string caseId = "veigar-q";
            const string chargeName = "Veigar_Hextech_Q_Charge";
            const int skillId = 30040201;
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var cast = FindFrame(timeline, sample => sample.Actors.Any(actor =>
                actor.Action.SkillId == skillId && actor.Action.CastInstanceId > 0));
            Assert.That(cast, Is.Positive);
            var castEnd = FindFrame(timeline, sample => !sample.Actors.Any(actor =>
                actor.Action.SkillId == skillId && actor.Action.CastInstanceId > 0), cast + 1);
            var early = cast + Mathf.CeilToInt(.2f * timeline.TickRate);
            var later = cast + Mathf.CeilToInt(.55f * timeline.TickRate);
            Assert.That(castEnd, Is.GreaterThan(later));

            stage.Load(timeline);
            stage.Advance(cast - 1);
            Assert.That(FindPreviewEffect(chargeName), Is.Null);
            var palm = FindPreviewEffect("Veigar_Hextech_Model")?.Find("Pelvis_Translate/R_Hand_Skn/R_Palm_Scale");
            Assert.That(palm, Is.Not.Null);
            stage.Advance(early);
            var charge = FindPreviewEffect(chargeName);
            Assert.That(charge, Is.Not.Null);
            var firstPosition = palm.position;
            Assert.That(Vector3.Distance(charge.position, firstPosition), Is.LessThan(.02f));
            Assert.That(Vector3.Distance(charge.lossyScale, palm.lossyScale), Is.LessThan(.002f));
            if (CanCaptureViewport(out _))
            {
                var visiblePixels = 0;
                var samples = new List<string>();
                foreach (var seconds in new[] { .2f, .27f, .33f })
                {
                    var frame = cast + Mathf.CeilToInt(seconds * timeline.TickRate);
                    stage.Advance(frame);
                    visiblePixels = WriteViewport(stage, caseId + "-palm-charge", charge, allowInvisibleEffect: true);
                    samples.Add($"第 {frame} 帧：{charge.GetComponentsInChildren<ParticleSystem>().Sum(system => system.particleCount)} 个粒子，{visiblePixels} 个变化像素");
                    if (visiblePixels > 20) break;
                }
                TestContext.WriteLine(string.Join("; ", samples));
                Assert.That(visiblePixels, Is.GreaterThan(20), string.Join("; ", samples));
            }
            stage.Advance(later);
            Assert.That(FindPreviewEffect(chargeName), Is.SameAs(charge));
            Assert.That(Vector3.Distance(palm.position, firstPosition), Is.GreaterThan(.01f));
            Assert.That(Vector3.Distance(charge.position, palm.position), Is.LessThan(.02f));
            stage.Advance(castEnd);
            Assert.That(FindPreviewEffect(chargeName), Is.Null);
            stage.Advance(later);
            var replayed = FindPreviewEffect(chargeName);
            Assert.That(replayed, Is.Not.Null);
            var replayedPalm = FindPreviewEffect("Veigar_Hextech_Model").Find("Pelvis_Translate/R_Hand_Skn/R_Palm_Scale");
            Assert.That(Vector3.Distance(replayed.position, replayedPalm.position), Is.LessThan(.02f));
        }

        /// <summary>
        /// 验证普攻前摇、发射和命中特效在独立预览中依次出现并退场。
        /// </summary>
        [Test]
        public void VeigarBasicAttack_PreviewPlaysWindupThenMissileAndImpact()
        {
            const string caseId = "veigar-basic-attack";
            const string flightName = "AA_Projectile";
            const string impactName = "Veigar_Hextech_AA_Hit";
            const int projectileId = 32040011;
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var cast = FindFrame(timeline, sample => sample.Actors.Any(actor =>
                actor.Action.SkillId == 30040101 && actor.Action.CastInstanceId > 0));
            var launch = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == projectileId && entry.Kind == (int)ProjectileEventKind.Spawn));
            Assert.That(cast, Is.Positive);
            Assert.That(launch, Is.GreaterThan(cast + 1));
            var missile = timeline.Frames[launch].Projectiles.Single(entry =>
                entry.TemplateId == projectileId && entry.Kind == (int)ProjectileEventKind.Spawn);
            var contact = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.ProjectileId == missile.ProjectileId && entry.Kind == (int)ProjectileEventKind.Hit), launch + 1);
            Assert.That(contact, Is.GreaterThan(launch));
            var hit = timeline.Frames[contact].Projectiles.Single(entry =>
                entry.ProjectileId == missile.ProjectileId && entry.Kind == (int)ProjectileEventKind.Hit);

            stage.Load(timeline);
            stage.Advance(launch - 1);
            var animator = FindPreviewEffect("Veigar_Hextech_Model").GetComponentInChildren<Animator>();
            Assert.That(animator.GetCurrentAnimatorClipInfo(0).Any(info => info.clip.name == "Veigar_Model_AA"), Is.True);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            stage.Advance(launch);
            var flight = FindPreviewEffect(flightName);
            Assert.That(flight, Is.Not.Null);
            stage.Advance(launch + (contact - launch) / 2);
            Assert.That(FindPreviewEffect(flightName), Is.SameAs(flight));
            Assert.That(FindPreviewEffect(impactName), Is.Null);
            WriteViewport(stage, caseId + "-flight", flight);

            stage.Advance(contact + 2);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            var impact = FindPreviewEffect(impactName);
            Assert.That(impact, Is.Not.Null);
            Assert.That(Vector3.Distance(impact.position, new Vector3(hit.X, hit.Y, hit.Z)), Is.LessThan(.02f));
            WriteViewport(stage, caseId + "-impact", impact);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            Assert.That(FindPreviewEffect(impactName), Is.Null);
        }

        [Test]
        public void VeigarW_PreviewRendersPalmCharge()
        {
            const string caseId = "veigar-w";
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var cast = FindFrame(timeline, sample => sample.Actors.Any(actor =>
                actor.Action.SkillId == 30040301 && actor.Action.CastInstanceId > 0));
            Assert.That(cast, Is.Positive);
            stage.Load(timeline);
            void AssertChargeMounted(Transform effect)
            {
                var palm = FindPreviewEffect("Veigar_Hextech_Model")?.Find("Pelvis_Translate/R_Hand_Skn/R_Palm_Scale");
                Assert.That(palm, Is.Not.Null);
                Assert.That(effect, Is.Not.Null);
                Assert.That(Vector3.Distance(effect.position, palm.position), Is.LessThan(.02f));
                Assert.That(Vector3.Distance(effect.lossyScale, palm.lossyScale), Is.LessThan(.002f));
                Assert.That(Vector3.Distance(effect.Find("Fx_WCharge").position, palm.position), Is.LessThan(.5f));
            }

            var visiblePixels = 0;
            var samples = new List<string>();
            if (CanCaptureViewport(out _))
            {
                foreach (var seconds in new[] { .25f, .35f, .45f, .55f, .7f, .9f })
                {
                    var sampleFrame = cast + Mathf.CeilToInt(seconds * timeline.TickRate);
                    stage.Advance(sampleFrame);
                    var charge = FindPreviewEffect("Veigar_Hextech_W_Charge");
                    if (charge == null) continue;
                    AssertChargeMounted(charge);
                    visiblePixels = WriteViewport(stage, caseId + "-palm-charge", charge, allowInvisibleEffect: true);
                    var particles = charge.GetComponentsInChildren<ParticleSystem>();
                    samples.Add($"frame {sampleFrame}: {particles.Sum(system => system.particleCount)} particles, {visiblePixels} changed pixels");
                    if (visiblePixels > 20) break;
                }
                TestContext.WriteLine(string.Join("; ", samples));
                Assert.That(visiblePixels, Is.GreaterThan(20), string.Join("; ", samples));
            }
            stage.Advance(cast + Mathf.CeilToInt(.35f * timeline.TickRate));
            AssertChargeMounted(FindPreviewEffect("Veigar_Hextech_W_Charge"));
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect("Veigar_Hextech_W_Charge"), Is.Null);
        }

        [TestCase("veigar-w", false)]
        [TestCase("veigar-w-target-leaves", true)]
        public void VeigarW_PreviewKeepsTheFallingMatterAndImpactAtTheCastPoint(string caseId, bool targetLeaves)
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var start = FindCueStart(timeline, 90034016);
            Assert.That(start, Is.Positive);
            int AreaFrame(float seconds) => start + Mathf.CeilToInt(seconds * timeline.TickRate);

            stage.Load(timeline);
            var warningFrame = AreaFrame(.25f);
            stage.Advance(warningFrame);
            var area = FindPreviewEffect("W_Area");
            Assert.That(area, Is.Not.Null);
            var origin = area.position;
            Assert.That(Vector3.Distance(origin, new Vector3(7f, 0f, 1f)), Is.LessThan(.1f));
            var warning = area.Find("Warning");
            var falling = area.Find("Falling");
            var impact = area.Find("Impact");
            Assert.That(warning.gameObject.activeInHierarchy, Is.True);
            Assert.That(falling.gameObject.activeInHierarchy, Is.False);
            Assert.That(impact.gameObject.activeInHierarchy, Is.False);
            if (!targetLeaves) WriteViewport(stage, caseId + "-warning", warning);

            stage.Advance(AreaFrame(.8f));
            Assert.That(falling.gameObject.activeInHierarchy, Is.True);
            var earlyHeight = falling.position.y;
            stage.Advance(AreaFrame(1.05f));
            Assert.That(warning.gameObject.activeInHierarchy, Is.True);
            Assert.That(falling.gameObject.activeInHierarchy, Is.True);
            Assert.That(falling.position.y, Is.LessThan(earlyHeight - 1f));
            Assert.That(impact.gameObject.activeInHierarchy, Is.False);
            if (!targetLeaves) WriteViewport(stage, caseId + "-falling", falling);

            var impactFrame = AreaFrame(1.32f);
            stage.Advance(impactFrame);
            Assert.That(FindPreviewEffect("W_Area"), Is.SameAs(area));
            Assert.That(warning.gameObject.activeInHierarchy, Is.False);
            Assert.That(falling.gameObject.activeInHierarchy, Is.False);
            Assert.That(impact.gameObject.activeInHierarchy, Is.True);
            Assert.That(Vector3.Distance(impact.position, origin), Is.LessThan(.1f));
            if (targetLeaves)
            {
                var targetId = timeline.Frames[0].Actors.Single(actor =>
                    Mathf.Abs(actor.Projection.PosZ - origin.z) < .1f).Projection.ActorId;
                var target = timeline.Frames[impactFrame].Actors.Single(actor => actor.Projection.ActorId == targetId);
                Assert.That(target.Projection.PosX - origin.x, Is.GreaterThan(3.5f));
            }
            WriteViewport(stage, caseId + "-impact", impact);

            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect("W_Area"), Is.Null);
            stage.Advance(warningFrame);
            var restored = FindPreviewEffect("W_Area");
            Assert.That(restored, Is.Not.Null);
            Assert.That(restored.Find("Warning").gameObject.activeInHierarchy, Is.True);
            Assert.That(restored.Find("Impact").gameObject.activeInHierarchy, Is.False);
        }

        [Test]
        public void VeigarE_PreviewPlaysWarningThenBoundaryAndRestoresWarningOnSeek()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("veigar-e-boundary", stage);
            var frame = FindFrame(timeline, sample => sample.Cues.Any(entry =>
                entry.VfxId == 90034017 && entry.Stage == (int)PresentationCueStage.Started));
            Assert.That(frame, Is.Positive);

            stage.Load(timeline);
            stage.Advance(frame + timeline.TickRate / 4);
            var cage = FindPreviewEffect("E_Area");
            Assert.That(cage, Is.Not.Null);
            Assert.That(cage.Find("Warning").gameObject.activeInHierarchy, Is.True);
            Assert.That(cage.Find("Boundary").gameObject.activeInHierarchy, Is.False);
            WriteViewport(stage, "veigar-e-warning");

            stage.Advance(frame + timeline.TickRate);
            Assert.That(FindPreviewEffect("E_Area"), Is.SameAs(cage));
            Assert.That(cage.Find("Warning").gameObject.activeInHierarchy, Is.False);
            Assert.That(cage.Find("Boundary").gameObject.activeInHierarchy, Is.True);
            WriteViewport(stage, "veigar-e-boundary");

            stage.Advance(frame + timeline.TickRate / 4);
            Assert.That(cage == null, Is.True);
            Assert.That(FindPreviewEffect("E_Area").Find("Warning").gameObject.activeInHierarchy, Is.True);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect("E_Area"), Is.Null);
        }

        [Test]
        public void VeigarE_PreviewRendersWeaponFlashOnAnimatedWeaponEye()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("veigar-e", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var cast = FindFrame(timeline, sample => sample.Actors.Any(actor =>
                actor.Action.SkillId == 30040401 && actor.Action.CastInstanceId > 0));
            Assert.That(cast, Is.Positive);

            stage.Load(timeline);
            stage.Advance(cast);
            const string flashName = "Veigar_Hextech_E_WeaponActivation";
            Assert.That(FindPreviewEffect(flashName), Is.Null);
            var model = FindPreviewEffect("Veigar_Hextech_Model");
            Assert.That(model, Is.Not.Null);
            var socket = model.Find("Pelvis_Translate/L_Hand_Skn/Weapon/Weapon_Eye");
            Assert.That(socket, Is.Not.Null);

            var expectedStart = cast + Mathf.CeilToInt(.375f * timeline.TickRate);
            for (var frame = cast + 1; frame <= expectedStart + 2; frame++)
            {
                stage.Advance(frame);
                var flash = FindPreviewEffect(flashName);
                if (flash == null) continue;

                Assert.That(frame, Is.GreaterThanOrEqualTo(expectedStart - 2));
                stage.Advance(frame + 4);
                Assert.That(FindPreviewEffect(flashName), Is.SameAs(flash));
                Assert.That(Vector3.Distance(flash.position, socket.position), Is.LessThan(.02f));
                Assert.That(Quaternion.Angle(flash.rotation, socket.rotation), Is.LessThan(1f));
                WriteViewport(stage, "veigar-e-weapon-flash", flash);
                stage.Advance(timeline.Frames.Count - 1);
                Assert.That(FindPreviewEffect(flashName), Is.Null);
                stage.Advance(frame + 4);
                Assert.That(FindPreviewEffect(flashName), Is.Not.Null);
                return;
            }
            Assert.Fail("The weapon flash did not start in the authored cast window.");
        }

        [Test]
        public void VeigarE_PreviewShowsOneCageAtBothBoundaryContactCues()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("veigar-e-boundary", stage, out var rejections);
            Assert.That(rejections, Is.Empty);

            var contacts = timeline.Frames.SelectMany((sample, index) => sample.Cues
                .Where(entry => entry.VfxId == 90034021 &&
                    entry.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed)
                .Select(_ => index)).ToArray();
            Assert.That(contacts, Has.Length.EqualTo(2), "Expected a growth cue from each champion crossing the boundary.");
            Assert.That(contacts[1], Is.GreaterThan(contacts[0]));

            stage.Load(timeline);
            stage.Advance(contacts[0]);
            var cage = FindPreviewEffect("E_Area");
            Assert.That(cage, Is.Not.Null);
            var boundary = cage.Find("Boundary");
            Assert.That(boundary.gameObject.activeInHierarchy, Is.True);
            WriteViewport(stage, "veigar-e-boundary-contact-first", boundary);
            stage.Advance(contacts[1]);
            Assert.That(FindPreviewEffect("E_Area"), Is.SameAs(cage));
            Assert.That(boundary.gameObject.activeInHierarchy, Is.True);
            WriteViewport(stage, "veigar-e-boundary-contact-second", boundary);
        }

        /// <summary>
        /// 验证牢笼到期退场不会在预览里提前解除中招角色的移动限制。
        /// </summary>
        [Test]
        public void VeigarE_PreviewClearsCageBeforeTargetCanMove()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("veigar-e-late-stun", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var contact = FindFrame(timeline, sample => sample.Cues.Any(entry => entry.VfxId == 90034021 &&
                entry.Stage is (int)PresentationCueStage.Started or (int)PresentationCueStage.Executed));
            Assert.That(contact, Is.Positive);
            var stoppedX = TargetX(timeline.Frames[contact + 1]);
            Assert.That(stoppedX, Is.LessThan(TargetX(timeline.Frames[0]) - .05f));
            var resumed = FindFrame(timeline, sample => TargetX(sample) < stoppedX - .01f, contact + 2);
            Assert.That(resumed, Is.GreaterThan(contact + 3));

            stage.Load(timeline);
            stage.Advance(contact);
            var cage = FindPreviewEffect("E_Area");
            Assert.That(cage, Is.Not.Null);
            Assert.That(cage.Find("Boundary").gameObject.activeInHierarchy, Is.True);
            var cageEnd = -1;
            for (var frame = contact + 1; frame < resumed; frame++)
            {
                stage.Advance(frame);
                var current = FindPreviewEffect("E_Area");
                if (current == null)
                {
                    cageEnd = frame;
                    break;
                }
                Assert.That(current, Is.SameAs(cage));
            }
            Assert.That(cageEnd, Is.GreaterThan(contact + 1));
            var cueStart = FindCueStart(timeline, 90034017);
            Assert.That(cueStart, Is.Positive);
            Assert.That(cageEnd - cueStart, Is.EqualTo(Mathf.RoundToInt(3.5f * timeline.TickRate)).Within(1));
            Assert.That(resumed, Is.GreaterThan(cageEnd + 2));
            stage.Advance(resumed);
            Assert.That(FindPreviewEffect("E_Area"), Is.Null);
            stage.Advance(contact);
            Assert.That(FindPreviewEffect("E_Area")?.Find("Boundary").gameObject.activeInHierarchy, Is.True);
            stage.Advance(cageEnd);
            Assert.That(FindPreviewEffect("E_Area"), Is.Null);
            Assert.That(stage.MissingResources, Is.Zero);

            float TargetX(BattlePresentationFrame frame) =>
                frame.Actors.Single(actor => actor.Projection.Code == 3007).Projection.PosX;
        }

        [Test]
        public void LuxW_PreviewKeepsBothWeaponEffectsOnTheirAnimatedSockets()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("lux-w", stage);
            stage.Load(timeline);
            var caster = FindPreviewEffect("Lux_DarkStar_Model");
            Assert.That(caster, Is.Not.Null);
            const string hand = "root/spine/chest/R_Shoulder/R_UpArm/R_ForeArm/R_Hand/";
            var mainSocket = caster.Find(hand + "WEAPON/BUFFBONE_GLB_WEAPON_1/BUFFBONE_CSTM_WEAPON_4");
            var altSocket = caster.Find(hand + "WEAPON_b/BUFFBONE_CSTM_WEAPON_1/BUFFBONE_CSTM_WEAPON_2");
            Assert.That(mainSocket, Is.Not.Null);
            Assert.That(altSocket, Is.Not.Null);

            var mainInstances = new HashSet<int>();
            var altFrames = 0;
            var captured = false;
            for (var frame = 1; frame < timeline.Frames.Count; frame++)
            {
                stage.Advance(frame);
                foreach (var main in FindPreviewEffects("Lux_DarkStar_W_WeaponActivation"))
                {
                    Assert.That(Vector3.Distance(main.position, mainSocket.position), Is.LessThan(.02f), $"frame {frame}");
                    Assert.That(Quaternion.Angle(main.rotation, mainSocket.rotation), Is.LessThan(1f));
                    mainInstances.Add(main.GetInstanceID());
                }
                var alt = FindPreviewEffect("Lux_DarkStar_W_WeaponActivationAlt");
                if (alt == null) continue;
                Assert.That(Vector3.Distance(alt.position, altSocket.position), Is.LessThan(.02f), $"frame {frame}");
                Assert.That(Quaternion.Angle(alt.rotation, altSocket.rotation), Is.LessThan(1f));
                altFrames++;
                if (captured || altFrames < 4) continue;
                WriteViewport(stage, "lux-w-weapon-attachments");
                captured = true;
            }
            Assert.That(mainInstances, Has.Count.EqualTo(2));
            Assert.That(altFrames, Is.GreaterThan(1));
            Assert.That(FindPreviewEffect("Lux_DarkStar_W_WeaponActivation"), Is.Null);
            Assert.That(FindPreviewEffect("Lux_DarkStar_W_WeaponActivationAlt"), Is.Null);
        }

        [Test]
        public void AnnieE_PreviewPlacesAndRetiresBothShieldInstances()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("annie-e-tibbers", stage);
            var shieldPrefab = Resources.Load<GameObject>("moba/AnnieShield");
            Assert.That(shieldPrefab, Is.Not.Null);
            var shieldName = shieldPrefab.name;
            var start = FindFrame(timeline, sample => sample.Cues.Any(entry =>
                entry.VfxId == 90033004 && entry.Stage == (int)PresentationCueStage.Started));
            Assert.That(start, Is.Positive);
            stage.Load(timeline);
            stage.Advance(start - 1);
            Assert.That(FindPreviewEffects(shieldName), Is.Empty);
            stage.Advance(start + 5);
            var tibbers = FindPreviewEffect("Void_Annie_Tibbers_Model");
            Assert.That(tibbers, Is.Not.Null);
            var shields = FindPreviewEffects(shieldName).OrderBy(shield =>
                (shield.position - tibbers.position).sqrMagnitude).ToArray();
            Assert.That(shields, Has.Length.EqualTo(2), $"{shieldName}; active effects: {stage.ActiveEffects}; missing: {stage.MissingResources}");
            Assert.That(Vector3.Distance(shields[0].position, tibbers.position), Is.LessThan(1f));
            Assert.That(Vector3.Distance(shields[1].position, new Vector3(7f, 0f, -4f)), Is.LessThan(1f));
            Assert.That(shields.All(shield => shield.gameObject.activeInHierarchy), Is.True);
            WriteViewport(stage, "annie-e-tibbers-shields");

            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffects(shieldName), Is.Empty);
            stage.Advance(start + 5);
            Assert.That(FindPreviewEffects(shieldName).Count(), Is.EqualTo(2));
        }

        private static Transform FindPreviewEffect(string name) => FindPreviewEffects(name).SingleOrDefault();

        private static IEnumerable<Transform> FindPreviewEffects(string name) => Resources.FindObjectsOfTypeAll<Transform>()
            .Where(candidate => EditorSceneManager.IsPreviewSceneObject(candidate) &&
                (candidate.name == name || candidate.name == name + "(Clone)"));

        [Test]
        public void RecordsAndReplaysProjectileAndAreaWithoutPlayMode()
        {
            Assert.That(Application.isPlaying, Is.False);
            var scenes = EditorSceneManager.GetSceneManagerSetup();
            var previewScenes = EditorSceneManager.previewSceneCount;
            using (var stage = new BattlePreviewStage())
            {
                var projectile = Capture("lux-q", stage, out var projectileRejections);
                var area = Capture("veigar-e", stage, out var areaRejections);
                var spawnFrame = FindFrame(projectile, frame => frame.Projectiles.Any(
                    entry => entry.Kind == (int)ProjectileEventKind.Spawn));
                var hitFrame = FindFrame(projectile, frame => frame.Projectiles.Any(
                    entry => entry.Kind == (int)ProjectileEventKind.Hit));
                Assert.That(spawnFrame, Is.GreaterThan(0), string.Join("\n", projectileRejections));
                Assert.That(hitFrame, Is.GreaterThan(spawnFrame));
                Assert.That(projectile.Frames.Any(frame => frame.Actors.Any(actor => actor.Action.SkillId > 0)), Is.True);
                stage.Load(projectile);
                stage.Advance(Math.Min(hitFrame - 1, spawnFrame + 3));
                Assert.That(stage.ActiveEffects, Is.GreaterThan(0));
                WriteViewport(stage, "01-lux-q-flight");
                stage.Advance(hitFrame + 2);
                Assert.That(stage.ActiveEffects, Is.GreaterThan(0));
                WriteViewport(stage, "02-lux-q-hit");
                stage.Advance(0);
                Assert.That(stage.ActiveEffects, Is.Zero);
                stage.Advance(hitFrame + 2);
                Assert.That(stage.ActiveEffects, Is.GreaterThan(0));

                stage.Load(area);
                Assert.That(stage.ActiveEffects, Is.Zero);
                var areaStart = FindFrame(area, frame => frame.Cues.Any(entry =>
                    entry.Stage == (int)PresentationCueStage.Started && entry.VfxId > 0));
                Assert.That(areaStart, Is.GreaterThan(0), string.Join("\n", areaRejections));
                stage.Advance(areaStart + area.TickRate);
                Assert.That(stage.ActiveEffects, Is.GreaterThan(0));
                WriteViewport(stage, "03-veigar-e-area");
                stage.Advance(area.Frames.Count - 1);
                Assert.That(stage.ActiveEffects, Is.Zero);
                WriteViewport(stage, "04-veigar-e-cleanup");
                Assert.That(stage.MissingResources, Is.Zero);
                Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(previewScenes + 1));
            }
            Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(previewScenes));
            Assert.That(EditorSceneManager.GetSceneManagerSetup().Select(scene => (scene.path, scene.isLoaded, scene.isActive)),
                Is.EqualTo(scenes.Select(scene => (scene.path, scene.isLoaded, scene.isActive))));
        }

        [Test]
        public void ProjectilePhaseAnimationSurvivesSeekAndCleansUpOnSwitch()
        {
            const int barrelTemplate = 32050201;
            using var stage = new BattlePreviewStage();
            var timeline = Capture("gragas-q", stage);
            var existingAnimators = Resources.FindObjectsOfTypeAll<Animator>().ToHashSet();
            Animator barrel = null;
            var deployedFrame = -1;
            foreach (var phase in new[] { "flight", "deployed", "detonating" })
            {
                var frame = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                    entry.Kind == (int)ProjectileEventKind.Phase && entry.TemplateId == barrelTemplate &&
                    entry.StatePath == "/" + phase && entry.LocalSeconds >= 0.1f));
                Assert.That(frame, Is.GreaterThan(0), phase);
                if (phase == "flight") stage.Load(timeline);
                stage.Advance(frame);
                var state = Animator.StringToHash("Base Layer." + phase);
                var animator = Resources.FindObjectsOfTypeAll<Animator>().Single(candidate =>
                    !existingAnimators.Contains(candidate) && EditorSceneManager.IsPreviewSceneObject(candidate) &&
                    candidate.runtimeAnimatorController != null && candidate.HasState(0, state));
                Assert.That(animator.GetCurrentAnimatorStateInfo(0).fullPathHash, Is.EqualTo(state), phase);
                Assert.That(animator.GetCurrentAnimatorStateInfo(0).normalizedTime, Is.GreaterThan(0f), phase);
                if (barrel != null) Assert.That(animator, Is.SameAs(barrel), phase);
                barrel = animator;
                if (phase == "deployed") deployedFrame = frame;
                WriteViewport(stage, "gragas-q-" + phase);
            }
            stage.Advance(deployedFrame);
            Assert.That(barrel == null, Is.True, "回退应清理旧的表现实例。");
            var deployedHash = Animator.StringToHash("Base Layer.deployed");
            barrel = Resources.FindObjectsOfTypeAll<Animator>().Single(candidate =>
                !existingAnimators.Contains(candidate) && EditorSceneManager.IsPreviewSceneObject(candidate) &&
                candidate.runtimeAnimatorController != null && candidate.HasState(0, deployedHash));
            Assert.That(barrel.GetCurrentAnimatorStateInfo(0).fullPathHash, Is.EqualTo(deployedHash));
            Assert.That(stage.MissingResources, Is.Zero);
            stage.Load(Capture("veigar-e", stage));
            Assert.That(barrel == null, Is.True, "切换用例应清理上一个投射物实例。");
            Assert.That(stage.ActiveEffects, Is.Zero);
        }

        /// <summary>
        /// 验证施法者阵亡会清理飞行或已部署的酒桶，不播放引爆，回拖可恢复对应阶段。
        /// </summary>
        [TestCase("gragas-q-owner-death-flight", "/flight")]
        [TestCase("gragas-q-owner-death-deployed", "/deployed")]
        public void GragasQ_PreviewOwnerDeathRetiresBarrelWithoutExplosion(string caseId, string phase)
        {
            const int barrelTemplate = 32050201;
            const string barrelName = "Q_Barrel";
            using var stage = new BattlePreviewStage();
            var timeline = Capture(caseId, stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var death = FindFrame(timeline, sample => sample.Actors.Any(actor =>
                actor.Projection.Code == 3005 && actor.Projection.Hp <= 0f));
            Assert.That(death, Is.Positive);
            var barrelEvents = timeline.Frames.SelectMany((sample, frame) => sample.Projectiles
                .Where(entry => entry.TemplateId == barrelTemplate)
                .Select(entry => (Frame: frame, Entry: entry))).ToArray();
            var spawn = barrelEvents.Single(item => item.Entry.Kind == (int)ProjectileEventKind.Spawn);
            var exit = barrelEvents.Single(item => item.Entry.Kind == (int)ProjectileEventKind.Exit);
            Assert.That(spawn.Frame, Is.LessThan(death));
            Assert.That(exit.Frame, Is.InRange(death - 1, death + 2));
            Assert.That(exit.Entry.ProjectileId, Is.EqualTo(spawn.Entry.ProjectileId));
            var lastPhase = barrelEvents.Last(item => item.Frame < death && item.Entry.Kind == (int)ProjectileEventKind.Phase);
            Assert.That(lastPhase.Entry.StatePath, Is.EqualTo(phase));
            Assert.That(barrelEvents.Any(item => item.Entry.StatePath == "/detonating"), Is.False);
            Assert.That(timeline.Frames.SelectMany(sample => sample.Cues)
                .Any(cue => cue.VfxId is 90035007 or 90035008), Is.False);

            stage.Load(timeline);
            stage.Advance(lastPhase.Frame);
            var barrel = FindPreviewEffect(barrelName);
            Assert.That(barrel, Is.Not.Null);
            stage.Advance(exit.Frame);
            Assert.That(FindPreviewEffect(barrelName), Is.Null);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(barrelName), Is.Null);
            stage.Advance(lastPhase.Frame);
            Assert.That(FindPreviewEffect(barrelName), Is.Not.Null);
            stage.Advance(exit.Frame);
            Assert.That(FindPreviewEffect(barrelName), Is.Null);
            Assert.That(stage.MissingResources, Is.Zero);
        }

        [Test]
        public void JinxQ_PreviewSamplesBothSwitchClipsWithoutAttacking()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("jinx-q-toggle-only", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var clips = new[] { "Jinx_Model_Idle_Minigun", "Jinx_Model_SpellQ_MinigunToRocket",
                "Jinx_Model_Idle_Rocket", "Jinx_Model_SpellQ_RocketToMinigun", "Jinx_Model_Idle_Minigun" };
            var next = 0;
            stage.Load(timeline);
            for (var frame = 0; frame < timeline.Frames.Count; frame++)
            {
                Assert.That(timeline.Frames[frame].Projectiles, Is.Empty);
                stage.Advance(frame);
                var animator = FindPreviewEffect("Jinx_Arcanist_Model")?.GetComponentInChildren<Animator>();
                if (next == clips.Length || !PlaysJinxClip(animator, clips[next])) continue;
                if (next % 2 == 1 && animator.GetCurrentAnimatorStateInfo(0).normalizedTime < .35f) continue;
                WriteViewport(stage, $"jinx-q-stage-{next}");
                next++;
            }
            Assert.That(next, Is.EqualTo(clips.Length));
            Assert.That(stage.MissingResources, Is.Zero);
        }

        [Test]
        public void JinxQ_PreviewPlaysStackedMinigunAndTwoRocketLaunches()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("jinx-q-attack-sequence-baseline", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var launches = timeline.Frames.SelectMany((sample, frame) => sample.Projectiles
                .Where(entry => entry.Kind == (int)ProjectileEventKind.Spawn &&
                    (entry.TemplateId == 32020201 || entry.TemplateId == 32020202))
                .Select(entry => (Frame: frame, entry.TemplateId))).ToArray();
            Assert.That(launches.Select(launch => launch.TemplateId),
                Is.EqualTo(new[] { 32020201, 32020201, 32020201, 32020202, 32020202 }));
            Assert.That(launches[2].Frame - launches[1].Frame, Is.LessThan(24));
            Assert.That(launches[4].Frame - launches[3].Frame, Is.LessThan(24));
            stage.Load(timeline);
            foreach (var launch in launches)
            {
                stage.Advance(launch.Frame);
                var effect = launch.TemplateId == 32020201 ? "AA_Minigun_Projectile" : "AA_Rocket_Projectile";
                Assert.That(FindPreviewEffect(effect), Is.Not.Null, effect);
            }
            stage.Advance(launches[0].Frame);
            Assert.That(FindPreviewEffect("AA_Minigun_Projectile"), Is.Not.Null);
            Assert.That(stage.MissingResources, Is.Zero);
        }

        /// <summary>
        /// 验证旧参与记录不产生计时 Cue，前后等长走位保持相同速度，且回拖可重现。
        /// </summary>
        [Test]
        public void JinxPassive_PreviewExpiredParticipationKeepsNormalMovement()
        {
            const string model = "Jinx_Arcanist_Model";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("jinx-passive-participation-expiry", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var hit = FindFrame(timeline, sample => TargetHp(sample) < 80f);
            var death = FindFrame(timeline, sample => TargetHp(sample) <= 0f);
            Assert.That(hit, Is.Positive);
            Assert.That(death - hit, Is.GreaterThan(3 * timeline.TickRate));
            Assert.That(timeline.Frames.SelectMany(sample => sample.Cues)
                .Any(cue => cue.InstanceKey?.Contains(":30020020:") == true), Is.False);

            var before = Mathf.RoundToInt(2.3f * timeline.TickRate);
            var after = Mathf.RoundToInt(5.7f * timeline.TickRate);
            var length = Mathf.RoundToInt(.25f * timeline.TickRate);
            Assert.That(before + length, Is.LessThan(death));
            Assert.That(after, Is.GreaterThan(death));
            stage.Load(timeline);
            var beforeDistance = SampleX(before, before + length);
            var afterDistance = -SampleX(after, after + length);
            Assert.That(beforeDistance, Is.Positive);
            Assert.That(afterDistance, Is.EqualTo(beforeDistance).Within(.001f));
            Assert.That(SampleX(before, before + length), Is.EqualTo(beforeDistance).Within(.001f));
            Assert.That(stage.MissingResources, Is.Zero);

            float TargetHp(BattlePresentationFrame sample) => sample.Actors.Single(actor => actor.Projection.Code == 3007).Projection.Hp;
            float SampleX(int start, int end)
            {
                stage.Advance(start);
                var actor = FindPreviewEffect(model);
                Assert.That(actor, Is.Not.Null, model);
                var startX = actor.position.x;
                stage.Advance(end);
                return actor.position.x - startX;
            }
        }

        /// <summary>
        /// 验证被动刷新仍使用同一个计时 Cue，且回拖可重现首次截止时间之后的加速移动。
        /// </summary>
        [Test]
        public void JinxPassive_PreviewReplaysRefreshedTakedownMovement()
        {
            const int templateId = 90000001;
            const string model = "Jinx_Arcanist_Model";
            using var stage = new BattlePreviewStage();
            var timeline = Capture("jinx-passive-takedown-refresh", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var events = timeline.Frames.SelectMany((sample, frame) => sample.Cues
                .Where(cue => cue.TemplateId == templateId &&
                    cue.InstanceKey?.StartsWith("buff:", StringComparison.Ordinal) == true &&
                    cue.InstanceKey.Contains(":30020020:"))
                .Select(cue => (Frame: frame, Cue: cue))).ToArray();
            Assert.That(events.Select(item => item.Cue.Stage), Is.EqualTo(new[]
            {
                (int)PresentationCueStage.Started, (int)PresentationCueStage.Refreshed, (int)PresentationCueStage.Expired
            }));
            Assert.That(events.Select(item => item.Cue.InstanceKey).Distinct().Count(), Is.EqualTo(1));
            Assert.That(events.Take(2).Select(item => item.Cue.StackCount), Is.EqualTo(new[] { 1, 1 }));
            Assert.That(events[1].Cue.RemainingSeconds, Is.EqualTo(6f).Within(1f / timeline.TickRate));
            Assert.That(events[2].Frame - events[1].Frame, Is.EqualTo(6 * timeline.TickRate).Within(1));

            var boostedStart = Mathf.RoundToInt(8.1f * timeline.TickRate);
            var normalStart = Mathf.RoundToInt(11.1f * timeline.TickRate);
            var sampleLength = Mathf.RoundToInt(.25f * timeline.TickRate);
            Assert.That(boostedStart, Is.GreaterThan(events[0].Frame + 6 * timeline.TickRate));
            Assert.That(boostedStart + sampleLength, Is.LessThan(events[2].Frame));
            Assert.That(normalStart, Is.GreaterThan(events[2].Frame));
            stage.Load(timeline);
            var boostedStartX = SampleX(boostedStart);
            var boostedEndX = SampleX(boostedStart + sampleLength);
            var normalDistance = SampleX(normalStart) - SampleX(normalStart + sampleLength);
            Assert.That(normalDistance, Is.GreaterThan(0f));
            Assert.That(boostedEndX - boostedStartX, Is.GreaterThan(normalDistance));
            Assert.That(SampleX(boostedStart), Is.EqualTo(boostedStartX).Within(.001f));
            Assert.That(SampleX(boostedStart + sampleLength), Is.EqualTo(boostedEndX).Within(.001f));
            Assert.That(stage.MissingResources, Is.Zero);

            float SampleX(int frame)
            {
                stage.Advance(frame);
                var actor = FindPreviewEffect(model);
                Assert.That(actor, Is.Not.Null, model);
                return actor.position.x;
            }
        }

        [TestCase(32020201, "Minigun", "")]
        [TestCase(32020202, "Rocket", "Jinx_Arcanist_AA_Rocket_Hit")]
        public void JinxBasicAttack_PreviewCarriesEachWeaponEffectToItsRangeEdgeHit(int projectileId, string weapon,
            string impactName)
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("jinx-q-range-edge", stage, out var rejections);
            Assert.That(rejections, Is.Empty);
            var launch = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.TemplateId == projectileId && entry.Kind == (int)ProjectileEventKind.Spawn));
            Assert.That(launch, Is.Positive);
            var spawn = timeline.Frames[launch].Projectiles.Single(entry =>
                entry.TemplateId == projectileId && entry.Kind == (int)ProjectileEventKind.Spawn);
            var hit = FindFrame(timeline, sample => sample.Projectiles.Any(entry =>
                entry.ProjectileId == spawn.ProjectileId && entry.Kind == (int)ProjectileEventKind.Hit), launch + 1);
            Assert.That(hit, Is.GreaterThan(launch + 2));
            var impact = timeline.Frames[hit].Projectiles.Single(entry =>
                entry.ProjectileId == spawn.ProjectileId && entry.Kind == (int)ProjectileEventKind.Hit);
            var endpoint = new Vector3(impact.X, impact.Y, impact.Z);
            var flightName = $"AA_{weapon}_Projectile";
            var attackClip = $"Jinx_Model_AA_{weapon}";
            stage.Load(timeline);
            stage.Advance(launch);
            var animator = FindPreviewEffect("Jinx_Arcanist_Model").GetComponentInChildren<Animator>();
            Assert.That(PlaysJinxClip(animator, attackClip), Is.True, attackClip);
            var flight = FindPreviewEffect(flightName);
            Assert.That(flight, Is.Not.Null, flightName);
            var start = flight.position;
            Assert.That(Vector3.Distance(start, endpoint), Is.GreaterThanOrEqualTo(4f), "The flight must exercise a distant target.");
            var midpoint = launch + (hit - launch) / 2;
            for (var frame = launch + 1; frame < hit; frame++)
            {
                stage.Advance(frame);
                Assert.That(FindPreviewEffect(flightName), Is.SameAs(flight), $"Frame {frame}");
                if (impactName.Length > 0) Assert.That(FindPreviewEffect(impactName), Is.Null);
                if (frame != midpoint) continue;
                Assert.That(Vector3.Distance(start, flight.position), Is.GreaterThan(1f));
                WriteViewport(stage, $"jinx-aa-{weapon}-flight", flight);
            }

            stage.Advance(hit);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            if (impactName.Length > 0)
            {
                var hitEffect = FindPreviewEffect(impactName);
                Assert.That(hitEffect, Is.Not.Null);
                Assert.That(Vector3.Distance(hitEffect.position, endpoint), Is.LessThan(.02f));
                stage.Advance(hit + 2);
                WriteViewport(stage, $"jinx-aa-{weapon}-hit", hitEffect);
            }
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(FindPreviewEffect(flightName), Is.Null);
            if (impactName.Length > 0) Assert.That(FindPreviewEffect(impactName), Is.Null);
            Assert.That(stage.MissingResources, Is.Zero);
            stage.Advance(midpoint);
            Assert.That(FindPreviewEffect(flightName), Is.Not.Null);
            if (impactName.Length > 0) Assert.That(FindPreviewEffect(impactName), Is.Null);
        }

        private static bool PlaysJinxClip(Animator animator, string clip) => animator != null && animator.isInitialized &&
            animator.GetCurrentAnimatorClipInfo(0).Any(info => info.clip.name == clip);

        [Test]
        public void HudOnlyCueDoesNotMaskMissingWorldEffect()
        {
            using var stage = new BattlePreviewStage();
            var timeline = Capture("jinx-q-toggle-only", stage);
            var frame = FindFrame(timeline, sample => sample.Cues.Any(cue =>
                cue.TemplateId == 90000001 && cue.Stage == (int)PresentationCueStage.Started));
            Assert.That(frame, Is.GreaterThanOrEqualTo(0), "用例必须生成 HUD 专用 cue。");
            stage.Load(timeline);
            stage.Advance(timeline.Frames.Count - 1);
            Assert.That(stage.ActiveEffects, Is.Zero);
            Assert.That(stage.MissingResources, Is.Zero);

            var sample = timeline.Frames[frame];
            var index = Array.FindIndex(sample.Cues, cue =>
                cue.TemplateId == 90000001 && cue.Stage == (int)PresentationCueStage.Started);
            sample.Cues[index].VfxId = int.MaxValue;
            stage.Load(timeline);
            stage.Advance(frame);
            Assert.That(stage.MissingResources, Is.EqualTo(1), "显式绑定的世界特效仍需报告资源缺失。");
        }

        [Test]
        public void TimelineCacheReusesUnchangedFilesAndInvalidatesCaseOrSceneChanges()
        {
            var directory = Path.Combine(Path.GetTempPath(), "abilitykit-skill-preview-" + Guid.NewGuid().ToString("N"));
            var casePath = Path.Combine(directory, "cached.battlescenario");
            var scenePath = Path.Combine(directory, "setup.battlescene");
            Directory.CreateDirectory(directory);
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                var presetPath = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), "lux-q");
                var document = BattleScenarioCodec.Load(presetPath);
                var scene = new BattleSceneDocument { SceneId = "setup", DisplayName = "A" };
                scene.Sections.Setup.AddRange(document.Sections.Setup);
                document.Sections.Setup.Clear();
                document.ScenarioRef = "setup";
                document.DisplayName = "A";
                BattleScenarioCodec.Save(casePath, document);
                BattleScenarioCodec.SaveScene(scenePath, scene);

                var initial = window.GetPreview(casePath);
                Assert.That(window.GetPreview(casePath), Is.SameAs(initial));
                var sceneWriteTime = File.GetLastWriteTimeUtc(scenePath);
                scene.DisplayName = "B";
                BattleScenarioCodec.SaveScene(scenePath, scene);
                File.SetLastWriteTimeUtc(scenePath, sceneWriteTime);
                var changedScene = window.GetPreview(casePath);
                Assert.That(changedScene, Is.Not.SameAs(initial));
                Assert.That(window.GetPreview(casePath), Is.SameAs(changedScene));

                var caseWriteTime = File.GetLastWriteTimeUtc(casePath);
                document.DisplayName = "B";
                BattleScenarioCodec.Save(casePath, document);
                File.SetLastWriteTimeUtc(casePath, caseWriteTime);
                var changedCase = window.GetPreview(casePath);
                Assert.That(changedCase, Is.Not.SameAs(changedScene));
                Assert.That(window.GetPreview(casePath), Is.SameAs(changedCase));
                File.Delete(scenePath);
                Assert.Throws<FileNotFoundException>(() => window.GetPreview(casePath));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
                File.Delete(casePath);
                File.Delete(scenePath);
                Directory.Delete(directory);
            }
        }

        private static PreviewTimeline<BattlePresentationFrame> Capture(string caseId, BattlePreviewStage stage) =>
            Capture(caseId, stage, out _);

        private static PreviewTimeline<BattlePresentationFrame> Capture(string caseId, BattlePreviewStage stage,
            out IReadOnlyList<string> inputRejections)
        {
            var path = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), caseId);
            var preview = MobaBattleScenarioCapture.Capture(BattleScenarioCompiler.CompileFile(path), stage.Configs);
            inputRejections = preview.InputRejections;
            stage.Warm(preview.Timeline);
            return preview.Timeline;
        }

        [TestCase("lux-q", "Q", "DamageApply", 30070201, 30070201)]
        [TestCase("veigar-e", "E", "AreaSpawn", 30040401, 42040401)]
        public void DslPresetMatchesExistingCaseAndPlaysInViewport(string caseId, string slot, string outcome, int castId, int outcomeId)
        {
            var output = Environment.GetEnvironmentVariable("ABILITYKIT_DSL_PRESET_OUTPUT");
            var keep = !string.IsNullOrEmpty(output);
            var directory = Path.Combine(keep ? output : Path.GetTempPath(), $"{caseId}-dsl-{Guid.NewGuid():N}");
            var sourceDirectory = Path.Combine(directory, "scenes");
            Directory.CreateDirectory(sourceDirectory);
            var scenePath = Path.Combine(sourceDirectory, "duel.battlescene");
            var presetPath = Path.Combine(directory, caseId + ".battlescenario");
            var editor = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            try
            {
                var originalPath = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), caseId);
                var original = BattleScenarioCodec.Load(originalPath);
                var scene = new BattleSceneDocument { SceneId = "duel" };
                scene.Sections.Setup.AddRange(original.Sections.Setup);
                BattleScenarioCodec.SaveScene(scenePath, scene);
                var text = $@"case {caseId}
execution settle=4500
seed 12345
cast caster {slot} at=600ms pos=7,0,1 dir=0,0,1
expect trace SkillCast config={castId}
expect trace {outcome} config={outcomeId}";
                var draft = editor.CompileDslDraft(text, scenePath);
                BattleScenarioWindow.SaveDslPreset(draft.Document, draft.ScenePath, presetPath);

                Assert.That(BattleScenarioCodec.Load(presetPath).ScenarioRef, Is.EqualTo(Path.Combine("scenes", "duel.battlescene")));
                var scenario = BattleScenarioCompiler.CompileFile(presetPath);
                Assert.That(AbilityKit.Scenario.ScenarioCodec.Serialize(scenario), Is.EqualTo(
                    AbilityKit.Scenario.ScenarioCodec.Serialize(BattleScenarioCompiler.CompileFile(originalPath))));

                using var stage = new BattlePreviewStage();
                var preview = MobaBattleScenarioCapture.Capture(scenario, stage.Configs);
                Assert.That(preview.InputRejections, Is.Empty);
                stage.Warm(preview.Timeline);
                stage.Load(preview.Timeline);
                int frame;
                if (outcome == "DamageApply")
                    frame = FindFrame(preview.Timeline, sample => sample.Projectiles.Any(entry => entry.Kind == (int)ProjectileEventKind.Hit));
                else
                    frame = FindFrame(preview.Timeline, sample => sample.Cues.Any(entry => entry.VfxId > 0 && entry.Stage == (int)PresentationCueStage.Started));
                Assert.That(frame, Is.GreaterThan(0));
                stage.Advance(frame + 2);
                Assert.That(stage.ActiveEffects, Is.GreaterThan(0));
                WriteViewport(stage, "dsl-" + caseId);
                stage.Advance(0);
                Assert.That(stage.ActiveEffects, Is.Zero);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(editor);
                if (!keep)
                {
                    File.Delete(presetPath);
                    File.Delete(scenePath);
                    Directory.Delete(sourceDirectory);
                    Directory.Delete(directory);
                }
            }
        }

        [TestCase(false, "lux-q-accept-hit")]
        [TestCase(true, "lux-q-accept-miss")]
        public void AcceptanceTemplateSavesAndPreviewsLuxQ(bool expectMiss, string caseId)
        {
            var output = Environment.GetEnvironmentVariable("ABILITYKIT_ACCEPTANCE_TEMPLATE_OUTPUT");
            var directory = Path.Combine(string.IsNullOrEmpty(output) ? Path.GetTempPath() : output,
                $"{caseId}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, caseId + ".battlescenario");
            var editor = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            try
            {
                var template = BattleScenarioEditorIntegration.AcceptanceTemplates.Single(entry =>
                    entry.Title == (expectMiss ? "拉克丝 Q：未命中" : "拉克丝 Q：命中"));
                editor.CreateAcceptanceDraft(template);
                Assert.That(editor.TrySaveCaseToPath(path), Is.True);
                var document = BattleScenarioCodec.Load(path);
                Assert.That(document.CaseId, Is.EqualTo(caseId));
                Assert.That(document.DisplayName, Is.EqualTo(template.Title));
                Assert.That(Path.IsPathRooted(document.ScenarioRef), Is.False);
                Assert.That(BattleScenarioCodec.ResolveScenePath(path, document.ScenarioRef), Is.EqualTo(template.ResolveScenePath()));
                Assert.That(document.Sections.Setup, Is.Empty);

                using var stage = new BattlePreviewStage();
                var preview = MobaBattleScenarioCapture.Capture(BattleScenarioCompiler.CompileFile(path), stage.Configs);
                Assert.That(preview.InputRejections, Is.Empty);
                var spawn = FindFrame(preview.Timeline, frame => frame.Projectiles.Any(entry => entry.Kind == (int)ProjectileEventKind.Spawn));
                var hit = FindFrame(preview.Timeline, frame => frame.Projectiles.Any(entry => entry.Kind == (int)ProjectileEventKind.Hit));
                Assert.That(spawn, Is.GreaterThanOrEqualTo(0));
                if (expectMiss) Assert.That(hit, Is.EqualTo(-1));
                else Assert.That(hit, Is.GreaterThan(spawn));
                stage.Warm(preview.Timeline);
                stage.Load(preview.Timeline);
                stage.Advance(Math.Min((expectMiss ? spawn : hit) + 2, preview.Timeline.Frames.Count - 1));
                Assert.That(stage.ActiveEffects, Is.GreaterThan(0));
                WriteViewport(stage, caseId);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(editor);
                if (string.IsNullOrEmpty(output))
                {
                    File.Delete(path);
                    Directory.Delete(directory);
                }
            }
        }

        private static int FindFrame(PreviewTimeline<BattlePresentationFrame> timeline, Predicate<BattlePresentationFrame> matches,
            int start = 0)
        {
            for (var index = start; index < timeline.Frames.Count; index++)
                if (matches(timeline.Frames[index])) return index;
            return -1;
        }

        private static bool CanCaptureViewport(out string directory)
        {
            directory = Environment.GetEnvironmentVariable("ABILITYKIT_SKILL_PREVIEW_SCREENSHOTS");
            return !string.IsNullOrWhiteSpace(directory) && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
        }

        private static int WriteViewport(BattlePreviewStage stage, string name, Transform effect = null,
            bool allowInvisibleEffect = false)
        {
            if (!CanCaptureViewport(out var directory)) return 0;
            var viewport = new Rect(0, 0, 960, 600);
            var image = stage.RenderStill(viewport);
            try
            {
                var pixels = image.GetPixels32();
                var reference = pixels[0];
                var changed = effect == null ? 0 : CountViewportEffectPixels(stage, viewport, pixels, effect);
                if (effect != null && changed <= 20)
                {
                    if (allowInvisibleEffect) return changed;
                    Assert.That(changed, Is.GreaterThan(20), effect.name);
                }
                Assert.That(pixels.Any(pixel => !pixel.Equals(reference)), Is.True, "预览相机没有绘制场景内容。");
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory, name + ".png"), image.EncodeToPNG());
                return changed;
            }
            finally { UnityEngine.Object.DestroyImmediate(image); }
        }

        private static int CountViewportEffectPixels(BattlePreviewStage stage, Rect viewport, Color32[] pixels,
            Transform effect)
        {
            var renderers = effect.GetComponentsInChildren<Renderer>().Where(renderer => renderer.enabled).ToArray();
            Texture2D withoutEffect = null;
            try
            {
                foreach (var renderer in renderers) renderer.enabled = false;
                withoutEffect = stage.RenderStill(viewport);
                var baseline = withoutEffect.GetPixels32();
                return pixels.Where((pixel, index) =>
                    Math.Abs(pixel.r - baseline[index].r) + Math.Abs(pixel.g - baseline[index].g) +
                    Math.Abs(pixel.b - baseline[index].b) > 12).Count();
            }
            finally
            {
                foreach (var renderer in renderers) renderer.enabled = true;
                if (withoutEffect != null) UnityEngine.Object.DestroyImmediate(withoutEffect);
            }
        }
    }
}
