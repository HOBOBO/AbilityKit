using System.Buffers.Binary;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.Management;
using AbilityKit.Ability.World.Services;
using AbilityKit.Core.Mathematics;
using AbilityKit.Combat.Collision;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Deterministic;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

[Collection("Moba lifecycle preparation")]
public sealed class MobaGmInputTests
{
    [Fact]
    public void Confirmed_despawn_removes_spawn_collider_without_touching_other_shapes()
    {
        using var fixture = new Fixture(new WorldInputCommandSwitch(true, MobaGmCapabilities.Lifecycle));
        var world = fixture.World;
        var source = Assert.IsAssignableFrom<ICollisionShapeSnapshotSource>(world.Services.Resolve<ICollisionService>().World);
        var actor = fixture.Actor;
        Assert.True(actor.hasCollisionId);
        var removed = actor.collisionId.Value;
        var shapes = new List<CollisionShapeState>();
        source.CaptureShapes(0, shapes);
        Assert.Single(shapes, shape => shape.Id.Equals(removed));
        var remaining = shapes.Where(shape => !shape.Id.Equals(removed)).Select(shape => shape.Id).ToArray();
        Assert.NotEmpty(remaining);
        actor.AddActorDespawnRequest(0, 0, default, 0, 0);
        for (var step = 0; step < 2; step++)
        {
            world.Tick(1f / 30);
            Assert.False(actor.isEnabled);
            shapes.Clear();
            source.CaptureShapes(0, shapes);
            Assert.Equal(remaining, shapes.Select(shape => shape.Id));
        }
    }

    [Fact]
    public void Skill_projection_is_repeatable_and_does_not_consume_emitter_or_mutate_charges()
    {
        using var fixture = new Fixture(new WorldInputCommandSwitch(true, MobaGmCapabilities.Cooldowns));
        var skill = fixture.Actor.skillLoadout.ActiveSkills.First(item => item != null);
        skill.MaxCharges = 3; skill.CurrentCharges = 0;
        skill.ChargeRecoveryMs = 100; skill.NextChargeRecoveryTimeMs = 1;
        var service = fixture.World.Services.Resolve<MobaSkillStateSnapshotService>();
        var first = service.CaptureEntries();
        Assert.Equal(MobaSkillStateSnapshotCodec.Serialize(first), MobaSkillStateSnapshotCodec.Serialize(service.CaptureEntries()));
        Assert.Equal(0, skill.CurrentCharges);
        Assert.Equal(1, skill.NextChargeRecoveryTimeMs);
        Assert.NotEmpty(first);
        MobaSkillEconomyService.ReadCharges(skill, 250, out var projected, out var recovery);
        Assert.Equal(3, projected);
        Assert.Equal(0, recovery);
        Assert.Equal(0, skill.CurrentCharges);
        MobaSkillEconomyService.RefreshCharges(skill, 250);
        Assert.Equal(projected, skill.CurrentCharges);
        Assert.Equal(recovery, skill.NextChargeRecoveryTimeMs);
    }

    [Fact]
    public void State_player_baseline_captures_current_binding_after_pending_start_is_consumed()
    {
        using var fixture = new Fixture(null);
        Assert.False(fixture.World.Services.Resolve<MobaGameStartSpecService>().HasSpec);
        var bytes = MobaStateSyncPlayerBaselineCapture.Capture(fixture.World.Services, 11017, 3, [1]);
        var baseline = MobaStateSyncPlayerBaselineCodec.Decode(bytes);
        var player = Assert.Single(baseline.Players);
        Assert.Equal("player_1", player.PlayerId);
        Assert.Equal(fixture.Actor.actorId.Value, player.ActorId);
        Assert.Equal(fixture.Actor.skillLoadout.HeroId, player.HeroId);
        Assert.Equal(fixture.World.Services.Resolve<MobaActorRegistry>().GetEntityVersion(player.ActorId), player.EntityVersion);
        Assert.NotEmpty(MobaSkillStateSnapshotCodec.Deserialize(baseline.Skills));
        Assert.Equal(bytes, MobaStateSyncPlayerBaselineCapture.Capture(fixture.World.Services, 11017, 3, [1]));
    }

