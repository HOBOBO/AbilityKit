using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Components;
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
