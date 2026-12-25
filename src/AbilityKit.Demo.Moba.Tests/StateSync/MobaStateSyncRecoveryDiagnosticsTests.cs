using System.Diagnostics;
using AbilityKit.Game.Flow;
using AbilityKit.Protocol.Moba;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

public sealed partial class MobaStateSyncBattleWorldCandidateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Recovery_evidence_is_opt_in_and_does_not_change_original_tick_replay(bool enabled)
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe(), movementEnabled: true)
            { CaptureRecoveryEvidence = enabled };
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 10, 1));
        Assert.True(session.Advance(11, null));
        Assert.True(session.AdvanceBatch(in scope, 12, [new(12, 1, 1, 1, 0), new(12, 2, 1, 0, 1)]));
        Assert.True(session.Advance(13, null));

        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 11, 2));
        Assert.Equal(13, session.Observation);
        Assert.Equal(2, session.PublishedRevision);
        Assert.Equal(new[] { 12, 13 }, session.LastReplay.Select(step => step.Tick));
        if (!enabled)
        {
            Assert.Null(session.LastRecoveryEvidence);
            return;
        }

        var evidence = Assert.IsType<LocalStateSyncCastSession<int, int>.RecoveryEvidence>(session.LastRecoveryEvidence);
        Assert.Equal((2L, 11, 13, 0L), (evidence.Revision, evidence.BaselineTick, evidence.TargetTick, evidence.TerminalThrough));
        Assert.Equal("Matched", evidence.CompareImport((tick, expected, actual) => tick == expected && expected == actual));
        Assert.Equal(new[] { (12, 1L), (12, 2L) }, evidence.ExpectedInputs);
        Assert.Equal("Matched", evidence.CompareLedger(session.LastReplay).Status);
        Assert.Equal("NotVerified", evidence.CompareReplay(session.LastReplay, null!).Status);
        var agreement = evidence.CompareReplay(session.LastReplay, (tick, actual) => actual == tick);
        Assert.Equal("Matched", agreement.Status);
        Assert.Equal(2, agreement.MatchedTicks);
        var difference = evidence.CompareReplay(session.LastReplay, (tick, actual) => actual == (tick == 13 ? 14 : tick));
        Assert.Equal("Different", difference.Status);
        Assert.Equal(13, difference.FirstDifferentTick);
        Assert.Equal(1, difference.MatchedTicks);
        var partial = evidence.CompareReplay(session.LastReplay, (tick, actual) => tick == 12 ? null : actual == tick);
        Assert.Equal("NotComparable", partial.Status);
        Assert.Equal(12, partial.FirstUncomparableTick);
        Assert.Equal(1, partial.MatchedTicks);
        var differenceAfterGap = evidence.CompareReplay(session.LastReplay, (tick, actual) => tick == 12 ? null : false);
        Assert.Equal("Different", differenceAfterGap.Status);
        Assert.Equal(12, differenceAfterGap.FirstUncomparableTick);
        Assert.Equal(13, differenceAfterGap.FirstDifferentTick);

        var missing = session.LastReplay.ToArray();
        missing[0].Commands = new[] { missing[0].Commands[0] };
        Assert.Equal(("Different", (int?)12, (long?)2, (long?)null), evidence.CompareLedger(missing));
        missing[0].Commands = new LocalStateSyncTickCommand[] { new(11, 1, 1, 1, 0), new(12, 2, 1, 0, 1) };
        Assert.Equal(("Different", (int?)12, (long?)1, (long?)1), evidence.CompareLedger(missing));
        Assert.Equal("NotComparable", evidence.CompareLedger(missing.Skip(1).ToArray()).Status);
        Assert.Equal("NotVerified", evidence.CompareReplay(missing.Skip(1).ToArray(), (_, _) =>
            throw new InvalidOperationException("incomplete ledger is not comparable")).Status);
        Assert.Equal("NotVerified", evidence.CompareReplay(missing.Take(0).ToArray(), (_, _) =>
            throw new InvalidOperationException("missing replay is not comparable")).Status);

        var stamp = new LocalStateSyncCastStamp(in scope, 12, 3);
        var badExpectedAnchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 12, 99);
        var terminal = new LocalStateSyncCastTerminalProof(in stamp, 2);
        Assert.Equal(LocalStateSyncCastResult.Published, session.Adopt(in badExpectedAnchor, terminal));
        Assert.Equal("Different", session.LastRecoveryEvidence.CompareImport((_, expected, imported) => expected == imported));
        Assert.Equal(13, session.Observation);
    }

    [Fact]
    public void Unavailable_import_observation_does_not_reject_candidate_or_assert_agreement()
    {
        var scope = BatchScope();
        var candidate = new CandidatePublicationProbe();
        var readCount = 0;
        candidate.AfterRead = () =>
        {
            if (++readCount == 1) throw new InvalidOperationException("diagnostic import observation unavailable");
        };
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => candidate) { CaptureRecoveryEvidence = true };
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 10, 1));
        Assert.Equal(10, session.Observation);
        Assert.Null(session.LastCandidateFailure);
        Assert.Equal("NotComparable", session.LastRecoveryEvidence.CompareImport((_, expected, actual) => expected == actual));
        Assert.Equal("NotRequired", session.LastRecoveryEvidence.CompareReplay(session.LastReplay, (tick, actual) => actual == tick).Status);
    }

    [Theory]
    [InlineData("match")]
    [InlineData("missing")]
    [InlineData("different")]
    public void Recovery_replay_reference_uses_a_continuously_stepped_authority_world(string mode)
    {
        using var authority = new BattleWorld("replay-reference-authority", movement: true);
        var scope = authority.CreateScope();
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta,
                () => BattleWorld.Build("replay-reference-candidate", movement: true)), movementEnabled: true)
            { CaptureRecoveryEvidence = true };
        authority.Step();
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettledRoster(scope, 1), 1, 0));
        authority.Step();
        var delayed = authority.CaptureSettledRoster(scope, 2);
        Assert.True(session.Advance(2, null));
        var reference = new Dictionary<int, LocalStateSyncBattleCastObservation>();
        for (var tick = 3; tick <= 7; tick++)
        {
            float? direction = tick == 3 ? 1f : tick == 6 ? 0f : null;
            authority.Step(moveX: direction);
            reference.Add(tick, authority.CaptureObservation());
            Assert.True(direction.HasValue ? session.AdvanceMovement(tick, tick == 3 ? 1 : 2, direction.Value, 0f) : session.Advance(tick, null));
        }
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, delayed, 2, 0));
        var evidence = session.LastRecoveryEvidence;
        Assert.Equal("Matched", evidence.CompareImport((tick, expected, actual) =>
            expected.Tick == tick && actual.Tick == tick && expected.Position.Equals(actual.Position)));
        Assert.Equal("Matched", evidence.CompareLedger(session.LastReplay).Status);
        Assert.Equal(5, session.LastReplay.Count);
        Assert.Equal(new[] { (3, 1L), (6, 2L) }, evidence.ExpectedInputs);
        Assert.Equal(new[] { 3, 6 }, session.LastReplay.Where(step => step.Commands.Count > 0).Select(step => step.Tick));
        var result = evidence.CompareReplay(session.LastReplay, (tick, actual) =>
        {
            if (mode == "missing" && tick == 4) return null;
            var expected = reference[tick];
            var expectedX = expected.Position.X + (mode == "different" && tick == 5 ? 0.01f : 0f);
            return actual.Tick == expected.Tick && actual.Position.X == expectedX && actual.Position.Z == expected.Position.Z;
        });
        Assert.Equal(mode == "match" ? "Matched" : mode == "missing" ? "NotComparable" : "Different", result.Status);
        Assert.Equal(mode == "match" ? 5 : 4, result.MatchedTicks);
        Assert.Equal(mode == "missing" ? 4 : (int?)null, result.FirstUncomparableTick);
        Assert.Equal(mode == "different" ? 5 : (int?)null, result.FirstDifferentTick);
        Assert.Equal(reference[7].Position, session.Observation.Position);
    }

    [Fact]
    public void Direction_rebase_preserves_spacing_stop_and_original_identity_across_partial_proofs()
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe(), movementEnabled: true)
            { CaptureRecoveryEvidence = true };
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 10, 1));
        Assert.True(session.AdvanceBatch(in scope, 11, [new(11, 1, 1, 1, 0), new(11, 2, 1, 0, 1)]));
        Assert.True(session.Advance(12, null));
        Assert.True(session.AdvanceMovement(13, 3, 0, 0));
        for (var tick = 14; tick <= 18; tick++) Assert.True(session.Advance(tick, null));

        foreach (var (baseline, revision) in new[] { (13, 2), (14, 3) })
        {
            Assert.Equal(LocalStateSyncCastResult.Published, Commit(baseline, revision, 1));
            Assert.Equal(2, session.PendingCount);
            Assert.Equal(1, session.TerminalThrough);
            Assert.Equal(18, session.ClockTick);
            Assert.Equal(3, session.LastInputSequence);
            Assert.Equal("NotComparable", session.LastRecoveryEvidence.CompareLedger(session.LastReplay).Status);
            var replay = session.LastReplay.Where(step => step.Input.HasValue).ToArray();
            Assert.Equal(new[] { baseline + 1, baseline + 3 }, replay.Select(step => step.Tick));
            var move = Assert.Single(replay[0].Commands);
            var stop = Assert.Single(replay[1].Commands);
            Assert.Equal((11, 2L, 1f), (move.Tick, move.Sequence, move.Move!.Value.MoveZ));
            Assert.Equal((13, 3L, 0f, 0f), (stop.Tick, stop.Sequence, stop.Move!.Value.MoveX, stop.Move.Value.MoveZ));
        }

        Assert.Equal(LocalStateSyncCastResult.Published, Commit(15, 4, 3));
        Assert.Empty(session.LastReplay.SelectMany(step => step.Commands));
        Assert.Equal(0, session.PendingCount);
        Assert.True(session.AdvanceMovement(19, 4, 1, 0));

        LocalStateSyncCastResult Commit(int tick, long revision, long through)
        {
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through));
        }
    }

    [Theory]
    [InlineData("mixed")]
    [InlineData("collision")]
    [InlineData("overtake")]
    [InlineData("expired")]
    [InlineData("empty-only")]
    public void Direction_rebase_rejects_unsafe_plans_before_creation(string defect)
    {
        var scope = BatchScope();
        var builds = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope,
            () => { builds++; return new BatchWorldProbe(); }, movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 10, 1));
        var press = BatchPress(11, 1);
        Assert.True(defect == "mixed"
            ? session.AdvanceBatch(in scope, 11, [new(in press), new(11, 2, 1, 1, 0)])
            : session.AdvanceMovement(11, 1, 1, 0));
        for (var tick = 12; tick <= (defect == "expired" ? 43 : 17); tick++)
        {
            Assert.True((defect, tick) switch
            {
                ("collision", 14) => session.AdvanceMovement(tick, 2, 0, 0),
                ("overtake", 13) => session.AdvanceMovement(tick, 2, 0, 0),
                ("overtake", 15) => session.Advance(tick, BatchPress(tick, 3)),
                _ => session.Advance(tick, null)
            });
        }
        var stamp = new LocalStateSyncCastStamp(in scope, 13, 2);
        var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 13, 13);
        var through = defect == "mixed" ? 1 : 0;
        var expected = session.PendingCount - through;
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, session.Adopt(in anchor,
            new LocalStateSyncCastTerminalProof(in stamp, through), requireInputFreeReplay: defect == "empty-only"));
        Assert.Equal(defect == "empty-only" ? LocalStateSyncCastRecoveryFailure.InputFreeReplayRequired :
            LocalStateSyncCastRecoveryFailure.PendingInputBeforeBaseline, session.LastRecoveryFailure);
        Assert.Equal(1, builds);
        Assert.Equal(expected, session.PendingCount);
        Assert.Equal(through, session.TerminalThrough);
        Assert.Empty(session.LastReplay);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Overtaken_input_stays_pending_until_terminal_and_is_not_reissued_on_resume(bool movement)
    {
        var scope = BatchScope();
        var worlds = new List<BatchWorldProbe>();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
        {
            var world = new BatchWorldProbe();
            worlds.Add(world);
            return world;
        }, movementEnabled: true);

        Assert.Equal(LocalStateSyncCastResult.Published, Commit(334, 179, 1));
        Assert.True(movement
            ? session.AdvanceBatch(in scope, 335, [new(335, 2, 1, 1, 0)])
            : session.Advance(335, BatchPress(335, 2)));
        for (var tick = 336; tick <= 339; tick++) Assert.True(session.Advance(tick, null));
        Assert.True(session.HasPrediction);
        Assert.Equal(2, Assert.Single(worlds[0].Steps[0]).Sequence);

        if (movement)
        {
            Assert.Equal(LocalStateSyncCastResult.Published, Commit(336, 181, 1));
            Assert.Equal(1, session.PendingCount);
            Assert.Equal(1, session.TerminalThrough);
            var replay = Assert.Single(session.LastReplay, step => step.Input.HasValue);
            Assert.Equal(337, replay.Tick);
            Assert.Equal(335, Assert.Single(replay.Commands).Tick);
            Assert.Equal(2L, replay.Input);
        }
        else
        {
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Commit(336, 181, 1));
            Assert.Equal(LocalStateSyncCastRecoveryFailure.PendingInputBeforeBaseline, session.LastRecoveryFailure);
            Assert.False(session.HasPrediction);
        }
        var beforeFallback = movement ? 2 : 1;
        Assert.Equal(beforeFallback, worlds.Count);
        foreach (var (tick, snapshot, nextClock) in new[] { (353, 198, 374), (363, 208, 387) })
        {
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Commit(tick, snapshot, 1));
            Assert.Equal(LocalStateSyncCastRecoveryFailure.PendingInputBeforeBaseline, session.LastRecoveryFailure);
            Assert.Equal(tick, session.AuthorityTick);
            Assert.Equal(1, session.TerminalThrough);
            Assert.Equal(1, session.PendingCount);
            Assert.False(session.HasPrediction);
            Assert.False(session.HasInputBarrier);
            Assert.Empty(session.LastReplay);
            Assert.Equal(beforeFallback, worlds.Count);
            Assert.Equal(session.ClockTick - tick, session.RetainedTickCount);
            for (var step = session.ClockTick + 1; step <= nextClock; step++) Assert.True(session.Advance(step, null));
        }

        Assert.Equal(LocalStateSyncCastResult.Published, Commit(366, 211, 2));
        Assert.True(session.HasPrediction);
        Assert.Equal(2, session.TerminalThrough);
        Assert.Equal(0, session.PendingCount);
        Assert.Equal(beforeFallback + 1, worlds.Count);
        Assert.Equal(Enumerable.Range(367, 21), worlds[^1].Steps.Select(step => step.Tick));
        Assert.All(worlds[^1].Steps, step => Assert.Empty(step));

        LocalStateSyncCastResult Commit(int tick, long snapshot, long through)
        {
            var stamp = new LocalStateSyncCastStamp(in scope, tick, snapshot);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through),
                retainPredictionUntilReady: true, withdrawPreviousOnFailure: true);
        }
    }

    [Theory]
    [InlineData(334, true)]
    [InlineData(335, false)]
    [InlineData(336, false)]
    public void Only_a_press_strictly_after_the_baseline_can_replay_at_its_original_tick(int baseline, bool canReplay)
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe());
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 334, 1));
        Assert.True(session.Advance(335, BatchPress(335, 1)));
        Assert.True(session.Advance(336, null));
        var result = CommitProbe(session, baseline, 2);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(0, session.TerminalThrough);
        Assert.Equal(canReplay, session.HasPrediction);
        if (!canReplay)
        {
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, result);
            Assert.Equal(LocalStateSyncCastRecoveryFailure.PendingInputBeforeBaseline, session.LastRecoveryFailure);
            Assert.Empty(session.LastReplay);
            return;
        }

        Assert.Equal(LocalStateSyncCastResult.Published, result);
        Assert.Equal(2, session.LastReplay.Count);
        Assert.Equal(335, session.LastReplay[0].Tick);
        Assert.Equal(1, Assert.Single(session.LastReplay[0].Commands).Sequence);
        Assert.Empty(session.LastReplay[1].Commands);
    }

    [Theory]
    [InlineData("terminal", "TerminalProof", 0)]
    [InlineData("history", "HistoryWindow", 0)]
    [InlineData("pending", "PendingInputBeforeBaseline", 1)]
    [InlineData("input-free", "InputFreeReplayRequired", 1)]
    public void Recovery_diagnostics_explain_authority_fallback_without_consuming_pending_input(
        string failure, string reason, int pending)
    {
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, 1, 1);
        var builds = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
        {
            builds++;
            return new CandidatePublicationProbe();
        });
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 1, 1));
        if (pending != 0)
            Assert.True(session.Advance(2, new SkillInputEvent(1, SkillInputPhase.Press, targetFrame: 2, inputSequence: 1)));
        if (failure == "history")
            for (var tick = 2; tick <= 34; tick++) Assert.True(session.Advance(tick, null));

        var stamp = new LocalStateSyncCastStamp(in scope, failure == "pending" ? 2 : 1, 2);
        var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, stamp.Tick, stamp.Tick);
        var proof = new LocalStateSyncCastTerminalProof(in stamp, 0);
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, session.Adopt(in anchor,
            failure == "terminal" ? null : proof, requireInputFreeReplay: failure == "input-free"));
        Assert.Equal(reason, session.LastRecoveryFailure.ToString());
        Assert.Null(session.LastCandidateFailure);
        Assert.Null(session.LastRecoveryTiming);
        Assert.False(session.HasPrediction);
        Assert.Equal(pending, session.PendingCount);
        Assert.Equal(0, session.TerminalThrough);
        Assert.Equal(1, builds);

        Assert.Equal(LocalStateSyncCastResult.Ignored, session.Adopt(in anchor, proof));
        Assert.Equal(reason, session.LastRecoveryFailure.ToString());
    }

    [Theory]
    [InlineData("create", "CandidateCreation")]
    [InlineData("restore", "CandidateRestore")]
    [InlineData("replay", "Replay")]
    [InlineData("validation", "ReplayValidation")]
    [InlineData("read", "Observation")]
    public void Recovery_diagnostics_keep_failure_phase_and_release_only_the_failed_candidate(string failure, string reason)
    {
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, 1, 1);
        var previous = new CandidatePublicationProbe();
        var rejected = new CandidatePublicationProbe();
        Action fail = () => throw new InvalidOperationException("injected recovery failure");
        if (failure == "restore") rejected.AfterRestore = fail;
        if (failure == "replay") rejected.AfterStep = fail;
        if (failure == "read") rejected.AfterRead = fail;
        var builds = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
        {
            if (++builds == 1) return previous;
            if (failure == "create") fail();
            return rejected;
        }) { MeasureRecovery = true };
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 1, 1));
        if (failure != "read") Assert.True(session.Advance(2, null));
        var stamp = new LocalStateSyncCastStamp(in scope, 1, 2);
        var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 1, 1);
        var proof = new LocalStateSyncCastTerminalProof(in stamp, 0);

        Assert.Equal(LocalStateSyncCastResult.CandidateFailed, session.Adopt(in anchor, proof,
            retainPredictionUntilReady: true, requireInputFreeReplay: failure == "validation"));
        Assert.Equal(reason, session.LastRecoveryFailure.ToString());
        Assert.NotNull(session.LastCandidateFailure);
        Assert.Null(session.LastRecoveryTiming);
        Assert.Same(previous, session.PublishedWorld);
        Assert.Equal(0, previous.DisposeCount);
        Assert.Equal(failure == "create" ? 0 : 1, rejected.DisposeCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Recovery_cost_includes_candidate_creation_and_separates_release_without_changing_replay(bool releaseFails)
    {
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, 1, 1);
        var previous = new CandidatePublicationProbe();
        var candidate = new CandidatePublicationProbe();
        long factoryElapsed = 0, releaseElapsed = 0;
        var builds = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
        {
            var started = Stopwatch.GetTimestamp();
            var next = ++builds == 1 ? previous : candidate;
            factoryElapsed = Stopwatch.GetTimestamp() - started;
            return next;
        });
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 1, 1));
        Assert.Null(session.LastRecoveryTiming);
        Assert.True(session.Advance(2, null));
        previous.AfterDispose = () =>
        {
            var started = Stopwatch.GetTimestamp();
            Assert.Same(candidate, session.PublishedWorld);
            releaseElapsed = Stopwatch.GetTimestamp() - started;
            if (releaseFails) throw new InvalidOperationException("injected old world disposal failure");
        };
        session.MeasureRecovery = true;
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 1, 2, keepPrevious: true));
        var timing = session.LastRecoveryTiming!.Value;
        Assert.True(timing.Create >= factoryElapsed);
        Assert.True(timing.Restore >= timing.Create);
        Assert.True(timing.Release >= releaseElapsed);
        Assert.True(timing.Publish >= 0 && timing.Replay >= 0);
        Assert.Equal(1, timing.ReplayTicks);
        Assert.Equal(2, session.Observation);
        Assert.Equal(releaseFails ? LocalStateSyncCastRecoveryFailure.PublishedWorldRelease :
            LocalStateSyncCastRecoveryFailure.None, session.LastRecoveryFailure);
        Assert.Equal(releaseFails, session.LastCandidateFailure != null);
        Assert.Equal(1, previous.DisposeCount);
    }

    [Fact]
    public void Reentrant_commit_during_release_keeps_the_newer_recovery_measurement()
    {
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, 1, 1);
        var previous = new CandidatePublicationProbe();
        var builds = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope,
            () => ++builds == 1 ? previous : new CandidatePublicationProbe()) { MeasureRecovery = true };
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 1, 1));
        Assert.True(session.Advance(2, null));
        (long Restore, long Replay, int ReplayTicks, long Publish, long Create, long Release)? nestedTiming = null;
        previous.AfterDispose = () =>
        {
            Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 2, 3));
            nestedTiming = session.LastRecoveryTiming;
        };
        Assert.Equal(LocalStateSyncCastResult.Ignored, CommitProbe(session, 1, 2, keepPrevious: true));
        Assert.NotNull(nestedTiming);
        Assert.Equal(nestedTiming, session.LastRecoveryTiming);
        Assert.Equal(0, session.LastRecoveryTiming!.Value.ReplayTicks);
        Assert.Equal(LocalStateSyncCastRecoveryFailure.None, session.LastRecoveryFailure);
    }
}
