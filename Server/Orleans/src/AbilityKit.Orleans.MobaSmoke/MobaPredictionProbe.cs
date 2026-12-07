using System.Text.Json;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Core.Mathematics;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.FrameSync;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.Management;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Worlds.Blueprints;
using AbilityKit.Network.Abstractions;
using AbilityKit.Orleans.Grains.Battle;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.SettledFrames;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Room;
using Microsoft.Extensions.Logging.Abstractions;
using MobaFrameWire = AbilityKit.Protocol.Moba.Generated.GatewayFrameSync;

/*
 * 服务器持续用自身时钟推进；客户端只经 Gateway 接收结算流。
 * 本地输入同时进入预测队列和真实 TCP 上行，帧末证据与另一进程逐帧核对。
 */
internal static class MobaPredictionProbe
{
    internal static async Task RunAsync(MobaSmokeClient connection, MobaSmokeClient peer, uint peerPlayerId, WireRoomSnapshot snapshot,
        WireSettledSubscribeResponse subscription, uint playerId, string evidenceRoot, string? networkControl, int durationSeconds,
        bool skills, int peerSkillSlot, CancellationToken token, MobaPredictionScenario? scenario = null,
        IReadOnlyDictionary<string, MobaSmokeClient>? scenarioSenders = null)
    {
        var previousLog = AbilityKit.Core.Logging.Log.Sink;
        AbilityKit.Core.Logging.Log.SetSink(new ProbeLog());
        using var receiver = new MobaSettledFrameReceiver(subscription);
        var history = await connection.CatchUpSettledAsync(subscription.Identity, -1, subscription.LastSettledFrame, token);
        receiver.ReceiveCatchUp(history, -1, subscription.LastSettledFrame);
        var received = history.Frames.ToDictionary(frame => frame.Frame);
        var samples = new Dictionary<int, MobaPredictionSample>();
        var skillKeys = new HashSet<int>();
        var acceptedSkills = new HashSet<int>();
        var expectedGmInputs = new List<PlayerInputCommand>();
        var replayPipelineFrames = new HashSet<int>();
        var replayMotionFrames = new HashSet<int>();
        var replayTriggerFrames = new HashSet<int>();
        var predictedPipelineFrames = new HashSet<int>();
        var predictedMotionFrames = new HashSet<int>();
        var predictedTriggerFrames = new HashSet<int>();
        var replayActivity = new Dictionary<string, HashSet<int>>();
        var predictedActivity = new Dictionary<string, HashSet<int>>();
        MobaPredictionDeliveryGate? correctionDelivery = null;
        var pendingDelivery = new List<WireSettledFrame>();
        var correctionReplayed = false;
        var triggerProbe = scenario?.Tags.Contains(MobaTriggerSchedulerProbe.Tag) == true;
        MobaPredictionSample? selectedPrediction = null;
        MobaPredictionSample? selectedTriggerReplay = null;
        var triggerReplaySamples = new List<MobaPredictionSample>();
        object? triggerRestoreEvidence = null;
        using var dispatchStop = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task dispatch = Task.CompletedTask;
        const int scenarioSendLeadFrames = 90; // 服务端既有未来输入上限为120；留出传输及调度余量。
        ClientPredictionDriverModule? observingDriver = null;
        using var serverWorlds = new ServerBattleWorldManager(NullLogger.Instance,
            MobaPredictionEvidence.CreateCatalog(evidenceRoot, scenario, false, Observe));
        using var local = new LocalInputs();
        var launch = CreateLaunch(snapshot, subscription, playerId);
        var hooks = new HostRuntimeOptions();
        var factory = new Factory(serverWorlds, launch);
        var worlds = new WorldManager(factory);
        var host = new HostRuntime(worlds, hooks);
        var ideal = 0;
        var driver = new ClientPredictionDriverModule(null!, _ => local, _ => ideal,
            maxPredictionAheadFrames: 30, minPredictionWindow: scenario?.Mode == "OmitActiveCast" ? 24 : 16,
            enableRollback: true, rollbackHistoryFrames: 120,
            buildRollbackRegistry: MobaRollbackRegistryBuilder.CreateForPrediction, resolveSettledFrames: _ => receiver);
        factory.Frames = new FramesSource(driver);
        observingDriver = driver;
        driver.Install(host, hooks);
        try
        {
            var client = worlds.Create(new WorldCreateOptions(new WorldId(launch.WorldId), launch.WorldType));
            hooks.WorldCreated.Invoke(client);
            client.Services.Resolve<MobaAuthorityFrameService>().BindWorld(client.Id);
            client.Services.Resolve<MobaAuthorityFrameService>().ConfigureRollbackHistoryFrames(120);
            var warmDeadline = DateTime.UtcNow.AddSeconds(15);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                Drain(int.MaxValue);
                ideal = receiver.MaxReceivedFrame;
                host.Tick(1f / subscription.TickRate);
                CheckGuard(client);
                Require(DateTime.UtcNow < warmDeadline, "Prediction cold replay timed out.");
                if (driver.TryGetFrames(client.Id, out var c, out var p) && c.Value == p.Value &&
                    p.Value >= receiver.MaxReceivedFrame - 1) break;
                await Task.Delay(1, token);
            }

            driver.TryGetFrames(client.Id, out _, out var ready);
            var inputFrame = Math.Max(ready.Value, connection.LatestSettledFrame) + 30;
            var stopFrame = inputFrame + durationSeconds * subscription.TickRate;
            if (scenario != null && scenario.Mode != "Match")
            {
                var correctionFrame = inputFrame + scenario.LateFrame;
                correctionDelivery = new MobaPredictionDeliveryGate(correctionFrame,
                    correctionFrame + (scenario.Mode == "OmitActiveCast" ? 19 : 5));
                Require(correctionDelivery.PredictedThrough < stopFrame, "Correction window exceeds scenario duration.");
            }
            var payload = MobaMoveCodec.Serialize(0, 1);
            if (scenario == null) local.Enqueue(new LocalPlayerInputEvent(new FrameIndex(inputFrame), new PlayerId(playerId.ToString()),
                MobaOpCodes.Input.Move, payload));
            var send = scenario == null ? connection.SubmitSettledInputAsync(new MobaFrameWire.WireSubmitFrameInputReq(
                subscription.Identity.RoomId, subscription.Identity.WorldId, playerId, inputFrame, MobaOpCodes.Input.Move, payload), token) :
                Task.FromResult(default(MobaFrameWire.WireSubmitFrameInputRes));
            var periodicSends = new List<Task<MobaFrameWire.WireSubmitFrameInputRes>>();
            var periodicRequests = new List<(int Frame, uint Player)>();
            var skillSends = new List<Task<MobaFrameWire.WireSubmitFrameInputRes>>();
            var motionCorrection = skills && peerSkillSlot != 1;
            if (skills)
            {
                QueueSkill(connection, playerId, inputFrame + 30, 101, 1, true);
                QueueSkill(peer, peerPlayerId, inputFrame + 45, 102, peerSkillSlot, false);
            }
            // 对方玩家的上行也走真实 TCP；本客户端不能提前知道其输入，用于覆盖远端输入纠正。
            var peerSend = scenario == null ? peer.SubmitSettledInputAsync(new MobaFrameWire.WireSubmitFrameInputReq(
                subscription.Identity.RoomId, subscription.Identity.WorldId, peerPlayerId, inputFrame + (motionCorrection ? 36 : 12),
                MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(0, -1)), token) : Task.FromResult(default(MobaFrameWire.WireSubmitFrameInputRes));
            var scenarioPlayers = scenario?.Players(snapshot);
            var scenarioActors = scenario == null ? null : scenario.ActorIds(client.Services, scenarioPlayers!);
            var scenarioJobs = new List<(MobaSmokeClient Sender, PlayerInputCommand Command)>();
            if (scenario != null)
            {
                // 配方仅寻址帧零已存在的玩家角色；本宿主不允许预测跨英雄替换。
                // 在模拟前冻结输入及代数，发送任务不读取运行中的世界。
                foreach (var entry in scenario.Timeline)
                {
                    var target = inputFrame + entry.Key;
                    var player = scenarioPlayers![entry.Value.ActorAlias];
                    var command = AbilityKit.Game.Battle.Testing.MobaBattleScenarioFrameInputs.CreateInput(
                        entry.Value, player, scenarioActors!, target);
                    var bytes = command.Payload;
                    var selected = entry.Key == scenario.LateFrame;
                    var omitted = selected && scenario.Mode is "OmitCast" or "OmitActiveCast";
                    if (command.OpCode == MobaOpCodes.Input.SkillInput)
                    {
                        var skill = MemoryPack.MemoryPackSerializer.Deserialize<SkillInputEvent>(bytes);
                        skill.PredictionKey = entry.Key;
                        skill.InputSequence = entry.Key;
                        skill.EntityVersion = client.Services.Resolve<MobaActorRegistry>().GetEntityVersion(scenarioActors![entry.Value.ActorAlias]);
                        bytes = SkillInputCodec.Serialize(in skill);
                        if (!omitted) skillKeys.Add(entry.Key);
                    }
                    var predictedBytes = selected && scenario.Mode == "OppositeMovement"
                        ? MobaMoveCodec.Serialize(-entry.Value.Direction!.Value.X, -entry.Value.Direction!.Value.Z) : bytes;
                    var predict = selected ? scenario.Mode != "LateRemote" : player.Value == playerId.ToString();
                    if (predict) local.Enqueue(new LocalPlayerInputEvent(new FrameIndex(target), player, command.OpCode, predictedBytes));
                    if (omitted) continue;
                    var sender = player.Value == playerId.ToString() ? connection : scenarioSenders![player.Value];
                    var prepared = new PlayerInputCommand(new FrameIndex(target), player, command.OpCode, bytes);
                    if (command.OpCode is MobaOpCodes.Input.DebugSetPosition or MobaOpCodes.Input.DebugSetResource or MobaOpCodes.Input.DebugReplaceHero or MobaOpCodes.Input.DebugResetCooldowns)
                        expectedGmInputs.Add(prepared);
                    scenarioJobs.Add((sender, prepared));
                }
                dispatch = DispatchScenarioAsync();
            }
            var start = System.Diagnostics.Stopwatch.StartNew();
            var baseFrame = ready.Value;
            var controlRevision = "";
            var progress = System.Diagnostics.Stopwatch.StartNew();
            var lastConsumed = receiver.LastConsumedFrame;
            var nextMoveAt = 1d;
            Console.WriteLine($"MOBA_PREDICTION_LIVE_READY InputFrame={inputFrame} StopFrame={stopFrame} NetworkControl={networkControl}");
            while (true)
            {
                token.ThrowIfCancellationRequested();
                connection.PollNetworkControl(networkControl, ref controlRevision);
                // 墙钟只决定客户端理想帧；玩法仍由正式预测驱动以固定步长推进。
                ideal = Math.Min(stopFrame, baseFrame + (motionCorrection || scenario?.Mode == "OmitActiveCast" ? 24 : 12) + (int)(start.Elapsed.TotalSeconds * subscription.TickRate));
                if (dispatch.IsFaulted) await dispatch;
                if (scenario == null && start.Elapsed.TotalSeconds >= nextMoveAt &&
                    driver.TryGetFrames(client.Id, out _, out var current) && current.Value >= ideal - 1 &&
                    current.Value + 1 < stopFrame - subscription.TickRate)
                {
                    var moveFrame = current.Value + 1;
                    var move = MobaMoveCodec.Serialize(((int)nextMoveAt % 2 == 0) ? 1 : -1, 0);
                    local.Enqueue(new LocalPlayerInputEvent(new FrameIndex(moveFrame), new PlayerId(playerId.ToString()), MobaOpCodes.Input.Move, move));
                    periodicRequests.Add((moveFrame, playerId));
                    periodicSends.Add(connection.SubmitSettledInputAsync(new MobaFrameWire.WireSubmitFrameInputReq(
                        subscription.Identity.RoomId, subscription.Identity.WorldId, playerId, moveFrame, MobaOpCodes.Input.Move, move), token));
                    nextMoveAt = start.Elapsed.TotalSeconds + 1;
                }
                Drain(stopFrame);
                host.Tick(1f / subscription.TickRate);
                CheckGuard(client);
                Require(driver.TotalRollbackRestoreFailed == 0, "Gateway prediction restore failed.");
                if (receiver.LastConsumedFrame > lastConsumed)
                {
                    lastConsumed = receiver.LastConsumedFrame;
                    progress.Restart();
                }
                Require(progress.Elapsed < TimeSpan.FromSeconds(20),
                    $"连续 20 秒未推进结算帧：{lastConsumed}/{stopFrame}。");
                if (driver.TryGetFrames(client.Id, out var confirmed, out var predicted) &&
                    confirmed.Value == stopFrame && predicted.Value == stopFrame && !driver.IsReplaying) break;
                await Task.Delay(4, token);
            }
            var submitted = await send;
            Require(scenario != null || submitted.Accepted, "Local input did not reach the authoritative frame queue.");
            await dispatch;
            var periodicResults = await Task.WhenAll(periodicSends);
            var submissionResults = periodicResults.Select((result, index) => new
            {
                frame = periodicRequests[index].Frame, playerId = periodicRequests[index].Player,
                result.Accepted, result.ServerFrame, result.ReasonCode
            }).ToArray();
            File.WriteAllText(Path.Combine(evidenceRoot, "submission-results.json"), JsonSerializer.Serialize(submissionResults));
            Require(scenario != null || (await peerSend).Accepted, "Peer input did not reach the authoritative frame queue.");
            Require(periodicResults.All(result => result.Accepted), "An input did not reach the authoritative frame queue: " +
                JsonSerializer.Serialize(submissionResults.Where(result => !result.Accepted)));
            Require((await Task.WhenAll(skillSends)).All(result => result.Accepted), "Skill input did not enter the authoritative frame queue.");
            Require((!skills && scenario == null) || acceptedSkills.SetEquals(skillKeys), "Skills were queued but did not execute successfully.");
            foreach (var gm in expectedGmInputs)
                Require(received.TryGetValue(gm.Frame.Value, out var settled) && settled.Commands.Count(command =>
                    command.Disposition == 1 && command.PlayerId.ToString() == gm.Player.Value && command.OpCode == gm.OpCode &&
                    command.ExecutedPayload.SequenceEqual(gm.Payload)) == 1,
                    $"GM input was queued but did not execute exactly once: frame={gm.Frame.Value}, opcode={gm.OpCode}.");
            Require(scenario?.Mode == "Match" || driver.TotalRollbackCount > 0, "No rollback occurred; the case cannot prove prediction recovery.");
            Require(correctionDelivery == null || correctionDelivery.ReleasedAtPredictedFrame.HasValue && correctionReplayed,
                "Selected correction frame was not predicted before delivery and replayed.");
            Require(scenario == null || scenarioJobs.Count == periodicResults.Length, "Scenario timeline did not finish.");
            var authorityFile = Path.Combine(evidenceRoot, "authority-" + snapshot.BattleId + ".jsonl");
            var authorityLines = await MobaFrameEvidenceReader.ReadThroughAsync(authorityFile, stopFrame, TimeSpan.FromSeconds(10), token);
            var authority = authorityLines.Select(line => JsonSerializer.Deserialize<MobaPredictionSample>(line)!)
                .ToDictionary(sample => sample.Frame);
            var reference = ReplaySettledReference(launch, subscription, scenario, evidenceRoot, samples, received, stopFrame);
            var despawns = new Dictionary<int, MobaPredictionDespawn>();
            var retainedSamples = 0;
            for (var frame = 0; frame <= stopFrame; frame++)
            {
                Require(authority.TryGetValue(frame, out var expected) && samples.TryGetValue(frame, out _), $"Missing frame evidence {frame}.");
                var actual = samples[frame];
                if (triggerProbe)
                {
                    var expectedCalls = MobaTriggerSchedulerProbe.ExpectedCalls(frame);
                    Require(expected!.TriggerScheduler == actual.TriggerScheduler &&
                        reference[frame].TriggerScheduler == actual.TriggerScheduler &&
                        expected.TriggerCalls.SequenceEqual(expectedCalls) && actual.TriggerCalls.SequenceEqual(expectedCalls) &&
                        reference[frame].TriggerCalls.SequenceEqual(expectedCalls),
                        $"Trigger scheduler progress/callback order differs at frame {frame}: " +
                        $"actual=[{string.Join(',', actual.TriggerCalls)}], expected=[{string.Join(',', expectedCalls)}].");
                }
                foreach (var exit in expected!.Despawns) despawns[exit.Id] = exit;
                var expectedActors = expected.ActorStates.ToDictionary(actor => actor.Id);
                foreach (var actor in expected.ActorStates)
                    Require(actual.ActorStates.Any(found => found.Id == actor.Id && found.Version == actor.Version && found.Hash == actor.Hash),
                        $"Gateway actor state differs at frame {frame}, actor {actor.Id}.");
                var extras = actual.ActorStates.Where(actor => !expectedActors.ContainsKey(actor.Id)).ToArray();
                foreach (var actor in extras)
                    Require(despawns.TryGetValue(actor.Id, out var exit) && actor.RequestFrame == exit.RequestFrame &&
                        actor.Version == exit.Version && actor.Reason == exit.Reason && actor.MinConfirmed > actual.Confirmed,
                        $"Unexpected extra actor {actor.Id} at frame {frame}: request={actor.RequestFrame}, confirmed={actual.Confirmed}, " +
                        $"authorityExit={(despawns.TryGetValue(actor.Id, out var removal) ? removal.Frame : -1)}.");
                retainedSamples += extras.Length;
                using var actions = JsonDocument.Parse(actual.Actions);
                var commonActions = "[" + string.Join(',', actions.RootElement.EnumerateArray()
                    .Where(action => expectedActors.ContainsKey(action.GetProperty("ActorId").GetInt32()))
                    .Select(action => action.GetRawText())) + "]";
                Require((extras.Length > 0 || expected.Hash == actual.Hash) && expected.Actions == commonActions,
                    $"Gateway prediction differs at frame {frame}: hash={actual.Hash}/{expected.Hash}, actors={actual.Actors}/{expected.Actors}.");
                var forward = reference[frame];
                Require(forward.Providers.SequenceEqual(actual.Providers) && forward.Hash == actual.Hash &&
                    forward.Actions == actual.Actions && forward.ActivePipelines == actual.ActivePipelines &&
                    forward.ActiveTriggers == actual.ActiveTriggers && forward.AbilityMotionSources == actual.AbilityMotionSources &&
                    forward.Activity.All(pair => actual.Activity.TryGetValue(pair.Key, out var count) && count == pair.Value),
                    $"Settled reference differs at frame {frame}: providers=" + string.Join(',', actual.Providers.Zip(reference[frame].Providers)
                        .Where(pair => pair.First != pair.Second).Select(pair => pair.First.Split(':')[0])));
            }
            Require(samples[stopFrame].ActorStates.Length == authority[stopFrame].ActorStates.Length, "Pending despawn did not drain by the final confirmed frame.");
            if (triggerProbe && correctionDelivery != null)
            {
                Require(selectedTriggerReplay != null && selectedPrediction != null, "Missing selected trigger replay evidence.");
                var restore = samples[correctionDelivery.CorrectionFrame - 1];
                var before = MemoryPack.MemoryPackSerializer.Deserialize<AbilityKit.Demo.Moba.Services.Triggering.MobaTriggerExecutionRuntimePayload>(
                    Convert.FromBase64String(selectedTriggerReplay!.TriggerBefore));
                var after = MemoryPack.MemoryPackSerializer.Deserialize<AbilityKit.Demo.Moba.Services.Triggering.MobaTriggerExecutionRuntimePayload>(
                    Convert.FromBase64String(selectedPrediction!.TriggerScheduler));
                Require(before.Entries.Length > 0 && restore.TriggerScheduler == selectedTriggerReplay.TriggerBefore,
                    "Selected trigger restore did not resume the exact waiting checkpoint before simulation.");
                Require(after.NextId > before.NextId, "Selected prediction did not register later trigger definitions.");
                var finishedWaiting = before.Entries.Count(entry => !after.Entries.Any(later => later.Id == entry.Id));
                Require(finishedWaiting > 0, "Selected prediction did not finish a task waiting at the restore point.");
                Require(triggerReplaySamples.Any(sample => sample.TriggerCalls.Length > 0), "Replay did not execute a due trigger.");
                foreach (var replay in triggerReplaySamples)
                    Require(replay.TriggerCalls.SequenceEqual(MobaTriggerSchedulerProbe.ExpectedCalls(replay.Frame)),
                        $"Trigger replay callback count/order differs at frame {replay.Frame}.");
                triggerRestoreEvidence = new
                {
                    restoreFrame = correctionDelivery.CorrectionFrame - 1, waiting = before.Entries.Length,
                    restoredNextId = before.NextId, predictedNextId = after.NextId,
                    finishedWaiting, removedLaterDefinitions = after.NextId - before.NextId,
                    exactBeforeTick = true, allReplayCallbacksMatched = true
                };
            }
            if (triggerProbe)
                File.WriteAllLines(Path.Combine(evidenceRoot, "trigger-replay.jsonl"), triggerReplaySamples.Select(sample =>
                    JsonSerializer.Serialize(new { sample.Frame, sample.TriggerBefore, sample.TriggerScheduler, sample.TriggerCalls })));
            File.WriteAllLines(Path.Combine(evidenceRoot, "prediction-corrected.jsonl"), samples.Where(pair => pair.Key <= stopFrame)
                .OrderBy(pair => pair.Key).Select(pair => JsonSerializer.Serialize(pair.Value)));
            var result = new { result = "passed", inputFrame, submitAccepted = scenario == null ? (bool?)submitted.Accepted : null, comparedFrames = stopFrame + 1,
                rollbacks = driver.TotalRollbackCount, restoreFailed = driver.TotalRollbackRestoreFailed, networkRevision = controlRevision,
                periodicInputs = periodicResults.Length, periodicAccepted = periodicResults.Count(result => result.Accepted),
                skills, peerSkillSlot, scenario = scenario?.Scenario.CaseId, predictionMode = scenario?.Mode,
                acceptedSkills = acceptedSkills.Count, retainedActorSamples = retainedSamples,
                executedGmInputs = expectedGmInputs.Count,
                scenarioSendLeadFrames = scenario == null ? (int?)null : scenarioSendLeadFrames,
                correctionDelivery = correctionDelivery == null ? null : new
                {
                    correctionDelivery.CorrectionFrame, correctionDelivery.PredictedThrough,
                    correctionDelivery.ReleasedAtPredictedFrame, correctionDelivery.HeldFrames, replayed = correctionReplayed
                },
                activePipelineFrames = samples.Values.Count(sample => sample.ActivePipelines > 0),
                activeTriggerFrames = samples.Values.Count(sample => sample.ActiveTriggers > 0),
                abilityMotionFrames = samples.Values.Count(sample => sample.AbilityMotionSources > 0),
                replayPipelineFrames = replayPipelineFrames.Count, replayMotionFrames = replayMotionFrames.Count,
                replayTriggerFrames = replayTriggerFrames.Count,
                triggerSchedulerProbe = triggerProbe,
                triggerReplayCalls = triggerReplaySamples.Sum(sample => sample.TriggerCalls.Length),
                triggerRestoreEvidence,
                selectedTriggerReplay = selectedTriggerReplay == null ? null : new
                {
                    selectedTriggerReplay.Frame, selectedTriggerReplay.TriggerBefore,
                    predictedThrough = selectedPrediction!.Frame, predictedScheduler = selectedPrediction.TriggerScheduler
                },
                predictedPipelineFrames = predictedPipelineFrames.Count, predictedMotionFrames = predictedMotionFrames.Count,
                predictedTriggerFrames = predictedTriggerFrames.Count,
                predictedActivity = predictedActivity.ToDictionary(pair => pair.Key, pair => pair.Value.Count),
                replayActivity = replayActivity.ToDictionary(pair => pair.Key, pair => pair.Value.Count),
                peakActors = samples.Values.Max(sample => sample.Actors), finalActors = samples[stopFrame].Actors };
            File.WriteAllText(Path.Combine(evidenceRoot, "prediction-summary.json"), JsonSerializer.Serialize(result));
            Console.WriteLine("MOBA_PREDICTION_GATEWAY_PASSED " + JsonSerializer.Serialize(result));

            async Task DispatchScenarioAsync()
            {
                foreach (var job in scenarioJobs)
                {
                    // 观察 TCP 泵的真实服务器进度，与预测、扣留及重演耗时无关。
                    while (job.Command.Frame.Value > Math.Max(subscription.LastSettledFrame, connection.LatestSettledFrame) + scenarioSendLeadFrames)
                        await Task.Delay(5, dispatchStop.Token);
                    dispatchStop.Token.ThrowIfCancellationRequested();
                    periodicRequests.Add((job.Command.Frame.Value, uint.Parse(job.Command.Player.Value)));
                    periodicSends.Add(job.Sender.SubmitSettledInputAsync(new MobaFrameWire.WireSubmitFrameInputReq(
                        subscription.Identity.RoomId, subscription.Identity.WorldId, uint.Parse(job.Command.Player.Value),
                        job.Command.Frame.Value, job.Command.OpCode, job.Command.Payload), dispatchStop.Token));
                }
            }

            void Drain(int maximum)
            {
                driver.TryGetFrames(client.Id, out _, out var predictedBeforeDelivery);
                var deliveryLimit = correctionDelivery?.MaximumDeliverableFrame(predictedBeforeDelivery.Value, driver.IsReplaying)
                    ?? int.MaxValue;
                if (triggerProbe && selectedPrediction == null && correctionDelivery?.ReleasedAtPredictedFrame.HasValue == true)
                    selectedPrediction = samples[predictedBeforeDelivery.Value];
                while (connection.TryReadSettled(out var frame))
                {
                    if (frame.Frame > maximum) continue;
                    if (frame.Frame > deliveryLimit) correctionDelivery!.RecordHeldFrame();
                    pendingDelivery.Add(frame);
                }
                foreach (var frame in pendingDelivery.Where(frame => frame.Frame <= deliveryLimit))
                {
                    received[frame.Frame] = frame;
                    foreach (var decision in frame.Decisions)
                        if (decision.Accepted && skillKeys.Contains(decision.PredictionKey)) acceptedSkills.Add(decision.PredictionKey);
                    receiver.Receive(frame);
                }
                pendingDelivery.RemoveAll(frame => frame.Frame <= deliveryLimit);
            }

            void QueueSkill(MobaSmokeClient sender, uint player, int frame, int key, int slot, bool predict)
            {
                var map = client.Services.Resolve<MobaPlayerActorMapService>();
                Require(map.TryGetActorId(new PlayerId(player.ToString()), out var actorId), "Skill actor is missing.");
                var input = new SkillInputEvent(slot, SkillInputPhase.Press, aimDir: new Vec3(1, 0, 0),
                    predictionKey: key, targetFrame: frame, inputSequence: key,
                    entityVersion: client.Services.Resolve<MobaActorRegistry>().GetEntityVersion(actorId));
                var bytes = SkillInputCodec.Serialize(in input);
                skillKeys.Add(key);
                if (predict) local.Enqueue(new LocalPlayerInputEvent(new FrameIndex(frame), new PlayerId(player.ToString()), MobaOpCodes.Input.SkillInput, bytes));
                skillSends.Add(sender.SubmitSettledInputAsync(new MobaFrameWire.WireSubmitFrameInputReq(
                    subscription.Identity.RoomId, subscription.Identity.WorldId, player, frame, MobaOpCodes.Input.SkillInput, bytes), token));
            }
        }
        finally
        {
            dispatchStop.Cancel();
            try { await dispatch; } catch (OperationCanceledException) when (dispatchStop.IsCancellationRequested) { }
            File.WriteAllLines(Path.Combine(evidenceRoot, "prediction-corrected.jsonl"), samples.OrderBy(pair => pair.Key)
                .Select(pair => JsonSerializer.Serialize(pair.Value)));
            driver.Uninstall(host, hooks);
            worlds.DisposeAll();
            AbilityKit.Core.Logging.Log.SetSink(previousLog);
        }

