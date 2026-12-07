using System.Linq;
using AbilityKit.HFSM.Editor;
using AbilityKit.HFSM.Graph;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Tests
{
    public sealed class GraphAuthoringTests
    {
        private GraphAsset _graph;
        private StateMachineNode _root;

        [SetUp]
        public void SetUp()
        {
            _graph = ScriptableObject.CreateInstance<GraphAsset>();
            _root = _graph.CreateStateMachine("Root", Vector2.zero);
            _graph.SetRootStateMachine(_root);
        }

        [TearDown]
        public void TearDown()
        {
            Undo.ClearUndo(_graph);
            Object.DestroyImmediate(_graph);
        }

        [Test]
        public void HierarchyFollowsEntryThroughCyclesAndRespectsNodeSizes()
        {
            var branch = AddState("Branch", 220, 240);
            var isolated = AddState("Isolated", 200, 180);
            var idle = AddState("Idle", 125, 48);
            var run = AddState("Run", 140, 100);
            var attack = AddState("Attack", 210, 80);
            var detachedStart = AddState("Detached Start", 110, 61);
            var detachedEnd = AddState("Detached End", 121, 55);
            _root.DefaultStateId = idle.Id;
            var edges = new[]
            {
                new TransitionEdge(run.Id, idle.Id), new TransitionEdge(idle.Id, run.Id),
                new TransitionEdge(idle.Id, branch.Id), new TransitionEdge(run.Id, attack.Id),
                new TransitionEdge(attack.Id, run.Id), new TransitionEdge(idle.Id, idle.Id),
                new TransitionEdge(idle.Id, run.Id), new TransitionEdge(detachedStart.Id, detachedEnd.Id),
                new TransitionEdge(SpecialNodeIds.AnyState, isolated.Id)
            };
            NodeBase[] nodes = { branch, isolated, idle, run, attack, detachedStart, detachedEnd };

            GraphLayoutUtility.Apply(_graph, nodes, edges, GraphLayoutMode.Hierarchy);

            Assert.That(run.Position.x, Is.GreaterThan(idle.Position.x + idle.Size.x));
            Assert.That(attack.Position.x, Is.GreaterThan(run.Position.x + run.Size.x));
            Assert.That(run.Position.x + run.Size.x * 0.5f, Is.EqualTo(branch.Position.x + branch.Size.x * 0.5f));
            Assert.That(detachedStart.Position.y, Is.GreaterThan(branch.Position.y + branch.Size.y));
            Assert.That(detachedEnd.Position.x, Is.GreaterThan(detachedStart.Position.x));
            Assert.That(isolated.Position.y, Is.GreaterThan(detachedStart.Position.y + detachedStart.Size.y));
            var bounds = nodes.Select(node => new Rect(node.Position, node.Size)).ToArray();
            for (int first = 0; first < bounds.Length; first++)
                for (int second = first + 1; second < bounds.Length; second++)
                    Assert.That(bounds[first].Overlaps(bounds[second]), Is.False);

            var positions = nodes.Select(node => node.Position).ToArray();
            GraphLayoutUtility.Apply(_graph, nodes, edges.Reverse().ToArray(), GraphLayoutMode.Hierarchy);
            Assert.That(nodes.Select(node => node.Position), Is.EqualTo(positions));
        }

        [Test]
        public void AutoLayoutCanUndoEditorPositionsWithoutChangingTransitionData()
        {
            var idle = AddState("Idle", 125, 48);
            var run = AddState("Run", 140, 100);
            _root.DefaultStateId = idle.Id;
            var edge = _graph.CreateTransition(idle.Id, run.Id);
            edge.NextTriggerId = "Move";
            _root.AddTransition(edge.Id);
            var idleId = idle.Id;
            var runId = run.Id;
            var edgeId = edge.Id;
            Undo.IncrementCurrentGroup();

            GraphLayoutUtility.Apply(_graph, new NodeBase[] { idle, run }, new[] { edge }, GraphLayoutMode.Hierarchy);
            Undo.FlushUndoRecordObjects();
            Assert.That(run.Position, Is.Not.EqualTo(Vector2.zero));
            Undo.PerformUndo();

            Assert.That(_graph.GetNodeById(idleId).Position, Is.EqualTo(Vector2.zero));
            Assert.That(_graph.GetNodeById(runId).Position, Is.EqualTo(Vector2.zero));
            Assert.That(_graph.GetEdgeById(edgeId).NextTriggerId, Is.EqualTo("Move"));
        }

        [Test]
        public void FocusTransitionNavigatesToNestedAnyStateOwnerAndCentersTarget()
        {
            var machine = _graph.CreateStateMachine("Nested", Vector2.zero);
            machine.ParentStateMachineId = _root.Id;
            _root.AddChildNode(machine.Id);
            var target = _graph.CreateState("Target", new Vector2(100, 200));
            target.ParentStateMachineId = machine.Id;
            machine.AddChildNode(target.Id);
            var edge = _graph.CreateTransition(SpecialNodeIds.AnyState, target.Id);
            machine.AddAnyStateTransition(edge.Id);
            var context = new EditorContext { GraphAsset = _graph };
            context.UpdateViewBounds(new Rect(0, 0, 800, 600));

            Assert.That(context.FocusTransition(edge.Id), Is.True);
            Assert.That(context.StateMachinePath, Is.EqualTo(new[] { _root, machine }));
            Assert.That(context.SelectedEdge, Is.SameAs(edge));
            Assert.That(context.PanOffset + target.Position + target.Size * 0.5f, Is.EqualTo(new Vector2(400, 300)));
        }

        [TestCase(0, false, false, false)]
        [TestCase(0, false, true, true)]
        [TestCase(0, true, false, true)]
        [TestCase(2, false, false, true)]
        [TestCase(1, true, true, false)]
        public void CanvasPanRequiresSpaceOrAltForLeftButtonAndPreservesMiddleButton(int button, bool alt, bool space, bool expected)
        {
            Assert.That(GraphNavigationLayer.CanPan(button, alt, space), Is.EqualTo(expected));
        }

        [Test]
        public void MiniMapDragMovesViewportWithPointerAtDifferentZoomLevels()
        {
            var bounds = new Rect(-600, -200, 2400, 700);
            var map = new GraphNavigationLayer.MiniMapProjection(new Rect(500, 200, 192, 128), bounds);
            var viewSize = new Vector2(720, 480);
            var initialPan = new Vector2(-120, 80);
            var pointerDelta = new Vector2(15, -7);

            Assert.That(map.Project(bounds.center), Is.EqualTo(map.Body.center));
            Assert.That(Vector2.Distance(map.ToGraph(map.Project(bounds.min)), bounds.min), Is.LessThan(0.001f));
            foreach (float zoom in new[] { 0.2f, 1f, 1.6f })
            {
                var before = map.ProjectViewport(viewSize, initialPan, zoom);
                var panDelta = GraphNavigationLayer.MapDragToPan(pointerDelta, zoom, map.Scale);
                var after = map.ProjectViewport(viewSize, initialPan + panDelta, zoom);
                Assert.That(Vector2.Distance(after.position - before.position, pointerDelta), Is.LessThan(0.001f));
                Assert.That(after.size, Is.EqualTo(before.size));
            }
        }

        [Test]
        public void MiniMapClipsViewportToPreviewBody()
        {
            var map = new GraphNavigationLayer.MiniMapProjection(new Rect(500, 200, 192, 128), new Rect(0, 0, 300, 200));
            var oversized = new Rect(map.Body.position - Vector2.one * 100, map.Body.size + Vector2.one * 200);
            Assert.That(map.ClipViewport(oversized), Is.EqualTo(map.Body));
            var outside = new Rect(map.Body.max + Vector2.one, new Vector2(40, 50));
            Assert.That(map.ClipViewport(outside).size, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void HierarchyOverviewListsReachableMachinesInAuthoredOrder()
        {
            var combat = AddMachine(_root, "Combat");
            var attack = AddMachine(combat, "Attack");
            var patrol = AddMachine(_root, "Patrol");
            AddState("Idle", 150, 50);
            var orphan = _graph.CreateStateMachine("Unlisted", Vector2.zero);
            orphan.ParentStateMachineId = _root.Id;
            combat.AddChildNode(patrol.Id);
            attack.AddChildNode(_root.Id);
            _root.AddChildNode("missing");

            var entries = GraphHierarchyOverview.BuildEntries(_graph);

            Assert.That(entries.Select(entry => entry.Machine), Is.EqualTo(new[] { _root, combat, attack, patrol }));
            Assert.That(entries.Select(entry => entry.Depth), Is.EqualTo(new[] { 0, 1, 2, 1 }));
            Assert.That(entries[0].StateCount, Is.EqualTo(1));
            Assert.That(entries[0].MachineCount, Is.EqualTo(2));
            Assert.That(entries[2].Path, Is.EqualTo("Root › Combat › Attack"));
        }

        [Test]
        public void NavigationFitsNewLayerAndRestoresEachViewedLayer()
        {
            var combat = AddMachine(_root, "Combat");
            var attack = AddMachine(combat, "Attack");
            var farState = _graph.CreateState("Far State", new Vector2(2000, 1000));
            farState.ParentStateMachineId = attack.Id;
            attack.AddChildNode(farState.Id);
            var rootPan = new Vector2(150, 200);
            var attackPan = new Vector2(-80, 20);
            var context = new EditorContext { GraphAsset = _graph, ZoomFactor = 0.4f, PanOffset = rootPan };
            context.UpdateViewBounds(new Rect(0, 0, 800, 600));

            context.NavigateInto(attack);
            Assert.That(context.CurrentStateMachine, Is.SameAs(_root));
            Assert.That(context.NavigateToMachine(attack), Is.True);
            Assert.That(context.StateMachinePath, Is.EqualTo(new[] { _root, combat, attack }));
            Assert.That(context.CurrentChildNodes, Is.EqualTo(new[] { farState }));
            Assert.That(context.PanOffset + (farState.Position + farState.Size * 0.5f) * context.ZoomFactor,
                Is.EqualTo(new Vector2(400, 300)));
            context.PanOffset = attackPan;
            context.ZoomFactor = 0.7f;

            context.NavigateTo(0);
            Assert.That(context.CurrentStateMachine, Is.SameAs(_root));
            Assert.That(context.PanOffset, Is.EqualTo(rootPan));
            Assert.That(context.ZoomFactor, Is.EqualTo(0.4f));
            context.NavigateInto(combat);
            context.NavigateInto(attack);
            Assert.That(context.PanOffset, Is.EqualTo(attackPan));
            Assert.That(context.ZoomFactor, Is.EqualTo(0.7f));
            context.NavigateBack();
            Assert.That(context.CurrentStateMachine, Is.SameAs(combat));
        }

        [Test]
        public void UnlistedOrCyclicMachineCannotBecomeEditingLayer()
        {
            var orphan = _graph.CreateStateMachine("Unlisted", Vector2.zero);
            orphan.ParentStateMachineId = _root.Id;
            var nested = AddMachine(orphan, "Nested");
            var context = new EditorContext { GraphAsset = _graph };
            Assert.That(context.NavigateToMachine(orphan), Is.False);
            orphan.ParentStateMachineId = nested.Id;
            nested.AddChildNode(orphan.Id);
            Assert.That(context.NavigateToMachine(nested), Is.False);
            Assert.That(context.CurrentStateMachine, Is.SameAs(_root));
        }

        private StateMachineNode AddMachine(StateMachineNode parent, string name)
        {
            var machine = _graph.CreateStateMachine(name, Vector2.zero);
            machine.ParentStateMachineId = parent.Id;
            parent.AddChildNode(machine.Id);
            return machine;
        }

        private StateNode AddState(string name, float width, float height)
        {
            var state = _graph.CreateState(name, Vector2.zero);
            state.ParentStateMachineId = _root.Id;
            state.Size = new Vector2(width, height);
            _root.AddChildNode(state.Id);
            return state;
        }
    }
}
