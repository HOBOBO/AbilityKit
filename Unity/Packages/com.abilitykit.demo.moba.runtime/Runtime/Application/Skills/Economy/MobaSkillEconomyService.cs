using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services.Attributes;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Deterministic;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Core.Logging;

namespace AbilityKit.Demo.Moba.Services
{
    public enum MobaSkillEconomyTransactionState
    {
        Reserved = 0,
        Committed = 1,
    }

    public readonly struct MobaSkillEconomyAvailability
    {
        public MobaSkillEconomyAvailability(bool available, string reason, int charges, long readyTimeMs)
        {
            Available = available;
            Reason = reason;
            Charges = charges;
            ReadyTimeMs = readyTimeMs;
        }

        public bool Available { get; }
        public string Reason { get; }
        public int Charges { get; }
        public long ReadyTimeMs { get; }
    }

    internal readonly struct MobaSkillEconomyTransactionSnapshot
    {
        public MobaSkillEconomyTransactionSnapshot(
            in MobaSkillCastRuntimeHandle handle, int actorId, int skillId, int skillSlot,
            int resourceType, long resourceAmountRaw, int chargeCost, bool refundBeforeCommit,
            int cooldownMs, int cooldownGroupId, int sharedCooldownMs, int globalCooldownMs,
            MobaSkillEconomyTransactionState state, bool requireExplicitCommit = false,
            bool resourceConsumed = true, bool ignoreResourceCostCheck = false)
        {
            Handle = handle;
            ActorId = actorId;
            SkillId = skillId;
            SkillSlot = skillSlot;
            ResourceType = resourceType;
            ResourceAmountRaw = resourceAmountRaw;
            ChargeCost = chargeCost;
            RefundBeforeCommit = refundBeforeCommit;
            RequireExplicitCommit = requireExplicitCommit;
            ResourceConsumed = resourceConsumed;
            IgnoreResourceCostCheck = ignoreResourceCostCheck;
            CooldownMs = cooldownMs;
            CooldownGroupId = cooldownGroupId;
            SharedCooldownMs = sharedCooldownMs;
            GlobalCooldownMs = globalCooldownMs;
            State = state;
        }

        public MobaSkillCastRuntimeHandle Handle { get; }
        public int ActorId { get; }
        public int SkillId { get; }
        public int SkillSlot { get; }
        public int ResourceType { get; }
        public long ResourceAmountRaw { get; }
        public int ChargeCost { get; }
        public bool RefundBeforeCommit { get; }
        public bool RequireExplicitCommit { get; }
        public bool ResourceConsumed { get; }
        public bool IgnoreResourceCostCheck { get; }
        public int CooldownMs { get; }
        public int CooldownGroupId { get; }
        public int SharedCooldownMs { get; }
        public int GlobalCooldownMs { get; }
        public MobaSkillEconomyTransactionState State { get; }
    }

    internal readonly struct MobaSkillEconomyCooldownSnapshot
    {
        public MobaSkillEconomyCooldownSnapshot(int actorId, int groupId, long endTimeMs)
        {
            ActorId = actorId;
            GroupId = groupId;
            EndTimeMs = endTimeMs;
        }

        public int ActorId { get; }
        public int GroupId { get; }
        public long EndTimeMs { get; }
    }

    internal readonly struct MobaSkillEconomyServiceSnapshot
    {
        public MobaSkillEconomyServiceSnapshot(
            MobaSkillEconomyTransactionSnapshot[] transactions,
            MobaSkillEconomyCooldownSnapshot[] cooldowns,
            MobaSkillEconomyCooldownSnapshot[] globalCooldowns,
            MobaSkillEconomyKillRefundSnapshot[] killRefunds = null)
        {
            Transactions = transactions ?? Array.Empty<MobaSkillEconomyTransactionSnapshot>();
            Cooldowns = cooldowns ?? Array.Empty<MobaSkillEconomyCooldownSnapshot>();
            GlobalCooldowns = globalCooldowns ?? Array.Empty<MobaSkillEconomyCooldownSnapshot>();
            KillRefunds = killRefunds ?? Array.Empty<MobaSkillEconomyKillRefundSnapshot>();
        }

        public MobaSkillEconomyTransactionSnapshot[] Transactions { get; }
        public MobaSkillEconomyCooldownSnapshot[] Cooldowns { get; }
        public MobaSkillEconomyCooldownSnapshot[] GlobalCooldowns { get; }
        public MobaSkillEconomyKillRefundSnapshot[] KillRefunds { get; }
    }

    internal readonly struct MobaSkillEconomyKillRefundSnapshot
    {
        public MobaSkillEconomyKillRefundSnapshot(in MobaSkillCastRuntimeHandle handle, int actorId, int skillId, int resourceType, long amountRaw)
        { Handle = handle; ActorId = actorId; SkillId = skillId; ResourceType = resourceType; AmountRaw = amountRaw; }
        public MobaSkillCastRuntimeHandle Handle { get; }
        public int ActorId { get; }
        public int SkillId { get; }
        public int ResourceType { get; }
        public long AmountRaw { get; }
    }

    [WorldService(typeof(MobaSkillEconomyService))]
    public sealed class MobaSkillEconomyService : IService, IWorldInitializable, IMobaSkillRuntimeLifecycleHook
    {
        private readonly struct ActorGroupKey : IEquatable<ActorGroupKey>
        {
            public ActorGroupKey(int actorId, int groupId)
            {
                ActorId = actorId;
                GroupId = groupId;
            }

            public int ActorId { get; }
            public int GroupId { get; }
            public bool Equals(ActorGroupKey other) => ActorId == other.ActorId && GroupId == other.GroupId;
            public override bool Equals(object obj) => obj is ActorGroupKey other && Equals(other);
            public override int GetHashCode() => (ActorId * 397) ^ GroupId;
        }

