using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Flow;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Moba;
using AbilityKit.Deterministic;
using AbilityKit.HFSM.Definition;
using AbilityKit.Modifiers;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using MemoryPack;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

public sealed partial class MobaStateSyncBattleWorldCandidateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Character_domain_rejects_dynamic_parameter_owners_at_capture_and_before_import(bool targetContribution)
    {
        using var source = BattleWorld.Build("hfsm-parameter-source", includeOpponent: true, executionRecipe: 1);
        Step(source, 1);
        var ids = source.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder().ToArray();
        var domain = LocalStateSyncCharacterHfsmCut.Capture(source.Services, 1, ids);
        using var target = BattleWorld.Build("hfsm-parameter-target", includeOpponent: true, executionRecipe: 1);
        var world = targetContribution ? target : source;
        var definition = world.Services.Resolve<MobaCharacterHfsmProfileCatalog>().Resolve(3003);
        definition.Parameters.Add(new StateMachineParameterDefinition {
            Id = 987654, Name = "FiniteDomainTest", SupportedOperations = [(int)ModifierOp.Add] });
        var parameters = world.Services.Resolve<MobaCharacterHfsmParameterService>();
        parameters.RegisterActorProfile(ids[0], definition);
        parameters.Set(ids[0], 1, 987654, ModifierData.Add(ModifierKey.FromPacked(987654), 1));
        var failure = targetContribution
            ? Assert.Throws<InvalidOperationException>(() => domain.Validate(target.Services, ids, [1, 1], [], new()))
            : Assert.Throws<InvalidOperationException>(() => LocalStateSyncCharacterHfsmCut.Capture(source.Services, 1, ids));
        Assert.Contains("dynamic parameter owners", failure.Message);
        Assert.Equal(0, target.Services.Resolve<IFrameTime>().Frame.Value);
        Assert.Single(parameters.CaptureSnapshot());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Character_domain_rejects_external_behavior_before_import(bool parallel)
    {
        using var source = BattleWorld.Build("hfsm-behavior-source", includeOpponent: true, executionRecipe: 1);
        Step(source, 1);
        var ids = source.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder().ToArray();
        var domain = LocalStateSyncCharacterHfsmCut.Capture(source.Services, 1, ids);
        using var target = BattleWorld.Build("hfsm-behavior-target", includeOpponent: true, executionRecipe: 1);
        var state = target.Services.Resolve<MobaCharacterHfsmProfileCatalog>().Resolve(3003).Machines[0].States[0];
        if (parallel) state.ParallelBehaviorKeys.Add("external");
        else state.BehaviorKey = "external";
        var failure = Assert.Throws<InvalidOperationException>(() => domain.Validate(target.Services, ids, [1, 1], [], new()));
        Assert.Contains("external state behavior", failure.Message);
        Assert.Equal(0, target.Services.Resolve<IFrameTime>().Frame.Value);
        Assert.All(ids, id => {
            Assert.True(target.Services.Resolve<MobaActorRegistry>().TryGet(id, out var actor));
            Assert.False(actor.hasCharacterHfsm);
        });
    }

    [Fact]
    public void Character_domain_restores_silently_and_rebinds_future_actions_to_the_target_effect_service()
    {
        var calls = new Dictionary<EntitasWorld, List<int>>();
        using var source = Build("hfsm-sink-source");
        Step(source, 1);
        var ids = source.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder().ToArray();
        var domain = LocalStateSyncCharacterHfsmCut.Capture(source.Services, 1, ids);
        Assert.NotEmpty(calls[source]);
        using var target = Build("hfsm-sink-target");
        domain.Validate(target.Services, ids, [1, 1], [], new());
        Assert.Empty(calls[target]);
        domain.Restore(target.Services);
        Assert.Empty(calls[target]);
        Assert.True(target.Services.Resolve<MobaActorRegistry>().TryGet(ids[0], out var actor));
        var restored = actor.characterHfsm.Runtime;
        Assert.Equal(1, restored.Frame);
        ((FrameTime)target.Services.Resolve<IFrameTime>()).StepTo(new FrameIndex(2), Delta);
        restored.Tick(2, restored.Time + Fixed64.FromSingle(Delta), true, false, true, 0, 0);
        Assert.Equal(new[] { 2, 2 }, calls[target]);

        EntitasWorld Build(string name)
        {
            var world = BattleWorld.Build(name, includeOpponent: true, executionRecipe: 1);
            var actions = new List<int>();
            calls.Add(world, actions);
            var definition = world.Services.Resolve<MobaCharacterHfsmProfileCatalog>().Resolve(3003);
            var states = definition.Machines.Single(machine => machine.Id == "action").States;
            states.Single(state => state.Id == "idle").LogicEntryActionKeys.Add("trigger.enter.987651");
            states.Single(state => state.Id == "idle").LogicExitActionKeys.Add("trigger.exit.987651");
            states.Single(state => state.Id == "moving").LogicEntryActionKeys.Add("trigger.enter.987651");
            var overlay = new TriggerPlanJsonDatabase();
            overlay.LoadFromJson("""
                {"format":"runtime","formatVersion":1,"triggers":[
                  {"triggerId":987651,"actions":[{"actionId":987652,"arity":0}]}]}
                """);
            world.Services.Resolve<TriggerPlanJsonDatabase>().MergeFrom(overlay);
            world.Services.Resolve<ActionRegistry>().Register<NamedAction0<object, object, IWorldResolver>>(
                new ActionId(987652), (_, _, action) => actions.Add(action.Context.Resolve<IFrameTime>().Frame.Value), isDeterministic: true);
            return world;
        }
    }

    [Fact]
    public void Character_domain_reports_tick_zero_not_ready_and_does_not_advance_the_source()
    {
        using var source = BattleWorld.Build("hfsm-not-ready", includeOpponent: true, executionRecipe: 1);
        var actors = source.Services.Resolve<MobaActorRegistry>();
        Assert.Throws<InvalidOperationException>(() =>
            LocalStateSyncCharacterHfsmCut.Capture(source.Services, 0, actors.CopyActorIdsInOrder()));
        Assert.Equal(0, source.Services.Resolve<IFrameTime>().Frame.Value);
        Assert.All(actors.CopyActorIdsInOrder(), id => {
            Assert.True(actors.TryGet(id, out var actor));
            Assert.False(actor.hasCharacterHfsm);
        });
    }

    [Fact]
    public void Character_network_domain_replays_immediate_next_tick_cast_and_is_independent()
    {
        using var source = Build();
        var actors = source.Services.Resolve<MobaActorRegistry>();
        var ownerId = actors.CopyActorIdsInOrder()[0];
        var settings = source.Services.Resolve<LocalStateSyncSkillRecoverySettings>();
        Step(source, 1);
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, ownerId, 1);
        var stamp = new LocalStateSyncCastStamp(in scope, 1, 1);
        var rows = Rows(source);
        var captured = LocalStateSyncBattleRosterCut.CaptureFiniteExecution(source, in stamp, rows, settings.Mask);
        var bytes = captured.WriteCharacterNetwork(settings.Fingerprint, 3);
        var decoded = LocalStateSyncBattleRosterCut.ReadNetwork(bytes, settings.Fingerprint, in stamp, rows);
        Assert.Equal(bytes, decoded.WriteCharacterNetwork(settings.Fingerprint, 3));
        var mutable = MobaSkillRecoveryCharacterCodec.Decode(bytes);
        mutable.Characters[0].Machines[0].ActiveStateId = "mutated";
        Assert.Equal(bytes, decoded.WriteCharacterNetwork(settings.Fingerprint, 3));
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryCharacterCodec.Decode(bytes[..^1]));
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryCharacterCodec.Decode([..bytes, 0]));
        var baseline = MobaStateSyncPlayerBaselineCapture.Capture(source.Services, 1, 1, []);
        var legacy = new GatewayStateSyncSkillRecovery(scope.InputGeneration, 1, scope.WorldId, scope.Stream,
            1, 0, 1, 1, ownerId, 1, captured.WriteExecutionNetwork(settings.Fingerprint));
        var delivery = new GatewayStateSyncSnapshot(scope.WorldId, 1, 0, true, rows, 1,
            usesFixedBaseline: true, stateStreamGeneration: scope.Stream, snapshotId: 1,
            playerSkillBaseline: baseline, skillRecovery: legacy);
        Assert.Throws<InvalidOperationException>(() => LocalStateSyncBattleRosterCut.ReadCommittedNetwork(
            in delivery, in delivery, in scope, source.Services.Resolve<AbilityKit.Demo.Moba.Config.Core.MobaConfigDatabase>(),
            settings.Fingerprint, settings.Mask, FirstSlot, SecondSlot));
        var cut = Cut(decoded, rows[0], source);
        var expected = new Dictionary<int, byte[]>();
        for (var tick = 2; tick <= 35; tick++)
        {
            Step(source, tick, tick == 2 ? Press() : null);
            var next = new LocalStateSyncCastStamp(in scope, tick, tick);
            expected[tick] = LocalStateSyncBattleRosterCut.CaptureFiniteExecution(source, in next, Rows(source), settings.Mask)
                .WriteCharacterNetwork(settings.Fingerprint, 3);
        }
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var candidate = new LocalStateSyncBattleCastWorld(in scope, Delta, Build, projectileMask: settings.Mask);
            candidate.Restore(cut);
            var world = Assert.IsType<EntitasWorld>(candidate.ProjectionWorld);
            Assert.True(world.Services.Resolve<MobaActorRegistry>().TryGet(ownerId, out var restored));
            Assert.True(restored.hasCharacterHfsm);
            Assert.Equal(1, restored.characterHfsm.Runtime.Frame);
            foreach (var tick in expected.Keys)
            {
                Assert.True(candidate.TryStep(tick, tick == 2 ? Press() : null, out var rejection), rejection);
                if (tick == 2) Assert.Equal(1, candidate.Read().RunnerCount);
                var next = new LocalStateSyncCastStamp(in scope, tick, tick);
                var actual = LocalStateSyncBattleRosterCut.CaptureFiniteExecution(world, in next, Rows(world), settings.Mask);
                Assert.Equal(expected[tick], actual.WriteCharacterNetwork(settings.Fingerprint, 3));
            }
        }

        EntitasWorld Build() => BattleWorld.Build("hfsm-immediate-cast", includeOpponent: true, executionRecipe: 1);
        SkillInputEvent Press() => new(FirstSlot, SkillInputPhase.Press, aimPos: new Vec3(100, 0, 120),
            aimDir: Vec3.Forward, targetFrame: 2, inputSequence: 2, entityVersion: 1);
    }

    [Theory]
    [InlineData("tick")]
    [InlineData("generation")]
    [InlineData("definition")]
    [InlineData("bindings")]
    [InlineData("state")]
    [InlineData("pending-transition")]
    [InlineData("pending-mode")]
    [InlineData("mode")]
    [InlineData("cast")]
    [InlineData("fact-cast")]
    [InlineData("scope")]
    [InlineData("machine-budget")]
    [InlineData("text-budget")]
    [InlineData("missing-domain")]
    [InlineData("version")]
    public void Character_network_domain_rejects_incomplete_or_inconsistent_values_before_import(string defect)
    {
        using var source = BattleWorld.Build("hfsm-invalid-source", includeOpponent: true, executionRecipe: 1);
        Step(source, 1);
        var actors = source.Services.Resolve<MobaActorRegistry>();
        var ownerId = actors.CopyActorIdsInOrder()[0];
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, ownerId, 1);
        var stamp = new LocalStateSyncCastStamp(in scope, 1, 1);
        var rows = Rows(source);
        var settings = source.Services.Resolve<LocalStateSyncSkillRecoverySettings>();
        var captured = LocalStateSyncBattleRosterCut.CaptureFiniteExecution(source, in stamp, rows, settings.Mask);
        var value = MobaSkillRecoveryCharacterCodec.Decode(captured.WriteCharacterNetwork(settings.Fingerprint, 3));
        switch (defect)
        {
            case "tick": value.Characters[0].Frame++; break;
            case "generation": value.Characters[0].EntityVersion++; break;
            case "definition": value.Characters[0].DefinitionHash++; break;
            case "bindings": value.Characters[0].BindingsFingerprint = "different"; break;
            case "state": value.Characters[0].Machines[0].ActiveStateId = "unknown"; break;
            case "pending-transition": value.Characters[0].Machines[0].PendingTransitionId = "pending"; break;
            case "pending-mode": value.Characters[0].Mode.PendingRequestCount = 1; break;
            case "mode": value.Characters[0].Mode.ModeId = "unsupported"; break;
            case "cast": value.Characters[0].Action.CastInstanceId = 999; value.Characters[0].Action.SkillId = 999; break;
            case "fact-cast": value.Characters[0].Facts.CastInstanceId = 999; value.Characters[0].Facts.SkillId = 999; break;
            case "scope": value.Characters[0].NextAimScopeSequence = 0; break;
            case "machine-budget": value.Characters[0].Machines = Enumerable.Repeat(value.Characters[0].Machines[0], 17).ToArray(); break;
            case "text-budget": value.Characters[0].Action.Path = new string('x', 1025); break;
            case "missing-domain": value.Characters = []; break;
            case "version": value.Version = 99; break;
        }
        using var target = BattleWorld.Build("hfsm-invalid-target", includeOpponent: true, executionRecipe: 1);
        var failure = Xunit.Record.Exception(() => {
            var malformed = LocalStateSyncBattleRosterCut.ReadNetwork(MemoryPackSerializer.Serialize(value), settings.Fingerprint, in stamp, rows);
            malformed.Restore(target.Services, in scope, 1);
        });
        Assert.NotNull(failure);
        Assert.Equal(0, target.Services.Resolve<IFrameTime>().Frame.Value);
        Assert.Empty(target.Services.Resolve<MobaContinuousManager>().GetAllContinuous());
        Assert.All(target.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder(), id => {
            Assert.True(target.Services.Resolve<MobaActorRegistry>().TryGet(id, out var actor));
            Assert.False(actor.hasCharacterHfsm);
        });
    }

    private static void Step(EntitasWorld world, int tick, SkillInputEvent? input = null)
    {
        ((FrameTime)world.Services.Resolve<IFrameTime>()).StepTo(new FrameIndex(tick), Delta);
        if (input is { } press)
        {
            var owner = world.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder()[0];
            var identity = new MobaSummonInputIdentity(owner, 1, tick, tick);
            var result = world.Services.Resolve<SkillCastCoordinator>().TryHandleInputResult(owner, in press, 0, in identity);
            Assert.True(result.Success, result.Message);
        }
        world.Tick(Delta);
    }

    private static GatewayStateSyncActorSnapshot[] Rows(EntitasWorld world) =>
        world.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder().Select(id => {
            Assert.True(world.Services.Resolve<MobaActorRegistry>().TryGet(id, out var actor));
            var pose = actor.transform.Value; var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
            return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z,
                (float)Math.Atan2(pose.Forward.X, pose.Forward.Z), actor.motion.State.Velocity.X, actor.motion.State.Velocity.Z,
                hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, actor.skillLoadout.HeroId, id == 1 ? 1 : 2);
        }).ToArray();

    private static LocalStateSyncBattleCastCut Cut(LocalStateSyncBattleRosterCut roster, GatewayStateSyncActorSnapshot row, EntitasWorld source)
    {
        Assert.True(source.Services.Resolve<MobaActorRegistry>().TryGet(row.ActorId, out var actor));
        LocalStateSyncCastSlot Slot(int slotId)
        {
            var slot = SkillRuntimeSlots.Find(actor.skillLoadout.ActiveSkills, slotId);
            return new(slotId, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
        }
        return new LocalStateSyncBattleCastCut(1, new AbilityKit.Demo.Moba.Services.StateImport.MobaActorStateImport(
            row.ActorId, row.X, row.Y, row.Z, row.Rotation, row.Hp, row.HpMax, row.TeamId, row.Kind, 3003, 1),
            new LocalStateSyncCastEconomy(actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                Slot(FirstSlot), Slot(SecondSlot)), projectile: roster.Flight, roster: roster);
    }
}
