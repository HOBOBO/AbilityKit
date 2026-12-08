using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.HFSM.Editor.RuntimeMonitor
{
    /// <summary>
    /// 随项目管理的 HFSM 画布布局。按已校验定义版本读取，不参与战斗发布和执行。
    /// </summary>
    public sealed class HfsmGraphLayoutAsset : ScriptableObject
    {
        [SerializeField] private string _definitionId;
        [SerializeField] private long _definitionHash;
        [SerializeField] private List<Layer> _layers = new();

        internal static HfsmGraphLayoutAsset Find(long definitionHash)
        {
            if (definitionHash == 0) return null;
            HfsmGraphLayoutAsset match = null;
            foreach (var guid in AssetDatabase.FindAssets("t:HfsmGraphLayoutAsset"))
            {
                var asset = AssetDatabase.LoadAssetAtPath<HfsmGraphLayoutAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (asset == null || asset._definitionHash != definitionHash) continue;
                if (match != null)
                {
                    Debug.LogWarning($"HFSM 定义 {definitionHash:X16} 有多份正式布局，忽略这些资源。" );
                    return null;
                }
                match = asset;
            }
            return match;
        }

        internal void Read(string scope, RuntimeScopeLayout layout, RuntimeScopeView view)
        {
            var layer = _layers.Find(candidate => candidate.machineId == scope);
            if (layer == null) return;
            foreach (var node in layer.nodes)
                if (layout.Nodes.ContainsKey(node.id)) view.BasePins[node.id] = node.position;
            var edges = layer.routes.ToDictionary(route => route.id, route => route.position, StringComparer.Ordinal);
            foreach (var edge in layout.Edges)
                if (!string.IsNullOrEmpty(edge.Id) && edges.TryGetValue(edge.Id, out var position)) view.BaseBends[edge.Key] = position;
        }

        internal void Write(string definitionId, long definitionHash, string scope, RuntimeScopeLayout layout, RuntimeScopeView view)
        {
            if (_definitionId != definitionId) _layers.Clear();
            _definitionId = definitionId;
            _definitionHash = definitionHash;
            _layers.RemoveAll(layer => layer.machineId == scope);
            var nodes = new List<Point>();
            foreach (var path in layout.Paths)
                if (view.Pins.ContainsKey(path) || view.BasePins.ContainsKey(path)) nodes.Add(new Point { id = path, position = view.NodeRect(layout, path).position });
            var routes = new List<Point>();
            foreach (var edge in layout.Edges.OrderBy(edge => edge.Id, StringComparer.Ordinal))
                if (!string.IsNullOrEmpty(edge.Id) && view.TryGetBend(edge.Key, out var bend)) routes.Add(new Point { id = edge.Id, position = bend });
            _layers.Add(new Layer { machineId = scope, nodes = nodes, routes = routes });
            _layers.Sort((left, right) => StringComparer.Ordinal.Compare(left.machineId, right.machineId));
        }

        [Serializable]
        private sealed class Layer
        {
            public string machineId;
            public List<Point> nodes;
            public List<Point> routes;
        }

        [Serializable]
        private struct Point
        {
            public string id;
            public Vector2 position;
        }
    }
}
