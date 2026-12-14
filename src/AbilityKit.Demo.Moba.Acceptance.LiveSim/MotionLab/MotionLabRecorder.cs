using AbilityKit.Demo.Moba.Acceptance.LiveSim;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Scenario;

namespace AbilityKit.Demo.Moba.BattleScenario.MotionLab;

internal sealed class MotionLabRecorder(TestScenario scenario)
{
    internal const int MaxFrames = 3601;
    private readonly List<ActorProjectionData> _projectionBuffer = new();
    private readonly List<MotionLabFrame> _frames = new();
    private readonly Dictionary<int, string> _aliases = new();
    private IActorProjectionProducer? _projection;
    private MobaActorRegistry? _actors;

    internal void Begin(LiveSimSetupActionExecutor executor)
    {
        _projection = executor.Services.Resolve<IActorProjectionProducer>();
        _actors = executor.Services.Resolve<MobaActorRegistry>();
        foreach (var actor in scenario.Actors)
            if (executor.TryGetActorId(actor.Alias, out var id)) _aliases.Add(id, actor.Alias);
        Sample(executor.CurrentWorldFrame, includeSolve: false);
    }

    internal void AfterTick(LiveSimSetupActionExecutor executor, int worldFrame) => Sample(worldFrame, includeSolve: true);

    private void Sample(int worldFrame, bool includeSolve)
    {
        if (_frames.Count >= MaxFrames)
            throw new InvalidOperationException($"位移录制最多支持 {MaxFrames - 1} 个逻辑 Tick；请缩短用例。");
        if (_frames.Count > 0 && worldFrame != _frames[^1].WorldFrame + 1)
            throw new InvalidOperationException("位移录制要求世界逐 Tick 推进，检测到了跳帧或重复帧。");
        _projection!.ExtractAll(_projectionBuffer);
        var samples = new List<MotionLabActor>(_projectionBuffer.Count);
        foreach (var pose in _projectionBuffer)
        {
            if (!_aliases.TryGetValue(pose.ActorId, out var alias)) continue;
            if (!_actors!.TryGet(pose.ActorId, out var entity)) continue;
            var action = entity.hasCharacterHfsm && entity.characterHfsm.Runtime != null
                ? entity.characterHfsm.Runtime.Action : default;
            MotionLabSolve? solve = null;
            if (includeSolve && entity.hasMotion && entity.motion.Initialized)
            {
                var output = entity.motion.Output;
                var source = output.HasDominantCollisionPolicy ? output.CollisionSource : null;
                var roster = entity.motion.Pipeline?.CaptureSourceOrder()
                    .Select(item => new MotionLabSource(item.GroupId, item.Priority, item.Stacking.ToString(),
                        item.GetType().Name, item.IsActive)).ToArray() ?? Array.Empty<MotionLabSource>();
                solve = new MotionLabSolve(new MotionLabVector(output.DesiredDelta.X, output.DesiredDelta.Y, output.DesiredDelta.Z),
                    new MotionLabVector(output.AppliedDelta.X, output.AppliedDelta.Y, output.AppliedDelta.Z),
                    source?.GroupId, source?.GetType().Name, roster);
            }
            samples.Add(new MotionLabActor(pose, action, alias, solve));
        }
        _frames.Add(new MotionLabFrame(worldFrame, samples));
    }

    internal MotionLabRecording Complete(MobaBattleScenarioRunOutcome run) => new(1, scenario.CaseId, scenario.Seed,
        scenario.ResolveExecution().TickRate, run.Result, scenario.Timeline, scenario.Obstacles, _frames, run.TraceNodes);
}
