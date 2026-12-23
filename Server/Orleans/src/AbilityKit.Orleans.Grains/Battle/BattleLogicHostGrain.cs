using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Orleans.Grains.Gameplays.Moba.Battle;
using AbilityKit.Protocol.Room;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using AbilityKit.Ability.Host.Extensions.Server.BattleHost;
using AbilityKit.Orleans.Contracts.Battle;
using AbilityKit.Orleans.Contracts.FrameSync;
using AbilityKit.Orleans.Contracts.Rooms;
using AbilityKit.Orleans.Grains.Battle.Gameplay;
using AbilityKit.Orleans.Grains.Gameplay;
using AbilityKit.Protocol.Shooter;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AbilityKit.Orleans.Grains.Battle;

/// <summary>
/// Battle Logic Host Grain 实现。
/// 负责通用战斗生命周期、输入缓冲、Tick 与状态同步，具体玩法运行时由 BattleRuntimeAdapter 提供。
/// </summary>
public sealed partial class BattleLogicHostGrain : Grain, IBattleLogicHostGrain
{
    private readonly ILogger<BattleLogicHostGrain> _logger;
    private readonly ServerGameplayModuleCatalog _gameplayModules;
    private readonly BattleRuntimeRegistry _runtimeRegistry;
    private readonly BattleHostState _battleHostState = new();
    private readonly IBattleInputBuffer<BattleInputItem> _inputBuffer = new BattleInputBuffer<BattleInputItem>();
    private readonly BattleInputSecurityOptions _inputSecurityOptions;
    private readonly BattleInputAdmissionGuard _inputAdmissionGuard;
    private readonly BattleInputBatchAdmission _inputBatchAdmission;
    private readonly IBattleTickDriver<BattleInputItem> _tickDriver;
    private readonly BattleObserverRegistry<IStateSyncObserverGrain> _observerRegistry = new();
    private readonly Dictionary<IStateSyncObserverGrain, BattleStateSyncObserverContext> _observerContexts = new();
    private BattleSnapshotSyncPolicy _snapshotSyncPolicy = new();
    private readonly BattleSnapshotPublisher<IStateSyncObserverGrain, StateSyncPush> _snapshotPublisher;
    private readonly Dictionary<IStateSyncObserverGrain, SnapshotDeliveryInFlight> _snapshotDeliveries = new();
    private FixedBaselineSnapshotStream _fixedBaselineStream = new(tickRate: 30);
    private readonly Dictionary<uint, ulong> _consumedCommandSequences = new();
    private readonly BattleServerPerformanceDiagnostics _performanceDiagnostics = new();
    /*
     * 一次性缓存方法组。安装阶段采集器属于生命周期操作，每步重建会给热路径带来可避免的委托分配抖动。
     */
    private readonly Action<string, double> _shooterStageTimingSink;
    private BattleCommandAcknowledgement[] _cachedCommandAcknowledgements = Array.Empty<BattleCommandAcknowledgement>();
    private long _consumedCommandSequenceVersion;
    private long _cachedCommandAcknowledgementVersion = -1;

    private IDisposable? _timer;
    private ReliableBattleEventRetention? _reliableEvents;
    private IBattleRuntimeSession? _runtimeSession;
    private int _tickRate = 30;
    private ulong _worldId;
    private string _battleId = string.Empty;
    private bool _initialized;
    private TimeSpan _tickInterval;
    private long _tickIntervalTimestampTicks;
    private long _tickDeadlineTimestamp;
    private WorldStartAnchor? _worldStartAnchor;
    private FrameSyncInitialCheckpoint? _initialCheckpoint;
    private int _inputDelayFrames;
    private ServerBattleSyncProfile? _syncProfile;
    private string _syncTemplateId = string.Empty;
    private string _networkEnvironmentId = string.Empty;
    private string? _initSpecHash;
    private bool _externalTickMode;
    private Guid _runtimeGeneration;
    private bool _settledClockBound;
    private bool _settledClockFaulted;
    private string _lastSkillRecoveryUnavailableReason = string.Empty;

    public BattleLogicHostGrain(
        ILogger<BattleLogicHostGrain> logger,
        ServerBattleWorldManager worldManager,
        IOptions<BattleInputSecurityOptions> inputSecurityOptions,
        ServerGameplayModuleCatalog gameplayModules)
    {
        _logger = logger;
        _inputSecurityOptions = inputSecurityOptions.Value.Snapshot();
        _inputAdmissionGuard = new BattleInputAdmissionGuard(_inputSecurityOptions);
        _inputBatchAdmission = new BattleInputBatchAdmission(_inputAdmissionGuard, _inputSecurityOptions);
        _gameplayModules = gameplayModules ?? throw new ArgumentNullException(nameof(gameplayModules));
        _runtimeRegistry = new BattleRuntimeRegistry(
            _gameplayModules.CreateBattleRuntimeAdapters(worldManager),
            _gameplayModules.GameplayCatalog);
        _shooterStageTimingSink = _performanceDiagnostics.RecordShooterStageMilliseconds;
        _tickDriver = new BattleTickDriver<BattleInputItem>(SubmitRuntimeInputs, TickBattleWorld);
        _snapshotPublisher = new BattleSnapshotPublisher<IStateSyncObserverGrain, StateSyncPush>(
            BuildStateSyncPush,
            SendStateSyncPush,
            HandleSnapshotPublishError);
    }

    public override Task OnActivateAsync(CancellationToken cancellationToken)
    {
        var key = this.GetPrimaryKeyString();
        _logger.LogInformation("[BattleLogicHost] Activated with key: {Key}", key);
        return Task.CompletedTask;
    }

