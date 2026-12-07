using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.World.DI;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    internal sealed partial class LocalStateSyncMotionRosterCut
    {
        internal int NetworkNextSourceId => _nextSourceId;
        internal MobaSkillRecoveryPose NetworkPose(int index) => LocalStateSyncSkillValues.Pose(in _actors[index].Transform);
        internal MobaSkillRecoveryMotion WriteNetwork(int index)
        {
            var actor = _actors[index];
            if (_sources.Length != 0 || _intervals.Length != 0 || _buffPositions.Length != 0 ||
                (_buffs != null && !_buffs.IsEmpty) || _castPosition.HasValue ||
                _pausedByTags.Length != 0 ||
                (actor.Locomotion.HasValue ? !actor.Order.SequenceEqual(new[] { -1 }) : actor.Order.Length != 0) ||
                (actor.Input.HasValue && actor.Input.Value != (0f, 0f)) ||
                (actor.Locomotion is { } idle && (!idle.Vector0.Equals(Vec3.Zero) || !idle.Vector1.Equals(Vec3.Zero) ||
                    idle.GroupId != MotionGroups.Locomotion || idle.Stacking != MotionStacking.Additive || !idle.IsActive ||
                    idle.Time != 0 || idle.TimeLeft != 0 || idle.Float1 != 0)) ||
                actor.Output.HasDominantCollisionPolicy || actor.CollisionMember >= 0)
                throw new InvalidOperationException($"N1 不覆盖活动运动、持续对象或移动输入：来源={_sources.Length}，" +
                    $"周期={_intervals.Length}，Buff={_buffPositions.Length}/{_buffs?.IsEmpty}，管线={_castPosition.HasValue}，" +
                    $"暂停={_pausedByTags.Length}，顺序={actor.Order.Length}，行走={actor.Locomotion.HasValue}，" +
                    $"输入={actor.Input}，碰撞={actor.Output.HasDominantCollisionPolicy}/{actor.CollisionMember}。");
            return WriteValues(actor);
        }

        private static MobaSkillRecoveryMotion WriteValues(ActorMotion actor)
        {
            var state = actor.State; var output = actor.Output;
            return new MobaSkillRecoveryMotion
            {
                PositionX = state.Position.X, PositionY = state.Position.Y, PositionZ = state.Position.Z,
                VelocityX = state.Velocity.X, VelocityY = state.Velocity.Y, VelocityZ = state.Velocity.Z,
                ForwardX = state.Forward.X, ForwardY = state.Forward.Y, ForwardZ = state.Forward.Z, Time = state.Time,
                DesiredX = output.DesiredDelta.X, DesiredY = output.DesiredDelta.Y, DesiredZ = output.DesiredDelta.Z,
                AppliedX = output.AppliedDelta.X, AppliedY = output.AppliedDelta.Y, AppliedZ = output.AppliedDelta.Z,
                NewVelocityX = output.NewVelocity.X, NewVelocityY = output.NewVelocity.Y, NewVelocityZ = output.NewVelocity.Z,
                NewForwardX = output.NewForward.X, NewForwardY = output.NewForward.Y, NewForwardZ = output.NewForward.Z,
                HasIdleLocomotion = actor.Locomotion.HasValue, IdleSpeed = actor.Locomotion?.Float0 ?? 0,
                IdlePriority = actor.Locomotion?.Priority ?? 0, IdleInputSpace = actor.Locomotion?.Index ?? 0,
                HasZeroMoveInput = actor.Input.HasValue,
                Policy = actor.Policy.Rules.Select(rule => new MobaSkillRecoveryPolicy
                    { Group = rule.SuppressorGroupId, Suppressed = rule.SuppressedGroupIds.ToArray() }).ToArray()
            };
        }

        internal static LocalStateSyncMotionRosterCut ReadNetwork(in LocalStateSyncCastStamp stamp, in MobaSkillRecoveryPayload payload)
            => ReadNetwork(in stamp, in payload, null);

        internal MobaSkillRecoveryMotion[] WriteFiniteValues(bool includeExecution = false)
        {
            if (_sources.Length > MobaSkillRecoveryMotionCodec.MaxSources || _intervals.Length != 0 ||
                !includeExecution && (_buffPositions.Length != 0 || (_buffs != null && !_buffs.IsEmpty) || _castPosition.HasValue) ||
                _pausedByTags.Length != _sources.Length + (includeExecution ? _buffPositions.Length + (_castPosition.HasValue ? 1 : 0) : 0) || _pausedByTags.Any(paused => paused) ||
                _liveHitCast.Any(live => live))
                throw new InvalidOperationException("有限运动名单含有未覆盖的持续对象、暂停或活动施法依赖。");
            foreach (var actor in _actors)
            {
                if ((actor.Input.HasValue && actor.Input.Value != (0f, 0f)) ||
                    (actor.Locomotion is { } idle && (!idle.Vector0.Equals(Vec3.Zero) || !idle.Vector1.Equals(Vec3.Zero) ||
                        idle.GroupId != MotionGroups.Locomotion || idle.Stacking != MotionStacking.Additive || !idle.IsActive ||
                        idle.Time != 0 || idle.TimeLeft != 0 || idle.Float1 != 0)))
                    throw new InvalidOperationException("有限运动不覆盖普通移动输入或活动行走来源。");
            }
            return _actors.Select(WriteValues).ToArray();
        }

        internal MobaSkillRecoveryManagedMotion[] WriteFiniteSources() => _sources.Select(source => LocalStateSyncMotionValues.Write(in source)).ToArray();

        /// <summary>
        /// 仅为本地充分状态截面证明有限移动组合。网络 v1/v2/v3 仍要求空闲行走；
        /// 远端保持静止，来源次序及 Locomotion 原始值由原 ActorMotion 唯一保存。
        /// </summary>
        internal void ValidateFiniteMovement(int ownerId)
        {
            if (_sources.Length > MobaSkillRecoveryMotionCodec.MaxSources || _intervals.Length != 0 ||
                _pausedByTags.Length != _sources.Length + _buffPositions.Length + (_castPosition.HasValue ? 1 : 0) ||
                _pausedByTags.Any(paused => paused) || _liveHitCast.Any(live => live))
                throw new InvalidOperationException("本地移动组合含有未覆盖的持续对象、暂停或命中依赖。");
            WriteFiniteSources();
            if (_sources.Any(source => source.Identity.OwnerActorId != ownerId ||
                    source.Identity.SourceActorId != ownerId || source.Identity.TargetActorId != ownerId) ||
                !_actors.Any(actor => actor.Id == ownerId))
                throw new InvalidOperationException("本地移动组合只覆盖自身运动和固定角色生命周期。");
            foreach (var actor in _actors)
            {
                if (actor.Input is { } input && !(Math.Abs(input.X) <= 1f && Math.Abs(input.Z) <= 1f) ||
                    actor.Id != ownerId && (actor.Input is { } remote && remote != (0f, 0f) ||
                        actor.Locomotion is { } moving && (!moving.Vector0.Equals(Vec3.Zero) || !moving.Vector1.Equals(Vec3.Zero))))
                    throw new InvalidOperationException("本地移动组合要求有限方向和静止远端。");
                if (actor.Locomotion is { } loco && (loco.GroupId != MotionGroups.Locomotion ||
                    loco.Stacking != MotionStacking.Additive || !loco.IsActive || loco.Time != 0 || loco.TimeLeft != 0 ||
                    loco.Float1 != 0 || loco.Vector0.Y != 0 || loco.Float0 < 0 || !Enum.IsDefined(typeof(MotionInputSpace), loco.Index) ||
                    !loco.Vector1.Equals(Vec3.Zero) || !LocalStateSyncMotionValues.Finite(loco.Float0, loco.Vector0.X, loco.Vector0.Y,
                        loco.Vector0.Z, loco.Vector1.X, loco.Vector1.Y, loco.Vector1.Z)))
                    throw new InvalidOperationException("本地移动组合的行走来源状态不受支持。");
            }
        }

        internal MobaSkillRecoveryMotionBinding[] WriteFiniteBindings() => _actors.Select(actor => new MobaSkillRecoveryMotionBinding
        {
            ActorId = actor.Id, Order = actor.Order.ToArray(), HasDominantCollisionPolicy = actor.Output.HasDominantCollisionPolicy,
            DominantCollisionPolicy = LocalStateSyncMotionValues.Collision(actor.Output.DominantCollisionPolicy),
            CollisionMember = actor.CollisionMember
        }).ToArray();

        internal static LocalStateSyncMotionRosterCut ReadNetwork(in LocalStateSyncCastStamp stamp,
            in MobaSkillRecoveryPayload payload, MobaSkillRecoveryPayloadV2? finite)
        {
            var bindings = finite?.Bindings;
            var actors = payload.Roles.Select((role, index) =>
            {
                var motion = role.Motion;
                LocalStateSyncSkillValues.ValidateMotionValues(in motion, idleOnly: !finite.HasValue);
                var binding = bindings?[index];
                return new ActorMotion(role.ActorId, role.EntityVersion, LocalStateSyncSkillValues.Pose(in role.Pose),
                    new MotionState { Position = new Vec3(motion.PositionX, motion.PositionY, motion.PositionZ),
                        Velocity = new Vec3(motion.VelocityX, motion.VelocityY, motion.VelocityZ),
                        Forward = new Vec3(motion.ForwardX, motion.ForwardY, motion.ForwardZ), Time = motion.Time },
                    new MotionOutput { DesiredDelta = new Vec3(motion.DesiredX, motion.DesiredY, motion.DesiredZ),
                        AppliedDelta = new Vec3(motion.AppliedX, motion.AppliedY, motion.AppliedZ),
                        NewVelocity = new Vec3(motion.NewVelocityX, motion.NewVelocityY, motion.NewVelocityZ),
                        NewForward = new Vec3(motion.NewForwardX, motion.NewForwardY, motion.NewForwardZ),
                        HasDominantCollisionPolicy = binding?.HasDominantCollisionPolicy ?? false,
                        DominantCollisionPolicy = binding?.HasDominantCollisionPolicy == true
                            ? LocalStateSyncMotionValues.Collision(binding.Value.DominantCollisionPolicy) : default }, binding?.CollisionMember ?? -1,
                    new MotionPipelinePolicyState { Rules = motion.Policy.Select(rule => new MotionGroupSuppressionState
                        { SuppressorGroupId = rule.Group, SuppressedGroupIds = rule.Suppressed.ToArray() }).ToArray() },
                    binding?.Order.ToArray() ?? (motion.HasIdleLocomotion ? new[] { -1 } : Array.Empty<int>()),
                    motion.HasIdleLocomotion ? new MotionSourceSnapshot { GroupId = MotionGroups.Locomotion,
                        Stacking = MotionStacking.Additive, IsActive = true, Float0 = motion.IdleSpeed,
                        Priority = motion.IdlePriority, Index = motion.IdleInputSpace } : (MotionSourceSnapshot?)null,
                    motion.HasZeroMoveInput ? (0f, 0f) : ((float, float)?)null);
            }).ToArray();
            var sources = finite?.Sources.Select(source => LocalStateSyncMotionValues.Read(in source)).ToArray() ??
                Array.Empty<MobaMotionContinuousRuntime.StateSyncMotion>();
            return new LocalStateSyncMotionRosterCut(in stamp, actors, sources,
                new bool[sources.Length], payload.NextSourceId, Array.Empty<MobaTriggerIntervalContinuousService.RollbackEntry>(),
                Array.Empty<(int, string)>(), new bool[sources.Length], null, Array.Empty<(int, int, int, int, long)>(), null);
        }
    }
}
