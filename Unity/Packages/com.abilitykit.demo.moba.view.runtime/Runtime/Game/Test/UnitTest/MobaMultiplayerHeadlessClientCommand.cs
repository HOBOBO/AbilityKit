#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Demo.Common.Gameplay;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Common.Rooms;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Starter;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Battle.Component;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Battle.Presentation.Features.Loading;
using AbilityKit.Game.Battle.Shared.Assets;
using ProjectileEventData = AbilityKit.Demo.Moba.Share.ProjectileEventData;
using AbilityKit.Protocol.Moba;
using AbilityKit.Game.Flow;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Room;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using AbilityKit.World.ECS;
using Object = UnityEngine.Object;

namespace AbilityKit.Game.Test.UnitTest
{
    /// <summary>
    /// Runs one side of the formal MOBA multiplayer flow in a batch-mode Unity Editor.
    /// The PowerShell coordinator starts this command twice and supplies a shared room file
    /// plus a movement signal after both clients have entered the same battle.
    /// </summary>
    [InitializeOnLoad]
    public static partial class MobaMultiplayerHeadlessClientCommand
    {
        private const string StarterScenePath = "Assets/Scenes/" + DemoSceneRoutes.Starter + ".unity";
        private const string RunningKey = "AbilityKit.MobaMultiplayerHeadless.Running";
        private const string OptionsKey = "AbilityKit.MobaMultiplayerHeadless.Options";
        private static readonly TimeSpan StateWriteInterval = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan SoloLobbyObservationDuration = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan SkillObservationDuration = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan MovementApproachTimeout = TimeSpan.FromSeconds(12);
        private const float SkillLaneMaxDistance = 8f;
        private const float MovementStopDistance = SkillLaneMaxDistance - 1f;
        private static readonly TimeSpan MovementCatchUpTimeout = TimeSpan.FromSeconds(20);
        private const int SkillSettleRequiredFrames = 30;
        private const float SkillSettlePositionEpsilon = 0.02f;
        private const float KnockupObservationThreshold = 0.20f;
        private const float KnockupLandingEpsilon = 0.10f;
        private const float DamageObservationThreshold = 0.01f;
        private static readonly TimeSpan PauseFreezeObservationDuration = TimeSpan.FromSeconds(1.5);
        private static readonly TimeSpan PausePredictionSettleDuration = TimeSpan.FromSeconds(0.6);

        private static ClientOptions? _options;
        private static CancellationTokenSource? _lifetime;
        private static MultiplayerRoomFlowController? _controller;
        private static ClientRoomStore? _roomStore;
        private static ClientRoomPushSynchronizer? _pushSynchronizer;
        private static BattleGatewayConfigSO? _gatewayConfig;
        private static GameFlowDomain? _flow;
        private static IMultiplayerGatewayDiagnostics? _gatewayDiagnostics;
        private static Task? _operation;
        private static Task? _starterOperation;
        private static StarterController? _starterController;
        private static ClientStage _stage;
        private static string _stageDetail = string.Empty;
        private static DateTime _deadlineUtc;
        private static DateTime _gatewayConnectedUtc;
        private static DateTime _soloLobbyObservationStartedUtc;
        private static DateTime _movementStartedUtc;
        private static DateTime _skillStartedUtc;
        private static DateTime _nextStateWriteUtc;
        private static int _battleBaselineFrame;
        private static Vector3 _ownerBaselinePosition;
        private static bool _hasOwnerBaseline;
        private static DateTime _movementStoppedUtc;
        private static bool _movementValidated;
        private static bool _hasMovementProgress;
        private static float _lastMovementProgress;
        private static float _maxBackwardMovement;
        private static int _consecutiveBackwardFrames;
        private static int _maxConsecutiveBackwardFrames;
        private static int _movementLastObservedFrame;
        private static int _movementSampleCount;
        private static bool _soloLobbyVerified;
        private static Vector3 _skillBaselinePosition;
        private static float _maxSkillDisplacement;
        private static bool _skillValidated;
        private static bool _frameReplacementRequested;
        private static int _replacementFrame;
        private static int _replacementActorId;
        private static bool _replacementTintVerified;
        private static int _comparisonRenderFrame = -1;
        private static int _framePairs, _frameLead;
        private static string _frameNetworkRevision = string.Empty;
        private static int _frameReadDenials;
        private static readonly StopEvidence FrameStop = new();
        private static int _acceptedBeforeStop, _movementActor;
        private sealed class StopEvidence
        {
            internal string Revision = string.Empty;
            internal int Samples, Confirmed, Actor;
            internal float? Distance;

            internal void Reset()
            {
                Revision = string.Empty;
                Samples = Confirmed = Actor = 0;
                Distance = null;
            }

            internal void Observe(string revision, int actor, int confirmed, float distance)
            {
                if (Revision != revision || Actor != actor || confirmed < Confirmed) Reset();
                Revision = revision;
                Actor = actor;
                Distance = distance;
                if (!(distance >= 0f && distance <= 0.02f)) Samples = 0;
                else if (confirmed > Confirmed) Samples++;
                Confirmed = confirmed;
            }
        }
        private static int _replacementSkillId, _replacementSkillFrame, _replacementSubmitCount;
        private static bool _replacementSkillSent, _frameTintVerified;
        private static float _frameDistance;
        private static DateTime _replacementPresentationDeadline;
        private static bool VerifyFrameReplacement => Environment.GetEnvironmentVariable("ABILITYKIT_MOBA_FRAME_REPLACEMENT_SMOKE") == "1";
        private static Vector3 _skillLastPosition;
        private static Vector3 _skillLastRuntimePosition;
        private static int _skillLastObservedFrame;
        private static int _skillStableFrameCount;
        private static bool _hasSkillLastPosition;
        private static int _skillTargetActorId;
        private static float _skillTargetBaselineHp;
        private static float _skillTargetMinimumHp;
        private static Vector3 _skillTargetBaselineRuntimePosition;
        private static Vector3 _skillTargetBaselinePresentedPosition;
        private static float _skillTargetMaxRuntimeY;
        private static float _skillTargetMaxPresentedY;
        private static bool _skillTargetRuntimeKnockupObserved;
        private static bool _skillTargetPresentedKnockupObserved;
        private static bool _skillTargetLanded;
        private static bool _skillTargetPresentedSampleObserved;
        private static DateTime _pauseStartedUtc;
        private static int _pausedAtFrame;
        private static int _pauseSettleFrame;
        private static DateTime _pauseSettleSampledAtUtc;
        private static int _resumedAtFrame;
        private static bool _pauseResumeValidated;
        private static DateTime _memberWaitStartedUtc;
        private static int _memberFrameAtWaitStart;
        private static bool _coldRecoveryObserved;
        private static bool _coldInputFreezeObserved;
        private static DateTime _completionSettleStartedUtc;
        private static IDisposable _projectileEventSubscription;
        private static readonly List<string> _skillProjectileEvents = new List<string>(32);

        static MobaMultiplayerHeadlessClientCommand()
        {
            EditorApplication.update -= ContinueInPlayMode;
            EditorApplication.update += ContinueInPlayMode;

            if (SessionState.GetBool(RunningKey, false))
            {
                TryRestoreOptions();
            }
        }

