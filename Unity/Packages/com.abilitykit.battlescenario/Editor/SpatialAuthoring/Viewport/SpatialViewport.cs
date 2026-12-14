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
    /// 3D 编辑视口。拖动只移动预览，抬手才提交一个草稿修改。
    /// </summary>
    internal sealed class SpatialViewport : IDisposable
    {
        private static readonly int GestureHint = "BattleScenarioSpatialGesture".GetHashCode();
        private readonly SpatialPreviewStage _stage = new SpatialPreviewStage();
        private Vector3 _pivot;
        private float _extent = 8f, _yaw = 28f, _pitch = 52f;
        private bool _frameRequested = true;
        private Gesture? _gesture;
        private enum DragMode { Pan, Orbit, Move, Size, AimPoint, AimDirection, AimTarget }

        private sealed class Gesture
        {
            internal DragMode Mode;
            internal int Control, Button;
            internal BattleBlock? Block;
            internal Vector2 StartMouse;
            internal Vector3 Start, Original, Value;
            internal bool HasValue;
            internal SpatialMoveAxis Axis;
            internal Vector2 AxisProjection;
        }

        internal Vector3 NewObjectPosition => new Vector3(_pivot.x, 0, _pivot.z);

        internal void Frame(SpatialDraft draft, BattleBlock? selected = null)
        {
            var points = draft.Items.Where(item => selected == null || ReferenceEquals(item.Block, selected))
                .Where(item => item.Position is { } point && SpatialDraft.Finite(point)).ToArray();
            if (points.Length == 0)
            {
                _pivot = Vector3.zero;
                _extent = 8f;
            }
            else
            {
                var bounds = new Bounds(points[0].Position.GetValueOrDefault(), Vector3.zero);
                foreach (var item in points) bounds.Encapsulate(new Bounds(item.Position.GetValueOrDefault(), SafeSize(item.Size)));
                _pivot = bounds.center;
                _extent = Mathf.Clamp(Mathf.Max(bounds.size.x, bounds.size.z, bounds.size.y) * .72f + 2, 3f, 1500f);
            }
            _frameRequested = false;
        }

        internal void Draw(Rect rect, SpatialDraft draft, bool inputMode, SpatialTool tool, BattleBlock? selected,
            SpatialInput? input, float snap, Action<BattleBlock> select, Action repaint,
            int previewCursor, Func<SpatialInput, int> previewTime, bool nearby, Action<SpatialInput> selectInput, bool readOnly = false)
        {
            if (rect.width < 20 || rect.height < 20) return;
            if (_frameRequested) Frame(draft);
            var camera = _stage.Camera;
            CameraPose(rect, camera);
            var current = Event.current;
            if (inputMode && _gesture == null && GUIUtility.hotControl == 0 && current.type == EventType.MouseDown &&
                current.button == 0 && !current.alt && rect.Contains(current.mousePosition) &&
                SpatialPlanOverlay.Pick(PlanMarkers(LayoutObjectLabels(rect, draft, selected).Select(label => label.Bounds)),
                    current.mousePosition) is { } pickedInput)
            {
                GUI.FocusControl(null);
                selectInput(pickedInput);
                current.Use();
                repaint();
            }
            Handle(rect, draft, inputMode, tool, selected, input, snap, select, repaint, readOnly);
            if (Event.current.type != EventType.Repaint) return;
            CameraPose(rect, camera);
            _stage.Render(rect, () => DrawGeometry(draft, selected, inputMode));
            var labels = LayoutObjectLabels(rect, draft, selected).ToArray();
            DrawObjectLabels(labels);
            if (inputMode) SpatialPlanOverlay.Draw(PlanMarkers(labels.Select(label => label.Bounds)));
            if (!readOnly && !inputMode && tool == SpatialTool.Move && MoveHandleItem(draft, selected) is { } item && PreviewPosition(item) is { } point)
                MoveHandle(rect, point).Draw(rect, _gesture?.Axis ?? SpatialMoveAxis.Free);

            SpatialPlanOverlay.Marker[] PlanMarkers(IEnumerable<Rect> reservedLabels)
            {
                var entries = SpatialPlanPreview.Build(draft, previewCursor, input, previewTime, nearby,
                    input == null ? null : GestureValue(input.Block, DragMode.AimPoint),
                    input == null ? null : GestureValue(input.Block, DragMode.AimDirection));
                return SpatialPlanOverlay.Layout(rect, entries, world => Project(rect, world), Mathf.Clamp(_extent * .45f, 2f, 10f),
                    label => EditorStyles.whiteMiniLabel.CalcSize(new GUIContent(label)).x, reservedLabels);
            }
        }

        private void CameraPose(Rect rect, Camera camera)
        {
            var rotation = Quaternion.Euler(_pitch, _yaw, 0);
            camera.transform.SetPositionAndRotation(_pivot - rotation * Vector3.forward * (_extent * 4f + 25f), rotation);
            camera.orthographicSize = _extent;
            camera.aspect = rect.width / rect.height;
        }

        private void DrawGeometry(SpatialDraft draft, BattleBlock? selected, bool inputMode)
        {
            var bright = new Color(.22f, .33f, .39f);
            var grid = new Color(.28f, .39f, .43f);
            var spacing = Mathf.Max(1, Mathf.Pow(10, Mathf.Floor(Mathf.Log10(_extent / 6f))));
            var side = spacing * Mathf.Ceil(_extent * 3 / spacing) * 2;
            var origin = new Vector3(Snap(_pivot.x, spacing), 0, Snap(_pivot.z, spacing));
            _stage.Box(origin + Vector3.down * .075f, new Vector3(side, .15f, side), new Color(.17f, .25f, .28f));
            var strip = Mathf.Min(.075f, .015f * spacing);
            for (var offset = -side * .5f; offset <= side * .5f; offset += spacing)
            {
                var color = Mathf.Abs(offset) < spacing * .1f ? grid : bright;
                _stage.Box(origin + new Vector3(offset, .002f, 0), new Vector3(strip, .008f, side), color);
                _stage.Box(origin + new Vector3(0, .002f, offset), new Vector3(side, .008f, strip), color);
            }

            foreach (var item in draft.Items)
            {
                if (!item.IsSupportedShape || PreviewPosition(item) is not { } position || !SpatialDraft.Finite(position)) continue;
                var active = !inputMode && ReferenceEquals(item.Block, selected);
                var size = SafeSize(PreviewSize(item));
                var color = item.IsActor ? item.Color : active ? new Color(.4f, .75f, .88f) : new Color(.55f, .64f, .71f);
                if (item.IsActor)
                {
                    _stage.Sphere(position + Vector3.up * .04f, new Vector3(1.2f, .16f, 1.2f), color * .65f);
                    _stage.Sphere(position + Vector3.up * .61f, new Vector3(.78f, 1.13f, .78f), color);
                    _stage.Sphere(position + Vector3.up * 1.31f, Vector3.one * .62f, color);
                }
                else if (item.IsSphere) _stage.Sphere(position, Vector3.one * Mathf.Max(size.x, size.y, size.z), color);
                else _stage.Box(position, size, color);
            }
        }

        private IEnumerable<(Rect Bounds, GUIContent Content, Color Color)> LayoutObjectLabels(Rect rect, SpatialDraft draft, BattleBlock? selected)
        {
            foreach (var item in draft.Items)
            {
                if (PreviewPosition(item) is not { } position || !SpatialDraft.Finite(position)) continue;
                var point = Project(rect, position + Vector3.up * (item.IsActor ? 1.95f : SafeSize(PreviewSize(item)).y * .5f + .15f));
                if (!rect.Contains(point)) continue;
                var content = new GUIContent(ReferenceEquals(selected, item.Block) ? "◆ " + item.Key : item.Key);
                var width = Mathf.Min(rect.width - 8, EditorStyles.whiteMiniLabel.CalcSize(content).x + 11);
                var bounds = new Rect(Mathf.Clamp(point.x, rect.x + 3, rect.xMax - width - 3),
                    Mathf.Clamp(point.y - 4, rect.y + 3, rect.yMax - 21), width, 18);
                yield return (bounds, content, item.Color);
            }
        }

        private static void DrawObjectLabels(IEnumerable<(Rect Bounds, GUIContent Content, Color Color)> labels)
        {
            foreach (var (label, content, color) in labels)
            {
                EditorGUI.DrawRect(label, new Color(.07f, .12f, .18f, .94f));
                EditorGUI.DrawRect(new Rect(label.x, label.y, 2, label.height), color);
                GUI.Label(new Rect(label.x + 5, label.y, label.width - 6, label.height), content, EditorStyles.whiteMiniLabel);
            }
        }

        private void Handle(Rect rect, SpatialDraft draft, bool inputMode, SpatialTool tool, BattleBlock? selected,
            SpatialInput? input, float snap, Action<BattleBlock> select, Action repaint, bool readOnly)
        {
            var control = GUIUtility.GetControlID(GestureHint, FocusType.Passive, rect);
            var current = Event.current;
            if (_gesture != null && GUIUtility.hotControl != _gesture.Control) _gesture = null;
            if (_gesture is { } gesture)
            {
                if (current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape)
                {
                    Cancel();
                    current.Use();
                    repaint();
                }
                else if (current.type == EventType.MouseDrag)
                {
                    UpdateGesture(gesture, current.mousePosition, current.delta, rect, snap);
                    current.Use();
                    repaint();
                }
                else if (current.type == EventType.MouseUp && current.button == gesture.Button)
                {
                    var item = draft.Items.FirstOrDefault(candidate => ReferenceEquals(candidate.Block, gesture.Block));
                    if (!inputMode && item != null && (gesture.Mode == DragMode.Move || gesture.Mode == DragMode.Size))
                    {
                        UpdateGesture(gesture, current.mousePosition, Vector2.zero, rect, snap);
                        if (gesture.HasValue && gesture.Mode == DragMode.Move) draft.Position(item, gesture.Value);
                        if (gesture.HasValue && gesture.Mode == DragMode.Size) draft.Size(item, gesture.Value);
                    }
                    if (inputMode && input != null && ReferenceEquals(input.Block, gesture.Block))
                    {
                        if (gesture.Mode == DragMode.AimPoint && TryGround(rect, current.mousePosition, gesture.Start.y, out var point))
                            draft.Aim(input, SpatialTool.Point, SnapXZ(point, snap));
                        if (gesture.Mode == DragMode.AimDirection)
                        {
                            UpdateGesture(gesture, current.mousePosition, Vector2.zero, rect, snap);
                            if (gesture.HasValue) draft.Aim(input, SpatialTool.Direction, gesture.Value);
                        }
                        if (gesture.Mode == DragMode.AimTarget && Pick(draft, rect, current.mousePosition, actorsOnly: true) is { } target)
                            draft.Aim(input, SpatialTool.Target, Vector3.zero, target.Key);
                    }
                    Cancel();
                    current.Use();
                    repaint();
                }
                return;
            }

            if (!rect.Contains(current.mousePosition)) return;
            if (current.type == EventType.ScrollWheel)
            {
                _extent = Mathf.Clamp(_extent * Mathf.Pow(1.12f, current.delta.y), 1, 1500);
                current.Use();
                repaint();
                return;
            }

            if (current.type != EventType.MouseDown) return;
            if (current.button == 2 || current.button == 1 || current.alt && current.button == 0)
                Begin(current.button == 2 ? DragMode.Pan : DragMode.Orbit, null, _pivot, _pivot);
            else if (current.button != 0 || readOnly) return;
            else if (inputMode)
            {
                if (input == null || !input.Editable || !input.Supports(tool)) return;
                var spawn = draft.Actor(input.Actor)?.Position;
                if (tool == SpatialTool.Target) Begin(DragMode.AimTarget, input.Block, Vector3.zero, Vector3.zero);
                else if (tool == SpatialTool.Point)
                    Begin(DragMode.AimPoint, input.Block, input.Point ?? spawn ?? Vector3.zero, Vector3.zero);
                else if (tool == SpatialTool.Direction && spawn.HasValue)
                    Begin(DragMode.AimDirection, input.Block, spawn.Value, Vector3.zero);
            }
            else
            {
                if (tool == SpatialTool.Move && MoveHandleItem(draft, selected) is { } handleItem && handleItem.Position is { } position)
                {
                    var handle = MoveHandle(rect, position);
                    var axis = handle.Hit(current.mousePosition, rect);
                    if (axis != SpatialMoveAxis.Free)
                    {
                        Begin(DragMode.Move, handleItem.Block, position, position, axis, handle.Projection(axis));
                        return;
                    }
                }
                var picked = Pick(draft, rect, current.mousePosition, actorsOnly: false);
                if (picked == null) return;
                select(picked.Block);
                if (!picked.Editable || picked.Position is not { } origin || tool == SpatialTool.Size && picked.IsActor)
                {
                    current.Use();
                    repaint();
                    return;
                }
                if (TryGround(rect, current.mousePosition, origin.y, out var anchor))
                    Begin(tool == SpatialTool.Size ? DragMode.Size : DragMode.Move, picked.Block, anchor,
                        tool == SpatialTool.Size ? SafeSize(picked.Size) : origin);
            }

            void Begin(DragMode mode, BattleBlock? block, Vector3 start, Vector3 original,
                SpatialMoveAxis axis = SpatialMoveAxis.Free, Vector2 axisProjection = default)
            {
                _gesture = new Gesture { Mode = mode, Control = control, Button = current.button, Block = block,
                    StartMouse = current.mousePosition, Start = start, Original = original, Axis = axis, AxisProjection = axisProjection };
                GUIUtility.hotControl = control;
                current.Use();
                repaint();
            }
        }

        private void UpdateGesture(Gesture gesture, Vector2 mouse, Vector2 delta, Rect rect, float snap)
        {
            switch (gesture.Mode)
            {
                case DragMode.Pan:
                    var factor = _extent * 2 / rect.height;
                    var horizontal = Quaternion.Euler(0, _yaw, 0);
                    _pivot += (horizontal * Vector3.right * -delta.x + horizontal * Vector3.forward * delta.y) * factor;
                    break;
                case DragMode.Orbit:
                    _yaw += delta.x * .4f;
                    _pitch = Mathf.Clamp(_pitch - delta.y * .4f, 19, 88);
                    break;
                default:
                    gesture.HasValue = false;
                    if (gesture.Mode == DragMode.Move && gesture.Axis != SpatialMoveAxis.Free)
                    {
                        var pointerDelta = mouse - gesture.StartMouse;
                        if (pointerDelta.sqrMagnitude <= 4f) return;
                        gesture.Value = SpatialMoveHandle.Move(gesture.Original, gesture.Axis, pointerDelta, gesture.AxisProjection, snap);
                        gesture.HasValue = SpatialDraft.Finite(gesture.Value) && gesture.Value != gesture.Original;
                        return;
                    }
                    if (!TryGround(rect, mouse, gesture.Start.y, out var hit)) return;
                    var movement = hit - gesture.Start;
                    if (gesture.Mode == DragMode.AimDirection)
                    {
                        gesture.HasValue = movement.sqrMagnitude > .0025f;
                        if (gesture.HasValue) gesture.Value = movement.normalized;
                    }
                    else if (gesture.Mode == DragMode.AimPoint)
                    {
                        gesture.HasValue = true;
                        gesture.Value = SnapXZ(hit, snap);
                    }
                    else if ((gesture.Mode == DragMode.Move || gesture.Mode == DragMode.Size) && (mouse - gesture.StartMouse).sqrMagnitude > 4f)
                    {
                        gesture.HasValue = true;
                        gesture.Value = gesture.Mode == DragMode.Move ? SnapXZ(gesture.Original + movement, snap)
                            : SafeSize(SnapXZ(gesture.Original + movement * 2f, snap));
                    }
                    break;
            }
        }

        private SpatialDraft.Item? Pick(SpatialDraft draft, Rect rect, Vector2 mouse, bool actorsOnly)
        {
            var ray = PointerRay(rect, mouse);
            SpatialDraft.Item? best = null;
            var nearest = float.MaxValue;
            foreach (var item in draft.Items)
            {
                if ((actorsOnly && !item.IsActor) || !item.IsSupportedShape || item.Position is not { } position || !SpatialDraft.Finite(position)) continue;
                var size = SafeSize(item.Size);
                var center = item.IsActor ? position + Vector3.up * size.y * .5f : position;
                if (item.IsSphere) size = Vector3.one * Mathf.Max(size.x, size.y, size.z);
                if (!new Bounds(center, size).IntersectRay(ray, out var distance) || distance >= nearest) continue;
                (best, nearest) = (item, distance);
            }
            return best;
        }

        private Vector2 Project(Rect rect, Vector3 world)
        {
            var point = _stage.Camera.WorldToViewportPoint(world);
            return new Vector2(rect.x + rect.width * point.x, rect.y + rect.height * (1f - point.y));
        }

        private static SpatialDraft.Item? MoveHandleItem(SpatialDraft draft, BattleBlock? selected) => selected == null ? null :
            draft.Items.FirstOrDefault(item => ReferenceEquals(item.Block, selected) && item.IsActor && item.Editable &&
                item.Position is { } position && SpatialDraft.Finite(position));

        private SpatialMoveHandle MoveHandle(Rect rect, Vector3 position)
        {
            var origin = position + Vector3.up * .08f;
            return new SpatialMoveHandle(Project(rect, origin), Project(rect, origin + Vector3.right), Project(rect, origin + Vector3.forward));
        }

        private Ray PointerRay(Rect rect, Vector2 mouse) => _stage.Camera.ViewportPointToRay(
            new Vector3((mouse.x - rect.x) / rect.width, 1f - (mouse.y - rect.y) / rect.height));

        private bool TryGround(Rect rect, Vector2 mouse, float height, out Vector3 value)
        {
            var ray = PointerRay(rect, mouse);
            var plane = new Plane(Vector3.up, new Vector3(0, height, 0));
            value = plane.Raycast(ray, out var distance) ? ray.GetPoint(distance) : default;
            return distance > 0 && SpatialDraft.Finite(value);
        }

        private Vector3? GestureValue(BattleBlock block, DragMode mode) =>
            _gesture is { HasValue: true } gesture && gesture.Mode == mode && ReferenceEquals(gesture.Block, block) ? gesture.Value : null;
        private Vector3? PreviewPosition(SpatialDraft.Item item) => GestureValue(item.Block, DragMode.Move) ?? item.Position;
        internal bool TryPreviewMove(SpatialDraft.Item item, out Vector3 position)
        {
            var preview = GestureValue(item.Block, DragMode.Move);
            position = preview ?? item.Position.GetValueOrDefault();
            return _gesture?.Mode == DragMode.Move && ReferenceEquals(_gesture.Block, item.Block);
        }
        private Vector3 PreviewSize(SpatialDraft.Item item) => GestureValue(item.Block, DragMode.Size) ?? item.Size;
        private static Vector3 SafeSize(Vector3 size) => SpatialDraft.Finite(size) ? Vector3.Max(size, Vector3.one * .05f) : Vector3.one;
        private static Vector3 SnapXZ(Vector3 value, float snap) => new Vector3(Snap(value.x, snap), value.y, Snap(value.z, snap));
        private static float Snap(float value, float snap) => snap > 0 ? Mathf.Round(value / snap) * snap : value;

        internal void Cancel()
        {
            if (_gesture != null && GUIUtility.hotControl == _gesture.Control) GUIUtility.hotControl = 0;
            _gesture = null;
        }

        /// <summary>
        /// 取消未提交的编辑并关闭预览。
        /// </summary>
        public void Dispose()
        {
            Cancel();
            _stage.Dispose();
        }
    }
}
#endif
