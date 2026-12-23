#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Common.Rooms;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using PresentationCueDomain = AbilityKit.Demo.Moba.Share.PresentationCueDomain;
using PresentationCueSnapshotKind = AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Worlds.Blueprints;
using AbilityKit.Game.Battle.Testing;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Battle.Hud;
using AbilityKit.Network.Runtime.Conditioning;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.CreateWorld;
using AbilityKit.Protocol.Moba.StateSync;
using Newtonsoft.Json;
using UnityEngine;

namespace AbilityKit.Game.Test.UnitTest
{
    public static partial class MobaMultiplayerHeadlessClientCommand
    {
        private static StateSyncPredictionProbe? _stateSyncPrediction;
        private static BattleStartConfig? _stateSyncConfigured;

        private static MobaFiniteExecutionScenarioRecipe StateSyncRecipe(string name, bool movement) => name switch
        {
            "pipeline-only" => new MobaFiniteExecutionScenarioRecipe(buff: false, recoveryVersion: movement ? 4 : 3),
            "buff-only" => new MobaFiniteExecutionScenarioRecipe(pipeline: false, recoveryVersion: movement ? 4 : 3),
            "pipeline-buff" => new MobaFiniteExecutionScenarioRecipe(recoveryVersion: movement ? 4 : 3),
            "pipeline-buff-motion" => new MobaFiniteExecutionScenarioRecipe(motion: true, recoveryVersion: movement ? 4 : 3),
            _ => throw new ArgumentException("Unknown finite StateSync recipe: " + name)
        };

        private static void ConfigureStateSyncPrediction(GameEntry entry)
        {
            var config = entry.BattleStartConfig;
            if (ReferenceEquals(_stateSyncConfigured, config)) return;
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("StateSync HUD acceptance requires graphics batchmode.");
            /*
             * 独立验收进程保留全部日志正文及错误、异常堆栈。
             * 每次冷建都会重复记录配置诊断，普通日志和警告的堆栈不参与验收。
             */
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
            Application.SetStackTraceLogType(LogType.Warning, StackTraceLogType.None);
            /*
             * 两个图形 batchmode 使用明确的渲染条件，避免无上限空转争抢资源。
             * 这只约束验收进程渲染，不修改世界固定步、预测预算或网络延迟。
             */
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            config.UseStateSyncSkillRecovery = true;
            config.UseStateSyncInputBatch = _options!.StateSyncMovement;
            BattleSessionFeature.TraceHeadlessStateSyncDispatch = _options.TraceStateSyncDispatch || _options.IsolateRepeatedCandidateValidation;
            config.EnableGmTools = true;
            /* 本地 Orleans 使用当前协议目录，克隆宿主资产后覆盖，避免写回共享配置。 */
            var selection = entry.Get<LobbyBattleEntrySelection>();
            var preset = selection.Preset != null ? selection.Preset : config.Preset;
            var gateway = preset != null ? preset.GatewaySO : config.GatewaySO;
            var runtimeGateway = UnityEngine.Object.Instantiate(gateway);
            runtimeGateway.TimeSyncOpCode = AbilityKit.Protocol.Moba.GatewayTimeSync.OpCodes.TimeSync;
            if (preset != null)
            {
                config.Preset = UnityEngine.Object.Instantiate(preset);
                config.Preset.GatewaySO = runtimeGateway;
            }
            else config.GatewaySO = runtimeGateway;
            selection.SelectRemote(config, config.Preset);
            config.AdditionalWorldModules = new IWorldModule[] { new StateSyncSpawnModule(), StateSyncRecipe(_options!.StateSyncRecipe, _options.StateSyncMovement) };
            _stateSyncConfigured = config;
        }

        private static MultiplayerLoadoutSpec StateSyncLoadout(ClientRole role) => role == ClientRole.Owner
            ? new MultiplayerLoadoutSpec(3003, 1, 101, 1, 3003, 30030101,
                new[] { 30030201, 30030301, 30030401, 30030501 })
            : new MultiplayerLoadoutSpec(1001, 2, 202, 1, 1001, 10010001,
                new[] { 10010101, 10010201, 10010301 });

        /// <summary>
        /// 与本地 smoke 场景相同的初始化数据覆盖；不修改地图资产或运行中的角色。
        /// </summary>
        private sealed class StateSyncSpawnModule : IWorldModule
        {
            public void Configure(WorldContainerBuilder builder)
            {
                using var metadata = builder.Build();
                var original = metadata.GetDescriptor(typeof(WorldInitData)) ?? throw new InvalidOperationException("Missing formal room startup data.");
                builder.Register<WorldInitData>(WorldLifetime.Singleton, services =>
                {
                    var init = (WorldInitData)original.Factory(services);
                    if (!MobaCreateWorldInitCodec.TryDeserialize(init.Payload, out var payload)) throw new InvalidOperationException("Invalid room startup data.");
                    var players = payload.Spec.Players.Select(player => new MobaPlayerLoadout(player.PlayerId, player.TeamId,
                        player.HeroId, player.AttributeTemplateId, player.Level, player.BasicAttackSkillId, player.SkillIds,
                        player.SpawnIndex, hasSpawnPosition: 1, spawnX: 100, spawnY: 0,
                        spawnZ: player.SpawnIndex == 101 ? 100 : player.SpawnIndex == 202 ? 106 :
                            throw new InvalidOperationException("Unexpected scenario spawn identity."), enableBrainOnSpawn: false)).ToArray();
                    var spec = new MobaCreateWorldSpec(payload.Spec.MatchId, payload.Spec.MapId, 12345,
                        payload.Spec.TickRate, payload.Spec.InputDelayFrames, players, payload.Spec.GameplayId);
                    var updated = new MobaCreateWorldInitPayload(payload.LocalPlayerId, in spec, payload.OpCode, payload.Payload);
                    return new WorldInitData(init.OpCode, MobaCreateWorldInitCodec.Serialize(in updated));
                });
            }
        }

        /// <summary>
        /// 独立 Unity 客户端经正式房间和 HUD 输入驱动有限配方；只观察提交结果，
        /// 不注入快照、终结证明、候选输入或时钟，不修改运行中的玩法配置。
        /// </summary>
        private sealed class StateSyncPredictionProbe : IDisposable
        {
            private readonly BattleContext _context;
            private readonly ClientOptions _options;
            private readonly BattleSessionFeature _feature;
            private readonly AuthoritativeStateRecoveryRuntime _recovery;
            private readonly DateTime _started = DateTime.UtcNow;
            private readonly LocalCandidateConfigDescriptionReuse _configDescriptions;
            private readonly bool _compileConfigWriters;
            private LocalStateSyncCandidateBootstrap? _bootstrap;
            private readonly AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages.LocalCandidateTriggerDocumentReuse _triggerDocuments = new();
            private LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>? _session;
            private long _snapshot;
            private long _observedPublication;
            private int _worldNumber, _casts, _published, _active, _pendingReplay, _localHud, _remoteHud;
            private bool _firstCandidateValidated;
            private int _isolatedCandidates;
            private int _predictedBeforeConfirmation;
            private int _movePulses, _rebasedMoves, _rebasedStops;
            private LocalStateSyncPredictionClock.ShadowRoundTrip? _shadowRtt;
            private long _moveStartSequence, _lastMoveSequence;
            private bool _moving;
            private bool _reversed;
            private DateTime _turnAt;
            private int _trackedActor;
            private int _stopFrame;
            private float? _startX;
            private float _maxDisplacement;
            private int _predictedHud, _motionPose, _expiredHud;
            private int _sampledFrame = -1;
            private readonly System.Collections.Generic.Dictionary<string, int> _clockSamples = new();
            private readonly System.Collections.Generic.List<(object Creation, CandidateCreationDiagnostics Services)> _creationReports = new();
            private readonly System.Collections.Generic.List<object> _candidateTakes = new();
            private int _probePass;
            private object? _sampledReplay;
            private string _updateStamp = string.Empty;
            private DateTime _nextCast;
            private string _networkRevision = string.Empty;
            private int _networkReadDenials;

