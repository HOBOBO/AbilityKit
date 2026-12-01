using System;
using System.Collections.Generic;
using AbilityKit.BattleScenario.Editor;
using NUnit.Framework;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario.Tests
{
    public sealed class PreviewPlaybackTests
    {
        [Test]
        public void TimelineAcceptsFrameDataWithoutAProjectType()
        {
            var timeline = new PreviewTimeline<int>(20, new List<int> { 9, 3, 7 });

            Assert.That(timeline.TickRate, Is.EqualTo(20));
            Assert.That(timeline.Frames, Is.EqualTo(new[] { 9, 3, 7 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PreviewTimeline<int>(0, new List<int> { 9 }));
            Assert.Throws<ArgumentException>(() => new PreviewTimeline<int>(20, new List<int>()));
        }

        [Test]
        public void ClockAccumulatesFractionsCapsLongUpdatesAndResets()
        {
            var clock = new PreviewPlaybackClock();
            clock.Reset(10);

            Assert.That(clock.Advance(10.0625, 10), Is.Zero);
            Assert.That(clock.FrameFraction, Is.EqualTo(0.625f));
            Assert.That(clock.Advance(10.125, 10), Is.EqualTo(1));
            Assert.That(clock.FrameFraction, Is.EqualTo(0.25f));
            Assert.That(clock.Advance(30, 10), Is.EqualTo(1));
            Assert.That(clock.FrameFraction, Is.EqualTo(0.45f).Within(0.0001f));

            clock.Reset(50);
            Assert.That(clock.FrameFraction, Is.Zero);
            Assert.That(clock.Advance(50, 10), Is.Zero);
        }
    }
}
