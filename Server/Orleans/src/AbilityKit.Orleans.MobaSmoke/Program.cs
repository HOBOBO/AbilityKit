extern alias Gateway;

using AbilityKit.GameFramework.Network;
using AbilityKit.Network.Runtime;
using AbilityKit.Network.Runtime.Conditioning;
using AbilityKit.Orleans.Contracts.Battle;
using AbilityKit.Orleans.Contracts.Rooms;
using AbilityKit.Orleans.Contracts.Shooter;
using AbilityKit.Orleans.Grains.Battle;
using AbilityKit.Orleans.Grains.Gameplay;
using AbilityKit.Orleans.Grains.Persistence;
using AbilityKit.Orleans.Hosting;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.SettledFrames;
using AbilityKit.Demo.Moba.Services;
using MobaFrameWire = AbilityKit.Protocol.Moba.Generated.GatewayFrameSync;
using MemoryPack;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Room;
using RoomSubscribeStateSyncReq = AbilityKit.Protocol.Room.WireSubscribeStateSyncReq;
using RoomSubscribeStateSyncRes = AbilityKit.Protocol.Room.WireSubscribeStateSyncRes;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using AbilityKit.Orleans.Contracts.FrameSync;
using GatewayNetworking = Gateway::AbilityKit.Orleans.Gateway.Networking;
using AbilityKit.Orleans.MobaSmoke;

if (HasArgument(args, "--framesync-compare"))
{
    if (args.Length != 2 || string.IsNullOrWhiteSpace(ParseStringArgument(args, "--framesync-compare", "")))
        throw new ArgumentException("Usage: --framesync-compare <local/Logs/run-directory>");
    var root = LocalReportPath(ParseStringArgument(args, "--framesync-compare", ""));
    var report = MobaFrameSyncOfflineReport.WriteReport(root);
    Console.WriteLine($"MOBA_FRAMESYNC_OFFLINE {report.Status} {report.Reason}");
    Environment.ExitCode = report.Status == "MatchedCoveredState" ? 0 : 1;
    return;
}

var tcpPort = ParseIntArgument(args, "--tcp-port", 41101, 1, 65535);
var kcpPort = ParseIntArgument(args, "--battle-kcp-port", 0, 0, 65535);
var hostOnly = HasArgument(args, "--host-only");
var clientOnly = HasArgument(args, "--client-only");
var probeFrameCommit = HasArgument(args, "--probe-frame-commit");
var probeSettledHistory = HasArgument(args, "--probe-settled-history");
var probeFixedBaseline = HasArgument(args, "--probe-fixed-baseline");
var predictionProbe = HasArgument(args, "--prediction-probe");
var predictionNetworkOnly = HasArgument(args, "--prediction-network-only");
var predictionSkills = HasArgument(args, "--prediction-skills");
var predictionRealFault = HasArgument(args, "--prediction-real-fault");
var predictionRealDrift = HasArgument(args, "--prediction-real-drift");
var predictionPeerSkillSlot = ParseIntArgument(args, "--prediction-peer-skill-slot", 1, 1, 3);
var predictionEvidenceRoot = ParseStringArgument(args, "--prediction-evidence-root", "");
var stateSyncTickEvidence = HasArgument(args, "--state-sync-tick-evidence");
if (stateSyncTickEvidence && (!HasArgument(args, "--host-only") || string.IsNullOrWhiteSpace(predictionEvidenceRoot) ||
    ParseStringArgument(args, "--sync-template", MobaSmokeConstants.DefaultSyncTemplateId) != "moba-state-sync-authority"))
    throw new ArgumentException("--state-sync-tick-evidence requires a local StateSync host and --prediction-evidence-root.");
var networkControl = ParseStringArgument(args, "--network-control", "");
if (predictionNetworkOnly && (!predictionProbe || !File.Exists(networkControl)))
    throw new ArgumentException("--prediction-network-only requires --prediction-probe and an existing --network-control file.");
var predictionSeconds = ParseIntArgument(args, "--prediction-seconds", 4, 2, 300);
var predictionScenarioPath = ParseStringArgument(args, "--prediction-scenario", "");
var predictionMode = ParseStringArgument(args, "--prediction-mode", "LateRemote");
var predictionScenario = string.IsNullOrWhiteSpace(predictionScenarioPath) ? null : new MobaPredictionScenario(predictionScenarioPath, predictionMode,
    ParseStringArgument(args, "--sync-template", MobaSmokeConstants.DefaultSyncTemplateId) == "moba-state-sync-authority",
    verifyStateMovement: HasArgument(args, "--state-movement-prediction"), predictionNetworkOnly: predictionNetworkOnly);
if (predictionScenario != null && string.IsNullOrWhiteSpace(predictionEvidenceRoot))
    throw new ArgumentException("--prediction-scenario requires --prediction-evidence-root.");
if (predictionProbe && string.IsNullOrWhiteSpace(predictionEvidenceRoot))
    throw new ArgumentException("--prediction-probe requires --prediction-evidence-root under local/Logs.");
if (predictionSkills && (!predictionProbe || predictionSeconds < 6))
    throw new ArgumentException("--prediction-skills requires --prediction-probe and at least 6 prediction seconds.");
if (predictionRealFault && predictionRealDrift) throw new ArgumentException("Choose only one real fault mode.");
if ((predictionRealFault || predictionRealDrift) && (!clientOnly || !predictionProbe || predictionScenario != null || predictionSkills ||
    ParseStringArgument(args, "--sync-template", MobaSmokeConstants.DefaultSyncTemplateId) != MobaSmokeConstants.SettledSyncTemplateId))
    throw new ArgumentException("Real fault modes require local client-only settled FrameSync movement probe.");
if (!string.IsNullOrWhiteSpace(predictionEvidenceRoot))
{
    predictionEvidenceRoot = LocalReportPath(predictionEvidenceRoot);
    Directory.CreateDirectory(predictionEvidenceRoot);
}
if (!string.IsNullOrWhiteSpace(networkControl)) networkControl = LocalReportPath(networkControl);
var connectPort = ParseIntArgument(args, "--connect-port", tcpPort, 1, 65535);
var hostTimeoutSeconds = ParseIntArgument(args, "--host-timeout-seconds", 180, 1, 3600);
var effectivePredictionSeconds = predictionScenario?.PredictionDurationSeconds(predictionSeconds) ?? predictionSeconds;
if (predictionProbe) hostTimeoutSeconds = Math.Max(hostTimeoutSeconds, effectivePredictionSeconds + 90);
var syncTemplateId = ParseStringArgument(args, "--sync-template", MobaSmokeConstants.DefaultSyncTemplateId);
if (kcpPort != 0 && (syncTemplateId != MobaSmokeConstants.SettledSyncTemplateId || predictionProbe || predictionScenario != null))
    throw new ArgumentException("KCP 战斗验收只支持标准结算帧同步场景。");
var networkCondition = predictionNetworkOnly ? default : new MobaSmokeNetworkOptions(
    ParseIntArgument(args, "--receive-latency-ms", 0, 0, 60000),
    ParseIntArgument(args, "--jitter-ms", 0, 0, 60000),
    ParseIntArgument(args, "--send-latency-ms", 0, 0, 60000),
    ParseIntArgument(args, "--network-seed", 1, int.MinValue, int.MaxValue));

/*
 * 仅客户端模式：跳过本地 Silo，直接连接外部 Silo。供 run_moba_multiprocess_smoke.ps1 运行独立客户端进程。
 */
if (clientOnly)
{
    try
    {
        Console.WriteLine($"MOBA_SMOKE_CLIENT_ONLY connecting to {MobaSmokeConstants.HostAddress}:{connectPort} syncTemplate={syncTemplateId}");
        /* 多轮候选重建同样受显式宿主预算约束，避免脚本预算被固定短超时覆盖。 */
        var result = await RunScenarioAsync(MobaSmokeConstants.HostAddress, connectPort, TimeSpan.FromSeconds(hostTimeoutSeconds), syncTemplateId,
            probeFixedBaseline: probeFixedBaseline, predictionEvidenceRoot: predictionEvidenceRoot, networkControl: networkControl, predictionSeconds: predictionSeconds, predictionSkills: predictionSkills, predictionPeerSkillSlot: predictionPeerSkillSlot, networkCondition: networkCondition, predictionScenario: predictionScenario, kcpPort: kcpPort, predictionRealFault: predictionRealFault, predictionRealDrift: predictionRealDrift);
        Console.WriteLine(
            $"MOBA_SMOKE_PASSED RoomId={result.RoomId} NumericRoomId={result.NumericRoomId} " +
            $"BattleId={result.BattleId} WorldId={result.WorldId} Phase={result.Phase} " +
            $"Players={result.PlayerCount} Revision={result.RoomRevision}");
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"MOBA_SMOKE_FAILED {exception}");
        Environment.ExitCode = 1;
    }
    return;
}
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddAbilityKitServerOptions(builder.Configuration);
builder.Services.AddStateSyncObserverOptions(builder.Configuration);
builder.Services.AddBattleInputSecurityOptions(builder.Configuration);
builder.Logging.AddAbilityKitServerLogging(builder.Configuration, "AbilityKit.Orleans.MobaSmoke");
/* 受控预测探针保留准入拒绝原因，用于区分恢复缺口与未采到活动窗口。 */
if (predictionScenario != null)
    builder.Logging.AddFilter("AbilityKit.Orleans.Grains.Battle.BattleLogicHostGrain", LogLevel.Debug);

var storageOptions = builder.Configuration.GetAbilityKitStorageOptions();
builder.Services.AddAbilityKitGrainStateStorage(
    storageOptions.SessionStateProvider,
    storageOptions.RoomStateProvider,
    storageOptions.AllowInMemoryFallbackForUnsupportedProviders);
