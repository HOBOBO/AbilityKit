using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AbilityKit.GameplayTags;
using AbilityKit.GameplayTags.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Demo.Moba.Diagnostics.Tests
{
    /// <summary>
    /// 验证示例标签库能由正式管理器加载并使用包内导出器重新生成。
    /// </summary>
    public sealed class MobaGameplayTagDatabaseEditorTests
    {
        private const string DatabasePath = "Packages/com.abilitykit.demo.moba.view.runtime/Configs/GameplayTags/GameplayTagDatabase.asset";
        private const string DatabasePathPreference = "AbilityKit.GameplayTags.DatabasePath";

        /// <summary>
        /// 打开已迁移的标签库，验证 C# 生成类型独立于运行时类型，且 JSON 能无损回读。
        /// </summary>
        [Test]
        public void DemoDatabase_LoadsInTagManagerAndExportsWithoutChangingAsset()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameplayTagDatabase>(DatabasePath);
            Assert.That(asset, Is.Not.Null, "示例标签库必须使用 GameplayTags 包的资产类型。");
            Assert.That(asset.Entries, Is.Not.Empty);
            var sourceBytes = File.ReadAllBytes(DatabasePath);
            var metaBytes = File.ReadAllBytes(DatabasePath + ".meta");
            var hadPreference = EditorPrefs.HasKey(DatabasePathPreference);
            var previousPath = EditorPrefs.GetString(DatabasePathPreference);
            var scratchGuid = AssetDatabase.CreateFolder("Assets", "AbilityKitGameplayTagsTest-" + Guid.NewGuid().ToString("N"));
            Assert.That(scratchGuid, Is.Not.Empty);
            var scratch = AssetDatabase.GUIDToAssetPath(scratchGuid);
            var csharpPath = scratch + "/ProjectGameplayTags.cs.txt";
            var jsonPath = scratch + "/GameplayTags.json";
            GameplayTagManagerWindow window = null;

            try
            {
                EditorPrefs.SetString(DatabasePathPreference, DatabasePath);
                window = ScriptableObject.CreateInstance<GameplayTagManagerWindow>();
                var loaded = GetWindowField<GameplayTagDatabase>(window, "_db");
                Assert.That(loaded, Is.SameAs(asset));

                InvokeExporter("GameplayTagLibExporter", "Export", loaded, csharpPath);
                var exportedText = AssetDatabase.LoadAssetAtPath<TextAsset>(csharpPath);
                Assert.That(exportedText, Is.Not.Null);
                var generated = exportedText.text;
                Assert.That(generated, Does.Contain("namespace AbilityKit.GameplayTags.Generated"));
                Assert.That(generated, Does.Contain("public static class ProjectGameplayTags"));
                Assert.That(generated, Does.Not.Contain("public static class " + nameof(GameplayTagsLib)));
                foreach (var entry in loaded.Entries)
                {
                    Assert.That(generated, Does.Contain("\"" + entry.Name + "\";"));
                }

                InvokeExporter("GameplayTagJsonExporter", "ExportToFile", loaded, jsonPath);
                var restored = (List<GameplayTagDatabase.Entry>)InvokeExporter(
                    "GameplayTagJsonExporter", "ParseFromJson", File.ReadAllText(jsonPath));
                Assert.That(restored.Select(Describe), Is.EqualTo(loaded.Entries.OrderBy(entry => entry.Name, StringComparer.Ordinal).Select(Describe)));
                Assert.That(File.ReadAllBytes(DatabasePath), Is.EqualTo(sourceBytes));
                Assert.That(File.ReadAllBytes(DatabasePath + ".meta"), Is.EqualTo(metaBytes));
            }
            finally
            {
                if (window != null)
                {
                    UnityEngine.Object.DestroyImmediate(window);
                }

                if (hadPreference)
                {
                    EditorPrefs.SetString(DatabasePathPreference, previousPath);
                }
                else
                {
                    EditorPrefs.DeleteKey(DatabasePathPreference);
                }

                AssetDatabase.DeleteAsset(scratch);
            }
        }

        /// <summary>
        /// 启动和新建都拒绝覆盖已占用的路径，并允许随后选择有效库。
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void Manager_RejectsOccupiedPathWithoutChangingAssetOrSelection(bool imported)
        {
            var hadPreference = EditorPrefs.HasKey(DatabasePathPreference);
            var previousPath = EditorPrefs.GetString(DatabasePathPreference);
            var scratch = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(
                "Assets", "AbilityKitGameplayTagsTest-" + Guid.NewGuid().ToString("N")));
            Assert.That(scratch, Is.Not.Empty);
            var occupiedPath = scratch + "/Existing.asset";
            var newPath = scratch + "/NewDatabase.asset";
            GameplayTagManagerWindow window = null;

            try
            {
                if (imported)
                {
                    AssetDatabase.CreateAsset(new AnimationClip(), occupiedPath);
                    Assert.That(AssetDatabase.LoadMainAssetAtPath(occupiedPath), Is.TypeOf<AnimationClip>());
                }
                else
                {
                    File.WriteAllText(occupiedPath, "已有但未导入的项目文件");
                    Assert.That(AssetDatabase.AssetPathToGUID(occupiedPath, AssetPathToGUIDOptions.OnlyExistingAssets), Is.Empty);
                }

                var expectedAsset = File.ReadAllBytes(occupiedPath);
                var expectedMeta = imported ? File.ReadAllBytes(occupiedPath + ".meta") : null;
                EditorPrefs.SetString(DatabasePathPreference, occupiedPath);
                window = ScriptableObject.CreateInstance<GameplayTagManagerWindow>();

                Assert.That(GetWindowField<GameplayTagDatabase>(window, "_db"), Is.Null);
                Assert.That(GetWindowField<object>(window, "_tree"), Is.Null);
                Assert.That(GetWindowField<string>(window, "_databaseError"), Does.Contain(occupiedPath));
                Assert.That(EditorPrefs.GetString(DatabasePathPreference), Is.EqualTo(occupiedPath));
                Assert.That(File.ReadAllBytes(occupiedPath), Is.EqualTo(expectedAsset));

                var loadOrCreate = typeof(GameplayTagManagerWindow).GetMethod("LoadOrCreateDatabase", BindingFlags.Instance | BindingFlags.NonPublic);
                loadOrCreate.Invoke(window, new object[] { newPath });
                var created = AssetDatabase.LoadAssetAtPath<GameplayTagDatabase>(newPath);
                Assert.That(created, Is.Not.Null);
                Assert.That(GetWindowField<GameplayTagDatabase>(window, "_db"), Is.SameAs(created));
                Assert.That(GetWindowField<string>(window, "_databaseError"), Is.Null);
                var tree = GetWindowField<object>(window, "_tree");
                Assert.That(tree, Is.Not.Null);

                loadOrCreate.Invoke(window, new object[] { occupiedPath });
                Assert.That(GetWindowField<GameplayTagDatabase>(window, "_db"), Is.SameAs(created));
                Assert.That(GetWindowField<object>(window, "_tree"), Is.SameAs(tree));
                Assert.That(GetWindowField<string>(window, "_databaseError"), Does.Contain(occupiedPath));
                Assert.That(EditorPrefs.GetString(DatabasePathPreference), Is.EqualTo(newPath));
                Assert.That(File.ReadAllBytes(occupiedPath), Is.EqualTo(expectedAsset));
                if (expectedMeta != null)
                {
                    Assert.That(File.ReadAllBytes(occupiedPath + ".meta"), Is.EqualTo(expectedMeta));
                }
            }
            finally
            {
                if (window != null)
                {
                    UnityEngine.Object.DestroyImmediate(window);
                }

                if (hadPreference)
                {
                    EditorPrefs.SetString(DatabasePathPreference, previousPath);
                }
                else
                {
                    EditorPrefs.DeleteKey(DatabasePathPreference);
                }

                AssetDatabase.DeleteAsset(scratch);
            }
        }

        private static T GetWindowField<T>(GameplayTagManagerWindow window, string fieldName) where T : class
        {
            return (T)typeof(GameplayTagManagerWindow).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
        }

        private static (string Name, string Comment, string Category) Describe(GameplayTagDatabase.Entry entry)
        {
            return (entry.Name, entry.Comment ?? string.Empty, entry.Category ?? string.Empty);
        }

        private static object InvokeExporter(string typeName, string methodName, params object[] arguments)
        {
            var windowType = typeof(GameplayTagManagerWindow);
            var exporter = windowType.Assembly.GetType(windowType.Namespace + "." + typeName, throwOnError: true);
            return exporter.GetMethod(methodName, BindingFlags.Static | BindingFlags.Public).Invoke(null, arguments);
        }
    }
}
