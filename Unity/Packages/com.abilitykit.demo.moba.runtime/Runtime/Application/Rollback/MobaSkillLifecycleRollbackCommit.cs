using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Continuous;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Buffs.Core;
using AbilityKit.Demo.Moba.Services.Buffs.Runtime;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.Projectile.Launch;
using MemoryPack;

namespace AbilityKit.Demo.Moba.Rollback
{
    internal enum MobaLifecycleRestoreStage { Detached, Built, Registered, Bound, Projected, Reconciled, AreaRestored, MotionOrdered }

    public sealed partial class MobaSkillLifecycleRollbackPreparation
    {
        // Tests inject after actual stages; production never installs a callback.
        internal Action<MobaLifecycleRestoreStage, bool> RestoreStageCompleted;

        private sealed class TargetState
        {
            internal readonly List<(BuffRuntime Runtime, int TargetActorId)> Buffs = new List<(BuffRuntime, int)>();
            internal readonly List<IContinuous> Instances = new List<IContinuous>();
            internal List<MobaTriggerIntervalContinuousRuntime> Intervals;
            internal List<TriggerModifierContinuous> Modifiers;
            internal int NextSourceId, NextProjectionId;
            internal MobaContinuousLocalCheckpoint[] Order;
            internal List<PreparedMotionPipeline> MotionPipelines;
            internal readonly List<MobaMotionContinuousRuntime> DiscardedMotions = new List<MobaMotionContinuousRuntime>();
        }

        private byte[] CaptureContinuousLocal()
        {
            var entries = new List<MobaContinuousLocalCheckpoint>();
            var instances = _continuous.GetAllContinuous();
            foreach (var instance in instances)
            {
                if (!(instance is MobaContinuousRuntimeBase runtime))
                    throw new InvalidOperationException("Local lifecycle recovery requires a continuous state accessor.");
                var entry = MobaContinuousLocalCheckpoint.Capture(runtime);
                entry.PausedByTags = _continuous.IsLocallyPausedByTags(runtime);
                entries.Add(entry);
            }
            return MobaSkillLifecycleCheckpointCodec.Encode(entries.ToArray());
        }