builder.Services.AddSingleton(probeFrameCommit ? FrameCommitProbe.CreateCatalog() :
    (string.IsNullOrWhiteSpace(predictionEvidenceRoot) ? ServerGameplayModuleCatalog.Default :
        MobaPredictionEvidence.CreateCatalog(predictionEvidenceRoot, predictionScenario, stateSyncTickEvidence: stateSyncTickEvidence))
        .WithMobaGm(builder.Configuration.GetValue("AbilityKit:Moba:Gm:Enabled", false)));
builder.Services.AddSingleton<ServerBattleWorldManager>(sp =>
    new ServerBattleWorldManager(
        sp.GetRequiredService<ILogger<ServerBattleWorldManager>>(),
        sp.GetRequiredService<ServerGameplayModuleCatalog>()));
builder.Services.AddShooterSmokeGateway(tcpPort);
if (kcpPort != 0)
{
    builder.Services.Configure<GatewayNetworking.KcpGatewayOptions>(options =>
    {
        options.Enabled = true;
        options.Port = kcpPort;
    });
    builder.Services.AddSingleton<GatewayNetworking.KcpGatewayHostedService>();
    builder.Services.AddHostedService(provider => provider.GetRequiredService<GatewayNetworking.KcpGatewayHostedService>());
}
builder.UseAbilityKitLocalOrleansSilo();

using var host = builder.Build();
using var transportCancellation = new CancellationTokenSource();
Task? transportTask = null;

try
{
    await host.StartAsync();
    if (probeFrameCommit)
    {
        await FrameCommitProbe.RunAsync(host.Services.GetRequiredService<Orleans.IClusterClient>());
        return;
    }

    if (probeSettledHistory)
    {
        await SettledHistoryProbe.RunAsync(host.Services.GetRequiredService<Orleans.IClusterClient>());
        return;
    }

    var transport = host.Services.GetRequiredService<GatewayNetworking.TcpTransportServer>();
    transportTask = transport.StartAsync(transportCancellation.Token);
    await WaitForTcpAsync(MobaSmokeConstants.HostAddress, tcpPort, TimeSpan.FromSeconds(10));
    if (kcpPort != 0)
    {
        using var listenTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var kcp = host.Services.GetRequiredService<GatewayNetworking.KcpGatewayHostedService>();
        while (kcp.BoundEndpoint == null) await Task.Delay(20, listenTimeout.Token);
    }

    if (hostOnly)
    {
        Console.WriteLine(
            $"MOBA_SMOKE_HOST_READY Host={MobaSmokeConstants.HostAddress} Port={tcpPort} " +
            $"MaxPlayers=1 MinPlayers=1 TimeoutSeconds={hostTimeoutSeconds}");
        await Task.Delay(TimeSpan.FromSeconds(hostTimeoutSeconds));
        Console.WriteLine("MOBA_SMOKE_HOST_TIMEOUT");
    }
    else
    {
        var cluster = host.Services.GetRequiredService<Orleans.IClusterClient>();
        var result = await RunScenarioAsync(MobaSmokeConstants.HostAddress, tcpPort, TimeSpan.FromSeconds(60), syncTemplateId, cluster,
            probeFixedBaseline: probeFixedBaseline, predictionEvidenceRoot: predictionEvidenceRoot, networkControl: networkControl, predictionSeconds: predictionSeconds, predictionSkills: predictionSkills, predictionPeerSkillSlot: predictionPeerSkillSlot, networkCondition: networkCondition, predictionScenario: predictionScenario, kcpPort: kcpPort);
        if (syncTemplateId == MobaSmokeConstants.DefaultSyncTemplateId)
        {
            var frames = cluster.GetGrain<IBattleFrameSyncGrain>(result.NumericRoomId.ToString());
            var metrics = await frames.GetMetricsAsync();
            Require(metrics.WorldId == result.WorldId, "Settlement metrics came from the wrong world.");
            Require(metrics.SettlementGeneration != Guid.Empty && metrics.CurrentFrame > 0 &&
                metrics.LastSettledFrame == metrics.CurrentFrame - 1,
                $"MOBA authority did not settle the continuous prefix: current={metrics.CurrentFrame}, settled={metrics.LastSettledFrame}.");
            Console.WriteLine($"MOBA_SMOKE_SETTLEMENT_METRICS CurrentFrame={metrics.CurrentFrame} " +
                $"RuntimeGeneration={metrics.SettlementGeneration} LastSettledFrame={metrics.LastSettledFrame?.ToString() ?? "none"}");
        }

        Console.WriteLine(
            $"MOBA_SMOKE_PASSED SyncTemplate={syncTemplateId} RoomId={result.RoomId} NumericRoomId={result.NumericRoomId} " +
            $"BattleId={result.BattleId} WorldId={result.WorldId} Phase={result.Phase} " +
            $"Players={result.PlayerCount} Revision={result.RoomRevision}");
    }
}
catch (Exception exception)
{
    Console.Error.WriteLine($"MOBA_SMOKE_FAILED {exception}");
    Environment.ExitCode = 1;
}
finally
{
    transportCancellation.Cancel();
    var transport = host.Services.GetService<GatewayNetworking.TcpTransportServer>();
    if (transport != null)
    {
        await transport.StopAsync();
    }

    if (transportTask != null)
    {
        try
        {
            await transportTask;
        }
        catch (OperationCanceledException)
        {
        }
    }

    await host.StopAsync();
}

