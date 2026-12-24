#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Editor.Utilities;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Editor.Tests
{
    public sealed class TriggerAuthoringMobaMigrationTests
    {
        [Test]
        public void PublicationPreview_FindsRulesChangedInEitherTarget()
        {
            const string candidate = "{\"Triggers\":[{\"TriggerId\":1,\"Priority\":10},{\"TriggerId\":2}]}";
            const string staleUnity = "{\"Triggers\":[{\"TriggerId\":1,\"Priority\":0},{\"TriggerId\":2}]}";
            const string staleConsole = "{\"Triggers\":[{\"TriggerId\":1,\"Priority\":10},{\"TriggerId\":3}]}";
            Assert.That(TriggerAuthoringMobaMigration.FindChangedRules(candidate, new[] { staleUnity, staleConsole }),
                Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(TriggerAuthoringMobaMigration.FindChangedRules(candidate, new[] { candidate, candidate + "\n" }), Is.Empty);
        }

        [Test]
        public void PublishVerified_DoesNotReplayBlockedStaleOrFailedPublications()
        {
            var root = Path.Combine(Path.GetTempPath(), "AbilityKitTriggerPublish", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var outputs = new[] { Path.Combine(root, "unity.json"), Path.Combine(root, "console.json") };
                foreach (var path in outputs) File.WriteAllText(path, "old");
                var calls = 0;
                var confirmed = Preview("new");
                var blocked = Preview("new");
                blocked.Blocker = "未保存";
                Assert.Throws<InvalidOperationException>(() => TriggerAuthoringMobaMigration.PublishVerified(confirmed, blocked, () => calls++));
                Assert.Throws<InvalidOperationException>(() => TriggerAuthoringMobaMigration.PublishVerified(confirmed, Preview("different"), () => calls++));
                Assert.That(outputs.Select(File.ReadAllText), Is.EqualTo(new[] { "old", "old" }));

                Assert.Throws<InvalidDataException>(() => TriggerAuthoringMobaMigration.PublishVerified(
                    Preview("new", "new"), Preview("new", "new"), () => calls++));
                Assert.That(calls, Is.Zero);

                TriggerAuthoringMobaMigration.PublishVerified(confirmed, Preview("new"), () =>
                {
                    Assert.That(outputs.Select(File.ReadAllText), Is.EqualTo(new[] { "new", "new" }));
                    calls++;
                });
                Assert.That(calls, Is.EqualTo(1));

                TriggerAuthoringMobaMigration.PublicationPreview Preview(string aggregate, string previous = "old") =>
                    new TriggerAuthoringMobaMigration.PublicationPreview
                    {
                        Aggregate = aggregate, Paths = outputs, Previous = new[] { previous, previous }
                    };
            }
            finally { Directory.Delete(root, true); }
        }

        [Test]
        public void ProductionAuthoringAssets_ResolveFromMobaViewPackage()
        {
            var project = AssetDatabase.LoadAssetAtPath<TriggerAuthoringProjectAsset>(
                TriggerAuthoringMobaMigration.ProjectAssetPath);
            Assert.That(project, Is.Not.Null);
            Assert.That(project.RuntimeOutputRoot,
                Is.EqualTo(TriggerAuthoringMobaMigration.OutputRoot + "/RuntimePreview"));

            foreach (var name in new[]
                     {
                         "ability_moba_skills", "buff_moba_buffs",
                         "passive_moba_passives", "gameplay_moba_rules"
                     })
            {
                var path = TriggerAuthoringMobaMigration.OutputRoot + "/Packages/" + name + ".Module.asset";
                var module = AssetDatabase.LoadAssetAtPath<TriggerAuthoringModuleAsset>(path);
                Assert.That(module, Is.Not.Null, path);
                Assert.That(module.SourceJsonPath,
                    Does.StartWith(TriggerAuthoringMobaMigration.OutputRoot + "/"), path);
                var sourcePath = Path.Combine(
                    Directory.GetParent(Application.dataPath)?.FullName ?? Directory.GetCurrentDirectory(),
                    module.SourceJsonPath);
                Assert.That(File.Exists(sourcePath), Is.True, sourcePath);
                var sync = TriggerAuthoringSourceSync.Inspect(module, sourcePath);
                Assert.That(sync.State, Is.EqualTo(TriggerAuthoringSyncState.InSync),
                    $"{path} 与 {module.SourceJsonPath} 未同步：{sync.Error}");
            }
        }

        [Test]
        public void CheckedInProductionModules_ValidateCompileAndMatchRuntimeOutputs()
        {
            Assert.DoesNotThrow(TriggerAuthoringMobaMigration.CheckRuntimeBatch);
        }

        [Test]
        public void NewProjects_HaveDistinctPreviewRootsBesideTheirProjectAssets()
        {
            var folderName = "AbilityKitTriggerProjectTest_" + Guid.NewGuid().ToString("N");
            var folder = "Assets/" + folderName;
            AssetDatabase.CreateFolder("Assets", folderName);
            try
            {
                var first = TriggerAuthoringProjectSetup.CreateProjectWithCatalogs(folder, "Project");
                var second = TriggerAuthoringProjectSetup.CreateProjectWithCatalogs(folder, "Project");
                Assert.That(first, Is.Not.Null);
                Assert.That(second, Is.Not.Null);
                foreach (var project in new[] { first, second })
                {
                    var name = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(project));
                    Assert.That(project.RuntimeOutputRoot, Is.EqualTo(folder + "/" + name + ".RuntimePreview"));
                }
                Assert.That(first.RuntimeOutputRoot, Is.Not.EqualTo(second.RuntimeOutputRoot));
            }
            finally
            {
                AssetDatabase.DeleteAsset(folder);
            }
        }
    }
}
#endif
