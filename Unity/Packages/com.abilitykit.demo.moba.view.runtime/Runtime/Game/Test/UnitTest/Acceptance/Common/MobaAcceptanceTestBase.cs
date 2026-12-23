using System.IO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Game.Battle.Moba.Config;
using AbilityKit.Triggering.Runtime.Plan.Json;
using NUnit.Framework;

namespace AbilityKit.Game.Test.UnitTest
{
    public abstract class MobaAcceptanceTestBase
    {
        protected const string ExpectationDirectory = "Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/Expectations";
        protected const string ArtifactDirectory = "local/Logs/moba-acceptance";

        protected static (MobaConfigDatabase Configs, TriggerPlanJsonDatabase Plans) LoadPublishedContent()
        {
            var assets = new ResourcesTextAssetLoader();
            var configs = MobaConfigLoader.LoadDefault(assets);
            var plans = MobaTriggerPlanLoader.Load(new MobaTriggerPlanDatabaseFactory.EtFileSystemAdapter(assets),
                MobaTriggerPlanLoadProfile.Default, cueFactory: null);
            return (configs, plans);
        }

        protected static MobaAcceptanceSummary RunExpectationFile(string expectationPath, bool exportArtifacts = true)
        {
            return MobaAcceptanceRunner.RunSkillExpectationFile(expectationPath, ArtifactDirectory, exportArtifacts);
        }

        protected static MobaAcceptanceSummary RunExpectation(MobaAcceptanceExpectation expectation, bool exportArtifacts = true)
        {
            return MobaAcceptanceRunner.RunSkillExpectation(expectation, ArtifactDirectory, exportArtifacts);
        }

        protected static MobaAcceptanceExpectation LoadExpectation(string expectationPath)
        {
            return MobaAcceptanceRunner.LoadExpectation(expectationPath);
        }

        protected static MobaAcceptanceTraceRecord[] LoadTraceRecords(MobaAcceptanceSummary summary)
        {
            Assert.IsNotNull(summary, "Acceptance summary is required before loading trace records.");
            return MobaAcceptanceRunner.LoadTraceRecords(summary.traceJsonlPath);
        }

        protected static void AssertPassed(MobaAcceptanceSummary summary)
        {
            Assert.IsNotNull(summary, "Acceptance summary is required.");
            Assert.IsTrue(summary.result.passed);
        }

        protected static void AssertNoMissingTraceNodes(MobaAcceptanceSummary summary)
        {
            Assert.IsNotNull(summary, "Acceptance summary is required.");
            Assert.AreEqual(0, summary.result.missingExpectedTraceNodeCount, summary.coverage != null ? summary.coverage.missingTraceNodes : string.Empty);
        }

        protected static void AssertArtifactsExist(MobaAcceptanceSummary summary)
        {
            Assert.IsNotNull(summary, "Acceptance summary is required.");
            Assert.IsTrue(File.Exists(summary.traceJsonlPath), $"Trace jsonl artifact missing: {summary.traceJsonlPath}");
            Assert.IsTrue(File.Exists(summary.summaryJsonPath), $"Summary json artifact missing: {summary.summaryJsonPath}");
        }

        protected static void AssertBuffPresentationCue(MobaSkillConfigTestHarness harness, int actorId, int buffId, string message)
        {
            var cues = harness.World.Services.Resolve<MobaPresentationCueSnapshotService>();
            var prefix = $"buff:{actorId}:{buffId}:";
            foreach (var key in cues.ActiveCues.Keys)
                if (key.StartsWith(prefix, System.StringComparison.Ordinal)) return;
            Assert.Fail(message + $" expected active cue key prefix '{prefix}'.");
        }
    }
}
