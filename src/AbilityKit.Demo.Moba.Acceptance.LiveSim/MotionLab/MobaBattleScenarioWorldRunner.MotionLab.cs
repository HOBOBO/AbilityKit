using AbilityKit.Demo.Moba.BattleScenario.MotionLab;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Scenario;

namespace AbilityKit.Demo.Moba.BattleScenario;

public sealed partial class MobaBattleScenarioWorldRunner
{
    internal static MotionLabRecording RecordMotionLab(TestScenario scenario)
    {
        if (scenario.Actors.Count == 0 || scenario.Commands.Count != 0 || scenario.NetworkWatches.Count != 0 ||
            (scenario.Expectations as MobaBattleScenarioAssertions)?.Prediction.Count > 0)
            throw new NotSupportedException("位移实验室只录制含角色的本地玩法时间线，不运行 GM、网络命令或同步断言。");
        var recorder = new MotionLabRecorder(scenario);
        var run = RunDetailed(scenario, recorder.AfterTick, beforeTimeline: recorder.Begin);
        return recorder.Complete(run);
    }
}
