using System.Security.Cryptography;
using System.Text.Json;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.Host.WorldBlueprints;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.StateSync;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Services.Area;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Orleans.Contracts.Rooms;
using AbilityKit.Orleans.Grains.Gameplay;
using AbilityKit.Orleans.Grains.Gameplays.Moba.Battle;
using AbilityKit.Orleans.MobaSmoke;
using AbilityKit.Ability.Host;

/*
 * 仅 smoke 宿主装配的只读帧末观察器。证据写本地文件，不进入游戏协议，
 * 不改变权威输入、世界时钟、回滚注册或玩法状态。
 */
internal sealed record MobaPredictionSample(int Frame, uint Hash, string[] Providers, int Actors,
    string Actions, int ActivePipelines, int ActiveTriggers, int AbilityMotionSources, int Confirmed,
    MobaPredictionActor[] ActorStates, MobaPredictionDespawn[] Despawns, Dictionary<string, int> Activity, string Components, int RestoreFloor,
    string TriggerScheduler, string TriggerBefore, string[] TriggerCalls, FrameFieldEvidence[]? Fields = null);
internal sealed record MobaPredictionActor(int Id, int Version, uint Hash, int RequestFrame, int MinConfirmed, int Reason);
internal sealed record MobaPredictionDespawn(int Id, int Frame, int RequestFrame, int Version, int Reason);

internal static class MobaPredictionEvidence
{
    internal static ServerGameplayModuleCatalog CreateCatalog(string root, MobaPredictionScenario? scenario = null,
        bool writeEvidence = true, Action<MobaPredictionSample>? observe = null, bool stateSyncTickEvidence = false,
        Action<int, FrameInputEvidence[]>? executed = null, Action<int, FrameFieldEvidence[]>? beforeSettled = null,
        Action<IWorldResolver, int>? localFrameFault = null)
    {
        var catalog = scenario == null ? ServerGameplayModuleCatalog.Default : ServerGameplayModuleCatalog.CreateLocalMobaTestCatalog();
        var moba = catalog.ResolveModule(GameplayRoomTypes.Moba);
        var module = new ServerGameplayModule(moba.Descriptor, moba.SyncDeclaration, moba.CreateRoomAdapter,
            moba.CreateBattleRuntimeAdapter, moba.CreateWorldBlueprints().Select(blueprint =>
                (Func<IWorldBlueprint>)(() => new DelegateWorldBlueprint(blueprint.WorldType, options =>
                {
                    blueprint.Configure(options);
                    scenario?.Configure(options);
                    if (writeEvidence) options.Modules.Add(new ObserverModule(sample =>
                    {
                        var path = Path.Combine(root, "authority-" + options.Id.Value + ".jsonl");
                        File.AppendAllText(path, JsonSerializer.Serialize(sample) + Environment.NewLine);
                    }, false));
                    if (observe != null) options.Modules.Add(new ObserverModule(observe, true, localFrameFault));
                    if (executed != null && beforeSettled != null) options.Modules.Add(new ExecutionModule(executed, beforeSettled));
                    if (stateSyncTickEvidence) options.Modules.Add(new StateSyncTickModule(root));
                }))).ToArray());
        return new ServerGameplayModuleCatalog(catalog.Modules.Select(item => ReferenceEquals(item, moba) ? module : item).ToArray());
    }

    private sealed class ExecutionModule(Action<int, FrameInputEvidence[]> executed, Action<int, FrameFieldEvidence[]> beforeSettled) : IWorldModule
    {
        public void Configure(WorldContainerBuilder builder) => builder.Register<IWorldInputSink>(WorldLifetime.Scoped,
            services => new MobaFrameSyncExecutionObserver(services, executed, beforeSettled));
    }

    private sealed class StateSyncTickModule(string root) : IWorldModule
    {
        public void Configure(WorldContainerBuilder builder) => builder.RegisterInstance<IMobaStateSyncTickEvidenceSink>(new StateSyncTickSink(root));
    }

    private sealed class StateSyncTickSink(string root) : IMobaStateSyncTickEvidenceSink
    {
        private const int SampleLimit = 4096;
        private int _samples;

        public void Observe(MobaStateSyncTickEvidence evidence)
        {
            if (_samples >= SampleLimit) return;
            _samples++;
            File.AppendAllText(Path.Combine(root, "statesync-ticks-" + evidence.WorldId + ".jsonl"),
                JsonSerializer.Serialize(evidence) + Environment.NewLine);
        }
    }

    internal sealed class ObserverModule(Action<MobaPredictionSample> observe, bool fullState, Action<IWorldResolver, int>? localFrameFault = null) : IWorldModule, IEntitasSystemsInstaller
    {
        public void Configure(WorldContainerBuilder builder) => builder.Register<IWorldFrameGuard>(WorldLifetime.Scoped,
            services => new ObservedGuard(services.Resolve<MobaCombatFrameGuard>(), new Observer(services, observe, fullState, localFrameFault)));
        public void Install(Entitas.IContexts contexts, Entitas.Systems systems, IWorldResolver services) =>
            new Observer(services, observe, fullState).Initialize();
    }

    private sealed class ObservedGuard(MobaCombatFrameGuard inner, Observer observer) : IWorldFrameGuard
    {
        public bool CanAdvance => inner.CanAdvance;
        public bool CanCommit => inner.CanCommit;
        public void BeginFrame() { inner.BeginFrame(); observer.BeginFrame(); }
        public void CompleteFrame() { inner.CompleteFrame(); observer.Cleanup(); }
        public void FailFrame(Exception error) => inner.FailFrame(error);
    }