        public static void Run()
        {
            try
            {
                var options = ClientOptions.Parse(Environment.GetCommandLineArgs());
                Directory.CreateDirectory(Path.GetDirectoryName(options.StatePath)!);
                Directory.CreateDirectory(Path.GetDirectoryName(options.ResultPath)!);
                Directory.CreateDirectory(Path.GetDirectoryName(options.EventLogPath)!);
                Directory.CreateDirectory(Path.GetDirectoryName(options.RoomPath)!);
                Directory.CreateDirectory(Path.GetDirectoryName(options.SkillSignalPath)!);

                SessionState.SetBool(RunningKey, true);
                SessionState.SetString(OptionsKey, JsonConvert.SerializeObject(options));
                ResetRuntime(options);

                var scene = EditorSceneManager.OpenScene(StarterScenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                {
                    throw new InvalidOperationException("Multiplayer starter scene could not be opened.");
                }

                WriteState(force: true);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception exception)
            {
                Finish(false, "Failed to start headless client: " + exception);
            }
        }

        private static void ContinueInPlayMode()
        {
            if (!SessionState.GetBool(RunningKey, false) ||
                !EditorApplication.isPlaying ||
                EditorApplication.isPaused)
            {
                return;
            }

            try
            {
                if (_options == null && !TryRestoreOptions())
                {
                    throw new InvalidOperationException("Headless client options were lost across domain reload.");
                }

                if (_deadlineUtc == default)
                {
                    _deadlineUtc = DateTime.UtcNow.AddSeconds(_options!.TimeoutSeconds);
                }
                if (DateTime.UtcNow > _deadlineUtc)
                {
                    throw new TimeoutException("Headless multiplayer client timed out. " + BuildDiagnostic());
                }

                Tick();
                WriteState(force: false);
            }
            catch (Exception exception)
            {
                Finish(false, exception + " | " + BuildDiagnostic());
            }
        }

        private static void Tick()
        {
            if (_stage == ClientStage.WaitingForStarter ||
                _stage == ClientStage.StartingFromStarter)
            {
                TickStarterLaunch();
                return;
            }

            var activeScene = SceneManager.GetActiveScene();
            if (!string.Equals(activeScene.name, DemoSceneRoutes.Moba, StringComparison.Ordinal))
            {
                SetStage(
                    ClientStage.WaitingForEntry,
                    $"waiting for MOBA gameplay scene '{DemoSceneRoutes.Moba}' (active='{activeScene.name}')");
                return;
            }

            if (!GameEntry.IsInitialized)
            {
                SetStage(ClientStage.WaitingForEntry, "waiting for GameEntry after Starter launch");
                return;
            }

            var entry = GameEntry.Instance;
            if (_options!.RunMode == ClientRunMode.StateSyncPrediction) ConfigureStateSyncPrediction(entry);
            _controller ??= entry.Get<MultiplayerRoomFlowController>();
            _roomStore ??= entry.Get<ClientRoomStore>();
            _pushSynchronizer ??= entry.Get<ClientRoomPushSynchronizer>();
            _gatewayConfig ??= entry.Get<BattleGatewayConfigSO>();
            _flow ??= entry.Get<GameFlowDomain>();
            _gatewayDiagnostics ??= entry.Get<IMultiplayerGatewayDiagnostics>();
            var gateway = _gatewayDiagnostics;

            if (_options!.RunMode == ClientRunMode.ColdReconnect &&
                entry.TryGet(out BattleContext coldObservationContext) &&
                MobaBattlePauseController.IsRecovering)
            {
                _coldRecoveryObserved = true;
                if (!coldObservationContext.CanSubmitGameplayInput)
                {
                    _coldInputFreezeObserved = true;
                }
            }

            if (_movementStartedUtc != default && entry.TryGet(out BattleContext trajectoryContext))
            {
                ObserveMovementTrajectory(trajectoryContext);
            }
            if (_skillStartedUtc != default && entry.TryGet(out BattleContext skillTrajectoryContext))
            {
                ObserveSkillTrajectory(skillTrajectoryContext);
            }

            if (_options!.CompareWorlds && _options.RunMode != ClientRunMode.StateSyncPrediction &&
                entry != null && entry.TryGet(out BattleContext comparisonContext) && comparisonContext != null)
            {
                if (_options.RunMode != ClientRunMode.ColdReconnect && _movementStartedUtc != default &&
                    _comparisonRenderFrame != Time.frameCount && (_options.DelaySweep || !string.IsNullOrEmpty(_options.NetworkControlPath)))
                    StateSyncPredictionProbe.PollNetwork(comparisonContext, _options, ref _frameNetworkRevision, ref _frameReadDenials);
                SampleSettledComparison(comparisonContext);
            }
            switch (_stage)
            {
                case ClientStage.WaitingForEntry:
                case ClientStage.WaitingForGateway:
                    if (gateway.ConnectionState != ConnectionState.Connected)
                    {
                        SetStage(ClientStage.WaitingForGateway, gateway.ConnectionState.ToString());
                        return;
                    }

                    if (_gatewayConnectedUtc == default)
                    {
                        _gatewayConnectedUtc = DateTime.UtcNow;
                        SetStage(ClientStage.WaitingForGateway, "connected; allowing formal lobby initialization");
                        return;
                    }

                    if (DateTime.UtcNow - _gatewayConnectedUtc < TimeSpan.FromMilliseconds(750)) return;
                    if (_options!.RunMode == ClientRunMode.ColdReconnect)
                    {
                        SetStage(
                            ClientStage.WaitingForBattle,
                            "authenticated after process restart; formal lobby is restoring the active battle");
                        return;
                    }
                    BeginRoomOperation();
                    return;

                case ClientStage.WaitingForRoom:
                    if (_options!.Role == ClientRole.Member && _operation == null)
                    {
                        if (!TryReadRoomId(out var roomId)) return;
                        StartOperation(
                            JoinAndPrepareAsync(roomId),
                            ClientStage.JoiningRoom,
                            "joining and preparing " + roomId);
                    }
                    return;

                case ClientStage.CreatingRoom:
                case ClientStage.JoiningRoom:
                    if (!CompleteOperation()) return;
                    if (string.IsNullOrWhiteSpace(_controller!.CurrentRoomId))
                    {
                        throw new InvalidOperationException("Room operation completed without an authoritative room id.");
                    }
                    if (_options!.Role == ClientRole.Owner)
                    {
                        _soloLobbyObservationStartedUtc = default;
                        SetStage(
                            ClientStage.ObservingSoloLobby,
                            "verifying owner remains in a one-player lobby before room publication");
                        return;
                    }
                    SetStage(
                        ClientStage.WaitingAllReady,
                        "joined room with the externally driven default loadout");
                    return;

                case ClientStage.ObservingSoloLobby:
                    ObserveSoloLobbyBeforePublication();
                    return;

                case ClientStage.WaitingAllReady:
                    if (_operation != null && !CompleteOperation()) return;
                    if (_controller!.CurrentState == MultiplayerRoomFlowState.Failed)
                    {
                        throw new InvalidOperationException("Room flow failed: " + _controller.LastError);
                    }
                    if (_controller.CurrentState != MultiplayerRoomFlowState.InLobby)
                    {
                        SetStage(ClientStage.WaitingForBattle, "loading started; waiting for battle entry");
                        return;
                    }
                    var players = _controller.CurrentSnapshot?.Players;
                    if (players == null || players.Count < 2 || players.Any(player => !player.LobbyReady))
                    {
                        SetStage(
                            ClientStage.WaitingAllReady,
                            $"waiting for two ready players ({players?.Count ?? 0}/2 joined)");
                        return;
                    }
                    if (_options!.Role == ClientRole.Member)
                    {
                        SetStage(
                            ClientStage.WaitingAllReady,
                            "both players ready; waiting for room owner to start loading");
                        return;
                    }
                    StartOperation(
                        _controller.BeginLoadingAsync(_lifetime!.Token),
                        ClientStage.StartingMatch,
                        "room owner starting the match");
                    return;

                case ClientStage.StartingMatch:
                    if (!CompleteOperation()) return;
                    SetStage(ClientStage.WaitingForBattle, "loading started; waiting for battle entry");
                    return;

                case ClientStage.WaitingForBattle:
                    if (_flow?.IsFaulted == true)
                        throw new InvalidOperationException("Battle flow faulted during formal room startup.");
                    if (_controller!.CurrentState == MultiplayerRoomFlowState.Failed)
                    {
                        throw new InvalidOperationException("Room flow failed: " + _controller.LastError);
                    }
                    if (_flow!.CurrentBattlePhase != MobaBattleState.InMatch ||
                        !entry.TryGet(out BattleContext context) ||
                        context.LastFrame <= 0 ||
                        !TryGetOwnerRuntimePosition(context, out _ownerBaselinePosition, out _))
                    {
                        return;
                    }

                    _hasOwnerBaseline = true;
                    _battleBaselineFrame = context.LastFrame;
                    if (_options!.RunMode == ClientRunMode.ColdReconnect)
                    {
                        SetStage(
                            ClientStage.WaitingForColdRecovery,
                            "restored battle world is observable; validating frame-0 lockstep catch-up");
                        return;
                    }
                    if (context.SettledFrames is { } liveSettled)
                    {
                        if (liveSettled.Fault is { } liveSettledFault)
                            throw new InvalidOperationException($"Settled frame stream failed: {liveSettledFault}");
                        if (!liveSettled.CanSubmit || liveSettled.Receiver.LastConsumedFrame < liveSettled.Receiver.TargetFrame)
                            return;
                    }
                    if (_options.RunMode != ClientRunMode.StateSyncPrediction) ValidateComparisonViews(context);
                    SetStage(ClientStage.BattleReady, "battle context, both runtime player actors, and live input are ready");
                    return;

                case ClientStage.BattleReady:
                    if (!File.Exists(_options!.MovementSignalPath)) return;
                    if (_lobbyRound > 1 && !BothStateSyncClientsReady("entered")) return;
                    var movementContext = RequireBattleContext(entry);
                    if (movementContext.SettledFrames?.Fault is { } settledFault)
                        throw new InvalidOperationException($"Settled frame stream failed: {settledFault}");
                    if (!movementContext.CanSubmitGameplayInput) return;
                    if (_options.RunMode == ClientRunMode.StateSyncPrediction)
                    {
                        _stateSyncPrediction = new StateSyncPredictionProbe(movementContext, _options.ForLobbyRound(_lobbyRound));
                        SetStage(ClientStage.ObservingStateSyncPrediction, "formal network HUD prediction and committed snapshot recovery");
                        return;
                    }
                    if (_options.RunMode == ClientRunMode.SummonRejection)
                    {
                        _summonRejection = new SummonRejectionProbe(movementContext, _options);
                        SetStage(ClientStage.ObservingSummonRejection, "observing keyed summon prediction and authority rejection");
                        return;
                    }
                    if (movementContext.Plan.Sync.SyncMode != BattleSyncMode.Lockstep)
                    {
                        throw new InvalidOperationException(
                            $"FrameSync headless probe requires Lockstep, got {movementContext.Plan.Sync.SyncMode}.");
                    }
                    if (!VerifyNetworkHud(movementContext)) return;
                    _movementActor = movementContext.LocalActorId;
                    _movementStartedUtc = DateTime.UtcNow;
                    if (_options.CompareWorlds)
                        StateSyncPredictionProbe.PollNetwork(movementContext, _options, ref _frameNetworkRevision, ref _frameReadDenials);
                    movementContext.BeginHudMove();
                    movementContext.SetHudMove(
                        _options.Role == ClientRole.Owner ? 1f : -1f,
                        -1f);
                    SetStage(
                        ClientStage.MovingPlayers,
                        _options.Role == ClientRole.Owner
                            ? "moving owner toward the collision lane"
                            : "moving member toward the collision lane");
                    return;

                case ClientStage.ObservingSummonRejection:
                    if (_summonRejection!.Tick())
                        Finish(true, "Verified the settled summon rejection and recorded the entity roster at the rejected frame.");
                    return;

                case ClientStage.ObservingStateSyncPrediction:
                    if (!_stateSyncPrediction!.Tick()) return;
                    if (_lobbyRound == _options!.StateSyncLobbyRounds)
                    {
                        Finish(true, "StateSync formal network prediction evidence passed.");
                        return;
                    }
                    SetStage(ClientStage.WaitingForPeerExit, $"round {_lobbyRound} passed; waiting for peer");
                    return;

                case ClientStage.WaitingForPeerExit:
                    if (!BothStateSyncClientsReady("passed")) return;
                    _returnRoomId = _controller!.CurrentRoomId;
                    _returnPlayerId = _controller.LocalPlayerId;
                    _flow!.ReturnToBoot();
                    SetStage(ClientStage.ReturningToLobby, $"leaving round {_lobbyRound} for lobby");
                    return;

                case ClientStage.ReturningToLobby:
                    if (_flow!.IsFaulted) throw new InvalidOperationException("StateSync lobby return faulted.");
                    if (_flow.CurrentPhase != MobaRootState.Lobby || entry.TryGet(out BattleContext _)) return;
                    _stateSyncPrediction!.Dispose();
                    _stateSyncPrediction = null;
                    _controller!.Cancel();
                    _hudCheck = _hudConfirmed = 0;
                    _hudDeadline = default;
                    _hasOwnerBaseline = false;
                    _battleBaselineFrame = 0;
                    SetStage(ClientStage.WaitingForLobbyPeer, $"round {_lobbyRound} detached; in lobby");
                    return;

                case ClientStage.WaitingForLobbyPeer:
                    if (!BothStateSyncClientsReady("lobby")) return;
                    _lobbyRound++;
                    StartOperation(_controller!.RestoreAsync(BuildLaunchSpec(), _returnPlayerId, _lifetime!.Token),
                        ClientStage.RestoringActiveRoom, $"restoring {_returnRoomId} for round {_lobbyRound}");
                    return;

                case ClientStage.RestoringActiveRoom:
                    if (!CompleteOperation()) return;
                    if (_controller!.CurrentRoomId != _returnRoomId || _controller.LocalPlayerId != _returnPlayerId ||
                        _controller.LastRestoreResult?.NextStep != MultiplayerRoomRestoreNextStep.EnterBattle)
                        throw new InvalidOperationException($"Active room restore failed: {_controller.CurrentState}, {_controller.LastError}");
                    SetStage(ClientStage.WaitingForBattle, $"round {_lobbyRound}: restored original room and player");
                    return;

                case ClientStage.MovingPlayers:
                    var stopContext = RequireBattleContext(entry);
                    var laneDistance = float.NaN;
                    if (TryGetOwnerRuntimePosition(stopContext, out var ownerPosition, out _) &&
                        TryGetSkillTargetState(stopContext, out _, out _, out var targetPosition, out _, out _))
                    {
                        laneDistance = Vector3.Distance(ownerPosition, targetPosition);
                    }
                    var reachedLane = laneDistance <= MovementStopDistance;
                    if (!reachedLane && DateTime.UtcNow - _movementStartedUtc < MovementApproachTimeout) return;
                    _acceptedBeforeStop = BattleFlowDebugProvider.InputSubmissionStats?.AcceptedCount ?? 0;
                    stopContext.SetHudMove(0f, 0f);
                    stopContext.EndHudMove();
                    _movementStoppedUtc = DateTime.UtcNow;
                    if (!reachedLane)
                        throw new TimeoutException(
                            $"Movement did not reach the skill lane. frame={stopContext.LastFrame}, distance={laneDistance:F3}, target={MovementStopDistance:F3}.");
                    SetStage(ClientStage.ObservingMovement, $"movement stopped at distance={laneDistance:F3}; waiting for synchronized settle");
                    return;

                case ClientStage.ObservingMovement:
                    var wait = _options!.Role == ClientRole.Owner
                        ? TimeSpan.FromSeconds(1.2)
                        : TimeSpan.FromSeconds(2.2);
                    if (DateTime.UtcNow - _movementStoppedUtc < wait) return;
                    var observationContext = RequireBattleContext(entry);
                    if (!HasCaughtUpToLastInputAck(observationContext))
                    {
                        if (DateTime.UtcNow - _movementStoppedUtc < wait + MovementCatchUpTimeout) return;

                        TryGetConfirmedFrame(observationContext, out var confirmedFrame);
                        var inputStats = BattleFlowDebugProvider.InputSubmissionStats;
                        throw new TimeoutException(
                            $"Movement authority did not catch up before timeout. " +
                            $"confirmedFrame={confirmedFrame}, " +
                            $"lastInputServerFrame={inputStats?.LastServerFrame ?? 0}.");
                    }

                    ValidateSynchronizedMovement(observationContext);
                    _movementValidated = true;
                    File.WriteAllText(GetOwnObservationSignalPath(), DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    SetStage(ClientStage.WaitingForPeerObservation, "movement validated; waiting for peer observation");
                    return;

                case ClientStage.WaitingForPeerObservation:
                    if (!_movementValidated)
                    {
                        throw new InvalidOperationException("Movement observation barrier entered before local validation.");
                    }
                    if (!File.Exists(_options!.OwnerObservedSignalPath) ||
                        !File.Exists(_options.MemberObservedSignalPath))
                    {
                        return;
                    }
                    if (VerifyFrameReplacement && _options.RunMode == ClientRunMode.ColdRestartSource)
                    {
                        var replaced = RequireBattleContext(entry);
                        if (ObserveFrameReplacement(replaced, allowSubmit: true) &&
                            (!_options.CompareWorlds || ObserveReplacementSkill(entry, replaced) && _replacementTintVerified))
                            BeginColdRestartCheckpoint(entry, $"replacement actor {_replacementActorId} confirmed at frame {_replacementFrame}");
                        return;
                    }
                    SetStage(ClientStage.SkillReady, "movement synchronized; waiting for skill probe barrier");
                    return;

                case ClientStage.SkillReady:
                    if (!File.Exists(_options!.SkillSignalPath)) return;
                    var skillContext = RequireBattleContext(entry);
                    if (!TryGetOwnerPosition(skillContext, out _skillBaselinePosition, out _) ||
                        !TryGetOwnerRuntimePosition(skillContext, out var skillOwnerRuntimePosition, out _))
                    {
                        throw new InvalidOperationException("Owner position is unavailable before skill probe.");
                    }
                    if (!TryGetSkillTargetState(
                            skillContext,
                            out _skillTargetActorId,
                            out _skillTargetBaselineHp,
                            out _skillTargetBaselineRuntimePosition,
                            out _skillTargetBaselinePresentedPosition,
                            out var hasPresentedTarget))
                    {
                        throw new InvalidOperationException("Member target state is unavailable before skill probe.");
                    }
                    if (!hasPresentedTarget)
                    {
                        throw new InvalidOperationException("Member target presentation is unavailable before skill probe.");
                    }
                    _skillTargetMinimumHp = _skillTargetBaselineHp;
                    _skillTargetMaxRuntimeY = _skillTargetBaselineRuntimePosition.y;
                    _skillTargetMaxPresentedY = _skillTargetBaselinePresentedPosition.y;
                    _skillTargetPresentedSampleObserved = true;
                    var skillTargetDistance = Vector3.Distance(
                        skillOwnerRuntimePosition,
                        _skillTargetBaselineRuntimePosition);
                    if (skillTargetDistance > SkillLaneMaxDistance)
                    {
                        throw new InvalidOperationException(
                            $"Skill probe target is outside the stable hit lane. distance={skillTargetDistance:F3}.");
                    }
                    _skillStartedUtc = DateTime.UtcNow;
                    if (_options.Role == ClientRole.Owner)
                    {
                        var skillAimOffset = _skillTargetBaselineRuntimePosition - skillOwnerRuntimePosition;
                        skillContext.SubmitHudSkillAim(
                            slot: 1,
                            aimDx: skillAimOffset.x,
                            aimDz: skillAimOffset.z);
                        SetStage(ClientStage.CastingSkill, "submitting owner skill 1 input toward member runtime position");
                    }
                    else
                    {
                        SetStage(ClientStage.ObservingSkill, "observing owner skill 1 from member client");
                    }
                    return;

                case ClientStage.CastingSkill:
                case ClientStage.ObservingSkill:
                    ValidateSynchronizedSkill(entry);
                    return;

                case ClientStage.WaitingForSkillSettle:
                    if (!ObserveSkillSettle(RequireBattleContext(entry))) return;
                    if (_options!.RunMode == ClientRunMode.ColdRestartSource)
                    {
                        BeginColdRestartCheckpoint(entry, "skill settled");
                        return;
                    }
                    if (_options.Role == ClientRole.Owner)
                    {
                        SetStage(
                            ClientStage.PausingClient,
                            "skill settled; pausing client (closing battle connection) for reconnect demo");
                    }
                    else
                    {
                        _memberWaitStartedUtc = DateTime.UtcNow;
                        _memberFrameAtWaitStart = RequireBattleContext(entry).LastFrame;
                        SetStage(
                            ClientStage.WaitingForOwnerResume,
                            "skill settled; waiting for the owner to pause and resume while the server keeps simulating");
                    }
                    return;

                case ClientStage.PausingClient:
                {
                    var pauseContext = RequireBattleContext(entry);
                    if (!MobaBattlePauseController.Pause(pauseContext))
                    {
                        throw new InvalidOperationException(
                            "Failed to pause the battle: the battle session is unavailable.");
                    }

                    _pausedAtFrame = pauseContext.LastFrame;
                    _pauseStartedUtc = DateTime.UtcNow;
                    SetStage(
                        ClientStage.ObservingPause,
                        $"client paused at frame {_pausedAtFrame}; battle connection closed while the server continues");
                    return;
                }

                case ClientStage.ObservingPause:
                {
                    var pausedContext = BattleFlowDebugProvider.Current;
                    if (pausedContext == null)
                    {
                        throw new InvalidOperationException("Battle context disappeared while paused.");
                    }

                    // 冻结的正确断言对象是"服务器确认帧"：帧同步客户端断线后本地理想帧时钟
                    // 仍会按墙钟自推 LastFrame（用最后输入空转），但确认帧只随服务器帧前进，
                    // 断开后必然冻结。同时断言输入门保持关闭（无输入离开本客户端）。
                    if (!TryGetConfirmedFrame(pausedContext, out var confirmedFrame))
                    {
                        throw new InvalidOperationException(
                            "Prediction confirmed-frame stats are unavailable; cannot verify the pause freeze.");
                    }

                    if (_pauseSettleFrame == 0)
                    {
                        if (DateTime.UtcNow - _pauseStartedUtc < PausePredictionSettleDuration) return;
                        _pauseSettleFrame = confirmedFrame;
                        _pauseSettleSampledAtUtc = DateTime.UtcNow;
                        return;
                    }

                    if (DateTime.UtcNow - _pauseSettleSampledAtUtc < PauseFreezeObservationDuration) return;
                    VerifyHudLatencyAfterPause(pausedContext, paused: true);
                    if (confirmedFrame != _pauseSettleFrame)
                    {
                        throw new InvalidOperationException(
                            $"Confirmed server frame kept advancing while disconnected: " +
                            $"{_pauseSettleFrame} -> {confirmedFrame}.");
                    }

                    if (pausedContext.CanSubmitGameplayInput)
                    {
                        throw new InvalidOperationException(
                            "Gameplay input gate reopened while the client was paused.");
                    }

                    // 帧同步语义恢复：同一会话重连 + CatchUp 补帧 + 追上后重开输入。
                    if (!MobaBattlePauseController.Resume(pausedContext))
                    {
                        throw new InvalidOperationException("Pause controller rejected the resume request.");
                    }

                    _pausedAtFrame = _pauseSettleFrame;
                    SetStage(
                        ClientStage.WaitingForResume,
                        $"pause verified (confirmed frame frozen at {_pauseSettleFrame}, input gate closed); " +
                        "reconnecting the same session and catching up missed frames");
                    return;
                }

                case ClientStage.WaitingForResume:
                {
                    var recoveryContext = BattleFlowDebugProvider.Current;
                    if (recoveryContext == null)
                    {
                        throw new InvalidOperationException("Battle context disappeared during resume recovery.");
                    }

                    var recoveryError = MobaBattlePauseController.RecoveryError;
                    if (!string.IsNullOrEmpty(recoveryError))
                    {
                        throw new InvalidOperationException("Frame-sync resume recovery failed: " + recoveryError);
                    }

                    if (MobaBattlePauseController.IsRecovering ||
                        !recoveryContext.CanSubmitGameplayInput ||
                        !TryGetConfirmedFrame(recoveryContext, out var resumedConfirmed) ||
                        resumedConfirmed <= _pausedAtFrame)
                    {
                        return;
                    }

                    _resumedAtFrame = resumedConfirmed;
                    _pauseResumeValidated = true;
                    if (_completionSettleStartedUtc == default)
                    {
                        _completionSettleStartedUtc = DateTime.UtcNow;
                        File.WriteAllText(
                            GetOwnerResumedSignalPath(),
                            DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                        return;
                    }
                    if (DateTime.UtcNow - _completionSettleStartedUtc < TimeSpan.FromSeconds(2)) return;
                    VerifyHudLatencyAfterPause(recoveryContext, paused: false);
                    Finish(
                        true,
                        $"Formal two-client MOBA flow passed including in-battle pause (confirmed frame {_pausedAtFrame}) " +
                        $"and frame-sync resume via catch-up (confirmed frame {_resumedAtFrame}); " +
                        "the server kept simulating while disconnected.");
                    return;
                }

                case ClientStage.WaitingForOwnerResume:
                {
                    if (!File.Exists(GetOwnerResumedSignalPath())) return;
                    var memberContext = RequireBattleContext(entry);
                    // Owner 断线期间 member 的帧仍在前进——服务器战斗没有因一端断线而停摆。
                    if (memberContext.LastFrame <= _memberFrameAtWaitStart)
                    {
                        throw new InvalidOperationException(
                            $"Member frame did not advance while the owner was paused: " +
                            $"{_memberFrameAtWaitStart} -> {memberContext.LastFrame}.");
                    }

                    _pauseResumeValidated = true;
                    if (_completionSettleStartedUtc == default)
                    {
                        _completionSettleStartedUtc = DateTime.UtcNow;
                        return;
                    }
                    if (DateTime.UtcNow - _completionSettleStartedUtc < TimeSpan.FromSeconds(2)) return;
                    Finish(
                        true,
                        $"Member observed the owner pause and rejoin; member frame kept advancing " +
                        $"({_memberFrameAtWaitStart} -> {memberContext.LastFrame}) while the owner was disconnected.");
                    return;
                }

                case ClientStage.WaitingForProcessTermination:
                    return;

                case ClientStage.WaitingForColdReconnect:
                {
                    if (!File.Exists(_options!.ColdReconnectSignalPath)) return;
                    var memberContext = RequireBattleContext(entry);
                    if (memberContext.LastFrame <= _memberFrameAtWaitStart)
                    {
                        throw new InvalidOperationException(
                            $"Member frame did not advance during owner process restart: " +
                            $"{_memberFrameAtWaitStart} -> {memberContext.LastFrame}.");
                    }

                    _pauseResumeValidated = true;
                    if (_completionSettleStartedUtc == default)
                    {
                        _completionSettleStartedUtc = DateTime.UtcNow;
                        return;
                    }
                    if (DateTime.UtcNow - _completionSettleStartedUtc < TimeSpan.FromSeconds(2)) return;
                    Finish(
                        true,
                        $"Member remained online while owner process restarted; frame advanced " +
                        $"({_memberFrameAtWaitStart} -> {memberContext.LastFrame}).");
                    return;
                }

                case ClientStage.WaitingForColdRecovery:
                {
                    var coldContext = RequireBattleContext(entry);
                    var recoveryError = MobaBattlePauseController.RecoveryError;
                    if (!string.IsNullOrEmpty(recoveryError))
                    {
                        throw new InvalidOperationException("Cold-start frame-sync recovery failed: " + recoveryError);
                    }

                    if (MobaBattlePauseController.IsRecovering ||
                        !MobaBattlePauseController.CatchUpRequestCompleted ||
                        MobaBattlePauseController.CatchUpPayloadCount < 1 ||
                        MobaBattlePauseController.CatchUpFrameCount < 1 ||
                        MobaBattlePauseController.PausedAtConfirmedFrame != -1 ||
                        coldContext.PredictionStats?.IsReplaying == true ||
                        !coldContext.CanSubmitGameplayInput ||
                        !TryGetConfirmedFrame(coldContext, out var coldConfirmed) ||
                        coldConfirmed < MobaBattlePauseController.RecoveryTargetFrame)
                    {
                        return;
                    }

                    if (!_coldRecoveryObserved || !_coldInputFreezeObserved)
                    {
                        throw new InvalidOperationException(
                            "Cold recovery completed without observing the production input-freeze/catch-up phase.");
                    }
                    if (VerifyFrameReplacement && !ObserveFrameReplacement(coldContext, allowSubmit: false))
                    {
                        if (_replacementFrame <= 0 || _replacementActorId <= 0)
                            throw new InvalidOperationException("Cold recovery did not restore the replacement binding and rollback floor.");
                        if (_replacementPresentationDeadline == default)
                            _replacementPresentationDeadline = DateTime.UtcNow.AddSeconds(20);
                        if (DateTime.UtcNow >= _replacementPresentationDeadline)
                            throw new InvalidOperationException($"Cold recovery did not publish the replacement to the HUD. actor={_replacementActorId}, boundary={_replacementFrame}, presentationFrame={coldContext.LastFrame}.");
                        return;
                    }
                    _pausedAtFrame = -1;
                    _resumedAtFrame = coldConfirmed;
                    _pauseResumeValidated = true;
                    if (_completionSettleStartedUtc == default)
                    {
                        _completionSettleStartedUtc = DateTime.UtcNow;
                        File.WriteAllText(
                            _options.ColdReconnectSignalPath,
                            DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                        return;
                    }
                    if (DateTime.UtcNow - _completionSettleStartedUtc < TimeSpan.FromSeconds(2)) return;
                    Finish(
                        true,
                        $"Cold-start reconnect replayed {MobaBattlePauseController.CatchUpFrameCount} authoritative " +
                        $"lockstep frames from source -1 and reached confirmed frame {coldConfirmed}.");
                    return;
                }

                case ClientStage.Passed:
                case ClientStage.Failed:
                    return;

                default:
                    throw new InvalidOperationException("Unsupported client stage: " + _stage);
            }
        }

        private static void TickStarterLaunch()
        {
            if (_starterOperation == null)
            {
                _starterController = Object.FindObjectOfType<StarterController>();
                if (_starterController == null)
                {
                    SetStage(ClientStage.WaitingForStarter, "waiting for StarterController");
                    return;
                }

                _starterOperation = _starterController.LaunchMobaAutomatedAsync(
                    _options!.AccountId,
                    _options.Host,
                    _options.Port,
                    _options.Region,
                    _options.ServerId,
                    TimeSpan.FromSeconds(_options.RequestTimeoutSeconds),
                    suppressAutomaticLobbyActions: _options.RunMode != ClientRunMode.ColdReconnect,
                    syncTemplateId: _options.SyncTemplateId);
                SetStage(ClientStage.StartingFromStarter, "Starter is logging in and launching MOBA");
                return;
            }

            if (!_starterOperation.IsCompleted) return;
            if (_starterOperation.IsCanceled)
            {
                throw new OperationCanceledException("Automated Starter launch was canceled.");
            }
            if (_starterOperation.IsFaulted)
            {
                throw _starterOperation.Exception?.GetBaseException() ??
                      new InvalidOperationException("Automated Starter launch failed.");
            }
            if (_starterController == null || string.IsNullOrWhiteSpace(_starterController.SessionToken))
            {
                throw new InvalidOperationException("Starter launch completed without an authenticated session.");
            }

            _options!.AccountId = _starterController.AuthenticatedAccountId;
            _options.SessionToken = _starterController.SessionToken;
            SessionState.SetString(OptionsKey, JsonConvert.SerializeObject(_options));
            _starterOperation = null;
            _starterController = null;
            SetStage(ClientStage.WaitingForEntry, "Starter launched MOBA; waiting for GameEntry");
        }

        private static void BeginRoomOperation()
        {
            if (_options!.Role == ClientRole.Owner)
            {
                StartOperation(
                    CreateAndPrepareAsync(),
                    ClientStage.CreatingRoom,
                    "creating and preparing authoritative room");
                return;
            }

            SetStage(ClientStage.WaitingForRoom, "waiting for owner room coordination");
        }

        private static async Task CreateAndPrepareAsync()
        {
            await _controller!.StartCreateRoomAsync(BuildLaunchSpec(), _lifetime!.Token);
            await PrepareDefaultLoadoutAsync();
        }

        private static async Task JoinAndPrepareAsync(string roomId)
        {
            await _controller!.StartJoinRoomAsync(BuildLaunchSpec(), roomId, _lifetime!.Token);
            await PrepareDefaultLoadoutAsync();
        }

        private static async Task PrepareDefaultLoadoutAsync()
        {
            var loadout = FormalLobbyFeature.ResolveAvailableDefaultLoadout(
                _gatewayConfig!.BuildDefaultLoadout(),
                _gatewayConfig.BuildSecondPlayerLoadout(),
                _controller!.CurrentSnapshot,
                _controller.LocalPlayerId);
            if (_options!.RunMode == ClientRunMode.SummonRejection && _options.Role == ClientRole.Owner)
                loadout = new MultiplayerLoadoutSpec(3003, loadout.TeamId, loadout.SpawnPointId, 6,
                    3003, 30030101, new[] { 30030201, 30030301, 30030401, 30030501 });
            if (_options.RunMode == ClientRunMode.StateSyncPrediction) loadout = StateSyncLoadout(_options.Role);
            await _controller.PickHeroAsync(loadout, _lifetime!.Token);
            await _controller.SetReadyAsync(true, _lifetime.Token);
        }

        private static MultiplayerRoomLaunchSpec BuildLaunchSpec()
        {
            if (_gatewayConfig == null || _options == null)
            {
                throw new InvalidOperationException("Gateway configuration is unavailable.");
            }

            var spec = _gatewayConfig.BuildRoomLaunchSpec(
                _options.SessionToken,
                _options.Region,
                _options.ServerId);
            spec.AccountId = _options.AccountId;
            spec.SyncTemplateId = _options.SyncTemplateId;
            spec.SyncModel = _options.SyncModel;
            return spec;
        }

        private static void ObserveSoloLobbyBeforePublication()
        {
            var snapshot = _controller?.CurrentSnapshot;
            if (_controller?.CurrentState == MultiplayerRoomFlowState.Failed)
            {
                throw new InvalidOperationException("Room flow failed: " + _controller.LastError);
            }
            if (_controller?.CurrentState != MultiplayerRoomFlowState.InLobby ||
                snapshot == null ||
                snapshot.Phase != MultiplayerRoomPhase.Lobby)
            {
                throw new InvalidOperationException(
                    "Owner left the lobby before a second player joined. " + BuildDiagnostic());
            }
            if (snapshot.Players == null || snapshot.Players.Count != 1)
            {
                throw new InvalidOperationException(
                    $"Expected exactly one player before room publication, got {snapshot.Players?.Count ?? 0}.");
            }
            if (snapshot.CanStart ||
                !string.IsNullOrWhiteSpace(snapshot.BattleId) ||
                snapshot.WorldId != 0UL)
            {
                throw new InvalidOperationException(
                    "A one-player room became startable or acquired battle identity. " + BuildDiagnostic());
            }

            if (_soloLobbyObservationStartedUtc == default)
            {
                _soloLobbyObservationStartedUtc = DateTime.UtcNow;
                SetStage(
                    ClientStage.ObservingSoloLobby,
                    "one-player lobby is not startable; observing stability");
                return;
            }

            if (DateTime.UtcNow - _soloLobbyObservationStartedUtc < SoloLobbyObservationDuration)
            {
                return;
            }

            _soloLobbyVerified = true;
            WriteRoomCoordination(snapshot.RoomId);
            SetStage(
                ClientStage.WaitingAllReady,
                "single-player lobby verified; room published for second client");
        }

        private static void StartOperation(Task operation, ClientStage stage, string detail)
        {
            _operation = operation ?? throw new ArgumentNullException(nameof(operation));
            SetStage(stage, detail);
        }

        private static bool CompleteOperation()
        {
            if (_operation == null) throw new InvalidOperationException("Room operation was not started.");
            if (!_operation.IsCompleted) return false;
            if (_operation.IsCanceled) throw new OperationCanceledException("Room operation was canceled.");
            if (_operation.IsFaulted)
            {
                throw _operation.Exception?.GetBaseException() ??
                      new InvalidOperationException("Room operation failed.");
            }

            _operation = null;
            return true;
        }

        private static BattleContext RequireBattleContext(GameEntry entry)
        {
            if (!entry.TryGet(out BattleContext context) || context == null)
            {
                throw new InvalidOperationException("Battle context is unavailable.");
            }
            return context;
        }

        private static int _lobbyRound = 1;
        private static string _returnRoomId = string.Empty;
        private static uint _returnPlayerId;

        private static bool BothStateSyncClientsReady(string phase)
        {
            var options = _options!;
            var owner = options.Role == ClientRole.Owner;
            var suffix = $".round-{_lobbyRound}.{phase}";
            var own = (owner ? options.OwnerObservedSignalPath : options.MemberObservedSignalPath) + suffix;
            if (!File.Exists(own)) File.WriteAllText(own, _controller!.CurrentRoomId);
            return File.Exists((owner ? options.MemberObservedSignalPath : options.OwnerObservedSignalPath) + suffix);
        }

        private static int _hudCheck, _hudConfirmed;
        private static DateTime _hudDeadline;

        private static void VerifyHudLatencyAfterPause(BattleContext context, bool paused)
        {
            if (_hudCheck != 3) return;
            var feature = AbilityKit.Game.Flow.BattleSessionFeature.ResolveComparisonSession(context);
            var latency = GameObject.Find("NetworkHud")?.transform.Find("RoundTrip/Label")?.GetComponent<UnityEngine.UI.Text>()?.text;
            if (feature == null || feature.NetworkRttSeconds.HasValue == paused ||
                string.IsNullOrEmpty(latency) || latency.Contains("--") != paused)
                throw new InvalidOperationException($"Unexpected HUD latency: paused={paused}, label={latency}, rtt={feature?.NetworkRttSeconds}.");
            Debug.Log($"[MobaMultiplayerHeadless] HUD paused={paused}, latency={latency}");
        }

        private static bool VerifyNetworkHud(BattleContext context)
        {
            if (_hudCheck == 3 || !_options!.CompareWorlds || Environment.GetEnvironmentVariable("ABILITYKIT_MOBA_HUD_SMOKE") != "1") return true;
            if (_hudDeadline == default) _hudDeadline = DateTime.UtcNow.AddSeconds(35);
            var feature = AbilityKit.Game.Flow.BattleSessionFeature.ResolveComparisonSession(context);
            var root = GameObject.Find("NetworkHud");
            var latency = root?.transform.Find("RoundTrip/Label")?.GetComponent<UnityEngine.UI.Text>()?.text;
            if (DateTime.UtcNow > _hudDeadline)
                throw new TimeoutException($"HUD phase={_hudCheck}, root={root != null}, latency={latency}, supported={feature?.CanTogglePrediction}, comparison={feature?.ComparisonStatus}, mode={context.Plan.HostMode}.");
            if (feature == null || !feature.CanTogglePrediction || root == null || string.IsNullOrEmpty(latency) || latency.Contains("--")) return false;
            var prediction = root.transform.Find("Prediction").GetComponent<UnityEngine.UI.Button>();
            var comparison = root.transform.Find("ConfirmedWorld").GetComponent<UnityEngine.UI.Button>();
            if (!prediction.IsInteractable() || !comparison.IsInteractable()) return false;
            var candidate = feature.HostedStateSyncRecovery.HostedBattleCast;
            int confirmed, predicted;
            if (context.Plan.UsesStateSyncAuthority)
            {
                if (candidate == null) return false;
                confirmed = candidate.AuthorityTick;
                predicted = candidate.HasPrediction ? candidate.PublishedTick : confirmed;
            }
            else
            {
                if (context.PredictionStats == null || !context.PredictionStats.TryGetFrames(new WorldId(context.Plan.World.WorldId), out var ack, out var ahead)) return false;
                confirmed = ack.Value;
                predicted = ahead.Value;
            }
            if (_hudCheck == 0)
            {
                if (predicted <= confirmed || !feature.TryReadComparison(out _, out _)) return false;
                comparison.onClick.Invoke();
                if (feature.ComparisonRequested || feature.TryReadComparison(out _, out _) || !feature.PredictionActive)
                    throw new InvalidOperationException("Comparison did not close independently.");
                prediction.onClick.Invoke();
                if (feature.PredictionRequested || candidate?.HasPrediction == true) throw new InvalidOperationException("Prediction remained enabled.");
                _hudConfirmed = predicted;
                _hudCheck = 1;
            }
            else if (_hudCheck == 1)
            {
                if (confirmed < _hudConfirmed + 5) return false;
                if (predicted != confirmed || candidate?.HasPrediction == true) throw new InvalidOperationException($"Prediction advanced while disabled: {predicted}/{confirmed}.");
                _hudConfirmed = confirmed;
                prediction.onClick.Invoke();
                comparison.onClick.Invoke();
                _hudCheck = 2;
            }
            else if (predicted > confirmed && feature.PredictionActive && feature.TryReadComparison(out _, out _))
            {
                File.WriteAllText(_options.ForLobbyRound(_lobbyRound).ResultPath + ".hud.json", JsonConvert.SerializeObject(new { latency, disabledConfirmed = _hudConfirmed, confirmed, predicted }));
                _hudCheck = 3;
            }
            return _hudCheck == 3;
        }

        private static void ValidateComparisonViews(BattleContext context)
        {
            EnsureProjectileEventProbe(context);
            if (_options!.CompareWorlds && context.Plan.UsesSettledFrames)
            {
                var session = AbilityKit.Game.Flow.BattleSessionFeature.ResolveComparisonSession(context);
                if (session == null || !context.Plan.Authority.EnableClientPrediction)
                    throw new InvalidOperationException($"Settled comparison unavailable: session={session != null}, prediction={context.Plan.Authority.EnableClientPrediction}.");
                session.SetComparisonRequested(true);
            }
            if (!_options!.EnableConfirmedAuthorityWorld) return;
            var scope = context.Plan.World.WorldId;
            var hasContext = BattleFlowDebugProvider.TryGetContext(scope, out var publishedContext) &&
                             publishedContext == context;
            var hasView = BattleFlowDebugProvider.TryGetView(scope, out var view) && view != null;
            var hasAuthorityStats = BattleFlowDebugProvider.TryGetConfirmedAuthorityStats(scope, out _);
            var hasComparisonViews = BattleFlowDebugProvider.TryGetFrameSyncComparisonViewsCreated(
                scope, out var comparisonViewsCreated) && comparisonViewsCreated;
            if (!hasContext || !hasView || !hasComparisonViews)
            {
                throw new InvalidOperationException(
                    $"Frame-sync diagnostics were not published for the active battle scope " +
                    $"(context={hasContext}, view={hasView}, authorityStats={hasAuthorityStats}, " +
                    $"comparisonViews={hasComparisonViews}).");
            }
        }

        private static void EnsureProjectileEventProbe(BattleContext context)
        {
            if (_projectileEventSubscription != null || context == null || !context.TryGetFrameSnapshots(out var dispatcher)) return;
            _projectileEventSubscription = dispatcher.Subscribe<ProjectileEventData[]>(
                MobaOpCodes.Snapshot.ProjectileEvent,
                (_, entries) =>
                {
                    for (var i = 0; i < entries.Length && _skillProjectileEvents.Count < 32; i++)
                    {
                        var entry = entries[i];
                        if (entry.TemplateId != 32010101) continue;
                        _skillProjectileEvents.Add(
                            $"kind={entry.Kind},projectile={entry.ProjectileId},actor={entry.ProjectileActorId}," +
                            $"pos=({entry.X:F2},{entry.Y:F2},{entry.Z:F2})," +
                            $"dir=({entry.ForwardX:F2},{entry.ForwardY:F2},{entry.ForwardZ:F2})," +
                            $"collider={entry.HitCollider},exit={entry.ExitReason},frame={entry.SnapshotFrame}");
                    }
                });
        }

        private static void ValidateSynchronizedMovement(BattleContext context)
        {
            if (!_hasOwnerBaseline)
            {
                throw new InvalidOperationException("Owner movement baseline was not captured.");
            }
            if (context.LastFrame - _battleBaselineFrame < 10)
            {
                throw new InvalidOperationException(
                    $"Battle frame did not advance enough: baseline={_battleBaselineFrame}, current={context.LastFrame}.");
            }
            if (!TryGetOwnerRuntimePosition(context, out var current, out var actorCount))
            {
                throw new InvalidOperationException("Owner actor runtime position is unavailable after movement.");
            }
            if (actorCount < 2)
            {
                throw new InvalidOperationException("Both player actors are not present in the runtime world.");
            }

            var displacement = Vector3.Distance(_ownerBaselinePosition, current);
            if (displacement < 0.20f)
            {
                throw new InvalidOperationException(
                    $"Owner movement was not observed. displacement={displacement.ToString("F3", CultureInfo.InvariantCulture)}.");
            }
            if (_maxConsecutiveBackwardFrames >= 3)
            {
                throw new InvalidOperationException(
                    $"Owner movement repeatedly regressed during synchronization. " +
                    $"maxBackward={_maxBackwardMovement.ToString("F3", CultureInfo.InvariantCulture)}, " +
                    $"consecutiveFrames={_maxConsecutiveBackwardFrames}.");
            }

            var prediction = context.PredictionStats;
            if (prediction != null &&
                (prediction.TotalRollbackRestoreFailed > 0 ||
                 prediction.TotalReplayTimeout > 0 ||
                 prediction.TotalLocalDelayQueueDroppedBatches > 0))
            {
                throw new InvalidOperationException(
                    $"Prediction recovery was not lossless. " +
                    $"restoreFailed={prediction.TotalRollbackRestoreFailed}, " +
                    $"replayTimeout={prediction.TotalReplayTimeout}, " +
                    $"droppedInputBatches={prediction.TotalLocalDelayQueueDroppedBatches}.");
            }
        }

        private static void ObserveMovementTrajectory(BattleContext context)
        {
            if (!_hasOwnerBaseline ||
                context.LastFrame <= _movementLastObservedFrame ||
                !TryGetOwnerRuntimePosition(context, out var current, out _))
            {
                return;
            }

            var direction = new Vector3(1f, 0f, 0.25f).normalized;
            var progress = Vector3.Dot(current - _ownerBaselinePosition, direction);
            if (_hasMovementProgress)
            {
                var backward = _lastMovementProgress - progress;
                if (backward > _maxBackwardMovement) _maxBackwardMovement = backward;
                _consecutiveBackwardFrames = backward > 0.15f
                    ? _consecutiveBackwardFrames + 1
                    : 0;
                if (_consecutiveBackwardFrames > _maxConsecutiveBackwardFrames)
                {
                    _maxConsecutiveBackwardFrames = _consecutiveBackwardFrames;
                }
            }

            _lastMovementProgress = progress;
            _movementLastObservedFrame = context.LastFrame;
            _hasMovementProgress = true;
            _movementSampleCount++;
        }

        private static void ObserveSkillTrajectory(BattleContext context)
        {
            if (TryGetOwnerPosition(context, out var current, out _))
            {
                var displacement = Vector3.Distance(current, _skillBaselinePosition);
                if (displacement > _maxSkillDisplacement) _maxSkillDisplacement = displacement;
            }

            if (_skillTargetActorId <= 0 ||
                !TryGetSkillTargetState(
                    context,
                    out var targetActorId,
                    out var hp,
                    out var runtimePosition,
                    out var presentedPosition,
                    out var hasPresentedPosition) ||
                targetActorId != _skillTargetActorId)
            {
                return;
            }

            if (hp < _skillTargetMinimumHp) _skillTargetMinimumHp = hp;
            if (runtimePosition.y > _skillTargetMaxRuntimeY) _skillTargetMaxRuntimeY = runtimePosition.y;
            if (hasPresentedPosition)
            {
                _skillTargetPresentedSampleObserved = true;
                if (presentedPosition.y > _skillTargetMaxPresentedY) _skillTargetMaxPresentedY = presentedPosition.y;
            }

            _skillTargetRuntimeKnockupObserved |=
                _skillTargetMaxRuntimeY - _skillTargetBaselineRuntimePosition.y >= KnockupObservationThreshold;
            _skillTargetPresentedKnockupObserved |=
                _skillTargetMaxPresentedY - _skillTargetBaselinePresentedPosition.y >= KnockupObservationThreshold;
            if (_skillTargetRuntimeKnockupObserved &&
                _skillTargetPresentedKnockupObserved &&
                runtimePosition.y <= _skillTargetBaselineRuntimePosition.y + KnockupLandingEpsilon &&
                hasPresentedPosition &&
                presentedPosition.y <= _skillTargetBaselinePresentedPosition.y + KnockupLandingEpsilon)
            {
                _skillTargetLanded = true;
            }
        }

        private static void ValidateSynchronizedSkill(GameEntry entry)
        {
            if (_skillStartedUtc == default || DateTime.UtcNow - _skillStartedUtc < SkillObservationDuration)
            {
                return;
            }
            var damage = _skillTargetBaselineHp - _skillTargetMinimumHp;
            var runtimeRise = _skillTargetMaxRuntimeY - _skillTargetBaselineRuntimePosition.y;
            var presentedRise = _skillTargetMaxPresentedY - _skillTargetBaselinePresentedPosition.y;
            if (damage < DamageObservationThreshold ||
                !_skillTargetPresentedSampleObserved ||
                !HasSkillProjectileHit())
            {
                throw new InvalidOperationException(
                    $"Owner skill 1 hit was not observed in both projectile and target state. role={_options?.Role}, " +
                    $"casterDisplacement={_maxSkillDisplacement:F3}, " +
                    $"damage={damage:F3}, runtimeRise={runtimeRise:F3}, presentedRise={presentedRise:F3}, " +
                    $"runtimeKnockup={_skillTargetRuntimeKnockupObserved}, " +
                    $"presentedKnockup={_skillTargetPresentedKnockupObserved}, " +
                    $"presentedSample={_skillTargetPresentedSampleObserved}, landed={_skillTargetLanded}, " +
                    $"projectileEvents=[{string.Join(";", _skillProjectileEvents)}].");
            }
            if (_options?.Role == ClientRole.Owner)
            {
                var inputFeature = entry.Get<BattleInputFeature>();
                if (inputFeature.SkillSubmitAttemptCount <= 0 || inputFeature.SkillSubmitSuccessCount <= 0)
                {
                    throw new InvalidOperationException(
                        $"Owner skill input was not submitted. attempts={inputFeature.SkillSubmitAttemptCount}, successes={inputFeature.SkillSubmitSuccessCount}.");
                }
            }

            _skillValidated = true;
            _hasSkillLastPosition = false;
            _skillLastObservedFrame = 0;
            _skillStableFrameCount = 0;
            SetStage(
                ClientStage.WaitingForSkillSettle,
                "skill synchronized; waiting for predicted and presented movement to settle");
        }

        private static bool HasSkillProjectileHit()
        {
            for (var i = 0; i < _skillProjectileEvents.Count; i++)
            {
                if (_skillProjectileEvents[i].StartsWith("kind=Hit,", StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private static bool ObserveSkillSettle(BattleContext context)
        {
            if (context == null || context.LastFrame <= _skillLastObservedFrame)
            {
                return false;
            }
            if (!TryGetOwnerPositions(
                    context,
                    out var currentRuntime,
                    out var currentPresented,
                    out _))
            {
                _hasSkillLastPosition = false;
                _skillStableFrameCount = 0;
                _skillLastObservedFrame = context.LastFrame;
                return false;
            }

            if (_hasSkillLastPosition)
            {
                var presentedDisplacement = Vector3.Distance(_skillLastPosition, currentPresented);
                var runtimeDisplacement = Vector3.Distance(_skillLastRuntimePosition, currentRuntime);
                _skillStableFrameCount = presentedDisplacement <= SkillSettlePositionEpsilon &&
                                         runtimeDisplacement <= SkillSettlePositionEpsilon
                    ? _skillStableFrameCount + 1
                    : 0;
            }

            _skillLastPosition = currentPresented;
            _skillLastRuntimePosition = currentRuntime;
            _skillLastObservedFrame = context.LastFrame;
            _hasSkillLastPosition = true;

            var prediction = context.PredictionStats;
            return _skillStableFrameCount >= SkillSettleRequiredFrames &&
                   prediction?.IsReplaying != true;
        }

        private static string GetOwnObservationSignalPath()
        {
            if (_options == null)
            {
                throw new InvalidOperationException("Headless client options are unavailable.");
            }

            return _options.Role == ClientRole.Owner
                ? _options.OwnerObservedSignalPath
                : _options.MemberObservedSignalPath;
        }

        /// <summary>Owner 暂停后成功重进战斗的信号文件：双方都知道 OwnerObservedSignalPath，无需新增命令行参数。</summary>
        private static string GetOwnerResumedSignalPath()
        {
            if (_options == null)
            {
                throw new InvalidOperationException("Headless client options are unavailable.");
            }

            return _options.OwnerObservedSignalPath + ".ownerresumed";
        }

        private static bool TryGetOwnerPosition(BattleContext context, out Vector3 position, out int actorCount)
        {
            return TryGetOwnerPositions(
                context,
                out _,
                out position,
                out actorCount);
        }

        private static bool TryGetConfirmedFrame(BattleContext context, out int confirmedFrame)
        {
            confirmedFrame = 0;
            var prediction = context.PredictionStats;
            if (prediction == null ||
                !prediction.TryGetFrames(
                    new WorldId(context.Plan.World.WorldId),
                    out var confirmed,
                    out _))
            {
                return false;
            }

            confirmedFrame = confirmed.Value;
            return true;
        }

        private static void SampleSettledComparison(BattleContext context)
        {
            AttachSettledFrameEvidence(context);
            if (_comparisonRenderFrame == Time.frameCount || !context.Plan.UsesSettledFrames ||
                AbilityKit.Game.Flow.BattleSessionFeature.ResolveComparisonSession(context) is not { } session || !session.ComparisonRequested ||
                !session.TryGetComparisonContexts(out var prediction, out var authority) ||
                !TryGetViewPosition(prediction, context.LocalActorId, out var predictedPosition) ||
                !TryGetViewPosition(authority, context.LocalActorId, out var confirmedPosition) ||
                !TryGetConfirmedFrame(context, out var confirmed)) return;
            if (authority.LastFrame != confirmed || prediction.LastFrame < confirmed)
                throw new InvalidOperationException($"Invalid comparison frames: {prediction.LastFrame}/{authority.LastFrame}, driver={confirmed}.");
            _comparisonRenderFrame = Time.frameCount;
            _framePairs++;
            if (!_frameTintVerified && _framePairs % 10 == 1)
                _frameTintVerified = HasComparisonTint(session, prediction, authority, context.LocalActorId);
            _frameLead = Math.Max(_frameLead, prediction.LastFrame - confirmed);
            var distance = Vector3.Distance(predictedPosition, confirmedPosition);
            _frameDistance = Mathf.Max(_frameDistance, distance);
            if (_stage == ClientStage.MovingPlayers && _options!.DelaySweep && _frameTintVerified)
                _options.Sweep.Observe(_options.ResultPath, context.LocalActorId, confirmed, prediction.LastFrame, distance);
            if (_movementStoppedUtc != default && !_movementValidated && context.LocalActorId == _movementActor &&
                BattleFlowDebugProvider.InputSubmissionStats is { } stats && stats.AcceptedCount > _acceptedBeforeStop &&
                stats.LastServerFrame > 0 && confirmed >= stats.LastServerFrame)
                FrameStop.Observe(_frameNetworkRevision, context.LocalActorId, confirmed, distance);
        }

        private static bool HasCaughtUpToLastInputAck(BattleContext context)
        {
            if (!TryGetConfirmedFrame(context, out var confirmedFrame)) return false;
            var lastInputServerFrame = BattleFlowDebugProvider.InputSubmissionStats?.LastServerFrame ?? 0;
            return lastInputServerFrame <= 0 || confirmedFrame >= lastInputServerFrame;
        }

        private static bool TryGetOwnerRuntimePosition(
            BattleContext context,
            out Vector3 position,
            out int actorCount)
        {
            return TryGetOwnerPositions(
                context,
                out position,
                out _,
                out actorCount,
                requireMemberView: false);
        }

        private static bool TryGetOwnerPositions(
            BattleContext context,
            out Vector3 runtimePosition,
            out Vector3 presentedPosition,
            out int actorCount,
            bool requireMemberView = true)
        {
            runtimePosition = default;
            presentedPosition = default;
            actorCount = 0;
            var snapshot = _controller?.CurrentSnapshot;
            if (context == null || snapshot?.Players == null || snapshot.Players.Count < 2 ||
                !context.TryGetRuntimeWorld(out var world) || world.Services == null ||
                !world.Services.TryResolve<MobaPlayerActorMapService>(out var map) || map == null ||
                !world.Services.TryResolve<MobaEntityManager>(out var entities) || entities == null)
            {
                return false;
            }

            var foundOwner = false;
            for (var i = 0; i < snapshot.Players.Count; i++)
            {
                var player = snapshot.Players[i];
                if (!map.TryGetActorId(new PlayerId(player.PlayerId.ToString(CultureInfo.InvariantCulture)), out var actorId) ||
                    actorId <= 0 ||
                    !entities.TryGetActorEntity(actorId, out var actor) ||
                    actor == null ||
                    !actor.hasTransform)
                {
                    continue;
                }

                actorCount++;
                if (!string.Equals(player.AccountId, snapshot.OwnerAccountId, StringComparison.Ordinal)) continue;
                var value = actor.transform.Value.Position;
                runtimePosition = new Vector3(value.X, value.Y, value.Z);
                presentedPosition = runtimePosition;
                if (requireMemberView &&
                    _options?.Role == ClientRole.Member &&
                    !TryGetViewPosition(context, actorId, out presentedPosition))
                {
                    return false;
                }
                foundOwner = true;
            }

            return foundOwner;
        }

        private static void BeginColdRestartCheckpoint(GameEntry entry, string detail)
        {
            _memberWaitStartedUtc = DateTime.UtcNow;
            _memberFrameAtWaitStart = RequireBattleContext(entry).LastFrame;
            if (_options!.Role == ClientRole.Owner)
                SetStage(ClientStage.WaitingForProcessTermination, detail + "; coordinator may terminate this Unity process for cold restart");
            else
                SetStage(ClientStage.WaitingForColdReconnect, detail + "; staying online while the owner Unity process is restarted");
        }

        private static bool HasComparisonTint(AbilityKit.Game.Flow.BattleSessionFeature session,
            BattleContext prediction, BattleContext authority, int actorId, Action<string>? rejected = null)
        {
            bool Reject(string reason)
            {
                rejected?.Invoke(reason);
                return false;
            }
            if (!session.TryGetComparisonModel(prediction, actorId, out var original, out var predictionReason))
                return Reject("predictionModel." + predictionReason);
            if (!session.TryGetComparisonModel(authority, actorId, out var gray, out var confirmedReason))
                return Reject("confirmedModel." + confirmedReason);
            if (original == gray) return Reject("sharedModel");
            var block = new MaterialPropertyBlock();
            bool Matches(GameObject model, bool confirmed)
            {
                var found = false;
                var hasRenderer = false;
                var side = confirmed ? "confirmed" : "prediction";
                foreach (var renderer in model.GetComponentsInChildren<Renderer>())
                {
                    if (!renderer.enabled || !(renderer is MeshRenderer || renderer is SkinnedMeshRenderer)) continue;
                    hasRenderer = true;
                    var materials = renderer.sharedMaterials;
                    for (var index = 0; index < materials.Length; index++)
                    {
                        var material = materials[index];
                        if (material == null) continue;
                        var property = material.HasProperty("_BaseColor") ? "_BaseColor" : "_Color";
                        if (!material.HasProperty(property))
                        {
                            if (confirmed) return Reject("confirmedColorProperty");
                            continue;
                        }
                        renderer.GetPropertyBlock(block, index);
                        if (block.isEmpty) renderer.GetPropertyBlock(block);
                        var color = block.HasColor(property) ? block.GetColor(property) : material.GetColor(property);
                        var tinted = Mathf.Abs(color.r - 0.28f) < 0.001f && Mathf.Abs(color.g - 0.30f) < 0.001f &&
                            Mathf.Abs(color.b - 0.33f) < 0.001f && Mathf.Abs(color.a - 1f) < 0.001f;
                        if (tinted != confirmed) return Reject(side + "Tint");
                        found = true;
                    }
                }
                return found || Reject(side + (hasRenderer ? "Material" : "Renderer"));
            }
            return Matches(original, false) && Matches(gray, true);
        }

        private static bool ObserveReplacementSkill(GameEntry entry, BattleContext context)
        {
            if (!context.TryGetRuntimeWorld(out var world) ||
                !world.Services.TryResolve<MobaSkillStateSnapshotService>(out var skills) ||
                !TryGetConfirmedFrame(context, out var confirmed)) return false;
            var skill = skills.CaptureEntries().FirstOrDefault(item => item.ActorId == _replacementActorId && item.Slot == 1);
            if (skill.SkillId <= 0) return false;
            if (_options!.Role == ClientRole.Owner && !_replacementSkillSent)
            {
                if (!context.CanSubmitGameplayInput || skill.CooldownRemainingMs > 0) return false;
                _replacementSubmitCount = entry.Get<BattleInputFeature>().SkillSubmitSuccessCount;
                context.SubmitHudSkillAim(slot: 1, aimDx: 1f, aimDz: 0f);
                _replacementSkillSent = true;
                return false;
            }
            if (_replacementSkillFrame == 0 && skill.CooldownRemainingMs > 0 &&
                skill.CooldownRemainingMs > skill.GlobalCooldownRemainingMs &&
                (_options.Role != ClientRole.Owner || entry.Get<BattleInputFeature>().SkillSubmitSuccessCount > _replacementSubmitCount))
            {
                _replacementSkillId = skill.SkillId;
                _replacementSkillFrame = context.PredictionStats.TryGetFrames(new WorldId(context.Plan.World.WorldId), out _, out var predicted)
                    ? predicted.Value : 0;
            }
            return _replacementSkillFrame > _replacementFrame && confirmed >= _replacementSkillFrame &&
                skill.SkillId == _replacementSkillId && skill.CooldownRemainingMs > 0;
        }

        private static bool ObserveFrameReplacement(BattleContext context, bool allowSubmit)
        {
            const int ReplacementHero = 3007;
            var snapshot = _controller?.CurrentSnapshot;
            if (!context.Plan.UsesSettledFrames || snapshot?.Players == null ||
                !context.TryGetRuntimeWorld(out var world) ||
                !world.Services.TryResolve<MobaAuthorityFrameService>(out var frames) || frames == null)
                throw new InvalidOperationException("Frame replacement probe requires the settled MOBA battle.");

            var ownerId = new PlayerId(_options!.Role == ClientRole.Owner
                ? context.ResolveLocalControlPlayerId()
                : snapshot.Players.First(player => player.AccountId == snapshot.OwnerAccountId).PlayerId.ToString(CultureInfo.InvariantCulture));
            if (frames.TryGetRestoreFloor(out var floor) && floor.Value > 0 &&
                TryGetConfirmedFrame(context, out var confirmed) && confirmed > floor.Value &&
                world.Services.TryResolve<MobaPlayerActorMapService>(out var map) && map.TryGetActorId(ownerId, out var actorId))
            {
                _replacementFrame = floor.Value;
                _replacementActorId = actorId;
                if (allowSubmit && _options.CompareWorlds && !_replacementTintVerified &&
                    AbilityKit.Game.Flow.BattleSessionFeature.ResolveComparisonSession(context) is { } session &&
                    session.TryGetComparisonContexts(out var prediction, out var authority) && authority.LastFrame == confirmed &&
                    prediction.LastFrame >= confirmed && HasComparisonTint(session, prediction, authority, actorId))
                    _replacementTintVerified = true;
                return (_options.Role != ClientRole.Owner || context.LocalActorId == actorId) &&
                    context.BuildEffectivePlayerLoadouts().Any(loadout =>
                    loadout.PlayerId.Value == ownerId.Value && loadout.HeroId == ReplacementHero);
            }

            if (allowSubmit && !_frameReplacementRequested && _options.Role == ClientRole.Owner)
            {
                var debug = new BattleLocalDebugController(() => context, () => BattleFlowDebugProvider.CurrentHud);
                if (!debug.TryReplaceHero(ReplacementHero, out var reason)) throw new InvalidOperationException(reason);
                _frameReplacementRequested = true;
            }
            return false;
        }

        private static bool TryGetSkillTargetState(
            BattleContext context,
            out int actorId,
            out float hp,
            out Vector3 runtimePosition,
            out Vector3 presentedPosition,
            out bool hasPresentedPosition)
        {
            actorId = 0;
            hp = 0f;
            runtimePosition = default;
            presentedPosition = default;
            hasPresentedPosition = false;
            var snapshot = _controller?.CurrentSnapshot;
            if (context == null || snapshot?.Players == null ||
                !context.TryGetRuntimeWorld(out var world) || world.Services == null ||
                !world.Services.TryResolve<MobaPlayerActorMapService>(out var map) || map == null ||
                !world.Services.TryResolve<MobaEntityManager>(out var entities) || entities == null)
            {
                return false;
            }

            for (var i = 0; i < snapshot.Players.Count; i++)
            {
                var player = snapshot.Players[i];
                if (string.Equals(player.AccountId, snapshot.OwnerAccountId, StringComparison.Ordinal) ||
                    !map.TryGetActorId(new PlayerId(player.PlayerId.ToString(CultureInfo.InvariantCulture)), out actorId) ||
                    actorId <= 0 ||
                    !entities.TryGetActorEntity(actorId, out var actor) || actor == null ||
                    !actor.hasTransform || !actor.hasAttributeGroup || !actor.hasResourceContainer)
                {
                    continue;
                }

                var value = actor.transform.Value.Position;
                runtimePosition = new Vector3(value.X, value.Y, value.Z);
                hp = actor.GetMobaAttrs().Hp;
                hasPresentedPosition = TryGetViewPosition(context, actorId, out presentedPosition);
                if (!hasPresentedPosition) presentedPosition = runtimePosition;
                return true;
            }

            actorId = 0;
            return false;
        }

        private static bool TryGetViewPosition(BattleContext context, int actorId, out Vector3 position)
        {
            position = default;
            if (context?.EntityWorld == null ||
                context.EntityLookup == null ||
                !context.EntityLookup.TryResolve(
                    context.EntityWorld,
                    new BattleNetId(actorId),
                    out var entity) ||
                !entity.TryGetRef(out BattleTransformComponent transform) ||
                transform == null)
            {
                return false;
            }

            position = transform.Position;
            return true;
        }

        private static void WriteRoomCoordination(string roomId)
        {
            var snapshot = _controller?.CurrentSnapshot;
            var coordination = new RoomCoordination
            {
                roomId = roomId,
                numericRoomId = snapshot?.NumericRoomId ?? 0UL,
                ownerAccountId = _options?.AccountId ?? string.Empty
            };
            File.WriteAllText(_options!.RoomPath, JsonConvert.SerializeObject(coordination));
        }

        private static bool TryReadRoomId(out string roomId)
        {
            roomId = string.Empty;
            if (!File.Exists(_options!.RoomPath)) return false;
            try
            {
                var coordination = JsonConvert.DeserializeObject<RoomCoordination>(
                    File.ReadAllText(_options.RoomPath));
                roomId = coordination?.roomId?.Trim() ?? string.Empty;
                return !string.IsNullOrWhiteSpace(roomId);
            }
            catch (IOException)
            {
                return false;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static void SetStage(ClientStage stage, string detail)
        {
            if (_stage == stage && string.Equals(_stageDetail, detail, StringComparison.Ordinal)) return;
            _stage = stage;
            _stageDetail = detail ?? string.Empty;
            WriteState(force: true);
        }

        private static ClientState CaptureState()
        {
            var state = new ClientState
            {
                timestampUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                role = _options?.Role.ToString().ToLowerInvariant() ?? string.Empty,
                runMode = _options?.RunMode.ToString() ?? string.Empty,
                accountId = _options?.AccountId ?? string.Empty,
                stage = _stage.ToString(),
                detail = _stageDetail,
                success = _stage == ClientStage.Passed,
                roomFlowState = _controller?.CurrentState.ToString() ?? string.Empty,
                roomError = _controller?.LastError ?? string.Empty,
                flowFaulted = _flow?.IsFaulted == true,
                rootPhase = _flow?.CurrentPhase.ToString() ?? string.Empty,
                battlePhase = _flow?.CurrentBattlePhase.ToString() ?? string.Empty
            };

            if (GameEntry.IsInitialized)
            {
                var entry = GameEntry.Instance;
                if (entry.TryGet(out LobbyBattleEntrySelection selection))
                {
                    state.selectionRemote = selection.IsRemoteSelected;
                }
                if (entry.TryGet(out IBattleAssetLeaseTransferSource transferSource))
                {
                    state.assetTransferSourceRegistered = true;
                    if (transferSource is MultiplayerBattleAssetLoader multiplayerLoader)
                    {
                        state.preloadedLeaseAvailable = multiplayerLoader.HasLease;
                    }
                }
                if (entry.TryGet(out BattleLoadingScreenFeature loadingFeature))
                {
                    var loading = loadingFeature.CurrentSnapshot;
                    state.assetLoading = loading.IsLoading;
                    state.assetLoadCompleted = loading.Completed;
                    state.assetLoadSuccess = loading.Success;
                    state.assetLoadError = loading.ErrorMessage ?? string.Empty;
                    state.currentAssetKey = loading.CurrentAssetKey ?? string.Empty;
                    state.assetLoadedCount = loading.LoadedCount;
                    state.assetTotalCount = loading.TotalCount;
                }
            }

            var snapshot = _controller?.CurrentSnapshot;
            if (snapshot != null)
            {
                state.roomId = snapshot.RoomId;
                state.numericRoomId = snapshot.NumericRoomId;
                state.battleId = snapshot.BattleId;
                state.worldId = snapshot.WorldId;
                state.roomPhase = snapshot.Phase.ToString();
                state.roomRevision = snapshot.RoomRevision;
                state.playerCount = snapshot.Players?.Count ?? 0;
                state.canStart = snapshot.CanStart;
                CaptureSyncCapabilities(snapshot.SyncCapabilities, state, storeSnapshot: false);
            }
            state.soloLobbyVerified = _soloLobbyVerified;
            state.gatewayConnectionState = _gatewayDiagnostics?.ConnectionState.ToString() ?? "Unavailable";
            state.roomOperationActive = _operation != null;
            state.roomOperationStatus = _operation == null
                ? "None"
                : _operation.Status.ToString();
            state.roomStoreStale = _roomStore?.IsStale == true;
            if (_roomStore?.Current != null)
            {
                state.roomEventSequence = _roomStore.Current.LastEventSequence;
                CaptureSyncCapabilities(_roomStore.Current.SyncCapabilities, state, storeSnapshot: true);
            }
            if (_pushSynchronizer != null)
            {
                state.roomPushCount = _pushSynchronizer.HandledPushCount;
                state.roomPushAppliedCount = _pushSynchronizer.AppliedPushCount;
                state.roomPushLastRevision = _pushSynchronizer.LastPushRevision;
                state.roomPushLastUtc = _pushSynchronizer.LastPushUtc?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty;
                state.roomRefreshFallbackCount = _pushSynchronizer.RefreshFallbackCount;
            }
            state.battleEntryCanEnter = MultiplayerBattleEntryGate.CanEnter(
                _controller?.CurrentState ?? MultiplayerRoomFlowState.Idle,
                snapshot);

            var context = BattleFlowDebugProvider.Current;
            if (context != null)
            {
                state.frame = context.LastFrame;
                state.latestSettledFrame = context.SettledFrames?.Receiver?.MaxReceivedFrame ?? 0;
                state.localActorId = context.LocalActorId;
                state.localPlayerId = context.ResolveLocalControlPlayerId();
                var prediction = context.PredictionStats;
                if (prediction != null)
                {
                    state.predictionRollbackCount = prediction.TotalRollbackCount;
                    state.predictionRollbackRestoreFailed = prediction.TotalRollbackRestoreFailed;
                    state.predictionReplayTimeoutCount = prediction.TotalReplayTimeout;
                    state.predictionMismatchCount = prediction.TotalReconcileMismatch;
                    state.predictionDroppedLocalInputBatches = prediction.TotalLocalDelayQueueDroppedBatches;
                    state.predictionReplaying = prediction.IsReplaying;
                    if (prediction.TryGetFrames(
                            new WorldId(context.Plan.World.WorldId),
                            out var confirmed,
                            out var predicted))
                    {
                        state.confirmedFrame = confirmed.Value;
                        state.predictedFrame = predicted.Value;
                    }
                }
            }
            if (GameEntry.IsInitialized && GameEntry.Instance.TryGet(out BattleInputFeature inputFeature))
            {
                state.inputFeatureAttached = true;
                state.inputFeatureHasContext = inputFeature.HasContext;
                state.inputCanSubmit = inputFeature.CanSubmitGameplayInput;
                state.inputTargetFrame = inputFeature.InputTargetFrame;
                state.inputTickCount = inputFeature.TickCount;
                state.moveReadCount = inputFeature.MoveReadCount;
                state.moveSubmitAttemptCount = inputFeature.MoveSubmitAttemptCount;
                state.moveSubmitSuccessCount = inputFeature.MoveSubmitSuccessCount;
                state.skillSubmitAttemptCount = inputFeature.SkillSubmitAttemptCount;
                state.skillSubmitSuccessCount = inputFeature.SkillSubmitSuccessCount;
            }
            var inputSubmission = BattleFlowDebugProvider.InputSubmissionStats;
            if (inputSubmission != null)
            {
                state.inputResponseCompletedCount = inputSubmission.CompletedCount;
                state.inputResponseAcceptedCount = inputSubmission.AcceptedCount;
                state.inputResponseRejectedCount = inputSubmission.RejectedCount;
                state.inputResponseFailedCount = inputSubmission.FailedCount;
                state.inputResponseLastServerFrame = inputSubmission.LastServerFrame;
                state.inputResponseLastAcceptedFrame = inputSubmission.LastAcceptedFrame;
                state.inputResponseLastReasonCode = inputSubmission.LastReasonCode;
                state.inputResponseLastShouldResync = inputSubmission.LastShouldResync;
                state.inputResponseLastStatus = inputSubmission.LastStatus ?? string.Empty;
                state.inputResponseLastMessage = inputSubmission.LastMessage ?? string.Empty;
                state.inputResponseLastFailure = inputSubmission.LastFailure ?? string.Empty;
            }
            state.actors = CaptureActors(context, snapshot);
            state.syncMode = context?.Plan.Sync.SyncMode.ToString() ?? string.Empty;
            state.recoveryPhase = MobaBattlePauseController.RecoveryPhaseName;
            state.recoveryTransportAuthenticated = MobaBattlePauseController.RecoveryTransportAuthenticated;
            state.recoveryTargetFrame = MobaBattlePauseController.RecoveryTargetFrame;
            state.recoveryLatestLiveFrame = MobaBattlePauseController.LatestLiveFrame;
            state.catchUpRequestStarted = MobaBattlePauseController.CatchUpRequestStarted;
            state.catchUpRequestCompleted = MobaBattlePauseController.CatchUpRequestCompleted;
            state.catchUpPayloadCount = MobaBattlePauseController.CatchUpPayloadCount;
            state.catchUpFrameCount = MobaBattlePauseController.CatchUpFrameCount;
            state.recoveryError = MobaBattlePauseController.RecoveryError ?? string.Empty;
            state.coldRecoveryObserved = _coldRecoveryObserved;
            state.coldInputFreezeObserved = _coldInputFreezeObserved;
            state.movementSampleCount = _movementSampleCount;
            state.maxBackwardMovement = _maxBackwardMovement;
            state.skillValidated = _skillValidated;
            state.replacementFrame = _replacementFrame;
            state.replacementActorId = _replacementActorId;
            state.replacementTintVerified = _replacementTintVerified;
            state.comparisonSamples = _framePairs;
            state.comparisonLead = _frameLead;
            state.comparisonMaxDistance = _frameDistance;
            state.networkRevision = _frameNetworkRevision;
            state.comparisonActor = _movementActor;
            state.stoppedDistance = FrameStop.Distance;
            state.stoppedRevision = FrameStop.Revision;
            state.stoppedActor = FrameStop.Actor;
            state.stoppedSamples = FrameStop.Samples;
            state.stoppedConfirmed = FrameStop.Confirmed;
            state.comparisonTintVerified = _frameTintVerified;
            state.replacementSkillId = _replacementSkillId;
            state.replacementSkillFrame = _replacementSkillFrame;
            state.pauseResumeValidated = _pauseResumeValidated;
            state.pausedAtFrame = _pausedAtFrame;
            state.resumedAtFrame = _resumedAtFrame;
            state.maxSkillDisplacement = _maxSkillDisplacement;
            state.skillStableFrameCount = _skillStableFrameCount;
            state.skillTargetActorId = _skillTargetActorId;
            state.skillTargetBaselineHp = _skillTargetBaselineHp;
            state.skillTargetMinimumHp = _skillTargetMinimumHp;
            state.skillTargetDamage = _skillTargetBaselineHp - _skillTargetMinimumHp;
            state.skillTargetRuntimeRise = _skillTargetMaxRuntimeY - _skillTargetBaselineRuntimePosition.y;
            state.skillTargetPresentedRise = _skillTargetMaxPresentedY - _skillTargetBaselinePresentedPosition.y;
            state.skillTargetRuntimeKnockupObserved = _skillTargetRuntimeKnockupObserved;
            state.skillTargetPresentedKnockupObserved = _skillTargetPresentedKnockupObserved;
            state.skillTargetLanded = _skillTargetLanded;
            state.skillProjectileEvents = _skillProjectileEvents.ToArray();

            var authority = BattleFlowDebugProvider.ConfirmedAuthorityWorldStats;
            if (authority != null && context?.PredictionStats == null)
            {
                state.confirmedFrame = authority.ConfirmedFrame;
                state.predictedFrame = authority.PredictedFrame;
            }

            return state;
        }

        private static void CaptureSyncCapabilities(
            RoomGatewayNetworkSyncCapabilities capabilities,
            ClientState state,
            bool storeSnapshot)
        {
            if (capabilities == null) return;

            if (storeSnapshot)
            {
                state.storeSyncCapabilityPresent = true;
                state.storeSyncCapabilityProfileName = capabilities.ProfileName;
                state.storeSyncCapabilityMetadataVersion = capabilities.MetadataVersion;
                return;
            }

            state.syncCapabilityPresent = true;
            state.syncCapabilityProfileName = capabilities.ProfileName;
            state.syncCapabilityMetadataVersion = capabilities.MetadataVersion;
            state.syncCapabilityClientPlayback = (int)capabilities.Capabilities.ClientPlayback;
            state.syncCapabilityInput = (int)capabilities.Capabilities.Input;
            state.syncCapabilitySnapshot = (int)capabilities.Capabilities.Snapshot;
        }

        private static List<ActorState> CaptureActors(
            BattleContext? context,
            MultiplayerRoomSnapshot? snapshot)
        {
            var result = new List<ActorState>();
            if (snapshot?.Players == null)
            {
                return result;
            }

            MobaPlayerActorMapService? map = null;
            MobaEntityManager? entities = null;
            if (context != null && context.TryGetRuntimeWorld(out var world) && world.Services != null)
            {
                world.Services.TryResolve(out map);
                world.Services.TryResolve(out entities);
            }

            foreach (var player in snapshot.Players)
            {
                var playerId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
                var actorState = new ActorState
                {
                    accountId = player.AccountId,
                    playerId = playerId,
                    heroId = player.HeroId,
                    teamId = player.TeamId,
                    joinOrdinal = player.JoinOrdinal,
                    ready = player.LobbyReady,
                    online = player.IsOnline
                };
                var actorId = 0;
                if (context != null && context.Plan.UsesStateSyncAuthority && _options?.StateSyncReplaceHero == true)
                {
                    actorId = context.CommittedPlayerActorId(playerId);
                }
                else if (map != null)
                    map.TryGetActorId(new PlayerId(playerId), out actorId);
                if (actorId > 0 && entities != null)
                {
                    actorState.actorId = actorId;
                    if (entities.TryGetActorEntity(actorId, out var actor) && actor != null && actor.hasTransform)
                    {
                        var value = actor.transform.Value.Position;
                        actorState.hasPosition = true;
                        actorState.x = value.X;
                        actorState.y = value.Y;
                        actorState.z = value.Z;
                        actorState.runtimeX = value.X;
                        actorState.runtimeY = value.Y;
                        actorState.runtimeZ = value.Z;
                        if (actor.hasMoveInput)
                        {
                            actorState.moveDx = actor.moveInput.Dx;
                            actorState.moveDz = actor.moveInput.Dz;
                        }
                        if (actorId != context.LocalActorId &&
                            TryGetViewPosition(context, actorId, out var viewPosition))
                        {
                            actorState.x = viewPosition.x;
                            actorState.y = viewPosition.y;
                            actorState.z = viewPosition.z;
                        }
                    }
                }
                result.Add(actorState);
            }
            return result;
        }

        private static void WriteState(bool force)
        {
            if (_options == null || string.IsNullOrWhiteSpace(_options.StatePath)) return;
            if (!force && DateTime.UtcNow < _nextStateWriteUtc) return;
            _nextStateWriteUtc = DateTime.UtcNow + StateWriteInterval;

            var json = JsonConvert.SerializeObject(CaptureState(), Formatting.Indented);
            File.WriteAllText(_options.StatePath, json);
            File.AppendAllText(_options.EventLogPath, JsonConvert.SerializeObject(CaptureState()) + Environment.NewLine);
            Debug.Log("[MobaMultiplayerHeadless] " + BuildDiagnostic());
        }

        private static string BuildDiagnostic()
        {
            var snapshot = _controller?.CurrentSnapshot;
            var context = BattleFlowDebugProvider.Current;
            return $"role={_options?.Role.ToString() ?? "n/a"},stage={_stage},detail={_stageDetail}," +
                   $"gateway={_gatewayDiagnostics?.ConnectionState.ToString() ?? "n/a"},operation={_operation?.Status.ToString() ?? "none"}," +
                   $"roomState={_controller?.CurrentState.ToString() ?? "n/a"},roomId={snapshot?.RoomId ?? "n/a"}," +
                   $"roomRevision={snapshot?.RoomRevision ?? 0L},eventSequence={_roomStore?.Current?.LastEventSequence ?? 0L}," +
                   $"storeStale={_roomStore?.IsStale == true},pushes={_pushSynchronizer?.HandledPushCount ?? 0L}," +
                   $"pushApplied={_pushSynchronizer?.AppliedPushCount ?? 0L},refreshFallbacks={_pushSynchronizer?.RefreshFallbackCount ?? 0L}," +
                   $"battleId={snapshot?.BattleId ?? "n/a"},worldId={snapshot?.WorldId ?? 0UL}," +
                   $"battlePhase={_flow?.CurrentBattlePhase.ToString() ?? "n/a"},frame={context?.LastFrame ?? 0}," +
                   $"recovery={MobaBattlePauseController.RecoveryPhaseName},auth={MobaBattlePauseController.RecoveryTransportAuthenticated}," +
                   $"catchUpStarted={MobaBattlePauseController.CatchUpRequestStarted},catchUpCompleted={MobaBattlePauseController.CatchUpRequestCompleted}," +
                   $"catchUpTarget={MobaBattlePauseController.RecoveryTargetFrame},latestLive={MobaBattlePauseController.LatestLiveFrame}," +
                   $"catchUpPayloads={MobaBattlePauseController.CatchUpPayloadCount},catchUpFrames={MobaBattlePauseController.CatchUpFrameCount}," +
                   $"recoveryError={MobaBattlePauseController.RecoveryError ?? "n/a"},roomError={_controller?.LastError ?? "n/a"}";
        }

        private static void Finish(bool success, string message)
        {
            if (_options == null) TryRestoreOptions();
            if (_options == null)
            {
                Debug.LogError("[MobaMultiplayerHeadless] " + message);
                EditorApplication.Exit(1);
                return;
            }

            try
            {
                _stage = success ? ClientStage.Passed : ClientStage.Failed;
                _stageDetail = message;
                WriteState(force: true);
                var result = new ClientResult
                {
                    success = success,
                    message = message,
                    state = CaptureState()
                };
                File.WriteAllText(
                    _options.ResultPath,
                    JsonConvert.SerializeObject(result, Formatting.Indented));
            }
            catch (Exception writeException)
            {
                Debug.LogException(writeException);
                success = false;
            }
            finally
            {
                _summonRejection?.Dispose();
                _summonRejection = null;
                BattleSessionFeature.TraceHeadlessStateSyncDispatch = false;
                _stateSyncPrediction?.Dispose();
                _stateSyncPrediction = null;
                _lifetime?.Cancel();
                SessionState.EraseBool(RunningKey);
                SessionState.EraseString(OptionsKey);
                Debug.Log("[MobaMultiplayerHeadless] " + message);
                EditorApplication.update -= ContinueInPlayMode;
                if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
                EditorApplication.Exit(success ? 0 : 1);
            }
        }

        private static bool TryRestoreOptions()
        {
            var json = SessionState.GetString(OptionsKey, string.Empty);
            if (string.IsNullOrWhiteSpace(json)) return false;
            _options = JsonConvert.DeserializeObject<ClientOptions>(json);
            if (_options == null) return false;
            if (_lifetime == null)
            {
                _lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(_options.TimeoutSeconds));
            }
            if (_stage == default) _stage = ClientStage.WaitingForStarter;
            return true;
        }

        private static void ResetRuntime(ClientOptions options)
        {
            _lobbyRound = 1;
            _options = options;
            _lifetime?.Dispose();
            _lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(options.TimeoutSeconds));
            _controller = null;
            _roomStore = null;
            _pushSynchronizer = null;
            _gatewayConfig = null;
            _flow = null;
            _gatewayDiagnostics = null;
            _operation = null;
            _starterOperation = null;
            _starterController = null;
            _stage = ClientStage.WaitingForStarter;
            _stageDetail = "opening Starter scene";
            _deadlineUtc = default;
            _gatewayConnectedUtc = default;
            _soloLobbyObservationStartedUtc = default;
            _movementStartedUtc = default;
            _skillStartedUtc = default;
            _nextStateWriteUtc = default;
            _battleBaselineFrame = 0;
            _ownerBaselinePosition = default;
            _hasOwnerBaseline = false;
            _movementStoppedUtc = default;
            _movementValidated = false;
            _hasMovementProgress = false;
            _lastMovementProgress = 0f;
            _maxBackwardMovement = 0f;
            _consecutiveBackwardFrames = 0;
            _maxConsecutiveBackwardFrames = 0;
            _movementLastObservedFrame = 0;
            _movementSampleCount = 0;
            _soloLobbyVerified = false;
            _skillBaselinePosition = default;
            _maxSkillDisplacement = 0f;
            _skillValidated = false;
            _frameReplacementRequested = false;
            _replacementFrame = 0;
            _replacementActorId = 0;
            _replacementTintVerified = false;
            _comparisonRenderFrame = -1;
            _settledEvidenceWorld = null;
            _settledEvidenceReceiver = null;
            _movementActor = _acceptedBeforeStop = 0;
            _hudCheck = _hudConfirmed = 0;
            _hudDeadline = default;
            _framePairs = _frameLead = 0;
            _frameNetworkRevision = string.Empty;
            _frameReadDenials = 0;
            FrameStop.Reset();
            _frameTintVerified = _replacementSkillSent = false;
            _replacementSkillFrame = _replacementSkillId = _replacementSubmitCount = 0;
            _frameDistance = 0;
            _replacementPresentationDeadline = default;
            _skillTargetActorId = 0;
            _skillTargetBaselineHp = 0f;
            _skillTargetMinimumHp = 0f;
            _skillTargetBaselineRuntimePosition = default;
            _skillTargetBaselinePresentedPosition = default;
            _skillTargetMaxRuntimeY = 0f;
            _skillTargetMaxPresentedY = 0f;
            _skillTargetRuntimeKnockupObserved = false;
            _skillTargetPresentedKnockupObserved = false;
            _skillTargetLanded = false;
            _skillTargetPresentedSampleObserved = false;
            _skillLastPosition = default;
            _skillLastRuntimePosition = default;
            _skillLastObservedFrame = 0;
            _skillStableFrameCount = 0;
            _hasSkillLastPosition = false;
            _pauseStartedUtc = default;
            _pausedAtFrame = 0;
            _pauseSettleFrame = 0;
            _pauseSettleSampledAtUtc = default;
            _resumedAtFrame = 0;
            _pauseResumeValidated = false;
            _memberWaitStartedUtc = default;
            _memberFrameAtWaitStart = 0;
            _coldRecoveryObserved = false;
            _coldInputFreezeObserved = false;
            _completionSettleStartedUtc = default;
            _projectileEventSubscription?.Dispose();
            _projectileEventSubscription = null;
            _skillProjectileEvents.Clear();
        }

        private enum ClientStage
        {
            WaitingForStarter = 0,
            StartingFromStarter = 1,
            WaitingForEntry = 2,
            WaitingForGateway = 3,
            WaitingForRoom = 4,
            CreatingRoom = 5,
            JoiningRoom = 6,
            ObservingSoloLobby = 7,
            WaitingAllReady = 8,
            StartingMatch = 9,
            WaitingForBattle = 10,
            BattleReady = 11,
            MovingPlayers = 12,
            ObservingMovement = 13,
            WaitingForPeerObservation = 14,
            SkillReady = 15,
            CastingSkill = 16,
            ObservingSkill = 17,
            WaitingForSkillSettle = 18,
            Passed = 19,
            Failed = 20,
            PausingClient = 21,
            ObservingPause = 22,
            WaitingForResume = 23,
            WaitingForOwnerResume = 24,
            WaitingForProcessTermination = 25,
            WaitingForColdReconnect = 26,
            WaitingForColdRecovery = 27,
            ObservingSummonRejection = 28,
            ObservingStateSyncPrediction = 29,
            WaitingForPeerExit,
            ReturningToLobby,
            WaitingForLobbyPeer,
            RestoringActiveRoom
        }

        private enum ClientRunMode
        {
            HotResume,
            ColdRestartSource,
            ColdReconnect,
            SummonRejection,
            StateSyncPrediction
        }

        private enum ClientRole
        {
            Owner,
            Member
        }

        [Serializable]
        private sealed class ClientOptions
        {
            public ClientRole Role;
            public ClientRunMode RunMode;
            public string Host = "127.0.0.1";
            public int Port = 4000;
            public string Region = "dev";
            public string ServerId = "local";
            public string SyncTemplateId = DemoMultiplayerSyncTemplates.MobaSettledFrameSync;
            public int SyncModel = 1;
            public bool EnableConfirmedAuthorityWorld;
            public bool CompareWorlds;
            public bool FrameSyncEvidence;
            public string StateSyncRecipe = "pipeline-buff-motion";
            public ClientRole StateSyncCaster = ClientRole.Owner;
            public bool StateSyncMovement;
            public bool StateSyncMoveCast;
            public int StateSyncLobbyRounds = 1;

            internal ClientOptions ForLobbyRound(int round)
            {
                if (StateSyncLobbyRounds == 1) return this;
                var copy = (ClientOptions)MemberwiseClone();
                var suffix = $".round-{round}";
                copy.OwnerObservedSignalPath += suffix;
                copy.MemberObservedSignalPath += suffix;
                if (round < StateSyncLobbyRounds)
                {
                    copy.ResultPath += suffix;
                    copy.StateSyncReplaceHero = false;
                }
                return copy;
            }
            public bool StateSyncReplaceHero;
            public int StateSyncReplacementHeroId;
            /// <summary>
            /// 仅在回环移动实验中隔离重复候选的两项启动校验。
            /// </summary>
            public bool IsolateRepeatedCandidateValidation;
            /// <summary>
            /// 仅在本地状态同步移动验收中采集时钟响应派发区间，不影响候选校验。
            /// </summary>
            public bool TraceStateSyncDispatch;
            /// <summary>
            /// 仅供回环状态同步移动对照，默认关闭暂停同向输入恢复。
            /// </summary>
            public bool ExperimentPausedHolds;
            public bool ExperimentStartLast;
            public string NetworkControlPath = string.Empty;
            public bool DelaySweep;
            internal readonly ReceiveDelaySweep Sweep = new();
            public string AccountId = string.Empty;
            public string SessionToken = string.Empty;
            public string RoomPath = string.Empty;
            public string MovementSignalPath = string.Empty;
            public string OwnerObservedSignalPath = string.Empty;
            public string MemberObservedSignalPath = string.Empty;
            public string SkillSignalPath = string.Empty;
            public string ColdReconnectSignalPath = string.Empty;
            public string StatePath = string.Empty;
            public string EventLogPath = string.Empty;
            public string ResultPath = string.Empty;
            public int TimeoutSeconds = 180;
            public int RequestTimeoutSeconds = 10;

            public static ClientOptions Parse(string[] args)
            {
                var roleText = Required(args, "-mobaHeadlessRole");
                if (!Enum.TryParse(roleText, ignoreCase: true, out ClientRole role))
                {
                    throw new ArgumentException("-mobaHeadlessRole must be owner or member.");
                }

                var runModeText = Value(args, "-mobaHeadlessRunMode") ?? "hotResume";
                if (!Enum.TryParse(runModeText, ignoreCase: true, out ClientRunMode runMode))
                {
                    throw new ArgumentException(
                        "-mobaHeadlessRunMode must be hotResume, coldRestartSource, coldReconnect, or summonRejection.");
                }

                var options = new ClientOptions
                {
                    Role = role,
                    RunMode = runMode,
                    Host = Value(args, "-gatewayHost") ?? "127.0.0.1",
                    Port = IntValue(args, "-gatewayPort", 4000),
                    Region = Value(args, "-gatewayRegion") ?? "dev",
                    ServerId = Value(args, "-gatewayServerId") ?? "local",
                    SyncTemplateId = Value(args, "-mobaHeadlessSyncTemplate") ?? DemoMultiplayerSyncTemplates.MobaSettledFrameSync,
                    SyncModel = IntValue(args, "-mobaHeadlessSyncModel", 1),
                    EnableConfirmedAuthorityWorld = IntValue(args, "-mobaHeadlessEnableConfirmedAuthorityWorld", 0) != 0,
                    CompareWorlds = IntValue(args, "-mobaHeadlessCompareWorlds", 0) != 0,
                    FrameSyncEvidence = IntValue(args, "-mobaHeadlessFrameSyncEvidence", 0) != 0,
                    StateSyncRecipe = Value(args, "-mobaHeadlessStateSyncRecipe") ?? "pipeline-buff-motion",
                    StateSyncMovement = bool.Parse(Value(args, "-mobaHeadlessStateSyncMovement") ?? "false"),
                    StateSyncMoveCast = bool.Parse(Value(args, "-mobaHeadlessStateSyncMoveCast") ?? "false"),
                    StateSyncLobbyRounds = IntValue(args, "-mobaHeadlessStateSyncLobbyRounds", 1),
                    StateSyncReplaceHero = bool.Parse(Value(args, "-mobaHeadlessStateSyncReplaceHero") ?? "false"),
                    StateSyncReplacementHeroId = int.Parse(Value(args, "-mobaHeadlessStateSyncReplacementHeroId") ?? "3007", CultureInfo.InvariantCulture),
                    IsolateRepeatedCandidateValidation = bool.Parse(Value(args, "-mobaHeadlessIsolateRepeatedCandidateValidation") ?? "false"),
                    TraceStateSyncDispatch = bool.Parse(Value(args, "-mobaHeadlessTraceStateSyncDispatch") ?? "false"),
                    ExperimentPausedHolds = bool.Parse(Value(args, "-mobaHeadlessExperimentPausedHolds") ?? "false"),
                    ExperimentStartLast = bool.Parse(Value(args, "-mobaHeadlessExperimentStartLast") ?? "false"),
                    StateSyncCaster = Enum.TryParse<ClientRole>(Value(args, "-mobaHeadlessStateSyncCaster") ?? "owner", true, out var caster)
                        ? caster : throw new ArgumentException("-mobaHeadlessStateSyncCaster must be owner or member."),
                    NetworkControlPath = Value(args, "-mobaHeadlessNetworkControl") ?? string.Empty,
                    DelaySweep = IntValue(args, "-mobaHeadlessDelaySweep", 0) != 0,
                    AccountId = Required(args, "-mobaHeadlessAccount"),
                    RoomPath = FullPath(Required(args, "-mobaHeadlessRoomPath")),
                    MovementSignalPath = FullPath(Required(args, "-mobaHeadlessMovementSignal")),
                    OwnerObservedSignalPath = FullPath(Required(args, "-mobaHeadlessOwnerObservedSignal")),
                    MemberObservedSignalPath = FullPath(Required(args, "-mobaHeadlessMemberObservedSignal")),
                    SkillSignalPath = FullPath(Required(args, "-mobaHeadlessSkillSignal")),
                    ColdReconnectSignalPath = FullPath(Required(args, "-mobaHeadlessColdReconnectSignal")),
                    StatePath = FullPath(Required(args, "-mobaHeadlessState")),
                    EventLogPath = FullPath(Required(args, "-mobaHeadlessEvents")),
                    ResultPath = FullPath(Required(args, "-mobaHeadlessResult")),
                    TimeoutSeconds = IntValue(args, "-mobaHeadlessTimeoutSeconds", 180),
                    RequestTimeoutSeconds = IntValue(args, "-mobaHeadlessRequestTimeoutSeconds", 10)
                };

                if (options.Port <= 0 || options.Port > 65535) throw new ArgumentOutOfRangeException(nameof(options.Port));
                if (string.IsNullOrWhiteSpace(options.SyncTemplateId)) throw new ArgumentException("Sync template is required.");
                if (options.SyncModel <= 0) throw new ArgumentOutOfRangeException(nameof(options.SyncModel));
                if (options.TimeoutSeconds < 30) throw new ArgumentOutOfRangeException(nameof(options.TimeoutSeconds));
                options.SyncTemplateId = options.SyncTemplateId.Trim();
                if ((options.IsolateRepeatedCandidateValidation || options.TraceStateSyncDispatch || options.ExperimentPausedHolds || options.ExperimentStartLast) &&
                    (options.RunMode != ClientRunMode.StateSyncPrediction || !options.StateSyncMovement ||
                     options.SyncModel != 2 || options.SyncTemplateId != "moba-state-sync-authority" ||
                     (options.Host != "127.0.0.1" && !string.Equals(options.Host, "localhost", StringComparison.OrdinalIgnoreCase))))
                    throw new ArgumentException("Prediction experiments and dispatch tracing require loopback StateSync movement.");
                return options;
            }

            private static string Required(string[] args, string name) =>
                Value(args, name) ?? throw new ArgumentException(name + " is required.");

            private static string? Value(string[] args, string name)
            {
                for (var i = 0; i + 1 < args.Length; i++)
                {
                    if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
                }
                return null;
            }

            private static int IntValue(string[] args, string name, int fallback) =>
                int.TryParse(Value(args, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                    ? value
                    : fallback;

            private static string FullPath(string value) => Path.GetFullPath(value);
        }

        [Serializable]
        private sealed class RoomCoordination
        {
            public string roomId = string.Empty;
            public ulong numericRoomId;
            public string ownerAccountId = string.Empty;
        }

        [Serializable]
        private sealed class ClientResult
        {
            public bool success;
            public string message = string.Empty;
            public ClientState state = new ClientState();
        }

        [Serializable]
        private sealed class ClientState
        {
            public string timestampUtc = string.Empty;
            public string role = string.Empty;
            public string runMode = string.Empty;
            public string accountId = string.Empty;
            public string stage = string.Empty;
            public string detail = string.Empty;
            public bool success;
            public string gatewayConnectionState = string.Empty;
            public bool roomOperationActive;
            public string roomOperationStatus = string.Empty;
            public string roomFlowState = string.Empty;
            public string roomError = string.Empty;
            public bool flowFaulted;
            public bool selectionRemote;
            public bool battleEntryCanEnter;
            public bool assetTransferSourceRegistered;
            public bool preloadedLeaseAvailable;
            public bool assetLoading;
            public bool assetLoadCompleted;
            public bool assetLoadSuccess;
            public string assetLoadError = string.Empty;
            public string currentAssetKey = string.Empty;
            public int assetLoadedCount;
            public int assetTotalCount;
            public string roomId = string.Empty;
            public ulong numericRoomId;
            public string roomPhase = string.Empty;
            public long roomRevision;
            public long roomEventSequence;
            public bool roomStoreStale;
            public long roomPushCount;
            public long roomPushAppliedCount;
            public long roomPushLastRevision;
            public string roomPushLastUtc = string.Empty;
            public long roomRefreshFallbackCount;
            public string battleId = string.Empty;
            public ulong worldId;
            public int playerCount;
            public bool canStart;
            public bool soloLobbyVerified;
            public string rootPhase = string.Empty;
            public string battlePhase = string.Empty;
            public string syncMode = string.Empty;
            public bool syncCapabilityPresent;
            public int syncCapabilityMetadataVersion;
            public string syncCapabilityProfileName = string.Empty;
            public int syncCapabilityClientPlayback;
            public int syncCapabilityInput;
            public int syncCapabilitySnapshot;
            public bool storeSyncCapabilityPresent;
            public int storeSyncCapabilityMetadataVersion;
            public string storeSyncCapabilityProfileName = string.Empty;
            public int frame;
            public int confirmedFrame;
            public int predictedFrame;
            public string recoveryPhase = string.Empty;
            public bool recoveryTransportAuthenticated;
            public int recoveryTargetFrame;
            public int recoveryLatestLiveFrame;
            public bool catchUpRequestStarted;
            public bool catchUpRequestCompleted;
            public int catchUpPayloadCount;
            public int catchUpFrameCount;
            public string recoveryError = string.Empty;
            public bool coldRecoveryObserved;
            public bool coldInputFreezeObserved;
            public string localPlayerId = string.Empty;
            public int localActorId;
            public bool inputFeatureAttached;
            public bool inputFeatureHasContext;
            public bool inputCanSubmit;
            public int inputTargetFrame;
            public int latestSettledFrame;
            public int inputTickCount;
            public int moveReadCount;
            public int moveSubmitAttemptCount;
            public int moveSubmitSuccessCount;
            public int skillSubmitAttemptCount;
            public int skillSubmitSuccessCount;
            public int inputResponseCompletedCount;
            public int inputResponseAcceptedCount;
            public int inputResponseRejectedCount;
            public int inputResponseFailedCount;
            public int inputResponseLastServerFrame;
            public int inputResponseLastAcceptedFrame;
            public int inputResponseLastReasonCode;
            public bool inputResponseLastShouldResync;
            public string inputResponseLastStatus = string.Empty;
            public string inputResponseLastMessage = string.Empty;
            public string inputResponseLastFailure = string.Empty;
            public long predictionRollbackCount;
            public long predictionRollbackRestoreFailed;
            public long predictionReplayTimeoutCount;
            public long predictionMismatchCount;
            public long predictionDroppedLocalInputBatches;
            public bool predictionReplaying;
            public int movementSampleCount;
            public float maxBackwardMovement;
            public bool skillValidated;
            public int replacementFrame;
            public int replacementActorId;
            public int comparisonSamples;
            public int comparisonLead;
            public float comparisonMaxDistance;
            public string networkRevision = string.Empty;
            public float? stoppedDistance;
            public string stoppedRevision = string.Empty;
            public int comparisonActor, stoppedActor, stoppedSamples, stoppedConfirmed;
            public bool comparisonTintVerified;
            public bool replacementTintVerified;
            public int replacementSkillId;
            public int replacementSkillFrame;
            public float maxSkillDisplacement;
            public bool pauseResumeValidated;
            public int pausedAtFrame;
            public int resumedAtFrame;
            public int skillStableFrameCount;
            public int skillTargetActorId;
            public float skillTargetBaselineHp;
            public float skillTargetMinimumHp;
            public float skillTargetDamage;
            public float skillTargetRuntimeRise;
            public float skillTargetPresentedRise;
            public bool skillTargetRuntimeKnockupObserved;
            public bool skillTargetPresentedKnockupObserved;
            public bool skillTargetLanded;
            public string[] skillProjectileEvents = Array.Empty<string>();
            public List<ActorState> actors = new List<ActorState>();
        }

        [Serializable]
        private sealed class ActorState
        {
            public string accountId = string.Empty;
            public string playerId = string.Empty;
            public int actorId;
            public int heroId;
            public int teamId;
            public long joinOrdinal;
            public bool ready;
            public bool online;
            public bool hasPosition;
            public float x;
            public float y;
            public float z;
            public float runtimeX;
            public float runtimeY;
            public float runtimeZ;
            public float moveDx;
            public float moveDz;
        }
    }
}