    [Fact]
    public void State_player_baseline_uses_effective_slots_without_mutating_the_base_loadout()
    {
        using var fixture = new Fixture(null);
        var actorId = fixture.Actor.actorId.Value;
        var runtime = fixture.Actor.skillLoadout.ActiveSkills.First(item => item != null);
        var slot = runtime.ResolveSlot(Array.IndexOf(fixture.Actor.skillLoadout.ActiveSkills, runtime));
        var original = runtime.SkillId;
        var effective = fixture.Actor.skillLoadout.ActiveSkills.First(item => item != null && item.SkillId != original).SkillId;
        var candidates = fixture.World.Services.Resolve<MobaSkillSlotCandidateService>();
        candidates.Add(actorId, 991, slot, effective, 100, 0);
        var first = Capture();
        var player = Assert.Single(first.Players);
        Assert.Equal(effective, player.BasicAttackSlot == slot ? player.BasicAttackSkillId :
            player.SkillIds[Array.IndexOf(player.Slots, slot)]);
        Assert.Equal(effective, MobaSkillStateSnapshotCodec.Deserialize(first.Skills).Single(value => value.Slot == slot).SkillId);
        Assert.Equal(original, runtime.SkillId);
        candidates.ClearSource(actorId, 991);
        var restored = Assert.Single(Capture().Players);
        Assert.Equal(original, restored.BasicAttackSlot == slot ? restored.BasicAttackSkillId :
            restored.SkillIds[Array.IndexOf(restored.Slots, slot)]);

        MobaStateSyncPlayerBaselinePayload Capture() => MobaStateSyncPlayerBaselineCodec.Decode(
            MobaStateSyncPlayerBaselineCapture.Capture(fixture.World.Services, 11017, 3, [1]));
    }

    [Fact]
    public void State_player_baseline_explicit_roster_preserves_unbound_players_and_rejects_stale_bindings()
    {
        using var fixture = new Fixture(null);
        var player = new PlayerId("player_1");
        var guest = new PlayerId("guest");
        var bytes = MobaStateSyncPlayerBaselineCapture.Capture(fixture.World.Services, 11017, 3, [1], [player, guest]);
        var baseline = MobaStateSyncPlayerBaselineCodec.Decode(bytes);
        Assert.Equal(2, baseline.Players.Length);
        Assert.Equal(0, baseline.Players.Single(value => value.PlayerId == guest.Value).ActorId);
        var map = fixture.World.Services.Resolve<MobaPlayerActorMapService>();
        map.Bind(guest, fixture.Actor.actorId.Value);
        Assert.Throws<InvalidOperationException>(() => MobaStateSyncPlayerBaselineCapture.Capture(
            fixture.World.Services, 11017, 3, [1], [player, guest]));
        Assert.Equal(fixture.Actor.actorId.Value, Assert.Single(MobaStateSyncPlayerBaselineCodec.Decode(
            MobaStateSyncPlayerBaselineCapture.Capture(fixture.World.Services, 11017, 3, [1])).Players).ActorId);
    }

    [Fact]
    public void Cooldown_reset_validates_payload_capability_and_living_hero_before_mutation()
    {
        foreach (var payload in new byte[][] { null!, [], [0], [2], [1, 0] })
            Assert.False(MobaGmInputCodec.TryReadResetCooldowns(payload, out _));
        Assert.True(MobaGmInputCodec.TryReadResetCooldowns(MobaGmInputCodec.SerializeResetCooldowns(), out _));
        foreach (var policy in new IWorldInputCommandPolicy?[] { null,
            new WorldInputCommandSwitch(false, MobaGmCapabilities.Cooldowns),
            new WorldInputCommandSwitch(true, MobaGmCapabilities.EditActor, MobaGmCapabilities.Lifecycle) })
        {
            using var denied = new Fixture(policy);
            var skill = denied.Actor.skillLoadout.ActiveSkills.First(item => item != null);
            skill.CooldownEndTimeMs = 9000;
            Assert.Equal(MobaInputCommandFailureCode.AuthorityRejected,
                denied.Submit(MobaOpCodes.Input.DebugResetCooldowns, [1]).FailureCode);
            Assert.Equal(9000, skill.CooldownEndTimeMs);
        }
        using var fixture = new Fixture(new WorldInputCommandSwitch(true, MobaGmCapabilities.Cooldowns));
        var first = fixture.Actor.skillLoadout.ActiveSkills.First(item => item != null);
        first.CooldownEndTimeMs = 9000;
        Assert.False(fixture.Submit(MobaOpCodes.Input.DebugResetCooldowns, [1, 0]).Succeeded);
        Assert.Equal(9000, first.CooldownEndTimeMs);
        fixture.Actor.resourceContainer.Value.Map[ResourceType.Hp].Current = Fixed64.Zero;
        Assert.Equal(MobaInputCommandFailureCode.GmOperationRejected,
            fixture.Submit(MobaOpCodes.Input.DebugResetCooldowns, [1]).FailureCode);
        Assert.Equal(9000, first.CooldownEndTimeMs);
    }

