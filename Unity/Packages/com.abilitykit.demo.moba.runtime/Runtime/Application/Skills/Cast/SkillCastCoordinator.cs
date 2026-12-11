using System;
using System.Collections.Generic;
using AbilityKit.Ability;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Share.ECS;
using AbilityKit.Ability.Share.ECS.Entitas;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.Services.Attributes;
using AbilityKit.Core.Logging;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Protocol.Moba;
using AbilityKit.Pipeline;
using AbilityKit.Triggering.Eventing;

namespace AbilityKit.Demo.Moba.Services
{
    public readonly struct SkillCastPolicy
    {
        internal const int AuxiliaryConflictGroup = -1;
        public static readonly SkillCastPolicy Default = new SkillCastPolicy(allowParallel: false, interruptRunning: false);

        public SkillCastPolicy(bool allowParallel, bool interruptRunning, int conflictGroup = 0,
            int interruptPriority = 0, bool uninterruptible = false, SkillTargetLostPolicy targetLostPolicy = SkillTargetLostPolicy.Legacy)
        {
            AllowParallel = allowParallel;
            InterruptRunning = interruptRunning;
            ConflictGroup = conflictGroup;
            InterruptPriority = interruptPriority;
            Uninterruptible = uninterruptible;
            TargetLostPolicy = targetLostPolicy;
        }

        public bool AllowParallel { get; }
        public bool InterruptRunning { get; }
        public int ConflictGroup { get; }
        public int InterruptPriority { get; }
        public bool Uninterruptible { get; }
        public SkillTargetLostPolicy TargetLostPolicy { get; }
        internal bool IsAuxiliary => ConflictGroup == AuxiliaryConflictGroup;

        public SkillCastPolicy WithAllowParallel(bool allowParallel)
        {
            return new SkillCastPolicy(allowParallel, InterruptRunning, ConflictGroup, InterruptPriority, Uninterruptible, TargetLostPolicy);
        }

        public SkillCastPolicy WithInterruptRunning(bool interruptRunning)
        {
            return new SkillCastPolicy(AllowParallel, interruptRunning, ConflictGroup, InterruptPriority, Uninterruptible, TargetLostPolicy);
        }
    }

    public enum SkillTargetLostPolicy
    {
        Legacy = 0,
        Cancel = 1,
        KeepAim = 2,
        Reacquire = 3,
    }

    [WorldService(typeof(SkillCastCoordinator))]
    public sealed partial class SkillCastCoordinator : IService
    {
        private readonly IWorldResolver _services;
        private readonly IWorldClock _clock;
        private readonly IFrameTime _time;
        private readonly AbilityKit.Triggering.Eventing.IEventBus _eventBus;
        private readonly IUnitResolver _units;
        private readonly MobaSkillLoadoutService _loadout;
        private readonly MobaActorLookupService _actors;
        private readonly IMobaSkillPipelineLibrary _library;
        private readonly SkillCastPreparationService _preparation;
        private readonly SkillCastPolicyResolver _policyResolver;
        private readonly SkillRunnerRegistry _runnerRegistry;
        private SkillCastPolicy _castPolicy = SkillCastPolicy.Default;

        public SkillCastPolicy CastPolicy
        {
            get => _castPolicy;
            set => _castPolicy = value;
        }

        public bool AllowParallel
        {
            get => _castPolicy.AllowParallel;
            set => _castPolicy = _castPolicy.WithAllowParallel(value);
        }

        public bool InterruptRunning
        {
            get => _castPolicy.InterruptRunning;
            set => _castPolicy = _castPolicy.WithInterruptRunning(value);
        }

        public SkillCastCoordinator(
            IWorldResolver services,
            IWorldClock clock,
            IFrameTime time,
            AbilityKit.Triggering.Eventing.IEventBus eventBus,
            IUnitResolver units,
            MobaSkillLoadoutService loadout,
            MobaActorLookupService actors,
            IMobaSkillPipelineLibrary library,
            IMobaBattleDiagnosticsService diagnostics = null,
            IMobaBattleExceptionPolicy exceptions = null,
            ISkillLogger skillLogger = null)
        {
            _services = services ?? throw new ArgumentNullException(nameof(services));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _time = time ?? throw new ArgumentNullException(nameof(time));
            _eventBus = eventBus;
            _units = units ?? throw new ArgumentNullException(nameof(units));
            _loadout = loadout ?? throw new ArgumentNullException(nameof(loadout));
            _actors = actors ?? throw new ArgumentNullException(nameof(actors));
            _library = library ?? throw new ArgumentNullException(nameof(library));
            _preparation = new SkillCastPreparationService(_services, _eventBus, _units, _actors, _library);
            _policyResolver = new SkillCastPolicyResolver(_services);
            _runnerRegistry = new SkillRunnerRegistry(_clock, diagnostics, exceptions, skillLogger ?? SkillLogger.Instance);
        }

