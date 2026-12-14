#if UNITY_EDITOR
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 把计划输入投影为标记和可点击标签；布局与命中使用同一批矩形。
    /// </summary>
    internal sealed class SpatialPlanOverlay
    {
        private const float BadgeHeight = 18f, Gap = 3f;

        internal sealed class Marker
        {
            internal readonly SpatialPlanPreview.Entry Entry;
            internal readonly Vector2? Origin, Point, Direction, Target;
            internal readonly Rect? Badge;

            internal Marker(SpatialPlanPreview.Entry entry, Vector2? origin, Vector2? point, Vector2? direction, Vector2? target, Rect? badge) =>
                (Entry, Origin, Point, Direction, Target, Badge) = (entry, origin, point, direction, target, badge);
        }

        internal static Marker[] Layout(Rect viewport, IReadOnlyList<SpatialPlanPreview.Entry> entries,
            Func<Vector3, Vector2> project, float directionLength, Func<string, float> labelWidth, IEnumerable<Rect>? reservedLabels = null)
        {
            var occupied = reservedLabels?.ToList() ?? new List<Rect>();
            var markers = new List<Marker>(entries.Count);
            foreach (var entry in entries)
            {
                var origin = OnScreen(entry.Origin);
                var point = OnScreen(entry.Point);
                var direction = entry.Origin is { } start && entry.Direction is { } vector ? OnScreen(start + vector * directionLength) : null;
                var target = OnScreen(entry.Target);
                var maxWidth = Mathf.Max(0, viewport.width - Gap * 3) * .5f;
                var width = Mathf.Min(labelWidth(Title(entry)) + 13f, maxWidth);
                var preferred = point ?? target ?? direction ?? origin;
                var badge = PlaceBadge(viewport, width, preferred, occupied);
                if (badge.HasValue) occupied.Add(badge.Value);
                markers.Add(new Marker(entry, origin, point, direction, target, badge));
            }
            return markers.ToArray();

            Vector2? OnScreen(Vector3? position)
            {
                if (position is not { } value || !SpatialDraft.Finite(value)) return null;
                var screen = project(value);
                return viewport.Contains(screen) ? screen : null;
            }
        }

        internal static SpatialInput? Pick(IReadOnlyList<Marker> markers, Vector2 mouse) =>
            markers.FirstOrDefault(marker => marker.Badge is { } badge && badge.Contains(mouse))?.Entry.Input;

        private static Rect? PlaceBadge(Rect viewport, float width, Vector2? preferred, List<Rect> occupied)
        {
            if (width < 16f || viewport.height < BadgeHeight + Gap * 2f) return null;
            var minX = viewport.xMin + Gap;
            var maxX = viewport.xMax - Gap - width;
            var minY = viewport.yMin + Gap;
            var maxY = viewport.yMax - Gap - BadgeHeight;
            if (preferred is { } point)
            {
                if (Try(point.x + 8f, point.y - BadgeHeight - 4f) is { } above) return above;
                if (Try(point.x + 8f, point.y + 5f) is { } below) return below;
                if (Try(point.x - width - 8f, point.y - BadgeHeight - 4f) is { } left) return left;
            }
            for (var row = minY; row <= maxY; row += BadgeHeight + Gap)
            {
                if (Try(minX, row) is { } left) return left;
                if (Try(maxX, row) is { } right) return right;
            }
            return null;

            Rect? Try(float x, float y)
            {
                var candidate = new Rect(Mathf.Clamp(x, minX, maxX), Mathf.Clamp(y, minY, maxY), width, BadgeHeight);
                return occupied.Any(previous => previous.Overlaps(candidate)) ? (Rect?)null : candidate;
            }
        }

        internal static void Draw(IReadOnlyList<Marker> markers)
        {
            Handles.BeginGUI();
            try
            {
                foreach (var marker in markers.Reverse())
                {
                    if (marker.Point is { } point) DrawEndpoint(marker, point, new Color(.37f, .87f, 1), target: false);
                    if (marker.Target is { } target) DrawEndpoint(marker, target, new Color(1f, .7f, .42f), target: true);
                    if (marker.Direction is { } tip && marker.Origin is { } from) DrawDirection(marker, from, tip);
                    if (marker.Entry.StopsMove && marker.Origin is { } stop)
                        using (new Handles.DrawingScope(ColorFor(marker, new Color(.65f, 1f, .75f))))
                            Handles.DrawWireDisc(stop, Vector3.forward, 6f);
                }
            }
            finally { Handles.EndGUI(); }

            foreach (var marker in markers)
            {
                if (marker.Badge is not { } badge) continue;
                var tint = marker.Entry.HasWarning ? new Color(1f, .72f, .38f) : new Color(.48f, .84f, .95f);
                var background = marker.Entry.Selected ? new Color(.09f, .24f, .30f, .98f) : new Color(.08f, .14f, .20f, .92f);
                EditorGUI.DrawRect(badge, background);
                EditorGUI.DrawRect(new Rect(badge.x, badge.y, marker.Entry.Selected ? 3f : 2f, badge.height), ColorFor(marker, tint));
                var tooltip = marker.Entry.Caption + "\n" + (marker.Entry.Note == null ? "" : marker.Entry.Note + "\n") + "点击定位时间轴 · 仅显示配置，不预测结果";
                GUI.Label(new Rect(badge.x + 6f, badge.y, badge.width - 7f, badge.height),
                    new GUIContent(Title(marker.Entry), tooltip), marker.Entry.Selected ? EditorStyles.whiteMiniLabel : EditorStyles.miniLabel);
                EditorGUIUtility.AddCursorRect(badge, MouseCursor.Link);
            }
        }

        private static string Title(SpatialPlanPreview.Entry entry) => (entry.HasWarning ? "! " : "") + entry.Caption;

        private static Color ColorFor(Marker marker, Color color)
        {
            color.a = marker.Entry.Selected ? 1f : .52f;
            return color;
        }

        private static void DrawEndpoint(Marker marker, Vector2 point, Color color, bool target)
        {
            using var scope = new Handles.DrawingScope(ColorFor(marker, color));
            if (marker.Origin is { } from) Handles.DrawDottedLine(from, point, 4f);
            Handles.DrawWireDisc(point, Vector3.forward, target ? 9f : 6f);
        }

        private static void DrawDirection(Marker marker, Vector2 start, Vector2 tip)
        {
            var delta = tip - start;
            if (delta.sqrMagnitude < 4f) return;
            var direction = delta.normalized;
            var side = new Vector2(-direction.y, direction.x);
            var root = tip - direction * Mathf.Min(9f, delta.magnitude * .5f);
            using var scope = new Handles.DrawingScope(ColorFor(marker, new Color(.64f, 1f, .7f)));
            Handles.DrawAAPolyLine(marker.Entry.Selected ? 2.5f : 1.5f, start, root);
            Handles.DrawAAConvexPolygon(tip, root + side * 4f, root - side * 4f);
        }
    }
}
#endif
