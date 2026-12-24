using System.Diagnostics;
using System.Text.Json;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Worlds.Blueprints;
using AbilityKit.Orleans.Grains.Battle;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Room;
using Microsoft.Extensions.Logging.Abstractions;
using AbilityKit.Demo.Moba.Share;

internal sealed partial class MobaPredictionScenario
{
    private async Task RunStateSyncAsync(MobaSmokeClient[] clients, WireCreateRoomRes room, WireRoomSnapshot snapshot,
        IReadOnlyDictionary<string, PlayerId> players, string root, CancellationToken token)
    {
        if (UsesNetworkSkill)
        {
            await RunStateSkillAsync(clients, room, snapshot, players, root, token);
            return;
        }
        for (var i = 0; i < clients.Length; i++)
        {
            if (_verifyStateMovement)
                await clients[i].SubscribeMovementProofAsync(snapshot.BattleId, room.RoomId, snapshot.WorldId,
                    uint.Parse(players[Scenario.Actors[i].Alias].Value), Guid.NewGuid(), token);
            else await clients[i].SubscribeStateSyncAsync(snapshot.BattleId, room.RoomId, token);
        }
        var owner = clients[0];
        var baseline = await owner.ReadSnapshotAsync(push => push.IsFullSnapshot && push.Actors?.Count >= Scenario.Actors.Count, token);
        var targets = Scenario.Actors.ToDictionary(actor => actor.Alias, actor => baseline.Actors!
            .Single(entry => entry.TeamId == actor.TeamId && entry.Code == actor.HeroId).ActorId);
        /*
         * 导入世界独立于权威模拟，不执行客户端 setup 或乐观 GM；只消费网络权威状态。
         */
        using var worlds = new ServerBattleWorldManager(NullLogger.Instance);
        var roster = snapshot.Players!.Select(player =>
        {
            var actorIndex = Enumerable.Range(0, Scenario.Actors.Count).Single(i => SpawnId(i) == player.SpawnPointId);
            var position = Scenario.Actors[actorIndex].Position!.Value;
            return new MobaPlayerLoadout(new PlayerId(player.PlayerId.ToString()),
                player.TeamId, player.HeroId, player.AttributeTemplateId, player.Level, player.BasicAttackSkillId,
                player.SkillIds!.ToArray(), player.SpawnPointId, hasSpawnPosition: 1,
                spawnX: position.X, spawnY: position.Y, spawnZ: position.Z, enableBrainOnSpawn: false);
        }).ToArray();
        var launch = new MobaBattleLaunchSpec(snapshot.BattleId, snapshot.BattleId, "gm-state-replica", MobaBattleWorldBlueprint.Type,
            "gm-state-replica", roster[0].PlayerId, 1, 1, 0, 0, 0, Scenario.Seed, Scenario.TickRate, 0,
            MobaBattleLaunchMode.RoomFlow, MobaBattleLaunchSyncMode.StateSync, MobaBattleLaunchAuthorityMode.ClientPrediction, roster);
        var replica = worlds.CreateBattleWorld("gm-state-replica", launch.WorldType, Scenario.TickRate,
            options => options.ServiceBuilder.RegisterInstance(launch.ToWorldInitData(MobaWorldBootstrapModule.InitOpCode)));
        var importer = replica.Services.Resolve<MobaLogicWorldStateImporter>();
        var registry = replica.Services.Resolve<MobaActorRegistry>();
        var evidence = new List<object>();
        var cooldownEnds = new Dictionary<int, long>();
        var payloadSamples = new List<object>();
        var latestObservedFrame = baseline.Frame;
        Import(baseline);
        var timer = Stopwatch.StartNew();
        var previousStepFrame = 1;
        foreach (var pair in Timeline)
        {
            /*
             * 此链逐项等待权威结果，保留步骤间隔；冷启动和网络等待不能把后续操作挤到同一 Cast 内。
             */
            var due = (pair.Key - previousStepFrame) * 1000L / Scenario.TickRate;
            var delay = due - timer.ElapsedMilliseconds;
            if (delay > 0) await Task.Delay(TimeSpan.FromMilliseconds(delay), token);
            var step = pair.Value;
            var actorIndex = Scenario.Actors.Select((actor, index) => (actor, index)).Single(item => item.actor.Alias == step.ActorAlias).index;
            var player = players[step.ActorAlias];
            var command = step.CreateInput(player, targets, 0);
            var response = await clients[actorIndex].SubmitBattleInputAsync(snapshot.BattleId, snapshot.WorldId,
                uint.Parse(player.Value), 0, command.OpCode, command.Payload, token);
            Require(response.Success && !response.ShouldResync, "StateSync input was not admitted: " + response.Message);
            if (command.OpCode == MobaOpCodes.Input.DebugSetPosition)
            {
                MobaGmInputCodec.TryReadPosition(command.Payload, out var x, out var y, out var z, out _);
                await ObserveAll(actor => actor.ActorId == targets[step.ActorAlias] &&
                    MathF.Abs(actor.X - x) < .001f && MathF.Abs(actor.Y - y) < .001f && MathF.Abs(actor.Z - z) < .001f, "position");
            }
            else if (command.OpCode == MobaOpCodes.Input.DebugSetResource)
            {
                MobaGmInputCodec.TryReadResource(command.Payload, out var resource, out var raw, out _);
                Require(resource == MobaGmResource.Hp, "StateSync fixture must use a projected resource.");
                var hp = (float)AbilityKit.Deterministic.Fixed64.FromRaw(raw).ToDouble();
                await ObserveAll(actor => actor.ActorId == targets[step.ActorAlias] && actor.Hp >= hp && actor.Hp < hp + 1, "hp");
            }
            else if (step.Action == "cast_skill" || command.OpCode == MobaOpCodes.Input.DebugResetCooldowns)
            {
                var actorId = targets[step.ActorAlias];
                var resetting = command.OpCode == MobaOpCodes.Input.DebugResetCooldowns;
                var previous = cooldownEnds.GetValueOrDefault(actorId);
                if (resetting) Require(previous > 0, "Reset verification requires an observed active cooldown.");
                foreach (var client in clients)
                {
                    var observed = await ObservePlayer(client, uint.Parse(player.Value), value =>
                        value.ActorId == actorId && (resetting
                            ? value.Slot == 1 && value.CooldownRemainingMs == 0 && value.CooldownEndTimeMs == 0 && value.ServerTimeMs < previous - 500
                            : value.Slot == step.Slot && value.CooldownRemainingMs > 2000 && value.CooldownEndTimeMs > previous),
                        resetting ? "cooldown-reset-before-expiry" : "authoritative-cast-cooldown");
                    if (!resetting) cooldownEnds[actorId] = observed.CooldownEndTimeMs;
                }
            }
            previousStepFrame = pair.Key;
            timer.Restart();
        }
        /*
         * 原事务的换英雄及执行帧玩家路由；不把该结果算作跨英雄预测回滚通过。
         */
        var localAlias = Scenario.Actors.Single(actor => !string.IsNullOrEmpty(actor.PlayerId)).Alias;
        var index = Enumerable.Range(0, Scenario.Actors.Count).Single(i => Scenario.Actors[i].Alias == localAlias);
        var localPlayer = uint.Parse(players[localAlias].Value);
        if (_verifyStateMovement)
            await VerifyStateMovementAsync(clients[index], room, snapshot, localPlayer, importer, registry, root, token);
        var replace = await clients[index].SubmitBattleInputAsync(snapshot.BattleId, snapshot.WorldId, localPlayer, 0,
            MobaOpCodes.Input.DebugReplaceHero, MobaDebugReplaceHeroCodec.Serialize(3003), token);
        Require(replace.Success, "Hero replacement request was not admitted.");
        var changed = await clients[index].ReadSnapshotAsync(push => push.Actors?.Any(actor => actor.Code == 3003 &&
            actor.TeamId == Scenario.Actors[index].TeamId && actor.ActorId != targets[localAlias]) == true, token);
        Import(changed);
        var hero = changed.Actors!.Single(actor => actor.Code == 3003 && actor.TeamId == Scenario.Actors[index].TeamId);
        /*
         * 前面的配方可能留下持续移动输入；以正式 GM 恢复开局测试位置，避免移动已抵达障碍时误判玩家路由。
         */
        await Submit(index, localPlayer, MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(0, 0));
        var routingStart = Scenario.Actors[index].Position!.Value;
        await Submit(index, localPlayer, MobaOpCodes.Input.DebugSetPosition,
            MobaGmInputCodec.SerializePosition(routingStart.X, routingStart.Y, routingStart.Z));
        await ObserveAll(actor => actor.ActorId == hero.ActorId && MathF.Abs(actor.X - routingStart.X) < .001f &&
            MathF.Abs(actor.Z - routingStart.Z) < .001f, "replacement-routing-start");
        var move = await clients[index].SubmitBattleInputAsync(snapshot.BattleId, snapshot.WorldId, localPlayer, 0,
            MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(1, 0), token);
        Require(move.Success, "Replacement movement request was not admitted.");
        await ObserveAll(actor => actor.ActorId == hero.ActorId && actor.X > routingStart.X + .01f, "replacement-player-routing");
        await Submit(index, localPlayer, MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(0, 0));

        if (Timeline.Values.Any(step => step.Action == "gm.reset_cooldowns"))
        {
            var castFrames = Timeline.Where(pair => pair.Value.Action == "cast_skill" && pair.Value.Slot == 1 &&
                pair.Value.ActorAlias == localAlias).Select(pair => pair.Key).Take(2).ToArray();
            Require(castFrames.Length == 2, "Cooldown scenario requires a cast and recast for the local slot.");
            var recastIntervalMs = (castFrames[1] - castFrames[0]) * 1000L / Scenario.TickRate;
            /*
             * 两名真实玩家逐一经过相同的命令和完整基线消费；每轮均在自然到期前验证重置。
             */
            foreach (var clientIndex in Enumerable.Range(0, clients.Length))
            {
                var player = uint.Parse(players[Scenario.Actors[clientIndex].Alias].Value);
                foreach (var heroId in new[] { 1002, 3007 })
                {
                    await Submit(clientIndex, player, MobaOpCodes.Input.DebugReplaceHero, MobaDebugReplaceHeroCodec.Serialize(heroId));
                    MobaSkillStateSnapshotEntry current = default;
                    foreach (var client in clients)
                        current = await ObservePlayer(client, player, value => value.Slot == 1 && value.CooldownRemainingMs == 0,
                            "replacement-complete-baseline", heroId);
                    var actorId = current.ActorId;
                    var position = new AbilityKit.Core.Mathematics.Vec3(7, 0, 8);
                    var direction = AbilityKit.Core.Mathematics.Vec3.Forward;
                    var skillInput = new SkillInputEvent(slot: 1, phase: SkillInputPhase.Press, targetActorId: 0,
                        aimPos: in position, aimDir: in direction, targetFrame: 0);
                    var cast = SkillInputCodec.Serialize(in skillInput);
                    await Submit(clientIndex, player, MobaOpCodes.Input.SkillInput, cast);
                    foreach (var client in clients)
                        current = await ObservePlayer(client, player, value => value.ActorId == actorId && value.Slot == 1 && value.CooldownRemainingMs > 2000,
                            "replacement-cast", heroId);
                    var end = current.CooldownEndTimeMs;
                    var recastAfter = current.ServerTimeMs + recastIntervalMs;
                    Require(recastAfter < end, "Scenario recast interval exceeds the original cooldown.");
                    await Submit(clientIndex, player, MobaOpCodes.Input.DebugResetCooldowns, MobaGmInputCodec.SerializeResetCooldowns());
                    foreach (var client in clients)
                        await ObservePlayer(client, player, value => value.ActorId == actorId && value.Slot == 1 &&
                            value.CooldownRemainingMs == 0 && value.ServerTimeMs < end - 500, "replacement-reset-before-expiry", heroId);
                    await ObservePlayer(clients[clientIndex], player, value => value.ActorId == actorId && value.Slot == 1 &&
                        value.CooldownRemainingMs == 0 && value.ServerTimeMs >= recastAfter && value.ServerTimeMs < end,
                        "replacement-recast-window", heroId);
                    await Submit(clientIndex, player, MobaOpCodes.Input.SkillInput, cast);
                    foreach (var client in clients)
                        await ObservePlayer(client, player, value => value.ActorId == actorId && value.Slot == 1 &&
                            value.CooldownEndTimeMs > end && value.ServerTimeMs < end,
                            "replacement-recast", heroId);
                }
            }
            foreach (var client in clients)
            {
                var recoveryAfter = latestObservedFrame;
                var response = await client.RequestFullStateSyncAsync(snapshot.BattleId, room.RoomId, snapshot.WorldId, recoveryAfter, token);
                Require(response.Accepted, "Full recovery request rejected.");
                var restored = await client.ReadSnapshotAsync(push => push.IsFullSnapshot && push.Frame > recoveryAfter, token);
                var recovered = ReadBaseline(client, restored);
                Require(recovered.Players.Length == clients.Length, "Recovery lost complete player roster.");
                Require(recovered.Players.All(player => player.HeroId == 3007), "Recovery retained an old hero.");
                evidence.Add(new { Operation = "full-player-skill-recovery", restored.Frame, Players = recovered.Players.Length });
            }
        }
        foreach (var client in clients) client.ExportNetworkEvidence(Path.Combine(root, "state-network-" + Array.IndexOf(clients, client) + ".json"));
        File.WriteAllText(Path.Combine(root, "state-gm-verdict.json"), JsonSerializer.Serialize(new { Passed = true,
            Imported = evidence.Count, HeroChangedFrom = targets[localAlias], HeroChangedTo = hero.ActorId,
            Evidence = evidence, PayloadSamples = payloadSamples }));
        Console.WriteLine($"MOBA_STATESYNC_GM_VERIFIED Imports={evidence.Count} OldActor={targets[localAlias]} NewActor={hero.ActorId}");

        async Task ObserveAll(Func<WireStateSyncActorSnapshot, bool> predicate, string operation)
        {
            foreach (var client in clients)
            {
                Console.WriteLine($"MOBA_STATE_OBSERVING Operation={operation} Client={Array.IndexOf(clients, client)}");
                var push = await client.ReadSnapshotAsync(value => value.Actors?.Any(predicate) == true, token);
                Import(push);
                var sample = push.Actors!.First(predicate);
                evidence.Add(new { Operation = operation, push.Frame, sample.ActorId, sample.X, sample.Z, sample.Hp });
            }
        }

        async Task Submit(int clientIndex, uint player, int opCode, byte[] bytes)
        {
            var response = await clients[clientIndex].SubmitBattleInputAsync(snapshot.BattleId, snapshot.WorldId,
                player, 0, opCode, bytes, token);
            Require(response.Success && !response.ShouldResync, "StateSync workflow command rejected: " + response.Message);
        }

        async Task<MobaSkillStateSnapshotEntry> ObservePlayer(MobaSmokeClient client, uint player,
            Func<MobaSkillStateSnapshotEntry, bool> predicate, string operation, int heroId = 0)
        {
            Console.WriteLine($"MOBA_STATE_OBSERVING Operation={operation} Client={Array.IndexOf(clients, client)} Player={player} Hero={heroId}");
            MobaSkillStateSnapshotEntry selected = default;
            var observed = await client.ReadSnapshotAsync(push =>
            {
                var baseline = ReadBaseline(client, push);
                Require(baseline.Players.Length == clients.Length, "Incomplete network player roster.");
                var binding = baseline.Players.Single(value => value.PlayerId == player.ToString());
                if (binding.ActorId <= 0 || heroId != 0 && binding.HeroId != heroId) return false;
                foreach (var value in MobaSkillStateSnapshotCodec.Deserialize(baseline.Skills))
                    if (value.ActorId == binding.ActorId && predicate(value)) { selected = value; return true; }
                return false;
            }, token);
            evidence.Add(new { Operation = operation, Client = Array.IndexOf(clients, client), Player = player, observed.Frame,
                selected.ActorId, selected.SkillId, selected.CooldownRemainingMs, selected.CooldownEndTimeMs, selected.ServerTimeMs });
            latestObservedFrame = Math.Max(latestObservedFrame, observed.Frame);
            Console.WriteLine($"MOBA_STATE_OBSERVED Operation={operation} Client={Array.IndexOf(clients, client)} Player={player} Frame={observed.Frame} Actor={selected.ActorId} Skill={selected.SkillId} Remaining={selected.CooldownRemainingMs} End={selected.CooldownEndTimeMs} Time={selected.ServerTimeMs}");
            return selected;
        }

        MobaStateSyncPlayerBaselinePayload ReadBaseline(MobaSmokeClient client, WireStateSyncSnapshotPush push)
        {
            var watch = Stopwatch.StartNew();
            var mapped = client.MapSnapshot(in push);
            var baseline = MobaStateSyncPlayerBaselineCodec.Decode(mapped.PlayerSkillBaseline);
            watch.Stop();
            if (payloadSamples.Count < 32)
                payloadSamples.Add(new { push.Frame, Bytes = mapped.PlayerSkillBaseline.Length, Players = baseline.Players.Length,
                    Skills = MobaSkillStateSnapshotCodec.Deserialize(baseline.Skills).Length, DecodeMicroseconds = watch.Elapsed.TotalMicroseconds });
            return baseline;
        }

        void Import(WireStateSyncSnapshotPush push)
        {
            var data = push.Actors!.Select(actor => new MobaActorStateImport(actor.ActorId, actor.X, actor.Y, actor.Z,
                actor.Rotation, actor.Hp, actor.HpMax, actor.TeamId, actor.Kind, actor.Code, actor.OwnerNetId)).ToArray();
            var result = importer.Import(data, push.Frame, push.IsFullSnapshot);
            Require(result.Failed == 0, "Network state import failed: " + result);
            foreach (var entry in data)
            {
                Require(registry.TryGet(entry.ActorId, out var actor) && actor.hasTransform, "Imported actor is missing.");
                Require(MathF.Abs(actor.transform.Value.Position.X - entry.PosX) < .001f &&
                    MathF.Abs(actor.transform.Value.Position.Z - entry.PosZ) < .001f &&
                    (entry.HpMax <= 0 || actor.hasResourceContainer &&
                     Math.Abs(actor.resourceContainer.Value.Map[ResourceType.Hp].Current.ToDouble() - entry.Hp) < .001),
                    $"Imported actor differs from the authoritative network projection: actor={entry.ActorId}, kind={entry.Kind}, code={entry.Code}, hp={entry.Hp}, max={entry.HpMax}.");
            }
        }
    }

    private static void Require(bool value, string error)
    {
        if (!value) throw new InvalidOperationException(error);
    }
}