        public bool CastBySlot(int actorId, int slot)
        {
            return CastBySlot(actorId, slot, out _);
        }

        public bool CastBySlot(int actorId, int slot, out string failReason)
        {
            var result = TryCastBySlot(actorId, slot);
            failReason = result.FailReason;
            return result.Success;
        }

        public MobaSkillCastResult TryCastBySlot(int actorId, int slot)
        {
            if (!_loadout.TryGetSkillId(actorId, slot, out var skillId))
            {
                var failure = new MobaSkillCastFailure(
                    "Preparation",
                    null,
                    SkillFailureCodes.Cast.MissingSkill,
                    "Skill not found in slot.");
                var result = MobaSkillCastResult.Failed("Skill not found in slot.", in failure);
                CollectSkillFailure(actorId, skillId: 0, slot, targetActorId: 0, in result);
                return result;
            }

            return TryCastSkill(actorId, skillId, slot);
        }

        public bool HandleInput(int actorId, in SkillInputEvent evt)
        {
            return TryHandleInputResult(actorId, in evt).Success;
        }

        public bool TryFinishRecoveryForMovement(int actorId)
        {
            if (_services == null || !_services.TryResolve<MobaCombatRulesService>(out var rules) ||
                rules == null || !rules.CanMove(actorId)) return false;
            return _runnerRegistry.FinishRecoveryForMovement(actorId);
        }

        public bool TryUpdateRunningInput(int actorId, int slot, in Vec3 aimPos, in Vec3 aimDir,
            int targetActorId, bool hasAimPos, bool hasAimDir, bool hasTarget)
        {
            return _runnerRegistry.TryUpdateRunningInput(actorId, slot, in aimPos, in aimDir,
                targetActorId, hasAimPos, hasAimDir, hasTarget);
        }

        public bool TryHandleInput(int actorId, in SkillInputEvent evt, out string failReason)
        {
            var result = TryHandleInputResult(actorId, in evt);
            failReason = result.Success ? result.Message : result.Failure.Message ?? result.Message;
            return result.Success;
        }

        public MobaSkillInputHandleResult TryHandleInputResult(int actorId, in SkillInputEvent evt)
        {
            return TryHandleInputResult(actorId, in evt, 0L);
        }

        public MobaSkillInputHandleResult TryHandleInputResult(int actorId, in SkillInputEvent evt,
            long diagnosticCommandId)
        {
            return TryHandleInputResult(actorId, in evt, diagnosticCommandId, default);
        }

        public MobaSkillInputHandleResult TryHandleInputResult(int actorId, in SkillInputEvent evt,
            long diagnosticCommandId, in MobaSummonInputIdentity summonInputIdentity)
        {
            var result = ValidateSkillInput(actorId, in evt);
            if (result.Success)
            {
                result = DispatchSkillInputPhase(actorId, in evt, diagnosticCommandId, in summonInputIdentity);
            }

            if (!result.Success &&
                string.Equals(result.Failure.Source, "Input", StringComparison.Ordinal))
            {
                var failure = result.Failure;
                CollectSkillFailure(
                    actorId,
                    ResolveSkillId(actorId, evt.Slot),
                    evt.Slot,
                    evt.TargetActorId,
                    in failure,
                    runtimeHandle: default,
                    diagnosticCommandId: diagnosticCommandId);
            }

            return result;
        }

        private static MobaSkillInputHandleResult ValidateSkillInput(int actorId, in SkillInputEvent evt)
        {
            if (actorId <= 0)
            {
                return MobaSkillInputHandleResult.Failed("skill.input.invalidActor", "Invalid actor id.");
            }

            if (evt.Slot <= 0)
            {
                return MobaSkillInputHandleResult.Failed(SkillFailureCodes.Input.InvalidSlot, "Invalid skill slot.");
            }

            return MobaSkillInputHandleResult.Accepted();
        }

