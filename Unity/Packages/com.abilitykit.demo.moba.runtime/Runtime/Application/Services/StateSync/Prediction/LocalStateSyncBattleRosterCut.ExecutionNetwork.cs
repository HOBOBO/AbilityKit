using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    internal sealed partial class LocalStateSyncBattleRosterCut
    {
        private readonly bool _finiteExecution;
        private bool _localMovementCovered;
        private HashSet<long> _replacedContexts;

        /// <summary>
        /// 同一完整 Tick 捕获活动技能执行域。空弹体域只恢复原 allocator，
        /// 技能、Buff 和顺序由原 Roster/Continuous 所有者处理。
        /// </summary>
        internal static LocalStateSyncBattleRosterCut CaptureFiniteExecution(EntitasWorld world,
            in LocalStateSyncCastStamp stamp, GatewayStateSyncActorSnapshot[] rows, int mask, bool localMovement = false)
        {
            var flight = LocalStateSyncProjectileCut.Capture(world, in stamp, mask, rows.Length, emptyDomainOnly: true);
            var cut = new LocalStateSyncBattleRosterCut(world.Services, in stamp, rows, true, flight: flight, finiteSkill: true);
            cut._motionCollision = LocalStateSyncMotionCollisionCut.Capture(world.Services);
            var actors = world.Services.Resolve<MobaActorRegistry>();
            var contexts = world.Services.Resolve<MobaExecutionContextRegistry>();
            foreach (var node in cut._contexts)
                if (actors.IsReplacedHistory(in node, contexts, stamp.Tick))
                    (cut._replacedContexts ??= new HashSet<long>()).Add(node.ContextId);
            if (localMovement)
            {
                if (rows.Length == 0 || rows.Length > MobaSkillRecoveryCodec.MaxRoles ||
                    cut._activeRunner.Entries.Length > 1 || cut._motion.TimedValues.Entries.Length > MobaSkillRecoveryExecutionCodec.MaxBuffs ||
                    cut._passives.Any(entries => entries.Length != 0) || cut._areaMetadata.Areas.Length != 0 ||
                    cut._areaMetadata.DelayedAreaIds.Length != 0)
                    throw new InvalidOperationException($"本地移动组合超出有限执行域的名单、调度或数量边界。角色={rows.Length}，" +
                        $"执行器={cut._activeRunner.Entries.Length}，计时值={cut._motion.TimedValues.Entries.Length}，" +
                        $"被动条目={cut._passives.Sum(entries => entries.Length)}，区域={cut._areaMetadata.Areas.Length}，" +
                        $"延迟区域={cut._areaMetadata.DelayedAreaIds.Length}。");
                var ownerId = stamp.Scope.ActorId;
                if (cut._motion.TimedValues.Entries.Any(entry => entry.SourceActorId != ownerId || entry.TargetActorId != ownerId) ||
                    rows.Any(row => !world.Services.Resolve<MobaActorRegistry>().TryGet(row.ActorId, out var actor) ||
                        actor.hasActorBrain || actor.hasOwnerLink))
                    throw new InvalidOperationException("本地移动组合只覆盖自施自受和固定角色骨架。");
                cut._motion.ValidateFiniteMovement(stamp.Scope.ActorId);
                cut._localMovementCovered = true;
            }
            return cut;
        }

        internal byte[] WriteExecutionNetwork(string fingerprint, bool forRecipient = false)
        {
            var value = CreateExecutionNetwork(fingerprint, forRecipient);
            return MobaSkillRecoveryExecutionCodec.Encode(in value);
        }

        internal byte[] WriteMovementNetwork(string fingerprint, bool forRecipient = false)
        {
            if (!_localMovementCovered) throw new InvalidOperationException("完整移动缺少同次覆盖证明。");
            var movements = _motion.WriteMovementValues(_stamp.Scope.ActorId);
            var common = CreateExecutionNetwork(fingerprint, forRecipient, movement: true);
            var value = MobaSkillRecoveryMovementCodec.Create(in common, movements);
            return MobaSkillRecoveryMovementCodec.Encode(in value);
        }

        private MobaSkillRecoveryPayloadV3 CreateExecutionNetwork(string fingerprint, bool forRecipient, bool movement = false)
        {
            if (_activeRunner == null || _motionCollision == null)
                throw new InvalidOperationException("有限执行域缺少同次完整状态。");
            var buffs = _motion.TimedValues;
            var value = new MobaSkillRecoveryPayloadV3
            {
                Version = MobaSkillRecoveryExecutionCodec.Version,
                Motion = new MobaSkillRecoveryPayloadV2
                {
                    Version = 2, Baseline = CreateNetworkBaseline(fingerprint, true, true, movement),
                    Sources = _motion.WriteFiniteSources(), Bindings = _motion.WriteFiniteBindings(),
                    BroadphaseType = _motionCollision.Broadphase, GridCellSize = _motionCollision.GridCellSize,
                    Colliders = _motionCollision.Colliders.ToArray()
                },
                Runtimes = _casts.Runtimes.Select(LocalStateSyncExecutionValues.Runtime).ToArray(),
                Retains = LocalStateSyncExecutionValues.WriteRetains(_casts.Retains),
                Transactions = LocalStateSyncExecutionValues.WriteTransactions(_economy.Transactions),
                Receipts = LocalStateSyncExecutionValues.WriteReceipts(_economy.KillRefunds),
                Sequences = _activeRunner.Sequences.Select(item => new MobaSkillRecoverySequence { ActorId = item.Key, Sequence = item.Value }).ToArray(),
                Runners = _activeRunner.Entries.Select(LocalStateSyncExecutionValues.Runner).ToArray(),
                Buffs = buffs.Entries.Select(entry => LocalStateSyncExecutionValues.Buff(entry,
                    buffs.Metadata.Single(local => local.TargetActorId == entry.TargetActorId && local.BuffId == entry.BuffId &&
                        local.SourceActorId == entry.SourceActorId && local.SourceContextId == entry.SourceContextId))).ToArray(),
                BuffContextIds = buffs.ContextIds, NextBuffContextId = buffs.NextContextId,
                Hud = buffs.Hud.Select(item => new MobaSkillRecoveryBuffHud { InstanceKey = item.Key,
                    SourceVersion = item.SourceVersion, TargetVersion = item.TargetVersion }).ToArray(),
                Continuous = _motion.WriteExecutionOrder()
            };
            if (forRecipient) ProjectRecipientContexts(ref value);
            ValidateExecutionNetwork(value, in _stamp);
            return value;
        }

        /// <summary>
        /// 仅在接收者截面中排除已结束且封闭的远端历史。逐边验证两侧均封闭，
        /// 因而任意深度的祖先都不会跨界；原注册表、节点顺序和分配游标保持不变。
        /// </summary>
        private void ProjectRecipientContexts(ref MobaSkillRecoveryPayloadV3 value)
        {
            var baseline = value.Motion.Baseline;
            var actorId = _stamp.Scope.ActorId;
            if (baseline.Contexts.All(node => node.SourceActorId == actorId)) return;
            var nodes = baseline.Contexts.ToDictionary(node => node.ContextId);
            var remote = new HashSet<long>();
            foreach (var node in baseline.Contexts)
            {
                if (node.SourceActorId == actorId) continue;
                if (!node.IsEnded || node.SourceActorId <= 0 ||
                    (!baseline.Roles.Any(role => role.ActorId == node.SourceActorId) && _replacedContexts?.Contains(node.ContextId) != true) ||
                    node.TargetActorId != 0 && node.TargetActorId != node.SourceActorId ||
                    node.ContextId <= 0 || node.ContextId >= baseline.NextContextId || node.CreatedFrame < 0 ||
                    node.EndedFrame < node.CreatedFrame || node.EndedFrame > baseline.Tick ||
                    node.Kind <= 0 || node.Kind > byte.MaxValue || !Enum.IsDefined(typeof(MobaExecutionKind), (MobaExecutionKind)node.Kind) ||
                    node.OriginKind < 0 || node.OriginKind > byte.MaxValue || !Enum.IsDefined(typeof(MobaExecutionKind), (MobaExecutionKind)node.OriginKind))
                    throw new InvalidOperationException("远端执行上下文缺少同次名单或换人退场证明，或不是已结束的独立历史。");
                remote.Add(node.ContextId);
            }
            foreach (var node in baseline.Contexts)
            {
                if (node.ParentContextId != 0 && node.ParentContextId >= node.ContextId ||
                    !SameActor(node.ParentContextId, node.SourceActorId) || !SameActor(node.RootContextId, node.SourceActorId) ||
                    !SameActor(node.OwnerContextId, node.SourceActorId))
                    throw new InvalidOperationException("执行上下文依赖缺失、成环或跨角色。");
            }
            foreach (var character in _characterHfsm.CopyValues())
            {
                RequireLocal(character.Action.CastInstanceId);
                RequireLocal(character.Facts.CastInstanceId);
            }
            foreach (var cast in value.Runtimes) RequireLocal(cast.RootContextId);
            foreach (var retain in value.Retains)
            {
                RequireLocal(retain.RootContextId);
                RequireLocal(retain.ContextId);
                RequireLocal(retain.ChildId);
            }
            foreach (var transaction in value.Transactions) RequireLocal(transaction.RootContextId);
            ValidateExecutionReceipts(value, nodes, actorId, remote);
            value.Receipts = value.Receipts.Where(receipt => receipt.ActorId == actorId).ToArray();
            foreach (var runner in value.Runners)
            {
                RequireLocal(runner.RootContextId);
                RequireLocal(runner.SourceContextId);
                RequireLocal(runner.PhaseContextId);
                foreach (var item in runner.SharedData) RequireLocal(item.RootContextId);
            }
            foreach (var motion in value.Motion.Sources)
            {
                RequireLocal(motion.SourceContextId);
                RequireSource(motion.Source);
            }
            foreach (var buff in value.Buffs)
            {
                RequireLocal(buff.SourceContextId);
                RequireSource(buff.Source);
                RequireLocal(buff.Origin.ImmediateContextId);
                RequireLocal(buff.Origin.ParentContextId);
                RequireLocal(buff.Origin.RootContextId);
                RequireLocal(buff.Origin.OwnerContextId);
                RequireLocal(buff.Origin.RuntimeRootContextId);
            }
            value.Motion.Baseline.Contexts = baseline.Contexts.Where(node => !remote.Contains(node.ContextId)).ToArray();

            bool SameActor(long id, int source) => id == 0 || nodes.TryGetValue(id, out var dependency) && dependency.SourceActorId == source;

            void RequireLocal(long id)
            {
                if (!SameActor(id, actorId)) throw new InvalidOperationException("有限执行域仍引用远端或缺失的执行上下文。");
            }

            void RequireSource(MobaSkillRecoveryMotionOrigin source)
            {
                RequireLocal(source.SourceContextId);
                RequireLocal(source.ParentContextId);
                RequireLocal(source.RootContextId);
                RequireLocal(source.OwnerContextId);
                RequireLocal(source.RuntimeRootContextId);
            }
        }

        private static void ValidateExecutionNetwork(MobaSkillRecoveryPayloadV3 value, in LocalStateSyncCastStamp stamp)
        {
            var scope = stamp.Scope; var tick = stamp.Tick; var baseline = value.Motion.Baseline;
            ValidateFiniteMotion(value.Motion, in stamp);
            var owner = baseline.Roles.SingleOrDefault(role => role.ActorId == scope.ActorId);
            if (baseline.Tick != tick || owner.ActorId != scope.ActorId || owner.EntityVersion != scope.EntityVersion ||
                baseline.OwnerColliderId <= 0 || baseline.ColliderActorOrder.Length != baseline.Roles.Length ||
                !baseline.Roles.Select(role => role.ActorId).SequenceEqual(baseline.Roles.Select(role => role.ActorId).OrderBy(id => id)) ||
                !baseline.ColliderActorOrder.OrderBy(id => id).SequenceEqual(baseline.Roles.Select(role => role.ActorId)))
                throw new InvalidOperationException("有限执行域缺少同次角色或碰撞身份。");
            var nodes = baseline.Contexts.ToDictionary(node => node.ContextId);
            foreach (var node in baseline.Contexts)
            {
                if (node.Kind < 0 || node.Kind > byte.MaxValue || !Enum.IsDefined(typeof(MobaExecutionKind), (MobaExecutionKind)node.Kind) ||
                    node.OriginKind < 0 || node.OriginKind > byte.MaxValue || !Enum.IsDefined(typeof(MobaExecutionKind), (MobaExecutionKind)node.OriginKind) ||
                    node.SourceActorId != scope.ActorId || node.TargetActorId != 0 && node.TargetActorId != scope.ActorId ||
                    new[] { node.ParentContextId, node.RootContextId, node.OwnerContextId }.Any(id => id != 0 && !nodes.ContainsKey(id)))
                    throw new InvalidOperationException("有限执行域上下文依赖或归属不完整。");
                var seen = new System.Collections.Generic.HashSet<long>(); var cursor = node;
                while (cursor.ParentContextId != 0)
                {
                    if (!seen.Add(cursor.ContextId)) throw new InvalidOperationException("执行上下文成环。");
                    cursor = nodes[cursor.ParentContextId];
                }
                if (!node.IsEnded && node.Kind != (int)MobaExecutionKind.SkillCast && node.Kind != (int)MobaExecutionKind.SkillPhase &&
                    node.Kind != (int)MobaExecutionKind.BuffApply)
                    throw new InvalidOperationException("执行上下文含有未覆盖活动域。");
            }
            if (value.Runtimes.Select(item => item.RuntimeId).Distinct().Count() != value.Runtimes.Length ||
                value.Retains.Select(item => item.RetainId).Distinct().Count() != value.Retains.Length ||
                value.Sequences.Any(item => !baseline.Roles.Any(role => role.ActorId == item.ActorId) || item.Sequence <= 0) ||
                !value.Sequences.Select(item => item.ActorId).SequenceEqual(value.Sequences.Select(item => item.ActorId).Distinct().OrderBy(id => id)))
                throw new InvalidOperationException("有限执行域身份或序列重复。");
            foreach (var cast in value.Runtimes)
            {
                if (cast.Blackboard.Select(entry => entry.KeyId).Distinct().Count() != cast.Blackboard.Length ||
                    cast.Blackboard.Select(entry => entry.Name).Distinct().Count() != cast.Blackboard.Length)
                    throw new InvalidOperationException("有限执行域黑板身份重复。");
                if (cast.RuntimeId <= 0 || cast.RuntimeId >= baseline.NextRuntimeId || cast.Generation <= 0 || cast.Generation >= baseline.NextGeneration ||
                    cast.CasterActorId != scope.ActorId || cast.TargetActorId != 0 || cast.IsEnding || cast.IsEnded ||
                    !Enum.IsDefined(typeof(SkillCastStage), cast.Stage) || !Enum.IsDefined(typeof(MobaSkillRuntimeEndReason), cast.EndReason) ||
                    cast.BaseSkillId <= 0 || cast.ChampionLevel <= 0 || cast.Sequence <= 0 ||
                    !value.Sequences.Any(item => item.ActorId == cast.CasterActorId && item.Sequence >= cast.Sequence) ||
                    !owner.Slots.Any(slot => slot.Slot == cast.SkillSlot && slot.SkillId == cast.SkillId && slot.Level == cast.SkillLevel) ||
                    !nodes.TryGetValue(cast.RootContextId, out var root) || root.Kind != (int)MobaExecutionKind.SkillCast || root.IsEnded ||
                    root.SourceActorId != scope.ActorId ||
                    new[] { cast.AimX, cast.AimY, cast.AimZ, cast.DirectionX, cast.DirectionY, cast.DirectionZ }.Any(number => float.IsNaN(number) || float.IsInfinity(number)) ||
                    cast.PipelineEnded == value.Runners.Any(runner => runner.RuntimeId == cast.RuntimeId) ||
                    cast.PipelineEnded && !value.Retains.Any(retain => retain.RuntimeId == cast.RuntimeId))
                    throw new InvalidOperationException("活动施法身份、阶段或保活关系不完整。");
            }
            foreach (var runner in value.Runners)
            {
                /*
                 * 正式输入处理器为所有技能保存来源身份；这不是活动召唤物。
                 * 允许旧的直接调用缺省值，非空身份必须属于当前控制角色及原启动刻。
                 */
                var hasInput = runner.InputActorId != 0 || runner.InputEntityVersion != 0 ||
                    runner.InputSequence != 0 || runner.InputFrame != 0;
                if (hasInput && (runner.InputActorId != scope.ActorId || runner.InputEntityVersion != scope.EntityVersion ||
                    runner.InputSequence <= 0 || runner.InputFrame != runner.StartFrame))
                    throw new InvalidOperationException("Pipeline 来源输入身份不匹配。");
                var cast = value.Runtimes.SingleOrDefault(item => item.RuntimeId == runner.RuntimeId);
                if (cast.RuntimeId == 0 || runner.Stage != 1 || runner.ActorId != cast.CasterActorId || runner.RuntimeGeneration != cast.Generation ||
                    runner.RootContextId != cast.RootContextId || runner.SourceContextId != cast.RootContextId || runner.SkillId != cast.SkillId ||
                    runner.SkillSlot != cast.SkillSlot || runner.SkillLevel != cast.SkillLevel || runner.Sequence != cast.Sequence ||
                    runner.BaseSkillId != cast.BaseSkillId || runner.StartFrame < 0 || runner.StartFrame > tick ||
                    runner.ElapsedRaw < 0 || runner.Frame < runner.StartFrame || runner.Frame > tick || runner.IsAborted ||
                    !Enum.IsDefined(typeof(SkillTargetLostPolicy), runner.TargetLostPolicy) ||
                    !nodes.TryGetValue(runner.PhaseContextId, out var phase) || phase.Kind != (int)MobaExecutionKind.SkillPhase ||
                    phase.IsEnded || phase.RootContextId != cast.RootContextId ||
                    runner.SharedData.Any(item => item.Kind == 8 &&
                        (item.RuntimeId != cast.RuntimeId || item.Generation != cast.Generation || item.RootContextId != cast.RootContextId)))
                    throw new InvalidOperationException("Pipeline 与原施法或阶段上下文不匹配。");
            }
            foreach (var transaction in value.Transactions)
                if (!value.Runtimes.Any(cast => transaction.RuntimeId == cast.RuntimeId && transaction.Generation == cast.Generation &&
                    transaction.RootContextId == cast.RootContextId && transaction.ActorId == cast.CasterActorId &&
                    transaction.SkillId == cast.SkillId && transaction.SkillSlot == cast.SkillSlot) ||
                    transaction.State != (int)MobaSkillEconomyTransactionState.Committed || transaction.ResourceType != (int)ResourceType.Mana ||
                    transaction.ResourceAmountRaw < 0 || transaction.CooldownMs < 0 || transaction.ChargeCost != 0 ||
                    transaction.CooldownGroupId != 0 || transaction.SharedCooldownMs != 0 || transaction.GlobalCooldownMs != 0)
                    throw new InvalidOperationException("有限执行域经济事务不完整。");
            if (value.Transactions.Length != value.Runtimes.Length || value.Retains.Length != value.Buffs.Length)
                throw new InvalidOperationException("有限执行域缺少事务或 Buff retain。");
            foreach (var buff in value.Buffs)
            {
                var origin = buff.Origin;
                if (buff.SourceActorId != scope.ActorId || buff.TargetActorId != scope.ActorId || buff.RetainId <= 0 ||
                    buff.Source.Frame < 0 || buff.Source.Frame > tick ||
                    !value.Retains.Any(retain => retain.RetainId == buff.RetainId && retain.RuntimeId == origin.RuntimeId &&
                        retain.Generation == origin.RuntimeGeneration && retain.RootContextId == origin.RuntimeRootContextId &&
                        retain.ChildKind == (int)MobaSkillRuntimeChildKind.Buff && retain.ChildId == buff.SourceContextId &&
                        retain.ContextId == buff.SourceContextId && retain.ConfigId == buff.BuffId))
                    throw new InvalidOperationException("Buff 缺少原施法精确保留引用。");
            }
            foreach (var retain in value.Retains)
                if (retain.RetainId <= 0 || retain.RetainId >= baseline.NextRetainId ||
                    !value.Runtimes.Any(cast => cast.RuntimeId == retain.RuntimeId && cast.Generation == retain.Generation && cast.RootContextId == retain.RootContextId))
                    throw new InvalidOperationException("孤立或越界 retain。");
            ValidateExecutionReceipts(value, nodes, scope.ActorId);
            foreach (var node in baseline.Contexts.Where(node => !node.IsEnded))
                if (node.Kind == (int)MobaExecutionKind.SkillCast && !value.Runtimes.Any(cast => cast.RootContextId == node.ContextId) ||
                    node.Kind == (int)MobaExecutionKind.SkillPhase && !value.Runners.Any(runner => runner.PhaseContextId == node.ContextId) ||
                    node.Kind == (int)MobaExecutionKind.BuffApply && !value.Buffs.Any(buff => buff.SourceContextId == node.ContextId))
                    throw new InvalidOperationException("存活上下文缺少活动域所有者。");
            LocalStateSyncMotionRosterCut.ReadExecution(in stamp, in value);
        }

        private static void ValidateExecutionReceipts(MobaSkillRecoveryPayloadV3 value,
            Dictionary<long, MobaSkillRecoveryContext> nodes, int actorId, HashSet<long> closedRemote = null)
        {
            var baseline = value.Motion.Baseline;
            var runtimeIds = new HashSet<long>();
            foreach (var receipt in value.Receipts)
            {
                if (!runtimeIds.Add(receipt.RuntimeId)) throw new InvalidOperationException("经济凭证重复。");
                if (receipt.RuntimeId <= 0 || receipt.RuntimeId >= baseline.NextRuntimeId ||
                    receipt.Generation <= 0 || receipt.Generation >= baseline.NextGeneration ||
                    receipt.SkillId <= 0 || receipt.AmountRaw <= 0 || receipt.ResourceType != (int)ResourceType.Mana ||
                    !nodes.TryGetValue(receipt.RootContextId, out var root) || root.Kind != (int)MobaExecutionKind.SkillCast ||
                    root.SourceActorId != receipt.ActorId || root.ConfigId != receipt.SkillId ||
                    value.Runtimes.Any(cast => cast.RuntimeId == receipt.RuntimeId &&
                        (cast.Generation != receipt.Generation || cast.RootContextId != receipt.RootContextId)))
                    throw new InvalidOperationException("经济凭证与原施法身份不一致。");
                if (receipt.ActorId != actorId && (closedRemote == null || !closedRemote.Contains(root.ContextId) ||
                    !root.IsEnded || root.RootContextId != root.ContextId ||
                    value.Runtimes.Any(cast => cast.RuntimeId == receipt.RuntimeId) ||
                    value.Transactions.Any(transaction => transaction.RuntimeId == receipt.RuntimeId) ||
                    value.Retains.Any(retain => retain.RuntimeId == receipt.RuntimeId)))
                    throw new InvalidOperationException("远端退款凭证缺少已结束且独立的施法根。");
            }
        }

        private void PreflightExecution(IWorldResolver services)
        {
            var registry = services.Resolve<MobaActorRegistry>();
            for (var index = 0; index < _rows.Length; index++)
            {
                if (!registry.TryGet(_rows[index].ActorId, out var actor) || !actor.hasResourceContainer ||
                    !actor.hasSkillLoadout || !actor.hasCollisionId || !actor.hasCollider)
                    throw new InvalidOperationException("有限执行域候选缺少正式角色骨架。");
                var state = _economies[index];
                var resources = actor.resourceContainer.Value.Map;
                if (!resources.TryGetValue(ResourceType.Mana, out var mana) ||
                    !resources.TryGetValue(ResourceType.Hp, out var hp) || state.Mana < 0 ||
                    state.Mana > mana.LastMax.RawValue || state.Hp < 0 || state.Hp > hp.LastMax.RawValue ||
                    actor.skillLoadout.ActiveSkills.Length != state.Slots.Length)
                    throw new InvalidOperationException("有限执行域资源或槽位与候选装载不匹配。");
                for (var slotIndex = 0; slotIndex < state.Slots.Length; slotIndex++)
                {
                    var slot = actor.skillLoadout.ActiveSkills[slotIndex]; var saved = state.Slots[slotIndex];
                    if (slot.ResolveSlot(slotIndex) != saved.Slot || slot.SkillId != saved.SkillId || slot.Level != saved.Level ||
                        slot.ChargesConfigured || slot.CooldownGroupId != 0 || slot.IgnoreGlobalCooldown)
                        throw new InvalidOperationException("有限执行域技能装载不匹配。");
                }
            }
            var coordinator = services.Resolve<SkillCastCoordinator>();
            var prepared = coordinator.PrepareRunnerState(_activeRunner);
            var runner = _activeRunner.Entries.FirstOrDefault();
            _motion.ValidateExecutionPipeline(runner == null ? null : SkillPipelineContinuousRuntime.Identity(
                runner.ActorId, runner.SkillId, prepared.Definitions[0].CastConfig.ConfigId, runner.SourceContextId));
            if (_activeRunner.Entries.Length != 0)
            {
                var entry = ValidateReleasedMotion(coordinator, _activeRunner, _stamp.Scope.ActorId, true);
                LocalStateSyncExecutionValues.Runner(entry);
                var phases = entry.RunProgress.Phases;
                if (phases.Any(phase => phase.PhaseType == typeof(SkillTimelinePhase).FullName &&
                    phase.Integers.Length > 1 && phase.Integers[1] != 0))
                    throw new InvalidOperationException("有限 Pipeline 不覆盖活动 Timeline gate。");
            }
            _motion.ValidateExecution(services, in _casts, _contexts);
        }
    }
}
