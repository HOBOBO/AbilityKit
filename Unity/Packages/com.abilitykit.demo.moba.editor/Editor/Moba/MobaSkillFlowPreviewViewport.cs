using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using AbilityKit.ActionSchema;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Game.Battle.Component;
using AbilityKit.Game.Battle.Moba.Config;
using AbilityKit.Game.Battle.Vfx;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Battle.Presentation.Timeline;
using AbilityKit.Game.Platform.Unity.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 主时间轴独占的隔离视口，只采样作者时间，不运行战斗、HFSM 或规则。
    /// </summary>
    internal sealed class MobaSkillFlowPreviewViewport : IDisposable
    {
        private const long PreviewCast = 1;
        private const string CastingPath = "life/alive/action/casting";
        private readonly PreviewRenderUtility _scene;
        private readonly CharacterPresentationActionRunner _reference;
        private readonly MobaSkillPresentationCastDriver _driver;
        private readonly GameObject _floor;
        private readonly Material _floorMaterial;
        private readonly GameObject _actor;
        private readonly Animator _animator;
        private readonly int _skillId;
        private readonly float _height;
        private readonly UnityPresentationOrderingAdapter _ordering = new();
        private readonly Dictionary<string, GameObject> _prefabs = new();
        private readonly HashSet<string> _warnings = new();
        private readonly List<(ClipDto Clip, PresentationPlaybackSpec Playback, float Offset, float Length)> _actions = new();
        private readonly List<Effect> _effects = new();
        private int _lastMs = -1;
        private string _state;
        private int _layer = -1;
        private bool _disposed;

        private sealed class PresentationSink : IMobaSkillPresentationTimelineSink, IMobaSkillPresentationRequestSink
        {
            private readonly MobaSkillFlowPreviewViewport _viewport;

            internal PresentationSink(MobaSkillFlowPreviewViewport viewport) => _viewport = viewport;

            public void OnClipStart(long castId, GroupDto group, ClipDto clip, float offset) { }

            public void OnPresentationRequest(in PresentationRequest request, GroupDto group, ClipDto clip, float offset) =>
                _viewport.AddClip(in request, group, clip, offset);

            public void OnTimelineStop(long castId) => _viewport.ClearClips();
        }

        private sealed class Effect
        {
            internal GameObject Instance;
            internal UnityTimelineSampledAnimation Animation;
            internal ParticleSystem[] Particles;
            internal PresentationRequest Request;
            internal ClipDto Clip;
            internal Vector3 BaseScale;
        }

        internal bool HasActor => _actor != null;
        internal Vector3 ActorPosition => HasActor ? _actor.transform.position : Vector3.zero;
        internal string Pose { get; private set; }
        internal int ActiveEffects => _effects.Count;
        internal string Warnings => string.Join("；", _warnings);

        internal MobaSkillFlowPreviewViewport(int modelId, int skillId, string presentation, bool sampleCastReference)
        {
            _skillId = skillId;
            var model = modelId > 0 ? new BattleViewModelPrefabResolver().Resolve(MobaConfigLoader.LoadDefault(), modelId) : default;
            if (!model.HasPrefab)
            {
                _warnings.Add(modelId > 0 ? $"模型 #{modelId} 的预制体缺失" : "无法确定唯一的角色模型");
                return;
            }
            _scene = new PreviewRenderUtility();
            try
            {
                var camera = _scene.camera;
                camera.orthographic = true;
                camera.depthTextureMode |= DepthTextureMode.Depth;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.075f, 0.10f, 0.14f);
                _scene.lights[0].intensity = 1.4f;
                _scene.lights[0].transform.rotation = Quaternion.Euler(48f, -25f, 0f);
                _scene.lights[1].intensity = 0.7f;
                _scene.ambientColor = Color.gray;

                _actor = BattlePreviewStage.InstantiatePreviewPrefab(_scene, model.Prefab);
                _actor.transform.localScale *= model.Scale > 0f ? model.Scale : 1f;
                _actor.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                _animator = _actor.GetComponentInChildren<Animator>();
                var bounds = new Bounds(Vector3.zero, Vector3.zero);
                foreach (var renderer in _actor.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(renderer.bounds);
                _height = Mathf.Max(0.9f, bounds.size.y);
                if (sampleCastReference)
                    _reference = new CharacterPresentationActionRunner(CharacterPresentationActionCatalog
                        .Load(new ResourcesTextAssetLoader()).CreateForEntityCode(modelId));
                if (!string.IsNullOrEmpty(presentation))
                {
                    var templates = new MobaPresentationTemplateResolver();
                    templates.SetCastFrame(PreviewCast, new CastPresentationFrame(0f, 0f, 0f, 0f, 0f, 1f));
                    _driver = new MobaSkillPresentationCastDriver(presentation, new PresentationSink(this), templates);
                }

                var shader = Shader.Find("Standard");
                if (shader != null)
                {
                    _floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    _scene.AddSingleGO(_floor);
                    Object.DestroyImmediate(_floor.GetComponent<Collider>());
                    _floorMaterial = new Material(shader) { color = new Color(0.23f, 0.30f, 0.36f) };
                    _floor.GetComponent<Renderer>().sharedMaterial = _floorMaterial;
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Sample(MobaSkillFlowCompositePreview.Snapshot snapshot, MobaSkillFlowCompositePreview.Sample sample)
        {
            if (!HasActor || _lastMs == sample.TimeMs) return;
            _lastMs = sample.TimeMs;
            var seconds = sample.TimeMs / 1000f;
            if (_driver != null)
            {
                try { _driver.Seek(PreviewCast, seconds); }
                catch (InvalidDataException error) { _warnings.Add(error.Message); }
            }
            _actor.transform.position = Vector3.forward * sample.ActorDistance;
            SamplePose(seconds, sample.TimeMs, snapshot.CastActionRequestMs ?? 0);
            for (var index = _effects.Count - 1; index >= 0; index--)
            {
                var effect = _effects[index];
                var offset = seconds - effect.Clip.start;
                if (offset < 0f || offset >= effect.Clip.length)
                {
                    Object.DestroyImmediate(effect.Instance);
                    _effects.RemoveAt(index);
                    continue;
                }
                PlaceEffect(effect, snapshot);
                effect.Animation?.Sample(offset);
                BattlePreviewStage.SampleParticles(effect.Particles, offset * effect.Request.Playback.Speed);
            }
        }

        private void SamplePose(float seconds, int milliseconds, int castActionRequestMs)
        {
            Pose = null;
            for (var index = _actions.Count - 1; index >= 0; index--)
            {
                var action = _actions[index];
                var offset = seconds - action.Clip.start;
                if (offset < 0f || offset >= action.Clip.length)
                {
                    _actions.RemoveAt(index);
                    continue;
                }
                if (Pose != null) continue;
                var normalized = action.Playback.NormalizedTime +
                    (offset - action.Offset) * action.Playback.Speed / action.Length;
                if (SetPose(action.Playback.ClipKey, action.Playback.TrackIndex, Mathf.Clamp01(normalized)))
                    Pose = "ActionEditor · " + action.Playback.ClipKey;
                else
                    _warnings.Add("模型找不到导出的动作：" + action.Playback.ClipKey);
            }

            if (Pose == null && _reference != null && milliseconds >= castActionRequestMs)
            {
                var rate = MobaSkillFlowCompositePreview.SampleRate;
                var frame = Mathf.RoundToInt((milliseconds - castActionRequestMs) * rate / 1000f);
                var intent = _reference.Evaluate(CastingPath, PreviewCast, frame, frame, rate, skillId: _skillId);
                if (intent is { } action && action.DurationSeconds > 0f)
                {
                    var progress = action.LocalFrame / (rate * action.DurationSeconds);
                    if (SetPose(action.AnimatorState, action.Layer, action.Loop ? progress : Mathf.Clamp01(progress)))
                        Pose = "HFSM 施法绑定参考 · " + action.AnimatorState;
                }
            }

            if (Pose == null && _state != null)
            {
                _animator.Rebind();
                _animator.Update(0f);
                _state = null;
                _layer = -1;
            }
        }

        private bool SetPose(string state, int layer, float normalized)
        {
            if (BattlePreviewStage.FindAnimatorState(_animator, state, layer) is not int hash) return false;
            if (_state != null && (_state != state || _layer != layer)) _animator.Rebind();
            BattlePreviewStage.SampleAnimatorState(_animator, hash, layer, normalized);
            _state = state;
            _layer = layer;
            return true;
        }

        private void PlaceEffect(Effect effect, MobaSkillFlowCompositePreview.Snapshot snapshot)
        {
            var request = effect.Request;
            var attachment = request.Attachment;
            var target = attachment.IsAttached
                ? UnityPresentationTransformUtility.ResolveSocket(_actor.transform, in attachment) : null;
            var visual = effect.Instance.transform;
            var position = request.Position;
            var rotation = request.Rotation;
            visual.SetPositionAndRotation(new Vector3(position.X, position.Y, position.Z),
                new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W));
            if (target != null)
            {
                var attachedPosition = UnityPresentationTransformUtility.ResolvePosition(target, in attachment);
                if (!request.FollowAttachment)
                {
                    var atStart = MobaSkillFlowCompositePreview.DistanceAt(snapshot, Mathf.RoundToInt(effect.Clip.start * 1000f));
                    attachedPosition += Vector3.forward * atStart - _actor.transform.position;
                }
                visual.SetPositionAndRotation(attachedPosition, target.rotation);
            }
            var radius = request.Radius > 0f && !float.IsInfinity(request.Radius) ? request.Radius : 1f;
            var inherited = target != null && request.FollowAttachment &&
                request.ParentScaleMode == PresentationParentScaleMode.Inherit ? target.lossyScale : Vector3.one;
            UnityPresentationTransformUtility.ApplyWorldScale(visual, effect.BaseScale * (request.Scale * radius), inherited);
        }

        internal void Draw(Rect rect, float travel)
        {
            if (!HasActor || rect.width < 2f || rect.height < 2f) return;
            var focus = new Vector3(0f, _height * 0.45f, travel * 0.5f);
            var camera = _scene.camera;
            camera.orthographicSize = Mathf.Max(_height * 0.83f, (travel * 0.45f + _height) / Mathf.Min(2f, rect.width / rect.height));
            var range = Mathf.Max(7f, travel + _height * 4f);
            camera.transform.position = focus + new Vector3(0.87f, 0.65f, 0.48f).normalized * range;
            camera.farClipPlane = range * 3f;
            camera.transform.LookAt(focus);
            if (_floor != null)
            {
                _floor.transform.position = new Vector3(0f, -0.08f, travel * 0.5f);
                _floor.transform.localScale = new Vector3(Mathf.Max(2.6f, _height), 0.1f, travel + Mathf.Max(2.6f, _height));
            }
            _scene.BeginPreview(rect, GUIStyle.none);
            try { _scene.Render(true); }
            finally { _scene.EndAndDrawPreview(rect); }
        }

        private void AddClip(in PresentationRequest request, GroupDto group, ClipDto clip, float offset)
        {
            if (!request.IsValid || clip.length <= 0f) return;
            if (group.actorId != 0 || (request.Attachment.IsAttached && request.Attachment.ActorId != 0))
            {
                _warnings.Add("跳过需要其他演员的演出片段");
                return;
            }
            if (request.AssetKind == PresentationAssetKind.Animation)
            {
                var length = clip.args.TryGetValue("clipLength", out var text) &&
                    float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
                    !float.IsInfinity(value) && value >= 0f ? value : clip.length;
                _actions.Add((clip, request.Playback, offset, Mathf.Max(0.0001f, length)));
                return;
            }

            if (request.Attachment.Kind == PresentationAttachmentKind.Socket && !request.FollowAttachment)
            {
                _warnings.Add("跳过需要固定在出生帧骨骼姿态的特效：" + request.ResourceKey);
                return;
            }
            if (request.Attachment.IsAttached && UnityPresentationTransformUtility.ResolveSocket(_actor.transform, request.Attachment) == null)
            {
                _warnings.Add("找不到特效挂点：" + request.ResourceKey);
                return;
            }
            if (!_prefabs.TryGetValue(request.ResourceKey, out var prefab))
                _prefabs[request.ResourceKey] = prefab = new BattleVfxResourcePrefabLoader().Load(request.ResourceKey);
            if (prefab == null || (!prefab.TryGetComponent<UnityTimelineSampledAnimation>(out _) &&
                                   prefab.GetComponentInChildren<ParticleSystem>(true) == null))
            {
                _warnings.Add("特效缺失或不支持定帧：" + request.ResourceKey);
                return;
            }

            var instance = BattlePreviewStage.InstantiatePreviewPrefab(_scene, prefab);
            var particles = BattlePreviewStage.PrepareParticles(instance);
            foreach (var particle in particles)
            {
                var main = particle.main;
                main.simulationSpeed = 1f;
            }
            _ordering.Apply(instance, request.Attachment.IsAttached ? _actor : null, request.Ordering);
            _effects.Add(new Effect
            {
                Instance = instance, Animation = instance.GetComponent<UnityTimelineSampledAnimation>(),
                Particles = particles, Clip = clip, Request = request, BaseScale = instance.transform.localScale,
            });
        }

        private void ClearClips()
        {
            foreach (var effect in _effects) Object.DestroyImmediate(effect.Instance);
            _effects.Clear();
            _actions.Clear();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _driver?.Stop();
            if (_actor != null) Object.DestroyImmediate(_actor);
            if (_floor != null) Object.DestroyImmediate(_floor);
            if (_floorMaterial != null) Object.DestroyImmediate(_floorMaterial);
            _scene?.Cleanup();
        }
    }
}
