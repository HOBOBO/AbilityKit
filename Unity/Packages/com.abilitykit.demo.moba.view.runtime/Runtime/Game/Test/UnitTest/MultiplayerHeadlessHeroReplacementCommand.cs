using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Flow;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Battle;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.SettledFrames;
using AbilityKit.Protocol.Room;
using GatewayStateSyncSnapshotDecoder = AbilityKit.Demo.Moba.Share.GatewayStateSyncSnapshotDecoder;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AbilityKit.Game.Test.UnitTest
{
    [InitializeOnLoad]
    public static class MultiplayerHeadlessHeroReplacementCommand
    {
        private const string StartConfigPath = "Packages/com.abilitykit.demo.moba.view.runtime/Configs/BattleStart/BattleStartConfig.asset";
        private const string RemotePresetPath = "Packages/com.abilitykit.demo.moba.view.runtime/Configs/BattleStart/BattleStartPreset_远程.asset";
        private const string GatewayConfigPath = "Packages/com.abilitykit.demo.moba.view.runtime/Configs/BattleStart/BattleGatewayConfig.asset";
        private const string RunningKey = "AbilityKit.MultiplayerHeadlessHeroReplacement.Running";
        private const string ResultPathKey = "AbilityKit.MultiplayerHeadlessHeroReplacement.ResultPath";
        private const int InitialHeroId = 1001;
        private const int ReplacementHeroId = 1002;
        private static readonly TimeSpan OverallTimeout = TimeSpan.FromMinutes(3);
        private static readonly TimeSpan ReplacementTimeout = TimeSpan.FromMinutes(1);

        private static int _updates;
        private static string _lastStage;
        private static HeadlessStage _stage;
        private static Task _operation;
        private static CancellationTokenSource _lifetime;
        private static BattleStartConfig _runtimeConfig;
        private static BattleStartPresetSO _runtimePreset;
        private static BattlePlayersConfigSO _runtimePlayers;
        private static MultiplayerRoomFlowController _controller;
        private static GatewayMultiplayerRoomSession _roomSession;
        private static ClientRoomStore _roomStore;
        private static GameFlowDomain _flow;
        private static uint _authoritativePlayerId;
        private static string _playerId;
        private static int _oldActorId;
        private static int _newActorId;
        private static int _submittedFrame;
        private static int _baselineRevision;
        private static DateTime _deadlineUtc;
        private static DateTime _replacementDeadlineUtc;
        private static float _cooldownBefore;
        private static float _cooldownDeadline;
        private static DateTime _firstCooldownObservedUtc;
        private static readonly object EvidenceGate = new object();
        private static readonly Dictionary<int, WireSettledFrame> SettledEvidence = new Dictionary<int, WireSettledFrame>();
        private static NetworkTransport _observedTransport;
        private static int _lifecycleFrame;
        private static int _replacementCount;
        private static float _movementStartX;
        private static int _lastFullStateFrame;
        private static int _recoveryAfterFrame;
        private static int _fullStatePushCount;
        private static int _recoveryAfterPushCount;
        private static int _recoveryFullFrame;
        private static Task<bool> _fullStateRequest;
        private static DateTime _fullStateDeadline;
        private static bool GmHudMode => GetArgValue("-gmHud") == "true";
        private static bool GmFrameMode => GmHudMode && GetArgValue("-gmHudSync") == "FrameSync";
        private static bool ExpectGmDenied => GetArgValue("-expectGmDenied") == "true";
        private static int TargetHeroId => GmHudMode ? (_replacementCount == 0 ? 3006 : 3007) : ReplacementHeroId;

        static MultiplayerHeadlessHeroReplacementCommand()
        {
            EditorApplication.update -= ContinueInPlayMode;
            EditorApplication.update += ContinueInPlayMode;
        }

        public static void Run()
        {
            var resultPath = GetArgValue("-multiplayerHeadlessResult");
            if (string.IsNullOrWhiteSpace(resultPath))
            {
                // Default to local/Logs/headless/ under the repository root (Unity/.. = repo root).
                // Named by timestamp so repeated runs do not overwrite each other.
                // Override with -multiplayerHeadlessResult for CI or ad-hoc diagnostic snapshots.
                var headlessDir = Path.GetFullPath("../../local/Logs/headless");
                Directory.CreateDirectory(headlessDir);
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                resultPath = Path.Combine(headlessDir, $"MultiplayerHeadlessHeroReplacement-{stamp}.xml");
            }

            try
            {
                ResetState();
                /*
                 * 高频业务日志只保留正文，避免批处理堆栈输出反过来拖慢网络采样。
                 */
                Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
                Application.SetStackTraceLogType(LogType.Warning, StackTraceLogType.None);
                SessionState.SetBool(RunningKey, true);
                SessionState.SetString(ResultPathKey, resultPath);

                if (GmHudMode)
                {
                    DemoGameplayTestLauncher.Clear();
                    EditorSceneManager.OpenScene("Assets/Scenes/StarterScene.unity", OpenSceneMode.Single);
                    _stage = HeadlessStage.WaitingForStarter;
                }
                else DemoGameplayTestLauncher.OpenMobaLocalForPlay();

                var gateway = LoadAsset<BattleGatewayConfigSO>(GatewayConfigPath);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception exception)
            {
                Finish(false, "EXCEPTION: " + exception);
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
                _updates++;
                if (_deadlineUtc == default)
                {
                    _deadlineUtc = DateTime.UtcNow + OverallTimeout;
                }

                if (DateTime.UtcNow > _deadlineUtc)
                {
                    throw new TimeoutException("Multiplayer headless hero replacement timed out. " + BuildDiagnostic());
                }

                Tick();
            }
            catch (Exception exception)
            {
                Finish(false, "EXCEPTION: " + exception + " | " + BuildDiagnostic());
            }
        }

        private static void Tick()
        {
            if (_stage == HeadlessStage.WaitingForStarter)
            {
                var starter = Object.FindObjectOfType<AbilityKit.Starter.StarterController>();
                if (starter == null) return;
                StartOperation(starter.LaunchMobaAutomatedAsync("gm-hud-" + Guid.NewGuid().ToString("N"),
                    GetArgValue("-gatewayHost") ?? "127.0.0.1", GetIntArgValue("-gatewayPort", 41101),
                    "local", "moba-smoke", TimeSpan.FromSeconds(60),
                    suppressAutomaticLobbyActions: true,
                    syncTemplateId: GmFrameMode ? "moba-settled-frame-sync-v2" : "moba-state-sync-authority"),
                    HeadlessStage.StartingFromStarter, "startingAuthenticatedLobby");
                return;
            }
            if (_stage == HeadlessStage.StartingFromStarter)
            {
                if (!CompleteOperation("starterLaunch")) return;
                _stage = HeadlessStage.WaitingForEntry;
            }
            var entry = Object.FindObjectOfType<GameEntry>();
            if (entry == null || !GameEntry.IsInitialized)
            {
                Stage("waitingForGameEntry");
                return;
            }

            switch (_stage)
            {
                case HeadlessStage.WaitingForEntry:
                    _lifetime?.Dispose();
                    _lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                    CreateRuntimeConfiguration();
                    _flow = entry.Get<GameFlowDomain>();
                    _controller = entry.Get<MultiplayerRoomFlowController>();
                    _roomSession = entry.Get<GatewayMultiplayerRoomSession>();
                    _roomStore = entry.Get<ClientRoomStore>();
                    var selection = entry.Get<LobbyBattleEntrySelection>();
                    selection.SelectRemote(_runtimeConfig, _runtimePreset);
                    _stage = HeadlessStage.WaitingForGateway;
                    Stage("remotePresetSelected");
                    return;

                case HeadlessStage.WaitingForGateway:
                    var gatewayDiagnostics = entry.Get<IMultiplayerGatewayDiagnostics>();
                    if (gatewayDiagnostics.ConnectionState != ConnectionState.Connected)
                    {
                        Stage("waitingForGateway." + gatewayDiagnostics.ConnectionState);
                        return;
                    }

                    StartOperation(
                        _controller.StartCreateRoomAsync(
                            new MultiplayerRoomLaunchSpec
                            {
                                Region = _runtimePreset.GatewaySO.Region,
                                ServerId = _runtimePreset.GatewaySO.ServerId,
                                RoomType = "moba",
                                SyncTemplateId = GmHudMode && !GmFrameMode ? "moba-state-sync-authority" : "moba-settled-frame-sync-v2",
                                RoomTitle = "Unity single-client frame-sync acceptance",
                                MaxPlayers = 1,
                                MinPlayers = 1,
                                TagBundleVersion = AbilityKit.Demo.Moba.Services.MobaGameplayTagCatalog.VerifyPublishedBundle(
                                    new AbilityKit.Demo.Moba.View.Config.ResourcesTextAssetLoader())
                            },
                            _lifetime.Token),
                        HeadlessStage.CreatingRoom,
                        "creatingSinglePlayerRoom");
                    return;

                case HeadlessStage.CreatingRoom:
                    if (!CompleteOperation("createRoom")) return;
                    ConfigureAuthoritativePlayer();
                    var initial = _runtimePlayers.Team1Players[0];
                    StartOperation(
                        _controller.PickHeroAsync(
                            new MultiplayerLoadoutSpec(
                                initial.HeroId,
                                (int)initial.TeamId,
                                initial.SpawnIndex,
                                initial.Level,
                                initial.AttributeTemplateId,
                                initial.BasicAttackSkillId,
                                initial.SkillIds),
                            _lifetime.Token),
                        HeadlessStage.ConfiguringHero,
                        "configuringInitialHero");
                    return;

                case HeadlessStage.ConfiguringHero:
                    if (!CompleteOperation("pickHero")) return;
                    StartOperation(
                        _controller.SetReadyAsync(true, _lifetime.Token),
                        HeadlessStage.SettingReady,
                        "settingReady");
                    return;

                case HeadlessStage.SettingReady:
                    if (!CompleteOperation("setReady")) return;
                    if (_controller.CurrentSnapshot == null || !_controller.CurrentSnapshot.CanStart)
                    {
                        throw new InvalidOperationException("One-player MOBA room did not become startable.");
                    }

                    StartOperation(
                        _controller.BeginLoadingAsync(_lifetime.Token),
                        HeadlessStage.BeginningLoading,
                        "beginningLoading");
                    return;

                case HeadlessStage.BeginningLoading:
                    if (!CompleteOperation("beginLoading")) return;
                    if (GmHudMode)
                    {
                        /*
                         * 正式大厅自动负责资源加载及开战，工具只等待该链完成，避免重复上报。
                         */
                        _stage = HeadlessStage.WaitingForInMatch;
                        return;
                    }
                    StartOperation(
                        _controller.ReportAssetsLoadedAsync(_lifetime.Token),
                        HeadlessStage.ReportingAssets,
                        "reportingAssetsLoaded");
                    return;

                case HeadlessStage.ReportingAssets:
                    if (!CompleteOperation("reportAssetsLoaded")) return;
                    StartOperation(
                        _controller.WaitForBattleStartAsync(_lifetime.Token),
                        HeadlessStage.WaitingForBattleStart,
                        "waitingForAuthoritativeBattleStart");
                    return;

                case HeadlessStage.WaitingForBattleStart:
                    if (!CompleteOperation("waitForBattleStart")) return;
                    _stage = HeadlessStage.WaitingForInMatch;
                    Stage("waitingForFormalLobbyBattleEntry");
                    return;

                case HeadlessStage.WaitingForInMatch:
                    if (_flow.CurrentBattlePhase != MobaBattleState.InMatch ||
                        !entry.TryGet(out BattleContext context) ||
                        context.Plan.HostMode != BattleHostMode.GatewayRemote ||
                        !(GmHudMode ? (context.LocalActorId > 0) : TryResolvePlayerActor(context, out _oldActorId)))
                    {
                        Stage("waitingForInMatchAndLocalActor");
                        return;
                    }

                    if (GmHudMode) _oldActorId = context.LocalActorId;
                    else context.LocalActorId = _oldActorId;
                    if (GmHudMode)
                    {
                        if (context.Plan.UsesStateSyncAuthority == GmFrameMode || !context.Plan.World.EnableGmTools)
                            throw new InvalidOperationException("GM HUD acceptance requires the selected sync mode and explicit tools.");
                        if (!context.CanSubmitGameplayInput || ReadHudInput()?.SkillSpecs.ContainsKey(1) != true || ReadHudCooldown() < 0)
                        {
                            Stage("waitingForCommittedHudBinding");
                            return;
                        }
                        _observedTransport = context.Session.NetworkTransport;
                        if (_observedTransport == null) throw new InvalidOperationException("A real network transport is required.");
                        _observedTransport.RawServerPushReceived += ObserveSettledFrame;
                        context.SubmitHudSkillAim(1, 0f, 1f, false);
                        _stage = HeadlessStage.WaitingForCooldown;
                        Stage("initialHudCastSubmitted");
                        return;
                    }
                    SubmitReplacement(context);
                    return;

                case HeadlessStage.WaitingForCooldown:
                    if (!entry.TryGet(out BattleContext cooling)) return;
                    _cooldownBefore = ReadHudCooldown();
                    if (_cooldownBefore < 3f)
                    {
                        Stage("waitingForAuthoritativeHudCooldown." + ReadCooldownDiagnostic(entry));
                        return;
                    }
                    /*
                     * 首次施法会同步加载表现资源，待首轮资源加载和 Cast 推进后再采样 GM，
                     * 避免把冷启动阻塞造成的过期输入当作冷却领域执行失败。
                     */
                    if (_firstCooldownObservedUtc == default)
                    {
                        _firstCooldownObservedUtc = DateTime.UtcNow;
                        return;
                    }
                    if ((DateTime.UtcNow - _firstCooldownObservedUtc).TotalSeconds < 1.5) return;
                    var debug = new BattleLocalDebugController(() => cooling, () => BattleFlowDebugProvider.CurrentHud);
                    _submittedFrame = BattleInputSubmitter.ResolveFrame(cooling);
                    if (!debug.TryResetCooldowns(out var resetMessage)) throw new InvalidOperationException(resetMessage);
                    if (ExpectGmDenied && !GmFrameMode && !debug.TryReplaceHero(TargetHeroId, out var deniedMessage))
                        throw new InvalidOperationException(deniedMessage);
                    _cooldownDeadline = Time.unscaledTime + Math.Min(2f, _cooldownBefore * .5f);
                    _stage = HeadlessStage.WaitingForCooldownReset;
                    Stage("gmCooldownResetSubmitted.before=" + _cooldownBefore);
                    return;

                case HeadlessStage.WaitingForCooldownReset:
                    if (ExpectGmDenied && !GmFrameMode && entry.TryGet(out BattleContext stateDenied) &&
                        Time.unscaledTime > _cooldownDeadline - .5f && stateDenied.LastFrame > _submittedFrame + 2 &&
                        ReadHudCooldown() > 2f && stateDenied.LocalActorId == _oldActorId)
                    {
                        var deniedLoadout = stateDenied.BuildEffectivePlayerLoadouts().Single(p => p.PlayerId.Value == _playerId);
                        if (deniedLoadout.HeroId != InitialHeroId) throw new InvalidOperationException("Disabled GM changed the authoritative hero.");
                        Finish(true, "PASS: StateSync server GM disabled; subsequent authoritative snapshots retain hero and live HUD cooldown before natural expiry. State observation only; no command receipt inferred.");
                        return;
                    }
                    if (ExpectGmDenied && entry.TryGet(out BattleContext denied) &&
                        HasSettledCommand(_submittedFrame, MobaOpCodes.Input.DebugResetCooldowns, 2) &&
                        HasConfirmed(denied, _submittedFrame) && ReadHudCooldown() > 2f)
                    {
                        Finish(true, "PASS: server GM disabled; reset explicitly rejected in authoritative settled frame; live HUD cooldown retained after correction. " + ReadCooldownDiagnostic(entry));
                        return;
                    }
                    if (Time.unscaledTime > _cooldownDeadline)
                        throw new TimeoutException("GM did not reset HUD cooldown before its natural expiry. " + ReadCooldownDiagnostic(entry));
                    if (ExpectGmDenied || ReadHudCooldown() != 0f || !entry.TryGet(out BattleContext reset)) return;
                    reset.SubmitHudSkillAim(1, 0f, 1f, false);
                    _stage = HeadlessStage.WaitingForRecast;
                    Stage("gmCooldownResetAppliedToHud");
                    return;

                case HeadlessStage.WaitingForRecast:
                    if (ReadHudCooldown() < 2f || !entry.TryGet(out BattleContext recast)) return;
                    if (GmFrameMode)
                    {
                        lock (EvidenceGate)
                        {
                            if (!HasSettledCommand(_submittedFrame, MobaOpCodes.Input.DebugResetCooldowns, 1) ||
                                !SettledEvidence.Values.Any(frame => frame.Frame > _submittedFrame &&
                                    frame.Decisions.Any(decision => decision.Accepted) && HasConfirmed(recast, frame.Frame))) return;
                        }
                        var frameDebug = new BattleLocalDebugController(() => recast, () => BattleFlowDebugProvider.CurrentHud);
                        if (frameDebug.TryReplaceHero(ReplacementHeroId, out var reason) || frameDebug.CanReplaceHero)
                            throw new InvalidOperationException("FrameSync unexpectedly enabled lifecycle GM.");
                        /*
                         * 越权探针只验证服务端能力裁决，预留一秒避免被首次重施法的资源加载挤成过期输入。
                         */
                        _lifecycleFrame = BattleInputSubmitter.ResolveFrame(recast) + recast.Plan.World.TickRate;
                        var lifecycle = BattleInputCommandFactory.CreateDebugReplaceHero(_lifecycleFrame, new PlayerId(_playerId), ReplacementHeroId);
                        if (!new BattleInputSubmitter(recast, new PlayerId(_playerId), BattleInputSessionIdentity.ResolveWorldId(recast.Plan)).Submit(in lifecycle))
                            throw new InvalidOperationException("Lifecycle rejection probe could not be submitted.");
                        _stage = HeadlessStage.WaitingForLifecycleRejection;
                        Stage("waitingForAuthoritativeLifecycleRejection." + reason);
                        return;
                    }
                    SubmitReplacement(recast);
                    return;

                case HeadlessStage.WaitingForLifecycleRejection:
                    if (!entry.TryGet(out BattleContext lifecycleContext) || !HasConfirmed(lifecycleContext, _lifecycleFrame) ||
                        !HasSettledCommand(_lifecycleFrame, MobaOpCodes.Input.DebugReplaceHero, 2)) return;
                    if (lifecycleContext.LocalActorId != _oldActorId || lifecycleContext.RuntimePlayerLoadoutRevision != 0)
                        throw new InvalidOperationException("Rejected lifecycle GM changed the live control binding.");
                    Finish(true, "PASS: FrameSync GM reset and subsequent skill authoritatively settled and consumed by live HUD; " +
                        "lifecycle rejected by UI and server, binding retained. " + ReadCooldownDiagnostic(entry));
                    return;

                case HeadlessStage.WaitingForReplacement:
                    if (!entry.TryGet(out BattleContext ctx))
                    {
                        Stage("waitingForReplacementContext");
                        return;
                    }

                    if (!TryValidateReplacement(ctx, out var validation))
                    {
                        if (_replacementDeadlineUtc != default && DateTime.UtcNow > _replacementDeadlineUtc)
                            throw new TimeoutException("Hero replacement did not return through authoritative state. " + validation);
                        Stage("waitingForAuthoritativeReplacement." + validation);
                        return;
                    }

                    if (!GmHudMode) { Finish(true, BuildSuccess(ctx, validation)); return; }
                    if (!ctx.EntityQuery.TryGetTransform(new AbilityKit.Game.Battle.Entity.BattleNetId(ctx.LocalActorId), out var transform) || transform == null) return;
                    _movementStartX = transform.Position.x;
                    ctx.BeginHudMove();
                    ctx.SetHudMove(1f, 0f);
                    _stage = HeadlessStage.WaitingForMovement;
                    Stage("replacementHudBound.hero=" + TargetHeroId);
                    return;

                case HeadlessStage.WaitingForMovement:
                    if (!entry.TryGet(out BattleContext moving) ||
                        !moving.EntityQuery.TryGetTransform(new AbilityKit.Game.Battle.Entity.BattleNetId(moving.LocalActorId), out var moved) ||
                        moved == null || moved.Position.x <= _movementStartX + .1f) return;
                    moving.EndHudMove();
                    moving.SetHudMove(0f, 0f);
                    moving.SubmitHudSkillAim(1, 0f, 1f);
                    _stage = HeadlessStage.WaitingForReplacementCast;
                    Stage("replacementHudCastSubmitted.hero=" + TargetHeroId);
                    return;

                case HeadlessStage.WaitingForReplacementCast:
                    if (ReadHudCooldown() <= .1f || !entry.TryGet(out BattleContext castReplacement)) return;
                    _replacementCount++;
                    if (_replacementCount < 2) { SubmitReplacement(castReplacement); return; }
                    _newActorId = castReplacement.LocalActorId;
                    _baselineRevision = castReplacement.RuntimePlayerLoadoutRevision;
                    _recoveryAfterFrame = castReplacement.LastFrame;
                    lock (EvidenceGate) { _recoveryAfterPushCount = _fullStatePushCount; _recoveryFullFrame = 0; }
                    _stage = HeadlessStage.WaitingForFullState;
                    _fullStateRequest = _observedTransport.RequestFullStateSyncAsync("gm-hud-baseline-acceptance", _recoveryAfterFrame);
                    _fullStateDeadline = DateTime.UtcNow.AddSeconds(10);
                    Stage("completeStateRequested.after=" + _recoveryAfterFrame);
                    return;

                case HeadlessStage.WaitingForFullState:
                    if (DateTime.UtcNow > _fullStateDeadline)
                        throw new TimeoutException($"Full state was not consumed: task={_fullStateRequest.Status},full={_lastFullStateFrame},count={_fullStatePushCount},before={_recoveryAfterPushCount},requestedAfter={_recoveryAfterFrame},current={BattleFlowDebugProvider.Current?.LastFrame}.");
                    if (!_fullStateRequest.IsCompleted) return;
                    if (!_fullStateRequest.GetAwaiter().GetResult()) throw new InvalidOperationException("Full state request rejected.");
                    int fullFrame;
                    int fullCount;
                    lock (EvidenceGate) { fullFrame = _recoveryFullFrame; fullCount = _fullStatePushCount; }
                    if (fullCount <= _recoveryAfterPushCount || fullFrame < _recoveryAfterFrame ||
                        !entry.TryGet(out BattleContext recovered) || recovered.LastFrame < fullFrame) return;
                    if (recovered.LocalActorId != _newActorId || recovered.RuntimePlayerLoadoutRevision != _baselineRevision ||
                        recovered.BuildEffectivePlayerLoadouts().Single(p => p.PlayerId.Value == _playerId).HeroId != 3007 ||
                        !recovered.CanSubmitGameplayInput || ReadHudInput()?.SkillSpecs.ContainsKey(1) != true)
                        throw new InvalidOperationException("Full state changed the committed hero or HUD binding.");
                    Finish(true, "PASS: StateSync GM cooldown reset and recast consumed by live HUD; two hero replacements, skill template/aim bindings and subsequent HUD movement and casting verified. " +
                        $"cooldownBefore={_cooldownBefore},replacements={_replacementCount},actor={recovered.LocalActorId},revision={recovered.RuntimePlayerLoadoutRevision},fullFrame={fullFrame}");
                    return;

                default:
                    throw new InvalidOperationException("Unsupported headless stage: " + _stage);
            }
        }

        private static void SubmitReplacement(BattleContext context)
        {
            _oldActorId = context.LocalActorId;
            _baselineRevision = context.RuntimePlayerLoadoutRevision;
            var plan = context.Plan;
            _submittedFrame = BattleInputSubmitter.ResolveFrame(context);
            var playerId = new PlayerId(_playerId);
            var command = BattleInputCommandFactory.CreateDebugReplaceHero(
                _submittedFrame,
                playerId,
                TargetHeroId);
            if (GmHudMode)
            {
                var debug = new BattleLocalDebugController(() => context, () => BattleFlowDebugProvider.CurrentHud);
                if (!debug.TryReplaceHero(TargetHeroId, out var message)) throw new InvalidOperationException(message);
            }
            else if (!new BattleInputSubmitter(context, playerId, new WorldId(context.Plan.World.WorldId)).Submit(in command))
                throw new InvalidOperationException("Hero replacement submit failed.");
            _replacementDeadlineUtc = DateTime.UtcNow + ReplacementTimeout;
            _stage = HeadlessStage.WaitingForReplacement;
            Stage("replacementSubmitted");
        }


        private static BattleHudInputController ReadHudInput()
        {
            var hud = BattleFlowDebugProvider.CurrentHud;
            return hud == null ? null : typeof(BattleHudFeature)
                .GetField("_inputController", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(hud) as BattleHudInputController;
        }

        private static void ObserveSettledFrame(uint opCode, ArraySegment<byte> payload)
        {
            if (opCode == RoomGatewayOpCodes.SnapshotPushed || opCode == RoomGatewayOpCodes.DeltaSnapshotPushed)
            {
                var snapshot = GatewayStateSyncSnapshotDecoder.Decode(payload);
                if (snapshot.IsFullSnapshot) lock (EvidenceGate)
                {
                    _lastFullStateFrame = Math.Max(_lastFullStateFrame, snapshot.Frame);
                    _fullStatePushCount++;
                    if (_stage == HeadlessStage.WaitingForFullState && _recoveryFullFrame == 0 && snapshot.Frame >= _recoveryAfterFrame)
                        _recoveryFullFrame = snapshot.Frame;
                }
                return;
            }
            if (opCode != SettledFrameProtocol.FramePushed) return;
            var frame = SettledFrameProtocol.Decode<WireSettledFrame>(payload);
            lock (EvidenceGate) SettledEvidence[frame.Frame] = frame;
        }

        private static bool HasSettledCommand(int frame, int opCode, byte disposition)
        {
            lock (EvidenceGate)
                return SettledEvidence.TryGetValue(frame, out var settled) && settled.Commands.Count(command =>
                    command.PlayerId == _authoritativePlayerId && command.OpCode == opCode && command.Disposition == disposition) == 1;
        }

        private static bool HasConfirmed(BattleContext context, int frame) =>
            context.PredictionStats != null && context.PredictionStats.TryGetFrames(
                BattleInputSessionIdentity.ResolveWorldId(context.Plan), out var confirmed, out _) && confirmed.Value >= frame;

        private static float ReadHudCooldown()
        {
            var input = ReadHudInput();
            var ui = input == null ? null : typeof(BattleHudInputController).GetField("_inputUi", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(input) as BattleHudInputUi;
            var button = ui?.SkillViews.FirstOrDefault(view => view != null && view.InputSlot == 1);
            return button == null ? -1f : ((SkillCooldownPresentationState)button.GetType()
                .GetField("_cooldownState", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(button)).GetRemainingSeconds(Time.unscaledTime);
        }

        private static string ReadCooldownDiagnostic(GameEntry entry)
        {
            if (!entry.TryGet(out BattleContext context)) return "context missing";
            var worldId = BattleInputSessionIdentity.ResolveWorldId(context.Plan);
            var frames = context.PredictionStats != null && context.PredictionStats.TryGetFrames(worldId, out var confirmed, out var predicted)
                ? $"confirmed={confirmed},predicted={predicted}" : "prediction missing";
            var cooldown = -1L;
            if (context.TryGetRuntimeWorld(out var world) && world.Services.TryResolve<MobaActorRegistry>(out var registry) &&
                registry.TryGet(context.LocalActorId, out var actor) && actor.hasSkillLoadout)
                cooldown = actor.skillLoadout.ActiveSkills.FirstOrDefault(skill => skill != null && skill.ResolveSlot(0) == 1)?.CooldownEndTimeMs ?? -1L;
            return $"submitted={_submittedFrame},last={context.LastFrame},received={context.SettledFrames?.Receiver?.MaxReceivedFrame}," +
                $"{frames},cooldownEndMs={cooldown},hud={ReadHudCooldown()}";
        }

        private static void ConfigureAuthoritativePlayer()
        {
            var snapshot = RequireRoomSnapshot();
            var player = snapshot.Players.SingleOrDefault();
            if (player == null || player.PlayerId == 0)
            {
                throw new InvalidOperationException("Single-player room did not expose an authoritative player id.");
            }

            _authoritativePlayerId = player.PlayerId;
            _playerId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
            _runtimePlayers.LocalPlayerId = _playerId;
            _runtimePlayers.Team1Players = new List<BattlePlayersConfigSO.PlayerConfig>
            {
                new BattlePlayersConfigSO.PlayerConfig
                {
                    PlayerId = _playerId,
                    TeamId = Team.Team1,
                    MainType = EntityMainType.Unit,
                    UnitSubType = UnitSubType.Hero,
                    HeroId = InitialHeroId,
                    AttributeTemplateId = 1001,
                    Level = 1,
                    BasicAttackSkillId = 10010001,
                    SkillIds = new[] { 10010101, 10010201, 10010301 },
                    SpawnIndex = 0,
                    SpawnPosition = Vector3.zero
                }
            };
            _runtimePlayers.Team2Players = new List<BattlePlayersConfigSO.PlayerConfig>();
            Stage("authoritativePlayerConfigured." + _playerId);
        }

        private static bool TryValidateReplacement(BattleContext context, out string detail)
        {
            detail = string.Empty;
            if (context.LastFrame < _submittedFrame)
            {
                detail = $"framePending(last={context.LastFrame},submitted={_submittedFrame})";
                return false;
            }

            _newActorId = GmHudMode ? context.LocalActorId : 0;
            if ((!GmHudMode && !TryResolvePlayerActor(context, out _newActorId)) || _newActorId <= 0 || _newActorId == _oldActorId)
            {
                detail = $"actorMapPending(old={_oldActorId},new={_newActorId})";
                return false;
            }

            if (context.LocalActorId != _newActorId)
            {
                detail = $"localActorPending(local={context.LocalActorId},new={_newActorId})";
                return false;
            }

            if (context.RuntimePlayerLoadoutRevision <= _baselineRevision)
            {
                detail = $"loadoutRevisionPending(baseline={_baselineRevision},current={context.RuntimePlayerLoadoutRevision})";
                return false;
            }

            var loadout = context.BuildEffectivePlayerLoadouts()
                .SingleOrDefault(candidate => string.Equals(candidate.PlayerId.Value, _playerId, StringComparison.Ordinal));
            if (loadout.HeroId != TargetHeroId ||
                loadout.AttributeTemplateId <= 0 ||
                loadout.BasicAttackSkillId <= 0 ||
                loadout.SkillIds == null ||
                loadout.SkillIds.Length == 0)
            {
                detail = $"loadoutPending(hero={loadout.HeroId},attr={loadout.AttributeTemplateId},basic={loadout.BasicAttackSkillId},skills={loadout.SkillIds?.Length ?? 0})";
                return false;
            }

            if (GmHudMode && (ReadHudInput() == null ||
                !ReadHudInput().SkillSpecs.Values.Any(spec => spec.SkillId == loadout.SkillIds[0])))
            {
                detail = "replacementHudSkillTemplatesPending";
                return false;
            }

            if (!TryGetEntityManager(context, out var entities) ||
                !entities.TryGetActorEntity(_newActorId, out var replacement) ||
                replacement == null ||
                !replacement.hasSkillLoadout ||
                !replacement.hasAttributeGroup)
            {
                detail = "replacementEntityIncomplete";
                return false;
            }

            var oldLifecycle = "despawned";
            if (entities.TryGetActorEntity(_oldActorId, out var previous) && previous != null)
            {
                var expectedReason = context.Plan.UsesStateSyncAuthority
                    ? ActorDespawnReason.Unknown : ActorDespawnReason.HeroReplaced;
                if (!previous.hasActorDespawnRequest || previous.actorDespawnRequest.Reason != expectedReason)
                {
                    detail = "previousActorLifecyclePending";
                    return false;
                }

                oldLifecycle = expectedReason.ToString();
            }

            detail = $"loadout(hero={loadout.HeroId},attr={loadout.AttributeTemplateId},basic={loadout.BasicAttackSkillId},skills={string.Join(",", loadout.SkillIds)}),oldLifecycle={oldLifecycle}";
            return true;
        }

        private static bool TryResolvePlayerActor(BattleContext context, out int actorId)
        {
            actorId = 0;
            if (context == null ||
                !context.TryGetRuntimeWorld(out var world) ||
                world.Services == null ||
                !world.Services.TryResolve<MobaPlayerActorMapService>(out var map) ||
                map == null)
            {
                return false;
            }

            return map.TryGetActorId(new PlayerId(_playerId), out actorId) && actorId > 0;
        }

        private static bool TryGetEntityManager(BattleContext context, out MobaEntityManager entities)
        {
            entities = null;
            return context != null &&
                   context.TryGetRuntimeWorld(out var world) &&
                   world.Services != null &&
                   world.Services.TryResolve(out entities) &&
                   entities != null;
        }

        private static ClientRoomSnapshot RequireRoomSnapshot()
        {
            return _roomStore?.Current ??
                   throw new InvalidOperationException("Authoritative room snapshot is unavailable.");
        }

        private static void StartOperation(Task operation, HeadlessStage stage, string diagnosticStage)
        {
            _operation = operation ?? throw new ArgumentNullException(nameof(operation));
            _stage = stage;
            Stage(diagnosticStage);
        }

        private static bool CompleteOperation(string operationName)
        {
            if (_operation == null)
            {
                throw new InvalidOperationException(operationName + " operation was not started.");
            }

            if (!_operation.IsCompleted)
            {
                Stage("waitingFor." + operationName);
                return false;
            }

            if (_operation.IsCanceled)
            {
                throw new OperationCanceledException(operationName + " was canceled.");
            }

            if (_operation.IsFaulted)
            {
                throw _operation.Exception?.GetBaseException() ??
                      new InvalidOperationException(operationName + " failed.");
            }

            _operation = null;
            return true;
        }

        private static string BuildSuccess(BattleContext context, string validation)
        {
            var snapshot = RequireRoomSnapshot();
            return "PASS: one-client authoritative frame-sync hero replacement completed. " +
                   $"roomId={snapshot.RoomId},numericRoomId={snapshot.NumericRoomId},worldId={snapshot.WorldId}," +
                   $"playerId={_authoritativePlayerId},submittedFrame={_submittedFrame},observedFrame={context.LastFrame}," +
                   $"oldActorId={_oldActorId},newActorId={_newActorId}," +
                   $"loadoutRevision={context.RuntimePlayerLoadoutRevision},{validation}";
        }

        private static string BuildDiagnostic()
        {
            var remaining = _deadlineUtc == default
                ? "n/a"
                : Math.Max(0d, (_deadlineUtc - DateTime.UtcNow).TotalSeconds).ToString("F1", CultureInfo.InvariantCulture);
            return $"stage={_lastStage ?? "notStarted"},updates={_updates},remainingSeconds={remaining},roomState={_controller?.CurrentState.ToString() ?? "n/a"}," +
                   $"roomError={_controller?.LastError ?? "n/a"},roomId={_roomStore?.Current?.RoomId ?? "n/a"}," +
                   $"playerId={_playerId ?? "n/a"},battlePhase={_flow?.CurrentBattlePhase.ToString() ?? "n/a"}," +
                   $"oldActorId={_oldActorId},newActorId={_newActorId},submittedFrame={_submittedFrame}," +
                   BuildInputDiagnostic();
        }

        private static string BuildInputDiagnostic()
        {
            var jitter = BattleFlowDebugProvider.JitterBufferStats;
            var jitterText = jitter == null
                ? "jitter=n/a"
                : $"jitter(target={jitter.TargetFrame},max={jitter.MaxReceivedFrame},consumed={jitter.LastConsumedFrame}," +
                  $"buffered={jitter.BufferedCount},added={jitter.AddedCount},late={jitter.LateCount},filled={jitter.FilledDefaultCount})";

            var context = BattleFlowDebugProvider.Current;
            if (context == null ||
                !context.TryGetRuntimeWorld(out var world) ||
                world.Services == null ||
                !world.Services.TryResolve<IMobaBattleDiagnosticsService>(out var diagnostics) ||
                diagnostics == null)
            {
                return jitterText + ",inputWarning=n/a";
            }

            var warning = diagnostics.GetWarningsSnapshot()
                .LastOrDefault(item => item.Key.StartsWith("input.", StringComparison.Ordinal));
            return string.IsNullOrEmpty(warning.Key)
                ? jitterText + ",inputWarning=none"
                : $"{jitterText},inputWarning={warning.Key}:{warning.Message}";
        }

        private static void Stage(string stage)
        {
            if (string.Equals(_lastStage, stage, StringComparison.Ordinal) && _updates % 120 != 0)
            {
                return;
            }

            _lastStage = stage;
            Debug.Log("[MultiplayerHeadlessHeroReplacementCommand] " + BuildDiagnostic());
        }

        private static void Finish(bool success, string message)
        {
            var resultPath = SessionState.GetString(
                ResultPathKey,
                Path.GetFullPath("../MultiplayerHeadlessHeroReplacement.xml"));
            SessionState.EraseBool(RunningKey);
            SessionState.EraseString(ResultPathKey);
            if (_observedTransport != null) _observedTransport.RawServerPushReceived -= ObserveSettledFrame;
            _observedTransport = null;
            _lifetime?.Cancel();
            WriteResult(resultPath, success, message);
            Debug.Log("[MultiplayerHeadlessHeroReplacementCommand] " + message);
            EditorApplication.update -= ContinueInPlayMode;
            if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
            EditorApplication.Exit(success ? 0 : 1);
        }

        private static void CreateRuntimeConfiguration()
        {
            var gateway = LoadAsset<BattleGatewayConfigSO>(GatewayConfigPath);
            gateway.Host = GetArgValue("-gatewayHost") ?? "127.0.0.1";
            gateway.Port = GetIntArgValue("-gatewayPort", 41101);
            gateway.Region = GetArgValue("-gatewayRegion") ?? "local";
            gateway.ServerId = GetArgValue("-gatewayServerId") ?? "moba-smoke";
            gateway.UseGatewayTransport = true;

            _runtimePlayers = ScriptableObject.CreateInstance<BattlePlayersConfigSO>();
            _runtimePlayers.hideFlags = HideFlags.DontSave;
            _runtimePlayers.Team1Players = new List<BattlePlayersConfigSO.PlayerConfig>();
            _runtimePlayers.Team2Players = new List<BattlePlayersConfigSO.PlayerConfig>();

            _runtimePreset = Object.Instantiate(LoadAsset<BattleStartPresetSO>(RemotePresetPath));
            _runtimePreset.hideFlags = HideFlags.DontSave;
            _runtimePreset.GatewaySO = gateway;
            _runtimePreset.PlayersSO = _runtimePlayers;
            if (GmHudMode && !GmFrameMode)
            {
                _runtimePreset.SyncMode = BattleSyncMode.SnapshotAuthority;
                _runtimePreset.EnableClientPrediction = false;
            }

            _runtimeConfig = Object.Instantiate(LoadAsset<BattleStartConfig>(StartConfigPath));
            _runtimeConfig.hideFlags = HideFlags.DontSave;
            _runtimeConfig.Preset = _runtimePreset;
            _runtimeConfig.GatewaySO = gateway;
            _runtimeConfig.PlayersSO = _runtimePlayers;
            _runtimeConfig.EnableGmTools = GmHudMode;
        }

        private static void ResetState()
        {
            _updates = 0;
            _lastStage = null;
            _stage = HeadlessStage.WaitingForEntry;
            _operation = null;
            _lifetime?.Dispose();
            _lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            _runtimeConfig = null;
            _runtimePreset = null;
            _runtimePlayers = null;
            _controller = null;
            _roomSession = null;
            _roomStore = null;
            _flow = null;
            _authoritativePlayerId = 0;
            _playerId = null;
            _oldActorId = 0;
            _newActorId = 0;
            _submittedFrame = 0;
            _baselineRevision = 0;
            _deadlineUtc = default;
            _replacementDeadlineUtc = default;
            _replacementCount = 0;
            _cooldownBefore = _cooldownDeadline = _movementStartX = 0;
            _firstCooldownObservedUtc = default;
            _lifecycleFrame = 0;
            lock (EvidenceGate) SettledEvidence.Clear();
        }

        private static T LoadAsset<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
            {
                throw new FileNotFoundException("Required Unity asset was not found.", path);
            }

            return asset;
        }

        private static string GetArgValue(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i + 1 < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        private static int GetIntArgValue(string name, int fallback)
        {
            return int.TryParse(GetArgValue(name), out var value) ? value : fallback;
        }

        private static void WriteResult(string path, bool success, string message)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(message ?? string.Empty));
            File.WriteAllText(
                path,
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                $"<multiplayerHeadlessHeroReplacement success=\"{success.ToString().ToLowerInvariant()}\">\n" +
                $"  <message encoding=\"base64\">{encoded}</message>\n" +
                "</multiplayerHeadlessHeroReplacement>\n");
        }

        private enum HeadlessStage
        {
            WaitingForStarter,
            StartingFromStarter,
            WaitingForEntry,
            WaitingForGateway,
            CreatingRoom,
            ConfiguringHero,
            SettingReady,
            BeginningLoading,
            ReportingAssets,
            WaitingForBattleStart,
            WaitingForInMatch,
            WaitingForReplacement,
            WaitingForCooldown,
            WaitingForCooldownReset,
            WaitingForRecast,
            WaitingForLifecycleRejection,
            WaitingForMovement,
            WaitingForReplacementCast,
            WaitingForFullState
        }
    }
}
