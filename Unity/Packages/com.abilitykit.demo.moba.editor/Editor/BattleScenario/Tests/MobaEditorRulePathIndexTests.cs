using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Triggering.Runtime.Plan.Json;
using NUnit.Framework;
using UnityEditor;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario.Tests
{
    public sealed class MobaEditorRulePathIndexTests
    {
        private const string RuleDirectory = "ability/rules";
        private const string Pattern = "**/*.json";
        private const int DuplicateTriggerId = 1807210123;

        [Test]
        public void OfficialProfile_ReusesReadOnlyPathsWithoutChangingContent()
        {
            ResourcesTextAssetLoader.InvalidateEditorResourcePaths();
            var expected = ResourcesTextAssetLoader.EnumerateEditorResourcePaths(RuleDirectory, Pattern);
            Assert.That(expected, Is.Not.Empty);
            var firstPaths = ResourcesTextAssetLoader.GetEditorResourcePaths(RuleDirectory, Pattern);
            Assert.That(firstPaths, Is.EqualTo(expected));
            Assert.That(firstPaths, Is.SameAs(ResourcesTextAssetLoader.GetEditorResourcePaths(RuleDirectory, Pattern)));
            Assert.That(((IList<string>)firstPaths).IsReadOnly, Is.True);

            var profile = MobaTriggerPlanLoadProfile.Default;
            ResourcesTextAssetLoader.InvalidateEditorResourcePaths();
            var first = Read(RuleDirectory, profile);
            var warm = Read(RuleDirectory, profile);
            Assert.That(first.Records, Is.Not.Empty);
            Assert.That(first.Revision, Is.Not.Null.And.Not.Empty);
            AssertSame(first, warm);
        }

        [Test]
        public void AssetImportMoveAndDelete_InvalidatePathsAndPreserveOverrides()
        {
            var suffix = Guid.NewGuid().ToString("N");
            var root = "Assets/__AbilityKitRulePathTest_" + suffix;
            var rules = "abilitykit-rule-path-test-" + suffix;
            var directory = root + "/Resources/" + rules;
            var profile = new MobaTriggerPlanLoadProfile(new[]
            {
                TriggerPlanLoadEntry.Directory("Override fixture", rules, Pattern),
            }, failFastOnDirectoryLoad: true);
            try
            {
                Directory.CreateDirectory(directory + "/a_branch");
                Write(directory + "/z_top.json", "top");
                Write(directory + "/a_branch/a_conflict.json", "branch");
                Refresh();
                var initial = CheckCurrent(rules, profile, null);
                Assert.That(initial.Paths, Does.Contain(rules + "/a_branch/a_conflict"));

                var imported = directory + "/m_imported.json";
                Write(imported, "imported");
                AssetDatabase.ImportAsset(imported, ImportAssetOptions.ForceSynchronousImport);
                var afterImport = CheckCurrent(rules, profile, initial.EditorPaths);
                Assert.That(afterImport.Paths, Does.Contain(rules + "/m_imported"));
                Assert.That(afterImport.Revision, Is.Not.EqualTo(initial.Revision));

                var moved = directory + "/a_branch/m_moved.json";
                Assert.That(AssetDatabase.MoveAsset(imported, moved), Is.Empty);
                Refresh();
                var afterMove = CheckCurrent(rules, profile, afterImport.EditorPaths);
                Assert.That(afterMove.Paths, Does.Not.Contain(rules + "/m_imported"));
                Assert.That(afterMove.Paths, Does.Contain(rules + "/a_branch/m_moved"));

                Assert.That(AssetDatabase.DeleteAsset(moved), Is.True);
                Refresh();
                var afterDelete = CheckCurrent(rules, profile, afterMove.EditorPaths);
                Assert.That(afterDelete.Paths, Does.Not.Contain(rules + "/a_branch/m_moved"));
                AssertSame(initial, afterDelete);
            }
            finally
            {
                AssetDatabase.DeleteAsset(root);
                Refresh();
            }
        }

        private static Capture CheckCurrent(string directory, MobaTriggerPlanLoadProfile profile, IReadOnlyList<string> previous)
        {
            var expected = ResourcesTextAssetLoader.EnumerateEditorResourcePaths(directory, Pattern);
            var actual = ResourcesTextAssetLoader.GetEditorResourcePaths(directory, Pattern);
            Assert.That(actual, Is.EqualTo(expected));
            if (previous != null) Assert.That(actual, Is.Not.SameAs(previous));
            Assert.That(ResourcesTextAssetLoader.GetEditorResourcePaths(directory, Pattern), Is.SameAs(actual));

            var result = Read(directory, profile);
            AssertSame(result, Read(directory, profile));
            var last = result.Paths.Last();
            var winner = last.EndsWith("/z_top", StringComparison.Ordinal) ? "top" :
                last.EndsWith("/a_conflict", StringComparison.Ordinal) ? "branch" : "imported";
            Assert.That(result.Winner, Is.EqualTo("index-test:" + winner));
            return result;
        }

        private static Capture Read(string directory, MobaTriggerPlanLoadProfile profile)
        {
            var loader = new ResourcesTextAssetLoader();
            var source = new PlanSource(loader);
            var database = MobaTriggerPlanLoader.Load(source, profile, new TriggerPlanJsonDatabase().CueFactory);
            return new Capture(
                ResourcesTextAssetLoader.GetEditorResourcePaths(directory, Pattern),
                source.GetFiles(directory, Pattern).ToArray(), database.ContentRevision,
                database.Records.Select(record => (record.TriggerId, record.EventName)).ToArray(),
                database.TryGetRecordByTriggerId(DuplicateTriggerId, out var record) ? record.EventName : null);
        }

        private static void AssertSame(Capture expected, Capture actual)
        {
            Assert.That(actual.Paths, Is.EqualTo(expected.Paths));
            Assert.That(actual.Records, Is.EqualTo(expected.Records));
            Assert.That(actual.Revision, Is.EqualTo(expected.Revision));
            Assert.That(actual.Winner, Is.EqualTo(expected.Winner));
        }

        private static void Refresh() => AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        private static void Write(string path, string winner) => File.WriteAllText(path,
            $"{{\"FormatVersion\":1,\"Triggers\":[{{\"TriggerId\":{DuplicateTriggerId},\"EventName\":\"index-test:{winner}\"}}]}}");

        private sealed class PlanSource : IFileSystemTextLoader
        {
            private readonly ResourcesTextAssetLoader _loader;
            internal PlanSource(ResourcesTextAssetLoader loader) => _loader = loader;
            public IEnumerable<string> GetFiles(string directory, string pattern) => _loader.GetTextAssetPaths(directory, pattern);
            public bool TryLoad(string id, out string text) => _loader.TryLoadText(id, out text);
        }

        private sealed class Capture
        {
            internal Capture(IReadOnlyList<string> editorPaths, string[] paths, string revision,
                (int Id, string Event)[] records, string winner)
            {
                EditorPaths = editorPaths;
                Paths = paths;
                Revision = revision;
                Records = records;
                Winner = winner;
            }

            internal IReadOnlyList<string> EditorPaths { get; }
            internal string[] Paths { get; }
            internal string Revision { get; }
            internal (int Id, string Event)[] Records { get; }
            internal string Winner { get; }
        }
    }
}