        private MobaSkillInputHandleResult DispatchSkillInputPhase(int actorId, in SkillInputEvent evt,
            long diagnosticCommandId, in MobaSummonInputIdentity summonInputIdentity)
        {
            switch (evt.Phase)
            {
                case SkillInputPhase.Press:
                    return HandlePressInput(actorId, in evt, diagnosticCommandId, in summonInputIdentity);
                case SkillInputPhase.Hold:
                    return HandleHoldInput(actorId, in evt);
                case SkillInputPhase.Release:
                    return HandleReleaseInput(actorId, in evt, diagnosticCommandId, in summonInputIdentity);
                case SkillInputPhase.Cancel:
                    return HandleCancelInput(actorId, evt.Slot);
                default:
                    return SkillResultFactory.InputFailed(SkillFailureCodes.Input.UnsupportedPhase, "Unsupported skill input phase.");
            }
        }

        private MobaSkillInputHandleResult HandlePressInput(int actorId, in SkillInputEvent evt,
            long diagnosticCommandId, in MobaSummonInputIdentity summonInputIdentity)
        {
            if (IsIndependentRecastInput(actorId, evt.Slot))
                return TryStartCastFromInput(actorId, in evt, diagnosticCommandId, in summonInputIdentity);
            if (_runnerRegistry.TrySignalRecast(actorId, evt.Slot))
            {
                _runnerRegistry.TryUpdateRunningInput(actorId, evt.Slot, in evt.AimPos, in evt.AimDir, evt.TargetActorId);
                return MobaSkillInputHandleResult.Accepted("skill.input.running.recast");
            }

            if (!IsNewAttackDuringRecovery(actorId, evt.Slot) &&
                _runnerRegistry.TryUpdateRunningInput(actorId, evt.Slot, in evt.AimPos, in evt.AimDir, evt.TargetActorId))
            {
                return MobaSkillInputHandleResult.Accepted("skill.input.running.updated");
            }

            return TryStartCastFromInput(actorId, in evt, diagnosticCommandId, in summonInputIdentity);
        }

        private bool IsNewAttackDuringRecovery(int actorId, int slot) =>
            _runnerRegistry.TryGetRunner(actorId, out var runner) && runner.HasNormalRecoveryInSlot(slot) &&
            _loadout.TryGetSkillId(actorId, slot, out var skillId) &&
            _services.TryResolve<MobaConfigDatabase>(out var configs) && configs.TryGetSkill(skillId, out var skill) &&
            skill.SkillType == SkillType.NormalAttack && configs.TryGetSkillFlow(skill.CastFlowId, out var flow) &&
            flow.BasicAttack != null;

        private MobaSkillInputHandleResult HandleHoldInput(int actorId, in SkillInputEvent evt)
        {
            if (_runnerRegistry.TryUpdateRunningInput(actorId, evt.Slot, in evt.AimPos, in evt.AimDir, evt.TargetActorId))
            {
                return MobaSkillInputHandleResult.Accepted("skill.input.running.updated");
            }

            return MobaSkillInputHandleResult.Failed(SkillFailureCodes.Input.NoRunningForHold, "No running skill for hold input.");
        }

        private MobaSkillInputHandleResult HandleReleaseInput(int actorId, in SkillInputEvent evt,
            long diagnosticCommandId, in MobaSummonInputIdentity summonInputIdentity)
        {
            if (IsIndependentRecastInput(actorId, evt.Slot))
                return TryStartCastFromInput(actorId, in evt, diagnosticCommandId, in summonInputIdentity);
            if (_runnerRegistry.TryUpdateRunningInputAndRelease(actorId, evt.Slot, in evt.AimPos, in evt.AimDir, evt.TargetActorId))
            {
                return MobaSkillInputHandleResult.Accepted("skill.input.running.released");
            }

            return TryStartCastFromInput(actorId, in evt, diagnosticCommandId, in summonInputIdentity);
        }

        private bool IsIndependentRecastInput(int actorId, int slot) =>
            _loadout.TryGetSkillId(actorId, slot, out var skillId) &&
            _loadout.IsIndependentRecastReady(actorId, slot, skillId);

