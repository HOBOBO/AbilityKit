using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEngine;
using AbilityKit.HFSM.Graph;

[assembly: InternalsVisibleTo("AbilityKit.HFSM.Tests")]

namespace AbilityKit.HFSM.Editor
{
    /// <summary>
    /// 处理画布的平移、缩放和小地图导航，不修改图节点或转换。
    /// </summary>
    public class GraphNavigationLayer : GraphLayer
    {
        private enum DragMode { None, Canvas, MiniMap, MiniMapChrome }

        private static readonly int ControlHint = typeof(GraphNavigationLayer).GetHashCode();
        private static readonly GUIContent MiniMapTitle = new GUIContent("小地图 · 拖动视口",
            "拖动黄色视口；点击其他位置可定位。画布上按住空格再拖动，可平移视图。");
        private bool _spaceHeld;
        private DragMode _dragMode;
        private int _dragControl;
        private int _dragButton;
        private float _dragMapScale;
        private Vector2 _lastPointer;

        /// <summary>
        /// 为指定编辑器窗口建立画布导航层。
        /// </summary>
        public GraphNavigationLayer(EditorWindow editorWindow) : base(editorWindow)
        {
        }

        /// <summary>
        /// 在节点与连线之前接收导航输入，避免一次手势既平移视图又编辑图。
        /// </summary>
        public override void ProcessEvent()
        {
            var input = Event.current;
            int controlId = GUIUtility.GetControlID(ControlHint, FocusType.Passive);
            if (_dragMode != DragMode.None && GUIUtility.hotControl != _dragControl) EndDrag();

            if (input.keyCode == KeyCode.Space && (input.type == EventType.KeyDown || input.type == EventType.KeyUp))
            {
                bool held = input.type == EventType.KeyDown;
                if (_spaceHeld || (!EditorGUIUtility.editingTextField && Context.GraphAsset != null))
                {
                    _spaceHeld = held;
                    input.Use();
                    EditorWindow.Repaint();
                }
                return;
            }

            if (_dragMode != DragMode.None)
            {
                if (input.type == EventType.MouseDrag && input.button == _dragButton)
                {
                    var delta = input.mousePosition - _lastPointer;
                    if (_dragMode == DragMode.Canvas) Context.PanOffset += delta;
                    else if (_dragMode == DragMode.MiniMap) Context.PanOffset += MapDragToPan(delta, Context.ZoomFactor, _dragMapScale);
                    _lastPointer = input.mousePosition;
                    input.Use();
                    EditorWindow.Repaint();
                }
                else if (input.type == EventType.MouseUp && input.button == _dragButton)
                {
                    EndDrag();
                    input.Use();
                    EditorWindow.Repaint();
                }
                else if (input.isMouse || input.type == EventType.ScrollWheel)
                {
                    input.Use();
                }
                return;
            }

            if (Context.GraphAsset == null || !ViewBounds.Contains(input.mousePosition)) return;
            if (input.type != EventType.MouseDown && input.type != EventType.ScrollWheel && input.type != EventType.ContextClick)
                return;
            if (TryGetMiniMap(out var map) && map.Panel.Contains(input.mousePosition))
            {
                if (input.type == EventType.MouseDown && GUIUtility.hotControl == 0)
                {
                    if (input.button == 0 && map.Body.Contains(input.mousePosition))
                    {
                        var viewport = map.ProjectViewport(ViewBounds.size, Context.PanOffset, Context.ZoomFactor);
                        if (!viewport.Contains(input.mousePosition))
                            CenterOn(map.ToGraph(input.mousePosition));
                        _dragMapScale = map.Scale;
                        BeginDrag(controlId, input, DragMode.MiniMap);
                    }
                    else BeginDrag(controlId, input, DragMode.MiniMapChrome);
                }
                input.Use();
                EditorWindow.Repaint();
                return;
            }

            if (input.type == EventType.MouseDown && GUIUtility.hotControl == 0 && CanPan(input.button, input.alt, _spaceHeld))
            {
                BeginDrag(controlId, input, DragMode.Canvas);
                input.Use();
                EditorWindow.Repaint();
            }
            else if (input.type == EventType.ScrollWheel)
            {
                ZoomAt(input.mousePosition, input.delta.y);
                input.Use();
                EditorWindow.Repaint();
            }
        }