            internal StateSyncPredictionProbe(BattleContext context, ClientOptions options)
            {
                _context = context; _options = options;
                _compileConfigWriters = options.StateSyncMovement && options.TraceStateSyncDispatch &&
                    !options.IsolateRepeatedCandidateValidation &&
                    Environment.GetEnvironmentVariable("ABILITYKIT_MOBA_COMPILE_CONFIG_WRITERS") == "1";
                _configDescriptions = new LocalCandidateConfigDescriptionReuse(
                    LocalCandidateConfigDescriptionReuse.MaxEntries, LocalCandidateConfigDescriptionReuse.MaxPayloadBytes,
                    reuseParsedValues: true, compileWriters: _compileConfigWriters);
                if (!context.Plan.UsesStateSyncAuthority || !context.Plan.Gateway.UseStateSyncSkillRecovery)
                    throw new InvalidOperationException("The formal room did not enable scoped StateSync skill recovery.");
                _feature = AbilityKit.Game.Flow.Battle.Replay.BattleReplayControlProvider.Current as BattleSessionFeature ??
                    throw new InvalidOperationException("No current formal battle session.");
                _recovery = _feature.HostedStateSyncRecovery;
                if (options.StateSyncMovement && options.TraceStateSyncDispatch) _recovery.BeginMoveTrace = BeginMoveTrace;
                _recovery.ExperimentStartLast = options.StateSyncMovement && options.ExperimentStartLast;
            }

