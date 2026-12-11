using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Demo.Moba.Share.Config;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaSkillFlowWorkbench
    {
        internal sealed class InlineRulerDrag
        {
            private readonly (int Time, int Effect, int Mode, bool Abort, string Tag)[] _points;
            private readonly int _duration;
            private readonly int _recovery;
            private readonly float _anchor;
            private readonly float _width;
            private bool _moved;

            internal int Index { get; }
            internal int OriginalTime => _points[Index].Time;
            internal int OriginalEffect => _points[Index].Effect;
            internal int PreviewTime { get; private set; }

            internal static InlineRulerDrag Begin(SerializedProperty timeline, int index, float anchor, float width)
            {
                if (timeline == null || width <= 0f || float.IsNaN(width) || float.IsInfinity(width)) return null;
                var events = EventsOf(timeline);
                var duration = ReadDuration(timeline);
                var recovery = ReadRecovery(timeline);
                if (duration <= 0 || InlinePointLimit(duration, recovery) <= 0 || index < 0 || index >= events.arraySize) return null;
                var points = new (int, int, int, bool, string)[events.arraySize];
                for (var pointIndex = 0; pointIndex < points.Length; pointIndex++) points[pointIndex] = ReadPoint(events, pointIndex);
                if (points[index].Item1 < 0 || points[index].Item1 > duration) return null;
                return new InlineRulerDrag(index, anchor, width, duration, recovery, points);
            }

            private InlineRulerDrag(int index, float anchor, float width, int duration, int recovery,
                (int, int, int, bool, string)[] points)
            {
                (Index, _anchor, _width, _duration, _recovery, _points) = (index, anchor, width, duration, recovery, points);
                PreviewTime = OriginalTime;
            }

            internal void Move(float pointerX)
            {
                var delta = (double)pointerX - _anchor;
                if (double.IsNaN(delta) || double.IsInfinity(delta) || (!_moved && Math.Abs(delta) < 2d)) return;
                _moved = true;
                var time = Math.Round(OriginalTime + delta * _duration / _width, MidpointRounding.AwayFromZero);
                PreviewTime = (int)Math.Max(0d, Math.Min(InlinePointLimit(_duration, _recovery), time));
            }

            internal bool Commit(SerializedProperty timeline)
            {
                if (timeline == null || OriginalTime == PreviewTime || ReadDuration(timeline) != _duration ||
                    ReadRecovery(timeline) != _recovery) return false;
                var events = EventsOf(timeline);
                if (events.arraySize != _points.Length) return false;
                for (var pointIndex = 0; pointIndex < _points.Length; pointIndex++)
                    if (ReadPoint(events, pointIndex) != _points[pointIndex]) return false;

                if (!SetInlinePointTime(events, Index, PreviewTime, InlinePointLimit(_duration, _recovery))) return false;
                Undo.IncrementCurrentGroup();
                Undo.SetCurrentGroupName("移动技能时间轴打点");
                return timeline.serializedObject.ApplyModifiedProperties();
            }

            private static (int, int, int, bool, string) ReadPoint(SerializedProperty events, int index)
            {
                var point = events.GetArrayElementAtIndex(index);
                return (InlinePointTime(point).intValue,
                    point.FindPropertyRelative(nameof(SkillTimelineEventDTO.EffectId)).intValue,
                    point.FindPropertyRelative(nameof(SkillTimelineEventDTO.ExecuteMode)).intValue,
                    point.FindPropertyRelative(nameof(SkillTimelineEventDTO.AbortOnFailure)).boolValue,
                    point.FindPropertyRelative(nameof(SkillTimelineEventDTO.EventTag)).stringValue);
            }
        }

        private static SerializedProperty EventsOf(SerializedProperty timeline) =>
            timeline.FindPropertyRelative(nameof(SkillTimelinePhaseDTO.Events));

        private static int ReadDuration(SerializedProperty timeline) =>
            timeline.FindPropertyRelative(nameof(SkillTimelinePhaseDTO.DurationMs)).intValue;

        private static int ReadRecovery(SerializedProperty timeline) =>
            timeline.FindPropertyRelative(nameof(SkillTimelinePhaseDTO.RecoveryStartMs)).intValue;

        private sealed class InlineTimelineRuler : VisualElement
        {
            private const float MarkerWidth = 12f;
            private const float LaneHeight = 15f;
            private readonly VisualElement _track = new VisualElement();
            private readonly Label _preview = new Label();
            private readonly Label _end = new Label();
            private readonly List<(int Index, int Time, VisualElement View)> _markers = new();
            private readonly Func<SerializedProperty> _resolveTimeline;
            private readonly Func<bool> _canEdit;
            private readonly Action _onCommit;
            private InlineRulerDrag _drag;
            private int _pointerId;
            private int _duration;

            internal InlineTimelineRuler(Func<SerializedProperty> resolveTimeline, Func<bool> canEdit, Action onCommit)
            {
                _resolveTimeline = resolveTimeline;
                _canEdit = canEdit;
                _onCommit = onCommit;
                focusable = true;
                style.marginBottom = 4;
                var captions = Row();
                captions.style.justifyContent = Justify.SpaceBetween;
                captions.Add(LabelText("0 ms"));
                _preview.style.unityTextAlign = TextAnchor.MiddleCenter;
                captions.Add(_preview);
                captions.Add(_end);
                Add(captions);
                _track.style.backgroundColor = InsetColor;
                _track.style.minHeight = LaneHeight + 4;
                Add(_track);
                _track.RegisterCallback<GeometryChangedEvent>(evt =>
                {
                    if (Mathf.Approximately(evt.oldRect.width, evt.newRect.width)) return;
                    CancelDrag();
                    LayoutMarkers();
                });
                RegisterCallback<PointerMoveEvent>(Move);
                RegisterCallback<PointerUpEvent>(Complete);
                RegisterCallback<PointerCancelEvent>(evt => { if (evt.pointerId == _pointerId) CancelDrag(); });
                RegisterCallback<PointerCaptureOutEvent>(evt => { if (evt.pointerId == _pointerId) CancelDrag(); });
                RegisterCallback<BlurEvent>(_ => CancelDrag());
                RegisterCallback<DetachFromPanelEvent>(_ => CancelDrag());
                RegisterCallback<KeyDownEvent>(evt =>
                {
                    if (_drag == null || evt.keyCode != KeyCode.Escape) return;
                    CancelDrag();
                    evt.StopImmediatePropagation();
                });
            }

            internal void ScheduleRefresh() => schedule.Execute(Refresh);

            internal void Refresh()
            {
                CancelDrag();
                _track.Clear();
                _markers.Clear();
                var timeline = _resolveTimeline();
                style.display = timeline == null ? DisplayStyle.None : DisplayStyle.Flex;
                if (timeline == null) return;
                _duration = ReadDuration(timeline);
                _end.text = $"{_duration} ms";
                var events = EventsOf(timeline);
                var canDrag = _canEdit() && InlinePointLimit(_duration, ReadRecovery(timeline)) > 0;
                for (var index = 0; _duration > 0 && index < events.arraySize; index++)
                {
                    var point = events.GetArrayElementAtIndex(index);
                    var time = InlinePointTime(point).intValue;
                    if (time < 0 || time > _duration) continue;
                    var effect = point.FindPropertyRelative(nameof(SkillTimelineEventDTO.EffectId)).intValue;
                    var marker = new VisualElement
                    {
                        tooltip = $"打点 {index + 1} · {time} ms · Trigger #{effect}",
                        style = { position = Position.Absolute, width = MarkerWidth, height = LaneHeight - 3,
                            borderTopLeftRadius = 3, borderTopRightRadius = 3, borderBottomLeftRadius = 3, borderBottomRightRadius = 3,
                            backgroundColor = StageAccent(SkillPhaseType.Timeline) }
                    };
                    var capturedIndex = index;
                    if (canDrag) marker.RegisterCallback<PointerDownEvent>(evt => Begin(evt, capturedIndex, time, effect));
                    _markers.Add((index, time, marker));
                    _track.Add(marker);
                }
                _preview.text = canDrag && _markers.Count > 0 ? "拖动打点 · Esc 取消" : string.Empty;
                LayoutMarkers();
            }

            private float TravelWidth => _track.contentRect.width - MarkerWidth;

            private void LayoutMarkers()
            {
                if (!(TravelWidth > 0f)) return;
                var laneEnds = new List<float>();
                foreach (var marker in _markers.OrderBy(marker => marker.Time))
                {
                    var position = PositionOf(marker.Time);
                    var lane = laneEnds.FindIndex(end => end <= position);
                    if (lane < 0) { lane = laneEnds.Count; laneEnds.Add(0f); }
                    laneEnds[lane] = position + MarkerWidth + 2f;
                    marker.View.style.left = position;
                    marker.View.style.top = 2 + LaneHeight * lane;
                }
                _track.style.height = 4f + Math.Max(1, laneEnds.Count) * LaneHeight;
            }

            private float PositionOf(int time) => (float)((double)time / _duration * TravelWidth);

            private void Begin(PointerDownEvent evt, int index, int shownTime, int shownEffect)
            {
                if (evt.button != 0 || _drag != null || !_canEdit()) return;
                var timeline = _resolveTimeline();
                var drag = timeline != null && ReadDuration(timeline) == _duration
                    ? InlineRulerDrag.Begin(timeline, index, evt.position.x, TravelWidth)
                    : null;
                if (drag == null || drag.OriginalTime != shownTime || drag.OriginalEffect != shownEffect)
                {
                    ScheduleRefresh();
                    return;
                }
                Focus();
                _drag = drag;
                _pointerId = evt.pointerId;
                this.CapturePointer(_pointerId);
                var marker = _markers.Find(point => point.Index == index).View;
                marker.BringToFront();
                marker.style.backgroundColor = EditorGUIUtility.isProSkin ? Color.white : new Color(.18f, .25f, .35f);
                Preview(evt.position.x);
                evt.StopImmediatePropagation();
            }

            private void Preview(float pointerX)
            {
                _drag.Move(pointerX);
                _markers.Find(point => point.Index == _drag.Index).View.style.left = PositionOf(_drag.PreviewTime);
                _preview.text = $"打点 {_drag.Index + 1} · {_drag.PreviewTime} ms";
            }

            private void Move(PointerMoveEvent evt)
            {
                if (_drag == null || evt.pointerId != _pointerId || !this.HasPointerCapture(_pointerId)) return;
                Preview(evt.position.x);
                evt.StopImmediatePropagation();
            }

            private void Complete(PointerUpEvent evt)
            {
                if (_drag == null || evt.pointerId != _pointerId || evt.button != 0) return;
                var finished = _drag;
                finished.Move(evt.position.x);
                CancelDrag();
                if (_canEdit() && finished.Commit(_resolveTimeline())) _onCommit();
                Refresh();
                evt.StopImmediatePropagation();
            }

            private void CancelDrag()
            {
                if (_drag == null) return;
                var marker = _markers.Find(point => point.Index == _drag.Index).View;
                marker.style.backgroundColor = StageAccent(SkillPhaseType.Timeline);
                _drag = null;
                if (this.HasPointerCapture(_pointerId)) this.ReleasePointer(_pointerId);
                _preview.text = "拖动打点 · Esc 取消";
                LayoutMarkers();
            }
        }
    }
}