        void Observe(MobaPredictionSample sample)
        {
            samples[sample.Frame] = sample;
            var replaying = observingDriver?.IsReplaying == true;
            if (triggerProbe && replaying)
            {
                triggerReplaySamples.Add(sample);
                if (sample.Frame == correctionDelivery?.CorrectionFrame) selectedTriggerReplay ??= sample;
            }
            if (replaying && sample.Frame == correctionDelivery?.CorrectionFrame) correctionReplayed = true;
            if (!replaying && sample.Frame > sample.Confirmed)
            {
                if (sample.ActivePipelines > 0) predictedPipelineFrames.Add(sample.Frame);
                if (sample.AbilityMotionSources > 0) predictedMotionFrames.Add(sample.Frame);
                if (sample.ActiveTriggers > 0) predictedTriggerFrames.Add(sample.Frame);
            }
            foreach (var activity in sample.Activity.Where(pair => pair.Value > 0))
            {
                var phase = replaying ? replayActivity : predictedActivity;
                if (!replaying && sample.Frame <= sample.Confirmed) continue;
                if (!phase.TryGetValue(activity.Key, out var frames)) phase.Add(activity.Key, frames = new HashSet<int>());
                frames.Add(sample.Frame);
            }
            if (!replaying) return;
            if (sample.ActivePipelines > 0) replayPipelineFrames.Add(sample.Frame);
            if (sample.AbilityMotionSources > 0) replayMotionFrames.Add(sample.Frame);
            if (sample.ActiveTriggers > 0) replayTriggerFrames.Add(sample.Frame);
        }
    }

    /*
     * 网络确认和回收底线是会话输入，不能要求客户端保留名单与即时确认的服务器逐字节一致。
     * 参考世界只顺序执行真实收到的权威输入，采用被检帧记录的确认/回收门槛，完全不执行 Restore。
     * 全量 Provider 与该独立前向结果严格比较；服务器角色结果仍由上层逐帧单独校验。
     */
    private static Dictionary<int, MobaPredictionSample> ReplaySettledReference(MobaBattleLaunchSpec launch,
        WireSettledSubscribeResponse subscription, MobaPredictionScenario? scenario, string root,
        IReadOnlyDictionary<int, MobaPredictionSample> samples, IReadOnlyDictionary<int, WireSettledFrame> received, int stopFrame)
    {
        var expected = new Dictionary<int, MobaPredictionSample>();
        var frames = new ReferenceFrames();
        using var manager = new ServerBattleWorldManager(NullLogger.Instance,
            MobaPredictionEvidence.CreateCatalog(root, scenario, false, sample => expected[sample.Frame] = sample));
        var world = manager.CreateBattleWorld(launch.WorldId, launch.WorldType, launch.TickRate, options =>
        {
            options.ServiceBuilder.RegisterInstance(launch.ToWorldInitData(MobaWorldBootstrapModule.InitOpCode));
            options.ServiceBuilder.RegisterInstance<IWorldAuthorityFramesSource>(frames);
        });
        var authority = world.Services.Resolve<MobaAuthorityFrameService>();
        authority.BindWorld(world.Id);
        authority.ConfigureRollbackHistoryFrames(120);
        _ = MobaRollbackRegistryBuilder.CreateForPrediction(world);
        var inputs = world.Services.Resolve<MobaInputCoordinator>();
        ((IWorldClientInputSink)inputs).BindClientInput();
        var timeline = (IWorldSettledTimelineSink)inputs;
        timeline.BindSettledTimeline();
        using var source = new MobaSettledFrameReceiver(subscription);
        source.Receive(received[0]);
        for (var frame = 1; frame <= stopFrame; frame++)
        {
            frames.Sample = samples[frame];
            source.Receive(received[frame]);
            Require(source.TryGet(frame, out var record), $"Missing reference input {frame}.");
            var update = timeline.PrepareSettledFrame(record);
            ((FrameTime)world.Services.Resolve<IFrameTime>()).AlignTo(new FrameIndex(frame), 1f / subscription.TickRate);
            inputs.ExecuteSettledInputs(new FrameIndex(frame), record.ExecutedInputs);
            world.Tick(1f / subscription.TickRate);
            CheckGuard(world);
            update.Commit();
            Require(source.TryConsume(frame, out _), $"Reference input did not commit {frame}.");
        }
        File.WriteAllLines(Path.Combine(root, "settled-reference.jsonl"), expected.OrderBy(pair => pair.Key)
            .Select(pair => JsonSerializer.Serialize(pair.Value)));
        return expected;
    }

    private sealed class ReferenceFrames : IWorldAuthorityFramesSource, IWorldRestoreFloorSource
    {
        internal MobaPredictionSample? Sample;
        public bool TryGetFrames(WorldId id, out FrameIndex confirmed, out FrameIndex predicted)
        { confirmed = new(Sample?.Confirmed ?? 0); predicted = new(Sample?.Frame ?? 0); return true; }
        public bool TryGetRestoreFloor(WorldId id, out FrameIndex frame)
        { frame = new(Sample?.RestoreFloor ?? -1); return frame.Value >= 0; }
    }

    private static MobaBattleLaunchSpec CreateLaunch(WireRoomSnapshot snapshot, WireSettledSubscribeResponse binding, uint playerId)
    {
        var tags = snapshot.Summary.Tags;
        Require(tags != null && tags.ContainsKey("randomSeed"), "A deterministic room seed is required.");
        var players = snapshot.Players!.Select(player => new MobaPlayerLoadout(new PlayerId(player.PlayerId.ToString()),
            player.TeamId, player.HeroId, player.AttributeTemplateId, player.Level, player.BasicAttackSkillId,
            player.SkillIds!.ToArray(), player.SpawnPointId)).ToArray();
        return new MobaBattleLaunchSpec(snapshot.BattleId, snapshot.BattleId, snapshot.BattleId, MobaBattleWorldBlueprint.Type,
            "gateway-prediction", new PlayerId(playerId.ToString()), int.Parse(tags!["mapId"]), int.Parse(tags["gameplayId"]),
            0, 0, 0, int.Parse(tags["randomSeed"]), binding.TickRate, 0, MobaBattleLaunchMode.RoomFlow,
            MobaBattleLaunchSyncMode.FrameSync, MobaBattleLaunchAuthorityMode.ClientPrediction, players);
    }

    private sealed class Factory(ServerBattleWorldManager manager, MobaBattleLaunchSpec launch) : IWorldFactory
    {
        internal IWorldAuthorityFramesSource? Frames;
        public IWorld Create(WorldCreateOptions options) => manager.CreateBattleWorld(options.Id.Value, options.WorldType, launch.TickRate, target =>
        {
            target.ServiceBuilder.RegisterInstance(launch.ToWorldInitData(MobaWorldBootstrapModule.InitOpCode));
            target.ServiceBuilder.Register<IWorldAuthorityFramesSource>(WorldLifetime.Singleton, _ => Frames!);
        });
    }

    private sealed class FramesSource(ClientPredictionDriverModule driver) : IWorldAuthorityFramesSource, IWorldRestoreFloorSource
    {
        public bool TryGetFrames(WorldId worldId, out FrameIndex confirmed, out FrameIndex predicted) => driver.TryGetFrames(worldId, out confirmed, out predicted);
        public bool TryGetRestoreFloor(WorldId worldId, out FrameIndex frame) => driver.TryGetRestoreFloor(worldId, out frame);
    }

    private sealed class LocalInputs : ILocalInputSource<LocalPlayerInputEvent[]>
    {
        private readonly Queue<LocalPlayerInputEvent[]> _queue = new();
        public int LocalFrame => 0;
        public void Dispose() => _queue.Clear();
        internal void Enqueue(LocalPlayerInputEvent input) => _queue.Enqueue([input]);
        public bool TryDequeue(out LocalPlayerInputEvent[] inputs)
        {
            inputs = _queue.Count > 0 ? _queue.Dequeue() : [];
            return inputs.Length > 0;
        }
    }

    private sealed class ProbeLog : AbilityKit.Core.Logging.ILogSink
    {
        public void Info(string message) { }
        public void Warning(string message) => Console.WriteLine("MOBA_PREDICTION_WARNING " + message);
        public void Error(string message) => Console.WriteLine("MOBA_PREDICTION_ERROR " + message);
        public void Exception(Exception exception, string? message = null) => Console.WriteLine("MOBA_PREDICTION_EXCEPTION " + message + " " + exception);
    }

    private static void CheckGuard(IWorld world) => Require(world.Services.Resolve<IWorldFrameGuard>().CanCommit, "Prediction world frame failed.");
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
