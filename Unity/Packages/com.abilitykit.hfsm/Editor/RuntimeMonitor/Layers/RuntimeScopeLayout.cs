using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.HFSM.Visualization;
using UnityEngine;

namespace AbilityKit.HFSM.Editor.RuntimeMonitor
{
    /// <summary>
    /// 当前子机的只读图投影；路径归属以快照的 parentPath 为准，不改写快照坐标。
    /// </summary>
    internal sealed class RuntimeScopeLayout
    {
        internal const float NodeWidth = 182f;
        internal const float NodeHeight = 64f;
        internal const float StepX = 278f;
        internal const float StepY = 108f;

        internal enum Endpoint { State, Any, Exit }

        /// <summary>
        /// 合并绘制后的连线标识，不依赖快照中转移的索引或顺序。
        /// </summary>
        internal readonly struct EdgeKey : IEquatable<EdgeKey>
        {
            internal EdgeKey(Endpoint sourceKind, string source, Endpoint targetKind, string target, string id = null)
            {
                SourceKind = sourceKind;
                Source = source ?? string.Empty;
                TargetKind = targetKind;
                Target = target ?? string.Empty;
                Id = id ?? string.Empty;
            }

            internal readonly Endpoint SourceKind, TargetKind;
            internal readonly string Source, Target, Id;
            internal EdgeKey WithoutId => new(SourceKind, Source, TargetKind, Target);

            public bool Equals(EdgeKey other) => SourceKind == other.SourceKind && TargetKind == other.TargetKind &&
                Source == other.Source && Target == other.Target && Id == other.Id;
            public override bool Equals(object obj) => obj is EdgeKey other && Equals(other);
            public override int GetHashCode() => (SourceKind, Source, TargetKind, Target, Id).GetHashCode();
        }

        internal readonly struct Edge
        {
            internal Edge(int index, string source, string target, Endpoint sourceKind, Endpoint targetKind, string id)
            {
                Index = index;
                Source = source;
                Target = target;
                SourceKind = sourceKind;
                TargetKind = targetKind;
                Id = id;
            }

            internal readonly int Index;
            internal readonly string Source, Target, Id;
            internal readonly Endpoint SourceKind, TargetKind;
            internal EdgeKey Key => new(SourceKind, Source, TargetKind, Target, Id);
        }

        internal readonly List<string> Paths = new();
        internal readonly Dictionary<string, Rect> Nodes = new(StringComparer.Ordinal);
        internal readonly List<Edge> Edges = new();
        internal readonly Dictionary<EdgeKey, float> Lanes = new();
        internal Rect? Any;
        internal Rect? Exit;

        internal static string ResolveChildScope(bool hasDefinition, string ownerPath, IReadOnlyList<StateNodeInfo> directChildren)
        {
            if (hasDefinition && directChildren.Count == 1)
            {
                var only = directChildren[0];
                if (only.isStateMachine && !only.path.StartsWith(ownerPath + "/", StringComparison.Ordinal)) return only.path;
            }
            return ownerPath;
        }

        internal static bool IsSameTopology(IReadOnlyList<StateNodeInfo> previousStates, IReadOnlyList<TransitionInfo> previousEdges,
            FsmSnapshot snapshot)
        {
            if (snapshot == null || previousStates.Count != snapshot.states.Count || previousEdges.Count != snapshot.transitions.Count)
                return false;
            for (int index = 0; index < previousStates.Count; index++)
            {
                var before = previousStates[index];
                var after = snapshot.states[index];
                if (before.path != after.path || before.parentPath != after.parentPath || before.isStateMachine != after.isStateMachine) return false;
            }
            for (int index = 0; index < previousEdges.Count; index++)
            {
                var before = previousEdges[index];
                var after = snapshot.transitions[index];
                if (before.fromPath != after.fromPath || before.toPath != after.toPath || before.isFromAny != after.isFromAny ||
                    before.machineId != after.machineId || before.transitionId != after.transitionId) return false;
            }
            return true;
        }