            internal bool Tick()
            {
                _probePass++;
                FlushRoundTrips();
                FlushCandidateDiagnostics();
                PollNetwork();
                /*
                 * EditorApplication.update 可能在同一渲染帧内运行多次。
                 * 表现证据每个实际帧只采一次，避免空转次数被记为独立样本。
                 */
                if (_sampledFrame == Time.frameCount) return false;
                _sampledFrame = Time.frameCount;
                if (_session != null && _recovery.HostedBattleCast is { } replacement &&
                    !ReferenceEquals(_session, replacement))
                {
                    replacement.MeasureRecovery = true;
                    replacement.DeferNetworkCandidate = _session.DeferNetworkCandidate;
                    _session = replacement;
                    _observedPublication = 0;
                    if (_options.StateSyncMovement)
                    {
                        _session.UsageTrace = new();
                        _shadowRtt = new LocalStateSyncPredictionClock.ShadowRoundTrip();
                    }
                }
                if (_session == null)
                {
                    if (!_recovery.TryGetNetworkCastScope(out var scope)) return false;
                    var bootstrap = new LocalStateSyncCandidateBootstrap(CreateCandidate);
                    try
                    {
                        var settings = bootstrap.Settings;
                        if (_options.IsolateRepeatedCandidateValidation && settings.Version != 4)
                            throw new InvalidOperationException("Candidate validation isolation requires recovery v4.");
                        _session = _feature.AttachHostedNetworkHudBattleCast(in scope, () => TakeCandidate(bootstrap),
                            settings.Fingerprint, 2, 3, settings.Version, settings.Mask, _options.StateSyncMovement, 2d / 30);
                        _bootstrap = bootstrap;
                    }
                    catch
                    {
                        bootstrap.Dispose();
                        throw;
                    }
                    _session.MeasureRecovery = true;
                    if (_options.ExperimentPausedHolds) _session.EnablePausedHoldExperiment();
                    if (_options.StateSyncMovement)
                    {
                        _session.UsageTrace = new();
                        _shadowRtt = new LocalStateSyncPredictionClock.ShadowRoundTrip();
                    }
                    _session.DeferNetworkCandidate = _options.IsolateRepeatedCandidateValidation &&
                        Environment.GetEnvironmentVariable("ABILITYKIT_MOBA_DEFER_CANDIDATE") == "1";
                    _nextCast = DateTime.UtcNow.AddSeconds(2);
                }
                var session = _session;
                var timing = _recovery.CommittedTiming;
                var clock = _recovery.NetworkPredictionClock;
                var sampledInput = _recovery.NetworkPredictionInput;
                var clockReason = clock.HasValue ? clock.Value.Reason.ToString() : "Unbound";
                _clockSamples.TryGetValue(clockReason, out var clockSamples);
                _clockSamples[clockReason] = clockSamples + 1;
                /*
                 * 输入预测与重演可发生在两个快照之间。逐 Update 读取真实会话，
                 * 重演列表按发布实例去重；不以采样次数冒充独立恢复次数。
                 */
                var current = session.Observation;
                if (session.HasPrediction && session.PublishedRevision > _observedPublication)
                {
                    _observedPublication = session.PublishedRevision;
                    _published++;
                    if (current.RunnerCount + current.BuffCount + current.MotionCount > 0) _active++;
                }
                var replay = session.LastReplay;
                var newReplay = !ReferenceEquals(_sampledReplay, replay);
                if (newReplay)
                {
                    _sampledReplay = replay;
                    if (session.HasPrediction && replay.Any(step => step.Commands.Count > 0)) _pendingReplay++;
                    if (_options.StateSyncMovement && session.HasPrediction)
                    {
                        foreach (var step in replay)
                        foreach (var command in step.Commands)
                        {
                            if (command.Move is not { } move || command.Tick == step.Tick) continue;
                            if (command.Tick > session.AuthorityTick || step.Tick <= session.AuthorityTick ||
                                command.Sequence <= session.TerminalThrough || step.Rejection != null)
                                throw new InvalidOperationException("Invalid movement replay boundary.");
                            if (move.MoveX == 0 && move.MoveZ == 0) _rebasedStops++;
                            else _rebasedMoves++;
                            File.AppendAllText(_options.ResultPath + ".movement.jsonl", JsonConvert.SerializeObject(new {
                                command.Sequence, originalTick = command.Tick, executionTick = step.Tick,
                                session.AuthorityTick, session.TerminalThrough, move.MoveX, move.MoveZ,
                                x = step.State.Position.X, z = step.State.Position.Z
                            }) + Environment.NewLine);
                        }
                    }
                }
                var pendingActivity = session.HasPrediction && session.PendingCount > 0 &&
                    current.RunnerCount + current.BuffCount + current.MotionCount > 0;
                if (pendingActivity) _predictedBeforeConfirmation++;
                var icons = UnityEngine.Object.FindObjectsOfType<BattleHudBuffIconView>()
                    .Where(icon => icon.gameObject.activeInHierarchy && icon.IsActive).ToArray();
                if (icons.GroupBy(icon => (icon.transform.parent, icon.TargetActorId, icon.InstanceKey)).Any(group => group.Count() > 1))
                    throw new InvalidOperationException("Duplicate active Buff HUD instance.");
                var localIcons = icons.Count(icon => icon.TargetActorId == _context.LocalActorId);
                var remoteIcons = icons.Length - localIcons;
                _localHud = Math.Max(_localHud, localIcons);
                _remoteHud = Math.Max(_remoteHud, remoteIcons);
                if (pendingActivity && localIcons > 0) _predictedHud++;
                var poseMatches = session.HasPrediction && TryGetViewPosition(_context, session.Scope.ActorId, out var pose) &&
                    Vector3.Distance(pose, new Vector3(current.Position.X, current.Position.Y, current.Position.Z)) < 0.02f;
                if (poseMatches && current.MotionCount > 0) _motionPose++;
                var authorityCues = _recovery.CommittedCueBaseline;
                if (authorityCues != null && icons.Length == 0 && _localHud + _remoteHud > 0 && current.BuffCount == 0 &&
                    !MobaPresentationCueSnapshotCodec.Deserialize(authorityCues).Any(entry =>
                        entry.Domain == (int)PresentationCueDomain.Buff &&
                        entry.SnapshotKind == (int)PresentationCueSnapshotKind.ActiveBaseline)) _expiredHud++;
                var budget = _recovery.NetworkPredictionBudget;
                if (budget.HasValue) _shadowRtt?.Observe(budget.Value);
                var updateStamp = $"{budget?.RoundTripSample}/{session.ClockTick}/{session.AuthorityTick}/{session.PendingCount}/{session.TerminalThrough}/" +
                    $"{session.HasPrediction}/{current.RunnerCount}/{current.BuffCount}/{current.MotionCount}/" +
                    $"{clockReason}/{localIcons}/{remoteIcons}/{poseMatches}/{replay.Sum(step => step.Commands.Count)}/{_networkRevision}";
                if (_updateStamp != updateStamp)
                {
                    _updateStamp = updateStamp;
                    File.AppendAllText(_options.ResultPath + ".updates.jsonl", JsonConvert.SerializeObject(new {
                        session.ClockTick, session.AuthorityTick, session.HasPrediction, session.PendingCount, session.PublishedRevision,
                        session.LastInputSequence, session.TerminalThrough, pendingActivity,
                        current.RunnerCount, current.BuffCount, current.MotionCount,
                        frame = _sampledFrame, elapsedSeconds = (DateTime.UtcNow - _started).TotalSeconds,
                        clockReason, clockTarget = clock?.TargetTick, clockSteps = clock?.Steps,
                        consumedInput = sampledInput.HasValue ? new {
                            sampledInput.Value.Tick, sampledInput.Value.Sequence, sampledInput.Value.Count,
                            sampledInput.Value.AuthorityOnly, sampledInput.Value.HadPrediction, sampledInput.Value.CommandBarrier,
                            clockReason = sampledInput.Value.Clock.Reason.ToString(),
                            clockTarget = sampledInput.Value.Clock.TargetTick, clockSteps = sampledInput.Value.Clock.Steps,
                            budget = BudgetReport(sampledInput.Value.Budget)
                        } : null,
                        budget = BudgetReport(budget),
                        poseMatches, localHud = localIcons, remoteHud = remoteIcons,
                        replayCommands = replay.Sum(step => step.Commands.Count), revision = _networkRevision
                    }) + Environment.NewLine);
                }
                if (timing.HasValue && timing.Value.SnapshotId != _snapshot)
                {
                    _snapshot = timing.Value.SnapshotId;
                    var observation = session.Observation;
                    var recoveryTiming = session.LastRecoveryTiming;
                    var restoreTiming = session.LastRestoreTiming;
                    var networkTiming = _recovery.NetworkPredictionRecovery;
                    var proof = _recovery.CommittedSkillRecovery;
                    _localHud = Math.Max(_localHud, icons.Count(icon => icon.gameObject.activeInHierarchy && icon.TargetActorId == _context.LocalActorId));
                    _remoteHud = Math.Max(_remoteHud, icons.Count(icon => icon.gameObject.activeInHierarchy && icon.TargetActorId != _context.LocalActorId));
                    File.AppendAllText(_options.ResultPath + ".recovery.jsonl", JsonConvert.SerializeObject(new {
                        tick = timing.Value.Tick, snapshot = _snapshot, player = session.Scope.PlayerId,
                        inputGeneration = session.Scope.InputGeneration, stream = session.Scope.Stream,
                        session.ClockTick, session.AuthorityTick, session.HasPrediction, session.PendingCount,
                        session.LastInputSequence, session.TerminalThrough, session.LastRecoveryFailure,
                        pausedHold = session.PausedHoldExperimentEnabled && session.PausedHoldRevision == _snapshot &&
                            session.PausedHoldDecision != null ? new { decision = session.PausedHoldDecision,
                                sequence = session.PausedHoldSequence, recovery = session.LastRecoveryFailure.ToString() } : null,
                        terminalProof = proof.HasValue ? new { proof.Value.TerminalThrough, proof.Value.Tick,
                            proof.Value.SnapshotId, proof.Value.ActorId, proof.Value.EntityVersion,
                            proof.Value.PlayerId, proof.Value.InputGeneration, proof.Value.StreamGeneration } : null,
                        authorityMovement = _options.StateSyncMovement && proof.HasValue &&
                            proof.Value.SnapshotId == _snapshot && proof.Value.Tick == timing.Value.Tick &&
                            proof.Value.WorldId == session.Scope.WorldId && proof.Value.PlayerId == session.Scope.PlayerId &&
                            proof.Value.ActorId == session.Scope.ActorId && proof.Value.EntityVersion == session.Scope.EntityVersion &&
                            proof.Value.InputGeneration == session.Scope.InputGeneration && proof.Value.StreamGeneration == session.Scope.Stream
                            ? MovementReport(proof.Value) : null,
                        failure = session.LastCandidateFailure?.ToString(),
                        clock = clock.HasValue ? new { reason = clock.Value.Reason.ToString(),
                            target = clock.Value.TargetTick, steps = clock.Value.Steps } : null,
                        observation.RunnerCount, observation.BuffCount, observation.MotionCount,
                        timing = recoveryTiming.HasValue ? new { recoveryTiming.Value.Restore,
                            recoveryTiming.Value.Replay, recoveryTiming.Value.Publish, recoveryTiming.Value.Create,
                            recoveryTiming.Value.Release } : null,
                        restore = restoreTiming.HasValue ? new { restoreTiming.Value.WorldCreate,
                            restoreTiming.Value.Assemble, restoreTiming.Value.Import, restoreTiming.Value.AllocatedBytes } : null,
                        networkRecovery = networkTiming.HasValue ? new { networkTiming.Value.SnapshotId,
                            networkTiming.Value.Tick, networkTiming.Value.StartedSeconds, networkTiming.Value.CompletedSeconds,
                            networkTiming.Value.Decode, networkTiming.Value.Adopt, networkTiming.Value.Total,
                            networkTiming.Value.AllocatedBytes, networkTiming.Value.Gc0, networkTiming.Value.Gc1,
                            networkTiming.Value.Gc2, result = networkTiming.Value.Result?.ToString() } : null,
                        commit = new { timing.Value.ReceivedSeconds, timing.Value.CommittedSeconds,
                            timing.Value.IntervalTicks, timing.Value.ArrivalIntervalSeconds },
                        stopwatchFrequency = System.Diagnostics.Stopwatch.Frequency,
                        localHud = icons.Count(icon => icon.gameObject.activeInHierarchy && icon.TargetActorId == _context.LocalActorId),
                        remoteHud = icons.Count(icon => icon.gameObject.activeInHierarchy && icon.TargetActorId != _context.LocalActorId),
                        revision = _networkRevision
                    }) + Environment.NewLine);
                }
                if (session.LastCandidateFailure != null) throw new InvalidOperationException("Candidate recovery failed.", session.LastCandidateFailure);
                var caster = _options.Role == _options.StateSyncCaster;
                if (_options.StateSyncMovement && timing.HasValue)
                    SampleMovementPose(caster, timing.Value.Tick, session, newReplay);
                if (_options.StateSyncMovement && caster)
                {
                    if (session.AuthorityTick > 0)
                    {
                        _startX ??= current.Position.X;
                        _maxDisplacement = Math.Max(_maxDisplacement, Math.Abs(current.Position.X - _startX.Value));
                    }
                    if (_moving && session.LastInputSequence > _moveStartSequence && DateTime.UtcNow >= _turnAt)
                    {
                        if (!_reversed)
                        {
                            _context.SetHudMove(-1f, 0f);
                            _reversed = true;
                            _moveStartSequence = session.LastInputSequence;
                            _turnAt = DateTime.UtcNow.AddSeconds(1);
                        }
                        else
                        {
                            _lastMoveSequence = session.LastInputSequence;
                            _context.SetHudMove(0f, 0f);
                            _context.EndHudMove();
                            _stopFrame = _sampledFrame;
                            _moving = false;
                            _nextCast = DateTime.UtcNow.AddSeconds(_movePulses == 1 ? 5 : 1);
                        }
                    }
                    else if (!_moving && session.HasPrediction && session.PendingCount == 0 &&
                        DateTime.UtcNow >= _nextCast && (DateTime.UtcNow - _started).TotalSeconds < 23)
                    {
                        _moveStartSequence = session.LastInputSequence;
                        _context.BeginHudMove();
                        _turnAt = _reversed ? DateTime.UtcNow : DateTime.UtcNow.AddSeconds(1);
                        _context.SetHudMove(++_movePulses % 2 == 1 ? 1f : -1f, 0f);
                        _moving = true;
                    }
                }
                if (!_options.StateSyncMovement && caster && session.HasPrediction && DateTime.UtcNow >= _nextCast && _casts < 2)
                {
                    File.AppendAllText(_options.ResultPath + ".input.jsonl", JsonConvert.SerializeObject(new {
                        frame = _sampledFrame, elapsedSeconds = (DateTime.UtcNow - _started).TotalSeconds,
                        session.ClockTick, session.AuthorityTick, session.LastInputSequence, session.PendingCount,
                        clockReason, clockTarget = clock?.TargetTick, clockSteps = clock?.Steps,
                        slot = 2, revision = _networkRevision
                    }) + Environment.NewLine);
                    _context.SubmitHudSkillClick(2);
                    _casts++;
                    _nextCast = DateTime.UtcNow.AddSeconds(12);
                }
                if (DateTime.UtcNow - _started < TimeSpan.FromSeconds(30)) return false;
                var buff = _options.StateSyncRecipe != "pipeline-only";
                var passed = _options.StateSyncMovement
                    ? _published > 0 && session.PendingCount == 0 && session.TerminalThrough == session.LastInputSequence &&
                        (!caster || _movePulses > 0 && !_moving && _reversed && _stopFrame > 0 && _maxDisplacement > 0.01f &&
                            session.TerminalThrough > _lastMoveSequence)
                    : caster
                    ? _published > 0 && _active > 0 && _pendingReplay > 0 && _predictedBeforeConfirmation > 0 &&
                        (!buff || _predictedHud > 0 && _expiredHud > 0) &&
                        (_options.StateSyncRecipe != "pipeline-buff-motion" || _motionPose > 0)
                    : session.AuthorityTick > 0 && _casts == 0 && session.PendingCount == 0 &&
                        (!buff || _remoteHud > 0 && _expiredHud > 0);
                File.WriteAllText(_options.ResultPath + ".state-sync.json", JsonConvert.SerializeObject(new {
                    success = passed, recipe = _options.StateSyncRecipe, caster, published = _published, active = _active,
                    movementOnly = _options.StateSyncMovement, movePulses = _movePulses, rebasedMoves = _rebasedMoves,
                    isolationRequested = _options.IsolateRepeatedCandidateValidation, candidateCount = _worldNumber,
                    pausedHoldsEnabled = session.PausedHoldExperimentEnabled, pausedHoldPublications = session.PausedHoldPublications,
                    startLastEnabled = _recovery.ExperimentStartLast, deferredMoveStarts = _recovery.DeferredMoveStarts,
                    startPrefixTicks = _recovery.StartPrefixTicks,
                    dispatchTraceEnabled = _feature.DispatchTrace != null,
                    deferredCandidate = session.DeferNetworkCandidate,
                    firstCandidateValidated = _firstCandidateValidated, isolatedCandidates = _isolatedCandidates,
                    trackedActor = _trackedActor, lastStopFrame = _stopFrame,
                    rebasedStops = _rebasedStops, maxDisplacement = _maxDisplacement, session.TerminalThrough,
                    session.LastInputSequence, session.PendingCount,
                    pendingReplay = _pendingReplay, predictedBeforeConfirmation = _predictedBeforeConfirmation,
                    predictedHud = _predictedHud, motionPose = _motionPose, expiredHud = _expiredHud,
                    localHud = _localHud, remoteHud = _remoteHud,
                    casts = _casts, inputGeneration = session.Scope.InputGeneration, networkRevision = _networkRevision,
                    clockSamples = _clockSamples,
                    targetFrameRate = Application.targetFrameRate, vSyncCount = QualitySettings.vSyncCount,
                    graphics = SystemInfo.graphicsDeviceType.ToString()
                }, Formatting.Indented));
                if (!passed && _options.StateSyncMovement)
                    throw new InvalidOperationException($"Movement evidence missing: published={_published}, pulses={_movePulses}, moving={_moving}, reversed={_reversed}, " +
                        $"stopFrame={_stopFrame}, displacement={_maxDisplacement}, pending={session.PendingCount}, terminal={session.TerminalThrough}/{session.LastInputSequence}, lastMove={_lastMoveSequence}.");
                if (!passed) throw new InvalidOperationException($"StateSync evidence missing: publish={_published}, active={_active}, pending={_pendingReplay}, unconfirmed={_predictedBeforeConfirmation}, HUD={_localHud}/{_remoteHud}.");
                return true;
            }

