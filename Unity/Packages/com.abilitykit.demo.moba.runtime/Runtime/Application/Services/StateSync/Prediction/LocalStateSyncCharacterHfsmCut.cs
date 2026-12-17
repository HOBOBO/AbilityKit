using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.HFSM.Definition;
using AbilityKit.HFSM.Runtime;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 状态同步的有限角色状态机域。只保存独立纯值，配置及逻辑动作从目标世界重绑；
    /// 不使用帧同步 Provider 的字节、确认帧或历史事件。
    /// </summary>
    internal sealed class LocalStateSyncCharacterHfsmCut
    {
        private readonly MobaSkillRecoveryCharacter[] _values;
        private readonly int _tick;

        internal LocalStateSyncCharacterHfsmCut(int tick, MobaSkillRecoveryCharacter[] values)
        {
            _tick = tick;
            /* 网络与本地调用方均不得在封存后原地污染域数据。 */
            _values = values.Select(value => FromSnapshot(value.ActorId, value.EntityVersion, ToSnapshot(value))).ToArray();
        }

        internal MobaSkillRecoveryCharacter[] CopyValues() =>
            _values.Select(value => FromSnapshot(value.ActorId, value.EntityVersion, ToSnapshot(value))).ToArray();

        /// <summary>
        /// 仅捕获正常 System 已建立且完成同次 Tick 的状态；未就绪不能构造 Idle 或补跑 Tick。
        /// </summary>
        internal static LocalStateSyncCharacterHfsmCut Capture(IWorldResolver services, int tick, IEnumerable<int> actorIds)
        {
            RequireNoContributions(services);
            var actors = services.Resolve<MobaActorRegistry>();
            var values = actorIds.Select(id =>
            {
                if (!actors.TryGet(id, out var actor) || !actor.hasCharacterHfsm || actor.characterHfsm.Runtime == null)
                    throw new InvalidOperationException("Character HFSM domain is not ready at authority Tick " + tick + ".");
                return FromSnapshot(id, actors.GetEntityVersion(id), actor.characterHfsm.Runtime.CaptureSnapshot());
            }).ToArray();
            return new LocalStateSyncCharacterHfsmCut(tick, values);
        }

        /// <summary>
        /// 在导入角色、Runner 或领域值之前校验完整名单、定义及跨域引用。
        /// 验证机不注册诊断、不绑定玩法 sink、不执行进入、退出或 Tick。
        /// </summary>
        internal void Validate(IWorldResolver services, int[] actorIds, int[] versions,
            IReadOnlyList<MobaExecutionContextNode> contexts, SkillRunnerRollbackSnapshot runners)
        {
            RequireNoContributions(services);
            if (!_values.Select(item => item.ActorId).SequenceEqual(actorIds) ||
                !_values.Select(item => item.EntityVersion).SequenceEqual(versions))
                throw new InvalidOperationException("Character HFSM roster or generation mismatch.");
            var actors = services.Resolve<MobaActorRegistry>();
            var parameters = services.Resolve<MobaCharacterHfsmParameterService>();
            using var declarations = parameters.CreateProfileValidationCopy();
            foreach (var item in _values)
            {
                if (!actors.TryGet(item.ActorId, out var actor) || !actor.hasSkillLoadout ||
                    actor.hasSummonMeta || actor.hasOwnerLink)
                    throw new InvalidOperationException("Character HFSM requires the covered character skeleton.");
                var definition = services.Resolve<MobaCharacterHfsmProfileCatalog>().Resolve(actor.skillLoadout.HeroId);
                ValidateDefinition(definition);
                ValidateFinite(item);
                declarations.RegisterActorProfile(item.ActorId, definition);
                var snapshot = ToSnapshot(item);
                using var candidate = MobaCharacterHfsmRuntime.CreateRestored(item.ActorId, definition, snapshot,
                    registerForInspection: false, parameters: declarations);
                ValidateCast(item.ActorId, item.Action.CastInstanceId, item.Action.SkillId, contexts, runners);
                ValidateCast(item.ActorId, item.Facts.CastInstanceId, item.Facts.SkillId, contexts, runners);
                if (item.Facts.SkillId != 0 && !actor.skillLoadout.ActiveSkills.Any(slot =>
                        slot != null && slot.SkillId == item.Facts.SkillId &&
                        slot.ResolveSlot(Array.IndexOf(actor.skillLoadout.ActiveSkills, slot)) == item.Facts.SkillSlot))
                    throw new InvalidOperationException("Character HFSM fact slot differs from the character loadout.");
            }
        }

        /// <summary>
        /// 全部预检成功后静默创建或恢复；未来正常转换仍调用目标世界的正式效果服务。
        /// </summary>
        internal void Restore(IWorldResolver services)
        {
            var actors = services.Resolve<MobaActorRegistry>();
            var parameters = services.Resolve<MobaCharacterHfsmParameterService>();
            var effects = services.Resolve<MobaEffectExecutionService>();
            foreach (var item in _values)
            {
                if (!actors.TryGet(item.ActorId, out var actor)) throw new InvalidOperationException("Missing HFSM actor.");
                var definition = services.Resolve<MobaCharacterHfsmProfileCatalog>().Resolve(actor.skillLoadout.HeroId);
                parameters.RegisterActorProfile(item.ActorId, definition);
                if (actor.hasCharacterHfsm) actor.RemoveAndDisposeCharacterHfsm();
                actor.AddCharacterHfsm(MobaCharacterHfsmRuntime.CreateRestored(item.ActorId, definition, ToSnapshot(item),
                    parameters: parameters, executeLogicTrigger: (actorId, triggerId, stateId, frame) =>
                        effects.ExecuteRulePlan(triggerId, new MobaCharacterHfsmActionPayload {
                            ActorId = actorId, StateId = stateId, Frame = frame })));
            }
        }

        private static void RequireNoContributions(IWorldResolver services)
        {
            if (services.Resolve<MobaCharacterHfsmParameterService>().CaptureSnapshot().Length != 0)
                throw new InvalidOperationException("Finite character HFSM does not cover dynamic parameter owners.");
        }

        private static void ValidateDefinition(StateMachineDefinition definition)
        {
            if (definition.Machines.Count > MobaSkillRecoveryCharacterCodec.MaxMachines ||
                definition.Machines.Sum(machine => machine.States.Count) > MobaSkillRecoveryCharacterCodec.MaxStates ||
                definition.Machines.Any(machine => machine.States.Any(state =>
                    !string.IsNullOrEmpty(state.BehaviorKey) || state.ParallelBehaviorKeys?.Count > 0)))
                throw new InvalidOperationException("Finite character HFSM does not cover custom or external state behavior.");
        }

        private void ValidateFinite(in MobaSkillRecoveryCharacter item)
        {
            var mode = item.Mode;
            if (item.Frame != _tick || !item.Initialized || item.SnapshotVersion != RuntimeSnapshot.CurrentSnapshotVersion ||
                mode.ModeId != MobaCharacterModeState.NormalModeId || mode.OwnerInstanceId != 0 || mode.Priority != 0 ||
                mode.PendingRequestCount != 0 || !Enum.IsDefined(typeof(MobaCharacterModeTransitionReason), mode.TransitionReason) ||
                item.Machines.Length > MobaSkillRecoveryCharacterCodec.MaxMachines ||
                item.States.Length > MobaSkillRecoveryCharacterCodec.MaxStates ||
                item.Machines.Any(machine => !string.IsNullOrEmpty(machine.PendingTransitionId) || !string.IsNullOrEmpty(machine.PendingTriggerId)) ||
                item.States.Any(state => state.Payload == null || state.Payload.Length > MobaSkillRecoveryCharacterCodec.MaxStatePayload))
                throw new InvalidOperationException("Character HFSM is not ready, pending, or outside the finite Normal domain.");
        }

        private static void ValidateCast(int actorId, long castId, int skillId,
            IReadOnlyList<MobaExecutionContextNode> contexts, SkillRunnerRollbackSnapshot runners)
        {
            if (castId == 0 && skillId == 0) return;
            var node = contexts.SingleOrDefault(value => value.ContextId == castId);
            if (castId <= 0 || skillId <= 0 || node.ContextId != castId || node.Kind != MobaExecutionKind.SkillCast ||
                node.SourceActorId != actorId || node.ConfigId != skillId ||
                !node.IsEnded && (runners == null || !runners.Entries.Any(runner => runner.ActorId == actorId &&
                    runner.SourceContextId == castId && runner.SkillId == skillId)))
                throw new InvalidOperationException("Character HFSM cast has no matching context and Runner.");
        }

        private static MobaSkillRecoveryCharacter FromSnapshot(int actorId, int entityVersion, MobaCharacterHfsmSnapshot snapshot)
        {
            if (snapshot?.Machine == null || snapshot.Facts == null || snapshot.Mode == null)
                throw new InvalidOperationException("Character HFSM snapshot is incomplete.");
            var machine = snapshot.Machine; var action = snapshot.Action;
            var facts = snapshot.Facts; var mode = snapshot.Mode; var current = mode.Current;
            return new MobaSkillRecoveryCharacter {
                ActorId = actorId, EntityVersion = entityVersion, SnapshotVersion = machine.SnapshotVersion,
                DefinitionHash = machine.DefinitionHash, Initialized = machine.Initialized, Frame = machine.Frame, TimeRaw = machine.TimeRaw,
                Machines = machine.Machines.Select(value => new MobaSkillRecoveryHfsmMachine {
                    MachineId = value.MachineId, ActiveStateId = value.ActiveStateId, RememberedStateId = value.RememberedStateId,
                    PendingTransitionId = value.PendingTransitionId, PendingTriggerId = value.PendingTriggerId, ActiveSinceRaw = value.ActiveSinceRaw }).ToArray(),
                States = machine.States.Select(value => new MobaSkillRecoveryHfsmState {
                    MachineId = value.MachineId, StateId = value.StateId, PayloadVersion = value.PayloadVersion, Payload = value.Payload }).ToArray(),
                Action = new MobaSkillRecoveryHfsmAction { Path = action.Path, InstanceId = action.InstanceId, StartFrame = action.StartFrame,
                    LocalFrame = action.LocalFrame, CastInstanceId = action.CastInstanceId, SkillId = action.SkillId },
                Facts = new MobaSkillRecoveryHfsmFacts { Alive = facts.Alive, Controlled = facts.Controlled, Moving = facts.Moving,
                    CastInstanceId = facts.CastInstanceId, SkillId = facts.SkillId, SkillSlot = facts.SkillSlot, BasicAttackSlot = facts.BasicAttackSlot,
                    AimX = facts.AimX, AimY = facts.AimY, AimZ = facts.AimZ, DirectionX = facts.DirectionX, DirectionY = facts.DirectionY, DirectionZ = facts.DirectionZ },
                Mode = new MobaSkillRecoveryHfsmMode { ModeId = current.ModeId, InstanceId = current.InstanceId, OwnerInstanceId = current.OwnerInstanceId,
                    Priority = current.Priority, StartFrame = current.StartFrame, LocalFrame = current.LocalFrame, TransitionReason = (int)current.TransitionReason,
                    Frame = mode.Frame, NextInstanceSequence = mode.NextInstanceSequence, PendingRequestCount = mode.PendingRequests?.Length ?? 0 },
                BindingsFingerprint = snapshot.BindingsFingerprint, AimScope = snapshot.AimScope, AimScopeInstanceId = snapshot.AimScopeInstanceId,
                NextAimScopeSequence = snapshot.NextAimScopeSequence, HasFrozenAim = snapshot.HasFrozenAim,
                FrozenAimX = snapshot.FrozenAimPos.X, FrozenAimY = snapshot.FrozenAimPos.Y, FrozenAimZ = snapshot.FrozenAimPos.Z,
                FrozenDirectionX = snapshot.FrozenAimDir.X, FrozenDirectionY = snapshot.FrozenAimDir.Y, FrozenDirectionZ = snapshot.FrozenAimDir.Z };
        }

        private static MobaCharacterHfsmSnapshot ToSnapshot(MobaSkillRecoveryCharacter value)
        {
            var mode = value.Mode;
            return new MobaCharacterHfsmSnapshot {
                Machine = new RuntimeSnapshot { SnapshotVersion = value.SnapshotVersion, DefinitionHash = value.DefinitionHash,
                    Initialized = value.Initialized, Frame = value.Frame, TimeRaw = value.TimeRaw,
                    Machines = (value.Machines ?? throw new InvalidOperationException("Missing HFSM machines.")).Select(item => new MachineRuntimeSnapshot {
                        MachineId = item.MachineId, ActiveStateId = item.ActiveStateId, RememberedStateId = item.RememberedStateId,
                        PendingTransitionId = item.PendingTransitionId, PendingTriggerId = item.PendingTriggerId, ActiveSinceRaw = item.ActiveSinceRaw }).ToList(),
                    States = (value.States ?? throw new InvalidOperationException("Missing HFSM states.")).Select(item => new StateRuntimeSnapshot {
                        MachineId = item.MachineId, StateId = item.StateId, PayloadVersion = item.PayloadVersion, Payload = item.Payload }).ToList() },
                Action = new MobaCharacterActionState(value.Action.Path, value.Action.InstanceId, value.Action.StartFrame,
                    value.Action.LocalFrame, value.Action.CastInstanceId, value.Action.SkillId,
                    mode.ModeId, mode.InstanceId, mode.StartFrame, mode.LocalFrame),
                Facts = new MobaCharacterFactSnapshot { Alive = value.Facts.Alive, Controlled = value.Facts.Controlled, Moving = value.Facts.Moving,
                    CastInstanceId = value.Facts.CastInstanceId, SkillId = value.Facts.SkillId, SkillSlot = value.Facts.SkillSlot,
                    BasicAttackSlot = value.Facts.BasicAttackSlot, AimX = value.Facts.AimX, AimY = value.Facts.AimY, AimZ = value.Facts.AimZ,
                    DirectionX = value.Facts.DirectionX, DirectionY = value.Facts.DirectionY, DirectionZ = value.Facts.DirectionZ },
                Mode = new MobaCharacterModeSnapshot { Current = new MobaCharacterModeState(mode.ModeId, mode.InstanceId, mode.OwnerInstanceId,
                    mode.Priority, mode.StartFrame, mode.LocalFrame, (MobaCharacterModeTransitionReason)mode.TransitionReason),
                    Frame = mode.Frame, NextInstanceSequence = mode.NextInstanceSequence,
                    PendingRequests = mode.PendingRequestCount == 0 ? Array.Empty<MobaCharacterModeRequest>() :
                        throw new InvalidOperationException("Finite HFSM rejects pending mode requests.") },
                BindingsFingerprint = value.BindingsFingerprint, AimScope = value.AimScope, AimScopeInstanceId = value.AimScopeInstanceId,
                NextAimScopeSequence = value.NextAimScopeSequence, HasFrozenAim = value.HasFrozenAim,
                FrozenAimPos = new Vec3(value.FrozenAimX, value.FrozenAimY, value.FrozenAimZ),
                FrozenAimDir = new Vec3(value.FrozenDirectionX, value.FrozenDirectionY, value.FrozenDirectionZ) };
        }
    }
}
