using AbilityKit.BattleScenario;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Scenario;

namespace AbilityKit.Demo.Moba.BattleScenario.MotionLab;

internal sealed record MotionLabRecording(int Version, string CaseId, int Seed, int TickRate,
    BattleScenarioRunResult Result, IReadOnlyList<TestTimelineStep> Timeline, IReadOnlyList<TestObstacle> Obstacles,
    IReadOnlyList<MotionLabFrame> Frames, IReadOnlyList<BattleScenarioTraceNode> Trace);

internal sealed record MotionLabFrame(int WorldFrame, IReadOnlyList<MotionLabActor> Actors);

internal sealed record MotionLabActor(ActorProjectionData Pose, MobaCharacterActionState Action, string Alias,
    MotionLabSolve? Solve);

internal sealed record MotionLabSolve(MotionLabVector Desired, MotionLabVector Applied,
    int? CollisionPolicyGroup, string? CollisionPolicySource, IReadOnlyList<MotionLabSource> Sources);

internal sealed record MotionLabSource(int Group, int Priority, string Stacking, string Type, bool Active);

internal sealed record MotionLabVector(float X, float Y, float Z);