            private void SampleMovementPose(bool caster, int tick,
                LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session, bool newReplay)
            {
                var room = _controller?.CurrentSnapshot;
                if (room?.Players == null || room.Players.Count != 2 || !_context.TryGetRuntimeWorld(out var world) ||
                    !world.Services.TryResolve<MobaPlayerActorMapService>(out var map) ||
                    !world.Services.TryResolve<MobaEntityManager>(out var entities))
                    throw new InvalidOperationException("无法解析移动验收的双人房间和权威世界。");
                var player = room.Players.Single(entry => string.Equals(entry.AccountId, room.OwnerAccountId,
                    StringComparison.Ordinal) == (_options.StateSyncCaster == ClientRole.Owner));
                if (!map.TryGetActorId(new PlayerId(player.PlayerId.ToString(CultureInfo.InvariantCulture)), out var actorId) ||
                    actorId <= 0 || (actorId == _context.LocalActorId) != caster || (_trackedActor != 0 && actorId != _trackedActor) ||
                    !entities.TryGetActorEntity(actorId, out var actor) || actor == null || !actor.hasTransform)
                    throw new InvalidOperationException("移动验收的主控绑定或权威位姿失效。");
                _trackedActor = actorId;
                var authority = actor.transform.Value.Position;
                var visible = TryGetViewPosition(_context, actorId, out var view);
                var current = session.Observation;
                var predicted = caster && session.HasPrediction;
                var predictedTick = session.ClockTick;
                if (predicted && current.Tick != predictedTick)
                    throw new InvalidOperationException("已发布移动位姿与预测时钟不一致。");
                var replayPoses = predicted && newReplay && session.AuthorityTick == tick &&
                    session.PublishedRevision == _recovery.CommittedTiming?.SnapshotId
                    ? session.LastReplay.Where(step => step.Tick > tick && step.Tick < predictedTick)
                        .Select(step => new { tick = step.State.Tick, x = step.State.Position.X, z = step.State.Position.Z }).ToArray()
                    : null;
                File.AppendAllText(_options.ResultPath + ".poses.jsonl", JsonConvert.SerializeObject(new {
                    frame = _sampledFrame, seconds = Time.realtimeSinceStartupAsDouble, tick, actorId,
                    playbackTick = _recovery.RemotePlaybackTick,
                    x = authority.X, z = authority.Z, visible, viewX = view.x, viewZ = view.z,
                    predicted, predictedTick, predictedX = current.Position.X, predictedZ = current.Position.Z, replayPoses,
                    moving = caster && _moving, stopFrame = _stopFrame
                }) + Environment.NewLine);
            }

