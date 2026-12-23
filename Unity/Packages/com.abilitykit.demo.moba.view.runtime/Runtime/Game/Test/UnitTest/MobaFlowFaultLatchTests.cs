using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Core.Snapshots.Routing;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.View.Settings;
using AbilityKit.Core.Logging;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Battle.Presentation.Features.Settlement;
using AbilityKit.Protocol.Moba;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using AbilityKit.Game.UI;
using BattleStartPlan = AbilityKit.Game.Flow.BattleStartPlan;
using GamePhaseContext = AbilityKit.Game.Flow.GamePhaseContext;
using IGamePhaseFeature = AbilityKit.Game.Flow.IGamePhaseFeature;
using BattleViewEventSourceMode = AbilityKit.Game.Flow.BattleViewEventSourceMode;
using FrameSnapshotDispatcher = AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class MobaFlowFaultLatchTests
    {
        [Test]
        public void Tick_WhenStateMachineStepFails_LatchesFaultAndSkipsFeatureDispatch()
        {
            var countingFeature = new CountingFeature("demo_lobby");
            var faultFeature = new ControlledAttachFeature(throwOnAttachCount: 1);
            var trailingFeature = new CountingFeature("root_debug");
            var log = new RecordingLogSink();
            var domain = CreateDomain(countingFeature, faultFeature, trailingFeature, log);

            domain.Start();
            domain.Tick(0.016f);

            Assert.IsTrue(domain.IsFaulted,
                $"phase={domain.CurrentPhase}, demoAttach={countingFeature.AttachCount}, " +
                $"formalAttach={faultFeature.AttachCount}, exceptions={log.Exceptions.Count}");
            Assert.AreEqual(1, countingFeature.AttachCount);
            Assert.AreEqual(1, countingFeature.DetachCount);
            Assert.AreEqual(1, faultFeature.AttachCount);
            Assert.AreEqual(0, countingFeature.TickCount);
            Assert.AreEqual(0, countingFeature.GuiCount);
            Assert.AreEqual(0, trailingFeature.AttachCount);
            Assert.AreEqual(1, log.Exceptions.Count);

            domain.Tick(0.016f);
            domain.OnGUI();

            Assert.AreEqual(0, countingFeature.TickCount);
            Assert.AreEqual(0, countingFeature.GuiCount);
            Assert.AreEqual(1, log.Exceptions.Count);

            domain.Shutdown();
            domain.Shutdown();

            Assert.AreEqual(1, countingFeature.DetachCount);
            Assert.AreEqual(1, faultFeature.DetachCount);
            Assert.AreEqual(0, trailingFeature.DetachCount);
            Assert.AreEqual(1, log.Exceptions.Count);
        }

        [Test]
        public void Lifecycle_DoesNotRestartAnExistingOrShutdownFlow()
        {
            var domain = CreateDomain(
                new CountingFeature("demo_lobby"),
                new ControlledAttachFeature(),
                new CountingFeature("root_debug"),
                new RecordingLogSink());

            domain.Start();

            Assert.Throws<InvalidOperationException>(() => domain.Start());

            domain.Shutdown();

            Assert.Throws<InvalidOperationException>(() => domain.StartWithPersistentSettingsSync());
        }

        [Test]
        public void EnterBattle_UsesPresetFlowProfileBeforeBattleStarts()
        {
            var preset = ScriptableObject.CreateInstance<BattleStartPresetSO>();
            preset.FlowProfileId = "moba.quiet";
            var domain = CreateDomain(new CountingFeature("demo_lobby"),
                new ControlledAttachFeature(), new CountingFeature("root_debug"),
                new RecordingLogSink());
            try
            {
                domain.Start();
                domain.Tick(0.016f);
                domain.EnterBattle(new ConfiguredBattleBootstrapper(null, preset));
                Assert.AreEqual("moba.quiet", domain.CurrentBattleProfileId);
                Assert.IsNotEmpty(domain.CurrentSessionModuleIds);
                Assert.AreEqual(0, domain.CurrentGameplayId);
            }
            finally
            {
                domain.Shutdown();
                UnityEngine.Object.DestroyImmediate(preset);
            }
        }

        [Test]
        public void EnterBattle_WhenGateRejects_ReleasesScopeAndAllowsAnotherAttempt()
        {
            var domain = CreateDomain(new CountingFeature("demo_lobby"),
                new ControlledAttachFeature(), new CountingFeature("root_debug"),
                new RecordingLogSink());
            domain.Start();
            domain.Tick(0.016f);

            domain.EnterBattle(new RejectedGateBootstrapper());
            Assert.AreEqual(MobaBattleEntryState.Pending, domain.BattleEntryState);
            domain.Tick(0.016f);

            Assert.AreEqual(MobaBattleEntryState.Rejected, domain.BattleEntryState);
            Assert.AreEqual(MobaRootState.Lobby, domain.CurrentPhase);
            StringAssert.Contains("roomReady=False", domain.BattleEntryRejection);
            Assert.IsFalse(domain.IsFaulted);
            Assert.DoesNotThrow(() => domain.EnterBattle(new RejectedGateBootstrapper()));
            domain.Shutdown();
        }

        [Test]
        public void SessionFailure_ReturnsToLobbyWithoutSettlement()
        {
            var settlement = new CountingFeature("end_settlement");
            var factory = new TestFeatureFactoryProvider(new CountingFeature("demo_lobby"),
                new ControlledAttachFeature(), new CountingFeature("root_debug"), settlement);
            var domain = new GameFlowDomain(new TestRuntimeServices(), factory,
                new FailingSessionFactory(), new RecordingLogSink());
            domain.Start();
            domain.Tick(0.016f);
            domain.EnterBattle(null);
            domain.Tick(0.016f);

            for (var i = 0; i < 6 && domain.CurrentPhase != MobaRootState.Lobby; i++)
                domain.Tick(0.016f);

            Assert.AreEqual(MobaRootState.Lobby, domain.CurrentPhase);
            Assert.AreEqual(MobaBattleExitKind.SessionFailed, domain.LastBattleExitKind);
            Assert.AreEqual(0, settlement.AttachCount);
            Assert.IsFalse(domain.IsFaulted);
            domain.Shutdown();
        }

        [TestCase(BattleSyncMode.Lockstep)]
        [TestCase(BattleSyncMode.SnapshotAuthority)]
        public void PresentationFlow_RouteReplacementAndNextMatchRetireOldModules(BattleSyncMode mode)
        {
            using var fixture = new PresentationFlowFixture();
            fixture.Enter("match-a", mode);
            var first = fixture.Sessions[0];
            var oldSnapshots = first.Context.FrameSnapshots;
            FeedPresentation(oldSnapshots, "match-a", 10, 45000);
            Assert.That(fixture.State.Clock.RemainingMilliseconds, Is.EqualTo(45000));
            Assert.That(fixture.Outcome.LatestFrame, Is.EqualTo(10));
            Assert.That(fixture.Modules.Count, Is.EqualTo(1), "跨阶段保留不能重复安装模块。");

            first.Runtime.SnapshotRouting.Dispose();
            FeedPresentation(oldSnapshots, "match-a", 11, 44000);
            Assert.That(fixture.State.Clock.RemainingMilliseconds, Is.EqualTo(45000));
            fixture.Domain.Tick(.016f);
            Assert.That(fixture.Modules[0].DisposeCount, Is.EqualTo(1));
            first.RebuildRoute();
            fixture.Domain.Tick(.016f);
            fixture.Domain.Tick(.016f);
            Assert.That(fixture.Modules.Count, Is.EqualTo(2));
            Assert.That(fixture.State.Clock.RemainingMilliseconds, Is.EqualTo(45000));
            FeedPresentation(oldSnapshots, "match-a", 12, 43000);
            Assert.That(fixture.Modules[0].Received, Is.EqualTo(1));
            Assert.That(fixture.Modules[1].Received, Is.Zero);
            FeedPresentation(first.Context.FrameSnapshots, "match-a", 13, 42000);
            Assert.That(fixture.Modules[1].Received, Is.EqualTo(1));
            Assert.That(fixture.State.Clock.RemainingMilliseconds, Is.EqualTo(42000));

            fixture.Domain.ReturnToBoot();
            fixture.PumpUntil(() => fixture.Domain.CurrentPhase == MobaRootState.Lobby);
            Assert.That(first.DetachCount, Is.EqualTo(1));
            Assert.That(fixture.Modules[1].DisposeCount, Is.EqualTo(1));
            Assert.That(fixture.Services.Features.TryGet<IBattleGameplayPresentationSource>(out _), Is.False);
            var priorState = fixture.State;
            fixture.Enter("match-b", mode);
            Assert.That(fixture.State, Is.SameAs(priorState), "流程复用状态对象，开局必须清除前局数据。");
            Assert.That(fixture.State.MatchId, Is.EqualTo("match-b"));
            Assert.That(fixture.State.HasClock, Is.False);
            Assert.That(fixture.State.HasMatch, Is.False);
            Assert.That(fixture.Outcome.LatestFrame, Is.EqualTo(-1));
            FeedPresentation(oldSnapshots, "match-a", 99, 1);
            first.RaiseFailure();
            fixture.Domain.Tick(.016f);
            Assert.That(fixture.State.HasClock, Is.False);
            Assert.That(fixture.Domain.CurrentBattlePhase, Is.EqualTo(MobaBattleState.InMatch));
            FeedPresentation(fixture.Sessions[1].Context.FrameSnapshots, "match-b", 1, 60000);
            Assert.That(fixture.Modules.Count, Is.EqualTo(3));
            Assert.That(fixture.Modules[2].Received, Is.EqualTo(1));
            Assert.That(fixture.State.Clock.RemainingMilliseconds, Is.EqualTo(60000));
            Assert.That(fixture.Outcome.LatestFrame, Is.EqualTo(1));
            Assert.That(fixture.Log.Exceptions, Is.Empty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PresentationFlow_BindFailureFaultsAndCleansWithoutAutomaticRetry(bool failDuringTick)
        {
            using var fixture = new PresentationFlowFixture();
            if (failDuringTick) fixture.Enter("bind-failure", BattleSyncMode.Lockstep);
            fixture.FailNextBind = true;
            if (failDuringTick)
                fixture.Sessions[0].RebuildRoute();
            else
                fixture.Domain.EnterBattle(new PresentationBootstrapper("bind-failure", BattleSyncMode.Lockstep));
            fixture.PumpUntil(() => fixture.Domain.IsFaulted);
            var module = fixture.Modules[fixture.Modules.Count - 1];
            var session = fixture.Sessions[0];
            Assert.That(module.DisposeCount, Is.EqualTo(1));
            Assert.That(module.Received, Is.Zero);
            Assert.That(session.DetachCount, Is.EqualTo(1));
            Assert.That(session.Context.FrameSnapshots, Is.Null);
            Assert.That(fixture.Services.Features.TryGet<IBattleGameplayPresentationSource>(out _), Is.False);
            var attempts = fixture.Modules.Count;
            for (var i = 0; i < 3; i++) fixture.Domain.Tick(.016f);
            Assert.That(fixture.Modules.Count, Is.EqualTo(attempts), "默认 FaultFlow 不自动重试模块。");
            Assert.That(fixture.Log.Exceptions.Count, Is.EqualTo(1));
            StringAssert.Contains("presentation-bind", fixture.Log.Exceptions[0].ToString());
            Assert.Throws<InvalidOperationException>(() => fixture.Domain.EnterBattle(
                new PresentationBootstrapper("next", BattleSyncMode.Lockstep)));
        }

        [UnityTest]
        public IEnumerator PresentationFlow_ReturnLobbyWaitsForSessionDetachBeforeNextMatch()
        {
            using var fixture = new PresentationFlowFixture();
            fixture.Enter("async-exit", BattleSyncMode.Lockstep);
            var session = fixture.Sessions[0];
            var oldSnapshots = session.Context.FrameSnapshots;
            FeedPresentation(oldSnapshots, "async-exit", 1, 45000);
            session.DetachGate = new TaskCompletionSource<bool>();
            try
            {
                fixture.Domain.ReturnToBoot();
                fixture.Domain.Tick(.016f);
                fixture.Domain.Tick(.016f);
                Assert.That(fixture.Domain.CurrentPhase, Is.EqualTo(MobaRootState.Battle));
                Assert.That(session.DetachCount, Is.Zero);
                Assert.That(fixture.Modules[0].DisposeCount, Is.EqualTo(1));
                FeedPresentation(oldSnapshots, "async-exit", 2, 40000);
                Assert.That(fixture.State.Clock.RemainingMilliseconds, Is.EqualTo(45000));
                Assert.That(fixture.Modules[0].Received, Is.EqualTo(1));
                Assert.Throws<InvalidOperationException>(() => fixture.Domain.EnterBattle(
                    new PresentationBootstrapper("too-early", BattleSyncMode.Lockstep)));
                session.DetachGate.SetResult(true);
                for (var i = 0; i < 60 && fixture.Domain.CurrentPhase != MobaRootState.Lobby; i++)
                {
                    fixture.Domain.Tick(.016f);
                    yield return null;
                }
                Assert.That(fixture.Domain.CurrentPhase, Is.EqualTo(MobaRootState.Lobby));
                Assert.That(session.DetachCount, Is.EqualTo(1));
                fixture.Enter("after-async", BattleSyncMode.Lockstep);
                FeedPresentation(oldSnapshots, "async-exit", 100, 1);
                Assert.That(fixture.State.HasClock, Is.False);
                Assert.That(fixture.Modules.Count, Is.EqualTo(2));
            }
            finally { session.DetachGate.TrySetResult(true); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PresentationFlow_CompletedOrFailedSessionCanEnterNextMatch(bool completed)
        {
            using var fixture = new PresentationFlowFixture();
            fixture.Enter("terminal-a", BattleSyncMode.Lockstep);
            var first = fixture.Sessions[0];
            var oldSnapshots = first.Context.FrameSnapshots;
            FeedPresentation(oldSnapshots, "terminal-a", 5, 45000, completed);
            if (!completed) first.RaiseFailure();
            fixture.PumpUntil(() => completed
                ? fixture.Domain.CurrentBattlePhase == MobaBattleState.End
                : fixture.Domain.CurrentPhase == MobaRootState.Lobby);
            Assert.That(first.DetachCount, Is.EqualTo(1));
            Assert.That(fixture.Modules[0].DisposeCount, Is.EqualTo(1));
            Assert.That(fixture.Settlement.AttachCount, Is.EqualTo(completed ? 1 : 0));
            if (completed)
            {
                Assert.That(fixture.Outcome.HasAuthoritativeResult, Is.True);
                Assert.That(fixture.State.HasAuthoritativeResult, Is.True);
                fixture.Domain.ReturnToBoot();
                fixture.PumpUntil(() => fixture.Domain.CurrentPhase == MobaRootState.Lobby);
            }
            fixture.Enter("terminal-b", BattleSyncMode.Lockstep);
            Assert.That(fixture.State.HasAuthoritativeResult, Is.False);
            Assert.That(fixture.Outcome.HasAuthoritativeResult, Is.False);
            FeedPresentation(oldSnapshots, "terminal-a", 99, 1, true);
            first.RaiseFailure();
            fixture.Domain.Tick(.016f);
            Assert.That(fixture.Domain.CurrentBattlePhase, Is.EqualTo(MobaBattleState.InMatch));
            FeedPresentation(fixture.Sessions[1].Context.FrameSnapshots, "terminal-b", 1, 60000);
            Assert.That(fixture.Outcome.LatestFrame, Is.EqualTo(1));
            Assert.That(fixture.State.Clock.RemainingMilliseconds, Is.EqualTo(60000));
        }

        [TestCase(BattleSyncMode.Lockstep)]
        [TestCase(BattleSyncMode.SnapshotAuthority)]
        public void PresentationConsumers_RealHudSurvivesRouteReplacementAndResetsForNextMatch(BattleSyncMode mode)
        {
            using var fixture = new PresentationFlowFixture(realConsumers: true);
            fixture.Enter("hud-a", mode);
            var session = fixture.Sessions[0];
            session.Context.LocalActorId = 7;
            fixture.Domain.Tick(.016f);
            var hud = fixture.Huds[0];
            var module = fixture.HudModules[0];
            var clock = module.Label("MatchClock/Time");
            var score = module.Label("MatchState/Score");
            var respawn = module.Label("RespawnClock/Remaining");
            var snapshots = session.Context.FrameSnapshots;
            FeedPresentation(snapshots, "hud-a", 10, 45000);
            FeedRespawns(snapshots, 10, new GameplayRespawnData(7, 2500));
            Assert.That(clock.text, Is.EqualTo("00:45"));
            Assert.That(score.text, Is.EqualTo("10 : 0"));
            Assert.That(respawn.text, Is.EqualTo("复活 3 秒"));
            Assert.That(respawn.transform.parent.gameObject.activeSelf, Is.True);

            session.Runtime.SnapshotRouting.Dispose();
            FeedPresentation(snapshots, "hud-a", 11, 1);
            Assert.That(clock.text, Is.EqualTo("00:45"));
            fixture.Domain.Tick(.016f);
            Assert.That(ReadField<BattleHudSnapshotController>(hud, "_snapshotController")
                .IsBoundTo(session.Context), Is.False);
            session.RebuildRoute();
            fixture.Domain.Tick(.016f);
            fixture.Domain.Tick(.016f);
            Assert.That(fixture.Huds.Count, Is.EqualTo(1));
            Assert.That(fixture.HudModules.Count, Is.EqualTo(1), "同局换路由保留实际 HUD 模块。");
            Assert.That(ReadField<BattleHudSnapshotController>(hud, "_snapshotController")
                .IsBoundTo(session.Context), Is.True);
            Assert.That(clock.text, Is.EqualTo("00:45"));
            FeedPresentation(session.Context.FrameSnapshots, "hud-a", 13, 42000);
            FeedRespawns(session.Context.FrameSnapshots, 13);
            Assert.That(clock.text, Is.EqualTo("00:42"));
            Assert.That(score.text, Is.EqualTo("13 : 0"));
            Assert.That(respawn.transform.parent.gameObject.activeSelf, Is.False);

            fixture.Domain.ReturnToBoot();
            fixture.PumpUntil(() => fixture.Domain.CurrentPhase == MobaRootState.Lobby);
            Assert.That(module.DisposeCount, Is.EqualTo(1));
            Assert.That(clock == null && score == null && respawn == null, Is.True);
            Assert.That(fixture.Services.Features.TryGet<BattlePresentationSessionContext>(out _), Is.False);
            fixture.Enter("hud-b", mode);
            var next = fixture.HudModules[1];
            Assert.That(next.Root.Find("MatchClock").gameObject.activeSelf, Is.False);
            Assert.That(next.Root.Find("MatchState").gameObject.activeSelf, Is.False);
            Assert.That(next.Root.Find("RespawnClock").gameObject.activeSelf, Is.False);
            FeedPresentation(snapshots, "hud-a", 99, 1, true);
            Assert.That(next.Root.Find("MatchState").gameObject.activeSelf, Is.False);
            FeedPresentation(fixture.Sessions[1].Context.FrameSnapshots, "hud-b", 1, 60000);
            Assert.That(next.Label("MatchClock/Time").text, Is.EqualTo("01:00"));
            Assert.That(next.Label("MatchState/Score").text, Is.EqualTo("1 : 0"));
            Assert.That(fixture.Settlements, Is.Empty);
            Assert.That(fixture.Log.Exceptions, Is.Empty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PresentationConsumers_RealSettlementReadsFinalProjectionAndRetiresBeforeNextMatch(bool completed)
        {
            using var fixture = new PresentationFlowFixture(realConsumers: true);
            fixture.Enter("summary-a", BattleSyncMode.Lockstep);
            var session = fixture.Sessions[0];
            var snapshots = session.Context.FrameSnapshots;
            var clock = fixture.HudModules[0].Label("MatchClock/Time");
            FeedPresentation(snapshots, "summary-a", 90, 0, completed);
            if (!completed) session.RaiseFailure();
            fixture.PumpUntil(() => completed
                ? fixture.Domain.CurrentBattlePhase == MobaBattleState.End
                : fixture.Domain.CurrentPhase == MobaRootState.Lobby);
            Assert.That(clock == null, Is.True, "结算或失败退出前实际 HUD 已销毁。");
            Assert.That(fixture.HudModules[0].DisposeCount, Is.EqualTo(1));
            Assert.That(fixture.Settlements.Count, Is.EqualTo(completed ? 1 : 0));
            BattleEndSummary captured = null;
            if (completed)
            {
                var settlement = fixture.Settlements[0];
                captured = ReadField<BattleEndSummary>(settlement, "_summary");
                Assert.That(captured.HasAuthoritativeResult, Is.True);
                Assert.That(captured.MatchId, Is.EqualTo("summary-a"));
                Assert.That(captured.Team1Score, Is.EqualTo(90));
                Assert.That(captured.WinningTeamId, Is.EqualTo(1));
                Assert.That(captured.EndReason, Is.EqualTo("score"));
                Assert.That(captured.MatchDurationFrames, Is.EqualTo(90));
                Assert.That(captured.MatchDurationSeconds, Is.EqualTo(90));
                FeedPresentation(snapshots, "summary-a", 999, 1, true);
                Assert.That(captured.Team1Score, Is.EqualTo(90));
                /*
                 * 调用实际结算按钮所用命令端口，不在无头测试内执行 IMGUI 绘制。
                 */
                ReadField<IFlowCommandSink>(settlement, "_flowSink").RequestReturnLobby();
                fixture.PumpUntil(() => fixture.Domain.CurrentPhase == MobaRootState.Lobby);
                Assert.That(ReadField<BattleEndSummary>(settlement, "_summary").HasAuthoritativeResult, Is.False);
                Assert.That(ReadField<IFlowCommandSink>(settlement, "_flowSink"), Is.Null);
            }
            fixture.Enter("summary-b", BattleSyncMode.Lockstep);
            Assert.That(fixture.State.HasAuthoritativeResult, Is.False);
            FeedPresentation(snapshots, "summary-a", 1000, 1, true);
            session.RaiseFailure();
            fixture.Domain.Tick(.016f);
            Assert.That(fixture.Domain.CurrentBattlePhase, Is.EqualTo(MobaBattleState.InMatch));
            FeedPresentation(fixture.Sessions[1].Context.FrameSnapshots, "summary-b", 1, 60000);
            Assert.That(fixture.HudModules[1].Label("MatchState/Score").text, Is.EqualTo("1 : 0"));
            if (captured != null)
            {
                FeedPresentation(fixture.Sessions[1].Context.FrameSnapshots, "summary-b", 2, 59000, true);
                fixture.PumpUntil(() => fixture.Domain.CurrentBattlePhase == MobaBattleState.End);
                Assert.That(fixture.Settlements.Count, Is.EqualTo(2));
                var nextSummary = ReadField<BattleEndSummary>(fixture.Settlements[1], "_summary");
                Assert.That(nextSummary, Is.Not.SameAs(captured));
                Assert.That(nextSummary.MatchId, Is.EqualTo("summary-b"));
                Assert.That(nextSummary.Team1Score, Is.EqualTo(2));
                Assert.That(captured.MatchId, Is.EqualTo("summary-a"));
                Assert.That(captured.Team1Score, Is.EqualTo(90));
            }
            Assert.That(fixture.Log.Exceptions, Is.Empty);
        }

        [TestCase(BattleSyncMode.Lockstep)]
        [TestCase(BattleSyncMode.SnapshotAuthority)]
        public void PresentationConsumers_FormalCompositionReplacesOnlyHud(BattleSyncMode mode)
        {
            const string hudId = "score_only";
            var gameplayId = GameplayPresentationProfileCatalog.DefaultGameplayId;
            var profiles = new List<GameplayPresentationProfile>();
            var defaults = UnityGameplayPresentationProfileCatalogLoader.Default;
            var standard = defaults.Get(gameplayId);
            foreach (var profile in defaults.Profiles)
            {
                profiles.Add(profile.GameplayId == gameplayId
                    ? new GameplayPresentationProfile(gameplayId, hudId, profile.ProjectionModuleId,
                        profile.SettlementModuleId, new List<string>(profile.AssetPaths).ToArray())
                    : profile);
            }
            var customHuds = new List<ScoreOnlyHudModule>();
            var modules = GameplayPresentationModuleRegistry.CreateStandard().RegisterHud(hudId, () =>
            {
                var module = new ScoreOnlyHudModule();
                customHuds.Add(module);
                return module;
            });
            var provider = new UnityMobaFeatureFactoryProvider(new GameplayPresentationProfileCatalog(profiles), modules);
            using var fixture = new PresentationFlowFixture(realConsumers: true, presentationProvider: provider);
            Assert.That(customHuds, Is.Empty);

            fixture.Enter("score-hud-a", mode);
            fixture.Domain.Tick(.016f);
            Assert.That(customHuds, Has.Count.EqualTo(1));
            var first = customHuds[0];
            Assert.That(first.Label.transform.parent.Find("MatchClock"), Is.Null);
            Assert.That(fixture.State.HudModuleId, Is.EqualTo(hudId));
            Assert.That(fixture.State.ProjectionModuleId, Is.EqualTo(standard.ProjectionModuleId));
            Assert.That(fixture.State.SettlementModuleId, Is.EqualTo(standard.SettlementModuleId));
            var snapshots = fixture.Sessions[0].Context.FrameSnapshots;
            FeedPresentation(snapshots, "score-hud-a", 12, 45000);
            Assert.That(fixture.State.Match.Team1Score, Is.EqualTo(12));
            Assert.That(first.Label.text, Is.EqualTo("Score: 12"));

            FeedPresentation(snapshots, "score-hud-a", 90, 0, ended: true);
            fixture.PumpUntil(() => fixture.Domain.CurrentBattlePhase == MobaBattleState.End);
            Assert.That(first.Label == null, Is.True);
            Assert.That(first.DisposeCount, Is.EqualTo(1));
            Assert.That(fixture.Settlements, Has.Count.EqualTo(1));
            var settlement = fixture.Settlements[0];
            var summary = ReadField<BattleEndSummary>(settlement, "_summary");
            Assert.That(summary.HasAuthoritativeResult, Is.True);
            Assert.That(summary.MatchId, Is.EqualTo("score-hud-a"));
            Assert.That(summary.Team1Score, Is.EqualTo(90));

            ReadField<IFlowCommandSink>(settlement, "_flowSink").RequestReturnLobby();
            fixture.PumpUntil(() => fixture.Domain.CurrentPhase == MobaRootState.Lobby);
            fixture.Enter("score-hud-b", mode);
            Assert.That(customHuds, Has.Count.EqualTo(2));
            Assert.That(customHuds[1].Label.text, Is.EqualTo("Score: --"));
            FeedPresentation(fixture.Sessions[1].Context.FrameSnapshots, "score-hud-b", 4, 50000);
            Assert.That(customHuds[1].Label.text, Is.EqualTo("Score: 4"));
            Assert.That(first.DisposeCount, Is.EqualTo(1));
            Assert.That(fixture.Log.Exceptions, Is.Empty);
        }

        [UnityTest]
        public IEnumerator PresentationConsumers_RealHudIsReleasedWhileAsyncSessionExitIsPending()
        {
            using var fixture = new PresentationFlowFixture(realConsumers: true);
            fixture.Enter("hud-async", BattleSyncMode.Lockstep);
            var session = fixture.Sessions[0];
            var snapshots = session.Context.FrameSnapshots;
            var clock = fixture.HudModules[0].Label("MatchClock/Time");
            session.DetachGate = new TaskCompletionSource<bool>();
            try
            {
                fixture.Domain.ReturnToBoot();
                fixture.Domain.Tick(.016f);
                fixture.Domain.Tick(.016f);
                Assert.That(clock == null, Is.True);
                Assert.That(fixture.HudModules[0].DisposeCount, Is.EqualTo(1));
                Assert.That(fixture.Services.Features.TryGet<BattlePresentationSessionContext>(out _), Is.False);
                Assert.That(session.DetachCount, Is.Zero);
                Assert.That(fixture.Domain.CurrentPhase, Is.EqualTo(MobaRootState.Battle));
                FeedPresentation(snapshots, "hud-async", 99, 1, true);
                Assert.That(fixture.State.HasAuthoritativeResult, Is.False);
                Assert.That(fixture.Settlements, Is.Empty);
                session.DetachGate.SetResult(true);
                for (var i = 0; i < 60 && fixture.Domain.CurrentPhase != MobaRootState.Lobby; i++)
                {
                    fixture.Domain.Tick(.016f);
                    yield return null;
                }
                Assert.That(fixture.Domain.CurrentPhase, Is.EqualTo(MobaRootState.Lobby));
                fixture.Enter("hud-after-async", BattleSyncMode.Lockstep);
                Assert.That(fixture.HudModules.Count, Is.EqualTo(2));
                Assert.That(fixture.Log.Exceptions, Is.Empty);
            }
            finally { session.DetachGate.TrySetResult(true); }
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void PresentationConsumers_RealHudPartialBindFailureCleansUiAndLocksFlow(bool cleanupFails, bool sharedUi)
        {
            using var fixture = new PresentationFlowFixture(realConsumers: true);
            using var ui = sharedUi ? new SharedHudUi() : null;
            fixture.FailNextHudBind = true;
            fixture.FailNextHudDispose = cleanupFails;
            fixture.Domain.EnterBattle(new PresentationBootstrapper("hud-bind-failure", BattleSyncMode.Lockstep));
            fixture.PumpUntil(() => fixture.Domain.IsFaulted);
            Assert.That(fixture.HudModules.Count, Is.EqualTo(1));
            Assert.That(fixture.HudModules[0].DisposeCount, Is.EqualTo(1));
            if (ui == null) Assert.That(fixture.HudModules[0].Root == null, Is.True);
            else
            {
                Assert.That(fixture.HudModules[0].Root, Is.SameAs(ui.Main));
                ui.AssertPreserved();
            }
            Assert.That(fixture.HudModules[0].ClockRoot == null, Is.True);
            Assert.That(fixture.Services.Features.TryGet<BattlePresentationSessionContext>(out _), Is.False);
            Assert.That(fixture.Sessions[0].DetachCount, Is.EqualTo(1));
            Assert.That(fixture.Log.Exceptions.Count, Is.EqualTo(1));
            StringAssert.Contains("hud-bind", fixture.Log.Exceptions[0].ToString());
            if (cleanupFails) StringAssert.Contains("hud-dispose", fixture.Log.Exceptions[0].ToString());
            fixture.Domain.Tick(.016f);
            Assert.That(fixture.HudModules.Count, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PresentationConsumers_HudStateReplacementOwnsPreparedModuleWhenOldDisposeFails(bool cleanupFails)
        {
            using var fixture = new PresentationFlowFixture(realConsumers: true);
            fixture.Enter("hud-target", BattleSyncMode.Lockstep);
            var old = fixture.HudModules[0];
            old.FailDisposeOnce = cleanupFails;
            var nextState = new BattleGameplayPresentationState();
            nextState.SetLaunch(1, Array.Empty<MobaPlayerLoadout>(), "p1", matchId: "hud-target");
            nextState.SelectModules(1, "team_deathmatch", "team_deathmatch", "team_deathmatch");
            var phase = new GamePhaseContext(fixture.Services.Host, fixture.Services.Features, null, nextState);
            /*
             * 直接给实际 HUD 提供新状态以覆盖目标重绑，不把该注入算作流程域自然换局。
             */
            if (cleanupFails)
            {
                var failure = Assert.Throws<InvalidOperationException>(() => fixture.Huds[0].Tick(phase, .016f));
                StringAssert.Contains("hud-dispose", failure.Message);
                Assert.That(fixture.HudModules[1].DisposeCount, Is.EqualTo(1));
                Assert.That(fixture.HudModules[1].ClockRoot == null, Is.True,
                    "旧模块释放失败也不能遗留尚未交接的新模块。");
            }
            else
            {
                fixture.Huds[0].Tick(phase, .016f);
                fixture.Huds[0].Tick(phase, .016f);
                Assert.That(fixture.HudModules.Count, Is.EqualTo(2));
                Assert.That(old.DisposeCount, Is.EqualTo(1));
                Assert.That(old.ClockRoot == null, Is.True);
                var clock = new GameplayClockData(1, GameplayClockPhase.Running, 90000, 33000, "hud-target", 1);
                nextState.Apply(in clock);
                Assert.That(fixture.HudModules[1].Label("MatchClock/Time").text, Is.EqualTo("00:33"));
                fixture.State.Reset();
                Assert.That(fixture.HudModules[1].Root.Find("MatchClock").gameObject.activeSelf, Is.True);
            }
        }

        [TestCase(BattleSyncMode.Lockstep)]
        [TestCase(BattleSyncMode.SnapshotAuthority)]
        public void PresentationConsumers_SharedUiSurvivesHudExitAndNextMatch(BattleSyncMode mode)
        {
            using var fixture = new PresentationFlowFixture(realConsumers: true);
            using var ui = new SharedHudUi();
            fixture.Enter("shared-a", mode);
            var module = fixture.HudModules[0];
            Assert.That(module.Root, Is.SameAs(ui.Main));
            var owned = new List<GameObject>();
            foreach (Transform child in ui.Main)
                if (child.gameObject != ui.Sibling) owned.Add(child.gameObject);
            Assert.That(owned.Count, Is.GreaterThanOrEqualTo(5), "包含玩法 HUD、失败提示及实际输入 UI。");
            var lateSibling = ui.AddSibling("UnrelatedLateUi");
            var oldSnapshots = fixture.Sessions[0].Context.FrameSnapshots;
            FeedPresentation(oldSnapshots, "shared-a", 10, 45000);
            Assert.That(module.Label("MatchClock/Time").text, Is.EqualTo("00:45"));

            fixture.Domain.ReturnToBoot();
            fixture.PumpUntil(() => fixture.Domain.CurrentPhase == MobaRootState.Lobby);
            foreach (var child in owned) Assert.That(child == null, Is.True);
            Assert.That(lateSibling != null, Is.True, "挂载后新增的旁支 UI 仍由其原消费者持有。");
            ui.AssertPreserved(lateSibling);
            Assert.That(module.DisposeCount, Is.EqualTo(1));
            Assert.That(fixture.Services.Features.TryGet<BattlePresentationSessionContext>(out _), Is.False);

            fixture.Enter("shared-b", mode);
            var next = fixture.HudModules[1];
            Assert.That(next.Root, Is.SameAs(ui.Main));
            FeedPresentation(oldSnapshots, "shared-a", 99, 1, true);
            Assert.That(next.ClockRoot.activeSelf, Is.False);
            FeedPresentation(fixture.Sessions[1].Context.FrameSnapshots, "shared-b", 1, 60000);
            Assert.That(next.Label("MatchClock/Time").text, Is.EqualTo("01:00"));
            fixture.Domain.ReturnToBoot();
            fixture.PumpUntil(() => fixture.Domain.CurrentPhase == MobaRootState.Lobby);
            Assert.That(lateSibling != null, Is.True);
            ui.AssertPreserved(lateSibling);
            Assert.That(fixture.Log.Exceptions, Is.Empty);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void PresentationConsumers_HudFactoryFailureReleasesOnlyOwnedUi(bool sharedUi, bool returnsNull)
        {
            using var fixture = new PresentationFlowFixture(realConsumers: true);
            using var ui = sharedUi ? new SharedHudUi() : null;
            fixture.ThrowNextHudFactory = !returnsNull;
            fixture.ReturnNullNextHudFactory = returnsNull;
            fixture.Domain.EnterBattle(new PresentationBootstrapper("hud-factory-failure", BattleSyncMode.Lockstep));
            fixture.PumpUntil(() => fixture.Domain.IsFaulted);
            Assert.That(fixture.HudModules, Is.Empty, "没有返回的模块不能被宿主绑定或释放。");
            Assert.That(fixture.HudFactoryCalls, Is.EqualTo(1));
            AssertHudFailureReleased(fixture, ui);
            StringAssert.Contains(returnsNull ? "Gameplay HUD module factory returned null: team_deathmatch"
                : "hud-factory", fixture.Log.Exceptions[0].ToString());
            fixture.Domain.Tick(.016f);
            Assert.That(fixture.HudFactoryCalls, Is.EqualTo(1), "标准故障流程不自动重试工厂。");
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void PresentationConsumers_HudInitialActorFailureDisposesPreparedModule(bool sharedUi, bool cleanupFails)
        {
            using var fixture = new PresentationFlowFixture(realConsumers: true);
            using var ui = sharedUi ? new SharedHudUi() : null;
            fixture.FailNextHudLocalActor = true;
            fixture.FailNextHudDispose = cleanupFails;
            fixture.Domain.EnterBattle(new PresentationBootstrapper("hud-actor-failure", BattleSyncMode.Lockstep));
            fixture.PumpUntil(() => fixture.Domain.IsFaulted);
            Assert.That(fixture.HudModules.Count, Is.EqualTo(1));
            Assert.That(fixture.HudModules[0].DisposeCount, Is.EqualTo(1));
            Assert.That(fixture.HudModules[0].ClockRoot == null, Is.True);
            AssertHudFailureReleased(fixture, ui);
            StringAssert.Contains("hud-local-actor", fixture.Log.Exceptions[0].ToString());
            if (cleanupFails) StringAssert.Contains("hud-dispose", fixture.Log.Exceptions[0].ToString());
            fixture.Domain.Tick(.016f);
            Assert.That(fixture.HudFactoryCalls, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PresentationConsumers_HudActorTickFailureReleasesInstalledConsumers(bool sharedUi)
        {
            using var fixture = new PresentationFlowFixture(realConsumers: true);
            using var ui = sharedUi ? new SharedHudUi() : null;
            fixture.Enter("hud-actor-tick", BattleSyncMode.Lockstep);
            var module = fixture.HudModules[0];
            var snapshots = fixture.Sessions[0].Context.FrameSnapshots;
            FeedPresentation(snapshots, "hud-actor-tick", 1, 45000);
            Assert.That(module.Label("MatchClock/Time").text, Is.EqualTo("00:45"));
            module.FailLocalActorOnce = true;
            fixture.Sessions[0].Context.LocalActorId = 7;
            fixture.Domain.Tick(.016f);
            fixture.PumpUntil(() => fixture.Domain.IsFaulted);
            Assert.That(module.DisposeCount, Is.EqualTo(1));
            Assert.That(module.ClockRoot == null, Is.True);
            AssertHudFailureReleased(fixture, ui);
            StringAssert.Contains("hud-local-actor", fixture.Log.Exceptions[0].ToString());
            FeedPresentation(snapshots, "hud-actor-tick", 99, 1, true);
            Assert.That(fixture.State.HasAuthoritativeResult, Is.False);
            Assert.That(fixture.Settlements, Is.Empty);
            fixture.Domain.Tick(.016f);
            Assert.That(fixture.HudFactoryCalls, Is.EqualTo(1));
        }

        private static void AssertHudFailureReleased(PresentationFlowFixture fixture, SharedHudUi ui)
        {
            if (ui != null)
            {
                Assert.That(fixture.LastHudFactoryRoot, Is.SameAs(ui.Main));
                ui.AssertPreserved();
            }
            else Assert.That(fixture.LastHudFactoryRoot == null, Is.True, "独立 Canvas 随 HUD 清理。");
            Assert.That(fixture.Services.Features.TryGet<BattlePresentationSessionContext>(out _), Is.False);
            Assert.That(fixture.Sessions[0].DetachCount, Is.EqualTo(1));
            Assert.That(fixture.Log.Exceptions.Count, Is.EqualTo(1));
        }

        /*
         * 只创建和销毁本用例的共享 UI；EditMode 中显式补足未触发的 Awake，
         * 仍由正式 UIRoot 构造 Canvas 与层根，不伪造借用端口。
         */
        private sealed class SharedHudUi : IDisposable
        {
            private readonly GameObject _owner = new GameObject("ProjectionSharedUi");
            private readonly UIRoot _root;
            private readonly Canvas _canvas;
            internal readonly RectTransform Main;
            internal readonly GameObject Sibling;

            internal SharedHudUi()
            {
                _root = _owner.AddComponent<UIRoot>();
                if (_root.UI == null)
                    typeof(UIRoot).GetMethod("Awake", System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic).Invoke(_root, null);
                _canvas = _root.Canvas;
                Assert.That(_root.TryGetLayerRoot(UILayer.Main, out var main), Is.True);
                Main = (RectTransform)main;
                Sibling = AddSibling("UnrelatedUi");
            }

            internal GameObject AddSibling(string name)
            {
                var sibling = new GameObject(name, typeof(RectTransform));
                sibling.transform.SetParent(Main, false);
                return sibling;
            }

            internal void AssertPreserved(GameObject lateSibling = null)
            {
                Assert.That(_root != null && _canvas != null && Main != null && Sibling != null, Is.True);
                Assert.That(_root.Canvas, Is.SameAs(_canvas));
                Assert.That(_root.TryGetLayerRoot(UILayer.Main, out var current), Is.True);
                Assert.That(current, Is.SameAs(Main));
                Assert.That(Sibling.transform.parent, Is.SameAs(Main));
                if (lateSibling != null) Assert.That(lateSibling.transform.parent, Is.SameAs(Main));
                Assert.That(Main.childCount, Is.EqualTo(lateSibling == null ? 1 : 2), "不得残留 HUD 子节点或删除其他消费者。");
            }

            public void Dispose() => UnityEngine.Object.DestroyImmediate(_owner);
        }

        private static T ReadField<T>(object target, string name) => (T)target.GetType()
            .GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .GetValue(target);

        private static void FeedRespawns(FrameSnapshotDispatcher snapshots, int frame, params GameplayRespawnData[] entries) =>
            snapshots.Feed(new FramePacket(new WorldId("presentation-flow"), new FrameIndex(frame),
                Array.Empty<PlayerInputCommand>(), new WorldStateSnapshot(GameplayRespawnSnapshotRoute.OpCode,
                    GameplayRespawnSnapshotCodec.Encode(entries))));

        private static void FeedPresentation(FrameSnapshotDispatcher snapshots, string matchId, int frame,
            int remaining, bool ended = false)
        {
            var phase = ended ? GameplayClockPhase.Ended : GameplayClockPhase.Running;
            var clock = new GameplayClockData(1, phase, 90000, remaining, matchId, frame);
            var match = new GameplayMatchData(1, phase, frame, 0, ended ? 1 : 0,
                ended ? frame : 0, ended ? "score" : string.Empty, matchId, frame);
            snapshots.Feed(new FramePacket(new WorldId("presentation-flow"), new FrameIndex(frame),
                Array.Empty<PlayerInputCommand>(), new WorldStateSnapshot(GameplayClockSnapshotRoute.OpCode,
                    GameplayClockSnapshotCodec.Encode(in clock))));
            snapshots.Feed(new FramePacket(new WorldId("presentation-flow"), new FrameIndex(frame),
                Array.Empty<PlayerInputCommand>(), new WorldStateSnapshot(GameplayMatchSnapshotRoute.OpCode,
                    GameplayMatchSnapshotCodec.Encode(in match))));
        }

        /*
         * 真实 GameFlowDomain、阶段安装器、Context、Outcome、投影与正式路由组合；
         * 会话就绪信号和异步释放闸门由本地夹具控制，不连接服务器、不模拟权威恢复。
         */
        private sealed class PresentationFlowFixture : IMobaFeatureFactoryProvider, IBattleSessionFeatureFactory, IDisposable
        {
            internal readonly TestRuntimeServices Services = new TestRuntimeServices();
            internal readonly RecordingLogSink Log = new RecordingLogSink();
            internal readonly List<PresentationSession> Sessions = new List<PresentationSession>();
            internal readonly List<FlowProjectionModule> Modules = new List<FlowProjectionModule>();
            internal readonly List<BattleHudFeature> Huds = new List<BattleHudFeature>();
            internal readonly List<FlowHudModule> HudModules = new List<FlowHudModule>();
            internal readonly List<BattleEndSettlementFeature> Settlements = new List<BattleEndSettlementFeature>();
            internal readonly CountingFeature Settlement = new CountingFeature("end_settlement");
            internal readonly GameFlowDomain Domain;
            internal BattleGameplayPresentationState State;
            internal BattleOutcomeState Outcome;
            internal bool FailNextBind;
            internal bool FailNextHudBind;
            internal bool FailNextHudDispose;
            internal bool FailNextHudLocalActor;
            internal bool ThrowNextHudFactory;
            internal bool ReturnNullNextHudFactory;
            internal int HudFactoryCalls;
            internal RectTransform LastHudFactoryRoot;
            private readonly bool _realConsumers;
            private readonly UnityMobaFeatureFactoryProvider _presentationProvider;
            private readonly EventSystem[] _priorEventSystems;

            internal PresentationFlowFixture(bool realConsumers = false,
                UnityMobaFeatureFactoryProvider presentationProvider = null)
            {
                _realConsumers = realConsumers;
                _presentationProvider = presentationProvider;
                _priorEventSystems = UnityEngine.Object.FindObjectsOfType<EventSystem>();
                var host = new PresentationFlowHost();
                if (realConsumers) Services.Host = host;
                Domain = new GameFlowDomain(Services, this, this, Log,
                    flowProfile: MobaBattleFlowProfile.CreateStandard());
                host.Commands = Domain;
                Domain.Start();
                PumpUntil(() => Domain.CurrentPhase == MobaRootState.Lobby);
            }

            internal void Enter(string matchId, BattleSyncMode mode)
            {
                Domain.EnterBattle(new PresentationBootstrapper(matchId, mode));
                PumpUntil(() => Domain.CurrentBattlePhase == MobaBattleState.InMatch);
            }

            internal void PumpUntil(Func<bool> ready)
            {
                for (var i = 0; i < 40; i++)
                {
                    Domain.Tick(.016f);
                    if (ready()) return;
                }
                Assert.Fail($"Flow did not reach target: root={Domain.CurrentPhase}, battle={Domain.CurrentBattlePhase}, fault={Domain.IsFaulted}; " +
                    string.Join("; ", Log.Exceptions));
            }

            public MobaFeatureFactoryRegistry CreateFeatureFactoryRegistry(Func<IBattleSessionFeature> createBattleSessionFeature)
            {
                var formal = (_presentationProvider ?? new UnityMobaFeatureFactoryProvider())
                    .CreateFeatureFactoryRegistry(createBattleSessionFeature);
                var modules = _presentationProvider == null ? CreateProbeModules() : null;
                var registry = new MobaFeatureFactoryRegistry()
                    .Register("context", (in GamePhaseContext ctx) => formal.Create("context", in ctx), formal.GetContract("context"))
                    .Register("session", (in GamePhaseContext ctx) => formal.Create("session", in ctx), formal.GetContract("session"))
                    .Register("battle_outcome", (in GamePhaseContext ctx) => formal.Create("battle_outcome", in ctx), formal.GetContract("battle_outcome"))
                    .Register("gameplay_presentation", (in GamePhaseContext ctx) =>
                    {
                        State = ctx.GameplayPresentation;
                        Outcome = ctx.BattleOutcome;
                        return modules == null ? formal.Create("gameplay_presentation", in ctx)
                            : new BattleGameplayPresentationFeature(modules: modules);
                    }, formal.GetContract("gameplay_presentation"))
                    .Register("end_settlement", (in GamePhaseContext ctx) =>
                    {
                        if (!_realConsumers) return Settlement;
                        if (modules != null) return modules.CreateSettlement(ctx.GameplayPresentation.SettlementModuleId);
                        var feature = (BattleEndSettlementFeature)formal.Create("end_settlement", in ctx);
                        Settlements.Add(feature);
                        return feature;
                    }, formal.GetContract("end_settlement"))
                    .Register("hud", (in GamePhaseContext ctx) =>
                    {
                        if (!_realConsumers) return new CountingFeature("hud");
                        var feature = modules == null ? (BattleHudFeature)formal.Create("hud", in ctx)
                            : new BattleHudFeature(modules);
                        Huds.Add(feature);
                        return feature;
                    }, formal.GetContract("hud"));
                foreach (var id in new[] { "demo_lobby", "formal_lobby", "formal_lobby_ui", "root_debug",
                             "entity", "dungeon_context", "dungeon_scene", "debug_ongui", "loading_screen",
                             "sync", "input", "view" })
                {
                    var captured = id;
                    registry.Register(id, (in GamePhaseContext ctx) => new CountingFeature(captured),
                        formal.Contains(id) ? formal.GetContract(id) : null);
                }
                return registry;
            }

            private GameplayPresentationModuleRegistry CreateProbeModules() =>
                new GameplayPresentationModuleRegistry().RegisterProjection("team_deathmatch", () =>
                {
                    var module = new FlowProjectionModule { FailBind = FailNextBind };
                    FailNextBind = false;
                    Modules.Add(module);
                    return module;
                })
                    .RegisterHud("team_deathmatch", () =>
                    {
                        HudFactoryCalls++;
                        LastHudFactoryRoot = ReadField<BattleHudCanvasController>(Huds[Huds.Count - 1], "_canvasController").Root;
                        if (ThrowNextHudFactory)
                        {
                            ThrowNextHudFactory = false;
                            throw new InvalidOperationException("hud-factory");
                        }
                        if (ReturnNullNextHudFactory)
                        {
                            ReturnNullNextHudFactory = false;
                            return null;
                        }
                        var module = new FlowHudModule { FailBind = FailNextHudBind, FailDisposeOnce = FailNextHudDispose,
                            FailLocalActorOnce = FailNextHudLocalActor };
                        FailNextHudBind = false;
                        FailNextHudDispose = false;
                        FailNextHudLocalActor = false;
                        HudModules.Add(module);
                        return module;
                    })
                    .RegisterSettlement("team_deathmatch", () =>
                    {
                        var feature = new BattleEndSettlementFeature();
                        Settlements.Add(feature);
                        return feature;
                    });
            public IBattleSessionFeature Create(IBattleBootstrapper bootstrapper,
                Func<BattleStartPlan, AbilityKit.Network.Abstractions.IConnection> connectionFactory)
            {
                var session = new PresentationSession(bootstrapper.Build());
                Sessions.Add(session);
                return session;
            }

            public void Dispose()
            {
                foreach (var session in Sessions) session.DetachGate?.TrySetResult(true);
                try { Domain.ShutdownAsync().GetAwaiter().GetResult(); }
                finally
                {
                    if (_realConsumers)
                        foreach (var system in UnityEngine.Object.FindObjectsOfType<EventSystem>())
                            if (Array.IndexOf(_priorEventSystems, system) < 0)
                                UnityEngine.Object.DestroyImmediate(system.gameObject);
                }
            }
        }

        /*
         * 只记录实际模块的装配和释放；UI 创建、状态订阅与呈现全部委托标准模块。
         */
        private sealed class FlowHudModule : IGameplayHudModule
        {
            private readonly TeamDeathmatchHudModule _inner = new TeamDeathmatchHudModule();
            internal RectTransform Root;
            internal GameObject ClockRoot;
            internal bool FailBind;
            internal bool FailDisposeOnce;
            internal bool FailLocalActorOnce;
            internal int DisposeCount;
            public void Bind(RectTransform root, BattleGameplayPresentationState state)
            {
                Root = root;
                var count = root.childCount;
                _inner.Bind(root, state);
                ClockRoot = root.GetChild(count).gameObject;
                if (FailBind) throw new InvalidOperationException("hud-bind");
            }
            internal Text Label(string path) => Root.Find(path).GetComponent<Text>();
            public void SetLocalActorId(int actorId)
            {
                _inner.SetLocalActorId(actorId);
                if (!FailLocalActorOnce) return;
                FailLocalActorOnce = false;
                throw new InvalidOperationException("hud-local-actor");
            }
            public void Dispose()
            {
                DisposeCount++;
                _inner.Dispose();
                if (!FailDisposeOnce) return;
                FailDisposeOnce = false;
                throw new InvalidOperationException("hud-dispose");
            }
        }

        private sealed class ScoreOnlyHudModule : IGameplayHudModule
        {
            private BattleGameplayPresentationState _state;
            internal Text Label;
            internal int DisposeCount;

            public void Bind(RectTransform root, BattleGameplayPresentationState state)
            {
                var node = new GameObject("ScoreOnly", typeof(RectTransform), typeof(Text));
                Label = node.GetComponent<Text>();
                node.transform.SetParent(root, false);
                Label.text = "Score: --";
                _state = state;
                _state.MatchChanged += OnMatch;
                if (_state.HasMatch) OnMatch(_state.Match);
            }

            public void SetLocalActorId(int actorId) { }

            private void OnMatch(GameplayMatchData match) => Label.text = $"Score: {match.Team1Score}";

            public void Dispose()
            {
                DisposeCount++;
                if (_state != null) _state.MatchChanged -= OnMatch;
                _state = null;
                if (Label != null) UnityEngine.Object.DestroyImmediate(Label.gameObject);
            }
        }

        private sealed class PresentationFlowHost : IGameHost
        {
            internal IFlowCommandSink Commands;
            public bool DebugEnabled => false;
            public T Get<T>() where T : class => TryGet<T>(out var value) ? value
                : throw new InvalidOperationException("Unsupported flow test service: " + typeof(T).FullName);
            public bool TryGet<T>(out T component) where T : class
            {
                component = Commands as T;
                return component != null;
            }
            public void RunCoroutine(IEnumerator coroutine) { }
        }

        private sealed class PresentationBootstrapper : IBattleBootstrapper
        {
            private readonly string _matchId;
            private readonly BattleSyncMode _mode;
            internal PresentationBootstrapper(string matchId, BattleSyncMode mode) { _matchId = matchId; _mode = mode; }
            public BattleStartPlan Build()
            {
                var launch = new MobaBattleLaunchSpec(_matchId, _matchId, "presentation-flow", "battle", "client",
                    new PlayerId("p1"), 1, 1, 1, 1, 1, 1, 30, 0, default, default, default,
                    Array.Empty<MobaPlayerLoadout>());
                return BattleStartPlanBuilder.ForWorld("presentation-flow", "battle", "client", "p1", 30, 0)
                    .WithLaunchSpec(in launch).WithSync(_mode, BattleViewEventSourceMode.SnapshotOnly).Build();
            }
        }

        private sealed class PresentationSession : IBattleSessionFeature
        {
            private readonly BattleStartPlan _plan;
            internal readonly BattleSessionRuntime Runtime = new BattleSessionRuntime();
            internal BattleContext Context;
            internal TaskCompletionSource<bool> DetachGate;
            internal int DetachCount;
            internal PresentationSession(BattleStartPlan plan) { _plan = plan; }
            public event Action SessionStarted;
            public event Action WorldReady;
            public event Action FirstFrameReceived;
            public event Action<Exception> SessionFailed;
            public event Action AssetsLoadCompleted;
            public void OnAttach(in GamePhaseContext ctx)
            {
                Context = ctx.RequireFeature<BattleContext>(nameof(PresentationSession));
                Context.Plan = _plan;
                RebuildRoute();
                SessionStarted?.Invoke();
                if (_plan.Sync.SyncMode == BattleSyncMode.Lockstep) WorldReady?.Invoke();
                FirstFrameReceived?.Invoke();
                AssetsLoadCompleted?.Invoke();
            }
            internal void RebuildRoute() => Runtime.SnapshotRouting.Build(_plan, Context, null, null, null);
            internal void RaiseFailure() => SessionFailed?.Invoke(new InvalidOperationException("controlled-session-failure"));
            public void Tick(in GamePhaseContext ctx, float deltaTime) { }
            public void OnDetach(in GamePhaseContext ctx) { Runtime.SnapshotRouting.Dispose(); DetachCount++; }
            public async Task DetachAsync(GamePhaseContext ctx)
            {
                if (DetachGate != null) await DetachGate.Task;
                OnDetach(ctx);
            }
        }

        private sealed class FlowProjectionModule : IGameplayProjectionModule
        {
            private readonly TeamDeathmatchProjectionModule _inner = new TeamDeathmatchProjectionModule();
            private IDisposable _probe;
            internal bool FailBind;
            internal int Received;
            internal int DisposeCount;
            public void Bind(ISnapshotDispatcher snapshots, BattleGameplayPresentationState state)
            {
                _inner.Bind(snapshots, state);
                _probe = snapshots.Subscribe<GameplayMatchData>(GameplayMatchSnapshotRoute.OpCode, (_, __) => Received++);
                if (FailBind) throw new InvalidOperationException("presentation-bind");
            }
            public void Dispose() { DisposeCount++; _probe?.Dispose(); _probe = null; _inner.Dispose(); }
        }

        private sealed class FailingSessionFactory : IBattleSessionFeatureFactory
        {
            public IBattleSessionFeature Create(IBattleBootstrapper bootstrapper,
                Func<BattleStartPlan, AbilityKit.Network.Abstractions.IConnection> connectionFactory) =>
                new FailingSessionFeature();
        }

        private sealed class FailingSessionFeature : IBattleSessionFeature
        {
            public event Action SessionStarted;
            public event Action WorldReady;
            public event Action FirstFrameReceived;
            public event Action<Exception> SessionFailed;
            public event Action AssetsLoadCompleted;

            public void OnAttach(in GamePhaseContext ctx) =>
                SessionFailed?.Invoke(new InvalidOperationException("Session failed."));
            public void OnDetach(in GamePhaseContext ctx) { }
            public void Tick(in GamePhaseContext ctx, float deltaTime) { }
            public Task DetachAsync(GamePhaseContext ctx) => Task.CompletedTask;
        }

        private sealed class RejectedGateBootstrapper : IBattleBootstrapper, IFlowGateProvider
        {
            public BattleStartPlan Build() => throw new InvalidOperationException("Gate should reject before build.");
            public bool IsAuthenticated => true;
            public bool IsRoomReady => false;
            public bool IsConnectivityReady => true;
            public bool IsAssetsReady => true;
        }

        private static GameFlowDomain CreateDomain(
            CountingFeature countingFeature,
            ControlledAttachFeature controlledFeature,
            CountingFeature trailingFeature,
            RecordingLogSink log)
        {
            return new GameFlowDomain(
                new TestRuntimeServices(),
                new TestFeatureFactoryProvider(countingFeature, controlledFeature, trailingFeature),
                log);
        }

        private sealed class TestFeatureFactoryProvider : IMobaFeatureFactoryProvider
        {
            private readonly CountingFeature _countingFeature;
            private readonly ControlledAttachFeature _controlledFeature;
            private readonly CountingFeature _trailingFeature;
            private readonly CountingFeature _settlementFeature;

            public TestFeatureFactoryProvider(
                CountingFeature countingFeature,
                ControlledAttachFeature controlledFeature,
                CountingFeature trailingFeature,
                CountingFeature settlementFeature = null)
            {
                _countingFeature = countingFeature;
                _controlledFeature = controlledFeature;
                _trailingFeature = trailingFeature;
                _settlementFeature = settlementFeature ?? new CountingFeature("end_settlement");
            }

            public MobaFeatureFactoryRegistry CreateFeatureFactoryRegistry(
                Func<IBattleSessionFeature> createBattleSessionFeature)
            {
                return new MobaFeatureFactoryRegistry()
                    .Register("demo_lobby", (in GamePhaseContext ctx) => _countingFeature)
                    .Register("formal_lobby", (in GamePhaseContext ctx) => _controlledFeature)
                    .Register("formal_lobby_ui", (in GamePhaseContext ctx) => _trailingFeature)
                    .Register("root_debug", (in GamePhaseContext ctx) => _trailingFeature)
                    .Register("context", (in GamePhaseContext ctx) => new CountingFeature("context"))
                    .Register("entity", (in GamePhaseContext ctx) => new CountingFeature("entity"))
                    .Register("session", (in GamePhaseContext ctx) => createBattleSessionFeature())
                    .Register("battle_outcome", (in GamePhaseContext ctx) => new CountingFeature("battle_outcome"))
                    .Register("dungeon_context", (in GamePhaseContext ctx) => new CountingFeature("dungeon_context"))
                    .Register("dungeon_scene", (in GamePhaseContext ctx) => new CountingFeature("dungeon_scene"))
                    .Register("gameplay_presentation", (in GamePhaseContext ctx) => new CountingFeature("gameplay_presentation"))
                    .Register("debug_ongui", (in GamePhaseContext ctx) => new CountingFeature("debug_ongui"))
                    .Register("loading_screen", (in GamePhaseContext ctx) => new CountingFeature("loading_screen"))
                    .Register("sync", (in GamePhaseContext ctx) => new CountingFeature("sync"))
                    .Register("input", (in GamePhaseContext ctx) => new CountingFeature("input"))
                    .Register("view", (in GamePhaseContext ctx) => new CountingFeature("view"))
                    .Register("hud", (in GamePhaseContext ctx) => new CountingFeature("hud"))
                    .Register("end_settlement", (in GamePhaseContext ctx) => _settlementFeature);
            }
        }

        private sealed class CountingFeature : IGamePhaseFeature, IOnGUIFeature
        {
            public CountingFeature(string name)
            {
                Name = name;
            }

            public string Name { get; }
            public int Priority => 0;
            public bool IsEnabled { get; set; } = true;
            public int AttachCount { get; private set; }
            public int DetachCount { get; private set; }
            public int TickCount { get; private set; }
            public int GuiCount { get; private set; }

            public void OnAttach(in GamePhaseContext ctx) => AttachCount++;
            public void OnDetach(in GamePhaseContext ctx) => DetachCount++;
            public void Tick(in GamePhaseContext ctx, float deltaTime) => TickCount++;
            public void OnGUI(in GamePhaseContext ctx) => GuiCount++;
        }

        private sealed class ControlledAttachFeature : IGamePhaseFeature
        {
            private readonly int _throwOnAttachCount;

            public ControlledAttachFeature(int throwOnAttachCount = 0)
            {
                _throwOnAttachCount = throwOnAttachCount;
            }

            public string Name => "formal_lobby";
            public int Priority => 0;
            public bool IsEnabled { get; set; } = true;
            public int AttachCount { get; private set; }
            public int DetachCount { get; private set; }

            public void OnAttach(in GamePhaseContext ctx)
            {
                AttachCount++;
                if (AttachCount == _throwOnAttachCount)
                    throw new InvalidOperationException("Expected feature attach failure.");
            }

            public void OnDetach(in GamePhaseContext ctx) => DetachCount++;

            public void Tick(in GamePhaseContext ctx, float deltaTime)
            {
            }
        }

        private sealed class TestRuntimeServices : IGameFlowRuntimeServices
        {
            public IGameHost Host { get; set; }
            public IFeatureBinder FeatureBinder { get; } = new TestFeatureBinder();
            public IGameFeatureStore Features { get; } = new TestFeatureStore();
            public IBattleEntityRuntime BattleEntities { get; } = new TestBattleEntityRuntime();

            public void LoadPersistentSettings(LayeredJsonSettingsStore settings)
            {
            }

            public void LoadPersistentSettingsSync(LayeredJsonSettingsStore settings)
            {
            }

            public bool TrySaveSettingsOverridesToPersistent(LayeredJsonSettingsStore settings) => true;
        }

        private sealed class TestFeatureBinder : IFeatureBinder
        {
            public void AttachFeature(object feature)
            {
            }

            public void DetachFeature(object feature)
            {
            }
        }

        private sealed class TestFeatureStore : IGameFeatureStore
        {
            private readonly Dictionary<Type, object> _components = new Dictionary<Type, object>();

            public bool TryGet<T>(out T component) where T : class
            {
                if (_components.TryGetValue(typeof(T), out var value))
                {
                    component = (T)value;
                    return true;
                }

                component = null;
                return false;
            }

            public void Set<T>(T component) where T : class => _components[typeof(T)] = component;
            public void Remove<T>() where T : class => _components.Remove(typeof(T));
            public void Remove(Type componentType) => _components.Remove(componentType);
        }

        private sealed class TestBattleEntityRuntime : IBattleEntityRuntime
        {
            public bool TryGetWorld<TWorld>(out TWorld world)
            {
                world = default(TWorld);
                return false;
            }

            public bool TryCreateNode<TNode>(string debugName, out TNode node)
            {
                node = default(TNode);
                return false;
            }

            public void DestroyTree<TNode>(TNode root)
            {
            }
        }

        private sealed class RecordingLogSink : ILogSink
        {
            public List<Exception> Exceptions { get; } = new List<Exception>();

            public void Info(string message)
            {
            }

            public void Warning(string message)
            {
            }

            public void Error(string message)
            {
            }

            public void Exception(Exception exception, string message = null)
            {
                Exceptions.Add(exception);
            }
        }
    }
}
