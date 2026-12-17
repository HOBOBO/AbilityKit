using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Pipeline;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 同一已提交刻的离线前摇数据。配方负责排除外部事件、角色模式、Buff 和未来调度；
    /// 本截面不赋予任意战斗世界恢复资格。
    /// </summary>
    internal sealed class LocalStateSyncWindupCut : ILocalStateSyncBattleRecoveryUnit
    {
        private readonly LocalStateSyncCastStamp _stamp;
        private readonly SkillRunnerRollbackSnapshot _runner;
        private readonly MobaSkillCastRuntimeServiceSnapshot _runtime;
        private readonly MobaSkillEconomyServiceSnapshot _transactions;
        private readonly System.Collections.Generic.IReadOnlyList<MobaExecutionContextNode> _nodes;
        private readonly long _nextContextId;
        private readonly bool _firstSlotInitialized, _secondSlotInitialized;
        internal readonly LocalStateSyncCastEconomy Economy;
        internal readonly int ElapsedMs;

        private LocalStateSyncWindupCut(in LocalStateSyncCastStamp stamp, in LocalStateSyncCastEconomy economy,
            SkillRunnerRollbackSnapshot runner, in MobaSkillCastRuntimeServiceSnapshot runtime,
            in MobaSkillEconomyServiceSnapshot transactions, MobaExecutionContextRegistry contexts,
            bool firstSlotInitialized, bool secondSlotInitialized, int elapsedMs)
        {
            _stamp = stamp;
            Economy = economy;
            _runner = runner;
            _runtime = runtime;
            _transactions = transactions;
            _nodes = contexts.CaptureLifecycleSnapshot();
            _nextContextId = contexts.NextContextId;
            _firstSlotInitialized = firstSlotInitialized;
            _secondSlotInitialized = secondSlotInitialized;
            ElapsedMs = elapsedMs;
        }

        internal bool Matches(in LocalStateSyncCastStamp stamp) => _stamp.Matches(in stamp);

        /// <summary>
        /// 角色域校验复用同刻前摇已有的上下文和 Runner，不另捕获或拼接活动身份。
        /// </summary>
        internal void ValidateCharacter(LocalStateSyncCharacterHfsmCut character, IWorldResolver services,
            int actorId, int entityVersion) => character.Validate(services, new[] { actorId }, new[] { entityVersion }, _nodes, _runner);

        LocalStateSyncRecoveryState ILocalStateSyncBattleRecoveryUnit.Owns => LocalStateSyncRecoveryState.Windup;
        LocalStateSyncRecoveryState ILocalStateSyncBattleRecoveryUnit.Requires => LocalStateSyncRecoveryState.NarrowBaseline;

        void ILocalStateSyncBattleRecoveryUnit.Preflight(LocalStateSyncBattleCastWorld.RecoveryContext target)
        {
            if (_stamp.Tick != target.Tick || !_stamp.Scope.Matches(in target.Scope))
                throw new InvalidOperationException("前摇截面与候选代际或 Tick 不匹配。");
        }

        void ILocalStateSyncBattleRecoveryUnit.Import(LocalStateSyncBattleCastWorld.RecoveryContext target) =>
            Restore(target.World, in target.Scope, target.Tick, target.Actor);

        /// <summary>
        /// 从隔离权威配方的已完成 Tick 捕获单一前摇，拒绝外部目标、派生对象和未覆盖的经济机制。
        /// </summary>
        internal static LocalStateSyncWindupCut Capture(EntitasWorld authority, in LocalStateSyncCastStamp stamp,
            int firstSlot, int secondSlot)
        {
            var services = authority.Services;
            var actors = services.Resolve<MobaActorRegistry>();
            var actorId = stamp.Scope.ActorId;
            if (services.Resolve<IFrameTime>().Frame.Value != stamp.Tick || actors.CopyActorIdsInOrder().Count != 1 ||
                !actors.MatchesEntityVersion(actorId, stamp.Scope.EntityVersion) || !actors.TryGet(actorId, out var actor))
                throw new InvalidOperationException("前摇截面不匹配权威 Tick 或角色生命周期。");

            var economy = new LocalStateSyncCastEconomy(actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                ReadSlot(firstSlot, out var firstSlotInitialized), ReadSlot(secondSlot, out var secondSlotInitialized));
            var cast = services.Resolve<SkillCastCoordinator>();
            var runner = cast.CaptureRunnerState(typed: true);
            var runtime = services.Resolve<MobaSkillCastRuntimeService>().CaptureRollbackSnapshot();
            var transactions = services.Resolve<MobaSkillEconomyService>().CaptureRollbackSnapshot();
            if (runner.Entries.Length != 1 || runtime.Runtimes.Length != 1 || runtime.Retains.Length != 0 ||
                transactions.Transactions.Length > 1 || transactions.Cooldowns.Length != 0 ||
                transactions.GlobalCooldowns.Length != 0 || transactions.KillRefunds.Length > transactions.Transactions.Length)
                throw new InvalidOperationException($"前摇截面存在未覆盖的战斗依赖：施法 {runner.Entries.Length}，" +
                    $"运行实例 {runtime.Runtimes.Length}，保留引用 {runtime.Retains.Length}，事务 {transactions.Transactions.Length}，" +
                    $"共享冷却 {transactions.Cooldowns.Length}，全局冷却 {transactions.GlobalCooldowns.Length}，退款 {transactions.KillRefunds.Length}。");

            var entry = runner.Entries[0];
            var running = runtime.Runtimes[0];
            var handle = new MobaSkillCastRuntimeHandle(entry.RuntimeId, entry.RuntimeGeneration, entry.RootContextId);
            if (entry.Stage != 0 || running.Stage != SkillCastStage.PreCast || running.PipelineEnded ||
                entry.ActorId != actorId || running.CasterActorId != actorId ||
                (entry.SkillSlot != firstSlot && entry.SkillSlot != secondSlot) ||
                (entry.Context.TargetActorId != 0 && entry.Context.TargetActorId != actorId) ||
                running.Children.Length != 0 || running.RuntimeId != entry.RuntimeId ||
                running.Generation != entry.RuntimeGeneration || running.RootContextId != entry.RootContextId ||
                entry.Context.CharacterModeOwnerId != 0 || entry.Context.HfsmParameterOwnerId != 0)
                throw new InvalidOperationException("前摇身份或恢复边界不匹配。");

            foreach (var transaction in transactions.Transactions)
                if (!transaction.Handle.Equals(handle) || transaction.ActorId != actorId ||
                    transaction.SkillId != entry.SkillId || transaction.SkillSlot != entry.SkillSlot ||
                    transaction.ResourceType != (int)ResourceType.Mana || transaction.ChargeCost != 0 ||
                    transaction.CooldownGroupId != 0 || transaction.SharedCooldownMs != 0 || transaction.GlobalCooldownMs != 0)
                    throw new InvalidOperationException("前摇事务超出单槽法力和冷却的恢复范围。");

            foreach (var refund in transactions.KillRefunds)
                if (!refund.Handle.Equals(handle) || refund.ActorId != actorId || refund.SkillId != entry.SkillId ||
                    refund.ResourceType != (int)ResourceType.Mana || refund.AmountRaw != transactions.Transactions[0].ResourceAmountRaw)
                    throw new InvalidOperationException("退款记录不属于同一个施法事务。");

            ValidatePipeline(cast.PrepareRunnerState(runner));
            if (!cast.TryGetLatestRunning(actorId, out var active))
                throw new InvalidOperationException("前摇截面未找到对应的施法进度。");
            return new LocalStateSyncWindupCut(in stamp, in economy, runner, in runtime, in transactions,
                services.Resolve<MobaExecutionContextRegistry>(), firstSlotInitialized, secondSlotInitialized, active.ElapsedMs);

            LocalStateSyncCastSlot ReadSlot(int slot, out bool initialized)
            {
                var loadout = SkillRuntimeSlots.Find(actor.skillLoadout.ActiveSkills, slot);
                if (loadout == null || firstSlot == secondSlot)
                    throw new InvalidOperationException("前摇经济截面缺少有效的双槽装载。");
                if ((loadout.ChargesConfigured && (loadout.MaxCharges != 1 || loadout.CurrentCharges != 1 ||
                    loadout.ChargeRecoveryMs != 0 || loadout.NextChargeRecoveryTimeMs != 0)) ||
                    loadout.CooldownGroupId != 0 || loadout.IgnoreGlobalCooldown)
                    throw new InvalidOperationException("前摇经济截面不覆盖充能或共用冷却。");
                initialized = loadout.ChargesConfigured;
                return new LocalStateSyncCastSlot(slot, loadout.SkillId, loadout.Level,
                    loadout.CooldownEndTimeMs, loadout.CooldownDurationMs);
            }
        }

        internal void Restore(EntitasWorld candidate, in LocalStateSyncCastScope scope, int tick, ActorEntity actor)
        {
            if (_stamp.Tick != tick || !_stamp.Scope.Matches(in scope))
                throw new InvalidOperationException("前摇截面与候选代际或 Tick 不匹配。");

            var services = candidate.Services;
            var cast = services.Resolve<SkillCastCoordinator>();
            var prepared = cast.PrepareRunnerState(_runner);
            ValidatePipeline(prepared);
            var contexts = services.Resolve<MobaExecutionContextRegistry>();
            contexts.RestoreLocalRegistry(_nodes, _nextContextId);
            services.Resolve<MobaSkillCastRuntimeService>().RestoreRollbackSnapshot(in _runtime);
            RestoreSlotInitialization(Economy.First.Slot, _firstSlotInitialized);
            RestoreSlotInitialization(Economy.Second.Slot, _secondSlotInitialized);
            services.Resolve<MobaSkillEconomyService>().RestoreRollbackSnapshot(in _transactions);
            cast.ImportPreparedRunnerRollbackState(prepared, localRollback: true);

            void RestoreSlotInitialization(int slot, bool initialized)
            {
                if (!initialized) return;
                var loadout = SkillRuntimeSlots.Find(actor.skillLoadout.ActiveSkills, slot);
                loadout.ChargesConfigured = true;
                loadout.MaxCharges = loadout.CurrentCharges = 1;
                loadout.ChargeRecoveryMs = 0;
                loadout.NextChargeRecoveryTimeMs = 0;
            }
        }

        private static void ValidatePipeline(SkillCastCoordinator.PreparedRunnerRollback prepared)
        {
            var definition = prepared.Definitions[0];
            foreach (var phase in definition.PreCastPhases)
                if (!(phase is AbilityDelayPhase<SkillPipelineContext> || phase is SkillEconomyPhase || phase is SkillCommitPointPhase))
                    throw new InvalidOperationException("前摇配方包含未覆盖的阶段。");

            if (definition.CastPhases != null)
                foreach (var phase in definition.CastPhases)
                    if (!(phase is AbilityDelayPhase<SkillPipelineContext>))
                        throw new InvalidOperationException("前摇配方完成后不能进入未覆盖的战斗阶段。");
        }
    }
}