        private MobaSkillInputHandleResult HandleCancelInput(int actorId, int slot)
        {
            if (_runnerRegistry.TryCancelBySlot(actorId, slot))
            {
                return MobaSkillInputHandleResult.Accepted("skill.input.running.cancelled");
            }

            return MobaSkillInputHandleResult.Failed(SkillFailureCodes.Input.NoRunningForCancel, "No running skill for cancel input.");
        }

        private MobaSkillInputHandleResult TryStartCastFromInput(int actorId, in SkillInputEvent evt,
            long diagnosticCommandId, in MobaSummonInputIdentity summonInputIdentity)
        {
            var result = TryCastBySlotFromInput(actorId, evt.Slot, in evt.AimPos, in evt.AimDir,
                evt.TargetActorId, diagnosticCommandId, in summonInputIdentity);
            return MobaSkillInputHandleResult.FromCast(in result, "skill.input.cast.started");
        }

        private MobaSkillCastResult TryCastBySlotFromInput(int actorId, int slot, in Vec3 aimPos,
            in Vec3 aimDir, int targetActorId, long diagnosticCommandId,
            in MobaSummonInputIdentity summonInputIdentity)
        {
            if (!_loadout.TryGetSkillId(actorId, slot, out var skillId))
            {
                var failure = new MobaSkillCastFailure("Preparation", null,
                    SkillFailureCodes.Cast.MissingSkill, "Skill not found in slot.");
                var result = MobaSkillCastResult.Failed("Skill not found in slot.", in failure);
                CollectSkillFailure(actorId, skillId: 0, slot, targetActorId, in result,
                    diagnosticCommandId);
                return result;
            }
            return CastSkillInternal(actorId, skillId, slot, in aimPos, in aimDir, true,
                targetActorId, diagnosticCommandId: diagnosticCommandId,
                summonInputIdentity: summonInputIdentity);
        }

        public bool CastBySlot(int actorId, int slot, in Vec3 aimPos, in Vec3 aimDir, out string failReason)
        {
            return CastBySlot(actorId, slot, in aimPos, in aimDir, targetActorId: 0, out failReason);
        }

        public bool CastBySlot(int actorId, int slot, in Vec3 aimPos, in Vec3 aimDir, int targetActorId, out string failReason)
        {
            var result = TryCastBySlot(actorId, slot, in aimPos, in aimDir, targetActorId);
            failReason = result.FailReason;
            return result.Success;
        }

        public MobaSkillCastResult TryCastBySlot(int actorId, int slot, in Vec3 aimPos, in Vec3 aimDir)
        {
            return TryCastBySlot(actorId, slot, in aimPos, in aimDir, targetActorId: 0);
        }

        public MobaSkillCastResult TryCastBySlot(int actorId, int slot, in Vec3 aimPos, in Vec3 aimDir, int targetActorId)
        {
            if (!_loadout.TryGetSkillId(actorId, slot, out var skillId))
            {
                var failure = new MobaSkillCastFailure(
                    "Preparation",
                    null,
                    SkillFailureCodes.Cast.MissingSkill,
                    "Skill not found in slot.");
                var result = MobaSkillCastResult.Failed("Skill not found in slot.", in failure);
                CollectSkillFailure(actorId, skillId: 0, slot, targetActorId, in result);
                return result;
            }

            return TryCastSkill(actorId, skillId, slot, in aimPos, in aimDir, targetActorId);
        }

        public bool CastSkill(int actorId, int skillId)
        {
            return TryCastSkill(actorId, skillId).Success;
        }

        public MobaSkillCastResult TryCastSkill(int actorId, int skillId)
        {
            return TryCastSkill(actorId, skillId, slot: 0);
        }

        public bool CastSkill(int actorId, int skillId, int slot, out string failReason)
        {
            var result = TryCastSkill(actorId, skillId, slot);
            failReason = result.FailReason;
            return result.Success;
        }

        public MobaSkillCastResult TryCastSkill(int actorId, int skillId, int slot)
        {
            return CastSkillInternal(actorId, skillId, slot, aimPos: default, aimDir: default, hasAim: false);
        }

