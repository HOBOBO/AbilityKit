using AbilityKit.Ability.Host;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.BattleScenario;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Game.Battle.Testing;
using AbilityKit.Orleans.Grains.Gameplays.Moba.Resources;
using AbilityKit.Orleans.Contracts.Rooms;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.CreateWorld;
using AbilityKit.Protocol.Room;
using AbilityKit.Scenario;

/*
 * 仅测试宿主使用：原技能预览配方是唯一输入来源。
 * 帧零装配完毕后不再直接修改世界，所有动作经真实 Gateway 输入结算。
 */
internal sealed partial class MobaPredictionScenario
{
    internal TestScenario Scenario { get; }
    internal SortedDictionary<int, MobaScenarioInput> Timeline { get; }
    internal IReadOnlyList<string> Tags { get; }
    internal string Mode { get; }
    internal int LateFrame { get; }
    internal MobaConfigDatabase Configs { get; }
    internal int EndFrame { get; }
    private readonly bool _stateSync;
    private readonly bool _verifyStateMovement;
    private readonly bool _predictionNetworkOnly;
    private bool UsesStraightFlight => Tags.Contains("skill-straight-flight-n1");
    private bool UsesFiniteMotion => Tags.Contains("skill-finite-motion-n2");
    private bool UsesMovementBatch => Tags.Contains("skill-movement-batch-n4");
    private bool SkillFirst => Tags.Contains("skill-movement-press-first-n4");
    private bool UsesFiniteExecution => Tags.Contains("skill-finite-execution-n3");
    private bool UsesNetworkSkill => UsesStraightFlight || UsesFiniteMotion || UsesFiniteExecution;
    private IWorldModule NetworkSkillRecipe() => UsesFiniteExecution
        ? new MobaFiniteExecutionScenarioRecipe(!Tags.Contains("skill-execution-buff-only"),
            !Tags.Contains("skill-execution-pipeline-only"), Tags.Contains("skill-execution-motion"), recoveryVersion: UsesMovementBatch ? 4 : 3)
        : UsesFiniteMotion
        ? new MobaFiniteMotionScenarioRecipe(Tags.Contains("skill-finite-motion-short") ? 10 : 6,
            Tags.Contains("skill-finite-motion-short") ? 350 : 800, Tags.Contains("skill-finite-motion-two-sources"))
        : StraightFlightRecipe();
    private MobaStraightFlightScenarioRecipe StraightFlightRecipe() => Tags.Contains("skill-straight-flight-short")
        ? new MobaStraightFlightScenarioRecipe(4, 250) : new MobaStraightFlightScenarioRecipe(8, 800);

    internal MobaPredictionScenario(string path, string mode, bool stateSync = false, bool verifyStateMovement = false,
        bool predictionNetworkOnly = false)
    {
        _stateSync = stateSync;
        _predictionNetworkOnly = predictionNetworkOnly;
        if (verifyStateMovement && !stateSync)
            throw new ArgumentException("Movement reconciliation probe requires the StateSync profile.");
        _verifyStateMovement = verifyStateMovement;
        Scenario = BattleScenarioCompiler.CompileFile(path);
        Timeline = MobaBattleScenarioFrameInputs.CompileTimeline(Scenario, out var timelineEnd);
        Tags = BattleScenarioCodec.Load(path).Tags.ToArray();
        if (UsesNetworkSkill && (verifyStateMovement || Scenario.Actors.Count != 2))
            throw new ArgumentException("Straight flight requires two fixed roles and an independent skill prediction scope.");
        if (Tags.Contains(MobaTriggerSchedulerProbe.Tag) && (stateSync || Scenario.TickRate != 30))
            throw new ArgumentException("Trigger scheduler probe requires the 30Hz FrameSync smoke host.");
        Mode = mode;
        if (mode is not ("LateRemote" or "Match" or "OmitCast" or "OmitActiveCast" or "OppositeMovement"))
            throw new ArgumentException("Unsupported scenario prediction mode: " + mode);
        LateFrame = Tags.Contains("frame-rollback-last-input") ? Timeline.Last().Key :
            Timeline.Skip(Tags.Contains("frame-rollback-live") ? 1 : 0).First().Key;
        var late = Timeline[LateFrame];
        if ((mode is "OmitCast" or "OmitActiveCast") && late.Action != "cast_skill" ||
            mode == "OppositeMovement" && late.Action != "move_direction")
            throw new ArgumentException("Prediction mode does not match the selected scenario input.");
        var execution = Scenario.ResolveExecution();
        EndFrame = Math.Max(timelineEnd, execution.EndCondition.Kind == TestEndConditionKinds.Duration
            ? ToFrames(execution.EndCondition.DurationMs) : 0) + ToFrames(execution.SettleDurationMs);
        var assets = new ServerMobaTextAssetLoader();
        var builder = new WorldContainerBuilder();
        builder.RegisterInstance<AbilityKit.Ability.Config.ITextAssetLoader>(assets);
        new MobaWorldBootstrapModule().Configure(builder);
        using var container = builder.Build();
        Configs = container.Resolve<MobaConfigDatabase>();
    }