    public override Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        _logger.LogInformation("[BattleLogicHost] Deactivated: {Reason}", reason);
        StopBattleRuntime();
        return Task.CompletedTask;
    }

    public Task InitializeBattleAsync(BattleInitParams initParams)
    {
        if (initParams is null)
        {
            throw new ArgumentNullException(nameof(initParams));
        }

        // 旧 void 入口委托新结构化方法，忽略结果以保持兼容。
        _ = InitializeBattleWithResultAsync(initParams, initSpecHash: null);
        return Task.CompletedTask;
    }

    public Task<BattleInitResult> InitializeBattleWithResultAsync(BattleInitParams initParams, string? initSpecHash)
    {
        if (initParams is null)
        {
            throw new ArgumentNullException(nameof(initParams));
        }

        // 幂等 create-or-get：已初始化时返回当前状态，并做 hash 冲突检测。
        if (_initialized)
        {
            if (initSpecHash is not null
                && _initSpecHash is not null
                && !string.Equals(initSpecHash, _initSpecHash, StringComparison.Ordinal))
            {
                _logger.LogWarning(
                    "[BattleLogicHost] Init spec hash mismatch on already-initialized battle. BattleId: {BattleId}, Stored: {Stored}, Requested: {Requested}",
                    _battleId,
                    _initSpecHash,
                    initSpecHash);
                return Task.FromResult(BattleInitResult.FromHashMismatch(_initSpecHash));
            }

            _logger.LogDebug("[BattleLogicHost] Already initialized, returning idempotent result. BattleId: {BattleId}", _battleId);
            return Task.FromResult(BattleInitResult.FromAlreadyInitialized(_initSpecHash, _worldStartAnchor)
                with { InitialCheckpoint = _initialCheckpoint });
        }

        var result = InitializeBattleCore(initParams, initSpecHash);
        return Task.FromResult(result);
    }

    private BattleInitResult InitializeBattleCore(BattleInitParams initParams, string? initSpecHash)
    {
        _battleId = this.GetPrimaryKeyString();
        var module = _gameplayModules.ResolveModule(initParams.RoomType);
        _syncProfile = module.SyncProfile;
        var requestedSyncTemplateId = initParams.SyncOptions?.SyncTemplateId;
        if (!_syncProfile.TryResolveTemplate(requestedSyncTemplateId, out var syncTemplate))
        {
            _logger.LogError(
                "[BattleLogicHost] Unsupported sync template. BattleId: {BattleId}, RoomType: {RoomType}, RequestedTemplate: {RequestedTemplate}, DefaultTemplate: {DefaultTemplate}",
                _battleId,
                module.RoomType,
                requestedSyncTemplateId,
                _syncProfile.DefaultTemplateId);
            StopBattleRuntime();
            return BattleInitResult.FromError("UnsupportedSyncTemplate");
        }

        var syncOptions = initParams.SyncOptions;
        _syncTemplateId = syncTemplate.TemplateId;
        _networkEnvironmentId = syncOptions?.NetworkEnvironmentId ?? string.Empty;
        _snapshotSyncPolicy = new BattleSnapshotSyncPolicy(
            syncTemplate.SnapshotIntervalFrames,
            syncTemplate.FullSnapshotIntervalFrames);
        initParams.SyncOptions = new BattleSyncStartOptions(
            _syncTemplateId,
            syncOptions?.SyncModel ?? 0,
            syncOptions?.NetworkEnvironmentId,
            syncOptions?.CarrierName,
            syncOptions?.EnableAuthoritativeWorld ?? false,
            syncOptions?.InterpolationEnabled ?? false,
            syncOptions?.InputDelayFrames ?? 0);
        _worldId = initParams.WorldId;
        _tickRate = initParams.TickRate > 0 ? initParams.TickRate : 30;
        _fixedBaselineStream = new FixedBaselineSnapshotStream(_tickRate,
            syncTemplate.Mode == ServerBattleSyncMode.StateSync ? _snapshotSyncPolicy.FullSnapshotInterval : null);
        _tickInterval = TimeSpan.FromSeconds(1.0 / _tickRate);
        _inputDelayFrames = initParams.InputDelayFrames > 0 ? initParams.InputDelayFrames : 0;
        _worldStartAnchor = new WorldStartAnchor(
            DateTime.UtcNow.Ticks,
            TimeSpan.TicksPerSecond,
            0,
            1.0 / _tickRate);
        initParams.WorldStartAnchor = _worldStartAnchor;
        _battleHostState.Initialize(_worldId, _battleId, _tickRate);
        _reliableEvents = new ReliableBattleEventRetention(_battleId, Guid.NewGuid().ToString("N"));

        _logger.LogInformation(
            "[BattleLogicHost] Initializing battle - BattleId: {BattleId}, RoomType: {RoomType}, WorldId: {WorldId}, TickRate: {TickRate}, Players: {PlayerCount}, SyncMode: {SyncMode}, SyncTemplate: {SyncTemplate}, DurationFrames: {DurationFrames}, VictoryTargetDefeats: {VictoryTargetDefeats}",
            _battleId,
            module.RoomType,
            _worldId,
            _tickRate,
            initParams.Players?.Count ?? 0,
            syncTemplate.Mode,
            _syncTemplateId,
            initParams.DurationFrames,
            initParams.VictoryTargetDefeats);

        var adapter = _runtimeRegistry.Resolve(module.RoomType);
        _runtimeSession = adapter.CreateSession(_battleId);
        var startResult = _runtimeSession.Start(initParams);
        if (!startResult.Succeeded)
        {
            _logger.LogError("[BattleLogicHost] Battle initialization failed. Error: {Error}", startResult.Error);
            StopBattleRuntime();
            return BattleInitResult.FromError(startResult.Error ?? "BattleInitializationFailed");
        }

        ConfigureRuntimeDiagnostics();

        _externalTickMode = syncTemplate.RuntimeMode == ServerBattleRuntimeMode.BattleWorldWithFrameSync;
        _runtimeGeneration = Guid.NewGuid();
        if (_externalTickMode && _runtimeSession is IBattleRuntimeExternalFrameClock frameClock)
        {
            _worldStartAnchor = _worldStartAnchor with { StartServerTicks = DateTime.UtcNow.Ticks };
            initParams.WorldStartAnchor = _worldStartAnchor;
            if (frameClock.HasInitialFrameCheckpoint)
            {
                _initialCheckpoint = new FrameSyncInitialCheckpoint(_runtimeGeneration);
                _battleHostState.AdvanceFrame();
            }
        }

        _initSpecHash = initSpecHash;
        _initialized = true;
        PublishInitialSnapshot();
        if (_externalTickMode)
        {
            _logger.LogInformation("[BattleLogicHost] External tick mode — BattleFrameSyncGrain drives clock. BattleId: {BattleId}", _battleId);
        }
        else
        {
            StartBattleTimer();
        }

        _logger.LogInformation("[BattleLogicHost] Battle initialized successfully");
        return BattleInitResult.FromInitialized(_initSpecHash, _worldStartAnchor)
            with { InitialCheckpoint = _initialCheckpoint };
    }

    public Task<BattleInputSubmitResult> SubmitInputAsync(ulong worldId, int frame, BattleInputItem input)
    {
        if (!_initialized)
        {
            _logger.LogWarning("[BattleLogicHost] SubmitInput called but not initialized");
            return Task.FromResult(CreateInputSubmitResult(false, frame, frame, BattleResultStatusCodes.RejectedNotInitialized, "Battle is not initialized."));
        }

        var currentFrame = _battleHostState.Frame;
        if (worldId != 0 && worldId != _worldId)
        {
            _logger.LogWarning("[BattleLogicHost] Input world mismatch. Expected: {ExpectedWorldId}, Actual: {ActualWorldId}", _worldId, worldId);
            return Task.FromResult(CreateInputSubmitResult(false, frame, frame, BattleResultStatusCodes.RejectedWorldMismatch, "Input world does not match battle world."));
        }

        if (frame == 0 && _initialCheckpoint != null)
        {
            return Task.FromResult(CreateInputSubmitResult(false, frame, frame,
                nameof(BattleInputAcceptStatus.RejectedInvalidFrame), "Frame zero is an input-free initial checkpoint."));
        }

        if (input == null)
        {
            return Task.FromResult(CreateInputSubmitResult(false, frame, frame, BattleResultStatusCodes.RejectedNullInput, "Input is required."));
        }

        if (input.PlayerId == 0)
        {
            return Task.FromResult(CreateInputSubmitResult(false, frame, frame, BattleResultStatusCodes.RejectedInvalidPlayer, "Input player id must be positive."));
        }

        if (input.OpCode <= 0 || input.OpCode > _inputSecurityOptions.MaxOpCode)
        {
            return Task.FromResult(CreateInputSubmitResult(false, frame, frame, BattleResultStatusCodes.RejectedInvalidOpCode, "Input opcode is outside the supported transport range."));
        }

        if ((input.Payload?.Length ?? 0) > _inputSecurityOptions.MaxPayloadBytes)
        {
            return Task.FromResult(CreateInputSubmitResult(false, frame, frame, BattleResultStatusCodes.RejectedInvalidPayload, "Input payload exceeds the maximum size."));
        }

        if (_runtimeSession == null)
        {
            return Task.FromResult(CreateInputSubmitResult(false, frame, frame, BattleResultStatusCodes.RejectedNotInitialized, "Battle runtime is not initialized."));
        }

        if (UsesScopedStateSyncInputs && !_inputBatchAdmission.IsCurrent(input))
            return Task.FromResult(CreateInputSubmitResult(false, frame, frame, "RejectedInputSource", string.Empty));
        var validation = _runtimeSession.ValidateInput(input);
        if (!validation.Accepted)
        {
            return Task.FromResult(CreateInputSubmitResult(false, frame, frame, validation.Status, validation.Message));
        }

        var schedule = BattleInputFrameScheduler.Schedule(
            frame,
            currentFrame,
            _inputDelayFrames,
            BattleInputFrameSchedulerOptions.Default);
        if (!schedule.Accepted)
        {
            _logger.LogWarning(
                "[BattleLogicHost] Input rejected by frame scheduler. Frame: {Frame}, CurrentFrame: {CurrentFrame}, Status: {Status}, PlayerId: {PlayerId}",
                frame,
                currentFrame,
                schedule.Status,
                input.PlayerId);
            return Task.FromResult(CreateInputSubmitResult(false, frame, schedule.AcceptedFrame, schedule.Status.ToString(), BuildInputSubmitMessage(schedule)));
        }

        var admission = _inputAdmissionGuard.Check(input.PlayerId, input.CommandSequence, DateTime.UtcNow.Ticks);
        if (admission.Status == BattleInputGuardStatus.RejectedDuplicate)
        {
            return Task.FromResult(CreateInputSubmitResult(true, frame, schedule.AcceptedFrame, "Deduplicated", "Command sequence was already accepted."));
        }

        if (!admission.Accepted)
        {
            return Task.FromResult(CreateInputSubmitResult(false, frame, schedule.AcceptedFrame, admission.StatusCode, "Input was rejected by the battle input security policy."));
        }

        if (!_inputBuffer.Enqueue(schedule.AcceptedFrame, input))
        {
            _logger.LogWarning("[BattleLogicHost] Input rejected by host input buffer. Frame: {Frame}, PlayerId: {PlayerId}", schedule.AcceptedFrame, input.PlayerId);
            return Task.FromResult(CreateInputSubmitResult(false, frame, schedule.AcceptedFrame, BattleResultStatusCodes.RejectedByInputBuffer, "Input buffer rejected the scheduled frame."));
        }

        _inputAdmissionGuard.RecordAccepted(input.PlayerId, input.CommandSequence);
        _logger.LogDebug(
            "[BattleLogicHost] Input received - RequestedFrame: {RequestedFrame}, AcceptedFrame: {AcceptedFrame}, CurrentFrame: {CurrentFrame}, PlayerId: {PlayerId}, OpCode: {OpCode}, Status: {Status}",
            frame,
            schedule.AcceptedFrame,
            currentFrame,
            input.PlayerId,
            input.OpCode,
            schedule.Status);

        return Task.FromResult(CreateInputSubmitResult(true, frame, schedule.AcceptedFrame, schedule.Status.ToString(), BuildInputSubmitMessage(schedule)));
    }

    private BattleInputSubmitResult CreateInputSubmitResult(bool accepted, int requestedFrame, int acceptedFrame, string status, string message)
    {
        return new BattleInputSubmitResult(
            accepted,
            requestedFrame,
            acceptedFrame,
            _battleHostState.Frame,
            status,
            message);
    }

    private static string BuildInputSubmitMessage(BattleInputFrameScheduleResult schedule)
    {
        return schedule.Status switch
        {
            BattleInputAcceptStatus.Accepted => string.Empty,
            BattleInputAcceptStatus.RemappedLate => $"Input frame {schedule.RequestedFrame} is late and was remapped to frame {schedule.AcceptedFrame}.",
            BattleInputAcceptStatus.RemappedTooEarly => $"Input frame {schedule.RequestedFrame} is earlier than the configured input delay and was remapped to frame {schedule.AcceptedFrame}.",
            BattleInputAcceptStatus.RejectedInvalidFrame => "Input frame is invalid.",
            BattleInputAcceptStatus.RejectedTooFarFuture => $"Input frame {schedule.RequestedFrame} is too far ahead of current frame {schedule.CurrentFrame}.",
            _ => schedule.Status.ToString()
        };
    }

    public Task<BattlePlayerJoinResult> JoinPlayerAsync(BattlePlayerJoinRequest request)
    {
        if (!_initialized || _runtimeSession == null)
        {
            return Task.FromResult(new BattlePlayerJoinResult(
                false,
                request?.Player?.PlayerId ?? 0u,
                _battleHostState.Frame,
                BattleResultStatusCodes.RejectedNotInitialized,
                "Battle is not initialized."));
        }

        if (request is null)
        {
            return Task.FromResult(new BattlePlayerJoinResult(false, 0u, _battleHostState.Frame, BattleResultStatusCodes.RejectedNullRequest, "Join request is required."));
        }

        if (request.Player is null)
        {
            return Task.FromResult(new BattlePlayerJoinResult(false, 0u, _battleHostState.Frame, BattleResultStatusCodes.RejectedNullPlayer, "Player init info is required."));
        }

        if (request.WorldId != 0 && request.WorldId != _worldId)
        {
            _logger.LogWarning("[BattleLogicHost] JoinPlayer world mismatch. Expected: {ExpectedWorldId}, Actual: {ActualWorldId}", _worldId, request.WorldId);
            return Task.FromResult(new BattlePlayerJoinResult(
                false,
                request.Player.PlayerId,
                _battleHostState.Frame,
                BattleResultStatusCodes.RejectedWorldMismatch,
                "Join world does not match battle world."));
        }

        var result = _runtimeSession.JoinPlayer(request, _battleHostState.Frame);
        if (ShouldBroadcastFullSnapshotAfterPlayerJoin(result))
        {
            PushSnapshot(isFullSnapshot: true);
        }

        if (result.Accepted)
        {
            _logger.LogInformation(
                "[BattleLogicHost] Player joined running battle. BattleId: {BattleId}, WorldId: {WorldId}, PlayerId: {PlayerId}, IsBot: {IsBot}",
                _battleId,
                _worldId,
                result.PlayerId,
                request.IsBot);
        }
        else
        {
            _logger.LogWarning(
                "[BattleLogicHost] Player join rejected. BattleId: {BattleId}, PlayerId: {PlayerId}, Status: {Status}, Message: {Message}",
                _battleId,
                request.Player.PlayerId,
                result.Status,
                result.Message);
        }

        return Task.FromResult(result);
    }

    public Task<BattleBotAiMountResult> MountBotAiAsync(BattleBotAiMountRequest request)
    {
        if (!_initialized || _runtimeSession == null)
        {
            return Task.FromResult(new BattleBotAiMountResult(
                false,
                request?.PlayerId ?? 0u,
                _battleHostState.Frame,
                BattleResultStatusCodes.RejectedNotInitialized,
                "Battle is not initialized."));
        }

        if (request is null)
        {
            return Task.FromResult(new BattleBotAiMountResult(false, 0u, _battleHostState.Frame, BattleResultStatusCodes.RejectedNullRequest, "Bot AI mount request is required."));
        }

        if (request.WorldId != 0 && request.WorldId != _worldId)
        {
            _logger.LogWarning("[BattleLogicHost] MountBotAi world mismatch. Expected: {ExpectedWorldId}, Actual: {ActualWorldId}", _worldId, request.WorldId);
            return Task.FromResult(new BattleBotAiMountResult(
                false,
                request.PlayerId,
                _battleHostState.Frame,
                BattleResultStatusCodes.RejectedWorldMismatch,
                "Bot AI mount world does not match battle world."));
        }

        var result = _runtimeSession.MountBotAi(request, _battleHostState.Frame);
        if (result.Accepted)
        {
            _logger.LogInformation(
                "[BattleLogicHost] Bot AI mounted. BattleId: {BattleId}, WorldId: {WorldId}, PlayerId: {PlayerId}, ProfileId: {ProfileId}",
                _battleId,
                _worldId,
                result.PlayerId,
                request.ProfileId ?? string.Empty);
        }
        else
        {
            _logger.LogWarning(
                "[BattleLogicHost] Bot AI mount rejected. BattleId: {BattleId}, PlayerId: {PlayerId}, Status: {Status}, Message: {Message}",
                _battleId,
                request.PlayerId,
                result.Status,
                result.Message);
        }

        return Task.FromResult(result);
    }

    public Task<int> GetCurrentFrameAsync()
    {
        return Task.FromResult(_battleHostState.Frame);
    }

    public Task<BattleSnapshot?> GetSnapshotAsync()
    {
        return Task.FromResult(_runtimeSession?.GetSnapshot(_battleHostState.Frame));
    }

    public Task<BattleWorldDiagnostics?> GetWorldDiagnosticsAsync()
    {
        return Task.FromResult(_runtimeSession?.GetWorldDiagnostics(_worldId, _battleHostState.Frame));
    }

    public Task<BattleDiagnosticEventsResult> QueryDiagnosticEventsAsync(BattleDiagnosticEventsQuery query)
    {
        if (_runtimeSession == null || !_initialized)
        {
            return Task.FromResult(new BattleDiagnosticEventsResult(
                "Unavailable",
                "Disconnected",
                0,
                false,
                BattleDiagnosticContractConstants.SchemaVersion,
                0,
                string.Empty,
                string.Empty,
                0,
                "Battle runtime is not initialized.",
                Array.Empty<BattleDiagnosticEventRecord>(),
                Math.Max(0, query.Offset),
                query.Limit <= 0 ? 100 : Math.Min(query.Limit, 500)));
        }

        return Task.FromResult(_runtimeSession.QueryDiagnosticEvents(query));
    }

    public Task<WorldStartAnchor?> GetWorldStartAnchorAsync()
    {
        return Task.FromResult(_worldStartAnchor);
    }

    public Task SubscribeAsync(
        IStateSyncObserverGrain observer,
        StateSyncObserverInfo observerInfo,
        ReliableBattleEventSubscribeCursor eventCursor)
    {
        if (observer == null)
        {
            throw new ArgumentNullException(nameof(observer));
        }

        eventCursor ??= new ReliableBattleEventSubscribeCursor();
        var observerContext = CreateObserverContext(observerInfo);
        if (observerContext.UsesFixedBaseline &&
            (_runtimeSession is not IFixedBaselineBattleSnapshotSource || !_initialized ||
             _syncProfile?.ResolveTemplate(_syncTemplateId)?.SupportsStateSyncPush != true))
        {
            throw new InvalidOperationException("Fixed baseline snapshots are not supported by this battle.");
        }
        if (UsesScopedStateSyncInputs && observerContext.PreparedRecipient is { } target && target.InputGeneration != Guid.Empty &&
            _inputBatchAdmission.Bind(target, (IStateSyncInputGenerationRuntime)_runtimeSession!) &&
            _consumedCommandSequences.Remove(target.PlayerId))
            _consumedCommandSequenceVersion++;
        var added = _observerRegistry.Subscribe(observer);
        if (_observerContexts.TryGetValue(observer, out var previousContext) &&
            (previousContext.UsesFixedBaseline != observerContext.UsesFixedBaseline ||
                previousContext.PreparedRecipient != observerContext.PreparedRecipient))
        {
            _snapshotDeliveries.Remove(observer);
            if (previousContext.PreparedRecipient is { } former) _inputBatchAdmission.Unbind(former);
        }
        _observerContexts[observer] = observerContext;
        if (added)
        {
            _logger.LogInformation(
                "[BattleLogicHost] Observer subscribed. Total observers: {Count}, ObserverKey: {ObserverKey}, AccountId: {AccountId}",
                _observerRegistry.Count,
                observerContext.ObserverKey,
                observerContext.AccountId);
        }

        if (!_initialized)
        {
            return Task.CompletedTask;
        }

        if (_reliableEvents != null)
        {
            _reliableEvents.RegisterObserver(
                observerContext.ObserverKey,
                eventCursor.Epoch,
                eventCursor.LastAcknowledgedSequence);
            var replay = _reliableEvents.CreateReplay(eventCursor.Epoch, eventCursor.LastAcknowledgedSequence);
            _ = ObserveReliableEventDeliveryAsync(observer, replay);
        }

        PushSnapshotTo(observer, isFullSnapshot: true);
        return Task.CompletedTask;
    }

    public Task<ReliableBattleEventAckResult> AcknowledgeReliableEventsAsync(string observerKey, string epoch, long sequence)
    {
        if (_reliableEvents == null)
        {
            return Task.FromResult(new ReliableBattleEventAckResult
            {
                Accepted = false,
                Epoch = epoch ?? string.Empty,
                RequiresResync = true
            });
        }

        var epochMatches = string.Equals(epoch, _reliableEvents.Epoch, StringComparison.Ordinal);
        var accepted = _reliableEvents.Acknowledge(observerKey, epoch, sequence);
        var observerRegistered = !string.IsNullOrWhiteSpace(observerKey)
            && _observerContexts.Values.Any(context => string.Equals(context.ObserverKey, observerKey, StringComparison.Ordinal));
        return Task.FromResult(new ReliableBattleEventAckResult
        {
            Accepted = epochMatches && observerRegistered,
            Epoch = _reliableEvents.Epoch,
            AcceptedSequence = accepted,
            Watermark = _reliableEvents.Watermark,
            RequiresResync = !epochMatches || !observerRegistered
        });
    }

    public Task RequestFullSnapshotAsync(IStateSyncObserverGrain observer, StateSyncObserverInfo observerInfo)
    {
        if (observer == null)
        {
            throw new ArgumentNullException(nameof(observer));
        }

        if (!_initialized)
        {
            return Task.CompletedTask;
        }

        if (!_observerContexts.ContainsKey(observer))
            _observerContexts[observer] = CreateObserverContext(observerInfo);
        PushSnapshotTo(observer, isFullSnapshot: true);
        return Task.CompletedTask;
    }

    public Task UnsubscribeAsync(IStateSyncObserverGrain observer)
    {
        if (observer == null)
        {
            return Task.CompletedTask;
        }

        if (_observerContexts.Remove(observer, out var observerContext))
        {
            _reliableEvents?.UnregisterObserver(observerContext.ObserverKey);
            if (observerContext.PreparedRecipient is { } source) _inputBatchAdmission.Unbind(source);
        }

        if (_observerRegistry.Unsubscribe(observer))
        {
            _logger.LogInformation("[BattleLogicHost] Observer unsubscribed. Total observers: {Count}", _observerRegistry.Count);
        }

        return Task.CompletedTask;
    }

    public Task DestroyAsync()
    {
        _logger.LogInformation("[BattleLogicHost] Destroying battle - WorldId: {WorldId}", _worldId);
        _observerRegistry.Clear();
        _observerContexts.Clear();
        StopBattleRuntime();
        DeactivateOnIdle();
        return Task.CompletedTask;
    }

    public Task<BattleFrameSettlement?> TickSettledFrameAsync(ulong worldId, Guid runtimeGeneration, int frame,
        IReadOnlyList<FrameInputItem> frameInputs)
    {
        if (!_initialized || !_externalTickMode || _initialCheckpoint == null || !CanEnterSettledClock() ||
            worldId != _worldId || runtimeGeneration != _runtimeGeneration || frame != _battleHostState.Frame ||
            _runtimeSession is not IMobaSettledFrameRuntime settledRuntime)
            return Task.FromResult<BattleFrameSettlement?>(null);

        _settledClockBound = true;
        _settledClockFaulted = true;
        var tickStartedAt = Stopwatch.GetTimestamp();
        _performanceDiagnostics.BeginTick(frame, tickStartedAt);
        try
        {
            var inputs = ConvertFrameInputs(frameInputs);
            if (!settledRuntime.TryTickSettledFrame(frame, _tickRate, inputs, out var outcomes, out var decisions) ||
                outcomes.Count != inputs.Length)
                return Task.FromResult<BattleFrameSettlement?>(null);

            _performanceDiagnostics.RecordStage(BattleServerStage.WorldTick, tickStartedAt, Stopwatch.GetTimestamp());

            var commands = ImmutableArray.CreateBuilder<SettledFrameCommand>(outcomes.Count);
            foreach (var outcome in outcomes)
            {
                var disposition = outcome.Disposition switch
                {
                    MobaFrameInputDisposition.Executed => SettledCommandDisposition.Executed,
                    MobaFrameInputDisposition.Rejected => SettledCommandDisposition.Rejected,
                    MobaFrameInputDisposition.Duplicate => SettledCommandDisposition.Duplicate,
                    _ => throw new InvalidOperationException("Cannot publish an unproven command outcome.")
                };
                var payload = disposition == SettledCommandDisposition.Executed
                    ? ImmutableArray.CreateRange(outcome.CopyExecutedInput().Payload ?? Array.Empty<byte>())
                    : ImmutableArray<byte>.Empty;
                var input = inputs[outcome.Ordinal];
                commands.Add(new SettledFrameCommand(outcome.Ordinal, disposition, input.PlayerId, input.OpCode, payload));
            }

            var entries = ImmutableArray.CreateBuilder<SettledFrameDecision>(decisions.Count);
            foreach (var decision in decisions)
            {
                var entry = decision.Entry;
                entries.Add(new SettledFrameDecision(decision.Ordinal, entry.ActorId, entry.EntityVersion,
                    entry.PredictionKey, entry.SkillId, entry.Accepted, entry.AuthoritativeFrame,
                    entry.Reason, entry.InterruptEpoch, entry.AuthoritySequence));
            }

            var result = new BattleFrameSettlement(runtimeGeneration, frame, commands.MoveToImmutable(), entries.MoveToImmutable());
            _battleHostState.AdvanceFrame();
            PublishExternalTickOutputs(frame, worldTicked: true);
            _settledClockFaulted = false;
            return Task.FromResult<BattleFrameSettlement?>(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[BattleLogicHost] Settled frame failed. Frame: {Frame}", frame);
            return Task.FromResult<BattleFrameSettlement?>(null);
        }
        finally
        {
            CompletePerformanceTick(Stopwatch.GetTimestamp());
        }
    }

    private bool CanEnterSettledClock() => !_settledClockFaulted && (_settledClockBound || _battleHostState.Frame == 1);

    private static BattleInputItem[] ConvertFrameInputs(IReadOnlyList<FrameInputItem>? frameInputs)
    {
        var inputs = new BattleInputItem[frameInputs?.Count ?? 0];
        for (var index = 0; index < inputs.Length; index++)
        {
            var input = frameInputs![index];
            inputs[index] = new BattleInputItem { PlayerId = input.PlayerId, OpCode = input.OpCode, Payload = input.Payload };
        }
        return inputs;
    }

    private void PublishExternalTickOutputs(int frame, bool worldTicked)
    {
        if (worldTicked) _ = CaptureAndPublishReliableEventsAsync(frame);
        if (_snapshotSyncPolicy.ShouldPublish(frame, _observerRegistry.Count, worldTicked))
            PushSnapshot(frame, _snapshotSyncPolicy.ShouldCreateFullSnapshot(frame));
        _ = FlushSnapshotDeliveriesAsync();
    }

    public Task<BattleTickFrameResult> TickFrameAsync(ulong worldId, int frame, float deltaTime,
        IReadOnlyList<FrameInputItem> frameInputs)
    {
        if (!_initialized || _runtimeSession is null || _settledClockBound)
        {
            return Task.FromResult(new BattleTickFrameResult(frame, false, 0));
        }

        if (_worldId != worldId)
        {
            _logger.LogWarning("[BattleLogicHost] TickFrameAsync worldId mismatch. Expected: {Expected}, Received: {Received}", _worldId, worldId);
            return Task.FromResult(new BattleTickFrameResult(frame, false, 0));
        }

        var tickStartedAt = Stopwatch.GetTimestamp();
        _performanceDiagnostics.BeginTick(frame, tickStartedAt);
        try
        {
            if (_externalTickMode && _runtimeSession is IBattleRuntimeExternalFrameClock frameClock)
            {
                deltaTime = 1f / _tickRate;
                if (!frameClock.TryPrepareExternalFrame(frame, deltaTime))
                {
                    return Task.FromResult(new BattleTickFrameResult(frame, false, 0) { RuntimeGeneration = _runtimeGeneration });
                }
            }

            // 1. 将帧同步输入转换为 BattleInputItem 并提交给运行时
            var battleInputs = ConvertFrameInputs(frameInputs);

            var inputStartedAt = Stopwatch.GetTimestamp();
            var submittedInputCount = _runtimeSession.SubmitInputs(frame, battleInputs);
            _performanceDiagnostics.RecordStage(
                BattleServerStage.InputSubmit,
                inputStartedAt,
                Stopwatch.GetTimestamp());
            if (battleInputs.Length > 0 && submittedInputCount != battleInputs.Length)
            {
                var diagnostic = (_runtimeSession as IBattleRuntimeInputDiagnostics)?.LastInputSubmitDiagnostic;
                _logger.LogWarning(
                    "[BattleLogicHost] Runtime input batch was not fully accepted. BattleId: {BattleId}, Frame: {Frame}, Received: {Received}, Submitted: {Submitted}, Diagnostic: {Diagnostic}",
                    _battleId,
                    frame,
                    battleInputs.Length,
                    submittedInputCount,
                    string.IsNullOrWhiteSpace(diagnostic) ? "unavailable" : diagnostic);
            }

            // 2. Tick 世界
            var settlementCandidate = _externalTickMode && _battleHostState.Frame == frame &&
                submittedInputCount == battleInputs.Length;
            var worldTickStartedAt = Stopwatch.GetTimestamp();
            var worldTicked = _runtimeSession.Tick(frame, _tickRate, deltaTime);
            _performanceDiagnostics.RecordStage(
                BattleServerStage.WorldTick,
                worldTickStartedAt,
                Stopwatch.GetTimestamp());

            // 3. 推进帧计数器
            _battleHostState.AdvanceFrame();

            PublishExternalTickOutputs(frame, worldTicked);

            // 7. 获取状态 hash。不要在每个 tick 构造完整 WorldDiagnostics；
            // Shooter 的完整实体诊断包含字典、组件列表和格式化字符串，应该只
            // 在显式诊断请求时执行，而不是成为同步时钟的一部分。
            var stateHash = _runtimeSession is IBattleRuntimeStateHashProvider hashProvider
                ? hashProvider.ComputeStateHash()
                : _runtimeSession.GetWorldDiagnostics(_worldId, frame)?.StateHash ?? (uint)_battleHostState.Frame;

            var settlementEligible = settlementCandidate && worldTicked &&
                _runtimeSession is IBattleRuntimeFrameCompletion completion && completion.CanFinalizeFrame(frame);
            return Task.FromResult(new BattleTickFrameResult(frame, worldTicked, stateHash)
            {
                RuntimeGeneration = _runtimeGeneration,
                SettlementEligible = settlementEligible
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[BattleLogicHost] Error in TickFrameAsync. Frame: {Frame}", frame);
            return Task.FromResult(new BattleTickFrameResult(frame, false, 0) { RuntimeGeneration = _runtimeGeneration });
        }
        finally
        {
            CompletePerformanceTick(Stopwatch.GetTimestamp());
        }
    }

    private async Task OnTickAsync()
    {
        if (_externalTickMode)
        {
            // 外部时钟模式 —— BattleFrameSyncGrain 通过 TickFrameAsync 驱动
            return;
        }

        var frame = _battleHostState.Frame;
        var tickStartedAt = Stopwatch.GetTimestamp();
        _performanceDiagnostics.BeginTick(frame, tickStartedAt);
        try
        {
            if (_syncProfile?.ResolveTemplate(_syncTemplateId)?.Mode == ServerBattleSyncMode.StateSync &&
                _runtimeSession is IBattleRuntimeStateSyncClock stateSyncClock &&
                !stateSyncClock.TryBeginStateSyncTick(frame, _tickRate))
            {
                _logger.LogWarning("[BattleLogicHost] StateSync world did not begin Tick {Frame}.", frame);
                return;
            }

            var tickResult = _tickDriver.Tick(_battleHostState, _inputBuffer);
            if (!tickResult.InputSubmitted)
            {
                _logger.LogWarning("[BattleLogicHost] Runtime input rejected. Frame: {Frame}", tickResult.Frame);
            }

            if (tickResult.WorldTicked)
            {
                await CaptureAndPublishReliableEventsAsync(tickResult.Frame);
            }

            if (_snapshotSyncPolicy.ShouldPublish(tickResult.Frame, _observerRegistry.Count, tickResult.WorldTicked))
            {
                PushSnapshot(tickResult.Frame, _snapshotSyncPolicy.ShouldCreateFullSnapshot(tickResult.Frame));
            }

            await FlushSnapshotDeliveriesAsync();

            _logger.LogDebug(
                "[BattleLogicHost] Tick - Frame: {Frame}, Inputs: {InputCount}, Commands: {CommandCount}, Observers: {ObserverCount}",
                tickResult.Frame,
                tickResult.InputCount,
                tickResult.CommandCount,
                _observerRegistry.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[BattleLogicHost] Error in OnTickAsync");
        }
        finally
        {
            CompletePerformanceTick(Stopwatch.GetTimestamp());
        }

        await Task.CompletedTask;
    }

    private async Task CaptureAndPublishReliableEventsAsync(int frame)
    {
        if (_runtimeSession is not IReliableBattleEventProducer producer || _reliableEvents == null)
        {
            return;
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var sourceEvents = producer.CaptureReliableEvents(frame);
            if (sourceEvents.Count == 0)
            {
                return;
            }

            var appended = new List<ReliableBattleEventEnvelope>(sourceEvents.Count);
            foreach (var source in sourceEvents)
            {
                appended.Add(_reliableEvents.Append(source.SourceFrame, source.EventType, source.Payload));
            }

            var batch = new ReliableBattleEventBatch
            {
                BattleId = _reliableEvents.BattleId,
                Epoch = _reliableEvents.Epoch,
                FirstAvailableSequence = _reliableEvents.FirstAvailableSequence,
                Watermark = _reliableEvents.Watermark,
                Events = appended
            };
            foreach (var observer in _observerRegistry.Snapshot())
            {
                _ = ObserveReliableEventDeliveryAsync(observer, batch);
            }
        }
        finally
        {
            _performanceDiagnostics.RecordStage(
                BattleServerStage.ReliableEvents,
                startedAt,
                Stopwatch.GetTimestamp());
        }
    }

    private void ConfigureRuntimeDiagnostics()
    {
        if (_runtimeSession is IBattleRuntimeStageDiagnostics stageDiagnostics)
        {
            stageDiagnostics.SetStageTimingSink(_shooterStageTimingSink);
        }
    }

    private bool UsesScopedStateSyncInputs => !_externalTickMode && _runtimeSession is IStateSyncInputGenerationRuntime &&
        _syncProfile?.ResolveTemplate(_syncTemplateId)?.Mode == ServerBattleSyncMode.StateSync;

    private int SubmitRuntimeInputs(int frame, IReadOnlyList<BattleInputItem> inputs)
    {
        if (inputs == null || inputs.Count == 0 || _runtimeSession == null)
        {
            return 0;
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            if (UsesScopedStateSyncInputs) inputs = _inputBatchAdmission.FilterScheduled(inputs);
            if (inputs.Count == 0) return 0;
            var submitted = _runtimeSession.SubmitInputs(frame, inputs);
            if (UsesScopedStateSyncInputs && _logger.IsEnabled(LogLevel.Debug))
            {
                for (var ordinal = 0; ordinal < inputs.Count; ordinal++)
                {
                    var item = inputs[ordinal];
                    _logger.LogDebug("StateSync dispatch Battle={Battle} Player={Player} Generation={Generation} Sequence={Sequence} Tick={Tick} Ordinal={Ordinal} SubmittedCount={SubmittedCount} InputCount={InputCount}",
                        _battleId, item.PlayerId, item.InputGeneration, item.CommandSequence, frame, ordinal, submitted, inputs.Count);
                }
            }
            if (submitted < inputs.Count)
            {
                return submitted;
            }

            for (var i = 0; i < inputs.Count; i++)
            {
                var input = inputs[i];
                if (input.PlayerId == 0 || input.CommandSequence == 0)
                {
                    continue;
                }

                if (!_consumedCommandSequences.TryGetValue(input.PlayerId, out var current)
                    || input.CommandSequence > current)
                {
                    _consumedCommandSequences[input.PlayerId] = input.CommandSequence;
                    _consumedCommandSequenceVersion++;
                }
            }

            return submitted;
        }
        finally
        {
            _performanceDiagnostics.RecordStage(
                BattleServerStage.InputSubmit,
                startedAt,
                Stopwatch.GetTimestamp());
        }
    }

    private bool TickBattleWorld(int frame, int tickRate, float deltaTime)
    {
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            return _runtimeSession?.Tick(frame, tickRate, deltaTime) == true;
        }
        finally
        {
            _performanceDiagnostics.RecordStage(
                BattleServerStage.WorldTick,
                startedAt,
                Stopwatch.GetTimestamp());
        }
    }

    private void PublishInitialSnapshot()
    {
        if (_observerRegistry.Count > 0)
        {
            PushSnapshot(isFullSnapshot: true);
        }
    }

    private void StartBattleTimer()
    {
        _tickIntervalTimestampTicks = Math.Max(
            1L,
            (long)Math.Round(_tickInterval.TotalSeconds * Stopwatch.Frequency));
        _tickDeadlineTimestamp = Stopwatch.GetTimestamp() + _tickIntervalTimestampTicks;
        RegisterBattleTimer(_tickInterval);
    }

    private async Task OnBattleTimerAsync()
    {
        var completedTimer = _timer;
        _timer = null;
        completedTimer?.Dispose();

        if (!_initialized || _externalTickMode)
        {
            return;
        }

        await OnTickAsync();
        if (!_initialized || _externalTickMode)
        {
            return;
        }

        var completedAt = Stopwatch.GetTimestamp();
        var schedule = BattleTickDeadlineScheduler.ScheduleAfterTick(
            _tickDeadlineTimestamp,
            completedAt,
            _tickIntervalTimestampTicks);
        _tickDeadlineTimestamp = schedule.NextDeadlineTimestamp;

        var dueTime = TimeSpan.FromSeconds(
            schedule.DelayTimestampTicks / (double)Stopwatch.Frequency);
        RegisterBattleTimer(dueTime);
    }

    private void RegisterBattleTimer(TimeSpan dueTime)
    {
        _timer = RegisterTimer(
            _ => OnBattleTimerAsync(),
            state: null,
            dueTime,
            Timeout.InfiniteTimeSpan);
    }

    private void PushSnapshot(bool isFullSnapshot)
    {
        PushSnapshot(_battleHostState.Frame, isFullSnapshot);
    }

    private void PushSnapshotTo(IStateSyncObserverGrain observer, bool isFullSnapshot)
    {
        if (UsesFixedBaseline(observer))
        {
            _fixedBaselineStream.RequestFull();
            return;
        }
        _snapshotPublisher.PublishTo(
            observer,
            _battleHostState.Frame,
            isFullSnapshot,
            BuildStateSyncPush);
    }

    private void PushSnapshot(int frame, bool isFullSnapshot)
    {
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var syncTemplate = _syncProfile?.ResolveTemplate(_syncTemplateId);
            if (syncTemplate?.SupportsStateSyncPush == false)
            {
                _logger.LogTrace(
                    "[BattleLogicHost] Skipping state-sync publish for frame-sync template. BattleId: {BattleId}, SyncTemplate: {SyncTemplate}",
                    _battleId,
                    _syncTemplateId);
                return;
            }

            var observers = _observerRegistry.Snapshot();
            if (_runtimeSession is IFixedBaselineBattleSnapshotSource fixedBaselineSource &&
                observers.Any(UsesFixedBaseline))
            {
                try
                {
                    var projection = fixedBaselineSource.CaptureFixedBaselineProjection(_worldId, frame);
                    NormalizeStateSyncPush(projection, frame, isFullSnapshot);
                    var completeActors = projection.Actors;
                    if (TryBuildFixedBaselineDelivery(syncTemplate?.Mode, _fixedBaselineStream, projection, isFullSnapshot,
                        out var push, out var wireBytes, out var fullReason))
                    {
                        if (push.IsFullSnapshot)
                            _logger.LogDebug("Fixed baseline full snapshot. BattleId={BattleId}, Frame={Frame}, Reason={Reason}, Bytes={Bytes}",
                                _battleId, frame, fullReason, wireBytes);
                        foreach (var observer in observers)
                            if (_observerContexts.TryGetValue(observer, out var context) && context.UsesFixedBaseline)
                                SendSnapshotDelivery(observer, PrepareRecipientSnapshot(push, projection, context.PreparedRecipient, completeActors));
                    }
                    else
                    {
                        _logger.LogWarning("Fixed baseline snapshot exceeded the wire budget. Frame={Frame}, Reason={Reason}, Bytes={Bytes}",
                            frame, fullReason, wireBytes);
                    }
                }
                catch (Exception exception)
                {
                    _fixedBaselineStream.RequestFull();
                    _logger.LogWarning(exception, "Fixed baseline snapshot publication failed. Frame={Frame}", frame);
                }

                observers = observers.Where(observer => !UsesFixedBaseline(observer)).ToArray();
                if (observers.Count == 0) return;
            }
            if (_runtimeSession is IObserverAwareBattleRuntimeSession)
            {
                _snapshotPublisher.PublishPerObserver(observers, frame, isFullSnapshot, BuildStateSyncPush);
                return;
            }

            _snapshotPublisher.Publish(observers, frame, isFullSnapshot);
        }
        finally
        {
            _performanceDiagnostics.RecordStage(
                BattleServerStage.SnapshotBuild,
                startedAt,
                Stopwatch.GetTimestamp());
        }
    }

    private SnapshotDeliveryPayload PrepareRecipientSnapshot(SnapshotDeliveryPayload delivery,
        StateSyncPush projection, StateSyncPreparedRecipient? recipient, IReadOnlyList<ActorSnapshot> completeActors)
    {
        var scoped = delivery.ForRecipient(recipient);
        if (scoped.Prepared is { } skillPrepared && recipient is { ReceivesSkillRecovery: true } skillTarget &&
            _runtimeSession is IMobaStateSyncSkillSource skillSource)
        {
            try
            {
                if (!TryBindSkillRecovery(_battleId, skillPrepared, skillTarget, skillSource, projection, completeActors, out var skillProof,
                        out var recovery))
                {
                    var reason = skillSource.SkillRecoveryUnavailableReason;
                    if (!string.IsNullOrEmpty(reason) && reason != _lastSkillRecoveryUnavailableReason)
                        _logger.LogDebug("StateSync skill recovery rejected: {Reason}", reason);
                    _lastSkillRecoveryUnavailableReason = reason;
                    return scoped;
                }
                _lastSkillRecoveryUnavailableReason = string.Empty;
                var encoded = StateSyncSnapshotWireCodec.Serialize(projection, null, skillProof: skillProof, skillRecovery: recovery);
                return encoded.Count > FixedBaselineStateSyncProtocol.MaximumSnapshotBytes ? scoped :
                    new SnapshotDeliveryPayload(skillPrepared with
                    {
                        Payload = System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(encoded.ToArray())
                    });
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "StateSync skill recovery unavailable. Frame={Frame}", skillPrepared.Frame);
                return scoped;
            }
        }
        if (scoped.Prepared is not { } prepared || recipient is not { ReceivesMovementProof: true } target ||
            _runtimeSession is not IMobaStateSyncMovementSource movementSource) return scoped;

        try
        {
            if (!TryBindMovementProof(_battleId, prepared, target, movementSource, out var proof, out var collision)) return scoped;
            var wire = StateSyncSnapshotWireCodec.Serialize(projection, proof, collision);
            return wire.Count > FixedBaselineStateSyncProtocol.MaximumSnapshotBytes ? scoped :
                new SnapshotDeliveryPayload(prepared with
                {
                    Payload = System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(wire.ToArray())
                });
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "StateSync movement proof unavailable. Frame={Frame}", prepared.Frame);
            return scoped;
        }
    }

    /// <summary>
    /// 只绑定同一收件人、已提交修订与输入来源的技能恢复值。
    /// 技能准入由领域截面验证，普通移动订阅和资格不能代替它。
    /// </summary>
    internal static bool TryBindSkillRecovery(string battleId, PreparedFixedBaselineSnapshot prepared,
        StateSyncPreparedRecipient target, IMobaStateSyncSkillSource source, StateSyncPush projection, IReadOnlyList<ActorSnapshot> completeActors,
        out WireStateSyncSkillRecoveryProof proof, out byte[]? recovery)
    {
        proof = default; recovery = null;
        var revision = prepared.Revision;
        if (!target.ReceivesSkillRecovery || target.ReceivesMovementProof || !MatchesProofRecipient(prepared, target) ||
            !source.TryCaptureCommittedSkill(revision, prepared.Frame, target.PlayerId, target.ConnectionGeneration,
                target.InputGeneration, projection, completeActors, out var sample) ||
            !string.Equals(sample.BattleId, battleId, StringComparison.Ordinal) || sample.WorldId != revision.WorldId ||
            sample.Tick != prepared.Frame || sample.PlayerId != target.PlayerId || sample.InputGeneration != target.InputGeneration ||
            sample.SourceConnectionGeneration != target.ConnectionGeneration || sample.ActorId <= 0 || sample.EntityVersion <= 0 ||
            sample.TerminalThrough < 0 || sample.Recovery is not { Length: > 0 } ||
            sample.Recovery.Length > WireStateSyncSkillRecoveryCodec.MaxRecoveryBytes) return false;
        try
        {
            if (AbilityKit.Protocol.Moba.StateSync.MobaSkillRecoveryMotionCodec.ReadVersion(sample.Recovery) == 4 &&
                target.SkillRecoveryVersion != 4) return false;
        }
        catch (ArgumentException) { return false; }
        catch (MemoryPack.MemoryPackSerializationException) { return false; }
        proof = new WireStateSyncSkillRecoveryProof
        {
            InputGeneration = target.InputGeneration, PlayerId = target.PlayerId, WorldId = revision.WorldId,
            StreamGeneration = revision.StreamGeneration, SnapshotId = revision.SnapshotId, BaseSnapshotId = revision.BaseSnapshotId,
            Tick = prepared.Frame, TerminalThrough = sample.TerminalThrough, ActorId = sample.ActorId, EntityVersion = sample.EntityVersion
        };
        recovery = sample.Recovery;
        return true;
    }

    private static bool MatchesProofRecipient(PreparedFixedBaselineSnapshot prepared, StateSyncPreparedRecipient target) =>
        prepared.Recipient == target && !string.IsNullOrEmpty(target.BindingId) && target.PlayerId != 0 &&
        target.InputGeneration != Guid.Empty && target.ConnectionGeneration != Guid.Empty && target.SubscriptionGeneration != Guid.Empty &&
        prepared.Revision.WorldId != 0 && prepared.Revision.StreamGeneration != Guid.Empty && prepared.Revision.SnapshotId > 0;

    /// <summary>
    /// 只绑定本次发布截面下、同接收者输入来源的连续终结事实。
    /// </summary>
    internal static bool TryBindMovementProof(string battleId, PreparedFixedBaselineSnapshot prepared,
        StateSyncPreparedRecipient target, IMobaStateSyncMovementSource movementSource, out WireStateSyncMovementProof proof)
        => TryBindMovementProof(battleId, prepared, target, movementSource, out proof, out _);

    internal static bool TryBindMovementProof(string battleId, PreparedFixedBaselineSnapshot prepared,
        StateSyncPreparedRecipient target, IMobaStateSyncMovementSource movementSource, out WireStateSyncMovementProof proof,
        out byte[]? collision)
    {
        proof = default;
        collision = null;
        var revision = prepared.Revision;
        if (!target.ReceivesMovementProof || !MatchesProofRecipient(prepared, target) ||
            !movementSource.TryCaptureCommittedMovement(prepared.Frame, target.PlayerId, target.ConnectionGeneration,
                out var sample, target.InputGeneration) ||
            !string.Equals(sample.BattleId, battleId, StringComparison.Ordinal) || sample.WorldId != revision.WorldId ||
            sample.Tick != prepared.Frame || sample.PlayerId != target.PlayerId ||
            sample.InputGeneration != target.InputGeneration || sample.SourceConnectionGeneration != target.ConnectionGeneration ||
            sample.TerminalThrough is not > 0 || sample.Anchor.ActorId <= 0 || sample.Anchor.EntityVersion <= 0)
            return false;

        var anchor = sample.Anchor;
        collision = anchor.Collision?.Encode();
        var position = anchor.Pose.Position;
        var rotation = anchor.Pose.Rotation;
        proof = new WireStateSyncMovementProof
        {
            InputGeneration = target.InputGeneration, PlayerId = target.PlayerId, WorldId = revision.WorldId,
            StreamGeneration = revision.StreamGeneration, SnapshotId = revision.SnapshotId, BaseSnapshotId = revision.BaseSnapshotId,
            Tick = prepared.Frame, TerminalThrough = sample.TerminalThrough.Value, ActorId = anchor.ActorId,
            EntityVersion = anchor.EntityVersion, X = position.X, Y = position.Y, Z = position.Z,
            RotationX = rotation.X, RotationY = rotation.Y, RotationZ = rotation.Z, RotationW = rotation.W,
            MoveX = anchor.MoveX, MoveZ = anchor.MoveZ, MoveSpeed = anchor.MoveSpeed,
            CanMove = anchor.CanMove, HasIsolatedLocomotion = anchor.HasIsolatedLocomotion
        };
        return true;
    }

    private StateSyncPush BuildStateSyncPush(IStateSyncObserverGrain observer, int frame, bool isFullSnapshot)
    {
        if (_runtimeSession is IObserverAwareBattleRuntimeSession observerAwareSession)
        {
            if (!_observerContexts.TryGetValue(observer, out var observerContext))
            {
                observerContext = default;
            }

            observerContext = observerContext with { AcknowledgedCommands = GetConsumedCommandAcknowledgements() };
            return NormalizeStateSyncPush(
                observerAwareSession.CreateStateSyncPush(_worldId, frame, isFullSnapshot, in observerContext),
                frame,
                isFullSnapshot);
        }

        return BuildStateSyncPush(frame, isFullSnapshot);
    }

    private bool UsesFixedBaseline(IStateSyncObserverGrain observer)
        => _observerContexts.TryGetValue(observer, out var context) && context.UsesFixedBaseline;

    private StateSyncPush BuildStateSyncPush(int frame, bool isFullSnapshot)
    {
        var push = _runtimeSession?.CreateStateSyncPush(_worldId, frame, isFullSnapshot)
            ?? new StateSyncPush
            {
                WorldId = _worldId,
                Frame = frame,
                IsFullSnapshot = isFullSnapshot
            };

        return NormalizeStateSyncPush(push, frame, isFullSnapshot);
    }

    private StateSyncPush NormalizeStateSyncPush(
        StateSyncPush push,
        int frame,
        bool isFullSnapshot)
    {
        if (push == null)
        {
            push = new StateSyncPush
            {
                Frame = frame,
                IsFullSnapshot = isFullSnapshot
            };
        }

        var serverTicks = DateTime.UtcNow.Ticks;
        push.ServerTicks = serverTicks;
        push.EventWatermark = _reliableEvents?.Watermark ?? 0;
        push.EventEpoch = _reliableEvents?.Epoch ?? string.Empty;
        push.NetworkEnvironmentId = _networkEnvironmentId;
        if (push.Timestamp <= 0d)
        {
            push.Timestamp = serverTicks;
        }

        return push;
    }

    private BattleCommandAcknowledgement[] GetConsumedCommandAcknowledgements()
    {
        if (_consumedCommandSequences.Count == 0)
        {
            return Array.Empty<BattleCommandAcknowledgement>();
        }

        if (_cachedCommandAcknowledgementVersion == _consumedCommandSequenceVersion)
        {
            return _cachedCommandAcknowledgements;
        }

        var acknowledgements = new BattleCommandAcknowledgement[_consumedCommandSequences.Count];
        var index = 0;
        foreach (var pair in _consumedCommandSequences)
        {
            acknowledgements[index++] = new BattleCommandAcknowledgement((int)pair.Key, pair.Value);
        }

        _cachedCommandAcknowledgements = acknowledgements;
        _cachedCommandAcknowledgementVersion = _consumedCommandSequenceVersion;
        return acknowledgements;
    }

    internal static bool TryBuildFixedBaselineDelivery(ServerBattleSyncMode? mode, FixedBaselineSnapshotStream stream,
        StateSyncPush projection, bool isFullSnapshot, out SnapshotDeliveryPayload delivery, out int wireBytes,
        out FixedBaselineFullReason fullReason)
    {
        delivery = default;
        if (mode == ServerBattleSyncMode.StateSync)
        {
            if (!stream.TryPrepareDelivery(projection, isFullSnapshot, out var prepared, out wireBytes, out fullReason))
                return false;
            delivery = new SnapshotDeliveryPayload(prepared);
        }
        else
        {
            if (!stream.TryEncode(projection, isFullSnapshot, out var structured, out wireBytes, out fullReason))
                return false;
            delivery = new SnapshotDeliveryPayload(structured);
        }

        return true;
    }

    private void SendStateSyncPush(IStateSyncObserverGrain observer, StateSyncPush push) =>
        SendSnapshotDelivery(observer, new SnapshotDeliveryPayload(push));

    private void SendSnapshotDelivery(IStateSyncObserverGrain observer, SnapshotDeliveryPayload push)
    {
        if (_snapshotDeliveries.TryGetValue(observer, out var inFlight))
        {
            _performanceDiagnostics.RecordSnapshotQueuedBehindInFlight();
            inFlight.Pending = CoalescePendingSnapshot(inFlight.Pending, push);
            return;
        }

        _snapshotDeliveries.Add(observer, new SnapshotDeliveryInFlight(ObserveSnapshotDeliveryAsync(observer, push)));
    }

    private async Task ObserveReliableEventDeliveryAsync(
        IStateSyncObserverGrain observer,
        ReliableBattleEventBatch batch)
    {
        try
        {
            await observer.OnReliableEventsPushedAsync(batch);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "[BattleLogicHost] Error pushing reliable event replay to observer");
        }
    }

    private async Task ObserveSnapshotDeliveryAsync(IStateSyncObserverGrain observer, SnapshotDeliveryPayload push)
    {
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var result = await push.SendAsync(observer);
            HandleSnapshotDeliveryResult(observer, push.Frame, result);
        }
        catch (Exception exception)
        {
            HandleSnapshotPublishError(observer, exception);
        }
        finally
        {
            _performanceDiagnostics.RecordStage(
                BattleServerStage.SnapshotDelivery,
                startedAt,
                Stopwatch.GetTimestamp());
        }
    }

    private Task FlushSnapshotDeliveriesAsync()
    {
        if (_snapshotDeliveries.Count == 0)
        {
            return Task.CompletedTask;
        }

        foreach (var pair in _snapshotDeliveries.ToArray())
        {
            if (!pair.Value.Delivery.IsCompleted)
            {
                continue;
            }

            if (pair.Value.Pending is { } pending)
            {
                pair.Value.Delivery = ObserveSnapshotDeliveryAsync(pair.Key, pending);
                pair.Value.Pending = null;
                continue;
            }

            _snapshotDeliveries.Remove(pair.Key);
        }

        return Task.CompletedTask;
    }

    private void CompletePerformanceTick(long completedAt)
    {
        if (!_performanceDiagnostics.CompleteTick(completedAt, _tickRate, out var snapshot))
        {
            return;
        }

        _logger.LogInformation(
            "[BattleLogicHost] ServerPerformance BattleId={BattleId} SyncTemplate={SyncTemplate} Frames={FirstFrame}-{LastFrame} Ticks={TickCount} TargetHz={TargetTickRate} AchievedHz={AchievedTickRate:F2} Observers={ObserverCount} TickInterval={TickInterval} TickTotal={TickTotal} InputSubmit={InputSubmit} WorldTick={WorldTick} ReliableEvents={ReliableEvents} SnapshotBuildSerialize={SnapshotBuild} SnapshotDelivery={SnapshotDelivery} SnapshotQueuedBehindInFlight={SnapshotQueuedBehindInFlight}",
            _battleId,
            _syncTemplateId,
            snapshot.FirstFrame,
            snapshot.LastFrame,
            snapshot.TickCount,
            snapshot.TargetTickRate,
            snapshot.AchievedTickRate,
            _observerRegistry.Count,
            FormatTiming(snapshot.TickInterval),
            FormatTiming(snapshot.TickTotal),
            FormatTiming(snapshot.InputSubmit),
            FormatTiming(snapshot.WorldTick),
            FormatTiming(snapshot.ReliableEvents),
            FormatTiming(snapshot.SnapshotBuild),
            FormatTiming(snapshot.SnapshotDelivery),
            snapshot.SnapshotQueuedBehindInFlightCount);

        if (snapshot.ShooterStages is { Count: > 0 })
        {
            foreach (var stage in snapshot.ShooterStages)
            {
                _logger.LogInformation(
                    "[BattleLogicHost] ServerPerformance ShooterStage BattleId={BattleId} Stage={Stage} Timing={Timing}",
                    _battleId,
                    stage.Key,
                    FormatTiming(stage.Value));
            }
        }
    }

    private static string FormatTiming(BattleStageTimingSummary timing)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"n={timing.Count},mean={timing.MeanMilliseconds:0.###}ms,p50<={timing.P50Milliseconds:0.###}ms,p95<={timing.P95Milliseconds:0.###}ms,p99<={timing.P99Milliseconds:0.###}ms,max={timing.MaxMilliseconds:0.###}ms");
    }

    internal static bool ShouldBroadcastFullSnapshotAfterPlayerJoin(BattlePlayerJoinResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return false;
    }

    internal static SnapshotDeliveryPayload CoalescePendingSnapshot(SnapshotDeliveryPayload? current, SnapshotDeliveryPayload candidate)
    {
        return current is { IsFullSnapshot: true } pending && !candidate.IsFullSnapshot ? pending : candidate;
    }

    private void HandleSnapshotDeliveryResult(
        IStateSyncObserverGrain observer,
        int frame,
        StateSyncDeliveryResult result)
    {
        if (result.Status is StateSyncDeliveryStatus.Accepted or StateSyncDeliveryStatus.Queued)
            return;

        _logger.LogWarning(
            "[BattleLogicHost] Snapshot delivery was not accepted. Observer: {Observer}, Frame: {Frame}, Status: {Status}, QueueLength: {QueueLength}, DroppedItems: {DroppedItems}, BaselineInvalidated: {BaselineInvalidated}",
            observer.GetPrimaryKeyString(),
            frame,
            result.Status,
            result.QueueLength,
            result.DroppedItems,
            result.BaselineInvalidated);
    }

    private void HandleSnapshotPublishError(IStateSyncObserverGrain observer, Exception exception)
    {
        _logger.LogError(exception, "[BattleLogicHost] Error pushing snapshot to observer");
    }

    internal static BattleStateSyncObserverContext CreateObserverContext(StateSyncObserverInfo? info)
    {
        return new BattleStateSyncObserverContext(
            info?.ObserverKey ?? string.Empty,
            info?.AccountId ?? string.Empty,
            info?.RoomId ?? string.Empty)
        {
            UsesFixedBaseline = info?.UsesFixedBaseline == true,
            PreparedRecipient = info?.UsesFixedBaseline == true ? info.PreparedRecipient : null
        };
    }

    private void StopBattleRuntime()
    {
        _reliableEvents = null;
        _timer?.Dispose();
        _timer = null;
        _tickIntervalTimestampTicks = 0;
        _tickDeadlineTimestamp = 0;
        _runtimeSession?.Dispose();
        _runtimeSession = null;
        _runtimeGeneration = Guid.Empty;
        _settledClockBound = false;
        _settledClockFaulted = false;
        _initialCheckpoint = null;
        _observerContexts.Clear();
        _snapshotDeliveries.Clear();
        _battleId = string.Empty;
        _worldId = 0;
        _initialized = false;
        _worldStartAnchor = null;
        _syncProfile = null;
        _syncTemplateId = string.Empty;
        _networkEnvironmentId = string.Empty;
        _snapshotSyncPolicy = new BattleSnapshotSyncPolicy();
        _initSpecHash = null;
        _inputBuffer.Clear();
        _inputAdmissionGuard.Clear();
        _inputBatchAdmission.Clear();
        _consumedCommandSequences.Clear();
        _cachedCommandAcknowledgements = Array.Empty<BattleCommandAcknowledgement>();
        _consumedCommandSequenceVersion = 0;
        _cachedCommandAcknowledgementVersion = -1;
        _performanceDiagnostics.Clear();
        _battleHostState.Reset();
    }

    internal readonly struct SnapshotDeliveryPayload
    {
        internal SnapshotDeliveryPayload(StateSyncPush structured) => Structured = structured;
        internal SnapshotDeliveryPayload(PreparedFixedBaselineSnapshot prepared) => Prepared = prepared;

        internal StateSyncPush? Structured { get; }
        internal PreparedFixedBaselineSnapshot? Prepared { get; }
        internal int Frame => Prepared?.Frame ?? Structured!.Frame;
        internal bool IsFullSnapshot => Prepared?.IsFullSnapshot ?? Structured!.IsFullSnapshot;

        internal SnapshotDeliveryPayload ForRecipient(StateSyncPreparedRecipient? recipient) =>
            Prepared is { } prepared && recipient.HasValue
                ? new SnapshotDeliveryPayload(prepared with { Recipient = recipient })
                : this;

        internal Task<StateSyncDeliveryResult> SendAsync(IStateSyncObserverGrain observer) => Prepared is { } prepared
            ? observer.OnPreparedFixedBaselineSnapshotPushedAsync(prepared)
            : observer.OnSnapshotPushedAsync(Structured!);
    }

    private sealed class SnapshotDeliveryInFlight
    {
        public SnapshotDeliveryInFlight(Task delivery)
        {
            Delivery = delivery;
        }

        public Task Delivery { get; set; }

        public SnapshotDeliveryPayload? Pending { get; set; }
    }
}

