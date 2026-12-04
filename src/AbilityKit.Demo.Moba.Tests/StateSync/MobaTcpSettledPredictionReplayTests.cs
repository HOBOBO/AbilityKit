using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.FrameSync;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Management;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.Services.Attributes;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Console.Battle.Config;
using AbilityKit.Demo.Moba.Console.Bootstrap;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.StateSync;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Worlds.Blueprints;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Protocol;
using AbilityKit.Network.Runtime;
using AbilityKit.Network.Runtime.Conditioning;
using AbilityKit.Protocol.Moba.SettledFrames;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

[Collection("Moba lifecycle preparation")]
public sealed class MobaTcpSettledPredictionReplayTests
{
    private const float Delta = 1f / 30f;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tcp_server_push_with_receive_delay_drives_formal_moba_prediction_rollback(bool remoteStops)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var accept = listener.AcceptTcpClientAsync();

        var dispatch = new QueuedDispatcher();
        var connection = new ConnectionManager(() => new TcpTransport(), new ConnectionOptions
        {
            EnableReconnect = false,
            HeartbeatInterval = TimeSpan.Zero
        }, dispatch);
        var middleware = new NetworkConditioningMiddleware(
            new NetworkConditionScenario(NetworkConditionProfile.Ideal,
                new NetworkConditionScenario.Phase(0, long.MaxValue,
                    new NetworkConditionProfile(80, 0, 0, 0, 0), NetworkConditionDirection.Inbound)),
            seed: 41, decisionCapacity: 64, maxPendingPackets: 64);
        connection.PipelineCreated += pipeline => pipeline.AddFirst(middleware);
        connection.MiddlewareTick += middleware.Advance;
        var incoming = new ConcurrentQueue<WireSettledFrame>();
        connection.ServerPushReceived += (opcode, payload) =>
        {
            Assert.Equal((uint)SettledFrameProtocol.FramePushed, opcode);
            incoming.Enqueue(SettledFrameProtocol.Decode<WireSettledFrame>(payload));
        };
        connection.Open("127.0.0.1", port);
        using var accepted = await accept;
        using var serverStream = accepted.GetStream();
        using var stopPump = new CancellationTokenSource();
        var pump = Task.Run(async () =>
        {
            while (!stopPump.IsCancellationRequested)
            {
                dispatch.Drain();
                connection.Tick(0.005f);
                await Task.Delay(5, stopPump.Token);
            }
        });

