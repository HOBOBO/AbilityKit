using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using AbilityKit.Ability.Config;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host.Extensions.FrameSync;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.Host.Extensions.Moba.Runtime;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Management;
using AbilityKit.Ability.World.Services;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.EntitasAdapters;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Demo.Moba.Services.Projection;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Demo.Moba.Util.Converter;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Worlds.Blueprints;
using AbilityKit.Game.Battle.Component;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Battle.Hierarchy;
using AbilityKit.Game.Battle.Vfx;
using AbilityKit.Game.Battle;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Battle.Requests;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Battle.View;
using AbilityKit.Game.Flow.Battle.ViewEvents;
using AbilityKit.Game.Flow.Battle.ViewEvents.Snapshot;
using AbilityKit.Game.Platform.Unity.Presentation;
using AbilityKit.Network.Abstractions;
using AbilityKit.Network.Battle;
using AbilityKit.Network.Battle.Config;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Network.Runtime.Sync;
using AbilityKit.Network.Room;
using AbilityKit.Network.Sdk;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Protocol.Room;
using AbilityKit.World.ECS;
using DamageEventData = AbilityKit.Demo.Moba.Share.DamageEventData;
using SnapshotDispatcher = AbilityKit.Core.Snapshots.Routing.FrameSnapshotDispatcher;
using NUnit.Framework;
using UnityEngine.TestTools;
using UnityEngine;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class AuthoritativeStateRecoveryRuntimeTests
    {
        [Test]
        public void StateSync_RepeatedEntrySameActor_OnlyNewHudInputAfterCurrentBaseline()
        {
            var plan = CreateLocalProofPlan();
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, worlds);
            var context = fixture.Context;
            context.Plan = plan;
            context.Session = logic;
            var features = new TestFeatureStore();
            features.Set(context);
            var phase = new GamePhaseContext(null, features, null);
            var input = new BattleInputFeature();
            Action staleClose = null;
            for (var round = 0; round < 4; round++)
            {
                fixture.AttachStateSyncTransport(in plan, () => { });
                input.OnAttach(in phase);
                var sent = new List<PlayerInputCommand>();
                context.InputRuntime.StateSyncSubmission = (command, player, world) =>
                {
                    sent.Add(command);
                    return true;
                };
                try
                {
                    Assert.That(context.CanSubmitGameplayInput, Is.False);
                    input.Tick(in phase, 1f / 30);
                    Assert.That(sent, Is.Empty);
                    var stream = Guid.NewGuid();
                    fixture.Runtime.HandleSnapshot(HudSnapshot(stream, 1, 10, 7));
                    staleClose?.Invoke();
                    Assert.That(context.CanSubmitGameplayInput, Is.True);
                    Assert.That(context.InputRuntime.UsesHostedStateSyncHud, Is.False);
                    Assert.That(context.InputRuntime.TryReadMove(out _, out _), Is.False, "上一局摇杆未释放");
                    Assert.That(context.InputRuntime.TryConsumeSkillClick(out _), Is.False, "上一局技能仍在队列");
                    context.BeginHudMove();
                    context.SetHudMove(1, 0);
                    context.SubmitHudSkillClick(2);
                    input.Tick(in phase, 1f / 30);
                    Assert.That(sent.Select(command => command.OpCode), Is.EqualTo(new[] { MobaOpCodes.Input.Move, MobaOpCodes.Input.SkillInput }));
                    Assert.That(SkillInputCodec.Deserialize(sent[1].Payload).InputSequence, Is.EqualTo(1));
                    context.SubmitHudSkillClick(3);
                    staleClose = (Action)typeof(BattleReplicationRuntime).GetField("_connectionClosed",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(fixture.Replication);
                    Assert.That(staleClose, Is.Not.Null);
                }
                finally
                {
                    context.InputRuntime.StateSyncSubmission = null;
                    input.OnDetach(in phase);
                    fixture.Runtime.StopAsync().GetAwaiter().GetResult();
                }
            }
        }

        [Test]
        public void InputGap_OnlyExplicitBufferRejectionRequestsProducerReplacement()
        {
            Assert.That(StateSyncNetworkBattleInput.Rejection("RejectedByInputBuffer"),
                Is.TypeOf<StateSyncNetworkBattleInput.InputGapException>());
            foreach (var status in new[] { "RejectedBatchContentMismatch", "RejectedInvalidPayload", "RejectedBatchSource", "", null })
                Assert.That(StateSyncNetworkBattleInput.Rejection(status), Is.TypeOf<InvalidOperationException>());
        }

        [TestCase(false, false, true)]
        [TestCase(true, false, true)]
        [TestCase(true, true, true)]
        [TestCase(true, false, false)]
        [TestCase(true, true, false)]
        public void StateSyncPresentation_OnlyReplacesLocalBuffDomain(bool predicts, bool expired, bool covered)
        {
            var authority = new[] { Cue("local", 7, 3), Cue("remote", 8, 3), Cue("other-domain", 7, 1),
                new MobaPresentationCueSnapshotEntry { SnapshotKind = 2 } };
            var predicted = !predicts ? null : expired ? Array.Empty<MobaPresentationCueSnapshotEntry>() :
                new[] { Cue("local", 7, 3), Cue("predicted-only", 7, 3), Cue("remote-predicted", 8, 3), Cue("unsupported", 7, 1) };
            var actual = StateSyncPredictionPresentation.Merge(authority, predicted, 7, covered);
            var keys = actual.Where(item => !string.IsNullOrEmpty(item.InstanceKey)).Select(item => item.InstanceKey).ToArray();
            Assert.That(keys, Does.Contain("remote"));
            Assert.That(keys, Does.Contain("other-domain"));
            Assert.That(keys, Does.Not.Contain("remote-predicted"));
            Assert.That(keys, Does.Not.Contain("unsupported"));
            Assert.That(keys.Count(key => key == "local"), Is.EqualTo(predicts && covered && expired ? 0 : 1));
            Assert.That(keys.Contains("predicted-only"), Is.EqualTo(predicts && covered && !expired));
            Assert.That(actual.Last().SnapshotKind, Is.EqualTo(2));

            MobaPresentationCueSnapshotEntry Cue(string key, int actor, int domain) =>
                new MobaPresentationCueSnapshotEntry { InstanceKey = key, TargetActorId = actor, Domain = domain, SnapshotKind = 1 };
        }

        /// <summary>
        /// 只记录已提交权威快照；本地处理耗时、到达间隔和服务器帧差保持不同单位。
        /// </summary>
        [Test]
        public void CommitTiming_RecordsOnlyCommittedSnapshotsAndBreaksIntervalsAcrossRecovery()
        {
            var clock = new TimingClock { NowSeconds = 10 };
            using var fixture = new Fixture(timingClock: clock);
            fixture.BeginGeneration();
            var stream = Guid.NewGuid();
            fixture.World.BeforeCommit = () => clock.NowSeconds += 0.025;
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 1, 0, 10));
            var first = fixture.Runtime.CommittedTiming.Value;
            Assert.That(first.Tick, Is.EqualTo(10));
            Assert.That(first.Stream, Is.EqualTo(stream));
            Assert.That(first.ReceivedSeconds, Is.EqualTo(10));
            Assert.That(first.CommittedSeconds - first.ReceivedSeconds, Is.EqualTo(0.025).Within(1e-9));
            Assert.That(first.IntervalTicks, Is.Null);

            clock.NowSeconds = 10.2;
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 1, 0, 10));
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 1, 0, 9));
            Assert.That(fixture.Runtime.CommittedTiming.Value, Is.EqualTo(first));

            clock.NowSeconds = 10.3;
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 2, 1, 13));
            var next = fixture.Runtime.CommittedTiming.Value;
            Assert.That(next.IntervalTicks, Is.EqualTo(3));
            Assert.That(next.ArrivalIntervalSeconds, Is.EqualTo(0.3).Within(1e-9));
            Assert.That(next.SnapshotId, Is.EqualTo(2));

            fixture.Runtime.HandleConnectionClosed();
            fixture.Runtime.HandleConnectionEstablished();
            clock.NowSeconds = 20;
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 3, 0, 20));
            var recovered = fixture.Runtime.CommittedTiming.Value;
            Assert.That(recovered.Tick, Is.EqualTo(20));
            Assert.That(recovered.IntervalTicks, Is.Null);
            Assert.That(recovered.ArrivalIntervalSeconds, Is.Null);

            fixture.Runtime.Dispose();
            Assert.That(fixture.Runtime.CommittedTiming, Is.Null);
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 4, 0, 21));
            Assert.That(fixture.Runtime.CommittedTiming, Is.Null);
        }

        /// <summary>
        /// 导入、应用、世界提交和固定基线拒绝均不得把未提交样本写进时钟证据。
        /// </summary>
        [TestCase("import")]
        [TestCase("apply")]
        [TestCase("commit")]
        [TestCase("baseline")]
        public void CommitTiming_FailedAuthorityDoesNotPublishTiming(string failure)
        {
            var clock = new TimingClock { NowSeconds = 10 };
            using var fixture = new Fixture(timingClock: clock);
            fixture.BeginGeneration();
            var stream = Guid.NewGuid();
            if (failure == "import") fixture.World.ImportSucceeds = false;
            else fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 1, 0, 10));
            var prior = fixture.Runtime.CommittedTiming;
            fixture.World.ApplySucceeds = failure != "apply";
            fixture.World.CommitSucceeds = failure != "commit";
            clock.NowSeconds = 11;
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 3, failure == "baseline" ? 2 :
                failure == "import" ? 0 : 1, 11));
            Assert.That(fixture.Runtime.CommittedTiming, Is.EqualTo(prior));
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
        }

        /// <summary>
        /// 诊断时间失效不得阻止正常权威同步；换代期间旧提交不能写入新代观测。
        /// </summary>
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(9d)]
        public void CommitTiming_InvalidLocalTimeDoesNotAffectAuthority(double invalidTime)
        {
            var clock = new TimingClock { NowSeconds = 10 };
            using var fixture = new Fixture(timingClock: clock);
            fixture.BeginGeneration();
            var stream = Guid.NewGuid();
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 1, 0, 10));
            clock.NowSeconds = invalidTime;
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 2, 1, 11));
            Assert.That(fixture.Runtime.CommittedTiming, Is.Null);
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(11));
            Assert.That(fixture.Runtime.PendingStateImport, Is.False);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.True);
            clock.NowSeconds = 20;
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 3, 1, 12));
            Assert.That(fixture.Runtime.CommittedTiming.Value.IntervalTicks, Is.Null);
        }

        [Test]
        public void CommitTiming_ReentrantGenerationCannotRetainOldObservation()
        {
            var clock = new TimingClock { NowSeconds = 10 };
            using var fixture = new Fixture(timingClock: clock);
            fixture.BeginGeneration();
            var stream = Guid.NewGuid();
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 1, 0, 10));
            fixture.World.BeforeCommit = () => fixture.BeginGeneration();
            clock.NowSeconds = 11;
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 2, 1, 11));
            Assert.That(fixture.Runtime.CommittedTiming, Is.Null);
            fixture.World.BeforeCommit = null;
            clock.NowSeconds = 12;
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 3, 0, 12));
            Assert.That(fixture.Runtime.CommittedTiming.Value.Generation, Is.EqualTo(fixture.Runtime.LocalReplayGeneration));
            Assert.That(fixture.Runtime.CommittedTiming.Value.IntervalTicks, Is.Null);
        }

        private sealed class TimingClock : ISessionTickClock
        {
            public double NowSeconds { get; set; }
        }

        /// <summary>
        /// 恢复运行时与正式路由、View Adapter、HUD 消费者组合：
        /// 重连只在权威提交后发布，旧路由退役且重复刷新不会重复安装消费者。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void CommittedPresentation_ReconnectRebindsViewAndHudAfterAuthorityCommits(bool replaceSink)
        {
            using var fixture = new Fixture();
            fixture.Context.Plan = BattleStartPlanBuilder.ForWorld("reconnect-view", "battle", "client", "p1", 30, 0)
                .WithSync(BattleSyncMode.SnapshotAuthority, BattleViewEventSourceMode.SnapshotOnly).Build();
            fixture.BeginGeneration();
            using var firstRoute = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            var oldSnapshots = firstRoute.Snapshots;
            var firstSink = new DebugBattleViewEventSink(8);
            var nextSink = replaceSink ? new DebugBattleViewEventSink(8) : firstSink;
            var view = (IViewFeatureRuntime)new ConfirmedBattleViewFeature(fixture.Context);
            view.EventSink = firstSink;
            var adapters = new ViewEventAdapterLifecycle();
            using var hud = new BattleHudSnapshotController();
            var cues = 0;
            var shields = 0;
            var handlers = new BattleHudSnapshotHandlers(null, null, null,
                _ => shields++, _ => cues++, null, null, null);
            var cuePayload = MobaPresentationCueSnapshotCodec.Serialize(new[]
            {
                new MobaPresentationCueSnapshotEntry
                {
                    SnapshotKind = (int)AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind.ActiveBaselineEnd
                }
            });
            var stream = Guid.NewGuid();
            GatewayStateSyncSnapshot Snapshot(long id, long baseline, int frame) =>
                new GatewayStateSyncSnapshot(1UL, frame, 0, baseline == 0, new[] { ActorSnapshot(7, frame) },
                    eventEpoch: "reconnect-view", usesFixedBaseline: true, stateStreamGeneration: stream,
                    snapshotId: id, baseSnapshotId: baseline, presentationCueBaseline: cuePayload,
                    playerSkillBaseline: BuildPlayerBaseline(new[] { ActorSnapshot(7, frame) }),
                    shieldStateBaseline: MobaShieldStateSnapshotCodec.Serialize(Array.Empty<MobaShieldStateSnapshotEntry>()));
            try
            {
                adapters.Attach(view);
                Assert.That(hud.Bind(fixture.Context, in handlers), Is.True);
                fixture.Runtime.HandleSnapshot(Snapshot(1, 0, 10));
                Assert.That(firstSink.Total, Is.EqualTo(1));
                Assert.That(cues, Is.EqualTo(1));
                Assert.That(shields, Is.EqualTo(1));
                fixture.Runtime.HandleConnectionClosed();
                firstRoute.Dispose();
                adapters.Refresh(view);
                Assert.That(view.SnapshotAdapter, Is.Null);
                Assert.That(hud.Bind(fixture.Context, in handlers), Is.False);
                fixture.Runtime.HandleConnectionEstablished();
                using var replacement = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
                view.EventSink = nextSink;
                adapters.Refresh(view);
                var adapter = view.SnapshotAdapter;
                adapters.Refresh(view);
                Assert.That(view.SnapshotAdapter, Is.SameAs(adapter));
                Assert.That(hud.Bind(fixture.Context, in handlers), Is.True);
                Assert.That(hud.Bind(fixture.Context, in handlers), Is.True);

                fixture.Runtime.HandleSnapshot(Snapshot(2, 1, 11));
                Assert.That(fixture.Runtime.PendingStateImport, Is.True);
                fixture.World.ImportSucceeds = false;
                fixture.Runtime.HandleSnapshot(Snapshot(3, 0, 12));
                Assert.That(cues, Is.EqualTo(1), "缺基线及导入失败不能发布到已重绑消费者。");
                Assert.That(shields, Is.EqualTo(1));
                fixture.World.ImportSucceeds = true;
                fixture.Runtime.HandleSnapshot(Snapshot(4, 0, 13));
                Assert.That(fixture.Runtime.PendingStateImport, Is.False);
                Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(13));
                Assert.That(cues, Is.EqualTo(2));
                Assert.That(shields, Is.EqualTo(2));
                Assert.That(nextSink.Total, Is.EqualTo(replaceSink ? 1 : 2));
                oldSnapshots.Feed(new FramePacket(default, new FrameIndex(99), null,
                    new WorldStateSnapshot(MobaOpCodes.Snapshot.PresentationCue, cuePayload)));
                Assert.That(firstSink.Total, Is.EqualTo(replaceSink ? 1 : 2));
                Assert.That(nextSink.Total, Is.EqualTo(replaceSink ? 1 : 2));
                Assert.That(cues, Is.EqualTo(2));
            }
            finally { adapters.Detach(view); }
        }

        /// <summary>
        /// 真实世界导入、正式路由和完整 HUD 连通：晚到、换绑、重连与解除绑定
        /// 均从已提交玩家基线恢复按钮、冷却和状态，不依赖启动名单兜底。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void CommittedPresentation_ActualHudFollowsLateBindingAndReconnect(bool startupRoster)
        {
            var launch = default(MobaBattleLaunchSpec);
            if (startupRoster)
            {
                var config = LocalTypedWorldInstaller.LoadConfig();
                Assert.That(MobaResolvedHeroLoadoutResolver.TryResolve(config, 1001, out var resolved, out var error), Is.True, error);
                var player = new PlayerId("p1");
                launch = new MobaBattleLaunchSpec("hud", "hud", "hud", MobaBattleWorldBlueprint.Type, "hud", player,
                    mapId: 1, gameplayId: 1, ruleSetId: 0, configVersion: 0, protocolVersion: 0, randomSeed: 123,
                    tickRate: 30, inputDelayFrames: 0, launchMode: MobaBattleLaunchMode.ViewFastEnter,
                    syncMode: MobaBattleLaunchSyncMode.StateSync, authorityMode: MobaBattleLaunchAuthorityMode.LocalAuthority,
                    players: new[] { new MobaPlayerLoadout(player, 1, 1001, 1001, 1,
                        resolved.BasicAttackSkillId, resolved.ActiveSkillIds, 0) });
            }
            var plan = CreateLocalProofPlan(launchSpec: launch);
            using var session = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(session, worlds);
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            using var firstRoute = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            using var hud = new CommittedHudConsumer(fixture.Context);
            var stream = Guid.NewGuid();
            fixture.Runtime.HandleSnapshot(HudSnapshot(stream, 1, 10, 0));
            Assert.That(hud.Input.SkillSpecs, Is.Empty);
            Assert.That(hud.Input.InputUi.SkillButtonCount, Is.Zero);

            var late = HudSnapshot(stream, 2, 11, 7);
            fixture.Runtime.HandleSnapshot(late);
            Assert.That(fixture.Runtime.PendingStateImport, Is.False);
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(11));
            Assert.That(Resolve<IFrameTime>(fixture.PlaybackWorld).Frame.Value, Is.EqualTo(11));
            AssertCommittedHud(hud, late, "8", true);

            var switched = HudSnapshot(stream, 3, 12, 8, 3003, disabled: true, buff: false);
            fixture.Runtime.HandleSnapshot(switched);
            Assert.That(fixture.Context.LocalActorId, Is.EqualTo(8));
            AssertCommittedHud(hud, switched, "禁用", false);

            fixture.Runtime.HandleConnectionClosed();
            var retired = firstRoute.Snapshots;
            firstRoute.Dispose();
            hud.Tick();
            fixture.Runtime.HandleConnectionEstablished();
            using var nextRoute = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            hud.Tick();
            var recovered = HudSnapshot(stream, 4, 13, 8, 3003);
            fixture.Runtime.HandleSnapshot(recovered);
            Assert.That(fixture.Runtime.PendingStateImport, Is.False);
            AssertCommittedHud(hud, recovered, "8", true);
            var views = hud.Input.InputUi.SkillViews.ToArray();
            var revision = fixture.Context.RuntimePlayerLoadoutRevision;
            fixture.Runtime.HandleSnapshot(recovered);
            hud.Tick();
            Assert.That(fixture.Context.RuntimePlayerLoadoutRevision, Is.EqualTo(revision));
            Assert.That(hud.Input.InputUi.SkillViews, Is.EqualTo(views));
            retired.Feed(new FramePacket(default, new FrameIndex(99), null,
                new WorldStateSnapshot(MobaOpCodes.Snapshot.PresentationCue,
                    MobaPresentationCueSnapshotCodec.Serialize(new[] { new MobaPresentationCueSnapshotEntry {
                        SnapshotKind = (int)AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind.ActiveBaselineEnd } }))));
            AssertCommittedHud(hud, recovered, "8", true);

            fixture.Runtime.HandleSnapshot(HudSnapshot(stream, 5, 14, 0));
            Assert.That(fixture.Context.LocalActorId, Is.Zero);
            Assert.That(hud.Input.SkillSpecs, Is.Empty);
            Assert.That(hud.Input.SkillLevels, Is.Empty);
            Assert.That(hud.Input.InputUi.SkillButtonCount, Is.Zero);
            Assert.That(hud.Input.InputUi.SkillBuffStatusBar.transform.Cast<Transform>()
                .Any(item => item.gameObject.activeSelf), Is.False);
        }

        /// <summary>
        /// 失败注入只替换世界恢复端口；完整 HUD 不得观察尚未提交的玩家与技能状态。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void CommittedPresentation_ActualHudKeepsCommittedStateOnRecoveryFailure(bool failImport)
        {
            var plan = CreateLocalProofPlan();
            using var fixture = new Fixture();
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            using var route = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            using var hud = new CommittedHudConsumer(fixture.Context);
            var stream = Guid.NewGuid();
            var first = HudSnapshot(stream, 1, 10, 7);
            fixture.Runtime.HandleSnapshot(first);
            AssertCommittedHud(hud, first, "8", true);
            if (failImport)
            {
                fixture.Runtime.HandleConnectionClosed();
                fixture.Runtime.HandleConnectionEstablished();
            }
            var next = HudSnapshot(stream, 2, 11, 8, 3003, disabled: true, buff: false);
            fixture.World.ImportSucceeds = !failImport;
            fixture.World.CommitSucceeds = failImport;
            fixture.Runtime.HandleSnapshot(next);
            Assert.That(fixture.Context.LocalActorId, Is.EqualTo(7));
            AssertCommittedHud(hud, first, "8", true);
            Assert.That(hud.Refresh(), Is.False, "失败提交后的全量恢复门禁撤销旧截面的补发资格。");
            using (var mounted = new CommittedHudConsumer(fixture.Context))
                Assert.That(mounted.Input.SkillLevels, Is.Empty, "新 HUD 不能读到失败快照或门禁前缓存。");
            fixture.World.ImportSucceeds = true;
            fixture.World.CommitSucceeds = true;
            fixture.Runtime.HandleSnapshot(HudSnapshot(stream, 3, 12, 8, 3003, disabled: true, buff: false));
            Assert.That(fixture.Context.LocalActorId, Is.EqualTo(8));
            AssertCommittedHud(hud, next, "禁用", false);
            Assert.That(hud.Refresh(), Is.True);
        }

        /// <summary>
        /// 两名玩家可使用相同技能；主控选择和条目顺序都不能让远端禁用状态覆盖本地技能。
        /// </summary>
        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void CommittedPresentation_ActualHudFiltersRemoteAndSwitchesControl(bool sameHero, bool reverse)
        {
            var plan = CreateLocalProofPlan();
            using var session = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(session, worlds);
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            using var route = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            using var hud = new CommittedHudConsumer(fixture.Context);
            var stream = Guid.NewGuid();
            var first = HudSnapshot(stream, 1, 10, 7);
            var second = HudSnapshot(stream, 1, 10, 8, sameHero ? 1001 : 3003, disabled: true, buff: false);
            var combined = CombineHudSnapshots(stream, 1, 10, first, second, reverse);
            fixture.Runtime.HandleSnapshot(combined);
            Assert.That(fixture.Context.LocalActorId, Is.EqualTo(7));
            Assert.That(Resolve<IFrameTime>(fixture.PlaybackWorld).Frame.Value, Is.EqualTo(10));
            AssertCommittedHud(hud, first, "8", true);
            var revision = fixture.Context.RuntimePlayerLoadoutRevision;

            /*
             * 只在本地受控夹具改变主控身份；实际 Actor 选择仍由下一次正式提交解析，
             * 不把本测试解释为服务器允许切换认证玩家。
             */
            fixture.Context.LocalControlPlayerId = "p2";
            fixture.Runtime.HandleSnapshot(CombineHudSnapshots(stream, 2, 11, first, second, !reverse));
            Assert.That(fixture.Context.LocalActorId, Is.EqualTo(8));
            Assert.That(fixture.Context.RuntimePlayerLoadoutRevision, Is.EqualTo(revision));
            AssertCommittedHud(hud, second, "禁用", false);

            fixture.Context.LocalControlPlayerId = "p1";
            fixture.Runtime.HandleSnapshot(CombineHudSnapshots(stream, 3, 12, first, second, reverse));
            Assert.That(fixture.Context.LocalActorId, Is.EqualTo(7));
            AssertCommittedHud(hud, first, "8", true);

            fixture.Context.LocalControlPlayerId = "unbound";
            fixture.Runtime.HandleSnapshot(CombineHudSnapshots(stream, 4, 13, first, second, !reverse));
            Assert.That(fixture.Context.LocalActorId, Is.Zero);
            Assert.That(hud.Input.SkillSpecs, Is.Empty, "不能凭远端技能与旧模板相同推断本地角色。");
            Assert.That(hud.Input.SkillLevels, Is.Empty);
            Assert.That(hud.Input.InputUi.SkillButtonCount, Is.Zero);
            Assert.That(hud.Input.InputUi.SkillBuffStatusBar.transform.Cast<Transform>()
                .Any(item => item.gameObject.activeSelf), Is.False);
        }

        /// <summary>
        /// 无预测的 StateSync 消费者重挂定向读取最近成功提交的截面，
        /// 不依赖世界采集、下一次收包或全局重播。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void CommittedPresentation_ActualHudRemountInitializesCommittedBaseline(bool commitWhileDetached)
        {
            var plan = CreateLocalProofPlan();
            using var session = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            var clock = new TimingClock { NowSeconds = 100d };
            using var fixture = new Fixture(session, worlds, timingClock: clock);
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            using var route = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            var stream = Guid.NewGuid();
            var committed = HudSnapshot(stream, 1, 10, 7);
            var oldHud = new CommittedHudConsumer(fixture.Context);
            try
            {
                fixture.Runtime.HandleSnapshot(committed);
                AssertCommittedHud(oldHud, committed, "8", true);
            }
            finally { oldHud.Dispose(); }
            Assert.That(oldHud.Input, Is.Null);
            if (commitWhileDetached)
            {
                committed = HudSnapshot(stream, 2, 11, 8, 3003, disabled: true, buff: false);
                fixture.Runtime.HandleSnapshot(committed);
            }
            /* 绑定真实远端世界，排除仅因夹具没有暴露世界而导致刷新不可用的假阳性。 */
            fixture.Context.BindRuntimeSession(session, null, fixture.PlaybackWorld);
            using var mounted = new CommittedHudConsumer(fixture.Context);
            var baseline = MobaStateSyncPlayerBaselineCodec.Decode(committed.PlayerSkillBaseline);
            var expectedSkills = MobaSkillStateSnapshotCodec.Deserialize(baseline.Skills);
            Assert.That(mounted.Input.SkillSpecs.Values.Select(spec => spec.SkillId),
                Is.EquivalentTo(expectedSkills.Select(skill => skill.SkillId)));
            AssertCommittedHud(mounted, committed, commitWhileDetached ? "禁用" : "8", !commitWhileDetached);
            Assert.That(mounted.Refresh(), Is.True);
            mounted.Tick();
            fixture.Runtime.HandleSnapshot(committed);
            AssertCommittedHud(mounted, committed, commitWhileDetached ? "禁用" : "8", !commitWhileDetached);
            var next = HudSnapshot(stream, 3, 12, committed.Actors[0].ActorId,
                committed.Actors[0].Code, disabled: commitWhileDetached, buff: !commitWhileDetached);
            fixture.Runtime.HandleSnapshot(next);
            AssertCommittedHud(mounted, next, commitWhileDetached ? "禁用" : "8", !commitWhileDetached);
            Assert.That(oldHud.Input, Is.Null, "退出的消费者不能被新提交重新激活。");
        }

        [TestCase(2d, 6000, 3f)]
        [TestCase(9d, 0, 0f)]
        public void CommittedPresentation_DirectedInitializationAgesCopiedChannelsWithoutBroadcast(
            double elapsed, int cooldown, float buffRemaining)
        {
            var plan = CreateLocalProofPlan();
            var clock = new TimingClock { NowSeconds = 100d };
            using var fixture = new Fixture(timingClock: clock);
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            using var route = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            var snapshot = HudSnapshot(Guid.NewGuid(), 1, 10, 7);
            var players = MobaStateSyncPlayerBaselineCodec.Decode(snapshot.PlayerSkillBaseline);
            var skills = MobaSkillStateSnapshotCodec.Deserialize(players.Skills);
            for (var i = 0; i < skills.Length; i++)
            {
                skills[i].MaxCharges = 3;
                skills[i].CurrentCharges = 1;
                skills[i].ChargeRecoveryRemainingMs = 4000;
                skills[i].SharedCooldownRemainingMs = 3000;
                skills[i].GlobalCooldownRemainingMs = 1000;
            }
            var shields = MobaShieldStateSnapshotCodec.Serialize(new[] {
                new MobaShieldStateSnapshotEntry { ActorId = 7, CurrentShield = 42, Capacity = 50 } });
            var indicators = MobaActorIndicatorSnapshotCodec.Serialize(new[] {
                new MobaActorIndicatorSnapshotEntry { ActorId = 7, LayoutId = 1, IndicatorId = 1,
                    Current = 75, Max = 100, HasMax = true, Availability = 1 } });
            snapshot = new GatewayStateSyncSnapshot(1UL, 10, 0, true, snapshot.Actors,
                eventEpoch: "epoch-1", usesFixedBaseline: true, stateStreamGeneration: snapshot.StateStreamGeneration,
                snapshotId: 1, playerSkillBaseline: MobaStateSyncPlayerBaselineCodec.Encode(players.ProjectionOpCode,
                    players.ProjectionSchemaVersion, players.Projection, players.Players, MobaSkillStateSnapshotCodec.Serialize(skills)),
                presentationCueBaseline: snapshot.PresentationCueBaseline, shieldStateBaseline: shields,
                actorIndicatorBaseline: indicators);
            var broadcasts = 0;
            route.Snapshots.SnapshotReceived += (_, _) => broadcasts++;
            fixture.Runtime.HandleSnapshot(snapshot);
            var committedBroadcasts = broadcasts;
            Assert.That(committedBroadcasts, Is.GreaterThan(0));
            /*
             * 输入载荷和读取结果均可被调用方修改，但不能改变会话保存的截面。
             */
            Array.Clear(snapshot.PlayerSkillBaseline, 0, snapshot.PlayerSkillBaseline.Length);
            Array.Clear(snapshot.PresentationCueBaseline, 0, snapshot.PresentationCueBaseline.Length);
            Array.Clear(shields, 0, shields.Length);
            Array.Clear(indicators, 0, indicators.Length);
            clock.NowSeconds += elapsed;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var received = new List<int>();
                Assert.That(fixture.Context.TryInitializeCommittedHud(() => true, (frame, channel) =>
                {
                    Assert.That(frame, Is.EqualTo(10));
                    received.Add(channel.OpCode);
                    switch (channel.OpCode)
                    {
                        case MobaOpCodes.Snapshot.SkillState:
                            var entry = MobaSkillStateSnapshotCodec.Deserialize(channel.Payload)[0];
                            Assert.That(entry.CooldownRemainingMs, Is.EqualTo(cooldown));
                            Assert.That(entry.CooldownEndTimeMs - entry.ServerTimeMs, Is.EqualTo(cooldown));
                            Assert.That(entry.Availability, Is.EqualTo(cooldown > 0 ?
                                MobaSkillAvailabilityState.CoolingDown : MobaSkillAvailabilityState.Available));
                            Assert.That(entry.ChargeRecoveryRemainingMs, Is.EqualTo(Math.Max(0, 4000 - elapsed * 1000)));
                            Assert.That(entry.SharedCooldownRemainingMs, Is.EqualTo(Math.Max(0, 3000 - elapsed * 1000)));
                            Assert.That(entry.GlobalCooldownRemainingMs, Is.EqualTo(0));
                            Assert.That(entry.CurrentCharges, Is.EqualTo(1), "展示不能推算权威充能次数。");
                            break;
                        case MobaOpCodes.Snapshot.PresentationCue:
                            var cues = MobaPresentationCueSnapshotCodec.Deserialize(channel.Payload);
                            Assert.That(cues.Length, Is.EqualTo(buffRemaining > 0 ? 2 : 1));
                            if (buffRemaining > 0)
                            {
                                Assert.That(cues[0].RemainingSeconds, Is.EqualTo(buffRemaining));
                                Assert.That(cues[0].ElapsedSeconds, Is.EqualTo(3f));
                            }
                            Assert.That(cues.Last().SnapshotKind, Is.EqualTo(2));
                            break;
                        case MobaOpCodes.Snapshot.ShieldState:
                            Assert.That(MobaShieldStateSnapshotCodec.Deserialize(channel.Payload)[0].CurrentShield, Is.EqualTo(42));
                            break;
                        case MobaOpCodes.Snapshot.ActorIndicatorState:
                            Assert.That(MobaActorIndicatorSnapshotCodec.Deserialize(channel.Payload)[0].Current, Is.EqualTo(75));
                            break;
                    }
                    Array.Clear(channel.Payload, 0, channel.Payload.Length);
                }), Is.True);
                Assert.That(received, Is.EqualTo(new[] { MobaOpCodes.Snapshot.SkillState,
                    MobaOpCodes.Snapshot.PresentationCue, MobaOpCodes.Snapshot.ShieldState,
                    MobaOpCodes.Snapshot.ActorIndicatorState }));
            }
            Assert.That(broadcasts, Is.EqualTo(committedBroadcasts), "定向读取不能重复广播给原消费者。");
        }

        [TestCase("consumer")]
        [TestCase("route")]
        [TestCase("generation")]
        [TestCase("disconnect")]
        [TestCase("control")]
        [TestCase("version")]
        [TestCase("port")]
        [TestCase("commit")]
        public void CommittedPresentation_DirectedInitializationStopsOnReentrantInvalidation(string change)
        {
            var plan = CreateLocalProofPlan();
            using var fixture = new Fixture();
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            using var route = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            var stream = Guid.NewGuid();
            fixture.Runtime.HandleSnapshot(HudSnapshot(stream, 1, 10, 7));
            var consumerCurrent = true;
            var received = new List<int>();
            Assert.That(fixture.Context.TryInitializeCommittedHud(() => consumerCurrent, (_, channel) =>
            {
                received.Add(channel.OpCode);
                switch (change)
                {
                    case "consumer": consumerCurrent = false; break;
                    case "route": fixture.Context.BindSnapshotRouting(fixture.Context.FrameSnapshots,
                        fixture.Context.SnapshotPipeline, fixture.Context.CmdHandler); break;
                    case "generation": fixture.BeginGeneration(plan: plan); break;
                    case "disconnect": fixture.Runtime.HandleConnectionClosed(); break;
                    case "control": fixture.Context.LocalControlPlayerId = "p2"; break;
                    case "version": fixture.Context.ObserveActorSpawnIdentity(7, 2); break;
                    case "port": fixture.Context.ClearRuntimeSession(); break;
                    case "commit": fixture.Runtime.HandleSnapshot(HudSnapshot(stream, 2, 11, 7)); break;
                }
            }), Is.False);
            Assert.That(received, Is.EqualTo(new[] { MobaOpCodes.Snapshot.SkillState }));
        }

        [Test]
        public void CommittedPresentation_DirectedInitializationRejectsRecoveryIdentityAndPrediction()
        {
            var plan = CreateLocalProofPlan();
            var clock = new TimingClock { NowSeconds = 100d };
            var inputGeneration = Guid.NewGuid();
            using var session = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(session, worlds, inputGeneration, timingClock: clock);
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            using var route = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            bool Read() => fixture.Context.TryInitializeCommittedHud(() => true, (_, _) => { });
            Assert.That(Read(), Is.False);
            var stream = Guid.NewGuid();
            fixture.Runtime.HandleSnapshot(HudSnapshot(stream, 1, 10, 7));
            Assert.That(Read(), Is.True);
            fixture.Context.LocalControlPlayerId = "p2";
            Assert.That(Read(), Is.False);
            fixture.Context.LocalControlPlayerId = "p1";
            fixture.Context.LocalActorId = 8;
            Assert.That(Read(), Is.False);
            fixture.Context.LocalActorId = 7;
            clock.NowSeconds = 99d;
            Assert.That(Read(), Is.False);
            clock.NowSeconds = double.NaN;
            Assert.That(Read(), Is.False);
            clock.NowSeconds = 101d;
            Assert.That(Read(), Is.True);
            var scope = new LocalStateSyncCastScope(fixture.Runtime.LocalReplayGeneration,
                1, stream, inputGeneration, 7, 7, 1);
            fixture.Runtime.AttachLocalBattleCast(in scope, 1f / 30, () => null);
            Assert.That(Read(), Is.False, "即使尚无候选，显式预测绑定也不能读权威 HUD 缓存。");
            fixture.Runtime.HandleConnectionClosed();
            Assert.That(Read(), Is.False);
            fixture.Runtime.HandleConnectionEstablished();
            Assert.That(Read(), Is.False);
            fixture.BeginGeneration(plan: plan);
            Assert.That(Read(), Is.False);
        }

        [TestCase(2d, "6", true)]
        [TestCase(9d, null, false)]
        public void CommittedPresentation_ActualHudRemountUsesElapsedTime(double elapsed, string cooldown, bool buff)
        {
            var plan = CreateLocalProofPlan();
            var clock = new TimingClock { NowSeconds = 100d };
            using var session = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(session, worlds, timingClock: clock);
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            using var route = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            fixture.Runtime.HandleSnapshot(HudSnapshot(Guid.NewGuid(), 1, 10, 7));
            clock.NowSeconds += elapsed;
            using var hud = new CommittedHudConsumer(fixture.Context);
            Assert.That(hud.Input.SkillLevels.Count, Is.GreaterThan(0));
            foreach (var button in hud.Input.InputUi.SkillViews)
            {
                var text = (UnityEngine.UI.Text)button.GetType().GetField("_cooldownText",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(button);
                Assert.That(text.gameObject.activeSelf, Is.EqualTo(cooldown != null));
                if (cooldown != null) Assert.That(text.text, Is.EqualTo(cooldown));
            }
            var bar = hud.Input.InputUi.SkillBuffStatusBar;
            Assert.That(bar.transform.Cast<Transform>().Count(item => item.gameObject.activeSelf), Is.EqualTo(buff ? 1 : 0));
            if (buff)
                Assert.That(bar.transform.Find("Buff0/CountdownRing").GetComponent<UnityEngine.UI.Image>().fillAmount,
                    Is.EqualTo(3f / 6f).Within(.001f));
        }

        [Test]
        public void CommittedPresentation_DirectedInitializationDoesNotInventMissingChannelsOrReplayEvents()
        {
            var plan = CreateLocalProofPlan();
            var clock = new TimingClock { NowSeconds = 100d };
            using var fixture = new Fixture(timingClock: clock);
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            using var route = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            var stream = Guid.NewGuid();
            var snapshot = HudSnapshot(stream, 1, 10, 7);
            var cues = MobaPresentationCueSnapshotCodec.Deserialize(snapshot.PresentationCueBaseline).ToList();
            cues.Insert(0, new MobaPresentationCueSnapshotEntry { OwnerKind = "Tag", CueKind = "Tag",
                TargetActorId = 7, InstanceKey = "tag:7:1", Stage = 20, SnapshotKind = 1,
                Lifetime = 2, RemainingSeconds = 0f });
            cues.Insert(0, new MobaPresentationCueSnapshotEntry { OwnerKind = "Effect", CueKind = "Effect",
                TargetActorId = 7, InstanceKey = "event:7:1", Stage = 20, SnapshotKind = 1, Lifetime = 1 });
            cues.Insert(0, new MobaPresentationCueSnapshotEntry { OwnerKind = "Buff", CueKind = "Buff",
                TargetActorId = 7, InstanceKey = "delta:7:1", Stage = 20, SnapshotKind = 0, Lifetime = 2 });
            snapshot = new GatewayStateSyncSnapshot(1UL, 10, 0, true, snapshot.Actors,
                eventEpoch: "epoch-1", usesFixedBaseline: true, stateStreamGeneration: stream, snapshotId: 1,
                playerSkillBaseline: snapshot.PlayerSkillBaseline,
                presentationCueBaseline: MobaPresentationCueSnapshotCodec.Serialize(cues.ToArray()));
            fixture.Runtime.HandleSnapshot(snapshot);
            clock.NowSeconds += 9d;
            Assert.That(fixture.Context.TryInitializeCommittedHud(() => true, (_, channel) =>
            {
                if (channel.OpCode != MobaOpCodes.Snapshot.PresentationCue) return;
                var active = MobaPresentationCueSnapshotCodec.Deserialize(channel.Payload);
                Assert.That(active.Length, Is.EqualTo(2));
                Assert.That(active[0].InstanceKey, Is.EqualTo("tag:7:1"), "无计时 Tag 不能按过期 Buff 删除。");
            }), Is.True);
            snapshot = new GatewayStateSyncSnapshot(1UL, 11, 0, true, snapshot.Actors,
                eventEpoch: "epoch-1", usesFixedBaseline: true, stateStreamGeneration: stream, snapshotId: 2,
                playerSkillBaseline: snapshot.PlayerSkillBaseline);
            fixture.Runtime.HandleSnapshot(snapshot);
            var channels = new List<int>();
            Assert.That(fixture.Context.TryInitializeCommittedHud(() => true,
                (_, channel) => channels.Add(channel.OpCode)), Is.True);
            Assert.That(channels, Is.EqualTo(new[] { MobaOpCodes.Snapshot.SkillState }),
                "缺失通道不合成空集，也不拼接上一提交的 Cue。");
        }

        [Test]
        public void CommittedPresentation_ActualHudInitializationRestoresOverheadWithoutFloatingText()
        {
            var plan = CreateLocalProofPlan();
            var clock = new TimingClock { NowSeconds = 100d };
            using var fixture = new Fixture(timingClock: clock);
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            using var route = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            var snapshot = HudSnapshot(Guid.NewGuid(), 1, 10, 7);
            var cues = MobaPresentationCueSnapshotCodec.Deserialize(snapshot.PresentationCueBaseline).ToList();
            cues.Insert(0, new MobaPresentationCueSnapshotEntry { OwnerKind = "Tag", CueKind = "Tag",
                TargetActorId = 7, InstanceKey = "tag:7:1002", Stage = 20, SnapshotKind = 1, Lifetime = 2 });
            snapshot = new GatewayStateSyncSnapshot(1UL, 10, 0, true, snapshot.Actors, eventEpoch: "epoch-1",
                usesFixedBaseline: true, stateStreamGeneration: snapshot.StateStreamGeneration, snapshotId: 1,
                playerSkillBaseline: snapshot.PlayerSkillBaseline,
                presentationCueBaseline: MobaPresentationCueSnapshotCodec.Serialize(cues.ToArray()),
                shieldStateBaseline: MobaShieldStateSnapshotCodec.Serialize(new[] {
                    new MobaShieldStateSnapshotEntry { ActorId = 7, CurrentShield = 42, Capacity = 50 } }),
                actorIndicatorBaseline: MobaActorIndicatorSnapshotCodec.Serialize(new[] {
                    new MobaActorIndicatorSnapshotEntry { ActorId = 7, LayoutId = 2, IndicatorId = 1,
                        Current = 75, Max = 100, HasMax = true, Availability = 1 } }));
            fixture.Runtime.HandleSnapshot(snapshot);
            var actorRoot = new GameObject("CommittedHudActorPosition");
            BattleViewActorTransformRegistry.Set(7, actorRoot.transform);
            try
            {
                using var hud = new CommittedHudConsumer(fixture.Context);
                var overhead = hud.Root.GetComponentInChildren<BattleHudOverheadView>(true);
                Assert.That(overhead, Is.Not.Null);
                Assert.That(overhead.HealthFill.fillAmount, Is.EqualTo(.75f).Within(.001f));
                Assert.That(overhead.ShieldFill.fillAmount, Is.EqualTo(.42f).Within(.001f));
                Assert.That(overhead.ShieldFill.gameObject.activeSelf, Is.True);
                Assert.That(hud.FloatingCount, Is.Zero, "初始化不能播放正常 Tag Started 的霸体飘字。");
                Assert.That(hud.Refresh(), Is.True);
                Assert.That(hud.FloatingCount, Is.Zero);
                Assert.That(overhead.HealthFill.fillAmount, Is.EqualTo(.75f).Within(.001f));
            }
            finally
            {
                BattleViewActorTransformRegistry.Remove(7);
                UnityEngine.Object.DestroyImmediate(actorRoot);
            }
        }

        [Test]
        public void CommittedPresentation_DirectedInitializationStopsAfterActualHudDisposal()
        {
            var plan = CreateLocalProofPlan();
            using var fixture = new Fixture();
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            using var route = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            fixture.Runtime.HandleSnapshot(HudSnapshot(Guid.NewGuid(), 1, 10, 7));
            using var hud = new CommittedHudConsumer(fixture.Context);
            var received = 0;
            Assert.That(fixture.Context.TryInitializeCommittedHud(() => hud.Input != null, (_, _) =>
            {
                received++;
                hud.Dispose();
            }), Is.False);
            Assert.That(received, Is.EqualTo(1));
        }

        private static GatewayStateSyncSnapshot CombineHudSnapshots(Guid stream, long id, int frame,
            GatewayStateSyncSnapshot first, GatewayStateSyncSnapshot second, bool reverse)
        {
            var a = MobaStateSyncPlayerBaselineCodec.Decode(first.PlayerSkillBaseline);
            var b = MobaStateSyncPlayerBaselineCodec.Decode(second.PlayerSkillBaseline);
            var remote = b.Players[0];
            remote.PlayerId = "p2";
            var players = new[] { a.Players[0], remote };
            var skills = MobaSkillStateSnapshotCodec.Deserialize(a.Skills)
                .Concat(MobaSkillStateSnapshotCodec.Deserialize(b.Skills)).ToArray();
            var actors = first.Actors.Concat(second.Actors).ToArray();
            var cues = MobaPresentationCueSnapshotCodec.Deserialize(first.PresentationCueBaseline)
                .Concat(MobaPresentationCueSnapshotCodec.Deserialize(second.PresentationCueBaseline))
                .Where(entry => entry.SnapshotKind != (int)AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind.ActiveBaselineEnd)
                .ToList();
            if (reverse)
            {
                Array.Reverse(players);
                Array.Reverse(skills);
                Array.Reverse(actors);
                cues.Reverse();
            }
            cues.Add(new MobaPresentationCueSnapshotEntry {
                SnapshotKind = (int)AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind.ActiveBaselineEnd });
            return new GatewayStateSyncSnapshot(1UL, frame, 0d, true, actors, eventEpoch: "epoch-1",
                usesFixedBaseline: true, stateStreamGeneration: stream, snapshotId: id,
                playerSkillBaseline: MobaStateSyncPlayerBaselineCodec.Encode(a.ProjectionOpCode,
                    a.ProjectionSchemaVersion, a.Projection, players, MobaSkillStateSnapshotCodec.Serialize(skills)),
                presentationCueBaseline: MobaPresentationCueSnapshotCodec.Serialize(cues.ToArray()));
        }

        private static GatewayStateSyncSnapshot HudSnapshot(Guid stream, long id, int frame, int actorId,
            int heroId = 1001, bool disabled = false, bool buff = true)
        {
            var actors = actorId <= 0 ? Array.Empty<GatewayStateSyncActorSnapshot>() : new[] {
                new GatewayStateSyncActorSnapshot(actorId, 10f, 0f, 0f, 0f, 0f, 0f, 100f, 100f,
                    1, (int)SpawnEntityKind.Character, heroId, 0) };
            var baseline = MobaStateSyncPlayerBaselineCodec.Decode(BuildPlayerBaseline(actors));
            var skills = MobaSkillStateSnapshotCodec.Deserialize(baseline.Skills);
            for (var i = 0; i < skills.Length; i++)
            {
                skills[i].Availability = disabled ? MobaSkillAvailabilityState.Disabled : MobaSkillAvailabilityState.CoolingDown;
                skills[i].CooldownTotalMs = 10000;
                skills[i].CooldownRemainingMs = 8000;
                skills[i].CooldownEndTimeMs = 8000;
            }
            var cues = new List<MobaPresentationCueSnapshotEntry>();
            if (actorId > 0 && buff)
                cues.Add(new MobaPresentationCueSnapshotEntry { OwnerKind = "Buff", CueKind = "Buff",
                    InstanceKey = $"buff:{actorId}:30020020:99", TargetActorId = actorId, SourceActorId = actorId,
                    Stage = (int)AbilityKit.Demo.Moba.Share.PresentationCueStage.Started,
                    SnapshotKind = (int)AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind.ActiveBaseline,
                    StackCount = 1, MaxStackCount = 1, ElapsedSeconds = 1f, RemainingSeconds = 5f });
            cues.Add(new MobaPresentationCueSnapshotEntry {
                SnapshotKind = (int)AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind.ActiveBaselineEnd });
            return new GatewayStateSyncSnapshot(1UL, frame, 0d, true, actors, eventEpoch: "epoch-1",
                usesFixedBaseline: true, stateStreamGeneration: stream, snapshotId: id,
                playerSkillBaseline: MobaStateSyncPlayerBaselineCodec.Encode(baseline.ProjectionOpCode,
                    baseline.ProjectionSchemaVersion, baseline.Projection, baseline.Players,
                    MobaSkillStateSnapshotCodec.Serialize(skills)),
                presentationCueBaseline: MobaPresentationCueSnapshotCodec.Serialize(cues.ToArray()));
        }

        private static void AssertCommittedHud(CommittedHudConsumer hud, GatewayStateSyncSnapshot snapshot,
            string cooldown, bool buff)
        {
            var baseline = MobaStateSyncPlayerBaselineCodec.Decode(snapshot.PlayerSkillBaseline);
            var skills = MobaSkillStateSnapshotCodec.Deserialize(baseline.Skills);
            Assert.That(hud.Input.SkillSpecs.Values.Select(spec => spec.SkillId),
                Is.EquivalentTo(skills.Select(skill => skill.SkillId)));
            Assert.That(hud.Input.InputUi.SkillButtonCount, Is.EqualTo(skills.Length));
            foreach (var skill in skills)
            {
                var button = hud.Input.InputUi.SkillViews.Single(view => view.InputSlot == skill.Slot);
                Assert.That(button.PresentationName, Is.Not.Empty);
                Assert.That(hud.Input.SkillLevels[skill.Slot], Is.EqualTo(skill.Level));
                var text = (UnityEngine.UI.Text)button.GetType().GetField("_cooldownText",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(button);
                Assert.That(text.gameObject.activeSelf, Is.True);
                Assert.That(text.text, Is.EqualTo(cooldown));
            }
            var bar = hud.Input.InputUi.SkillBuffStatusBar;
            Assert.That(bar.transform.Cast<Transform>().Count(item => item.gameObject.activeSelf), Is.EqualTo(buff ? 1 : 0));
            if (buff)
                Assert.That(bar.transform.Find("Buff0/CountdownRing").GetComponent<UnityEngine.UI.Image>().fillAmount,
                    Is.EqualTo(5f / 6f).Within(.001f));
        }

        private sealed class CommittedHudConsumer : IDisposable
        {
            private readonly UnityEngine.EventSystems.EventSystem[] _priorSystems =
                UnityEngine.Object.FindObjectsOfType<UnityEngine.EventSystems.EventSystem>();
            private readonly BattleHudFeature _hud = new BattleHudFeature();
            private readonly GamePhaseContext _phase;
            internal BattleHudInputController Input => (BattleHudInputController)typeof(BattleHudFeature)
                .GetField("_inputController", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_hud);
            internal RectTransform Root => ((BattleHudCanvasController)typeof(BattleHudFeature)
                .GetField("_canvasController", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_hud)).Root;
            internal int FloatingCount
            {
                get
                {
                    var binder = typeof(BattleHudFeature).GetField("_binder",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_hud);
                    var floating = typeof(BattleHudBinder).GetField("_floatingTexts",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(binder);
                    return ((ICollection)typeof(BattleHudFloatingTextController).GetField("_floating",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(floating)).Count;
                }
            }

            internal CommittedHudConsumer(BattleContext context)
            {
                var features = new TestFeatureStore();
                features.Set<IBattleHudPresentationPort>(context);
                features.Set<IBattleHudInputSink>(context);
                _phase = new GamePhaseContext(new TestGameHost(), features, null);
                try { _hud.OnAttach(_phase); }
                catch { Dispose(); throw; }
            }

            internal void Tick() => _hud.Tick(_phase, 0f);

            internal bool Refresh() => _hud.RefreshPresentationState();

            public void Dispose()
            {
                try { _hud.OnDetach(_phase); }
                finally
                {
                    foreach (var system in UnityEngine.Object.FindObjectsOfType<UnityEngine.EventSystems.EventSystem>())
                        if (Array.IndexOf(_priorSystems, system) < 0)
                            UnityEngine.Object.DestroyImmediate(system.gameObject);
                }
            }
        }

        /// <summary>
        /// 已提交表现的外部回调可重入换代；旧批次不得继续向新会话投递剩余通道。
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void CommittedPresentation_ReentrantGenerationStopsRemainingChannels(bool replaceAtFirstFrame)
        {
            using var fixture = new Fixture();
            using var routing = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            var observed = new List<int>();
            fixture.BeginGeneration(firstFrameReceived: () =>
            {
                if (replaceAtFirstFrame) fixture.BeginGeneration();
            });
            routing.Snapshots.SnapshotReceived += (_, snapshot) =>
            {
                observed.Add(snapshot.OpCode);
                if (snapshot.OpCode == MobaOpCodes.Snapshot.ShieldState) fixture.BeginGeneration();
            };
            var snapshot = new GatewayStateSyncSnapshot(1UL, 10, 0, true, new[] { ActorSnapshot(7, 10) },
                eventEpoch: "epoch-1", usesFixedBaseline: true, stateStreamGeneration: Guid.NewGuid(), snapshotId: 1,
                presentationCueBaseline: MobaPresentationCueSnapshotCodec.Serialize(new[] {
                    new MobaPresentationCueSnapshotEntry { SnapshotKind = (int)AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind.ActiveBaselineEnd } }),
                shieldStateBaseline: MobaShieldStateSnapshotCodec.Serialize(Array.Empty<MobaShieldStateSnapshotEntry>()),
                actorIndicatorBaseline: MobaActorIndicatorSnapshotCodec.Serialize(Array.Empty<MobaActorIndicatorSnapshotEntry>()));
            fixture.Runtime.HandleSnapshot(snapshot);
            Assert.That(observed, Is.EqualTo(replaceAtFirstFrame ? Array.Empty<int>() : new[] {
                MobaOpCodes.Snapshot.PresentationCue, MobaOpCodes.Snapshot.ShieldState }));
            Assert.That(fixture.Runtime.CommittedTiming, Is.Null, "换代已清除旧提交的表现锚点。");
        }

        [TestCase(0, false)]
        [TestCase(0, true)]
        [TestCase(MobaOpCodes.Snapshot.PresentationCue, false)]
        [TestCase(MobaOpCodes.Snapshot.PresentationCue, true)]
        [TestCase(MobaOpCodes.Snapshot.ShieldState, false)]
        [TestCase(MobaOpCodes.Snapshot.ShieldState, true)]
        public void CommittedPresentation_RouteReplacementStopsRemainingChannels(int replaceAt, bool reuseDispatcher)
        {
            using var fixture = new Fixture();
            using var routing = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            using var replacement = reuseDispatcher ? null : new SnapshotDispatcher();
            var originalObserved = new List<int>();
            var replacementObserved = new List<int>();
            if (replacement != null)
                replacement.SnapshotReceived += (_, value) => replacementObserved.Add(value.OpCode);
            void ReplaceRoute() => fixture.Context.BindSnapshotRouting(replacement ?? routing.Snapshots, null, null);
            fixture.BeginGeneration(firstFrameReceived: () => { if (replaceAt == 0) ReplaceRoute(); });
            routing.Snapshots.SnapshotReceived += (_, value) =>
            {
                originalObserved.Add(value.OpCode);
                if (value.OpCode == replaceAt) ReplaceRoute();
            };
            var snapshot = new GatewayStateSyncSnapshot(1UL, 10, 0, true, new[] { ActorSnapshot(7, 10) },
                eventEpoch: "epoch-1", usesFixedBaseline: true, stateStreamGeneration: Guid.NewGuid(), snapshotId: 1,
                presentationCueBaseline: MobaPresentationCueSnapshotCodec.Serialize(new[] {
                    new MobaPresentationCueSnapshotEntry { SnapshotKind = (int)AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind.ActiveBaselineEnd } }),
                shieldStateBaseline: MobaShieldStateSnapshotCodec.Serialize(Array.Empty<MobaShieldStateSnapshotEntry>()),
                actorIndicatorBaseline: MobaActorIndicatorSnapshotCodec.Serialize(Array.Empty<MobaActorIndicatorSnapshotEntry>()));
            fixture.Runtime.HandleSnapshot(snapshot);
            var expected = replaceAt == 0 ? Array.Empty<int>() : replaceAt == MobaOpCodes.Snapshot.PresentationCue
                ? new[] { MobaOpCodes.Snapshot.PresentationCue }
                : new[] { MobaOpCodes.Snapshot.PresentationCue, MobaOpCodes.Snapshot.ShieldState };
            Assert.That(originalObserved, Is.EqualTo(expected));
            Assert.That(replacementObserved, Is.Empty, "新路由不能接收旧批次的剩余通道。");
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(10));
            Assert.That(fixture.Runtime.CommittedTiming, Is.Not.Null, "表现路由变化不撤销权威提交。");
        }

        /// <summary>
        /// 退役先取消独立 RTT 源，等待在途请求结束；迟到响应不能留下新估算或再次采样。
        /// </summary>
        [UnityTest]
        public IEnumerator PredictionBinding_RetirementDrainsRoundTripWithoutReusingRoomPreparation()
        {
            var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 7, 7, 1);
            var disposed = false;
            var binding = new AuthoritativeStateRecoveryRuntime.LocalPredictionBinding(in scope,
                new BindingSession(() => disposed = true), () => true, () => true, true);
            var client = new PendingPredictionClockClient();
            var source = new GatewayClockSynchronizer();
            var options = new BattleStartPlanTimeSyncOptions(50, 60000, .2, 2000, 2, 1, 0, 30);
            binding.RoundTripSource = source;
            try
            {
                source.Start(client, in options, null, null);
                yield return new WaitUntil(() => client.Requested.Task.IsCompleted);
                Assert.That(binding.Retire(), Is.Null);
                Assert.That(disposed, Is.True);
                Assert.That(binding.RoundTripSource, Is.Null);
                Assert.That(client.Token.IsCancellationRequested, Is.True);
                var drain = binding.PendingRetirement;
                Assert.That(drain.IsCompleted, Is.False, "请求尚未结束，退役等待不能伪装完成");
                Assert.That(binding.Retire(), Is.Null);
                Assert.That(binding.PendingRetirement, Is.SameAs(drain));
                client.Response.TrySetResult(new GatewayTimeSyncResult(123, 456, 1000));
                yield return new WaitUntil(() => drain.IsCompleted);
                drain.GetAwaiter().GetResult();
                Assert.That(source.Estimate.HasClockSync, Is.False);
            }
            finally
            {
                client.Response.TrySetCanceled();
                binding.Retire();
                source.Dispose();
            }
        }

        /// <summary>
        /// 保留在途请求以验证取消与排空分别发生，不把取消通知当请求完成。
        /// </summary>
        private sealed class PendingPredictionClockClient : IGatewayClockCapability
        {
            internal readonly TaskCompletionSource<bool> Requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal readonly TaskCompletionSource<GatewayTimeSyncResult> Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal System.Threading.CancellationToken Token;
            public Task<GatewayTimeSyncResult> TimeSyncAsync(uint opCode, long sent,
                TimeSpan? timeout = null, System.Threading.CancellationToken cancellationToken = default)
            {
                Token = cancellationToken;
                Requested.TrySetResult(true);
                return Response.Task;
            }
        }

        /// <summary>
        /// 每项清理独立且至多一次；全部引用在第一个外部回调之前摘除。
        /// </summary>
        [TestCase(false, false, false)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, false, true)]
        [TestCase(true, true, true)]
        [TestCase(false, true, true)]
        public void PredictionBinding_RetiresEveryResourceOnceDespiteFailures(bool inputFails, bool damageFails, bool disposeFails)
        {
            var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 7, 7, 1);
            var order = new List<string>();
            var session = new BindingSession(() =>
            {
                order.Add("dispose");
                if (disposeFails) throw new InvalidOperationException("dispose-failure");
            });
            var binding = new AuthoritativeStateRecoveryRuntime.LocalPredictionBinding(in scope, session, () => true, () => true, true);
            binding.BindInput(_ => default);
            binding.Negotiate("fixture", 2, 3);
            binding.UnbindInput = () =>
            {
                order.Add("input");
                Assert.That(binding.Session, Is.Null);
                Assert.That(binding.ReadInput, Is.Null);
                Assert.That(binding.NetworkFingerprint, Is.Null);
                Assert.That(binding.Retire(), Is.Null, "重入退役不能重复清理。");
                Assert.Throws<InvalidOperationException>(() => binding.BindInput(_ => default));
                Assert.Throws<InvalidOperationException>(() => binding.Negotiate("old", 2, 3));
                if (inputFails) throw new InvalidOperationException("input-failure");
            };
            binding.UnbindDamage = () =>
            {
                order.Add("damage");
                if (damageFails) throw new InvalidOperationException("damage-failure");
            };
            var failure = binding.Retire();
            Assert.That(order, Is.EqualTo(new[] { "input", "damage", "dispose" }));
            Assert.That(binding.Observe(true, false, true).State,
                Is.EqualTo(AuthoritativeStateRecoveryRuntime.LocalPredictionAdmissionState.Retired));
            var failures = failure == null ? Array.Empty<Exception>() :
                failure is AggregateException aggregate ? aggregate.Flatten().InnerExceptions.ToArray() : new[] { failure };
            Assert.That(failures.Length, Is.EqualTo((inputFails ? 1 : 0) + (damageFails ? 1 : 0) + (disposeFails ? 1 : 0)));
            var expectedFailures = new List<string>();
            if (inputFails) expectedFailures.Add("input-failure");
            if (damageFails) expectedFailures.Add("damage-failure");
            if (disposeFails) expectedFailures.Add("dispose-failure");
            Assert.That(failures.Select(value => value.Message), Is.EquivalentTo(expectedFailures));
            Assert.That(binding.Retire(), Is.Null);
            binding.Suspend();
            Assert.That(session.Suspends, Is.Zero);
            Assert.That(order.Count, Is.EqualTo(3));
        }

        /// <summary>
        /// 准入读取原会话状态，不自行推进或裁剪输入。
        /// </summary>
        [Test]
        public void PredictionBinding_ObservesAdmissionWithoutOwningAnotherBaseline()
        {
            var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 7, 7, 1);
            var baseline = false;
            var prediction = false;
            var session = new BindingSession(() => { });
            var binding = new AuthoritativeStateRecoveryRuntime.LocalPredictionBinding(in scope, session,
                () => baseline, () => prediction, true);
            var state = AuthoritativeStateRecoveryRuntime.LocalPredictionAdmissionState.AwaitingFullBaseline;
            AssertState(state);
            baseline = true;
            AssertState(AuthoritativeStateRecoveryRuntime.LocalPredictionAdmissionState.NotNegotiated);
            binding.Negotiate("fixture", 2, 3);
            AssertState(AuthoritativeStateRecoveryRuntime.LocalPredictionAdmissionState.InsufficientCoverage);
            prediction = true;
            AssertState(AuthoritativeStateRecoveryRuntime.LocalPredictionAdmissionState.Unbound);
            binding.BindInput(_ => default);
            AssertState(AuthoritativeStateRecoveryRuntime.LocalPredictionAdmissionState.Ready);
            Assert.Throws<InvalidOperationException>(() => binding.BindInput(_ => default));
            Assert.That(binding.Observe(true, true, true).State, Is.EqualTo(state));
            Assert.That(binding.Observe(false, false, true).State,
                Is.EqualTo(AuthoritativeStateRecoveryRuntime.LocalPredictionAdmissionState.Retired));
            binding.Suspend();
            Assert.That(session.Suspends, Is.EqualTo(1));
            Assert.That(binding.Retire(), Is.Null);

            void AssertState(AuthoritativeStateRecoveryRuntime.LocalPredictionAdmissionState expected)
            {
                var observed = binding.Observe(true, false, true);
                Assert.That(observed.State, Is.EqualTo(expected));
                Assert.That(observed.Scope.Matches(in scope), Is.True);
                Assert.That(observed.Reason, Is.Not.Empty);
            }
        }

        /// <summary>
        /// 真宿主退订回调中开始的新代际不受旧清理尾部影响。
        /// </summary>
        [Test]
        public void HostedBinding_StopReentryKeepsNewGenerationAndDamageSubscription()
        {
            var plan = CreateLocalProofPlan(scoped: true);
            var inputGeneration = Guid.NewGuid();
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, worlds, inputGeneration);
            fixture.BeginGeneration(plan: plan);
            var runtime = fixture.Runtime;
            var scope = new LocalStateSyncCastScope(runtime.LocalReplayGeneration, 1, Guid.NewGuid(), inputGeneration, 7, 7, 1);
            var original = runtime.AttachLocalBattleCast(in scope, 1f / 30, () => null);
            runtime.BindHostedBattleCast(original, _ => default);
            var oldUnbinds = 0;
            var newUnbinds = 0;
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> next = null;
            runtime.BindHostedConfirmedDamage(original, Guid.NewGuid(), _ => { }, () =>
            {
                oldUnbinds++;
                Assert.That(runtime.HostedBattleCast, Is.Null);
                fixture.BeginGeneration(plan: plan);
                var nextScope = new LocalStateSyncCastScope(runtime.LocalReplayGeneration, 1, Guid.NewGuid(), inputGeneration, 7, 7, 2);
                next = runtime.AttachLocalBattleCast(in nextScope, 1f / 30, () => null);
                runtime.BindHostedBattleCast(next, _ => default);
                runtime.BindHostedConfirmedDamage(next, Guid.NewGuid(), _ => { }, () => newUnbinds++);
            });
            runtime.StopAsync().GetAwaiter().GetResult();
            Assert.That(runtime.HostedBattleCast, Is.SameAs(next));
            Assert.That(next.Scope.Generation, Is.Not.EqualTo(scope.Generation));
            Assert.That(oldUnbinds, Is.EqualTo(1));
            Assert.That(newUnbinds, Is.Zero);
            Assert.Throws<InvalidOperationException>(() => runtime.BindHostedBattleCast(original, _ => default));
            Assert.Throws<InvalidOperationException>(() => runtime.BindHostedConfirmedDamage(original, Guid.NewGuid(), _ => { }, null));
            Assert.That(runtime.PredictionAdmission.State,
                Is.EqualTo(AuthoritativeStateRecoveryRuntime.LocalPredictionAdmissionState.AwaitingFullBaseline));
            Assert.That(fixture.Context.EnableRemoteInterpolation, Is.True);
            runtime.StopAsync().GetAwaiter().GetResult();
            runtime.StopAsync().GetAwaiter().GetResult();
            Assert.That(newUnbinds, Is.EqualTo(1));
        }

        /// <summary>
        /// 真宿主的退订异常不跳过会话释放，也不撤销回调中已经建立的新绑定。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void HostedBinding_UnbindFailureStillDisposesOldSession(bool rebind)
        {
            var sink = new BindingLogSink();
            var previousSink = AbilityKit.Core.Logging.Log.Sink;
            AbilityKit.Core.Logging.Log.SetSink(sink);
            try
            {
                var plan = CreateLocalProofPlan(scoped: true);
                var inputGeneration = Guid.NewGuid();
                using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
                using var worlds = new LocalTypedWorldInstaller();
                using var fixture = new Fixture(logic, worlds, inputGeneration);
                fixture.BeginGeneration(plan: plan);
                var runtime = fixture.Runtime;
                var scope = new LocalStateSyncCastScope(runtime.LocalReplayGeneration, 1, Guid.NewGuid(), inputGeneration, 7, 7, 1);
                var creations = 0;
                var original = runtime.AttachLocalBattleCast(in scope, 1f / 30, () => { creations++; return null; });
                runtime.BindHostedBattleCast(original, _ => default);
                var unbinds = 0;
                LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> next = null;
                runtime.BindHostedConfirmedDamage(original, Guid.NewGuid(), _ => { }, () =>
                {
                    unbinds++;
                    if (rebind)
                    {
                        fixture.BeginGeneration(plan: plan);
                        var nextScope = new LocalStateSyncCastScope(runtime.LocalReplayGeneration, 1, Guid.NewGuid(), inputGeneration, 7, 7, 2);
                        next = runtime.AttachLocalBattleCast(in nextScope, 1f / 30, () => null);
                        runtime.BindHostedBattleCast(next, _ => default);
                    }
                    throw new InvalidOperationException("unbind-failure");
                });
                var failure = Assert.Throws<InvalidOperationException>(() => runtime.StopAsync().GetAwaiter().GetResult());
                Assert.That(failure.Message, Is.EqualTo("unbind-failure"));
                Assert.That(unbinds, Is.EqualTo(1));
                Assert.That(runtime.HostedBattleCast, Is.SameAs(next));
                var stamp = new LocalStateSyncCastStamp(in scope, 10, 1);
                var anchor = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(in stamp, default, default);
                Assert.That(original.Adopt(in anchor, null), Is.EqualTo(LocalStateSyncCastResult.Ignored));
                Assert.That(creations, Is.Zero, "退订失败仍须释放旧会话，禁止旧会话重新创建候选。");
                Assert.Throws<InvalidOperationException>(() => runtime.StopAsync().GetAwaiter().GetResult());
                Assert.That(unbinds, Is.EqualTo(1));
            }
            finally { AbilityKit.Core.Logging.Log.SetSink(previousSink); }
        }

        private sealed class BindingLogSink : AbilityKit.Core.Logging.ILogSink
        {
            internal readonly List<Exception> Failures = new List<Exception>();
            public void Info(string message) { }
            public void Warning(string message) { }
            public void Error(string message) => Assert.Fail(message);
            public void Exception(Exception exception, string message = null) => Failures.Add(exception);
        }

        /// <summary>
        /// 权威移除旧角色时可在原代际装配新绑定；旧退役尾部不能摘除新输入源。
        /// </summary>
        [Test]
        public void HostedBinding_ActorRemovalCanRebindWithinSameGeneration()
        {
            var plan = CreateLocalProofPlan(scoped: true);
            var inputGeneration = Guid.NewGuid();
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, worlds, inputGeneration);
            fixture.BeginGeneration(plan: plan);
            var runtime = fixture.Runtime;
            var stream = Guid.NewGuid();
            var scope = new LocalStateSyncCastScope(runtime.LocalReplayGeneration, 1, stream, inputGeneration, 7, 7, 1);
            var original = runtime.AttachLocalBattleCast(in scope, 1f / 30, () => null);
            runtime.BindHostedBattleCast(original, _ => default);
            runtime.HandleSnapshot(LocalFixedSnapshot(stream, 1, 0, 10, new[] { ActorSnapshot(7, 1) }));
            Assert.That(original.HasBaseline, Is.True);
            var unbinds = 0;
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> next = null;
            runtime.BindHostedConfirmedDamage(original, Guid.NewGuid(), _ => { }, () =>
            {
                unbinds++;
                var nextScope = new LocalStateSyncCastScope(scope.Generation, 1, stream, inputGeneration, 8, 8, 1);
                next = runtime.AttachLocalBattleCast(in nextScope, 1f / 30, () => null);
                runtime.BindHostedBattleCast(next, _ => default);
            });
            runtime.HandleSnapshot(LocalFixedSnapshot(stream, 2, 0, 11, new[] { ActorSnapshot(8, 2) }));
            Assert.That(unbinds, Is.EqualTo(1));
            Assert.That(runtime.HostedBattleCast, Is.SameAs(next));
            Assert.That(next.Scope.Generation, Is.EqualTo(scope.Generation));
            Assert.That(runtime.PredictionAdmission.Scope.ActorId, Is.EqualTo(8));
            Assert.Throws<InvalidOperationException>(() => runtime.BindHostedBattleCast(original, _ => default));
            runtime.StopAsync().GetAwaiter().GetResult();
            Assert.That(unbinds, Is.EqualTo(1));
        }

        /// <summary>
        /// 挂起释放回调重开后，旧恢复信号不能请求或断开新会话的传输。
        /// </summary>
        [UnityTest]
        public IEnumerator HostedBinding_SuspendReentryDoesNotActOnNewTransport()
        {
            foreach (var signal in new[] { "authentication", "closed", "baseline" })
            {
                var plan = CreateLocalProofPlan(scoped: true);
                var inputGeneration = Guid.NewGuid();
                using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
                using var worlds = new LocalTypedWorldInstaller();
                using var fixture = new Fixture(logic, worlds, inputGeneration);
                fixture.BeginGeneration(plan: plan);
                var runtime = fixture.Runtime;
                var scope = new LocalStateSyncCastScope(runtime.LocalReplayGeneration, 1, Guid.NewGuid(), inputGeneration, 7, 7, 1);
                var nextTransport = new ControllableTransport();
                LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> next = null;
                var domain = new TrackingCastDomain(onDispose: () =>
                {
                    fixture.BeginGeneration(transport: nextTransport, plan: plan);
                    var nextScope = new LocalStateSyncCastScope(runtime.LocalReplayGeneration, 1, Guid.NewGuid(), inputGeneration, 7, 7, 2);
                    next = runtime.AttachLocalBattleCast(in nextScope, 1f / 30, () => null);
                    runtime.BindHostedBattleCast(next, _ => default);
                });
                var original = runtime.AttachLocalCast<int, int>(in scope, () => domain);
                var stamp = new LocalStateSyncCastStamp(in scope, 10, 1);
                var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, 10, 10);
                var snapshot = LocalFixedSnapshot(scope.Stream, 1, 0, 10, new[] { ActorSnapshot(7, 1) });
                Assert.That(runtime.CommitLocalCastSnapshot(original, in snapshot, in anchor,
                    new LocalStateSyncCastTerminalProof(in stamp, 0)), Is.EqualTo(LocalStateSyncCastResult.Published));
                if (signal == "authentication") runtime.HandleAuthenticationFailed(new InvalidOperationException("old-authentication"));
                else if (signal == "closed") runtime.HandleConnectionClosed();
                else runtime.HandleReliableTimelineInvalidated("old-baseline");
                Assert.That(next, Is.Not.Null, signal);
                Assert.That(runtime.HostedBattleCast, Is.SameAs(next), signal);
                Assert.That(nextTransport.DisconnectCount, Is.Zero, signal);
                Assert.That(nextTransport.FullStateRequests, Is.Empty, signal);
                Assert.That(fixture.Transport.FullStateRequests, Is.Empty, signal);
                Assert.That(domain.DisposalCount, Is.EqualTo(1), signal);
                var stop = runtime.StopAsync();
                yield return new WaitUntil(() => stop.IsCompleted);
                stop.GetAwaiter().GetResult();
                var committedTick = Resolve<IFrameTime>(fixture.PlaybackWorld).Frame.Value;
                runtime.HandleSnapshot(LocalFixedSnapshot(scope.Stream, 2, 0, 11, new[] { ActorSnapshot(7, 2) }));
                Assert.That(Resolve<IFrameTime>(fixture.PlaybackWorld).Frame.Value, Is.EqualTo(committedTick),
                    "结束宿主后的迟到快照不得重新导入世界。");
            }
        }

        /// <summary>
        /// 取消回调异常仍须等待原代际的异步恢复，且保留两个失败。
        /// </summary>
        [UnityTest]
        public IEnumerator RecoveryOperation_CancellationFailureStillWaitsForOwnedExecution()
        {
            var operation = new RecoveryGenerationOperation();
            operation.Begin();
            Assert.That(operation.TryReserve(out var token, out var reservation), Is.True);
            using var registration = token.Register(() => throw new InvalidOperationException("cancel-failure"));
            var completion = operation.EndAsync();
            Assert.That(completion.IsCompleted, Is.False);
            reservation.SetException(new InvalidOperationException("pending-failure"));
            yield return new WaitUntil(() => completion.IsCompleted);
            var failure = Assert.Throws<AggregateException>(() => completion.GetAwaiter().GetResult());
            Assert.That(failure.Flatten().InnerExceptions.Select(value => value.Message),
                Is.EquivalentTo(new[] { "cancel-failure", "pending-failure" }));
        }

        private sealed class BindingSession : ILocalStateSyncCastSession
        {
            private readonly Action _dispose;
            internal int Suspends;
            internal BindingSession(Action dispose) => _dispose = dispose;
            public void Suspend() => Suspends++;
            public void Dispose() => _dispose();
        }

        /*
         * 真实客户端提交入口必须先提交模型投影和玩家基线，再采用同修订技能值。
         * 缺失或错配的 section 撤下预测并保留输入；后续完整基线仍可在同代恢复。
         */
        [TestCase("valid", false, 0)]
        [TestCase("valid", true, 0)]
        [TestCase("missing-section", false, 0)]
        [TestCase("missing-section", true, 0)]
        [TestCase("wrong-model", false, 0)]
        [TestCase("wrong-fingerprint", true, 0)]
        [TestCase("wrong-revision", false, 0)]
        [TestCase("wrong-revision", true, 0)]
        [TestCase("wrong-input-generation", false, 0)]
        [TestCase("wrong-input-generation", true, 0)]
        [TestCase("valid", false, 1)]
        [TestCase("missing-section", false, 1)]
        [TestCase("wrong-model", false, 1)]
        [TestCase("wrong-fingerprint", false, 1)]
        [TestCase("wrong-revision", false, 1)]
        [TestCase("wrong-input-generation", false, 1)]
        [TestCase("valid", false, 2)]
        [TestCase("missing-section", false, 2)]
        [TestCase("wrong-model", false, 2)]
        [TestCase("wrong-fingerprint", false, 2)]
        [TestCase("wrong-revision", false, 2)]
        [TestCase("wrong-input-generation", false, 2)]
        [TestCase("valid", false, 3)]
        [TestCase("missing-section", false, 3)]
        [TestCase("wrong-model", false, 3)]
        [TestCase("wrong-fingerprint", false, 3)]
        [TestCase("wrong-revision", false, 3)]
        [TestCase("wrong-input-generation", false, 3)]
        [TestCase("valid", false, 4)]
        [TestCase("missing-section", false, 4)]
        [TestCase("wrong-model", false, 4)]
        [TestCase("wrong-fingerprint", false, 4)]
        [TestCase("wrong-revision", false, 4)]
        [TestCase("wrong-input-generation", false, 4)]
        public void NetworkSkillSection_HandleSnapshotCommitsBeforePublishingAndResumes(string mode, bool motion, int executionRecipe)
            => RunNetworkSkillSection(mode, motion, executionRecipe, false);

        [TestCase("valid")]
        [TestCase("missing-section")]
        [TestCase("wrong-fingerprint")]
        [TestCase("wrong-input-generation")]
        public void NetworkPredictionClock_UsesCommittedBaselineAndSingleUpdateBudget(string mode)
            => RunNetworkSkillSection(mode, false, 4, true);

        [TestCase(false)]
        [TestCase(true)]
        public void NetworkPredictionClock_ZeroStepDefersSealingUntilPositiveBudget(bool press)
            => RunNetworkSkillSection("valid", false, 4, true, zeroStepProbe: true, zeroStepPress: press);

        [TestCase(.1, false)]
        [TestCase(.6, true)]
        public void NetworkPredictionClock_CandidateConstructionConsumesOriginalFreshnessBudget(double seconds, bool authorityOnly)
            => RunNetworkSkillSection("valid", false, 4, true, creationCostSeconds: seconds,
                costAuthorityOnly: authorityOnly);

        [Test]
        public void NetworkInputGap_OnlyMatchingFullBaselineReopensAtSequenceOne()
            => RunNetworkSkillSection("valid", false, 4, false, "input-gap");

        [Test]
        public void NetworkInputTimeout_OnlyMatchingFullBaselineReopensWithoutResendingOldCommand()
            => RunNetworkSkillSection("valid", false, 4, false, "input-timeout");

        [Test]
        public void NetworkHudSequenceGap_DropsSkillAndReopensAtSequenceOneOnlyAfterMatchingFullBaseline()
            => RunNetworkSkillSection("valid", false, 4, false, "input-sequence-gap");

        [TestCase("hud-v4")]
        [TestCase("hud-v3")]
        [TestCase("authority")]
        [TestCase("wrong-player")]
        [TestCase("retired-prepare")]
        [TestCase("retired-serialize")]
        [TestCase("serialize-failure")]
        [TestCase("hosted-binding")]
        [TestCase("staged-fifo")]
        [TestCase("staged-full")]
        [TestCase("staged-capacity")]
        [TestCase("staged-release")]
        [TestCase("staged-cancel")]
        [TestCase("staged-failure")]
        [TestCase("staged-retire")]
        [TestCase("staged-unavailable")]
        [TestCase("staged-aim")]
        [TestCase("staged-host")]
        [TestCase("staged-motion")]
        [TestCase("staged-expired-rtt")]
        [TestCase("staged-prediction-off")]
        [TestCase("staged-paused")]
        [TestCase("staged-partial-prepare")]
        [TestCase("staged-sequence-gap")]
        public void NetworkInputRoute_UsesOriginalAllocatorAndRejectsStaleBindings(string routeMode)
            => RunNetworkSkillSection("valid", false, 4, false, routeMode);

        /// <summary>
        /// 同一提交只发布一个完整活动集；未确认的本地 Buff 不得被中间权威基线撤下。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void StateSyncPresentation_CommitsOneComposedCueBaselineWithoutRetractingPendingBuff(bool failObserver)
            => RunNetworkSkillSection("valid", false, 4, false, presentationProbe: true, failCueObserver: failObserver);

        [Test]
        public void StateSync_RepeatedHostedHudEntry_OnlyCurrentTransportSendsMoveAndSkill()
            => RunNetworkSkillSection("valid", false, 4, false, "repeat-hosted");

        private void RunNetworkSkillSection(string mode, bool motion, int executionRecipe, bool clocked,
            string routeMode = null, bool zeroStepProbe = false, bool zeroStepPress = false,
            double? creationCostSeconds = null, bool costAuthorityOnly = false, bool presentationProbe = false,
            bool failCueObserver = false)
        {
            const float delta = 1f / 30;
            var plan = CreateLocalProofPlan(scoped: true, playerId: "1");
            var inputGeneration = Guid.NewGuid();
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var installer = new LocalTypedWorldInstaller();
            var clock = new TimingClock { NowSeconds = 10 };
            var hostedFallback = routeMode is "staged-expired-rtt" or "staged-prediction-off";
            var repeatedEntry = routeMode == "repeat-hosted";
            var routeMovement = routeMode == "staged-motion" || hostedFallback || repeatedEntry;
            var gapConnection = routeMode is "input-gap" or "input-timeout" or "input-sequence-gap" ? new StubConnection() : null;
            var gapOptions = gapConnection == null ? null : new NetworkBattleConfig().WithGateway("127.0.0.1", 1)
                .WithSession("gap-test", "battle-1", "room-1").WithInjectedConnection(() => gapConnection)
                .UseRoomGatewayProtocol("battle-1", "room-1")
                .UseRoomGatewayStateSyncInput("battle-1", value => uint.Parse(value.Value), value => ulong.Parse(value.Value))
                .UseFixedBaselineStateSyncSubscription()
                .UseScopedStateSyncInput(1, 1, inputGeneration, receivesMovementProof: false, receivesSkillRecovery: true).Build();
            using var fixture = new Fixture(logic, installer, inputGeneration, clock, gapOptions);
            fixture.Context.Plan = plan;
            if (!repeatedEntry) fixture.AttachStateSyncTransport(in plan, () => { });
            using var source = Build("network-section-source");
            var actors = Resolve<MobaActorRegistry>(source);
            var actorId = actors.CopyActorIdsInOrder()[0];
            var settings = Resolve<LocalStateSyncSkillRecoverySettings>(source);
            LocalStateSyncCastScope scope = default;
            if (repeatedEntry)
            {
                VerifyRepeatedHostedEntry();
                return;
            }
            scope = new LocalStateSyncCastScope(fixture.Runtime.LocalReplayGeneration, 1, Guid.NewGuid(), inputGeneration,
                1, actorId, actors.GetEntityVersion(actorId));
            var nextCreationSeconds = 0d;
            var candidateCreations = 0;
            var session = fixture.Runtime.AttachLocalBattleCast(in scope, delta, () =>
                {
                    candidateCreations++;
                    var candidate = Build("network-section-candidate");
                    clock.NowSeconds += nextCreationSeconds;
                    nextCreationSeconds = 0;
                    return candidate;
                },
                movementEnabled: routeMovement, projectileMask: settings.Mask);
            fixture.Runtime.BindHostedBattleCast(session, _ => default);
            fixture.Runtime.BindNetworkSkillRecovery(session, settings.Fingerprint, 2, 3, routeMovement ? 4 : 0);
            using var cueRouting = presentationProbe ? ConfirmedViewSnapshotRuntime.Create(fixture.Context) : null;
            var cueBatches = new List<AbilityKit.Demo.Moba.Share.PresentationCueData[]>();
            var secondaryCueBatches = new List<AbilityKit.Demo.Moba.Share.PresentationCueData[]>();
            var rawCueCount = 0;
            var throwCueObserver = false;
            if (cueRouting != null) cueRouting.Snapshots.SnapshotReceived += (_, snapshot) =>
            {
                if (snapshot.OpCode != MobaOpCodes.Snapshot.PresentationCue) return;
                if (throwCueObserver)
                {
                    throwCueObserver = false;
                    throw new InvalidOperationException("injected-cue-observer-failure");
                }
                rawCueCount++;
            };
            using var cueSubscription = cueRouting?.Snapshots.Subscribe<AbilityKit.Demo.Moba.Share.PresentationCueData[]>(
                MobaOpCodes.Snapshot.PresentationCue, (_, entries) => cueBatches.Add(entries));
            using var secondaryCueSubscription = cueRouting?.Snapshots.Subscribe<AbilityKit.Demo.Moba.Share.PresentationCueData[]>(
                MobaOpCodes.Snapshot.PresentationCue, (_, entries) => secondaryCueBatches.Add(entries));
            if (presentationProbe) fixture.Runtime.BindPredictionPresentation(session);
            session.MeasureRecovery = clocked;
            var reads = 0;
            var sends = 0;
            if (clocked)
            {
                var options = new LocalStateSyncPredictionClock.Options(delta, 0, 1);
                fixture.Runtime.BindNetworkBattleInput(session, in options, (tick, previous) =>
                {
                    reads++;
                    if (zeroStepProbe || creationCostSeconds.HasValue)
                    {
                        var sampled = new SkillInputEvent(2, SkillInputPhase.Press, aimDir: Vec3.Forward,
                            targetFrame: tick, inputSequence: previous + 1, entityVersion: scope.EntityVersion);
                        return (zeroStepPress || creationCostSeconds.HasValue) && reads == 1
                            ? new[] { new LocalStateSyncTickCommand(in sampled, scope.EntityVersion) }
                            : Array.Empty<LocalStateSyncTickCommand>();
                    }
                    return reads == 1 ? new[] { new LocalStateSyncTickCommand(tick, previous + 1, scope.EntityVersion,
                        LocalStateSyncInputBarrier.UnsupportedCommand) } : Array.Empty<LocalStateSyncTickCommand>();
                }, _ => sends++);
                fixture.Runtime.ObserveNetworkPredictionRoundTrip(1, .25, 10, 9);
                fixture.Runtime.ObserveNetworkPredictionRoundTrip(2, zeroStepProbe || creationCostSeconds.HasValue ? 0 : .25, 10, 10);
            }
            Step(1);
            fixture.Runtime.HandleSnapshot(Snapshot(1, 0));
            Assert.That(session.HasPrediction, Is.True, session.LastCandidateFailure?.ToString());
            if (presentationProbe)
            {
                fixture.Runtime.PresentPrediction();
                Assert.That(cueBatches, Has.Count.EqualTo(1), "提交和表现更新必须共用完整 Cue 基线发布入口。");
                Assert.That(session.Advance(2, null), Is.True);
                var predictedPress = new SkillInputEvent(2, SkillInputPhase.Press, aimDir: Vec3.Forward,
                    targetFrame: 3, inputSequence: 1, entityVersion: scope.EntityVersion);
                Assert.That(session.Advance(3, predictedPress), Is.True);
                fixture.Runtime.PresentPrediction();
                var pendingKeys = cueBatches.Last().Where(entry => entry.Domain == AbilityKit.Demo.Moba.Share.PresentationCueDomain.Buff &&
                    entry.TargetActorId == actorId && entry.SnapshotKind == AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind.ActiveBaseline)
                    .Select(entry => entry.InstanceKey).ToArray();
                Assert.That(pendingKeys, Is.Not.Empty, "候选必须通过真实技能链产生计时 Buff Cue。");
                cueBatches.Clear();
                secondaryCueBatches.Clear();
                rawCueCount = 0;
                Step(2);
                var nextSnapshot = Snapshot(2, 0);
                throwCueObserver = failCueObserver;
                if (failCueObserver)
                    Assert.Throws<InvalidOperationException>(() => fixture.Runtime.HandleSnapshot(nextSnapshot));
                else fixture.Runtime.HandleSnapshot(nextSnapshot);
                Assert.That(session.HasPrediction, Is.True, session.LastCandidateFailure?.ToString());
                Assert.That(fixture.Runtime.CommittedTiming.Value.SnapshotId, Is.EqualTo(2), "表现失败不能撤销权威提交。");
                fixture.Runtime.PresentPrediction();
                fixture.Runtime.PresentPrediction();
                Assert.That(cueBatches, Has.Count.EqualTo(1));
                Assert.That(secondaryCueBatches, Has.Count.EqualTo(1), "HUD 等其他类型化订阅必须收到相同合并集合。");
                Assert.That(rawCueCount, Is.EqualTo(1), "原始快照观察者仍能看到最终完整集合。");
                Assert.That(secondaryCueBatches[0], Is.SameAs(cueBatches[0]));
                Assert.That(cueBatches[0].Where(entry => entry.SnapshotKind == AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind.ActiveBaseline)
                    .Select(entry => entry.InstanceKey), Is.SupersetOf(pendingKeys), "不得先发布会撤下预测实例的权威中间集合。");
                Assert.That(cueBatches[0].Last().SnapshotKind, Is.EqualTo(AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind.ActiveBaselineEnd));
                fixture.Context.BindSnapshotRouting(cueRouting.Snapshots, fixture.Context.SnapshotPipeline, fixture.Context.CmdHandler);
                fixture.Runtime.PresentPrediction();
                Assert.That(cueBatches, Has.Count.EqualTo(2), "同一派发器重新绑定后必须为新路由代际补发基线。");
                Assert.That(rawCueCount, Is.EqualTo(2));
                return;
            }
            if (gapConnection != null)
            {
                VerifyInputGap();
                return;
            }
            var input = new SkillInputEvent(2, SkillInputPhase.Press, aimPos: new Vec3(100, 0, 120), aimDir: Vec3.Forward,
                targetFrame: 2, inputSequence: 1, entityVersion: scope.EntityVersion);
            Assert.That(session.Advance(2, input), Is.True);
            Assert.That(executionRecipe > 0 ? session.Observation.RunnerCount + session.Observation.BuffCount > 0 : motion ? session.Observation.MotionCount > 0 : session.Observation.Flight.HasValue, Is.True);
            Assert.That(session.PendingCount, Is.EqualTo(1));
            Step(2, input);
            Step(3);
            Assert.That(session.Advance(3, null), Is.True);
            var delivery = Snapshot(2, 1, mode);
            fixture.Runtime.HandleSnapshot(delivery);
            /* 角色模型与玩家基线不匹配时，整份权威提交应拒绝。 */
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame,
                Is.EqualTo(executionRecipe > 0 && mode == "wrong-model" ? 1 : 3));
            Assert.That(fixture.Runtime.HostedBattleCast, Is.SameAs(session));
            if (mode == "valid")
            {
                Assert.That(session.HasPrediction, Is.True, session.LastCandidateFailure?.ToString());
                Assert.That(executionRecipe > 0 ? session.Observation.RunnerCount + session.Observation.BuffCount > 0 : motion ? session.Observation.MotionCount > 0 : session.Observation.Flight.HasValue, Is.True);
                Assert.That(session.PendingCount, Is.Zero);
            }
            else
            {
                Assert.That(session.HasPrediction, Is.False);
                Assert.That(session.PendingCount, Is.EqualTo(1));
                Assert.That(session.TerminalThrough, Is.Zero);
            }
            Step(4);
            nextCreationSeconds = creationCostSeconds ?? 0;
            fixture.Runtime.HandleSnapshot(Snapshot(3, 1));
            Assert.That(session.HasPrediction, Is.True, session.LastCandidateFailure?.ToString());
            Assert.That(session.PendingCount, Is.Zero);
            Assert.That(session.TerminalThrough, Is.EqualTo(1));
            Assert.That(executionRecipe > 0 ? session.Observation.RunnerCount + session.Observation.BuffCount > 0 : motion ? session.Observation.MotionCount > 0 : session.Observation.Flight.HasValue, Is.True);
            var published = session.PublishedWorld;
            fixture.Runtime.HandleSnapshot(delivery);
            Assert.That(session.PublishedWorld, Is.SameAs(published));
            Assert.That(session.AuthorityTick, Is.EqualTo(4));
            var measured = fixture.Runtime.NetworkPredictionRecovery;
            Assert.That(measured.HasValue, Is.EqualTo(clocked), "默认关闭测量，不建立额外恢复账本");
            if (measured.HasValue)
            {
                Assert.That(measured.Value.SnapshotId, Is.EqualTo(3), "迟到快照不覆盖最近测量");
                Assert.That(measured.Value.Tick, Is.EqualTo(4));
                Assert.That(measured.Value.Result, Is.EqualTo(LocalStateSyncCastResult.Published));
                Assert.That(measured.Value.Decode, Is.GreaterThanOrEqualTo(0));
                Assert.That(measured.Value.Adopt, Is.GreaterThanOrEqualTo(0));
                Assert.That(measured.Value.Total, Is.EqualTo(measured.Value.Decode + measured.Value.Adopt));
                Assert.That(measured.Value.AllocatedBytes, Is.GreaterThanOrEqualTo(0));
                Assert.That(measured.Value.StartedSeconds, Is.EqualTo(10));
                Assert.That(measured.Value.CompletedSeconds, Is.EqualTo(10 + (creationCostSeconds ?? 0)));
            }
            if (routeMode != null) VerifyNetworkRoute();
            if (creationCostSeconds.HasValue)
            {
                var committed = fixture.Runtime.CommittedTiming.Value;
                Assert.That(committed.ReceivedSeconds, Is.EqualTo(10));
                Assert.That(committed.CommittedSeconds, Is.EqualTo(10), "构建候选不能刷新权威快照入口锚点");
                Assert.That(fixture.Runtime.NetworkPredictionBudget.HasValue, Is.False);
                fixture.Runtime.TickNetworkBattleCastUpdate();
                var consumed = fixture.Runtime.NetworkPredictionInput.Value;
                Assert.That(consumed.AuthorityOnly, Is.EqualTo(costAuthorityOnly));
                Assert.That(consumed.HadPrediction, Is.EqualTo(!costAuthorityOnly));
                Assert.That(consumed.Clock.Reason, Is.EqualTo(costAuthorityOnly
                    ? LocalStateSyncPredictionClock.PauseReason.SnapshotSilent : LocalStateSyncPredictionClock.PauseReason.None));
                Assert.That(session.HasInputBarrier, Is.EqualTo(costAuthorityOnly));
                Assert.That(session.PendingCount, Is.EqualTo(1));
                Assert.That(sends, Is.EqualTo(1));
                var budget = consumed.Budget.Value;
                Assert.That(budget.SnapshotId, Is.EqualTo(3));
                Assert.That(budget.CompletedTick, Is.EqualTo(4));
                Assert.That(budget.RoundTripSample, Is.EqualTo(2));
                Assert.That(budget.ReceivedSeconds, Is.EqualTo(committed.ReceivedSeconds));
                Assert.That(budget.SnapshotAgeSeconds.Value, Is.EqualTo(creationCostSeconds.Value).Within(1e-8));
                Assert.That(budget.RoundTripAgeSeconds.Value, Is.EqualTo(creationCostSeconds.Value).Within(1e-8));
                Assert.That(budget.RoundTripSeconds, Is.Zero);
                Assert.That(budget.EstimatedLeadTicks.Value, Is.EqualTo(Math.Floor(creationCostSeconds.Value / delta)));
                clock.NowSeconds += .01;
                fixture.Runtime.TickNetworkBattleCastUpdate();
                Assert.That(fixture.Runtime.NetworkPredictionInput.Value.Budget.Value.NowSeconds,
                    Is.EqualTo(budget.NowSeconds), "后续空采样不得覆盖原输入消费证据");
                Assert.That(fixture.Runtime.NetworkPredictionBudget.Value.NowSeconds, Is.EqualTo(clock.NowSeconds));
                session.MeasureRecovery = false;
                fixture.Runtime.TickNetworkBattleCastUpdate();
                Assert.That(fixture.Runtime.NetworkPredictionBudget.HasValue, Is.False);
                fixture.Runtime.RetireFailedNetworkBinding(session);
                Assert.That(fixture.Runtime.NetworkPredictionInput.HasValue, Is.False);
                Assert.That(fixture.Runtime.NetworkPredictionBudget.HasValue, Is.False);
                return;
            }
            if (zeroStepProbe)
            {
                var before = session.ClockTick;
                var previousWorld = session.PublishedWorld;
                fixture.Runtime.TickNetworkBattleCastUpdate();
                Assert.That(fixture.Runtime.NetworkPredictionClock.Value.Available, Is.True);
                Assert.That(fixture.Runtime.NetworkPredictionClock.Value.Steps, Is.Zero);
                Assert.That(session.ClockTick, Is.EqualTo(before));
                Assert.That(reads, Is.Zero, "零步数不得读取封存批次");
                Assert.That(sends, Is.Zero);
                Assert.That(session.HasInputBarrier, Is.False);
                Assert.That(session.PendingCount, Is.Zero);
                Assert.That(session.PublishedWorld, Is.SameAs(previousWorld));
                if (zeroStepPress)
                {
                    clock.NowSeconds += .1;
                    fixture.Runtime.TickNetworkBattleCastUpdate();
                    var consumed = fixture.Runtime.NetworkPredictionInput.Value;
                    Assert.That(consumed.AuthorityOnly, Is.False);
                    Assert.That(consumed.HadPrediction, Is.True);
                    Assert.That(consumed.CommandBarrier, Is.False);
                    Assert.That(consumed.Clock.Reason, Is.EqualTo(LocalStateSyncPredictionClock.PauseReason.None));
                    Assert.That(session.HasPrediction, Is.True);
                    Assert.That(session.HasInputBarrier, Is.False);
                    Assert.That(sends, Is.EqualTo(1));
                    Step(5);
                    fixture.Runtime.HandleSnapshot(Snapshot(4, 2));
                    Assert.That(session.TerminalThrough, Is.EqualTo(2));
                    Assert.That(session.PendingCount, Is.Zero);
                    Assert.That(session.HasPrediction, Is.True);
                }
                else Assert.That(session.PublishedWorld, Is.SameAs(previousWorld));
                fixture.Runtime.RetireFailedNetworkBinding(session);
                Assert.That(fixture.Runtime.NetworkPredictionRecovery.HasValue, Is.False);
            }
            if (clocked && !zeroStepProbe)
            {
                var before = session.ClockTick;
                fixture.Runtime.TickHostedBattleCast();
                Assert.That(session.ClockTick, Is.EqualTo(before), "正式绑定不能再随固定步推进");
                fixture.Runtime.TickNetworkBattleCastUpdate();
                Assert.That(session.ClockTick, Is.EqualTo(before + 5));
                Assert.That(reads, Is.EqualTo(1));
                Assert.That(sends, Is.EqualTo(1));
                var consumed = fixture.Runtime.NetworkPredictionInput;
                Assert.That(consumed.HasValue, Is.True);
                Assert.That(consumed.Value.Count, Is.EqualTo(1));
                Assert.That(consumed.Value.Sequence, Is.EqualTo(2));
                Assert.That(consumed.Value.AuthorityOnly, Is.False);
                Assert.That(consumed.Value.HadPrediction, Is.True);
                Assert.That(consumed.Value.CommandBarrier, Is.True);
                Assert.That(consumed.Value.Clock.Steps, Is.EqualTo(5));
                Assert.That(session.HasInputBarrier, Is.True);
                Assert.That(session.HasPrediction, Is.False);
                Assert.That(session.PendingCount, Is.EqualTo(1));
                clock.NowSeconds = 10.6;
                fixture.Runtime.TickNetworkBattleCastUpdate();
                Assert.That(fixture.Runtime.NetworkPredictionClock.Value.Reason,
                    Is.EqualTo(LocalStateSyncPredictionClock.PauseReason.SnapshotSilent));
                Assert.That(session.ClockTick, Is.EqualTo(before + 5));
                Assert.That(reads, Is.EqualTo(2), "暂停预测仍采样权威输入");
                Assert.That(sends, Is.EqualTo(1), "空采样和重演均不得二次发送");
                Step(5);
                fixture.Runtime.HandleSnapshot(Snapshot(4, 2));
                Assert.That(session.HasPrediction, Is.True, session.LastCandidateFailure?.ToString());
                Assert.That(session.PendingCount, Is.Zero);
                Assert.That(session.TerminalThrough, Is.EqualTo(2));
                Assert.That(sends, Is.EqualTo(1));
                if (mode == "valid")
                {
                    var authorityInputTick = session.ClockTick + 1;
                    for (var sequence = 3; sequence <= 59; sequence++)
                        Assert.That(session.RecordAuthorityInputs(in scope, authorityInputTick,
                            new[] { new LocalStateSyncTickCommand(authorityInputTick, sequence, scope.EntityVersion,
                                LocalStateSyncInputBarrier.UnsupportedCommand) }), Is.True);
                    fixture.Runtime.TickNetworkBattleCastUpdate();
                    Assert.That(reads, Is.EqualTo(2), "整批容量不足时不得先消费手势再失败");
                    Assert.That(sends, Is.EqualTo(1));
                    Assert.That(session.PendingCount, Is.EqualTo(57));
                    for (var tick = 6; tick <= authorityInputTick; tick++) Step(tick);
                    fixture.Runtime.HandleSnapshot(Snapshot(5, 59));
                    Assert.That(session.PendingCount, Is.Zero);
                    fixture.Runtime.TickNetworkBattleCastUpdate();
                    Assert.That(reads, Is.EqualTo(3), "合法权威终结释放空间后自动恢复采样");
                    Assert.That(sends, Is.EqualTo(1));
                    fixture.Runtime.RetireFailedNetworkBinding(session);
                    Assert.That(fixture.Runtime.HostedBattleCast, Is.Null);
                    Assert.That(fixture.Runtime.NetworkPredictionInput.HasValue, Is.False);
                    Assert.That(fixture.Runtime.NetworkPredictionRecovery.HasValue, Is.False);
                }
            }

            void VerifyInputGap()
            {
                var sequenceGap = routeMode == "input-sequence-gap";
                var oldSendCount = sequenceGap ? 0 : 1;
                var transport = fixture.Replication.Transport;
                var subscriptions = new List<Guid>();
                var commands = new List<WireSubmitScopedStateSyncInputReq>();
                gapOptions.OpRenewSession = 0;
                gapConnection.Respond = (op, bytes) =>
                {
                    if (op == gapOptions.OpPostAuthentication)
                    {
                        subscriptions.Add(WireRoomGatewayBinary.Deserialize<WireSubscribeScopedStateSyncReq>(bytes).InputGeneration);
                        return WireRoomGatewayBinary.Serialize(new AbilityKit.Protocol.Room.WireSubscribeStateSyncRes { Success = true }).ToArray();
                    }
                    if (op == gapOptions.OpRequestFullStateSync)
                        return WireRoomGatewayBinary.Serialize(new WireRequestFullStateSyncRes { Success = true, Accepted = true }).ToArray();
                    Assert.That(op, Is.EqualTo(gapOptions.OpSubmitInput));
                    commands.Add(WireRoomGatewayBinary.Deserialize<WireSubmitScopedStateSyncInputReq>(bytes));
                    if (routeMode == "input-timeout" && commands.Count == 1)
                        throw new TimeoutException("输入已发出，但没有收到入队回执。");
                    return WireRoomGatewayBinary.Serialize(new WireSubmitBattleInputRes
                    {
                        Success = commands.Count > oldSendCount,
                        Status = commands.Count > oldSendCount ? "admitted" : "RejectedByInputBuffer"
                    }).ToArray();
                };
                transport.Connect();
                Assert.That(transport.IsAuthenticated, Is.True);
                var options = new LocalStateSyncPredictionClock.Options(delta, 0, 1);
                fixture.Runtime.BindNetworkHudBattleInput(session, in options, transport,
                    "battle-1", "room-1", 3, InlineDispatcher.Instance);
                var old = session;
                var rebinds = 0;
                fixture.Runtime.SetNetworkHudRebind(next =>
                {
                    rebinds++;
                    session = fixture.Runtime.AttachLocalBattleCast(in next, delta, () => Build("gap-replacement"),
                        projectileMask: settings.Mask);
                    fixture.Runtime.BindHostedBattleCast(session, _ => default);
                    fixture.Runtime.BindNetworkSkillRecovery(session, settings.Fingerprint, 2, 3, 3);
                    fixture.Runtime.BindNetworkHudBattleInput(session, in options, transport,
                        "battle-1", "room-1", 3, InlineDispatcher.Instance);
                });
                var player = new PlayerId("1");
                var world = new WorldId("1");
                var command = new PlayerInputCommand(new FrameIndex(2), player, MobaOpCodes.Input.DebugResetCooldowns,
                    MobaGmInputCodec.SerializeResetCooldowns());
                var stale = fixture.Context.InputRuntime.StateSyncSubmission;
                if (sequenceGap)
                {
                    fixture.Runtime.ObserveNetworkPredictionRoundTrip(1, 0, clock.NowSeconds, clock.NowSeconds);
                    gapOptions.PrepareSubmitInput(new SubmitInputRequest(world, command));
                    fixture.Context.InputRuntime.SubmitSkillClick(2);
                    clock.NowSeconds += .1;
                    fixture.Runtime.TickNetworkBattleCastUpdate();
                    Assert.That(commands, Is.Empty, "序号分歧时整批技能不得发出。");
                }
                else stale(command, player, world);
                Assert.That(subscriptions, Has.Count.EqualTo(2));
                Assert.That(subscriptions[0], Is.EqualTo(inputGeneration));
                Assert.That(subscriptions[1], Is.Not.EqualTo(inputGeneration));
                Assert.That(old.HasPrediction, Is.False);
                Assert.That(stale(command, player, world), Is.False);
                Assert.That(fixture.Replication.PendingStateImport, Is.True);
                Step(2);
                fixture.Runtime.HandleSnapshot(Snapshot(2, 0));
                Assert.That(rebinds, Is.Zero, "旧代完整基线不能开放新代输入");
                inputGeneration = subscriptions[1];
                scope = new LocalStateSyncCastScope(scope.Generation, scope.WorldId, scope.Stream, inputGeneration,
                    scope.PlayerId, scope.ActorId, scope.EntityVersion);
                Step(3);
                fixture.Runtime.HandleSnapshot(Snapshot(3, 1));
                Assert.That(rebinds, Is.Zero, "尚未发送新输入，非零终结前缀不可接纳");
                Step(4);
                fixture.Runtime.HandleSnapshot(Snapshot(4, 0));
                Assert.That(rebinds, Is.EqualTo(1));
                Assert.That(session, Is.Not.SameAs(old));
                Assert.That(session.HasBaseline, Is.True, session.LastCandidateFailure?.ToString());
                Assert.That(session.LastInputSequence, Is.Zero);
                Assert.That(stale(command, player, world), Is.False);
                Assert.That(commands, Has.Count.EqualTo(oldSendCount), "不能重发旧代指令。");
                Assert.That(fixture.Context.InputRuntime.StateSyncSubmission(command, player, world), Is.True);
                Assert.That(commands, Has.Count.EqualTo(oldSendCount + 1));
                if (!sequenceGap) Assert.That(commands[0].InputGeneration, Is.EqualTo(subscriptions[0]));
                Assert.That(commands[oldSendCount].InputGeneration, Is.EqualTo(inputGeneration));
                Assert.That(commands[oldSendCount].Input.CommandSequence, Is.EqualTo(1ul));
                Step(5);
                fixture.Runtime.HandleSnapshot(Snapshot(5, 1));
                Assert.That(session.PendingCount, Is.Zero);
                Assert.That(session.TerminalThrough, Is.EqualTo(1));
                Assert.That(rebinds, Is.EqualTo(1));
                Assert.That(subscriptions, Has.Count.EqualTo(2));
            }

            void VerifyRepeatedHostedEntry()
            {
                var recovery = fixture.Runtime;
                var context = fixture.Context;
                var clockOptions = new LocalStateSyncPredictionClock.Options(delta, 0, 1);
                Action staleClose = null;
                Func<PlayerInputCommand, PlayerId, WorldId, bool> staleSubmit = null;
                var player = new PlayerId("1");
                var world = new WorldId("1");
                var oldMove = BattleInputCommandFactory.CreateMove(1, player, 1, 0);
                for (var round = 0; round < 4; round++)
                {
                    var connection = new StubConnection();
                    connection.Open("127.0.0.1", 1);
                    inputGeneration = Guid.NewGuid();
                    var options = new NetworkBattleConfig().WithGateway("127.0.0.1", 1)
                        .WithSession("repeat-test", "battle-1", "room-1").WithInjectedConnection(() => connection)
                        .UseRoomGatewayProtocol("battle-1", "room-1")
                        .UseRoomGatewayStateSyncInput("battle-1", value => uint.Parse(value.Value), value => ulong.Parse(value.Value))
                        .UseFixedBaselineStateSyncSubscription()
                        .UseScopedStateSyncInput(1, 1, inputGeneration, receivesMovementProof: false, receivesSkillRecovery: true).Build();
                    using var transport = new NetworkTransport(options);
                    var packets = new List<(uint Op, byte[] Payload)>();
                    connection.Respond = (op, bytes) =>
                    {
                        packets.Add((op, bytes));
                        return op == MobaStateSyncInputBatchCodec.OpCode
                            ? WireRoomGatewayBinary.Serialize(new MobaStateSyncInputBatchResponse { Admitted = true, Status = "admitted" }).ToArray()
                            : WireRoomGatewayBinary.Serialize(new WireSubmitBattleInputRes { Success = true, Status = "admitted" }).ToArray();
                    };
                    recovery.AttachStateSyncTransport(transport, 1, null, context, in plan, delta, _ => { }, () => { });
                    try
                    {
                        Assert.That(context.CanSubmitGameplayInput, Is.False);
                        scope = new LocalStateSyncCastScope(recovery.LocalReplayGeneration, 1, Guid.NewGuid(), inputGeneration,
                            1, actorId, actors.GetEntityVersion(actorId));
                        var hosted = recovery.AttachLocalBattleCast(in scope, delta, () => Build("repeat-candidate"),
                            movementEnabled: true, projectileMask: settings.Mask);
                        recovery.BindHostedBattleCast(hosted, _ => default);
                        recovery.BindNetworkSkillRecovery(hosted, settings.Fingerprint, 2, 3, 4);
                        recovery.BindNetworkHudBattleInput(hosted, in clockOptions, transport,
                            "battle-1", "room-1", 4, InlineDispatcher.Instance);
                        recovery.ObserveNetworkPredictionRoundTrip(1, 0, clock.NowSeconds, clock.NowSeconds);
                        var firstTick = 1 + round * 5;
                        Step(firstTick);
                        recovery.HandleSnapshot(Snapshot(1, 0));
                        staleClose?.Invoke();
                        if (staleSubmit != null) Assert.That(staleSubmit(oldMove, player, world), Is.False);
                        Assert.That(context.CanSubmitGameplayInput, Is.True);
                        Assert.That(context.InputRuntime.UsesHostedStateSyncHud, Is.True);
                        recovery.TickNetworkBattleCastUpdate();
                        Assert.That(hosted.HasPrediction, Is.True, $"round={round}, failure={hosted.LastRecoveryFailure}");
                        Assert.That(packets, Is.Empty);
                        context.BeginHudMove();
                        context.SetHudMove(1, 0);
                        context.SubmitHudSkillClick(2);
                        clock.NowSeconds += .1;
                        recovery.TickNetworkBattleCastUpdate();
                        Assert.That(packets.Count, Is.EqualTo(1), $"round={round}");
                        Assert.That(packets[0].Op, Is.EqualTo(MobaStateSyncInputBatchCodec.OpCode));
                        var batch = MobaStateSyncInputBatchCodec.Decode(packets[0].Payload);
                        Assert.That(batch.InputGeneration, Is.EqualTo(inputGeneration));
                        Assert.That(batch.Commands.Select(command => command.Sequence), Is.EqualTo(new long[] { 1, 2 }));
                        Assert.That(batch.Commands[0].InputOpCode, Is.EqualTo(MobaOpCodes.Input.Move));
                        Assert.That(batch.Commands[1].InputOpCode, Is.EqualTo(MobaOpCodes.Input.SkillInput));
                        Assert.That(SkillInputCodec.Deserialize(batch.Commands[1].Payload).Slot, Is.EqualTo(2));
                        for (var offset = 1; offset <= 4; offset++) Step(firstTick + offset);
                        recovery.HandleSnapshot(Snapshot(2, 2));
                        Assert.That(hosted.TerminalThrough, Is.EqualTo(2));
                        Assert.That(hosted.PendingCount, Is.Zero);
                        staleSubmit = context.InputRuntime.StateSyncSubmission;
                        staleClose = (Action)typeof(BattleReplicationRuntime).GetField("_connectionClosed",
                            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(fixture.Replication);
                        Assert.That(staleSubmit, Is.Not.Null);
                        Assert.That(staleClose, Is.Not.Null);
                        context.SubmitHudSkillClick(3);
                        recovery.TickNetworkBattleCastUpdate();
                        Assert.That(packets.Count, Is.EqualTo(1));
                    }
                    finally
                    {
                        recovery.StopAsync().GetAwaiter().GetResult();
                    }
                    Assert.That(context.InputRuntime.StateSyncSubmission, Is.Null);
                    Assert.That(context.InputRuntime.UsesHostedStateSyncHud, Is.False);
                    Assert.That(recovery.HostedBattleCast, Is.Null);
                    Assert.That(recovery.NetworkPredictionClock, Is.Null);
                }
            }

            void VerifyNetworkRoute()
            {
                var connection = new StubConnection();
                connection.Open("127.0.0.1", 1);
                var options = new NetworkBattleConfig().WithGateway("127.0.0.1", 1)
                    .WithSession("route-test", "battle-1", "room-1")
                    .WithInjectedConnection(() => connection).UseRoomGatewayProtocol("battle-1", "room-1")
                    .UseRoomGatewayStateSyncInput("battle-1", value => uint.Parse(value.Value), value => ulong.Parse(value.Value))
                    .UseFixedBaselineStateSyncSubscription()
                    .UseScopedStateSyncInput(scope.WorldId, checked((uint)scope.PlayerId), scope.InputGeneration,
                        receivesMovementProof: false, receivesSkillRecovery: true).Build();
                using var transport = new NetworkTransport(options);
                var player = new PlayerId(scope.PlayerId.ToString());
                var world = new WorldId(scope.WorldId.ToString());
                var gm = new PlayerInputCommand(new FrameIndex(999), player, MobaOpCodes.Input.DebugResetCooldowns,
                    MobaGmInputCodec.SerializeResetCooldowns());
                /* 原分配器先走过已被权威终结的序号 1；路由不得建立另一个分配器。 */
                options.PrepareSubmitInput(new SubmitInputRequest(world, gm));
                var prepared = options.PrepareSubmitInput;
                var serialized = options.SerializeSubmitInput;
                var current = true;
                var failures = new List<Exception>();
                options.PrepareSubmitInput = value =>
                {
                    var result = prepared(value);
                    if (routeMode == "retired-prepare") current = false;
                    return result;
                };
                options.SerializeSubmitInput = value =>
                {
                    if (routeMode == "serialize-failure") throw new InvalidOperationException("injected-route-serialization");
                    var bytes = serialized(value);
                    if (routeMode == "retired-serialize") current = false;
                    return bytes;
                };
                var sent = new List<(uint OpCode, byte[] Payload)>();
                connection.Respond = (op, bytes) =>
                {
                    sent.Add((op, bytes));
                    if (op == AbilityKit.Protocol.Moba.GatewayTimeSync.OpCodes.TimeSync)
                    {
                        var request = AbilityKit.Protocol.Moba.GatewayTimeSync.WireTimeSyncBinary
                            .DeserializeTimeSyncReq(new ArraySegment<byte>(bytes));
                        return AbilityKit.Protocol.Moba.GatewayTimeSync.WireTimeSyncBinary.Serialize(
                            new AbilityKit.Protocol.Moba.GatewayTimeSync.WireTimeSyncRes(request.ClientSendTicks, 456, 1000)).ToArray();
                    }
                    return op == MobaStateSyncInputBatchCodec.OpCode
                        ? WireRoomGatewayBinary.Serialize(new MobaStateSyncInputBatchResponse { Admitted = true, Status = "admitted" }).ToArray()
                        : WireRoomGatewayBinary.Serialize(new WireSubmitBattleInputRes { Success = true, Status = "admitted" }).ToArray();
                };
                if (routeMode == "hosted-binding")
                {
                    var clockOptions = new LocalStateSyncPredictionClock.Options(delta, 0, 1);
                    fixture.Runtime.BindNetworkHudBattleInput(session, in clockOptions, transport,
                        "battle-1", "room-1", 4, InlineDispatcher.Instance);
                    var inputRuntime = fixture.Context.InputRuntime;
                    var submission = inputRuntime.StateSyncSubmission;
                    Assert.That(inputRuntime.UsesHostedStateSyncHud, Is.True);
                    Assert.That(submission, Is.Not.Null);
                    Assert.That(submission(gm, player, world), Is.True, "等待新时钟锚点时 GM 仍走原权威入口");
                    Assert.That(session.HasInputBarrier, Is.True);
                    Assert.That(sent.Count, Is.EqualTo(1));
                    var clockClient = new AuthoritativeStateRecoveryRuntime.StateSyncBattleClockClient(transport);
                    var sample = clockClient.TimeSyncAsync(AbilityKit.Protocol.Moba.GatewayTimeSync.OpCodes.TimeSync, 123).GetAwaiter().GetResult();
                    Assert.That(sample.ClientSendTicks, Is.EqualTo(123));
                    Assert.That(sample.ServerNowTicks, Is.EqualTo(456));
                    Assert.That(sample.ServerTickFrequency, Is.EqualTo(1000));
                    Assert.That(sent.Count, Is.EqualTo(2), "RTT 必须走已有传输，不复用或消费玩法输入序号");
                    Assert.That(session.LastInputSequence, Is.EqualTo(2));
                    fixture.Runtime.RetireFailedNetworkBinding(session);
                    Assert.That(inputRuntime.StateSyncSubmission, Is.Null);
                    Assert.That(inputRuntime.UsesHostedStateSyncHud, Is.False);
                    Assert.That(submission(gm, player, world), Is.False, "迟到的旧绑定提交不能污染新生命周期");
                    Assert.That(sent.Count, Is.EqualTo(2));
                    return;
                }
                var route = new StateSyncNetworkBattleInput(fixture.Context, transport, session, "battle-1", "room-1",
                    routeMode == "hud-v3" ? 3 : 4, 2, 3, () => current, InlineDispatcher.Instance, failures.Add);
                if (routeMode.StartsWith("staged-", StringComparison.Ordinal))
                {
                    VerifyStagedRoute();
                    return;
                }
                if (routeMode.StartsWith("hud-", StringComparison.Ordinal))
                {
                    fixture.Context.InputRuntime.SubmitSkillClick(2);
                    route.Capture(true);
                    var tick = session.ClockTick + 1;
                    var commands = route.Read(tick, session.LastInputSequence);
                    Assert.That(commands.Count, Is.EqualTo(1));
                    Assert.That(LocalStateSyncTickInputs.TrySeal(in scope, tick, commands, session.LastInputSequence,
                        false, out var batch), Is.True);
                    Assert.That(session.AdvanceBatch(in scope, tick, batch), Is.True);
                    Assert.Throws<InvalidOperationException>(() => route.Read(tick, session.LastInputSequence));
                    route.Send(batch);
                    Assert.Throws<InvalidOperationException>(() => route.Send(batch));
                    Assert.That(sent.Count, Is.EqualTo(1));
                    SkillInputEvent press;
                    if (routeMode == "hud-v4")
                    {
                        Assert.That(sent[0].OpCode, Is.EqualTo((uint)MobaStateSyncInputBatchCodec.OpCode));
                        var wire = MobaStateSyncInputBatchCodec.Decode(sent[0].Payload);
                        Assert.That(wire.RequestedTick, Is.EqualTo(tick));
                        Assert.That(wire.InputGeneration, Is.EqualTo(scope.InputGeneration));
                        Assert.That(wire.Commands.Single().Sequence, Is.EqualTo(2));
                        press = SkillInputCodec.Deserialize(wire.Commands.Single().Payload);
                    }
                    else
                    {
                        var wire = WireRoomGatewayBinary.Deserialize<WireSubmitScopedStateSyncInputReq>(sent[0].Payload);
                        Assert.That(wire.Input.Frame, Is.EqualTo(tick));
                        Assert.That(wire.Input.CommandSequence, Is.EqualTo(2));
                        press = SkillInputCodec.Deserialize(wire.Input.Payload);
                    }
                    Assert.That(press.TargetFrame, Is.EqualTo(tick));
                    Assert.That(press.InputSequence, Is.EqualTo(2));
                    Assert.That(press.EntityVersion, Is.EqualTo(scope.EntityVersion));
                    Assert.That(session.HasInputBarrier, Is.False);
                }
                else if (routeMode == "wrong-player")
                {
                    gm = new PlayerInputCommand(gm.Frame, new PlayerId("999"), gm.OpCode, gm.Payload);
                    Assert.That(route.SubmitAuthority(gm, player, world), Is.False);
                    Assert.That(session.PendingCount, Is.Zero);
                    Assert.That(sent, Is.Empty);
                }
                else
                {
                    var tick = session.ClockTick + 1;
                    Assert.That(route.SubmitAuthority(gm, player, world), Is.EqualTo(routeMode == "authority"));
                    Assert.That(session.HasInputBarrier, Is.True);
                    Assert.That(session.PendingCount, Is.EqualTo(1));
                    Assert.That(session.LastInputSequence, Is.EqualTo(2));
                    Assert.That(sent.Count, Is.EqualTo(routeMode == "authority" ? 1 : 0));
                    if (sent.Count > 0)
                    {
                        var wire = WireRoomGatewayBinary.Deserialize<WireSubmitScopedStateSyncInputReq>(sent[0].Payload);
                        Assert.That(wire.Input.Frame, Is.EqualTo(tick));
                        Assert.That(wire.Input.CommandSequence, Is.EqualTo(2));
                        Assert.That(wire.Input.InputOpCode, Is.EqualTo(MobaOpCodes.Input.DebugResetCooldowns));
                    }
                }
                Assert.That(failures.Count, Is.EqualTo(routeMode == "serialize-failure" ? 1 : 0));
                current = false;

                void VerifyStagedRoute()
                {
                    void Click(int slot)
                    {
                        fixture.Context.InputRuntime.SubmitSkillClick(slot);
                        route.Capture(true);
                    }
                    List<(long Sequence, int Op, byte[] Payload)> Wire()
                    {
                        var result = new List<(long, int, byte[])>();
                        foreach (var packet in sent)
                        {
                            if (packet.OpCode == MobaStateSyncInputBatchCodec.OpCode)
                                result.AddRange(MobaStateSyncInputBatchCodec.Decode(packet.Payload).Commands
                                    .Select(c => (c.Sequence, c.InputOpCode, c.Payload)));
                            else
                            {
                                var input = WireRoomGatewayBinary.Deserialize<WireSubmitScopedStateSyncInputReq>(packet.Payload).Input;
                                result.Add((checked((long)input.CommandSequence), input.InputOpCode, input.Payload));
                            }
                        }
                        return result;
                    }
                    if (routeMode == "staged-host")
                    {
                        var clockOptions = new LocalStateSyncPredictionClock.Options(delta, 0, 1);
                        fixture.Runtime.BindNetworkBattleInput(session, in clockOptions, route.Read, route.Send, route.Capture);
                        fixture.Runtime.ObserveNetworkPredictionRoundTrip(1, 0, 10, 10);
                        Step(5);
                        fixture.Runtime.HandleSnapshot(Snapshot(4, 1));
                        for (var i = 0; i < 3; i++)
                        {
                            fixture.Context.InputRuntime.SubmitSkillClick(i % 2 + 2);
                            fixture.Runtime.TickNetworkBattleCastUpdate();
                        }
                        Assert.That(route.StagedCount, Is.EqualTo(3));
                        Assert.That(session.PendingCount, Is.Zero);
                        Assert.That(session.LastInputSequence, Is.EqualTo(1));
                        Assert.That(session.HasPrediction, Is.True);
                        Assert.That(sent, Is.Empty);
                        clock.NowSeconds += .1;
                        fixture.Runtime.TickNetworkBattleCastUpdate();
                        Assert.That(Wire().Select(c => c.Sequence), Is.EqualTo(new long[] { 2, 3, 4 }));
                        Assert.That(route.StagedCount, Is.Zero);
                        Assert.That(fixture.Runtime.NetworkPredictionInput.Value.AuthorityOnly, Is.False);
                        var sendCount = sent.Count;
                        Step(6);
                        fixture.Runtime.HandleSnapshot(Snapshot(5, 1));
                        Assert.That(sent.Count, Is.EqualTo(sendCount), "恢复重演不能再次采样或发送");
                        Assert.That(route.StagedCount, Is.Zero);
                        return;
                    }
                    if (hostedFallback)
                    {
                        var clockOptions = new LocalStateSyncPredictionClock.Options(delta, 0, .1);
                        fixture.Runtime.BindNetworkHudBattleInput(session, in clockOptions, transport,
                            "battle-1", "room-1", 4, InlineDispatcher.Instance);
                        fixture.Runtime.ObserveNetworkPredictionRoundTrip(1, 0, 10, 10);
                        var before = candidateCreations;
                        Step(5);
                        fixture.Runtime.HandleSnapshot(Snapshot(4, 1));
                        Assert.That(session.AuthorityRevision, Is.EqualTo(4));
                        Step(6);
                        fixture.Runtime.HandleSnapshot(Snapshot(5, 1));
                        Assert.That(session.DeferredRevision, Is.EqualTo(5));
                        Assert.That(candidateCreations, Is.EqualTo(before));
                        fixture.Runtime.TickNetworkBattleCastUpdate();
                        Assert.That(candidateCreations, Is.EqualTo(before + 1));
                        Assert.That(session.PublishedRevision, Is.EqualTo(5));
                        var paused = routeMode == "staged-prediction-off";
                        if (paused) fixture.Runtime.SetNetworkPredictionPaused(true);
                        clock.NowSeconds += paused ? .1 : .4;
                        fixture.Context.InputRuntime.BeginMove();
                        fixture.Context.InputRuntime.SetMove(1, 0);
                        fixture.Context.InputRuntime.SubmitSkillClick(2);
                        fixture.Runtime.TickNetworkBattleCastUpdate();
                        var issued = Wire();
                        Assert.That(issued.Select(command => command.Sequence), Is.EqualTo(new long[] { 2, 3 }));
                        Assert.That(issued[0].Op, Is.EqualTo(MobaOpCodes.Input.Move));
                        Assert.That(SkillInputCodec.Deserialize(issued[1].Payload).Phase, Is.EqualTo(SkillInputPhase.Press));
                        Assert.That(fixture.Runtime.NetworkPredictionInput.Value.AuthorityOnly, Is.True);
                        Assert.That(session.HasPrediction, Is.False);
                        if (!paused) Assert.That(fixture.Runtime.NetworkPredictionClock.Value.Reason,
                            Is.EqualTo(LocalStateSyncPredictionClock.PauseReason.RoundTripExpired));
                        fixture.Context.InputRuntime.SetMove(0, 0);
                        fixture.Runtime.TickNetworkBattleCastUpdate();
                        Assert.That(Wire().Last().Op, Is.EqualTo(MobaOpCodes.Input.Move));
                        fixture.Runtime.SetNetworkPredictionPaused(false);
                        fixture.Runtime.ObserveNetworkPredictionRoundTrip(2, 0, clock.NowSeconds, clock.NowSeconds);
                        Step(7);
                        Step(8);
                        fixture.Runtime.HandleSnapshot(Snapshot(6, session.LastInputSequence));
                        Assert.That(session.PendingCount, Is.Zero);
                        fixture.Runtime.TickNetworkBattleCastUpdate();
                        Assert.That(session.PublishedRevision, Is.EqualTo(6));
                        Assert.That(Wire().Count(command => command.Op != MobaOpCodes.Input.Move), Is.EqualTo(1));
                        return;
                    }
                    if (routeMode == "staged-motion" || routeMode == "staged-paused")
                    {
                        var clockOptions = new LocalStateSyncPredictionClock.Options(delta, 0, 1);
                        fixture.Runtime.BindNetworkBattleInput(session, in clockOptions, route.Read, route.Send, route.Capture);
                        fixture.Runtime.ObserveNetworkPredictionRoundTrip(1, 0, 10, 10);
                        Step(5);
                        fixture.Runtime.HandleSnapshot(Snapshot(4, 1));
                        fixture.Context.InputRuntime.BeginMove();
                        fixture.Context.InputRuntime.SetMove(1, 0);
                        fixture.Context.InputRuntime.SubmitSkillClick(2);
                        fixture.Runtime.TickNetworkBattleCastUpdate();
                        fixture.Context.InputRuntime.SetMove(0, -1);
                        fixture.Runtime.TickNetworkBattleCastUpdate();
                        Assert.That(sent, Is.Empty);
                        Assert.That(session.LastInputSequence, Is.EqualTo(1));
                        clock.NowSeconds += routeMovement ? .1 : .6;
                        fixture.Runtime.TickNetworkBattleCastUpdate();
                        var motionWire = Wire();
                        Assert.That(motionWire.Count, Is.EqualTo(routeMovement ? 2 : 1));
                        Assert.That(route.StagedCount, Is.Zero);
                        Assert.That(fixture.Runtime.NetworkPredictionInput.Value.AuthorityOnly, Is.EqualTo(!routeMovement));
                        if (!routeMovement)
                        {
                            Assert.That(session.HasInputBarrier, Is.True);
                            Assert.That(session.HasPrediction, Is.False);
                            return;
                        }
                        Assert.That(motionWire[0].Op, Is.EqualTo(MobaOpCodes.Input.Move));
                        MobaMoveCodec.Deserialize(motionWire[0].Payload, out var x, out var z);
                        Assert.That(x, Is.Zero);
                        Assert.That(z, Is.EqualTo(-1));
                        Assert.That(SkillInputCodec.Deserialize(motionWire[1].Payload).Phase, Is.EqualTo(SkillInputPhase.Press));
                        fixture.Context.InputRuntime.SetMove(0, 0);
                        clock.NowSeconds += .1;
                        fixture.Runtime.TickNetworkBattleCastUpdate();
                        var stop = Wire().Last();
                        Assert.That(stop.Op, Is.EqualTo(MobaOpCodes.Input.Move));
                        MobaMoveCodec.Deserialize(stop.Payload, out x, out z);
                        Assert.That(x, Is.Zero);
                        Assert.That(z, Is.Zero);
                        return;
                    }
                    if (routeMode == "staged-unavailable")
                    {
                        Click(2);
                        fixture.Context.InputRuntime.SubmitSkillClick(3);
                        route.Capture(false);
                        Assert.That(route.StagedCount, Is.EqualTo(1));
                        Assert.That(route.LastRejection, Is.EqualTo("InputUnavailable"));
                        Assert.That(route.SubmitAuthority(gm, player, world), Is.True);
                        Assert.That(Wire().Count, Is.EqualTo(2));
                        return;
                    }
                    if (routeMode == "staged-retire")
                    {
                        Click(2);
                        route.Retire();
                        Assert.That(route.StagedCount, Is.Zero);
                        fixture.Context.InputRuntime.SubmitSkillClick(3);
                        route.Capture(true);
                        Assert.That(route.StagedCount, Is.Zero);
                        Assert.That(route.SubmitAuthority(gm, player, world), Is.False);
                        Assert.That(sent, Is.Empty);
                        Assert.That(session.LastInputSequence, Is.EqualTo(1));
                        return;
                    }
                    if (routeMode == "staged-aim")
                    {
                        fixture.Context.InputRuntime.SubmitSkillAim(2, 3, 4);
                        route.Capture(true);
                        fixture.Context.InputRuntime.SubmitSkillAim(3, -8, 0);
                        Assert.That(route.SubmitAuthority(gm, player, world), Is.True);
                        var aim = SkillInputCodec.Deserialize(Wire()[0].Payload);
                        Assert.That(aim.Slot, Is.EqualTo(2));
                        Assert.That(aim.Phase, Is.EqualTo(SkillInputPhase.Release));
                        Assert.That(aim.AimDir.X, Is.EqualTo(.6f).Within(.0001));
                        Assert.That(aim.AimDir.Z, Is.EqualTo(.8f).Within(.0001));
                        return;
                    }
                    if (routeMode == "staged-sequence-gap")
                    {
                        var clockOptions = new LocalStateSyncPredictionClock.Options(delta, 0, 1);
                        fixture.Runtime.BindNetworkBattleInput(session, in clockOptions, route.Read, route.Send, route.Capture);
                        fixture.Runtime.ObserveNetworkPredictionRoundTrip(1, 0, 10, 10);
                        Step(5);
                        fixture.Runtime.HandleSnapshot(Snapshot(4, 1));
                        options.PrepareSubmitInput(new SubmitInputRequest(world, gm));
                        fixture.Context.InputRuntime.SubmitSkillClick(2);
                        clock.NowSeconds += .1;
                        fixture.Runtime.TickNetworkBattleCastUpdate();
                        Assert.That(failures.Count, Is.EqualTo(1));
                        Assert.That(failures[0], Is.TypeOf<StateSyncNetworkBattleInput.InputGapException>());
                        Assert.That(sent, Is.Empty);
                        Assert.That(route.SubmitAuthority(gm, player, world), Is.False);
                        Assert.That(sent, Is.Empty);
                        return;
                    }
                    if (routeMode == "staged-partial-prepare")
                    {
                        for (var i = 0; i < 16; i++) Click(i % 2 + 2);
                        var prepareCount = 0;
                        options.PrepareSubmitInput = request =>
                        {
                            if (++prepareCount == 8) throw new InvalidOperationException("injected-second-batch-prepare");
                            return prepared(request);
                        };
                        Assert.That(route.SubmitAuthority(gm, player, world), Is.False);
                        Assert.That(sent.Count, Is.EqualTo(1));
                        Assert.That(session.PendingCount, Is.EqualTo(14));
                        Assert.That(session.LastInputSequence, Is.EqualTo(15));
                        Assert.That(route.StagedCount, Is.EqualTo(2));
                        Assert.That(failures.Count, Is.EqualTo(1));
                        Assert.That(route.SubmitAuthority(gm, player, world), Is.False);
                        Assert.That(sent.Count, Is.EqualTo(1), "第二批失败后不得继续发送尾部手势或新 GM");
                        return;
                    }
                    var count = routeMode == "staged-full" ? 17 : routeMode == "staged-fifo" ? 16 : 3;
                    for (var i = 0; i < count; i++) Click(i % 2 + 2);
                    Assert.That(route.StagedCount, Is.EqualTo(Math.Min(count, 16)));
                    Assert.That(session.LastInputSequence, Is.EqualTo(1));
                    Assert.That(sent, Is.Empty);
                    if (routeMode == "staged-full")
                    {
                        Assert.That(route.LastRejection, Is.EqualTo("InputBufferFull"));
                        Assert.That(route.RejectedCount, Is.EqualTo(1));
                    }
                    if (routeMode == "staged-capacity")
                    {
                        var tick = session.ClockTick + 1;
                        for (var seq = 2; seq <= 62; seq++)
                            Assert.That(session.RecordAuthorityInputs(in scope, tick, new[] {
                                new LocalStateSyncTickCommand(tick, seq, scope.EntityVersion,
                                    LocalStateSyncInputBarrier.UnsupportedCommand) }), Is.True);
                        Assert.That(route.Read(tick, 62), Is.Empty);
                        Assert.That(route.SubmitAuthority(gm, player, world), Is.False);
                        Assert.That(route.StagedCount, Is.EqualTo(3));
                        Assert.That(session.LastInputSequence, Is.EqualTo(62));
                        Assert.That(sent, Is.Empty);
                        Step(5);
                        fixture.Runtime.HandleSnapshot(Snapshot(4, 62));
                        Assert.That(session.PendingCount, Is.Zero);
                        /* 测试预填的是原账本，传输分配器也模拟已经经过这些序号。 */
                        for (var seq = 2; seq <= 62; seq++) prepared(new SubmitInputRequest(world, gm));
                        Assert.That(route.SubmitAuthority(gm, player, world), Is.True);
                        Assert.That(Wire().Select(c => c.Sequence), Is.EqualTo(new long[] { 63, 64, 65, 66 }));
                        return;
                    }
                    if (routeMode == "staged-release" || routeMode == "staged-cancel")
                    {
                        var phase = routeMode == "staged-release" ? SkillInputPhase.Release : SkillInputPhase.Cancel;
                        var skill = new SkillInputEvent(2, phase);
                        gm = new PlayerInputCommand(gm.Frame, player, MobaOpCodes.Input.SkillInput, SkillInputCodec.Serialize(in skill));
                    }
                    if (routeMode == "staged-failure")
                        options.SerializeSubmitInput = _ => throw new InvalidOperationException("staged-direct-failure");
                    Assert.That(route.SubmitAuthority(gm, player, world), Is.EqualTo(routeMode != "staged-failure"));
                    var wire = Wire();
                    var accepted = Math.Min(count, 16);
                    Assert.That(wire.Count, Is.EqualTo(routeMode == "staged-failure" ? accepted : accepted + 1));
                    Assert.That(wire.Select(c => c.Sequence), Is.EqualTo(Enumerable.Range(2, wire.Count).Select(i => (long)i)));
                    for (var i = 0; i < accepted; i++)
                    {
                        var press = SkillInputCodec.Deserialize(wire[i].Payload);
                        Assert.That(press.Slot, Is.EqualTo(i % 2 + 2));
                        Assert.That(press.Phase, Is.EqualTo(SkillInputPhase.Press));
                    }
                    if (routeMode == "staged-release" || routeMode == "staged-cancel")
                        Assert.That(SkillInputCodec.Deserialize(wire.Last().Payload).Phase,
                            Is.EqualTo(routeMode == "staged-release" ? SkillInputPhase.Release : SkillInputPhase.Cancel));
                    Assert.That(route.StagedCount, Is.Zero);
                    Assert.That(session.PendingCount, Is.EqualTo(accepted + 1));
                    Assert.That(session.HasInputBarrier, Is.True);
                    Assert.That(failures.Count, Is.EqualTo(routeMode == "staged-failure" ? 1 : 0));
                }
            }

            void Step(int tick, SkillInputEvent? command = null)
            {
                ((FrameTime)Resolve<IFrameTime>(source)).StepTo(new FrameIndex(tick), delta);
                if (command is { } press)
                {
                    var identity = executionRecipe > 0
                        ? new MobaSummonInputIdentity(actorId, scope.EntityVersion, press.InputSequence, tick)
                        : default;
                    Assert.That(Resolve<SkillCastCoordinator>(source).TryHandleInputResult(actorId, in press, 0, in identity).Success, Is.True);
                }
                source.Tick(delta);
            }

            GatewayStateSyncSnapshot Snapshot(long revision, long terminal, string fault = "valid")
            {
                var tick = Resolve<IFrameTime>(source).Frame.Value;
                var rows = CaptureLocalActors(Resolve<IActorProjectionProducer>(source));
                var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                var cut = executionRecipe > 0
                    ? LocalStateSyncBattleRosterCut.CaptureFiniteExecution(source, in stamp, rows, settings.Mask, routeMovement)
                    : motion
                    ? LocalStateSyncBattleRosterCut.CaptureFiniteMotion(source, in stamp, rows, settings.Mask, networkProjection: true)
                    : LocalStateSyncBattleRosterCut.CaptureWithFlight(source, in stamp, rows, settings.Mask, networkProjection: true);
                /* 正式网络预测要求同次 Character HFSM；故障注入也保留 v5 信封。 */
                var section = cut.WriteCharacterNetwork(
                    fault == "wrong-fingerprint" ? "different-configuration" : settings.Fingerprint,
                    routeMovement ? 4 : executionRecipe > 0 ? 3 : motion ? 2 : 1);
                var proof = new GatewayStateSyncSkillRecovery(fault == "wrong-input-generation" ? Guid.NewGuid() : inputGeneration,
                    1, 1, scope.Stream, revision, 0, tick, terminal, actorId, scope.EntityVersion, section);
                if (fault == "wrong-model")
                    rows = rows.Select(row => (motion || executionRecipe > 0 ? row.Kind != (int)SpawnEntityKind.Character : row.Kind != (int)SpawnEntityKind.Projectile) ? row :
                        new GatewayStateSyncActorSnapshot(row.ActorId, row.X, row.Y, row.Z, row.Rotation, 0, 0,
                            row.Hp, row.HpMax, row.TeamId, row.Kind, row.Code + 1, row.OwnerNetId)).ToArray();
                if (fault == "wrong-revision")
                    proof = new GatewayStateSyncSkillRecovery(inputGeneration, 1, 1, scope.Stream, revision + 1, 0,
                        tick, terminal, actorId, scope.EntityVersion, proof.CopySection());
                var baseline = MobaStateSyncPlayerBaselineCapture.Capture(source.Services, 1, 1, Array.Empty<byte>());
                byte[] cueBaseline = null;
                if (presentationProbe && Resolve<MobaPresentationCueSnapshotService>(source).TryCaptureStateSyncBaseline(new FrameIndex(tick), out var cueSnapshot))
                    cueBaseline = cueSnapshot.Payload;
                return new GatewayStateSyncSnapshot(1, tick, 0, true, rows, 1, eventEpoch: "epoch-1", usesFixedBaseline: true,
                    stateStreamGeneration: scope.Stream, snapshotId: revision, playerSkillBaseline: baseline,
                    skillRecovery: fault == "missing-section" ? null : proof, presentationCueBaseline: cueBaseline);
            }

            EntitasWorld Build(string name)
            {
                var config = LocalTypedWorldInstaller.LoadConfig();
                Assert.That(MobaResolvedHeroLoadoutResolver.TryResolve(config, 3003, out var local, out var localError), Is.True, localError);
                Assert.That(MobaResolvedHeroLoadoutResolver.TryResolve(config, 1001, out var remote, out var remoteError), Is.True, remoteError);
                var loadouts = new[] {
                    new MobaPlayerLoadout(new PlayerId("1"), 1, 3003, 3003, 1, local.BasicAttackSkillId, local.ActiveSkillIds, 1,
                        hasSpawnPosition: 1, spawnX: 100, spawnZ: 100, enableBrainOnSpawn: false),
                    new MobaPlayerLoadout(new PlayerId("2"), 2, 1001, 1001, 1, remote.BasicAttackSkillId, remote.ActiveSkillIds, 2,
                        hasSpawnPosition: 1, spawnX: 100, spawnZ: 106, enableBrainOnSpawn: false) };
                var launch = new MobaBattleLaunchSpec("network-section", "network-section", name, MobaBattleWorldBlueprint.Type,
                    name, loadouts[0].PlayerId, 1, 1, 0, 0, 0, 123, 30, 0, MobaBattleLaunchMode.RoomFlow,
                    MobaBattleLaunchSyncMode.StateSync, MobaBattleLaunchAuthorityMode.ClientPrediction, loadouts);
                var init = launch.ToWorldInitData(MobaWorldBootstrapModule.InitOpCode);
                var worldPlan = BattleStartPlanBuilder.ForWorld(name, MobaBattleWorldBlueprint.Type, name, "1", 30, 0)
                    .WithHostMode(BattleHostMode.Local).WithSync(BattleSyncMode.SnapshotAuthority, BattleViewEventSourceMode.SnapshotOnly)
                    .WithLaunchSpec(launch).WithCreateWorld(init.OpCode, init.Payload).Build();
                var options = SessionMobaWorldBootstrapFactory.CreateWorldOptions(worldPlan, new WorldId(name));
                if (executionRecipe > 0) options.Modules.Add(new AbilityKit.Game.Battle.Testing.MobaFiniteExecutionScenarioRecipe(
                    executionRecipe != 2, executionRecipe != 1, executionRecipe == 4));
                else if (motion) options.Modules.Add(new AbilityKit.Game.Battle.Testing.MobaFiniteMotionScenarioRecipe());
                else options.Modules.Add(new AbilityKit.Game.Battle.Testing.MobaStraightFlightScenarioRecipe());
                new MobaBattleWorldBlueprint().Configure(options);
                var world = new EntitasWorld(options);
                try { world.Initialize(); return world; }
                catch { world.Dispose(); throw; }
            }
        }

        [Test]
        public void PlayerBaseline_CommitsOnlyAfterWorldAndTickAndIsIdempotent()
        {
            using var fixture = new Fixture();
            using var dispatcher = new SnapshotDispatcher();
            AbilityKit.Demo.Moba.Share.SkillStateSnapshotRoute.RegisterDecoder(dispatcher);
            var skillPublications = 0;
            using var skillSubscription = dispatcher.Subscribe<AbilityKit.Demo.Moba.Share.SkillStateData[]>(
                MobaOpCodes.Snapshot.SkillState, (_, entries) => skillPublications++);
            fixture.Context.BindSnapshotRouting(dispatcher, null, null);
            var plan = CreateLocalProofPlan();
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            var stream = Guid.NewGuid();
            fixture.Runtime.HandleSnapshot(At(1, 10));
            Assert.That(fixture.Context.LocalActorId, Is.EqualTo(7));
            Assert.That(fixture.Context.RuntimePlayerLoadoutRevision, Is.EqualTo(1));
            fixture.Runtime.HandleSnapshot(At(2, 11));
            Assert.That(fixture.Context.RuntimePlayerLoadoutRevision, Is.EqualTo(1));
            Assert.That(skillPublications, Is.EqualTo(2));
            fixture.World.CommitSucceeds = false;
            fixture.Runtime.HandleSnapshot(At(3, 12, actorId: 8));
            Assert.That(fixture.Context.LocalActorId, Is.EqualTo(7));
            Assert.That(fixture.Context.RuntimePlayerLoadoutRevision, Is.EqualTo(1));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(11));
            Assert.That(skillPublications, Is.EqualTo(2));
            fixture.World.CommitSucceeds = true;
            fixture.Runtime.HandleSnapshot(At(4, 13, actorId: 8));
            Assert.That(fixture.Context.LocalActorId, Is.EqualTo(8));
            Assert.That(fixture.Context.RuntimePlayerLoadoutRevision, Is.EqualTo(2));
            var applied = fixture.World.AppliedSnapshots.Count;
            fixture.Runtime.HandleSnapshot(At(5, 14, mismatch: true));
            Assert.That(fixture.World.AppliedSnapshots.Count, Is.EqualTo(applied));
            Assert.That(fixture.Context.LocalActorId, Is.EqualTo(8));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(13));
            Assert.That(skillPublications, Is.EqualTo(3));
            var empty = MobaStateSyncPlayerBaselineCodec.Encode(11017, 3, Array.Empty<byte>(),
                Array.Empty<MobaStateSyncPlayerBinding>(), MobaSkillStateSnapshotCodec.Serialize(Array.Empty<MobaSkillStateSnapshotEntry>()));
            fixture.Runtime.HandleSnapshot(new GatewayStateSyncSnapshot(1, 15, 0, true,
                Array.Empty<GatewayStateSyncActorSnapshot>(), 1, eventEpoch: "epoch-1", usesFixedBaseline: true,
                stateStreamGeneration: stream, snapshotId: 6, playerSkillBaseline: empty));
            Assert.That(fixture.Context.LocalActorId, Is.Zero);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);
            Assert.That(fixture.Context.BuildEffectivePlayerLoadouts(), Is.Empty);
            Assert.That(skillPublications, Is.EqualTo(4));

            GatewayStateSyncSnapshot At(long id, int tick, int actorId = 7, bool mismatch = false)
            {
                var player = new MobaStateSyncPlayerBinding { PlayerId = "p1", ActorId = actorId, EntityVersion = 1,
                    TeamId = 1, HeroId = 1001, AttributeTemplateId = 1001, Level = 1,
                    BasicAttackSlot = 1, BasicAttackSkillId = 100101, Slots = Array.Empty<int>(), SkillIds = Array.Empty<int>() };
                var skills = MobaSkillStateSnapshotCodec.Serialize(new[] { new MobaSkillStateSnapshotEntry {
                    ActorId = actorId, Slot = 1, SkillId = 100101, Level = 1, MaxCharges = 1, CurrentCharges = 1 } });
                var baseline = MobaStateSyncPlayerBaselineCodec.Encode(11017, 3, Array.Empty<byte>(), new[] { player }, skills);
                return new GatewayStateSyncSnapshot(1, tick, 0, true,
                    new[] { ActorSnapshot(mismatch ? 99 : actorId, 0) }, 1, eventEpoch: "epoch-1",
                    usesFixedBaseline: true, stateStreamGeneration: stream, snapshotId: id, playerSkillBaseline: baseline);
            }
        }

        /// <summary>
        /// 复用发现描述后仍由各世界独立解析输出器，并保留优先级、同优先级排序及去重规则。
        /// </summary>
        [Test]
        public void SnapshotEmitterCache_KeepsOrderingAndWorldOwnership()
        {
            var despawnType = typeof(MobaActorDespawnSnapshotService);
            var damageType = typeof(MobaDamageEventSnapshotService);
            var first = MobaSnapshotEmitterRegistry.CreateDefault();
            var second = MobaSnapshotEmitterRegistry.CreateDefault();
            using var firstWorld = CreateContainer();
            using var secondWorld = CreateContainer();

            var firstEmitters = first.ResolveEmitters(firstWorld);
            var secondEmitters = second.ResolveEmitters(secondWorld);
            var expectedOrder = new[] { despawnType, damageType };
            Assert.That(firstEmitters.Select(emitter => emitter.GetType()), Is.EqualTo(expectedOrder));
            Assert.That(secondEmitters.Select(emitter => emitter.GetType()), Is.EqualTo(expectedOrder));
            for (int index = 0; index < firstEmitters.Count; index++)
            {
                Assert.That(firstEmitters[index], Is.Not.SameAs(secondEmitters[index]));
            }

            first.Register(-1, damageType);
            first.Register(-1, despawnType);
            first.Register(-1, despawnType);
            var tiedOrder = expectedOrder.OrderBy(type => type.AssemblyQualifiedName, StringComparer.Ordinal);
            Assert.That(first.ResolveEmitters(firstWorld).Select(emitter => emitter.GetType()),
                Is.EqualTo(tiedOrder.Concat(expectedOrder)));
            Assert.That(second.ResolveEmitters(secondWorld), Is.EqualTo(secondEmitters));

            WorldContainer CreateContainer()
            {
                var runGate = new MobaLogicWorldRunGateService();
                return new WorldContainer(new[]
                {
                    new WorldServiceDescriptor(despawnType, WorldLifetime.Singleton, _ => new MobaActorDespawnSnapshotService(runGate)),
                    new WorldServiceDescriptor(damageType, WorldLifetime.Singleton, _ => new MobaDamageEventSnapshotService(runGate))
                });
            }
        }

        /// <summary>
        /// 部分失败只登记当轮可用类型；完整结果与完整空结果均按程序集实例复用。
        /// </summary>
        [Test]
        public void SnapshotEmitterCache_RetriesPartialDiscoveryAndCachesCompleteResults()
        {
            var emitterAssembly = typeof(MobaSnapshotEmitterRegistry).Assembly;
            var emptyAssembly = typeof(AuthoritativeStateRecoveryRuntimeTests).Assembly;
            var despawnType = typeof(MobaActorDespawnSnapshotService);
            var damageType = typeof(MobaDamageEventSnapshotService);
            int emitterReads = 0;
            int emptyReads = 0;
            var cache = new MobaSnapshotEmitterRegistry.ExternalDescriptorCache(assembly =>
            {
                if (assembly == emitterAssembly)
                {
                    if (++emitterReads == 1)
                    {
                        throw new ReflectionTypeLoadException(new[] { despawnType, null }, new Exception[] { new TypeLoadException() });
                    }

                    return new[] { despawnType, damageType };
                }

                Assert.That(assembly, Is.SameAs(emptyAssembly));
                emptyReads++;
                return Array.Empty<Type>();
            });

            var partial = new MobaSnapshotEmitterRegistry();
            cache.RegisterInto(emitterAssembly, partial);
            Assert.That(partial.ContainsRegistration(30, despawnType), Is.True);
            Assert.That(partial.ContainsRegistration(60, damageType), Is.False);
            Assert.That(partial.Count, Is.EqualTo(1));

            var complete = new MobaSnapshotEmitterRegistry();
            cache.RegisterInto(emitterAssembly, complete);
            cache.RegisterInto(emptyAssembly, complete);
            var reused = new MobaSnapshotEmitterRegistry();
            cache.RegisterInto(emitterAssembly, reused);
            cache.RegisterInto(emptyAssembly, reused);
            foreach (var registry in new[] { complete, reused })
            {
                Assert.That(registry.Count, Is.EqualTo(2));
                Assert.That(registry.ContainsRegistration(30, despawnType), Is.True);
                Assert.That(registry.ContainsRegistration(60, damageType), Is.True);
            }

            Assert.That(emitterReads, Is.EqualTo(2));
            Assert.That(emptyReads, Is.EqualTo(1));
            Assert.That(partial.Count, Is.EqualTo(1));
        }

        /// <summary>
        /// 在进程内把真实世界投影送入正式恢复端口，验证逻辑名单、插值视图与提交边界。
        /// </summary>
        [Test]
        public void LocalTypedStateSync_RecoversRealWorldAndPresentationFromFixedBaseline()
        {
            const int actorId = 7001;
            const int departingActorId = 7002;
            const int localActorId = 7003;
            const int projectileId = 7004;
            const int buildingId = 7010;
            const int minionId = 7011;
            const int summonId = 7012;
            var playbackPlan = CreateLocalProofPlan();
            using var sessionMarker = CreateUnstartedLogicSession(playbackPlan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            var sourceWorld = worlds.CreateSourceWorld();
            var sourceActors = Resolve<MobaActorRegistry>(sourceWorld);
            var producer = Resolve<IActorProjectionProducer>(sourceWorld);
            SeedCharacter(sourceWorld, actorId, 10f);
            SeedCharacter(sourceWorld, departingActorId, 20f);
            SeedActor(sourceWorld, projectileId, MobaEntityKind.Projectile, EntityMainType.Projectile, UnitSubType.Bullet,
                new MobaActorSpawnPostSetup { SetFlyingProjectileTag = true, SetOwnerLink = true, OwnerActorId = actorId });
            SeedActor(sourceWorld, buildingId, MobaEntityKind.Building, EntityMainType.Unit, UnitSubType.Tower);
            SeedActor(sourceWorld, minionId, MobaEntityKind.Minion, EntityMainType.Unit, UnitSubType.Minion);
            SeedActor(sourceWorld, summonId, MobaEntityKind.Summon, EntityMainType.Summon, UnitSubType.None,
                new MobaActorSpawnPostSetup { SetSummonMeta = true, SummonId = 1 });

            using var fixture = new Fixture(sessionMarker, worlds);
            var rendered = fixture.Replication.InterpolationController;
            fixture.BeginGeneration(plan: playbackPlan);
            var generation = Guid.NewGuid();
            var initial = CaptureLocalActors(producer);
            var allActorIds = new[] { actorId, departingActorId, projectileId, buildingId, minionId, summonId };
            Assert.That(initial.Select(actor => actor.ActorId), Is.EqualTo(allActorIds));
            Assert.That(initial.Select(actor => (SpawnEntityKind)actor.Kind), Is.EqualTo(new[]
            {
                SpawnEntityKind.Character, SpawnEntityKind.Character, SpawnEntityKind.Projectile,
                SpawnEntityKind.Building, SpawnEntityKind.Minion, SpawnEntityKind.Summon
            }));
            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(generation, 1, 0, 10, initial));
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.True);
            var playbackWorld = fixture.PlaybackWorld;
            Assert.That(playbackWorld, Is.Not.Null.And.Not.SameAs(sourceWorld));
            var clock = Resolve<IFrameTime>(playbackWorld);
            Assert.That(clock.Frame.Value, Is.EqualTo(10));
            Assert.That(fixture.PlaybackRuntime.Features.TryGetFeature<IClientPredictionDriverStats>(out _), Is.False);
            var playbackActors = Resolve<MobaActorRegistry>(playbackWorld);
            AssertPosition(playbackActors, actorId, 10f);
            Assert.That(playbackActors.Entries.Select(entry => entry.Key),
                Is.EquivalentTo(new[] { actorId, departingActorId, projectileId }));
            AssertProjectedActors(fixture, allActorIds);
            var worldProjection = fixture.Runtime.ResolveCommittedProjection();
            var projectedActors = new List<ActorProjectionData>();
            worldProjection.ExtractAll(projectedActors);
            Assert.That(projectedActors.Select(actor => actor.ActorId), Is.EqualTo(new[] { actorId, departingActorId, projectileId }));
            Assert.That(worldProjection.ExtractSpawn(projectileId).ActorId, Is.EqualTo(projectileId));

            SeedCharacter(playbackWorld, localActorId, 40f);
            fixture.Replication.LastServerAckFrame = 8;
            SeedCharacter(sourceWorld, actorId, 12f);
            var changed = new[] { ToTypedSnapshotActor(producer.ExtractFull(actorId)) };
            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(generation, 3, 1, 12, changed));
            AssertPosition(playbackActors, actorId, 12f);
            Assert.That(clock.Frame.Value, Is.EqualTo(12));
            Assert.That(fixture.Replication.LastServerAckFrame, Is.EqualTo(8));
            AssertProjectedActors(fixture, allActorIds);

            SeedCharacter(sourceWorld, actorId, 14f);
            changed = new[] { ToTypedSnapshotActor(producer.ExtractFull(actorId)) };
            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(generation, 5, 4, 14, changed));
            Assert.That(fixture.Transport.FullStateRequests, Is.EqualTo(new[] { ("snapshot-fixed-baseline-mismatch", 12) }));
            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(generation, 6, 1, 15, changed));
            AssertPosition(playbackActors, actorId, 12f);
            Assert.That(clock.Frame.Value, Is.EqualTo(12));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(12));
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);
            Assert.That(worldProjection.ExtractFull(projectileId).ActorId, Is.EqualTo(projectileId));
            foreach (var retiredId in allActorIds.Skip(1)) sourceActors.Unregister(retiredId);
            var recovered = CaptureLocalActors(producer);
            Assert.That(recovered.Select(actor => actor.ActorId), Is.EqualTo(new[] { actorId }));
            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(generation, 7, 0, 16, recovered));
            Assert.That(fixture.PlaybackWorld, Is.SameAs(playbackWorld));
            AssertPosition(playbackActors, actorId, 14f);
            AssertPosition(playbackActors, localActorId, 40f);
            Assert.That(playbackActors.TryGet(departingActorId, out var retired), Is.True);
            Assert.That(retired.hasActorDespawnRequest, Is.True);
            Assert.That(playbackActors.TryGet(projectileId, out var retiredProjectile), Is.True);
            Assert.That(retiredProjectile.hasActorDespawnRequest, Is.True);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.True);
            AssertProjectedActors(fixture, actorId);
            worldProjection.ExtractAll(projectedActors);
            Assert.That(projectedActors.Select(actor => actor.ActorId), Is.EqualTo(new[] { actorId }));
            Assert.That(worldProjection.ExtractFull(actorId).PosX, Is.EqualTo(14f));
            Assert.That(worldProjection.ExtractFull(projectileId).ActorId, Is.Zero);
            Assert.That(worldProjection.ExtractSpawn(projectileId).ActorId, Is.Zero);

            SeedCharacter(sourceWorld, actorId, 17f);
            var accepted = new[] { ToTypedSnapshotActor(producer.ExtractFull(actorId)) };
            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(generation, 8, 7, 17, accepted));
            AssertPosition(playbackActors, actorId, 17f);
            var unsupported = ActorSnapshot(7999, 0f, (SpawnEntityKind)99);
            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(generation, 9, 0, 18, new[] { accepted[0], unsupported }));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(17));
            Assert.That(rendered.BufferedRemoteSnapshotCount, Is.Zero);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);
            Assert.That(fixture.PlaybackWorld, Is.Null);
            worldProjection.ExtractAll(projectedActors);
            Assert.That(projectedActors, Is.Empty);
            Assert.That(fixture.Transport.FullStateRequests.Last(), Is.EqualTo(("state-apply-failed", 18)));

            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(generation, 9, 0, 18, accepted));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(18));
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.True);
            Assert.That(fixture.PlaybackWorld, Is.Not.Null.And.Not.SameAs(playbackWorld));
            AssertPosition(Resolve<MobaActorRegistry>(fixture.PlaybackWorld), actorId, 17f);
            AssertProjectedActors(fixture, actorId);
        }

        /// <summary>
        /// 只有房间声明的权威状态流使用局部逻辑名单，结算帧与未声明的入口不启用该范围。
        /// </summary>
        [TestCase(BattleReplicationRuntime.SyncProfileName, true)]
        [TestCase(AbilityKit.Protocol.Moba.SettledFrames.SettledFrameProtocol.CapabilityProfile, false)]
        [TestCase(null, false)]
        public void ScopedLogicImport_UsesOnlyTheAuthoritativeRoomProfile(string profileName, bool scoped)
        {
            var remote = CreateRemoteCapabilities(profileName);
            var options = new BattleStartPlanOptions(default, BattleHostMode.GatewayRemote,
                default, default, default, default, default, default, default, remoteSyncCapabilities: remote);
            var plan = new BattleStartPlan(in options);
            var actors = new[]
            {
                ActorSnapshot(1, 0f), ActorSnapshot(2, 0f, SpawnEntityKind.Projectile),
                ActorSnapshot(3, 0f, SpawnEntityKind.Minion), ActorSnapshot(4, 0f, SpawnEntityKind.Summon),
                ActorSnapshot(5, 0f, SpawnEntityKind.Building)
            };

            Assert.That(BattleAuthoritativeWorldRecoveryPort.UsesScopedLogicImport(in plan), Is.EqualTo(scoped));
            var imports = BattleAuthoritativeWorldRecoveryPort.CreateLogicImports(actors, scoped);
            Assert.That(imports.Select(actor => actor.ActorId),
                Is.EqualTo(scoped ? new[] { 1, 2 } : new[] { 1, 2, 3, 4, 5 }));
            Assert.That(actors.Select(actor => actor.ActorId), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));
        }

        private static RoomGatewayNetworkSyncCapabilities CreateRemoteCapabilities(string profileName) =>
            profileName == null ? null : RoomGatewayNetworkSyncCapabilitiesConverter.FromWire(
                new WireNetworkSyncCapabilities
                {
                    MetadataVersion = 1,
                    ProfileName = profileName,
                    MinimumSchemaVersion = 0,
                    MaximumSchemaVersion = GatewayStateSyncSnapshot.CurrentSchemaVersion,
                    ClientPlayback = (int)ClientPlaybackCapabilities.AuthoritativeInterpolation,
                    Input = (int)InputPolicy.ImmediateSubmit,
                    Snapshot = (int)(SnapshotPolicy.FullSnapshot | SnapshotPolicy.DeltaSnapshot |
                        SnapshotPolicy.FixedRateStateStream | SnapshotPolicy.EventStream),
                    Interest = (int)InterestPolicy.AllEntities,
                    Recovery = (int)RecoveryPolicy.RequestFullSnapshot,
                    ServerValidation = (int)(ServerValidationPolicy.AuthoritativeOnly | ServerValidationPolicy.InputValidation),
                    ReliableEvent = (int)(ReliableEventCapabilities.OrderedDelivery |
                        ReliableEventCapabilities.AutomaticAcknowledgement | ReliableEventCapabilities.PersistentCheckpoint |
                        ReliableEventCapabilities.AuthoritativeBaselineRecovery)
                });

        /// <summary>
        /// 完整基线保留表现对象，全量轮换后按新视图退出；失败候选不发布也不提交。
        /// </summary>
        [Test]
        public void FixedBaseline_PresentationRetainsViewActorsAndRetiresThemOnlyAfterSuccess()
        {
            using var fixture = new Fixture();
            fixture.BeginGeneration();
            var generation = Guid.NewGuid();
            var actors = new[]
            {
                ActorSnapshot(7, 1f), ActorSnapshot(8, 2f, SpawnEntityKind.Minion),
                ActorSnapshot(9, 3f, SpawnEntityKind.Summon), ActorSnapshot(10, 4f, SpawnEntityKind.Building)
            };
            fixture.Runtime.HandleSnapshot(FixedSnapshot(generation, 1, 0, 10, actors: actors));

            var playback = fixture.Replication.InterpolationController;
            playback.Tick(1f);
            Assert.That(playback.TryProjectRemoteFrame(out var projected), Is.True);
            Assert.That(projected.Actors.Select(actor => actor.ActorId), Is.EqualTo(new[] { 7, 8, 9, 10 }));

            fixture.World.ApplySucceeds = false;
            fixture.Runtime.HandleSnapshot(FixedSnapshot(generation, 2, 0, 11));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(10));
            Assert.That(playback.BufferedRemoteSnapshotCount, Is.Zero);

            fixture.Runtime.HandleSnapshot(FixedSnapshot(generation, 2, 0, 11));
            playback.Tick(1f);
            Assert.That(playback.TryProjectRemoteFrame(out projected), Is.True);
            Assert.That(projected.Actors.Select(actor => actor.ActorId), Is.EqualTo(new[] { 7 }));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(11));
            Assert.That(fixture.Runtime.PendingStateImport, Is.False);
        }

        [Test]
        public void RecoveryGenerationOperation_CancelsAndWaitsForReservedExecution()
        {
            var operation = new RecoveryGenerationOperation();
            operation.Begin();
            var generation = operation.Generation;
            Assert.That(operation.TryReserve(out var token, out var reservation), Is.True);

            var stopped = operation.EndAsync();
            Assert.That(token.IsCancellationRequested, Is.True);
            Assert.That(operation.IsCurrent(generation), Is.False);
            Assert.That(stopped.IsCompleted, Is.False);

            operation.Begin();
            Assert.That(operation.IsCurrent(operation.Generation), Is.True);
            reservation.SetResult(true);
            stopped.GetAwaiter().GetResult();
            Assert.That(operation.IsCurrent(operation.Generation), Is.True);
            operation.EndAsync().GetAwaiter().GetResult();
        }

        [Test]
        public void FullBaseline_ImportsWorldAndEnablesGameplayInput()
        {
            using var fixture = new Fixture();
            var firstFrames = 0;
            fixture.BeginGeneration(firstFrameReceived: () => firstFrames++);
            var snapshot = FullSnapshot(frame: 10, eventWatermark: 4);

            fixture.Runtime.HandleSnapshot(snapshot);

            Assert.That(fixture.World.ImportedFrames, Is.EqualTo(new[] { 10 }));
            Assert.That(fixture.Runtime.PendingStateImport, Is.False);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.True);
            Assert.That(firstFrames, Is.EqualTo(1));
        }

        [Test]
        public void ImportFailure_KeepsInputBlockedAndRequestsFullState()
        {
            using var fixture = new Fixture();
            fixture.World.ImportSucceeds = false;
            fixture.BeginGeneration();

            fixture.Runtime.HandleSnapshot(FullSnapshot(frame: 12));

            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(1));
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);
            Assert.That(fixture.Transport.FullStateRequests[0].Reason, Is.EqualTo("state-import-failed"));
            Assert.That(fixture.Transport.FullStateRequests[0].Frame, Is.EqualTo(12));
        }

        /// <summary>
        /// 固定基线失配后，即使增量引用原先正确的全量，也必须等待全量成功导入。
        /// </summary>
        [Test]
        public void FixedBaselineMismatch_RejectsPreviouslyMatchingDeltaUntilFullCommits()
        {
            using var fixture = new Fixture();
            var generation = Guid.NewGuid();
            var publishedFrames = 0;
            fixture.BeginGeneration(firstFrameReceived: () => publishedFrames++);
            fixture.Runtime.HandleSnapshot(FixedSnapshot(generation, 1, 0, 10));

            fixture.Runtime.HandleSnapshot(FixedSnapshot(generation, 3, 2, 12));

            Assert.That(fixture.Transport.FullStateRequests, Is.EqualTo(new[]
            {
                ("snapshot-fixed-baseline-mismatch", 10)
            }));
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            Assert.That(fixture.Replication.SnapshotAdmission.HasBaseline, Is.False);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);

            fixture.Runtime.HandleSnapshot(FixedSnapshot(generation, 4, 1, 13));

            Assert.That(fixture.World.ImportedFrames, Is.EqualTo(new[] { 10 }));
            Assert.That(fixture.World.AppliedSnapshots, Is.Empty);
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(10));
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            Assert.That(publishedFrames, Is.EqualTo(1));

            fixture.Runtime.HandleSnapshot(FixedSnapshot(generation, 5, 0, 14));

            Assert.That(fixture.World.ImportedFrames, Is.EqualTo(new[] { 10, 14 }));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(14));
            Assert.That(fixture.Runtime.PendingStateImport, Is.False);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.True);

            fixture.Runtime.HandleSnapshot(FixedSnapshot(generation, 6, 5, 15));

            Assert.That(fixture.World.AppliedSnapshots, Has.Count.EqualTo(1));
            Assert.That(fixture.World.AppliedSnapshots[0].Frame, Is.EqualTo(15));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(15));
            Assert.That(publishedFrames, Is.EqualTo(3));
        }

        /// <summary>
        /// 固定基线版本拒绝保持成功游标，并按现有会话策略请求全量。
        /// </summary>
        [Test]
        public void FixedBaselineUnsupportedVersion_RequestsFullWithoutApplying()
        {
            using var fixture = new Fixture();
            var generation = Guid.NewGuid();
            var publishedFrames = 0;
            fixture.BeginGeneration(firstFrameReceived: () => publishedFrames++);
            fixture.Runtime.HandleSnapshot(FixedSnapshot(generation, 1, 0, 10));

            fixture.Runtime.HandleSnapshot(FixedSnapshot(generation, 2, 0, 11,
                schemaVersion: GatewayStateSyncSnapshot.CurrentSchemaVersion + 1));

            Assert.That(fixture.World.ImportedFrames, Is.EqualTo(new[] { 10 }));
            Assert.That(fixture.World.AppliedSnapshots, Is.Empty);
            Assert.That(publishedFrames, Is.EqualTo(1));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(10));
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);
            Assert.That(fixture.Transport.FullStateRequests, Is.EqualTo(new[]
            {
                ("snapshot-admission:UnsupportedSchemaVersion", 10)
            }));
        }

        /// <summary>
        /// 应用失败不得移动已应用游标或阻止有效全量恢复。
        /// </summary>
        [TestCase("apply")]
        [TestCase("import")]
        [TestCase("event-baseline")]
        public void FixedBaselineFailure_AllowsEarlierRecoverableFull(string failure)
        {
            using var fixture = new Fixture();
            var generation = Guid.NewGuid();
            var publishedFrames = 0;
            fixture.BeginGeneration(firstFrameReceived: () => publishedFrames++);
            var applyingDelta = failure == "apply";
            if (applyingDelta)
            {
                fixture.Runtime.HandleSnapshot(FixedSnapshot(generation, 1, 0, 10));
                fixture.World.ApplySucceeds = false;
            }
            fixture.World.ImportSucceeds = failure != "import";

            fixture.Runtime.HandleSnapshot(FixedSnapshot(generation, 3, applyingDelta ? 1 : 0, 12,
                failure == "event-baseline" ? string.Empty : "epoch-1"));

            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);
            Assert.That(publishedFrames, Is.EqualTo(applyingDelta ? 1 : 0));
            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(1));
            Assert.That(fixture.Transport.FullStateRequests[0].Reason,
                Is.EqualTo(applyingDelta ? "state-apply-failed" : "state-import-failed"));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(applyingDelta ? 10 : 0));

            fixture.World.ApplySucceeds = true;
            fixture.World.ImportSucceeds = true;
            var earlier = FixedSnapshot(generation, 2, 0, 11);
            Assert.That(fixture.Replication.AuthoritativeSnapshotState.PrepareFixed(in earlier, out _),
                Is.EqualTo(MobaSnapshotAdmissionStatus.Accepted));
            var importsBeforeRetry = fixture.World.ImportedFrames.Count;
            fixture.Runtime.HandleSnapshot(earlier);
            Assert.That(fixture.World.ImportedFrames, Has.Count.EqualTo(importsBeforeRetry + 1));
            Assert.That(fixture.World.ImportedFrames[importsBeforeRetry], Is.EqualTo(11));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(11));
            Assert.That(fixture.Runtime.PendingStateImport, Is.False);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.True);
            Assert.That(publishedFrames, Is.EqualTo(applyingDelta ? 2 : 1));
        }

        [Test]
        public void IncrementalSnapshot_AppliesMaterializedAuthoritativeStateAfterBaseline()
        {
            using var fixture = new Fixture();
            fixture.BeginGeneration();
            fixture.Runtime.HandleSnapshot(FullSnapshot(
                frame: 20,
                actors: new[]
                {
                    ActorSnapshot(actorId: 7, x: 1f),
                    ActorSnapshot(actorId: 9, x: 2f)
                }));
            var incremental = new GatewayStateSyncSnapshot(
                1UL,
                21,
                0d,
                false,
                new[] { ActorSnapshot(actorId: 7, x: 3f) },
                GatewayStateSyncSnapshot.CurrentSchemaVersion,
                new[] { 9 },
                0L,
                "epoch-1");

            fixture.Runtime.HandleSnapshot(incremental);

            Assert.That(fixture.World.AppliedSnapshots, Has.Count.EqualTo(1));
            var applied = fixture.World.AppliedSnapshots[0];
            Assert.That(applied.Frame, Is.EqualTo(21));
            Assert.That(applied.IsFullSnapshot, Is.True);
            Assert.That(applied.RemovedActorIds, Is.Empty);
            Assert.That(applied.Actors, Has.Length.EqualTo(1));
            Assert.That(applied.Actors[0].ActorId, Is.EqualTo(7));
            Assert.That(applied.Actors[0].X, Is.EqualTo(3f));
        }

        [Test]
        public void AuthoritativeStateApplyFailure_RequestsFullState()
        {
            using var fixture = new Fixture();
            fixture.BeginGeneration();
            fixture.Runtime.HandleSnapshot(FullSnapshot(frame: 20));
            fixture.World.ApplySucceeds = false;

            fixture.Runtime.HandleSnapshot(new GatewayStateSyncSnapshot(
                1UL,
                21,
                0d,
                false,
                new[] { ActorSnapshot(actorId: 7, x: 3f) },
                GatewayStateSyncSnapshot.CurrentSchemaVersion,
                Array.Empty<int>(),
                0L,
                "epoch-1"));

            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(1));
            Assert.That(fixture.Transport.FullStateRequests[0], Is.EqualTo(("state-apply-failed", 21)));
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);
        }

        [Test]
        public void Reconnect_ResetInvalidatesTimelineAndClearsInputAck()
        {
            using var fixture = new Fixture();
            fixture.BeginGeneration();
            fixture.Runtime.HandleSnapshot(FullSnapshot(frame: 30));
            fixture.Replication.LastServerAckFrame = 29;

            fixture.Runtime.HandleConnectionClosed();
            fixture.Runtime.HandleConnectionEstablished();

            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(1));
            Assert.That(fixture.World.ResetCount, Is.EqualTo(1));
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);
            Assert.That(fixture.Replication.LastServerAckFrame, Is.Zero);
            Assert.That(
                fixture.Transport.FullStateRequests[0].Reason,
                Is.EqualTo("connection-re-established"));
            Assert.That(
                fixture.Runtime.RecoveryDecision.Action,
                Is.EqualTo(NetworkSessionRecoveryAction.RequestFullSnapshot));
        }

        /// <summary>
        /// 使用真实护盾与本地编码的固定基线，验证接纳后处理、幂等重建及到期清理。
        /// </summary>
        [Test]
        public void AnnieE_StateSyncReconnectRebuildsShieldThenRemovesItOnExpiry()
        {
            const int shieldVfxId = 90033004;
            using var source = MobaSkillConfigTestHarness.CreateForSinglePlayer(
                new[] { 30030401 }, worldId: "annie_e_reconnect_source", heroId: 3003, attributeTemplateId: 3003);
            source.EnterGameAndWarmup();
            var actorId = source.AssertPlayerActorBound();
            var producer = Resolve<IActorProjectionProducer>(source.World);
            var packets = Resolve<IWorldStateSnapshotBatchProvider>(source.World);
            var cues = Resolve<MobaPresentationCueSnapshotService>(source.World);
            var plan = CreateLocalProofPlan();
            using var session = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(session, worlds);
            fixture.BeginGeneration(plan: plan);
            var generation = Guid.NewGuid();
            var playback = new EntityWorld();
            var root = playback.Create("annie-reconnect-vfx");
            var actorView = playback.Create("annie-reconnect-target");
            actorView.WithRef(new BattleTransformComponent { Forward = Vector3.forward });
            var lookup = new BattleEntityLookup();
            lookup.Bind(new BattleNetId(actorId), actorView);
            var vfxDb = BattleViewFactory.GetOrLoadVfxDb();
            Assert.IsNotNull(vfxDb);
            var vfx = new BattleVfxManager(vfxDb);
            fixture.Context.EntityWorld = playback;
            var sink = CreateSink();
            using var routing = ConfirmedViewSnapshotRuntime.Create(fixture.Context);
            var dispatcher = routing.Snapshots;
            AbilityKit.Demo.Moba.Share.ActorIndicatorStateData[] overheadRows = null;
            AbilityKit.Demo.Moba.Share.ShieldStateData[] shieldRows = null;
            using var overheadSubscription = dispatcher.Subscribe<AbilityKit.Demo.Moba.Share.ActorIndicatorStateData[]>(
                MobaOpCodes.Snapshot.ActorIndicatorState, (_, entries) => overheadRows = entries);
            using var shieldSubscription = dispatcher.Subscribe<AbilityKit.Demo.Moba.Share.ShieldStateData[]>(
                MobaOpCodes.Snapshot.ShieldState, (_, entries) => shieldRows = entries);
            using var adapter = new BattleSnapshotViewAdapter(dispatcher, sink);
            try
            {
                Import(1, 0);
                var beforeReconnect = fixture.PlaybackWorld;
                Assert.IsNotNull(beforeReconnect);
                var cast = Resolve<SkillCastCoordinator>(source.World).TryCastBySlot(actorId, 3, aimPos: default, aimDir: Vec3.Right);
                Assert.IsTrue(cast.Success, $"Annie E cast failed: {cast.FailReason}");
                for (var tick = 0; tick < 60 && ShieldViewCount() == 0; tick++)
                {
                    source.Tick(1);
                    foreach (var packet in DrainShieldPackets()) dispatcher.Feed(packet);
                }
                Assert.IsTrue(ShieldActive(), "The authority must have a real active shield.");
                Assert.That(ShieldViewCount(), Is.EqualTo(1), "The actual start Cue must play before the reconnect probe.");

                fixture.Runtime.HandleConnectionClosed();
                fixture.Runtime.HandleConnectionEstablished();
                Assert.That(fixture.Transport.FullStateRequests.Last().Reason, Is.EqualTo("connection-re-established"));
                Assert.IsTrue(fixture.Runtime.PendingStateImport);
                adapter.Dispose();
                sink.Clear();
                sink = CreateSink();
                using var recoveredAdapter = new BattleSnapshotViewAdapter(dispatcher, sink);
                Assert.That(ShieldViewCount(), Is.Zero, "Recovery must be proven on a view without a cached shield.");

                var recovered = CaptureSnapshot(2, 0);
                fixture.Runtime.HandleSnapshot(recovered);
                Assert.IsFalse(fixture.Runtime.PendingStateImport);
                Assert.That(fixture.PlaybackWorld, Is.Not.Null.And.Not.SameAs(beforeReconnect));
                Assert.That(overheadRows, Is.Not.Null);
                Assert.That(overheadRows.Single(row => row.ActorId == actorId && row.IndicatorId == 1).Current,
                    Is.EqualTo(source.GetActorHp(actorId)).Within(.01f));
                var recoveredMana = overheadRows.Single(row => row.ActorId == actorId && row.IndicatorId == 2);
                Assert.That(recoveredMana.Current, Is.LessThan(recoveredMana.Max));
                Assert.That(shieldRows.Single(row => row.ActorId == actorId).CurrentShield, Is.GreaterThan(0));
                Assert.That(Resolve<MobaActorRegistry>(fixture.PlaybackWorld).TryGet(actorId, out _), Is.True);
                Assert.IsTrue(ShieldActive(), "The shield must not expire before the recovered full snapshot.");
                var recoveredFrame = source.FrameTime.Frame.Value;
                var rebuiltCount = ShieldViewCount();
                Assert.That(rebuiltCount, Is.EqualTo(1));
                var rebuiltViewId = root.GetChild(0).Id;
                source.Tick(1);
                Import(3, 2);
                var nextMana = overheadRows.Single(row => row.ActorId == actorId && row.IndicatorId == 2);
                Assert.That(nextMana.Current, Is.GreaterThan(recoveredMana.Current),
                    "权威世界每帧回蓝应经状态同步接纳后的完整指示器通道更新。");
                Assert.That(ShieldViewCount(), Is.EqualTo(1));
                Assert.AreEqual(rebuiltViewId, root.GetChild(0).Id, "The next active set must reuse the recovered view.");

                var expired = false;
                for (var tick = 0; tick < 180 && !expired; tick++)
                {
                    source.Tick(1);
                    expired = DrainShieldPackets().Any(packet => MobaPresentationCueSnapshotCodec
                        .Deserialize(packet.Snapshot.Value.Payload).Any(entry => IsShield(entry) &&
                            entry.Stage == (int)AbilityKit.Protocol.Moba.StateSync.PresentationCueStage.Expired));
                }
                Assert.IsTrue(expired, "The authority must emit a real shield expiry cue.");
                Assert.IsFalse(ShieldActive());
                Import(4, 2);
                Assert.AreEqual(source.FrameTime.Frame.Value, fixture.Replication.SnapshotAdmission.LastAcceptedFrame);
                TestContext.WriteLine($"Annie E: active at recovered frame {recoveredFrame}; expiry={source.FrameTime.Frame.Value}; " +
                    $"rebuilt shield views={rebuiltCount}; views after expiry={ShieldViewCount()}");
                Assert.That(new[] { rebuiltCount, ShieldViewCount() }, Is.EqualTo(new[] { 1, 0 }),
                    "The typed state-sync recovery path must rebuild exactly one shield and remove it at expiry.");
                Assert.That(shieldRows.Any(row => row.ActorId == actorId && row.CurrentShield > 0), Is.False,
                    "The complete shield channel must also clear on the actual remote recovery path.");
                fixture.Runtime.HandleSnapshot(recovered);
                Assert.That(ShieldViewCount(), Is.Zero, "A stale full snapshot must not bring back the expired shield.");
            }
            finally
            {
                sink.Clear();
                vfx.Clear(root);
            }

            void Import(long id, long baseline) => fixture.Runtime.HandleSnapshot(CaptureSnapshot(id, baseline));

            GatewayStateSyncSnapshot CaptureSnapshot(long id, long baseline)
            {
                var frame = source.FrameTime.Frame;
                Assert.IsTrue(cues.TryCaptureStateSyncBaseline(frame, out var cueBaseline));
                Assert.IsTrue(Resolve<MobaActorIndicatorSnapshotService>(source.World).TryGetActiveBaseline(out var indicators));
                Assert.IsTrue(Resolve<MobaShieldStateSnapshotService>(source.World).TryGetActiveBaseline(out var shields));
                var overhead = MobaStateSyncOverheadPayloadCodec.Encode(0, 1, null, indicators.Payload, shields.Payload);
                var payload = MobaStateSyncCuePayloadCodec.Encode(MobaStateSyncOverheadPayloadCodec.OpCode, 1, overhead, cueBaseline.Payload);
                var envelope = new WireStateSyncSnapshotPush
                {
                    WorldId = 1UL,
                    Frame = frame.Value,
                    IsFullSnapshot = baseline == 0,
                    Actors = CaptureLocalActors(producer).Select(actor => new WireStateSyncActorSnapshot
                    {
                        ActorId = actor.ActorId, X = actor.X, Y = actor.Y, Z = actor.Z, Rotation = actor.Rotation,
                        VelocityX = actor.VelocityX, VelocityZ = actor.VelocityZ, Hp = actor.Hp, HpMax = actor.HpMax,
                        TeamId = actor.TeamId, Kind = actor.Kind, Code = actor.Code, OwnerNetId = actor.OwnerNetId
                    }).ToList(),
                    SchemaVersion = FixedBaselineStateSyncProtocol.SchemaVersion,
                    PayloadOpCode = MobaStateSyncCuePayloadCodec.OpCode,
                    Payload = FixedBaselineStateSyncProtocol.Encode(generation, id, baseline,
                        MobaStateSyncCuePayloadCodec.CarrierSchemaVersion, payload),
                    EventEpoch = "epoch-1"
                };
                return AbilityKit.Demo.Moba.Share.GatewayStateSyncSnapshotDecoder.Decode(
                    WireRoomGatewayBinary.Serialize(envelope));
            }

            BattleViewEventSink CreateSink() => new BattleViewEventSink(fixture.Context,
                new BattleEntityQuery(playback, lookup), null, vfx, root, null, null);

            bool IsShield(MobaPresentationCueSnapshotEntry entry) =>
                entry.TemplateId == shieldVfxId && entry.TargetActorId == actorId;

            bool ShieldActive() => cues.ActiveCues.Values.Any(cue => IsShield(cue.Entry));

            int ShieldViewCount() => Enumerable.Range(0, root.ChildCount).Select(root.GetChild)
                .Count(child => child.TryGetRef(out BattleVfxComponent effect) && effect.VfxId == shieldVfxId);

            IEnumerable<FramePacket> DrainShieldPackets()
            {
                var frame = source.FrameTime.Frame;
                var snapshots = new List<WorldStateSnapshot>();
                packets.CollectSnapshots(frame, snapshots, 32);
                return snapshots.Where(snapshot => snapshot.OpCode == MobaOpCodes.Snapshot.PresentationCue)
                    .Select(snapshot => new FramePacket(source.World.Id, frame, null, snapshot));
            }
        }

        [Test]
        public void FrameworkRecoverySignal_RoutesToMobaFullStateRequest()
        {
            using var fixture = new Fixture();
            fixture.BeginGeneration();
            var signal = new NetworkSessionRecoverySignal(
                NetworkSessionRecoverySignalKind.SnapshotResyncRequired,
                SyncHealthSeverity.Error,
                frame: 18,
                detail: "framework-requested-resync");

            Assert.That(
                fixture.Runtime.TryReport(in signal, out var decision),
                Is.True);
            var execution = fixture.Runtime.ExecuteRecoveryDecisionAsync(decision)
                .GetAwaiter()
                .GetResult();

            Assert.That(execution.Status, Is.EqualTo(NetworkSessionRecoveryExecutionStatus.Executed));
            Assert.That(execution.HasValue, Is.True);
            Assert.That(execution.Value, Is.True);
            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(1));
            Assert.That(
                fixture.Transport.FullStateRequests[0],
                Is.EqualTo(("framework-requested-resync", 18)));
        }

        [UnityTest]
        public IEnumerator ReliableEventResync_RepeatedInvalidationInSameWindowIsSuppressed()
        {
            using var fixture = new Fixture();
            var pendingRequest = fixture.Transport.EnqueuePendingFullStateRequest();
            fixture.World.ImportSucceeds = false;
            fixture.BeginGeneration();
            fixture.Runtime.HandleSnapshot(FullSnapshot(frame: 24));
            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(1), "导入失败主动请求完整基线。");
            pendingRequest.SetResult(false);
            var importRecovery = fixture.Runtime.PendingExecution;
            yield return AwaitRecovery(importRecovery);
            importRecovery.GetAwaiter().GetResult();
            var reliableRequest = fixture.Transport.EnqueuePendingFullStateRequest();

            Assert.That(fixture.ReliableEvents.AdoptAuthoritativeBaseline("epoch-1", 0), Is.True);
            var windowId = fixture.ReliableEvents.RecoveryWindowId;
            var invalidBatch = Push(Event(2));

            fixture.Runtime.HandleReliableEvents(invalidBatch);
            var pendingWindowId = fixture.ReliableEvents.RecoveryWindowId;
            Assert.That(pendingWindowId, Is.GreaterThan(windowId), "请求完整恢复建立新的等待窗口。");
            fixture.Runtime.HandleReliableEvents(invalidBatch);
            Assert.That(fixture.Runtime.ReliableEventResyncSuppressedCount, Is.Zero, "等待基线期间批次只暂存，不重复发出失效通知。");
            fixture.Runtime.HandleReliableTimelineInvalidated("duplicate-invalidation");

            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(2));
            Assert.That(fixture.Runtime.ReliableEventResyncSuppressedCount, Is.EqualTo(1));
            Assert.That(fixture.ReliableEvents.RecoveryWindowId, Is.EqualTo(pendingWindowId));

            reliableRequest.SetResult(false);
            var reliableRecovery = fixture.Runtime.PendingExecution;
            yield return AwaitRecovery(reliableRecovery);
            reliableRecovery.GetAwaiter().GetResult();

            IEnumerator AwaitRecovery(Task recovery)
            {
                var deadline = System.Diagnostics.Stopwatch.StartNew();
                while (!recovery.IsCompleted && deadline.Elapsed < TimeSpan.FromSeconds(5)) yield return null;
                Assert.That(recovery.IsCompleted, Is.True, "恢复任务必须在有限时间内结束。");
            }
        }

        [Test]
        public void ReliableEventResync_CommittedBaselineAllowsNextGap()
        {
            using var fixture = new Fixture();
            fixture.BeginGeneration();
            fixture.Runtime.HandleSnapshot(FullSnapshot(frame: 24));
            fixture.Runtime.HandleReliableEvents(Push(Event(2)));
            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(1));
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            var waitingWindow = fixture.ReliableEvents.RecoveryWindowId;

            fixture.Runtime.HandleSnapshot(FullSnapshot(frame: 25, eventWatermark: 2));
            Assert.That(fixture.Runtime.PendingStateImport, Is.False);
            Assert.That(fixture.ReliableEvents.RecoveryWindowId, Is.EqualTo(waitingWindow));
            fixture.Runtime.HandleReliableEvents(Push(Event(4)));
            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(2), "已提交完整基线后，新的事件缺口必须能重新恢复。");
            Assert.That(fixture.Runtime.ReliableEventResyncSuppressedCount, Is.Zero);
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
        }

        [Test]
        public void ReliableEventResync_NewWindowAllowsRetry()
        {
            using var fixture = new Fixture();
            fixture.BeginGeneration();
            Assert.That(fixture.ReliableEvents.AdoptAuthoritativeBaseline("epoch-1", 0), Is.True);

            var first = Push(Event(2));
            fixture.Runtime.HandleReliableEvents(first);
            fixture.Runtime.PendingExecution.GetAwaiter().GetResult();
            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(1));

            fixture.ReliableEvents.RequireAuthoritativeBaseline();
            Assert.That(fixture.ReliableEvents.AdoptAuthoritativeBaseline("epoch-1", 0), Is.True);
            var second = Push(Event(2));
            fixture.Runtime.HandleReliableEvents(second);
            fixture.Runtime.PendingExecution.GetAwaiter().GetResult();

            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(2));
            Assert.That(fixture.Runtime.ReliableEventResyncSuppressedCount, Is.Zero);
        }

        [Test]
        public void ReplacedGeneration_StaleFrameworkDecisionCannotMutateActiveGeneration()
        {
            using var fixture = new Fixture();
            fixture.BeginGeneration();
            fixture.Runtime.HandleConnectionClosed();
            var correlationContext =
                fixture.Runtime.RecoveryDecision.Signal.CorrelationContext;
            var signal = new NetworkSessionRecoverySignal(
                NetworkSessionRecoverySignalKind.SnapshotResyncRequired,
                SyncHealthSeverity.Error,
                frame: 22,
                correlationContext: correlationContext,
                detail: "stale-resync");
            Assert.That(
                fixture.Runtime.TryReport(in signal, out var staleDecision),
                Is.True);

            var activeTransport = new ControllableTransport();
            fixture.BeginGeneration(activeTransport);
            var execution = fixture.Runtime.ExecuteRecoveryDecisionAsync(staleDecision)
                .GetAwaiter()
                .GetResult();

            Assert.That(execution.Status, Is.EqualTo(NetworkSessionRecoveryExecutionStatus.Executed));
            Assert.That(execution.Value, Is.False);
            Assert.That(activeTransport.FullStateRequests, Is.Empty);
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
        }

        [Test]
        public void GenerationLifecycle_OwnsRemoteInterpolationFlag()
        {
            using var fixture = new Fixture();

            fixture.BeginGeneration();

            Assert.That(fixture.Context.EnableRemoteInterpolation, Is.True);

            fixture.Runtime.Dispose();

            Assert.That(fixture.Context.EnableRemoteInterpolation, Is.False);
        }

        [Test]
        public void BeginGenerationFailure_RollsBackRecoveryOwnershipAndKeepsInputBlocked()
        {
            using var fixture = new Fixture();
            fixture.World.ThrowOnConfigure = true;

            var exception = Assert.Throws<InvalidOperationException>(() => fixture.BeginGeneration());

            Assert.That(exception.Message, Is.EqualTo("configure-failure"));
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);
            Assert.That(fixture.Context.EnableRemoteInterpolation, Is.False);
        }

        [Test]
        public void ReliableEventInitializationFailure_RollsBackAndAllowsRetry()
        {
            using var fixture = new Fixture();

            Assert.Throws<InvalidOperationException>(() =>
                fixture.BeginGeneration(checkpointStore: new ThrowingCheckpointStore()));

            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);
            Assert.That(fixture.Context.EnableRemoteInterpolation, Is.False);

            fixture.BeginGeneration();

            Assert.That(fixture.Context.EnableRemoteInterpolation, Is.True);
        }

        [Test]
        public void ReplacedGeneration_StaleFullStateCompletionCannotAffectActiveGeneration()
        {
            using var fixture = new Fixture();
            var staleCompletion = fixture.Transport.EnqueuePendingFullStateRequest();
            fixture.World.ImportSucceeds = false;
            fixture.BeginGeneration();
            fixture.Runtime.HandleSnapshot(FullSnapshot(frame: 40));
            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(1));

            var activeTransport = new ControllableTransport();
            fixture.World.ImportSucceeds = true;
            fixture.BeginGeneration(activeTransport);
            staleCompletion.SetResult(false);
            Task.Delay(50).GetAwaiter().GetResult();

            LogAssert.NoUnexpectedReceived();
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);
            Assert.That(activeTransport.FullStateRequests, Is.Empty);
            Assert.That(fixture.World.ResetCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator StopAsync_WaitsForGenerationOwnedRecoveryExecution()
        {
            using var fixture = new Fixture();
            var completion = fixture.Transport.EnqueuePendingFullStateRequest();
            fixture.World.ImportSucceeds = false;
            fixture.BeginGeneration();

            fixture.Runtime.HandleSnapshot(FullSnapshot(frame: 50));
            var pendingExecution = fixture.Runtime.PendingExecution;
            var stopTask = fixture.Runtime.StopAsync();

            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(1));
            Assert.That(pendingExecution.IsCompleted, Is.False);
            Assert.That(stopTask.IsCompleted, Is.False);

            completion.SetResult(false);
            yield return new WaitUntil(() => stopTask.IsCompleted);
            stopTask.GetAwaiter().GetResult();

            Assert.That(pendingExecution.IsCompleted, Is.True);
            Assert.That(fixture.Runtime.PendingExecution.IsCompleted, Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 类型化快照通过正式会话入口；不启动连接或构造网络数据。
        /// </summary>
        [Test]
        public void ScopedMovementProof_IsVisibleOnlyAfterWorldCommitAndTracksAcceptedRevision()
        {
            using var fixture = new Fixture();
            var stream = Guid.NewGuid();
            var input = Guid.NewGuid();
            var observed = new List<long?>();
            fixture.BeginGeneration(plan: CreateLocalProofPlan(scoped: true),
                firstFrameReceived: () => observed.Add(fixture.Runtime.CommittedMovementProof?.SnapshotId));
            fixture.World.BeforeCommit = () => Assert.That(fixture.Runtime.CommittedMovementProof?.SnapshotId,
                Is.EqualTo(observed.Count == 0 ? null : observed[observed.Count - 1]));

            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 1, 0, 10,
                movementProof: MovementProof(input, stream, 1, 0, 10)));
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 2, 1, 11, actors: Array.Empty<GatewayStateSyncActorSnapshot>(),
                movementProof: MovementProof(input, stream, 2, 1, 11)));
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 2, 1, 11));
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 3, 1, 12,
                movementProof: MovementProof(input, Guid.NewGuid(), 3, 1, 12)));
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 4, 1, 13));

            Assert.That(observed, Is.EqualTo(new long?[] { 1, 2, null, null }));
            fixture.BeginGeneration(plan: CreateLocalProofPlan(scoped: true));
            Assert.That(fixture.Runtime.CommittedMovementProof, Is.Null);
        }

        /// <summary>
        /// 正式启动绑定先于首次类型化快照；初始化过程不尝试连接传输。
        /// </summary>
        [Test]
        public void ScopedMovementProof_UsesFormalStartupBinding()
        {
            using var fixture = new Fixture();
            var plan = CreateLocalProofPlan(scoped: true);
            var stream = Guid.NewGuid();
            var notified = false;
            fixture.AttachStateSyncTransport(in plan, () => notified = true);
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);

            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 1, 0, 10,
                movementProof: MovementProof(Guid.NewGuid(), stream, 1, 0, 10)));

            Assert.That(notified, Is.True);
            Assert.That(fixture.World.ImportedFrames, Is.EqualTo(new[] { 10 }));
            Assert.That(fixture.Runtime.CommittedMovementProof?.SnapshotId, Is.EqualTo(1));
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.True);
        }

        [TestCase("import")]
        [TestCase("apply")]
        [TestCase("commit")]
        public void ScopedMovementProof_DoesNotAdvanceOnFailedSnapshot(string failure)
        {
            using var fixture = new Fixture();
            var stream = Guid.NewGuid();
            var input = Guid.NewGuid();
            fixture.BeginGeneration(plan: CreateLocalProofPlan(scoped: true));
            var delta = failure != "import";
            if (delta)
                fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 1, 0, 10,
                    movementProof: MovementProof(input, stream, 1, 0, 10)));
            fixture.World.ImportSucceeds = failure != "import";
            fixture.World.ApplySucceeds = failure != "apply";
            fixture.World.CommitSucceeds = failure != "commit";
            var baseline = delta ? 1 : 0;
            fixture.Runtime.HandleSnapshot(FixedSnapshot(stream, 2, baseline, 11,
                movementProof: MovementProof(input, stream, 2, baseline, 11)));
            Assert.That(fixture.Runtime.CommittedMovementProof, Is.Null);
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
        }

        /// <summary>
        /// 本地权威快照移除角色或会话换代后，旧施法域和待确认输入均不能继续使用。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void LocalTypedStateSync_ReleasesCastSessionOnActorRemovalOrGenerationChange(bool changeGeneration)
        {
            const int actorId = 7;
            var inputGeneration = Guid.NewGuid();
            var stream = Guid.NewGuid();
            var plan = CreateLocalProofPlan(scoped: true);
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, worlds, inputGeneration);
            fixture.BeginGeneration(plan: plan);
            var scope = new LocalStateSyncCastScope(fixture.Runtime.LocalReplayGeneration, 1, stream,
                inputGeneration, actorId, actorId, 1);
            var domain = new TrackingCastDomain();
            var session = fixture.Runtime.AttachLocalCast<int, int>(in scope, () => domain);
            var baseline = LocalFixedSnapshot(stream, 1, 0, 10, new[] { ActorSnapshot(actorId, 10f) });
            var initial = new LocalStateSyncCastStamp(in scope, 10, 1);
            var anchor = new LocalStateSyncCastAnchor<int, int>(in initial, 10, 10);
            Assert.That(fixture.Runtime.CommitLocalCastSnapshot(session, in baseline, in anchor,
                new LocalStateSyncCastTerminalProof(in initial, 0)), Is.EqualTo(LocalStateSyncCastResult.Published));
            Assert.That(session.Advance(11, LocalCastPress(11, 1)), Is.True);
            Assert.That(session.PendingCount, Is.EqualTo(1));
            Assert.That(domain.DisposalCount, Is.Zero);

            var removal = LocalFixedSnapshot(stream, 2, 0, 11, new[] { ActorSnapshot(actorId + 1, 20f) });
            var removalStamp = new LocalStateSyncCastStamp(in scope, 11, 2);
            var removalAnchor = new LocalStateSyncCastAnchor<int, int>(in removalStamp, 11, 11);
            var proof = new LocalStateSyncCastTerminalProof(in removalStamp, 1);
            if (changeGeneration)
                fixture.BeginGeneration(plan: plan);

            Assert.That(fixture.Runtime.CommitLocalCastSnapshot(session, in removal, in removalAnchor, proof),
                Is.EqualTo(LocalStateSyncCastResult.Ignored));
            var actors = Resolve<MobaActorRegistry>(fixture.PlaybackWorld);
            Assert.That(actors.TryGet(actorId, out var actor), Is.True);
            Assert.That(actor.hasActorDespawnRequest, Is.EqualTo(!changeGeneration));
            Assert.That(actors.TryGet(actorId + 1, out _), Is.EqualTo(!changeGeneration));
            Assert.That(Resolve<IFrameTime>(fixture.PlaybackWorld).Frame.Value, Is.EqualTo(changeGeneration ? 10 : 11));
            Assert.That(domain.DisposalCount, Is.EqualTo(1));
            Assert.That(session.HasPrediction, Is.False);
            Assert.That(session.PendingCount, Is.Zero);
            Assert.That(session.Advance(12, LocalCastPress(12, 2)), Is.False);
        }

        /// <summary>
        /// 候选已重演待确认输入后中途失败时，不撤销本次快照提交；下一份有效截面可重新追平。
        /// </summary>
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void LocalTypedStateSync_ResumesCastPredictionAfterFailedCatchUp(bool throwAtFailure, bool throwAtDisposal)
        {
            const int actorId = 7;
            var inputGeneration = Guid.NewGuid();
            var stream = Guid.NewGuid();
            var plan = CreateLocalProofPlan(scoped: true);
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, worlds, inputGeneration);
            fixture.BeginGeneration(plan: plan);
            var scope = new LocalStateSyncCastScope(fixture.Runtime.LocalReplayGeneration, 1, stream,
                inputGeneration, actorId, actorId, 1);
            var original = new TrackingCastDomain();
            var simulatedFailure = new InvalidOperationException("测试：候选在 Tick 15 推进异常。");
            var disposalFailure = new InvalidOperationException("测试：未发布候选释放异常。");
            var failed = new TrackingCastDomain(tick =>
            {
                if (tick != 15) return true;
                if (throwAtFailure) throw simulatedFailure;
                return false;
            }, throwAtDisposal ? disposalFailure : null);
            var recovered = new TrackingCastDomain();
            var domains = new Queue<TrackingCastDomain>(new[] { original, failed, recovered });
            var session = fixture.Runtime.AttachLocalCast<int, int>(in scope, () => domains.Dequeue());

            Assert.That(Deliver(1, 0, 10, 100, 0), Is.EqualTo(LocalStateSyncCastResult.Published));
            Assert.That(session.Advance(11, LocalCastPress(11, 1)), Is.True);
            Assert.That(session.Advance(12, null), Is.True);
            Assert.That(session.Advance(13, null), Is.True);
            Assert.That(session.Advance(14, LocalCastPress(14, 2)), Is.True);
            Assert.That(session.Advance(15, null), Is.True);
            Assert.That(session.Observation, Is.EqualTo(123));

            Assert.That(Deliver(2, 1, 12, 120, 1), Is.EqualTo(LocalStateSyncCastResult.CandidateFailed));
            var clock = Resolve<IFrameTime>(fixture.PlaybackWorld);
            var actors = Resolve<MobaActorRegistry>(fixture.PlaybackWorld);
            Assert.That(clock.Frame.Value, Is.EqualTo(12));
            AssertPosition(actors, actorId, 12f);
            Assert.That(failed.Steps, Is.EqualTo(new[] { (13, false), (14, true), (15, false) }));
            Assert.That(failed.Read(), Is.EqualTo(132));
            Assert.That(failed.DisposalCount, Is.EqualTo(1));
            Assert.That(original.DisposalCount, Is.EqualTo(1));
            Assert.That(session.HasPrediction, Is.False);
            Assert.That(session.AuthorityTick, Is.EqualTo(12));
            Assert.That(session.PublishedTick, Is.EqualTo(12));
            Assert.That(session.ClockTick, Is.EqualTo(15));
            Assert.That(session.Observation, Is.EqualTo(120));
            Assert.That(session.LastReplay, Is.Empty);
            Assert.That(session.LastCandidateFailure, Is.Not.Null);
            if (throwAtDisposal)
            {
                Assert.That(session.LastCandidateFailure, Is.TypeOf<AggregateException>());
                Assert.That(((AggregateException)session.LastCandidateFailure).InnerExceptions,
                    Is.EqualTo(new[] { simulatedFailure, disposalFailure }));
            }
            else if (throwAtFailure) Assert.That(session.LastCandidateFailure, Is.SameAs(simulatedFailure));
            Assert.That(session.TerminalThrough, Is.EqualTo(1));
            Assert.That(session.PendingCount, Is.EqualTo(1));

            Assert.That(Deliver(2, 1, 12, 120, 1), Is.EqualTo(LocalStateSyncCastResult.Ignored));
            Assert.That(domains, Has.Count.EqualTo(1));
            Assert.That(session.Advance(16, LocalCastPress(16, 3)), Is.True);
            Assert.That(session.Observation, Is.EqualTo(120));
            Assert.That(session.PendingCount, Is.EqualTo(2));

            Assert.That(Deliver(3, 1, 13, 130, 1), Is.EqualTo(LocalStateSyncCastResult.Published));
            Assert.That(clock.Frame.Value, Is.EqualTo(13));
            AssertPosition(actors, actorId, 13f);
            Assert.That(session.HasPrediction, Is.True);
            Assert.That(session.PublishedTick, Is.EqualTo(16));
            Assert.That(session.PendingCount, Is.EqualTo(2));
            Assert.That(session.LastCandidateFailure, Is.Null);
            Assert.That(session.LastReplay.Select(step => (step.Tick, step.Input, step.State)), Is.EqualTo(
                new (int, long?, int)[] { (14, 2, 140), (15, null, 141), (16, 3, 151) }));

            Assert.That(session.Advance(17, LocalCastPress(17, 4)), Is.True);
            Assert.That(session.PublishedTick, Is.EqualTo(17));
            Assert.That(session.Observation, Is.EqualTo(161));
            Assert.That(recovered.Steps, Is.EqualTo(new[] { (14, true), (15, false), (16, true), (17, true) }));
            Assert.That(recovered.DisposalCount, Is.Zero);
            Assert.That(clock.Frame.Value, Is.EqualTo(13));

            LocalStateSyncCastResult Deliver(long revision, long baseline, int tick, int state, long through)
            {
                var snapshot = LocalFixedSnapshot(stream, revision, baseline, tick, new[] { ActorSnapshot(actorId, tick) });
                var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, state, state);
                return fixture.Runtime.CommitLocalCastSnapshot(session, in snapshot, in anchor,
                    new LocalStateSyncCastTerminalProof(in stamp, through));
            }
        }

        [TestCase(false, false, false, false)]
        [TestCase(true, false, false, false)]
        [TestCase(true, true, false, false)]
        [TestCase(true, false, true, false, TestName = "HostedLocalStateSync_ConsecutiveDeliveriesSwitchOnlyAtPublishedTicks")]
        [TestCase(true, false, true, true, TestName = "HostedLocalStateSync_ConsecutiveDeliveriesWithVerifiedConfigDescriptions")]
        public void HostedLocalStateSync_CatchesUpAndFallsBackWithoutMovingAuthorityClock(
            bool useHud, bool correctPrediction, bool consecutive, bool reuseDescriptions)
            => RunHostedStateSync(useHud, correctPrediction, consecutive, reuseDescriptions);

        /// <summary>
        /// 重复或迟到的权威交付不重建候选、不推进确认或重置预测投影；后续有效交付仍可追平。
        /// </summary>
        [Test]
        public void HostedLocalStateSync_DuplicateAndOlderDeliveriesDoNotRebuildOrRewind()
            => RunHostedStateSync(useHud: true, correctPrediction: false, consecutive: true, reuseDescriptions: false,
                verifyIgnoredDeliveries: true);

        [Test]
        public void HostedLocalStateSync_ConfigAssemblyPairedAttribution()
        {
            Measure(reuse: false);
            Measure(reuse: true);
            for (var pair = 1; pair <= 4; pair++)
            {
                var reverse = pair % 2 == 0;
                var first = Measure(reuse: reverse);
                var second = Measure(reuse: !reverse);
                var baseline = reverse ? second : first;
                var reused = reverse ? first : second;
                Assert.That(reused.Select(sample => sample.Stage), Is.EqualTo(baseline.Select(sample => sample.Stage)));
                for (var stage = 0; stage < baseline.Count; stage++)
                {
                    Report(pair, reverse, "default", baseline[stage]);
                    Report(pair, reverse, "reuse", reused[stage]);
                }
            }

            static List<HostedConfigTiming> Measure(bool reuse)
            {
                var samples = new List<HostedConfigTiming>();
                RunHostedStateSync(useHud: true, correctPrediction: false, consecutive: true, reuseDescriptions: reuse,
                    onTiming: samples.Add);
                Assert.That(samples.Select(sample => sample.Stage), Is.EqualTo(new[] { "initial", "catch-up", "correction", "resumed" }));
                return samples;
            }

            static void Report(int pair, bool reverse, string arm, HostedConfigTiming sample) => TestContext.WriteLine(
                FormattableString.Invariant($"config-pair={pair} order={(reverse ? "BA" : "AB")} arm={arm} stage={sample.Stage} verify_ms={sample.Verification:F3} load_ms={sample.Load:F3} remaining_ms={sample.Remaining:F3} assembly_ms={sample.Assembly:F3} delivery_ms={sample.Delivery:F3} hits={sample.Hits}"));
        }

        private readonly struct HostedConfigTiming
        {
            internal readonly string Stage;
            internal readonly double Verification, Load, Remaining, Assembly, Delivery;
            internal readonly int Hits;

            internal HostedConfigTiming(string stage, long verification, long profile, long assembly, long delivery, int hits)
            {
                var toMilliseconds = 1000d / System.Diagnostics.Stopwatch.Frequency;
                Stage = stage;
                Verification = verification * toMilliseconds;
                Load = (profile - verification) * toMilliseconds;
                Remaining = (assembly - profile) * toMilliseconds;
                Assembly = assembly * toMilliseconds;
                Delivery = delivery * toMilliseconds;
                Hits = hits;
            }
        }

        /// <summary>
        /// 仅在配对测试中记录每个世界自己的配置加载跨度，不替换默认组装配的逻辑。
        /// </summary>
        private sealed class MeasuredConfigLoadProfile : IMobaConfigLoadProfile
        {
            private readonly IMobaConfigLoadProfile _inner;
            internal MeasuredConfigLoadProfile(IMobaConfigLoadProfile inner) => _inner = inner;
            internal long Elapsed { get; private set; }
            internal int Calls { get; private set; }
            public string Name => _inner.Name;

            public void Load(MobaConfigDatabase database) => Load(database, null);

            public void Load(MobaConfigDatabase database, IMobaConfigLoadPipeline pipeline)
            {
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                _inner.Load(database, pipeline);
                Elapsed += System.Diagnostics.Stopwatch.GetTimestamp() - started;
                Calls++;
            }
        }

        private static void RunHostedStateSync(bool useHud, bool correctPrediction, bool consecutive, bool reuseDescriptions,
            Action<HostedConfigTiming> onTiming = null, bool verifyIgnoredDeliveries = false)
        {
            const float delta = 1f / 30;
            var plan = CreateLocalProofPlan(scoped: true);
            var candidatePlan = AbilityKit.Game.Tests.MobaSynchronizationCompositionTests.BuildLocalRulePlan(
                "hosted-candidate", BattleSyncMode.SnapshotAuthority, MobaBattleLaunchSyncMode.StateSync,
                BattleViewEventSourceMode.SnapshotOnly, 30);
            var stream = Guid.NewGuid();
            var inputGeneration = Guid.NewGuid();
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var transport = new NetworkTransport(new NetworkTransportOptions
            {
                ConnectionFactory = () => new StubConnection(), StateSyncInputGeneration = inputGeneration,
            });
            using var worlds = new LocalTypedWorldInstaller();
            var feature = new BattleSessionFeature(null, null, null, worlds);
            var runtime = (BattleSessionRuntime)typeof(BattleSessionFeature)
                .GetField("_runtime", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(feature);
            var port = (ISessionTickLoopPort)feature;
            var context = BattleContext.Rent();
            runtime.State.Plan = context.Plan = plan;
            runtime.Handles.Session = logic;
            runtime.Handles.Phase.Ctx = context;
            context.Session = logic;
            var features = new TestFeatureStore();
            features.Set(context);
            var phase = new GamePhaseContext(null, features, null);
            var inputFeature = new BattleInputFeature();
            inputFeature.OnAttach(in phase);
            var hud = (IBattleHudInputSink)context;
            var recovery = runtime.Recovery;
            using var configTrial = reuseDescriptions ? new LocalCandidateConfigDescriptionReuse() : null;
            try
            {
                recovery.AttachStateSyncTransport(transport, 1, null, context, in plan, delta, _ => { }, () => { });
                using var reference = CreateWorld("hosted-reference");
                var referenceTick = 0;
                var characterCuts = new Dictionary<int, LocalStateSyncCharacterHfsmCut>();
                var registry = Resolve<MobaActorRegistry>(reference);
                var actorId = registry.CopyActorIdsInOrder().Single();
                Assert.That(registry.TryGet(actorId, out var actor), Is.True);
                context.ApplyLocalActorIdentity(actorId);
                var economy = new LocalStateSyncCastEconomy(
                    actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue, Slot(2), Slot(3));
                var scope = new LocalStateSyncCastScope(recovery.LocalReplayGeneration, 1, stream, inputGeneration,
                    1, actorId, registry.GetEntityVersion(actorId));
                var factoryFails = false;
                var candidateBuilds = 0;
                var reads = new List<int>();
                var assemblyTime = 0L;
                var deliveryTime = 0L;
                MeasuredConfigLoadProfile measured = null;
                bool? replayHadHfsm = null;
                var session = useHud ? feature.AttachHostedLocalHudBattleCast(in scope, CreateCandidate, observeCastProgress: true)
                    : feature.AttachHostedLocalBattleCast(in scope, CreateCandidate, tick =>
                    {
                        reads.Add(tick);
                        return (tick == 13 ? new SkillInputEvent(3, SkillInputPhase.Press,
                            targetActorId: actorId, targetFrame: tick, inputSequence: 1) : (SkillInputEvent?)null, null);
                    }, observeCastProgress: true);
                session.MeasureRecovery = useHud;
                Assert.That(context.InputRuntime.UsesHostedStateSyncHud, Is.EqualTo(useHud));

                port.TickSimulationFrame(delta);
                Assert.That(reads, Is.Empty);
                Assert.That(Deliver(1, 0, 10, true), Is.EqualTo(LocalStateSyncCastResult.Published),
                    session.LastCandidateFailure?.ToString());
                ReportTiming("initial");
                var original = session.PublishedWorld;
                var pressTick = correctPrediction ? 12 : 13;
                var unsupportedTick = pressTick - 1;
                for (var tick = 11; tick <= 14; tick++)
                {
                    if (useHud && tick == unsupportedTick) hud.SubmitHudSkillClick(1);
                    if (useHud && tick == pressTick) hud.SubmitHudSkillClick(3);
                    if (useHud) inputFeature.Tick(in phase, delta);
                    port.TickSimulationFrame(delta);
                    if (tick == unsupportedTick) Assert.That(session.PendingCount, Is.Zero, "未覆盖槽位不得消耗序号或撤下预测。");
                    if (useHud && tick == pressTick) Assert.That(session.LastInputRejection, Is.Null);
                }
                Assert.That(inputFeature.SkillSubmitAttemptCount, Is.Zero, "本地 HUD 不重复进入常规命令路由。");
                Assert.That(inputFeature.MoveSubmitAttemptCount, Is.Zero);
                Assert.That(session.PendingCount, Is.EqualTo(1));
                if (!useHud) Assert.That(reads, Is.EqualTo(new[] { 11, 12, 13, 14 }));
                var before = session.Observation;
                Assert.That(runtime.Simulation.RemoteDrivenLastTickedFrame, Is.EqualTo(10));
                Assert.That(Deliver(2, 1, 12, true, through: correctPrediction ? 1 : 0, positionX: correctPrediction ? 3 : 0),
                    Is.EqualTo(LocalStateSyncCastResult.Published),
                    session.LastCandidateFailure?.ToString());
                ReportTiming("catch-up");
                Assert.That(session.LastReplay.Select(step => (step.Tick, step.Input)),
                    Is.EqualTo(new (int, long?)[] { (13, correctPrediction ? (long?)null : 1), (14, null) }));
                Assert.That(session.PublishedTick, Is.EqualTo(14));
                if (correctPrediction)
                {
                    Assert.That(session.Observation.Position.X, Is.EqualTo(3f));
                    Assert.That(session.Observation.CastElapsedMs, Is.Null);
                }
                else if (useHud)
                {
                    Assert.That(session.Observation.Position, Is.EqualTo(before.Position));
                    Assert.That(session.Observation.CastElapsedMs, Is.EqualTo(before.CastElapsedMs),
                        "追帧施法进度不同；重演拒绝=" + string.Join(";", session.LastReplay.Select(step => step.Rejection)) +
                        ";管线原因=" + ReplayFailure());
                    Assert.That(session.Observation.Economy.ManaRaw, Is.EqualTo(before.Economy.ManaRaw));
                }
                var published = session.PublishedWorld;

                string ReplayFailure()
                {
                    var candidate = (LocalStateSyncBattleCastWorld)session.PublishedWorld;
                    var coordinator = Resolve<SkillCastCoordinator>((EntitasWorld)candidate.ProjectionWorld);
                    var runners = (SkillRunnerRegistry)typeof(SkillCastCoordinator)
                        .GetField("_runnerRegistry", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(coordinator);
                    return (runners.TryGetRunner(actorId, out var runner) ? runner.LastFailReason : "runner missing") +
                        ";首次重演前HFSM=" + replayHadHfsm;
                }
                Assert.That(published, Is.Not.SameAs(original));
                port.TickSimulationFrame(delta);
                Assert.That(session.PublishedWorld, Is.SameAs(published));
                Assert.That(session.PublishedTick, Is.EqualTo(15));
                Assert.That(runtime.Simulation.RemoteDrivenLastTickedFrame, Is.EqualTo(12));

                if (consecutive)
                {
                    context.RuntimeWorldId = new WorldId(plan.World.WorldId);
                    context.HasRuntimeWorldId = true;
                    var projection = feature.CreateHostedStateSyncPredictionProjectionSource();
                    Assert.That(projection, Is.Not.Null);
                    AssertProjected(15, 0f);
                    port.TickSimulationFrame(delta);
                    AssertProjected(16, 0f);

                    Assert.That(Deliver(3, 1, 14, true, through: 1, positionX: 3),
                        Is.EqualTo(LocalStateSyncCastResult.Published), session.LastCandidateFailure?.ToString());
                    ReportTiming("correction");
                    Assert.That(session.LastReplay.Select(step => (step.Tick, step.Input)),
                        Is.EqualTo(new (int, long?)[] { (15, null), (16, null) }));
                    Assert.That(session.TerminalThrough, Is.EqualTo(1));
                    Assert.That(session.Observation.CastElapsedMs, Is.Null);
                    AssertProjected(16, 3f);
                    var corrected = session.PublishedWorld;

                    hud.SubmitHudSkillClick(3);
                    inputFeature.Tick(in phase, delta);
                    port.TickSimulationFrame(delta);
                    Assert.That(session.PublishedWorld, Is.SameAs(corrected));
                    AssertProjected(17, 3f);
                    port.TickSimulationFrame(delta);
                    Assert.That(session.PendingCount, Is.EqualTo(1));

                    if (verifyIgnoredDeliveries)
                    {
                        var builds = candidateBuilds;
                        var replay = session.LastReplay.ToArray();
                        Assert.That(Deliver(3, 1, 14, true, through: 1, positionX: 3),
                            Is.EqualTo(LocalStateSyncCastResult.Ignored), "同一权威版本不得重复触发和解。");
                        Assert.That(Deliver(2, 1, 12, true),
                            Is.EqualTo(LocalStateSyncCastResult.Ignored), "迟到的旧版本不得覆盖已提交世界。");
                        Assert.That(candidateBuilds, Is.EqualTo(builds));
                        Assert.That(session.PublishedWorld, Is.SameAs(corrected));
                        Assert.That(session.LastReplay, Is.EqualTo(replay));
                        Assert.That(session.PendingCount, Is.EqualTo(1));
                        Assert.That(session.TerminalThrough, Is.EqualTo(1));
                        Assert.That(runtime.Simulation.RemoteDrivenLastTickedFrame, Is.EqualTo(14));
                        Assert.That(recovery.ResolveCommittedProjection().ExtractFull(actorId).PosX, Is.EqualTo(3f));
                        AssertProjected(18, 3f);
                    }

                    Assert.That(Deliver(4, 1, 16, false, positionX: 4), Is.EqualTo(LocalStateSyncCastResult.AuthorityOnly));
                    Assert.That(projection.TryGetProjection(out _, out _), Is.False);
                    Assert.That(runtime.Simulation.RemoteDrivenLastTickedFrame, Is.EqualTo(16));
                    Assert.That(recovery.ResolveCommittedProjection().ExtractFull(actorId).PosX, Is.EqualTo(4f));
                    Assert.That(session.TerminalThrough, Is.EqualTo(1));
                    Assert.That(session.PendingCount, Is.EqualTo(1));

                    Assert.That(Deliver(5, 0, 17, true, through: 2, positionX: 4),
                        Is.EqualTo(LocalStateSyncCastResult.Published), session.LastCandidateFailure?.ToString());
                    ReportTiming("resumed");
                    Assert.That(session.LastReplay.Select(step => (step.Tick, step.Input)),
                        Is.EqualTo(new (int, long?)[] { (18, null) }));
                    Assert.That(session.PendingCount, Is.Zero);
                    Assert.That(session.TerminalThrough, Is.EqualTo(2));
                    AssertProjected(18, 4f);
                    var resumed = session.PublishedWorld;
                    port.TickSimulationFrame(delta);
                    Assert.That(session.PublishedWorld, Is.SameAs(resumed));
                    Assert.That(runtime.Simulation.RemoteDrivenLastTickedFrame, Is.EqualTo(17));
                    AssertProjected(19, 4f);
                    return;

                    void AssertProjected(int tick, float position)
                    {
                        Assert.That(projection.TryGetProjection(out var producer, out var observedTick), Is.True);
                        Assert.That(observedTick, Is.EqualTo(tick));
                        Assert.That(producer.ExtractFull(actorId).PosX, Is.EqualTo(position));
                    }
                }

                recovery.HandleSnapshot(Snapshot(3, 1, 13));
                Assert.That(session.PublishedWorld, Is.Null);
                Assert.That(session.PendingCount, Is.EqualTo(correctPrediction ? 0 : 1));
                Assert.That(session.PublishedTick, Is.EqualTo(13));
                factoryFails = true;
                Assert.That(Deliver(4, 1, 13, true, through: 1), Is.EqualTo(LocalStateSyncCastResult.CandidateFailed));
                Assert.That(session.PublishedWorld, Is.Null);
                Assert.That(session.PendingCount, Is.Zero);
                factoryFails = false;
                Assert.That(Deliver(5, 0, 14, true, through: 1), Is.EqualTo(LocalStateSyncCastResult.Published),
                    session.LastCandidateFailure?.ToString());
                Assert.That(session.PublishedTick, Is.EqualTo(15));

                if (useHud) hud.SubmitHudSkillClick(3);
                recovery.BeginGeneration(new ControllableTransport(), null, context, in plan, delta,
                    _ => 0, () => false, _ => { }, () => { });
                Assert.That(recovery.HostedBattleCast, Is.Null);
                Assert.That(context.InputRuntime.UsesHostedStateSyncHud, Is.False);
                Assert.That(BattleHudInputSource.TryConsumeSkillClick(context, out _), Is.False);
                Assert.That(session.PublishedWorld, Is.Null);
                Assert.That(Deliver(6, 0, 16, true, through: 1), Is.EqualTo(LocalStateSyncCastResult.Ignored));
                port.TickSimulationFrame(delta);
                if (!useHud) Assert.That(reads, Is.EqualTo(new[] { 11, 12, 13, 14, 15 }));

                EntitasWorld CreateCandidate()
                {
                    candidateBuilds++;
                    if (factoryFails) return null;
                    measured = null;
                    var started = System.Diagnostics.Stopwatch.GetTimestamp();
                    var candidate = CreateWorld("hosted-candidate", configTrial,
                        onTiming == null ? null : profile => measured = profile);
                    var candidateActors = Resolve<MobaActorRegistry>(candidate);
                    if (candidateActors.TryGet(actorId, out var candidateActor)) replayHadHfsm = candidateActor.hasCharacterHfsm;
                    assemblyTime = System.Diagnostics.Stopwatch.GetTimestamp() - started;
                    return candidate;
                }

                void ReportTiming(string stage)
                {
                    if (!useHud) return;
                    Assert.That(session.LastRecoveryTiming.HasValue, Is.True);
                    var timing = session.LastRecoveryTiming.Value;
                    Assert.That(timing.Restore, Is.GreaterThanOrEqualTo(assemblyTime));
                    if (configTrial != null)
                    {
                        Assert.That(configTrial.Hits, stage == "initial" ? Is.Zero : Is.Positive);
                        Assert.That(configTrial.Fallbacks, Is.Zero);
                    }
                    if (onTiming != null)
                    {
                        var verification = configTrial?.LastVerificationTicks ?? 0;
                        Assert.That(measured, Is.Not.Null);
                        Assert.That(measured.Calls, Is.EqualTo(1));
                        Assert.That(measured.Elapsed, Is.GreaterThan(verification).And.LessThanOrEqualTo(assemblyTime));
                        if (configTrial != null && stage != "initial") Assert.That(verification, Is.Positive);
                        onTiming(new HostedConfigTiming(stage, verification, measured.Elapsed, assemblyTime, deliveryTime,
                            configTrial?.Hits ?? 0));
                        return;
                    }
                    var toMilliseconds = 1000d / System.Diagnostics.Stopwatch.Frequency;
                    TestContext.WriteLine($"{stage}: assembly={assemblyTime * toMilliseconds:F3}ms, " +
                        $"import={(timing.Restore - assemblyTime) * toMilliseconds:F3}ms, " +
                        $"replay={timing.Replay * toMilliseconds:F3}ms, ticks={timing.ReplayTicks}, " +
                        $"publish={timing.Publish * toMilliseconds:F3}ms, delivery={deliveryTime * toMilliseconds:F3}ms, " +
                        $"description_hits={configTrial?.Hits ?? 0}");
                }

                GatewayStateSyncSnapshot Snapshot(long revision, long baseline, int tick, float positionX = 0) => LocalFixedSnapshot(
                    stream, revision, baseline, tick, new[]
                    {
                        new GatewayStateSyncActorSnapshot(actorId, positionX, 0, 0, 0, 0, 0, 100, 100, 1,
                            (int)SpawnEntityKind.Character, 3003, 1),
                    });

                LocalStateSyncCastResult Deliver(long revision, long baseline, int tick, bool proved, long through = 0, float positionX = 0)
                {
                    var snapshot = Snapshot(revision, baseline, tick, positionX);
                    var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                    while (referenceTick < tick)
                    {
                        referenceTick++;
                        ((FrameTime)Resolve<IFrameTime>(reference)).StepTo(new FrameIndex(referenceTick), delta);
                        reference.Tick(delta);
                    }
                    if (!characterCuts.TryGetValue(tick, out var characterCut))
                    {
                        Assert.That(referenceTick, Is.EqualTo(tick));
                        characterCut = LocalStateSyncCharacterHfsmCut.Capture(reference.Services, tick, new[] { actorId });
                        characterCuts.Add(tick, characterCut);
                    }
                    var coverage = LocalStateSyncBattleCastCoverage.Settled(in stamp, characterCut);
                    var started = System.Diagnostics.Stopwatch.GetTimestamp();
                    var result = feature.DeliverHostedLocalBattleSnapshot(session, in snapshot, in stamp, in economy,
                        proved ? new LocalStateSyncCastTerminalProof(in stamp, through) : null, in coverage);
                    deliveryTime = System.Diagnostics.Stopwatch.GetTimestamp() - started;
                    return result;
                }

                LocalStateSyncCastSlot Slot(int number)
                {
                    var slot = actor.skillLoadout.ActiveSkills[number - 1];
                    return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, 0, 0);
                }
            }
            finally
            {
                inputFeature.OnDetach(in phase);
                recovery.Dispose();
                runtime.Simulation.DisposeRemoteDrivenWorld();
                runtime.Replication.Dispose();
                BattleContext.Return(context);
            }

            EntitasWorld CreateWorld(string id, LocalCandidateConfigDescriptionReuse reuse = null,
                Action<MeasuredConfigLoadProfile> observeProfile = null)
            {
                var options = SessionMobaWorldBootstrapFactory.CreateWorldOptions(candidatePlan, new WorldId(id));
                new MobaBattleWorldBlueprint().Configure(options);
                if (observeProfile != null)
                {
                    options.ServiceBuilder.Register<IMobaConfigLoadProfile>(WorldLifetime.Singleton, services =>
                    {
                        var loader = services.Resolve<ITextAssetLoader>();
                        var profile = new MeasuredConfigLoadProfile(reuse?.CreateProfile(loader) ??
                            new LubanGroupsMobaConfigLoadProfile(loader));
                        observeProfile(profile);
                        return profile;
                    });
                }
                else if (reuse != null)
                    options.ServiceBuilder.Register<IMobaConfigLoadProfile>(WorldLifetime.Singleton,
                        services => reuse.CreateProfile(services.Resolve<ITextAssetLoader>()));
                var world = new EntitasWorld(options);
                try { world.Initialize(); return world; }
                catch { world.Dispose(); throw; }
            }
        }

        /// <summary>
        /// 确认伤害只随已提交的权威 Tick 展示一次，不依赖预测候选恢复成功。
        /// </summary>
        [Test]
        public void HostedLocalStateSync_PresentsOnlyCommittedDamageOnce()
        {
            const int actorId = 7;
            var inputGeneration = Guid.NewGuid();
            var snapshotStream = Guid.NewGuid();
            var damageStream = Guid.NewGuid();
            var plan = CreateLocalProofPlan(scoped: true);
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, worlds, inputGeneration);
            fixture.Context.Plan = plan;
            fixture.BeginGeneration(plan: plan);
            var recovery = fixture.Runtime;
            var scope = new LocalStateSyncCastScope(recovery.LocalReplayGeneration, 1, snapshotStream,
                inputGeneration, actorId, actorId, 1);
            var session = recovery.AttachLocalBattleCast(in scope, 1f / 30, () => null);
            recovery.BindHostedBattleCast(session, _ => default);
            var economy = new LocalStateSyncCastEconomy(0, new LocalStateSyncCastSlot(1, 10, 1, 0, 0),
                new LocalStateSyncCastSlot(2, 20, 1, 0, 0));
            var presentation = new EntityWorld();
            fixture.Context.EntityWorld = presentation;
            var vfxRoot = presentation.Create("state-sync-confirmed-damage");
            var root = new GameObject("StateSyncConfirmedDamageTest");
            var hierarchy = root.AddComponent<BattleViewHierarchyRoot>().Manager;
            var texts = new BattleFloatingTextSystem(new BattleWorldFloatingTextFactory(hierarchy));
            try
            {
                var sink = new BattleViewEventSink(fixture.Context, new BattleEntityQuery(presentation, new BattleEntityLookup()),
                    null, null, vfxRoot, texts, null);
                recovery.BindHostedConfirmedDamage(session, damageStream, sink.OnConfirmedStateSyncDamage,
                    () => sink.SetConfirmedStateSyncDamage(false));
                sink.SetConfirmedStateSyncDamage(true);
                var activeTexts = hierarchy.GetCategoryRoot(BattleViewCategory.ActiveFloatingText);
                var damage = new DamageEventData(99, actorId, 0, 0, 36, 64, false);
                var entry = new LocalStateSyncConfirmedDamage(damageStream, 1, 11, 1, in damage);
                Assert.That(recovery.DeliverHostedConfirmedDamage(session, in entry), Is.False);
                Assert.That(Commit(1, 0, 10, 100), Is.EqualTo(LocalStateSyncCastResult.CandidateFailed));
                sink.OnDamageResult(new DamageResult { TargetActorId = actorId, Value = 36 });
                sink.OnDamageEventSnapshot(null, new[] { damage });
                Assert.That(recovery.DeliverHostedConfirmedDamage(session, in entry), Is.False);
                Assert.That(activeTexts.childCount, Is.Zero);

                Assert.That(Commit(2, 1, 11, 64), Is.EqualTo(LocalStateSyncCastResult.CandidateFailed));
                Assert.That(session.AuthorityTick, Is.EqualTo(11));
                Assert.That(session.HasPrediction, Is.False);
                Assert.That(activeTexts.childCount, Is.Zero);
                Assert.That(recovery.DeliverHostedConfirmedDamage(session, in entry), Is.True);
                Assert.That(activeTexts.childCount, Is.EqualTo(1));
                Assert.That(activeTexts.GetChild(0).GetComponent<TextMesh>().text, Is.EqualTo("-36"));
                Assert.That(recovery.DeliverHostedConfirmedDamage(session, in entry), Is.False);

                var wrongLifetime = new LocalStateSyncConfirmedDamage(damageStream, 2, 11, 2, in damage);
                var repeatedSequence = new LocalStateSyncConfirmedDamage(damageStream, 2, 11, 1, in damage);
                Assert.That(recovery.DeliverHostedConfirmedDamage(session, in wrongLifetime), Is.True);
                Assert.That(recovery.DeliverHostedConfirmedDamage(session, in repeatedSequence), Is.False);
                sink.OnDamageEventSnapshot(null, new[] { damage });
                Assert.That(activeTexts.childCount, Is.EqualTo(1));
            }
            finally
            {
                texts.Clear();
                UnityEngine.Object.DestroyImmediate(root);
            }

            LocalStateSyncCastResult Commit(long revision, long baseline, int tick, float hp)
            {
                var snapshot = LocalFixedSnapshot(snapshotStream, revision, baseline, tick,
                    new[] { ActorSnapshot(actorId, 1, hp: hp) });
                var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                var coverage = LocalStateSyncBattleCastCoverage.Settled(in stamp);
                return recovery.CommitLocalBattleCastSnapshot(session, in snapshot, in stamp, in economy,
                    new LocalStateSyncCastTerminalProof(in stamp, 0), in coverage);
            }
        }

        [Test]
        public void LocalTypedStateSync_BattleCastUsesCommittedOwnerAndDoesNotUndoCommitOnFactoryFailure()
        {
            const int actorId = 7;
            var inputGeneration = Guid.NewGuid();
            var stream = Guid.NewGuid();
            var plan = CreateLocalProofPlan(scoped: true);
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, worlds, inputGeneration);
            fixture.BeginGeneration(plan: plan);
            var scope = new LocalStateSyncCastScope(fixture.Runtime.LocalReplayGeneration, 1, stream,
                inputGeneration, actorId, actorId, 1);
            var creations = 0;
            var session = fixture.Runtime.AttachLocalBattleCast(in scope, 1f / 30, () => { creations++; return null; });
            var snapshot = LocalFixedSnapshot(stream, 1, 0, 10, new[] { ActorSnapshot(actorId, 42f, hp: 64f) });
            var stamp = new LocalStateSyncCastStamp(in scope, 10, 1);
            var economy = new LocalStateSyncCastEconomy(0, new LocalStateSyncCastSlot(1, 10, 1, 0, 0),
                new LocalStateSyncCastSlot(2, 20, 1, 0, 0));
            var proof = new LocalStateSyncCastTerminalProof(in stamp, 0);
            var coverage = LocalStateSyncBattleCastCoverage.Settled(in stamp);

            Assert.That(fixture.Runtime.CommitLocalBattleCastSnapshot(session, in snapshot, in stamp, in economy, proof, in coverage),
                Is.EqualTo(LocalStateSyncCastResult.CandidateFailed));
            Assert.That(Resolve<IFrameTime>(fixture.PlaybackWorld).Frame.Value, Is.EqualTo(10));
            var actors = Resolve<MobaActorRegistry>(fixture.PlaybackWorld);
            Assert.That(actors.TryGet(actorId, out var actor), Is.True);
            Assert.That(MobaActorResourceReader.TryRead(actor, ResourceType.Hp, 0, out var hp, out var maxHp), Is.True);
            Assert.That(hp, Is.EqualTo(64f));
            Assert.That(maxHp, Is.EqualTo(100f));
            var projection = fixture.Runtime.ResolveCommittedProjection();
            Assert.That(projection.ExtractFull(actorId).Hp, Is.EqualTo(64f));
            Assert.That(session.Observation.Position.X, Is.EqualTo(42f));
            Assert.That(session.HasPrediction, Is.False);
            Assert.That(session.LastReplay, Is.Empty);
            Assert.That(fixture.Runtime.CommitLocalBattleCastSnapshot(session, in snapshot, in stamp, in economy, proof, in coverage),
                Is.EqualTo(LocalStateSyncCastResult.Ignored));
            Assert.That(creations, Is.EqualTo(1));

            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(stream, 2, 1, 11, new[] { ActorSnapshot(actorId, 43f, hp: 27f) }));
            Assert.That(Resolve<IFrameTime>(fixture.PlaybackWorld).Frame.Value, Is.EqualTo(11));
            Assert.That(actors.TryGet(actorId, out var updatedActor), Is.True);
            Assert.That(updatedActor, Is.SameAs(actor));
            Assert.That(projection.ExtractFull(actorId).Hp, Is.EqualTo(27f));
            Assert.That(projection.ExtractFull(actorId).HpMax, Is.EqualTo(100f));
            Assert.That(creations, Is.EqualTo(1));
        }

        [TestCase(false, false, false)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, false, true)]
        public void LocalTypedStateSync_BattleCastMissingOrStaleCoverageKeepsAuthorityAndInput(
            bool useStaleSettledCoverage, bool missingMovement, bool missingProjectile)
        {
            const int actorId = 7;
            var inputGeneration = Guid.NewGuid();
            var stream = Guid.NewGuid();
            var plan = CreateLocalProofPlan(scoped: true);
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, worlds, inputGeneration);
            fixture.BeginGeneration(plan: plan);
            var scope = new LocalStateSyncCastScope(fixture.Runtime.LocalReplayGeneration, 1, stream,
                inputGeneration, actorId, actorId, 1);
            var creations = 0;
            var session = fixture.Runtime.AttachLocalBattleCast(in scope, 1f / 30, () => { creations++; return null; },
                movementEnabled: missingMovement, projectileMask: missingProjectile ? 1 << 24 : 0);
            var economy = new LocalStateSyncCastEconomy(0, new LocalStateSyncCastSlot(1, 10, 1, 0, 0),
                new LocalStateSyncCastSlot(2, 20, 1, 0, 0));
            var baseline = LocalFixedSnapshot(stream, 1, 0, 10, new[] { ActorSnapshot(actorId, 10f) });
            var baselineStamp = new LocalStateSyncCastStamp(in scope, 10, 1);
            var baselineCoverage = LocalStateSyncBattleCastCoverage.Settled(in baselineStamp);
            Assert.That(fixture.Runtime.CommitLocalBattleCastSnapshot(session, in baseline, in baselineStamp, in economy, null, in baselineCoverage),
                Is.EqualTo(LocalStateSyncCastResult.AuthorityOnly));
            Assert.That(missingMovement ? session.AdvanceMovement(11, 1, 1f, 0f) : session.Advance(11, LocalCastPress(11, 1)),
                Is.True);
            Assert.That(session.Advance(12, LocalCastPress(12, 2)), Is.True);

            var snapshot = LocalFixedSnapshot(stream, 2, 1, 11, new[] { ActorSnapshot(actorId, 42f) });
            var stamp = new LocalStateSyncCastStamp(in scope, 11, 2);
            var terminal = new LocalStateSyncCastTerminalProof(in stamp, 1);
            var coverage = missingMovement || missingProjectile ? LocalStateSyncBattleCastCoverage.Settled(in stamp) :
                useStaleSettledCoverage ? baselineCoverage : default;
            Assert.That(fixture.Runtime.CommitLocalBattleCastSnapshot(session, in snapshot, in stamp, in economy, terminal, in coverage),
                Is.EqualTo(LocalStateSyncCastResult.AuthorityOnly));
            Assert.That(Resolve<IFrameTime>(fixture.PlaybackWorld).Frame.Value, Is.EqualTo(11));
            Assert.That(session.Observation.Position.X, Is.EqualTo(42f));
            Assert.That(session.PublishedTick, Is.EqualTo(11));
            Assert.That(session.HasPrediction, Is.False);
            Assert.That(session.LastReplay, Is.Empty);
            Assert.That(session.PendingCount, Is.EqualTo(2));
            Assert.That(session.TerminalThrough, Is.Zero);
            Assert.That(creations, Is.Zero);

            var correctCoverage = LocalStateSyncBattleCastCoverage.Settled(in stamp);
            Assert.That(fixture.Runtime.CommitLocalBattleCastSnapshot(session, in snapshot, in stamp, in economy, terminal, in correctCoverage),
                Is.EqualTo(LocalStateSyncCastResult.Ignored));
            Assert.That(session.PendingCount, Is.EqualTo(2));
            Assert.That(creations, Is.Zero);
        }

        /// <summary>
        /// 已发布候选释放异常不阻塞权威提交或输入终结，也不在同轮启动新候选。
        /// </summary>
        [Test]
        public void LocalTypedStateSync_ResumesAfterPublishedCandidateReleaseFails()
        {
            const int actorId = 7;
            var inputGeneration = Guid.NewGuid();
            var stream = Guid.NewGuid();
            var plan = CreateLocalProofPlan(scoped: true);
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, worlds, inputGeneration);
            fixture.BeginGeneration(plan: plan);
            var scope = new LocalStateSyncCastScope(fixture.Runtime.LocalReplayGeneration, 1, stream,
                inputGeneration, actorId, actorId, 1);
            var releaseFailure = new InvalidOperationException("测试：已发布候选释放异常。");
            var original = new TrackingCastDomain(disposalFailure: releaseFailure);
            var replacement = new TrackingCastDomain();
            var domains = new Queue<TrackingCastDomain>(new[] { original, replacement });
            var session = fixture.Runtime.AttachLocalCast<int, int>(in scope, () => domains.Dequeue());

            Assert.That(Deliver(1, 0, 10, 100, 0), Is.EqualTo(LocalStateSyncCastResult.Published));
            Assert.That(session.Advance(11, LocalCastPress(11, 1)), Is.True);
            Assert.That(session.Advance(12, null), Is.True);
            Assert.That(session.Advance(13, LocalCastPress(13, 2)), Is.True);

            Assert.That(Deliver(2, 1, 11, 110, 1), Is.EqualTo(LocalStateSyncCastResult.CandidateFailed));
            var clock = Resolve<IFrameTime>(fixture.PlaybackWorld);
            Assert.That(clock.Frame.Value, Is.EqualTo(11));
            Assert.That(session.HasPrediction, Is.False);
            Assert.That(session.Observation, Is.EqualTo(110));
            Assert.That(session.PublishedTick, Is.EqualTo(11));
            Assert.That(session.LastReplay, Is.Empty);
            Assert.That(session.LastCandidateFailure, Is.SameAs(releaseFailure));
            Assert.That(session.TerminalThrough, Is.EqualTo(1));
            Assert.That(session.PendingCount, Is.EqualTo(1));
            Assert.That(original.DisposalCount, Is.EqualTo(1));
            Assert.That(domains, Has.Count.EqualTo(1));

            Assert.That(Deliver(2, 1, 11, 110, 1), Is.EqualTo(LocalStateSyncCastResult.Ignored));
            Assert.That(session.Advance(14, null), Is.True);
            Assert.That(session.Observation, Is.EqualTo(110));
            Assert.That(Deliver(3, 1, 12, 120, 1), Is.EqualTo(LocalStateSyncCastResult.Published));
            Assert.That(session.LastCandidateFailure, Is.Null);
            Assert.That(session.LastReplay.Select(step => (step.Tick, step.Input)), Is.EqualTo(
                new (int, long?)[] { (13, 2), (14, null) }));
            Assert.That(session.Observation, Is.EqualTo(131));
            Assert.That(Deliver(1, 0, 10, 100, 0), Is.EqualTo(LocalStateSyncCastResult.Ignored));
            Assert.That(session.Advance(15, null), Is.True);
            Assert.That(session.Observation, Is.EqualTo(132));
            Assert.That(replacement.Steps, Is.EqualTo(new[] { (13, true), (14, false), (15, false) }));
            Assert.That(original.DisposalCount, Is.EqualTo(1));
            Assert.That(clock.Frame.Value, Is.EqualTo(12));

            LocalStateSyncCastResult Deliver(long revision, long baseline, int tick, int state, long through)
            {
                var snapshot = LocalFixedSnapshot(stream, revision, baseline, tick, new[] { ActorSnapshot(actorId, tick) });
                var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, state, state);
                return fixture.Runtime.CommitLocalCastSnapshot(session, in snapshot, in anchor,
                    new LocalStateSyncCastTerminalProof(in stamp, through));
            }
        }

        /// <summary>
        /// 断线或基线失配立即撤下候选；全量提交前不能由旧增量恢复预测。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void LocalTypedStateSync_PausesCastUntilNewFullBaselineCommits(bool reconnect)
        {
            const int actorId = 7;
            var inputGeneration = Guid.NewGuid();
            var stream = Guid.NewGuid();
            var plan = CreateLocalProofPlan(scoped: true);
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, worlds, inputGeneration);
            fixture.BeginGeneration(plan: plan);
            var generation = fixture.Runtime.LocalReplayGeneration;
            var scope = new LocalStateSyncCastScope(generation, 1, stream, inputGeneration, actorId, actorId, 1);
            var original = new TrackingCastDomain();
            var replacement = new TrackingCastDomain();
            var domains = new Queue<TrackingCastDomain>(new[] { original, replacement });
            var session = fixture.Runtime.AttachLocalCast<int, int>(in scope, () => domains.Dequeue());

            Assert.That(Deliver(1, 0, 10, 100, 0), Is.EqualTo(LocalStateSyncCastResult.Published));
            Assert.That(session.Advance(11, LocalCastPress(11, 1)), Is.True);
            Assert.That(session.Advance(12, null), Is.True);
            Assert.That(session.Advance(13, LocalCastPress(13, 2)), Is.True);
            Assert.That(session.Observation, Is.EqualTo(121));
            var clock = Resolve<IFrameTime>(fixture.PlaybackWorld);
            fixture.Transport.EnqueuePendingFullStateRequest().SetResult(false);

            if (reconnect)
            {
                fixture.Runtime.HandleConnectionClosed();
                AssertSuspended();
                Assert.That(Deliver(2, 0, 12, 120, 1), Is.EqualTo(LocalStateSyncCastResult.Ignored));
                Assert.That(clock.Frame.Value, Is.EqualTo(10));
                fixture.Runtime.HandleConnectionEstablished();
            }
            else
            {
                fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(stream, 3, 2, 12,
                    new[] { ActorSnapshot(actorId, 12f) }));
            }

            AssertSuspended();
            Assert.That(fixture.Runtime.LocalReplayGeneration, Is.EqualTo(generation));
            Assert.That(fixture.Transport.FullStateRequests, Has.Count.EqualTo(1));
            Assert.That(fixture.Runtime.PendingStateImport, Is.True);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.False);
            Assert.That(Deliver(4, 1, 13, 130, 2), Is.EqualTo(LocalStateSyncCastResult.Ignored));
            Assert.That(session.Advance(14, null), Is.True);
            AssertSuspended();
            Assert.That(clock.Frame.Value, Is.EqualTo(10));

            Assert.That(Deliver(5, 0, 12, 120, 1), Is.EqualTo(LocalStateSyncCastResult.Published));
            Assert.That(fixture.Runtime.PendingStateImport, Is.False);
            Assert.That(fixture.Context.CanSubmitGameplayInput, Is.True);
            var recoveredClock = Resolve<IFrameTime>(fixture.PlaybackWorld);
            if (reconnect) Assert.That(recoveredClock, Is.Not.SameAs(clock));
            Assert.That(recoveredClock.Frame.Value, Is.EqualTo(12));
            Assert.That(session.TerminalThrough, Is.EqualTo(1));
            Assert.That(session.PendingCount, Is.EqualTo(1));
            Assert.That(session.PublishedTick, Is.EqualTo(14));
            Assert.That(session.LastReplay.Select(step => (step.Tick, step.Input)), Is.EqualTo(
                new (int, long?)[] { (13, 2), (14, null) }));
            Assert.That(session.Observation, Is.EqualTo(131));
            Assert.That(session.Advance(15, null), Is.True);
            Assert.That(session.Observation, Is.EqualTo(132));
            Assert.That(replacement.Steps, Is.EqualTo(new[] { (13, true), (14, false), (15, false) }));
            Assert.That(recoveredClock.Frame.Value, Is.EqualTo(12));

            void AssertSuspended()
            {
                Assert.That(session.HasPrediction, Is.False);
                Assert.That(session.PublishedTick, Is.EqualTo(10));
                Assert.That(session.Observation, Is.EqualTo(100));
                Assert.That(session.LastReplay, Is.Empty);
                Assert.That(session.TerminalThrough, Is.Zero);
                Assert.That(session.PendingCount, Is.EqualTo(2));
                Assert.That(original.DisposalCount, Is.EqualTo(1));
                Assert.That(original.Steps, Has.Count.EqualTo(3));
                Assert.That(domains, Has.Count.EqualTo(1));
            }

            LocalStateSyncCastResult Deliver(long revision, long baseline, int tick, int state, long through)
            {
                var snapshot = LocalFixedSnapshot(stream, revision, baseline, tick, new[] { ActorSnapshot(actorId, tick) });
                var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, state, state);
                return fixture.Runtime.CommitLocalCastSnapshot(session, in snapshot, in anchor,
                    new LocalStateSyncCastTerminalProof(in stamp, through));
            }
        }

        private static SkillInputEvent LocalCastPress(int tick, long sequence) =>
            new SkillInputEvent(1, SkillInputPhase.Press, targetFrame: tick, inputSequence: sequence);

        private sealed class TrackingCastDomain : ILocalStateSyncCastWorld<int, int>
        {
            private readonly Func<int, bool> _tryAdvance;
            private readonly Exception _disposalFailure;
            private readonly Action _onDispose;
            private int _state;

            internal TrackingCastDomain(Func<int, bool> tryAdvance = null, Exception disposalFailure = null, Action onDispose = null)
            {
                _tryAdvance = tryAdvance;
                _disposalFailure = disposalFailure;
                _onDispose = onDispose;
            }

            internal List<(int Tick, bool Press)> Steps { get; } = new();
            internal int DisposalCount { get; private set; }

            public void Restore(int anchor) => _state = anchor;

            public bool TryStep(int tick, SkillInputEvent? input, out string rejection)
            {
                var press = input.HasValue;
                Steps.Add((tick, press));
                _state += press ? 10 : 1;
                rejection = null;
                return _tryAdvance?.Invoke(tick) ?? true;
            }

            public int Read() => _state;
            public void Dispose()
            {
                DisposalCount++;
                _onDispose?.Invoke();
                if (_disposalFailure != null) throw _disposalFailure;
            }
        }

        private static GatewayStateSyncMovementProof MovementProof(Guid input, Guid stream, long revision, long baseline, int tick) =>
            new GatewayStateSyncMovementProof(input, 1, 1, stream, revision, baseline, tick, 1, 7, 1,
                10f, 0f, 0f, 0f, 0f, 0f, 1f, 0f, 1f, 5f, true, true);

        [Test]
        public void LocalTypedStateSync_ExplicitRemovalRetiresProjectileBeforeLaterCreation()
        {
            const int owner = 7101, projectile = 7102, laterProjectile = 7103;
            var plan = CreateLocalProofPlan();
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, worlds);
            fixture.BeginGeneration(plan: plan);
            var stream = Guid.NewGuid();
            var ownerState = ActorSnapshot(owner, 1f);
            var projectileState = ActorSnapshot(projectile, 2f, SpawnEntityKind.Projectile);

            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(stream, 1, 0, 10, new[] { ownerState, projectileState }));
            var projection = fixture.Runtime.ResolveCommittedProjection();
            Assert.That(projection.ExtractFull(projectile).ActorId, Is.EqualTo(projectile));
            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(stream, 2, 1, 11, Array.Empty<GatewayStateSyncActorSnapshot>()));
            AssertProjectedActors(fixture, owner, projectile);

            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(stream, 4, 1, 13,
                Array.Empty<GatewayStateSyncActorSnapshot>(), new[] { projectile }));
            AssertProjectedActors(fixture, owner);
            Assert.That(projection.ExtractSpawn(projectile).ActorId, Is.Zero);

            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(stream, 3, 1, 12, new[] { projectileState }));
            Assert.That(Resolve<IFrameTime>(fixture.PlaybackWorld).Frame.Value, Is.EqualTo(13));
            AssertProjectedActors(fixture, owner);

            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(stream, 5, 1, 14,
                new[] { ActorSnapshot(laterProjectile, 3f, SpawnEntityKind.Projectile) }, new[] { projectile }));
            Assert.That(Resolve<IFrameTime>(fixture.PlaybackWorld).Frame.Value, Is.EqualTo(14));
            AssertProjectedActors(fixture, owner, laterProjectile);
            Assert.That(projection.ExtractFull(projectile).ActorId, Is.Zero);
            Assert.That(projection.ExtractFull(laterProjectile).ActorId, Is.EqualTo(laterProjectile));
        }

        /// <summary>
        /// 在同一权威提交中验证混合名单变化；未更新的基线成员不能被误删。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void LocalTypedStateSync_CommitsMixedRosterInOneDelivery(bool incremental)
        {
            const int owner = 7201, retained = 7202, retired = 7203, retiredProjectile = 7204;
            const int added = 7205, addedProjectile = 7206;
            var plan = CreateLocalProofPlan();
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var worlds = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, worlds);
            fixture.BeginGeneration(plan: plan);
            var stream = Guid.NewGuid();
            var retainedRow = ActorSnapshot(retained, 2f);
            var retiredRow = ActorSnapshot(retired, 3f);
            var retiredFlight = ActorSnapshot(retiredProjectile, 4f, SpawnEntityKind.Projectile);
            var baseline = new[] { ActorSnapshot(owner, 1f), retainedRow, retiredRow, retiredFlight };
            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(stream, 1, 0, 10, baseline));
            var world = fixture.PlaybackWorld;
            var actors = Resolve<MobaActorRegistry>(world);
            var projection = fixture.Runtime.ResolveCommittedProjection();
            AssertRoster(owner, retained, retired, retiredProjectile);
            Assert.That(actors.TryGet(owner, out var previousOwner), Is.True);
            Assert.That(actors.TryGet(retained, out var previousRetained), Is.True);
            var ownerVersion = actors.GetEntityVersion(owner);
            var retainedVersion = actors.GetEntityVersion(retained);

            var updatedOwner = ActorSnapshot(owner, 11f);
            var newActor = ActorSnapshot(added, 5f);
            var newProjectile = ActorSnapshot(addedProjectile, 6f, SpawnEntityKind.Projectile);
            var complete = new[] { updatedOwner, retainedRow, newActor, newProjectile };
            var mixed = incremental
                ? LocalFixedSnapshot(stream, 3, 1, 12, new[] { updatedOwner, newActor, newProjectile },
                    new[] { retired, retiredProjectile })
                : LocalFixedSnapshot(stream, 3, 0, 12, complete);
            fixture.Runtime.HandleSnapshot(mixed);
            Assert.That(fixture.PlaybackWorld, Is.SameAs(world));
            Assert.That(Resolve<IFrameTime>(world).Frame.Value, Is.EqualTo(12));
            Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(12));
            AssertRoster(owner, retained, added, addedProjectile);
            Assert.That(actors.TryGet(owner, out var currentOwner), Is.True);
            Assert.That(actors.TryGet(retained, out var currentRetained), Is.True);
            Assert.That(currentOwner, Is.SameAs(previousOwner));
            Assert.That(currentRetained, Is.SameAs(previousRetained));
            Assert.That(actors.MatchesEntityVersion(owner, ownerVersion), Is.True);
            Assert.That(actors.MatchesEntityVersion(retained, retainedVersion), Is.True);
            AssertPosition(actors, owner, 11f);
            AssertPosition(actors, retained, 2f);
            AssertPosition(actors, added, 5f);
            AssertPosition(actors, addedProjectile, 6f);
            foreach (var actorId in new[] { retired, retiredProjectile })
            {
                Assert.That(actors.TryGet(actorId, out var retiring), Is.True);
                Assert.That(retiring.hasActorDespawnRequest, Is.True);
                Assert.That(projection.ExtractSpawn(actorId).ActorId, Is.Zero);
                Assert.That(projection.ExtractFull(actorId).ActorId, Is.Zero);
            }

            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(stream, 2, 0, 11, baseline));
            Assert.That(Resolve<IFrameTime>(world).Frame.Value, Is.EqualTo(12));
            AssertRoster(owner, retained, added, addedProjectile);
            fixture.Runtime.HandleSnapshot(LocalFixedSnapshot(stream, 4, 0, 13, complete));
            Assert.That(Resolve<IFrameTime>(world).Frame.Value, Is.EqualTo(13));
            AssertRoster(owner, retained, added, addedProjectile);

            void AssertRoster(params int[] ids)
            {
                var rows = new List<ActorProjectionData>();
                projection.ExtractAll(rows);
                Assert.That(rows.Select(row => row.ActorId), Is.EqualTo(ids));
                AssertProjectedActors(fixture, ids);
            }
        }

        /// <summary>
        /// 以真实私有装配验证 07 的失败撤轨、同代退场隔离及旧代候选失效。
        /// </summary>
        [TestCase("missing-description")]
        [TestCase("retired-id")]
        [TestCase("late-generation")]
        public void HostedLocalStateSync_RosterReplacementFailureBoundaries(string failure)
        {
            const int hero = 3003, firstSlot = 2, anchorTick = 12, headTick = 14;
            const float delta = 1f / 30;
            var loadouts = new[] { Loadout(1, 1, 100), Loadout(2, 2, 103), Loadout(3, 2, 107), Loadout(4, 2, 110) };
            var plan = CreateLocalProofPlan(scoped: true);
            var inputGeneration = Guid.NewGuid();
            using var logic = CreateUnstartedLogicSession(plan.World.WorldId);
            using var installer = new LocalTypedWorldInstaller();
            using var fixture = new Fixture(logic, installer, inputGeneration);
            fixture.Context.Plan = plan;
            fixture.AttachStateSyncTransport(in plan, () => { });
            var recovery = fixture.Runtime;
            using var reference = Build("reference");
            using var originalReference = Build("original-reference");
            var registry = Resolve<MobaActorRegistry>(reference);
            var initialIds = registry.CopyActorIdsInOrder().ToArray();
            var ownerId = initialIds[0];
            var retiringId = initialIds[1];
            var stream = Guid.NewGuid();
            var originalScope = new LocalStateSyncCastScope(recovery.LocalReplayGeneration, 1, stream, inputGeneration,
                1, ownerId, 1);
            var builds = 0;
            var replaceGeneration = false;
            EntitasWorld lateCandidate = null;
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> nextSession = null;
            var session = Attach(in originalScope);
            Step(reference, 1);
            Step(originalReference, 1);
            Assert.That(Deliver(session, reference, 1, 1, retiringId, loadouts[1], 0), Is.EqualTo(LocalStateSyncCastResult.Published),
                session.LastCandidateFailure?.ToString());
            var initialCandidate = PublishedWorld(session);

            for (var tick = 2; tick < anchorTick; tick++)
            {
                if (tick == anchorTick - 1) Retire(retiringId);
                Step(reference, tick);
                recovery.TickHostedBattleCast();
            }
            var replacementId = Spawn(loadouts[2]);
            Step(reference, anchorTick);
            while (session.ClockTick < headTick)
            {
                var before = session.ClockTick;
                recovery.TickHostedBattleCast();
                Assert.That(session.ClockTick, Is.EqualTo(before + 1));
            }
            Assert.That(session.PendingCount, Is.EqualTo(2));
            Assert.That(PublishedWorld(session), Is.SameAs(initialCandidate));
            AssertCommitted(initialIds);

            replaceGeneration = failure == "late-generation";
            var result = Deliver(session, reference, anchorTick, 2, replacementId, loadouts[2],
                failure == "retired-id" ? (long?)null : 1, describe: failure != "missing-description");
            if (failure == "late-generation")
            {
                Assert.That(result, Is.EqualTo(LocalStateSyncCastResult.Ignored), session.LastCandidateFailure?.ToString());
                Assert.That(lateCandidate, Is.Not.Null);
                Assert.That(lateCandidate.Contexts, Is.Null, "换代后完成的私有候选必须释放。");
                Assert.That(initialCandidate.Contexts, Is.Null);
                Assert.That(session.HasPrediction, Is.False);
                Assert.That(session.LastReplay, Is.Empty);
                Assert.That(recovery.HostedBattleCast, Is.SameAs(nextSession));
                Assert.That(nextSession.Scope.Generation, Is.Not.EqualTo(originalScope.Generation));
                Assert.That(nextSession.HasPrediction, Is.False);
                Assert.That(builds, Is.EqualTo(2));
                var nextTick = anchorTick + 1;
                Step(reference, nextTick);
                Assert.That(Deliver(nextSession, reference, nextTick, 1, replacementId, loadouts[2], 0),
                    Is.EqualTo(LocalStateSyncCastResult.Published), nextSession.LastCandidateFailure?.ToString());
                Assert.That(nextSession.PublishedTick, Is.EqualTo(nextTick));
                var current = PublishedWorld(nextSession);
                for (var tick = 2; tick <= headTick; tick++) Step(originalReference, tick);
                Assert.That(Deliver(session, originalReference, headTick, 3, retiringId, loadouts[1], 1),
                    Is.EqualTo(LocalStateSyncCastResult.Ignored));
                Assert.That(builds, Is.EqualTo(3));
                Assert.That(nextSession.AuthorityTick, Is.EqualTo(nextTick));
                Assert.That(fixture.Replication.SnapshotAdmission.LastAcceptedFrame, Is.EqualTo(nextTick));
                AssertCommitted(ownerId, replacementId);
                recovery.TickHostedBattleCast();
                Assert.That(nextSession.PublishedTick, Is.EqualTo(headTick));
                Assert.That(PublishedWorld(nextSession), Is.SameAs(current));
                return;
            }

            AssertAuthorityOnly(result, anchorTick, replacementId);
            Assert.That(initialCandidate.Contexts, Is.Null);
            var recoveredId = replacementId;
            var recoveredLoadout = loadouts[2];
            if (failure == "retired-id")
            {
                for (var tick = 2; tick <= headTick; tick++) Step(originalReference, tick);
                AssertAuthorityOnly(Deliver(session, originalReference, headTick, 3, retiringId, loadouts[1], 2), headTick, retiringId);
                Retire(replacementId);
                Step(reference, anchorTick + 1);
                recoveredLoadout = loadouts[3];
                recoveredId = Spawn(recoveredLoadout);
            }
            var recoveryTick = failure == "retired-id" ? 15 : headTick;
            for (var tick = Resolve<IFrameTime>(reference).Frame.Value + 1; tick <= recoveryTick; tick++) Step(reference, tick);
            Assert.That(Deliver(session, reference, recoveryTick, 4, recoveredId, recoveredLoadout, 2),
                Is.EqualTo(LocalStateSyncCastResult.Published), session.LastCandidateFailure?.ToString());
            Assert.That(builds, Is.EqualTo(2));
            Assert.That(session.TerminalThrough, Is.EqualTo(2));
            Assert.That(session.PendingCount, Is.Zero);
            Assert.That(session.PublishedTick, Is.EqualTo(recoveryTick));
            AssertCommitted(ownerId, recoveredId);
            var published = PublishedWorld(session);
            Assert.That(Resolve<MobaActorRegistry>(published).CopyActorIdsInOrder(), Is.EqualTo(new[] { ownerId, recoveredId }));
            recovery.TickHostedBattleCast();
            Assert.That(session.PublishedTick, Is.EqualTo(recoveryTick + 1));
            Assert.That(PublishedWorld(session), Is.SameAs(published));
            Assert.That(session.AuthorityTick, Is.EqualTo(recoveryTick));

            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> Attach(in LocalStateSyncCastScope scope)
            {
                var attached = recovery.AttachLocalBattleCast(in scope, delta, () => throw new InvalidOperationException(),
                    createEmptyRosterWorld: CreateCandidate);
                recovery.BindHostedBattleCast(attached, tick => (tick is 12 or 13 ? new SkillInputEvent(firstSlot, SkillInputPhase.Press,
                    targetFrame: tick, inputSequence: tick - 11) : (SkillInputEvent?)null, null));
                return attached;
            }

            EntitasWorld CreateCandidate()
            {
                var world = Build($"private-{++builds}", empty: true);
                if (!replaceGeneration) return world;
                replaceGeneration = false;
                lateCandidate = world;
                try
                {
                    fixture.AttachStateSyncTransport(in plan, () => { });
                    var nextScope = new LocalStateSyncCastScope(recovery.LocalReplayGeneration, 1, Guid.NewGuid(), inputGeneration,
                        1, ownerId, 1);
                    nextSession = Attach(in nextScope);
                    return world;
                }
                catch { world.Dispose(); throw; }
            }

            void AssertAuthorityOnly(LocalStateSyncCastResult adoption, int tick, int remoteId)
            {
                Assert.That(adoption, Is.EqualTo(LocalStateSyncCastResult.AuthorityOnly), session.LastCandidateFailure?.ToString());
                Assert.That(session.AuthorityTick, Is.EqualTo(tick));
                Assert.That(session.PublishedWorld, Is.Null);
                Assert.That(session.LastReplay, Is.Empty);
                Assert.That(session.TerminalThrough, Is.Zero);
                Assert.That(session.PendingCount, Is.EqualTo(2));
                Assert.That(builds, Is.EqualTo(1));
                AssertCommitted(ownerId, remoteId);
            }

            void AssertCommitted(params int[] expected)
            {
                var producer = recovery.ResolveCommittedProjection();
                Assert.That(producer, Is.Not.Null);
                Assert.That(CaptureLocalActors(producer).Select(actor => actor.ActorId).OrderBy(id => id), Is.EqualTo(expected));
            }

            LocalStateSyncCastResult Deliver(LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> target,
                EntitasWorld source, int tick, long revision, int remoteId, MobaPlayerLoadout remote, long? through, bool describe = true)
            {
                var actors = Resolve<MobaActorRegistry>(source);
                var rows = new[] { ownerId, remoteId }.Select(id =>
                {
                    Assert.That(actors.TryGet(id, out var actor), Is.True);
                    var pose = actor.transform.Value;
                    var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
                    return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z,
                        Mathf.Atan2(pose.Forward.X, pose.Forward.Z), 0, 0, hp.Current.ToSingle(), hp.LastMax.ToSingle(),
                        (int)actor.team.Value, (int)SpawnEntityKind.Character, hero, id == ownerId ? 1 : int.Parse(remote.PlayerId.Value));
                }).ToArray();
                var scope = target.Scope;
                var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                var snapshot = LocalFixedSnapshot(scope.Stream, revision, 0, tick, rows);
                Assert.That(actors.TryGet(ownerId, out var owner), Is.True);
                var economy = new LocalStateSyncCastEconomy(owner.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                    Slot(firstSlot), Slot(firstSlot + 1));
                var coverage = describe ? LocalStateSyncBattleCastCoverage.ForRoster(LocalStateSyncBattleRosterCut.CaptureAssembly(
                    source.Services, in stamp, rows, new Dictionary<int, MobaPlayerLoadout> { [ownerId] = loadouts[0], [remoteId] = remote })) : default;
                return recovery.CommitLocalBattleCastSnapshot(target, in snapshot, in stamp, in economy,
                    through.HasValue ? new LocalStateSyncCastTerminalProof(in stamp, through.Value) : (LocalStateSyncCastTerminalProof?)null, in coverage);

                LocalStateSyncCastSlot Slot(int number)
                {
                    var slot = owner.skillLoadout.ActiveSkills[number - 1];
                    return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
                }
            }

            void Retire(int id)
            {
                Assert.That(registry.TryGet(id, out var actor), Is.True);
                actor.AddActorDespawnRequest(0, 0, ActorDespawnReason.SceneCleanup, 0, 0);
            }

            int Spawn(MobaPlayerLoadout loadout)
            {
                var id = Resolve<ActorIdAllocator>(reference).Next();
                var spec = MobaConverter.ToActorBuildSpec(id, in loadout);
                var request = MobaActorSpawnRequest.FromSpec(in spec);
                var initializer = Resolve<ActorEntityInitPipeline>(reference);
                request.Initializer = (actor, _) =>
                {
                    if (!initializer.TryInitializeFromLoadout(actor, in loadout, out var error)) throw new InvalidOperationException(error);
                };
                Assert.That(Resolve<IMobaActorSpawnService>(reference).TrySpawn(in request, out var spawn), Is.True, spawn.Error);
                return id;
            }

            static EntitasWorld PublishedWorld(LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> target) =>
                (EntitasWorld)((LocalStateSyncBattleCastWorld)target.PublishedWorld).ProjectionWorld;

            static void Step(EntitasWorld world, int tick)
            {
                ((FrameTime)Resolve<IFrameTime>(world)).StepTo(new FrameIndex(tick), delta);
                world.Tick(delta);
                if (tick != 1) return;
                var actors = Resolve<MobaActorRegistry>(world);
                Assert.That(actors.TryGet(actors.CopyActorIdsInOrder()[0], out var owner), Is.True);
                owner.skillLoadout.ActiveSkills[firstSlot - 1].CooldownEndTimeMs = 10_000;
            }

            static MobaPlayerLoadout Loadout(int player, int team, float z) => new(new PlayerId(player.ToString()), team, hero, hero,
                1, 30030101, new[] { 30030201, 30030301, 30030401 }, player - 1, hasSpawnPosition: 1, spawnX: 100,
                spawnZ: z, enableBrainOnSpawn: false);

            EntitasWorld Build(string name, bool empty = false)
            {
                var player = loadouts[0].PlayerId;
                var launch = new MobaBattleLaunchSpec(name, name, name, MobaBattleWorldBlueprint.Type, name, player,
                    mapId: 1, gameplayId: 1, ruleSetId: 0, configVersion: 0, protocolVersion: 0, randomSeed: 123,
                    tickRate: 30, inputDelayFrames: 0, launchMode: MobaBattleLaunchMode.ViewFastEnter,
                    syncMode: MobaBattleLaunchSyncMode.StateSync, authorityMode: MobaBattleLaunchAuthorityMode.LocalAuthority,
                    players: new[] { loadouts[0], loadouts[1] });
                var init = launch.ToWorldInitData(MobaWorldBootstrapModule.InitOpCode);
                var worldPlan = BattleStartPlanBuilder.ForWorld(name, MobaBattleWorldBlueprint.Type, name, player.Value, 30, 0)
                    .WithHostMode(BattleHostMode.Local).WithSync(BattleSyncMode.SnapshotAuthority, BattleViewEventSourceMode.SnapshotOnly)
                    .WithLaunchSpec(launch).WithCreateWorld(init.OpCode, init.Payload).Build();
                var options = SessionMobaWorldBootstrapFactory.CreateWorldOptions(worldPlan, new WorldId(name));
                if (empty) options.ServiceBuilder.RegisterInstance<IMobaGameStartPort>(new EmptyRosterGameStart());
                new MobaBattleWorldBlueprint().Configure(options);
                var world = new EntitasWorld(options);
                try { world.Initialize(); return world; }
                catch { world.Dispose(); throw; }
            }
        }

        private sealed class EmptyRosterGameStart : IMobaGameStartPort
        {
            public MobaGameStartResult TryStartGame(in MobaGameStartSpec spec) => MobaGameStartResult.Success;
            public void Dispose() { }
        }

        private static BattleStartPlan CreateLocalProofPlan(bool scoped = false, string playerId = "p1",
            MobaBattleLaunchSpec launchSpec = default)
        {
            var world = new BattleStartPlanWorldOptions("typed-state-playback", "battle", "offline", playerId, 30, 0);
            var sync = new BattleStartPlanSyncOptions(BattleSyncMode.SnapshotAuthority, default, null);
            var remote = CreateRemoteCapabilities(BattleReplicationRuntime.SyncProfileName);
            var gateway = scoped ? new BattleStartPlanGatewayOptions(true, "local", 1, 1, "token", "", "", false, false,
                "", 0, 0, "battle", useScopedStateSyncInput: true) : default;
            var authority = new BattleStartPlanAuthorityOptions(false, false);
            var options = new BattleStartPlanOptions(in world, BattleHostMode.GatewayRemote, in sync, in authority, in gateway,
                default, default, default, default, launchSpec: launchSpec, remoteSyncCapabilities: remote);
            return new BattleStartPlan(in options);
        }

        private static BattleLogicSession CreateUnstartedLogicSession(string worldId) =>
            new BattleLogicSession(new BattleLogicSessionOptions
            {
                WorldId = new WorldId(worldId),
                PlayerId = "p1",
                ScanAllLoadedAssemblies = true,
                AutoCreateWorld = false,
                AutoJoin = false,
            });

        private static T Resolve<T>(IWorld world) where T : class
        {
            Assert.That(world.Services.TryResolve<T>(out var service), Is.True, typeof(T).Name);
            return service;
        }

        private static void SeedCharacter(IWorld world, int actorId, float x)
        {
            var state = new MobaActorStateImport(actorId, x, 0f, 0f, 0f, 100f, 100f, 1,
                (int)SpawnEntityKind.Character, 1001, 0);
            Assert.That(Resolve<MobaLogicWorldStateImporter>(world).Import(new[] { state }, 0, false).Failed, Is.Zero);
            var registry = Resolve<MobaActorRegistry>(world);
            Assert.That(registry.TryGet(actorId, out var actor), Is.True);
            Assert.That(LocalTypedWorldInstaller.LoadConfig().TryGetCharacter(1001, out var character), Is.True);
            actor.ReplaceModelId(character.ModelId);
        }

        private static void SeedActor(IWorld world, int actorId, MobaEntityKind kind, EntityMainType mainType,
            UnitSubType subType, MobaActorSpawnPostSetup postSetup = default)
        {
            var transform = new Transform3(new Vec3(30f, 0f, 0f), Quat.Identity, Vec3.One);
            var info = new MobaEntityInfo(actorId, kind, in transform, (Team)1, mainType, subType, default);
            var spec = new MobaActorBuildSpec(in info, default, 1, 0);
            var request = MobaActorSpawnRequest.FromSpec(in spec);
            request.PostSetup = postSetup;
            Assert.That(Resolve<IMobaActorSpawnService>(world).TrySpawn(in request, out var actor), Is.True, actor.Error);
        }

        private static GatewayStateSyncActorSnapshot[] CaptureLocalActors(IActorProjectionProducer producer)
        {
            var actors = new List<ActorProjectionData>();
            producer.ExtractAll(actors);
            return actors.Select(ToTypedSnapshotActor).ToArray();
        }

        private static GatewayStateSyncActorSnapshot ToTypedSnapshotActor(ActorProjectionData actor)
        {
            var yaw = Mathf.Atan2(2f * (actor.RotW * actor.RotY + actor.RotX * actor.RotZ),
                1f - 2f * (actor.RotY * actor.RotY + actor.RotZ * actor.RotZ));
            return new GatewayStateSyncActorSnapshot(actor.ActorId, actor.PosX, actor.PosY, actor.PosZ,
                yaw, actor.VelX, actor.VelZ, actor.Hp, actor.HpMax, actor.TeamId, actor.Kind, actor.Code, actor.OwnerNetId);
        }

        private static GatewayStateSyncSnapshot LocalFixedSnapshot(Guid generation, long id, long baseline,
            int frame, GatewayStateSyncActorSnapshot[] actors, int[] removedActorIds = null) =>
            new GatewayStateSyncSnapshot(1UL, frame, 0d, baseline == 0, actors, 1,
                removedActorIds: removedActorIds, eventEpoch: "epoch-1", usesFixedBaseline: true,
                stateStreamGeneration: generation, snapshotId: id, baseSnapshotId: baseline,
                playerSkillBaseline: BuildPlayerBaseline(actors));

        /*
         * 显式离线投递也遵循完整玩家基线；从正式配置构建测试载体，不绕过生产准入。
         */
        private static byte[] BuildPlayerBaseline(GatewayStateSyncActorSnapshot[] actors)
        {
            var owner = actors.FirstOrDefault(actor => actor.Kind == (int)SpawnEntityKind.Character);
            if (owner.ActorId <= 0)
                return MobaStateSyncPlayerBaselineCodec.Encode(11017, 1, Array.Empty<byte>(),
                    Array.Empty<MobaStateSyncPlayerBinding>(), MobaSkillStateSnapshotCodec.Serialize(Array.Empty<MobaSkillStateSnapshotEntry>()));
            var config = LocalTypedWorldInstaller.LoadConfig();
            Assert.That(MobaResolvedHeroLoadoutResolver.TryResolve(config, owner.Code, out var resolved, out var error), Is.True, error);
            var initializer = new MobaActorSkillLoadoutInitializer();
            Assert.That(initializer.TryPrepare(in resolved, out var prepared, out error), Is.True, error);
            var entries = prepared.ActiveSkills.Select((skill, index) => new MobaSkillStateSnapshotEntry {
                ActorId = owner.ActorId, Slot = skill.ResolveSlot(index), SkillId = skill.SkillId,
                Level = skill.Level, MaxCharges = 1, CurrentCharges = 1 }).ToArray();
            var basic = entries.Single(entry => entry.SkillId == resolved.BasicAttackSkillId);
            var active = entries.Where(entry => entry.Slot != basic.Slot).ToArray();
            var player = new MobaStateSyncPlayerBinding { PlayerId = "p1", ActorId = owner.ActorId, EntityVersion = 1,
                HeroId = owner.Code, AttributeTemplateId = resolved.Character.AttributeTemplateId, TeamId = owner.TeamId, Level = 1,
                BasicAttackSlot = basic.Slot, BasicAttackSkillId = basic.SkillId,
                Slots = active.Select(entry => entry.Slot).ToArray(), SkillIds = active.Select(entry => entry.SkillId).ToArray() };
            return MobaStateSyncPlayerBaselineCodec.Encode(11017, 1, Array.Empty<byte>(), new[] { player },
                MobaSkillStateSnapshotCodec.Serialize(entries));
        }

        private static void AssertPosition(MobaActorRegistry actors, int actorId, float x)
        {
            Assert.That(actors.TryGet(actorId, out var actor), Is.True, $"Actor {actorId}");
            Assert.That(actor.transform.Value.Position.X, Is.EqualTo(x));
        }

        private static void AssertProjectedActors(Fixture fixture, params int[] actorIds)
        {
            var rendered = fixture.Replication.InterpolationController;
            rendered.Tick(1f);
            Assert.That(rendered.TryProjectRemoteFrame(out var projected), Is.True);
            Assert.That(projected.Actors.Select(actor => actor.ActorId), Is.EqualTo(actorIds));
        }

        private static GatewayStateSyncSnapshot FullSnapshot(
            int frame,
            long eventWatermark = 0L,
            GatewayStateSyncActorSnapshot[] actors = null)
        {
            return new GatewayStateSyncSnapshot(
                1UL,
                frame,
                0d,
                true,
                actors ?? Array.Empty<GatewayStateSyncActorSnapshot>(),
                GatewayStateSyncSnapshot.CurrentSchemaVersion,
                Array.Empty<int>(),
                eventWatermark,
                "epoch-1");
        }

        private static GatewayStateSyncSnapshot FixedSnapshot(Guid generation, long snapshotId, long baseSnapshotId,
            int frame, string eventEpoch = "epoch-1",
            int schemaVersion = GatewayStateSyncSnapshot.CurrentSchemaVersion,
            GatewayStateSyncActorSnapshot[] actors = null, GatewayStateSyncMovementProof? movementProof = null,
            int[] removedActorIds = null) => new GatewayStateSyncSnapshot(
            1UL, frame, 0d, baseSnapshotId == 0, actors ?? new[] { ActorSnapshot(7, frame) },
            schemaVersion, removedActorIds: removedActorIds, eventEpoch: eventEpoch,
            usesFixedBaseline: true, stateStreamGeneration: generation, snapshotId: snapshotId,
            baseSnapshotId: baseSnapshotId, movementProof: movementProof);

        private static GatewayStateSyncActorSnapshot ActorSnapshot(int actorId, float x,
            SpawnEntityKind kind = SpawnEntityKind.Character, float hp = 100f)
        {
            return new GatewayStateSyncActorSnapshot(
                actorId: actorId,
                x: x,
                y: 0f,
                z: 0f,
                rotation: 0f,
                velocityX: 0f,
                velocityZ: 0f,
                hp: hp,
                hpMax: 100f,
                teamId: 1,
                kind: (int)kind,
                code: 1001,
                ownerNetId: actorId);
        }

        private static WireReliableBattleEventPush Push(params WireReliableBattleEvent[] events)
        {
            return new WireReliableBattleEventPush
            {
                BattleId = "battle-1",
                Epoch = "epoch-1",
                FirstAvailableSequence = events.Length > 0 ? events[0].Sequence : 0,
                Watermark = events.Length > 0 ? events[events.Length - 1].Sequence : 0,
                Events = new List<WireReliableBattleEvent>(events)
            };
        }

        private static WireReliableBattleEvent Event(long sequence)
        {
            return new WireReliableBattleEvent
            {
                EventId = $"event-{sequence}",
                BattleId = "battle-1",
                Epoch = "epoch-1",
                Sequence = sequence,
                SourceFrame = (int)sequence,
                EventType = 1
            };
        }

        private sealed class Fixture : IDisposable
        {
            private readonly NetworkTransport _networkTransport;
            private readonly ReliableBattleEventDeliveryRuntime _reliableEvents;
            private readonly BattleSessionHandles _handles;
            private readonly BattleSimulationRuntime _simulation;

            internal Fixture(BattleLogicSession session = null, IBattleSessionWorldInstaller worldInstaller = null,
                Guid castInputGeneration = default, ISessionTickClock timingClock = null, NetworkTransportOptions transportOptions = null)
            {
                Context = BattleContext.Rent();
                Replication = new BattleReplicationRuntime();
                _networkTransport = new NetworkTransport(transportOptions ?? new NetworkTransportOptions
                {
                    ConnectionFactory = () => new StubConnection(),
                    StateSyncInputGeneration = castInputGeneration
                });
                Replication.Build(
                    _networkTransport,
                    30,
                    1UL,
                    "battle-1",
                    default,
                    _ => { },
                    _ => { },
                    () => { },
                    () => { });
                _reliableEvents = new ReliableBattleEventDeliveryRuntime(_ => Task.CompletedTask);
                IBattleAuthoritativeWorldRecoveryPort worldRecovery;
                if (session != null)
                {
                    _handles = new BattleSessionHandles { Session = session };
                    _simulation = new BattleSimulationRuntime(new BattleSessionState(), _handles,
                        worldInstaller);
                    worldRecovery = new BattleAuthoritativeWorldRecoveryPort(_simulation, _handles);
                }
                else
                {
                    World = new TrackingWorldRecoveryPort();
                    worldRecovery = World;
                }
                Transport = new ControllableTransport();
                Runtime = new AuthoritativeStateRecoveryRuntime(
                    Replication,
                    _reliableEvents,
                    worldRecovery,
                    timingClock);
            }

            internal BattleContext Context { get; }
            internal BattleReplicationRuntime Replication { get; }
            internal ReliableBattleEventDeliveryRuntime ReliableEvents => _reliableEvents;
            internal TrackingWorldRecoveryPort World { get; }
            internal IWorld PlaybackWorld => _handles?.RemoteDriven.World;
            internal HostRuntime PlaybackRuntime => _handles?.RemoteDriven.Runtime;
            internal ControllableTransport Transport { get; }
            internal AuthoritativeStateRecoveryRuntime Runtime { get; }

            internal void AttachStateSyncTransport(in BattleStartPlan plan, Action firstFrameReceived) =>
                Runtime.AttachStateSyncTransport(_networkTransport, 1, null, Context,
                    in plan, 1f / 30f, _ => { }, firstFrameReceived);

            internal void BeginGeneration(
                ControllableTransport transport = null,
                Action firstFrameReceived = null,
                IMobaReliableBattleEventCheckpointStore checkpointStore = null,
                BattleStartPlan plan = default)
            {
                Runtime.BeginGeneration(
                    transport ?? Transport,
                    checkpointStore,
                    Context,
                    in plan,
                    1f / 30f,
                    _ => 0,
                    () => false,
                    _ => { },
                    firstFrameReceived);
            }

            public void Dispose()
            {
                Runtime.Dispose();
                _simulation?.DisposeRemoteDrivenWorld();
                Replication.Dispose();
                _networkTransport.Dispose();
                BattleContext.Return(Context);
            }
        }

        /// <summary>
        /// 测试专用装配：使用真实 Entitas 世界、MOBA 服务和基线控制，不经过正式开局载荷。
        /// </summary>
        private sealed class LocalTypedWorldInstaller : IBattleSessionWorldInstaller, IDisposable
        {
            private readonly List<RemoteDrivenWorldRuntime> _ownedWorlds = new List<RemoteDrivenWorldRuntime>();
            private static MobaConfigDatabase _config;

            internal static MobaConfigDatabase LoadConfig()
            {
                if (_config != null) return _config;
                var loader = new ResourcesTextAssetLoader();
                var config = new MobaConfigDatabase(textAssetLoader: loader);
                new LubanGroupsMobaConfigLoadProfile(loader).Load(config);
                return _config = config;
            }

            internal IWorld CreateSourceWorld() => CreateWorld(new WorldId("typed-state-source"), "battle", null).World;

            public void EnsureRemoteDrivenStarted(RemoteDrivenWorldInstallOptions options)
            {
                if (options.Handles.World != null) return;
                options.Handles.BindWorldRuntime(CreateWorld(new WorldId(options.Plan.World.WorldId),
                    options.Plan.World.WorldType, StateSyncWorldRuntime.CreateModules(options.FixedDeltaSeconds)));
                options.ResetTickState();
            }

            public void EnsureConfirmedAuthorityStarted(ConfirmedAuthorityWorldInstallOptions options) =>
                throw new NotSupportedException("This fixture only exercises snapshot-driven playback.");

            private RemoteDrivenWorldRuntime CreateWorld(WorldId worldId, string worldType, HostRuntimeModuleHost modules)
            {
                var worlds = new WorldManager(new RegistryWorldFactory(new WorldTypeRegistry().RegisterEntitasWorld(worldType)));
                var runtimeOptions = new HostRuntimeOptions();
                var runtime = new HostRuntime(worlds, runtimeOptions);
                modules?.InstallAll(runtime, runtimeOptions);

                var services = new WorldContainerBuilder();
                services.AddModule(new DefaultWorldServicesModule());
                services.RegisterInstance(LoadConfig());
                services.RegisterType<MobaActorRegistry, MobaActorRegistry>(WorldLifetime.Singleton);
                services.RegisterType<MobaEntityManager, MobaEntityManager>(WorldLifetime.Singleton);
                services.RegisterType<IMobaActorSpawnService, MobaActorSpawnService>(WorldLifetime.Singleton);
                services.RegisterType<IActorProjectionProducer, MobaActorProjectionProducer>(WorldLifetime.Singleton);
                services.Register<ActorEntityInitPipeline>(WorldLifetime.Scoped, resolver => new ActorEntityInitPipeline(resolver));
                services.Register<MobaLogicWorldStateImporter>(WorldLifetime.Scoped, resolver =>
                    new MobaLogicWorldStateImporter(resolver.Resolve<MobaActorRegistry>(), resolver.Resolve<IMobaActorSpawnService>(),
                        resolver.Resolve<MobaConfigDatabase>(), resolver.Resolve<ActorEntityInitPipeline>()));
                var options = new WorldCreateOptions(worldId, worldType) { ServiceBuilder = services };
                options.SetEntitasContextsFactory(new MobaEntitasContextsFactory());
                var world = new RemoteDrivenWorldRuntime(worldId, worlds, runtime, runtime.CreateWorld(options));
                _ownedWorlds.Add(world);
                return world;
            }

            public void Dispose()
            {
                foreach (var world in _ownedWorlds) world.DestroyWorld();
                _ownedWorlds.Clear();
            }
        }

        private sealed class TrackingWorldRecoveryPort : IBattleAuthoritativeWorldRecoveryPort
        {
            internal bool ImportSucceeds { get; set; } = true;
            internal bool ApplySucceeds { get; set; } = true;
            internal bool CommitSucceeds { get; set; } = true;
            internal Action BeforeCommit { get; set; }
            internal bool ThrowOnConfigure { get; set; }
            internal List<int> ImportedFrames { get; } = new List<int>();
            internal List<int> CommittedFrames { get; } = new List<int>();
            internal List<GatewayStateSyncSnapshot> AppliedSnapshots { get; } =
                new List<GatewayStateSyncSnapshot>();
            internal int ResetCount { get; private set; }

            public void Configure(
                in BattleStartPlan plan,
                BattleContext context,
                float fixedDeltaSeconds,
                Func<WorldId, int> resolveIdealFrameLimit,
                Func<bool> shouldForceHashMismatch)
            {
                if (ThrowOnConfigure)
                {
                    throw new InvalidOperationException("configure-failure");
                }
            }

            public bool TryImport(in GatewayStateSyncSnapshot snapshot)
            {
                ImportedFrames.Add(snapshot.Frame);
                return ImportSucceeds;
            }

            public bool TryApplyAuthoritativeState(in GatewayStateSyncSnapshot snapshot)
            {
                AppliedSnapshots.Add(snapshot);
                return ApplySucceeds;
            }

            public bool TryCommitAuthoritativeState(in GatewayStateSyncSnapshot snapshot)
            {
                BeforeCommit?.Invoke();
                if (CommitSucceeds) CommittedFrames.Add(snapshot.Frame);
                return CommitSucceeds;
            }

            public void ResetAfterReconnect()
            {
                ResetCount++;
            }
        }

        private sealed class ThrowingCheckpointStore : IMobaReliableBattleEventCheckpointStore
        {
            public bool TryLoad(
                string battleId,
                out MobaReliableBattleEventCheckpoint checkpoint)
            {
                throw new InvalidOperationException("checkpoint-load-failure");
            }

            public void Save(in MobaReliableBattleEventCheckpoint checkpoint)
            {
            }
        }

        private sealed class ControllableTransport : IBattleRecoveryTransportOperations
        {
            private readonly Queue<Func<Task<bool>>> _fullStateRequests =
                new Queue<Func<Task<bool>>>();

            internal List<(string Reason, int Frame)> FullStateRequests { get; } =
                new List<(string Reason, int Frame)>();

            internal TaskCompletionSource<bool> EnqueuePendingFullStateRequest()
            {
                var completion = new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                _fullStateRequests.Enqueue(() => completion.Task);
                return completion;
            }

            public Task<long> AcknowledgeReliableEventsAsync(string epoch, long sequence)
            {
                return Task.FromResult(sequence);
            }

            public Task<bool> RequestFullStateSyncAsync(
                string reason,
                int lastAuthoritativeFrame)
            {
                FullStateRequests.Add((reason, lastAuthoritativeFrame));
                return _fullStateRequests.Count > 0
                    ? _fullStateRequests.Dequeue().Invoke()
                    : Task.FromResult(true);
            }

            internal int DisconnectCount { get; private set; }
            public void Disconnect()
            {
                DisconnectCount++;
            }
        }

        private sealed class StubConnection : IConnection
        {
            internal Func<uint, byte[], byte[]> Respond;
            public ConnectionState State { get; private set; } = ConnectionState.Disconnected;
            public bool IsConnected => State == ConnectionState.Connected;

            public event Action Connected;
            public event Action Disconnected;
            public event Action<Exception> Error;
            public event Action<uint, uint, ArraySegment<byte>> PacketReceived;
            public event Action<uint, ArraySegment<byte>> ServerPushReceived;
            public event Action<string, string> Kicked;

            public void Open(string host, int port)
            {
                State = ConnectionState.Connected;
                Connected?.Invoke();
            }

            public void Close()
            {
                State = ConnectionState.Disconnected;
                Disconnected?.Invoke();
            }

            public void Tick(float deltaTime)
            {
            }

            public void Send(
                uint opCode,
                ArraySegment<byte> payload,
                ushort flags = 0,
                uint seq = 0)
            {
                if (Respond != null)
                {
                    var bytes = Respond(opCode, payload.ToArray());
                    PacketReceived?.Invoke(opCode, seq, new ArraySegment<byte>(bytes));
                }
            }

            public void Dispose()
            {
                Close();
            }
        }
    }
}
