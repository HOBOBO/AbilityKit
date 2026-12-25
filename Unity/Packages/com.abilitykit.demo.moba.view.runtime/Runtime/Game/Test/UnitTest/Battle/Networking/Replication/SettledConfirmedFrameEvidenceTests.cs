using System.Collections.Generic;
using NUnit.Framework;

namespace AbilityKit.Game.Test.UnitTest
{
    /// <summary>
    /// 验证确认冻结、重演覆盖与证据缺口，不依赖网络或二进制载荷。
    /// </summary>
    public sealed class SettledConfirmedFrameEvidenceTests
    {
        [Test]
        public void MatchingConfirmationWithoutTickFreezesHistoricalFrame()
        {
            var rows = new List<SettledConfirmedFrameEvidence.Row>();
            var history = new SettledConfirmedFrameEvidence(0, 0, rows.Add);
            history.Observe(0, 1, 0, true, Capture);
            history.Observe(0, 2, 0, true, Capture);
            Assert.IsEmpty(rows);
            history.Observe(1, 2, 1, false, _ => throw new System.InvalidOperationException());
            Assert.AreEqual("1", rows[0].Fields["value"]);
            Assert.AreEqual("ConfirmedPredictionHistory", rows[0].Status);
        }

        [Test]
        public void ReplayedSuffixReplacesPredictionAndDropsStaleFrames()
        {
            var rows = new List<SettledConfirmedFrameEvidence.Row>();
            var history = new SettledConfirmedFrameEvidence(0, 0, rows.Add);
            history.Observe(0, 1, 0, true, Capture);
            history.Observe(0, 2, 0, true, Capture);
            history.Observe(1, 1, 1, true, _ => new Dictionary<string, string> { ["value"] = "replayed" });
            history.Observe(2, 3, 2, true, Capture);
            Assert.AreEqual("replayed", rows[0].Fields["value"]);
            Assert.AreEqual("MissingFrameObservation", rows[1].Status);
        }

        [Test]
        public void LateAttachAndReceiverMismatchAreNotMatches()
        {
            var rows = new List<SettledConfirmedFrameEvidence.Row>();
            var history = new SettledConfirmedFrameEvidence(10, 15, rows.Add);
            history.Observe(11, 15, 11, false, Capture);
            history.Observe(12, 15, 11, false, Capture);
            history.Observe(13, 15, 13, false, Capture);
            Assert.AreEqual(2, rows.Count);
            Assert.AreEqual("MissingFrameObservation", rows[0].Status);
            Assert.AreEqual("ConfirmationGateMismatch", rows[1].Status);
        }

        [Test]
        public void NoTickAtCurrentConfirmedFrameReadsCommittedWorld()
        {
            var rows = new List<SettledConfirmedFrameEvidence.Row>();
            var history = new SettledConfirmedFrameEvidence(0, 2, rows.Add);
            history.Observe(1, 1, 1, false, Capture);
            Assert.AreEqual("CurrentWorldAtConfirmation", rows[0].Status);
            Assert.AreEqual("1", rows[0].Fields["value"]);
        }

        private static Dictionary<string, string> Capture(int frame) => new() { ["value"] = frame.ToString() };
    }
}
