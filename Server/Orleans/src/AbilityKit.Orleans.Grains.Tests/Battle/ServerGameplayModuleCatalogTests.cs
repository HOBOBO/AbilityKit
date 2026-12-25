using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Core.Mathematics;
using AbilityKit.Ability.Host.Extensions.Moba.Runtime;
using AbilityKit.Ability.Host.Extensions.Server.BattleHost;
using AbilityKit.Ability.Host.WorldBlueprints;
using AbilityKit.Ability.World.DI;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Ability.World.Services;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Worlds.Blueprints;
using AbilityKit.Orleans.Contracts.Battle;
using AbilityKit.Demo.Shooter;
using AbilityKit.Orleans.Contracts.Shooter;
using AbilityKit.Demo.Shooter.Runtime;
using AbilityKit.Orleans.Contracts.Rooms;
using AbilityKit.Orleans.Grains.Battle;
using AbilityKit.Orleans.Grains.Battle.Gameplay;
using AbilityKit.Orleans.Grains.Gameplay;
using AbilityKit.Orleans.Grains.Gameplays.Moba.Battle;
using AbilityKit.Orleans.Grains.Gameplays.Moba.Protocol;
using AbilityKit.Orleans.Grains.Rooms;
using AbilityKit.Orleans.Grains.Gameplays.Moba.Rooms;
using AbilityKit.Orleans.Grains.Gameplays.Shooter.Battle;
using AbilityKit.Orleans.Grains.Gameplays.Shooter.Rooms;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AbilityKit.Orleans.Grains.Tests.Battle;

public sealed class ServerGameplayModuleCatalogTests
{
    [Fact]
    public void SkillRecovery_FreshGenerationBindsZeroToFullBaselineWithoutAcknowledgingMovement()
    {
        var connection = Guid.NewGuid();
        var retired = Guid.NewGuid();
        var current = Guid.NewGuid();
        var ledger = new MobaStateSyncInputTerminalLedger();
        ledger.BeginInputGeneration(1, connection, retired);
        ledger.ObserveCommitted(1, 1, 3, connection, 2, MobaFrameInputDisposition.Executed, retired);
        Assert.False(ledger.TryReadSkillRecovery(1, 1, 3, connection, out _, retired));
        ledger.BeginInputGeneration(1, connection, current);
        Assert.True(ledger.TryReadSkillRecovery(1, 1, 3, connection, out var through, current));
        Assert.False(ledger.TryRead(1, 1, 3, connection, out _, current));
        var target = new StateSyncPreparedRecipient("skill", connection, Guid.NewGuid(), current, 1,
            ReceivesSkillRecovery: true, SkillRecoveryVersion: 4);
        var actors = new List<ActorSnapshot> { new() { ActorId = 1 } };
        var projection = new StateSyncPush { WorldId = 42, Frame = 32, Actors = actors, Payload = Array.Empty<byte>() };
        var stream = new FixedBaselineSnapshotStream(30);
        Assert.True(stream.TryPrepareDelivery(projection, false, out var full, out _, out _));
        Assert.True(full.IsFullSnapshot);
        var source = new SkillSource(new MobaCommittedSkillSample("battle", 42, 32, 1, 1, 3,
            connection, current, through, MemoryPack.MemoryPackSerializer.Serialize(new MobaSkillRecoveryPayloadV4 { Version = 4 })));
        Assert.True(BattleLogicHostGrain.TryBindSkillRecovery("battle", full with { Recipient = target }, target,
            source, projection, actors, out var proof, out _));
        Assert.Equal(0L, proof.TerminalThrough);
        Assert.Equal(current, proof.InputGeneration);
        Assert.Equal(full.Revision.SnapshotId, proof.SnapshotId);
        Assert.Equal(full.Revision.StreamGeneration, proof.StreamGeneration);
        var stale = target with { InputGeneration = retired };
        Assert.False(BattleLogicHostGrain.TryBindSkillRecovery("battle", full with { Recipient = stale }, stale,
            source, projection, actors, out _, out _));
    }

    [Fact]
    public void SkillRecovery_BindsOnlySubscribedRecipientAndKeepsCompleteRosterSeparateFromDelta()
    {
        var connection = Guid.NewGuid();
        var input = Guid.NewGuid();
        var recipient = new StateSyncPreparedRecipient("skill", connection, Guid.NewGuid(), input, 1,
            ReceivesSkillRecovery: true);
        var roles = new List<ActorSnapshot> { new() { ActorId = 1 }, new() { ActorId = 2 } };
        var stream = new FixedBaselineSnapshotStream(30);
        Assert.True(stream.TryPrepareDelivery(new StateSyncPush { WorldId = 42, Frame = 11,
            Actors = roles, Payload = Array.Empty<byte>() }, false, out _, out _, out _));
        var delta = new StateSyncPush { WorldId = 42, Frame = 12, Actors = roles, Payload = Array.Empty<byte>() };
        Assert.True(stream.TryPrepareDelivery(delta, false, out var encoded, out _, out _));
        Assert.False(encoded.IsFullSnapshot);
        var prepared = encoded with { Recipient = recipient };
        var source = new SkillSource(new MobaCommittedSkillSample("battle", 42, 12, 1, 1, 3,
            connection, input, 7, MemoryPack.MemoryPackSerializer.Serialize(new MobaSkillRecoveryPayload { Version = 1 })));
        Assert.True(BattleLogicHostGrain.TryBindSkillRecovery("battle", prepared, recipient, source, delta, roles,
            out var proof, out var bytes));
        Assert.Same(roles, source.CompleteActors);
        Assert.Same(delta, source.Projection);
        Assert.Empty(delta.Actors);
        Assert.Equal(prepared.Revision.SnapshotId, proof.SnapshotId);
        Assert.Equal(7, proof.TerminalThrough);
        Assert.Equal(source.Sample.Recovery, bytes);

        Assert.False(BattleLogicHostGrain.TryBindSkillRecovery("other", prepared, recipient, source, delta, roles, out _, out _));
        Assert.False(BattleLogicHostGrain.TryBindSkillRecovery("battle", prepared with { Frame = 13 }, recipient, source,
            delta, roles, out _, out _));
        var ordinary = recipient with { ReceivesSkillRecovery = false };
        Assert.False(BattleLogicHostGrain.TryBindSkillRecovery("battle", prepared with { Recipient = ordinary }, ordinary,
            source, delta, roles, out _, out _));
        var movement = recipient with { ReceivesMovementProof = true };
        Assert.False(BattleLogicHostGrain.TryBindSkillRecovery("battle", prepared with { Recipient = movement }, movement,
            source, delta, roles, out _, out _));
        foreach (var stale in new[] { recipient with { ConnectionGeneration = Guid.NewGuid() },
            recipient with { InputGeneration = Guid.NewGuid() }, recipient with { PlayerId = 2 } })
            Assert.False(BattleLogicHostGrain.TryBindSkillRecovery("battle", prepared with { Recipient = stale }, stale,
                source, delta, roles, out _, out _));
        source.Sample = source.Sample with { Recovery = MemoryPack.MemoryPackSerializer.Serialize(new MobaSkillRecoveryPayloadV4 { Version = 4 }) };
        Assert.False(BattleLogicHostGrain.TryBindSkillRecovery("battle", prepared, recipient, source, delta, roles, out _, out _));
        var negotiated = recipient with { SkillRecoveryVersion = 4 };
        Assert.True(BattleLogicHostGrain.TryBindSkillRecovery("battle", prepared with { Recipient = negotiated }, negotiated,
            source, delta, roles, out _, out _));
        source.Sample = source.Sample with { Recovery = new byte[] { 1, 2, 3 } };
        Assert.False(BattleLogicHostGrain.TryBindSkillRecovery("battle", prepared, recipient, source, delta, roles, out _, out _));
    }