        private sealed class Transaction
        {
            public MobaSkillCastRuntimeHandle Handle;
            public int ActorId;
            public int SkillId;
            public int SkillSlot;
            public int SkillLevel;
            public int CastSequence;
            public long DiagnosticCommandId;
            public ResourceType ResourceType;
            public Fixed64 ResourceAmount;
            public long ResourceBeforeRaw;
            public long ResourceAfterRaw;
            public int ChargeCost;
            public bool RefundBeforeCommit;
            public bool RequireExplicitCommit;
            public bool ResourceConsumed;
            public bool IgnoreResourceCostCheck;
            public int CooldownMs;
            public int CooldownGroupId;
            public int SharedCooldownMs;
            public int GlobalCooldownMs;
            public MobaSkillEconomyTransactionState State;
        }

        private sealed class KillRefund
        {
            public MobaSkillCastRuntimeHandle Handle;
            public int ActorId;
            public int SkillId;
            public ResourceType ResourceType;
            public Fixed64 Amount;
        }

        private readonly MobaSkillCastRuntimeService _runtimes;
        private readonly MobaActorLookupService _actors;
        private readonly IFrameTime _time;
        private readonly IMobaBattleDiagnosticEventSink _diagnosticEvents;
        private MobaSkillParamModifierService _parameters;
        private MobaConfigDatabase _trainingConfig;
        private Func<int> _trainingControlledActor;
        private int _trainingActorId;
        private bool _trainingNoCooldown;
        private bool _trainingInfiniteMana;
        private readonly Dictionary<long, Transaction> _transactions = new Dictionary<long, Transaction>();
        private readonly Dictionary<long, KillRefund> _killRefunds = new Dictionary<long, KillRefund>();
        private readonly Dictionary<ActorGroupKey, long> _cooldownGroups = new Dictionary<ActorGroupKey, long>();
        private readonly Dictionary<int, long> _globalCooldowns = new Dictionary<int, long>();

        public MobaSkillEconomyService(
            MobaSkillCastRuntimeService runtimes,
            MobaActorLookupService actors,
            IFrameTime time)
            : this(runtimes, actors, time, null)
        {
        }

        public MobaSkillEconomyService(
            MobaSkillCastRuntimeService runtimes,
            MobaActorLookupService actors,
            IFrameTime time,
            IMobaBattleDiagnosticEventSink diagnosticEvents)
        {
            _runtimes = runtimes ?? throw new ArgumentNullException(nameof(runtimes));
            _actors = actors ?? throw new ArgumentNullException(nameof(actors));
            _time = time ?? throw new ArgumentNullException(nameof(time));
            _diagnosticEvents = diagnosticEvents;
            _runtimes.LifecycleHooks.Register(this);
        }

        public int PendingTransactionCount => _transactions.Count;

        public void OnInit(IWorldResolver services)
        {
            services?.TryResolve(out _parameters);
            services?.TryResolve(out _trainingConfig);
        }

        /// <summary>
        /// 设置本地训练开关；仅在调用方仍控制指定角色时应用。
        /// </summary>
        public void SetLocalTraining(int actorId, Func<int> controlledActor, bool noCooldown, bool infiniteMana)
        {
            var clearCooldown = noCooldown && !IsTrainingNoCooldown(actorId);
            _trainingActorId = actorId;
            _trainingControlledActor = controlledActor;
            _trainingNoCooldown = noCooldown;
            _trainingInfiniteMana = infiniteMana;
            if (clearCooldown && IsTrainingNoCooldown(actorId)) ResetLocalTrainingCooldowns(actorId);
        }

        /// <summary>
        /// 只清除主动技能自身的冷却，不清理资源、事务、共享冷却或充能。
        /// </summary>
        public int ResetLocalTrainingCooldowns(int actorId) => ResetOwnSkillCooldowns(actorId);

        /// <summary>
        /// 清除主动技能自身冷却。写入前核对完整技能配置，不修改充能、共享冷却或经济事务。
        /// 角色存活及命令准入由调用端按领域场景校验。
        /// </summary>
        public int ResetOwnSkillCooldowns(int actorId)
        {
            if (!_actors.TryGetActorEntity(actorId, out var actor) || !actor.hasSkillLoadout ||
                actor.skillLoadout.ActiveSkills == null) return 0;

            foreach (var skill in actor.skillLoadout.ActiveSkills)
            {
                if (skill != null && (_trainingConfig == null ||
                    !_trainingConfig.TryGetSkill(skill.SkillId, out var definition) || definition == null)) return 0;
            }

            var count = 0;
            foreach (var skill in actor.skillLoadout.ActiveSkills)
            {
                if (skill == null || !IsTrainingCooldownSkill(skill.SkillId)) continue;
                skill.CooldownDurationMs = 0;
                skill.CooldownEndTimeMs = 0L;
                count++;
            }
            return count;
        }

        /// <summary>
        /// 查询本地训练的技能冷却开关。
        /// </summary>
        public bool IsTrainingNoCooldown(int actorId) => _trainingNoCooldown && IsTrainingActor(actorId);

        /// <summary>
        /// 查询本地训练的无限法力开关。
        /// </summary>
        public bool IsTrainingInfiniteMana(int actorId) => _trainingInfiniteMana && IsTrainingActor(actorId);

        internal bool SkipsTrainingCooldown(int actorId, int skillId) =>
            IsTrainingNoCooldown(actorId) && IsTrainingCooldownSkill(skillId);

        private bool IsTrainingActor(int actorId) => actorId > 0 && actorId == _trainingActorId &&
            _trainingControlledActor?.Invoke() == actorId;

        private bool IsTrainingCooldownSkill(int skillId) =>
            _trainingConfig != null && _trainingConfig.TryGetSkill(skillId, out var skill) && skill != null &&
            (skill.SkillType == SkillType.Active || skill.SkillType == SkillType.Ultimate ||
             skill.SkillType == SkillType.ParallelActive);

        /// <summary>
        /// Returns true when the cast already has an economy transaction. Generic
        /// commit plans use this to avoid consuming a resource a second time after
        /// the table-driven Economy phase has reserved it.
        /// </summary>
        public bool HasActiveTransaction(in MobaSkillCastRuntimeHandle handle)
        {
            return TryGetTransaction(in handle, out _);
        }

