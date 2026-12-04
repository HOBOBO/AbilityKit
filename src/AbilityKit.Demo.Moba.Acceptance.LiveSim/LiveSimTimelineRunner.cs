using System;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Console;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.LogicWorld;
using AbilityKit.Game.Test.UnitTest;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Game.Battle.Testing;
using AbilityKit.Scenario;
using AbilityKit.Deterministic;

namespace AbilityKit.Demo.Moba.Acceptance.LiveSim;

/// <summary>
/// acceptance timeline 的 dotnet 执行：按 atMs 排序推进 sim 时钟；wait/tick → tick；环境动词 → <see cref="LiveSimSetupActionExecutor"/>；
/// 技能动词（press/release/hold/cancel/cast_skill/skill_input）→ 富 <c>SkillInputEvent</c> → <c>PlayerInputCommand</c> →
/// <c>IMobaInputCoordinator.TrySubmit</c>。断言失败抛 <see cref="InvalidOperationException"/>。
/// </summary>
public sealed class LiveSimTimelineRunner
{
    private readonly ConsoleBattleBootstrapper _bootstrapper;
    private readonly LiveSimSetupActionExecutor _setup;

    public LiveSimTimelineRunner(ConsoleBattleBootstrapper bootstrapper, LiveSimSetupActionExecutor setup)
    {
        _bootstrapper = bootstrapper ?? throw new ArgumentNullException(nameof(bootstrapper));
        _setup = setup ?? throw new ArgumentNullException(nameof(setup));
    }

    /// <summary>按 atMs 排序，推进 sim 时钟到每个 step 的时间点再执行。</summary>
    public double Run(
        MobaAcceptanceTimelineStepExpectation[] timeline,
        int maxDurationMs = int.MaxValue)
    {
        if (timeline == null || timeline.Length == 0) return 0d;

        var steps = timeline.Where(s => s != null).OrderBy(s => Math.Max(0, s.atMs)).ToArray();
        var cursorMs = 0d;
        foreach (var step in steps)
        {
            var atMs = Math.Max(0, step.atMs);
            if (atMs > cursorMs) cursorMs += _setup.TickMilliseconds(atMs - cursorMs);
            EnsureWithinTimeout(cursorMs, maxDurationMs);
            cursorMs += ExecuteStep(step);
            EnsureWithinTimeout(cursorMs, maxDurationMs);
        }
        return cursorMs;
    }

    internal double ExecuteStep(MobaAcceptanceTimelineStepExpectation step)
    {
        if (LiveSimSetupActionExecutor.IsWaitAction(step.action))
        {
            return _setup.TickMilliseconds(step.durationMs);
        }

        if (step.action == "move_to" || step.action == "set_attr" &&
            Enum.TryParse(step.property, true, out MobaGmResource _))
        {
            if (!_setup.TryGetPlayerId(step.actorAlias, out var gmPlayer))
                throw new InvalidOperationException("Runtime GM requires a player-bound actor: " + step.actorAlias);
            if (step.action == "move_to")
            {
                var position = step.position ?? throw new InvalidOperationException("GM position is missing.");
                SubmitPlayerInput(gmPlayer, MobaOpCodes.Input.DebugSetPosition,
                    MobaGmInputCodec.SerializePosition(position.x, position.y, position.z), "move_to");
            }
            else
                SubmitPlayerInput(gmPlayer, MobaOpCodes.Input.DebugSetResource,
                    MobaGmInputCodec.SerializeResource(Enum.Parse<MobaGmResource>(step.property, true),
                        Fixed64.FromDouble(step.value).RawValue), "set_resource");
            _setup.Tick(1);
            return _setup.FixedDelta * 1000d;
        }

        if (LiveSimSetupActionExecutor.IsEnvironmentCommand(step.action))
        {
            _setup.Execute(ConvertTimelineStepToSetupAction(step));
            return 0d;
        }

        if (string.Equals(step.action, "move_direction", StringComparison.OrdinalIgnoreCase))
        {
            if (step.direction == null || !_setup.TryGetPlayerId(step.actorAlias, out var playerId))
                throw new InvalidOperationException($"Scenario move_direction requires a bound actor and direction. actorAlias={step.actorAlias}");
            SubmitPlayerInput(playerId, MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(step.direction.x, step.direction.z),
                $"timeline action={step.action} atMs={step.atMs} actorAlias={step.actorAlias}");
            _setup.Tick(1);
            return _setup.FixedDelta * 1000d;
        }

        if (IsSkillAction(step.action))
        {
            SubmitSkillInputAndGetResult(
                ResolveActorAlias(step.actorAlias), step.slot, ResolveSkillInputPhase(step.action),
                step.targetAlias, step.targetActorId, step.position, step.direction,
                $"timeline action={step.action} atMs={Math.Max(0, step.atMs)}");
            // 输入提交给 Frame+1，先走一帧让 runtime 消费命令。
            _setup.Tick(1);
            return _setup.FixedDelta * 1000d;
        }

        throw new InvalidOperationException($"Unsupported timeline action: {step.action}");
    }

    private static void EnsureWithinTimeout(double atMs, int maxDurationMs)
    {
        if (atMs > maxDurationMs + 1e-6d)
            throw new TimeoutException(
                $"BattleScenario simulation exceeded maxDurationMs={maxDurationMs} at t={atMs:F3}ms.");
    }

