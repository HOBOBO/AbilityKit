using AbilityKit.Demo.Moba.Services;
using AbilityKit.Orleans.Grains.Gameplays.Moba.Battle;
using Xunit;

namespace AbilityKit.Orleans.Grains.Tests.Battle;

public sealed class MobaStateSyncInputTerminalLedgerTests
{
    [Fact]
    public void FreshProducer_ProvidesOnlyScopedSkillZeroUntilFirstCommitAndNeverMasksAGap()
    {
        var ledger = new MobaStateSyncInputTerminalLedger();
        var connection = Guid.NewGuid();
        var initial = Guid.NewGuid();
        var next = Guid.NewGuid();
        Assert.False(ledger.TryReadSkillRecovery(1, 9, 2, connection, out _, initial));
        ledger.BeginInputGeneration(1, connection, initial);
        Assert.True(ledger.TryReadSkillRecovery(1, 9, 2, connection, out var zero, initial));
        Assert.Equal(0L, zero);
        Assert.False(ledger.TryRead(1, 9, 2, connection, out _, initial));
        Assert.False(ledger.TryReadSkillRecovery(1, 9, 2, Guid.NewGuid(), out _, initial));
        Assert.False(ledger.TryReadSkillRecovery(1, 9, 2, connection, out _, next));
        Assert.False(ledger.TryReadSkillRecovery(2, 9, 2, connection, out _, initial));
        Assert.False(ledger.TryReadSkillRecovery(1, 9, 0, connection, out _, initial));
        ledger.ObserveCommitted(1, 9, 2, connection, 2, MobaFrameInputDisposition.Executed, initial);
        Assert.False(ledger.TryReadSkillRecovery(1, 9, 2, connection, out _, initial));
        ledger.BeginInputGeneration(1, connection, next);
        Assert.False(ledger.TryReadSkillRecovery(1, 9, 2, connection, out _, initial));
        Assert.True(ledger.TryReadSkillRecovery(1, 9, 2, connection, out zero, next));
        Assert.Equal(0L, zero);
        ledger.ObserveCommitted(1, 9, 2, connection, 1, MobaFrameInputDisposition.Executed, next);
        Assert.True(ledger.TryReadSkillRecovery(1, 9, 2, connection, out var through, next));
        Assert.Equal(1L, through);
        Assert.False(ledger.TryReadSkillRecovery(1, 9, 3, connection, out _, next));
        var invalidated = Guid.NewGuid();
        ledger.BeginInputGeneration(1, connection, invalidated);
        ledger.Invalidate(1);
        Assert.False(ledger.TryReadSkillRecovery(1, 9, 2, connection, out _, invalidated));
    }

    private static readonly Guid OriginalConnection = Guid.NewGuid();

