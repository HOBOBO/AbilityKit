using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using AbilityKit.HFSM.Graph;

namespace AbilityKit.HFSM.Editor
{
    /// <summary>
    /// 绘制并选择当前状态机的转换及其触发条件摘要。
    /// </summary>
    public class GraphTransitionLayer : GraphLayer
    {
        public static readonly Color DefaultColor = Color.white;
        public static readonly Color SelectedColor = new Color(0.4f, 0.8f, 1f);
        public static readonly Color PreviewColor = new Color(0.6f, 1f, 0.6f);
        public static readonly Color AnyStateColor = new Color(1f, 0.8f, 0.2f);

        private const float LaneGap = 36f;
        private const float HitRadius = 8f;
        private const int CurveSegments = 16;
        private readonly List<(TransitionEdge edge, Rect rect)> _labels = new();
        private GUIStyle _labelStyle;

        public GraphTransitionLayer(EditorWindow editorWindow) : base(editorWindow)
        {
        }

        /// <summary>
        /// 绘制转换路径；缩小时收起非选中标签，避免覆盖节点与其他标签。
        /// </summary>
        public override void OnGUI(Rect rect)
        {
            base.OnGUI(rect);
            if (Event.current.type != EventType.Repaint) return;
            _labels.Clear();
            if (Context.GraphAsset == null) return;

            var routes = BuildRoutes();
            var selected = Context.SelectedEdge;
            foreach (var route in routes)
                DrawPath(route.points, route.edge == selected ? SelectedColor : DefaultColor);

            if (Context.IsPreviewTransition && Context.TransitionSourceNode != null)
            {
                var source = Context.TransitionSourceNode;
                var target = Context.TransitionTargetNode;
                var end = target == null ? ScreenPosToContent(Event.current.mousePosition) : Boundary(target, Center(source));
                DrawPath(new[] { ContentPosToScreen(Boundary(source, end)), ContentPosToScreen(end) }, PreviewColor);
            }

            var nodeRects = Context.CurrentChildNodes.Select(node =>
                new Rect(ContentPosToScreen(node.Position), node.Size * Context.ZoomFactor)).ToArray();
            foreach (var route in routes.OrderByDescending(route => route.edge == selected))
            {
                bool isSelected = route.edge == selected;
                if (isSelected || Context.ZoomFactor >= 0.6f)
                    DrawLabel(route.edge, route.points[route.points.Length / 2], nodeRects, isSelected);
            }
        }

