using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.ActionSchema;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 技能管线的轻量组合预览：将 ActionEditor 时间点与已发布 Trigger 中的位移摘要
    /// 放到同一条可拖动时间线上。它只做作者侧可视化，不执行战斗逻辑。
    /// </summary>
    internal sealed class MobaSkillFlowCompositePreview : IDisposable
    {
        internal const int SampleRate = 30;
        private const float PreviewAimDistance = 6f;
        private const float PreviewPullDistance = 3f;

        internal enum MotionKind
        {
            Dash,
            Blink,
            Pull,
            Jump,
        }

        internal sealed class MotionSegment
        {
            internal int TriggerId;
            internal int StartMs;
            internal int EndMs;
            internal MotionKind Kind;
            internal float Distance;
            internal bool Approximate;
            internal string Description;
        }

        internal sealed class Snapshot
        {
            internal int DurationMs;
            internal MotionSegment[] Motions = Array.Empty<MotionSegment>();
            internal (int AtMs, int TriggerId, string Name)[] Markers = Array.Empty<(int, int, string)>();
            internal int? CastActionRequestMs;
            internal PresentationSpan[] Presentation = Array.Empty<PresentationSpan>();
        }

        internal readonly struct PresentationSpan
        {
            internal readonly float StartMs, EndMs;
            internal readonly bool Animation;
            internal readonly string Label;
            internal readonly int TemplateId;

            internal PresentationSpan(ClipDto clip)
            {
                StartMs = clip.start * 1000f;
                EndMs = (clip.start + clip.length) * 1000f;
                Animation = clip.type == "AbilityKit.ActionEditorImpl.PlayAnimation";
                var args = clip.args;
                TemplateId = args != null && args.TryGetValue("presentationTemplateId", out var templateId) &&
                    int.TryParse(templateId, out var id) && id > 0 ? id : 0;
                Label = Animation
                    ? args != null && args.TryGetValue("clipKey", out var action) ? action : "动作"
                    : args != null && args.TryGetValue("presentationTemplateId", out var template) ? "特效 #" + template
                    : args != null && args.TryGetValue("resourceKey", out var resource) ? resource : "特效";
            }
        }

        internal enum TrackKind { Presentation, Logic, Motion }

        internal readonly struct TrackItem
        {
            internal readonly TrackKind Kind;
            internal readonly int Index;

            internal TrackItem(TrackKind kind, int index) { Kind = kind; Index = index; }
        }

        private readonly struct TrackLayout
        {
            internal readonly float Left, Right, Top, Width;
            private readonly float _duration;

            internal TrackLayout(Rect bounds, int durationMs)
            {
                Left = bounds.xMin + 58f;
                Right = bounds.xMax - 8f;
                Top = bounds.yMin + 5f;
                Width = Mathf.Max(1f, Right - Left);
                _duration = Mathf.Max(1, durationMs);
            }

            internal float X(float milliseconds) => Left + Width * Mathf.Clamp01(milliseconds / _duration);
            internal float TimeAt(float x) => Mathf.Clamp01((x - Left) / Width) * _duration;
            internal Rect Strip(float startMs, float endMs, float y, float height)
            {
                var start = X(startMs);
                return new Rect(start, y, Mathf.Max(2f, X(endMs) - start), height);
            }

            internal Rect Presentation(PresentationSpan span) => Strip(span.StartMs, span.EndMs, Top + (span.Animation ? 3f : 10f), 5f);
            internal Rect Logic(int atMs) => new Rect(X(atMs) - 2f, Top + 20f, 4f, 14f);
            internal Rect Motion(MotionSegment motion) => Strip(motion.StartMs, motion.EndMs, Top + 39f, 12f);
        }

        internal sealed class Sample
        {
            internal int TimeMs;
            internal float ActorDistance;
            internal MotionSegment[] ActiveMotions = Array.Empty<MotionSegment>();
            internal (int AtMs, int TriggerId, string Name)[] TriggeredMarkers =
                Array.Empty<(int, int, string)>();
        }

        private Snapshot _snapshot;
        private (int Skill, int Flow, string Stage, string Source) _context;
        private int _frame;
        private int _playStartFrame;
        private bool _playing;
        private double _playStartTime;
        private Action _repaint;
        private Vector2 _pressPosition;
        private bool _scrubbing;
        private TrackItem? _selected;
        private MobaSkillFlowPreviewViewport _viewport;
        private string _viewportError;
        private int _modelId;
        private int _skillId;
        private string _presentation;
        private bool _castReference;
        private float _travel;

        internal static Snapshot Build(SkillTimelinePhaseDTO timeline, Func<int, JObject> findTrigger, SkillAssetDto presentation = null)
        {
            var events = (timeline?.Events ?? Array.Empty<SkillTimelineEventDTO>())
                .Where(item => item != null && (item.EffectId > 0 || item.RequestCastAction))
                .OrderBy(item => item.AtMs)
                .ToArray();
            var snapshot = new Snapshot
            {
                DurationMs = Math.Max(0, timeline?.DurationMs ?? 0),
                CastActionRequestMs = events.FirstOrDefault(item => item.RequestCastAction)?.AtMs,
                Presentation = ReadPresentation(presentation),
                Markers = events.Select(item =>
                {
                    if (item.RequestCastAction) return (item.AtMs, 0, "HFSM · 请求施法动作");
                    var rule = findTrigger?.Invoke(item.EffectId);
                    var name = rule?.Value<string>("Name") ?? rule?.Value<string>("name");
                    return (item.AtMs, item.EffectId,
                        string.IsNullOrWhiteSpace(name) ? $"Trigger #{item.EffectId}" : name);
                }).ToArray(),
            };

            var motions = new List<MotionSegment>();
            foreach (var item in events)
            {
                if (item.RequestCastAction) continue;
                var rule = findTrigger?.Invoke(item.EffectId);
                foreach (var action in ActionsOf(rule))
                {
                    if (!TryReadMotion(action, out var kind)) continue;
                    var duration = Mathf.Max(1, Mathf.RoundToInt(ReadNumber(action, "duration_ms") ?? DefaultDuration(kind)));
                    var speed = ReadNumber(action, "speed");
                    var distance = ReadNumber(action, "distance");
                    var moveToAim = ReadBool(action, "move_to_aim_position") == true;
                    var approximate = false;
                    if (!distance.HasValue)
                    {
                        distance = speed.HasValue ? speed.Value * duration / 1000f : null;
                        if (!distance.HasValue && moveToAim)
                        {
                            distance = PreviewAimDistance;
                            approximate = true;
                        }
                    }

                    if (!distance.HasValue)
                    {
                        distance = kind == MotionKind.Pull ? PreviewPullDistance : 0f;
                        approximate = true;
                    }

                    if (kind == MotionKind.Jump) distance = 0f;
                    motions.Add(new MotionSegment
                    {
                        TriggerId = item.EffectId,
                        StartMs = Math.Max(0, item.AtMs),
                        EndMs = Math.Max(item.AtMs + 1, item.AtMs + duration),
                        Kind = kind,
                        Distance = Mathf.Max(0f, distance.Value),
                        Approximate = approximate || kind is MotionKind.Blink or MotionKind.Pull,
                        Description = MotionDescription(kind, duration, distance.Value, approximate),
                    });
                }
            }

            snapshot.Motions = motions.ToArray();
            return snapshot;
        }

        private static PresentationSpan[] ReadPresentation(SkillAssetDto presentation)
        {
            if (presentation?.groups == null) return Array.Empty<PresentationSpan>();
            var spans = new List<PresentationSpan>();
            foreach (var group in presentation.groups)
            {
                if (group == null || !group.active || group.tracks == null) continue;
                foreach (var track in group.tracks)
                {
                    if (track == null || !track.active || track.clips == null) continue;
                    foreach (var clip in track.clips)
                        if (clip != null && clip.length > 0f) spans.Add(new PresentationSpan(clip));
                }
            }
            return spans.ToArray();
        }

        internal int CurrentFrame => _frame;
        internal int CurrentTimeMs => FrameTimeMs(_snapshot, _frame);
        internal bool IsPlaying => _playing;

        internal void SelectTimeline(int skillId, int flowId, string stageId, string source)
        {
            var next = (skillId, flowId, stageId, source);
            if (_context == next) return;
            Dispose();
            _context = next;
        }

        internal void Configure(Snapshot snapshot, int modelId, int skillId, string presentation, bool castReference)
        {
            Suspend();
            _snapshot = snapshot;
            _frame = Mathf.Clamp(_frame, 0, MaxFrame(snapshot));
            _modelId = modelId;
            _skillId = skillId;
            _presentation = presentation;
            _castReference = castReference;
            _travel = DistanceAt(snapshot, snapshot.DurationMs);
        }

        internal void Draw(Action<TrackItem[]> inspect, Action repaint, bool compact = false)
        {
            if (_snapshot == null) return;
            _repaint = repaint;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var sample = SampleAt(_snapshot, _frame);
                if (compact)
                {
                    GUILayout.Label($"阶段局部 · F{_frame}/{MaxFrame(_snapshot)} · {sample.TimeMs} ms", EditorStyles.miniLabel);
                    var frame = EditorGUILayout.IntSlider(_frame, 0, MaxFrame(_snapshot));
                    if (frame != _frame) SeekFrame(frame);
                    DrawSemanticTimeline(_snapshot, sample, inspect);
                    return;
                }
                DrawCombinedViewport(sample);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(_playing ? "暂停" : "播放", GUILayout.Width(56))) TogglePlaying();
                    if (GUILayout.Button("回到起点", GUILayout.Width(68))) SeekFrame(0);
                    if (GUILayout.Button("上一帧", GUILayout.Width(55))) SeekFrame(_frame - 1);
                    if (GUILayout.Button("下一帧", GUILayout.Width(55))) SeekFrame(_frame + 1);
                    GUILayout.FlexibleSpace();
                    GUILayout.Label($"F{_frame} / F{MaxFrame(_snapshot)} · {CurrentTimeMs} ms", EditorStyles.miniLabel);
                }

                var nextFrame = EditorGUILayout.IntSlider("当前预览帧", _frame, 0, MaxFrame(_snapshot));
                if (nextFrame != _frame) SeekFrame(nextFrame);

                DrawSemanticTimeline(_snapshot, sample, inspect);
                GUILayout.Label($"蓝：动作 · 紫：特效 · 点击片段查看来源，拖动定位 · 估算位移 {sample.ActorDistance:0.0} m",
                    EditorStyles.miniLabel);
            }
        }

        private void DrawCombinedViewport(Sample sample)
        {
            var rect = GUILayoutUtility.GetRect(1f, 212f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                try
                {
                    if (_viewportError == null)
                        _viewport ??= new MobaSkillFlowPreviewViewport(_modelId, _skillId, _presentation, _castReference);
                    if (_viewport?.HasActor == true)
                    {
                        _viewport.Sample(_snapshot, sample);
                        _viewport.Draw(rect, _travel);
                    }
                    else DrawTrajectory(rect, _snapshot, sample);
                }
                catch (Exception error)
                {
                    _viewport?.Dispose();
                    _viewport = null;
                    _viewportError = error.Message;
                    DrawTrajectory(rect, _snapshot, sample);
                }
            }
            var pose = _viewport?.Pose ?? "没有可采样的动作";
            GUILayout.Label($"{pose} · 定帧特效 {_viewport?.ActiveEffects ?? 0}", EditorStyles.miniLabel);
            var notice = _viewportError ?? _viewport?.Warnings;
            GUILayout.Label(string.IsNullOrEmpty(notice) ? "位移沿固定朝向估算；不重放粒子运动路径。" : notice,
                EditorStyles.wordWrappedMiniLabel);
        }

        public void Dispose()
        {
            Suspend();
            _context = default;
            _frame = 0;
        }

        internal void Suspend()
        {
            Pause();
            _viewport?.Dispose();
            _viewport = null;
            _viewportError = null;
            _snapshot = null;
            _presentation = null;
            _selected = null;
            _repaint = null;
        }

        internal void Highlight(TrackItem item)
        {
            _selected = item;
            _repaint?.Invoke();
        }

        internal void Pause() => SetPlaying(false);

        internal void SeekTimeMs(int milliseconds) => SeekFrame(Mathf.CeilToInt(milliseconds / 1000f * SampleRate));

        internal void SeekFrame(int frame)
        {
            if (_snapshot == null) return;
            Pause();
            _frame = Mathf.Clamp(frame, 0, MaxFrame(_snapshot));
            _repaint?.Invoke();
        }

        private void TogglePlaying() => SetPlaying(!_playing);

        private void SetPlaying(bool playing)
        {
            if (_playing == playing) return;
            _playing = playing;
            if (_playing)
            {
                if (_frame >= MaxFrame(_snapshot)) _frame = 0;
                _playStartTime = EditorApplication.timeSinceStartup;
                _playStartFrame = _frame;
                EditorApplication.update += UpdatePlaying;
            }
            else EditorApplication.update -= UpdatePlaying;
        }

        private void UpdatePlaying()
        {
            if (!_playing || _snapshot == null)
            {
                SetPlaying(false);
                return;
            }

            var elapsed = EditorApplication.timeSinceStartup - _playStartTime;
            var next = _playStartFrame + (int)(elapsed * SampleRate);
            if (next == _frame) return;
            _frame = next;
            if (_frame >= MaxFrame(_snapshot))
            {
                _frame = MaxFrame(_snapshot);
                SetPlaying(false);
            }
            _repaint?.Invoke();
        }

        internal static Sample SampleAt(Snapshot snapshot, int frame)
        {
            if (snapshot == null) return new Sample();
            var timeMs = FrameTimeMs(snapshot, frame);
            var active = snapshot.Motions.Where(item => timeMs >= item.StartMs && timeMs <= item.EndMs).ToArray();
            return new Sample
            {
                TimeMs = timeMs,
                ActorDistance = DistanceAt(snapshot, timeMs),
                ActiveMotions = active,
                TriggeredMarkers = snapshot.Markers.Where(item => item.AtMs <= timeMs).ToArray(),
            };
        }

        internal static float DistanceAt(Snapshot snapshot, int timeMs)
        {
            var distance = 0f;
            foreach (var motion in snapshot.Motions)
            {
                if (motion.Kind is not (MotionKind.Dash or MotionKind.Blink) || timeMs < motion.StartMs) continue;
                var progress = timeMs >= motion.EndMs || motion.Kind == MotionKind.Blink
                    ? 1f
                    : Mathf.InverseLerp(motion.StartMs, motion.EndMs, timeMs);
                distance += motion.Distance * progress;
            }

            return distance;
        }

        internal static TrackItem[] HitTest(Snapshot snapshot, Rect bounds, Vector2 position)
        {
            if (!bounds.Contains(position)) return Array.Empty<TrackItem>();
            var layout = new TrackLayout(bounds, snapshot.DurationMs);
            var hits = new List<TrackItem>();
            for (var index = 0; index < snapshot.Presentation.Length; index++)
                if (Hit(layout.Presentation(snapshot.Presentation[index]), 2f)) hits.Add(new TrackItem(TrackKind.Presentation, index));
            for (var index = 0; index < snapshot.Markers.Length; index++)
                if (Hit(layout.Logic(snapshot.Markers[index].AtMs), 4f)) hits.Add(new TrackItem(TrackKind.Logic, index));
            for (var index = 0; index < snapshot.Motions.Length; index++)
                if (Hit(layout.Motion(snapshot.Motions[index]), 2f)) hits.Add(new TrackItem(TrackKind.Motion, index));
            return hits.ToArray();

            bool Hit(Rect stripe, float horizontalPadding) => position.y >= stripe.yMin && position.y < stripe.yMax &&
                position.x >= stripe.xMin - horizontalPadding && position.x <= stripe.xMax + horizontalPadding;
        }

        private void DrawSemanticTimeline(Snapshot snapshot, Sample sample, Action<TrackItem[]> inspect)
        {
            var rect = GUILayoutUtility.GetRect(1f, 82f, GUILayout.ExpandWidth(true));
            var layout = new TrackLayout(rect, snapshot.DurationMs);
            var control = GUIUtility.GetControlID(FocusType.Passive, rect);
            var current = Event.current;
            var type = current.GetTypeForControl(control);
            if (type == EventType.MouseDown && current.button == 0 && rect.Contains(current.mousePosition) &&
                current.mousePosition.x >= layout.Left - 5f)
            {
                GUIUtility.hotControl = control;
                _pressPosition = current.mousePosition;
                _scrubbing = false;
            }
            if (GUIUtility.hotControl == control && type is EventType.MouseDown or EventType.MouseDrag or EventType.MouseUp)
            {
                _scrubbing |= (current.mousePosition - _pressPosition).sqrMagnitude > 16f;
                SeekFrame(current.mousePosition.x >= layout.Right ? MaxFrame(snapshot) : ToFrame(Mathf.RoundToInt(layout.TimeAt(current.mousePosition.x))));
                if (type == EventType.MouseUp)
                {
                    GUIUtility.hotControl = 0;
                    if (!_scrubbing)
                    {
                        var hits = HitTest(snapshot, rect, current.mousePosition);
                        _selected = hits.Length > 0 ? hits[0] : (TrackItem?)null;
                        inspect?.Invoke(hits);
                    }
                }
                current.Use();
            }
            if (current.type != EventType.Repaint) return;
            EditorGUI.DrawRect(rect, new Color(0.065f, 0.08f, 0.11f));
            var rowHeight = 18f;
            var rowY = layout.Top;
            var frameX = layout.X(sample.TimeMs);

            void Row(string name, float y, Color color, string label)
            {
                GUI.Label(new Rect(rect.xMin + 5f, y, 52f, rowHeight), name, EditorStyles.miniLabel);
                EditorGUI.DrawRect(new Rect(layout.Left, y + 3f, layout.Width, rowHeight - 6f), new Color(0.16f, 0.19f, 0.23f));
                if (!string.IsNullOrWhiteSpace(label))
                {
                    EditorGUI.DrawRect(new Rect(layout.Left, y + 3f, layout.Width, rowHeight - 6f), color);
                    GUI.Label(new Rect(layout.Left + 5f, y + 1f, layout.Width - 8f, rowHeight), label, EditorStyles.miniLabel);
                }
            }

            Row("演出", rowY, Color.clear, snapshot.Presentation.Length == 0 ? "无已启用的演出片段" : string.Empty);
            for (var index = 0; index < snapshot.Presentation.Length; index++)
            {
                var span = snapshot.Presentation[index];
                var stripe = layout.Presentation(span);
                var color = span.Animation ? new Color(0.37f, 0.66f, 1f) : new Color(0.69f, 0.42f, 0.94f);
                DrawItem(stripe, color, TrackKind.Presentation, index);
                GUI.Label(stripe, new GUIContent(string.Empty, $"{span.StartMs:0.##}–{span.EndMs:0.##} ms · {span.Label}"));
            }
            rowY += rowHeight;
            Row("逻辑", rowY, Color.clear, string.Empty);
            for (var index = 0; index < snapshot.Markers.Length; index++)
            {
                var marker = snapshot.Markers[index];
                DrawItem(layout.Logic(marker.AtMs), marker.AtMs <= sample.TimeMs ? new Color(0.35f, 0.82f, 0.92f) :
                    new Color(0.35f, 0.48f, 0.58f), TrackKind.Logic, index);
            }
            rowY += rowHeight;
            Row("位移", rowY, Color.clear, string.Empty);
            for (var index = 0; index < snapshot.Motions.Length; index++)
            {
                var motion = snapshot.Motions[index];
                var stripe = layout.Motion(motion);
                var color = motion.Approximate ? new Color(0.78f, 0.55f, 0.24f, 0.8f) :
                    new Color(0.25f, 0.72f, 0.42f, 0.85f);
                DrawItem(stripe, color, TrackKind.Motion, index);
                if (stripe.width > 32f)
                    GUI.Label(new Rect(stripe.xMin + 4f, rowY + 1f, stripe.width - 5f, rowHeight), MotionName(motion.Kind), EditorStyles.miniLabel);
            }

            EditorGUI.DrawRect(new Rect(frameX - 1f, rect.yMin, 2f, rect.height), new Color(0.96f, 0.86f, 0.32f));
            GUI.Label(new Rect(Mathf.Min(frameX + 4f, layout.Right - 54f), rect.yMax - 16f, 54f, 14f),
                $"{sample.TimeMs} ms", EditorStyles.miniLabel);

            void DrawItem(Rect stripe, Color color, TrackKind kind, int index)
            {
                if (_selected is TrackItem item && item.Kind == kind && item.Index == index)
                    EditorGUI.DrawRect(new Rect(stripe.x - 1f, stripe.y - 1f, stripe.width + 2f, stripe.height + 2f), Color.white);
                EditorGUI.DrawRect(stripe, color);
            }
        }

        private static void DrawTrajectory(Rect rect, Snapshot snapshot, Sample sample)
        {
            EditorGUI.DrawRect(rect, new Color(0.08f, 0.10f, 0.14f));
            var maxDistance = Mathf.Max(PreviewAimDistance,
                snapshot.Motions.Where(item => item.Kind is MotionKind.Dash or MotionKind.Blink)
                    .Select(item => item.Distance).Sum()) + 1f;
            var scale = Mathf.Min((rect.width - 42f) / (maxDistance * 1.25f), (rect.height - 36f) / (maxDistance * 0.72f));
            var origin = new Vector2(rect.xMin + 28f, rect.center.y + 25f);
            Vector2 Point(float distance) => origin + Vector2.up * (distance * scale);

            Handles.BeginGUI();
            using (new Handles.DrawingScope(new Color(0.28f, 0.34f, 0.42f)))
            {
                Handles.DrawLine(new Vector3(rect.xMin + 10f, origin.y), new Vector3(rect.xMax - 10f, origin.y));
                Handles.DrawLine(new Vector3(origin.x, rect.yMin + 10f), new Vector3(origin.x, rect.yMax - 10f));
            }

            var current = sample.ActorDistance;
            var pathDistance = 0f;
            foreach (var motion in snapshot.Motions)
            {
                if (motion.Kind is MotionKind.Dash or MotionKind.Blink)
                {
                    var startDistance = pathDistance;
                    var end = Point(startDistance + motion.Distance);
                    using (new Handles.DrawingScope(new Color(0.96f, 0.72f, 0.22f, 0.85f)))
                    {
                        Handles.DrawLine(Point(startDistance), end);
                        Handles.DrawWireDisc(end, Vector3.forward, 5f);
                    }
                    pathDistance += motion.Distance;
                }
            }

            var actor = Point(current);
            Handles.color = new Color(0.32f, 0.82f, 1f, 1f);
            Handles.DrawSolidDisc(actor, Vector3.forward, 7f);
            Handles.color = Color.white;
            Handles.Label(origin + new Vector2(8f, 8f), "起点");
            Handles.Label(actor + new Vector2(8f, -12f), current <= 0.01f ? "施法者" : $"施法者 {current:0.0}m");
            if (snapshot.Motions.Any(item => item.Kind == MotionKind.Pull))
            {
                var target = Point(PreviewPullDistance);
                Handles.color = new Color(0.96f, 0.38f, 0.36f, 1f);
                Handles.DrawSolidDisc(target, Vector3.forward, 6f);
                Handles.Label(target + new Vector2(8f, -12f), "目标（预览）");
            }
            Handles.EndGUI();
        }

        private static IEnumerable<JObject> ActionsOf(JObject rule)
        {
            var actions = rule?["Actions"] as JArray ?? rule?["actions"] as JArray;
            return actions?.OfType<JObject>() ?? Enumerable.Empty<JObject>();
        }

        private static bool TryReadMotion(JObject action, out MotionKind kind)
        {
            var type = action?.Value<string>("type") ?? string.Empty;
            if (type == TriggeringConstants.Actions.Dash || IsAction(action, TriggeringConstants.DashId.Value))
            {
                kind = MotionKind.Dash;
                return true;
            }
            if (type == TriggeringConstants.Actions.Blink || IsAction(action, TriggeringConstants.BlinkId.Value))
            {
                kind = MotionKind.Blink;
                return true;
            }
            if (type == TriggeringConstants.Actions.Pull || IsAction(action, TriggeringConstants.PullId.Value))
            {
                kind = MotionKind.Pull;
                return true;
            }
            if (type == TriggeringConstants.Actions.Jump || IsAction(action, TriggeringConstants.JumpId.Value))
            {
                kind = MotionKind.Jump;
                return true;
            }
            kind = default;
            return false;
        }

        private static bool IsAction(JObject action, int id) => action?["ActionId"]?.Value<int>() == id ||
            action?["actionId"]?.Value<int>() == id;

        private static float? ReadNumber(JObject action, string name)
        {
            var value = action?[name] ?? action?[ToPascal(name)];
            if (value == null) value = (action?["Args"] ?? action?["args"])?[name];
            if (value is JObject obj) value = obj["ConstValue"] ?? obj["constValue"];
            if (value == null || value.Type is not (JTokenType.Float or JTokenType.Integer)) return null;
            return value.Value<float>();
        }

        private static bool? ReadBool(JObject action, string name)
        {
            var value = action?[name] ?? action?[ToPascal(name)];
            if (value == null) value = (action?["Args"] ?? action?["args"])?[name];
            if (value is JObject obj) value = obj["ConstValue"] ?? obj["constValue"];
            if (value == null) return null;
            if (value.Type == JTokenType.Boolean) return value.Value<bool>();
            return value.Type is JTokenType.Float or JTokenType.Integer && Mathf.Abs(value.Value<float>()) > 0.5f;
        }

        private static string ToPascal(string name) => string.IsNullOrEmpty(name) ? name :
            char.ToUpperInvariant(name[0]) + name.Substring(1);

        private static int DefaultDuration(MotionKind kind) => kind switch
        {
            MotionKind.Blink => 1,
            MotionKind.Pull => 300,
            MotionKind.Jump => 350,
            _ => 350,
        };

        private static string MotionDescription(MotionKind kind, int duration, float distance, bool approximate) =>
            $"{MotionName(kind)} {duration} ms · {distance:0.0}m" + (approximate ? "（固定预览距离）" : string.Empty);

        private static string MotionName(MotionKind kind) => kind switch
        {
            MotionKind.Dash => "冲刺",
            MotionKind.Blink => "闪现",
            MotionKind.Pull => "拉拽",
            MotionKind.Jump => "跳跃",
            _ => "位移",
        };

        private static int MaxFrame(Snapshot snapshot) => Mathf.Max(0, Mathf.CeilToInt(snapshot?.DurationMs / 1000f * SampleRate ?? 0f));

        private static int FrameTimeMs(Snapshot snapshot, int frame) =>
            Mathf.Clamp(Mathf.RoundToInt(frame * 1000f / SampleRate), 0, snapshot?.DurationMs ?? 0);

        private static int ToFrame(int milliseconds) => Mathf.Max(0, Mathf.RoundToInt(milliseconds / 1000f * SampleRate));

    }
}
