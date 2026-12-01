using AbilityKit.AI.Abstractions;
using AbilityKit.Demo.Moba.Input;

namespace AbilityKit.Demo.Moba.Console.AutoTest;

internal sealed record ConsoleMobaEnemyMovementSample(float[] Observation, float MoveX, float MoveZ, string RuleMovementKind);

internal sealed class ConsoleMobaEnemyMovementTeacher
{
    private (int ActorId, MobaActorMovementIntentKind Kind, float[] Observation)? _decision;
    internal string Status { get; private set; } = "noDecision";

    internal void BeginStep()
    {
        _decision = null;
        Status = "noDecision";
    }

    internal void Skip(string reason) => Status = reason;

    internal void Record(int actorId, MobaActorMovementIntentKind kind, AiObservationBuffer observation)
    {
        if (_decision.HasValue) throw new InvalidOperationException("Multiple enemy movement decisions in the same training step.");
        _decision = (actorId, kind, (float[])observation.Values.Clone());
        Status = "sampled";
    }

    internal ConsoleMobaEnemyMovementSample? Complete(ActorEntity enemy)
    {
        if (_decision is not { } decision || decision.ActorId != enemy.actorId.Value || !enemy.hasActorBrain)
            return null;
        var moveX = enemy.hasMoveInput ? enemy.moveInput.Dx : 0f;
        var moveZ = enemy.hasMoveInput ? enemy.moveInput.Dz : 0f;
        if (!float.IsFinite(moveX) || !float.IsFinite(moveZ) || MathF.Abs(moveX) > 1f || MathF.Abs(moveZ) > 1f)
            throw new InvalidOperationException("Rule movement was outside the training action space.");
        return new ConsoleMobaEnemyMovementSample(decision.Observation, moveX, moveZ, decision.Kind.ToString());
    }
}
