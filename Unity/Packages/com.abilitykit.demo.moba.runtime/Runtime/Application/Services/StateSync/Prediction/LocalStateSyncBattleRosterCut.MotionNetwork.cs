using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.World;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    internal sealed partial class LocalStateSyncBattleRosterCut
    {
        /// <summary>
        /// 完整帧末捕获有限运动和碰撞覆盖。空弹体单元仅保留该领域的空名单与分配器，
        /// 不创建弹体、Cast 或 retain，也不据此推断 Motion 的所有权。
        /// </summary>
        internal static LocalStateSyncBattleRosterCut CaptureFiniteMotion(EntitasWorld world,
            in LocalStateSyncCastStamp stamp, GatewayStateSyncActorSnapshot[] rows, int mask, bool networkProjection = false)
        {
            var cut = CaptureWithFlight(world, in stamp, rows, mask, networkProjection: networkProjection);
            cut._motionCollision = LocalStateSyncMotionCollisionCut.Capture(world.Services);
            return cut;
        }

        internal byte[] WriteMotionNetwork(string fingerprint)
        {
            if (_motionCollision == null) throw new InvalidOperationException("有限运动缺少显式碰撞覆盖。");
            var payload = new MobaSkillRecoveryPayloadV2
            {
                Version = MobaSkillRecoveryMotionCodec.Version, Baseline = CreateNetworkBaseline(fingerprint, finiteMotion: true),
                Sources = _motion.WriteFiniteSources(), Bindings = _motion.WriteFiniteBindings(),
                BroadphaseType = _motionCollision.Broadphase, GridCellSize = _motionCollision.GridCellSize,
                Colliders = _motionCollision.Colliders.ToArray()
            };
            ValidateFiniteMotion(payload, in _stamp);
            return MobaSkillRecoveryMotionCodec.Encode(in payload);
        }

        private static void ValidateFiniteMotion(MobaSkillRecoveryPayloadV2 value, in LocalStateSyncCastStamp stamp)
        {
            var baseline = value.Baseline;
            if (baseline.Casts.Length != 0 || baseline.Projectiles.Length != 0 || baseline.RetiredLinks.Length != 0 ||
                value.Bindings.Length != baseline.Roles.Length || value.Colliders.Length != baseline.Roles.Length ||
                !value.Colliders.Select(collider => collider.ActorId).SequenceEqual(baseline.ColliderActorOrder))
                throw new InvalidOperationException("有限运动含有未覆盖的施法、弹体或碰撞名单。");
            var contexts = baseline.Contexts.ToDictionary(context => context.ContextId);
            var sourceIds = new HashSet<int>();
            foreach (var source in value.Sources)
            {
                LocalStateSyncMotionValues.Read(in source);
                var origin = source.Source;
                if (source.OwnerActorId != stamp.Scope.ActorId || source.TargetActorId != source.OwnerActorId ||
                    source.SourceActorId != source.OwnerActorId || source.ModifierSourceId >= baseline.NextSourceId ||
                    !sourceIds.Add(source.ModifierSourceId) || source.BornFrame <= 0 || source.BornFrame > stamp.Tick ||
                    !contexts.TryGetValue(source.SourceContextId, out var node) || node.CreatedFrame > source.BornFrame ||
                    origin.SourceActorId != source.SourceActorId || origin.SourceContextId != source.SourceContextId ||
                    origin.Frame < 0 || origin.Frame > source.BornFrame || origin.ConfigId < 0 || origin.TriggerId < 0 ||
                    (origin.TargetActorId != 0 && !baseline.Roles.Any(role => role.ActorId == origin.TargetActorId)) ||
                    (origin.RuntimeId == 0 ? origin.RuntimeGeneration != 0 || origin.RuntimeRootContextId != 0 :
                        origin.RuntimeId < 0 || origin.RuntimeId >= baseline.NextRuntimeId || origin.RuntimeGeneration <= 0 ||
                        origin.RuntimeGeneration >= baseline.NextGeneration || !contexts.ContainsKey(origin.RuntimeRootContextId)))
                    throw new InvalidOperationException("运动来源、出生或历史施法身份不匹配。");
                foreach (var context in new[] { origin.ParentContextId, origin.RootContextId, origin.OwnerContextId })
                    if (context != 0 && !contexts.ContainsKey(context))
                        throw new InvalidOperationException("运动来源缺少上下文依赖。");
                if (node.SourceActorId != source.SourceActorId ||
                    (origin.RootContextId != 0 && origin.RootContextId != node.RootContextId && origin.RootContextId != node.ContextId))
                    throw new InvalidOperationException("运动来源与上下文图的角色或根不一致。");
            }
            var used = new HashSet<int>();
            for (var index = 0; index < baseline.Roles.Length; index++)
            {
                var role = baseline.Roles[index]; var binding = value.Bindings[index];
                if (binding.ActorId != role.ActorId || binding.Order.Count(member => member == -1) != (role.Motion.HasIdleLocomotion ? 1 : 0))
                    throw new InvalidOperationException("运动角色、行走来源或顺序缺失。");
                foreach (var member in binding.Order)
                    if (member != -1 && (member < 0 || member >= value.Sources.Length || !used.Add(member) ||
                        value.Sources[member].OwnerActorId != role.ActorId))
                        throw new InvalidOperationException("运动来源重复、越界或绑定错误角色。");
                if (binding.HasDominantCollisionPolicy)
                {
                    var policy = LocalStateSyncMotionValues.Collision(in binding.DominantCollisionPolicy);
                    if (binding.CollisionMember < -1 || binding.CollisionMember >= value.Sources.Length ||
                        (binding.CollisionMember >= 0 && !binding.Order.Contains(binding.CollisionMember)))
                        throw new InvalidOperationException("运动碰撞策略的来源索引无效。");
                    if (binding.CollisionMember >= 0)
                    {
                        var motion = value.Sources[binding.CollisionMember].Motion;
                        if (!motion.HasCollisionPolicy || !policy.Equals(LocalStateSyncMotionValues.Collision(in motion.CollisionPolicy)))
                            throw new InvalidOperationException("主导碰撞策略与来源的冻结值不一致。");
                    }
                }
                else if (binding.CollisionMember != -1)
                    throw new InvalidOperationException("无主导策略却存在碰撞来源。");
                var collider = value.Colliders.SingleOrDefault(entry => entry.ActorId == role.ActorId);
                if (collider.ActorId != role.ActorId)
                    throw new InvalidOperationException("运动碰撞缺少对应角色。");
                if (role.ActorId != stamp.Scope.ActorId) LocalStateSyncSkillValues.ValidateIdleMotion(in role.Motion);
            }
            if (used.Count != value.Sources.Length) throw new InvalidOperationException("运动来源未完整绑定角色。");
            new LocalStateSyncMotionCollisionCut(value.BroadphaseType, value.GridCellSize, value.Colliders);
        }
    }
}
