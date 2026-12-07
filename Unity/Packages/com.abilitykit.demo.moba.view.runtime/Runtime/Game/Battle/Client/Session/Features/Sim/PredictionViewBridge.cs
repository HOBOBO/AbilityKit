using System.Collections.Generic;
using AbilityKit.Game.Battle.Component;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.World.ECS;
using UnityEngine;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 将模拟世界的角色投影写入表现世界。主视图保留快照驱动的实体生命周期，
    /// 帧同步纠正可直接补写已有角色的姿态；独立对照视图可以维护自己的角色集合。
    /// </summary>
    internal sealed class PredictionViewBridge : IActorProjectionConsumer
    {
        private readonly IECWorld _viewWorld;
        private readonly BattleEntityLookup _viewLookup;
        private readonly BattleContext _viewContext;
        private readonly Vector3 _offset;
        private readonly List<ActorProjectionData> _buffer = new List<ActorProjectionData>(128);
        private readonly HashSet<int> _activeActors = new HashSet<int>();
        private readonly HashSet<int> _currentActors = new HashSet<int>();
        private readonly List<int> _removedActors = new List<int>();
        private readonly Dictionary<IEntityId, Vector3> _publishedPositions = new Dictionary<IEntityId, Vector3>();

        public PredictionViewBridge(IECWorld viewWorld, BattleEntityLookup viewLookup,
            BattleContext viewContext = null, Vector3 offset = default)
        {
            _viewWorld = viewWorld;
            _viewLookup = viewLookup;
            _viewContext = viewContext;
            _offset = offset;
        }

        public void SyncAllActors(IActorProjectionProducer producer)
        {
            if (producer == null || _viewContext?.EntityFactory == null) return;
            producer.ExtractAll(_buffer);
            _currentActors.Clear();
            foreach (var data in _buffer)
            {
                if (data.ActorId <= 0 || !data.Has(ActorProjectionFields.Core)) continue;
                _currentActors.Add(data.ActorId);
                if (!_activeActors.Contains(data.ActorId) ||
                    !_viewLookup.TryResolve(_viewWorld, new BattleNetId(data.ActorId), out _))
                {
                    var spawn = producer.ExtractSpawn(data.ActorId);
                    if (!spawn.Has(ActorProjectionFields.Spawn)) continue;
                    ApplyActor(in spawn);
                    _activeActors.Add(data.ActorId);
                }
                ApplyActor(in data);
            }

            _removedActors.Clear();
            foreach (var actorId in _activeActors)
                if (!_currentActors.Contains(actorId)) _removedActors.Add(actorId);
            foreach (var actorId in _removedActors) RemoveActor(actorId, 0);
        }

        public void ClearActors()
        {
            _removedActors.Clear();
            _removedActors.AddRange(_activeActors);
            foreach (var actorId in _removedActors) RemoveActor(actorId, 0);
            _buffer.Clear();
            _currentActors.Clear();
        }

        internal void FindSettledPoseCorrections(IActorProjectionProducer producer, HashSet<int> correctedActors)
        {
            producer.ExtractAll(_buffer);
            foreach (var data in _buffer)
            {
                if (!TryResolveExistingActor(in data, out var entity) ||
                    !_publishedPositions.TryGetValue(entity.Id, out var oldPosition)) continue;
                var correctedPosition = new Vector3(data.PosX, data.PosY, data.PosZ) + _offset;
                if ((correctedPosition - oldPosition).sqrMagnitude > 0.000025f)
                    correctedActors.Add(data.ActorId);
            }
        }

        internal void PublishSettledActorTransforms(IActorProjectionProducer producer)
        {
            if (producer == null || _viewWorld == null || _viewLookup == null) return;
            _publishedPositions.Clear();
            producer.ExtractAll(_buffer);
            foreach (var data in _buffer)
            {
                if (!TryResolveExistingActor(in data, out var entity)) continue;
                ApplyTransform(in data, in entity);
                _publishedPositions[entity.Id] = new Vector3(data.PosX, data.PosY, data.PosZ) + _offset;
            }
        }

        private bool TryResolveExistingActor(in ActorProjectionData data, out IEntity entity)
        {
            entity = default;
            return _viewWorld != null && _viewLookup != null && data.Has(ActorProjectionFields.Core) &&
                _viewLookup.TryResolve(_viewWorld, new BattleNetId(data.ActorId), out entity);
        }

        /// <summary>
        /// 将本地玩家的预测覆盖到主视图，不更新远端角色。
        /// </summary>
        /// <param name="producer">预测 world 的投影生产方（从 world Services 解析）</param>
        /// <param name="localActorId">本地玩家的 actorId</param>
        public void SyncLocalPlayer(IActorProjectionProducer producer, int localActorId)
        {
            if (producer == null || localActorId <= 0) return;

            var data = producer.ExtractFull(localActorId);
            if (!data.Has(ActorProjectionFields.Core)) return;

            ApplyActor(in data);
        }

        /// <summary>
        /// 将投影数据覆写到 view EntityWorld 中对应实体的 transform
        /// （优先于 snapshot 写入的值——本地玩家走预测）。
        /// </summary>
        public void ApplyActor(in ActorProjectionData data)
        {
            if (_viewWorld == null || _viewLookup == null) return;

            var netId = new BattleNetId(data.ActorId);
            if (!_viewLookup.TryResolve(_viewWorld, netId, out var viewEntity))
            {
                if (_viewContext?.EntityFactory == null || !data.Has(ActorProjectionFields.Spawn)) return;
                viewEntity = data.Kind == (int)SpawnEntityKind.Projectile
                    ? _viewContext.EntityFactory.CreateProjectile(netId, new BattleNetId(data.OwnerNetId), data.Code)
                    : data.Kind == (int)SpawnEntityKind.Minion
                        ? _viewContext.EntityFactory.CreateMinion(netId, data.Code)
                    : data.Kind == (int)SpawnEntityKind.Summon
                        ? _viewContext.EntityFactory.CreateSummon(netId, data.Code, new BattleNetId(data.OwnerNetId))
                        : data.Kind == (int)SpawnEntityKind.Building
                            ? _viewContext.EntityFactory.CreateBuilding(netId, data.Code)
                            : _viewContext.EntityFactory.CreateCharacter(netId, data.Code);
            }

            ApplyTransform(in data, in viewEntity);
            if (_viewContext != null &&
                viewEntity.TryGetRef(out BattleCharacterComponent character) && character != null)
            {
                if (data.Has(ActorProjectionFields.TeamId)) character.TeamId = data.TeamId;
                if (data.Has(ActorProjectionFields.Hp))
                {
                    character.Hp = data.Hp;
                    character.HpMax = data.HpMax;
                }
                if (data.Has(ActorProjectionFields.Spawn)) character.ModelId = data.Code;
            }
        }

        private void ApplyTransform(in ActorProjectionData data, in IEntity entity)
        {
            if (!entity.TryGetRef(out BattleTransformComponent viewTransform) || viewTransform == null) return;
            viewTransform.Position = new Vector3(data.PosX, data.PosY, data.PosZ) + _offset;
            viewTransform.Forward = RotationToForward(data.RotX, data.RotY, data.RotZ, data.RotW);
            _viewContext?.DirtyEntities?.Add(entity.Id);
        }

        /// <summary>
        /// The primary view keeps snapshot-owned entities; an independent view owns its actors.
        /// </summary>
        public void RemoveActor(int actorId, int frame)
        {
            if (_viewContext == null || actorId <= 0) return;
            var netId = new BattleNetId(actorId);
            if (_viewLookup.TryResolve(_viewWorld, netId, out var entity) && entity.IsValid)
                entity.Destroy();
            _viewLookup.Unbind(netId);
            _activeActors.Remove(actorId);
        }

        // forward = q * (0,0,1)，与 Transform3.Forward = Rotation.Rotate(Vec3.Forward) 同语义
        private static Vector3 RotationToForward(float x, float y, float z, float w)
        {
            return new Vector3(
                2f * (x * z + w * y),
                2f * (y * z - w * x),
                1f - 2f * (x * x + y * y));
        }
    }
}
