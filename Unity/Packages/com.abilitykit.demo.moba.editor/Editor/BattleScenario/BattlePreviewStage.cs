#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using AbilityKit.ActionSchema;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Game.Battle.Component;
using AbilityKit.Game.Battle.Moba.Config;
using AbilityKit.Game.Battle.Vfx;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Battle.ViewEvents;
using AbilityKit.Game.Flow.Battle.Presentation.Timeline;
using AbilityKit.Game.Platform.Unity.Presentation;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.BattleScenario.Editor;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// 窗口持有的隔离场景。重播清理实例和事件游标，保留场景及已解析的预制体资源。
    /// </summary>
    internal sealed class BattlePreviewStage : IDisposable
    {
        private sealed class ActorView
        {
            internal GameObject Instance;
            internal int ModelId;
            internal int Kind;
            internal float Scale;
            internal Animator Animator;
            internal CharacterPresentationActionRunner Actions;
            internal SampledCastView SampledCast;
            internal CharacterActionData ActionData;
        }

        /// <summary>
        /// 在独立视口实例化表现片段，按录像帧采样片段动画和粒子。
        /// </summary>
        private sealed class SampledCastView : IMobaSkillPresentationTimelineSink, IMobaSkillPresentationRequestSink
        {
            private readonly BattlePreviewStage _stage;
            private readonly Transform _owner;
            private readonly List<(GameObject Instance, UnityTimelineSampledAnimation Animation, ParticleSystem[] Particles,
                Vector3 BaseScale, PresentationRequest Request, ClipDto Clip, bool Placed)> _clips = new();
            private readonly List<(ClipDto Clip, PresentationPlaybackSpec Playback, float InitialOffset, float NormalizedSpeed)> _modelClips = new();
            private MobaSkillPresentationCastDriver _driver;
            private int _skillId;

            internal SampledCastView(BattlePreviewStage stage, Transform owner)
            {
                _stage = stage;
                _owner = owner;
            }

            internal void SampleModel(in CharacterActionData action, int frame, int tickRate, Animator animator)
            {
                if (action.SkillId <= 0 || action.CastInstanceId <= 0)
                {
                    _driver?.Stop();
                    return;
                }
                if (_skillId != action.SkillId)
                {
                    _driver?.Stop();
                    _skillId = action.SkillId;
                    var text = _stage.ResolveSkillTimeline(_skillId);
                    _driver = text != null ? new MobaSkillPresentationCastDriver(text.text, this, _stage._templates) : null;
                }
                if (_driver == null) return;
                var secondsPerFrame = 1f / tickRate;
                _stage._templates.SetCastFrame(action.CastInstanceId, action.CastFrame);
                var seconds = action.WindupTiming.HasValue
                    ? action.WindupTiming.ProjectAuthoredMilliseconds(frame, secondsPerFrame) / 1000f
                    : Mathf.Max(0, frame - (action.CastStartFrame >= 0 ? action.CastStartFrame : action.StartFrame)) * secondsPerFrame;
                _driver.Seek(action.CastInstanceId, seconds);
                for (var index = 0; index < _modelClips.Count; index++)
                {
                    var entry = _modelClips[index];
                    var offset = _driver.AuthoredSeconds - entry.Clip.start;
                    if (offset < 0f || offset >= entry.Clip.length)
                    {
                        _modelClips.RemoveAt(index--);
                        continue;
                    }
                    var normalized = entry.Playback.NormalizedTime + (offset - entry.InitialOffset) * entry.NormalizedSpeed;
                    SampleAnimatorState(animator, entry.Playback.ClipKey, entry.Playback.TrackIndex, Mathf.Clamp01(normalized));
                }
            }

            internal void SampleEffects()
            {
                for (var index = _clips.Count - 1; index >= 0; index--)
                {
                    var entry = _clips[index];
                    var offset = _driver.AuthoredSeconds - entry.Clip.start;
                    if (offset < 0f || offset >= entry.Clip.length)
                    {
                        Object.DestroyImmediate(entry.Instance);
                        _clips.RemoveAt(index);
                        continue;
                    }
                    if (!entry.Placed || entry.Request.FollowAttachment)
                    {
                        Place(entry.Instance.transform, entry.BaseScale, in entry.Request);
                        entry.Placed = true;
                        _clips[index] = entry;
                    }
                    entry.Animation?.Sample(offset);
                    SampleParticles(entry.Particles, offset);
                }
            }

            public void OnClipStart(long skillInstanceId, GroupDto group, ClipDto clip, float offsetSeconds) { }

            public void OnPresentationRequest(in PresentationRequest request, GroupDto group, ClipDto clip, float offsetSeconds)
            {
                if (!request.IsValid || clip.length <= 0f) return;
                if (request.AssetKind == PresentationAssetKind.Animation)
                {
                    var sourceLength = clip.args.TryGetValue("clipLength", out var text) &&
                        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
                        !float.IsNaN(parsed) && !float.IsInfinity(parsed) && parsed >= 0f ? parsed : clip.length;
                    _modelClips.Add((clip, request.Playback, offsetSeconds, request.Playback.Speed / Mathf.Max(sourceLength, 0.0001f)));
                    return;
                }
                var prefab = _stage.ResolveSampledTimelinePrefab(request.ResourceKey);
                if (prefab == null) return;
                var instance = _stage.Instantiate(prefab);
                var baseScale = instance.transform.localScale;
                _clips.Add((instance, instance.GetComponent<UnityTimelineSampledAnimation>(), PrepareParticles(instance), baseScale, request, clip, false));
            }

            private void Place(Transform visual, Vector3 baseScale, in PresentationRequest request)
            {
                var attachment = request.Attachment;
                var radius = request.Radius > 0f && !float.IsInfinity(request.Radius) ? request.Radius : 1f;
                var scale = baseScale * (request.Scale * radius);
                if (attachment.Kind is PresentationAttachmentKind.Actor or PresentationAttachmentKind.Socket)
                {
                    var root = attachment.ActorId == 0 ? _owner :
                        _stage._actors.TryGetValue(attachment.ActorId, out var actor) ? actor.Instance.transform : null;
                    var target = UnityPresentationTransformUtility.ResolveSocket(root, in attachment);
                    if (target != null)
                    {
                        visual.SetPositionAndRotation(UnityPresentationTransformUtility.ResolvePosition(target, in attachment), target.rotation);
                        var inherited = request.FollowAttachment && request.ParentScaleMode == PresentationParentScaleMode.Inherit
                            ? target.lossyScale : Vector3.one;
                        UnityPresentationTransformUtility.ApplyWorldScale(visual, scale, inherited);
                        return;
                    }
                }
                visual.SetPositionAndRotation(new Vector3(request.Position.X, request.Position.Y, request.Position.Z),
                    new Quaternion(request.Rotation.X, request.Rotation.Y, request.Rotation.Z, request.Rotation.W));
                UnityPresentationTransformUtility.ApplyWorldScale(visual, scale, Vector3.one);
            }

            public void OnTimelineStop(long skillInstanceId)
            {
                foreach (var entry in _clips) Object.DestroyImmediate(entry.Instance);
                _clips.Clear();
                _modelClips.Clear();
            }

            internal void Stop() => _driver?.Stop();
        }

        private readonly struct RetiringActor
        {
            internal readonly ActorView View;
            internal readonly int Start, State, Layer;
            internal readonly float Seconds, ElapsedAtStart;

            internal RetiringActor(ActorView view, int start, int state, int layer, float seconds, float elapsedAtStart)
            {
                View = view;
                Start = start;
                State = state;
                Layer = layer;
                Seconds = seconds;
                ElapsedAtStart = elapsedAtStart;
            }
        }

        private sealed class PreviewActorPlacementSource : IPresentationActorPlacementSource
        {
            private readonly Dictionary<int, ActorView> _actors;

            internal PreviewActorPlacementSource(Dictionary<int, ActorView> actors) => _actors = actors;

            bool IPresentationActorPlacementSource.HasActor(int actorId) => _actors.ContainsKey(actorId);

            bool IPresentationActorPlacementSource.TryGetPosition(int actorId, out SnapshotVec3 position)
            {
                position = default;
                if (!_actors.TryGetValue(actorId, out var actor)) return false;
                var location = actor.Instance.transform.position;
                position = new SnapshotVec3(location.x, location.y, location.z);
                return true;
            }
        }

        private sealed class EffectView
        {
            internal GameObject Instance;
            internal ParticleSystem[] Particles;
            internal Animator[] Animators;
            internal Animator[] PhaseAnimators;
            internal int Start;
            internal int End;
            internal int FollowActor;
            internal PresentationAttachment Attachment;
            internal bool FollowAttachment;
            internal bool InheritAttachmentScale;
            internal Vector3 ContentScale;
            internal Vector3 Offset;
            internal float Delay;
            internal float Speed;
            internal float LastAnimationTime;
            internal long ProjectileId;
            internal bool UsesBounceImpact;
            internal long ArcProjectileId;
            internal Vector3 ArcOrigin;
            internal float ArcDistance;
            internal float ArcHeight;
        }

        private readonly PreviewRenderUtility _renderer = new();
        private readonly Dictionary<int, BattleViewModelPrefab> _models = new();
        private readonly Dictionary<int, (GameObject Prefab, VfxDTO Config)> _effects = new();
        private readonly Dictionary<int, ActorView> _actors = new();
        private readonly List<RetiringActor> _retiringActors = new();
        private readonly PreviewActorPlacementSource _actorPlacement;
        private readonly Dictionary<int, EffectView> _flights = new();
        private readonly Dictionary<BattlePresentationCueRequestKey, EffectView> _activeCues = new();
        private readonly List<EffectView> _transients = new();
        private readonly Dictionary<int, TextAsset> _skillTimelines = new();
        private readonly Dictionary<string, GameObject> _sampledTimelinePrefabs = new();
        private readonly List<int> _endedFlights = new();
        private readonly HashSet<(long Projectile, int Frame, int Vfx, Vector3 Position)> _snapshotImpacts = new();
        private readonly HashSet<int> _seen = new();
        private readonly List<int> _removed = new();
        private readonly HashSet<string> _missing = new();
        private readonly BattlePresentationCueResolver _cueResolver = new();
        private readonly GameObject _ground;
        private readonly Renderer _groundRenderer;
        private readonly Material _grayActorMaterial;
        private Material _groundMaterial;
        private CharacterPresentationActionCatalog _actions;
        private BattleProjectilePhaseAnimation _phaseAnimation;
        private MobaPresentationTemplateResolver _templates;
        private VfxDatabase _vfx;
        private PreviewTimeline<BattlePresentationFrame> _timeline;
        private Bounds _bounds;
        private int _cursor = -1;
        private bool _disposed;

        internal MobaConfigDatabase Configs { get; private set; }
        internal int Frame => Math.Max(0, _cursor);
        internal int ActiveEffects => _flights.Count + _activeCues.Count + _transients.Count;
        internal int MissingResources => _missing.Count;

        /// <summary>
        /// 按弹体实例身份读取飞行表现，避免同名施法片段和弹体资源混淆。
        /// 退场后返回空，不从预制体或历史轨中查找替代对象。
        /// </summary>
        internal Transform GetProjectileFlight(int projectileId) =>
            _flights.TryGetValue(projectileId, out var flight) ? flight.Instance.transform : null;

        internal BattlePreviewStage(bool grayActors = false)
        {
            _actorPlacement = new PreviewActorPlacementSource(_actors);
            try
            {
                RefreshResources();
                var camera = _renderer.camera;
                camera.orthographic = true;
                camera.depthTextureMode |= DepthTextureMode.Depth;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.075f, 0.10f, 0.14f);
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = 100f;
                _renderer.lights[0].intensity = 1.4f;
                _renderer.lights[0].transform.rotation = Quaternion.Euler(48f, -25f, 0f);
                _renderer.lights[1].intensity = 0.7f;
                _renderer.ambientColor = Color.gray;
                _ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _ground.name = "Skill preview floor";
                _renderer.AddSingleGO(_ground);
                Object.DestroyImmediate(_ground.GetComponent<Collider>());
                _groundRenderer = _ground.GetComponent<Renderer>();
                EnsureGroundMaterial();
                if (grayActors)
                {
                    _grayActorMaterial = new Material(Shader.Find("Standard"))
                    {
                        name = "Skill preview gray actors",
                        color = Color.gray,
                        hideFlags = HideFlags.HideAndDontSave,
                    };
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void RefreshResources()
        {
            Reset();
            _timeline = null;
            _models.Clear();
            _effects.Clear();
            _skillTimelines.Clear();
            _sampledTimelinePrefabs.Clear();
            Configs = MobaConfigLoader.LoadDefault();
            _vfx = new BattleViewResourceProvider { Configs = Configs }.GetOrLoadVfxDb();
            _actions = CharacterPresentationActionCatalog.Load(new ResourcesTextAssetLoader());
            _phaseAnimation = new BattleProjectilePhaseAnimation();
            _templates = new MobaPresentationTemplateResolver();
        }

        internal void Warm(PreviewTimeline<BattlePresentationFrame> timeline)
        {
            foreach (var sample in timeline.Frames)
            {
                foreach (var actor in sample.Actors)
                    if (!IsProjectile(actor.Projection.Kind)) ResolveModel(actor.Projection.Code);
                foreach (var entry in sample.Projectiles)
                {
                    if (entry.Kind == (int)ProjectileEventKind.Phase && _phaseAnimation.Find(entry.ProfileId, entry.StatePath) == null) continue;
                    ResolveEffect(ProjectileEffect(entry.TemplateId, entry.Kind));
                }
                foreach (var entry in sample.Cues)
                {
                    var data = PresentationCueSnapshotMapper.Map(in entry);
                    var decision = ResolveCue(in data);
                    ResolveEffect(decision.SpawnRequest.VfxId);
                }
            }
        }

        internal void Load(PreviewTimeline<BattlePresentationFrame> timeline, Bounds? framing = null)
        {
            Reset();
            _timeline = timeline;
            _bounds = framing ?? MeasureFraming(false, timeline);
            _ground.transform.position = new Vector3(_bounds.center.x, _bounds.min.y - 0.1f, _bounds.center.z);
            _ground.transform.localScale = new Vector3(_bounds.size.x * 2.5f, 0.1f, _bounds.size.z * 2.5f);
            Advance(0);
        }

        internal Bounds MeasureFraming(bool includeMotion, params PreviewTimeline<BattlePresentationFrame>[] tracks)
        {
            var bounds = new Bounds(Position(tracks[0].Frames[0].Actors[0].Projection), Vector3.one);
            foreach (var track in tracks)
            {
                var frames = includeMotion ? track.Frames.Count : 1;
                for (var frame = 0; frame < frames; frame++)
                    foreach (var actor in track.Frames[frame].Actors)
                        if (!IsProjectile(actor.Projection.Kind)) bounds.Encapsulate(Position(actor.Projection));
                IncludeRecordedEffectPositions(track, ref bounds);
            }
            bounds.Expand(new Vector3(3f, 0f, 3f));
            return bounds;
        }

        private void IncludeRecordedEffectPositions(PreviewTimeline<BattlePresentationFrame> timeline, ref Bounds bounds)
        {
            foreach (var sample in timeline.Frames)
            {
                foreach (var projectile in sample.Projectiles)
                    if (projectile.Kind is (int)ProjectileEventKind.Spawn or (int)ProjectileEventKind.Hit or (int)ProjectileEventKind.Exit)
                        bounds.Encapsulate(new Vector3(projectile.X, projectile.Y, projectile.Z));
                foreach (var entry in sample.Cues)
                {
                    var data = PresentationCueSnapshotMapper.Map(in entry);
                    var domain = data.Domain != PresentationCueDomain.None ? data.Domain :
                        PresentationCueSemantics.ResolveDomain(data.OwnerKind ?? data.CueKind);
                    if (domain != PresentationCueDomain.Aoe) continue;
                    var decision = ResolveCue(in data);
                    var request = decision.SpawnRequest;
                    if ((decision.Kind != BattlePresentationCueDecisionKind.Play &&
                         decision.Kind != BattlePresentationCueDecisionKind.EmitTransient) || request.IsEmpty ||
                        !request.HasExplicitPosition) continue;
                    var point = request.ExplicitPosition;
                    bounds.Encapsulate(new Vector3(point.X, point.Y, point.Z));
                }
            }
        }

        internal void Advance(int desiredFrame)
        {
            if (_timeline == null) return;
            desiredFrame = Mathf.Clamp(desiredFrame, 0, _timeline.Frames.Count - 1);
            if (desiredFrame < _cursor) Reset();
            while (_cursor < desiredFrame)
            {
                var sample = _timeline.Frames[++_cursor];
                UpdateActors(sample);
                SampleRetiringActors();
                foreach (var projectile in sample.Projectiles) ApplyProjectile(projectile);
                foreach (var cue in sample.Cues) ApplyCue(cue);
                UpdateEffects();
            }
        }

        internal void Reset()
        {
            foreach (var actor in _actors.Values)
            {
                actor.SampledCast?.Stop();
                Object.DestroyImmediate(actor.Instance);
            }
            foreach (var actor in _retiringActors) Object.DestroyImmediate(actor.View.Instance);
            foreach (var effect in _flights.Values) DestroyEffect(effect);
            foreach (var effect in _activeCues.Values) DestroyEffect(effect);
            foreach (var effect in _transients) DestroyEffect(effect);
            _actors.Clear();
            _retiringActors.Clear();
            _flights.Clear();
            _activeCues.Clear();
            _transients.Clear();
            _snapshotImpacts.Clear();
            _missing.Clear();
            _cursor = -1;
        }

        internal void Draw(Rect rect)
        {
            if (_cursor < 0 || rect.width < 2 || rect.height < 2) return;
            PrepareRender(rect);
            _renderer.BeginPreview(rect, GUIStyle.none);
            try { _renderer.Render(true); }
            finally { _renderer.EndAndDrawPreview(rect); }
        }

        internal Texture2D RenderStill(Rect rect)
        {
            PrepareRender(rect);
            _renderer.BeginStaticPreview(rect);
            Texture2D image = null;
            try { _renderer.Render(true); }
            finally { image = _renderer.EndStaticPreview(); }
            return image;
        }

        private void EnsureGroundMaterial()
        {
            if (_groundMaterial == null)
            {
                _groundMaterial = new Material(Shader.Find("Standard"))
                {
                    name = "Skill preview floor material",
                    color = new Color(0.24f, 0.31f, 0.37f),
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }
            if (_groundRenderer.sharedMaterial != _groundMaterial)
                _groundRenderer.sharedMaterial = _groundMaterial;
        }

        private void PrepareRender(Rect rect)
        {
            EnsureGroundMaterial();
            var camera = _renderer.camera;
            var focus = _bounds.center + Vector3.up * 0.75f;
            camera.orthographicSize = Mathf.Max(3.3f, _bounds.extents.magnitude * 0.82f) / Mathf.Min(1f, rect.width / rect.height);
            var offset = new Vector3(9f, 11f, -6f);
            var direction = offset.normalized;
            var depth = Vector3.Dot(_bounds.extents, new Vector3(Mathf.Abs(direction.x), direction.y, Mathf.Abs(direction.z)));
            var distance = Mathf.Max(offset.magnitude, depth + 2f);
            camera.transform.position = focus + direction * distance;
            camera.farClipPlane = Mathf.Max(100f, distance + depth + 2f);
            camera.transform.LookAt(focus, Vector3.up);
        }

        private void UpdateActors(BattlePresentationFrame sample)
        {
            _seen.Clear();
            foreach (var actor in sample.Actors)
            {
                var pose = actor.Projection;
                if (IsProjectile(pose.Kind)) continue;
                _seen.Add(pose.ActorId);
                if (!_actors.TryGetValue(pose.ActorId, out var view) || view.ModelId != pose.Code)
                {
                    if (view != null) Object.DestroyImmediate(view.Instance);
                    _actors.Remove(pose.ActorId);
                    var model = ResolveModel(pose.Code);
                    if (!model.HasPrefab)
                    {
                        _missing.Add($"model:{pose.Code}");
                        continue;
                    }
                    var instance = Instantiate(model.Prefab);
                    if (_grayActorMaterial != null) ApplyActorMaterial(instance);
                    view = new ActorView
                    {
                        Instance = instance, ModelId = pose.Code, Kind = pose.Kind, Scale = model.Scale,
                        Animator = instance.GetComponentInChildren<Animator>(true),
                        Actions = new CharacterPresentationActionRunner(_actions.CreateForEntityCode(pose.Code)),
                    };
                    _actors.Add(pose.ActorId, view);
                }
                view.Instance.transform.SetPositionAndRotation(Position(pose), Rotation(pose));
            }
            _removed.Clear();
            foreach (var actor in _actors)
                if (!_seen.Contains(actor.Key)) _removed.Add(actor.Key);
            foreach (var id in _removed)
            {
                var view = _actors[id];
                view.SampledCast?.Stop();
                _actors.Remove(id);
                if (!TryRetireActor(id, view, sample.Despawns)) Object.DestroyImmediate(view.Instance);
            }

            foreach (var action in sample.ActionUpdates)
                if (_actors.TryGetValue(action.ActorId, out var actor)) actor.ActionData = action;
            foreach (var snapshot in sample.Actors)
            {
                if (!_actors.TryGetValue(snapshot.Projection.ActorId, out var actor)) continue;
                actor.Instance.transform.localScale = Vector3.one * (actor.Scale > 0f ? actor.Scale : 1f);
                if (actor.ActionData.CastInstanceId > 0)
                    actor.SampledCast ??= new SampledCastView(this, actor.Instance.transform);
                actor.SampledCast?.SampleModel(in actor.ActionData, _cursor, _timeline.TickRate, actor.Animator);
                SampleAction(actor, snapshot.Action);
            }
            foreach (var actor in _actors.Values) actor.SampledCast?.SampleEffects();
        }

        private void ApplyActorMaterial(GameObject instance)
        {
            foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is not (MeshRenderer or SkinnedMeshRenderer)) continue;
                var materials = renderer.sharedMaterials;
                var hasMaterial = false;
                for (var slot = 0; slot < materials.Length; slot++)
                {
                    if (materials[slot] == null) continue;
                    materials[slot] = _grayActorMaterial;
                    hasMaterial = true;
                }
                if (hasMaterial) renderer.sharedMaterials = materials;
            }
        }

        private bool TryRetireActor(int actorId, ActorView view, MobaActorDespawnSnapshotEntry[] despawns)
        {
            if (view.Kind != (int)SpawnEntityKind.Summon || view.Animator == null) return false;
            var retires = Array.Exists(despawns, entry => entry.ActorId == actorId &&
                ((ActorDespawnReason)entry.Reason is ActorDespawnReason.SummonTimeout or ActorDespawnReason.SummonKilled));
            if (!retires || !_actions.TryGetAuthoredVariant(view.ModelId, "life/dead", "dead.play", out var action) ||
                action.Type != "play" || action.Loop || string.IsNullOrEmpty(action.AnimatorState) || action.FrameCount <= 0 ||
                action.Layer < 0 || action.Layer >= view.Animator.layerCount || (action.ModelId > 0 && action.ModelId != view.ModelId))
                return false;

            var hash = Animator.StringToHash(action.AnimatorState);
            if (!view.Animator.HasState(action.Layer, hash)) return false;
            var rate = action.FrameRate > 0 ? (float)action.FrameRate : _actions.AuthoredFrameRate;
            view.Animator.applyRootMotion = false;
            view.Animator.fireEvents = false;
            view.Animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            view.Animator.enabled = true;
            var duration = action.FrameCount / rate;
            var previous = view.Animator.GetCurrentAnimatorStateInfo(action.Layer);
            var elapsed = previous.shortNameHash == hash
                ? Mathf.Clamp01(previous.normalizedTime) * duration + 1f / _timeline.TickRate
                : 0f;
            _retiringActors.Add(new RetiringActor(view, _cursor, hash, action.Layer, duration, elapsed));
            return true;
        }

        private void SampleRetiringActors()
        {
            for (var index = _retiringActors.Count - 1; index >= 0; index--)
            {
                var actor = _retiringActors[index];
                var seconds = actor.ElapsedAtStart + (_cursor - actor.Start) / (float)_timeline.TickRate;
                if (seconds >= actor.Seconds)
                {
                    Object.DestroyImmediate(actor.View.Instance);
                    _retiringActors.RemoveAt(index);
                    continue;
                }
                actor.View.Animator.Play(actor.State, actor.Layer, seconds / actor.Seconds);
                actor.View.Animator.Update(0);
            }
        }

        private void SampleAction(ActorView view, AbilityKit.Demo.Moba.Services.StateMachine.MobaCharacterActionState state)
        {
            if (view.Animator == null || string.IsNullOrEmpty(state.Path)) return;
            var rate = _timeline.TickRate;
            var playback = view.Actions.Evaluate(state.Path, state.InstanceId, state.LocalFrame, _cursor, rate, skillId: state.SkillId);
            if (playback is not { } intent) return;
            var progress = intent.DurationSeconds > 0 ? intent.LocalFrame / (rate * intent.DurationSeconds) : 0f;
            SampleAnimatorState(view.Animator, intent.AnimatorState, intent.Layer, intent.Loop ? progress : Mathf.Clamp01(progress));
        }

        private static void SampleAnimatorState(Animator animator, string state, int layer, float normalizedTime)
        {
            if (FindAnimatorState(animator, state, layer) is int hash)
                SampleAnimatorState(animator, hash, layer, normalizedTime);
        }

        internal static int? FindAnimatorState(Animator animator, string state, int layer)
        {
            if (animator == null || string.IsNullOrEmpty(state) || layer < 0 || layer >= animator.layerCount) return null;
            var stateHash = Animator.StringToHash(state);
            if (!animator.HasState(layer, stateHash))
            {
                stateHash = Animator.StringToHash(animator.GetLayerName(layer) + "." + state);
                if (!animator.HasState(layer, stateHash)) return null;
            }
            return stateHash;
        }

        internal static void SampleAnimatorState(Animator animator, int stateHash, int layer, float normalizedTime)
        {
            animator.applyRootMotion = false;
            animator.fireEvents = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.enabled = true;
            animator.Play(stateHash, layer, normalizedTime);
            animator.Update(0);
        }

        private void ApplyProjectile(MobaProjectileEventSnapshotEntry entry)
        {
            var kind = (ProjectileEventKind)entry.Kind;
            if (kind == ProjectileEventKind.Phase)
            {
                ApplyProjectilePhase(in entry);
                return;
            }
            if (kind == ProjectileEventKind.Exit && _flights.TryGetValue(entry.ProjectileId, out var flight))
            {
                if (flight.UsesBounceImpact && TryGetProjectilePoint(flight.ProjectileId, ProjectileEventKind.Hit, _cursor, out _))
                    flight.End = _cursor + 1;
                else
                {
                    _flights.Remove(entry.ProjectileId);
                    DestroyEffect(flight);
                }
            }
            var forward = new Vector3(entry.ForwardX, entry.ForwardY, entry.ForwardZ);
            var rotation = forward.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(forward) : Quaternion.identity;
            var vfx = ProjectileEffect(entry.TemplateId, entry.Kind);
            var position = new Vector3(entry.X, entry.Y, entry.Z);
            var effect = Spawn(vfx, position, rotation, 0, Vector3.zero, 0,
                kind == ProjectileEventKind.Spawn);
            if (effect == null) return;
            if (kind == ProjectileEventKind.Spawn)
            {
                effect.FollowActor = entry.ProjectileActorId;
                effect.ProjectileId = entry.ProjectileId;
                effect.UsesBounceImpact = Configs.GetProjectile(entry.TemplateId)?.HitPolicyKind == ProjectileHitPolicyKind.Bounce;
                if (_flights.Remove(entry.ProjectileId, out var previous)) DestroyEffect(previous);
                _flights.Add(entry.ProjectileId, effect);
            }
            else
            {
                _transients.Add(effect);
                if (kind == ProjectileEventKind.Hit && entry.ProjectileId > 0)
                    _snapshotImpacts.Add((entry.ProjectileId, entry.SnapshotFrame > 0 ? entry.SnapshotFrame : _cursor, vfx, position));
            }
        }

        private void ApplyProjectilePhase(in MobaProjectileEventSnapshotEntry entry)
        {
            var binding = _phaseAnimation.Find(entry.ProfileId, entry.StatePath);
            if (binding == null) return;
            if (!_flights.TryGetValue(entry.ProjectileId, out var effect))
            {
                var forward = new Vector3(entry.ForwardX, entry.ForwardY, entry.ForwardZ);
                var rotation = forward.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(forward) : Quaternion.identity;
                var vfx = ProjectileEffect(entry.TemplateId, entry.Kind);
                effect = Spawn(vfx, new Vector3(entry.X, entry.Y, entry.Z), rotation,
                    entry.ProjectileActorId, Vector3.zero, 0, tracked: true);
                if (effect == null) return;
                effect.ProjectileId = entry.ProjectileId;
                _flights.Add(entry.ProjectileId, effect);
            }
            effect.PhaseAnimators ??= effect.Instance.GetComponentsInChildren<Animator>(true);
            if (!BattleProjectilePhaseAnimation.Sample(effect.PhaseAnimators, binding, entry.LocalSeconds, preview: true))
                _missing.Add($"projectile-phase:{entry.TemplateId}:{entry.ProfileId}:{entry.StatePath}");
        }

        private BattlePresentationCueDecision ResolveCue(in PresentationCueData data)
        {
            var decision = _cueResolver.Resolve(in data);
            var request = decision.SpawnRequest;
            var domain = data.Domain != PresentationCueDomain.None ? data.Domain :
                PresentationCueSemantics.ResolveDomain(data.OwnerKind ?? data.CueKind);
            if (domain == PresentationCueDomain.Buff && request.TemplateId > 0 && request.VfxId == request.TemplateId &&
                Configs.GetTable<PresentationTemplateMO>().TryGet(request.TemplateId, out var template) &&
                template.AssetId == 0 && !_vfx.TryGet(request.VfxId, out _))
                return BattlePresentationCueDecision.None;
            return decision;
        }

        private void ApplyCue(MobaPresentationCueSnapshotEntry entry)
        {
            var data = PresentationCueSnapshotMapper.Map(in entry);
            var decision = ResolveCue(in data);
            if (decision.Kind == BattlePresentationCueDecisionKind.Stop)
            {
                if (_activeCues.Remove(decision.RequestKey, out var stopped)) DestroyEffect(stopped);
                return;
            }
            if (decision.Kind == BattlePresentationCueDecisionKind.None) return;
            var tracked = decision.Kind == BattlePresentationCueDecisionKind.Play;
            if (tracked && _activeCues.ContainsKey(decision.RequestKey)) return;
            var request = decision.SpawnRequest;
            var position = new Vector3(request.ExplicitPosition.X, request.ExplicitPosition.Y, request.ExplicitPosition.Z);
            if (decision.Kind == BattlePresentationCueDecisionKind.EmitTransient && request.HasExplicitPosition &&
                data.Domain == PresentationCueDomain.Projectile && data.Stage == AbilityKit.Demo.Moba.Share.PresentationCueStage.Executed &&
                _snapshotImpacts.Contains((data.InstanceId, data.SourceFrame > 0 ? data.SourceFrame : _cursor, request.VfxId, position))) return;
            var offset = new Vector3(request.Offset.X, request.Offset.Y, request.Offset.Z);
            var forward = new Vector3(request.Forward.X, request.Forward.Y, request.Forward.Z);
            var rotation = forward.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(forward) : Quaternion.identity;
            var placed = BattlePresentationCuePlacementResolver.ResolvePosition(in request, _actorPlacement);
            var effect = Spawn(request.VfxId, new Vector3(placed.X, placed.Y, placed.Z), rotation,
                request.UsesProjectileFlight ? request.TargetActorId : 0, offset, request.DurationMsOverride, tracked);
            if (effect == null) return;
            var parameters = request.ShapeKind == (int)OverlapShapeKind.Rectangle
                ? new[] { new PresentationParameter(BattleAreaLengthScaleBinding.RectangleLengthParameter, request.Length) }
                : null;
            BattlePresentationScaleState.ApplyCueScale(effect.Instance, request.Scale, request.Radius, parameters);
            if (request.UsesProjectileFlight)
            {
                effect.ArcProjectileId = data.InstanceId;
                effect.ArcOrigin = position;
                effect.ArcDistance = request.FlightDistance;
                effect.ArcHeight = request.FlightArcHeight;
            }
            else
            {
                PlaceCueAttachment(effect, in request);
            }
            if (tracked) _activeCues.Add(decision.RequestKey, effect);
            else _transients.Add(effect);
        }

        private void PlaceCueAttachment(EffectView effect, in BattlePresentationCueSpawnRequest request)
        {
            _templates.TryResolveTemplate(request.TemplateId, request.VfxId, out var template);
            var authoredAttachment = template != null && template.AttachMode != 0;
            if (request.HasExplicitPosition && !authoredAttachment) return;
            var actorId = BattlePresentationCuePlacementResolver.ResolveFollowActorId(in request, _actorPlacement);
            if (actorId == 0) return;

            var usesSocket = authoredAttachment && !string.IsNullOrEmpty(template.Socket);
            effect.Attachment = new PresentationAttachment(
                usesSocket ? PresentationAttachmentKind.Socket : PresentationAttachmentKind.Actor,
                actorId, usesSocket ? template.Socket : null,
                new PresentationVector3(request.Offset.X, request.Offset.Y, request.Offset.Z),
                usesSocket ? (PresentationOffsetSpace)template.OffsetSpace : PresentationOffsetSpace.TargetLocal);
            effect.FollowAttachment = template == null || template.Follow;
            effect.InheritAttachmentScale = effect.FollowAttachment &&
                (template == null || template.ParentScaleMode == (int)PresentationParentScaleMode.Inherit);
            effect.ContentScale = effect.Instance.transform.localScale;
            SampleCueAttachment(effect);
        }

        private void SampleCueAttachment(EffectView effect)
        {
            if (!_actors.TryGetValue(effect.Attachment.ActorId, out var actor)) return;
            var target = UnityPresentationTransformUtility.ResolveSocket(actor.Instance.transform, in effect.Attachment);
            var visual = effect.Instance.transform;
            visual.SetPositionAndRotation(UnityPresentationTransformUtility.ResolvePosition(target, in effect.Attachment), target.rotation);
            UnityPresentationTransformUtility.ApplyWorldScale(visual, effect.ContentScale,
                effect.InheritAttachmentScale ? target.lossyScale : Vector3.one);
        }

        private EffectView Spawn(int vfxId, Vector3 position, Quaternion rotation, int follow,
            Vector3 offset, int durationOverride, bool tracked)
        {
            if (vfxId <= 0) return null;
            var asset = ResolveEffect(vfxId);
            if (asset.Prefab == null)
            {
                _missing.Add($"vfx:{vfxId}");
                return null;
            }
            var instance = Instantiate(asset.Prefab, disableAnimators: false);
            instance.transform.SetPositionAndRotation(position, rotation);
            var animators = instance.GetComponentsInChildren<Animator>(true);
            foreach (var animator in animators)
            {
                animator.applyRootMotion = false;
                animator.fireEvents = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
            var duration = durationOverride > 0 ? durationOverride : asset.Config.DurationMs;
            var lifetime = duration > 0 ? duration / 1000f : 1f;
            var delay = Mathf.Max(0, asset.Config.DelayMs) / 1000f;
            return new EffectView
            {
                Instance = instance, Particles = PrepareParticles(instance), Animators = animators, Start = _cursor, FollowActor = follow, Offset = offset,
                End = tracked ? int.MaxValue : _cursor + Mathf.Max(1, Mathf.CeilToInt((lifetime + delay) * _timeline.TickRate)),
                Delay = delay, Speed = asset.Config.Speed > 0 ? asset.Config.Speed : 1f,
            };
        }

        private void UpdateEffects()
        {
            foreach (var pair in _flights)
            {
                if (_cursor < pair.Value.End) SampleEffect(pair.Value);
                else _endedFlights.Add(pair.Key);
            }
            foreach (var id in _endedFlights)
                if (_flights.Remove(id, out var ended)) DestroyEffect(ended);
            _endedFlights.Clear();
            foreach (var effect in _activeCues.Values) SampleEffect(effect);
            for (var index = _transients.Count - 1; index >= 0; index--)
            {
                var effect = _transients[index];
                if (_cursor < effect.End) SampleEffect(effect);
                else
                {
                    DestroyEffect(effect);
                    _transients.RemoveAt(index);
                }
            }
        }

        private void SampleEffect(EffectView effect)
        {
            if (effect.ProjectileId > 0 || effect.ArcProjectileId > 0) SampleFlightPose(effect, 0f);
            else if (effect.FollowAttachment) SampleCueAttachment(effect);
            else if (effect.FollowActor > 0)
            {
                foreach (var actor in _timeline.Frames[_cursor].Actors)
                {
                    if (actor.Projection.ActorId != effect.FollowActor) continue;
                    var position = Position(actor.Projection);
                    if (IsProjectile(actor.Projection.Kind))
                        effect.Instance.transform.SetPositionAndRotation(position, Rotation(actor.Projection));
                    else effect.Instance.transform.position = position + effect.Offset;
                    break;
                }
            }
            var time = (_cursor - effect.Start) / (float)_timeline.TickRate - effect.Delay;
            effect.Instance.SetActive(time >= 0f);
            if (time < 0) return;
            SampleEffectAnimation(effect, time * effect.Speed);
            SampleParticles(effect.Particles, time * effect.Speed);
        }

        internal static ParticleSystem[] PrepareParticles(GameObject instance)
        {
            var particles = instance.GetComponentsInChildren<ParticleSystem>(true);
            foreach (var particle in particles)
            {
                particle.useAutoRandomSeed = false;
                particle.randomSeed = 1;
            }
            return particles;
        }

        internal static void SampleParticles(ParticleSystem[] particles, float time)
        {
            foreach (var particle in particles)
                if (particle.gameObject.activeInHierarchy)
                    particle.Simulate(Mathf.Max(0.001f, time), withChildren: false, restart: true, fixedTimeStep: false);
        }

        private static void SampleEffectAnimation(EffectView effect, float time)
        {
            if (effect.PhaseAnimators != null || effect.Animators.Length == 0) return;
            var transform = effect.Instance.transform;
            var position = transform.position;
            var rotation = transform.rotation;
            var scale = transform.localScale;
            var delta = time - effect.LastAnimationTime;
            foreach (var animator in effect.Animators)
                if (animator.isActiveAndEnabled && animator.runtimeAnimatorController != null)
                    animator.Update(delta);
            transform.SetPositionAndRotation(position, rotation);
            transform.localScale = scale;
            effect.LastAnimationTime = time;
        }

        internal bool InterpolateProjectileFlights(float fraction)
        {
            var sampled = false;
            foreach (var effect in _flights.Values)
            {
                if (effect.ProjectileId > 0 && effect.FollowActor > 0)
                    sampled |= SampleFlightPose(effect, fraction);
            }
            foreach (var effect in _activeCues.Values)
            {
                if (effect.ArcProjectileId <= 0) continue;
                sampled |= SampleFlightPose(effect, fraction);
            }
            return sampled;
        }

        private bool SampleFlightPose(EffectView effect, float fraction)
        {
            if (!TryGetFlightPose(effect, _cursor, out var current)) return false;
            if (fraction > 0f && _cursor + 1 < _timeline.Frames.Count &&
                TryGetFlightPose(effect, _cursor + 1, out var next))
            {
                current.position = Vector3.Lerp(current.position, next.position, fraction);
                current.rotation = Quaternion.Slerp(current.rotation, next.rotation, fraction);
            }
            effect.Instance.transform.SetPositionAndRotation(current.position, current.rotation);
            return true;
        }

        private bool TryGetFlightPose(EffectView effect, int frame, out Pose pose)
        {
            var transform = effect.Instance.transform;
            var projectileId = effect.ArcProjectileId > 0 ? effect.ArcProjectileId : effect.ProjectileId;
            var endpointKind = effect.UsesBounceImpact ? ProjectileEventKind.Hit : ProjectileEventKind.Exit;
            var hasEndpoint = TryGetProjectilePoint(projectileId, endpointKind, frame, out var point);
            if (hasEndpoint)
            {
                pose = new Pose(point + effect.Offset, transform.rotation);
                return true;
            }
            foreach (var actor in _timeline.Frames[frame].Actors)
            {
                if (actor.Projection.ActorId != effect.FollowActor) continue;
                var position = Position(actor.Projection);
                var height = effect.ArcProjectileId > 0
                    ? BattleVfxFollowController.EvaluateFlightArcHeight(effect.ArcOrigin, position, effect.ArcDistance, effect.ArcHeight)
                    : 0f;
                pose = new Pose(position + effect.Offset + Vector3.up * height, Rotation(actor.Projection));
                return true;
            }
            pose = default;
            return false;
        }

        private bool TryGetProjectilePoint(long projectileId, ProjectileEventKind kind, int frame, out Vector3 point)
        {
            foreach (var projectile in _timeline.Frames[frame].Projectiles)
            {
                if (projectile.Kind != (int)kind || projectile.ProjectileId != projectileId) continue;
                point = new Vector3(projectile.X, projectile.Y, projectile.Z);
                return true;
            }
            point = default;
            return false;
        }

        private GameObject Instantiate(GameObject prefab, bool disableAnimators = true) =>
            InstantiatePreviewPrefab(_renderer, prefab, disableAnimators);

        internal static GameObject InstantiatePreviewPrefab(PreviewRenderUtility scene, GameObject prefab, bool disableAnimators = true)
        {
            var instance = scene.InstantiatePrefabInScene(prefab);
            foreach (var component in instance.GetComponentsInChildren<MonoBehaviour>(true))
                if (component != null) component.enabled = false;
            if (disableAnimators)
                foreach (var animator in instance.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
            foreach (var audio in instance.GetComponentsInChildren<AudioSource>(true)) audio.enabled = false;
            return instance;
        }

        private BattleViewModelPrefab ResolveModel(int id)
        {
            if (!_models.TryGetValue(id, out var model))
                _models[id] = model = new BattleViewModelPrefabResolver().Resolve(Configs, id);
            return model;
        }

        private (GameObject Prefab, VfxDTO Config) ResolveEffect(int id)
        {
            if (id <= 0) return default;
            if (_effects.TryGetValue(id, out var effect)) return effect;
            if (_vfx.TryGet(id, out var config))
            {
                var resource = string.IsNullOrEmpty(config.ResourceKey) ? config.Resource : config.ResourceKey;
                if (!string.IsNullOrEmpty(resource)) effect = (new BattleVfxResourcePrefabLoader().Load(resource), config);
            }
            _effects[id] = effect;
            return effect;
        }

        private TextAsset ResolveSkillTimeline(int skillId)
        {
            if (!_skillTimelines.TryGetValue(skillId, out var timeline))
                _skillTimelines[skillId] = timeline = Resources.Load<TextAsset>($"moba/action_timeline/skill_{skillId}.moba.presentation");
            return timeline;
        }

        private GameObject ResolveSampledTimelinePrefab(string resource)
        {
            if (_sampledTimelinePrefabs.TryGetValue(resource, out var prefab)) return prefab;
            prefab = new BattleVfxResourcePrefabLoader().Load(resource);
            if (prefab != null && !prefab.TryGetComponent<UnityTimelineSampledAnimation>(out _) &&
                prefab.GetComponentInChildren<ParticleSystem>(true) == null) prefab = null;
            _sampledTimelinePrefabs[resource] = prefab;
            return prefab;
        }

        private int ProjectileEffect(int template, int kind)
        {
            var config = Configs.GetProjectile(template);
            if (kind == (int)ProjectileEventKind.Spawn && config?.UsesFlightArcCue == true) return 0;
            return BattleProjectileVfxResolver.ResolveConfiguredSnapshotVfxId(config, kind == (int)ProjectileEventKind.Phase
                ? ProjectilePresentationEventKind.Spawn : (ProjectilePresentationEventKind)kind);
        }

        private static bool IsProjectile(int kind) => kind == (int)SpawnEntityKind.Projectile;
        private static Vector3 Position(AbilityKit.Network.Battle.Projection.ActorProjectionData pose) => new(pose.PosX, pose.PosY, pose.PosZ);
        private static Quaternion Rotation(AbilityKit.Network.Battle.Projection.ActorProjectionData pose) => new(pose.RotX, pose.RotY, pose.RotZ, pose.RotW);
        private static void DestroyEffect(EffectView effect) => Object.DestroyImmediate(effect.Instance);

        /// <summary>
        /// 释放窗口自己持有的预览场景、材质和实例，不清理全局资源。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Reset();
            _renderer.Cleanup();
            if (_groundMaterial != null) Object.DestroyImmediate(_groundMaterial);
            if (_grayActorMaterial != null) Object.DestroyImmediate(_grayActorMaterial);
        }
    }
}
#endif