        private TargetState PrepareTarget(FrameIndex frame, MobaSkillLifecycleSnapshotIndex targetState,
            IReadOnlyList<BuffContinuousRuntime> stagedBuffs, int[] actorIds, bool allowRetractedLaunchers = false)
        {
            var sections = targetState.Sections;
            var result = new TargetState
            {
                Order = MobaSkillLifecycleCheckpointCodec.Decode<MobaContinuousLocalCheckpoint[]>(sections["continuous-local"]),
            };
            var launches = PrepareProjectileLaunches(frame, targetState, result.Order, actorIds, allowRetractedLaunchers);
            result.Instances.AddRange(launches);
            var metadata = MobaSkillLifecycleCheckpointCodec.Decode<MobaBuffLocalRollbackEntry[]>(sections["buff-local"]);
            var states = MemoryPackSerializer.Deserialize<MobaBuffStateRecoveryPayload>(sections["buffs"]);
            foreach (var entry in states.Entries)
            {
                BuffRuntime runtime = null;
                foreach (var continuous in stagedBuffs)
                    if (continuous.TargetActorId == entry.TargetActorId && continuous.BuffId == entry.BuffId &&
                        continuous.SourceActorId == entry.SourceActorId && continuous.SourceContextId == entry.SourceContextId)
                        runtime = continuous.Runtime;
                if (runtime == null)
                {
                    runtime = new BuffRuntime();
                    entry.ApplyTo(runtime);
                    foreach (var local in metadata)
                        if (local.TargetActorId == entry.TargetActorId && local.BuffId == entry.BuffId &&
                            local.SourceActorId == entry.SourceActorId && local.SourceContextId == entry.SourceContextId)
                            runtime.ContextSource = local.ContextSource.ToView();
                }
                result.Buffs.Add((runtime, entry.TargetActorId));
            }
            foreach (var buff in stagedBuffs) result.Instances.Add(buff);
            var intervalEntries = _captures.PrepareLifecycleIntervals(sections["continuous"], stagedBuffs,
                out result.NextSourceId, launches);
            result.Intervals = _intervals.PrepareLocalRollback(intervalEntries);
            var executionIds = targetState.Contexts;
            foreach (var interval in result.Intervals)
            {
                if (!_actors.TryGet(interval.SourceActorId, out _) || !_actors.TryGet(interval.TargetActorId, out _))
                    throw new InvalidOperationException("Local interval references an actor outside the target roster.");
                var source = interval.SourceSnapshot;
                foreach (var id in new[] { interval.SourceContextId, source.SourceContextId, source.ParentContextId, source.RootContextId, source.OwnerContextId })
                    if (MobaExecutionContextRegistry.IsExecutionContextId(id) && !executionIds.ContainsKey(id))
                        throw new InvalidOperationException("Local interval execution source is missing from the target registry.");
                if (source.IsValid && (source.SourceActorId != interval.SourceActorId || source.TargetActorId != interval.TargetActorId))
                    throw new InvalidOperationException("Local interval execution source refers to different actors.");
                result.Instances.Add(interval);
            }
            result.Modifiers = MobaTriggerModifierContinuousRollbackProvider.ReadAndValidate(
                sections["trigger-modifiers"], out result.NextProjectionId);
            foreach (var modifier in result.Modifiers)
            {
                if (!_actors.TryGet(modifier.OwnerActorId, out _))
                    throw new InvalidOperationException("Local trigger modifier references an actor outside the target roster.");
                modifier.RestoreLocalLifecycle(modifier.WasPaused ? ContinuousState.Paused : ContinuousState.Active, 0, 0);
                result.Instances.Add(modifier);
            }
            var targetIdentities = new HashSet<(string, long, string, int)>();
            foreach (var entry in result.Order)
                if (entry == null || !targetIdentities.Add(entry.Key))
                    throw new InvalidOperationException("Invalid or duplicate target Continuous identity.");
            foreach (var live in _continuous.GetAllContinuous())
            {
                if (live is MobaMotionContinuousRuntime motion &&
                    !targetIdentities.Contains(MobaContinuousLocalCheckpoint.Capture(motion).Key))
                {
                    ValidatePredictedMotionRetraction(motion, frame, targetState, result.NextSourceId);
                    result.DiscardedMotions.Add(motion);
                    continue;
                }
                if (!(live is BuffContinuousRuntime) && !(live is TriggerModifierContinuous) &&
                    !(live is MobaProjectileLaunchContinuous) &&
                    !(live is SkillPipelineContinuousRuntime) &&
                    !(live is MobaTriggerIntervalContinuousRuntime interval && _intervals.OwnsRuntime(interval)))
                    result.Instances.Add(live);
            }

            var byIdentity = Index(result.Instances);
            var expectedPipelines = new HashSet<(string, long, string, int)>();
            foreach (var runner in SkillRunnerRollbackCodec.Deserialize(sections["pipelines"]).Entries)
            {
                var run = PipelineRollbackStateCodec.Deserialize(runner.Run);
                expectedPipelines.Add((typeof(SkillPipelineContinuousRuntime).FullName, runner.ActorId,
                    $"skill_pipeline:{runner.ActorId}:{runner.SkillId}:{run.ConfigId}:{runner.Context.SourceContextId}", 0));
            }
            var seen = new HashSet<(string, long, string, int)>();
            foreach (var entry in result.Order)
            {
                if (entry == null || string.IsNullOrEmpty(entry.Type) || string.IsNullOrEmpty(entry.Id) ||
                    entry.ElapsedRaw < 0 || entry.IntervalRaw == long.MinValue ||
                    entry.State != (int)ContinuousState.Active && entry.State != (int)ContinuousState.Paused && entry.State != (int)ContinuousState.Inactive ||
                    entry.PausedByTags && entry.State != (int)ContinuousState.Paused || !seen.Add(entry.Key))
                    throw new InvalidOperationException("Invalid local Continuous order or state.");
                if (expectedPipelines.Remove(entry.Key))
                {
                    if (entry.Configuration != null || entry.Motion != null || entry.ProjectileLaunch != null) throw new InvalidOperationException("Pipeline configuration belongs to its runner checkpoint.");
                    continue;
                }
                if (!byIdentity.TryGetValue(entry.Key, out var instance))
                    throw new InvalidOperationException($"Local Continuous membership is outside declared recovery ownership (type={entry.Type}, owner={entry.OwnerId}, id={entry.Id}).");
                if (entry.ModifierSourceId != (instance is MobaMotionContinuousRuntime identifiedMotion ? identifiedMotion.ModifierSourceId : 0))
                    throw new InvalidOperationException("Local Continuous instance identity disagrees with its surviving runtime.");
                if (!(instance.Config is IMobaContinuousPeriodicConfig periodic) || !IsFinitePositive(periodic.IntervalSeconds))
                {
                    if (entry.IntervalRaw < 0)
                        throw new InvalidOperationException("Non-periodic Continuous cannot contain interval backlog.");
                }
                if (instance is MobaMotionContinuousRuntime)
                {
                    if (entry.Motion == null || entry.State != (int)ContinuousState.Active)
                        throw new InvalidOperationException("Managed Motion requires its active exact source checkpoint.");
                    entry.Motion.Validate(instance);
                }
                else if (entry.Motion != null) throw new InvalidOperationException("Unexpected Motion state on another Continuous type.");
                if (!(instance is MobaProjectileLaunchContinuous) && entry.ProjectileLaunch != null)
                    throw new InvalidOperationException("Unexpected projectile launch state on another Continuous type.");
                if (!string.Equals(entry.Configuration, MobaContinuousLocalCheckpoint.Capture(instance).Configuration, StringComparison.Ordinal))
                    throw new InvalidOperationException("Local continuous configuration changed since the checkpoint.");
                if (instance is BuffContinuousRuntime || instance is MobaTriggerIntervalContinuousRuntime interval && result.Intervals.Contains(interval))
                    if ((int)instance.State != entry.State || instance.ElapsedRaw != entry.ElapsedRaw || instance.IntervalRemainingRaw != entry.IntervalRaw)
                        throw new InvalidOperationException("Local continuous sections disagree about timing or state.");
                byIdentity.Remove(entry.Key);
            }
            if (expectedPipelines.Count != 0 || byIdentity.Count != 0)
                throw new InvalidOperationException("Local Continuous membership is incomplete.");
            var sources = new HashSet<(int, int)>();
            var motionSources = new HashSet<AbilityKit.Combat.MotionSystem.Core.IMotionSource>();
            foreach (var instance in result.Instances)
            {
                if (instance is MobaMotionContinuousRuntime motion && !motionSources.Add(motion.LocalMotionSource))
                    throw new InvalidOperationException("Managed Motion source has multiple Continuous owners.");
                if (instance.Config is IMobaContinuousProjectionConfig projection && projection.ModifierSourceId != 0 &&
                    !sources.Add((projection.OwnerActorId, projection.ModifierSourceId)))
                    throw new InvalidOperationException("Local continuous projection sources collide.");
            }
            result.MotionPipelines = PrepareMotionPipelineOrders(result.Order, result.Instances,
                MobaSkillLifecycleCheckpointCodec.Decode<MobaLocomotionCheckpoint[]>(sections["locomotion-local"]),
                MobaSkillLifecycleCheckpointCodec.Decode<MobaMotionPipelineCheckpoint[]>(sections["motion-pipelines"]), actorIds, frame.Value,
                result.DiscardedMotions);
            _continuous.ValidateLocalSubscriptions(result.Instances);
            return result;
        }

