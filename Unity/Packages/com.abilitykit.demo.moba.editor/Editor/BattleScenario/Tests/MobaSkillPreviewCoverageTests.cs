using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario.Tests
{
    /// <summary>
    /// 验证仅隐藏有明确证据且基线匹配的用例，无需加载表现资源或运行战斗。
    /// </summary>
    public sealed class MobaSkillPreviewCoverageTests
    {
        private string _directory;
        private string _casePath;
        private string _scenePath;
        private const string CaseSource = "{\n\"caseId\":\"fixture\",\"scenarioRef\":\"setup\"\n}";

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "moba-preview-coverage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _casePath = Path.Combine(_directory, "fixture.battlescenario");
            _scenePath = Path.Combine(_directory, "setup.battlescene");
            File.WriteAllText(_casePath, CaseSource);
            File.WriteAllText(_scenePath, "{\"sceneId\":\"setup\"}");
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_directory, recursive: true);

        [Test]
        public void CoveredScopeIsHiddenOnlyWithMatchingSource()
        {
            var index = WriteIndex();
            Assert.IsTrue(index.Evaluate(_casePath, "fixture").CanSkip);
            File.WriteAllText(_casePath, CaseSource.Replace("\n", "\r\n"));
            Assert.IsTrue(index.Evaluate(_casePath, "fixture").CanSkip);
            File.WriteAllText(_casePath, CaseSource.Replace("setup", "missing"));
            Assert.IsFalse(index.Evaluate(_casePath, "fixture").CanSkip);
            File.WriteAllText(_casePath, CaseSource.Replace("\"fixture\"", "\"changed\""));
            Assert.AreEqual("场景已变更", index.Evaluate(_casePath, "fixture").Label);
            File.WriteAllText(_casePath, CaseSource);
            File.WriteAllText(_scenePath, "{\"sceneId\":\"setup\",\"displayName\":\"Changed\"}");
            Assert.IsFalse(index.Evaluate(_casePath, "fixture").CanSkip);
            File.Delete(_scenePath);
            Assert.AreEqual("基线不可读", index.Evaluate(_casePath, "fixture").Label);
        }

        [Test]
        public void PendingScopeStaysVisibleAndRetainsWhatAlreadyPassed()
        {
            var index = WriteIndex("只补命中特效");
            var status = index.Evaluate(_casePath, "fixture");
            Assert.IsFalse(status.CanSkip);
            StringAssert.Contains("飞行动作", status.Details);
            StringAssert.Contains("只补命中特效", status.Details);
            Assert.IsFalse(index.Evaluate(_casePath, "another-case").CanSkip);
        }

        [Test]
        public void MissingBrokenOrAmbiguousIndexNeverHidesCases()
        {
            Assert.IsFalse(MobaSkillPreviewCoverage.Load(_directory, out var error).Evaluate(_casePath, "fixture").CanSkip);
            Assert.IsNull(error);
            var path = Path.Combine(_directory, MobaSkillPreviewCoverage.FileName);
            File.WriteAllText(path, "{");
            Assert.IsFalse(MobaSkillPreviewCoverage.Load(_directory, out error).Evaluate(_casePath, "fixture").CanSkip);
            Assert.IsNotNull(error);
            var entry = Entry();
            WriteDocument(new[] { entry, entry });
            Assert.IsFalse(MobaSkillPreviewCoverage.Load(_directory, out error).Evaluate(_casePath, "fixture").CanSkip);
            Assert.IsNotNull(error);
        }

        /// <summary>
        /// 验证独立预览默认列出已验收用例，待处理筛选可随时恢复为完整列表。
        /// </summary>
        [Test]
        public void PreviewLibraryListsCoveredCasesByDefaultAndRestoresThemAfterFiltering()
        {
            var window = UnityEngine.ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.RefreshLibrary();
                var all = window.GetVisibleEntries();
                var index = MobaSkillPreviewCoverage.Load(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), out var error);
                Assert.That(error, Is.Null);
                var covered = all.Where(entry => index.Evaluate(entry.Path, entry.CaseId).CanSkip)
                    .Select(entry => entry.CaseId).ToArray();
                Assert.That(covered, Does.Contain("karthus-e-mana-depleted"));
                Assert.That(all.Any(entry => entry.CaseId == "karthus-q-two-targets"), Is.True);

                window.OnlyPending = true;
                var pending = window.GetVisibleEntries().Select(entry => entry.CaseId).ToArray();
                Assert.That(pending.Intersect(covered), Is.Empty);
                Assert.That(pending, Does.Contain("jinx-e"));
                Assert.That(pending, Does.Contain("karthus-e-spirit-toggle"));
                Assert.That(pending, Does.Contain("karthus-q-committed-before-death"));
                Assert.That(pending, Does.Contain("veigar-e-late-stun"));
                Assert.That(pending, Does.Contain("veigar-r-through-terrain"));
                Assert.That(pending, Does.Contain("lux-e-owner-death-deployed"));
                Assert.That(pending, Does.Contain("lux-e-queued-detonation"));
                window.OnlyPending = false;
                Assert.That(window.GetVisibleEntries().Select(entry => entry.Path), Is.EqualTo(all.Select(entry => entry.Path)));
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        private MobaSkillPreviewCoverage WriteIndex(string pending = null)
        {
            WriteDocument(new[] { Entry(pending) });
            var index = MobaSkillPreviewCoverage.Load(_directory, out var error);
            Assert.IsNull(error);
            return index;
        }

        private string Entry(string pending = null) => "{\"caseId\":\"fixture\"," +
            $"\"sourceSha256\":\"{MobaSkillPreviewCoverage.ComputeSourceSha256(_casePath)}\"," +
            $"\"covered\":\"飞行动作\",\"pending\":\"{pending}\",\"evidence\":\"本地阶段采样记录\"" + "}";

        private void WriteDocument(string[] entries) => File.WriteAllText(
            Path.Combine(_directory, MobaSkillPreviewCoverage.FileName),
            "{\"schemaVersion\":1,\"entries\":[" + string.Join(",", entries) + "]}");
    }
}
