using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services;
using MemoryPack;

namespace AbilityKit.Demo.Moba.Rollback
{
    /// <summary>
    /// 本次目标检查点的充分值与身份索引。统一生命周期和关系 Provider 的纯数据校验，
    /// 不查询活体、不保留跨恢复调用的缓存，也不增加新的权威状态或重建资格。
    /// </summary>
    internal sealed class MobaSkillLifecycleSnapshotIndex
    {
        private readonly Dictionary<long, MobaSkillRuntimeRetainRollbackEntry> _retainsById;
        private readonly Dictionary<(long, int, long), MobaSkillRuntimeRetainRollbackEntry> _retainsByChild;

        private MobaSkillLifecycleSnapshotIndex(MobaSkillLifecycleCheckpoint checkpoint,
            Dictionary<string, byte[]> sections, HashSet<int> actorIds,
            MobaExecutionRegistryCheckpoint execution, Dictionary<long, MobaExecutionContextNode> contexts,
            MobaSkillRuntimeLocalRollbackPayload local, MobaSkillRuntimeRollbackPayload skills,
            Dictionary<long, MobaSkillRuntimeRollbackEntry> runtimes)
        {
            Checkpoint = checkpoint; Sections = sections; ActorIds = actorIds;
            Execution = execution; Contexts = contexts; LocalSkills = local; Skills = skills; Runtimes = runtimes;
            _retainsById = new Dictionary<long, MobaSkillRuntimeRetainRollbackEntry>();
            _retainsByChild = new Dictionary<(long, int, long), MobaSkillRuntimeRetainRollbackEntry>();
            foreach (var retain in skills.Retains)
            {
                _retainsById.Add(retain.RetainId, retain);
                _retainsByChild.Add((retain.RuntimeId, retain.ChildKind, retain.ChildId), retain);
            }
        }

        internal MobaSkillLifecycleCheckpoint Checkpoint { get; }
        internal Dictionary<string, byte[]> Sections { get; }
        internal HashSet<int> ActorIds { get; }
        internal MobaExecutionRegistryCheckpoint Execution { get; }
        internal Dictionary<long, MobaExecutionContextNode> Contexts { get; }
        internal MobaSkillRuntimeLocalRollbackPayload LocalSkills { get; }
        internal MobaSkillRuntimeRollbackPayload Skills { get; }
        internal IReadOnlyDictionary<long, MobaSkillRuntimeRollbackEntry> Runtimes { get; }
        internal MobaSkillRuntimeRetainRollbackEntry[] Retains => Skills.Retains;

        internal static MobaSkillLifecycleSnapshotIndex Read(FrameIndex frame, ReadOnlySpan<byte> payload) =>
            Read(frame, MobaSkillLifecycleCheckpointCodec.Decode<MobaSkillLifecycleCheckpoint>(payload));

        internal static MobaSkillLifecycleSnapshotIndex Read(FrameIndex frame, MobaSkillLifecycleCheckpoint checkpoint)
        {
            var sections = MobaSkillLifecycleCheckpointCodec.ReadSections(checkpoint);
            if (checkpoint.Frame != frame.Value)
                throw new InvalidOperationException("Lifecycle checkpoint frame differs from the requested frame.");
            var actors = new HashSet<int>();
            foreach (var id in checkpoint.ActorIds)
                if (id <= 0 || !actors.Add(id))
                    throw new InvalidOperationException("Lifecycle checkpoint contains a duplicate or invalid actor identity.");
            var execution = MobaSkillLifecycleCheckpointCodec.Decode<MobaExecutionRegistryCheckpoint>(sections["execution-contexts"]);
            var nodes = ReadExecutionContexts(execution, frame);
            var local = MemoryPackSerializer.Deserialize<MobaSkillRuntimeLocalRollbackPayload>(sections["skill-runtime"]);
            if (local.Version != 1 || local.RuntimeState == null || local.ExecutionContextNodes == null ||
                local.ExecutionContextNextId != execution.NextContextId)
                throw new InvalidOperationException("Skill and execution registry checkpoints differ.");
            foreach (var node in local.ExecutionContextNodes)
                if (!nodes.TryGetValue(node.ContextId, out var expected) ||
                    !MemoryPackSerializer.Serialize(node).AsSpan().SequenceEqual(
                        MemoryPackSerializer.Serialize(new MobaSkillExecutionContextRollbackEntry(expected))))
                    throw new InvalidOperationException("Skill context section differs from the execution registry checkpoint.");
            var skills = MemoryPackSerializer.Deserialize<MobaSkillRuntimeRollbackPayload>(local.RuntimeState);
            var runtimes = ReadSkills(skills, nodes, actors);
            ValidateLocalExecutionScope(local.ExecutionContextNodes, skills, nodes);
            return new MobaSkillLifecycleSnapshotIndex(checkpoint, sections, actors, execution, nodes, local, skills, runtimes);
        }