            /// <summary>
            /// 在同步恢复领取世界时记录本次提交，不用渲染帧末尾的最新快照反推。
            /// 首次领取复用预热世界；领取成功不代表随后导入或发布成功。
            /// </summary>
            private EntitasWorld TakeCandidate(LocalStateSyncCandidateBootstrap bootstrap)
            {
                var commit = _recovery.CommittedTiming;
                var frame = Time.frameCount;
                var previousNumber = _worldNumber;
                var startedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                var world = bootstrap.Take();
                var completedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                _candidateTakes.Add(new {
                    name = "state-candidate-" + _worldNumber.ToString(CultureInfo.InvariantCulture),
                    prewarmed = previousNumber == _worldNumber, frame, probePass = _probePass,
                    snapshot = commit?.SnapshotId, tick = commit?.Tick,
                    receivedSeconds = commit?.ReceivedSeconds, committedSeconds = commit?.CommittedSeconds,
                    startedTicks, completedTicks, stopwatchFrequency = System.Diagnostics.Stopwatch.Frequency
                });
                return world;
            }

            private EntitasWorld CreateCandidate()
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var startedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                var gc0 = GC.CollectionCount(0);
                var gc1 = GC.CollectionCount(1);
                var gc2 = GC.CollectionCount(2);
                var source = _context.Plan.LaunchSpec;
                var players = source.Players.Select(player => new MobaPlayerLoadout(player.PlayerId, player.TeamId,
                    player.HeroId, player.AttributeTemplateId, player.Level, player.BasicAttackSkillId, player.SkillIds,
                    player.SpawnIndex, hasSpawnPosition: 1, spawnX: 100, spawnY: 0,
                    spawnZ: player.TeamId == 1 ? 100 : 106, enableBrainOnSpawn: false)).ToArray();
                var name = "state-candidate-" + (++_worldNumber).ToString(CultureInfo.InvariantCulture);
                var launch = new MobaBattleLaunchSpec(source.BattleId, source.MatchId, name, MobaBattleWorldBlueprint.Type,
                    source.ClientId, source.LocalPlayerId, source.MapId, source.GameplayId, source.RuleSetId,
                    source.ConfigVersion, source.ProtocolVersion, 12345, source.TickRate, source.InputDelayFrames,
                    MobaBattleLaunchMode.RoomFlow, MobaBattleLaunchSyncMode.StateSync,
                    MobaBattleLaunchAuthorityMode.ClientPrediction, players);
                var init = launch.ToWorldInitData(MobaWorldBootstrapModule.InitOpCode);
                var plan = BattleStartPlanBuilder.ForWorld(name, MobaBattleWorldBlueprint.Type, source.ClientId,
                    source.LocalPlayerId.Value, source.TickRate, source.InputDelayFrames)
                    .WithHostMode(BattleHostMode.Local).WithSync(BattleSyncMode.SnapshotAuthority, BattleViewEventSourceMode.SnapshotOnly)
                    .WithLaunchSpec(launch).WithCreateWorld(init.OpCode, init.Payload).Build();
                var options = SessionMobaWorldBootstrapFactory.CreateWorldOptions(plan, new WorldId(name));
                var servicesMs = watch.Elapsed.TotalMilliseconds;
                var recipe = StateSyncRecipe(_options.StateSyncRecipe, _options.StateSyncMovement);
                recipe.ConfigDescriptions = _configDescriptions;
                recipe.TriggerDocuments = _triggerDocuments;
                options.Modules.Add(recipe);
                var isolate = _options.IsolateRepeatedCandidateValidation && _firstCandidateValidated;
                var diagnostics = new CandidateCreationDiagnostics(watch, isolate);
                options.Modules.Add(diagnostics);
                new MobaBattleWorldBlueprint().Configure(options);
                options.Modules.OfType<MobaWorldBootstrapModule>().Single().InstallTimings = diagnostics.InstallTimings;
                var configureMs = watch.Elapsed.TotalMilliseconds;
                var world = new EntitasWorld(options);
                var constructMs = watch.Elapsed.TotalMilliseconds;
                var initialized = false;
                try
                {
                    world.Initialize();
                    if (_options.IsolateRepeatedCandidateValidation)
                    {
                        if (!world.Services.Resolve<MobaRuntimeValidationService>().TryGetLastReport(out var report) || report.HasErrors)
                            throw new InvalidOperationException("Candidate bootstrap validation missing or failed.");
                        if (_worldNumber == 1)
                        {
                            var details = diagnostics.InstallTimings.Details;
                            if (!details.Any(item => item.Kind == "validator" && item.Name == nameof(MobaBattleConfigReferenceValidator)) ||
                                !details.Any(item => item.Kind == "validator" && item.Name == nameof(MobaTriggerPlanIntegrityValidator)))
                                throw new InvalidOperationException("Missing initial full bootstrap validation.");
                            _firstCandidateValidated = true;
                        }
                        else if (diagnostics.SkippedReferences == 1 && diagnostics.SkippedPlans == 1)
                            _isolatedCandidates++;
                        else
                            throw new InvalidOperationException("Expected both repeated bootstrap checks to be isolated exactly once.");
                    }
                    initialized = true;
                    return world;
                }
                finally
                {
                    /* 停表后暂存纯值，下一次观测时统一写盘；候选恢复路径内不做诊断文件 I/O。 */
                    watch.Stop();
                    var completedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                    var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
                    var collections0 = GC.CollectionCount(0) - gc0;
                    var collections1 = GC.CollectionCount(1) - gc1;
                    var collections2 = GC.CollectionCount(2) - gc2;
                    try
                    {
                        _creationReports.Add((new {
                            name, servicesMs, configureMs = configureMs - servicesMs,
                            isolate, diagnostics.SkippedReferences, diagnostics.SkippedPlans,
                            constructMs = constructMs - configureMs, initializeMs = watch.Elapsed.TotalMilliseconds - constructMs,
                            beforeDiagnosticModuleMs = diagnostics.ConfigureAtMs - constructMs,
                            throughInstallerMs = diagnostics.InstalledAtMs - diagnostics.ConfigureAtMs,
                            afterInstallerMs = watch.Elapsed.TotalMilliseconds - diagnostics.InstalledAtMs,
                            initialized, startedTicks, completedTicks, totalMs = watch.Elapsed.TotalMilliseconds,
                            allocatedBytes, gc0 = collections0, gc1 = collections1, gc2 = collections2,
                            triggerDocumentHits = _triggerDocuments.Hits,
                            triggerSourceMs = _triggerDocuments.LastSourceTicks * 1000d / System.Diagnostics.Stopwatch.Frequency,
                            triggerAssemblyMs = _triggerDocuments.LastAssemblyTicks * 1000d / System.Diagnostics.Stopwatch.Frequency,
                            triggerParsedHits = _triggerDocuments.LastParsedLoad.Hits,
                            triggerRetainedPayloadBytes = _triggerDocuments.RetainedPayloadBytes,
                            triggerDecodeMs = _triggerDocuments.LastParsedLoad.Decode * 1000d / System.Diagnostics.Stopwatch.Frequency,
                            triggerCopyMs = _triggerDocuments.LastParsedLoad.Copy * 1000d / System.Diagnostics.Stopwatch.Frequency,
                            triggerExpandMs = _triggerDocuments.LastParsedLoad.Expand * 1000d / System.Diagnostics.Stopwatch.Frequency,
                            triggerConvertMs = _triggerDocuments.LastParsedLoad.Convert * 1000d / System.Diagnostics.Stopwatch.Frequency,
                            descriptionHits = _configDescriptions.Hits, descriptionFallbacks = _configDescriptions.Fallbacks,
                            retainedDescriptions = _configDescriptions.HasRetainedVersion,
                            configVerificationMs = _configDescriptions.LastVerificationTicks * 1000d / System.Diagnostics.Stopwatch.Frequency,
                            configDecodeMs = _configDescriptions.LastDecodeTicks * 1000d / System.Diagnostics.Stopwatch.Frequency,
                            configValueHits = _configDescriptions.ValueHits,
                            configCompileRequested = _compileConfigWriters,
                            configCompiledWriters = _configDescriptions.CompiledWriterCount,
                            configUnsupportedTables = _configDescriptions.UnsupportedTables,
                            configRetainedPayloadBytes = _configDescriptions.RetainedPayloadBytes,
                            configFreezeMs = _configDescriptions.LastFreezeTicks * 1000d / System.Diagnostics.Stopwatch.Frequency,
                            configMaterializeMs = _configDescriptions.LastMaterializeTicks * 1000d / System.Diagnostics.Stopwatch.Frequency,
                            configLoadMs = _configDescriptions.LastLoadTicks * 1000d / System.Diagnostics.Stopwatch.Frequency
                        }, diagnostics));
                    }
                    catch { if (initialized) world.Dispose(); throw; }
                    finally { if (!initialized) world.Dispose(); }
                }
            }