        internal static RuntimeScopeLayout Build(FsmSnapshot snapshot, string scope, GraphLayoutMode mode)
        {
            var layout = new RuntimeScopeLayout();
            if (snapshot == null) return layout;

            layout.Paths.AddRange(snapshot.states.Where(state => !string.IsNullOrEmpty(state.path) && (state.parentPath ?? "") == scope)
                .Select(state => state.path).Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal));
            var local = new HashSet<string>(layout.Paths, StringComparer.Ordinal);
            for (int index = 0; index < snapshot.transitions.Count; index++)
            {
                var edge = snapshot.transitions[index];
                if (!string.IsNullOrEmpty(edge.machineId) && edge.machineId != scope) continue;
                bool fromLocal = local.Contains(edge.fromPath);
                bool toLocal = local.Contains(edge.toPath);
                if (edge.isFromAny && toLocal)
                    layout.Edges.Add(new Edge(index, null, edge.toPath, Endpoint.Any, Endpoint.State, edge.transitionId));
                else if (!edge.isFromAny && fromLocal && toLocal)
                    layout.Edges.Add(new Edge(index, edge.fromPath, edge.toPath, Endpoint.State, Endpoint.State, edge.transitionId));
                else if (string.IsNullOrEmpty(edge.toPath) && !edge.isFromAny && fromLocal)
                    layout.Edges.Add(new Edge(index, edge.fromPath, null, Endpoint.State, Endpoint.Exit, edge.transitionId));
                else if (edge.isFromAny && !string.IsNullOrEmpty(edge.machineId) && edge.machineId == scope && string.IsNullOrEmpty(edge.toPath))
                    layout.Edges.Add(new Edge(index, null, null, Endpoint.Any, Endpoint.Exit, edge.transitionId));
            }

            foreach (var group in layout.Edges.Select(edge => edge.Key).Distinct().GroupBy(key => key.WithoutId))
            {
                var keys = group.OrderBy(key => key.Id, StringComparer.Ordinal).ToArray();
                for (int index = 0; index < keys.Length; index++) layout.Lanes[keys[index]] = index - (keys.Length - 1) * 0.5f;
            }

            if (mode == GraphLayoutMode.Hierarchy) layout.PlaceByTransitions();
            else layout.PlaceUniform(mode);

            if (layout.Nodes.Count > 0)
            {
                var bounds = layout.GetBounds(null);
                if (layout.Edges.Any(edge => edge.SourceKind == Endpoint.Any))
                    layout.Any = new Rect(bounds.xMin - StepX, bounds.yMin + 14f, 124f, 36f);
                if (layout.Edges.Any(edge => edge.TargetKind == Endpoint.Exit))
                    layout.Exit = new Rect(bounds.xMax + StepX - NodeWidth, bounds.yMin + 14f, 124f, 36f);
            }
            return layout;
        }

        internal IEnumerable<Edge> VisibleEdges(string focusedPath, IReadOnlyDictionary<string, StateNodeInfo> states, bool showAll)
        {
            bool hasFocus = !string.IsNullOrEmpty(focusedPath) && Nodes.ContainsKey(focusedPath);
            bool hasActive = !showAll && !hasFocus && Paths.Any(IsActive);
            foreach (var edge in Edges)
            {
                if (showAll || (hasFocus
                    ? edge.Source == focusedPath || edge.Target == focusedPath
                    : hasActive && (edge.SourceKind == Endpoint.Any || IsActive(edge.Source))))
                    yield return edge;
            }

            bool IsActive(string path) => path != null && states.TryGetValue(path, out var state) && state.isActive;
        }

        private void PlaceByTransitions()
        {
            var outgoing = Paths.ToDictionary(path => path, _ => new SortedSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
            var incoming = Paths.ToDictionary(path => path, _ => 0, StringComparer.Ordinal);
            foreach (var edge in Edges)
            {
                if (edge.SourceKind != Endpoint.State || edge.TargetKind != Endpoint.State || edge.Source == edge.Target) continue;
                if (outgoing[edge.Source].Add(edge.Target)) incoming[edge.Target]++;
            }

            var nextBand = 0;
            foreach (var seed in Paths.Where(path => incoming[path] == 0 && outgoing[path].Count > 0)) PlaceBand(seed);
            foreach (var seed in Paths.Where(path => outgoing[path].Count > 0 || incoming[path] > 0)) PlaceBand(seed);
            var isolated = Paths.Where(path => !Nodes.ContainsKey(path)).ToList();
            int columns = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(isolated.Count)));
            for (int index = 0; index < isolated.Count; index++)
                Place(isolated[index], index % columns, nextBand + index / columns);

