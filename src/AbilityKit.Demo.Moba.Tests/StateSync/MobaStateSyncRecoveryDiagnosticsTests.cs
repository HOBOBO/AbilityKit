using System.Diagnostics;
using AbilityKit.Game.Flow;
using AbilityKit.Protocol.Moba;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

public sealed partial class MobaStateSyncBattleWorldCandidateTests
{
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
