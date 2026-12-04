using System.Reflection;
using MemoryPack;
using Newtonsoft.Json.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Projectile.Launch;
using AbilityKit.Continuous;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

public sealed partial class MobaProjectileAreaMotionCompositionTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(500, false)]
    [InlineData(1000, false)]
    [InlineData(500, true)]
    [InlineData(1000, true)]
    public void Predicted_launcher_retraction_restores_twice_and_replays_every_provider(int duration, bool stopped)
    {
        using var b = new Battle(1001, $"predicted-launcher-{duration}-{stopped}");
        b.VerifyPredictedLauncherRetraction(duration, stopped, output);
    }

    [Theory]
    [InlineData("missing-birth")]
    [InlineData("duplicate-birth")]
    [InlineData("birth-frame")]
    [InlineData("payload-version")]
    [InlineData("identity")]
    [InlineData("trimmed")]
    [InlineData("epoch")]
    [InlineData("order")]
    [InlineData("kind")]
    [InlineData("active-bullets")]
    [InlineData("schedule")]
    [InlineData("config")]
    [InlineData("source")]
    [InlineData("source-owner")]
    [InlineData("runtime-generation")]
    [InlineData("retain")]
    [InlineData("missing-link")]
    [InlineData("target-link")]
    [InlineData("target-physical")]
    public void Predicted_launcher_rejects_incomplete_proof_before_any_import(string defect)
    {
        using var b = new Battle(1001, "predicted-launcher-invalid-" + defect);
        b.VerifyInvalidPredictedLauncher(defect);
    }

    [Theory]
    [InlineData(0, ContinuousEndReason.Interrupted)]
    [InlineData(500, ContinuousEndReason.Interrupted)]
    [InlineData(500, ContinuousEndReason.Completed)]
    [InlineData(1000, ContinuousEndReason.CleanedUp)]
    public void Ended_launch_controller_restores_its_cleaned_launcher_without_restarting(int durationMs, ContinuousEndReason reason)
    {
        using var b = new Battle(1001, "ended-launch-" + durationMs + "-" + reason);
        b.SpawnTestRepeatLauncher(durationMs: durationMs, endPipeline: true);
        b.VerifyEndedLauncherReplay(reason, output);
    }

    [Theory]
    [InlineData("missing-tombstone")]
    [InlineData("wrong-kind")]
    [InlineData("entity-version")]
    [InlineData("payload-version")]
    [InlineData("command-frame")]
    [InlineData("trimmed-journal")]
    [InlineData("old-command-key")]
    [InlineData("old-lifecycle-version")]
    [InlineData("unknown-extra")]
    [InlineData("launcher-component")]
    [InlineData("active-bullets")]
    [InlineData("missing-link")]
    [InlineData("link-source")]
    [InlineData("missing-retain")]
    [InlineData("parent-runtime")]
    [InlineData("parent-context")]
    [InlineData("missing-continuous")]
    [InlineData("continuous-identity")]
    [InlineData("pipeline-identity")]
    [InlineData("result-schedule")]
    [InlineData("result-end-time")]
    [InlineData("non-finite-request")]
    [InlineData("missing-request-field")]
    [InlineData("sequence-type")]
    [InlineData("missing-request-payload")]
    public void Cleaned_launcher_rejects_incomplete_recovery_evidence_without_any_import(string defect)
    {
        using var b = new Battle(1001, "launcher-invalid-" + defect);
        b.SpawnTestRepeatLauncher(durationMs: 0, endPipeline: true);
        b.VerifyInvalidLauncherEvidence(defect);
    }

    [Fact]
    public void Launcher_cleanup_without_rollback_does_not_create_a_command_journal()
    {
        using var b = new Battle(1001, "launcher-without-rollback", enableRollback: false);
        b.SpawnTestRepeatLauncher(durationMs: 0, endPipeline: true);
        b.VerifyCleanupWithoutRollback();
    }

    [Theory]
    [InlineData("future-end")]
    [InlineData("future-schedule")]
    [InlineData("missing-frame-clock")]
    [InlineData("link-source")]
    [InlineData("missing-retain")]
    [InlineData("parent-runtime")]
    [InlineData("active-bullets")]
    [InlineData("launcher-config")]
    public void Stopped_launcher_rejects_incomplete_target_state_without_any_import(string defect)
    {
        using var b = new Battle(1001, "stopped-launcher-invalid-" + defect);
        b.SpawnTestRepeatLauncher(durationMs: 500, endPipeline: true);
        b.VerifyInvalidLauncherEvidence(defect, stopped: true);
    }

    private sealed partial class Battle
    {
        public void VerifyPredictedLauncherRetraction(int duration, bool stopped,
            Xunit.Abstractions.ITestOutputHelper output)
        {
            var time = Services.Resolve<IFrameTime>();
            var checkpoint = Frame;
            var notifications = 0;
            var beforeRestore = 0;
            var checkpointJournal = ReadActorJournal();
            var journals = new List<string[]>();
            var visits = 0;
            using var observer = ObserveProjectileSpawns(_ => notifications++, _ => notifications++, (_, _) => notifications++);
            var action = new FrameAction(() =>
            {
                if (time.Frame.Value == checkpoint + 1)
                    SpawnTestRepeatLauncher(durationMs: duration, endPipeline: true,
                        bulletsPerShot: duration == 0 ? 1 : 2, fanAngleDeg: duration == 0 ? 0 : 30);
                if (stopped && time.Frame.Value == checkpoint + 3)
                {
                    var manager = Services.Resolve<MobaContinuousManager>();
                    Assert.True(manager.TryEnd(Assert.Single(manager.GetAllContinuous().OfType<MobaProjectileLaunchContinuous>()),
                        ContinuousEndReason.Interrupted));
                }
            });
            var systems = (IList<Entitas.IExecuteSystem>)typeof(Entitas.Systems)
                .GetField("_executeSystems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(World.Systems)!;
            systems.Insert(0, action);
            VerifyReplay(5, output, restored: () =>
            {
                Assert.Equal(beforeRestore, notifications);
                Assert.Equal(checkpointJournal, ReadActorJournal());
                Assert.False(HasLauncher());
                Assert.Empty(Services.Resolve<MobaContinuousManager>().GetAllContinuous().OfType<MobaProjectileLaunchContinuous>());
                Assert.Empty(Services.Resolve<MobaProjectileLinkService>().CaptureRollbackState().Projectiles);
                Assert.Empty(ProjectileRollbackProvider.ReadScheduleSnapshot(
                    Services.Resolve<IProjectileService>().ExportRollback(new(Frame)), new(Frame)));
            }, frameResult: index =>
            {
                beforeRestore = notifications;
                if (visits++ < 5)
                {
                    journals.Add(ReadActorJournal());
                    if (index == 0)
                    {
                        Directory.CreateDirectory(artifactDirectory);
                        File.WriteAllText(Path.Combine(artifactDirectory, "launcher-birth-proof.json"),
                            System.Text.Json.JsonSerializer.Serialize(new
                            {
                                checkpoint, currentFrame = Frame, journal = ReadActorJournal(),
                                providers = rollback.Capture(new(Frame)).Entries.Select(p => new { p.Key, payload = Convert.ToBase64String(p.Payload) })
                            }));
                    }
                }
                else Assert.Equal(journals[index], ReadActorJournal());
            }, saveArtifacts: false);
            Assert.True(notifications > 0);
            if (stopped)
                Assert.Empty(Services.Resolve<MobaContinuousManager>().GetAllContinuous().OfType<MobaProjectileLaunchContinuous>());
            Until(() => !HasLauncher());
            Setup.Tick(1);
            Assert.Empty(Services.Resolve<MobaProjectileLinkService>().CaptureRollbackState().Projectiles);
        }

        public void VerifyInvalidPredictedLauncher(string defect)
        {
            var checkpoint = rollback.Capture(new(Frame));
            Setup.Tick(1);
            SpawnTestRepeatLauncher(durationMs: 1000, endPipeline: true);
            Setup.Tick(2);
            var links = Services.Resolve<MobaProjectileLinkService>();
            var state = links.CaptureRollbackState();
            var launcher = Assert.Single(state.Launchers);
            var actor = Actor(launcher.ActorId);
            Assert.True(Services.Resolve<MobaEntityManager>().TryGetActorRollbackCommands(out var commands));
            var records = (List<RollbackCommandRecord>)typeof(CommandRollbackLog)
                .GetField("_entries", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(commands.Log)!;
            var index = records.FindIndex(r => r.CommandType == MobaActorRollbackCommandRuntime.DestroyCreatedActorCommand &&
                MemoryPackSerializer.Deserialize<MobaActorRollbackIdPayload>(r.Payload.ToArray()).ActorId == launcher.ActorId);
            Assert.True(index >= 0);
            var record = records[index];
            var invalid = checkpoint;
            void Replace(int key, byte[] payload) => invalid = new(checkpoint.Version, checkpoint.Frame,
                invalid.Entries.Select(p => p.Key == key ? new WorldRollbackSnapshotEntry(key, payload) : p).ToArray());
            switch (defect)
            {
                case "missing-birth": records.RemoveAt(index); break;
                case "duplicate-birth":
                    commands.Log.Record(new(Frame), record.CommandType, record.PayloadVersion, record.Payload.ToArray()); break;
                case "birth-frame":
                case "payload-version":
                    records[index] = (RollbackCommandRecord)Activator.CreateInstance(typeof(RollbackCommandRecord),
                        BindingFlags.Instance | BindingFlags.NonPublic, null, new object[]
                        {
                            defect == "birth-frame" ? checkpoint.Frame : record.Frame, record.Order, record.CommandType,
                            record.PayloadVersion + (defect == "payload-version" ? 1 : 0), record.Payload.ToArray()
                        }, null)!;
                    break;
                case "identity": Services.Resolve<MobaActorRegistry>().ForgetActorBirth(launcher.ActorId); break;
                case "source-owner":
                case "runtime-generation":
                    var source = launcher.Source;
                    var handle = source.SkillRuntimeHandle;
                    var badSource = new ProjectileSourceContext(source.SourceActorId, source.InitialTargetActorId,
                        source.ProjectileConfigId, source.SourceContextId, source.RootContextId,
                        source.OwnerContextId + (defect == "source-owner" ? 1 : 0),
                        defect == "runtime-generation" ? new MobaSkillCastRuntimeHandle(handle.RuntimeId, handle.Generation + 1, handle.RootContextId) : handle,
                        source.Origin);
                    links.RestoreRollbackState(new(state.Projectiles, state.Retired,
                        new[] { new MobaProjectileLauncherLinkRollbackEntry(launcher.ActorId, badSource, launcher.Retain) }));
                    break;
                case "trimmed": commands.Log.TrimBefore(new(Frame + 1)); break;
                case "epoch":
                    var original = CommandJournalCheckpointCodec.Decode(checkpoint.Entries.Single(p => p.Key == commands.StateProvider.Key).Payload);
                    Replace(commands.StateProvider.Key, CommandJournalCheckpointCodec.Encode(new(original.Version, original.Epoch + 1, original.NextOrder)));
                    break;
                case "order": Replace(commands.StateProvider.Key, commands.StateProvider.Export(new(Frame))); break;
                case "kind": actor.isFlyingProjectileTag = true; break;
                case "active-bullets": actor.projectileLauncher.ActiveBullets++; break;
                case "schedule": actor.projectileLauncher.ScheduleId++; break;
                case "config": actor.projectileLauncher.LauncherId = int.MaxValue; break;
                case "source":
                case "retain":
                case "missing-link":
                    links.RestoreRollbackState(new(state.Projectiles, state.Retired,
                        defect == "missing-link" ? Array.Empty<MobaProjectileLauncherLinkRollbackEntry>() :
                        new[] { new MobaProjectileLauncherLinkRollbackEntry(launcher.ActorId,
                            defect == "source" ? default : launcher.Source, defect == "retain" ? default : launcher.Retain) }));
                    break;
                case "target-link":
                    Replace(MobaProjectileLinkRollbackProvider.DefaultKey,
                        rollback.Capture(new(Frame)).Entries.Single(p => p.Key == MobaProjectileLinkRollbackProvider.DefaultKey).Payload);
                    break;
                case "target-physical":
                    Replace(ProjectileRollbackProvider.DefaultKey, Services.Resolve<IProjectileService>().ExportRollback(new(Frame)));
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(defect));
            }
            var live = rollback.Capture(new(Frame));
            var journal = ReadActorJournal();
            var notifications = 0;
            using var observer = ObserveProjectileSpawns(_ => notifications++, _ => notifications++, (_, _) => notifications++);
            Assert.False(rollback.TryRestore(invalid, out var rejected));
            Assert.Equal(0, rejected.ProviderCount);
            Assert.Equal(0, notifications);
            EqualState(live, rollback.Capture(new(Frame)), saveArtifacts: false);
            Assert.Equal(journal, ReadActorJournal());
        }

        public void VerifyEndedLauncherReplay(ContinuousEndReason reason, Xunit.Abstractions.ITestOutputHelper output)
        {
            Setup.Tick(1);
            var manager = Services.Resolve<MobaContinuousManager>();
            Assert.True(manager.TryEnd(Assert.Single(manager.GetAllContinuous().OfType<MobaProjectileLaunchContinuous>()), reason));
            Setup.Tick(1);
            Until(() => !manager.GetAllContinuous().OfType<MobaProjectileLaunchContinuous>().Any());
            var links = Services.Resolve<MobaProjectileLinkService>();
            var launcher = Assert.Single(links.CaptureRollbackState().Launchers);
            Assert.True(Actor(launcher.ActorId).projectileLauncher.ActiveBullets > 0);
            Assert.Equal(0, Actor(launcher.ActorId).projectileLauncher.ScheduleId);
            var notifications = 0;
            var beforeRestoreNotifications = 0;
            using var observer = ObserveProjectileSpawns(_ => notifications++, _ => notifications++, (_, _) => notifications++);
            VerifyReplay(100, output, restored: () =>
            {
                Assert.Equal(beforeRestoreNotifications, notifications);
                var restored = Assert.Single(links.CaptureRollbackState().Launchers);
                Assert.Equal(launcher.ActorId, restored.ActorId);
                Assert.Equal(launcher.Source, restored.Source);
                Assert.Equal(launcher.Retain, restored.Retain);
                Assert.Empty(manager.GetAllContinuous().OfType<MobaProjectileLaunchContinuous>());
            }, frameResult: _ => beforeRestoreNotifications = notifications, saveArtifacts: false);
            Assert.False(HasLauncher());
            Assert.Empty(links.CaptureRollbackState().Projectiles);
            Assert.False(Services.Resolve<MobaSkillCastRuntimeService>().TryGet(launcher.Source.SkillRuntimeHandle, out _));
            Assert.True(notifications > 0);
        }

        private string[] ReadActorJournal()
        {
            Assert.True(Services.Resolve<MobaEntityManager>().TryGetActorRollbackCommands(out var commands));
            return Enumerable.Range(0, commands.Log.Count).Select(i =>
            {
                var r = commands.Log.GetRecord(i);
                return $"{r.Frame.Value}:{r.Order}:{r.CommandType}:{r.PayloadVersion}:{Convert.ToHexString(r.Payload.Span)}";
            }).ToArray();
        }

        public void VerifyCleanupWithoutRollback()
        {
            var entities = Services.Resolve<MobaEntityManager>();
            Assert.False(entities.TryGetActorRollbackCommands(out _));
            var launcher = Assert.Single(Services.Resolve<MobaProjectileLinkService>().CaptureRollbackState().Launchers);
            Until(() => !HasLauncher());
            Setup.Tick(1);
            Assert.False(entities.TryGetActorRollbackCommands(out _));
            Assert.Empty(Services.Resolve<MobaProjectileLinkService>().CaptureRollbackState().Projectiles);
            Assert.False(Services.Resolve<MobaSkillCastRuntimeService>().TryGet(launcher.Source.SkillRuntimeHandle, out _));
            Assert.DoesNotContain(Services.Resolve<MobaContinuousManager>().GetAllContinuous(),
                c => c is MobaProjectileLaunchContinuous);
            Assert.Equal(0, PendingNotifications);
        }

        public void VerifyInvalidLauncherEvidence(string defect, bool stopped = false)
        {
            Setup.Tick(1);
            if (stopped && defect != "future-schedule")
            {
                var manager = Services.Resolve<MobaContinuousManager>();
                Assert.True(manager.TryEnd(Assert.Single(manager.GetAllContinuous().OfType<MobaProjectileLaunchContinuous>()),
                    ContinuousEndReason.Interrupted));
                Setup.Tick(1);
                Assert.Empty(manager.GetAllContinuous().OfType<MobaProjectileLaunchContinuous>());
            }
            var links = Services.Resolve<MobaProjectileLinkService>();
            var linkState = links.CaptureRollbackState();
            var launcher = Assert.Single(linkState.Launchers);
            var checkpoint = rollback.Capture(new(Frame));
            var invalid = checkpoint;
            void Replace(int key, byte[] payload) => invalid = new(checkpoint.Version, checkpoint.Frame,
                invalid.Entries.Select(p => p.Key == key ? new WorldRollbackSnapshotEntry(key, payload) : p).ToArray());
            var lifecycle = MobaSkillLifecycleCheckpointCodec.Decode<MobaSkillLifecycleCheckpoint>(checkpoint.Entries
                .Single(p => p.Key == MobaSkillLifecycleRollbackProvider.DefaultKey).Payload);
            var localSection = lifecycle.Sections.Single(s => s.Name == "continuous-local");
            var order = MobaSkillLifecycleCheckpointCodec.Decode<MobaContinuousLocalCheckpoint[]>(localSection.Payload);
            var continuous = order.SingleOrDefault(c => c.Type == typeof(MobaProjectileLaunchContinuous).FullName);
            var launch = continuous?.ProjectileLaunch;
            if (!stopped) Assert.NotNull(launch);
            var skillsSection = lifecycle.Sections.Single(s => s.Name == "skill-runtime");
            var localSkills = MemoryPackSerializer.Deserialize<MobaSkillRuntimeLocalRollbackPayload>(skillsSection.Payload);
            var skills = MemoryPackSerializer.Deserialize<MobaSkillRuntimeRollbackPayload>(localSkills.RuntimeState);
            switch (defect)
            {
                case "old-lifecycle-version": lifecycle.Version = 4; break;
                case "launcher-component":
                case "active-bullets":
                case "future-end":
                case "launcher-config":
                case "future-schedule":
                    var actor = Actor(launcher.ActorId);
                    var fields = actor.projectileLauncher;
                    var end = fields.EndTimeMs;
                    var active = fields.ActiveBullets;
                    var config = fields.LauncherId;
                    var schedule = fields.ScheduleId;
                    if (defect == "active-bullets") fields.ActiveBullets++;
                    else if (defect == "future-end") fields.EndTimeMs = long.MaxValue;
                    else if (defect == "launcher-config") fields.LauncherId = int.MaxValue;
                    else if (defect == "future-schedule")
                    {
                        Assert.NotEmpty(ProjectileRollbackProvider.ReadScheduleSnapshot(checkpoint.Entries
                            .Single(p => p.Key == ProjectileRollbackProvider.DefaultKey).Payload, checkpoint.Frame));
                        fields.ScheduleId = 0;
                        fields.EndTimeMs = 0;
                        order = order.Where(c => c != continuous).ToArray();
                    }
                    else fields.EndTimeMs++;
                    Replace(MobaEntitasComponentRollbackProvider.DefaultKey,
                        rollback.Capture(new(Frame)).Entries.Single(p => p.Key == MobaEntitasComponentRollbackProvider.DefaultKey).Payload);
                    fields.EndTimeMs = end;
                    fields.ActiveBullets = active;
                    fields.LauncherId = config;
                    fields.ScheduleId = schedule;
                    break;
                case "missing-frame-clock":
                    invalid = new(checkpoint.Version, checkpoint.Frame,
                        invalid.Entries.Where(p => p.Key != FrameTimeRollbackStateProvider.DefaultKey).ToArray());
                    break;
                case "missing-link":
                case "link-source":
                    var isolated = new MobaProjectileLinkService();
                    var source = launcher.Source;
                    var wrongSource = new ProjectileSourceContext(source.SourceActorId, source.InitialTargetActorId,
                        source.ProjectileConfigId, source.SourceContextId, source.RootContextId, source.OwnerContextId + 1,
                        source.SkillRuntimeHandle, source.Origin);
                    isolated.RestoreRollbackState(new(linkState.Projectiles, linkState.Retired,
                        defect == "missing-link" ? Array.Empty<MobaProjectileLauncherLinkRollbackEntry>() :
                        new[] { new MobaProjectileLauncherLinkRollbackEntry(launcher.ActorId, wrongSource, launcher.Retain) }));
                    Replace(MobaProjectileLinkRollbackProvider.DefaultKey,
                        new MobaProjectileLinkRollbackProvider(isolated, Services.Resolve<MobaSkillCastRuntimeService>()).Export(checkpoint.Frame));
                    break;
                case "missing-retain":
                case "parent-runtime":
                    var altered = new MobaSkillRuntimeRollbackPayload(skills.Version, skills.NextRuntimeId,
                        skills.NextRetainId, skills.NextGeneration,
                        defect == "parent-runtime" ? skills.Runtimes.Where(r => r.RuntimeId != launcher.Source.SkillRuntimeHandle.RuntimeId).ToArray() : skills.Runtimes,
                        defect == "missing-retain" ? skills.Retains.Where(r => r.ChildId != launcher.ActorId ||
                            r.ChildKind != (int)MobaSkillRuntimeChildKind.ProjectileLauncher).ToArray() : skills.Retains);
                    skillsSection.Payload = MemoryPackSerializer.Serialize(new MobaSkillRuntimeLocalRollbackPayload(
                        localSkills.Version, MemoryPackSerializer.Serialize(altered), localSkills.ExecutionContextNodes,
                        localSkills.ExecutionContextNextId));
                    break;
                case "parent-context": launch.OriginParentContextId = long.MaxValue; break;
                case "missing-continuous": order = order.Where(c => c != continuous).ToArray(); break;
                case "continuous-identity": continuous.Id += ":invalid"; break;
                case "pipeline-identity": continuous.Type = typeof(SkillPipelineContinuousRuntime).FullName!; break;
                case "result-schedule": launch.ScheduleId++; break;
                case "result-end-time": launch.EndTimeMs++; break;
                case "non-finite-request": launch.DirectionX = float.NaN; break;
                case "sequence-type": launch.SequenceType = "unsupported-sequence"; break;
                case "missing-request-payload": continuous.ProjectileLaunch = null!; break;
            }
            localSection.Payload = MobaSkillLifecycleCheckpointCodec.Encode(order);
            if (defect == "missing-request-field")
            {
                var json = JArray.Parse(System.Text.Encoding.UTF8.GetString(localSection.Payload));
                ((JObject)Assert.Single(json.OfType<JObject>(), c => c["ProjectileLaunch"] is JObject)["ProjectileLaunch"]!)
                    .Property("TrackTarget")!.Remove();
                localSection.Payload = System.Text.Encoding.UTF8.GetBytes(json.ToString(Newtonsoft.Json.Formatting.None));
            }
            Replace(MobaSkillLifecycleRollbackProvider.DefaultKey, MobaSkillLifecycleCheckpointCodec.Encode(lifecycle));
            Until(() => !HasLauncher());
            Setup.Tick(1);
            Assert.DoesNotContain(Services.Resolve<MobaContinuousManager>().GetAllContinuous(), c => c is MobaProjectileLaunchContinuous);

            Assert.True(Services.Resolve<MobaEntityManager>().TryGetActorRollbackCommands(out var commands));
            var records = (List<RollbackCommandRecord>)typeof(CommandRollbackLog)
                .GetField("_entries", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(commands.Log)!;
            var index = records.FindIndex(r => r.CommandType == MobaActorRollbackCommandRuntime.RestoreDestroyedActorCommand &&
                MemoryPackSerializer.Deserialize<MobaActorRollbackTombstone>(r.Payload.ToArray()).ActorId == launcher.ActorId);
            Assert.True(index >= 0);
            var record = records[index];
            if (defect == "missing-tombstone") records.RemoveAt(index);
            else if (defect is "wrong-kind" or "entity-version" or "payload-version" or "command-frame")
            {
                var original = MemoryPackSerializer.Deserialize<MobaActorRollbackTombstone>(record.Payload.ToArray());
                var tombstone = new MobaActorRollbackTombstone(original.ActorId,
                    defect == "wrong-kind" ? MobaEntityKind.Projectile : original.Kind, original.Transform,
                    original.Team, original.MainType, original.UnitSubType, original.OwnerPlayerId,
                    original.ModelId, original.HasOwnerLink, original.OwnerActorId, original.RootOwnerActorId,
                    original.EntityVersion + (defect == "entity-version" ? 1 : 0));
                records[index] = (RollbackCommandRecord)Activator.CreateInstance(typeof(RollbackCommandRecord),
                    BindingFlags.Instance | BindingFlags.NonPublic, null, new object[]
                    {
                        defect == "command-frame" ? checkpoint.Frame : record.Frame, record.Order, record.CommandType,
                        record.PayloadVersion + (defect == "payload-version" ? 1 : 0), MemoryPackSerializer.Serialize(tombstone),
                    }, null)!;
            }
            else if (defect == "trimmed-journal") commands.Log.TrimBefore(new(Frame + 1));
            else if (defect == "unknown-extra") Spawn("unknown", 2, 150, 150);
            else if (defect == "old-command-key")
                invalid = new(checkpoint.Version, checkpoint.Frame, invalid.Entries.Select(p => p.Key == commands.StateProvider.Key
                    ? new WorldRollbackSnapshotEntry(CommandRollbackStateProvider.DefaultKey, p.Payload) : p).ToArray());

            var notifications = 0;
            using var observer = ObserveProjectileSpawns(_ => notifications++, _ => notifications++, (_, _) => notifications++);
            var live = rollback.Capture(new(Frame));
            var journal = records.Select(r => (r.Frame.Value, r.Order, r.CommandType, r.PayloadVersion,
                Convert.ToHexString(r.Payload.Span))).ToArray();
            Assert.False(rollback.TryRestore(invalid, out var rejected));
            Assert.Equal(0, rejected.ProviderCount);
            Assert.Equal(0, notifications);
            EqualState(live, rollback.Capture(new(Frame)));
            Assert.Equal(journal, records.Select(r => (r.Frame.Value, r.Order, r.CommandType, r.PayloadVersion,
                Convert.ToHexString(r.Payload.Span))).ToArray());
        }
    }
}
