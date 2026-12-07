using System;
using System.Collections.Generic;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using AbilityKit.HFSM.Graph;

namespace AbilityKit.HFSM.Editor
{
    /// <summary>
    /// 展示从图根节点可达的状态机层级，并提供只读跳转入口。
    /// </summary>
    internal sealed class GraphHierarchyOverview : VisualElement
    {
        private readonly EditorContext _context;
        private readonly Action<StateMachineNode> _open;
        private readonly ToolbarSearchField _search = new();
        private readonly Label _summary = new();
        private readonly ScrollView _tree = new(ScrollViewMode.Vertical);
        private IReadOnlyList<Entry> _entries = Array.Empty<Entry>();

        internal GraphHierarchyOverview(EditorContext context, Action<StateMachineNode> open)
        {
            _context = context;
            _open = open;
            AddToClassList("hfsm-hierarchy");

            var title = new Label("状态机层级总览");
            title.AddToClassList("hfsm-hierarchy-title");
            Add(title);
            _summary.AddToClassList("hfsm-hierarchy-summary");
            Add(_summary);
            _search.tooltip = "按状态机名称或完整路径搜索";
            _search.style.maxWidth = 360;
            _search.RegisterValueChangedCallback(_ => RenderEntries());
            Add(_search);
            _tree.style.flexGrow = 1;
            Add(_tree);
        }

        internal void Refresh()
        {
            _entries = BuildEntries(_context.GraphAsset);
            _summary.text = $"{_entries.Count} 个状态机 · 当前：{_context.GetPathString()} · 点击任一层打开编辑";
            RenderEntries();
        }

        private void RenderEntries()
        {
            _tree.Clear();
            string query = _search.value?.Trim() ?? string.Empty;
            foreach (var entry in _entries)
            {
                if (entry.Path.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                bool isCurrent = entry.Machine.Id == _context.CurrentMachineId;
                var row = new Button(() => _open(entry.Machine)) { tooltip = entry.Path };
                row.AddToClassList("hfsm-hierarchy-row");
                row.EnableInClassList("hfsm-hierarchy-row-current", isCurrent);
                row.style.marginLeft = 12f + Mathf.Min(entry.Depth, 16) * 18f;

                var name = new Label(query.Length > 0 ? entry.Path : (entry.Depth == 0 ? "根 · " : "↳ ") + entry.Machine.DisplayName);
                name.AddToClassList("hfsm-hierarchy-name");
                name.pickingMode = PickingMode.Ignore;
                row.Add(name);

                var details = new Label($"{entry.StateCount} 状态 · {entry.MachineCount} 子状态机" + (isCurrent ? " · 当前" : ""));
                details.AddToClassList("hfsm-hierarchy-details");
                details.pickingMode = PickingMode.Ignore;
                row.Add(details);
                _tree.Add(row);
            }

            if (_tree.childCount == 0)
                _tree.Add(new Label(_entries.Count == 0 ? "没有可打开的根状态机。" : "没有匹配的状态机。"));
        }

        internal static IReadOnlyList<Entry> BuildEntries(GraphAsset graph)
        {
            var entries = new List<Entry>();
            var root = graph?.GetRootStateMachine();
            if (root == null || !string.IsNullOrEmpty(root.ParentStateMachineId)) return entries;

            var nodes = new Dictionary<string, NodeBase>(StringComparer.Ordinal);
            foreach (var node in graph.Nodes)
                if (node != null && !string.IsNullOrEmpty(node.Id)) nodes.TryAdd(node.Id, node);

            var visited = new HashSet<string>(StringComparer.Ordinal) { root.Id };
            var pending = new Stack<(StateMachineNode machine, int depth, string path)>();
            pending.Push((root, 0, root.DisplayName ?? "根状态机"));
            while (pending.Count > 0)
            {
                var (machine, depth, path) = pending.Pop();
                int stateCount = 0;
                int machineCount = 0;
                for (int index = machine.ChildNodeIds.Count - 1; index >= 0; index--)
                {
                    string childId = machine.ChildNodeIds[index];
                    if (string.IsNullOrEmpty(childId) || !nodes.TryGetValue(childId, out var child) ||
                        child.ParentStateMachineId != machine.Id || !visited.Add(childId)) continue;
                    if (child is StateMachineNode nested)
                    {
                        machineCount++;
                        pending.Push((nested, depth + 1, $"{path} › {nested.DisplayName}"));
                    }
                    else stateCount++;
                }
                entries.Add(new Entry(machine, depth, path, stateCount, machineCount));
            }
            return entries;
        }

        internal readonly struct Entry
        {
            internal readonly StateMachineNode Machine;
            internal readonly int Depth;
            internal readonly string Path;
            internal readonly int StateCount;
            internal readonly int MachineCount;

            internal Entry(StateMachineNode machine, int depth, string path, int stateCount, int machineCount)
            {
                Machine = machine;
                Depth = depth;
                Path = path;
                StateCount = stateCount;
                MachineCount = machineCount;
            }
        }
    }
}