        var authorityWorlds = new WorldManager(new Factory());
        var clientWorlds = new WorldManager(new Factory());
        using var local = new LocalInputs();
        var hooks = new HostRuntimeOptions();
        var host = new HostRuntime(clientWorlds, hooks);
        var limit = 0;
        var identity = new WireSettledIdentity
        {
            Version = SettledFrameProtocol.Version,
            RoomId = 17,
            WorldId = 23,
            BattleId = "tcp-rollback-test",
            RuntimeGeneration = Guid.NewGuid().ToString("N")
        };
        using var remote = new MobaSettledFrameReceiver(new WireSettledSubscribeResponse
        {
            Identity = identity,
            TickRate = 30,
            LastSettledFrame = 0
        });
        var driver = new ClientPredictionDriverModule(null!, _ => local, _ => limit,
            maxPredictionAheadFrames: 8, minPredictionWindow: 8, enableRollback: true,
            rollbackHistoryFrames: 32,
            buildRollbackRegistry: MobaRollbackRegistryBuilder.CreateForPrediction,
            resolveSettledFrames: _ => remote);
        try
        {
            while (!connection.IsConnected) await Task.Delay(5);
            var authority = Create(authorityWorlds, "tcp-authority", false);
            var client = Create(clientWorlds, "tcp-client", true);
            var actorIds = client.Services.Resolve<MobaPlayerActorMapService>();
            Assert.True(actorIds.TryGetActorId(new PlayerId("1"), out var actorId));
            Assert.True(authority.Services.Resolve<MobaPlayerActorMapService>()
                .TryGetActorId(new PlayerId("1"), out var authorityActorId));
            Assert.Equal(authorityActorId, actorId);

            driver.Install(host, hooks);
            hooks.WorldCreated.Invoke(client);
            var authorityClock = (FrameTime)authority.Services.Resolve<IFrameTime>();
            var authorityInputs = authority.Services.Resolve<MobaInputCoordinator>();
            var authorityProviders = Providers(authority);
            var clientProviders = Providers(client);
            var authorityFrames = new Dictionary<int, uint> { [0] = State(authority, authorityActorId) };
            var providerFrames = new Dictionary<int, byte[][]> { [0] = Snapshot(authorityProviders, 0) };
            var frames = new List<WireSettledFrame>
            {
                new() { Identity = identity, Frame = 0, InitialCheckpoint = true,
                    Commands = Array.Empty<WireSettledCommand>(), Decisions = Array.Empty<WireSettledDecision>() }
            };
            for (var frame = 1; frame <= 5; frame++)
            {
                var index = new FrameIndex(frame);
                authorityClock.StepTo(index, Delta);
                using var capture = authorityInputs.BeginAuthorityFrameCapture(index);
                var inputs = remoteStops && (frame == 1 || frame == 4)
                    ? new[] { new PlayerInputCommand(index, new PlayerId("1"), MobaOpCodes.Input.Move,
                        MobaMoveCodec.Serialize(frame == 1 ? 1 : 0, 0)) }
                    : Array.Empty<PlayerInputCommand>();
                Assert.True(capture.Submit(inputs));
                authority.Tick(Delta);
                Assert.True(capture.TryComplete(authority.Services.Resolve<IWorldFrameGuard>().CanCommit,
                    out var outcomes, out var decisions));
                authorityFrames.Add(frame, State(authority, authorityActorId));
                providerFrames.Add(frame, Snapshot(authorityProviders, frame));
                frames.Add(new WireSettledFrame
                {
                    Identity = identity,
                    Frame = frame,
                    Commands = outcomes.Select(outcome => new WireSettledCommand
                    {
                        Ordinal = outcome.Ordinal,
                        PlayerId = 1,
                        OpCode = inputs[outcome.Ordinal].OpCode,
                        Disposition = (byte)outcome.Disposition,
                        ExecutedPayload = outcome.Disposition == MobaFrameInputDisposition.Executed
                            ? outcome.CopyExecutedInput().Payload : []
                    }).ToArray(),
                    Decisions = Array.Empty<WireSettledDecision>()
                });
            }

            await Send(frames[0]);
            await Send(frames[1]);
            await WaitUntil(() => incoming.Count >= 2);
            DrainIncoming();
            limit = 1;
            host.Tick(Delta);
            Assert.True(driver.TryGetFrames(client.Id, out var confirmed, out var predicted));
            Assert.Equal(1, confirmed.Value);
            Assert.Equal(1, predicted.Value);

            if (!remoteStops)
            {
                var movement = new PlayerInputCommand(new FrameIndex(2), new PlayerId("1"),
                    MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(1, 0));
                local.Enqueue(new LocalPlayerInputEvent(movement.Frame, movement.Player, movement.OpCode, movement.Payload));
            }
            limit = 5;
            for (var frame = 2; frame <= 5; frame++)
            {
                host.Tick(Delta);
                Assert.True(driver.TryGetFrames(client.Id, out confirmed, out predicted));
                Assert.Equal(1, confirmed.Value);
                Assert.Equal(frame, predicted.Value);
                if (remoteStops && frame < 4)
                {
                    Assert.NotEqual(authorityFrames[1], State(client, actorId));
                    Assert.Equal(authorityFrames[frame], State(client, actorId));
                }
            }
            Assert.NotEqual(authorityFrames[5], State(client, actorId));

            for (var frame = 2; frame <= 5; frame++) await Send(frames[frame]);
            var deadline = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < deadline)
            {
                DrainIncoming();
                host.Tick(Delta);
                if (driver.TryGetFrames(client.Id, out confirmed, out predicted) &&
                    confirmed.Value == 5 && predicted.Value == 5 && !driver.IsReplaying) break;
                await Task.Delay(2);
            }

            Assert.True(driver.TryGetFrames(client.Id, out confirmed, out predicted));
            Assert.Equal(5, confirmed.Value);
            Assert.Equal(5, predicted.Value);
            Assert.Equal(1, driver.TotalRollbackCount);
            Assert.Equal(0, driver.TotalRollbackRestoreFailed);
            Assert.False(driver.IsReplaying);
            Assert.Equal(authorityFrames[5], State(client, actorId));
            Assert.Equal(providerFrames[5], Snapshot(clientProviders, 5));
            Assert.True(middleware.GetStats().InboundDelivered >= 6);
            Assert.Contains(middleware.SnapshotDecisions(), decision =>
                decision.Inbound && decision.OpCode == SettledFrameProtocol.FramePushed && decision.DeliverAtMs > decision.ObservedAtMs);