        public bool CastSkill(int actorId, int skillId, int slot, in Vec3 aimPos, in Vec3 aimDir, out string failReason)
        {
            var result = TryCastSkill(actorId, skillId, slot, in aimPos, in aimDir);
            failReason = result.FailReason;
            return result.Success;
        }

        public MobaSkillCastResult TryCastSkill(int actorId, int skillId, int slot, in Vec3 aimPos, in Vec3 aimDir)
        {
            return TryCastSkill(actorId, skillId, slot, in aimPos, in aimDir, targetActorId: 0);
        }

        public MobaSkillCastResult TryCastSkill(int actorId, int skillId, int slot, in Vec3 aimPos, in Vec3 aimDir, int targetActorId)
        {
            return CastSkillInternal(actorId, skillId, slot, aimPos, aimDir, hasAim: true, targetActorId);
        }

        /// <summary>
        /// 从逻辑行为启动无输入槽位的辅助技能；同一技能的运行实例不会因重复入场而重启。
        /// </summary>
        internal MobaSkillCastResult TryCastAuxiliarySkill(int actorId, int skillId)
        {
            var policy = new SkillCastPolicy(allowParallel: true, interruptRunning: false,
                conflictGroup: SkillCastPolicy.AuxiliaryConflictGroup);
            return CastSkillInternal(actorId, skillId, 0, aimPos: default, aimDir: default,
                hasAim: false, policyOverride: policy);
        }

        public MobaSkillCastResult TryCastDerivedSkill(
            int actorId,
            int skillId,
            in Vec3 aimPos,
            in Vec3 aimDir,
            int targetActorId)
        {
            var policy = new SkillCastPolicy(allowParallel: true, interruptRunning: false);
            return CastSkillInternal(actorId, skillId, 0, in aimPos, in aimDir, true,
                targetActorId, policy);
        }

        private MobaSkillCastResult CastSkillInternal(
            int actorId,
            int skillId,
            int slot,
            in Vec3 aimPos,
            in Vec3 aimDir,
            bool hasAim,
            int targetActorId = 0,
            SkillCastPolicy? policyOverride = null,
            long diagnosticCommandId = 0L,
            MobaSummonInputIdentity summonInputIdentity = default)
        {
            var resolvedAimPos = aimPos;
            var resolvedAimDir = aimDir;
            MobaResolvedSlotSkill selected = default;
            var hasResolvedSlot = slot > 0 && _loadout.TryResolveSlot(actorId, slot, out selected);
            if (hasResolvedSlot && selected.BaseSkillId != skillId && selected.EffectiveSkillId != skillId)
            {
                var mismatch = new MobaSkillCastFailure(
                    "Preparation",
                    "ResolveSlot",
                    SkillFailureCodes.Cast.SlotSkillMismatch,
                    $"Skill {skillId} does not match the resolved skill for slot {slot}. " +
                    $"base={selected.BaseSkillId}, effective={selected.EffectiveSkillId}.");
                var rejected = MobaSkillCastResult.Failed(mismatch.Message, in mismatch);
                CollectSkillFailure(actorId, skillId, slot, targetActorId, in rejected,
                    diagnosticCommandId);
                return rejected;
            }

            var selectedByContinuous = hasResolvedSlot;
            var resolvedSkillId = selectedByContinuous ? selected.EffectiveSkillId : skillId;
            if (!TryValidateCombatRules(actorId, resolvedSkillId, out var combatFailure, out var combatMessage))
            {
                var rejected = MobaSkillCastResult.Failed(combatMessage, in combatFailure);
                CollectSkillFailure(actorId, resolvedSkillId, slot, targetActorId, in rejected,
                    diagnosticCommandId);
                return rejected;
            }

            var input = new SkillCastPreparationInput(actorId, resolvedSkillId, slot, in resolvedAimPos,
                in resolvedAimDir, hasAim, targetActorId, diagnosticCommandId, summonInputIdentity);
            var prepared = _preparation.Prepare(in input);
            MobaSkillCastResult result;
            if (!prepared.Success)
            {
                var failure = prepared.Failure;
                result = MobaSkillCastResult.Failed(prepared.FailReason, in failure);
            }
            else
            {
                result = StartPreparedCast(actorId, resolvedSkillId, in prepared, policyOverride);
                if (result.Success)
                {
                    var castRequest = prepared.Request;
                    ApplyCastFacing(actorId, resolvedSkillId, in castRequest);
                }
            }

            CollectSkillFailure(actorId, resolvedSkillId, slot, targetActorId, in result,
                diagnosticCommandId);
            return result;
        }

