using System;
using System.Collections.Generic;
using AbilityKit.Game.Battle.Shared.Assets;
using UnityEngine;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 本局表现资源的预加载范围和未命中策略。默认保持完整清单和严格租约查询。
    /// </summary>
    internal readonly struct BattlePresentationAssetOptions
    {
        private readonly bool _deferCatalogPrefabs;
        private readonly bool _allowOnDemandPrefabs;

        internal BattlePresentationAssetOptions(bool deferCatalogPrefabs, bool allowOnDemandPrefabs)
        {
            _deferCatalogPrefabs = deferCatalogPrefabs;
            _allowOnDemandPrefabs = allowOnDemandPrefabs;
        }

        internal static BattlePresentationAssetOptions FromHost(IGameHost host) =>
            host != null && host.TryGet(out GameFlowDomain flow) && flow != null
                ? flow.PresentationAssets : default;

        internal IBattleAssetDependencyProvider SelectPreloadDependencies(IBattleAssetDependencyProvider provider) =>
            _deferCatalogPrefabs && provider != null ? new WithoutCatalogPrefabs(provider) : provider;

        internal IBattleAssetLookup CreatePresentationLookup(IBattleAssetLookup lease, IAssetProvider provider = null) =>
            _allowOnDemandPrefabs && lease != null
                ? new OnDemandPrefabLookup(lease, provider ?? ResourcesAssetProvider.Shared) : lease;

        private sealed class WithoutCatalogPrefabs : IBattleAssetDependencyProvider
        {
            private readonly IBattleAssetDependencyProvider _source;

            internal WithoutCatalogPrefabs(IBattleAssetDependencyProvider source) => _source = source;

            public IReadOnlyList<BattleAssetEntry> ResolveDependencies(IBattleAssetManifestSource source)
            {
                var dependencies = _source.ResolveDependencies(source);
                if (dependencies == null || dependencies.Count == 0) return dependencies;
                var retained = new List<BattleAssetEntry>();
                foreach (var entry in dependencies)
                {
                    if (entry.Kind == BattleAssetKind.Presentation &&
                        (entry.AssetKey.StartsWith(ResourcesBattleAssetDependencyProvider.ModelPrefabKeyPrefix, StringComparison.Ordinal) ||
                         entry.AssetKey.StartsWith(ResourcesBattleAssetDependencyProvider.VfxPrefabKeyPrefix, StringComparison.Ordinal)))
                        continue;
                    retained.Add(entry);
                }
                return retained;
            }
        }

        private sealed class OnDemandPrefabLookup : IBattleAssetLookup
        {
            private readonly IBattleAssetLookup _lease;
            private readonly IAssetProvider _provider;
            private readonly Dictionary<string, GameObject> _prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);

            internal OnDemandPrefabLookup(IBattleAssetLookup lease, IAssetProvider provider)
            {
                _lease = lease;
                _provider = provider;
            }

            public bool TryGetAsset(string assetPath, out object asset)
            {
                if (_lease.TryGetAsset(assetPath, out asset)) return true;
                if (string.IsNullOrEmpty(assetPath)) return false;
                if (!_prefabs.TryGetValue(assetPath, out var prefab) || prefab == null)
                {
                    prefab = _provider.Load<GameObject>(assetPath);
                    if (prefab != null) _prefabs[assetPath] = prefab;
                }
                asset = prefab;
                return prefab != null;
            }
        }
    }
}