        /// <summary>
        /// 值校验之外的同会话检查仍显式针对当前 registry 执行，不缓存放行结果。
        /// </summary>
        internal void ValidateLiveExecution(MobaExecutionContextRegistry registry)
        {
            registry.ValidatePredictionRetraction(Execution.NextContextId);
            foreach (var node in Contexts.Values)
                if (registry.TryGet(node.ContextId, out var live) && !MobaExecutionContextRegistry.HasSameIdentity(live, node))
                    throw new InvalidOperationException("Lifecycle checkpoint changed a surviving execution identity.");
        }

        internal MobaExecutionContextNode RequireSource(MobaExecutionKind kind, int sourceActorId, int configId,
            long sourceContextId, long rootContextId)
        {
            if (!Contexts.TryGetValue(sourceContextId, out var source) || source.IsEnded ||
                source.Kind != kind || source.SourceActorId != sourceActorId || source.ConfigId != configId)
                throw new InvalidOperationException("Relation source context is missing or mismatched in the target lifecycle checkpoint.");
            if (rootContextId != 0 && !Contexts.ContainsKey(rootContextId))
                throw new InvalidOperationException("Relation root context is missing in the target lifecycle checkpoint.");
            return source;
        }

        internal MobaSkillRuntimeRollbackEntry RequireRuntime(in MobaSkillCastRuntimeHandle handle)
        {
            if (!handle.IsValid || !Runtimes.TryGetValue(handle.RuntimeId, out var runtime) ||
                runtime.Generation != handle.Generation || runtime.RootContextId != handle.RootContextId)
                throw new InvalidOperationException("Relation parent runtime does not match the target lifecycle checkpoint.");
            return runtime;
        }

        internal MobaSkillRuntimeRetainRollbackEntry RequireOwnedChild(in MobaSkillCastRuntimeHandle handle,
            MobaSkillRuntimeChildKind kind, long childId)
        {
            RequireRuntime(in handle);
            if (!_retainsByChild.TryGetValue((handle.RuntimeId, (int)kind, childId), out var retain) ||
                retain.Generation != handle.Generation || retain.RootContextId != handle.RootContextId)
                throw new InvalidOperationException("Relation child has no exact target SkillRuntime retain.");
            return retain;
        }

        internal MobaSkillRuntimeRetainRollbackEntry RequireOwnedChild(in MobaSkillCastRuntimeHandle handle,
            MobaSkillRuntimeChildKind kind, long childId, long contextId, int configId)
        {
            var retain = RequireOwnedChild(in handle, kind, childId);
            if (retain.ChildContextId != contextId || retain.ChildConfigId != configId)
                throw new InvalidOperationException("Relation child has no exact target SkillRuntime retain.");
            return retain;
        }