        private void ApplyCastFacing(int actorId, int skillId, in SkillCastRequest request)
        {
            if (_services == null || _actors == null ||
                !_services.TryResolve<MobaConfigDatabase>(out var configs) || configs == null ||
                !configs.TryGetSkill(skillId, out var skill) || skill == null ||
                !_actors.TryGetActorEntity(actorId, out var actor) || actor == null || !actor.hasTransform)
                return;

            var direction = Vec3.Zero;
            configs.TryGetSkillButtonTemplate(skill.SkillButtonTemplateId, out var button);
            // A directional cast can acquire a target for qualification without
            // becoming a locked-target cast. Its authored aim remains the facing ray.
            var usesDirectionalAim = button != null && button.EnableAim &&
                button.AimMode == (int)moba_luban.SkillAimMode.Direction &&
                button.UsePointMode == (int)moba_luban.SkillUsePointMode.Aim;
            if (request.TargetActorId > 0 && !usesDirectionalAim)
            {
                // Locked-target skills opt in through their authored button template.
                // This reuses the existing FaceToAim field so moving casts can leave it off.
                if (skill.SkillButtonTemplateId <= 0 ||
                    button == null || !button.FaceToAim)
                    return;

                if (!_actors.TryGetActorEntity(request.TargetActorId, out var target) ||
                    target == null || !target.hasTransform)
                    return;
                var from = actor.transform.Value.Position;
                var to = target.transform.Value.Position;
                direction = new Vec3(to.X - from.X, 0f, to.Z - from.Z);
            }
            else
            {
                // Directional casts face the submitted aim ray by default.
                direction = new Vec3(request.AimDir.X, 0f, request.AimDir.Z);
                if (direction.SqrMagnitude <= 0.000001f &&
                    !request.AimPos.Equals(Vec3.Zero))
                {
                    var from = actor.transform.Value.Position;
                    direction = new Vec3(request.AimPos.X - from.X, 0f, request.AimPos.Z - from.Z);
                }
            }

            if (direction.SqrMagnitude <= 0.000001f) return;
            var position = actor.transform.Value.Position;
            var scale = actor.transform.Value.Scale;
            var rotation = Quat.LookRotation(DeterministicMathBridge.Normalize(in direction), Vec3.Up);
            actor.ReplaceTransform(new Transform3(in position, in rotation, in scale));
        }

        private int ResolveSkillId(int actorId, int slot)
        {
            return _loadout.TryGetSkillId(actorId, slot, out var skillId) ? skillId : 0;
        }

        private void CollectSkillFailure(
            int actorId,
            int skillId,
            int slot,
            int targetActorId,
            in MobaSkillCastResult result,
            long diagnosticCommandId = 0L)
        {
            if (result.Success) return;

            var failure = result.Failure;
            var runtimeHandle = result.RuntimeHandle;
            CollectSkillFailure(
                actorId,
                skillId,
                slot,
                targetActorId,
                in failure,
                in runtimeHandle,
                diagnosticCommandId);
        }

        private void CollectSkillFailure(
            int actorId,
            int skillId,
            int slot,
            int targetActorId,
            in MobaSkillCastFailure failure,
            in MobaSkillCastRuntimeHandle runtimeHandle,
            long diagnosticCommandId = 0L)
        {
            if (!failure.HasValue ||
                _services == null ||
                !_services.TryResolve<IMobaBattleDiagnosticEventSink>(out var sink) ||
                sink == null)
            {
                return;
            }

            var payloadData = new BattleDiagnosticSkillFailurePayload(
                slot,
                failure.Source,
                failure.Stage,
                failure.Code,
                failure.Message,
                diagnosticCommandId);
            var payload = BattleDiagnosticEventPayload.FromSkillFailure(in payloadData);
            var runtime = runtimeHandle.IsValid
                ? new BattleDiagnosticRuntimeHandle(runtimeHandle.RuntimeId, runtimeHandle.Generation)
                : default;
            var rootContextId = runtimeHandle.IsValid ? runtimeHandle.RootContextId : 0L;
            var summary = $"code={payloadData.Code}, source={payloadData.Source}, stage={payloadData.Stage}, slot={slot}";
            if (!string.IsNullOrEmpty(payloadData.Message)) summary += $", message={payloadData.Message}";
            var draft = new MobaBattleDiagnosticEventDraft(
                BattleDiagnosticEventKind.SkillFailure,
                BattleDiagnosticEventChannel.Skill,
                BattleDiagnosticEventOutcome.Failed,
                actorId,
                targetActorId,
                skillId,
                rootContextId,
                rootContextId,
                runtime,
                payloadVersion: BattleDiagnosticSkillFailurePayload.CurrentSchemaVersion,
                summary: summary,
                payload: payload);
            sink.TryCollect(in draft);
        }

