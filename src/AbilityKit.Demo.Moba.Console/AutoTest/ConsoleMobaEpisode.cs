using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Moba.Console.Battle.Config;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using SyncMode = AbilityKit.Demo.Moba.Share.SyncMode;

namespace AbilityKit.Demo.Moba.Console.AutoTest;

/// <summary>
/// ???????????????????????? (0, 0) ??????
/// </summary>
public readonly record struct ConsoleMobaAction(ConsoleMobaMove? Move = null, ConsoleMobaSkillInput? Skill = null);

public readonly record struct ConsoleMobaMove(float X, float Z);

/// <summary>
/// ???????????????AimPosition?AimDirection ??????0 ????????
/// </summary>
public readonly record struct ConsoleMobaSkillInput(int Slot, SkillInputPhase Phase, int TargetActorId = 0,
    Vec3 AimPosition = default, Vec3 AimDirection = default);

public readonly record struct ConsoleMobaSkillObservation(int Slot, int SkillId, int Level, long RemainingCooldownMs,
    bool CombatGatePassed, string? CombatBlockReason)
{
    public bool CastStartConflict { get; init; }

    /// <summary>
    /// 观察帧按当前生效技能、Flow 和修饰器读取的施法准备射程；无法读取时为 null。
    /// </summary>
    public float? EffectiveCastRange { get; init; }
}

public sealed record ConsoleMobaSkillInputOutcome(int Slot, bool Handled, string? RejectionCode);

public sealed record ConsoleMobaActorObservation(int ActorId, Vec3 Position, float Hp, float MaxHp, float Mana,
    bool HasBrain, IReadOnlyList<ConsoleMobaSkillObservation> Skills);

/// <summary>
/// ???? 0 ??????????????????????????????????
/// </summary>
public sealed record ConsoleMobaObservation(int Seed, int Frame, ConsoleMobaActorObservation Player,
    ConsoleMobaActorObservation Opponent, bool Terminated, bool Truncated)
{
    public bool Done => Terminated || Truncated;
    public ConsoleMobaSkillInputOutcome? SkillInputOutcome { get; init; }
}

public sealed record ConsoleMobaRuleAiSample(int Episode, ConsoleMobaObservation Before, ConsoleMobaObservation After);

internal sealed class ConsoleMobaStepException(string code, string message, Exception? cause = null)
    : InvalidOperationException(message, cause)
{
    internal string Code { get; } = code;
}

/// <summary>
/// ???? .NET 1v1 ?????????????? AI ? Console ???????? Unity ???
/// ?? Reset ????????????????????
/// </summary>
public sealed class ConsoleMobaEpisode(Func<int, BattleStartConfig> createBattle, int maxSteps) : IDisposable
{
    private readonly Func<int, BattleStartConfig> _createBattle = createBattle ?? throw new ArgumentNullException(nameof(createBattle));
    private readonly int _maxSteps = maxSteps > 0 ? maxSteps : throw new ArgumentOutOfRangeException(nameof(maxSteps));
    private ConsoleBattleBootstrapper? _battle;
    private ConsoleMobaObservation? _current;
    private MobaInputCoordinator? _input;
    private SkillCastCoordinator? _cast;
    private IWorldFrameGuard? _frameGuard;
    private MobaActorRegistry? _actors;
    private IFrameTime? _clock;
    private PlayerId _player;
    private float _delta;
    private bool _disposed;
    internal ConsoleMobaEnemyMovementModel? EnemyMovementModel { get; init; }
    internal ConsoleMobaEnemyMovementTeacher? EnemyMovementTeacher { get; init; }
    internal ConsoleMobaEnemyMovementSample? LastEnemyMovementSample { get; private set; }

