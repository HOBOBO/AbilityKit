using UnityEditor;
using UnityEngine;

namespace AbilityKit.HFSM.Editor.RuntimeMonitor
{
    /// <summary>
    /// 定义编辑和运行时观察共用的分层连线几何，包含平行边的独立路线。
    /// </summary>
    internal static class ScopeCanvasGeometry
    {
        internal static Vector2 RouteHandle(RuntimeScopeLayout layout, RuntimeScopeView view, RuntimeScopeLayout.EdgeKey key)
        {
            if (view.TryGetBend(key, out var bend)) return view.ToScreen(bend);
            var (source, target) = EdgeRects(layout, view, key);
            var curve = RoutedCurve(layout, view, key, source, target);
            return Midpoint(curve);
        }

        private static (Rect Source, Rect Target) EdgeRects(RuntimeScopeLayout layout, RuntimeScopeView view, RuntimeScopeLayout.EdgeKey key) =>
            (view.ToScreen(key.SourceKind == RuntimeScopeLayout.Endpoint.Any ? layout.Any.Value : view.NodeRect(layout, key.Source)),
             view.ToScreen(key.TargetKind == RuntimeScopeLayout.Endpoint.Exit ? layout.Exit.Value : view.NodeRect(layout, key.Target)));

        private static bool IsSelfLoop(RuntimeScopeLayout.EdgeKey key) =>
            key.SourceKind == RuntimeScopeLayout.Endpoint.State && key.TargetKind == RuntimeScopeLayout.Endpoint.State && key.Source == key.Target;

        private static Vector2 Midpoint((Vector2 Start, Vector2 End, Vector2 ControlFrom, Vector2 ControlTo) curve) =>
            (curve.Start + curve.ControlFrom * 3f + curve.ControlTo * 3f + curve.End) / 8f;

        private static Vector2 BoundaryToward(Rect rect, Vector2 bend, Vector2 fallback)
        {
            if (rect.Contains(bend)) return fallback;
            var direction = bend - rect.center;
            return rect.center + direction / Mathf.Max(Mathf.Abs(direction.x) / (rect.width * 0.5f), Mathf.Abs(direction.y) / (rect.height * 0.5f));
        }

        private static (Vector2 Start, Vector2 End, Vector2 ControlFrom, Vector2 ControlTo) AutoCurve(Rect source, Rect target, float zoom, bool selfLoop)
        {
            var delta = target.center - source.center;
            var gap = Mathf.Max(18f * zoom, Mathf.Min(92f * zoom, delta.magnitude * 0.39f));
            if (selfLoop)
            {
                var start = new Vector2(source.center.x + source.width * 0.2f, source.yMin);
                var end = new Vector2(source.xMax, source.center.y - source.height * 0.12f);
                return (start, end, start + new Vector2(0, -40 * zoom), end + new Vector2(63 * zoom, -34 * zoom));
            }
            if (Mathf.Abs(delta.x) >= Mathf.Abs(delta.y) * 0.55f)
            {
                float direction = delta.x >= 0 ? 1 : -1;
                var tangent = new Vector2(direction * gap, 0);
                var start = new Vector2(direction > 0 ? source.xMax : source.xMin, source.center.y - direction * 8 * zoom);
                var end = new Vector2(direction > 0 ? target.xMin : target.xMax, target.center.y - direction * 8 * zoom);
                return (start, end, start + tangent, end - tangent);
            }
            else
            {
                float direction = delta.y >= 0 ? 1 : -1;
                var tangent = new Vector2(0, direction * gap);
                var start = new Vector2(source.center.x + direction * 8 * zoom, direction > 0 ? source.yMax : source.yMin);
                var end = new Vector2(target.center.x + direction * 8 * zoom, direction > 0 ? target.yMin : target.yMax);
                return (start, end, start + tangent, end - tangent);
            }
        }

        private static (Vector2 Start, Vector2 End, Vector2 ControlFrom, Vector2 ControlTo) RoutedCurve(
            RuntimeScopeLayout layout, RuntimeScopeView view, RuntimeScopeLayout.EdgeKey key, Rect source, Rect target)
        {
            var curve = AutoCurve(source, target, view.Zoom, IsSelfLoop(key));
            if (!layout.Lanes.TryGetValue(key, out float lane) || lane == 0f) return curve;
            var delta = target.center - source.center;
            var normal = delta.sqrMagnitude > 1f ? Vector2.Perpendicular(delta).normalized : Vector2.up;
            var lift = normal * (lane * 52f * view.Zoom);
            return (curve.Start, curve.End, curve.ControlFrom + lift, curve.ControlTo + lift);
        }

        internal static Vector2 DrawEdge(RuntimeScopeLayout layout, RuntimeScopeView view, RuntimeScopeLayout.EdgeKey key,
            Color color, float width)
        {
            var (source, target) = EdgeRects(layout, view, key);
            bool selfLoop = IsSelfLoop(key);
            var curve = RoutedCurve(layout, view, key, source, target);
            var end = curve.End;
            Vector2 beforeEnd, mid;
            if (view.TryGetBend(key, out var bend))
            {
                mid = beforeEnd = view.ToScreen(bend);
                var start = selfLoop ? curve.Start : BoundaryToward(source, mid, curve.Start);
                if (!selfLoop) end = BoundaryToward(target, mid, end);
                using (new Handles.DrawingScope(color)) Handles.DrawAAPolyLine(width, start, mid, end);
            }
            else
            {
                Handles.DrawBezier(curve.Start, end, curve.ControlFrom, curve.ControlTo, color, null, width);
                mid = Midpoint(curve);
                beforeEnd = curve.ControlTo;
            }
            var arrow = (end - beforeEnd).normalized * Mathf.Clamp(9 * view.Zoom, 4, 13);
            var side = new Vector2(-arrow.y, arrow.x) * 0.48f;
            using (new Handles.DrawingScope(color))
            {
                Handles.DrawLine(end, end - arrow + side);
                Handles.DrawLine(end, end - arrow - side);
            }
            return mid;
        }

        internal static float DistanceToEdge(RuntimeScopeLayout layout, RuntimeScopeView view, RuntimeScopeLayout.EdgeKey key, Vector2 point)
        {
            var (source, target) = EdgeRects(layout, view, key);
            var curve = RoutedCurve(layout, view, key, source, target);
            if (!view.TryGetBend(key, out var bend))
                return HandleUtility.DistancePointBezier(point, curve.Start, curve.End, curve.ControlFrom, curve.ControlTo);
            var mid = view.ToScreen(bend);
            bool selfLoop = IsSelfLoop(key);
            var start = selfLoop ? curve.Start : BoundaryToward(source, mid, curve.Start);
            var end = selfLoop ? curve.End : BoundaryToward(target, mid, curve.End);
            return Mathf.Min(DistanceToSegment(point, start, mid), DistanceToSegment(point, mid, end));
        }

        private static float DistanceToSegment(Vector2 point, Vector2 start, Vector2 end)
        {
            var direction = end - start;
            float fraction = direction.sqrMagnitude > 0f
                ? Mathf.Clamp01(Vector2.Dot(point - start, direction) / direction.sqrMagnitude) : 0f;
            return Vector2.Distance(point, start + fraction * direction);
        }
    }
}
