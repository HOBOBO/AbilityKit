using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Combat.Projectile;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// N1 的纯值适配。只转换已预检的有限领域，不创建世界、重演输入或发布候选。
    /// </summary>
    internal static class LocalStateSyncSkillValues
    {
        internal static MobaSkillRecoveryPose Pose(in Transform3 pose) => new()
        {
            X = pose.Position.X, Y = pose.Position.Y, Z = pose.Position.Z,
            RotationX = pose.Rotation.X, RotationY = pose.Rotation.Y, RotationZ = pose.Rotation.Z, RotationW = pose.Rotation.W,
            ScaleX = pose.Scale.X, ScaleY = pose.Scale.Y, ScaleZ = pose.Scale.Z
        };

        internal static Transform3 Pose(in MobaSkillRecoveryPose pose)
        {
            var values = new[] { pose.X, pose.Y, pose.Z, pose.RotationX, pose.RotationY, pose.RotationZ, pose.RotationW,
                pose.ScaleX, pose.ScaleY, pose.ScaleZ };
            if (values.Any(value => float.IsNaN(value) || float.IsInfinity(value)) ||
                pose.ScaleX <= 0 || pose.ScaleY <= 0 || pose.ScaleZ <= 0 ||
                Math.Abs(pose.RotationX * pose.RotationX + pose.RotationY * pose.RotationY +
                    pose.RotationZ * pose.RotationZ + pose.RotationW * pose.RotationW - 1f) > .001f)
                throw new InvalidOperationException("技能恢复姿态不是有效的有限值。");
            return new Transform3(new Vec3(pose.X, pose.Y, pose.Z),
                new Quat(pose.RotationX, pose.RotationY, pose.RotationZ, pose.RotationW),
                new Vec3(pose.ScaleX, pose.ScaleY, pose.ScaleZ));
        }

        internal static void ValidateIdleMotion(in MobaSkillRecoveryMotion motion)
            => ValidateMotionValues(in motion, idleOnly: true);

        internal static void ValidateMotionValues(in MobaSkillRecoveryMotion motion, bool idleOnly)
        {
            var values = new[] { motion.PositionX, motion.PositionY, motion.PositionZ, motion.VelocityX, motion.VelocityY,
                motion.VelocityZ, motion.ForwardX, motion.ForwardY, motion.ForwardZ, motion.Time,
                motion.DesiredX, motion.DesiredY, motion.DesiredZ, motion.AppliedX, motion.AppliedY, motion.AppliedZ,
                motion.NewVelocityX, motion.NewVelocityY, motion.NewVelocityZ, motion.NewForwardX, motion.NewForwardY,
                motion.NewForwardZ, motion.IdleSpeed };
            if (values.Any(value => float.IsNaN(value) || float.IsInfinity(value)) || motion.Time < 0 ||
                motion.IdleSpeed < 0 || !Enum.IsDefined(typeof(MotionInputSpace), motion.IdleInputSpace) ||
                (!motion.HasIdleLocomotion && (motion.IdleSpeed != 0 || motion.IdlePriority != 0 || motion.IdleInputSpace != 0)) ||
                (idleOnly && (motion.VelocityX != 0 || motion.VelocityY != 0 || motion.VelocityZ != 0 ||
                motion.DesiredX != 0 || motion.DesiredY != 0 || motion.DesiredZ != 0 ||
                motion.AppliedX != 0 || motion.AppliedY != 0 || motion.AppliedZ != 0 ||
                motion.NewVelocityX != 0 || motion.NewVelocityY != 0 || motion.NewVelocityZ != 0)))
                throw new InvalidOperationException("运动包含无效值或未覆盖的普通行走状态。");
        }

        internal static MobaSkillRecoveryPhysics Physics(in ProjectileStraightFlightItem item) => new() { Id = item.Id, OwnerId = item.OwnerId, PositionX = item.PositionX, PositionY = item.PositionY, PositionZ = item.PositionZ, DirectionX = item.DirectionX, DirectionY = item.DirectionY, DirectionZ = item.DirectionZ, SpeedRaw = item.SpeedRaw, LifetimeFramesLeft = item.LifetimeFramesLeft, DistanceLeftRaw = item.DistanceLeftRaw, CollisionLayerMask = item.CollisionLayerMask, IgnoreCollider = item.IgnoreCollider, HitsRemaining = item.HitsRemaining, HitPolicyParam = item.HitPolicyParam, TickIntervalFrames = item.TickIntervalFrames, NextTickFrame = item.NextTickFrame, TemplateId = item.TemplateId, RootActorId = item.RootActorId, SpawnFrame = item.SpawnFrame, ReturnAfterFrames = item.ReturnAfterFrames, ReturnSpeedRaw = item.ReturnSpeedRaw, ReturnStopDistanceRaw = item.ReturnStopDistanceRaw, PatternSlotIndex = item.PatternSlotIndex, PatternSlotCount = item.PatternSlotCount, HalfExtentsX = item.HalfExtentsX, HalfExtentsY = item.HalfExtentsY, HalfExtentsZ = item.HalfExtentsZ, TrackingArcHeightRaw = item.TrackingArcHeightRaw, TrackingArcDurationRaw = item.TrackingArcDurationRaw, TrackingArcElapsedRaw = item.TrackingArcElapsedRaw, TrackingArcStartYRaw = item.TrackingArcStartYRaw, TrackingArcEndYRaw = item.TrackingArcEndYRaw, TrackingArcDurationConfigured = item.TrackingArcDurationConfigured, BounceSearchRadiusRaw = item.BounceSearchRadiusRaw, TrackingArcHeightPerUnitRaw = item.TrackingArcHeightPerUnitRaw, TrackingArcBaseHeightRaw = item.TrackingArcBaseHeightRaw, HitFilterKey = item.HitFilterKey, HitCooldownFrames = item.HitCooldownFrames, LastHitCollider = item.LastHitCollider, LastHitAllowedFrame = item.LastHitAllowedFrame, SpawnPositionX = item.SpawnPositionX, SpawnPositionY = item.SpawnPositionY, SpawnPositionZ = item.SpawnPositionZ, DistanceTravelledRaw = item.DistanceTravelledRaw, ElapsedSecondsRaw = item.ElapsedSecondsRaw, HitIdentityPolicy = (int)item.HitIdentityPolicy };
        internal static ProjectileStraightFlightItem Physics(in MobaSkillRecoveryPhysics item) => new(
                item.Id,
                item.OwnerId,
                item.PositionX,
                item.PositionY,
                item.PositionZ,
                item.DirectionX,
                item.DirectionY,
                item.DirectionZ,
                item.SpeedRaw,
                item.LifetimeFramesLeft,
                item.DistanceLeftRaw,
                item.CollisionLayerMask,
                item.IgnoreCollider,
                item.HitsRemaining,
                item.HitPolicyParam,
                item.TickIntervalFrames,
                item.NextTickFrame,
                item.TemplateId,
                item.RootActorId,
                item.SpawnFrame,
                item.ReturnAfterFrames,
                item.ReturnSpeedRaw,
                item.ReturnStopDistanceRaw,
                item.PatternSlotIndex,
                item.PatternSlotCount,
                item.HalfExtentsX,
                item.HalfExtentsY,
                item.HalfExtentsZ,
                item.TrackingArcHeightRaw,
                item.TrackingArcDurationRaw,
                item.TrackingArcElapsedRaw,
                item.TrackingArcStartYRaw,
                item.TrackingArcEndYRaw,
                item.TrackingArcDurationConfigured,
                item.BounceSearchRadiusRaw,
                item.TrackingArcHeightPerUnitRaw,
                item.TrackingArcBaseHeightRaw,
                item.HitFilterKey,
                item.HitCooldownFrames,
                item.LastHitCollider,
                item.LastHitAllowedFrame,
                item.SpawnPositionX,
                item.SpawnPositionY,
                item.SpawnPositionZ,
                item.DistanceTravelledRaw,
                item.ElapsedSecondsRaw,
                (ProjectileHitIdentityPolicy)item.HitIdentityPolicy);
        /// <summary>
        /// 在目标数组中写入技能槽，保留初始化标记后的零填充。
        /// </summary>
        internal static MobaSkillRecoverySlot[] WriteSlots(LocalStateSyncCastSlot[] slots, bool[] initialized)
        {
            var values = new MobaSkillRecoverySlot[slots.Length];
            for (var index = 0; index < slots.Length; index++)
            {
                ref readonly var slot = ref slots[index];
                ref var value = ref values[index];
                value.Slot = slot.Slot;
                value.SkillId = slot.SkillId;
                value.Level = slot.Level;
                value.DurationMs = slot.DurationMs;
                value.EndMs = slot.EndMs;
                value.Initialized = initialized[index];
            }
            return values;
        }

        /// <summary>
        /// 逐字段写入零初始化的数组元素，避免非托管上下文按值复制时带入不确定的对齐填充字节。
        /// </summary>
        internal static MobaSkillRecoveryContext[] WriteContexts(IReadOnlyList<MobaExecutionContextNode> nodes)
        {
            var contexts = new MobaSkillRecoveryContext[nodes.Count];
            for (var index = 0; index < contexts.Length; index++)
            {
                var node = nodes[index];
                ref var context = ref contexts[index];
                context.ContextId = node.ContextId;
                context.ParentContextId = node.ParentContextId;
                context.RootContextId = node.RootContextId;
                context.OwnerContextId = node.OwnerContextId;
                context.Kind = (int)node.Kind;
                context.ConfigId = node.ConfigId;
                context.SourceActorId = node.SourceActorId;
                context.TargetActorId = node.TargetActorId;
                context.CreatedFrame = node.CreatedFrame;
                context.EndedFrame = node.EndedFrame;
                context.EndReason = node.EndReason;
                context.IsEnded = node.IsEnded;
                context.TriggerId = node.TriggerId;
                context.OriginKind = (int)node.OriginKind;
                context.OriginConfigId = node.OriginConfigId;
                context.CastFlowId = node.CastFlowId;
                context.CombatFlags = (int)node.CombatFlags;
            }
            return contexts;
        }
        internal static MobaExecutionContextNode Context(MobaSkillRecoveryContext node) => new(node.ContextId, node.ParentContextId, node.RootContextId, node.OwnerContextId, (MobaExecutionKind)node.Kind, node.ConfigId, node.SourceActorId, node.TargetActorId, node.CreatedFrame, node.EndedFrame, node.EndReason, node.IsEnded, node.TriggerId, (MobaExecutionKind)node.OriginKind, node.OriginConfigId, node.CastFlowId, (MobaCombatExecutionFlags)node.CombatFlags);

        internal static MobaSkillRecoveryCast Cast(in MobaSkillCastRuntimeSnapshot cast, in MobaSkillRuntimeRetainHandle retain)
        {
            if (cast.LevelParameters.Count != 0 || cast.Children.Length != 1 ||
                cast.Children[0].Kind != MobaSkillRuntimeChildKind.Projectile)
                throw new InvalidOperationException($"N1 不覆盖等级参数、黑板或非单弹体施法：参数={cast.LevelParameters.Count}，" +
                    $"黑板={cast.BlackboardEntries.Length}，子对象={cast.Children.Length}。");
            var child = cast.Children[0];
            if (cast.BlackboardEntries.Any(entry => entry.Key.ValueKind != MobaSkillRuntimeValueKind.Int ||
                entry.Value.Kind != MobaSkillRuntimeValueKind.Int || entry.Key.Scope != MobaSkillRuntimeBlackboardScope.Cast ||
                entry.ScopeOwnerId != 0 || entry.ActorIds.Length != 0 || entry.ContextIds.Length != 0))
                throw new InvalidOperationException("N1 不覆盖施法级整数以外的黑板状态。");
            if (retain.RetainId <= 0 || retain.Runtime.RuntimeId != cast.RuntimeId ||
                retain.Runtime.Generation != cast.Generation || retain.Runtime.RootContextId != cast.RootContextId ||
                retain.Child.Kind != child.Kind || retain.Child.ChildId != child.ChildId ||
                retain.Child.ContextId != child.ContextId || retain.Child.ConfigId != child.ConfigId)
                throw new InvalidOperationException("网络施法与完整保留引用身份不匹配。");
            return new MobaSkillRecoveryCast
            {
                RuntimeId = cast.RuntimeId, Generation = cast.Generation, RootContextId = cast.RootContextId,
                RetainId = retain.RetainId, ChildId = child.ChildId, ChildContextId = child.ContextId, ChildKind = (int)child.Kind,
                ChildConfigId = child.ConfigId, SkillId = cast.SkillId, BaseSkillId = cast.BaseSkillId, SkillSlot = cast.SkillSlot,
                SkillLevel = cast.SkillLevel, ChampionLevel = cast.ChampionLevel, Sequence = cast.Sequence,
                CasterActorId = cast.CasterActorId, TargetActorId = cast.TargetActorId, Stage = (int)cast.Stage,
                EndReason = (int)cast.EndReason, AimX = cast.AimPos.X, AimY = cast.AimPos.Y, AimZ = cast.AimPos.Z,
                DirectionX = cast.AimDir.X, DirectionY = cast.AimDir.Y, DirectionZ = cast.AimDir.Z,
                PipelineEnded = cast.PipelineEnded, IsEnding = cast.IsEnding, IsEnded = cast.IsEnded,
                IntBlackboard = cast.BlackboardEntries.Select(entry => new MobaSkillRecoveryIntBlackboard
                {
                    KeyId = entry.Key.Id, Name = entry.Key.Name, Scope = (int)entry.Key.Scope, Flags = (int)entry.Key.Flags,
                    OwnerModuleId = entry.Key.OwnerModuleId, ScopeOwnerId = entry.ScopeOwnerId,
                    Value = entry.Value.IntValue, IsSnapshotCaptured = entry.IsSnapshotCaptured
                }).ToArray()
            };
        }

        internal static (MobaSkillCastRuntimeSnapshot Cast, MobaSkillRuntimeRetainHandle Retain) Cast(in MobaSkillRecoveryCast cast)
        {
            var child = new MobaSkillRuntimeChildRef((MobaSkillRuntimeChildKind)cast.ChildKind, cast.ChildId,
                cast.ChildContextId, cast.ChildConfigId);
            var handle = new MobaSkillCastRuntimeHandle(cast.RuntimeId, cast.Generation, cast.RootContextId);
            var boards = cast.IntBlackboard.Select(entry => new MobaSkillRuntimeBlackboardSnapshotEntry(
                new MobaSkillRuntimeBlackboardKey(entry.KeyId, entry.Name, MobaSkillRuntimeValueKind.Int,
                    (MobaSkillRuntimeBlackboardScope)entry.Scope, (MobaSkillRuntimeBlackboardFlags)entry.Flags, entry.OwnerModuleId),
                entry.ScopeOwnerId, MobaSkillRuntimeValue.FromInt(entry.Value), Array.Empty<int>(), Array.Empty<long>(),
                entry.IsSnapshotCaptured)).ToArray();
            return (new MobaSkillCastRuntimeSnapshot(cast.RuntimeId, cast.Generation, cast.RootContextId, cast.SkillId,
                cast.SkillSlot, cast.SkillLevel, cast.Sequence, cast.CasterActorId, cast.TargetActorId,
                new Vec3(cast.AimX, cast.AimY, cast.AimZ), new Vec3(cast.DirectionX, cast.DirectionY, cast.DirectionZ),
                (SkillCastStage)cast.Stage, cast.PipelineEnded, cast.IsEnding, cast.IsEnded, (MobaSkillRuntimeEndReason)cast.EndReason,
                new[] { child }, boards, cast.BaseSkillId,
                championLevel: cast.ChampionLevel), new MobaSkillRuntimeRetainHandle(cast.RetainId, in handle, in child));
        }

        internal static MobaSkillRecoveryOrigin Origin(in MobaGameplayOrigin origin) => new()
        {
            SourceActorId = origin.SourceActorId, TargetActorId = origin.TargetActorId, ImmediateKind = (int)origin.ImmediateKind,
            ImmediateConfigId = origin.ImmediateConfigId, ImmediateContextId = origin.ImmediateContextId,
            ParentContextId = origin.ParentContextId, RootContextId = origin.RootContextId, OwnerContextId = origin.OwnerContextId,
            RuntimeId = origin.SkillRuntimeHandle.RuntimeId, RuntimeGeneration = origin.SkillRuntimeHandle.Generation,
            RuntimeRootContextId = origin.SkillRuntimeHandle.RootContextId
        };

        internal static MobaGameplayOrigin Origin(in MobaSkillRecoveryOrigin origin) => new(origin.SourceActorId,
            origin.TargetActorId, (MobaExecutionKind)origin.ImmediateKind, origin.ImmediateConfigId, origin.ImmediateContextId,
            origin.ParentContextId, origin.RootContextId, origin.OwnerContextId,
            new MobaSkillCastRuntimeHandle(origin.RuntimeId, origin.RuntimeGeneration, origin.RuntimeRootContextId));
    }
}