static async Task<MobaSmokeResult> RunScenarioAsync(string host, int port, TimeSpan timeout, string syncTemplateId,
    Orleans.IClusterClient? cluster = null, bool probeFixedBaseline = false,
    string predictionEvidenceRoot = "", string networkControl = "", int predictionSeconds = 4, bool predictionSkills = false, int predictionPeerSkillSlot = 1,
    MobaSmokeNetworkOptions networkCondition = default, MobaPredictionScenario? predictionScenario = null, int kcpPort = 0,
    bool predictionRealFault = false, bool predictionRealDrift = false)
{
    using var timeoutCts = new CancellationTokenSource(timeout);
    if (predictionScenario != null)
        return await predictionScenario.RunRoomAsync(host, port, syncTemplateId, predictionEvidenceRoot, networkControl,
            networkCondition, predictionSeconds, timeoutCts.Token);
    using var owner = new MobaSmokeClient("owner", host, port, syncTemplateId, networkCondition);
    using var member = new MobaSmokeClient("member", host, port, syncTemplateId, networkCondition);

    await owner.LoginAsync(timeoutCts.Token);
    await member.LoginAsync(timeoutCts.Token);

    var created = await owner.CreateRoomAsync(timeoutCts.Token);
    Require(created.Success, $"CreateRoom failed: {created.Message}");
    Require(!string.IsNullOrWhiteSpace(created.RoomId), "CreateRoom returned an empty room id.");
    Require(created.NumericRoomId != 0, "CreateRoom returned a zero numeric room id.");

    var joined = await member.JoinRoomAsync(created.RoomId, timeoutCts.Token);
    Require(joined.Success, $"JoinRoom failed: {joined.Message}");
    Require(joined.NumericRoomId == created.NumericRoomId, "CreateRoom and JoinRoom numeric ids differ.");

    await owner.PickHeroAsync(created.RoomId, heroId: 1001, teamId: 1, spawnPointId: 101, timeoutCts.Token);
    await member.PickHeroAsync(created.RoomId, heroId: 1002, teamId: 2, spawnPointId: 201, timeoutCts.Token);
    await owner.SetReadyAsync(created.RoomId, timeoutCts.Token);
    var readySnapshot = await member.SetReadyAsync(created.RoomId, timeoutCts.Token);
    Require(readySnapshot.Snapshot.CanStart, "Room did not become startable after both players configured loadouts and readied.");

    var loading = await owner.BeginLoadingAsync(created.RoomId, timeoutCts.Token);
    Require(loading.Success && loading.Applied, $"BeginLoading failed: {loading.Message}");
    Require(loading.Snapshot.Phase == (int)RoomPhase.Loading, $"Expected Loading phase, actual={loading.Snapshot.Phase}.");
    Require(loading.Snapshot.LaunchGeneration > 0, "BeginLoading returned an invalid launch generation.");
    Require(loading.Snapshot.LaunchManifestVersion > 0, "BeginLoading returned an invalid manifest version.");
    Require(!string.IsNullOrWhiteSpace(loading.Snapshot.LaunchManifestHash), "BeginLoading returned an empty manifest hash.");

    await owner.ReportAssetsLoadedAsync(created.RoomId, loading.Snapshot, timeoutCts.Token);
    await member.ReportAssetsLoadedAsync(created.RoomId, loading.Snapshot, timeoutCts.Token);

    WireRoomSnapshotRes final = default;
    while (!timeoutCts.IsCancellationRequested)
    {
        final = await owner.GetSnapshotAsync(created.RoomId, timeoutCts.Token);
        Require(final.Success, $"GetSnapshot failed: {final.Message}");
        if (final.Snapshot.Phase == (int)RoomPhase.InBattle)
        {
            break;
        }

        await Task.Delay(100, timeoutCts.Token);
    }

    Require(final.Snapshot.Phase == (int)RoomPhase.InBattle, $"Room did not reach InBattle. Phase={final.Snapshot.Phase}, Reason={final.Snapshot.PhaseReason}");
    Require(final.NumericRoomId == created.NumericRoomId, "Final snapshot numeric room id changed.");
    Require(!string.IsNullOrWhiteSpace(final.Snapshot.BattleId), "InBattle snapshot returned an empty battle id.");
    Require(final.Snapshot.WorldId != 0, "InBattle snapshot returned a zero world id.");
    Require(final.Snapshot.Players?.Count == 2, $"Expected two players, actual={final.Snapshot.Players?.Count ?? 0}.");

    var ownerPlayerId = ResolvePlayerId(final.Snapshot, heroId: 1001);
    var memberPlayerId = ResolvePlayerId(final.Snapshot, heroId: 1002);
    var battlePort = kcpPort == 0 ? port : kcpPort;
    using var ownerBattle = new MobaSmokeClient("owner-battle", host, battlePort, syncTemplateId, networkCondition, useKcp: kcpPort != 0);
    using var memberBattle = new MobaSmokeClient("member-battle", host, battlePort, syncTemplateId, networkCondition, useKcp: kcpPort != 0);
    await ownerBattle.BindSessionAsync(owner.SessionToken, timeoutCts.Token);
    await memberBattle.BindSessionAsync(member.SessionToken, timeoutCts.Token);

    if (string.Equals(syncTemplateId, MobaSmokeConstants.SettledSyncTemplateId, StringComparison.OrdinalIgnoreCase))
    {
        var token = timeoutCts.Token;
        var worldId = final.Snapshot.WorldId;
        var battleId = final.Snapshot.BattleId;
        var roomId = created.NumericRoomId;
        var oldInput = new MobaFrameWire.WireSubmitFrameInputReq(roomId, worldId, ownerPlayerId, 0,
            MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(1f, 0f));
        await ExpectVersionRejection(() => ownerBattle.SubscribeFrameSyncAsync(battleId, created.RoomId, worldId, token));
        await ExpectVersionRejection(() => ownerBattle.SubmitFrameInputAsync(created.RoomId, battleId, worldId, ownerPlayerId,
            oldInput.Frame, oldInput.InputOpCode, oldInput.InputPayload, token));
        await ExpectVersionRejection(() => ownerBattle.SubmitSettledInputAsync(oldInput, token));
        var ownerBinding = await ownerBattle.SubscribeSettledAsync(roomId, worldId, battleId, false, token);
        var memberBinding = await memberBattle.SubscribeSettledAsync(roomId, worldId, battleId, false, token);
        Require(ownerBinding.Identity.Equals(memberBinding.Identity), "V2 clients bound different runtime identities.");
        var ownerStart = await ownerBattle.ReadSettledAfterAsync(ownerBinding.LastSettledFrame, token);
        var memberStart = await memberBattle.ReadSettledAfterAsync(memberBinding.LastSettledFrame, token);
        var inputFrame = Math.Max(ownerStart.Frame, memberStart.Frame) + 30;
        var input = new MobaFrameWire.WireSubmitFrameInputReq(roomId, worldId, ownerPlayerId, inputFrame,
            oldInput.InputOpCode, oldInput.InputPayload);
        Require((await ownerBattle.SubmitSettledInputAsync(input, token)).Accepted, "V2-bound input did not enter the frame queue.");
        var ownerRecord = await ownerBattle.ReadSettledAfterAsync(inputFrame - 1, token);
        var memberRecord = await memberBattle.ReadSettledAfterAsync(inputFrame - 1, token);
        RequireMatchingSettlement(inputFrame, ownerRecord, memberRecord);
        if (!ownerRecord.Commands.Any(command => command.Disposition == (byte)MobaFrameInputDisposition.Executed &&
            command.PlayerId == ownerPlayerId && command.ExecutedPayload.AsSpan().SequenceEqual(input.InputPayload)))
        {
            throw new InvalidOperationException(
                $"帧同步移动输入未按预期执行：目标帧={inputFrame}，玩家={ownerPlayerId}，操作码={input.InputOpCode}，" +
                $"预期载荷字节数={input.InputPayload.Length}，结算命令=[{DescribeSettledCommands(ownerRecord)}]。");
        }

        using var reconnected = new MobaSmokeClient("v2-reconnect", host, battlePort, syncTemplateId, networkCondition, useKcp: kcpPort != 0);
        await reconnected.BindSessionAsync(owner.SessionToken, token);
        await ExpectVersionRejection(() => reconnected.SubmitSettledInputAsync(oldInput, token));
        var rebound = await reconnected.SubscribeSettledAsync(roomId, worldId, battleId, false, token);
        Require(ownerBinding.Identity.Equals(rebound.Identity), "Reconnect changed the V2 identity.");
        using var receiver = new MobaSettledFrameReceiver(rebound);
        receiver.Receive(ownerRecord);
        Require(!receiver.TryGet(inputFrame, out _), "Receiver exposed gameplay before the frame zero checkpoint.");
        var cold = await reconnected.CatchUpSettledAsync(rebound.Identity, -1, inputFrame, token);
        receiver.ReceiveCatchUp(cold, -1, inputFrame);
        Require(receiver.HasCheckpoint && cold.Frames.Length == inputFrame + 1 &&
            MemoryPackSerializer.Serialize(cold.Frames[^1]).AsSpan().SequenceEqual(MemoryPackSerializer.Serialize(ownerRecord)),
            "V2 cold history did not include frame zero and the same live record.");
        var shortHistory = await memberBattle.CatchUpSettledAsync(memberBinding.Identity, inputFrame - 1, inputFrame, token);
        receiver.ReceiveCatchUp(shortHistory, inputFrame - 1, inputFrame);
        for (var frame = 1; frame <= inputFrame; frame++)
            Require(receiver.TryConsume(frame, out _), $"Missing V2 cold replay input frame {frame}.");

        using var spectator = new MobaSmokeClient("v2-spectator", host, port, syncTemplateId, networkCondition);
        await spectator.LoginAsync(token);
        var spectatorBinding = await spectator.SubscribeSettledAsync(roomId, worldId, battleId, true, token);
        var spectatorHistory = await spectator.CatchUpSettledAsync(spectatorBinding.Identity, inputFrame - 1, inputFrame, token);
        Require(spectatorHistory.Frames.Length == 1 && MemoryPackSerializer.Serialize(spectatorHistory.Frames[0]).AsSpan()
            .SequenceEqual(MemoryPackSerializer.Serialize(ownerRecord)), "Spectator did not receive the same settlement.");

        var rejectionFrame = spectatorBinding.LastSettledFrame + 60;
        const int rejectedKey = 37;
        var invalidIdentity = new SkillInputEvent(1, SkillInputPhase.Press, predictionKey: rejectedKey,
            targetFrame: rejectionFrame, inputSequence: 1, entityVersion: int.MaxValue);
        var rejectedInput = new MobaFrameWire.WireSubmitFrameInputReq(roomId, worldId, ownerPlayerId,
            rejectionFrame, MobaOpCodes.Input.SkillInput, SkillInputCodec.Serialize(in invalidIdentity));
        Require((await ownerBattle.SubmitSettledInputAsync(rejectedInput, token)).Accepted,
            "Rejection probe did not enter the frame queue.");
        var ownerRejection = await ownerBattle.ReadSettledAfterAsync(rejectionFrame - 1, token);
        var memberRejection = await memberBattle.ReadSettledAfterAsync(rejectionFrame - 1, token);
        RequireMatchingSettlement(rejectionFrame, ownerRejection, memberRejection);
        Require(ownerRejection.Commands.Any(command => command.Disposition == (byte)MobaFrameInputDisposition.Rejected &&
                command.PlayerId == ownerPlayerId && command.OpCode == MobaOpCodes.Input.SkillInput &&
                command.ExecutedPayload.Length == 0) &&
            ownerRejection.Decisions.Any(decision => decision.PredictionKey == rejectedKey && !decision.Accepted &&
                decision.AuthoritativeFrame == rejectionFrame && decision.Reason == (int)MobaActionAckReason.EntityVersionChanged),
            $"帧同步缺少预期的权威拒绝：目标帧={rejectionFrame}，玩家={ownerPlayerId}，预测键={rejectedKey}。");
        Console.WriteLine($"MOBA_SETTLED_REJECTION_TCP_PASSED Frame={rejectionFrame} Key={rejectedKey}");

        if (!string.IsNullOrWhiteSpace(predictionEvidenceRoot))
        {
            // 使用新连接取得完整实时前缀；先前 smoke 消费过的队列不能当作预测输入源。
            using var prediction = new MobaSmokeClient("prediction", host, port, syncTemplateId, networkCondition);
            await prediction.BindSessionAsync(owner.SessionToken, token);
            var binding = await prediction.SubscribeSettledAsync(roomId, worldId, battleId, false, token);
            try
            {
                await MobaPredictionProbe.RunAsync(prediction, memberBattle, memberPlayerId, final.Snapshot, binding, ownerPlayerId, predictionEvidenceRoot, networkControl, predictionSeconds, predictionSkills, predictionPeerSkillSlot, token, realFault: predictionRealFault, realDrift: predictionRealDrift);
            }
            finally
            {
                prediction.ExportNetworkEvidence(Path.Combine(predictionEvidenceRoot, "network-evidence.json"));
                memberBattle.ExportNetworkEvidence(Path.Combine(predictionEvidenceRoot, "peer-network-evidence.json"));
            }
            WriteNetworkStats("prediction-battle", prediction.NetworkStats);
        }

        Console.WriteLine($"MOBA_SETTLED_V2_TCP_PASSED Frame={inputFrame} ColdFrames={cold.Frames.Length} Generation={rebound.Identity.RuntimeGeneration}");
        WriteNetworkStats("owner", owner.NetworkStats);
        WriteNetworkStats("member", member.NetworkStats);
        return new MobaSmokeResult(created.RoomId, roomId, battleId, worldId, final.Snapshot.Phase,
            final.Snapshot.Players?.Count ?? 0, final.Snapshot.RoomRevision);
    }

    if (probeFixedBaseline)
    {
        var token = timeoutCts.Token;
        var fixedBattleId = final.Snapshot.BattleId;
        var fixedWorldId = final.Snapshot.WorldId;
        await ownerBattle.SubscribeStateSyncAsync(fixedBattleId, created.RoomId, token, fixedBaseline: true);
        await memberBattle.SubscribeStateSyncAsync(fixedBattleId, created.RoomId, token, fixedBaseline: true);
        var memberFull = await memberBattle.ReadSnapshotAsync(snapshot => snapshot.IsFullSnapshot, token);
        var initial = ReadFixedBaselineIdentity(memberFull);
        var ownerFull = await ownerBattle.ReadSnapshotAsync(snapshot => snapshot.IsFullSnapshot &&
            ReadFixedBaselineIdentity(snapshot) == initial, token);
        Require(ownerFull.Frame == memberFull.Frame && ownerFull.WorldId == fixedWorldId &&
            (memberFull.Actors?.Count ?? 0) >= 2 && ownerFull.Payload!.AsSpan().SequenceEqual(memberFull.Payload),
            "Fixed baseline subscribers did not receive the same complete projection.");

        var omitted = await memberBattle.ReadSnapshotAsync(snapshot => !snapshot.IsFullSnapshot, token);
        var skipped = ReadFixedBaselineIdentity(omitted);
        var afterSkip = await memberBattle.ReadSnapshotAsync(snapshot => !snapshot.IsFullSnapshot &&
            ReadFixedBaselineIdentity(snapshot).BaseId == skipped.BaseId, token);
        var next = ReadFixedBaselineIdentity(afterSkip);
        Require(next.Id > skipped.Id && next.BaseId == initial.Id && next.Generation == initial.Generation,
            "Skipping a TCP delta broke the reference to the shared full snapshot.");

        var requested = await ownerBattle.RequestFullStateSyncAsync(fixedBattleId, created.RoomId, fixedWorldId, ownerFull.Frame, token);
        Require(requested.Accepted, "Fixed baseline refresh request was not accepted.");
        var rotated = await ownerBattle.ReadSnapshotAsync(snapshot => snapshot.IsFullSnapshot &&
            ReadFixedBaselineIdentity(snapshot).Id > next.Id, token);
        var rotation = ReadFixedBaselineIdentity(rotated);
        var peerRotation = await memberBattle.ReadSnapshotAsync(snapshot => snapshot.IsFullSnapshot &&
            ReadFixedBaselineIdentity(snapshot) == rotation, token);
        Require(rotated.Frame == peerRotation.Frame && rotated.EventEpoch == peerRotation.EventEpoch &&
            rotated.EventWatermark == peerRotation.EventWatermark, "Shared refresh did not preserve the event baseline.");

        await ownerBattle.SubscribeStateSyncAsync(fixedBattleId, created.RoomId, token);
        var legacy = await ownerBattle.ReadSnapshotAsync(snapshot => snapshot.IsFullSnapshot &&
            snapshot.SchemaVersion < FixedBaselineStateSyncProtocol.SchemaVersion, token);
        var stillFixed = await memberBattle.ReadSnapshotAsync(snapshot => !snapshot.IsFullSnapshot, token);
        Require(legacy.WorldId == fixedWorldId && ReadFixedBaselineIdentity(stillFixed).Generation == initial.Generation,
            "Legacy and fixed baseline subscribers could not coexist.");
        Console.WriteLine($"MOBA_FIXED_BASELINE_TCP_PASSED Base={initial.Id} Skipped={skipped.Id} Next={next.Id} Rotation={rotation.Id} LegacySchema={legacy.SchemaVersion}");
        WriteNetworkStats("owner", owner.NetworkStats);
        WriteNetworkStats("member", member.NetworkStats);
        return new MobaSmokeResult(created.RoomId, final.NumericRoomId, fixedBattleId, fixedWorldId, final.Snapshot.Phase,
            final.Snapshot.Players?.Count ?? 0, final.Snapshot.RoomRevision);
    }

    /*
     * 将两个战斗客户端订阅到 StateSync，以接收角色快照。必须在战斗连接上调用；网关将订阅绑定到 context.ConnectionId，并按 accountId 索引推送。
     */
    await ownerBattle.SubscribeStateSyncAsync(final.Snapshot.BattleId, created.RoomId, timeoutCts.Token);
    await memberBattle.SubscribeStateSyncAsync(final.Snapshot.BattleId, created.RoomId, timeoutCts.Token);

    var ownerBaseline = await ownerBattle.WaitForCharacterAsync(
        teamId: 1,
        modelId: 1001,
        _ => true,
        timeoutCts.Token);
    var memberBaseline = await memberBattle.WaitForCharacterAsync(
        teamId: 1,
        modelId: 1001,
        actor => actor.ActorId == ownerBaseline.ActorId,
        timeoutCts.Token);
    Require(
        MathF.Abs(ownerBaseline.X - memberBaseline.X) < 0.001f &&
        MathF.Abs(ownerBaseline.Z - memberBaseline.Z) < 0.001f,
        "Battle clients did not observe the same owner baseline position.");

    var movePayload = MobaMoveCodec.Serialize(1f, 0f);
    var ownerSubmit = await ownerBattle.SubmitBattleInputAsync(
        final.Snapshot.BattleId,
        final.Snapshot.WorldId,
        ownerPlayerId,
        frame: 0,
        inputOpCode: MobaOpCodes.Input.Move,
        movePayload,
        timeoutCts.Token);
    Require(
        ownerSubmit.Success && !ownerSubmit.ShouldResync,
        $"Owner authoritative move input rejected. Status={ownerSubmit.Status} " +
        $"AcceptedFrame={ownerSubmit.AcceptedFrame} CurrentFrame={ownerSubmit.CurrentFrame} " +
        $"Message={ownerSubmit.Message}.");

    const float movementEpsilonSquared = 0.0001f;
    var ownerMovedSnapshot = await ownerBattle.ReadSnapshotAsync(HasMovedOwner, timeoutCts.Token);
    var memberMovedSnapshot = await memberBattle.ReadSnapshotAsync(HasMovedOwner, timeoutCts.Token);
    /*
     * 两条连接的独立延迟会使“各自最先看到的移动”来自不同帧。
     * 合并两条递增快照流，只比较同一权威帧，避免把正常运动误报为不同步。
     */
    while (ownerMovedSnapshot.Frame != memberMovedSnapshot.Frame)
    {
        if (ownerMovedSnapshot.Frame < memberMovedSnapshot.Frame)
            ownerMovedSnapshot = await ownerBattle.ReadSnapshotAsync(snapshot => snapshot.Frame >= memberMovedSnapshot.Frame && HasMovedOwner(snapshot), timeoutCts.Token);
        else
            memberMovedSnapshot = await memberBattle.ReadSnapshotAsync(snapshot => snapshot.Frame >= ownerMovedSnapshot.Frame && HasMovedOwner(snapshot), timeoutCts.Token);
    }
    var ownerMoved = ownerMovedSnapshot.Actors!.Single(actor => actor.ActorId == ownerBaseline.ActorId);
    var memberObservedMove = memberMovedSnapshot.Actors!.Single(actor => actor.ActorId == ownerBaseline.ActorId);
    Console.WriteLine($"MOBA_STATESYNC_MOVEMENT_FRAME_MATCHED Frame={ownerMovedSnapshot.Frame}");

    bool HasMovedOwner(WireStateSyncSnapshotPush snapshot) => snapshot.Actors?.Any(actor =>
        actor.ActorId == ownerBaseline.ActorId && PositionDistanceSquared(actor, ownerBaseline) > movementEpsilonSquared) == true;

    Require(ownerMoved.ActorId == ownerBaseline.ActorId,
        "Owner movement changed the authoritative actor identity.");
    Require(memberObservedMove.ActorId == ownerBaseline.ActorId,
        "Member observed movement for an unexpected actor identity.");
    Require(
        MathF.Abs(ownerMoved.X - memberObservedMove.X) < 0.001f &&
        MathF.Abs(ownerMoved.Z - memberObservedMove.Z) < 0.001f,
        "Battle clients did not converge on the same authoritative moved position.");
    Require(ownerBattle.MaxActorCount >= 2 && memberBattle.MaxActorCount >= 2,
        $"StateSync did not expose both heroes. OwnerActors={ownerBattle.MaxActorCount}, " +
        $"MemberActors={memberBattle.MaxActorCount}.");

    Console.WriteLine(
        $"MOBA_SMOKE_AUTHORITATIVE_INPUT_VERIFIED AcceptedFrame={ownerSubmit.AcceptedFrame} " +
        $"CurrentFrame={ownerSubmit.CurrentFrame} ActorId={ownerMoved.ActorId} " +
        $"From=({ownerBaseline.X:F3},{ownerBaseline.Z:F3}) " +
        $"To=({ownerMoved.X:F3},{ownerMoved.Z:F3}) " +
        $"OwnerPushes={ownerBattle.StateSyncPushCount} MemberPushes={memberBattle.StateSyncPushCount}");

    var recoveryBaseline = ownerBattle.CaptureRecoveryBaseline();
    var recoveryResponse = await ownerBattle.RequestFullStateSyncAsync(
        final.Snapshot.BattleId,
        created.RoomId,
        final.Snapshot.WorldId,
        recoveryBaseline.Frame,
        timeoutCts.Token);
    Require(
        recoveryResponse.Success && recoveryResponse.Accepted,
        $"Full StateSync recovery request was rejected: {recoveryResponse.Message}");

    var recovered = await ownerBattle.WaitForFullSnapshotAfterAsync(
        recoveryBaseline.FullSnapshotCount,
        timeoutCts.Token);
    Require(recovered.WorldId == final.Snapshot.WorldId,
        $"Recovered full snapshot world changed. Expected={final.Snapshot.WorldId}, Actual={recovered.WorldId}.");
    Require(recovered.SchemaVersion > 0,
        $"Recovered full snapshot has invalid schema version {recovered.SchemaVersion}.");
    Require(recovered.ActorCount >= 2,
        $"Recovered full snapshot omitted battle actors. ActorCount={recovered.ActorCount}.");
    Require(!string.IsNullOrWhiteSpace(recovered.EventEpoch),
        "Recovered full snapshot returned an empty reliable-event epoch.");
    Require(recovered.EventWatermark >= 0,
        $"Recovered full snapshot returned an invalid event watermark {recovered.EventWatermark}.");

    var ack = await ownerBattle.AcknowledgeReliableBattleEventsAsync(
        final.Snapshot.BattleId,
        created.RoomId,
        recovered.EventEpoch,
        recovered.EventWatermark,
        timeoutCts.Token);
    Require(ack.Success,
        $"Reliable battle event ACK failed: {ack.Message}");
    Require(ack.AcceptedAckSequence == recovered.EventWatermark,
        $"Reliable battle event ACK mismatch. Requested={recovered.EventWatermark}, " +
        $"Accepted={ack.AcceptedAckSequence}.");

    Console.WriteLine(
        $"MOBA_SMOKE_RECOVERY_VERIFIED Frame={recovered.Frame} WorldId={recovered.WorldId} " +
        $"SchemaVersion={recovered.SchemaVersion} Actors={recovered.ActorCount} " +
        $"EventEpoch={recovered.EventEpoch} EventAck={ack.AcceptedAckSequence} " +
        $"FullSnapshots={recovered.FullSnapshotCount}");

    WriteNetworkStats("owner", owner.NetworkStats);
    WriteNetworkStats("member", member.NetworkStats);

    return new MobaSmokeResult(
        created.RoomId,
        final.NumericRoomId,
        final.Snapshot.BattleId,
        final.Snapshot.WorldId,
        final.Snapshot.Phase,
        final.Snapshot.Players?.Count ?? 0,
        final.Snapshot.RoomRevision);
}

