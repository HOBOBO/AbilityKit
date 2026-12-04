using System;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Battle;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using NUnit.Framework;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class BattlePlayerLoadoutStoreTests
    {
        [TestCase(BattleSyncMode.Lockstep, true, false)]
        [TestCase(BattleSyncMode.SnapshotAuthority, true, true)]
        [TestCase(BattleSyncMode.SnapshotAuthority, false, false)]
        public void NetworkGm_SeparatesOptionalToolsFromLocalMutations(
            BattleSyncMode mode, bool enabled, bool canReplace)
        {
            var context = BattleContext.Rent();
            var session = new AbilityKit.Game.Battle.BattleLogicSession(new BattleLogicSessionOptions
            {
                WorldId = new AbilityKit.Ability.World.Abstractions.WorldId("gm-query"),
                PlayerId = "player-a",
                AutoCreateWorld = false,
                AutoJoin = false,
            });
            try
            {
                context.Plan = BattleStartPlanBuilder.ForWorld("gm-query", "battle", "gm-client", "player-a", 30, 0)
                    .WithHostMode(BattleHostMode.GatewayRemote)
                    .WithSync(mode, BattleViewEventSourceMode.SnapshotOnly)
                    .WithGmTools(enabled).Build();
                context.Session = session;
                context.ApplyLocalActorIdentity(7);
                var debug = new BattleLocalDebugController(() => context, () => null);
                Assert.That(debug.CanSubmitNetworkGm, Is.EqualTo(enabled));
                Assert.That(debug.CanReplaceHero, Is.EqualTo(canReplace));
                Assert.That(debug.IsAvailable, Is.False);
                Assert.That(debug.TrySwitchControl(out _), Is.False);
                Assert.That(debug.TryToggleEnemyAi(out _), Is.False);
                Assert.That(debug.TryIncreaseHeroLevel(out _), Is.False);
                if (enabled && !canReplace)
                {
                    Assert.That(debug.TryReplaceHero(1002, out var reason), Is.False);
                    StringAssert.Contains("不支持战斗中切英雄", reason);
                }
                context.SetGameplayInputBlocked(BattleGameplayInputBlockReason.AuthoritativeRecovery, true);
                Assert.That(debug.TryResetCooldowns(out _), Is.False);
                Assert.That(debug.CanSubmitNetworkGm, Is.False);
            }
            finally
            {
                BattleContext.Return(context);
                session.Dispose();
            }
        }

        [Test]
        public void LocalGm_BlockedSubmissionDoesNotReportSuccess()
        {
            var context = CreateContext(CreateLoadout("player-a", 1001, 1));
            var session = new AbilityKit.Game.Battle.BattleLogicSession(new BattleLogicSessionOptions
            {
                WorldId = new AbilityKit.Ability.World.Abstractions.WorldId("loadout-store-test"),
                PlayerId = "player-a", AutoCreateWorld = false, AutoJoin = false,
            });
            try
            {
                context.Session = session;
                context.SetGameplayInputBlocked(BattleGameplayInputBlockReason.PauseRecovery, true);
                var debug = new BattleLocalDebugController(() => context, () => null);
                Assert.That(debug.TrySetPosition(new AbilityKit.Core.Mathematics.Vec3(1, 0, 1), out var message), Is.False);
                StringAssert.Contains("提交失败", message);
                Assert.That(context.RuntimePlayerLoadoutRevision, Is.Zero);
            }
            finally
            {
                BattleContext.Return(context);
                session.Dispose();
            }
        }

        [Test]
        public void Apply_ReplacesHeroAndPreservesSpawnMetadata()
        {
            var store = new BattlePlayerLoadoutStore();
            var startup = new[]
            {
                CreateLoadout("Player-A", heroId: 100, spawnIndex: 3)
            };
            var changed = CreateChange("player-a", actorId: 42, heroId: 200, level: 0);

            var applied = store.Apply(in changed, startup);
            var effective = store.BuildEffective(startup);

            Assert.That(applied, Is.True);
            Assert.That(store.Revision, Is.EqualTo(1));
            Assert.That(effective[0].HeroId, Is.EqualTo(200));
            Assert.That(effective[0].Level, Is.EqualTo(1));
            Assert.That(effective[0].SpawnIndex, Is.EqualTo(3));
            Assert.That(effective[0].SpawnX, Is.EqualTo(10f));
            Assert.That(effective[0].BrainId, Is.EqualTo(9));
            Assert.That(effective[0].EnableBrainOnSpawn, Is.False);
        }

        [Test]
        public void Apply_ConsecutiveChangesPreserveMetadataAndAdvanceRevision()
        {
            var store = new BattlePlayerLoadoutStore();
            var startup = new[] { CreateLoadout("player-a", heroId: 100, spawnIndex: 5) };
            var first = CreateChange("player-a", actorId: 41, heroId: 200, level: 2);
            var second = CreateChange("PLAYER-A", actorId: 42, heroId: 300, level: 4);

            store.Apply(in first, startup);
            store.Apply(in second, startup);
            var effective = store.BuildEffective(startup);

            Assert.That(store.Revision, Is.EqualTo(2));
            Assert.That(effective[0].HeroId, Is.EqualTo(300));
            Assert.That(effective[0].Level, Is.EqualTo(4));
            Assert.That(effective[0].SpawnIndex, Is.EqualTo(5));
        }

        [Test]
        public void InvalidChangeAndClear_DoNotLeakRuntimeState()
        {
            var store = new BattlePlayerLoadoutStore();
            var startup = new[] { CreateLoadout("player-a", heroId: 100, spawnIndex: 1) };
            var invalid = CreateChange(string.Empty, actorId: 0, heroId: 200, level: 2);
            var valid = CreateChange("player-a", actorId: 42, heroId: 300, level: 3);

            Assert.That(store.Apply(in invalid, startup), Is.False);
            Assert.That(store.Revision, Is.Zero);
            store.Apply(in valid, startup);
            store.Clear();
            var effective = store.BuildEffective(startup);

            Assert.That(store.Revision, Is.Zero);
            Assert.That(effective[0].HeroId, Is.EqualTo(100));
        }

        [Test]
        public void PoolReturn_ClearsLoadoutOverridesAndRevision()
        {
            var startup = CreateLoadout("player-a", heroId: 100, spawnIndex: 1);
            var changed = CreateChange("player-a", actorId: 42, heroId: 300, level: 3);
            var context = CreateContext(startup);

            context.ApplyPlayerHeroChanged(in changed);
            Assert.That(context.RuntimePlayerLoadoutRevision, Is.EqualTo(1));
            Assert.That(context.BuildEffectivePlayerLoadouts()[0].HeroId, Is.EqualTo(300));
            BattleContext.Return(context);

            var reused = BattleContext.Rent();
            try
            {
                reused.Plan = CreatePlan(startup);

                Assert.That(reused.RuntimePlayerLoadoutRevision, Is.Zero);
                Assert.That(reused.BuildEffectivePlayerLoadouts()[0].HeroId, Is.EqualTo(100));
            }
            finally
            {
                BattleContext.Return(reused);
            }
        }

        private static BattleContext CreateContext(params MobaPlayerLoadout[] players)
        {
            var context = BattleContext.Rent();
            context.Plan = CreatePlan(players);
            return context;
        }

        private static BattleStartPlan CreatePlan(params MobaPlayerLoadout[] players)
        {
            var playerId = new PlayerId("player-a");
            var launchSpec = new MobaBattleLaunchSpec(
                battleId: "loadout-store-test",
                matchId: "loadout-store-test",
                worldId: "loadout-store-test",
                worldType: "battle",
                clientId: "loadout-store-test-client",
                localPlayerId: playerId,
                mapId: 1,
                gameplayId: 1,
                ruleSetId: 0,
                configVersion: 0,
                protocolVersion: 0,
                randomSeed: 1,
                tickRate: 30,
                inputDelayFrames: 0,
                launchMode: MobaBattleLaunchMode.ViewFastEnter,
                syncMode: MobaBattleLaunchSyncMode.FrameSync,
                authorityMode: MobaBattleLaunchAuthorityMode.LocalAuthority,
                players: players,
                enterGamePayload: Array.Empty<byte>());

            return BattleStartPlanBuilder
                .ForWorld(
                    "loadout-store-test",
                    "battle",
                    "loadout-store-test-client",
                    playerId.Value,
                    tickRate: 30,
                    inputDelayFrames: 0)
                .WithHostMode(BattleHostMode.Local)
                .WithLaunchSpec(in launchSpec)
                .Build();
        }

        [Test]
        public void CompleteBaseline_IsIdempotentTracksIdentityAndClearsMissingPlayers()
        {
            var store = new BattlePlayerLoadoutStore();
            var startup = new[] { CreateLoadout("A", 100, 3), CreateLoadout("B", 101, 4) };
            var binding = new MobaStateSyncPlayerBinding { PlayerId = "A", ActorId = 10, EntityVersion = 1,
                TeamId = 1, HeroId = 200, AttributeTemplateId = 20, Level = 2, BasicAttackSkillId = 30,
                BasicAttackSlot = 3, Slots = new[] { 1, 2, 6 }, SkillIds = new[] { 40, 41, 45 } };
            Assert.That(store.ApplyComplete(new[] { binding }, startup), Is.True);
            Assert.That(store.Revision, Is.EqualTo(1));
            Assert.That(store.BuildEffective(startup).Length, Is.EqualTo(1));
            Assert.That(store.BuildEffective(startup)[0].SkillIds, Is.EqualTo(new[] { 40, 41 }));
            Assert.That(store.ApplyComplete(new[] { binding }, startup), Is.False);
            Assert.That(store.Revision, Is.EqualTo(1));
            binding.ActorId = 11;
            Assert.That(store.ApplyComplete(new[] { binding }, startup), Is.True);
            binding.EntityVersion = 2;
            Assert.That(store.ApplyComplete(new[] { binding }, startup), Is.True);
            Assert.That(store.Revision, Is.EqualTo(3));
            Assert.That(store.ApplyComplete(Array.Empty<MobaStateSyncPlayerBinding>(), startup), Is.True);
            Assert.That(store.BuildEffective(startup), Is.Empty);
        }

        private static MobaPlayerLoadout CreateLoadout(
            string playerId,
            int heroId,
            int spawnIndex)
        {
            return new MobaPlayerLoadout(
                new PlayerId(playerId),
                teamId: 1,
                heroId: heroId,
                attributeTemplateId: 20,
                level: 1,
                basicAttackSkillId: 30,
                skillIds: new[] { 40, 41 },
                spawnIndex: spawnIndex,
                unitSubType: 2,
                mainType: 3,
                hasSpawnPosition: 1,
                spawnX: 10f,
                spawnY: 11f,
                spawnZ: 12f,
                brainId: 9,
                enableBrainOnSpawn: false);
        }

        private static MobaPlayerHeroChangedSnapshotEntry CreateChange(
            string playerId,
            int actorId,
            int heroId,
            int level)
        {
            return new MobaPlayerHeroChangedSnapshotEntry(
                playerId,
                previousActorId: actorId - 1,
                actorId: actorId,
                teamId: 2,
                heroId: heroId,
                attributeTemplateId: 21,
                level: level,
                basicAttackSkillId: 31,
                skillIds: new[] { 42, 43 });
        }
    }
}
