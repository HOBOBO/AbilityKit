using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AbilityKit.BattleScenario;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Game.Flow;
using AbilityKit.Protocol.Moba;
using AbilityKit.Scenario;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using SkillReplayCase = AbilityKit.BattleScenario.Editor.LocalStateSyncReplay.SkillReplayCase;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario.Tests
{
    public sealed class MobaBattleScenarioSyncBackendTests
    {
        [TestCase(nameof(SkillReplayCase.Confirmed))]
        [TestCase(nameof(SkillReplayCase.Rejected))]
        [TestCase(nameof(SkillReplayCase.HistoryGap))]
        [TestCase(nameof(SkillReplayCase.MissingProof))]
        [TestCase(nameof(SkillReplayCase.GenerationChanged))]
        [TestCase(nameof(SkillReplayCase.EconomyConfirmed))]
        [TestCase(nameof(SkillReplayCase.EconomyRejected))]
        public void StateSyncCapture_RejectsLegacyRecordingRecipes(string recipeName)
        {
            var recipe = (SkillReplayCase)Enum.Parse(typeof(SkillReplayCase), recipeName);
            Assert.Throws<ArgumentOutOfRangeException>(() => MobaStateSyncClientReplay.CaptureSkill(recipe));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FormalStateSyncSkillReplay_DoesNotPublishPartialCastCandidate(bool validProof)
        {
            var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, 7, 1);
            var worlds = new System.Collections.Generic.List<ProbeCastWorld>();
            using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
            {
                var world = new ProbeCastWorld(worlds.Count == 1 ? 15 : 0);
                worlds.Add(world);
                return world;
            });
            var initial = new LocalStateSyncCastStamp(in scope, 10, 1);
            var baseline = new LocalStateSyncCastAnchor<int, int>(in initial, 100, 100);
            Assert.That(session.Adopt(in baseline, new LocalStateSyncCastTerminalProof(in initial, 1)),
                Is.EqualTo(LocalStateSyncCastResult.Published));
            Assert.That(session.Advance(11, LocalCastPress(11, 2)), Is.True);
            Assert.That(session.Advance(12, null), Is.True);
            Assert.That(session.Advance(13, null), Is.True);
            Assert.That(session.Advance(14, LocalCastPress(14, 3)), Is.True);
            Assert.That(session.Advance(15, null), Is.True);
            var stamp = new LocalStateSyncCastStamp(in scope, 12, 2);
            var staleScope = new LocalStateSyncCastScope(1, 1, scope.Stream, scope.InputGeneration, 1, 7, 2);
            var staleProof = new LocalStateSyncCastStamp(in staleScope, 12, 2);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 90, 90);

            Assert.That(session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(validProof ? stamp : staleProof, 2)),
                Is.EqualTo(validProof ? LocalStateSyncCastResult.CandidateFailed : LocalStateSyncCastResult.AuthorityOnly));
            Assert.That(session.PendingCount, Is.EqualTo(validProof ? 1 : 2));
            Assert.That(session.Observation, Is.EqualTo(90));
            Assert.That(session.PublishedTick, Is.EqualTo(12));
            Assert.That(session.HasPrediction, Is.False);
            Assert.That(session.LastReplay, Is.Empty);
            Assert.That(worlds.Count, Is.EqualTo(validProof ? 2 : 1));
            Assert.That(worlds.All(world => world.Disposed), Is.True);
            if (validProof)
                Assert.That(worlds[1].PressedTick, Is.EqualTo(14), "Failure must occur after a candidate has side effects.");
            Assert.That(session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 2)), Is.EqualTo(LocalStateSyncCastResult.Ignored));
            Assert.That(session.Advance(16, LocalCastPress(16, 4)), Is.True);
            Assert.That(session.Observation, Is.EqualTo(90));
            Assert.That(session.PendingCount, Is.EqualTo(validProof ? 2 : 3));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FormalStateSyncSkillReplay_UsesBattleCandidateForBothTerminalOutcomes(bool confirmed)
        {
            var capture = BattleScenarioEditorIntegration.CaptureStateSyncSkillReplay;
            Assert.That(capture, Is.Not.Null);
            var recipe = confirmed ? SkillReplayCase.BattleCastConfirmed : SkillReplayCase.BattleCastRejected;
            var json = capture(recipe).Serialize();
            var replay = LocalStateSyncReplay.Parse(json);
            Assert.That(capture(recipe).Serialize(), Is.EqualTo(json));
            var skill = replay.SkillDelivery;
            Assert.That(skill.FormalBattleCandidate, Is.True);
            Assert.That(skill.TerminalThroughSequence, Is.EqualTo(1));
            Assert.That(skill.ReplayedSequence, Is.EqualTo(2));
            Assert.That(skill.OldInputRejectCode, Is.Null);
            var frames = replay.BuildTimeline().Frames;
            var compare = frames.Single(frame => frame.Phase == LocalStateSyncReplay.FramePhase.Compare);
            var anchor = compare.SkillReference.Skill;
            Assert.That(anchor.Authority.Matches(anchor.OldPrediction), Is.EqualTo(confirmed));
            Assert.That(anchor.OldPrediction.PrimaryCooldownEndMs, Is.Positive);
            Assert.That(anchor.Authority.PrimaryCooldownEndMs, Is.EqualTo(confirmed ? anchor.OldPrediction.PrimaryCooldownEndMs : 0));
            Assert.That(skill.Steps.Select(step => step.Tick), Is.EqualTo(Enumerable.Range(101, 6)));
            Assert.That(skill.Steps.All(step => step.State.PrimaryCooldownEndMs == anchor.Authority.PrimaryCooldownEndMs), Is.True);
            Assert.That(skill.Steps[0].State.SecondaryCooldownEndMs, Is.Zero);
            Assert.That(skill.Steps[1].State.SecondaryCooldownEndMs, Is.Positive);
            Assert.That(skill.Steps[1].State.ManaRaw, Is.LessThan(anchor.Authority.ManaRaw));
            var delivered = frames.Where(frame => frame.Point.DeliveryTick == 106).ToArray();
            Assert.That(delivered.Select(frame => frame.Phase), Is.EqualTo(new[]
                { LocalStateSyncReplay.FramePhase.Compare, LocalStateSyncReplay.FramePhase.Anchor }
                .Concat(Enumerable.Repeat(LocalStateSyncReplay.FramePhase.ReplayTick, 6))
                .Append(LocalStateSyncReplay.FramePhase.Checkpoint)));
            Assert.That(delivered.All(frame => frame.Point.AppliedTick == 100), Is.True);
            Assert.That(delivered.Last().Point.Skill.Published.Matches(skill.Steps.Last().State), Is.True);
            Assert.That(frames.Last().Point.DeliveryTick, Is.EqualTo(107));
            Assert.That(frames.Last().Point.Skill.Published.Matches(frames.Last().Point.Skill.Authority), Is.True);
        }

        /// <summary>
        /// 仅供自动化：使用简化配方验证 Runner 和施法事务恢复，不验证动画回退。
        /// </summary>
        [Test]
        public void FormalStateSyncSkillReplay_RestoresWindupWithoutReplayingTerminalPress()
        {
            var capture = BattleScenarioEditorIntegration.CaptureStateSyncSkillReplay;
            Assert.That(capture, Is.Not.Null);
            var json = capture(SkillReplayCase.BattleCastWindup).Serialize();
            Assert.That(capture(SkillReplayCase.BattleCastWindup).Serialize(), Is.EqualTo(json));
            var replay = LocalStateSyncReplay.Parse(json);
            var skill = replay.SkillDelivery;
            Assert.That(skill.FormalWindup, Is.True);
            Assert.That(skill.TerminalThroughSequence, Is.EqualTo(1));
            Assert.That(skill.PendingSequence, Is.Zero);
            Assert.That(skill.ReplayedSequence, Is.Null);
            var frames = replay.BuildTimeline().Frames;
            var comparison = frames.Single(frame => frame.Phase == LocalStateSyncReplay.FramePhase.Compare);
            var anchor = comparison.SkillReference.Skill;
            Assert.That(comparison.SkillReference.DeliveryTick, Is.EqualTo(3));
            Assert.That(anchor.Authority.CastElapsedMs, Is.Positive);
            Assert.That(anchor.Authority.CastElapsedMs, Is.LessThan(anchor.OldPrediction.CastElapsedMs.Value));
            Assert.That(anchor.Authority.PrimaryCooldownEndMs, Is.GreaterThan(anchor.OldPrediction.PrimaryCooldownEndMs));
            Assert.That(skill.Steps.Select(step => step.Tick), Is.EqualTo(Enumerable.Range(4, 6)));
            Assert.That(skill.Steps.Take(5).All(step => step.State.CastElapsedMs.HasValue), Is.True);
            Assert.That(skill.Steps.All(step => step.State.ManaRaw == anchor.Authority.ManaRaw &&
                step.State.PrimaryCooldownEndMs == anchor.Authority.PrimaryCooldownEndMs), Is.True);
            foreach (var step in skill.Steps)
                Assert.That(step.State.Matches(replay.Checkpoints.Single(point => point.DeliveryTick == step.Tick).Skill.Authority), Is.True);
            var delivered = frames.Where(frame => frame.Point.DeliveryTick == 9).ToArray();
            Assert.That(delivered.Select(frame => frame.Phase), Is.EqualTo(new[]
                { LocalStateSyncReplay.FramePhase.Compare, LocalStateSyncReplay.FramePhase.Anchor }
                .Concat(Enumerable.Repeat(LocalStateSyncReplay.FramePhase.ReplayTick, 6))
                .Append(LocalStateSyncReplay.FramePhase.Checkpoint)));
            Assert.That(delivered.All(frame => frame.Point.AppliedTick == 3), Is.True);
            Assert.That(delivered.Last().Point.Skill.Published.Matches(skill.Steps.Last().State), Is.True);
            Assert.That(frames.Last().Point.DeliveryTick, Is.EqualTo(10));
            Assert.That(frames.Last().Point.Skill.Published.CastElapsedMs, Is.Null);
            Assert.That(frames.Last().Point.Skill.Published.Matches(frames.Last().Point.Skill.Authority), Is.True);
        }

        [Test]
        public void FormalStateSyncBattleWorld_ReportsBuildPhases()
        {
            MobaStateSyncClientReplay.MeasureSettledBattleCastWorld();
            for (var sample = 1; sample <= 6; sample++)
            {
                var timing = MobaStateSyncClientReplay.MeasureSettledBattleCastWorld();
                Assert.That(timing.ConfigLoadMs, Is.GreaterThan(0d));
                TestContext.WriteLine(FormattableString.Invariant($"sample {sample}: service and blueprint setup={timing.ServiceSetupMs:F3} ms, world construction={timing.WorldConstructionMs:F3} ms, initialize={timing.InitializeMs:F3} ms, nested config load={timing.ConfigLoadMs:F3} ms"));
            }
        }

        [Test]
        public void FormalStateSyncLuxQ_RendersOfficialWindupAndClearsItAtPublication()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("3D 预览验收需要 Unity 图形设备。");

            var recorded = MobaStateSyncClientReplay.CaptureSkill(SkillReplayCase.BattleCastMoveRejectBeforeRelease);
            var replay = LocalStateSyncReplay.Parse(recorded.Serialize());
            var skill = replay.SkillDelivery;
            Assert.That(skill.PreviewCastSkillId, Is.EqualTo(30070201));
            var frames = replay.BuildTimeline(inspectSteps: false).Frames
                .Where(frame => frame.Point.DeliveryTick == skill.DeliveryTick).ToArray();
            Assert.That(frames.Length, Is.EqualTo(2));
            Assert.That(frames[0].PredictionCastElapsedMs, Is.InRange(0, 249));
            Assert.That(frames[1].PredictionCastElapsedMs, Is.Null);
            Assert.That(replay.BuildTimeline(inspectSteps: true).Frames
                .Where(frame => frame.Phase == LocalStateSyncReplay.FramePhase.ReplayTick)
                .All(frame => frame.PredictionCastElapsedMs == null), Is.True);

            using var preview = AbilityKit.Game.Flow.BattleActorReplayPreview.Create(replay.ActorModelId.Value);
            Assert.That(preview, Is.Not.Null);
            var recordedPose = frames[0].PredictionPose;
            var pose = new Pose(new Vector3(recordedPose.X, recordedPose.Y, recordedPose.Z),
                new Quaternion(recordedPose.Qx, recordedPose.Qy, recordedPose.Qz, recordedPose.Qw));
            var bounds = new Bounds(pose.position, Vector3.one);
            var rect = new Rect(0, 0, 640, 360);
            Texture2D windup = null;
            Texture2D settled = null;
            try
            {
                Assert.That(preview.SetPredictedCast(skill.PreviewCastSkillId.Value, frames[0].PredictionCastElapsedMs), Is.True,
                    "正式模型应当能定位并采样 Q 动画状态。");
                windup = preview.RenderStatic(rect, bounds, null, pose);
                Assert.That(preview.SetPredictedCast(skill.PreviewCastSkillId.Value, frames[1].PredictionCastElapsedMs), Is.True,
                    "撤销后应切回正式中立动作。");
                settled = preview.RenderStatic(rect, bounds, null, pose);
                Assert.That(windup, Is.Not.Null);
                Assert.That(settled, Is.Not.Null);
                Assert.That(settled.GetPixels32().Distinct().Count(), Is.GreaterThan(24));
                Assert.That(windup.GetPixels32().Zip(settled.GetPixels32(), (left, right) => !left.Equals(right))
                    .Count(changed => changed), Is.GreaterThan(100), "固定根姿态后，动画本身仍应改变画面。");

                var output = Environment.GetEnvironmentVariable("ABILITYKIT_STATE_REPLAY_ARTIFACTS");
                if (!string.IsNullOrWhiteSpace(output) && Directory.Exists(output))
                {
                    File.WriteAllBytes(Path.Combine(output, "lux-q-windup.png"), windup.EncodeToPNG());
                    File.WriteAllBytes(Path.Combine(output, "lux-q-cancelled.png"), settled.EncodeToPNG());
                }
            }
            finally
            {
                if (windup != null) UnityEngine.Object.DestroyImmediate(windup);
                if (settled != null) UnityEngine.Object.DestroyImmediate(settled);
            }
        }

        [Test]
        public void FormalStateSyncFlight_RendersBeforeAndAfterRejection()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("3D 预览验收需要 Unity 图形设备。");

            var replay = MobaStateSyncClientReplay.CaptureSkill(SkillReplayCase.BattleFlightReject);
            var frames = replay.BuildTimeline(inspectSteps: false).Frames
                .Where(frame => frame.Point.DeliveryTick == replay.SkillDelivery.DeliveryTick).ToArray();
            Assert.That(frames.Length, Is.EqualTo(2));
            Assert.That(frames[0].FlightPrediction, Is.Not.Null);
            Assert.That(frames[1].FlightPrediction, Is.Null);
            using var preview = AbilityKit.Game.Flow.BattleActorReplayPreview.Create(replay.ActorModelId.Value);
            Assert.That(preview, Is.Not.Null);
            var beforePose = ActorPose(frames[0].PredictionPose);
            var sample = frames[0].FlightPrediction;
            var flight = new Vector3(sample.X, sample.Y, sample.Z) * 0.001f;
            var bounds = new Bounds(beforePose.position, Vector3.zero);
            bounds.Encapsulate(flight);
            var rect = new Rect(0, 0, 640, 360);
            Texture2D before = null;
            Texture2D after = null;
            try
            {
                preview.SetFlightPositions(null, flight);
                before = preview.RenderStatic(rect, bounds, null, beforePose);
                preview.SetFlightPositions(null, null);
                after = preview.RenderStatic(rect, bounds, null, ActorPose(frames[1].PredictionPose));
                Assert.That(before, Is.Not.Null);
                Assert.That(after, Is.Not.Null);
                var beforePixels = before.GetPixels32();
                var afterPixels = after.GetPixels32();
                Assert.That(afterPixels.Distinct().Count(), Is.GreaterThan(24), "追平后模型画面不应是纯色。");
                Assert.That(beforePixels.Zip(afterPixels, (left, right) => !left.Equals(right)).Count(changed => changed),
                    Is.GreaterThan(24), "拒绝后弹体消失应改变画面。");

                var output = Environment.GetEnvironmentVariable("ABILITYKIT_STATE_REPLAY_ARTIFACTS");
                if (!string.IsNullOrWhiteSpace(output) && Directory.Exists(output))
                {
                    File.WriteAllBytes(Path.Combine(output, "flight-reject-before.png"), before.EncodeToPNG());
                    File.WriteAllBytes(Path.Combine(output, "flight-reject-after.png"), after.EncodeToPNG());
                }
            }
            finally
            {
                if (before != null) UnityEngine.Object.DestroyImmediate(before);
                if (after != null) UnityEngine.Object.DestroyImmediate(after);
            }

            static Pose ActorPose(LocalStateSyncReplay.ActorPose pose) => new Pose(
                new Vector3(pose.X, pose.Y, pose.Z), new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw));
        }

        [Test]
        public void FormalStateSyncFlight_RendersOfficialFireballAndClearsItAtRejection()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("3D 预览验收需要 Unity 图形设备。");

            var captured = MobaStateSyncClientReplay.CaptureSkill(SkillReplayCase.BattleFlightReject);
            var replay = LocalStateSyncReplay.Parse(captured.Serialize());
            var skill = replay.SkillDelivery;
            Assert.That(skill.PreviewFlightTemplateId, Is.EqualTo(32030101));
            var timeline = replay.BuildTimeline(inspectSteps: false);
            var frames = timeline.Frames.Where(frame => frame.Point.DeliveryTick == skill.DeliveryTick).ToArray();
            Assert.That(frames.Length, Is.EqualTo(2));
            Assert.That(frames[0].FlightPrediction, Is.Not.Null);
            Assert.That(frames[1].FlightPrediction, Is.Null);
            Assert.That(timeline.Frames.SkipWhile(frame => frame.Phase != LocalStateSyncReplay.FramePhase.BeforePublication)
                .Skip(1).All(frame => frame.FlightPrediction == null && frame.FlightAuthority == null), Is.True);

            using var preview = AbilityKit.Game.Flow.BattleActorReplayPreview.Create(replay.ActorModelId.Value);
            Assert.That(preview, Is.Not.Null);
            var observed = frames[0].PredictionPose;
            var actor = new Pose(new Vector3(observed.X, observed.Y, observed.Z),
                new Quaternion(observed.Qx, observed.Qy, observed.Qz, observed.Qw));
            var sample = frames[0].FlightPrediction;
            Assert.That(sample.PreviewYawMilliradians, Is.Not.Null);
            Assert.That(sample.PreviewAgeTicks, Is.GreaterThan(0));
            var position = new Vector3(sample.X, sample.Y, sample.Z) * 0.001f;
            var rotation = Quaternion.Euler(0f, sample.PreviewYawMilliradians.Value * (Mathf.Rad2Deg / 1000f), 0f);
            var pose = new Pose(position, rotation);
            var age = (float)sample.PreviewAgeTicks.Value / replay.TickRate;
            var bounds = new Bounds(actor.position, Vector3.zero);
            bounds.Encapsulate(position);
            var rect = new Rect(0, 0, 640, 360);
            Texture2D before = null;
            Texture2D after = null;
            Texture2D rewound = null;
            try
            {
                Assert.That(preview.SetPredictedFlightEffect(skill.PreviewFlightTemplateId.Value, pose, age), Is.True,
                    "正式火球预制体必须可解析，不能以位置标记代替验收。");
                before = preview.RenderStatic(rect, bounds, null, actor);
                Assert.That(preview.SetPredictedFlightEffect(skill.PreviewFlightTemplateId.Value, null, 0f), Is.False);
                after = preview.RenderStatic(rect, bounds, null, actor);
                Assert.That(preview.SetPredictedFlightEffect(skill.PreviewFlightTemplateId.Value, pose, age), Is.True);
                rewound = preview.RenderStatic(rect, bounds, null, actor);
                Assert.That(before, Is.Not.Null);
                Assert.That(after, Is.Not.Null);
                Assert.That(rewound, Is.Not.Null);
                var beforePixels = before.GetPixels32();
                Assert.That(beforePixels.Zip(after.GetPixels32(), (left, right) => !left.Equals(right)).Count(changed => changed),
                    Is.GreaterThan(40), "保持角色和镜头不变，正式特效仍须可见且在拒绝后消失。");
                CollectionAssert.AreEqual(beforePixels, rewound.GetPixels32(), "回看同一录制姿态不应累积残影。");

                var output = Environment.GetEnvironmentVariable("ABILITYKIT_STATE_REPLAY_ARTIFACTS");
                if (!string.IsNullOrWhiteSpace(output) && Directory.Exists(output))
                {
                    File.WriteAllBytes(Path.Combine(output, "annie-fireball-predicted.png"), before.EncodeToPNG());
                    File.WriteAllBytes(Path.Combine(output, "annie-fireball-rejected.png"), after.EncodeToPNG());
                }
            }
            finally
            {
                if (before != null) UnityEngine.Object.DestroyImmediate(before);
                if (after != null) UnityEngine.Object.DestroyImmediate(after);
                if (rewound != null) UnityEngine.Object.DestroyImmediate(rewound);
            }
        }

        [TestCase(nameof(SkillReplayCase.BattleFlightMatch), true)]
        [TestCase(nameof(SkillReplayCase.BattleFlightRestore), false)]
        [TestCase(nameof(SkillReplayCase.BattleFlightRestoreAfterExpiry), false)]
        [TestCase(nameof(SkillReplayCase.FixedRosterFlight), false)]
        public void FormalStateSyncFlight_RendersCommittedFireballSeparatelyFromPublishedPrediction(string recipeName, bool matches)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("3D 预览验收需要 Unity 图形设备。");

            var recipe = (SkillReplayCase)Enum.Parse(typeof(SkillReplayCase), recipeName);
            var expired = recipe is SkillReplayCase.BattleFlightRestoreAfterExpiry or SkillReplayCase.FixedRosterFlight;
            var replay = MobaStateSyncClientReplay.CaptureSkill(recipe);
            var skill = replay.SkillDelivery;
            var timeline = replay.BuildTimeline(inspectSteps: false);
            var delivery = timeline.Frames.Where(frame => frame.Point.DeliveryTick == skill.DeliveryTick).ToArray();
            var after = delivery.Last();
            Assert.That(delivery[0].AuthorityProjectionTick, Is.EqualTo(replay.Checkpoints[0].AppliedTick));
            Assert.That(after.AuthorityProjectionTick, Is.EqualTo(skill.AnchorTick));
            Assert.That(after.PredictionProjectionTick, Is.EqualTo(skill.DeliveryTick));

            using var preview = new FlightProjectionProbe(replay.ActorModelId.Value);
            BattleScenarioLocalReplayWindow.ApplyFlightProjection(preview, delivery[0], skill.PreviewFlightTemplateId, replay.TickRate);
            Assert.That(preview.AuthorityEffect, Is.Null);
            Assert.That(preview.PredictionEffect.HasValue, Is.EqualTo(!expired));
            var previousPose = preview.PredictionEffect;
            var previousAge = preview.PredictionAge;
            BattleScenarioLocalReplayWindow.ApplyFlightProjection(preview, after, skill.PreviewFlightTemplateId, replay.TickRate);
            Assert.That(preview.AuthorityEffect, Is.Not.Null);
            Assert.That(preview.PredictionEffect, Is.Not.Null);
            Assert.That(preview.AuthorityAge, Is.LessThan(preview.PredictionAge));
            if (previousPose is Pose prior)
            {
                Assert.That(preview.PredictionAge, Is.EqualTo(previousAge), "追平不应重置显示中的特效年龄。");
                Assert.That(preview.PredictionEffect.Value.position.Equals(prior.position), Is.EqualTo(matches));
            }
            Assert.That(preview.AuthorityEffect.Value.position.z, Is.LessThan(preview.PredictionEffect.Value.position.z));
            Assert.That(preview.AuthorityMarker, Is.Null);
            Assert.That(preview.PredictionMarker, Is.Null);

            var actor = after.PredictionPose;
            var actorPose = new Pose(new Vector3(actor.X, actor.Y, actor.Z), new Quaternion(actor.Qx, actor.Qy, actor.Qz, actor.Qw));
            var bounds = new Bounds(actorPose.position, Vector3.zero);
            bounds.Encapsulate(preview.PredictionEffect.Value.position);
            var rect = new Rect(0, 0, 640, 360);
            Texture2D both = null;
            Texture2D predictedOnly = null;
            Texture2D brightAuthority = null;
            try
            {
                both = preview.Renderer.RenderStatic(rect, bounds, null, actorPose);
                var authorityPose = preview.AuthorityEffect;
                preview.Renderer.SetAuthorityFlightEffect(skill.PreviewFlightTemplateId.Value, null, 0f);
                predictedOnly = preview.Renderer.RenderStatic(rect, bounds, null, actorPose);
                Assert.That(preview.Renderer.SetAuthorityFlightEffect(skill.PreviewFlightTemplateId.Value, authorityPose, preview.AuthorityAge), Is.True);
                preview.Renderer.SetAuthorityFlightEffect(skill.PreviewFlightTemplateId.Value, null, 0f);
                Assert.That(preview.Renderer.SetPredictedFlightEffect(skill.PreviewFlightTemplateId.Value, authorityPose, preview.AuthorityAge), Is.True);
                brightAuthority = preview.Renderer.RenderStatic(rect, bounds, null, actorPose);
                Assert.That(both, Is.Not.Null);
                Assert.That(predictedOnly, Is.Not.Null);
                Assert.That(brightAuthority, Is.Not.Null);
                Assert.That(both.GetPixels32().Zip(predictedOnly.GetPixels32(), (dual, single) => !dual.Equals(single)).Count(changed => changed),
                    Is.GreaterThan(40), "正式权威特效必须可见，不能只创建对象。");
                preview.Renderer.SetPredictedFlightEffect(skill.PreviewFlightTemplateId.Value, null, 0f);
                preview.Renderer.SetAuthorityFlightEffect(skill.PreviewFlightTemplateId.Value, authorityPose, preview.AuthorityAge);
                var dimAuthority = preview.Renderer.RenderStatic(rect, bounds, null, actorPose);
                try
                {
                    Assert.That(dimAuthority.GetPixels32().Zip(brightAuthority.GetPixels32(), (dim, bright) => !dim.Equals(bright))
                        .Count(changed => changed), Is.GreaterThan(40), "同一姿态的权威和预测特效应可区分。");
                }
                finally { if (dimAuthority != null) UnityEngine.Object.DestroyImmediate(dimAuthority); }

                BattleScenarioLocalReplayWindow.ApplyFlightProjection(preview, timeline.Frames.Last(), skill.PreviewFlightTemplateId, replay.TickRate);
                Assert.That(preview.AuthorityEffect, Is.Null);
                Assert.That(preview.PredictionEffect, Is.Null);
                var output = Environment.GetEnvironmentVariable("ABILITYKIT_STATE_REPLAY_ARTIFACTS");
                if (!string.IsNullOrWhiteSpace(output) && Directory.Exists(output))
                    File.WriteAllBytes(Path.Combine(output, expired ? "annie-fireball-recovered-after-expiry.png" :
                        matches ? "annie-fireball-matched-dual.png" : "annie-fireball-restored-dual.png"), both.EncodeToPNG());
            }
            finally
            {
                if (both != null) UnityEngine.Object.DestroyImmediate(both);
                if (predictedOnly != null) UnityEngine.Object.DestroyImmediate(predictedOnly);
                if (brightAuthority != null) UnityEngine.Object.DestroyImmediate(brightAuthority);
            }
        }

        [TestCase(nameof(SkillReplayCase.BattleFlightRestore))]
        [TestCase(nameof(SkillReplayCase.BattleFlightReplay))]
        public void FormalStateSyncFlight_RendersSplitTracksAcrossRollback(string recipeName)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("3D 预览验收需要 Unity 图形设备。");

            var recipe = (SkillReplayCase)Enum.Parse(typeof(SkillReplayCase), recipeName);
            var replay = MobaStateSyncClientReplay.CaptureSkill(recipe);
            var skill = replay.SkillDelivery;
            var frames = replay.BuildPreviewTimeline(direct: false).Frames;
            var correction = frames.Where(frame => frame.Point.DeliveryTick == skill.DeliveryTick).ToArray();
            var anchor = correction.Single(frame => frame.Phase == LocalStateSyncReplay.FramePhase.Anchor);
            var published = correction.Last();
            using var authority = new FlightProjectionProbe(replay.ActorModelId.Value);
            using var client = new FlightProjectionProbe(replay.ActorModelId.Value);
            Assert.That(authority.Renderer, Is.Not.Null);
            Assert.That(client.Renderer, Is.Not.Null);
            var rect = new Rect(0, 0, 400, 260);
            var owner = published.PredictionPose;
            var bounds = new Bounds(new Vector3(owner.X, owner.Y, owner.Z), Vector3.zero);
            bounds.Encapsulate(new Vector3(published.FlightPrediction.X, published.FlightPrediction.Y, published.FlightPrediction.Z) * 0.001f);
            Pose? authorityActor = null, clientActor = null;
            authority.DrawFrame = (_, framing, left, right) =>
            {
                Assert.That(right, Is.Null);
                Assert.That(framing, Is.EqualTo(bounds));
                authorityActor = left;
            };
            client.DrawFrame = (_, framing, left, right) =>
            {
                Assert.That(left, Is.Null);
                Assert.That(framing, Is.EqualTo(bounds));
                clientActor = right;
            };

            Draw(correction.First());
            Assert.That(authority.AuthorityEffect, Is.Null);
            Assert.That(client.PredictionEffect, Is.Not.Null);

            Draw(anchor);
            Assert.That(anchor.AuthorityProjectionPose, Is.Null, "叠加视图仍省略重合角色。");
            Assert.That(authorityActor, Is.Not.Null);
            Assert.That(clientActor, Is.Not.Null);
            Assert.That(authorityActor.Value.position, Is.EqualTo(clientActor.Value.position));
            Assert.That((anchor.AuthorityProjectionTick, anchor.PredictionProjectionTick), Is.EqualTo((3, 3)));
            Assert.That((published.AuthorityProjectionTick, published.PredictionProjectionTick), Is.EqualTo((3, 7)));
            if (recipe == SkillReplayCase.BattleFlightRestore)
            {
                Assert.That(authority.AuthorityEffect, Is.Not.Null);
                Assert.That(client.PredictionEffect, Is.Not.Null);
                Assert.That(authority.AuthorityEffect.Value.position, Is.EqualTo(client.PredictionEffect.Value.position));
                Assert.That(authority.AuthorityAge, Is.EqualTo(client.PredictionAge));
                SavePair("split-restored-anchor.png");

                var baseline = authority.AuthorityEffect.Value.position;
                Draw(published);
                Assert.That(authority.AuthorityEffect.Value.position, Is.EqualTo(baseline));
                Assert.That(client.PredictionEffect.Value.position.z, Is.GreaterThan(baseline.z));
                SavePair("split-published.png");
            }
            else
            {
                Assert.That(authority.AuthorityEffect, Is.Null);
                Assert.That(client.PredictionEffect, Is.Null);
                SavePair("split-replay-anchor.png", expectDifferent: false);

                var candidate = correction.Where(frame => frame.Phase == LocalStateSyncReplay.FramePhase.ReplayTick);
                Assert.That(skill.InputTick, Is.EqualTo(5));
                foreach (var frame in candidate)
                {
                    Draw(frame);
                    Assert.That(frame.AuthorityProjectionTick, Is.EqualTo(3));
                    Assert.That(authority.AuthorityEffect, Is.Null);
                    Assert.That(client.PredictionEffect.HasValue, Is.EqualTo(frame.PredictionProjectionTick >= 5));
                    if (frame.PredictionProjectionTick == 5)
                        SavePair("split-replay-input-tick.png");
                }

                Draw(published);
                Assert.That(authority.AuthorityEffect, Is.Null);
                Assert.That(client.PredictionEffect, Is.Not.Null);
            }
            Draw(frames.Last());
            Assert.That(authority.AuthorityEffect, Is.Null);
            Assert.That(client.PredictionEffect, Is.Null);

            void Draw(LocalStateSyncReplay.Frame frame)
            {
                BattleScenarioLocalReplayWindow.DrawSplitTracks(authority, client, rect, rect, bounds, replay, frame);
                Assert.That(authority.PredictionEffect, Is.Null);
                Assert.That(client.AuthorityEffect, Is.Null);
            }

            void SavePair(string name, bool expectDifferent = true)
            {
                Texture2D left = null, right = null, pair = null;
                try
                {
                    left = authority.Renderer.RenderStatic(rect, bounds, authorityActor, null);
                    right = client.Renderer.RenderStatic(rect, bounds, null, clientActor);
                    Assert.That(left, Is.Not.Null);
                    Assert.That(right, Is.Not.Null);
                    if (expectDifferent)
                        Assert.That(left.GetPixels32().SequenceEqual(right.GetPixels32()), Is.False);
                    var output = Environment.GetEnvironmentVariable("ABILITYKIT_STATE_REPLAY_ARTIFACTS");
                    if (string.IsNullOrWhiteSpace(output) || !Directory.Exists(output)) return;
                    pair = new Texture2D(left.width + right.width, left.height, TextureFormat.RGBA32, false);
                    pair.SetPixels32(0, 0, left.width, left.height, left.GetPixels32());
                    pair.SetPixels32(left.width, 0, right.width, right.height, right.GetPixels32());
                    pair.Apply();
                    File.WriteAllBytes(Path.Combine(output, name), pair.EncodeToPNG());
                }
                finally
                {
                    if (left != null) UnityEngine.Object.DestroyImmediate(left);
                    if (right != null) UnityEngine.Object.DestroyImmediate(right);
                    if (pair != null) UnityEngine.Object.DestroyImmediate(pair);
                }
            }
        }

        [TestCase(nameof(SkillReplayCase.BattleFlightRestore))]
        [TestCase(nameof(SkillReplayCase.BattleFlightReject))]
        public void FormalStateSyncFlight_PublicationComparisonUsesOnlySameTickClientSamples(string recipeName)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("3D 预览验收需要 Unity 图形设备。");

            var recipe = (SkillReplayCase)Enum.Parse(typeof(SkillReplayCase), recipeName);
            var replay = MobaStateSyncClientReplay.CaptureSkill(recipe);
            var skill = replay.SkillDelivery;
            var timeline = replay.BuildPreviewTimeline(direct: true);
            Assert.That(timeline.GetPublicationPair(skill.AnchorTick), Is.Null);
            Assert.That(timeline.GetPublicationPair(skill.DeliveryTick + 1), Is.Null);
            var pair = timeline.GetPublicationPair(skill.DeliveryTick);
            Assert.That(pair.HasValue, Is.True);
            var (before, published) = pair.Value;
            Assert.That(before.Phase, Is.EqualTo(LocalStateSyncReplay.FramePhase.BeforePublication));
            Assert.That(published.Phase, Is.EqualTo(LocalStateSyncReplay.FramePhase.Checkpoint));
            Assert.That(before.PredictionProjectionTick, Is.EqualTo(skill.DeliveryTick));
            Assert.That(published.PredictionProjectionTick, Is.EqualTo(skill.DeliveryTick));

            using var left = new FlightProjectionProbe(replay.ActorModelId.Value);
            using var right = new FlightProjectionProbe(replay.ActorModelId.Value);
            Assert.That(left.Renderer, Is.Not.Null);
            Assert.That(right.Renderer, Is.Not.Null);
            Pose? leftAuthorityActor = null, leftClientActor = null;
            left.DrawFrame = (_, _, authority, client) => (leftAuthorityActor, leftClientActor) = (authority, client);
            right.DrawFrame = (_, _, authority, client) =>
            {
                Assert.That(authority, Is.Null);
                Assert.That(client, Is.Not.Null);
            };
            var rect = new Rect(0, 0, 400, 260);
            var bounds = new Bounds(Vector3.zero, Vector3.one);
            var restoresFlight = recipe == SkillReplayCase.BattleFlightRestore;

            BattleScenarioLocalReplayWindow.DrawSplitTracks(left, right, rect, rect, bounds, replay, published);
            Assert.That(leftAuthorityActor, Is.Not.Null);
            Assert.That(leftClientActor, Is.Null);
            Assert.That(left.AuthorityEffect.HasValue, Is.EqualTo(restoresFlight));

            BattleScenarioLocalReplayWindow.DrawPublicationComparison(left, right, rect, rect, bounds, replay, before, published);
            Assert.That(leftAuthorityActor, Is.Null);
            Assert.That(leftClientActor, Is.Not.Null);
            Assert.That(left.AuthorityEffect, Is.Null);
            Assert.That(left.AuthorityMarker, Is.Null);
            Assert.That(right.AuthorityEffect, Is.Null);
            Assert.That(right.AuthorityMarker, Is.Null);
            Assert.That(left.PredictionEffect, Is.Not.Null);
            Assert.That(right.PredictionEffect.HasValue, Is.EqualTo(restoresFlight));
            if (restoresFlight)
                Assert.That(right.PredictionEffect.Value.position.z, Is.LessThan(left.PredictionEffect.Value.position.z));

            BattleScenarioLocalReplayWindow.DrawSplitTracks(left, right, rect, rect, bounds, replay, published);
            Assert.That(leftAuthorityActor, Is.Not.Null);
            Assert.That(leftClientActor, Is.Null);
            Assert.That(left.PredictionEffect, Is.Null);
            Assert.That(left.AuthorityEffect.HasValue, Is.EqualTo(restoresFlight));
        }

        [TestCase(5)]
        [TestCase(14)]
        public void FormalStateSyncSkillMotion_RejectsTimedBuffWithActiveHudCue(int inputTick)
        {
            var error = Assert.Throws<InvalidOperationException>(() =>
                MobaStateSyncClientReplay.ValidateSkillMotionTimedBuffCoverage(inputTick, cues =>
                {
                    var cue = cues.Single();
                    Assert.That(cue.OwnerKind, Is.EqualTo("Buff"));
                    Assert.That(cue.InstanceKey, Is.Not.Empty);
                    Assert.That(cue.TemplateId, Is.Positive);
                    Assert.That(cue.RemainingSeconds, Is.Positive);
                }));
            Assert.That(error.Message, Does.Contain("本地计时 Buff").And.Contain("未覆盖的依赖"));
        }

        [TestCase(false, 7, 15)]
        [TestCase(true, 16, 18)]
        public void FormalStateSyncSkillMotion_RestoresInFlightAndPublishesCurrentTick(bool rejected, int anchorTick, int deliveryTick)
        {
            var checkedHud = false;
            var replay = MobaStateSyncClientReplay.CaptureSkill(rejected ? SkillReplayCase.BattleSkillMotionReject :
                SkillReplayCase.BattleSkillMotionMatch, inspectInFlightHud: (baseline, expectedFill) =>
                {
                    var root = new GameObject("InFlightHudTest", typeof(RectTransform));
                    try
                    {
                        var bar = BattleHudSkillBuffStatusBar.Create(root.transform);
                        bar.SetActor(baseline.Single().TargetActorId);
                        bar.Apply(baseline);
                        var ring = bar.transform.Find("Buff0/CountdownRing")?.GetComponent<UnityEngine.UI.Image>();
                        Assert.That(ring, Is.Not.Null);
                        Assert.That(ring.enabled && ring.gameObject.activeInHierarchy, Is.True);
                        Assert.That(expectedFill, Is.LessThan(1f));
                        Assert.That(ring.fillAmount, Is.EqualTo(expectedFill).Within(0.0001f));
                        checkedHud = true;
                    }
                    finally { UnityEngine.Object.DestroyImmediate(root); }
                });
            Assert.That(checkedHud, Is.True);
            var preview = replay.BuildPreviewTimeline(direct: true);
            Assert.That(preview.AuthorityDeliveries.Count, Is.EqualTo(3));
            var moving = preview.AuthorityDeliveries[1];
            Assert.That(moving.AnchorTick, Is.EqualTo(anchorTick));
            Assert.That(moving.DeliveryTick, Is.EqualTo(deliveryTick));
            Assert.That(moving.PendingCount, Is.Zero);
            Assert.That(moving.Steps.Select(step => step.Tick), Is.EqualTo(Enumerable.Range(anchorTick + 1, deliveryTick - anchorTick)));
            Assert.That(moving.Steps.All(step => !step.InputSequence.HasValue && step.InputRejection == null), Is.True);
            Assert.That(preview.GetPublicationPair(deliveryTick).HasValue, Is.False,
                "连续确认不插入额外画面。");
            var published = preview.Frames.Single(frame => frame.Point.DeliveryTick == deliveryTick);
            Assert.That(published.Point.Skill.OldPrediction.Matches(published.Point.Skill.Published), Is.True);
            Assert.That(published.AuthorityProjectionTick, Is.EqualTo(anchorTick));
            Assert.That(published.PredictionProjectionTick, Is.EqualTo(deliveryTick));
            Assert.That(published.PredictionPose.Matches(published.RecordedAuthorityPose), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FormalStateSyncSkillMotion_RendersContinuousOrCorrectedPose(bool rejected)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("3D 预览验收需要 Unity 图形设备。");

            var replay = MobaStateSyncClientReplay.CaptureSkill(rejected ? SkillReplayCase.BattleSkillMotionReject :
                SkillReplayCase.BattleSkillMotionMatch);
            var previewTimeline = replay.BuildPreviewTimeline(direct: true);
            var pair = previewTimeline.GetPublicationPair(replay.SkillDelivery.DeliveryTick);
            Assert.That(pair.HasValue, Is.True);
            var (before, published) = pair.Value;
            using var preview = BattleActorReplayPreview.Create(replay.ActorModelId.Value);
            Assert.That(preview, Is.Not.Null, "隔离工程必须带上正式酒桶模型资源与依赖。");
            var authority = ToPose(published.RecordedAuthorityPose);
            var expected = ToPose(published.PredictionPose);
            var old = ToPose(before.PredictionPose);
            var bounds = new Bounds(authority.position, Vector3.zero);
            bounds.Encapsulate(old.position);
            bounds.Encapsulate(expected.position);
            var rect = new Rect(0, 0, 640, 360);
            Texture2D beforeImage = null, publishedImage = null, confirmedImage = null;
            try
            {
                beforeImage = preview.RenderStatic(rect, bounds, null, old);
                publishedImage = preview.RenderStatic(rect, bounds, null, expected);
                Assert.That(publishedImage, Is.Not.Null);
                var pixels = publishedImage.GetPixels32();
                Assert.That(pixels.Distinct().Count(), Is.GreaterThan(16), "应实际绘制模型，不是背景色。");
                Assert.That(beforeImage.GetPixels32().SequenceEqual(pixels), Is.EqualTo(!rejected));
                var inFlight = previewTimeline.Frames.Single(frame => frame.Point.DeliveryTick == previewTimeline.AuthorityDeliveries[1].DeliveryTick);
                var confirmed = previewTimeline.Frames.Single(frame => frame.Point.DeliveryTick == previewTimeline.AuthorityDeliveries.Last().DeliveryTick);
                var confirmedAuthority = ToPose(confirmed.RecordedAuthorityPose);
                var confirmedPrediction = ToPose(confirmed.PredictionPose);
                bounds.Encapsulate(confirmedAuthority.position);
                bounds.Encapsulate(confirmedPrediction.position);
                confirmedImage = preview.RenderStatic(rect, bounds, confirmedAuthority, confirmedPrediction);
                Assert.That(confirmedImage, Is.Not.Null);
                Assert.That(confirmedImage.GetPixels32().Distinct().Count(), Is.GreaterThan(16));
                var output = Environment.GetEnvironmentVariable("ABILITYKIT_STATE_REPLAY_ARTIFACTS");
                if (string.IsNullOrWhiteSpace(output) || !Directory.Exists(output)) return;
                var name = rejected ? "gragas-e-rejected" : "gragas-e-match";
                File.WriteAllBytes(Path.Combine(output, $"{name}-before.png"), beforeImage.EncodeToPNG());
                File.WriteAllBytes(Path.Combine(output, $"{name}-published.png"), publishedImage.EncodeToPNG());
                File.WriteAllBytes(Path.Combine(output, $"{name}-confirmed.png"), confirmedImage.EncodeToPNG());
                var lead = previewTimeline.Frames.Single(frame => frame.Point.DeliveryTick == replay.SkillDelivery.FirstInputTick + 2);
                var continued = previewTimeline.Frames.Single(frame => frame.Point.DeliveryTick == replay.SkillDelivery.DeliveryTick + 5);
                SaveSplit(lead, "lead");
                SaveSplit(before, "before-delivery");
                SaveSplit(published, "delivery");
                SaveSplit(inFlight, "in-flight");
                SaveSplit(continued, "continued");
                SaveSplit(confirmed, "confirmed");

                void SaveSplit(LocalStateSyncReplay.Frame frame, string label)
                {
                    Texture2D left = null, right = null, split = null;
                    try
                    {
                        left = preview.RenderStatic(rect, bounds, ToPose(frame.RecordedAuthorityPose), null);
                        right = preview.RenderStatic(rect, bounds, null, ToPose(frame.PredictionPose));
                        Assert.That(left.GetPixels32().Distinct().Count(), Is.GreaterThan(16));
                        Assert.That(right.GetPixels32().Distinct().Count(), Is.GreaterThan(16));
                        split = new Texture2D(left.width + right.width, left.height, TextureFormat.RGBA32, false);
                        split.SetPixels32(0, 0, left.width, left.height, left.GetPixels32());
                        split.SetPixels32(left.width, 0, right.width, right.height, right.GetPixels32());
                        split.Apply();
                        File.WriteAllBytes(Path.Combine(output, $"{name}-dual-{label}.png"), split.EncodeToPNG());
                    }
                    finally
                    {
                        if (left != null) UnityEngine.Object.DestroyImmediate(left);
                        if (right != null) UnityEngine.Object.DestroyImmediate(right);
                        if (split != null) UnityEngine.Object.DestroyImmediate(split);
                    }
                }
            }
            finally
            {
                if (beforeImage != null) UnityEngine.Object.DestroyImmediate(beforeImage);
                if (publishedImage != null) UnityEngine.Object.DestroyImmediate(publishedImage);
                if (confirmedImage != null) UnityEngine.Object.DestroyImmediate(confirmedImage);
            }

            static Pose ToPose(LocalStateSyncReplay.ActorPose pose) => new(new Vector3(pose.X, pose.Y, pose.Z),
                new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw));
        }

        private sealed class FlightProjectionProbe : IDualFlightEffectReplayPreview
        {
            internal readonly AbilityKit.Game.Flow.BattleActorReplayPreview Renderer;
            internal Pose? AuthorityEffect, PredictionEffect;
            internal Vector3? AuthorityMarker, PredictionMarker;
            internal float AuthorityAge, PredictionAge;
            internal Action<Rect, Bounds, Pose?, Pose?> DrawFrame;

            internal FlightProjectionProbe(int modelId) => Renderer = AbilityKit.Game.Flow.BattleActorReplayPreview.Create(modelId);

            public bool SetAuthorityFlightEffect(int templateId, Pose? pose, float ageSeconds)
            {
                AuthorityAge = ageSeconds;
                var rendered = Renderer.SetAuthorityFlightEffect(templateId, pose, ageSeconds);
                AuthorityEffect = rendered ? pose : null;
                return rendered;
            }

            public bool SetPredictedFlightEffect(int templateId, Pose? pose, float ageSeconds)
            {
                PredictionAge = ageSeconds;
                var rendered = Renderer.SetPredictedFlightEffect(templateId, pose, ageSeconds);
                PredictionEffect = rendered ? pose : null;
                return rendered;
            }

            public void SetFlightPositions(Vector3? authority, Vector3? prediction)
            {
                AuthorityMarker = authority;
                PredictionMarker = prediction;
                Renderer.SetFlightPositions(authority, prediction);
            }

            public void Draw(Rect rect, Bounds bounds, Pose? authority, Pose? prediction)
            {
                if (DrawFrame != null) DrawFrame(rect, bounds, authority, prediction);
                else Renderer.Draw(rect, bounds, authority, prediction);
            }
            public void Dispose() => Renderer?.Dispose();
        }

        [TestCase(nameof(SkillReplayCase.BattleFlightRestore))]
        [TestCase(nameof(SkillReplayCase.BattleFlightReplay))]
        [TestCase(nameof(SkillReplayCase.BattleFlightReject))]
        public void FormalStateSyncFlight_AutoPreviewSkipsUnpublishedRollbackStages(string recipeName)
        {
            var recipe = (SkillReplayCase)Enum.Parse(typeof(SkillReplayCase), recipeName);
            var replay = BattleScenarioEditorIntegration.CaptureStateSyncSkillReplay(recipe);
            var skill = replay.SkillDelivery;
            var auto = replay.BuildPreviewTimeline(direct: true);
            var step = replay.BuildPreviewTimeline(direct: false);
            Assert.That(auto.Frames.All(frame => frame.Phase is LocalStateSyncReplay.FramePhase.BeforePublication or
                LocalStateSyncReplay.FramePhase.Checkpoint), Is.True);
            var previewPair = auto.GetPublicationPair(skill.DeliveryTick).Value;
            Assert.That(previewPair.Before.PredictionProjectionTick, Is.EqualTo(skill.DeliveryTick));
            Assert.That(previewPair.Published.PredictionProjectionTick, Is.EqualTo(skill.DeliveryTick));
            Assert.That(previewPair.Before.AuthorityProjectionTick, Is.LessThan(skill.AnchorTick));
            Assert.That(previewPair.Published.AuthorityProjectionTick, Is.EqualTo(skill.AnchorTick));

            var delivery = step.Frames.Where(frame => frame.Point.DeliveryTick == skill.DeliveryTick).ToArray();
            Assert.That(delivery.Select(frame => frame.Phase), Is.EqualTo(new[]
                {
                    LocalStateSyncReplay.FramePhase.BeforePublication, LocalStateSyncReplay.FramePhase.Compare,
                    LocalStateSyncReplay.FramePhase.Anchor,
                }.Concat(skill.Steps.Select(_ => LocalStateSyncReplay.FramePhase.ReplayTick))
                .Append(LocalStateSyncReplay.FramePhase.Checkpoint)));
            Assert.That(delivery[0].AuthorityProjectionTick, Is.LessThan(skill.AnchorTick));
            Assert.That(delivery[0].FlightPrediction, Is.Not.Null);
            Assert.That(delivery[1].PredictionProjectionTick, Is.EqualTo(skill.AnchorTick));
            Assert.That(delivery[1].FlightPrediction, Is.SameAs(delivery[1].SkillReference.Skill.OldPrediction.Flight));
            Assert.That(delivery.Skip(1).Select(frame => frame.AuthorityProjectionTick), Is.All.EqualTo(skill.AnchorTick));
            Assert.That(delivery[2].FlightPrediction, Is.SameAs(delivery[2].FlightAuthority));
            Assert.That(delivery[2].FlightPrediction != null, Is.EqualTo(recipe == SkillReplayCase.BattleFlightRestore));
            var candidates = delivery.Where(frame => frame.Phase == LocalStateSyncReplay.FramePhase.ReplayTick).ToArray();
            Assert.That(candidates.Select(frame => frame.PredictionProjectionTick), Is.EqualTo(skill.Steps.Select(observation => observation.Tick)));
            foreach (var frame in candidates)
                Assert.That(frame.FlightPrediction, Is.SameAs(frame.SkillStep.State.Flight));
            Assert.That(candidates.Where(frame => frame.FlightPrediction != null).Select(frame => frame.PredictionProjectionTick),
                Is.EqualTo(recipe switch
                {
                    SkillReplayCase.BattleFlightRestore => skill.Steps.Select(observation => observation.Tick),
                    SkillReplayCase.BattleFlightReplay => skill.Steps.Where(observation => observation.Tick >= skill.InputTick)
                        .Select(observation => observation.Tick),
                    _ => Enumerable.Empty<int>(),
                }));
            var published = delivery.Last();
            Assert.That(published.PredictionProjectionTick, Is.EqualTo(skill.DeliveryTick));
            Assert.That(published.FlightPrediction, Is.SameAs(published.Point.Skill.Published.Flight));
            var continued = auto.Frames.First(frame => frame.Point.DeliveryTick > skill.DeliveryTick);
            Assert.That(continued.PredictionProjectionTick, Is.EqualTo(skill.DeliveryTick + 1));
            Assert.That(continued.AuthorityProjectionTick, Is.EqualTo(skill.AnchorTick));
        }

        [TestCase(nameof(SkillReplayCase.BattleFlightRestore))]
        [TestCase(nameof(SkillReplayCase.BattleFlightReplay))]
        [TestCase(nameof(SkillReplayCase.BattleFlightReject))]
        public void FormalStateSyncFlight_ProjectsCommittedAuthorityAndPublishedPrediction(string recipeName)
        {
            var recipe = (SkillReplayCase)Enum.Parse(typeof(SkillReplayCase), recipeName);
            var capture = BattleScenarioEditorIntegration.CaptureStateSyncSkillReplay;
            Assert.That(capture, Is.Not.Null);
            var json = capture(recipe).Serialize();
            Assert.That(capture(recipe).Serialize(), Is.EqualTo(json));
            var replay = LocalStateSyncReplay.Parse(json);
            var skill = replay.SkillDelivery;
            Assert.That(skill.FormalFlight, Is.True);
            Assert.That(replay.ActorModelId, Is.GreaterThan(0));
            Assert.That(replay.Checkpoints.All(point => point.AuthorityPose?.IsValid == true &&
                point.Skill.OldPrediction.Pose?.IsValid == true && point.Skill.Published.Pose?.IsValid == true), Is.True);
            Assert.That(skill.Steps.Select(step => step.Tick), Is.EqualTo(Enumerable.Range(4, 4)));
            foreach (var step in skill.Steps)
                Assert.That(step.State.Matches(replay.Checkpoints[step.Tick].Skill.Authority), Is.True);

            var preview = replay.BuildPreviewTimeline(direct: true);
            var frames = preview.Frames;
            var delivery = frames.Where(frame => frame.Point.DeliveryTick == 7).ToArray();
            Assert.That(delivery.Select(frame => frame.Phase), Is.EqualTo(new[]
                { LocalStateSyncReplay.FramePhase.BeforePublication, LocalStateSyncReplay.FramePhase.Checkpoint }));
            Assert.That(delivery[0].FlightAuthority, Is.Null);
            Assert.That(delivery[0].FlightPrediction, Is.Not.Null);
            Assert.That(delivery[0].PredictionPose, Is.Not.Null);
            Assert.That(delivery[1].AuthorityProjectionPose, Is.Not.Null);
            Assert.That(delivery[1].PredictionPose, Is.Not.Null);
            Assert.That(delivery[1].Point.AppliedTick, Is.EqualTo(3));
            var restored = delivery[1];
            if (recipe == SkillReplayCase.BattleFlightRestore)
            {
                Assert.That(restored.FlightAuthority, Is.Not.Null);
                Assert.That(restored.FlightPrediction.ActorId, Is.EqualTo(restored.FlightAuthority.ActorId));
                Assert.That(restored.FlightPrediction.EntityVersion, Is.EqualTo(restored.FlightAuthority.EntityVersion));
                Assert.That(restored.FlightPrediction.Z, Is.GreaterThan(restored.FlightAuthority.Z));
                Assert.That(restored.FlightPrediction.Z, Is.LessThan(delivery[0].FlightPrediction.Z));
            }
            else
            {
                Assert.That(restored.FlightAuthority, Is.Null);
                if (recipe == SkillReplayCase.BattleFlightReplay)
                {
                    Assert.That(skill.Steps[0].State.Flight, Is.Null);
                    Assert.That(skill.Steps[1].State.Flight, Is.Not.Null);
                    Assert.That(restored.FlightPrediction.ProjectileId, Is.EqualTo(skill.Steps[1].State.Flight.ProjectileId));
                }
                else
                {
                    Assert.That(restored.FlightPrediction, Is.Null);
                    Assert.That(skill.Steps.All(step => step.State.Flight == null), Is.True);
                }
            }
            var afterPublication = frames.Where(frame => frame.Point.DeliveryTick > 7).ToArray();
            Assert.That(afterPublication.Zip(afterPublication.Skip(1), (before, after) =>
                before.FlightPrediction != null && after.FlightPrediction == null).Count(exited => exited),
                Is.EqualTo(recipe == SkillReplayCase.BattleFlightReject ? 0 : 1));
            Assert.That(frames.Last().Point.AppliedTick, Is.EqualTo(20));
            Assert.That(frames.Last().FlightAuthority, Is.Null);
            Assert.That(frames.Last().FlightPrediction, Is.Null);
            Assert.That(preview.AuthorityDeliveries.Select(entry => entry.DeliveryTick), Is.EqualTo(new[] { 7, 20 }));
            var confirmation = preview.AuthorityDeliveries[1];
            Assert.That(confirmation.AnchorTick, Is.EqualTo(20));
            Assert.That(confirmation.TerminalThroughSequence, Is.EqualTo(2));
            Assert.That(confirmation.PendingCount, Is.Zero);
            Assert.That(confirmation.Steps, Is.Empty);
            Assert.That(frames.Last().AuthorityDelivery, Is.SameAs(confirmation));
            Assert.That(preview.GetPublicationPair(20), Is.Null);
            Assert.That(replay.BuildPreviewTimeline(direct: false).Frames.Where(frame => frame.Point.DeliveryTick == 20)
                .Select(frame => frame.Phase), Is.EqualTo(new[] { LocalStateSyncReplay.FramePhase.Checkpoint }));
        }

        /// <summary>
        /// 对照同一条正式恢复链的错建与提前退场；录制入口同时校验实际世界名单。
        /// </summary>
        [TestCase(nameof(SkillReplayCase.BattleFlightReject), 3, 7, false)]
        [TestCase(nameof(SkillReplayCase.BattleFlightRestoreAfterExpiry), 10, 16, true)]
        [TestCase(nameof(SkillReplayCase.FixedRosterFlight), 12, 14, true)]
        public void FormalStateSyncFlight_PublishesCorrectedRosterAtCurrentTick(
            string recipeName, int anchorTick, int deliveryTick, bool restore)
        {
            var recipe = (SkillReplayCase)Enum.Parse(typeof(SkillReplayCase), recipeName);
            var replay = BattleScenarioEditorIntegration.CaptureStateSyncSkillReplay(recipe);
            var delivery = replay.SkillDelivery;
            Assert.That(delivery.AnchorTick, Is.EqualTo(anchorTick));
            Assert.That(delivery.DeliveryTick, Is.EqualTo(deliveryTick));
            Assert.That(delivery.TerminalThroughSequence, Is.EqualTo(1));
            Assert.That(delivery.Steps.Where(step => step.InputSequence.HasValue).Select(step => step.InputSequence.Value),
                Is.EqualTo(new[] { 2L }));

            var atDelivery = replay.Checkpoints.Single(point => point.DeliveryTick == deliveryTick);
            var next = replay.Checkpoints.Single(point => point.DeliveryTick == deliveryTick + 1);
            Assert.That(atDelivery.Skill.Published.Matches(atDelivery.Skill.Authority), Is.True);
            Assert.That(next.Skill.Published.Matches(next.Skill.Authority), Is.True);
            if (restore)
            {
                Assert.That(atDelivery.Skill.OldPrediction.Flight, Is.Null);
                Assert.That(atDelivery.CommittedFlight, Is.Not.Null);
                var published = atDelivery.Skill.Published.Flight;
                Assert.That(published, Is.Not.Null);
                Assert.That(published.ActorId, Is.EqualTo(atDelivery.CommittedFlight.ActorId));
                Assert.That(published.EntityVersion, Is.EqualTo(atDelivery.CommittedFlight.EntityVersion));
                Assert.That(published.Z, Is.GreaterThan(atDelivery.CommittedFlight.Z));
                Assert.That(next.Skill.Published.Flight, Is.Not.Null);
                Assert.That(next.Skill.Published.Flight.Z, Is.GreaterThan(published.Z));
            }
            else
            {
                Assert.That(atDelivery.Skill.OldPrediction.Flight, Is.Not.Null);
                Assert.That(atDelivery.CommittedFlight, Is.Null);
                Assert.That(atDelivery.Skill.Published.Flight, Is.Null);
                Assert.That(next.Skill.Published.Flight, Is.Null);
            }
        }

        [Test]
        public void StateSyncShowcases_DoNotGenerateRetiredIsolatedMotionRecipe()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => MobaStateSyncClientReplay.CaptureSkill(SkillReplayCase.BattleCastMoveWindup));
        }

        [Test]
        public void FormalStateSyncReplay_HostRejectsPublishedLuxQBeforeReleaseAndKeepsTurn()
        {
            var capture = BattleScenarioEditorIntegration.CaptureStateSyncSkillReplay;
            Assert.That(capture, Is.Not.Null);
            var json = capture(SkillReplayCase.BattleCastMoveRejectBeforeRelease).Serialize();
            var optedIn = MobaStateSyncClientReplay.CaptureSkill(SkillReplayCase.BattleCastMoveRejectBeforeRelease,
                inspectInFlightHud: null, reuseCandidateConfigDescriptions: true);
            Assert.That(optedIn.Serialize(), Is.EqualTo(json), "显式候选装配优化不得改变权威与预测轨的录制内容。");
            var replay = LocalStateSyncReplay.Parse(json);
            var skill = replay.SkillDelivery;
            Assert.That(replay.ActorModelId, Is.EqualTo(3007));
            Assert.That(skill.FormalBattleCandidate && skill.FormalMovement && !skill.FormalWindup, Is.True);
            Assert.That(skill.AnchorTick, Is.EqualTo(3));
            Assert.That(skill.InputTick, Is.EqualTo(5));
            Assert.That(skill.DeliveryTick, Is.EqualTo(7));
            Assert.That(skill.TerminalThroughSequence, Is.EqualTo(2));
            Assert.That(skill.PendingSequence, Is.EqualTo(3));
            Assert.That(skill.ReplayedSequence, Is.EqualTo(3));

            var delivered = replay.Checkpoints.Single(point => point.DeliveryTick == 7);
            var anchor = replay.Checkpoints.Single(point => point.DeliveryTick == 3);
            var next = replay.Checkpoints.Single(point => point.DeliveryTick == 8);
            Assert.That(delivered.AppliedTick, Is.EqualTo(3));
            Assert.That(delivered.Skill.OldPrediction.CastElapsedMs, Is.InRange(0, 249));
            Assert.That(delivered.Skill.OldPrediction.ManaRaw, Is.LessThan(delivered.Skill.Published.ManaRaw));
            Assert.That(delivered.Skill.OldPrediction.PrimaryCooldownEndMs, Is.GreaterThan(0));
            Assert.That(delivered.Skill.Published.PrimaryCooldownEndMs, Is.Zero);
            Assert.That(delivered.Skill.Published.CastElapsedMs, Is.Null);
            Assert.That(skill.Steps.Select(step => step.Tick), Is.EqualTo(Enumerable.Range(4, 4)));
            Assert.That(skill.Steps[0].State.PositionX, Is.GreaterThan(anchor.Skill.Authority.PositionX));
            Assert.That(skill.Steps[1].State.PositionX, Is.EqualTo(skill.Steps[0].State.PositionX));
            Assert.That(skill.Steps[1].State.PositionZ, Is.GreaterThan(skill.Steps[0].State.PositionZ));
            foreach (var step in skill.Steps)
                Assert.That(step.State.Matches(replay.Checkpoints.Single(point => point.DeliveryTick == step.Tick).Skill.Authority), Is.True);
            Assert.That(next.AppliedTick, Is.EqualTo(3));
            Assert.That(next.Skill.Published.Matches(next.Skill.Authority), Is.True);
            Assert.That(next.Skill.Published.PositionZ, Is.GreaterThan(delivered.Skill.Published.PositionZ));

            var preview = replay.BuildPreviewTimeline(direct: true);
            var deliveryFrames = preview.Frames.Where(frame => frame.Point.DeliveryTick == 7).ToArray();
            Assert.That(deliveryFrames.Select(frame => frame.Phase), Is.EqualTo(new[]
                { LocalStateSyncReplay.FramePhase.BeforePublication, LocalStateSyncReplay.FramePhase.Checkpoint }));
            var continued = preview.Frames.Single(frame => frame.Point.DeliveryTick == 8);
            Assert.That(deliveryFrames.Select(frame => frame.PredictionProjectionTick).Append(continued.PredictionProjectionTick),
                Is.EqualTo(new[] { 7, 7, 8 }));
            Assert.That(deliveryFrames.Select(frame => frame.AuthorityProjectionTick).Append(continued.AuthorityProjectionTick),
                Is.EqualTo(new[] { 1, 3, 3 }));
            Assert.That(deliveryFrames[0].PredictionPose, Is.SameAs(delivered.Skill.OldPrediction.Pose));
            Assert.That(deliveryFrames[1].PredictionPose, Is.SameAs(delivered.Skill.Published.Pose));
            Assert.That(deliveryFrames[1].AuthorityProjectionPose, Is.SameAs(delivered.AuthorityPose));
            Assert.That(continued.AuthorityProjectionPose.Z, Is.EqualTo(deliveryFrames[1].AuthorityProjectionPose.Z));
            Assert.That(continued.PredictionPose.Z, Is.GreaterThan(deliveryFrames[1].PredictionPose.Z));
            Assert.That(continued.PredictionCastElapsedMs, Is.Null);
        }

        [Test]
        public void FormalStateSyncPreview_DefaultsToPlaybackOfCommittedAndPublishedPoses()
        {
            var replay = LocalStateSyncReplay.Parse(BattleScenarioEditorIntegration.CaptureStateSyncSkillReplay(
                SkillReplayCase.BattleCastMoveRejectBeforeRelease).Serialize());
            Assert.That(replay.ActorModelId, Is.EqualTo(3007));
            var preview = replay.BuildTimeline(inspectSteps: false);
            Assert.That(preview.Frames.Count, Is.EqualTo(replay.Checkpoints.Length + 1));
            Assert.That(preview.Frames.All(frame => frame.AuthorityProjectionPose != null && frame.PredictionPose != null), Is.True);
            var tick = replay.SkillDelivery.DeliveryTick;
            var delivery = preview.Frames.Where(frame => frame.Point.DeliveryTick == tick).ToArray();
            Assert.That(delivery.Select(frame => frame.Phase), Is.EqualTo(new[]
                { LocalStateSyncReplay.FramePhase.BeforePublication, LocalStateSyncReplay.FramePhase.Checkpoint }));
            Assert.That(delivery[0].PredictionPose, Is.SameAs(delivery[0].Point.Skill.OldPrediction.Pose));
            Assert.That(delivery[0].AuthorityProjectionPose,
                Is.SameAs(replay.Checkpoints.Single(point => point.DeliveryTick == tick - 1).AuthorityPose));
            Assert.That(delivery[1].PredictionPose, Is.SameAs(delivery[1].Point.Skill.Published.Pose));
            Assert.That(delivery[1].Point.Skill.Published.Matches(delivery[0].Point.Skill.OldPrediction), Is.False);
            var anchor = replay.Checkpoints.Single(point => point.DeliveryTick == replay.SkillDelivery.AnchorTick).Skill.Authority.Pose;
            Assert.That(delivery[1].AuthorityProjectionPose.X, Is.EqualTo(anchor.X));
            Assert.That(delivery[1].AuthorityProjectionPose.Z, Is.EqualTo(anchor.Z));
            Assert.That(delivery[1].AuthorityProjectionPose.Matches(delivery[1].Point.Skill.Authority.Pose), Is.False);
            Assert.That(preview.Frames.Last().AuthorityProjectionPose.Matches(delivery[1].AuthorityProjectionPose), Is.True);
            var diagnostic = replay.BuildPreviewTimeline(direct: false);
            Assert.That(diagnostic.Frames.Count(frame => frame.Phase == LocalStateSyncReplay.FramePhase.ReplayTick),
                Is.EqualTo(replay.SkillDelivery.Steps.Length));

            var window = ScriptableObject.CreateInstance<BattleScenarioLocalReplayWindow>();
            try
            {
                window.SetAcceptance(replay, "本地测试", autoPreview: true);
                Assert.That(window.IsAutoPlayingPreview, Is.True);
                window.SetAcceptance(replay, "导入检查");
                Assert.That(window.IsAutoPlayingPreview, Is.False);
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        private static SkillInputEvent LocalCastPress(int tick, long sequence) =>
            new SkillInputEvent(1, SkillInputPhase.Press, targetFrame: tick, inputSequence: sequence);

        [Test]
        public void FormalStateSyncReplay_HostRestartsJinxWindupFromRoster()
        {
            var replay = MobaStateSyncClientReplay.CaptureSkill(SkillReplayCase.BattleCastRetryWindup);
            var skill = replay.SkillDelivery;
            var delivered = replay.Checkpoints.Single(point => point.DeliveryTick == skill.DeliveryTick);
            var continued = replay.Checkpoints.Single(point => point.DeliveryTick == skill.DeliveryTick + 1);
            Assert.That(replay.Checkpoints[0].AppliedTick, Is.EqualTo(1));
            Assert.That(delivered.AppliedTick, Is.EqualTo(skill.AnchorTick));
            Assert.That(continued.AppliedTick, Is.EqualTo(skill.AnchorTick));
            Assert.That(skill.ReplayedSequence, Is.EqualTo(skill.PendingSequence));
            Assert.That(delivered.Skill.Published.CastElapsedMs, Is.LessThan(delivered.Skill.OldPrediction.CastElapsedMs));
            Assert.That(continued.Skill.Published.CastElapsedMs, Is.GreaterThan(delivered.Skill.Published.CastElapsedMs));
        }

        private sealed class ProbeCastWorld : ILocalStateSyncCastWorld<int, int>
        {
            private readonly int _failTick;
            private int _state;
            internal ProbeCastWorld(int failTick) => _failTick = failTick;
            internal int PressedTick { get; private set; }
            internal bool Disposed { get; private set; }
            public void Restore(int anchor) => _state = anchor;
            public bool TryStep(int tick, SkillInputEvent? input, out string rejection)
            {
                rejection = null;
                if (input.HasValue)
                {
                    PressedTick = tick;
                    _state -= 10;
                }
                return tick != _failTick;
            }
            public int Read() => _state;
            public void Dispose() => Disposed = true;
        }

        [Test]
        public void StateSyncShowcases_ListOnlyFormalBattleCandidates()
        {
            Assert.That(BattleScenarioEditorIntegration.CaptureStateSyncSkillReplay, Is.Not.Null);
            var showcases = BattleScenarioWindow.StateSyncShowcases;
            Assert.That(showcases.Select(sample => sample.Recipe), Is.EquivalentTo(new[]
            {
                SkillReplayCase.BattleCastMoveRejectBeforeRelease,
                SkillReplayCase.BattleCastConfirmed, SkillReplayCase.BattleCastRejected,
                SkillReplayCase.BattleFlightRestore, SkillReplayCase.BattleFlightReplay, SkillReplayCase.BattleFlightReject,
                SkillReplayCase.BattleCastRetryWindup, SkillReplayCase.BattleFlightMatch, SkillReplayCase.BattleFlightRestoreAfterExpiry,
                SkillReplayCase.BattleSkillMotionMatch, SkillReplayCase.BattleSkillMotionReject, SkillReplayCase.BattleCastDeniedByOpponent,
                SkillReplayCase.RemoteDirectionMatch, SkillReplayCase.RemoteDirectionReverse,
                SkillReplayCase.RosterReplacement, SkillReplayCase.RosterReplacementMissingProof, SkillReplayCase.FixedRosterFlight,
                SkillReplayCase.FirstHitMatch, SkillReplayCase.FirstHitCorrection,
            }));
            Assert.That(showcases.Select(sample => sample.Label), Is.Unique);
            Assert.That(showcases.Take(16).Select(sample => sample.Hint), Is.Unique);
            Assert.That(showcases.Take(16).All(sample => !string.IsNullOrWhiteSpace(sample.Hint)), Is.True);
            Assert.That(showcases.Skip(16).All(sample => sample.Hint == null), Is.True);
            Assert.That(showcases.Where(sample => !sample.Label.Contains("/")).Select(sample => sample.Recipe), Is.EqualTo(new[]
            {
                SkillReplayCase.BattleCastMoveRejectBeforeRelease, SkillReplayCase.BattleFlightMatch, SkillReplayCase.BattleFlightRestore,
                SkillReplayCase.BattleFlightReject, SkillReplayCase.BattleFlightRestoreAfterExpiry, SkillReplayCase.BattleCastRetryWindup,
                SkillReplayCase.BattleSkillMotionMatch, SkillReplayCase.BattleSkillMotionReject, SkillReplayCase.BattleCastDeniedByOpponent,
                SkillReplayCase.RemoteDirectionMatch, SkillReplayCase.RemoteDirectionReverse,
                SkillReplayCase.RosterReplacement, SkillReplayCase.RosterReplacementMissingProof, SkillReplayCase.FixedRosterFlight,
                SkillReplayCase.FirstHitMatch, SkillReplayCase.FirstHitCorrection,
            }));
        }

        /// <summary>
        /// 从菜单录制入口验收首命中两种结局；自动回放只能切到追平后的预测帧。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void FormalStateSyncFirstHit_CommitsDamageOnlyFromAuthorityAndPublishesAtHead(bool corrected)
        {
            var recipe = corrected ? SkillReplayCase.FirstHitCorrection : SkillReplayCase.FirstHitMatch;
            var replay = BattleScenarioEditorIntegration.CaptureStateSyncSkillReplay(recipe);
            var track = replay.SkillDelivery;
            var atDelivery = replay.Checkpoints.Single(point => point.DeliveryTick == track.DeliveryTick);
            var next = replay.Checkpoints.Single(point => point.DeliveryTick == track.DeliveryTick + 1);
            Assert.That(track.TerminalThroughSequence, Is.EqualTo(1));
            Assert.That(track.PendingSequence, Is.Zero);
            Assert.That(track.Steps.All(step => !step.InputSequence.HasValue), Is.True);
            Assert.That(atDelivery.AppliedTick, Is.EqualTo(track.AnchorTick));
            Assert.That(next.AppliedTick, Is.EqualTo(track.AnchorTick));
            Assert.That(atDelivery.Skill.OldPrediction.Flight, Is.Null);
            Assert.That(atDelivery.Skill.Published.Matches(atDelivery.Skill.Authority), Is.True);
            Assert.That(next.Skill.Published.Matches(next.Skill.Authority), Is.True);
            var timeline = replay.BuildPreviewTimeline(direct: true);
            var deliveryFrames = timeline.Frames.Where(frame => frame.Point.DeliveryTick == track.DeliveryTick).ToArray();
            Assert.That(deliveryFrames.Select(frame => frame.Phase), Is.EqualTo(new[]
            {
                LocalStateSyncReplay.FramePhase.BeforePublication, LocalStateSyncReplay.FramePhase.Checkpoint,
            }));
            var shown = deliveryFrames.Last();
            Assert.That(shown.PredictionProjectionTick, Is.EqualTo(track.DeliveryTick));
            Assert.That(shown.AuthorityProjectionTick, Is.EqualTo(track.AnchorTick));
            if (corrected)
            {
                Assert.That(shown.FlightPrediction.ActorId, Is.EqualTo(shown.FlightAuthority.ActorId));
                Assert.That(shown.FlightPrediction.Z, Is.GreaterThan(shown.FlightAuthority.Z));
                Assert.That(next.Skill.Published.Flight.Z, Is.GreaterThan(shown.FlightPrediction.Z));
                Assert.That(track.AdditionalDeliveries, Is.Null);
            }
            else
            {
                Assert.That(shown.FlightPrediction, Is.Null);
                Assert.That(atDelivery.Skill.Published.Matches(atDelivery.Skill.OldPrediction), Is.True);
                Assert.That(track.AdditionalDeliveries.Single().AnchorTick, Is.EqualTo(replay.Checkpoints.Last().DeliveryTick));
            }
            Assert.That(replay.Checkpoints.Count(point => point.Command.StartsWith("权威确认伤害", StringComparison.Ordinal)),
                Is.EqualTo(corrected ? 0 : 1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RosterReplacementShowcase_RecordsOnlyCommittedAndPublishedWorlds(bool missingProof)
        {
            var replay = MobaStateSyncClientReplay.CaptureSkill(missingProof ? SkillReplayCase.RosterReplacementMissingProof :
                SkillReplayCase.RosterReplacement);
            var before = replay.Checkpoints.Single(point => point.DeliveryTick == 13);
            var delivery = replay.Checkpoints.Single(point => point.DeliveryTick == 14);
            var next = replay.Checkpoints.Single(point => point.DeliveryTick == 15);
            var retry = replay.Checkpoints.Single(point => point.DeliveryTick == 20);
            Assert.That(replay.DualWorldPoseTrack, Is.True);
            Assert.That(delivery.AppliedTick, Is.EqualTo(12));
            Assert.That(delivery.AuthorityPose.Z, Is.Not.EqualTo(before.AuthorityPose.Z));
            Assert.That(delivery.PredictionWaiting, Is.EqualTo(missingProof));
            Assert.That(next.PredictionWaiting, Is.EqualTo(missingProof));
            Assert.That(retry.PredictionWaiting, Is.False);
            Assert.That(retry.PredictionPose, Is.Not.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RosterReplacementShowcase_RendersTheAuthorityAndOnlyPublishedPrediction(bool missingProof)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("正式模型截图需要 Unity 图形设备。");

            var replay = MobaStateSyncClientReplay.CaptureSkill(missingProof ? SkillReplayCase.RosterReplacementMissingProof :
                SkillReplayCase.RosterReplacement);
            var frames = replay.BuildPreviewTimeline(direct: true).Frames;
            using var leftRenderer = BattleActorReplayPreview.Create(replay.ActorModelId.Value);
            using var rightRenderer = BattleActorReplayPreview.Create(replay.ActorModelId.Value);
            Assert.That(leftRenderer, Is.Not.Null);
            Assert.That(rightRenderer, Is.Not.Null);
            using var authority = new ActorPoseProjectionProbe();
            using var client = new ActorPoseProjectionProbe();
            var start = frames[0].RecordedAuthorityPose;
            var bounds = new Bounds(new Vector3(start.X, start.Y, start.Z), Vector3.zero);
            foreach (var frame in frames)
            {
                var pose = frame.RecordedAuthorityPose;
                bounds.Encapsulate(new Vector3(pose.X, pose.Y, pose.Z));
            }
            var rect = new Rect(0, 0, 320, 270);
            var output = Environment.GetEnvironmentVariable("ABILITYKIT_STATE_REPLAY_ARTIFACTS");
            var variant = missingProof ? "07b" : "07a";
            foreach (var frame in frames.Where(frame => frame.Point.DeliveryTick is 13 or 14 or 15 or 20))
            {
                var tick = frame.Point.DeliveryTick;
                BattleScenarioLocalReplayWindow.DrawSplitTracks(authority, client, rect, rect, bounds, replay, frame);
                Assert.That(authority.AuthorityPose.HasValue, Is.True);
                Assert.That(client.PredictionPose.HasValue, Is.EqualTo(!missingProof || tick is 13 or 20));
                Texture2D left = null, right = null, pair = null;
                try
                {
                    left = leftRenderer.RenderStatic(rect, bounds, authority.AuthorityPose, null);
                    right = rightRenderer.RenderStatic(rect, bounds, null, client.PredictionPose);
                    Assert.That(left, Is.Not.Null);
                    Assert.That(right, Is.Not.Null);
                    var leftPixels = left.GetPixels32();
                    var rightPixels = right.GetPixels32();
                    Assert.That(leftPixels.Distinct().Count(), Is.GreaterThan(24));
                    if (client.PredictionPose.HasValue) Assert.That(rightPixels.Distinct().Count(), Is.GreaterThan(24));
                    Assert.That(leftPixels.SequenceEqual(rightPixels), Is.False);
                    if (string.IsNullOrWhiteSpace(output) || !Directory.Exists(output)) continue;
                    pair = new Texture2D(left.width + right.width, left.height, TextureFormat.RGBA32, false);
                    pair.SetPixels32(0, 0, left.width, left.height, leftPixels);
                    pair.SetPixels32(left.width, 0, right.width, right.height, rightPixels);
                    pair.Apply();
                    File.WriteAllBytes(Path.Combine(output, $"{variant}-tick-{tick}.png"), pair.EncodeToPNG());
                }
                finally
                {
                    if (left != null) UnityEngine.Object.DestroyImmediate(left);
                    if (right != null) UnityEngine.Object.DestroyImmediate(right);
                    if (pair != null) UnityEngine.Object.DestroyImmediate(pair);
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RemoteDirectionShowcase_PublishesCurrentTickAndFallsBackWhenStale(bool reverse)
        {
            var captured = MobaStateSyncClientReplay.CaptureSkill(reverse ? SkillReplayCase.RemoteDirectionReverse :
                SkillReplayCase.RemoteDirectionMatch);
            var replay = LocalStateSyncReplay.Parse(captured.Serialize());
            var frames = replay.BuildPreviewTimeline(direct: true).Frames;
            Assert.That(replay.DualWorldPoseTrack, Is.True);
            Assert.That(frames.Select(frame => frame.PredictionProjectionTick), Is.EqualTo(Enumerable.Range(1, 8)));
            Assert.That(frames[2].PredictionPose.Matches(frames[2].RecordedAuthorityPose), Is.EqualTo(!reverse));
            Assert.That(frames[3].PredictionPose.Matches(frames[3].RecordedAuthorityPose), Is.True);
            Assert.That(frames[3].AuthorityProjectionTick, Is.EqualTo(2));
            var delta = frames[4].PredictionPose.Z - frames[3].PredictionPose.Z;
            Assert.That(reverse ? -delta : delta, Is.GreaterThan(0));
            Assert.That(frames[5].PredictionPose, Is.Null);
            Assert.That(frames[6].PredictionPose, Is.Null);
            Assert.That(frames[7].PredictionPose.Matches(frames[7].RecordedAuthorityPose), Is.True);
            Assert.That(frames[7].RecordedAuthorityPose.Matches(frames[6].RecordedAuthorityPose), Is.True);

            using var authority = new ActorPoseProjectionProbe();
            using var client = new ActorPoseProjectionProbe();
            foreach (var timeline in new[] { frames, replay.BuildPreviewTimeline(direct: false).Frames })
            foreach (var frame in timeline)
            {
                BattleScenarioLocalReplayWindow.DrawSplitTracks(authority, client, default, default, default, replay, frame);
                Assert.That(authority.AuthorityPose?.position, Is.EqualTo(ToPosition(frame.RecordedAuthorityPose)));
                Assert.That(client.PredictionPose?.position, Is.EqualTo(ToPosition(frame.PredictionPose)));
                Assert.That(authority.PredictionPose, Is.Null);
                Assert.That(client.AuthorityPose, Is.Null);
            }

            static Vector3? ToPosition(LocalStateSyncReplay.ActorPose pose) =>
                pose == null ? (Vector3?)null : new Vector3(pose.X, pose.Y, pose.Z);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RemoteDirectionShowcase_RendersFormalActorOnBothTracks(bool reverse)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("正式模型截图需要 Unity 图形设备。");

            var replay = MobaStateSyncClientReplay.CaptureSkill(reverse ? SkillReplayCase.RemoteDirectionReverse :
                SkillReplayCase.RemoteDirectionMatch);
            var frames = replay.BuildPreviewTimeline(direct: true).Frames;
            using var leftRenderer = BattleActorReplayPreview.Create(replay.ActorModelId.Value);
            using var rightRenderer = BattleActorReplayPreview.Create(replay.ActorModelId.Value);
            Assert.That(leftRenderer, Is.Not.Null);
            Assert.That(rightRenderer, Is.Not.Null);
            using var authority = new ActorPoseProjectionProbe();
            using var client = new ActorPoseProjectionProbe();
            var first = frames[0].RecordedAuthorityPose;
            var bounds = new Bounds(new Vector3(first.X, first.Y, first.Z), Vector3.zero);
            foreach (var frame in frames)
            {
                var reference = frame.RecordedAuthorityPose;
                bounds.Encapsulate(new Vector3(reference.X, reference.Y, reference.Z));
                if (frame.PredictionPose is { } prediction)
                    bounds.Encapsulate(new Vector3(prediction.X, prediction.Y, prediction.Z));
            }

            var rect = new Rect(0, 0, 320, 270);
            var output = Environment.GetEnvironmentVariable("ABILITYKIT_STATE_REPLAY_ARTIFACTS");
            var variant = reverse ? "06b" : "06a";
            foreach (var frame in frames.Skip(2).Take(4))
            {
                BattleScenarioLocalReplayWindow.DrawSplitTracks(authority, client, rect, rect, bounds, replay, frame);
                Texture2D left = null, right = null, pair = null;
                try
                {
                    left = leftRenderer.RenderStatic(rect, bounds, authority.AuthorityPose, null);
                    right = rightRenderer.RenderStatic(rect, bounds, null, client.PredictionPose);
                    Assert.That(left, Is.Not.Null);
                    Assert.That(right, Is.Not.Null);
                    var leftPixels = left.GetPixels32();
                    var rightPixels = right.GetPixels32();
                    Assert.That(leftPixels.Distinct().Count(), Is.GreaterThan(24), "暗色权威角色不能是空图。");
                    if (client.PredictionPose.HasValue)
                        Assert.That(rightPixels.Distinct().Count(), Is.GreaterThan(24), "原色预测角色不能是空图。");
                    Assert.That(leftPixels.SequenceEqual(rightPixels), Is.False);

                    if (string.IsNullOrWhiteSpace(output) || !Directory.Exists(output)) continue;
                    pair = new Texture2D(left.width + right.width, left.height, TextureFormat.RGBA32, false);
                    pair.SetPixels32(0, 0, left.width, left.height, leftPixels);
                    pair.SetPixels32(left.width, 0, right.width, right.height, rightPixels);
                    pair.Apply();
                    File.WriteAllBytes(Path.Combine(output, $"{variant}-tick-{frame.Point.DeliveryTick}.png"), pair.EncodeToPNG());
                }
                finally
                {
                    if (left != null) UnityEngine.Object.DestroyImmediate(left);
                    if (right != null) UnityEngine.Object.DestroyImmediate(right);
                    if (pair != null) UnityEngine.Object.DestroyImmediate(pair);
                }
            }
        }

        private sealed class ActorPoseProjectionProbe : IActorReplayPreview
        {
            internal Pose? AuthorityPose, PredictionPose;

            public void Draw(Rect rect, Bounds bounds, Pose? authority, Pose? prediction)
            {
                AuthorityPose = authority;
                PredictionPose = prediction;
            }

            public void Dispose() { }
        }

        [Test]
        public void StateSyncOpponentCastDenial_SamplesAnnieWAndNeutralOnTheSameTick()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("3D 预览验收需要 Unity 图形设备。");

            var replay = MobaStateSyncClientReplay.CaptureSkill(SkillReplayCase.BattleCastDeniedByOpponent);
            var skill = replay.SkillDelivery;
            var frames = replay.BuildPreviewTimeline(direct: true).Frames
                .Where(frame => frame.Point.DeliveryTick == skill.DeliveryTick).ToArray();
            Assert.That(frames.Length, Is.EqualTo(2));
            Assert.That(frames[0].PredictionCastElapsedMs, Is.Not.Null);
            Assert.That(frames[1].PredictionCastElapsedMs, Is.Null);
            using var preview = BattleActorReplayPreview.Create(replay.ActorModelId.Value);
            Assert.That(preview, Is.Not.Null);
            var recordedPose = frames[1].PredictionPose;
            var pose = new Pose(new Vector3(recordedPose.X, recordedPose.Y, recordedPose.Z),
                new Quaternion(recordedPose.Qx, recordedPose.Qy, recordedPose.Qz, recordedPose.Qw));
            var bounds = new Bounds(pose.position, Vector3.one);
            var rect = new Rect(0, 0, 640, 360);
            Texture2D windup = null, neutral = null;
            try
            {
                var animator = preview.PredictionModel.GetComponentInChildren<Animator>(true);
                Assert.That(preview.SetPredictedCast(skill.PreviewCastSkillId.Value, frames[0].PredictionCastElapsedMs), Is.True,
                    "正式 W 动作绑定应能在同 Tick 的旧预测上取样。");
                Assert.That(animator.GetCurrentAnimatorStateInfo(0).shortNameHash,
                    Is.EqualTo(Animator.StringToHash("Void_Annie_Model_SpellW")));
                windup = preview.RenderStatic(rect, bounds, null, pose);
                Assert.That(preview.SetPredictedCast(skill.PreviewCastSkillId.Value, frames[1].PredictionCastElapsedMs), Is.True);
                neutral = preview.RenderStatic(rect, bounds, null, pose);
                Assert.That(windup, Is.Not.Null);
                Assert.That(neutral, Is.Not.Null);
                Assert.That(neutral.GetPixels32().Distinct().Count(), Is.GreaterThan(24));
                Assert.That(windup.GetPixels32().Zip(neutral.GetPixels32(), (left, right) => !left.Equals(right))
                    .Count(changed => changed), Is.GreaterThan(100), "固定根姿态，验证正式 W 和中立动作的差异。");
                var output = Environment.GetEnvironmentVariable("ABILITYKIT_STATE_REPLAY_ARTIFACTS");
                if (!string.IsNullOrWhiteSpace(output) && Directory.Exists(output))
                {
                    File.WriteAllBytes(Path.Combine(output, "annie-w-before-publication.png"), windup.EncodeToPNG());
                    File.WriteAllBytes(Path.Combine(output, "annie-w-after-publication.png"), neutral.EncodeToPNG());
                }
            }
            finally
            {
                if (windup != null) UnityEngine.Object.DestroyImmediate(windup);
                if (neutral != null) UnityEngine.Object.DestroyImmediate(neutral);
            }
        }

        [TestCase(0, 3007)]
        [TestCase(1, 3003)]
        [TestCase(2, 3003)]
        [TestCase(3, 3003)]
        [TestCase(4, 3003)]
        [TestCase(5, 3002)]
        [TestCase(6, 3005)]
        [TestCase(7, 3005)]
        [TestCase(8, 3003)]
        public void StateSyncShowcases_RecommendedRecipeAutoPlaysWithItsOwnModel(int index, int modelId)
        {
            var sample = BattleScenarioWindow.StateSyncShowcases[index];
            var scenario = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            BattleScenarioLocalReplayWindow window = null;
            try
            {
                window = scenario.OpenStateSyncShowcase(index);
                Assert.That(window, Is.Not.Null);
                Assert.That(window.IsPreparingShowcase, Is.True);
                Assert.That(window.LoadedAcceptance, Is.Null);
                Assert.That(window.IsAutoPlayingPreview, Is.False);
                for (var step = 0; step < 64 && window.IsPreparingShowcase; step++)
                    window.AdvanceShowcasePreparation();
                Assert.That(window.IsPreparingShowcase, Is.False);
                Assert.That(window.ShowcasePreparationMessage, Is.Null);
                Assert.That(window.IsAutoPlayingPreview, Is.True);
                Assert.That(window.ShowcaseHint, Is.EqualTo(sample.Hint));
                var replay = LocalStateSyncReplay.Parse(window.LoadedAcceptance.Serialize());
                Assert.That(replay.ActorModelId, Is.EqualTo(modelId));
                var skill = replay.SkillDelivery;
                var preview = replay.BuildPreviewTimeline(direct: true);
                var displayed = preview.Frames.Where(frame => frame.Point.DeliveryTick == skill.DeliveryTick).ToArray();
                Assert.That(displayed.Select(frame => frame.Phase), Is.EqualTo(new[]
                    { LocalStateSyncReplay.FramePhase.BeforePublication, LocalStateSyncReplay.FramePhase.Checkpoint }));
                Assert.That(displayed.Select(frame => frame.PredictionProjectionTick), Is.All.EqualTo(skill.DeliveryTick));
                Assert.That(displayed[0].AuthorityProjectionTick, Is.LessThan(skill.AnchorTick));
                Assert.That(displayed[1].AuthorityProjectionTick, Is.EqualTo(skill.AnchorTick));
                Assert.That(preview.Frames.Zip(preview.Frames.Skip(1),
                    (previous, next) => next.PredictionProjectionTick >= previous.PredictionProjectionTick), Is.All.True);
                var timeline = replay.BuildPreviewTimeline(direct: false);
                var restored = timeline.Frames.Single(frame => frame.Point.DeliveryTick == skill.DeliveryTick &&
                    frame.Phase == LocalStateSyncReplay.FramePhase.Anchor);
                var published = timeline.Frames.Single(frame => frame.Point.DeliveryTick == skill.DeliveryTick &&
                    frame.Phase == LocalStateSyncReplay.FramePhase.Checkpoint);
                Assert.That(published.AuthorityProjectionTick, Is.EqualTo(skill.AnchorTick));
                Assert.That(published.PredictionProjectionTick, Is.EqualTo(skill.DeliveryTick));
                switch (sample.Recipe)
                {
                    case SkillReplayCase.BattleCastDeniedByOpponent:
                    {
                        Assert.That(skill.FirstInputTick, Is.LessThan(skill.AnchorTick));
                        Assert.That(skill.GetAuthorityDeliveries().Single().PendingCount, Is.Zero);
                        Assert.That(skill.TerminalThroughSequence, Is.EqualTo(1));
                        Assert.That(skill.Steps.All(step => !step.InputSequence.HasValue && step.InputRejection == null), Is.True);
                        Assert.That(displayed[0].PredictionCastElapsedMs, Is.Not.Null);
                        Assert.That(displayed[1].PredictionCastElapsedMs, Is.Null);
                        Assert.That(restored.PredictionProjectionTick, Is.EqualTo(skill.AnchorTick));
                        Assert.That(restored.PredictionCastElapsedMs, Is.Null);
                        var next = replay.Checkpoints.Single(point => point.DeliveryTick == skill.DeliveryTick + 1);
                        Assert.That(next.Skill.Published.Matches(next.Skill.Authority), Is.True);
                        break;
                    }
                    case SkillReplayCase.BattleSkillMotionMatch:
                    case SkillReplayCase.BattleSkillMotionReject:
                    {
                        var rejected = sample.Recipe == SkillReplayCase.BattleSkillMotionReject;
                        var current = published.Point.Skill.Published;
                        var old = published.Point.Skill.OldPrediction;
                        var next = preview.Frames.Single(frame => frame.Point.DeliveryTick == skill.DeliveryTick + 1);
                        Assert.That(skill.FormalSkillMotion && !skill.FormalMovement, Is.True);
                        Assert.That(skill.TerminalThroughSequence, Is.EqualTo(rejected ? 1 : 0));
                        Assert.That(skill.ReplayedSequence, Is.EqualTo(rejected ? 2 : 1));
                        Assert.That(old.Matches(current), Is.EqualTo(!rejected));
                        Assert.That(current.Matches(published.Point.Skill.Authority), Is.True);
                        Assert.That(displayed[0].PredictionPose.Matches(displayed[1].PredictionPose), Is.EqualTo(!rejected));
                        Assert.That(restored.PredictionPose.Matches(displayed[1].RecordedAuthorityPose), Is.True);
                        Assert.That(displayed[1].PredictionPose.Matches(displayed[1].RecordedAuthorityPose), Is.False);
                        Assert.That(next.RecordedAuthorityPose.Matches(displayed[1].RecordedAuthorityPose), Is.False);
                        var played = new List<LocalStateSyncReplay.Frame>();
                        for (var cursor = 0; cursor < preview.Frames.Count;
                             cursor = BattleScenarioLocalReplayWindow.NextPlaybackIndex(preview, cursor, publishedOnly: true))
                            played.Add(preview.Frames[cursor]);
                        Assert.That(played.Select(frame => frame.Phase), Is.All.EqualTo(LocalStateSyncReplay.FramePhase.Checkpoint));
                        Assert.That(played.Select(frame => frame.PredictionProjectionTick),
                            Is.EqualTo(replay.Checkpoints.Select(point => point.DeliveryTick)));
                        var showcase = new List<LocalStateSyncReplay.Frame>();
                        for (var cursor = 0; cursor < preview.Frames.Count;
                             cursor = BattleScenarioLocalReplayWindow.NextMotionShowcaseIndex(preview, cursor))
                            showcase.Add(preview.Frames[cursor]);
                        Assert.That(showcase.Select(frame => frame.Phase), Is.All.EqualTo(LocalStateSyncReplay.FramePhase.Checkpoint));
                        Assert.That(showcase.Count, Is.LessThan(played.Count));
                        Assert.That(showcase.Any(frame => frame.PredictionProjectionTick == skill.DeliveryTick), Is.True);
                        Assert.That(showcase.Any(frame => frame.PredictionProjectionTick == skill.DeliveryTick + 1), Is.True);
                        foreach (var frame in showcase)
                        {
                            var committed = replay.Checkpoints[frame.AuthorityProjectionTick];
                            Assert.That(frame.AuthorityProjectionTick, Is.EqualTo(frame.Point.AppliedTick));
                            Assert.That(frame.RecordedAuthorityPose, Is.SameAs(frame.Point.AuthorityPose));
                            Assert.That(frame.RecordedAuthorityPose.Matches(committed.Skill.Authority.Pose), Is.True);
                        }
                        var lead = showcase.Single(frame => frame.PredictionProjectionTick == skill.FirstInputTick + 2);
                        Assert.That(lead.PredictionPose.Matches(lead.RecordedAuthorityPose), Is.False);
                        Assert.That(showcase.Where(frame => frame.Point.DeliveryTick < skill.DeliveryTick).All(frame =>
                            frame.AuthorityProjectionTick == displayed[0].AuthorityProjectionTick &&
                            frame.RecordedAuthorityPose.Matches(displayed[0].RecordedAuthorityPose)), Is.True);
                        var motionTail = showcase.Where(frame => frame.PredictionProjectionTick > skill.DeliveryTick &&
                            frame.PredictionProjectionTick <= skill.DeliveryTick + 8).ToArray();
                        Assert.That(motionTail.Select(frame => frame.PredictionProjectionTick),
                            Is.EqualTo(Enumerable.Range(skill.DeliveryTick + 1, 8)));
                        Assert.That(motionTail.All(frame => frame.AuthorityProjectionTick == next.AuthorityProjectionTick &&
                            frame.RecordedAuthorityPose.Matches(next.RecordedAuthorityPose)), Is.True);
                        Assert.That(next.PredictionPose.Matches(displayed[1].PredictionPose), Is.False);
                        Assert.That(next.Point.Skill.Published.Matches(next.Point.Skill.Authority), Is.True);
                        Assert.That(motionTail.Any(frame => !frame.PredictionPose.Matches(next.PredictionPose)), Is.True);
                        Assert.That(published.Point.Command, Is.EqualTo("迟到的施法前名单截面"));
                        Assert.That(preview.AuthorityDeliveries.Count, Is.EqualTo(3));
                        var moving = preview.AuthorityDeliveries[1];
                        Assert.That(moving.AnchorTick, Is.EqualTo(rejected ? 16 : 7));
                        Assert.That(moving.DeliveryTick, Is.EqualTo(skill.DeliveryTick + 1));
                        Assert.That(next.AuthorityDelivery, Is.SameAs(moving));
                        Assert.That(next.AuthorityProjectionTick, Is.EqualTo(moving.AnchorTick));
                        Assert.That(next.PredictionProjectionTick, Is.EqualTo(moving.DeliveryTick));
                        Assert.That(preview.GetPublicationPair(moving.DeliveryTick).HasValue, Is.False);
                        var final = preview.AuthorityDeliveries[2];
                        Assert.That(final.AnchorTick, Is.EqualTo(430));
                        Assert.That(final.DeliveryTick, Is.EqualTo(434));
                        Assert.That(final.TerminalThroughSequence, Is.EqualTo(rejected ? 2 : 1));
                        Assert.That(final.PendingCount, Is.Zero);
                        Assert.That(final.Steps.Select(step => step.Tick), Is.EqualTo(Enumerable.Range(431, 4)));
                        Assert.That(final.Steps.All(step => step.InputSequence == null && step.InputRejection == null), Is.True);
                        Assert.That(preview.AuthorityDeliveries[0].Steps.Where(step => step.InputSequence != null)
                            .Select(step => step.InputSequence), Is.EqualTo(new[] { (long?)skill.PendingSequence }));
                        Assert.That(played.Where(frame => frame.PredictionProjectionTick >= moving.DeliveryTick &&
                                frame.PredictionProjectionTick < final.DeliveryTick)
                            .Select(frame => frame.AuthorityProjectionTick), Is.All.EqualTo(moving.AnchorTick));
                        var finalFrame = preview.Frames.Single(frame => frame.Point.DeliveryTick == final.DeliveryTick);
                        Assert.That(finalFrame.AuthorityDelivery, Is.SameAs(final));
                        Assert.That(finalFrame.AuthorityProjectionTick, Is.EqualTo(final.AnchorTick));
                        Assert.That(finalFrame.RecordedAuthorityPose.Matches(published.RecordedAuthorityPose), Is.False);
                        Assert.That(finalFrame.PredictionProjectionTick, Is.EqualTo(final.DeliveryTick));
                        Assert.That(finalFrame.Point.Skill.OldPrediction.Matches(finalFrame.Point.Skill.Published), Is.True);
                        Assert.That(played.Last().PredictionProjectionTick, Is.EqualTo(435));
                        Assert.That(played.Last().AuthorityProjectionTick, Is.EqualTo(430));
                        Assert.That(showcase.TakeLast(2).Select(frame => frame.PredictionProjectionTick), Is.EqualTo(new[] { 434, 435 }));
                        var finalDebug = timeline.Frames.Where(frame => frame.Point.DeliveryTick == final.DeliveryTick).ToArray();
                        Assert.That(finalDebug.First().Phase, Is.EqualTo(LocalStateSyncReplay.FramePhase.Anchor));
                        Assert.That(finalDebug.Where(frame => frame.Phase == LocalStateSyncReplay.FramePhase.ReplayTick)
                            .Select(frame => frame.SkillStep.Tick), Is.EqualTo(Enumerable.Range(431, 4)));
                        Assert.That(played.Where(frame => frame.PredictionProjectionTick >= skill.DeliveryTick)
                            .All(frame => frame.Point.Skill.Published.Matches(frame.Point.Skill.Authority)), Is.True);
                        Assert.That(timeline.Frames.Any(frame => frame.Phase == LocalStateSyncReplay.FramePhase.ReplayTick), Is.True);
                        var deltaX = next.PredictionPose.X - published.PredictionPose.X;
                        var deltaZ = next.PredictionPose.Z - published.PredictionPose.Z;
                        Assert.That(rejected ? deltaX : deltaZ, Is.GreaterThan(0.01f));
                        Assert.That(rejected ? deltaZ : deltaX, Is.EqualTo(0f).Within(0.001f));
                        if (rejected)
                        {
                            Assert.That(published.PredictionPose.X, Is.GreaterThan(displayed[0].PredictionPose.X));
                            Assert.That(published.PredictionPose.Z, Is.LessThan(displayed[0].PredictionPose.Z));
                        }
                        break;
                    }
                    case SkillReplayCase.BattleCastMoveRejectBeforeRelease:
                        Assert.That(published.PredictionCastElapsedMs, Is.Null);
                        Assert.That(published.Point.Skill.OldPrediction.CastElapsedMs, Is.Not.Null);
                        break;
                    case SkillReplayCase.BattleFlightReject:
                        Assert.That(displayed[0].FlightPrediction, Is.Not.Null);
                        Assert.That(displayed[1].FlightAuthority, Is.Null);
                        Assert.That(displayed[1].FlightPrediction, Is.Null);
                        Assert.That(preview.Frames.SkipWhile(frame => frame.Phase != LocalStateSyncReplay.FramePhase.BeforePublication)
                            .Skip(1).All(frame => frame.FlightPrediction == null), Is.True);
                        break;
                    case SkillReplayCase.BattleFlightRestoreAfterExpiry:
                    {
                        var earlier = preview.Frames.Last(frame => frame.Point.DeliveryTick < skill.DeliveryTick && frame.FlightPrediction != null);
                        var expired = preview.Frames.Single(frame => frame.Point.DeliveryTick == skill.DeliveryTick - 1);
                        var updated = displayed[1].FlightPrediction;
                        var next = preview.Frames.Single(frame => frame.Point.DeliveryTick == skill.DeliveryTick + 1);
                        Assert.That(expired.FlightPrediction, Is.Null);
                        Assert.That(expired.Point.Skill.Authority.Flight, Is.Not.Null);
                        Assert.That(displayed[0].FlightPrediction, Is.Null);
                        Assert.That(displayed.Select(frame => frame.PredictionProjectionTick).Append(next.PredictionProjectionTick),
                            Is.EqualTo(new[] { 16, 16, 17 }));
                        Assert.That(displayed.Select(frame => frame.AuthorityProjectionTick).Append(next.AuthorityProjectionTick),
                            Is.EqualTo(new[] { 0, 10, 10 }));
                        Assert.That(updated, Is.Not.Null);
                        Assert.That(updated.ActorId, Is.EqualTo(earlier.FlightPrediction.ActorId));
                        Assert.That(updated.EntityVersion, Is.EqualTo(earlier.FlightPrediction.EntityVersion));
                        Assert.That(updated.Matches(displayed[1].Point.Skill.Authority.Flight), Is.True);
                        Assert.That(updated.Z, Is.GreaterThan(displayed[1].FlightAuthority.Z));
                        Assert.That(updated.PreviewAgeTicks, Is.EqualTo(displayed[1].FlightAuthority.PreviewAgeTicks + 6));
                        Assert.That(next.FlightAuthority.Matches(displayed[1].FlightAuthority), Is.True);
                        Assert.That(next.FlightPrediction.PreviewAgeTicks, Is.EqualTo(updated.PreviewAgeTicks + 1));
                        Assert.That(next.FlightPrediction.Z, Is.GreaterThan(updated.Z));
                        Assert.That(preview.Frames.Last().FlightPrediction, Is.Null);
                        Assert.That(preview.Frames.Last().FlightAuthority, Is.Null);
                        break;
                    }
                    case SkillReplayCase.BattleFlightMatch:
                    case SkillReplayCase.BattleFlightRestore:
                    {
                        Assert.That(restored.FlightAuthority, Is.Not.Null);
                        Assert.That(restored.FlightPrediction, Is.SameAs(restored.FlightAuthority));
                        var previous = displayed[0].FlightPrediction;
                        var updated = displayed[1].FlightPrediction;
                        var next = preview.Frames.Single(frame => frame.Point.DeliveryTick == skill.DeliveryTick + 1);
                        Assert.That(displayed[0].FlightAuthority, Is.Null);
                        Assert.That(displayed[1].FlightAuthority, Is.Not.Null);
                        Assert.That(previous, Is.Not.Null);
                        Assert.That(updated, Is.Not.Null);
                        Assert.That(updated.ActorId, Is.EqualTo(previous.ActorId));
                        Assert.That(updated.EntityVersion, Is.EqualTo(previous.EntityVersion));
                        Assert.That(updated.PreviewAgeTicks, Is.Not.Null.And.EqualTo(previous.PreviewAgeTicks));
                        Assert.That(updated.Z, Is.GreaterThan(restored.FlightPrediction.Z));
                        if (sample.Recipe == SkillReplayCase.BattleFlightMatch)
                            Assert.That(updated.Matches(previous), Is.True);
                        else
                            Assert.That(updated.Z, Is.LessThan(previous.Z));
                        Assert.That(next.AuthorityProjectionTick, Is.EqualTo(skill.AnchorTick));
                        Assert.That(next.FlightPrediction.PreviewAgeTicks, Is.EqualTo(updated.PreviewAgeTicks + 1));
                        Assert.That(next.FlightPrediction.Z, Is.GreaterThan(updated.Z));
                        Assert.That(displayed.Sum(frame => BattleScenarioLocalReplayWindow.FlightPreviewHoldSeconds(frame, skill.DeliveryTick)),
                            Is.EqualTo(BattleScenarioLocalReplayWindow.FlightPreviewHoldSeconds(next, skill.DeliveryTick)));
                        break;
                    }
                    case SkillReplayCase.BattleCastRetryWindup:
                        Assert.That(skill.PendingInputDisplay, Is.EqualTo("补按 W"));
                        Assert.That(skill.PreviewCastingPath, Is.EqualTo("life/alive/action/casting.powpow"));
                        var before = timeline.Frames.Single(frame => frame.Phase == LocalStateSyncReplay.FramePhase.BeforePublication);
                        var continued = timeline.Frames.Single(frame => frame.Phase == LocalStateSyncReplay.FramePhase.Checkpoint &&
                            frame.Point.DeliveryTick == skill.DeliveryTick + 1);
                        Assert.That(before.AuthorityProjectionTick, Is.EqualTo(replay.Checkpoints[0].BaselineTick));
                        Assert.That(before.PredictionProjectionTick, Is.EqualTo(skill.DeliveryTick));
                        Assert.That(before.AuthorityProjectionPose, Is.Not.Null);
                        Assert.That(before.PredictionPose, Is.Not.Null);
                        Assert.That(restored.AuthorityProjectionTick, Is.EqualTo(skill.AnchorTick));
                        Assert.That(restored.PredictionProjectionTick, Is.EqualTo(skill.AnchorTick));
                        Assert.That(restored.SharesAnchorPose, Is.True);
                        Assert.That(restored.PredictionCastElapsedMs, Is.Null);
                        var candidates = timeline.Frames.Where(frame => frame.Phase == LocalStateSyncReplay.FramePhase.ReplayTick).ToArray();
                        Assert.That(candidates.Select(frame => frame.PredictionProjectionTick),
                            Is.EqualTo(Enumerable.Range(skill.AnchorTick + 1, skill.DeliveryTick - skill.AnchorTick)));
                        Assert.That(candidates.Select(frame => frame.AuthorityProjectionTick), Is.All.EqualTo(skill.AnchorTick));
                        Assert.That(candidates.First(frame => frame.PredictionCastElapsedMs.HasValue).PredictionProjectionTick,
                            Is.EqualTo(skill.InputTick));
                        Assert.That(skill.ReplayedSequence, Is.EqualTo(skill.PendingSequence));
                        var oldAtInput = replay.Checkpoints.Single(point => point.DeliveryTick == skill.InputTick).Skill.OldPrediction;
                        var replayedAtInput = candidates.Single(frame => frame.PredictionProjectionTick == skill.InputTick);
                        Assert.That(oldAtInput.CastElapsedMs, Is.GreaterThan(replayedAtInput.PredictionCastElapsedMs));
                        Assert.That(published.PredictionCastElapsedMs, Is.LessThan(published.Point.Skill.OldPrediction.CastElapsedMs));
                        Assert.That(continued.AuthorityProjectionTick, Is.EqualTo(skill.AnchorTick));
                        Assert.That(continued.PredictionProjectionTick, Is.EqualTo(skill.DeliveryTick + 1));
                        Assert.That(continued.PredictionCastElapsedMs, Is.GreaterThan(published.PredictionCastElapsedMs));
                        Assert.That(continued.RecordedAuthorityPose.Matches(published.RecordedAuthorityPose), Is.True);
                        break;
                }
            }
            finally
            {
                if (window != null) window.Close();
                UnityEngine.Object.DestroyImmediate(scenario);
            }
        }

        [UnityTest]
        public IEnumerator StateSyncShowcase_PreparesAcrossEditorUpdatesThenPlays()
        {
            var scenario = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            BattleScenarioLocalReplayWindow window = null;
            try
            {
                window = scenario.OpenStateSyncShowcase(7);
                Assert.That(window.IsPreparingShowcase, Is.True);
                Assert.That(window.LoadedAcceptance, Is.Null);
                var waitingUpdates = 0;
                var deadline = EditorApplication.timeSinceStartup + 90;
                while (window.IsPreparingShowcase && EditorApplication.timeSinceStartup < deadline)
                {
                    Assert.That(window.LoadedAcceptance, Is.Null);
                    Assert.That(window.IsAutoPlayingPreview, Is.False);
                    waitingUpdates++;
                    yield return null;
                }
                Assert.That(window.IsPreparingShowcase, Is.False);
                Assert.That(window.ShowcasePreparationMessage, Is.Null);
                Assert.That(waitingUpdates, Is.GreaterThan(1));
                Assert.That(window.IsAutoPlayingPreview, Is.True);
                Assert.That(window.LoadedAcceptance.Variant, Is.EqualTo("gragas-e-rejected"));
            }
            finally
            {
                if (window != null) window.Close();
                UnityEngine.Object.DestroyImmediate(scenario);
            }
        }

        [Test]
        public void StateSyncShowcase_CancelsReplacedOrClosedPreparationAndSurfacesFailure()
        {
            var disposed = 0;
            var resumed = 0;
            BattleScenarioLocalReplayWindow window = null;
            try
            {
                window = BattleScenarioLocalReplayWindow.OpenShowcasePreparation(Record(), "旧样例", null);
                window.AdvanceShowcasePreparation();
                window = BattleScenarioLocalReplayWindow.OpenShowcasePreparation(Record(), "替换样例", null);
                Assert.That(disposed, Is.EqualTo(1));
                Assert.That(resumed, Is.Zero);
                window.AdvanceShowcasePreparation();
                window.AdvanceShowcasePreparation();
                Assert.That(disposed, Is.EqualTo(2));
                Assert.That(resumed, Is.EqualTo(1));
                Assert.That(window.ShowcasePreparationMessage, Does.Contain("fixture failure"));
                Assert.That(window.LoadedAcceptance, Is.Null);
                Assert.That(window.IsAutoPlayingPreview, Is.False);

                window = BattleScenarioLocalReplayWindow.OpenShowcasePreparation(Record(), "关闭样例", null);
                window.AdvanceShowcasePreparation();
                window.Close();
                window = null;
                Assert.That(disposed, Is.EqualTo(3));
                Assert.That(resumed, Is.EqualTo(1));
            }
            finally { if (window != null) window.Close(); }

            IEnumerable<LocalStateSyncReplay> Record()
            {
                try
                {
                    yield return null;
                    resumed++;
                    throw new InvalidOperationException("fixture failure");
                }
                finally { disposed++; }
            }
        }

        [Test]
        public void FormalStateSyncJinxW_RendersRestartedWindup()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("3D 预览验收需要 Unity 图形设备。");

            var replay = MobaStateSyncClientReplay.CaptureSkill(SkillReplayCase.BattleCastRetryWindup);
            var timeline = replay.BuildPreviewTimeline(direct: false);
            var restored = timeline.Frames.Single(frame => frame.Phase == LocalStateSyncReplay.FramePhase.Anchor);
            var published = timeline.Frames.Single(frame => frame.Point.DeliveryTick == replay.SkillDelivery.DeliveryTick &&
                frame.Phase == LocalStateSyncReplay.FramePhase.Checkpoint);
            using var preview = AbilityKit.Game.Flow.BattleActorReplayPreview.Create(replay.ActorModelId.Value);
            Assert.That(preview, Is.Not.Null);
            Assert.That(replay.SkillDelivery.PreviewCastSkillId, Is.EqualTo(30020201));
            var castingPath = replay.SkillDelivery.PreviewCastingPath;
            var recordedPose = published.PredictionPose;
            var pose = new Pose(new Vector3(recordedPose.X, recordedPose.Y, recordedPose.Z),
                new Quaternion(recordedPose.Qx, recordedPose.Qy, recordedPose.Qz, recordedPose.Qw));
            var bounds = new Bounds(pose.position, Vector3.one);
            var rect = new Rect(0, 0, 640, 360);
            Texture2D idle = null, restarted = null, dual = null;
            try
            {
                Assert.That(preview.SetPredictedCast(30020201, restored.PredictionCastElapsedMs, castingPath), Is.True);
                idle = preview.RenderStatic(rect, bounds, null, pose);
                Assert.That(preview.SetPredictedCast(30020201, published.PredictionCastElapsedMs, castingPath), Is.True);
                restarted = preview.RenderStatic(rect, bounds, null, pose);
                Assert.That(idle, Is.Not.Null);
                Assert.That(restarted, Is.Not.Null);
                Assert.That(restarted.GetPixels32().Distinct().Count(), Is.GreaterThan(24));
                Assert.That(idle.GetPixels32().Zip(restarted.GetPixels32(), (left, right) => !left.Equals(right))
                    .Count(changed => changed), Is.GreaterThan(100));

                var authorityPose = published.AuthorityProjectionPose;
                Assert.That(authorityPose, Is.Not.Null);
                var authority = new Pose(new Vector3(authorityPose.X, authorityPose.Y, authorityPose.Z),
                    new Quaternion(authorityPose.Qx, authorityPose.Qy, authorityPose.Qz, authorityPose.Qw));
                bounds.Encapsulate(authority.position);
                dual = preview.RenderStatic(rect, bounds, authority, pose);
                Assert.That(dual, Is.Not.Null);
                Assert.That(dual.GetPixels32().Distinct().Count(), Is.GreaterThan(24));

                var output = Environment.GetEnvironmentVariable("ABILITYKIT_STATE_REPLAY_ARTIFACTS");
                if (!string.IsNullOrWhiteSpace(output) && Directory.Exists(output))
                {
                    File.WriteAllBytes(Path.Combine(output, "jinx-w-restored.png"), idle.EncodeToPNG());
                    File.WriteAllBytes(Path.Combine(output, "jinx-w-restarted.png"), restarted.EncodeToPNG());
                    File.WriteAllBytes(Path.Combine(output, "jinx-w-host-dual-projection.png"), dual.EncodeToPNG());
                }
            }
            finally
            {
                if (idle != null) UnityEngine.Object.DestroyImmediate(idle);
                if (restarted != null) UnityEngine.Object.DestroyImmediate(restarted);
                if (dual != null) UnityEngine.Object.DestroyImmediate(dual);
            }
        }

        [TestCase("confirmed", 0)]
        [TestCase("rejected", 30)]
        public void AnnieSkillReplayAssets_LoadFromTheSampleMenuPath(string variant, int replaySteps)
        {
            var path = "Packages/com.abilitykit.battlescenario/Editor/ReplaySamples/" +
                $"annie-w-e-local-skill.{variant}.statesync-replay.json";
            var text = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
            Assert.That(text, Is.Not.Null);
            var replay = LocalStateSyncReplay.Parse(text.text);
            Assert.That(replay.Variant, Is.EqualTo(variant));
            Assert.That(replay.BuildTimeline().Frames.Count(frame => frame.SkillStep != null), Is.EqualTo(replaySteps));
        }

        [UnityTest]
        public IEnumerator LiveProjectileReplay_ConfirmationReusesHandleUntilNaturalEnd()
        {
            return VerifyLiveProjectileReplay(accepted: true);
        }

        [UnityTest]
        public IEnumerator LiveProjectileReplay_RejectionDestroysOnceAndDoesNotResurrect()
        {
            return VerifyLiveProjectileReplay(accepted: false);
        }

        private static IEnumerator VerifyLiveProjectileReplay(bool accepted)
        {
            var capture = BattleScenarioEditorIntegration.CaptureProjectilePresentationReplay;
            Assert.That(capture, Is.Not.Null, "The Battle Scenario sample menu needs the MOBA capture registration.");
            var captureTask = capture(accepted);
            var deadline = EditorApplication.timeSinceStartup + 195;
            while (!captureTask.IsCompleted && EditorApplication.timeSinceStartup < deadline)
                yield return null;

            Assert.That(captureTask.IsCompleted, Is.True, "The offline projectile capture did not finish in time.");
            var replay = captureTask.GetAwaiter().GetResult();
            Assert.That(replay.Variant, Is.EqualTo(accepted ? "confirmed" : "rejected"));
            var frames = replay.BuildTimeline().Frames;
            Assert.That(frames.Count, Is.GreaterThanOrEqualTo(4));
            var firstTick = frames[0].Point.DeliveryTick;
            Assert.That(firstTick, Is.GreaterThan(0));
            Assert.That(frames.Select(frame => frame.Point.DeliveryTick), Is.EqualTo(Enumerable.Range(firstTick, frames.Count)));
            var samples = frames.Select(frame => frame.Point.Presentation).ToArray();
            Assert.That(samples.All(sample => sample.Created == 1), Is.True);
            var handle = samples[0].Handle;
            Assert.That(handle, Is.Not.Null);
            Assert.That(samples[1].Handle, Is.EqualTo(handle));
            Assert.That(samples[1].Destroyed, Is.Zero);

            var decision = samples[2];
            Assert.That(decision.Phase, Is.EqualTo(accepted ? "confirmed" : "rejected"));
            Assert.That(decision.Promoted, Is.EqualTo(accepted));
            Assert.That(decision.DuplicateIgnored, Is.True);
            if (accepted)
            {
                foreach (var sample in samples.Skip(2).Take(samples.Length - 3))
                {
                    Assert.That(sample.Handle, Is.EqualTo(handle));
                    Assert.That(sample.Destroyed, Is.Zero);
                    Assert.That(sample.Authority, Is.Not.Null);
                    Assert.That((sample.View.X, sample.View.Y, sample.View.Z),
                        Is.EqualTo((sample.Authority.X, sample.Authority.Y, sample.Authority.Z)));
                }
                Assert.That(samples[samples.Length - 1].Phase, Is.EqualTo("ended"));
                AssertRetired(samples[samples.Length - 1]);
            }
            else
            {
                AssertRetired(decision);
                foreach (var sample in samples.Skip(3))
                {
                    Assert.That(sample.RejectReason, Is.EqualTo("SupersededPrediction"));
                    AssertRetired(sample);
                }
            }

            static void AssertRetired(LocalStateSyncReplay.PresentationObservation sample)
            {
                Assert.That(sample.Active, Is.Zero);
                Assert.That(sample.Destroyed, Is.EqualTo(1));
                Assert.That(sample.Handle, Is.Null);
                Assert.That(sample.View, Is.Null);
            }
        }

        [Test]
        public void EditorRunner_UsesUnityBackendAndReportsAssertionFailure()
        {
            var scenario = BattleScenarioCompiler.Compile("editor-sync", MobaBattleScenarioDslParser.Parse(@"
sync-backend unity-route
network packet inbound opcode=5202 seq=1 frame=1 at=0
network packet inbound opcode=5202 seq=2 frame=2 at=34
assert-sync finalHash eq 999
"));
            var result = new MobaBattleScenarioRunner().Run(scenario);
            Assert.That(result.Passed, Is.False);
            StringAssert.Contains("syncBackend=unity-route", result.Summary);
            StringAssert.Contains("prediction.finalHash", result.Summary);
        }

        [Test]
        public void EditorRunner_RejectsUnsupportedGameplayInsteadOfPassing()
        {
            var scenario = BattleScenarioCompiler.Compile("unsupported", MobaBattleScenarioDslParser.Parse(@"
sync-backend unity-route
spawn caster hero=1001
"));
            Assert.Throws<NotSupportedException>(() => new MobaBattleScenarioRunner().Run(scenario));
        }

        [Test]
        public void EditorBatch_UnityCasesAndMalformedFilesAreReportedIndividually()
        {
            var directory = Path.Combine(Path.GetTempPath(), "abilitykit-sync-batch-" + Guid.NewGuid().ToString("N"));
            var nested = Path.Combine(directory, "prediction", "unity-route");
            Directory.CreateDirectory(nested);
            try
            {
                BattleScenarioCodec.Save(Path.Combine(nested, "valid.battlescenario"), new BattleScenarioDocument
                {
                    CaseId = "unity-batch",
                    Blocks = new System.Collections.Generic.List<BattleBlock>(
                        MobaBattleScenarioDslParser.Parse("sync-backend unity-route\nassert-sync finalHash eq 0")),
                });
                File.WriteAllText(Path.Combine(directory, "bad.battlescenario"), "not json");
                var report = new MobaBattleScenarioRunner().RunDirectory(directory);
                StringAssert.Contains("total=2, passed=1, failed=1", report);
                StringAssert.Contains("bad: FAILED", report);
                StringAssert.Contains("syncBackend=unity-route", report);
            }
            finally
            {
                File.Delete(Path.Combine(nested, "valid.battlescenario"));
                File.Delete(Path.Combine(directory, "bad.battlescenario"));
                Directory.Delete(nested);
                Directory.Delete(Path.GetDirectoryName(nested));
                Directory.Delete(directory);
            }
        }
    }

    public sealed class MobaBattleScenarioWorkspaceTests
    {
        [Test]
        public void CaseLibrary_FindsRepositoryScenarioByHeroSlotAndTag()
        {
            var window = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            try
            {
                var matches = window.FilterCases("金克丝 W skill-presentation").Select(entry => entry.FileName).ToArray();
                Assert.That(matches, Does.Contain("jinx-w"));
                Assert.That(matches, Does.Contain("jinx-w-map-blocker"));
                Assert.That(matches, Does.Not.Contain("jinx-q"));
                var entry = window.FilterCases("金克丝W 地图墙体 skill-presentation").Single();
                Assert.That(entry.Label, Is.EqualTo("金克丝 W：穿过地图墙体"));
                Assert.That(entry.CaseId, Is.EqualTo("jinx-w-map-blocker"));
                Assert.That(entry.FileName, Is.EqualTo("jinx-w-map-blocker"));
                Assert.That(entry.Group, Does.EndWith("SkillPresentation"));
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        [Test]
        public void CaseLibrary_DirectoryAndTagFiltersCombineWithoutMixingSimilarDirectories()
        {
            var root = Path.Combine(Path.GetTempPath(), "abilitykit-case-groups-" + Guid.NewGuid().ToString("N"));
            var group = Path.Combine(root, "英雄", "金克丝");
            var skill = Path.Combine(group, "W");
            var other = Path.Combine(root, "英雄", "金克丝-对照");
            Directory.CreateDirectory(skill);
            Directory.CreateDirectory(other);
            var first = Path.Combine(skill, "case.battlescenario");
            var second = Path.Combine(other, "case.battlescenario");
            var scenes = Path.Combine(root, "场景");
            Directory.CreateDirectory(scenes);
            var scene = Path.Combine(scenes, "arena.battlescene");
            var window = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            try
            {
                BattleScenarioCodec.SaveScene(scene, new BattleSceneDocument { SceneId = "arena" });
                var document = new BattleScenarioDocument
                {
                    CaseId = "jinx-w-grouped", DisplayName = "金克丝 W · 命中", ScenarioRef = Path.GetRelativePath(other, scene)
                };
                document.Tags.Add("jinx");
                document.Tags.Add("projectile");
                BattleScenarioCodec.Save(second, document);
                Assert.That(window.LoadCaseFromPath(second), Is.True);
                Assert.That(window.TrySaveCaseToPath(first), Is.True);
                Assert.That(BattleScenarioCodec.ResolveScenePath(first, BattleScenarioCodec.Load(first).ScenarioRef), Is.EqualTo(scene));

                var entries = BattleScenarioCaseEntry.ReadDirectory(root).ToArray();
                Assert.That(entries.Length, Is.EqualTo(2));
                var match = BattleScenarioCaseEntry.Filter(entries, "命中", group, "JINX").Single();
                Assert.That(match.Path, Is.EqualTo(first));
                Assert.That(match.Group, Does.EndWith("英雄/金克丝/W"));
                Assert.That(BattleScenarioCaseLibraryView.EnumerateGroups(match).Select(item => item.DirectoryPath), Does.Contain(group));
                Assert.That(BattleScenarioCaseEntry.Filter(entries, "", group, "basic-attack"), Is.Empty);
                Assert.That(BattleScenarioCaseEntry.Filter(entries, "", root, "projectile").Count(), Is.EqualTo(2));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
                File.Delete(first);
                File.Delete(second);
                File.Delete(scene);
                Directory.Delete(skill);
                Directory.Delete(group);
                Directory.Delete(other);
                Directory.Delete(Path.Combine(root, "英雄"));
                Directory.Delete(scenes);
                Directory.Delete(root);
            }
        }

        [Test]
        public void Workspace_RestoresSelectedCaseFromSerializedWindowState()
        {
            var window = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            var restored = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            try
            {
                var path = window.FilterCases("金克丝W 震荡电磁波").Single().Path;
                Assert.IsTrue(window.LoadCaseFromPath(path));
                EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(window), restored);
                restored.RestoreSelectedCase();
                Assert.IsTrue(restored.TryGetSavedCasePath(out var restoredPath));
                Assert.That(restoredPath, Is.EqualTo(path));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
                UnityEngine.Object.DestroyImmediate(restored);
            }
        }

        [Test]
        public void Workspace_LocateRevealsHiddenSourceWithoutChangingOtherPages()
        {
            var window = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            try
            {
                var path = window.FilterCases("金克丝W 震荡电磁波").Single().Path;
                Assert.That(window.LoadCaseFromPath(path), Is.True);
                var input = BattleScenarioWindow.WorkspacePage.Input;
                var assertions = BattleScenarioWindow.WorkspacePage.Assertions;
                var inputState = window.GetWorkspaceBrowseState(input);
                var assertionsState = window.GetWorkspaceBrowseState(assertions);
                var row = window.BuildFocusRows(input).First();
                inputState.Filter = "无法匹配任何步骤_9c9d";
                inputState.ShowCompactSteps = false;
                inputState.DetailsScroll = new UnityEngine.Vector2(0f, 120f);
                assertionsState.Selected = window.BuildFocusRows(assertions).First().Source;
                assertionsState.Filter = "保留断言搜索";
                assertionsState.ListScroll = new UnityEngine.Vector2(0f, 240f);
                assertionsState.ShowExpansion = true;

                Assert.That(window.TryLocateWorkspaceStep(input, row.Source), Is.True);
                Assert.That(WorkspaceField(window, "_workspacePage"), Is.EqualTo(input));
                Assert.That(inputState.Selected, Is.SameAs(row.Source));
                Assert.That(inputState.Filter, Is.Empty);
                Assert.That(inputState.ShowCompactSteps, Is.True);
                Assert.That(inputState.RevealSelection, Is.True);
                Assert.That(inputState.DetailsScroll, Is.EqualTo(UnityEngine.Vector2.zero));
                Assert.That(window.GetWorkspaceBrowseState(assertions), Is.SameAs(assertionsState));
                Assert.That(assertionsState.Filter, Is.EqualTo("保留断言搜索"));
                Assert.That(assertionsState.ListScroll.y, Is.EqualTo(240f));
                Assert.That(assertionsState.ShowExpansion, Is.True);

                inputState.Filter = row.SourceTitle;
                Assert.That(window.TryLocateWorkspaceStep(input, row.Source), Is.True);
                Assert.That(inputState.Filter, Is.EqualTo(row.SourceTitle));
                Assert.That(window.TryLocateWorkspaceStep(assertions, new WaitBlock()), Is.False);
                Assert.That(WorkspaceField(window, "_workspacePage"), Is.EqualTo(input));

                var otherPath = window.FilterCases("金克丝W 地图墙体 skill-presentation").Single().Path;
                Assert.That(window.LoadCaseFromPath(otherPath), Is.True);
                Assert.That(window.GetWorkspaceBrowseState(input).Selected, Is.Null);
                Assert.That(window.GetWorkspaceBrowseState(input).Filter, Is.Empty);
                Assert.That(window.GetWorkspaceBrowseState(assertions).ShowExpansion, Is.False);
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        [TestCase("jinx-w")]
        [TestCase("lux-q-frame-rollback")]
        public void Workspace_DispatchesBothActionsFromSavedCaseAndRejectsDrift(string caseId)
        {
            var window = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            var oldRunner = BattleScenarioRunnerRegistry.Runner;
            var oldPreview = BattleScenarioEditorIntegration.PlaySavedCase;
            var oldWindowPreview = BattleScenarioEditorIntegration.OpenSkillPreview;
            var directory = Path.Combine(Path.GetTempPath(), "abilitykit-workspace-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "case.battlescenario");
            var scenePath = Path.Combine(directory, "arena.battlescene");
            try
            {
                var original = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), caseId);
                var document = BattleScenarioCodec.Load(original);
                BattleScenarioCodec.SaveScene(scenePath, new BattleSceneDocument
                {
                    SceneId = "arena",
                    Sections = new BattleScenarioSections { Setup = document.Sections.Setup },
                });
                document.Sections.Setup = new System.Collections.Generic.List<BattleBlock>();
                document.ScenarioRef = "arena.battlescene";
                BattleScenarioCodec.Save(path, document);

                var runner = new RecordingRunner();
                BattleScenarioRunnerRegistry.Runner = runner;
                var previews = new System.Collections.Generic.List<(string Path, bool PreviewOnly)>();
                var windowPreviews = new System.Collections.Generic.List<string>();
                BattleScenarioEditorIntegration.PlaySavedCase = (file, previewOnly) => { previews.Add((file, previewOnly)); return true; };
                BattleScenarioEditorIntegration.OpenSkillPreview = windowPreviews.Add;

                Assert.IsTrue(window.LoadCaseFromPath(path));
                window.RunSavedAssertions();
                window.PlaySavedCase(previewOnly: true);
                window.PlaySavedCase(previewOnly: false);
                window.OpenSavedSkillPreview();
                Assert.That(runner.Calls, Is.EqualTo(1));
                Assert.That(runner.Scenario?.CaseId, Is.EqualTo(caseId));
                Assert.That(runner.Scenario?.Actors.Count, Is.EqualTo(2));
                Assert.That(previews, Is.EqualTo(new[] { (path, true), (path, false) }));
                Assert.That(windowPreviews, Is.EqualTo(new[] { path }));

                typeof(BattleScenarioWindow).GetField("_displayName", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(window, "未保存的编辑");
                Assert.That(window.TryGetSavedCasePath(out _), Is.False);
                window.RunSavedAssertions();
                window.PlaySavedCase(previewOnly: true);
                window.OpenSavedSkillPreview();
                Assert.That(runner.Calls, Is.EqualTo(1));
                Assert.That(previews.Count, Is.EqualTo(2));
                Assert.That(windowPreviews.Count, Is.EqualTo(1));

                Assert.IsTrue(window.LoadCaseFromPath(path));
                File.AppendAllText(scenePath, "\n");
                Assert.That(window.TryGetSavedCasePath(out _), Is.False);
                window.OpenSavedSkillPreview();
                Assert.That(windowPreviews.Count, Is.EqualTo(1));
                Assert.IsTrue(window.LoadCaseFromPath(path));
                Assert.IsTrue(window.TryGetSavedCasePath(out _));
                File.AppendAllText(path, "\n");
                Assert.That(window.TryGetSavedCasePath(out _), Is.False);
            }
            finally
            {
                BattleScenarioRunnerRegistry.Runner = oldRunner;
                BattleScenarioEditorIntegration.PlaySavedCase = oldPreview;
                BattleScenarioEditorIntegration.OpenSkillPreview = oldWindowPreview;
                UnityEngine.Object.DestroyImmediate(window);
                File.Delete(path);
                File.Delete(scenePath);
                Directory.Delete(directory);
            }
        }

        [Test]
        public void Workspace_SavesInPlaceAndProtectsExternalChangesWhileAllowingSaveAs()
        {
            var input = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), "jinx-w");
            var directory = Path.Combine(Path.GetTempPath(), "abilitykit-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "case.battlescenario");
            var copy = Path.Combine(directory, "copy.battlescenario");
            var window = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            try
            {
                File.Copy(input, path);
                Assert.That(window.LoadCaseFromPath(path), Is.True);
                SetWorkspaceField(window, "_displayName", "已保存修改");
                Assert.That(window.TrySaveCaseToPath(path), Is.True);
                Assert.That(BattleScenarioCodec.Load(path).DisplayName, Is.EqualTo("已保存修改"));
                Assert.That(window.TryGetSavedCasePath(out var saved), Is.True);
                Assert.That(saved, Is.EqualTo(path));

                File.AppendAllText(path, "\n");
                var external = File.ReadAllText(path);
                SetWorkspaceField(window, "_displayName", "另存修改");
                Assert.That(window.TrySaveCaseToPath(path), Is.False);
                Assert.That(File.ReadAllText(path), Is.EqualTo(external));
                Assert.That(window.TrySaveCaseToPath(copy), Is.True);
                Assert.That(File.ReadAllText(path), Is.EqualTo(external));
                Assert.That(BattleScenarioCodec.Load(copy).DisplayName, Is.EqualTo("另存修改"));
                Assert.That(window.TryGetSavedCasePath(out var relocated), Is.True);
                Assert.That(relocated, Is.EqualTo(copy));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
                File.Delete(copy);
                File.Delete(path);
                Directory.Delete(directory);
            }
        }

        [Test]
        public void Workspace_ValidationKeepsEditingOnSuccessAndPreservesLastReportAcrossSave()
        {
            var input = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), "jinx-w");
            var directory = Path.Combine(Path.GetTempPath(), "abilitykit-report-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "case.battlescenario");
            var window = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            try
            {
                File.Copy(input, path);
                Assert.That(window.LoadCaseFromPath(path), Is.True);
                SetWorkspaceField(window, "_workspacePage", BattleScenarioWindow.WorkspacePage.Assertions);
                window.ValidateCurrent();
                Assert.That(WorkspaceField(window, "_workspacePage"), Is.EqualTo(BattleScenarioWindow.WorkspacePage.Assertions));
                Assert.That(WorkspaceField(window, "_reportKind"), Is.EqualTo(BattleScenarioWindow.WorkspaceReportKind.DraftValidation));
                Assert.That(WorkspaceField(window, "_reportOutcome"), Is.EqualTo(BattleScenarioWindow.WorkspaceReportOutcome.Passed));
                var report = WorkspaceField(window, "_workspaceReport");
                Assert.That(report, Does.StartWith("草稿校验通过"));
                SetWorkspaceField(window, "_displayName", "改名不覆盖报告");
                Assert.That(window.TrySaveCaseToPath(path), Is.True);
                Assert.That(WorkspaceField(window, "_workspaceReport"), Is.EqualTo(report));
                Assert.That(WorkspaceField(window, "_result"), Does.StartWith("已保存"));

                SetWorkspaceField(window, "_caseId", string.Empty);
                window.ValidateCurrent();
                Assert.That(WorkspaceField(window, "_workspacePage"), Is.EqualTo(BattleScenarioWindow.WorkspacePage.Report));
                Assert.That(WorkspaceField(window, "_pageBeforeReport"), Is.EqualTo(BattleScenarioWindow.WorkspacePage.Assertions));
                Assert.That(WorkspaceField(window, "_workspaceReport"), Does.StartWith("草稿校验未通过"));
                Assert.That(WorkspaceField(window, "_reportOutcome"), Is.EqualTo(BattleScenarioWindow.WorkspaceReportOutcome.InvalidConfiguration));
                Assert.That(WorkspaceField(window, "_reportIssues"), Is.Not.Empty);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
                File.Delete(path);
                Directory.Delete(directory);
            }
        }

        [Test]
        public void Workspace_ConsoleAssertionReceiptPreservesFailureEvidenceAndRejectsInvalidReceipts()
        {
            var directory = Path.Combine(Path.GetTempPath(), "abilitykit-receipt-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "result.txt");
            var tracePath = path + ".trace.json";
            var failurePath = path + ".assertions.json";
            try
            {
                Assert.Throws<InvalidDataException>(() => MobaBattleScenarioRunner.ReadConsoleAssertionResult(3, path));
                File.WriteAllText(path, "FAILED\n预期 2 次，实际 1 次\n第二行详情");
                File.WriteAllText(tracePath, "[{\"Id\":17,\"Kind\":\"DamageApply\"}]");
                File.WriteAllText(failurePath, "[{\"Group\":\"mustContain\",\"Index\":2,\"Expected\":\"至少 2 次\",\"Actual\":\"1 次\"}]");
                var failed = MobaBattleScenarioRunner.ReadConsoleAssertionResult(3, path);
                Assert.That(failed.Passed, Is.False);
                Assert.That(failed.Summary, Is.EqualTo("预期 2 次，实际 1 次\n第二行详情"));
                Assert.That(failed.Trace.Single().Id, Is.EqualTo(17));
                Assert.That(failed.AssertionFailures.Single().Index, Is.EqualTo(2));
                File.WriteAllText(failurePath, "not json");
                Assert.That(MobaBattleScenarioRunner.ReadConsoleAssertionResult(3, path).AssertionFailures, Is.Null);
                Assert.Throws<InvalidDataException>(() => MobaBattleScenarioRunner.ReadConsoleAssertionResult(0, path));
                Assert.Throws<InvalidOperationException>(() => MobaBattleScenarioRunner.ReadConsoleAssertionResult(2, path));
                File.WriteAllText(path, "PASSED\n");
                Assert.That(MobaBattleScenarioRunner.ReadConsoleAssertionResult(0, path).Passed, Is.True);
                Assert.Throws<InvalidDataException>(() => MobaBattleScenarioRunner.ReadConsoleAssertionResult(3, path));
            }
            finally
            {
                File.Delete(tracePath);
                File.Delete(failurePath);
                File.Delete(path);
                Directory.Delete(directory);
            }
        }

        [Test]
        public void Workspace_ReportFailureLocatesExactExpandedAssertionAndRejectsStaleDraft()
        {
            var directory = Path.Combine(Path.GetTempPath(), "abilitykit-assertion-link-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "assertion-link.battlescenario");
            var window = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            var oldRunner = BattleScenarioRunnerRegistry.Runner;
            try
            {
                var document = new BattleScenarioDocument { CaseId = "assertion-link" };
                document.Authoring.Add(new BattleCompositeBlock
                {
                    DisplayName = "组合断言",
                    Children = new BattleBlock[]
                    {
                        new AssertTraceBlock { Kind = "SkillCast", MinCount = 1 },
                        new AssertNoTraceBlock { Kind = "DamageApply" },
                        new AssertTraceBlock { Kind = "SkillCast", MinCount = 2 }
                    }
                });
                BattleScenarioCodec.Save(path, document);
                Assert.That(window.LoadCaseFromPath(path), Is.True);
                var failure = new BattleScenarioAssertionFailure
                {
                    Group = "mustContain", Index = 1, Expected = "至少 2 次", Actual = "实际 1 次"
                };
                BattleScenarioRunnerRegistry.Runner = new RecordingRunner
                {
                    Result = new BattleScenarioRunResult { Summary = "断言失败", AssertionFailures = new[] { failure } }
                };
                window.RunSavedAssertions();
                var cards = (IReadOnlyList<(BattleScenarioAssertionFailure Failure, BattleScenarioFocusRow Row)>)WorkspaceField(window, "_reportFailures");
                var card = cards.Single();
                Assert.That(card.Failure, Is.SameAs(failure));
                Assert.That(card.Row.Ordinal, Is.EqualTo(2));
                Assert.That(((AssertTraceBlock)card.Row.Output).MinCount, Is.EqualTo(2));
                var state = window.GetWorkspaceBrowseState(BattleScenarioWindow.WorkspacePage.Assertions);
                state.Filter = "无匹配";
                state.ShowCompactSteps = false;
                Assert.That(window.TryLocateReportAssertion(card.Row), Is.True);
                Assert.That(state.Selected, Is.SameAs(card.Row.Source));
                Assert.That(state.Filter, Is.Empty);
                Assert.That(state.ShowCompactSteps, Is.True);
                Assert.That(state.ShowExpansion, Is.True);
                Assert.That(state.HighlightedAssertion, Is.EqualTo(2));
                ((AssertTraceBlock)((BattleCompositeBlock)card.Row.Source).Children[2]).MinCount = 3;
                Assert.That(window.TryLocateReportAssertion(card.Row), Is.False);
            }
            finally
            {
                BattleScenarioRunnerRegistry.Runner = oldRunner;
                UnityEngine.Object.DestroyImmediate(window);
                File.Delete(path);
                Directory.Delete(directory);
            }
        }

        [Test]
        public void Workspace_SavedAssertionReportDistinguishesFailedVerdictFromRunnerError()
        {
            var window = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            var oldRunner = BattleScenarioRunnerRegistry.Runner;
            try
            {
                var path = window.FilterCases("金克丝W 震荡电磁波").Single().Path;
                Assert.That(window.LoadCaseFromPath(path), Is.True);
                SetWorkspaceField(window, "_workspacePage", BattleScenarioWindow.WorkspacePage.Input);
                var runner = new RecordingRunner
                {
                    Result = new BattleScenarioRunResult
                    {
                        Passed = false,
                        Summary = "预期 2 次，实际 1 次",
                        Trace = new[] { new BattleScenarioTraceNode { Id = 1, Kind = "DamageApply" } }
                    }
                };
                BattleScenarioRunnerRegistry.Runner = runner;
                window.RunSavedAssertions();
                Assert.That(WorkspaceField(window, "_reportKind"), Is.EqualTo(BattleScenarioWindow.WorkspaceReportKind.SavedAssertions));
                Assert.That(WorkspaceField(window, "_reportOutcome"), Is.EqualTo(BattleScenarioWindow.WorkspaceReportOutcome.AssertionsFailed));
                Assert.That(WorkspaceField(window, "_workspaceReport"), Does.Contain(runner.Result.Summary));
                Assert.That(WorkspaceField(window, "_traceNodes"), Is.SameAs(runner.Result.Trace));
                Assert.That(WorkspaceField(window, "_pageBeforeReport"), Is.EqualTo(BattleScenarioWindow.WorkspacePage.Input));

                runner.Error = new InvalidOperationException("Console 未产出结果");
                window.RunSavedAssertions();
                Assert.That(WorkspaceField(window, "_reportOutcome"), Is.EqualTo(BattleScenarioWindow.WorkspaceReportOutcome.ExecutionError));
                Assert.That(WorkspaceField(window, "_workspaceReport"), Does.Contain("Console 未产出结果"));
                Assert.That(WorkspaceField(window, "_traceNodes"), Is.Null);
            }
            finally
            {
                BattleScenarioRunnerRegistry.Runner = oldRunner;
                UnityEngine.Object.DestroyImmediate(window);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ScenarioAuthoringEntriesAgreeOnLuxQ(bool invalidSlot)
        {
            var output = System.Environment.GetEnvironmentVariable("ABILITYKIT_SCENARIO_VALIDATION_OUTPUT");
            var directory = Path.Combine(string.IsNullOrEmpty(output) ? Path.GetTempPath() : output,
                $"lux-q-{invalidSlot}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            var templatePath = Path.Combine(directory, "template.battlescenario");
            var dslPath = Path.Combine(directory, "dsl.battlescenario");
            var documentPath = Path.Combine(directory, "document.battlescenario");
            var runner = new RecordingRunner();
            var oldRunner = BattleScenarioRunnerRegistry.Runner;
            var window = ScriptableObject.CreateInstance<BattleScenarioWindow>();
            try
            {
                BattleScenarioRunnerRegistry.Runner = runner;
                var template = BattleScenarioEditorIntegration.AcceptanceTemplates.Single(entry => entry.Title == "拉克丝 Q：命中");
                var scenePath = template.ResolveScenePath();
                var text = invalidSlot ? template.Dsl.Replace("cast caster Q", "cast caster slot=99") : template.Dsl;
                var doc = BattleScenarioCodec.Load(BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), "lux-q"));
                doc.CaseId = "lux-q-accept-hit";
                doc.ScenarioRef = scenePath;
                doc.Sections.Setup.Clear();
                if (invalidSlot) ((TimelineStepBlock)doc.Sections.Timeline.Single()).Slot = 99;
                BattleScenarioCodec.Save(documentPath, doc);

                if (invalidSlot)
                {
                    var invalidTemplate = new BattleScenarioAcceptanceTemplate(template.Title, template.Scene, template.Input,
                        template.ExpectedResult, template.ResolveScenePath, text);
                    const string diagnostic = "t=600ms：角色 'caster' 没有技能槽位 99。";
                    Assert.That(Assert.Throws<InvalidOperationException>(() => window.CreateAcceptanceDraft(invalidTemplate)).Message,
                        Is.EqualTo(diagnostic));
                    Assert.That(Assert.Throws<InvalidOperationException>(() => window.CompileDslDraft(text, scenePath)).Message,
                        Is.EqualTo(diagnostic));
                    Assert.That(window.LoadCaseFromPath(documentPath), Is.True);
                    window.ValidateCurrent();
                    Assert.That(WorkspaceField(window, "_reportOutcome"), Is.EqualTo(BattleScenarioWindow.WorkspaceReportOutcome.InvalidConfiguration));
                    Assert.That(WorkspaceField(window, "_reportIssues"), Is.EqualTo(new[] { diagnostic }));
                    window.RunSavedAssertions();
                    Assert.That(WorkspaceField(window, "_reportOutcome"), Is.EqualTo(BattleScenarioWindow.WorkspaceReportOutcome.InvalidConfiguration));
                    Assert.That(WorkspaceField(window, "_reportIssues"), Is.EqualTo(new[] { diagnostic }));
                    Assert.That(runner.Calls, Is.Zero);
                    return;
                }

                window.CreateAcceptanceDraft(template);
                Assert.That(window.TrySaveCaseToPath(templatePath), Is.True);
                var dsl = window.CompileDslDraft(text, scenePath);
                BattleScenarioWindow.SaveDslPreset(dsl.Document, dsl.ScenePath, dslPath);
                var expectedIr = ScenarioCodec.Serialize(BattleScenarioCompiler.CompileFile(documentPath));
                foreach (var path in new[] { templatePath, dslPath, documentPath })
                {
                    Assert.That(ScenarioCodec.Serialize(BattleScenarioCompiler.CompileFile(path)), Is.EqualTo(expectedIr));
                    Assert.That(window.LoadCaseFromPath(path), Is.True);
                    window.ValidateCurrent();
                    Assert.That(WorkspaceField(window, "_reportOutcome"), Is.EqualTo(BattleScenarioWindow.WorkspaceReportOutcome.Passed));
                    window.RunSavedAssertions();
                    Assert.That(WorkspaceField(window, "_reportOutcome"), Is.EqualTo(BattleScenarioWindow.WorkspaceReportOutcome.Passed));
                    Assert.That(ScenarioCodec.Serialize(runner.Scenario), Is.EqualTo(expectedIr));
                }
                Assert.That(runner.Calls, Is.EqualTo(3));
            }
            finally
            {
                BattleScenarioRunnerRegistry.Runner = oldRunner;
                UnityEngine.Object.DestroyImmediate(window);
                if (string.IsNullOrEmpty(output))
                {
                    File.Delete(templatePath);
                    File.Delete(dslPath);
                    File.Delete(documentPath);
                    Directory.Delete(directory);
                }
            }
        }

        [TestCase("veigar-basic-attack")]
        [TestCase("summoner-flash-nearest-landing")]
        public void ScenarioPreflightAcceptsConfiguredNonActiveSlots(string caseId)
        {
            var path = BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), caseId);
            Assert.That(BattleScenarioWindow.ValidateCompiledScenario(BattleScenarioCompiler.CompileFile(path)), Is.Empty);
        }

        private static object WorkspaceField(BattleScenarioWindow window, string name) =>
            typeof(BattleScenarioWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);

        private static void SetWorkspaceField(BattleScenarioWindow window, string name, object value) =>
            typeof(BattleScenarioWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(window, value);

        private sealed class RecordingRunner : IBattleScenarioRunner
        {
            public int Calls;
            public TestScenario Scenario;
            public BattleScenarioRunResult Result = new BattleScenarioRunResult { Passed = true };
            public Exception Error;

            public BattleScenarioRunResult Run(TestScenario scenario)
            {
                Calls++;
                Scenario = scenario;
                if (Error != null) throw Error;
                return Result;
            }
        }
    }
}
