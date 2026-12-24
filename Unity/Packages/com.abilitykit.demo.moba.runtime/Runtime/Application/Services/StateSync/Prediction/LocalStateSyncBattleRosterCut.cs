using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Mathematics;
using AbilityKit.Combat.Collision;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Area;
using AbilityKit.Demo.Moba.Services.Passive;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Runtime.Application.Services.Triggering;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Util.Converter;
using AbilityKit.Deterministic;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Pipeline;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 本地同名单战斗基线：角色快照、法力与技能经济、施法上下文和运动属于同一提交。
    /// 配方必须排除未覆盖的战斗依赖和未来调度；不能把它当成任意战斗局面的完整快照。
    /// </summary>
    internal sealed partial class LocalStateSyncBattleRosterCut : ILocalStateSyncBattleRecoveryUnit
    {
        private readonly LocalStateSyncCastStamp _stamp;
        private readonly GatewayStateSyncActorSnapshot[] _rows;
        private readonly (int Version, long Hp, long Mana, LocalStateSyncCastSlot[] Slots, bool[] Initialized)[] _economies;
        private readonly LocalStateSyncMotionRosterCut _motion;
        private readonly MobaPassiveSkillLifecycleService.LocalPassiveBinding[][] _passives;
        private readonly IReadOnlyList<MobaExecutionContextNode> _contexts;
        private readonly long _nextContext;
        private readonly MobaSkillCastRuntimeServiceSnapshot _casts;
        private readonly MobaSkillEconomyServiceSnapshot _economy;
        private readonly int _nextActor;
        private readonly SkillRunnerRollbackSnapshot _activeRunner;
        private readonly MobaAreaRuntimeRollbackCheckpoint _areaMetadata;
        private readonly ProjectileService.LocalAreaCut _areaPhysics;
        private readonly int[] _colliderActorOrder;
        private readonly MobaPlayerLoadout[] _assembly;
        private LocalStateSyncCommittedBaseline _movementBaseline;
        private string _movementFingerprint;
        private readonly long _configRevision;
        private LocalStateSyncMotionCollisionCut _motionCollision;
        private LocalStateSyncCharacterHfsmCut _characterHfsm;
        internal LocalStateSyncProjectileCut Flight { get; }
        internal int RoleCount => _rows.Length;
        internal int ActiveMotionCount => _motion.ActiveMotionCount;
        internal int ActiveRunnerCount => _finiteExecution ? _activeRunner.Entries.Length : 0;
        internal bool ObservesExecution => _finiteExecution;
        internal int ActiveBuffCount => _finiteExecution ? _motion.TimedValues.Entries.Length : 0;

        private LocalStateSyncBattleRosterCut(IWorldResolver services, in LocalStateSyncCastStamp stamp,
            IReadOnlyList<GatewayStateSyncActorSnapshot> rows, bool includeReleasedMotion,
            IReadOnlyDictionary<int, MobaPlayerLoadout> assembly = null, LocalStateSyncProjectileCut flight = null,
            bool finiteSkill = false)
        {
            _stamp = stamp;
            _finiteExecution = finiteSkill;
            Flight = flight;
            _rows = rows.OrderBy(row => row.ActorId).ToArray();
            var registry = services.Resolve<MobaActorRegistry>();
            if (!registry.CopyActorIdsInOrder().Where(id => id != Flight?.ActorId).SequenceEqual(_rows.Select(row => row.ActorId)))
                throw new InvalidOperationException("权威快照没有提供同次提交的完整角色名单。");

            var passives = services.Resolve<MobaPassiveSkillLifecycleService>();
            _passives = new MobaPassiveSkillLifecycleService.LocalPassiveBinding[_rows.Length][];
            var passiveOwners = new Dictionary<long, MobaPassiveSkillLifecycleService.LocalPassiveBinding>();
            for (var index = 0; index < _rows.Length; index++)
            {
                if (!registry.TryGet(_rows[index].ActorId, out var actor) || !actor.hasSkillLoadout)
                    throw new InvalidOperationException("名单截面缺少技能装配。");
                _passives[index] = passives.CaptureLocalBindings(actor, stamp.Tick);
                if (Flight?.Hit != null && _passives[index].Any(binding => binding.TriggerIds.Length != 0))
                    throw new InvalidOperationException("首次命中截面不覆盖活动被动。");
                foreach (var binding in _passives[index])
                    if (!passiveOwners.TryAdd(binding.Owner, binding))
                        throw new InvalidOperationException($"名单被动 owner {binding.Owner} 重复。");
            }
            ValidatePassiveSubscriptions(services);
            var coordinator = services.Resolve<SkillCastCoordinator>();
            var runner = coordinator.CaptureRunnerState(typed: true);
            _economy = services.Resolve<MobaSkillEconomyService>().CaptureRollbackSnapshot();
            var links = services.Resolve<MobaProjectileLinkService>().CaptureRollbackState();
            if ((!includeReleasedMotion && runner.Entries.Length != 0) || _economy.Cooldowns.Length != 0 ||
                _economy.GlobalCooldowns.Length != 0 || (Flight == null && links.Projectiles.Length != 0) || links.Launchers.Length != 0)
                throw new InvalidOperationException($"名单截面 Tick {stamp.Tick} 不覆盖当前运行状态：" +
                    $"施法管线={runner.Entries.Length}，经济事务={_economy.Transactions.Length}，" +
                    $"组冷却={_economy.Cooldowns.Length}，全局冷却={_economy.GlobalCooldowns.Length}，" +
                    $"击杀返还凭证={_economy.KillRefunds.Length}，弹体={links.Projectiles.Length}，发射器={links.Launchers.Length}。");
            var contexts = services.Resolve<MobaExecutionContextRegistry>();
            _contexts = contexts.CaptureLifecycleSnapshot();
            if (_contexts.Any(node => !node.IsEnded && node.Kind == MobaExecutionKind.PassiveActivation &&
                    !passiveOwners.ContainsKey(node.ContextId)))
                throw new InvalidOperationException("名单截面含有未绑定的存活被动根。");
            _nextContext = contexts.NextContextId;
            _casts = services.Resolve<MobaSkillCastRuntimeService>().CaptureRollbackSnapshot();
            var activeCast = includeReleasedMotion && runner.Entries.Length != 0
                ? ValidateReleasedMotion(coordinator, runner, stamp.Scope.ActorId, finiteSkill) : null;
            _activeRunner = activeCast == null && !finiteSkill ? null : runner;
            _motion = LocalStateSyncMotionRosterCut.Capture(services, in stamp, includeIntervals: true,
                includeTimedBuffs: true, passiveBindings: passiveOwners, activeCast: activeCast, flightActorId: Flight?.ActorId,
                allowPipelineWithoutMotion: finiteSkill);
            _nextActor = services.Resolve<ActorIdAllocator>().NextId;
            foreach (var transaction in _economy.Transactions)
            {
                if (activeCast != null) continue;
                if (transaction.State != MobaSkillEconomyTransactionState.Committed || transaction.ResourceAmountRaw < 0 ||
                    transaction.ResourceType != (int)ResourceType.Mana || transaction.CooldownGroupId != 0 ||
                    transaction.SharedCooldownMs != 0 || transaction.GlobalCooldownMs != 0 ||
                    !registry.Contains(transaction.ActorId) ||
                    !_casts.Runtimes.Any(cast => cast.RuntimeId == transaction.Handle.RuntimeId &&
                        cast.Generation == transaction.Handle.Generation && cast.RootContextId == transaction.Handle.RootContextId &&
                        cast.PipelineEnded && !cast.IsEnding && !cast.IsEnded && cast.CasterActorId == transaction.ActorId &&
                        cast.SkillId == transaction.SkillId && cast.SkillSlot == transaction.SkillSlot) ||
                    !_casts.Retains.Any(retain => retain.Runtime.Equals(transaction.Handle) &&
                        retain.Runtime.RootContextId == transaction.Handle.RootContextId && retain.Child.Kind == MobaSkillRuntimeChildKind.Buff))
                    throw new InvalidOperationException("名单截面只恢复已收招、仍由计时 Buff 保留的已提交经济事务。");
            }
            if (_casts.Retains.Any(retain => retain.Child.Kind != MobaSkillRuntimeChildKind.Area &&
                    retain.Child.Kind != MobaSkillRuntimeChildKind.Buff &&
                    (Flight?.ActorId == null || retain.Child.Kind != MobaSkillRuntimeChildKind.Projectile)))
                throw new InvalidOperationException("名单截面不覆盖外部施法保留引用。");
            _areaMetadata = services.Resolve<MobaAreaRuntimeService>().CaptureCandidateState(in _casts);
            var actorByCollider = GetColliders(registry).Where(pair => pair.Key != Flight?.ActorId)
                .ToDictionary(pair => pair.Value, pair => pair.Key);
            _colliderActorOrder = actorByCollider.OrderBy(pair => pair.Key).Select(pair => pair.Value).ToArray();
            if (Flight != null && _areaMetadata.Areas.Length != 0)
                throw new InvalidOperationException("固定名单弹体组合不覆盖区域。");
            if (Flight == null) _areaPhysics = ((ProjectileService)services.Resolve<IProjectileService>()).CaptureLocalAreaCut(new FrameIndex(stamp.Tick),
                _areaMetadata.Areas.ToDictionary(area => area.AreaId, area => (area.OwnerActorId, area.CollisionLayerMask,
                    area.RootContextId, area.ClaimTargetsWithinGroup ? (int?)area.GroupKey : null)), actorByCollider, registry.Contains);

            _economies = new (int, long, long, LocalStateSyncCastSlot[], bool[])[_rows.Length];
            for (var index = 0; index < _rows.Length; index++)
            {
                var row = _rows[index];
                if (row.Kind != 1 || !registry.TryGet(row.ActorId, out var actor) || !actor.hasTeam ||
                    (int)actor.team.Value != row.TeamId || !actor.transform.Value.Position.Equals(new Vec3(row.X, row.Y, row.Z)) ||
                    !actor.hasSkillLoadout || !actor.hasResourceContainer)
                    throw new InvalidOperationException($"快照角色 {row.ActorId} 不匹配已提交的战斗状态。");
                var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
                if (row.Hp != hp.Current.ToSingle() || row.HpMax != hp.LastMax.ToSingle())
                    throw new InvalidOperationException($"快照血量与角色 {row.ActorId} 的已提交状态不符。");
                var slots = actor.skillLoadout.ActiveSkills;
                var states = new LocalStateSyncCastSlot[slots.Length];
                var initialized = new bool[slots.Length];
                for (var slotIndex = 0; slotIndex < slots.Length; slotIndex++)
                {
                    var slot = slots[slotIndex];
                    if (slot.IgnoreGlobalCooldown || slot.CooldownGroupId != 0 || (slot.ChargesConfigured &&
                        (slot.MaxCharges != 1 || slot.CurrentCharges != 1 || slot.ChargeRecoveryMs != 0 || slot.NextChargeRecoveryTimeMs != 0)))
                        throw new InvalidOperationException("名单截面不覆盖充能或共用冷却。");
                    states[slotIndex] = new LocalStateSyncCastSlot(slot.ResolveSlot(slotIndex), slot.SkillId, slot.Level,
                        slot.CooldownEndTimeMs, slot.CooldownDurationMs);
                    initialized[slotIndex] = slot.ChargesConfigured;
                }
                _economies[index] = (registry.GetEntityVersion(row.ActorId), hp.Current.RawValue,
                    actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue, states, initialized);
            }
            _characterHfsm = LocalStateSyncCharacterHfsmCut.Capture(services, stamp.Tick, _rows.Select(row => row.ActorId));
            _characterHfsm.Validate(services, _rows.Select(row => row.ActorId).ToArray(),
                _economies.Select(value => value.Version).ToArray(), _contexts, _activeRunner);
            ValidateSettledReceipts(registry);
            _motionCollision?.Validate(services);

            if (assembly != null)
            {
                if (assembly.Count != _rows.Length || _nextActor <= _rows[^1].ActorId || _areaMetadata.Areas.Length != 0 ||
                    _activeRunner != null || _colliderActorOrder.Length != _rows.Length || _motion.HasCrossMemberDependencies ||
                    _contexts.Any(node => !node.IsEnded && (node.SourceActorId > 0 && !registry.Contains(node.SourceActorId) ||
                        node.TargetActorId > 0 && node.TargetActorId != node.SourceActorId)))
                    throw new InvalidOperationException("跨名单截面不覆盖活动区域、在途施法和跨成员持续依赖。");
                _configRevision = services.Resolve<MobaConfigDatabase>().Version;
                _assembly = new MobaPlayerLoadout[_rows.Length];
                var owners = new HashSet<string>();
                var networkOwners = new HashSet<int>();
                for (var index = 0; index < _rows.Length; index++)
                {
                    var row = _rows[index];
                    if (!assembly.TryGetValue(row.ActorId, out var loadout) || !registry.TryGet(row.ActorId, out var member) ||
                        _economies[index].Version != 1 || !member.hasOwnerPlayerId ||
                        !member.ownerPlayerId.Value.Equals(loadout.PlayerId) || !member.hasChampionLevel ||
                        member.championLevel.Value != loadout.Level || member.skillLoadout.HeroId != loadout.HeroId ||
                        row.Code != loadout.HeroId || row.TeamId != loadout.TeamId || row.OwnerNetId <= 0 ||
                        string.IsNullOrEmpty(loadout.PlayerId.Value) || !owners.Add(loadout.PlayerId.Value) ||
                        !networkOwners.Add(row.OwnerNetId) || loadout.MainType != (int)EntityMainType.Unit ||
                        loadout.UnitSubType != (int)UnitSubType.Hero || member.hasActorBrain || member.hasOwnerLink ||
                        member.hasSummonMeta || member.hasLifetime || member.hasActorDespawnRequest ||
                        (loadout.BrainId > 0 && loadout.EnableBrainOnSpawn))
                        throw new InvalidOperationException($"角色 {row.ActorId} 不符合首次生命周期、归属或正式装载约束。");
                    _assembly[index] = new MobaPlayerLoadout(loadout.PlayerId, loadout.TeamId, loadout.HeroId,
                        loadout.AttributeTemplateId, loadout.Level, loadout.BasicAttackSkillId, loadout.SkillIds?.ToArray(),
                        loadout.SpawnIndex, loadout.UnitSubType, loadout.MainType, loadout.HasSpawnPosition,
                        loadout.SpawnX, loadout.SpawnY, loadout.SpawnZ, loadout.BrainId, loadout.EnableBrainOnSpawn);
                }
            }
        }

        internal bool HasSettledReceipts => _economy.KillRefunds.Length != 0;

        /*
         * 旧结算切片只承诺无输入追平；有限执行域覆盖完整 Cast 与经济状态，
         * 可重演后续技能输入，不能仅因存在历史凭证而撤销该资格。
         */
        internal bool RequiresInputFreeReplay => HasSettledReceipts && !_finiteExecution;

        /// <summary>
        /// 普通名单使用原运动骨架；有限执行域须同时拥有完整 Locomotion、空弹体域和碰撞覆盖证明。
        /// 旧结算截面和在途弹体仍保留原追帧约束；网络旧版本仍独立拒绝非空闲 Locomotion。
        /// </summary>
        internal bool SupportsLocalMovementInput => _finiteExecution
            ? _localMovementCovered && _motionCollision != null && Flight?.ActorId == null && Flight?.Hit == null
            : Flight == null && !HasSettledReceipts && _activeRunner == null;

        internal bool HasAssembly => _assembly != null;

        internal bool CanCompressHeldDirection(in LocalStateSyncCastStamp stamp, float dx, float dz) =>
            _stamp.Matches(in stamp) && SupportsLocalMovementInput && ActiveRunnerCount == 0 &&
            _motion.MatchesOwnerDirection(in stamp, dx, dz);

        /// <summary>
        /// 从同一权威世界封存整份名单及正式装载，不接受跨 Tick 补齐的角色描述。
        /// </summary>
        internal static LocalStateSyncBattleRosterCut CaptureAssembly(IWorldResolver services, in LocalStateSyncCastStamp stamp,
            IReadOnlyList<GatewayStateSyncActorSnapshot> rows, IReadOnlyDictionary<int, MobaPlayerLoadout> assembly) =>
            new(services, in stamp, rows, false, assembly ?? throw new ArgumentNullException(nameof(assembly)));

        /// <summary>
        /// 仅用于已经初始化系统、但未走正式开局发布的私有空世界。
        /// </summary>
        internal void Assemble(IWorldResolver services)
            => Assemble(services, _assembly, _configRevision);

        internal void AssembleCommittedMovement(IWorldResolver services)
        {
            if (_movementBaseline == null || !SupportsLocalMovementInput || _characterHfsm == null ||
                _nextActor <= _rows[^1].ActorId || _rows.Select(item => item.OwnerNetId).Distinct().Count() != _rows.Length ||
                services.Resolve<LocalStateSyncSkillRecoverySettings>().Fingerprint != _movementFingerprint)
                throw new InvalidOperationException("移动候选缺少同次玩家名单、生命周期或完整移动证明。");
            Assemble(services, _rows.Select(row => _movementBaseline.CreateMovementLoadout(row.ActorId)).ToArray(), null);
        }

        private void Assemble(IWorldResolver services, MobaPlayerLoadout[] loadouts, long? revision)
        {
            var registry = services.Resolve<MobaActorRegistry>();
            var initializer = services.Resolve<ActorEntityInitPipeline>();
            var allocator = services.Resolve<ActorIdAllocator>();
            if (loadouts == null || registry.CopyActorIdsInOrder().Count != 0 || allocator.NextId != 1 ||
                services.Resolve<IFrameTime>().Frame.Value != 0 || revision.HasValue && services.Resolve<MobaConfigDatabase>().Version != revision.Value ||
                !initializer.Initializers.Steps.Select(step => step.Id).SequenceEqual(
                    new[] { "core.model", "core.attributes", "core.skills", "core.brain" }))
                throw new InvalidOperationException("名单恢复需要同配置修订、无扩展初始化器的私有空世界。");

            var requests = new MobaActorSpawnRequest[_rows.Length];
            for (var index = 0; index < requests.Length; index++)
            {
                var actorId = _colliderActorOrder[index];
                var loadout = loadouts[Array.FindIndex(_rows, row => row.ActorId == actorId)];
                var spec = MobaConverter.ToActorBuildSpec(actorId, in loadout);
                var request = MobaActorSpawnRequest.FromSpec(in spec);
                request.Initializer = (entity, _) =>
                {
                    if (!initializer.TryInitializeFromLoadout(entity, in loadout, out var error))
                        throw new InvalidOperationException(error);
                };
                requests[index] = request;
            }
            if (!services.Resolve<IMobaActorSpawnCoordinator>().TryPrepareBatch(requests, out var batch) || !batch.Success ||
                !MatchesRoster(registry) || !GetColliders(registry).OrderBy(pair => pair.Value).Select(pair => pair.Key)
                    .SequenceEqual(_colliderActorOrder))
                throw new InvalidOperationException("私有候选的角色生成、注册或碰撞顺序不匹配。");

            var players = services.Resolve<MobaPlayerActorMapService>();
            for (var index = 0; index < _rows.Length; index++)
                players.Bind(loadouts[index].PlayerId, _rows[index].ActorId);
        }

        /// <summary>
        /// 对比逻辑身份，不把位姿和资源变化误判成名单变化。
        /// </summary>
        internal bool MatchesMembership(IReadOnlyList<GatewayStateSyncActorSnapshot> rows) => rows != null &&
            _rows.Length == rows.Count && _rows.Zip(rows.OrderBy(row => row.ActorId), SameMember).All(match => match);

        internal static bool SameMember(GatewayStateSyncActorSnapshot left, GatewayStateSyncActorSnapshot right) =>
            left.ActorId == right.ActorId && left.Kind == right.Kind && left.Code == right.Code && left.OwnerNetId == right.OwnerNetId;

        /// <summary>
        /// 边界只允许远端一进一退；保留角色及装载配置修订不变。
        /// </summary>
        internal bool AllowsReplacement(LocalStateSyncBattleRosterCut target, int localActorId, HashSet<int> retiredIds)
        {
            if (target == null || !target.HasAssembly || _rows.Length != target._rows.Length ||
                target._nextActor < _nextActor || (HasAssembly && _configRevision != target._configRevision)) return false;
            var kept = 0;
            var added = 0;
            for (var index = 0; index < target._rows.Length; index++)
            {
                var row = target._rows[index];
                var previous = Array.FindIndex(_rows, member => member.ActorId == row.ActorId);
                if (retiredIds.Contains(row.ActorId)) return false;
                if (previous < 0)
                {
                    if (row.ActorId == localActorId || row.ActorId < _nextActor || ++added > 1) return false;
                }
                else
                {
                    if (!SameMember(_rows[previous], row) || _economies[previous].Version != target._economies[index].Version ||
                        (HasAssembly && !_assembly[previous].PlayerId.Equals(target._assembly[index].PlayerId))) return false;
                    kept++;
                }
            }
            return (kept == _rows.Length - 1 && added == 1 || kept == _rows.Length) &&
                target._rows.Any(row => row.ActorId == localActorId);
        }

        /// <summary>
        /// 单角色空场只接入已经扣费、没有待执行效果的在途施法；其他阶段保持拒绝。
        /// </summary>
        private SkillRunnerRollbackEntry ValidateReleasedMotion(SkillCastCoordinator coordinator,
            SkillRunnerRollbackSnapshot runner, int actorId, bool finiteSkill = false)
        {
            if ((!finiteSkill && _rows.Length != 1) || runner.Entries.Length != 1 || _casts.Runtimes.Length != 1 ||
                _economy.Transactions.Length != 1 || _casts.Retains.Any(retain => retain.Child.Kind != MobaSkillRuntimeChildKind.Buff))
                throw new InvalidOperationException("在途运动只支持单角色、单施法、单笔已提交事务。");
            var entry = runner.Entries[0];
            var running = _casts.Runtimes[0];
            var transaction = _economy.Transactions[0];
            if (entry.Stage != 1 || entry.ActorId != actorId || entry.Context.TargetActorId != 0 ||
                running.CasterActorId != actorId || running.RuntimeId != entry.RuntimeId || running.Generation != entry.RuntimeGeneration ||
                running.RootContextId != entry.RootContextId || running.SkillId != entry.SkillId || running.SkillSlot != entry.SkillSlot ||
                running.PipelineEnded || running.IsEnding || running.IsEnded ||
                running.Children.Any(child => child.Kind != MobaSkillRuntimeChildKind.Buff) ||
                transaction.ActorId != actorId || transaction.SkillId != entry.SkillId || transaction.SkillSlot != entry.SkillSlot ||
                transaction.Handle.RuntimeId != entry.RuntimeId || transaction.Handle.Generation != entry.RuntimeGeneration ||
                transaction.Handle.RootContextId != entry.RootContextId || transaction.State != MobaSkillEconomyTransactionState.Committed ||
                transaction.ResourceType != (int)ResourceType.Mana || transaction.ResourceAmountRaw < 0 || transaction.ChargeCost != 0 ||
                transaction.CooldownGroupId != 0 || transaction.SharedCooldownMs != 0 || transaction.GlobalCooldownMs != 0)
                throw new InvalidOperationException("在途运动的施法身份或已提交法力事务不受支持。");
            var phases = coordinator.PrepareRunnerState(runner).Definitions[0].CastPhases;
            var progress = entry.RunProgress;
            if (!progress.HasCurrentPhase || progress.IsPaused || progress.IsCancelled)
                throw new InvalidOperationException("在途运动缺少可继续推进的阶段。");
            for (var index = progress.CurrentPhaseIndex; index < phases.Count; index++)
                if (phases[index] is not AbilityDelayPhase<SkillPipelineContext> &&
                    !(index == progress.CurrentPhaseIndex && phases[index] is SkillTimelinePhase timeline &&
                      timeline.HasCompletedEffectSchedule(progress.Phases[index])))
                    throw new InvalidOperationException($"在途运动仍有未覆盖的阶段：{phases[index].GetType().Name}。");
            return entry;
        }

        /// <summary>
        /// 只允许名单已封存法力、且不依赖字典遍历顺序的结算凭证；无需原施法仍然存活。
        /// </summary>
        private void ValidateSettledReceipts(MobaActorRegistry registry)
        {
            if (!HasSettledReceipts) return;
            var owners = new HashSet<int>();
            var runtimes = new HashSet<long>();
            foreach (var receipt in _economy.KillRefunds)
            {
                var handle = receipt.Handle;
                if (!_finiteExecution && !owners.Add(receipt.ActorId) || !runtimes.Add(handle.RuntimeId) ||
                    handle.RuntimeId <= 0 || handle.RuntimeId >= _casts.NextRuntimeId ||
                    handle.Generation <= 0 || handle.Generation >= _casts.NextGeneration ||
                    handle.RootContextId <= 0 || handle.RootContextId >= _nextContext ||
                    receipt.SkillId <= 0 || receipt.AmountRaw <= 0 || receipt.ResourceType != (int)ResourceType.Mana ||
                    !registry.TryGet(receipt.ActorId, out var actor) || !actor.hasSkillLoadout ||
                    !actor.skillLoadout.ActiveSkills.Any(slot => slot.SkillId == receipt.SkillId) ||
                    !MobaResourceMutation.TryGetState(actor, ResourceType.Mana, out _))
                    throw new InvalidOperationException($"名单截面 Tick {_stamp.Tick} 的击杀返还凭证身份、技能、资源或唯一性校验失败。");
                foreach (var cast in _casts.Runtimes)
                    if (cast.RuntimeId == handle.RuntimeId && (cast.Generation != handle.Generation ||
                        cast.RootContextId != handle.RootContextId || cast.CasterActorId != receipt.ActorId || cast.SkillId != receipt.SkillId))
                        throw new InvalidOperationException($"名单截面 Tick {_stamp.Tick} 的击杀返还凭证与存活施法身份不符。");
            }
        }

        /// <summary>
        /// 私有候选的普通追平 Tick 不得启动施法或改变已结算凭证。
        /// </summary>
        internal void ValidateSettledReceiptReplay(IWorldResolver services)
        {
            var casts = services.Resolve<MobaSkillCastRuntimeService>().CaptureRollbackSnapshot();
            var actual = services.Resolve<MobaSkillEconomyService>().CaptureRollbackSnapshot().KillRefunds;
            if (casts.NextRuntimeId != _casts.NextRuntimeId || actual.Length != _economy.KillRefunds.Length)
                throw new InvalidOperationException("结算凭证候选的追平区间启动了施法或改变了凭证。");
            for (var index = 0; index < actual.Length; index++)
            {
                var receipt = actual[index];
                var expected = _economy.KillRefunds[index];
                if (!receipt.Handle.Equals(expected.Handle) || receipt.Handle.RootContextId != expected.Handle.RootContextId ||
                    receipt.ActorId != expected.ActorId || receipt.SkillId != expected.SkillId ||
                    receipt.ResourceType != expected.ResourceType || receipt.AmountRaw != expected.AmountRaw)
                    throw new InvalidOperationException("结算凭证候选的追平区间改变了凭证原值。");
            }
        }

        /// <summary>
        /// 在权威 Tick 封存类型化本地截面；禁止跨提交拼装名单与运行状态。
        /// </summary>
        internal static LocalStateSyncBattleRosterCut Capture(IWorldResolver services, in LocalStateSyncCastStamp stamp,
            IReadOnlyList<GatewayStateSyncActorSnapshot> rows, bool includeReleasedMotion = false) =>
            new(services, in stamp, rows, includeReleasedMotion);

        /// <summary>
        /// 同一提交封存固定名单与零／单枚隔离弹体；不允许另补弹体、换员描述或在途施法管线。
        /// </summary>
        internal static LocalStateSyncBattleRosterCut CaptureWithFlight(EntitasWorld world, in LocalStateSyncCastStamp stamp,
            GatewayStateSyncActorSnapshot[] rows, int mask, LocalStateSyncProjectileCut.FirstHitBinding hit = null,
            bool networkProjection = false)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            var roleRows = rows.Where(row => row.Kind != (int)SpawnEntityKind.Projectile).ToArray();
            if (roleRows.Length == 0) throw new InvalidOperationException("弹体组合缺少角色基线。");
            var flight = LocalStateSyncProjectileCut.Capture(world, in stamp, mask, roleRows.Length, hit);
            if (networkProjection) rows = flight.NormalizeNetworkProjection(rows);
            if (!flight.Matches(in stamp, mask, rows))
                throw new InvalidOperationException("权威快照未完整提供已提交的弹体名单。");
            return new LocalStateSyncBattleRosterCut(world.Services, in stamp, roleRows, false, flight: flight);
        }

        internal bool Matches(in LocalStateSyncCastStamp stamp) => _stamp.Matches(in stamp);

        internal bool MatchesEmptyFlight(in LocalStateSyncCastStamp stamp, int mask) =>
            mask != 0 && Flight is { IsRosterFlight: true, ActorId: null, Hit: null } &&
            Matches(in stamp) && Flight.Matches(in stamp, mask, _rows);

        internal bool MatchesDelivery(GatewayStateSyncActorSnapshot[] rows, int mask) => Flight == null
            ? mask == 0 && MatchesRows(rows)
            : rows != null && Flight.Matches(in _stamp, mask, rows) &&
                MatchesRows(rows.Where(row => row.ActorId != Flight.ActorId).ToArray());

        internal bool MatchesRows(IReadOnlyList<GatewayStateSyncActorSnapshot> rows) => rows != null &&
            rows.Count == _rows.Length && rows.OrderBy(row => row.ActorId).SequenceEqual(_rows);

        internal bool MatchesRoster(MobaActorRegistry registry, int? flightActorId = null)
        {
            var index = 0;
            foreach (var id in registry.CopyActorIdsInOrder())
            {
                if (id == flightActorId) continue;
                if (index >= _rows.Length || id != _rows[index].ActorId || !registry.MatchesEntityVersion(id, _economies[index].Version))
                    return false;
                index++;
            }
            return index == _rows.Length;
        }

        /// <summary>
        /// 在已对齐权威 Tick 的私有世界，先导入角色和碰撞，再恢复上下文和运动来源。
        /// </summary>
        LocalStateSyncRecoveryState ILocalStateSyncBattleRecoveryUnit.Owns => LocalStateSyncRecoveryState.ActorBaseline;
        LocalStateSyncRecoveryState ILocalStateSyncBattleRecoveryUnit.Requires => LocalStateSyncRecoveryState.None;

        void ILocalStateSyncBattleRecoveryUnit.Preflight(LocalStateSyncBattleCastWorld.RecoveryContext target) =>
            ValidateTarget(target.World.Services, in target.Scope, target.Tick);

        void ILocalStateSyncBattleRecoveryUnit.Import(LocalStateSyncBattleCastWorld.RecoveryContext target)
        {
            target.AlignClock();
            RestoreValidated(target.World.Services, target.Tick);
            target.ValidateRosterSlots();
        }

        private void ValidateTarget(IWorldResolver services, in LocalStateSyncCastScope scope, int tick)
        {
            var registry = services.Resolve<MobaActorRegistry>();
            var allocator = services.Resolve<ActorIdAllocator>();
            if (tick != _stamp.Tick || !_stamp.Scope.Matches(in scope) || !MatchesRoster(registry) || allocator.NextId > _nextActor)
                throw new InvalidOperationException("候选名单、角色生命周期或提交范围不匹配。");
            ValidateSettledReceipts(registry);
            _motionCollision?.Validate(services);
            if (_finiteExecution) PreflightExecution(services);
            if (_characterHfsm == null) throw new InvalidOperationException("候选缺少同次 Character HFSM 恢复域。");
            _characterHfsm.Validate(services, _rows.Select(row => row.ActorId).ToArray(),
                _economies.Select(value => value.Version).ToArray(), _contexts, _activeRunner);
        }

        internal void Restore(IWorldResolver services, in LocalStateSyncCastScope scope, int tick)
        {
            ValidateTarget(services, in scope, tick);
            RestoreValidated(services, tick);
        }

        private void RestoreValidated(IWorldResolver services, int tick)
        {
            var registry = services.Resolve<MobaActorRegistry>();
            var allocator = services.Resolve<ActorIdAllocator>();
            var states = _rows.Select(row => new MobaActorStateImport(row.ActorId, row.X, row.Y, row.Z,
                row.Rotation, row.Hp, row.HpMax, row.TeamId, row.Kind, row.Code, row.OwnerNetId)).ToArray();
            var importer = new MobaLogicWorldStateImporter(registry, null, null);
            var result = importer.ImportScopedFullSnapshot(states, tick, registry.CopyActorIdsInOrder());
            if (result.Updated != _rows.Length || result.Failed != 0)
                throw new InvalidOperationException("候选角色快照导入失败。");
            _motion.RestoreExactPoses(registry);

            var spawn = services.Resolve<MobaActorSpawnService>();
            for (var index = 0; index < _rows.Length; index++)
            {
                registry.TryGet(_rows[index].ActorId, out var actor);
                var state = _economies[index];
                var slots = actor.skillLoadout.ActiveSkills;
                var mana = actor.resourceContainer.Value.Map[ResourceType.Mana];
                if (slots.Length != state.Slots.Length || state.Mana < 0 || state.Mana > mana.LastMax.RawValue)
                    throw new InvalidOperationException("候选角色的经济装配与权威截面不符。");
                mana.Current = Fixed64.FromRaw(state.Mana);
                actor.resourceContainer.Value.Map[ResourceType.Hp].Current = Fixed64.FromRaw(state.Hp);
                MobaResourceAttributeContextProjector.RefreshRestored(actor);
                for (var slotIndex = 0; slotIndex < slots.Length; slotIndex++)
                {
                    var slot = slots[slotIndex];
                    var restored = state.Slots[slotIndex];
                    if (slot.ResolveSlot(slotIndex) != restored.Slot || slot.SkillId != restored.SkillId || slot.Level != restored.Level || slot.ChargesConfigured ||
                        slot.CooldownGroupId != 0 || slot.IgnoreGlobalCooldown)
                        throw new InvalidOperationException("候选技能装载与权威截面不符。");
                    slot.CooldownEndTimeMs = restored.EndMs;
                    slot.CooldownDurationMs = restored.DurationMs;
                    slot.ChargesConfigured = state.Initialized[slotIndex];
                    if (slot.ChargesConfigured) slot.MaxCharges = slot.CurrentCharges = 1;
                }
                if (actor.hasCollisionId)
                {
                    var collision = services.Resolve<ICollisionService>().World;
                    collision.Update(actor.collisionId.Value, actor.transform.Value, actor.collider.LocalShape);
                }
                else if (actor.hasCollider && !spawn.TryRegisterCollision(actor))
                    throw new InvalidOperationException("候选碰撞体未能绑定到已导入角色。");
            }
            services.Resolve<MobaExecutionContextRegistry>().RestoreLocalRegistry(_contexts, _nextContext);
            var passives = services.Resolve<MobaPassiveSkillLifecycleService>();
            var passivePlans = new List<OngoingTriggerPlanEntry>();
            for (var index = 0; index < _rows.Length; index++)
            {
                registry.TryGet(_rows[index].ActorId, out var actor);
                passives.RestoreLocalBindings(actor, tick, _passives[index]);
                if (actor.hasOngoingTriggerPlans) passivePlans.AddRange(actor.ongoingTriggerPlans.Active);
            }
            /* 正式执行顺序中 ContinuousTick 早于计划收敛；首个追帧 Tick 前须完成静默订阅。 */
            services.Resolve<MobaTriggerPlanReconcileService>().Reconcile(passivePlans);
            ValidatePassiveSubscriptions(services);
            services.Resolve<MobaSkillCastRuntimeService>().RestoreRollbackSnapshot(in _casts);
            services.Resolve<MobaSkillEconomyService>().RestoreRollbackSnapshot(in _economy);
            _characterHfsm?.Restore(services);
            if (_activeRunner != null)
            {
                var coordinator = services.Resolve<SkillCastCoordinator>();
                coordinator.ImportPreparedRunnerRollbackState(coordinator.PrepareRunnerState(_activeRunner), localRollback: true);
            }
            var colliders = GetColliders(registry);
            if ((Flight != null || _areaMetadata.Areas.Length != 0) &&
                !colliders.OrderBy(pair => pair.Value).Select(pair => pair.Key).SequenceEqual(_colliderActorOrder))
                throw new InvalidOperationException("候选区域的碰撞成员或遍历顺序不匹配。");
            if (Flight == null)
                ((ProjectileService)services.Resolve<IProjectileService>()).RestoreLocalAreaCut(new FrameIndex(tick), _areaPhysics, colliders);
            services.Resolve<MobaAreaRuntimeService>().RestoreRollbackCheckpoint(_areaMetadata);
            _motion.Restore(services, in _stamp);
            _motionCollision?.Restore(services);
            allocator.Reset(_nextActor);
        }

        private void ValidatePassiveSubscriptions(IWorldResolver services)
        {
            var subscriptions = services.Resolve<MobaTriggerPlanSubscriptionService>();
            var triggerPlans = services.Resolve<TriggerPlanJsonDatabase>();
            var owners = new List<long>();
            foreach (var bindings in _passives)
            foreach (var binding in bindings)
            foreach (var triggerId in binding.TriggerIds)
            {
                if (!triggerPlans.TryGetRecordByTriggerId(triggerId, out var trigger))
                    throw new InvalidOperationException($"被动 owner {binding.Owner} 缺少触发配置 {triggerId}。");
                if (trigger.Scope != TriggerPlanScope.OwnerBound || trigger.EventId == 0) continue;
                subscriptions.CopyOwnerKeysForTrigger(triggerId, owners);
                if (!owners.Contains(binding.Owner))
                    throw new InvalidOperationException($"被动 owner {binding.Owner} 缺少触发订阅 {triggerId}。");
            }
        }

        private static Dictionary<int, int> GetColliders(MobaActorRegistry registry)
        {
            var result = new Dictionary<int, int>();
            foreach (var id in registry.CopyActorIdsInOrder())
                if (registry.TryGet(id, out var actor) && actor.hasCollisionId)
                    result.Add(id, actor.collisionId.Value.Value);
            return result;
        }
    }
}
