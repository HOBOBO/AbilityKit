using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using AbilityKit.Ability.Config;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.Host.Extensions.Moba.Runtime;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.Services.Attributes;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Eventing;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Input;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Demo.Moba.Worlds.Blueprints;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Battle.Hierarchy;
using AbilityKit.Game.Battle.Moba.Config;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Battle.View;
using AbilityKit.Game.Flow.Battle.ViewEvents;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using AbilityKit.World.ECS;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    internal static partial class MobaStateSyncClientReplay
    {
        private const int BattleCastTickRate = 32;
        private const int BattleCastHero = 3003;
        private const int BattleCastFirstSlot = 2;
        private const int BattleCastSecondSlot = 3;
        private const int BattleFlightMask = 1 << 24;
        private const int BattleFlightTemplate = 982103;
        private const int BattleFlightLifetimeFrames = 12;
        private const int AnnieFireballPresentationTemplate = 32030101;

        /// <summary>
        /// 从已发布会话记录一次交付，不由配方推断追帧、终结前缀或待确认输入。
        /// </summary>
        private static LocalStateSyncReplay.SkillAuthorityDelivery RecordAuthorityDelivery(
            LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
            Func<LocalStateSyncBattleCastObservation, LocalStateSyncReplay.SkillState> observe)
        {
            var steps = new LocalStateSyncReplay.SkillReplayStep[session.LastReplay.Count];
            for (var index = 0; index < steps.Length; index++)
            {
                var step = session.LastReplay[index];
                steps[index] = new LocalStateSyncReplay.SkillReplayStep
                {
                    Tick = step.Tick, InputSequence = step.Input, InputRejection = step.Rejection, State = observe(step.State),
                };
            }
            return new LocalStateSyncReplay.SkillAuthorityDelivery
            {
                AnchorTick = session.AuthorityTick, DeliveryTick = session.PublishedTick,
                TerminalThroughSequence = session.TerminalThrough, PendingCount = session.PendingCount, Steps = steps,
            };
        }

        /// <summary>
        /// 真实权威世界出截面，本地状态同步宿主固定步驱动预测并处理交付；两条显示轨读取宿主投影。
        /// </summary>
        private static LocalStateSyncReplay CaptureBattleFlightTrack(LocalStateSyncReplay.SkillReplayCase recipe,
            Guid stream, Guid inputGeneration, int generation, BattleSessionFeature host, SessionTickLoopController hostedClock)
        {
            const float delta = 1f / BattleCastTickRate;
            var fixedRoster = recipe == LocalStateSyncReplay.SkillReplayCase.FixedRosterFlight;
            var baselineTick = fixedRoster ? 1 : 0;
            var firstTick = baselineTick + 1;
            var replayShot = recipe == LocalStateSyncReplay.SkillReplayCase.BattleFlightReplay;
            var offsetShot = recipe == LocalStateSyncReplay.SkillReplayCase.BattleFlightRestore;
            var restoreAfterExpiry = fixedRoster || recipe == LocalStateSyncReplay.SkillReplayCase.BattleFlightRestoreAfterExpiry;
            var restoreShot = offsetShot || restoreAfterExpiry || recipe == LocalStateSyncReplay.SkillReplayCase.BattleFlightMatch;
            var authorityInputTick = fixedRoster ? 10 : restoreAfterExpiry ? 8 : firstTick;
            var anchorTick = authorityInputTick + 2;
            var pendingTick = anchorTick + (fixedRoster ? 1 : 2);
            var deliveryTick = fixedRoster ? 14 : restoreAfterExpiry ? 16 : 7;
            var endTick = restoreAfterExpiry ? 24 : 20;
            var skillIds = new[] { 30030201, 30030301, 30030401 };
            using var authority = CreateFlightWorld("scenario-flight-reference");
            var services = authority.Services;
            var clock = (FrameTime)services.Resolve<IFrameTime>();
            var registry = services.Resolve<MobaActorRegistry>();
            var cast = services.Resolve<SkillCastCoordinator>();
            var ids = registry.CopyActorIdsInOrder();
            var roleCount = fixedRoster ? 2 : 1;
            if (ids.Count != roleCount || !registry.TryGet(ids[0], out var owner))
                throw new InvalidOperationException("逻辑弹体验收缺少固定角色名单。");
            var roleIds = ids.ToArray();
            var ownerId = ids[0];
            var scope = new LocalStateSyncCastScope(generation, 1, stream, inputGeneration,
                1, ownerId, registry.GetEntityVersion(ownerId));
            var candidateCount = 0;
            var committedActorId = 0;
            var predictedActorId = 0;
            var publishedActors = new List<ActorProjectionData>(2);
            var first = Press(firstTick, 1, !replayShot, localOffset: offsetShot ? 2 : 0);
            var pending = Press(pendingTick, 2, replayShot);
            var session = host.AttachHostedLocalBattleCast(in scope,
                () => CreateFlightWorld($"scenario-flight-candidate-{++candidateCount}"),
                tick => (tick == firstTick ? first : tick == pendingTick ? pending : (SkillInputEvent?)null, null),
                projectileMask: BattleFlightMask, observeActorPose: true);
            var predictionSource = host.CreateHostedStateSyncPredictionProjectionSource();
            BattleWorldProjectionViewSource authoritySource = null;
            if (fixedRoster)
            {
                clock.StepTo(new FrameIndex(baselineTick), delta);
                authority.Tick(delta);
            }
            var initial = Capture(baselineTick, 1);
            var committedFlight = Commit(initial, 0);
            var anchor = initial;
            var checkpoints = new List<LocalStateSyncReplay.Checkpoint>(endTick + 1);
            var reference = new LocalStateSyncBattleCastObservation[endTick + 1];
            LocalStateSyncReplay.SkillAuthorityDelivery firstDelivery = null, lastDelivery = null;
            long? replayed = null;
            for (var tick = baselineTick; tick <= endTick; tick++)
            {
                if (tick > baselineTick)
                {
                    clock.StepTo(new FrameIndex(tick), delta);
                    SkillInputEvent? original = tick == authorityInputTick && (restoreShot || replayShot) ? Press(tick, 1, restoreShot) :
                        tick == pendingTick ? pending : (SkillInputEvent?)null;
                    if (original is { } input && !cast.TryHandleInputResult(ownerId, in input).Success)
                        throw new InvalidOperationException($"权威参考拒绝配方输入：Tick {tick}。");
                    authority.Tick(delta);
                    hostedClock.MainTick(delta);
                    if (!session.HasPrediction || session.PublishedTick != tick || session.LastInputRejection != null)
                        throw new InvalidOperationException($"弹体预测未推进到 Tick {tick}。", session.LastCandidateFailure);
                }

                var before = ReadPrediction(tick);
                var oldProjectionEpoch = predictionSource.ProjectionEpoch;
                var previousWorld = session.PublishedWorld;
                reference[tick] = ReadAuthority(tick);
                if (tick == anchorTick) anchor = Capture(tick, 2);
                if (tick == deliveryTick)
                {
                    if (restoreAfterExpiry && (before.Flight != null || reference[tick].Flight == null))
                        throw new InvalidOperationException("提前退场配方必须在交付前形成预测为空、权威弹体仍在途的差异。");
                    committedFlight = Commit(anchor, 1);
                    if (candidateCount != 2 || session.PublishedTick != tick || session.PendingCount != 1 ||
                        session.TerminalThrough != 1 || session.LastReplay.Count != deliveryTick - anchorTick)
                        throw new InvalidOperationException("弹体候选未完成追平或输入终结不正确。");
                    foreach (var step in session.LastReplay)
                    {
                        if (!step.State.Equals(reference[step.Tick]) || step.Rejection != null ||
                            step.Input != (step.Tick == pendingTick ? 2L : (long?)null))
                            throw new InvalidOperationException($"弹体候选 Tick {step.Tick} 与独立权威参考不符。");
                        if (step.Input.HasValue) replayed = step.Input;
                    }
                    firstDelivery = RecordAuthorityDelivery(session, State);
                }

                if (tick >= deliveryTick && (!session.Observation.Equals(reference[tick]) || candidateCount != 2))
                    throw new InvalidOperationException($"追平后没有在同一候选继续推进 Tick {tick}。");
                if (tick == endTick)
                {
                    if (session.Observation.Flight != null)
                        throw new InvalidOperationException("弹体应在后续权威交付前已自然退场。");
                    committedFlight = Commit(Capture(tick, 3), 2);
                    if (session.PublishedTick != tick || session.TerminalThrough != 2 || session.PendingCount != 0 ||
                        session.LastReplay.Count != 0 || committedFlight != null || !session.Observation.Equals(reference[tick]))
                        throw new InvalidOperationException("弹体自然退场后的权威交付没有在当前 Tick 完成终结。");
                    lastDelivery = RecordAuthorityDelivery(session, State);
                }
                var published = ReadPrediction(tick);
                var publishes = tick == deliveryTick || tick == endTick;
                if ((predictionSource.ProjectionEpoch != oldProjectionEpoch) != publishes ||
                    (!ReferenceEquals(previousWorld, session.PublishedWorld)) != publishes)
                    throw new InvalidOperationException($"预测投影应当只在完成和解后换源：Tick {tick}。");
                var applied = tick == endTick ? endTick : tick < deliveryTick ? baselineTick : anchorTick;
                var authorityProjection = ReadProjection(authoritySource, applied);
                AssertProjectionRoster(authorityProjection, committedFlight?.ActorId, applied);
                var committedOwnerPose = ReadOwnerPose(authorityProjection);

                checkpoints.Add(new LocalStateSyncReplay.Checkpoint
                {
                    Command = tick == deliveryTick ? "交付迟到的权威弹体截面" : tick == endTick ? "交付权威空名单" : "推进正式战斗 Tick",
                    DeliveryTick = tick, BaselineTick = baselineTick, Generation = scope.Generation, AppliedTick = applied,
                    CommittedFlight = committedFlight, AuthorityPose = committedOwnerPose,
                    Skill = new LocalStateSyncReplay.SkillTickObservation
                    {
                        Authority = State(reference[tick]), OldPrediction = before, Published = published,
                    },
                });
            }

            var replay = new LocalStateSyncReplay
            {
                CaseId = "moba-local-formal-flight", Variant = fixedRoster ? "fixed-roster-flight" : restoreAfterExpiry ? "restore-after-expiry" :
                    offsetShot ? "restore" : restoreShot ? "match" : replayShot ? "replay" : "reject",
                Version = LocalStateSyncReplay.SkillTrackVersion, TickRate = BattleCastTickRate, Checkpoints = checkpoints.ToArray(),
                ActorModelId = BattleCastHero,
                SkillDelivery = new LocalStateSyncReplay.SkillDeliveryObservation
                {
                    PrimaryLabel = "第一输入", SecondaryLabel = replayShot ? "发射" : "空动作",
                    CastEconomy = true, FormalBattleCandidate = true, FormalFlight = true,
                    PreviewFlightTemplateId = AnnieFireballPresentationTemplate,
                    FirstInputTick = firstTick, AnchorTick = anchorTick, InputTick = pendingTick, DeliveryTick = deliveryTick,
                    TerminalThroughSequence = firstDelivery.TerminalThroughSequence, PendingSequence = 2,
                    ReplayedSequence = replayed, Steps = firstDelivery.Steps, AdditionalDeliveries = new[] { lastDelivery },
                },
            };
            replay.Validate();
            return replay;

            EntitasWorld CreateFlightWorld(string name)
            {
                var roster = fixedRoster ? new[] { Loadout(Player, 1, 100), Loadout(new PlayerId("2"), 2, 106) } : null;
                var world = CreateBattleCastWorld(name, false, BattleCastHero, 30030101, skillIds, roster: roster);
                try { InstallFlightRecipe(world, fixedRoster ? 2 : 1); return world; }
                catch { world.Dispose(); throw; }

                MobaPlayerLoadout Loadout(PlayerId player, int team, float z) => new(player, team, BattleCastHero, BattleCastHero,
                    1, 30030101, skillIds, team - 1, hasSpawnPosition: 1, spawnX: 100, spawnZ: z, enableBrainOnSpawn: false);
            }

            SkillInputEvent Press(int tick, long sequence, bool shoot, int localOffset = 0) =>
                new SkillInputEvent(shoot ? BattleCastFirstSlot : BattleCastSecondSlot, SkillInputPhase.Press,
                    aimPos: new Vec3(fixedRoster ? 100 : 0, 0, (fixedRoster ? 100 : 0) + 1 + localOffset),
                    aimDir: Vec3.Forward, targetFrame: tick, inputSequence: sequence);

            LocalStateSyncBattleCastObservation ReadAuthority(int tick)
            {
                var flight = LocalStateSyncProjectileCut.ReadFlight(authority, ownerId, BattleFlightMask, owner, out var projectile, roleCount);
                var economy = new LocalStateSyncCastEconomy(owner.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                    ReadSlot(BattleCastFirstSlot), ReadSlot(BattleCastSecondSlot));
                return new LocalStateSyncBattleCastObservation(tick, economy, owner.transform.Value.Position,
                    rotation: owner.transform.Value.Rotation, flight:
                    projectile == null ? (LocalStateSyncFlightObservation?)null : new LocalStateSyncFlightObservation(flight,
                        projectile.actorId.Value, registry.GetEntityVersion(projectile.actorId.Value), projectile.transform.Value));
            }

            LocalStateSyncCastSlot ReadSlot(int slot)
            {
                var value = SkillRuntimeSlots.Find(owner.skillLoadout.ActiveSkills, slot);
                return new LocalStateSyncCastSlot(slot, value.SkillId, value.Level, value.CooldownEndTimeMs, value.CooldownDurationMs);
            }

            (GatewayStateSyncSnapshot Snapshot, LocalStateSyncProjectileCut Cut, LocalStateSyncBattleCastCoverage Coverage,
                LocalStateSyncBattleCastObservation Reference) Capture(int tick, long revision)
            {
                var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                var observation = ReadAuthority(tick);
                var position = observation.Position;
                var hp = owner.resourceContainer.Value.Map[ResourceType.Hp];
                var samples = new List<GatewayStateSyncActorSnapshot>(2)
                {
                    new GatewayStateSyncActorSnapshot(ownerId, position.X, position.Y, position.Z, 0, 0, 0,
                        hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)owner.team.Value,
                        (int)SpawnEntityKind.Character, BattleCastHero, 1),
                };
                if (fixedRoster)
                {
                    if (!registry.TryGet(roleIds[1], out var member)) throw new InvalidOperationException("权威缺少固定名单成员。");
                    var pose = member.transform.Value;
                    var resource = member.resourceContainer.Value.Map[ResourceType.Hp];
                    samples.Add(new GatewayStateSyncActorSnapshot(roleIds[1], pose.Position.X, pose.Position.Y, pose.Position.Z,
                        (float)Math.Atan2(pose.Forward.X, pose.Forward.Z), 0, 0, resource.Current.ToSingle(), resource.LastMax.ToSingle(),
                        (int)member.team.Value, (int)SpawnEntityKind.Character, BattleCastHero, 2));
                }
                if (observation.Flight is { } flight)
                {
                    var pose = flight.Pose;
                    samples.Add(new GatewayStateSyncActorSnapshot(flight.ActorId, pose.Position.X, pose.Position.Y, pose.Position.Z,
                        (float)Math.Atan2(pose.Forward.X, pose.Forward.Z), 0, 0, 0, 0, (int)owner.team.Value,
                        (int)SpawnEntityKind.Projectile, BattleFlightTemplate, ownerId));
                }
                var rows = samples.ToArray();
                var coverage = fixedRoster ? LocalStateSyncBattleCastCoverage.ForRoster(
                    LocalStateSyncBattleRosterCut.CaptureWithFlight(authority, in stamp, rows, BattleFlightMask)) :
                    LocalStateSyncBattleCastCoverage.Settled(in stamp);
                return (CaptureAuthoritySnapshot(authority, tick, true, rows, stream, revision),
                    fixedRoster ? null : LocalStateSyncProjectileCut.Capture(authority, in stamp, BattleFlightMask), coverage, observation);
            }

            LocalStateSyncReplay.FlightSample Commit(
                (GatewayStateSyncSnapshot Snapshot, LocalStateSyncProjectileCut Cut, LocalStateSyncBattleCastCoverage Coverage,
                    LocalStateSyncBattleCastObservation Reference) packet,
                long through)
            {
                var stamp = new LocalStateSyncCastStamp(in scope, packet.Snapshot.Frame, packet.Snapshot.SnapshotId);
                var coverage = packet.Coverage;
                var proof = new LocalStateSyncCastTerminalProof(in stamp, through);
                var economy = packet.Reference.Economy;
                var result = host.DeliverHostedLocalBattleSnapshot(session, in packet.Snapshot, in stamp, in economy, proof,
                    in coverage, projectile: packet.Cut);
                if (result != LocalStateSyncCastResult.Published)
                    throw new InvalidOperationException($"提交权威弹体 Tick {stamp.Tick} 未发布候选：{result}。", session.LastCandidateFailure);
                authoritySource ??= host.ResolveStateSyncAuthorityProjectionSource();
                return ReadFlight(ReadProjection(authoritySource, stamp.Tick), packet.Reference.Flight, ref committedActorId);
            }

            LocalStateSyncReplay.SkillState ReadPrediction(int tick)
            {
                var projection = ReadProjection(predictionSource, tick);
                var observation = session.Observation;
                var world = ((LocalStateSyncBattleCastWorld)session.PublishedWorld).ProjectionWorld;
                var actors = world.Services.Resolve<MobaActorRegistry>();
                var expected = ExpectedRoster(observation.Flight?.ActorId);
                AssertProjectionRoster(projection, observation.Flight?.ActorId, tick);
                if (!actors.CopyActorIdsInOrder().SequenceEqual(expected) ||
                    (observation.Flight is { } active && !actors.MatchesEntityVersion(active.ActorId, active.EntityVersion)))
                    throw new InvalidOperationException($"Tick {tick} 的已发布角色名单或生命周期不一致。");
                var state = ToSkillState(observation, true, ReadOwnerPose(projection));
                state.Flight = ReadFlight(projection, observation.Flight, ref predictedActorId);
                return state;
            }

            int[] ExpectedRoster(int? flightId) => flightId.HasValue ? roleIds.Append(flightId.Value).OrderBy(id => id).ToArray() : roleIds;

            void AssertProjectionRoster(IActorProjectionProducer projection, int? flightId, int tick)
            {
                publishedActors.Clear();
                projection.ExtractAll(publishedActors);
                if (!publishedActors.Select(actor => actor.ActorId).OrderBy(id => id).SequenceEqual(ExpectedRoster(flightId)))
                    throw new InvalidOperationException($"Tick {tick} 的投影没有完整的角色与弹体名单。");
            }

            static IActorProjectionProducer ReadProjection(BattleWorldProjectionViewSource source, int tick)
            {
                if (source != null && source.TryGetProjection(out var projection, out var frame) && frame == tick)
                    return projection;
                throw new InvalidOperationException($"宿主未提供 Tick {tick} 的弹体配方投影。");
            }

            LocalStateSyncReplay.ActorPose ReadOwnerPose(IActorProjectionProducer projection)
            {
                var actor = projection.ExtractFull(ownerId);
                if (actor.ActorId != ownerId)
                    throw new InvalidOperationException($"宿主投影缺少施法者 {ownerId}。");
                return ToPose(actor);
            }

            static LocalStateSyncReplay.FlightSample ReadFlight(IActorProjectionProducer projection,
                LocalStateSyncFlightObservation? observation, ref int trackedActorId)
            {
                if (observation is not { } flight)
                {
                    if (trackedActorId != 0 && projection.ExtractFull(trackedActorId).ActorId != 0)
                        throw new InvalidOperationException("弹体退场后仍存在投影。");
                    trackedActorId = 0;
                    return null;
                }
                var actor = projection.ExtractFull(flight.ActorId);
                var position = new Vec3(actor.PosX, actor.PosY, actor.PosZ);
                if (actor.ActorId != flight.ActorId || !position.Equals(flight.Pose.Position))
                    throw new InvalidOperationException("弹体投影与来源世界的飞行状态不符。");
                trackedActorId = actor.ActorId;
                return Sample(flight, position);
            }

            LocalStateSyncReplay.SkillState State(LocalStateSyncBattleCastObservation observation)
            {
                var state = ToSkillState(observation, true);
                state.Flight = observation.Flight is { } flight ? Sample(flight, flight.Pose.Position) : null;
                return state;
            }
        }

        /// <summary>
        /// 用已在途的双角色截面驱动正式世界；迟到的截面只在候选追平后才更换预测投影。
        /// </summary>
        private static LocalStateSyncReplay CaptureFirstHitTrack(bool corrected, Guid stream, Guid inputGeneration,
            int generation, BattleSessionFeature host, SessionTickLoopController hostedClock)
        {
            const int baseline = 2, anchor = 3, delivery = 7, end = 9, mask = MobaCollisionLayers.UnitMask;
            const float delta = 1f / BattleCastTickRate;
            using var original = Build("first-hit-original", false);
            using var alternate = corrected ? Build("first-hit-corrected", true) : null;
            var reference = alternate ?? original;
            var registry = reference.Services.Resolve<MobaActorRegistry>();
            var ids = registry.CopyActorIdsInOrder();
            var ownerId = ids[0];
            var targetId = ids[1];
            var targetVersion = registry.GetEntityVersion(targetId);
            var scope = new LocalStateSyncCastScope(generation, 1, stream, inputGeneration, 1, ownerId, registry.GetEntityVersion(ownerId));
            var eventStream = Guid.NewGuid();
            LocalStateSyncConfirmedDamage? confirmation = null;
            using var subscription = reference.Services.Resolve<IEventBus>().Subscribe(
                new EventKey<DamageResult>(TriggeringIdUtil.GetEventEid(DamagePipelineEvents.AfterApply)), result =>
                {
                    if (confirmation.HasValue || result.TargetActorId != targetId || result.AttackerActorId != ownerId || result.Value != 20f)
                        throw new InvalidOperationException("首命中权威世界应只产生一次非致死直接伤害。");
                    var damage = new DamageEventData(AbilityKit.Demo.Moba.Share.DamageEventKind.Damage, result.AttackerActorId,
                        result.TargetActorId, (int)result.DamageType, result.Value, (int)result.ReasonKind,
                        result.ReasonParam, result.TargetHp, result.TargetMaxHp, false);
                    confirmation = new LocalStateSyncConfirmedDamage(eventStream, 1,
                        reference.Services.Resolve<IFrameTime>().Frame.Value, targetVersion, in damage);
                });
            for (var tick = 1; tick <= baseline; tick++)
            {
                Step(original, tick);
                if (corrected) Step(reference, tick);
            }

            var candidateCount = 0;
            var session = host.AttachHostedLocalBattleCast(in scope,
                () => Build($"first-hit-candidate-{++candidateCount}", false), _ => (null, null),
                projectileMask: mask, observeActorPose: true);
            var projection = host.CreateHostedStateSyncPredictionProjectionSource();
            var root = new UnityEngine.GameObject("FirstHitReplayDamageProbe") { hideFlags = UnityEngine.HideFlags.HideAndDontSave };
            var presentationContext = BattleContext.Rent();
            try
            {
                var presentation = new EntityWorld();
                presentationContext.EntityWorld = presentation;
                var hierarchy = root.AddComponent<BattleViewHierarchyRoot>().Manager;
                var texts = new BattleFloatingTextSystem(new BattleWorldFloatingTextFactory(hierarchy));
                var sink = new BattleViewEventSink(presentationContext, new BattleEntityQuery(presentation, new BattleEntityLookup()),
                    null, null, presentation.Create("first-hit-confirmed-damage"), texts, null);
                host.BindHostedLocalConfirmedDamage(session, eventStream, sink);
                var activeTexts = hierarchy.GetCategoryRoot(BattleViewCategory.ActiveFloatingText);
                var initial = Capture(original, baseline, 1);
                Commit(initial);
                var fullHp = ReadProjection(original).ExtractFull(targetId).Hp;
                var authoritySource = host.ResolveStateSyncAuthorityProjectionSource();
                var committed = initial;
                var late = initial;
                var appliedTick = baseline;
                var checkpoints = new List<LocalStateSyncReplay.Checkpoint>();
                var referenceStates = new LocalStateSyncBattleCastObservation[end + 1];
                LocalStateSyncReplay.SkillAuthorityDelivery primary = null, final = null;
                for (var tick = baseline; tick <= end; tick++)
                {
                    if (tick > baseline)
                    {
                        Step(reference, tick);
                        hostedClock.MainTick(delta);
                    }
                    referenceStates[tick] = Observe(reference, tick);
                    if (tick == anchor) late = Capture(reference, tick, 2);
                    var before = ReadPublished(tick);
                    var oldWorld = session.PublishedWorld;
                    var oldEpoch = projection.ProjectionEpoch;
                    var confirmed = false;
                    if (tick == delivery)
                    {
                        if (before.Flight != null || CandidateHp() >= fullHp || confirmation.HasValue == corrected)
                            throw new InvalidOperationException("配方未形成预期的首命中对照。");
                        committed = late;
                        Commit(committed);
                        appliedTick = anchor;
                        if (session.LastReplay.Count != delivery - anchor || session.LastReplay.Any(step =>
                                step.Input.HasValue || step.Rejection != null || !step.State.Equals(referenceStates[step.Tick])))
                            throw new InvalidOperationException("首命中候选必须使用正式系统逐 Tick 追平，不重演已终结输入。");
                        primary = RecordAuthorityDelivery(session, State);
                    }
                    if (tick == end && confirmation is { } entry)
                    {
                        if (host.DeliverHostedLocalConfirmedDamage(session, in entry) || activeTexts.childCount != 0)
                            throw new InvalidOperationException("权威 Tick 未提交时不能显示伤害。");
                        committed = Capture(reference, tick, 3);
                        Commit(committed);
                        appliedTick = tick;
                        final = RecordAuthorityDelivery(session, State);
                        if (!host.DeliverHostedLocalConfirmedDamage(session, in entry) ||
                            host.DeliverHostedLocalConfirmedDamage(session, in entry) || activeTexts.childCount != 1)
                            throw new InvalidOperationException("已提交伤害必须只创建一次正式浮字。");
                        confirmed = true;
                    }
                    var published = ReadPublished(tick);
                    var switches = tick == delivery || confirmed;
                    if ((!ReferenceEquals(session.PublishedWorld, oldWorld)) != switches ||
                        (projection.ProjectionEpoch != oldEpoch) != switches ||
                        (tick >= delivery && (!session.Observation.Equals(referenceStates[tick]) ||
                            CandidateHp() != ReadProjection(reference).ExtractFull(targetId).Hp)))
                        throw new InvalidOperationException($"首命中预测未在当前 Tick 完成切换并继续：{tick}。");
                    if (tick == delivery && (corrected ? published.Flight == null : !before.Matches(published)))
                        throw new InvalidOperationException("命中吻合不得重现弹体，纠正后必须在追平位置恢复弹体。");
                    if (!authoritySource.TryGetProjection(out var dark, out var darkTick) || darkTick != appliedTick)
                        throw new InvalidOperationException("暗轨必须停在已提交权威 Tick。");
                    var hp = dark.ExtractFull(targetId).Hp;
                    if (hp != (confirmed ? fullHp - 20f : fullHp) ||
                        !projection.TryGetProjection(out var bright, out _) || bright.ExtractFull(targetId).Hp != hp ||
                        activeTexts.childCount != (confirmed ? 1 : 0))
                        throw new InvalidOperationException("候选临时伤害不能进入生命值投影或浮字。");
                    checkpoints.Add(new LocalStateSyncReplay.Checkpoint
                    {
                        Command = confirmed ? $"权威确认伤害 20 · 目标 HP {hp:0.##}" :
                            tick == delivery ? $"追平并发布 · 目标 HP {hp:0.##}" : $"推进正式战斗 Tick · 目标 HP {hp:0.##}",
                        DeliveryTick = tick, BaselineTick = baseline, Generation = generation, AppliedTick = appliedTick,
                        AuthorityPose = ToPose(dark.ExtractFull(ownerId)), CommittedFlight = State(committed.state).Flight,
                        Skill = new LocalStateSyncReplay.SkillTickObservation
                        {
                            Authority = State(referenceStates[tick]), OldPrediction = before, Published = published,
                        },
                    });
                }

                var replay = new LocalStateSyncReplay
                {
                    CaseId = "moba-local-first-hit", Variant = corrected ? "correction" : "match",
                    Version = LocalStateSyncReplay.SkillTrackVersion, TickRate = BattleCastTickRate,
                    ActorModelId = BattleCastHero, Checkpoints = checkpoints.ToArray(),
                    SkillDelivery = new LocalStateSyncReplay.SkillDeliveryObservation
                    {
                        PrimaryLabel = "已发射", SecondaryLabel = "首命中", CastEconomy = true, FormalBattleCandidate = true, FormalFlight = true,
                        PreviewFlightTemplateId = AnnieFireballPresentationTemplate, FirstInputTick = baseline,
                        AnchorTick = anchor, DeliveryTick = delivery, TerminalThroughSequence = primary.TerminalThroughSequence,
                        Steps = primary.Steps, AdditionalDeliveries = final == null ? null : new[] { final },
                    },
                };
                replay.Validate();
                return replay;
            }
            finally
            {
                BattleContext.Return(presentationContext);
                UnityEngine.Object.DestroyImmediate(root);
            }

            EntitasWorld Build(string name, bool shift)
            {
                var skills = new[] { 30030201, 30030301, 30030401 };
                var world = CreateBattleCastWorld(name, false, BattleCastHero, 30030101, skills, roster: new[]
                {
                    Loadout(Player, 1, 100, 100), Loadout(new PlayerId("2"), 2, shift ? 108 : 100, 106),
                });
                try { InstallFlightRecipe(world, 2, firstHit: true); return world; }
                catch { world.Dispose(); throw; }

                MobaPlayerLoadout Loadout(PlayerId player, int team, float x, float z) => new(player, team, BattleCastHero,
                    BattleCastHero, 1, 30030101, skills, team - 1, hasSpawnPosition: 1, spawnX: x, spawnZ: z, enableBrainOnSpawn: false);
            }

            void Step(EntitasWorld world, int tick)
            {
                ((FrameTime)world.Services.Resolve<IFrameTime>()).StepTo(new FrameIndex(tick), delta);
                var input = new SkillInputEvent(BattleCastFirstSlot, SkillInputPhase.Press, aimPos: new Vec3(100, 0, 101),
                    aimDir: Vec3.Forward, targetFrame: tick, inputSequence: 1);
                if (tick == 1 && !world.Services.Resolve<SkillCastCoordinator>().TryHandleInputResult(ownerId, in input).Success)
                    throw new InvalidOperationException("权威参考拒绝首命中配方的起始发射。");
                world.Tick(delta);
            }

            LocalStateSyncProjectileCut.FirstHitBinding Hit(EntitasWorld world) => new(world.Services, targetId, targetVersion, BattleFlightTemplate);

            LocalStateSyncBattleCastObservation Observe(EntitasWorld world, int tick)
            {
                var actors = world.Services.Resolve<MobaActorRegistry>();
                if (!actors.TryGet(ownerId, out var owner)) throw new InvalidOperationException("首命中配方缺少施法者。");
                var flight = LocalStateSyncProjectileCut.ReadFlight(world, ownerId, mask, owner, out var projectile, 2, Hit(world));
                var economy = new LocalStateSyncCastEconomy(owner.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                    Slot(BattleCastFirstSlot), Slot(BattleCastSecondSlot));
                return new LocalStateSyncBattleCastObservation(tick, economy, owner.transform.Value.Position,
                    rotation: owner.transform.Value.Rotation, flight: projectile == null ? (LocalStateSyncFlightObservation?)null :
                        new LocalStateSyncFlightObservation(flight, projectile.actorId.Value,
                            actors.GetEntityVersion(projectile.actorId.Value), projectile.transform.Value));

                LocalStateSyncCastSlot Slot(int number)
                {
                    var slot = SkillRuntimeSlots.Find(owner.skillLoadout.ActiveSkills, number);
                    return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
                }
            }

            (GatewayStateSyncSnapshot snapshot, LocalStateSyncBattleCastCoverage coverage, LocalStateSyncBattleCastObservation state)
                Capture(EntitasWorld world, int tick, long revision)
            {
                var projectionProducer = ReadProjection(world);
                var actors = world.Services.Resolve<MobaActorRegistry>();
                var rows = actors.CopyActorIdsInOrder().Select(id =>
                {
                    if (!actors.TryGet(id, out var entity)) throw new InvalidOperationException("权威截面名单已改变。");
                    var actor = projectionProducer.ExtractFull(id);
                    var pose = entity.transform.Value;
                    var yaw = (float)Math.Atan2(pose.Forward.X, pose.Forward.Z);
                    var projectile = id != ownerId && id != targetId;
                    return new GatewayStateSyncActorSnapshot(id, actor.PosX, actor.PosY, actor.PosZ, yaw, 0, 0,
                        projectile ? 0 : actor.Hp, projectile ? 0 : actor.HpMax, (int)entity.team.Value,
                        (int)(projectile ? SpawnEntityKind.Projectile : SpawnEntityKind.Character),
                        projectile ? BattleFlightTemplate : BattleCastHero, projectile ? ownerId : id == ownerId ? 1 : 2);
                }).ToArray();
                var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                var roster = LocalStateSyncBattleRosterCut.CaptureWithFlight(world, in stamp, rows, mask, Hit(world));
                return (CaptureAuthoritySnapshot(world, tick, true, rows, stream, revision),
                    LocalStateSyncBattleCastCoverage.ForRoster(roster), Observe(world, tick));
            }

            void Commit((GatewayStateSyncSnapshot snapshot, LocalStateSyncBattleCastCoverage coverage, LocalStateSyncBattleCastObservation state) cut)
            {
                var stamp = new LocalStateSyncCastStamp(in scope, cut.snapshot.Frame, cut.snapshot.SnapshotId);
                var economy = cut.state.Economy;
                var result = host.DeliverHostedLocalBattleSnapshot(session, in cut.snapshot, in stamp, in economy,
                    new LocalStateSyncCastTerminalProof(in stamp, 1), in cut.coverage);
                if (result != LocalStateSyncCastResult.Published || session.TerminalThrough != 1 || session.PendingCount != 0)
                    throw new InvalidOperationException($"首命中权威截面 Tick {stamp.Tick} 未完成恢复：{result}。", session.LastCandidateFailure);
            }

            LocalStateSyncReplay.SkillState ReadPublished(int tick)
            {
                if (!projection.TryGetProjection(out var producer, out var frame) || frame != tick || session.PublishedTick != tick)
                    throw new InvalidOperationException($"缺少首命中预测投影 Tick {tick}。", session.LastCandidateFailure);
                if (session.Observation.Flight is { } flight)
                {
                    var actor = producer.ExtractFull(flight.ActorId);
                    if (actor.ActorId != flight.ActorId || !new Vec3(actor.PosX, actor.PosY, actor.PosZ).Equals(flight.Pose.Position))
                        throw new InvalidOperationException("首命中预测弹体投影未取自发布世界。");
                }
                var state = State(session.Observation);
                state.Pose = ToPose(producer.ExtractFull(ownerId));
                return state;
            }

            float CandidateHp() => ((LocalStateSyncBattleCastWorld)session.PublishedWorld).ProjectionWorld.Services
                .Resolve<IActorProjectionProducer>().ExtractFull(targetId).Hp;

            static IActorProjectionProducer ReadProjection(EntitasWorld world) => world.Services.Resolve<IActorProjectionProducer>();

            static LocalStateSyncReplay.SkillState State(LocalStateSyncBattleCastObservation observation)
            {
                var state = ToSkillState(observation, true);
                state.Flight = observation.Flight is { } flight ? Sample(flight, flight.Pose.Position) : null;
                return state;
            }
        }

        private static LocalStateSyncReplay.FlightSample Sample(LocalStateSyncFlightObservation flight, Vec3 position) =>
            new LocalStateSyncReplay.FlightSample
            {
                ProjectileId = flight.ProjectileId, ActorId = flight.ActorId, EntityVersion = flight.EntityVersion,
                LifeLeft = flight.LifetimeFramesLeft, DistanceLeftRaw = flight.DistanceLeftRaw,
                X = (int)Math.Round(position.X * 1000), Y = (int)Math.Round(position.Y * 1000), Z = (int)Math.Round(position.Z * 1000),
                PreviewYawMilliradians = (int)Math.Round(Math.Atan2(flight.Pose.Forward.X, flight.Pose.Forward.Z) * 1000),
                PreviewAgeTicks = Math.Max(0, BattleFlightLifetimeFrames - flight.LifetimeFramesLeft),
            };

        /// <summary>
        /// 只在离线配方安装一个直射动作和一个空动作，仍走正式施法、发射、飞行与退场系统。
        /// </summary>
        private static void InstallFlightRecipe(EntitasWorld world, int roleCount, bool firstHit = false)
        {
            const int shotFlow = 982101, triggerId = 982102, actionId = 982104, emptyFlow = 982105, damagePlan = 982106;
            var speed = firstHit ? 32 : 11;
            var services = world.Services;
            var registry = services.Resolve<MobaActorRegistry>();
            var ids = registry.CopyActorIdsInOrder();
            if (ids.Count != roleCount || !registry.TryGet(ids[0], out var actor))
                throw new InvalidOperationException("直线弹体配方缺少固定名单中的施法者。");
            var skills = actor.skillLoadout.ActiveSkills;
            var configs = services.Resolve<MobaConfigDatabase>();
            var passiveIds = ids.SelectMany(id =>
            {
                if (!registry.TryGet(id, out var member)) throw new InvalidOperationException("配方缺少名单成员。");
                return member.skillLoadout.PassiveSkills.Select(passive => passive.PassiveSkillId);
            }).Distinct();
            var reload = configs.ReloadFromDtoArrays(new Dictionary<Type, Array>
            {
                [typeof(CharacterDTO)] = configs.GetAllCharacters().Select(character => configs.GetDto<CharacterDTO>(character.Id)).ToArray(),
                [typeof(SkillDTO)] = new[] { MakeSkill(BattleCastFirstSlot, shotFlow), MakeSkill(BattleCastSecondSlot, emptyFlow) },
                [typeof(PassiveSkillDTO)] = passiveIds.Select(id => new PassiveSkillDTO { Id = id }).ToArray(),
                [typeof(ProjectileDTO)] = new[] { new ProjectileDTO { Id = BattleFlightTemplate, Speed = speed, LifetimeMs = 375,
                    MaxDistance = 40, CollisionLayerMask = firstHit ? MobaCollisionLayers.UnitMask : BattleFlightMask,
                    OnHitEffectId = firstHit ? damagePlan : 0, HitPolicyKind = (int)ProjectileHitPolicyKind.ExitOnHit } },
                [typeof(SkillFlowDTO)] = new[]
                {
                    new SkillFlowDTO { Id = shotFlow, Phases = new[] { new SkillPhaseDTO { Type = (int)SkillPhaseType.RulePlan,
                        PhaseId = "flight", RulePlan = new SkillRulePlanPhaseDTO { TriggerIds = new[] { triggerId }, AbortOnFailure = true } } } },
                    new SkillFlowDTO { Id = emptyFlow, Phases = new[] { new SkillPhaseDTO { Type = (int)SkillPhaseType.Delay,
                        PhaseId = "empty", Delay = new SkillDelayPhaseDTO { DelayMs = 1 } } } },
                },
            }, strict: false);
            if (!reload.Succeeded) throw new InvalidOperationException("无法配置本地逻辑弹体配方。");
            var overlay = new TriggerPlanJsonDatabase();
            overlay.LoadFromJson(@"{""format"":""runtime"",""formatVersion"":1,""triggers"":[
                {""triggerId"":982102,""actions"":[{""actionId"":982104,""arity"":0}]}]}");
            services.Resolve<TriggerPlanJsonDatabase>().MergeFrom(overlay);
            if (firstHit)
            {
                var hitPlan = new TriggerPlanJsonDatabase();
                hitPlan.LoadFromJson($@"{{""format"":""runtime"",""formatVersion"":1,""triggers"":[
                    {{""triggerId"":{damagePlan},""actions"":[{{""actionId"":{TriggeringConstants.GiveDamageId.Value},""arity"":0,
                        ""args"":{{""damage_type"":{{""Kind"":""Const"",""ConstValue"":{(int)DamageType.True}}},
                            ""damage_value"":{{""Kind"":""Const"",""ConstValue"":20}}}}}}]}}]}}");
                services.Resolve<TriggerPlanJsonDatabase>().MergeFrom(hitPlan);
            }
            services.Resolve<ActionRegistry>().Register<NamedAction0<object, object, IWorldResolver>>(new ActionId(actionId),
                (args, _, action) =>
                {
                    if (!(args is SkillPipelineContext casts) || !casts.TryGetOrigin(out var origin))
                    {
                        action.Control.RejectAction("离线弹体配方缺少正式施法来源。");
                        return;
                    }
                    var source = new ProjectileSourceContext(casts.CasterActorId, 0, BattleFlightTemplate, origin.ImmediateContextId,
                        origin.EffectiveRootContextId, origin.OwnerContextId, casts.RuntimeHandle, in origin);
                    if (!action.Context.Resolve<MobaProjectileService>().Shoot(casts.CasterActorId, ProjectileEmitterType.Linear,
                            BattleFlightTemplate, speed, BattleFlightLifetimeFrames, 40, casts.AimPos, casts.AimDir, in source))
                        action.Control.RejectAction("正式弹体发射入口拒绝离线配方。");
                }, isDeterministic: true);

            SkillDTO MakeSkill(int slot, int flow) => new SkillDTO { Id = skills[slot - 1].SkillId, Name = "离线逻辑弹体",
                CastFlowId = flow, AllowCastWithoutTarget = true };
        }

        /// <summary>
        /// 在单施法者空场运行正式技能；用权威名单截面恢复正式世界，再按原 Tick 重演未终结输入。
        /// </summary>
        private static IEnumerable<LocalStateSyncReplay> CaptureSkillMotionTrack(bool rejected, Guid stream, Guid inputGeneration,
            AuthoritativeStateRecoveryRuntime recovery, Func<int> readAppliedTick,
            Func<int, LocalStateSyncReplay.ActorPose> readCommittedPose,
            Action<PresentationCueData[], float> inspectInFlightHud)
        {
            const int hero = 3005, motionSlot = 3, otherSlot = 2, firstTick = 5;
            const float delta = 1f / BattleCastTickRate;
            var anchorTick = rejected ? 8 : 3;
            var inputTick = rejected ? 14 : firstTick;
            var deliveryTick = rejected ? 17 : 14;
            var movingTick = inputTick + 2;
            var movingDeliveryTick = deliveryTick + 1;
            const int settledTick = 430, confirmationTick = 434, endTick = confirmationTick + 1;
            var terminal = rejected ? 1L : 0L;
            var pendingSequence = terminal + 1;
            var first = new SkillInputEvent(motionSlot, SkillInputPhase.Press, aimPos: new Vec3(0, 0, 6),
                aimDir: new Vec3(0, 0, 1), targetFrame: firstTick, inputSequence: 1);
            var pending = rejected
                ? new SkillInputEvent(motionSlot, SkillInputPhase.Press, aimPos: new Vec3(6, 0, 0),
                    aimDir: new Vec3(1, 0, 0), targetFrame: inputTick, inputSequence: pendingSequence)
                : first;
            using var authority = BuildSkillMotionWorld("scenario-skill-motion-reference");
            var services = authority.Services;
            var clock = (FrameTime)services.Resolve<IFrameTime>();
            var actors = services.Resolve<MobaActorRegistry>();
            var cast = services.Resolve<SkillCastCoordinator>();
            var ids = actors.CopyActorIdsInOrder();
            if (ids.Count != 1 || !actors.TryGet(ids[0], out var actor))
                throw new InvalidOperationException("技能运动配方必须只有一个施法者。");
            var actorId = ids[0];
            var scope = new LocalStateSyncCastScope(recovery.LocalReplayGeneration, 1, stream, inputGeneration,
                1, actorId, actors.GetEntityVersion(actorId));
            var candidates = 0;
            var session = recovery.AttachLocalBattleCast(in scope, delta,
                () => BuildSkillMotionWorld($"scenario-skill-motion-candidate-{++candidates}"), observeActorPose: true);
            var initialPosition = actor.transform.Value.Position;
            const long fullRevision = 1;
            var initial = Snapshot(0, fullRevision, 0);
            yield return null;
            Deliver(in initial, CaptureSettled(), 0);
            var anchor = default(GatewayStateSyncSnapshot);
            var anchorEconomy = default(LocalStateSyncCastEconomy);
            LocalStateSyncBattleRosterCut anchorRoster = null;
            var moving = default(GatewayStateSyncSnapshot);
            var movingEconomy = default(LocalStateSyncCastEconomy);
            LocalStateSyncBattleRosterCut movingRoster = null;
            var settled = default(GatewayStateSyncSnapshot);
            var settledEconomy = default(LocalStateSyncCastEconomy);
            LocalStateSyncBattleRosterCut settledRoster = null;
            var reference = new LocalStateSyncBattleCastObservation[endTick + 1];
            var checkpoints = new List<LocalStateSyncReplay.Checkpoint>(endTick + 1);
            LocalStateSyncReplay.SkillAuthorityDelivery firstDelivery = null, movingDelivery = null, lastDelivery = null;
            string oldRejection = null;
            for (var tick = 0; tick <= endTick; tick++)
            {
                if (tick % 32 == 0 || tick == deliveryTick || tick == movingDeliveryTick || tick == confirmationTick)
                    yield return null;
                if (tick != 0)
                {
                    clock.StepTo(new FrameIndex(tick), delta);
                    if (tick == inputTick && !cast.TryHandleInputResult(actorId, in pending).Success)
                        throw new InvalidOperationException($"正式权威技能运动输入在 Tick {tick} 被拒绝。");
                    authority.Tick(delta);
                    SkillInputEvent? predictedInput = tick == inputTick ? pending : tick == firstTick ? first : (SkillInputEvent?)null;
                    if (!session.Advance(tick, predictedInput) || !session.HasPrediction || session.PublishedTick != tick)
                        throw new InvalidOperationException($"技能运动预测未推进到 Tick {tick}。", session.LastCandidateFailure);
                    if (tick == inputTick) oldRejection = session.LastInputRejection;
                }
                var before = session.Observation;
                var pose = actor.transform.Value;
                reference[tick] = new LocalStateSyncBattleCastObservation(tick, ReadEconomy(), pose.Position,
                    rotation: pose.Rotation, motionCount: services.Resolve<MobaContinuousManager>().GetAllContinuous()
                        .Count(instance => instance is AbilityKit.Demo.Moba.Services.Motion.MobaMotionContinuousRuntime));
                if (tick == anchorTick)
                {
                    anchorEconomy = CaptureSettled();
                    anchor = Snapshot(tick, 2, fullRevision);
                    var stamp = new LocalStateSyncCastStamp(in scope, tick, anchor.SnapshotId);
                    anchorRoster = LocalStateSyncBattleRosterCut.Capture(services, in stamp, anchor.Actors);
                }
                if (tick == deliveryTick)
                {
                    var previous = session.PublishedWorld;
                    var coverage = LocalStateSyncBattleCastCoverage.ForRoster(anchorRoster);
                    Deliver(in anchor, anchorEconomy, terminal, coverage);
                    if (candidates != 2 || ReferenceEquals(previous, session.PublishedWorld) ||
                        session.PublishedTick != tick || session.PendingCount != 1 ||
                        session.TerminalThrough != terminal || session.LastReplay.Count != deliveryTick - anchorTick)
                        throw new InvalidOperationException("技能运动候选没有正确裁剪输入并追到交付 Tick。");
                    foreach (var step in session.LastReplay)
                    {
                        if (!step.State.Equals(reference[step.Tick]) || step.Rejection != null ||
                            step.Input != (step.Tick == inputTick ? pendingSequence : (long?)null))
                            throw new InvalidOperationException($"候选 Tick {step.Tick} 的正式技能运动与权威参考不一致：" +
                                $"输入拒绝={step.Rejection ?? "无"}，位置={step.State.Position}/{reference[step.Tick].Position}，" +
                                $"位移实例数={step.State.MotionCount}/{reference[step.Tick].MotionCount}。");
                    }
                    firstDelivery = RecordAuthorityDelivery(session, state => ToSkillState(state, true));
                    var corrected = session.Observation.Position;
                    if (corrected.Equals(initialPosition) || before.Position.Equals(initialPosition) ||
                        before.Equals(session.Observation) == rejected || (!rejected && oldRejection != null) ||
                        corrected.Equals(reference[tick - 1].Position))
                        throw new InvalidOperationException($"技能运动对照不成立：旧预测={before.Position}，发布={corrected}，" +
                            $"前一权威 Tick={reference[tick - 1].Position}，初始={initialPosition}，旧输入结果={oldRejection ?? "接收"}。");
                }
                if (tick == settledTick)
                {
                    settled = Snapshot(tick, 4, fullRevision);
                    settledEconomy = ReadEconomy();
                    var stamp = new LocalStateSyncCastStamp(in scope, tick, settled.SnapshotId);
                    settledRoster = LocalStateSyncBattleRosterCut.Capture(services, in stamp, settled.Actors);
                    if (!settledRoster.HasSettledReceipts)
                        throw new InvalidOperationException("收招截面缺少正式技能的结算凭证。");
                }
                if (tick == confirmationTick)
                {
                    var previous = session.PublishedWorld;
                    Deliver(in settled, settledEconomy, pendingSequence, LocalStateSyncBattleCastCoverage.ForRoster(settledRoster));
                    if (candidates != 4 || ReferenceEquals(previous, session.PublishedWorld) || !before.Equals(session.Observation) ||
                        session.PublishedTick != tick || session.PendingCount != 0 || session.TerminalThrough != pendingSequence ||
                        session.LastReplay.Count != confirmationTick - settledTick)
                        throw new InvalidOperationException("最终确认没有裁剪输入并连续发布同一客户端 Tick。");
                    foreach (var step in session.LastReplay)
                    {
                        if (step.Input.HasValue || step.Rejection != null || !step.State.Equals(reference[step.Tick]))
                            throw new InvalidOperationException($"最终确认在 Tick {step.Tick} 不是与权威一致的普通追平。");
                    }
                    lastDelivery = RecordAuthorityDelivery(session, state => ToSkillState(state, true));
                }
                if (tick == movingTick)
                {
                    moving = Snapshot(tick, 3, fullRevision);
                    movingEconomy = ReadEconomy();
                    var stamp = new LocalStateSyncCastStamp(in scope, tick, moving.SnapshotId);
                    movingRoster = LocalStateSyncBattleRosterCut.Capture(services, in stamp, moving.Actors, includeReleasedMotion: true);
                }
                if (tick == movingDeliveryTick)
                {
                    var previous = session.PublishedWorld;
                    Deliver(in moving, movingEconomy, pendingSequence, LocalStateSyncBattleCastCoverage.ForRoster(movingRoster));
                    if (candidates != 3 || ReferenceEquals(previous, session.PublishedWorld) || session.PublishedTick != tick ||
                        session.PendingCount != 0 || session.TerminalThrough != pendingSequence || !before.Equals(session.Observation) ||
                        session.LastReplay.Count != tick - movingTick || session.Observation.Position.Equals(reference[movingTick].Position))
                        throw new InvalidOperationException("在途确认未终结输入并无跳变续跑到当前预测位置。");
                    foreach (var step in session.LastReplay)
                        if (step.Input.HasValue || step.Rejection != null || !step.State.Equals(reference[step.Tick]))
                            throw new InvalidOperationException($"在途截面追平 Tick {step.Tick} 不一致或重演了已终结输入。");
                    movingDelivery = RecordAuthorityDelivery(session, state => ToSkillState(state, true));
                    if (inspectInFlightHud != null)
                    {
                        var published = (EntitasWorld)((LocalStateSyncBattleCastWorld)session.PublishedWorld).ProjectionWorld;
                        var cues = published.Services.Resolve<MobaPresentationCueSnapshotService>();
                        if (cues.HasPendingLocalCueEvents)
                            throw new InvalidOperationException("在途候选不得补发历史 HUD 事件。");
                        var key = cues.ActiveCues.Values.Single(item => item.Entry.OwnerKind == "Buff").Entry.InstanceKey;
                        if (!cues.TryGetActiveCue(key, out var live))
                            throw new InvalidOperationException("追平后的候选缺少活动 Buff 提示。");
                        var entry = live.Entry;
                        entry.SnapshotKind = (int)AbilityKit.Demo.Moba.Share.PresentationCueSnapshotKind.ActiveBaseline;
                        var clockAtPublication = actor.buffs.Active.Single().Continuous;
                        var fill = clockAtPublication.RemainingSeconds /
                            (clockAtPublication.ElapsedSeconds + clockAtPublication.RemainingSeconds);
                        inspectInFlightHud(new[] { PresentationCueSnapshotMapper.Map(in entry) }, fill);
                    }
                }
                if (tick == endTick)
                    ((LocalStateSyncBattleCastWorld)session.PublishedWorld).ValidateSettledReceiptReplay();
                var applied = readAppliedTick();
                var expectedApplied = tick < deliveryTick ? 0 : tick >= confirmationTick ? settledTick :
                    tick >= movingDeliveryTick ? movingTick : anchorTick;
                if (applied != expectedApplied ||
                    (tick >= deliveryTick && !session.Observation.Equals(reference[tick])))
                    throw new InvalidOperationException("权威投影不应随重演推进，发布后的预测须保持与正式权威参考一致。");
                checkpoints.Add(new LocalStateSyncReplay.Checkpoint
                {
                    Command = tick == deliveryTick ? "迟到的施法前名单截面" :
                        tick == movingDeliveryTick ? "冲刺在途截面确认" :
                        tick == confirmationTick ? "收招后的最终权威确认" : "正式技能运动 Tick",
                    DeliveryTick = tick, BaselineTick = 0, AppliedTick = applied, Generation = scope.Generation,
                    AuthorityPose = readCommittedPose(actorId),
                    Skill = new LocalStateSyncReplay.SkillTickObservation
                    {
                        Authority = ToSkillState(reference[tick], true), OldPrediction = ToSkillState(before, true),
                        Published = ToSkillState(session.Observation, true),
                    },
                });
            }
            var replay = new LocalStateSyncReplay
            {
                CaseId = "moba-local-formal-skill-motion", Variant = rejected ? "gragas-e-rejected" : "gragas-e-match",
                Version = LocalStateSyncReplay.SkillTrackVersion, ActorModelId = hero,
                TickRate = BattleCastTickRate, Checkpoints = checkpoints.ToArray(),
                SkillDelivery = new LocalStateSyncReplay.SkillDeliveryObservation
                {
                    PrimaryLabel = "E 冷却结束（ms）", SecondaryLabel = "施法进度", PendingInputLabel = rejected ? "改向补按 E" : "E",
                    CastEconomy = true, FormalBattleCandidate = true, FormalSkillMotion = true,
                    FirstInputTick = firstTick, AnchorTick = anchorTick, InputTick = inputTick, DeliveryTick = deliveryTick,
                    TerminalThroughSequence = firstDelivery.TerminalThroughSequence,
                    PendingSequence = pendingSequence, ReplayedSequence = pendingSequence,
                    OldInputRejectCode = oldRejection, Steps = firstDelivery.Steps,
                    AdditionalDeliveries = new[] { movingDelivery, lastDelivery },
                },
            };
            replay.Validate();
            yield return replay;

            LocalStateSyncCastEconomy CaptureSettled()
            {
                if (cast.TryGetLatestRunning(actorId, out _) || services.Resolve<MobaSkillEconomyService>().PendingTransactionCount != 0 ||
                    !actor.transform.Value.Position.Equals(initialPosition))
                    throw new InvalidOperationException("技能运动配方只能从权威首次施法前恢复。");
                return ReadEconomy();
            }

            LocalStateSyncCastEconomy ReadEconomy() => new(actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                ReadSlot(motionSlot), ReadSlot(otherSlot));

            LocalStateSyncCastSlot ReadSlot(int number)
            {
                var slot = actor.skillLoadout.ActiveSkills[number - 1];
                return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
            }

            GatewayStateSyncSnapshot Snapshot(int tick, long revision, long baseline)
            {
                var pose = actor.transform.Value;
                var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
                var yaw = (float)Math.Atan2(pose.Forward.X, pose.Forward.Z);
                var row = new GatewayStateSyncActorSnapshot(actorId, pose.Position.X, pose.Position.Y, pose.Position.Z, yaw,
                    0f, 0f, hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value,
                    kind: (int)SpawnEntityKind.Character, code: hero, ownerNetId: 1);
                return CaptureAuthoritySnapshot(authority, tick, baseline == 0, new[] { row }, stream, revision, baseline);
            }

            void Deliver(in GatewayStateSyncSnapshot snapshot, LocalStateSyncCastEconomy economy, long through,
                LocalStateSyncBattleCastCoverage? typedCoverage = null)
            {
                var stamp = new LocalStateSyncCastStamp(in scope, snapshot.Frame, snapshot.SnapshotId);
                var coverage = typedCoverage ?? LocalStateSyncBattleCastCoverage.Settled(in stamp);
                var proof = new LocalStateSyncCastTerminalProof(in stamp, through);
                var result = recovery.CommitLocalBattleCastSnapshot(session, in snapshot, in stamp, in economy, proof, in coverage);
                if (result != LocalStateSyncCastResult.Published)
                    throw new InvalidOperationException($"技能运动权威截面 Tick {stamp.Tick} 未发布候选：{result}。", session.LastCandidateFailure);
            }
        }

        private static EntitasWorld BuildSkillMotionWorld(string id) => CreateBattleCastWorld(id, false, 3005,
            30050101, new[] { 30050201, 30050301, 30050401, 30050501 });

        /// <summary>
        /// 独立核证正式 E 在途提交中的 Buff 表现依赖，不接入默认回放或放宽恢复资格。
        /// </summary>
        internal static void ValidateSkillMotionTimedBuffCoverage(int inputTick, Action<MobaPresentationCueSnapshotEntry[]> inspectCues)
        {
            using var world = BuildSkillMotionWorld("scenario-skill-motion-buff-coverage");
            var services = world.Services;
            var clock = (FrameTime)services.Resolve<IFrameTime>();
            var actorId = services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder().Single();
            var cast = services.Resolve<SkillCastCoordinator>();
            var direction = inputTick > 5 ? new Vec3(1, 0, 0) : new Vec3(0, 0, 1);
            var input = new SkillInputEvent(3, SkillInputPhase.Press, aimPos: direction * 6f, aimDir: direction,
                targetFrame: inputTick, inputSequence: 1);
            const float delta = 1f / BattleCastTickRate;
            for (var tick = 1; tick <= inputTick + 2; tick++)
            {
                clock.StepTo(new FrameIndex(tick), delta);
                if (tick == inputTick && !cast.TryHandleInputResult(actorId, in input).Success)
                    throw new InvalidOperationException("正式技能未成功释放，无法核证 Buff 依赖。");
                world.Tick(delta);
            }
            inspectCues(services.Resolve<MobaPresentationCueSnapshotService>().ActiveCues.Values
                .Select(active => active.Entry)
                .Where(entry => entry.Domain == (int)PresentationCueDomain.Buff && entry.TargetActorId == actorId)
                .ToArray());
            services.Resolve<MobaBuffStateRecoveryProvider>().CaptureTimedBuffCut();
        }

        /// <summary>
        /// 用同一正式战斗装配生成独立权威参考与恢复候选，预览只记录值，不推进快照投影世界。
        /// </summary>
        private static LocalStateSyncReplay CaptureBattleCastTrack(bool confirmed, bool windup, bool movement,
            bool rejectBeforeRelease, bool retryCast, Guid stream, Guid inputGeneration,
            AuthoritativeStateRecoveryRuntime recovery, Func<int> readAppliedTick,
            Func<int, LocalStateSyncReplay.ActorPose> readAuthorityProjection,
            BattleSessionFeature host, SessionTickLoopController hostedClock,
            LocalCandidateConfigDescriptionReuse candidateConfigReuse)
        {
            var firstInput = movement ? 2 : 1;
            var authorityWindupInputTick = firstInput + 1;
            var publishedWindup = rejectBeforeRelease || retryCast;
            var anchorTick = publishedWindup ? 3 : windup ? authorityWindupInputTick + 1 : 100;
            var pendingTick = publishedWindup ? 5 : movement ? 6 : windup ? 0 : 102;
            var deliveryTick = publishedWindup ? 7 : windup ? 9 : 106;
            var nextTick = deliveryTick + 1;
            var heroId = rejectBeforeRelease ? 3007 : retryCast ? 3002 : BattleCastHero;
            var basicAttack = rejectBeforeRelease ? 30070101 : retryCast ? 30020001 : 30030101;
            var skillIds = rejectBeforeRelease ? new[] { 30070201, 30070301, 30070401, 30070501 } :
                retryCast ? new[] { 30020101, 30020201, 30020301, 30020401 } : new[] { 30030201, 30030301, 30030401 };
            var firstSlot = rejectBeforeRelease ? 1 : BattleCastFirstSlot;
            var secondSlot = rejectBeforeRelease ? 2 : BattleCastSecondSlot;
            var observeCastProgress = windup || publishedWindup;
            var pendingMovement = movement && !retryCast;
            var baselineTick = movement ? 1 : 0;
            const int releaseAtMs = 250;
            const float delta = 1f / BattleCastTickRate;
            using var authority = CreateBattleCastWorld("scenario-cast-reference", windup, heroId, basicAttack, skillIds);
            var services = authority.Services;
            var frame = (FrameTime)services.Resolve<IFrameTime>();
            var registry = services.Resolve<MobaActorRegistry>();
            var cast = services.Resolve<SkillCastCoordinator>();
            var economy = services.Resolve<MobaSkillEconomyService>();
            var actorIds = registry.CopyActorIdsInOrder();
            if (actorIds.Count != 1 || !registry.TryGet(actorIds[0], out var actor))
                throw new InvalidOperationException("正式施法配方必须只有一名施法者。");
            var actorId = actorIds[0];
            var scope = new LocalStateSyncCastScope(recovery.LocalReplayGeneration, 1, stream, inputGeneration,
                1, actorId, registry.GetEntityVersion(actorId));
            var candidateId = 0;
            var firstSequence = movement ? 2L : 1L;
            var pendingSequence = firstSequence + 1;
            var first = new SkillInputEvent(firstSlot, SkillInputPhase.Press,
                aimPos: new Vec3(0, 0, 5), aimDir: new Vec3(0, 0, 1), targetFrame: firstInput, inputSequence: firstSequence);
            var pending = retryCast
                ? new SkillInputEvent(firstSlot, SkillInputPhase.Press, aimPos: new Vec3(5, 0, 0),
                    aimDir: new Vec3(1, 0, 0), targetFrame: pendingTick, inputSequence: pendingSequence)
                : new SkillInputEvent(secondSlot, SkillInputPhase.Press, targetActorId: actorId,
                    aimPos: new Vec3(1, 0, 1), aimDir: new Vec3(0, 0, 1), targetFrame: pendingTick, inputSequence: 2);
            var session = host == null
                ? recovery.AttachLocalBattleCast(in scope, delta, CreateCandidate, observeCastProgress, movement)
                : host.AttachHostedLocalBattleCast(in scope, CreateCandidate, ReadInput, observeCastProgress, pendingMovement);
            if (movement)
            {
                frame.StepTo(new FrameIndex(baselineTick), delta);
                var initialMove = MobaActorIntent.MoveDirection(1f, 0f);
                if (!MobaMoveInputCommandHandler.TryApplyDirection(actor, actorId, cast, in initialMove))
                    throw new InvalidOperationException("正式移动基线无法接受初始方向。");
                authority.Tick(delta);
            }
            var initial = Snapshot(baselineTick, 1, 0);
            var (initialEconomy, initialCoverage) = CaptureSettled(in initial);
            Commit(in initial, in initialEconomy, movement ? 1 : 0, in initialCoverage);
            var hostedPrediction = host?.CreateHostedStateSyncPredictionProjectionSource();
            var hostedAuthority = host?.ResolveStateSyncAuthorityProjectionSource();
            if (host != null && (hostedPrediction == null || hostedAuthority == null || hostedClock == null))
                throw new InvalidOperationException("本地宿主未提供预测和权威投影源。");

            var checkpoints = new List<LocalStateSyncReplay.Checkpoint>(nextTick + 1);
            var reference = new LocalStateSyncBattleCastObservation[nextTick + 1];
            var anchor = default(GatewayStateSyncSnapshot);
            var anchorEconomy = default(LocalStateSyncCastEconomy);
            var anchorCoverage = default(LocalStateSyncBattleCastCoverage);
            var steps = new List<LocalStateSyncReplay.SkillReplayStep>(deliveryTick - anchorTick);
            string oldRejection = null;
            long? replayed = null;
            long? correctedProjectionEpoch = null;
            for (var tick = baselineTick; tick <= nextTick; tick++)
            {
                if (tick > baselineTick)
                {
                    frame.StepTo(new FrameIndex(tick), delta);
                    if ((movement && tick == 2) || (pendingMovement && tick == pendingTick))
                    {
                        var intent = tick == 2 ? MobaActorIntent.MoveDirection(1f, 0f) : MobaActorIntent.MoveDirection(0f, 1f);
                        if (!MobaMoveInputCommandHandler.TryApplyDirection(actor, actorId, cast, in intent))
                            throw new InvalidOperationException($"正式权威参考拒绝 Tick {tick} 的移动。");
                    }
                    else if (windup && tick == authorityWindupInputTick)
                        CastReference(new SkillInputEvent(firstSlot, SkillInputPhase.Press,
                            aimPos: first.AimPos, aimDir: first.AimDir, targetFrame: tick, inputSequence: first.InputSequence));
                    else if (tick == pendingTick) CastReference(in pending);
                    else if (tick == firstInput && confirmed) CastReference(in first);
                    authority.Tick(delta);
                    if (hostedClock != null) hostedClock.MainTick(delta);
                    else
                    {
                        var input = ReadInput(tick);
                        if (!(input.Move is { } move
                                ? session.AdvanceMovement(tick, move.Sequence, move.Dx, move.Dz)
                                : session.Advance(tick, input.Press)))
                            throw new InvalidOperationException($"本地诊断输入未封存到 Tick {tick}。");
                    }
                    if (!session.HasPrediction || session.PublishedTick != tick)
                        throw new InvalidOperationException($"正式施法预测未推进到 Tick {tick}。", session.LastCandidateFailure);
                }
                reference[tick] = new LocalStateSyncBattleCastObservation(tick, ReadEconomy(), actor.transform.Value.Position,
                    observeCastProgress && cast.TryGetLatestRunning(actorId, out var active) ? active.ElapsedMs : (int?)null,
                    movement ? actor.transform.Value.Rotation : (Quat?)null);
                var beforeCommit = ToSkillState(session.Observation, movement, ReadHostedPose(hostedPrediction, tick));
                var oldProjectionEpoch = hostedPrediction?.ProjectionEpoch;
                if (!windup && tick == pendingTick) oldRejection = session.LastInputRejection;
                if (tick == anchorTick)
                {
                    anchor = Snapshot(tick, 2, 1);
                    if (windup)
                    {
                        var stamp = Stamp(in anchor);
                        var windupCut = LocalStateSyncWindupCut.Capture(authority, in stamp, firstSlot, secondSlot);
                        anchorEconomy = windupCut.Economy;
                        anchorCoverage = LocalStateSyncBattleCastCoverage.InFlight(windupCut);
                    }
                    else (anchorEconomy, anchorCoverage) = CaptureSettled(in anchor);
                }
                if (tick == deliveryTick)
                {
                    if (publishedWindup && (beforeCommit.CastElapsedMs is not int elapsed || elapsed >= releaseAtMs ||
                        beforeCommit.ManaRaw >= initialEconomy.ManaRaw || beforeCommit.PrimaryCooldownEndMs <= 0))
                        throw new InvalidOperationException($"发射前拒绝配方缺少正式前摇或经济状态：" +
                            $"进度={beforeCommit.CastElapsedMs}, 法力={beforeCommit.ManaRaw}/{initialEconomy.ManaRaw}, " +
                            $"冷却结束={beforeCommit.PrimaryCooldownEndMs}。");
                    var previousWorld = session.PublishedWorld;
                    Commit(in anchor, in anchorEconomy, firstSequence, in anchorCoverage);
                    if (session.PublishedTick != tick || session.PendingCount != (pendingTick == 0 ? 0 : 1) || candidateId != 2)
                        throw new InvalidOperationException("正式施法候选未在追平后接管，或错误裁剪了输入。");
                    if (ReferenceEquals(previousWorld, session.PublishedWorld))
                        throw new InvalidOperationException("正式施法候选追平后必须替换原发布世界。");
                    if (retryCast && (session.Observation.CastElapsedMs is not int restarted || restarted >= beforeCommit.CastElapsedMs))
                        throw new InvalidOperationException("补按配方需要重演后产生一段更晚起手的前摇。");
                    foreach (var step in session.LastReplay)
                    {
                        if (!step.State.Equals(reference[step.Tick]) || step.Rejection != null ||
                            step.Input != (step.Tick == pendingTick ? pendingSequence : (long?)null))
                            throw new InvalidOperationException($"Tick {step.Tick} 的正式候选观测或输入与权威参考不符。");
                        if (step.Input.HasValue) replayed = step.Input;
                        steps.Add(new LocalStateSyncReplay.SkillReplayStep { Tick = step.Tick, State = ToSkillState(step.State, movement) });
                    }
                }
                if (readAppliedTick() != (tick < deliveryTick ? baselineTick : anchorTick) ||
                    (tick >= deliveryTick && !session.Observation.Equals(reference[tick])))
                    throw new InvalidOperationException("权威投影 Tick 不应随候选推进，发布结果须与权威参考一致。");

                var published = ToSkillState(session.Observation, movement, ReadHostedPose(hostedPrediction, tick));
                if (hostedPrediction != null && tick == deliveryTick)
                {
                    correctedProjectionEpoch = hostedPrediction.ProjectionEpoch;
                    if (correctedProjectionEpoch == oldProjectionEpoch)
                        throw new InvalidOperationException("追平后预测投影仍引用旧世界。");
                }
                if (hostedPrediction != null && tick == nextTick && hostedPrediction.ProjectionEpoch != correctedProjectionEpoch)
                    throw new InvalidOperationException("继续预测时不应再次替换投影世界。");

                checkpoints.Add(new LocalStateSyncReplay.Checkpoint
                {
                    Command = tick == deliveryTick ? "迟到施法截面" : tick == nextTick ? "接管后继续预测" : "正式战斗 Tick",
                    DeliveryTick = tick, BaselineTick = baselineTick, Generation = scope.Generation, AppliedTick = readAppliedTick(),
                    AuthorityPose = movement ? ReadHostedPose(hostedAuthority, readAppliedTick()) ?? readAuthorityProjection(actorId) : null,
                    Skill = new LocalStateSyncReplay.SkillTickObservation
                    {
                        Authority = ToSkillState(reference[tick], movement), OldPrediction = beforeCommit,
                        Published = published,
                    },
                });
            }

            var replay = new LocalStateSyncReplay
            {
                CaseId = "moba-local-formal-battle-cast",
                Variant = retryCast ? "jinx-w-retry-windup" : rejectBeforeRelease ? "lux-q-pre-release-rejected" :
                    windup ? "battle-cast-windup" :
                    confirmed ? "battle-cast-confirmed" : "battle-cast-rejected",
                Version = LocalStateSyncReplay.SkillTrackVersion, TickRate = BattleCastTickRate, Checkpoints = checkpoints.ToArray(),
                ActorModelId = movement ? heroId : (int?)null,
                SkillDelivery = new LocalStateSyncReplay.SkillDeliveryObservation
                {
                    PrimaryLabel = retryCast ? "W 冷却结束（ms）" : rejectBeforeRelease ? "Q 冷却结束（ms）" :
                        windup ? "冷却结束（ms）" : "W（槽 2）",
                    SecondaryLabel = observeCastProgress ? "施法进度" : "E（槽 3）",
                    PendingInputLabel = retryCast ? "补按 W" : null,
                    PreviewCastSkillId = publishedWindup ? skillIds[firstSlot - 1] : (int?)null,
                    PreviewCastingPath = retryCast ? "life/alive/action/casting.powpow" : null,
                    CastEconomy = true, FormalBattleCandidate = true, FormalWindup = windup, FormalMovement = movement,
                    FirstInputTick = firstInput, AnchorTick = anchorTick, InputTick = pendingTick, DeliveryTick = deliveryTick,
                    TerminalThroughSequence = session.TerminalThrough, PendingSequence = pendingTick == 0 ? 0 : pendingSequence,
                    ReplayedSequence = replayed, OldInputRejectCode = oldRejection, Steps = steps.ToArray(),
                },
            };
            replay.Validate();
            return replay;

            EntitasWorld CreateCandidate() => CreateBattleCastWorld($"scenario-cast-candidate-{++candidateId}",
                windup, heroId, basicAttack, skillIds, candidateConfigReuse: candidateConfigReuse);

            (SkillInputEvent? Press, (long Sequence, float Dx, float Dz)? Move) ReadInput(int tick)
            {
                if (pendingMovement && tick == pendingTick) return (null, (pendingSequence, 0f, 1f));
                return (tick == firstInput ? first : tick == pendingTick ? pending : (SkillInputEvent?)null, null);
            }

            LocalStateSyncReplay.ActorPose ReadHostedPose(BattleWorldProjectionViewSource source, int expectedTick)
            {
                if (source == null) return null;
                if (source.TryGetProjection(out var producer, out var projectedTick) && projectedTick == expectedTick)
                {
                    var sample = producer.ExtractFull(actorId);
                    if (sample.ActorId == actorId) return ToPose(sample);
                }
                throw new InvalidOperationException($"宿主未在 Tick {expectedTick} 提供角色 {actorId} 的投影。");
            }

            void CastReference(in SkillInputEvent input)
            {
                var result = cast.TryHandleInputResult(actorId, in input);
                if (!result.Success) throw new InvalidOperationException($"正式权威参考拒绝输入：{result.Code}。");
            }

            void Commit(in GatewayStateSyncSnapshot snapshot, in LocalStateSyncCastEconomy state, long through,
                in LocalStateSyncBattleCastCoverage coverage)
            {
                var stamp = Stamp(in snapshot);
                var proof = new LocalStateSyncCastTerminalProof(in stamp, through);
                var result = host == null
                    ? recovery.CommitLocalBattleCastSnapshot(session, in snapshot, in stamp, in state, proof, in coverage)
                    : host.DeliverHostedLocalBattleSnapshot(session, in snapshot, in stamp, in state, proof, in coverage);
                if (result != LocalStateSyncCastResult.Published)
                    throw new InvalidOperationException("正式恢复入口未发布已追平的施法候选。", session.LastCandidateFailure);
            }

            LocalStateSyncCastStamp Stamp(in GatewayStateSyncSnapshot snapshot) =>
                new(in scope, snapshot.Frame, snapshot.SnapshotId);

            GatewayStateSyncSnapshot Snapshot(int tick, long revision, long baseline)
            {
                var position = actor.transform.Value.Position;
                var forward = actor.transform.Value.Forward;
                var yaw = movement ? (float)Math.Atan2(forward.X, forward.Z) : 0f;
                var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
                var sample = new GatewayStateSyncActorSnapshot(actorId, position.X, position.Y, position.Z, yaw, 0f, 0f,
                    hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, kind: (int)SpawnEntityKind.Character,
                    code: heroId, ownerNetId: 1);
                return CaptureAuthoritySnapshot(authority, tick, baseline == 0, new[] { sample }, stream, revision, baseline);
            }

            (LocalStateSyncCastEconomy Economy, LocalStateSyncBattleCastCoverage Coverage) CaptureSettled(in GatewayStateSyncSnapshot snapshot)
            {
                var tick = snapshot.Frame;
                if (frame.Frame.Value != tick || cast.TryGetLatestRunning(actorId, out _) || economy.PendingTransactionCount != 0 ||
                    economy.GetGlobalCooldownEndTimeMs(actorId) > tick * 1000L / BattleCastTickRate)
                    throw new InvalidOperationException($"Tick {tick} 仍有不可恢复的施法依赖。");
                var stamp = Stamp(in snapshot);
                return (ReadEconomy(), movement
                    ? LocalStateSyncBattleCastCoverage.ForRoster(LocalStateSyncBattleRosterCut.Capture(services, in stamp, snapshot.Actors))
                    : LocalStateSyncBattleCastCoverage.Settled(in stamp));
            }

            LocalStateSyncCastEconomy ReadEconomy() => new LocalStateSyncCastEconomy(
                actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                ReadSlot(firstSlot), ReadSlot(secondSlot));

            LocalStateSyncCastSlot ReadSlot(int number)
            {
                var slot = actor.skillLoadout.ActiveSkills[number - 1];
                return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
            }
        }

        private static LocalStateSyncReplay.SkillState ToSkillState(LocalStateSyncBattleCastObservation observation, bool movement,
            LocalStateSyncReplay.ActorPose projectedPose = null) =>
            new LocalStateSyncReplay.SkillState
            {
                ManaRaw = observation.Economy.ManaRaw,
                PrimaryCooldownEndMs = observation.Economy.First.EndMs,
                SecondaryCooldownEndMs = observation.Economy.Second.EndMs,
                CastElapsedMs = observation.CastElapsedMs,
                PositionX = movement ? observation.Position.X : (float?)null,
                PositionY = movement ? observation.Position.Y : (float?)null,
                PositionZ = movement ? observation.Position.Z : (float?)null,
                Pose = projectedPose ?? (movement && observation.Rotation is { } rotation
                    ? ToPose(new Transform3(observation.Position, rotation, Vec3.One)) : null),
            };

        /// <summary>
        /// 权威侧执行对手技能并真实拒绝本地输入。只在撞击结算、控制结束后捕获名单，
        /// 让正式会话裁剪已终结的按键，再从该截面追平并切换预测世界。
        /// </summary>
        private static LocalStateSyncReplay CaptureRemoteDirectionTrack(bool reverse, Guid stream, Guid inputGeneration,
            AuthoritativeStateRecoveryRuntime recovery)
        {
            const int hero = 3003, basic = 30030101;
            const float delta = 1f / BattleCastTickRate;
            var skills = new[] { 30030201, 30030301, 30030401, 30030501 };
            var opponent = new PlayerId("2");
            var roster = new[]
            {
                new MobaPlayerLoadout(Player, 1, hero, hero, 1, basic, skills, 0,
                    hasSpawnPosition: 1, spawnX: 90, spawnZ: 100, enableBrainOnSpawn: false),
                new MobaPlayerLoadout(opponent, 2, hero, hero, 1, basic, skills, 0,
                    hasSpawnPosition: 1, spawnX: 100, spawnZ: 100, enableBrainOnSpawn: false),
            };
            using var authority = Build("reference");
            var services = authority.Services;
            var players = services.Resolve<MobaPlayerActorMapService>();
            var actors = services.Resolve<MobaActorRegistry>();
            var clock = (FrameTime)services.Resolve<IFrameTime>();
            var cast = services.Resolve<SkillCastCoordinator>();
            if (!players.TryGetActorId(Player, out var ownerId) || !actors.TryGet(ownerId, out var owner) ||
                !players.TryGetActorId(opponent, out var remoteId) || !actors.TryGet(remoteId, out var remote))
                throw new InvalidOperationException("远端方向配方缺少正式战斗名单。");
            var remoteVersion = actors.GetEntityVersion(remoteId);
            var scope = new LocalStateSyncCastScope(recovery.LocalReplayGeneration, 1, stream, inputGeneration,
                1, ownerId, actors.GetEntityVersion(ownerId));
            var candidateCount = 0;
            var session = recovery.AttachLocalBattleCast(in scope, delta, () => Build($"candidate-{++candidateCount}"));
            if (!session.EnableRemoteDirection(remoteId, remoteVersion)) throw new InvalidOperationException("不能绑定远端方向。");

            var checkpoints = new List<LocalStateSyncReplay.Checkpoint>();
            var anchor = default((GatewayStateSyncSnapshot Snapshot, LocalStateSyncCastStamp Stamp,
                LocalStateSyncCastEconomy Economy, LocalStateSyncBattleCastCoverage Coverage));
            LocalStateSyncReplay.ActorPose lastPose = null;
            for (var tick = 1; tick <= 8; tick++)
            {
                clock.StepTo(new FrameIndex(tick), delta);
                if (tick == 1 || tick == 3 && reverse || tick == 7)
                {
                    var direction = MobaActorIntent.MoveDirection(0f, tick == 1 ? 1f : tick == 3 ? -1f : 0f);
                    if (!MobaMoveInputCommandHandler.TryApplyDirection(remote, remoteId, cast, in direction))
                        throw new InvalidOperationException("权威方向输入未执行。");
                }
                authority.Tick(delta);
                var observed = ToPose(remote.transform.Value);
                if (tick == 1)
                {
                    Observe(1, 1f);
                    Deliver(Capture(1, 1));
                }
                else
                {
                    if (tick == 2)
                    {
                        Observe(2, 1f);
                        anchor = Capture(2, 2);
                    }
                    if (tick == 7) Observe(7, 0f);
                    if (!session.Advance(tick, null) || !session.HasPrediction)
                        throw new InvalidOperationException($"远端预测未推进到 Tick {tick}。", session.LastCandidateFailure);
                }
                var before = ReadPrediction();
                if (tick == 4)
                {
                    Observe(3, reverse ? -1f : 1f);
                    var previous = session.PublishedWorld;
                    Deliver(anchor);
                    var published = ReadPrediction();
                    if (before == null || published == null || published.Matches(before) == reverse || !published.Matches(observed) ||
                        ReferenceEquals(previous, session.PublishedWorld) || session.PublishedTick != 4 || session.PendingCount != 0 ||
                        session.TerminalThrough != 0 || session.LastReplay.Count != 2 || session.LastReplay.Any(step => step.Input.HasValue))
                        throw new InvalidOperationException("远端方向候选未在当前 Tick 发布正确的追平结果。");
                }
                if (tick == 8) Deliver(Capture(8, 3));
                var prediction = ReadPrediction();
                if (tick == 5 && (prediction == null || !prediction.Matches(observed) || prediction.Matches(lastPose)) ||
                    (tick == 6 || tick == 7) && prediction != null || tick == 8 && (prediction == null || !prediction.Matches(observed)))
                    throw new InvalidOperationException($"远端预测接续或超期边界错误：Tick {tick}。");
                if (tick == 6 && !session.ObserveRemoteDirection(in scope, remoteId, remoteVersion, 3, 0, reverse ? -1f : 1f))
                    throw new InvalidOperationException("同一方向观测应可幂等投递。");
                lastPose = prediction;
                checkpoints.Add(new LocalStateSyncReplay.Checkpoint
                {
                    Command = tick switch
                    {
                        4 => reverse ? "迟到反向 · 已追平并切换" : "方向吻合 · 同 Tick 无跳变",
                        5 => "接续 · 正式世界继续移动",
                        6 or 7 => "超期 · 仅显示权威参考",
                        8 => "新权威基线 · 停止观测恢复",
                        _ => "远端方向 · 双世界对照",
                    },
                    DeliveryTick = tick, Generation = scope.Generation, BaselineTick = 1, AppliedTick = session.AuthorityTick,
                    Authority = (int)Math.Round(observed.Z * 1000f), AuthorityPose = observed,
                    Prediction = prediction == null ? (int?)null : (int)Math.Round(prediction.Z * 1000f), PredictionPose = prediction,
                    PredictionWaiting = prediction == null, Steps = Array.Empty<LocalStateSyncReplay.ReplayStep>(),
                });
            }
            var replay = new LocalStateSyncReplay
            {
                CaseId = "moba-local-remote-direction", Variant = reverse ? "reverse" : "match", ActorModelId = hero,
                TickRate = BattleCastTickRate, DualWorldPoseTrack = true, Checkpoints = checkpoints.ToArray(),
            };
            replay.Validate();
            return replay;

            EntitasWorld Build(string id) => CreateBattleCastWorld($"scenario-remote-direction-{id}", false,
                hero, basic, skills, roster: roster);

            void Observe(int tick, float dz)
            {
                if (session.ObserveRemoteDirection(in scope, remoteId, remoteVersion + 1, tick, 0, dz) ||
                    !session.ObserveRemoteDirection(in scope, remoteId, remoteVersion, tick, 0, dz))
                    throw new InvalidOperationException("远端方向观测生命周期不正确。");
            }

            LocalStateSyncReplay.ActorPose ReadPrediction() => session.TryReadRemotePrediction(out var position, out var rotation)
                ? ToPose(new Transform3(position, rotation, Vec3.One)) : null;

            (GatewayStateSyncSnapshot Snapshot, LocalStateSyncCastStamp Stamp, LocalStateSyncCastEconomy Economy,
                LocalStateSyncBattleCastCoverage Coverage) Capture(int tick, long revision)
            {
                var rows = actors.CopyActorIdsInOrder().Select(id =>
                {
                    if (!actors.TryGet(id, out var member)) throw new InvalidOperationException("权威名单不完整。");
                    var transform = member.transform.Value;
                    var yaw = (float)Math.Atan2(transform.Forward.X, transform.Forward.Z);
                    var hp = member.resourceContainer.Value.Map[ResourceType.Hp];
                    return new GatewayStateSyncActorSnapshot(id, transform.Position.X, transform.Position.Y, transform.Position.Z,
                        yaw, 0, 0, hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)member.team.Value,
                        kind: (int)SpawnEntityKind.Character, code: hero, ownerNetId: id == ownerId ? 1 : 2);
                }).ToArray();
                var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                var snapshot = CaptureAuthoritySnapshot(authority, tick, revision == 1, rows, stream, revision, revision == 1 ? 0 : 1);
                var economy = new LocalStateSyncCastEconomy(owner.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                    Slot(BattleCastFirstSlot), Slot(BattleCastSecondSlot));
                return (snapshot, stamp, economy, LocalStateSyncBattleCastCoverage.ForRoster(
                    LocalStateSyncBattleRosterCut.Capture(services, in stamp, rows)));
            }

            LocalStateSyncCastSlot Slot(int number)
            {
                var slot = owner.skillLoadout.ActiveSkills[number - 1];
                return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
            }

            void Deliver((GatewayStateSyncSnapshot Snapshot, LocalStateSyncCastStamp Stamp, LocalStateSyncCastEconomy Economy,
                LocalStateSyncBattleCastCoverage Coverage) cut)
            {
                var proof = new LocalStateSyncCastTerminalProof(in cut.Stamp, 0);
                if (recovery.CommitLocalBattleCastSnapshot(session, in cut.Snapshot, in cut.Stamp, in cut.Economy, proof, in cut.Coverage)
                    != LocalStateSyncCastResult.Published)
                    throw new InvalidOperationException($"远端运动截面未发布：Tick {cut.Stamp.Tick}。", session.LastCandidateFailure);
            }
        }

        private static LocalStateSyncReplay CaptureOpponentCastDenialTrack(Guid stream, Guid inputGeneration,
            AuthoritativeStateRecoveryRuntime recovery, Func<int> readAppliedTick,
            Func<int, LocalStateSyncReplay.ActorPose> readCommittedPose)
        {
            const int annie = 3003, gragas = 3005, wSlot = 2, otherSlot = 3, wSkill = 30030301;
            const long sequence = 1;
            const int initialTick = 1, maxTick = 120, deliveryLag = 2, tailTicks = 12;
            const float delta = 1f / BattleCastTickRate;
            var opponent = new PlayerId("2");
            var skills = new[] { 30030201, wSkill, 30030401, 30030501 };
            var roster = new[]
            {
                new MobaPlayerLoadout(Player, 2, annie, annie, 1, 30030101, skills, 0,
                    hasSpawnPosition: 1, spawnX: 100, spawnZ: 103, enableBrainOnSpawn: false),
                new MobaPlayerLoadout(opponent, 1, gragas, gragas, 1, 30050101,
                    new[] { 30050201, 30050301, 30050401, 30050501 }, 0,
                    hasSpawnPosition: 1, spawnX: 100, spawnZ: 100, enableBrainOnSpawn: false),
            };
            using var authority = BuildWorld("scenario-opponent-cast-reference");
            var services = authority.Services;
            var players = services.Resolve<MobaPlayerActorMapService>();
            var registry = services.Resolve<MobaActorRegistry>();
            var clock = (FrameTime)services.Resolve<IFrameTime>();
            var cast = services.Resolve<SkillCastCoordinator>();
            if (!players.TryGetActorId(Player, out var actorId) || !registry.TryGet(actorId, out var actor) ||
                !players.TryGetActorId(opponent, out var opponentId))
                throw new InvalidOperationException("对手拦截配方缺少正式战斗角色。");
            var scope = new LocalStateSyncCastScope(recovery.LocalReplayGeneration, 1, stream, inputGeneration,
                1, actorId, registry.GetEntityVersion(actorId));
            var candidates = 0;
            var session = recovery.AttachLocalBattleCast(in scope, delta,
                () => BuildWorld($"scenario-opponent-cast-candidate-{++candidates}"), observeCastProgress: true);
            clock.StepTo(new FrameIndex(initialTick), delta);
            authority.Tick(delta);
            var initial = Capture(initialTick, 1, 0);
            Deliver(initial, 0);

            var firstInput = 0;
            var anchorTick = 0;
            var deliveryTick = 0;
            var anchor = initial;
            LocalStateSyncReplay.SkillAuthorityDelivery delivery = null;
            var reference = new LocalStateSyncBattleCastObservation[maxTick + 1];
            var checkpoints = new List<LocalStateSyncReplay.Checkpoint>();
            for (var tick = initialTick; tick <= maxTick; tick++)
            {
                if (tick > initialTick)
                {
                    clock.StepTo(new FrameIndex(tick), delta);
                    if (tick == initialTick + 1 && !cast.TryCastBySlot(opponentId, 3, new Vec3(100, 0, 103), Vec3.Forward, 0).Success)
                        throw new InvalidOperationException("权威参考未能启动对手技能。");
                    authority.Tick(delta);
                    var blocked = cast.CheckCombatRules(actorId, wSkill).Message == "caster_execution_blocked";
                    SkillInputEvent? input = null;
                    if (firstInput == 0 && blocked)
                    {
                        firstInput = tick;
                        var press = new SkillInputEvent(wSlot, SkillInputPhase.Press, aimPos: new Vec3(100, 0, 100),
                            aimDir: new Vec3(0, 0, -1), targetFrame: tick, inputSequence: sequence);
                        if (cast.TryHandleInputResult(actorId, in press).Success)
                            throw new InvalidOperationException("权威参考没有拒绝控制期间的 W。");
                        input = press;
                    }
                    if (!session.Advance(tick, input) || !session.HasPrediction || session.PublishedTick != tick ||
                        (input.HasValue && (session.LastInputRejection != null || !session.Observation.CastElapsedMs.HasValue)))
                        throw new InvalidOperationException($"本地战斗候选未在 Tick {tick} 正常推进。", session.LastCandidateFailure);
                    if (firstInput != 0 && anchorTick == 0 && !blocked && !cast.TryGetRunningBySlot(opponentId, 3, out _))
                    {
                        anchorTick = tick;
                        deliveryTick = tick + deliveryLag;
                        anchor = Capture(tick, 2, 1);
                    }
                }

                var pose = actor.transform.Value;
                reference[tick] = new LocalStateSyncBattleCastObservation(tick, ReadEconomy(), pose.Position,
                    cast.TryGetRunningBySlot(actorId, wSlot, out var running) ? running.ElapsedMs : (int?)null, pose.Rotation);
                var before = session.Observation;
                if (tick == deliveryTick && anchorTick != 0)
                {
                    var previous = session.PublishedWorld;
                    Deliver(anchor, sequence);
                    if (candidates != 2 || ReferenceEquals(previous, session.PublishedWorld) || !before.CastElapsedMs.HasValue ||
                        session.PublishedTick != tick || session.PendingCount != 0 || session.TerminalThrough != sequence ||
                        session.LastReplay.Count != tick - anchorTick)
                        throw new InvalidOperationException($"Tick {tick} 未完成拒绝输入裁剪和同 Tick 候选切换。旧施法：{before.CastElapsedMs}。");
                    foreach (var step in session.LastReplay)
                        if (step.Input.HasValue || step.Rejection != null || !step.State.Equals(reference[step.Tick]))
                            throw new InvalidOperationException($"候选 Tick {step.Tick} 补放了 W，或没有与独立权威参考一致。");
                    delivery = RecordAuthorityDelivery(session, Observe);
                }
                var applied = readAppliedTick();
                if (applied != (delivery == null ? initialTick : anchorTick) ||
                    (delivery != null && !session.Observation.Equals(reference[tick])))
                    throw new InvalidOperationException($"Tick {tick} 的发布状态或已提交权威 Tick 不一致。");
                checkpoints.Add(new LocalStateSyncReplay.Checkpoint
                {
                    Command = tick == firstInput && firstInput != 0 ? "权威撞击拦截 W，客户端先预测起手" :
                        tick == deliveryTick && delivery != null ? "迟到的权威名单截面：终结 W，追平后发布" : "正式战斗 Tick",
                    DeliveryTick = tick, BaselineTick = initialTick, AppliedTick = applied, Generation = scope.Generation,
                    AuthorityPose = readCommittedPose(actorId),
                    Skill = new LocalStateSyncReplay.SkillTickObservation
                    {
                        Authority = Observe(reference[tick]), OldPrediction = Observe(before), Published = Observe(session.Observation),
                    },
                });
                if (delivery != null && tick == deliveryTick + tailTicks) break;
            }
            if (delivery == null || checkpoints.Count != deliveryTick + tailTicks - initialTick + 1)
                throw new InvalidOperationException("本地对手拦截配方未在预算内完成撞击、迟到交付和追平。");
            var replay = new LocalStateSyncReplay
            {
                CaseId = "moba-local-formal-opponent-cast-denial", Variant = "annie-w-gragas-e",
                Version = LocalStateSyncReplay.SkillTrackVersion, ActorModelId = annie, TickRate = BattleCastTickRate,
                Checkpoints = checkpoints.ToArray(),
                SkillDelivery = new LocalStateSyncReplay.SkillDeliveryObservation
                {
                    PrimaryLabel = "W 冷却结束（ms）", SecondaryLabel = "施法进度",
                    PreviewCastSkillId = wSkill, CastEconomy = true, FormalBattleCandidate = true,
                    FirstInputTick = firstInput, AnchorTick = anchorTick, DeliveryTick = deliveryTick,
                    TerminalThroughSequence = delivery.TerminalThroughSequence, Steps = delivery.Steps,
                },
            };
            replay.Validate();
            return replay;

            EntitasWorld BuildWorld(string id) => CreateBattleCastWorld(id, false, annie, 30030101, skills, roster: roster);

            static LocalStateSyncReplay.SkillState Observe(LocalStateSyncBattleCastObservation state) => ToSkillState(state, true);

            LocalStateSyncCastEconomy ReadEconomy() => new(actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                ReadSlot(wSlot), ReadSlot(otherSlot));

            LocalStateSyncCastSlot ReadSlot(int number)
            {
                var slot = actor.skillLoadout.ActiveSkills[number - 1];
                return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
            }

            (GatewayStateSyncSnapshot Snapshot, LocalStateSyncCastStamp Stamp, LocalStateSyncCastEconomy Economy,
                LocalStateSyncBattleCastCoverage Coverage) Capture(int tick, long revision, long baseline)
            {
                var rows = new List<GatewayStateSyncActorSnapshot>(roster.Length);
                foreach (var id in registry.CopyActorIdsInOrder())
                {
                    if ((id != actorId && id != opponentId) || !registry.TryGet(id, out var entity))
                        throw new InvalidOperationException($"Tick {tick} 出现未纳入配方的角色。");
                    var transform = entity.transform.Value;
                    var yaw = (float)Math.Atan2(transform.Forward.X, transform.Forward.Z);
                    var hp = entity.resourceContainer.Value.Map[ResourceType.Hp];
                    rows.Add(new GatewayStateSyncActorSnapshot(id, transform.Position.X, transform.Position.Y, transform.Position.Z,
                        yaw, 0, 0, hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)entity.team.Value,
                        kind: (int)SpawnEntityKind.Character, code: id == actorId ? annie : gragas, ownerNetId: id == actorId ? 1 : 2));
                }
                var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                var snapshot = CaptureAuthoritySnapshot(authority, tick, baseline == 0, rows.ToArray(), stream, revision, baseline);
                return (snapshot, stamp, ReadEconomy(), LocalStateSyncBattleCastCoverage.ForRoster(
                    LocalStateSyncBattleRosterCut.Capture(services, in stamp, rows)));
            }

            void Deliver((GatewayStateSyncSnapshot Snapshot, LocalStateSyncCastStamp Stamp, LocalStateSyncCastEconomy Economy,
                LocalStateSyncBattleCastCoverage Coverage) cut, long through)
            {
                var proof = new LocalStateSyncCastTerminalProof(in cut.Stamp, through);
                var result = recovery.CommitLocalBattleCastSnapshot(session, in cut.Snapshot, in cut.Stamp, in cut.Economy, proof, in cut.Coverage);
                if (result != LocalStateSyncCastResult.Published)
                    throw new InvalidOperationException($"权威名单截面 Tick {cut.Stamp.Tick} 未发布候选：{result}。", session.LastCandidateFailure);
            }
        }

        /// <summary>
        /// 量测现有双槽配方使用的世界工厂，不改变默认装配或记录格式。
        /// </summary>
        internal static WorldBuildTiming MeasureSettledBattleCastWorld()
        {
            var timing = new WorldBuildTiming();
            using var world = CreateBattleCastWorld("scenario-cast-build-measurement", false, BattleCastHero,
                30030101, new[] { 30030201, 30030301, 30030401 }, timing);
            return timing;
        }

        internal sealed class WorldBuildTiming
        {
            internal double ServiceSetupMs, WorldConstructionMs, InitializeMs, ConfigLoadMs;
        }

        private sealed class MeasuredConfigProfile : IMobaConfigLoadProfile
        {
            private readonly IMobaConfigLoadProfile _inner;
            private readonly WorldBuildTiming _timing;
            internal MeasuredConfigProfile(IMobaConfigLoadProfile inner, WorldBuildTiming timing)
            {
                _inner = inner;
                _timing = timing;
            }

            public string Name => _inner.Name;
            public void Load(MobaConfigDatabase database) => Measure(() => _inner.Load(database));
            public void Load(MobaConfigDatabase database, IMobaConfigLoadPipeline pipeline) =>
                Measure(() => _inner.Load(database, pipeline));

            private void Measure(Action load)
            {
                var timer = Stopwatch.StartNew();
                try { load(); }
                finally { _timing.ConfigLoadMs += timer.Elapsed.TotalMilliseconds; }
            }
        }

        /// <summary>
        /// 录制正式宿主发布的角色投影；只选中换员席位观察，不修改世界恢复策略。
        /// </summary>
        private static LocalStateSyncReplay CaptureRosterReplacementTrack(bool missingProof, Guid stream, Guid inputGeneration,
            AuthoritativeStateRecoveryRuntime recovery, BattleSessionFeature host, SessionTickLoopController hostedClock)
        {
            const int anchorTick = 12, deliveryTick = 14;
            const float delta = 1f / BattleCastTickRate;
            var skills = new[] { 30030201, 30030301, 30030401 };
            var roster = new[] { Loadout(Player, 1, 100), Loadout(new PlayerId("2"), 2, 103) };
            var newcomer = Loadout(new PlayerId("3"), 2, 107);
            using var authority = Build("reference");
            var services = authority.Services;
            var actors = services.Resolve<MobaActorRegistry>();
            var clock = (FrameTime)services.Resolve<IFrameTime>();
            var ids = actors.CopyActorIdsInOrder();
            var local = ids[0];
            var retiring = ids[1];
            var replacement = 0;
            var visibleRemote = retiring;
            var scope = new LocalStateSyncCastScope(recovery.LocalReplayGeneration, 1, stream, inputGeneration, 1, local, 1);
            var builds = 0;
            var session = host.AttachHostedLocalBattleCast(in scope, () => Build("fixed"),
                tick => (tick is 12 or 13 ? new SkillInputEvent(BattleCastFirstSlot, SkillInputPhase.Press,
                    targetFrame: tick, inputSequence: tick - 11) : (SkillInputEvent?)null, null),
                createEmptyRosterWorld: () => Build($"private-{++builds}", empty: true));
            var predictionSource = host.CreateHostedStateSyncPredictionProjectionSource();
            var points = new List<LocalStateSyncReplay.Checkpoint>();
            var delayed = default((GatewayStateSyncSnapshot Snapshot, LocalStateSyncCastStamp Stamp,
                LocalStateSyncCastEconomy Economy, LocalStateSyncBattleCastCoverage Coverage));
            object published = null;
            for (var tick = 1; tick <= 24; tick++)
            {
                clock.StepTo(new FrameIndex(tick), delta);
                if (tick == anchorTick - 1 && actors.TryGet(retiring, out var old))
                    old.AddActorDespawnRequest(0, 0, AbilityKit.Demo.Moba.Components.ActorDespawnReason.SceneCleanup, 0, 0);
                if (tick == anchorTick)
                {
                    replacement = services.Resolve<ActorIdAllocator>().Next();
                    var spec = AbilityKit.Demo.Moba.Util.Converter.MobaConverter.ToActorBuildSpec(replacement, in newcomer);
                    var request = MobaActorSpawnRequest.FromSpec(in spec);
                    request.Initializer = (member, ignoredSpec) =>
                    {
                        if (!services.Resolve<ActorEntityInitPipeline>().TryInitializeFromLoadout(member, in newcomer, out var error))
                            throw new InvalidOperationException(error);
                    };
                    if (actors.Contains(retiring) || !services.Resolve<IMobaActorSpawnService>().TrySpawn(in request, out _))
                        throw new InvalidOperationException("本地权威参考未完成角色换员。");
                    var bindings = services.Resolve<MobaPlayerActorMapService>();
                    bindings.Unbind(roster[1].PlayerId, retiring);
                    bindings.Bind(newcomer.PlayerId, replacement);
                }
                authority.Tick(delta);
                if (tick == 1)
                {
                    if (!actors.TryGet(local, out var owner)) throw new InvalidOperationException("缺少受控角色。");
                    owner.skillLoadout.ActiveSkills[BattleCastFirstSlot - 1].CooldownEndTimeMs = 10_000;
                    Expect(Capture(tick, 1), 0, LocalStateSyncCastResult.Published);
                }
                else hostedClock.MainTick(delta);

                if (tick == anchorTick) delayed = Capture(tick, 2);
                if (tick == deliveryTick)
                {
                    if (!session.HasPrediction || session.PublishedTick != tick ||
                        !predictionSource.TryGetProjection(out var before, out _) || before.ExtractFull(retiring).ActorId != retiring ||
                        before.ExtractFull(replacement).ActorId != 0)
                        throw new InvalidOperationException("交付前的预测轨必须仍显示旧名单。");
                    Expect(delayed, missingProof ? (long?)null : 1,
                        missingProof ? LocalStateSyncCastResult.AuthorityOnly : LocalStateSyncCastResult.Published);
                    visibleRemote = replacement;
                    if (session.AuthorityTick != anchorTick || (missingProof && (session.PendingCount != 2 || session.TerminalThrough != 0)) ||
                        (!missingProof && (session.PublishedTick != tick || !session.LastReplay.Select(step => step.Input)
                            .SequenceEqual(new long?[] { 2, null }))))
                        throw new InvalidOperationException("跨名单交付没有正确保留历史、追平或裁剪输入。");
                    published = session.PublishedWorld;
                }
                if (tick == deliveryTick + 1 && !ReferenceEquals(published, session.PublishedWorld))
                    throw new InvalidOperationException("宿主没有在同一候选上继续步进，或暂停轨被错误发布。");
                if (missingProof && tick == 20) Expect(Capture(tick, 3), 2, LocalStateSyncCastResult.Published);

                var committed = recovery.ResolveCommittedProjection().ExtractFull(visibleRemote);
                if (committed.ActorId != visibleRemote) throw new InvalidOperationException("权威投影缺少已提交成员。");
                var authorityPose = ToPose(committed);
                LocalStateSyncReplay.ActorPose prediction = null;
                if (predictionSource.TryGetProjection(out var source, out var frame))
                {
                    var member = source.ExtractFull(visibleRemote);
                    if (frame != tick || member.ActorId != visibleRemote ||
                        (visibleRemote == replacement && source.ExtractFull(retiring).ActorId != 0))
                        throw new InvalidOperationException("候选投影未在当前 Tick 原子切换到完整名单。");
                    prediction = ToPose(member);
                }
                if ((prediction == null) != (missingProof && tick >= deliveryTick && tick < 20))
                    throw new InvalidOperationException("预测投影暂停或恢复位置错误。");
                points.Add(new LocalStateSyncReplay.Checkpoint
                {
                    Command = tick == deliveryTick ? (missingProof ? "权威已换员 · 缺确认，预测暂停" : "权威已换员 · 直接发布追平世界") :
                        tick == 20 && missingProof ? "新证明到达 · 恢复预测" : "双世界 · 观察换员席位",
                    DeliveryTick = tick, AppliedTick = session.AuthorityTick, BaselineTick = 1, Generation = scope.Generation,
                    Authority = ToMillimeters(authorityPose), AuthorityPose = authorityPose,
                    Prediction = prediction == null ? (int?)null : ToMillimeters(prediction), PredictionPose = prediction,
                    PredictionWaiting = prediction == null, Steps = Array.Empty<LocalStateSyncReplay.ReplayStep>(),
                });
            }
            var replay = new LocalStateSyncReplay
            {
                CaseId = "moba-local-roster-replacement", Variant = missingProof ? "missing-proof" : "published",
                TickRate = BattleCastTickRate, DualWorldPoseTrack = true, ActorModelId = BattleCastHero, Checkpoints = points.ToArray(),
            };
            replay.Validate();
            return replay;

            static int ToMillimeters(LocalStateSyncReplay.ActorPose pose) => (int)Math.Round(pose.Z * 1000f);
            MobaPlayerLoadout Loadout(PlayerId player, int team, float z) => new(player, team, BattleCastHero, BattleCastHero,
                1, 30030101, skills, team - 1, hasSpawnPosition: 1, spawnX: 100, spawnZ: z, enableBrainOnSpawn: false);
            EntitasWorld Build(string label, bool empty = false) => CreateBattleCastWorld($"scenario-roster-{label}", false,
                BattleCastHero, 30030101, skills, roster: roster, emptyRoster: empty);

            (GatewayStateSyncSnapshot Snapshot, LocalStateSyncCastStamp Stamp, LocalStateSyncCastEconomy Economy,
                LocalStateSyncBattleCastCoverage Coverage) Capture(int tick, long revision)
            {
                var remote = replacement == 0 ? retiring : replacement;
                if (!actors.TryGet(local, out var owner)) throw new InvalidOperationException("名单截面缺少受控角色。");
                var rows = new[] { local, remote }.Select(actorId =>
                {
                    if (!actors.TryGet(actorId, out var member)) throw new InvalidOperationException("名单截面缺少成员。");
                    var pose = member.transform.Value;
                    var yaw = (float)Math.Atan2(pose.Forward.X, pose.Forward.Z);
                    var hp = member.resourceContainer.Value.Map[ResourceType.Hp];
                    return new GatewayStateSyncActorSnapshot(actorId, pose.Position.X, pose.Position.Y, pose.Position.Z,
                        yaw, 0, 0, hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)member.team.Value,
                        (int)SpawnEntityKind.Character, BattleCastHero, actorId == local ? 1 : replacement == 0 ? 2 : 3);
                }).ToArray();
                var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
                var snapshot = CaptureAuthoritySnapshot(authority, tick, true, rows, stream, revision,
                    roster: new[] { Player, replacement == 0 ? roster[1].PlayerId : newcomer.PlayerId });
                var economy = new LocalStateSyncCastEconomy(owner.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                    Slot(BattleCastFirstSlot), Slot(BattleCastSecondSlot));
                var cut = LocalStateSyncBattleRosterCut.CaptureAssembly(services, in stamp, rows,
                    new Dictionary<int, MobaPlayerLoadout> { [local] = roster[0], [remote] = replacement == 0 ? roster[1] : newcomer });
                return (snapshot, stamp, economy, LocalStateSyncBattleCastCoverage.ForRoster(cut));

                LocalStateSyncCastSlot Slot(int number)
                {
                    var slot = owner.skillLoadout.ActiveSkills[number - 1];
                    return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
                }
            }

            void Expect((GatewayStateSyncSnapshot Snapshot, LocalStateSyncCastStamp Stamp, LocalStateSyncCastEconomy Economy,
                LocalStateSyncBattleCastCoverage Coverage) packet, long? through, LocalStateSyncCastResult expected)
            {
                var proof = through.HasValue ? new LocalStateSyncCastTerminalProof(in packet.Stamp, through.Value) : (LocalStateSyncCastTerminalProof?)null;
                var result = host.DeliverHostedLocalBattleSnapshot(session, in packet.Snapshot, in packet.Stamp, in packet.Economy,
                    proof, in packet.Coverage);
                if (result != expected)
                    throw new InvalidOperationException($"Tick {packet.Stamp.Tick} 期望 {expected}，实际 {result}。", session.LastCandidateFailure);
            }
        }

        /// <summary>
        /// 所有配方按正式捕获入口生成完整玩家/技能基线，和同修订的角色状态一起投递。
        /// </summary>
        private static GatewayStateSyncSnapshot CaptureAuthoritySnapshot(EntitasWorld authority, int tick, bool full,
            GatewayStateSyncActorSnapshot[] rows, Guid stream, long revision, long baseline = 0,
            IReadOnlyList<PlayerId> roster = null)
        {
            var players = roster == null
                ? MobaStateSyncPlayerBaselineCapture.Capture(authority.Services, 11017, ActorOnlySnapshotSchema, Array.Empty<byte>())
                : MobaStateSyncPlayerBaselineCapture.Capture(authority.Services, 11017, ActorOnlySnapshotSchema, Array.Empty<byte>(), roster);
            return new GatewayStateSyncSnapshot(1, tick, 0d, full, rows, ActorOnlySnapshotSchema,
                eventEpoch: "scenario-epoch", usesFixedBaseline: true, stateStreamGeneration: stream, snapshotId: revision,
                baseSnapshotId: baseline, playerSkillBaseline: players);
        }

        private static EntitasWorld CreateBattleCastWorld(string id, bool windup,
            int heroId, int basicAttack, int[] skillIds, WorldBuildTiming timing = null, MobaPlayerLoadout[] roster = null,
            bool emptyRoster = false, LocalCandidateConfigDescriptionReuse candidateConfigReuse = null)
        {
            var timer = timing == null ? null : Stopwatch.StartNew();
            var launch = new MobaBattleLaunchSpec(id, id, id, MobaBattleWorldBlueprint.Type, id, Player,
                mapId: 1, gameplayId: 1, ruleSetId: 0, configVersion: 0, protocolVersion: 0, randomSeed: 123,
                tickRate: BattleCastTickRate, inputDelayFrames: 0, launchMode: MobaBattleLaunchMode.ViewFastEnter,
                syncMode: MobaBattleLaunchSyncMode.StateSync, authorityMode: MobaBattleLaunchAuthorityMode.LocalAuthority,
                players: roster ?? new[] { new MobaPlayerLoadout(Player, 1, heroId, heroId, 1, basicAttack,
                    skillIds, 0, hasSpawnPosition: 1, enableBrainOnSpawn: false) });
            var builder = WorldServiceContainerFactory.CreateWithAttributes(WorldServiceProfile.All,
                new[] { typeof(WorldServiceContainerFactory).Assembly, typeof(MobaWorldBootstrapModule).Assembly },
                new[] { "AbilityKit" });
            var loader = new ResourcesTextAssetLoader();
            builder.RegisterInstance<ITextAssetLoader>(loader);
            builder.RegisterInstance<ITextAssetDirectoryLoader>(loader);
            if (candidateConfigReuse != null || timing != null)
                builder.TryRegister<IMobaConfigLoadProfile>(WorldLifetime.Singleton, _ =>
                {
                    var profile = candidateConfigReuse?.CreateProfile(loader) ?? new LubanGroupsMobaConfigLoadProfile(loader);
                    return timing == null ? profile : new MeasuredConfigProfile(profile, timing);
                });
            builder.AddModule(new MobaConfigWorldModule());
            builder.RegisterInstance(launch.ToWorldInitData(MobaWorldBootstrapModule.InitOpCode));
            if (emptyRoster) builder.RegisterInstance<IMobaGameStartPort>(new PrivateRosterGameStart());
            builder.TryRegister<IFrameTime>(WorldLifetime.Singleton, _ => new FrameTime());
            var options = new WorldCreateOptions(new WorldId(id), MobaBattleWorldBlueprint.Type) { ServiceBuilder = builder };
            new MobaBattleWorldBlueprint().Configure(options);
            if (timing != null)
            {
                timing.ServiceSetupMs = timer.Elapsed.TotalMilliseconds;
                timer.Restart();
            }
            var world = new EntitasWorld(options);
            try
            {
                if (timing != null)
                {
                    timing.WorldConstructionMs = timer.Elapsed.TotalMilliseconds;
                    timer.Restart();
                }
                world.Initialize();
                if (timing != null) timing.InitializeMs = timer.Elapsed.TotalMilliseconds;
                if (windup) InstallWindupRecipe(world);
                return world;
            }
            catch
            {
                world.Dispose();
                throw;
            }
        }

        /// <summary>
        /// 初始化私有候选的正式系统，但不执行正式入战发布；名单由同次提交装配。
        /// </summary>
        private sealed class PrivateRosterGameStart : IMobaGameStartPort
        {
            public MobaGameStartResult TryStartGame(in MobaGameStartSpec spec) => MobaGameStartResult.Success;
            public void Dispose() { }
        }

        /// <summary>
        /// 只配置当前配方世界的无目标前摇：正式经济阶段、提交点和等待，不读取或写回生产资源。
        /// </summary>
        private static void InstallWindupRecipe(EntitasWorld world)
        {
            const int windupFlow = 982001, settleFlow = 982002;
            var registry = world.Services.Resolve<MobaActorRegistry>();
            var ids = registry.CopyActorIdsInOrder();
            if (ids.Count != 1 || !registry.TryGet(ids[0], out var actor))
                throw new InvalidOperationException("前摇配方必须只有一名角色。");
            var skillId = actor.skillLoadout.ActiveSkills[BattleCastFirstSlot - 1].SkillId;
            var skill = new SkillDTO { Id = skillId, Name = "离线前摇", PreCastFlowId = windupFlow, CastFlowId = settleFlow,
                AllowCastWithoutTarget = true };
            var config = world.Services.Resolve<MobaConfigDatabase>();
            var reload = config.ReloadFromDtoArrays(new Dictionary<Type, Array>
            {
                [typeof(CharacterDTO)] = config.GetAllCharacters().Select(character => config.GetDto<CharacterDTO>(character.Id)).ToArray(),
                [typeof(SkillDTO)] = new[] { skill },
                [typeof(SkillFlowDTO)] = new[]
                {
                    new SkillFlowDTO { Id = windupFlow, Phases = new[]
                    {
                        new SkillPhaseDTO { Type = (int)SkillPhaseType.Economy, PhaseId = "reserve",
                            Economy = new SkillEconomyPhaseDTO { Operation = (int)SkillEconomyOperation.ReserveCast,
                                ResourceType = (int)ResourceType.Mana, ResourceAmount = 10, UseResolvedResourceCost = false,
                                ChargeCost = 0, MaxCharges = 0, RequireExplicitCommit = true,
                                StartSkillCooldown = true, SkillCooldownMs = 500, UseResolvedSkillCooldown = false } },
                        new SkillPhaseDTO { Type = (int)SkillPhaseType.CommitPoint, PhaseId = "commit",
                            CommitPoint = new SkillCommitPointPhaseDTO { RequireEconomyReservation = true } },
                        new SkillPhaseDTO { Type = (int)SkillPhaseType.Delay, PhaseId = "windup",
                            Delay = new SkillDelayPhaseDTO { DelayMs = 250 } },
                    } },
                    new SkillFlowDTO { Id = settleFlow, Phases = new[]
                    {
                        new SkillPhaseDTO { Type = (int)SkillPhaseType.Delay, PhaseId = "finish",
                            Delay = new SkillDelayPhaseDTO { DelayMs = 1 } },
                    } },
                },
            }, strict: false);
            if (!reload.Succeeded) throw new InvalidOperationException("无法配置离线前摇配方。");
        }
    }
}