    /// <summary>
    /// ???????????????????????????????????????
    /// </summary>
    public ConsoleMobaObservation Reset(int seed)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var config = _createBattle(seed) ?? throw new InvalidOperationException("??????????????");
        if (config.TickRate <= 0 || config.SyncMode != SyncMode.Lockstep || config.Network != null ||
            config.EnableInputRecording || config.EnableInputReplay || config.EnableClientPrediction)
            throw new ArgumentException("???????????? Lockstep???????????????????", nameof(config));
        if (config.Players is not { Count: 2 } || config.Players.Any(player => player == null || string.IsNullOrWhiteSpace(player.PlayerId)) ||
            config.Players[0].TeamId == config.Players[1].TeamId || config.Players.Count(player => player.PlayerId == config.PlayerId) != 1)
            throw new ArgumentException("??????????????????????????", nameof(config));

        CloseBattle();
        config.RandomSeed = seed;
        _delta = 1f / config.TickRate;
        _player = new PlayerId(config.PlayerId);
        var opponentIndex = config.Players.FindIndex(player => player.PlayerId != config.PlayerId);
        if (EnemyMovementTeacher != null && (EnemyMovementModel != null ||
            config.Players[opponentIndex] is not { EnableBrainOnSpawn: true, BrainId: > 0 }))
            throw new ArgumentException("Teacher capture requires an enabled rule AI and cannot run with a model.", nameof(config));
        LastEnemyMovementSample = null;
        var inferenceEnabled = false;
        var movementModule = EnemyMovementModel == null && EnemyMovementTeacher == null ? null :
            ConsoleMobaEnemyMovementModel.ForOpponent(opponentIndex, () => inferenceEnabled, EnemyMovementModel, EnemyMovementTeacher);
        _battle = new ConsoleBattleBootstrapper(config,
            additionalModules: movementModule == null ? null : [movementModule], enableInteractiveInput: false);
        try
        {
            _battle.Initialize();
            _battle.Start();
            for (var frame = 0; frame < 8 && _battle.Context.EcsWorld == null; frame++) _battle.Tick(_delta);
            _battle.SetupBattle();
            if (_battle.Flow.CurrentPhase != "InMatch" || _battle.RuntimeServices is not { } services)
                throw new InvalidOperationException("Console ????????????");

            _input = services.Resolve<MobaInputCoordinator>();
            _cast = services.Resolve<SkillCastCoordinator>();
            services.TryResolve(out _frameGuard);
            _actors = services.Resolve<MobaActorRegistry>();
            _clock = services.Resolve<IFrameTime>();
            var players = services.Resolve<MobaPlayerActorMapService>();
            var opponent = new PlayerId(config.Players.Single(player => player.PlayerId != config.PlayerId).PlayerId);
            if (!players.TryGetActorId(_player, out var playerId) || !players.TryGetActorId(opponent, out var opponentId) ||
                !_actors.TryGet(playerId, out _) || !_actors.TryGet(opponentId, out _))
                throw new InvalidOperationException("1v1 ?????????????");

            _current = Observe(seed, 0, playerId, opponentId);
            inferenceEnabled = true;
            return _current;
        }
        catch
        {
            CloseBattle();
            throw;
        }
    }

    /// <summary>
    /// ???????????????????????????????????? AI ?????
    /// ????????????????????????????
    /// </summary>
    public ConsoleMobaObservation Step(ConsoleMobaAction action = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_battle == null || _current is not { Done: false } current)
            throw new InvalidOperationException("???????????????????? Reset?");
        if (current.Player.HasBrain && (action.Move.HasValue || action.Skill.HasValue))
            throw new InvalidOperationException("???????? AI ???????????");

        var frame = new FrameIndex(_battle.Context.LastFrame + 1);
        var commands = BuildCommands(action, frame);
        if (action.Skill is { } requested && !current.Player.Skills.Any(skill => skill.Slot == requested.Slot))
            throw new ArgumentException($"Unknown skill slot {requested.Slot}.", nameof(action));
        try
        {
            if (_frameGuard is { CanAdvance: false })
                throw new ConsoleMobaStepException("frame_not_completed", $"Console battle cannot advance to frame {frame.Value}.");
            var outcome = Submit(frame, commands, action.Skill);
            EnemyMovementTeacher?.BeginStep();
            try { _battle.Tick(_delta); }
            catch (Exception error)
            {
                throw new ConsoleMobaStepException("frame_not_completed", $"Console battle frame {frame.Value} failed.", error);
            }
            if (_battle.Context.LastFrame != frame.Value || _frameGuard is { CanCommit: false })
                throw new ConsoleMobaStepException("frame_not_completed", $"Console battle frame {frame.Value} did not commit.");

            var observation = Observe(current.Seed, current.Frame + 1, current.Player.ActorId, current.Opponent.ActorId)
                with { SkillInputOutcome = outcome };
            LastEnemyMovementSample = EnemyMovementTeacher != null && observation.Opponent.Hp > 0 &&
                _actors!.TryGet(observation.Opponent.ActorId, out var enemy) && enemy != null ?
                EnemyMovementTeacher.Complete(enemy) : null;
            return _current = observation;
        }
        catch
        {
            LastEnemyMovementSample = null;
            _current = null;
            throw;
        }
    }

    private ConsoleMobaSkillInputOutcome? Submit(FrameIndex frame, List<PlayerInputCommand> commands,
        ConsoleMobaSkillInput? skill)
    {
        if (commands.Count == 0) return null;

        ConsoleMobaSkillInputOutcome? outcome = null;
        string? unexpected = null;
        var observed = 0;
        var handled = 0;
        var result = _input!.TrySubmitWithCommandResults(frame, commands, (ordinal, command) =>
        {
            observed++;
            if (command.Succeeded) handled++;
            var isSkill = skill.HasValue && commands[ordinal].OpCode == MobaOpCodes.Input.SkillInput;
            if (isSkill && (command.Succeeded || IsGameplayRejection(command)))
                outcome = new ConsoleMobaSkillInputOutcome(skill!.Value.Slot, command.Succeeded, command.SkillFailure.Code);
            else if (!command.Succeeded)
                unexpected = isSkill && command.SkillFailure.Code is not null
                    ? $"{command} SkillFailure(Source={command.SkillFailure.Source}, Stage={command.SkillFailure.Stage}, " +
                      $"Code={command.SkillFailure.Code}, Message={command.SkillFailure.Message})"
                    : command.ToString();
        });
        if (!result.Succeeded || result.AcceptedCount != commands.Count || result.HandledCount != handled ||
            observed != commands.Count || unexpected != null || (skill.HasValue && outcome == null))
            throw new ConsoleMobaStepException("input_dispatch_failed", $"Console input dispatch failed: {result}. {unexpected}");
        return outcome;
    }

    private static bool IsGameplayRejection(MobaInputCommandResult command) =>
        command.FailureCode == MobaInputCommandFailureCode.SkillRejected &&
        (command.SkillFailure.Source, command.SkillFailure.Code) is
            ("CombatRules", "combat.Dead" or "combat.Disabled" or "combat.Silenced" or "combat.Stunned") or
            ("Preparation", "skill.cast.basicAttackCoolingDown" or "skill.cast.aimOutsideStateCone" or
                "skill.cast.noEligibleTarget") or
            ("StartReject", "skill.start.alreadyRunning") or
            ("Input", "skill.input.noRunningForHold" or "skill.input.noRunningForCancel");

    /// <summary>
    /// ??????????????? AI ????????????????? AI ????????
    /// </summary>
    public static IEnumerable<ConsoleMobaRuleAiSample> SampleRuleAi(Func<int, BattleStartConfig> createBattle,
        IEnumerable<int> seeds, int maxSteps)
    {
        ArgumentNullException.ThrowIfNull(seeds);
        using var episode = new ConsoleMobaEpisode(createBattle, maxSteps);
        var episodeIndex = 0;
        foreach (var seed in seeds)
        {
            var before = episode.Reset(seed);
            if (!before.Player.HasBrain && !before.Opponent.HasBrain)
                throw new InvalidOperationException("?? AI ????????????? Brain?");
            while (!before.Done)
            {
                var after = episode.Step();
                yield return new ConsoleMobaRuleAiSample(episodeIndex, before, after);
                before = after;
            }
            episodeIndex++;
        }
    }

    private List<PlayerInputCommand> BuildCommands(ConsoleMobaAction action, FrameIndex frame)
    {
        var commands = new List<PlayerInputCommand>(2);
        if (action.Move is { } move)
        {
            if (!float.IsFinite(move.X) || !float.IsFinite(move.Z) || MathF.Abs(move.X) > 1 || MathF.Abs(move.Z) > 1)
                throw new ArgumentOutOfRangeException(nameof(action), "?????? [-1, 1] ??");
            commands.Add(new PlayerInputCommand(frame, _player, MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(move.X, move.Z)));
        }
        if (action.Skill is { } skill)
        {
            if (skill.Slot <= 0 || !Enum.IsDefined(skill.Phase) || skill.TargetActorId < 0 ||
                !IsFinite(skill.AimPosition) || !IsFinite(skill.AimDirection))
                throw new ArgumentOutOfRangeException(nameof(action), "????????????????");
            var input = new SkillInputEvent(skill.Slot, skill.Phase, targetActorId: skill.TargetActorId,
                aimPos: skill.AimPosition, aimDir: skill.AimDirection);
            commands.Add(new PlayerInputCommand(frame, _player, MobaOpCodes.Input.SkillInput, SkillInputCodec.Serialize(in input)));
        }
        return commands;
    }

    private static bool IsFinite(Vec3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private ConsoleMobaObservation Observe(int seed, int frame, int playerId, int opponentId)
    {
        var now = MobaSkillRuntimeAccess.GetCurrentTimeMs(_clock);
        var player = ObserveActor(playerId, _current?.Player);
        var opponent = ObserveActor(opponentId, _current?.Opponent);
        var terminated = player.Hp <= 0 || opponent.Hp <= 0;
        return new ConsoleMobaObservation(seed, frame, player, opponent, terminated, !terminated && frame >= _maxSteps);

        ConsoleMobaActorObservation ObserveActor(int actorId, ConsoleMobaActorObservation? previous)
        {
            if (!_actors!.TryGet(actorId, out var actor))
                return new ConsoleMobaActorObservation(actorId, previous?.Position ?? default, 0, previous?.MaxHp ?? 0,
                    0, false, Array.Empty<ConsoleMobaSkillObservation>());

            var attrs = new MobaAttrs(actor);
            var skills = new List<ConsoleMobaSkillObservation>();
            if (actor.hasSkillLoadout && actor.skillLoadout.ActiveSkills is { } active)
                for (var index = 0; index < active.Length; index++)
                    if (active[index] is { SkillId: > 0 } skill)
                    {
                        var slot = index + 1;
                        var gate = _cast!.CheckCombatRules(actorId, skill.SkillId);
                        var hasRange = MobaSkillRuntimeAccess.TryReadCastRange(_battle!.RuntimeServices, actor, slot,
                            out _, out _, out var range);
                        skills.Add(new ConsoleMobaSkillObservation(slot, skill.SkillId, skill.Level,
                            Math.Max(0, skill.CooldownEndTimeMs - now), gate.Passed, gate.Message)
                        {
                            CastStartConflict = _cast.HasCastStartConflict(actorId, slot),
                            EffectiveCastRange = hasRange && float.IsFinite(range) ? range : null
                        });
                    }
            return new ConsoleMobaActorObservation(actorId, actor.transform.Value.Position, attrs.Hp, attrs.MaxHp,
                attrs.Mana, actor.hasActorBrain, skills.AsReadOnly());
        }
    }

    private void CloseBattle()
    {
        _current = null;
        _input = null;
        _cast = null;
        _frameGuard = null;
        _actors = null;
        _clock = null;
        var battle = _battle;
        _battle = null;
        battle?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CloseBattle();
    }
}
