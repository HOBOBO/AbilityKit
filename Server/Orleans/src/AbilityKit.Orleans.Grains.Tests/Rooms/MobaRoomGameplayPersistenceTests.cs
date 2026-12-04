using System.Collections.Generic;
using AbilityKit.Ability.Host.Extensions.Moba.Room;
using AbilityKit.Orleans.Contracts.Rooms;
using AbilityKit.Orleans.Grains.Gameplays.Moba.Rooms;
using AbilityKit.Orleans.Grains.Persistence;
using AbilityKit.Orleans.Grains.Rooms.Gameplay;
using Xunit;

namespace AbilityKit.Orleans.Grains.Tests.Rooms;

public sealed class MobaRoomGameplayPersistenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatedHeroRule_IsChosenByHost_AndSurvivesStateRestore(bool localTest)
    {
        var catalog = localTest ? AbilityKit.Orleans.Grains.Gameplay.ServerGameplayModuleCatalog.CreateLocalMobaTestCatalog()
            : AbilityKit.Orleans.Grains.Gameplay.ServerGameplayModuleCatalog.Default;
        var adapter = catalog.ResolveModule(GameplayRoomTypes.Moba).CreateRoomAdapter();
        var summary = CreateSummary() with { Tags = new Dictionary<string, string> { ["allowRepeatedHeroes"] = "true" } };
        var state = adapter.CreateState(summary);
        adapter.Join(state, summary, new HashSet<string>(), "player-a");
        adapter.Join(state, summary, new HashSet<string> { "player-a" }, "player-b");
        adapter.SubmitCommand(state, RoomGameplayCommandRequest.CreateMobaLoadout(
            "player-a", 1001, 1, 2, 3, 4, 5, new[] { 6, 7 }));
        state = adapter.RestorePersistentState(summary, adapter.ExportPersistentState(state));
        var result = adapter.SubmitCommand(state, RoomGameplayCommandRequest.CreateMobaLoadout(
            "player-b", 1001, 1, 3, 3, 4, 5, new[] { 6, 7 }));
        var players = Assert.IsType<MobaRoomState>(state).Players;
        Assert.Equal(localTest ? 1001 : 0, players["player-b"].HeroId);
        if (!localTest) Assert.Equal(RoomOperationErrorCode.HeroConflict, result.ErrorCode);
    }

    [Fact]
    public void ExportRestore_RoundTripsPlayersAndRevisionWithoutDrift()
    {
        var adapter = new MobaRoomGameplayAdapter();
        var summary = CreateSummary();
        var state = adapter.CreateState(summary);
        adapter.Join(state, summary, new HashSet<string>(), "player-a");
        adapter.Join(state, summary, new HashSet<string> { "player-a" }, "player-b");
        adapter.SetReady(state, new RoomReadyRequest("player-a", true));
        adapter.SubmitCommand(state, RoomGameplayCommandRequest.CreateMobaLoadout(
            "player-a",
            heroId: 1001,
            teamId: 1,
            spawnPointId: 2,
            level: 3,
            attributeTemplateId: 4,
            basicAttackSkillId: 5,
            skillIds: new[] { 6, 7 }));

        var envelope = adapter.ExportPersistentState(state);
        var restored = adapter.RestorePersistentState(summary, envelope);
        var restoredState = Assert.IsType<MobaRoomState>(restored);

        Assert.Equal("moba.room.v1", envelope.Format);
        Assert.Equal(1, envelope.Version);
        Assert.Equal(((MobaRoomState)state).Revision, restoredState.Revision);
        Assert.Equal(2, restoredState.Players.Count);
        Assert.True(restoredState.Players["player-a"].Ready);
        Assert.Equal(1001, restoredState.Players["player-a"].HeroId);
        Assert.Equal(new[] { 6, 7 }, restoredState.Players["player-a"].SkillIds);
    }

    [Fact]
    public void Restore_WhenFormatMismatch_Throws()
    {
        var adapter = new MobaRoomGameplayAdapter();
        var summary = CreateSummary();
        var invalid = new RoomGameplayPersistentState("shooter.room.v1", 1, new byte[] { 0x01 });

        Assert.Throws<System.InvalidOperationException>(() => adapter.RestorePersistentState(summary, invalid));
    }

    [Fact]
    public void LaunchManifest_RequiresAndHashesTagBundleVersion()
    {
        var adapter = new MobaRoomGameplayAdapter();
        var missing = CreateSummary();
        Assert.Throws<System.InvalidOperationException>(() =>
            adapter.BuildLaunchManifest(adapter.CreateState(missing), missing));

        var first = missing with { Tags = new Dictionary<string, string> { ["tagBundleVersion"] = "bundle-a" } };
        var second = missing with { Tags = new Dictionary<string, string> { ["tagBundleVersion"] = "bundle-b" } };
        var firstManifest = adapter.BuildLaunchManifest(adapter.CreateState(first), first);
        var secondManifest = adapter.BuildLaunchManifest(adapter.CreateState(second), second);
        Assert.NotEqual(firstManifest.ManifestHash, secondManifest.ManifestHash);
    }

    [Theory]
    [InlineData(GameplayRoomTypes.Moba)]
    [InlineData(GameplayRoomTypes.LegacyMoba)]
    public void RegistryResolve_WhenRoomTypeIsMoba_ReturnsMobaAdapter(string roomType)
    {
        var registry = new RoomGameplayRegistry();

        var adapter = registry.Resolve(roomType);

        Assert.IsType<MobaRoomGameplayAdapter>(adapter);
    }

    private static RoomSummary CreateSummary()
    {
        return new RoomSummary(
            Region: "local",
            ServerId: "server-a",
            RoomId: "moba-room-1",
            RoomType: GameplayRoomTypes.Moba,
            Title: "Moba Room",
            IsPublic: true,
            MaxPlayers: 5,
            PlayerCount: 0,
            OwnerAccountId: "player-a",
            CreatedAtUnixMs: 0,
            Tags: null);
    }
}
