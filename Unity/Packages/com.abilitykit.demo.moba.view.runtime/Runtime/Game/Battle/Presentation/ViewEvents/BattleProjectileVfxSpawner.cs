using AbilityKit.Game.Battle.Vfx;
using AbilityKit.Game.Battle.Component;
using UnityEngine;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Share;
using EC = AbilityKit.World.ECS;

namespace AbilityKit.Game.Flow.Battle.ViewEvents
{
    internal sealed class BattleProjectileVfxSpawner
    {
        private readonly EC.IECWorld _world;
        private readonly BattleVfxManager _vfx;
        private readonly EC.IEntity _vfxNode;
        private readonly BattleVfxPresentationService _presentation;
        private readonly Dictionary<int, EC.IEntityId> _phaseHandles = new Dictionary<int, EC.IEntityId>();
        private BattleProjectilePhaseAnimation _phaseAnimation;

        public BattleProjectileVfxSpawner(EC.IECWorld world, BattleVfxManager vfx, in EC.IEntity vfxNode)
        {
            _world = world;
            _vfx = vfx;
            _vfxNode = vfxNode;
            _presentation = new BattleVfxPresentationService(world, vfx, in vfxNode);
        }

        public bool CanSpawn
        {
            get
            {
                if (_world == null) return false;
                if (_vfx == null) return false;
                if (!_vfxNode.IsValid) return false;
                return true;
            }
        }

        public bool TrySpawn(in BattleProjectileVfxSpawnSpec spec, bool retainLifecycle = false)
        {
            if (!CanSpawn) return false;
            if (!spec.IsValid) return false;
            retainLifecycle |= spec.PlayProjectileSpawn;
            if (retainLifecycle && spec.FollowTargetActorId > 0 && _phaseHandles.TryGetValue(spec.FollowTargetActorId, out var existing) &&
                _world.IsAlive(existing)) return true;

            var attachment = spec.FollowTargetActorId > 0
                ? new PresentationAttachment(PresentationAttachmentKind.Projectile, spec.FollowTargetActorId)
                : default;
            if (!_vfx.TryCreatePresentationRequest(
                spec.VfxId,
                "projectile:" + spec.FollowTargetActorId + ":" + spec.VfxId,
                new PresentationVector3(spec.Position.x, spec.Position.y, spec.Position.z),
                out var request,
                attachment,
                new PresentationRotation(spec.Rotation.x, spec.Rotation.y, spec.Rotation.z, spec.Rotation.w),
                scale: 1f)) return false;
            if (!_presentation.TryPlay(in request, spec.FollowTarget, out var handle)) return false;
            if (retainLifecycle && spec.FollowTargetActorId > 0) _phaseHandles[spec.FollowTargetActorId] = handle;
            if (spec.PlayProjectileSpawn) PlayProjectileSpawn(in handle);
            return true;
        }

        public bool HasPhaseBinding(in ProjectileEventData entry)
        {
            _phaseAnimation ??= new BattleProjectilePhaseAnimation();
            return _phaseAnimation.Find(entry.ProfileId, entry.StatePath) != null;
        }

        internal bool TryRetainFlight(int actorId, out EC.IEntityId handle, out Transform transform)
        {
            transform = null;
            if (!_phaseHandles.TryGetValue(actorId, out handle) || !_world.IsAlive(handle)) return false;
            var entity = _world.Wrap(handle);
            if (!entity.TryGetRef(out BattlePresentationLifetimeComponent lifetime) || lifetime == null ||
                !entity.TryGetRef(out BattleViewGameObjectComponent view) || view?.GameObject == null) return false;
            lifetime.RetainProjectileFlight = true;
            transform = view.GameObject.transform;
            return true;
        }

        public bool ApplyPhase(in ProjectileEventData entry)
        {
            _phaseAnimation ??= new BattleProjectilePhaseAnimation();
            var binding = _phaseAnimation.Find(entry.ProfileId, entry.StatePath);
            if (binding == null || !_phaseHandles.TryGetValue(entry.ProjectileActorId, out var handle) ||
                !_world.IsAlive(handle)) return false;
            var entity = _world.Wrap(handle);
            if (!entity.TryGetRef(out BattleViewGameObjectComponent view) || view.GameObject == null) return false;
            return BattleProjectilePhaseAnimation.Sample(
                view.GameObject.GetComponentsInChildren<Animator>(true), binding, entry.LocalSeconds);
        }

        public void ClearPhaseHandles()
        {
            foreach (var actorId in new List<int>(_phaseHandles.Keys)) StopFollowingActor(actorId);
            _phaseHandles.Clear();
        }

        private void PlayProjectileSpawn(in EC.IEntityId handle)
        {
            if (!_world.IsAlive(handle)) return;
            var entity = _world.Wrap(handle);
            if (!entity.TryGetRef(out BattleViewGameObjectComponent view) || view.GameObject == null) return;

            PlayProjectileSpawn(view.GameObject);
        }

        internal static void PlayProjectileSpawn(GameObject visual)
        {
            var animators = visual.GetComponentsInChildren<Animator>(true);
            for (var animatorIndex = 0; animatorIndex < animators.Length; animatorIndex++)
            {
                var animator = animators[animatorIndex];
                if (animator.runtimeAnimatorController == null) continue;
                var parameters = animator.parameters;
                for (var parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
                {
                    var parameter = parameters[parameterIndex];
                    if (!IsProjectileSpawnTrigger(parameter.type, parameter.name)) continue;
                    animator.SetTrigger(parameter.nameHash);
                    break;
                }
            }
        }

        internal static bool IsProjectileSpawnTrigger(AnimatorControllerParameterType type, string name)
        {
            return type == AnimatorControllerParameterType.Trigger && name == "ProjectileSpawn";
        }

        public int StopFollowingActor(int projectileActorId)
        {
            _phaseHandles.Remove(projectileActorId);
            if (_vfx == null) return 0;
            if (!_vfxNode.IsValid) return 0;
            if (projectileActorId <= 0) return 0;

            return _vfx.DestroyVfxByFollowTargetActorId(_vfxNode, projectileActorId);
        }
    }

    /// <summary>
    /// 从已发布的阶段绑定按逻辑时间采样投射物动画，供正式表现和隔离视口共用。
    /// </summary>
    internal sealed class BattleProjectilePhaseAnimation
    {
        private readonly ActorStatePresentationBinding[] _bindings;

        internal BattleProjectilePhaseAnimation()
        {
            var text = Resources.Load<TextAsset>("moba/actor_state_presentations");
            _bindings = text != null ? ActorStatePresentationBinding.Load(text.text) : System.Array.Empty<ActorStatePresentationBinding>();
        }

        internal ActorStatePresentationBinding Find(string profileId, string statePath)
        {
            foreach (var binding in _bindings)
                if (binding.ProfileId == profileId && binding.StatePath == statePath) return binding;
            return null;
        }

        internal static bool Sample(Animator[] animators, ActorStatePresentationBinding binding, float localSeconds,
            bool preview = false)
        {
            var normalized = Mathf.Clamp01(localSeconds / binding.PlaybackDurationSeconds);
            var hash = Animator.StringToHash(binding.AnimatorState);
            var applied = false;
            foreach (var animator in animators)
            {
                if (animator.runtimeAnimatorController == null || !animator.HasState(0, hash)) continue;
                if (preview)
                {
                    animator.applyRootMotion = false;
                    animator.fireEvents = false;
                    animator.enabled = true;
                }
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.speed = 0;
                animator.Play(hash, 0, normalized);
                animator.Update(0);
                applied = true;
            }
            return applied;
        }
    }
}