    /// <summary>
    /// 使用预览与联机共用的固定帧计划提交 GM 场景；不直接执行布置 setter。
    /// </summary>
    public double RunScenarioInputs(TestScenario scenario)
    {
        var plan = MobaBattleScenarioFrameInputs.CompileTimeline(scenario, out var end);
        var targets = scenario.Actors.ToDictionary(actor => actor.Alias, actor =>
            _setup.TryGetActorId(actor.Alias, out var id) ? id : throw new InvalidOperationException("Missing actor: " + actor.Alias));
        var elapsed = 0;
        foreach (var pair in plan)
        {
            _setup.Tick(pair.Key - 1 - elapsed);
            if (!_setup.TryGetPlayerId(pair.Value.ActorAlias, out var player))
                throw new InvalidOperationException("Scenario input requires a player-bound actor: " + pair.Value.ActorAlias);
            var input = pair.Value.CreateInput(player, targets, _bootstrapper.Context.LastFrame + 1);
            SubmitPlayerInput(player, input.OpCode, input.Payload, pair.Value.Action);
            _setup.Tick(1);
            elapsed = pair.Key;
        }
        _setup.Tick(end - elapsed);
        return end * _setup.FixedDelta * 1000d;
    }

    private void SubmitSkillInputAndGetResult(
        string actorAlias, int slot, SkillInputPhase phase, string targetAlias, int targetActorId,
        MobaAcceptanceVector3Expectation position, MobaAcceptanceVector3Expectation direction, string context)
    {
        if (!_setup.TryGetPlayerId(actorAlias, out var playerId))
        {
            playerId = new PlayerId(LiveSimSetupActionExecutor.DefaultLocalPlayerId);
        }

        var resolvedTargetActorId = targetActorId;
        if (resolvedTargetActorId <= 0 && !string.IsNullOrEmpty(targetAlias))
        {
            if (!_setup.TryGetActorId(targetAlias, out resolvedTargetActorId))
                throw new InvalidOperationException($"Target actor alias missing: {targetAlias}");
        }

        // press-aim 归一化：纯方向 press 归一为无 aim。
        var ignorePressAim = phase == SkillInputPhase.Press
                             && resolvedTargetActorId <= 0
                             && IsZeroVector(position)
                             && !IsZeroVector(direction);
        var aimPos = ignorePressAim ? default : ToVec3(position);
        var aimDir = ignorePressAim ? default : ToVec3(direction);
        var skillInput = new SkillInputEvent(slot: slot, phase: phase, targetActorId: resolvedTargetActorId, aimPos: in aimPos, aimDir: in aimDir);
        SubmitPlayerInput(playerId, MobaOpCodes.Input.SkillInput, SkillInputCodec.Serialize(in skillInput),
            $"{context}, actorAlias={actorAlias}, slot={slot}, phase={phase}");
    }

    private void SubmitPlayerInput(PlayerId playerId, int opCode, byte[] payload, string context)
    {
        var services = _bootstrapper.RuntimeServices
            ?? throw new InvalidOperationException("RuntimeServices unavailable.");
        if (!services.TryResolve<IMobaInputCoordinator>(out var input) || input == null)
            throw new InvalidOperationException("IMobaInputCoordinator must be resolvable from the console world.");

        var castFrame = new FrameIndex(_bootstrapper.Context.LastFrame + 1);
        var command = new PlayerInputCommand(castFrame, playerId, opCode, payload);
        var result = input.TrySubmit(castFrame, new[] { command });

        if (!result.Succeeded)
            throw new InvalidOperationException($"Scenario input rejected. {context}, frame={castFrame.Value}, result={result}");
        if (result.HandledCount <= 0)
            throw new InvalidOperationException($"Scenario input not handled. {context}, result={result}");
    }

    private static string ResolveActorAlias(string actorAlias)
        => string.IsNullOrEmpty(actorAlias) ? LiveSimSetupActionExecutor.DefaultLocalPlayerId : actorAlias;

    internal static bool IsSkillAction(string action)
    {
        return string.IsNullOrEmpty(action)
               || string.Equals(action, "cast_skill", StringComparison.OrdinalIgnoreCase)
               || string.Equals(action, "skill_input", StringComparison.OrdinalIgnoreCase)
               || string.Equals(action, "press", StringComparison.OrdinalIgnoreCase)
               || string.Equals(action, "release", StringComparison.OrdinalIgnoreCase)
               || string.Equals(action, "hold", StringComparison.OrdinalIgnoreCase)
               || string.Equals(action, "cancel", StringComparison.OrdinalIgnoreCase);
    }

    private static SkillInputPhase ResolveSkillInputPhase(string action)
    {
        return Normalize(action) switch
        {
            "hold" => SkillInputPhase.Hold,
            "release" => SkillInputPhase.Release,
            "cancel" => SkillInputPhase.Cancel,
            _ => SkillInputPhase.Press,
        };
    }

    private static string Normalize(string action) => string.IsNullOrEmpty(action) ? string.Empty : action.Trim().ToLowerInvariant();

    private static Vec3 ToVec3(MobaAcceptanceVector3Expectation value)
        => value == null ? Vec3.Zero : new Vec3(value.x, value.y, value.z);

    private static bool IsZeroVector(MobaAcceptanceVector3Expectation value)
        => value == null
           || (Math.Abs(value.x) <= float.Epsilon && Math.Abs(value.y) <= float.Epsilon && Math.Abs(value.z) <= float.Epsilon);

    private static MobaAcceptanceSetupActionExpectation ConvertTimelineStepToSetupAction(MobaAcceptanceTimelineStepExpectation step)
        => new()
        {
            action = step.action,
            actorAlias = step.actorAlias,
            targetAlias = step.targetAlias,
            playerId = step.playerId,
            slot = step.slot,
            skillId = step.skillId,
            targetActorId = step.targetActorId,
            durationMs = step.durationMs,
            property = step.property,
            value = step.value,
            intValue = step.intValue,
            position = step.position,
            direction = step.direction,
            payload = step.payload,
            note = step.note,
        };
}
