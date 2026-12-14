#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.Ability.Config;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Extensions.Moba.CreateWorld;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World.Services;
using AbilityKit.Ability.World.Services.Attributes;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.View.Config;
using AbilityKit.Demo.Moba.Worlds.Blueprints;
using AbilityKit.Game.Battle.Moba.Config;
using AbilityKit.Game.Battle.Testing;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using AbilityKit.Scenario;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// 在隔离的 MOBA 本地世界固定步进，将用例执行结果采样为表现时间线。
    /// </summary>
    internal static partial class MobaBattleScenarioCapture
    {
        internal sealed class Result
        {
            internal readonly PreviewTimeline<BattlePresentationFrame> Timeline;
            internal readonly IReadOnlyList<string> InputRejections;
            internal readonly RollbackPreview Rollback;
            internal readonly BattleDiagnosticEventTrackSnapshot Observations;
            internal readonly IReadOnlyList<(BattleDiagnosticDefinitionKind Kind, int Id)> CaseObjects;
            internal readonly string FlowRevision;
            internal readonly TestScenario Scenario;
            internal readonly IReadOnlyCollection<int> HfsmRequestRules;
            internal readonly IReadOnlyDictionary<int, string> QueryRevisions;

            internal Result(PreviewTimeline<BattlePresentationFrame> timeline, IReadOnlyList<string> inputRejections,
                RollbackPreview rollback = null, BattleDiagnosticEventTrackSnapshot observations = null,
                IReadOnlyList<(BattleDiagnosticDefinitionKind Kind, int Id)> caseObjects = null, string flowRevision = null,
                TestScenario scenario = null, IReadOnlyCollection<int> hfsmRequestRules = null,
                IReadOnlyDictionary<int, string> queryRevisions = null)
            {
                Timeline = timeline;
                InputRejections = inputRejections;
                Rollback = rollback;
                Observations = observations;
                CaseObjects = caseObjects ?? Array.Empty<(BattleDiagnosticDefinitionKind, int)>();
                FlowRevision = flowRevision;
                Scenario = scenario;
                HfsmRequestRules = hfsmRequestRules ?? Array.Empty<int>();
                QueryRevisions = queryRevisions ?? new Dictionary<int, string>();
            }
        }

        internal static Result Capture(TestScenario scenario, MobaConfigDatabase configs, int focusedActiveSkillId = 0,
            ITextAssetLoader resourceLoader = null)
            => CaptureLocal(scenario, configs, focusedActiveSkillId, resourceLoader: resourceLoader);

        private static Result CaptureLocal(TestScenario scenario, MobaConfigDatabase configs, int focusedActiveSkillId,
            BuffPreviewProbe buffPreview = null, ITextAssetLoader resourceLoader = null)
        {
            MobaBattleScenarioPlayback.Validate(scenario);
            var execution = scenario.ResolveExecution();
            var players = MobaBattleScenarioPlayback.BuildPlayerIds(scenario);
            using var world = CreateWorld(scenario, configs, players, execution.TickRate, resourceLoader);
            var flowRevision = focusedActiveSkillId > 0
                ? MobaSkillFlowRevision.FromLoaded(world.Services.Resolve<MobaConfigDatabase>(), focusedActiveSkillId)
                : null;
            var registry = world.Services.Resolve<MobaActorRegistry>();
            var playerMap = world.Services.Resolve<MobaPlayerActorMapService>();
            var inputs = world.Services.Resolve<MobaInputCoordinator>();
            var clock = (FrameTime)world.Services.Resolve<IFrameTime>();
            var actorIds = ResolveActorIds(players, playerMap);
            var sample = CreateSampler(world);
            MobaBattleScenarioPlayback.ApplyPreviewSetup(scenario, registry, actorIds, configs);

            var frames = new List<BattlePresentationFrame>();
            var inputRejections = new List<string>();
            var delta = 1f / execution.TickRate;
            var frame = 0;
            var budget = ToFrames(execution.MaxDurationMs) + 1;
            buffPreview?.Bind(world.Services.Resolve<MobaBuffService>(), registry, actorIds);
            CaptureFrame();
            var schedule = MobaBattleScenarioFrameInputs.CompileTimeline(scenario, out var scheduled);
            foreach (var pair in schedule)
            {
                var step = pair.Value;
                AdvanceTo(pair.Key - 1);
                var index = new FrameIndex(pair.Key);
                var command = MobaBattleScenarioPlayback.CreatePreviewInput(step, players[step.ActorAlias], actorIds, index.Value);
                clock.StepTo(index, delta);
                var result = inputs.TrySubmitWithCommandResults(index, new[] { command }, (_, outcome) =>
                {
                    if (!outcome.Succeeded)
                        inputRejections.Add($"{step.Action} frame={pair.Key}：{outcome.FailureCode} {outcome.Message}");
                });
                if (!result.Succeeded)
                    throw new InvalidOperationException($"预览输入未提交：{step.Action} frame={pair.Key}，{result.Message}");
                Tick();
            }
            if (execution.EndCondition.Kind == TestEndConditionKinds.Duration)
                scheduled = Math.Max(scheduled, ToFrames(execution.EndCondition.DurationMs));
            AdvanceTo(scheduled + ToFrames(execution.SettleDurationMs));
            var observations = world.Services.TryResolve<MobaBattleDiagnosticEventCollector>(out var diagnostics) &&
                diagnostics.IsEnabled(BattleDiagnosticEventChannel.Skill) &&
                diagnostics.IsEnabled(BattleDiagnosticEventChannel.Buff) &&
                diagnostics.IsEnabled(BattleDiagnosticEventChannel.TemporaryEntity)
                ? diagnostics.Store.CaptureEventSnapshot() : null;
            return new Result(new PreviewTimeline<BattlePresentationFrame>(execution.TickRate, frames), inputRejections.AsReadOnly(),
                observations: observations, caseObjects: DescribeCaseObjects(scenario.Expectations as MobaBattleScenarioAssertions),
                flowRevision: flowRevision, scenario: scenario, hfsmRequestRules: ReadHfsmRequestRules(),
                queryRevisions: ReadQueryRevisions());

            IReadOnlyDictionary<int, string> ReadQueryRevisions()
            {
                var revisions = new Dictionary<int, string>();
                if (focusedActiveSkillId <= 0 || observations == null) return revisions;
                var loaded = world.Services.Resolve<MobaConfigDatabase>();
                using var sha = SHA256.Create();
                foreach (var id in observations.Events.Where(item => item.Kind == BattleDiagnosticEventKind.TargetSearch)
                    .Select(item => item.ConfigId).Where(id => id > 0).Distinct())
                {
                    if (!loaded.TryGetSearchQueryTemplate(id, out var template) || template == null) continue;
                    var normalized = JsonConvert.SerializeObject(template, Formatting.None);
                    revisions[id] = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(normalized))).Replace("-", "");
                }
                return revisions;
            }

            IReadOnlyCollection<int> ReadHfsmRequestRules()
            {
                if (focusedActiveSkillId <= 0 || observations == null ||
                    !world.Services.TryResolve<TriggerPlanJsonDatabase>(out var rules)) return Array.Empty<int>();
                var actionId = TriggeringConstants.GetActionId(TriggeringConstants.Actions.SetHfsmParameter);
                return observations.Events.Where(item => item.Kind == BattleDiagnosticEventKind.TriggerAnalysis)
                    .Select(item => item.Payload.TryGetTriggerAnalysis(out var trigger) ? trigger.TriggerId : 0)
                    .Where(id => id > 0).Distinct()
                    .Where(id => rules.TryGetRecordByTriggerId(id, out var rule) && (rule.ExecutionRoot switch
                    {
                        null => rule.Plan.Actions?.Any(action => action.Id.Value == actionId.Value) == true,
                        ActionCallTriggerPlanExecutable call => IsHfsmAction(call),
                        SequenceTriggerPlanExecutable sequence => sequence.Children.OfType<ActionCallTriggerPlanExecutable>().Any(IsHfsmAction),
                        _ => false
                    })).ToArray();

                bool IsHfsmAction(ActionCallTriggerPlanExecutable call) => call.Action.Id.Value == actionId.Value;
            }

            int ToFrames(int milliseconds) => (int)Math.Ceiling(milliseconds * (double)execution.TickRate / 1000);

            void AdvanceTo(int target)
            {
                if (target > budget) throw new InvalidOperationException("预览时间线超过用例运行上限。");
                while (frame < target)
                {
                    clock.StepTo(new FrameIndex(frame + 1), delta);
                    Tick();
                }
            }

            void Tick()
            {
                if (frame == budget) throw new InvalidOperationException("预览时间线超过用例运行上限。");
                buffPreview?.Step(frame + 1);
                world.Tick(delta);
                frame++;
                CaptureFrame();
            }

            void CaptureFrame()
            {
                frames.Add(sample(new FrameIndex(frame)));
                buffPreview?.Observe();
            }
        }

        private static (BattleDiagnosticDefinitionKind Kind, int Id)[] DescribeCaseObjects(MobaBattleScenarioAssertions assertions) =>
            assertions?.MustContain.Where(item => item.ConfigId > 0 && item.MinCount > 0)
                .Select(item => (Kind: item.Kind switch
                {
                    "BuffApply" => BattleDiagnosticDefinitionKind.Buff,
                    "AreaSpawn" => BattleDiagnosticDefinitionKind.Area,
                    _ => BattleDiagnosticDefinitionKind.Unknown
                }, Id: item.ConfigId))
                .Where(key => key.Kind != BattleDiagnosticDefinitionKind.Unknown).Distinct().ToArray();

        private static Dictionary<string, int> ResolveActorIds(IReadOnlyDictionary<string, PlayerId> players,
            MobaPlayerActorMapService playerMap) => players.ToDictionary(pair => pair.Key, pair =>
                playerMap.TryGetActorId(pair.Value, out var actorId) && actorId > 0
                    ? actorId : throw new InvalidOperationException($"预览角色未装配：{pair.Key}"));

        private static Func<FrameIndex, BattlePresentationFrame> CreateSampler(EntitasWorld world, bool captureCharges = false)
        {
            var registry = world.Services.Resolve<MobaActorRegistry>();
            var projection = world.Services.Resolve<IActorProjectionProducer>();
            var cues = world.Services.Resolve<MobaPresentationCueSnapshotService>();
            var actions = world.Services.Resolve<MobaCharacterActionSnapshotService>();
            var projectiles = world.Services.Resolve<MobaProjectileEventSnapshotService>();
            var despawns = world.Services.Resolve<MobaActorDespawnSnapshotService>();
            var buffer = new List<ActorProjectionData>();
            var clock = captureCharges ? world.Services.Resolve<IFrameTime>() : null;
            var charges = captureCharges ? new List<BattlePresentationFrame.ChargeSample>() : null;
            var chargeCopy = captureCharges ? new ActiveSkillRuntime() : null;
            return index =>
            {
                projection.ExtractAll(buffer);
                charges?.Clear();
                var nowMs = MobaSkillRuntimeAccess.GetCurrentTimeMs(clock);
                var actors = buffer.Count == 0
                    ? Array.Empty<BattlePresentationFrame.ActorSample>()
                    : new BattlePresentationFrame.ActorSample[buffer.Count];
                for (var actorIndex = 0; actorIndex < actors.Length; actorIndex++)
                {
                    var data = buffer[actorIndex];
                    var exists = registry.TryGet(data.ActorId, out var entity);
                    var action = exists && entity.hasCharacterHfsm
                        ? entity.characterHfsm.Runtime.Action : default;
                    actors[actorIndex] = new BattlePresentationFrame.ActorSample(data, action);
                    if (captureCharges && exists && entity.hasSkillLoadout && entity.skillLoadout.ActiveSkills is { } skills)
                        for (var slotIndex = 0; slotIndex < skills.Length; slotIndex++)
                        {
                            var skill = skills[slotIndex];
                            if (skill == null || skill.MaxCharges <= 1) continue;
                            chargeCopy.MaxCharges = skill.MaxCharges;
                            chargeCopy.CurrentCharges = skill.CurrentCharges;
                            chargeCopy.ChargeRecoveryMs = skill.ChargeRecoveryMs;
                            chargeCopy.NextChargeRecoveryTimeMs = skill.NextChargeRecoveryTimeMs;
                            MobaSkillEconomyService.RefreshCharges(chargeCopy, nowMs);
                            charges.Add(new BattlePresentationFrame.ChargeSample(data.ActorId, skill.ResolveSlot(slotIndex),
                                chargeCopy.CurrentCharges, chargeCopy.MaxCharges,
                                Math.Max(0L, chargeCopy.NextChargeRecoveryTimeMs - nowMs)));
                        }
                }

                return new BattlePresentationFrame(actors,
                    actions.TryGetSnapshot(index, out var actionSnapshot) &&
                    CharacterActionSnapshotCodec.TryDecode(actionSnapshot.Payload, out var actionUpdates)
                        ? actionUpdates : Array.Empty<CharacterActionData>(),
                    cues.TryGetSnapshot(index, out var cueSnapshot)
                        ? MobaPresentationCueSnapshotCodec.Deserialize(cueSnapshot.Payload) : Array.Empty<MobaPresentationCueSnapshotEntry>(),
                    projectiles.TryGetSnapshot(index, out var projectileSnapshot)
                        ? MobaProjectileEventSnapshotCodec.Deserialize(projectileSnapshot.Payload) : Array.Empty<MobaProjectileEventSnapshotEntry>(),
                    despawns.TryGetSnapshot(index, out var despawnSnapshot)
                        ? MobaActorDespawnSnapshotCodec.Deserialize(despawnSnapshot.Payload) : Array.Empty<MobaActorDespawnSnapshotEntry>(),
                    charges?.ToArray());
            };
        }

        private static EntitasWorld CreateWorld(TestScenario scenario, MobaConfigDatabase configs,
            IReadOnlyDictionary<string, PlayerId> players, int tickRate, ITextAssetLoader resourceLoader)
        {
            var world = new EntitasWorld(CreateWorldOptions(scenario, configs, players, tickRate,
                MobaBattleLaunchSyncMode.StateSync, MobaBattleLaunchAuthorityMode.LocalAuthority, resourceLoader: resourceLoader));
            try
            {
                world.Initialize();
                return world;
            }
            catch
            {
                world.Dispose();
                throw;
            }
        }

        private static WorldCreateOptions CreateWorldOptions(TestScenario scenario, MobaConfigDatabase configs,
            IReadOnlyDictionary<string, PlayerId> players, int tickRate, MobaBattleLaunchSyncMode syncMode,
            MobaBattleLaunchAuthorityMode authorityMode, IWorldAuthorityFramesSource authorityFrames = null,
            ITextAssetLoader resourceLoader = null)
        {
            var id = "battle-preview-" + Guid.NewGuid().ToString("N");
            var roster = scenario.Actors.Select(actor =>
            {
                if (!MobaHeroLoadoutResolver.TryResolveHeroConfig(configs, actor.HeroId,
                        out var character, out var basicAttack, out var activeSkills, out var error))
                    throw new InvalidOperationException($"无法装配预览角色 {actor.Alias}：{error}");
                var position = actor.Position.Value;
                return new MobaPlayerLoadout(players[actor.Alias], actor.TeamId, actor.HeroId,
                    actor.AttributeTemplateId > 0 ? actor.AttributeTemplateId : character.AttributeTemplateId, 1,
                    basicAttack, actor.SkillIds.Length > 0 ? actor.SkillIds : activeSkills, 0,
                    hasSpawnPosition: 1, spawnX: position.X, spawnY: position.Y, spawnZ: position.Z, enableBrainOnSpawn: false);
            }).ToArray();
            var localPlayer = players[scenario.Actors.Single(actor => !string.IsNullOrEmpty(actor.PlayerId)).Alias];
            var launch = new MobaBattleLaunchSpec(id, id, id, MobaBattleWorldBlueprint.Type, id, localPlayer,
                mapId: 1, gameplayId: 1, ruleSetId: 0, configVersion: 0, protocolVersion: 0, randomSeed: scenario.Seed,
                tickRate: tickRate, inputDelayFrames: 0, launchMode: MobaBattleLaunchMode.ViewFastEnter,
                syncMode: syncMode, authorityMode: authorityMode,
                players: roster);
            var builder = WorldServiceContainerFactory.CreateWithAttributes(WorldServiceProfile.All,
                new[] { typeof(WorldServiceContainerFactory).Assembly, typeof(MobaWorldBootstrapModule).Assembly }, new[] { "AbilityKit" });
            var loader = resourceLoader ?? new ResourcesTextAssetLoader();
            builder.RegisterInstance<ITextAssetLoader>(loader);
            if (loader is ITextAssetDirectoryLoader directories) builder.RegisterInstance<ITextAssetDirectoryLoader>(directories);
            builder.RegisterExternalInstance(configs);
            if (authorityFrames != null) builder.RegisterInstance<IWorldAuthorityFramesSource>(authorityFrames);
            builder.AddModule(new MobaConfigWorldModule());
            builder.RegisterInstance(launch.ToWorldInitData(MobaWorldBootstrapModule.InitOpCode));
            builder.TryRegister<IFrameTime>(WorldLifetime.Singleton, _ => new FrameTime());
            var options = new WorldCreateOptions(new WorldId(id), MobaBattleWorldBlueprint.Type) { ServiceBuilder = builder };
            options.Modules.Add(new MobaGmModule(new WorldInputCommandSwitch(true,
                MobaGmCapabilities.EditActor, MobaGmCapabilities.EditOtherResources)));
            new MobaBattleWorldBlueprint().Configure(options);
            return options;
        }
    }
}
#endif
