using System;
using System.IO;
using System.Linq;
using AbilityKit.HFSM.Editor;
using AbilityKit.HFSM.Graph;
using AbilityKit.HFSM.Visualization;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using RuntimeMonitor = AbilityKit.HFSM.Editor.RuntimeMonitor;

namespace AbilityKit.Tests
{
    public sealed class RuntimeMonitorScopeTests
    {
        [Test]
        public void AuthoringFitIgnoresPlaceholderAndSmallRects()
        {
            Assert.That(RuntimeMonitor.HfsmDefinitionCanvas.CanFit(EventType.Layout, new Rect(0, 0, 100, 300)), Is.False);
            Assert.That(RuntimeMonitor.HfsmDefinitionCanvas.CanFit(EventType.Used, new Rect(0, 0, 100, 300)), Is.False);
            Assert.That(RuntimeMonitor.HfsmDefinitionCanvas.CanFit(EventType.Repaint, new Rect(0, 0, 0, 300)), Is.False);
            Assert.That(RuntimeMonitor.HfsmDefinitionCanvas.CanFit(EventType.Repaint, new Rect(0, 0, 960, 700)), Is.True);
        }

        [Test]
        public void AuthoringEdgeHitTestFollowsAutoCurveAndManualBend()
        {
            var snapshot = new FsmSnapshot();
            snapshot.states.Add(State("action/idle", "action"));
            snapshot.states.Add(State("action/move", "action"));
            snapshot.transitions.Add(Edge("action/idle", "action/move"));
            var layout = RuntimeMonitor.RuntimeScopeLayout.Build(snapshot, "action", GraphLayoutMode.Hierarchy);
            var view = new RuntimeMonitor.RuntimeScopeView();
            var key = layout.Edges.Single().Key;
            var autoHandle = RuntimeMonitor.ScopeCanvasGeometry.RouteHandle(layout, view, key);
            Assert.That(RuntimeMonitor.ScopeCanvasGeometry.DistanceToEdge(layout, view, key, autoHandle), Is.LessThan(1f));
            view.Bends[key] = view.ToCanvas(autoHandle + new Vector2(0f, -150f));
            var bend = RuntimeMonitor.ScopeCanvasGeometry.RouteHandle(layout, view, key);
            Assert.That(RuntimeMonitor.ScopeCanvasGeometry.DistanceToEdge(layout, view, key, bend), Is.LessThan(0.001f));
            Assert.That(RuntimeMonitor.ScopeCanvasGeometry.DistanceToEdge(layout, view, key, bend + new Vector2(0f, -12f)), Is.GreaterThan(7f));
        }

        [Test]
        public void LayoutUsesRealParentsAndKeepsSpecialEndpointsLocal()
        {
            var snapshot = new AbilityKit.HFSM.Visualization.FsmSnapshot();
            snapshot.states.Add(State("root/aim", "root", true));
            snapshot.states.Add(State("sub", "root/aim", true));
            snapshot.states.Add(State("sub/idle", "sub"));
            snapshot.states.Add(State("other/idle", "other"));
            snapshot.transitions.Add(Edge(null, "sub/idle", true));
            snapshot.transitions.Add(Edge("sub/idle", null));
            snapshot.transitions.Add(Edge("other/idle", null));
            snapshot.transitions.Add(Edge("sub/idle", "other/idle"));
            snapshot.transitions.Add(Edge(null, null, true));

            var root = RuntimeMonitor.RuntimeScopeLayout.Build(snapshot, "root", GraphLayoutMode.Hierarchy);
            Assert.That(root.Paths, Is.EqualTo(new[] { "root/aim" }));
            var owner = RuntimeMonitor.RuntimeScopeLayout.Build(snapshot, "root/aim", GraphLayoutMode.Hierarchy);
            Assert.That(owner.Paths, Is.EqualTo(new[] { "sub" }));
            var wrapper = new[] { snapshot.states[1] };
            Assert.That(RuntimeMonitor.RuntimeScopeLayout.ResolveChildScope(true, "root/aim", wrapper), Is.EqualTo("sub"));
            Assert.That(RuntimeMonitor.RuntimeScopeLayout.ResolveChildScope(false, "root/aim", wrapper), Is.EqualTo("root/aim"));
            Assert.That(RuntimeMonitor.RuntimeScopeLayout.ResolveChildScope(true, "root/aim", new[] { State("root/aim/real", "root/aim", true) }), Is.EqualTo("root/aim"));
            var level = RuntimeMonitor.RuntimeScopeLayout.Build(snapshot, "sub", GraphLayoutMode.Hierarchy);
            Assert.That(level.Paths, Is.EqualTo(new[] { "sub/idle" }));
            Assert.That(level.Edges.Count, Is.EqualTo(2));
            Assert.That(level.Any.HasValue && level.Exit.HasValue, Is.True);
            Assert.That(snapshot.states[2].x, Is.EqualTo(99f), "Projection must not mutate shared snapshot.");
        }