        internal void RequireRetain(in MobaSkillRuntimeRetainHandle expected)
        {
            if (!expected.IsValid) return;
            if (!_retainsById.TryGetValue(expected.RetainId, out var retain) ||
                retain.RuntimeId != expected.Runtime.RuntimeId || retain.Generation != expected.Runtime.Generation ||
                retain.RootContextId != expected.Runtime.RootContextId || retain.ChildKind != (int)expected.Child.Kind ||
                retain.ChildId != expected.Child.ChildId || retain.ChildContextId != expected.Child.ContextId ||
                retain.ChildConfigId != expected.Child.ConfigId)
                throw new InvalidOperationException("Relation retain does not match the target lifecycle SkillRuntime checkpoint.");
        }

        private static Dictionary<long, MobaExecutionContextNode> ReadExecutionContexts(MobaExecutionRegistryCheckpoint state, FrameIndex frame)
        {
            if (state.Version != 1 || state.Nodes == null || state.NextContextId < MobaExecutionContextRegistry.FirstExecutionContextId)
                throw new InvalidOperationException("Invalid lifecycle execution registry checkpoint.");
            var nodes = new Dictionary<long, MobaExecutionContextNode>();
            foreach (var entry in MemoryPackSerializer.Deserialize<MobaSkillExecutionContextRollbackEntry[]>(state.Nodes)
                ?? throw new InvalidOperationException("Execution nodes are missing."))
            {
                if (entry.ContextId < MobaExecutionContextRegistry.FirstExecutionContextId || entry.ContextId >= state.NextContextId ||
                    entry.Kind <= 0 || entry.Kind > byte.MaxValue || !Enum.IsDefined(typeof(MobaExecutionKind), (MobaExecutionKind)entry.Kind) ||
                    entry.CreatedFrame < 0 || entry.CreatedFrame > frame.Value || entry.EndedFrame < 0 ||
                    entry.IsEnded && (entry.EndedFrame < entry.CreatedFrame || entry.EndedFrame > frame.Value) ||
                    !entry.IsEnded && (entry.EndedFrame != 0 || entry.EndReason != 0) ||
                    !nodes.TryAdd(entry.ContextId, entry.ToNode()))
                    throw new InvalidOperationException($"Invalid or duplicate lifecycle execution node: id={entry.ContextId}, kind={entry.Kind}, created={entry.CreatedFrame}, ended={entry.EndedFrame}, checkpoint={frame.Value}.");

            }
            foreach (var node in nodes.Values)
            {
                if (node.ParentContextId == node.ContextId ||
                    MobaExecutionContextRegistry.IsExecutionContextId(node.ParentContextId) &&
                    (node.ParentContextId >= node.ContextId || !nodes.ContainsKey(node.ParentContextId)) ||
                    MobaExecutionContextRegistry.IsExecutionContextId(node.RootContextId) && !nodes.ContainsKey(node.RootContextId) ||
                    MobaExecutionContextRegistry.IsExecutionContextId(node.OwnerContextId) && !nodes.ContainsKey(node.OwnerContextId))
                    throw new InvalidOperationException("Lifecycle execution topology has a missing or cyclic reference.");
            }
            return nodes;
        }

