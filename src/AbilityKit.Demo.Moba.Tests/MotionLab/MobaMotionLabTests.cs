using AbilityKit.BattleScenario;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Demo.Moba.BattleScenario;
using AbilityKit.Scenario;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.MotionLab;

public sealed class MobaMotionLabTests
{
    [Fact, Trait("Gate", "BattleScenario")]
    public void Records_real_movement_and_wall_without_changing_the_scenario_verdict()
    {
        const string relativeCase = "src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/Movement/walk-dash-knockback-wall.battlescenario";
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, relativeCase))) directory = directory.Parent;
        Assert.NotNull(directory);
        var scenario = BattleScenarioCompiler.CompileFile(Path.Combine(directory.FullName, relativeCase));

        var standard = MobaBattleScenarioWorldRunner.Run(scenario);
        var recorded = MobaBattleScenarioWorldRunner.RecordMotionLab(scenario);
        Assert.True(standard.Passed, standard.Summary);
        Assert.Equal(standard.Summary, recorded.Result.Summary);
        Assert.Equal(2, recorded.Frames[0].Actors.Count);
        Assert.All(recorded.Frames[0].Actors, actor => Assert.Null(actor.Solve));
        Assert.All(recorded.Frames.Select((frame, index) => (frame, index)), item =>
            Assert.Equal(recorded.Frames[0].WorldFrame + item.index, item.frame.WorldFrame));

        var runner = recorded.Frames.Select(frame => frame.Actors.Single(actor => actor.Alias == "runner")).ToArray();
        Assert.Contains(runner, actor => actor.Action.SkillId == 0 && actor.Solve is { Applied.Z: > 0.1f });
        Assert.Contains(runner, actor => actor.Action.SkillId == 10040101 && actor.Solve is { Applied.Z: > 0.5f });
        Assert.Contains(runner, actor => actor.Solve is { Desired.Z: > 0.5f, Applied.Z: 0, Sources: { } sources } &&
            sources.Any(source => source.Group == MotionGroups.Ability && source.Active) &&
            sources.Any(source => source.Group == MotionGroups.Control && source.Active) &&
            sources.Any(source => source.Group == MotionGroups.Locomotion && source.Active));
        Assert.InRange(runner[^1].Pose.PosZ, 1.9f, 2.1f);

        var withoutWall = new TestScenario
        {
            CaseId = scenario.CaseId + "-without-wall", Seed = scenario.Seed, Execution = scenario.Execution,
            Actors = scenario.Actors, Setup = scenario.Setup, Timeline = scenario.Timeline,
        };
        var unblocked = MobaBattleScenarioWorldRunner.RecordMotionLab(withoutWall);
        Assert.True(unblocked.Frames[^1].Actors.Single(actor => actor.Alias == "runner").Pose.PosZ > runner[^1].Pose.PosZ + 1f);
    }
}