static void WriteNetworkStats(string client, NetworkConditioningStats stats)
{
    Console.WriteLine($"MOBA_SMOKE_NETWORK Client={client} " +
        $"Inbound={stats.InboundReceived}/{stats.InboundDelivered}/{stats.InboundDropped} " +
        $"Outbound={stats.OutboundReceived}/{stats.OutboundDelivered}/{stats.OutboundDropped} " +
        $"Pending={stats.PendingCount}");
}

static float PositionDistanceSquared(
    WireStateSyncActorSnapshot current,
    WireStateSyncActorSnapshot baseline)
{
    var dx = current.X - baseline.X;
    var dz = current.Z - baseline.Z;
    return dx * dx + dz * dz;
}

static uint ResolvePlayerId(WireRoomSnapshot snapshot, int heroId)
{
    var player = snapshot.Players?.SingleOrDefault(candidate => candidate.HeroId == heroId) ?? default;
    Require(player.PlayerId != 0, $"Could not resolve player id for hero {heroId}.");
    return player.PlayerId;
}

static (Guid Generation, long Id, long BaseId) ReadFixedBaselineIdentity(WireStateSyncSnapshotPush snapshot)
{
    if (snapshot.SchemaVersion != FixedBaselineStateSyncProtocol.SchemaVersion ||
        !FixedBaselineStateSyncProtocol.TryDecode(snapshot.Payload, out var generation, out var snapshotId,
            out var baseId, out _, out _))
        throw new InvalidOperationException($"Expected a valid fixed baseline envelope at frame {snapshot.Frame}.");
    return (generation, snapshotId, baseId);
}