        /// <summary>
        /// Returns the amount reserved by this cast for release predicates. A
        /// reservation has already reduced the live resource, so callers that
        /// validate a release against the resolved cost must include it once.
        /// </summary>
        public bool TryGetReleaseResourceAdjustment(
            in MobaSkillCastRuntimeHandle handle,
            ResourceType resourceType,
            out Fixed64 amount,
            out bool ignoreCostCheck)
        {
            amount = Fixed64.Zero;
            ignoreCostCheck = false;
            if (!TryGetTransaction(in handle, out var transaction) ||
                transaction.ResourceType != resourceType) return false;
            if (!transaction.ResourceConsumed && !transaction.IgnoreResourceCostCheck) return false;
            amount = transaction.ResourceAmount;
            ignoreCostCheck = transaction.IgnoreResourceCostCheck;
            return amount > Fixed64.Zero || ignoreCostCheck;
        }

        public bool TryRefundKillCost(in MobaSkillCastRuntimeHandle handle, int killerActorId, int skillId, out Fixed64 amount)
        {
            amount = Fixed64.Zero;
            if (killerActorId <= 0) return false;

            KillRefund refund = null;
            long refundKey = 0L;
            if (handle.IsValid && _killRefunds.TryGetValue(handle.RuntimeId, out var direct)
                && direct != null && direct.Handle.Equals(handle))
            {
                refund = direct;
                refundKey = handle.RuntimeId;
            }
            else
            {
                // Derived projectile and death events can carry a retained lineage
                // handle whose runtime id differs from the cast receipt. Resolve
                // the one-shot receipt by the authoritative killer/skill pair so
                // generic unit.die refund handling remains lineage tolerant.
                foreach (var pair in _killRefunds)
                {
                    var candidate = pair.Value;
                    if (candidate != null && candidate.ActorId == killerActorId
                        && (skillId == 0 || candidate.SkillId == skillId))
                    {
                        refundKey = pair.Key;
                        refund = candidate;
                        break;
                    }
                }
            }

            if (refund == null || refund.ActorId != killerActorId ||
                (skillId != 0 && refund.SkillId != skillId)) return false;

            // Validate the destination before consuming the one-shot receipt. If an actor
            // resource is temporarily unavailable, the kill event may be replayed safely.
            if (refund.Amount <= Fixed64.Zero || !_actors.TryGetActorEntity(killerActorId, out var actor) || actor == null ||
                !MobaResourceMutation.TryGetState(actor, refund.ResourceType, out var state)) return false;

            _killRefunds.Remove(refundKey);
            amount = refund.Amount;
            MobaResourceMutation.Refund(actor, refund.ResourceType, state, amount);
            return true;
        }

        public bool TryReserve(
            SkillPipelineContext context,
            SkillEconomyPhaseDTO specification,
            out string failure)
        {
            failure = null;
            if (context == null || specification == null || !context.TryGetSkillRuntimeHandle(out var handle))
            {
                failure = "Skill economy reservation requires a live cast runtime.";
                return false;
            }

            if (_transactions.TryGetValue(handle.RuntimeId, out var existing))
            {
                if (existing.Handle.Equals(handle)) return true;
                failure = "Skill economy reservation rejected a stale runtime handle.";
                return false;
            }

            if (_runtimes.TryGetPreparedCommitCooldown(in handle, out _) &&
                (!specification.StartSkillCooldown || !specification.UseResolvedSkillCooldown))
            {
                failure = "Commit cooldown factor requires a resolved skill cooldown reservation.";
                return false;
            }

            if (!MobaSkillRuntimeAccess.TryGetActiveSkill(
                    _actors, context.CasterActorId, context.SkillSlot, context.SkillId, out var skill))
            {
                failure = "Active skill runtime is unavailable.";
                return false;
            }

            var nowMs = NowMs;
            ConfigureAndRefreshCharges(skill, specification.MaxCharges, specification.ChargeRecoveryMs, nowMs);
            var usesCharges = specification.MaxCharges > 1 || specification.ChargeRecoveryMs > 0;
            var chargeCost = usesCharges ? Math.Max(1, specification.ChargeCost) : 0;
            var cooldownGroupId = StableId(specification.CooldownGroup);
            var resourceType = specification.ResourceType > 0
                ? (ResourceType)specification.ResourceType
                : context.ResolvedConfiguration.ResourceType;
            var amount = specification.UseResolvedResourceCost
                ? context.ResolvedConfiguration.ResourceCost
                : specification.ResourceAmount;
            var resourceAmount = amount > 0f ? MobaResourceFixedConvert.ToFixed(amount) : Fixed64.Zero;
            var independentRecast = _runtimes.TryGetRecastArea(in handle, out var recastBinding) &&
                _runtimes.TryGet(recastBinding.Original, out var original) &&
                original.CasterActorId == context.CasterActorId && original.SkillSlot == context.SkillSlot &&
                original.BaseSkillId == skill.SkillId;
            var availability = GetAvailability(
                context.CasterActorId, skill, chargeCost, cooldownGroupId,
                specification.IgnoreGlobalCooldown, nowMs, independentRecast);
            if (!availability.Available)
            {
                failure = availability.Reason;
                TryCollectEconomy(context, specification,
                    BattleDiagnosticSkillExecutionStage.EconomyRejected,
                    resourceType, resourceAmount.RawValue, 0L, 0L, chargeCost,
                    BattleDiagnosticEventOutcome.Failed, failure);
                return false;
            }

            if (!independentRecast)
            {
                skill.CooldownGroupId = cooldownGroupId;
                skill.IgnoreGlobalCooldown = specification.IgnoreGlobalCooldown;
            }

            var freeMana = resourceType == ResourceType.Mana && IsTrainingInfiniteMana(context.CasterActorId);
            var resourceConsumed = !specification.IgnoreResourceConsumption && !freeMana;
            var ignoreResourceCostCheck = specification.IgnoreResourceCostCheck || freeMana;
            long resourceBeforeRaw;
            long resourceAfterRaw;
            if (resourceConsumed)
            {
                if (!TryConsumeResource(context.CasterActorId, resourceType, resourceAmount,
                        out failure, out resourceBeforeRaw, out resourceAfterRaw))
                {
                    TryCollectEconomy(context, specification,
                        BattleDiagnosticSkillExecutionStage.EconomyRejected,
                        resourceType, resourceAmount.RawValue, resourceBeforeRaw, resourceAfterRaw,
                        chargeCost, BattleDiagnosticEventOutcome.Failed, failure);
                    return false;
                }
            }
            else if (!TryReadResource(context.CasterActorId, resourceType, resourceAmount,
                         ignoreResourceCostCheck, out failure,
                         out resourceBeforeRaw, out resourceAfterRaw))
            {
                TryCollectEconomy(context, specification,
                    BattleDiagnosticSkillExecutionStage.EconomyRejected,
                    resourceType, resourceAmount.RawValue, resourceBeforeRaw, resourceAfterRaw,
                    chargeCost, BattleDiagnosticEventOutcome.Failed, failure);
                return false;
            }

            if (chargeCost > 0) ConsumeCharges(skill, chargeCost, nowMs);
            var cooldownMs = specification.StartSkillCooldown
                ? Math.Max(0, specification.UseResolvedSkillCooldown
                    ? context.ResolvedConfiguration.CooldownMs
                    : specification.SkillCooldownMs)
                : 0;
            _transactions.Add(handle.RuntimeId, new Transaction
            {
                Handle = handle,
                ActorId = context.CasterActorId,
                SkillId = context.SkillId,
                SkillSlot = context.SkillSlot,
                SkillLevel = context.SkillLevel,
                CastSequence = context.CastSequence,
                DiagnosticCommandId = context.DiagnosticCommandId,
                ResourceType = resourceType,
                ResourceAmount = resourceAmount,
                ResourceBeforeRaw = resourceBeforeRaw,
                ResourceAfterRaw = resourceAfterRaw,
                ChargeCost = chargeCost,
                RefundBeforeCommit = specification.RefundBeforeCommit,
                RequireExplicitCommit = specification.RequireExplicitCommit,
                ResourceConsumed = resourceConsumed,
                IgnoreResourceCostCheck = ignoreResourceCostCheck,
                CooldownMs = cooldownMs,
                CooldownGroupId = cooldownGroupId,
                SharedCooldownMs = Math.Max(0, specification.SharedCooldownMs),
                GlobalCooldownMs = Math.Max(0, specification.GlobalCooldownMs),
                State = MobaSkillEconomyTransactionState.Reserved,
            });
            // A projectile or delayed effect may kill its target before the cast
            // runtime reaches the normal Commit callback.  Retain the one-shot
            // kill refund receipt when the resource is reserved so unit.die can
            // consume it at any point during the cast lifetime.
            if (resourceConsumed && resourceAmount > Fixed64.Zero && resourceType != ResourceType.Hp)
            {
                _killRefunds[handle.RuntimeId] = new KillRefund
                {
                    Handle = handle,
                    ActorId = context.CasterActorId,
                    SkillId = context.SkillId,
                    ResourceType = resourceType,
                    Amount = resourceAmount,
                };
            }
            TryCollectEconomy(context, specification,
                BattleDiagnosticSkillExecutionStage.EconomyReserved,
                resourceType, resourceAmount.RawValue, resourceBeforeRaw, resourceAfterRaw,
                chargeCost, BattleDiagnosticEventOutcome.Succeeded, "reserved");
            return true;
        }

