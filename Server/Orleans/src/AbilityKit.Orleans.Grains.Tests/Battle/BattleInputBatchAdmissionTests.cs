using AbilityKit.Ability.Host.Extensions.Server.BattleHost;
using AbilityKit.Orleans.Contracts.Battle;
using AbilityKit.Orleans.Grains.Battle;
using Xunit;

namespace AbilityKit.Orleans.Grains.Tests.Battle;

public sealed class BattleInputBatchAdmissionTests
{
    private readonly Guid _connection = Guid.NewGuid(), _generation = Guid.NewGuid();
    private BattleInputItem[] Inputs(ulong start = 1) => Enumerable.Range(0, 2).Select(index => new BattleInputItem {
        PlayerId = 1, CommandSequence = start + (ulong)index, SourceConnectionGeneration = _connection,
        InputGeneration = _generation, OpCode = 3003, Payload = [(byte)index]
    }).ToArray();

    [Fact]
    public void Whole_retry_returns_original_admission_without_scheduling_or_enqueuing_again()
    {
        var options = new BattleInputSecurityOptions(); var guard = new BattleInputAdmissionGuard(options);
        var admission = new BattleInputBatchAdmission(guard, options); var buffer = new BattleInputBuffer<BattleInputItem>();
        var scheduled = 0;
        BattleInputSubmitResult Submit(int current, BattleInputItem[] inputs) => admission.Submit(10, current, 1, 1, inputs, 0,
            () => { scheduled++; return BattleInputFrameScheduler.Schedule(10, current, 2, BattleInputFrameSchedulerOptions.Default); },
            buffer.EnqueueBatch);
        var accepted = Submit(10, Inputs()); var retry = Submit(11, Inputs());
        Assert.True(accepted.Accepted); Assert.Equal(12, accepted.AcceptedFrame);
        Assert.Equal(accepted, retry); Assert.Equal(1, scheduled);
        Assert.Equal(new ulong[] { 1, 2 }, buffer.Drain(12).Inputs.Select(input => input.CommandSequence));
        Assert.Equal(0, buffer.PendingFrameCount);
    }

    [Fact]
    public void Changed_content_partial_overlap_and_invalid_last_command_write_nothing()
    {
        var options = new BattleInputSecurityOptions(); var admission = new BattleInputBatchAdmission(new(options), options);
        var buffer = new BattleInputBuffer<BattleInputItem>(); var schedules = 0;
        BattleInputSubmitResult Submit(BattleInputItem[] inputs) => admission.Submit(10, 10, 1, 1, inputs, 0,
            () => { schedules++; return BattleInputFrameScheduler.Schedule(10, 10, 0, BattleInputFrameSchedulerOptions.Default); }, buffer.EnqueueBatch);
        Assert.True(Submit(Inputs()).Accepted);
        var changed = Inputs(); changed[1].Payload = [9]; Assert.False(Submit(changed).Accepted);
        Assert.False(Submit(Inputs(2)).Accepted);
        var invalid = Inputs(3); invalid[1].InputGeneration = Guid.NewGuid(); Assert.False(Submit(invalid).Accepted);
        Assert.Equal(1, schedules); Assert.Equal(2, buffer.Drain(10).Count);
        Assert.True(Submit(Inputs(3)).Accepted);
    }

