using System.Text.Json;
using AbilityKit.AI.Abstractions;
using AbilityKit.AI.Inference;
using AbilityKit.Ability.Behavior;
using AbilityKit.Ability.Config;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Input;
using AbilityKit.Demo.Moba.Services.Behavior;
using AbilityKit.Demo.Moba.Services.Behavior.AI;

namespace AbilityKit.Demo.Moba.Console.AutoTest;

internal sealed class ConsoleMobaEnemyMovementModel(BehaviorCloningModelExecutor executor, TextWriter diagnostics) : IDisposable
{
    private bool _reportedInvalidMovement;

    internal static ConsoleMobaEnemyMovementModel? TryLoad(string metadataPath, string modelPath, TextWriter diagnostics)
    {
        BehaviorCloningModelExecutor? loaded = null;
        try
        {
            loaded = BehaviorCloningModelExecutor.LoadArtifact(metadataPath, modelPath, expectedEnvironment: "moba");
            var observation = MobaBrainObservationEncoder.CreateSpec(MobaBrainObservationOptions.Default);
            var action = MobaBrainActionCodec.ActionSpec;
            if (loaded.Spec.ObservationSpec.Length != observation.Length ||
                loaded.Spec.ActionSpec.ContinuousLength != action.ContinuousLength ||
                loaded.Spec.ActionSpec.DiscreteLength != action.DiscreteLength)
                throw new InvalidDataException($"Expected {observation.Id} ({observation.Length}) and {action.Id} ({action.ContinuousLength}+{action.DiscreteLength}).");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
                                      JsonException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            loaded?.Dispose();
            diagnostics.WriteLine($"[MobaMovementModel] Artifact rejected; using rule AI: {error.Message}");
            return null;
        }

        diagnostics.WriteLine("[MobaMovementModel] Loaded artifact for enemy behavior-tree movement.");
        return new ConsoleMobaEnemyMovementModel(loaded, diagnostics);
    }

    public void Dispose() => executor.Dispose();

    internal static IWorldModule ForOpponent(int spawnIndex, Func<bool> inferenceEnabled,
        ConsoleMobaEnemyMovementModel? model, ConsoleMobaEnemyMovementTeacher? teacher) =>
        new MovementModule(model, teacher, spawnIndex, inferenceEnabled);

    private bool TryMove(AiObservationBuffer observation, out MobaActorIntent movement)
    {
        var output = executor.Run(new AiModelInput(executor.Spec, observation.Values));
        var moveX = output.ContinuousAction[0];
        var moveZ = output.ContinuousAction[1];
        if (float.IsFinite(moveX) && float.IsFinite(moveZ) && MathF.Abs(moveX) <= 1f && MathF.Abs(moveZ) <= 1f)
        {
            movement = MobaActorIntent.MoveDirection(moveX, moveZ);
            return true;
        }

        if (!_reportedInvalidMovement)
        {
            _reportedInvalidMovement = true;
            diagnostics.WriteLine("[MobaMovementModel] Invalid movement output; using rule intent for affected ticks.");
        }
        movement = default;
        return false;
    }

    private sealed class MovementModule(ConsoleMobaEnemyMovementModel? model, ConsoleMobaEnemyMovementTeacher? teacher,
        int spawnIndex, Func<bool> inferenceEnabled) : IWorldModule
    {
        public void Configure(WorldContainerBuilder builder)
        {
            builder.Register<MobaBrainDecisionDriverRegistry>(WorldLifetime.Singleton, services =>
                new MobaBrainDecisionDriverRegistry([
                    new Driver(new MobaBTreeBrainDecisionDriver(services.Resolve<ITextAssetLoader>()), model, teacher, spawnIndex, inferenceEnabled)
                ]));
        }
    }

    private sealed class Driver(MobaBTreeBrainDecisionDriver rules, ConsoleMobaEnemyMovementModel? model,
        ConsoleMobaEnemyMovementTeacher? teacher, int spawnIndex, Func<bool> inferenceEnabled)
        : IMobaBrainDecisionDriver, IMobaBrainDecisionDriverValidator
    {
        public string Kind => rules.Kind;

        public void ValidateDefinition(in MobaActorBrainDefinition definition, ICollection<string> errors) =>
            rules.ValidateDefinition(in definition, errors);

        public bool TryCreate(in MobaBrainDecisionCreateContext context, out IBehaviorDecision decision)
        {
            if (!rules.TryCreate(in context, out decision)) return false;
            if (context.SourceKind == MobaBrainSourceKinds.BattleTemplate && context.SourceId == spawnIndex &&
                decision is IMobaActorIntentDecision intentDecision)
            {
                decision = new MovementDecision(decision, intentDecision,
                    new MobaRegistryBrainObservationProvider(context.Registry), checked((int)context.OwnerActorId),
                    model, teacher, inferenceEnabled);
            }
            return true;
        }
    }

    private sealed class MovementDecision(IBehaviorDecision rules, IMobaActorIntentDecision ruleIntent,
        IMobaBrainObservationProvider observations, int actorId, ConsoleMobaEnemyMovementModel? model,
        ConsoleMobaEnemyMovementTeacher? teacher, Func<bool> inferenceEnabled)
        : IBehaviorDecision, IMobaActorIntentDecision, IDisposable
    {
        private readonly AiObservationBuffer _observation = new(observations.ObservationSpec);
        public string DecisionType => "ConsoleMobaEnemyMovementModel";
        public string CurrentState => rules.CurrentState;
        public MobaActorIntent CurrentIntent { get; private set; } = MobaActorIntent.Hold;

        public DecisionResult Decide(IBehaviorContext context, IWorldQuery world)
        {
            var enabled = inferenceEnabled();
            if (enabled && teacher != null) observations.Write(actorId, context.CurrentFrame, _observation);
            var decision = rules.Decide(context, world);
            CurrentIntent = ruleIntent.CurrentIntent;
            if (!enabled) return decision;

            var skipReason = decision.Kind != DecisionKind.Continue ? "nonContinuingDecision" :
                !CurrentIntent.IsValid() ? "invalidIntent" : CurrentIntent.HasCast ? "castProtected" :
                CurrentIntent.FollowsOwner ? "followProtected" : null;
            if (skipReason != null)
            {
                teacher?.Skip(skipReason);
                return decision;
            }

            if (teacher != null) teacher.Record(actorId, CurrentIntent.MovementKind, _observation);
            if (model != null)
            {
                observations.Write(actorId, context.CurrentFrame, _observation);
                if (model.TryMove(_observation, out var movement)) CurrentIntent = movement;
            }
            return decision;
        }

        public void Dispose() => (rules as IDisposable)?.Dispose();
    }
}
