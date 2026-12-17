using System.Diagnostics;
using System.Text.Json;
using AbilityKit.Ability.Config;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Worlds.Blueprints;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Battle.Testing;
using AbilityKit.Game.Flow;
using AbilityKit.Orleans.Grains.Gameplays.Moba.Resources;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Room;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Core.Mathematics;
using MemoryPack;

internal sealed partial class MobaPredictionScenario
{
    /*
     * 真实 TCP 场景只负责传输、权威提交和证据；恢复与输入历史仍由唯一候选实现持有。
     * 受控配方在双方初始化前装配，不向共享战斗系统加入状态同步分支。
     */
    private async Task RunStateSkillAsync(MobaSmokeClient[] clients, WireCreateRoomRes room, WireRoomSnapshot battle,
        IReadOnlyDictionary<string, PlayerId> players, string root, CancellationToken token)
    {
        var localIndex = Enumerable.Range(0, Scenario.Actors.Count)
            .Single(i => !string.IsNullOrEmpty(Scenario.Actors[i].PlayerId));
        var player = uint.Parse(players[Scenario.Actors[localIndex].Alias].Value);
        var client = clients[localIndex];
        await client.SubscribeSkillRecoveryAsync(battle.BattleId, room.RoomId, battle.WorldId, player, Guid.NewGuid(), token);
        foreach (var peer in clients.Where(value => value != client))
            await peer.SubscribeStateSyncAsync(battle.BattleId, room.RoomId, token);
        var roster = battle.Players!.Select(value =>
        {
            var index = Enumerable.Range(0, Scenario.Actors.Count).Single(i => SpawnId(i) == value.SpawnPointId);
            var position = Scenario.Actors[index].Position!.Value;
            return new MobaPlayerLoadout(new PlayerId(value.PlayerId.ToString()), value.TeamId, value.HeroId,
                value.AttributeTemplateId, value.Level, value.BasicAttackSkillId, value.SkillIds!.ToArray(), value.SpawnPointId,
                hasSpawnPosition: 1, spawnX: position.X, spawnY: position.Y, spawnZ: position.Z, enableBrainOnSpawn: false);
        }).ToArray();
        var launch = new MobaBattleLaunchSpec(battle.BattleId, battle.BattleId, "skill-state-replica", MobaBattleWorldBlueprint.Type,
            "skill-state-replica", roster[localIndex].PlayerId, 1, 1, 0, 0, 0, Scenario.Seed, Scenario.TickRate, 0,
            MobaBattleLaunchMode.RoomFlow, MobaBattleLaunchSyncMode.StateSync, MobaBattleLaunchAuthorityMode.ClientPrediction, roster);
        var assets = new ServerMobaTextAssetLoader();
        using var replica = BuildWorld();
        var configs = replica.Services.Resolve<MobaConfigDatabase>();
        var settings = replica.Services.Resolve<LocalStateSyncSkillRecoverySettings>();
        var importer = replica.Services.Resolve<MobaLogicWorldStateImporter>();
        var materializer = new MobaAuthoritativeSnapshotState();
        var admission = new MobaSnapshotAdmission();
        admission.Reset(battle.WorldId);
        var samples = new List<object>();
        var recoverySamples = new List<object>();
        var activeRestores = 0;
        var runnerRestores = 0;
        var buffRestores = 0;
        var motionRestores = 0;
        var pendingReplay = 0;
        var corrections = 0;
        var publishedCorrections = 0;
        var withdrawnCorrections = 0;
        var historyCorrections = 0;
        var predictedBeforeConfirmation = 0;
        var rejectedWithdrawn = false;
        var expiredWithoutResurrection = false;
        var duplicateIgnored = false;
        var lateIgnored = false;
        var peerSawProjectile = false;
        var missingPreservedInputs = false;
        var resumedAfterMissing = false;
        var fullRecovered = false;
        var committedReceived = 0d;
        var committedRevision = 0L;
        var clockSamples = new List<object>();
        /*
         * 在独立且随后释放的世界完成一次正式施法，预热共享执行代码。
         * 不复用这个世界作为候选，也不把它的任何状态或通知带入联网会话。
         */
        using (var warmup = BuildWorld())
        {
            var actor = warmup.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder()[localIndex];
            var frame = (FrameTime)warmup.Services.Resolve<IFrameTime>();
            frame.StepTo(new FrameIndex(1), 1f / Scenario.TickRate);
            warmup.Tick(1f / Scenario.TickRate);
            frame.StepTo(new FrameIndex(2), 1f / Scenario.TickRate);
            var press = new SkillInputEvent(2, SkillInputPhase.Press, aimPos: new Vec3(100, 0, 120), aimDir: Vec3.Forward,
                targetFrame: 2, inputSequence: 1, entityVersion: warmup.Services.Resolve<MobaActorRegistry>().GetEntityVersion(actor));
            Require(warmup.Services.Resolve<SkillCastCoordinator>().TryHandleInputResult(actor, in press).Success,
                "Skill execution warmup failed.");
            warmup.Tick(1f / Scenario.TickRate);
        }
        const int legs = 4;
        try
        {
            for (var leg = 0; leg < legs; leg++)
            {
                var rejectedLeg = (leg & 1) != 0;
                using var preparedWorlds = new PreparedSkillWorlds();
                /*
                 * 装配不属于恢复语义。输入开始前有界预热四个互不共享状态的新世界，
                 * 仍由唯一候选消费各世界一次；此用例不把预热结果当成持续重建性能结论。
                 */
                for (var i = 0; i < 4; i++) preparedWorlds.Add(BuildWorld());
                var reset = await client.SubmitBattleInputAsync(battle.BattleId, battle.WorldId, player, 0,
                    MobaOpCodes.Input.DebugResetCooldowns, MobaGmInputCodec.SerializeResetCooldowns(), token);
                Require(reset.Success && !reset.ShouldResync, "Skill seed GM was rejected.");
                var seed = client.LastCommandSequence;
                /*
                 * 首次泛型序列化可能触发 JIT；在采样锚点之前准备测试输入字节，
                 * 不把编码冷启动耗时误算为本次配置的发送延迟。
                 */
                var sequence = seed + (UsesMovementBatch ? 2 : 1);
                var skillSequence = UsesMovementBatch && !SkillFirst ? sequence : seed + 1;
                var wireCommand = new SkillInputEvent(rejectedLeg && !UsesMovementBatch ? 0 : 2, SkillInputPhase.Press,
                    aimPos: new Vec3(100, 0, 120), aimDir: Vec3.Forward, inputSequence: skillSequence,
                    entityVersion: replica.Services.Resolve<MobaActorRegistry>().GetEntityVersion(
                        replica.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder()[localIndex]));
                /*
                 * 批次只允许合法槽位的 Press。拒绝分支注入过期中断代际，走原处理器
                 * 已有的确定性拒绝，不把未知施法失败改判为终结事实。
                 */
                if (rejectedLeg && UsesMovementBatch)
                {
                    wireCommand.PredictionKey = checked((int)skillSequence);
                    wireCommand.InterruptEpoch = int.MaxValue;
                }
                var wirePayload = MemoryPackSerializer.Serialize(wireCommand);
                Require((await client.RequestFullStateSyncAsync(battle.BattleId, room.RoomId, battle.WorldId, 0, token)).Accepted,
                    "Skill full baseline request was rejected.");
                (GatewayStateSyncSnapshot Raw, GatewayStateSyncSnapshot Full) initial;
                while (true)
                {
                    var push = await client.ReadSnapshotAsync(_ => true, token);
                    var committed = Commit(push);
                    if (committed is not { } value || !push.IsFullSnapshot || value.Raw.SkillRecovery is not { } proof ||
                        proof.TerminalThrough != seed) continue;
                    initial = value;
                    break;
                }
                /*
                 * 全量请求的应答与推送均经过真实收发延迟；等待应答期间可能已排入更新截面。
                 * 先连续提交现有队列，再从最新有效截面开始预测，避免以过时全量计算本地输入 Tick。
                 */
                while (client.TryReadSnapshot(out var queued))
                {
                    var committed = Commit(queued);
                    if (committed is { } latest && latest.Raw.SkillRecovery is { } latestProof && latestProof.TerminalThrough == seed)
                        initial = latest;
                }
                var initialProof = initial.Raw.SkillRecovery!.Value;
                var scope = new LocalStateSyncCastScope(1, battle.WorldId, initialProof.StreamGeneration,
                    client.StateInputGeneration, player, initialProof.ActorId, initialProof.EntityVersion);
                using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(in scope,
                    () => new LocalStateSyncBattleCastWorld(in scope, 1f / Scenario.TickRate, () =>
                    {
                        return preparedWorlds.Take() ?? BuildWorld();
                    },
                        projectileMask: settings.Mask), projectileMask: settings.Mask, movementEnabled: UsesMovementBatch);
                session.MeasureRecovery = true;
                var clockOptions = new LocalStateSyncPredictionClock.Options(1d / Scenario.TickRate, 1d / Scenario.TickRate, 1);
                var predictionClock = new LocalStateSyncPredictionClock(in scope, in clockOptions);
                long roundTripSequence = 0;
                Task<(double Rtt, double Received)>? roundTripPending = null;
                double lastRoundTrip = double.NegativeInfinity;
                var clockReady = false;
                Require(Adopt(initial) == LocalStateSyncCastResult.Published, "Initial skill candidate was not published: " + session.LastCandidateFailure);
                /*
                 * 首次候选恢复包含 JIT 和正式依赖绑定；其耗时不能转成虚假的网络领先量。
                 * 完成首次发布后再采用已到达的最新提交，后续恢复仍使用独立候选。
                 */
                for (var refresh = 0; refresh < 2; refresh++)
                {
                    (GatewayStateSyncSnapshot Raw, GatewayStateSyncSnapshot Full)? current = null;
                    while (client.TryReadSnapshot(out var queued))
                    {
                        var committed = Commit(queued);
                        if (committed is { } latest && latest.Raw.SkillRecovery is { } latestProof && latestProof.TerminalThrough == seed)
                            current = latest;
                    }
                    if (current is not { } fresh) break;
                    initial = fresh;
                    Require(Adopt(fresh) == LocalStateSyncCastResult.Published, "Refreshed skill candidate was not published.");
                }
                var preparationTimer = Stopwatch.StartNew();
                /* 正式内部时钟只消费本地往返样本和已提交快照入口，不读取网络工具配置或跨机 UTC。 */
                var firstRoundTrip = await client.SamplePredictionRoundTripAsync(token);
                predictionClock.ObserveRoundTrip(in scope, ++roundTripSequence, firstRoundTrip.Rtt, firstRoundTrip.Received);
                lastRoundTrip = firstRoundTrip.Received;
                while (client.TryReadSnapshot(out var freshPush))
                {
                    var committed = Commit(freshPush);
                    if (committed is { } fresh) initial = fresh;
                }
                Adopt(initial);
                clockReady = true;
                var initialDecision = predictionClock.Evaluate(NowSeconds(), session.ClockTick);
                Require(initialDecision.Available, "Initial state prediction clock is unavailable: " + initialDecision.Reason);
                /*
                 * 本用例需要明确覆盖未终结输入重演，不能依赖一次手势随机落在推送间隙。
                 * 在真实新推送到达而尚未交付恢复器的宿主边界采样输入；时钟仍只读取已提交锚点。
                 * 随后按原准入提交该推送，不制造、回读或重复采用旧修订。
                 */
                WireStateSyncSnapshotPush? inputBoundaryPush = null;
                var boundaryTimer = Stopwatch.StartNew();
                while (inputBoundaryPush == null && boundaryTimer.Elapsed < TimeSpan.FromSeconds(3))
                {
                    var push = await client.ReadSnapshotAsync(_ => true, token);
                    initialDecision = predictionClock.Evaluate(NowSeconds(), session.ClockTick);
                    if (initialDecision.Available && push.Frame > session.AuthorityTick &&
                        push.Frame < initialDecision.TargetTick && client.MapSnapshot(in push).SkillRecovery != null)
                        inputBoundaryPush = push;
                    else if (Commit(push) is { } boundary) { initial = boundary; Adopt(boundary); }
                }
                Require(inputBoundaryPush != null, "No fresh push boundary within the formal clock budget for pending replay.");
                /* 每次循环模拟一次宿主 Update，包含空 Tick 与本次输入的推进仍共享五步预算。 */
                while (session.ClockTick + 1 < initialDecision.TargetTick)
                {
                    var decision = predictionClock.Evaluate(NowSeconds(), session.ClockTick);
                    Require(decision.Available, "Prediction clock expired while preparing input.");
                    for (var step = 0; step < decision.Steps && session.ClockTick + 1 < decision.TargetTick; step++)
                        Require(session.Advance(session.ClockTick + 1, null), "Skill empty tick failed.");
                    await Task.Yield();
                }
                var command = new SkillInputEvent(2, SkillInputPhase.Press, aimPos: new Vec3(100, 0, 120), aimDir: Vec3.Forward,
                    targetFrame: session.ClockTick + 1, inputSequence: skillSequence, entityVersion: scope.EntityVersion);
                var moveSequence = SkillFirst ? sequence : seed + 1;
                var dx = (leg & 1) == 0 ? 1f : -1f;
                var moveCommand = new LocalStateSyncTickCommand(command.TargetFrame, moveSequence, scope.EntityVersion, dx, 0);
                var batchCommands = SkillFirst ? new[] { new LocalStateSyncTickCommand(in command), moveCommand } :
                    new[] { moveCommand, new LocalStateSyncTickCommand(in command) };
                Require((UsesMovementBatch ? session.AdvanceBatch(in scope, command.TargetFrame, batchCommands) :
                    session.Advance(command.TargetFrame, command)) && session.HasPrediction && HasActivity(session.Observation) &&
                    session.PendingCount == (UsesMovementBatch ? 2 : 1) && session.TerminalThrough == seed, "No projectile predicted before confirmation: " + session.LastCandidateFailure);
                predictedBeforeConfirmation++;
                var predictedFrames = new Dictionary<int, LocalStateSyncBattleCastObservation> { [session.ClockTick] = session.Observation };
                Console.WriteLine($"MOBA_STATE_SKILL_INPUT Leg={leg} Anchor={initial.Full.Frame} Boundary={inputBoundaryPush.Value.Frame} InputTick={command.TargetFrame} Sequence={sequence} TickMs={preparationTimer.ElapsedMilliseconds}");
                /*
                 * 交替在测试传输边界注入确定性拒绝，验证权威拒绝后不会复活旧预测。
                 * 重演始终保留原输入；它不发送 RPC，也不读取这份故障注入载荷。
                 */
                Require(wireCommand.EntityVersion == scope.EntityVersion, "Prepared skill input belongs to another actor generation.");
                wireCommand.TargetFrame = command.TargetFrame;
                wirePayload = MemoryPackSerializer.Serialize(wireCommand);
                var moveWire = new MobaStateSyncBatchCommand { Sequence = moveSequence, InputOpCode = MobaOpCodes.Input.Move,
                    Payload = MobaMoveCodec.Serialize(dx, 0) };
                var pressWire = new MobaStateSyncBatchCommand { Sequence = skillSequence, InputOpCode = MobaOpCodes.Input.SkillInput,
                    Payload = wirePayload };
                var wireBatch = SkillFirst ? new[] { pressWire, moveWire } : new[] { moveWire, pressWire };
                var submitted = UsesMovementBatch ? client.SubmitStateBatchAsync(battle.BattleId, room.RoomId, battle.WorldId,
                    player, scope.ActorId, scope.EntityVersion, command.TargetFrame, wireBatch, token) :
                    client.SubmitBattleInputAsync(battle.BattleId, battle.WorldId, player, command.TargetFrame,
                        MobaOpCodes.Input.SkillInput, wirePayload, token);
                /*
                 * 成功输入后经同一受延迟连接请求全量，让短弹体的活动期也覆盖正式全量路径。
                 * 不等待应答阻塞预测时钟；服务器仍决定请求准入和实际推送 Tick。
                 */
                var activeFullRequest = rejectedLeg ? null : client.RequestFullStateSyncAsync(
                    battle.BattleId, room.RoomId, battle.WorldId, session.AuthorityTick, token);
                Console.WriteLine($"MOBA_STATE_SKILL_PREPARE Leg={leg} Ms={preparationTimer.ElapsedMilliseconds}");
                Require(client.LastCommandSequence == sequence, "Skill prediction and wire sequences diverged.");
                var timer = Stopwatch.StartNew();
                var terminalObserved = false;
                var emptyAfterTerminal = 0;
                var requestedFull = false;
                var legFullCommitted = false;
                var legFullRecovered = false;
                var legActiveRestored = false;
                var batchRetried = false;
                Task? batchRetry = null;
                (GatewayStateSyncSnapshot Raw, GatewayStateSyncSnapshot Full)? priorDelivery = null;
                /* 观察窗覆盖冷装配和多次全量往返；不改变正式时钟的 500ms 静默门限。 */
                while (timer.Elapsed < TimeSpan.FromSeconds(30))
                {
                    token.ThrowIfCancellationRequested();
                    if (UsesMovementBatch && !batchRetried && submitted.IsCompleted)
                    {
                        var original = await submitted;
                        Require(original.Success && !original.ShouldResync, "Skill batch admission failed: " + original.Message);
                        /*
                         * 重试应答不阻塞推送消费和 Update；否则一个真实往返就会让尚未终结的
                         * 可重演截面积压，并在后面的合并中被已终结快照覆盖。
                         */
                        batchRetry = VerifyBatchRetryAsync();
                        batchRetried = true;

                        async Task VerifyBatchRetryAsync()
                        {
                            var retry = await client.SubmitStateBatchAsync(battle.BattleId, room.RoomId, battle.WorldId, player,
                                scope.ActorId, scope.EntityVersion, command.TargetFrame, wireBatch, token, retry: true);
                            Require(retry.Success && retry.AcceptedFrame == original.AcceptedFrame && retry.CurrentFrame == original.CurrentFrame,
                                "Whole batch retry changed its original admission fact.");
                        }
                    }
                    if (roundTripPending?.IsCompleted == true)
                    {
                        var sample = await roundTripPending;
                        predictionClock.ObserveRoundTrip(in scope, ++roundTripSequence, sample.Rtt, sample.Received);
                        lastRoundTrip = sample.Received;
                        roundTripPending = null;
                    }
                    if (roundTripPending == null && NowSeconds() - lastRoundTrip >= 1)
                        roundTripPending = client.SamplePredictionRoundTripAsync(token);
                    (GatewayStateSyncSnapshot Raw, GatewayStateSyncSnapshot Full)? newest = null;
                    for (var drained = 0; drained < 256; drained++)
                    {
                        WireStateSyncSnapshotPush push;
                        if (inputBoundaryPush is { } boundaryPush) { push = boundaryPush; inputBoundaryPush = null; }
                        else if (!client.TryReadSnapshot(out push)) break;
                        var committed = Commit(push);
                        if (committed is { })
                        {
                            newest = committed;
                            legFullCommitted |= requestedFull && push.IsFullSnapshot;
                            /* 尚未终结且早于输入 Tick 的截面必须先交给正式恢复器，不能合并掉重演证据。 */
                            if (session.PendingCount > 0 && committed is { } pending &&
                                pending.Raw.SkillRecovery is { } pendingProof && pendingProof.TerminalThrough < sequence &&
                                pending.Full.Frame < command.TargetFrame) break;
                            /*
                             * 合并积压快照时保留首次已终结的在途截面作为采样边界。
                             * 在这里停止继续提交；本次采用的仍是最新已提交权威，
                             * 下一轮再提交队列后续项，不能先提交到期状态再回头恢复旧截面。
                             */
                            if (!legActiveRestored && committed is { } active &&
                                active.Raw.SkillRecovery is { } activeProof && activeProof.TerminalThrough == sequence &&
                                HasAuthoritativeActivity(active.Raw)) break;
                        }
                    }
                    if (newest is { } delivery && delivery.Raw.SkillRecovery is { } proof)
                    {
                        var adoptTimer = Stopwatch.StartNew();
                        var before = session.Observation;
                        var hadPrediction = session.HasPrediction;
                        var omitSection = leg == 1 && session.PendingCount == (UsesMovementBatch ? 2 : 1) && !missingPreservedInputs;
                        var pendingBefore = session.PendingCount;
                        var throughBefore = session.TerminalThrough;
                        var result = omitSection ? Adopt((WithoutSection(delivery.Raw), WithoutSection(delivery.Full))) : Adopt(delivery);
                        if (omitSection)
                            missingPreservedInputs = result == LocalStateSyncCastResult.AuthorityOnly &&
                                session.PendingCount == pendingBefore && session.TerminalThrough == throughBefore && !session.HasPrediction;
                        var changedFlight = DifferentActivity(before, session.Observation);
                        if (hadPrediction && changedFlight)
                        {
                            corrections++;
                            if (result == LocalStateSyncCastResult.Published) publishedCorrections++;
                            else if (!session.HasPrediction) withdrawnCorrections++;
                        }
                        Console.WriteLine($"MOBA_STATE_SKILL_SAMPLE Leg={leg} Tick={proof.Tick} Terminal={proof.TerminalThrough} Local={session.ClockTick} Result={result} AdoptMs={adoptTimer.ElapsedMilliseconds} Clock={predictionClock.LastDecision.Reason}");
                        if (result == LocalStateSyncCastResult.Published)
                        {
                            var authoritative = Read(delivery);
                            /*
                             * 短寿命弹体可能在当前显示刻已到期；仍按同一权威 Tick 比较保存的预测，
                             * 不用两个不同 Tick 的坐标变化冒充校正，也不把收到坐标本身当作通过。
                             */
                            if (predictedFrames.TryGetValue(proof.Tick, out var predictedAtAuthority) &&
                                DifferentActivity(predictedAtAuthority, authoritative.Cut.Observe()))
                            {
                                historyCorrections++;
                                corrections++;
                            }
                            if (HasActivity(authoritative.Cut.Observe()))
                            {
                                var activity = authoritative.Cut.Observe();
                                if (activity.RunnerCount > 0) runnerRestores++;
                                if (activity.BuffCount > 0) buffRestores++;
                                if (activity.MotionCount > 0) motionRestores++;
                                activeRestores++;
                                legActiveRestored = true;
                            }
                            pendingReplay += session.LastReplay.Sum(step => step.Commands.Count);
                            duplicateIgnored |= Adopt(delivery) == LocalStateSyncCastResult.Ignored;
                            if (priorDelivery is { } late)
                            {
                                var publishedWorld = session.PublishedWorld;
                                var pendingCount = session.PendingCount;
                                var terminalThrough = session.TerminalThrough;
                                lateIgnored |= Adopt(late) == LocalStateSyncCastResult.Ignored &&
                                    ReferenceEquals(publishedWorld, session.PublishedWorld) &&
                                    pendingCount == session.PendingCount && terminalThrough == session.TerminalThrough;
                            }
                            resumedAfterMissing |= missingPreservedInputs;
                            terminalObserved |= proof.TerminalThrough == sequence && session.PendingCount == 0;
                            if (terminalObserved && !HasActivity(authoritative.Cut.Observe()) && !HasActivity(session.Observation))
                                emptyAfterTerminal++;
                            else emptyAfterTerminal = 0;
                            if (rejectedLeg && terminalObserved && !HasActivity(session.Observation)) rejectedWithdrawn = true;
                            if (!rejectedLeg && emptyAfterTerminal >= 3) expiredWithoutResurrection = true;
                            legFullRecovered |= legFullCommitted;
                        }
                        priorDelivery = delivery;
                        samples.Add(new { Leg = leg, proof.Tick, proof.SnapshotId, proof.TerminalThrough, LocalTick = session.ClockTick,
                            Result = result.ToString(), session.PendingCount, Flight = session.Observation.Flight?.ActorId,
                            MotionCount = session.Observation.MotionCount, Position = new { session.Observation.Position.X, session.Observation.Position.Y, session.Observation.Position.Z },
                            RunnerCount = session.Observation.RunnerCount, BuffCount = session.Observation.BuffCount,
                            AuthorityExecution = UsesFiniteExecution ? JsonSerializer.SerializeToElement(Execution(proof.CopySection()),
                                new JsonSerializerOptions { IncludeFields = true }) : (JsonElement?)null,
                            AuthorityMotion = UsesFiniteMotion ? JsonSerializer.SerializeToElement(MobaSkillRecoveryMotionCodec.Decode(MobaSkillRecoveryCharacterCodec.Decode(proof.CopySection()).Baseline),
                                new JsonSerializerOptions { IncludeFields = true }) : (JsonElement?)null,
                            PredictedMotion = UsesFiniteMotion && session.PublishedWorld is LocalStateSyncBattleCastWorld published
                                ? ObserveMotion((EntitasWorld)published.ProjectionWorld) : null,
                            Failure = session.LastCandidateFailure?.ToString(), ReplayedInputs = session.LastReplay.Sum(step => step.Commands.Count),
                            ChangedFlight = changedFlight, BeforeFlight = before.Flight?.ActorId, HadPrediction = hadPrediction,
                            HasPrediction = session.HasPrediction });
                        File.WriteAllText(Path.Combine(root, "state-skill-samples.json"), JsonSerializer.Serialize(samples));
                    }
                    else if (newest is { } withoutSection) Adopt(withoutSection);
                    foreach (var peer in clients.Where(value => value != client))
                        while (peer.TryReadSnapshot(out var peerPush))
                        {
                            if (UsesFiniteExecution)
                            {
                                var mappedPeer = peer.MapSnapshot(in peerPush);
                                var baseline = MobaStateSyncPlayerBaselineCodec.Decode(mappedPeer.PlayerSkillBaseline);
                                peerSawProjectile |= MobaSkillStateSnapshotCodec.Deserialize(baseline.Skills).Any(skill =>
                                    skill.ActorId == scope.ActorId && skill.Slot == 2 && skill.CooldownRemainingMs > 0);
                                continue;
                            }
                            peerSawProjectile |= peerPush.Actors?.Any(actor => UsesFiniteMotion
                                ? actor.ActorId == scope.ActorId && (Math.Abs(actor.VelocityX) > .01f || Math.Abs(actor.VelocityZ) > .01f)
                                : actor.Kind == (int)SpawnEntityKind.Projectile) == true;
                        }
                    if (terminalObserved && emptyAfterTerminal >= 3 && !requestedFull)
                    {
                        Require((await client.RequestFullStateSyncAsync(battle.BattleId, room.RoomId, battle.WorldId,
                            session.AuthorityTick, token)).Accepted, "Skill active full recovery request failed.");
                        requestedFull = true;
                    }
                    if (legFullRecovered && emptyAfterTerminal >= 4 && submitted.IsCompleted) break;
                    var tickDecision = predictionClock.Evaluate(NowSeconds(), session.ClockTick);
                    if (!tickDecision.Available) session.Suspend();
                    else for (var step = 0; step < tickDecision.Steps; step++)
                    {
                        Require(session.Advance(session.ClockTick + 1, null), "Skill live tick failed.");
                        if (session.HasPrediction) predictedFrames[session.ClockTick] = session.Observation;
                    }
                    clockSamples.Add(new { Leg = leg, Completed = session.AuthorityTick, Local = session.ClockTick,
                        Target = tickDecision.TargetTick, Steps = tickDecision.Steps, Pause = tickDecision.Reason.ToString(),
                        RttSample = roundTripSequence, SinceRoundTrip = NowSeconds() - lastRoundTrip });
                    await Task.Delay(5, token);
                }
                var response = await submitted;
                Require(response.Success && !response.ShouldResync, "Skill transport admission failed: " + response.Message);
                Require(!UsesMovementBatch || batchRetried, "Whole batch retry was not observed.");
                if (batchRetry != null) await batchRetry;
                if (activeFullRequest != null)
                    Require((await activeFullRequest).Accepted, "Skill active-flight full baseline request was rejected.");
                File.WriteAllText(Path.Combine(root, "state-skill-samples.json"), JsonSerializer.Serialize(samples));
                Require(terminalObserved && session.HasPrediction && session.PendingCount == 0 && !HasActivity(session.Observation),
                    $"Skill leg {leg} did not converge; terminal={terminalObserved}, failure={session.LastCandidateFailure}.");
                Require(legFullRecovered, $"Skill leg {leg} did not recover after its requested full baseline.");
                fullRecovered = leg == 0 ? legFullRecovered : fullRecovered && legFullRecovered;

                (LocalStateSyncCastStamp Stamp, LocalStateSyncBattleCastCut Cut, LocalStateSyncCastTerminalProof Terminal) Read(
                    (GatewayStateSyncSnapshot Raw, GatewayStateSyncSnapshot Full) value) =>
                    LocalStateSyncBattleRosterCut.ReadCommittedNetwork(in value.Raw, in value.Full, in scope, configs,
                        settings.Fingerprint, settings.Mask, 2, 3);
                LocalStateSyncCastResult Adopt((GatewayStateSyncSnapshot Raw, GatewayStateSyncSnapshot Full) value)
                {
                    var deliveryStart = Stopwatch.GetTimestamp();
                    if (value.Raw.SnapshotId == committedRevision)
                        predictionClock.ObserveSnapshot(in scope, value.Raw.SnapshotId, value.Full.Frame, committedReceived);
                    if (value.Raw.SkillRecovery == null)
                    {
                        var rejected = false;
                        try { Read(value); }
                        catch (InvalidOperationException) { rejected = true; }
                        Require(rejected, "Missing skill section was accepted as complete coverage.");
                        var stamp = new LocalStateSyncCastStamp(in scope, value.Full.Frame, value.Raw.SnapshotId);
                        var row = value.Full.Actors.Single(actor => actor.ActorId == scope.ActorId);
                        var state = new MobaActorStateImport(row.ActorId, row.X, row.Y, row.Z, row.Rotation,
                            row.Hp, row.HpMax, row.TeamId, row.Kind, roster[localIndex].HeroId, checked((int)player));
                        var cut = new LocalStateSyncBattleCastCut(stamp.Tick, state, default);
                        var authorityAnchor = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
                            in stamp, cut, cut.Observe());
                        return Record(session.Adopt(in authorityAnchor, null, withdrawPreviousOnFailure: true));
                    }
                    var decoded = Read(value);
                    var anchor = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
                        in decoded.Stamp, decoded.Cut, decoded.Cut.Observe());
                    var allowed = !clockReady || predictionClock.Evaluate(NowSeconds(), session.ClockTick).Available;
                    return Record(session.Adopt(in anchor, decoded.Terminal, retainPredictionUntilReady: allowed,
                        withdrawPreviousOnFailure: true, allowPrediction: allowed));

                    LocalStateSyncCastResult Record(LocalStateSyncCastResult result)
                    {
                        var deliveryEnd = Stopwatch.GetTimestamp();
                        var timing = result == LocalStateSyncCastResult.Published ? session.LastRecoveryTiming : null;
                        var milliseconds = 1000d / Stopwatch.Frequency;
                        recoverySamples.Add(new
                        {
                            Leg = leg, Revision = value.Raw.SnapshotId, AuthorityTick = value.Full.Frame,
                            TargetTick = session.ClockTick, Result = result.ToString(),
                            FailureStage = result == LocalStateSyncCastResult.Ignored ? null : session.LastRecoveryFailure.ToString(),
                            Failure = result == LocalStateSyncCastResult.Ignored ? null : session.LastCandidateFailure?.Message,
                            PendingInputs = session.PendingCount, RetainedTicks = session.RetainedTickCount,
                            DeliveryMs = (deliveryEnd - deliveryStart) * milliseconds,
                            CreateMs = timing?.Create * milliseconds, RestoreIncludingCreateMs = timing?.Restore * milliseconds,
                            ReplayMs = timing?.Replay * milliseconds, ReplayTicks = timing?.ReplayTicks,
                            PublishMs = timing?.Publish * milliseconds, ReleaseMs = timing?.Release * milliseconds,
                        });
                        return result;
                    }
                }
            }
        }
        finally
        {
            /* 失败也保留真实时钟暂停与恢复成本，不能只留下通过样本。 */
            File.WriteAllText(Path.Combine(root, "state-skill-clock.json"), JsonSerializer.Serialize(clockSamples));
            File.WriteAllText(Path.Combine(root, "state-skill-recovery.json"), JsonSerializer.Serialize(new
            {
                Scope = "controlled same-machine scenario; successful candidate timing only; prepared worlds exclude prior assembly cost",
                Samples = recoverySamples,
            }));
        }
        Require(predictedBeforeConfirmation == legs && activeRestores > 0 && pendingReplay > 0 && corrections > 0 &&
            rejectedWithdrawn && expiredWithoutResurrection && duplicateIgnored && lateIgnored && missingPreservedInputs &&
            resumedAfterMissing && fullRecovered && peerSawProjectile,
            $"Skill evidence incomplete: active={activeRestores}, pendingReplay={pendingReplay}, corrections={corrections}, " +
            $"rejected={rejectedWithdrawn}, expired={expiredWithoutResurrection}, duplicate={duplicateIgnored}, " +
            $"late={lateIgnored}, missing={missingPreservedInputs}, resumed={resumedAfterMissing}, full={fullRecovered}, peer={peerSawProjectile}.");
        if (UsesFiniteExecution)
            Require((Tags.Contains("skill-execution-buff-only") || runnerRestores > 0) &&
                (Tags.Contains("skill-execution-pipeline-only") || buffRestores > 0) &&
                (!Tags.Contains("skill-execution-motion") || motionRestores > 0),
                $"Execution domain sample missing: runner={runnerRestores}, buff={buffRestores}, motion={motionRestores}.");
        File.WriteAllText(Path.Combine(root, "state-skill-verdict.json"), JsonSerializer.Serialize(new
        {
            Passed = true, Transport = "loopback TCP", ClientConnections = clients.Length,
            Scope = UsesMovementBatch ? "N4-B-P atomic moving batch and complete v4 recovery" : UsesFiniteExecution ? "N3-A finite committed Pipeline and timed self Buff, optional N2 Motion" :
                UsesFiniteMotion ? "N2-A fixed roles; finite managed motion; complete unit collision coverage" : "N1 fixed roles; zero or one finite straight projectile; no hit dependencies",
            MovementBatch = UsesMovementBatch, SkillFirst = SkillFirst,
            RunnerRestores = runnerRestores, BuffRestores = buffRestores, MotionRestores = motionRestores,
            PeerSawSkillCooldown = UsesFiniteExecution && peerSawProjectile,
            settings.Fingerprint, PredictedBeforeConfirmation = predictedBeforeConfirmation, ActiveRestores = activeRestores,
            PendingReplay = pendingReplay, Corrections = corrections, PublishedCorrections = publishedCorrections,
            WithdrawnCorrections = withdrawnCorrections, HistoryCorrections = historyCorrections, RejectedWithdrawn = rejectedWithdrawn,
            ExpiredWithoutResurrection = expiredWithoutResurrection, DuplicateIgnored = duplicateIgnored,
            LateIgnored = lateIgnored, MissingSectionPreservedInputs = missingPreservedInputs, ResumedAfterMissing = resumedAfterMissing,
            FullRecovered = fullRecovered, PeerSawProjectile = UsesStraightFlight && peerSawProjectile, PeerSawMotion = UsesFiniteMotion && peerSawProjectile
        }));
        client.ExportNetworkEvidence(Path.Combine(root, "state-skill-network-evidence.json"));
        Console.WriteLine($"MOBA_STATE_SKILL_PREDICTION_VERIFIED Active={activeRestores} PendingReplay={pendingReplay} Corrections={corrections}");

        MobaSkillRecoveryPayloadV3 Execution(byte[] bytes)
        {
            bytes = MobaSkillRecoveryCharacterCodec.Decode(bytes).Baseline;
            if (!UsesMovementBatch) return MobaSkillRecoveryExecutionCodec.Decode(bytes);
            var complete = MobaSkillRecoveryMovementCodec.Decode(bytes);
            return MobaSkillRecoveryMovementCodec.ProjectExecution(in complete);
        }

        bool DifferentActivity(LocalStateSyncBattleCastObservation left, LocalStateSyncBattleCastObservation right) =>
            UsesFiniteExecution ? left.RunnerCount != right.RunnerCount || left.BuffCount != right.BuffCount ||
                left.MotionCount != right.MotionCount || !left.Position.Equals(right.Position) :
            UsesFiniteMotion ? left.MotionCount != right.MotionCount || !left.Position.Equals(right.Position) :
            left.Flight.HasValue != right.Flight.HasValue || left.Flight is { } a && right.Flight is { } b &&
                (a.ActorId != b.ActorId || !a.Pose.Equals(b.Pose));

        bool HasActivity(LocalStateSyncBattleCastObservation observation) => UsesFiniteExecution
            ? observation.RunnerCount + observation.BuffCount + observation.MotionCount > 0 :
            UsesFiniteMotion ? observation.MotionCount > 0 : observation.Flight.HasValue;
        bool HasAuthoritativeActivity(GatewayStateSyncSnapshot snapshot) => UsesFiniteExecution
            ? snapshot.SkillRecovery is { } executionProof && Execution(executionProof.CopySection()).Continuous.Length > 0
            : UsesFiniteMotion
            ? snapshot.SkillRecovery is { } proof && MobaSkillRecoveryMotionCodec.Decode(MobaSkillRecoveryCharacterCodec.Decode(proof.CopySection()).Baseline).Sources.Length > 0
            : snapshot.Actors.Any(actor => actor.Kind == (int)SpawnEntityKind.Projectile);

        object ObserveMotion(EntitasWorld world)
        {
            var runtimes = world.Services.Resolve<MobaContinuousManager>().GetAllContinuous().OfType<MobaMotionContinuousRuntime>().ToArray();
            var sources = runtimes.Select(runtime => LocalStateSyncMotionValues.Write(runtime.CaptureStateSyncMotion())).ToArray();
            var actors = world.Services.Resolve<MobaActorRegistry>();
            return new {
                Tick = world.Services.Resolve<IFrameTime>().Frame.Value,
                Sources = JsonSerializer.SerializeToElement(sources, new JsonSerializerOptions { IncludeFields = true }),
                Actors = actors.CopyActorIdsInOrder().Select(id => {
                    actors.TryGet(id, out var actor);
                    var motion = actor.motion;
                    return new { ActorId = id, motion.State.Time,
                        Velocity = new[] { motion.State.Velocity.X, motion.State.Velocity.Y, motion.State.Velocity.Z },
                        Desired = new[] { motion.Output.DesiredDelta.X, motion.Output.DesiredDelta.Y, motion.Output.DesiredDelta.Z },
                        Applied = new[] { motion.Output.AppliedDelta.X, motion.Output.AppliedDelta.Y, motion.Output.AppliedDelta.Z },
                        Order = motion.Pipeline.CaptureSourceOrder().Select(source => Array.FindIndex(runtimes,
                            runtime => ReferenceEquals(runtime.LocalMotionSource, source))).ToArray() };
                }).ToArray()
            };
        }

        (GatewayStateSyncSnapshot Raw, GatewayStateSyncSnapshot Full)? Commit(WireStateSyncSnapshotPush push)
        {
            var received = NowSeconds();
            var mapped = client.MapSnapshot(in push);
            if (!mapped.UsesFixedBaseline) return null;
            var status = materializer.PrepareFixed(in mapped, out var full);
            if (status == MobaSnapshotAdmissionStatus.StaleOrDuplicate) return null;
            Require(status == MobaSnapshotAdmissionStatus.Accepted && admission.CheckFixed(in mapped).Accepted,
                "Skill authority baseline was not admissible: " + status);
            var values = full.Actors.Select(actor => new MobaActorStateImport(actor.ActorId, actor.X, actor.Y, actor.Z,
                actor.Rotation, actor.Hp, actor.HpMax, actor.TeamId, actor.Kind, actor.Code, actor.OwnerNetId)).ToArray();
            Require(importer.Import(values, full.Frame, true).Failed == 0, "Skill authority import failed.");
            Require(admission.CommitFixed(in mapped).Accepted, "Skill authority commit failed.");
            materializer.CommitFixed(in mapped, in full);
            committedReceived = received;
            committedRevision = mapped.SnapshotId;
            return (mapped, full);
        }

        static double NowSeconds() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

        EntitasWorld BuildWorld()
        {
            var buildTimer = Stopwatch.StartNew();
            var options = new WorldCreateOptions(new WorldId("skill-candidate-" + Guid.NewGuid().ToString("N")), MobaBattleWorldBlueprint.Type);
            options.ServiceBuilder = WorldServiceContainerFactory.CreateDefaultOnly();
            options.ServiceBuilder.RegisterInstance<ITextAssetLoader>(assets);
            options.ServiceBuilder.RegisterInstance<ITextAssetDirectoryLoader>(assets);
            options.ServiceBuilder.RegisterInstance(launch.ToWorldInitData(MobaWorldBootstrapModule.InitOpCode));
            options.Modules.Add(NetworkSkillRecipe());
            new MobaBattleWorldBlueprint().Configure(options);
            var world = new EntitasWorld(options);
            try { world.Initialize(); Console.WriteLine($"MOBA_STATE_SKILL_WORLD_BUILD Ms={buildTimer.ElapsedMilliseconds}"); return world; }
            catch { world.Dispose(); throw; }
        }

        static GatewayStateSyncSnapshot WithoutSection(in GatewayStateSyncSnapshot value) => new(value.WorldId,
            value.Frame, value.Timestamp, value.IsFullSnapshot, value.Actors, value.SchemaVersion, value.RemovedActorIds,
            value.EventWatermark, value.EventEpoch, value.PayloadOpCode, value.Payload, value.ServerTicks,
            value.UsesFixedBaseline, value.StateStreamGeneration, value.SnapshotId, value.BaseSnapshotId,
            value.PresentationCueBaseline, value.ActorIndicatorBaseline, value.ShieldStateBaseline,
            value.MovementProof, value.PlayerSkillBaseline);
    }

    private sealed class PreparedSkillWorlds : IDisposable
    {
        private readonly Queue<EntitasWorld> _worlds = new();
        internal void Add(EntitasWorld world) => _worlds.Enqueue(world);
        internal EntitasWorld? Take() => _worlds.TryDequeue(out var world) ? world : null;
        public void Dispose() { while (_worlds.TryDequeue(out var world)) world.Dispose(); }
    }
}