            private void PollNetwork()
            {
                if (string.IsNullOrEmpty(_options.NetworkControlPath) || !File.Exists(_options.NetworkControlPath)) return;
                NetworkControl? command;
                /*
                 * 热调文件可能正在被本地工具替换或写入；下一次轮询重读完整命令，
                 * 不发布半份参数，也不因暂态短读终止联网验收。
                 */
                try { command = JsonConvert.DeserializeObject<NetworkControl>(File.ReadAllText(_options.NetworkControlPath)); }
                catch (UnauthorizedAccessException) when (_networkReadDenials < 3)
                {
                    _networkReadDenials++;
                    return;
                }
                catch (IOException) { return; }
                catch (JsonException) { return; }
                _networkReadDenials = 0;
                if (command == null) return;
                var revision = command.Revision.ToString(CultureInfo.InvariantCulture);
                if (command.Revision <= (int.TryParse(_networkRevision, out var previous) ? previous : 0)) return;
                if (command.SendLatencyMs < 0 || command.SendLatencyMs > 60000 ||
                    command.ReceiveLatencyMs < 0 || command.ReceiveLatencyMs > 60000 ||
                    command.JitterMs < 0 || command.JitterMs > 60000 || command.Revision <= 0)
                    throw new InvalidOperationException("Invalid network control.");
                var condition = _context.NetworkCondition;
                if (condition?.HasPipeline != true) throw new InvalidOperationException("The battle connection has no conditioning pipeline.");
                condition.UpdateScenario(new NetworkConditionScenario(NetworkConditionProfile.Ideal,
                    new NetworkConditionScenario.Phase(0, long.MaxValue, new NetworkConditionProfile(command.SendLatencyMs, command.JitterMs, 0, 0, 0), NetworkConditionDirection.Outbound),
                    new NetworkConditionScenario.Phase(0, long.MaxValue, new NetworkConditionProfile(command.ReceiveLatencyMs, command.JitterMs, 0, 0, 0), NetworkConditionDirection.Inbound)), command.Seed);
                _networkRevision = revision;
                File.AppendAllText(_options.ResultPath + ".network.jsonl", JsonConvert.SerializeObject(new {
                    command.Revision, command.SendLatencyMs, command.ReceiveLatencyMs, command.JitterMs, command.Seed,
                    condition.ConnectionId, condition.AttachmentVersion, condition.IsEnabled, timestamp = DateTime.UtcNow
                }) + Environment.NewLine);
            }

            private void FlushCandidateDiagnostics()
            {
                if (_session?.UsageTrace is { } trace && trace.Movements.Count > 0)
                {
                    File.AppendAllLines(_options.ResultPath + ".movement-flow.jsonl", trace.Movements.Select(entry =>
                        JsonConvert.SerializeObject(new { entry.Snapshot, entry.Kind, entry.Sequence, entry.OriginalTick,
                            entry.Tick, entry.TerminalThrough, entry.MoveX, entry.MoveZ, entry.Rejected, entry.Timestamp })));
                    trace.Movements.Clear();
                }
                if (_session?.UsageTrace is { } usage && usage.Events.Count > 0)
                {
                    File.AppendAllLines(_options.ResultPath + ".usage.jsonl", usage.Events.Select(entry =>
                        JsonConvert.SerializeObject(new { entry.Snapshot, entry.Kind, entry.Tick, entry.Timestamp })));
                    usage.Events.Clear();
                }
                if (_candidateTakes.Count > 0)
                {
                    File.AppendAllLines(_options.ResultPath + ".takes.jsonl",
                        _candidateTakes.Select(take => JsonConvert.SerializeObject(take)));
                    _candidateTakes.Clear();
                }
                foreach (var report in _creationReports)
                {
                    var row = Newtonsoft.Json.Linq.JObject.FromObject(report.Creation);
                    report.Services.Flush(_options.ResultPath, (string)row["name"]!);
                    File.AppendAllText(_options.ResultPath + ".creation.jsonl", row.ToString(Formatting.None) + Environment.NewLine);
                }
                _creationReports.Clear();
            }

            private readonly System.Collections.Generic.List<(Guid Generation, long Sequence, int Tick, long Capture,
                long Submit, uint Request, long Observed)> _pendingMoves = new();