    private sealed class SkillSource(MobaCommittedSkillSample sample) : IMobaStateSyncSkillSource
    {
        public string SkillRecoveryUnavailableReason => string.Empty;
        internal MobaCommittedSkillSample Sample = sample;
        internal IReadOnlyList<ActorSnapshot>? CompleteActors;
        internal StateSyncPush? Projection;
        public bool TryCaptureCommittedSkill(FixedBaselineSnapshotRevision revision, int tick, uint playerId,
            Guid sourceConnectionGeneration, Guid inputGeneration, StateSyncPush projection,
            IReadOnlyList<ActorSnapshot> completeActors, out MobaCommittedSkillSample captured)
        {
            CompleteActors = completeActors;
            Projection = projection;
            captured = Sample;
            return true;
        }
    }

    [Fact]
    public void DefaultCatalog_WhenCreatingAdapters_RegistersRoomAndBattleModulesAsPairs()
    {
        var moduleCatalog = ServerGameplayModuleCatalog.Default;
        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance);

        var descriptors = moduleCatalog.GameplayCatalog.Descriptors.ToDictionary(d => d.RoomType);
        var roomAdapters = moduleCatalog.CreateRoomAdapters().ToDictionary(a => a.RoomType);
        var battleAdapters = moduleCatalog.CreateBattleRuntimeAdapters(worldManager).ToDictionary(a => a.RoomType);

