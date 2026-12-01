using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Demo.Moba.Diagnostics;

namespace AbilityKit.Game.Editor
{
    internal sealed class BattleOfflineTraceSequence
    {
        internal readonly struct Entry
        {
            internal Entry(BattleDiagnosticEvent item, int frameOrder)
            {
                Event = item;
                FrameOrder = frameOrder;
                IsTrigger = item.Payload.TryGetTriggerAnalysis(out _) || item.Payload.TryGetTriggerAnalysisAggregate(out _);
            }

            internal BattleDiagnosticEvent Event { get; }
            internal int FrameOrder { get; }
            internal bool IsTrigger { get; }
        }

        internal sealed class FrameGroup
        {
            private readonly List<Entry> _events = new();
            private readonly List<Entry> _triggers = new();

            internal IReadOnlyList<Entry> Events(bool triggersOnly) => triggersOnly ? _triggers : _events;

            internal void Add(in Entry entry)
            {
                _events.Add(entry);
                if (entry.IsTrigger) _triggers.Add(entry);
            }
        }

        private readonly BattleDiagnosticSessionScope _scope;
        private readonly Dictionary<int, FrameGroup> _wholeBattle = new();
        private readonly Dictionary<long, Dictionary<int, FrameGroup>> _roots = new();
        private readonly Dictionary<long, int[]> _frames = new();
        private readonly Dictionary<(long Root, long Context), BattleDiagnosticTraceNodeSummary> _nodes = new();
        private readonly BattleDiagnosticDefinitionCatalogSnapshot _definitions;

        internal BattleOfflineTraceSequence(BattleDiagnosticSessionSnapshot snapshot)
        {
            _scope = snapshot.SessionInfo.Scope;
            _definitions = snapshot.Definitions;
            foreach (var node in snapshot.Trace.Nodes)
                if (node.Scope == _scope) _nodes.TryAdd((node.RootContextId, node.ContextId), node);

            foreach (var frame in snapshot.Events.Events.Where(item => item.Scope == _scope)
                         .OrderBy(item => item.Frame).ThenBy(item => item.Sequence).GroupBy(item => item.Frame))
            {
                var order = 0;
                var whole = GetFrame(_wholeBattle, frame.Key);
                foreach (var item in frame)
                {
                    var entry = new Entry(item, ++order);
                    whole.Add(in entry);
                    if (item.RootContextId <= 0) continue;
                    if (!_roots.TryGetValue(item.RootContextId, out var root))
                        _roots.Add(item.RootContextId, root = new Dictionary<int, FrameGroup>());
                    GetFrame(root, frame.Key).Add(in entry);
                }
            }

            _frames[0] = _wholeBattle.Keys.OrderBy(frame => frame).ToArray();
            foreach (var root in _roots)
                _frames[root.Key] = root.Value.Keys.OrderBy(frame => frame).ToArray();
        }

        internal int[] Frames(long root) => _frames.TryGetValue(root, out var frames) ? frames : Array.Empty<int>();

        internal FrameGroup Group(long root, int frame)
        {
            var groups = root == 0 ? _wholeBattle : _roots.TryGetValue(root, out var scope) ? scope : null;
            return groups != null && groups.TryGetValue(frame, out var group) ? group : null;
        }

        internal bool TryGetNode(BattleDiagnosticSessionScope scope, long root, long context,
            out BattleDiagnosticTraceNodeSummary node)
        {
            node = default;
            return scope == _scope && root > 0 && context > 0 && _nodes.TryGetValue((root, context), out node);
        }

        internal string DefinitionName(BattleDiagnosticDefinitionReference reference) =>
            reference.IsResolved && _definitions.TryResolve(in reference, out var definition) ? definition.DisplayName : string.Empty;

        internal static int NearestFrameIndex(int[] frames, int target)
        {
            if (frames.Length == 0) return -1;
            var index = Array.BinarySearch(frames, target);
            if (index >= 0) return index;
            index = ~index;
            if (index == 0) return 0;
            if (index == frames.Length) return frames.Length - 1;
            return target - (long)frames[index - 1] <= frames[index] - (long)target ? index - 1 : index;
        }

        private static FrameGroup GetFrame(Dictionary<int, FrameGroup> groups, int frame)
        {
            if (!groups.TryGetValue(frame, out var group)) groups.Add(frame, group = new FrameGroup());
            return group;
        }
    }
}
