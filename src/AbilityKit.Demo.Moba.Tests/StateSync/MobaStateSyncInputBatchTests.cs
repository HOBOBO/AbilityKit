using System.Text.Json;
using System.Text.Json.Serialization;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Flow;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

public sealed partial class MobaStateSyncBattleWorldCandidateTests
{
    [Theory]
    [InlineData(4, 1)]
    [InlineData(32, 8)]
    public void Continuous_authority_movement_keeps_a_rolling_barrier_until_the_final_stop_is_terminal(
        int pulses, int lag)
    {
        var scope = BatchScope();
        var options = new LocalStateSyncPredictionClock.Options(1d / 32, 1d / 32, 1);
        var clock = new LocalStateSyncPredictionClock(in scope, in options);
        var worlds = new List<BatchWorldProbe>();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
        {
            var world = new BatchWorldProbe();
            worlds.Add(world);
            return world;
        }, movementEnabled: true);
        Assert.True(clock.ObserveSnapshot(in scope, 1, 100, 10));
        Assert.True(clock.ObserveRoundTrip(in scope, 1, .125, 10));
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 100, 1));
        for (var step = 1; step <= pulses + lag; step++)
        {
            var tick = 100 + step;
            var now = 10 + step / 32d;
            if (step <= pulses)
            {
                Assert.True(clock.ObserveRoundTrip(in scope, 2L * step, .875, now));
                Assert.Equal(LocalStateSyncPredictionClock.PauseReason.LeadLimit, clock.Evaluate(now, session.ClockTick).Reason);
                var direction = step == pulses ? 0 : step <= pulses / 2 ? 1 : -1;
                Assert.True(session.RecordAuthorityInputs(in scope, tick, [new(tick, step, 1, direction, 0)]));
                Assert.Equal(tick - 1, session.ClockTick);
            }
            Assert.True(clock.ObserveSnapshot(in scope, step + 1, tick, now));
            Assert.True(clock.ObserveRoundTrip(in scope, 2L * step + 1, .125, now));
            var available = clock.Evaluate(now, session.ClockTick).Available;
            Assert.True(available);
            var through = Math.Max(0, step - lag);
            var stamp = new LocalStateSyncCastStamp(in scope, tick, step + 1);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
            var result = session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through),
                retainPredictionUntilReady: available, withdrawPreviousOnFailure: true, allowPrediction: available);
            var blocked = through < pulses;
            Assert.Equal(blocked ? LocalStateSyncCastResult.AuthorityOnly : LocalStateSyncCastResult.Published, result);
            Assert.Equal(blocked ? LocalStateSyncCastRecoveryFailure.InputBarrier : LocalStateSyncCastRecoveryFailure.None,
                session.LastRecoveryFailure);
            Assert.Equal(blocked, session.HasInputBarrier);
            Assert.Equal(Math.Min(step, pulses) - through, session.PendingCount);
            Assert.Equal(through, session.TerminalThrough);
            Assert.Equal(blocked ? 1 : 2, worlds.Count);
            Assert.Empty(session.LastReplay);
        }
        Assert.All(worlds, world => Assert.Empty(world.Steps));
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void Candidate_cost_crossing_lead_cap_blocks_only_until_terminal_and_fresh_budget(
        int creationTicks, bool paused)
    {
        var scope = BatchScope();
        const double delta = 1d / 32;
        var options = new LocalStateSyncPredictionClock.Options(delta, 2 * delta, 1);
        var clock = new LocalStateSyncPredictionClock(in scope, in options);
        var now = 10d;
        var worlds = new List<BatchWorldProbe>();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
        {
            if (worlds.Count == 0) now += creationTicks * delta;
            var world = new BatchWorldProbe();
            worlds.Add(world);
            return world;
        }, movementEnabled: true);
        Assert.True(clock.ObserveRoundTrip(in scope, 1, 18 * delta, now));
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(1, 100, 0));
        Assert.True(session.HasPrediction);
        var decision = clock.Evaluate(now, session.ClockTick);
        Assert.Equal(paused ? LocalStateSyncPredictionClock.PauseReason.LeadLimit :
            LocalStateSyncPredictionClock.PauseReason.None, decision.Reason);
        Assert.Equal(20 + creationTicks, clock.ReadTiming(now)!.Value.EstimatedLeadTicks!.Value);
        if (paused)
        {
            session.Suspend();
            Assert.True(session.RecordAuthorityInputs(in scope, 101, [new(101, 1, 1, 1, 0)]));
            Assert.Equal(100, session.ClockTick);
            Assert.Equal(0, session.RetainedTickCount);
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(2, 101, 0));
            Assert.Equal(LocalStateSyncCastRecoveryFailure.InputBarrier, session.LastRecoveryFailure);
            Assert.True(session.HasInputBarrier);
            Assert.Empty(Assert.Single(worlds).Steps);
        }
        else
        {
            Assert.Equal(5, decision.Steps);
            Assert.True(session.AdvanceMovement(101, 1, 1, 0));
            Assert.False(session.HasInputBarrier);
            Assert.Single(Assert.Single(worlds).Steps);
        }

        Assert.True(clock.Evaluate(now, session.ClockTick).Steps >= 2);
        Assert.True(session.AdvanceMovement(102, 2, 0, 0));
        Assert.True(session.Advance(103, null));
        now += 2 * delta;
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(3, 102, 1));
        Assert.False(session.HasInputBarrier);
        Assert.Equal(1, session.TerminalThrough);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(2, worlds.Count);
        var replay = Assert.Single(worlds[1].Steps);
        Assert.Equal(103, replay.Tick);
        var stop = Assert.Single(replay);
        Assert.Equal((102, 2L, 0f, 0f), (stop.Tick, stop.Sequence, stop.Move!.Value.MoveX, stop.Move.Value.MoveZ));

        LocalStateSyncCastResult Deliver(long revision, int tick, long through)
        {
            Assert.True(clock.ObserveSnapshot(in scope, revision, tick, now));
            var available = clock.Evaluate(now, session.ClockTick).Available;
            Assert.True(available);
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through),
                retainPredictionUntilReady: available, withdrawPreviousOnFailure: true, allowPrediction: available);
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Clock_and_terminal_must_both_recover_before_replaying_only_unconfirmed_movement(
        bool expireRoundTrip, bool spareTick)
    {
        var scope = BatchScope();
        var options = new LocalStateSyncPredictionClock.Options(1d / 32, 1d / 32, 1);
        var clock = new LocalStateSyncPredictionClock(in scope, in options);
        var worlds = new List<BatchWorldProbe>();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
        {
            var candidate = new BatchWorldProbe();
            worlds.Add(candidate);
            return candidate;
        }, movementEnabled: true);
        Assert.True(clock.ObserveSnapshot(in scope, 1, 100, 10));
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 100, 1));
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.AwaitingRoundTrip, clock.Evaluate(10, 100).Reason);
        session.Suspend();
        Assert.True(session.RecordAuthorityInputs(in scope, 101, [new(101, 1, 1, 1, 0)]));
        Assert.True(session.RecordAuthorityInputs(in scope, 101, [new(101, 2, 1, 0, 0)]));
        Assert.Equal(100, session.ClockTick);
        Assert.Equal(0, session.RetainedTickCount);

        Assert.True(clock.ObserveRoundTrip(in scope, 1, .125, 10.125));
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(2, 101, 1, 10.125));
        Assert.True(clock.LastDecision.Available);
        Assert.Equal(LocalStateSyncCastRecoveryFailure.InputBarrier, session.LastRecoveryFailure);
        Assert.True(session.HasInputBarrier);
        Assert.Equal(1, session.PendingCount);
        Assert.True(clock.Evaluate(10.125, session.ClockTick).Steps >= 2);
        Assert.True(session.AdvanceBatch(in scope, 102, [new(102, 3, 1, -1, 0)]));
        if (spareTick) Assert.True(session.Advance(103, null));
        Assert.Empty(Assert.Single(worlds).Steps);

        var now = expireRoundTrip ? 20 : 10.25;
        var result = Deliver(3, 102, 2, now);
        Assert.False(session.HasInputBarrier);
        Assert.Equal(2, session.TerminalThrough);
        Assert.Equal(1, session.PendingCount);
        if (expireRoundTrip || !spareTick)
        {
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, result);
            Assert.False(session.HasPrediction);
            Assert.Single(worlds);
            if (expireRoundTrip)
            {
                Assert.Equal(LocalStateSyncPredictionClock.PauseReason.RoundTripExpired, clock.LastDecision.Reason);
                Assert.Equal(LocalStateSyncCastRecoveryFailure.PredictionPaused, session.LastRecoveryFailure);
                Assert.True(clock.ObserveRoundTrip(in scope, 2, .125, now));
                result = Deliver(4, 102, 2, now + .03125);
            }
            else
            {
                Assert.Equal(LocalStateSyncCastRecoveryFailure.PendingInputBeforeBaseline, session.LastRecoveryFailure);
                result = Deliver(4, 103, 3, now + .03125);
            }
        }
        Assert.Equal(LocalStateSyncCastResult.Published, result);
        Assert.Equal(2, worlds.Count);
        if (spareTick)
        {
            var step = Assert.Single(worlds[1].Steps);
            Assert.Equal(103, step.Tick);
            var command = Assert.Single(step);
            Assert.Equal(102, command.Tick);
            Assert.Equal(3, command.Sequence);
            Assert.Equal(2, session.TerminalThrough);
        }
        else
        {
            Assert.Empty(worlds[1].Steps);
            Assert.Equal(0, session.PendingCount);
        }

        LocalStateSyncCastResult Deliver(long revision, int tick, long through, double received)
        {
            Assert.True(clock.ObserveSnapshot(in scope, revision, tick, received));
            var available = clock.Evaluate(received, session.ClockTick).Available;
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through),
                retainPredictionUntilReady: available, withdrawPreviousOnFailure: true, allowPrediction: available);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Consecutive_snapshots_can_skip_intermediate_world_without_skipping_terminal_or_stop_replay(bool regressTerminal)
    {
        var scope = BatchScope();
        var eager = Run(true);
        var deferred = Run(false);
        Assert.Equal(3, eager.Created);
        Assert.Equal(2, deferred.Created);
        Assert.Equal(eager.Replay, deferred.Replay);

        (int Created, (int Tick, int OriginalTick, long Sequence) Replay) Run(bool buildIntermediate)
        {
            var created = 0;
            using var session = new LocalStateSyncCastSession<int, int>(in scope,
                () => { created++; return new BatchWorldProbe(); }, movementEnabled: true);
            Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 100, 1));
            Assert.True(session.AdvanceMovement(101, 1, 1, 0));
            Assert.True(session.AdvanceMovement(102, 2, 0, 0));
            Assert.True(session.Advance(103, null));
            Assert.Equal(buildIntermediate ? LocalStateSyncCastResult.Published : LocalStateSyncCastResult.AuthorityOnly,
                Deliver(101, 2, 1, buildIntermediate));
            Assert.Equal(1, session.TerminalThrough);
            Assert.Equal(1, session.PendingCount);
            if (regressTerminal)
            {
                Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(101, 3, 0, true));
                Assert.Equal(LocalStateSyncCastRecoveryFailure.TerminalProof, session.LastRecoveryFailure);
                Assert.False(session.HasPrediction);
                Assert.Equal(1, session.TerminalThrough);
            }
            Assert.Equal(LocalStateSyncCastResult.Published, Deliver(102, 4, 1, true));
            Assert.Equal(102, session.AuthorityTick);
            Assert.Equal(103, session.ClockTick);
            Assert.Equal(1, session.PendingCount);
            var replay = Assert.Single(session.LastReplay);
            var stop = Assert.Single(replay.Commands);
            Assert.Equal((103, 102, 2L), (replay.Tick, stop.Tick, stop.Sequence));
            Assert.Equal((0f, 0f), (stop.Move!.Value.MoveX, stop.Move.Value.MoveZ));
            return (created, (replay.Tick, stop.Tick, stop.Sequence));

            LocalStateSyncCastResult Deliver(int tick, long revision, long through, bool predict)
            {
                var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
                return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through),
                    retainPredictionUntilReady: predict, withdrawPreviousOnFailure: true, allowPrediction: predict);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Consecutive_snapshots_with_intervening_input_expose_the_intermediate_world(bool buildIntermediate)
    {
        var scope = BatchScope();
        var worlds = new List<BatchWorldProbe>();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
        {
            var world = new BatchWorldProbe();
            worlds.Add(world);
            return world;
        }, movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 100, 1));
        var stamp = new LocalStateSyncCastStamp(in scope, 101, 2);
        var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 101, 101);
        Assert.Equal(buildIntermediate ? LocalStateSyncCastResult.Published : LocalStateSyncCastResult.AuthorityOnly,
            session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 0),
                retainPredictionUntilReady: buildIntermediate, withdrawPreviousOnFailure: true, allowPrediction: buildIntermediate));
        Assert.True(session.AdvanceMovement(102, 1, 1, 0));
        Assert.Equal(102, session.ClockTick);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(buildIntermediate ? 102 : 101, session.PublishedTick);
        Assert.Equal(buildIntermediate ? 1 : 0, worlds.Sum(world => world.Steps.Count));
        stamp = new LocalStateSyncCastStamp(in scope, 102, 3);
        anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 102, 102);
        Assert.Equal(LocalStateSyncCastResult.Published, session.Adopt(in anchor,
            new LocalStateSyncCastTerminalProof(in stamp, 1), retainPredictionUntilReady: true, withdrawPreviousOnFailure: true));
        Assert.Equal(1, session.TerminalThrough);
        Assert.Equal(0, session.PendingCount);
    }

    [Theory]
    [InlineData(742, 747, 756)]
    [InlineData(868, 872, 876)]
    public void Overtaken_move_without_room_then_overlapping_stops_waits_for_terminal(int moveTick, int baseline, int nextBaseline)
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe(), movementEnabled: true);
        var trace = session.UsageTrace = new LocalStateSyncCastSession<int, int>.CandidateUsageTrace();
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, moveTick - 1, 1));
        Assert.True(session.AdvanceMovement(moveTick, 1, 1, 0));
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(baseline, 2, 0));
        Assert.Equal(LocalStateSyncCastRecoveryFailure.PendingInputBeforeBaseline, session.LastRecoveryFailure);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(baseline, session.ClockTick);

        for (var offset = 1; offset <= 16; offset++)
        {
            var tick = baseline + offset;
            Assert.True(offset is 1 or 6 or 11
                ? session.AdvanceMovement(tick, 2 + offset / 5, 0, 0)
                : session.Advance(tick, null));
        }
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(nextBaseline, 3, 0));
        Assert.Equal(LocalStateSyncCastRecoveryFailure.PendingInputBeforeBaseline, session.LastRecoveryFailure);
        Assert.Equal(4, session.PendingCount);
        Assert.Equal(0, session.TerminalThrough);
        Assert.False(session.HasPrediction);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(baseline + 16, 4, 4));
        Assert.Equal(4, session.TerminalThrough);
        Assert.Equal(0, session.PendingCount);
        Assert.DoesNotContain(trace.Movements, row => row.Kind == "Replayed");

        LocalStateSyncCastResult Deliver(int tick, long revision, long through)
        {
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Immediate_rebuild_rebases_nonzero_movement_only_before_terminal(long through)
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe(), movementEnabled: true);
        var trace = session.UsageTrace = new LocalStateSyncCastSession<int, int>.CandidateUsageTrace();
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 100, 1));
        Assert.True(session.AdvanceMovement(101, 1, 1, 0));
        Assert.True(session.Advance(102, null));
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(101, 2, through));
        Assert.Equal(2, session.PublishedRevision);
        Assert.Equal(through, session.TerminalThrough);
        Assert.Equal(through == 0 ? 1 : 0, session.PendingCount);
        var commands = session.LastReplay.SelectMany(step => step.Commands);
        if (through == 0)
        {
            var command = Assert.Single(commands);
            Assert.Equal((1L, 101, 1f), (command.Sequence, command.Tick, command.Move!.Value.MoveX));
            var replay = Assert.Single(trace.Movements, row => row.Kind == "Replayed");
            Assert.Equal((2L, 1L, 101, 102, 0L, 1f, false), (replay.Snapshot, replay.Sequence, replay.OriginalTick,
                replay.Tick, replay.TerminalThrough, replay.MoveX, replay.Rejected));
        }
        else Assert.Empty(commands);

        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(102, 3, 1));
        Assert.Equal(0, session.PendingCount);
        Assert.Empty(session.LastReplay.SelectMany(step => step.Commands));
        Assert.Equal(through == 0 ? new[] { "Submitted", "Predicted", "Replayed", "Terminal" }
            : new[] { "Submitted", "Predicted", "Terminal" }, trace.Movements.Select(row => row.Kind));
        var terminal = trace.Movements.Last();
        Assert.Equal((through == 0 ? 3L : 2L, 1L), (terminal.Snapshot, terminal.TerminalThrough));

        LocalStateSyncCastResult Deliver(int tick, long revision, long terminalThrough)
        {
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, terminalThrough),
                retainPredictionUntilReady: true, withdrawPreviousOnFailure: true);
        }
    }

    [Fact]
    public void Deferred_publication_tracks_visible_revision_and_move_until_terminal()
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe(), movementEnabled: true);
        var trace = session.UsageTrace = new LocalStateSyncCastSession<int, int>.CandidateUsageTrace();
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 100, 1));
        Assert.True(session.AdvanceMovement(101, 1, 1, 0));
        Assert.True(session.Advance(102, null));
        Assert.Equal(1, session.PublishedRevision);
        Assert.Equal(LocalStateSyncCastResult.Deferred, Submit(101, 2, 0));
        Assert.Equal(0, session.PublishedRevision);
        Assert.Equal(LocalStateSyncCastResult.Published, session.RestoreDeferred(2));
        Assert.Equal(2, session.PublishedRevision);
        Assert.Equal(LocalStateSyncCastResult.Ignored, session.RestoreDeferred(2));
        Assert.True(session.Advance(103, null));
        Assert.Equal(2, session.PublishedRevision);
        Assert.Equal(LocalStateSyncCastResult.Deferred, Submit(102, 3, 1));
        Assert.Equal(0, session.PublishedRevision);
        Assert.Equal(LocalStateSyncCastResult.Published, session.RestoreDeferred(3));
        Assert.Equal(3, session.PublishedRevision);
        Assert.Equal(new[] { "Submitted", "Predicted", "Replayed", "Terminal" }, trace.Movements.Select(row => row.Kind));
        var replay = trace.Movements[2];
        Assert.Equal((2L, 1L, 101, 102, 0L, 1f, false), (replay.Snapshot, replay.Sequence, replay.OriginalTick,
            replay.Tick, replay.TerminalThrough, replay.MoveX, replay.Rejected));
        Assert.Equal(1, trace.Movements[3].TerminalThrough);
        session.Suspend();
        Assert.Equal(0, session.PublishedRevision);

        LocalStateSyncCastResult Submit(int tick, long revision, long through)
        {
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through), deferCandidate: true);
        }
    }

    [Fact]
    public void Deferred_candidate_commits_each_terminal_and_restores_only_latest_unconfirmed_stop_once()
    {
        var scope = BatchScope();
        var created = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope,
            () => { created++; return new BatchWorldProbe(); }, movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 100, 1));
        Assert.True(session.AdvanceMovement(101, 1, 1, 0));
        Assert.True(session.AdvanceMovement(102, 2, 0, 0));
        Assert.True(session.Advance(103, null));
        Assert.Equal(LocalStateSyncCastResult.Deferred, Submit(101, 2, 1));
        Assert.Equal(1, session.TerminalThrough);
        Assert.False(session.HasPrediction);
        Assert.Equal(101, session.Observation);
        Assert.Equal(LocalStateSyncCastResult.Deferred, Submit(102, 3, 1));
        Assert.Equal(LocalStateSyncCastResult.Ignored, Submit(101, 2, 1));
        Assert.Equal(LocalStateSyncCastResult.Ignored, session.RestoreDeferred(2));
        Assert.Equal(1, created);
        Assert.Equal(LocalStateSyncCastResult.Published, session.RestoreDeferred(3));
        Assert.Equal(LocalStateSyncCastResult.Ignored, session.RestoreDeferred(3));
        Assert.Equal(2, created);
        Assert.Equal(1, session.PendingCount);
        var replay = Assert.Single(session.LastReplay);
        var stop = Assert.Single(replay.Commands);
        Assert.Equal((103, 102, 2L), (replay.Tick, stop.Tick, stop.Sequence));
        Assert.Equal((0f, 0f), (stop.Move!.Value.MoveX, stop.Move.Value.MoveZ));

        LocalStateSyncCastResult Submit(int tick, long revision, long through)
        {
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through),
                retainPredictionUntilReady: true, withdrawPreviousOnFailure: true, deferCandidate: true);
        }
    }

    [Theory]
    [InlineData("suspend")]
    [InlineData("advance")]
    [InlineData("invalid-terminal")]
    [InlineData("paused")]
    public void Deferred_candidate_is_invalidated_without_resurrecting_a_stale_anchor(string reason)
    {
        var scope = BatchScope();
        var created = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope,
            () => { created++; return new BatchWorldProbe(); });
        var stamp = new LocalStateSyncCastStamp(in scope, 10, 1);
        var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 10, 10);
        Assert.Equal(LocalStateSyncCastResult.Deferred, session.Adopt(in anchor,
            new LocalStateSyncCastTerminalProof(in stamp, 1), deferCandidate: true));
        if (reason == "suspend") Assert.True(session.Suspend());
        else if (reason == "advance") Assert.True(session.Advance(11, null));
        else
        {
            stamp = new LocalStateSyncCastStamp(in scope, 11, 2);
            anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 11, 11);
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, session.Adopt(in anchor,
                new LocalStateSyncCastTerminalProof(in stamp, reason == "paused" ? 1 : 0),
                allowPrediction: reason != "paused", deferCandidate: true));
        }
        Assert.Null(session.DeferredRevision);
        Assert.Equal(LocalStateSyncCastResult.Ignored, session.RestoreDeferred(1));
        Assert.Equal(1, session.TerminalThrough);
        Assert.Equal(0, created);
    }

    [Fact]
    public void Candidate_usage_tracks_published_revision_across_replay_replacement_and_suspension()
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe(), movementEnabled: true);
        Assert.Null(session.UsageTrace);
        var trace = session.UsageTrace = new LocalStateSyncCastSession<int, int>.CandidateUsageTrace();
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 100, 1));
        Assert.True(session.AdvanceMovement(101, 1, 1, 0));
        Assert.True(session.Advance(102, null));
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 100, 2, keepPrevious: true));
        Assert.Equal(2, session.LastReplay.Count);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 100, 3, keepPrevious: true));
        Assert.NotNull(session.PublishedWorld);
        Assert.Equal(102, session.Observation);
        Assert.True(session.Suspend());
        Assert.True(session.Suspend());
        Assert.Null(session.PublishedWorld);
        Assert.Equal(100, session.Observation);
        Assert.Equal(new (long, string)[] {
            (1, "Published"), (1, "InputStep"), (1, "EmptyStep"), (1, "Retired"),
            (2, "Published"), (2, "Retired"),
            (3, "Published"), (3, "WorldRead"), (3, "ObservationRead"), (3, "Retired")
        }, trace.Events.Select(entry => (entry.Snapshot, entry.Kind)));
    }

    [Fact]
    public void Clock_pause_accepts_only_valid_terminal_without_constructing_candidate_or_losing_unconfirmed_inputs()
    {
        var scope = BatchScope();
        var created = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => { created++; return new BatchWorldProbe(); });
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 10, 1));
        Assert.True(session.Advance(11, BatchPress(11, 1)));
        Assert.True(session.Advance(12, BatchPress(12, 2)));
        var stamp = new LocalStateSyncCastStamp(in scope, 11, 2);
        var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 11, 11);
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, session.Adopt(in anchor,
            new LocalStateSyncCastTerminalProof(in stamp, 1), allowPrediction: false));
        Assert.Equal(LocalStateSyncCastRecoveryFailure.PredictionPaused, session.LastRecoveryFailure);
        Assert.False(session.HasPrediction);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(1, session.TerminalThrough);
        Assert.Equal(1, created);
        stamp = new LocalStateSyncCastStamp(in scope, 11, 3);
        anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 11, 11);
        Assert.Equal(LocalStateSyncCastResult.Published, session.Adopt(in anchor,
            new LocalStateSyncCastTerminalProof(in stamp, 1)));
        Assert.Equal(2, created);
        Assert.Equal(2, Assert.Single(Assert.Single(session.LastReplay).Commands).Sequence);
    }

    [Fact]
    public void Authority_barrier_uses_original_ledger_and_never_dispatches_unknown_or_partial_batch()
    {
        var scope = BatchScope();
        var worlds = new List<BatchWorldProbe>();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
        {
            var world = new BatchWorldProbe(); worlds.Add(world); return world;
        }, movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 10, 1));
        Assert.True(session.AdvanceBatch(in scope, 11, [new(11, 1, 1, 1, 0),
            new(11, 2, 1, LocalStateSyncInputBarrier.UnsupportedCommand)]));
        Assert.False(session.HasPrediction);
        Assert.True(session.HasInputBarrier);
        Assert.Equal(2, session.PendingCount);
        Assert.Empty(worlds[0].Steps);
        Assert.True(session.Advance(12, BatchPress(12, 3)));
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Adopt(11, 2, 1));
        Assert.Equal(LocalStateSyncCastRecoveryFailure.InputBarrier, session.LastRecoveryFailure);
        Assert.Equal(2, session.PendingCount);
        Assert.Single(worlds);
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Adopt(11, 3, 4));
        Assert.Equal(1, session.TerminalThrough);
        Assert.Equal(LocalStateSyncCastResult.Published, Adopt(11, 4, 2));
        Assert.False(session.HasInputBarrier);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(3, Assert.Single(Assert.Single(worlds[1].Steps)).Sequence);

        LocalStateSyncCastResult Adopt(int tick, long revision, long through)
        {
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through));
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void Movement_rebase_window_depends_on_which_inputs_are_terminal_when_pause_barrier_clears(
        long terminalThrough, int expectedMoves)
    {
        var scope = BatchScope();
        var created = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
        {
            created++;
            return new BatchWorldProbe();
        }, movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 10, 1));
        Assert.True(session.RecordAuthorityInputs(in scope, 11, [new(11, 1, 1, 1, 0)]));
        Assert.True(session.AdvanceMovement(11, 2, -1, 0));
        Assert.True(session.Advance(12, null));
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(2, 0));
        Assert.Equal(LocalStateSyncCastRecoveryFailure.InputBarrier, session.LastRecoveryFailure);
        Assert.Equal(2, session.PendingCount);
        Assert.Equal(1, created);
        Assert.Empty(session.LastReplay);

        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(3, terminalThrough));
        Assert.False(session.HasInputBarrier);
        Assert.Equal(2, created);
        Assert.Equal(terminalThrough, session.TerminalThrough);
        Assert.Equal(expectedMoves, session.PendingCount);
        var step = Assert.Single(session.LastReplay);
        Assert.Equal(12, step.Tick);
        Assert.Equal(expectedMoves, step.Commands.Count);
        if (expectedMoves != 0)
        {
            var command = Assert.Single(step.Commands);
            Assert.Equal(2, command.Sequence);
            Assert.Equal(11, command.Tick);
            Assert.True(command.Move.HasValue);
            Assert.Equal(-1f, command.Move.Value.MoveX);
        }

        LocalStateSyncCastResult Deliver(long revision, long through)
        {
            var stamp = new LocalStateSyncCastStamp(in scope, 11, revision);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 11, 11);
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(0)]
    public void Paused_movement_renews_barrier_only_when_another_authority_input_is_recorded(int? nextDirection)
    {
        var scope = BatchScope();
        var worlds = new List<BatchWorldProbe>();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
        {
            var world = new BatchWorldProbe();
            worlds.Add(world);
            return world;
        }, movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 10, 1));
        Assert.True(session.RecordAuthorityInputs(in scope, 11, [new(11, 1, 1, 1, 0)]));
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(11, 2, 0));
        Assert.Equal(LocalStateSyncCastRecoveryFailure.InputBarrier, session.LastRecoveryFailure);
        if (nextDirection is int direction)
            Assert.True(session.RecordAuthorityInputs(in scope, 12, [new(12, 2, 1, direction, 0)]));
        Assert.Equal(11, session.ClockTick);
        Assert.Equal(0, session.RetainedTickCount);

        var replaySequence = nextDirection.HasValue ? 3L : 2L;
        Assert.True(session.AdvanceMovement(12, replaySequence, 0, 1));
        Assert.True(session.Advance(13, null));
        var result = Deliver(12, 3, 1);
        if (nextDirection.HasValue)
        {
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, result);
            Assert.Equal(LocalStateSyncCastRecoveryFailure.InputBarrier, session.LastRecoveryFailure);
            Assert.Equal(1, session.TerminalThrough);
            Assert.Equal(2, session.PendingCount);
            Assert.False(session.HasPrediction);
            Assert.Empty(session.LastReplay);
            Assert.Single(worlds);
            result = Deliver(12, 4, 2);
        }

        Assert.Equal(LocalStateSyncCastResult.Published, result);
        Assert.False(session.HasInputBarrier);
        Assert.Equal(replaySequence - 1, session.TerminalThrough);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(2, worlds.Count);
        var step = Assert.Single(session.LastReplay);
        Assert.Equal(13, step.Tick);
        var replayed = Assert.Single(step.Commands);
        Assert.Equal(replaySequence, replayed.Sequence);
        Assert.Equal(12, replayed.Tick);
        Assert.True(replayed.Move.HasValue);
        Assert.Equal(1f, replayed.Move.Value.MoveZ);

        LocalStateSyncCastResult Deliver(int tick, long revision, long through)
        {
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through));
        }
    }

    [Theory]
    [InlineData(false, false, 4, 3)]
    [InlineData(true, false, 1, 0)]
    [InlineData(true, true, 4, 3)]
    public void Paused_hold_experiment_compares_barrier_renewals_before_numbering(
        bool coalesce, bool resetOnBaseline, int expectedSent, int expectedRenewals)
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe(), movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 10, 1));
        var experiment = new PausedHoldExperiment(session, coalesce);
        var renewed = 0;
        long revision = 1;
        for (var tick = 11; tick <= 14; tick++)
        {
            var through = session.LastInputSequence;
            Assert.Equal(tick, session.ClockTick + 1);
            experiment.Sample(tick, 1, 0, baseline: resetOnBaseline ? revision : 1);
            var result = Deliver(tick, through, allowPrediction: false);
            if (tick > 11 && session.LastRecoveryFailure == LocalStateSyncCastRecoveryFailure.InputBarrier)
                renewed++;
            Assert.Equal(through, session.TerminalThrough);
            Assert.Equal(0, session.RetainedTickCount);
            Assert.Empty(session.LastReplay);
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, result);
            Assert.Equal(coalesce && !resetOnBaseline && tick > 11 ? LocalStateSyncCastRecoveryFailure.PredictionPaused :
                LocalStateSyncCastRecoveryFailure.InputBarrier, session.LastRecoveryFailure);
            Assert.False(session.HasPrediction);
        }
        Assert.Equal(expectedRenewals, renewed);
        Assert.Equal(expectedSent, session.LastInputSequence);
        Assert.Equal(expectedSent, experiment.Sent.Count);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(15, expectedSent));
        Assert.Equal(0, session.PendingCount);
        Assert.True(session.AdvanceMovement(16, expectedSent + 1, 1, 0));
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(15, expectedSent));
        Assert.Equal(expectedSent + 1, Assert.Single(Assert.Single(session.LastReplay).Commands).Sequence);

        LocalStateSyncCastResult Deliver(int tick, long through, bool allowPrediction = true)
        {
            var stamp = new LocalStateSyncCastStamp(in scope, tick, ++revision);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, through), allowPrediction: allowPrediction);
        }
    }

    [Fact]
    public void Paused_hold_experiment_preserves_turn_stop_repeats_and_mixed_skill_order()
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe(), movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 10, 1));
        var experiment = new PausedHoldExperiment(session, true);
        experiment.Sample(11, 1, 0);
        experiment.Sample(12, 1, 0);
        experiment.Sample(13, 1, 0, withSkill: true);
        experiment.Sample(14, 1, 0);
        experiment.Sample(15, 0, -1);
        experiment.Sample(16, 0, -1);
        experiment.Sample(17, 0, 0);
        experiment.Sample(18, 0, 0);
        experiment.Sample(19, 0, 0);
        var sent = experiment.Sent;
        Assert.Equal(new[] { 11, 13, 13, 14, 15, 17, 18, 19 }, sent.Select(command => command.Tick));
        Assert.Equal(Enumerable.Range(1, 8).Select(sequence => (long)sequence), sent.Select(command => command.Sequence));
        Assert.Equal(FirstSlot, sent[2].Press?.Slot);
        Assert.Equal(-1f, sent[4].Move?.MoveZ);
        Assert.All(sent.Skip(5), command => Assert.True(command.Move is { MoveX: 0, MoveZ: 0 }));
        Assert.Equal(8, session.PendingCount);
        Assert.Equal(0, session.TerminalThrough);
        Assert.Equal(10, session.ClockTick);
    }

    [Fact]
    public void Paused_hold_experiment_idle_anchor_does_not_prove_absence_of_an_unconfirmed_skill()
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, LocalStateSyncBattleCastObservation>(in scope,
            () => throw new InvalidOperationException("Paused session must not build a candidate."), movementEnabled: true);
        var stamp = new LocalStateSyncCastStamp(in scope, 10, 1);
        var idle = new LocalStateSyncBattleCastObservation(10, default, Vec3.Zero, null, runnerCount: 0);
        var anchor = new LocalStateSyncCastAnchor<int, LocalStateSyncBattleCastObservation>(in stamp, 10, idle);
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, session.Adopt(in anchor,
            new LocalStateSyncCastTerminalProof(in stamp, 0), allowPrediction: false));
        var tick = session.ClockTick + 1;
        var press = BatchPress(tick, 1);
        Assert.True(session.RecordAuthorityInputs(in scope, tick, [new(in press, scope.EntityVersion)]));
        Assert.True(session.RecordAuthorityInputs(in scope, tick, [new(tick, 2, scope.EntityVersion, 1, 0)]));
        Assert.Equal(0, session.Observation.RunnerCount);
        Assert.Equal(10, session.Observation.Tick);
        Assert.Equal(tick, session.ClockTick + 1);
        Assert.Equal(2, session.PendingCount);
        Assert.True(session.HasInputBarrier);
        Assert.False(session.HasPrediction);

        var next = new LocalStateSyncCastStamp(in scope, tick, 2);
        var active = new LocalStateSyncBattleCastObservation(tick, default, Vec3.Zero, null, runnerCount: 1);
        var updated = new LocalStateSyncCastAnchor<int, LocalStateSyncBattleCastObservation>(in next, tick, active);
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, session.Adopt(in updated,
            new LocalStateSyncCastTerminalProof(in next, 1), allowPrediction: false));
        Assert.Equal(1, session.Observation.RunnerCount);
        Assert.Equal(tick + 1, session.ClockTick + 1);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(1, session.TerminalThrough);
        Assert.True(session.HasInputBarrier);
    }

    private sealed class PausedHoldExperiment(LocalStateSyncCastSession<int, int> session, bool coalesce)
    {
        internal readonly List<LocalStateSyncTickCommand> Sent = [];
        private (long Baseline, float X, float Z)? _held;

        internal void Sample(int tick, float dx, float dz, bool withSkill = false, long baseline = 1)
        {
            var pureMove = !withSkill && (dx != 0 || dz != 0);
            if (coalesce && pureMove && _held == (baseline, dx, dz)) return;
            var scope = session.Scope;
            var sequence = session.LastInputSequence + 1;
            var commands = new List<LocalStateSyncTickCommand> { new(tick, sequence, scope.EntityVersion, dx, dz) };
            if (withSkill)
            {
                var press = BatchPress(tick, sequence + 1);
                commands.Add(new LocalStateSyncTickCommand(in press, scope.EntityVersion));
            }
            Assert.True(session.RecordAuthorityInputs(in scope, tick, commands));
            Sent.AddRange(commands);
            _held = pureMove ? (baseline, dx, dz) : null;
        }
    }

    [Fact]
    public void Paused_authority_inputs_do_not_advance_candidate_clock_or_fabricate_replay_history()
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe(), movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 100, 1));
        Assert.True(session.RecordAuthorityInputs(in scope, 101, [new(101, 1, 1, 1, 0)]));
        Assert.Equal(100, session.ClockTick);
        Assert.Equal(0, session.RetainedTickCount);
        Assert.True(session.HasInputBarrier);
        Assert.False(session.HasPrediction);
        Assert.True(session.RecordAuthorityInputs(in scope, 101, [new(101, 2, 1, LocalStateSyncInputBarrier.UnsupportedCommand)]));
        Assert.Equal(2, session.LastInputSequence);
        var stamp = new LocalStateSyncCastStamp(in scope, 101, 2);
        var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 101, 101);
        Assert.Equal(LocalStateSyncCastResult.Published, session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 2)));
        Assert.Equal(0, session.PendingCount);
        Assert.Equal(101, session.ClockTick);
        Assert.Empty(session.LastReplay);
    }

    [Fact]
    public void Authority_barriers_share_capacity_and_rejection_does_not_consume_sequence()
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe());
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 1, 1));
        for (var batch = 0; batch < 8; batch++)
            Assert.True(session.RecordAuthorityInputs(in scope, 2, Enumerable.Range(batch * 8 + 1, 8)
                .Select(seq => new LocalStateSyncTickCommand(2, seq, 1, LocalStateSyncInputBarrier.UnsupportedCommand)).ToArray()));
        Assert.False(session.RecordAuthorityInputs(in scope, 2, [new(2, 65, 1, LocalStateSyncInputBarrier.UnsupportedCommand)]));
        Assert.Equal(64, session.PendingCount);
        Assert.Equal(64, session.LastInputSequence);
        Assert.Equal(1, session.ClockTick);
    }

    [Fact]
    public void State_prediction_clock_uses_nonzero_commit_local_age_and_round_trip_with_one_update_budget()
    {
        var scope = BatchScope();
        var options = new LocalStateSyncPredictionClock.Options(1d / 32, 1d / 32, 1);
        var clock = new LocalStateSyncPredictionClock(in scope, in options);
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.AwaitingSnapshot, clock.Evaluate(10, 100).Reason);
        Assert.True(clock.ObserveSnapshot(in scope, 1, 100, 10));
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.AwaitingRoundTrip, clock.Evaluate(10, 100).Reason);
        Assert.True(clock.ObserveRoundTrip(in scope, 1, .25, 10));
        var decision = clock.Evaluate(10.125, 100);
        Assert.True(decision.Available);
        Assert.Equal(113, decision.TargetTick);
        Assert.Equal(5, decision.Steps);
        Assert.Equal(0, clock.Evaluate(10.125, 114).Steps);
        Assert.True(clock.ObserveRoundTrip(in scope, 2, 0, 10.125));
        Assert.Equal(105, clock.Evaluate(10.125, 114).TargetTick);
        Assert.Equal(0, clock.LastDecision.Steps);
    }

    [Fact]
    public void State_prediction_clock_needs_a_lower_smoothed_rtt_then_a_fresh_snapshot_after_a_spike()
    {
        var scope = BatchScope();
        var options = new LocalStateSyncPredictionClock.Options(1d / 30, 2d / 30, 1);
        var clock = new LocalStateSyncPredictionClock(in scope, in options);
        Assert.True(clock.ObserveSnapshot(in scope, 1, 100, 10));
        Assert.True(clock.ObserveRoundTrip(in scope, 10, .87212, 10, 8.58149, 10));
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.LeadLimit, clock.Evaluate(10, 100).Reason);

        Assert.True(clock.ObserveSnapshot(in scope, 2, 130, 11));
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.LeadLimit, clock.Evaluate(11, 130).Reason);
        Assert.True(clock.ObserveRoundTrip(in scope, 11, .74411, 11.05, 10.81796, 11.0755));
        var timing = clock.ReadTiming(11.0755)!.Value;
        Assert.Equal(.23204, timing.RawRoundTripSeconds!.Value, 6);
        Assert.Equal(26, timing.EstimatedLeadTicks);
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.LeadLimit, clock.Evaluate(11.0755, 130).Reason);

        Assert.True(clock.ObserveSnapshot(in scope, 3, 133, 11.1));
        var resumed = clock.Evaluate(11.12, 133);
        Assert.True(resumed.Available);
        Assert.Equal(157, resumed.TargetTick);
        Assert.Equal(5, resumed.Steps);
        Assert.Equal(11, clock.ReadTiming(11.12)!.Value.RoundTripSample);
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.LeadLimit, clock.Evaluate(11.125, 133).Reason);
    }

    [Fact]
    public void Shadow_round_trip_tracks_unique_raw_samples_without_changing_prediction_decisions()
    {
        var scope = BatchScope();
        var options = new LocalStateSyncPredictionClock.Options(1d / 32, 0, 1, maxLeadTicks: 16);
        var clock = new LocalStateSyncPredictionClock(in scope, in options);
        var shadow = new LocalStateSyncPredictionClock.ShadowRoundTrip();
        Assert.True(clock.ObserveSnapshot(in scope, 1, 100, 10));
        Assert.True(clock.ObserveRoundTrip(in scope, 1, .75, 10, 9.25));
        var first = clock.ReadTiming(10)!.Value;
        shadow.Observe(first);
        Assert.Equal(.75, shadow.Read(first)!.Value.Seconds);
        Assert.True(clock.ObserveRoundTrip(in scope, 2, .65, 10, 9.75));
        var second = clock.ReadTiming(10)!.Value;
        shadow.Observe(second);
        shadow.Observe(second);
        shadow.Observe(first);
        Assert.Null(shadow.Read(first));
        var estimate = shadow.Read(second)!.Value;
        Assert.Equal(.45, estimate.Seconds, 8);
        Assert.Equal(14, estimate.LeadTicks);
        Assert.Equal(8, estimate.RawLeadTicks);
        Assert.Equal(20, second.EstimatedLeadTicks);
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.LeadLimit, clock.Evaluate(10, 100).Reason);
        Assert.True(clock.ObserveRoundTrip(in scope, 3, .65, 10, 9.25));
        var third = clock.ReadTiming(10)!.Value;
        shadow.Observe(third);
        Assert.Equal(.6, shadow.Read(third)!.Value.Seconds, 8);
        Assert.True(clock.ObserveRoundTrip(in scope, 5, .65, 10, 9.75));
        var skipped = clock.ReadTiming(10)!.Value;
        shadow.Observe(skipped);
        Assert.Equal(.25, shadow.Read(skipped)!.Value.Seconds);
        Assert.True(clock.ObserveRoundTrip(in scope, 6, .65, 10));
        var missing = clock.ReadTiming(10)!.Value;
        shadow.Observe(missing);
        Assert.Null(shadow.Read(missing));
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.SnapshotSilent, clock.Evaluate(10.6, 100).Reason);
    }

    [Fact]
    public void State_prediction_clock_keeps_raw_round_trip_and_first_observation_out_of_smoothed_budget()
    {
        var scope = BatchScope();
        var options = new LocalStateSyncPredictionClock.Options(1d / 32, 0, 1);
        var clock = new LocalStateSyncPredictionClock(in scope, in options);
        Assert.True(clock.ObserveSnapshot(in scope, 1, 100, 10));
        Assert.True(clock.ObserveRoundTrip(in scope, 1, .25, 10, 9.25, 10.125));
        Assert.False(clock.ObserveRoundTrip(in scope, 1, .75, 10, 9.5, 10.25));
        var timing = clock.ReadTiming(10.25)!.Value;
        Assert.Equal(9.25, timing.RoundTripStartedSeconds);
        Assert.Equal(.75, timing.RawRoundTripSeconds);
        Assert.Equal(.125, timing.FirstObservedDelaySeconds);
        Assert.Equal(.25, timing.RoundTripAgeSeconds);
        Assert.Equal(.25, timing.RoundTripSeconds);
        Assert.Equal(16, timing.EstimatedLeadTicks);
        Assert.Equal(116, clock.Evaluate(10.25, 100).TargetTick);
        Assert.True(clock.ObserveRoundTrip(in scope, 2, .25, 10.25, 11, 10));
        var invalid = clock.ReadTiming(10.25)!.Value;
        Assert.Null(invalid.RoundTripStartedSeconds);
        Assert.Null(invalid.RawRoundTripSeconds);
        Assert.Null(invalid.FirstObservedDelaySeconds);
        Assert.Equal(116, clock.Evaluate(10.25, 100).TargetTick);
        Assert.True(clock.ObserveRoundTrip(in scope, 3, .75, 10.25, 10.125, 10.25));
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.LeadLimit, clock.Evaluate(10.25, 100).Reason);
    }

    [Fact]
    public void State_prediction_clock_timing_observation_preserves_decision_and_does_not_establish_anchors()
    {
        var scope = BatchScope();
        var options = new LocalStateSyncPredictionClock.Options(1d / 32, 0, 1);
        var clock = new LocalStateSyncPredictionClock(in scope, in options);
        Assert.Null(clock.ReadTiming(double.NaN));
        Assert.Null(clock.ReadTiming(double.PositiveInfinity));
        Assert.Null(clock.ReadTiming(-1));
        var missing = clock.ReadTiming(10)!.Value;
        Assert.Equal(0, missing.SnapshotId);
        Assert.Null(missing.ReceivedSeconds);
        Assert.Null(missing.SnapshotAgeSeconds);
        Assert.Null(missing.RoundTripReceivedSeconds);
        Assert.Null(missing.RoundTripSeconds);
        Assert.Null(missing.EstimatedLeadTicks);
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.AwaitingSnapshot, clock.LastDecision.Reason);
        Assert.True(clock.ObserveSnapshot(in scope, 2, 100, 10));
        Assert.Null(clock.ReadTiming(10)!.Value.EstimatedLeadTicks);
        Assert.True(clock.ObserveRoundTrip(in scope, 3, .125, 10));
        var decision = clock.Evaluate(10.125, 100);
        var frozen = clock.ReadTiming(10.125)!.Value;
        Assert.Equal(2, frozen.SnapshotId);
        Assert.Equal(3, frozen.RoundTripSample);
        Assert.Equal(100, frozen.CompletedTick);
        Assert.Equal(.125, frozen.SnapshotAgeSeconds);
        Assert.Equal(.125, frozen.RoundTripAgeSeconds);
        Assert.Equal(8, frozen.EstimatedLeadTicks);
        var stale = clock.ReadTiming(11)!.Value;
        Assert.Equal(1, stale.SnapshotAgeSeconds);
        Assert.Equal(10, stale.ReceivedSeconds);
        Assert.Null(clock.ReadTiming(9)!.Value.SnapshotAgeSeconds);
        Assert.Null(clock.ReadTiming(9)!.Value.RoundTripAgeSeconds);
        Assert.Equal(decision.Reason, clock.LastDecision.Reason);
        Assert.Equal(decision.TargetTick, clock.LastDecision.TargetTick);
        Assert.Equal(decision.Steps, clock.LastDecision.Steps);
        Assert.Equal(.125, frozen.SnapshotAgeSeconds);
        Assert.Equal(decision.TargetTick, clock.Evaluate(10.125, 100).TargetTick);
    }

    [Theory]
    [InlineData("silent", "SnapshotSilent")]
    [InlineData("stale", "RoundTripExpired")]
    [InlineData("lead", "LeadLimit")]
    [InlineData("ahead", "LeadLimit")]
    [InlineData("backward", "InvalidTime")]
    [InlineData("nan", "InvalidTime")]
    [InlineData("infinity", "InvalidTime")]
    public void State_prediction_clock_reports_pause_without_moving_world_or_clearing_input(string defect,
        string expected)
    {
        var scope = BatchScope();
        var options = new LocalStateSyncPredictionClock.Options(1d / 32, 0, defect == "stale" ? .03125 : 1);
        var clock = new LocalStateSyncPredictionClock(in scope, in options);
        clock.ObserveSnapshot(in scope, 1, 100, 10);
        clock.ObserveRoundTrip(in scope, 1, defect == "lead" ? 1 : 0, 10);
        clock.Evaluate(10, 100);
        var now = defect switch { "silent" => 11, "stale" => 10.125, "backward" => 9,
            "nan" => double.NaN, "infinity" => double.PositiveInfinity, _ => 10 };
        var decision = clock.Evaluate(now, defect == "ahead" ? 125 : 100);
        Assert.Equal(expected, decision.Reason.ToString());
        Assert.Equal(0, decision.Steps);
    }

    [Fact]
    public void State_prediction_clock_rejects_duplicate_late_and_old_binding_samples_and_requires_fresh_anchor_after_jump()
    {
        var scope = BatchScope(); var oldScope = BatchScope();
        var options = new LocalStateSyncPredictionClock.Options(1d / 32, 0, 1);
        var clock = new LocalStateSyncPredictionClock(in scope, in options);
        Assert.False(clock.ObserveSnapshot(in oldScope, 100, 200, 10));
        Assert.False(clock.ObserveRoundTrip(in oldScope, 100, .1, 10));
        Assert.True(clock.ObserveSnapshot(in scope, 2, 100, 10));
        Assert.True(clock.ObserveRoundTrip(in scope, 2, .25, 10));
        Assert.False(clock.ObserveSnapshot(in scope, 1, 101, 10.125));
        Assert.False(clock.ObserveSnapshot(in scope, 3, 99, 10.125));
        Assert.False(clock.ObserveRoundTrip(in scope, 2, 1, 10.125));
        Assert.Equal(108, clock.Evaluate(10, 100).TargetTick);
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.InvalidTime, clock.Evaluate(9, 100).Reason);
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.AwaitingSnapshot, clock.Evaluate(9, 100).Reason);
        Assert.True(clock.ObserveSnapshot(in scope, 3, 101, 9));
        Assert.Equal(LocalStateSyncPredictionClock.PauseReason.AwaitingRoundTrip, clock.Evaluate(9, 100).Reason);
        Assert.True(clock.ObserveRoundTrip(in scope, 3, 0, 9));
        Assert.True(clock.Evaluate(9, 100).Available);
    }

    [Theory]
    [InlineData(10, 10, 2, 12, 13)]
    [InlineData(8, 12, 2, 14, 15)]
    public void Individually_scheduled_commands_with_same_requested_tick_can_split_at_server_boundary(
        int requested, int current, int delay, int firstTick, int secondTick)
    {
        var first = AbilityKit.Ability.Host.Extensions.Server.BattleHost.BattleInputFrameScheduler.Schedule(requested,
            current, delay, AbilityKit.Ability.Host.Extensions.Server.BattleHost.BattleInputFrameSchedulerOptions.Default);
        var second = AbilityKit.Ability.Host.Extensions.Server.BattleHost.BattleInputFrameScheduler.Schedule(requested,
            current + 1, delay, AbilityKit.Ability.Host.Extensions.Server.BattleHost.BattleInputFrameSchedulerOptions.Default);
        Assert.True(first.Accepted && second.Accepted);
        Assert.Equal(firstTick, first.AcceptedFrame);
        Assert.Equal(secondTick, second.AcceptedFrame);
        Assert.NotEqual(first.AcceptedFrame, second.AcceptedFrame);
    }

    [Theory]
    [InlineData("gap")]
    [InlineData("duplicate")]
    [InlineData("tick")]
    [InlineData("version")]
    [InlineData("scope")]
    [InlineData("release")]
    [InlineData("payload")]
    [InlineData("opcode")]
    [InlineData("slot")]
    [InlineData("nan")]
    [InlineData("infinity")]
    [InlineData("count")]
    [InlineData("disabled")]
    public void Batch_validation_rejects_entire_tick_without_consuming_sequences(string defect)
    {
        var scope = BatchScope();
        var world = new BatchWorldProbe();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => world, movementEnabled: defect != "disabled");
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 1, 1));
        var submittedScope = defect == "scope" ? BatchScope() : scope;
        var press = BatchPress(2, 2);
        switch (defect)
        {
            case "gap": press.InputSequence = 3; break;
            case "duplicate": press.InputSequence = 1; break;
            case "tick": press.TargetFrame = 3; break;
            case "version": press.EntityVersion = 2; break;
            case "release": press.Phase = SkillInputPhase.Release; break;
            case "payload": press.Payload = [1]; break;
            case "opcode": press.OpCode = 1; break;
            case "slot": press.Slot = 0; break;
        }
        LocalStateSyncTickCommand[] input = [new(2, 1, 1, 1, 0), new(in press)];
        if (defect is "nan" or "infinity") input[1] = new(2, 2, 1, defect == "nan" ? float.NaN : float.PositiveInfinity, 0);
        if (defect == "count") input = Enumerable.Range(1, 9).Select(sequence => new LocalStateSyncTickCommand(2, sequence, 1, 0, 1)).ToArray();
        Assert.False(session.AdvanceBatch(in submittedScope, 2, input));
        Assert.Equal(1, session.ClockTick);
        Assert.Equal(0, session.PendingCount);
        Assert.Equal(0, session.RetainedTickCount);
        Assert.Empty(world.Steps);
        Assert.True(session.Advance(2, BatchPress(2, 1)));
        Assert.Single(world.Steps);
    }

    [Fact]
    public void Batch_history_is_immutable_and_replays_exact_order_once_per_tick()
    {
        var scope = BatchScope();
        var worlds = new List<BatchWorldProbe>();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () =>
        {
            var probe = new BatchWorldProbe(); worlds.Add(probe); return probe;
        }, movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 1, 1));
        var press = BatchPress(2, 2);
        LocalStateSyncTickCommand[] submitted = [new(2, 1, 1, 1, 0), new(in press)];
        Assert.True(session.AdvanceBatch(in scope, 2, submitted));
        submitted[0] = new(2, 99, 1, 0, 0);
        Assert.True(session.Advance(3, null));
        Assert.Equal(2, session.PendingCount);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 1, 2));
        Assert.Equal(2, worlds.Count);
        Assert.All(worlds, world =>
        {
            Assert.Equal(new[] { 2, 3 }, world.Steps.Select(step => step.Tick));
            Assert.Equal(new long[] { 1, 2 }, world.Steps[0].Select(command => command.Sequence));
            Assert.True(world.Steps[0][0].Move.HasValue);
            Assert.True(world.Steps[0][1].Press.HasValue);
            Assert.Empty(world.Steps[1]);
        });
        Assert.Same(worlds[0].Steps[0], worlds[1].Steps[0]);
        Assert.Equal(new long[] { 1, 2 }, session.LastReplay[0].Commands.Select(command => command.Sequence));
        Assert.Equal(3, session.Observation);
        var stamp = new LocalStateSyncCastStamp(in scope, 3, 3);
        var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 3, 3);
        Assert.Equal(LocalStateSyncCastResult.Published, session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 2)));
        Assert.Equal(0, session.PendingCount);
        Assert.Equal(0, session.RetainedTickCount);
    }

    [Fact]
    public void Batch_capacity_counts_commands_and_rejection_keeps_the_whole_pending_batch()
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe(), movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 1, 1));
        for (var tick = 2; tick <= 9; tick++)
            Assert.True(session.AdvanceBatch(in scope, tick, Enumerable.Range((tick - 2) * 8 + 1, 8)
                .Select(sequence => new LocalStateSyncTickCommand(tick, sequence, 1, 0, 1)).ToArray()));
        Assert.Equal(64, session.PendingCount);
        Assert.False(session.AdvanceMovement(10, 65, 0, 1));
        Assert.True(session.Advance(10, null));
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, CommitProbe(session, 9, 2));
        Assert.Equal(64, session.PendingCount);
        var stamp = new LocalStateSyncCastStamp(in scope, 9, 3);
        var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 9, 9);
        Assert.Equal(LocalStateSyncCastResult.Published, session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 64)));
        Assert.True(session.AdvanceMovement(11, 65, 1, 0));
        for (var tick = 12; tick <= 43; tick++) Assert.True(session.Advance(tick, null));
        Assert.Equal(32, session.RetainedTickCount);
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, CommitProbe(session, 9, 4));
        Assert.Equal(LocalStateSyncCastRecoveryFailure.TerminalProof, session.LastRecoveryFailure);
        Assert.Equal(1, session.PendingCount);
        var later = new LocalStateSyncCastStamp(in scope, 9, 5);
        var laterAnchor = new LocalStateSyncCastAnchor<int, int>(in later, 9, 9);
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, session.Adopt(in laterAnchor, new LocalStateSyncCastTerminalProof(in later, 64)));
        Assert.Equal(LocalStateSyncCastRecoveryFailure.HistoryWindow, session.LastRecoveryFailure);
    }

    [Fact]
    public void Batch_terminal_filter_removes_commands_individually_without_reordering()
    {
        var scope = BatchScope();
        Assert.True(LocalStateSyncTickInputs.TrySeal(in scope, 2, [new(2, 1, 1, 1, 0), new(2, 2, 1, 0, 1)],
            0, true, out var batch));
        Assert.Equal(2, Assert.Single(batch.After(1)).Sequence);
        Assert.Empty(batch.After(2));
        Assert.Equal(2, batch.Count);
    }

    [Fact]
    public void Partial_terminal_proof_keeps_unproven_commands_and_does_not_replay_before_baseline()
    {
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe(), movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 1, 1));
        Assert.True(session.AdvanceBatch(in scope, 2, [new(2, 1, 1, 1, 0), new(2, 2, 1, 0, 1)]));
        var stamp = new LocalStateSyncCastStamp(in scope, 2, 2);
        var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 2, 2);
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 1)));
        Assert.Equal(LocalStateSyncCastRecoveryFailure.PendingInputBeforeBaseline, session.LastRecoveryFailure);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(1, session.TerminalThrough);
        Assert.Empty(session.LastReplay);
        var next = new LocalStateSyncCastStamp(in scope, 3, 3);
        var nextAnchor = new LocalStateSyncCastAnchor<int, int>(in next, 3, 3);
        Assert.Equal(LocalStateSyncCastResult.Published, session.Adopt(in nextAnchor, new LocalStateSyncCastTerminalProof(in next, 2)));
        Assert.Equal(0, session.PendingCount);
        Assert.True(session.AdvanceMovement(4, 3, 1, 0));
    }

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(2, false, false)]
    [InlineData(3, false, false)]
    [InlineData(4, false, false)]
    [InlineData(1, true, false)]
    [InlineData(2, true, false)]
    [InlineData(3, true, false)]
    [InlineData(4, true, false)]
    [InlineData(1, false, true)]
    [InlineData(2, false, true)]
    [InlineData(3, false, true)]
    [InlineData(4, false, true)]
    [InlineData(1, true, true)]
    [InlineData(2, true, true)]
    [InlineData(3, true, true)]
    [InlineData(4, true, true)]
    public void Finite_execution_moving_batch_matches_formal_handlers_through_recovery_and_expiry(int recipe, bool skillFirst, bool network)
        => VerifyMovingBatch(recipe, skillFirst, network);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void V4_repeated_candidate_replays_mixed_inputs_with_and_without_two_bootstrap_checks(bool skillFirst)
    {
        VerifyMovingBatch(4, skillFirst, network: true, recoveryVersion: 4);
        VerifyMovingBatch(4, skillFirst, network: true, recoveryVersion: 4, isolateRepeatedChecks: true);
    }

    private sealed class RepeatedCandidateValidationProbe : IMobaRuntimeValidationRegistry
    {
        private MobaRuntimeValidationService? _service;
        internal List<string> Skipped { get; } = [];
        public IReadOnlyList<IMobaRuntimeValidator> Validators => _service!.Validators;

        internal RepeatedCandidateValidationProbe Attach(MobaRuntimeValidationService service)
        {
            Assert.Null(_service);
            _service = service;
            return this;
        }

        public void Register(IMobaRuntimeValidator validator) => _service!.Register(
            validator is MobaBattleConfigReferenceValidator or MobaTriggerPlanIntegrityValidator
                ? new BootstrapOnlyProbe(validator, Skipped) : validator);

        private sealed class BootstrapOnlyProbe(IMobaRuntimeValidator original, List<string> skipped) : IMobaRuntimeValidator
        {
            public string Name => original.Name;

            public void Validate(in MobaRuntimeValidationContext context, MobaRuntimeValidationReport report)
            {
                if (context.Invocation != MobaRuntimeValidationInvocation.Bootstrap)
                {
                    original.Validate(in context, report);
                    return;
                }
                if (original is MobaTriggerPlanIntegrityValidator)
                {
                    if (!context.TryResolve<MobaConfigDatabase>(out var config) || config == null)
                        throw new InvalidOperationException("Missing candidate configuration");
                }
                skipped.Add(original.GetType().Name);
            }
        }
    }

    private void VerifyMovingBatch(int recipe, bool skillFirst, bool network, int recoveryVersion = 3,
        bool isolateRepeatedChecks = false)
    {
        var probe = isolateRepeatedChecks ? new RepeatedCandidateValidationProbe() : null;
        var candidates = 0;
        using var source = Build("batch-forward");
        var registry = source.Services.Resolve<MobaActorRegistry>();
        var ownerId = registry.CopyActorIdsInOrder()[0];
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, ownerId, 1);
        var settings = source.Services.Resolve<LocalStateSyncSkillRecoverySettings>();
        var forwardRejected = false;
        for (var tick = 1; tick <= 4; tick++) Forward(tick);
        var stamp = new LocalStateSyncCastStamp(in scope, 4, 1);
        var rows = Rows();
        var roster = LocalStateSyncBattleRosterCut.CaptureFiniteExecution(source, in stamp, rows, settings.Mask, localMovement: true);
        Assert.True(roster.SupportsLocalMovementInput);
        Assert.Throws<InvalidOperationException>(() => roster.WriteExecutionNetwork(settings.Fingerprint));
        if (network)
        {
            var bytes = roster.WriteMovementNetwork(settings.Fingerprint);
            Assert.Equal(4, MobaSkillRecoveryMotionCodec.ReadVersion(bytes));
            Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryExecutionCodec.Decode(bytes));
            Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryMovementCodec.Decode(bytes[..^1]));
            Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryMovementCodec.Decode([..bytes, 0]));
            for (var invalid = 0; invalid < 8; invalid++)
            {
                var malformed = MobaSkillRecoveryMovementCodec.Decode(bytes);
                ref var motion = ref malformed.Motion.Baseline.Roles[0].Motion;
                switch (invalid)
                {
                    case 0: motion.MoveInputX = float.NaN; break;
                    case 1: motion.MoveInputZ = 1.01f; break;
                    case 2: motion.HasMoveInput = false; motion.MoveInputX = 1; break;
                    case 3: motion.HasLocomotion = false; motion.LocomotionSpeed = 1; break;
                    case 4: motion.LocomotionSpeed = -1; break;
                    case 5: motion.LocomotionInputSpace = 2; break;
                    case 6: motion.LocomotionInputY = 1; break;
                    case 7: motion.LocomotionInputX = float.PositiveInfinity; break;
                }
                Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryMovementCodec.Decode(MemoryPack.MemoryPackSerializer.Serialize(malformed)));
            }
            roster = LocalStateSyncBattleRosterCut.ReadNetwork(roster.WriteCharacterNetwork(settings.Fingerprint, 4), settings.Fingerprint, in stamp, rows);
            Assert.True(roster.SupportsLocalMovementInput);
        }
        Assert.True(registry.TryGet(ownerId, out var owner));
        var hp = owner.resourceContainer.Value.Map[ResourceType.Hp];
        LocalStateSyncCastSlot Slot(int index)
        {
            var slot = SkillRuntimeSlots.Find(owner.skillLoadout.ActiveSkills, index);
            return new(index, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
        }
        var cut = new LocalStateSyncBattleCastCut(4, new MobaActorStateImport(ownerId, rows[0].X, rows[0].Y,
            rows[0].Z, rows[0].Rotation, hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)owner.team.Value, 1,
            owner.skillLoadout.HeroId, 1), new(owner.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                Slot(FirstSlot), Slot(SecondSlot)), projectile: roster.Flight, roster: roster);
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(in scope,
            () => new LocalStateSyncBattleCastWorld(in scope, Delta, () => Build("batch-candidate", ++candidates == 2 ? probe : null), projectileMask: settings.Mask),
            movementEnabled: true, projectileMask: settings.Mask);
        var anchor = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(in stamp, cut, cut.Observe());
        Assert.Equal(LocalStateSyncCastResult.Published, session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 2)));
        var published = Assert.IsType<LocalStateSyncBattleCastWorld>(session.PublishedWorld);
        var invalidSlot = BatchPress(5, 4); invalidSlot.Slot = int.MaxValue;
        Assert.True(LocalStateSyncTickInputs.TrySeal(in scope, 5, [new(5, 3, 1, 0, 0), new(in invalidSlot)],
            2, true, out var invalidBatch));
        Assert.False(published.TryStepBatch(invalidBatch, out _));
        Assert.Equal(4, published.ProjectionWorld.Services.Resolve<IFrameTime>().Frame.Value);
        Assert.True(published.ProjectionWorld.Services.Resolve<MobaActorRegistry>().TryGet(ownerId, out var unchanged));
        Assert.Equal(owner.moveInput.Dx, unchanged.moveInput.Dx);
        Assert.Equal(owner.moveInput.Dz, unchanged.moveInput.Dz);
        for (var tick = 5; tick <= 160; tick++)
        {
            Forward(tick);
            Assert.True(session.AdvanceBatch(in scope, tick, Commands(tick)));
            Assert.True(session.HasPrediction, session.LastCandidateFailure?.ToString());
            Assert.Equal(forwardRejected, session.LastInputRejection != null);
            if (tick == 6)
            {
                var next = new LocalStateSyncCastStamp(in scope, 4, 2);
                var repeated = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(in next, cut, cut.Observe());
                Assert.Equal(LocalStateSyncCastResult.Published, session.Adopt(in repeated, new LocalStateSyncCastTerminalProof(in next, 2)));
                Assert.Equal(new long[] { 3, 4 }, session.LastReplay[1].Commands.Select(command => command.Sequence));
            }
            var candidate = Assert.IsType<LocalStateSyncBattleCastWorld>(session.PublishedWorld).ProjectionWorld;
            Assert.True(candidate.Services.Resolve<MobaActorRegistry>().TryGet(ownerId, out var replica));
            AssertMotionEquivalent(owner, replica);
            Assert.Equal(Value(source), Value(Assert.IsType<EntitasWorld>(candidate)));
        }
        Assert.Empty(source.Services.Resolve<MobaContinuousManager>().GetAllContinuous());

        Assert.Equal(2, candidates);
        if (probe != null)
            Assert.Equal(new[] { nameof(MobaBattleConfigReferenceValidator), nameof(MobaTriggerPlanIntegrityValidator) }, probe.Skipped);

        EntitasWorld Build(string id, RepeatedCandidateValidationProbe? isolated = null) =>
            BattleWorld.Build(id, true, out _, executionRecipe: recipe, recoveryVersion: recoveryVersion,
                repeatedCandidateProbe: isolated);
        LocalStateSyncTickCommand[] Commands(int tick)
        {
            if (tick is not (2 or 6)) return [];
            var first = tick == 2 ? 1 : 3;
            var input = BatchPress(tick, skillFirst ? first : first + 1);
            var move = new LocalStateSyncTickCommand(tick, skillFirst ? first + 1 : first, 1, tick == 2 ? 1 : 0, tick == 2 ? 0 : 1);
            return skillFirst ? [new(in input), move] : [move, new(in input)];
        }
        void Forward(int tick)
        {
            var frame = new FrameIndex(tick);
            ((FrameTime)source.Services.Resolve<IFrameTime>()).StepTo(frame, Delta);
            var commands = Commands(tick).Select(item => item.Move is { } move
                ? new PlayerInputCommand(frame, new PlayerId("1"), MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(move.MoveX, move.MoveZ))
                : new PlayerInputCommand(frame, new PlayerId("1"), MobaOpCodes.Input.SkillInput, SkillInputCodec.Serialize(item.Press.Value))).ToArray();
            var outcomes = new List<MobaInputCommandResult>();
            source.Services.Resolve<MobaInputCoordinator>().TrySubmitWithCommandResults(frame, commands, (_, result) => outcomes.Add(result));
            Assert.Equal(commands.Length, outcomes.Count);
            forwardRejected = outcomes.Any(result => !result.Succeeded);
            if (tick == 2) Assert.All(outcomes, result => Assert.True(result.Succeeded, result.Message));
            source.Tick(Delta);
        }
        GatewayStateSyncActorSnapshot[] Rows() => registry.CopyActorIdsInOrder().Select(id =>
        {
            Assert.True(registry.TryGet(id, out var actor));
            var pose = actor.transform.Value; var health = actor.resourceContainer.Value.Map[ResourceType.Hp];
            return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z,
                (float)Math.Atan2(pose.Forward.X, pose.Forward.Z), actor.motion.State.Velocity.X, actor.motion.State.Velocity.Z,
                health.Current.ToSingle(), health.LastMax.ToSingle(), (int)actor.team.Value, 1, actor.skillLoadout.HeroId, id == ownerId ? 1 : 2);
        }).ToArray();
        string Value(EntitasWorld world) => JsonSerializer.Serialize(new {
            Economy = world.Services.Resolve<MobaSkillEconomyService>().CaptureRollbackSnapshot(),
            Casts = world.Services.Resolve<MobaSkillCastRuntimeService>().CaptureRollbackSnapshot(),
            Runner = world.Services.Resolve<SkillCastCoordinator>().CaptureRunnerState(typed: true),
            Contexts = world.Services.Resolve<MobaExecutionContextRegistry>().CaptureLifecycleSnapshot(),
            Buffs = BuffValues(world),
            Slots = world.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder().Select(id => {
                world.Services.Resolve<MobaActorRegistry>().TryGet(id, out var actor);
                return actor.skillLoadout.ActiveSkills.Select(slot => new { slot.SkillId, slot.CooldownEndTimeMs, slot.CooldownDurationMs });
            }),
            Mana = world.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder().Select(id => {
                world.Services.Resolve<MobaActorRegistry>().TryGet(id, out var actor);
                return actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue;
            })
        }, new JsonSerializerOptions { IncludeFields = true, Converters = { new BatchVectorJsonConverter() } });
        object BuffValues(EntitasWorld world)
        {
            var values = world.Services.Resolve<MobaBuffStateRecoveryProvider>().CaptureTimedBuffCut(
                world.Services.Resolve<MobaPresentationCueSnapshotService>(), captureEmpty: true).ExportValues();
            return new { values.Entries, values.ContextIds, values.NextContextId, values.Hud, values.Metadata };
        }
    }

    [Fact]
    public void Limited_prediction_freezes_negotiated_slots_and_denies_uncovered_inputs()
    {
        var press = BatchPress(11, 1);
        int[] slots = [press.Slot, press.Slot + 1];
        var policy = new LocalStateSyncInputPolicy(4, 1, true, slots);
        slots[0] += 10;
        Assert.True(policy.ProjectPress(11, 1, in press).Press.HasValue);
        Assert.Equal(LocalStateSyncInputBarrier.UnsupportedCommand, policy.ProjectPress(12, 1, in press).Barrier);
        Assert.Equal(LocalStateSyncInputBarrier.UnsupportedCommand, policy.ProjectPress(11, 2, in press).Barrier);
        press.Slot = slots[0];
        var denied = policy.ProjectPress(11, 1, in press);
        Assert.Equal(LocalStateSyncInputBarrier.UnsupportedCommand, denied.Barrier);
        Assert.Null(denied.Press);
        Assert.Equal(1, denied.Sequence);
        var extended = new LocalStateSyncInputPolicy(4, 1, false, FirstSlot, FirstSlot + 1, press.Slot);
        Assert.True(extended.ProjectPress(11, 1, in press).Press.HasValue);
        press.EntityVersion++;
        Assert.Null(extended.ProjectPress(11, 1, in press).Press);
        press = BatchPress(11, 1);
        press.Payload = [];
        Assert.Null(policy.ProjectPress(11, 1, in press).Press);
        press.Payload = null;
        press.Phase = SkillInputPhase.Release;
        Assert.Null(policy.ProjectPress(11, 1, in press).Press);
    }

    [Fact]
    public void Limited_prediction_respects_batch_version_and_authority_barrier_until_terminal()
    {
        var legacy = new LocalStateSyncInputPolicy(3, 1, false, FirstSlot);
        Assert.True(legacy.AllowsBatch(1));
        Assert.False(legacy.AllowsBatch(2));
        Assert.Throws<ArgumentException>(() => new LocalStateSyncInputPolicy(3, 1, true));
        Assert.Throws<ArgumentException>(() => new LocalStateSyncInputPolicy(4, 1, false, FirstSlot, FirstSlot));
        var policy = new LocalStateSyncInputPolicy(4, 1, true, FirstSlot);
        Assert.True(policy.AllowsBatch(8));
        Assert.False(policy.AllowsBatch(9));
        var scope = BatchScope();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => new BatchWorldProbe(), movementEnabled: true);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, 10, 1));
        var unsupported = BatchPress(11, 2);
        unsupported.Slot++;
        Assert.True(session.RecordAuthorityInputs(in scope, 11,
            [new(11, 1, 1, 1, 0), policy.ProjectPress(11, 2, in unsupported)]));
        Assert.True(session.HasInputBarrier);
        Assert.False(session.HasPrediction);
        var stamp = new LocalStateSyncCastStamp(in scope, 11, 2);
        var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 11, 11);
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 1)));
        Assert.Equal(1, session.PendingCount);
        stamp = new LocalStateSyncCastStamp(in scope, 12, 3);
        anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 12, 12);
        Assert.Equal(LocalStateSyncCastResult.Published, session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 2)));
        Assert.False(session.HasInputBarrier);
        Assert.Empty(session.LastReplay);
    }

    private static LocalStateSyncCastScope BatchScope() => new(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, 1, 1);
    private static SkillInputEvent BatchPress(int tick, long sequence) => new(FirstSlot, SkillInputPhase.Press,
        aimPos: new Vec3(100, 0, 120), aimDir: Vec3.Forward, targetFrame: tick, inputSequence: sequence, entityVersion: 1);

    private sealed class BatchVectorJsonConverter : JsonConverter<Vec3>
    {
        public override Vec3 Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, Vec3 value, JsonSerializerOptions options)
        {
            writer.WriteStartArray(); writer.WriteNumberValue(value.X); writer.WriteNumberValue(value.Y);
            writer.WriteNumberValue(value.Z); writer.WriteEndArray();
        }
    }

    private sealed class BatchWorldProbe : ILocalStateSyncCastWorld<int, int>, ILocalStateSyncBatchWorld
    {
        internal readonly List<LocalStateSyncTickInputs> Steps = [];
        private int _tick;
        public void Restore(int anchor) => _tick = anchor;
        public bool TryStep(int tick, SkillInputEvent? input, out string rejection) => throw new InvalidOperationException("Batch interface required.");
        public bool TryStepBatch(LocalStateSyncTickInputs batch, out string rejection)
        {
            Assert.Equal(_tick + 1, batch.Tick);
            Steps.Add(batch); _tick = batch.Tick; rejection = null!; return true;
        }
        public int Read() => _tick;
        public void Dispose() { }
    }
}