        /// <summary>
        /// 仅撤下由独立出生帧、执行来源身份和分配器共同证明的新运动。
        /// 原实例与来源引用保留到提交完成，局部补偿可恢复原注册及管线次序。
        /// </summary>
        private void ValidatePredictedMotionRetraction(MobaMotionContinuousRuntime motion, FrameIndex frame,
            MobaSkillLifecycleSnapshotIndex target, int nextSourceId)
        {
            motion.ValidateLocalMotionBinding();
            /*
             * 来源视图的 Parent 是供下游挂接的节点，可为来源自身；节点 Parent 是上游。
             * 无目标的执行节点允许动作补齐目标，补齐值仍须与 Motion 冻结身份一致。
             */
            motion.TryGetContextSource(out var detailSource);
            _skills.ExecutionContextRegistry.TryGet(detailSource.SourceContextId, out var detailNode);
            if (motion.ModifierSourceId < nextSourceId || motion.ModifierSourceId >= _continuous.NextModifierSourceId ||
                !target.ActorIds.Contains(motion.OwnerActorId) || !target.ActorIds.Contains(motion.SourceActorId) ||
                !target.ActorIds.Contains(motion.TargetActorId) ||
                motion.BornFrame <= frame.Value ||
                !motion.TryGetContextSource(out var source) || !source.IsValid ||
                source.SourceContextId != motion.SourceContextId || source.SourceActorId != motion.SourceActorId ||
                source.TargetActorId != motion.TargetActorId ||
                !_skills.ExecutionContextRegistry.TryGet(source.SourceContextId, out var node) ||
                node.CreatedFrame != source.Frame || node.Kind != source.ExecutionKind || node.ConfigId != source.ConfigId ||
                node.SourceActorId != source.SourceActorId ||
                (node.TargetActorId != 0 && node.TargetActorId != source.TargetActorId) ||
                node.RootContextId != source.RootContextId ||
                (source.ParentContextId != node.ContextId && source.ParentContextId != node.ParentContextId) ||
                node.OwnerContextId != source.OwnerContextId)
                throw new InvalidOperationException("Extra Motion has no complete post-checkpoint birth, source or owner proof. " +
                    $"frame={frame.Value}, born={motion.BornFrame}, allocator={motion.ModifierSourceId}/{nextSourceId}/{_continuous.NextModifierSourceId}, " +
                    $"actors={motion.SourceActorId}/{motion.TargetActorId}/{motion.OwnerActorId}, source={detailSource.IsValid}, " +
                    $"context={motion.SourceContextId}/{detailSource.SourceContextId}/{detailNode.ContextId}, " +
                    $"sourceFrame={detailSource.Frame}/{detailNode.CreatedFrame}, kind={detailSource.ExecutionKind}/{detailNode.Kind}, " +
                    $"config={detailSource.ConfigId}/{detailNode.ConfigId}, sourceActors={detailSource.SourceActorId}/{detailSource.TargetActorId}/{detailNode.SourceActorId}/{detailNode.TargetActorId}, " +
                    $"root={detailSource.RootContextId}/{detailNode.RootContextId}, parent={detailSource.ParentContextId}/{detailNode.ParentContextId}, owner={detailSource.OwnerContextId}/{detailNode.OwnerContextId}");
            if (target.Contexts.TryGetValue(source.SourceContextId, out var targetNode))
            {
                if (!MobaExecutionContextRegistry.HasSameIdentity(node, targetNode))
                    throw new InvalidOperationException("Extra Motion source identity differs from the surviving target context.");
            }
            else if (node.CreatedFrame <= frame.Value || node.ContextId < target.Execution.NextContextId)
                throw new InvalidOperationException("Extra Motion source has no target identity or post-checkpoint birth proof.");
            var handle = source.SkillRuntimeHandle;
            if (handle.IsValid)
            {
                if (_skills.TryGet(handle.RuntimeId, out var runtime))
                {
                    if (runtime.Generation != handle.Generation || runtime.RootContextId != handle.RootContextId ||
                        runtime.RootContextId != source.RootContextId)
                        throw new InvalidOperationException("Extra Motion refers to a different-generation Cast runtime.");
                }
                else
                {
                    /*
                     * 无 retain 的短 Cast 可先于其 Motion 正常结束。来源句柄是出生时的历史身份，
                     * 不能据此要求 Cast 仍存活；只在已结束的同源根及当前分配器均能证明时撤下。
                     * 当前仍存在同 ID 的其它代、未结束根或外来句柄继续在零导入预检拒绝。
                     */
                    var current = _skills.CaptureRollbackSnapshot();
                    if (handle.RootContextId != source.RootContextId || handle.RuntimeId >= current.NextRuntimeId ||
                        handle.Generation >= current.NextGeneration ||
                        !_skills.ExecutionContextRegistry.TryGet(handle.RootContextId, out var root) ||
                        root.Kind != MobaExecutionKind.SkillCast || !root.IsEnded ||
                        root.SourceActorId != source.SourceActorId || root.CreatedFrame > motion.BornFrame)
                        throw new InvalidOperationException("Extra Motion has no completed historical Cast proof.");
                }
            }
        }

