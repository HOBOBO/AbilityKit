#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.Host.Extensions.Moba.Runtime;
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
            config.UseStateSyncInputBatch = _options!.StateSyncMovement || _options.StateSyncMoveCast;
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
            config.AdditionalWorldModules = new IWorldModule[] { new StateSyncSpawnModule(), StateSyncRecipe(_options!.StateSyncRecipe,
                _options.StateSyncMovement || _options.StateSyncMoveCast) };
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
            private int _comparisonSamples;
            private bool _tintVerified;
            private string? _modelWait;
            private string[] _routedBuffKeys = Array.Empty<string>();
            private IDisposable? _cueSubscription;
            private int _comparisonLead;
            private float _comparisonMaxDistance;
            private readonly AuthoritativeStateRecoveryRuntime _recovery;
            private readonly DateTime _started = DateTime.UtcNow;
            private readonly LocalCandidateConfigDescriptionReuse _configDescriptions;
            private readonly bool _compileConfigWriters;
            private LocalStateSyncCandidateBootstrap? _bootstrap;
            private readonly AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages.LocalCandidateTriggerDocumentReuse _triggerDocuments = new();
            private LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>? _session;
            private long _snapshot;
            private const int RecoveryDiagnosticSampleLimit = 128;
            private readonly Queue<MovementRecoverySample> _recoveryDiagnosticSamples = new();
            private int _discardedRecoveryDiagnosticSamples;
            private string? _firstRecoveryDifference;
            private (int Actor, int Version, long Revision, bool Published, bool Deferred, LocalStateSyncCastRecoveryFailure Failure)?
                _lastRecoveryDiagnostic;
            private long _observedPublication;
            private long _movementUpdateRevision;
            private int _movementUpdatePublications;
            private object? _sampledMovementPoseReplay;
            private readonly List<object> _movementRebaseReports = new();
            private bool _invalidMovementReplay;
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
            private readonly System.Collections.Generic.Dictionary<string, int> _hudWaitReasons = new();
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
                _compileConfigWriters = (options.StateSyncMovement ? options.TraceStateSyncDispatch : options.CompareWorlds) &&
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
                if (!options.StateSyncMovement)
                    _cueSubscription = context.FrameSnapshots?.Subscribe<AbilityKit.Demo.Moba.Share.PresentationCueData[]>(
                        MobaOpCodes.Snapshot.PresentationCue, (_, entries) => _routedBuffKeys = entries.Where(cue =>
                            cue.Domain == PresentationCueDomain.Buff && cue.SnapshotKind == PresentationCueSnapshotKind.ActiveBaseline &&
                            cue.TargetActorId == context.LocalActorId).Select(cue => cue.InstanceKey).ToArray());
                if (options.CompareWorlds)
                {
                    _feature.SetComparisonRequested(true);
                    _feature.StateComparisonPresented += SampleComparison;
                    if (!options.StateSyncMovement && options.Role == options.StateSyncCaster)
                    {
                        _recovery.NetworkHudInputSampling += TrySubmitComparisonCast;
                        _recovery.NetworkCandidatePublished += SampleCastReplay;
                    }
                }
                if (options.StateSyncMovement && options.TraceStateSyncDispatch) _recovery.BeginMoveTrace = BeginMoveTrace;
                if (options.StateSyncMovement)
                {
                    _recovery.NetworkCandidatePublished += SampleMovementPublication;
                    if (options.Role == options.StateSyncCaster)
                        _recovery.NetworkHudInputSampling += TryStartMovement;
                }
                _recovery.ExperimentStartLast = options.StateSyncMovement && options.ExperimentStartLast;
            }

            private int _comparisonFrame = -1;
            private sealed class RemoteCastCycle
            {
                public int firstHudTick, firstExpiryTick, firstFallbackTick;
                public int firstPredictionAfterExpiryTick, firstTintedPairAfterExpiryTick;
                public int predictionFrame, tintedFrame, missingViewSamples, staleSamples, tintMisses, predictionLostSamples;
                public double predictionSeconds, tintedSeconds;
                public readonly System.Collections.Generic.List<object> tintWait = new();

                internal void RecordTintWait(string reason) => tintWait.Add(new {
                    reason, frame = Time.frameCount, seconds = Time.realtimeSinceStartupAsDouble
                });

                internal void ObservePrediction(int tick)
                {
                    if (firstPredictionAfterExpiryTick != 0 || firstExpiryTick == 0 || firstFallbackTick == 0 ||
                        tick <= Math.Max(firstExpiryTick, firstFallbackTick)) return;
                    firstPredictionAfterExpiryTick = tick;
                    predictionFrame = Time.frameCount;
                    predictionSeconds = Time.realtimeSinceStartupAsDouble;
                }
            }

            private readonly System.Collections.Generic.List<RemoteCastCycle> _remoteCycles = new();
            private RemoteCastCycle? CurrentRemoteCycle => _remoteCycles.Count == 0 ? null : _remoteCycles[_remoteCycles.Count - 1];
            private void SampleCastReplay()
            {
                var session = _session;
                if (session == null || !ReferenceEquals(session, _recovery.HostedBattleCast) || !session.HasPrediction ||
                    ReferenceEquals(_sampledReplay, session.LastReplay)) return;
                _sampledReplay = session.LastReplay;
                if (session.LastReplay.Any(step => step.Commands.Count > 0)) _pendingReplay++;
            }

            private DateTime? _bothModelsReady;
            private void SampleMovementPublication()
            {
                var session = _session;
                if (session == null || !ReferenceEquals(session, _recovery.HostedBattleCast) || !session.HasPrediction) return;
                if (CaptureMovementRecovery) SampleMovementRecovery(session, "Publication");
                ObserveMovementReplay(session);
            }

            private void ObserveMovementReplay(
                LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session)
            {
                if (!session.HasPrediction) return;
                if (session.PublishedRevision > _observedPublication)
                {
                    _observedPublication = session.PublishedRevision;
                    _published++;
                    var current = session.Observation;
                    if (current.RunnerCount + current.BuffCount + current.MotionCount > 0) _active++;
                }
                var replay = session.LastReplay;
                if (ReferenceEquals(_sampledReplay, replay)) return;
                _sampledReplay = replay;
                if (replay.Any(step => step.Commands.Count > 0)) _pendingReplay++;
                foreach (var step in replay)
                foreach (var command in step.Commands)
                {
                    if (command.Move is not { } move || command.Tick == step.Tick) continue;
                    if (command.Tick > session.AuthorityTick || step.Tick <= session.AuthorityTick ||
                        command.Sequence <= session.TerminalThrough || step.Rejection != null)
                    {
                        _invalidMovementReplay = true;
                        continue;
                    }
                    if (move.MoveX == 0 && move.MoveZ == 0) _rebasedStops++;
                    else _rebasedMoves++;
                    _movementRebaseReports.Add(new {
                        command.Sequence, originalTick = command.Tick, executionTick = step.Tick,
                        session.AuthorityTick, session.TerminalThrough, move.MoveX, move.MoveZ,
                        x = step.State.Position.X, z = step.State.Position.Z
                    });
                }
            }

            private void FlushMovementRebaseReports()
            {
                if (_movementRebaseReports.Count == 0) return;
                File.AppendAllLines(_options.ResultPath + ".movement.jsonl",
                    _movementRebaseReports.Select(row => JsonConvert.SerializeObject(row)));
                _movementRebaseReports.Clear();
            }

            private void TryStartMovement()
            {
                var session = _session;
                if (session == null || !ReferenceEquals(session, _recovery.HostedBattleCast) ||
                    _moving || !session.HasPrediction || session.PendingCount != 0 ||
                    DateTime.UtcNow < _nextCast || (DateTime.UtcNow - _started).TotalSeconds >= 23) return;
                _moveStartSequence = session.LastInputSequence;
                _context.BeginHudMove();
                _turnAt = _reversed ? DateTime.UtcNow : DateTime.UtcNow.AddSeconds(1);
                _context.SetHudMove(++_movePulses % 2 == 1 ? 1f : -1f, 0f);
                _moving = true;
            }
            private int _modelReadyTick;
            private int _bothModelsReadyTick;
            private bool WaitForModels => _options.CompareWorlds && !_options.StateSyncMovement;

            private void ObserveModelReadiness()
            {
                if (!WaitForModels || _bothModelsReady.HasValue || !_tintVerified || _session == null ||
                    !ReferenceEquals(_session, _recovery.HostedBattleCast)) return;
                var suffix = ".comparison-ready." + _session.Scope.Stream.ToString("N");
                var owner = _options.Role == ClientRole.Owner;
                if (_modelReadyTick == 0)
                {
                    var ownPath = owner ? _options.OwnerObservedSignalPath : _options.MemberObservedSignalPath;
                    File.WriteAllText(ownPath + suffix, _session.Scope.ActorId.ToString(CultureInfo.InvariantCulture));
                    _modelReadyTick = _session.AuthorityTick;
                }
                var peerPath = owner ? _options.MemberObservedSignalPath : _options.OwnerObservedSignalPath;
                if (!File.Exists(peerPath + suffix)) return;
                _bothModelsReady = DateTime.UtcNow;
                _bothModelsReadyTick = _session.AuthorityTick;
                if (_casts == 0) _nextCast = _bothModelsReady.Value;
            }

            private void TrySubmitComparisonCast()
            {
                var session = _session;
                if (_options.StateSyncMoveCast && _moveStops.Count != _casts + 1) return;
                var wait = DateTime.UtcNow - _nextCast;
                if (session == null || !ReferenceEquals(session, _recovery.HostedBattleCast) ||
                    !_bothModelsReady.HasValue || _casts >= 2 || wait < TimeSpan.Zero || !session.HasPrediction ||
                    session.HasInputBarrier || session.PendingCount != 0 ||
                    wait.TotalSeconds < 8 && session.ClockTick - session.AuthorityTick < 18)
                    return;
                SubmitProbeCast();
            }

            private void SubmitProbeCast()
            {
                var session = _session!;
                var clock = _recovery.NetworkPredictionClock;
                File.AppendAllText(_options.ResultPath + ".input.jsonl", JsonConvert.SerializeObject(new {
                    frame = Time.frameCount, elapsedSeconds = (DateTime.UtcNow - _started).TotalSeconds,
                    session.ClockTick, session.AuthorityTick, session.LastInputSequence, session.PendingCount,
                    clockReason = clock?.Reason.ToString(), clockTarget = clock?.TargetTick, clockSteps = clock?.Steps,
                    slot = 2, revision = _networkRevision, bothModelsReadyTick = _bothModelsReadyTick
                }) + Environment.NewLine);
                _context.SubmitHudSkillClick(2);
                _casts++;
                _nextCast = DateTime.UtcNow.AddSeconds(12);
            }

            private int _presentations, _unpaired, _outOfDate;
            private int _castPresentationFrame = -1;
            private bool SampleCastOnPresentation => _options.CompareWorlds && !_options.StateSyncMovement &&
                _options.Role == _options.StateSyncCaster;

            private void SampleCastPresentation(bool pendingActivity, BattleHudBuffIconView[] icons, bool poseMatches)
            {
                var session = _session!;
                var current = session.Observation;
                if (pendingActivity) _predictedBeforeConfirmation++;
                if (poseMatches && current.MotionCount > 0) _motionPose++;
                if (!pendingActivity || current.BuffCount == 0) return;
                var candidate = session.PublishedWorld as LocalStateSyncBattleCastWorld;
                var activeBuffs = Array.Empty<MobaPresentationCueSnapshotEntry>();
                string? reason = null;
                if (candidate == null) reason = "missing-candidate";
                else if (!candidate.ProjectionWorld.Services.TryResolve<MobaPresentationCueSnapshotService>(out var cues))
                    reason = "missing-cue-service";
                else if (!cues.TryCaptureStateSyncBaseline(new FrameIndex(session.ClockTick), out var baseline))
                    reason = "baseline-unavailable";
                else
                {
                    activeBuffs = MobaPresentationCueSnapshotCodec.Deserialize(baseline.Payload)
                        .Where(cue => cue.TargetActorId == session.Scope.ActorId && cue.Domain == (int)PresentationCueDomain.Buff &&
                            cue.SnapshotKind == (int)PresentationCueSnapshotKind.ActiveBaseline).ToArray();
                }
                var keys = activeBuffs.Select(cue => cue.InstanceKey).ToArray();
                var matched = _context.LocalActorId == session.Scope.ActorId && icons.Any(icon => icon.TargetActorId == session.Scope.ActorId &&
                    keys.Contains(icon.InstanceKey) && _routedBuffKeys.Contains(icon.InstanceKey));
                if (matched) _predictedHud++;
                File.AppendAllText(_options.ResultPath + ".buff.jsonl", JsonConvert.SerializeObject(new {
                    frame = Time.frameCount, session.ClockTick, session.AuthorityTick, session.Scope.ActorId,
                    session.PendingCount, session.TerminalThrough, session.LastInputSequence, current.BuffCount, reason, matched,
                    hasRoster = candidate?.PublishedRoster != null, keys, routedKeys = _routedBuffKeys, _context.LocalActorId,
                    cues = activeBuffs.Select(cue => new { cue.OwnerKind, cue.Stage, cue.RemainingSeconds }),
                    icons = icons.Select(icon => new { icon.TargetActorId, icon.InstanceKey })
                }) + Environment.NewLine);
            }

            private void SampleComparison()
            {
                if (SampleCastOnPresentation && _castPresentationFrame != Time.frameCount && _session is { } session &&
                    ReferenceEquals(_recovery.HostedBattleCast, session) && session.HasPrediction)
                {
                    var current = session.Observation;
                    var pendingActivity = session.PendingCount > 0 && current.RunnerCount + current.BuffCount + current.MotionCount > 0;
                    if (pendingActivity || current.MotionCount > 0)
                    {
                        _castPresentationFrame = Time.frameCount;
                        var icons = ReadActiveBuffIcons();
                        var poseMatches = TryGetViewPosition(_context, session.Scope.ActorId, out var pose) &&
                            Vector3.Distance(pose, new Vector3(current.Position.X, current.Position.Y, current.Position.Z)) < 0.02f;
                        SampleCastPresentation(pendingActivity, icons, poseMatches);
                    }
                }
                if (_comparisonFrame == Time.frameCount) return;
                _presentations++;
                var cycle = CurrentRemoteCycle;
                var recovering = cycle != null && cycle.firstExpiryTick > 0 && cycle.firstTintedPairAfterExpiryTick == 0;
                if (recovering && _session != null && ReferenceEquals(_recovery.HostedBattleCast, _session) && _session.HasPrediction)
                    cycle.ObservePrediction(_session.AuthorityTick);
                var waitingForPair = recovering && cycle.firstPredictionAfterExpiryTick > 0;
                if (_session != null && ReferenceEquals(_recovery.HostedBattleCast, _session) && _session.HasPrediction &&
                    _feature.TryGetComparisonContexts(out var prediction, out var confirmed) &&
                    TryGetViewPosition(prediction, _session.Scope.ActorId, out var predictedPosition) &&
                    TryGetViewPosition(confirmed, _session.Scope.ActorId, out var confirmedPosition))
                {
                    if (confirmed.LastFrame != _session.AuthorityTick || prediction.LastFrame != _session.PublishedTick ||
                        prediction.LastFrame < confirmed.LastFrame || confirmed.LastFrame <= 0)
                    {
                        _outOfDate++;
                        if (waitingForPair) cycle.staleSamples++;
                        return;
                    }
                    _comparisonFrame = Time.frameCount;
                    _comparisonSamples++;
                    if (waitingForPair && confirmed.LastFrame >= cycle.firstPredictionAfterExpiryTick)
                    {
                        if (HasComparisonTint(_feature, prediction, confirmed, _session.Scope.ActorId, cycle.RecordTintWait))
                        {
                            cycle.firstTintedPairAfterExpiryTick = confirmed.LastFrame;
                            cycle.tintedFrame = Time.frameCount;
                            cycle.tintedSeconds = Time.realtimeSinceStartupAsDouble;
                            if (_options.StateSyncReplaceHero && _remoteCycles.Count == 2)
                                File.WriteAllText(ReplacementSignal, confirmed.LastFrame.ToString(CultureInfo.InvariantCulture));
                        }
                        else cycle.tintMisses++;
                    }
                    if (!_tintVerified)
                    {
                        _tintVerified = HasComparisonTint(_feature, prediction, confirmed, _session.Scope.ActorId,
                            reason => _modelWait = reason);
                        if (_tintVerified) _modelWait = null;
                    }
                    _comparisonLead = Math.Max(_comparisonLead, prediction.LastFrame - confirmed.LastFrame);
                    var distance = Vector3.Distance(predictedPosition, confirmedPosition);
                    _comparisonMaxDistance = Mathf.Max(_comparisonMaxDistance, distance);
                    if (_options.StateSyncMoveCast && !_options.DelaySweep && _stopFrame > 0 && !_moving &&
                        _options.Role == _options.StateSyncCaster && _moveStops.Count == _casts &&
                        !_session.HasInputBarrier && _session.PendingCount == 0 &&
                        _session.TerminalThrough == _session.LastInputSequence)
                        RecordMoveStop(confirmedPosition.x, distance);
                    if (_options.DelaySweep && _moving && _tintVerified)
                        _options.Sweep.Observe(_options.ResultPath, _session.Scope.ActorId, confirmed.LastFrame, prediction.LastFrame, distance);
                    if ((_options.StateSyncMovement || _options.DelaySweep) && _stopFrame > 0 && !_moving && _session.PendingCount == 0 &&
                        _session.TerminalThrough == _session.LastInputSequence && _session.TerminalThrough > _lastMoveSequence)
                        _stop.Observe(_networkRevision, _session.Scope.ActorId, confirmed.LastFrame, distance);
                }
                else
                {
                    _unpaired++;
                    if (waitingForPair)
                    {
                        if (_session == null || !_session.HasPrediction) cycle.predictionLostSamples++;
                        else cycle.missingViewSamples++;
                    }
                }
            }

            private static BattleHudBuffIconView[] ReadActiveBuffIcons()
            {
                var icons = UnityEngine.Object.FindObjectsOfType<BattleHudBuffIconView>()
                    .Where(icon => icon.gameObject.activeInHierarchy && icon.IsActive).ToArray();
                if (icons.GroupBy(icon => (icon.transform.parent, icon.TargetActorId, icon.InstanceKey)).Any(group => group.Count() > 1))
                    throw new InvalidOperationException("Duplicate active Buff HUD instance.");
                return icons;
            }

            private readonly System.Collections.Generic.List<object> _moveStops = new();
            private int _moveStartTick, _buffSeenForCast, _expiredForCast;
            private bool _returningDuringSweep;
            private float _moveOrigin;

            private int ReplacementHero => _options.StateSyncReplacementHeroId;
            private int _boundActor, _boundHero, _proofActor, _proofTick;
            private int _previousActor, _replacementActor, _replacementTick, _requestTick;
            private string? _replacementWait;
            private string ReplacementSignal => _options.OwnerObservedSignalPath + ".second-pair";

            private void ObserveReplacement(bool caster)
            {
                var session = _session!;
                var room = _controller?.CurrentSnapshot;
                if (room?.Players == null) return;
                var player = room.Players.Single(entry => string.Equals(entry.AccountId, room.OwnerAccountId,
                    StringComparison.Ordinal) == (_options.StateSyncCaster == ClientRole.Owner));
                var playerId = new PlayerId(player.PlayerId.ToString(CultureInfo.InvariantCulture));
                var actor = _context.CommittedPlayerActorId(playerId.Value);
                if (actor <= 0) return;
                if (_previousActor == 0) _previousActor = actor;
                _boundActor = actor;
                _boundHero = _context.BuildEffectivePlayerLoadouts().Where(loadout => loadout.PlayerId.Value == playerId.Value)
                    .Select(loadout => loadout.HeroId).SingleOrDefault();
                if (_recovery.CommittedSkillRecovery is { } proof && proof.Tick == _recovery.CommittedTiming?.Tick)
                {
                    _proofActor = proof.ActorId;
                    _proofTick = proof.Tick;
                }
                if (actor == _previousActor)
                {
                    if (!caster || _requestTick != 0 || _casts != 2 || _expiredForCast != 2 ||
                        !File.Exists(ReplacementSignal) || !session.HasPrediction || session.HasInputBarrier ||
                        session.Scope.ActorId != actor || session.PendingCount != 0 ||
                        session.TerminalThrough != session.LastInputSequence) return;
                    if (_boundHero == ReplacementHero) throw new InvalidOperationException("Replacement must change the hero.");
                    var debug = new BattleLocalDebugController(() => _context, () => BattleFlowDebugProvider.CurrentHud);
                    if (!debug.TryReplaceHero(ReplacementHero, out var reason)) throw new InvalidOperationException(reason);
                    _requestTick = session.AuthorityTick;
                    return;
                }
                if ((actor == _context.LocalActorId) != caster || _boundHero != ReplacementHero ||
                    !ReferenceEquals(_recovery.HostedBattleCast, session) || !session.HasPrediction ||
                    session.Scope.ActorId != _context.LocalActorId ||
                    !_feature.TryGetComparisonContexts(out var prediction, out var confirmed) ||
                    confirmed.LastFrame != session.AuthorityTick || prediction.LastFrame != session.PublishedTick) return;
                if (prediction.EntityLookup.TryResolve(prediction.EntityWorld, new(_previousActor), out _) ||
                    confirmed.EntityLookup.TryResolve(confirmed.EntityWorld, new(_previousActor), out _))
                {
                    _replacementWait = "previousActorVisible";
                    return;
                }
                if (!HasComparisonTint(_feature, prediction, confirmed, actor, reason => _replacementWait = reason)) return;
                _replacementWait = null;
                _replacementActor = actor;
                _replacementTick = session.AuthorityTick;
            }

            private void RecordMoveStop(float confirmedX, float error)
            {
                var session = _session!;
                var distance = (confirmedX - _moveOrigin) * (_casts == 1 ? -1f : 1f);
                if (session.TerminalThrough <= _lastMoveSequence || session.AuthorityTick <= _moveStartTick ||
                    distance <= 0.01f || error > 0.02f) return;
                _moveStops.Add(new { actorId = session.Scope.ActorId, afterCasts = _casts, startTick = _moveStartTick, stopTick = session.AuthorityTick,
                    moveSequence = _lastMoveSequence, stopSequence = session.TerminalThrough, signedDistance = distance,
                    error, stableSamples = _stop.Samples, revision = _stop.Revision });
                _stopFrame = 0;
            }

            private void ObserveMoveCast(bool expired, int localIcons)
            {
                var session = _session!;
                if (_casts > 0 && localIcons > 0 && session.Observation.BuffCount > 0) _buffSeenForCast = _casts;
                if (expired && _buffSeenForCast == _casts && session.Observation.MotionCount == 0 &&
                    session.Observation.RunnerCount == 0) _expiredForCast = _casts;
                if (!_bothModelsReady.HasValue || _moveStops.Count != _casts || _expiredForCast != _casts ||
                    !session.HasPrediction || session.HasInputBarrier || !ReferenceEquals(_recovery.HostedBattleCast, session)) return;
                if (_options.StateSyncReplaceHero && _casts == 2 &&
                    (_replacementActor == 0 || session.Scope.ActorId != _replacementActor)) return;
                var direction = _casts == 1 ? -1f : 1f;
                if (_moving)
                {
                    if (_options.DelaySweep && _casts == 0)
                    {
                        if (!_feature.TryGetComparisonContexts(out var movingView, out _) ||
                            !TryGetViewPosition(movingView, session.Scope.ActorId, out var movingPosition)) return;
                        var offset = movingPosition.x - _moveOrigin;
                        if (!_returningDuringSweep && offset >= 7f && !_options.Sweep.Completed)
                        {
                            _context.SetHudMove(-1f, 0f);
                            _returningDuringSweep = true;
                        }
                        else if (_returningDuringSweep && offset <= 1f)
                        {
                            _context.SetHudMove(1f, 0f);
                            _returningDuringSweep = false;
                        }
                        if (!_options.Sweep.Completed || _returningDuringSweep || offset < 5f) return;
                    }
                    if (DateTime.UtcNow < _turnAt || session.LastInputSequence <= _moveStartSequence) return;
                    _lastMoveSequence = session.LastInputSequence;
                    _context.SetHudMove(0f, 0f);
                    _context.EndHudMove();
                    _moving = false;
                    _stopFrame = Time.frameCount;
                    return;
                }
                if (session.PendingCount != 0 || session.TerminalThrough != session.LastInputSequence ||
                    !_feature.TryGetComparisonContexts(out var prediction, out var confirmed) ||
                    confirmed.LastFrame != session.AuthorityTick || prediction.LastFrame != session.PublishedTick ||
                    !TryGetViewPosition(confirmed, session.Scope.ActorId, out var position) ||
                    !TryGetViewPosition(prediction, session.Scope.ActorId, out var predicted)) return;
                if (_stopFrame > 0)
                {
                    if (_options.DelaySweep && (_stop.Samples < 3 || _stop.Actor != session.Scope.ActorId ||
                        _stop.Revision != _networkRevision)) return;
                    RecordMoveStop(position.x, Vector3.Distance(position, predicted));
                    return;
                }
                _moveOrigin = position.x;
                _stop.Reset();
                _moveStartTick = session.AuthorityTick;
                _moveStartSequence = session.LastInputSequence;
                _context.BeginHudMove();
                _context.SetHudMove(direction, 0f);
                _turnAt = DateTime.UtcNow.AddSeconds(1);
                _moving = true;
                _movePulses++;
            }

            internal bool Tick()
            {
                _probePass++;
                FlushMovementRebaseReports();
                if (_invalidMovementReplay) throw new InvalidOperationException("Invalid movement replay boundary.");
                FlushRoundTrips();
                FlushCandidateDiagnostics();
                PollNetwork(_context, _options, ref _networkRevision, ref _networkReadDenials);
                if (_sampledFrame == Time.frameCount) return false;
                _sampledFrame = Time.frameCount;
                if (_session != null && _recovery.HostedBattleCast is { } replacement &&
                    !ReferenceEquals(_session, replacement))
                {
                    replacement.MeasureRecovery = true;
                    _session = replacement;
                    if (WaitForModels)
                    {
                        _tintVerified = false;
                        _modelWait = null;
                        _bothModelsReady = null;
                        _modelReadyTick = _bothModelsReadyTick = 0;
                    }
                    _stop.Reset();
                    _observedPublication = 0;
                    _movementUpdateRevision = 0;
                    if (_options.StateSyncMovement)
                    {
                        _session.UsageTrace = new();
                        _session.CaptureRecoveryEvidence = CaptureMovementRecovery;
                        _lastRecoveryDiagnostic = null;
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
                            settings.Fingerprint, 2, 3, settings.Version, settings.Mask, _options.StateSyncMovement || _options.StateSyncMoveCast, 2d / 30);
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
                        _session.CaptureRecoveryEvidence = CaptureMovementRecovery;
                        _shadowRtt = new LocalStateSyncPredictionClock.ShadowRoundTrip();
                    }
                    _nextCast = DateTime.UtcNow.AddSeconds(2);
                }
                var session = _session;
                if (_hudCheck != 3 && _options.CompareWorlds && Environment.GetEnvironmentVariable("ABILITYKIT_MOBA_HUD_SMOKE") == "1")
                {
                    var decision = _recovery.NetworkPredictionClock;
                    var reason = decision?.Reason.ToString() ?? "Unbound";
                    _hudWaitReasons.TryGetValue(reason, out var samples);
                    _hudWaitReasons[reason] = samples + 1;
                    try
                    {
                        if (!VerifyNetworkHud(_context)) return false;
                    }
                    catch (TimeoutException failure)
                    {
                        var detail = JsonConvert.SerializeObject(new {
                            frame = _sampledFrame, phase = _hudCheck, clockReasons = _hudWaitReasons,
                            reason, session.AuthorityTick, session.ClockTick, session.HasPrediction,
                            session.LastInputSequence, session.TerminalThrough, session.PendingCount,
                            inputAllowed = _context.CanSubmitGameplayInput, session.HasInputBarrier,
                            recoveryFailure = session.LastRecoveryFailure.ToString(),
                            budget = BudgetReport(_recovery.NetworkPredictionBudget)
                        });
                        throw new TimeoutException(failure.Message + " StateSync=" + detail, failure);
                    }
                }
                ObserveModelReadiness();
                var timing = _recovery.CommittedTiming;
                if (CaptureMovementRecovery && timing.HasValue && timing.Value.SnapshotId == session.AuthorityRevision)
                    SampleMovementRecovery(session);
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
                if (_options.StateSyncMovement)
                {
                    if (session.HasPrediction && session.PublishedRevision > _movementUpdateRevision)
                    {
                        _movementUpdateRevision = session.PublishedRevision;
                        _movementUpdatePublications++;
                    }
                    ObserveMovementReplay(session);
                }
                else if (session.HasPrediction && session.PublishedRevision > _observedPublication)
                {
                    _observedPublication = session.PublishedRevision;
                    _published++;
                    if (current.RunnerCount + current.BuffCount + current.MotionCount > 0) _active++;
                }
                var replay = session.LastReplay;
                var newReplay = !ReferenceEquals(_options.StateSyncMovement ? _sampledMovementPoseReplay : _sampledReplay, replay);
                if (_options.StateSyncMovement) _sampledMovementPoseReplay = replay;
                else if (newReplay)
                {
                    _sampledReplay = replay;
                    if (session.HasPrediction && replay.Any(step => step.Commands.Count > 0)) _pendingReplay++;
                }
                var pendingActivity = session.HasPrediction && session.PendingCount > 0 &&
                    current.RunnerCount + current.BuffCount + current.MotionCount > 0;
                var icons = ReadActiveBuffIcons();
                var localIcons = icons.Count(icon => icon.TargetActorId == _context.LocalActorId);
                var remoteIcons = icons.Length - localIcons;
                _localHud = Math.Max(_localHud, localIcons);
                _remoteHud = Math.Max(_remoteHud, remoteIcons);
                var poseMatches = session.HasPrediction && TryGetViewPosition(_context, session.Scope.ActorId, out var pose) &&
                    Vector3.Distance(pose, new Vector3(current.Position.X, current.Position.Y, current.Position.Z)) < 0.02f;
                if (!SampleCastOnPresentation) SampleCastPresentation(pendingActivity, icons, poseMatches);
                var authorityCues = _recovery.CommittedCueBaseline;
                var expired = authorityCues != null && icons.Length == 0 && _localHud + _remoteHud > 0 && current.BuffCount == 0 &&
                    !MobaPresentationCueSnapshotCodec.Deserialize(authorityCues).Any(entry =>
                        entry.Domain == (int)PresentationCueDomain.Buff &&
                        entry.SnapshotKind == (int)PresentationCueSnapshotKind.ActiveBaseline);
                if (expired) _expiredHud++;
                if (_options.CompareWorlds && !_options.StateSyncMovement && _options.Role != _options.StateSyncCaster)
                {
                    var cycle = CurrentRemoteCycle;
                    if (remoteIcons > 0 && (cycle == null || cycle.firstExpiryTick > 0))
                    {
                        cycle = new RemoteCastCycle { firstHudTick = session.AuthorityTick };
                        _remoteCycles.Add(cycle);
                    }
                    if (cycle != null)
                    {
                        if (!session.HasPrediction && cycle.firstFallbackTick == 0 && cycle.firstExpiryTick == 0)
                            cycle.firstFallbackTick = session.AuthorityTick;
                        if (expired && cycle.firstExpiryTick == 0) cycle.firstExpiryTick = session.AuthorityTick;
                        if (session.HasPrediction) cycle.ObservePrediction(session.AuthorityTick);
                    }
                }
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
                if (_options.StateSyncMoveCast && caster) ObserveMoveCast(expired, localIcons);
                if (_options.StateSyncReplaceHero && _replacementActor == 0) ObserveReplacement(caster);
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
                            _stop.Reset();
                            _moving = false;
                            _nextCast = DateTime.UtcNow.AddSeconds(_movePulses == 1 ? 5 : 1);
                        }
                    }
                    else TryStartMovement();
                }
                if (!_options.CompareWorlds && !_options.StateSyncMovement && caster && session.HasPrediction &&
                    DateTime.UtcNow >= _nextCast && _casts < 2) SubmitProbeCast();
                var duration = !_options.CompareWorlds ? 30 : _options.StateSyncMovement ? 45 : 55;
                if (DateTime.UtcNow - (_bothModelsReady ?? _started) < TimeSpan.FromSeconds(duration)) return false;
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
                passed &= !_options.CompareWorlds || (_comparisonSamples > 0 && (_options.StateSyncMovement || !caster || _casts == 2));
                passed &= !WaitForModels || _bothModelsReady.HasValue;
                passed &= !_options.StateSyncReplaceHero || _replacementActor > 0 && (!caster ||
                    _requestTick > 0 && _replacementTick > _requestTick && session.Scope.ActorId == _replacementActor);
                passed &= !_options.StateSyncMoveCast || !caster || _moveStops.Count == 3 && !_moving &&
                    session.PendingCount == 0 && session.TerminalThrough == session.LastInputSequence;
                File.WriteAllText(_options.ResultPath + ".state-sync.json", JsonConvert.SerializeObject(new {
                    moveCast = _options.StateSyncMoveCast, moveStops = _moveStops,
                    replacement = _options.StateSyncReplaceHero ? new { previousActor = _previousActor,
                        waitReason = _replacementWait, previousActorRemoved = _replacementActor > 0,
                        boundActor = _boundActor, boundHero = _boundHero, lastProofActor = _proofActor, lastProofTick = _proofTick,
                        actor = _replacementActor, hero = ReplacementHero, tick = _replacementTick, requestTick = _requestTick } : null,
                    comparisonSamples = _comparisonSamples, comparisonLead = _comparisonLead, comparisonStatus = _feature.ComparisonStatus,
                    presentations = _presentations, unpaired = _unpaired, outOfDate = _outOfDate,
                    comparisonActor = session.Scope.ActorId, comparisonMaxDistance = _comparisonMaxDistance, stoppedDistance = _stop.Distance,
                    stoppedRevision = _stop.Revision, stoppedActor = _stop.Actor, stoppedSamples = _stop.Samples, stoppedConfirmed = _stop.Confirmed,
                    comparisonTintVerified = _tintVerified, modelWaitReason = _modelWait,
                    modelReadyTick = _modelReadyTick, bothModelsReadyTick = _bothModelsReadyTick,
                    remoteObservation = new {
                        firstHudTick = _remoteCycles.FirstOrDefault()?.firstHudTick ?? 0,
                        firstExpiryTick = _remoteCycles.FirstOrDefault()?.firstExpiryTick ?? 0,
                        firstFallbackTick = _remoteCycles.FirstOrDefault()?.firstFallbackTick ?? 0,
                        firstPredictionAfterExpiryTick = _remoteCycles.FirstOrDefault()?.firstPredictionAfterExpiryTick ?? 0,
                        firstTintedPairAfterExpiryTick = _remoteCycles.FirstOrDefault()?.firstTintedPairAfterExpiryTick ?? 0,
                        lastAuthorityTick = session.AuthorityTick, cycles = _remoteCycles
                    },
                    success = passed, recipe = _options.StateSyncRecipe, caster, published = _published, active = _active,
                    movementOnly = _options.StateSyncMovement, movePulses = _movePulses, rebasedMoves = _rebasedMoves,
                    movementUpdatePublications = _movementUpdatePublications,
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
                if (WaitForModels && !_bothModelsReady.HasValue)
                    throw new InvalidOperationException($"Comparison readiness timeout: localTint={_tintVerified}, pairs={_comparisonSamples}, status={_feature.ComparisonStatus}.");
                if (_options.CompareWorlds && _comparisonSamples == 0)
                    throw new InvalidOperationException("No comparison samples: " + _feature.ComparisonStatus);
                if (!passed && _options.StateSyncMovement)
                    throw new InvalidOperationException($"Movement evidence missing: published={_published}, pulses={_movePulses}, moving={_moving}, reversed={_reversed}, " +
                        $"stopFrame={_stopFrame}, displacement={_maxDisplacement}, pending={session.PendingCount}, terminal={session.TerminalThrough}/{session.LastInputSequence}, lastMove={_lastMoveSequence}.");
                if (!passed) throw new InvalidOperationException($"StateSync evidence missing: publish={_published}, active={_active}, pending={_pendingReplay}, unconfirmed={_predictedBeforeConfirmation}, HUD={_localHud}/{_remoteHud}, " +
                    $"inputAllowed={_context.CanSubmitGameplayInput}, terminal={session.TerminalThrough}/{session.LastInputSequence}, barrier={session.HasInputBarrier}, " +
                    $"moves={_movePulses}, stops={_moveStops.Count}, casts={_casts}, replacement={_replacementActor}, comparison={_feature.ComparisonStatus}.");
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

            private bool CaptureMovementRecovery => _options.StateSyncMovement && _options.TraceStateSyncDispatch &&
                _options.Role == _options.StateSyncCaster;

            /// <summary>
            /// 从本地主控候选的类型化观测生成有限的专项报告；不将渲染帧采样当作完整恢复历史。
            /// </summary>
            private void SampleMovementRecovery(
                LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
                string observationPoint = "Update")
            {
                var revision = session.AuthorityRevision;
                if (revision == 0) return;
                var deferred = session.DeferredRevision == revision;
                var evidence = session.LastRecoveryEvidence;
                var published = session.PublishedRevision == revision;
                var failure = session.LastRecoveryFailure;
                var scope = session.Scope;
                var key = (scope.ActorId, scope.EntityVersion, revision, published, deferred, failure);
                if (_lastRecoveryDiagnostic == key) return;
                _lastRecoveryDiagnostic = key;

                if (!published || evidence?.Revision != revision) evidence = null;
                var import = evidence?.CompareImport((tick, expected, actual) =>
                    expected.Tick != tick ? null : actual.Tick == tick &&
                    expected.Position.X == actual.Position.X && expected.Position.Z == actual.Position.Z) ?? "NotComparable";
                var ledger = evidence?.CompareLedger(session.LastReplay) ?? ("NotComparable", (int?)null, (long?)null, (long?)null);
                var replayStatus = evidence == null ? "NotVerified" : session.LastReplay.Count == 0 ? "NotRequired" : "NotVerified";
                var stage = deferred && !published ? "Deferred" : !published ? "NotCurrentlyPublished" : import == "Different" ? "BaselineImport" :
                    ledger.Item1 == "Different" ? "InputLedger" : failure != LocalStateSyncCastRecoveryFailure.None
                        ? "RecoveryFailure" : import != "Matched" || ledger.Item1 != "Matched" || replayStatus == "NotVerified"
                            ? "EvidenceIncomplete" : "NoVerifiedDifference";
                var line = Newtonsoft.Json.Linq.JObject.FromObject(new {
                    schemaVersion = 2, observationPoint, scope.Generation, scope.WorldId, scope.PlayerId, scope.ActorId, scope.EntityVersion, scope.InputGeneration, scope.Stream,
                    worldIdKey = scope.WorldId.ToString(CultureInfo.InvariantCulture),
                    snapshot = revision, baselineTick = session.AuthorityTick, targetTick = evidence?.TargetTick,
                    terminalThrough = evidence?.TerminalThrough, lastInputSequence = session.LastInputSequence, published, deferred, failure = failure.ToString(), stage,
                    baselineImport = new {
                        status = import, projection = "LocalPositionXZ",
                        expected = evidence == null ? null : new { evidence.Authority.Tick, evidence.Authority.Position.X, evidence.Authority.Position.Z },
                        imported = evidence?.ImportObserved != true ? null : new { evidence.Imported.Tick, evidence.Imported.Position.X, evidence.Imported.Position.Z }
                    },
                    ledger = new { status = ledger.Item1, tick = ledger.Item2, expectedSequence = ledger.Item3,
                        actualSequence = ledger.Item4, expectedCount = evidence?.ExpectedInputs?.Count,
                        reason = ledger.Item1 != "NotComparable" ? null : evidence == null ? "NoPublishedEvidence" :
                            evidence.ExpectedInputs == null ? "NotOriginalTickReplay" : "IncompleteReplayWindow" },
                    replay = new { status = replayStatus, reason = replayStatus != "NotVerified" ? null : deferred ? "RecoveryDeferred" :
                        evidence == null ? "NoPublishedEvidence" : "NoIndependentInputHistory",
                        ticks = evidence == null ? 0 : session.LastReplay.Count }
                });
                if (_recoveryDiagnosticSamples.Count == RecoveryDiagnosticSampleLimit)
                {
                    _recoveryDiagnosticSamples.Dequeue();
                    _discardedRecoveryDiagnosticSamples++;
                }
                _recoveryDiagnosticSamples.Enqueue(new MovementRecoverySample(scope, evidence, session.LastInputSequence,
                    session.LastReplay, line));
                if (stage == "BaselineImport" || stage == "InputLedger")
                    _firstRecoveryDifference ??= line.ToString(Formatting.None);
            }

            private sealed class MovementRecoverySample
            {
                internal readonly LocalStateSyncCastScope Scope;
                internal readonly LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>.RecoveryEvidence? Evidence;
                internal readonly long LastInputSequence;
                internal readonly IReadOnlyList<(int Tick, long? Input, LocalStateSyncBattleCastObservation State, string Rejection,
                    IReadOnlyList<LocalStateSyncTickCommand> Commands)> Steps;
                internal readonly Newtonsoft.Json.Linq.JObject Row;

                internal MovementRecoverySample(LocalStateSyncCastScope scope,
                    LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>.RecoveryEvidence? evidence,
                    long lastInputSequence, IReadOnlyList<(int Tick, long? Input, LocalStateSyncBattleCastObservation State,
                        string Rejection, IReadOnlyList<LocalStateSyncTickCommand> Commands)> steps, Newtonsoft.Json.Linq.JObject row)
                {
                    Scope = scope;
                    Evidence = evidence;
                    LastInputSequence = lastInputSequence;
                    Steps = steps;
                    Row = row;
                }

                internal void CompareLaterAuthority(ILookup<int, MovementRecoverySample> references)
                {
                    var evidence = Evidence;
                    if (evidence == null || Steps.Count == 0) return;
                    if (evidence.ExpectedInputs?.Count != 0 || LastInputSequence != evidence.TerminalThrough)
                    {
                        Row["authorityReference"] = Newtonsoft.Json.Linq.JObject.FromObject(new {
                            status = "NotComparable", reason = "UnprovenInputHistory", ticks = Steps.Count, matchedTicks = 0
                        });
                        return;
                    }
                    object? firstDifference = null;
                    var result = evidence.CompareReplay(Steps, (tick, actual) =>
                    {
                        var matches = references[tick].Where(reference => Scope.Matches(in reference.Scope) &&
                            reference.Evidence!.Revision > evidence.Revision && reference.Evidence.Authority.Tick == tick &&
                            reference.Evidence.TerminalThrough == evidence.TerminalThrough &&
                            reference.LastInputSequence == evidence.TerminalThrough).Take(2).ToArray();
                        if (matches.Length != 1 || actual.Tick != tick) return null;
                        var reference = matches[0].Evidence!;
                        var expected = reference.Authority.Position;
                        var equal = expected.X == actual.Position.X && expected.Z == actual.Position.Z;
                        if (!equal) firstDifference ??= new { tick, snapshot = reference.Revision,
                            expected = new { expected.X, expected.Z }, actual = new { actual.Position.X, actual.Position.Z } };
                        return equal;
                    });
                    Row["authorityReference"] = Newtonsoft.Json.Linq.JObject.FromObject(new {
                        status = result.Status, reason = result.Reason, ticks = result.Ticks, matchedTicks = result.MatchedTicks,
                        firstDifferentTick = result.FirstDifferentTick, firstUncomparableTick = result.FirstUncomparableTick,
                        firstDifference, projection = "LocalPositionXZ", reference = "LaterCommittedAuthorityNoNewLocalInput"
                    });
                }
            }

            private void FlushMovementRecovery()
            {
                if (_recoveryDiagnosticSamples.Count == 0) return;
                var references = _recoveryDiagnosticSamples.Where(sample => sample.Evidence != null)
                    .ToLookup(sample => sample.Evidence!.BaselineTick);
                foreach (var sample in _recoveryDiagnosticSamples) sample.CompareLaterAuthority(references);
                foreach (var sample in _recoveryDiagnosticSamples)
                {
                    if (sample.Evidence == null) continue;
                    sample.Row["replaySteps"] = Newtonsoft.Json.Linq.JArray.FromObject(sample.Steps.Select(step => new {
                        tick = step.Tick, observationTick = step.State.Tick, x = step.State.Position.X, z = step.State.Position.Z,
                        rejection = step.Rejection, commands = step.Commands.Select(command => new {
                            command.Sequence, originalTick = command.Tick, command.EntityVersion, isMove = command.Move.HasValue
                        }).ToArray()
                    }).ToArray());
                }
                using var writer = File.CreateText(_options.ResultPath + ".recovery-diagnostic.jsonl");
                writer.WriteLine(JsonConvert.SerializeObject(new {
                    schemaVersion = 2, kind = "summary", sampleCoverage = "PublicationAndProbeFrameSampled",
                    authorityReferenceCoverage = "RetainedProbeSamplesOnly",
                    evictedSamples = _discardedRecoveryDiagnosticSamples, firstObservedDifference = _firstRecoveryDifference != null
                }));
                if (_firstRecoveryDifference != null)
                    writer.WriteLine("{\"kind\":\"firstObservedDifference\",\"sample\":" + _firstRecoveryDifference + "}");
                foreach (var sample in _recoveryDiagnosticSamples) writer.WriteLine(sample.Row.ToString(Formatting.None));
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
                if (_options.StateSyncReplaceHero)
                    options.ServiceBuilder.RegisterInstance<IMobaGameStartPort>(new LocalStateSyncBattleCastWorld.CommittedRosterStart());
                var servicesMs = watch.Elapsed.TotalMilliseconds;
                var recipe = StateSyncRecipe(_options.StateSyncRecipe, _options.StateSyncMovement || _options.StateSyncMoveCast);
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

            private readonly StopEvidence _stop = new();

            internal static void PollNetwork(BattleContext context, ClientOptions options, ref string revisionApplied, ref int denials)
            {
                if (options.DelaySweep)
                {
                    var sweep = options.Sweep;
                    if (sweep.Completed || sweep.Revision.ToString(CultureInfo.InvariantCulture) == revisionApplied) return;
                    ApplyNetwork(context, options, ref revisionApplied, new NetworkControl {
                        Revision = sweep.Revision, ReceiveLatencyMs = sweep.Latency, Seed = 41 });
                    sweep.Applied();
                    return;
                }
                if (string.IsNullOrEmpty(options.NetworkControlPath) || !File.Exists(options.NetworkControlPath)) return;
                NetworkControl? command;
                /*
                 * 热调文件可能正在被本地工具替换或写入；下一次轮询重读完整命令，
                 * 不发布半份参数，也不因暂态短读终止联网验收。
                 */
                try { command = JsonConvert.DeserializeObject<NetworkControl>(File.ReadAllText(options.NetworkControlPath)); }
                catch (UnauthorizedAccessException) when (denials < 3)
                {
                    denials++;
                    return;
                }
                catch (IOException) { return; }
                catch (JsonException) { return; }
                denials = 0;
                if (command == null) return;
                ApplyNetwork(context, options, ref revisionApplied, command);
            }

            private static void ApplyNetwork(BattleContext context, ClientOptions options, ref string revisionApplied, NetworkControl command)
            {
                var revision = command.Revision.ToString(CultureInfo.InvariantCulture);
                if (command.Revision <= (int.TryParse(revisionApplied, out var previous) ? previous : 0)) return;
                if (command.SendLatencyMs < 0 || command.SendLatencyMs > 60000 ||
                    command.ReceiveLatencyMs < 0 || command.ReceiveLatencyMs > 60000 ||
                    command.JitterMs < 0 || command.JitterMs > 60000 || command.Revision <= 0)
                    throw new InvalidOperationException("Invalid network control.");
                var condition = context.NetworkCondition;
                if (condition?.HasPipeline != true) throw new InvalidOperationException("The battle connection has no conditioning pipeline.");
                condition.UpdateScenario(new NetworkConditionScenario(NetworkConditionProfile.Ideal,
                    new NetworkConditionScenario.Phase(0, long.MaxValue, new NetworkConditionProfile(command.SendLatencyMs, command.JitterMs, 0, 0, 0), NetworkConditionDirection.Outbound),
                    new NetworkConditionScenario.Phase(0, long.MaxValue, new NetworkConditionProfile(command.ReceiveLatencyMs, command.JitterMs, 0, 0, 0), NetworkConditionDirection.Inbound)), command.Seed);
                revisionApplied = revision;
                File.AppendAllText(options.ResultPath + ".network.jsonl", JsonConvert.SerializeObject(new {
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
                _feature.StateComparisonPresented -= SampleComparison;
                _recovery.NetworkHudInputSampling -= TrySubmitComparisonCast;
                _recovery.NetworkCandidatePublished -= SampleCastReplay;
                _recovery.NetworkCandidatePublished -= SampleMovementPublication;
                _recovery.NetworkHudInputSampling -= TryStartMovement;
                _cueSubscription?.Dispose();
                _recovery.BeginMoveTrace = null;
                _recovery.ExperimentStartLast = false;
                FlushRoundTrips();
                try
                {
                    if (_moving) { _context.SetHudMove(0f, 0f); _context.EndHudMove(); }
                    FlushMovementRecovery();
                    FlushMovementRebaseReports();
                    FlushCandidateDiagnostics();
                }
                finally
                {
                    if (_session != null)
                    {
                        _session.UsageTrace = null;
                        _session.CaptureRecoveryEvidence = false;
                    }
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

        private sealed class ReceiveDelaySweep
        {
            private static readonly int[] Latencies = { 0, 90, 180, 0 };
            private int _phase, _firstConfirmed, _lastConfirmed, _samples, _lead;
            private float _distance;
            private double? _started;
            private bool _applied;

            internal int Revision => _phase + 1;
            internal int Latency => Latencies[_phase];
            internal bool Completed => _phase == Latencies.Length;
            internal void Applied() => _applied = true;

            internal void Observe(string resultPath, int actor, int confirmed, int predicted, float distance)
            {
                if (!_applied || Completed || confirmed <= _lastConfirmed) return;
                var now = Time.realtimeSinceStartupAsDouble;
                _started ??= now;
                var elapsed = now - _started.Value;
                if (elapsed < 0.25) return;
                if (_samples == 0) _firstConfirmed = confirmed;
                _lastConfirmed = confirmed;
                _samples++;
                _lead = Math.Max(_lead, predicted - confirmed);
                _distance = Mathf.Max(_distance, distance);
                if (elapsed < 0.55 || _samples < 3) return;
                File.AppendAllText(resultPath + ".sweep.jsonl", JsonConvert.SerializeObject(new {
                    Revision, Latency, actor, samples = _samples, firstConfirmed = _firstConfirmed,
                    lastConfirmed = confirmed, lead = _lead, maxDistance = _distance, elapsed
                }) + Environment.NewLine);
                _phase++;
                _applied = false;
                _started = null;
                _samples = _lead = 0;
                _distance = 0f;
            }
        }
    }
}