        public bool TryConsumeResource(
            SkillPipelineContext context,
            SkillEconomyPhaseDTO specification,
            out string failure)
        {
            failure = null;
            if (context == null || specification == null)
            {
                failure = "Skill economy resource consumption requires a cast context.";
                return false;
            }

            var resourceType = specification.ResourceType > 0
                ? (ResourceType)specification.ResourceType
                : context.ResolvedConfiguration.ResourceType;
            var amount = specification.UseResolvedResourceCost
                ? context.ResolvedConfiguration.ResourceCost
                : specification.ResourceAmount;
            if (specification.IgnoreResourceConsumption ||
                (resourceType == ResourceType.Mana && IsTrainingInfiniteMana(context.CasterActorId)))
            {
                TryCollectEconomy(context, specification,
                    BattleDiagnosticSkillExecutionStage.ResourceConsumed,
                    resourceType, amount > 0f ? MobaResourceFixedConvert.ToFixed(amount).RawValue : 0L,
                    0L, 0L, 0, BattleDiagnosticEventOutcome.Succeeded,
                    "resource consumption ignored");
                return true;
            }
            var succeeded = TryConsumeResource(
                context.CasterActorId,
                resourceType,
                amount > 0f ? MobaResourceFixedConvert.ToFixed(amount) : Fixed64.Zero,
                out failure,
                out var resourceBeforeRaw,
                out var resourceAfterRaw);
            var resourceAmountRaw = amount > 0f
                ? MobaResourceFixedConvert.ToFixed(amount).RawValue
                : 0L;
            TryCollectEconomy(context, specification,
                succeeded
                    ? BattleDiagnosticSkillExecutionStage.ResourceConsumed
                    : BattleDiagnosticSkillExecutionStage.EconomyRejected,
                resourceType, resourceAmountRaw, resourceBeforeRaw, resourceAfterRaw, 0,
                succeeded ? BattleDiagnosticEventOutcome.Succeeded : BattleDiagnosticEventOutcome.Failed,
                succeeded ? "resource consumed" : failure);
            return succeeded;
        }