        Assert.Contains(GameplayRoomTypes.Moba, descriptors.Keys);
        Assert.Contains(ShooterGameplay.RoomType, descriptors.Keys);
        Assert.Equal(descriptors.Keys.OrderBy(k => k), roomAdapters.Keys.OrderBy(k => k));
        Assert.Equal(descriptors.Keys.OrderBy(k => k), battleAdapters.Keys.OrderBy(k => k));
        Assert.IsType<MobaRoomGameplayAdapter>(roomAdapters[GameplayRoomTypes.Moba]);
        Assert.IsType<ShooterRoomGameplayAdapter>(roomAdapters[ShooterGameplay.RoomType]);
        Assert.IsType<MobaBattleRuntimeAdapter>(battleAdapters[GameplayRoomTypes.Moba]);
        Assert.IsType<ShooterBattleRuntimeAdapter>(battleAdapters[ShooterGameplay.RoomType]);
        Assert.Equal(GameplayRoomTypes.Moba, moduleCatalog.GameplayCatalog.DefaultDescriptor.RoomType);
    }

    [Fact]
    public void DefaultCatalog_WhenResolvingSyncProfiles_RegistersGameplaySyncModes()
    {
        var moduleCatalog = ServerGameplayModuleCatalog.Default;

        var mobaProfile = moduleCatalog.ResolveSyncProfile(GameplayRoomTypes.Moba);
        var shooterProfile = moduleCatalog.ResolveSyncProfile(ShooterGameplay.RoomType);

        Assert.Equal(ServerBattleSyncMode.FrameSync, mobaProfile.DefaultMode);
        Assert.Equal("moba-settled-frame-sync-v2", mobaProfile.DefaultTemplateId);
        Assert.True(mobaProfile.SupportsFrameSync);
        Assert.False(mobaProfile.TryResolveTemplate("frame-sync-authority", out _));
        Assert.True(mobaProfile.SupportsStateSyncPush);
        Assert.True(mobaProfile.SupportsTemplate("moba-state-sync-authority"));
        Assert.Equal(ServerBattleSyncMode.FrameSync, mobaProfile.ResolveTemplate(null).Mode);
        Assert.Equal(ServerBattleRuntimeMode.BattleWorldWithFrameSync, mobaProfile.ResolveTemplate(null).RuntimeMode);
        Assert.True(mobaProfile.ResolveTemplate(null).RequiresBattleRuntime);
        Assert.Equal(ServerBattleSyncMode.FrameSync, mobaProfile.ResolveTemplate("moba-settled-frame-sync-v2").Mode);
        Assert.Equal(ServerBattleRuntimeMode.BattleWorldWithFrameSync, mobaProfile.ResolveTemplate("moba-settled-frame-sync-v2").RuntimeMode);
        Assert.Equal(ServerBattleSyncMode.StateSync, mobaProfile.ResolveTemplate("moba-state-sync-authority").Mode);
        Assert.Equal(ServerBattleRuntimeMode.BattleWorld, mobaProfile.ResolveTemplate("moba-state-sync-authority").RuntimeMode);
        Assert.Equal("moba-settled-frame-sync-v2", moduleCatalog.GameplayCatalog.Resolve(GameplayRoomTypes.Moba).DefaultSyncTemplateId);
        Assert.Equal(ServerBattleSyncMode.StateSync, shooterProfile.DefaultMode);
        Assert.Equal(ShooterServerProtocol.StateSyncAuthorityTemplate, shooterProfile.DefaultTemplateId);
        Assert.Equal(ShooterServerProtocol.StateSyncAuthorityTemplate, moduleCatalog.GameplayCatalog.Resolve(ShooterGameplay.RoomType).DefaultSyncTemplateId);
        Assert.True(shooterProfile.SupportsStateSyncPush);
        Assert.False(shooterProfile.SupportsFrameSync);
        Assert.True(shooterProfile.SupportsTemplate(ShooterServerProtocol.AuthoritativeInterpolationPresentationTemplate));
        Assert.True(shooterProfile.SupportsTemplate(ShooterServerProtocol.BatchStateLowFrequencyTemplate));
        Assert.True(shooterProfile.SupportsTemplate(ShooterServerProtocol.MassBattleLodAoiTemplate));
        Assert.True(shooterProfile.SupportsTemplate(ShooterServerProtocol.HybridHeroPredictionTemplate));
        Assert.True(shooterProfile.SupportsTemplate(ShooterServerProtocol.RuntimeSnapshotInterpolationTemplate));
        Assert.Equal(ServerBattleSyncMode.StateSync, shooterProfile.ResolveTemplate(ShooterServerProtocol.RuntimeSnapshotInterpolationTemplate).Mode);
        Assert.Equal(ServerBattleSyncMode.StateSync, shooterProfile.ResolveTemplate(ShooterServerProtocol.HybridHeroPredictionTemplate).Mode);
    }

    [Fact]
    public void DefaultCatalog_WhenCreatingWorldBlueprints_RegistersGameplayWorldTypes()
    {
        var moduleCatalog = ServerGameplayModuleCatalog.Default;

        var blueprints = moduleCatalog.CreateWorldBlueprints().ToDictionary(b => b.WorldType);
        var worldTypes = moduleCatalog.GetWorldTypes();

        Assert.Contains(MobaBattleWorldBlueprint.Type, blueprints.Keys);
        Assert.Contains(MobaLobbyWorldBlueprint.Type, blueprints.Keys);
        Assert.Contains(ShooterGameplay.WorldType, blueprints.Keys);
        Assert.Contains(MobaBattleWorldBlueprint.Type, worldTypes);
        Assert.Contains(MobaLobbyWorldBlueprint.Type, worldTypes);
        Assert.Contains(ShooterGameplay.WorldType, worldTypes);
        Assert.IsType<MobaBattleWorldBlueprint>(blueprints[MobaBattleWorldBlueprint.Type]);
        Assert.IsType<MobaLobbyWorldBlueprint>(blueprints[MobaLobbyWorldBlueprint.Type]);
        Assert.IsType<ShooterBattleWorldBlueprint>(blueprints[ShooterGameplay.WorldType]);
    }

    [Fact]
    public void RoomFrameSyncRoute_WhenUsingTemplateModes_OnlyStartsFrameSyncTemplates()
    {
        var mobaSummary = CreateSummary(GameplayRoomTypes.Moba);
        var shooterSummary = CreateSummary(ShooterGameplay.RoomType);

        var mobaFrameRoute = RoomFrameSyncRoute.Resolve(mobaSummary, "battle-1", CreateInitParams(syncTemplateId: null));
        var mobaStateRoute = RoomFrameSyncRoute.Resolve(mobaSummary, "battle-1", CreateInitParams("moba-state-sync-authority"));
        var shooterRoute = RoomFrameSyncRoute.Resolve(shooterSummary, "battle-2", CreateInitParams(syncTemplateId: null));
        var mobaFrameStartRoute = RoomFrameSyncRoute.ResolveStartRoute(mobaSummary, "battle-1", CreateInitParams(syncTemplateId: null));
        var mobaStateStartRoute = RoomFrameSyncRoute.ResolveStartRoute(mobaSummary, "battle-1", CreateInitParams("moba-state-sync-authority"));
        var shooterStartRoute = RoomFrameSyncRoute.ResolveStartRoute(shooterSummary, "battle-2", CreateInitParams(syncTemplateId: null));

        Assert.NotNull(mobaFrameRoute);
        Assert.True(mobaFrameStartRoute.RequiresBattleRuntime);
        Assert.False(mobaFrameStartRoute.IsUnsupportedTemplate);
        Assert.True(mobaFrameStartRoute.FrameSyncOptions!.UseSettledFrames);
        Assert.Equal("moba-settled-frame-sync-v2", mobaFrameStartRoute.SyncTemplateId);
        Assert.Equal(123UL, mobaFrameRoute!.RoomId);
        Assert.Equal(123UL, mobaFrameRoute.WorldId);
        Assert.Equal(30, mobaFrameRoute.TickRate);
        Assert.Equal("battle-1", mobaFrameRoute.BattleId);
        Assert.Equal("moba-settled-frame-sync-v2", mobaFrameRoute.SyncTemplateId);
        Assert.True(mobaFrameRoute.EnableRecording);
        Assert.Null(mobaStateRoute);
        Assert.True(mobaStateStartRoute.RequiresBattleRuntime);
        Assert.False(mobaStateStartRoute.IsUnsupportedTemplate);
        Assert.Equal("moba-state-sync-authority", mobaStateStartRoute.SyncTemplateId);
        Assert.Null(shooterRoute);
        Assert.True(shooterStartRoute.RequiresBattleRuntime);
        Assert.False(shooterStartRoute.IsUnsupportedTemplate);
    }

    [Fact]
    public void ServerGameplayManifest_WhenBuiltFromDefaultCatalog_ExposesPlayableCapabilities()
    {
        var manifest = ServerGameplayManifest.FromCatalog(ServerGameplayModuleCatalog.Default);

        var moba = manifest.Resolve(GameplayRoomTypes.Moba);
        var shooter = manifest.Resolve(ShooterGameplay.RoomType);

        Assert.Equal(GameplayRoomTypes.Moba, moba.RoomType);
        Assert.True(moba.RequiresPlayerLoadout);
        Assert.True(moba.SupportsFrameSync);
        Assert.True(moba.SupportsStateSyncPush);
        Assert.Contains("moba-settled-frame-sync-v2", moba.SupportedSyncTemplateIds);
        Assert.Contains("moba-state-sync-authority", moba.SupportedSyncTemplateIds);
        Assert.Equal(ShooterGameplay.RoomType, shooter.RoomType);
        Assert.False(shooter.RequiresPlayerLoadout);
        Assert.True(shooter.SupportsStateSyncPush);
        Assert.Contains(ShooterServerProtocol.PredictRollbackAuthorityTemplate, shooter.SupportedSyncTemplateIds);
        Assert.Contains(ShooterServerProtocol.AuthoritativeInterpolationPresentationTemplate, shooter.SupportedSyncTemplateIds);
        Assert.Contains(ShooterServerProtocol.BatchStateLowFrequencyTemplate, shooter.SupportedSyncTemplateIds);
        Assert.Contains(ShooterServerProtocol.MassBattleLodAoiTemplate, shooter.SupportedSyncTemplateIds);
        Assert.Contains(ShooterServerProtocol.HybridHeroPredictionTemplate, shooter.SupportedSyncTemplateIds);
    }

    [Fact]
    public void ServerBattleWorldManager_WhenCreatingWorlds_UsesGameplayModuleWorldBlueprints()
    {
        const string mobaRoomId = "moba-room";
        const int tickRate = 30;
        var initParams = CreateMobaWorldInitParams();
        var launchSpec = DefaultOrleansBattleProtocolMapper.Instance.CreateLaunchSpec(
            mobaRoomId,
            tickRate,
            initParams);
        var initData = launchSpec.ToWorldInitData(MobaWorldBootstrapModule.InitOpCode);

        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance);
        var mobaWorld = worldManager.CreateBattleWorld(
            mobaRoomId,
            tickRate,
            options =>
            {
                options.ServiceBuilder ??= WorldServiceContainerFactory.CreateDefaultOnly();
                options.ServiceBuilder.RegisterInstance(initData);
            });
        var shooterWorld = worldManager.CreateBattleWorld("shooter-room", ShooterGameplay.WorldType, tickRate);

        Assert.Equal(MobaBattleWorldBlueprint.Type, mobaWorld.WorldType);
        Assert.True(mobaWorld.Services.TryResolve<IMobaBattleRuntimePort>(out var mobaRuntimePort));
        Assert.NotNull(mobaRuntimePort);
        Assert.Equal(ShooterGameplay.WorldType, shooterWorld.WorldType);
    }

    [Fact]
    public void MobaBattleRuntimeSession_WhenBootstrapStartsGameplay_StartsSuccessfullyOnce()
    {
        const string battleId = "moba-runtime-start";
        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance);
        var adapter = new MobaBattleRuntimeAdapter(
            worldManager,
            DefaultOrleansBattleProtocolMapper.Instance);
        using var session = adapter.CreateSession(battleId);

        var result = session.Start(CreateMobaWorldInitParams());

        Assert.True(result.Succeeded, result.Error);
        Assert.Null(result.Error);
        var initialState = session.CreateStateSyncPush(1UL, frame: 0, isFullSnapshot: true);
        var actor = Assert.Single(initialState.Actors);
        Assert.Equal(-12f, actor.X, 3);
        Assert.Equal(0f, actor.Z, 3);
        Assert.True(session.Tick(1, 30, 1f / 30f));
    }

    [Fact]
    public void MobaBattleRuntimeSession_RequiresFreshGuardCompletionAndTheMatchingWorldFrame()
    {
        const string battleId = "moba-runtime-settlement-guard";
        const float fixedDelta = 1f / 30f;
        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance);
        var adapter = new MobaBattleRuntimeAdapter(worldManager, DefaultOrleansBattleProtocolMapper.Instance);
        using var session = adapter.CreateSession(battleId);
        var result = session.Start(CreateMobaWorldInitParams());
        Assert.True(result.Succeeded, result.Error);
        var completion = Assert.IsAssignableFrom<IBattleRuntimeFrameCompletion>(session);
        var world = worldManager.CreateBattleWorld(battleId, 30);
        Assert.True(world.Services.TryResolve<IFrameTime>(out var worldTime));
        var time = Assert.IsType<FrameTime>(worldTime);
        Assert.True(world.Services.TryResolve<MobaCombatFrameGuard>(out var guard));

        var ticks = guard!.CompletedTickCount;
        Assert.False(completion.CanFinalizeFrame(0));
        Assert.True(session.Tick(0, 30, fixedDelta));
        Assert.Equal(ticks + 1, guard.CompletedTickCount);
        Assert.Equal(0, time.Frame.Value);
        Assert.Equal(0f, time.DeltaTime);
        Assert.False(completion.CanFinalizeFrame(0));

        time.StepTo(new FrameIndex(1), fixedDelta);
        Assert.True(session.Tick(1, 30, fixedDelta));
        Assert.True(completion.CanFinalizeFrame(1));
        time.StepTo(new FrameIndex(2), fixedDelta);
        Assert.True(session.Tick(2, 30, fixedDelta));
        Assert.False(completion.CanFinalizeFrame(1));
        Assert.True(completion.CanFinalizeFrame(2));

        Assert.True(session.Tick(3, 30, fixedDelta));
        Assert.False(completion.CanFinalizeFrame(2));
        Assert.False(completion.CanFinalizeFrame(3));

        time.StepTo(new FrameIndex(4), fixedDelta);
        guard.FailFrame(new InvalidOperationException("Test guard fault."));
        Assert.Throws<InvalidOperationException>(() => session.Tick(4, 30, fixedDelta));
        Assert.False(completion.CanFinalizeFrame(4));
    }

    [Fact]
    public void MobaStateSyncClock_PublishesOnlyTheCompletedAuthorityTick()
    {
        const string battleId = "moba-statesync-committed-tick";
        const int tickRate = 30;
        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance);
        var adapter = new MobaBattleRuntimeAdapter(worldManager, DefaultOrleansBattleProtocolMapper.Instance);
        using var session = adapter.CreateSession(battleId);
        var init = CreateMobaWorldInitParams();
        init.SyncOptions = new BattleSyncStartOptions(ServerGameplayDescriptors.MobaStateSyncTemplate,
            0, null, null, true, true, 0);
        var result = session.Start(init);
        Assert.True(result.Succeeded, result.Error);
        var clock = Assert.IsAssignableFrom<IBattleRuntimeStateSyncClock>(session);
        var movement = Assert.IsAssignableFrom<IMobaStateSyncMovementSource>(session);
        var frames = Assert.IsAssignableFrom<IBattleRuntimeFrameCompletion>(session);

        var connection = Guid.NewGuid();
        Assert.False(movement.TryCaptureCommittedMovement(0, 1, connection, out _));
        Assert.False(clock.TryBeginStateSyncTick(1, tickRate));
        Assert.True(clock.TryBeginStateSyncTick(0, tickRate));
        Assert.False(movement.TryCaptureCommittedMovement(0, 1, connection, out _));
        Assert.True(session.Tick(0, tickRate, 1f / tickRate));
        Assert.True(movement.TryCaptureCommittedMovement(0, 1, connection, out var committed));
        Assert.Equal(0, committed.Tick);
        Assert.True(committed.Anchor.EntityVersion > 0);
        Assert.Null(committed.TerminalThrough);
        Assert.Equal(Guid.Empty, committed.SourceConnectionGeneration);
        Assert.False(frames.CanFinalizeFrame(0));

        Assert.True(clock.TryBeginStateSyncTick(1, tickRate));
        Assert.False(movement.TryCaptureCommittedMovement(0, 1, connection, out _));
        Assert.True(session.Tick(1, tickRate, 1f / tickRate));
        Assert.True(movement.TryCaptureCommittedMovement(1, 1, connection, out var next));
        Assert.Equal(committed.Anchor.EntityVersion, next.Anchor.EntityVersion);
    }

    [Fact]
    public void MobaStateSyncClock_OnlyMatchingConnectionReadsCommittedTerminalPrefix()
    {
        const int tickRate = 30;
        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance);
        var adapter = new MobaBattleRuntimeAdapter(worldManager, DefaultOrleansBattleProtocolMapper.Instance);
        using var session = adapter.CreateSession("moba-statesync-input-connection");
        var init = CreateMobaWorldInitParams();
        init.SyncOptions = new BattleSyncStartOptions(ServerGameplayDescriptors.MobaStateSyncTemplate,
            0, null, null, true, true, 0);
        var start = session.Start(init);
        Assert.True(start.Succeeded, start.Error);
        var clock = Assert.IsAssignableFrom<IBattleRuntimeStateSyncClock>(session);
        var movement = Assert.IsAssignableFrom<IMobaStateSyncMovementSource>(session);
        var original = Guid.NewGuid();
        var reconnect = Guid.NewGuid();
        var inputGeneration = Guid.NewGuid();

        CommitMissingIntent(0, original, 1);
        Assert.True(movement.TryCaptureCommittedMovement(0, 1, original, out var committed, inputGeneration));
        Assert.Equal(1L, committed.TerminalThrough);
        Assert.Equal(original, committed.SourceConnectionGeneration);
        Assert.Equal(inputGeneration, committed.InputGeneration);
        var recipient = new StateSyncPreparedRecipient("binding", original, Guid.NewGuid(), inputGeneration, 1,
            ReceivesMovementProof: true);
        var prepared = new PreparedFixedBaselineSnapshot(0, true, "local", default)
        {
            Recipient = recipient,
            Revision = new FixedBaselineSnapshotRevision(committed.WorldId, Guid.NewGuid(), 3, 0)
        };
        Assert.True(BattleLogicHostGrain.TryBindMovementProof(committed.BattleId, prepared, recipient, movement, out var proof));
        Assert.Equal(3L, proof.SnapshotId);
        Assert.Equal(prepared.Revision.StreamGeneration, proof.StreamGeneration);
        Assert.Equal(1L, proof.TerminalThrough);
        Assert.True(BattleLogicHostGrain.TryBindMovementProof(committed.BattleId, prepared, recipient, movement,
            out var collisionProof, out var collisionBytes));
        Assert.True(collisionProof.HasIsolatedLocomotion);
        Assert.True(collisionProof.MoveSpeed > 0);
        var collision = AbilityKit.Demo.Moba.Services.Motion.MobaMovementCollisionBaseline.Decode(collisionBytes!);
        Assert.NotEmpty(collision.Shapes);
        Assert.True(collision.StableSinceTick <= prepared.Frame);
        Assert.Equal(committed.Anchor.EntityVersion, proof.EntityVersion);
        Assert.Equal(committed.Anchor.Pose.Position.X, proof.X);
        Assert.Equal(committed.Anchor.MoveX, proof.MoveX);
        Assert.False(BattleLogicHostGrain.TryBindMovementProof("other-battle", prepared, recipient, movement, out _));
        Assert.False(BattleLogicHostGrain.TryBindMovementProof(committed.BattleId, prepared with { Frame = 1 },
            recipient, movement, out _));
        var stale = recipient with { ConnectionGeneration = reconnect };
        Assert.False(BattleLogicHostGrain.TryBindMovementProof(committed.BattleId, prepared with { Recipient = stale },
            stale, movement, out _));
        var legacy = recipient with { ReceivesMovementProof = false };
        Assert.False(BattleLogicHostGrain.TryBindMovementProof(committed.BattleId, prepared with { Recipient = legacy },
            legacy, movement, out _));
        Assert.True(movement.TryCaptureCommittedMovement(0, 1, original, out var oldProtocol));
        Assert.Null(oldProtocol.TerminalThrough);
        Assert.True(movement.TryCaptureCommittedMovement(0, 1, reconnect, out var notOwned, inputGeneration));
        Assert.Null(notOwned.TerminalThrough);
        Assert.Equal(Guid.Empty, notOwned.SourceConnectionGeneration);

        CommitMissingIntent(1, reconnect, 2);
        Assert.True(movement.TryCaptureCommittedMovement(1, 1, reconnect, out var newScope, inputGeneration));
        Assert.Null(newScope.TerminalThrough);
        Assert.True(movement.TryCaptureCommittedMovement(1, 1, original, out var oldScope, inputGeneration));
        Assert.Null(oldScope.TerminalThrough);
        Assert.False(BattleLogicHostGrain.TryBindMovementProof(committed.BattleId, prepared with { Frame = 1 },
            recipient, movement, out _));

        void CommitMissingIntent(int tick, Guid connection, ulong sequence)
        {
            Assert.True(clock.TryBeginStateSyncTick(tick, tickRate));
            session.SubmitInputs(tick,
            [
                new BattleInputItem
                {
                    PlayerId = 1,
                    OpCode = MobaOpCodes.Input.SkillInput,
                    CommandSequence = sequence,
                    SourceConnectionGeneration = connection,
                    InputGeneration = inputGeneration
                }
            ]);
            Assert.False(movement.TryCaptureCommittedMovement(tick, 1, connection, out _));
            Assert.True(session.Tick(tick, tickRate, 1f / tickRate));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MobaStateSyncClock_GapWithholdsMovementProofUntilMissingBatchCommits(bool withinWindow)
    {
        const int tickRate = 30;
        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance);
        var adapter = new MobaBattleRuntimeAdapter(worldManager, DefaultOrleansBattleProtocolMapper.Instance);
        using var session = adapter.CreateSession("moba-statesync-input-gap");
        var init = CreateMobaWorldInitParams();
        init.SyncOptions = new BattleSyncStartOptions(ServerGameplayDescriptors.MobaStateSyncTemplate,
            0, null, null, true, true, 0);
        var start = session.Start(init);
        Assert.True(start.Succeeded, start.Error);
        var clock = Assert.IsAssignableFrom<IBattleRuntimeStateSyncClock>(session);
        var movement = Assert.IsAssignableFrom<IMobaStateSyncMovementSource>(session);
        var validation = Assert.IsAssignableFrom<IBattleRuntimeStateSyncBatchValidation>(session);
        var options = new BattleInputSecurityOptions { ReplayWindowSize = 2 };
        var admission = new BattleInputBatchAdmission(new(options), options);
        var buffer = new BattleInputBuffer<BattleInputItem>();
        var recipient = new StateSyncPreparedRecipient("binding", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1,
            ReceivesMovementProof: true);
        var stream = Guid.NewGuid();
        var generations = Assert.IsAssignableFrom<IStateSyncInputGenerationRuntime>(session);
        Assert.True(admission.Bind(recipient, generations));
        var initial = Commit(0, null);
        Assert.True(Submit(1, 1, 1f).Accepted);
        Assert.True(Commit(1, 1).Anchor.MoveX > 0);
        Commit(2, 1);
        Assert.True(Submit(3, 3, 0f).Accepted);
        Assert.Equal(0f, Commit(3, null).Anchor.MoveX);
        if (!withinWindow) Assert.True(Submit(4, 4, 0f).Accepted);
        for (var tick = 4; tick < 30; tick++) Commit(tick, null);
        stream = Guid.NewGuid();
        var beforeLate = Commit(30, null);
        Assert.Equal(0f, beforeLate.Anchor.MoveX);

        var late = Submit(2, 31, -1f);
        Assert.Equal(withinWindow, late.Accepted);
        if (withinWindow)
        {
            Assert.Equal(31, late.AcceptedFrame);
            var resumed = Commit(31, 3, rejected: true);
            Assert.Equal(0f, resumed.Anchor.MoveX);
            Assert.Equal(beforeLate.Anchor.Pose.Position.X, resumed.Anchor.Pose.Position.X);
            Assert.Equal(recipient.InputGeneration, resumed.InputGeneration);
            Assert.Equal(0f, Commit(32, 3).Anchor.MoveX);
            Assert.True(Submit(33, 33, -1f, sequence: 4).Accepted);
            Assert.True(Commit(33, 4).Anchor.MoveX < 0);
        }
        else
        {
            Assert.Equal(BattleResultStatusCodes.RejectedSequenceTooOld, late.Status);
            Assert.Equal(0, buffer.PendingFrameCount);
            Assert.Equal(0f, Commit(31, null).Anchor.MoveX);

            var previous = recipient;
            Assert.True(Submit(32, 31, -1f, sequence: 5).Accepted);
            recipient = recipient with { InputGeneration = Guid.NewGuid(), SubscriptionGeneration = Guid.NewGuid() };
            Assert.Equal("RejectedBatchSource", Submit(32, 31, 1f, sequence: 1).Status);
            Assert.True(admission.Bind(recipient, generations));
            admission.Unbind(previous);
            Assert.Throws<InvalidOperationException>(() => admission.Bind(previous, generations));
            Assert.True(movement.TryCaptureCommittedMovement(31, 1, recipient.ConnectionGeneration,
                out var beforeFirst, recipient.InputGeneration));
            Assert.Null(beforeFirst.TerminalThrough);
            Assert.True(Submit(32, 32, 1f, sequence: 1).Accepted);
            Assert.True(Commit(32, 1, retiredCount: 1).Anchor.MoveX > 0);
            recipient = recipient with { SubscriptionGeneration = Guid.NewGuid() };
            Assert.False(admission.Bind(recipient, generations));
            Assert.True(Submit(33, 33, 0f, sequence: 2).Accepted);
            Assert.Equal(0f, Commit(33, 2).Anchor.MoveX);
            Assert.True(movement.TryCaptureCommittedMovement(33, 1, previous.ConnectionGeneration,
                out var retired, previous.InputGeneration));
            Assert.Null(retired.TerminalThrough);
        }

        BattleInputSubmitResult Submit(int requested, int current, float direction, ulong? sequence = null)
        {
            BattleInputItem[] inputs = [new BattleInputItem
            {
                PlayerId = 1, OpCode = MobaOpCodes.Input.Move, Payload = MobaMoveCodec.Serialize(direction, 0f),
                CommandSequence = sequence ?? (ulong)requested, SourceConnectionGeneration = recipient.ConnectionGeneration,
                InputGeneration = recipient.InputGeneration
            }];
            var anchor = initial.Anchor;
            var result = validation.ValidateStateSyncBatch(requested, anchor.ActorId, anchor.EntityVersion, inputs);
            Assert.True(result.Accepted, result.Status);
            return admission.Submit(requested, current, anchor.ActorId, anchor.EntityVersion, inputs, 0,
                () => BattleInputFrameScheduler.Schedule(requested, current, 0, BattleInputFrameSchedulerOptions.Default),
                buffer.EnqueueBatch);
        }

        MobaCommittedMovementSample Commit(int tick, long? through, bool rejected = false, int retiredCount = 0)
        {
            Assert.True(clock.TryBeginStateSyncTick(tick, tickRate));
            var batch = buffer.Drain(tick);
            var current = admission.FilterScheduled(batch.Inputs);
            Assert.Equal(retiredCount, batch.Count - current.Count);
            if (rejected) Assert.Single(current);
            if (current.Count > 0) Assert.Equal(rejected ? 0 : current.Count, session.SubmitInputs(tick, current));
            Assert.False(movement.TryCaptureCommittedMovement(tick, 1, recipient.ConnectionGeneration,
                out _, recipient.InputGeneration));
            Assert.True(session.Tick(tick, tickRate, 1f / tickRate));
            Assert.True(movement.TryCaptureCommittedMovement(tick, 1, recipient.ConnectionGeneration,
                out var sample, recipient.InputGeneration));
            Assert.Equal(through, sample.TerminalThrough);
            var prepared = new PreparedFixedBaselineSnapshot(tick, true, "local", default)
            {
                Recipient = recipient,
                Revision = new FixedBaselineSnapshotRevision(sample.WorldId, stream, tick + 1, 0)
            };
            var bound = BattleLogicHostGrain.TryBindMovementProof(sample.BattleId, prepared, recipient, movement, out var proof);
            Assert.Equal(through.HasValue, bound);
            if (bound)
            {
                Assert.Equal(through, proof.TerminalThrough);
                Assert.Equal(stream, proof.StreamGeneration);
                Assert.Equal(recipient.InputGeneration, proof.InputGeneration);
            }
            return sample;
        }
    }

    [Theory]
    [InlineData(1, 6, 5)]
    [InlineData(4, 6, 2)]
    [InlineData(7, 7, 0)]
    [InlineData(7, 8, 1)]
    public void MobaStateSyncClock_MovementPulseUsesScheduledTicksNotRequestedDuration(
        int moveArrival, int stopArrival, int expectedMovingTicks)
    {
        const int tickRate = 30;
        var evidence = new TickEvidenceSink();
        var originalCatalog = ServerGameplayModuleCatalog.Default;
        var moba = originalCatalog.ResolveModule(GameplayRoomTypes.Moba);
        var observed = new ServerGameplayModule(moba.Descriptor, moba.SyncDeclaration, moba.CreateRoomAdapter,
            moba.CreateBattleRuntimeAdapter, moba.CreateWorldBlueprints().Select(blueprint =>
                (Func<IWorldBlueprint>)(() => new DelegateWorldBlueprint(blueprint.WorldType, options =>
                {
                    blueprint.Configure(options);
                    options.Modules.Add(new TickEvidenceModule(evidence));
                }))).ToArray());
        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance,
            new ServerGameplayModuleCatalog(originalCatalog.Modules.Select(module => ReferenceEquals(module, moba) ? observed : module).ToArray()));
        var adapter = new MobaBattleRuntimeAdapter(worldManager, DefaultOrleansBattleProtocolMapper.Instance);
        using var session = adapter.CreateSession("moba-statesync-pulse");
        var init = CreateMobaWorldInitParams();
        init.SyncOptions = new BattleSyncStartOptions(ServerGameplayDescriptors.MobaStateSyncTemplate,
            0, null, null, true, true, 0);
        var start = session.Start(init);
        Assert.True(start.Succeeded, start.Error);
        var clock = Assert.IsAssignableFrom<IBattleRuntimeStateSyncClock>(session);
        var movement = Assert.IsAssignableFrom<IMobaStateSyncMovementSource>(session);
        var validation = Assert.IsAssignableFrom<IBattleRuntimeStateSyncBatchValidation>(session);
        var options = new BattleInputSecurityOptions();
        var admission = new BattleInputBatchAdmission(new(options), options);
        var buffer = new BattleInputBuffer<BattleInputItem>();
        var recipient = new StateSyncPreparedRecipient("binding", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1,
            ReceivesMovementProof: true);
        Assert.True(admission.Bind(recipient, Assert.IsAssignableFrom<IStateSyncInputGenerationRuntime>(session)));
        Assert.True(clock.TryBeginStateSyncTick(0, tickRate));
        Assert.Empty(evidence.Rows);
        Assert.True(session.Tick(0, tickRate, 1f / tickRate));
        Assert.Empty(Assert.Single(evidence.Rows).Inputs);
        Assert.True(movement.TryCaptureCommittedMovement(0, 1, recipient.ConnectionGeneration, out var initial, recipient.InputGeneration));
        var previousX = initial.Anchor.Pose.Position.X;
        var movingTicks = 0;
        for (var tick = 1; tick <= stopArrival + 1; tick++)
        {
            if (tick == moveArrival) Submit(1, tick, 1, 1f);
            if (tick == stopArrival) Submit(6, tick, 2, 0f);
            Assert.True(clock.TryBeginStateSyncTick(tick, tickRate));
            var scheduled = admission.FilterScheduled(buffer.Drain(tick).Inputs);
            if (tick == moveArrival && tick == stopArrival)
                Assert.Equal(new ulong[] { 1, 2 }, scheduled.Select(input => input.CommandSequence));
            if (scheduled.Count > 0) Assert.Equal(scheduled.Count, session.SubmitInputs(tick, scheduled));
            Assert.Equal(tick, evidence.Rows.Count);
            Assert.False(movement.TryCaptureCommittedMovement(tick, 1, recipient.ConnectionGeneration, out _, recipient.InputGeneration));
            Assert.True(session.Tick(tick, tickRate, 1f / tickRate));
            Assert.True(movement.TryCaptureCommittedMovement(tick, 1, recipient.ConnectionGeneration, out var sample, recipient.InputGeneration));
            Assert.Equal(tick >= stopArrival ? 2L : tick >= moveArrival ? 1L : (long?)null, sample.TerminalThrough);
            var row = evidence.Rows[tick];
            Assert.True(row.Complete);
            Assert.Equal(tick, row.Tick);
            Assert.Equal("1", row.WorldId);
            Assert.Equal(scheduled.Select(input => input.CommandSequence), row.Inputs.Select(input => input.Sequence));
            Assert.All(row.Inputs, input =>
            {
                Assert.Equal("Executed", input.Disposition);
                Assert.True(input.IsMove);
                Assert.Equal(recipient.InputGeneration, input.InputGeneration);
            });
            if (sample.TerminalThrough.HasValue)
            {
                var player = Assert.Single(row.Players);
                Assert.Equal(sample.Anchor.ActorId, player.ActorId);
                Assert.Equal(sample.Anchor.EntityVersion, player.EntityVersion);
                Assert.Equal(sample.TerminalThrough.Value, player.TerminalThrough);
                Assert.Equal(sample.Anchor.Pose.Position.X, player.X);
                Assert.Equal(sample.Anchor.Pose.Position.Z, player.Z);
            }
            else Assert.Empty(row.Players);
            var currentX = sample.Anchor.Pose.Position.X;
            if (tick >= moveArrival && tick < stopArrival)
            {
                Assert.True(sample.Anchor.MoveX > 0 && currentX > previousX);
                movingTicks++;
            }
            else
            {
                Assert.Equal(0f, sample.Anchor.MoveX);
                Assert.Equal(previousX, currentX);
            }
            previousX = currentX;
        }
        Assert.Equal(expectedMovingTicks, movingTicks);

        void Submit(int requested, int current, ulong sequence, float direction)
        {
            BattleInputItem[] batch = [new BattleInputItem
            {
                PlayerId = 1, CommandSequence = sequence, SourceConnectionGeneration = recipient.ConnectionGeneration,
                InputGeneration = recipient.InputGeneration, OpCode = MobaOpCodes.Input.Move, Payload = MobaMoveCodec.Serialize(direction, 0f)
            }];
            var anchor = initial.Anchor;
            Assert.True(validation.ValidateStateSyncBatch(requested, anchor.ActorId, anchor.EntityVersion, batch).Accepted);
            var receipt = admission.Submit(requested, current, anchor.ActorId, anchor.EntityVersion, batch, 0,
                () => BattleInputFrameScheduler.Schedule(requested, current, 0, BattleInputFrameSchedulerOptions.Default), buffer.EnqueueBatch);
            Assert.True(receipt.Accepted, receipt.Status);
            Assert.Equal(current, receipt.AcceptedFrame);
            Assert.Equal(requested < current ? "RemappedLate" : "Accepted", receipt.Status);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MobaStateSyncClock_RejectsLateStopWithoutDroppingNewerMovementInSameTick(bool sameBatch)
    {
        const int tickRate = 30;
        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance);
        var adapter = new MobaBattleRuntimeAdapter(worldManager, DefaultOrleansBattleProtocolMapper.Instance);
        using var session = adapter.CreateSession("moba-statesync-late-stop");
        var init = CreateMobaWorldInitParams();
        init.SyncOptions = new BattleSyncStartOptions(ServerGameplayDescriptors.MobaStateSyncTemplate,
            0, null, null, true, true, 0);
        var start = session.Start(init);
        Assert.True(start.Succeeded, start.Error);
        var clock = Assert.IsAssignableFrom<IBattleRuntimeStateSyncClock>(session);
        var movement = Assert.IsAssignableFrom<IMobaStateSyncMovementSource>(session);
        var connection = Guid.NewGuid();
        var generation = Guid.NewGuid();
        Assert.True(clock.TryBeginStateSyncTick(0, tickRate));
        Assert.True(session.Tick(0, tickRate, 1f / tickRate));
        Assert.True(clock.TryBeginStateSyncTick(1, tickRate));
        if (sameBatch)
            Assert.Equal(0, session.SubmitInputs(1, [Move(2, 1f), Move(1, 0f)]));
        else
        {
            Assert.Equal(1, session.SubmitInputs(1, [Move(2, 1f)]));
            Assert.Equal(0, session.SubmitInputs(1, [Move(1, 0f)]));
        }
        Assert.False(movement.TryCaptureCommittedMovement(1, 1, connection, out _, generation));
        Assert.True(session.Tick(1, tickRate, 1f / tickRate));
        Assert.True(movement.TryCaptureCommittedMovement(1, 1, connection, out var committed, generation));
        Assert.True(committed.Anchor.MoveX > 0);
        Assert.Equal(2L, committed.TerminalThrough);

        BattleInputItem Move(ulong sequence, float direction) => new()
        {
            PlayerId = 1, CommandSequence = sequence, SourceConnectionGeneration = connection, InputGeneration = generation,
            OpCode = MobaOpCodes.Input.Move, Payload = MobaMoveCodec.Serialize(direction, 0f)
        };
    }

    [Theory]
    [InlineData(SkillInputPhase.Hold)]
    [InlineData(SkillInputPhase.Cancel)]
    public void MobaStateSyncClock_RejectsInputWithoutActiveCastAndClosesPrefixOnlyAfterTick(SkillInputPhase phase)
    {
        const int tickRate = 30;
        const int tick = 1;
        var connection = Guid.NewGuid();
        var inputGeneration = Guid.NewGuid();
        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance);
        var adapter = new MobaBattleRuntimeAdapter(worldManager, DefaultOrleansBattleProtocolMapper.Instance);
        using var session = adapter.CreateSession("moba-statesync-skill-rejection");
        var init = CreateMobaWorldInitParams();
        init.SyncOptions = new BattleSyncStartOptions(ServerGameplayDescriptors.MobaStateSyncTemplate,
            0, null, null, true, true, 0);
        var start = session.Start(init);
        Assert.True(start.Succeeded, start.Error);
        var clock = Assert.IsAssignableFrom<IBattleRuntimeStateSyncClock>(session);
        var movement = Assert.IsAssignableFrom<IMobaStateSyncMovementSource>(session);
        Assert.True(clock.TryBeginStateSyncTick(0, tickRate));
        Assert.True(session.Tick(0, tickRate, 1f / tickRate));

        var input = new SkillInputEvent(1, phase, targetFrame: tick);
        Assert.True(clock.TryBeginStateSyncTick(tick, tickRate));
        var handled = session.SubmitInputs(tick, new[]
        {
            new BattleInputItem
            {
                PlayerId = 1,
                OpCode = MobaOpCodes.Input.SkillInput,
                CommandSequence = 1,
                SourceConnectionGeneration = connection,
                InputGeneration = inputGeneration,
                Payload = SkillInputCodec.Serialize(in input),
            },
        });
        Assert.Equal(0, handled);
        Assert.False(movement.TryCaptureCommittedMovement(tick, 1, connection, out _, inputGeneration));
        Assert.True(session.Tick(tick, tickRate, 1f / tickRate));
        Assert.True(movement.TryCaptureCommittedMovement(tick, 1, connection, out var committed, inputGeneration));
        Assert.Equal(1L, committed.TerminalThrough);
    }

    [Fact]
    public void MobaExternalFrameClock_DrivesPublishedSummonExpiryAtTheExpectedFrame()
    {
        const string battleId = "moba-runtime-external-frame-clock";
        const float fixedDelta = 1f / 30f;
        const int pressFrame = 3;
        const int summonConfig = 30030502;
        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance);
        var adapter = new MobaBattleRuntimeAdapter(worldManager, DefaultOrleansBattleProtocolMapper.Instance);
        using var session = adapter.CreateSession(battleId);
        var init = CreateMobaWorldInitParams();
        var player = Assert.Single(init.Players!);
        player.HeroId = 3003;
        player.AttributeTemplateId = 3003;
        player.BasicAttackSkillId = 30030101;
        player.SkillIds = new List<int> { 30030201, 30030301, 30030401, 30030501 };
        var start = session.Start(init);
        Assert.True(start.Succeeded, start.Error);

        var externalClock = Assert.IsAssignableFrom<IBattleRuntimeExternalFrameClock>(session);
        var completion = Assert.IsAssignableFrom<IBattleRuntimeFrameCompletion>(session);
        var world = worldManager.CreateBattleWorld(battleId, 30);
        Assert.True(world.Services.TryResolve<IFrameTime>(out var worldTime));
        var time = Assert.IsType<FrameTime>(worldTime);
        Assert.True(world.Services.TryResolve<MobaCombatFrameGuard>(out var guard));
        Assert.True(world.Services.TryResolve<MobaSummonService>(out var summons));
        Assert.True(world.Services.TryResolve<MobaActorLookupService>(out var actors));
        Assert.True(world.Services.TryResolve<MobaActorRegistry>(out var actorRegistry));
        var caster = Assert.Single(session.CreateStateSyncPush(1, 0, isFullSnapshot: true).Actors);
        var expectedReplayClock = new FrameTime();
        var summonedActors = new List<int>();
        var spawnFrame = -1;
        var expiryFrame = -1;
        long deadlineMs = 0;
        Assert.True(externalClock.HasInitialFrameCheckpoint);
        Assert.False(externalClock.TryPrepareExternalFrame(0, fixedDelta));
        Assert.False(externalClock.TryPrepareExternalFrame(2, fixedDelta));
        Assert.Equal(0, time.Frame.Value);
        Assert.Equal(0f, time.Time);

        for (var frame = 1; frame <= 1200; frame++)
        {
            Assert.True(externalClock.TryPrepareExternalFrame(frame, fixedDelta));
            Assert.True(expectedReplayClock.AlignTo(new FrameIndex(frame), fixedDelta));
            Assert.Equal(frame, time.Frame.Value);
            Assert.Equal(expectedReplayClock.TimeMilliseconds, time.TimeMilliseconds);
            Assert.Equal(expectedReplayClock.Time, time.Time);

            if (frame is pressFrame or pressFrame + 1)
            {
                var aim = new Vec3(caster.X + 2f, caster.Y, caster.Z);
                var phase = frame == pressFrame ? SkillInputPhase.Press : SkillInputPhase.Release;
                var input = new SkillInputEvent(4, phase, aimPos: in aim, targetFrame: frame,
                    inputSequence: frame, predictionKey: frame, entityVersion: actorRegistry!.GetEntityVersion(1));
                Assert.Equal(1, session.SubmitInputs(frame, new[]
                {
                    new BattleInputItem { PlayerId = 1, OpCode = MobaOpCodes.Input.SkillInput, Payload = SkillInputCodec.Serialize(in input) }
                }));
            }

            Assert.True(session.Tick(frame, 30, fixedDelta));
            Assert.True(completion.CanFinalizeFrame(frame));
            if (spawnFrame < 0 && summons!.TryGetSummons(1, summonedActors, summonConfig))
            {
                Assert.True(actors!.TryGetActorEntity(Assert.Single(summonedActors), out var summon));
                Assert.True(summon.hasLifetime);
                deadlineMs = summon.lifetime.EndTimeMs;
                spawnFrame = frame;
                Assert.Equal(pressFrame, spawnFrame);
                Assert.True(deadlineMs > MathF.Round(time.Time * 1000f));
            }

            if (spawnFrame >= 0)
            {
                var expired = MathF.Round(time.Time * 1000f) >= deadlineMs;
                Assert.Equal(expired ? 0 : 1, summons!.GetAliveCount(1, summonConfig));
                if (expired)
                {
                    expiryFrame = frame;
                    break;
                }
            }
        }

        Assert.True(spawnFrame == pressFrame && expiryFrame > spawnFrame,
            $"Missing press-frame spawn or natural expiry (spawn={spawnFrame}, expiry={expiryFrame}).");
        Assert.False(externalClock.TryPrepareExternalFrame(expiryFrame, fixedDelta));
        Assert.False(externalClock.TryPrepareExternalFrame(expiryFrame + 2, fixedDelta));
        guard!.FailFrame(new InvalidOperationException("Test guard fault."));
        Assert.False(externalClock.TryPrepareExternalFrame(expiryFrame + 1, fixedDelta));
        Assert.Equal(expiryFrame, time.Frame.Value);
    }

    [Fact]
    public void MobaBattleRuntimeSession_WhenMoveInputIsSubmitted_AdvancesAuthoritativeProjection()
    {
        const string battleId = "moba-runtime-authoritative-move";
        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance);
        var adapter = new MobaBattleRuntimeAdapter(
            worldManager,
            DefaultOrleansBattleProtocolMapper.Instance);
        using var session = adapter.CreateSession(battleId);

        var start = session.Start(CreateMobaWorldInitParams());
        Assert.True(start.Succeeded, start.Error);

        var initialState = session.CreateStateSyncPush(1UL, frame: 0, isFullSnapshot: true);
        var initialActor = Assert.Single(initialState.Actors);
        var submitted = session.SubmitInputs(
            0,
            new[]
            {
                new BattleInputItem
                {
                    PlayerId = 1,
                    OpCode = MobaOpCodes.Input.Move,
                    Payload = MobaMoveCodec.Serialize(1f, 0f)
                }
            });

        Assert.Equal(1, submitted);
        Assert.True(session.Tick(1, 30, 1f / 30f));

        var movedState = session.CreateStateSyncPush(1UL, frame: 1, isFullSnapshot: true);
        var movedActor = Assert.Single(movedState.Actors);
        Assert.True(
            movedActor.X > initialActor.X,
            $"Authoritative actor did not move. initial=({initialActor.X},{initialActor.Y},{initialActor.Z}), moved=({movedActor.X},{movedActor.Y},{movedActor.Z})");
    }

    [Fact]
    public void MobaBattleRuntimeSession_WhenInputIsRejected_ExposesRuntimeDiagnostic()
    {
        const string battleId = "moba-runtime-input-diagnostic";
        using var worldManager = new ServerBattleWorldManager(NullLogger.Instance);
        var adapter = new MobaBattleRuntimeAdapter(
            worldManager,
            DefaultOrleansBattleProtocolMapper.Instance);
        using var session = adapter.CreateSession(battleId);

        var start = session.Start(CreateMobaWorldInitParams());
        Assert.True(start.Succeeded, start.Error);

        var submitted = session.SubmitInputs(
            0,
            new[]
            {
                new BattleInputItem
                {
                    PlayerId = 1,
                    OpCode = int.MaxValue,
                    Payload = Array.Empty<byte>()
                }
            });

        Assert.Equal(0, submitted);
        var diagnostics = Assert.IsAssignableFrom<IBattleRuntimeInputDiagnostics>(session);
        Assert.Contains("NoCommandHandled", diagnostics.LastInputSubmitDiagnostic);
    }

    private static RoomSummary CreateSummary(string roomType)
    {
        return new RoomSummary(
            Region: "local",
            ServerId: "server-a",
            RoomId: "room-a",
            RoomType: roomType,
            Title: "Room",
            IsPublic: true,
            MaxPlayers: 10,
            PlayerCount: 0,
            OwnerAccountId: "account-a",
            CreatedAtUnixMs: 0,
            Tags: null);
    }

    private sealed class TickEvidenceSink : IMobaStateSyncTickEvidenceSink
    {
        internal List<MobaStateSyncTickEvidence> Rows { get; } = new();
        public void Observe(MobaStateSyncTickEvidence evidence) => Rows.Add(evidence);
    }

    private sealed class TickEvidenceModule(TickEvidenceSink evidence) : IWorldModule
    {
        public void Configure(WorldContainerBuilder builder) => builder.RegisterInstance<IMobaStateSyncTickEvidenceSink>(evidence);
    }

    private static BattleInitParams CreateMobaWorldInitParams()
    {
        return new BattleInitParams
        {
            WorldId = 1UL,
            TickRate = 30,
            MapId = 1,
            GameplayId = 1,
            RandomSeed = 12345,
            WorldType = MobaBattleWorldBlueprint.Type,
            Players = new List<PlayerInitInfo>
            {
                new()
                {
                    PlayerId = 1,
                    ActorId = 1,
                    HeroId = 1001,
                    TeamId = 1,
                    Level = 1,
                    AttributeTemplateId = 1001,
                    BasicAttackSkillId = 10010001,
                    SkillIds = new List<int> { 10010101, 10010201, 10010301 }
                }
            }
        };
    }

    private static BattleInitParams CreateInitParams(string? syncTemplateId)
    {
        return new BattleInitParams
        {
            WorldId = 123UL,
            TickRate = 30,
            SyncOptions = syncTemplateId is null
                ? null
                : new BattleSyncStartOptions(syncTemplateId, 0, null, null, true, false, 0)
        };
    }
}
