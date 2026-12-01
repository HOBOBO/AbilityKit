using System;
using Xunit;

namespace AbilityKit.Deterministic.Tests;

public sealed class DeterministicRandomTests
{
    [Fact]
    public void Seed42_PreservesInitialStateAndFirstSample()
    {
        var random = new DeterministicRandom();
        random.NextUInt64();
        random.SetSeed(42);
        random.CaptureState(out var state0, out var state1, out var sequence);

        Assert.Equal(42UL, random.Seed);
        Assert.Equal(13679457532755275413UL, state0);
        Assert.Equal(2949826092126892291UL, state1);
        Assert.Equal(0UL, sequence);
        Assert.Equal(16629283624882167704UL, random.NextUInt64());
    }

    [Fact]
    public void NextUInt64_WrapsOutputAndSequenceAtUInt64Boundary()
    {
        var random = new DeterministicRandom(42);
        random.RestoreState(ulong.MaxValue, 2UL, ulong.MaxValue);

        Assert.Equal(1UL, random.NextUInt64());
        Assert.Equal(0UL, random.Sequence);
    }

    [Fact]
    public void NextInt32_ConsumesRejectedSamples()
    {
        var random = new DeterministicRandom(42);
        random.RestoreState(1UL, 0UL, 17UL);

        Assert.Equal(3, random.NextInt32(-2, 4));
        Assert.Equal(19UL, random.Sequence);
    }

    [Fact]
    public void SetSeed_DoesNotAllocateAfterWarmup()
    {
        var random = new DeterministicRandom(42);
        random.SetSeed(1);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (ulong seed = 0; seed < 64; seed++)
        {
            random.SetSeed(seed);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(63UL, random.Seed);
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void SameSeed_ProducesSameUInt64Sequence()
    {
        var first = new DeterministicRandom(42);
        var second = new DeterministicRandom(42);

        Assert.Equal(first.NextUInt64(), second.NextUInt64());
        Assert.Equal(first.NextUInt64(), second.NextUInt64());
        Assert.Equal(first.NextUInt64(), second.NextUInt64());
        Assert.Equal(3UL, first.Sequence);
    }

    [Fact]
    public void DifferentSeeds_ProduceDifferentUInt64Sequence()
    {
        var first = new DeterministicRandom(42);
        var second = new DeterministicRandom(43);

        Assert.NotEqual(first.NextUInt64(), second.NextUInt64());
    }

    [Fact]
    public void NextFixed01_ReturnsValueWithinUnitRange()
    {
        var random = new DeterministicRandom(42);

        for (var i = 0; i < 64; i++)
        {
            var value = random.NextFixed01();
            Assert.True(value >= Fixed64.Zero);
            Assert.True(value < Fixed64.One);
        }
    }

    [Fact]
    public void NextInt32_ReturnsValueWithinRange()
    {
        var random = new DeterministicRandom(42);

        for (var i = 0; i < 64; i++)
        {
            var value = random.NextInt32(-5, 7);
            Assert.InRange(value, -5, 6);
        }
    }

    [Fact]
    public void DeriveSeed_IsStableAndScopeSpecific()
    {
        var first = DeterministicRandom.DeriveSeed(1234, 7);
        var repeat = DeterministicRandom.DeriveSeed(1234, 7);
        var otherScope = DeterministicRandom.DeriveSeed(1234, 8);
        var otherRoot = DeterministicRandom.DeriveSeed(1235, 7);

        Assert.Equal(first, repeat);
        Assert.NotEqual(first, otherScope);
        Assert.NotEqual(first, otherRoot);
    }
}
