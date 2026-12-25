using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Components;
using ActorDespawnReason = AbilityKit.Demo.Moba.Components.ActorDespawnReason;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Flow;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Moba;
using Xunit;
using MemoryPack;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

public sealed partial class MobaStateSyncBattleWorldCandidateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Movement_candidate_assembles_only_from_the_committed_player_baseline(bool replaceOwner)
    {
        using var source = BattleWorld.Build("roster-source", true, out var loadouts, executionRecipe: 4, recoveryVersion: 4);
        var services = source.Services;
        ((FrameTime)services.Resolve<IFrameTime>()).StepTo(new FrameIndex(1), Delta);
        source.Tick(Delta);
        var settings = services.Resolve<LocalStateSyncSkillRecoverySettings>();
        var actors = services.Resolve<MobaActorRegistry>();
        var initial = actors.CopyActorIdsInOrder();
        var owner = initial[0];
        var tick = 1;
        if (replaceOwner)
        {
            Assert.True(actors.TryGet(initial[1], out var previous));
            Assert.True(ActorLifecycleRequests.RequestDespawn(previous, tick, ActorDespawnReason.HeroReplaced, initial[0]));
            ((FrameTime)services.Resolve<IFrameTime>()).StepTo(new FrameIndex(++tick), Delta);
            source.Tick(Delta);
            Assert.False(actors.Contains(initial[1]));
            owner = services.Resolve<ActorIdAllocator>().Next();
            var loadout = loadouts[1];
            var spec = AbilityKit.Demo.Moba.Util.Converter.MobaConverter.ToActorBuildSpec(owner, in loadout);
            var request = Services.EntityConstruction.MobaActorSpawnRequest.FromSpec(in spec);
            request.Initializer = (entity, ignored) => Assert.True(services.Resolve<Services.EntityConstruction.ActorEntityInitPipeline>()
                .TryInitializeFromLoadout(entity, in loadout, out _));
            Assert.True(services.Resolve<Services.EntityConstruction.IMobaActorSpawnService>().TrySpawn(in request, out _));
            services.Resolve<MobaPlayerActorMapService>().Bind(loadout.PlayerId, owner);
            ((FrameTime)services.Resolve<IFrameTime>()).StepTo(new FrameIndex(++tick), Delta);
            source.Tick(Delta);
        }
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), replaceOwner ? 2UL : 1UL, owner, 1);
        var stamp = new LocalStateSyncCastStamp(in scope, tick, 1);
        var rows = actors.CopyActorIdsInOrder().Select(id =>
        {
            Assert.True(actors.TryGet(id, out var actor));
            var pose = actor.transform.Value; var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
            return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z,
                (float)Math.Atan2(pose.Forward.X, pose.Forward.Z), actor.motion.State.Velocity.X, actor.motion.State.Velocity.Z,
                hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, actor.skillLoadout.HeroId, id == initial[0] ? 1 : 2);
        }).ToArray();
        var projected = rows.Select(row =>
        {
            Assert.True(actors.TryGet(row.ActorId, out var actor));
            return new GatewayStateSyncActorSnapshot(row.ActorId, row.X, row.Y, row.Z, row.Rotation,
                row.VelocityX, row.VelocityZ, row.Hp, row.HpMax, row.TeamId, row.Kind, actor.modelId.Value, 0);
        }).ToArray();
        var roster = LocalStateSyncBattleRosterCut.CaptureFiniteExecution(source, in stamp, rows, settings.Mask, localMovement: true);
        var envelope = new GatewayStateSyncSkillRecovery(scope.InputGeneration, scope.PlayerId, scope.WorldId,
            scope.Stream, 1, 0, tick, 0, owner, 1, roster.WriteCharacterNetwork(settings.Fingerprint, 4));
        var raw = new GatewayStateSyncSnapshot(scope.WorldId, tick, 0, true, projected, 1,
            usesFixedBaseline: true, stateStreamGeneration: scope.Stream, snapshotId: 1,
            playerSkillBaseline: MobaStateSyncPlayerBaselineCapture.Capture(services, 1, 1, []), skillRecovery: envelope);
        var committed = new MobaAuthoritativeSnapshotState().Apply(in raw);
        var decoded = LocalStateSyncBattleRosterCut.ReadCommittedNetwork(in raw, in committed, in scope,
            services.Resolve<MobaConfigDatabase>(), settings.Fingerprint, settings.Mask, FirstSlot, SecondSlot, requireMovement: true);
        EntitasWorld Create() => BattleWorld.Build("roster-target", true, out _, executionRecipe: 4, recoveryVersion: 4, committedRoster: true);
        using var target = new LocalStateSyncBattleCastWorld(in scope, Delta, Create, projectileMask: settings.Mask);
        target.Restore(decoded.Cut);
        var cues = target.ProjectionWorld.Services.Resolve<MobaPresentationCueSnapshotService>();
        Assert.True(cues.TryCaptureStateSyncBaseline(new(tick), out _));
        if (replaceOwner)
        {
            Assert.True(actors.TryGet(owner, out var authorityOwner));
            var candidate = target.ProjectionWorld.Services;
            Assert.True(candidate.Resolve<MobaActorRegistry>().TryGet(owner, out var localOwner));
            Assert.True(localOwner.collisionId.Value.Value > 0);
            Assert.NotEqual(authorityOwner.collisionId.Value, localOwner.collisionId.Value);
            Assert.Equal(services.Resolve<ActorIdAllocator>().NextId, candidate.Resolve<ActorIdAllocator>().NextId);
        }
        Assert.True(target.TryStep(tick + 1, null, out _));
        using var empty = Create();
        Assert.Throws<InvalidOperationException>(() => roster.AssembleCommittedMovement(empty.Services));
        Assert.False(empty.Services.Resolve<MobaPresentationCueSnapshotService>().TryCaptureStateSyncBaseline(new(tick), out _));
        Assert.Empty(empty.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder());
        Assert.Throws<InvalidOperationException>(() => decoded.Cut.Roster.AssembleCommittedMovement(services));
    }

    [Fact]
    public void Movement_replacement_requires_a_fresh_actor_in_the_same_player_stream()
    {
        var stream = Guid.NewGuid(); var input = Guid.NewGuid();
        var current = new LocalStateSyncCastScope(1, AuthorityWorldId, stream, input, 2, 2, 1);
        Assert.True(current.AllowsActorReplacement(new(1, AuthorityWorldId, stream, input, 2, 3, 1)));
        Assert.False(current.AllowsActorReplacement(current));
        Assert.False(current.AllowsActorReplacement(new(1, AuthorityWorldId, stream, input, 2, 1, 1)));
        Assert.False(current.AllowsActorReplacement(new(1, AuthorityWorldId, stream, input, 2, 3, 2)));
        Assert.False(current.AllowsActorReplacement(new(1, AuthorityWorldId, stream, input, 1, 3, 1)));
        Assert.False(current.AllowsActorReplacement(new(1, AuthorityWorldId, stream, Guid.NewGuid(), 2, 3, 1)));
        Assert.False(current.AllowsActorReplacement(new(1, AuthorityWorldId, Guid.NewGuid(), input, 2, 3, 1)));
        Assert.False(current.AllowsActorReplacement(new(1, AuthorityWorldId + 1, stream, input, 2, 3, 1)));
        Assert.False(current.AllowsActorReplacement(new(2, AuthorityWorldId, stream, input, 2, 3, 1)));
    }

    [Fact]
    public void Replacement_accepts_only_the_requested_producer_and_fresh_full_baseline()
    {
        var stream = Guid.NewGuid();
        var input = Guid.NewGuid();
        var producer = Guid.NewGuid();
        var current = new LocalStateSyncCastScope(1, AuthorityWorldId, stream, input, 2, 2, 1);
        var target = new LocalStateSyncCastScope(1, AuthorityWorldId, stream, input, 2, 3, 1);
        var proof = new LocalStateSyncCastScope(1, AuthorityWorldId, stream, producer, 2, 3, 1);
        Assert.True(current.AllowsActorReplacement(target));
        Assert.True(target.AcceptsReplacementBaseline(proof, producer, true, 0));
        Assert.False(target.AcceptsReplacementBaseline(target, input, true, 0));
        Assert.False(target.AcceptsReplacementBaseline(target, producer, true, 0));
        Assert.False(target.AcceptsReplacementBaseline(proof, Guid.NewGuid(), true, 0));
        Assert.False(target.AcceptsReplacementBaseline(proof, producer, false, 0));
        Assert.False(target.AcceptsReplacementBaseline(proof, producer, true, 50));
        Assert.False(target.AcceptsReplacementBaseline(new(1, AuthorityWorldId, stream, producer, 2, 2, 1), producer, true, 0));
        Assert.False(target.AcceptsReplacementBaseline(new(1, AuthorityWorldId, stream, producer, 2, 3, 2), producer, true, 0));
        Assert.False(target.AcceptsReplacementBaseline(new(1, AuthorityWorldId, stream, producer, 1, 3, 1), producer, true, 0));
        Assert.False(target.AcceptsReplacementBaseline(new(1, AuthorityWorldId, Guid.NewGuid(), producer, 2, 3, 1), producer, true, 0));
        Assert.False(target.AcceptsReplacementBaseline(new(1, AuthorityWorldId + 1, stream, producer, 2, 3, 1), producer, true, 0));
        Assert.False(target.AcceptsReplacementBaseline(new(2, AuthorityWorldId, stream, producer, 2, 3, 1), producer, true, 0));
    }

    [Theory]
    [InlineData(1, 4)]
    [InlineData(2, 4)]
    [InlineData(3, 4)]
    [InlineData(4, 4)]
    [InlineData(4, 18)]
    [InlineData(4, 28)]
    [InlineData(4, 55)]
    [InlineData(4, 104)]
    [InlineData(5, 4)]
    [InlineData(5, 18)]
    [InlineData(5, 28)]
    public void Network_execution_restores_independent_values_and_every_future_tick(int recipe, int anchor)
    {
        using var source = Build("execution-source");
        var actors = source.Services.Resolve<MobaActorRegistry>();
        var ownerId = actors.CopyActorIdsInOrder()[0];
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, ownerId, 1);
        var settings = source.Services.Resolve<LocalStateSyncSkillRecoverySettings>();
        for (var tick = 1; tick <= anchor; tick++) Step(source, tick);
        var stamp = new LocalStateSyncCastStamp(in scope, anchor, 1);
        var rows = Rows(source);
        var captured = LocalStateSyncBattleRosterCut.CaptureFiniteExecution(source, in stamp, rows, settings.Mask);
        var bytes = captured.WriteExecutionNetwork(settings.Fingerprint);
        if (recipe == 4 && anchor is 4 or 55 or 104)
        {
            var receiver = new LocalStateSyncCastScope(2, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, rows[1].ActorId, 1);
            var remoteStamp = new LocalStateSyncCastStamp(in receiver, anchor, 1);
            byte[] ExportRemote(EntitasWorld authority) => LocalStateSyncBattleRosterCut.CaptureFiniteExecution(authority, in remoteStamp, Rows(authority), settings.Mask)
                .WriteCharacterNetwork(settings.Fingerprint, 3, forRecipient: true);
            if (anchor != 55) Assert.Throws<InvalidOperationException>(() => ExportRemote(source));
            if (anchor == 55)
            {
                using var settled = Build("recipient-after-refund");
                for (var tick = 1; tick <= anchor; tick++) Step(settled, tick);
                var registry = settled.Services.Resolve<MobaExecutionContextRegistry>();
                var original = registry.CaptureLifecycleSnapshot();
                Assert.NotEmpty(original);
                var economy = settled.Services.Resolve<MobaSkillEconomyService>();
                var receipt = Assert.Single(economy.CaptureRollbackSnapshot().KillRefunds);
                Assert.Contains(original, node => node.ContextId == receipt.Handle.RootContextId && node.IsEnded);
                var beforeRefund = ExportRemote(settled);
                Assert.Equal(beforeRefund, ExportRemote(settled));
                Assert.Equal(receipt, Assert.Single(economy.CaptureRollbackSnapshot().KillRefunds));
                Assert.Equal(bytes, captured.WriteExecutionNetwork(settings.Fingerprint, forRecipient: true));
                var before = MobaSkillRecoveryExecutionCodec.Decode(MobaSkillRecoveryCharacterCodec.Decode(beforeRefund).Baseline);
                Assert.Empty(before.Receipts);
                Assert.Empty(before.Motion.Baseline.Contexts);
                Assert.Equal(beforeRefund, LocalStateSyncBattleRosterCut.ReadNetwork(beforeRefund, settings.Fingerprint, in remoteStamp, Rows(settled))
                    .WriteCharacterNetwork(settings.Fingerprint, 3));
                Assert.True(economy.TryRefundKillCost(receipt.Handle, ownerId, receipt.SkillId, out var amount));
                Assert.Equal(receipt.AmountRaw, amount.RawValue);
                Assert.False(economy.TryRefundKillCost(receipt.Handle, ownerId, receipt.SkillId, out _));
                var remoteBytes = ExportRemote(settled);
                var projectedBaseline = MobaSkillRecoveryExecutionCodec.Decode(MobaSkillRecoveryCharacterCodec.Decode(remoteBytes).Baseline);
                Assert.Empty(projectedBaseline.Motion.Baseline.Contexts);
                Assert.Empty(projectedBaseline.Receipts);
                Assert.Equal(before.Motion.Baseline.NextRuntimeId, projectedBaseline.Motion.Baseline.NextRuntimeId);
                Assert.Equal(before.Motion.Baseline.NextGeneration, projectedBaseline.Motion.Baseline.NextGeneration);
                Assert.Equal(before.Motion.Baseline.Roles[1].ManaRaw, projectedBaseline.Motion.Baseline.Roles[1].ManaRaw);
                Assert.True(projectedBaseline.Motion.Baseline.Roles[0].ManaRaw > before.Motion.Baseline.Roles[0].ManaRaw);
                Assert.Equal(registry.NextContextId, projectedBaseline.Motion.Baseline.NextContextId);
                Assert.Empty(projectedBaseline.Transactions);
                Assert.Empty(projectedBaseline.Buffs);
                Assert.Empty(projectedBaseline.Runners);
                Assert.Equal(original, registry.CaptureLifecycleSnapshot());
                Assert.Equal(remoteBytes, LocalStateSyncBattleRosterCut.ReadNetwork(remoteBytes, settings.Fingerprint, in remoteStamp, Rows(settled))
                    .WriteCharacterNetwork(settings.Fingerprint, 3));
            }
        }
        Assert.Equal(3, MobaSkillRecoveryMotionCodec.ReadVersion(bytes));
        var payload = MobaSkillRecoveryExecutionCodec.Decode(bytes);
        if (anchor == 4)
        {
            Assert.Equal(recipe == 2 ? 0 : 1, payload.Runners.Length);
            Assert.Equal(recipe == 1 ? 0 : 1, payload.Buffs.Length);
            Assert.Equal(recipe >= 4 ? 1 : 0, payload.Motion.Sources.Length);
            if (recipe != 2)
            {
                Assert.Equal(ownerId, payload.Runners[0].InputActorId);
                Assert.Equal(2, payload.Runners[0].InputSequence);
            }
        }
        var decoded = LocalStateSyncBattleRosterCut.ReadNetwork(bytes, settings.Fingerprint, in stamp, rows);
        Assert.Equal(bytes, decoded.WriteExecutionNetwork(settings.Fingerprint));
        if (recipe == 3 && anchor == 4)
        {
            var legacy = WithNonzeroExecutionPadding(payload);
            Assert.Equal(bytes.Length, legacy.Length);
            Assert.False(bytes.SequenceEqual(legacy));
            var restored = LocalStateSyncBattleRosterCut.ReadNetwork(legacy, settings.Fingerprint, in stamp, rows);
            Assert.Equal(bytes, restored.WriteExecutionNetwork(settings.Fingerprint));
        }
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryExecutionCodec.Decode(bytes[..^1]));
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryExecutionCodec.Decode([.. bytes, 0]));

        var baselineBytes = MobaStateSyncPlayerBaselineCapture.Capture(source.Services, 1, 1, []);
        var projected = rows.Select(row =>
        {
            Assert.True(actors.TryGet(row.ActorId, out var actor));
            return new GatewayStateSyncActorSnapshot(row.ActorId, row.X, row.Y, row.Z, row.Rotation,
                row.VelocityX, row.VelocityZ, row.Hp, row.HpMax, row.TeamId, row.Kind, actor.modelId.Value, 0);
        }).ToArray();
        var envelope = new GatewayStateSyncSkillRecovery(scope.InputGeneration, scope.PlayerId, scope.WorldId,
            scope.Stream, 1, 0, anchor, 1, ownerId, 1, captured.WriteCharacterNetwork(settings.Fingerprint, 3));
        var raw = new GatewayStateSyncSnapshot(scope.WorldId, anchor, 0, true, projected, 1,
            usesFixedBaseline: true, stateStreamGeneration: scope.Stream, snapshotId: 1,
            playerSkillBaseline: baselineBytes, skillRecovery: envelope);
        var materialized = new MobaAuthoritativeSnapshotState().Apply(in raw);
        var committed = LocalStateSyncBattleRosterCut.ReadCommittedNetwork(in raw, in materialized, in scope,
            source.Services.Resolve<MobaConfigDatabase>(), settings.Fingerprint, settings.Mask, FirstSlot, SecondSlot);
        /* 正式 v5 信封不等于移动域齐备；内层 v3 执行截面不能成为移动预测基线。 */
        Assert.Throws<InvalidOperationException>(() => LocalStateSyncBattleRosterCut.ReadCommittedNetwork(
            in raw, in materialized, in scope, source.Services.Resolve<MobaConfigDatabase>(),
            settings.Fingerprint, settings.Mask, FirstSlot, SecondSlot, requireMovement: true));
        var cut = committed.Cut;
        Assert.Equal(bytes, cut.Roster.WriteExecutionNetwork(settings.Fingerprint));

        if (recipe == 4 && anchor == 4)
        foreach (var defect in new[] { "duplicate-blackboard", "bad-blackboard-kind", "missing-receipt-context",
            "duplicate-receipt", "wrong-retain", "missing-order", "wrong-config", "bad-buff-time", "wrong-hud-generation",
            "wrong-input-owner", "wrong-input-version", "wrong-input-sequence", "wrong-input-frame", "wrong-definition" })
        {
            var invalid = MobaSkillRecoveryExecutionCodec.Decode(bytes);
            switch (defect)
            {
                case "duplicate-blackboard": invalid.Runtimes[0].Blackboard = [invalid.Runtimes[0].Blackboard[0], invalid.Runtimes[0].Blackboard[0]]; break;
                case "bad-blackboard-kind": invalid.Runtimes[0].Blackboard[0].Kind = int.MaxValue; break;
                case "missing-receipt-context": invalid.Receipts[0].RootContextId = long.MaxValue; break;
                case "duplicate-receipt": invalid.Receipts = [invalid.Receipts[0], invalid.Receipts[0]]; break;
                case "wrong-retain": invalid.Retains[0].Generation++; break;
                case "missing-order": invalid.Continuous = []; break;
                case "wrong-config": invalid.Buffs[0].ConfigurationFingerprint = "invalid"; break;
                case "bad-buff-time": invalid.Buffs[0].ElapsedRaw = long.MaxValue; break;
                case "wrong-hud-generation": invalid.Hud[0].TargetVersion++; break;
                case "wrong-input-owner": invalid.Runners[0].InputActorId++; break;
                case "wrong-input-version": invalid.Runners[0].InputEntityVersion++; break;
                case "wrong-input-sequence": invalid.Runners[0].InputSequence = 0; break;
                case "wrong-input-frame": invalid.Runners[0].InputFrame++; break;
                case "wrong-definition": invalid.Runners[0].DefinitionRevision = "invalid"; break;
            }
            EntitasWorld? rejectedWorld = null;
            using var rejected = new LocalStateSyncBattleCastWorld(in scope, Delta, () =>
            {
                rejectedWorld = Build("execution-reject-" + defect);
                return rejectedWorld;
            }, projectileMask: settings.Mask);
            var failure = Xunit.Record.Exception(() =>
            {
                var malformed = LocalStateSyncBattleRosterCut.ReadNetwork(MemoryPackSerializer.Serialize(invalid),
                    settings.Fingerprint, in stamp, rows);
                rejected.Restore(new LocalStateSyncBattleCastCut(anchor, cut.Actor, cut.Economy,
                    projectile: malformed.Flight, roster: malformed));
            });
            Assert.True(failure != null, "Invalid execution state accepted: " + defect);
            if (rejectedWorld != null)
            {
                Assert.Equal(0, rejectedWorld.Services.Resolve<IFrameTime>().Frame.Value);
                Assert.Empty(rejectedWorld.Services.Resolve<MobaContinuousManager>().GetAllContinuous());
            }
        }
        var future = new Dictionary<int, byte[]>();
        for (var tick = anchor + 1; tick <= 170; tick++)
        {
            Step(source, tick);
            future.Add(tick, Capture(source, tick));
        }
        Assert.Empty(source.Services.Resolve<MobaContinuousManager>().GetAllContinuous());
        source.Dispose();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var candidate = new LocalStateSyncBattleCastWorld(in scope, Delta, () => Build("execution-candidate"), projectileMask: settings.Mask);
            candidate.Restore(cut);
            var replica = Assert.IsType<EntitasWorld>(candidate.ProjectionWorld);
            foreach (var tick in future.Keys.Order())
            {
                SkillInputEvent? input = null;
                if (tick == 102)
                {
                    replica.Services.Resolve<MobaSkillEconomyService>().ResetOwnSkillCooldowns(ownerId);
                    input = Command(tick);
                }
                Assert.True(candidate.TryStep(tick, input, out _));
                Assert.Equal(future[tick], Capture(replica, tick));
            }
        }

        EntitasWorld Build(string id) => BattleWorld.Build(id, includeOpponent: true, executionRecipe: recipe);
        byte[] Capture(EntitasWorld world, int tick)
        {
            var next = new LocalStateSyncCastStamp(in scope, tick, tick);
            return LocalStateSyncBattleRosterCut.CaptureFiniteExecution(world, in next, Rows(world), settings.Mask)
                .WriteCharacterNetwork(settings.Fingerprint, 3);
        }
        void Step(EntitasWorld world, int tick)
        {
            ((FrameTime)world.Services.Resolve<IFrameTime>()).StepTo(new FrameIndex(tick), Delta);
            if (tick == 2 || tick == 102)
            {
                world.Services.Resolve<MobaSkillEconomyService>().ResetOwnSkillCooldowns(ownerId);
                var input = Command(tick);
                var identity = new MobaSummonInputIdentity(ownerId, 1, tick, tick);
                var result = world.Services.Resolve<SkillCastCoordinator>().TryHandleInputResult(ownerId, in input,
                    0, in identity);
                Assert.True(result.Success, result.Code + ": " + result.Message);
            }
            world.Tick(Delta);
        }
        SkillInputEvent Command(int tick) => new(FirstSlot, SkillInputPhase.Press,
            aimPos: new Vec3(100, 0, 120), aimDir: Vec3.Forward, targetFrame: tick, inputSequence: tick, entityVersion: 1);
        GatewayStateSyncActorSnapshot[] Rows(EntitasWorld world) => world.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder().Select(id =>
        {
            Assert.True(world.Services.Resolve<MobaActorRegistry>().TryGet(id, out var actor));
            var transform = actor.transform.Value; var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
            return new GatewayStateSyncActorSnapshot(id, transform.Position.X, transform.Position.Y, transform.Position.Z,
                (float)Math.Atan2(transform.Forward.X, transform.Forward.Z), actor.motion.State.Velocity.X, actor.motion.State.Velocity.Z,
                hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, actor.skillLoadout.HeroId, id == ownerId ? 1 : 2);
        }).ToArray();
    }

    [Theory]
    [InlineData("closed")]
    [InlineData("active")]
    [InlineData("target")]
    [InlineData("parent")]
    [InlineData("root")]
    [InlineData("owner")]
    [InlineData("missing")]
    public void Recipient_projection_requires_closed_remote_history(string scenario)
    {
        using var world = BattleWorld.Build("recipient", includeOpponent: true, executionRecipe: 4);
        ((FrameTime)world.Services.Resolve<IFrameTime>()).StepTo(new FrameIndex(1), Delta);
        world.Tick(Delta);
        var actors = world.Services.Resolve<MobaActorRegistry>();
        var ids = actors.CopyActorIdsInOrder();
        var local = ids[0]; var remote = ids[1];
        var settings = world.Services.Resolve<LocalStateSyncSkillRecoverySettings>();
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, local, 1);
        var stamp = new LocalStateSyncCastStamp(in scope, 1, 1);
        var registry = world.Services.Resolve<MobaExecutionContextRegistry>();
        var history = registry.Create(new MobaExecutionContextCreateRequest(MobaExecutionKind.SkillCast, 1, remote,
            scenario == "target" ? local : remote, frame: 1));
        if (scenario != "active") Assert.True(registry.End(history.ContextId, (int)MobaExecutionEndReason.Completed, 1));
        var child = registry.Create(new MobaExecutionContextCreateRequest(MobaExecutionKind.SkillPhase, 1, remote, remote,
            parentContextId: scenario == "missing" ? long.MaxValue : history.ContextId, frame: 1));
        Assert.True(registry.End(child.ContextId, (int)MobaExecutionEndReason.Completed, 1));
        var retained = registry.Create(new MobaExecutionContextCreateRequest(MobaExecutionKind.SkillCast, 1, local, local,
            parentContextId: scenario == "parent" ? child.ContextId : 0, rootContextId: scenario == "root" ? child.ContextId : 0,
            ownerContextId: scenario == "owner" ? child.ContextId : 0, frame: 1));
        Assert.True(registry.End(retained.ContextId, (int)MobaExecutionEndReason.Completed, 1));
        var rows = ids.Select(id =>
        {
            Assert.True(actors.TryGet(id, out var actor));
            var transform = actor.transform.Value; var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
            return new GatewayStateSyncActorSnapshot(id, transform.Position.X, transform.Position.Y, transform.Position.Z,
                (float)Math.Atan2(transform.Forward.X, transform.Forward.Z), actor.motion.State.Velocity.X, actor.motion.State.Velocity.Z,
                hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, actor.skillLoadout.HeroId, id == local ? 1 : 2);
        }).ToArray();
        var cut = LocalStateSyncBattleRosterCut.CaptureFiniteExecution(world, in stamp, rows, settings.Mask);
        Assert.Throws<InvalidOperationException>(() => cut.WriteCharacterNetwork(settings.Fingerprint, 3));
        byte[] Project() => cut.WriteCharacterNetwork(settings.Fingerprint, 3, forRecipient: true);
        if (scenario != "closed") Assert.Throws<InvalidOperationException>(() => Project());
        else
        {
            var baseline = MobaSkillRecoveryExecutionCodec.Decode(MobaSkillRecoveryCharacterCodec.Decode(Project()).Baseline).Motion.Baseline;
            Assert.Equal(retained.ContextId, Assert.Single(baseline.Contexts).ContextId);
            Assert.Equal(registry.NextContextId, baseline.NextContextId);
            Assert.True(registry.TryGet(history.ContextId, out _));
            Assert.Throws<InvalidOperationException>(() => cut.WriteCharacterNetwork(settings.Fingerprint, 3));
        }
    }

    [Theory]
    [InlineData("closed")]
    [InlineData("active")]
    [InlineData("target")]
    [InlineData("dependent")]
    [InlineData("unknown")]
    [InlineData("cleanup")]
    [InlineData("reused")]
    [InlineData("late")]
    [InlineData("restored")]
    public void Recipient_projection_requires_proven_replaced_history(string scenario)
    {
        using var world = BattleWorld.Build("retired", includeOpponent: true, executionRecipe: 4);
        var time = (FrameTime)world.Services.Resolve<IFrameTime>();
        time.StepTo(new FrameIndex(1), Delta);
        world.Tick(Delta);
        var actors = world.Services.Resolve<MobaActorRegistry>();
        var ids = actors.CopyActorIdsInOrder();
        var local = ids[0]; var remote = ids[1];
        Assert.True(actors.TryGet(remote, out var previous));
        var registry = world.Services.Resolve<MobaExecutionContextRegistry>();
        var source = scenario == "unknown" ? remote + 100 : remote;
        var history = registry.Create(new MobaExecutionContextCreateRequest(MobaExecutionKind.SkillCast, 1, source,
            scenario == "target" ? local : source, frame: 1));
        if (scenario != "active") Assert.True(registry.End(history.ContextId, (int)MobaExecutionEndReason.Completed, 1));
        var retained = registry.Create(new MobaExecutionContextCreateRequest(MobaExecutionKind.SkillCast, 1, local, local,
            ownerContextId: scenario == "dependent" ? history.ContextId : 0, frame: 1));
        Assert.True(registry.End(retained.ContextId, (int)MobaExecutionEndReason.Completed, 1));
        Assert.True(ActorLifecycleRequests.RequestDespawn(previous, 1,
            scenario == "cleanup" ? ActorDespawnReason.SceneCleanup : ActorDespawnReason.HeroReplaced, local));
        time.StepTo(new FrameIndex(2), Delta);
        world.Tick(Delta);
        Assert.False(actors.Contains(remote));
        Assert.False(previous.isEnabled);
        if (scenario == "reused")
        {
            actors.Register(remote, new ActorEntity());
            actors.Unregister(remote);
        }
        if (scenario == "late")
        {
            var later = registry.Create(new MobaExecutionContextCreateRequest(MobaExecutionKind.SkillCast, 1, remote, remote, frame: 1));
            Assert.True(registry.End(later.ContextId, (int)MobaExecutionEndReason.Completed, 1));
        }
        if (scenario == "restored") registry.RestoreLocalRegistry(registry.CaptureLifecycleSnapshot(), registry.NextContextId);
        var settings = world.Services.Resolve<LocalStateSyncSkillRecoverySettings>();
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, local, 1);
        var stamp = new LocalStateSyncCastStamp(in scope, 2, 2);
        Assert.True(actors.TryGet(local, out var actor));
        var transform = actor.transform.Value; var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
        var row = new GatewayStateSyncActorSnapshot(local, transform.Position.X, transform.Position.Y, transform.Position.Z,
            (float)Math.Atan2(transform.Forward.X, transform.Forward.Z), actor.motion.State.Velocity.X, actor.motion.State.Velocity.Z,
            hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, actor.skillLoadout.HeroId, 1);
        var cut = LocalStateSyncBattleRosterCut.CaptureFiniteExecution(world, in stamp, new[] { row }, settings.Mask);
        byte[] Project() => cut.WriteCharacterNetwork(settings.Fingerprint, 3, forRecipient: true);
        if (scenario != "closed") Assert.Throws<InvalidOperationException>(() => Project());
        else
        {
            var baseline = MobaSkillRecoveryExecutionCodec.Decode(MobaSkillRecoveryCharacterCodec.Decode(Project()).Baseline).Motion.Baseline;
            Assert.Equal(retained.ContextId, Assert.Single(baseline.Contexts).ContextId);
            Assert.Equal(registry.NextContextId, baseline.NextContextId);
            Assert.True(registry.TryGet(history.ContextId, out _));
            Assert.Throws<InvalidOperationException>(() => cut.WriteCharacterNetwork(settings.Fingerprint, 3));
        }
    }

    private static byte[] WithNonzeroExecutionPadding(MobaSkillRecoveryPayloadV3 payload)
    {
        var baseline = payload.Motion.Baseline;
        MarkGap(baseline.Contexts, nameof(MobaSkillRecoveryContext.IsEnded), sizeof(bool), nameof(MobaSkillRecoveryContext.TriggerId));
        MarkGap(baseline.Contexts, nameof(MobaSkillRecoveryContext.CombatFlags), sizeof(int));
        MarkGap(baseline.Roles[0].Slots, nameof(MobaSkillRecoverySlot.Initialized), sizeof(bool));
        MarkGap(payload.Retains, nameof(MobaSkillRecoveryRetain.Generation), sizeof(int), nameof(MobaSkillRecoveryRetain.RootContextId));
        MarkGap(payload.Retains, nameof(MobaSkillRecoveryRetain.ChildKind), sizeof(int), nameof(MobaSkillRecoveryRetain.ChildId));
        MarkGap(payload.Retains, nameof(MobaSkillRecoveryRetain.ConfigId), sizeof(int));
        MarkGap(payload.Transactions, nameof(MobaSkillRecoveryTransaction.Generation), sizeof(int), nameof(MobaSkillRecoveryTransaction.RootContextId));
        MarkGap(payload.Transactions, nameof(MobaSkillRecoveryTransaction.RefundBeforeCommit), sizeof(bool), nameof(MobaSkillRecoveryTransaction.CooldownMs));
        MarkGap(payload.Receipts, nameof(MobaSkillRecoveryReceipt.Generation), sizeof(int), nameof(MobaSkillRecoveryReceipt.RootContextId));
        MarkGap(payload.Receipts, nameof(MobaSkillRecoveryReceipt.ResourceType), sizeof(int), nameof(MobaSkillRecoveryReceipt.AmountRaw));
        return MemoryPackSerializer.Serialize(payload);

        static void MarkGap<T>(T[] entries, string previous, int width, string? next = null) where T : unmanaged
        {
            Assert.NotEmpty(entries);
            var stride = Unsafe.SizeOf<T>();
            var start = Marshal.OffsetOf<T>(previous).ToInt32() + width;
            var end = next == null ? stride : Marshal.OffsetOf<T>(next).ToInt32();
            var bytes = MemoryMarshal.AsBytes(entries.AsSpan());
            for (var offset = 0; offset < bytes.Length; offset += stride)
            {
                var gap = bytes.Slice(offset + start, end - start);
                Assert.All(gap.ToArray(), value => Assert.Equal((byte)0, value));
                gap.Fill(0xA5);
            }
        }
    }
}