    [Fact]
    public void Cooldown_reset_reuses_domain_state_restores_and_replays_without_current_permission()
    {
        var policy = new WorldInputCommandSwitch(true, MobaGmCapabilities.Cooldowns);
        using var fixture = new Fixture(policy);
        var config = fixture.World.Services.Resolve<MobaConfigDatabase>();
        var skills = fixture.Actor.skillLoadout.ActiveSkills.Where(item => item != null).ToArray();
        foreach (var skill in skills)
        {
            skill.CooldownDurationMs = 8000;
            skill.CooldownEndTimeMs = 9000;
        }
        var hp = fixture.Actor.resourceContainer.Value.Map[ResourceType.Hp].Current;
        var charges = skills.Select(item => (item.CurrentCharges, item.NextChargeRecoveryTimeMs)).ToArray();
        var economy = fixture.World.Services.Resolve<MobaSkillEconomyService>();
        var economyBefore = economy.CaptureRollbackSnapshot();
        var actorId = fixture.Actor.actorId.Value;
        economy.RestoreRollbackSnapshot(new MobaSkillEconomyServiceSnapshot(
            economyBefore.Transactions,
            [new MobaSkillEconomyCooldownSnapshot(actorId, 123, 12000)],
            [new MobaSkillEconomyCooldownSnapshot(actorId, 0, 10000)],
            economyBefore.KillRefunds));
        var protectedCooldowns = economy.CaptureRollbackSnapshot();
        var transactions = economy.PendingTransactionCount;
        var rollback = new RollbackCoordinator(MobaRollbackRegistryBuilder.CreateForPrediction(fixture.World), new RollbackSnapshotRingBuffer(4));
        var checkpoint = rollback.Capture(new FrameIndex(0));
        var command = fixture.Command(MobaOpCodes.Input.DebugResetCooldowns, [1]);
        Assert.True(fixture.Submit(command).Succeeded);
        AssertReset();
        Assert.True(fixture.Submit(command).Succeeded);
        AssertReset();
        Assert.True(rollback.TryRestore(in checkpoint, out var restored), restored.ToString());
        foreach (var skill in skills) Assert.Equal(9000, skill.CooldownEndTimeMs);
        policy.Enabled = false;
        Assert.False(fixture.Submit(command).Succeeded);
        var input = fixture.World.Services.Resolve<MobaInputCoordinator>();
        input.BeginReplay(new FrameIndex(0), new FrameIndex(1));
        try { input.Replay(new FrameIndex(1), [command]); }
        finally { input.EndReplay(); }
        AssertReset();

        void AssertReset()
        {
            skills = fixture.Actor.skillLoadout.ActiveSkills.Where(item => item != null).ToArray();
            foreach (var skill in skills)
            {
                Assert.True(config.TryGetSkill(skill.SkillId, out var definition));
                var active = definition.SkillType == SkillType.Active || definition.SkillType == SkillType.Ultimate ||
                    definition.SkillType == SkillType.ParallelActive;
                Assert.Equal(active ? 0 : 9000, skill.CooldownEndTimeMs);
                Assert.Equal(active ? 0 : 8000, skill.CooldownDurationMs);
            }
            Assert.Equal(hp, fixture.Actor.resourceContainer.Value.Map[ResourceType.Hp].Current);
            Assert.Equal(charges, skills.Select(item => (item.CurrentCharges, item.NextChargeRecoveryTimeMs)).ToArray());
            Assert.Equal(transactions, economy.PendingTransactionCount);
            var currentEconomy = economy.CaptureRollbackSnapshot();
            Assert.Equal(protectedCooldowns.Cooldowns, currentEconomy.Cooldowns);
            Assert.Equal(protectedCooldowns.GlobalCooldowns, currentEconomy.GlobalCooldowns);
            Assert.Equal(10000, economy.GetGlobalCooldownEndTimeMs(actorId));
        }
    }

