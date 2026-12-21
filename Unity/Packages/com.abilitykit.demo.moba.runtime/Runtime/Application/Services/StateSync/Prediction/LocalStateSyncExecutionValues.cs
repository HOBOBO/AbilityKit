using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Pipeline;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 有限执行域的有界网络值适配。领域充分状态及静默恢复仍由原所有者负责。
    /// 不传递本地 codec、对象引用或类型名，不在转换期间分配业务身份。
    /// </summary>
    internal static class LocalStateSyncExecutionValues
    {
        internal static MobaSkillRecoveryRuntime Runtime(MobaSkillCastRuntimeSnapshot v)
        {
            if (v.LevelParameters.Count != 0 ||
                v.Children.Any(child => child.Kind != MobaSkillRuntimeChildKind.Buff))
                throw new InvalidOperationException($"有限执行域不覆盖等级参数或非 Buff 子对象：parameters={v.LevelParameters.Count}, " +
                    $"blackboard={string.Join(",", v.BlackboardEntries.Select(entry => entry.Key.Id))}, children={string.Join(",", v.Children.Select(child => child.Kind))}。");
            return new() { RuntimeId = v.RuntimeId,
                Generation = v.Generation,
                RootContextId = v.RootContextId,
                SkillId = v.SkillId,
                SkillSlot = v.SkillSlot,
                SkillLevel = v.SkillLevel,
                Sequence = v.Sequence,
                CasterActorId = v.CasterActorId,
                TargetActorId = v.TargetActorId,
                AimX = v.AimPos.X,
                AimY = v.AimPos.Y,
                AimZ = v.AimPos.Z,
                DirectionX = v.AimDir.X,
                DirectionY = v.AimDir.Y,
                DirectionZ = v.AimDir.Z,
                Stage = (int)v.Stage,
                PipelineEnded = v.PipelineEnded,
                IsEnding = v.IsEnding,
                IsEnded = v.IsEnded,
                EndReason = (int)v.EndReason,
                BaseSkillId = v.BaseSkillId,
                ChampionLevel = v.ChampionLevel, Blackboard = v.BlackboardEntries.Select(Blackboard).ToArray() };
        }

        internal static MobaSkillCastRuntimeSnapshot Runtime(MobaSkillRecoveryRuntime v, MobaSkillRuntimeRetainHandle[] retains) => new(
            v.RuntimeId, v.Generation, v.RootContextId, v.SkillId, v.SkillSlot, v.SkillLevel, v.Sequence,
            v.CasterActorId, v.TargetActorId, new Vec3(v.AimX, v.AimY, v.AimZ),
            new Vec3(v.DirectionX, v.DirectionY, v.DirectionZ), (SkillCastStage)v.Stage,
            v.PipelineEnded, v.IsEnding, v.IsEnded, (MobaSkillRuntimeEndReason)v.EndReason,
            retains.Where(retain => retain.Runtime.RuntimeId == v.RuntimeId).Select(retain => retain.Child).ToArray(),
            v.Blackboard.Select(Blackboard).ToArray(), v.BaseSkillId, championLevel: v.ChampionLevel);

        private static MobaSkillRecoveryBlackboardValue Blackboard(MobaSkillRuntimeBlackboardSnapshotEntry entry)
        {
            var key = entry.Key; var value = entry.Value;
            if (key.Scope != MobaSkillRuntimeBlackboardScope.Cast || entry.ScopeOwnerId != 0 ||
                entry.ActorIds.Length != 0 || entry.ContextIds.Length != 0 || value.Kind != key.ValueKind)
                throw new InvalidOperationException("有限执行黑板只接受 Cast 作用域的独立标量。");
            var result = new MobaSkillRecoveryBlackboardValue { KeyId = key.Id, Name = key.Name,
                Kind = (int)value.Kind, Flags = (int)key.Flags, OwnerModuleId = key.OwnerModuleId,
                IsSnapshotCaptured = entry.IsSnapshotCaptured, IntegerValue = value.IntValue,
                LongValue = value.LongValue, Number = value.Kind == MobaSkillRuntimeValueKind.Float ? value.FloatValue : value.DoubleValue,
                Text = value.StringValue, VectorX = value.Vec3Value.X, VectorY = value.Vec3Value.Y, VectorZ = value.Vec3Value.Z };
            if (value.Kind == MobaSkillRuntimeValueKind.Bool) result.IntegerValue = value.BoolValue ? 1 : 0;
            Blackboard(result);
            return result;
        }

        private static MobaSkillRuntimeBlackboardSnapshotEntry Blackboard(MobaSkillRecoveryBlackboardValue entry)
        {
            if (entry.KeyId <= 0 || string.IsNullOrWhiteSpace(entry.Name) || entry.OwnerModuleId < 0 ||
                (entry.Flags & ~(int)(MobaSkillRuntimeBlackboardFlags.Rollback | MobaSkillRuntimeBlackboardFlags.Snapshot |
                    MobaSkillRuntimeBlackboardFlags.NetworkSync | MobaSkillRuntimeBlackboardFlags.Debug)) != 0 ||
                (entry.Flags & (int)MobaSkillRuntimeBlackboardFlags.Rollback) == 0 ||
                double.IsNaN(entry.Number) || double.IsInfinity(entry.Number))
                throw new InvalidOperationException("有限执行黑板标量或元数据无效。");
            var kind = (MobaSkillRuntimeValueKind)entry.Kind;
            var value = kind switch {
                MobaSkillRuntimeValueKind.Int => MobaSkillRuntimeValue.FromInt(entry.IntegerValue),
                MobaSkillRuntimeValueKind.Long => MobaSkillRuntimeValue.FromLong(entry.LongValue),
                MobaSkillRuntimeValueKind.Float when !float.IsInfinity((float)entry.Number) => MobaSkillRuntimeValue.FromFloat((float)entry.Number),
                MobaSkillRuntimeValueKind.Double => MobaSkillRuntimeValue.FromDouble(entry.Number),
                MobaSkillRuntimeValueKind.Bool when entry.IntegerValue is 0 or 1 => MobaSkillRuntimeValue.FromBool(entry.IntegerValue == 1),
                MobaSkillRuntimeValueKind.String => MobaSkillRuntimeValue.FromString(entry.Text),
                MobaSkillRuntimeValueKind.Vec3 when new[] { entry.VectorX, entry.VectorY, entry.VectorZ }.All(n => !float.IsNaN(n) && !float.IsInfinity(n)) =>
                    MobaSkillRuntimeValue.FromVec3(new Vec3(entry.VectorX, entry.VectorY, entry.VectorZ)),
                _ => throw new InvalidOperationException("有限执行黑板不接受对象、集合或未闭合引用。")
            };
            var key = new MobaSkillRuntimeBlackboardKey(entry.KeyId, entry.Name, kind,
                MobaSkillRuntimeBlackboardScope.Cast, (MobaSkillRuntimeBlackboardFlags)entry.Flags, entry.OwnerModuleId);
            return new MobaSkillRuntimeBlackboardSnapshotEntry(in key, 0, in value, null, null, entry.IsSnapshotCaptured);
        }

        /// <summary>
        /// 直接写入零初始化的持有关系数组，避免按值复制时带入不确定的对齐字节。
        /// </summary>
        internal static MobaSkillRecoveryRetain[] WriteRetains(MobaSkillRuntimeRetainHandle[] handles)
        {
            var retains = new MobaSkillRecoveryRetain[handles.Length];
            for (var index = 0; index < retains.Length; index++)
            {
                ref readonly var handle = ref handles[index];
                ref var retain = ref retains[index];
                retain.RetainId = handle.RetainId;
                retain.RuntimeId = handle.Runtime.RuntimeId;
                retain.Generation = handle.Runtime.Generation;
                retain.RootContextId = handle.Runtime.RootContextId;
                retain.ChildKind = (int)handle.Child.Kind;
                retain.ChildId = handle.Child.ChildId;
                retain.ContextId = handle.Child.ContextId;
                retain.ConfigId = handle.Child.ConfigId;
            }
            return retains;
        }

        internal static MobaSkillRuntimeRetainHandle Retain(MobaSkillRecoveryRetain v) => new(v.RetainId,
            new MobaSkillCastRuntimeHandle(v.RuntimeId, v.Generation, v.RootContextId),
            new MobaSkillRuntimeChildRef((MobaSkillRuntimeChildKind)v.ChildKind, v.ChildId, v.ContextId, v.ConfigId));

        /// <summary>
        /// 在零初始化的目标数组中构造技能事务，保持非托管布局的对齐填充字节稳定。
        /// </summary>
        internal static MobaSkillRecoveryTransaction[] WriteTransactions(IReadOnlyList<MobaSkillEconomyTransactionSnapshot> snapshots)
        {
            var transactions = new MobaSkillRecoveryTransaction[snapshots.Count];
            for (var index = 0; index < transactions.Length; index++)
            {
                var snapshot = snapshots[index];
                ref var transaction = ref transactions[index];
                transaction.RuntimeId = snapshot.Handle.RuntimeId;
                transaction.Generation = snapshot.Handle.Generation;
                transaction.RootContextId = snapshot.Handle.RootContextId;
                transaction.ActorId = snapshot.ActorId;
                transaction.SkillId = snapshot.SkillId;
                transaction.SkillSlot = snapshot.SkillSlot;
                transaction.ResourceType = snapshot.ResourceType;
                transaction.ResourceAmountRaw = snapshot.ResourceAmountRaw;
                transaction.ChargeCost = snapshot.ChargeCost;
                transaction.RefundBeforeCommit = snapshot.RefundBeforeCommit;
                transaction.CooldownMs = snapshot.CooldownMs;
                transaction.CooldownGroupId = snapshot.CooldownGroupId;
                transaction.SharedCooldownMs = snapshot.SharedCooldownMs;
                transaction.GlobalCooldownMs = snapshot.GlobalCooldownMs;
                transaction.State = (int)snapshot.State;
                transaction.RequireExplicitCommit = snapshot.RequireExplicitCommit;
                transaction.ResourceConsumed = snapshot.ResourceConsumed;
                transaction.IgnoreResourceCostCheck = snapshot.IgnoreResourceCostCheck;
            }
            return transactions;
        }

        /// <summary>
        /// 在目标数组中写入击杀返还回执，保持上下文和金额前的对齐字节为零。
        /// </summary>
        internal static MobaSkillRecoveryReceipt[] WriteReceipts(MobaSkillEconomyKillRefundSnapshot[] refunds)
        {
            var receipts = new MobaSkillRecoveryReceipt[refunds.Length];
            for (var index = 0; index < refunds.Length; index++)
            {
                ref readonly var refund = ref refunds[index];
                ref var receipt = ref receipts[index];
                receipt.RuntimeId = refund.Handle.RuntimeId;
                receipt.Generation = refund.Handle.Generation;
                receipt.RootContextId = refund.Handle.RootContextId;
                receipt.ActorId = refund.ActorId;
                receipt.SkillId = refund.SkillId;
                receipt.ResourceType = refund.ResourceType;
                receipt.AmountRaw = refund.AmountRaw;
            }
            return receipts;
        }

        internal static MobaSkillEconomyTransactionSnapshot Transaction(MobaSkillRecoveryTransaction v) => new(
            new MobaSkillCastRuntimeHandle(v.RuntimeId, v.Generation, v.RootContextId), v.ActorId, v.SkillId, v.SkillSlot,
            v.ResourceType, v.ResourceAmountRaw, v.ChargeCost, v.RefundBeforeCommit, v.CooldownMs, v.CooldownGroupId,
            v.SharedCooldownMs, v.GlobalCooldownMs, (MobaSkillEconomyTransactionState)v.State,
            v.RequireExplicitCommit, v.ResourceConsumed, v.IgnoreResourceCostCheck);

        private static MobaSkillRecoverySharedValue Shared(SkillSharedDataRollbackEntry v) => new()
        { Key = v.Key,
                Kind = v.Kind,
                IntegerValue = v.IntegerValue,
                LongValue = v.LongValue,
                Number = v.Number,
                Text = v.Text,
                VectorX = v.VectorValue.X,
                VectorY = v.VectorValue.Y,
                VectorZ = v.VectorValue.Z,
                RuntimeId = v.Handle.RuntimeId,
                Generation = v.Handle.Generation,
                RootContextId = v.Handle.RootContextId };

        private static SkillSharedDataRollbackEntry Shared(MobaSkillRecoverySharedValue v) => new(v.Key, v.Kind,
            v.IntegerValue, v.LongValue, v.Number, v.Text, new Vec3(v.VectorX, v.VectorY, v.VectorZ),
            new MobaSkillCastRuntimeHandle(v.RuntimeId, v.Generation, v.RootContextId));

        /* 网络种类只描述已覆盖阶段，不携带可解析的程序集类型名称。 */
        private static readonly Type[] PhaseTypes = { typeof(AbilityDelayPhase<SkillPipelineContext>),
            typeof(SkillTimelinePhase), typeof(SkillEconomyPhase), typeof(SkillCommitPointPhase), typeof(SkillRulePlanPhase) };

        private static MobaSkillRecoveryPhase[] Phases(PipelinePhaseRollbackState[] phases)
        {
            var values = new List<MobaSkillRecoveryPhase>();
            void Add(PipelinePhaseRollbackState phase, int parent)
            {
                var kind = Array.FindIndex(PhaseTypes, type => type.FullName == phase.PhaseType) + 1;
                if (kind == 0) throw new InvalidOperationException("有限执行域含有未覆盖的阶段种类。");
                var index = values.Count;
                values.Add(new MobaSkillRecoveryPhase { PhaseId = phase.PhaseId, Kind = kind,
                    IsComplete = phase.IsComplete, ParentIndex = parent,
                    Integers = phase.Integers.ToArray(), Longs = phase.Longs.ToArray(), Numbers = phase.Numbers.ToArray() });
                foreach (var child in phase.Children) Add(child, index);
            }
            foreach (var phase in phases) Add(phase, -1);
            return values.ToArray();
        }

        private static PipelinePhaseRollbackState[] Phases(MobaSkillRecoveryPhase[] values)
        {
            var nodes = values.Select(v => new PipelinePhaseRollbackState { PhaseId = v.PhaseId,
                PhaseType = PhaseTypes[v.Kind - 1].FullName, IsComplete = v.IsComplete,
                Integers = v.Integers.ToArray(), Longs = v.Longs.ToArray(), Numbers = v.Numbers.ToArray() }).ToArray();
            for (var index = 0; index < nodes.Length; index++)
                nodes[index].Children = Enumerable.Range(index + 1, nodes.Length - index - 1)
                    .Where(child => values[child].ParentIndex == index).Select(child => nodes[child]).ToArray();
            return nodes.Where((_, index) => values[index].ParentIndex == -1).ToArray();
        }

        internal static MobaSkillRecoveryRunner Runner(SkillRunnerRollbackEntry v)
        {
            var c = v.Context; var policy = v.Policy; var run = v.RunProgress;
            if (v.Stage != 1 || c.IsAborted || c.TargetActorId != 0 || !string.IsNullOrEmpty(c.CharacterModeId) ||
                c.CharacterModePriority != 0 || c.CharacterModeOwnerId != 0 || c.CharacterModeInstanceId != 0 ||
                c.HfsmParameterOwnerId != 0 ||
                c.CastSequence != v.Sequence || c.SourceContextId != v.SourceContextId || c.CastFlowId != v.CastFlowId ||
                c.ResolvedConfiguration.SkillId != v.SkillId || c.ResolvedConfiguration.SkillLevel != v.SkillLevel)
                throw new InvalidOperationException("有限 Pipeline 上下文含有未覆盖的所有者或冻结配置。");
            return new() { ActorId = v.ActorId,
                SkillId = v.SkillId,
                SkillSlot = v.SkillSlot,
                SkillLevel = v.SkillLevel,
                BaseSkillId = v.BaseSkillId,
                Sequence = v.Sequence,
                RuntimeId = v.RuntimeId,
                RuntimeGeneration = v.RuntimeGeneration,
                RootContextId = v.RootContextId,
                SourceContextId = v.SourceContextId,
                CastFlowId = v.CastFlowId,
                TriggerFailReason = v.TriggerFailReason,
                Stage = v.Stage,
                StartFrame = v.StartFrame,
                PhaseContextId = v.PhaseContextId,
                AllowParallel = policy.AllowParallel,
                InterruptRunning = policy.InterruptRunning,
                ConflictGroup = policy.ConflictGroup,
                InterruptPriority = policy.InterruptPriority,
                Uninterruptible = policy.Uninterruptible,
                TargetLostPolicy = (int)policy.TargetLostPolicy,
                ElapsedRaw = c.ElapsedRaw,
                Frame = c.Frame,
                TargetActorId = c.TargetActorId,
                AimX = c.AimPos.X,
                AimY = c.AimPos.Y,
                AimZ = c.AimPos.Z,
                DirectionX = c.AimDir.X,
                DirectionY = c.AimDir.Y,
                DirectionZ = c.AimDir.Z,
                TimelineNextEventIndex = c.TimelineNextEventIndex,
                InputReleased = c.InputReleased,
                SkillCooldownMs = c.SkillCooldownMs,
                FailReason = c.FailReason,
                ResourceType = (int)c.ResolvedConfiguration.ResourceType,
                ResourceCost = c.ResolvedConfiguration.ResourceCost,
                CooldownMs = c.ResolvedConfiguration.CooldownMs,
                HasLevelConfiguration = c.ResolvedConfiguration.HasLevelConfiguration,
                IsAborted = c.IsAborted,
                StartTime = c.StartTime,
                SharedData = c.SharedData.Select(Shared).ToArray(),
                ConfigId = run.ConfigId,
                ConfigName = run.ConfigName,
                CurrentPhaseIndex = run.CurrentPhaseIndex,
                HasCurrentPhase = run.HasCurrentPhase,
                IsPaused = run.IsPaused,
                IsCancelled = run.IsCancelled,
                Phases = Phases(run.Phases),
                DefinitionRevision = v.DefinitionRevision,
                InputActorId = c.SummonInputIdentity.ActorId, InputEntityVersion = c.SummonInputIdentity.EntityVersion,
                InputSequence = c.SummonInputIdentity.InputSequence, InputFrame = c.SummonInputIdentity.Frame };
        }

        internal static SkillRunnerRollbackEntry Runner(MobaSkillRecoveryRunner v)
        {
            var run = new PipelineRunRollbackState { ConfigId = v.ConfigId, ConfigName = v.ConfigName,
                CurrentPhaseIndex = v.CurrentPhaseIndex, HasCurrentPhase = v.HasCurrentPhase,
                IsPaused = v.IsPaused, IsCancelled = v.IsCancelled, Phases = Phases(v.Phases) };
            return new SkillRunnerRollbackEntry
            {
                ActorId = v.ActorId, SkillId = v.SkillId, SkillSlot = v.SkillSlot, SkillLevel = v.SkillLevel,
                BaseSkillId = v.BaseSkillId, Sequence = v.Sequence, RuntimeId = v.RuntimeId,
                RuntimeGeneration = v.RuntimeGeneration, RootContextId = v.RootContextId, SourceContextId = v.SourceContextId,
                CastFlowId = v.CastFlowId, TriggerFailReason = v.TriggerFailReason, Stage = v.Stage,
                StartFrame = v.StartFrame, PhaseContextId = v.PhaseContextId, DefinitionRevision = v.DefinitionRevision,
                Policy = new SkillCastPolicy(v.AllowParallel, v.InterruptRunning, v.ConflictGroup,
                    v.InterruptPriority, v.Uninterruptible, (SkillTargetLostPolicy)v.TargetLostPolicy),
                Context = new SkillPipelineContextRollbackState(v.ElapsedRaw, v.Frame, v.TargetActorId,
                    new Vec3(v.AimX, v.AimY, v.AimZ), new Vec3(v.DirectionX, v.DirectionY, v.DirectionZ),
                    v.Sequence, v.TimelineNextEventIndex, v.InputReleased, v.SkillCooldownMs, v.FailReason,
                    v.SourceContextId, 0, v.CastFlowId, new ResolvedSkillCastConfiguration(v.SkillId, v.SkillLevel,
                        (ResourceType)v.ResourceType, v.ResourceCost, v.CooldownMs, v.HasLevelConfiguration),
                    v.IsAborted, v.StartTime, null, 0, 0, 0, 0,
                    new MobaSummonInputIdentity(v.InputActorId, v.InputEntityVersion, v.InputSequence, v.InputFrame),
                    v.SharedData.Select(Shared).ToArray()),
                RunProgress = run
            };
        }

        internal static MobaSkillRecoveryTimedBuff Buff(MobaBuffStateRecoveryEntry v, MobaBuffLocalRollbackEntry local) => new()
        {
            TargetActorId = v.TargetActorId, BuffId = v.BuffId, RemainingSeconds = v.RemainingSeconds,
            IntervalRemainingSeconds = v.IntervalRemainingSeconds, SourceActorId = v.SourceActorId,
            StackCount = v.StackCount, SourceContextId = v.SourceContextId, RuntimeContextId = v.RuntimeContextId,
            RuntimeContextVersion = v.RuntimeContextVersion, Origin = new MobaSkillRecoveryOrigin
            {
                SourceActorId = v.OriginSourceActorId, TargetActorId = v.OriginTargetActorId,
                ImmediateKind = v.OriginExecutionKind, ImmediateConfigId = v.OriginConfigId,
                ImmediateContextId = v.OriginImmediateContextId, ParentContextId = v.OriginParentContextId,
                RootContextId = v.OriginRootContextId, OwnerContextId = v.OriginOwnerContextId,
                RuntimeId = v.SkillRuntimeId, RuntimeGeneration = v.SkillRuntimeGeneration,
                RuntimeRootContextId = v.SkillRuntimeRootContextId
            },
            Source = Source(local.ContextSource), RetainId = local.RetainId, ModifierSourceId = local.ModifierSourceId,
            DurationRaw = local.DurationRaw ?? throw new InvalidOperationException("有限 Buff 缺少精确时长。"),
            ElapsedRaw = local.ElapsedRaw, IntervalRemainingRaw = local.IntervalRemainingRaw,
            State = local.State, ConfigurationFingerprint = local.Configuration
        };

        internal static (MobaBuffStateRecoveryEntry Entry, MobaBuffLocalRollbackEntry Metadata) Buff(MobaSkillRecoveryTimedBuff v)
        {
            var o = v.Origin;
            return (new MobaBuffStateRecoveryEntry(v.TargetActorId, v.BuffId, v.RemainingSeconds,
                v.IntervalRemainingSeconds, v.SourceActorId, v.StackCount, v.SourceContextId, v.RuntimeContextId,
                v.RuntimeContextVersion, o.SourceActorId, o.TargetActorId, o.ImmediateKind, o.ImmediateConfigId,
                o.ImmediateContextId, o.ParentContextId, o.RootContextId, o.OwnerContextId,
                o.RuntimeId, o.RuntimeGeneration, o.RuntimeRootContextId, true),
                new MobaBuffLocalRollbackEntry { TargetActorId = v.TargetActorId, BuffId = v.BuffId,
                    SourceActorId = v.SourceActorId, SourceContextId = v.SourceContextId, RetainId = v.RetainId,
                    ContextSource = Source(v.Source), HasContinuous = true, ModifierSourceId = v.ModifierSourceId,
                    DurationRaw = v.DurationRaw, ElapsedRaw = v.ElapsedRaw, IntervalRemainingRaw = v.IntervalRemainingRaw,
                    State = v.State, Configuration = v.ConfigurationFingerprint });
        }

        private static MobaSkillRecoveryMotionOrigin Source(MobaBuffContextSourceCheckpoint v) => new()
        { ResolveKind = v.ResolveKind, Boundary = v.Boundary, ContextKind = v.ContextKind, ExecutionKind = v.ExecutionKind, SourceActorId = v.SourceActorId, TargetActorId = v.TargetActorId, SourceContextId = v.SourceContextId, ParentContextId = v.ParentContextId, RootContextId = v.RootContextId, OwnerContextId = v.OwnerContextId, ConfigId = v.ConfigId, TriggerId = v.TriggerId, Frame = v.Frame, RuntimeKind = v.RuntimeKind, RuntimeConfigId = v.RuntimeConfigId, HasLiveRuntime = v.HasLiveRuntime,
            RuntimeId = v.SkillRuntimeId, RuntimeGeneration = v.SkillGeneration, RuntimeRootContextId = v.SkillRootContextId
        };
        private static MobaBuffContextSourceCheckpoint Source(MobaSkillRecoveryMotionOrigin v) => new()
        { ResolveKind = v.ResolveKind, Boundary = v.Boundary, ContextKind = v.ContextKind, ExecutionKind = v.ExecutionKind, SourceActorId = v.SourceActorId, TargetActorId = v.TargetActorId, SourceContextId = v.SourceContextId, ParentContextId = v.ParentContextId, RootContextId = v.RootContextId, OwnerContextId = v.OwnerContextId, ConfigId = v.ConfigId, TriggerId = v.TriggerId, Frame = v.Frame, RuntimeKind = v.RuntimeKind, RuntimeConfigId = v.RuntimeConfigId, HasLiveRuntime = v.HasLiveRuntime,
            SkillRuntimeId = v.RuntimeId, SkillGeneration = v.RuntimeGeneration, SkillRootContextId = v.RuntimeRootContextId
        };
    }
}
