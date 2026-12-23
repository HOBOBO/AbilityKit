using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Game.Battle;
using AbilityKit.Game.Battle.Presentation.Features.Settlement;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Battle.Shared.Assets;
using AbilityKit.Game.Flow;
using AbilityKit.Protocol.Moba;
using AbilityKit.Core.Logging;
using AbilityKit.Core.Snapshots.Routing;
using NUnit.Framework;
using UnityEngine;
using BattleLogicSessionOptions = AbilityKit.Game.Battle.BattleLogicSessionOptions;
using BattleViewEventSourceMode = AbilityKit.Game.Flow.BattleViewEventSourceMode;
using FrameSnapshotDispatcher = AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher;
using GamePhaseContext = AbilityKit.Game.Flow.GamePhaseContext;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class BattleGameplayPresentationTests
    {
        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void BattleLogicHost_RegistersTraceOnlyWhenRequested(bool scanAll, bool enableTrace)
        {
            var options = new BattleLogicSessionOptions
            {
                ScanAllLoadedAssemblies = scanAll,
                ScanAssemblies = new[] { typeof(BattleLogicSession).Assembly, typeof(MobaTraceAdapterModule).Assembly },
                EnableTraceDiagnostics = enableTrace,
            };
            using var services = new MobaBattleLogicRuntimeFactory().CreateWorldServices(options).Build();
            Assert.AreEqual(enableTrace, services.IsRegistered(typeof(MobaTraceRegistry)));
        }

        [TestCase(BattleSyncMode.Lockstep, false)]
        [TestCase(BattleSyncMode.Lockstep, true)]
        [TestCase(BattleSyncMode.SnapshotAuthority, false)]
        [TestCase(BattleSyncMode.SnapshotAuthority, true)]
        public void SessionWorldHost_RegistersTraceOnlyWhenRequested(BattleSyncMode syncMode, bool enableTrace)
        {
            var launch = CreatePlan("trace-choice").GetCanonicalLaunchSpec();
            var plan = BattleStartPlanBuilder.ForWorld(launch.WorldId, launch.WorldType, launch.ClientId, launch.LocalPlayerId.Value, 30, 0)
                .WithSync(syncMode, BattleViewEventSourceMode.SnapshotOnly)
                .WithLaunchSpec(in launch)
                .WithTraceDiagnostics(enableTrace)
                .Build();
            var options = SessionMobaWorldBootstrapFactory.CreateWorldOptions(plan, new WorldId(plan.World.WorldId));
            using var services = options.ServiceBuilder.Build();
            Assert.AreEqual(enableTrace, services.IsRegistered(typeof(MobaTraceRegistry)));
        }

        [Test]
        public void EndedSnapshot_ProjectsResultWithoutLogicWorld()
        {
            var state = NewState();
            state.Apply(new GameplayClockData(1, GameplayClockPhase.Ended, 120000, 30000));
            state.Apply(new GameplayMatchData(1, GameplayClockPhase.Ended, 4, 2, 1, 2700, "score"));

            var summary = BattleEndSummaryProjector.Build(state);

            Assert.IsTrue(state.HasAuthoritativeResult);
            Assert.IsTrue(summary.HasAuthoritativeResult);
            Assert.AreEqual(1, summary.WinningTeamId);
            Assert.AreEqual(4, summary.Team1Score);
            Assert.AreEqual(90, summary.MatchDurationSeconds);
            Assert.AreEqual(2, summary.Players.Count);
            Assert.IsTrue(summary.LocalPlayerVictory);
            Assert.IsTrue(summary.Players.Single(p => p.PlayerId == "p1").IsLocalPlayer);
        }

        [Test]
        public void DrawAndNextBattle_DoNotRetainPreviousResult()
        {
            var state = NewState();
            state.Apply(new GameplayMatchData(1, GameplayClockPhase.Ended, 3, 3, 0, 900, "timeout"));
            var draw = BattleEndSummaryProjector.Build(state);
            Assert.IsTrue(draw.HasAuthoritativeResult);
            Assert.IsFalse(draw.LocalPlayerVictory);
            Assert.AreEqual(0, draw.WinningTeamId);

            state.Reset();
            state.SetLaunch(2, Array.Empty<MobaPlayerLoadout>(), "p3");
            Assert.IsFalse(state.HasEndedMatch);
            Assert.IsFalse(state.HasClock);
            Assert.IsEmpty(state.Players);
            Assert.IsFalse(BattleEndSummaryProjector.Build(state).HasAuthoritativeResult);
        }

        [Test]
        public void ModeResult_CanCompleteBattleWithoutDeathmatchSnapshot()
        {
            var state = new BattleGameplayPresentationState();
            state.SetLaunch(2, Array.Empty<MobaPlayerLoadout>(), "p1", matchId: "match-b");

            Assert.IsFalse(state.TryApplyAuthoritativeResult(2, "match-a", 10));
            Assert.IsTrue(state.TryApplyAuthoritativeResult(2, "match-b", 10));
            Assert.IsTrue(state.HasAuthoritativeResult);
            Assert.IsFalse(state.Deathmatch.HasMatch);

            state.Reset();
            Assert.IsFalse(state.HasAuthoritativeResult);
        }

        [Test]
        public void GameplayHud_ResetAndRebindClearPreviousMatchViews()
        {
            var root = new GameObject("GameplayHudRoot", typeof(RectTransform));
            var module = new TeamDeathmatchHudModule();
            var first = NewState();
            try
            {
                module.Bind((RectTransform)root.transform, first);
                module.SetLocalActorId(12);
                first.Apply(new GameplayClockData(1, GameplayClockPhase.Running, 90000, 30000));
                first.Apply(new GameplayMatchData(1, GameplayClockPhase.Running, 2, 1, 0, 0, null));
                first.Apply(new[] { new GameplayRespawnData(12, 5000) });
                Assert.IsTrue(root.transform.Find("MatchClock").gameObject.activeSelf);
                Assert.IsTrue(root.transform.Find("MatchState").gameObject.activeSelf);
                Assert.IsTrue(root.transform.Find("RespawnClock").gameObject.activeSelf);

                first.Reset();
                Assert.IsFalse(root.transform.Find("MatchClock").gameObject.activeSelf);
                Assert.IsFalse(root.transform.Find("MatchState").gameObject.activeSelf);
                Assert.IsFalse(root.transform.Find("RespawnClock").gameObject.activeSelf);

                var second = NewState();
                module.Bind((RectTransform)root.transform, second);
                first.Apply(new GameplayClockData(1, GameplayClockPhase.Running, 90000, 10000));
                Assert.IsFalse(root.transform.Find("MatchClock").gameObject.activeSelf);
                second.Apply(new GameplayClockData(1, GameplayClockPhase.Running, 90000, 20000));
                Assert.IsTrue(root.transform.Find("MatchClock").gameObject.activeSelf);
            }
            finally
            {
                module.Dispose();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void OtherGameplaySnapshot_IsIgnored()
        {
            var state = NewState();
            state.Apply(new GameplayClockData(2, GameplayClockPhase.Ended, 1000, 0));
            state.Apply(new GameplayMatchData(2, GameplayClockPhase.Ended, 1, 0, 1, 30, "score"));

            Assert.IsFalse(state.HasClock);
            Assert.IsFalse(state.HasMatch);
        }

        [Test]
        public void SameGameplay_NewMatchRejectsOldAndOutOfOrderSnapshots()
        {
            var state = new BattleGameplayPresentationState();
            state.SetLaunch(1, Array.Empty<MobaPlayerLoadout>(), "p1", matchId: "match-b");
            state.Apply(new GameplayMatchData(1, GameplayClockPhase.Ended, 9, 1, 1, 90,
                "score", "match-a", 90));
            state.Apply(new GameplayClockData(1, GameplayClockPhase.Ended, 90000, 0,
                "match-a", 90));
            Assert.IsFalse(state.HasMatch);
            Assert.IsFalse(state.HasClock);

            state.Apply(new GameplayMatchData(1, GameplayClockPhase.Running, 2, 1, 0, 0,
                null, "match-b", 100));
            state.Apply(new GameplayClockData(1, GameplayClockPhase.Running, 90000, 30000,
                "match-b", 100));
            state.Apply(new GameplayMatchData(1, GameplayClockPhase.Ended, 9, 1, 1, 90,
                "score", "match-b", 99));
            state.Apply(new GameplayClockData(1, GameplayClockPhase.Ended, 90000, 0,
                "match-b", 99));

            Assert.AreEqual(GameplayClockPhase.Running, state.Match.Phase);
            Assert.AreEqual(2, state.Match.Team1Score);
            Assert.AreEqual(30000, state.Clock.RemainingMilliseconds);

            state.Apply(new GameplayMatchData(1, GameplayClockPhase.Ended, 2, 1, 1, 101,
                "score", "match-b", 101));
            state.Apply(new GameplayClockData(1, GameplayClockPhase.Running, 90000, 10000,
                "match-b", 100));
            Assert.AreEqual(30000, state.Clock.RemainingMilliseconds);
        }

        [Test]
        public void Reconnect_CurrentEndedSnapshotsRebuildSettlementWithoutLogicWorld()
        {
            var state = NewState();
            state.Reset();
            state.SetLaunch(1, Array.Empty<MobaPlayerLoadout>(), "p1", matchId: "match-b");
            state.Apply(new GameplayMatchData(1, GameplayClockPhase.Ended, 5, 2, 1, 2700,
                "score_limit", "match-b", 2700));
            state.Apply(new GameplayClockData(1, GameplayClockPhase.Ended, 120000, 30000,
                "match-b", 2700));

            var summary = BattleEndSummaryProjector.Build(state);
            Assert.IsTrue(summary.HasAuthoritativeResult);
            Assert.AreEqual(5, summary.Team1Score);
            Assert.AreEqual(90, summary.MatchDurationSeconds);
            Assert.AreEqual("match-b", state.MatchId);
            Assert.AreEqual("match-b", summary.MatchId);
        }

        [Test]
        public void DispatcherReplacement_PreservesSameMatchAndResetsNewMatch()
        {
            var context = BattleContext.Rent();
            var state = new BattleGameplayPresentationState();
            var features = new TestFeatureStore();
            features.Set(context);
            features.Set<IBattleGameplayPresentationSource>(context);
            var phase = new GamePhaseContext(null, features, null, state);
            var feature = new BattleGameplayPresentationFeature();
            var first = CreateGameplayDispatcher();
            var second = CreateGameplayDispatcher();
            var third = CreateGameplayDispatcher();
            try
            {
                context.Plan = CreatePlan("match-a");
                feature.OnAttach(phase);
                var generation = context.BindSnapshotRouting(first, null, null);
                feature.Tick(phase, 0f);
                FeedClock(first, "match-a", 10, 30000);
                Assert.AreEqual(30000, state.Clock.RemainingMilliseconds);

                Assert.IsTrue(context.ClearSnapshotRouting(generation, first));
                feature.Tick(phase, 0f);
                FeedClock(first, "match-a", 11, 20000);
                Assert.AreEqual(30000, state.Clock.RemainingMilliseconds);

                generation = context.BindSnapshotRouting(second, null, null);
                feature.Tick(phase, 0f);
                Assert.AreEqual(30000, state.Clock.RemainingMilliseconds);
                FeedClock(second, "match-a", 12, 19000);
                Assert.AreEqual(19000, state.Clock.RemainingMilliseconds);

                Assert.IsTrue(context.ClearSnapshotRouting(generation, second));
                context.Plan = CreatePlan("match-b");
                generation = context.BindSnapshotRouting(third, null, null);
                feature.Tick(phase, 0f);
                Assert.IsFalse(state.HasClock);
                Assert.AreEqual("match-b", state.MatchId);
                FeedClock(second, "match-a", 13, 10000);
                Assert.IsFalse(state.HasClock);
                FeedClock(third, "match-b", 1, 60000);
                Assert.AreEqual(60000, state.Clock.RemainingMilliseconds);
                context.ClearSnapshotRouting(generation, third);
            }
            finally
            {
                feature.OnDetach(phase);
                BattleContext.Return(context);
                first.Dispose();
                second.Dispose();
                third.Dispose();
            }
        }

        [Test]
        public void GameplayProjection_BindsWithoutFullBattleContext()
        {
            var source = new ProjectionOnlySource(CreatePlan("projection-only").LaunchSpec);
            var state = new BattleGameplayPresentationState();
            var features = new TestFeatureStore();
            features.Set<IBattleGameplayPresentationSource>(source);
            var phase = new GamePhaseContext(null, features, null, state);
            var feature = new BattleGameplayPresentationFeature();
            using var dispatcher = CreateGameplayDispatcher();
            source.Snapshots = dispatcher;
            try
            {
                feature.OnAttach(phase);
                FeedClock(dispatcher, "projection-only", 1, 45000);
                Assert.AreEqual(45000, state.Clock.RemainingMilliseconds);
                Assert.AreEqual("projection-only", state.MatchId);
            }
            finally
            {
                feature.OnDetach(phase);
            }
        }

        [Test]
        public void HudProjection_BindsWithoutFullBattleContextAndRejectsReplacedDispatcher()
        {
            var source = new ProjectionOnlySource(CreatePlan("projection-only").LaunchSpec);
            using var first = CreateGameplayDispatcher();
            using var second = CreateGameplayDispatcher();
            using var controller = new BattleHudSnapshotController();
            var remaining = 0;
            source.Snapshots = first;
            Assert.That(controller.Bind(source, null, null, null,
                gameplayClockReceived: clock => remaining = clock.RemainingMilliseconds), Is.True);
            FeedClock(first, "projection-only", 1, 45000);
            Assert.That(remaining, Is.EqualTo(45000));

            source.Snapshots = second;
            Assert.That(controller.IsBoundTo(source), Is.False);
            FeedClock(first, "projection-only", 2, 40000);
            Assert.That(remaining, Is.EqualTo(45000));
            Assert.That(controller.Bind(source, null, null, null,
                gameplayClockReceived: clock => remaining = clock.RemainingMilliseconds), Is.True);
            FeedClock(second, "projection-only", 3, 35000);
            Assert.That(remaining, Is.EqualTo(35000));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GameplayAndOutcome_RejectRetiredBindingAndRebindSameDispatcher(bool replaceDirectly)
        {
            var context = BattleContext.Rent();
            var state = new BattleGameplayPresentationState();
            var outcome = new BattleOutcomeState();
            var features = new TestFeatureStore();
            features.Set<IBattleGameplayPresentationSource>(context);
            var phase = new GamePhaseContext(null, features, null, state, outcome);
            var gameplay = new BattleGameplayPresentationFeature();
            var result = new BattleOutcomeFeature();
            using var dispatcher = CreateGameplayDispatcher();
            try
            {
                context.Plan = CreatePlan("same-instance");
                var generation = context.BindSnapshotRouting(dispatcher, null, null);
                gameplay.OnAttach(phase);
                result.OnAttach(phase);
                FeedGameplay(dispatcher, "same-instance", 1, 45000);
                Assert.That(state.Match.Team1Score, Is.EqualTo(1));
                Assert.That(outcome.LatestFrame, Is.EqualTo(1));

                if (!replaceDirectly)
                {
                    Assert.That(context.ClearSnapshotRouting(generation, dispatcher), Is.True);
                    FeedGameplay(dispatcher, "same-instance", 2, 40000);
                    Assert.That(state.Clock.RemainingMilliseconds, Is.EqualTo(45000));
                    Assert.That(state.Respawns[0].RemainingMilliseconds, Is.EqualTo(45000));
                    Assert.That(outcome.LatestFrame, Is.EqualTo(1));
                }
                context.BindSnapshotRouting(dispatcher, null, null);
                FeedGameplay(dispatcher, "same-instance", 3, 35000);
                Assert.That(state.Match.Team1Score, Is.EqualTo(1));
                Assert.That(state.Clock.RemainingMilliseconds, Is.EqualTo(45000));
                Assert.That(outcome.LatestFrame, Is.EqualTo(1));

                gameplay.Tick(phase, 0);
                result.Tick(phase, 0);
                Assert.That(state.Clock.RemainingMilliseconds, Is.EqualTo(45000));
                FeedGameplay(dispatcher, "same-instance", 4, 30000);
                Assert.That(state.Match.Team1Score, Is.EqualTo(4));
                Assert.That(state.Respawns[0].RemainingMilliseconds, Is.EqualTo(30000));
                Assert.That(outcome.LatestFrame, Is.EqualTo(4));

                gameplay.OnDetach(phase);
                result.OnDetach(phase);
                FeedGameplay(dispatcher, "same-instance", 5, 25000);
                Assert.That(state.Clock.RemainingMilliseconds, Is.EqualTo(30000));
                Assert.That(state.Match.Team1Score, Is.EqualTo(4));
                Assert.That(outcome.LatestFrame, Is.EqualTo(4));
            }
            finally
            {
                gameplay.OnDetach(phase);
                result.OnDetach(phase);
                BattleContext.Return(context);
            }
        }

        [Test]
        public void GameplayAndOutcome_PureSourceReplacementRejectsOldDispatcherBeforeTick()
        {
            var source = new ProjectionOnlySource(CreatePlan("pure-source").LaunchSpec);
            var state = new BattleGameplayPresentationState();
            var outcome = new BattleOutcomeState();
            var features = new TestFeatureStore();
            features.Set<IBattleGameplayPresentationSource>(source);
            var phase = new GamePhaseContext(null, features, null, state, outcome);
            var gameplay = new BattleGameplayPresentationFeature();
            var result = new BattleOutcomeFeature();
            using var first = CreateGameplayDispatcher();
            using var second = CreateGameplayDispatcher();
            source.Snapshots = first;
            try
            {
                gameplay.OnAttach(phase);
                result.OnAttach(phase);
                FeedGameplay(first, "pure-source", 1, 45000);
                source.Snapshots = second;
                FeedGameplay(first, "pure-source", 2, 40000);
                Assert.That(state.Clock.RemainingMilliseconds, Is.EqualTo(45000));
                Assert.That(state.Match.Team1Score, Is.EqualTo(1));
                Assert.That(outcome.LatestFrame, Is.EqualTo(1));
                gameplay.Tick(phase, 0);
                result.Tick(phase, 0);
                FeedGameplay(second, "pure-source", 3, 35000);
                Assert.That(state.Match.Team1Score, Is.EqualTo(3));
                Assert.That(outcome.LatestFrame, Is.EqualTo(3));
            }
            finally
            {
                gameplay.OnDetach(phase);
                result.OnDetach(phase);
            }
        }

        [Test]
        public void ProjectionModule_DirectBindReplacesStateAndDisposeIsRepeatable()
        {
            using var dispatcher = CreateGameplayDispatcher();
            using var module = new TeamDeathmatchProjectionModule();
            var first = new BattleGameplayPresentationState();
            var second = new BattleGameplayPresentationState();
            first.SetLaunch(1, Array.Empty<MobaPlayerLoadout>(), "p1", matchId: "direct-bind");
            second.SetLaunch(1, Array.Empty<MobaPlayerLoadout>(), "p1", matchId: "direct-bind");
            module.Bind(dispatcher, first);
            FeedGameplay(dispatcher, "direct-bind", 1, 45000);
            module.Bind(dispatcher, second);
            module.Bind(dispatcher, second);
            FeedGameplay(dispatcher, "direct-bind", 2, 40000);
            Assert.That(first.Match.Team1Score, Is.EqualTo(1));
            Assert.That(first.Respawns[0].RemainingMilliseconds, Is.EqualTo(45000));
            Assert.That(second.Match.Team1Score, Is.EqualTo(2));
            Assert.That(second.Respawns[0].RemainingMilliseconds, Is.EqualTo(40000));
            module.Dispose();
            module.Dispose();
            FeedGameplay(dispatcher, "direct-bind", 3, 35000);
            Assert.That(second.Match.Team1Score, Is.EqualTo(2));
            Assert.That(second.Respawns[0].RemainingMilliseconds, Is.EqualTo(40000));
        }

        [Test]
        public void ProjectionModule_DirectPartialBindFailureReleasesTokensWithoutHostScope()
        {
            using var dispatcher = new FrameSnapshotDispatcher();
            GameplayMatchSnapshotRoute.RegisterDecoder(dispatcher);
            using var module = new TeamDeathmatchProjectionModule();
            var state = new BattleGameplayPresentationState();
            state.SetLaunch(1, Array.Empty<MobaPlayerLoadout>(), "p1", matchId: "direct-retry");
            Assert.Throws<InvalidOperationException>(() => module.Bind(dispatcher, state));
            FeedGameplay(dispatcher, "direct-retry", 1, 45000);
            Assert.That(state.Deathmatch.HasMatch, Is.False);
            GameplayRespawnSnapshotRoute.RegisterDecoder(dispatcher);
            module.Bind(dispatcher, state);
            FeedGameplay(dispatcher, "direct-retry", 2, 40000);
            Assert.That(state.Match.Team1Score, Is.EqualTo(2));
            Assert.That(state.Respawns[0].RemainingMilliseconds, Is.EqualTo(40000));
        }

        [Test]
        public void GameplayProjection_RepeatedMountAndTickBindOnceAndCanRemountAfterDetach()
        {
            var source = new ProjectionOnlySource(CreatePlan("repeat-mount").LaunchSpec);
            using var dispatcher = CreateGameplayDispatcher();
            source.Snapshots = dispatcher;
            var features = new TestFeatureStore();
            features.Set<IBattleGameplayPresentationSource>(source);
            var phase = new GamePhaseContext(null, features, null, new BattleGameplayPresentationState());
            var created = new List<ProbeProjectionModule>();
            var modules = new GameplayPresentationModuleRegistry().RegisterProjection("team_deathmatch", () =>
            {
                var module = new ProbeProjectionModule();
                created.Add(module);
                return module;
            });
            var feature = new BattleGameplayPresentationFeature(modules: modules);
            try
            {
                feature.OnAttach(phase);
                feature.OnAttach(phase);
                feature.Tick(phase, 0);
                Assert.That(created.Count, Is.EqualTo(1));
                FeedProbe(dispatcher);
                Assert.That(created[0].TypedCount, Is.EqualTo(1));
                Assert.That(created[0].RawCount, Is.EqualTo(1));
                feature.OnDetach(phase);
                feature.OnDetach(phase);
                feature.Tick(phase, 0);
                FeedProbe(dispatcher);
                Assert.That(created[0].DisposeCount, Is.EqualTo(1));
                Assert.That(created[0].TypedCount, Is.EqualTo(1));
                feature.OnAttach(phase);
                Assert.That(created.Count, Is.EqualTo(2));
                FeedProbe(dispatcher);
                Assert.That(created[0].RawCount, Is.EqualTo(1));
                Assert.That(created[1].TypedCount, Is.EqualTo(1));
                Assert.That(created[1].RawCount, Is.EqualTo(1));
            }
            finally { feature.OnDetach(phase); }
            Assert.That(created[1].DisposeCount, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GameplayProjection_MountWithNewTargetRetiresOldSubscriptions(bool replaceSource)
        {
            using var dispatcher = CreateGameplayDispatcher();
            var firstSource = new ProjectionOnlySource(CreatePlan("mount-target").LaunchSpec) { Snapshots = dispatcher };
            var secondSource = replaceSource
                ? new ProjectionOnlySource(CreatePlan("mount-target").LaunchSpec) { Snapshots = dispatcher }
                : firstSource;
            var firstState = new BattleGameplayPresentationState();
            var secondState = replaceSource ? firstState : new BattleGameplayPresentationState();
            var features = new TestFeatureStore();
            features.Set<IBattleGameplayPresentationSource>(firstSource);
            var firstPhase = new GamePhaseContext(null, features, null, firstState);
            var secondPhase = new GamePhaseContext(null, features, null, secondState);
            var firstModule = new ProbeProjectionModule();
            var secondModule = new ProbeProjectionModule();
            var attempts = 0;
            var modules = new GameplayPresentationModuleRegistry().RegisterProjection("team_deathmatch",
                () => ++attempts == 1 ? firstModule : secondModule);
            var feature = new BattleGameplayPresentationFeature(modules: modules);
            try
            {
                feature.OnAttach(firstPhase);
                FeedClock(dispatcher, "mount-target", 1, 45000);
                features.Set<IBattleGameplayPresentationSource>(secondSource);
                feature.OnAttach(secondPhase);
                feature.OnAttach(secondPhase);
                feature.Tick(secondPhase, 0);
                Assert.That(attempts, Is.EqualTo(2));
                FeedClock(dispatcher, "mount-target", 2, 40000);
                FeedProbe(dispatcher);
                Assert.That(secondState.Clock.RemainingMilliseconds, Is.EqualTo(40000));
                if (!replaceSource)
                    Assert.That(firstState.Clock.RemainingMilliseconds, Is.EqualTo(45000));
                Assert.That(firstModule.DisposeCount, Is.EqualTo(1));
                Assert.That(firstModule.TypedCount, Is.Zero);
                Assert.That(firstModule.RawCount, Is.Zero);
                Assert.That(secondModule.TypedCount, Is.EqualTo(1));
                Assert.That(secondModule.RawCount, Is.EqualTo(1));
            }
            finally { feature.OnDetach(secondPhase); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GameplayProjection_FactoryFailureCleansClockAndCanRetry(bool returnsNull)
        {
            using var dispatcher = CreateGameplayDispatcher();
            var source = new ProjectionOnlySource(CreatePlan("factory-retry").LaunchSpec) { Snapshots = dispatcher };
            var state = new BattleGameplayPresentationState();
            var features = new TestFeatureStore();
            features.Set<IBattleGameplayPresentationSource>(source);
            var phase = new GamePhaseContext(null, features, null, state);
            var attempts = 0;
            var module = new ProbeProjectionModule();
            var failure = new InvalidOperationException("factory-failed");
            var modules = new GameplayPresentationModuleRegistry().RegisterProjection("team_deathmatch", () =>
            {
                if (++attempts > 1) return module;
                if (returnsNull) return null;
                throw failure;
            });
            var feature = new BattleGameplayPresentationFeature(modules: modules);
            try
            {
                var error = Assert.Throws<InvalidOperationException>(() => feature.OnAttach(phase));
                if (returnsNull) StringAssert.Contains("projection module factory returned null: team_deathmatch", error.Message);
                else Assert.That(error, Is.SameAs(failure));
                FeedClock(dispatcher, "factory-retry", 1, 45000);
                Assert.That(state.HasClock, Is.False);
                feature.Tick(phase, 0);
                feature.Tick(phase, 0);
                FeedClock(dispatcher, "factory-retry", 2, 40000);
                FeedProbe(dispatcher);
                Assert.That(attempts, Is.EqualTo(2));
                Assert.That(state.Clock.RemainingMilliseconds, Is.EqualTo(40000));
                Assert.That(module.TypedCount, Is.EqualTo(1));
            }
            finally { feature.OnDetach(phase); }
        }

        [TestCase("clock")]
        [TestCase("match")]
        [TestCase("respawn")]
        public void GameplayProjection_MissingRouteCleansPartialBindingAndCanRetry(string missing)
        {
            using var dispatcher = new FrameSnapshotDispatcher();
            if (missing != "clock") GameplayClockSnapshotRoute.RegisterDecoder(dispatcher);
            if (missing != "match") GameplayMatchSnapshotRoute.RegisterDecoder(dispatcher);
            if (missing != "respawn") GameplayRespawnSnapshotRoute.RegisterDecoder(dispatcher);
            var source = new ProjectionOnlySource(CreatePlan("route-retry").LaunchSpec) { Snapshots = dispatcher };
            var state = new BattleGameplayPresentationState();
            var features = new TestFeatureStore();
            features.Set<IBattleGameplayPresentationSource>(source);
            var phase = new GamePhaseContext(null, features, null, state);
            var feature = new BattleGameplayPresentationFeature();
            try
            {
                Assert.Throws<InvalidOperationException>(() => feature.OnAttach(phase));
                FeedGameplay(dispatcher, "route-retry", 1, 45000);
                Assert.That(state.HasClock, Is.False);
                Assert.That(state.Deathmatch.HasMatch, Is.False);
                Assert.That(state.Respawns, Is.Empty);
                if (missing == "clock") GameplayClockSnapshotRoute.RegisterDecoder(dispatcher);
                if (missing == "match") GameplayMatchSnapshotRoute.RegisterDecoder(dispatcher);
                if (missing == "respawn") GameplayRespawnSnapshotRoute.RegisterDecoder(dispatcher);
                feature.Tick(phase, 0);
                FeedGameplay(dispatcher, "route-retry", 2, 40000);
                Assert.That(state.Clock.RemainingMilliseconds, Is.EqualTo(40000));
                Assert.That(state.Match.Team1Score, Is.EqualTo(2));
                Assert.That(state.Respawns[0].RemainingMilliseconds, Is.EqualTo(40000));
            }
            finally { feature.OnDetach(phase); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GameplayProjection_PartialBindFailureCleansScopeAndCanRetry(bool disposeThrows)
        {
            var source = new ProjectionOnlySource(CreatePlan("retry").LaunchSpec);
            var state = new BattleGameplayPresentationState();
            var features = new TestFeatureStore();
            features.Set<IBattleGameplayPresentationSource>(source);
            var phase = new GamePhaseContext(null, features, null, state);
            using var dispatcher = CreateGameplayDispatcher();
            source.Snapshots = dispatcher;
            var first = new ProbeProjectionModule { FailBind = true, FailDispose = disposeThrows };
            var second = new ProbeProjectionModule();
            var attempts = 0;
            var modules = new GameplayPresentationModuleRegistry().RegisterProjection("team_deathmatch",
                () => ++attempts == 1 ? first : second);
            var feature = new BattleGameplayPresentationFeature(modules: modules);
            var sink = new ProjectionLogSink();
            var previousSink = Log.Sink;
            Log.SetSink(sink);
            try
            {
                Assert.That(Assert.Throws<InvalidOperationException>(() => feature.OnAttach(phase)).Message,
                    Is.EqualTo("projection-bind"));
                Assert.That(first.DisposeCount, Is.EqualTo(1));
                Assert.That(sink.Failures.Count, Is.EqualTo(disposeThrows ? 1 : 0));
                FeedClock(dispatcher, "retry", 1, 45000);
                FeedProbe(dispatcher);
                Assert.That(state.HasClock, Is.False);
                Assert.That(first.TypedCount, Is.Zero);
                Assert.That(first.RawCount, Is.Zero);

                feature.Tick(phase, 0);
                feature.Tick(phase, 0);
                Assert.That(attempts, Is.EqualTo(2));
                FeedClock(dispatcher, "retry", 2, 40000);
                FeedProbe(dispatcher);
                Assert.That(state.Clock.RemainingMilliseconds, Is.EqualTo(40000));
                Assert.That(second.TypedCount, Is.EqualTo(1));
                Assert.That(second.RawCount, Is.EqualTo(1));
                Assert.That(first.TypedCount, Is.Zero);
                feature.OnDetach(phase);
                FeedProbe(dispatcher);
                Assert.That(second.TypedCount, Is.EqualTo(1));
                Assert.That(second.RawCount, Is.EqualTo(1));
                Assert.That(second.DisposeCount, Is.EqualTo(1));
            }
            finally
            {
                feature.OnDetach(phase);
                Log.SetSink(previousSink);
            }
        }

        [Test]
        public void ProjectionScope_PreparesBeforeBindingAndCannotReactivateRetiredSubscriptions()
        {
            var context = new BattleContext();
            using var dispatcher = CreateGameplayDispatcher();
            using var scope = new BattleSnapshotSubscriptionScope(dispatcher);
            var raw = 0;
            var typed = 0;
            scope.SnapshotReceived += (_, __) => raw++;
            scope.Subscribe<GameplayClockData>(GameplayClockSnapshotRoute.OpCode, (_, __) => typed++);
            FeedClock(dispatcher, "pending", 1, 45000);
            Assert.That(raw, Is.Zero);
            Assert.That(typed, Is.Zero);
            context.BindSnapshotRouting(dispatcher, null, null);
            var binding = new BattleSnapshotBinding(context, dispatcher);
            scope.Activate(in binding);
            FeedClock(dispatcher, "active", 2, 40000);
            Assert.That(raw, Is.EqualTo(1));
            Assert.That(typed, Is.EqualTo(1));
            context.BindSnapshotRouting(dispatcher, null, null);
            var replacement = new BattleSnapshotBinding(context, dispatcher);
            Assert.Throws<InvalidOperationException>(() => scope.Activate(in replacement));
            FeedClock(dispatcher, "retired", 3, 35000);
            Assert.That(raw, Is.EqualTo(1));
            Assert.That(typed, Is.EqualTo(1));
            scope.Dispose();
            FeedClock(dispatcher, "disposed", 4, 30000);
            Assert.That(raw, Is.EqualTo(1));
            Assert.That(typed, Is.EqualTo(1));
        }

        [Test]
        public void ProjectionScope_RawCallbackRetirementStopsRemainingRawAndTypedCallbacks()
        {
            var context = BattleContext.Rent();
            using var dispatcher = CreateGameplayDispatcher();
            try
            {
                context.Plan = CreatePlan("raw-retirement");
                var generation = context.BindSnapshotRouting(dispatcher, null, null);
                var binding = new BattleSnapshotBinding(context, dispatcher);
                using var scope = new BattleSnapshotSubscriptionScope(in binding);
                var raw = 0;
                var typed = 0;
                scope.SnapshotReceived += (_, __) =>
                {
                    raw++;
                    context.ClearSnapshotRouting(generation, dispatcher);
                };
                scope.SnapshotReceived += (_, __) => raw++;
                scope.Subscribe<GameplayClockData>(GameplayClockSnapshotRoute.OpCode, (_, __) => typed++);
                FeedClock(dispatcher, "raw-retirement", 1, 45000);
                Assert.That(raw, Is.EqualTo(1));
                Assert.That(typed, Is.Zero);
                context.BindSnapshotRouting(dispatcher, null, null);
                FeedClock(dispatcher, "raw-retirement", 2, 40000);
                Assert.That(raw, Is.EqualTo(1));
                Assert.That(typed, Is.Zero);
            }
            finally { BattleContext.Return(context); }
        }

        [Test]
        public void Outcome_ReattachWithNewStateStopsWritingPreviousOutcome()
        {
            var source = new ProjectionOnlySource(CreatePlan("outcome-target").LaunchSpec);
            using var dispatcher = CreateGameplayDispatcher();
            source.Snapshots = dispatcher;
            var features = new TestFeatureStore();
            features.Set<IBattleGameplayPresentationSource>(source);
            var first = new BattleOutcomeState();
            var second = new BattleOutcomeState();
            var firstPhase = new GamePhaseContext(null, features, null, battleOutcome: first);
            var secondPhase = new GamePhaseContext(null, features, null, battleOutcome: second);
            var feature = new BattleOutcomeFeature();
            try
            {
                feature.OnAttach(firstPhase);
                FeedGameplay(dispatcher, "outcome-target", 1, 45000);
                feature.OnAttach(secondPhase);
                feature.OnAttach(secondPhase);
                feature.Tick(secondPhase, 0);
                FeedGameplay(dispatcher, "outcome-target", 2, 40000);
                Assert.That(first.LatestFrame, Is.EqualTo(1));
                Assert.That(second.LatestFrame, Is.EqualTo(2));
                feature.OnDetach(secondPhase);
                FeedGameplay(dispatcher, "outcome-target", 3, 35000);
                Assert.That(first.LatestFrame, Is.EqualTo(1));
                Assert.That(second.LatestFrame, Is.EqualTo(2));
            }
            finally { feature.OnDetach(secondPhase); }
        }

        [Test]
        public void Outcome_FailedSubscriptionCanRetryWithoutChangingIdentityRules()
        {
            var source = new ProjectionOnlySource(CreatePlan("outcome-retry").LaunchSpec);
            using var dispatcher = new FrameSnapshotDispatcher();
            source.Snapshots = dispatcher;
            var outcome = new BattleOutcomeState();
            var features = new TestFeatureStore();
            features.Set<IBattleGameplayPresentationSource>(source);
            var phase = new GamePhaseContext(null, features, null, battleOutcome: outcome);
            var feature = new BattleOutcomeFeature();
            try
            {
                Assert.Throws<InvalidOperationException>(() => feature.OnAttach(phase));
                GameplayMatchSnapshotRoute.RegisterDecoder(dispatcher);
                feature.Tick(phase, 0);
                var match = new GameplayMatchData(1, GameplayClockPhase.Ended, 5, 1, 1, 20,
                    "score", "outcome-retry", 20);
                dispatcher.Feed(new FramePacket(new WorldId("gameplay-route"), new FrameIndex(20),
                    Array.Empty<PlayerInputCommand>(), new WorldStateSnapshot(GameplayMatchSnapshotRoute.OpCode,
                        GameplayMatchSnapshotCodec.Encode(in match))));
                Assert.That(outcome.HasAuthoritativeResult, Is.True);
                Assert.That(outcome.Result.WinTeamId, Is.EqualTo(1));
                Assert.Throws<InvalidOperationException>(() => outcome.SetIdentity(1, "different-match"));
            }
            finally { feature.OnDetach(phase); }
        }

        private sealed class ProjectionLogSink : ILogSink
        {
            internal readonly List<Exception> Failures = new List<Exception>();
            public void Info(string message) { }
            public void Warning(string message) { }
            public void Error(string message) => Assert.Fail(message);
            public void Exception(Exception exception, string message = null) => Failures.Add(exception);
        }

        /*
         * 故意不释放模块取得的令牌，用于验证宿主作用域能兜住部分绑定和扩展模块的清理失败。
         */
        private sealed class ProbeProjectionModule : IGameplayProjectionModule
        {
            internal const int OpCode = 98761;
            internal bool FailBind;
            internal bool FailDispose;
            internal int TypedCount;
            internal int RawCount;
            internal int DisposeCount;
            public void Bind(ISnapshotDispatcher snapshots, BattleGameplayPresentationState state)
            {
                snapshots.RegisterDecoder<int>(OpCode, (in WorldStateSnapshot _, out int value) =>
                {
                    value = 1;
                    return true;
                });
                snapshots.Subscribe<int>(OpCode, (_, __) => TypedCount++);
                snapshots.SnapshotReceived += (_, value) => { if (value.OpCode == OpCode) RawCount++; };
                if (FailBind) throw new InvalidOperationException("projection-bind");
            }
            public void Dispose()
            {
                DisposeCount++;
                if (FailDispose) throw new InvalidOperationException("projection-dispose");
            }
        }

        private static void FeedProbe(FrameSnapshotDispatcher dispatcher) =>
            dispatcher.Feed(new FramePacket(new WorldId("gameplay-route"), new FrameIndex(1),
                Array.Empty<PlayerInputCommand>(), new WorldStateSnapshot(ProbeProjectionModule.OpCode, Array.Empty<byte>())));

        private static void FeedGameplay(FrameSnapshotDispatcher dispatcher, string matchId, int frame, int remaining)
        {
            FeedClock(dispatcher, matchId, frame, remaining);
            var match = new GameplayMatchData(1, GameplayClockPhase.Running, frame, 0, 0, 0,
                string.Empty, matchId, frame);
            dispatcher.Feed(new FramePacket(new WorldId("gameplay-route"), new FrameIndex(frame),
                Array.Empty<PlayerInputCommand>(), new WorldStateSnapshot(GameplayMatchSnapshotRoute.OpCode,
                    GameplayMatchSnapshotCodec.Encode(in match))));
            var respawns = new[] { new GameplayRespawnData(1, remaining) };
            dispatcher.Feed(new FramePacket(new WorldId("gameplay-route"), new FrameIndex(frame),
                Array.Empty<PlayerInputCommand>(), new WorldStateSnapshot(GameplayRespawnSnapshotRoute.OpCode,
                    GameplayRespawnSnapshotCodec.Encode(respawns))));
        }

        private sealed class ProjectionOnlySource : IBattleGameplayPresentationSource
        {
            public ProjectionOnlySource(MobaBattleLaunchSpec launchSpec) { LaunchSpec = launchSpec; }
            public MobaBattleLaunchSpec LaunchSpec { get; }
            public FrameSnapshotDispatcher Snapshots { get; set; }
            public bool TryGetFrameSnapshots(out FrameSnapshotDispatcher snapshots)
            {
                snapshots = Snapshots;
                return snapshots != null;
            }
            public string ResolveLocalControlPlayerId() => "p1";
        }

        private static FrameSnapshotDispatcher CreateGameplayDispatcher()
        {
            var dispatcher = new FrameSnapshotDispatcher();
            GameplayMatchSnapshotRoute.RegisterDecoder(dispatcher);
            GameplayClockSnapshotRoute.RegisterDecoder(dispatcher);
            GameplayRespawnSnapshotRoute.RegisterDecoder(dispatcher);
            return dispatcher;
        }

        private static void FeedClock(FrameSnapshotDispatcher dispatcher, string matchId,
            int frame, int remainingMilliseconds)
        {
            var clock = new GameplayClockData(1, GameplayClockPhase.Running, 90000,
                remainingMilliseconds, matchId, frame);
            dispatcher.Feed(new FramePacket(new WorldId("gameplay-route"), new FrameIndex(frame),
                Array.Empty<PlayerInputCommand>(), new WorldStateSnapshot(
                    GameplayClockSnapshotRoute.OpCode, GameplayClockSnapshotCodec.Encode(in clock))));
        }

        private static AbilityKit.Game.Flow.BattleStartPlan CreatePlan(string matchId)
        {
            var launch = new MobaBattleLaunchSpec(matchId, matchId, "gameplay-route", "battle",
                "client", new PlayerId("p1"), 1, 1, 1, 1, 1, 1, 30, 0,
                default, default, default, Array.Empty<MobaPlayerLoadout>());
            return BattleStartPlanBuilder.ForWorld("gameplay-route", "battle", "client", "p1", 30, 0)
                .WithLaunchSpec(in launch).Build();
        }

        [Test]
        public void Profiles_SelectModulesById()
        {
            var catalog = UnityGameplayPresentationProfileCatalogLoader.Parse(
                "{\"Profiles\":[{" +
                "\"GameplayId\":1,\"HudModuleId\":\"team_deathmatch\",\"ProjectionModuleId\":\"team_deathmatch\",\"SettlementModuleId\":\"team_deathmatch\"}," +
                "{\"GameplayId\":2,\"HudModuleId\":\"arena\",\"ProjectionModuleId\":\"arena\",\"SettlementModuleId\":\"arena\"}]}");
            Assert.AreEqual("arena", catalog.Get(2).HudModuleId);
            Assert.AreEqual("team_deathmatch", catalog.Get(1).SettlementModuleId);

            var registry = new GameplayPresentationModuleRegistry()
                .RegisterHud("arena", () => new TestHudModule())
                .RegisterSettlement("arena", () => new BattleEndSettlementFeature());
            Assert.IsInstanceOf<TestHudModule>(registry.CreateHud(catalog.Get(2).HudModuleId));
            Assert.IsInstanceOf<BattleEndSettlementFeature>(registry.CreateSettlement(catalog.Get(2).SettlementModuleId));
        }

        [Test]
        public void Profiles_RejectUnregisteredModulesDuringComposition()
        {
            var catalog = UnityGameplayPresentationProfileCatalogLoader.Parse(
                "{\"Profiles\":[{\"GameplayId\":2,\"HudModuleId\":\"arena\"," +
                "\"ProjectionModuleId\":\"arena\",\"SettlementModuleId\":\"arena\"}]}");
            var registry = new GameplayPresentationModuleRegistry()
                .RegisterHud("arena", () => new TestHudModule())
                .RegisterSettlement("arena", () => new BattleEndSettlementFeature());

            StringAssert.Contains("projection",
                Assert.Throws<InvalidOperationException>(() => registry.ValidateCatalog(catalog)).Message);
        }

        [TestCase("projection")]
        [TestCase("HUD")]
        [TestCase("settlement")]
        public void Profiles_FormalCompositionRejectsMissingModuleWithoutInvokingFactories(string missing)
        {
            var catalog = new GameplayPresentationProfileCatalog(new[]
            {
                new GameplayPresentationProfile(2, "arena", "arena", "arena")
            });
            var calls = 0;
            var modules = new GameplayPresentationModuleRegistry();
            if (missing != "projection") modules.RegisterProjection("arena", () => { calls++; return null; });
            if (missing != "HUD") modules.RegisterHud("arena", () => { calls++; return null; });
            if (missing != "settlement") modules.RegisterSettlement("arena", () => { calls++; return null; });
            var provider = new UnityMobaFeatureFactoryProvider(catalog, modules);
            var error = Assert.Throws<InvalidOperationException>(() => provider.CreateFeatureFactoryRegistry(
                () => { calls++; return null; }));
            StringAssert.Contains("Gameplay 2 " + missing + " module is missing: arena", error.Message);
            Assert.That(calls, Is.Zero);
        }

        [TestCase("HUD")]
        [TestCase("settlement")]
        public void Profiles_NullModuleFactoryReportsKindAndId(string kind)
        {
            var modules = new GameplayPresentationModuleRegistry()
                .RegisterHud("arena", () => null)
                .RegisterSettlement("arena", () => null);
            var error = Assert.Throws<InvalidOperationException>(() =>
            {
                if (kind == "HUD") modules.CreateHud("arena");
                else modules.CreateSettlement("arena");
            });
            StringAssert.Contains(kind + " module factory returned null: arena", error.Message);
        }

        [TestCase("missing-session")]
        [TestCase("missing-source")]
        [TestCase("wrong-order")]
        [TestCase("complete")]
        public void GameplayProjection_FormalContractValidatesDependenciesBeforeCreatingFeatures(string scenario)
        {
            var formal = new UnityMobaFeatureFactoryProvider().CreateFeatureFactoryRegistry(() => null);
            var contract = formal.GetContract("gameplay_presentation");
            var calls = 0;
            var factories = new MobaFeatureFactoryRegistry()
                .Register("source", (in GamePhaseContext _) => { calls++; return null; },
                    new MobaFeatureContract(MobaFeatureLifetime.Battle, providedPorts:
                        scenario == "missing-source" ? Array.Empty<Type>() : new[] { typeof(IBattleGameplayPresentationSource) }))
                .Register("session", (in GamePhaseContext _) => { calls++; return null; },
                    new MobaFeatureContract(MobaFeatureLifetime.Battle))
                .Register("gameplay_presentation", (in GamePhaseContext _) => { calls++; return null; }, contract);
            var ids = scenario == "missing-session"
                ? new[] { "source", "gameplay_presentation" }
                : scenario == "wrong-order"
                    ? new[] { "source", "gameplay_presentation", "session" }
                    : new[] { "source", "session", "gameplay_presentation" };
            /*
             * 直接验收正式声明与组合校验器，避免标准 Prepare 的固定玩法前置规则
             * 提前拒绝夹具，遮蔽这里要核对的模块依赖诊断。
             */
            const string stateId = "Battle.InMatch";
            var featuresByState = new Dictionary<string, IReadOnlyList<string>> { [stateId] = ids };
            var actionsByState = new Dictionary<string, IReadOnlyList<string>> { [stateId] = Array.Empty<string>() };
            var standard = MobaBattleFlowProfile.CreateStandard().Resolve();
            var composition = new MobaBattleFlowComposition("projection-acceptance", new[] { stateId },
                featuresByState, featuresByState, standard.SessionModuleIds, actionsByState, actionsByState,
                standard.Topology);
            if (scenario == "complete") Assert.DoesNotThrow(() => composition.ValidateFactories(factories));
            else
            {
                var error = Assert.Throws<InvalidOperationException>(() => composition.ValidateFactories(factories));
                StringAssert.Contains("gameplay_presentation", error.Message);
                StringAssert.Contains(scenario == "missing-source" ? nameof(IBattleGameplayPresentationSource) : "session", error.Message);
            }
            Assert.That(calls, Is.Zero);
        }

        [Test]
        public void BattleViewModelResolvers_AreRetainedAcrossViewInstances()
        {
            var resolvers = new BattleViewModelResolverRegistry()
                .Register(BattleEntityKind.Turret, (_, code) => code + 1000);
            var session = BattlePresentationSessionContext.CreateDefault(
                modelResolvers: resolvers);
            var first = session.CreateViewResources();
            var second = session.CreateViewResources();
            var meta = new BattleEntityMetaComponent
            {
                Kind = BattleEntityKind.Turret,
                EntityCode = 42,
            };

            Assert.AreSame(resolvers, first.ModelResolvers);
            Assert.AreSame(resolvers, second.ModelResolvers);
            Assert.AreEqual(1042, first.ModelResolvers.ResolveModelId(null, meta));
            Assert.Throws<ArgumentException>(() =>
                resolvers.Register(BattleEntityKind.Turret, (_, __) => 1));
        }

        [Test]
        public void GameplayAssets_AreIncludedInManifest()
        {
            var provider = new ProfileAssetProvider();
            var dependencies = new ResourcesBattleAssetDependencyProvider(provider);
            var source = new GameplayManifestSource(2);
            var manifest = BattleAssetManifestResolver.Resolve(source, dependencies);
            var gameplayAsset = manifest.Entries.Single(e =>
                e.AssetKey == "presentation:gameplay:2:gameplay/arena/hud");
            Assert.AreEqual("gameplay/arena/hud", gameplayAsset.AssetPath);
            Assert.AreEqual(1, manifest.Entries.Count(e => e.AssetKey == gameplayAsset.AssetKey));
        }

        private static BattleGameplayPresentationState NewState()
        {
            var players = new[]
            {
                new MobaPlayerLoadout(new PlayerId("p1"), 1, 1001, 2001, 1, 3001, Array.Empty<int>(), 0),
                new MobaPlayerLoadout(new PlayerId("p2"), 2, 1002, 2002, 1, 3002, Array.Empty<int>(), 1)
            };
            var state = new BattleGameplayPresentationState();
            state.SetLaunch(1, players, "p1");
            return state;
        }

        private sealed class TestHudModule : IGameplayHudModule
        {
            public void Bind(RectTransform root, BattleGameplayPresentationState state) { }
            public void SetLocalActorId(int actorId) { }
            public void Dispose() { }
        }

        private sealed class GameplayManifestSource : IBattleAssetManifestSource, IBattleGameplayManifestSource
        {
            public GameplayManifestSource(int gameplayId) { GameplayId = gameplayId; }
            public int GameplayId { get; }
            public System.Collections.Generic.IReadOnlyList<IBattleAssetManifestPlayer> Players =>
                Array.Empty<IBattleAssetManifestPlayer>();
            public int LaunchManifestVersion => 1;
            public string LaunchManifestHash => "hash";
            public long LaunchGeneration => 1;
        }

        private sealed class ProfileAssetProvider : IAssetProvider
        {
            public T Load<T>(string path) where T : UnityEngine.Object
            {
                string json = null;
                if (path == "luban/moba/models") json = "[]";
                if (path == "vfx/vfx") json = "[]";
                if (path == UnityGameplayPresentationProfileCatalogLoader.ResourcePath)
                    json = "{\"Profiles\":[{\"GameplayId\":2,\"HudModuleId\":\"arena\",\"ProjectionModuleId\":\"arena\",\"SettlementModuleId\":\"arena\",\"AssetPaths\":[\"gameplay/arena/hud\",\"gameplay/arena/hud\"]}]}";
                return json == null ? null : new TextAsset(json) as T;
            }

            public T[] LoadAll<T>(string path) where T : UnityEngine.Object => Array.Empty<T>();
        }

    }
}