            private Action BeginMoveTrace(Guid generation, long sequence, int tick, long capture)
            {
                var middleware = _context.NetworkCondition?.Middleware;
                if (middleware == null || capture <= 0) return null!;
                const uint opCode = (uint)MobaStateSyncInputBatchCodec.OpCode;
                var before = middleware.SnapshotDecisions().Where(item => !item.Inbound && item.OpCode == opCode)
                    .Select(item => item.Sequence).ToHashSet();
                var submit = System.Diagnostics.Stopwatch.GetTimestamp();
                return () =>
                {
                    if (!ReferenceEquals(middleware, _context.NetworkCondition?.Middleware)) return;
                    NetworkConditionDecision? match = null;
                    foreach (var item in middleware.SnapshotDecisions())
                    {
                        if (item.Inbound || item.OpCode != opCode || before.Contains(item.Sequence)) continue;
                        if (match.HasValue || item.Sequence == 0 || item.Dropped) return;
                        match = item;
                    }
                    if (match is { } send)
                        _pendingMoves.Add((generation, sequence, tick, capture, submit, send.Sequence, send.ObservedAtMs));
                };
            }

            private void FlushMoveDelivery()
            {
                if (_pendingMoves.Count == 0 || _context.NetworkCondition?.Middleware is not { } middleware) return;
                var decisions = middleware.SnapshotDecisions();
                for (var index = _pendingMoves.Count - 1; index >= 0; index--)
                {
                    var entry = _pendingMoves[index];
                    var sends = decisions.Where(item => !item.Inbound && item.OpCode == (uint)MobaStateSyncInputBatchCodec.OpCode &&
                        item.Sequence == entry.Request && item.ObservedAtMs == entry.Observed).ToArray();
                    if (sends.Length == 1 && !sends[0].DispatchedAtMs.HasValue && !sends[0].Dropped) continue;
                    _pendingMoves.RemoveAt(index);
                    if (sends.Length != 1 || sends[0].Dropped || sends[0].DeliverAtMs < entry.Observed ||
                        sends[0].DispatchedAtMs is not { } dispatched || dispatched < sends[0].DeliverAtMs) continue;
                    File.AppendAllText(_options.ResultPath + ".move-send.jsonl", JsonConvert.SerializeObject(new
                    {
                        entry.Generation, entry.Sequence, entry.Tick, entry.Request, captureTicks = entry.Capture,
                        submitTicks = entry.Submit, frequency = System.Diagnostics.Stopwatch.Frequency,
                        observedMs = entry.Observed, dueMs = sends[0].DeliverAtMs, dispatchedMs = dispatched
                    }) + Environment.NewLine);
                }
            }

            private void FlushRoundTrips()
            {
                FlushMoveDelivery();
                var trace = _feature.DispatchTrace;
                if (trace == null) return;
                while (trace.TryRead(out var sample))
                {
                    var row = Newtonsoft.Json.Linq.JObject.FromObject(sample);
                    var posted = (double?)row["postedSeconds"];
                    var middleware = _context.NetworkCondition?.Middleware;
                    if (posted.HasValue && middleware != null)
                    {
                        var timing = MatchClockDelivery(middleware.SnapshotDecisions(), (uint)row["clockOpCode"],
                            (long)((double)row["SampleStartedSeconds"] * 1000), (long)(posted.Value * 1000));
                        if (timing != null) row["conditioning"] = Newtonsoft.Json.Linq.JObject.FromObject(timing);
                    }
                    File.AppendAllText(_options.ResultPath + ".rtt.jsonl",
                        row.ToString(Formatting.None) + Environment.NewLine);
                }
            }

            private static object MatchClockDelivery(NetworkConditionDecision[] decisions, uint opCode, long start, long post)
            {
                NetworkConditionDecision? send = null, receive = null;
                foreach (var entry in decisions)
                {
                    if (entry.OpCode != opCode || entry.ObservedAtMs < start || entry.ObservedAtMs > post) continue;
                    if (entry.Sequence == 0 || entry.Dropped || entry.DispatchedAtMs == null ||
                        entry.DeliverAtMs < entry.ObservedAtMs || entry.DispatchedAtMs < entry.DeliverAtMs ||
                        entry.DispatchedAtMs > post) return null;
                    if (entry.Inbound)
                    {
                        if (receive.HasValue) return null;
                        receive = entry;
                    }
                    else
                    {
                        if (send.HasValue) return null;
                        send = entry;
                    }
                }
                if (send is not { } outbound || receive is not { } inbound || outbound.Sequence != inbound.Sequence ||
                    outbound.DispatchedAtMs > inbound.ObservedAtMs) return null;
                return new
                {
                    outbound.Sequence,
                    beforeSendMs = outbound.ObservedAtMs - start,
                    sendScheduledMs = outbound.DeliverAtMs - outbound.ObservedAtMs,
                    sendOverrunMs = outbound.DispatchedAtMs - outbound.DeliverAtMs,
                    betweenQueuesMs = inbound.ObservedAtMs - outbound.DispatchedAtMs,
                    receiveScheduledMs = inbound.DeliverAtMs - inbound.ObservedAtMs,
                    receiveOverrunMs = inbound.DispatchedAtMs - inbound.DeliverAtMs,
                    afterReceiveMs = post - inbound.DispatchedAtMs
                };
            }

            public void Dispose()
            {
                _recovery.BeginMoveTrace = null;
                _recovery.ExperimentStartLast = false;
                FlushRoundTrips();
                try
                {
                    if (_moving) { _context.SetHudMove(0f, 0f); _context.EndHudMove(); }
                    FlushCandidateDiagnostics();
                }
                finally
                {
                    if (_session != null) _session.UsageTrace = null;
                    try { _bootstrap?.Dispose(); }
                    finally { _configDescriptions.Dispose(); _triggerDocuments.Dispose(); }
                }
            }

            /// <summary>
            /// 测量候选初始化的安装分段与服务创建；服务为嵌套样本，不与安装分段相加。
            /// </summary>
            private sealed class CandidateCreationDiagnostics : IWorldModule, IWorldModuleInfo, IEntitasSystemsInstaller
            {
                private readonly System.Diagnostics.Stopwatch _creation;
                internal MobaWorldInstallTimings InstallTimings { get; } = new();
                internal double? ConfigureAtMs { get; private set; }
                internal double? InstalledAtMs { get; private set; }
                private readonly bool _isolate;
                internal int SkippedReferences { get; private set; }
                internal int SkippedPlans { get; private set; }
                internal CandidateCreationDiagnostics(System.Diagnostics.Stopwatch creation, bool isolate)
                {
                    _creation = creation;
                    _isolate = isolate;
                }

                /// <summary>
                /// 将注册转交本候选自己的校验服务，只包装两项启动检查。
                /// </summary>
                private sealed class CandidateRegistry : IMobaRuntimeValidationRegistry
                {
                    private readonly MobaRuntimeValidationService _service;
                    private readonly CandidateCreationDiagnostics _diagnostics;

                    internal CandidateRegistry(MobaRuntimeValidationService service, CandidateCreationDiagnostics diagnostics)
                    {
                        _service = service;
                        _diagnostics = diagnostics;
                    }

                    /// <summary>
                    /// 返回原服务实际执行的校验列表。
                    /// </summary>
                    public System.Collections.Generic.IReadOnlyList<IMobaRuntimeValidator> Validators => _service.Validators;