        /// <summary>
        /// 按可见标签或最近的路径选择转换；右键提供现有删除入口。
        /// </summary>
        public override void ProcessEvent()
        {
            var current = Event.current;
            bool isClick = current.type == EventType.MouseUp && current.button == 0;
            bool isMenu = current.type == EventType.ContextClick;
            if ((!isClick && !isMenu) || Context.GraphAsset == null) return;

            var edge = FindEdgeAt(current.mousePosition);
            if (edge == null)
            {
                if (isClick && Context.SelectedEdge != null)
                {
                    Context.ClearSelection();
                    current.Use();
                }
                return;
            }

            Context.SelectEdge(edge);
            if (isMenu)
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("删除"), false, () =>
                {
                    Context.SelectEdge(edge);
                    Context.DeleteSelectedEdge();
                });
                menu.ShowAsContext();
            }
            current.Use();
        }

        private TransitionEdge FindEdgeAt(Vector2 point)
        {
            foreach (var (edge, rect) in _labels)
                if (rect.Contains(point) && Context.CurrentTransitions.Contains(edge)) return edge;

            TransitionEdge nearest = null;
            float best = HitRadius * HitRadius;
            foreach (var (edge, points) in BuildRoutes())
            {
                for (int index = 1; index < points.Length; index++)
                {
                    var start = points[index - 1];
                    var segment = points[index] - start;
                    float fraction = segment.sqrMagnitude == 0 ? 0
                        : Mathf.Clamp01(Vector2.Dot(point - start, segment) / segment.sqrMagnitude);
                    float distance = (point - start - segment * fraction).sqrMagnitude;
                    if (distance >= best) continue;
                    best = distance;
                    nearest = edge;
                }
            }
            return nearest;
        }

        private List<(TransitionEdge edge, Vector2[] points)> BuildRoutes()
        {
            var routes = new List<(TransitionEdge, Vector2[])>();
            var groups = Context.CurrentTransitions.GroupBy(edge =>
                string.CompareOrdinal(edge.SourceNodeId, edge.TargetNodeId) <= 0
                    ? (edge.SourceNodeId, edge.TargetNodeId) : (edge.TargetNodeId, edge.SourceNodeId));
            foreach (var group in groups)
            {
                var edges = group.ToArray();
                for (int index = 0; index < edges.Length; index++)
                {
                    var edge = edges[index];
                    var source = Context.GraphAsset.GetNodeById(edge.SourceNodeId);
                    var target = Context.GraphAsset.GetNodeById(edge.TargetNodeId);
                    if (source == null || target == null) continue;
                    float lane = (index - (edges.Length - 1) * 0.5f) * LaneGap;
                    if (string.CompareOrdinal(edge.SourceNodeId, edge.TargetNodeId) > 0) lane = -lane;
                    routes.Add((edge, BuildRoute(source, target, index, lane)));
                }
            }
            return routes;
        }

        private Vector2[] BuildRoute(NodeBase source, NodeBase target, int index, float lane)
        {
            Vector2 from, to, first, second;
            if (source == target)
            {
                Vector2 top = new Vector2(Center(source).x, source.Position.y);
                float half = source.Size.x * 0.25f;
                float reach = 52f + index * LaneGap;
                from = top + new Vector2(-half, 0);
                to = top + new Vector2(half, 0);
                first = from + new Vector2(-reach * 0.5f, -reach);
                second = to + new Vector2(reach * 0.5f, -reach);
            }
            else
            {
                var direction = (Center(target) - Center(source)).normalized;
                var offset = new Vector2(-direction.y, direction.x) * lane;
                from = Boundary(source, Center(target) + offset);
                to = Boundary(target, Center(source) + offset);
                first = Vector2.Lerp(from, to, 1f / 3f) + offset;
                second = Vector2.Lerp(from, to, 2f / 3f) + offset;
            }

            var points = new Vector2[CurveSegments + 1];
            for (int indexOfPoint = 0; indexOfPoint <= CurveSegments; indexOfPoint++)
            {
                float time = (float)indexOfPoint / CurveSegments;
                float inverse = 1f - time;
                points[indexOfPoint] = ContentPosToScreen(inverse * inverse * inverse * from +
                    3f * inverse * inverse * time * first + 3f * inverse * time * time * second + time * time * time * to);
            }
            return points;
        }

        private static Vector2 Center(NodeBase node) => node.Position + node.Size * 0.5f;

        private static Vector2 Boundary(NodeBase node, Vector2 toward)
        {
            var center = Center(node);
            var delta = toward - center;
            if (delta == Vector2.zero) return center;
            float scaleX = delta.x == 0 ? float.MaxValue : node.Size.x * 0.5f / Mathf.Abs(delta.x);
            float scaleY = delta.y == 0 ? float.MaxValue : node.Size.y * 0.5f / Mathf.Abs(delta.y);
            return center + delta * Mathf.Min(scaleX, scaleY);
        }

        private void DrawPath(Vector2[] points, Color color)
        {
            var vertices = Array.ConvertAll(points, point => (Vector3)point);
            var tip = points[points.Length - 1];
            var direction = (tip - points[points.Length - 2]).normalized;
            var arrow = direction * Mathf.Clamp(12 * Context.ZoomFactor, 6, 15);
            var wing = new Vector2(-arrow.y, arrow.x) * 0.5f;
            Handles.BeginGUI();
            var previous = Handles.color;
            Handles.color = color;
            Handles.DrawAAPolyLine(2f, vertices);
            Handles.DrawAAConvexPolygon(tip, tip - arrow + wing, tip - arrow - wing);
            Handles.color = previous;
            Handles.EndGUI();
        }

        private void DrawLabel(TransitionEdge edge, Vector2 anchor, Rect[] nodeRects, bool selected)
        {
            string legacy = DescribeLegacyConditions(edge, compact: true);
            string next = DescribeNextBindings(edge, compact: true);
            if (!selected && legacy.Length == 0 && next.Length == 0) return;

            _labelStyle ??= new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Clip,
                fontStyle = FontStyle.Bold,
                normal = { textColor = Color.white }
            };
            string text = string.Join(" · ", new[] { next, legacy }.Where(value => value.Length > 0));
            if (text.Length == 0) text = "无触发或条件配置";
            string tooltip = $"Next：{DescribeNextBindings(edge, compact: false)}\n旧图：{DescribeLegacyConditions(edge, compact: false)}";
            const float height = 18f;
            float width = Mathf.Min(180f, _labelStyle.CalcSize(new GUIContent(text)).x + 12f);
            var rect = new Rect(anchor.x - width * 0.5f, anchor.y - height * 0.5f, width, height);
            if (!ViewBounds.Overlaps(rect) || (!selected &&
                (_labels.Any(label => label.rect.Overlaps(rect)) || nodeRects.Any(node => node.Overlaps(rect))))) return;

            if (_labelStyle.CalcSize(new GUIContent(text)).x > width - 8f)
            {
                int minimum = 0;
                int maximum = text.Length;
                while (minimum < maximum)
                {
                    int length = (minimum + maximum + 1) / 2;
                    if (_labelStyle.CalcSize(new GUIContent(text.Substring(0, length) + "…")).x <= width - 8f)
                        minimum = length;
                    else maximum = length - 1;
                }
                text = text.Substring(0, minimum) + "…";
            }
            Color background = selected ? new Color(0.12f, 0.33f, 0.48f) : next.Length > 0
                ? new Color(0.31f, 0.22f, 0.43f) : new Color(0.13f, 0.26f, 0.26f);
            EditorGUI.DrawRect(rect, background);
            GUI.Label(rect, new GUIContent(text, tooltip), _labelStyle);
            _labels.Add((edge, rect));
        }

        internal static string DescribeNextBindings(TransitionEdge edge, bool compact)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(edge.NextTriggerId)) parts.Add("Next 触发：" + edge.NextTriggerId);
            if (!compact || parts.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(edge.NextConditionKey)) parts.Add("Next 条件：" + edge.NextConditionKey);
                if (!compact && !string.IsNullOrWhiteSpace(edge.NextActionKey)) parts.Add("Next 动作：" + edge.NextActionKey);
            }
            if (!compact && edge.NextMinimumActiveDurationRaw != 0) parts.Add("最短持续时间 raw：" + edge.NextMinimumActiveDurationRaw);
            return !compact && parts.Count == 0 ? "未配置绑定" : string.Join(" · ", parts);
        }

        internal static string DescribeLegacyConditions(TransitionEdge edge, bool compact)
        {
            var conditions = edge.Conditions;
            if (conditions == null || conditions.Count == 0) return compact ? string.Empty : "无条件";
            string first = InspectorPanel.GetConditionDescription(conditions[0]);
            if (conditions.Count == 1) return first;
            string logic = edge.UseAndLogic ? "AND" : "OR";
            return compact ? $"{first} {logic} +{conditions.Count - 1}" :
                string.Join(" " + logic + " ", conditions.Select(InspectorPanel.GetConditionDescription));
        }
    }
}
