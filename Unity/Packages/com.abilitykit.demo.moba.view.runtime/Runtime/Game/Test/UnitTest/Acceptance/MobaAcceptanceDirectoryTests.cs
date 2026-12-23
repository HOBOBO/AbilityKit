using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class MobaAcceptanceDirectoryTests : MobaAcceptanceTestBase
    {
        private const string Skill10010101ExpectationPath = "Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/Expectations/skill_10010101.expected.json";
        private const string Skill10020301ExpectationPath = "Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/Expectations/skill_10020301.expected.json";

        [Test]
        public void TimelineEffectSkills_WithConfiguredTriggers_HaveFormalAcceptanceContracts()
        {
            var (configs, plans) = LoadPublishedContent();
            var expectationDirectory = MobaAcceptanceRunner.ResolveProjectRelativePath(ExpectationDirectory);
            var expectedSkillIds = MobaAcceptanceDraftGenerator.FindTimelineEffectSkillIds(configs, plans);
            var coveredSkillIds = FindCoveredSkillIds(expectationDirectory, formalOnly: true);

            var missing = expectedSkillIds.Except(coveredSkillIds).ToArray();
            Assert.That(missing, Is.Empty, $"Missing formal acceptance contracts for {missing.Length}/{expectedSkillIds.Length} timeline effect skills: {string.Join(", ", missing)}. Draft files do not satisfy this gate.");
        }

        [Test]
        public void AcceptanceExpectationDirectory_ExportsBatchSummary()
        {
            var batch = MobaAcceptanceRunner.RunExpectationDirectory(
                new MobaAcceptanceRunOptions
                {
                    ArtifactDirectory = ArtifactDirectory,
                    ExportArtifacts = true,
                    TraceExport = new MobaAcceptanceTraceExportOptions(),
                    Recursive = true
                },
                ExpectationDirectory);

            Assert.GreaterOrEqual(batch.total, 1);
            Assert.AreEqual(batch.total, batch.passed + batch.failed);
            Assert.IsTrue(string.IsNullOrEmpty(batch.categoryFilter));
            Assert.IsTrue(batch.allPassed, "Acceptance batch has failed cases; inspect " + batch.batchSummaryJsonPath);
            Assert.IsTrue(File.Exists(batch.batchSummaryJsonPath), $"Batch summary artifact missing: {batch.batchSummaryJsonPath}");
            Assert.IsTrue(File.Exists(Path.Combine(batch.artifactDirectory, "batch_summary_v1.json")), "Generic artifact-v1 batch summary missing.");
            string sharedRunId = null;
            for (var i = 0; i < batch.results.Length; i++)
            {
                Assert.IsNotNull(batch.results[i].summary, "Passing batch case must expose its summary: " + batch.results[i].caseId);
                Assert.IsTrue(
                    File.Exists(batch.results[i].summary.traceTextPath),
                    "Human-readable trace artifact missing: " + batch.results[i].summary.traceTextPath);
                var v1Path = Path.Combine(batch.artifactDirectory, batch.results[i].caseId + "_artifact-v1.json");
                Assert.IsTrue(File.Exists(v1Path), "Generic artifact-v1 case summary missing: " + v1Path);
                var v1Json = File.ReadAllText(v1Path);
                StringAssert.Contains("\"schemaVersion\": 1", v1Json);
                StringAssert.Contains("\"com.abilitykit.moba\"", v1Json);
                var runId = ReadJsonString(v1Json, "runId");
                Assert.IsFalse(string.IsNullOrEmpty(runId));
                if (sharedRunId == null) sharedRunId = runId;
                else Assert.AreEqual(sharedRunId, runId, "Cases in one batch must share a runId.");
                Assert.IsTrue(File.Exists(Path.Combine(batch.artifactDirectory, batch.results[i].caseId + "_trace-v1.jsonl")));
            }
        }

        [Test]
        public void ArtifactV1_RelativeUriRejectsPathsOutsideArtifactRoot()
        {
            var root = Path.Combine(Path.GetTempPath(), "artifact-root");
            var outside = Path.Combine(Path.GetTempPath(), "artifact-escape.json");
            Assert.Throws<InvalidOperationException>(() => MobaAcceptanceArtifactV1Adapter.RelativeUri(root, outside));
        }

        private static string ReadJsonString(string json, string property)
        {
            var marker = "\"" + property + "\": \"";
            var start = json.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0) return null;
            start += marker.Length;
            var end = json.IndexOf('"', start);
            return end < 0 ? null : json.Substring(start, end - start);
        }

        [Test]
        public void RunOptions_DefaultDoesNotExportTraceText()
        {
            var options = new MobaAcceptanceRunOptions
            {
                ArtifactDirectory = Path.Combine(ArtifactDirectory, "default-no-trace-" + Guid.NewGuid().ToString("N")),
                ExportArtifacts = false
            };

            Assert.IsNull(options.TraceExport);
            Assert.IsFalse(options.ShouldExportTraceText);

            var summary = MobaAcceptanceRunner.RunSkillExpectationFile(options, Skill10010101ExpectationPath);

            Assert.IsFalse(File.Exists(summary.traceTextPath), "Default run options must not write a trace text artifact: " + summary.traceTextPath);
        }

        [Test]
        public void TraceText_FormatsParentChildTreeAndDiagnosticFields()
        {
            var summary = new MobaAcceptanceSummary
            {
                caseId = "trace_text_example",
                worldId = "test-world",
                tickRate = 30,
                result = new MobaAcceptanceResult
                {
                    passed = true,
                    finalFrame = 8,
                    finalTimeMs = 267,
                    effectRootId = 1
                },
                coverage = new MobaAcceptanceCoverageSummary
                {
                    expectedTraceNodeCount = 2,
                    matchedExpectedTraceNodeCount = 2,
                    expectedActionCount = 1,
                    executedExpectedActionCount = 1
                },
                traceCounts = new[]
                {
                    new MobaAcceptanceTraceCount { kind = "EffectAction", count = 1 },
                    new MobaAcceptanceTraceCount { kind = "EffectExecution", count = 1 }
                }
            };
            var records = new[]
            {
                new MobaAcceptanceTraceRecord
                {
                    nodeId = 1,
                    rootId = 1,
                    kind = "EffectExecution",
                    kindValue = 2,
                    configId = 1001,
                    configLabel = "Effect Fire (#1001)",
                    sourceActorId = 10,
                    sourceActorLabel = "来源角色 player (#10)",
                    targetActorId = 20,
                    targetActorLabel = "目标角色 enemy (#20)",
                    childCount = 1,
                    isRoot = true
                },
                new MobaAcceptanceTraceRecord
                {
                    nodeId = 2,
                    rootId = 1,
                    parentId = 1,
                    kind = "EffectAction",
                    kindValue = 3,
                    configId = 2001,
                    configLabel = "Damage (#2001)",
                    frame = 3,
                    timeMs = 100,
                    isEnded = true,
                    endedFrame = 3,
                    endReason = 1
                }
            };

            var text = MobaAcceptanceTraceExporter.BuildTraceText(summary, records);

            StringAssert.Contains("用例: trace_text_example", text);
            StringAssert.Contains("Root #1", text);
            StringAssert.Contains("- [1] EffectExecution", text);
            StringAssert.Contains("  - [2] EffectAction", text);
            StringAssert.Contains("配置: id=2001", text);
            StringAssert.Contains("状态=已结束 endedFrame=3 reason=1", text);
        }

        [Test]
        public void ContractCategory_ShouldContainBuffAcceptanceContract()
        {
            var expectation = LoadExpectation(Skill10020301ExpectationPath);
            Assert.AreEqual("contract", MobaAcceptanceRunner.ResolveCategory(expectation));
            Assert.IsFalse(MobaAcceptanceRunner.HasTag(expectation, "golden"));
            Assert.IsTrue(MobaAcceptanceRunner.HasTag(expectation, "buff"));
        }

        [Test]
        public void GoldenCategory_ShouldContainRepresentativeGoldenSample()
        {
            var expectation = LoadExpectation(Skill10010101ExpectationPath);
            Assert.AreEqual("golden", MobaAcceptanceRunner.ResolveCategory(expectation));
            Assert.IsTrue(MobaAcceptanceRunner.HasTag(expectation, "golden"));
            Assert.IsTrue(MobaAcceptanceRunner.HasTag(expectation, "dash"));
        }

        [Test]
        public void AcceptanceRunner_ShouldFilterByCategoryAndTag()
        {
            var contractBatch = MobaAcceptanceRunner.RunContractExpectationDirectory(ExpectationDirectory, ArtifactDirectory, exportArtifacts: false, recursive: true, tagFilter: "buff");
            var goldenBatch = MobaAcceptanceRunner.RunGoldenExpectationDirectory(ExpectationDirectory, ArtifactDirectory, exportArtifacts: false, recursive: true, tagFilter: "projectile");

            Assert.AreEqual("contract", contractBatch.categoryFilter);
            Assert.AreEqual("buff", contractBatch.tagFilter);
            Assert.GreaterOrEqual(contractBatch.total, 1);
            Assert.IsTrue(contractBatch.allPassed);
            Assert.AreEqual("golden", goldenBatch.categoryFilter);
            Assert.AreEqual("projectile", goldenBatch.tagFilter);
            Assert.GreaterOrEqual(goldenBatch.total, 1);
            Assert.IsTrue(goldenBatch.allPassed);
        }

        private static int[] FindCoveredSkillIds(string expectationDirectory, bool formalOnly)
        {
            Assert.IsTrue(Directory.Exists(expectationDirectory), "Expectation directory missing: " + expectationDirectory);

            var files = Directory.GetFiles(expectationDirectory, "*.expected.json", SearchOption.AllDirectories);
            var result = new List<int>();
            for (var i = 0; i < files.Length; i++)
            {
                var expectation = MobaAcceptanceRunner.LoadExpectation(files[i]);
                var category = MobaAcceptanceRunner.ResolveCategory(expectation);
                if (formalOnly && string.Equals(category, "draft", StringComparison.OrdinalIgnoreCase)) continue;
                if (formalOnly && !string.Equals(category, "contract", StringComparison.OrdinalIgnoreCase) && !string.Equals(category, "golden", StringComparison.OrdinalIgnoreCase)) continue;
                if (expectation.config != null && expectation.config.skillId > 0) result.Add(expectation.config.skillId);
            }

            result.Sort();
            return result.ToArray();
        }

    }
}
