using AbilityKit.BattleScenario.Editor;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AbilityKit.World.StateSync.Tests;

public sealed class MobaLocalReplayArtifactTests
{
    [Theory]
    [InlineData("confirmed", false)]
    [InlineData("rejected", true)]
    public void SkillRecordingSeparatesSameTickComparisonCandidateAndPublication(string variant, bool corrected)
    {
        var recording = LocalStateSyncReplay.Parse(ReadSkillRecording(variant));
        var timeline = recording.BuildTimeline();
        var delivery = Assert.IsType<LocalStateSyncReplay.SkillDeliveryObservation>(recording.SkillDelivery);
        Assert.Equal((36, 63, 90, 93), (delivery.FirstInputTick, delivery.AnchorTick, delivery.InputTick, delivery.DeliveryTick));
        Assert.Equal(Enumerable.Range(35, 60), recording.Checkpoints.Select(point => point.DeliveryTick));
        var range = timeline.Deliveries[delivery.DeliveryTick - recording.Checkpoints[0].DeliveryTick];
        var compare = timeline.Frames[range.FirstFrame];
        Assert.Equal(LocalStateSyncReplay.FramePhase.Compare, compare.Phase);
        Assert.Equal(63, compare.SkillReference!.DeliveryTick);
        var anchor = compare.SkillReference.Skill!;
        Assert.Equal(!corrected, anchor.Authority.Matches(anchor.OldPrediction));
        var published = timeline.Frames[range.CheckpointFrame];
        Assert.Equal(LocalStateSyncReplay.FramePhase.Checkpoint, published.Phase);
        if (corrected)
        {
            var reset = timeline.Frames[range.FirstFrame + 1];
            Assert.Equal(LocalStateSyncReplay.FramePhase.Anchor, reset.Phase);
            Assert.Same(anchor, reset.SkillReference!.Skill);
            var candidates = timeline.Frames.Skip(range.FirstFrame + 2).Take(30).ToArray();
            Assert.All(candidates, frame => Assert.Equal(LocalStateSyncReplay.FramePhase.ReplayTick, frame.Phase));
            Assert.Equal(Enumerable.Range(64, 30), candidates.Select(frame => frame.SkillStep!.Tick));
            Assert.Equal(2L, delivery.ReplayedSequence);
            Assert.True(candidates[^1].SkillStep!.State.Matches(published.Point.Skill!.Published));
            Assert.True(published.Point.Skill.Published.SecondaryCooldownEndMs > 0);
        }
        else
        {
            Assert.Equal(range.FirstFrame + 1, range.CheckpointFrame);
            Assert.Null(delivery.ReplayedSequence);
            Assert.True(published.Point.Skill!.OldPrediction.Matches(published.Point.Skill.Published));
        }

        var peer = LocalStateSyncReplay.Parse(ReadSkillRecording(corrected ? "confirmed" : "rejected")).BuildTimeline();
        var matched = peer.FindMatchingCheckpoint(timeline, range.FirstFrame);
        Assert.Equal(93, peer.Frames[matched!.Value].Point.DeliveryTick);
        Assert.Equal(LocalStateSyncReplay.FramePhase.Checkpoint, peer.Frames[matched.Value].Phase);
    }

    [Theory]
    [InlineData("missing-step")]
    [InlineData("early-publish")]
    [InlineData("wrong-publication")]
    public void SkillRecordingRejectsIncompleteOrInconsistentObservations(string damage)
    {
        var json = JObject.Parse(ReadSkillRecording("rejected"));
        var checkpoints = (JArray)json["checkpoints"]!;
        switch (damage)
        {
            case "missing-step": ((JArray)json["skillDelivery"]!["steps"]!).RemoveAt(1); break;
            case "early-publish": checkpoints[1]!["skill"]!["published"]!["manaRaw"] = 1; break;
            case "wrong-publication": checkpoints[58]!["skill"]!["published"]!["manaRaw"] = 1; break;
        }
        Assert.Throws<InvalidDataException>(() => LocalStateSyncReplay.Parse(json.ToString()));
    }

