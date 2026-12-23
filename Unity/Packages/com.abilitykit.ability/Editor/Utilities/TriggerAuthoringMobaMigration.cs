#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AbilityKit.Ability.Config.Authoring;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Editor.Utilities
{
    /// <summary>
    /// 维护 MOBA 正式作者化模块、Source 同步和运行时聚合发布。
    /// </summary>
    internal static class TriggerAuthoringMobaMigration
    {
        internal const string OutputRoot = "Packages/com.abilitykit.demo.moba.view.runtime/Configs/MobaTriggerAuthoring";
        internal const string ProjectAssetPath = OutputRoot + "/MobaTriggerAuthoringProject.asset";
        internal const string P0ShowcaseSourceAssetPath =
            OutputRoot + "/Showcases/moba-p0-complex-skill.trigger.json";
        internal const string P0ShowcaseModuleAssetPath =
            OutputRoot + "/Packages/ability_moba_tests_p0_showcase.Module.asset";

        private const string PackageRoot = OutputRoot + "/Packages";
        private const string SourceRoot = OutputRoot + "/Sources";

        private static readonly PackageDefinition[] PackageDefinitions =
        {
            new PackageDefinition("skills", "ability.moba.skills"),
            new PackageDefinition("buffs", "buff.moba.buffs"),
            new PackageDefinition("passives", "passive.moba.passives"),
            new PackageDefinition("gameplay", "gameplay.moba.rules")
        };

        // Keeps the checked-in MOBA project catalog aligned without regenerating modules or sources.
        public static void SyncEventCatalogBatch()
        {
            var project = AssetDatabase.LoadAssetAtPath<TriggerAuthoringProjectAsset>(ProjectAssetPath);
            if (project == null || project.EventCatalog == null)
                throw new InvalidOperationException("MOBA 项目或其事件目录缺失：" + ProjectAssetPath);
            var eventCatalog = project.EventCatalog;
            eventCatalog.Events = TriggerAuthoringProjectDefaults.CreateMobaEventOverrides();
            EditorUtility.SetDirty(eventCatalog);
            AssetDatabase.SaveAssetIfDirty(eventCatalog);
            Debug.Log($"[TriggerAuthoringMobaMigration] Synchronized {eventCatalog.Events.Count} MOBA events.");
        }

        // Unity -executeMethod entry point for inspecting the editor output before publication.
        public static void ExportRuntimePreviewBatch()
        {
            var aggregate = BuildProductionRuntimeAggregate();
            var preview = Path.Combine(RepositoryRoot(), "local", "moba-trigger-editor-preview.json");
            Directory.CreateDirectory(Path.GetDirectoryName(preview));
            File.WriteAllText(preview, aggregate, new UTF8Encoding(false));
            Debug.Log($"[TriggerAuthoringMobaMigration] Exported production modules to {preview}.");
        }

        [MenuItem("Tools/AbilityKit/示例/MOBA/发布触发器执行计划")]
        public static void PublishRuntimeBatch()
        {
            WriteRuntimeAggregate(BuildProductionRuntimeAggregate(), RuntimeOutputPaths());
        }

        private static void WriteRuntimeAggregate(string aggregate, string[] outputs)
        {
            foreach (var output in outputs)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                File.WriteAllText(output, aggregate, new UTF8Encoding(false));
            }
            AssetDatabase.Refresh();
            Debug.Log($"[TriggerAuthoringMobaMigration] Published production trigger plans to {outputs.Length} runtime targets.");
        }

        public static void CheckRuntimeBatch()
        {
            CheckRuntimeAggregate(BuildProductionRuntimeAggregate(), RuntimeOutputPaths());
        }

        private static void CheckRuntimeAggregate(string aggregate, string[] outputs)
        {
            foreach (var output in outputs)
            {
                if (!File.Exists(output) || !string.Equals(File.ReadAllText(output), aggregate, StringComparison.Ordinal))
                    throw new InvalidDataException("MOBA Trigger Authoring runtime artifact is out of date: " + output);
            }
            Debug.Log("[TriggerAuthoringMobaMigration] Unity and Console trigger plans match the production modules.");
        }

        // Imports maintained Source documents without regenerating them from legacy trigger JSON.
        public static void ImportProductionSourcesBatch()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (var definition in PackageDefinitions)
            {
                var sourcePath = ProductionSourcePath(definition);
                var assetPath = ModulePath(definition);
                var asset = AssetDatabase.LoadAssetAtPath<TriggerAuthoringModuleAsset>(assetPath);
                if (asset == null) throw new FileNotFoundException("MOBA Trigger Authoring module is missing", assetPath);
                if (!File.Exists(sourcePath)) throw new FileNotFoundException("MOBA Trigger Authoring source is missing", sourcePath);

                var import = TriggerAuthoringSourceSync.Import(asset, sourcePath, force: true);
                if (!import.Success) throw new InvalidDataException(definition.ModuleId + ": " + import.Message);
                EditorUtility.SetDirty(asset);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[TriggerAuthoringMobaMigration] Imported production Trigger Authoring sources.");
        }

        // Rebuild readable production Source JSON from the maintained module assets.
        public static void ExportProductionSourcesBatch()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (var definition in PackageDefinitions)
            {
                var assetPath = PackageRoot + "/" + definition.ModuleId.Replace('.', '_') + ".Module.asset";
                var asset = AssetDatabase.LoadAssetAtPath<TriggerAuthoringModuleAsset>(assetPath);
                if (asset == null) throw new FileNotFoundException("MOBA Trigger Authoring module is missing", assetPath);
                var sourcePath = ProductionSourcePath(definition);
                var export = TriggerAuthoringSourceSync.Export(asset, sourcePath, force: true);
                if (!export.Success) throw new InvalidDataException(definition.ModuleId + ": " + export.Message);
                EditorUtility.SetDirty(asset);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[TriggerAuthoringMobaMigration] Exported production Trigger Authoring sources.");
        }

        public static void ImportGameplaySourceBatch()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var sourcePath = ResolveProjectPath(SourceRoot + "/moba-gameplay.trigger.json");
            var assetPath = PackageRoot + "/gameplay_moba_rules.Module.asset";
            var asset = AssetDatabase.LoadAssetAtPath<TriggerAuthoringModuleAsset>(assetPath);
            if (asset == null) throw new FileNotFoundException("MOBA gameplay module is missing", assetPath);
            if (!File.Exists(sourcePath)) throw new FileNotFoundException("MOBA gameplay source is missing", sourcePath);
            var import = TriggerAuthoringSourceSync.Import(asset, sourcePath, force: true);
            if (!import.Success) throw new InvalidDataException("gameplay.moba.rules: " + import.Message);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            Debug.Log("[TriggerAuthoringMobaMigration] Imported gameplay Trigger Authoring source.");
        }

        public static void PublishGameplaySourceBatch()
        {
            ImportGameplaySourceBatch();
            PublishRuntimeBatch();
            CheckRuntimeBatch();
        }

        private static string[] RuntimeOutputPaths(string repositoryRoot = null)
        {
            repositoryRoot ??= RepositoryRoot();
            return new[]
            {
                Path.Combine(repositoryRoot, "Unity", "Packages", "com.abilitykit.demo.moba.view.runtime", "Resources", "ability", "ability_trigger_plans.json"),
                Path.Combine(repositoryRoot, "src", "AbilityKit.Demo.Moba.Console", "Configs", "luban", "ability", "ability_trigger_plans.json")
            };
        }

        private static string RepositoryRoot()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
        }

        private static string ModulePath(PackageDefinition definition) =>
            PackageRoot + "/" + definition.ModuleId.Replace('.', '_') + ".Module.asset";

        private static string ProductionSourcePath(PackageDefinition definition) =>
            ResolveProjectPath(SourceRoot + "/moba-" + definition.SourceName + ".trigger.json");

        internal static bool IsProductionModule(TriggerAuthoringModuleAsset module) => module != null &&
            PackageDefinitions.Any(definition => ModulePath(definition) == AssetDatabase.GetAssetPath(module));

        internal static void SaveProductionModuleSource(TriggerAuthoringModuleAsset module)
        {
            if (!IsProductionModule(module)) throw new InvalidOperationException("所选模块不属于 MOBA 生产发布范围。");
            var definition = PackageDefinitions.Single(item => ModulePath(item) == AssetDatabase.GetAssetPath(module));
            var result = TriggerAuthoringSourceSync.Export(module, ProductionSourcePath(definition));
            if (!result.Success) throw new InvalidOperationException(result.Message);
            AssetDatabase.SaveAssetIfDirty(module);
        }

        /// <summary>
        /// 全量编译的只读预检结果。就绪与规则变化分别判断：规则一致不代表整个发布批次一致。
        /// </summary>
        internal sealed class PublicationPreview
        {
            internal string Aggregate;
            internal string[] Paths;
            internal string[] Previous;
            internal int[] ChangedRules;
            internal string Blocker;
            internal bool HasChanges => Previous.Any(text => text != Aggregate);
        }

        internal static PublicationPreview PreviewRuntimePublication(string repositoryRoot, int ruleId)
        {
            var paths = RuntimeOutputPaths(repositoryRoot);
            var previous = paths.Select(File.ReadAllText).ToArray();
            var aggregate = BuildProductionRuntimeAggregate();
            var changed = FindChangedRules(aggregate, previous);
            var blockers = new List<string>();
            foreach (var definition in PackageDefinitions)
            {
                var module = AssetDatabase.LoadAssetAtPath<TriggerAuthoringModuleAsset>(ModulePath(definition));
                if (EditorUtility.IsDirty(module)) blockers.Add($"{module.Module.DisplayName} 有未保存修改。");
                var source = TriggerAuthoringSourceSync.Inspect(module, ProductionSourcePath(definition));
                if (source.State != TriggerAuthoringSyncState.InSync)
                    blockers.Add($"{module.Module.DisplayName} 的生产 Source 未同步（{module.name}）；请先在对应模块核对并同步。");
            }
            var covered = paths.SelectMany(path => ReadDirectoryRuleIds(Path.Combine(Path.GetDirectoryName(path), "rules")))
                .Distinct().Intersect(changed.Append(ruleId)).OrderBy(id => id).ToArray();
            if (covered.Length > 0)
                blockers.Add($"规则 {string.Join(", ", covered)} 存在独立目录覆盖，不能通过此入口验证聚合规则改动。");
            return new PublicationPreview { Aggregate = aggregate, Paths = paths, Previous = previous,
                ChangedRules = changed, Blocker = string.Join("\n", blockers) };
        }

        internal static int[] FindChangedRules(string aggregate, IEnumerable<string> published)
        {
            var candidate = Rows(aggregate);
            var changed = new HashSet<int>();
            foreach (var text in published.Distinct(StringComparer.Ordinal))
            {
                if (text == aggregate) continue;
                var previous = Rows(text);
                foreach (var id in candidate.Keys.Union(previous.Keys))
                {
                    candidate.TryGetValue(id, out var next);
                    previous.TryGetValue(id, out var current);
                    if (!JToken.DeepEquals(next, current)) changed.Add(id);
                }
            }
            return changed.OrderBy(id => id).ToArray();

            static Dictionary<int, JToken> Rows(string text) => JObject.Parse(text)["Triggers"] is JArray rules
                ? rules.ToDictionary(rule => rule.Value<int>("TriggerId"))
                : throw new InvalidDataException("执行计划缺少 Triggers 数组。");
        }

        private static IEnumerable<int> ReadDirectoryRuleIds(string directory)
        {
            if (!Directory.Exists(directory)) yield break;
            foreach (var path in Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories))
            {
                var id = JObject.Parse(File.ReadAllText(path)).Value<int>("id");
                if (id <= 0) throw new InvalidDataException("独立运行时规则缺少有效 ID：" + path);
                yield return id;
            }
        }

        internal static void PublishVerified(PublicationPreview confirmed, PublicationPreview current, Action continuation)
        {
            if (!string.IsNullOrEmpty(current.Blocker)) throw new InvalidOperationException(current.Blocker);
            if (confirmed.Aggregate != current.Aggregate || !confirmed.Paths.SequenceEqual(current.Paths) ||
                !confirmed.Previous.SequenceEqual(current.Previous))
                throw new InvalidOperationException("预检后配置或发布产物已变化，请重新确认发布范围。");
            if (current.HasChanges) WriteRuntimeAggregate(current.Aggregate, current.Paths);
            CheckRuntimeAggregate(current.Aggregate, current.Paths);
            continuation();
        }

        private static string BuildProductionRuntimeAggregate()
        {
            var project = AssetDatabase.LoadAssetAtPath<TriggerAuthoringProjectAsset>(ProjectAssetPath);
            if (project == null)
                throw new FileNotFoundException("MOBA Trigger Authoring project is missing", ProjectAssetPath);
            var productionModules = PackageDefinitions.Select(definition =>
            {
                var path = PackageRoot + "/" + definition.ModuleId.Replace('.', '_') + ".Module.asset";
                var asset = AssetDatabase.LoadAssetAtPath<TriggerAuthoringModuleAsset>(path);
                if (asset == null) throw new FileNotFoundException("MOBA Trigger Authoring module is missing", path);
                if (!project.Modules.Contains(asset))
                    throw new InvalidDataException("Production module is not assigned to the MOBA project: " + path);
                return asset;
            }).ToArray();
            var validation = TriggerAuthoringProjectValidator.Validate(project, productionModules);
            if (!validation.Success) throw new InvalidDataException(validation.BuildMessage());
            var documents = new List<TriggerPlanAggregateCompiler.SourceDocument>();
            foreach (var definition in PackageDefinitions)
            {
                var assetPath = PackageRoot + "/" + definition.ModuleId.Replace('.', '_') + ".Module.asset";
                var asset = AssetDatabase.LoadAssetAtPath<TriggerAuthoringModuleAsset>(assetPath);
                if (asset == null) throw new FileNotFoundException("MOBA Trigger Authoring module is missing", assetPath);
                var context = TriggerAuthoringValidationContext.Create(asset);
                var compile = TriggerAuthoringRuntimeExporter.Build(asset.Module, context);
                if (!compile.Success) throw new InvalidDataException(definition.ModuleId + ": " + compile.BuildMessage());
                documents.Add(new TriggerPlanAggregateCompiler.SourceDocument(
                    definition.ModuleId, TriggerAuthoringRuntimeExporter.Serialize(compile.Database)));
            }
            return TriggerPlanAggregateCompiler.Compile(documents);
        }

        [MenuItem("Tools/AbilityKit/框架/能力/触发器示例/同步 MOBA P0 复杂技能展示")]
        public static void SyncP0ShowcaseBatch()
        {
            var project = AssetDatabase.LoadAssetAtPath<TriggerAuthoringProjectAsset>(ProjectAssetPath);
            if (project == null)
                throw new InvalidOperationException("MOBA Trigger Authoring project is missing: " + ProjectAssetPath);

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var module = ImportP0Showcase(project);
            TriggerAuthoringProjectMembership.Assign(module, project);
            EditorUtility.SetDirty(project);
            AssetDatabase.SaveAssets();

            var validation = TriggerAuthoringProjectValidator.Validate(project);
            if (!validation.Success) throw new InvalidDataException(validation.BuildMessage());
            Debug.Log("[TriggerAuthoringMobaMigration] Synchronized MOBA P0 showcase into the Trigger Authoring workspace.");
        }

        private static TriggerAuthoringModuleAsset ImportP0Showcase(TriggerAuthoringProjectAsset project)
        {
            var sourcePath = ResolveProjectPath(P0ShowcaseSourceAssetPath);
            if (!File.Exists(sourcePath))
                throw new FileNotFoundException("MOBA P0 showcase source is missing.", sourcePath);

            EnsureFolder(OutputRoot + "/Showcases");
            EnsureFolder(PackageRoot);
            var asset = GetOrCreateAsset<TriggerAuthoringModuleAsset>(P0ShowcaseModuleAssetPath);
            TriggerAuthoringProjectMembership.Assign(asset, project);
            asset.Module = new TriggerAuthoringModuleData { ModuleId = "ability.moba.tests.p0_showcase" };
            var import = TriggerAuthoringSourceSync.Import(asset, sourcePath, force: true);
            if (!import.Success) throw new InvalidDataException(import.Message);

            var metadata = new TriggerAuthoringPackageMetadata();
            metadata.SetIdentity("ability", "moba.tests.p0_showcase");
            metadata.SetOwner("moba-demo-tests");
            metadata.SetTags(new[] { "moba", "test", "p0", "showcase" });
            asset.SetPackageMetadata(metadata);
            asset.name = "MOBA P0 复杂技能展示";
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static T GetOrCreateAsset<T>(string assetPath) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            if (asset != null) return asset;
            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, assetPath);
            return asset;
        }

        private static string ResolveProjectPath(string projectRelativePath)
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Directory.GetCurrentDirectory();
            return Path.GetFullPath(Path.Combine(projectRoot, projectRelativePath ?? string.Empty));
        }

        private static void EnsureFolder(string folder)
        {
            var parts = folder.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private readonly struct PackageDefinition
        {
            public PackageDefinition(string sourceName, string moduleId)
            {
                SourceName = sourceName;
                ModuleId = moduleId;
            }

            public string SourceName { get; }
            public string ModuleId { get; }
        }
    }
}
#endif