        /// <summary>
        /// 绘制当前层的小地图、实际视口范围和导航光标。
        /// </summary>
        public override void OnGUI(Rect rect)
        {
            base.OnGUI(rect);
            if (Event.current.type != EventType.Repaint || Context.GraphAsset == null) return;
            if (_spaceHeld || _dragMode == DragMode.Canvas)
                EditorGUIUtility.AddCursorRect(ViewBounds, MouseCursor.Pan);
            if (!TryGetMiniMap(out var map)) return;

            EditorGUI.DrawRect(map.Panel, new Color(0.055f, 0.065f, 0.08f, 0.97f));
            EditorGUI.DrawRect(map.Body, new Color(0.11f, 0.13f, 0.16f));
            GUI.Label(new Rect(map.Panel.x + 8f, map.Panel.y + 2f, map.Panel.width - 16f, 18f), MiniMapTitle, EditorStyles.miniLabel);
            EditorGUIUtility.AddCursorRect(map.Body, MouseCursor.Pan);

            GUI.BeginGroup(map.Body);
            var origin = map.Body.position;
            Handles.BeginGUI();
            var previousColor = Handles.color;
            Handles.color = new Color(0.45f, 0.55f, 0.65f, 0.7f);
            foreach (var edge in Context.CurrentTransitions)
            {
                var source = Context.GraphAsset.GetNodeById(edge.SourceNodeId);
                var target = Context.GraphAsset.GetNodeById(edge.TargetNodeId);
                if (source == null || target == null) continue;
                Handles.DrawLine(map.Project(source.Position + source.Size * 0.5f) - origin,
                    map.Project(target.Position + target.Size * 0.5f) - origin);
            }
            Handles.color = previousColor;
            Handles.EndGUI();

            foreach (var node in Context.CurrentChildNodes)
            {
                var previewSize = Vector2.Max(Vector2.one * 3f, node.Size * map.Scale);
                var previewNode = new Rect(map.Project(node.Position + node.Size * 0.5f) - origin - previewSize * 0.5f, previewSize);
                EditorGUI.DrawRect(previewNode, Context.IsSelected(node) ? new Color(0.44f, 0.82f, 1f) :
                    node.NodeType == GraphNodeType.StateMachine ? new Color(0.25f, 0.5f, 0.75f) : new Color(0.55f, 0.6f, 0.68f));
            }

            var viewport = map.ProjectViewport(rect.size, Context.PanOffset, Context.ZoomFactor);
            var visible = map.ClipViewport(viewport);
            if (visible.width > 0f && visible.height > 0f)
            {
                visible.position -= origin;
                EditorGUI.DrawRect(visible, new Color(1f, 0.82f, 0.27f, 0.16f));
                DrawViewportBorder(visible);
            }
            GUI.EndGroup();
        }

        internal void CancelGesture()
        {
            _spaceHeld = false;
            EndDrag();
        }

        internal static bool CanPan(int button, bool alt, bool spaceHeld) => button == 2 || (button == 0 && (spaceHeld || alt));

        internal static Vector2 MapDragToPan(Vector2 mapDelta, float zoom, float mapScale) => -mapDelta * (zoom / mapScale);

        private void BeginDrag(int controlId, Event input, DragMode mode)
        {
            _dragMode = mode;
            _dragControl = controlId;
            _dragButton = input.button;
            _lastPointer = input.mousePosition;
            GUIUtility.hotControl = controlId;
        }

        private void EndDrag()
        {
            if (_dragControl != 0 && GUIUtility.hotControl == _dragControl) GUIUtility.hotControl = 0;
            _dragControl = 0;
            _dragMode = DragMode.None;
        }

        private void ZoomAt(Vector2 mousePosition, float wheelDelta)
        {
            float oldZoom = Context.ZoomFactor;
            float zoom = Mathf.Clamp(oldZoom * (1f - wheelDelta * 0.02f), 0.1f, 2f);
            Context.PanOffset = mousePosition - (mousePosition - Context.PanOffset) * (zoom / oldZoom);
            Context.ZoomFactor = zoom;
        }

        private bool TryGetMiniMap(out MiniMapProjection map)
        {
            map = default;
            if (Context.CurrentChildNodes.Count == 0 || ViewBounds.width < 150f || ViewBounds.height < 106f)
                return false;

            float width = Mathf.Min(196f, ViewBounds.width * 0.55f);
            float height = Mathf.Min(130f, ViewBounds.height * 0.55f);
            var panel = new Rect(ViewBounds.xMax - width - 12f, ViewBounds.yMax - height - 12f, width, height);
            map = new MiniMapProjection(panel, Context.GetNodesBounds());
            return true;
        }

        private void DrawViewportBorder(Rect rect)
        {
            var color = _dragMode == DragMode.MiniMap ? new Color(1f, 0.92f, 0.5f) : new Color(1f, 0.82f, 0.27f);
            float thickness = Mathf.Min(1.5f, rect.width, rect.height);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, thickness), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, thickness, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
        }

        /// <summary>
        /// 将缩放和偏移恢复为初始值。
        /// </summary>
        public void ResetView()
        {
            Context.ZoomFactor = 1f;
            Context.PanOffset = new Vector2(50, 50);
        }

        /// <summary>
        /// 在不修改缩放的前提下，将指定图坐标移动到画布中心。
        /// </summary>
        public void CenterOn(Vector2 contentPosition)
        {
            Context.PanOffset = ViewBounds.size * 0.5f - contentPosition * Context.ZoomFactor;
        }

        internal readonly struct MiniMapProjection
        {
            internal Rect Panel { get; }
            internal Rect Body { get; }
            internal float Scale { get; }
            private readonly Vector2 _origin;

            internal MiniMapProjection(Rect panel, Rect nodesBounds)
            {
                Panel = panel;
                Body = new Rect(panel.x + 6f, panel.y + 22f, panel.width - 12f, panel.height - 28f);
                Scale = Mathf.Min((Body.width - 8f) / Mathf.Max(1f, nodesBounds.width),
                    (Body.height - 8f) / Mathf.Max(1f, nodesBounds.height));
                _origin = Body.center - nodesBounds.center * Scale;
            }

            internal Vector2 Project(Vector2 graphPosition) => _origin + graphPosition * Scale;
            internal Vector2 ToGraph(Vector2 mapPosition) => (mapPosition - _origin) / Scale;

            internal Rect ProjectViewport(Vector2 viewSize, Vector2 panOffset, float zoom)
                => new Rect(Project(-panOffset / zoom), viewSize * (Scale / zoom));

            internal Rect ClipViewport(Rect viewport)
            {
                var min = Vector2.Max(Body.min, viewport.min);
                var max = Vector2.Min(Body.max, viewport.max);
                return new Rect(min, Vector2.Max(Vector2.zero, max - min));
            }
        }
    }
}
