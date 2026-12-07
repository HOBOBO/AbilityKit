#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.FrameSync;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.Management;
using AbilityKit.Ability.World.Services;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Game.Battle.Testing;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Battle.FrameSync;
using AbilityKit.Network.Runtime;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Scenario;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    internal static partial class MobaBattleScenarioCapture
    {
        internal const string FrameRollbackTag = "frame-rollback-preview";
        internal const string LiveCheckpointTag = "frame-rollback-live";
        internal const string LastInputTag = "frame-rollback-last-input";
        internal const string ExtendedDelayTag = "frame-rollback-extended-delay";
        internal const string LocalMoveTag = "frame-prediction-local-move";
        internal const string LocalCastTag = "frame-prediction-local-cast";
        internal const string LocalActiveCastTag = "frame-prediction-local-active-cast";
        internal const string LocalCastMatchTag = "frame-prediction-local-cast-match";
        internal const string CompareChargesTag = "frame-rollback-compare-charges";
        internal const string OverlapLocalInputTag = "frame-rollback-overlap-local";
        private const int DelayFrames = 20;
        private const int ExtendedDelayFrames = 45;
        private const int WindupDelayFrames = 6;
        private const int HistoryFrames = 64;

        internal enum RollbackPhase { Confirmed, Prediction, AuthorityMatch, LateAuthority, Restore, Replay, CaughtUp, Settlement }
        internal enum PredictionInput { LateRemote, Match, OppositeMovement, OmitCast, OmitActiveCast }

        internal readonly struct RollbackStep
        {
            internal readonly RollbackPhase Phase;
            internal readonly int ConfirmedFrame;
            internal readonly int LogicFrame;
            internal readonly int AuthorityFrame;

            internal RollbackStep(RollbackPhase phase, int confirmedFrame, int logicFrame, int authorityFrame)
            {
                Phase = phase;
                ConfirmedFrame = confirmedFrame;
                LogicFrame = logicFrame;
                AuthorityFrame = authorityFrame;
            }

            internal bool UsesPredictionTrack => Phase is RollbackPhase.Prediction or RollbackPhase.LateAuthority or RollbackPhase.AuthorityMatch;

            internal int AuthorityViewFrame(bool sameFrame) => sameFrame ? LogicFrame : AuthorityFrame;
        }

        /// <summary>
        /// 观察顺序独立于各表现轨的逻辑帧；权威轨保留独立世界的实际结算样本。
        /// </summary>
        internal sealed class RollbackPreview
        {
            internal readonly PreviewTimeline<BattlePresentationFrame> Prediction;
            internal readonly PreviewTimeline<BattlePresentationFrame> Authority;
            internal readonly IReadOnlyList<RollbackStep> Steps;
            internal readonly int LateInputFrame, CheckpointFrame, ReplayTarget, AuthorityCommandCount;
            internal readonly PredictionInput Input;
            internal readonly int LocalActorId, LocalInputFrame, FirstFeedbackFrame;
            internal readonly MobaFrameInputDisposition LocalAuthorityDisposition;
            internal bool HasOverlappingLocalInput => LocalInputFrame > LateInputFrame;

            internal RollbackPreview(PreviewTimeline<BattlePresentationFrame> prediction, PreviewTimeline<BattlePresentationFrame> authority,
                List<RollbackStep> steps, int lateInputFrame, int checkpointFrame, int replayTarget, int authorityCommandCount,
                PredictionInput input, int localActorId, int localInputFrame, int firstFeedbackFrame,
                MobaFrameInputDisposition localAuthorityDisposition)
            {
                Prediction = prediction;
                Authority = authority;
                Steps = steps.AsReadOnly();
                LateInputFrame = lateInputFrame;
                CheckpointFrame = checkpointFrame;
                ReplayTarget = replayTarget;
                AuthorityCommandCount = authorityCommandCount;
                Input = input;
                LocalActorId = localActorId;
                LocalInputFrame = localInputFrame;
                FirstFeedbackFrame = firstFeedbackFrame;
                LocalAuthorityDisposition = localAuthorityDisposition;
            }
        }

        /// <summary>
        /// 独立驱动权威与客户端；差异来自两侧输入，不改写已结算记录或世界状态。
        /// 可选验收观察器只读取已结算的权威帧和已纠正的客户端帧，不参与预测或恢复。
        /// 观察器同时接收最近一次模拟 Tick 使用的确认边界，避免将 Tick 后的确认推进用于清理资格判断。
        /// </summary>
        internal static Result CaptureFrameRollback(TestScenario scenario, MobaConfigDatabase configs, bool useLiveCheckpoint,
            PredictionInput input = PredictionInput.LateRemote, bool overlapLocalInput = false, bool captureCharges = false,
            bool useLastInput = false, bool useExtendedDelay = false,
            Action<IWorld, FrameIndex, bool, int> verifySettledFrame = null, int? receiveDelayMs = null)
        {
            MobaBattleScenarioPlayback.Validate(scenario);
            var execution = scenario.ResolveExecution();
            var scheduled = MobaBattleScenarioFrameInputs.CompileTimeline(scenario, out var cursor);
            var late = useLastInput ? scheduled.LastOrDefault() : scheduled.Skip(useLiveCheckpoint ? 1 : 0).FirstOrDefault();
            if (late.Value == null) throw new NotSupportedException("帧同步回滚预设缺少迟到输入。");
            var hasLocalInput = input != PredictionInput.LateRemote || overlapLocalInput;
            var isMovement = late.Value.Action == "move_direction" || late.Value.Action == "gm.set_position" || late.Value.Action == "move_to";
            var isResource = late.Value.Action == "gm.set_resource";
            var omitCast = input is PredictionInput.OmitCast or PredictionInput.OmitActiveCast;
            if ((hasLocalInput && !isMovement && !isResource && late.Value.Action != "cast_skill") ||
                (input == PredictionInput.OppositeMovement && (late.Value.Action != "move_direction" || late.Value.Direction == null)) ||
                (omitCast && late.Value.Action != "cast_skill"))
                throw new NotSupportedException("本地预测演示与该用例的输入类型不匹配。");
            var lateFrame = late.Key;
            var delayFrames = receiveDelayMs is int milliseconds
                ? ToFrames(milliseconds)
                : input == PredictionInput.OmitCast ? WindupDelayFrames : useExtendedDelay ? ExtendedDelayFrames : DelayFrames;
            if (delayFrames < 2 || delayFrames >= HistoryFrames)
                throw new ArgumentOutOfRangeException(nameof(receiveDelayMs), "收包延迟超出预览检查点历史范围。");
            var predictedThrough = lateFrame + delayFrames - 1;
            var overlapping = scheduled.Where(pair => pair.Key > lateFrame && pair.Key <= predictedThrough).ToArray();
            if (overlapLocalInput && (input != PredictionInput.LateRemote || overlapping.Length != 1 ||
                overlapping[0].Value.ActorAlias == late.Value.ActorAlias || overlapping[0].Value.Action != "cast_skill"))
                throw new NotSupportedException("对手交互预览需要在预测窗口内安排一条来自另一角色的本地施法输入。");
            var hasOverlappingAuthorityInputs = !overlapLocalInput && overlapping.Length != 0;
            if (hasOverlappingAuthorityInputs && (!receiveDelayMs.HasValue || hasLocalInput))
                throw new NotSupportedException("当前预览要求迟到输入后的预测窗口内没有其他脚本输入。");
            var localStep = overlapLocalInput ? overlapping[0] : late;
            var localInputFrame = hasLocalInput ? localStep.Key : -1;
            var duration = execution.EndCondition.Kind == TestEndConditionKinds.Duration
                ? ToFrames(execution.EndCondition.DurationMs) : 0;
            var endFrame = Math.Max(cursor, duration) + ToFrames(execution.SettleDurationMs);
            if (endFrame <= predictedThrough || endFrame > ToFrames(execution.MaxDurationMs) + 1)
                throw new NotSupportedException("回滚预设必须留出延迟窗口和收尾时间，且不得超过用例运行上限。");

            var players = MobaBattleScenarioPlayback.BuildPlayerIds(scenario);
            var clientWorlds = new WorldManager(new PreviewWorldFactory());
            var authorityWorlds = new WorldManager(new PreviewWorldFactory());
            using var remote = new FrameJitterBuffer<WorldSettledInputFrame>(0);
            using var local = new BattleLocalInputQueue();
            var hooks = new HostRuntimeOptions();
            var host = new HostRuntime(clientWorlds, hooks);
            var delta = 1f / execution.TickRate;
            var limit = 0;
            var driver = new ClientPredictionDriverModule(null, _ => hasLocalInput ? local : null, resolveIdealFrameLimit: _ => limit,
                maxPredictionAheadFrames: receiveDelayMs.HasValue ? delayFrames : useExtendedDelay ? ExtendedDelayFrames : 30,
                minPredictionWindow: delayFrames, enableRollback: true, rollbackHistoryFrames: HistoryFrames,
                buildRollbackRegistry: MobaRollbackRegistryBuilder.CreateForPrediction, resolveSettledFrames: _ => remote);

            try
            {
                var authority = Create(authorityWorlds, MobaBattleLaunchAuthorityMode.LocalAuthority);
                var client = Create(clientWorlds, MobaBattleLaunchAuthorityMode.ClientPrediction,
                    new ClientPredictionDriverStatsFramesSource(driver));
                var authorityFrames = client.Services.Resolve<MobaAuthorityFrameService>();
                authorityFrames.BindWorld(client.Id);
                authorityFrames.ConfigureRollbackHistoryFrames(HistoryFrames);
                var authorityClock = (FrameTime)authority.Services.Resolve<IFrameTime>();
                var clientClock = client.Services.Resolve<IFrameTime>();
                var authorityInputs = authority.Services.Resolve<MobaInputCoordinator>();
                var authorityIds = ActorIds(authority);
                var clientIds = ActorIds(client);
                Require(authorityIds.All(pair => clientIds[pair.Key] == pair.Value), "权威与客户端的用例角色编号不一致。");
                Setup(authority, authorityIds);
                Setup(client, clientIds);
                var sampleAuthority = CreateSampler(authority, captureCharges);
                var sampleClient = CreateSampler(client, captureCharges);
                var zero = new FrameIndex(0);
                var corrected = new List<BattlePresentationFrame> { sampleClient(zero) };
                var authorityTrack = new List<BattlePresentationFrame> { sampleAuthority(zero) };
                var observations = new List<RollbackStep> { new(RollbackPhase.Confirmed, 0, 0, 0) };
                var delayed = new List<WorldSettledInputFrame>();
                var localDisposition = MobaFrameInputDisposition.Unknown;
                var cleanupConfirmedFrame = 0;
                /* 权威单独步进；客户端宿主只持有自己的世界。 */
                driver.Install(host, hooks);
                hooks.WorldCreated.Invoke(client);
                Require(driver.TryGetFrames(client.Id, out var initialConfirmed, out var initialPredicted) &&
                        initialConfirmed.Value == 0 && initialPredicted.Value == 0 && clientClock.Frame.Value == 0,
                    "结算帧驱动未从帧零启动。");

                for (var frame = 1; frame < lateFrame; frame++)
                {
                    remote.Add(frame, SettleAuthority(frame));
                    var actual = Advance(frame, frame, RollbackPhase.Confirmed);
                    CompareProjection(actual, authorityTrack[frame], frame);
                    verifySettledFrame?.Invoke(client, new FrameIndex(frame), false, cleanupConfirmedFrame);
                    corrected.Add(actual);
                }
                var predicted = new List<BattlePresentationFrame>(corrected);
                if (hasOverlappingAuthorityInputs) return VerifyOverlappingAuthorityInputs();
                var localActorId = hasLocalInput ? clientIds[localStep.Value.ActorAlias] : 0;
                for (var frame = lateFrame; frame <= predictedThrough; frame++)
                {
                    delayed.Add(SettleAuthority(frame));
                    if (frame == localInputFrame)
                    {
                        var step = localStep.Value;
                        var command = MobaBattleScenarioPlayback.CreatePreviewInput(step, players[step.ActorAlias], clientIds, frame);
                        local.Enqueue(new LocalPlayerInputEvent(command.Frame, command.Player, command.OpCode, command.Payload));
                        local.Flush();
                    }
                    predicted.Add(Advance(frame, lateFrame - 1, RollbackPhase.Prediction));
                }

                var firstFeedback = hasLocalInput ? FindFirstFeedback(predicted, localInputFrame, localActorId,
                    !overlapLocalInput && isMovement, !overlapLocalInput && isResource) : -1;
                Require(!hasLocalInput || firstFeedback >= localInputFrame, "本地输入没有在确认前产生预期反馈。");
                Require(delayed[0].ExecutedInputs.Count == (omitCast ? 0 : 1),
                    "迟到帧没有产生预期的权威输入执行项。");
                var matches = input == PredictionInput.Match;
                var registry = client.Services.Resolve<MobaActorRegistry>();
                var authorityDespawns = new Dictionary<int, (int Frame, byte Reason)>();
                observations.Add(new RollbackStep(matches ? RollbackPhase.AuthorityMatch : RollbackPhase.LateAuthority,
                    lateFrame - 1, predictedThrough, predictedThrough));
                if (matches)
                {
                    corrected.AddRange(predicted.Skip(lateFrame));
                    for (var frame = lateFrame; frame <= predictedThrough; frame++)
                        CompareProjection(corrected[frame], authorityTrack[frame], frame);
                }
                else
                {
                    remote.Add(lateFrame, delayed[0]);
                    var firstReplay = Advance(lateFrame, lateFrame, RollbackPhase.Replay);
                    Require(driver.TotalRollbackCount == 1 && driver.TotalRollbackRestoreFailed == 0 && driver.IsReplaying &&
                            driver.LastRollbackFrame.Value == lateFrame - 1 && driver.ReplayToFrame.Value == predictedThrough,
                        "迟到结算帧未从上一帧检查点恢复到预期重演区间。");
                    observations.Insert(observations.Count - 1,
                        new RollbackStep(RollbackPhase.Restore, lateFrame - 1, lateFrame - 1, predictedThrough));
                    RecordReplay(firstReplay, lateFrame);
                    for (var frame = lateFrame + 1; frame <= predictedThrough; frame++)
                        RecordReplay(Advance(frame, lateFrame, RollbackPhase.Replay), frame);

                    void RecordReplay(BattlePresentationFrame actual, int frame)
                    {
                        verifySettledFrame?.Invoke(client, new FrameIndex(frame), false, cleanupConfirmedFrame);
                        corrected.Add(actual);
                        CompareWithConfirmedCleanup(actual, frame);
                    }
                }

                for (var offset = matches ? 0 : 1; offset < delayed.Count; offset++)
                {
                    var record = delayed[offset];
                    remote.Add(record.Frame.Value, record);
                    TickClient(predictedThrough, record.Frame.Value);
                }
                Require(!driver.IsReplaying && driver.TotalRollbackCount == (matches ? 0 : 1) && driver.TotalRollbackRestoreFailed == 0,
                    "未能以预期的回滚次数确认保留后缀。");
                observations.Add(new RollbackStep(RollbackPhase.CaughtUp, predictedThrough, predictedThrough, predictedThrough));
                verifySettledFrame?.Invoke(client, new FrameIndex(predictedThrough), false, cleanupConfirmedFrame);

                for (var frame = predictedThrough + 1; frame <= endFrame; frame++)
                {
                    remote.Add(frame, SettleAuthority(frame));
                    var actual = Advance(frame, frame, RollbackPhase.Settlement);
                    CompareWithConfirmedCleanup(actual, frame);
                    verifySettledFrame?.Invoke(client, new FrameIndex(frame), false, cleanupConfirmedFrame);
                    corrected.Add(actual);
                }

                return new Result(new PreviewTimeline<BattlePresentationFrame>(execution.TickRate, corrected), Array.Empty<string>(),
                    new RollbackPreview(new PreviewTimeline<BattlePresentationFrame>(execution.TickRate, predicted),
                        new PreviewTimeline<BattlePresentationFrame>(execution.TickRate, authorityTrack), observations,
                        lateFrame, matches ? -1 : driver.LastRollbackFrame.Value, predictedThrough, delayed[0].ExecutedInputs.Count,
                        input, localActorId, localInputFrame, firstFeedback, localDisposition));

                void CompareWithConfirmedCleanup(BattlePresentationFrame actual, int frame)
                {
                    var expected = authorityTrack[frame];
                    foreach (var despawn in expected.Despawns)
                        authorityDespawns[despawn.ActorId] = (frame, despawn.Reason);
                    var expectedRoles = RoleProjections(expected).ToArray();
                    Require(RoleProjections(actual).Where(actor => !AwaitsConfirmedDespawn(actor.ActorId))
                            .SequenceEqual(expectedRoles),
                        $"帧 {frame} 的角色投影与本地权威不一致。");
                    CompareActions(actual, expected, frame);

                    bool AwaitsConfirmedDespawn(int actorId) =>
                        authorityDespawns.TryGetValue(actorId, out var exit) &&
                        !expectedRoles.Any(actor => actor.ActorId == actorId) &&
                        registry.TryGet(actorId, out var entity) && entity.hasActorDespawnRequest &&
                        entity.actorDespawnRequest.RequestFrame == exit.Frame &&
                        (byte)entity.actorDespawnRequest.Reason == exit.Reason &&
                        entity.actorDespawnRequest.MinConfirmedFrame > cleanupConfirmedFrame;
                }

                Result VerifyOverlappingAuthorityInputs()
                {
                    var inFlight = new Queue<WorldSettledInputFrame>();
                    var checkpoint = -1;
                    var correctedInputs = 0;
                    var firstCommandCount = 0;
                    var lastScriptFrame = scheduled.Keys.Last();
                    for (var now = lateFrame; now <= endFrame + delayFrames; now++)
                    {
                        var head = Math.Min(now, endFrame);
                        if (now <= endFrame) inFlight.Enqueue(SettleAuthority(now));
                        var due = now - delayFrames;
                        var expectedConfirmed = Math.Max(lateFrame - 1, due);
                        var commandCount = 0;
                        if (due >= lateFrame)
                        {
                            var record = inFlight.Dequeue();
                            Require(record.Frame.Value == due, "结算帧未按各自的延迟到达。");
                            commandCount = record.ExecutedInputs.Count;
                            remote.Add(due, record);
                        }

                        var rollbacksBefore = driver.TotalRollbackCount;
                        limit = head;
                        for (var step = 0; step <= delayFrames + 1; step++)
                        {
                            Require(driver.TryGetFrames(client.Id, out var confirmed, out var index), "结算驱动无法读取帧进度。");
                            if (confirmed.Value == expectedConfirmed && index.Value == head) break;
                            cleanupConfirmedFrame = authorityFrames.ConfirmedFrame.Value;
                            TickClientOnce(head);
                            if (due == lateFrame && checkpoint < 0 && driver.TotalRollbackCount > rollbacksBefore)
                                checkpoint = driver.LastRollbackFrame.Value;
                            Require(driver.TryGetFrames(client.Id, out var nextConfirmed, out var nextFrame), "结算驱动无法读取帧进度。");
                            if (nextFrame.Value == index.Value && nextConfirmed.Value == confirmed.Value) break;
                            if (!driver.ShouldRunWorldTick || clientClock.Frame.Value != nextFrame.Value) continue;
                            var sample = sampleClient(nextFrame);
                            if (nextFrame.Value == corrected.Count) corrected.Add(sample);
                            else corrected[nextFrame.Value] = sample;
                            if (nextFrame.Value == nextConfirmed.Value || nextConfirmed.Value >= lastScriptFrame)
                            {
                                CompareProjection(sample, authorityTrack[nextFrame.Value], nextFrame.Value);
                                verifySettledFrame?.Invoke(client, nextFrame, false, cleanupConfirmedFrame);
                            }
                        }

                        Require(driver.TryGetFrames(client.Id, out var actualConfirmed, out var actualHead) &&
                                actualConfirmed.Value == expectedConfirmed && actualHead.Value == head && clientClock.Frame.Value == head,
                            $"迟到结算帧未追平：模拟时刻 {now}，确认目标 {expectedConfirmed}，预测目标 {head}。");
                        Require(driver.TotalRollbackRestoreFailed == 0 &&
                                driver.TotalRollbackCount - rollbacksBefore == (commandCount == 0 ? 0 : 1),
                            $"帧 {due} 的权威输入没有触发预期纠正。");
                        if (commandCount > 0) correctedInputs++;
                        if (due == lateFrame)
                        {
                            firstCommandCount = commandCount;
                            observations.Add(new RollbackStep(RollbackPhase.LateAuthority, lateFrame - 1, predictedThrough, now));
                        }
                        if (due < lateFrame)
                        {
                            predicted.Add(corrected[head]);
                            observations.Add(new RollbackStep(RollbackPhase.Prediction, lateFrame - 1, head, head));
                        }
                    }

                    Require(checkpoint == lateFrame - 1 && correctedInputs >= overlapping.Length + 1 && inFlight.Count == 0,
                        "没有完整验证预测窗口内的多条迟到输入。");
                    observations.Add(new RollbackStep(RollbackPhase.CaughtUp, endFrame, endFrame, endFrame));
                    Require(endFrame + 1 <= ToFrames(execution.MaxDurationMs) + 1, "用例缺少确认后清理所需的结算帧。");
                    var cleanupFrame = endFrame + 1;
                    remote.Add(cleanupFrame, SettleAuthority(cleanupFrame));
                    var settled = Advance(cleanupFrame, cleanupFrame, RollbackPhase.Settlement);
                    CompareProjection(settled, authorityTrack[cleanupFrame], cleanupFrame);
                    verifySettledFrame?.Invoke(client, new FrameIndex(cleanupFrame), false, cleanupConfirmedFrame);
                    corrected.Add(settled);
                    return new Result(new PreviewTimeline<BattlePresentationFrame>(execution.TickRate, corrected), Array.Empty<string>(),
                        new RollbackPreview(new PreviewTimeline<BattlePresentationFrame>(execution.TickRate, predicted),
                            new PreviewTimeline<BattlePresentationFrame>(execution.TickRate, authorityTrack), observations,
                            lateFrame, checkpoint, predictedThrough, firstCommandCount, input, 0, -1, -1,
                            MobaFrameInputDisposition.Unknown));
                }

                WorldSettledInputFrame SettleAuthority(int frame)
                {
                    var index = new FrameIndex(frame);
                    var batch = scheduled.TryGetValue(frame, out var step) && (frame != lateFrame || !omitCast)
                        ? new[] { MobaBattleScenarioPlayback.CreatePreviewInput(
                            frame == lateFrame && input == PredictionInput.OppositeMovement ? ReverseMove(step) : step,
                            players[step.ActorAlias], authorityIds, frame) }
                        : Array.Empty<PlayerInputCommand>();
                    authorityClock.StepTo(index, delta);
                    using var capture = authorityInputs.BeginAuthorityFrameCapture(index);
                    Require(capture.Submit(batch), $"权威输入未完成派发（帧 {frame}）。");
                    authority.Tick(delta);
                    var completed = !authority.Services.TryResolve<IWorldFrameGuard>(out var guard) || guard.CanCommit;
                    if (!capture.TryComplete(completed, out var outcomes, out var entries))
                        throw new InvalidOperationException($"权威帧 {frame} 未完成结算。");
                    if (frame == localInputFrame && outcomes.Count == 1)
                        localDisposition = outcomes[0].Disposition;
                    authorityTrack.Add(sampleAuthority(index));
                    verifySettledFrame?.Invoke(authority, index, true, frame);
                    return new WorldSettledInputFrame(index, Array.AsReadOnly(outcomes
                            .Where(outcome => outcome.Disposition == MobaFrameInputDisposition.Executed)
                            .Select(outcome => outcome.CopyExecutedInput()).ToArray()),
                        new MobaSettledFrameMetadata(batch.Length, entries));
                }

                BattlePresentationFrame Advance(int frame, int confirmed, RollbackPhase phase)
                {
                    cleanupConfirmedFrame = authorityFrames.ConfirmedFrame.Value;
                    TickClient(frame, confirmed);
                    observations.Add(new RollbackStep(phase, confirmed, frame, authorityTrack.Count - 1));
                    return sampleClient(new FrameIndex(frame));
                }

                void TickClient(int expectedFrame, int expectedConfirmed)
                {
                    limit = Math.Max(limit, expectedFrame);
                    TickClientOnce(expectedFrame);
                    var found = driver.TryGetFrames(client.Id, out var confirmed, out var predictedFrame);
                    Require(found && predictedFrame.Value == expectedFrame && confirmed.Value == expectedConfirmed &&
                            clientClock.Frame.Value == expectedFrame,
                        $"客户端未到预期边界：实际确认/逻辑帧 {confirmed.Value}/{predictedFrame.Value}，预期 {expectedConfirmed}/{expectedFrame}；恢复失败 {driver.TotalRollbackRestoreFailed} 次。");
                }

                void TickClientOnce(int targetFrame)
                {
                    host.Tick(delta);
                    if (client.Services.TryResolve<MobaCombatFrameGuard>(out var guard) && guard.Failure is { } failure)
                        throw new InvalidOperationException($"客户端战斗世界未完成第 {targetFrame} 帧。", failure);
                }
            }
            finally
            {
                driver.Uninstall(host, hooks);
                try { clientWorlds.DisposeAll(); }
                finally { authorityWorlds.DisposeAll(); }
            }

            int ToFrames(int milliseconds) => (int)Math.Ceiling(milliseconds * (double)execution.TickRate / 1000);
            Dictionary<string, int> ActorIds(EntitasWorld world) => ResolveActorIds(players, world.Services.Resolve<MobaPlayerActorMapService>());
            void Setup(EntitasWorld world, IReadOnlyDictionary<string, int> ids) =>
                MobaBattleScenarioPlayback.ApplyPreviewSetup(scenario, world.Services.Resolve<MobaActorRegistry>(), ids, configs);
            EntitasWorld Create(WorldManager manager, MobaBattleLaunchAuthorityMode role, IWorldAuthorityFramesSource frames = null) =>
                (EntitasWorld)manager.Create(CreateWorldOptions(scenario, configs, players, execution.TickRate,
                    MobaBattleLaunchSyncMode.FrameSync, role, frames));
        }

        private static MobaScenarioInput ReverseMove(MobaScenarioInput step)
        {
            var direction = step.Direction.Value;
            return new MobaScenarioInput(new TestTimelineStep { Action = step.Action, ActorAlias = step.ActorAlias,
                Direction = new TestVector3(-direction.X, -direction.Y, -direction.Z) });
        }

        private static int FindFirstFeedback(IReadOnlyList<BattlePresentationFrame> track, int inputFrame, int actorId, bool movement, bool resource = false)
        {
            var before = track[inputFrame - 1].Actors.Single(actor => actor.Projection.ActorId == actorId).Projection;
            for (var frame = inputFrame; frame < track.Count; frame++)
            {
                var actor = track[frame].Actors.Single(sample => sample.Projection.ActorId == actorId);
                var pose = actor.Projection;
                if (movement ? pose.PosX != before.PosX || pose.PosZ != before.PosZ : resource ? pose.Hp != before.Hp : actor.Action.SkillId > 0)
                    return frame;
            }
            return -1;
        }

        private static IEnumerable<AbilityKit.Network.Battle.Projection.ActorProjectionData> RoleProjections(BattlePresentationFrame frame) =>
            frame.Actors.Select(actor => actor.Projection)
                .Where(actor => actor.Kind != (int)SpawnEntityKind.Projectile).OrderBy(actor => actor.ActorId);

        internal static bool RoleProjectionsMatch(BattlePresentationFrame actual, BattlePresentationFrame expected) =>
            RoleProjections(actual).SequenceEqual(RoleProjections(expected));

        private static void CompareProjection(BattlePresentationFrame actual, BattlePresentationFrame expected, int frame)
        {
            Require(RoleProjectionsMatch(actual, expected),
                $"帧 {frame} 重演后的角色投影与本地权威不一致。");
            CompareActions(actual, expected, frame);
        }

        private static void CompareActions(BattlePresentationFrame actual, BattlePresentationFrame expected, int frame)
        {
            foreach (var actor in expected.Actors.Where(actor => actor.Projection.Kind != (int)SpawnEntityKind.Projectile))
                Require(actual.Actors.Any(sample => sample.Projection.ActorId == actor.Projection.ActorId &&
                            sample.Action.Equals(actor.Action)),
                    $"帧 {frame} 角色 {actor.Projection.ActorId} 的动作或模式进度与本地权威不一致。");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private sealed class PreviewWorldFactory : IWorldFactory
        {
            public IWorld Create(WorldCreateOptions options) => new EntitasWorld(options);
        }
    }
}
#endif
