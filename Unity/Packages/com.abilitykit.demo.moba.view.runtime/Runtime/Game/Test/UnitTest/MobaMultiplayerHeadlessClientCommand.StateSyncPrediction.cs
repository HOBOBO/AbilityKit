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
using AbilityKit.Demo.Moba.Config.Core;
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

        private static MobaFiniteExecutionScenarioRecipe StateSyncRecipe(string name) => name switch
        {
            "pipeline-only" => new MobaFiniteExecutionScenarioRecipe(buff: false),
            "buff-only" => new MobaFiniteExecutionScenarioRecipe(pipeline: false),
            "pipeline-buff" => new MobaFiniteExecutionScenarioRecipe(),
            "pipeline-buff-motion" => new MobaFiniteExecutionScenarioRecipe(motion: true),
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
            config.AdditionalWorldModules = new IWorldModule[] { new StateSyncSpawnModule(), StateSyncRecipe(_options!.StateSyncRecipe) };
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
            private readonly LocalCandidateConfigDescriptionReuse _configDescriptions = new();
            private readonly AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages.LocalCandidateTriggerDocumentReuse _triggerDocuments = new();
            private LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>? _session;
            private long _snapshot;
            private int _worldNumber, _casts, _published, _active, _pendingReplay, _localHud, _remoteHud;
            private int _predictedBeforeConfirmation;
            private int _predictedHud, _motionPose, _expiredHud;
            private int _sampledFrame = -1;
            private readonly System.Collections.Generic.Dictionary<string, int> _clockSamples = new();
            private readonly System.Collections.Generic.List<(object Creation, CandidateCreationDiagnostics Services)> _creationReports = new();
            private object? _sampledReplay;
            private string _updateStamp = string.Empty;
            private DateTime _nextCast;
            private string _networkRevision = string.Empty;

            internal StateSyncPredictionProbe(BattleContext context, ClientOptions options)
            {
                _context = context; _options = options;
                if (!context.Plan.UsesStateSyncAuthority || !context.Plan.Gateway.UseStateSyncSkillRecovery)
                    throw new InvalidOperationException("The formal room did not enable scoped StateSync skill recovery.");
                _feature = AbilityKit.Game.Flow.Battle.Replay.BattleReplayControlProvider.Current as BattleSessionFeature ??
                    throw new InvalidOperationException("No current formal battle session.");
                _recovery = _feature.HostedStateSyncRecovery;
            }

            internal bool Tick()
            {
                FlushCandidateDiagnostics();
                PollNetwork();
                /*
                 * EditorApplication.update 可能在同一渲染帧内运行多次。
                 * 表现证据每个实际帧只采一次，避免空转次数被记为独立样本。
                 */
                if (_sampledFrame == Time.frameCount) return false;
                _sampledFrame = Time.frameCount;
                if (_session == null)
                {
                    if (!_recovery.TryGetNetworkCastScope(out var scope)) return false;
                    using var inspected = CreateCandidate();
                    var settings = inspected.Services.Resolve<LocalStateSyncSkillRecoverySettings>();
                    _session = _feature.AttachHostedNetworkHudBattleCast(in scope, CreateCandidate,
                        settings.Fingerprint, 2, 3, settings.Version, settings.Mask, false, 2d / 30);
                    _session.MeasureRecovery = true;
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
                var replay = session.LastReplay;
                if (!ReferenceEquals(_sampledReplay, replay))
                {
                    _sampledReplay = replay;
                    if (session.HasPrediction && replay.Any(step => step.Commands.Count > 0)) _pendingReplay++;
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
                var updateStamp = $"{session.ClockTick}/{session.AuthorityTick}/{session.PendingCount}/{session.TerminalThrough}/" +
                    $"{session.HasPrediction}/{current.RunnerCount}/{current.BuffCount}/{current.MotionCount}/" +
                    $"{clockReason}/{localIcons}/{remoteIcons}/{poseMatches}/{replay.Sum(step => step.Commands.Count)}/{_networkRevision}";
                if (_updateStamp != updateStamp)
                {
                    _updateStamp = updateStamp;
                    File.AppendAllText(_options.ResultPath + ".updates.jsonl", JsonConvert.SerializeObject(new {
                        session.ClockTick, session.AuthorityTick, session.HasPrediction, session.PendingCount,
                        session.LastInputSequence, session.TerminalThrough, pendingActivity,
                        current.RunnerCount, current.BuffCount, current.MotionCount,
                        frame = _sampledFrame, elapsedSeconds = (DateTime.UtcNow - _started).TotalSeconds,
                        clockReason, clockTarget = clock?.TargetTick, clockSteps = clock?.Steps,
                        consumedInput = sampledInput.HasValue ? new {
                            sampledInput.Value.Tick, sampledInput.Value.Sequence, sampledInput.Value.Count,
                            sampledInput.Value.AuthorityOnly, sampledInput.Value.HadPrediction, sampledInput.Value.CommandBarrier,
                            clockReason = sampledInput.Value.Clock.Reason.ToString(),
                            clockTarget = sampledInput.Value.Clock.TargetTick, clockSteps = sampledInput.Value.Clock.Steps
                        } : null,
                        poseMatches, localHud = localIcons, remoteHud = remoteIcons,
                        replayCommands = replay.Sum(step => step.Commands.Count), revision = _networkRevision
                    }) + Environment.NewLine);
                }
                if (timing.HasValue && timing.Value.SnapshotId != _snapshot)
                {
                    _snapshot = timing.Value.SnapshotId;
                    var observation = session.Observation;
                    if (session.HasPrediction)
                    {
                        _published++;
                        if (observation.RunnerCount + observation.BuffCount + observation.MotionCount > 0) _active++;
                    }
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
                        terminalProof = proof.HasValue ? new { proof.Value.TerminalThrough, proof.Value.Tick,
                            proof.Value.SnapshotId, proof.Value.ActorId, proof.Value.EntityVersion,
                            proof.Value.PlayerId, proof.Value.InputGeneration, proof.Value.StreamGeneration } : null,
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
                if (_options.Role == _options.StateSyncCaster && session.HasPrediction && DateTime.UtcNow >= _nextCast && _casts < 2)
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
                var caster = _options.Role == _options.StateSyncCaster;
                var passed = caster
                    ? _published > 0 && _active > 0 && _pendingReplay > 0 && _predictedBeforeConfirmation > 0 &&
                        (!buff || _predictedHud > 0 && _expiredHud > 0) &&
                        (_options.StateSyncRecipe != "pipeline-buff-motion" || _motionPose > 0)
                    : session.AuthorityTick > 0 && _casts == 0 && session.PendingCount == 0 &&
                        (!buff || _remoteHud > 0 && _expiredHud > 0);
                File.WriteAllText(_options.ResultPath + ".state-sync.json", JsonConvert.SerializeObject(new {
                    success = passed, recipe = _options.StateSyncRecipe, caster, published = _published, active = _active,
                    pendingReplay = _pendingReplay, predictedBeforeConfirmation = _predictedBeforeConfirmation,
                    predictedHud = _predictedHud, motionPose = _motionPose, expiredHud = _expiredHud,
                    localHud = _localHud, remoteHud = _remoteHud,
                    casts = _casts, inputGeneration = session.Scope.InputGeneration, networkRevision = _networkRevision,
                    clockSamples = _clockSamples,
                    targetFrameRate = Application.targetFrameRate, vSyncCount = QualitySettings.vSyncCount,
                    graphics = SystemInfo.graphicsDeviceType.ToString()
                }, Formatting.Indented));
                if (!passed) throw new InvalidOperationException($"StateSync evidence missing: publish={_published}, active={_active}, pending={_pendingReplay}, unconfirmed={_predictedBeforeConfirmation}, HUD={_localHud}/{_remoteHud}.");
                return true;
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
                var recipe = StateSyncRecipe(_options.StateSyncRecipe);
                recipe.ConfigDescriptions = _configDescriptions;
                recipe.TriggerDocuments = _triggerDocuments;
                options.Modules.Add(recipe);
                var diagnostics = new CandidateCreationDiagnostics();
                options.Modules.Add(diagnostics);
                new MobaBattleWorldBlueprint().Configure(options);
                var configureMs = watch.Elapsed.TotalMilliseconds;
                var world = new EntitasWorld(options);
                var constructMs = watch.Elapsed.TotalMilliseconds;
                var initialized = false;
                try
                {
                    world.Initialize();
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
                            constructMs = constructMs - configureMs, initializeMs = watch.Elapsed.TotalMilliseconds - constructMs,
                            initialized, startedTicks, completedTicks, totalMs = watch.Elapsed.TotalMilliseconds,
                            allocatedBytes, gc0 = collections0, gc1 = collections1, gc2 = collections2,
                            triggerDocumentHits = _triggerDocuments.Hits,
                            descriptionHits = _configDescriptions.Hits, descriptionFallbacks = _configDescriptions.Fallbacks,
                            retainedDescriptions = _configDescriptions.HasRetainedVersion,
                            configVerificationMs = _configDescriptions.LastVerificationTicks * 1000d / System.Diagnostics.Stopwatch.Frequency,
                            configDecodeMs = _configDescriptions.LastDecodeTicks * 1000d / System.Diagnostics.Stopwatch.Frequency,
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
                catch (IOException) { return; }
                catch (JsonException) { return; }
                if (command == null) return;
                var revision = command.Revision.ToString(CultureInfo.InvariantCulture);
                if (command.Revision <= (int.TryParse(_networkRevision, out var previous) ? previous : 0)) return;
                if (command.SendLatencyMs < 0 || command.SendLatencyMs > 60000 ||
                    command.ReceiveLatencyMs < 0 || command.ReceiveLatencyMs > 60000 ||
                    command.JitterMs < 0 || command.JitterMs > 60000 || command.Revision <= 0)
                    throw new InvalidOperationException("Invalid network control.");
                var condition = _context.NetworkCondition;
                if (condition?.HasPipeline != true) throw new InvalidOperationException("The battle connection has no conditioning pipeline.");
                condition.ApplyScenario(new NetworkConditionScenario(NetworkConditionProfile.Ideal,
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
                foreach (var report in _creationReports)
                {
                    var row = Newtonsoft.Json.Linq.JObject.FromObject(report.Creation);
                    report.Services.Flush(_options.ResultPath, (string)row["name"]!);
                    File.AppendAllText(_options.ResultPath + ".creation.jsonl", row.ToString(Formatting.None) + Environment.NewLine);
                }
                _creationReports.Clear();
            }

            public void Dispose()
            {
                try { FlushCandidateDiagnostics(); }
                finally { _configDescriptions.Dispose(); _triggerDocuments.Dispose(); }
            }

            /// <summary>
            /// 只测量候选初始化的服务创建，不共享配置、实体或恢复结果，也不改变领域准入。
            /// </summary>
            private sealed class CandidateCreationDiagnostics : IWorldModule, IWorldModuleInfo
            {
                private readonly System.Collections.Generic.List<object> _samples = new();
                public string Id => "moba.test.candidate-creation-diagnostics";
                public int Order => 1;
                public Type[] DependsOn => new[] { typeof(MobaFiniteExecutionScenarioRecipe) };
                public Type[] ConflictsWith => Array.Empty<Type>();
                public void Configure(WorldContainerBuilder builder)
                {
                    Measure<AbilityKit.Demo.Moba.Config.Core.MobaConfigDatabase>(builder);
                    Measure<AbilityKit.Triggering.Runtime.Plan.Json.TriggerPlanJsonDatabase>(builder);
                }
                private void Measure<T>(WorldContainerBuilder builder) where T : class
                {
                    using var metadata = builder.Build();
                    var original = metadata.GetDescriptor(typeof(T)) ?? throw new InvalidOperationException("Missing candidate service: " + typeof(T));
                    builder.Register<T>(original.Lifetime, services =>
                    {
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        var allocated = GC.GetAllocatedBytesForCurrentThread();
                        var succeeded = false;
                        try
                        {
                            var result = (T)original.Factory(services);
                            succeeded = true;
                            return result;
                        }
                        finally
                        {
                            watch.Stop();
                            _samples.Add(new { service = typeof(T).Name, succeeded,
                                milliseconds = watch.Elapsed.TotalMilliseconds,
                                allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated });
                        }
                    });
                }

                internal void Flush(string path, string world)
                {
                    foreach (var sample in _samples)
                    {
                        var row = Newtonsoft.Json.Linq.JObject.FromObject(sample);
                        row["world"] = world;
                        File.AppendAllText(path + ".services.jsonl", row.ToString(Formatting.None) + Environment.NewLine);
                    }
                    _samples.Clear();
                }
            }
            private sealed class NetworkControl
            {
                public int Revision, SendLatencyMs, ReceiveLatencyMs, JitterMs, Seed;
            }
        }
    }
}
