using AbilityKit.Network.Sdk.Editor;
using AbilityKit.Network.Runtime.Conditioning;
using NUnit.Framework;

namespace AbilityKit.Network.Sdk.Editor.Tests
{
    public sealed class NetworkSimulationWindowTests
    {
        [TestCase(1000, 180, 80, 1000, 180, 80)]
        [TestCase(200, 180, 80, 200, 180, 20)]
        [TestCase(100, 180, 80, 100, 100, 0)]
        [TestCase(0, 180, 80, 0, 0, 0)]
        [TestCase(-1, -10, -10, 0, 0, 0)]
        [TestCase(200, -10, -10, 200, 0, 0)]
        [TestCase(int.MaxValue, 45000, int.MaxValue, 60000, 45000, 15000)]
        public void DelayDraftPreservesBaseLatencyBeforeLimitingJitter(
            int limitMs, int latencyMs, int jitterMs, int expectedLimit, int expectedLatency, int expectedJitter)
        {
            var actual = NetworkSimulationWindow.ClampDelayDraft(limitMs, latencyMs, jitterMs);
            Assert.That(actual, Is.EqualTo((expectedLimit, expectedLatency, expectedJitter)));
        }

        [Test]
        public void RecentEffectsSeparateDirectionsAndDoNotCountPassThrough()
        {
            var decisions = new[]
            {
                Decision(false, 120),
                Decision(false, 100),
                Decision(false, 125),
                Decision(true, 100, NetworkConditionDropReason.RandomLoss),
                Decision(true, 100, reordered: true),
                Decision(true, 100)
            };
            Assert.That(NetworkSimulationWindow.CountRecentEffect(decisions, 1, false), Is.EqualTo((2, 1)));
            Assert.That(NetworkSimulationWindow.CountRecentEffect(decisions, 1, true), Is.EqualTo((3, 2)));
            Assert.That(NetworkSimulationWindow.CountRecentEffect(decisions, 5, false), Is.EqualTo((0, 0)));
        }

        [Test]
        public void WeakNetworkPresetsDoNotDropOrReorderPackets()
        {
            foreach (var profile in new[] { NetworkConditionProfile.Mobile4G, NetworkConditionProfile.PoorWifi })
            {
                var preset = NetworkSimulationWindow.CreateWindowPreset(profile);
                Assert.That(preset.BaseLatencyMs, Is.EqualTo(profile.BaseLatencyMs));
                Assert.That(preset.JitterMs, Is.EqualTo(profile.JitterMs));
                Assert.That(preset.BandwidthKbps, Is.EqualTo(profile.BandwidthKbps));
                Assert.That(preset.PacketLossRate, Is.Zero);
                Assert.That(preset.ReorderRate, Is.Zero);
            }
        }

        private static NetworkConditionDecision Decision(bool inbound, long delivery,
            NetworkConditionDropReason dropReason = NetworkConditionDropReason.None, bool reordered = false) =>
            new NetworkConditionDecision(100, delivery, inbound, 10, 1, dropReason, reordered);
    }
}
