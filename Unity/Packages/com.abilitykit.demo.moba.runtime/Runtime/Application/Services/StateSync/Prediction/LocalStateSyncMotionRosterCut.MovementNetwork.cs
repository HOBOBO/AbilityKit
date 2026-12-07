using System;
using System.Linq;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Core.Mathematics;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    internal sealed partial class LocalStateSyncMotionRosterCut
    {
        internal MobaSkillRecoveryMotionV4[] WriteMovementValues(int ownerId)
        {
            ValidateFiniteMovement(ownerId);
            return _actors.Select(actor => {
                var common = WriteValues(actor);
                var value = MobaSkillRecoveryMovementCodec.CommonMovement(in common);
                value.HasLocomotion = actor.Locomotion.HasValue;
                if (actor.Locomotion is { } locomotion)
                {
                    value.LocomotionInputX = locomotion.Vector0.X; value.LocomotionInputY = locomotion.Vector0.Y;
                    value.LocomotionInputZ = locomotion.Vector0.Z; value.LocomotionSpeed = locomotion.Float0;
                    value.LocomotionPriority = locomotion.Priority; value.LocomotionInputSpace = locomotion.Index;
                }
                value.HasMoveInput = actor.Input.HasValue;
                value.MoveInputX = actor.Input?.X ?? 0; value.MoveInputZ = actor.Input?.Z ?? 0;
                return value;
            }).ToArray();
        }

        internal LocalStateSyncMotionRosterCut WithMovementValues(MobaSkillRecoveryRoleV4[] roles)
        {
            if (roles.Length != _actors.Length) throw new InvalidOperationException("完整移动名单不匹配。");
            var actors = _actors.Select((actor, index) => {
                var role = roles[index]; var value = role.Motion;
                if (role.ActorId != actor.Id || role.EntityVersion != actor.Version)
                    throw new InvalidOperationException("完整移动角色身份不匹配。");
                return new ActorMotion(actor.Id, actor.Version, actor.Transform, actor.State, actor.Output,
                    actor.CollisionMember, actor.Policy, actor.Order,
                    value.HasLocomotion ? new MotionSourceSnapshot { GroupId = MotionGroups.Locomotion,
                        Stacking = MotionStacking.Additive, IsActive = true, Priority = value.LocomotionPriority,
                        Index = value.LocomotionInputSpace, Float0 = value.LocomotionSpeed,
                        Vector0 = new Vec3(value.LocomotionInputX, value.LocomotionInputY, value.LocomotionInputZ) } : (MotionSourceSnapshot?)null,
                    value.HasMoveInput ? (value.MoveInputX, value.MoveInputZ) : ((float, float)?)null);
            }).ToArray();
            var stamp = _stamp;
            var result = new LocalStateSyncMotionRosterCut(in stamp, actors, _sources, _liveHitCast, _nextSourceId,
                _intervals, _intervalPositions, _pausedByTags, _buffs, _buffPositions, _castPosition);
            result.ValidateFiniteMovement(stamp.Scope.ActorId);
            return result;
        }

        /*
         * 公共标量只供原验证器使用；完整方向不进入旧版网络载荷。
         */
        internal MobaSkillRecoveryMotion[] WriteMovementCommonValues() => _actors.Select(WriteValues).ToArray();
    }
}
