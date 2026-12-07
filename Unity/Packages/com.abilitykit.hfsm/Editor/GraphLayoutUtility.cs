using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using AbilityKit.HFSM.Graph;

namespace AbilityKit.HFSM.Editor
{
    /// <summary>
    /// 当前状态机画布的节点排布方式。
    /// </summary>
    public enum GraphLayoutMode
    {
        Horizontal,
        Vertical,
        Grid,
        Hierarchy
    }

    /// <summary>
    /// 仅用于编辑器的布局辅助方法；位置仍作为图节点的编辑器元数据保存。
    /// </summary>
    public static class GraphLayoutUtility
    {
        /// <summary>
        /// 为指定层的节点排版，仅记录位置变更，支持撤销。
        /// </summary>
        public static void Apply(GraphAsset graph, IReadOnlyList<NodeBase> nodes,
            IReadOnlyList<TransitionEdge> edges, GraphLayoutMode mode)
        {
            if (graph == null || nodes == null || nodes.Count == 0) return;
            var positions = new Vector2[nodes.Count];
            switch (mode)
            {
                case GraphLayoutMode.Vertical: LayoutRows(nodes, positions, false); break;
                case GraphLayoutMode.Grid: LayoutGrid(nodes, positions); break;
                case GraphLayoutMode.Hierarchy:
                    var parent = graph.GetNodeById<StateMachineNode>(nodes[0].ParentStateMachineId);
                    LayoutHierarchy(nodes, edges, positions, parent?.DefaultStateId);
                    break;
                default: LayoutRows(nodes, positions, true); break;
            }

            if (!nodes.Where((node, index) => !node.Position.Equals(positions[index])).Any()) return;
            Undo.RecordObject(graph, "自动排版 HFSM 状态机");
            for (int index = 0; index < nodes.Count; index++) nodes[index].Position = positions[index];
            EditorUtility.SetDirty(graph);
        }

        private static void LayoutRows(IReadOnlyList<NodeBase> nodes, Vector2[] positions, bool horizontal)
        {
            const float gap = 50f;
            const float margin = 80f;
            float cursor = margin;
            for (int index = 0; index < nodes.Count; index++)
            {
                positions[index] = horizontal ? new Vector2(cursor, margin) : new Vector2(margin, cursor);
                cursor += (horizontal ? nodes[index].Size.x : nodes[index].Size.y) + gap;
            }
        }

        private static void LayoutGrid(IReadOnlyList<NodeBase> nodes, Vector2[] positions)
        {
            const float gap = 40f;
            const float margin = 80f;
            int columns = Mathf.CeilToInt(Mathf.Sqrt(nodes.Count));
            float maxWidth = nodes.Max(node => node.Size.x);
            float maxHeight = nodes.Max(node => node.Size.y);
            for (int index = 0; index < nodes.Count; index++)
                positions[index] = new Vector2(margin + index % columns * (maxWidth + gap),
                    margin + index / columns * (maxHeight + gap));
        }

        private static void LayoutHierarchy(IReadOnlyList<NodeBase> nodes, IReadOnlyList<TransitionEdge> edges,
            Vector2[] positions, string defaultStateId)
        {
            var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
            var outgoing = new SortedSet<int>[nodes.Count];
            var incoming = new int[nodes.Count];
            int markedDefault = -1;
            for (int index = 0; index < nodes.Count; index++)
            {
                indexById.TryAdd(nodes[index].Id, index);
                outgoing[index] = new SortedSet<int>();
                if (markedDefault < 0 && nodes[index].isDefault) markedDefault = index;
            }

            if (edges != null)
            {
                foreach (var edge in edges)
                {
                    if (!indexById.TryGetValue(edge.SourceNodeId ?? string.Empty, out int source) ||
                        !indexById.TryGetValue(edge.TargetNodeId ?? string.Empty, out int target) || source == target)
                        continue;
                    if (outgoing[source].Add(target)) incoming[target]++;
                }
            }

            /*
             * 从默认状态沿转换分列，回边和自环不推迟已发现的节点。
             * 从入口不可达的分支分带放置，无边节点统一放在最后一带。
             */
            const float gapX = 180f;
            const float gapY = 75f;
            const float margin = 80f;
            float nextRow = margin;
            var visited = new bool[nodes.Count];
            int entry = indexById.TryGetValue(defaultStateId ?? string.Empty, out int explicitDefault)
                ? explicitDefault : markedDefault;
            if (entry >= 0) PlaceReachable(entry);

            for (int index = 0; index < nodes.Count; index++)
                if (!visited[index] && incoming[index] == 0 && outgoing[index].Count > 0) PlaceReachable(index);

            for (int index = 0; index < nodes.Count; index++)
                if (!visited[index] && (incoming[index] > 0 || outgoing[index].Count > 0)) PlaceReachable(index);

            var isolated = Enumerable.Range(0, nodes.Count).Where(index => !visited[index]).ToList();
            int isolatedColumns = Mathf.CeilToInt(Mathf.Sqrt(isolated.Count));
            if (isolatedColumns > 0)
                PlaceColumns(isolated.Select((index, ordinal) => (index, ordinal))
                    .GroupBy(item => item.ordinal % isolatedColumns)
                    .Select(column => column.Select(item => item.index).ToList()).ToList());

            void PlaceReachable(int seed)
            {
                var columns = new List<List<int>>();
                var current = new List<int> { seed };
                visited[seed] = true;
                while (current.Count > 0)
                {
                    columns.Add(current);
                    var next = new List<int>();
                    foreach (int source in current)
                    foreach (int target in outgoing[source])
                    {
                        if (visited[target]) continue;
                        visited[target] = true;
                        next.Add(target);
                    }
                    current = next;
                }
                PlaceColumns(columns);
            }

            void PlaceColumns(List<List<int>> columns)
            {
                var heights = columns.Select(column => column.Sum(index => nodes[index].Size.y)
                    + (column.Count - 1) * gapY).ToArray();
                float bandHeight = heights.Max();
                float columnLeft = margin;
                for (int column = 0; column < columns.Count; column++)
                {
                    float width = columns[column].Max(index => nodes[index].Size.x);
                    float rowTop = nextRow + (bandHeight - heights[column]) * 0.5f;
                    foreach (int index in columns[column])
                    {
                        positions[index] = new Vector2(columnLeft + (width - nodes[index].Size.x) * 0.5f, rowTop);
                        rowTop += nodes[index].Size.y + gapY;
                    }
                    columnLeft += width + gapX;
                }
                nextRow += bandHeight + gapY * 2;
            }
        }
    }
}