            async Task Send(WireSettledFrame frame)
            {
                var payload = SettledFrameProtocol.Encode(frame);
                var bytes = new byte[NetworkFrameCodec.GetFrameSize(payload.Length)];
                NetworkFrameCodec.WriteFrame(bytes,
                    new NetworkPacketHeader(NetworkPacketFlags.ServerPush, SettledFrameProtocol.FramePushed, 0, (uint)payload.Length),
                    payload);
                await serverStream.WriteAsync(bytes);
            }

            void DrainIncoming()
            {
                while (incoming.TryDequeue(out var frame)) remote.Receive(frame);
            }

            async Task WaitUntil(Func<bool> predicate)
            {
                var until = DateTime.UtcNow.AddSeconds(5);
                while (!predicate() && DateTime.UtcNow < until) await Task.Delay(2);
                Assert.True(predicate(), "Timed out waiting for the real TCP server push.");
            }
        }
        finally
        {
            driver.Uninstall(host, hooks);
            clientWorlds.DisposeAll();
            authorityWorlds.DisposeAll();
            stopPump.Cancel();
            try { await pump; }
            catch (OperationCanceledException) { }
            connection.Dispose();
        }
    }

    private static uint State(IWorld world, int actorId) =>
        new MobaAuthoritativeStateHashCalculator().Compute(world.Services.Resolve<MobaLogicWorldRunGateService>().InGame,
            world.Services.Resolve<MobaActorRegistry>());

    private static IRollbackStateProvider[] Providers(IWorld world)
    {
        var actors = world.Services.Resolve<MobaActorRegistry>();
        return
        [
            new MobaSkillPipelineRollbackProvider(world.Services.Resolve<SkillCastCoordinator>()),
            world.Services.Resolve<MobaTriggerExecutionRuntimeService>(),
            new MobaActorMotionRollbackProvider(actors),
            new MobaMotionRuntimeDependencyRollbackProvider(actors,
                world.Services.Resolve<MobaMotionRuntimeDependencyService>())
        ];
    }

    private static byte[][] Snapshot(IRollbackStateProvider[] providers, int frame) =>
        providers.Select(provider => provider.Export(new FrameIndex(frame))).ToArray();

    private static IWorld Create(WorldManager worlds, string id, bool prediction)
    {
        var config = BattleStartConfig.CreateDefault();
        config.WorldId = id;
        config.EnableClientPrediction = prediction;
        config.InputDelayFrames = 0;
        config.PlayerId = "1";
        var player = config.Players[0];
        config.Players = [player];
        player.PlayerId = "1";
        player.HeroId = player.AttributeTemplateId = 3003;
        player.BasicAttackSkillId = 30030101;
        player.SkillIds = [30030201, 30030301, 30030401, 30030501];
        player.PositionX = player.PositionZ = 100;
        player.EnableBrainOnSpawn = false;
        var builder = WorldServiceContainerFactory.CreateWithAttributes(WorldServiceProfile.All,
            [typeof(WorldServiceContainerFactory).Assembly, typeof(MobaWorldBootstrapModule).Assembly], ["AbilityKit"]);
        builder.AddModule(new ConsoleConfigModule());
        builder.RegisterInstance(config.BuildLaunchSpec().ToWorldInitData(MobaWorldBootstrapModule.InitOpCode));
        builder.TryRegister<IFrameTime>(WorldLifetime.Singleton, _ => new FrameTime());
        var options = new WorldCreateOptions(new WorldId(id), MobaBattleWorldBlueprint.Type) { ServiceBuilder = builder };
        new MobaBattleWorldBlueprint().Configure(options);
        return worlds.Create(options);
    }

    private sealed class Factory : IWorldFactory
    {
        public IWorld Create(WorldCreateOptions options) => new EntitasWorld(options);
    }

    private sealed class LocalInputs : ILocalInputSource<LocalPlayerInputEvent[]>
    {
        private readonly Queue<LocalPlayerInputEvent[]> _batches = new();
        public int LocalFrame => 0;
        public void Dispose() => _batches.Clear();
        public void Enqueue(LocalPlayerInputEvent input) => _batches.Enqueue([input]);
        public bool TryDequeue(out LocalPlayerInputEvent[] inputs)
        {
            inputs = _batches.Count > 0 ? _batches.Dequeue() : [];
            return inputs.Length > 0;
        }
    }

    private sealed class QueuedDispatcher : IDispatcher
    {
        private readonly ConcurrentQueue<Action> _actions = new();
        public void Post(Action action) => _actions.Enqueue(action);
        public void Drain()
        {
            while (_actions.TryDequeue(out var action)) action();
        }
    }
}