        [Test]
        public void FlowRanksIgnoreBackEdgesAndStayStableAcrossSnapshotRefreshes()
        {
            var snapshot = new AbilityKit.HFSM.Visualization.FsmSnapshot();
            foreach (string path in new[] { "end", "branch", "isolated", "entry", "loop" }) snapshot.states.Add(State(path, ""));
            snapshot.transitions.Add(Edge("entry", "loop"));
            snapshot.transitions.Add(Edge("entry", "branch"));
            snapshot.transitions.Add(Edge("loop", "end"));
            snapshot.transitions.Add(Edge("end", "loop"));
            snapshot.transitions.Add(Edge("loop", "loop"));
            var priorStates = snapshot.states.ToArray();
            var priorEdges = snapshot.transitions.ToArray();
            var layout = RuntimeMonitor.RuntimeScopeLayout.Build(snapshot, "", GraphLayoutMode.Hierarchy);

            Assert.That(layout.Nodes["loop"].x, Is.GreaterThan(layout.Nodes["entry"].x));
            Assert.That(layout.Nodes["end"].x, Is.GreaterThan(layout.Nodes["loop"].x));
            Assert.That(layout.Nodes["branch"].x, Is.EqualTo(layout.Nodes["loop"].x));
            Assert.That(layout.Nodes["isolated"].y, Is.GreaterThan(layout.Nodes["branch"].y));

            var active = snapshot.states[0];
            active.isActive = true;
            snapshot.states[0] = active;
            var edge = snapshot.transitions[0];
            edge.canTransition = true;
            snapshot.transitions[0] = edge;
            Assert.That(RuntimeMonitor.RuntimeScopeLayout.IsSameTopology(priorStates, priorEdges, snapshot), Is.True);
            snapshot.states.Reverse();
            snapshot.transitions.Reverse();
            var reordered = RuntimeMonitor.RuntimeScopeLayout.Build(snapshot, "", GraphLayoutMode.Hierarchy);
            foreach (var path in layout.Paths) Assert.That(reordered.Nodes[path], Is.EqualTo(layout.Nodes[path]));
        }