        [MobaModifierConsumes(MobaSkillParamModifierKeys.Skill.Ids.CooldownCommitFactor,
            MobaParameterStage.CastCommit, MobaModifierSampleTiming.EventSample)]
        public bool Commit(in MobaSkillCastRuntimeHandle handle, string commitId = null)
        {
            if (!TryGetTransaction(in handle, out var transaction)) return false;
            if (transaction.State == MobaSkillEconomyTransactionState.Committed) return true;

            var commitCooldown = _runtimes.TryGetPreparedCommitCooldown(in handle, out var preparedCooldown);
            if (commitCooldown)
            {
                if (_parameters == null)
                    throw new InvalidOperationException("Commit cooldown factor requires skill parameter modifiers.");
                var record = MobaParameterRecord.FromSkillRuntime(MobaParameterStage.CastCommit, _runtimes, in handle);
                var factor = _parameters.Skill.ResolveCooldownCommitFactor(transaction.ActorId, in record);
                var total = preparedCooldown * (double)factor;
                if (double.IsNaN(total) || double.IsInfinity(total) || total < 0 || total > int.MaxValue)
                    throw new InvalidOperationException("Committed cooldown must be a finite nonnegative millisecond value.");
                transaction.CooldownMs = (int)Math.Round(total, MidpointRounding.AwayFromZero);
                _runtimes.FreezeEffectiveCooldown(in handle, transaction.CooldownMs);
            }

            var nowMs = NowMs;
            if ((transaction.CooldownMs > 0 || commitCooldown) && MobaSkillRuntimeAccess.TryGetActiveSkill(
                    _actors, transaction.ActorId, transaction.SkillSlot, transaction.SkillId, out var skill))
            {
                var skip = SkipsTrainingCooldown(transaction.ActorId, transaction.SkillId);
                skill.CooldownDurationMs = skip ? 0 : transaction.CooldownMs;
                skill.CooldownEndTimeMs = skip ? 0L : nowMs + transaction.CooldownMs;
            }

            if (transaction.CooldownGroupId != 0 && transaction.SharedCooldownMs > 0)
                _cooldownGroups[new ActorGroupKey(transaction.ActorId, transaction.CooldownGroupId)] = nowMs + transaction.SharedCooldownMs;
            if (transaction.GlobalCooldownMs > 0)
                _globalCooldowns[transaction.ActorId] = nowMs + transaction.GlobalCooldownMs;

            transaction.State = MobaSkillEconomyTransactionState.Committed;
            if (transaction.ResourceConsumed && transaction.ResourceAmount > Fixed64.Zero && transaction.ResourceType != ResourceType.Hp &&
                !_killRefunds.ContainsKey(handle.RuntimeId))
            {
                _killRefunds[handle.RuntimeId] = new KillRefund
                {
                    Handle = transaction.Handle,
                    ActorId = transaction.ActorId,
                    SkillId = transaction.SkillId,
                    ResourceType = transaction.ResourceType,
                    Amount = transaction.ResourceAmount,
                };
            }
            TryCollectEconomy(transaction,
                BattleDiagnosticSkillExecutionStage.EconomyCommitted,
                BattleDiagnosticEventOutcome.Succeeded,
                string.IsNullOrEmpty(commitId) ? "committed" : commitId);
            return true;
        }

        public MobaSkillEconomyAvailability GetAvailability(
            int actorId,
            ActiveSkillRuntime skill,
            int chargeCost,
            string cooldownGroup,
            bool ignoreGlobalCooldown)
        {
            var nowMs = NowMs;
            if (skill != null) RefreshCharges(skill, nowMs);
            return GetAvailability(actorId, skill, chargeCost, StableId(cooldownGroup), ignoreGlobalCooldown, nowMs);
        }

        public long GetCooldownGroupEndTimeMs(int actorId, string cooldownGroup)
        {
            var key = new ActorGroupKey(actorId, StableId(cooldownGroup));
            return key.ActorId > 0 && key.GroupId != 0 && _cooldownGroups.TryGetValue(key, out var end) ? end : 0L;
        }

        public long GetCooldownGroupEndTimeMs(int actorId, int cooldownGroupId)
        {
            var key = new ActorGroupKey(actorId, cooldownGroupId);
            return key.ActorId > 0 && key.GroupId != 0 && _cooldownGroups.TryGetValue(key, out var end) ? end : 0L;
        }

        public long GetGlobalCooldownEndTimeMs(int actorId)
        {
            return actorId > 0 && _globalCooldowns.TryGetValue(actorId, out var end) ? end : 0L;
        }

        public void RemoveActor(int actorId)
        {
            if (actorId <= 0) return;
            _globalCooldowns.Remove(actorId);
            var keys = new List<ActorGroupKey>();
            foreach (var pair in _cooldownGroups)
            {
                if (pair.Key.ActorId == actorId) keys.Add(pair.Key);
            }
            for (var i = 0; i < keys.Count; i++) _cooldownGroups.Remove(keys[i]);

            var runtimeIds = new List<long>();
            foreach (var pair in _transactions)
            {
                if (pair.Value.ActorId == actorId) runtimeIds.Add(pair.Key);
            }
            for (var i = 0; i < runtimeIds.Count; i++) _transactions.Remove(runtimeIds[i]);
            runtimeIds.Clear();
            foreach (var pair in _killRefunds)
                if (pair.Value.ActorId == actorId) runtimeIds.Add(pair.Key);
            for (var i = 0; i < runtimeIds.Count; i++) _killRefunds.Remove(runtimeIds[i]);
        }

        public void OnSkillRuntimeLifecycle(in MobaSkillRuntimeLifecycleEvent lifecycleEvent)
        {
            if (lifecycleEvent.Kind != MobaSkillRuntimeLifecycleEventKind.Finalizing || lifecycleEvent.Runtime == null) return;
            var handle = lifecycleEvent.RuntimeHandle;
            if (!TryGetTransaction(in handle, out var transaction)) return;

            if (lifecycleEvent.Reason == MobaSkillRuntimeEndReason.PipelineCompleted && !transaction.RequireExplicitCommit)
            {
                Commit(in handle);
            }
            else if (transaction.State == MobaSkillEconomyTransactionState.Reserved &&
                     (transaction.RefundBeforeCommit || transaction.RequireExplicitCommit))
            {
                Refund(transaction, out var refundBeforeRaw, out var refundAfterRaw);
                transaction.ResourceBeforeRaw = refundBeforeRaw;
                transaction.ResourceAfterRaw = refundAfterRaw;
                TryCollectEconomy(transaction,
                    BattleDiagnosticSkillExecutionStage.EconomyRefunded,
                    BattleDiagnosticEventOutcome.Succeeded,
                    lifecycleEvent.Reason.ToString());
            }

            if (transaction.State == MobaSkillEconomyTransactionState.Reserved)
                _killRefunds.Remove(handle.RuntimeId);

            _transactions.Remove(handle.RuntimeId);
        }