        private static Dictionary<(string, long, string, int), MobaContinuousRuntimeBase> Index(IReadOnlyList<IContinuous> instances)
        {
            var index = new Dictionary<(string, long, string, int), MobaContinuousRuntimeBase>();
            foreach (var instance in instances)
                if (!(instance is MobaContinuousRuntimeBase runtime) ||
                    !index.TryAdd(MobaContinuousLocalCheckpoint.Capture(runtime).Key, runtime))
                    throw new InvalidOperationException("Local continuous identities are unsupported or duplicate.");
            return index;
        }

        private static bool IsFinitePositive(float value) => value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);

        private List<IContinuous> RestoreOrder(MobaContinuousLocalCheckpoint[] order, IReadOnlyList<IContinuous> instances,
            List<PreparedMotionPipeline> pipelines, bool compensate, out List<IContinuous> tagPaused)
        {
            var index = Index(instances);
            var result = new List<IContinuous>();
            tagPaused = new List<IContinuous>();
            /*
             * 撤下来源后的失败补偿先接回原管线成员，再校验并恢复原来源值。
             * 否则同实例绑定预检会把本次提交已经拆下的来源误判为外部丢失。
             */
            if (compensate) RestoreMotionPipelines(pipelines, true);
            foreach (var entry in order)
            {
                if (!index.TryGetValue(entry.Key, out var runtime))
                    throw new InvalidOperationException("Rebuilt continuous is missing from the target order.");
                index.Remove(entry.Key);
                runtime.RestoreLocalLifecycle((ContinuousState)entry.State, entry.ElapsedRaw, entry.IntervalRaw);
                entry.Motion?.Restore(runtime);
                if (entry.PausedByTags) tagPaused.Add(runtime);
                result.Add(runtime);
            }
            if (index.Count != 0) throw new InvalidOperationException("Unexpected rebuilt continuous registration.");
            if (!compensate) RestoreMotionPipelines(pipelines, false);
            _continuous.RestoreLocalRegistration(result);
            return result;
        }