            void PlaceBand(string seed)
            {
                if (Nodes.ContainsKey(seed)) return;
                var visited = new HashSet<string>(StringComparer.Ordinal) { seed };
                var frontier = new List<string> { seed };
                int column = 0;
                int bandRows = 1;
                while (frontier.Count > 0)
                {
                    bandRows = Math.Max(bandRows, frontier.Count);
                    var next = new List<string>();
                    for (int row = 0; row < frontier.Count; row++)
                    {
                        string current = frontier[row];
                        Place(current, column, nextBand + row);
                        foreach (var target in outgoing[current])
                            if (!Nodes.ContainsKey(target) && visited.Add(target)) next.Add(target);
                    }
                    frontier = next;
                    column++;
                }
                nextBand += bandRows;
            }
        }

        private void PlaceUniform(GraphLayoutMode mode)
        {
            int columns = mode == GraphLayoutMode.Horizontal ? Paths.Count : mode == GraphLayoutMode.Vertical ? 1 :
                Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(Paths.Count)));
            for (int index = 0; index < Paths.Count; index++) Place(Paths[index], index % columns, index / columns);
        }

        private void Place(string path, int column, int row) => Nodes[path] = new Rect(column * StepX, row * StepY, NodeWidth, NodeHeight);

        internal Rect NodeRect(string path, IReadOnlyDictionary<string, Vector2> pins)
        {
            var rect = Nodes[path];
            if (pins != null && pins.TryGetValue(path, out var position)) rect.position = position;
            return rect;
        }

        internal Rect GetBounds(IReadOnlyDictionary<string, Vector2> pins, IEnumerable<Vector2> bends = null)
        {
            if (Paths.Count == 0) return new Rect(Vector2.zero, Vector2.one);
            var rect = NodeRect(Paths[0], pins);
            foreach (var path in Paths) rect = Union(rect, NodeRect(path, pins));
            if (Any.HasValue) rect = Union(rect, Any.Value);
            if (Exit.HasValue) rect = Union(rect, Exit.Value);
            if (bends != null)
                foreach (var bend in bends) rect = Union(rect, new Rect(bend, Vector2.zero));
            return rect;
        }

        private static Rect Union(Rect first, Rect second) => Rect.MinMaxRect(Mathf.Min(first.xMin, second.xMin),
            Mathf.Min(first.yMin, second.yMin), Mathf.Max(first.xMax, second.xMax), Mathf.Max(first.yMax, second.yMax));
    }

    /// <summary>
    /// 单层画布镜头、手动节点位置和转移折点。缩放以鼠标指向为锚点。
    /// </summary>
    internal sealed class RuntimeScopeView
    {
        internal readonly Dictionary<string, Vector2> Pins = new(StringComparer.Ordinal);
        internal readonly Dictionary<RuntimeScopeLayout.EdgeKey, Vector2> Bends = new();
        internal readonly Dictionary<string, Vector2> BasePins = new(StringComparer.Ordinal);
        internal readonly Dictionary<RuntimeScopeLayout.EdgeKey, Vector2> BaseBends = new();
        internal bool HasPublishedLayout => BasePins.Count > 0 || BaseBends.Count > 0;
        internal bool HasCustomLayout => Pins.Count != 0 || Bends.Count != 0;
        internal bool LayoutLoaded;
        internal bool LayoutDirty;
        internal bool LayoutSaveFailed;
        internal string FocusedPath;
        internal Vector2 Offset = new(44f, 48f);
        internal float Zoom = 1f;
        internal bool NeedsFit = true;

        internal Rect NodeRect(RuntimeScopeLayout layout, string path) => layout.NodeRect(path, Pins.ContainsKey(path) ? Pins : BasePins);
        internal bool TryGetBend(RuntimeScopeLayout.EdgeKey key, out Vector2 bend) =>
            Bends.TryGetValue(key, out bend) || (!string.IsNullOrEmpty(key.Id) && Bends.TryGetValue(key.WithoutId, out bend)) ||
            BaseBends.TryGetValue(key, out bend);

        internal Rect Bounds(RuntimeScopeLayout layout)
        {
            if (!HasPublishedLayout) return layout.GetBounds(Pins, Bends.Values);
            var positions = new Dictionary<string, Vector2>(BasePins, StringComparer.Ordinal);
            foreach (var pair in Pins) positions[pair.Key] = pair.Value;
            return layout.GetBounds(positions, BaseBends.Where(pair => !Bends.ContainsKey(pair.Key)).Select(pair => pair.Value).Concat(Bends.Values));
        }

        internal Vector2 ToScreen(Vector2 point) => point * Zoom + Offset;
        internal Vector2 ToCanvas(Vector2 point) => (point - Offset) / Zoom;
        internal Rect ToScreen(Rect rect) => new(ToScreen(rect.position), rect.size * Zoom);

        internal void ZoomAt(Vector2 anchor, float scale)
        {
            var canvasPoint = ToCanvas(anchor);
            Zoom = Mathf.Clamp(Zoom * scale, Mathf.Min(Zoom, 0.18f), 2f);
            Offset = anchor - canvasPoint * Zoom;
        }

        internal void Fit(Rect bounds, Vector2 size)
        {
            Zoom = Mathf.Clamp(Mathf.Min((size.x - 56f) / bounds.width, (size.y - 56f) / bounds.height), 0.015f, 1f);
            Offset = size * 0.5f - bounds.center * Zoom;
            NeedsFit = false;
        }

        internal Rect VisibleBounds(Vector2 size) => new(ToCanvas(Vector2.zero), size / Zoom);

        internal void CenterOn(Vector2 canvasPoint, Vector2 size) => Offset = size * 0.5f - canvasPoint * Zoom;
    }
}
