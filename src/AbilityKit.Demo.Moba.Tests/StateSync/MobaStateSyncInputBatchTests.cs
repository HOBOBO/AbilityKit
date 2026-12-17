using System.Text.Json;
using System.Text.Json.Serialization;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Components;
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
    {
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
            () => new LocalStateSyncBattleCastWorld(in scope, Delta, () => Build("batch-candidate"), projectileMask: settings.Mask),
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

        EntitasWorld Build(string id) => BattleWorld.Build(id, includeOpponent: true, executionRecipe: recipe);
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