    internal int ToFrames(int milliseconds) => (int)Math.Ceiling(milliseconds * Scenario.TickRate / 1000d);
    internal int PredictionDurationSeconds(int minimumSeconds) =>
        Math.Max(minimumSeconds, Math.Max(4, (int)Math.Ceiling(EndFrame / (double)Scenario.TickRate) + 3));
    internal int SpawnId(int index) => Scenario.Actors[index].TeamId * 100 + index + 1;

    internal MobaSmokeHeroLoadout Loadout(int index)
    {
        var actor = Scenario.Actors[index];
        if (!MobaHeroLoadoutResolver.TryResolveHeroConfig(Configs, actor.HeroId, out var character,
                out var basic, out var skills, out var error)) throw new InvalidOperationException(error);
        return new MobaSmokeHeroLoadout(actor.AttributeTemplateId > 0 ? actor.AttributeTemplateId : character.AttributeTemplateId,
            basic, (actor.SkillIds.Length > 0 ? actor.SkillIds : skills).ToList());
    }

    internal void Configure(WorldCreateOptions options)
    {
        /*
         * 只复制注册描述符，不解析临时容器内的任何服务。
         * 在正式容器解析原启动数据，再使用同一配方补齐帧零 loadout；不增加游戏协议。
         */
        using var metadata = options.ServiceBuilder.Build();
        var original = metadata.GetDescriptor(typeof(WorldInitData)) ??
            throw new InvalidOperationException("Scenario requires the formal room startup payload.");
        options.ServiceBuilder.Register<WorldInitData>(WorldLifetime.Singleton, services =>
        {
            var init = (WorldInitData)original.Factory(services);
            if (!MobaCreateWorldInitCodec.TryDeserialize(init.Payload, out var payload, out var error))
                throw new InvalidOperationException(error);
            var players = payload.Spec.Players.Select(player =>
            {
                var index = Enumerable.Range(0, Scenario.Actors.Count).Single(i => SpawnId(i) == player.SpawnIndex);
                var actor = Scenario.Actors[index];
                var position = actor.Position!.Value;
                return new MobaPlayerLoadout(player.PlayerId, player.TeamId, player.HeroId,
                    player.AttributeTemplateId, player.Level, player.BasicAttackSkillId, player.SkillIds,
                    player.SpawnIndex, hasSpawnPosition: 1, spawnX: position.X, spawnY: position.Y, spawnZ: position.Z,
                    enableBrainOnSpawn: false);
            }).ToArray();
            var spec = new MobaCreateWorldSpec(payload.Spec.MatchId, payload.Spec.MapId, Scenario.Seed,
                Scenario.TickRate, payload.Spec.InputDelayFrames, players, payload.Spec.GameplayId);
            var updated = new MobaCreateWorldInitPayload(payload.LocalPlayerId, in spec, payload.OpCode, payload.Payload);
            return new WorldInitData(init.OpCode, MobaCreateWorldInitCodec.Serialize(in updated));
        });
        options.Modules.Add(new SetupModule(this));
        if (UsesNetworkSkill) options.Modules.Add(NetworkSkillRecipe());
        if (Tags.Contains(MobaTriggerSchedulerProbe.Tag)) options.Modules.Add(new MobaTriggerSchedulerProbe.Module());
        options.Modules.Add(new MobaGmModule(new WorldInputCommandSwitch(true, _stateSync
            ? new[] { MobaGmCapabilities.EditActor, MobaGmCapabilities.Lifecycle, MobaGmCapabilities.Cooldowns }
            : new[] { MobaGmCapabilities.EditActor, MobaGmCapabilities.EditOtherResources, MobaGmCapabilities.Cooldowns })));
    }