        /// <summary>
        /// 提交前重新预检独立恢复计划；失败只补偿本组状态，
        /// 世界级部分恢复结果仍由外层协调器报告。
        /// </summary>
        public void Commit(MobaSkillLifecycleRestorePlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            var frame = new FrameIndex(plan.Frame);
            var bytes = plan.CopyCheckpoint();
            var targetState = MobaSkillLifecycleSnapshotIndex.Read(frame, bytes);
            PrepareCore(frame, bytes, null, out var targetRunners, targetState, allowRetractedLaunchers: true);
            var checkpoint = targetState.Checkpoint;
            var sections = targetState.Sections;
            var execution = targetState.Execution;
            var localSkills = targetState.LocalSkills;
            var skills = targetState.Skills;
            var targetAreas = MobaSkillLifecycleCheckpointCodec.Decode<MobaAreaRuntimeRollbackCheckpoint>(sections["areas"]);
            var contexts = MemoryPackSerializer.Deserialize<MobaContextEntityRollbackPayload>(sections["context-entities"]);
            var metadata = MobaSkillLifecycleCheckpointCodec.Decode<MobaBuffLocalRollbackEntry[]>(sections["buff-local"]);
            targetState.ValidateLiveExecution(_skills.ExecutionContextRegistry);
            var nodes = targetState.Contexts;
            var target = PrepareTarget(frame, targetState, _buffs.PrepareLocalRollback(sections["buffs"], metadata,
                skills, nodes, new HashSet<long>(contexts.EntityIds)), checkpoint.ActorIds, allowRetractedLaunchers: true);

            // Backups retain live object identities until all fallible stages have completed.
            var oldInstances = _continuous.GetAllContinuous();
            var oldOrder = MobaSkillLifecycleCheckpointCodec.Decode<MobaContinuousLocalCheckpoint[]>(CaptureContinuousLocal());
            var oldLocomotion = CaptureLocomotionLocal();
            /*
             * 保留原槽位引用和值直到所有可能失败阶段结束；补偿不能用新骨架
             * 冒充原来源引用。原 Pipeline 完整顺序也由该计划持有。
             */
            var oldMotionPipelines = PrepareMotionPipelineOrders(oldOrder, oldInstances, oldLocomotion,
                CaptureMotionPipelineOrders(), checkpoint.ActorIds);
            var oldCaptures = new Dictionary<MobaContinuousRuntimeBase, Dictionary<MobaContinuousModifierCaptureKey, MobaModifierCapturedValue>>();
            var oldIntervals = new List<MobaTriggerIntervalContinuousRuntime>();
            foreach (var instance in oldInstances)
            {
                var runtime = (MobaContinuousRuntimeBase)instance;
                oldCaptures.Add(runtime, new Dictionary<MobaContinuousModifierCaptureKey, MobaModifierCapturedValue>(runtime.StableModifierCaptures));
                if (runtime is MobaTriggerIntervalContinuousRuntime interval && _intervals.OwnsRuntime(interval)) oldIntervals.Add(interval);
            }
            var oldModifiers = _triggerModifiers.GetActive();
            var oldProjectionId = _triggerModifiers.NextProjectionId;
            var oldSourceId = _continuous.NextModifierSourceId;
            var restoreSubscriptions = _continuous.PrepareLocalSubscriptionRebind(oldInstances);
            var restoreSkills = _skills.CaptureLocalCompensation();
            var restoreContexts = _contexts.CaptureLocalLifecycleCompensation();
            var oldNodes = _skills.ExecutionContextRegistry.CaptureLifecycleSnapshot();
            var oldNextContextId = _skills.ExecutionContextRegistry.NextContextId;
            var oldRunners = _pipelines.PrepareRunnerRollbackState(_pipelines.ExportRunnerRollbackState());
            var oldBlackboards = _owners.Export(frame);
            var oldRepositories = CaptureRepositories();
            var oldAreas = _areas.CaptureLocalRollbackState();
            try
            {
                _pipelines.DetachForLocalRollback();
                _continuous.ClearLocalProjections();
                _continuous.RestoreLocalRegistration(Array.Empty<IContinuous>());
                RestoreStageCompleted?.Invoke(MobaLifecycleRestoreStage.Detached, false);

                _skills.ExecutionContextRegistry.RestoreLocalRegistry(new List<MobaExecutionContextNode>(nodes.Values), execution.NextContextId);
                _skillProvider.ImportState(frame, localSkills.RuntimeState);
                BindRetains(target.Buffs, metadata);
                ApplyRepositories(target.Buffs);
                _contexts.RestoreLocalBuffBindings(contexts.NextEntityId, contexts.EntityIds, target.Buffs, frame.Value);
                _areas.RestoreRollbackCheckpoint(targetAreas);
                RestoreStageCompleted?.Invoke(MobaLifecycleRestoreStage.AreaRestored, false);
                _intervals.RestoreLocalIndex(target.Intervals);
                _triggerModifiers.RestoreLocalIndex(target.Modifiers, target.NextProjectionId);
                RestoreStageCompleted?.Invoke(MobaLifecycleRestoreStage.Built, false);

                _continuous.RestoreLocalRegistration(target.Instances);
                RestoreStageCompleted?.Invoke(MobaLifecycleRestoreStage.Registered, false);
                _pipelines.ImportPreparedRunnerRollbackState(targetRunners, localRollback: true);
                var ordered = RestoreOrder(target.Order, _continuous.GetAllContinuous(), target.MotionPipelines, false, out var tagPaused);
                RestoreStageCompleted?.Invoke(MobaLifecycleRestoreStage.MotionOrdered, false);
                _continuous.PrepareLocalSubscriptionRebind(ordered)();
                _owners.Import(frame, sections["owner-blackboards"]);
                RestoreStageCompleted?.Invoke(MobaLifecycleRestoreStage.Bound, false);
                _continuous.RestoreLocalProjectionOwners(ordered, target.NextSourceId);
                _captures.RestoreLocalCaptures(sections["continuous"]);
                _continuous.ProjectLocalOwners(ordered, () => RestoreStageCompleted?.Invoke(MobaLifecycleRestoreStage.Projected, false));
                _continuous.RestoreLocalTagState(tagPaused, checkpoint.ActorIds);
                _buffs.ValidateLocalLifecycleOwnership();
                RestoreStageCompleted?.Invoke(MobaLifecycleRestoreStage.Reconciled, false);
            }
            catch (Exception failure)
            {
                try
                {
                    _pipelines.DetachForLocalRollback();
                    _continuous.ClearLocalProjections();
                    restoreSkills();
                    _skills.ExecutionContextRegistry.RestoreLocalRegistry(oldNodes, oldNextContextId);
                    _areas.RestoreLocalRollbackState(oldAreas);
                    RestoreRepositories(oldRepositories);
                    restoreContexts();
                    foreach (var pair in oldCaptures) pair.Key.RestoreStableModifierCaptures(pair.Value);
                    var baseInstances = new List<IContinuous>();
                    foreach (var instance in oldInstances) if (!(instance is SkillPipelineContinuousRuntime)) baseInstances.Add(instance);
                    _continuous.RestoreLocalRegistration(baseInstances);
                    _intervals.RestoreLocalIndex(oldIntervals);
                    _triggerModifiers.RestoreLocalIndex(oldModifiers, oldProjectionId);
                    _pipelines.ImportPreparedRunnerRollbackState(oldRunners, localRollback: true);
                    var ordered = RestoreOrder(oldOrder, _continuous.GetAllContinuous(), oldMotionPipelines, true, out var paused);
                    ReleaseDetachedPathSources(target.MotionPipelines, compensate: true);
                    restoreSubscriptions();
                    _owners.Import(frame, oldBlackboards);
                    _continuous.RestoreLocalProjectionOwners(ordered, oldSourceId);
                    _continuous.ProjectLocalOwners(ordered);
                    _continuous.RestoreLocalTagState(paused, checkpoint.ActorIds);
                    _buffs.ValidateLocalLifecycleOwnership();
                    RestoreStageCompleted?.Invoke(MobaLifecycleRestoreStage.Reconciled, true);
                }
                catch (Exception compensation)
                {
                    throw new AggregateException("Local skill lifecycle restore and compensation both failed; stop replay.", failure, compensation);
                }
                throw new InvalidOperationException("Local skill lifecycle restore failed; the group's previous state was restored.", failure);
            }
            ReleaseDetachedPathSources(target.MotionPipelines, compensate: false);
            // No normal End/Removed effects or retain releases: the complete target table owns them now.
            foreach (var repository in oldRepositories)
                foreach (var runtime in repository.Value.Items) BuffRepository.ReleaseRuntime(runtime);
            _skills.ExecutionContextRegistry.NotifyLocalRegistryReconciled();
        }

