using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.DI;
using AbilityKit.Combat.Projectile;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Core.Mathematics;
using AbilityKit.Deterministic;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.Passive;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 显式装配的技能恢复配置；配置指纹由宿主在两端依据实际配方计算。
    /// 此声明不取代每次截面的完整性与依赖检查。
    /// </summary>
    internal sealed class LocalStateSyncSkillRecoverySettings
    {
        internal readonly int Mask;
        internal readonly string Fingerprint;
        internal LocalStateSyncSkillRecoverySettings(int mask, string fingerprint)
        {
            if (mask == 0 || (mask & (mask - 1)) != 0 || string.IsNullOrWhiteSpace(fingerprint) || fingerprint.Length > 128)
                throw new ArgumentException("技能恢复需要独立碰撞层和明确配置指纹。");
            Mask = mask; Fingerprint = fingerprint;
        }
    }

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
        {
            var values = new[] { motion.PositionX, motion.PositionY, motion.PositionZ, motion.VelocityX, motion.VelocityY,
                motion.VelocityZ, motion.ForwardX, motion.ForwardY, motion.ForwardZ, motion.Time,
                motion.DesiredX, motion.DesiredY, motion.DesiredZ, motion.AppliedX, motion.AppliedY, motion.AppliedZ,
                motion.NewVelocityX, motion.NewVelocityY, motion.NewVelocityZ, motion.NewForwardX, motion.NewForwardY,
                motion.NewForwardZ, motion.IdleSpeed };
            if (values.Any(value => float.IsNaN(value) || float.IsInfinity(value)) || motion.Time < 0 ||
                motion.IdleSpeed < 0 || !Enum.IsDefined(typeof(MotionInputSpace), motion.IdleInputSpace) ||
                (!motion.HasIdleLocomotion && (motion.IdleSpeed != 0 || motion.IdlePriority != 0 || motion.IdleInputSpace != 0)) ||
                motion.VelocityX != 0 || motion.VelocityY != 0 || motion.VelocityZ != 0 ||
                motion.DesiredX != 0 || motion.DesiredY != 0 || motion.DesiredZ != 0 ||
                motion.AppliedX != 0 || motion.AppliedY != 0 || motion.AppliedZ != 0 ||
                motion.NewVelocityX != 0 || motion.NewVelocityY != 0 || motion.NewVelocityZ != 0)
                throw new InvalidOperationException("N1 仅覆盖有限且静止的普通行走骨架。");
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
        internal static MobaSkillRecoveryContext Context(MobaExecutionContextNode node) => new() { ContextId = node.ContextId, ParentContextId = node.ParentContextId, RootContextId = node.RootContextId, OwnerContextId = node.OwnerContextId, Kind = (int)node.Kind, ConfigId = node.ConfigId, SourceActorId = node.SourceActorId, TargetActorId = node.TargetActorId, CreatedFrame = node.CreatedFrame, EndedFrame = node.EndedFrame, EndReason = node.EndReason, IsEnded = node.IsEnded, TriggerId = node.TriggerId, OriginKind = (int)node.OriginKind, OriginConfigId = node.OriginConfigId, CastFlowId = node.CastFlowId, CombatFlags = (int)node.CombatFlags };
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

    internal sealed partial class LocalStateSyncProjectileCut
    {
        internal int NetworkMask => _mask;
        internal void WriteNetwork(ref MobaSkillRecoveryPayload payload)
        {
            if (!IsRosterFlight || Hit != null) throw new InvalidOperationException("N1 需要无命中的固定角色名单。");
            var values = ProjectileService.ExportStraightFlightValues(_flight, new FrameIndex(_stamp.Tick), _mask, _ownerCollider);
            payload.NextProjectileId = values.NextId;
            payload.NextFilterKey = values.NextFilterKey;
            payload.OwnerColliderId = _ownerCollider;
            payload.Projectiles = Array.Empty<MobaSkillRecoveryProjectile>();
            if (values.Flight is { } flight)
            {
                var entry = _links.Projectiles[0];
                payload.Projectiles = new[] { new MobaSkillRecoveryProjectile
                {
                    Physics = LocalStateSyncSkillValues.Physics(in flight),
                    Link = new MobaSkillRecoveryLink
                    {
                        ProjectileId = entry.ProjectileId, ActorId = entry.ActorId, EntityVersion = _version, Team = _team,
                        ModelId = _modelId ?? -1, OwnerCollider = _ownerCollider, ProjectileCollider = _projectileCollider,
                        Pose = LocalStateSyncSkillValues.Pose(in _pose), SourceContextId = entry.Source.SourceContextId,
                        SourceRootContextId = entry.Source.RootContextId, SourceOwnerContextId = entry.Source.OwnerContextId,
                        Origin = LocalStateSyncSkillValues.Origin(entry.Source.Origin)
                    }
                } };
            }
            payload.RetiredLinks = _links.Retired.Select(entry => new MobaSkillRecoveryRetiredLink
                { ProjectileId = entry.ProjectileId, ActorId = entry.ActorId }).ToArray();
        }

        private LocalStateSyncProjectileCut(in LocalStateSyncCastStamp stamp, in MobaSkillRecoveryPayload payload,
            MobaSkillCastRuntimeServiceSnapshot casts, IReadOnlyList<MobaExecutionContextNode> contexts)
        {
            _stamp = stamp; _mask = payload.Mask; _nextActorId = payload.NextActorId; _roleCount = payload.Roles.Length;
            _casts = casts; _contexts = contexts; _nextContext = payload.NextContextId;
            _economy = new MobaSkillEconomyServiceSnapshot(null, null, null); IsRosterFlight = true;
            var active = payload.Projectiles.Length == 1 ? payload.Projectiles[0] : (MobaSkillRecoveryProjectile?)null;
            var physical = active.HasValue ? LocalStateSyncSkillValues.Physics(active.Value.Physics) : (ProjectileStraightFlightItem?)null;
            _ownerCollider = payload.OwnerColliderId;
            var values = new ProjectileStraightFlightValues(stamp.Tick, payload.NextProjectileId, payload.NextFilterKey, physical);
            _flight = ProjectileService.ReadStraightFlightValues(in values, new FrameIndex(stamp.Tick), _mask, _ownerCollider);
            var links = Array.Empty<MobaProjectileLinkRollbackEntry>();
            if (active is { } row)
            {
                _version = row.Link.EntityVersion; _team = row.Link.Team; _modelId = row.Link.ModelId < 0 ? null : row.Link.ModelId;
                _pose = LocalStateSyncSkillValues.Pose(in row.Link.Pose); _projectileCollider = row.Link.ProjectileCollider;
                var cast = casts.Runtimes.Single(); var retain = casts.Retains.Single();
                var handle = new MobaSkillCastRuntimeHandle(cast.RuntimeId, cast.Generation, cast.RootContextId);
                var origin = LocalStateSyncSkillValues.Origin(in row.Link.Origin);
                var source = new ProjectileSourceContext(stamp.Scope.ActorId, cast.TargetActorId, _flight.TemplateId,
                    row.Link.SourceContextId, row.Link.SourceRootContextId, row.Link.SourceOwnerContextId, in handle, in origin);
                links = new[] { new MobaProjectileLinkRollbackEntry(row.Link.ProjectileId, row.Link.ActorId, in source, in retain) };
            }
            _links = new MobaProjectileLinkRollbackState(links, payload.RetiredLinks.Select(entry =>
                new MobaProjectileRetiredLinkRollbackEntry(entry.ProjectileId, entry.ActorId)).ToArray(),
                Array.Empty<MobaProjectileLauncherLinkRollbackEntry>());
        }

        internal static LocalStateSyncProjectileCut ReadNetwork(in LocalStateSyncCastStamp stamp, in MobaSkillRecoveryPayload payload,
            MobaSkillCastRuntimeServiceSnapshot casts, IReadOnlyList<MobaExecutionContextNode> contexts) => new(in stamp, in payload, casts, contexts);
    }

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
        {
            var actors = payload.Roles.Select(role =>
            {
                var motion = role.Motion;
                LocalStateSyncSkillValues.ValidateIdleMotion(in motion);
                return new ActorMotion(role.ActorId, role.EntityVersion, LocalStateSyncSkillValues.Pose(in role.Pose),
                    new MotionState { Position = new Vec3(motion.PositionX, motion.PositionY, motion.PositionZ),
                        Velocity = new Vec3(motion.VelocityX, motion.VelocityY, motion.VelocityZ),
                        Forward = new Vec3(motion.ForwardX, motion.ForwardY, motion.ForwardZ), Time = motion.Time },
                    new MotionOutput { DesiredDelta = new Vec3(motion.DesiredX, motion.DesiredY, motion.DesiredZ),
                        AppliedDelta = new Vec3(motion.AppliedX, motion.AppliedY, motion.AppliedZ),
                        NewVelocity = new Vec3(motion.NewVelocityX, motion.NewVelocityY, motion.NewVelocityZ),
                        NewForward = new Vec3(motion.NewForwardX, motion.NewForwardY, motion.NewForwardZ) }, -1,
                    new MotionPipelinePolicyState { Rules = motion.Policy.Select(rule => new MotionGroupSuppressionState
                        { SuppressorGroupId = rule.Group, SuppressedGroupIds = rule.Suppressed.ToArray() }).ToArray() },
                    motion.HasIdleLocomotion ? new[] { -1 } : Array.Empty<int>(),
                    motion.HasIdleLocomotion ? new MotionSourceSnapshot { GroupId = MotionGroups.Locomotion,
                        Stacking = MotionStacking.Additive, IsActive = true, Float0 = motion.IdleSpeed,
                        Priority = motion.IdlePriority, Index = motion.IdleInputSpace } : (MotionSourceSnapshot?)null,
                    motion.HasZeroMoveInput ? (0f, 0f) : ((float, float)?)null);
            }).ToArray();
            return new LocalStateSyncMotionRosterCut(in stamp, actors, Array.Empty<MobaMotionContinuousRuntime.StateSyncMotion>(),
                Array.Empty<bool>(), payload.NextSourceId, Array.Empty<MobaTriggerIntervalContinuousService.RollbackEntry>(),
                Array.Empty<(int, string)>(), Array.Empty<bool>(), null, Array.Empty<(int, int, int, int, long)>(), null);
        }
    }

    internal sealed partial class LocalStateSyncBattleRosterCut
    {
        /// <summary>
        /// 宿主完成权威提交后调用。信封、玩家装载和领域状态分别核验，
        /// 只产出原恢复计划的输入，不在解码阶段写世界或消费输入确认。
        /// </summary>
        internal static (LocalStateSyncCastStamp Stamp, LocalStateSyncBattleCastCut Cut,
            LocalStateSyncCastTerminalProof Terminal) ReadCommittedNetwork(
            in GatewayStateSyncSnapshot delivery, in GatewayStateSyncSnapshot committed,
            in LocalStateSyncCastScope scope, MobaConfigDatabase configs, string fingerprint, int mask,
            int firstSlot, int secondSlot)
        {
            if (delivery.SkillRecovery is not { } proof || !proof.Matches(in delivery) ||
                committed.WorldId != delivery.WorldId || committed.Frame != delivery.Frame ||
                committed.SkillRecovery is not { } committedProof || !committedProof.Matches(in delivery) ||
                committedProof.InputGeneration != proof.InputGeneration || committedProof.PlayerId != proof.PlayerId ||
                committedProof.ActorId != proof.ActorId || committedProof.EntityVersion != proof.EntityVersion ||
                committedProof.TerminalThrough != proof.TerminalThrough ||
                !committedProof.CopySection().SequenceEqual(proof.CopySection()) ||
                proof.WorldId != scope.WorldId || proof.StreamGeneration != scope.Stream || proof.InputGeneration != scope.InputGeneration ||
                proof.PlayerId != scope.PlayerId || proof.ActorId != scope.ActorId || proof.EntityVersion != scope.EntityVersion ||
                committed.PlayerSkillBaseline == null || committed.Actors == null || firstSlot == secondSlot)
                throw new InvalidOperationException("技能恢复不是当前身份的同次已提交基线。");
            var baseline = MobaStateSyncPlayerBaselineCodec.Decode(committed.PlayerSkillBaseline);
            var bindings = baseline.Players
                .Where(binding => binding.ActorId > 0).ToDictionary(binding => binding.ActorId);
            var skillStates = MobaSkillStateSnapshotCodec.Deserialize(baseline.Skills)
                .ToDictionary(skill => (skill.ActorId, skill.Slot));
            var logicalRows = committed.Actors.Select(row =>
            {
                if (row.Kind != (int)SpawnEntityKind.Character) return row;
                if (!bindings.TryGetValue(row.ActorId, out var binding) ||
                    !configs.TryGetCharacter(binding.HeroId, out var character) || character == null ||
                    character.ModelId != row.Code || character.AttributeTemplateId != binding.AttributeTemplateId ||
                    row.TeamId != binding.TeamId || row.OwnerNetId != 0 ||
                    !int.TryParse(binding.PlayerId, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var playerId) || playerId <= 0)
                    throw new InvalidOperationException("网络角色投影与同次玩家装载不匹配。");
                return new GatewayStateSyncActorSnapshot(row.ActorId, row.X, row.Y, row.Z, row.Rotation, row.VelocityX,
                    row.VelocityZ, row.Hp, row.HpMax, row.TeamId, row.Kind, binding.HeroId, playerId);
            }).ToArray();
            var stamp = new LocalStateSyncCastStamp(in scope, committed.Frame, delivery.SnapshotId);
            var roster = ReadNetwork(proof.CopySection(), fingerprint, in stamp, logicalRows, networkProjection: true);
            if (roster.Flight.NetworkMask != mask) throw new InvalidOperationException("技能恢复碰撞范围与显式装配不匹配。");
            if (bindings.Count != roster._rows.Length || !bindings.TryGetValue(scope.ActorId, out var ownerBinding) ||
                ownerBinding.PlayerId != scope.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture))
                throw new InvalidOperationException("技能恢复角色覆盖或主控绑定与当前会话不匹配。");
            for (var index = 0; index < roster._rows.Length; index++)
            {
                var member = roster._rows[index]; var economy = roster._economies[index];
                if (!bindings.TryGetValue(member.ActorId, out var binding) || binding.EntityVersion != economy.Version)
                    throw new InvalidOperationException("角色恢复代际与已提交装载不匹配。");
                if (economy.Slots.Length != binding.Slots.Length + 1)
                    throw new InvalidOperationException("角色恢复槽位名单与已提交装载不匹配。");
                foreach (var slot in economy.Slots)
                {
                    if (!skillStates.TryGetValue((member.ActorId, slot.Slot), out var skill) ||
                        slot.SkillId != skill.SkillId || slot.Level != skill.Level || slot.DurationMs != skill.CooldownTotalMs ||
                        (slot.EndMs > skill.ServerTimeMs ? slot.EndMs : 0L) != skill.CooldownEndTimeMs)
                        throw new InvalidOperationException("角色恢复技能或冷却与同次已提交技能投影不匹配。");
                }
            }
            var ownerIndex = Array.FindIndex(roster._rows, row => row.ActorId == proof.ActorId);
            var owner = roster._rows[ownerIndex]; var values = roster._economies[ownerIndex];
            var economyCut = new LocalStateSyncCastEconomy(values.Mana, values.Slots.Single(slot => slot.Slot == firstSlot),
                values.Slots.Single(slot => slot.Slot == secondSlot));
            var actor = new AbilityKit.Demo.Moba.Services.StateImport.MobaActorStateImport(owner.ActorId, owner.X,
                owner.Y, owner.Z, owner.Rotation, owner.Hp, owner.HpMax, owner.TeamId, owner.Kind, owner.Code, owner.OwnerNetId);
            return (stamp, new LocalStateSyncBattleCastCut(stamp.Tick, actor, economyCut,
                projectile: roster.Flight, roster: roster), new LocalStateSyncCastTerminalProof(in stamp, proof.TerminalThrough));
        }

        internal byte[] WriteNetwork(string fingerprint)
        {
            if (Flight == null || _activeRunner != null || _assembly != null || _areaMetadata.Areas.Length != 0 ||
                _areaMetadata.DelayedAreaIds.Length != 0 || _passives.Any(entries => entries.Length != 0) ||
                _economy.Transactions.Length != 0 || _economy.KillRefunds.Length != 0)
                throw new InvalidOperationException("N1 不覆盖被动、在途管线、经济事务或区域。");
            var payload = new MobaSkillRecoveryPayload
            {
                Version = MobaSkillRecoveryCodec.Version, Tick = _stamp.Tick, Mask = Flight.NetworkMask,
                Fingerprint = fingerprint, NextActorId = _nextActor, NextContextId = _nextContext,
                NextRuntimeId = _casts.NextRuntimeId, NextRetainId = _casts.NextRetainId, NextGeneration = _casts.NextGeneration,
                NextSourceId = _motion.NetworkNextSourceId,
                ColliderActorOrder = _colliderActorOrder.ToArray(),
                Roles = _rows.Select((row, index) => new MobaSkillRecoveryRole
                {
                    ActorId = row.ActorId, EntityVersion = _economies[index].Version, HpRaw = _economies[index].Hp,
                    ManaRaw = _economies[index].Mana, Pose = _motion.NetworkPose(index),
                    Motion = _motion.WriteNetwork(index),
                    Slots = _economies[index].Slots.Select((slot, slotIndex) => new MobaSkillRecoverySlot
                    {
                        Slot = slot.Slot, SkillId = slot.SkillId, Level = slot.Level, DurationMs = slot.DurationMs,
                        EndMs = slot.EndMs, Initialized = _economies[index].Initialized[slotIndex]
                    }).ToArray()
                }).ToArray(),
                Contexts = _contexts.Select(LocalStateSyncSkillValues.Context).ToArray(),
                Casts = _casts.Runtimes.Select((cast, index) => LocalStateSyncSkillValues.Cast(in cast, in _casts.Retains[index])).ToArray()
            };
            Flight.WriteNetwork(ref payload);
            ValidateNetworkRelations(in payload, in _stamp);
            return MobaSkillRecoveryCodec.Encode(in payload);
        }

        internal static LocalStateSyncBattleRosterCut ReadNetwork(byte[] bytes, string fingerprint,
            in LocalStateSyncCastStamp stamp, GatewayStateSyncActorSnapshot[] committedRows, bool networkProjection = false)
        {
            var payload = MobaSkillRecoveryCodec.Decode(bytes);
            if (payload.Fingerprint != fingerprint || payload.Tick != stamp.Tick)
                throw new InvalidOperationException("技能恢复配置或权威刻不匹配。");
            ValidateNetworkRelations(in payload, in stamp);
            if (networkProjection)
            {
                var projectiles = payload.Projectiles;
                var sourceActorId = stamp.Scope.ActorId;
                committedRows = committedRows.Select(row =>
                {
                    if (row.Kind != (int)SpawnEntityKind.Projectile) return row;
                    var flight = projectiles.SingleOrDefault(item => item.Link.ActorId == row.ActorId);
                    if (flight.Link.ActorId != row.ActorId || row.Code != Math.Max(0, flight.Link.ModelId) || row.OwnerNetId != 0)
                        throw new InvalidOperationException("网络弹体模型与同次恢复身份不匹配。");
                    return new GatewayStateSyncActorSnapshot(row.ActorId, row.X, row.Y, row.Z, row.Rotation,
                        row.VelocityX, row.VelocityZ, row.Hp, row.HpMax, row.TeamId, row.Kind, flight.Physics.TemplateId, sourceActorId);
                }).ToArray();
            }
            return new LocalStateSyncBattleRosterCut(in payload, in stamp, committedRows);
        }

        private LocalStateSyncBattleRosterCut(in MobaSkillRecoveryPayload payload, in LocalStateSyncCastStamp stamp,
            GatewayStateSyncActorSnapshot[] rows)
        {
            _stamp = stamp;
            _rows = rows.Where(row => row.Kind != (int)SpawnEntityKind.Projectile).OrderBy(row => row.ActorId).ToArray();
            if (!_rows.Select(row => row.ActorId).SequenceEqual(payload.Roles.Select(role => role.ActorId)))
                throw new InvalidOperationException("技能恢复角色名单与已提交基线不匹配。");
            for (var index = 0; index < _rows.Length; index++)
            {
                var row = _rows[index]; var role = payload.Roles[index];
                if (row.Kind != (int)SpawnEntityKind.Character || row.OwnerNetId <= 0 ||
                    row.X != role.Pose.X || row.Y != role.Pose.Y || row.Z != role.Pose.Z ||
                    row.Hp != Fixed64.FromRaw(role.HpRaw).ToSingle() ||
                    Math.Abs(row.Rotation - Math.Atan2(LocalStateSyncSkillValues.Pose(in role.Pose).Forward.X,
                        LocalStateSyncSkillValues.Pose(in role.Pose).Forward.Z)) > .0001)
                    throw new InvalidOperationException("技能恢复姿态或资源与同次已提交投影不匹配。");
            }
            _economies = payload.Roles.Select(role => (role.EntityVersion, role.HpRaw, role.ManaRaw,
                role.Slots.Select(slot => new LocalStateSyncCastSlot(slot.Slot, slot.SkillId, slot.Level, slot.EndMs, slot.DurationMs)).ToArray(),
                role.Slots.Select(slot => slot.Initialized).ToArray())).ToArray();
            _contexts = payload.Contexts.Select(LocalStateSyncSkillValues.Context).ToArray();
            _nextContext = payload.NextContextId;
            var casts = payload.Casts.Select(cast => LocalStateSyncSkillValues.Cast(in cast)).ToArray();
            _casts = new MobaSkillCastRuntimeServiceSnapshot(payload.NextRuntimeId, payload.NextRetainId, payload.NextGeneration,
                casts.Select(entry => entry.Cast).ToArray(), casts.Select(entry => entry.Retain).ToArray());
            _economy = new MobaSkillEconomyServiceSnapshot(null, null, null);
            _nextActor = payload.NextActorId;
            _passives = payload.Roles.Select(_ => Array.Empty<MobaPassiveSkillLifecycleService.LocalPassiveBinding>()).ToArray();
            _areaMetadata = new MobaAreaRuntimeRollbackCheckpoint { Version = 1, Areas = Array.Empty<MobaAreaRuntimeRollbackEntry>(),
                DelayedAreaIds = Array.Empty<int>() };
            _motion = LocalStateSyncMotionRosterCut.ReadNetwork(in stamp, in payload);
            _colliderActorOrder = payload.ColliderActorOrder.ToArray();
            Flight = LocalStateSyncProjectileCut.ReadNetwork(in stamp, in payload, _casts, _contexts);
            if (!MatchesDelivery(rows, payload.Mask))
                throw new InvalidOperationException("技能恢复名单与同次权威投影不匹配。");
        }

        private static void ValidateNetworkRelations(in MobaSkillRecoveryPayload payload, in LocalStateSyncCastStamp stamp)
        {
            var actor = stamp.Scope.ActorId;
            var role = payload.Roles.SingleOrDefault(role => role.ActorId == actor);
            if (role.ActorId != actor || role.EntityVersion != stamp.Scope.EntityVersion || payload.Tick != stamp.Tick ||
                !payload.Roles.Select(role => role.ActorId).SequenceEqual(payload.Roles.Select(role => role.ActorId).OrderBy(id => id)) ||
                payload.Casts.Length != payload.Projectiles.Length || payload.OwnerColliderId <= 0 ||
                payload.ColliderActorOrder == null || payload.ColliderActorOrder.Length != payload.Roles.Length ||
                !payload.ColliderActorOrder.OrderBy(id => id).SequenceEqual(payload.Roles.Select(role => role.ActorId)))
                throw new InvalidOperationException("技能恢复缺少同生命周期施法者或完整单弹体关系。");
            var nodes = payload.Contexts.ToDictionary(node => node.ContextId);
            foreach (var member in payload.Roles)
            {
                LocalStateSyncSkillValues.Pose(in member.Pose);
                LocalStateSyncSkillValues.ValidateIdleMotion(in member.Motion);
                if (member.Motion.PositionX != member.Pose.X || member.Motion.PositionY != member.Pose.Y ||
                    member.Motion.PositionZ != member.Pose.Z)
                    throw new InvalidOperationException("运动状态与角色姿态不一致。");
            }
            var retiredProjectiles = new HashSet<int>(); var retiredActors = new HashSet<int>();
            foreach (var retired in payload.RetiredLinks)
                if (retired.ProjectileId <= 0 || retired.ProjectileId >= payload.NextProjectileId ||
                    retired.ActorId <= 0 || retired.ActorId >= payload.NextActorId ||
                    !retiredProjectiles.Add(retired.ProjectileId) || !retiredActors.Add(retired.ActorId) ||
                    payload.Roles.Any(member => member.ActorId == retired.ActorId) ||
                    payload.Projectiles.Any(item => item.Physics.Id == retired.ProjectileId || item.Link.ActorId == retired.ActorId))
                    throw new InvalidOperationException("退场弹体身份重复、越界或仍在活动名单中。");
            foreach (var node in payload.Contexts)
            {
                if (node.Kind < 0 || node.Kind > byte.MaxValue || node.OriginKind < 0 || node.OriginKind > byte.MaxValue ||
                    !Enum.IsDefined(typeof(MobaExecutionKind), (MobaExecutionKind)node.Kind) ||
                    !Enum.IsDefined(typeof(MobaExecutionKind), (MobaExecutionKind)node.OriginKind) ||
                    (node.ParentContextId != 0 && !nodes.ContainsKey(node.ParentContextId)) ||
                    (node.RootContextId != 0 && !nodes.ContainsKey(node.RootContextId)) ||
                    (node.OwnerContextId != 0 && !nodes.ContainsKey(node.OwnerContextId)) ||
                    (!node.IsEnded && node.Kind != (int)MobaExecutionKind.SkillCast && node.Kind != (int)MobaExecutionKind.ProjectileLaunch))
                    throw new InvalidOperationException("N1 上下文依赖不完整或存在未覆盖的存活状态域。");
                var visited = new HashSet<long>(); var parent = node;
                while (parent.ParentContextId != 0)
                {
                    if (!visited.Add(parent.ContextId)) throw new InvalidOperationException("上下文因果关系成环。");
                    parent = nodes[parent.ParentContextId];
                }
            }
            if (payload.Projectiles.Length == 0)
            {
                if (payload.Contexts.Any(node => !node.IsEnded)) throw new InvalidOperationException("空弹体名单存在未结束的来源。");
                return;
            }
            var flight = payload.Projectiles[0]; var physics = flight.Physics; var link = flight.Link; var cast = payload.Casts[0];
            var origin = link.Origin;
            var aim = new[] { cast.AimX, cast.AimY, cast.AimZ, cast.DirectionX, cast.DirectionY, cast.DirectionZ };
            if (aim.Any(value => float.IsNaN(value) || float.IsInfinity(value)) ||
                !Enum.IsDefined(typeof(SkillCastStage), cast.Stage) || !Enum.IsDefined(typeof(MobaSkillRuntimeEndReason), cast.EndReason) ||
                cast.SkillId <= 0 || cast.BaseSkillId <= 0 || cast.SkillLevel <= 0 || cast.ChampionLevel <= 0 ||
                !role.Slots.Any(slot => slot.Slot == cast.SkillSlot && slot.SkillId == cast.SkillId && slot.Level == cast.SkillLevel) ||
                origin.TargetActorId != cast.TargetActorId || origin.ImmediateKind != (int)MobaExecutionKind.ProjectileLaunch ||
                origin.ImmediateConfigId != physics.TemplateId || origin.ImmediateContextId != link.SourceContextId ||
                origin.RootContextId != link.SourceRootContextId || origin.OwnerContextId != link.SourceOwnerContextId ||
                (origin.ParentContextId != 0 && !nodes.ContainsKey(origin.ParentContextId)) ||
                link.OwnerCollider != payload.OwnerColliderId)
                throw new InvalidOperationException("弹体来源值、施法槽位或瞄准值不一致。");
            if (cast.RuntimeId <= 0 || cast.RuntimeId >= payload.NextRuntimeId || cast.Generation <= 0 || cast.Generation >= payload.NextGeneration ||
                cast.RetainId <= 0 || cast.RetainId >= payload.NextRetainId || cast.CasterActorId != actor || cast.TargetActorId != 0 ||
                !cast.PipelineEnded || cast.IsEnding || cast.IsEnded || cast.ChildKind != (int)MobaSkillRuntimeChildKind.Projectile ||
                cast.ChildId != physics.Id || cast.ChildConfigId != physics.TemplateId || cast.ChildContextId != link.SourceContextId ||
                physics.OwnerId != actor || physics.RootActorId != actor || link.SourceRootContextId != cast.RootContextId ||
                !nodes.TryGetValue(cast.RootContextId, out var root) || root.Kind != (int)MobaExecutionKind.SkillCast || root.SourceActorId != actor ||
                !nodes.TryGetValue(link.SourceContextId, out var source) || source.Kind != (int)MobaExecutionKind.ProjectileLaunch || source.IsEnded ||
                source.ConfigId != physics.TemplateId || source.SourceActorId != actor || source.RootContextId != cast.RootContextId ||
                link.Origin.RuntimeId != cast.RuntimeId || link.Origin.RuntimeGeneration != cast.Generation ||
                link.Origin.RuntimeRootContextId != cast.RootContextId || link.Origin.SourceActorId != actor ||
                link.SourceOwnerContextId == 0 || !nodes.ContainsKey(link.SourceOwnerContextId) ||
                link.OwnerCollider <= 0 || link.ProjectileCollider <= link.OwnerCollider)
                throw new InvalidOperationException("技能恢复的来源、施法、子对象或保留身份不一致。");
        }
    }
}
