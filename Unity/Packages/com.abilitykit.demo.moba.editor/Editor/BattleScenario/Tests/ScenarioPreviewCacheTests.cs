using System;
using System.IO;
using AbilityKit.BattleScenario;
using AbilityKit.BattleScenario.Editor;
using NUnit.Framework;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario.Tests
{
    public sealed class ScenarioPreviewCacheTests
    {
        private string _directory;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "abilitykit-preview-cache-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var path in Directory.EnumerateFiles(_directory)) File.Delete(path);
            Directory.Delete(_directory);
        }

        [Test]
        public void AliasHitsRefreshRecencyAndEvictionOnlyRecreatesTheOldest()
        {
            var first = SaveCase("first");
            var second = SaveCase("second");
            var third = SaveCase("third");
            var cache = new ScenarioPreviewCache<int>(2);
            var created = 0;

            Assert.That(cache.GetOrCreate(first, scenario => ++created), Is.EqualTo(1));
            Assert.That(cache.GetOrCreate(second, scenario => ++created), Is.EqualTo(2));
            Assert.That(cache.GetOrCreate(Path.Combine(_directory, ".", Path.GetFileName(first)), scenario => ++created), Is.EqualTo(1));
            Assert.That(cache.Contains(second), Is.True);
            Assert.That(cache.GetOrCreate(third, scenario => ++created), Is.EqualTo(3));
            Assert.That(cache.Count, Is.EqualTo(2));
            Assert.That(cache.Contains(first), Is.True);
            Assert.That(cache.Contains(second), Is.False);
            Assert.That(cache.GetOrCreate(second, scenario => ++created), Is.EqualTo(4));
        }

        [Test]
        public void MissingSourceOrFailedRebuildDoesNotLeaveAStalePreview()
        {
            var path = SaveCase("original");
            var cache = new ScenarioPreviewCache<string>(2);
            Assert.That(cache.GetOrCreate(path, scenario => scenario.CaseId), Is.EqualTo("original"));

            File.Delete(path);
            Assert.Throws<FileNotFoundException>(() => cache.GetOrCreate(path, scenario => scenario.CaseId));
            Assert.That(cache.Contains(path), Is.False);

            SaveCase("original");
            Assert.That(cache.GetOrCreate(path, scenario => scenario.CaseId), Is.EqualTo("original"));
            BattleScenarioCodec.Save(path, new BattleScenarioDocument { CaseId = "changed" });
            Assert.Throws<InvalidOperationException>(() => cache.GetOrCreate(path, scenario => throw new InvalidOperationException()));
            Assert.That(cache.Count, Is.Zero);
            Assert.That(cache.GetOrCreate(path, scenario => scenario.CaseId), Is.EqualTo("changed"));

            cache.Clear();
            Assert.That(cache.Contains(path), Is.False);
        }

        [Test]
        public void SceneContentChangesInvalidateEvenWhenTimestampStaysTheSame()
        {
            var path = SaveCase("with-scene");
            var scenePath = Path.Combine(_directory, "setup.battlescene");
            var scene = new BattleSceneDocument { SceneId = "setup", DisplayName = "A" };
            BattleScenarioCodec.Save(path, new BattleScenarioDocument { CaseId = "with-scene", ScenarioRef = "setup" });
            BattleScenarioCodec.SaveScene(scenePath, scene);
            var cache = new ScenarioPreviewCache<int>(2);
            var created = 0;

            Assert.That(cache.GetOrCreate(path, scenario => ++created), Is.EqualTo(1));
            var lastWrite = File.GetLastWriteTimeUtc(scenePath);
            scene.DisplayName = "B";
            BattleScenarioCodec.SaveScene(scenePath, scene);
            File.SetLastWriteTimeUtc(scenePath, lastWrite);
            Assert.That(cache.GetOrCreate(path, scenario => ++created), Is.EqualTo(2));
            Assert.That(cache.GetOrCreate(path, scenario => ++created), Is.EqualTo(2));

            File.Delete(scenePath);
            Assert.Throws<FileNotFoundException>(() => cache.GetOrCreate(path, scenario => ++created));
            Assert.That(cache.Contains(path), Is.False);
        }

        private string SaveCase(string id)
        {
            var path = Path.Combine(_directory, id + ".battlescenario");
            BattleScenarioCodec.Save(path, new BattleScenarioDocument { CaseId = id });
            return path;
        }
    }
}