        private MobaSkillCastResult StartPreparedCast(
            int actorId,
            int skillId,
            in SkillCastPreparationResult prepared,
            SkillCastPolicy? policyOverride = null)
        {
            var ctx = prepared.Context;

            // Keep a post-preparation gate as a race-safe fallback. Any rejection after
            // preparation must release the formal runtime, which owns the root execution context.
            if (!TryValidateCombatRules(actorId, skillId, out var combatFailure, out var combatMessage))
            {
                prepared.Runtimes.ForceTerminate(in ctx.RuntimeHandle, MobaSkillRuntimeEndReason.RollbackCleanup);
                return new MobaSkillCastResult(false, combatMessage, in ctx.RuntimeHandle, in combatFailure);
            }

            var req = prepared.Request;
            var runner = _runnerRegistry.GetOrCreate(actorId);
            var policy = _policyResolver.Resolve(skillId, policyOverride ?? _castPolicy);
            var startResult = runner.TryStart(
                prepared.Definition,
                abilityInstance: this,
                in req,
                ctx,
                in policy);
            var failure = MobaSkillCastFailure.None;
            if (!startResult.Success)
            {
                failure = SkillResultFactory.PipelineStartFailure(in startResult);
                prepared.Runtimes.ForceTerminate(in ctx.RuntimeHandle, MobaSkillRuntimeEndReason.RollbackCleanup);
            }
#if UNITY_EDITOR
            else MobaLocalReloadObservation.CastStarted(_library, skillId);
#endif

            return MobaSkillCastResult.From(startResult.Success, startResult.FailReason, in ctx.RuntimeHandle, in failure);
        }

        private bool TryValidateCombatRules(
            int actorId,
            int skillId,
            out MobaSkillCastFailure failure,
            out string message)
        {
            failure = MobaSkillCastFailure.None;
            message = null;

            var result = CheckCombatRules(actorId, skillId);
            if (result.Passed) return true;

            message = result.Message;
            failure = new MobaSkillCastFailure(
                "CombatRules",
                "CastGate",
                $"combat.{result.Failure}",
                result.Message);
            return false;
        }

        public MobaCombatRuleResult CheckCombatRules(int actorId, int skillId, bool admission = true, float permissionAdvanceSeconds = 0f)
        {
            if (_services == null ||
                !_services.TryResolve<MobaCombatRulesService>(out var combatRules) ||
                combatRules == null)
            {
                return MobaCombatRuleResult.Pass;
            }

            if (!_services.TryResolve<MobaConfigDatabase>(out var configs) || configs == null ||
                !configs.TryGetSkill(skillId, out var skill) || skill == null)
                return combatRules.CanCastSkill(actorId, 0UL);

            // Admission rejects a blocked cast. An existing cast is paused by
            // its Continuous execution gate, not terminated by this lifetime
            // check. Keep death-casting permission/deadline checks below active.
            var mask = admission ? skill.ExecutionBlockedResultMask : 0UL;
            return combatRules.CanCastSkill(actorId, mask, skillId, admission, permissionAdvanceSeconds);
        }

        /// <summary>
        /// 查询按当前槽位的生效技能和默认施法策略启动新实例时，是否与已在途的施法冲突。
        /// 不创建、取消或推进施法；不检查冷却、战斗门禁、目标和资源，也不描述对已有实例的输入。
        /// </summary>
        public bool HasCastStartConflict(int actorId, int slot)
        {
            if (!_runnerRegistry.TryGetRunner(actorId, out var runner) || !runner.HasRunning ||
                !_loadout.TryGetSkillId(actorId, slot, out var skillId)) return false;

            var policy = _policyResolver.Resolve(skillId, _castPolicy);
            return runner.HasStartConflict(_services, skillId, slot, in policy);
        }