                    /// <summary>
                    /// 保留原服务的名称去重和执行顺序。
                    /// </summary>
                    public void Register(IMobaRuntimeValidator validator) => _service.Register(
                        validator is MobaBattleConfigReferenceValidator or MobaTriggerPlanIntegrityValidator
                            ? new BootstrapProbe(validator, _diagnostics) : validator);
                }

                /// <summary>
                /// 仅隔离重复启动检查，保留技能参数字段注册和其他阶段的完整校验。
                /// </summary>
                private sealed class BootstrapProbe : IMobaRuntimeValidator
                {
                    private readonly IMobaRuntimeValidator _original;
                    private readonly CandidateCreationDiagnostics _diagnostics;

                    internal BootstrapProbe(IMobaRuntimeValidator original, CandidateCreationDiagnostics diagnostics)
                    {
                        _original = original;
                        _diagnostics = diagnostics;
                    }

                    /// <summary>
                    /// 沿用被包装校验器的注册名称。
                    /// </summary>
                    public string Name => _original.Name;

                    /// <summary>
                    /// 分别记录实际跳过的启动检查，不替换全局校验选项。
                    /// </summary>
                    public void Validate(in MobaRuntimeValidationContext context, MobaRuntimeValidationReport report)
                    {
                        if (context.Invocation != MobaRuntimeValidationInvocation.Bootstrap)
                        {
                            _original.Validate(in context, report);
                            return;
                        }
                        if (_original is MobaTriggerPlanIntegrityValidator)
                        {
                            if (!context.TryResolve<MobaConfigDatabase>(out var config) || config == null)
                                throw new InvalidOperationException("Missing candidate configuration.");
                            _diagnostics.SkippedPlans++;
                        }
                        else _diagnostics.SkippedReferences++;
                    }
                }

                private readonly System.Collections.Generic.List<object> _samples = new();
                public string Id => "moba.test.candidate-creation-diagnostics";
                public int Order => 1;
                public Type[] DependsOn => new[] { typeof(MobaFiniteExecutionScenarioRecipe) };
                public Type[] ConflictsWith => Array.Empty<Type>();
                public void Configure(WorldContainerBuilder builder)
                {
                    ConfigureAtMs = _creation.Elapsed.TotalMilliseconds;
                    builder.RegisterExternalInstance(typeof(MobaWorldInstallTimings), InstallTimings);
                    if (_isolate)
                        builder.Register<IMobaRuntimeValidationRegistry>(WorldLifetime.Scoped, services =>
                            new CandidateRegistry(services.Resolve<MobaRuntimeValidationService>(), this));
                    using var metadata = builder.Build();
                    foreach (var type in metadata.RegisteredServiceTypes)
                    {
                        var descriptor = metadata.GetDescriptor(type);
                        if (descriptor.Ownership != WorldServiceOwnership.Container) continue;
                        if (type == typeof(MobaConfigDatabase) || type == typeof(AbilityKit.Triggering.Runtime.Plan.Json.TriggerPlanJsonDatabase) ||
                            type.Name is "IProjectileService" or "AreaSweepCatalog" or "ICollisionService" or "MobaEffectExecutionService" or "IWorldClock")
                            Measure(builder, descriptor);
                    }
                }

                /// <summary>
                /// 只记录诊断模块到达安装阶段的时刻，不添加系统或解析服务。
                /// </summary>
                public void Install(global::Entitas.IContexts contexts, global::Entitas.Systems systems, IWorldResolver services)
                {
                    InstalledAtMs = _creation.Elapsed.TotalMilliseconds;
                }

                private void Measure(WorldContainerBuilder builder, WorldServiceDescriptor original)
                {
                    builder.Register(original.ServiceType, original.ImplType, original.Lifetime, services =>
                    {
                        if (!_creation.IsRunning) return original.Factory(services);
                        var startedTicks = InstallTimings.Now;
                        var allocated = GC.GetAllocatedBytesForCurrentThread();
                        var succeeded = false;
                        try
                        {
                            var result = original.Factory(services);
                            succeeded = true;
                            return result;
                        }
                        finally
                        {
                            var completedTicks = InstallTimings.Now;
                            _samples.Add(new { service = original.ServiceType.Name, succeeded, startedTicks, completedTicks,
                                milliseconds = (completedTicks - startedTicks) * 1000d / System.Diagnostics.Stopwatch.Frequency,
                                allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated });
                        }
                    });
                }

                internal void Flush(string path, string world)
                {
                    if (InstallTimings.StartedAt != 0)
                    {
                        var installation = new
                        {
                            world, startedTicks = InstallTimings.StartedAt, completedTicks = InstallTimings.CompletedAt,
                            details = InstallTimings.Details.Select(detail => new
                            {
                                kind = detail.Kind, name = detail.Name, startedTicks = detail.Start, completedTicks = detail.End
                            }),
                            segments = InstallTimings.Samples.Select(sample => new
                            {
                                kind = sample.Kind, name = sample.Name, ticks = sample.Ticks
                            })
                        };
                        File.AppendAllText(path + ".install.jsonl", JsonConvert.SerializeObject(installation, Formatting.None) + Environment.NewLine);
                    }
                    foreach (var sample in _samples)
                    {
                        var row = Newtonsoft.Json.Linq.JObject.FromObject(sample);
                        row["world"] = world;
                        File.AppendAllText(path + ".services.jsonl", row.ToString(Formatting.None) + Environment.NewLine);
                    }
                    _samples.Clear();
                }
            }
            private static object? MovementReport(AbilityKit.Game.Battle.Agent.GatewayStateSyncSkillRecovery proof)
            {
                try
                {
                    var character = MobaSkillRecoveryCharacterCodec.Decode(proof.CopySection());
                    var payload = MobaSkillRecoveryMovementCodec.Decode(character.Baseline);
                    if (payload.Motion.Baseline.Tick != proof.Tick) return null;
                    var roles = payload.Motion.Baseline.Roles.Where(role => role.ActorId == proof.ActorId).Take(2).ToArray();
                    if (roles.Length != 1 || roles[0].EntityVersion != proof.EntityVersion) return null;
                    var motion = roles[0].Motion;
                    return new { motion.HasMoveInput, motion.MoveInputX, motion.MoveInputZ,
                        runnerCount = payload.Runners.Length };
                }
                catch (Exception error) when (error is ArgumentException || error is InvalidOperationException)
                {
                    return null;
                }
            }

            private object? BudgetReport(LocalStateSyncPredictionClock.Timing? value)
            {
                if (!value.HasValue) return null;
                var shadow = _shadowRtt?.Read(value.Value);
                return new { value.Value.SnapshotId, value.Value.CompletedTick, value.Value.RoundTripSample,
                    value.Value.NowSeconds, value.Value.ReceivedSeconds, value.Value.RoundTripReceivedSeconds,
                    value.Value.RoundTripStartedSeconds, value.Value.RawRoundTripSeconds, value.Value.FirstObservedDelaySeconds,
                    value.Value.RoundTripSeconds, value.Value.SnapshotAgeSeconds, value.Value.RoundTripAgeSeconds,
                    value.Value.EstimatedLeadTicks, shadowRoundTripSeconds = shadow?.Seconds,
                    shadowLeadTicks = shadow?.LeadTicks, rawLeadTicks = shadow?.RawLeadTicks,
                    maxLeadTicks = value.Value.BudgetOptions.MaxLeadTicks };
            }

            private sealed class NetworkControl
            {
                public int Revision, SendLatencyMs, ReceiveLatencyMs, JitterMs, Seed;
            }
        }
    }
}