    internal Dictionary<string, PlayerId> Players(WireRoomSnapshot snapshot) =>
        Enumerable.Range(0, Scenario.Actors.Count).ToDictionary(i => Scenario.Actors[i].Alias,
            i => new PlayerId(snapshot.Players!.Single(player => player.SpawnPointId == SpawnId(i)).PlayerId.ToString()));

    internal Dictionary<string, int> ActorIds(IWorldResolver services, IReadOnlyDictionary<string, PlayerId> players) =>
        players.ToDictionary(pair => pair.Key, pair => services.Resolve<MobaPlayerActorMapService>().TryGetActorId(pair.Value, out var id)
            ? id : throw new InvalidOperationException("Scenario actor is missing: " + pair.Key));

    private sealed class SetupModule(MobaPredictionScenario plan) : IWorldModule, IEntitasSystemsInstaller
    {
        public void Configure(WorldContainerBuilder builder) { }
        public void Install(Entitas.IContexts contexts, Entitas.Systems systems, IWorldResolver services)
        {
            var players = services.Resolve<WorldInitData>();
            if (!MobaCreateWorldInitCodec.TryDeserialize(players.Payload, out var payload)) throw new InvalidOperationException("Invalid fixture init.");
            var aliases = Enumerable.Range(0, plan.Scenario.Actors.Count).ToDictionary(i => plan.Scenario.Actors[i].Alias,
                i => payload.Spec.Players.Single(player => player.SpawnIndex == plan.SpawnId(i)).PlayerId);
            MobaBattleScenarioFrameInputs.ApplySetup(plan.Scenario, services.Resolve<MobaActorRegistry>(),
                plan.ActorIds(services, aliases), services.Resolve<MobaConfigDatabase>());
        }
    }