        private static Dictionary<long, MobaSkillRuntimeRollbackEntry> ReadSkills(in MobaSkillRuntimeRollbackPayload state,
            IReadOnlyDictionary<long, MobaExecutionContextNode> nodes, ISet<int> actors)
        {
            if (state.Version != MobaSkillRuntimeRollbackProvider.RuntimePayloadVersion ||
                state.NextRuntimeId <= 0 || state.NextRetainId <= 0 || state.NextGeneration <= 0 ||
                state.Runtimes == null || state.Retains == null)
                throw new InvalidOperationException("Invalid lifecycle skill runtime state.");
            var runtimes = new Dictionary<long, MobaSkillRuntimeRollbackEntry>();
            var roots = new HashSet<long>();
            var childCount = 0;
            var childIdentities = new HashSet<(long, int, long, long, int)>();
            foreach (var runtime in state.Runtimes)
            {
                if (runtime.RuntimeId <= 0 || runtime.RuntimeId >= state.NextRuntimeId || runtime.Generation <= 0 ||
                    runtime.Generation >= state.NextGeneration || runtime.SkillId <= 0 || runtime.SkillLevel <= 0 ||
                    runtime.IsEnded || runtime.IsEnding || !Enum.IsDefined(typeof(SkillCastStage), runtime.Stage) ||
                    !Enum.IsDefined(typeof(MobaSkillRuntimeEndReason), runtime.EndReason) ||
                    !actors.Contains(runtime.CasterActorId) || runtime.TargetActorId > 0 && !actors.Contains(runtime.TargetActorId) ||
                    !runtimes.TryAdd(runtime.RuntimeId, runtime) || !roots.Add(runtime.RootContextId) || runtime.Children == null ||
                    !nodes.TryGetValue(runtime.RootContextId, out var root) || root.Kind != MobaExecutionKind.SkillCast || root.ConfigId != runtime.SkillId)
                    throw new InvalidOperationException("Invalid lifecycle skill identity, actor, or root context.");
                var children = new HashSet<(int, long)>();
                foreach (var child in runtime.Children)
                {
                    if (child.Kind == 0 || !Enum.IsDefined(typeof(MobaSkillRuntimeChildKind), child.Kind) || child.ChildId == 0 ||
                        !children.Add((child.Kind, child.ChildId)) || child.ContextId != 0 &&
                        (!nodes.TryGetValue(child.ContextId, out var node) || node.RootContextId != runtime.RootContextId ||
                         !MobaSkillRuntimeRollbackProvider.MatchesChild(node, child)))
                        throw new InvalidOperationException("Invalid lifecycle skill child context.");
                    childIdentities.Add((runtime.RuntimeId, child.Kind, child.ChildId, child.ContextId, child.ConfigId));
                    childCount++;
                }
            }
            var retainIds = new HashSet<long>();
            var retainedChildren = new HashSet<(long, int, long)>();
            foreach (var retain in state.Retains)
            {
                if (retain.RetainId <= 0 || retain.RetainId >= state.NextRetainId || !retainIds.Add(retain.RetainId) ||
                    !runtimes.TryGetValue(retain.RuntimeId, out var runtime) || runtime.Generation != retain.Generation ||
                    runtime.RootContextId != retain.RootContextId || !retainedChildren.Add((retain.RuntimeId, retain.ChildKind, retain.ChildId)))
                    throw new InvalidOperationException("Invalid lifecycle parent runtime or retain identity.");
                if (!childIdentities.Contains((retain.RuntimeId, retain.ChildKind, retain.ChildId,
                        retain.ChildContextId, retain.ChildConfigId)))
                    throw new InvalidOperationException("Lifecycle retain has no matching target child.");
            }
            if (childCount != state.Retains.Length) throw new InvalidOperationException("Lifecycle children and retains are not one to one.");
            return runtimes;
        }

        private static void ValidateLocalExecutionScope(MobaSkillExecutionContextRollbackEntry[] entries,
            in MobaSkillRuntimeRollbackPayload skills, IReadOnlyDictionary<long, MobaExecutionContextNode> nodes)
        {
            var expected = new HashSet<long>();
            var roots = new HashSet<long>();
            foreach (var runtime in skills.Runtimes)
            {
                roots.Add(runtime.RootContextId);
                expected.Add(runtime.RootContextId);
                foreach (var child in runtime.Children)
                    if (child.ContextId != 0) expected.Add(child.ContextId);
            }
            foreach (var node in nodes.Values)
                if (node.Kind == MobaExecutionKind.SkillPhase && roots.Contains(node.RootContextId))
                    expected.Add(node.ContextId);
            foreach (var entry in entries)
                if (!expected.Remove(entry.ContextId))
                    throw new InvalidOperationException("Duplicate or unrelated local skill execution context.");
            if (expected.Count != 0)
                throw new InvalidOperationException("Local skill section omits target execution contexts.");
        }

    }
}