    [Fact]
    public void TerminatedOutOfOrderWithholdsProofUntilGapCloses()
    {
        var ledger = new MobaStateSyncInputTerminalLedger();
        Assert.False(ledger.TryRead(1, 10, 1, OriginalConnection, out _));
        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 1, MobaFrameInputDisposition.Executed);
        Assert.True(ledger.TryRead(1, 10, 1, OriginalConnection, out var initial));
        Assert.Equal(1L, initial);

        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 3, MobaFrameInputDisposition.Executed);
        Assert.False(ledger.TryRead(1, 10, 1, OriginalConnection, out _));
        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 2, MobaFrameInputDisposition.Rejected);
        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 3, MobaFrameInputDisposition.Duplicate);
        Assert.True(ledger.TryRead(1, 10, 1, OriginalConnection, out var closed));
        Assert.Equal(3L, closed);
    }

    [Theory]
    [InlineData(MobaFrameInputDisposition.Unknown)]
    [InlineData(MobaFrameInputDisposition.Duplicate)]
    public void UnprovenOutcomeDoesNotAuthorizePrefix(MobaFrameInputDisposition disposition)
    {
        var ledger = new MobaStateSyncInputTerminalLedger();
        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 1, disposition);
        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 2, MobaFrameInputDisposition.Executed);
        Assert.False(ledger.TryRead(1, 10, 1, OriginalConnection, out _));
    }

    [Fact]
    public void LifetimeChangeAndFailedWorldTickDoNotReuseProof()
    {
        var ledger = new MobaStateSyncInputTerminalLedger();
        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 1, MobaFrameInputDisposition.Executed);
        Assert.False(ledger.TryRead(1, 10, 2, OriginalConnection, out _));
        ledger.ObserveCommitted(1, 10, 2, OriginalConnection, 2, MobaFrameInputDisposition.Executed);
        Assert.False(ledger.TryRead(1, 10, 2, OriginalConnection, out _));

        ledger.ObserveCommitted(2, 20, 1, OriginalConnection, 1, MobaFrameInputDisposition.Executed);
        Assert.True(ledger.TryRead(2, 20, 1, OriginalConnection, out _));
        ledger.Invalidate(2);
        Assert.False(ledger.TryRead(2, 20, 1, OriginalConnection, out _));
    }

    [Fact]
    public void BoundedEvidenceDoesNotSilentlyForgetGap()
    {
        var ledger = new MobaStateSyncInputTerminalLedger();
        for (ulong sequence = 2; sequence <= 66; sequence++)
            ledger.ObserveCommitted(1, 10, 1, OriginalConnection, sequence, MobaFrameInputDisposition.Executed);
        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 1, MobaFrameInputDisposition.Executed);
        Assert.False(ledger.TryRead(1, 10, 1, OriginalConnection, out _));
    }

    [Fact]
    public void ANewInputProducerOnTheSameConnectionCannotCloseThePreviousGap()
    {
        var ledger = new MobaStateSyncInputTerminalLedger();
        var generation = Guid.NewGuid();
        var successor = Guid.NewGuid();
        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 1, MobaFrameInputDisposition.Executed, generation);
        Assert.True(ledger.TryRead(1, 10, 1, OriginalConnection, out var first, generation));
        Assert.Equal(1, first);
        Assert.False(ledger.TryRead(1, 10, 1, OriginalConnection, out _, successor));
        Assert.False(ledger.TryRead(1, 10, 1, OriginalConnection, out _));

        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 3, MobaFrameInputDisposition.Executed, generation);
        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 2, MobaFrameInputDisposition.Rejected, successor);
        Assert.False(ledger.TryRead(1, 10, 1, OriginalConnection, out _, generation));
        Assert.False(ledger.TryRead(1, 10, 1, OriginalConnection, out _, successor));
    }

    [Fact]
    public void ReconnectedControllerCannotCloseOldConnectionGap()
    {
        var ledger = new MobaStateSyncInputTerminalLedger();
        var reconnect = Guid.NewGuid();
        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 1, MobaFrameInputDisposition.Executed);
        Assert.False(ledger.TryRead(1, 10, 1, reconnect, out _));
        Assert.True(ledger.TryRead(1, 10, 1, OriginalConnection, out _));
        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 3, MobaFrameInputDisposition.Executed);
        ledger.ObserveCommitted(1, 10, 1, reconnect, 2, MobaFrameInputDisposition.Rejected);

        Assert.False(ledger.TryRead(1, 10, 1, reconnect, out _));
        Assert.False(ledger.TryRead(1, 10, 1, OriginalConnection, out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnboundConnectionOrUnresolvedActorWithholdsPrefix(bool unboundConnection)
    {
        var ledger = new MobaStateSyncInputTerminalLedger();
        ledger.ObserveCommitted(1, 10, 1, OriginalConnection, 1, MobaFrameInputDisposition.Executed);
        Assert.False(ledger.TryRead(1, 10, 1, Guid.Empty, out _));
        ledger.ObserveCommitted(1, unboundConnection ? 10 : 0, 1,
            unboundConnection ? Guid.Empty : OriginalConnection, 2, MobaFrameInputDisposition.Executed);

        Assert.False(ledger.TryRead(1, 10, 1, OriginalConnection, out _));
    }
}
