#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    internal enum SpatialMoveAxis { Free, X, Z }

    /// <summary>
    /// 正交视口的轴向手柄：使用屏幕投影进行命中与拖动，不改变其他轴。
    /// </summary>
    internal readonly struct SpatialMoveHandle
    {
        private const float Length = 49f, HitRadius = 7f;
        private readonly Vector2 _origin, _x, _z;

        internal SpatialMoveHandle(Vector2 origin, Vector2 xUnit, Vector2 zUnit) => (_origin, _x, _z) = (origin, xUnit - origin, zUnit - origin);

        internal SpatialMoveAxis Hit(Vector2 pointer, Rect viewport)
        {
            var xDistance = Distance(pointer, _x, viewport);
            var zDistance = Distance(pointer, _z, viewport);
            if (Mathf.Min(xDistance, zDistance) > HitRadius) return SpatialMoveAxis.Free;
            return xDistance <= zDistance ? SpatialMoveAxis.X : SpatialMoveAxis.Z;
        }

        internal Vector2 Projection(SpatialMoveAxis axis) => axis == SpatialMoveAxis.X ? _x : _z;

        internal static Vector3 Move(Vector3 origin, SpatialMoveAxis axis, Vector2 pointerDelta, Vector2 projection, float snap)
        {
            var denominator = projection.sqrMagnitude;
            if (axis == SpatialMoveAxis.Free || denominator < .000001f) return origin;
            var delta = Vector2.Dot(pointerDelta, projection) / denominator;
            if (Mathf.Abs(delta) < .00001f) return origin;
            var value = (axis == SpatialMoveAxis.X ? origin.x : origin.z) + delta;
            if (snap > 0) value = Mathf.Round(value / snap) * snap;
            if (axis == SpatialMoveAxis.X) origin.x = value;
            else origin.z = value;
            return origin;
        }

        internal void Draw(Rect viewport, SpatialMoveAxis active)
        {
            Handles.BeginGUI();
            try
            {
                DrawAxis(viewport, _x, "X", new Color(1f, .42f, .43f), active == SpatialMoveAxis.X);
                DrawAxis(viewport, _z, "Z", new Color(.28f, .71f, 1f), active == SpatialMoveAxis.Z);
            }
            finally { Handles.EndGUI(); }
        }

        private bool Visible(Vector2 projection, Rect viewport) => projection.sqrMagnitude >= .000001f && viewport.Contains(_origin) &&
            viewport.Contains(_origin + projection.normalized * (Length + 16f));

        private float Distance(Vector2 pointer, Vector2 projection, Rect viewport)
        {
            if (!Visible(projection, viewport)) return float.MaxValue;
            var direction = projection.normalized;
            var along = Vector2.Dot(pointer - _origin, direction);
            if (along < 8f || along > Length + HitRadius) return float.MaxValue;
            return Vector2.Distance(pointer, _origin + direction * Mathf.Min(along, Length));
        }

        private void DrawAxis(Rect viewport, Vector2 projection, string axis, Color color, bool active)
        {
            if (!Visible(projection, viewport)) return;
            var direction = projection.normalized;
            var side = new Vector2(-direction.y, direction.x);
            var tip = _origin + direction * Length;
            var basePoint = tip - direction * 10f;
            using (new Handles.DrawingScope(new Color(.07f, .09f, .12f, .96f)))
                Handles.DrawAAPolyLine(6f, _origin, tip);
            using (new Handles.DrawingScope(active ? new Color(1f, .91f, .54f) : color))
            {
                Handles.DrawAAPolyLine(3f, _origin, basePoint);
                Handles.DrawAAConvexPolygon(tip, basePoint + side * 5f, basePoint - side * 5f);
            }
            var label = tip + direction * 8f;
            GUI.Label(new Rect(label.x - 4f, label.y - 8f, 13f, 16f), axis, EditorStyles.whiteMiniLabel);
        }
    }
}
#endif
