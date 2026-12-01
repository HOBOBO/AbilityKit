using AbilityKit.Protocol.Generated;
using AbilityKit.Protocol.Room;
using Xunit;

namespace AbilityKit.Network.Room.Tests;

public sealed class FixedBaselineStateSyncProtocolTests
{
    private static readonly Guid Generation = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
    private const int HeaderBytes = 36;

    [Fact]
    public void EnvelopePreservesWireLayoutAndOwnsItsPayload()
    {
        const long snapshotId = 0x0102030405060708;
        const long baseSnapshotId = 0x0102030405060700;
        var input = new byte[] { 0xCA, 0xFE };
        var expected = Convert.FromHexString("33221100554477668899AABBCCDDEEFF0807060504030201000706050403020103000000CAFE");

        var envelope = FixedBaselineStateSyncProtocol.Encode(Generation, snapshotId, baseSnapshotId, 3, input);
        input[0] = 0;
        Assert.Equal(expected, envelope);

        Assert.True(FixedBaselineStateSyncProtocol.TryDecode(expected, out var generation, out var snapshot,
            out var baseline, out var projectionVersion, out var payload));
        expected[^1] = 0;
        Assert.Equal(Generation, generation);
        Assert.Equal(snapshotId, snapshot);
        Assert.Equal(baseSnapshotId, baseline);
        Assert.Equal(3, projectionVersion);
        Assert.Equal(new byte[] { 0xCA, 0xFE }, payload);
    }

    [Theory]
    [InlineData(true, 2L, 1L, 0)]
    [InlineData(false, 0L, 0L, 0)]
    [InlineData(false, 2L, -1L, 0)]
    [InlineData(false, 2L, 2L, 0)]
    [InlineData(false, 2L, 3L, 0)]
    [InlineData(false, 2L, 1L, -1)]
    [InlineData(false, 2L, 1L, FixedBaselineStateSyncProtocol.SchemaVersion)]
    public void DecodeRejectsInvalidIdentityOrProjectionVersion(bool emptyGeneration, long snapshotId,
        long baseSnapshotId, int projectionVersion)
    {
        var generation = emptyGeneration ? Guid.Empty : Generation;
        var envelope = FixedBaselineStateSyncProtocol.Encode(generation, snapshotId, baseSnapshotId,
            projectionVersion, new byte[] { 1 });

        Assert.False(FixedBaselineStateSyncProtocol.TryDecode(envelope, out _, out _, out _, out _, out var payload));
        Assert.Empty(payload);
    }

    [Fact]
    public void EnvelopeChecksLengthIndependentlyOfRoomMessageSizing()
    {
        var empty = FixedBaselineStateSyncProtocol.Encode(Generation, 1, 0, 0, null);
        Assert.Equal(HeaderBytes, empty.Length);
        Assert.True(FixedBaselineStateSyncProtocol.TryDecode(empty, out _, out _, out _, out _, out var emptyPayload));
        Assert.Empty(emptyPayload);
        Assert.False(FixedBaselineStateSyncProtocol.TryDecode(empty[..^1], out _, out _, out _, out _, out _));

        var max = FixedBaselineStateSyncProtocol.MaximumSnapshotBytes;
        var envelope = FixedBaselineStateSyncProtocol.Encode(Generation, 1, 0, 0, new byte[max - HeaderBytes]);
        Assert.Equal(max, envelope.Length);
        Assert.True(FixedBaselineStateSyncProtocol.TryDecode(envelope, out _, out _, out _, out _, out var payload));
        Assert.Equal(max - HeaderBytes, payload.Length);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FixedBaselineStateSyncProtocol.Encode(Generation, 1, 0, 0, new byte[max - HeaderBytes + 1]));
        Array.Resize(ref envelope, max + 1);
        Assert.False(FixedBaselineStateSyncProtocol.TryDecode(envelope, out _, out _, out _, out _, out _));
    }

    [Theory]
    [InlineData("state-sync-snapshot.push")]
    [InlineData("state-sync-delta.push")]
    public void CatalogBudgetMatchesEnvelopeCap(string messageId)
    {
        var catalog = ProjectProtocolCatalogs.CreateRegistry();
        Assert.True(catalog.TryGetMessage("abilitykit.room", messageId, out var message));
        Assert.Equal(message!.MaximumPayloadBytes, FixedBaselineStateSyncProtocol.MaximumSnapshotBytes);
    }
}