        private sealed class RepositoryBackup
        {
            internal bool HadComponent;
            internal List<BuffRuntime> List;
            internal BuffRuntime[] Items;
        }

        private Dictionary<global::ActorEntity, RepositoryBackup> CaptureRepositories()
        {
            var result = new Dictionary<global::ActorEntity, RepositoryBackup>();
            foreach (var actor in _actors.Entries)
                result.Add(actor.Value, new RepositoryBackup
                {
                    HadComponent = actor.Value.hasBuffs,
                    List = actor.Value.hasBuffs ? actor.Value.buffs.Active : null,
                    Items = actor.Value.hasBuffs && actor.Value.buffs.Active != null ? actor.Value.buffs.Active.ToArray() : Array.Empty<BuffRuntime>(),
                });
            return result;
        }

        private void ApplyRepositories(IReadOnlyList<(BuffRuntime Runtime, int TargetActorId)> buffs)
        {
            foreach (var actor in _actors.Entries)
                if (actor.Value.hasBuffs && actor.Value.buffs.Active != null)
                {
                    actor.Value.buffs.Active.Clear(); BuffRepository.MarkDirty(actor.Value.buffs.Active);
                }
            foreach (var buff in buffs)
            {
                _actors.TryGet(buff.TargetActorId, out var actor);
                var list = new BuffRepository().GetOrCreateList(actor);
                list.Add(buff.Runtime); BuffRepository.MarkDirty(list);
            }
        }