    [Fact]
    public void Codec_rejects_unknown_version_length_nonfinite_and_invalid_resource()
    {
        var position = MobaGmInputCodec.SerializePosition(1, -2, 3);
        Assert.True(MobaGmInputCodec.TryReadPosition(position, out var x, out var y, out var z, out _));
        Assert.Equal((1f, -2f, 3f), (x, y, z));
        Assert.False(MobaGmInputCodec.TryReadPosition(position.Concat(new byte[1]).ToArray(), out _, out _, out _, out _));
        position[0] = 2;
        Assert.False(MobaGmInputCodec.TryReadPosition(position, out _, out _, out _, out _));
        position[0] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(position.AsSpan(1), BitConverter.SingleToInt32Bits(float.NaN));
        Assert.False(MobaGmInputCodec.TryReadPosition(position, out _, out _, out _, out _));
        var resource = MobaGmInputCodec.SerializeResource(MobaGmResource.Hp, Fixed64.FromDouble(123).RawValue);
        Assert.True(MobaGmInputCodec.TryReadResource(resource, out var kind, out var raw, out _));
        Assert.Equal(MobaGmResource.Hp, kind);
        Assert.Equal(Fixed64.FromDouble(123).RawValue, raw);
        resource[1] = 255;
        Assert.False(MobaGmInputCodec.TryReadResource(resource, out _, out _, out _));
        resource[1] = 1;
        BinaryPrimitives.WriteInt64LittleEndian(resource.AsSpan(2), -1);
        Assert.False(MobaGmInputCodec.TryReadResource(resource, out _, out _, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Missing_or_closed_policy_rejects_gm_but_allows_normal_movement(bool installed)
    {
        using var fixture = new Fixture(installed ? new WorldInputCommandSwitch(false, MobaGmCapabilities.EditActor) : null);
        var before = fixture.Actor.transform.Value;
        Assert.Equal(MobaInputCommandFailureCode.AuthorityRejected, fixture.Submit(MobaOpCodes.Input.DebugSetPosition,
            MobaGmInputCodec.SerializePosition(3, 0, 4)).FailureCode);
        Assert.Equal(before, fixture.Actor.transform.Value);
        Assert.True(fixture.Submit(MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(1, 0)).Succeeded);
    }

    [Fact]
    public void Position_and_resources_restore_and_accepted_history_replays_after_switch_closes()
    {
        var policy = new WorldInputCommandSwitch(true, MobaGmCapabilities.EditActor, MobaGmCapabilities.EditOtherResources);
        using var fixture = new Fixture(policy);
        var actor = fixture.Actor;
        var coordinator = new RollbackCoordinator(MobaRollbackRegistryBuilder.CreateForPrediction(fixture.World), new RollbackSnapshotRingBuffer(8));
        var snapshot = coordinator.Capture(new FrameIndex(0));
        var before = actor.transform.Value;
        var position = fixture.Command(MobaOpCodes.Input.DebugSetPosition, MobaGmInputCodec.SerializePosition(103, 0, 107));
        var health = fixture.Command(MobaOpCodes.Input.DebugSetResource,
            MobaGmInputCodec.SerializeResource(MobaGmResource.Hp, Fixed64.FromDouble(100).RawValue));
        Assert.True(fixture.Submit(position).Succeeded);
        Assert.True(fixture.Submit(health).Succeeded);
        Assert.Equal(new Vec3(103, 0, 107), actor.transform.Value.Position);
        Assert.Equal(before.Rotation, actor.transform.Value.Rotation);
        Assert.Equal(before.Scale, actor.transform.Value.Scale);
        Assert.Equal(Fixed64.FromDouble(100), actor.resourceContainer.Value.Map[ResourceType.Hp].Current);
        Assert.True(coordinator.TryRestore(in snapshot, out var restore), restore.ToString());
        Assert.Equal(before, actor.transform.Value);
        policy.Enabled = false;
        Assert.Equal(MobaInputCommandFailureCode.AuthorityRejected, fixture.Submit(position).FailureCode);
        var input = fixture.World.Services.Resolve<MobaInputCoordinator>();
        input.BeginReplay(new FrameIndex(0), new FrameIndex(1));
        try { input.Replay(new FrameIndex(1), [position, health]); }
        finally { input.EndReplay(); }
        Assert.Equal(new Vec3(103, 0, 107), actor.transform.Value.Position);
        Assert.Equal(Fixed64.FromDouble(100), actor.resourceContainer.Value.Map[ResourceType.Hp].Current);
    }

    [Fact]
    public void Invalid_resource_values_reject_before_mutation_and_extra_resources_need_their_capability()
    {
        using var fixture = new Fixture(new WorldInputCommandSwitch(true, MobaGmCapabilities.EditActor));
        var hp = fixture.Actor.resourceContainer.Value.Map[ResourceType.Hp].Current;
        foreach (var value in new[] { 0L, long.MaxValue })
            Assert.Equal(MobaInputCommandFailureCode.GmOperationRejected, fixture.Submit(MobaOpCodes.Input.DebugSetResource,
                MobaGmInputCodec.SerializeResource(MobaGmResource.Hp, value)).FailureCode);
        Assert.Equal(hp, fixture.Actor.resourceContainer.Value.Map[ResourceType.Hp].Current);
        Assert.Equal(MobaInputCommandFailureCode.AuthorityRejected, fixture.Submit(MobaOpCodes.Input.DebugSetResource,
            MobaGmInputCodec.SerializeResource(MobaGmResource.Mana, 0)).FailureCode);
        fixture.Actor.AddActorDespawnRequest(1, 1, default, 0, 0);
        Assert.False(MobaGmActorOperations.TrySetPosition(fixture.Actor, new Vec3(1, 0, 1), out _));
    }

    [Fact]
    public void Host_policy_can_limit_player_identity()
    {
        using var fixture = new Fixture(new RejectPlayer());
        Assert.Equal(MobaInputCommandFailureCode.AuthorityRejected, fixture.Submit(MobaOpCodes.Input.DebugSetPosition,
            MobaGmInputCodec.SerializePosition(1, 0, 2)).FailureCode);
    }

    private sealed class RejectPlayer : IWorldInputCommandPolicy
    {
        public bool TryAuthorize(string capability, in PlayerInputCommand command, out string error)
        { error = "Player not authorized: " + command.Player.Value; return false; }
    }

    [Fact]
    public void Scenario_setup_module_orders_after_bootstrap_and_applies_before_the_first_checkpoint()
    {
        var scenario = new AbilityKit.Scenario.TestScenario
        {
            CaseId = "gm-initial-order",
            Setup = new[] { new AbilityKit.Scenario.TestSetupAction { Action = "set_attr", ActorAlias = "caster", Property = "hp", Value = 17 } }
        };
        var module = new AbilityKit.Game.Battle.Testing.MobaScenarioSetupModule(scenario,
            new Dictionary<string, PlayerId> { ["caster"] = new("player_1") });
        using var fixture = new Fixture(null, module);
        var world = fixture.World;
        var actor = world.Services.Resolve<MobaActorRegistry>().Entries.Single().Value;
        Assert.Equal(1, world.Services.Resolve<IFrameTime>().Frame.Value);
        Assert.Equal(Fixed64.FromDouble(17), actor.resourceContainer.Value.Map[ResourceType.Hp].Current);
        var rollback = new RollbackCoordinator(MobaRollbackRegistryBuilder.CreateForPrediction(world), new RollbackSnapshotRingBuffer(2));
        var checkpoint = rollback.Capture(new FrameIndex(0));
        actor.resourceContainer.Value.Map[ResourceType.Hp].Current = Fixed64.One;
        Assert.True(rollback.TryRestore(in checkpoint, out _));
        Assert.Equal(Fixed64.FromDouble(17), actor.resourceContainer.Value.Map[ResourceType.Hp].Current);
    }

    [Fact]
    public void Rejected_prediction_is_not_granted_by_enabling_the_switch_during_replay()
    {
        var policy = new WorldInputCommandSwitch(false, MobaGmCapabilities.EditActor);
        using var fixture = new Fixture(policy);
        var sink = fixture.World.Services.Resolve<MobaInputCoordinator>();
        ((IWorldClientInputSink)sink).BindClientInput();
        var command = fixture.Command(MobaOpCodes.Input.DebugSetPosition, MobaGmInputCodec.SerializePosition(1, 0, 2));
        var before = fixture.Actor.transform.Value;
        var executed = sink.ExecutePredictedInputs(command.Frame, [command]);
        Assert.Empty(executed);
        policy.Enabled = true;
        Assert.Empty(sink.ExecutePredictedReplay(command.Frame, [command], executed));
        Assert.Equal(before, fixture.Actor.transform.Value);
        Assert.Single(sink.ExecutePredictedInputs(command.Frame, [command]));
    }

    [Fact]
    public void Position_preserves_movement_and_rejects_an_unproven_motion_source()
    {
        using var fixture = new Fixture(new WorldInputCommandSwitch(true, MobaGmCapabilities.EditActor));
        Assert.True(fixture.Submit(MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(1, 0)).Succeeded);
        var movement = (fixture.Actor.moveInput.Dx, fixture.Actor.moveInput.Dz);
        var position = new Vec3(103, 0, 104);
        Assert.True(MobaGmActorOperations.TrySetPosition(fixture.Actor, position, out _));
        Assert.Equal(movement, (fixture.Actor.moveInput.Dx, fixture.Actor.moveInput.Dz));
        fixture.World.Tick(1f / 30);
        Assert.True(fixture.Actor.transform.Value.Position.X > position.X);
        var before = fixture.Actor.transform.Value;
        var source = new AbilityKit.Combat.MotionSystem.Generic.FixedDeltaMotionSource(new Vec3(1, 0, 0), 1, 1,
            AbilityKit.Combat.MotionSystem.Core.MotionGroups.Ability, AbilityKit.Combat.MotionSystem.Core.MotionStacking.Additive);
        fixture.Actor.motion.Pipeline.AddSource(source);
        Assert.False(MobaGmActorOperations.TrySetPosition(fixture.Actor, Vec3.Zero, out _));
        Assert.Equal(before, fixture.Actor.transform.Value);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly WorldManager _worlds = new(new Factory());
        internal IWorld World { get; }
        internal ActorEntity Actor { get; }
        internal Fixture(IWorldInputCommandPolicy? policy, AbilityKit.Ability.World.DI.IWorldModule? module = null)
        {
            World = MobaSettledPredictionReplayTests.Create(_worlds, Guid.NewGuid().ToString(), false, policy, module);
            Assert.True(World.Services.Resolve<MobaPlayerActorMapService>().TryGetActorId(new PlayerId("player_1"), out var id));
            Assert.True(World.Services.Resolve<MobaActorRegistry>().TryGet(id, out var actor));
            Actor = actor;
            ((FrameTime)World.Services.Resolve<IFrameTime>()).StepTo(new FrameIndex(1), 1f / 30);
        }
        internal PlayerInputCommand Command(int code, byte[] payload) => new(new FrameIndex(1), new PlayerId("player_1"), code, payload);
        internal MobaInputCommandResult Submit(int code, byte[] payload) => Submit(Command(code, payload));
        internal MobaInputCommandResult Submit(PlayerInputCommand command)
        {
            MobaInputCommandResult observed = default;
            World.Services.Resolve<MobaInputCoordinator>().TrySubmitWithCommandResults(command.Frame, [command], (_, result) => observed = result);
            return observed;
        }
        public void Dispose() => _worlds.DisposeAll();
    }
    private sealed class Factory : IWorldFactory
    {
        public IWorld Create(WorldCreateOptions options) => new EntitasWorld(options);
    }
}
