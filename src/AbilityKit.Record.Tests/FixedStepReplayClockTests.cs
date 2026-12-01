using AbilityKit.Ability.FrameSync;
using AbilityKit.Core.Recording.Core;
using Xunit;

namespace AbilityKit.Record.Tests;

public sealed class FixedStepReplayClockTests
{
    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(float.PositiveInfinity)]
    public void Constructor_RejectsNonPositiveOrNonFiniteStep(float fixedDelta)
    {
        Assert.Throws<ArgumentOutOfRangeException>("fixedDelta", () => new FixedStepReplayClock(fixedDelta));
    }

    [Theory]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(float.PositiveInfinity)]
    public void Speed_RejectsInvalidValueWithoutChangingScale(float speed)
    {
        var clock = new FixedStepReplayClock(1f) { Speed = 2f };

        Assert.Throws<ArgumentOutOfRangeException>("value", () => clock.Speed = speed);
        Assert.Equal(2f, clock.Speed);
        Assert.True(clock.TryConsume(0.5f, out var frame));
        Assert.Equal(1, frame.Value);
    }

    [Theory]
    [InlineData(-0.25f, 1f)]
    [InlineData(float.NaN, 1f)]
    [InlineData(float.NegativeInfinity, 1f)]
    [InlineData(float.PositiveInfinity, 1f)]
    [InlineData(float.MaxValue, 2f)]
    [InlineData(float.MaxValue, 1f)]
    public void TryConsume_RejectsInvalidOrUnconsumableDeltaWithoutChangingState(float deltaTime, float speed)
    {
        var clock = new FixedStepReplayClock(1f);
        clock.Reset(new FrameIndex(10));
        Assert.False(clock.TryConsume(0.5f, out _));
        clock.Speed = speed;

        Assert.Throws<ArgumentOutOfRangeException>("deltaTime", () => clock.TryConsume(deltaTime, out _));
        Assert.Equal(10, clock.CurrentFrame.Value);

        clock.Speed = 1f;
        Assert.True(clock.TryConsume(0.5f, out var frame));
        Assert.Equal(11, frame.Value);
        Assert.False(clock.TryConsume(0f, out _));
    }

    [Fact]
    public void TryConsume_RejectsOverflowWhenAddingToFiniteBacklog()
    {
        var clock = new FixedStepReplayClock(float.MaxValue);
        var part = float.MaxValue * 0.75f;
        Assert.False(clock.TryConsume(part, out _));

        Assert.Throws<ArgumentOutOfRangeException>("deltaTime", () => clock.TryConsume(part, out _));
        Assert.Equal(0, clock.CurrentFrame.Value);
        Assert.True(clock.TryConsume(float.MaxValue - part, out var frame));
        Assert.Equal(1, frame.Value);
    }

    [Fact]
    public void TryConsume_ThrowsInsteadOfWrappingFrame()
    {
        var clock = new FixedStepReplayClock(1f);
        clock.Reset(new FrameIndex(int.MaxValue - 1));
        Assert.True(clock.TryConsume(1f, out var finalFrame));
        Assert.Equal(int.MaxValue, finalFrame.Value);

        Assert.Throws<OverflowException>(() => clock.TryConsume(1f, out _));
        Assert.Equal(int.MaxValue, clock.CurrentFrame.Value);
        Assert.False(clock.TryConsume(0f, out _));
    }

    [Fact]
    public void ZeroSpeed_PreservesBacklogWithoutAddingElapsedTime()
    {
        var clock = new FixedStepReplayClock(1f);
        Assert.True(clock.TryConsume(2.5f, out var firstFrame));
        Assert.Equal(1, firstFrame.Value);

        clock.Speed = 0f;
        Assert.True(clock.TryConsume(10f, out var secondFrame));
        Assert.Equal(2, secondFrame.Value);
        Assert.False(clock.TryConsume(10f, out _));

        clock.Speed = 1f;
        Assert.True(clock.TryConsume(0.5f, out var thirdFrame));
        Assert.Equal(3, thirdFrame.Value);
    }

    [Fact]
    public void ReplayController_DispatchesEventsInFrameAndTrackOrderAfterRejectedTick()
    {
        var clock = new FixedStepReplayClock(1f);
        var track = new EventTrack();
        var eventType = RecordEventType.FromName("replay.clock.test");
        track.Append(new FrameIndex(3), eventType, new byte[] { 31 });
        track.Append(new FrameIndex(1), eventType, new byte[] { 11 });
        track.Append(new FrameIndex(1), eventType, new byte[] { 12 });
        var handler = new CollectingHandler();
        var controller = new BasicReplayController(clock, track, handler);

        Assert.Throws<ArgumentOutOfRangeException>("deltaTime", () => controller.Tick(-1f));
        Assert.Empty(handler.Received);

        controller.Tick(3.5f);
        controller.Pause();
        controller.Tick(10f);
        controller.Play();
        Assert.Equal(3, clock.CurrentFrame.Value);
        Assert.Equal(new[] { (1, (byte)11), (1, (byte)12), (3, (byte)31) }, handler.Received);

        controller.SeekToFrame(new FrameIndex(9));
        controller.Tick(0.5f);
        Assert.Equal(9, clock.CurrentFrame.Value);
        controller.Tick(0.5f);
        Assert.Equal(10, clock.CurrentFrame.Value);
    }

    private sealed class CollectingHandler : IReplayEventHandler
    {
        public List<(int Frame, byte Value)> Received { get; } = new();

        public void Handle(in RecordEvent replayEvent)
        {
            Received.Add((replayEvent.Frame.Value, replayEvent.Payload[0]));
        }
    }
}
