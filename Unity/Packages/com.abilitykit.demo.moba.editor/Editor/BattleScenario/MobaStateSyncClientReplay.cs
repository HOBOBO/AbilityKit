using System;
using System.Collections.Generic;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Management;
using AbilityKit.Ability.World.Services;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.EntitasAdapters;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Demo.Moba.Services.Projection;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Game.Battle;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Flow;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Battle;
using AbilityKit.Network.Battle.Projection;
using SkillReplayCase = AbilityKit.BattleScenario.Editor.LocalStateSyncReplay.SkillReplayCase;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// 用内置时间表给正式客户端投递类型化快照。模拟的是连接和权威来源，
    /// 正式配方通过快照提交端口导入权威世界，再由战斗候选世界重演。
    /// </summary>
    internal static partial class MobaStateSyncClientReplay
    {
        private const string BattleId = "scenario-statesync-battle";
        private const int ActorOnlySnapshotSchema = 1;
        private static readonly WorldId World = new WorldId("1");
        private static readonly PlayerId Player = new PlayerId("1");

        private static NetworkTransport CreateLocalTransport()
        {
            var options = NetworkTransportOptionsFactory.Create(new NetworkTransportOptionsFactoryOptions
            {
                Host = "offline",
                Port = 1,
                RoomId = 1,
                BattleId = BattleId,
                SessionToken = "local",
                TransportFactory = () => throw new NotSupportedException("Offline preview does not create a transport."),
                UseFixedBaselineStateSync = true,
                UseScopedStateSyncInput = true,
                ScopedInputWorldId = 1,
                ScopedInputPlayerId = 1,
            });
            options.ConnectionFactory = () => new DisconnectedConnection();
            options.TransportFactory = null;
            return new NetworkTransport(options);
        }

        internal static LocalStateSyncReplay CaptureSkill(SkillReplayCase skillRecipe) => CaptureSkill(skillRecipe, null);

        internal static LocalStateSyncReplay CaptureSkill(SkillReplayCase skillRecipe,
            Action<AbilityKit.Demo.Moba.Share.PresentationCueData[], float> inspectInFlightHud,
            bool reuseCandidateConfigDescriptions = false)
        {
            foreach (var step in PrepareSkill(skillRecipe, inspectInFlightHud, reuseCandidateConfigDescriptions))
                if (step != null) return step;
            throw new InvalidOperationException("本地录制未生成完整回放。");
        }

        /// <summary>
        /// 使用与同步验收相同的录制实现；只在编辑器录制阶段让出调度，不改变逻辑 Tick。
        /// </summary>
        internal static IEnumerable<LocalStateSyncReplay> PrepareSkill(SkillReplayCase skillRecipe) => PrepareSkill(skillRecipe, null);

        private static IEnumerable<LocalStateSyncReplay> PrepareSkill(SkillReplayCase skillRecipe,
            Action<AbilityKit.Demo.Moba.Share.PresentationCueData[], float> inspectInFlightHud,
            bool reuseCandidateConfigDescriptions = false)
        {
            var rejectBeforeRelease = skillRecipe == SkillReplayCase.BattleCastMoveRejectBeforeRelease;
            var retryCast = skillRecipe == SkillReplayCase.BattleCastRetryWindup;
            var windup = skillRecipe == SkillReplayCase.BattleCastWindup;
            var combinedBattleCandidate = rejectBeforeRelease || retryCast;
            var firstHit = skillRecipe is SkillReplayCase.FirstHitMatch or SkillReplayCase.FirstHitCorrection;
            var formalFlight = firstHit || skillRecipe is SkillReplayCase.BattleFlightMatch or SkillReplayCase.BattleFlightRestore or
                SkillReplayCase.BattleFlightReplay or SkillReplayCase.BattleFlightReject or SkillReplayCase.BattleFlightRestoreAfterExpiry or
                SkillReplayCase.FixedRosterFlight;
            var skillMotion = skillRecipe is SkillReplayCase.BattleSkillMotionMatch or SkillReplayCase.BattleSkillMotionReject;
            var castDeniedByOpponent = skillRecipe == SkillReplayCase.BattleCastDeniedByOpponent;
            var remoteDirection = skillRecipe is SkillReplayCase.RemoteDirectionMatch or SkillReplayCase.RemoteDirectionReverse;
            var rosterReplacement = skillRecipe is SkillReplayCase.RosterReplacement or SkillReplayCase.RosterReplacementMissingProof;
            var formalCast = windup || combinedBattleCandidate || skillRecipe is SkillReplayCase.BattleCastConfirmed or SkillReplayCase.BattleCastRejected;
            if (!formalCast && !formalFlight && !skillMotion && !castDeniedByOpponent && !remoteDirection && !rosterReplacement)
                throw new ArgumentOutOfRangeException(nameof(skillRecipe), skillRecipe, "旧诊断配方仅支持导入录像，不再生成。");
            if (reuseCandidateConfigDescriptions && !formalCast)
                throw new ArgumentException("试点只接入正式施法配方的本地候选。", nameof(skillRecipe));

            using var candidateConfigReuse = reuseCandidateConfigDescriptions ? new LocalCandidateConfigDescriptionReuse() : null;

            const int tickRate = BattleCastTickRate;
            var fixedDelta = 1f / tickRate;
            using var transport = CreateLocalTransport();
            using var session = new BattleLogicSession(new BattleLogicSessionOptions
            {
                Mode = BattleLogicMode.Remote,
                WorldId = World,
                PlayerId = Player.Value,
                AutoConnect = false,
                AutoCreateWorld = false,
                AutoJoin = false,
            }, transport);
            var installer = new LocalAuthorityInstaller();
            var hostedRuntime = (rejectBeforeRelease || retryCast || formalFlight || rosterReplacement) ? new BattleSessionRuntime() : null;
            var host = hostedRuntime == null ? null : new BattleSessionFeature(null, null, null, installer, runtime: hostedRuntime);
            using var replication = hostedRuntime?.Replication ?? new BattleReplicationRuntime();
            var handles = hostedRuntime?.Handles ?? new BattleSessionHandles();
            var state = hostedRuntime?.State ?? new BattleSessionState();
            var simulation = hostedRuntime?.Simulation ?? new BattleSimulationRuntime(state, handles, installer);
            using var recovery = hostedRuntime?.Recovery ?? new AuthoritativeStateRecoveryRuntime(replication,
                new ReliableBattleEventDeliveryRuntime(_ => System.Threading.Tasks.Task.CompletedTask),
                new BattleAuthoritativeWorldRecoveryPort(simulation, handles));
            var world = new BattleStartPlanWorldOptions(World.Value, "battle", "scenario", Player.Value, tickRate, 0);
            var sync = new BattleStartPlanSyncOptions(BattleSyncMode.SnapshotAuthority, default, null);
            var authority = new BattleStartPlanAuthorityOptions(false, false);
            var gateway = new BattleStartPlanGatewayOptions(useGatewayTransport: false, "offline", 1, 1, "local", "", "", false, false,
                "", 0, 0, BattleId, useScopedStateSyncInput: true);
            var planOptions = new BattleStartPlanOptions(in world, BattleHostMode.GatewayRemote, in sync, in authority,
                in gateway, default, default, default, default);
            var plan = new BattleStartPlan(in planOptions);
            var stream = Guid.NewGuid();
            var inputGeneration = transport.Options.StateSyncInputGeneration;
            var context = BattleContext.Rent();
            try
            {
                handles.Session = session;
                handles.Phase.Ctx = context;
                state.Plan = context.Plan = plan;
                context.RuntimeWorldId = World;
                context.HasRuntimeWorldId = true;
                recovery.AttachStateSyncTransport(transport, 1, null, context, in plan, fixedDelta,
                    _ => { }, () => { });
                if (firstHit)
                    yield return CaptureFirstHitTrack(skillRecipe == SkillReplayCase.FirstHitCorrection, stream, inputGeneration,
                        recovery.LocalReplayGeneration, host, hostedRuntime.TickLoop);
                else if (formalFlight)
                    yield return CaptureBattleFlightTrack(skillRecipe, stream, inputGeneration, recovery.LocalReplayGeneration,
                        host, hostedRuntime.TickLoop);
                else if (rosterReplacement)
                    yield return CaptureRosterReplacementTrack(skillRecipe == SkillReplayCase.RosterReplacementMissingProof,
                        stream, inputGeneration, recovery, host, hostedRuntime.TickLoop);
                else if (skillMotion)
                {
                    foreach (var step in CaptureSkillMotionTrack(skillRecipe == SkillReplayCase.BattleSkillMotionReject, stream, inputGeneration,
                        recovery, () => simulation.RemoteDrivenLastTickedFrame,
                        actorId => ToPose(recovery.ResolveCommittedProjection().ExtractFull(actorId)), inspectInFlightHud))
                        yield return step;
                }
                else if (remoteDirection)
                    yield return CaptureRemoteDirectionTrack(skillRecipe == SkillReplayCase.RemoteDirectionReverse, stream, inputGeneration, recovery);
                else if (castDeniedByOpponent)
                    yield return CaptureOpponentCastDenialTrack(stream, inputGeneration, recovery,
                        () => simulation.RemoteDrivenLastTickedFrame,
                        actorId => ToPose(recovery.ResolveCommittedProjection().ExtractFull(actorId)));
                else yield return CaptureBattleCastTrack(skillRecipe == SkillReplayCase.BattleCastConfirmed, windup, combinedBattleCandidate,
                    rejectBeforeRelease, retryCast, stream, inputGeneration,
                    recovery, () => simulation.RemoteDrivenLastTickedFrame, actorId =>
                        ToPose(recovery.ResolveCommittedProjection().ExtractFull(actorId)), host, hostedRuntime?.TickLoop,
                    candidateConfigReuse);
            }
            finally
            {
                try { recovery.Dispose(); }
                finally
                {
                    try { simulation.DisposeRemoteDrivenWorld(); }
                    finally
                    {
                        handles.Phase.Ctx = null;
                        handles.Session = null;
                        BattleContext.Return(context);
                    }
                }
            }
        }

        private static LocalStateSyncReplay.ActorPose ToPose(ActorProjectionData actor) =>
            new LocalStateSyncReplay.ActorPose
            {
                X = actor.PosX, Y = actor.PosY, Z = actor.PosZ,
                Qx = actor.RotX, Qy = actor.RotY, Qz = actor.RotZ, Qw = actor.RotW,
            };

        private static LocalStateSyncReplay.ActorPose ToPose(Transform3 pose) =>
            new LocalStateSyncReplay.ActorPose
            {
                X = pose.Position.X, Y = pose.Position.Y, Z = pose.Position.Z,
                Qx = pose.Rotation.X, Qy = pose.Rotation.Y, Qz = pose.Rotation.Z, Qw = pose.Rotation.W,
            };

        private sealed class LocalAuthorityInstaller : IBattleSessionWorldInstaller
        {
            public void EnsureRemoteDrivenStarted(RemoteDrivenWorldInstallOptions options)
            {
                if (options.Handles.World != null) return;
                var worlds = new WorldManager(new RegistryWorldFactory(new WorldTypeRegistry().RegisterEntitasWorld("battle")));
                var runtimeOptions = new HostRuntimeOptions();
                var runtime = new HostRuntime(worlds, runtimeOptions);
                StateSyncWorldRuntime.CreateModules(options.FixedDeltaSeconds).InstallAll(runtime, runtimeOptions);

                var services = new WorldContainerBuilder();
                services.AddModule(new DefaultWorldServicesModule());
                var loader = new AbilityKit.Demo.Moba.View.Config.ResourcesTextAssetLoader();
                var config = new MobaConfigDatabase(textAssetLoader: loader);
                new LubanGroupsMobaConfigLoadProfile(loader).Load(config);
                services.RegisterInstance(config);
                services.RegisterType<MobaActorRegistry, MobaActorRegistry>(WorldLifetime.Singleton);
                services.RegisterType<MobaEntityManager, MobaEntityManager>(WorldLifetime.Singleton);
                services.RegisterType<IMobaActorSpawnService, MobaActorSpawnService>(WorldLifetime.Singleton);
                services.RegisterType<IActorProjectionProducer, MobaActorProjectionProducer>(WorldLifetime.Singleton);
                services.Register<ActorEntityInitPipeline>(WorldLifetime.Scoped, resolver => new ActorEntityInitPipeline(resolver));
                services.Register<MobaLogicWorldStateImporter>(WorldLifetime.Scoped, resolver =>
                    new MobaLogicWorldStateImporter(resolver.Resolve<MobaActorRegistry>(), resolver.Resolve<IMobaActorSpawnService>(),
                        resolver.Resolve<MobaConfigDatabase>(), resolver.Resolve<ActorEntityInitPipeline>()));
                var create = new WorldCreateOptions(World, "battle") { ServiceBuilder = services };
                create.SetEntitasContextsFactory(new MobaEntitasContextsFactory());
                options.Handles.BindWorldRuntime(new RemoteDrivenWorldRuntime(World, worlds, runtime, runtime.CreateWorld(create)));
                options.ResetTickState();
            }

            public void EnsureConfirmedAuthorityStarted(ConfirmedAuthorityWorldInstallOptions options) =>
                throw new NotSupportedException("此用例不启动帧同步权威世界。");
        }

        private sealed class DisconnectedConnection : IConnection
        {
            public ConnectionState State => ConnectionState.Disconnected;
            public bool IsConnected => false;
            public event Action Connected { add { } remove { } }
            public event Action Disconnected { add { } remove { } }
            public event Action<Exception> Error { add { } remove { } }
            public event Action<uint, uint, ArraySegment<byte>> PacketReceived { add { } remove { } }
            public event Action<uint, ArraySegment<byte>> ServerPushReceived { add { } remove { } }
            public event Action<string, string> Kicked { add { } remove { } }
            public void Open(string host, int port) => throw new NotSupportedException("此用例禁止连接。");
            public void Send(uint opCode, ArraySegment<byte> payload, ushort flags = 0, uint seq = 0) =>
                throw new NotSupportedException("此用例禁止发送。");
            public void Close() { }
            public void Tick(float deltaTime) { }
            public void Dispose() { }
        }
    }
}