        public void Dispose()
        {
            _runtimes.LifecycleHooks.Unregister(this);
            _transactions.Clear();
            _killRefunds.Clear();
            _cooldownGroups.Clear();
            _globalCooldowns.Clear();
        }

        internal MobaSkillEconomyServiceSnapshot CaptureRollbackSnapshot()
        {
            var transactions = new List<MobaSkillEconomyTransactionSnapshot>(_transactions.Count);
            foreach (var pair in _transactions)
            {
                var value = pair.Value;
                transactions.Add(new MobaSkillEconomyTransactionSnapshot(
                    in value.Handle, value.ActorId, value.SkillId, value.SkillSlot,
                    (int)value.ResourceType, value.ResourceAmount.RawValue, value.ChargeCost,
                    value.RefundBeforeCommit, value.CooldownMs, value.CooldownGroupId,
                    value.SharedCooldownMs, value.GlobalCooldownMs, value.State, value.RequireExplicitCommit,
                    value.ResourceConsumed, value.IgnoreResourceCostCheck));
            }
            transactions.Sort((left, right) => left.Handle.RuntimeId.CompareTo(right.Handle.RuntimeId));

            var cooldowns = new List<MobaSkillEconomyCooldownSnapshot>(_cooldownGroups.Count);
            foreach (var pair in _cooldownGroups)
                cooldowns.Add(new MobaSkillEconomyCooldownSnapshot(pair.Key.ActorId, pair.Key.GroupId, pair.Value));
            cooldowns.Sort(CompareCooldowns);

            var globals = new List<MobaSkillEconomyCooldownSnapshot>(_globalCooldowns.Count);
            foreach (var pair in _globalCooldowns)
                globals.Add(new MobaSkillEconomyCooldownSnapshot(pair.Key, 0, pair.Value));
            globals.Sort(CompareCooldowns);
            var killRefunds = new List<MobaSkillEconomyKillRefundSnapshot>(_killRefunds.Count);
            foreach (var pair in _killRefunds)
            {
                var value = pair.Value;
                killRefunds.Add(new MobaSkillEconomyKillRefundSnapshot(in value.Handle, value.ActorId,
                    value.SkillId, (int)value.ResourceType, value.Amount.RawValue));
            }
            killRefunds.Sort((left, right) => left.Handle.RuntimeId.CompareTo(right.Handle.RuntimeId));
            return new MobaSkillEconomyServiceSnapshot(transactions.ToArray(), cooldowns.ToArray(), globals.ToArray(), killRefunds.ToArray());
        }

        internal void RestoreRollbackSnapshot(in MobaSkillEconomyServiceSnapshot snapshot)
        {
            _transactions.Clear();
            _killRefunds.Clear();
            _cooldownGroups.Clear();
            _globalCooldowns.Clear();
            var transactions = snapshot.Transactions ?? Array.Empty<MobaSkillEconomyTransactionSnapshot>();
            var cooldowns = snapshot.Cooldowns ?? Array.Empty<MobaSkillEconomyCooldownSnapshot>();
            var globalCooldowns = snapshot.GlobalCooldowns ?? Array.Empty<MobaSkillEconomyCooldownSnapshot>();
            var killRefunds = snapshot.KillRefunds ?? Array.Empty<MobaSkillEconomyKillRefundSnapshot>();
            for (var i = 0; i < transactions.Length; i++)
            {
                var value = transactions[i];
                if (!value.Handle.IsValid) continue;
                _transactions[value.Handle.RuntimeId] = new Transaction
                {
                    Handle = value.Handle,
                    ActorId = value.ActorId,
                    SkillId = value.SkillId,
                    SkillSlot = value.SkillSlot,
                    ResourceType = (ResourceType)value.ResourceType,
                    ResourceAmount = Fixed64.FromRaw(value.ResourceAmountRaw),
                    ChargeCost = value.ChargeCost,
                    RefundBeforeCommit = value.RefundBeforeCommit,
                    RequireExplicitCommit = value.RequireExplicitCommit,
                    ResourceConsumed = value.ResourceConsumed,
                    IgnoreResourceCostCheck = value.IgnoreResourceCostCheck,
                    CooldownMs = value.CooldownMs,
                    CooldownGroupId = value.CooldownGroupId,
                    SharedCooldownMs = value.SharedCooldownMs,
                    GlobalCooldownMs = value.GlobalCooldownMs,
                    State = value.State,
                };
            }
            for (var i = 0; i < cooldowns.Length; i++)
            {
                var value = cooldowns[i];
                _cooldownGroups[new ActorGroupKey(value.ActorId, value.GroupId)] = value.EndTimeMs;
            }
            for (var i = 0; i < globalCooldowns.Length; i++)
                _globalCooldowns[globalCooldowns[i].ActorId] = globalCooldowns[i].EndTimeMs;
            for (var i = 0; i < killRefunds.Length; i++)
            {
                var value = killRefunds[i];
                if (!value.Handle.IsValid || value.ActorId <= 0 || value.AmountRaw <= 0) continue;
                _killRefunds[value.Handle.RuntimeId] = new KillRefund
                {
                    Handle = value.Handle, ActorId = value.ActorId, SkillId = value.SkillId,
                    ResourceType = (ResourceType)value.ResourceType, Amount = Fixed64.FromRaw(value.AmountRaw),
                };
            }
        }

        private long NowMs => MobaSkillRuntimeAccess.GetCurrentTimeMs(_time);

