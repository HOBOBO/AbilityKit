using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Mathematics;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Continuous;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Buffs.Runtime;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.Passive;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Pipeline;
using AbilityKit.Protocol.Moba;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 恢复本地运动管线及其在持续对象中的顺序；只接入已明确覆盖的周期对象。
    /// </summary>
    internal sealed partial class LocalStateSyncMotionRosterCut
    {
        private readonly LocalStateSyncCastStamp _stamp;
        private readonly ActorMotion[] _actors;
        private readonly MobaMotionContinuousRuntime.StateSyncMotion[] _sources;
        private readonly bool[] _liveHitCast;
        private readonly MobaTriggerIntervalContinuousService.RollbackEntry[] _intervals;
        private readonly (int Index, string Configuration)[] _intervalPositions;
        private readonly MobaBuffStateRecoveryProvider.TimedBuffCut _buffs;
        private readonly (int Index, int Target, int Buff, int Source, long Context)[] _buffPositions;
        private readonly (int Index, string Key, long Elapsed, long Interval)? _castPosition;
        private readonly bool[] _pausedByTags;
        private readonly int _nextSourceId;
        internal int ActiveMotionCount => _sources.Length;

        internal bool MatchesOwnerDirection(in LocalStateSyncCastStamp stamp, float dx, float dz)
        {
            if (!_stamp.Matches(in stamp) || (dx == 0f && dz == 0f)) return false;
            foreach (var actor in _actors)
                if (actor.Id == stamp.Scope.ActorId)
                    return actor.Version == stamp.Scope.EntityVersion && actor.Input is { } input &&
                        input.X == dx && input.Z == dz;
            return false;
        }

        /// <summary>
        /// 跨名单首期只允许成员拥有自己的持续对象；涉及其他角色的对象仍由同名单恢复支持。
        /// </summary>
        internal bool HasCrossMemberDependencies => _sources.Any(source =>
                source.Identity.SourceActorId != source.Identity.OwnerActorId ||
                source.Identity.TargetActorId != source.Identity.OwnerActorId) ||
            _intervals.Any(interval => interval.SourceActorId != interval.TargetActorId) ||
            _buffPositions.Any(buff => buff.Source > 0 && buff.Source != buff.Target);

        private LocalStateSyncMotionRosterCut(in LocalStateSyncCastStamp stamp, ActorMotion[] actors,
            MobaMotionContinuousRuntime.StateSyncMotion[] sources, bool[] liveHitCast, int nextSourceId,
            MobaTriggerIntervalContinuousService.RollbackEntry[] intervals, (int, string)[] intervalPositions, bool[] pausedByTags,
            MobaBuffStateRecoveryProvider.TimedBuffCut buffs, (int, int, int, int, long)[] buffPositions,
            (int, string, long, long)? castPosition)
        {
            _stamp = stamp;
            _actors = actors;
            _sources = sources;
            _liveHitCast = liveHitCast;
            _intervals = intervals;
            _intervalPositions = intervalPositions;
            _buffs = buffs;
            _buffPositions = buffPositions;
            _castPosition = castPosition;
            _pausedByTags = pausedByTags;
            _nextSourceId = nextSourceId;
        }

        /// <summary>
        /// 绑定同刻角色运动，并在战斗名单截面中保留已覆盖周期对象的注册位置。
        /// </summary>
        internal static LocalStateSyncMotionRosterCut Capture(IWorldResolver services, in LocalStateSyncCastStamp stamp,
            bool includeIntervals = false, bool includeTimedBuffs = false,
            IReadOnlyDictionary<long, MobaPassiveSkillLifecycleService.LocalPassiveBinding> passiveBindings = null,
            SkillRunnerRollbackEntry activeCast = null, int? flightActorId = null, bool allowPipelineWithoutMotion = false)
        {
            var registry = services.Resolve<MobaActorRegistry>();
            var ids = registry.CopyActorIdsInOrder().Where(id => id != flightActorId).ToArray();
            if (stamp.Revision <= 0 || stamp.Tick < 0 || services.Resolve<IFrameTime>().Frame.Value != stamp.Tick ||
                !registry.MatchesEntityVersion(stamp.Scope.ActorId, stamp.Scope.EntityVersion))
                throw new InvalidOperationException("活动运动截面不匹配已提交 Tick 或本地角色代际。");

            var continuous = services.Resolve<MobaContinuousManager>();
            var casts = services.Resolve<MobaSkillCastRuntimeService>();
            var instances = continuous.GetAllContinuous();
            var intervals = includeIntervals ? services.Resolve<MobaTriggerIntervalContinuousService>() : null;
            var intervalEntries = intervals?.CaptureRollbackEntries().ToArray() ??
                Array.Empty<MobaTriggerIntervalContinuousService.RollbackEntry>();
            var intervalPositions = new List<(int, string)>(intervalEntries.Length);
            var buffPositions = new List<(int, int, int, int, long)>();
            (int, string, long, long)? castPosition = null;
            var contexts = services.Resolve<MobaExecutionContextRegistry>();
            var order = new Dictionary<IMotionSource, int>();
            var sources = new List<MobaMotionContinuousRuntime.StateSyncMotion>(instances.Count);
            var liveHitCast = new List<bool>(instances.Count);
            var pausedByTags = new bool[instances.Count];
            for (var index = 0; index < instances.Count; index++)
            {
                pausedByTags[index] = continuous.IsLocallyPausedByTags(instances[index]);
                if (includeTimedBuffs && instances[index] is BuffContinuousRuntime buff)
                {
                    buffPositions.Add((index, buff.TargetActorId, buff.BuffId, buff.SourceActorId, buff.SourceContextId));
                    continue;
                }
                if (instances[index] is MobaTriggerIntervalContinuousRuntime interval && intervals?.OwnsRuntime(interval) == true)
                {
                    if (!registry.Contains(interval.SourceActorId) || !registry.Contains(interval.TargetActorId) ||
                        interval.Process.RequireOutOfCombat ||
                        !contexts.TryGet(interval.SourceContextId, out var owner) || owner.IsEnded)
                        throw new InvalidOperationException($"周期对象 {interval.ProcessId} 的角色或 owner 依赖未覆盖。");
                    if (owner.Kind == MobaExecutionKind.PassiveActivation &&
                        (passiveBindings == null || !passiveBindings.TryGetValue(owner.ContextId, out var binding) ||
                         !binding.ProcessIds.Contains(interval.ProcessId) ||
                         interval.SourceActorId != owner.SourceActorId || interval.TargetActorId != owner.TargetActorId ||
                         !MatchesPassiveIntervalSource(interval, in owner, stamp.Tick)))
                        throw new InvalidOperationException($"周期对象 {interval.ProcessId} 不能唯一绑定到已提交的被动 owner。");
                    intervalPositions.Add((index, MobaContinuousLocalCheckpoint.Capture(interval).Configuration));
                    continue;
                }
                if (activeCast != null && !castPosition.HasValue && instances[index] is SkillPipelineContinuousRuntime pipelineRuntime &&
                    pipelineRuntime.CasterActorId == activeCast.ActorId && pipelineRuntime.SkillId == activeCast.SkillId &&
                    pipelineRuntime.SourceContextId == activeCast.SourceContextId &&
                    pipelineRuntime.ConfigId == activeCast.RunProgress.ConfigId && pipelineRuntime.IsActive &&
                    !pausedByTags[index] && pipelineRuntime.ModifierSourceId == 0)
                {
                    castPosition = (index, pipelineRuntime.Config.Id, pipelineRuntime.ElapsedRaw, pipelineRuntime.IntervalRemainingRaw);
                    continue;
                }
                if (instances[index] is not MobaMotionContinuousRuntime runtime ||
                    !registry.Contains(runtime.SourceActorId) || !registry.Contains(runtime.TargetActorId) ||
                    !order.TryAdd(runtime.LocalMotionSource, sources.Count))
                    throw new InvalidOperationException($"运动截面含有未覆盖的持续对象或角色关系：{instances[index].Config.Id}。");
                var motion = runtime.CaptureStateSyncMotion();
                sources.Add(motion);
                var handle = motion.Hit.SkillRuntimeHandle;
                liveHitCast.Add(handle.IsValid && casts.TryGet(in handle, out _));
            }
            if (intervalPositions.Count != intervalEntries.Length)
                throw new InvalidOperationException("周期对象的服务所有权与持续对象名单不一致。");
            if (activeCast != null && (!castPosition.HasValue || !allowPipelineWithoutMotion && sources.Count == 0))
                throw new InvalidOperationException("在途截面缺少唯一的管线持续对象或活动运动。");
            var buffs = includeTimedBuffs ? services.Resolve<MobaBuffStateRecoveryProvider>().CaptureTimedBuffCut(
                services.Resolve<MobaPresentationCueSnapshotService>(), captureEmpty: allowPipelineWithoutMotion) : null;

            var bound = new HashSet<int>();
            var locomotion = services.Resolve<MobaLocomotionRuntimeService>();
            var actors = new ActorMotion[ids.Length];
            for (var index = 0; index < actors.Length; index++)
            {
                var id = ids[index];
                if (!registry.TryGet(id, out var actor) || !actor.hasMotion || !actor.hasTransform || !actor.motion.Initialized ||
                    actor.motion.Pipeline?.Policy == null || actor.motion.Pipeline.Events != null || actor.motion.HitTriggerRuntime.IsValid ||
                    !services.Resolve<MobaMotionRuntimeDependencyService>().OwnsStandardSolver(actor.motion.Pipeline.Solver))
                    throw new InvalidOperationException($"角色 {id} 缺少可重建的正式运动依赖。");
                var pipeline = actor.motion.Pipeline;
                var version = registry.GetEntityVersion(id);
                locomotion.TryGetBinding(id, actor, version, pipeline, out var ownedLoco);
                var members = new List<int>();
                MotionSourceSnapshot? loco = null;
                foreach (var source in pipeline.CaptureSourceOrder())
                {
                    if (!source.IsActive) continue;
                    if (ownedLoco != null && ReferenceEquals(source, ownedLoco) && !loco.HasValue && ownedLoco.ExportSnapshot(out var state))
                    {
                        loco = state;
                        members.Add(-1);
                    }
                    else if (order.TryGetValue(source, out var member) && sources[member].Identity.OwnerActorId == id && bound.Add(member))
                        members.Add(member);
                    else
                        throw new InvalidOperationException($"角色 {id} 含有未覆盖的活动运动源。");
                }
                var output = actor.motion.Output;
                var collisionMember = -1;
                if (output.HasDominantCollisionPolicy && output.CollisionSource?.IsActive == true &&
                    !order.TryGetValue(output.CollisionSource, out collisionMember))
                    throw new InvalidOperationException($"角色 {id} 的碰撞策略来源不受支持。");
                output.CollisionSource = null;
                actors[index] = new ActorMotion(id, version, actor.transform.Value, actor.motion.State, output,
                    collisionMember, pipeline.Policy.CaptureState(), members.ToArray(), loco,
                    actor.hasMoveInput ? (actor.moveInput.Dx, actor.moveInput.Dz) : ((float, float)?)null);
            }
            if (bound.Count != sources.Count)
                throw new InvalidOperationException("运动来源未完整绑定角色名单。");
            return new LocalStateSyncMotionRosterCut(in stamp, actors, sources.ToArray(), liveHitCast.ToArray(),
                continuous.NextModifierSourceId, intervalEntries, intervalPositions.ToArray(), pausedByTags, buffs,
                buffPositions.ToArray(), castPosition);
        }

        /// <summary>
        /// 在未公开的候选中重绑正式求解器、运动源和管理器。调用方先恢复同刻角色、碰撞体与施法依赖；失败即丢弃候选。
        /// </summary>
        private static bool MatchesPassiveIntervalSource(MobaTriggerIntervalContinuousRuntime interval,
            in MobaExecutionContextNode owner, int tick)
        {
            var source = interval.SourceSnapshot;
            return source.ContextKind == EffectContextKind.ContinuousPeriodic && source.ConfigId == interval.ProcessId &&
                source.SourceActorId == owner.SourceActorId && source.TargetActorId == owner.TargetActorId &&
                source.SourceContextId == owner.ContextId && source.ParentContextId == owner.ContextId &&
                source.RootContextId == owner.ContextId && source.OwnerContextId == owner.ContextId &&
                source.Frame >= owner.CreatedFrame && source.Frame <= tick && !source.SkillRuntimeHandle.IsValid;
        }

        internal void Restore(IWorldResolver services, in LocalStateSyncCastStamp stamp)
        {
            var registry = services.Resolve<MobaActorRegistry>();
            var manager = services.Resolve<MobaContinuousManager>();
            var existing = manager.GetAllContinuous();
            var restoredCastPipeline = _castPosition.HasValue && existing.Count == 1
                ? existing[0] as SkillPipelineContinuousRuntime : null;
            if (!_stamp.Matches(in stamp) || services.Resolve<IFrameTime>().Frame.Value != stamp.Tick ||
                !registry.CopyActorIdsInOrder().SequenceEqual(_actors.Select(actor => actor.Id)) ||
                (_castPosition is { } expectedCast ? restoredCastPipeline == null || restoredCastPipeline.Config.Id != expectedCast.Key : existing.Count != 0))
                throw new InvalidOperationException("候选的提交、完整名单或运动管理器不匹配。");

            var contexts = services.Resolve<MobaExecutionContextRegistry>();
            var casts = services.Resolve<MobaSkillCastRuntimeService>();
            for (var index = 0; index < _sources.Length; index++)
            {
                var source = _sources[index];
                if (source.Hit.IsValid && !contexts.TryGet(source.Hit.ExecutionScope.EffectContextId, out _))
                    throw new InvalidOperationException($"候选缺少碰撞回调上下文 {source.Hit.ExecutionScope.EffectContextId}。");
                var handle = source.Hit.SkillRuntimeHandle;
                if ((handle.IsValid && casts.TryGet(in handle, out _)) != _liveHitCast[index])
                    throw new InvalidOperationException("碰撞回调关联的施法活性与权威截面不一致。");
            }

            var solver = services.Resolve<MobaMotionRuntimeDependencyService>().ResolveDefaultSolver() ??
                throw new InvalidOperationException("候选缺少正式运动求解器。");
            var rebuilt = new IContinuous[_sources.Length];
            var locomotion = services.Resolve<MobaLocomotionRuntimeService>();
            foreach (var row in _actors)
            {
                if (!registry.TryGet(row.Id, out var actor) || !registry.MatchesEntityVersion(row.Id, row.Version) ||
                    !actor.hasMotion || !actor.hasTransform || !actor.transform.Value.Equals(row.Transform) ||
                    (actor.motion.Pipeline != null && actor.motion.Pipeline.CaptureSourceOrder().Any(source => source is not LocomotionMotionSource)))
                    throw new InvalidOperationException($"候选角色 {row.Id} 的生命周期、姿态或运动骨架不匹配。");
                var policy = new MotionPipelinePolicy();
                policy.RestoreState(in row.Policy);
                locomotion.Remove(row.Id);
                var previous = actor.motion.Pipeline;
                var pipeline = new MotionPipeline { Solver = solver, Policy = policy };
                var output = row.Output;
                actor.ReplaceMotion(pipeline, row.State, output, solver, policy, null, true, default);
                previous?.Dispose();
                if (row.Input is { } input) actor.ReplaceMoveInput(input.X, input.Z);
                else if (actor.hasMoveInput) actor.RemoveMoveInput();

                var members = new IMotionSource[row.Order.Length];
                for (var index = 0; index < members.Length; index++)
                {
                    var member = row.Order[index];
                    if (member < 0)
                    {
                        var state = row.Locomotion.Value;
                        var source = locomotion.Create(actor, row.Version, state.Float0);
                        source.ImportSnapshot(in state);
                        members[index] = source;
                    }
                    else
                    {
                        var runtime = _sources[member].Rebuild(registry, pipeline);
                        rebuilt[member] = runtime;
                        members[index] = runtime.LocalMotionSource;
                    }
                }
                pipeline.RestoreSourceMembership(members);
                if (row.CollisionMember >= 0)
                {
                    output.CollisionSource = ((MobaMotionContinuousRuntime)rebuilt[row.CollisionMember]).LocalMotionSource;
                    actor.ReplaceMotion(pipeline, row.State, output, solver, policy, null, true, default);
                }
            }
            if (_intervals.Length == 0 && _buffs == null && !_castPosition.HasValue)
            {
                manager.RestoreLocalRegistration(rebuilt);
                manager.RestoreLocalProjectionOwners(rebuilt, _nextSourceId);
                return;
            }

            var intervals = services.Resolve<MobaTriggerIntervalContinuousService>();
            var prepared = intervals.PrepareLocalRollback(_intervals);
            var ordered = new IContinuous[_pausedByTags.Length];
            if (_castPosition is { } castBinding)
            {
                restoredCastPipeline.RestoreLocalLifecycle(ContinuousState.Active, castBinding.Elapsed, castBinding.Interval);
                ordered[castBinding.Index] = restoredCastPipeline;
            }
            for (var index = 0; index < prepared.Count; index++)
            {
                var position = _intervalPositions[index];
                if (!string.Equals(position.Configuration, MobaContinuousLocalCheckpoint.Capture(prepared[index]).Configuration,
                        StringComparison.Ordinal))
                    throw new InvalidOperationException($"周期对象 {prepared[index].ProcessId} 的配置与权威截面不一致。");
                ordered[position.Index] = prepared[index];
            }
            if (_buffs != null)
            {
                var buffs = _buffs.Restore(services.Resolve<MobaBuffStateRecoveryProvider>(), stamp.Tick,
                        _buffs.IncludesHud ? services.Resolve<MobaPresentationCueSnapshotService>() : null)
                    .ToDictionary(buff => (buff.TargetActorId, buff.BuffId, buff.SourceActorId, buff.SourceContextId));
                foreach (var binding in _buffPositions)
                {
                    if (!buffs.Remove((binding.Target, binding.Buff, binding.Source, binding.Context), out var buff))
                        throw new InvalidOperationException("候选计时 Buff 缺少注册身份。");
                    ordered[binding.Index] = buff;
                }
                if (buffs.Count != 0) throw new InvalidOperationException("候选计时 Buff 含有未绑定的注册项。");
            }
            var motionIndex = 0;
            var paused = new List<IContinuous>();
            for (var index = 0; index < ordered.Length; index++)
            {
                ordered[index] ??= rebuilt[motionIndex++];
                if (_pausedByTags[index]) paused.Add(ordered[index]);
            }
            var rebind = manager.PrepareLocalSubscriptionRebind(ordered);
            intervals.RestoreLocalIndex(prepared);
            manager.RestoreLocalRegistration(ordered);
            rebind();
            manager.RestoreLocalProjectionOwners(ordered, _nextSourceId);
            manager.ProjectLocalOwners(ordered);
            manager.RestoreLocalTagState(paused, registry.CopyActorIdsInOrder());
        }

        private sealed class ActorMotion
        {
            internal readonly int Id, Version, CollisionMember;
            internal readonly Transform3 Transform;
            internal readonly MotionState State;
            internal readonly MotionOutput Output;
            internal readonly MotionPipelinePolicyState Policy;
            internal readonly int[] Order;
            internal readonly MotionSourceSnapshot? Locomotion;
            internal readonly (float X, float Z)? Input;

            internal ActorMotion(int id, int version, Transform3 transform, MotionState state, MotionOutput output,
                int collisionMember, MotionPipelinePolicyState policy, int[] order, MotionSourceSnapshot? locomotion,
                (float X, float Z)? input)
            {
                Id = id;
                Version = version;
                Transform = transform;
                State = state;
                Output = output;
                CollisionMember = collisionMember;
                Policy = policy;
                Order = order;
                Locomotion = locomotion;
                Input = input;
            }
        }

        /// <summary>
        /// 快照导入已确认位置；用同次截面恢复平面快照没有携带的完整旋转和缩放。
        /// </summary>
        internal void RestoreExactPoses(MobaActorRegistry registry)
        {
            foreach (var row in _actors)
            {
                if (!registry.TryGet(row.Id, out var actor) || !registry.MatchesEntityVersion(row.Id, row.Version) ||
                    !actor.hasTransform || !actor.transform.Value.Position.Equals(row.Transform.Position))
                    throw new InvalidOperationException($"角色 {row.Id} 的快照姿态或生命周期不匹配。");
                actor.ReplaceTransform(row.Transform);
            }
        }
    }
}