        [Test]
        public void FollowModeTracksActiveOutgoingAndGlobalTransitionsOnlyInThisLayer()
        {
            var snapshot = FocusSnapshot();
            var layout = RuntimeMonitor.RuntimeScopeLayout.Build(snapshot, "action", GraphLayoutMode.Hierarchy);
            var idlePosition = layout.Nodes["action/idle"];
            var states = snapshot.states.ToDictionary(state => state.path);

            Assert.That(layout.VisibleEdges(null, states, false).Select(edge => edge.Index), Is.EqualTo(new[] { 0, 3, 4 }));
            Assert.That(layout.VisibleEdges("other/idle", states, false).Select(edge => edge.Index), Is.EqualTo(new[] { 0, 3, 4 }));
            states["action/idle"] = State("action/idle", "action");
            Assert.That(layout.VisibleEdges(null, states, false), Is.Empty, "Only the other layer is active.");
            states["action/aim"] = State("action/aim", "action", active: true);
            Assert.That(layout.VisibleEdges(null, states, false).Select(edge => edge.Index), Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(layout.Nodes["action/idle"], Is.EqualTo(idlePosition));
        }

        [Test]
        public void SelectedStateShowsBothDirectionsAndAllModeRestoresTheLayer()
        {
            var snapshot = FocusSnapshot();
            var layout = RuntimeMonitor.RuntimeScopeLayout.Build(snapshot, "action", GraphLayoutMode.Hierarchy);
            var states = snapshot.states.ToDictionary(state => state.path);

            Assert.That(layout.VisibleEdges("action/aim", states, false).Select(edge => edge.Index), Is.EqualTo(new[] { 0, 1, 2, 3 }));
            Assert.That(layout.VisibleEdges("action/idle", states, false).Select(edge => edge.Index), Is.EqualTo(new[] { 0, 1, 4 }));
            Assert.That(layout.VisibleEdges("action/aim", states, true).Select(edge => edge.Index), Is.EqualTo(new[] { 0, 1, 2, 3, 4 }));
        }

        [Test]
        public void SavedLayoutRestoresByDefinitionAndLayerWithoutDependingOnEdgeOrder()
        {
            var snapshot = FocusSnapshot();
            snapshot.definitionHash = 123L;
            string key = RuntimeMonitor.RuntimeLayoutStore.GraphKey(snapshot);
            var layout = RuntimeMonitor.RuntimeScopeLayout.Build(snapshot, "action", GraphLayoutMode.Hierarchy);
            var view = new RuntimeMonitor.RuntimeScopeView();
            var route = layout.Edges.Single(edge => edge.Index == 3).Key;
            view.Pins["action/idle"] = new Vector2(-320, 85);
            view.Pins["missing"] = Vector2.one;
            view.Bends[route] = new Vector2(140, -420);
            view.Bends[new RuntimeMonitor.RuntimeScopeLayout.EdgeKey(RuntimeMonitor.RuntimeScopeLayout.Endpoint.State, "missing",
                RuntimeMonitor.RuntimeScopeLayout.Endpoint.Exit, null)] = Vector2.one;

            var directory = Path.Combine(Path.GetTempPath(), "abilitykit-hfsm-layout-" + Guid.NewGuid().ToString("N"));
            var store = new RuntimeMonitor.RuntimeLayoutStore(directory);
            var path = store.LayoutPath(key, "action");
            try
            {
                Assert.That(store.SaveDraft(key, "action", view), Is.True);
                Assert.That(File.Exists(path), Is.False, "A clean view does not write a layout.");
                view.LayoutDirty = true;
                Assert.That(store.SaveDraft(key, "action", view), Is.True);
                Assert.That(view.LayoutDirty, Is.False);
                view.Bends[route] = new Vector2(140, -500);
                view.LayoutDirty = true;
                var savedBeforeCommit = new RuntimeMonitor.RuntimeScopeView();
                store.Load(key, "action", layout, savedBeforeCommit);
                Assert.That(savedBeforeCommit.Bends[route], Is.EqualTo(new Vector2(140, -420)));
                Assert.That(store.SaveDraft(key, "action", view), Is.True);
                Assert.That(File.Exists(path), Is.True);
                snapshot.states.Reverse();
                snapshot.transitions.Reverse();
                var reordered = RuntimeMonitor.RuntimeScopeLayout.Build(snapshot, "action", GraphLayoutMode.Grid);
                var restored = new RuntimeMonitor.RuntimeScopeView();
                var newStore = new RuntimeMonitor.RuntimeLayoutStore(directory);
                newStore.Load(key, "action", reordered, restored);
                Assert.That(restored.Pins.Keys, Is.EqualTo(new[] { "action/idle" }));
                Assert.That(restored.Pins["action/idle"], Is.EqualTo(new Vector2(-320, 85)));
                Assert.That(restored.Bends.Keys, Is.EqualTo(new[] { route }));
                Assert.That(restored.Bends[route], Is.EqualTo(new Vector2(140, -500)));
                Assert.That(reordered.GetBounds(restored.Pins, restored.Bends.Values).yMin, Is.EqualTo(-500));

                var unrelated = new RuntimeMonitor.RuntimeScopeView();
                newStore.Load(key, "other", reordered, unrelated);
                snapshot.definitionHash++;
                newStore.Load(RuntimeMonitor.RuntimeLayoutStore.GraphKey(snapshot), "action", reordered, unrelated);
                Assert.That(unrelated.HasCustomLayout, Is.False);
                var reset = new RuntimeMonitor.RuntimeScopeView { LayoutDirty = true };
                Assert.That(File.Exists(path), Is.True, "An unsaved reset leaves the stored layout intact.");
                Assert.That(newStore.SaveDraft(key, "action", reset), Is.True);
                Assert.That(File.Exists(path), Is.False);
            }
            finally
            {
                var graphDirectory = Path.GetDirectoryName(path);
                if (Directory.Exists(graphDirectory))
                {
                    File.Delete(path);
                    File.Delete(path + ".tmp");
                    Directory.Delete(graphDirectory);
                }
                if (Directory.Exists(directory)) Directory.Delete(directory);
            }
        }

        [Test]
        public void FormalLayoutPreservesIndependentRoutesWithoutChangingDefinition()
        {
            var definition = new AbilityKit.HFSM.Definition.StateMachineDefinition
            {
                DefinitionId = "canvas-" + Guid.NewGuid().ToString("N"), RootMachineId = "action",
                Machines = { new AbilityKit.HFSM.Definition.MachineDefinition
                {
                    Id = "action", InitialStateId = "idle",
                    States = { new AbilityKit.HFSM.Definition.StateDefinition { Id = "idle" }, new AbilityKit.HFSM.Definition.StateDefinition { Id = "aim" } },
                    Transitions =
                    {
                        new AbilityKit.HFSM.Definition.TransitionDefinition { Id = "primary", FromStateId = "idle", ToStateId = "aim" },
                        new AbilityKit.HFSM.Definition.TransitionDefinition { Id = "secondary", FromStateId = "idle", ToStateId = "aim", Priority = 1 },
                    },
                } },
            };
            var hash = definition.ComputeDefinitionHash();
            var runtime = new AbilityKit.HFSM.Runtime.StateMachineRuntime<object>(new object(), definition,
                new AbilityKit.HFSM.Runtime.RuntimeBindings<object>());
            var snapshot = ((IVisualizationProvider)runtime).GetSnapshot();
            var layout = RuntimeMonitor.RuntimeScopeLayout.Build(snapshot, "action", GraphLayoutMode.Hierarchy);
            var primary = layout.Edges.Single(edge => edge.Id == "primary").Key;
            var secondary = layout.Edges.Single(edge => edge.Id == "secondary").Key;
            Assert.That(primary, Is.Not.EqualTo(secondary));
            Assert.That(layout.Lanes[primary], Is.Not.EqualTo(layout.Lanes[secondary]));

            var asset = ScriptableObject.CreateInstance<RuntimeMonitor.HfsmGraphLayoutAsset>();
            string path = $"Assets/{definition.DefinitionId}.layout.asset";
            try
            {
                var draft = new RuntimeMonitor.RuntimeScopeView();
                draft.Pins["action/idle"] = new Vector2(100, 320);
                draft.Bends[primary] = new Vector2(50, 110);
                draft.Bends[secondary] = new Vector2(60, 220);
                asset.Write(definition.DefinitionId, hash, "action", layout, draft);
                AssetDatabase.CreateAsset(asset, path);
                AssetDatabase.SaveAssetIfDirty(asset);
                var restored = new RuntimeMonitor.RuntimeScopeView();
                var shared = RuntimeMonitor.HfsmGraphLayoutAsset.Find(hash);
                Assert.That(shared, Is.Not.Null);
                shared.Read("action", layout, restored);
                Assert.That(restored.NodeRect(layout, "action/idle").position, Is.EqualTo(new Vector2(100, 320)));
                Assert.That(restored.TryGetBend(primary, out var first) && first == new Vector2(50, 110), Is.True);
                Assert.That(restored.TryGetBend(secondary, out var second) && second == new Vector2(60, 220), Is.True);
                restored.Bends[primary] = Vector2.one;
                Assert.That(restored.TryGetBend(primary, out var local) && local == Vector2.one, Is.True);
                Assert.That(restored.BaseBends[primary], Is.EqualTo(new Vector2(50, 110)));
                Assert.That(definition.ComputeDefinitionHash(), Is.EqualTo(hash));
            }
            finally
            {
                if (!AssetDatabase.DeleteAsset(path) && asset != null) Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void LegacyLayoutKeyUsesTopologyRatherThanRuntimeIdentityOrOrdering()
        {
            var snapshot = FocusSnapshot();
            snapshot.typeName = "StateMachine";
            var key = RuntimeMonitor.RuntimeLayoutStore.GraphKey(snapshot);
            snapshot.states.Reverse();
            snapshot.transitions.Reverse();
            snapshot.name = "different live instance";
            snapshot.states[0] = State("other/idle", "other");
            Assert.That(RuntimeMonitor.RuntimeLayoutStore.GraphKey(snapshot), Is.EqualTo(key));
            snapshot.transitions.RemoveAt(0);
            Assert.That(RuntimeMonitor.RuntimeLayoutStore.GraphKey(snapshot), Is.Not.EqualTo(key));
        }

        private static FsmSnapshot FocusSnapshot()
        {
            var snapshot = new FsmSnapshot();
            snapshot.states.Add(State("action/idle", "action", active: true));
            snapshot.states.Add(State("action/aim", "action"));
            snapshot.states.Add(State("other/idle", "other", active: true));
            snapshot.transitions.Add(Edge("action/idle", "action/aim"));
            snapshot.transitions.Add(Edge("action/aim", "action/idle"));
            snapshot.transitions.Add(Edge("action/aim", "action/aim"));
            snapshot.transitions.Add(Edge(null, "action/aim", true));
            snapshot.transitions.Add(Edge("action/idle", null));
            snapshot.transitions.Add(Edge("action/aim", "other/idle"));
            return snapshot;
        }

        [Test]
        public void CameraKeepsZoomAnchorAndSeparatesManualNodePositionsFromOtherViews()
        {
            var snapshot = new AbilityKit.HFSM.Visualization.FsmSnapshot();
            snapshot.states.Add(State("idle", ""));
            var layout = RuntimeMonitor.RuntimeScopeLayout.Build(snapshot, "", GraphLayoutMode.Hierarchy);
            var first = new RuntimeMonitor.RuntimeScopeView();
            var second = new RuntimeMonitor.RuntimeScopeView();
            first.Fit(layout.GetBounds(first.Pins), new Vector2(850, 440));
            var anchor = new Vector2(231, 157);
            var before = first.ToCanvas(anchor);
            first.ZoomAt(anchor, 0.71f);
            Assert.That(Vector2.Distance(first.ToCanvas(anchor), before), Is.LessThan(0.001f));
            first.Pins["idle"] = new Vector2(-480, 150);
            Assert.That(layout.NodeRect("idle", first.Pins).x, Is.EqualTo(-480));
            Assert.That(layout.NodeRect("idle", second.Pins), Is.EqualTo(layout.Nodes["idle"]));
            Assert.That(layout.GetBounds(first.Pins).xMin, Is.EqualTo(-480));
            var size = new Vector2(500, 300);
            first.CenterOn(layout.NodeRect("idle", first.Pins).center, size);
            Assert.That(Vector2.Distance(first.VisibleBounds(size).center, layout.NodeRect("idle", first.Pins).center), Is.LessThan(0.001f));
        }

        private static AbilityKit.HFSM.Visualization.StateNodeInfo State(string path, string parent, bool isMachine = false, bool active = false) =>
            new() { name = path, path = path, parentPath = parent, isStateMachine = isMachine, isActive = active, x = 99f };

        private static AbilityKit.HFSM.Visualization.TransitionInfo Edge(string source, string target, bool any = false) =>
            new() { fromPath = source, toPath = target, isFromAny = any };
    }

    /// <summary>
    /// Covers the editor-canvas runtime observation binding. Live state paths are
    /// "{machineId}/{stateId}", so the context must prefix node ids with whichever machine the
    /// canvas currently shows — and must unbind when the graph is swapped.
    /// </summary>
    public sealed class EditorObservationTests
    {
        [Test]
        public void LiveSnapshotMarksActiveEnteringAndExitingNodes()
        {
            var graph = CreateGraph(out var root, out var idle, out var attack);
            try
            {
                var context = new EditorContext { GraphAsset = graph };
                context.BeginObserve("instance");
                Assert.That(context.CurrentMachineId, Is.EqualTo(root.Id));

                var snapshot = new FsmSnapshot();
                snapshot.activeStatePaths.Add(root.Id + "/" + idle.Id);
                snapshot.pendingStatePaths.Add(root.Id + "/" + attack.Id);
                snapshot.exitingStatePaths.Add(root.Id + "/" + idle.Id);
                context.SetLiveSnapshot(snapshot);

                Assert.That(context.IsNodeActive(idle.Id), Is.True);
                Assert.That(context.IsNodeActive(attack.Id), Is.False);
                Assert.That(context.IsNodeEntering(attack.Id), Is.True);
                Assert.That(context.IsNodeEntering(idle.Id), Is.False);
                Assert.That(context.IsNodeExiting(idle.Id), Is.True);
                Assert.That(context.IsNodeExiting(attack.Id), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(graph);
            }
        }

        [Test]
        public void ObservationFollowsNestedMachinePrefixAndUnbindsOnReset()
        {
            var graph = CreateGraph(out var root, out _, out _);
            try
            {
                var nested = graph.CreateStateMachine("Combat", Vector2.one);
                nested.ParentStateMachineId = root.Id;
                root.AddChildNode(nested.Id);
                var nestedIdle = graph.CreateState("CombatIdle", Vector2.zero);
                nestedIdle.ParentStateMachineId = nested.Id;
                nested.AddChildNode(nestedIdle.Id);

                var context = new EditorContext { GraphAsset = graph };
                context.BeginObserve("bot");
                Assert.That(context.IsObserving, Is.True);
                Assert.That(context.ObservedInstanceName, Is.EqualTo("bot"));

                var snapshot = new FsmSnapshot();
                snapshot.activeStatePaths.Add(nested.Id + "/" + nestedIdle.Id);
                context.SetLiveSnapshot(snapshot);

                // At the root view the nested path must not match...
                Assert.That(context.IsNodeActive(nestedIdle.Id), Is.False);

                // ...and it matches once the canvas shows the nested machine.
                context.NavigateInto(nested);
                Assert.That(context.CurrentMachineId, Is.EqualTo(nested.Id));
                Assert.That(context.IsNodeActive(nestedIdle.Id), Is.True);

                // Swapping the graph unbinds observation entirely.
                context.Reset();
                Assert.That(context.IsObserving, Is.False);
                Assert.That(context.LiveSnapshot, Is.Null);
                Assert.That(context.IsNodeActive(nestedIdle.Id), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(graph);
            }
        }

        [Test]
        public void UnobservedContextNeverMatches()
        {
            var graph = CreateGraph(out var root, out var idle, out _);
            try
            {
                var context = new EditorContext { GraphAsset = graph };
                var snapshot = new FsmSnapshot();
                snapshot.activeStatePaths.Add(root.Id + "/" + idle.Id);
                context.SetLiveSnapshot(snapshot);

                Assert.That(context.IsObserving, Is.False);
                Assert.That(context.IsNodeActive(idle.Id), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(graph);
            }
        }

        private static GraphAsset CreateGraph(
            out StateMachineNode root,
            out StateNode idle,
            out StateNode attack)
        {
            var graph = ScriptableObject.CreateInstance<GraphAsset>();
            graph.GraphName = "observation";
            root = graph.CreateStateMachine("Root", Vector2.zero);
            graph.SetRootStateMachine(root);

            idle = graph.CreateState("Idle", Vector2.zero);
            idle.ParentStateMachineId = root.Id;
            root.AddChildNode(idle.Id);

            attack = graph.CreateState("Attack", Vector2.one);
            attack.ParentStateMachineId = root.Id;
            root.AddChildNode(attack.Id);
            return graph;
        }
    }
}
