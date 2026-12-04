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
        var activeRestores = 0;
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
            var sequence = seed + 1;
            var wireCommand = new SkillInputEvent(rejectedLeg ? 0 : 2, SkillInputPhase.Press,
                aimPos: new Vec3(100, 0, 120), aimDir: Vec3.Forward, inputSequence: sequence,
                entityVersion: replica.Services.Resolve<MobaActorRegistry>().GetEntityVersion(
                    replica.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder()[localIndex]));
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
                    projectileMask: settings.Mask), projectileMask: settings.Mask);
            session.MeasureRecovery = true;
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
            /*
             * 本地可控双进程共享系统时间，拒绝用例按截面年龄估算当前权威刻并领先两刻。
             * 成功用例分别提前十六刻观察 pending 重演、提前两刻捕获短寿命弹体的在途截面。
             * 这是两个显式采样窗口，不是生产客户端的时钟同步策略。
             */
            var ageMs = (DateTime.UtcNow.Ticks - initial.Raw.ServerTicks) / (double)TimeSpan.TicksPerMillisecond;
            Require(ageMs >= 0 && ageMs < 5000, "Skill sample anchor has no usable local server clock.");
            var lead = leg == 0 ? 16 : leg == 2 ? 2 : (int)Math.Ceiling(ageMs * Scenario.TickRate / 1000d) + 2;
            for (var i = 0; i < lead; i++) Require(session.Advance(session.ClockTick + 1, null), "Skill empty tick failed.");
            var command = new SkillInputEvent(2, SkillInputPhase.Press, aimPos: new Vec3(100, 0, 120), aimDir: Vec3.Forward,
                targetFrame: session.ClockTick + 1, inputSequence: sequence, entityVersion: scope.EntityVersion);
            Require(session.Advance(command.TargetFrame, command) && session.HasPrediction && session.Observation.Flight.HasValue &&
                session.PendingCount == 1 && session.TerminalThrough == seed, "No projectile predicted before confirmation: " + session.LastCandidateFailure);
            predictedBeforeConfirmation++;
            var predictedFrames = new Dictionary<int, LocalStateSyncBattleCastObservation> { [session.ClockTick] = session.Observation };
            Console.WriteLine($"MOBA_STATE_SKILL_INPUT Leg={leg} Anchor={initial.Full.Frame} InputTick={command.TargetFrame} Sequence={sequence} TickMs={preparationTimer.ElapsedMilliseconds}");
            /*
             * 交替在测试传输边界注入不在装载中的槽位，验证权威拒绝后不会复活旧预测。
             * 重演始终保留原输入；它不发送 RPC，也不读取这份故障注入载荷。
             */
            Require(wireCommand.EntityVersion == scope.EntityVersion, "Prepared skill input belongs to another actor generation.");
            var submitted = client.SubmitBattleInputAsync(battle.BattleId, battle.WorldId, player, 0,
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
            var clockStart = session.ClockTick;
            var terminalObserved = false;
            var emptyAfterTerminal = 0;
            var requestedFull = false;
            var legFullCommitted = false;
            var legFullRecovered = false;
            var legActiveRestored = false;
            (GatewayStateSyncSnapshot Raw, GatewayStateSyncSnapshot Full)? priorDelivery = null;
            while (timer.Elapsed < TimeSpan.FromSeconds(15))
            {
                token.ThrowIfCancellationRequested();
                /*
                 * 测试时钟最多领先已提交权威二十四刻，为会话三十二刻历史留出余量。
                 * 本机服务器低于目标帧率时暂停领先，避免墙钟持续推进制造永久历史缺口。
                 * 不扩大恢复预算；超窗口拒绝仍由独立合同用例覆盖。
                 */
                var targetTick = Math.Min(clockStart + (int)(timer.Elapsed.TotalSeconds * Scenario.TickRate),
                    session.AuthorityTick + 24);
                while (session.ClockTick < targetTick)
                {
                    Require(session.Advance(session.ClockTick + 1, null), "Skill live tick failed.");
                    if (session.HasPrediction) predictedFrames[session.ClockTick] = session.Observation;
                }
                (GatewayStateSyncSnapshot Raw, GatewayStateSyncSnapshot Full)? newest = null;
                for (var drained = 0; drained < 256 && client.TryReadSnapshot(out var push); drained++)
                {
                    var committed = Commit(push);
                    if (committed is { })
                    {
                        newest = committed;
                        legFullCommitted |= requestedFull && push.IsFullSnapshot;
                        /*
                         * 合并积压快照时保留首次已终结的在途截面作为采样边界。
                         * 在这里停止继续提交；本次采用的仍是最新已提交权威，
                         * 下一轮再提交队列后续项，不能先提交到期状态再回头恢复旧截面。
                         */
                        if (!legActiveRestored && committed is { } active &&
                            active.Raw.SkillRecovery is { } activeProof && activeProof.TerminalThrough == sequence &&
                            active.Full.Actors.Any(actor => actor.Kind == (int)SpawnEntityKind.Projectile)) break;
                    }
                }
                if (newest is { } delivery && delivery.Raw.SkillRecovery is { } proof)
                {
                    var adoptTimer = Stopwatch.StartNew();
                    var before = session.Observation;
                    var hadPrediction = session.HasPrediction;
                    var omitSection = leg == 1 && session.PendingCount == 1 && !missingPreservedInputs;
                    var pendingBefore = session.PendingCount;
                    var throughBefore = session.TerminalThrough;
                    var result = omitSection ? Adopt((WithoutSection(delivery.Raw), WithoutSection(delivery.Full))) : Adopt(delivery);
                    if (omitSection)
                        missingPreservedInputs = result == LocalStateSyncCastResult.AuthorityOnly &&
                            session.PendingCount == pendingBefore && session.TerminalThrough == throughBefore && !session.HasPrediction;
                    var changedFlight = before.Flight.HasValue != session.Observation.Flight.HasValue ||
                        before.Flight is { } old && session.Observation.Flight is { } next && !old.Pose.Equals(next.Pose);
                    if (hadPrediction && changedFlight)
                    {
                        corrections++;
                        if (result == LocalStateSyncCastResult.Published) publishedCorrections++;
                        else if (!session.HasPrediction) withdrawnCorrections++;
                    }
                    Console.WriteLine($"MOBA_STATE_SKILL_SAMPLE Leg={leg} Tick={proof.Tick} Terminal={proof.TerminalThrough} Local={session.ClockTick} Result={result} AdoptMs={adoptTimer.ElapsedMilliseconds} AgeMs={(DateTime.UtcNow.Ticks - delivery.Raw.ServerTicks) / TimeSpan.TicksPerMillisecond}");
                    if (result == LocalStateSyncCastResult.Published)
                    {
                        var authoritative = Read(delivery);
                        /*
                         * 短寿命弹体可能在当前显示刻已到期；仍按同一权威 Tick 比较保存的预测，
                         * 不用两个不同 Tick 的坐标变化冒充校正，也不把收到坐标本身当作通过。
                         */
                        if (predictedFrames.TryGetValue(proof.Tick, out var predictedAtAuthority) &&
                            DifferentFlight(predictedAtAuthority, authoritative.Cut.Observe()))
                        {
                            historyCorrections++;
                            corrections++;
                        }
                        if (authoritative.Cut.Projectile.Observation.HasValue)
                        {
                            activeRestores++;
                            legActiveRestored = true;
                        }
                        pendingReplay += session.LastReplay.Count(step => step.Input.HasValue);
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
                        if (terminalObserved && !authoritative.Cut.Projectile.Observation.HasValue && !session.Observation.Flight.HasValue)
                            emptyAfterTerminal++;
                        else emptyAfterTerminal = 0;
                        if (rejectedLeg && terminalObserved && !session.Observation.Flight.HasValue) rejectedWithdrawn = true;
                        if (!rejectedLeg && emptyAfterTerminal >= 3) expiredWithoutResurrection = true;
                        legFullRecovered |= legFullCommitted;
                    }
                    priorDelivery = delivery;
                    samples.Add(new { Leg = leg, proof.Tick, proof.SnapshotId, proof.TerminalThrough, LocalTick = session.ClockTick,
                        Result = result.ToString(), session.PendingCount, Flight = session.Observation.Flight?.ActorId,
                        Failure = session.LastCandidateFailure?.ToString(), ReplayedInputs = session.LastReplay.Count(step => step.Input.HasValue),
                        ChangedFlight = changedFlight, BeforeFlight = before.Flight?.ActorId, HadPrediction = hadPrediction,
                        HasPrediction = session.HasPrediction });
                    File.WriteAllText(Path.Combine(root, "state-skill-samples.json"), JsonSerializer.Serialize(samples));
                }
                else if (newest is { } withoutSection) Adopt(withoutSection);
                foreach (var peer in clients.Where(value => value != client))
                    while (peer.TryReadSnapshot(out var peerPush))
                        peerSawProjectile |= peerPush.Actors?.Any(actor => actor.Kind == (int)SpawnEntityKind.Projectile) == true;
                if (terminalObserved && emptyAfterTerminal >= 3 && !requestedFull)
                {
                    Require((await client.RequestFullStateSyncAsync(battle.BattleId, room.RoomId, battle.WorldId,
                        session.AuthorityTick, token)).Accepted, "Skill active full recovery request failed.");
                    requestedFull = true;
                }
                if (legFullRecovered && emptyAfterTerminal >= 4 && submitted.IsCompleted) break;
                await Task.Delay(5, token);
            }
            var response = await submitted;
            Require(response.Success && !response.ShouldResync, "Skill transport admission failed: " + response.Message);
            if (activeFullRequest != null)
                Require((await activeFullRequest).Accepted, "Skill active-flight full baseline request was rejected.");
            File.WriteAllText(Path.Combine(root, "state-skill-samples.json"), JsonSerializer.Serialize(samples));
            Require(terminalObserved && session.HasPrediction && session.PendingCount == 0 && !session.Observation.Flight.HasValue,
                $"Skill leg {leg} did not converge; terminal={terminalObserved}, failure={session.LastCandidateFailure}.");
            Require(legFullRecovered, $"Skill leg {leg} did not recover after its requested full baseline.");
            fullRecovered = leg == 0 ? legFullRecovered : fullRecovered && legFullRecovered;

            (LocalStateSyncCastStamp Stamp, LocalStateSyncBattleCastCut Cut, LocalStateSyncCastTerminalProof Terminal) Read(
                (GatewayStateSyncSnapshot Raw, GatewayStateSyncSnapshot Full) value) =>
                LocalStateSyncBattleRosterCut.ReadCommittedNetwork(in value.Raw, in value.Full, in scope, configs,
                    settings.Fingerprint, settings.Mask, 2, 3);
            LocalStateSyncCastResult Adopt((GatewayStateSyncSnapshot Raw, GatewayStateSyncSnapshot Full) value)
            {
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
                    return session.Adopt(in authorityAnchor, null, withdrawPreviousOnFailure: true);
                }
                var decoded = Read(value);
                var anchor = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
                    in decoded.Stamp, decoded.Cut, decoded.Cut.Observe());
                return session.Adopt(in anchor, decoded.Terminal, retainPredictionUntilReady: true, withdrawPreviousOnFailure: true);
            }
        }
        Require(predictedBeforeConfirmation == legs && activeRestores > 0 && pendingReplay > 0 && corrections > 0 &&
            rejectedWithdrawn && expiredWithoutResurrection && duplicateIgnored && lateIgnored && missingPreservedInputs &&
            resumedAfterMissing && fullRecovered && peerSawProjectile,
            $"Skill evidence incomplete: active={activeRestores}, pendingReplay={pendingReplay}, corrections={corrections}, " +
            $"rejected={rejectedWithdrawn}, expired={expiredWithoutResurrection}, duplicate={duplicateIgnored}, " +
            $"late={lateIgnored}, missing={missingPreservedInputs}, resumed={resumedAfterMissing}, full={fullRecovered}, peer={peerSawProjectile}.");
        File.WriteAllText(Path.Combine(root, "state-skill-verdict.json"), JsonSerializer.Serialize(new
        {
            Passed = true, Transport = "loopback TCP", ClientConnections = clients.Length,
            Scope = "N1 fixed roles; zero or one finite straight projectile; no hit dependencies",
            settings.Fingerprint, PredictedBeforeConfirmation = predictedBeforeConfirmation, ActiveRestores = activeRestores,
            PendingReplay = pendingReplay, Corrections = corrections, PublishedCorrections = publishedCorrections,
            WithdrawnCorrections = withdrawnCorrections, HistoryCorrections = historyCorrections, RejectedWithdrawn = rejectedWithdrawn,
            ExpiredWithoutResurrection = expiredWithoutResurrection, DuplicateIgnored = duplicateIgnored,
            LateIgnored = lateIgnored, MissingSectionPreservedInputs = missingPreservedInputs, ResumedAfterMissing = resumedAfterMissing,
            FullRecovered = fullRecovered, PeerSawProjectile = peerSawProjectile
        }));
        client.ExportNetworkEvidence(Path.Combine(root, "state-skill-network-evidence.json"));
        Console.WriteLine($"MOBA_STATE_SKILL_PREDICTION_VERIFIED Active={activeRestores} PendingReplay={pendingReplay} Corrections={corrections}");

        static bool DifferentFlight(LocalStateSyncBattleCastObservation left, LocalStateSyncBattleCastObservation right) =>
            left.Flight.HasValue != right.Flight.HasValue || left.Flight is { } a && right.Flight is { } b &&
                (a.ActorId != b.ActorId || !a.Pose.Equals(b.Pose));

        (GatewayStateSyncSnapshot Raw, GatewayStateSyncSnapshot Full)? Commit(WireStateSyncSnapshotPush push)
        {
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
            return (mapped, full);
        }

        EntitasWorld BuildWorld()
        {
            var buildTimer = Stopwatch.StartNew();
            var options = new WorldCreateOptions(new WorldId("skill-candidate-" + Guid.NewGuid().ToString("N")), MobaBattleWorldBlueprint.Type);
            options.ServiceBuilder = WorldServiceContainerFactory.CreateDefaultOnly();
            options.ServiceBuilder.RegisterInstance<ITextAssetLoader>(assets);
            options.ServiceBuilder.RegisterInstance<ITextAssetDirectoryLoader>(assets);
            options.ServiceBuilder.RegisterInstance(launch.ToWorldInitData(MobaWorldBootstrapModule.InitOpCode));
            options.Modules.Add(StraightFlightRecipe());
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