    [Fact]
    public void Receipt_content_is_independent_of_caller_and_dequeued_payload_mutations()
    {
        var options = new BattleInputSecurityOptions(); var admission = new BattleInputBatchAdmission(new(options), options);
        var buffer = new BattleInputBuffer<BattleInputItem>(); var calls = 0;
        BattleInputSubmitResult Submit(BattleInputItem[] inputs) => admission.Submit(10, 10, 1, 1, inputs, 0,
            () => { calls++; return BattleInputFrameScheduler.Schedule(10, 10, 0, BattleInputFrameSchedulerOptions.Default); }, buffer.EnqueueBatch);
        var original = Inputs(); Assert.True(Submit(original).Accepted);
        original[0].Payload![0] = 99;
        var dequeued = buffer.Drain(10).Inputs;
        Assert.Equal(0, dequeued[0].Payload![0]);
        dequeued[0].Payload![0] = 42;
        Assert.True(Submit(Inputs()).Accepted);
        Assert.False(Submit(original).Accepted);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Capacity_failure_does_not_spend_rate_or_sequence_and_whole_batch_can_retry()
    {
        var options = new BattleInputSecurityOptions { BurstInputs = 2, InputsPerSecond = 1 };
        var guard = new BattleInputAdmissionGuard(options); var admission = new BattleInputBatchAdmission(guard, options);
        var buffer = new BattleInputBuffer<BattleInputItem>(maxPendingFrames: 1); buffer.Enqueue(9, Inputs()[0]);
        BattleInputSubmitResult Submit() => admission.Submit(10, 10, 1, 1, Inputs(), 0,
            () => BattleInputFrameScheduler.Schedule(10, 10, 0, BattleInputFrameSchedulerOptions.Default), buffer.EnqueueBatch);
        Assert.False(Submit().Accepted); Assert.Equal(0, guard.GetTrackedSequenceCount(1));
        Assert.Equal(1, buffer.Drain(9).Count);
        Assert.True(Submit().Accepted); Assert.Equal(2, guard.GetTrackedSequenceCount(1));
        Assert.Equal(2, buffer.Drain(10).Count);
        Assert.False(guard.Check(1, 3, 0).Accepted);
    }

    [Fact]
    public void Rate_cost_is_per_command_and_failed_batch_does_not_spend_partial_tokens()
    {
        var options = new BattleInputSecurityOptions { BurstInputs = 1, InputsPerSecond = 1 };
        var guard = new BattleInputAdmissionGuard(options); var admission = new BattleInputBatchAdmission(guard, options);
        var calls = 0;
        var rejected = admission.Submit(10, 10, 1, 1, Inputs(), 0,
            () => { calls++; return default; }, (_, _) => throw new InvalidOperationException());
        Assert.False(rejected.Accepted); Assert.Equal(0, calls); Assert.Equal(0, guard.TrackedPlayerCount);
        Assert.True(guard.Check(1, 1, 0).Accepted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Expired_or_unsubscribed_receipt_cannot_reset_original_sequence_guard(bool unsubscribe)
    {
        var options = new BattleInputSecurityOptions(); var admission = new BattleInputBatchAdmission(new(options), options);
        var calls = 0;
        BattleInputSubmitResult Submit(int current) => admission.Submit(10, current, 1, 1, Inputs(), 0,
            () => { calls++; return BattleInputFrameScheduler.Schedule(10, current, 0, BattleInputFrameSchedulerOptions.Default); },
            (_, _) => true);
        Assert.True(Submit(10).Accepted);
        if (unsubscribe) admission.Remove(1);
        Assert.False(Submit(unsubscribe ? 11 : 11 + options.ReplayWindowSize).Accepted);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void New_trusted_source_resets_sequences_but_retains_player_rate_budget()
    {
        var options = new BattleInputSecurityOptions { BurstInputs = 2, InputsPerSecond = 1 };
        var admission = new BattleInputBatchAdmission(new(options), options);
        BattleInputSubmitResult Submit(BattleInputItem[] inputs, long now) => admission.Submit(10, 10, 1, 1, inputs, now,
            () => BattleInputFrameScheduler.Schedule(10, 10, 0, BattleInputFrameSchedulerOptions.Default), (_, _) => true);
        Assert.True(Submit(Inputs(), 0).Accepted);
        var next = Inputs();
        foreach (var item in next) item.SourceConnectionGeneration = Guid.NewGuid();
        next[1].SourceConnectionGeneration = next[0].SourceConnectionGeneration;
        Assert.False(Submit(next, 0).Accepted);
        Assert.True(Submit(next, TimeSpan.TicksPerSecond * 2).Accepted);
    }
}