        private static void RestoreRepositories(Dictionary<global::ActorEntity, RepositoryBackup> repositories)
        {
            foreach (var pair in repositories)
            {
                var backup = pair.Value;
                if (pair.Key.hasBuffs && pair.Key.buffs.Active != backup.List) BuffRepository.ReleaseList(pair.Key);
                if (!backup.HadComponent)
                {
                    if (pair.Key.hasBuffs) pair.Key.RemoveBuffs();
                    continue;
                }
                pair.Key.ReplaceBuffs(backup.List);
                if (backup.List == null) continue;
                backup.List.Clear(); backup.List.AddRange(backup.Items); BuffRepository.MarkDirty(backup.List);
            }
        }

        private void BindRetains(IReadOnlyList<(BuffRuntime Runtime, int TargetActorId)> buffs, MobaBuffLocalRollbackEntry[] metadata)
        {
            foreach (var buff in buffs)
            {
                var runtime = buff.Runtime;
                foreach (var local in metadata)
                {
                    if (local.TargetActorId != buff.TargetActorId || local.BuffId != runtime.BuffId ||
                        local.SourceActorId != runtime.SourceId || local.SourceContextId != runtime.SourceContextId || local.RetainId == 0) continue;
                    var child = new MobaSkillRuntimeChildRef(MobaSkillRuntimeChildKind.Buff,
                        runtime.SourceContextId, runtime.SourceContextId, runtime.BuffId);
                    var parent = runtime.SkillRuntimeHandle;
                    if (!_skills.TryFindRetain(parent, child, out var retain) || retain.RetainId != local.RetainId ||
                        retain.Child.ContextId != child.ContextId || retain.Child.ConfigId != child.ConfigId)
                        throw new InvalidOperationException("Restored Buff retain does not match its exact target identity.");
                    runtime.SkillRuntimeRetainHandle = retain;
                }
            }
        }
    }
}
