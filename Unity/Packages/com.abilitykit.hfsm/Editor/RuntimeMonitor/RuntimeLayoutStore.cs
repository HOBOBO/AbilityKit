using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.HFSM.Visualization;
using UnityEngine;

namespace AbilityKit.HFSM.Editor.RuntimeMonitor
{
    /// <summary>
    /// 以定义版本和层级隔离监视器的本地布局，只读写画布覆盖数据。
    /// </summary>
    internal sealed class RuntimeLayoutStore
    {
        private const int Version = 1;
        internal const string ProjectDirectory = "UserSettings/AbilityKit/HfsmRuntimeLayouts";
        private readonly string _directory;

        internal RuntimeLayoutStore(string directory) => _directory = directory;

        internal static string GraphKey(FsmSnapshot snapshot)
        {
            if (snapshot == null || snapshot.states.Count == 0) return null;
            if (snapshot.definitionHash != 0) return $"definition-{snapshot.definitionHash:X16}";

            var signature = new StringBuilder();
            signature.Append(Token(snapshot.typeName));
            foreach (var state in snapshot.states.Select(state => Token(state.path) + Token(state.parentPath) +
                         (state.isStateMachine ? "M" : "S")).Distinct().OrderBy(value => value, StringComparer.Ordinal))
                signature.Append('N').Append(Token(state));
            foreach (var edge in snapshot.transitions.Select(edge => Token(edge.fromPath) + Token(edge.toPath) +
                         (edge.isFromAny ? "A" : "T")).Distinct().OrderBy(value => value, StringComparer.Ordinal))
                signature.Append('E').Append(Token(edge));
            return "topology-" + Hash(signature.ToString());
        }

        internal string LayoutPath(string graphKey, string scope) => Path.Combine(_directory, graphKey, Hash(scope) + ".json");

        internal void Load(string graphKey, string scope, RuntimeScopeLayout layout, RuntimeScopeView view)
        {
            if (graphKey == null) return;
            var path = LayoutPath(graphKey, scope);
            if (!File.Exists(path)) return;
            try
            {
                var data = JsonUtility.FromJson<LayoutData>(File.ReadAllText(path));
                if (data == null || data.version != Version || data.graphKey != graphKey || (data.scope ?? string.Empty) != scope) return;
                if (data.nodes != null)
                    foreach (var node in data.nodes)
                        if (!string.IsNullOrEmpty(node?.path) && layout.Nodes.ContainsKey(node.path) && IsValid(node.position))
                            view.Pins[node.path] = node.position;
                if (data.routes != null)
                {
                    var keys = layout.Edges.Select(edge => edge.Key).ToHashSet();
                    foreach (var route in data.routes)
                        if (route != null && IsValid(route.bend))
                        {
                            if (keys.Contains(route.Key)) view.Bends[route.Key] = route.bend;
                            else if (string.IsNullOrEmpty(route.transitionId))
                                foreach (var key in keys.Where(key => key.WithoutId.Equals(route.Key)))
                                    if (!view.Bends.ContainsKey(key)) view.Bends[key] = route.bend;
                        }
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                Debug.LogWarning($"HFSM 本地布局读取失败，使用自动布局：{path}\n{error.Message}");
            }
        }

        internal bool SaveDraft(string graphKey, string scope, RuntimeScopeView view)
        {
            if (!view.LayoutDirty) return true;
            view.LayoutSaveFailed = !WriteLayout(graphKey, scope, view);
            if (!view.LayoutSaveFailed) view.LayoutDirty = false;
            return !view.LayoutSaveFailed;
        }

        private bool WriteLayout(string graphKey, string scope, RuntimeScopeView view)
        {
            if (graphKey == null) return false;
            var path = LayoutPath(graphKey, scope);
            try
            {
                if (!view.HasCustomLayout)
                {
                    if (File.Exists(path)) File.Delete(path);
                    return true;
                }

                var data = new LayoutData
                {
                    version = Version, graphKey = graphKey, scope = scope,
                    nodes = view.Pins.Select(pair => new NodeData { path = pair.Key, position = pair.Value }).ToArray(),
                    routes = view.Bends.Select(pair => new RouteData
                    {
                        sourceKind = pair.Key.SourceKind, source = pair.Key.Source, targetKind = pair.Key.TargetKind, transitionId = pair.Key.Id,
                        target = pair.Key.Target, bend = pair.Value
                    }).ToArray()
                };
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var temporary = path + ".tmp";
                try
                {
                    File.WriteAllText(temporary, JsonUtility.ToJson(data, true));
                    if (File.Exists(path)) File.Replace(temporary, path, null);
                    else File.Move(temporary, path);
                }
                finally { File.Delete(temporary); }
                return true;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                Debug.LogWarning($"HFSM 本地布局保存失败：{path}\n{error.Message}");
                return false;
            }
        }

        private static bool IsValid(Vector2 position) => Mathf.Abs(position.x) <= 1000000f && Mathf.Abs(position.y) <= 1000000f;
        private static string Token(string value) => $"{value?.Length ?? 0}:{value}";

        private static string Hash(string value)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }

        [Serializable]
        private sealed class LayoutData
        {
            public int version;
            public string graphKey, scope;
            public NodeData[] nodes;
            public RouteData[] routes;
        }

        [Serializable]
        private sealed class NodeData
        {
            public string path;
            public Vector2 position;
        }

        [Serializable]
        private sealed class RouteData
        {
            public RuntimeScopeLayout.Endpoint sourceKind, targetKind;
            public string source, target, transitionId;
            public Vector2 bend;
            internal RuntimeScopeLayout.EdgeKey Key => new(sourceKind, source, targetKind, target, transitionId);
        }
    }
}
