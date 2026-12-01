using AbilityKit.BattleScenario;
using Xunit;

namespace AbilityKit.BattleScenario.Tests;

/// <summary>
/// 验证场景 DSL 的文本解析、文档诊断和项目积木委托。
/// </summary>
public sealed class BattleScenarioDslParserTests
{
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void Parse_ReadsEachPhysicalLine(string newline)
    {
        var text = string.Join(newline, "# comment", "seed 47", "", "env arena");
        var blocks = BattleScenarioDslParser.Parse(text);

        Assert.Collection(blocks,
            block => Assert.Equal(47, Assert.IsType<SetScenarioSeedBlock>(block).Seed),
            block => Assert.Equal("arena", Assert.IsType<SetEnvironmentBlock>(block).ProfileId));
    }

    [Fact]
    public void ParseDocument_ReportsPhysicalLineAcrossMixedLineEndings()
    {
        const string text = "# comment\r\ncase actual\rscene arena\ntag smoke smoke\r\n\rseed NaN";
        var factoryCalls = new System.Collections.Generic.List<string>();

        var error = Assert.Throws<System.ArgumentException>(() => BattleScenarioDslParser.ParseDocument(
            "draft", text, (verb, _) => { factoryCalls.Add(verb); return null; }));

        Assert.Contains("第 6 行", error.Message);
        Assert.IsType<System.FormatException>(error.InnerException);
        Assert.Empty(factoryCalls);
    }

    [Fact]
    public void Parse_KeepsNumericErrorType()
    {
        Assert.Throws<System.FormatException>(() => BattleScenarioDslParser.Parse("seed NaN"));
    }

    [Fact]
    public void DocumentDslKeepsExplicitAimAndReportsTheFailingLine()
    {
        var document = BattleScenarioDslParser.ParseDocument("draft", @"# test
case quick-test
cast caster slot=3 at=600ms pos=7,0,1 dir=0,0,1");
        Assert.Equal("quick-test", document.CaseId);
        var step = Assert.IsType<TimelineStepBlock>(Assert.Single(document.Sections.Timeline));
        Assert.Equal(3, step.Slot);
        Assert.Equal(600, step.AtMs);
        Assert.Equal(7f, step.Position!.Value.X);
        Assert.Equal(1f, step.Direction!.Value.Z);

        var error = Assert.Throws<System.ArgumentException>(() => BattleScenarioDslParser.ParseDocument("draft", @"# test
cast caster slot=3 at=600ms pos=7,0"));
        Assert.Contains("第 2 行", error.Message);
    }

    [Fact]
    public void Parse_NeutralVerbs_ProducesBlocks()
    {
        var blocks = BattleScenarioDslParser.Parse(@"
# 小乔打廉颇
spawn caster hero=1002 attr=1002 player=player_1 pos=0,0,0
seed 47
spawn target hero=1001 attr=1001 team=2 pos=6,0,0
cast caster target slot=1 at=100
wait 500 at=600
");

        Assert.Equal(5, blocks.Count);

        var caster = Assert.IsType<SpawnActorBlock>(blocks[0]);
        Assert.Equal("caster", caster.Alias);
        Assert.Equal(1002, caster.HeroId);
        Assert.Equal(1002, caster.AttributeTemplateId);
        Assert.Equal("player_1", caster.PlayerId);

        var seed = Assert.IsType<SetScenarioSeedBlock>(blocks[1]);
        Assert.Equal(47, seed.Seed);

        var target = Assert.IsType<SpawnActorBlock>(blocks[2]);
        Assert.Equal(2, target.TeamId);

        var cast = Assert.IsType<TimelineStepBlock>(blocks[3]);
        Assert.Equal("cast_skill", cast.Action);
        Assert.Equal("caster", cast.ActorAlias);
        Assert.Equal("target", cast.TargetAlias);
        Assert.Equal(1, cast.Slot);
        Assert.Equal(100, cast.AtMs);

        var wait = Assert.IsType<WaitBlock>(blocks[4]);
        Assert.Equal(500, wait.DurationMs);
        Assert.Equal(600, wait.AtMs);

        var scenario = BattleScenarioCompiler.Compile("seeded", blocks);
        Assert.Equal(47, scenario.Seed);
    }

    [Fact]
    public void Parse_AssertVerb_DelegatesToFactory()
    {
        BattleScenarioDslParser.AssertFactory = (verb, args) => verb switch
        {
            "assert" => new TestAssertBlock { Kind = args[0], ConfigId = int.Parse(args[1]) },
            _ => null,
        };

        try
        {
            var blocks = BattleScenarioDslParser.Parse("assert DamageApply 10020101");

            var assert = Assert.IsType<TestAssertBlock>(blocks[0]);
            Assert.Equal("DamageApply", assert.Kind);
            Assert.Equal(10020101, assert.ConfigId);
        }
        finally
        {
            BattleScenarioDslParser.AssertFactory = null;
        }
    }

    [Fact]
    public void Parse_NetworkVerbs_CompileToScenarioCommands()
    {
        var blocks = BattleScenarioDslParser.Parse(@"
network packet inbound opcode=5202 seq=101 at=5100
network disconnect at=2000
network reconnect at=5000
network phase at=1000 until=3000 direction=outbound opcode=5201 latency=80 jitter=20 loss=0.1 reorder=0.05 bandwidth=128
");

        var scenario = BattleScenarioCompiler.Compile("network-recovery", blocks);

        Assert.Equal(4, scenario.Commands.Count);
        Assert.Equal("network.packet", scenario.Commands[0].Name);
        Assert.Equal(5100, scenario.Commands[0].AtMs);
        Assert.Equal("inbound", scenario.Commands[0].Parameters["direction"]);
        Assert.Equal("5202", scenario.Commands[0].Parameters["opCode"]);
        Assert.Equal("101", scenario.Commands[0].Parameters["seq"]);
        Assert.Equal("network.disconnect", scenario.Commands[1].Name);
        Assert.Equal(2000, scenario.Commands[1].AtMs);
        Assert.Equal("network.reconnect", scenario.Commands[2].Name);
        Assert.Equal("network.phase", scenario.Commands[3].Name);
        Assert.Equal("3000", scenario.Commands[3].Parameters["until"]);
        Assert.Equal("5201", scenario.Commands[3].Parameters["opCode"]);
    }

    [Theory]
    [InlineData("network packet sideways opcode=7 seq=1 at=0")]
    [InlineData("network packet inbound opcode=7 at=0")]
    [InlineData("network typo at=0")]
    [InlineData("network phase at=0 loss=1")]
    public void Parse_InvalidNetworkCommand_FailsEarly(string line)
    {
        Assert.ThrowsAny<System.ArgumentException>(() => BattleScenarioDslParser.Parse(line));
    }

    private sealed class TestAssertBlock : BattleAtomicBlock
    {
        public string Kind { get; set; } = string.Empty;
        public int ConfigId { get; set; }

        public override void Compile(BattleScenarioBuilder builder)
        {
        }
    }
}
