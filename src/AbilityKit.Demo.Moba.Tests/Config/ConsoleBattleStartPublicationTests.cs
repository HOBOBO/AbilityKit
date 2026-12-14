using System.Linq;
using AbilityKit.Demo.Moba.Console.Bootstrap;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Config;

public sealed class ConsoleBattleStartPublicationTests
{
    [Fact]
    [Trait("Gate", "MobaConsoleSmoke")]
    public void Packaged_battle_start_builds_explicit_loadouts_matching_the_binary_table()
    {
        var assets = new ConsoleTextAssetLoader();
        Assert.True(assets.TryLoadText("luban/moba/battle_start.json", out _));
        var config = ConsoleConfigLoader.LoadBattleStartConfig(assets);
        Assert.Contains(config.Players, player => player.PlayerId == config.PlayerId);
        _ = config.BuildPlan();

        Assert.True(assets.TryLoadBytes("luban/moba_bytes/battle_start.bytes", out var bytes));
        var row = Assert.Single(new moba_luban.ResourceBattleStart(Luban.ByteBuf.Wrap(bytes)).DataList);
        Assert.Equal(config.Name, row.Name);
        Assert.Equal(config.Players.Count, row.Players.Count);
        foreach (var (player, binary) in config.Players.Zip(row.Players))
        {
            Assert.Equal(player.PlayerId, binary.PlayerId);
            Assert.Equal(player.Level, binary.Level);
            Assert.Equal(player.AttributeTemplateId, binary.AttributeTemplateId);
            Assert.Equal(player.BasicAttackSkillId, binary.BasicAttackSkillId);
            Assert.Equal(player.SkillIds.ToArray(), binary.SkillIds.ToArray());
            Assert.Equal(player.MainType, binary.MainType);
            Assert.Equal(player.UnitSubType, binary.UnitSubType);
        }
    }
}
