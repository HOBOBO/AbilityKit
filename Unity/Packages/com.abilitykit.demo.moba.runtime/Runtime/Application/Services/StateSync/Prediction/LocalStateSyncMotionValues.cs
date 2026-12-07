using System;
using System.Linq;
using AbilityKit.Combat.MotionSystem.Constraints;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Combat.MotionSystem.Generic;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 有限运动的纯值转换。只调用领域精确状态接缝，不推进来源或绑定世界。
    /// 组合身份、Context 图及碰撞覆盖由名单适配器统一检查。
    /// </summary>
    internal static class LocalStateSyncMotionValues
    {
        internal static MobaSkillRecoveryCollision Collision(in MotionCollisionConstraints value) => new()
        {
            Enable = value.Enable, AllowPassThrough = value.AllowPassThrough, EndOverlapPolicy = (int)value.EndOverlapPolicy,
            Radius = value.Radius, Skin = value.Skin, ObstacleMask = value.ObstacleMask, IgnoreMask = value.IgnoreMask,
            SelectionKey = value.SelectionKey, SlideAlongWalls = value.SlideAlongWalls,
            MaxSlideIterations = value.MaxSlideIterations, WallSlideSpeedRecovery = value.WallSlideSpeedRecovery
        };

        internal static MotionCollisionConstraints Collision(in MobaSkillRecoveryCollision value)
        {
            if (!Enum.IsDefined(typeof(MotionEndOverlapPolicy), value.EndOverlapPolicy) ||
                !Finite(value.Radius, value.Skin, value.WallSlideSpeedRecovery) || value.Radius < 0 || value.Skin < 0 ||
                value.MaxSlideIterations < 1 || value.WallSlideSpeedRecovery < 0 || value.WallSlideSpeedRecovery > 1 ||
                value.SelectionKey != 0 ||
                ((value.ObstacleMask | value.IgnoreMask) & ~(AbilityKit.Demo.Moba.MobaCollisionLayers.WorldMask |
                    AbilityKit.Demo.Moba.MobaCollisionLayers.UnitMask)) != 0)
                throw new InvalidOperationException("有限运动碰撞策略包含无效值或未覆盖的选择依赖。");
            return new MotionCollisionConstraints(value.Enable, value.AllowPassThrough,
                (MotionEndOverlapPolicy)value.EndOverlapPolicy, value.Radius, value.Skin, value.ObstacleMask,
                value.IgnoreMask, value.SlideAlongWalls, value.MaxSlideIterations, value.WallSlideSpeedRecovery, value.SelectionKey);
        }

        internal static MobaSkillRecoveryManagedMotion Write(in MobaMotionContinuousRuntime.StateSyncMotion value)
        {
            value.ValidateFixedDeltaValues();
            var identity = value.Identity; var source = identity.Source; var motion = value.Motion;
            return new MobaSkillRecoveryManagedMotion
            {
                Kind = identity.Kind, ConfigId = identity.ConfigId, SourceActorId = identity.SourceActorId,
                TargetActorId = identity.TargetActorId, OwnerActorId = identity.OwnerActorId,
                SourceContextId = identity.SourceContextId, BornFrame = identity.BornFrame,
                ModifierSourceId = value.ModifierSourceId, DurationSeconds = value.DurationSeconds, ElapsedRaw = value.ElapsedRaw,
                Source = new MobaSkillRecoveryMotionOrigin
                {
                    ResolveKind = (int)source.ResolveKind, Boundary = (int)source.Boundary, ContextKind = (int)source.ContextKind,
                    ExecutionKind = (int)source.ExecutionKind, SourceActorId = source.SourceActorId,
                    TargetActorId = source.TargetActorId, SourceContextId = source.SourceContextId,
                    ParentContextId = source.ParentContextId, RootContextId = source.RootContextId,
                    OwnerContextId = source.OwnerContextId, ConfigId = source.ConfigId, TriggerId = source.TriggerId,
                    Frame = source.Frame, RuntimeKind = source.RuntimeKind, RuntimeConfigId = source.RuntimeConfigId,
                    HasLiveRuntime = source.HasLiveRuntime, RuntimeId = source.SkillRuntimeHandle.RuntimeId,
                    RuntimeGeneration = source.SkillRuntimeHandle.Generation, RuntimeRootContextId = source.SkillRuntimeHandle.RootContextId
                },
                Motion = new MobaSkillRecoveryFixedDelta
                {
                    DurationRaw = motion.DurationRaw, TimeLeftRaw = motion.TimeLeftRaw, Active = motion.Active,
                    VelocityX = motion.Velocity.X, VelocityY = motion.Velocity.Y, VelocityZ = motion.Velocity.Z,
                    GroupId = motion.GroupId, Priority = motion.Priority, Stacking = (int)motion.Stacking,
                    HasCollisionPolicy = motion.HasCollisionPolicy, CollisionPolicy = Collision(motion.CollisionPolicy),
                    HasCompletionCollisionPolicy = motion.HasCompletionCollisionPolicy,
                    CompletionCollisionPolicy = Collision(motion.CompletionCollisionPolicy)
                }
            };
        }

        internal static MobaMotionContinuousRuntime.StateSyncMotion Read(in MobaSkillRecoveryManagedMotion value)
        {
            var source = value.Source;
            if (!Enum.IsDefined(typeof(MobaContextSourceResolveKind), source.ResolveKind) ||
                !Enum.IsDefined(typeof(MobaContextSourceBoundary), source.Boundary) ||
                !Enum.IsDefined(typeof(EffectContextKind), source.ContextKind) ||
                source.ExecutionKind < 0 || source.ExecutionKind > byte.MaxValue ||
                !Enum.IsDefined(typeof(MobaExecutionKind), (MobaExecutionKind)source.ExecutionKind))
                throw new InvalidOperationException("运动来源分类无效。");
            var view = new MobaContextSourceView((MobaContextSourceResolveKind)source.ResolveKind,
                (MobaContextSourceBoundary)source.Boundary, (EffectContextKind)source.ContextKind,
                (MobaExecutionKind)source.ExecutionKind, source.SourceActorId, source.TargetActorId, source.SourceContextId,
                source.ParentContextId, source.RootContextId, source.OwnerContextId, source.ConfigId, source.TriggerId,
                source.Frame, source.RuntimeKind, source.RuntimeConfigId, source.HasLiveRuntime,
                new MobaSkillCastRuntimeHandle(source.RuntimeId, source.RuntimeGeneration, source.RuntimeRootContextId));
            var identity = new MobaMotionContinuousIdentity(value.Kind, value.ConfigId, value.SourceActorId,
                value.TargetActorId, value.OwnerActorId, value.SourceContextId, view, value.BornFrame);
            var motion = value.Motion;
            var exact = new FixedDeltaMotionExactState(motion.DurationRaw, motion.TimeLeftRaw, motion.Active,
                new Vec3(motion.VelocityX, motion.VelocityY, motion.VelocityZ), motion.GroupId, motion.Priority,
                (MotionStacking)motion.Stacking, motion.HasCollisionPolicy,
                motion.HasCollisionPolicy ? Collision(in motion.CollisionPolicy) : default,
                motion.HasCompletionCollisionPolicy,
                motion.HasCompletionCollisionPolicy ? Collision(in motion.CompletionCollisionPolicy) : default);
            return MobaMotionContinuousRuntime.StateSyncMotion.ReadFixedDeltaValues(in identity, value.ModifierSourceId,
                in exact, value.DurationSeconds, value.ElapsedRaw);
        }

        internal static bool Finite(params float[] values) => values.All(value => !float.IsNaN(value) && !float.IsInfinity(value));
    }
}
