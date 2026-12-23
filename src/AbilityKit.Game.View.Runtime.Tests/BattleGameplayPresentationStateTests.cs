using System;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Core.Snapshots.Routing;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Game.Flow;
using AbilityKit.Protocol.Moba;
using Xunit;

namespace AbilityKit.Game.View.Runtime.Tests;

public sealed class BattleGameplayPresentationStateTests
{
    [Fact]
    public void ProjectionModule_PartialBindFailureReleasesPriorSubscriptionAndCanRebind()
    {
        using var dispatcher = new FrameSnapshotDispatcher();
        GameplayMatchSnapshotRoute.RegisterDecoder(dispatcher);
        var state = new BattleGameplayPresentationState();
        state.SetLaunch(1, Array.Empty<MobaPlayerLoadout>(), "p1", matchId: "module-retry");
        using var module = new TeamDeathmatchProjectionModule();
        var changes = 0;
        state.MatchChanged += _ => changes++;

        Assert.Throws<InvalidOperationException>(() => module.Bind(dispatcher, state));
        FeedMatch(dispatcher, 1);
        Assert.False(state.HasMatch);
        Assert.Equal(0, changes);

        GameplayRespawnSnapshotRoute.RegisterDecoder(dispatcher);
        module.Bind(dispatcher, state);
        module.Bind(dispatcher, state);
        FeedMatch(dispatcher, 2);
        Assert.True(state.HasMatch);
        Assert.Equal(1, changes);
        module.Dispose();
        FeedMatch(dispatcher, 3);
        Assert.Equal(1, changes);
    }

    private static void FeedMatch(FrameSnapshotDispatcher dispatcher, int frame)
    {
        var match = new GameplayMatchData(1, GameplayClockPhase.Running, frame, 0, 0, 0,
            string.Empty, "module-retry", frame);
        dispatcher.Feed(new FramePacket(new WorldId("module-retry"), new FrameIndex(frame),
            Array.Empty<PlayerInputCommand>(), new WorldStateSnapshot(GameplayMatchSnapshotRoute.OpCode,
                GameplayMatchSnapshotCodec.Encode(in match))));
    }

    [Fact]
    public void ModuleSelection_IsStableWithinBattleAndClearedForNextBattle()
    {
        var state = new BattleGameplayPresentationState();
        state.SelectModules(1, "hud-a", "projection-a", "settlement-a");
        state.SelectModules(1, "hud-a", "projection-a", "settlement-a");

        Assert.Equal("projection-a", state.ProjectionModuleId);
        Assert.Throws<InvalidOperationException>(() =>
            state.SelectModules(1, "hud-b", "projection-a", "settlement-a"));
        Assert.Throws<InvalidOperationException>(() =>
            state.SelectModules(2, "hud-a", "projection-a", "settlement-a"));

        state.Reset();
        state.SelectModules(2, "hud-b", "projection-b", "settlement-b");
        Assert.Equal("settlement-b", state.SettlementModuleId);
    }
}
