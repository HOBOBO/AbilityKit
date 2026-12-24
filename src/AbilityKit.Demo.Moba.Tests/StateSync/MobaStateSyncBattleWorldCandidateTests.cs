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
using AbilityKit.Core.Mathematics;
using AbilityKit.Core.Eventing;
using AbilityKit.Combat.Projectile;
using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Combat.MotionSystem.Generic;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Moba.Console.Battle.Config;
using AbilityKit.Demo.Moba.Console.Bootstrap;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Events.Summon;
using AbilityKit.Demo.Moba.Gameplay;
using AbilityKit.Demo.Moba.Input;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Area;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Passive;
using AbilityKit.Demo.Moba.Services.StateImport;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages;
using AbilityKit.Demo.Moba.Worlds.Blueprints;
using AbilityKit.Deterministic;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Network.Runtime.Sync;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Xunit;
using Xunit.Abstractions;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

[Collection("Moba lifecycle preparation")]
public sealed partial class MobaStateSyncBattleWorldCandidateTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(4, 250, false, false)]
    [InlineData(8, 800, false, false)]
    [InlineData(4, 250, true, false)]
    [InlineData(4, 250, false, true)]
    [InlineData(8, 800, false, true)]
    public void Network_skill_values_restore_an_independent_formal_world_and_preserve_future_ticks(int speed, int lifetime,
        bool expired, bool repeated)
    {
        using var source = BattleWorld.Build("network-value-source", includeOpponent: true,
            networkRecipeSpeed: speed, networkRecipeLifetime: lifetime);
        var services = source.Services;
        var actors = services.Resolve<MobaActorRegistry>();
        var ownerId = actors.CopyActorIdsInOrder()[0];
        Assert.True(actors.TryGet(ownerId, out var owner));
        var configuredSlot = SkillRuntimeSlots.Find(owner.skillLoadout.ActiveSkills, FirstSlot);
        Assert.True(services.Resolve<MobaConfigDatabase>().TryGetSkill(configuredSlot.SkillId, out var configuredSkill));
        Assert.Equal(AbilityKit.Game.Battle.Testing.MobaStraightFlightScenarioRecipe.FlowId, configuredSkill.CastFlowId);
        Assert.True(services.Resolve<ActionRegistry>().TryGet<NamedAction0<object, object, IWorldResolver>>(
            new ActionId(AbilityKit.Game.Battle.Testing.MobaStraightFlightScenarioRecipe.ActionId), out _, out _));
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, ownerId,
            actors.GetEntityVersion(ownerId));
        var settings = services.Resolve<LocalStateSyncSkillRecoverySettings>();
        var anchorTick = repeated ? 104 : expired ? 30 : 4;
        for (var tick = 1; tick <= anchorTick; tick++) Step(tick);
        var rows = actors.CopyActorIdsInOrder().Select(id =>
        {
            Assert.True(actors.TryGet(id, out var actor));
            var pose = actor.transform.Value;
            var hp = actor.hasResourceContainer ? actor.resourceContainer.Value.Map[ResourceType.Hp] : null;
            return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z,
                (float)Math.Atan2(pose.Forward.X, pose.Forward.Z), 0, 0, hp?.Current.ToSingle() ?? 0, hp?.LastMax.ToSingle() ?? 0,
                (int)actor.team.Value, actor.isFlyingProjectileTag ? (int)SpawnEntityKind.Projectile : 1,
                actor.isFlyingProjectileTag ? 982103 : 3003, actor.isFlyingProjectileTag ? ownerId : id == ownerId ? 1 : 2);
        }).ToArray();
        var stamp = new LocalStateSyncCastStamp(in scope, anchorTick, 1);
        var captured = LocalStateSyncBattleRosterCut.CaptureWithFlight(source, in stamp, rows, settings.Mask);
        var bytes = captured.WriteNetwork(settings.Fingerprint);
        var decoded = LocalStateSyncBattleRosterCut.ReadNetwork(captured.WriteCharacterNetwork(settings.Fingerprint, 1), settings.Fingerprint, in stamp, rows);
        Assert.Equal(bytes, decoded.WriteNetwork(settings.Fingerprint));
        var baselineBytes = MobaStateSyncPlayerBaselineCapture.Capture(services, 1, 1, Array.Empty<byte>());
        var bindings = MobaStateSyncPlayerBaselineCodec.Decode(baselineBytes).Players.ToDictionary(value => value.ActorId);
        var projectedRows = rows.Select(row =>
        {
            Assert.True(actors.TryGet(row.ActorId, out var projected));
            return new GatewayStateSyncActorSnapshot(row.ActorId, row.X, row.Y, row.Z, row.Rotation, row.VelocityX,
                row.VelocityZ, row.Hp, row.HpMax, row.TeamId, row.Kind,
                projected.hasModelId ? projected.modelId.Value : 0, projected.hasOwnerLink ? projected.ownerLink.OwnerActorId : 0);
        }).ToArray();
        var networkCapture = LocalStateSyncBattleRosterCut.CaptureWithFlight(source, in stamp, projectedRows,
            settings.Mask, networkProjection: true);
        Assert.Equal(bytes, networkCapture.WriteNetwork(settings.Fingerprint));
        var envelope = new GatewayStateSyncSkillRecovery(scope.InputGeneration, scope.PlayerId, scope.WorldId, scope.Stream,
            stamp.Revision, 0, anchorTick, 1, ownerId, scope.EntityVersion, captured.WriteCharacterNetwork(settings.Fingerprint, 1));
        var raw = new GatewayStateSyncSnapshot(scope.WorldId, anchorTick, 0, true, projectedRows, 1,
            usesFixedBaseline: true, stateStreamGeneration: scope.Stream, snapshotId: stamp.Revision,
            playerSkillBaseline: baselineBytes, skillRecovery: envelope);
        var materialized = new MobaAuthoritativeSnapshotState().Apply(in raw);
        var committedCut = LocalStateSyncBattleRosterCut.ReadCommittedNetwork(in raw, in materialized, in scope,
            services.Resolve<MobaConfigDatabase>(), settings.Fingerprint, settings.Mask, FirstSlot, SecondSlot);
        Assert.Equal(bytes, committedCut.Cut.Roster.WriteNetwork(settings.Fingerprint));
        Assert.Equal(1, committedCut.Terminal.Through);
        foreach (var changed in new[] {
            new GatewayStateSyncSkillRecovery(Guid.NewGuid(), scope.PlayerId, scope.WorldId, scope.Stream, 1, 0, anchorTick, 1, ownerId, scope.EntityVersion, bytes),
            new GatewayStateSyncSkillRecovery(scope.InputGeneration, scope.PlayerId + 1, scope.WorldId, scope.Stream, 1, 0, anchorTick, 1, ownerId, scope.EntityVersion, bytes),
            new GatewayStateSyncSkillRecovery(scope.InputGeneration, scope.PlayerId, scope.WorldId, scope.Stream, 1, 0, anchorTick, 2, ownerId, scope.EntityVersion, bytes),
            new GatewayStateSyncSkillRecovery(scope.InputGeneration, scope.PlayerId, scope.WorldId, scope.Stream, 1, 0, anchorTick, 1, ownerId, scope.EntityVersion + 1, bytes) })
        {
            var inconsistent = NetworkSnapshot(changed);
            Assert.Throws<InvalidOperationException>(() => LocalStateSyncBattleRosterCut.ReadCommittedNetwork(
                in raw, in inconsistent, in scope, services.Resolve<MobaConfigDatabase>(), settings.Fingerprint,
                settings.Mask, FirstSlot, SecondSlot));
        }
        foreach (var defect in new[] { "pose-nan", "slot-skill", "slot-level", "slot-cooldown" }
            .Concat(expired ? Array.Empty<string>() : new[] { "context-cycle", "source-root", "retain", "origin", "retired-active" }))
        {
            var invalid = MobaSkillRecoveryCodec.Decode(bytes);
            switch (defect)
            {
                case "pose-nan": invalid.Roles[0].Pose.X = float.NaN; break;
                case "slot-skill": invalid.Roles[0].Slots[0].SkillId++; break;
                case "slot-level": invalid.Roles[0].Slots[0].Level++; break;
                case "slot-cooldown": invalid.Roles[0].Slots[0].DurationMs++; break;
                case "context-cycle": invalid.Contexts[0].ParentContextId = invalid.Contexts[0].ContextId; break;
                case "source-root": invalid.Projectiles[0].Link.SourceRootContextId++; break;
                case "retain": invalid.Casts[0].RetainId = invalid.NextRetainId; break;
                case "origin": invalid.Projectiles[0].Link.Origin.SourceActorId++; break;
                case "retired-active": invalid.RetiredLinks = [new MobaSkillRecoveryRetiredLink {
                    ActorId = invalid.Projectiles[0].Link.ActorId, ProjectileId = invalid.Projectiles[0].Physics.Id }]; break;
            }
            var corrupted = new GatewayStateSyncSkillRecovery(scope.InputGeneration, scope.PlayerId, scope.WorldId,
                scope.Stream, stamp.Revision, 0, anchorTick, 1, ownerId, scope.EntityVersion, MobaSkillRecoveryCodec.Encode(in invalid));
            var snapshot = NetworkSnapshot(corrupted);
            Assert.Throws<InvalidOperationException>(() => LocalStateSyncBattleRosterCut.ReadCommittedNetwork(
                in snapshot, in snapshot, in scope, services.Resolve<MobaConfigDatabase>(), settings.Fingerprint,
                settings.Mask, FirstSlot, SecondSlot));
        }
        Assert.Throws<InvalidOperationException>(() => LocalStateSyncBattleRosterCut.ReadNetwork(bytes, "other", in stamp, rows));
        var payload = MobaSkillRecoveryCodec.Decode(bytes);
        Assert.Equal(expired ? 0 : 1, payload.Projectiles.Length);
        if (!expired)
        {
            payload.Casts[0].ChildContextId++;
            var invalid = MobaSkillRecoveryCodec.Encode(in payload);
            Assert.Throws<InvalidOperationException>(() => LocalStateSyncBattleRosterCut.ReadNetwork(invalid, settings.Fingerprint, in stamp, rows));
        }
        var row = rows[0];
        var import = new MobaActorStateImport(row.ActorId, row.X, row.Y, row.Z, row.Rotation,
            row.Hp, row.HpMax, row.TeamId, row.Kind, row.Code, row.OwnerNetId);
        var economy = new LocalStateSyncCastEconomy(owner.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
            Slot(FirstSlot), Slot(SecondSlot));
        using var candidate = new LocalStateSyncBattleCastWorld(in scope, Delta,
            () => BattleWorld.Build("network-value-candidate", includeOpponent: true,
                networkRecipeSpeed: speed, networkRecipeLifetime: lifetime), projectileMask: settings.Mask) { MeasureRestore = true };
        candidate.Restore(new LocalStateSyncBattleCastCut(anchorTick, import, economy, projectile: decoded.Flight, roster: decoded));
        var phases = candidate.RestoreTiming!.Value;
        Assert.True(phases.WorldCreate > 0 && phases.Assemble >= 0 && phases.Import > 0);
        Assert.True(phases.AllocatedBytes > 0);
        var replica = Assert.IsType<EntitasWorld>(candidate.ProjectionWorld);
        for (var tick = anchorTick + 1; tick <= anchorTick + 32; tick++)
        {
            Step(tick);
            Assert.True(candidate.TryStep(tick, null, out _));
            var actualActors = replica.Services.Resolve<MobaActorRegistry>();
            Assert.Equal(actors.CopyActorIdsInOrder(), actualActors.CopyActorIdsInOrder());
            foreach (var id in actors.CopyActorIdsInOrder())
            {
                Assert.True(actors.TryGet(id, out var expected));
                Assert.True(actualActors.TryGet(id, out var actual));
                Assert.Equal(expected.transform.Value, actual.transform.Value);
                if (repeated && expected.isFlyingProjectileTag)
                    Assert.NotEqual(expected.collisionId.Value, actual.collisionId.Value);
                else
                    Assert.Equal(expected.collisionId.Value, actual.collisionId.Value);
            }
            Assert.Equal(BattleWorld.FlightObservation(source, ownerId, 2), BattleWorld.FlightObservation(replica, ownerId, 2));
            Assert.Equal(services.Resolve<MobaExecutionContextRegistry>().CaptureLifecycleSnapshot(),
                replica.Services.Resolve<MobaExecutionContextRegistry>().CaptureLifecycleSnapshot());
        }

        LocalStateSyncCastSlot Slot(int number)
        {
            var slot = SkillRuntimeSlots.Find(owner.skillLoadout.ActiveSkills, number);
            return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
        }
        GatewayStateSyncSnapshot NetworkSnapshot(GatewayStateSyncSkillRecovery proof) => new(scope.WorldId, anchorTick,
            0, true, projectedRows, 1, usesFixedBaseline: true, stateStreamGeneration: scope.Stream,
            snapshotId: stamp.Revision, playerSkillBaseline: baselineBytes, skillRecovery: proof);
        void Step(int tick)
        {
            ((FrameTime)services.Resolve<IFrameTime>()).StepTo(new FrameIndex(tick), Delta);
            if (tick == 2 || repeated && tick == 102)
            {
                if (tick == 102)
                {
                    Assert.Equal(2, actors.CopyActorIdsInOrder().Count);
                    services.Resolve<MobaSkillEconomyService>().ResetOwnSkillCooldowns(ownerId);
                }
                var input = new SkillInputEvent(FirstSlot, SkillInputPhase.Press, aimPos: new Vec3(100, 0, 120),
                    aimDir: Vec3.Forward, targetFrame: tick, inputSequence: 1, entityVersion: 1);
                var result = services.Resolve<SkillCastCoordinator>().TryHandleInputResult(ownerId, in input);
                Assert.True(result.Success, result.Code + ": " + result.Message);
            }
            source.Tick(Delta);
            if (tick == 2) Assert.Equal(3, actors.CopyActorIdsInOrder().Count);
        }
    }

    [Fact]
    public void Creating_a_battle_world_does_not_invalidate_other_attribute_registration_plans()
    {
        var probe = new RegistrationScanProbe();
        var module = new AttributeWorldServicesModule(WorldServiceProfile.All, [probe], ["AbilityKit"]);
        new WorldContainerBuilder().AddModule(module);
        Assert.Equal(1, probe.Scans);
        using var first = BattleWorld.Build("registration-first");
        new WorldContainerBuilder().AddModule(module);
        using var second = BattleWorld.Build("registration-second");
        new WorldContainerBuilder().AddModule(module);
        Assert.Equal(1, probe.Scans);
        Assert.NotSame(first.Services.Resolve<IWorldRandom>(), second.Services.Resolve<IWorldRandom>());
        Assert.NotSame(first.Services.Resolve<IFrameTime>(), second.Services.Resolve<IFrameTime>());
    }

    private sealed class RegistrationScanProbe : System.Reflection.Assembly
    {
        public override string FullName { get; } = "AbilityKit.RegistrationProbe." + Guid.NewGuid().ToString("N");
        public override bool IsDynamic => false;
        internal int Scans { get; private set; }
        public override Type[] GetTypes()
        {
            Scans++;
            return [];
        }
    }

    [Fact]
    public void Movement_candidate_hot_creation_preserves_the_same_v4_content_and_input_trace()
    {
        using var descriptions = new LocalCandidateConfigDescriptionReuse();
        using var documents = new LocalCandidateTriggerDocumentReuse();
        var samples = new List<(long Build, long Bytes, long Config, long Convert, long Validation, long Integrity)>();
        var allocations = new List<CandidateAllocations>();
        var baseline = Run(0);
        for (var iteration = 1; iteration <= 7; iteration++)
        {
            var candidate = Run(iteration);
            Assert.Equal(baseline.Revision, candidate.Revision);
            Assert.Equal(baseline.Positions, candidate.Positions);
        }

        output.WriteLine($"v4 pipeline-buff-motion hot builds={samples.Count}, config hits={descriptions.ValueHits}, " +
            $"document hits={documents.Hits}, parsed hits={documents.LastParsedLoad.Hits}; nested timings, not additive");
        Report("build", samples.Select(sample => sample.Build));
        Report("config", samples.Select(sample => sample.Config));
        Report("trigger conversion", samples.Select(sample => sample.Convert));
        Report("validation", samples.Select(sample => sample.Validation));
        Report("trigger integrity", samples.Select(sample => sample.Integrity));
        Report("thread allocation", samples.Select(sample => sample.Bytes), 1, "bytes");
        Report("prepare", allocations.Select(sample => sample.Prepared - sample.Start), 1, "bytes");
        Report("registration total", allocations.Select(sample => sample.Registered - sample.Registering), 1, "bytes");
        Report("default registration", allocations.Select(sample => sample.Defaults - sample.Registering), 1, "bytes");
        Report("attribute module", allocations.Select(sample => sample.Registered - sample.Defaults), 1, "bytes");
        output.WriteLine($"registered services={allocations[0].Registrations}");
        Report("construct", allocations.Select(sample => sample.Constructed - sample.Prepared), 1, "bytes");
        Report("initialize", allocations.Select(sample => sample.Initialized - sample.Constructed), 1, "bytes");
        Report("before installer", allocations.Select(sample => sample.Install.StartedBytes - sample.Constructed), 1, "bytes");
        Report("installer", allocations.Select(sample => sample.Install.CompletedBytes - sample.Install.StartedBytes), 1, "bytes");
        Report("after installer", allocations.Select(sample => sample.Initialized - sample.Install.CompletedBytes), 1, "bytes");
        foreach (var group in allocations.SelectMany(sample => sample.Install.Samples.Select(segment =>
                     (segment.Kind, segment.Name, segment.Bytes)).Concat(sample.Install.Details.Select(detail =>
                     (detail.Kind, detail.Name, detail.Bytes)))).GroupBy(segment => (segment.Kind, segment.Name))
                     .OrderByDescending(group => group.Sum(segment => segment.Bytes)).Take(12))
            Report($"{group.Key.Kind}/{group.Key.Name} (inclusive)", group.Select(segment => segment.Bytes), 1, "bytes");
        Report("config factory (inclusive)", allocations.Select(sample => sample.Config), 1, "bytes");
        Report("plan factory (inclusive)", allocations.Select(sample => sample.Plans), 1, "bytes");

        (string Revision, Vec3[] Positions) Run(int iteration)
        {
            var timings = new MobaWorldInstallTimings { ReadAllocatedBytes = GC.GetAllocatedBytesForCurrentThread };
            timings.Samples.Capacity = 256;
            timings.Details.Capacity = 64;
            var id = "movement-candidate-baseline-" + iteration;
            var allocation = new CandidateAllocations { Install = timings };
            allocation.Start = GC.GetAllocatedBytesForCurrentThread();
            var started = Stopwatch.GetTimestamp();
            using var world = BattleWorld.Build(id, true, out _, executionRecipe: 4, candidateDescriptions: descriptions,
                candidateDocuments: documents, installTimings: timings, recoveryVersion: 4, allocations: allocation);
            var elapsed = Stopwatch.GetTimestamp() - started;
            var bytes = GC.GetAllocatedBytesForCurrentThread() - allocation.Start;
            var validation = timings.Details.Single(detail => detail is { Kind: "plan", Name: "validation" });
            var integrity = timings.Details.Single(detail => detail is { Kind: "validator", Name: "MobaTriggerPlanIntegrityValidator" });
            if (iteration > 0)
            {
                Assert.True(descriptions.ValueHits > 0);
                Assert.Equal(0, descriptions.LastDecodeTicks);
                Assert.True(documents.Hits > 0);
                Assert.True(documents.LastParsedLoad.Hits > 0);
                Assert.True(allocation.Config > 0 && allocation.Plans > 0);
                Assert.InRange(timings.StartedBytes, allocation.Constructed, allocation.Initialized);
                Assert.InRange(timings.CompletedBytes, timings.StartedBytes, allocation.Initialized);
                Assert.Equal(timings.CompletedBytes - timings.StartedBytes, timings.Samples.Sum(segment => segment.Bytes));
                Assert.True(validation.Bytes >= integrity.Bytes && integrity.Bytes >= 0);
                Assert.True(validation.Bytes >= timings.Details.Where(detail => detail.Kind == "validator").Sum(detail => detail.Bytes));
                allocations.Add(allocation);
                samples.Add((elapsed, bytes, descriptions.LastLoadTicks, documents.LastParsedLoad.Convert,
                    validation.End - validation.Start, integrity.End - integrity.Start));
            }

            var services = world.Services;
            var revision = services.Resolve<TriggerPlanJsonDatabase>().ContentRevision;
            Assert.False(string.IsNullOrEmpty(revision));
            var registry = services.Resolve<MobaActorRegistry>();
            var ownerId = registry.CopyActorIdsInOrder()[0];
            Assert.True(registry.TryGet(ownerId, out var owner));
            var frame = Assert.IsType<FrameTime>(services.Resolve<IFrameTime>());
            Assert.Equal(0, frame.Frame.Value);
            var casts = services.Resolve<SkillCastCoordinator>();
            float[] directions = [1, 1, -1, 0, 0];
            var positions = new Vec3[directions.Length + 1];
            positions[0] = owner.transform.Value.Position;
            for (var tick = 1; tick <= directions.Length; tick++)
            {
                frame.StepTo(new FrameIndex(tick), Delta);
                var intent = MobaActorIntent.MoveDirection(0, directions[tick - 1]);
                Assert.True(MobaMoveInputCommandHandler.TryApplyDirection(owner, ownerId, casts, in intent));
                world.Tick(Delta);
                positions[tick] = owner.transform.Value.Position;
            }
            Assert.True(positions[2].Z > positions[0].Z);
            Assert.True(positions[3].Z < positions[2].Z);
            Assert.Equal(positions[3], positions[4]);
            Assert.Equal(positions[4], positions[5]);
            return (revision, positions);
        }

        void Report(string label, IEnumerable<long> values, double? scale = null, string unit = "ms")
        {
            var sorted = values.Order().ToArray();
            var factor = scale ?? 1000.0 / Stopwatch.Frequency;
            output.WriteLine($"{label}: p50={sorted[sorted.Length / 2] * factor:F3}, max={sorted[^1] * factor:F3} {unit}");
        }
    }

    [Fact]
    public void Candidate_bootstrap_transfers_the_inspected_world_once_and_does_not_dispose_transferred_worlds()
    {
        using var descriptions = new LocalCandidateConfigDescriptionReuse();
        var built = new List<EntitasWorld>();
        EntitasWorld Create()
        {
            var world = BattleWorld.Build("prepared-world-" + built.Count, true, out _, executionRecipe: 4,
                candidateDescriptions: descriptions);
            built.Add(world);
            return world;
        }

        using var bootstrap = new LocalStateSyncCandidateBootstrap(Create);
        var initial = Assert.Single(built);
        Assert.Equal(0, descriptions.ValueHits);
        Assert.Same(initial.Services.Resolve<LocalStateSyncSkillRecoverySettings>(), bootstrap.Settings);
        using var first = bootstrap.Take();
        Assert.Same(initial, first);
        Assert.Single(built);
        using var next = bootstrap.Take();
        Assert.Equal(31, descriptions.ValueHits);
        Assert.Equal(0, descriptions.LastDecodeTicks);
        Assert.Equal(2, built.Count);
        Assert.NotSame(first, next);
        bootstrap.Dispose();
        Assert.Throws<ObjectDisposedException>(() => bootstrap.Take());
        Assert.Equal(0, first.Services.Resolve<IFrameTime>().Frame.Value);
        Assert.Equal(0, next.Services.Resolve<IFrameTime>().Frame.Value);
        Assert.NotSame(first.Services.Resolve<MobaActorRegistry>(), next.Services.Resolve<MobaActorRegistry>());
        Assert.Equal(bootstrap.Settings.Fingerprint, next.Services.Resolve<LocalStateSyncSkillRecoverySettings>().Fingerprint);
    }

    [Fact]
    public void Candidate_bootstrap_retirement_before_first_cut_disallows_late_creation()
    {
        var builds = 0;
        EntitasWorld? prepared = null;
        var bootstrap = new LocalStateSyncCandidateBootstrap(() =>
            prepared = BattleWorld.Build("retired-bootstrap-" + ++builds, includeOpponent: true, executionRecipe: 4));
        bootstrap.Dispose();
        bootstrap.Dispose();
        Assert.NotNull(prepared);
        Assert.Null(prepared.Services);
        Assert.Throws<ObjectDisposedException>(() => bootstrap.Take());
        Assert.Equal(1, builds);
    }

    [Fact]
    public void Different_candidate_wrappers_cannot_restore_or_dispose_the_same_execution_world()
    {
        using var authority = new BattleWorld("isolation-anchor");
        var scope = authority.CreateScope();
        var cut = authority.CaptureSettled();
        var privateWorld = BattleWorld.Build("isolation-private");
        using var first = new LocalStateSyncBattleCastWorld(in scope, Delta, () => privateWorld);
        first.Restore(cut);
        var before = first.Read();
        using (var alias = new LocalStateSyncBattleCastWorld(in scope, Delta, () => privateWorld))
            Assert.Throws<InvalidOperationException>(() => alias.Restore(cut));
        Assert.Equal(before, first.Read());
        Assert.True(first.TryStep(1, null, out _));
        Assert.Equal(1, first.Read().Tick);
        Assert.Equal(0, authority.Tick);
    }

    [Fact]
    public void Authority_execution_world_is_rejected_before_mutation_and_is_not_disposed()
    {
        using var authority = new BattleWorld("isolation-authority");
        var scope = authority.CreateScope();
        var cut = authority.CaptureSettled();
        var before = authority.Read();
        using (var alias = new LocalStateSyncBattleCastWorld(in scope, Delta, () => authority.World,
                   authorityWorld: authority.World))
            Assert.Throws<InvalidOperationException>(() => alias.Restore(cut));
        Assert.Equal(before, authority.Read());
        authority.Step();
        Assert.Equal(1, authority.Tick);
    }

    [Theory]
    [InlineData("success")]
    [InlineData("factory-failure")]
    [InlineData("no-proof")]
    public void Changed_roster_replays_privately_or_suspends_after_authority_commit(string mode)
    {
        using var authority = BattleWorld.Build("assembly-reference", includeOpponent: true, captureLoadouts: out var loadouts);
        var services = authority.Services;
        var actors = services.Resolve<MobaActorRegistry>();
        var initial = actors.CopyActorIdsInOrder().ToArray();
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, initial[0], 1);
        var builds = 0;
        var failBuild = false;
        var buildsWithPrevious = 0;
        LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session = null!;
        using var owned = session = new(in scope,
            () => new LocalStateSyncBattleCastWorld(in scope, Delta, () => throw new InvalidOperationException(),
                createEmptyRosterWorld: () =>
                {
                    builds++;
                    if (session.HasPrediction) buildsWithPrevious++;
                    if (failBuild) throw new InvalidOperationException("测试工厂失败");
                    return BattleWorld.Build("assembly-private-" + builds, includeOpponent: true, empty: true);
                }));

        Step(1);
        Assert.True(actors.TryGet(initial[0], out var caster));
        caster.skillLoadout.ActiveSkills[FirstSlot - 1].CooldownEndTimeMs = 10_000;
        var baseline = Capture(1, 1, initial[1]);
        Assert.True(Adopt(baseline, 0) == LocalStateSyncCastResult.Published, session.LastCandidateFailure?.ToString());
        var previous = session.PublishedWorld;
        for (var tick = 2; tick <= 14; tick++)
        {
            SkillInputEvent? input = tick is 12 or 13
                ? new SkillInputEvent(FirstSlot, SkillInputPhase.Press, targetFrame: tick, inputSequence: tick - 11)
                : null;
            Assert.True(session.Advance(tick, input));
            Assert.True(session.HasPrediction, session.LastCandidateFailure?.ToString());
        }

        Assert.True(actors.TryGet(initial[1], out var retiring));
        retiring.AddActorDespawnRequest(0, 0, Components.ActorDespawnReason.SceneCleanup, 0, 0);
        for (var tick = 2; tick < 12; tick++) Step(tick);
        Assert.False(actors.Contains(initial[1]));
        var replacement = services.Resolve<ActorIdAllocator>().Next();
        var loadout = loadouts[1];
        var spec = AbilityKit.Demo.Moba.Util.Converter.MobaConverter.ToActorBuildSpec(replacement, in loadout);
        var request = Services.EntityConstruction.MobaActorSpawnRequest.FromSpec(in spec);
        request.Initializer = (entity, specIgnored) => Assert.True(services.Resolve<Services.EntityConstruction.ActorEntityInitPipeline>()
            .TryInitializeFromLoadout(entity, in loadout, out _));
        Assert.True(services.Resolve<Services.EntityConstruction.IMobaActorSpawnService>().TrySpawn(in request, out _));
        Step(12);
        var target = Capture(12, 2, replacement);
        Assert.True(baseline.State.Roster.AllowsReplacement(target.State.Roster, initial[0], [initial[1]]));
        Assert.False(baseline.State.Roster.AllowsReplacement(target.State.Roster, initial[0], [replacement]));
        Assert.Same(previous, session.PublishedWorld);

        failBuild = mode == "factory-failure";
        var result = Adopt(target, mode == "no-proof" ? null : 1, changed: true);
        Assert.Equal(12, session.AuthorityTick);
        if (mode != "success")
        {
            Assert.Equal(mode == "no-proof" ? LocalStateSyncCastResult.AuthorityOnly : LocalStateSyncCastResult.CandidateFailed, result);
            Assert.Null(session.PublishedWorld);
            Assert.Equal(mode == "no-proof" ? 0 : 1, session.TerminalThrough);
            failBuild = false;
            var retry = Capture(12, 3, replacement);
            Assert.True(Adopt(retry, 1, changed: true) == LocalStateSyncCastResult.Published, session.LastCandidateFailure?.ToString());
        }
        else Assert.True(result == LocalStateSyncCastResult.Published, session.LastCandidateFailure?.ToString());

        var published = Assert.IsType<LocalStateSyncBattleCastWorld>(session.PublishedWorld);
        Assert.NotSame(previous, published);
        Assert.Equal(14, published.Read().Tick);
        var publishedActors = published.ProjectionWorld.Services.Resolve<MobaActorRegistry>();
        Assert.Equal(new[] { initial[0], replacement }, publishedActors.CopyActorIdsInOrder());
        Assert.False(publishedActors.Contains(initial[1]));
        foreach (var actorId in publishedActors.CopyActorIdsInOrder())
        {
            Assert.True(publishedActors.MatchesEntityVersion(actorId, 1));
            Assert.True(publishedActors.TryGet(actorId, out var member));
            Assert.True(member.hasCollisionId);
        }
        Assert.Equal(new (int, long?)[] { (13, 2), (14, null) }, session.LastReplay.Select(step => (step.Tick, step.Input)));
        Assert.Equal(mode == "no-proof" ? 0 : 1, buildsWithPrevious);
        Assert.True(session.Advance(15, null));
        Assert.Same(published, session.PublishedWorld);
        Assert.Equal(15, published.Read().Tick);

        void Step(int tick)
        {
            ((FrameTime)services.Resolve<IFrameTime>()).StepTo(new FrameIndex(tick), Delta);
            authority.Tick(Delta);
        }

        LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> Capture(int tick, long revision, int remote)
        {
            var rows = new[] { initial[0], remote }.Select((id, index) =>
            {
                Assert.True(actors.TryGet(id, out var actor));
                var p = actor.transform.Value.Position;
                var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
                return new GatewayStateSyncActorSnapshot(id, p.X, p.Y, p.Z, 0, 0, 0, hp.Current.ToSingle(), hp.LastMax.ToSingle(),
                    (int)actor.team.Value, 1, loadouts[index].HeroId, index + 1);
            }).ToArray();
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var cut = LocalStateSyncBattleRosterCut.CaptureAssembly(services, in stamp, rows,
                new Dictionary<int, MobaPlayerLoadout> { [initial[0]] = loadouts[0], [remote] = loadouts[1] });
            var row = rows[0];
            var state = new MobaActorStateImport(row.ActorId, row.X, row.Y, row.Z, 0f, row.Hp, row.HpMax, row.TeamId, row.Kind, row.Code, row.OwnerNetId);
            Assert.True(actors.TryGet(initial[0], out var owner));
            var economy = new LocalStateSyncCastEconomy(owner.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                Slot(FirstSlot), Slot(SecondSlot));
            var anchor = new LocalStateSyncBattleCastCut(tick, state, economy, roster: cut);
            return new(in stamp, anchor, anchor.Observe());

            LocalStateSyncCastSlot Slot(int slot)
            {
                var value = owner.skillLoadout.ActiveSkills[slot - 1];
                return new LocalStateSyncCastSlot(slot, value.SkillId, value.Level, value.CooldownEndTimeMs, value.CooldownDurationMs);
            }
        }

        LocalStateSyncCastResult Adopt(LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> anchor,
            long? through, bool changed = false) => session.Adopt(in anchor,
                through.HasValue ? new LocalStateSyncCastTerminalProof(in anchor.Stamp, through.Value) : null,
                retainPredictionUntilReady: true, withdrawPreviousOnFailure: changed);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("dependency")]
    [InlineData("missing-baseline")]
    public void Recovery_plan_rejects_invalid_ownership_before_touching_the_target(string failure)
    {
        var baseline = new RecoveryUnitProbe(LocalStateSyncRecoveryState.ActorBaseline);
        var other = failure == "duplicate"
            ? new RecoveryUnitProbe(LocalStateSyncRecoveryState.ActorBaseline)
            : new RecoveryUnitProbe(LocalStateSyncRecoveryState.Flight,
                failure == "dependency" ? LocalStateSyncRecoveryState.NarrowBaseline : LocalStateSyncRecoveryState.None);
        ILocalStateSyncBattleRecoveryUnit[] units = failure == "missing-baseline" ? [other] : [baseline, other];

        Assert.Throws<InvalidOperationException>(() => new LocalStateSyncBattleRecoveryPlan(units));
        Assert.Equal(0, baseline.PreflightCount + other.PreflightCount);
        Assert.Equal(0, baseline.ImportCount + other.ImportCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Recovery_plan_preflights_every_unit_and_never_publishes_a_failed_import(bool failInPreflight)
    {
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, 1, 1);
        var previous = new CandidatePublicationProbe();
        var baseline = new RecoveryUnitProbe(LocalStateSyncRecoveryState.ActorBaseline);
        var detail = new RecoveryUnitProbe(LocalStateSyncRecoveryState.Flight, LocalStateSyncRecoveryState.ActorBaseline)
        {
            FailInPreflight = failInPreflight,
            FailInImport = !failInPreflight,
        };
        var last = new RecoveryUnitProbe(LocalStateSyncRecoveryState.Windup, LocalStateSyncRecoveryState.Flight);
        var plan = new LocalStateSyncBattleRecoveryPlan([baseline, detail, last]);
        var rejected = new CandidatePublicationProbe { AfterRestore = () => plan.Restore(null!) };
        var builds = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => ++builds == 1 ? previous : rejected);

        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, tick: 1, revision: 1));
        Assert.Equal(LocalStateSyncCastResult.CandidateFailed, CommitProbe(session, tick: 1, revision: 2, keepPrevious: true));
        Assert.Equal(1, baseline.PreflightCount);
        Assert.Equal(1, detail.PreflightCount);
        Assert.Equal(failInPreflight ? 0 : 1, last.PreflightCount);
        Assert.Equal(failInPreflight ? 0 : 1, baseline.ImportCount);
        Assert.Equal(failInPreflight ? 0 : 1, detail.ImportCount);
        Assert.Equal(0, last.ImportCount);
        Assert.Equal(1, rejected.DisposeCount);
        Assert.Equal(0, previous.DisposeCount);
        Assert.Same(previous, session.PublishedWorld);
    }

    private sealed class RecoveryUnitProbe(LocalStateSyncRecoveryState owns,
        LocalStateSyncRecoveryState requires = LocalStateSyncRecoveryState.None) : ILocalStateSyncBattleRecoveryUnit
    {
        internal int PreflightCount, ImportCount;
        internal bool FailInPreflight, FailInImport;

        public LocalStateSyncRecoveryState Owns => owns;
        public LocalStateSyncRecoveryState Requires => requires;

        public void Preflight(LocalStateSyncBattleCastWorld.RecoveryContext target)
        {
            PreflightCount++;
            if (FailInPreflight) throw new InvalidOperationException("恢复预检故障。");
        }

        public void Import(LocalStateSyncBattleCastWorld.RecoveryContext target)
        {
            ImportCount++;
            if (FailInImport) throw new InvalidOperationException("恢复导入故障。");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Candidate_factory_cannot_restore_or_dispose_the_previous_world_twice(bool keepPrevious)
    {
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, 1, 1);
        var previous = new CandidatePublicationProbe();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => previous);

        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, tick: 1, revision: 1));
        Assert.True(session.Advance(2, null));
        Assert.Equal(LocalStateSyncCastResult.CandidateFailed, CommitProbe(session, tick: 1, revision: 2, keepPrevious));
        Assert.Contains("新世界", session.LastCandidateFailure.Message);
        Assert.Equal(1, previous.RestoreCount);
        Assert.Equal(keepPrevious ? 0 : 1, previous.DisposeCount);
        Assert.Equal(keepPrevious, session.HasPrediction);
        Assert.Equal(keepPrevious ? 2 : 1, session.Observation);
    }

    [Theory]
    [InlineData("suspend")]
    [InlineData("dispose")]
    [InlineData("advance")]
    [InlineData("newer-commit")]
    public void Invalidated_candidate_cannot_publish_or_release_the_current_world(string invalidation)
    {
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, 1, 1);
        var previous = new CandidatePublicationProbe();
        var stale = new CandidatePublicationProbe();
        var replacement = new CandidatePublicationProbe();
        var builds = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => ++builds switch
        {
            1 => previous,
            2 => stale,
            _ => replacement,
        });
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, tick: 1, revision: 1));
        Assert.True(session.Advance(2, null));

        stale.AfterStep = () =>
        {
            switch (invalidation)
            {
                case "suspend":
                    Assert.True(session.Suspend());
                    break;
                case "dispose":
                    session.Dispose();
                    break;
                case "advance":
                    Assert.True(session.Advance(3, null));
                    break;
                case "newer-commit":
                    Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, tick: 2, revision: 3));
                    break;
            }
        };
        Assert.Equal(LocalStateSyncCastResult.Ignored, CommitProbe(session, tick: 1, revision: 2, keepPrevious: true));
        Assert.Equal(1, stale.RestoreCount);
        Assert.Equal(1, stale.DisposeCount);
        Assert.Empty(session.LastReplay);
        Assert.Null(session.LastCandidateFailure);
        Assert.Equal(invalidation == "advance" ? 0 : 1, previous.DisposeCount);
        Assert.Equal(0, replacement.DisposeCount);
        Assert.Same(invalidation switch { "advance" => previous, "newer-commit" => replacement, _ => null }, session.PublishedWorld);
        Assert.Equal(invalidation switch { "advance" => 3, "newer-commit" => 2, "suspend" => 1, _ => 0 }, session.Observation);
    }

    [Theory]
    [InlineData("step-suspend")]
    [InlineData("step-dispose")]
    [InlineData("step-replace")]
    [InlineData("step-replace-then-throw")]
    [InlineData("read-replace")]
    public void Invalidated_live_step_leaves_the_new_publication_untouched(string transition)
    {
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, 1, 1);
        var previous = new CandidatePublicationProbe { StepRejection = "old-input-rejection" };
        var replacement = new CandidatePublicationProbe();
        var builds = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => ++builds == 1 ? previous : replacement);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, tick: 1, revision: 1));

        LocalStateSyncCastResult? nestedCommit = null;
        void Invalidate()
        {
            if (transition == "step-suspend") session.Suspend();
            else if (transition == "step-dispose") session.Dispose();
            else nestedCommit = CommitProbe(session, tick: 2, revision: 2);
            if (transition == "step-replace-then-throw") throw new InvalidOperationException("stale world failed");
        }

        if (transition == "read-replace") previous.AfterRead = Invalidate;
        else previous.AfterStep = Invalidate;
        Assert.True(session.Advance(2, null));

        Assert.Equal(1, previous.DisposeCount);
        Assert.Equal(0, replacement.DisposeCount);
        Assert.Null(session.LastInputRejection);
        Assert.Null(session.LastCandidateFailure);
        if (transition == "step-dispose" || transition == "step-suspend")
        {
            Assert.Null(session.PublishedWorld);
            Assert.Equal(transition == "step-dispose" ? 0 : 1, session.Observation);
        }
        else
        {
            Assert.Equal(LocalStateSyncCastResult.Published, nestedCommit);
            Assert.Same(replacement, session.PublishedWorld);
            Assert.Equal(2, session.PublishedTick);
            Assert.Equal(2, session.Observation);
            Assert.True(session.Advance(3, null));
            Assert.Equal(3, session.Observation);
        }
    }

    [Fact]
    public void Live_step_cannot_seal_a_nested_tick_before_its_own_observation_is_ready()
    {
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, 1, 1);
        var world = new CandidatePublicationProbe();
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => world);
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, tick: 1, revision: 1));
        var input = new SkillInputEvent(1, SkillInputPhase.Press, targetFrame: 3, inputSequence: 1);
        bool? nestedAdvance = null;
        world.AfterStep = () =>
        {
            world.AfterStep = null;
            nestedAdvance = session.Advance(3, input);
        };

        Assert.True(session.Advance(2, null));
        Assert.False(nestedAdvance);
        Assert.Equal(2, session.PublishedTick);
        Assert.Equal(2, session.Observation);
        Assert.Equal(0, session.PendingCount);
        Assert.True(session.Advance(3, input));
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(3, session.Observation);
    }

    [Theory]
    [InlineData("suspend", false)]
    [InlineData("dispose", false)]
    [InlineData("newer-commit", false)]
    [InlineData("newer-commit", true)]
    [InlineData("advance", false)]
    [InlineData("none", true)]
    public void Old_world_release_reports_only_the_current_publication(string transition, bool releaseThrows)
    {
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, 1, 1);
        var previous = new CandidatePublicationProbe();
        var candidate = new CandidatePublicationProbe();
        var replacement = new CandidatePublicationProbe();
        var builds = 0;
        using var session = new LocalStateSyncCastSession<int, int>(in scope, () => ++builds switch
        {
            1 => previous,
            2 => candidate,
            _ => replacement,
        });
        Assert.Equal(LocalStateSyncCastResult.Published, CommitProbe(session, tick: 1, revision: 1));
        Assert.True(session.Advance(2, null));

        const string releaseFailure = "旧世界释放失败";
        LocalStateSyncCastResult? nestedCommit = null;
        bool? advanced = null;
        previous.AfterDispose = () =>
        {
            if (transition == "suspend") session.Suspend();
            if (transition == "dispose") session.Dispose();
            if (transition == "newer-commit") nestedCommit = CommitProbe(session, tick: 2, revision: 3);
            if (transition == "advance") advanced = session.Advance(3, null);
            if (releaseThrows) throw new InvalidOperationException(releaseFailure);
        };

        var result = CommitProbe(session, tick: 1, revision: 2, keepPrevious: true);
        var survives = transition is "advance" or "none";
        Assert.Equal(survives ? LocalStateSyncCastResult.Published : LocalStateSyncCastResult.Ignored, result);
        Assert.Equal(1, previous.DisposeCount);
        Assert.Equal(survives ? 0 : 1, candidate.DisposeCount);
        Assert.Equal(0, replacement.DisposeCount);
        Assert.Equal(releaseThrows && survives ? releaseFailure : null, session.LastCandidateFailure?.Message);
        Assert.Same(survives ? candidate : transition == "newer-commit" ? replacement : null, session.PublishedWorld);
        Assert.Equal(transition switch { "advance" => 3, "suspend" => 1, "dispose" => 0, _ => 2 }, session.Observation);
        if (transition == "newer-commit") Assert.Equal(LocalStateSyncCastResult.Published, nestedCommit);
        if (transition == "advance") Assert.True(advanced);
    }

    private static LocalStateSyncCastResult CommitProbe(LocalStateSyncCastSession<int, int> session, int tick,
        long revision, bool keepPrevious = false)
    {
        var stamp = new LocalStateSyncCastStamp(session.Scope, tick, revision);
        var anchor = new LocalStateSyncCastAnchor<int, int>(in stamp, tick, tick);
        var proof = new LocalStateSyncCastTerminalProof(in stamp, 0);
        return session.Adopt(in anchor, proof, keepPrevious);
    }

    private sealed class CandidatePublicationProbe : ILocalStateSyncCastWorld<int, int>
    {
        internal int RestoreCount, DisposeCount;
        internal Action? AfterStep, AfterRestore, AfterRead, AfterDispose;
        internal string? StepRejection;
        private int _tick;

        public void Restore(int anchor)
        {
            RestoreCount++;
            _tick = anchor;
            AfterRestore?.Invoke();
        }

        public bool TryStep(int tick, SkillInputEvent? input, out string rejection)
        {
            _tick = tick;
            AfterStep?.Invoke();
            rejection = StepRejection!;
            return true;
        }

        public int Read()
        {
            AfterRead?.Invoke();
            return _tick;
        }
        public void Dispose()
        {
            DisposeCount++;
            AfterDispose?.Invoke();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Remote_direction_reconciles_at_present_tick_and_expires_without_reissuing_inputs(bool reverse)
    {
        using var authority = BattleWorld.Build("remote-direction-authority", includeOpponent: true);
        var services = authority.Services;
        var registry = services.Resolve<MobaActorRegistry>();
        var ids = registry.CopyActorIdsInOrder();
        var ownerId = ids[0];
        var remoteId = ids[1];
        var remoteVersion = registry.GetEntityVersion(remoteId);
        Assert.True(registry.TryGet(ownerId, out var owner));
        Assert.True(registry.TryGet(remoteId, out var remote));
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1,
            ownerId, registry.GetEntityVersion(ownerId));
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta,
                () => BattleWorld.Build("remote-direction-candidate", includeOpponent: true)));
        Assert.False(session.ObserveRemoteDirection(in scope, remoteId, remoteVersion, 1, 0, 1));
        Assert.False(session.EnableRemoteDirection(ownerId, scope.EntityVersion));
        Assert.True(session.EnableRemoteDirection(remoteId, remoteVersion));
        Assert.False(session.ObserveRemoteDirection(in scope, remoteId, remoteVersion + 1, 1, 0, 1));
        Assert.False(session.ObserveRemoteDirection(in scope, remoteId, remoteVersion, 1, 0, float.NaN));
        var otherGeneration = new LocalStateSyncCastScope(2, AuthorityWorldId, scope.Stream, scope.InputGeneration, 1,
            ownerId, scope.EntityVersion);
        Assert.False(session.ObserveRemoteDirection(in otherGeneration, remoteId, remoteVersion, 1, 0, 1));

        AdvanceAuthority(1, 1);
        Observe(1, 1);
        Deliver(Capture(1, 1));
        Assert.Equal(remote.transform.Value.Position, ReadPrediction());
        AdvanceAuthority(2);
        Observe(2, 1);
        var delayed = Capture(2, 2);
        Assert.True(session.Advance(2, null));
        AdvanceAuthority(3, reverse ? -1 : null);
        Assert.True(session.Advance(3, null));
        Assert.Equal(!reverse, ReadPrediction().Equals(remote.transform.Value.Position));
        AdvanceAuthority(4);
        Assert.True(session.Advance(4, null));
        var previous = session.PublishedWorld;
        var oldPosition = ReadPrediction();
        Observe(3, reverse ? -1 : 1);
        Assert.Equal(!reverse, session.TryReadRemotePrediction(out _, out _));
        Assert.False(session.ObserveRemoteDirection(in scope, remoteId, remoteVersion, 3, 1, 0));
        Deliver(delayed);
        Assert.NotSame(previous, session.PublishedWorld);
        Assert.Equal(4, session.PublishedTick);
        Assert.Equal(2, session.AuthorityTick);
        Assert.Equal(0, session.PendingCount);
        Assert.Equal(0, session.TerminalThrough);
        Assert.Equal(new[] { 3, 4 }, session.LastReplay.Select(step => step.Tick));
        Assert.All(session.LastReplay, step => Assert.Null(step.Input));
        var corrected = ReadPrediction();
        Assert.Equal(remote.transform.Value.Position, corrected);
        Assert.Equal(!reverse, oldPosition.Equals(corrected));

        AdvanceAuthority(5);
        Assert.True(session.Advance(5, null));
        var continued = ReadPrediction();
        Assert.Equal(remote.transform.Value.Position, continued);
        Assert.True(reverse ? continued.Z < corrected.Z : continued.Z > corrected.Z);
        Observe(3, reverse ? -1 : 1);
        AdvanceAuthority(6);
        Assert.True(session.Advance(6, null));
        Assert.False(session.TryReadRemotePrediction(out _, out _));
        AdvanceAuthority(7, 0);
        Observe(7, 0);
        Assert.True(session.Advance(7, null));
        Assert.False(session.TryReadRemotePrediction(out _, out _));
        AdvanceAuthority(8);
        Assert.True(session.Advance(8, null));
        Deliver(Capture(8, 3));
        Assert.Equal(remote.transform.Value.Position, ReadPrediction());

        void Observe(int tick, float dz) => Assert.True(session.ObserveRemoteDirection(in scope, remoteId, remoteVersion, tick, 0, dz));

        Vec3 ReadPrediction()
        {
            Assert.True(session.TryReadRemotePrediction(out var position, out _));
            return position;
        }

        void AdvanceAuthority(int tick, float? dz = null)
        {
            ((FrameTime)services.Resolve<IFrameTime>()).StepTo(new FrameIndex(tick), Delta);
            if (dz is { } direction)
            {
                var intent = MobaActorIntent.MoveDirection(0, direction);
                Assert.True(MobaMoveInputCommandHandler.TryApplyDirection(remote, remoteId,
                    services.Resolve<SkillCastCoordinator>(), in intent));
            }
            authority.Tick(Delta);
        }

        void Deliver(LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> anchor)
        {
            var stamp = anchor.Stamp;
            var result = session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 0), retainPredictionUntilReady: true);
            Assert.True(result == LocalStateSyncCastResult.Published, $"{result}: {session.LastCandidateFailure}");
        }

        LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> Capture(int tick, long revision)
        {
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var rows = ids.Select(id =>
            {
                Assert.True(registry.TryGet(id, out var actor));
                var pose = actor.transform.Value;
                var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
                return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z, 0, 0, 0,
                    hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, 0, id == ownerId ? 1 : 2);
            }).ToArray();
            var row = rows[0];
            var state = new MobaActorStateImport(ownerId, row.X, row.Y, row.Z, row.Rotation, row.Hp, row.HpMax, row.TeamId,
                row.Kind, row.Code, row.OwnerNetId);
            var economy = new LocalStateSyncCastEconomy(owner.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                Slot(FirstSlot), Slot(SecondSlot));
            var cut = new LocalStateSyncBattleCastCut(tick, state, economy,
                roster: LocalStateSyncBattleRosterCut.Capture(services, in stamp, rows));
            return new(in stamp, cut, cut.Observe());
        }

        LocalStateSyncCastSlot Slot(int number)
        {
            var slot = owner.skillLoadout.ActiveSkills[number - 1];
            return new(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
        }
    }

    private const float Delta = 1f / 32;
    private const ulong AuthorityWorldId = 5;

    [Fact]
    public void Summoner_slot_cooldown_survives_authoritative_state_adoption()
    {
        var loadout = new BattleLoadout(3003, 30030101, [30030201, 30030301, 30030401, 30030501], 6);
        using var authority = new BattleWorld("summoner-authority", loadout: loadout);
        var scope = authority.CreateScope();
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta,
                () => BattleWorld.Build("summoner-candidate", loadout: loadout)));
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettled(), 1, 0));
        var cast = new SkillInputEvent(7, SkillInputPhase.Press, targetFrame: 1, inputSequence: 1);
        authority.Step(cast);
        Assert.True(session.Advance(1, cast));
        authority.Step();
        Assert.True(session.Advance(2, null));
        var cut = authority.CaptureSettled();
        Assert.Equal(6001, cut.Economy.First.SkillId);
        Assert.Equal(0, cut.Economy.First.EndMs);
        Assert.Equal(6002, cut.Economy.Second.SkillId);
        Assert.True(cut.Economy.Second.EndMs > 0);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, cut, 2, 1));
        Assert.Equal(cut.Economy, session.Observation.Economy);
    }

    [Theory]
    [InlineData(3001, false, "")]
    [InlineData(3002, true, "")]
    [InlineData(3001, false, "missing-listener")]
    [InlineData(3001, false, "duplicate-listener")]
    [InlineData(3001, false, "wrong-root")]
    [InlineData(3001, false, "missing-blackboard")]
    [InlineData(3001, false, "wrong-level")]
    [InlineData(3001, false, "wrong-blackboard-schema")]
    public void Published_passive_owner_is_restored_before_roster_replay(int hero, bool pause, string failure)
    {
        var loadout = hero == 3001 ? new BattleLoadout(hero, 30010601, [30010101, 30010201, 30010301, 30010401], 2) :
            new BattleLoadout(hero, 30020001, [30020101, 30020201, 30020301, 30020401], 2);
        var processId = hero == 3001 ? 30010010 : 30020010;
        using var authority = BattleWorld.Build("passive-authority", loadout: loadout);
        ConfigureOwnerBoard(authority);
        var registry = authority.Services.Resolve<MobaActorRegistry>();
        var actorId = Assert.Single(registry.CopyActorIdsInOrder());
        Assert.True(registry.TryGet(actorId, out var authorityActor));
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, actorId,
            registry.GetEntityVersion(actorId));
        var buildCount = 0;
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta, () =>
            {
                var candidate = BattleWorld.Build($"passive-candidate-{++buildCount}", loadout: loadout);
                if (failure != "wrong-blackboard-schema" || buildCount == 1) ConfigureOwnerBoard(candidate);
                if (failure == "wrong-level" && buildCount > 1)
                {
                    Assert.True(candidate.Services.Resolve<MobaActorRegistry>().TryGet(actorId, out var actor));
                    Assert.Single(actor.skillLoadout.PassiveSkills).Level++;
                }
                return candidate;
            }));

        StepAuthority(1);
        var first = Capture(1);
        Assert.True(Adopt(first) == LocalStateSyncCastResult.Published, session.LastCandidateFailure?.ToString());
        var prior = session.PublishedWorld;
        Assert.True(session.Advance(2, null));
        Assert.True(session.Advance(3, null));
        Assert.True(session.Advance(4, null));

        StepAuthority(2);
        var runtime = Assert.Single(authorityActor.skillLoadout.PassiveSkills);
        runtime.CooldownDurationMs = 625;
        runtime.CooldownEndTimeMs = 687;
        var listeners = authorityActor.passiveSkillTriggerListeners.Active;
        var listener = Assert.Single(listeners);
        ReadOwnerBoard(authority, listener.SourceContextId).SetInt(2, 47);
        var interval = ReadInterval(authority);
        Assert.Equal(listener.SourceContextId, interval.OwnerContextId);
        Assert.True(interval.ElapsedRaw > 0);
        if (failure is "missing-listener" or "duplicate-listener" or "wrong-root" or "missing-blackboard")
        {
            switch (failure)
            {
                case "missing-listener": listeners.Clear(); break;
                case "duplicate-listener": listeners.Add(listener); break;
                case "wrong-root":
                    authority.Services.Resolve<MobaExecutionContextRegistry>().End(listener.SourceContextId, 0, 2);
                    break;
                case "missing-blackboard":
                    var boards = authority.Services.Resolve<IOwnerBlackboardStore>();
                    boards.Release(listener.SourceContextId);
                    boards.Release(listener.SourceContextId);
                    Assert.False(boards.TryGet(listener.SourceContextId, out _));
                    break;
            }
            Assert.Contains("被动", Assert.Throws<InvalidOperationException>(() => Capture(2)).Message);
            Assert.Equal(interval, ReadInterval(authority));
            Assert.Same(prior, session.PublishedWorld);
            Assert.Equal(1, buildCount);
            return;
        }

        if (pause) Assert.True(authority.Services.Resolve<MobaContinuousManager>().TryPause(ReadIntervalRuntime(authority)));
        var baseline = Capture(2);
        if (failure is "wrong-level" or "wrong-blackboard-schema")
        {
            Assert.Equal(LocalStateSyncCastResult.CandidateFailed, Adopt(baseline));
            Assert.Contains(failure == "wrong-level" ? "被动装配" : "黑板恢复失败", session.LastCandidateFailure?.Message);
            Assert.Same(prior, session.PublishedWorld);
            Assert.Equal(4, session.PublishedTick);
            return;
        }

        Assert.True(Adopt(baseline) == LocalStateSyncCastResult.Published, session.LastCandidateFailure?.ToString());
        Assert.NotSame(prior, session.PublishedWorld);
        Assert.Equal(2, session.AuthorityTick);
        Assert.Equal(4, session.PublishedTick);
        var published = Assert.IsType<LocalStateSyncBattleCastWorld>(session.PublishedWorld);
        var candidateWorld = Assert.IsType<EntitasWorld>(published.ProjectionWorld);
        StepAuthority(3);
        StepAuthority(4);
        AssertEquivalent();
        if (pause)
        {
            Assert.True(ReadInterval(candidateWorld).Paused);
            Assert.True(authority.Services.Resolve<MobaContinuousManager>().TryResume(ReadIntervalRuntime(authority)));
            Assert.True(candidateWorld.Services.Resolve<MobaContinuousManager>().TryResume(ReadIntervalRuntime(candidateWorld)));
        }

        for (var tick = 5; tick <= 8; tick++)
        {
            StepAuthority(tick);
            Assert.True(session.Advance(tick, null));
            AssertEquivalent();
        }
        Assert.False(ReadInterval(candidateWorld).Paused);
        Assert.True(ReadInterval(candidateWorld).ElapsedRaw > interval.ElapsedRaw);

        void AssertEquivalent()
        {
            var services = candidateWorld.Services;
            Assert.True(services.Resolve<MobaActorRegistry>().TryGet(actorId, out var actor));
            Assert.NotSame(authorityActor, actor);
            Assert.Equal(listener.SourceContextId, Assert.Single(actor.passiveSkillTriggerListeners.Active).SourceContextId);
            Assert.Equal(runtime.CooldownEndTimeMs, Assert.Single(actor.skillLoadout.PassiveSkills).CooldownEndTimeMs);
            Assert.Equal(runtime.CooldownDurationMs, Assert.Single(actor.skillLoadout.PassiveSkills).CooldownDurationMs);
            Assert.True(services.Resolve<MobaPassiveSkillLifecycleService>().IsPassiveOwnerKey(listener.SourceContextId));
            var board = ReadOwnerBoard(candidateWorld, listener.SourceContextId);
            Assert.NotSame(ReadOwnerBoard(authority, listener.SourceContextId), board);
            Assert.True(board.TryGetInt(2, out var value));
            Assert.Equal(47, value);
            var expected = ReadInterval(authority);
            var actual = ReadInterval(candidateWorld);
            Assert.Equal((expected.ProcessId, expected.OwnerContextId, expected.ModifierSourceId, expected.ElapsedRaw,
                    expected.IntervalRemainingRaw, expected.Paused),
                (actual.ProcessId, actual.OwnerContextId, actual.ModifierSourceId, actual.ElapsedRaw,
                    actual.IntervalRemainingRaw, actual.Paused));
            Assert.Equal(expected, actual);
            Assert.Equal(authority.Services.Resolve<MobaExecutionContextRegistry>().CaptureLifecycleSnapshot(),
                services.Resolve<MobaExecutionContextRegistry>().CaptureLifecycleSnapshot());
            Assert.Equal(authority.Services.Resolve<MobaExecutionContextRegistry>().NextContextId,
                services.Resolve<MobaExecutionContextRegistry>().NextContextId);
            Assert.Equal(ResolveSlot(authority, authorityActor), ResolveSlot(candidateWorld, actor));
        }

        (int SkillId, int SourceId) ResolveSlot(EntitasWorld world, ActorEntity actor)
        {
            var slot = world.Services.Resolve<MobaSkillSlotCandidateService>().Resolve(actorId, 1,
                actor.skillLoadout.ActiveSkills[0].SkillId, world.Services.Resolve<MobaCharacterHfsmParameterService>());
            return (slot.EffectiveSkillId, slot.ProviderSourceId);
        }

        MobaTriggerIntervalContinuousService.RollbackEntry ReadInterval(EntitasWorld world) =>
            Assert.Single(world.Services.Resolve<MobaTriggerIntervalContinuousService>().CaptureRollbackEntries(),
                entry => entry.ProcessId == processId);

        MobaTriggerIntervalContinuousRuntime ReadIntervalRuntime(EntitasWorld world) =>
            Assert.Single(world.Services.Resolve<MobaContinuousManager>().GetAllContinuous()
                .OfType<MobaTriggerIntervalContinuousRuntime>(), entry => entry.ProcessId == processId);

        static void ConfigureOwnerBoard(EntitasWorld world) => world.Services.Resolve<IOwnerBlackboardStore>().Configure(
            [new BlackboardInitializationPlan
            {
                BoardId = 1, Scope = BlackboardInitializationScopes.Owner,
                Keys = [new BlackboardInitializationKey { KeyId = 2, Type = BlackboardKeyType.Int, IntValue = 3 }],
            }], releaseExisting: false);

        static IBlackboard ReadOwnerBoard(EntitasWorld world, long owner)
        {
            Assert.True(world.Services.Resolve<IOwnerBlackboardStore>().TryGet(owner, out var resolver));
            Assert.True(resolver.TryResolve(1, out var board));
            return board;
        }

        void StepAuthority(int tick)
        {
            Assert.IsType<FrameTime>(authority.Services.Resolve<IFrameTime>()).StepTo(new FrameIndex(tick), Delta);
            authority.Tick(Delta);
        }

        LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> Capture(int tick)
        {
            var hp = authorityActor.resourceContainer.Value.Map[ResourceType.Hp];
            var mana = authorityActor.resourceContainer.Value.Map[ResourceType.Mana];
            var pos = authorityActor.transform.Value.Position;
            var row = new GatewayStateSyncActorSnapshot(actorId, pos.X, pos.Y, pos.Z, 0, 0, 0, hp.Current.ToSingle(),
                hp.LastMax.ToSingle(), (int)authorityActor.team.Value, 1, hero, 1);
            var stamp = new LocalStateSyncCastStamp(in scope, tick, tick);
            var roster = LocalStateSyncBattleRosterCut.Capture(authority.Services, in stamp, [row]);
            var import = new MobaActorStateImport(actorId, row.X, row.Y, row.Z, row.Rotation, row.Hp, row.HpMax,
                row.TeamId, row.Kind, row.Code, row.OwnerNetId);
            var economy = new LocalStateSyncCastEconomy(mana.Current.RawValue, ReadSlot(FirstSlot), ReadSlot(SecondSlot));
            var cut = new LocalStateSyncBattleCastCut(tick, import, economy, roster: roster);
            return new(in stamp, cut, cut.Observe());
        }

        LocalStateSyncCastSlot ReadSlot(int number)
        {
            var slot = authorityActor.skillLoadout.ActiveSkills[number - 1];
            return new(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
        }

        LocalStateSyncCastResult Adopt(LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> anchor) =>
            session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in anchor.Stamp, 0), retainPredictionUntilReady: true);
    }

    [Fact]
    public void Configured_time_limit_ends_game_as_draw_in_the_state_sync_authority_world()
    {
        using var authority = BattleWorld.Build("gameplay-time-expired-authority", gameplayId: 2);
        var gameplay = authority.Services.Resolve<MobaGameplayService>();
        Assert.Equal(MobaGameplayPhase.Running, gameplay.Phase);
        Assert.True(gameplay.CurrentGameplay.DefaultDurationMs > 0);
        gameplay.Tick(gameplay.CurrentGameplay.DefaultDurationMs / 1000f - Delta);
        Assert.False(gameplay.TimeExpired);

        var time = Assert.IsType<FrameTime>(authority.Services.Resolve<IFrameTime>());
        time.StepTo(new FrameIndex(time.Frame.Value + 1), Delta);
        authority.Tick(Delta);

        Assert.True(gameplay.TimeExpired);
        Assert.Equal(MobaGameplayPhase.Ended, gameplay.Phase);
        Assert.Equal(0, gameplay.LastResult.WinTeamId);
    }

    [Fact]
    public void Hero_takedown_applies_the_published_passive_in_the_state_sync_authority_world()
    {
        using var authority = BattleWorld.Build("jinx-takedown-authority", includeOpponent: true,
            loadout: new BattleLoadout(3002, 30020001, [30020101, 30020201, 30020301, 30020401], 1));
        var services = authority.Services;
        var time = Assert.IsType<FrameTime>(services.Resolve<IFrameTime>());
        var actors = services.Resolve<MobaActorRegistry>();
        var ids = actors.CopyActorIdsInOrder();
        var jinx = ids[0];
        var victim = ids[1];
        Assert.True(actors.TryGet(jinx, out var actor));
        var attributes = new MobaAttrs(actor);
        var baseline = attributes.AttackSpeedR;
        time.StepTo(new FrameIndex(time.Frame.Value + 1), Delta);
        authority.Tick(Delta);
        time.StepTo(new FrameIndex(time.Frame.Value + 1), Delta);
        Assert.True(services.Resolve<MobaDamageService>().CommitDamage(jinx, victim, 1, 100000f).BecameDead);
        authority.Tick(Delta);
        Assert.Equal(baseline + .25f, attributes.AttackSpeedR, .001f);
    }

    [Theory]
    [InlineData(false, false, false, "")]
    [InlineData(true, false, false, "")]
    [InlineData(false, true, false, "")]
    [InlineData(false, true, true, "")]
    [InlineData(false, true, false, "active")]
    [InlineData(false, true, false, "growing")]
    [InlineData(false, true, false, "rotating")]
    [InlineData(false, false, false, "missing-physical")]
    [InlineData(false, false, false, "missing-retain")]
    [InlineData(false, false, false, "wrong-group")]
    public void Delayed_roster_cut_replays_into_an_isolated_battle_world(bool missingActor, bool intervalEnabled, bool intervalMismatch, string areaCase)
    {
        const int processId = 951520, triggerId = 951521, actionId = 951522;
        var dispatches = new Dictionary<EntitasWorld, List<int>>();
        var healthCommits = new Dictionary<EntitasWorld, List<MobaHealthChangeResult>>();
        var areaEvents = new Dictionary<EntitasWorld, List<(string Event, int Tick, int Target)>>();
        using var authority = Build("roster-authority", includeOpponent: true);
        var registry = authority.Services.Resolve<MobaActorRegistry>();
        var ids = registry.CopyActorIdsInOrder();
        Assert.Equal(2, ids.Count);
        var owner = ids[0];
        var target = ids[1];
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, owner,
            registry.GetEntityVersion(owner));
        var buildCount = 0;
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta, () =>
                Build($"roster-candidate-{++buildCount}", includeOpponent: !missingActor || buildCount == 1,
                    mismatchedInterval: intervalMismatch && buildCount > 1),
                observeCastProgress: true));

        StepAuthority(1);
        var baseline = Capture(1, 1);
        Assert.Equal(LocalStateSyncCastResult.Published, Adopt(baseline, 0));
        var previous = session.PublishedWorld;
        var rejected = new SkillInputEvent(FirstSlot, SkillInputPhase.Press, targetFrame: 2, inputSequence: 1);
        Assert.True(session.Advance(2, rejected));

        AddMotion(owner, new Vec3(4, 0, 0), MotionGroups.Ability);
        if (intervalEnabled)
        {
            var root = authority.Services.Resolve<MobaExecutionContextRegistry>().Create(new MobaExecutionContextCreateRequest(
                MobaExecutionKind.EffectExecution, processId, owner, owner, frame: 1));
            Assert.True(authority.Services.Resolve<MobaTriggerIntervalContinuousService>()
                .UpsertProcess(processId, owner, owner, root.ContextId, default));
        }
        AddMotion(ids[1], new Vec3(0, 0, 5), MotionGroups.Control);
        var areaId = areaCase is "" or "missing-physical" ? default : SpawnArea();
        StepAuthority(2, applyConfirmedDamage: intervalEnabled);
        if (areaCase == "missing-physical")
        {
            var contexts = authority.Services.Resolve<MobaExecutionContextRegistry>();
            var origin = contexts.Create(new MobaExecutionContextCreateRequest(MobaExecutionKind.AreaSpawn, 1, owner, 0, frame: 2));
            var point = Vec3.Zero;
            authority.Services.Resolve<MobaAreaRuntimeService>().RegisterSpawn(new AreaId(99), 1, owner, in point, 8,
                MobaCollisionLayers.UnitMask, 10, 2, 0, origin.ContextId, origin.RootContextId, origin.OwnerContextId);
            Assert.Contains("物理名单", Assert.Throws<InvalidOperationException>(() => Capture(2, 2)).Message);
            Assert.Same(previous, session.PublishedWorld);
            return;
        }
        if (areaCase == "missing-retain")
        {
            var skills = authority.Services.Resolve<MobaSkillCastRuntimeService>();
            var retain = Assert.Single(skills.CaptureRollbackSnapshot().Retains);
            Assert.True(skills.ReleaseChild(in retain));
            Assert.Contains("保留引用", Assert.Throws<InvalidOperationException>(() => Capture(2, 2)).Message);
            Assert.Same(previous, session.PublishedWorld);
            return;
        }
        if (areaCase == "wrong-group")
        {
            Assert.Contains("认领组", Assert.Throws<InvalidOperationException>(() => Capture(2, 2)).Message);
            Assert.Same(previous, session.PublishedWorld);
            return;
        }
        var committed = Capture(2, 2);
        Assert.False(committed.State.Roster.Matches(new LocalStateSyncCastStamp(in scope, 2, 3)));
        var pending = new SkillInputEvent(FirstSlot, SkillInputPhase.Press, targetFrame: 4, inputSequence: 2);
        Assert.True(session.Advance(3, null));
        Assert.True(session.Advance(4, pending));
        var before = session.Observation.Position;

        var outcome = Adopt(committed, 1);
        if (intervalEnabled)
        {
            var stream = Guid.NewGuid();
            var floaters = new List<DamageEventData>();
            var delivery = new LocalStateSyncConfirmedDamageDelivery(stream, registry.MatchesEntityVersion, floaters.Add);
            var damage = new DamageEventData(owner, target, 0, 0, 23, (int)ReadHp(authority).ToSingle(), false);
            var version = registry.GetEntityVersion(target);
            var entry = new LocalStateSyncConfirmedDamage(stream, 1, 2, version, in damage);
            Assert.True(delivery.TryConsume(session.AuthorityTick, in entry));
            Assert.False(delivery.TryConsume(session.AuthorityTick, in entry));
            Assert.Equal(damage, Assert.Single(floaters));
        }
        if (missingActor || intervalMismatch)
        {
            Assert.Equal(LocalStateSyncCastResult.CandidateFailed, outcome);
            Assert.Contains(missingActor ? "生命周期" : "配置", session.LastCandidateFailure?.Message);
            Assert.Same(previous, session.PublishedWorld);
            Assert.Equal(before, session.Observation.Position);
            Assert.Empty(session.LastReplay);
            Assert.Equal(1, session.PendingCount);
            return;
        }

        Assert.True(outcome == LocalStateSyncCastResult.Published, session.LastCandidateFailure?.ToString());
        Assert.NotSame(previous, session.PublishedWorld);
        Assert.Equal(2, session.AuthorityTick);
        Assert.Equal(4, session.PublishedTick);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(new long?[] { null, 2 }, session.LastReplay.Select(step => step.Input));
        Assert.NotEqual(before, session.Observation.Position);
        StepAuthority(3);
        StepAuthority(4, pending);
        var published = Assert.IsType<LocalStateSyncBattleCastWorld>(session.PublishedWorld);
        AssertMotion(Assert.IsType<EntitasWorld>(published.ProjectionWorld));
        Assert.NotNull(session.Observation.CastElapsedMs);
        StepAuthority(5);
        Assert.True(session.Advance(5, null));
        Assert.Same(published, session.PublishedWorld);
        var candidate = Assert.IsType<EntitasWorld>(published.ProjectionWorld);
        AssertMotion(candidate);
        if (areaCase is "growing" or "rotating")
        {
            var frame = new FrameIndex(5);
            var authorityArea = ReadArea(authority);
            var candidateArea = ReadArea(candidate);
            if (areaCase == "growing")
            {
                Assert.Equal(8, candidateArea.GrowthDurationFrames);
                Assert.InRange(candidateArea.GrowthElapsedFrames, 1, 7);
                Assert.Equal(authorityArea.GrowthElapsedFrames, candidateArea.GrowthElapsedFrames);
            }
            else
            {
                Assert.Equal("abilitykit.area.endpoint-rotation", candidateArea.SweepKey);
                Assert.Equal(1, candidateArea.SweepVersion);
                Assert.Equal(authorityArea.SweepPayload, candidateArea.SweepPayload);
                Assert.InRange(candidateArea.SweepElapsedFrames, 1, 7);
                Assert.Equal(authorityArea.SweepElapsedFrames, candidateArea.SweepElapsedFrames);
                Assert.Equal(authorityArea.SweepClaims, candidateArea.SweepClaims);
                Assert.NotEmpty(candidateArea.SweepClaims!);
            }
            Assert.Equal(authorityArea.Overlaps.Length, candidateArea.Overlaps.Length);

            AreaSnapshotItem ReadArea(EntitasWorld world) => Assert.Single(ProjectileRollbackProvider.ReadAreaSnapshot(
                world.Services.Resolve<IProjectileService>().ExportRollback(frame), frame).Items);
        }
        if (areaCase == "active")
        {
            Assert.True(candidate.Services.Resolve<MobaAreaRuntimeService>().TryGetArea(areaId.Value, out var info));
            Assert.True(info.SkillRuntimeHandle.IsValid);
            Assert.False(candidate.Services.Resolve<IProjectileService>().TryAcceptAreaEnter(areaId, target));
            Assert.False(authority.Services.Resolve<IProjectileService>().TryAcceptAreaEnter(areaId, target));
            for (var tick = 6; tick <= 7; tick++)
            {
                StepAuthority(tick);
                Assert.True(session.Advance(tick, null));
            }
            Assert.False(candidate.Services.Resolve<MobaAreaRuntimeService>().TryGetArea(areaId.Value, out _));
            Assert.Empty(candidate.Services.Resolve<MobaSkillCastRuntimeService>().CaptureRollbackSnapshot().Retains);
            Assert.Contains(areaEvents[authority], evt => evt.Event == "area.spawn" && evt.Tick <= 2);
            Assert.Contains(areaEvents[authority], evt => evt.Event == "area.exit" && evt.Target == target && evt.Tick > 2);
            Assert.Single(areaEvents[candidate], evt => evt.Event == "area.expire");
            Assert.Equal(areaEvents[authority].Where(evt => evt.Tick > 2), areaEvents[candidate]);
        }

        EntitasWorld Build(string name, bool includeOpponent, bool mismatchedInterval = false)
        {
            var world = BattleWorld.Build(name, windup: true, includeOpponent: includeOpponent,
                intervalFixture: intervalEnabled ? new ContinuousProcessDTO
                {
                    Id = processId, DurationMs = 300, IntervalMs = mismatchedInterval ? 46 : 45,
                    IntervalTriggerIds = new[] { triggerId },
                } : null);
            if (areaCase.Length != 0)
            {
                var events = new List<(string, int, int)>();
                areaEvents.Add(world, events);
                var bus = world.Services.Resolve<AbilityKit.Triggering.Eventing.IEventBus>();
                foreach (var eventId in new[] { "area.spawn", "area.enter", "area.exit", "area.expire" })
                    bus.Subscribe(new EventKey<AreaEventArgs>(TriggeringIdUtil.GetEventEid(eventId)),
                        evt => events.Add((eventId, evt.Frame, evt.TargetActorId)));
            }
            if (!intervalEnabled) return world;
            try
            {
                var overlay = new TriggerPlanJsonDatabase();
                overlay.LoadFromJson($$"""
                    {"format":"runtime","formatVersion":1,"triggers":[
                      {"triggerId":{{triggerId}},"actions":[{"actionId":{{actionId}},"arity":0}]}]}
                    """);
                world.Services.Resolve<TriggerPlanJsonDatabase>().MergeFrom(overlay);
                var ticks = new List<int>();
                dispatches.Add(world, ticks);
                world.Services.Resolve<ActionRegistry>().Register<NamedAction0<object, object, IWorldResolver>>(new ActionId(actionId),
                    (_, _, action) => ticks.Add(action.Context.Resolve<IFrameTime>().Frame.Value), isDeterministic: true);
                var committedHealth = new List<MobaHealthChangeResult>();
                healthCommits.Add(world, committedHealth);
                world.Services.Resolve<AbilityKit.Triggering.Eventing.IEventBus>().Subscribe(
                    DamagePipelineEvents.Bound.HealthCommitted.Key,
                    committedHealth.Add);
                return world;
            }
            catch
            {
                world.Dispose();
                throw;
            }
        }

        void StepAuthority(int tick, SkillInputEvent? input = null, bool applyConfirmedDamage = false)
        {
            Assert.IsType<FrameTime>(authority.Services.Resolve<IFrameTime>()).StepTo(new FrameIndex(tick), Delta);
            if (applyConfirmedDamage)
            {
                var damage = Fixed64.FromRaw(Fixed64.FromInt32(23).RawValue + 1);
                Assert.True(authority.Services.Resolve<MobaDamageService>().CommitDamage(owner, target, 0, damage).Succeeded);
                Assert.NotEqual(ReadHp(authority), Fixed64.FromSingle(ReadHp(authority).ToSingle()));
            }
            if (input is { } press)
            {
                var result = authority.Services.Resolve<SkillCastCoordinator>().TryHandleInputResult(owner, in press);
                Assert.True(result.Success, result.Code + ": " + result.Message);
            }
            authority.Tick(Delta);
        }

        void AddMotion(int sourceActor, Vec3 direction, int group)
        {
            var identity = new MobaMotionContinuousIdentity("roster-test-motion", 951000 + group, sourceActor, owner, owner, 0, default);
            var config = new MobaMotionContinuousResolvedConfig(identity.ConfigId, 1, null, null, null, 0, null);
            var source = new FixedDeltaMotionSource(direction, 1, 1, group, MotionStacking.Additive);
            var dependencies = new MobaMotionContinuousDependencies(registry, source, default, default, null);
            Assert.True(authority.Services.Resolve<MobaContinuousManager>().TryActivate(
                new MobaMotionContinuousRuntime(in identity, in config, in dependencies)));
        }

        AreaId SpawnArea()
        {
            const int template = 1, group = 23;
            Assert.True(registry.TryGet(target, out var actor));
            var center = actor.transform.Value.Position;
            var projectiles = authority.Services.Resolve<IProjectileService>();
            var contexts = authority.Services.Resolve<MobaExecutionContextRegistry>();
            var root = contexts.Create(new MobaExecutionContextCreateRequest(MobaExecutionKind.SkillCast, 951550, owner, target, frame: 1));
            var skills = authority.Services.Resolve<MobaSkillCastRuntimeService>();
            var cast = skills.Create(new MobaSkillCastRuntimeCreateRequest(951550, 1, 1, 1, owner, target, center, Vec3.Forward, root.ContextId));
            var source = contexts.Create(new MobaExecutionContextCreateRequest(MobaExecutionKind.AreaSpawn, template, owner, 0,
                parentContextId: root.ContextId, rootContextId: root.ContextId, ownerContextId: root.ContextId, frame: 1));
            var growing = areaCase == "growing";
            var rotating = areaCase == "rotating";
            var kind = growing || rotating ? OverlapShapeKind.Rectangle : OverlapShapeKind.Circle;
            var physical = new AreaSpawnParams(owner, center, 8, 5, MobaCollisionLayers.UnitMask, 1,
                kind, width: 16, length: 16, anchorAtOrigin: rotating,
                rootContextId: root.ContextId, groupKey: group, claimTargetsWithinGroup: true,
                rectangleGrowth: growing ? new AreaRectangleGrowth(2, 2, 8) : default,
                rotationSweep: rotating ? new AreaRotationSweep(120, 8) : default);
            var area = projectiles.SpawnArea(in physical, 1);
            Assert.True(projectiles.TryAcceptAreaEnter(area, target));
            authority.Services.Resolve<MobaAreaRuntimeService>().RegisterSpawn(area, template, owner, in center, 8,
                MobaCollisionLayers.UnitMask, 10, 1, 0, source.ContextId, root.ContextId, root.ContextId,
                (int)kind, Vec3.Forward, 0, 16, 16, cast.Handle,
                groupKey: areaCase == "wrong-group" ? group + 1 : group, claimTargetsWithinGroup: true);
            Assert.True(skills.MarkPipelineEnded(cast.RuntimeId, MobaSkillRuntimeEndReason.PipelineCompleted));
            return area;
        }

        LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> Capture(int tick, long revision)
        {
            var rows = ids.Select(id =>
            {
                Assert.True(registry.TryGet(id, out var actor));
                var pose = actor.transform.Value;
                var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
                return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z, 0, 0, 0,
                    hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, 0, id == owner ? 1 : 2);
            }).ToArray();
            var row = rows[0];
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var roster = LocalStateSyncBattleRosterCut.Capture(authority.Services, in stamp, rows);
            var coverage = LocalStateSyncBattleCastCoverage.ForRoster(roster);
            Assert.True(coverage.Matches(in stamp));
            Assert.True(roster.MatchesRows(rows.Reverse().ToArray()));
            Assert.False(roster.MatchesRows(rows.Skip(1).ToArray()));
            Assert.True(registry.TryGet(owner, out var caster));
            var state = new MobaActorStateImport(owner, row.X, row.Y, row.Z, row.Rotation, row.Hp, row.HpMax, row.TeamId,
                row.Kind, row.Code, row.OwnerNetId);
            var economy = new LocalStateSyncCastEconomy(caster.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                Slot(FirstSlot), Slot(SecondSlot));
            var replacement = rows[1];
            var differentRoster = new[] { row, new GatewayStateSyncActorSnapshot(replacement.ActorId + 1,
                replacement.X, replacement.Y, replacement.Z, replacement.Rotation, replacement.VelocityX,
                replacement.VelocityZ, replacement.Hp, replacement.HpMax, replacement.TeamId, replacement.Kind,
                replacement.Code, replacement.OwnerNetId) };
            var matching = coverage.ResolveDelivery(in stamp, in state, in economy, false, 0, null, rows);
            Assert.True(matching.Covered);
            Assert.Same(roster, matching.Cut.Roster);
            var mismatched = coverage.ResolveDelivery(in stamp, in state, in economy, false, 0, null, differentRoster);
            Assert.False(mismatched.Covered);
            Assert.True(mismatched.RetainPrevious);
            Assert.Null(mismatched.Cut.Roster);
            var cut = new LocalStateSyncBattleCastCut(tick, state, economy, roster: roster);
            return new(in stamp, cut, cut.Observe());

            LocalStateSyncCastSlot Slot(int number)
            {
                var slot = caster.skillLoadout.ActiveSkills[number - 1];
                return new(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
            }
        }

        LocalStateSyncCastResult Adopt(LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> anchor,
            long through) => session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in anchor.Stamp, through),
                retainPredictionUntilReady: true);

        void AssertMotion(EntitasWorld candidate)
        {
            var candidateActors = candidate.Services.Resolve<MobaActorRegistry>();
            for (var index = 0; index < ids.Count; index++)
            {
                Assert.True(registry.TryGet(ids[index], out var expected));
                Assert.True(candidateActors.TryGet(ids[index], out var actual));
                if (index == 0)
                    Assert.Equal(2, expected.motion.Pipeline.CaptureSourceOrder()
                        .Count(source => source is FixedDeltaMotionSource && source.IsActive));
                AssertMotionEquivalent(expected, actual);
            }
            if (!intervalEnabled) return;
            var authorityOrder = authority.Services.Resolve<MobaContinuousManager>().GetAllContinuous();
            var candidateOrder = candidate.Services.Resolve<MobaContinuousManager>().GetAllContinuous();
            Assert.Equal(authorityOrder.Select(instance => instance.Config.Id), candidateOrder.Select(instance => instance.Config.Id));
            Assert.IsType<MobaTriggerIntervalContinuousRuntime>(candidateOrder[1]);
            var expectedInterval = Assert.Single(authority.Services.Resolve<MobaTriggerIntervalContinuousService>().CaptureRollbackEntries());
            var actualInterval = Assert.Single(candidate.Services.Resolve<MobaTriggerIntervalContinuousService>().CaptureRollbackEntries());
            Assert.Equal(expectedInterval, actualInterval);
            Assert.True(actualInterval.ElapsedRaw > Fixed64.FromSingle(.045f).RawValue);
            Assert.Equal(new[] { 3, 4 }, dispatches[authority]);
            Assert.Equal(dispatches[authority], dispatches[candidate]);
            Assert.Single(healthCommits[authority]);
            Assert.Empty(healthCommits[candidate]);
            Assert.Equal(ReadHp(authority), ReadHp(candidate));
        }

        Fixed64 ReadHp(EntitasWorld world)
        {
            Assert.True(world.Services.Resolve<MobaActorRegistry>().TryGet(target, out var actor));
            return actor.resourceContainer.Value.Map[ResourceType.Hp].Current;
        }
    }

    [Fact]
    public void Confirmed_damage_has_its_own_order_and_discards_previous_target_lifetimes()
    {
        var firstStream = Guid.NewGuid();
        var nextStream = Guid.NewGuid();
        var targetVersion = 5;
        var shown = new List<DamageEventData>();
        var current = Create(firstStream);
        var damage = new DamageEventData(1, 2, 0, 0, 11, 89, false);
        var first = new LocalStateSyncConfirmedDamage(firstStream, 1, 3, 5, in damage);
        Assert.False(current.TryConsume(2, in first));
        var oldLifetime = new LocalStateSyncConfirmedDamage(firstStream, 2, 4, 5, in damage);
        Assert.False(current.TryConsume(4, in oldLifetime));
        Assert.True(current.TryConsume(4, in first));
        Assert.False(current.TryConsume(4, in first));
        targetVersion = 6;
        Assert.True(current.TryConsume(8, in oldLifetime));
        Assert.Single(shown);
        current = Create(nextStream);
        Assert.False(current.TryConsume(8, in first));
        var newLifetime = new LocalStateSyncConfirmedDamage(nextStream, 1, 6, 6, in damage);
        Assert.True(current.TryConsume(8, in newLifetime));
        Assert.False(current.TryConsume(8, in newLifetime));
        Assert.Equal(new[] { damage, damage }, shown);

        LocalStateSyncConfirmedDamageDelivery Create(Guid stream) =>
            new(stream, (actor, version) => actor == 2 && version == targetVersion, shown.Add);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("missing-cue")]
    [InlineData("extra-cue")]
    [InlineData("wrong-generation")]
    public void Settled_opponent_dash_restores_timed_hud_without_replaying_rejected_input(string? defect)
    {
        var opponentLoadout = new BattleLoadout(3005, 30050101, [30050201, 30050301, 30050401, 30050501], 3);
        using var authority = BattleWorld.Build("settled-opponent-dash-authority", includeOpponent: true,
            opponentLoadout: opponentLoadout, opponentDistance: 3);
        var services = authority.Services;
        var registry = services.Resolve<MobaActorRegistry>();
        var ids = registry.CopyActorIdsInOrder();
        Assert.Equal(2, ids.Count);
        var actorId = ids[0];
        var opponentId = ids[1];
        Assert.True(registry.TryGet(actorId, out var actor));
        Assert.True(registry.TryGet(opponentId, out var opponent));
        var cast = services.Resolve<SkillCastCoordinator>();
        var clock = Assert.IsType<FrameTime>(services.Resolve<IFrameTime>());
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, actorId,
            registry.GetEntityVersion(actorId));
        var candidates = 0;
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(in scope,
            () => new LocalStateSyncBattleCastWorld(in scope, Delta, BuildCandidate, observeCastProgress: true));
        var wasBlocked = false;
        var anchorTick = 0;
        for (var tick = 1; tick <= 120; tick++)
        {
            clock.StepTo(new FrameIndex(tick), Delta);
            if (tick == 2)
            {
                var aim = actor.transform.Value.Position;
                var result = cast.TryCastBySlot(opponentId, opponentLoadout.PrimarySlot, aim, -Vec3.Forward, 0);
                Assert.True(result.Success, result.FailReason);
            }
            authority.Tick(Delta);
            if (tick == 1)
            {
                Assert.Equal(LocalStateSyncCastResult.Published, Adopt(Capture(tick, 1), 0));
                continue;
            }
            var blocked = cast.CheckCombatRules(actorId, 30030301).Message == "caster_execution_blocked";
            SkillInputEvent? input = null;
            if (blocked && !wasBlocked)
            {
                var press = new SkillInputEvent(2, SkillInputPhase.Press, aimPos: opponent.transform.Value.Position,
                    aimDir: Vec3.Forward, targetFrame: tick, inputSequence: 1);
                Assert.False(cast.TryHandleInputResult(actorId, in press).Success);
                input = press;
            }
            Assert.True(session.Advance(tick, input), session.LastCandidateFailure?.ToString());
            if (input.HasValue) Assert.NotNull(session.Observation.CastElapsedMs);
            wasBlocked |= blocked;
            if (wasBlocked && !blocked && !cast.TryGetRunningBySlot(opponentId, opponentLoadout.PrimarySlot, out _))
            {
                anchorTick = tick;
                break;
            }
        }

        Assert.True(anchorTick > 2, "应在真实碰撞且施法和控制都结束后取截面。");
        var provider = services.Resolve<MobaBuffStateRecoveryProvider>();
        var hud = services.Resolve<MobaPresentationCueSnapshotService>();
        var active = Assert.Single(hud.ActiveCues.Values, item => item.Entry.OwnerKind == "Buff");
        Assert.Equal(opponentId, active.Entry.SourceActorId);
        Assert.Equal(opponentId, active.Entry.TargetActorId);
        var buff = Assert.Single(opponent.buffs.Active);
        var remaining = buff.Continuous.RemainingRaw;
        Assert.True(remaining > 0);
        Assert.Contains("未覆盖的依赖", Assert.Throws<InvalidOperationException>(() => provider.CaptureTimedBuffCut()).Message);
        Assert.NotNull(provider.CaptureTimedBuffCut(hud));
        Assert.Equal(remaining, Assert.Single(opponent.buffs.Active).Continuous.RemainingRaw);
        Assert.True(hud.TryGetActiveCue(active.Key, out var observed));
        Assert.Equal(active.Entry.Sequence, observed.Entry.Sequence);

        var previous = session.PublishedWorld;
        if (defect is "missing-cue" or "extra-cue")
        {
            var edited = active.Entry;
            if (defect == "missing-cue") hud.Remove(in edited);
            else
            {
                edited.InstanceKey += ":extra";
                edited.RequestKey = edited.InstanceKey;
                hud.Report(in edited);
            }
            Assert.Contains(defect == "missing-cue" ? "缺少一致的 HUD" : "未覆盖的活动提示",
                Assert.Throws<InvalidOperationException>(() => Capture(anchorTick, 2)).Message);
            Assert.Same(previous, session.PublishedWorld);
            Assert.Equal(1, session.PendingCount);
            return;
        }

        var anchor = Capture(anchorTick, 2);
        var deliveryTick = anchorTick + 2;
        for (var tick = anchorTick + 1; tick <= deliveryTick; tick++) Step(tick);
        var beforeDelivery = session.Observation;
        Assert.NotNull(beforeDelivery.CastElapsedMs);
        var resultAtDelivery = Adopt(anchor, 1);
        if (defect == "wrong-generation")
        {
            Assert.Equal(LocalStateSyncCastResult.CandidateFailed, resultAtDelivery);
            Assert.Contains("生命周期", session.LastCandidateFailure?.Message);
            Assert.Same(previous, session.PublishedWorld);
            Assert.Equal(beforeDelivery, session.Observation);
            Assert.Empty(session.LastReplay);
            Assert.Equal(1L, session.TerminalThrough);
            Assert.Equal(0, session.PendingCount);
            return;
        }

        Assert.True(resultAtDelivery == LocalStateSyncCastResult.Published, session.LastCandidateFailure?.ToString());
        Assert.NotSame(previous, session.PublishedWorld);
        Assert.Equal(deliveryTick, session.PublishedTick);
        Assert.Equal(anchorTick, session.AuthorityTick);
        Assert.Equal(0, session.PendingCount);
        Assert.Null(session.Observation.CastElapsedMs);
        Assert.Equal(new[] { anchorTick + 1, deliveryTick }, session.LastReplay.Select(step => step.Tick));
        Assert.All(session.LastReplay, step => Assert.Null(step.Input));
        var published = Assert.IsType<EntitasWorld>(Assert.IsType<LocalStateSyncBattleCastWorld>(session.PublishedWorld).ProjectionWorld);
        var predictedActors = published.Services.Resolve<MobaActorRegistry>();
        Assert.True(predictedActors.TryGet(opponentId, out var predictedOpponent));
        Assert.True(predictedActors.TryGet(actorId, out var predictedActor));
        var predictedHud = published.Services.Resolve<MobaPresentationCueSnapshotService>();
        Assert.False(predictedHud.HasPendingLocalCueEvents);
        for (var tick = deliveryTick; tick <= deliveryTick + 420; tick++)
        {
            if (tick > deliveryTick) Step(tick);
            Assert.Equal(actor.transform.Value.Position, session.Observation.Position);
            Assert.Equal(actor.resourceContainer.Value.Map[ResourceType.Hp].Current.RawValue,
                predictedActor.resourceContainer.Value.Map[ResourceType.Hp].Current.RawValue);
            var activeOnAuthority = hud.TryGetActiveCue(active.Key, out _);
            Assert.Equal(activeOnAuthority, predictedHud.TryGetActiveCue(active.Key, out var activeOnCandidate));
            if (!activeOnAuthority)
            {
                Assert.Empty(predictedOpponent.buffs.Active);
                output.WriteLine($"权威截面 Tick {anchorTick}，客户端发布 Tick {deliveryTick}，Buff 自然到期 Tick {tick}。");
                return;
            }
            var expected = Assert.Single(opponent.buffs.Active).Continuous;
            Assert.Equal(expected.RemainingRaw, Assert.Single(predictedOpponent.buffs.Active).Continuous.RemainingRaw);
            Assert.Equal(expected.RemainingSeconds, activeOnCandidate.Entry.RemainingSeconds);
        }
        Assert.Fail("未观测到权威与候选在同一 Tick 自然到期。");

        EntitasWorld BuildCandidate()
        {
            var world = BattleWorld.Build($"settled-opponent-dash-candidate-{++candidates}", includeOpponent: true,
                opponentLoadout: opponentLoadout, opponentDistance: 3);
            if (candidates > 1 && defect == "wrong-generation")
            {
                var targetRegistry = world.Services.Resolve<MobaActorRegistry>();
                Assert.True(targetRegistry.TryGet(opponentId, out var member));
                targetRegistry.RegisterRestored(opponentId, member, registry.GetEntityVersion(opponentId) + 1);
            }
            return world;
        }

        void Step(int tick)
        {
            clock.StepTo(new FrameIndex(tick), Delta);
            authority.Tick(Delta);
            Assert.True(session.Advance(tick, null), session.LastCandidateFailure?.ToString());
        }

        LocalStateSyncCastResult Adopt(LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> anchor,
            long through) => session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in anchor.Stamp, through),
                retainPredictionUntilReady: true);

        LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> Capture(int tick, long revision)
        {
            var rows = ids.Select(id =>
            {
                Assert.True(registry.TryGet(id, out var member));
                var pose = member.transform.Value;
                var hp = member.resourceContainer.Value.Map[ResourceType.Hp];
                return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z,
                    (float)Math.Atan2(pose.Forward.X, pose.Forward.Z), 0, 0, hp.Current.ToSingle(), hp.LastMax.ToSingle(),
                    (int)member.team.Value, 1, id == actorId ? 3003 : opponentLoadout.HeroId, id == actorId ? 1 : 2);
            }).ToArray();
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var roster = LocalStateSyncBattleRosterCut.Capture(services, in stamp, rows);
            var row = rows[0];
            var import = new MobaActorStateImport(actorId, row.X, row.Y, row.Z, row.Rotation, row.Hp, row.HpMax,
                row.TeamId, row.Kind, row.Code, row.OwnerNetId);
            var economy = new LocalStateSyncCastEconomy(actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                ReadSlot(2), ReadSlot(3));
            var cut = new LocalStateSyncBattleCastCut(tick, import, economy, roster: roster);
            return new(in stamp, cut, cut.Observe());
        }

        LocalStateSyncCastSlot ReadSlot(int number)
        {
            var slot = actor.skillLoadout.ActiveSkills[number - 1];
            return new(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
        }
    }

    [Theory]
    [InlineData(5, 15, null)]
    [InlineData(14, 18, null)]
    [InlineData(5, 15, "missing")]
    [InlineData(5, 15, "wrong-template")]
    public void Released_E_restores_motion_cast_and_timed_hud_from_one_anchor(int inputTick, int deliveryTick, string? defect)
    {
        var loadout = new BattleLoadout(3005, 30050101, [30050201, 30050301, 30050401, 30050501], 3);
        using var authority = BattleWorld.Build("active-dash-authority", loadout: loadout);
        var services = authority.Services;
        var actors = services.Resolve<MobaActorRegistry>();
        var actorId = Assert.Single(actors.CopyActorIdsInOrder());
        Assert.True(actors.TryGet(actorId, out var actor));
        var cues = services.Resolve<MobaPresentationCueSnapshotService>();
        var cast = services.Resolve<SkillCastCoordinator>();
        var clock = Assert.IsType<FrameTime>(services.Resolve<IFrameTime>());
        var anchorTick = inputTick + 2;
        for (var tick = 1; tick <= anchorTick; tick++)
        {
            clock.StepTo(new FrameIndex(tick), Delta);
            if (tick == inputTick)
            {
                var direction = inputTick == 5 ? Vec3.Forward : new Vec3(1, 0, 0);
                var press = new SkillInputEvent(loadout.PrimarySlot, SkillInputPhase.Press,
                    aimPos: actor.transform.Value.Position + direction * 6f, aimDir: direction, targetFrame: tick, inputSequence: 1);
                Assert.True(cast.TryHandleInputResult(actorId, in press).Success);
            }
            authority.Tick(Delta);
        }

        var cue = Assert.Single(cues.ActiveCues.Values, item => item.Entry.Domain == (int)PresentationCueDomain.Buff).Entry;
        var key = cue.InstanceKey;
        var pose = actor.transform.Value;
        var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
        var row = new GatewayStateSyncActorSnapshot(actorId, pose.Position.X, pose.Position.Y, pose.Position.Z,
            (float)Math.Atan2(pose.Forward.X, pose.Forward.Z), 0, 0, hp.Current.ToSingle(), hp.LastMax.ToSingle(),
            (int)actor.team.Value, 1, loadout.HeroId, 1);
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, actorId, actors.GetEntityVersion(actorId));
        var stamp = new LocalStateSyncCastStamp(in scope, anchorTick, 1);
        if (defect != null)
        {
            if (defect == "missing") cues.Remove(in cue);
            else
            {
                cue.TemplateId++;
                cues.Report(in cue);
            }
            var error = Assert.Throws<InvalidOperationException>(() =>
                LocalStateSyncBattleRosterCut.Capture(services, in stamp, [row], includeReleasedMotion: true));
            Assert.Contains("HUD", error.Message);
            return;
        }

        var roster = LocalStateSyncBattleRosterCut.Capture(services, in stamp, [row], includeReleasedMotion: true);
        var import = new MobaActorStateImport(actorId, row.X, row.Y, row.Z, row.Rotation, row.Hp, row.HpMax,
            row.TeamId, row.Kind, row.Code, row.OwnerNetId);
        var economy = new LocalStateSyncCastEconomy(actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
            ReadSlot(2), ReadSlot(3));
        var cut = new LocalStateSyncBattleCastCut(anchorTick, import, economy, roster: roster);
        var anchor = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(in stamp, cut, cut.Observe());
        var delayedStamp = new LocalStateSyncCastStamp(in scope, anchorTick, 2);
        var delayedRoster = LocalStateSyncBattleRosterCut.Capture(services, in delayedStamp, [row], includeReleasedMotion: true);
        var delayedCut = new LocalStateSyncBattleCastCut(anchorTick, import, economy, roster: delayedRoster);
        var delayed = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in delayedStamp, delayedCut, delayedCut.Observe());
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(in scope,
            () => new LocalStateSyncBattleCastWorld(in scope, Delta, () => BattleWorld.Build("active-dash-candidate", loadout: loadout)));
        var result = session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 1), retainPredictionUntilReady: true);
        Assert.True(result == LocalStateSyncCastResult.Published, session.LastCandidateFailure?.ToString() ?? result.ToString());
        var candidate = Assert.IsType<EntitasWorld>(Assert.IsType<LocalStateSyncBattleCastWorld>(session.PublishedWorld).ProjectionWorld);
        var restoredCues = candidate.Services.Resolve<MobaPresentationCueSnapshotService>();
        Assert.False(restoredCues.HasPendingLocalCueEvents);
        Assert.True(candidate.Services.Resolve<MobaActorRegistry>().TryGet(actorId, out var restoredActor));
        var restoredCast = candidate.Services.Resolve<SkillCastCoordinator>();
        var runtimeId = Assert.Single(cast.CaptureRunnerState(typed: true).Entries).RuntimeId;
        var sawEnd = false;
        var sawExpiry = false;
        var sawMove = false;
        AssertEquivalent();
        for (var tick = anchorTick + 1; tick <= 430; tick++)
        {
            clock.StepTo(new FrameIndex(tick), Delta);
            authority.Tick(Delta);
            Assert.True(session.Advance(tick, null), session.LastCandidateFailure?.ToString());
            if (tick == deliveryTick)
            {
                var prior = session.PublishedWorld;
                var before = session.Observation;
                var replacement = session.Adopt(in delayed, new LocalStateSyncCastTerminalProof(in delayedStamp, 1),
                    retainPredictionUntilReady: true, requireInputFreeReplay: true);
                Assert.True(replacement == LocalStateSyncCastResult.Published, session.LastCandidateFailure?.ToString());
                Assert.NotSame(prior, session.PublishedWorld);
                Assert.Equal(before, session.Observation);
                Assert.Equal(deliveryTick, session.PublishedTick);
                Assert.NotEqual(pose.Position, session.Observation.Position);
                Assert.Equal(Enumerable.Range(anchorTick + 1, deliveryTick - anchorTick), session.LastReplay.Select(step => step.Tick));
                Assert.All(session.LastReplay, step => Assert.True(!step.Input.HasValue && step.Rejection == null));
                candidate = Assert.IsType<EntitasWorld>(Assert.IsType<LocalStateSyncBattleCastWorld>(session.PublishedWorld).ProjectionWorld);
                restoredCues = candidate.Services.Resolve<MobaPresentationCueSnapshotService>();
                Assert.True(candidate.Services.Resolve<MobaActorRegistry>().TryGet(actorId, out restoredActor));
                restoredCast = candidate.Services.Resolve<SkillCastCoordinator>();
                Assert.False(restoredCues.HasPendingLocalCueEvents);
            }
            AssertEquivalent();
        }
        Assert.True(sawMove && sawEnd && sawExpiry);

        void AssertEquivalent()
        {
            Assert.Equal(actor.transform.Value.Position, session.Observation.Position);
            AssertMotionEquivalent(actor, restoredActor);
            sawMove |= !pose.Position.Equals(session.Observation.Position);
            Assert.Equal(actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue, session.Observation.Economy.ManaRaw);
            var running = cast.TryGetLatestRunning(actorId, out var expected);
            Assert.Equal(running, restoredCast.TryGetLatestRunning(actorId, out var actual));
            if (running)
            {
                Assert.Equal(expected.ElapsedMs, actual.ElapsedMs);
                Assert.Equal(runtimeId, Assert.Single(restoredCast.CaptureRunnerState(typed: true).Entries).RuntimeId);
            }
            else sawEnd = true;
            var hasCue = cues.TryGetActiveCue(key, out _);
            Assert.Equal(hasCue, restoredCues.TryGetActiveCue(key, out var projected));
            if (hasCue)
            {
                var authorityBuff = Assert.Single(actor.buffs.Active, buff => buff.BuffId == 30050090);
                Assert.Equal(authorityBuff.Continuous.RemainingSeconds, projected.Entry.RemainingSeconds);
                Assert.Equal(authorityBuff.Continuous.ElapsedSeconds, projected.Entry.ElapsedSeconds);
                Assert.Equal(authorityBuff.Continuous.RemainingRaw, Assert.Single(restoredActor.buffs.Active).Continuous.RemainingRaw);
            }
            else sawExpiry = true;
        }

        LocalStateSyncCastSlot ReadSlot(int number)
        {
            var slot = actor.skillLoadout.ActiveSkills[number - 1];
            return new(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
        }
    }

    [Theory]
    [InlineData("settled")]
    [InlineData("wrong-life")]
    [InlineData("invalid-resource")]
    [InlineData("ambiguous")]
    public void Settled_official_E_receipt_requires_matching_identity_and_restores_without_refunding(string variant)
    {
        var loadout = new BattleLoadout(3005, 30050101, [30050201, 30050301, 30050401, 30050501], 3);
        using var world = BattleWorld.Build("settled-dash-authority", loadout: loadout);
        var services = world.Services;
        var actors = services.Resolve<MobaActorRegistry>();
        var caster = Assert.Single(actors.CopyActorIdsInOrder());
        Assert.True(actors.TryGet(caster, out var actor));
        var clock = Assert.IsType<FrameTime>(services.Resolve<IFrameTime>());
        var cast = services.Resolve<SkillCastCoordinator>();
        var economy = services.Resolve<MobaSkillEconomyService>();
        const int inputTick = 14, settledTick = inputTick + 13 * 32;
        for (var tick = 1; tick <= settledTick; tick++)
        {
            clock.StepTo(new FrameIndex(tick), Delta);
            if (tick == inputTick)
            {
                var direction = new Vec3(1, 0, 0);
                var input = new SkillInputEvent(loadout.PrimarySlot, SkillInputPhase.Press,
                    aimPos: actor.transform.Value.Position + direction * 6f, aimDir: direction, targetFrame: tick, inputSequence: 1);
                Assert.True(cast.TryHandleInputResult(caster, in input).Success);
            }
            world.Tick(Delta);
        }

        Assert.False(cast.TryGetLatestRunning(caster, out _));
        Assert.Empty(cast.CaptureRunnerState(typed: true).Entries);
        var settled = economy.CaptureRollbackSnapshot();
        Assert.Empty(settled.Transactions);
        Assert.Empty(settled.Cooldowns);
        Assert.Empty(settled.GlobalCooldowns);
        var receipt = Assert.Single(settled.KillRefunds);
        Assert.Equal(caster, receipt.ActorId);
        Assert.Equal(30050401, receipt.SkillId);
        Assert.True(receipt.AmountRaw > 0);
        var pose = actor.transform.Value;
        var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
        var row = new GatewayStateSyncActorSnapshot(caster, pose.Position.X, pose.Position.Y, pose.Position.Z, 0, 0, 0,
            hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, loadout.HeroId, 1);
        var scope = new LocalStateSyncCastScope(1, 1, Guid.NewGuid(), Guid.NewGuid(), 1, caster, actors.GetEntityVersion(caster));
        var stamp = new LocalStateSyncCastStamp(in scope, settledTick, 1);
        var handle = receipt.Handle;
        if (variant == "invalid-resource")
        {
            var invalid = new MobaSkillEconomyKillRefundSnapshot(in handle, caster, receipt.SkillId, (int)ResourceType.Hp, receipt.AmountRaw);
            var malformed = new MobaSkillEconomyServiceSnapshot([], [], [], [invalid]);
            economy.RestoreRollbackSnapshot(in malformed);
        }
        if (variant == "ambiguous")
        {
            var runtimes = services.Resolve<MobaSkillCastRuntimeService>();
            var state = runtimes.CaptureRollbackSnapshot();
            var otherHandle = new MobaSkillCastRuntimeHandle(state.NextRuntimeId, state.NextGeneration, handle.RootContextId);
            var other = new MobaSkillEconomyKillRefundSnapshot(in otherHandle, caster, receipt.SkillId, receipt.ResourceType, receipt.AmountRaw);
            var advanced = new MobaSkillCastRuntimeServiceSnapshot(state.NextRuntimeId + 1, state.NextRetainId, state.NextGeneration + 1,
                state.Runtimes, state.Retains);
            runtimes.RestoreRollbackSnapshot(in advanced);
            var multiple = new MobaSkillEconomyServiceSnapshot([], [], [], [receipt, other]);
            economy.RestoreRollbackSnapshot(in multiple);
        }
        if (variant is "invalid-resource" or "ambiguous")
        {
            var error = Assert.Throws<InvalidOperationException>(() => LocalStateSyncBattleRosterCut.Capture(services, in stamp, [row]));
            Assert.Contains("击杀返还凭证", error.Message);
            return;
        }

        var cut = LocalStateSyncBattleRosterCut.Capture(services, in stamp, [row]);
        using var candidate = BattleWorld.Build("settled-dash-candidate", loadout: loadout);
        var target = candidate.Services;
        var targetEconomy = target.Resolve<MobaSkillEconomyService>();
        Assert.IsType<FrameTime>(target.Resolve<IFrameTime>()).StepTo(new FrameIndex(settledTick), Delta);
        if (variant == "wrong-life")
        {
            var candidateActors = target.Resolve<MobaActorRegistry>();
            Assert.True(candidateActors.TryGet(caster, out var wrongLife));
            candidateActors.RegisterRestored(caster, wrongLife, scope.EntityVersion + 1);
            Assert.Throws<InvalidOperationException>(() => cut.Restore(target, in scope, settledTick));
            Assert.Empty(targetEconomy.CaptureRollbackSnapshot().KillRefunds);
            return;
        }

        var mana = actor.resourceContainer.Value.Map[ResourceType.Mana].Current;
        cut.Restore(target, in scope, settledTick);
        Assert.True(target.Resolve<MobaActorRegistry>().TryGet(caster, out var restoredActor));
        Assert.Equal(mana, restoredActor.resourceContainer.Value.Map[ResourceType.Mana].Current);
        var restored = Assert.Single(targetEconomy.CaptureRollbackSnapshot().KillRefunds);
        Assert.Equal(receipt, restored);
        Assert.Equal(handle.RootContextId, restored.Handle.RootContextId);
        cut.ValidateSettledReceiptReplay(target);
        Assert.True(targetEconomy.TryRefundKillCost(in handle, caster, receipt.SkillId, out var amount));
        Assert.Equal(receipt.AmountRaw, amount.RawValue);
        Assert.False(targetEconomy.TryRefundKillCost(in handle, caster, receipt.SkillId, out _));
        Assert.Throws<InvalidOperationException>(() => cut.ValidateSettledReceiptReplay(target));
        Assert.Equal(receipt, Assert.Single(economy.CaptureRollbackSnapshot().KillRefunds));
    }

    [Fact]
    public void Authority_target_miss_keeps_the_existing_input_disposition()
    {
        var loadout = new BattleLoadout(3007, 30070101, [30070201, 30070301, 30070401, 30070501], 5);
        using var world = BattleWorld.Build("target-miss-authority", loadout: loadout, includeOpponent: true);
        var services = world.Services;
        var actors = services.Resolve<MobaActorRegistry>();
        var playerId = new PlayerId(BattleStartConfig.CreateDefault().PlayerId);
        Assert.True(services.Resolve<MobaPlayerActorMapService>().TryGetActorId(playerId, out var casterId));
        var targetId = Assert.Single(actors.CopyActorIdsInOrder(), id => id != casterId);
        Assert.True(actors.TryGet(casterId, out var caster));
        Assert.True(actors.TryGet(targetId, out var target));
        Assert.True(MobaSkillRuntimeAccess.TryReadCastRange(services, caster, loadout.PrimarySlot,
            out var skillId, out _, out var range));
        Assert.Equal(loadout.BasicAttack, skillId);
        Assert.True(range > 0);
        var targetPosition = caster.transform.Value.Position + new Vec3(0, 0, range + 2f);
        target.ReplaceTransform(new Transform3(targetPosition, target.transform.Value.Rotation, target.transform.Value.Scale));

        var time = Assert.IsType<FrameTime>(services.Resolve<IFrameTime>());
        var frame = new FrameIndex(time.Frame.Value + 1);
        time.StepTo(frame, Delta);
        var input = new SkillInputEvent(loadout.PrimarySlot, SkillInputPhase.Press, targetActorId: targetId);
        var command = new PlayerInputCommand(frame, playerId, MobaOpCodes.Input.SkillInput, SkillInputCodec.Serialize(in input));
        var outcomes = new List<MobaFrameInputDisposition>();
        var submit = services.Resolve<MobaBattleIOPort>().SubmitObserved(frame, [command],
            (_, disposition) => outcomes.Add(disposition));

        Assert.False(submit.Succeeded);
        Assert.Equal(MobaInputSubmitFailureCode.NoCommandHandled, submit.FailureCode);
        Assert.Equal(MobaFrameInputDisposition.Unknown, Assert.Single(outcomes));
        Assert.False(services.Resolve<SkillCastCoordinator>().TryGetLatestRunning(casterId, out _));
        world.Tick(Delta);
    }

    [Fact]
    public void Authority_projects_continuous_follow_and_stable_idle_at_the_owner_boundary()
    {
        using var world = BattleWorld.Build("summon-follow-authority");
        var services = world.Services;
        var actors = services.Resolve<MobaActorRegistry>();
        var ownerId = Assert.Single(actors.CopyActorIdsInOrder());
        Assert.True(actors.TryGet(ownerId, out var owner));
        var frame = Assert.IsType<FrameTime>(services.Resolve<IFrameTime>());
        var casts = services.Resolve<SkillCastCoordinator>();
        var projection = services.Resolve<IActorProjectionProducer>();
        var ownerStart = new Vec3(7f, 0f, -4f);
        owner.ReplaceTransform(new Transform3(ownerStart, Quat.Identity, owner.transform.Value.Scale));
        var spawn = ownerStart + new Vec3(0f, 0f, 5f);
        Assert.True(services.Resolve<MobaSummonService>().TrySummon(ownerId, 30030502,
            in spawn, Vec3.Forward, default(SummonSourceContext), out var petId));

        Step(0f);
        Assert.Equal(spawn.Z, projection.ExtractFull(petId).PosZ);
        for (var sample = 0; sample < 28; sample++)
        {
            var previous = projection.ExtractFull(petId).PosZ;
            Step(-1f);
            var petZ = projection.ExtractFull(petId).PosZ;
            var ownerZ = projection.ExtractFull(ownerId).PosZ;
            if (sample >= 2) Assert.InRange(previous - petZ, 0.04f, 0.15f);
            Assert.InRange(petZ - ownerZ, 4.8f, 5.25f);
        }

        Step(0f);
        Step(0f);
        var settledZ = projection.ExtractFull(petId).PosZ;
        for (var sample = 0; sample < 6; sample++)
        {
            Step(0f);
            Assert.Equal(settledZ, projection.ExtractFull(petId).PosZ);
        }
        for (var sample = 0; sample < 10; sample++)
        {
            Step(1f);
            Assert.Equal(settledZ, projection.ExtractFull(petId).PosZ);
        }
        for (var sample = 0; sample < 24; sample++) Step(-1f);
        Assert.True(projection.ExtractFull(petId).PosZ < settledZ - 0.5f);

        void Step(float direction)
        {
            frame.StepTo(new FrameIndex(frame.Frame.Value + 1), Delta);
            var intent = MobaActorIntent.MoveDirection(0f, direction);
            Assert.True(MobaMoveInputCommandHandler.TryApplyDirection(owner, ownerId, casts, in intent));
            world.Tick(Delta);
        }
    }
    private const int FirstSlot = 2, SecondSlot = 3;
    private const int AnchorTick = 100, PendingTick = 102;
    [Fact]
    public void First_hit_reconciles_through_production_damage_without_reapplying_committed_damage()
    {
        const int mask = MobaCollisionLayers.UnitMask, projectileCode = 982103, beforeHitTick = 2, predictionHead = 5;
        using var reference = Build("first-hit", 6);
        using var corrected = Build("first-hit-corrected", 45);
        var registry = reference.Services.Resolve<MobaActorRegistry>();
        var ids = registry.CopyActorIdsInOrder();
        var owner = ids[0];
        var target = ids[1];
        var authorityEvents = new List<(int Tick, DamageResult Result)>();
        using var damageSubscription = reference.Services.Resolve<IEventBus>().Subscribe(
            DamagePipelineEvents.Bound.AfterApply.Key,
            result => authorityEvents.Add((reference.Services.Resolve<IFrameTime>().Frame.Value, result)));
        var stream = Guid.NewGuid();
        var presented = new List<DamageEventData>();
        var confirmation = new LocalStateSyncConfirmedDamageDelivery(stream, registry.MatchesEntityVersion, presented.Add);
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, owner,
            registry.GetEntityVersion(owner));
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta, () => Build("first-hit-candidate", 6),
                projectileMask: mask), projectileMask: mask);

        for (var tick = 1; tick <= beforeHitTick; ++tick)
        {
            Step(reference, tick, cast: tick == 1);
            Step(corrected, tick, cast: tick == 1);
        }
        var fullHealth = Health(reference);
        var firstCut = Capture(reference, beforeHitTick, 1);
        var correctedCut = Capture(corrected, beforeHitTick, 2);
        Assert.NotNull(firstCut.State.Projectile.ActorId);
        Assert.Equal(LocalStateSyncCastResult.Published, Publish(firstCut));
        for (var tick = beforeHitTick + 1; tick <= predictionHead; ++tick)
            Assert.True(session.Advance(tick, null));
        var predicted = Published();
        Assert.Equal(fullHealth - Fixed64.FromInt32(20), Health(predicted));
        Assert.Equal(fullHealth, Health(reference));
        Assert.Empty(authorityEvents);
        Assert.Null(session.Observation.Flight);
        var world = Assert.IsType<LocalStateSyncBattleCastWorld>(session.PublishedWorld);
        var projection = world.ResolveViewProjection(() => reference.Services.Resolve<IActorProjectionProducer>());
        Assert.Equal(fullHealth.ToSingle(), projection.ExtractFull(target).Hp);
        Assert.Equal(fullHealth.ToSingle(), projection.ExtractSpawn(target).Hp);
        var rows = new List<ActorProjectionData>();
        projection.ExtractAll(rows);
        Assert.Equal(fullHealth.ToSingle(), Assert.Single(rows, row => row.ActorId == target).Hp);
        Assert.False(world.ResolveViewProjection(() => null).ExtractFull(target).Has(ActorProjectionFields.Hp));

        for (var tick = beforeHitTick + 1; tick <= predictionHead; ++tick)
        {
            Step(reference, tick);
            Step(corrected, tick);
        }
        Assert.Equal(Health(reference), Health(predicted));
        Assert.Equal(Health(reference).ToSingle(), projection.ExtractFull(target).Hp);
        var effect = Assert.Single(authorityEvents);
        Assert.Equal(target, effect.Result.TargetActorId);
        var damage = new DamageEventData(AbilityKit.Demo.Moba.Share.DamageEventKind.Damage, effect.Result.AttackerActorId, effect.Result.TargetActorId,
            (int)effect.Result.DamageType, effect.Result.Value, (int)effect.Result.ReasonKind, effect.Result.ReasonParam,
            effect.Result.TargetHp, effect.Result.TargetMaxHp, false);
        var confirmed = new LocalStateSyncConfirmedDamage(stream, 1, effect.Tick, registry.GetEntityVersion(target), in damage);
        Assert.False(confirmation.TryConsume(session.AuthorityTick, in confirmed));
        Assert.Empty(presented);
        Assert.Equal(LocalStateSyncCastResult.Published, Publish(correctedCut));
        Assert.Equal(predictionHead, session.PublishedTick);
        Assert.Equal(fullHealth, Health(Published()));
        Assert.Equal(correctedCut.State.Projectile.ActorId, session.Observation.Flight?.ActorId);

        var committed = Capture(reference, predictionHead, 3);
        Assert.Null(committed.State.Projectile.ActorId);
        Assert.Equal(LocalStateSyncCastResult.Published, Publish(committed));
        Assert.True(confirmation.TryConsume(session.AuthorityTick, in confirmed));
        Assert.False(confirmation.TryConsume(session.AuthorityTick, in confirmed));
        Assert.Equal(20f, Assert.Single(presented).Value);
        var settled = Published();
        Assert.True(session.Advance(predictionHead + 1, null));
        Assert.Same(settled, Published());
        Assert.Equal(Health(reference), Health(settled));
        Assert.Null(session.Observation.Flight);

        static EntitasWorld Build(string id, int distance) => BattleWorld.Build(id, flightSpeed: 64,
            includeOpponent: true, opponentDistance: distance, firstHit: true);

        EntitasWorld Published() => (EntitasWorld)Assert.IsType<LocalStateSyncBattleCastWorld>(session.PublishedWorld).ProjectionWorld;

        Fixed64 Health(EntitasWorld world)
        {
            Assert.True(world.Services.Resolve<MobaActorRegistry>().TryGet(target, out var actor));
            return actor.resourceContainer.Value.Map[ResourceType.Hp].Current;
        }

        void Step(EntitasWorld world, int tick, bool cast = false)
        {
            ((FrameTime)world.Services.Resolve<IFrameTime>()).StepTo(new FrameIndex(tick), Delta);
            if (cast)
            {
                var press = new SkillInputEvent(FirstSlot, SkillInputPhase.Press, targetFrame: tick, inputSequence: 1);
                Assert.True(world.Services.Resolve<SkillCastCoordinator>().TryHandleInputResult(owner, in press).Success);
            }
            world.Tick(Delta);
        }

        LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> Capture(
            EntitasWorld world, int tick, long revision)
        {
            var actors = world.Services.Resolve<MobaActorRegistry>();
            var rows = actors.CopyActorIdsInOrder().Select(id =>
            {
                Assert.True(actors.TryGet(id, out var actor));
                var pose = actor.transform.Value;
                var yaw = (float)Math.Atan2(pose.Forward.X, pose.Forward.Z);
                if (actor.isFlyingProjectileTag)
                    return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z, yaw,
                        0, 0, 0, 0, (int)actor.team.Value, (int)SpawnEntityKind.Projectile, projectileCode, owner);
                var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
                return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z, yaw,
                    0, 0, hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, 3003, id == owner ? 1 : 2);
            }).ToArray();
            var stamp = new LocalStateSyncCastStamp(in scope, tick, revision);
            var hit = new LocalStateSyncProjectileCut.FirstHitBinding(world.Services, target, actors.GetEntityVersion(target), projectileCode);
            var roster = LocalStateSyncBattleRosterCut.CaptureWithFlight(world, in stamp, rows, mask, hit);
            Assert.True(actors.TryGet(owner, out var caster));
            var economy = new LocalStateSyncCastEconomy(caster.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                Slot(FirstSlot), Slot(SecondSlot));
            var row = rows[0];
            var actorState = new MobaActorStateImport(row.ActorId, row.X, row.Y, row.Z, row.Rotation, row.Hp, row.HpMax,
                row.TeamId, row.Kind, row.Code, row.OwnerNetId);
            var coverage = LocalStateSyncBattleCastCoverage.ForRoster(roster);
            var delivery = coverage.ResolveDelivery(in stamp, in actorState, in economy, false, mask, null, rows);
            Assert.True(delivery.Covered);
            return new(in stamp, delivery.Cut, delivery.Cut.Observe());

            LocalStateSyncCastSlot Slot(int number)
            {
                var slot = SkillRuntimeSlots.Find(caster.skillLoadout.ActiveSkills, number);
                return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
            }
        }

        LocalStateSyncCastResult Publish(LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> anchor)
        {
            var stamp = anchor.Stamp;
            var result = session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 0), true);
            Assert.Null(session.LastCandidateFailure);
            return result;
        }
    }

    private const int FlightMask = 1 << 24;

    [Fact]
    public void Respawn_baseline_projects_the_new_pose_without_death_cues()
    {
        var loadout = new BattleLoadout(3006, 30060101, [30060201, 30060301, 30060401, 30060501], 1);
        using var world = BattleWorld.Build("respawn-authority", loadout: loadout);
        var services = world.Services;
        var actorId = Assert.Single(services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder());
        var frame = Assert.IsType<FrameTime>(services.Resolve<IFrameTime>());
        var projection = services.Resolve<IActorProjectionProducer>();
        var cues = services.Resolve<MobaPresentationCueSnapshotService>();
        var attack = new AttackInfo { AttackerActorId = actorId, TargetActorId = actorId, DamageType = DamageType.True };
        attack.BaseDamage.FixedBaseValue = Fixed64.FromInt32(100000);
        Assert.NotNull(services.Resolve<MobaCombatEffectService>().DealDamage(attack));
        frame.StepTo(new FrameIndex(frame.Frame.Value + 1), Delta);
        world.Tick(Delta);

        var dead = projection.ExtractFull(actorId);
        Assert.Equal(0f, dead.Hp);
        Assert.Contains(ReadBaseline(), entry => entry.TargetActorId == actorId && entry.TemplateId == 90036003);
        Assert.Contains(ReadBaseline(), entry => entry.TargetActorId == actorId && entry.TemplateId == 90036005);

        var spawn = new Vec3(dead.PosX + 4, dead.PosY, dead.PosZ);
        Assert.True(services.Resolve<MobaUnitLifecycleService>().TryRespawn(actorId, in spawn).Succeeded);
        var alive = projection.ExtractFull(actorId);
        Assert.True(alive.Hp > 0);
        Assert.Equal(spawn.X, alive.PosX);
        Assert.DoesNotContain(ReadBaseline(), entry => entry.TargetActorId == actorId &&
            entry.TemplateId is 90036003 or 90036005);

        MobaPresentationCueSnapshotEntry[] ReadBaseline()
        {
            Assert.True(cues.TryCaptureStateSyncBaseline(frame.Frame, out var snapshot));
            return MobaPresentationCueSnapshotCodec.Deserialize(snapshot.Payload);
        }
    }

    [Fact]
    public void Authority_cask_ignores_an_enemy_projectile_and_projects_damage_to_the_unit()
    {
        var loadout = new BattleLoadout(3005, 30050101, [30050201, 30050301, 30050401, 30050501], 4);
        using var world = BattleWorld.Build("cask-authority", loadout: loadout, includeOpponent: true);
        var services = world.Services;
        var actors = services.Resolve<MobaActorRegistry>();
        var caster = Assert.Single(actors.Entries, entry => entry.Value.team.Value == Team.Team1).Key;
        var target = Assert.Single(actors.Entries, entry => entry.Value.team.Value == Team.Team2).Key;
        var frame = Assert.IsType<FrameTime>(services.Resolve<IFrameTime>());
        var projection = services.Resolve<IActorProjectionProducer>();
        var aim = new Vec3(100, 0, 106);
        var missilePosition = new Vec3(100, 0, 107.5f);
        Step();
        var before = projection.ExtractFull(target);
        Assert.True(services.Resolve<MobaProjectileService>().Shoot(target, ProjectileEmitterType.Linear,
            32040101, 0.1f, 120, 4f, missilePosition, new Vec3(1, 0, 0)));
        Step();
        var missile = Assert.Single(actors.Entries, entry => entry.Value.hasEntityMainType &&
            entry.Value.entityMainType.Value == EntityMainType.Projectile);
        Assert.False(missile.Value.hasResourceContainer);

        var attack = new AttackInfo { AttackerActorId = caster, TargetActorId = missile.Key, DamageType = DamageType.True };
        attack.BaseDamage.FixedBaseValue = Fixed64.One;
        Assert.Null(services.Resolve<MobaCombatEffectService>().DealDamage(attack));
        var cast = services.Resolve<SkillCastCoordinator>().TryCastBySlot(caster, 4, aim, Vec3.Forward, target);
        Assert.True(cast.Success, cast.FailReason);

        for (var step = 0; step < 64; step++) Step();
        var after = projection.ExtractFull(target);
        Assert.True(after.Hp < before.Hp);
        Assert.True(after.PosZ > before.PosZ + 1f);
        Assert.True(actors.TryGet(missile.Key, out var survivingMissile));
        Assert.Same(missile.Value, survivingMissile);
        Assert.False(survivingMissile.hasResourceContainer);

        void Step()
        {
            frame.StepTo(new FrameIndex(frame.Frame.Value + 1), Delta);
            world.Tick(Delta);
        }
    }

    [Theory]
    [InlineData(2, true, 11)]
    [InlineData(2, true, 23)]
    [InlineData(1, true, 11)]
    [InlineData(2, false, 11)]
    public void Flight_reconciliation_uses_the_production_world(int anchorTick, bool authoritativeFire, int speed)
    {
        const int fireTick = 2, deliveryTick = 4;
        using var authority = new BattleWorld("flight-authority", flightSpeed: speed);
        var scope = authority.CreateScope();
        var worlds = new List<EntitasWorld>();
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta, () =>
            {
                var world = BattleWorld.Build($"flight-candidate-{worlds.Count}", flightSpeed: speed);
                worlds.Add(world);
                return world;
            }, projectileMask: FlightMask), projectileMask: FlightMask);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureFlight(scope, 1), 1, 0));
        var cut = default(LocalStateSyncBattleCastCut);
        var oracle = new Dictionary<int, LocalStateSyncFlightObservation?>();
        var input = new SkillInputEvent(FirstSlot, SkillInputPhase.Press, targetFrame: fireTick, inputSequence: 1);
        for (var tick = 1; tick <= deliveryTick; tick++)
        {
            authority.Step(authoritativeFire && tick == fireTick ? input : null);
            oracle[tick] = authority.ReadFlightObservation(scope.ActorId);
            Assert.True(session.Advance(tick, tick == fireTick ? input : null));
            Assert.True(session.HasPrediction, session.LastCandidateFailure?.ToString());
            if (tick == fireTick) Assert.NotNull(BattleWorld.FlightObservation(worlds[0], scope.ActorId).Id);
            if (tick == anchorTick) cut = authority.CaptureFlight(scope, 2);
        }

        var terminal = anchorTick >= fireTick ? 1L : 0L;
        var adoption = Deliver(session, cut, 2, terminal);
        Assert.True(adoption == LocalStateSyncCastResult.Published, session.LastCandidateFailure?.ToString() ?? adoption.ToString());
        Assert.Equal(terminal, session.TerminalThrough);
        Assert.Equal(1 - terminal, session.PendingCount);
        Assert.Equal(terminal == 0 ? new long?[] { 1 } : Array.Empty<long?>(),
            session.LastReplay.Where(step => step.Input.HasValue).Select(step => step.Input));
        Assert.Equal(Enumerable.Range(anchorTick + 1, deliveryTick - anchorTick), session.LastReplay.Select(step => step.Tick));
        foreach (var step in session.LastReplay)
            Assert.Equal(oracle[step.Tick], step.State.Flight);
        Assert.Equal(2, worlds.Count);
        Assert.Equal(authority.FlightObservation(scope.ActorId), BattleWorld.FlightObservation(worlds[1], scope.ActorId));
        Assert.Equal(LocalStateSyncCastResult.Ignored, Deliver(session, cut, 2, terminal));
        var exits = 0;
        var wasFlying = authoritativeFire;
        for (var tick = deliveryTick + 1; tick <= 16; tick++)
        {
            authority.Step();
            Assert.True(session.Advance(tick, null));
            Assert.True(session.HasPrediction, session.LastCandidateFailure?.ToString());
            var actual = BattleWorld.FlightObservation(worlds[1], scope.ActorId);
            Assert.Equal(authority.FlightObservation(scope.ActorId), actual);
            if (wasFlying && !actual.Id.HasValue) exits++;
            wasFlying = actual.Id.HasValue;
        }
        Assert.Equal(authoritativeFire ? 1 : 0, exits);
        Assert.Equal(2, worlds.Count);
        Assert.Equal(0, BattleWorld.FlightObservation(worlds[1], scope.ActorId).Retains);

        if (!authoritativeFire)
        {
            const int nextFireTick = 17;
            var nextInput = new SkillInputEvent(FirstSlot, SkillInputPhase.Press, targetFrame: nextFireTick, inputSequence: 2);
            authority.Step(nextInput);
            Assert.True(session.Advance(nextFireTick, nextInput));
            Assert.True(session.HasPrediction, session.LastCandidateFailure?.ToString());
            var nextFlight = authority.FlightObservation(scope.ActorId);
            Assert.NotNull(nextFlight.Id);
            Assert.Equal(nextFlight, BattleWorld.FlightObservation(worlds[1], scope.ActorId));
            Assert.Equal(LocalStateSyncCastResult.Ignored, Deliver(session, cut, 2, terminal));
            Assert.Equal(nextFlight, BattleWorld.FlightObservation(worlds[1], scope.ActorId));
            Assert.Equal(2, worlds.Count);
        }
    }

    [Theory]
    [InlineData("success")]
    [InlineData("missing-flight-row")]
    [InlineData("missing-proof")]
    [InlineData("missing-history")]
    [InlineData("failed-replay")]
    public void Fixed_roster_and_one_flight_restore_together_and_publish_only_at_the_prediction_head(string mode)
    {
        const int speed = 11;
        using var authority = BattleWorld.Build("combined-authority", flightSpeed: speed, includeOpponent: true);
        var services = authority.Services;
        var registry = services.Resolve<MobaActorRegistry>();
        var roles = registry.CopyActorIdsInOrder().ToArray();
        var ownerId = roles[0];
        Assert.True(registry.TryGet(ownerId, out var owner));
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, ownerId,
            registry.GetEntityVersion(ownerId));
        var revision = 0L;
        var failTick = 0;
        var candidates = new List<TrackedWorld>();
        var worlds = new List<EntitasWorld>();
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () =>
            {
                var tracked = new TrackedWorld(new LocalStateSyncBattleCastWorld(in scope, Delta, () =>
                {
                    var world = BattleWorld.Build($"combined-candidate-{worlds.Count}", flightSpeed: speed, includeOpponent: true);
                    worlds.Add(world);
                    return world;
                }, projectileMask: FlightMask), failTick, null, ownerId);
                candidates.Add(tracked);
                return tracked;
            }, projectileMask: FlightMask);

        Step(1);
        var initial = Capture(1);
        Assert.Equal(LocalStateSyncCastResult.Published, Commit(initial, 0));
        var fire = new SkillInputEvent(FirstSlot, SkillInputPhase.Press, targetFrame: 11, inputSequence: 1);
        for (var tick = 2; tick <= 12; tick++)
        {
            Step(tick, tick == 11 ? fire : null);
            Assert.True(session.Advance(tick, tick == 2 ? new SkillInputEvent(FirstSlot, SkillInputPhase.Press,
                targetFrame: 2, inputSequence: 1) : null));
        }
        var anchor = Capture(12);
        Assert.NotNull(anchor.Roster.Flight.ActorId);
        var pending = new SkillInputEvent(SecondSlot, SkillInputPhase.Press, targetFrame: 13, inputSequence: 2);
        var head = mode == "missing-history" ? 45 : 14;
        for (var tick = 13; tick <= head; tick++)
        {
            Step(tick, tick == 13 ? pending : null);
            Assert.True(session.Advance(tick, tick == 13 ? pending : null));
        }
        var previous = session.PublishedWorld;
        failTick = mode == "failed-replay" ? 14 : 0;
        var result = Commit(anchor, mode == "missing-proof" ? null : 1, mode == "missing-flight-row");
        if (mode != "success")
        {
            Assert.Equal(mode == "failed-replay" ? LocalStateSyncCastResult.CandidateFailed : LocalStateSyncCastResult.AuthorityOnly, result);
            Assert.Same(previous, session.PublishedWorld);
            Assert.Equal(12, session.AuthorityTick);
            var validProof = mode is "failed-replay" or "missing-history";
            Assert.Equal(validProof ? 1 : 0, session.TerminalThrough);
            Assert.Equal(validProof ? 1 : 2, session.PendingCount);
            Assert.Empty(session.LastReplay);
            if (failTick != 0) Assert.True(candidates[^1].Disposed);
            else Assert.Single(candidates);
            failTick = 0;
            anchor = (new LocalStateSyncCastStamp(in scope, 12, ++revision), anchor.Rows, anchor.Roster, anchor.Economy);
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Commit(anchor, 0));
            var newCommit = Capture(head);
            Assert.Equal(LocalStateSyncCastResult.Published, Commit(newCommit, 2));
        }
        else
        {
            Assert.True(result == LocalStateSyncCastResult.Published, session.LastCandidateFailure?.ToString() ?? result.ToString());
            Assert.Equal(new (int, long?)[] { (13, 2), (14, null) }, session.LastReplay.Select(step => (step.Tick, step.Input)));
        }

        Assert.NotSame(previous, session.PublishedWorld);
        Assert.Equal(head, session.Observation.Tick);
        AssertWorldMatches(worlds[^1]);
        var published = session.PublishedWorld;
        for (var tick = head + 1; tick <= head + 7; tick++)
        {
            Step(tick);
            Assert.True(session.Advance(tick, null));
            Assert.Same(published, session.PublishedWorld);
            AssertWorldMatches(worlds[^1]);
        }

        void Step(int tick, SkillInputEvent? input = null)
        {
            ((FrameTime)services.Resolve<IFrameTime>()).StepTo(new FrameIndex(tick), Delta);
            if (input is { } press) Assert.True(services.Resolve<SkillCastCoordinator>().TryHandleInputResult(ownerId, in press).Success);
            authority.Tick(Delta);
        }

        (LocalStateSyncCastStamp Stamp, GatewayStateSyncActorSnapshot[] Rows, LocalStateSyncBattleRosterCut Roster,
            LocalStateSyncCastEconomy Economy) Capture(int tick)
        {
            var rows = registry.CopyActorIdsInOrder().Select(id =>
            {
                Assert.True(registry.TryGet(id, out var actor));
                var pose = actor.transform.Value;
                var yaw = (float)Math.Atan2(pose.Forward.X, pose.Forward.Z);
                if (actor.isFlyingProjectileTag)
                    return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z, yaw, 0, 0,
                        0, 0, (int)actor.team.Value, (int)SpawnEntityKind.Projectile, 982103, ownerId);
                var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
                return new GatewayStateSyncActorSnapshot(id, pose.Position.X, pose.Position.Y, pose.Position.Z, yaw, 0, 0,
                    hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, 3003, id == ownerId ? 1 : 2);
            }).ToArray();
            var stamp = new LocalStateSyncCastStamp(in scope, tick, ++revision);
            var roster = LocalStateSyncBattleRosterCut.CaptureWithFlight(authority, in stamp, rows, FlightMask);
            return (stamp, rows, roster, new LocalStateSyncCastEconomy(owner.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
                Slot(FirstSlot), Slot(SecondSlot)));

            LocalStateSyncCastSlot Slot(int number)
            {
                var slot = SkillRuntimeSlots.Find(owner.skillLoadout.ActiveSkills, number);
                return new LocalStateSyncCastSlot(number, slot.SkillId, slot.Level, slot.CooldownEndTimeMs, slot.CooldownDurationMs);
            }
        }

        LocalStateSyncCastResult Commit((LocalStateSyncCastStamp Stamp, GatewayStateSyncActorSnapshot[] Rows,
            LocalStateSyncBattleRosterCut Roster, LocalStateSyncCastEconomy Economy) packet, long? through, bool omitFlight = false)
        {
            var (stamp, rows, roster, economy) = packet;
            var row = rows[0];
            var state = new MobaActorStateImport(row.ActorId, row.X, row.Y, row.Z, row.Rotation, row.Hp, row.HpMax,
                row.TeamId, row.Kind, row.Code, row.OwnerNetId);
            var coverage = LocalStateSyncBattleCastCoverage.ForRoster(roster);
            var delivery = coverage.ResolveDelivery(in stamp, in state, in economy, false, FlightMask, null,
                omitFlight ? rows.Where(member => member.Kind == 1).ToArray() : rows);
            var cut = delivery.Cut;
            var anchor = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
                in stamp, cut, cut.Observe());
            return session.Adopt(in anchor, delivery.Covered && through.HasValue ? new LocalStateSyncCastTerminalProof(in stamp, through.Value) : null,
                delivery.RetainPrevious);
        }

        void AssertWorldMatches(EntitasWorld world)
        {
            var replica = world.Services.Resolve<MobaActorRegistry>();
            Assert.Equal(registry.CopyActorIdsInOrder(), replica.CopyActorIdsInOrder());
            foreach (var id in registry.CopyActorIdsInOrder())
            {
                Assert.True(registry.TryGet(id, out var expected));
                Assert.True(replica.TryGet(id, out var actual));
                Assert.Equal(expected.transform.Value, actual.transform.Value);
                Assert.Equal(expected.collisionId.Value, actual.collisionId.Value);
                Assert.True(replica.MatchesEntityVersion(id, registry.GetEntityVersion(id)));
            }
            Assert.Equal(BattleWorld.FlightObservation(authority, ownerId, roles.Length), BattleWorld.FlightObservation(world, ownerId, roles.Length));
        }
    }

    [Theory]
    [InlineData(213, 462, 477, 5, 1, new int[] { 459, 464, 469, 472, 473, 474, 475, 476, 477, 478 }, new int[] { 478 }, true)]
    [InlineData(218, 467, 486, 7, 1, new int[] { 469, 472, 473, 474, 475, 476, 477, 478, 480, 481, 482, 483, 484, 485, 486, 487 }, new int[] { 478, 487 }, true)]
    [InlineData(242, 491, 506, 28, -1, new int[] { 492, 497, 499, 500, 501, 502, 503, 504, 505, 506 }, new int[] { 492 }, true)]
    [InlineData(195, 450, 460, 4, 1, new int[] { 442, 447, 452, 456, 457, 458, 459, 460, 461 }, new int[] { 461 }, false)]
    [InlineData(205, 460, 474, 12, 1, new int[] { 461, 466, 469, 470, 471, 472, 473, 474, 475 }, new int[] { 461, 475 }, true)]
    [InlineData(234, 489, 503, 34, -1, new int[] { 490, 491, 496, 497, 498, 499, 500, 501, 502, 503, 504 }, new int[] { 504 }, true)]
    [InlineData(241, 496, 513, 37, -1, new int[] { 497, 498, 499, 500, 501, 502, 503, 504, 506, 507, 508, 509, 510, 511, 512, 513, 514 }, new int[] { 504, 514 }, true)]
    public void Paused_hold_recovery_projection_preserves_live_ledger_and_compares_every_replay_tick(
        int revision, int baseline, int head, long through, float direction, int[] original, int[] paused, bool canPublish)
    {
        using var authority = new BattleWorld("paused-hold-authority", movement: true);
        var scope = authority.CreateScope();
        using var live = CreateSession("live");
        using var projection = CreateSession("projection");
        var offset = Math.Min(baseline, original[0]) - 2;
        var commands = original.Select((tick, index) => new LocalStateSyncTickCommand(
            tick - offset, through + index + 1, scope.EntityVersion, direction, 0f)).ToArray();
        authority.Step(moveX: direction);
        var initial = authority.CaptureSettledRoster(scope, 1);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(live, initial, 1, through));
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(projection, initial, 1, through));
        var anchor = default(LocalStateSyncBattleCastCut);
        var oracle = new Dictionary<int, LocalStateSyncBattleCastObservation>();
        for (var tick = 2; tick <= head - offset; tick++)
        {
            var index = Array.IndexOf(original, tick + offset);
            var held = paused.Contains(tick + offset);
            if (held) Assert.True(live.RecordAuthorityInputs(in scope, tick, [commands[index]]));
            Assert.True(live.AdvanceBatch(in scope, tick, index < 0 || held ? [] : [commands[index]]));
            authority.Step(moveX: index < 0 ? null : direction);
            oracle[tick] = authority.CaptureObservation();
            if (tick + offset == baseline) anchor = authority.CaptureSettledRoster(scope, revision);
        }
        var future = original[^1] == head + 1;
        if (future) Assert.True(live.RecordAuthorityInputs(in scope, commands[^1].Tick, [commands[^1]]));
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(live, anchor, revision, through));
        Assert.Equal(LocalStateSyncCastRecoveryFailure.InputBarrier, live.LastRecoveryFailure);
        Assert.True(live.HasInputBarrier);
        Assert.False(live.HasPrediction);
        Assert.True(CanProjectPausedHolds(scope, anchor, revision, through, head - offset, commands));
        for (var tick = 2; tick <= head - offset; tick++)
        {
            var index = Array.IndexOf(original, tick + offset);
            Assert.True(projection.AdvanceBatch(in scope, tick, index < 0 ? [] : [commands[index]]));
        }
        var result = Deliver(projection, anchor, revision, through);
        Assert.Equal(head - offset, projection.ClockTick);
        Assert.Equal(live.ClockTick, projection.ClockTick);
        Assert.Equal(through, projection.TerminalThrough);
        Assert.Equal(commands.Length - (future ? 1 : 0), projection.PendingCount);
        Assert.Equal(through, live.TerminalThrough);
        Assert.Equal(commands.Length, live.PendingCount);
        Assert.Equal(commands[^1].Sequence, live.LastInputSequence);
        if (canPublish)
        {
            Assert.Equal(LocalStateSyncCastResult.Published, result);
            Assert.Equal(Enumerable.Range(baseline + 1, head - baseline), projection.LastReplay.Select(step => step.Tick + offset));
            Assert.Equal(commands.Where(command => command.Tick <= head - offset), projection.LastReplay.SelectMany(step => step.Commands));
            foreach (var step in projection.LastReplay)
            {
                Assert.Null(step.Rejection);
                Assert.Equal(oracle[step.Tick], step.State);
                foreach (var command in step.Commands) Assert.Equal(Math.Max(command.Tick, anchor.Tick + 1), step.Tick);
            }
            Assert.Equal(authority.CaptureObservation(), projection.Observation);
        }
        else
        {
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, result);
            Assert.Equal(LocalStateSyncCastRecoveryFailure.PendingInputBeforeBaseline, projection.LastRecoveryFailure);
            Assert.False(projection.HasPrediction);
            Assert.Empty(projection.LastReplay);
        }

        if (future)
        {
            authority.Step(moveX: direction);
            Assert.True(live.Advance(commands[^1].Tick, null));
            Assert.True(projection.AdvanceBatch(in scope, commands[^1].Tick, [commands[^1]]));
            if (canPublish) Assert.Equal(authority.CaptureObservation(), projection.Observation);
        }
        var position = authority.CaptureObservation().Position;
        authority.Step(moveX: 0f);
        var stop = commands[^1].Sequence + 1;
        Assert.True(live.AdvanceMovement(authority.Tick, stop, 0f, 0f));
        Assert.True(projection.AdvanceMovement(authority.Tick, stop, 0f, 0f));
        Assert.Equal(position, authority.CaptureObservation().Position);
        if (canPublish) Assert.Equal(authority.CaptureObservation(), projection.Observation);
        var stopped = authority.CaptureSettledRoster(scope, revision + 1);
        foreach (var session in new[] { live, projection })
        {
            Assert.Equal(commands.Length + 1, session.PendingCount);
            Assert.Equal(through, session.TerminalThrough);
            Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, stopped, revision + 1, stop));
            Assert.Equal(stop, session.TerminalThrough);
            Assert.Equal(0, session.PendingCount);
            Assert.False(session.HasInputBarrier);
            Assert.Equal(authority.CaptureObservation(), session.Observation);
        }

        LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> CreateSession(string name) =>
            new(in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta,
                () => BattleWorld.Build($"paused-hold-{name}", movement: true), observeCastProgress: true), movementEnabled: true);
    }

    [Theory]
    [InlineData(0f, false)]
    [InlineData(-1f, false)]
    [InlineData(0f, true)]
    [InlineData(-1f, true)]
    public void Paused_hold_recovery_chain_replans_after_partial_proofs_and_yields_to_new_intent(float nextDirection, bool inSession)
    {
        using var authority = new BattleWorld("hold-chain-authority", movement: true);
        var scope = authority.CreateScope();
        using var live = CreateSession("live");
        const int offset = 457;
        const long initialThrough = 5;
        int[] original = [459, 464, 469, 472, 473, 474, 475, 476, 477, 478, 480, 481, 482, 483, 484, 485, 486, 487, 488];
        var ledger = new List<LocalStateSyncTickCommand>();
        var oracle = new Dictionary<int, LocalStateSyncBattleCastObservation>();
        var anchors = new Dictionary<int, LocalStateSyncBattleCastCut>();
        authority.Step(moveX: 1f);
        var initial = authority.CaptureSettledRoster(scope, 1);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(live, initial, 1, initialThrough));

        AdvanceTo(477);
        AssertProjection(213, 5, [6, 7, 8, 9, 10, 11, 12, 13, 14]);
        AdvanceTo(486);
        AssertProjection(218, 7, [8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22]);
        AssertProjection(219, 15, [16, 17, 18, 19, 20, 21, 22]);
        AdvanceTo(488);
        AssertProjection(220, 22, null);

        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(live, anchors[221], 221, 23));
        Assert.False(live.HasInputBarrier);
        Assert.Equal(1, live.PendingCount);
        Assert.Equal(23L, live.TerminalThrough);
        var resumed = Assert.Single(live.LastReplay);
        Assert.Null(resumed.Rejection);
        Assert.Equal(ledger[^1], Assert.Single(resumed.Commands));
        Assert.Equal(oracle[488], resumed.State);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(live, anchors[222], 222, 24));
        Assert.Empty(live.LastReplay);
        Assert.Equal(0, live.PendingCount);
        Assert.Equal(24L, live.TerminalThrough);
        Assert.Equal(authority.CaptureObservation(), live.Observation);

        void AdvanceTo(int head)
        {
            while (live.ClockTick + offset < head)
            {
                var tick = live.ClockTick + 1;
                var source = tick + offset;
                var index = Array.IndexOf(original, source);
                var paused = source is 478 or 487;
                if (index >= 0 && !paused) ledger.Add(Command(index));
                Assert.True(live.AdvanceBatch(in scope, tick, index < 0 || paused ? [] : [ledger[^1]]));
                authority.Step(moveX: index < 0 ? null : source == 488 ? nextDirection : 1f);
                oracle[source] = authority.CaptureObservation();
                if (inSession && source >= 478)
                {
                    Assert.Equal(source < 488, live.HasPrediction);
                    if (live.HasPrediction) Assert.Equal(oracle[source], live.Observation);
                }
                var revision = source switch { 462 => 213, 467 => 218, 478 => 219, 486 => 220, 487 => 221, 488 => 222, _ => 0 };
                if (revision != 0) anchors.Add(revision, authority.CaptureSettledRoster(scope, revision));
            }
            if (head is 477 or 486)
            {
                var command = Command(Array.IndexOf(original, head + 1));
                ledger.Add(command);
                Assert.True(live.RecordAuthorityInputs(in scope, command.Tick, [command]));
            }
        }

        LocalStateSyncTickCommand Command(int index) => new(original[index] - offset, initialThrough + index + 1,
            scope.EntityVersion, original[index] == 488 ? nextDirection : 1f, 0f);

        void AssertProjection(int revision, long through, long[]? expected)
        {
            var cut = anchors[revision];
            var head = live.ClockTick;
            var published = inSession && expected != null;
            Assert.Equal(published ? LocalStateSyncCastResult.Published : LocalStateSyncCastResult.AuthorityOnly,
                Deliver(live, cut, revision, through));
            Assert.Equal(published ? LocalStateSyncCastRecoveryFailure.None : LocalStateSyncCastRecoveryFailure.InputBarrier,
                live.LastRecoveryFailure);
            Assert.Equal(published, live.HasPrediction);
            if (!published) Assert.Empty(live.LastReplay);
            var pending = ledger.Where(command => command.Sequence > live.TerminalThrough).ToArray();
            Assert.Equal(through, live.TerminalThrough);
            Assert.Equal(pending.Length, live.PendingCount);
            Assert.Equal(ledger[^1].Sequence, live.LastInputSequence);
            Assert.Equal(head, live.ClockTick);
            var allowed = CanProjectPausedHolds(scope, cut, revision, through, head, pending);
            Assert.Equal(expected != null, allowed);
            if (!allowed) return;
            if (inSession)
            {
                Assert.True(live.HasInputBarrier);
                Assert.Equal(expected!, live.LastReplay.SelectMany(step => step.Commands).Select(command => command.Sequence));
                Assert.Equal(pending.Where(command => command.Tick <= head), live.LastReplay.SelectMany(step => step.Commands));
                Assert.Equal(Enumerable.Range(cut.Tick + 1, head - cut.Tick), live.LastReplay.Select(step => step.Tick));
                foreach (var step in live.LastReplay)
                {
                    Assert.Null(step.Rejection);
                    Assert.Equal(oracle[step.Tick + offset], step.State);
                }
                Assert.Equal(oracle[head + offset], live.Observation);
                return;
            }

            using var candidate = CreateSession("projection");
            var stamp = new LocalStateSyncCastStamp(in scope, initial.Tick, 1);
            var seed = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
                in stamp, initial, initial.Observe());
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, candidate.Adopt(in seed,
                new LocalStateSyncCastTerminalProof(in stamp, initialThrough), allowPrediction: false));
            foreach (var tick in Enumerable.Range(initial.Tick + 1, head - initial.Tick))
            {
                var batch = ledger.Where(command => command.Tick == tick).ToArray();
                Assert.True(candidate.AdvanceBatch(in scope, tick, batch));
            }
            Assert.False(candidate.HasPrediction);
            Assert.Equal(LocalStateSyncCastResult.Published, Deliver(candidate, cut, revision, through));
            Assert.Equal(expected!, candidate.LastReplay.SelectMany(step => step.Commands).Select(command => command.Sequence));
            Assert.Equal(pending.Where(command => command.Tick <= head), candidate.LastReplay.SelectMany(step => step.Commands));
            Assert.Equal(Enumerable.Range(cut.Tick + 1, head - cut.Tick), candidate.LastReplay.Select(step => step.Tick));
            foreach (var step in candidate.LastReplay)
            {
                Assert.Null(step.Rejection);
                Assert.Equal(oracle[step.Tick + offset], step.State);
            }
            Assert.Equal(oracle[head + offset], candidate.Observation);
            Assert.Equal(through, candidate.TerminalThrough);
            Assert.Equal(head + 1, pending[^1].Tick);
            Assert.Equal(live.PendingCount - 1, candidate.PendingCount);
            Assert.Equal(live.LastInputSequence - 1, candidate.LastInputSequence);
            Assert.True(live.HasInputBarrier);
            Assert.Equal(through, live.TerminalThrough);
        }

        LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> CreateSession(string name) =>
            new(in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta,
                () => BattleWorld.Build($"hold-chain-{name}", movement: true), observeCastProgress: true), movementEnabled: true,
                experimentPausedHolds: inSession);
    }

    [Theory]
    [InlineData("enabled")]
    [InlineData("disabled")]
    [InlineData("revision")]
    [InlineData("generation")]
    [InlineData("detached")]
    [InlineData("missing")]
    [InlineData("mask")]
    public void Paused_hold_session_requires_matching_empty_network_flight(string scenario)
    {
        using var source = Build("hold-network-authority");
        var services = source.Services;
        var registry = services.Resolve<MobaActorRegistry>();
        var owner = Assert.Single(registry.CopyActorIdsInOrder());
        Assert.True(registry.TryGet(owner, out var actor));
        var scope = new LocalStateSyncCastScope(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(), 1, owner, 1);
        var settings = services.Resolve<LocalStateSyncSkillRecoverySettings>();
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta, () => Build("hold-network-candidate"),
                projectileMask: settings.Mask), movementEnabled: true, projectileMask: scenario == "mask" ? 0 : settings.Mask,
            experimentPausedHolds: scenario != "disabled");
        Step(1);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, Capture(1, 1, 0), 1, 0));
        Step(2);
        Assert.True(session.AdvanceMovement(2, 1, 1f, 0f));
        Assert.True(session.RecordAuthorityInputs(in scope, 3, [new(3, 2, scope.EntityVersion, 1f, 0f)]));
        var cut = Capture(2, scenario == "revision" ? 3 : 2, 1);
        Assert.NotNull(cut.Projectile);
        Assert.Same(cut.Roster.Flight, cut.Projectile);
        Assert.Null(cut.Projectile.ActorId);
        Assert.Null(cut.Projectile.Hit);
        if (scenario is "detached" or "missing")
            cut = new LocalStateSyncBattleCastCut(2, cut.Actor, cut.Economy,
                projectile: scenario == "missing" ? null : Capture(2, 2, 1).Projectile, roster: cut.Roster);
        var result = Deliver(session, cut, 2, 1);
        Assert.True(session.HasInputBarrier);
        Assert.Equal(1, session.TerminalThrough);
        Assert.Equal(1, session.PendingCount);
        Assert.Empty(session.LastReplay);
        if (scenario != "enabled")
        {
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, result);
            Assert.Equal(LocalStateSyncCastRecoveryFailure.InputBarrier, session.LastRecoveryFailure);
            Assert.Equal(0, session.PausedHoldPublications);
            Assert.False(session.HasPrediction);
            return;
        }
        Assert.Equal(LocalStateSyncCastResult.Published, result);
        Assert.Equal(1, session.PausedHoldPublications);
        Assert.True(session.Advance(3, null));
        Assert.True(session.HasPrediction);
        Step(3);
        var confirmed = Capture(3, 3, 2);
        var pose = actor.transform.Value;
        Assert.Equal(new LocalStateSyncBattleCastObservation(3, confirmed.Economy, pose.Position, rotation: pose.Rotation),
            session.Observation);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, confirmed, 3, 2));
        Assert.False(session.HasInputBarrier);
        Assert.Equal(2, session.TerminalThrough);
        Assert.Equal(0, session.PendingCount);

        static EntitasWorld Build(string id) => BattleWorld.Build(id, false, out _, movement: true,
            executionRecipe: 4, recoveryVersion: 4);

        void Step(int tick)
        {
            ((FrameTime)services.Resolve<IFrameTime>()).StepTo(new FrameIndex(tick), Delta);
            var intent = MobaActorIntent.MoveDirection(1f, 0f);
            Assert.True(MobaMoveInputCommandHandler.TryApplyDirection(actor, owner, services.Resolve<SkillCastCoordinator>(), in intent));
            source.Tick(Delta);
        }

        LocalStateSyncBattleCastCut Capture(int tick, long revision, long through)
        {
            var origin = scenario == "generation" && tick == 2
                ? new LocalStateSyncCastScope(1, AuthorityWorldId, scope.Stream, Guid.NewGuid(), 1, owner, 1) : scope;
            var stamp = new LocalStateSyncCastStamp(in origin, tick, revision);
            var pose = actor.transform.Value;
            var hp = actor.resourceContainer.Value.Map[ResourceType.Hp];
            var velocity = actor.motion.State.Velocity;
            GatewayStateSyncActorSnapshot Row(int code, int player) => new(owner, pose.Position.X, pose.Position.Y,
                pose.Position.Z, (float)Math.Atan2(pose.Forward.X, pose.Forward.Z), velocity.X, velocity.Z,
                hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)actor.team.Value, 1, code, player);
            var roster = LocalStateSyncBattleRosterCut.CaptureFiniteExecution(source, in stamp,
                [Row(actor.skillLoadout.HeroId, 1)], settings.Mask, localMovement: true);
            var envelope = new GatewayStateSyncSkillRecovery(origin.InputGeneration, origin.PlayerId, origin.WorldId,
                origin.Stream, revision, 0, tick, through, owner, origin.EntityVersion, roster.WriteCharacterNetwork(settings.Fingerprint, 4));
            var raw = new GatewayStateSyncSnapshot(origin.WorldId, tick, 0, true, [Row(actor.modelId.Value, 0)], schemaVersion: 1,
                usesFixedBaseline: true, stateStreamGeneration: origin.Stream, snapshotId: revision,
                playerSkillBaseline: MobaStateSyncPlayerBaselineCapture.Capture(services, 1, 1, []), skillRecovery: envelope);
            var committed = new MobaAuthoritativeSnapshotState().Apply(in raw);
            var decoded = LocalStateSyncBattleRosterCut.ReadCommittedNetwork(in raw, in committed, in origin,
                services.Resolve<MobaConfigDatabase>(), settings.Fingerprint, settings.Mask, FirstSlot, SecondSlot, requireMovement: true);
            Assert.Equal(through, decoded.Terminal.Through);
            return decoded.Cut;
        }
    }

    [Theory]
    [InlineData("failure")]
    [InlineData("occupied")]
    [InlineData("opposite")]
    [InlineData("first")]
    [InlineData("overtaken")]
    public void Paused_hold_session_experiment_keeps_barriers_on_failure_or_conflict(string scenario)
    {
        using var authority = new BattleWorld("hold-session-guard", movement: true);
        var scope = authority.CreateScope();
        var builds = 0;
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => ++builds == 2 && scenario == "failure" ? throw new InvalidOperationException("candidate") :
                new LocalStateSyncBattleCastWorld(in scope, Delta, () => BattleWorld.Build("hold-session", movement: true),
                    observeCastProgress: true), movementEnabled: true, experimentPausedHolds: true);
        authority.Step(moveX: 1f);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettledRoster(scope, 1), 1, 0));
        authority.Step(moveX: scenario == "opposite" ? -1f : 1f);
        if (scenario == "first") Assert.True(session.Advance(2, null));
        else Assert.True(session.AdvanceMovement(2, 1, 1f, 0f));
        var through = session.LastInputSequence;
        Assert.True(session.RecordAuthorityInputs(in scope, 3, [new(3, through + 1, scope.EntityVersion, 1f, 0f)]));
        if (scenario == "overtaken") authority.Step();
        var cut = authority.CaptureSettledRoster(scope, 2);
        var result = Deliver(session, cut, 2, through);
        Assert.Equal(2L, session.PausedHoldRevision);
        Assert.Equal(scenario switch
        {
            "first" => "NotRetained", "opposite" => "AuthorityDirection", "overtaken" => "OvertakenPause", _ => "Admitted"
        }, session.PausedHoldDecision);
        Assert.Equal(scenario is "failure" or "occupied" ? 0L : through + 1, session.PausedHoldSequence);
        if (scenario == "failure")
        {
            Assert.Equal(LocalStateSyncCastResult.CandidateFailed, result);
            Assert.Equal(LocalStateSyncCastRecoveryFailure.CandidateCreation, session.LastRecoveryFailure);
            Assert.False(session.HasPrediction);
            Assert.True(session.Advance(3, null));
            Assert.False(session.HasPrediction);
            Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettledRoster(scope, 3), 3, through));
            Assert.Equal(through + 1, Assert.Single(Assert.Single(session.LastReplay).Commands).Sequence);
            authority.Step(moveX: 1f);
            Assert.Equal(authority.CaptureObservation(), session.Observation);
        }
        else if (scenario == "occupied")
        {
            Assert.Equal(LocalStateSyncCastResult.Published, result);
            Assert.True(session.AdvanceMovement(3, through + 2, 1f, 0f));
            Assert.False(session.HasPrediction);
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(session, authority.CaptureSettledRoster(scope, 3), 3, through));
            Assert.Equal("TickOrder", session.PausedHoldDecision);
            Assert.Equal(through + 2, session.PausedHoldSequence);
            Assert.Equal(LocalStateSyncCastRecoveryFailure.InputBarrier, session.LastRecoveryFailure);
        }
        else
        {
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, result);
            Assert.Equal(LocalStateSyncCastRecoveryFailure.InputBarrier, session.LastRecoveryFailure);
            Assert.False(session.HasPrediction);
            Assert.Equal(1, builds);
        }
        Assert.True(session.HasInputBarrier);
        Assert.Equal(through, session.TerminalThrough);
        Assert.Equal(scenario == "occupied" ? 2 : 1, session.PendingCount);
        Assert.Equal(through + session.PendingCount, session.LastInputSequence);
    }

    [Theory]
    [InlineData("deferred", 1)]
    [InlineData("superseded", 1)]
    [InlineData("repeat", 1)]
    [InlineData("fail-twice", 1)]
    [InlineData("limit", 32)]
    [InlineData("overflow", 33)]
    public void Paused_hold_session_preserves_proof_across_deferred_retries_and_history_limits(string scenario, int length)
    {
        using var authority = new BattleWorld("hold-boundary-authority", movement: true);
        var scope = authority.CreateScope();
        var builds = 0;
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => ++builds is 2 or 3 && scenario == "fail-twice" ? throw new InvalidOperationException("candidate") :
                new LocalStateSyncBattleCastWorld(in scope, Delta, () => BattleWorld.Build("hold-boundary", movement: true),
                    observeCastProgress: true), movementEnabled: true, experimentPausedHolds: true);
        authority.Step(moveX: 1f);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettledRoster(scope, 1), 1, 0));
        authority.Step(moveX: 1f);
        Assert.True(session.AdvanceMovement(2, 1, 1f, 0f));
        Assert.True(session.RecordAuthorityInputs(in scope, 3, [new(3, 2, scope.EntityVersion, 1f, 0f)]));
        if (scenario == "repeat")
            Assert.True(session.RecordAuthorityInputs(in scope, 3, [new(3, 3, scope.EntityVersion, 1f, 0f)]));
        for (var tick = 3; tick <= length + 2; tick++) Assert.True(session.Advance(tick, null));
        var last = session.LastInputSequence;
        var result = Defer(2);
        Assert.Equal(scenario == "repeat" ? "NotRetained" : "Admitted", session.PausedHoldDecision);
        if (scenario == "repeat")
        {
            Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, result);
            Assert.Equal(LocalStateSyncCastRecoveryFailure.InputBarrier, session.LastRecoveryFailure);
            Assert.Null(session.DeferredRevision);
            Assert.Equal(3L, last);
        }
        else
        {
            Assert.Equal(LocalStateSyncCastResult.Deferred, result);
            Assert.False(session.HasPrediction);
            Assert.Equal(1, builds);
            var revision = 2L;
            if (scenario == "superseded")
            {
                Assert.Equal(LocalStateSyncCastResult.Deferred, Defer(++revision));
                Assert.Equal(LocalStateSyncCastResult.Ignored, session.RestoreDeferred(2));
                Assert.Equal(revision, session.DeferredRevision);
            }
            if (scenario == "fail-twice")
            {
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    Assert.Equal(LocalStateSyncCastResult.CandidateFailed, session.RestoreDeferred(revision));
                    Assert.Equal(LocalStateSyncCastRecoveryFailure.CandidateCreation, session.LastRecoveryFailure);
                    Assert.Equal(LocalStateSyncCastResult.Ignored, session.RestoreDeferred(revision));
                    Assert.False(session.HasPrediction);
                    Assert.Empty(session.LastReplay);
                    Assert.Equal(1, session.PendingCount);
                    Assert.Equal(1L, session.TerminalThrough);
                    Assert.Equal(LocalStateSyncCastResult.Deferred, Defer(++revision));
                }
            }
            result = session.RestoreDeferred(revision);
            Assert.Equal(LocalStateSyncCastResult.Ignored, session.RestoreDeferred(revision));
            if (scenario == "overflow")
            {
                Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, result);
                Assert.Equal(LocalStateSyncCastRecoveryFailure.HistoryWindow, session.LastRecoveryFailure);
                Assert.Equal(1, builds);
            }
            else
            {
                Assert.Equal(LocalStateSyncCastResult.Published, result);
                Assert.Equal(length, session.LastReplay.Count);
                Assert.Equal(2L, Assert.Single(session.LastReplay.SelectMany(step => step.Commands)).Sequence);
                Assert.Equal(3, Assert.Single(session.LastReplay[0].Commands).Tick);
            }
        }
        Assert.True(session.HasInputBarrier);
        Assert.Equal(1L, session.TerminalThrough);
        Assert.Equal(last - 1, session.PendingCount);
        Assert.Equal(last, session.LastInputSequence);
        for (var tick = 3; tick <= length + 2; tick++) authority.Step(moveX: tick == 3 ? 1f : null);
        if (session.HasPrediction) Assert.Equal(authority.CaptureObservation(), session.Observation);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettledRoster(scope, 5), 5, last));
        Assert.Null(session.PausedHoldDecision);
        Assert.Equal(0L, session.PausedHoldSequence);
        Assert.Equal(last, session.TerminalThrough);
        Assert.Equal(0, session.PendingCount);
        Assert.False(session.HasInputBarrier);
        Assert.Equal(authority.CaptureObservation(), session.Observation);

        LocalStateSyncCastResult Defer(long revision)
        {
            var cut = authority.CaptureSettledRoster(scope, revision);
            var stamp = new LocalStateSyncCastStamp(in scope, cut.Tick, revision);
            var anchor = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
                in stamp, cut, cut.Observe());
            return session.Adopt(in anchor, new LocalStateSyncCastTerminalProof(in stamp, 1), deferCandidate: true);
        }
    }

    private static bool CanProjectPausedHolds(LocalStateSyncCastScope scope, LocalStateSyncBattleCastCut cut,
        long revision, long through, int head, LocalStateSyncTickCommand[] commands)
    {
        var stamp = new LocalStateSyncCastStamp(in scope, cut.Tick, revision);
        if (cut.Roster == null || cut.Windup != null || cut.Projectile != null || commands.Length == 0 ||
            commands[0].Move is not { } held || held.MoveX == 0 && held.MoveZ == 0 ||
            !cut.Roster.CanCompressHeldDirection(in stamp, held.MoveX, held.MoveZ)) return false;
        var previous = 0;
        foreach (var command in commands)
        {
            if (command.Tick <= previous || command.Tick > head + 1 || command.EntityVersion != scope.EntityVersion ||
                command.Sequence != ++through || command.Move is not { } move ||
                move.MoveX != held.MoveX || move.MoveZ != held.MoveZ) return false;
            previous = command.Tick;
        }
        return true;
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("change")]
    [InlineData("skill")]
    [InlineData("generation")]
    [InlineData("opposite")]
    [InlineData("duplicate-tick")]
    [InlineData("gap")]
    [InlineData("future")]
    public void Paused_hold_recovery_projection_rejects_ambiguous_or_incompatible_inputs(string scenario)
    {
        using var authority = new BattleWorld("paused-hold-guard", movement: true);
        var scope = authority.CreateScope();
        authority.Step(moveX: scenario == "opposite" ? -1f : 1f);
        var cut = authority.CaptureSettledRoster(scope, 1);
        var press = BatchPress(3, 2);
        var second = scenario == "skill" ? new LocalStateSyncTickCommand(in press, scope.EntityVersion) :
            new LocalStateSyncTickCommand(scenario == "duplicate-tick" ? 2 : scenario == "future" ? 5 : 3,
                scenario == "gap" ? 3 : 2, scenario == "generation" ? scope.EntityVersion + 1 : scope.EntityVersion,
                scenario == "stop" ? 0f : scenario == "change" ? -1f : 1f, 0f);
        Assert.False(CanProjectPausedHolds(scope, cut, 1, 0, 3, [new(2, 1, scope.EntityVersion, 1f, 0f), second]));
    }

    [Theory]
    [InlineData(485, 487, new int[] { 478, 483, 488, 489, 492, 494 })]
    [InlineData(344, 347, new int[] { 338, 343, 348, 350, 351, 352, 353, 358, 359, 360, 361 })]
    public void Same_direction_prefix_with_fixed_suffix_matches_authority_through_stop_and_confirmation(
        int baseline, int secondExecution, int[] original)
    {
        using var authority = new BattleWorld("direction-spacing-authority", movement: true);
        var scope = authority.CreateScope();
        var offset = original[0] - 2;
        using var compressed = CreateSession("compressed");
        authority.Step();
        var initial = authority.CaptureSettledRoster(scope, 1);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(compressed, initial, 1, 0));
        var anchor = default(LocalStateSyncBattleCastCut);
        var oracle = new Dictionary<int, LocalStateSyncBattleCastObservation>();
        for (var sourceTick = original[0]; sourceTick <= original[^1]; sourceTick++)
        {
            var tick = sourceTick - offset;
            var index = Array.IndexOf(original, sourceTick);
            authority.Step(moveX: index >= 0 ? 1f : null);
            Assert.True(index < 0 ? compressed.Advance(tick, null) : compressed.AdvanceMovement(tick, index + 1, 1f, 0f));
            oracle[tick] = authority.CaptureObservation();
            Assert.Equal(oracle[tick], compressed.Observation);
            if (sourceTick == baseline) anchor = authority.CaptureSettledRoster(scope, 2);
        }

        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(compressed, anchor, 2, 0));
        Assert.Equal(original.Length, compressed.PendingCount);
        Assert.Equal(0L, compressed.TerminalThrough);
        Assert.Equal(Enumerable.Range(baseline + 1, original[^1] - baseline), compressed.LastReplay.Select(step => step.Tick + offset));
        var executions = compressed.LastReplay.Where(step => step.Input.HasValue).ToArray();
        Assert.Equal(original, executions.Select(step => Assert.Single(step.Commands).Tick + offset));
        Assert.Equal(new[] { baseline + 1, secondExecution }.Concat(original.Skip(2)), executions.Select(step => step.Tick + offset));
        Assert.Equal(Enumerable.Range(1, original.Length).Select(sequence => (long)sequence), executions.Select(step => step.Input!.Value));
        foreach (var step in compressed.LastReplay)
        {
            Assert.Null(step.Rejection);
            Assert.Equal(oracle[step.Tick], step.State);
            Assert.True(step.State.Position.X > oracle[step.Tick - 1].Position.X);
        }

        var lastPosition = compressed.Observation.Position;
        var stopTick = original[^1] - offset + 1;
        authority.Step(moveX: 0f);
        Assert.True(compressed.AdvanceMovement(stopTick, original.Length + 1, 0f, 0f));
        Assert.Equal(lastPosition, compressed.Observation.Position);
        Assert.Equal(authority.CaptureObservation(), compressed.Observation);
        var stopped = authority.CaptureSettledRoster(scope, 3);
        authority.Step();
        Assert.True(compressed.Advance(stopTick + 1, null));
        Assert.Equal(lastPosition, compressed.Observation.Position);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(compressed, stopped, 3, original.Length + 1));
        Assert.Equal(0, compressed.PendingCount);
        Assert.Equal(original.Length + 1L, compressed.TerminalThrough);
        Assert.Null(Assert.Single(compressed.LastReplay).Input);
        Assert.Equal(lastPosition, compressed.Observation.Position);
        Assert.Equal(authority.CaptureObservation(), compressed.Observation);

        LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> CreateSession(string name) =>
            new(in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta,
                () => BattleWorld.Build($"direction-spacing-{name}", movement: true), observeCastProgress: true), movementEnabled: true);
    }

    [Theory]
    [InlineData("no-input")]
    [InlineData("opposite")]
    [InlineData("stop")]
    [InlineData("turn")]
    [InlineData("late-stop")]
    [InlineData("multi")]
    [InlineData("no-room")]
    public void Conflicting_direction_pair_requires_matching_authority_and_single_held_inputs(string scenario)
    {
        using var authority = new BattleWorld("direction-guard-authority", movement: true);
        var scope = authority.CreateScope();
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta,
                () => BattleWorld.Build("direction-guard-candidate", movement: true)), movementEnabled: true);
        authority.Step();
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettledRoster(scope, 1), 1, 0));
        var anchor = default(LocalStateSyncBattleCastCut);
        var suffix = scenario == "no-room" ? 8 : 9;
        for (var tick = 2; tick <= 11; tick++)
        {
            if (tick <= 6)
            {
                authority.Step(moveX: scenario == "no-input" ? null : scenario == "opposite" ? -1f : 1f);
                if (tick == 6) anchor = authority.CaptureSettledRoster(scope, 2);
            }
            if (tick == 2) Assert.True(session.AdvanceMovement(tick, 1, 1f, 0f));
            else if (tick == 5) Assert.True(session.AdvanceMovement(tick, 2, scenario == "stop" ? 0f : 1f, 0f));
            else if (tick == suffix && scenario == "multi")
                Assert.True(session.AdvanceBatch(in scope, tick, [new(tick, 3, scope.EntityVersion, 1f, 0f),
                    new(tick, 4, scope.EntityVersion, 1f, 0f)]));
            else if (tick == suffix) Assert.True(session.AdvanceMovement(tick, 3, scenario == "turn" ? -1f : 1f, 0f));
            else if (tick == 11 && scenario == "late-stop") Assert.True(session.AdvanceMovement(tick, 4, 0f, 0f));
            else Assert.True(session.Advance(tick, null));
        }
        var pending = session.PendingCount;
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(session, anchor, 2, 0));
        Assert.Equal(LocalStateSyncCastRecoveryFailure.PendingInputBeforeBaseline, session.LastRecoveryFailure);
        Assert.Equal(pending, session.PendingCount);
        Assert.Equal(0L, session.TerminalThrough);
        Assert.Empty(session.LastReplay);
        Assert.False(session.HasPrediction);
    }

    [Theory]
    [InlineData(3002, 30020201, 2, 4, 6, 9, 500)]
    [InlineData(3002, 30020201, 2, 4, 3, 9, 500)]
    [InlineData(3007, 30070201, 1, 3, 5, 7, 250)]
    public void Published_skill_rejection_before_release_replays_only_pending_movement_in_the_formal_world(
        int hero, int skillId, int slot, int anchorTick, int pendingTick, int deliveryTick, int releaseAtMs)
    {
        var loadout = hero == 3007 ? new BattleLoadout(hero, 30070101, [skillId, 30070301, 30070401, 30070501], slot) :
            new BattleLoadout(hero, 30020001, [30020101, skillId, 30020301, 30020401], slot);
        using var authority = new BattleWorld("published-cast-rejected-authority", loadout: loadout, movement: true);
        var scope = authority.CreateScope();
        var created = new List<EntitasWorld>();
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => new LocalStateSyncBattleCastWorld(in scope, Delta, () =>
            {
                var candidate = BattleWorld.Build($"published-cast-candidate-{created.Count}", loadout: loadout, movement: true);
                created.Add(candidate);
                return candidate;
            }, observeCastProgress: true), movementEnabled: true);
        authority.Step();
        var initial = authority.CaptureSettledRoster(scope, revision: 1);
        Assert.Equal(skillId, initial.Economy.First.SkillId);
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, initial, 1, 0));

        var cast = new SkillInputEvent(slot, SkillInputPhase.Press,
            aimPos: new Vec3(0, 0, 5), aimDir: new Vec3(0, 0, 1), targetFrame: 2, inputSequence: 1);
        Assert.True(session.Advance(2, cast));
        Assert.Null(session.LastInputRejection);
        var original = Assert.Single(created);
        var running = ReadRunning(original.Services.Resolve<SkillCastCoordinator>(), scope.ActorId);
        Assert.True(running.HasValue);
        Assert.Equal(skillId, running.Value.SkillId);
        Assert.True(session.Observation.Economy.ManaRaw < initial.Economy.ManaRaw);
        Assert.True(session.Observation.Economy.First.EndMs > 0);

        var oracle = new Dictionary<int, LocalStateSyncBattleCastObservation>();
        var anchor = default(LocalStateSyncBattleCastCut);
        for (var tick = 2; tick <= deliveryTick; tick++)
        {
            authority.Step(moveForward: tick == Math.Max(pendingTick, anchorTick + 1));
            oracle[tick] = authority.CaptureObservation();
            if (tick == 2) continue;
            Assert.True(tick == pendingTick ? session.AdvanceMovement(tick, 2, 0f, 1f) : session.Advance(tick, null),
                $"The production recipe did not advance to Tick {tick}.");
            Assert.True(session.HasPrediction, session.LastCandidateFailure?.ToString());
            Assert.Single(original.Services.Resolve<MobaActorRegistry>().CopyActorIdsInOrder());
            if (tick == anchorTick)
            {
                anchor = authority.CaptureSettledRoster(scope, revision: 2);
                Assert.Equal(oracle[tick].Position, anchor.Observe().Position);
                Assert.NotNull(session.Observation.CastElapsedMs);
                Assert.NotEqual(oracle[tick], session.Observation);
            }
        }
        Assert.InRange(session.Observation.CastElapsedMs.GetValueOrDefault(-1), 0, releaseAtMs - 1);
        Assert.Equal(1, session.AuthorityTick);
        Assert.Single(created);

        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, anchor, 2, 1));
        Assert.Equal(anchorTick, session.AuthorityTick);
        Assert.Equal(deliveryTick, session.PublishedTick);
        Assert.Equal(1L, session.TerminalThrough);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(2, created.Count);
        Assert.Equal(Enumerable.Range(anchorTick + 1, deliveryTick - anchorTick), session.LastReplay.Select(step => step.Tick));
        var replayed = Assert.Single(session.LastReplay, step => step.Input.HasValue);
        Assert.Equal(Math.Max(pendingTick, anchorTick + 1), replayed.Tick);
        Assert.Equal(pendingTick, Assert.Single(replayed.Commands).Tick);
        Assert.Equal(2L, replayed.Input);
        foreach (var step in session.LastReplay)
        {
            Assert.Null(step.Rejection);
            Assert.Equal(oracle[step.Tick], step.State);
        }
        Assert.Equal(0, session.Observation.Economy.First.EndMs);
        Assert.Null(session.Observation.CastElapsedMs);
        Assert.True(session.Observation.Position.Z > oracle[anchorTick].Position.Z);
        var published = session.PublishedWorld;
        authority.Step();
        Assert.True(session.Advance(deliveryTick + 1, null));
        Assert.Same(published, session.PublishedWorld);
        Assert.Equal(authority.CaptureObservation(), session.Observation);
        Assert.Equal(2, created.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Overtaken_press_waits_for_terminal_without_duplicating_cost_cooldown_or_windup(bool accepted)
    {
        using var authority = new BattleWorld("overtaken-press-authority", windup: true);
        var scope = authority.CreateScope();
        var domains = new List<TrackedWorld>();
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => CreateCandidate(scope, domains, windup: true));
        var initial = authority.Read();
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettled(), 1, 0));
        Assert.True(session.Advance(1, new SkillInputEvent(FirstSlot, SkillInputPhase.Press, targetFrame: 1, inputSequence: 1)));
        Assert.True(session.Advance(2, null));
        Assert.Equal(initial.Mana - Fixed64.FromInt32(10).RawValue, session.Observation.Economy.ManaRaw);
        Assert.True(session.Observation.Economy.First.EndMs > 0);
        authority.Step();
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(session, authority.CaptureSettled(), 2, 0));
        Assert.Equal(LocalStateSyncCastRecoveryFailure.PendingInputBeforeBaseline, session.LastRecoveryFailure);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(0, session.TerminalThrough);
        Assert.False(session.HasPrediction);
        Assert.Single(domains);
        Assert.Equal(0, authority.TransactionCount);
        Assert.Equal(initial.Mana, authority.Read().Mana);
        authority.Step(accepted ? new SkillInputEvent(FirstSlot, SkillInputPhase.Press, targetFrame: 2, inputSequence: 1) : null);
        authority.Step();
        var stamp = new LocalStateSyncCastStamp(in scope, 3, 3);
        var cut = accepted ? authority.CaptureWindup(stamp) : authority.CaptureSettled();
        for (var tick = 3; tick <= 9; tick++) Assert.True(session.Advance(tick, null));
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, cut, 3, 1));
        Assert.Equal(0, session.PendingCount);
        Assert.Equal(1, session.TerminalThrough);
        Assert.Equal(2, domains.Count);
        Assert.Equal(accepted ? 1 : 0, domains[1].RestoredTransactions);
        Assert.Equal(authority.ReadRunning(), domains[1].RestoredRunning);
        Assert.Equal(initial.Mana - (accepted ? Fixed64.FromInt32(10).RawValue : 0), authority.Read().Mana);
        Assert.Equal(accepted, authority.Read().FirstEnd > 0);
        Assert.Equal(6, session.LastReplay.Count);
        foreach (var step in session.LastReplay)
        {
            Assert.Empty(step.Commands);
            authority.Step();
            Assert.Equal(authority.CaptureObservation(), step.State);
        }
        authority.Step();
        Assert.True(session.Advance(10, null));
        Assert.Equal(authority.CaptureObservation(), session.Observation);
        Assert.Equal(0, authority.TransactionCount);
        Assert.Null(authority.ReadRunning());
    }

    [Fact]
    public void Committed_windup_is_restored_without_dispatching_its_terminal_press_again()
    {
        const int anchorTick = 3, deliveryTick = 9;
        using var authority = new BattleWorld("windup-authority", windup: true);
        var initial = authority.Read();
        var scope = authority.CreateScope();
        var domains = new List<TrackedWorld>();
        Action? checkUnpublished = null;
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => CreateCandidate(scope, domains, windup: true, beforeStep: checkUnpublished));
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettled(), 1, 0));
        authority.Step();
        authority.Step(Press(2));
        authority.Step();
        var stamp = new LocalStateSyncCastStamp(in scope, anchorTick, 2);
        var cut = authority.CaptureWindup(stamp);
        var atCut = authority.Read();
        Assert.Equal(initial.Mana - Fixed64.FromInt32(10).RawValue, atCut.Mana);
        Assert.True(atCut.FirstEnd > 0);
        Assert.Equal(1, authority.TransactionCount);

        for (var tick = 1; tick <= deliveryTick; tick++)
            Assert.True(session.Advance(tick, tick == 1 ? Press(tick) : null));
        Assert.NotEqual(atCut.FirstEnd, session.Observation.Economy.First.EndMs);
        checkUnpublished = () =>
        {
            Assert.False(session.HasPrediction);
            Assert.Equal(anchorTick, session.PublishedTick);
            Assert.Empty(session.LastReplay);
        };
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, cut, 2, 1));
        domains[1].BeforeStep = null;
        Assert.Equal(atCut, authority.Read());
        Assert.Equal(anchorTick, session.AuthorityTick);
        Assert.Equal(deliveryTick, session.PublishedTick);
        Assert.Equal(0, session.PendingCount);
        Assert.Equal(1, domains[1].RestoredTransactions);
        Assert.Equal(authority.ReadRunning(), domains[1].RestoredRunning);
        Assert.All(domains[1].Steps, step => Assert.Null(step.Input));
        Assert.Equal(Enumerable.Range(anchorTick + 1, deliveryTick - anchorTick), session.LastReplay.Select(step => step.Tick));
        for (var offset = 0; offset < session.LastReplay.Count; offset++)
        {
            authority.Step();
            Assert.Equal(authority.CaptureObservation(), session.LastReplay[offset].State);
            Assert.Equal(authority.ReadRunning(), domains[1].RunningSteps[offset]);
        }
        Assert.True(session.Advance(deliveryTick + 1, null));
        authority.Step();
        Assert.Null(authority.ReadRunning());
        Assert.Equal(0, authority.TransactionCount);
        Assert.Null(domains[1].RunningSteps[^1]);
        Assert.Equal(authority.CaptureObservation(), session.Observation);

        static SkillInputEvent Press(int tick) => new(FirstSlot, SkillInputPhase.Press, targetFrame: tick, inputSequence: 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Settled_authority_cut_resumes_in_the_formal_battle_world(bool firstInputAccepted) =>
        VerifySettledAuthorityCut(firstInputAccepted, replayTicks: 6);

    [Theory]
    [InlineData(6)]
    [InlineData(32)]
    public void Settled_formal_recipe_reports_candidate_timings(int replayTicks)
    {
        const int sampleCount = 6;
        VerifySettledAuthorityCut(firstInputAccepted: true, replayTicks);
        var samples = new CandidateTiming[sampleCount];
        for (var sample = 0; sample < sampleCount; sample++)
        {
            var timing = new CandidateTiming();
            VerifySettledAuthorityCut(firstInputAccepted: true, replayTicks, timing);
            Assert.Equal(replayTicks + 1, timing.Ticks.Count);
            samples[sample] = timing;
        }

        output.WriteLine($"Formal settled recipe: {replayTicks} replay ticks, {sampleCount} runs after one warm-up; milliseconds, p50 / max.");
        Report("world build", samples.Select(sample => sample.Build));
        Report("restore excluding build", samples.Select(sample => sample.Restore - sample.Build));
        Report("single input tick", samples.SelectMany(sample => sample.Ticks.Where(step => step.Tick == PendingTick).Select(step => step.Elapsed)));
        Report("single empty tick", samples.SelectMany(sample => sample.Ticks.Where(step => step.Tick != PendingTick &&
            step.Tick <= AnchorTick + replayTicks).Select(step => step.Elapsed)));
        Report("session adoption to publication", samples.Select(sample => sample.Adopt));

        void Report(string phase, IEnumerable<long> values)
        {
            var sorted = values.OrderBy(value => value).ToArray();
            var median = (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2d;
            FormattableString line = $"{phase} (n={sorted.Length}): {median * 1000 / Stopwatch.Frequency:F3} / {sorted[^1] * 1000d / Stopwatch.Frequency:F3}";
            output.WriteLine(FormattableString.Invariant(line));
        }
    }

    private static void VerifySettledAuthorityCut(bool firstInputAccepted, int replayTicks, CandidateTiming? timing = null)
    {
        var deliveryTick = AnchorTick + replayTicks;
        using var authority = new BattleWorld("cast-authority");
        authority.Step();
        var start = authority.Read();
        var scope = authority.CreateScope();
        var domains = new List<TrackedWorld>();
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => CreateCandidate(scope, domains, timing: domains.Count == 1 ? timing : null));
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettled(), 1, 0));
        var first = new SkillInputEvent(FirstSlot, SkillInputPhase.Press,
            aimPos: new Vec3(0, 0, 5), aimDir: new Vec3(0, 0, 1), targetFrame: 2, inputSequence: 1);
        authority.Step(firstInputAccepted ? first : null);
        Assert.True(session.Advance(2, first));
        while (authority.Tick < AnchorTick)
        {
            authority.Step();
            Assert.True(session.Advance(authority.Tick, null));
        }
        var cut = authority.CaptureSettled();
        var atCut = authority.Read();
        if (firstInputAccepted)
        {
            Assert.True(atCut.FirstEnd > 0);
            Assert.True(atCut.Mana < start.Mana);
        }
        else
        {
            Assert.Equal(0, atCut.FirstEnd);
            Assert.Equal(start.Mana, atCut.Mana);
        }

        var admission = new AuthoritativeSnapshotAdmission();
        admission.Reset(AuthorityWorldId);
        Assert.True(admission.Check(AuthorityWorldId, cut.Tick, isFullSnapshot: true).Accepted);
        var pending = new SkillInputEvent(SecondSlot, SkillInputPhase.Press, targetActorId: cut.Actor.ActorId,
            aimPos: new Vec3(1, 0, 1), aimDir: new Vec3(0, 0, 1), targetFrame: PendingTick, inputSequence: 2);
        for (var tick = cut.Tick + 1; tick <= deliveryTick; tick++)
            Assert.True(session.Advance(tick, tick == PendingTick ? pending : null));
        Assert.True(admission.Admit(AuthorityWorldId, cut.Tick, isFullSnapshot: true).Accepted);
        var adoptStart = timing == null ? 0 : Stopwatch.GetTimestamp();
        var adoption = Deliver(session, cut, 2, 1);
        if (timing != null) timing.Adopt = Stopwatch.GetTimestamp() - adoptStart;
        Assert.Equal(LocalStateSyncCastResult.Published, adoption);
        Assert.Equal(atCut, authority.Read());
        Assert.Equal(AnchorTick, session.AuthorityTick);
        Assert.Equal(deliveryTick, session.PublishedTick);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(1L, session.TerminalThrough);
        Assert.True(domains[0].Disposed);
        Assert.False(domains[1].Disposed);
        Assert.Equal(Enumerable.Range(AnchorTick + 1, replayTicks), domains[1].Steps.Select(step => step.Tick));
        Assert.Equal(pending, Assert.Single(domains[1].Steps, step => step.Input.HasValue).Input!.Value);
        Assert.Equal(2L, Assert.Single(session.LastReplay, step => step.Input.HasValue).Input);
        Assert.All(session.LastReplay, step => Assert.Equal(atCut.FirstEnd, step.State.Economy.First.EndMs));
        Assert.Equal(0, session.LastReplay[0].State.Economy.Second.EndMs);
        Assert.True(session.Observation.Economy.Second.EndMs > 0);
        Assert.True(session.Observation.Economy.ManaRaw < atCut.Mana);

        foreach (var expected in session.LastReplay)
        {
            authority.Step(expected.Tick == PendingTick ? pending : null);
            Assert.Equal(authority.CaptureObservation(), expected.State);
        }
        Assert.Equal(LocalStateSyncCastResult.Ignored, Deliver(session, cut, 2, 1));
        Assert.Equal(2, domains.Count);
        Assert.True(session.Advance(deliveryTick + 1, null));
        authority.Step();
        Assert.Equal(authority.CaptureObservation(), session.Observation);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Incomplete_recovery_keeps_authority_until_a_newer_baseline_can_catch_up(bool failCandidate)
    {
        using var authority = new BattleWorld("isolated-authority");
        var scope = authority.CreateScope();
        var domains = new List<TrackedWorld>();
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => CreateCandidate(scope, domains, domains.Count == 1 && failCandidate ? 5 : 0));
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettled(), 1, 0));
        authority.Step();
        Assert.True(session.Advance(1, new SkillInputEvent(FirstSlot, SkillInputPhase.Press, targetFrame: 1, inputSequence: 1)));
        authority.Step();
        var cut = authority.CaptureSettled();
        var pending = new SkillInputEvent(SecondSlot, SkillInputPhase.Press, targetFrame: 4, inputSequence: 2);
        Assert.True(session.Advance(2, null));
        Assert.True(session.Advance(3, null));
        Assert.True(session.Advance(4, pending));
        Assert.True(session.Advance(5, null));
        Assert.Equal(failCandidate ? LocalStateSyncCastResult.CandidateFailed : LocalStateSyncCastResult.AuthorityOnly,
            Deliver(session, cut, 2, failCandidate ? 1 : null));
        Assert.False(session.HasPrediction);
        Assert.Equal(cut.Tick, session.PublishedTick);
        Assert.Equal(cut.Observe(), session.Observation);
        Assert.Empty(session.LastReplay);
        Assert.Equal(failCandidate ? 1 : 2, session.PendingCount);
        Assert.True(domains[0].Disposed);
        if (failCandidate)
        {
            Assert.True(domains[1].Disposed);
            Assert.Equal(new[] { 3, 4, 5 }, domains[1].Steps.Select(step => step.Tick));
        }
        else Assert.Single(domains);

        Assert.True(session.Advance(6, null));
        Assert.Equal(cut.Observe(), session.Observation);
        Assert.Equal(6, session.ClockTick);
        authority.Step();
        var newer = authority.CaptureSettled();
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, newer, 3, 1));
        Assert.True(session.HasPrediction);
        Assert.Equal(3, session.AuthorityTick);
        Assert.Equal(6, session.PublishedTick);
        Assert.Equal(1L, session.TerminalThrough);
        Assert.Equal(2L, Assert.Single(session.LastReplay, step => step.Input.HasValue).Input);
        Assert.Equal(new[] { 4, 5, 6 }, session.LastReplay.Select(step => step.Tick));
        Assert.Equal(pending, Assert.Single(domains[^1].Steps, step => step.Input.HasValue).Input!.Value);
        Assert.Equal(1, session.PendingCount);
        foreach (var step in session.LastReplay)
        {
            authority.Step(step.Tick == 4 ? pending : null);
            Assert.Equal(authority.CaptureObservation(), step.State);
        }
        Assert.Equal(authority.CaptureObservation(), session.Observation);
        Assert.True(session.Advance(7, null));
        authority.Step();
        Assert.Equal(authority.CaptureObservation(), session.Observation);
    }

    [Fact]
    public void Stale_generation_or_missing_tick_history_cannot_build_a_candidate()
    {
        using var authority = new BattleWorld("history-authority");
        var scope = authority.CreateScope();
        var domains = new List<TrackedWorld>();
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => CreateCandidate(scope, domains));
        var cut = authority.CaptureSettled();
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, cut, 1, 0));
        Assert.False(session.Advance(1, new SkillInputEvent(FirstSlot, SkillInputPhase.Hold, targetFrame: 1, inputSequence: 1)));
        Assert.Equal(0, session.ClockTick);
        Assert.True(session.Advance(1, null));
        Assert.False(session.Advance(1, new SkillInputEvent(FirstSlot, SkillInputPhase.Press, targetFrame: 1, inputSequence: 1)));
        var pending = new SkillInputEvent(SecondSlot, SkillInputPhase.Press, targetActorId: cut.Actor.ActorId,
            aimPos: new Vec3(1, 0, 1), aimDir: new Vec3(0, 0, 1), targetFrame: 32, inputSequence: 1);
        for (var tick = 2; tick <= 33; tick++) Assert.True(session.Advance(tick, tick == 32 ? pending : null));
        Assert.Equal(32, session.RetainedTickCount);

        var staleScope = new LocalStateSyncCastScope(scope.Generation + 1, scope.WorldId, scope.Stream,
            scope.InputGeneration, scope.PlayerId, scope.ActorId, scope.EntityVersion);
        var staleStamp = new LocalStateSyncCastStamp(in staleScope, cut.Tick, 2);
        var staleAnchor = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in staleStamp, cut, cut.Observe());
        Assert.Equal(LocalStateSyncCastResult.Ignored, session.Adopt(in staleAnchor, null));
        Assert.True(session.HasPrediction);
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(session, cut, 2, 0));
        Assert.False(session.HasPrediction);
        Assert.Equal(cut.Observe(), session.Observation);
        Assert.Equal(1, session.PendingCount);
        Assert.Empty(session.LastReplay);
        Assert.True(Assert.Single(domains).Disposed);

        authority.Step();
        Assert.True(session.Advance(34, null));
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(session, authority.CaptureSettled(), 3, 0));
        Assert.Single(domains);
        authority.Step();
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettled(), 4, 0));
        Assert.Equal(34, session.PublishedTick);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(Enumerable.Range(3, 32), session.LastReplay.Select(step => step.Tick));
        Assert.Equal(32, Assert.Single(session.LastReplay, step => step.Input == 1).Tick);
        foreach (var step in session.LastReplay)
        {
            authority.Step(step.Tick == 32 ? pending : null);
            Assert.Equal(authority.CaptureObservation(), step.State);
        }
        Assert.True(session.Advance(35, null));
        authority.Step();
        Assert.Equal(authority.CaptureObservation(), session.Observation);
    }

    [Fact]
    public void Newer_authority_prunes_obsolete_ticks_without_confirming_pending_inputs()
    {
        using var authority = new BattleWorld("history-jump-authority");
        var scope = authority.CreateScope();
        var domains = new List<TrackedWorld>();
        using var session = new LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in scope, () => CreateCandidate(scope, domains));
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettled(), 1, 0));
        Assert.True(session.Advance(1, new SkillInputEvent(FirstSlot, SkillInputPhase.Press, targetFrame: 1, inputSequence: 1)));
        Assert.True(session.Advance(2, null));

        const int anchorTick = 50;
        while (authority.Tick < anchorTick) authority.Step();
        var jumped = authority.CaptureSettled();
        Assert.Equal(LocalStateSyncCastResult.AuthorityOnly, Deliver(session, jumped, 2, null));
        Assert.Equal(anchorTick, session.ClockTick);
        Assert.Equal(0, session.RetainedTickCount);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(0, session.TerminalThrough);
        Assert.Equal(jumped.Observe(), session.Observation);
        Assert.True(Assert.Single(domains).Disposed);

        var laterInput = new SkillInputEvent(SecondSlot, SkillInputPhase.Press, targetActorId: scope.ActorId,
            targetFrame: anchorTick + 2, inputSequence: 2);
        Assert.True(session.Advance(anchorTick + 1, null));
        Assert.True(session.Advance(anchorTick + 2, laterInput));
        Assert.Equal(LocalStateSyncCastResult.Ignored, Deliver(session, jumped, 2, 1));
        Assert.Equal(2, session.PendingCount);
        Assert.Equal(2, session.RetainedTickCount);

        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, jumped, 3, 1));
        Assert.Equal(anchorTick + 2, session.PublishedTick);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(new long?[] { null, 2 }, session.LastReplay.Select(step => step.Input));

        authority.Step();
        Assert.Equal(LocalStateSyncCastResult.Published, Deliver(session, authority.CaptureSettled(), 4, 1));
        Assert.Equal(1, session.RetainedTickCount);
        var replayed = Assert.Single(session.LastReplay);
        Assert.Equal(anchorTick + 2, replayed.Tick);
        Assert.Equal(2L, replayed.Input);
        authority.Step(laterInput);
        Assert.Equal(authority.CaptureObservation(), session.Observation);
    }

    private static LocalStateSyncCastResult Deliver(
        LocalStateSyncCastSession<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation> session,
        LocalStateSyncBattleCastCut cut, long revision, long? through)
    {
        var stamp = new LocalStateSyncCastStamp(session.Scope, cut.Tick, revision);
        var anchor = new LocalStateSyncCastAnchor<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>(
            in stamp, cut, cut.Observe());
        return session.Adopt(in anchor, through is long prefix ? new LocalStateSyncCastTerminalProof(in stamp, prefix) : null);
    }

    private static TrackedWorld CreateCandidate(LocalStateSyncCastScope scope, List<TrackedWorld> domains, int failTick = 0,
        bool windup = false, Action? beforeStep = null, CandidateTiming? timing = null)
    {
        EntitasWorld battle = null!;
        var domain = new TrackedWorld(new LocalStateSyncBattleCastWorld(in scope, Delta, Build), failTick,
            windup ? () => battle : null, scope.ActorId) { BeforeStep = beforeStep, Timing = timing };
        domains.Add(domain);
        return domain;

        EntitasWorld Build()
        {
            var start = timing == null ? 0 : Stopwatch.GetTimestamp();
            battle = BattleWorld.Build($"cast-candidate-{domains.Count}", windup);
            if (timing != null) timing.Build = Stopwatch.GetTimestamp() - start;
            return battle;
        }
    }

    private sealed class CandidateTiming
    {
        internal long Build, Restore, Adopt;
        internal List<(int Tick, long Elapsed)> Ticks { get; } = [];
    }

    private sealed class TrackedWorld(LocalStateSyncBattleCastWorld world, int failTick, Func<EntitasWorld>? battle, int actorId) :
        ILocalStateSyncCastWorld<LocalStateSyncBattleCastCut, LocalStateSyncBattleCastObservation>
    {
        internal bool Disposed { get; private set; }
        internal List<(int Tick, SkillInputEvent? Input)> Steps { get; } = [];
        internal SkillPipelineRunner.RunningSnapshot? RestoredRunning { get; private set; }
        internal int RestoredTransactions { get; private set; }
        internal List<SkillPipelineRunner.RunningSnapshot?> RunningSteps { get; } = [];
        internal Action? BeforeStep { get; set; }
        internal CandidateTiming? Timing { get; init; }

        public void Restore(LocalStateSyncBattleCastCut anchor)
        {
            var start = Timing == null ? 0 : Stopwatch.GetTimestamp();
            world.Restore(anchor);
            if (Timing != null) Timing.Restore = Stopwatch.GetTimestamp() - start;
            if (battle == null) return;
            var services = battle().Services;
            RestoredRunning = ReadRunning(services.Resolve<SkillCastCoordinator>(), actorId);
            RestoredTransactions = services.Resolve<MobaSkillEconomyService>().PendingTransactionCount;
        }
        public LocalStateSyncBattleCastObservation Read() => world.Read();
        public bool TryStep(int tick, SkillInputEvent? input, out string rejection)
        {
            BeforeStep?.Invoke();
            Steps.Add((tick, input));
            var start = Timing == null ? 0 : Stopwatch.GetTimestamp();
            var result = world.TryStep(tick, input, out rejection) && tick != failTick;
            if (Timing != null) Timing.Ticks.Add((tick, Stopwatch.GetTimestamp() - start));
            if (battle != null) RunningSteps.Add(ReadRunning(battle().Services.Resolve<SkillCastCoordinator>(), actorId));
            return result;
        }

        public void Dispose()
        {
            Disposed = true;
            world.Dispose();
        }
    }

    private static SkillPipelineRunner.RunningSnapshot? ReadRunning(SkillCastCoordinator cast, int actorId) =>
        cast.TryGetLatestRunning(actorId, out var running) ? running : null;

    /// <summary>
    /// 对照独立正式世界的运动值、仲裁次序与候选内绑定，避免相同位置掩盖精确计时或来源恢复缺项。
    /// 只比较活动来源；已结束来源的临时清理槽位不构成恢复名单。
    /// </summary>
    private static void AssertMotionEquivalent(ActorEntity expected, ActorEntity actual)
    {
        Assert.Equal(expected.transform.Value, actual.transform.Value);
        Assert.Equal(expected.motion.State, actual.motion.State);
        var expectedOutput = expected.motion.Output;
        var actualOutput = actual.motion.Output;
        Assert.Equal(expectedOutput.DesiredDelta, actualOutput.DesiredDelta);
        Assert.Equal(expectedOutput.AppliedDelta, actualOutput.AppliedDelta);
        Assert.Equal(expectedOutput.NewVelocity, actualOutput.NewVelocity);
        Assert.Equal(expectedOutput.NewForward, actualOutput.NewForward);
        Assert.Equal(expectedOutput.HasDominantCollisionPolicy, actualOutput.HasDominantCollisionPolicy);
        if (expectedOutput.HasDominantCollisionPolicy)
            Assert.Equal(expectedOutput.DominantCollisionPolicy, actualOutput.DominantCollisionPolicy);

        var expectedPolicy = expected.motion.Pipeline.Policy.CaptureState().Rules;
        var actualPolicy = actual.motion.Pipeline.Policy.CaptureState().Rules;
        Assert.Equal(expectedPolicy.Length, actualPolicy.Length);
        for (var index = 0; index < expectedPolicy.Length; index++)
        {
            Assert.Equal(expectedPolicy[index].SuppressorGroupId, actualPolicy[index].SuppressorGroupId);
            Assert.Equal(expectedPolicy[index].SuppressedGroupIds, actualPolicy[index].SuppressedGroupIds);
        }

        var expectedSources = expected.motion.Pipeline.CaptureSourceOrder().Where(source => source.IsActive).ToArray();
        var actualSources = actual.motion.Pipeline.CaptureSourceOrder().Where(source => source.IsActive).ToArray();
        Assert.Equal(expectedSources.Length, actualSources.Length);
        for (var index = 0; index < expectedSources.Length; index++)
        {
            var source = expectedSources[index];
            var restored = actualSources[index];
            Assert.NotSame(source, restored);
            Assert.Equal(source.GetType(), restored.GetType());
            switch (source)
            {
                case FixedDeltaMotionSource delta:
                    Assert.Equal(delta.CaptureExactState(), Assert.IsType<FixedDeltaMotionSource>(restored).CaptureExactState());
                    break;
                case MobaCollisionDashMotionSource dash:
                    var restoredDash = Assert.IsType<MobaCollisionDashMotionSource>(restored);
                    Assert.Equal(dash.CaptureExactMotion(), restoredDash.CaptureExactMotion());
                    Assert.Equal(dash.HitClaimed, restoredDash.HitClaimed);
                    Assert.Equal(dash.SourceContextId, restoredDash.SourceContextId);
                    break;
                case LocomotionMotionSource locomotion:
                    Assert.True(locomotion.ExportSnapshot(out var snapshot));
                    Assert.True(Assert.IsType<LocomotionMotionSource>(restored).ExportSnapshot(out var restoredSnapshot));
                    Assert.Equal(snapshot, restoredSnapshot);
                    break;
                default:
                    Assert.Fail($"运动观测未覆盖来源 {source.GetType().FullName}。");
                    break;
            }
        }

        if (expectedOutput.CollisionSource?.IsActive == true)
        {
            var collisionIndex = Array.FindIndex(expectedSources, source => ReferenceEquals(source, expectedOutput.CollisionSource));
            Assert.True(collisionIndex >= 0);
            Assert.Same(actualSources[collisionIndex], actualOutput.CollisionSource);
        }
    }

    private readonly record struct OwnerState(int Tick, long Mana, int FirstSkill, long FirstEnd, int FirstDuration,
        int SecondSkill, long SecondEnd, int SecondDuration, Vec3 Position);

    private sealed record BattleLoadout(int HeroId, int BasicAttack, int[] Skills, int PrimarySlot);

    private sealed class CandidateAllocations : IWorldModule, IWorldModuleInfo
    {
        internal required MobaWorldInstallTimings Install;
        internal long Start, Registering, Defaults, Registered, Prepared, Constructed, Initialized, Config, Plans;
        internal int Registrations;
        public string Id => "moba.test.candidate-allocations";
        public int Order => 1;
        public Type[] DependsOn => [typeof(AbilityKit.Game.Battle.Testing.MobaFiniteExecutionScenarioRecipe)];
        public Type[] ConflictsWith => [];

        public void Configure(WorldContainerBuilder builder)
        {
            using var metadata = builder.Build();
            Measure(typeof(MobaConfigDatabase), bytes => Config += bytes);
            Measure(typeof(TriggerPlanJsonDatabase), bytes => Plans += bytes);

            void Measure(Type type, Action<long> record)
            {
                var original = metadata.GetDescriptor(type) ?? throw new InvalidOperationException(type.Name);
                Assert.Equal(WorldServiceOwnership.Container, original.Ownership);
                builder.Register(type, original.ImplType, original.Lifetime, services =>
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    var result = original.Factory(services);
                    record(GC.GetAllocatedBytesForCurrentThread() - before);
                    return result;
                });
            }
        }
    }

    private sealed class CandidateAssets : ITextAssetLoader, ITextAssetDirectoryLoader
    {
        private readonly ConsoleTextAssetLoader _loader = new();
        public bool TryLoadText(string path, out string text) => _loader.TryLoadText(path, out text);
        public bool TryLoadBytes(string path, out byte[] bytes) => _loader.TryLoadBytes(path, out bytes);
        public IEnumerable<string> GetTextAssetPaths(string directory, string pattern) =>
            new ConsoleTriggerPlanTextSource(_loader).GetFiles(directory, pattern);
    }

    private sealed class BattleWorld : IDisposable
    {
        internal EntitasWorld World => _world;
        private readonly EntitasWorld _world;
        private readonly FrameTime _frame;
        private readonly MobaActorRegistry _actors;
        private readonly SkillCastCoordinator _cast;
        private readonly MobaSkillEconomyService _economy;
        private readonly ActorEntity _actor;
        private readonly int _actorId;
        private readonly int _heroId;
        private readonly int _firstSlot;
        private readonly int _secondSlot;
        private readonly bool _movement;
        internal int Tick => _frame.Frame.Value;

        internal BattleWorld(string id, bool windup = false, BattleLoadout? loadout = null, bool movement = false,
            int flightSpeed = 0)
        {
            _world = Build(id, windup, loadout, movement, flightSpeed);
            _heroId = loadout?.HeroId ?? 3003;
            _firstSlot = loadout?.PrimarySlot ?? FirstSlot;
            _secondSlot = _firstSlot + 1;
            _movement = movement;
            try
            {
                var services = _world.Services;
                _frame = Assert.IsType<FrameTime>(services.Resolve<IFrameTime>());
                _actors = services.Resolve<MobaActorRegistry>();
                _cast = services.Resolve<SkillCastCoordinator>();
                _economy = services.Resolve<MobaSkillEconomyService>();
                _actorId = Assert.Single(_actors.CopyActorIdsInOrder());
                Assert.True(_actors.TryGet(_actorId, out _actor));
            }
            catch
            {
                _world.Dispose();
                throw;
            }
        }

        private const int Owner = 1;

        internal LocalStateSyncCastScope CreateScope() => new(1, AuthorityWorldId, Guid.NewGuid(), Guid.NewGuid(),
            Owner, _actorId, _actors.GetEntityVersion(_actorId));

        internal static EntitasWorld Build(string id, bool windup = false, BattleLoadout? loadout = null, bool movement = false,
            int flightSpeed = 0, bool includeOpponent = false, ContinuousProcessDTO? intervalFixture = null,
            BattleLoadout? opponentLoadout = null, int opponentDistance = 6, bool empty = false, bool firstHit = false,
            int networkRecipeSpeed = 0, int networkRecipeLifetime = 800,
            int motionRecipeSpeed = 0, int motionRecipeDuration = 800, bool motionTwoSources = false, int executionRecipe = 0,
            int gameplayId = 1) =>
            Build(id, includeOpponent, out _, empty, windup, loadout, movement, flightSpeed, intervalFixture, opponentLoadout, opponentDistance, firstHit,
                networkRecipeSpeed, networkRecipeLifetime, motionRecipeSpeed, motionRecipeDuration, motionTwoSources, executionRecipe, gameplayId);

        internal static EntitasWorld Build(string id, bool includeOpponent, out MobaPlayerLoadout[] captureLoadouts,
            bool empty = false, bool windup = false, BattleLoadout? loadout = null, bool movement = false,
            int flightSpeed = 0, ContinuousProcessDTO? intervalFixture = null, BattleLoadout? opponentLoadout = null,
            int opponentDistance = 6, bool firstHit = false, int networkRecipeSpeed = 0, int networkRecipeLifetime = 800,
            int motionRecipeSpeed = 0, int motionRecipeDuration = 800, bool motionTwoSources = false, int executionRecipe = 0,
            int gameplayId = 1, LocalCandidateConfigDescriptionReuse? candidateDescriptions = null,
            LocalCandidateTriggerDocumentReuse? candidateDocuments = null, MobaWorldInstallTimings? installTimings = null,
            int recoveryVersion = 3, CandidateAllocations? allocations = null,
            RepeatedCandidateValidationProbe? repeatedCandidateProbe = null, bool committedRoster = false)
        {
            var config = BattleStartConfig.CreateDefault();
            config.GameplayId = gameplayId;
            config.TickRate = 32;
            config.SyncMode = AbilityKit.Demo.Moba.Share.SyncMode.SnapshotAuthority;
            var player = config.Players[0];
            if (includeOpponent)
            {
                var opponent = config.Players[1];
                config.Players = [player, opponent];
                player.TeamId = 1;
                player.PositionX = player.PositionZ = 100;
                opponent.TeamId = 2;
                opponent.PositionX = 100;
                opponent.PositionZ = 100 + opponentDistance;
                opponent.EnableBrainOnSpawn = false;
                if (opponentLoadout is not null)
                {
                    opponent.HeroId = opponent.AttributeTemplateId = opponentLoadout.HeroId;
                    opponent.BasicAttackSkillId = opponentLoadout.BasicAttack;
                    opponent.SkillIds = [.. opponentLoadout.Skills];
                }
            }
            else config.Players = [player];
            if (movement) player.PlayerId = config.PlayerId = "1";
            player.HeroId = player.AttributeTemplateId = loadout?.HeroId ?? 3003;
            player.BasicAttackSkillId = loadout?.BasicAttack ?? 30030101;
            player.SkillIds = loadout is null ? [30030201, 30030301, 30030401] : [.. loadout.Skills];
            player.EnableBrainOnSpawn = false;
            if (networkRecipeSpeed > 0 || motionRecipeSpeed > 0 || executionRecipe > 0)
            {
                player.PlayerId = config.PlayerId = "1";
                if (includeOpponent) config.Players[1].PlayerId = "2";
            }

            var assemblies = new[] { typeof(WorldServiceContainerFactory).Assembly, typeof(MobaWorldBootstrapModule).Assembly };
            WorldContainerBuilder builder;
            if (allocations == null)
                builder = WorldServiceContainerFactory.CreateWithAttributes(WorldServiceProfile.All, assemblies, ["AbilityKit"]);
            else
            {
                allocations.Registering = GC.GetAllocatedBytesForCurrentThread();
                builder = WorldServiceContainerFactory.CreateDefaultOnly();
                allocations.Defaults = GC.GetAllocatedBytesForCurrentThread();
                builder.AddModule(new AttributeWorldServicesModule(WorldServiceProfile.All, assemblies, ["AbilityKit"]));
                allocations.Registered = GC.GetAllocatedBytesForCurrentThread();
                allocations.Registrations = builder.Registrations.Count;
            }
            builder.AddModule(new ConsoleConfigModule());
            if (candidateDocuments != null)
            {
                builder.Register<ITextAssetLoader>(WorldLifetime.Singleton, _ => new CandidateAssets());
                var profile = MobaTriggerPlanLoadProfile.Default;
                builder.RegisterInstance(new MobaTriggerPlanLoadProfile(profile.Entries.Select(entry =>
                    new TriggerPlanLoadEntry(entry.Name, "luban/" + entry.Path, entry.Pattern, entry.IsDirectory)).ToArray(),
                    profile.FailFastOnDirectoryLoad));
                builder.Register<TriggerPlanJsonDatabase>(WorldLifetime.Scoped,
                    services => services.Resolve<IMobaTriggerPlanDatabaseFactory>().Create(services));
            }
            if (installTimings != null) builder.RegisterExternalInstance(typeof(MobaWorldInstallTimings), installTimings);
            if (repeatedCandidateProbe != null)
                builder.Register<IMobaRuntimeValidationRegistry>(WorldLifetime.Scoped, services =>
                    repeatedCandidateProbe.Attach(services.Resolve<MobaRuntimeValidationService>()));
            var launch = config.BuildLaunchSpec();
            captureLoadouts = launch.Players;
            builder.RegisterInstance(launch.ToWorldInitData(MobaWorldBootstrapModule.InitOpCode));
            if (empty) builder.RegisterInstance<IMobaGameStartPort>(new SuppressPrivateGameStart());
            if (committedRoster) builder.RegisterInstance<IMobaGameStartPort>(new LocalStateSyncBattleCastWorld.CommittedRosterStart());
            builder.TryRegister<IFrameTime>(WorldLifetime.Singleton, _ => new FrameTime());
            var options = new WorldCreateOptions(new WorldId(id), MobaBattleWorldBlueprint.Type) { ServiceBuilder = builder };
            if (networkRecipeSpeed > 0)
                options.Modules.Add(new AbilityKit.Game.Battle.Testing.MobaStraightFlightScenarioRecipe(networkRecipeSpeed, networkRecipeLifetime));
            if (motionRecipeSpeed > 0)
                options.Modules.Add(new AbilityKit.Game.Battle.Testing.MobaFiniteMotionScenarioRecipe(motionRecipeSpeed, motionRecipeDuration, motionTwoSources));
            if (executionRecipe > 0)
            {
                var recipe = new AbilityKit.Game.Battle.Testing.MobaFiniteExecutionScenarioRecipe(
                    pipeline: executionRecipe != 2, buff: executionRecipe != 1, motion: executionRecipe >= 4,
                    buffMs: executionRecipe == 5 ? 350 : 1200, motionMs: executionRecipe == 5 ? 1200 : 350,
                    recoveryVersion: recoveryVersion);
                if (candidateDescriptions != null)
                    recipe.GetType().GetProperty("ConfigDescriptions", System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic)!.SetValue(recipe, candidateDescriptions);
                if (candidateDocuments != null)
                    recipe.GetType().GetProperty("TriggerDocuments", System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic)!.SetValue(recipe, candidateDocuments);
                options.Modules.Add(recipe);
            }
            new MobaBattleWorldBlueprint().Configure(options);
            if (installTimings != null) options.Modules.OfType<MobaWorldBootstrapModule>().Single().InstallTimings = installTimings;
            if (allocations != null)
            {
                options.Modules.Add(allocations);
                allocations.Prepared = GC.GetAllocatedBytesForCurrentThread();
            }
            var world = new EntitasWorld(options);
            try
            {
                if (allocations != null) allocations.Constructed = GC.GetAllocatedBytesForCurrentThread();
                world.Initialize();
                if (allocations != null) allocations.Initialized = GC.GetAllocatedBytesForCurrentThread();
                if (windup || movement || flightSpeed != 0)
                {
                    var registry = world.Services.Resolve<MobaActorRegistry>();
                    Assert.True(registry.TryGet(includeOpponent ? registry.CopyActorIdsInOrder()[0] :
                        Assert.Single(registry.CopyActorIdsInOrder()), out var actor));
                    if (windup)
                        InstallWindupFixture(world.Services.Resolve<MobaConfigDatabase>(),
                            actor.skillLoadout.ActiveSkills[FirstSlot - 1].SkillId, intervalFixture,
                            registry.CopyActorIdsInOrder().SelectMany(id =>
                            {
                                Assert.True(registry.TryGet(id, out var member));
                                return member.skillLoadout.PassiveSkills.Select(passive => passive.PassiveSkillId);
                            }).Distinct());
                    if (flightSpeed != 0) InstallFlightFixture(world.Services, actor.skillLoadout.ActiveSkills[FirstSlot - 1].SkillId, flightSpeed, firstHit);
                }
                return world;
            }
            catch
            {
                world.Dispose();
                throw;
            }
        }

        private sealed class SuppressPrivateGameStart : IMobaGameStartPort
        {
            public MobaGameStartResult TryStartGame(in MobaGameStartSpec spec) => MobaGameStartResult.Success;
            public void Dispose() { }
        }

        internal LocalStateSyncBattleCastCut CaptureFlight(LocalStateSyncCastScope scope, long revision)
        {
            var value = CaptureSettled();
            var stamp = new LocalStateSyncCastStamp(in scope, Tick, revision);
            return new LocalStateSyncBattleCastCut(Tick, value.Actor, value.Economy,
                projectile: LocalStateSyncProjectileCut.Capture(_world, in stamp, FlightMask));
        }

        internal (int? Id, int Actor, int Version, Vec3 Position, int Lifetime, long Distance, int Retains, int NextActor)
            FlightObservation(int ownerId) => FlightObservation(_world, ownerId);

        internal LocalStateSyncFlightObservation? ReadFlightObservation(int ownerId)
        {
            var flight = LocalStateSyncProjectileCut.ReadFlight(_world, ownerId, FlightMask, _actor, out var projectile);
            if (projectile == null) return null;
            var actorId = projectile.actorId.Value;
            return new LocalStateSyncFlightObservation(flight, actorId, _actors.GetEntityVersion(actorId), projectile.transform.Value);
        }

        internal static (int? Id, int Actor, int Version, Vec3 Position, int Lifetime, long Distance, int Retains, int NextActor)
            FlightObservation(EntitasWorld world, int ownerId, int roleCount = 1)
        {
            var actors = world.Services.Resolve<MobaActorRegistry>();
            Assert.True(actors.TryGet(ownerId, out var owner));
            var flight = LocalStateSyncProjectileCut.ReadFlight(world, ownerId, FlightMask, owner, out var projectile, roleCount);
            var actorId = projectile?.actorId.Value ?? 0;
            return (flight.ActiveId?.Value, actorId, actors.GetEntityVersion(actorId),
                projectile?.transform.Value.Position ?? Vec3.Zero, flight.LifetimeFramesLeft, flight.DistanceLeftRaw,
                world.Services.Resolve<MobaSkillCastRuntimeService>().CaptureRollbackSnapshot().Retains.Length,
                world.Services.Resolve<ActorIdAllocator>().NextId);
        }

        private static void InstallFlightFixture(IWorldResolver services, int skillId, int speed, bool firstHit)
        {
            const int projectileId = 982103, flowId = 982101, triggerId = 982102, actionId = 982104, idleFlow = 982105;
            const int damagePlan = 982106;
            var configs = services.Resolve<MobaConfigDatabase>();
            Assert.True(configs.TryGetDto<SkillDTO>(skillId, out var skill));
            skill.PreCastFlowId = 0;
            skill.CastFlowId = flowId;
            skill.LevelTableId = 0;
            skill.RequiredTargetQueryId = 0;
            skill.AllowCastWithoutTarget = true;
            var registry = services.Resolve<MobaActorRegistry>();
            Assert.True(registry.TryGet(registry.CopyActorIdsInOrder()[0], out var owner));
            Assert.True(configs.TryGetDto<SkillDTO>(SkillRuntimeSlots.Find(owner.skillLoadout.ActiveSkills, SecondSlot).SkillId, out var idle));
            idle.PreCastFlowId = 0;
            idle.CastFlowId = idleFlow;
            idle.LevelTableId = 0;
            idle.RequiredTargetQueryId = 0;
            idle.AllowCastWithoutTarget = true;
            var passiveIds = registry.CopyActorIdsInOrder().SelectMany(id =>
            {
                Assert.True(registry.TryGet(id, out var member));
                return member.skillLoadout.PassiveSkills.Select(passive => passive.PassiveSkillId);
            }).Distinct();
            var reload = configs.ReloadFromDtoArrays(new Dictionary<Type, Array>
            {
                [typeof(SkillDTO)] = new[] { skill, idle },
                [typeof(PassiveSkillDTO)] = passiveIds.Select(id => new PassiveSkillDTO { Id = id }).ToArray(),
                [typeof(ProjectileDTO)] = new[] { new ProjectileDTO { Id = projectileId, Speed = speed,
                    LifetimeMs = 250, MaxDistance = 40, CollisionLayerMask = firstHit ? MobaCollisionLayers.UnitMask : FlightMask,
                    OnHitEffectId = firstHit ? damagePlan : 0,
                    HitPolicyKind = (int)ProjectileHitPolicyKind.ExitOnHit } },
                [typeof(SkillFlowDTO)] = new[]
                {
                    new SkillFlowDTO { Id = flowId, Phases = [new SkillPhaseDTO { Type = (int)SkillPhaseType.RulePlan, PhaseId = "flight",
                        RulePlan = new SkillRulePlanPhaseDTO { TriggerIds = [triggerId], AbortOnFailure = true } }] },
                    new SkillFlowDTO { Id = idleFlow, Phases = [new SkillPhaseDTO { Type = (int)SkillPhaseType.Delay, PhaseId = "idle",
                        Delay = new SkillDelayPhaseDTO { DelayMs = 1 } }] },
                },
            }, strict: false);
            Assert.True(reload.Succeeded);
            var overlay = new TriggerPlanJsonDatabase();
            overlay.LoadFromJson("""
                {"format":"runtime","formatVersion":1,"triggers":[
                  {"triggerId":982102,"actions":[{"actionId":982104,"arity":0}]}]}
                """);
            services.Resolve<TriggerPlanJsonDatabase>().MergeFrom(overlay);
            if (firstHit)
            {
                var damageAction = TriggeringConstants.GetActionId(TriggeringConstants.Actions.GiveDamage).Value;
                var hitPlan = new TriggerPlanJsonDatabase();
                hitPlan.LoadFromJson($$"""
                    {"format":"runtime","formatVersion":1,"triggers":[
                      {"triggerId":{{damagePlan}},"actions":[{"actionId":{{damageAction}},"arity":0,
                        "args":{"damage_type":{"Kind":"Const","ConstValue":4},
                          "damage_value":{"Kind":"Const","ConstValue":20} } }]}]}
                    """);
                services.Resolve<TriggerPlanJsonDatabase>().MergeFrom(hitPlan);
            }
            services.Resolve<ActionRegistry>().Register<NamedAction0<object, object, IWorldResolver>>(new ActionId(actionId),
                (args, _, action) =>
                {
                    var cast = Assert.IsType<SkillPipelineContext>(args);
                    Assert.True(cast.TryGetOrigin(out var origin));
                    var source = new ProjectileSourceContext(cast.CasterActorId, 0, projectileId,
                        origin.ImmediateContextId, origin.EffectiveRootContextId, origin.OwnerContextId, cast.RuntimeHandle, in origin);
                    if (!action.Context.Resolve<MobaProjectileService>().Shoot(cast.CasterActorId,
                        ProjectileEmitterType.Linear, projectileId, speed, 8, 40, cast.AimPos, cast.AimDir, in source))
                        action.Control.RejectAction("Could not fire local straight-flight recipe.");
                }, isDeterministic: true);
        }

        internal void Step(SkillInputEvent? input = null, bool moveForward = false, float? moveX = null)
        {
            _frame.StepTo(new FrameIndex(Tick + 1), Delta);
            if (moveForward || moveX.HasValue)
            {
                var intent = MobaActorIntent.MoveDirection(moveX ?? 0f, moveForward ? 1f : 0f);
                Assert.True(MobaMoveInputCommandHandler.TryApplyDirection(_actor, _actorId, _cast, in intent));
            }
            if (input is { } command)
            {
                Assert.Equal(Tick, command.TargetFrame);
                var result = _cast.TryHandleInputResult(_actorId, in command);
                Assert.True(result.Success, result.Code + ": " + result.Message);
            }
            _world.Tick(Delta);
        }

        internal LocalStateSyncBattleCastCut CaptureSettled()
        {
            Assert.False(_cast.TryGetLatestRunning(_actorId, out _));
            Assert.Equal(0, _economy.PendingTransactionCount);
            return CaptureCut();
        }

        internal int TransactionCount => _economy.PendingTransactionCount;
        internal SkillPipelineRunner.RunningSnapshot? ReadRunning() =>
            MobaStateSyncBattleWorldCandidateTests.ReadRunning(_cast, _actorId);

        internal LocalStateSyncBattleCastCut CaptureWindup(LocalStateSyncCastStamp stamp) =>
            CaptureCut(LocalStateSyncWindupCut.Capture(_world, in stamp, FirstSlot, SecondSlot));

        internal LocalStateSyncBattleCastCut CaptureSettledRoster(LocalStateSyncCastScope scope, long revision)
        {
            Assert.Null(ReadRunning());
            Assert.Equal(0, _economy.PendingTransactionCount);
            var stamp = new LocalStateSyncCastStamp(in scope, Tick, revision);
            var cut = CaptureCut();
            var state = cut.Actor;
            var forward = _actor.transform.Value.Forward;
            var row = new GatewayStateSyncActorSnapshot(state.ActorId, state.PosX, state.PosY, state.PosZ,
                (float)Math.Atan2(forward.X, forward.Z), 0, 0, state.Hp, state.HpMax, state.TeamId, state.Kind, state.Code, state.OwnerNetId);
            var roster = LocalStateSyncBattleRosterCut.Capture(_world.Services, in stamp, [row]);
            var economy = cut.Economy;
            var delivery = LocalStateSyncBattleCastCoverage.ForRoster(roster).ResolveDelivery(in stamp, in state, in economy,
                true, 0, null, [row]);
            Assert.True(delivery.Covered);
            return delivery.Cut;
        }

        private LocalStateSyncBattleCastCut CaptureCut(LocalStateSyncWindupCut? windup = null)
        {
            var owner = Read();
            var hp = _actor.resourceContainer.Value.Map[ResourceType.Hp];
            return new LocalStateSyncBattleCastCut(Tick, new MobaActorStateImport(_actorId, owner.Position.X, owner.Position.Y,
                owner.Position.Z, 0f, hp.Current.ToSingle(), hp.LastMax.ToSingle(), (int)_actor.team.Value, 1, _heroId, Owner),
                windup?.Economy ?? CaptureObservation().Economy, windup,
                characterHfsm: Tick == 0 ? null : LocalStateSyncCharacterHfsmCut.Capture(_world.Services, Tick, new[] { _actorId }));
        }

        private static void InstallWindupFixture(MobaConfigDatabase configs, int skillId, ContinuousProcessDTO? intervalFixture,
            IEnumerable<int> passiveIds)
        {
            const int windupFlow = 982001, settleFlow = 982002;
            Assert.True(configs.TryGetDto<SkillDTO>(skillId, out var skill));
            skill.PreCastFlowId = windupFlow;
            skill.CastFlowId = settleFlow;
            skill.LevelTableId = 0;
            skill.RequiredTargetQueryId = 0;
            skill.AllowCastWithoutTarget = true;
            var tables = new Dictionary<Type, Array>
            {
                [typeof(SkillDTO)] = new[] { skill },
                [typeof(PassiveSkillDTO)] = passiveIds.Select(configs.GetDto<PassiveSkillDTO>).ToArray(),
                [typeof(SkillFlowDTO)] = new[]
                {
                    new SkillFlowDTO { Id = windupFlow, Phases =
                    [
                        new SkillPhaseDTO { Type = (int)SkillPhaseType.Economy, PhaseId = "reserve",
                            Economy = new SkillEconomyPhaseDTO { Operation = (int)SkillEconomyOperation.ReserveCast,
                                ResourceType = (int)ResourceType.Mana, ResourceAmount = 10,
                                UseResolvedResourceCost = false, ChargeCost = 0, MaxCharges = 0,
                                RequireExplicitCommit = true, StartSkillCooldown = true, SkillCooldownMs = 500,
                                UseResolvedSkillCooldown = false } },
                        new SkillPhaseDTO { Type = (int)SkillPhaseType.CommitPoint, PhaseId = "commit",
                            CommitPoint = new SkillCommitPointPhaseDTO { RequireEconomyReservation = true } },
                        new SkillPhaseDTO { Type = (int)SkillPhaseType.Delay, PhaseId = "wait",
                            Delay = new SkillDelayPhaseDTO { DelayMs = 250 } },
                    ] },
                    new SkillFlowDTO { Id = settleFlow, Phases =
                    [
                        new SkillPhaseDTO { Type = (int)SkillPhaseType.Delay, PhaseId = "finish",
                            Delay = new SkillDelayPhaseDTO { DelayMs = 1 } },
                    ] },
                },
            };
            if (intervalFixture != null) tables.Add(typeof(ContinuousProcessDTO), new[] { intervalFixture });
            var reload = configs.ReloadFromDtoArrays(tables, strict: false);
            Assert.True(reload.Succeeded, reload.Error);
        }

        internal LocalStateSyncBattleCastObservation CaptureObservation()
        {
            var owner = Read();
            return new LocalStateSyncBattleCastObservation(Tick, new LocalStateSyncCastEconomy(owner.Mana,
                new LocalStateSyncCastSlot(_firstSlot, owner.FirstSkill, Slot(_firstSlot).Level, owner.FirstEnd, owner.FirstDuration),
                new LocalStateSyncCastSlot(_secondSlot, owner.SecondSkill, Slot(_secondSlot).Level, owner.SecondEnd, owner.SecondDuration)),
                owner.Position, rotation: _movement ? _actor.transform.Value.Rotation : null);
        }

        internal OwnerState Read() => new(Tick, _actor.resourceContainer.Value.Map[ResourceType.Mana].Current.RawValue,
            Slot(_firstSlot).SkillId, Slot(_firstSlot).CooldownEndTimeMs, Slot(_firstSlot).CooldownDurationMs,
            Slot(_secondSlot).SkillId, Slot(_secondSlot).CooldownEndTimeMs, Slot(_secondSlot).CooldownDurationMs,
            _actor.transform.Value.Position);

        private ActiveSkillRuntime Slot(int slot) => _actor.skillLoadout.ActiveSkills[slot - 1];

        public void Dispose() => _world.Dispose();
    }
}