    internal async Task<MobaSmokeResult> RunRoomAsync(string host, int port, string template, string evidenceRoot,
        string networkControl, MobaSmokeNetworkOptions network, int minimumSeconds, CancellationToken token)
    {
        var clients = Enumerable.Range(0, Scenario.Actors.Count)
            .Select(i => new MobaSmokeClient("scenario-" + i, host, port, template, network)).ToArray();
        try
        {
            foreach (var client in clients) await client.LoginAsync(token);
            var created = await clients[0].CreateRoomAsync(token, Scenario.Actors.Count, Scenario.TickRate, Scenario.Seed);
            if (!created.Success) throw new InvalidOperationException(created.Message);
            for (var i = 1; i < clients.Length; i++)
                if (!(await clients[i].JoinRoomAsync(created.RoomId, token)).Success) throw new InvalidOperationException("Scenario join failed.");
            for (var i = 0; i < clients.Length; i++)
            {
                var actor = Scenario.Actors[i];
                await clients[i].PickHeroAsync(created.RoomId, actor.HeroId, actor.TeamId, SpawnId(i), token, Loadout(i));
                await clients[i].SetReadyAsync(created.RoomId, token);
            }
            var loading = await clients[0].BeginLoadingAsync(created.RoomId, token);
            if (!loading.Success) throw new InvalidOperationException(loading.Message);
            foreach (var client in clients) await client.ReportAssetsLoadedAsync(created.RoomId, loading.Snapshot, token);
            WireRoomSnapshotRes current;
            do
            {
                current = await clients[0].GetSnapshotAsync(created.RoomId, token);
                if (!current.Success) throw new InvalidOperationException(current.Message);
                if (current.Snapshot.Phase != (int)RoomPhase.InBattle) await Task.Delay(50, token);
            } while (current.Snapshot.Phase != (int)RoomPhase.InBattle);
            var players = Players(current.Snapshot);
            var localIndex = Enumerable.Range(0, Scenario.Actors.Count)
                .Single(index => !string.IsNullOrEmpty(Scenario.Actors[index].PlayerId));
            var localAlias = Scenario.Actors[localIndex].Alias;
            if (_stateSync)
            {
                using var networkStop = CancellationTokenSource.CreateLinkedTokenSource(token);
                var networkUpdates = WatchNetworkAsync();
                try { await RunStateSyncAsync(clients, created, current.Snapshot, players, evidenceRoot, token); }
                finally
                {
                    networkStop.Cancel();
                    try { await networkUpdates; } catch (OperationCanceledException) when (networkStop.IsCancellationRequested) { }
                }
                return new MobaSmokeResult(created.RoomId, created.NumericRoomId, current.Snapshot.BattleId,
                    current.Snapshot.WorldId, current.Snapshot.Phase, clients.Length, current.Snapshot.RoomRevision);

                async Task WatchNetworkAsync()
                {
                    var revisions = new string[clients.Length];
                    while (!networkStop.IsCancellationRequested)
                    {
                        for (var i = 0; i < clients.Length; i++)
                            clients[i].PollNetworkControl(!_predictionNetworkOnly || i == localIndex ? networkControl : null, ref revisions[i]);
                        await Task.Delay(30, networkStop.Token);
                    }
                }
            }
            var playerId = uint.Parse(players[localAlias].Value);
            /*
             * 每一条提交输入的连接都先绑定正式结算协议；本地玩家随后由预测连接接管。
             */
            for (var i = 0; i < clients.Length; i++)
                if (i != localIndex)
                    await clients[i].SubscribeSettledAsync(created.NumericRoomId, current.Snapshot.WorldId,
                        current.Snapshot.BattleId, false, token);
            using var prediction = new MobaSmokeClient("prediction", host, port, template, network);
            await prediction.BindSessionAsync(clients[localIndex].SessionToken, token);
            var binding = await prediction.SubscribeSettledAsync(created.NumericRoomId, current.Snapshot.WorldId,
                current.Snapshot.BattleId, false, token);
            var senders = Enumerable.Range(0, clients.Length).ToDictionary(i => players[Scenario.Actors[i].Alias].Value, i => clients[i]);
            try
            {
                await MobaPredictionProbe.RunAsync(prediction, clients[0], playerId, current.Snapshot, binding, playerId,
                    evidenceRoot, networkControl, PredictionDurationSeconds(minimumSeconds),
                    false, 1, token, this, senders);
            }
            finally { prediction.ExportNetworkEvidence(Path.Combine(evidenceRoot, "network-evidence.json")); }
            return new MobaSmokeResult(created.RoomId, created.NumericRoomId, current.Snapshot.BattleId,
                current.Snapshot.WorldId, current.Snapshot.Phase, clients.Length, current.Snapshot.RoomRevision);
        }
        finally
        {
            try
            {
                if (_predictionNetworkOnly)
                    for (var index = 0; index < clients.Length; index++)
                        clients[index].ExportNetworkEvidence(Path.Combine(evidenceRoot, $"scenario-network-{index}.json"));
            }
            finally { foreach (var client in clients) client.Dispose(); }
        }
    }
}
