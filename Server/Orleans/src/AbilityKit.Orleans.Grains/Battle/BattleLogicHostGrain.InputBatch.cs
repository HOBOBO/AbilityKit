using AbilityKit.Ability.Host.Extensions.Server.BattleHost;
using AbilityKit.Orleans.Contracts.Battle;
using AbilityKit.Orleans.Grains.Battle.Gameplay;
using Microsoft.Extensions.Logging;

namespace AbilityKit.Orleans.Grains.Battle;

public sealed partial class BattleLogicHostGrain
{
    /// <summary>
    /// 对受信的状态同步来源全量预检后只排帧一次，沿原缓冲及正式 Tick 消费。
    /// </summary>
    public Task<BattleInputSubmitResult> SubmitInputBatchAsync(ulong worldId, int frame, int actorId, int entityVersion,
        IReadOnlyList<BattleInputItem> inputs)
    {
        BattleInputSubmitResult Reject(string status) => CreateInputSubmitResult(false, frame, frame, status, string.Empty);
        if (!_initialized || _runtimeSession is not IBattleRuntimeStateSyncBatchValidation validation || _externalTickMode)
            return Task.FromResult(Reject("RejectedBatchMode"));
        if (worldId != _worldId || frame <= 0 || inputs == null || inputs.Count is < 1 or > 8 || inputs.Any(input => input == null))
            return Task.FromResult(Reject("RejectedBatchIdentity"));
        var first = inputs[0];
        if ((UsesScopedStateSyncInputs && !_inputBatchAdmission.IsCurrent(first)) ||
            !_observerContexts.Values.Any(context => context.UsesFixedBaseline && context.PreparedRecipient is { } target &&
            target.PlayerId == first.PlayerId && target.InputGeneration == first.InputGeneration &&
            target.ConnectionGeneration == first.SourceConnectionGeneration && target.SubscriptionGeneration != Guid.Empty))
            return Task.FromResult(Reject("RejectedBatchSource"));
        var result = validation.ValidateStateSyncBatch(frame, actorId, entityVersion, inputs);
        if (!result.Accepted) return Task.FromResult(Reject(result.Status));
        var currentTick = _battleHostState.Frame;
        var receipt = _inputBatchAdmission.Submit(frame, currentTick, actorId, entityVersion, inputs,
            DateTime.UtcNow.Ticks, () => BattleInputFrameScheduler.Schedule(frame, currentTick, _inputDelayFrames,
                BattleInputFrameSchedulerOptions.Default), (tick, batch) => _inputBuffer.EnqueueBatch(tick, batch));
        if (_logger.IsEnabled(LogLevel.Debug))
            _logger.LogDebug("StateSync batch admission Battle={Battle} Player={Player} Generation={Generation} First={First} Count={Count} Requested={Requested} Current={Current} Accepted={Accepted} Scheduled={Scheduled} Status={Status}",
                _battleId, first.PlayerId, first.InputGeneration, first.CommandSequence, inputs.Count, frame, currentTick,
                receipt.Accepted, receipt.AcceptedFrame, receipt.Status);
        return Task.FromResult(receipt);
    }
}