        private MobaSkillEconomyAvailability GetAvailability(
            int actorId, ActiveSkillRuntime skill, int chargeCost, int cooldownGroupId,
            bool ignoreGlobalCooldown, long nowMs, bool independentRecast = false)
        {
            if (skill == null) return new MobaSkillEconomyAvailability(false, "Active skill runtime is unavailable.", 0, 0L);
            RefreshCharges(skill, nowMs);
            if (!independentRecast && skill.CooldownEndTimeMs > nowMs)
                return new MobaSkillEconomyAvailability(false, "Skill is cooling down.", skill.CurrentCharges, skill.CooldownEndTimeMs);
            if (chargeCost > 0 && skill.CurrentCharges < chargeCost)
                return new MobaSkillEconomyAvailability(false, "Skill has no available charges.", skill.CurrentCharges, skill.NextChargeRecoveryTimeMs);
            if (cooldownGroupId != 0 && _cooldownGroups.TryGetValue(new ActorGroupKey(actorId, cooldownGroupId), out var groupEnd) && groupEnd > nowMs)
                return new MobaSkillEconomyAvailability(false, "Shared cooldown group is active.", skill.CurrentCharges, groupEnd);
            if (!ignoreGlobalCooldown && _globalCooldowns.TryGetValue(actorId, out var globalEnd) && globalEnd > nowMs)
                return new MobaSkillEconomyAvailability(false, "Global cooldown is active.", skill.CurrentCharges, globalEnd);
            return new MobaSkillEconomyAvailability(true, null, skill.CurrentCharges, nowMs);
        }

        private bool TryConsumeResource(
            int actorId,
            ResourceType resourceType,
            Fixed64 amount,
            out string failure,
            out long beforeRaw,
            out long afterRaw)
        {
            failure = null;
            beforeRaw = 0L;
            afterRaw = 0L;
            if (amount <= Fixed64.Zero) return true;
            if (resourceType == ResourceType.Hp)
            {
                failure = "Health costs require a health commit rather than a resource debit.";
                return false;
            }
            if (!_actors.TryGetActorEntity(actorId, out var actor) ||
                !MobaResourceMutation.TryGetState(actor, resourceType, out var resource))
            {
                failure = "Required skill resource is unavailable.";
                return false;
            }
            beforeRaw = resource.Current.RawValue;
            afterRaw = beforeRaw;
            if (resource.Current < amount)
            {
                failure = "Insufficient skill resource.";
                return false;
            }
            MobaResourceMutation.TryConsume(actor, resourceType, amount, out _, out _);
            afterRaw = resource.Current.RawValue;
            return true;
        }

        private bool TryReadResource(
            int actorId,
            ResourceType resourceType,
            Fixed64 amount,
            bool ignoreCostCheck,
            out string failure,
            out long beforeRaw,
            out long afterRaw)
        {
            failure = null;
            beforeRaw = 0L;
            afterRaw = 0L;
            if (amount <= Fixed64.Zero) return true;
            if (resourceType == ResourceType.Hp)
            {
                failure = "Health costs require a health commit rather than a resource debit.";
                return false;
            }
            if (!_actors.TryGetActorEntity(actorId, out var actor) ||
                !MobaResourceMutation.TryGetState(actor, resourceType, out var resource))
            {
                failure = "Required skill resource is unavailable.";
                return false;
            }
            beforeRaw = resource.Current.RawValue;
            afterRaw = beforeRaw;
            if (!ignoreCostCheck && resource.Current < amount)
            {
                failure = "Insufficient skill resource.";
                return false;
            }
            return true;
        }

        private void Refund(Transaction transaction, out long beforeRaw, out long afterRaw)
        {
            beforeRaw = 0L;
            afterRaw = 0L;
            if (transaction.ResourceConsumed && transaction.ResourceAmount > Fixed64.Zero &&
                _actors.TryGetActorEntity(transaction.ActorId, out var actor) && actor != null &&
                actor.hasResourceContainer && actor.resourceContainer.Value?.Map != null &&
                actor.resourceContainer.Value.Map.TryGetValue(transaction.ResourceType, out var resource) && resource != null)
            {
                beforeRaw = resource.Current.RawValue;
                MobaResourceMutation.Refund(actor, transaction.ResourceType, resource, transaction.ResourceAmount);
                afterRaw = resource.Current.RawValue;
            }

            if (transaction.ChargeCost > 0 && MobaSkillRuntimeAccess.TryGetActiveSkill(
                    _actors, transaction.ActorId, transaction.SkillSlot, transaction.SkillId, out var skill))
            {
                skill.CurrentCharges = Math.Min(Math.Max(1, skill.MaxCharges), skill.CurrentCharges + transaction.ChargeCost);
                if (skill.CurrentCharges >= skill.MaxCharges) skill.NextChargeRecoveryTimeMs = 0L;
            }
        }

        private void TryCollectEconomy(
            SkillPipelineContext context,
            SkillEconomyPhaseDTO specification,
            BattleDiagnosticSkillExecutionStage stage,
            ResourceType resourceType,
            long resourceAmountRaw,
            long resourceBeforeRaw,
            long resourceAfterRaw,
            int chargeCost,
            BattleDiagnosticEventOutcome outcome,
            string detail)
        {
            try
            {
                if (context == null || specification == null) return;
                var data = new BattleDiagnosticSkillExecutionPayload(
                    context.DiagnosticCommandId, stage, context.SkillSlot, context.SkillLevel,
                    context.CastSequence, resourceType: (int)resourceType,
                    resourceAmountRaw: resourceAmountRaw,
                    resourceBeforeRaw: resourceBeforeRaw,
                    resourceAfterRaw: resourceAfterRaw,
                    chargeCost: chargeCost,
                    cooldownMs: specification.StartSkillCooldown
                        ? Math.Max(0, specification.UseResolvedSkillCooldown
                            ? context.ResolvedConfiguration.CooldownMs
                            : specification.SkillCooldownMs)
                        : 0,
                    sharedCooldownMs: Math.Max(0, specification.SharedCooldownMs),
                    globalCooldownMs: Math.Max(0, specification.GlobalCooldownMs),
                    detail: detail);
                var runtimeHandle = context.RuntimeHandle;
                TryCollectEconomy(context.CasterActorId, context.TargetActorId, context.SkillId,
                    in runtimeHandle, in data, outcome);
            }
            catch
            {
                // Diagnostics must never change economy transaction semantics.
            }
        }

