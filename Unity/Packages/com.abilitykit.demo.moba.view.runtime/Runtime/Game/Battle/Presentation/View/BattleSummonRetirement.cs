using System.Collections.Generic;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Game.Battle.Component;
using AbilityKit.Game.Battle.Entity;
using UnityEngine;
using EC = AbilityKit.World.ECS;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 持有已经和战斗实体解绑的召唤物模型，只推进退场动作，不参与投影、输入或玩法结算。
    /// </summary>
    internal sealed class BattleSummonRetirement
    {
        private readonly BattleViewHandleStore _handles;
        private readonly BattleViewShellController _shells;
        private readonly List<Playback> _active = new List<Playback>();
        private CharacterPresentationActionCatalog _catalog;

        internal BattleSummonRetirement(BattleViewHandleStore handles, BattleViewShellController shells)
        {
            _handles = handles;
            _shells = shells;
        }

        internal void TryStart(EC.IEntity entity, ActorDespawnReason reason, ViewTimeline timeline)
        {
            if (reason != ActorDespawnReason.SummonTimeout && reason != ActorDespawnReason.SummonKilled) return;
            if (!_handles.TryGet(entity.Id, out var handle) || handle.Kind != BattleEntityKind.Summon ||
                handle.GameObject == null ||
                !entity.TryGetRef(out BattleEntityMetaComponent meta) || meta == null) return;

            _catalog ??= CharacterPresentationActionCatalog.Load(new ResourcesTextAssetLoader());
            if (!_catalog.TryGetAuthoredVariant(meta.EntityCode, "life/dead", "dead.play", out var action) ||
                action.Type != "play" || action.Loop || string.IsNullOrEmpty(action.AnimatorState) ||
                action.FrameCount <= 0 || action.Layer < 0 || (action.ModelId > 0 && action.ModelId != handle.ModelId)) return;
            var animator = handle.GameObject.GetComponentInChildren<Animator>();
            var hash = Animator.StringToHash(action.AnimatorState);
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null ||
                action.Layer >= animator.layerCount || !animator.HasState(action.Layer, hash)) return;

            var rate = action.FrameRate > 0 ? (float)action.FrameRate : _catalog.AuthoredFrameRate;
            var shell = _shells.Detach(handle);
            var actorHandle = shell.GetComponent<MonoViewHandle>();
            if (actorHandle != null) actorHandle.ActorId = 0;
            foreach (var behaviour in shell.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour is MonoCharacterHfsmView hfsm) hfsm.Bind(null, 0);
                if (behaviour is IFrameSeekableView seekable) timeline?.Unregister(seekable);
            }

            var playback = new Playback(shell, handle.ModelId, animator, hash, action.Layer, action.FrameCount / rate);
            _active.Add(playback);
        }

        internal void Tick(float deltaTime)
        {
            if (!(deltaTime > 0f)) return;
            for (var index = _active.Count - 1; index >= 0; index--)
            {
                var playback = _active[index];
                if (playback.Advance(deltaTime)) continue;
                _active.RemoveAt(index);
                playback.Release(_shells);
            }
        }

        internal void Clear()
        {
            foreach (var playback in _active) playback.Release(_shells);
            _active.Clear();
        }

        private sealed class Playback
        {
            private readonly GameObject _shell;
            private readonly int _modelId;
            private readonly Animator _animator;
            private readonly int _state;
            private readonly int _layer;
            private readonly float _duration;
            private readonly float _originalSpeed;
            private readonly bool _originalFireEvents;
            private readonly bool _originalRootMotion;
            private readonly AnimatorCullingMode _originalCullingMode;
            private readonly List<Collider> _colliders = new List<Collider>();
            private readonly List<Collider2D> _colliders2D = new List<Collider2D>();
            private float _elapsed;

            internal Playback(GameObject shell, int modelId, Animator animator, int state, int layer, float duration)
            {
                _shell = shell;
                _modelId = modelId;
                _animator = animator;
                _state = state;
                _layer = layer;
                _duration = duration;
                _originalSpeed = animator.speed;
                _originalFireEvents = animator.fireEvents;
                _originalRootMotion = animator.applyRootMotion;
                _originalCullingMode = animator.cullingMode;

                foreach (var collider in shell.GetComponentsInChildren<Collider>(true))
                {
                    if (!collider.enabled) continue;
                    collider.enabled = false;
                    _colliders.Add(collider);
                }
                foreach (var collider in shell.GetComponentsInChildren<Collider2D>(true))
                {
                    if (!collider.enabled) continue;
                    collider.enabled = false;
                    _colliders2D.Add(collider);
                }

                animator.fireEvents = false;
                if (_originalRootMotion) animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.speed = 0f;
                Sample(0f);
            }

            internal bool Advance(float deltaTime)
            {
                if (_shell == null || _animator == null || !_animator.isActiveAndEnabled) return false;
                _elapsed += deltaTime;
                Sample(Mathf.Clamp01(_elapsed / _duration));
                return _elapsed < _duration;
            }

            private void Sample(float normalizedTime)
            {
                _animator.Play(_state, _layer, normalizedTime);
                _animator.Update(0f);
            }

            internal void Release(BattleViewShellController shells)
            {
                if (_shell == null) return;
                _shell.SetActive(false);
                foreach (var collider in _colliders)
                    if (collider != null) collider.enabled = true;
                foreach (var collider in _colliders2D)
                    if (collider != null) collider.enabled = true;
                if (_animator != null)
                {
                    _animator.fireEvents = _originalFireEvents;
                    if (_originalRootMotion) _animator.applyRootMotion = true;
                    _animator.cullingMode = _originalCullingMode;
                    _animator.speed = _originalSpeed;
                }
                shells.ReleaseDetached(_shell, _modelId);
            }
        }
    }
}