static async Task ExpectVersionRejection(Func<Task> request)
{
    try { await request(); }
    catch (InvalidOperationException exception) when (exception.Message.Contains("statusCode=426", StringComparison.Ordinal)) { return; }
    throw new InvalidOperationException("Legacy or unbound TCP request did not receive V2 version rejection.");
}

static async Task WaitForTcpAsync(string host, int port, TimeSpan timeout)
{
    using var timeoutCts = new CancellationTokenSource(timeout);
    while (!timeoutCts.IsCancellationRequested)
    {
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            await client.ConnectAsync(host, port, timeoutCts.Token);
            return;
        }
        catch when (!timeoutCts.IsCancellationRequested)
        {
            await Task.Delay(50, timeoutCts.Token);
        }
    }

    throw new TimeoutException($"TCP Gateway did not listen on {host}:{port} in time.");
}

static string ParseStringArgument(
    string[] arguments,
    string name,
    string fallback)
{
    for (var i = 0; i + 1 < arguments.Length; i++)
    {
        if (string.Equals(arguments[i], name, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(arguments[i + 1]))
        {
            return arguments[i + 1];
        }
    }

    return fallback;
}

static bool HasArgument(string[] arguments, string name)
{
    return arguments.Any(argument =>
        string.Equals(argument, name, StringComparison.OrdinalIgnoreCase));
}

static string LocalReportPath(string path)
{
    var root = new DirectoryInfo(AppContext.BaseDirectory);
    while (root != null && !File.Exists(Path.Combine(root.FullName, "tools", "check_repo_structure.py"))) root = root.Parent;
    if (root == null) throw new InvalidOperationException("Cannot locate repository local/Logs directory.");
    var logs = Path.GetFullPath(Path.Combine(root.FullName, "local", "Logs")) + Path.DirectorySeparatorChar;
    var result = Path.GetFullPath(path);
    if (!result.StartsWith(logs, StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException("Prediction evidence and network control files must stay under repository local/Logs/.");
    return result;
}

static int ParseIntArgument(
    string[] arguments,
    string name,
    int fallback,
    int minimum,
    int maximum)
{
    for (var i = 0; i < arguments.Length; i++)
    {
        if (string.Equals(arguments[i], name, StringComparison.OrdinalIgnoreCase))
        {
            if (i + 1 >= arguments.Length || !int.TryParse(arguments[i + 1], out var value) || value < minimum || value > maximum)
                throw new ArgumentException($"{name} requires an integer within {minimum}..{maximum}.");
            return value;
        }
    }

    return fallback;
}

static void RequireMatchingSettlement(int expectedFrame, WireSettledFrame owner, WireSettledFrame member)
{
    Require(owner.Frame == expectedFrame && member.Frame == expectedFrame,
        $"帧同步未收到目标结算帧：目标帧={expectedFrame}，房主实际帧={owner.Frame}，成员实际帧={member.Frame}。");
    if (!MemoryPackSerializer.Serialize(owner).AsSpan().SequenceEqual(MemoryPackSerializer.Serialize(member)))
    {
        throw new InvalidOperationException(
            $"帧同步双端结算内容不一致：目标帧={expectedFrame}，" +
            $"房主命令=[{DescribeSettledCommands(owner)}]，成员命令=[{DescribeSettledCommands(member)}]。");
    }
}

static string DescribeSettledCommands(WireSettledFrame record) => string.Join("；", record.Commands.Select(command =>
    $"序号={command.Ordinal}，玩家={command.PlayerId}，操作码={command.OpCode}，" +
    $"处置码={command.Disposition}，载荷字节数={command.ExecutedPayload?.Length ?? 0}"));

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

internal sealed class MobaSmokeClient : IDisposable
{
    private readonly MobaSmokeConnection _network;
    private readonly AbilityKit.Network.Abstractions.IConnection _connection;
    private readonly RequestClient _requests;
    private readonly Channel<WireStateSyncSnapshotPush> _snapshots = Channel.CreateUnbounded<WireStateSyncSnapshotPush>();
    private readonly Channel<WireSettledFrame> _settledFrames = Channel.CreateUnbounded<WireSettledFrame>();
    private int _latestSettledFrame = -1;
    internal int LatestSettledFrame => Volatile.Read(ref _latestSettledFrame);
    private string _sessionToken = string.Empty;
    private string _syncTemplateId = string.Empty;
    private long _nextCommandSequence;
    internal long LastCommandSequence => Interlocked.Read(ref _nextCommandSequence);
    internal async Task<(double Rtt, double Received)> SamplePredictionRoundTripAsync(CancellationToken token)
    {
        var sent = System.Diagnostics.Stopwatch.GetTimestamp();
        var request = new AbilityKit.Protocol.Moba.GatewayTimeSync.WireTimeSyncReq(sent);
        var bytes = AbilityKit.Protocol.Moba.GatewayTimeSync.WireTimeSyncBinary.Serialize(in request);
        var response = await _network.SendAsync(_requests, AbilityKit.Protocol.Moba.GatewayTimeSync.OpCodes.TimeSync, bytes, token);
        var received = System.Diagnostics.Stopwatch.GetTimestamp();
        var value = AbilityKit.Protocol.Moba.GatewayTimeSync.WireTimeSyncBinary.DeserializeTimeSyncRes(response);
        if (value.ClientSendTicks != sent) throw new InvalidOperationException("Time sample identity mismatch.");
        return ((double)(received - sent) / System.Diagnostics.Stopwatch.Frequency,
            (double)received / System.Diagnostics.Stopwatch.Frequency);
    }
    internal Guid StateInputGeneration { get; private set; }
    private ulong _stateWorldId;
    private uint _statePlayerId;

    /*
     * StateSync 诊断区分传输、解码及投影失败。
     */
    internal int StateSyncPushCount => Volatile.Read(ref _stateSyncPushCount);
    internal int LastStateSyncPushSize => Volatile.Read(ref _lastStateSyncPushSize);
    internal int MaxActorCount => Volatile.Read(ref _maxActorCount);
    internal NetworkConditioningStats NetworkStats => _network.Stats;
    private readonly object _recoveryGate = new();
    private int _stateSyncPushCount;
    private int _fullSnapshotPushCount;
    private int _decodedFullSnapshotPushCount;
    private int _deltaSnapshotPushCount;
    private int _decodeFailureCount;
    private int _lastStateSyncPushSize;
    private int _maxActorCount;
    private MobaSmokeRecoverySnapshot _lastFullSnapshot;
    private string _lastDecodeError = "none";
    private string _lastSnapshotSummary = "none";

    public string SessionToken => _sessionToken;

    public MobaSmokeClient(string name, string host, int port, string syncTemplateId,
        MobaSmokeNetworkOptions networkCondition = default, bool useKcp = false)
    {
        _syncTemplateId = syncTemplateId;
        _network = new MobaSmokeConnection(host, port, networkCondition, useKcp);
        _connection = _network.Connection;
        /*
         * TCP 网关为每份响应包装四字节状态信封。反序列化房间载荷前先解码信封，使错误响应正常呈现，避免被解释为默认 MemoryPack 值。
         */
        _requests = new RequestClient(
            _connection,
            TcpGatewayRequestResponseEnvelopeCodec.Instance);
        _connection.ServerPushReceived += OnServerPushReceived;
    }

    public async Task LoginAsync(CancellationToken cancellationToken)
    {
        var request = new WireRoomGuestLoginReq { GuestId = $"moba-smoke-{Guid.NewGuid():N}" };
        var response = await SendAsync<WireRoomGuestLoginReq, WireRoomGuestLoginRes>(RoomGatewayOpCodes.GuestLogin, request, cancellationToken);
        if (!response.Success || string.IsNullOrWhiteSpace(response.SessionToken))
        {
            throw new InvalidOperationException($"GuestLogin failed: {response.Message}");
        }

        _sessionToken = response.SessionToken;
    }

    public async Task BindSessionAsync(string sessionToken, CancellationToken cancellationToken)
    {
        var response = await SendAsync<WireRenewSessionReq, WireRenewSessionRes>(
            RoomGatewayOpCodes.RenewSession,
            new WireRenewSessionReq
            {
                SessionToken = sessionToken,
                ExtendSeconds = 300,
                RotateToken = false
            },
            cancellationToken);
        if (!response.Success || string.IsNullOrWhiteSpace(response.AccountId))
        {
            throw new InvalidOperationException($"RenewSession failed: {response.Message}");
        }

        _sessionToken = response.SessionToken;
    }

    public async Task SubscribeStateSyncAsync(string battleId, string roomId, CancellationToken cancellationToken,
        bool fixedBaseline = false)
    {
        var request = new RoomSubscribeStateSyncReq
        {
            SessionToken = _sessionToken,
            BattleId = battleId,
            RoomId = roomId ?? string.Empty,
            EventEpoch = string.Empty,
            LastEventAck = 0
        };
        var response = await SendAsync<RoomSubscribeStateSyncReq, RoomSubscribeStateSyncRes>(
            fixedBaseline ? RoomGatewayOpCodes.SubscribeFixedBaselineStateSync : RoomGatewayOpCodes.SubscribeStateSync,
            request,
            cancellationToken);
        if (!response.Success)
        {
            throw new InvalidOperationException($"SubscribeStateSync failed: {response.Message}");
        }
    }

    public Task<WireSettledSubscribeResponse> SubscribeSettledAsync(ulong roomId, ulong worldId, string battleId, bool spectator,
        CancellationToken token) => SendAsync<WireSettledSubscribeRequest, WireSettledSubscribeResponse>(SettledFrameProtocol.Subscribe,
        new WireSettledSubscribeRequest { Version = SettledFrameProtocol.Version, RoomId = roomId, WorldId = worldId, BattleId = battleId, Spectator = spectator }, token);

    public Task<WireSettledCatchUpResponse> CatchUpSettledAsync(WireSettledIdentity identity, int from, int to, CancellationToken token) =>
        SendAsync<WireSettledCatchUpRequest, WireSettledCatchUpResponse>(SettledFrameProtocol.CatchUp,
            new WireSettledCatchUpRequest { Identity = identity, FromFrameExclusive = from, ToFrameInclusive = to }, token);

    public async Task<MobaFrameWire.WireSubmitFrameInputRes> SubmitSettledInputAsync(MobaFrameWire.WireSubmitFrameInputReq input,
        CancellationToken token) => MobaFrameWire.WireCustomBinary.DeserializeSubmitFrameInputRes(
        await SendRawAsync(MobaFrameWire.OpCodes.SubmitFrameInput, MobaFrameWire.WireCustomBinary.Serialize(input), token));

    public async Task<ArraySegment<byte>> SendRawAsync(uint opCode, ArraySegment<byte> payload, CancellationToken token) =>
        await _network.SendAsync(_requests, opCode, payload, token);

    public async Task<WireSettledFrame> ReadSettledAfterAsync(int frame, CancellationToken token)
    {
        while (true)
        {
            var record = await _settledFrames.Reader.ReadAsync(token);
            if (record.Frame > frame) return record;
        }
    }

    internal async Task SubscribeMovementProofAsync(string battleId, string roomId, ulong worldId, uint playerId,
        Guid inputGeneration, CancellationToken token)
    {
        var response = await SendAsync<WireSubscribeScopedStateSyncReq, RoomSubscribeStateSyncRes>(
            RoomGatewayOpCodes.SubscribeStateSyncMovementProof, new WireSubscribeScopedStateSyncReq
            {
                Subscription = new RoomSubscribeStateSyncReq { SessionToken = _sessionToken, BattleId = battleId,
                    RoomId = roomId, EventEpoch = string.Empty },
                WorldId = worldId, PlayerId = playerId, InputGeneration = inputGeneration
            }, token);
        if (!response.Success) throw new InvalidOperationException("Movement subscription failed: " + response.Message);
        StateInputGeneration = inputGeneration;
        _stateWorldId = worldId;
        _statePlayerId = playerId;
    }

    internal AbilityKit.Game.Battle.Agent.GatewayStateSyncSnapshot MapSnapshot(in WireStateSyncSnapshotPush push)
    {
        if (push.SchemaVersion == WireStateSyncSkillRecoveryPayload.SchemaVersion)
        {
            var skill = WireStateSyncSkillRecoveryCodec.Decode(push.Payload);
            return AbilityKit.Demo.Moba.Share.GatewayStateSyncSnapshotMapper.MapScoped(in push, in skill,
                StateInputGeneration, _stateWorldId, _statePlayerId);
        }
        if (push.SchemaVersion == WireStateSyncCollisionMovementPayload.SchemaVersion)
        {
            var collision = WireStateSyncCollisionMovementCodec.Decode(push.Payload);
            return AbilityKit.Demo.Moba.Share.GatewayStateSyncSnapshotMapper.MapScoped(in push, in collision,
                StateInputGeneration, _stateWorldId, _statePlayerId);
        }
        if (push.SchemaVersion != WireStateSyncMovementPayload.SchemaVersion)
            return AbilityKit.Demo.Moba.Share.GatewayStateSyncSnapshotMapper.Map(in push);
        var scoped = WireRoomGatewayBinary.Deserialize<WireStateSyncMovementPayload>(new ArraySegment<byte>(push.Payload));
        return AbilityKit.Demo.Moba.Share.GatewayStateSyncSnapshotMapper.MapScoped(in push, in scoped,
            StateInputGeneration, _stateWorldId, _statePlayerId);
    }

    internal async Task SubscribeSkillRecoveryAsync(string battleId, string roomId, ulong worldId, uint playerId,
        Guid inputGeneration, CancellationToken token)
    {
        await NegotiateMobaCatalogAsync(token);
        var response = await SendAsync<WireSubscribeScopedStateSyncReq, RoomSubscribeStateSyncRes>(
            RoomGatewayOpCodes.SubscribeStateSyncSkillRecovery, new WireSubscribeScopedStateSyncReq
            {
                Subscription = new RoomSubscribeStateSyncReq { SessionToken = _sessionToken, BattleId = battleId,
                    RoomId = roomId, EventEpoch = string.Empty },
                WorldId = worldId, PlayerId = playerId, InputGeneration = inputGeneration
            }, token);
        if (!response.Success) throw new InvalidOperationException("Skill recovery subscription failed: " + response.Message);
        StateInputGeneration = inputGeneration;
        _stateWorldId = worldId;
        _statePlayerId = playerId;
    }

    private async Task NegotiateMobaCatalogAsync(CancellationToken token)
    {
        var local = AbilityKit.Protocol.Generated.BuiltInProtocolCatalogs.All;
        var bytes = AbilityKit.Protocol.Catalog.ProtocolCatalogAdvertisementCodec.Encode(
            AbilityKit.Protocol.Catalog.ProtocolCatalogAdvertisement.FromCatalogs(local));
        var response = await _network.SendAsync(_requests, 1, new ArraySegment<byte>(bytes), token);
        if (!AbilityKit.Protocol.Catalog.ProtocolCatalogAdvertisementCodec.TryDecode(response, out var remote, out var error) ||
            !AbilityKit.Protocol.Generated.BuiltInProtocolCatalogs.CreateRegistry().TryNegotiateAdvertisement(remote!, out var result) ||
            !result!.Catalogs.TryGetValue("abilitykit.moba.battle", out var moba) ||
            !moba.SelectedSchemaVersions.TryGetValue("skill-recovery-execution-movement.push", out var selected) || selected != 4)
            throw new InvalidOperationException("Moba v4 catalog negotiation failed: " + error);
    }

    internal async Task<WireSubmitBattleInputRes> SubmitStateBatchAsync(string battleId, string roomId, ulong worldId,
        uint playerId, int actorId, int entityVersion, int tick, AbilityKit.Protocol.Moba.MobaStateSyncBatchCommand[] commands,
        CancellationToken token, bool retry = false)
    {
        var value = new AbilityKit.Protocol.Moba.MobaStateSyncInputBatchRequest {
            SessionToken = _sessionToken, BattleId = battleId, RoomId = roomId, WorldId = worldId, PlayerId = playerId,
            InputGeneration = StateInputGeneration, ActorId = actorId, EntityVersion = entityVersion, RequestedTick = tick,
            Commands = commands
        };
        var bytes = AbilityKit.Protocol.Moba.MobaStateSyncInputBatchCodec.Encode(in value);
        if (!retry && Interlocked.Add(ref _nextCommandSequence, commands.Length) != commands[^1].Sequence)
            throw new InvalidOperationException("Batch input sequence allocation diverged.");
        var response = await _network.SendAsync(_requests, AbilityKit.Protocol.Moba.MobaStateSyncInputBatchCodec.OpCode,
            new ArraySegment<byte>(bytes), token);
        var result = MemoryPack.MemoryPackSerializer.Deserialize<AbilityKit.Protocol.Moba.MobaStateSyncInputBatchResponse>(response);
        return new WireSubmitBattleInputRes { Success = result.Admitted, AcceptedFrame = result.AdmissionTick,
            CurrentFrame = result.ServerTick, Status = result.Status, Message = result.Status };
    }

    internal Task<WireSubmitBattleInputRes> SubmitScopedInputAsync(string battleId, ulong worldId, uint playerId,
        Guid inputGeneration, ulong sequence, int frame, int opCode, byte[] payload, CancellationToken token) =>
        SendAsync<WireSubmitScopedStateSyncInputReq, WireSubmitBattleInputRes>(RoomGatewayOpCodes.SubmitScopedStateSyncInput,
            new WireSubmitScopedStateSyncInputReq
            {
                InputGeneration = inputGeneration,
                Input = new WireSubmitBattleInputReq { SessionToken = _sessionToken, BattleId = battleId, WorldId = worldId,
                    PlayerId = playerId, Frame = frame, InputOpCode = opCode, Payload = payload, CommandSequence = sequence }
            }, token);

    internal bool TryReadSnapshot(out WireStateSyncSnapshotPush snapshot) => _snapshots.Reader.TryRead(out snapshot);

    internal bool TryReadSettled(out WireSettledFrame frame) => _settledFrames.Reader.TryRead(out frame);
    internal void ExportNetworkEvidence(string path) => _network.ExportEvidence(path);

    internal void PollNetworkControl(string? path, ref string revision)
    {
        _network.ThrowIfFaulted();
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        MobaSmokeNetworkControl? control;
        try { control = System.Text.Json.JsonSerializer.Deserialize<MobaSmokeNetworkControl>(File.ReadAllText(path)); }
        catch (IOException) { return; }
        catch (System.Text.Json.JsonException) { return; }
        if (control == null || (int.TryParse(revision, out var applied) && control.Revision <= applied)) return;
        if (control.Revision <= 0 || control.SendLatencyMs is < 0 or > 60000 || control.ReceiveLatencyMs is < 0 or > 60000 || control.JitterMs is < 0 or > 60000)
            throw new ArgumentException("Network control requires a positive revision and latency/jitter within 0..60000 ms.");
        _network.ApplyNetworkCondition(new MobaSmokeNetworkOptions(control.ReceiveLatencyMs, control.JitterMs, control.SendLatencyMs, control.Seed));
        revision = control.Revision.ToString();
        File.WriteAllText(path + ".applied.json", System.Text.Json.JsonSerializer.Serialize(control));
        Console.WriteLine("MOBA_NETWORK_CONTROL_APPLIED " + System.Text.Json.JsonSerializer.Serialize(control));
    }

    public async Task SubscribeFrameSyncAsync(string battleId, string roomId, ulong worldId, CancellationToken cancellationToken)
    {
        var response = await SendAsync<WireRoomSubscribeFrameSyncReq, WireRoomSubscribeFrameSyncRes>(
            RoomGatewayOpCodes.SubscribeFrameSync,
            new WireRoomSubscribeFrameSyncReq
            {
                SessionToken = _sessionToken,
                RoomId = roomId,
                BattleId = battleId,
                WorldId = worldId
            },
            cancellationToken);
        if (!response.Success)
            throw new InvalidOperationException($"SubscribeFrameSync failed: {response.Message}");
    }

    public Task<WireRoomSubmitFrameInputRes> SubmitFrameInputAsync(
        string roomId, string battleId, ulong worldId, uint playerId, int frame,
        int inputOpCode, byte[] payload, CancellationToken cancellationToken) =>
        SendAsync<WireRoomSubmitFrameInputReq, WireRoomSubmitFrameInputRes>(
            RoomGatewayOpCodes.SubmitFrameInput,
            new WireRoomSubmitFrameInputReq
            {
                SessionToken = _sessionToken,
                RoomId = roomId,
                BattleId = battleId,
                WorldId = worldId,
                PlayerId = playerId,
                Frame = frame,
                InputOpCode = inputOpCode,
                Payload = payload ?? Array.Empty<byte>()
            },
            cancellationToken);

    public MobaSmokeRecoverySnapshot CaptureRecoveryBaseline()
    {
        lock (_recoveryGate)
        {
            return _lastFullSnapshot with
            {
                FullSnapshotCount = Volatile.Read(ref _decodedFullSnapshotPushCount)
            };
        }
    }

    public Task<WireRequestFullStateSyncRes> RequestFullStateSyncAsync(
        string battleId,
        string roomId,
        ulong worldId,
        int lastAuthoritativeFrame,
        CancellationToken cancellationToken)
    {
        return SendAsync<WireRequestFullStateSyncReq, WireRequestFullStateSyncRes>(
            RoomGatewayOpCodes.RequestFullStateSync,
            new WireRequestFullStateSyncReq
            {
                SessionToken = _sessionToken,
                BattleId = battleId,
                RoomId = roomId,
                WorldId = worldId,
                ClientFrame = lastAuthoritativeFrame,
                LastAuthoritativeFrame = lastAuthoritativeFrame,
                ClientStateHash = 0,
                AuthoritativeStateHash = 0,
                Reason = "moba-smoke-recovery-verification"
            },
            cancellationToken);
    }

    public async Task<MobaSmokeRecoverySnapshot> WaitForFullSnapshotAfterAsync(
        int previousFullSnapshotCount,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (Volatile.Read(ref _decodedFullSnapshotPushCount) > previousFullSnapshotCount)
                {
                    lock (_recoveryGate)
                    {
                        return _lastFullSnapshot with
                        {
                            FullSnapshotCount = Volatile.Read(ref _decodedFullSnapshotPushCount)
                        };
                    }
                }

                await Task.Delay(20, cancellationToken);
            }
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException(
                $"Timed out waiting for a requested full StateSync snapshot. {CreateStateSyncDiagnostic()}",
                exception);
        }

        throw new InvalidOperationException(
            $"Full StateSync wait ended unexpectedly. {CreateStateSyncDiagnostic()}");
    }

    public Task<WireAckReliableBattleEventsRes> AcknowledgeReliableBattleEventsAsync(
        string battleId,
        string roomId,
        string epoch,
        long ackSequence,
        CancellationToken cancellationToken)
    {
        return SendAsync<WireAckReliableBattleEventsReq, WireAckReliableBattleEventsRes>(
            RoomGatewayOpCodes.AckReliableBattleEvents,
            new WireAckReliableBattleEventsReq
            {
                SessionToken = _sessionToken,
                BattleId = battleId,
                RoomId = roomId,
                Epoch = epoch,
                AckSequence = ackSequence
            },
            cancellationToken);
    }

    public Task<WireSubmitBattleInputRes> SubmitBattleInputAsync(
        string battleId,
        ulong worldId,
        uint playerId,
        int frame,
        int inputOpCode,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        if (StateInputGeneration != Guid.Empty)
            return SubmitScopedInputAsync(battleId, worldId, playerId, StateInputGeneration,
                unchecked((ulong)Interlocked.Increment(ref _nextCommandSequence)), frame, inputOpCode, payload, cancellationToken);
        return SendAsync<WireSubmitBattleInputReq, WireSubmitBattleInputRes>(
            RoomGatewayOpCodes.SubmitBattleInput,
            new WireSubmitBattleInputReq
            {
                SessionToken = _sessionToken,
                BattleId = battleId,
                WorldId = worldId,
                Frame = frame,
                PlayerId = playerId,
                InputOpCode = inputOpCode,
                Payload = payload ?? Array.Empty<byte>(),
                CommandSequence = unchecked((ulong)Interlocked.Increment(ref _nextCommandSequence))
            },
            cancellationToken);
    }

    public async Task<WireStateSyncSnapshotPush> ReadSnapshotAsync(Func<WireStateSyncSnapshotPush, bool> predicate,
        CancellationToken token)
    {
        while (true)
        {
            var snapshot = await _snapshots.Reader.ReadAsync(token);
            if (predicate(snapshot)) return snapshot;
        }
    }

    public async Task<WireStateSyncActorSnapshot> WaitForCharacterAsync(
        int teamId,
        int modelId,
        Func<WireStateSyncActorSnapshot, bool> predicate,
        CancellationToken cancellationToken)
    {
        try
        {
            while (await _snapshots.Reader.WaitToReadAsync(cancellationToken))
            {
                while (_snapshots.Reader.TryRead(out var snapshot))
                {
                    var actors = snapshot.Actors;
                    if (actors == null) continue;

                    for (var i = 0; i < actors.Count; i++)
                    {
                        var actor = actors[i];
                        if (actor.Kind == (int)SpawnEntityKind.Character &&
                            actor.TeamId == teamId &&
                            actor.Code == modelId &&
                            predicate(actor))
                        {
                            return actor;
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException(
                $"Timed out waiting for character team={teamId}, model={modelId}. {CreateStateSyncDiagnostic()}",
                exception);
        }

        throw new InvalidOperationException(
            $"StateSync channel completed before character team={teamId}, model={modelId} arrived. {CreateStateSyncDiagnostic()}");
    }

    public Task<WireCreateRoomRes> CreateRoomAsync(CancellationToken cancellationToken, int players = 2, int tickRate = 30, int seed = 10001)
    {
        return SendAsync<WireCreateRoomReq, WireCreateRoomRes>(RoomGatewayOpCodes.CreateRoom, new WireCreateRoomReq
        {
            SessionToken = _sessionToken,
            Region = MobaSmokeConstants.Region,
            ServerId = MobaSmokeConstants.ServerId,
            RoomType = GameplayRoomTypes.Moba,
            Title = "MOBA headless smoke",
            IsPublic = false,
            MaxPlayers = players,
            Tags = new Dictionary<string, string>
            {
                ["mapId"] = "1",
                ["gameplayId"] = "1",
                ["minPlayers"] = players.ToString(),
                ["tickRate"] = tickRate.ToString(),
                // 服务器和独立预测客户端必须共享可复现的战局种子，不能回退到 TickCount。
                ["randomSeed"] = seed.ToString(),
                [RoomTagKeys.MobaTagBundleVersion] = MobaSmokeConstants.TagBundleVersion,
                [ShooterRoomTagKeys.SyncTemplateId] = _syncTemplateId
            }
        }, cancellationToken);
    }

    public Task<WireJoinRoomRes> JoinRoomAsync(string roomId, CancellationToken cancellationToken)
    {
        return SendAsync<WireJoinRoomReq, WireJoinRoomRes>(RoomGatewayOpCodes.JoinRoom, new WireJoinRoomReq
        {
            SessionToken = _sessionToken,
            Region = MobaSmokeConstants.Region,
            ServerId = MobaSmokeConstants.ServerId,
            RoomId = roomId
        }, cancellationToken);
    }

    public async Task PickHeroAsync(string roomId, int heroId, int teamId, int spawnPointId, CancellationToken cancellationToken,
        MobaSmokeHeroLoadout? configuredLoadout = null)
    {
        var loadout = configuredLoadout ?? ResolveHeroLoadout(heroId);
        var response = await SendAsync<WireRoomPickHeroReq, WireRoomSnapshotRes>(RoomGatewayOpCodes.PickHero, new WireRoomPickHeroReq
        {
            SessionToken = _sessionToken,
            RoomId = roomId,
            HeroId = heroId,
            TeamId = teamId,
            SpawnPointId = spawnPointId,
            Level = 1,
            AttributeTemplateId = loadout.AttributeTemplateId,
            BasicAttackSkillId = loadout.BasicAttackSkillId,
            SkillIds = loadout.SkillIds
        }, cancellationToken);
        if (!response.Success)
        {
            throw new InvalidOperationException($"PickHero failed: {response.Message}");
        }
    }

    private static MobaSmokeHeroLoadout ResolveHeroLoadout(int heroId)
    {
        return heroId switch
        {
            1001 => new MobaSmokeHeroLoadout(
                1001,
                10010001,
                new List<int> { 10010101, 10010201, 10010301 }),
            1002 => new MobaSmokeHeroLoadout(
                1002,
                10020001,
                new List<int> { 10020101, 10020201, 10020301 }),
            _ => throw new InvalidOperationException($"No production loadout configured for hero {heroId}.")
        };
    }

    public async Task<WireRoomSnapshotRes> SetReadyAsync(string roomId, CancellationToken cancellationToken)
    {
        var response = await SendAsync<WireRoomReadyReq, WireRoomSnapshotRes>(RoomGatewayOpCodes.SetReady, new WireRoomReadyReq
        {
            SessionToken = _sessionToken,
            RoomId = roomId,
            Ready = true
        }, cancellationToken);
        if (!response.Success)
        {
            throw new InvalidOperationException($"SetReady failed: {response.Message}");
        }

        return response;
    }

    public Task<WireRoomOperationRes> BeginLoadingAsync(string roomId, CancellationToken cancellationToken)
    {
        return SendAsync<WireBeginLoadingReq, WireRoomOperationRes>(RoomGatewayOpCodes.BeginLoading, new WireBeginLoadingReq
        {
            SessionToken = _sessionToken,
            RoomId = roomId,
            ExpectedRevision = null,
            CommandId = $"begin-{Guid.NewGuid():N}"
        }, cancellationToken);
    }

    public async Task ReportAssetsLoadedAsync(string roomId, WireRoomSnapshot loadingSnapshot, CancellationToken cancellationToken)
    {
        var response = await SendAsync<WireReportAssetsLoadedReq, WireRoomOperationRes>(RoomGatewayOpCodes.ReportAssetsLoaded, new WireReportAssetsLoadedReq
        {
            SessionToken = _sessionToken,
            RoomId = roomId,
            LaunchGeneration = loadingSnapshot.LaunchGeneration,
            ManifestVersion = loadingSnapshot.LaunchManifestVersion,
            ManifestHash = loadingSnapshot.LaunchManifestHash,
            CommandId = $"loaded-{Guid.NewGuid():N}"
        }, cancellationToken);
        if (!response.Success)
        {
            throw new InvalidOperationException($"ReportAssetsLoaded failed: {response.Message}");
        }
    }

    public Task<WireRoomSnapshotRes> GetSnapshotAsync(string roomId, CancellationToken cancellationToken)
    {
        return SendAsync<WireGetSnapshotReq, WireRoomSnapshotRes>(RoomGatewayOpCodes.GetSnapshot, new WireGetSnapshotReq
        {
            SessionToken = _sessionToken,
            RoomId = roomId
        }, cancellationToken);
    }

    public void Dispose()
    {
        _connection.ServerPushReceived -= OnServerPushReceived;
        _snapshots.Writer.TryComplete();
        _requests.Dispose();
        _network.Dispose();
    }

    private void OnServerPushReceived(uint opCode, ArraySegment<byte> payload)
    {
        if (opCode == SettledFrameProtocol.FramePushed)
        {
            var frame = MemoryPackSerializer.Deserialize<WireSettledFrame>(payload.AsSpan());
            Volatile.Write(ref _latestSettledFrame, Math.Max(_latestSettledFrame, frame.Frame));
            _settledFrames.Writer.TryWrite(frame);
            return;
        }

        var isFullOpcode = opCode == RoomGatewayOpCodes.SnapshotPushed;
        var isDeltaOpcode = opCode == RoomGatewayOpCodes.DeltaSnapshotPushed;
        if (!isFullOpcode && !isDeltaOpcode)
        {
            return;
        }

        Interlocked.Increment(ref _stateSyncPushCount);
        Interlocked.Exchange(ref _lastStateSyncPushSize, payload.Count);
        if (isFullOpcode)
        {
            Interlocked.Increment(ref _fullSnapshotPushCount);
        }
        else
        {
            Interlocked.Increment(ref _deltaSnapshotPushCount);
        }

        try
        {
            /*
             * StateSync 观察者推送使用房间网关 MemoryPack 信封。
             */
            var wire = WireRoomGatewayBinary.Deserialize<WireStateSyncSnapshotPush>(payload);
            _snapshots.Writer.TryWrite(wire);
            var actors = wire.Actors;
            var actorCount = actors?.Count ?? 0;
            if (wire.IsFullSnapshot)
            {
                var decodedFullCount = Interlocked.Increment(ref _decodedFullSnapshotPushCount);
                lock (_recoveryGate)
                {
                    _lastFullSnapshot = new MobaSmokeRecoverySnapshot(
                        decodedFullCount,
                        wire.WorldId,
                        wire.Frame,
                        wire.SchemaVersion,
                        actorCount,
                        wire.EventEpoch ?? string.Empty,
                        wire.EventWatermark);
                }
            }

            if (actorCount > 0)
            {
                Volatile.Write(
                    ref _lastSnapshotSummary,
                    $"opcode={opCode}, frame={wire.Frame}, world={wire.WorldId}, " +
                    $"isFull={wire.IsFullSnapshot}, actors={actorCount}, " +
                    $"actorIds={FormatActorSummary(actors)}");
            }

            var currentMax = Volatile.Read(ref _maxActorCount);
            while (actorCount > currentMax)
            {
                if (Interlocked.CompareExchange(ref _maxActorCount, actorCount, currentMax) == currentMax)
                {
                    break;
                }

                currentMax = Volatile.Read(ref _maxActorCount);
            }
        }
        catch (Exception exception)
        {
            Interlocked.Increment(ref _decodeFailureCount);
            Volatile.Write(
                ref _lastDecodeError,
                $"opcode={opCode}, bytes={payload.Count}, error={exception.GetType().Name}: {exception.Message}");
        }
    }

    private string CreateStateSyncDiagnostic()
    {
        return
            $"StateSync pushes={Volatile.Read(ref _stateSyncPushCount)}, " +
            $"full={Volatile.Read(ref _fullSnapshotPushCount)}, " +
            $"delta={Volatile.Read(ref _deltaSnapshotPushCount)}, " +
            $"decodeFailures={Volatile.Read(ref _decodeFailureCount)}, " +
            $"lastBytes={Volatile.Read(ref _lastStateSyncPushSize)}, " +
            $"maxActors={Volatile.Read(ref _maxActorCount)}, " +
            $"lastSnapshot=[{Volatile.Read(ref _lastSnapshotSummary)}], " +
            $"lastDecodeError=[{Volatile.Read(ref _lastDecodeError)}].";
    }

    private static string FormatActorSummary(List<WireStateSyncActorSnapshot>? actors)
    {
        if (actors == null || actors.Count == 0)
        {
            return "none";
        }

        return string.Join(
            ';',
            actors.Take(8).Select(actor =>
                $"{actor.ActorId}:{actor.TeamId}:{actor.Kind}:{actor.Code}:{actor.OwnerNetId}"));
    }

    private async Task<TResponse> SendAsync<TRequest, TResponse>(uint opCode, TRequest request, CancellationToken cancellationToken)
    {
        var payload = WireRoomGatewayBinary.Serialize(in request);
        var responsePayload = await _network.SendAsync(_requests, opCode, payload, cancellationToken);
        return WireRoomGatewayBinary.Deserialize<TResponse>(responsePayload);
    }
}

internal sealed record MobaSmokeNetworkControl(int Revision, int SendLatencyMs, int ReceiveLatencyMs, int JitterMs, int Seed);

internal static class MobaSmokeConstants
{
    public const string HostAddress = "127.0.0.1";
    public const string Region = "local";
    public const string ServerId = "moba-smoke";
    public const string TagBundleVersion = "moba-smoke-tag-bundle-v1";

    /// <summary>MOBA 示例固定使用帧同步模板。</summary>
    public const string DefaultSyncTemplateId = SettledSyncTemplateId;
    public const string SettledSyncTemplateId = "moba-settled-frame-sync-v2";
}

internal readonly record struct MobaSmokeHeroLoadout(
    int AttributeTemplateId,
    int BasicAttackSkillId,
    List<int> SkillIds);

internal readonly record struct MobaSmokeRecoverySnapshot(
    int FullSnapshotCount,
    ulong WorldId,
    int Frame,
    int SchemaVersion,
    int ActorCount,
    string EventEpoch,
    long EventWatermark);

internal readonly record struct MobaSmokeResult(
    string RoomId,
    ulong NumericRoomId,
    string BattleId,
    ulong WorldId,
    int Phase,
    int PlayerCount,
    long RoomRevision);
