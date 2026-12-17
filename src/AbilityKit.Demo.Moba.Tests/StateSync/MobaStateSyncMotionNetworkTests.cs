using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Flow;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using MemoryPack;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

public sealed partial class MobaStateSyncBattleWorldCandidateTests
{
    [Theory]
    [InlineData(6, 800, false, false)]
    [InlineData(10, 350, false, false)]
    [InlineData(6, 800, true, false)]
    [InlineData(10, 350, true, false)]
    [InlineData(6, 800, false, true)]
    public void Network_motion_values_restore_after_original_ends_and_preserve_every_future_tick(
        int speed, int duration, bool twoSources, bool repeated)
    {
        using var source = Build("motion-value-source");
        var actors = source.Services.Resolve<MobaActorRegistry>();
        var ownerId = actors.CopyActorIdsInOrder()[0];
        Assert.True(actors.TryGet(ownerId, out var owner));
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, ownerId, 1);
        var settings = source.Services.Resolve<LocalStateSyncSkillRecoverySettings>();
        var anchor = repeated ? 104 : 4;
        for (var tick = 1; tick <= anchor; tick++) Step(source, tick);
        var stamp = new LocalStateSyncCastStamp(in scope, anchor, 1);
        var rows = Rows(source);
        var cut = LocalStateSyncBattleRosterCut.CaptureFiniteMotion(source, in stamp, rows, settings.Mask);
        var bytes = cut.WriteMotionNetwork(settings.Fingerprint);
        Assert.Equal(2, MobaSkillRecoveryMotionCodec.ReadVersion(bytes));
        var payload = MobaSkillRecoveryMotionCodec.Decode(bytes);
        Assert.Equal(twoSources ? 2 : 1, payload.Sources.Length);
        Assert.Empty(payload.Baseline.Casts);
        Assert.Empty(payload.Baseline.Projectiles);
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryCodec.Decode(bytes));
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryMotionCodec.Decode(bytes[..^1]));
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryMotionCodec.Decode([.. bytes, 0]));
        var decoded = LocalStateSyncBattleRosterCut.ReadNetwork(bytes, settings.Fingerprint, in stamp, rows);
        Assert.Equal(bytes, decoded.WriteMotionNetwork(settings.Fingerprint));

        var baselineBytes = MobaStateSyncPlayerBaselineCapture.Capture(source.Services, 1, 1, []);
        var projected = rows.Select(row =>
        {
            Assert.True(actors.TryGet(row.ActorId, out var actor));
            return new GatewayStateSyncActorSnapshot(row.ActorId, row.X, row.Y, row.Z, row.Rotation, row.VelocityX,
                row.VelocityZ, row.Hp, row.HpMax, row.TeamId, row.Kind, actor.modelId.Value, 0);
        }).ToArray();
        var envelope = new GatewayStateSyncSkillRecovery(scope.InputGeneration, scope.PlayerId, scope.WorldId,
            scope.Stream, 1, 0, anchor, 1, ownerId, 1, cut.WriteCharacterNetwork(settings.Fingerprint, 2));
        var raw = new GatewayStateSyncSnapshot(scope.WorldId, anchor, 0, true, projected, 1,
            usesFixedBaseline: true, stateStreamGeneration: scope.Stream, snapshotId: 1,
            playerSkillBaseline: baselineBytes, skillRecovery: envelope);
        var materialized = new MobaAuthoritativeSnapshotState().Apply(in raw);
        var committed = LocalStateSyncBattleRosterCut.ReadCommittedNetwork(in raw, in materialized, in scope,
            source.Services.Resolve<MobaConfigDatabase>(), settings.Fingerprint, settings.Mask, FirstSlot, SecondSlot);
        Assert.Equal(bytes, committed.Cut.Roster.WriteMotionNetwork(settings.Fingerprint));

        foreach (var defect in new[] { "extra-collider", "changed-shape", "changed-backend" })
        {
            var invalid = MobaSkillRecoveryMotionCodec.Decode(bytes);
            if (defect == "changed-shape") invalid.Colliders[0].Radius += 1;
            if (defect == "changed-backend") invalid.BroadphaseType = invalid.BroadphaseType == 0 ? 1 : 0;
            var malformedCut = LocalStateSyncBattleRosterCut.ReadNetwork(MobaSkillRecoveryMotionCodec.Encode(in invalid),
                settings.Fingerprint, in stamp, rows);
            EntitasWorld? rejectedWorld = null;
            using var rejected = new LocalStateSyncBattleCastWorld(in scope, Delta, () => {
                rejectedWorld = Build("motion-preflight-" + defect);
                if (defect == "extra-collider") rejectedWorld.Services.Resolve<ICollisionService>().World.Add(
                    Transform3.Identity, ColliderShape.CreateSphere(Vec3.Zero, 1), 2);
                return rejectedWorld;
            }, projectileMask: settings.Mask);
            var failure = Xunit.Record.Exception(() => rejected.Restore(new LocalStateSyncBattleCastCut(anchor,
                committed.Cut.Actor, committed.Cut.Economy, projectile: malformedCut.Flight, roster: malformedCut)));
            Assert.NotNull(failure);
            Assert.NotNull(rejectedWorld);
            Assert.Equal(0, rejectedWorld.Services.Resolve<IFrameTime>().Frame.Value);
            Assert.Empty(rejectedWorld.Services.Resolve<MobaContinuousManager>().GetAllContinuous());
        }

        foreach (var defect in new[] { "missing-source", "duplicate-order", "wrong-owner", "missing-context", "bad-time",
            "bad-policy", "wrong-collider", "missing-binding", "source-budget", "unknown-version", "invalid-duration" })
        {
            var invalid = MobaSkillRecoveryMotionCodec.Decode(bytes);
            switch (defect)
            {
                case "missing-source": invalid.Sources = []; break;
                case "duplicate-order": invalid.Bindings[0].Order = [0, 0]; break;
                case "wrong-owner": invalid.Sources[0].OwnerActorId = rows[1].ActorId; break;
                case "missing-context": invalid.Baseline.Contexts = []; break;
                case "bad-time": invalid.Sources[0].Motion.TimeLeftRaw = long.MaxValue; break;
                case "bad-policy": invalid.Sources[0].Motion.HasCollisionPolicy = true; invalid.Sources[0].Motion.CollisionPolicy.MaxSlideIterations = 0; break;
                case "wrong-collider": invalid.Colliders[0].ActorId = rows[1].ActorId; break;
                case "missing-binding": invalid.Bindings = []; break;
                case "source-budget": invalid.Sources = [invalid.Sources[0], invalid.Sources[0], invalid.Sources[0]]; break;
                case "unknown-version": invalid.Version = 99; break;
                case "invalid-duration": invalid.Sources[0].DurationSeconds = float.NaN; break;
            }
            var malformed = MemoryPackSerializer.Serialize(invalid);
            var failure = Xunit.Record.Exception(() => LocalStateSyncBattleRosterCut.ReadNetwork(malformed, settings.Fingerprint, in stamp, rows));
            Assert.True(failure != null, "Invalid motion section accepted: " + defect);
        }

        var future = new Dictionary<int, byte[]>();
        for (var tick = anchor + 1; tick <= anchor + 70; tick++)
        {
            Step(source, tick);
            future.Add(tick, Capture(source, tick));
        }
        Assert.Empty(source.Services.Resolve<MobaContinuousManager>().GetAllContinuous());
        using var candidate = new LocalStateSyncBattleCastWorld(in scope, Delta, () => Build("motion-value-candidate"), projectileMask: settings.Mask);
        candidate.Restore(committed.Cut);
        var replica = Assert.IsType<EntitasWorld>(candidate.ProjectionWorld);
        foreach (var tick in future.Keys.Order())
        {
            Assert.True(candidate.TryStep(tick, null, out _));
            Assert.Equal(future[tick], Capture(replica, tick));
        }

        EntitasWorld Build(string id) => BattleWorld.Build(id, includeOpponent: true,
            motionRecipeSpeed: speed, motionRecipeDuration: duration, motionTwoSources: twoSources);

        byte[] Capture(EntitasWorld world, int tick)
        {
            var next = new LocalStateSyncCastStamp(in scope, tick, tick);
            return LocalStateSyncBattleRosterCut.CaptureFiniteMotion(world, in next, Rows(world), settings.Mask).WriteCharacterNetwork(settings.Fingerprint, 2);
        }

        void Step(EntitasWorld world, int tick)
        {
            ((FrameTime)world.Services.Resolve<IFrameTime>()).StepTo(new FrameIndex(tick), Delta);
            if (tick == 2 || repeated && tick == 102)
            {
                world.Services.Resolve<MobaSkillEconomyService>().ResetOwnSkillCooldowns(ownerId);
                var input = new SkillInputEvent(FirstSlot, SkillInputPhase.Press, aimPos: new Vec3(100, 0, 120),
                    aimDir: Vec3.Forward, targetFrame: tick, inputSequence: tick, entityVersion: 1);
                var result = world.Services.Resolve<SkillCastCoordinator>().TryHandleInputResult(ownerId, in input);
                Assert.True(result.Success, result.Code + ": " + result.Message);
            }
            world.Tick(Delta);
        }

        GatewayStateSyncActorSnapshot[] Rows(EntitasWorld world) => world.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder().Select(id =>
        {
            Assert.True(world.Services.Resolve<MobaActorRegistry>().TryGet(id, out var actor));
            var pose = actor.transform.Value; var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
            return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z,
                (float)Math.Atan2(pose.Forward.X, pose.Forward.Z), actor.motion.State.Velocity.X, actor.motion.State.Velocity.Z,
                hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, actor.skillLoadout.HeroId, id == ownerId ? 1 : 2);
        }).ToArray();
    }
}
