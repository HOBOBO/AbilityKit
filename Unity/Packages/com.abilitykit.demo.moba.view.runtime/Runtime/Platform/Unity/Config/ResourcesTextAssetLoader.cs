using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using AbilityKit.Ability.Config;
using AbilityKit.Game.Battle.Shared.Assets;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services.Attributes;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace AbilityKit.Demo.Moba.View.Config
{
    /// <summary>
    /// Unity Resources 实现的 TextAsset 加载器。
    /// 这是 View 层实现，负责处理 Unity 平台的资源加载。
    /// </summary>
    [WorldService(typeof(ITextAssetLoader), WorldLifetime.Singleton)]
    [WorldService(typeof(ITextAssetDirectoryLoader), WorldLifetime.Singleton)]
    public sealed class ResourcesTextAssetLoader : ITextAssetLoader, ITextAssetDirectoryLoader
    {
        private readonly Dictionary<string, TextAsset> _enumeratedAssets = new Dictionary<string, TextAsset>(StringComparer.Ordinal);
        private readonly IAssetProvider _assets;

        public ResourcesTextAssetLoader(IAssetProvider assets = null)
        {
            _assets = assets ?? ResourcesAssetProvider.Shared;
        }

        public bool TryLoadText(string path, out string text)
        {
            text = null;
            var normalizedPath = NormalizeResourcePath(path);
            if (string.IsNullOrEmpty(normalizedPath)) return false;

            if (!_enumeratedAssets.TryGetValue(normalizedPath, out var asset) || asset == null)
            {
                asset = _assets.Load<TextAsset>(normalizedPath);
            }
            if (asset == null) return false;

            text = asset.text;
            return !string.IsNullOrEmpty(text);
        }

        public bool TryLoadBytes(string path, out byte[] bytes)
        {
            bytes = null;
            var normalizedPath = NormalizeResourcePath(path);
            if (string.IsNullOrEmpty(normalizedPath)) return false;

            if (!_enumeratedAssets.TryGetValue(normalizedPath, out var asset) || asset == null)
            {
                asset = _assets.Load<TextAsset>(normalizedPath);
            }
            if (asset == null) return false;

            bytes = asset.bytes;
            return bytes != null && bytes.Length > 0;
        }

        public IEnumerable<string> GetTextAssetPaths(string directory, string pattern)
        {
            var normalizedDirectory = NormalizeResourcePath(directory);
            if (string.IsNullOrEmpty(normalizedDirectory)) return Array.Empty<string>();

            var paths = new List<string>();

#if UNITY_EDITOR
            paths.AddRange(GetEditorResourcePaths(normalizedDirectory, pattern));
#endif

            var assets = _assets.LoadAll<TextAsset>(normalizedDirectory);
            if (assets != null && assets.Length > 0)
            {
                for (int i = 0; i < assets.Length; i++)
                {
                    var asset = assets[i];
                    if (asset == null || !MatchesPattern(asset.name, pattern)) continue;

                    var path = normalizedDirectory + "/" + asset.name;
#if UNITY_EDITOR
                    /*
                     * LoadAll 包含子目录资源，不能再以文件名构造第二个扁平别名。
                     * 使用同一资产的完整 Resources 路径，与编辑器目录枚举保持唯一身份。
                     */
                    var assetPath = AssetDatabase.GetAssetPath(asset).Replace('\\', '/');
                    var resourcesIndex = assetPath.LastIndexOf("/Resources/", StringComparison.OrdinalIgnoreCase);
                    if (resourcesIndex >= 0)
                        path = NormalizeResourcePath(assetPath.Substring(resourcesIndex + "/Resources/".Length));
#endif
                    _enumeratedAssets[path] = asset;
                    paths.Add(path);
                }
            }

            return paths.Distinct(StringComparer.Ordinal).ToArray();
        }

        private static string NormalizeResourcePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            var normalized = path.Replace('\\', '/').Trim('/');
            if (normalized.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized.Substring(0, normalized.Length - 5);
            }
            else if (normalized.EndsWith(".bytes", StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized.Substring(0, normalized.Length - 6);
            }
            return normalized;
        }

        private static bool MatchesPattern(string assetName, string pattern)
        {
            if (string.IsNullOrEmpty(assetName)) return false;
            if (string.IsNullOrEmpty(pattern) || pattern == "*.json" || pattern == "**/*.json") return true;

            var normalizedPattern = pattern.Replace('\\', '/');
            var fileName = Path.GetFileNameWithoutExtension(normalizedPattern);
            return string.IsNullOrEmpty(fileName) || fileName == "*" || string.Equals(assetName, fileName, StringComparison.OrdinalIgnoreCase);
        }

#if UNITY_EDITOR
        private static readonly Dictionary<(string Directory, string Pattern), IReadOnlyList<string>> EditorResourcePaths =
            new Dictionary<(string Directory, string Pattern), IReadOnlyList<string>>();

        /* 仅在编辑器主线程复用有序路径；导入期间不复用也不缓存中间结果。 */
        internal static IReadOnlyList<string> GetEditorResourcePaths(string normalizedDirectory, string pattern)
        {
            if (EditorApplication.isUpdating)
            {
                return EnumerateEditorResourcePaths(normalizedDirectory, pattern);
            }

            var key = (normalizedDirectory, pattern);
            if (EditorResourcePaths.TryGetValue(key, out var paths)) return paths;

            paths = EnumerateEditorResourcePaths(normalizedDirectory, pattern);
            EditorResourcePaths.Add(key, paths);
            return paths;
        }

        internal static void InvalidateEditorResourcePaths() => EditorResourcePaths.Clear();

        internal static IReadOnlyList<string> EnumerateEditorResourcePaths(string normalizedDirectory, string pattern)
        {
            var result = new List<string>();
            var searchPattern = string.IsNullOrEmpty(pattern) ? "*.json" : pattern.Replace("**/", string.Empty).Replace("**", "*");

            AddEditorResourcePaths(result, Application.dataPath, "Assets", normalizedDirectory, searchPattern);

            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (!string.IsNullOrEmpty(projectRoot))
            {
                var packagesRoot = Path.Combine(projectRoot, "Packages");
                AddEditorResourcePaths(result, packagesRoot, "Packages", normalizedDirectory, searchPattern);
            }

            return Array.AsReadOnly(result.Distinct(StringComparer.Ordinal).ToArray());
        }

        private static void AddEditorResourcePaths(List<string> result, string searchRoot, string assetRoot, string normalizedDirectory, string searchPattern)
        {
            if (result == null || string.IsNullOrEmpty(searchRoot) || !Directory.Exists(searchRoot)) return;

            var resourcesRoots = Directory.GetDirectories(searchRoot, "Resources", SearchOption.AllDirectories);
            foreach (var root in resourcesRoots)
            {
                var fullDirectory = Path.Combine(root, normalizedDirectory.Replace('/', Path.DirectorySeparatorChar));
                if (!Directory.Exists(fullDirectory)) continue;

                foreach (var file in Directory.GetFiles(fullDirectory, searchPattern, SearchOption.AllDirectories))
                {
                    var assetPath = file.Replace('\\', '/');
                    var resourcesIndex = assetPath.IndexOf("/Resources/", StringComparison.OrdinalIgnoreCase);
                    if (resourcesIndex < 0) continue;

                    var relative = assetPath.Substring(resourcesIndex + "/Resources/".Length);
                    if (relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    {
                        relative = relative.Substring(0, relative.Length - 5);
                    }

                    var unityAssetPath = assetRoot + "/" + assetPath.Substring(searchRoot.Replace('\\', '/').Length + 1);
                    if (AssetDatabase.LoadAssetAtPath<TextAsset>(unityAssetPath) != null)
                    {
                        result.Add(relative);
                    }
                }
            }
        }
#endif
    }

#if UNITY_EDITOR
    /* 使用导入完成回调同时处理导入、删除和移动；下一次查询才重建路径列表。 */
    internal sealed class EditorResourcePathIndexPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(
            string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            ResourcesTextAssetLoader.InvalidateEditorResourcePaths();
        }
    }
#endif
}