        private void TryCollectEconomy(
            Transaction transaction,
            BattleDiagnosticSkillExecutionStage stage,
            BattleDiagnosticEventOutcome outcome,
            string detail)
        {
            try
            {
                if (transaction == null) return;
                var data = new BattleDiagnosticSkillExecutionPayload(
                    transaction.DiagnosticCommandId, stage, transaction.SkillSlot,
                    transaction.SkillLevel, transaction.CastSequence,
                    resourceType: (int)transaction.ResourceType,
                    resourceAmountRaw: transaction.ResourceAmount.RawValue,
                    resourceBeforeRaw: transaction.ResourceBeforeRaw,
                    resourceAfterRaw: transaction.ResourceAfterRaw,
                    chargeCost: transaction.ChargeCost,
                    cooldownMs: transaction.CooldownMs,
                    sharedCooldownMs: transaction.SharedCooldownMs,
                    globalCooldownMs: transaction.GlobalCooldownMs,
                    detail: detail);
                TryCollectEconomy(transaction.ActorId, 0, transaction.SkillId,
                    in transaction.Handle, in data, outcome);
            }
            catch
            {
                // Diagnostics must never change economy transaction semantics.
            }
        }

        private void TryCollectEconomy(
            int actorId,
            int targetActorId,
            int skillId,
            in MobaSkillCastRuntimeHandle runtimeHandle,
            in BattleDiagnosticSkillExecutionPayload data,
            BattleDiagnosticEventOutcome outcome)
        {
            try
            {
                var sink = _diagnosticEvents;
                if (sink == null || !sink.IsEnabled(BattleDiagnosticEventChannel.Skill)) return;
                var payload = BattleDiagnosticEventPayload.FromSkillExecution(in data);
                var runtime = runtimeHandle.IsValid
                    ? new BattleDiagnosticRuntimeHandle(runtimeHandle.RuntimeId, runtimeHandle.Generation)
                    : default;
                var draft = new MobaBattleDiagnosticEventDraft(
                    BattleDiagnosticEventKind.SkillEconomy,
                    BattleDiagnosticEventChannel.Skill,
                    outcome,
                    sourceActorId: actorId,
                    targetActorId: targetActorId,
                    configId: skillId,
                    rootContextId: runtimeHandle.RootContextId,
                    contextId: runtimeHandle.RootContextId,
                    skillRuntime: runtime,
                    payloadVersion: BattleDiagnosticSkillExecutionPayload.CurrentSchemaVersion,
                    summary: $"{data.Stage} resource={data.ResourceBeforeRaw}->{data.ResourceAfterRaw} " +
                             $"cooldown={data.CooldownMs}/{data.SharedCooldownMs}/{data.GlobalCooldownMs}",
                    payload: payload);
                sink.TryCollect(in draft);
            }
            catch
            {
                // Diagnostics must never change economy transaction semantics.
            }
        }

        private bool TryGetTransaction(in MobaSkillCastRuntimeHandle handle, out Transaction transaction)
        {
            transaction = null;
            return handle.IsValid && _transactions.TryGetValue(handle.RuntimeId, out transaction) &&
                   transaction != null && transaction.Handle.Equals(handle);
        }

        private static void ConfigureAndRefreshCharges(ActiveSkillRuntime skill, int maxCharges, int recoveryMs, long nowMs)
        {
            var configuredMax = Math.Max(1, maxCharges);
            if (!skill.ChargesConfigured || skill.MaxCharges <= 0)
            {
                skill.MaxCharges = configuredMax;
                skill.CurrentCharges = configuredMax;
                skill.ChargesConfigured = true;
            }
            else if (skill.MaxCharges != configuredMax)
            {
                skill.MaxCharges = configuredMax;
                skill.CurrentCharges = Math.Min(skill.CurrentCharges, configuredMax);
            }
            skill.ChargeRecoveryMs = Math.Max(0, recoveryMs);
            RefreshCharges(skill, nowMs);
        }

        private static void ConsumeCharges(ActiveSkillRuntime skill, int chargeCost, long nowMs)
        {
            skill.CurrentCharges = Math.Max(0, skill.CurrentCharges - chargeCost);
            if (skill.CurrentCharges < skill.MaxCharges && skill.ChargeRecoveryMs > 0 && skill.NextChargeRecoveryTimeMs <= 0L)
                skill.NextChargeRecoveryTimeMs = nowMs + skill.ChargeRecoveryMs;
        }

        public static void RefreshCharges(ActiveSkillRuntime skill, long nowMs)
        {
            if (skill == null || skill.MaxCharges <= 0) return;
            ReadCharges(skill, nowMs, out var charges, out var nextRecovery);
            skill.CurrentCharges = charges;
            skill.NextChargeRecoveryTimeMs = nextRecovery;
        }

        /// <summary>
        /// 只读计算当前充能投影，与正常刷新共用同一规则；捕获不推进权威计时器。
        /// </summary>
        public static void ReadCharges(ActiveSkillRuntime skill, long nowMs, out int charges, out long nextRecovery)
        {
            charges = skill == null ? 0 : skill.CurrentCharges;
            nextRecovery = skill == null ? 0L : skill.NextChargeRecoveryTimeMs;
            if (skill == null || skill.MaxCharges <= 0) return;
            charges = Math.Min(skill.MaxCharges, Math.Max(0, charges));
            if (charges >= skill.MaxCharges)
            {
                nextRecovery = 0L;
                return;
            }
            if (skill.ChargeRecoveryMs <= 0) return;
            if (nextRecovery <= 0L) nextRecovery = nowMs + skill.ChargeRecoveryMs;
            if (nowMs < nextRecovery) return;

            var recovered = 1L + (nowMs - nextRecovery) / skill.ChargeRecoveryMs;
            charges = (int)Math.Min(skill.MaxCharges, (long)charges + recovered);
            nextRecovery = charges >= skill.MaxCharges
                ? 0L
                : nextRecovery + recovered * skill.ChargeRecoveryMs;
        }

        private static int StableId(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? 0 : StableStringId.Get("skill.cooldown.group:" + value.Trim());
        }

        private static int CompareCooldowns(MobaSkillEconomyCooldownSnapshot left, MobaSkillEconomyCooldownSnapshot right)
        {
            var actor = left.ActorId.CompareTo(right.ActorId);
            return actor != 0 ? actor : left.GroupId.CompareTo(right.GroupId);
        }
    }
}
