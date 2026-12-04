using System.Diagnostics;
using System.Text.Json;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Room;
using Host = AbilityKit.Demo.Moba.BattleScenario.Runner.LocalStateSyncMovementHost;

internal sealed partial class MobaPredictionScenario
{
    /*
     * 真实 TCP 验收复用编辑器移动配方的恢复器及正式 Motion System。
     * 该宿主只装配隔离普通移动，权威 replica 只导入；它不代表 Unity HUD 已启用在线技能预测。
     */
    private async Task VerifyStateMovementAsync(MobaSmokeClient client, WireCreateRoomRes room, WireRoomSnapshot battle,
        uint player, MobaLogicWorldStateImporter importer, MobaActorRegistry registry, string root, CancellationToken token)
    {
        await VerifyStateMovementLegAsync(client, room, battle, player, importer, registry, root, "open", token);
        await VerifyStateMovementLegAsync(client, room, battle, player, importer, registry, root, "wall-slide-reverse", token);
    }

    private async Task VerifyStateMovementLegAsync(MobaSmokeClient client, WireCreateRoomRes room, WireRoomSnapshot battle,
        uint player, MobaLogicWorldStateImporter importer, MobaActorRegistry registry, string root, string leg, CancellationToken token)
    {
        var inputGeneration = client.StateInputGeneration;
        Require(inputGeneration != Guid.Empty, "Movement requires a scoped input source from the start of this lifetime.");
        var materializer = new MobaAuthoritativeSnapshotState();
        var admission = new MobaSnapshotAdmission();
        admission.Reset(battle.WorldId);
        var samples = new List<object>();
        var submissions = new List<Task<WireSubmitBattleInputRes>>();
        var stopped = await client.SubmitBattleInputAsync(battle.BattleId, battle.WorldId, player, 0,
            MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(0, 0), token);
        Require(stopped.Success && !stopped.ShouldResync, "Initial movement input was rejected.");
        var seedSequence = client.LastCommandSequence;
        var baselineRequest = await client.RequestFullStateSyncAsync(battle.BattleId, room.RoomId, battle.WorldId, 0, token);
        Require(baselineRequest.Accepted, "Movement baseline request was rejected.");
        Console.WriteLine($"MOBA_STATE_MOVEMENT_WAIT Seed={seedSequence} InputGeneration={inputGeneration}");
        GatewayStateSyncMovementProof initial;
        while (true)
        {
            var push = await client.ReadSnapshotAsync(value => value.IsFullSnapshot || admission.HasBaseline, token);
            var committed = Commit(push);
            if (committed is { CanMove: true } proof && proof.TerminalThrough == seedSequence)
            {
                if (!proof.HasIsolatedLocomotion)
                {
                    File.WriteAllText(Path.Combine(root, "state-movement-unavailable.json"), JsonSerializer.Serialize(new
                    {
                        Passed = false, Transport = "loopback TCP", Reason = "Authoritative movement dependencies exceed isolated locomotion coverage",
                        proof.Tick, proof.ActorId, proof.EntityVersion, proof.TerminalThrough,
                        proof.CanMove, proof.HasIsolatedLocomotion, proof.SnapshotId
                    }));
                    throw new InvalidOperationException("Committed movement proof does not authorize isolated locomotion. " +
                        "The prediction host must cover the authoritative solver and collision dependencies before this test can pass.");
                }
                initial = proof;
                break;
            }
        }

        float? wallFace = null;
        var start = Scenario.Actors.Single(value => !string.IsNullOrEmpty(value.PlayerId)).Position!.Value;
        var startX = start.X;
        var startZ = start.Z;
        if (leg == "wall-slide-reverse")
        {
            var collision = Collision(initial) ?? throw new InvalidOperationException("Wall verification needs a complete collision baseline.");
            /*
             * 从正式截面选择轴对齐长墙，测试装配不按地图物体 ID 或英雄 ID 分支。
             * 位置调整仍走原可选 GM，等待同次权威输入终结和实际坐标后才建立新候选。
             */
            var wall = collision.Shapes.Where(value => value.Shape.Type == ColliderShapeType.OBB &&
                value.Transform.Scale.Equals(Vec3.One) && MathF.Abs(value.Transform.Rotation.W) > .99999f &&
                MathF.Abs(value.Shape.Obb.Rotation.W) > .99999f && value.Shape.Obb.HalfExtents.X < 1 &&
                value.Shape.Obb.HalfExtents.Z > 4 && value.Transform.Position.X > start.X + 2)
                .OrderByDescending(value => value.Transform.Position.X).First();
            var center = wall.Transform.Position + wall.Shape.Obb.Center;
            wallFace = center.X - wall.Shape.Obb.HalfExtents.X - .5f;
            startX = wallFace.Value - .8f;
            startZ = center.Z;
        }
        var placed = await client.SubmitBattleInputAsync(battle.BattleId, battle.WorldId, player, 0,
            MobaOpCodes.Input.DebugSetPosition, MobaGmInputCodec.SerializePosition(startX, initial.Y, startZ), token);
        Require(placed.Success && !placed.ShouldResync, "Movement starting position GM was rejected.");
        seedSequence = client.LastCommandSequence;
        while (true)
        {
            var push = await client.ReadSnapshotAsync(_ => true, token);
            var proof = Commit(push);
            if (proof == null || proof.Value.TerminalThrough != seedSequence ||
                MathF.Abs(proof.Value.X - startX) > .001f || MathF.Abs(proof.Value.Z - startZ) > .001f) continue;
            initial = proof.Value;
            break;
        }
        Require((await client.RequestFullStateSyncAsync(battle.BattleId, room.RoomId, battle.WorldId, initial.Tick, token)).Accepted,
            "Movement starting baseline was rejected.");
        while (true)
        {
            var push = await client.ReadSnapshotAsync(_ => true, token);
            var proof = Commit(push);
            if (!push.IsFullSnapshot || proof == null || proof.Value.TerminalThrough != seedSequence) continue;
            initial = proof.Value;
            break;
        }
        var delta = 1f / Scenario.TickRate;
        var initialCollision = Collision(initial);
        File.WriteAllText(Path.Combine(root, $"state-movement-{leg}-baseline.json"), JsonSerializer.Serialize(new
        {
            initial.Tick, initial.X, initial.Y, initial.Z, initial.MoveSpeed, initial.MoveX, initial.MoveZ,
            Section = initial.CopyCollisionBaseline() == null ? null : Convert.ToBase64String(initial.CopyCollisionBaseline()!)
        }));
        var buildStart = Stopwatch.GetTimestamp();
        using var host = new Host(delta, initial: State(initial), moveSpeed: initial.MoveSpeed,
            initialTick: initial.Tick, initialInputSequence: initial.TerminalThrough, collision: initialCollision);
        var buildMilliseconds = Stopwatch.GetElapsedTime(buildStart).TotalMilliseconds;
        Console.WriteLine($"MOBA_STATE_MOVEMENT_BASELINE Leg={leg} Tick={initial.Tick} Speed={initial.MoveSpeed} Shapes={initialCollision?.Shapes.Count} BuildMs={buildMilliseconds:F3}");
        Require(host.Receive(new Host.Snapshot(initial.SnapshotId, initial.Tick, State(initial), initial.TerminalThrough, initialCollision)).HasValue,
            "Initial committed movement baseline was not adopted.");
        var timer = Stopwatch.StartNew();
        /*
         * 测试候选保持有限提前量，覆盖本批 180/40 与 40/180 毫秒的收发及快照间隔。
         * 输入仍按实际提交 Tick 保存；不在对账时改写 pending 的计划帧。
         */
        const int leadTicks = 16;
        for (var i = 0; i < leadTicks; i++) host.Advance();
        var beforeInput = host.Current.Pose.Position;
        var sequence = initial.TerminalThrough;
        Submit(1, 0);
        Require(Distance(beforeInput, host.Current.Pose.Position) > .001f && host.PendingSequences.Length == 1,
            $"Movement did not predict before receiving input confirmation: before={beforeInput}, after={host.Current.Pose.Position}, predicting={host.IsPredicting}, pending={host.PendingSequences.Length}.");
        var reversed = false;
        var movedAway = false;
        var sentStop = false;
        var blockedSamples = 0;
        var slidingSamples = 0;
        var corrections = 0;
        var pendingReplayTicks = 0;
        double replayMilliseconds = 0;
        var deliveries = 0;
        var lastProof = initial;
        var converged = false;
        while (timer.Elapsed < TimeSpan.FromSeconds(8))
        {
            token.ThrowIfCancellationRequested();
            var desiredTick = initial.Tick + leadTicks + (int)(timer.Elapsed.TotalSeconds * Scenario.TickRate);
            while (host.Tick < desiredTick) host.Advance();
            if (!reversed && timer.ElapsedMilliseconds >= 500) { Submit(wallFace.HasValue ? 1 : 0, 1); reversed = true; }
            if (wallFace.HasValue && !movedAway && timer.ElapsedMilliseconds >= 1100) { Submit(-1, 0); movedAway = true; }
            if (!sentStop && timer.ElapsedMilliseconds >= (wallFace.HasValue ? 1700 : 1000)) { Submit(0, 0); sentStop = true; }
            while (client.TryReadSnapshot(out var push))
            {
                var proof = Commit(push);
                if (proof == null) continue;
                var current = proof.Value;
                Require(current.ActorId == initial.ActorId && current.EntityVersion == initial.EntityVersion &&
                    current.StreamGeneration == initial.StreamGeneration && current.MoveSpeed == initial.MoveSpeed &&
                    current.CanMove && current.HasIsolatedLocomotion,
                    "Movement dependency changed; this recipe cannot continue isolated prediction.");
                while (host.Tick < current.Tick + leadTicks) host.Advance();
                var before = host.Current;
                var replayStart = Stopwatch.GetTimestamp();
                var result = host.Receive(new Host.Snapshot(current.SnapshotId, current.Tick, State(current), current.TerminalThrough, Collision(current)));
                replayMilliseconds += Stopwatch.GetElapsedTime(replayStart).TotalMilliseconds;
                Require(!host.RequiresFullBaseline, "Collision dependency changed; full recovery is required.");
                if (result == null) continue;
                var delivery = result.Value;
                deliveries++;
                if (delivery.Comparison == Host.Comparison.Mismatch && delivery.RebasedLiveWorld) corrections++;
                pendingReplayTicks += delivery.Steps.Count(step => step.InputCount > 0);
                samples.Add(new { current.Tick, current.SnapshotId, current.TerminalThrough, LocalTick = host.Tick,
                    Comparison = delivery.Comparison.ToString(), delivery.ReplayedTicks, delivery.RebasedLiveWorld,
                    Pending = host.PendingSequences, BeforeX = before.Pose.Position.X, BeforeZ = before.Pose.Position.Z,
                    AfterX = host.Current.Pose.Position.X, AfterZ = host.Current.Pose.Position.Z,
                    AuthorityX = current.X, AuthorityZ = current.Z });
                lastProof = current;
                if (wallFace is { } face)
                {
                    Require(current.X <= face + .002f, "Authoritative mover crossed the wall.");
                    Require(host.Current.Pose.Position.X <= face + .002f, "Predicted mover crossed the wall.");
                    if (MathF.Abs(current.X - face) < .002f)
                    {
                        blockedSamples++;
                        if (current.Z > initial.Z + .1f && current.MoveZ > 0) slidingSamples++;
                    }
                }
                converged = sentStop && current.TerminalThrough == sequence && host.PendingSequences.Length == 0 &&
                    host.IsPredicting && current.MoveX == 0 && current.MoveZ == 0 &&
                    Distance(host.Current.Pose.Position, State(current).Pose.Position) < .001f;
            }
            if (converged && submissions.All(task => task.IsCompleted)) break;
            await Task.Delay(5, token);
        }
        foreach (var response in await Task.WhenAll(submissions))
            Require(response.Success && !response.ShouldResync, "A movement input was not admitted: " + response.Message);
        Require(converged && deliveries > 0 && corrections > 0 && pendingReplayTicks > 0,
            $"Movement evidence incomplete: converged={converged}, deliveries={deliveries}, corrections={corrections}, pendingReplayTicks={pendingReplayTicks}.");
        if (wallFace is { } stopFace)
            Require(blockedSamples > 0 && slidingSamples > 0 && host.Current.Pose.Position.X < stopFace - .1f,
                $"Wall evidence incomplete: blocked={blockedSamples}, sliding={slidingSamples}, reversed={host.Current.Pose.Position.X < stopFace - .1f}.");

        /*
         * 对已提交的真实推送，仅在候选测试边界故意省略碰撞 section，验证缺依赖必须暂停。
         * 不修改服务器地图或权威 replica；几何变更另由碰撞修订合同测试覆盖。
         */
        while (true)
        {
            var push = await client.ReadSnapshotAsync(_ => true, token);
            var proof = Commit(push);
            if (proof == null || proof.Value.Tick <= lastProof.Tick) continue;
            lastProof = proof.Value;
            while (host.Tick < lastProof.Tick + leadTicks) host.Advance();
            var paused = host.Receive(new Host.Snapshot(lastProof.SnapshotId, lastProof.Tick, State(lastProof), lastProof.TerminalThrough));
            Require(paused.HasValue && paused.Value.ReplayedTicks == 0 && paused.Value.Steps.Length == 0 &&
                host.RequiresFullBaseline && !host.IsPredicting && host.Current == State(lastProof),
                "Missing collision dependency did not pause without publishing replay.");
            host.Advance();
            Require(host.Current == State(lastProof), "Paused candidate continued simulation.");
            break;
        }
        var recovery = await client.RequestFullStateSyncAsync(battle.BattleId, room.RoomId, battle.WorldId, lastProof.Tick, token);
        Require(recovery.Accepted, "Movement full recovery was rejected.");
        GatewayStateSyncMovementProof recovered;
        while (true)
        {
            var push = await client.ReadSnapshotAsync(_ => true, token);
            var proof = Commit(push);
            if (!push.IsFullSnapshot || proof == null || proof.Value.Tick <= lastProof.Tick) continue;
            recovered = proof.Value;
            Require(recovered.ActorId == initial.ActorId && recovered.EntityVersion == initial.EntityVersion &&
                recovered.TerminalThrough == sequence && recovered.MoveX == 0 && recovered.MoveZ == 0,
                "Full recovery did not retain the stopped owner and terminal prefix.");
            using var resumed = new Host(delta, initial: State(recovered), moveSpeed: recovered.MoveSpeed,
                initialTick: recovered.Tick, initialInputSequence: recovered.TerminalThrough, collision: Collision(recovered));
            Require(resumed.Receive(new Host.Snapshot(recovered.SnapshotId, recovered.Tick, State(recovered), recovered.TerminalThrough, Collision(recovered))).HasValue &&
                resumed.IsPredicting && Distance(resumed.Current.Pose.Position, State(recovered).Pose.Position) < .001f,
                "Full recovery did not converge the movement candidate.");
            for (var i = 0; i < leadTicks; i++) resumed.Advance();
            resumed.Advance(new Host.Input(++sequence, -1, 0));
            Require(resumed.Current.Pose.Position.X < recovered.X - .001f, "Recovered candidate could not predict new movement.");
            var move = await client.SubmitBattleInputAsync(battle.BattleId, battle.WorldId, player, 0,
                MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(-1, 0), token);
            resumed.Advance(new Host.Input(++sequence, 0, 0));
            var stop = await client.SubmitBattleInputAsync(battle.BattleId, battle.WorldId, player, 0,
                MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(0, 0), token);
            Require(move.Success && stop.Success && !move.ShouldResync && !stop.ShouldResync && client.LastCommandSequence == sequence,
                "Recovered movement inputs were rejected.");
            while (true)
            {
                var nextPush = await client.ReadSnapshotAsync(_ => true, token);
                var next = Commit(nextPush);
                if (next == null || next.Value.Tick <= recovered.Tick) continue;
                var current = next.Value;
                while (resumed.Tick < current.Tick + leadTicks) resumed.Advance();
                resumed.Receive(new Host.Snapshot(current.SnapshotId, current.Tick, State(current), current.TerminalThrough, Collision(current)));
                Require(!resumed.RequiresFullBaseline, "Fresh full baseline did not retain its collision dependencies.");
                if (current.TerminalThrough == sequence && current.MoveX == 0 && current.MoveZ == 0 &&
                    resumed.IsPredicting && resumed.PendingSequences.Length == 0 &&
                    Distance(resumed.Current.Pose.Position, State(current).Pose.Position) < .001f) break;
            }
            break;
        }
        File.WriteAllText(Path.Combine(root, $"state-movement-{leg}-verdict.json"), JsonSerializer.Serialize(new
        {
            Passed = true, Transport = "loopback TCP", Host = "isolated ordinary movement; authoritative replica does not tick",
            Leg = leg, player, inputGeneration, initial.ActorId, initial.EntityVersion, InitialTick = initial.Tick,
            Deliveries = deliveries, Corrections = corrections, PendingReplayTicks = pendingReplayTicks,
            SubmittedInputs = submissions.Count + 1, TerminalThrough = sequence, FullRecoveryTick = recovered.Tick, Samples = samples
            , CollisionShapes = initialCollision?.Shapes.Count, CollisionBytes = initial.CopyCollisionBaseline()?.Length,
            CollisionRevision = initialCollision?.Revision, WallBlockedSamples = blockedSamples, WallSlidingSamples = slidingSamples,
            MissingDependencyInjection = "candidate boundary only; real committed TCP snapshot retained by authority replica",
            PausedWithoutReplay = true, FreshFullBaselineResumedAndConverged = true, LeadTicks = leadTicks,
            CandidateBuildMilliseconds = buildMilliseconds, TotalDecodeReconcileMilliseconds = replayMilliseconds
        }));
        Console.WriteLine($"MOBA_STATE_MOVEMENT_PREDICTION_VERIFIED Leg={leg} Corrections={corrections} PendingReplayTicks={pendingReplayTicks} RecoveryTick={recovered.Tick}");

        void Submit(float x, float z)
        {
            var seq = ++sequence;
            host.Advance(new Host.Input(seq, x, z));
            submissions.Add(client.SubmitBattleInputAsync(battle.BattleId, battle.WorldId, player, 0,
                MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(x, z), token));
            Require(client.LastCommandSequence == seq, "Prediction and network input sequences diverged.");
        }

        GatewayStateSyncMovementProof? Commit(WireStateSyncSnapshotPush push)
        {
            var mapped = client.MapSnapshot(in push);
            if (!mapped.UsesFixedBaseline) return null;
            var status = materializer.PrepareFixed(in mapped, out var full);
            if (status == MobaSnapshotAdmissionStatus.StaleOrDuplicate) return null;
            Require(status == MobaSnapshotAdmissionStatus.Accepted && admission.CheckFixed(in mapped).Accepted,
                "Movement snapshot was not admissible: " + status);
            var values = full.Actors.Select(actor => new MobaActorStateImport(actor.ActorId, actor.X, actor.Y, actor.Z,
                actor.Rotation, actor.Hp, actor.HpMax, actor.TeamId, actor.Kind, actor.Code, actor.OwnerNetId)).ToArray();
            Require(importer.Import(values, full.Frame, true).Failed == 0, "Movement authority import failed.");
            Require(admission.CommitFixed(in mapped).Accepted, "Movement snapshot commit failed.");
            materializer.CommitFixed(in mapped, in full);
            if (mapped.MovementProof is not { } proof) return null;
            var baseline = MobaStateSyncPlayerBaselineCodec.Decode(mapped.PlayerSkillBaseline);
            var binding = baseline.Players.Single(value => value.PlayerId == player.ToString());
            Require(proof.Matches(in mapped) && proof.InputGeneration == inputGeneration && proof.PlayerId == player &&
                proof.WorldId == battle.WorldId && binding.ActorId == proof.ActorId && binding.EntityVersion == proof.EntityVersion &&
                registry.TryGet(proof.ActorId, out var actor) && actor.hasTransform &&
                Distance(actor.transform.Value.Position, State(proof).Pose.Position) < .001f,
                "Movement proof is not bound to the committed owner snapshot.");
            return proof;
        }

        static Host.State State(GatewayStateSyncMovementProof proof) => new(new Transform3(new Vec3(proof.X, proof.Y, proof.Z),
            new Quat(proof.RotationX, proof.RotationY, proof.RotationZ, proof.RotationW), Vec3.One), proof.MoveX, proof.MoveZ);
        static float Distance(Vec3 a, Vec3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));
        static MobaMovementCollisionBaseline? Collision(GatewayStateSyncMovementProof proof) =>
            proof.CopyCollisionBaseline() is { } bytes ? MobaMovementCollisionBaseline.Decode(bytes) : null;
    }
}
