using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AbilityKit.Ability.Host;
using AbilityKit.Combat.Projectile;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Area;
using AbilityKit.Demo.Moba.Services.Behavior;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Game.Battle.Entity;
using AbilityKit.Game.Battle.Presentation.Features.Loading;
using AbilityKit.Game.Battle.View.Lib.Skill;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Flow.Battle.ViewEvents;
using AbilityKit.Modifiers;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Luban;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using BattleEnterGameSnapshotMapper = AbilityKit.Demo.Moba.Share.BattleEnterGameSnapshotMapper;
using ViewEntityWorld = AbilityKit.World.ECS.EntityWorld;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class LocalDemoHeadlessSkillReleaseTests
    {
        private const float FixedDeltaTime = 1f / 30f;

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_HotReloadVfxPreservesActiveCue()
        {
            const int vfxId = 90013001;
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.That(entry, Is.Not.Null);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 18000, "本地对局未就绪。");
            Assert.That(entry.TryGet(out BattleContext context), Is.True);
            yield return TickUntil(flow, () => IsLocalActorReady(context), 240, DescribeContextWaitFailure(context));
            Assert.That(context.Session.TryGetWorld(out var world), Is.True);

            var published = MobaLocalBattleReloadBus.PublishedFiles.Read();
            var rows = JArray.Parse(published.Vfx);
            var row = rows.Single(item => item.Value<int>("Id") == vfxId);
            var oldDuration = row.Value<int>("DurationMs");
            const int newDuration = 800;
            const float newSpeed = 2f;
            row["DurationMs"] = newDuration;
            row["Speed"] = newSpeed;
            var candidate = published.With(vfx: rows.ToString());
            var presentation = BattlePresentationSessionContext.CreateDefault();
            var isolatedPresentation = BattlePresentationSessionContext.CreateDefault(vfxDb: presentation.Resources.GetOrLoadVfxDb());
            var resources = presentation.CreateViewResources();
            var timeline = new MobaPresentationTemplateResolver(resources.GetOrLoadVfxDb());
            var manager = new ViewVfxRuntimeFactory().CreateManager(resources);
            var view = new ViewEntityWorld();
            var vfxRoot = view.Create("hot-reload-vfx-fixture");
            var spawner = new BattlePresentationCueVfxSpawner(view, manager, in vfxRoot);
            var port = new BattlePresentationCueUnityPort(null, spawner);
            var oldKey = BattlePresentationCueRequestKey.FromExternal("reload:old");
            var newKey = BattlePresentationCueRequestKey.FromExternal("reload:new");
            using var reload = new MobaLocalBattleConfigReload(world.Services, () => candidate, presentation);
            var configVersion = world.Services.Resolve<MobaConfigDatabase>().Version;
            try
            {
                var original = Cue(oldKey);
                Assert.That(Resources.Load<GameObject>(row.Value<string>("Resource")), Is.Not.Null);
                Assert.That(port.TryCreate(oldKey, in original, out var oldHandle), Is.True);
                Assert.That(spawner.TryGetLifetime(oldHandle, out var oldLife), Is.True);
                Assert.That(oldLife.Request.DurationMs, Is.EqualTo(oldDuration));
                var oldPlaybackSpeed = oldLife.Request.Playback.Speed;

                var receipt = Apply(reload, candidate);
                Assert.That(receipt.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Applied), receipt.Detail);
                Assert.That(world.Services.Resolve<MobaConfigDatabase>().Version, Is.EqualTo(configVersion));
                Assert.That(port.IsAlive(oldHandle), Is.True);
                var updated = Cue(oldKey, 1.25f);
                port.Update(oldHandle, in updated);
                Assert.That(oldLife.Request.Scale, Is.EqualTo(1.25f));
                Assert.That(oldLife.Request.DurationMs, Is.EqualTo(oldDuration));
                Assert.That(oldLife.Request.Playback.Speed, Is.EqualTo(oldPlaybackSpeed));

                var next = Cue(newKey);
                Assert.That(port.TryCreate(newKey, in next, out var newHandle), Is.True);
                Assert.That(spawner.TryGetLifetime(newHandle, out var newLife), Is.True);
                Assert.That(newLife.Request.DurationMs, Is.EqualTo(newDuration));
                Assert.That(newLife.Request.Playback.Speed, Is.EqualTo(newSpeed));
                Assert.That(timeline.TryCreateRequest(vfxId, "reload:timeline", 42, 0, 0f, out var timelineRequest), Is.True);
                Assert.That(timelineRequest.Playback.Speed, Is.EqualTo(newSpeed));
                Assert.That(timelineRequest.DurationMs, Is.EqualTo(oldDuration), "模板显式时长仍优先。");
                Assert.That(isolatedPresentation.GetSessionVfx().TryGet(vfxId, out var isolated), Is.True);
                Assert.That(isolated.DurationMs, Is.EqualTo(oldDuration));

                Assert.That(Apply(reload, candidate).Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Unchanged));
                var resource = row.Value<string>("Resource");
                row["Resource"] = "unsupported-prefab-change";
                row["DurationMs"] = 900;
                candidate = published.With(vfx: rows.ToString());
                Assert.That(Apply(reload, candidate).Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Rejected));
                row["Resource"] = resource;
                row["Speed"] = -1;
                candidate = published.With(vfx: rows.ToString());
                Assert.That(Apply(reload, candidate).Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Rejected));
                rows.Add(row.DeepClone());
                candidate = published.With(vfx: rows.ToString());
                Assert.That(Apply(reload, candidate).Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Rejected));
                candidate = published.With(presentationTemplates: "[]");
                Assert.That(Apply(reload, candidate).Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Rejected));
                Assert.That(resources.GetOrLoadVfxDb().TryGet(vfxId, out var applied), Is.True);
                Assert.That(applied.DurationMs, Is.EqualTo(newDuration));
                Assert.That(applied.Speed, Is.EqualTo(newSpeed));
            }
            finally
            {
                manager.Clear(in vfxRoot);
                vfxRoot.Destroy();
            }

            BattlePresentationCueSpawnRequest Cue(BattlePresentationCueRequestKey key, float scale = 1f) =>
                new BattlePresentationCueSpawnRequest(key, vfxId, 0, 0, 0, true, default, default, 0, scale, 0f,
                    templateId: vfxId);

            MobaLocalBattleReloadBus.Receipt Apply(MobaLocalBattleConfigReload owner, MobaLocalBattleReloadBus.PublishedFiles files)
            {
                var request = new MobaLocalBattleReloadBus.Request(System.Guid.NewGuid(), MobaLocalBattleReloadBus.SessionId, files.Revision);
                MobaLocalBattleReloadBus.Receipt? receipt = null;
                void Observe(MobaLocalBattleReloadBus.Receipt response)
                {
                    if (response.Request.Id == request.Id) receipt = response;
                }

                MobaLocalBattleReloadBus.Reported += Observe;
                try
                {
                    MobaLocalBattleReloadBus.Send(request);
                    Assert.That(receipt, Is.Null);
                    owner.BeforeTick(0);
                    Assert.That(receipt, Is.Not.Null);
                    return receipt.Value;
                }
                finally { MobaLocalBattleReloadBus.Reported -= Observe; }
            }
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_HotReloadChangesNextCastDamageFrame()
        {
            const int heroId = 3004;
            const int slot = 1;
            const int delayMs = 200;
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.That(entry, Is.Not.Null);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 18000, "本地对局未就绪。");
            Assert.That(entry.TryGet(out BattleContext context), Is.True);
            yield return TickUntil(flow, () => IsLocalActorReady(context), 240, DescribeContextWaitFailure(context));
            Assert.That(context.Session.TryGetWorld(out var world), Is.True);
            var actors = world.Services.Resolve<MobaActorRegistry>();
            var debug = new BattleLocalDebugController(() => context, () => BattleFlowDebugProvider.CurrentHud);
            Assert.That(actors.TryGet(context.LocalActorId, out var actor), Is.True);
            if (actor.skillLoadout.HeroId != heroId)
            {
                Assert.That(debug.TryReplaceHero(heroId, out var replaceMessage), Is.True, replaceMessage);
                yield return TickUntil(flow, () => actors.TryGet(context.LocalActorId, out var replacement) &&
                    replacement.hasSkillLoadout && replacement.skillLoadout.HeroId == heroId, 240, "测试英雄未就绪。");
            }

            var previousActors = actors.Entries.Select(pair => pair.Key).ToArray();
            Assert.That(debug.TrySpawnDummy(3f, 0f, out var message), Is.True, message);
            var dummy = actors.Entries.Single(pair => !previousActors.Contains(pair.Key));
            Assert.That(debug.TrySetTrainingOptions(true, true, out message), Is.True, message);
            Assert.That(world.Services.Resolve<MobaSkillLoadoutService>().TryGetSkillId(context.LocalActorId, slot, out var skillId), Is.True);
            var configs = world.Services.Resolve<MobaConfigDatabase>();
            Assert.That(configs.TryGetSkill(skillId, out var skill), Is.True);
            var published = MobaLocalBattleReloadBus.PublishedFiles.Read();
            var flows = JArray.Parse(published.Flows);
            var selectedFlow = flows.Single(row => row.Value<int>("Id") == skill.CastFlowId);
            var timeline = selectedFlow["Phases"].Single(phase => phase["Timeline"] != null)["Timeline"];
            var hit = timeline["Events"].Single();
            var previousAtMs = hit.Value<int>("AtMs");
            hit["AtMs"] = previousAtMs + delayMs;
            Assert.That(hit.Value<int>("AtMs"), Is.LessThan(timeline.Value<int>("RecoveryStartMs")));
            var candidate = published.With(flows: flows.ToString());

            var coordinator = world.Services.Resolve<SkillCastCoordinator>();
            var direction = new Vec3(1f, 0f, 0f);
            var target = dummy.Value.transform.Value.Position;
            var runtimes = world.Services.Resolve<MobaSkillCastRuntimeService>();
            var initialHealth = dummy.Value.GetMobaAttrs().Hp;
            var firstStart = context.LastFrame;
            var firstCast = coordinator.TryCastBySlot(context.LocalActorId, slot, in target, in direction, dummy.Key);
            Assert.That(firstCast.Success, Is.True, firstCast.FailReason);
            Assert.That(runtimes.Count, Is.GreaterThan(0));

            using var reload = new MobaLocalBattleConfigReload(world.Services, () => candidate);
            var request = new MobaLocalBattleReloadBus.Request(System.Guid.NewGuid(), MobaLocalBattleReloadBus.SessionId, candidate.Revision);
            MobaLocalBattleReloadBus.Receipt? receipt = null;
            void Observe(MobaLocalBattleReloadBus.Receipt response)
            {
                if (response.Request.Id == request.Id) receipt = response;
            }

            MobaLocalBattleReloadBus.Reported += Observe;
            try
            {
                MobaLocalBattleReloadBus.Send(request);
                TickOnce();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Waiting), receipt?.Detail);
                for (var frame = 0; frame < 60 && dummy.Value.GetMobaAttrs().Hp >= initialHealth; frame++) TickOnce();
                var healthAfterFirst = dummy.Value.GetMobaAttrs().Hp;
                Assert.That(healthAfterFirst, Is.LessThan(initialHealth), "在途的旧版技能没有结算伤害。");
                var oldHitFrames = context.LastFrame - firstStart;
                for (var frame = 0; frame < 120 && receipt?.Status == MobaLocalBattleReloadBus.Status.Waiting; frame++) TickOnce();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Applied), receipt?.Detail);

                var secondStart = context.LastFrame;
                var secondCast = coordinator.TryCastBySlot(context.LocalActorId, slot, in target, in direction, dummy.Key);
                Assert.That(secondCast.Success, Is.True, secondCast.FailReason);
                for (var frame = 0; frame < 60 && dummy.Value.GetMobaAttrs().Hp >= healthAfterFirst; frame++) TickOnce();
                Assert.That(dummy.Value.GetMobaAttrs().Hp, Is.LessThan(healthAfterFirst), "新版技能没有结算伤害。");
                var newHitFrames = context.LastFrame - secondStart;
                Debug.Log($"Hot reload damage: authored hit {previousAtMs}ms -> {previousAtMs + delayMs}ms; " +
                    $"actual hit {oldHitFrames} -> {newHitFrames} frames after cast.");
                Assert.That(newHitFrames - oldHitFrames, Is.InRange(5, 7));
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Observed), receipt?.Detail);
                Assert.That(context.Session.TryGetWorld(out var currentWorld) && ReferenceEquals(currentWorld, world), Is.True);
            }
            finally
            {
                MobaLocalBattleReloadBus.Reported -= Observe;
            }

            void TickOnce()
            {
                reload.BeforeTick(Time.realtimeSinceStartupAsDouble);
                FlowTick(flow, 1);
                reload.AfterTick();
            }
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_HotReloadCallableTriggerChangesNextCastDamage()
        {
            const int heroId = 3004;
            const int slot = 1;
            const int hitTriggerId = 30040211;
            const int candidateRawDamage = 300;
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.That(entry, Is.Not.Null);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 18000, "本地对局未就绪。");
            Assert.That(entry.TryGet(out BattleContext context), Is.True);
            yield return TickUntil(flow, () => IsLocalActorReady(context), 240, DescribeContextWaitFailure(context));
            Assert.That(context.Session.TryGetWorld(out var world), Is.True);
            var actors = world.Services.Resolve<MobaActorRegistry>();
            var debug = new BattleLocalDebugController(() => context, () => BattleFlowDebugProvider.CurrentHud);
            Assert.That(actors.TryGet(context.LocalActorId, out var actor), Is.True);
            if (actor.skillLoadout.HeroId != heroId)
            {
                Assert.That(debug.TryReplaceHero(heroId, out var replaceMessage), Is.True, replaceMessage);
                yield return TickUntil(flow, () => actors.TryGet(context.LocalActorId, out var replacement) &&
                    replacement.hasSkillLoadout && replacement.skillLoadout.HeroId == heroId, 240, "测试英雄未就绪。");
            }

            var previousActors = actors.Entries.Select(pair => pair.Key).ToArray();
            Assert.That(debug.TrySpawnDummy(3f, 0f, out var message), Is.True, message);
            var dummy = actors.Entries.Single(pair => !previousActors.Contains(pair.Key));
            Assert.That(debug.TrySetTrainingOptions(true, true, out message), Is.True, message);

            var published = MobaLocalBattleReloadBus.PublishedFiles.Read();
            var triggers = JObject.Parse(published.Triggers);
            var hitTrigger = triggers["Triggers"].Single(row => row.Value<int>("TriggerId") == hitTriggerId);
            var damageArgs = (JObject)hitTrigger["Actions"].Single()["Args"];
            Assert.That(damageArgs["magnitude_parameter"], Is.Not.Null);
            foreach (var arg in damageArgs.Properties().Where(arg => arg.Name.StartsWith("magnitude_", System.StringComparison.Ordinal)).ToArray())
                arg.Remove();
            damageArgs["damage_value"]["ConstValue"] = candidateRawDamage;
            var candidate = published.With(triggers: triggers.ToString());

            var coordinator = world.Services.Resolve<SkillCastCoordinator>();
            var configs = world.Services.Resolve<MobaConfigDatabase>();
            var configVersion = configs.Version;
            using var reload = new MobaLocalBattleConfigReload(world.Services, () => candidate);
            var request = new MobaLocalBattleReloadBus.Request(System.Guid.NewGuid(), MobaLocalBattleReloadBus.SessionId, candidate.Revision);
            MobaLocalBattleReloadBus.Receipt? receipt = null;
            void Observe(MobaLocalBattleReloadBus.Receipt response)
            {
                if (response.Request.Id == request.Id) receipt = response;
            }

            MobaLocalBattleReloadBus.Reported += Observe;
            try
            {
                var oldDamage = CastAndMeasureDamage();
                MobaLocalBattleReloadBus.Send(request);
                TickOnce();
                for (var frame = 0; frame < 120 && receipt?.Status == MobaLocalBattleReloadBus.Status.Waiting; frame++) TickOnce();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Applied), receipt?.Detail);
                Assert.That(configs.Version, Is.EqualTo(configVersion), "只刷新 Trigger 不应替换技能管线表。");

                var newDamage = CastAndMeasureDamage();
                Debug.Log($"Triggering hot reload #{hitTriggerId}: dummy damage {oldDamage:F3} -> {newDamage:F3} (candidate raw damage {candidateRawDamage}).");
                Assert.That(newDamage, Is.GreaterThan(oldDamage + 10f), "新命中 Trigger 未改变实际伤害。");
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Observed), receipt?.Detail);
                Assert.That(receipt?.Detail, Does.Contain(hitTriggerId.ToString()));
                Assert.That(context.Session.TryGetWorld(out var currentWorld) && ReferenceEquals(currentWorld, world), Is.True);
            }
            finally
            {
                MobaLocalBattleReloadBus.Reported -= Observe;
            }

            float CastAndMeasureDamage()
            {
                var target = dummy.Value.transform.Value.Position;
                var direction = new Vec3(1f, 0f, 0f);
                var before = dummy.Value.GetMobaAttrs().Hp;
                var cast = coordinator.TryCastBySlot(context.LocalActorId, slot, in target, in direction, dummy.Key);
                Assert.That(cast.Success, Is.True, cast.FailReason);
                for (var frame = 0; frame < 60 && dummy.Value.GetMobaAttrs().Hp >= before; frame++) TickOnce();
                var damage = before - dummy.Value.GetMobaAttrs().Hp;
                Assert.That(damage, Is.GreaterThan(0f), "投射物命中没有造成掉血。");
                return damage;
            }

            void TickOnce()
            {
                reload.BeforeTick(Time.realtimeSinceStartupAsDouble);
                FlowTick(flow, 1);
                reload.AfterTick();
            }
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_HotReloadProjectileSpeedPreservesInFlightShot()
        {
            const int heroId = 3004;
            const int slot = 1;
            const int projectileId = 32040101;
            const int shortLifetimeMs = 100;
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.That(entry, Is.Not.Null);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 18000, "本地对局未就绪。");
            Assert.That(entry.TryGet(out BattleContext context), Is.True);
            yield return TickUntil(flow, () => IsLocalActorReady(context), 240, DescribeContextWaitFailure(context));
            Assert.That(context.Session.TryGetWorld(out var world), Is.True);
            var actors = world.Services.Resolve<MobaActorRegistry>();
            var debug = new BattleLocalDebugController(() => context, () => BattleFlowDebugProvider.CurrentHud);
            Assert.That(actors.TryGet(context.LocalActorId, out var actor), Is.True);
            if (actor.skillLoadout.HeroId != heroId)
            {
                Assert.That(debug.TryReplaceHero(heroId, out var replaceMessage), Is.True, replaceMessage);
                yield return TickUntil(flow, () => actors.TryGet(context.LocalActorId, out var replacement) &&
                    replacement.hasSkillLoadout && replacement.skillLoadout.HeroId == heroId, 240, "测试英雄未就绪。");
            }

            var previousActors = actors.Entries.Select(pair => pair.Key).ToArray();
            Assert.That(debug.TrySpawnDummy(5f, 0f, out var message), Is.True, message);
            var dummy = actors.Entries.Single(pair => !previousActors.Contains(pair.Key));
            Assert.That(debug.TrySetTrainingOptions(true, true, out message), Is.True, message);
            var configs = world.Services.Resolve<MobaConfigDatabase>();
            var projectiles = (ProjectileService)world.Services.Resolve<IProjectileService>();
            var casts = world.Services.Resolve<MobaSkillCastRuntimeService>();
            var activeShots = new List<ProjectileStageState>();
            var activeAreas = new List<AreaStageState>();
            var coordinator = world.Services.Resolve<SkillCastCoordinator>();
            var published = MobaLocalBattleReloadBus.PublishedFiles.Read();
            Assert.That(configs.TryGetProjectile(projectileId, out var oldConfig), Is.True);
            var nextSpeed = oldConfig.Speed * .5f;
            var candidate = MakeCandidate(nextSpeed, published.Flows);
            using var reload = new MobaLocalBattleConfigReload(world.Services, () => candidate);
            MobaLocalBattleReloadBus.Request request = default;
            MobaLocalBattleReloadBus.Receipt? receipt = null;
            void Observe(MobaLocalBattleReloadBus.Receipt response)
            {
                if (response.Request.Id == request.Id) receipt = response;
            }

            MobaLocalBattleReloadBus.Reported += Observe;
            try
            {
                var start = context.LastFrame;
                var hp = dummy.Value.GetMobaAttrs().Hp;
                Cast();
                for (var frame = 0; frame < 30 && !HasActiveShot(); frame++) TickOnce();
                Assert.That(HasActiveShot(), Is.True, "提交刷新前应有实际在途弹体。");
                Assert.That(dummy.Value.GetMobaAttrs().Hp, Is.EqualTo(hp));
                SendCandidate();
                TickOnce();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Waiting), receipt?.Detail);
                Assert.That(configs.GetProjectile(projectileId), Is.SameAs(oldConfig));
                var oldHitFrames = WaitForDamage(hp) - start;
                for (var frame = 0; frame < 120 && receipt?.Status == MobaLocalBattleReloadBus.Status.Waiting; frame++) TickOnce();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Applied), receipt?.Detail);
                Assert.That(configs.GetProjectile(projectileId).Speed, Is.EqualTo(nextSpeed));

                start = context.LastFrame;
                hp = dummy.Value.GetMobaAttrs().Hp;
                Cast();
                var newHitFrames = WaitForDamage(hp) - start;
                Assert.That(newHitFrames, Is.GreaterThan(oldHitFrames + 2));

                var flowRows = JArray.Parse(published.Flows);
                var firstFlow = flowRows.First(row => row["Phases"].Any(phase => phase["Timeline"] != null));
                var timeline = firstFlow["Phases"].First(phase => phase["Timeline"] != null)["Timeline"];
                timeline["DurationMs"] = timeline.Value<int>("DurationMs") + 1;
                var appliedVersion = configs.Version;
                candidate = MakeCandidate(-1f, flowRows.ToString());
                SendCandidate();
                TickOnce();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Rejected), receipt?.Detail);
                Assert.That(receipt?.Detail, Does.Contain("速度"));
                Assert.That(configs.Version, Is.EqualTo(appliedVersion));
                Assert.That(configs.GetProjectile(projectileId).Speed, Is.EqualTo(nextSpeed));
                for (var frame = 0; frame < 120 && casts.Count > 0; frame++) TickOnce();

                start = context.LastFrame;
                hp = dummy.Value.GetMobaAttrs().Hp;
                Cast();
                var hitFramesAfterReject = WaitForDamage(hp) - start;
                Assert.That(hitFramesAfterReject, Is.EqualTo(newHitFrames));

                candidate = MakeCandidate(nextSpeed, published.Flows, shortLifetimeMs);
                SendCandidate();
                TickOnce();
                for (var frame = 0; frame < 120 && receipt?.Status == MobaLocalBattleReloadBus.Status.Waiting; frame++) TickOnce();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Applied), receipt?.Detail);
                Assert.That(configs.GetProjectile(projectileId).LifetimeMs, Is.EqualTo(shortLifetimeMs));

                hp = dummy.Value.GetMobaAttrs().Hp;
                Cast();
                for (var frame = 0; frame < 30 && !HasActiveShot(); frame++) TickOnce();
                Assert.That(HasActiveShot(), Is.True, "短寿命投射物应实际生成。");
                var spawnFrame = context.LastFrame;
                for (var frame = 0; frame < 10 && HasActiveShot(); frame++) TickOnce();
                Assert.That(HasActiveShot(), Is.False);
                var aliveFrames = context.LastFrame - spawnFrame;
                Assert.That(aliveFrames, Is.InRange(1, 4));
                Assert.That(dummy.Value.GetMobaAttrs().Hp, Is.EqualTo(hp), "短寿命投射物应在到达固定靶前消失。");
                Assert.That(context.Session.TryGetWorld(out var currentWorld) && ReferenceEquals(world, currentWorld), Is.True);
                Debug.Log($"Projectile hot reload #{projectileId}: speed {oldConfig.Speed} -> {nextSpeed}; " +
                    $"hit frames {oldHitFrames} -> {newHitFrames}; after rejected batch {hitFramesAfterReject}; " +
                    $"lifetime {oldConfig.LifetimeMs}ms -> {shortLifetimeMs}ms, gone after {aliveFrames} observed frames without hitting.");
            }
            finally
            {
                MobaLocalBattleReloadBus.Reported -= Observe;
            }

            bool HasActiveShot()
            {
                projectiles.CopyStageStates(activeShots, activeAreas);
                return activeShots.Any(shot => shot.TemplateId == projectileId && shot.OwnerActorId == context.LocalActorId);
            }

            void Cast()
            {
                var target = dummy.Value.transform.Value.Position;
                var direction = new Vec3(1f, 0f, 0f);
                var cast = coordinator.TryCastBySlot(context.LocalActorId, slot, in target, in direction, dummy.Key);
                Assert.That(cast.Success, Is.True, cast.FailReason);
            }

            int WaitForDamage(float hp)
            {
                for (var frame = 0; frame < 60 && dummy.Value.GetMobaAttrs().Hp >= hp; frame++) TickOnce();
                Assert.That(dummy.Value.GetMobaAttrs().Hp, Is.LessThan(hp), "投射物未命中固定靶。");
                return context.LastFrame;
            }

            MobaLocalBattleReloadBus.PublishedFiles MakeCandidate(float speed, string flowsJson, int? lifetimeMs = null) =>
                published.With(flows: flowsJson,
                    projectiles: CopyPublishedProjectileWithTuning(published.Projectiles, projectileId, speed, lifetimeMs));

            void SendCandidate()
            {
                request = new MobaLocalBattleReloadBus.Request(System.Guid.NewGuid(), MobaLocalBattleReloadBus.SessionId, candidate.Revision);
                receipt = null;
                MobaLocalBattleReloadBus.Send(request);
            }

            void TickOnce()
            {
                reload.BeforeTick(Time.realtimeSinceStartupAsDouble);
                FlowTick(flow, 1);
                reload.AfterTick();
            }
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_HotReloadBuffAndAreaWaitsForOldInstances()
        {
            const int heroId = 3004;
            const int buffId = 1;
            const int permanentBuffId = 30040000;
            const int areaId = 42040402;
            const int newBuffDuration = 300;
            const int newAreaDuration = 900;
            const float newRadius = 3.5f;

            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.That(entry, Is.Not.Null);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 18000, "本地对局未就绪。");
            Assert.That(entry.TryGet(out BattleContext context), Is.True);
            yield return TickUntil(flow, () => IsLocalActorReady(context), 240, DescribeContextWaitFailure(context));
            Assert.That(context.Session.TryGetWorld(out var world), Is.True);
            var actors = world.Services.Resolve<MobaActorRegistry>();
            var debug = new BattleLocalDebugController(() => context, () => BattleFlowDebugProvider.CurrentHud);
            Assert.That(actors.TryGet(context.LocalActorId, out var actor), Is.True);
            if (actor.skillLoadout.HeroId != heroId)
            {
                Assert.That(debug.TryReplaceHero(heroId, out var replaceMessage), Is.True, replaceMessage);
                yield return TickUntil(flow, () => actors.TryGet(context.LocalActorId, out var replacement) &&
                    replacement.hasSkillLoadout && replacement.skillLoadout.HeroId == heroId, 240, "维迦未就绪。");
            }
            Assert.That(actors.TryGet(context.LocalActorId, out var caster), Is.True);
            Assert.That(debug.TrySetTrainingOptions(true, true, out var message), Is.True, message);

            var buffs = world.Services.Resolve<MobaBuffService>();
            var areas = world.Services.Resolve<MobaAreaRuntimeService>();
            var configs = world.Services.Resolve<MobaConfigDatabase>();
            var coordinator = world.Services.Resolve<SkillCastCoordinator>();
            var areaBuffer = new List<MobaAreaRuntimeInfo>();
            var published = MobaLocalBattleReloadBus.PublishedFiles.Read();
            var candidate = published.With(buffs: CopyPublishedBuffDuration(published.Buffs, buffId, newBuffDuration),
                areas: CopyPublishedAreaTuning(published.Areas, areaId, newAreaDuration, newRadius));
            var initialVersion = configs.Version;
            using var reload = new MobaLocalBattleConfigReload(world.Services, () => candidate);
            MobaLocalBattleReloadBus.Request request = default;
            MobaLocalBattleReloadBus.Receipt? receipt = null;
            void Observe(MobaLocalBattleReloadBus.Receipt response)
            {
                if (response.Request.Id == request.Id) receipt = response;
            }

            MobaLocalBattleReloadBus.Reported += Observe;
            try
            {
                Assert.That(buffs.ApplyBuffImmediate(caster, permanentBuffId, context.LocalActorId, 0), Is.True);
                Assert.That(float.IsPositiveInfinity(FindBuff(permanentBuffId)?.Continuous?.RemainingSeconds ?? 0f), Is.True);
                var oldArea = CastAndFindArea();
                Assert.That(buffs.ApplyBuffImmediate(caster, buffId, context.LocalActorId, 0), Is.True);
                var oldBuffStart = context.LastFrame;
                var oldBuff = FindBuff(buffId);
                Assert.That(oldBuff, Is.Not.Null);
                var oldBuffSeconds = oldBuff.Continuous.RemainingSeconds;
                SendCandidate();
                TickOnce();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Waiting), receipt?.Detail);
                Assert.That(receipt?.Detail, Does.Contain($"Buff #{buffId}"));
                for (var frame = 0; frame < 150 && FindBuff(buffId) != null; frame++) TickOnce();
                Assert.That(FindBuff(buffId), Is.Null, "旧 Buff 应自然到期。");
                var oldBuffFrames = context.LastFrame - oldBuffStart;
                Assert.That(areas.TryGetArea(oldArea.AreaId, out var stillActive), Is.True);
                Assert.That(stillActive.Radius, Is.EqualTo(oldArea.Radius));
                Assert.That(configs.Version, Is.EqualTo(initialVersion), "旧 AOE 仍活动时不能提交任何表。");
                TickOnce();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Waiting), receipt?.Detail);
                Assert.That(receipt?.Detail, Does.Contain($"AOE #{areaId}"));
                for (var frame = 0; frame < 180 && areas.TryGetArea(oldArea.AreaId, out _); frame++) TickOnce();
                Assert.That(areas.TryGetArea(oldArea.AreaId, out _), Is.False);
                var oldAreaFrames = context.LastFrame - oldArea.SpawnFrame;
                for (var frame = 0; frame < 120 && receipt?.Status == MobaLocalBattleReloadBus.Status.Waiting; frame++) TickOnce();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Applied), receipt?.Detail);
                Assert.That(FindBuff(permanentBuffId), Is.Not.Null, "无关常驻 Buff 不应阻挡本次刷新。");
                Assert.That(configs.Version, Is.EqualTo(initialVersion + 1), "两个数值表应联合切换。");

                Assert.That(buffs.ApplyBuffImmediate(caster, buffId, context.LocalActorId, 0), Is.True);
                var newBuffStart = context.LastFrame;
                Assert.That(FindBuff(buffId)?.Continuous?.RemainingSeconds, Is.EqualTo(newBuffDuration / 1000f).Within(.001));
                for (var frame = 0; frame < 30 && FindBuff(buffId) != null; frame++) TickOnce();
                Assert.That(FindBuff(buffId), Is.Null);
                var newBuffFrames = context.LastFrame - newBuffStart;
                Assert.That(newBuffFrames, Is.LessThan(oldBuffFrames));
                var freshArea = CastAndFindArea();
                Assert.That(freshArea.Radius, Is.EqualTo(newRadius));
                Assert.That(freshArea.Radius, Is.Not.EqualTo(oldArea.Radius));
                for (var frame = 0; frame < 80 && areas.TryGetArea(freshArea.AreaId, out _); frame++) TickOnce();
                Assert.That(areas.TryGetArea(freshArea.AreaId, out _), Is.False);
                var newAreaFrames = context.LastFrame - freshArea.SpawnFrame;
                Assert.That(newAreaFrames, Is.LessThan(oldAreaFrames));

                var appliedVersion = configs.Version;
                candidate = candidate.With(buffs: CopyPublishedBuffDuration(candidate.Buffs, permanentBuffId, newBuffDuration));
                SendCandidate();
                TickOnce();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Rejected));
                Assert.That(receipt?.Detail, Does.Contain("常驻").And.Contain(permanentBuffId.ToString()));
                Assert.That(configs.Version, Is.EqualTo(appliedVersion));
                Assert.That(context.Session.TryGetWorld(out var currentWorld) && ReferenceEquals(world, currentWorld), Is.True);
                Debug.Log($"Buff/AOE hot reload: Buff #{buffId} {oldBuffSeconds:F3}s -> {newBuffDuration / 1000f:F3}s, " +
                    $"expiry {oldBuffFrames} -> {newBuffFrames} frames; AOE #{areaId} radius {oldArea.Radius} -> {freshArea.Radius}, " +
                    $"expiry {oldAreaFrames} -> {newAreaFrames} frames; permanent Buff #{permanentBuffId} rejected.");
            }
            finally
            {
                MobaLocalBattleReloadBus.Reported -= Observe;
            }

            BuffRuntime FindBuff(int id) => caster.hasBuffs ? caster.buffs.Active?.FirstOrDefault(buff => buff?.BuffId == id) : null;

            MobaAreaRuntimeInfo CastAndFindArea()
            {
                var target = caster.transform.Value.Position + new Vec3(2f, 0f, 0f);
                var direction = new Vec3(1f, 0f, 0f);
                var cast = coordinator.TryCastBySlot(context.LocalActorId, 3, in target, in direction, 0);
                Assert.That(cast.Success, Is.True, cast.FailReason);
                for (var frame = 0; frame < 60 && !areas.TryGetAreas(areaBuffer, context.LocalActorId, areaId); frame++) TickOnce();
                Assert.That(areas.TryGetAreas(areaBuffer, context.LocalActorId, areaId), Is.True, "维迦 E 未生成中心区域。");
                return areaBuffer.Single();
            }

            void SendCandidate()
            {
                request = new MobaLocalBattleReloadBus.Request(System.Guid.NewGuid(), MobaLocalBattleReloadBus.SessionId, candidate.Revision);
                receipt = null;
                MobaLocalBattleReloadBus.Send(request);
            }

            void TickOnce()
            {
                reload.BeforeTick(Time.realtimeSinceStartupAsDouble);
                FlowTick(flow, 1);
                reload.AfterTick();
            }
        }

        private static byte[] CopyPublishedBuffDuration(byte[] bytes, int id, int duration)
        {
            var reader = ByteBuf.Wrap(bytes);
            var count = reader.ReadSize();
            for (var index = 0; index < count; index++)
            {
                var start = reader.ReaderIndex;
                var row = new moba_luban.DRBuffs(reader);
                if (row.Id != id) continue;
                reader.ReaderIndex = start;
                reader.ReadInt();
                reader.ReadInt();
                var tagCount = reader.ReadSize();
                for (var tag = 0; tag < tagCount; tag++) reader.ReadInt();
                reader.ReadInt();
                reader.ReadInt();
                return ReplaceLubanInt(bytes, reader, row.DurationMs, duration);
            }
            throw new System.InvalidOperationException($"发布表缺少 Buff #{id}。");
        }

        private static byte[] CopyPublishedAreaTuning(byte[] bytes, int id, int duration, float radius)
        {
            var reader = ByteBuf.Wrap(bytes);
            var count = reader.ReadSize();
            for (var index = 0; index < count; index++)
            {
                var start = reader.ReaderIndex;
                var row = new moba_luban.DRAoes(reader);
                if (row.Id != id) continue;
                var oldRadius = new Luban.Serialization.ByteBuf();
                oldRadius.WriteFloat(row.Radius);
                var encoded = oldRadius.CopyData();
                var offsets = Enumerable.Range(start, reader.ReaderIndex - start - encoded.Length + 1)
                    .Where(offset => bytes.Skip(offset).Take(encoded.Length).SequenceEqual(encoded)).ToArray();
                Assert.That(offsets, Has.Length.EqualTo(1), "测试行中的旧半径值应唯一。");
                var newRadius = new Luban.Serialization.ByteBuf();
                newRadius.WriteFloat(radius);
                var copy = (byte[])bytes.Clone();
                newRadius.CopyData().CopyTo(copy, offsets[0]);
                reader.ReaderIndex = start;
                for (var field = 0; field < 4; field++) reader.ReadInt();
                return ReplaceLubanInt(copy, reader, row.DurationMs, duration);
            }
            throw new System.InvalidOperationException($"发布表缺少 AOE #{id}。");
        }

        private static byte[] ReplaceLubanInt(byte[] bytes, ByteBuf reader, int expected, int value)
        {
            var offset = reader.ReaderIndex;
            Assert.That(reader.ReadInt(), Is.EqualTo(expected));
            var encoded = new Luban.Serialization.ByteBuf();
            encoded.WriteInt(value);
            return bytes.Take(offset).Concat(encoded.CopyData()).Concat(bytes.Skip(reader.ReaderIndex)).ToArray();
        }

        private static byte[] CopyPublishedProjectileWithTuning(byte[] bytes, int id, float speed, int? lifetimeMs)
        {
            var reader = ByteBuf.Wrap(bytes);
            var count = reader.ReadSize();
            for (var index = 0; index < count; index++)
            {
                var start = reader.ReaderIndex;
                var row = new moba_luban.DRProjectiles(reader);
                if (row.Id != id) continue;
                var original = new Luban.Serialization.ByteBuf();
                original.WriteFloat(row.Speed);
                var encoded = original.CopyData();
                var matches = Enumerable.Range(start, reader.ReaderIndex - start - encoded.Length + 1)
                    .Where(offset => bytes.Skip(offset).Take(encoded.Length).SequenceEqual(encoded)).ToArray();
                Assert.That(matches, Has.Length.EqualTo(1), "测试行中原始速度的二进制值应唯一。");
                var replacement = new Luban.Serialization.ByteBuf();
                replacement.WriteFloat(speed);
                var patched = (byte[])bytes.Clone();
                replacement.CopyData().CopyTo(patched, matches[0]);
                if (lifetimeMs.HasValue)
                {
                    reader.ReaderIndex = start;
                    reader.ReadInt();
                    for (var field = 0; field < 3; field++) reader.ReadFloat();
                    for (var field = 0; field < 3; field++) reader.ReadInt();
                    var lifetimeOffset = reader.ReaderIndex;
                    Assert.That(reader.ReadInt(), Is.EqualTo(row.LifetimeMs));
                    var encodedLifetime = new Luban.Serialization.ByteBuf();
                    encodedLifetime.WriteInt(lifetimeMs.Value);
                    patched = patched.Take(lifetimeOffset).Concat(encodedLifetime.CopyData())
                        .Concat(patched.Skip(reader.ReaderIndex)).ToArray();
                }
                var rows = (ProjectileDTO[])MobaLubanBinaryGroupDeserializer.Instance.DeserializeFromBytes(patched, typeof(ProjectileDTO));
                var updated = rows.Single(item => item.Id == id);
                Assert.That(updated.Speed, Is.EqualTo(speed));
                Assert.That(updated.LifetimeMs, Is.EqualTo(lifetimeMs ?? row.LifetimeMs));
                return patched;
            }
            throw new System.InvalidOperationException($"发布表缺少投射物 #{id}。");
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_HotReloadAvailableWithDefaultPredictionFlag()
        {
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.That(entry, Is.Not.Null);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 18000, "初始对局未就绪。");
            Assert.That(entry.TryGet(out BattleContext context), Is.True);
            Assert.That(context.Plan.Authority.EnableClientPrediction, Is.True, "应使用默认勾选预测的本地预设。");
            Assert.That(context.Session.RollbackModule, Is.Null);
            Assert.That(context.Session.TryGetWorld(out var originalWorld), Is.True);
            yield return TickUntil(flow, () => MobaLocalBattleReloadBus.SessionId != System.Guid.Empty, 30, "正式宿主未开放热重载。");

            var request = new MobaLocalBattleReloadBus.Request(System.Guid.NewGuid(), MobaLocalBattleReloadBus.SessionId,
                MobaLocalBattleReloadBus.PublishedFiles.Read().Revision);
            MobaLocalBattleReloadBus.Receipt? receipt = null;
            void Observe(MobaLocalBattleReloadBus.Receipt response)
            {
                if (response.Request.Id == request.Id) receipt = response;
            }

            MobaLocalBattleReloadBus.Reported += Observe;
            try
            {
                MobaLocalBattleReloadBus.Send(request);
                Assert.That(receipt, Is.Null, "发送请求不应立即处理读表。");
                yield return TickUntil(flow, () => receipt.HasValue, 30, "正式宿主未在逻辑帧处理热重载。");
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Unchanged), receipt?.Detail);
                Assert.That(context.Session.TryGetWorld(out var currentWorld) && ReferenceEquals(originalWorld, currentWorld), Is.True);
            }
            finally
            {
                MobaLocalBattleReloadBus.Reported -= Observe;
            }
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_HotReloadsPublishedFlowAndCallableTrigger()
        {
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 18000, "初始对局未就绪。");
            Assert.That(entry.TryGet(out BattleContext context), Is.True);
            Assert.That(context.TryGetRuntimeWorld(out var world), Is.True);
            var configs = world.Services.Resolve<MobaConfigDatabase>();
            var library = (TableDrivenMobaSkillPipelineLibrary)world.Services.Resolve<IMobaSkillPipelineLibrary>();
            var plans = world.Services.Resolve<TriggerPlanJsonDatabase>();
            var published = MobaLocalBattleReloadBus.PublishedFiles.Read();
            var flows = JArray.Parse(published.Flows);
            var skill = configs.GetAllSkills().First(row => row.CastFlowId > 0 &&
                flows.Any(candidate => candidate.Value<int>("Id") == row.CastFlowId &&
                    candidate["Phases"].Any(phase => phase["Timeline"] is JObject timeline &&
                        timeline["Events"] is JArray events && events.Count > 0 && timeline.Value<int>("DurationMs") > 1)));
            var flowRow = flows.Single(row => row.Value<int>("Id") == skill.CastFlowId);
            var phaseRow = (JObject)flowRow["Phases"].First(phase => phase["Timeline"] is JObject timeline &&
                timeline["Events"] is JArray events && events.Count > 0 && timeline.Value<int>("DurationMs") > 1);
            var timelineRow = (JObject)phaseRow["Timeline"];
            timelineRow["DurationMs"] = timelineRow.Value<int>("DurationMs") + 1;
            var nextDuration = timelineRow.Value<int>("DurationMs");
            var phaseIndex = ((JArray)flowRow["Phases"]).IndexOf(phaseRow);
            var triggers = JObject.Parse(published.Triggers);
            var callable = triggers["Triggers"].First(row => plans.TryGetRecordByTriggerId(row.Value<int>("TriggerId"), out var record) &&
                record.EventId == 0 && string.IsNullOrEmpty(record.EventName) && (int)record.Scope == 0);
            callable["Priority"] = (callable.Value<int?>("Priority") ?? 0) + 1;
            var triggerId = callable.Value<int>("TriggerId");
            var expectedPriority = callable.Value<int>("Priority");
            var candidate = published.With(flows: flows.ToString(), triggers: triggers.ToString());

            library.Prewarm(new[] { skill.Id });
            Assert.That(library.IsCached(skill.Id), Is.True);
            var previousRevision = plans.ContentRevision;
            using var reload = new MobaLocalBattleConfigReload(world.Services, () => candidate);
            var session = MobaLocalBattleReloadBus.SessionId;
            MobaLocalBattleReloadBus.Receipt? receipt = null;
            void Observe(MobaLocalBattleReloadBus.Receipt response) => receipt = response;
            MobaLocalBattleReloadBus.Reported += Observe;
            try
            {
                MobaLocalBattleReloadBus.Send(new MobaLocalBattleReloadBus.Request(System.Guid.NewGuid(), System.Guid.NewGuid(), candidate.Revision));
                reload.BeforeTick(0);
                Assert.That(receipt, Is.Null);

                MobaLocalBattleReloadBus.Send(new MobaLocalBattleReloadBus.Request(System.Guid.NewGuid(), session, candidate.Revision));
                Assert.That(plans.ContentRevision, Is.EqualTo(previousRevision), "事件回调只能入队。");
                reload.BeforeTick(0);
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Applied), receipt?.Detail);
                Assert.That(plans.ContentRevision, Is.Not.EqualTo(previousRevision));
                Assert.That(plans.TryGetRecordByTriggerId(triggerId, out var updated), Is.True);
                Assert.That(updated.Plan.Priority, Is.EqualTo(expectedPriority));
                Assert.That(library.IsCached(skill.Id), Is.False);
                Assert.That(configs.GetDto<SkillFlowDTO>(skill.CastFlowId).Phases[phaseIndex].Timeline.DurationMs, Is.EqualTo(nextDuration));
                Assert.That(configs.GetSkillFlow(skill.CastFlowId).Phases[phaseIndex].Timeline.DurationMs, Is.EqualTo(nextDuration));
                Assert.That(context.TryGetRuntimeWorld(out var after) && ReferenceEquals(world, after), Is.True);

                reload.AfterTick();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Applied), "读表和预热不能作为执行证明。");
                MobaLocalReloadObservation.CastStarted(library, skill.Id);
                reload.AfterTick();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Applied), "联合请求仍须等 Trigger 实际消费通知。");
                MobaLocalReloadObservation.TriggerEvaluated(plans, triggerId);
                reload.AfterTick();
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Observed));

                var appliedRevision = plans.ContentRevision;
                timelineRow["DurationMs"] = nextDuration + 1;
                triggers["Blackboards"] = new JArray();
                candidate = published.With(flows: flows.ToString(), triggers: triggers.ToString());
                MobaLocalBattleReloadBus.Send(new MobaLocalBattleReloadBus.Request(System.Guid.NewGuid(), session, candidate.Revision));
                reload.BeforeTick(1);
                Assert.That(receipt?.Status, Is.EqualTo(MobaLocalBattleReloadBus.Status.Rejected));
                Assert.That(plans.ContentRevision, Is.EqualTo(appliedRevision));
                Assert.That(configs.GetDto<SkillFlowDTO>(skill.CastFlowId).Phases[phaseIndex].Timeline.DurationMs, Is.EqualTo(nextDuration));
                Assert.That(configs.GetSkillFlow(skill.CastFlowId).Phases[phaseIndex].Timeline.DurationMs, Is.EqualTo(nextDuration));
            }
            finally
            {
                MobaLocalBattleReloadBus.Reported -= Observe;
            }
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_ReopensWithFreshWorldAfterFlowPreflight()
        {
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.That(entry, Is.Not.Null);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 18000, "初始对局未进入 InMatch。");
            Assert.That(flow.CanRestartEditorLocalBattle(out var reason), Is.True, reason);

            Assert.That(entry.TryGet(out BattleContext oldContext), Is.True);
            Assert.That(oldContext.TryGetRuntimeWorld(out var oldWorld), Is.True);
            var oldConfigs = oldWorld.Services.Resolve<MobaConfigDatabase>();
            var previousPlan = oldContext.Plan;
            var previousProfile = flow.CurrentBattleProfileId;
            Assert.Throws<System.InvalidOperationException>(() => flow.RestartEditorLocalBattle(
                _ => throw new System.InvalidOperationException("invalid published flow"), _ => "unexpected"));
            FlowTick(flow, 1);
            yield return null;
            Assert.That(flow.CurrentBattlePhase, Is.EqualTo(MobaBattleState.InMatch));
            Assert.That(entry.TryGet(out BattleContext currentContext) && ReferenceEquals(oldContext, currentContext), Is.True);

            var request = flow.RestartEditorLocalBattle(services =>
                Assert.That(services.Resolve<MobaConfigDatabase>(), Is.SameAs(oldConfigs)), services =>
            {
                Assert.That(services.Resolve<MobaConfigDatabase>(), Is.Not.SameAs(oldConfigs));
                return "verified";
            });
            Assert.That(flow.CanRestartEditorLocalBattle(out _), Is.False);
            yield return TickUntil(flow, () => request.IsCompleted, 18000, "重开未完成。");
            Assert.That(request.GetAwaiter().GetResult(), Is.EqualTo("verified"));
            Assert.That(flow.CurrentBattlePhase, Is.EqualTo(MobaBattleState.InMatch));
            Assert.That(flow.CurrentBattleProfileId, Is.EqualTo(previousProfile));
            Assert.That(entry.TryGet(out BattleContext newContext) && newContext.TryGetRuntimeWorld(out var newWorld) &&
                !ReferenceEquals(newWorld, oldWorld), Is.True);
            Assert.That(newContext.Plan.World.WorldId, Is.EqualTo(previousPlan.World.WorldId));
            Assert.That(newContext.Plan.LaunchSpec.MapId, Is.EqualTo(previousPlan.LaunchSpec.MapId));
            Assert.That(newContext.Plan.LaunchSpec.AuthorityMode, Is.EqualTo(previousPlan.LaunchSpec.AuthorityMode));
            Assert.That(flow.CanRestartEditorLocalBattle(out reason), Is.True, reason);
        }

        /// <summary>
        /// 使用正式本地会话、地图障碍和 HUD 移动输入，验证重叠脱离及圆柱、矩形边缘的连续切向滑动。
        /// </summary>
        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_HudMovementEscapesPublishedPillar()
        {
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch,
                18000, "本地战斗未进入 InMatch。");
            Assert.IsTrue(entry.TryGet(out BattleContext ctx));
            yield return TickUntil(flow, () => IsLocalActorReady(ctx), 240, DescribeContextWaitFailure(ctx));
            Assert.IsTrue(ctx.Session.TryGetWorld(out var world));
            var maps = world.Services.Resolve<AbilityKit.Demo.Moba.Services.Map.IMobaMapRuntimeService>();
            var pillar = maps.CurrentMap.CollisionObjects.Single(item =>
                item.ShapeType == AbilityKit.Demo.Moba.Config.BattleDemo.MO.MapCollisionShapeType.Capsule);
            Assert.IsTrue(maps.TryGetColliderId(pillar.Id, out _));
            var center = new Vector3(pillar.Position.X, 0f, pillar.Position.Z);
            var actors = world.Services.Resolve<MobaActorRegistry>();
            Assert.IsTrue(actors.TryGet(ctx.LocalActorId, out var actor));
            foreach (var pair in actors.Entries)
                if (pair.Value.hasActorBrain) pair.Value.RemoveActorBrain();

            var directions = new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back,
                new Vector3(1, 0, 1).normalized, new Vector3(-1, 0, 1).normalized,
                new Vector3(1, 0, -1).normalized, new Vector3(-1, 0, -1).normalized };
            ctx.BeginHudMove();
            foreach (var direction in directions)
            {
                Place(center - direction * 3f);
                ctx.SetHudMove(direction.x, direction.z);
                for (var tick = 0; tick < 45; tick++) { FlowTick(flow, 1); yield return null; }
                var contact = Position();
                Assert.Greater(Vector3.Dot(contact - (center - direction * 3f), direction), .5f,
                    $"HUD 输入必须实际推动英雄走向圆柱，dir={direction}, pos={contact}");
                Assert.AreEqual(direction.x, actor.moveInput.Dx, .0001f);
                Assert.AreEqual(direction.z, actor.moveInput.Dz, .0001f);
                Assert.Less(Vector3.Dot(contact - center, direction), -.5f,
                    $"普通移动应被圆柱挡住，dir={direction}, pos={contact}");

                ctx.SetHudMove(-direction.x, -direction.z);
                yield return TickUntil(flow, () => Vector3.Dot(Position() - contact, -direction) > .6f,
                    60, $"撞柱后反向普通移动无法脱离，dir={direction}");

                Place(contact);
                var tangent = new Vector3(-direction.z, 0, direction.x);
                ctx.SetHudMove(tangent.x, tangent.z);
                yield return TickUntil(flow, () => Vector3.Dot(Position() - contact, tangent) > .6f,
                    60, $"贴柱后侧向普通移动无法脱离，dir={direction}");

                foreach (var offset in new[] { 0f, .5f, 1f })
                {
                    Place(center + direction * offset);
                    ctx.SetHudMove(direction.x, direction.z);
                    yield return TickUntil(flow, () => Vector3.Dot(Position() - center, direction) > 2f,
                        90, $"圆柱重叠后普通移动无法脱离，dir={direction}, offset={offset}");
                }
            }
            foreach (var obstacle in maps.CurrentMap.CollisionObjects.Where(item => item.ObjectType == "StaticObstacle"))
            {
                var obstacleCenter = new Vector3(obstacle.Position.X, 0, obstacle.Position.Z);
                var rotation = Quaternion.Euler(0, obstacle.RotationEuler.Y, 0);
                foreach (var side in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
                foreach (var sign in new[] { -1f, 1f })
                foreach (var inward in new[] { .4f, 2f, 20f })
                {
                    var outward = rotation * side;
                    Place(obstacleCenter + outward * 5f);
                    ctx.SetHudMove(-outward.x, -outward.z);
                    for (var tick = 0; tick < 65; tick++) { FlowTick(flow, 1); yield return null; }
                    var contact = Position();
                    Assert.Greater(Vector3.Dot(obstacleCenter + outward * 5f - contact, outward), .5f);
                    var tangent = new Vector3(-outward.z, 0, outward.x) * sign;
                    var input = (tangent - outward * inward).normalized;
                    ctx.SetHudMove(input.x, input.z);
                    yield return TickUntil(flow, () => Mathf.Abs(actor.moveInput.Dx - input.x) < .0001f &&
                        Mathf.Abs(actor.moveInput.Dz - input.z) < .0001f, 30, "HUD 斜向移动输入未应用。");
                    var slidingStart = Position();
                    for (var tick = 0; tick < 12; tick++)
                    {
                        var previous = Position();
                        FlowTick(flow, 1);
                        yield return null;
                        var expected = actor.motion.Output.DesiredDelta.Magnitude;
                        var applied = Vector3.Distance(Position(), previous);
                        Assert.IsTrue(expected > .01f && applied > expected * .9f,
                            $"HUD 沿边移动应接近正常速度，obstacle={obstacle.Id}, side={side}, sign={sign}, inward={inward}, tick={tick}, expected={expected}, applied={applied}");
                    }
                    Assert.Greater(Vector3.Dot(Position() - slidingStart, tangent), .6f,
                        $"贴边斜向输入应沿切线持续滑动，obstacle={obstacle.Id}, side={side}, sign={sign}, start={slidingStart}, end={Position()}");
                }
            }
            ctx.SetHudMove(0, 0);
            ctx.EndHudMove();

            Vector3 Position()
            {
                var position = actor.transform.Value.Position;
                return new Vector3(position.X, position.Y, position.Z);
            }

            void Place(Vector3 position)
            {
                ctx.SetHudMove(0, 0);
                FlowTick(flow, 4);
                actor.ReplaceMoveInput(0, 0);
                Assert.IsTrue(TrySetActorPosition(ctx, ctx.LocalActorId, position));
            }
        }

        /// <summary>
        /// 验证左侧按钮的正式回调经过本地会话创建两种阵营的逻辑英雄和场景表现，切主控后相对阵营仍正确。
        /// </summary>
        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_DebugSpawnCreatesVisibleHeroesForCurrentControlTeam()
        {
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch,
                18000, "本地战斗未进入 InMatch。");
            Assert.IsTrue(entry.TryGet(out BattleContext ctx));
            yield return TickUntil(flow, () => IsLocalActorReady(ctx), 240, DescribeContextWaitFailure(ctx));
            Assert.IsTrue(ctx.Session.TryGetWorld(out var world));
            var actors = world.Services.Resolve<MobaActorRegistry>();
            var players = world.Services.Resolve<MobaPlayerActorMapService>();
            var debug = new BattleLocalDebugController(() => ctx, () => BattleFlowDebugProvider.CurrentHud);
            Assert.IsTrue(debug.TryReplaceHero(3007, out var message), message);
            yield return TickUntil(flow, () => actors.TryGet(ctx.LocalActorId, out var a) &&
                a.hasSkillLoadout && a.skillLoadout.HeroId == 3007, 240, "英雄替换未完成。");

            for (var control = 0; control < 2; control++)
            {
                var sourceId = ctx.LocalActorId;
                Assert.IsTrue(actors.TryGet(sourceId, out var source));
                for (var enemy = 0; enemy < 2; enemy++)
                {
                    var before = actors.Entries.Select(pair => pair.Key).ToArray();
                    var accepted = enemy == 0 ? debug.TrySpawnAlly(out message) : debug.TrySpawnEnemy(out message);
                    Assert.IsTrue(accepted, message);
                    yield return TickUntil(flow, () => actors.Entries.Any(pair => !before.Contains(pair.Key)),
                        120, "按钮命令未创建逻辑实体。");
                    var created = actors.Entries.Single(pair => !before.Contains(pair.Key));
                    Assert.AreEqual(UnitSubType.Hero, created.Value.unitSubType.Value);
                    Assert.AreEqual(enemy == 0, created.Value.team.Value == source.team.Value);
                    if (enemy == 0) Assert.AreEqual(source.skillLoadout.HeroId, created.Value.skillLoadout.HeroId);
                    Assert.Greater(created.Value.GetMobaAttrs().Hp, 0);
                    Assert.IsTrue(created.Value.hasResourceContainer);
                    Assert.IsTrue(created.Value.hasCollisionId);
                    Assert.IsFalse(created.Value.hasActorBrain);
                    Assert.AreEqual(sourceId, ctx.LocalActorId);
                    Assert.IsTrue(players.TryGetActorId(new PlayerId(ctx.ResolveLocalControlPlayerId()), out var mapped));
                    Assert.AreEqual(sourceId, mapped);
                    yield return TickUntil(flow, () => ctx.EntityQuery.TryGetTransform(new BattleNetId(created.Key), out var t) && t != null &&
                        Object.FindObjectsOfType<MonoViewHandle>().Any(view => view.ActorId == created.Key &&
                            view.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length > 0),
                        240, "逻辑出生未创建场景表现。");
                    Assert.IsTrue(world.Services.Resolve<MobaActorIndicatorSnapshotService>().TryGetActiveBaseline(out var baseline));
                    var indicators = AbilityKit.Protocol.Moba.StateSync.MobaActorIndicatorSnapshotCodec.Deserialize(baseline.Payload);
                    Assert.IsTrue(indicators.Any(row => row.ActorId == created.Key && row.IndicatorId == 1 && row.Current > 0));
                    Assert.IsTrue(indicators.Any(row => row.ActorId == created.Key && row.IndicatorId == 2 && row.Max > 0));
                }
                Assert.IsTrue(debug.TrySwitchControl(out message), message);
            }

            ctx.SetGameplayInputBlocked(BattleGameplayInputBlockReason.PauseRecovery, true);
            Assert.IsFalse(debug.TrySpawnAlly(out message));
            StringAssert.Contains("提交失败", message);
        }

        /// <summary>
        /// 验证本地等级调试仅作用于当前主控英雄，且不改变技能 Rank。
        /// </summary>
        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_DebugHeroLevelFollowsCurrentControl()
        {
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch,
                18000, "本地战斗未进入 InMatch。");
            Assert.IsTrue(entry.TryGet(out BattleContext ctx));
            yield return TickUntil(flow, () => IsLocalActorReady(ctx), 240, DescribeContextWaitFailure(ctx));
            Assert.IsTrue(ctx.Session.TryGetWorld(out var world));
            var actors = world.Services.Resolve<MobaActorRegistry>();
            var debug = new BattleLocalDebugController(() => ctx, () => BattleFlowDebugProvider.CurrentHud);

            Assert.IsTrue(actors.TryGet(ctx.LocalActorId, out var firstHero));
            var firstSkill = firstHero.skillLoadout.ActiveSkills.First(skill => skill != null);
            var firstSkillRank = firstSkill.Level;
            var firstLevel = firstHero.championLevel.Value;
            Assert.AreEqual(firstLevel, debug.CaptureSnapshot().CurrentHeroLevel);
            Assert.IsTrue(debug.TryIncreaseHeroLevel(out var message), message);
            Assert.IsTrue(debug.TryIncreaseHeroLevel(out message), message);
            Assert.AreEqual(firstLevel + 2, firstHero.championLevel.Value);
            Assert.AreEqual(firstLevel + 2, debug.CaptureSnapshot().CurrentHeroLevel);

            Assert.IsTrue(debug.TrySwitchControl(out message), message);
            Assert.IsTrue(actors.TryGet(ctx.LocalActorId, out var secondHero));
            Assert.AreNotSame(firstHero, secondHero);
            var secondLevel = secondHero.championLevel.Value;
            Assert.AreEqual(secondLevel, debug.CaptureSnapshot().CurrentHeroLevel);
            Assert.IsTrue(debug.TryIncreaseHeroLevel(out message), message);
            Assert.AreEqual(secondLevel + 1, secondHero.championLevel.Value);
            Assert.IsTrue(debug.TryResetHeroLevel(out message), message);
            Assert.AreEqual(1, secondHero.championLevel.Value);
            Assert.AreEqual(1, debug.CaptureSnapshot().CurrentHeroLevel);
            Assert.AreEqual(firstLevel + 2, firstHero.championLevel.Value);

            Assert.IsTrue(debug.TrySwitchControl(out message), message);
            Assert.AreEqual(firstLevel + 2, debug.CaptureSnapshot().CurrentHeroLevel);
            Assert.IsTrue(debug.TryResetHeroLevel(out message), message);
            Assert.AreEqual(1, firstHero.championLevel.Value);
            Assert.AreEqual(firstSkillRank, firstHero.skillLoadout.ActiveSkills.First(skill => skill != null).Level);
        }

        /// <summary>
        /// 通过实际本地会话的调试命令验证七名正式英雄的已发布成长数据。
        /// </summary>
        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_DebugHeroGrowthAppliesPublishedTemplates()
        {
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch,
                18000, "本地战斗未进入 InMatch。");
            Assert.IsTrue(entry.TryGet(out BattleContext ctx));
            yield return TickUntil(flow, () => IsLocalActorReady(ctx), 240, DescribeContextWaitFailure(ctx));
            Assert.IsTrue(ctx.Session.TryGetWorld(out var world));
            var actors = world.Services.Resolve<MobaActorRegistry>();
            var config = world.Services.Resolve<MobaConfigDatabase>();
            var debug = new BattleLocalDebugController(() => ctx, () => BattleFlowDebugProvider.CurrentHud);
            var heroIds = debug.CaptureSnapshot().HeroOptions.Select(option => option.HeroId).ToArray();
            CollectionAssert.AreEquivalent(Enumerable.Range(3001, 7), heroIds);

            foreach (var heroId in heroIds)
            {
                if (debug.CaptureSnapshot().CurrentHeroId != heroId)
                {
                    Assert.IsTrue(debug.TryReplaceHero(heroId, out var replaceMessage), replaceMessage);
                    yield return TickUntil(flow, () => actors.TryGet(ctx.LocalActorId, out var candidate) &&
                        candidate.hasSkillLoadout && candidate.skillLoadout.HeroId == heroId,
                        240, $"英雄 {heroId} 替换未完成。");
                }

                Assert.IsTrue(config.TryGetCharacter(heroId, out var character));
                Assert.IsTrue(config.TryGetAttributeTemplate(character.AttributeTemplateId, out var template));
                Assert.IsTrue(actors.TryGet(ctx.LocalActorId, out var actor));
                Assert.AreEqual(1, actor.championLevel.Value);
                var group = actor.attributeGroup.Group;
                var resources = actor.resourceContainer.Value;
                var attrs = actor.GetMobaAttrs();
                var skill = actor.skillLoadout.ActiveSkills.First(item => item != null);
                var skillRank = skill.Level;
                skill.CooldownEndTimeMs = 123456;
                attrs.Hp = attrs.MaxHp * 0.75f;
                attrs.Mana = attrs.MaxMana * 0.5f;
                group.AddModifier(MobaAttributeIds.PHYSICS_ATTACK, ModifierOp.Add, 7, 9001);

                foreach (var expectedLevel in new[] { 1, 9, 18, 1 })
                {
                    var currentLevel = actor.championLevel.Value;
                    if (expectedLevel < currentLevel)
                    {
                        Assert.IsTrue(debug.TryResetHeroLevel(out var message), message);
                    }
                    else
                    {
                        for (var level = currentLevel; level < expectedLevel; level++)
                            Assert.IsTrue(debug.TryIncreaseHeroLevel(out var message), message);
                    }

                    var offset = expectedLevel - 1;
                    var context = $"英雄 {heroId} / {expectedLevel} 级";
                    Assert.AreEqual(expectedLevel, debug.CaptureSnapshot().CurrentHeroLevel, context);
                    Assert.AreEqual(template.MaxHp + template.MaxHpGrowth * offset, attrs.MaxHp, 0.001f, context);
                    Assert.AreEqual(template.MaxMana + template.MaxManaGrowth * offset, attrs.MaxMana, 0.001f, context);
                    Assert.AreEqual(template.PhysicsAttack + template.PhysicsAttackGrowth * offset + 7, attrs.PhysicsAttack, 0.001f, context);
                    Assert.AreEqual(template.PhysicsDefense + template.PhysicsDefenseGrowth * offset, attrs.PhysicsDefense, 0.001f, context);
                    Assert.AreEqual(template.MagicDefense + template.MagicDefenseGrowth * offset, attrs.MagicDefense, 0.001f, context);
                    Assert.AreEqual(template.ManaRegenPerSecond + template.ManaRegenPerSecondGrowth * offset,
                        group.GetValue(MobaAttributeIds.MANA_REGEN_PER_SECOND), 0.001f, context);
                    Assert.AreEqual(attrs.MaxHp * 0.75f, attrs.Hp, 0.001f, context);
                    Assert.AreEqual(attrs.MaxMana * 0.5f, attrs.Mana, 0.001f, context);
                    Assert.AreSame(group, actor.attributeGroup.Group, context);
                    Assert.AreSame(resources, actor.resourceContainer.Value, context);
                    Assert.AreEqual(skillRank, skill.Level, context);
                    Assert.AreEqual(123456L, skill.CooldownEndTimeMs, context);
                }

                attrs.Hp = 0f;
                Assert.IsTrue(debug.TryIncreaseHeroLevel(out var zeroHpMessage), zeroHpMessage);
                Assert.AreEqual(0f, attrs.Hp, "调试升级不得复活英雄。");
                Assert.IsTrue(debug.TryResetHeroLevel(out zeroHpMessage), zeroHpMessage);
                Assert.AreEqual(0f, attrs.Hp, "重置等级不得复活英雄。");
                attrs.Hp = attrs.MaxHp;
            }
        }

        /// <summary>
        /// 通过面板实际启用敌方大脑；验证无对敌射程的就绪技能不会阻止普攻或造成贴身追击。
        /// </summary>
        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_EnemyAiStopsAtBasicAttackRange()
        {
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch,
                18000, "本地战斗未进入 InMatch。");
            Assert.IsTrue(entry.TryGet(out BattleContext ctx));
            yield return TickUntil(flow, () => IsLocalActorReady(ctx), 240, DescribeContextWaitFailure(ctx));
            Assert.IsTrue(ctx.Session.TryGetWorld(out var world));
            var actors = world.Services.Resolve<MobaActorRegistry>();
            var players = world.Services.Resolve<MobaPlayerActorMapService>();
            var config = world.Services.Resolve<MobaConfigDatabase>();
            var brains = world.Services.Resolve<MobaBrainService>();
            Assert.IsTrue(actors.TryGet(ctx.LocalActorId, out var player));
            Assert.IsTrue(players.TryGetActorId(new PlayerId("p2"), out var enemyId));
            Assert.IsTrue(actors.TryGet(enemyId, out var enemy));
            Assert.AreEqual(3005, enemy.skillLoadout.HeroId);
            Assert.IsFalse(enemy.hasActorBrain);

            ActiveSkillRuntime basicAttack = null;
            var attackRange = 0f;
            var hasZeroRangeSkill = false;
            foreach (var runtime in enemy.skillLoadout.ActiveSkills.Where(runtime => runtime != null))
            {
                Assert.IsTrue(config.TryGetSkill(runtime.SkillId, out var skill));
                if (skill.Id == 30050101)
                {
                    basicAttack = runtime;
                    attackRange = skill.Range;
                }
                else if (skill.Range > 0f)
                {
                    runtime.CooldownEndTimeMs = long.MaxValue;
                }
                else
                {
                    hasZeroRangeSkill = true;
                }
            }
            Assert.IsNotNull(basicAttack);
            Assert.IsTrue(hasZeroRangeSkill);
            Assert.Greater(Distance(), attackRange);

            var debug = new BattleLocalDebugController(() => ctx, () => BattleFlowDebugProvider.CurrentHud);
            Assert.IsTrue(debug.TryToggleEnemyAi(out var message), message);
            Assert.IsTrue(brains.TryGetBehavior(enemy.actorBrain.BehaviorInstanceId, out var behavior));
            FlowTick(flow, 1);
            Assert.AreEqual(attackRange, MobaBrainIntentReader.Read(behavior).MoveStopRange, 0.001f);
            var hpBefore = player.GetMobaAttrs().Hp;
            yield return TickUntil(flow, () => player.GetMobaAttrs().Hp < hpBefore, 300,
                "敌方 AI 未追到普攻范围内并命中主控英雄。");

            Assert.That(Distance(), Is.InRange(attackRange - 0.5f, attackRange + 0.01f));
            Assert.IsTrue(debug.TryToggleEnemyAi(out message), message);
            Assert.IsFalse(enemy.hasActorBrain);

            float Distance()
            {
                var delta = player.transform.Value.Position - enemy.transform.Value.Position;
                return Mathf.Sqrt(delta.X * delta.X + delta.Z * delta.Z);
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (GameEntry.IsInitialized && GameEntry.Instance != null)
            {
                Object.DestroyImmediate(GameEntry.Instance.gameObject);
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            DemoGameplayTestLauncher.Clear();
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_TrainingCooldownRangesAndFixedDummy()
        {
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch,
                18000, "本地战斗未进入 InMatch。");
            Assert.IsTrue(entry.TryGet(out BattleContext ctx));
            yield return TickUntil(flow, () => IsLocalActorReady(ctx), 240, DescribeContextWaitFailure(ctx));
            Assert.IsTrue(ctx.TryGetRuntimeWorld(out var world));
            var registry = world.Services.Resolve<MobaActorRegistry>();
            var debug = new BattleLocalDebugController(() => ctx, () => BattleFlowDebugProvider.CurrentHud);
            const int veigarHeroId = 3004;
            Assert.IsTrue(registry.TryGet(ctx.LocalActorId, out var actor));
            if (actor.skillLoadout.HeroId != veigarHeroId)
            {
                Assert.IsTrue(debug.TryReplaceHero(veigarHeroId, out var replaceMessage), replaceMessage);
                yield return TickUntil(flow, () => registry.TryGet(ctx.LocalActorId, out var replacement) &&
                    replacement.hasSkillLoadout && replacement.skillLoadout.HeroId == veigarHeroId,
                    240, "维迦替换未完成。");
                Assert.IsTrue(registry.TryGet(ctx.LocalActorId, out actor));
            }
            var before = registry.Entries.Select(pair => pair.Key).ToArray();
            Assert.IsTrue(debug.TrySpawnDummy(3f, 0f, out var message), message);
            var dummy = registry.Entries.Single(pair => !before.Contains(pair.Key));
            Assert.IsFalse(dummy.Value.hasActorBrain);
            Assert.AreNotEqual(actor.team.Value, dummy.Value.team.Value);
            var dummyPosition = dummy.Value.transform.Value.Position;
            Assert.That(dummyPosition.X - actor.transform.Value.Position.X, Is.EqualTo(3f).Within(0.001f));
            Assert.IsTrue(debug.TryReadRanges(1, dummy.Key, out _, out var attackRange,
                out var skillRange, out var selected, out var distance));
            Assert.That(attackRange, Is.Positive);
            Assert.That(skillRange, Is.Positive);
            Assert.That(selected, Is.EqualTo(dummy.Key));
            Assert.That(distance, Is.EqualTo(3f).Within(0.001f));
            yield return TickUntil(flow, () => ctx.EntityQuery.TryGetTransform(new BattleNetId(dummy.Key), out var view) && view != null,
                240, "固定靶未创建场景表现。");
            FlowTick(flow, 12);
            Assert.AreEqual(dummyPosition, dummy.Value.transform.Value.Position);
            var skill = actor.skillLoadout.ActiveSkills[0];
            var heroLevel = actor.championLevel.Value;
            var otherRank = actor.skillLoadout.ActiveSkills[1].Level;
            Assert.IsTrue(debug.TryReadSkillRank(1, out var initialRank, out var maxRank));
            Assert.That(maxRank, Is.GreaterThan(initialRank));
            skill.CooldownDurationMs = 10000;
            skill.CooldownEndTimeMs = 100000;
            Assert.IsFalse(debug.TrySetSkillRank(1, maxRank + 1, out _));
            Assert.That(skill.Level, Is.EqualTo(initialRank));
            Assert.IsTrue(debug.TrySetSkillRank(1, maxRank, out message), message);
            Assert.That(skill.Level, Is.EqualTo(maxRank));
            Assert.That(skill.CooldownEndTimeMs, Is.EqualTo(100000L));
            Assert.That(actor.championLevel.Value, Is.EqualTo(heroLevel));
            Assert.That(actor.skillLoadout.ActiveSkills[1].Level, Is.EqualTo(otherRank));
            using var readout = new BattleTrainingReadout();
            readout.Bind(ctx);
            readout.SetTarget(dummy.Key);
            var mana = actor.resourceContainer.Value.Map[ResourceType.Mana];
            var manaBefore = mana.Current;
            Assert.IsTrue(debug.TrySetTrainingOptions(true, false, out message), message);
            Assert.That(skill.CooldownEndTimeMs, Is.Zero);
            Assert.That(mana.Current, Is.EqualTo(manaBefore));
            var skills = world.Services.Resolve<SkillCastCoordinator>();
            var direction = new Vec3(1f, 0f, 0f);
            var hpBefore = dummy.Value.GetMobaAttrs().Hp;
            var cast = skills.TryCastBySlot(ctx.LocalActorId, 1, in dummyPosition, in direction, dummy.Key);
            Assert.IsTrue(cast.Success, cast.FailReason);
            var runtimes = world.Services.Resolve<MobaSkillCastRuntimeService>();
            Assert.IsTrue(runtimes.TryGet(cast.RuntimeHandle, out var castRuntime));
            Assert.That(castRuntime.SkillLevel, Is.EqualTo(maxRank));
            Assert.IsTrue(debug.TrySetSkillRank(1, 1, out message), message);
            Assert.That(castRuntime.SkillLevel, Is.EqualTo(maxRank));
            yield return TickUntil(flow, () => dummy.Value.GetMobaAttrs().Hp < hpBefore,
                120, "技能没有对固定靶结算伤害。");
            FlowTick(flow, 45);
            Assert.That(readout.LastHit, Is.Positive);
            Assert.That(readout.HitCount, Is.EqualTo(1));
            var firstHit = readout.LastHit;
            Assert.That(skill.CooldownEndTimeMs, Is.Zero);
            Assert.That(mana.Current, Is.LessThan(manaBefore));
            Assert.IsTrue(debug.TrySetTrainingOptions(false, false, out message), message);
            cast = skills.TryCastBySlot(ctx.LocalActorId, 1, in dummyPosition, in direction, dummy.Key);
            Assert.IsTrue(cast.Success, cast.FailReason);
            yield return TickUntil(flow, () => skill.CooldownEndTimeMs > 0L, 120, "关闭开关后技能未恢复冷却。");
            yield return TickUntil(flow, () => readout.HitCount >= 2, 120, "读数没有累计第二次命中。");
            Assert.That(readout.TotalDamage, Is.EqualTo(firstHit + readout.LastHit).Within(0.001d));
            Assert.That(readout.LastHit, Is.LessThan(firstHit), "技能等级表应改变实际伤害。");
            FlowTick(flow, 20);
            cast = skills.TryCastBySlot(ctx.LocalActorId, 1, in dummyPosition, in direction, dummy.Key);
            Assert.IsFalse(cast.Success, "第二次施法仍处于冷却，应拒绝。");
            readout.RefreshFailure();
            Assert.That(readout.FailureText, Does.Contain("冷却"));
            readout.ResetDamage();
            Assert.That(readout.TotalDamage, Is.Zero);
            Assert.That(readout.LastHit, Is.Zero);
            Assert.That(readout.HitCount, Is.Zero);
            Assert.IsTrue(debug.TryClearDummies(out message), message);
            yield return TickUntil(flow, () => !registry.TryGet(dummy.Key, out _), 120, "固定靶未清除。");
            Assert.IsTrue(registry.TryGet(ctx.LocalActorId, out _));
            Assert.IsTrue(debug.TrySetTrainingOptions(true, true, out message), message);
            Assert.IsTrue(debug.TrySwitchControl(out message), message);
            readout.Bind(ctx);
            Assert.IsNull(readout.FailureText);
            debug.ReadTrainingOptions(out var noCooldown, out var infiniteMana);
            Assert.IsFalse(noCooldown || infiniteMana);
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_SwitchControlKeepsSkillHudOnSelectedPlayer()
        {
            DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry);
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            flow.StartWithPersistentSettingsSync();

            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 18000, "Battle flow did not reach InMatch.");
            Assert.IsTrue(entry.TryGet(out BattleContext ctx));
            yield return TickUntil(flow, () => IsLocalActorReady(ctx), 240, DescribeContextWaitFailure(ctx));

            var hud = BattleFlowDebugProvider.CurrentHud;
            Assert.IsNotNull(hud);
            var debug = new BattleLocalDebugController(() => ctx, () => hud);
            var loadouts = BattleEnterGameSnapshotMapper.MapLoadouts(ctx.BuildEffectivePlayerLoadouts());
            Assert.That(loadouts, Has.Length.EqualTo(2));
            var first = loadouts[0];
            var second = loadouts[1];
            Assert.AreEqual(first.PlayerId, ctx.ResolveLocalControlPlayerId());
            Assert.AreNotEqual(first.HeroId, second.HeroId);
            var templates = new BattleHudSkillButtonTemplateResolver();
            Assert.IsTrue(templates.TryResolveSkill(first, 1, out _, out _, out var firstSkill));
            Assert.IsTrue(templates.TryResolveSkill(second, 1, out _, out _, out var secondSkill));
            Assert.AreNotEqual(firstSkill.Name, secondSkill.Name);

            var firstActorId = ctx.LocalActorId;
            var button = System.Array.Find(Object.FindObjectsOfType<SkillButtonView>(), view => view.name == "Skill1");
            Assert.IsNotNull(button);
            Assert.AreEqual(firstSkill.Name, button.PresentationName);
            var cooldown = button.transform.Find("Skill1CooldownLayer/Skill1CooldownOverlay");
            Assert.IsNotNull(cooldown);
            Assert.IsFalse(cooldown.gameObject.activeSelf);

            Assert.IsTrue(debug.TrySwitchControl(out var message), message);
            Assert.AreEqual(second.PlayerId, ctx.ResolveLocalControlPlayerId());
            var secondActorId = ctx.LocalActorId;
            Assert.AreNotEqual(firstActorId, secondActorId);
            Assert.IsTrue(TryGetActiveSkillRuntime(ctx, secondActorId, 1, secondSkill.SkillId, out var runtime));
            runtime.CooldownDurationMs = 10000;
            runtime.CooldownEndTimeMs = (long)(ctx.LogicTimeSeconds * 1000) + runtime.CooldownDurationMs;

            FlowTick(flow, 10);
            Assert.AreEqual(secondSkill.Name, button.PresentationName, "Live snapshots must keep the selected hero's skills.");
            Assert.AreEqual(secondSkill.IconId, button.PresentationIconId);
            Assert.IsTrue(cooldown.gameObject.activeSelf, "Cooldown must come from the selected actor.");
            Assert.AreEqual(secondActorId, ctx.LocalActorId);

            Assert.IsTrue(debug.TrySwitchControl(out message), message);
            FlowTick(flow, 10);
            Assert.AreEqual(first.PlayerId, ctx.ResolveLocalControlPlayerId());
            Assert.AreEqual(firstActorId, ctx.LocalActorId);
            Assert.AreEqual(firstSkill.Name, button.PresentationName);
            Assert.AreEqual(firstSkill.IconId, button.PresentationIconId);
            Assert.IsFalse(cooldown.gameObject.activeSelf);
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_ReleasesLianPoSkill1AndMovesLocalActor()
        {
            var scene = DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            Assert.IsTrue(scene.IsValid(), "Unified gameplay scene should load for the local MOBA profile.");

            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry, "Demo scene must contain a GameEntry.");

            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            Assert.IsNotNull(flow, "GameEntry must expose GameFlowDomain after Awake.");

            flow.StartWithPersistentSettingsSync();
            FlowTick(flow, 2);

            flow.EnterBattle(new TestBattleBootstrapper());
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 2400, "Battle flow did not reach InMatch.");

            Assert.IsTrue(entry.TryGet(out BattleContext ctx), "BattleContext must be attached after entering battle.");
            yield return TickUntil(flow, () => IsLocalActorReady(ctx), 240, DescribeContextWaitFailure(ctx));

            Assert.IsTrue(TryGetLocalActorPosition(ctx, out var start), DescribeContextWaitFailure(ctx));

            ctx.SubmitHudSkillAim(slot: 1, aimDx: 1f, aimDz: 0f);
            FlowTick(flow, 2);

            yield return TickUntil(
                flow,
                () => TryGetLocalActorPosition(ctx, out var current) && PlanarDistance(start, current) > 0.1f,
                120,
                DescribeMovementFailure(ctx, start));

            Assert.IsTrue(TryGetLocalActorPosition(ctx, out var end), "Local actor position should still be readable after skill release.");
            var moved = PlanarDistance(start, end);
            Assert.Greater(moved, 0.1f, $"Lian Po skill 1 should move the local actor. start={start}, end={end}, moved={moved:F3}");
            Assert.Greater(end.x - start.x, 0.1f, $"Lian Po skill 1 should follow +X aim direction. start={start}, end={end}");
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_LianPoSkill3AimMovesAndJumpsToSelectedPoint()
        {
            var scene = DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            Assert.IsTrue(scene.IsValid(), "Unified gameplay scene should load for the local MOBA profile.");

            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry, "Demo scene must contain a GameEntry.");

            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            Assert.IsNotNull(flow, "GameEntry must expose GameFlowDomain after Awake.");

            flow.StartWithPersistentSettingsSync();
            FlowTick(flow, 2);

            flow.EnterBattle(new TestBattleBootstrapper());
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 2400, "Battle flow did not reach InMatch.");

            Assert.IsTrue(entry.TryGet(out BattleContext ctx), "BattleContext must be attached after entering battle.");
            yield return TickUntil(flow, () => IsLocalActorReady(ctx), 240, DescribeContextWaitFailure(ctx));

            Assert.IsTrue(TryGetLocalActorPosition(ctx, out var skill1Start), DescribeContextWaitFailure(ctx));
            var skill1SubmitTime = ctx.LogicTimeSeconds;
            ctx.SubmitHudSkillAim(slot: 1, aimDx: 1f, aimDz: 0f);
            FlowTick(flow, 2);
            yield return TickUntil(
                flow,
                () => TryGetLocalActorPosition(ctx, out var current) && PlanarDistance(skill1Start, current) > 0.1f,
                120,
                DescribeMovementFailure(ctx, skill1Start));
            yield return TickUntil(
                flow,
                () => ctx.LogicTimeSeconds >= skill1SubmitTime + 0.8f,
                60,
                $"Lian Po skill 1 did not finish before skill 3 validation. lastFrame={ctx.LastFrame}, logicTime={ctx.LogicTimeSeconds:F3}");

            Assert.IsTrue(TryGetLocalActorPosition(ctx, out var skill3Start), DescribeContextWaitFailure(ctx));
            var maxPlanarMove = 0f;
            var maxHeightDelta = 0f;

            ctx.SubmitHudSkillAim(slot: 3, aimDx: 1f, aimDz: 0f);
            FlowTick(flow, 2);

            yield return TickUntil(
                flow,
                () =>
                {
                    if (!TryGetLocalActorPosition(ctx, out var current)) return false;
                    maxPlanarMove = Mathf.Max(maxPlanarMove, PlanarDistance(skill3Start, current));
                    maxHeightDelta = Mathf.Max(maxHeightDelta, current.y - skill3Start.y);
                    return maxPlanarMove > 0.1f && maxHeightDelta > 0.08f;
                },
                180,
                DescribeSkill3MovementFailure(ctx, skill3Start, maxPlanarMove, maxHeightDelta));

            Assert.IsTrue(TryGetLocalActorPosition(ctx, out var skill3End), "Local actor position should still be readable after skill 3 release.");
            Assert.Greater(maxPlanarMove, 0.1f, $"Lian Po skill 3 should move the caster toward the selected point. start={skill3Start}, end={skill3End}, maxMove={maxPlanarMove:F3}");
            Assert.Greater(maxHeightDelta, 0.08f, $"Lian Po skill 3 should keep jump as a vertical motion. start={skill3Start}, end={skill3End}, maxHeightDelta={maxHeightDelta:F3}");
            Assert.Greater(skill3End.x - skill3Start.x, 0.1f, $"Lian Po skill 3 should follow +X aim position. start={skill3Start}, end={skill3End}");
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_LianPoSkill3DoesNotPullBackAfterInsertedSkill1Dash()
        {
            var scene = DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            Assert.IsTrue(scene.IsValid(), "Unified gameplay scene should load for the local MOBA profile.");

            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry, "Demo scene must contain a GameEntry.");

            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            Assert.IsNotNull(flow, "GameEntry must expose GameFlowDomain after Awake.");

            flow.StartWithPersistentSettingsSync();
            FlowTick(flow, 2);

            flow.EnterBattle(new TestBattleBootstrapper());
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 2400, "Battle flow did not reach InMatch.");

            Assert.IsTrue(entry.TryGet(out BattleContext ctx), "BattleContext must be attached after entering battle.");
            yield return TickUntil(flow, () => IsLocalActorReady(ctx), 240, DescribeContextWaitFailure(ctx));
            Assert.IsTrue(TryGetLocalActorPosition(ctx, out var start), DescribeContextWaitFailure(ctx));

            ctx.SubmitHudSkillAim(slot: 3, aimDx: 1f, aimDz: 0f);
            FlowTick(flow, 2);
            yield return TickUntil(
                flow,
                () => TryGetLocalActorPosition(ctx, out var current) && current.x > start.x + 0.1f && current.y > start.y + 0.08f,
                180,
                DescribeSkill3MovementFailure(ctx, start, 0f, 0f));

            yield return TickUntil(
                flow,
                () => TryGetLocalActorPosition(ctx, out var current) && current.y <= start.y + 0.05f && current.x > start.x + 0.1f,
                120,
                $"Lian Po skill 3 first stage did not land before inserted skill 1. start={start}, lastFrame={ctx.LastFrame}, logicTime={ctx.LogicTimeSeconds:F3}");

            Assert.IsTrue(TryGetLocalActorPosition(ctx, out var beforeSkill1), "Local actor position should be readable before inserted skill 1.");
            ctx.SubmitHudSkillAim(slot: 1, aimDx: 1f, aimDz: 0f);
            FlowTick(flow, 2);

            yield return TickUntil(
                flow,
                () => TryGetLocalActorPosition(ctx, out var current) && current.x > beforeSkill1.x + 0.1f,
                120,
                DescribeMovementFailure(ctx, beforeSkill1));

            Assert.IsTrue(TryGetLocalActorPosition(ctx, out var afterSkill1), "Local actor position should be readable after inserted skill 1.");
            var minXAfterSkill1 = afterSkill1.x;
            var minObservedX = afterSkill1.x;
            var maxObservedHeight = afterSkill1.y;
            for (var i = 0; i < 90; i++)
            {
                FlowTick(flow, 1);
                Assert.IsTrue(TryGetLocalActorPosition(ctx, out var current), "Local actor position should remain readable while skill 3 resumes.");
                minObservedX = Mathf.Min(minObservedX, current.x);
                maxObservedHeight = Mathf.Max(maxObservedHeight, current.y);
                yield return null;
            }

            Assert.GreaterOrEqual(minObservedX, minXAfterSkill1 - 0.15f, $"Lian Po skill 3 later stages should continue from current position instead of pulling back to the old aim point. start={start}, beforeSkill1={beforeSkill1}, afterSkill1={afterSkill1}, minObservedX={minObservedX:F3}");
            Assert.Greater(maxObservedHeight - start.y, 0.08f, $"Lian Po skill 3 later stages should still jump vertically after inserted skill 1. start={start}, maxObservedHeight={maxObservedHeight:F3}");
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_CameraResolvesAndFollowsLocalActorWithoutSkillInput()
        {
            var scene = DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            Assert.IsTrue(scene.IsValid(), "Unified gameplay scene should load for the local MOBA profile.");

            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry, "Demo scene must contain a GameEntry.");

            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            Assert.IsNotNull(flow, "GameEntry must expose GameFlowDomain after Awake.");

            flow.StartWithPersistentSettingsSync();
            FlowTick(flow, 2);
            flow.EnterBattle(new TestBattleBootstrapper());
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 2400, "Battle flow did not reach InMatch.");

            Assert.IsTrue(entry.TryGet(out BattleContext ctx), "BattleContext must be attached after entering battle.");
            yield return TickUntil(flow, () => ctx.Session != null && ctx.EntityQuery != null, 240, DescribeContextWaitFailure(ctx));
            Assert.IsTrue(TryResolveLocalActorId(ctx, out var actorId), "Local actor mapping and transform should be ready.");

            ctx.LocalActorId = 0;
            yield return TickUntil(
                flow,
                () => ctx.LocalActorId == actorId,
                30,
                "Camera follow should resolve the local actor after battle entities load without requiring skill input.");

            var camera = Camera.main;
            Assert.IsNotNull(camera, "Demo scene must provide a main camera.");
            FlowTick(flow, 2);
            var cameraStart = camera.transform.position;
            Assert.IsTrue(ctx.EntityQuery.TryGetTransform(new BattleNetId(actorId), out var transform) && transform != null, "Local actor transform should be available before movement.");
            Assert.IsTrue(TrySetActorPosition(ctx, actorId, transform.Position + new Vector3(4f, 0f, 0f)), "Local actor should be movable for camera follow validation.");

            yield return TickUntil(
                flow,
                () => camera.transform.position.x > cameraStart.x + 0.1f,
                30,
                $"Camera should continuously follow normal actor movement. start={cameraStart}, current={camera.transform.position}");
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_Player2RemainsAliveWithoutInputForFifteenSeconds()
        {
            var scene = DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            Assert.IsTrue(scene.IsValid(), "Unified gameplay scene should load for the local MOBA profile.");

            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry, "Demo scene must contain a GameEntry.");
            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            Assert.IsNotNull(flow, "GameEntry must expose GameFlowDomain after Awake.");

            flow.StartWithPersistentSettingsSync();
            FlowTick(flow, 2);
            if (!entry.TryGet(out BattleContext activeContext) || activeContext?.Session == null)
            {
                flow.EnterBattle(new TestBattleBootstrapper());
            }
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 18000, "Battle flow did not reach InMatch.");

            Assert.IsTrue(entry.TryGet(out BattleContext ctx), "BattleContext must be attached after entering battle.");
            yield return TickUntil(flow, () => IsLocalActorReady(ctx), 240, DescribeContextWaitFailure(ctx));
            Assert.IsTrue(ctx.Session.TryGetWorld(out var world), "Battle world must be available.");
            Assert.IsTrue(world.Services.TryResolve<MobaPlayerActorMapService>(out var playerActors), "Player actor map must be available.");
            Assert.IsTrue(playerActors.TryGetActorId(new PlayerId("p2"), out var player2ActorId), "Player p2 must have a spawned actor.");
            Assert.IsTrue(world.Services.TryResolve<MobaActorLookupService>(out var actors), "Actor lookup must be available.");
            Assert.IsTrue(actors.TryGetActorEntity(player2ActorId, out var player2) && player2 != null, "Player p2 actor must be registered.");

            var startHp = player2.GetMobaAttrs().Hp;
            var observedDeath = false;
            var observedPositionReset = false;
            var minHp = startHp;
            var lastHp = startHp;
            var lastPosition = player2.transform.Value.Position;

            for (var frame = 0; frame < 450; frame++)
            {
                FlowTick(flow, 1);
                if (!actors.TryGetActorEntity(player2ActorId, out player2) || player2 == null || !player2.hasTransform)
                {
                    Assert.Fail($"Player p2 actor disappeared during no-input simulation. frame={frame}, actorId={player2ActorId}");
                }

                var hp = player2.GetMobaAttrs().Hp;
                var position = player2.transform.Value.Position;
                minHp = Mathf.Min(minHp, hp);
                observedDeath |= hp <= 0f;
                observedPositionReset |= DistanceSquared(position, lastPosition) > 0.25f;
                lastHp = hp;
                lastPosition = position;
                yield return null;
            }

            Assert.IsFalse(observedDeath || observedPositionReset,
                $"Player p2 died or respawned without input. actorId={player2ActorId}, startHp={startHp:F3}, minHp={minHp:F3}, endHp={lastHp:F3}, " +
                $"endPosition={lastPosition}, deathObserved={observedDeath}, positionResetObserved={observedPositionReset}, " +
                $"frames={ctx.LastFrame}, logicTime={ctx.LogicTimeSeconds:F3}");
        }

        [UnityTest]
        public IEnumerator UnifiedGameplayScene_LocalBattle_LianPoSkill2RefreshesSkill1CooldownWhenEnemyInRange()
        {
            var scene = DemoGameplayTestLauncher.OpenMobaLocalAndCompose();
            Assert.IsTrue(scene.IsValid(), "Unified gameplay scene should load for the local MOBA profile.");

            var entry = Object.FindObjectOfType<GameEntry>();
            Assert.IsNotNull(entry, "Demo scene must contain a GameEntry.");

            InvokePrivate(entry, "Awake");
            var flow = entry.Get<GameFlowDomain>();
            Assert.IsNotNull(flow, "GameEntry must expose GameFlowDomain after Awake.");

            flow.StartWithPersistentSettingsSync();
            FlowTick(flow, 2);

            flow.EnterBattle(new TestBattleBootstrapper());
            yield return TickUntil(flow, () => flow.CurrentBattlePhase == MobaBattleState.InMatch, 2400, "Battle flow did not reach InMatch.");

            Assert.IsTrue(entry.TryGet(out BattleContext ctx), "BattleContext must be attached after entering battle.");
            yield return TickUntil(flow, () => IsLocalActorReady(ctx), 240, DescribeContextWaitFailure(ctx));
            Assert.IsTrue(TryGetLocalActorPosition(ctx, out var casterPosition), DescribeContextWaitFailure(ctx));
            Assert.IsTrue(TryFindEnemyActor(ctx, out var enemyActorId), "Demo battle should contain an enemy actor.");
            Assert.IsTrue(TrySetActorPosition(ctx, enemyActorId, casterPosition + new Vector3(1.5f, 0f, 0f)), "Enemy should be movable into Lian Po skill 2 range.");
            Assert.IsTrue(TryGetActiveSkillRuntime(ctx, ctx.LocalActorId, skillSlot: 1, skillId: 10010101, out var skill1Runtime), "Lian Po skill 1 runtime should be available.");

            skill1Runtime.CooldownDurationMs = 5000;
            skill1Runtime.CooldownEndTimeMs = 5000;
            ctx.SubmitHudSkillClick(slot: 2);
            FlowTick(flow, 2);

            yield return TickUntil(
                flow,
                () => TryFindActiveAreaRange(40010201, out _),
                15,
                "Lian Po skill 2 should display its warning damage area while charging.");
            Assert.IsTrue(TryFindActiveAreaRange(40010201, out var range), "Lian Po skill 2 warning range should remain active during validation.");
            Assert.AreEqual(7f, range.transform.localScale.x, 0.05f, "Lian Po skill 2 warning range diameter should match its configured 3.5 radius.");
            Assert.AreEqual(7f, range.transform.localScale.z, 0.05f, "Lian Po skill 2 warning range diameter should match its configured 3.5 radius.");

            yield return TickUntil(
                flow,
                () => TryGetActiveSkillRuntime(ctx, ctx.LocalActorId, skillSlot: 1, skillId: 10010101, out var runtime) && runtime.CooldownEndTimeMs <= 0L && runtime.CooldownDurationMs <= 0,
                90,
                $"Lian Po skill 2 should refresh skill 1 cooldown when an enemy is in range. lastFrame={ctx.LastFrame}, logicTime={ctx.LogicTimeSeconds:F3}, cooldownEnd={skill1Runtime.CooldownEndTimeMs}, cooldownDuration={skill1Runtime.CooldownDurationMs}");
        }

        private static IEnumerator TickUntil(GameFlowDomain flow, System.Func<bool> predicate, int maxTicks, string failureMessage)
        {
            for (var i = 0; i < maxTicks; i++)
            {
                FlowTick(flow, 1);
                if (predicate()) yield break;
                yield return null;
            }

            if (GameEntry.IsInitialized && GameEntry.Instance != null &&
                GameEntry.Instance.TryGet(out BattleLoadingScreenFeature loading))
            {
                var snapshot = loading.CurrentSnapshot;
                failureMessage += $" Loading: completed={snapshot.Completed}, success={snapshot.Success}, progress={snapshot.LoadedCount}/{snapshot.TotalCount}, current={snapshot.CurrentAssetKey}, error={snapshot.ErrorMessage}.";
            }

            Assert.Fail(failureMessage);
        }

        private static void FlowTick(GameFlowDomain flow, int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                flow.Tick(FixedDeltaTime);
            }
        }

        private static bool IsLocalActorReady(BattleContext ctx)
        {
            if (ctx == null || ctx.Session == null || ctx.EntityQuery == null) return false;
            if (ctx.LocalActorId <= 0 && TryResolveLocalActorId(ctx, out var actorId))
            {
                ctx.LocalActorId = actorId;
            }

            return ctx.LocalActorId > 0 && TryGetLocalActorPosition(ctx, out _);
        }

        private static bool TryResolveLocalActorId(BattleContext ctx, out int actorId)
        {
            actorId = 0;
            if (ctx?.Session == null) return false;
            if (!ctx.Session.TryGetWorld(out var world) || world?.Services == null) return false;
            if (!world.Services.TryResolve<MobaPlayerActorMapService>(out var playerActorMap) || playerActorMap == null) return false;

            var playerIdValue = ctx.Plan.World.PlayerId;
            var playerId = new PlayerId(string.IsNullOrEmpty(playerIdValue) ? "p1" : playerIdValue);
            if (!playerActorMap.TryGetActorId(playerId, out actorId) || actorId <= 0) return false;
            return ctx.EntityQuery.TryGetTransform(new BattleNetId(actorId), out var transform) && transform != null;
        }

        private static bool TryGetLocalActorPosition(BattleContext ctx, out Vector3 position)
        {
            position = default;
            if (ctx == null || ctx.EntityQuery == null || ctx.LocalActorId <= 0) return false;
            if (!ctx.EntityQuery.TryGetTransform(new BattleNetId(ctx.LocalActorId), out var transform) || transform == null) return false;

            position = transform.Position;
            return true;
        }

        private static bool TryFindEnemyActor(BattleContext ctx, out int enemyActorId)
        {
            enemyActorId = 0;
            if (!TryGetEntityManager(ctx, out var entities)) return false;
            if (!entities.TryGetActorEntity(ctx.LocalActorId, out var local) || local == null) return false;

            var actorIds = new System.Collections.Generic.List<int>(16);
            entities.GetRegisteredActorIds(actorIds);
            for (var i = 0; i < actorIds.Count; i++)
            {
                var actorId = actorIds[i];
                if (actorId <= 0 || actorId == ctx.LocalActorId) continue;
                if (!entities.TryGetActorEntity(actorId, out var candidate) || candidate == null) continue;
                if (!candidate.hasTransform || !candidate.hasAttributeGroup) continue;
                if (local.hasTeam && candidate.hasTeam && local.team.Value.Equals(candidate.team.Value)) continue;

                enemyActorId = actorId;
                return true;
            }

            return false;
        }

        private static bool TrySetActorPosition(BattleContext ctx, int actorId, Vector3 position)
        {
            if (!TryGetEntityManager(ctx, out var entities)) return false;
            if (!entities.TryGetActorEntity(actorId, out var entity) || entity == null || !entity.hasTransform) return false;

            var current = entity.transform.Value;
            var newPosition = ToVec3(position);
            entity.ReplaceTransform(new Transform3(in newPosition, in current.Rotation, in current.Scale));
            return true;
        }

        private static bool TryFindActiveAreaRange(int templateId, out GameObject range)
        {
            range = null;
            var expectedName = $"AreaRange_{templateId}";
            var transforms = Resources.FindObjectsOfTypeAll<Transform>();
            for (var i = 0; i < transforms.Length; i++)
            {
                var candidate = transforms[i]?.gameObject;
                if (candidate == null || !candidate.activeInHierarchy || candidate.name != expectedName) continue;
                if (!candidate.scene.IsValid()) continue;

                range = candidate;
                return true;
            }

            return false;
        }

        private static bool TryGetActiveSkillRuntime(BattleContext ctx, int actorId, int skillSlot, int skillId, out ActiveSkillRuntime runtime)
        {
            runtime = null;
            if (!TryGetActorLookup(ctx, out var actors)) return false;
            return MobaSkillRuntimeAccess.TryGetActiveSkill(actors, actorId, skillSlot, skillId, out runtime);
        }

        private static bool TryGetActorLookup(BattleContext ctx, out MobaActorLookupService actors)
        {
            actors = null;
            if (ctx?.Session == null) return false;
            if (!ctx.Session.TryGetWorld(out var world) || world?.Services == null) return false;
            return world.Services.TryResolve(out actors) && actors != null;
        }

        private static bool TryGetEntityManager(BattleContext ctx, out MobaEntityManager entities)
        {
            entities = null;
            if (ctx?.Session == null) return false;
            if (!ctx.Session.TryGetWorld(out var world) || world?.Services == null) return false;
            return world.Services.TryResolve(out entities) && entities != null;
        }

        private static Vec3 ToVec3(Vector3 value)
        {
            return new Vec3(value.x, value.y, value.z);
        }

        private static float PlanarDistance(Vector3 a, Vector3 b)
        {
            var dx = b.x - a.x;
            var dz = b.z - a.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static float DistanceSquared(Vec3 a, Vec3 b)
        {
            var x = a.X - b.X;
            var y = a.Y - b.Y;
            var z = a.Z - b.Z;
            return x * x + y * y + z * z;
        }

        private static string DescribeContextWaitFailure(BattleContext ctx)
        {
            if (ctx == null) return "BattleContext was not available.";
            return $"Local actor was not ready. hasSession={ctx.Session != null}, localActorId={ctx.LocalActorId}, planPlayerId={ctx.Plan.World.PlayerId}, hasEntityQuery={ctx.EntityQuery != null}, lastFrame={ctx.LastFrame}, logicTime={ctx.LogicTimeSeconds:F3}";
        }

        private static string DescribeMovementFailure(BattleContext ctx, Vector3 start)
        {
            if (!TryGetLocalActorPosition(ctx, out var current))
            {
                return DescribeContextWaitFailure(ctx);
            }

            var moved = PlanarDistance(start, current);
            return $"Lian Po skill 1 did not move the local actor after aim release. start={start}, current={current}, moved={moved:F3}, localActorId={ctx.LocalActorId}, lastFrame={ctx.LastFrame}, logicTime={ctx.LogicTimeSeconds:F3}";
        }

        private static string DescribeSkill3MovementFailure(BattleContext ctx, Vector3 start, float maxPlanarMove, float maxHeightDelta)
        {
            if (!TryGetLocalActorPosition(ctx, out var current))
            {
                return DescribeContextWaitFailure(ctx);
            }

            return $"Lian Po skill 3 did not combine selected-point horizontal movement and vertical jump. start={start}, current={current}, maxMove={maxPlanarMove:F3}, maxHeightDelta={maxHeightDelta:F3}, localActorId={ctx.LocalActorId}, lastFrame={ctx.LastFrame}, logicTime={ctx.LogicTimeSeconds:F3}";
        }

        private static void InvokePrivate(object target, string methodName)
        {
            var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(method, $"Missing private method: {methodName}");
            method.Invoke(target, null);
        }
    }
}