    private static string ReadSkillRecording(string variant) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
        "Samples", "ReplaySamples", $"annie-w-e-local-skill.{variant}.statesync-replay.json"));

    [Fact]
    public void MultipleDeliveriesUseOnePublishedTimelineWithoutHidingCandidateInputs()
    {
        var replay = LocalStateSyncReplay.Parse(CreateMultiDeliveryRecording().Serialize());
        var preview = replay.BuildPreviewTimeline(direct: true);
        var inspect = replay.BuildPreviewTimeline(direct: false);
        Assert.Equal(new[] { 4, 7, 8 }, preview.AuthorityDeliveries.Select(entry => entry.DeliveryTick));
        Assert.Equal(Enumerable.Range(0, 10), preview.Frames.Where(frame => frame.Phase == LocalStateSyncReplay.FramePhase.Checkpoint)
            .Select(frame => frame.PredictionProjectionTick));
        Assert.NotNull(preview.GetPublicationPair(7));
        Assert.Null(preview.GetPublicationPair(8));
        var candidate = inspect.Frames.Where(frame => frame.Point.DeliveryTick == 7 && frame.SkillStep != null).ToArray();
        Assert.Equal(new[] { 6, 7 }, candidate.Select(frame => frame.SkillStep!.Tick));
        Assert.Equal(new long?[] { 3, null }, candidate.Select(frame => frame.SkillStep!.InputSequence));
        Assert.Equal("skill.input.rejected", candidate[0].SkillStep!.InputRejection);
        Assert.All(candidate, frame => Assert.Same(inspect.AuthorityDeliveries[1], frame.AuthorityDelivery));
        Assert.False(candidate[0].SkillStep!.State.Matches(candidate[0].SkillReference!.Skill!.Authority));
        Assert.Single(inspect.Frames, frame => frame.Point.DeliveryTick == 8);
    }

    [Fact]
    public void LegacyFinalConfirmationStillUsesTheSameDeliveryTimeline()
    {
        var json = JObject.Parse(CreateMultiDeliveryRecording().Serialize());
        var skill = (JObject)json["skillDelivery"]!;
        var legacy = (JObject)skill["additionalDeliveries"]![0]!.DeepClone();
        legacy["pendingCount"] = 0;
        foreach (var step in ((JArray)legacy["steps"]!).OfType<JObject>())
        {
            step.Remove("inputSequence");
            step.Remove("inputRejection");
        }
        skill.Remove("additionalDeliveries");
        skill["finalConfirmation"] = legacy;
        var checkpoints = (JArray)json["checkpoints"]!;
        checkpoints.RemoveAt(9);
        checkpoints.RemoveAt(8);

        var replay = LocalStateSyncReplay.Parse(json.ToString());
        var timeline = replay.BuildPreviewTimeline(direct: false);
        Assert.Equal(new[] { 4, 7 }, timeline.AuthorityDeliveries.Select(entry => entry.DeliveryTick));
        Assert.Equal(0, timeline.AuthorityDeliveries[1].PendingCount);
        Assert.Equal(2, timeline.AuthorityDeliveries[1].Steps.Length);
    }

    [Theory]
    [InlineData("duplicate-delivery")]
    [InlineData("regressed-terminal")]
    [InlineData("wrong-generation")]
    [InlineData("unrecorded-commit")]
    [InlineData("missing-step")]
    [InlineData("terminal-input")]
    [InlineData("wrong-result")]
    [InlineData("wrong-same-tick-result")]
    [InlineData("mixed-formats")]
    public void MultipleDeliveriesRejectInconsistentEvidence(string damage)
    {
        var json = JObject.Parse(CreateMultiDeliveryRecording().Serialize());
        var skill = (JObject)json["skillDelivery"]!;
        var entries = (JArray)skill["additionalDeliveries"]!;
        var steps = (JArray)entries[0]!["steps"]!;
        var checkpoints = (JArray)json["checkpoints"]!;
        switch (damage)
        {
            case "duplicate-delivery": entries[1]!["deliveryTick"] = 7; break;
            case "regressed-terminal": entries[1]!["terminalThroughSequence"] = 1; break;
            case "wrong-generation": checkpoints[7]!["generation"] = 2; break;
            case "unrecorded-commit": checkpoints[9]!["appliedTick"] = 9; break;
            case "missing-step": steps.RemoveAt(0); break;
            case "terminal-input": steps[0]!["inputSequence"] = 2; break;
            case "wrong-result": steps[1]!["state"]!["manaRaw"] = 1; break;
            case "wrong-same-tick-result": checkpoints[8]!["skill"]!["published"]!["manaRaw"] = 1; break;
            case "mixed-formats": skill["finalConfirmation"] = entries[0]!.DeepClone(); break;
        }
        Assert.Throws<InvalidDataException>(() => LocalStateSyncReplay.Parse(json.ToString()));
    }

    private static LocalStateSyncReplay CreateMultiDeliveryRecording()
    {
        var authority = new LocalStateSyncReplay.SkillState { ManaRaw = 20 };
        var prediction = new LocalStateSyncReplay.SkillState { ManaRaw = 18 };
        return new LocalStateSyncReplay
        {
            CaseId = "multi-delivery", Variant = "contract", TickRate = 32, Version = LocalStateSyncReplay.SkillTrackVersion,
            Checkpoints = Enumerable.Range(0, 10).Select(tick => new LocalStateSyncReplay.Checkpoint
            {
                DeliveryTick = tick, Generation = 1, Command = "tick", AppliedTick = tick switch { >= 8 => 8, 7 => 5, >= 4 => 2, _ => 0 },
                Skill = new LocalStateSyncReplay.SkillTickObservation
                {
                    Authority = authority, OldPrediction = tick <= 4 || tick == 7 ? prediction : authority,
                    Published = tick < 4 ? prediction : authority,
                },
            }).ToArray(),
            SkillDelivery = new LocalStateSyncReplay.SkillDeliveryObservation
            {
                PrimaryLabel = "first", SecondaryLabel = "second", CastEconomy = true, FormalBattleCandidate = true,
                FirstInputTick = 1, AnchorTick = 2, InputTick = 3, DeliveryTick = 4,
                TerminalThroughSequence = 1, PendingSequence = 2, ReplayedSequence = 2,
                Steps = new[] { Step(3, authority, 2), Step(4, authority) },
                AdditionalDeliveries = new[]
                {
                    new LocalStateSyncReplay.SkillAuthorityDelivery
                    {
                        AnchorTick = 5, DeliveryTick = 7, TerminalThroughSequence = 2, PendingCount = 1,
                        Steps = new[] { Step(6, prediction, 3, "skill.input.rejected"), Step(7, authority) },
                    },
                    new LocalStateSyncReplay.SkillAuthorityDelivery { AnchorTick = 8, DeliveryTick = 8, TerminalThroughSequence = 3 },
                },
            },
        };

        static LocalStateSyncReplay.SkillReplayStep Step(int tick, LocalStateSyncReplay.SkillState state,
            long? input = null, string? rejection = null) => new() { Tick = tick, State = state, InputSequence = input, InputRejection = rejection };
    }

    [Theory]
    [InlineData("confirmed", true)]
    [InlineData("rejected", false)]
    public void ProjectileRecordingStepsOneTickAtATimeWithoutInventingAView(string variant, bool confirmed)
    {
        var recording = LocalStateSyncReplay.Parse(ReadProjectileRecording(variant));
        Assert.True(recording.HasPresentationTrack);
        Assert.Null(recording.ActorModelId);
        var timeline = recording.BuildTimeline();
        Assert.Equal(Enumerable.Range(55, 7), timeline.Frames.Select(frame => frame.Point.DeliveryTick));
        Assert.All(timeline.Frames, frame => Assert.Equal(LocalStateSyncReplay.FramePhase.Checkpoint, frame.Phase));
        var samples = timeline.Frames.Select(frame => frame.Point.Presentation!).ToArray();
        Assert.Equal(confirmed ? new int?[] { -2900, -1800, -700, 400, 1500, 2600, null }
                               : new int?[] { -2900, -1800, null, null, null, null, null }, samples.Select(sample => sample.View?.Z));
        Assert.Equal(confirmed ? samples.Select(sample => sample.View?.Z) : Enumerable.Repeat<int?>(null, 7),
            samples.Select(sample => sample.Authority?.Z));
        Assert.Equal(confirmed ? "confirmed" : "rejected", samples[2].Phase);
        Assert.Equal(confirmed, samples[2].Promoted);
        Assert.True(samples[2].DuplicateIgnored);
        Assert.All(samples.Where(sample => sample.View != null), sample => Assert.Equal(samples[0].Handle, sample.Handle));
        Assert.All(samples.Where(sample => sample.View == null), sample => Assert.Null(sample.Handle));
        Assert.All(samples, sample => Assert.Equal(1L, sample.Created));
        Assert.Equal((0, 1L), (samples[^1].Active, samples[^1].Destroyed));
        if (!confirmed)
            Assert.All(samples.Skip(3), sample => Assert.Equal("SupersededPrediction", sample.RejectReason));

        var other = LocalStateSyncReplay.Parse(ReadProjectileRecording(confirmed ? "rejected" : "confirmed")).BuildTimeline();
        Assert.Equal(2, other.FindMatchingCheckpoint(timeline, 2));
    }

    [Fact]
    public void ProjectileRecordingRejectsMissingTicksAndPositionsForInactiveViews()
    {
        var json = ReadProjectileRecording("rejected");
        var missing = JObject.Parse(json);
        ((JObject)missing["checkpoints"]![2]!).Remove("presentation");
        Assert.Throws<InvalidDataException>(() => LocalStateSyncReplay.Parse(missing.ToString()));

        var stale = JObject.Parse(json);
        stale["checkpoints"]![2]!["presentation"]!["view"] = stale["checkpoints"]![1]!["presentation"]!["view"]!.DeepClone();
        Assert.Throws<InvalidDataException>(() => LocalStateSyncReplay.Parse(stale.ToString()));
    }

    private static string ReadProjectileRecording(string variant) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
        "Samples", "ReplaySamples", $"jinx-w-local-presentation.{variant}.statesync-replay.json"));

    [Theory]
    [InlineData("confirmed", "AuthoritativeOnly", 2)]
    [InlineData("corrected", "Predicted", 6)]
    [InlineData("without-proof", "InvalidTerminalProof", 2)]
    [InlineData("history-gap", "MissingTickCoverage", 2)]
    public void RecordedMobaVariantsShowOnlyObservedMovement(string variant, string status, int count)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Samples", "ReplaySamples", $"gragas-e-local-statesync.{variant}.statesync-replay.json");
        var recording = LocalStateSyncReplay.Parse(File.ReadAllText(path));
        Assert.Equal(3005, recording.ActorModelId);
        Assert.Contains("Z", recording.PositionLabel);
        Assert.Equal(recording.PositionLabel, LocalStateSyncReplay.Parse(recording.Serialize()).PositionLabel);
        var timeline = recording.BuildTimeline();
        var frames = timeline.Frames;
        Assert.Equal(count, frames.Count);
        Assert.Equal(status, frames[^1].Point.Reconciliation);
        Assert.Equal(60, frames[^1].Point.AppliedTick);
        Assert.Equal(-2000, frames[^1].Point.Authority);
        Assert.Equal(variant == "confirmed" ? -2000 : 1354, frames[0].Point.Prediction);
        Assert.Equal(7f, frames[0].PredictionPose!.X);
        Assert.True(frames[0].PredictionPose!.IsValid);
        Assert.Null(frames[0].Point.AuthorityPose);
        Assert.Equal(-2f, frames[^1].Point.AuthorityPose!.Z);

        if (variant != "corrected")
        {
            Assert.All(frames, frame => Assert.Equal(LocalStateSyncReplay.FramePhase.Checkpoint, frame.Phase));
            Assert.Null(frames[^1].Point.Prediction);
            Assert.Null(frames[^1].PredictionPose);
            Assert.NotNull(frames[^1].AuthorityProjectionPose);
            Assert.Empty(frames[^1].Point.ReplayTicks);
            return;
        }

        Assert.Equal(new[] { LocalStateSyncReplay.FramePhase.Checkpoint, LocalStateSyncReplay.FramePhase.Compare,
            LocalStateSyncReplay.FramePhase.Anchor, LocalStateSyncReplay.FramePhase.ReplayTick,
            LocalStateSyncReplay.FramePhase.ReplayTick, LocalStateSyncReplay.FramePhase.Checkpoint }, frames.Select(frame => frame.Phase));
        Assert.Equal(1, timeline.Deliveries[1].FirstFrame);
        Assert.Equal(5, timeline.Deliveries[1].CheckpointFrame);
        var comparison = frames[1];
        Assert.Equal(1354, comparison.PreviousPrediction);
        Assert.Same(frames[0].PredictionPose, comparison.PredictionPose);
        Assert.Equal(-2f, comparison.AuthorityProjectionPose!.Z);
        var anchor = frames[2];
        Assert.Equal(-2000, anchor.Position);
        Assert.Same(anchor.Point.AuthorityPose, anchor.PredictionPose);
        Assert.True(anchor.SharesAnchorPose);
        Assert.Null(anchor.AuthorityProjectionPose);
        Assert.Equal(new[] { 61, 62 }, frames[^1].Point.ReplayTicks);
        Assert.Equal(61, frames[3].Step!.Tick);
        Assert.Equal(-2110, frames[3].Position);
        Assert.Equal(-2.11f, frames[3].PredictionPose!.Z, 4);
        Assert.Equal(62, frames[4].Step!.Tick);
        Assert.Equal(frames[3].Position, frames[4].Position);
        Assert.Equal(frames[4].Position, frames[^1].Point.Prediction);
        Assert.Equal(62, frames[^1].Point.DeliveryTick);
        Assert.Equal(new long[] { 2 }, frames[^1].Point.Pending);
    }

    [Fact]
    public void MovementHostRecordingStepsThroughSameTickComparisonAndContinues()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Samples", "ReplaySamples", "moba-local-movement.corrected.statesync-replay.json");
        var json = File.ReadAllText(path);
        var timeline = LocalStateSyncReplay.Parse(json).BuildTimeline();
        var frames = timeline.Frames;
        Assert.Equal(new[] { LocalStateSyncReplay.FramePhase.Checkpoint, LocalStateSyncReplay.FramePhase.Checkpoint,
            LocalStateSyncReplay.FramePhase.Checkpoint, LocalStateSyncReplay.FramePhase.Compare,
            LocalStateSyncReplay.FramePhase.Anchor, LocalStateSyncReplay.FramePhase.ReplayTick,
            LocalStateSyncReplay.FramePhase.ReplayTick, LocalStateSyncReplay.FramePhase.Checkpoint,
            LocalStateSyncReplay.FramePhase.Checkpoint }, frames.Select(frame => frame.Phase));
        Assert.Equal(new[] { 7625, 8000, 8375 }, frames.Take(3).Select(frame => frame.Point.Prediction!.Value));
        Assert.Equal(1, frames[3].Point.ComparisonTick);
        Assert.Equal(3, frames[3].Point.DeliveryTick);
        Assert.Equal(7625, frames[3].PreviousPrediction);
        Assert.Same(frames[0].PredictionPose, frames[3].PredictionPose);
        Assert.Equal(8.0f, frames[3].AuthorityProjectionPose!.Z);
        Assert.Equal(8000, frames[4].Position);
        Assert.Equal((2, 8375), (frames[5].Step!.Tick, frames[5].Step!.After));
        Assert.Equal((3, 8750), (frames[6].Step!.Tick, frames[6].Step!.After));
        Assert.Equal(8750, frames[7].Point.Prediction);
        Assert.Equal(new long[] { 2 }, frames[7].Point.Pending);
        Assert.Equal(4, frames[8].Point.DeliveryTick);
        Assert.Equal(9015, frames[8].Point.Prediction);
        Assert.True(frames[8].PredictionPose!.X > frames[7].PredictionPose!.X);
        Assert.Equal(new long[] { 2, 3 }, frames[8].Point.Pending);

        var invalid = JObject.Parse(json);
        invalid["checkpoints"]![0]!["generation"] = 2;
        Assert.Throws<InvalidDataException>(() => LocalStateSyncReplay.Parse(invalid.ToString()));
    }

    [Fact]
    public void MovementProofRecoveryHidesPredictionUntilReplayReachesTheLiveTick()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Samples", "ReplaySamples", "moba-local-movement.proof-recovery.statesync-replay.json");
        var replay = LocalStateSyncReplay.Parse(File.ReadAllText(path));
        var timeline = replay.BuildTimeline();
        var frames = timeline.Frames;
        Assert.Equal(9, frames.Count);
        Assert.Equal(new[] { 1, 2, 2, 3, 4, 4, 4, 4, 5 }, frames.Select(frame => frame.Point.DeliveryTick));
        Assert.DoesNotContain(frames, frame => frame.Phase == LocalStateSyncReplay.FramePhase.Compare);
        Assert.Equal(7250, frames[1].Point.Prediction);
        Assert.Equal("InvalidTerminalProof", frames[2].Point.Reconciliation);
        Assert.Equal(0L, frames[2].Point.TerminalSequence);
        Assert.Equal(new long[] { 1 }, frames[2].Point.Pending);
        Assert.Equal(new long[] { 1, 2 }, frames[3].Point.Pending);
        Assert.All(frames.Skip(2).Take(2), frame =>
        {
            Assert.True(frame.Point.PredictionWaiting);
            Assert.Empty(frame.Point.ReplayTicks);
            Assert.Null(frame.Point.Prediction);
            Assert.Null(frame.PredictionPose);
            Assert.Equal(8f, frame.AuthorityProjectionPose!.Z);
        });

        Assert.Equal(LocalStateSyncReplay.FramePhase.Anchor, frames[4].Phase);
        Assert.Equal(8000, frames[4].Position);
        Assert.Equal((3, 8375), (frames[5].Step!.Tick, frames[5].Step!.After));
        Assert.Equal((4, 8750), (frames[6].Step!.Tick, frames[6].Step!.After));
        Assert.Equal(2, frames[7].Point.BaselineTick);
        Assert.Equal(102L, frames[7].Point.PublishedRevision);
        Assert.Equal(2, frames[7].Point.Imports);
        Assert.False(frames[7].Point.PredictionWaiting);
        Assert.Equal(8750, frames[7].Point.Prediction);
        Assert.Equal(1L, frames[7].Point.TerminalSequence);
        Assert.Equal(new long[] { 2 }, frames[7].Point.Pending);
        Assert.Equal(9015, frames[8].Point.Prediction);
        Assert.Equal(new long[] { 2, 3 }, frames[8].Point.Pending);
    }

    [Fact]
    public void MissingSpatialSampleDoesNotReusePreviousPredictionAndInvalidSamplesAreRejected()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Samples", "ReplaySamples", "gragas-e-local-statesync.corrected.statesync-replay.json");
        var data = JObject.Parse(File.ReadAllText(path));
        var step = (JObject)data["checkpoints"]![1]!["replaySteps"]![0]!;
        step["afterPose"]!["z"] = 0;
        Assert.Throws<InvalidDataException>(() => LocalStateSyncReplay.Parse(data.ToString()));

        step.Remove("afterPose");
        var frames = LocalStateSyncReplay.Parse(data.ToString()).BuildTimeline().Frames;
        Assert.Null(frames[3].PredictionPose);
        Assert.NotNull(frames[3].AuthorityProjectionPose);
        Assert.NotNull(frames[4].PredictionPose);
    }

    [Fact]
    public void AnchorDoesNotInventPoseOrCompareOldPredictionAcrossGenerations()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Samples", "ReplaySamples", "gragas-e-local-statesync.corrected.statesync-replay.json");
        var data = JObject.Parse(File.ReadAllText(path));
        var delivery = (JObject)data["checkpoints"]![1]!;
        delivery["generation"] = 2;
        delivery.Remove("authorityPose");
        var timeline = LocalStateSyncReplay.Parse(data.ToString()).BuildTimeline();
        Assert.DoesNotContain(timeline.Frames, frame => frame.Phase == LocalStateSyncReplay.FramePhase.Compare);
        var anchor = timeline.Frames[timeline.Deliveries[1].FirstFrame];
        Assert.Equal(LocalStateSyncReplay.FramePhase.Anchor, anchor.Phase);
        Assert.Equal(-2000, anchor.Position);
        Assert.False(anchor.SharesAnchorPose);
        Assert.Null(anchor.PredictionPose);
        Assert.Null(anchor.AuthorityProjectionPose);
    }
}