    private sealed class Observer(IWorldResolver services, Action<MobaPredictionSample> observe, bool fullState, Action<IWorldResolver, int>? localFrameFault = null)
        : Entitas.IInitializeSystem, Entitas.ICleanupSystem
    {
        private static readonly JsonSerializerOptions ActionJson = new() { IncludeFields = true };
        private IRollbackStateProvider[]? _providers;
        private readonly HashSet<int> _seenDespawns = new();
        private Dictionary<int, MobaPredictionActor> _previousActors = new();
        public void Initialize() => Capture();
        public void Cleanup()
        {
            localFrameFault?.Invoke(services, services.Resolve<IFrameTime>().Frame.Value);
            Capture();
        }
        public void BeginFrame()
        {
            if (services.TryResolve<MobaTriggerSchedulerProbe>(out var probe)) probe.BeginFrame();
        }
        private void Capture()
        {
            var actors = services.Resolve<MobaActorRegistry>();
            /*
             * 预测和独立参考世界使用正式预测注册表，覆盖其已声明的 Path 所有权。
             * 服务器只旁路记录权威结果，不为取证开启客户端导航和对象保留策略。
             */
            _providers ??= fullState ? MobaRollbackRegistryBuilder.CreateForPrediction(services.Resolve<IWorld>()).Providers.ToArray()
                : Array.Empty<IRollbackStateProvider>();
            var frame = services.Resolve<IFrameTime>().Frame;
            services.TryResolve<MobaTriggerSchedulerProbe>(out var triggerProbe);
            var hash = new MobaAuthoritativeStateHashCalculator().Compute(
                services.Resolve<MobaLogicWorldRunGateService>().InGame, actors);
            var actorStates = new List<MobaPredictionActor>();
            using var singleActor = new MobaActorRegistry();
            foreach (var pair in actors.Entries.OrderBy(pair => pair.Key))
            {
                singleActor.Register(pair.Key, pair.Value);
                var actorHash = new MobaAuthoritativeStateHashCalculator().Compute(
                    services.Resolve<MobaLogicWorldRunGateService>().InGame, singleActor);
                singleActor.Clear();
                var request = pair.Value.hasActorDespawnRequest ? pair.Value.actorDespawnRequest : null;
                actorStates.Add(new MobaPredictionActor(pair.Key, actors.GetEntityVersion(pair.Key), actorHash,
                    request?.RequestFrame ?? -1, request?.MinConfirmedFrame ?? -1, request == null ? -1 : (int)request.Reason));
            }
            var pending = new List<AbilityKit.Protocol.Moba.StateSync.MobaActorDespawnSnapshotEntry>();
            services.Resolve<MobaActorDespawnSnapshotService>().CopyPendingTo(pending);
            var despawns = pending.Where(entry => _seenDespawns.Add(entry.ActorId))
                .Select(entry => new MobaPredictionDespawn(entry.ActorId, frame.Value,
                    _previousActors.TryGetValue(entry.ActorId, out var previous) && previous.RequestFrame >= 0 ? previous.RequestFrame : frame.Value,
                    _previousActors.TryGetValue(entry.ActorId, out previous) ? previous.Version : 1, entry.Reason)).ToArray();
            _previousActors = actorStates.ToDictionary(actor => actor.Id);
            observe(new MobaPredictionSample(frame.Value, hash,
                _providers.Select(provider => provider.Key + ":" + Convert.ToHexString(SHA256.HashData(provider.Export(frame)))).ToArray(),
                actors.CopyActorIdsInOrder().Count,
                JsonSerializer.Serialize(actors.Entries.OrderBy(pair => pair.Key)
                    .Where(pair => pair.Value.hasCharacterHfsm && pair.Value.characterHfsm.Runtime != null)
                    .Select(pair => new { ActorId = pair.Key, Version = actors.GetEntityVersion(pair.Key),
                        pair.Value.characterHfsm.Runtime.Action }), ActionJson),
                actors.Entries.Count(pair => services.Resolve<SkillCastCoordinator>().TryGetLatestRunning(pair.Key, out _)),
                services.Resolve<MobaTriggerExecutionRuntimeService>().ActiveCount,
                actors.Entries.Where(pair => pair.Value.hasMotion && pair.Value.motion.Pipeline != null)
                    .Sum(pair => pair.Value.motion.Pipeline.CaptureSourceOrder().Count(source =>
                        source.GroupId == AbilityKit.Combat.MotionSystem.Core.MotionGroups.Ability)),
                services.Resolve<MobaAuthorityFrameService>().ConfirmedFrame.Value, actorStates.ToArray(), despawns,
                new Dictionary<string, int>
                {
                    ["buff"] = actors.Entries.Sum(pair => pair.Value.hasBuffs ? pair.Value.buffs.Active?.Count ?? 0 : 0),
                    ["projectile"] = services.Resolve<MobaProjectileLinkService>().ActiveCount,
                    ["area"] = services.Resolve<MobaAreaRuntimeService>().ActiveCount,
                    ["action"] = actors.Entries.Count(pair => pair.Value.hasCharacterHfsm && pair.Value.characterHfsm.Runtime != null &&
                        pair.Value.characterHfsm.Runtime.Action.SkillId > 0)
                }, fullState ? Convert.ToBase64String(_providers.Single(provider => provider.Key == MobaEntitasComponentRollbackProvider.DefaultKey).Export(frame)) : "",
                services.Resolve<MobaAuthorityFrameService>().TryGetRestoreFloor(out var floor) ? floor.Value : -1,
                triggerProbe == null ? "" : Convert.ToBase64String(services.Resolve<MobaTriggerExecutionRuntimeService>().Export(frame)),
                triggerProbe?.Before ?? "", triggerProbe?.DrainCalls() ?? Array.Empty<string>(),
                fullState ? MobaFrameSyncExecutionObserver.CaptureFields(actors, frame) : null));
        }
    }
}