        public bool TryGetRunningBySlot(int actorId, int slot, out SkillPipelineRunner.RunningSnapshot snapshot)
        {
            return _runnerRegistry.TryGetLatestRunningBySlot(actorId, slot, out snapshot);
        }

        public bool TryGetRunningByInstanceId(int actorId, long instanceId, out SkillPipelineRunner.RunningSnapshot snapshot)
        {
            return _runnerRegistry.TryGetRunningByInstanceId(actorId, instanceId, out snapshot);
        }

        public bool TryGetLatestRunning(int actorId, out SkillPipelineRunner.RunningSnapshot snapshot)
        {
            // Preserve the runner's starting-cast visibility during synchronous
            // callbacks. Only auxiliary casts need the filtered fallback.
            if (!_runnerRegistry.TryGetLatestRunning(actorId, out snapshot)) return false;
            MobaConfigDatabase configs = null;
            _services?.TryResolve<MobaConfigDatabase>(out configs);
            if (configs == null || !configs.TryGetSkill(snapshot.SkillId, out var latestSkill) ||
                !configs.TryGetSkillFlow(latestSkill.CastFlowId, out var latestFlow) ||
                !latestFlow.PreserveCharacterCastContext) return true;
            var candidates = new System.Collections.Generic.List<SkillPipelineRunner.RunningSnapshot>();
            _runnerRegistry.FillRunningSnapshots(actorId, candidates);
            snapshot = default;
            var found = false;
            foreach (var candidate in candidates)
            {
                if (configs != null && configs.TryGetSkill(candidate.SkillId, out var skill) &&
                    configs.TryGetSkillFlow(skill.CastFlowId, out var flow) && flow.PreserveCharacterCastContext) continue;
                if (found && (candidate.StartFrame < snapshot.StartFrame ||
                    candidate.StartFrame == snapshot.StartFrame && candidate.InstanceId <= snapshot.InstanceId)) continue;
                found = true; snapshot = candidate;
            }
            return found;
        }

        public void CancelAll(int actorId)
        {
            if (_runnerRegistry.CancelAll(actorId))
                AdvanceActionInterruptEpoch(actorId);
        }

        private void AdvanceActionInterruptEpoch(int actorId)
        {
            if (actorId <= 0 || _services == null) return;
            if (!_services.TryResolve<MobaActorRegistry>(out var actors) || actors == null) return;
            if (!_services.TryResolve<MobaActionAckSnapshotService>(out var actionAcks) || actionAcks == null) return;

            var entityVersion = actors.GetEntityVersion(actorId);
            if (entityVersion > 0)
                actionAcks.AdvanceInterruptEpoch(actorId, entityVersion, _time.Frame.Value);
        }

        public void RemoveActor(int actorId)
        {
            _runnerRegistry.CancelAndRemove(actorId, MobaSkillRuntimeEndReason.OwnerRemoved);
            if (_services != null && _services.TryResolve<MobaSkillEconomyService>(out var economy) && economy != null)
            {
                economy.RemoveActor(actorId);
            }
            _preparation.RemoveActor(actorId);
        }

        public bool CancelBySlot(int actorId, int slot)
        {
            return _runnerRegistry.TryCancelBySlot(actorId, slot);
        }

        public void CancelBySkillId(int actorId, int skillId)
        {
            _runnerRegistry.CancelBySkillId(actorId, skillId);
        }

        public void Step(int actorId)
        {
            _runnerRegistry.Step(actorId);
        }

        public void FillRunningSnapshots(int actorId, List<SkillPipelineRunner.RunningSnapshot> buffer)
        {
            _runnerRegistry.FillRunningSnapshots(actorId, buffer);
        }

        public void FillEndedSnapshots(int actorId, List<SkillPipelineRunner.RunningSnapshot> buffer)
        {
            _runnerRegistry.FillEndedSnapshots(actorId, buffer);
        }

        public void Dispose()
        {
            _runnerRegistry.Dispose();
        }
    }
}
