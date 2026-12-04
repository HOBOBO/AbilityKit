using AbilityKit.Ability.FrameSync;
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
using AbilityKit.Demo.Moba.Services.StateSync;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Worlds.Blueprints;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Runtime;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

[Collection("Moba lifecycle preparation")]
public sealed class MobaSettledPredictionReplayTests
{
    private const float Delta = 1f / 30f;

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false, true)]
    public void Late_settlement_preserves_unconfirmed_local_cast_and_matches_authority_each_frame(bool matchingMovement, bool inputDuringReplay, bool gm = false)
    {
        var authorityWorlds = new WorldManager(new Factory());
        var clientWorlds = new WorldManager(new Factory());
        using var remote = new FrameJitterBuffer<WorldSettledInputFrame>(0);
        var local = new LocalInputs();
        var options = new HostRuntimeOptions();
        var host = new HostRuntime(clientWorlds, options);
        var limit = 0;
        var driver = new ClientPredictionDriverModule(null!, _ => local, _ => limit,
            maxPredictionAheadFrames: 16, minPredictionWindow: 16, enableRollback: true,
            buildRollbackRegistry: MobaRollbackRegistryBuilder.CreateForPrediction,
            resolveSettledFrames: _ => remote);
        driver.Install(host, options);
        try
        {
            var policy = new WorldInputCommandSwitch(true, MobaGmCapabilities.EditActor);
            var authority = Create(authorityWorlds, "settled-authority", false, policy);
            var client = Create(clientWorlds, "settled-client", true, policy);
            options.WorldCreated.Invoke(client);
            var player = new PlayerId("player_1");
            var actors = client.Services.Resolve<MobaActorRegistry>();
            Assert.True(client.Services.Resolve<MobaPlayerActorMapService>().TryGetActorId(player, out var actorId));
            var version = actors.GetEntityVersion(actorId);
            var movement = new PlayerInputCommand(new FrameIndex(2), player, MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(1, 0));
            var castEvent = new SkillInputEvent(2, SkillInputPhase.Press,
                aimPos: new AbilityKit.Core.Mathematics.Vec3(100, 0, 110),
                aimDir: new AbilityKit.Core.Mathematics.Vec3(0, 0, 1),
                predictionKey: 1, targetFrame: 4, inputSequence: 1, entityVersion: version);
            var cast = new PlayerInputCommand(new FrameIndex(4), player, MobaOpCodes.Input.SkillInput, SkillInputCodec.Serialize(in castEvent));
            if (gm) cast = new PlayerInputCommand(new FrameIndex(4), player, MobaOpCodes.Input.DebugSetResource,
                MobaGmInputCodec.SerializeResource(MobaGmResource.Hp, AbilityKit.Deterministic.Fixed64.FromDouble(123).RawValue));
            var records = new Dictionary<int, WorldSettledInputFrame>();
            var expected = new Dictionary<int, (uint Hash, long Mana)>();
            for (var frame = 1; frame <= 8; frame++)
            {
                var inputs = frame == 2 ? new[] { movement } : frame == 4 ? new[] { cast } :
                    frame == 7 && inputDuringReplay ? new[] { new PlayerInputCommand(new FrameIndex(7), player,
                        MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(-1, 0)) } : Array.Empty<PlayerInputCommand>();
                var index = new FrameIndex(frame);
                ((FrameTime)authority.Services.Resolve<IFrameTime>()).StepTo(index, Delta);
                using var capture = authority.Services.Resolve<MobaInputCoordinator>().BeginAuthorityFrameCapture(index);
                Assert.True(capture.Submit(inputs));
                authority.Tick(Delta);
                Assert.True(capture.TryComplete(authority.Services.Resolve<IWorldFrameGuard>().CanCommit, out var outcomes, out var entries));
                var executed = outcomes.Where(item => item.Disposition == MobaFrameInputDisposition.Executed)
                    .Select(item => item.CopyExecutedInput()).ToArray();
                Assert.Equal(inputs.Length, executed.Length);
                records.Add(frame, new WorldSettledInputFrame(index, executed, new MobaSettledFrameMetadata(inputs.Length, entries)));
                expected.Add(frame, Read(authority, actorId));
            }

            remote.Add(1, records[1]);
            Tick(1, 1);
            for (var frame = 2; frame <= 6; frame++)
            {
                if (frame == 2)
                    local.Enqueue(new LocalPlayerInputEvent(movement.Frame, player, movement.OpCode,
                        matchingMovement ? movement.Payload : MobaMoveCodec.Serialize(-1, 0)));
                if (frame == 4) local.Enqueue(new LocalPlayerInputEvent(cast.Frame, player, cast.OpCode, cast.Payload));
                Tick(1, frame);
            }
            if (!gm) Assert.True(Read(client, actorId).Mana < expected[1].Mana, "The unconfirmed cast must execute locally.");
            else
            {
                Assert.Equal(AbilityKit.Deterministic.Fixed64.FromDouble(123),
                    actors.Entries.Single().Value.resourceContainer.Value.Map[ResourceType.Hp].Current);
                policy.Enabled = false;
            }

            remote.Add(2, records[2]);
            Tick(2, matchingMovement ? 6 : 2);
            if (!matchingMovement)
            {
                Assert.Equal(1, driver.TotalRollbackCount);
                Assert.Equal(1, driver.LastRollbackFrame.Value);
                Assert.True(driver.IsReplaying);
                Assert.Equal(expected[2], Read(client, actorId));
                for (var frame = 3; frame <= 6; frame++)
                {
                    if (frame == 3 && inputDuringReplay)
                        local.Enqueue(new LocalPlayerInputEvent(new FrameIndex(3), player,
                            MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(-1, 0), true));
                    Tick(2, frame);
                    Assert.Equal(expected[frame], Read(client, actorId));
                }
            }

            for (var frame = 3; frame <= 6; frame++)
            {
                remote.Add(frame, records[frame]);
                host.Tick(Delta);
                Assert.True(driver.TryGetFrames(client.Id, out var confirmed, out var predicted));
                Assert.Equal(frame, confirmed.Value);
                for (var attempt = 0; predicted.Value < 6 && attempt < 8; attempt++)
                {
                    host.Tick(Delta);
                    Assert.True(driver.TryGetFrames(client.Id, out confirmed, out predicted));
                }
                Assert.Equal(6, predicted.Value);
                Assert.Equal(expected[6], Read(client, actorId));
            }
            if (inputDuringReplay)
            {
                Tick(6, 7);
                Assert.Equal(expected[7], Read(client, actorId));
            }
            for (var frame = 7; frame <= 8; frame++)
            {
                remote.Add(frame, records[frame]);
                Tick(frame, frame);
                Assert.Equal(expected[frame], Read(client, actorId));
            }
            Assert.Equal(0, driver.TotalRollbackRestoreFailed);
            Assert.Equal(matchingMovement || gm ? 1 : 2, driver.TotalRollbackCount);
            Assert.False(driver.IsReplaying);

            void Tick(int confirmed, int predicted)
            {
                limit = Math.Max(limit, predicted);
                host.Tick(Delta);
                Assert.True(driver.TryGetFrames(client.Id, out var actualConfirmed, out var actualPredicted));
                Assert.Equal(confirmed, actualConfirmed.Value);
                Assert.Equal(predicted, actualPredicted.Value);
            }
        }
        finally
        {
            driver.Uninstall(host, options);
            clientWorlds.DisposeAll();
            authorityWorlds.DisposeAll();
        }
    }

    private static (uint Hash, long Mana) Read(IWorld world, int actorId)
    {
        var actors = world.Services.Resolve<MobaActorRegistry>();
        Assert.True(actors.TryGet(actorId, out var actor));
        return (new MobaAuthoritativeStateHashCalculator().Compute(world.Services.Resolve<MobaLogicWorldRunGateService>().InGame, actors),
            actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue);
    }

    internal static IWorld Create(WorldManager worlds, string id, bool prediction, IWorldInputCommandPolicy? policy = null,
        IWorldModule? module = null)
    {
        var config = BattleStartConfig.CreateDefault();
        config.WorldId = id;
        config.EnableClientPrediction = prediction;
        config.InputDelayFrames = 0;
        var player = config.Players[0];
        config.Players = [player];
        player.HeroId = player.AttributeTemplateId = 3003;
        player.BasicAttackSkillId = 30030101;
        player.SkillIds = [30030201, 30030301, 30030401, 30030501];
        player.PositionX = player.PositionZ = 100;
        player.EnableBrainOnSpawn = false;
        var builder = WorldServiceContainerFactory.CreateWithAttributes(WorldServiceProfile.All,
            [typeof(WorldServiceContainerFactory).Assembly, typeof(MobaWorldBootstrapModule).Assembly], ["AbilityKit"]);
        builder.AddModule(new ConsoleConfigModule());
        if (policy != null) builder.AddModule(new MobaGmModule(policy));
        builder.RegisterInstance(config.BuildLaunchSpec().ToWorldInitData(MobaWorldBootstrapModule.InitOpCode));
        builder.TryRegister<IFrameTime>(WorldLifetime.Singleton, _ => new FrameTime());
        var options = new WorldCreateOptions(new WorldId(id), MobaBattleWorldBlueprint.Type) { ServiceBuilder = builder };
        if (module != null) options.Modules.Add(module);
        new MobaBattleWorldBlueprint().Configure(options);
        return worlds.Create(options);
    }

    private sealed class Factory : IWorldFactory
    {
        public IWorld Create(WorldCreateOptions options) => new EntitasWorld(options);
    }

    private sealed class LocalInputs : ILocalInputSource<LocalPlayerInputEvent[]>
    {
        private readonly Queue<LocalPlayerInputEvent[]> batches = new();
        public int LocalFrame => 0;
        public void Dispose() => batches.Clear();
        public void Enqueue(LocalPlayerInputEvent input) => batches.Enqueue([input]);
        public bool TryDequeue(out LocalPlayerInputEvent[] inputs)
        {
            inputs = batches.Count > 0 ? batches.Dequeue() : [];
            return inputs.Length > 0;
        }
    }
}
