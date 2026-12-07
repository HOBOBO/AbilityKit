#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.BattleScenario;
using AbilityKit.Core.Eventing;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Demo.Moba.Events.Summon;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Map;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Triggering;
using AbilityKit.Game;
using AbilityKit.Game.Battle.Moba.Config;
using AbilityKit.Game.Battle.Testing;
using AbilityKit.Game.Battle.Vfx;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Battle.Shared.Assets;
using AbilityKit.Protocol.Moba;
using MobaPresentationCueSnapshotCodec = AbilityKit.Protocol.Moba.StateSync.MobaPresentationCueSnapshotCodec;
using AbilityKit.Triggering.Eventing;
using NUnit.Framework;
using UnityEditor;
using SessionState = UnityEditor.SessionState;
using UnityEngine;
using UnityEngine.TestTools;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario.Tests
{
    public sealed class MobaSkillScenarioPlaybackTests
    {
        private const int TibbersBasicAttackSkillId = 30030102;
        private const int TibbersEnragedAttackSkillId = 30030103;
        private const int TibbersHitVfxId = 90033007;

        [TestCase(3005)]
        [TestCase(3003)]
        public void ActorReplay_UsesFormalModelWithIndependentMaterialsAndObservedPoses(int modelId)
        {
            var prefab = new BattleViewModelPrefabResolver().Resolve(MobaConfigLoader.LoadDefault(), modelId).Prefab;
            using var preview = BattleActorReplayPreview.Create(modelId);
            Assert.IsNotNull(preview, "The recorded hero must resolve to its formal model.");
            var authority = new Pose(new Vector3(7f, 0f, -2f), Quaternion.Euler(0f, 45f, 0f));
            var prediction = new Pose(new Vector3(7f, 0f, 1.354f), Quaternion.identity);
            preview.ApplyPoses(null, prediction);
            Assert.IsFalse(preview.AuthorityModel.activeSelf);
            Assert.AreEqual(prediction.position, preview.PredictionModel.transform.position);

            preview.ApplyPoses(authority, prediction);
            Assert.AreEqual(authority.position, preview.AuthorityModel.transform.position);
            Assert.That(Quaternion.Angle(authority.rotation, preview.AuthorityModel.transform.rotation), Is.LessThan(0.01f));
            static Material[] MeshSlots(GameObject actor) => actor.GetComponentsInChildren<Renderer>(true)
                .Where(renderer => renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                .SelectMany(renderer => renderer.sharedMaterials).ToArray();

            var predictionSlots = MeshSlots(preview.PredictionModel);
            CollectionAssert.AreEqual(MeshSlots(prefab), predictionSlots);
            var authoritySlots = MeshSlots(preview.AuthorityModel);
            Assert.AreEqual(predictionSlots.Length, authoritySlots.Length);
            var authorityMaterial = authoritySlots.First(material => material != null);
            CollectionAssert.DoesNotContain(predictionSlots, authorityMaterial);
            for (var slot = 0; slot < authoritySlots.Length; slot++)
                Assert.AreSame(predictionSlots[slot] == null ? null : authorityMaterial, authoritySlots[slot]);
            Assert.AreEqual("Standard", authorityMaterial.shader.name);
            Assert.That(Vector4.Distance(new Color(0.28f, 0.30f, 0.33f), authorityMaterial.color), Is.LessThan(0.0001f));
            Assert.IsNull(authorityMaterial.mainTexture);
            Assert.AreEqual(0f, authorityMaterial.GetFloat("_Glossiness"));

            preview.ApplyPoses(authority, null);
            Assert.IsTrue(preview.AuthorityModel.activeSelf);
            Assert.IsFalse(preview.PredictionModel.activeSelf);
        }

        [UnityTest]
        public IEnumerator LuxR_FromScenario_ConsumesLocalInput()
        {
            Prepare("lux-r");
            yield return new EnterPlayMode();
            yield return WaitForPlayback("lux-r");
            Assert.AreNotEqual("moba.skill_preview", GameEntry.Instance.Get<GameFlowDomain>().CurrentBattleProfileId);
            Assert.IsNotNull(GameObject.Find("BattleHudCanvas"));
            AssertLocalDebugPanelVisibility(true);
            Assert.IsFalse(EditorApplication.isPaused);
        }

        [UnityTest]
        public IEnumerator VeigarQ_Local1v1Parity_ConsumesCooldownAndHitsOnce()
        {
            const string caseId = "veigar-q-1v1-parity";
            Prepare(caseId);
            yield return new EnterPlayMode();
            yield return VerifyVeigarQParity(caseId);
        }

        private static IEnumerator VerifyVeigarQParity(string caseId)
        {
            const int skillId = 30040201;
            var scenario = BattleScenarioCompiler.CompileFile(GetSkillScenarioFile(caseId));
            var expectations = (MobaBattleScenarioAssertions)scenario.Expectations;
            var expectedHp = float.Parse(expectations.State.Single(item => item.Alias == "target" && item.Property == "hp")
                .ExpectedValue, CultureInfo.InvariantCulture);

            long cooldownDuration = 0, remainingCooldown = 0;
            Vector3 casterPosition = default, targetPosition = default;
            Vector3? initialTargetPosition = null;
            float targetHp = 0;
            MobaTraceRegistry trace = null;
            yield return WaitForPlayback(caseId, ObserveWorld);
            ObserveWorld();

            Assert.That(cooldownDuration, Is.EqualTo(6000L));
            Assert.That(remainingCooldown, Is.InRange(1L, cooldownDuration));
            Assert.That(casterPosition, Is.EqualTo(new Vector3(7, 0, -4)));
            Assert.That(initialTargetPosition, Is.EqualTo(new Vector3(9, 0, 1)));
            Assert.That(targetPosition, Is.EqualTo(new Vector3(7, 0, 1)));
            Assert.That(targetHp, Is.EqualTo(expectedHp).Within(0.01f));
            Assert.IsNotNull(trace);
            Assert.That(trace.GetNodesByKind((int)MobaExecutionKind.DamageApply)
                .Count(node => node.Metadata?.ConfigId == skillId), Is.EqualTo(1));

            void ObserveWorld()
            {
                if (GameEntry.Instance == null || !GameEntry.Instance.TryGet(out BattleContext context) ||
                    context.Session == null || !context.CanSubmitGameplayInput || !context.Session.TryGetWorld(out var world)) return;
                var players = world.Services.Resolve<MobaPlayerActorMapService>();
                var registry = world.Services.Resolve<MobaActorRegistry>();
                if (!players.TryGetActorId(new PlayerId("preview_target"), out var targetId) ||
                    !registry.TryGet(targetId, out var target) || !registry.TryGet(context.LocalActorId, out var caster)) return;
                var skill = caster.skillLoadout.ActiveSkills.Single(skill => skill?.SkillId == skillId);
                cooldownDuration = skill.CooldownDurationMs;
                remainingCooldown = skill.CooldownEndTimeMs -
                    MobaSkillRuntimeAccess.GetCurrentTimeMs(world.Services.Resolve<IFrameTime>());
                var casterPose = caster.transform.Value.Position;
                var targetPose = target.transform.Value.Position;
                casterPosition = new Vector3(casterPose.X, casterPose.Y, casterPose.Z);
                targetPosition = new Vector3(targetPose.X, targetPose.Y, targetPose.Z);
                initialTargetPosition ??= targetPosition;
                targetHp = new MobaAttrs(target).Hp;
                trace ??= world.Services.Resolve<MobaTraceRegistry>();
            }
        }

        [UnityTest]
        public IEnumerator PureSkillPreview_PlaysInFreshMatchWithoutHudAndPausesAtEnd()
        {
            Prepare("jinx-w", previewOnly: true);
            yield return new EnterPlayMode();
            yield return VerifyPurePreview();
        }

        [UnityTest]
        public IEnumerator PassivePreview_WithSetupAndScriptedEnemy_CastsFromBothActors()
        {
            const string caseId = "karthus-passive-respawn";
            Prepare(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return WaitForPlayback(caseId, previewOnly: true);
        }

        [UnityTest]
        public IEnumerator MultiAllyPreview_ShieldsBothAlliesButNotControls()
        {
            const string caseId = "lux-w-two-allies";
            Prepare(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return VerifyMultiAllyPreview(caseId);
        }

        private static IEnumerator VerifyMultiAllyPreview(string caseId)
        {
            var shielded = new HashSet<string>();
            var aliases = new[] { "target", "second", "outside", "enemy" };
            yield return WaitForPlayback(caseId, () =>
            {
                if (!GameEntry.IsInitialized || !GameEntry.Instance.TryGet(out BattleContext context) ||
                    context.Session == null || !context.Session.TryGetWorld(out var world)) return;
                var actors = world.Services.Resolve<MobaPlayerActorMapService>();
                var shields = world.Services.Resolve<MobaShieldService>();
                foreach (var alias in aliases)
                    if (actors.TryGetActorId(new PlayerId("preview_" + alias), out var id) && shields.GetTotalRemaining(id) > 0f)
                        shielded.Add(alias);
            }, previewOnly: true);
            CollectionAssert.AreEquivalent(new[] { "target", "second" }, shielded);
        }

        private static IEnumerator VerifyPurePreview()
        {
            Time.captureDeltaTime = 1f / 60f;
            var pausedUpdates = 0;
            var firstPausedFrame = -1;
            var lastPausedFrame = -1;
            var hudPresent = false;
            void ObservePause()
            {
                if (!EditorApplication.isPaused || !GameEntry.IsInitialized ||
                    !GameEntry.Instance.TryGet(out BattleContext context)) return;
                if (pausedUpdates == 0) firstPausedFrame = context.LastFrame;
                lastPausedFrame = context.LastFrame;
                hudPresent |= GameObject.Find("BattleHudCanvas") != null;
                if (++pausedUpdates == 4) EditorApplication.isPaused = false;
            }

            EditorApplication.update += ObservePause;
            try
            {
                var deadline = Time.realtimeSinceStartup + 130f;
                while (pausedUpdates < 4 && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.AreEqual(4, pausedUpdates, "Pure preview did not pause at completion.");
                Assert.Greater(firstPausedFrame, 0);
                Assert.AreEqual(firstPausedFrame, lastPausedFrame);
                Assert.IsFalse(hudPresent);
                Assert.IsNotNull(Camera.main);
                var flow = GameEntry.Instance.Get<GameFlowDomain>();
                Assert.AreEqual("moba.skill_preview", flow.CurrentBattleProfileId);
                var provider = ResourcesBattleAssetDependencyProvider.Default;
                Assert.AreNotSame(provider, flow.PresentationAssets.SelectPreloadDependencies(provider),
                    "Pure preview must opt out of catalog-wide prefab preloading.");
                AssertLocalDebugPanelVisibility(false);
                Assert.IsTrue(GameEntry.Instance.TryGet(out BattleContext context));
                Assert.IsTrue(context.CanSubmitGameplayInput);
                Assert.IsTrue(context.Session.TryGetWorld(out var world));
                var trace = world.Services.Resolve<MobaTraceRegistry>();
                Assert.AreEqual(1, trace.GetNodesByKind((int)MobaExecutionKind.SkillCast)
                    .Count(node => node.Metadata?.ConfigId == 30020201));
                Assert.IsTrue(trace.GetNodesByKind((int)MobaExecutionKind.ProjectileLaunch)
                    .Any(node => node.Metadata?.ConfigId == 32020203));
            }
            finally
            {
                EditorApplication.update -= ObservePause;
                EditorApplication.isPaused = false;
                Time.captureDeltaTime = 0f;
            }
        }

        [UnityTest]
        public IEnumerator JhinR_FromScenario_ConsumesAllFourShots()
        {
            Prepare("jhin-r");
            yield return new EnterPlayMode();
            yield return WaitForPlayback("jhin-r");
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JhinR_FourShots_RenderDistinctMuzzlesAndProjectiles()
        {
            const string caseId = "jhin-r";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureWeaponStages(caseId, new[] { 90013004, 90031010 },
                new[] { 90013005, 90013006 }, new[] { 90013007, 90013008 },
                new[] { 32010401, 32010402 }, new[] { 3, 1 },
                new[] { "Jhin_R_Cast", "Jhin_R_Last_Cast" }, new Vector3(7f, 0f, -4f), Vector3.forward);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JhinR_AngledShots_RenderMuzzleOnCaster()
        {
            const string caseId = "jhin-r-angled-shots";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureWeaponStages(caseId, new[] { 90013004 },
                new[] { 90013005 }, new[] { 90013007 }, new[] { 32010401 }, new[] { 2 },
                new[] { "Jhin_R_Cast" }, new Vector3(7f, 0f, -4f), new Vector3(8f, 0f, 16f).normalized);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxPassive_HeroKill_BoostsRealMovementAndReturnsToBaseline()
        {
            const string caseId = "jinx-passive-hero-kill";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJinxTakedownMovement(caseId);
        }

        private static IEnumerator CaptureJinxTakedownMovement(string caseId)
        {
            const int buffId = 30020020;
            var directory = CreatePreviewEvidenceDirectory(caseId);
            var samples = new List<string>();
            var lastFrame = -1;
            var hasPrevious = false;
            var previousX = 0f;
            var boostedStep = 0f;
            var normalStep = 0f;
            MobaTraceRegistry trace = null;
            yield return WaitForPlayback(caseId, () =>
            {
                if (!TryGetPreviewContext(lastFrame, out var context) || !context.Session.TryGetWorld(out var world)) return;
                var isNextFrame = context.LastFrame == lastFrame + 1;
                lastFrame = context.LastFrame;
                trace ??= world.Services.Resolve<MobaTraceRegistry>();
                if (!world.Services.Resolve<MobaActorRegistry>().TryGet(context.LocalActorId, out var actor)) return;
                var x = actor.transform.Value.Position.X;
                var step = x - previousX;
                previousX = x;
                var canMeasure = hasPrevious && isNextFrame;
                hasPrevious = true;
                if (!canMeasure || Mathf.Abs(step) < .001f || !Object.FindObjectsOfType<Animator>().Any(animator =>
                    animator.isInitialized && animator.GetCurrentAnimatorClipInfo(0).Any(clip => clip.clip.name == "Jinx_Model_Walk"))) return;
                var boosted = actor.hasBuffs && actor.buffs.Active.Any(buff => buff.BuffId == buffId);
                if (boosted && step > 0)
                {
                    if (boostedStep == 0) Capture(directory, "boosted-walk", lastFrame, samples);
                    boostedStep = Mathf.Max(boostedStep, step);
                }
                if (!boosted && boostedStep > 0 && step < 0)
                {
                    if (normalStep == 0) Capture(directory, "normal-walk", lastFrame, samples);
                    normalStep = Mathf.Max(normalStep, -step);
                }
            }, previewOnly: true);

            samples.Add($"boostedStep={boostedStep:F4} normalStep={normalStep:F4}");
            File.WriteAllLines(Path.Combine(directory, "samples.txt"), samples);
            Assert.That(normalStep, Is.GreaterThan(0f), directory);
            Assert.That(boostedStep, Is.GreaterThan(normalStep * 1.10f), directory);
            Assert.That(TraceFrames(trace, MobaExecutionKind.BuffApply, buffId), Has.Length.EqualTo(1), directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxQ_ToggleOnly_PlaysBothSourceClipsAndChangesAttackCandidate()
        {
            const string caseId = "jinx-q-toggle-only";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJinxQToggle(caseId);
        }

        private static IEnumerator CaptureJinxQToggle(string caseId)
        {
            const int weaponModeParameterId = 4;
            const int basicAttackSlot = 5;
            var directory = CreatePreviewEvidenceDirectory(caseId);
            var samples = new List<string>();
            var clips = new[] { "Jinx_Model_Idle_Minigun", "Jinx_Model_SpellQ_MinigunToRocket",
                "Jinx_Model_Idle_Rocket", "Jinx_Model_SpellQ_RocketToMinigun", "Jinx_Model_Idle_Minigun" };
            var candidateIds = new[] { 30020002, 30020003, 30020003, 30020002, 30020002 };
            var modes = new[] { 0f, 1f, 1f, 0f, 0f };
            var firstFrames = new List<int>();
            var reachedMidClip = new bool[clips.Length];
            Animator model = null;
            MobaTraceRegistry trace = null;
            var lastFrame = -1;
            yield return WaitForPlayback(caseId, () =>
            {
                if (!TryGetPreviewContext(lastFrame, out var context) || !context.Session.TryGetWorld(out var world)) return;
                lastFrame = context.LastFrame;
                trace ??= world.Services.Resolve<MobaTraceRegistry>();
                if (model == null)
                    model = Object.FindObjectsOfType<Animator>().FirstOrDefault(animator => animator.isInitialized &&
                        animator.GetComponentInChildren<SkinnedMeshRenderer>() != null);
                if (model == null) return;
                var currentClips = model.GetCurrentAnimatorClipInfo(0);
                var next = firstFrames.Count;
                if (next < clips.Length && currentClips.Any(info => info.clip.name == clips[next]) &&
                    world.Services.Resolve<MobaCharacterHfsmParameterService>().Resolve(context.LocalActorId, weaponModeParameterId) == modes[next])
                {
                    var loadout = world.Services.Resolve<MobaSkillLoadoutService>();
                    Assert.IsTrue(loadout.TryResolveSlot(context.LocalActorId, basicAttackSlot, out var attack), directory);
                    Assert.AreEqual(candidateIds[next], attack.EffectiveSkillId, directory);
                    firstFrames.Add(lastFrame);
                    samples.Add($"frame={lastFrame} clip={clips[next]} mode={modes[next]} attack={attack.EffectiveSkillId}");
                    if (next % 2 == 0) Capture(directory, $"stage-{next}-idle", lastFrame, samples);
                }

                var stage = firstFrames.Count - 1;
                if (stage >= 0 && stage % 2 == 1 && !reachedMidClip[stage] &&
                    currentClips.Any(info => info.clip.name == clips[stage]) &&
                    model.GetCurrentAnimatorStateInfo(0).normalizedTime >= .5f)
                {
                    reachedMidClip[stage] = true;
                    Capture(directory, $"stage-{stage}-switch", lastFrame, samples);
                }
            }, previewOnly: true);

            File.WriteAllLines(Path.Combine(directory, "samples.txt"), samples);
            Assert.That(firstFrames, Has.Count.EqualTo(clips.Length), directory);
            Assert.IsTrue(reachedMidClip[1] && reachedMidClip[3], directory);
            Assert.IsNotNull(trace, directory);
            var casts = TraceFrames(trace, MobaExecutionKind.SkillCast, 30020101);
            Assert.That(casts, Has.Length.EqualTo(2), directory);
            Assert.That(firstFrames[1], Is.InRange(casts[0], casts[1] - 1), directory);
            Assert.That(firstFrames[3], Is.GreaterThanOrEqualTo(casts[1]), directory);
            Assert.That(trace.GetNodesByKind((int)MobaExecutionKind.ProjectileLaunch), Is.Empty, directory);
            Assert.That(trace.GetNodesByKind((int)MobaExecutionKind.DamageApply), Is.Empty, directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxQ_RangeEdge_RendersBothMuzzlesAndProjectiles()
        {
            const string caseId = "jinx-q-range-edge";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureWeaponStages(caseId, new[] { 90032001, 90032003 },
                new[] { 90032002, 90032005 }, new[] { 90032004 },
                new[] { 32020201, 32020202 }, new[] { 1, 1 },
                new[] { "Jinx_AA_Minigun_Cast", "Jinx_AA_Rocket_Cast" });
        }

        private static IEnumerator CaptureWeaponStages(string caseId, int[] muzzleIds, int[] flightIds,
            int[] impactIds, int[] projectileIds, int[] expectedShots, string[] muzzlePrefabs,
            Vector3? muzzleAnchor = null, Vector3? muzzleFacing = null)
        {
            var directory = CreatePreviewEvidenceDirectory(caseId);
            var ids = muzzleIds.Concat(flightIds).Concat(impactIds).ToArray();
            var effects = ids.Select((id, index) => new PreviewEffectSample(id.ToString(),
                index < muzzlePrefabs.Length ? muzzlePrefabs[index] : string.Empty, id)).ToArray();
            var starts = ids.ToDictionary(id => id, _ => new List<int>());
            var previouslyActive = new HashSet<int>();
            var samples = new List<string>();
            var lastFrame = -1;
            MobaTraceRegistry trace = null;
            yield return WaitForPlayback(caseId, () =>
            {
                if (!TryGetPreviewContext(lastFrame, out var context) || !context.Session.TryGetWorld(out var world)) return;
                lastFrame = context.LastFrame;
                trace ??= world.Services.Resolve<MobaTraceRegistry>();
                var active = Object.FindObjectsOfType<Transform>();
                for (var index = 0; index < ids.Length; index++)
                {
                    var id = ids[index];
                    var matching = active.Where(effects[index].Matches).ToArray();
                    var count = matching.Length;
                    Assert.That(count, Is.LessThanOrEqualTo(1), $"Duplicate VFX {id} at {lastFrame}. {directory}");
                    if (count == 0) previouslyActive.Remove(id);
                    else if (previouslyActive.Add(id)) starts[id].Add(lastFrame);
                    if (count == 1 && index < muzzleIds.Length && muzzleAnchor.HasValue)
                    {
                        Assert.That(DistanceOnGround(matching[0].position, muzzleAnchor.Value), Is.LessThan(.3f),
                            $"Muzzle {id} must be based on the caster, not the combat target. {directory}");
                        if (muzzleFacing.HasValue)
                            Assert.That(Vector3.Dot(matching[0].forward, muzzleFacing.Value), Is.GreaterThan(.95f), directory);
                    }
                    effects[index].Observe(active, lastFrame, directory, samples);
                }
            }, previewOnly: true);

            for (var index = 0; index < ids.Length; index++)
                samples.Add($"{effects[index].Summary} starts=[{string.Join(",", starts[ids[index]])}]");
            File.WriteAllLines(Path.Combine(directory, "samples.txt"), samples);
            Assert.IsNotNull(trace, directory);
            for (var mode = 0; mode < projectileIds.Length; mode++)
            {
                var launch = TraceFrames(trace, MobaExecutionKind.ProjectileLaunch, projectileIds[mode]);
                var hit = TraceFrames(trace, MobaExecutionKind.ProjectileHit, projectileIds[mode]);
                Assert.That(hit, Has.Length.EqualTo(expectedShots[mode]), directory);
                Assert.That(starts[muzzleIds[mode]], Has.Count.EqualTo(hit.Length), directory);
                Assert.That(starts[flightIds[mode]], Has.Count.EqualTo(hit.Length), directory);
                for (var shot = 0; shot < hit.Length; shot++)
                {
                    var muzzle = starts[muzzleIds[mode]][shot];
                    var flight = starts[flightIds[mode]][shot];
                    Assert.IsTrue(launch.Any(frame => Mathf.Abs(frame - flight) <= 3), directory);
                    Assert.That(muzzle, Is.InRange(flight - 3, hit[shot]), directory);
                    Assert.That(flight, Is.LessThan(hit[shot]), directory);
                }
                Assert.IsTrue(effects[muzzleIds.Length + mode].Moved, directory);
            }
            foreach (var effect in effects) effect.AssertPlayed(directory);
        }

        [UnityTest]
        public IEnumerator JhinQ_FromScenario_ConsumesAllFourHits()
        {
            const string caseId = "jhin-q-four-hits";
            Prepare(caseId);
            yield return new EnterPlayMode();
            yield return WaitForPlayback(caseId);
            Assert.IsTrue(GameEntry.Instance.TryGet(out BattleContext context));
            Assert.IsTrue(context.Session.TryGetWorld(out var world));
            var trace = world.Services.Resolve<MobaTraceRegistry>();
            Assert.AreEqual(4, trace.GetNodesByKind((int)MobaExecutionKind.ProjectileHit)
                .Count(node => node.Metadata?.ConfigId == 32010101));
        }

        [UnityTest]
        public IEnumerator JhinQ_FourImpacts_RenderInOrder()
        {
            const string caseId = "jhin-q-four-hits";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJhinQImpacts(caseId, 4);
        }

        [UnityTest]
        public IEnumerator JhinQ_ShortChain_DoesNotRenderLaterImpacts()
        {
            const string caseId = "jhin-q-short-chain";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJhinQImpacts(caseId, 1);
        }

        private static IEnumerator CaptureJhinQImpacts(string caseId, int expectedHits)
        {
            const int flightVfxId = 90013001;
            var ids = new[] { 90013016, 90013022, 90013023, 90013024 };
            var impacts = new List<PresentationCueData>();
            var matched = new HashSet<int>();
            var arrivals = new List<(int Vfx, int Instance, int Frame)>();
            var flightEnded = false;
            var flightSamples = new List<(int Frame, int Instance, Vector3 Position)>();
            var firstBouncePeakY = float.NegativeInfinity;
            yield return CaptureScenarioVfx(caseId, ids.Take(expectedHits).Append(flightVfxId).ToArray(), (context, effects) =>
            {
                var flight = effects.SingleOrDefault(effect => effect.VfxId == flightVfxId);
                if (flight != null)
                {
                    Assert.IsFalse(flightEnded, "The flight must remain continuous until the last impact.");
                    flightSamples.Add((context.LastFrame, flight.GetInstanceID(), flight.transform.position));
                }
                else if (flightSamples.Count > 0)
                {
                    Assert.That(arrivals, Has.Count.EqualTo(expectedHits), "Flight recycled before the last impact.");
                    flightEnded = true;
                }
                if (expectedHits > 1 && arrivals.Count == 1 && flight != null)
                {
                    firstBouncePeakY = Mathf.Max(firstBouncePeakY, flight.transform.position.y);
                }
                for (var index = 0; index < ids.Length; index++)
                {
                    var instances = effects.Where(effect => effect.VfxId == ids[index]).ToArray();
                    Assert.That(instances, Has.Length.LessThanOrEqualTo(1), "A hit visual must not spawn twice.");
                    if (instances.Length == 0) continue;
                    Assert.Less(index, expectedHits);
                    var branchName = $"FX_Q_Explosion_{index + 1}";
                    var branch = instances[0].GetComponentsInChildren<Transform>(true).SingleOrDefault(node => node.name == branchName);
                    Assert.That(branch, Is.Not.Null, branchName);
                    Assert.That(branch.gameObject.activeInHierarchy, Is.True, branchName);
                    var inactiveLayers = branch.GetComponentsInChildren<Transform>(true)
                        .Where(node => !node.gameObject.activeSelf).Select(node => node.name);
                    Assert.That(inactiveLayers, Is.EquivalentTo(new[] { "PS_SmokeGround" }), branchName);
                    var impact = impacts.FirstOrDefault(cue => cue.VfxId == ids[index]);
                    if (impact.Positions == null || impact.Positions.Count != 1) continue;
                    var point = impact.Positions[0];
                    var actual = instances[0].transform.position;
                    Assert.That(Vector2.Distance(new Vector2(actual.x, actual.z), new Vector2(point.X, point.Z)),
                        Is.LessThan(0.15f));
                    if (matched.Add(ids[index]))
                    {
                        Assert.IsNotNull(flight, $"Flight is missing at impact {index + 1}.");
                        Assert.That(Vector3.Distance(flight.transform.position, new Vector3(point.X, point.Y, point.Z)),
                            Is.LessThan(0.02f), $"Flight has not arrived at impact {index + 1}.");
                        arrivals.Add((ids[index], instances[0].GetInstanceID(), context.LastFrame));
                    }
                    else
                    {
                        Assert.That(instances[0].GetInstanceID(), Is.EqualTo(arrivals.Single(arrival => arrival.Vfx == ids[index]).Instance));
                    }
                }
            }, cues => impacts.AddRange(cues.Where(cue => cue.Domain == PresentationCueDomain.Projectile &&
                cue.Stage == PresentationCueStage.Executed && cue.TemplateId == 32010101)),
                forbiddenIds: ids.Skip(expectedHits).ToArray(), sampleEveryRender: true);
            impacts = impacts.GroupBy(cue => (cue.InstanceId, cue.SourceFrame, cue.LifecycleReason, cue.VfxId, cue.TargetActorId))
                .Select(group => group.First()).ToList();
            foreach (var impact in impacts)
            {
                var point = impact.Positions[0];
                TestContext.WriteLine(System.FormattableString.Invariant($"hit {impact.LifecycleReason} @{impact.SourceFrame}: {point.X:F3},{point.Y:F3},{point.Z:F3}"));
            }
            foreach (var sample in flightSamples)
                TestContext.WriteLine(System.FormattableString.Invariant($"flight @{sample.Frame}: {sample.Position.x:F3},{sample.Position.y:F3},{sample.Position.z:F3}"));
            Assert.That(flightSamples.Select(sample => sample.Instance).Distinct().Count(), Is.EqualTo(1));
            Assert.IsTrue(flightEnded, "Flight must be released after showing the last impact.");
            CollectionAssert.AreEqual(ids.Take(expectedHits), arrivals.Select(arrival => arrival.Vfx));
            foreach (var arrival in arrivals)
                TestContext.WriteLine($"arrival {arrival.Vfx} @{arrival.Frame}");
            CollectionAssert.AreEqual(ids.Take(expectedHits).ToArray(), impacts.Select(cue => cue.VfxId).ToArray());
            CollectionAssert.AreEqual(Enumerable.Range(1, expectedHits), impacts.Select(cue => cue.LifecycleReason));
            if (expectedHits == 4)
                CollectionAssert.AreEqual(new[] { 4, 14, 12 }, impacts.Zip(impacts.Skip(1), (a, b) => b.SourceFrame - a.SourceFrame));
            Assert.AreEqual(1, impacts.Select(cue => cue.InstanceId).Distinct().Count());
            Assert.AreEqual(expectedHits, impacts.Select(cue => cue.TargetActorId).Distinct().Count());
            CollectionAssert.AreEquivalent(ids.Take(expectedHits), matched);
            if (expectedHits > 1)
            {
                var firstImpactY = impacts[0].Positions[0].Y;
                var secondImpactY = impacts[1].Positions[0].Y;
                Assert.That(firstBouncePeakY - firstImpactY, Is.GreaterThan(0.3f),
                    "The flight view must visibly rise between the first two impacts.");
                Assert.That(Mathf.Max(firstBouncePeakY, secondImpactY) - firstImpactY, Is.InRange(0.7f, 1.4f),
                    "The first rebound, including its final hit point, must stay below the previous high arc.");
            }
        }

        [UnityTest]
        public IEnumerator LuxW_RoundTrip_RendersShieldsOnTheCorrectActors()
        {
            const string caseId = "lux-w";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureLuxWRoundTrip(caseId);
        }

        private static IEnumerator CaptureLuxWRoundTrip(string caseId)
        {
            var ally = 0;
            var amounts = new List<float>();
            var cues = new List<PresentationCueData>();
            var casterEffects = new HashSet<int>();
            var allyShieldVisible = false;
            yield return CaptureScenarioVfx(caseId, new[] { 90037017, 90037018, 90037019 }, (context, effects) =>
            {
                if (context.Session == null || !context.Session.TryGetWorld(out var world)) return;
                if (!world.Services.Resolve<MobaPlayerActorMapService>().TryGetActorId(new PlayerId("preview_target"), out ally)) return;
                var shields = world.Services.Resolve<MobaShieldService>();
                var remaining = shields.GetTotalRemaining(ally);
                if (remaining > 0 && !amounts.Contains(remaining)) amounts.Add(remaining);
                foreach (var effect in effects.Where(effect => effect.VfxId == 90037018 || effect.VfxId == 90037019))
                {
                    if (effect.VfxId == 90037019)
                        AssertSourceLayers(effect.transform, "Fx_ShieldUp", "Fx_ShieldUp/Fx_HorizontalLines");
                    var position = effect.transform.position;
                    var center = new Vector2(position.x, position.z);
                    if (Vector2.Distance(center, new Vector2(7, -4)) < 0.15f &&
                        shields.GetTotalRemaining(context.LocalActorId) > 0f)
                        casterEffects.Add(effect.VfxId);
                    if (effect.VfxId == 90037019 && remaining > 0f &&
                        Vector2.Distance(center, new Vector2(7, 1)) < 0.15f)
                        allyShieldVisible = true;
                }
            }, entries => cues.AddRange(entries.Where(cue => cue.Stage == PresentationCueStage.Executed &&
                (cue.VfxId == 90037018 || cue.VfxId == 90037019))));
            cues = cues.GroupBy(cue => cue.Sequence).Select(group => group.First()).ToList();
            Assert.That(amounts, Has.Count.EqualTo(2));
            Assert.That(amounts[1], Is.EqualTo(amounts[0] * 2).Within(0.01f));
            Assert.AreEqual(2, cues.Count(cue => cue.VfxId == 90037019 && cue.TargetActorId == ally));
            CollectionAssert.AreEquivalent(new[] { 90037018, 90037019 }, casterEffects);
            Assert.IsTrue(allyShieldVisible, "ShieldUp must also render at the ally contact target.");
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator LuxW_RoundTrip_RendersWeaponActivationOnLaunchAndReturn()
        {
            const string caseId = "lux-w";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureLuxWWeaponActivation(caseId);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator LuxW_CasterDies_RetiresProjectileWithoutReturnEffects()
        {
            const string caseId = "lux-w-no-return";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureLuxWWithoutReturn(caseId);
        }

        private static IEnumerator CaptureLuxWWithoutReturn(string caseId)
        {
            var playback = new AttachedEffectPlayback(caseId, 90037020);
            var flight = new PreviewEffectSample("outbound", "W_Missile_Position", 90037017);
            var allyShield = new PreviewEffectSample("ally-shield", "Lux_DarkStar_W_ShieldUp", 90037019,
                filter: node => DistanceOnGround(node.position, new Vector3(7, 0, 1)) < .15f);
            var catchShield = new PreviewEffectSample("return-shield", "Lux_DarkStar_W_ShieldReturn", 90037018);
            var allyAmounts = new HashSet<float>();
            var deathFrame = -1;
            var lastShield = 0f;
            yield return playback.ObserveWithContext(context =>
            {
                Assert.IsTrue(context.Session.TryGetWorld(out var world));
                var actors = world.Services.Resolve<MobaPlayerActorMapService>();
                if (!actors.TryGetActorId(new PlayerId("preview_target"), out var allyId)) return;
                lastShield = world.Services.Resolve<MobaShieldService>().GetTotalRemaining(allyId);
                if (lastShield > 0f) allyAmounts.Add(lastShield);
                if (deathFrame < 0 && world.Services.Resolve<MobaActorRegistry>().TryGet(context.LocalActorId, out var caster) &&
                    caster.GetMobaAttrs().Hp <= 0f)
                    deathFrame = context.LastFrame;
            }, flight, allyShield, catchShield);

            var launch = playback.FindFrame(MobaExecutionKind.ProjectileLaunch, 32070301);
            var hit = playback.FindFrame(MobaExecutionKind.ProjectileHit, 32070301);
            Assert.That(launch, Is.GreaterThanOrEqualTo(0), playback.Directory);
            Assert.That(hit, Is.GreaterThan(launch), playback.Directory);
            Assert.That(deathFrame, Is.GreaterThan(hit), playback.Directory);
            Assert.That(allyAmounts, Has.Count.EqualTo(1), playback.Directory);
            Assert.That(lastShield, Is.Zero, playback.Directory);
            flight.AssertPlayed(playback.Directory);
            allyShield.AssertPlayed(playback.Directory);
            Assert.That(flight.Moved, Is.True, playback.Directory);
            Assert.That(playback.RequestFrames, Has.Count.EqualTo(1), playback.Directory);
            Assert.That(catchShield.FirstFrame, Is.EqualTo(-1), playback.Directory);
        }

        private static IEnumerator CaptureLuxWWeaponActivation(string caseId)
        {
            const int mainAsset = 90037020;
            const int altAsset = 90037021;
            const string mainPrefab = "Lux_DarkStar_W_WeaponActivation";
            const string altPrefab = "Lux_DarkStar_W_WeaponActivationAlt";
            const string hand = "root/spine/chest/R_Shoulder/R_UpArm/R_ForeArm/R_Hand/";
            var playback = new AttachedEffectPlayback(caseId, mainAsset);
            var launch = new PreviewEffectSample("weapon-launch", mainPrefab, mainAsset,
                filter: _ => playback.RequestFrames.Count == 1);
            var returned = new PreviewEffectSample("weapon-return", mainPrefab, mainAsset,
                filter: _ => playback.RequestFrames.Count == 2);
            var alt = new PreviewEffectSample("weapon-alt", altPrefab, altAsset);
            var shield = new PreviewEffectSample("return-shield", "Lux_DarkStar_W_ShieldReturn", 90037018);
            var resolvedSockets = new HashSet<string>();
            yield return playback.ObserveWithContext(context =>
            {
                foreach (var instance in Object.FindObjectsOfType<Transform>().Where(node => launch.Matches(node) || alt.Matches(node)))
                {
                    var state = instance.GetComponent<AbilityKit.Game.Platform.Unity.Presentation.UnityPresentationInstanceState>();
                    if (state == null || state.AttachmentTarget == null) continue;
                    var socket = launch.Matches(instance)
                        ? "WEAPON/BUFFBONE_GLB_WEAPON_1/BUFFBONE_CSTM_WEAPON_4"
                        : "WEAPON_b/BUFFBONE_CSTM_WEAPON_1/BUFFBONE_CSTM_WEAPON_2";
                    var animator = state.AttachmentTarget.GetComponentInParent<Animator>();
                    Assert.That(animator, Is.Not.Null, playback.Directory);
                    Assert.That(state.AttachmentTarget, Is.EqualTo(animator.transform.Find(hand + socket)), playback.Directory);
                    Assert.That(state.Request.Attachment.ActorId, Is.EqualTo(context.LocalActorId), playback.Directory);
                    resolvedSockets.Add(socket);
                }
            }, launch, returned, alt, shield);

            var launchFrame = playback.FindFrame(MobaExecutionKind.ProjectileLaunch, 32070301);
            Assert.That(launchFrame, Is.GreaterThanOrEqualTo(0), playback.Directory);
            Assert.That(resolvedSockets, Has.Count.EqualTo(2), playback.Directory);
            Assert.That(playback.RequestFrames, Has.Count.EqualTo(2), playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain("Lux_Model_SpellW"), playback.Directory);
            Assert.That(launch.FirstFrame, Is.InRange(launchFrame, launchFrame + 4), playback.Directory);
            Assert.That(returned.FirstFrame, Is.InRange(shield.FirstFrame - 2, shield.FirstFrame + 2), playback.Directory);
            Assert.That(returned.FirstFrame, Is.GreaterThan(launch.LastFrame), playback.Directory);
            launch.AssertPlayed(playback.Directory);
            returned.AssertPlayed(playback.Directory);
            alt.AssertPlayed(playback.Directory);
            shield.AssertPlayed(playback.Directory);
        }

        [UnityTest]
        public IEnumerator KarthusR_MultiTarget_RendersWarningAndImpact()
        {
            const string caseId = "karthus-r-multi-target";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureKarthusR(caseId, interrupted: false);
        }

        [UnityTest]
        public IEnumerator KarthusR_Interrupted_ReleasesWarningsWithoutImpact()
        {
            const string caseId = "karthus-r-interrupted";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureKarthusR(caseId, interrupted: true);
        }

        [UnityTest]
        public IEnumerator KarthusR_Stunned_ReleasesWarningsWithoutImpact()
        {
            const string caseId = "karthus-r-stun-interrupt";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureKarthusR(caseId, interrupted: true);
        }

        private static IEnumerator CaptureKarthusR(string caseId, bool interrupted)
        {
            var warnings = new HashSet<int>();
            var released = new HashSet<int>();
            var impactCenters = new HashSet<Vector2>();
            var ids = interrupted ? new[] { 90036013 } : new[] { 90036013, 90036012 };
            yield return CaptureScenarioVfx(caseId, ids, (_, effects) =>
            {
                foreach (var effect in effects)
                    AssertKarthusRPhaseParticles(effect);
                foreach (var impact in effects.Where(effect => effect.VfxId == 90036012))
                {
                    var position = impact.transform.position;
                    impactCenters.Add(new Vector2(position.x, position.z));
                }
            }, entries =>
            {
                foreach (var cue in entries.Where(cue => cue.VfxId == 90036013 || cue.TemplateId == 90036013))
                {
                    if (cue.Stage == PresentationCueStage.Started) warnings.Add(cue.TargetActorId);
                    if (cue.Stage == PresentationCueStage.Removed || cue.Stage == PresentationCueStage.Expired)
                        released.Add(cue.TargetActorId);
                }
            }, forbiddenIds: interrupted ? new[] { 90036012 } : null);
            Assert.That(warnings, Has.Count.EqualTo(2));
            CollectionAssert.AreEquivalent(warnings, released);
            if (interrupted) Assert.IsEmpty(impactCenters);
            else
            {
                Assert.AreEqual(2, impactCenters.Count);
                Assert.IsTrue(impactCenters.Any(point => Vector2.Distance(point, new Vector2(7, 5)) < 0.15f));
                Assert.IsTrue(impactCenters.Any(point => Vector2.Distance(point, new Vector2(11, 2)) < 0.15f));
            }
        }

        private static void AssertKarthusRPhaseParticles(BattleVfxPoolableTag effect)
        {
            var channel = effect.transform.Find("R_Channel/Fx_R");
            Assert.That(channel, Is.Not.Null);
            foreach (var path in new[] { "PS_LightningBolt", "PS_BeamFlashShape", "PS_GlowBeam_Flare",
                "PS_SeekingBeam/PS_StarsGround", "PS_SeekingBeam2/PS_StarsGround", "PS_SeekingBeam3/PS_StarsGround" })
            {
                var inactive = channel.Find(path);
                Assert.That(inactive, Is.Not.Null, path);
                Assert.IsFalse(inactive.gameObject.activeSelf, path);
            }

            var impact = effect.VfxId == 90036012;
            var visiblePath = impact ? "PS_GlowBeam" : "PS_SeekingBeam/PS_GlowSeekingBeam";
            var visible = channel.Find(visiblePath).GetComponent<ParticleSystem>();
            Assert.IsTrue(visible.gameObject.activeInHierarchy && visible.emission.enabled, visiblePath);
            if (impact)
                Assert.IsFalse(effect.transform.Find("Fx_SpellR_Explosion/PS_GlowFAST").gameObject.activeSelf);
        }

        private static IEnumerator CaptureScenarioVfx(string caseId, int[] ids,
            System.Action<BattleContext, BattleVfxPoolableTag[]> observe,
            System.Action<PresentationCueData[]> observeCues, int[] forbiddenIds = null, bool sampleEveryRender = false)
        {
            var directory = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../local/Logs/moba-presentation-scenarios",
                System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"), caseId));
            Directory.CreateDirectory(directory);
            var samples = new List<string>();
            var pixels = ids.ToDictionary(id => id, _ => 0);
            var forbidden = new HashSet<int>(forbiddenIds ?? System.Array.Empty<int>());
            System.IDisposable subscription = null;
            var lastFrame = -1;
            yield return WaitForPlayback(caseId, () =>
            {
                if (!GameEntry.IsInitialized || !GameEntry.Instance.TryGet(out BattleContext context)) return;
                subscription ??= context.FrameSnapshots.Subscribe<PresentationCueData[]>(MobaOpCodes.Snapshot.PresentationCue,
                    (_, entries) => observeCues(entries));
                if ((!sampleEveryRender && context.LastFrame == lastFrame) || Camera.main == null) return;
                lastFrame = context.LastFrame;
                var active = Object.FindObjectsOfType<BattleVfxPoolableTag>()
                    .Where(tag => tag.gameObject.activeInHierarchy && (pixels.ContainsKey(tag.VfxId) ||
                        forbidden.Contains(tag.VfxId))).ToArray();
                Assert.IsFalse(active.Any(tag => forbidden.Contains(tag.VfxId)));
                observe(context, active);
                foreach (var group in active.GroupBy(tag => tag.VfxId))
                {
                    if (pixels[group.Key] > 20) continue;
                    pixels[group.Key] = System.Math.Max(pixels[group.Key], Capture(directory,
                        group.Key.ToString(), lastFrame, samples, group.ToArray(), pixels[group.Key]));
                }
            }, () => subscription?.Dispose(), previewOnly: true);
            File.WriteAllLines(Path.Combine(directory, "samples.txt"), samples);
            foreach (var id in ids) Assert.Greater(pixels[id], 20, $"VFX {id} had no visible pixels. See {directory}.");
            Assert.IsFalse(Object.FindObjectsOfType<BattleVfxPoolableTag>()
                .Any(tag => tag.gameObject.activeInHierarchy && pixels.ContainsKey(tag.VfxId)), directory);
        }

        [UnityTest]
        public IEnumerator JhinAttacks_FromScenario_WalkBetweenShotsAndResumeAfterReload()
        {
            const string caseId = "jhin-basic-attack-locomotion";
            Prepare(caseId);
            yield return new EnterPlayMode();
            yield return VerifyJhinAttackLocomotion(caseId);
        }

        private static IEnumerator VerifyJhinAttackLocomotion(string caseId)
        {
            ActorEntity caster = null;
            MobaTraceRegistry trace = null;
            var walked = new bool[4];
            var stopped = new bool[4];
            var movingAfterShot = -1;
            var lastFrame = -1;
            var sawReload = false;
            var movedDuringReload = false;
            var reloadCast = 0L;
            var positionBeforeMove = 0f;
            var walkHash = Animator.StringToHash("Walk");
            yield return WaitForPlayback(caseId, () =>
            {
                if (!GameEntry.IsInitialized || !GameEntry.Instance.TryGet(out BattleContext context) ||
                    context.LocalActorId <= 0 || context.Session == null ||
                    !context.Session.TryGetWorld(out var world) || context.LastFrame == lastFrame) return;
                lastFrame = context.LastFrame;
                if (caster == null && !world.Services.Resolve<MobaActorRegistry>().TryGet(context.LocalActorId, out caster)) return;
                if (!caster.hasCharacterHfsm) return;
                trace ??= world.Services.Resolve<MobaTraceRegistry>();
                var runtime = caster.characterHfsm.Runtime;
                var action = runtime.Action;
                var next = (int)runtime.ResolveParameter(10);
                var currentX = caster.transform.Value.Position.X;
                if (action.SkillId == 30010605 && action.CastInstanceId > 0)
                {
                    if (!sawReload)
                    {
                        sawReload = true;
                        reloadCast = action.CastInstanceId;
                        positionBeforeMove = currentX;
                        caster.ReplaceMoveInput(-1f, 0f);
                        Assert.IsFalse(world.Services.Resolve<MobaCombatRulesService>().CanAttack(context.LocalActorId));
                    }
                    else
                    {
                        Assert.AreEqual(reloadCast, action.CastInstanceId, "Movement must not restart reload.");
                        if (Mathf.Abs(currentX - positionBeforeMove) > .2f)
                        {
                            movedDuringReload = true;
                            caster.ReplaceMoveInput(0f, 0f);
                        }
                    }
                    return;
                }
                var shot = next >= 2 && next <= 4 ? next - 2 : sawReload && next == 0 ? 3 : -1;
                if (shot < 0 || stopped[shot] || runtime.FactIsCasting) return;
                if (movingAfterShot != shot)
                {
                    if (!action.Path.EndsWith("/idle", System.StringComparison.Ordinal)) return;
                    var expectedSkill = shot == 3 ? 30010601 : 30010602 + shot;
                    var loadout = world.Services.Resolve<MobaSkillLoadoutService>();
                    Assert.IsTrue(loadout.TryGetSkillId(context.LocalActorId, 5, out var effective));
                    Assert.AreEqual(expectedSkill, effective);
                    positionBeforeMove = currentX;
                    movingAfterShot = shot;
                    caster.ReplaceMoveInput(shot % 2 == 0 ? 1f : -1f, 0f);
                }
                else if (!walked[shot])
                {
                    if (Mathf.Abs(currentX - positionBeforeMove) <= .1f ||
                        !action.Path.EndsWith("/moving", System.StringComparison.Ordinal)) return;
                    if (!Object.FindObjectsOfType<Animator>().Any(animator => animator.isInitialized &&
                        animator.GetCurrentAnimatorStateInfo(0).shortNameHash == walkHash)) return;
                    Assert.AreEqual(0, action.CastInstanceId);
                    walked[shot] = true;
                    caster.ReplaceMoveInput(0f, 0f);
                }
                else if (action.Path.EndsWith("/idle", System.StringComparison.Ordinal))
                {
                    stopped[shot] = true;
                }
            }, () =>
            {
                if (caster != null && caster.hasMoveInput) caster.ReplaceMoveInput(0f, 0f);
            });
            Assert.IsTrue(walked.All(value => value), "Expected real displacement and Walk after every shot/reload.");
            Assert.IsTrue(stopped.All(value => value), "Stopping should return to Idle without losing the next round.");
            Assert.IsTrue(movedDuringReload, "Movement must not be blocked by the reload action.");
            Assert.IsNotNull(trace);
            for (var id = 30010601; id <= 30010605; id++)
                Assert.AreEqual(1, trace.GetNodesByKind((int)MobaExecutionKind.SkillCast)
                    .Count(node => node.Metadata?.ConfigId == id), $"Cast count for {id}");
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JhinW_FromScenario_CapturesPresentation()
        {
            PrepareCapture("jhin-w");
            yield return new EnterPlayMode();
            yield return CapturePlayback("jhin-w", 30010201, 32010201, 90013017, 0, 5, 8, 9, 10, 11, 12, 13, 15, 19, 27, 45, 90);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JhinW_FromScenario_RootsHeroMarkedByQ()
        {
            const string caseId = "jhin-w-marked-hero";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJhinWMark(caseId);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JhinW_FromScenario_RootsHeroMarkedByTeammate()
        {
            const string caseId = "jhin-w-ally-marked-hero";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJhinWMark(caseId, teammate: true);
        }

        private static IEnumerator CaptureJhinWMark(string caseId, bool teammate = false)
        {
            var directory = CreatePreviewEvidenceDirectory(caseId);
            var samples = new List<string>();
            var mark = new PreviewEffectSample("mark", "Jhin_Mark_Buff", 90031002);
            var impact = new PreviewEffectSample("w-impact", "Jhin_Battlecast_W_Hit", 90013017);
            var lastFrame = -1;
            MobaTraceRegistry trace = null;
            var firstRootedFrame = -1;
            var lastRootedFrame = -1;
            var start = new Vector3(7f, 0f, 0f);
            var final = start;
            var markFollowedTarget = false;
            yield return WaitForPlayback(caseId, () =>
            {
                if (!TryGetPreviewContext(lastFrame, out var context) || !context.Session.TryGetWorld(out var world)) return;
                lastFrame = context.LastFrame;
                trace ??= world.Services.Resolve<MobaTraceRegistry>();
                if (!world.Services.Resolve<MobaPlayerActorMapService>().TryGetActorId(new PlayerId("preview_target"), out var targetId) ||
                    !world.Services.Resolve<MobaActorRegistry>().TryGet(targetId, out var target)) return;
                var position = target.transform.Value.Position;
                final = new Vector3(position.X, position.Y, position.Z);
                var control = world.Services.Resolve<IMobaTagResultQueryService>().GetResultFlags(targetId);
                if ((control & MobaTagResultFlags.CannotMove) != 0)
                {
                    if (firstRootedFrame < 0) firstRootedFrame = lastFrame;
                    lastRootedFrame = lastFrame;
                    Assert.That(DistanceOnGround(final, start), Is.LessThan(.05f), directory);
                }
                var active = Object.FindObjectsOfType<Transform>();
                var targetShell = active.FirstOrDefault(node => node.name == $"Shell_Character_1002_{targetId}");
                if (targetShell != null)
                {
                    foreach (var instance in active.Where(mark.Matches))
                    {
                        Assert.That(DistanceOnGround(instance.position, targetShell.position), Is.LessThan(.3f), directory);
                        markFollowedTarget |= DistanceOnGround(targetShell.position, start) > .5f;
                    }
                }
                mark.Observe(active, lastFrame, directory, samples);
                impact.Observe(active, lastFrame, directory, samples);
            }, previewOnly: true);
            samples.Add(mark.Summary);
            samples.Add(impact.Summary);
            samples.Add($"root frames={firstRootedFrame}..{lastRootedFrame} final target={final}");
            File.WriteAllLines(Path.Combine(directory, "samples.txt"), samples);
            Assert.IsNotNull(trace, directory);
            var roots = TraceFrames(trace, MobaExecutionKind.BuffApply, 30010222);
            Assert.That(roots, Has.Length.EqualTo(1), directory);
            mark.AssertPlayed(directory);
            impact.AssertPlayed(directory);
            Assert.That(firstRootedFrame, Is.InRange(roots[0], roots[0] + 3), directory);
            Assert.That(lastRootedFrame, Is.GreaterThan(firstRootedFrame), directory);
            Assert.That(final.x, Is.GreaterThan(start.x + .3f), "Target must move after the root expires. " + directory);
            Assert.IsTrue(markFollowedTarget, "The mark must follow the visible target model after it moves. " + directory);
            Assert.That(mark.FirstFrame, Is.LessThan(roots[0]), directory);
            if (teammate)
            {
                var allyHits = TraceFrames(trace, MobaExecutionKind.DamageApply, 30030101);
                var wCasts = TraceFrames(trace, MobaExecutionKind.SkillCast, 30010201);
                Assert.That(allyHits, Has.Length.EqualTo(1), directory);
                Assert.That(wCasts, Has.Length.EqualTo(1), directory);
                Assert.That(mark.FirstFrame, Is.InRange(allyHits[0], wCasts[0] - 1), directory);
            }
            Assert.That(mark.LastFrame, Is.GreaterThan(roots[0] + 90), directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JhinE_FromScenario_CapturesPresentation()
        {
            PrepareCapture("jhin-e");
            yield return new EnterPlayMode();
            yield return CapturePlayback("jhin-e", 30010301, 32010301, 90013018,
                new CastPresentationProbe("Jhin_Model_SpellE", flightVfxId: 90013003, groundVfxId: 90013019, chargeVfxId: 90031011),
                0, 4, 8, 14, 19, 24, 30, 45, 68, 72, 76, 80, 84, 88, 92, 96, 100, 104, 120);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JhinE_ChargesFromScenario_RendersAndReleasesAllFourThrows()
        {
            const string caseId = "jhin-e-charges";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJhinTrapThrows(caseId, expectedThrows: 4);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JhinE_DelayedDetonationScenario_RendersAtTrapCenterAndResamplesTargets()
        {
            const string caseId = "jhin-e-delayed-detonation";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJhinTrapThrows(caseId, expectedThrows: 1, verifyResample: true);
        }

        private static IEnumerator CaptureJhinTrapThrows(string caseId, int expectedThrows, bool verifyResample = false)
        {
            const int skillId = 30010301;
            const int explosionVfxId = 90013018;
            var position = new Vector2(0f, -6f);
            var stages = new[]
            {
                (Id: 90013003, Label: "flight", BodyPath: (string)null),
                (Id: 90013019, Label: "ground", BodyPath: "Trap_1/pCylinder1"),
                (Id: 90031011, Label: "charge", BodyPath: "FX_E_Charge/Trap_1/pCylinder1"),
                (Id: explosionVfxId, Label: "explosion", BodyPath: (string)null),
            };
            var directory = CreatePreviewEvidenceDirectory(caseId);
            var samples = new List<string>();
            var castFrames = new List<int>();
            var activations = stages.ToDictionary(stage => stage.Id, _ => new List<TrapVfxActivation>());
            var active = new Dictionary<BattleVfxPoolableTag, TrapVfxActivation>();
            MobaTraceRegistry trace = null;
            var lastFrame = -1;
            var playingCast = false;
            yield return WaitForPlayback(caseId, () =>
            {
                if (!TryGetPreviewContext(lastFrame, out var context) || !context.Session.TryGetWorld(out var world)) return;
                lastFrame = context.LastFrame;
                trace ??= world.Services.Resolve<MobaTraceRegistry>();

                var playing = Object.FindObjectsOfType<Animator>().Any(animator => animator.isInitialized &&
                    animator.GetComponentsInChildren<SkinnedMeshRenderer>().Any(renderer => renderer.enabled) &&
                    animator.GetCurrentAnimatorClipInfo(0).Any(info => info.clip.name == "Jhin_Model_SpellE"));
                if (playing && !playingCast)
                {
                    castFrames.Add(lastFrame);
                    Capture(directory, $"throw-{castFrames.Count}-cast", lastFrame, samples);
                }
                playingCast = playing;

                foreach (var tag in active.Keys.Where(tag => tag == null || !tag.gameObject.activeInHierarchy).ToArray())
                {
                    active[tag].ReturnFrame = lastFrame;
                    active.Remove(tag);
                }
                foreach (var tag in Object.FindObjectsOfType<BattleVfxPoolableTag>())
                {
                    if (!activations.TryGetValue(tag.VfxId, out var history)) continue;
                    if (!active.TryGetValue(tag, out var activation))
                    {
                        if (tag.VfxId == explosionVfxId)
                        {
                            var branch = tag.GetComponentsInChildren<Transform>(true)
                                .SingleOrDefault(node => node.name == "FX_E_Explosion");
                            Assert.That(branch, Is.Not.Null, directory);
                            Assert.That(branch.gameObject.activeInHierarchy, Is.True, directory);
                            var inactiveLayers = branch.GetComponentsInChildren<Transform>(true)
                                .Where(node => !node.gameObject.activeSelf).Select(node => node.name);
                            Assert.That(inactiveLayers, Is.EquivalentTo(new[] { "PS_MainSphere" }), directory);
                        }
                        var stage = stages.First(item => item.Id == tag.VfxId);
                        var bodyScale = Vector3.zero;
                        if (stage.BodyPath != null)
                        {
                            var body = tag.transform.Find(stage.BodyPath);
                            Assert.That(body, Is.Not.Null, $"Missing {stage.Label} trap mesh: {directory}");
                            Assert.That(body.gameObject.activeInHierarchy && body.TryGetComponent<MeshRenderer>(out var mesh) && mesh.enabled,
                                Is.True, $"Inactive {stage.Label} trap mesh: {directory}");
                            bodyScale = body.lossyScale;
                        }
                        activation = new TrapVfxActivation($"throw-{history.Count + 1}-{stage.Label}", lastFrame, tag.transform.position, bodyScale);
                        history.Add(activation);
                        active.Add(tag, activation);
                    }
                    activation.Observe(tag, lastFrame, directory, samples);
                }
            }, previewOnly: true);

            Capture(directory, "finished", lastFrame, samples);
            File.WriteAllLines(Path.Combine(directory, "samples.txt"), samples.Concat(activations.Values.SelectMany(history => history)
                .Select(sample => $"{sample.Name}: start={sample.StartFrame} return={sample.ReturnFrame} " +
                                  $"position={sample.Position} bodyScale={sample.BodyScale.ToString("F4")} " +
                                  $"travel={sample.Travel:F2} visiblePixels={sample.Pixels}")));
            Assert.IsNotNull(trace, directory);
            var launches = trace.GetNodesByKind((int)MobaExecutionKind.EffectExecution)
                .Where(node => node.Metadata?.ConfigId == skillId).Select(node => node.CreatedFrame).OrderBy(frame => frame).ToArray();
            Assert.That(launches, Has.Length.EqualTo(expectedThrows), directory);
            Assert.That(castFrames, Has.Count.EqualTo(launches.Length), directory);
            Assert.That(active, Is.Empty, $"Trap VFX did not return before preview ended. {directory}");
            Assert.That(EditorApplication.isPaused, Is.True, "Pure preview must pause at completion.");
            foreach (var stage in stages)
                Assert.That(activations[stage.Id], Has.Count.EqualTo(launches.Length), $"{stage.Label}: {directory}");

            for (var index = 0; index < launches.Length; index++)
            {
                var chain = stages.Select(stage => activations[stage.Id][index]).ToArray();
                Assert.That(castFrames[index], Is.InRange(launches[index] - 1, launches[index] + 6), directory);
                Assert.That(chain[0].StartFrame, Is.GreaterThanOrEqualTo(castFrames[index]), directory);
                for (var stageIndex = 1; stageIndex < chain.Length; stageIndex++)
                    Assert.That(chain[stageIndex].StartFrame, Is.GreaterThan(chain[stageIndex - 1].StartFrame), directory);
                Assert.That(chain[0].Travel, Is.GreaterThan(0.1f), directory);
                Assert.That(chain[1].ReturnFrame, Is.InRange(chain[2].StartFrame - 1, chain[2].StartFrame + 1), directory);
                Assert.That(Vector3.Distance(chain[1].BodyScale, chain[2].BodyScale), Is.LessThan(0.001f),
                    $"The fuse changes the trap model scale: {chain[1].BodyScale} -> {chain[2].BodyScale}. {directory}");
                foreach (var sample in chain)
                {
                    Assert.That(sample.ReturnFrame, Is.GreaterThan(sample.StartFrame), sample.Name);
                    Assert.That(sample.Pixels, Is.GreaterThan(20), $"{sample.Name} contributed no visible pixels. {directory}");
                }
                foreach (var sample in chain.Skip(1))
                    Assert.That(Vector2.Distance(position, new Vector2(sample.Position.x, sample.Position.z)),
                        Is.LessThan(0.15f), $"{sample.Name} did not render at the trap center. {directory}");
            }
            if (verifyResample)
            {
                var entry = trace.GetNodesByKind((int)MobaExecutionKind.AreaEnter)
                    .Single(node => node.Metadata?.ConfigId == 42010301);
                var detonation = trace.GetNodesByKind((int)MobaExecutionKind.EffectExecution)
                    .Single(node => node.Metadata?.ConfigId == 30010313);
                var hit = trace.GetNodesByKind((int)MobaExecutionKind.DamageApply)
                    .Single(node => node.Metadata?.ConfigId == skillId);
                Assert.That(entry.Metadata.TargetActorId, Is.Positive, directory);
                Assert.That(hit.Metadata.TargetActorId, Is.Positive.And.Not.EqualTo(entry.Metadata.TargetActorId), directory);
                Assert.That(hit.CreatedFrame, Is.EqualTo(detonation.CreatedFrame).And.GreaterThan(entry.CreatedFrame), directory);
                Assert.That(activations[90031011].Single().StartFrame, Is.InRange(entry.CreatedFrame, entry.CreatedFrame + 4), directory);
                Assert.That(activations[explosionVfxId].Single().StartFrame, Is.InRange(hit.CreatedFrame, hit.CreatedFrame + 4), directory);
            }
            Debug.Log($"[SkillScenarioCapture] {caseId}: {directory}; {launches.Length} rendered throws.");
        }

        private sealed class TrapVfxActivation
        {
            public string Name { get; }
            public int StartFrame { get; }
            public Vector3 Position { get; }
            public Vector3 BodyScale { get; }
            public int ReturnFrame { get; set; } = -1;
            public float Travel { get; private set; }
            public int Pixels { get; private set; }

            public TrapVfxActivation(string name, int frame, Vector3 position, Vector3 bodyScale)
            {
                Name = name;
                StartFrame = frame;
                Position = position;
                BodyScale = bodyScale;
            }

            public void Observe(BattleVfxPoolableTag tag, int frame, string directory, List<string> samples)
            {
                Travel = Mathf.Max(Travel, Vector3.Distance(Position, tag.transform.position));
                if (Pixels <= 20 && tag.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled))
                    Pixels = Mathf.Max(Pixels, Capture(directory, Name, frame, samples, new[] { tag }, previousBest: Pixels));
            }
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator GragasQ_FromScenario_RendersOneBarrelAcrossAllStages()
        {
            const string caseId = "gragas-q";
            PrepareCapture(caseId);
            yield return new EnterPlayMode();
            yield return CaptureGragasQ(caseId, 0, 4, 8, 14, 20, 28, 40, 60, 67, 72, 78, 85, 95, 110, 135);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator GragasQ_NaturalExpiry_RendersOneBarrelThroughDetonation()
        {
            const string caseId = "gragas-q-natural-expiry";
            PrepareCapture(caseId);
            yield return new EnterPlayMode();
            yield return CaptureGragasQ(caseId, 0, 8, 16, 25, 60, 90, 120, 132, 139, 145, 151, 159, 172, 187, 215);
        }

        private static IEnumerator CaptureGragasQ(string caseId, params int[] offsets)
        {
            yield return CapturePlayback(caseId, 30050201, 32050201, 90035007,
                new CastPresentationProbe("Gragas_Model_SpellQ", flightVfxId: 90035009,
                    deployedClip: "Q_deployed", detonationClip: "Q_detonating",
                    inactiveImpactLayers: new[] { "FX_Q_Explosion/PS_Impact_BubblesBig", "FX_Q_Explosion/PS_Impact_BeerDrops" }),
                offsets);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator GragasR_FromScenario_RendersImpactAndShockwaveAtLanding()
        {
            PrepareCapture("gragas-r");
            yield return new EnterPlayMode();
            yield return CapturePlayback("gragas-r", 30050501, 32050501, 90035012,
                new CastPresentationProbe("Gragas_Model_SpellR", flightVfxId: 90035013,
                    impactBranch: "BeerShockwave_1", impactPosition: new Vector2(7f, 2f), expectFlightArc: true,
                    inactiveImpactLayers: new[]
                    {
                        "Gragas_StarGuardian_R_Impact/FX_R_Impact/PS_Impact_Sparkles_BAK",
                        "Gragas_StarGuardian_R_Impact/FX_R_Impact/PS_Impact_BeerDrops",
                    }),
                0, 5, 9, 12, 16, 20, 24, 28, 32, 37, 45, 60, 90);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator GragasR_TwoTargetsFromScenario_RendersOneFullShockwave()
        {
            const string caseId = "gragas-r-two-targets";
            PrepareCapture(caseId);
            yield return new EnterPlayMode();
            yield return CapturePlayback(caseId, 30050501, 32050501, 90035012,
                new CastPresentationProbe("Gragas_Model_SpellR", flightVfxId: 90035013,
                    impactBranch: "BeerShockwave_1", impactPosition: new Vector2(7f, -3f),
                    minImpactBranchFrames: 36, expectFlightArc: true),
                0, 8, 16, 20, 24, 32, 40, 48, 51, 54, 58, 65, 90);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator GragasE_HitFromScenario_RendersDashAndImpact()
        {
            const string caseId = "gragas-e";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureGragasDash(caseId, expectHit: true);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator GragasE_MissFromScenario_RendersDashWithoutImpact()
        {
            const string caseId = "gragas-e-miss";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureGragasDash(caseId, expectHit: false);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator GragasPassive_FromScenario_HealsOnFirstAndNextEligibleCast()
        {
            const string caseId = "gragas-passive-happy-hour";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureGragasHappyHour(caseId);
        }

        private static IEnumerator CaptureGragasHappyHour(string caseId)
        {
            const int cooldownBuff = 30050090;
            var barrel = new PreviewEffectSample("barrel", "Q_Barrel", 90035009);
            var firstDrink = new PreviewEffectSample("first-drink", "Gragas_StarGuardian_W_Cast", 90035016,
                filter: _ => barrel.FirstFrame < 0);
            var secondDrink = new PreviewEffectSample("second-drink", "Gragas_StarGuardian_W_Cast", 90035016,
                filter: _ => barrel.FirstFrame >= 0);
            var playback = new AttachedEffectPlayback(caseId, firstDrink.AssetId);
            var healFrames = new List<int>();
            var previousHp = -1f;
            MobaSourceBuffToken beforeExpiry = default, afterExpiry = default;
            var expiry = -1;
            yield return playback.ObserveWithContext(context =>
            {
                if (!context.Session.TryGetWorld(out var world) ||
                    !world.Services.Resolve<MobaActorRegistry>().TryGet(context.LocalActorId, out var caster)) return;

                var hp = new MobaAttrs(caster).Hp;
                if (previousHp >= 0f && hp - previousHp > 10f) healFrames.Add(context.LastFrame);
                previousHp = hp;
                var buffs = world.Services.Resolve<MobaBuffService>();
                if (buffs.TryReadSourceBuff(context.LocalActorId, cooldownBuff, context.LocalActorId, out var token))
                {
                    if (expiry < 0) beforeExpiry = token;
                    else afterExpiry = token;
                }
                else if (beforeExpiry.RuntimeContextId > 0 && expiry < 0)
                {
                    expiry = context.LastFrame;
                }
            }, barrel, firstDrink, secondDrink);

            firstDrink.AssertPlayed(playback.Directory);
            barrel.AssertPlayed(playback.Directory);
            secondDrink.AssertPlayed(playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain("Gragas_Model_SpellW"));
            Assert.That(playback.CastingClips, Does.Contain("Gragas_Model_SpellQ"));

            var drinkCasts = playback.FindTargets(MobaExecutionKind.SkillCast, 30050301).Select(cast => cast.Frame).OrderBy(frame => frame).ToArray();
            Assert.That(drinkCasts, Has.Length.EqualTo(2), playback.Directory);
            var barrelCast = playback.FindFrame(MobaExecutionKind.SkillCast, 30050201);
            Assert.That(healFrames, Has.Count.EqualTo(2), playback.Directory);
            Assert.That(healFrames[0], Is.InRange(drinkCasts[0], barrelCast - 1), playback.Directory);
            Assert.That(expiry, Is.InRange(barrelCast + 1, drinkCasts[1] - 1), playback.Directory);
            Assert.That(afterExpiry.RuntimeContextId, Is.Positive.And.Not.EqualTo(beforeExpiry.RuntimeContextId), playback.Directory);
            Assert.That(healFrames[1], Is.InRange(drinkCasts[1], secondDrink.LastFrame), playback.Directory);
            Assert.That(firstDrink.FirstFrame, Is.InRange(drinkCasts[0], barrelCast - 1), playback.Directory);
            Assert.That(secondDrink.FirstFrame, Is.GreaterThanOrEqualTo(drinkCasts[1]), playback.Directory);
            File.AppendAllText(Path.Combine(playback.Directory, "samples.txt"),
                $"firstHeal={healFrames[0]} blockedCast={barrelCast} cooldownExpiry={expiry} secondHeal={healFrames[1]}\n");
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator GragasW_FromScenario_RendersOnlyQualifiedAttackImpact()
        {
            const string caseId = "gragas-w";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureGragasDrink(caseId);
        }

        private static IEnumerator CaptureGragasDrink(string caseId)
        {
            var drink = new PreviewEffectSample("drink", "Gragas_StarGuardian_W_Cast", 90035016);
            var impact = new PreviewEffectSample("empowered-hit", "Gragas_StarGuardian_AA_Impact", 90035002);
            var result = new AttachedEffectPlayback(caseId, impact.AssetId);
            var drinkLayersChecked = false;
            yield return result.ObserveWithContext(_ =>
            {
                if (drinkLayersChecked) return;
                var instance = Object.FindObjectsOfType<Transform>().FirstOrDefault(drink.Matches);
                if (instance == null) return;

                var branch = instance.Find("FX_W_Channel");
                Assert.That(branch, Is.Not.Null, result.Directory);
                Assert.That(branch.gameObject.activeInHierarchy, Is.True, result.Directory);
                var inactiveLayers = branch.GetComponentsInChildren<Transform>(true)
                    .Where(node => !node.gameObject.activeSelf).Select(node => node.name);
                Assert.That(inactiveLayers, Is.EquivalentTo(new[]
                {
                    "PS_Impact_BeerDrops", "PS_Impact_BeerDrinkingShapes",
                }), result.Directory);
                drinkLayersChecked = true;
            }, drink, impact);
            Assert.That(drinkLayersChecked, Is.True, result.Directory);
            drink.AssertPlayed(result.Directory);
            impact.AssertPlayed(result.Directory);
            var drinkCast = result.FindFrame(MobaExecutionKind.SkillCast, 30050301);
            Assert.That(drinkCast, Is.GreaterThanOrEqualTo(0), result.Directory);
            Assert.That(drink.FirstFrame - drinkCast, Is.InRange(4, 9),
                $"Drink VFX must wait for the source activation at 1/6s (about 5 ticks at 30 Hz). Cast frame={drinkCast}; {drink.Summary}; {result.Directory}");
            Assert.That(drink.LastFrame - drink.FirstFrame, Is.InRange(22, 27),
                $"Drink VFX must retire after the source's scaled 5/6s window. {drink.Summary}; {result.Directory}");
            Assert.That(drink.ObservedInstances, Is.EqualTo(1), result.Directory);
            Assert.That(result.RequestFrames, Has.Count.EqualTo(1), result.Directory);
            Assert.That(result.CastingClips, Does.Contain("Gragas_Model_SpellW"));
            Assert.That(result.CastingClips, Does.Contain("Gragas_Model_AutoAttack_2"));
            Assert.That(result.CastingClips, Does.Contain("Gragas_Model_AutoAttack"));
            var empowered = result.FindFrame(MobaExecutionKind.SkillCast, 30050701);
            var contact = result.FindFrame(MobaExecutionKind.DamageApply, 30050701);
            var normal = result.FindFrame(MobaExecutionKind.SkillCast, 30050101);
            var splashHits = result.FindTargets(MobaExecutionKind.DamageApply, 30050701);
            Assert.That(splashHits.Select(hit => hit.Target).Distinct().Count(), Is.EqualTo(2), result.Directory);
            Assert.That(splashHits.Select(hit => hit.Target), Is.All.GreaterThan(0), result.Directory);
            Assert.That(splashHits.Select(hit => hit.Frame), Is.EqualTo(new[] { contact, contact }), result.Directory);
            Assert.That(empowered, Is.GreaterThan(drink.FirstFrame));
            Assert.That(contact, Is.GreaterThan(empowered));
            Assert.That(normal, Is.GreaterThan(impact.FirstFrame));
            Assert.That(result.FindFrame(MobaExecutionKind.DamageApply, 30050101, afterFrame: normal), Is.GreaterThan(normal));
            Assert.That(impact.FirstFrame, Is.GreaterThanOrEqualTo(contact));
            Assert.That(Vector2.Distance(new Vector2(impact.StartPosition.x, impact.StartPosition.z), new Vector2(7f, -3f)),
                Is.LessThan(0.15f), result.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxE_FromScenario_RendersEachTrapAndHitAtItsOwnCenter()
        {
            const string caseId = "jinx-e";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJinxTraps(caseId, expectHit: true);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxE_MissFromScenario_RendersTrapsWithoutExplosions()
        {
            const string caseId = "jinx-e-miss";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJinxTraps(caseId, expectHit: false);
        }

        private static IEnumerator CaptureJinxTraps(string caseId, bool expectHit)
        {
            var sides = new[] { "left", "center", "right" };
            var trapIds = new[] { 42020302, 42020301, 42020303 };
            var hitIds = new[] { 42020305, 42020304, 42020306 };
            var trapVfx = new[] { 90032008, 90032007, 90032009 };
            var hitVfx = new[] { 90032011, 90032010, 90032012 };
            var deploy = sides.Select((side, index) => new PreviewEffectSample(side + "-deploy",
                index == 1 ? "Jinx_E_Trap" : "Jinx_E_Trap_" + side, trapVfx[index], maximumAgeFrames: 26)).ToArray();
            var armed = sides.Select((side, index) => new PreviewEffectSample(side + "-armed",
                index == 1 ? "Jinx_E_Trap" : "Jinx_E_Trap_" + side, trapVfx[index], minimumAgeFrames: 35)).ToArray();
            var hit = sides.Select((side, index) => new PreviewEffectSample(side + "-hit",
                "Jinx_E_Hit_" + side, hitVfx[index])).ToArray();
            var result = new AttachedEffectPlayback(caseId, 0);
            yield return result.Observe(deploy.Concat(armed).Concat(hit).ToArray());
            Assert.That(result.CastingClips, Does.Contain("Jinx_Model_SpellE"), result.Directory);
            for (var index = 0; index < sides.Length; index++)
            {
                var center = new Vector3(9f + index * 2f, 0f, 1f);
                var enter = result.FindFrame(MobaExecutionKind.AreaEnter, trapIds[index]);
                var impact = result.FindFrame(MobaExecutionKind.AreaSpawn, hitIds[index]);
                deploy[index].AssertPlayed(result.Directory);
                armed[index].AssertPlayed(result.Directory);
                Assert.That(Vector3.Distance(deploy[index].StartPosition, center), Is.LessThan(0.05f));
                Assert.That(result.FindFrame(MobaExecutionKind.AreaExpire, trapIds[index]), Is.GreaterThan(armed[index].SampleFrame));
                if (expectHit)
                {
                    hit[index].AssertPlayed(result.Directory);
                    Assert.That(enter - result.FindFrame(MobaExecutionKind.AreaSpawn, trapIds[index]), Is.GreaterThanOrEqualTo(14));
                    Assert.That(impact, Is.EqualTo(enter));
                    Assert.That(hit[index].FirstFrame, Is.GreaterThanOrEqualTo(impact));
                    Assert.That(Vector3.Distance(hit[index].StartPosition, center), Is.LessThan(0.05f));
                }
                else
                {
                    Assert.That(enter, Is.EqualTo(-1));
                    Assert.That(impact, Is.EqualTo(-1));
                    Assert.That(hit[index].FirstFrame, Is.EqualTo(-1));
                }
            }
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxR_FromScenario_CapturesPresentation()
        {
            const string caseId = "jinx-r";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJinxRocket(caseId);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxR_CloseImpact_RendersMuzzleAfterSameFrameHit()
        {
            const string caseId = "jinx-r-close-impact";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJinxRocket(caseId, closeImpact: true);
        }

        /// <summary>
        /// 验证溅射不会额外播放爆炸，且爆炸落在火箭直击处。
        /// </summary>
        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxR_Splash_RendersOneExplosionAtDirectImpact()
        {
            const string caseId = "jinx-r-splash";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJinxRocket(caseId, directTargetPosition: new Vector3(8f, 0f, -6f));
        }

        private static IEnumerator CaptureJinxRocket(string caseId, bool closeImpact = false, Vector3? directTargetPosition = null)
        {
            var muzzle = new PreviewEffectSample("rocket-muzzle", "Jinx_R_Cast", 90032028);
            var flight = new PreviewEffectSample("rocket-flight", "R_Projectile", 90032025,
                assertInstance: AssertJinxRSourceRocket);
            var impact = new PreviewEffectSample("rocket-impact", "Jinx_R_Hit", 90032026);
            var playback = new AttachedEffectPlayback(caseId, muzzle.AssetId);
            var impacts = new List<ProjectileEventData>();
            if (directTargetPosition.HasValue)
            {
                System.IDisposable subscription = null;
                try
                {
                    yield return playback.ObserveWithContext(context =>
                    {
                        subscription ??= context.FrameSnapshots.Subscribe<ProjectileEventData[]>(MobaOpCodes.Snapshot.ProjectileEvent,
                            (_, entries) => impacts.AddRange(entries.Where(entry => entry.TemplateId == 32020403 &&
                                entry.Kind == ProjectilePresentationEventKind.Hit)));
                    }, muzzle, flight, impact);
                }
                finally
                {
                    subscription?.Dispose();
                }
            }
            else yield return playback.Observe(muzzle, flight, impact);

            var launch = playback.FindFrame(MobaExecutionKind.ProjectileLaunch, 32020403);
            var spawn = playback.FindFrame(MobaExecutionKind.EffectExecution, 30020404);
            var hit = playback.FindFrame(MobaExecutionKind.ProjectileHit, 32020403);
            var firstMuzzleAlignment = Vector3.Dot(muzzle.StartForward, Vector3.right);
            File.AppendAllText(Path.Combine(playback.Directory, "samples.txt"),
                System.FormattableString.Invariant($"launchRequest={launch}; spawn={spawn}; hit={hit}; muzzleFirstToAimDot={firstMuzzleAlignment:F4}\n"));
            Assert.That(launch, Is.GreaterThanOrEqualTo(0), playback.Directory);
            Assert.That(spawn, Is.GreaterThanOrEqualTo(launch), playback.Directory);
            if (closeImpact) Assert.That(hit, Is.EqualTo(spawn), playback.Directory);
            else Assert.That(hit, Is.GreaterThan(spawn), playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain("Jinx_Model_SpellR"), playback.Directory);
            Assert.That(muzzle.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(muzzle.FirstFrame, Is.InRange(spawn, spawn + 4), playback.Directory);
            Assert.That(DistanceOnGround(muzzle.StartPosition, new Vector3(-4f, 0f, -6f)), Is.LessThan(.5f), playback.Directory);
            Assert.That(firstMuzzleAlignment, Is.GreaterThan(.99f), playback.Directory);
            Assert.That(muzzle.Moved, Is.False, playback.Directory);
            Assert.That(muzzle.LastFrame, Is.GreaterThan(muzzle.FirstFrame), playback.Directory);
            if (!closeImpact)
            {
                Assert.That(Vector3.Dot(muzzle.StartForward, flight.StartForward), Is.GreaterThan(.99f), playback.Directory);
                Assert.That(flight.Moved, Is.True, playback.Directory);
                flight.AssertPlayed(playback.Directory);
            }
            Assert.That(impact.FirstFrame, Is.InRange(hit, hit + 4), playback.Directory);
            if (directTargetPosition.HasValue)
            {
                var distinctImpacts = impacts.GroupBy(entry => (entry.ProjectileId, entry.HitCollider, entry.X, entry.Y, entry.Z)).ToArray();
                Assert.That(distinctImpacts, Has.Length.EqualTo(1), playback.Directory);
                var collision = distinctImpacts[0].First();
                Assert.That(impact.ObservedInstances, Is.EqualTo(1), playback.Directory);
                Assert.That(DistanceOnGround(impact.StartPosition, directTargetPosition.Value), Is.LessThan(1.5f), playback.Directory);
                Assert.That(DistanceOnGround(impact.StartPosition, new Vector3(collision.X, collision.Y, collision.Z)),
                    Is.LessThan(0.15f), playback.Directory);
            }
            muzzle.AssertPlayed(playback.Directory);
            impact.AssertPlayed(playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxW_FromScenario_RendersTravelBoltAndImpact()
        {
            const string caseId = "jinx-w";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJinxW(caseId, interrupted: false);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxW_MapBlocker_RendersBoltBeyondWallAndSlowsTarget()
        {
            const string caseId = "jinx-w-map-blocker";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJinxW(caseId, interrupted: false, acrossMapBlocker: true);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxR_LongHit_KeepsSourceRocketUntilImpact()
        {
            const string caseId = "jinx-r-long-hit";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJinxRocketLongFlight(caseId, expectHit: true);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxR_MaxRange_RetiresSourceRocketWithoutImpact()
        {
            const string caseId = "jinx-r-max-range";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJinxRocketLongFlight(caseId, expectHit: false);
        }

        private static IEnumerator CaptureJinxRocketLongFlight(string caseId, bool expectHit)
        {
            const int projectileId = 32020403;
            const int skillId = 30020401;
            var launchPosition = new Vector3(-4f, 0f, -6f);
            var muzzle = new PreviewEffectSample("rocket-muzzle", "Jinx_R_Cast", 90032028);
            var flight = new PreviewEffectSample("rocket-late-flight", "R_Projectile", 90032025,
                assertInstance: AssertJinxRSourceRocket, captureOrigin: launchPosition,
                captureBranch: node => node.Find("Missile_Rocket"),
                minimumCaptureDistance: expectHit ? 78f : 237.5f, minimumPixels: 300);
            var impact = new PreviewEffectSample("rocket-impact", "Jinx_R_Hit", 90032026,
                captureOrigin: launchPosition);
            var playback = new AttachedEffectPlayback(caseId, muzzle.AssetId);
            yield return playback.Observe(muzzle, flight, impact);

            var spawn = playback.FindFrame(MobaExecutionKind.EffectExecution, 30020404);
            Assert.That(spawn, Is.GreaterThanOrEqualTo(0), playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain("Jinx_Model_SpellR"), playback.Directory);
            Assert.That(muzzle.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(muzzle.FirstFrame, Is.InRange(spawn, spawn + 4), playback.Directory);
            Assert.That(muzzle.Moved, Is.False, playback.Directory);
            muzzle.AssertPlayed(playback.Directory);

            Assert.That(flight.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(flight.FirstFrame, Is.InRange(spawn, spawn + 4), playback.Directory);
            Assert.That(Vector3.Dot(muzzle.StartForward, flight.StartForward), Is.GreaterThan(.99f), playback.Directory);
            Assert.That(DistanceOnGround(launchPosition, flight.EndPosition),
                Is.InRange(expectHit ? 90f : 248f, expectHit ? 96f : 251f), playback.Directory);
            flight.AssertPlayed(playback.Directory);

            var hits = playback.FindTargets(MobaExecutionKind.ProjectileHit, projectileId);
            var damage = playback.FindTargets(MobaExecutionKind.DamageApply, skillId);
            if (!expectHit)
            {
                Assert.That(hits, Is.Empty, playback.Directory);
                Assert.That(damage, Is.Empty, playback.Directory);
                Assert.That(impact.ObservedInstances, Is.Zero, playback.Directory);
                yield break;
            }

            Assert.That(hits, Has.Count.EqualTo(1), playback.Directory);
            Assert.That(damage, Has.Count.EqualTo(1), playback.Directory);
            var hitFrame = hits[0].Frame;
            Assert.That(hitFrame, Is.GreaterThan(flight.SampleFrame), playback.Directory);
            Assert.That(damage[0].Frame, Is.EqualTo(hitFrame), playback.Directory);
            Assert.That(flight.LastFrame, Is.InRange(hitFrame - 4, hitFrame + 4), playback.Directory);
            Assert.That(impact.FirstFrame, Is.InRange(hitFrame, hitFrame + 4), playback.Directory);
            Assert.That(impact.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(DistanceOnGround(impact.StartPosition, flight.EndPosition), Is.LessThan(3f), playback.Directory);
            impact.AssertPlayed(playback.Directory);
        }

        private static void AssertJinxRSourceRocket(Transform instance)
        {
            Assert.That(instance.Find("Missile"), Is.Null, "R must not use the W missile branch.");
            var rocket = instance.Find("Missile_Rocket/PS_ElectricityMissile");
            Assert.That(rocket, Is.Not.Null);
            Assert.That(rocket.gameObject.activeInHierarchy, Is.True);
            Assert.That(rocket.Find("SE_Missile_SmokeTrails")?.GetComponent<ParticleSystem>(), Is.Not.Null);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator JinxW_Interrupted_RemovesWindupWithoutLaunching()
        {
            const string caseId = "jinx-w-interrupted";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureJinxW(caseId, interrupted: true);
        }

        private static IEnumerator CaptureJinxW(string caseId, bool interrupted, bool acrossMapBlocker = false)
        {
            const int projectileId = 32020203;
            const int slowId = 30020211;
            const int mapBlockerId = 1101;
            const float beyondWallX = 7.85f;
            var flight = new PreviewEffectSample("w-travel", "W_Projectile", 90032027,
                minimumAgeFrames: 2, assertInstance: AssertJinxWSourceMissile);
            var beyondWall = new PreviewEffectSample("w-travel-after-wall", "W_Projectile", 90032027,
                filter: node => node.position.x > beyondWallX);
            var impact = new PreviewEffectSample("w-impact", "Jinx_W_Hit", 90032024);
            var windup = new PreviewEffectSample("w-windup", "W_ZapRange", 90032030,
                filter: node => node.Find("ZapRange")?.GetComponent<MeshRenderer>()?.enabled == true);
            var playback = new AttachedEffectPlayback(caseId, impact.AssetId);
            var windupFrames = new SortedDictionary<int, (float Width, float Alignment)>();
            var aim = acrossMapBlocker ? Vector3.right : Vector3.forward;
            var targetId = 0;
            var baselineSpeed = -1f;
            var slowedSpeed = -1f;
            var lastSpeed = -1f;
            var firstSlowFrame = -1;
            var restoredFrame = -1;
            var effects = acrossMapBlocker ? new[] { windup, flight, beyondWall, impact } : new[] { windup, flight, impact };
            yield return playback.ObserveWithContext(context =>
            {
                var line = GameObject.Find("W_ZapRange(Clone)/ZapRange");
                if (line != null && line.GetComponent<MeshRenderer>().enabled)
                {
                    var visibleDirection = Vector3.ProjectOnPlane(
                        line.transform.position - line.transform.parent.position, Vector3.up).normalized;
                    windupFrames[context.LastFrame] = (line.transform.localScale.x,
                        Vector3.Dot(visibleDirection, aim));
                }

                if (!acrossMapBlocker || !context.Session.TryGetWorld(out var world)) return;
                if (targetId == 0)
                {
                    var map = world.Services.Resolve<IMobaMapRuntimeService>();
                    Assert.That(map.IsLoaded, Is.True, playback.Directory);
                    Assert.IsTrue(map.TryGetColliderId(mapBlockerId, out var colliderId), playback.Directory);
                    Assert.IsTrue(map.TryGetMapObject(colliderId, out var blocker), playback.Directory);
                    Assert.That(blocker.BlocksMovement, Is.True, playback.Directory);
                    Assert.That(blocker.ProjectileResponse, Is.EqualTo(AbilityKit.Demo.Moba.Config.BattleDemo.MO.MapProjectileResponse.Block),
                        playback.Directory);
                    Assert.That(blocker.Position.X, Is.EqualTo(5f).Within(.01f), playback.Directory);
                    Assert.That(blocker.Position.Z, Is.EqualTo(2f).Within(.01f), playback.Directory);
                    Assert.IsTrue(world.Services.Resolve<MobaPlayerActorMapService>()
                        .TryGetActorId(new PlayerId("preview_target"), out targetId), playback.Directory);
                }
                Assert.IsTrue(world.Services.Resolve<MobaActorRegistry>().TryGet(targetId, out var target), playback.Directory);
                lastSpeed = new MobaAttrs(target).MoveSpeed;
                var slowed = target.hasBuffs && target.buffs.Active != null &&
                    target.buffs.Active.Any(buff => buff != null && buff.BuffId == slowId);
                if (baselineSpeed < 0 && !slowed) baselineSpeed = lastSpeed;
                if (slowed && firstSlowFrame < 0)
                {
                    firstSlowFrame = context.LastFrame;
                    slowedSpeed = lastSpeed;
                }
                if (firstSlowFrame >= 0 && restoredFrame < 0 && !slowed) restoredFrame = context.LastFrame;
            }, effects);

            windup.AssertPlayed(playback.Directory);
            Assert.That(windup.ObservedInstances, Is.EqualTo(1), playback.Directory);
            File.WriteAllLines(Path.Combine(playback.Directory, "windup-frames.txt"),
                windupFrames.Select(sample =>
                    $"{sample.Key}: width={sample.Value.Width:F4} alignment={sample.Value.Alignment:F4}"));
            Assert.That(windupFrames.Count, Is.GreaterThanOrEqualTo(3), playback.Directory);
            if (acrossMapBlocker)
                Assert.That(windupFrames.Last().Value.Alignment, Is.GreaterThan(.99f), playback.Directory);
            else
                Assert.That(Vector3.Dot(windup.StartForward, aim), Is.GreaterThan(.99f), playback.Directory);
            Assert.That(windupFrames.Last().Value.Width, Is.LessThan(windupFrames.First().Value.Width * .85f), playback.Directory);
            var launch = playback.FindFrame(MobaExecutionKind.ProjectileLaunch, projectileId);
            if (interrupted)
            {
                Assert.That(launch, Is.EqualTo(-1), playback.Directory);
                var cast = playback.FindFrame(MobaExecutionKind.SkillCast, 30020201);
                Assert.That(cast, Is.GreaterThanOrEqualTo(0), playback.Directory);
                Assert.That(windup.LastFrame, Is.InRange(cast, cast + 8), playback.Directory);
                Assert.That(flight.ObservedInstances, Is.Zero, playback.Directory);
                Assert.That(impact.ObservedInstances, Is.Zero, playback.Directory);
                yield break;
            }
            var hit = playback.FindFrame(MobaExecutionKind.ProjectileHit, projectileId);
            Assert.That(launch, Is.GreaterThanOrEqualTo(0), playback.Directory);
            Assert.That(windup.LastFrame, Is.LessThanOrEqualTo(launch), playback.Directory);
            Assert.That(flight.FirstFrame, Is.GreaterThan(windup.LastFrame), playback.Directory);
            Assert.That(hit, Is.GreaterThan(launch), playback.Directory);
            Assert.That(Vector3.Distance(flight.StartPosition, flight.EndPosition), Is.GreaterThan(1f), playback.Directory);
            Assert.That(impact.FirstFrame, Is.InRange(hit, hit + 4), playback.Directory);
            Assert.That(impact.ObservedInstances, Is.EqualTo(1), playback.Directory);
            flight.AssertPlayed(playback.Directory);
            impact.AssertPlayed(playback.Directory);

            if (!acrossMapBlocker) yield break;
            File.AppendAllLines(Path.Combine(playback.Directory, "samples.txt"), new[]
            {
                $"blocker={mapBlockerId} launch={launch} hit={hit} target={targetId} slow={firstSlowFrame} restored={restoredFrame}",
                $"speed: before={baselineSpeed} slowed={slowedSpeed} after={lastSpeed}",
            });
            Assert.That(flight.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(flight.StartPosition.x, Is.LessThan(2.2f), playback.Directory);
            Assert.That(Mathf.Abs(beyondWall.StartPosition.z - 2f), Is.LessThan(.25f), playback.Directory);
            Assert.That(beyondWall.FirstFrame, Is.GreaterThan(flight.FirstFrame).And.LessThan(impact.FirstFrame), playback.Directory);
            beyondWall.AssertPlayed(playback.Directory);
            Assert.That(DistanceOnGround(impact.StartPosition, new Vector3(11f, 0f, 2f)), Is.LessThan(1.3f), playback.Directory);
            var targetHit = (Frame: hit, Target: (long)targetId);
            Assert.That(playback.FindTargets(MobaExecutionKind.ProjectileHit, projectileId), Is.EqualTo(new[] { targetHit }), playback.Directory);
            Assert.That(playback.FindTargets(MobaExecutionKind.DamageApply, 30020201), Is.EqualTo(new[] { targetHit }), playback.Directory);
            Assert.That(playback.FindTargets(MobaExecutionKind.BuffApply, slowId), Is.EqualTo(new[] { targetHit }), playback.Directory);
            Assert.That(firstSlowFrame, Is.InRange(hit, hit + 4), playback.Directory);
            Assert.That(baselineSpeed, Is.Positive, playback.Directory);
            Assert.That(slowedSpeed, Is.GreaterThan(0f).And.LessThan(baselineSpeed), playback.Directory);
            Assert.That(restoredFrame, Is.GreaterThan(firstSlowFrame), playback.Directory);
            Assert.That(lastSpeed, Is.EqualTo(baselineSpeed).Within(.01f), playback.Directory);
        }

        private static void AssertJinxWSourceMissile(Transform instance)
        {
            Assert.That(instance.Find("ZapRange"), Is.Null, "The windup line is not the flying missile.");
            var emitter = instance.Find("Missile/PS_ElectricityMissile");
            Assert.That(emitter, Is.Not.Null);
            Assert.That(emitter.gameObject.activeInHierarchy, Is.True);
            var particles = emitter.GetComponent<ParticleSystem>();
            Assert.That(particles, Is.Not.Null);
            Assert.That(particles.main.loop, Is.True);
            Assert.That(emitter.Find("SE_Missile_GlowTrails")?.GetComponent<ParticleSystem>(), Is.Not.Null);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieQ_FromScenario_RendersThrowMissileAndImpact()
        {
            const string caseId = "annie-q";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureAnnieQ(caseId, primed: false);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieQ_PrimedScenario_RendersOneImpactAndStunsTheHitTarget()
        {
            const string caseId = "annie-q-primed";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureAnnieQ(caseId, primed: true);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieQ_LethalHit_RendersImpactAndRefundsCommittedCast()
        {
            const string caseId = "annie-q-kill-refund";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureAnnieQ(caseId, primed: false, expectRefund: true);
        }

        private static IEnumerator CaptureAnnieQ(string caseId, bool primed, bool expectRefund = false)
        {
            const int skillId = 30030201;
            const int passiveCounterId = 30030002;
            var capture = new AttachedEffectPlayback(caseId, 90033018);
            var release = new PreviewEffectSample("q-throw", "Void_Annie_Q_Cast", 90033010);
            var flight = new PreviewEffectSample("q-missile", "Void_Annie_Q_Projectile", 90033001);
            var impact = new PreviewEffectSample("q-impact", "Void_Annie_Q_Hit", 90033003);
            var smokeChecked = false;
            var initialMana = -1f;
            var paidMana = -1f;
            var refundedMana = -1f;
            var paidCooldownEnd = 0L;
            var refundedCooldownEnd = 0L;
            var duration = 0L;
            var victimId = 0;
            var lethalFrame = -1;
            var counterStacks = new List<int>();
            var readyFrame = -1;
            var lastReadyFrame = -1;
            var consumedFrame = -1;
            yield return capture.ObserveWithContext(context =>
            {
                if (!smokeChecked) smokeChecked = ObserveInactivePreviewLayer(impact, "Q_Impact/PS_Smoke", capture.Directory);
                if (primed && context.Session.TryGetWorld(out var primedWorld))
                {
                    var snapshots = primedWorld.Services.Resolve<MobaPresentationCueSnapshotService>();
                    if (snapshots.TryGetActiveCue($"gameplay-counter:{context.LocalActorId}:{passiveCounterId}", out var cue))
                    {
                        var stack = cue.Entry.StackCount;
                        if (counterStacks.Count == 0 || counterStacks[counterStacks.Count - 1] != stack)
                            counterStacks.Add(stack);
                        if (stack == cue.Entry.MaxStackCount)
                        {
                            if (readyFrame < 0) readyFrame = context.LastFrame;
                            lastReadyFrame = context.LastFrame;
                        }
                    }
                    else if (readyFrame >= 0 && consumedFrame < 0)
                    {
                        consumedFrame = context.LastFrame;
                    }
                }
                if (!expectRefund || lethalFrame >= 0 || !context.Session.TryGetWorld(out var world)) return;
                var actors = world.Services.Resolve<MobaActorRegistry>();
                if (!world.Services.Resolve<MobaPlayerActorMapService>().TryGetActorId(new PlayerId("preview_target"), out victimId) ||
                    !actors.TryGet(victimId, out var target) || !actors.TryGet(context.LocalActorId, out var caster)) return;
                var skill = caster.skillLoadout.ActiveSkills.Single(entry => entry?.SkillId == skillId);
                var mana = new MobaAttrs(caster).Mana;
                if (skill.CooldownEndTimeMs <= 0)
                {
                    initialMana = mana;
                }
                else if (new MobaAttrs(target).Hp > 0f)
                {
                    paidMana = mana;
                    paidCooldownEnd = skill.CooldownEndTimeMs;
                    duration = skill.CooldownDurationMs;
                }
                else
                {
                    refundedMana = mana;
                    refundedCooldownEnd = skill.CooldownEndTimeMs;
                    lethalFrame = context.LastFrame;
                }
            }, release, flight, impact);
            Assert.That(smokeChecked, Is.True, capture.Directory);

            var launch = capture.FindFrame(MobaExecutionKind.ProjectileLaunch, 32030101);
            var hit = capture.FindTargets(MobaExecutionKind.DamageApply, skillId).Single();
            var stuns = capture.FindTargets(MobaExecutionKind.BuffApply, 30030211);
            Assert.That(launch, Is.GreaterThanOrEqualTo(0), capture.Directory);
            Assert.That(hit.Frame, Is.GreaterThan(launch), capture.Directory);
            Assert.That(hit.Target, Is.Positive, capture.Directory);
            if (primed)
            {
                File.AppendAllLines(Path.Combine(capture.Directory, "samples.txt"), new[]
                {
                    $"pyromania stacks={string.Join(",", counterStacks)} ready={readyFrame} lastReady={lastReadyFrame} " +
                    $"launch={launch} hit={hit.Frame} consumed={consumedFrame}",
                });
                Assert.That(counterStacks, Is.EqualTo(new[] { 1, 2, 3, 4 }), capture.Directory);
                Assert.That(readyFrame, Is.InRange(launch - 4, launch + 4), capture.Directory);
                Assert.That(consumedFrame, Is.InRange(hit.Frame, hit.Frame + 4), capture.Directory);
                Assert.That(lastReadyFrame, Is.InRange(hit.Frame - 4, consumedFrame - 1), capture.Directory);
                Assert.That(capture.FindTargets(MobaExecutionKind.DamageApply, 30030301), Is.Empty, capture.Directory);
                Assert.That(stuns, Is.EqualTo(new[] { hit }), capture.Directory);
            }
            else
                Assert.That(stuns, Is.Empty, capture.Directory);
            Assert.That(capture.CastingClips, Does.Contain("Void_Annie_Model_SpellQ"), capture.Directory);
            Assert.That(release.FirstFrame, Is.InRange(launch - 4, launch + 4), capture.Directory);
            Assert.That(Vector2.Distance(new Vector2(7f, -4f), new Vector2(release.StartPosition.x, release.StartPosition.z)),
                Is.LessThan(.25f), capture.Directory);
            release.AssertPlayed(capture.Directory);
            flight.AssertVisible(capture.Directory);
            Assert.That(flight.Moved, Is.True, capture.Directory);
            Assert.That(capture.RequestFrames, Has.Count.EqualTo(1), capture.Directory);
            Assert.That(impact.FirstFrame, Is.InRange(hit.Frame, hit.Frame + 4), capture.Directory);
            Assert.That(Vector2.Distance(new Vector2(7f, 0f), new Vector2(impact.StartPosition.x, impact.StartPosition.z)),
                Is.LessThan(.25f), capture.Directory);
            impact.AssertPlayed(capture.Directory);
            if (!expectRefund) yield break;

            File.AppendAllLines(Path.Combine(capture.Directory, "samples.txt"), new[]
            {
                $"refund target={victimId} damage={hit.Frame} lethal={lethalFrame} mana={initialMana}->{paidMana}->{refundedMana} " +
                $"cooldownEndMs={paidCooldownEnd}->{refundedCooldownEnd} durationMs={duration}",
            });
            Assert.That(hit.Target, Is.EqualTo((long)victimId), capture.Directory);
            Assert.That(lethalFrame, Is.InRange(hit.Frame, hit.Frame + 4), capture.Directory);
            Assert.That(initialMana, Is.EqualTo(60f).Within(.01f), capture.Directory);
            Assert.That(paidMana, Is.Zero.Within(.01f), capture.Directory);
            Assert.That(refundedMana, Is.EqualTo(initialMana).Within(.01f), capture.Directory);
            Assert.That(duration, Is.Positive, capture.Directory);
            Assert.That(paidCooldownEnd - refundedCooldownEnd, Is.EqualTo(duration / 2), capture.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieE_FromScenario_RendersShieldUntilExpiry()
        {
            PrepareCapture("annie-e");
            yield return new EnterPlayMode();
            yield return CaptureShield("annie-e", "player_1", reapplyBaseline: true);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieE_OnAllyFromScenario_RendersShieldUntilExpiry()
        {
            PrepareCapture("annie-e-ally");
            yield return new EnterPlayMode();
            yield return CaptureShield("annie-e-ally", "preview_ally");
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieE_FromScenario_RetaliatesOnlyOnceAgainstTheSameAttacker()
        {
            const string caseId = "annie-e-retaliation";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureAnnieRetaliation(caseId);
        }

        private static IEnumerator CaptureAnnieRetaliation(string caseId)
        {
            const int shieldId = 30030401;
            const int attackId = 30030101;
            var directory = CreatePreviewEvidenceDirectory(caseId);
            var samples = new List<string>();
            var shield = new PreviewEffectSample("shield", "Void_Annie_E_Shield", 90033004);
            var impact = new PreviewEffectSample("incoming-hit", "Void_Annie_AA_Hit", 90033017);
            var lastFrame = -1;
            var initialAttackerHp = 0f;
            var finalAttackerHp = 0f;
            MobaTraceRegistry trace = null;
            yield return WaitForPlayback(caseId, () =>
            {
                if (!TryGetPreviewContext(lastFrame, out var context) || !context.Session.TryGetWorld(out var world)) return;
                lastFrame = context.LastFrame;
                trace ??= world.Services.Resolve<MobaTraceRegistry>();
                if (!world.Services.Resolve<MobaPlayerActorMapService>().TryGetActorId(new PlayerId("preview_attacker"), out var attackerId) ||
                    !world.Services.Resolve<MobaActorRegistry>().TryGet(attackerId, out var attacker)) return;
                finalAttackerHp = new MobaAttrs(attacker).Hp;
                if (initialAttackerHp <= 0f) initialAttackerHp = finalAttackerHp;
                var active = Object.FindObjectsOfType<Transform>();
                shield.Observe(active, lastFrame, directory, samples);
                impact.Observe(active, lastFrame, directory, samples);
            }, previewOnly: true);

            Assert.IsNotNull(trace, directory);
            var hits = TraceFrames(trace, MobaExecutionKind.DamageApply, attackId);
            var retaliation = TraceFrames(trace, MobaExecutionKind.DamageApply, shieldId);
            samples.Add(shield.Summary);
            samples.Add(impact.Summary);
            samples.Add($"hits={string.Join(",", hits)} retaliation={string.Join(",", retaliation)} attackerHp={initialAttackerHp}->{finalAttackerHp}");
            File.WriteAllLines(Path.Combine(directory, "samples.txt"), samples);
            Assert.That(hits, Has.Length.EqualTo(2), directory);
            Assert.That(retaliation, Is.EqualTo(new[] { hits[0] }), directory);
            Assert.That(finalAttackerHp, Is.LessThan(initialAttackerHp), directory);
            shield.AssertPlayed(directory);
            impact.AssertPlayed(directory);
            Assert.That(shield.FirstFrame, Is.LessThan(hits[0]), directory);
            Assert.That(shield.LastFrame, Is.GreaterThanOrEqualTo(hits[1] - 2), directory);
        }

        private static IEnumerator CaptureShield(string caseId, string targetPlayerId, bool reapplyBaseline = false)
        {
            const int shieldVfxId = 90033004;
            var directory = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../local/Logs/moba-presentation-scenarios",
                System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"), caseId));
            Directory.CreateDirectory(directory);
            var samples = new List<string>();
            var lastFrame = -1;
            var peakPixels = 0;
            var targetActorId = 0;
            MobaShieldService shields = null;
            System.IDisposable baselineSubscription = null;
            var baselineRequests = 0;
            var baselineDeliveries = 0;
            yield return WaitForPlayback(caseId, () =>
            {
                if (Camera.main == null || !GameEntry.IsInitialized ||
                    !GameEntry.Instance.TryGet(out BattleContext context) || context.LastFrame == lastFrame ||
                    context.Session == null || !context.Session.TryGetWorld(out var world)) return;
                lastFrame = context.LastFrame;
                var active = Object.FindObjectsOfType<BattleVfxPoolableTag>()
                    .Where(tag => tag.VfxId == shieldVfxId && tag.gameObject.activeInHierarchy).ToArray();
                if (active.Length == 0) return;
                Assert.AreEqual(1, active.Length);
                if (targetActorId == 0)
                {
                    var map = world.Services.Resolve<MobaPlayerActorMapService>();
                    Assert.IsTrue(map.TryGetActorId(new PlayerId(targetPlayerId), out targetActorId));
                    shields = world.Services.Resolve<MobaShieldService>();
                    Assert.IsTrue(shields.GetPresentationSnapshot(targetActorId).HasShield);
                    if (targetActorId != context.LocalActorId)
                        Assert.IsFalse(shields.GetPresentationSnapshot(context.LocalActorId).HasShield);
                }

                if (reapplyBaseline && baselineRequests < 2 && baselineRequests == baselineDeliveries)
                {
                    baselineSubscription ??= context.FrameSnapshots.Subscribe<PresentationCueData[]>(
                        MobaOpCodes.Snapshot.PresentationCue, (_, entries) =>
                        {
                            var matches = entries.Count(entry => entry.SnapshotKind == PresentationCueSnapshotKind.ActiveBaseline &&
                                entry.VfxId == shieldVfxId && entry.TargetActorId == targetActorId);
                            if (matches == 0) return;
                            Assert.AreEqual(1, matches, "The active shield must appear once in each baseline.");
                            baselineDeliveries++;
                            samples.Add($"frame={context.LastFrame} shield baseline={baselineDeliveries} target={targetActorId}");
                        });
                    var router = world.Services.Resolve<MobaSnapshotRouter>();
                    Assert.IsTrue(router.RequestActiveBaseline(typeof(MobaPresentationCueSnapshotService)));
                    baselineRequests++;
                }

                peakPixels = System.Math.Max(peakPixels, Capture(directory, "shield", lastFrame,
                    samples, active, previousBest: peakPixels));
            }, () => baselineSubscription?.Dispose());
            File.WriteAllLines(Path.Combine(directory, "samples.txt"), samples);
            Assert.Greater(peakPixels, 20, $"No shield pixels in the gameplay camera. See {directory}.");
            if (reapplyBaseline)
                Assert.AreEqual(2, baselineDeliveries, $"The production snapshot route did not replay both shield baselines. See {directory}.");
            Assert.IsFalse(shields.GetPresentationSnapshot(targetActorId).HasShield);
            Assert.IsFalse(Object.FindObjectsOfType<BattleVfxPoolableTag>()
                .Any(tag => tag.VfxId == shieldVfxId && tag.gameObject.activeInHierarchy));
            Debug.Log($"[SkillScenarioCapture] {caseId}: {directory}; shield={peakPixels} px");
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieR_FromScenario_RendersSummonAndFirstAttack()
        {
            PrepareCapture("annie-r", previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureAnnieSummon("annie-r", expectAttack: true);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieR_WithoutTarget_RendersSummonAndNaturalTimeout()
        {
            PrepareCapture("annie-r-tibbers-timeout", previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureAnnieSummon("annie-r-tibbers-timeout", expectAttack: false);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieR_WhenTibbersIsKilled_RendersDetachedDeathAction()
        {
            const string caseId = "annie-r-tibbers-timeout";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureAnnieSummon(caseId, expectAttack: false, killSummon: true);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieR_OwnerDeath_RendersAttacksFromTheSameEnragedSummon()
        {
            const string caseId = "annie-r";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureAnnieSummon(caseId, expectAttack: true, expectEnrage: true);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieR_TargetRetention_RecordsTurnsAndReturnsToOwner()
        {
            const string caseId = "annie-r-tibbers-target-retention";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureTibbersTurns(caseId);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieR_NoEnemy_FollowsOwnerAndSettles()
        {
            const string caseId = "annie-r-tibbers-follow";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureTibbersFollow(caseId);
        }

        private static IEnumerator CaptureTibbersFollow(string caseId)
        {
            var directory = CreatePreviewEvidenceDirectory(caseId);
            var samples = new List<string>();
            var summons = new List<int>();
            var lastFrame = -1;
            var positions = new List<Vector3>();
            var followFrames = new List<(int Frame, Vector3 Owner, Vector3 Pet, long ActionId, string Clip)>();
            var turnFrames = new List<(float Time, Quaternion Shell, Vector3 RigLocalForward, string Clip)>();
            yield return WaitForPlayback(caseId, () =>
            {
                if (!TryGetPreviewContext(-1, out var context) || !context.Session.TryGetWorld(out var world)) return;
                if (!world.Services.Resolve<MobaSummonService>().TryGetSummons(context.LocalActorId, summons, 30030502)) return;
                var registry = world.Services.Resolve<MobaActorRegistry>();
                if (summons.Count != 1 || !registry.TryGet(summons[0], out var pet) ||
                    !registry.TryGet(context.LocalActorId, out var owner)) return;
                var shell = GameObject.Find($"Shell_Summon_30030502_{summons[0]}")?.transform;
                if (shell == null || !pet.hasCharacterHfsm) return;
                var animator = shell.GetComponentInChildren<Animator>();
                var clip = animator?.GetCurrentAnimatorClipInfo(0).FirstOrDefault().clip;
                var rig = animator?.transform.Find("Root");
                if (rig != null && clip != null)
                {
                    var localForward = shell.InverseTransformDirection(rig.forward);
                    turnFrames.Add((Time.time, shell.rotation, Vector3.ProjectOnPlane(localForward, Vector3.up), clip.name));
                }
                if (context.LastFrame == lastFrame) return;
                var pose = pet.transform.Value;
                positions.Add(new Vector3(pose.Position.X, pose.Position.Y, pose.Position.Z));
                lastFrame = context.LastFrame;
                var action = pet.characterHfsm.Runtime.Action;
                var move = pet.hasMoveInput ? $"{pet.moveInput.Dx:F3}/{pet.moveInput.Dz:F3}" : "none";
                var ownerPos = owner.transform.Value.Position;
                followFrames.Add((lastFrame, new Vector3(ownerPos.X, 0f, ownerPos.Z), positions[positions.Count - 1],
                    action.InstanceId, clip?.name));
                samples.Add($"{lastFrame}: owner={owner.transform.Value.Position} pet={pose.Position} rotation={pose.Rotation} " +
                    $"move={move} view={shell.position} yaw={shell.eulerAngles.y:F2} " +
                    $"action={action.InstanceId}/{action.SkillId} clip={clip?.name} time={animator?.GetCurrentAnimatorStateInfo(0).normalizedTime:F3}");
            }, previewOnly: true);
            File.WriteAllLines(Path.Combine(directory, "follow-samples.txt"), samples);
            var resumes = 0;
            for (var index = 1; index < turnFrames.Count; index++)
            {
                var before = turnFrames[index - 1];
                var after = turnFrames[index];
                Assert.That(Quaternion.Angle(before.Shell, after.Shell),
                    Is.LessThanOrEqualTo(540f * (after.Time - before.Time) + 0.5f), directory);
                if (!before.Clip.EndsWith("_Idle") || !after.Clip.EndsWith("_Run")) continue;
                resumes++;
                Assert.That(Vector3.Angle(before.RigLocalForward, after.RigLocalForward), Is.LessThan(5f),
                    $"The rig changed heading outside the shell turn when following resumed: {directory}");
            }
            Assert.That(resumes, Is.GreaterThanOrEqualTo(2), directory);
            Assert.That(positions, Has.Count.GreaterThan(20), directory);
            Assert.That(positions.Min(position => position.z), Is.LessThan(positions[0].z - 2f), directory);
            Assert.That(positions[positions.Count - 1].x, Is.GreaterThan(positions[0].x + 2f), directory);

            var movingSouth = followFrames.Where(sample => sample.Owner.z < -5f && sample.Owner.z > -9.8f).ToArray();
            var movingEast = followFrames.Where(sample => sample.Owner.x > 10f && sample.Owner.x < 13.8f).ToArray();
            var settled = followFrames.Where(sample => sample.Owner.x > 14f).Skip(8).ToArray();
            Assert.That(movingSouth.Length, Is.GreaterThan(20), directory);
            Assert.That(movingEast.Length, Is.GreaterThan(15), directory);
            Assert.That(settled.Length, Is.GreaterThan(10), directory);
            Assert.That(movingSouth.Select(sample => sample.ActionId).Distinct().Count(), Is.EqualTo(1),
                $"The follower repeatedly changed locomotion while the owner was moving south: {directory}");
            Assert.That(movingEast.Select(sample => sample.ActionId).Distinct().Count(), Is.LessThanOrEqualTo(2), directory);
            Assert.That(movingSouth.Count(sample => sample.Clip?.EndsWith("_Run") == true),
                Is.GreaterThan(movingSouth.Length * 0.9f), directory);
            for (var index = 1; index < movingSouth.Length; index++)
            {
                Assert.That(movingSouth[index - 1].Pet.z - movingSouth[index].Pet.z,
                    Is.GreaterThan(0.04f), $"Follower stalled at {movingSouth[index].Frame}: {directory}");
                Assert.That(Vector3.Distance(movingSouth[index].Owner, movingSouth[index].Pet),
                    Is.InRange(4.8f, 5.25f), directory);
            }
            Assert.That(settled.Select(sample => sample.ActionId).Distinct().Count(), Is.EqualTo(1), directory);
            Assert.That(settled.All(sample => sample.Clip?.EndsWith("_Idle") == true &&
                Vector3.Distance(sample.Pet, settled[0].Pet) < 0.001f &&
                Vector3.Distance(sample.Owner, sample.Pet) <= 5.01f), Is.True, directory);
        }

        private static IEnumerator CaptureTibbersTurns(string caseId)
        {
            var directory = CreatePreviewEvidenceDirectory(caseId);
            var samples = new List<string>();
            var attacks = new TibbersAttackContinuity();
            var summons = new List<int>();
            var lastFrame = -1;
            var lastSharpTurn = -100;
            var previousYaw = 0f;
            var peakZ = float.NegativeInfinity;
            var startZ = float.NaN;
            var finalZ = float.NaN;
            var quickReversals = 0;
            var petId = 0;
            System.IDisposable subscription = null;
            yield return WaitForPlayback(caseId, () =>
            {
                if (!TryGetPreviewContext(lastFrame, out var context) || !context.Session.TryGetWorld(out var world)) return;
                if (!world.Services.Resolve<MobaSummonService>().TryGetSummons(context.LocalActorId, summons, 30030502)) return;
                Assert.That(summons, Has.Count.EqualTo(1), directory);
                petId = summons[0];
                var shell = GameObject.Find($"Shell_Summon_30030502_{petId}")?.transform;
                if (shell == null || !world.Services.Resolve<MobaActorRegistry>().TryGet(petId, out var pet)) return;
                attacks.Observe(pet, shell.GetComponentInChildren<Animator>(), context.LastFrame);
                subscription ??= world.Services.Resolve<IEventBus>().Subscribe(
                    new EventKey<DamageResult>(TriggeringIdUtil.GetEventEid(DamagePipelineEvents.AfterApply)), result =>
                    {
                        if (result.AttackerActorId == petId)
                            samples.Add($"{context.LastFrame}: attack target={result.TargetActorId}");
                    });
                var pose = pet.transform.Value;
                var yaw = shell.eulerAngles.y;
                if (lastFrame >= 0 && Mathf.Abs(Mathf.DeltaAngle(previousYaw, yaw)) >= 90f)
                {
                    if (context.LastFrame - lastSharpTurn <= 4) quickReversals++;
                    lastSharpTurn = context.LastFrame;
                }
                if (float.IsNaN(startZ)) startZ = shell.position.z;
                peakZ = Mathf.Max(peakZ, shell.position.z);
                finalZ = shell.position.z;
                previousYaw = yaw;
                lastFrame = context.LastFrame;
                samples.Add($"{lastFrame}: authority={pose.Position}/{pose.Rotation} view={shell.position} yaw={yaw:F2}");
            }, () => subscription?.Dispose(), previewOnly: true);
            samples.Add($"startZ={startZ:F2} peakZ={peakZ:F2} finalZ={finalZ:F2} rapidReversals={quickReversals}");
            attacks.WriteEvidence(directory);
            File.WriteAllLines(Path.Combine(directory, "samples.txt"), samples);
            attacks.AssertContinuous(directory, expectEnrage: false);
            Assert.That(peakZ, Is.GreaterThan(startZ + 0.5f), directory);
            Assert.That(finalZ, Is.LessThan(peakZ - 1f), directory);
            Assert.That(quickReversals, Is.Zero, directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieBasicAttack_DoesNotPlayTibbersImpact()
        {
            const string caseId = "annie-basic-attack";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            var capture = new AttachedEffectPlayback(caseId, TibbersHitVfxId);
            yield return capture.Observe();
            Assert.That(capture.FindFrame(MobaExecutionKind.DamageApply, 30030101), Is.GreaterThanOrEqualTo(0));
            Assert.That(capture.RequestFrames, Is.Empty);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieBasicAttack_FromScenario_RendersOriginalImpact()
        {
            const string caseId = "annie-basic-attack";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            var capture = new AttachedEffectPlayback(caseId, 90033017);
            var impact = new PreviewEffectSample("annie-impact", "Void_Annie_AA_Hit", 90033017);
            yield return capture.Observe(impact);

            var hit = capture.FindFrame(MobaExecutionKind.DamageApply, 30030101);
            Assert.That(hit, Is.GreaterThanOrEqualTo(0), capture.Directory);
            Assert.That(capture.RequestFrames, Has.Count.EqualTo(1), capture.Directory);
            Assert.That(impact.FirstFrame, Is.InRange(hit, hit + 4), capture.Directory);
            Assert.That(Vector2.Distance(new Vector2(7f, 0f), new Vector2(impact.StartPosition.x, impact.StartPosition.z)),
                Is.LessThan(.15f), capture.Directory);
            impact.AssertPlayed(capture.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator KarthusBasicAttack_FromScenario_RendersWindupMissileAndImpact()
        {
            const string caseId = "karthus-basic-attack";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            var impact = new PreviewEffectSample("aa-impact", "Karthus_Project_AA_Hit", 90036001);
            var flight = new PreviewEffectSample("aa-flight", "AA_Projectile", 90036002);
            var playback = new AttachedEffectPlayback(caseId, impact.AssetId);
            yield return playback.Observe(flight, impact);
            AssertBasicAttackPlayback(playback, flight, impact, 30060101, 32060101, "Karthus_Model_AutoAttack");
            Assert.That(playback.RequestFrames, Has.Count.EqualTo(1), playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator GragasBasicAttack_FromScenario_RendersOnlyNormalImpact()
        {
            const string caseId = "gragas-basic-attack";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            var impact = new PreviewEffectSample("aa-impact", "Gragas_StarGuardian_AA_Hit", 90035001);
            var empoweredImpact = new PreviewEffectSample("unexpected-empowered-impact", "Gragas_StarGuardian_AA_Impact", 90035002);
            var playback = new AttachedEffectPlayback(caseId, impact.AssetId);
            yield return playback.Observe(impact, empoweredImpact);
            var cast = playback.FindFrame(MobaExecutionKind.SkillCast, 30050101);
            var contact = playback.FindFrame(MobaExecutionKind.DamageApply, 30050101);
            Assert.That(cast, Is.GreaterThanOrEqualTo(0), playback.Directory);
            Assert.That(contact, Is.GreaterThan(cast), playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain("Gragas_Model_AutoAttack"), playback.Directory);
            Assert.That(playback.CastingClips, Does.Not.Contain("Gragas_Model_AutoAttack_2"), playback.Directory);
            Assert.That(impact.FirstFrame, Is.InRange(contact, contact + 4), playback.Directory);
            Assert.That(playback.RequestFrames, Has.Count.EqualTo(1), playback.Directory);
            Assert.That(empoweredImpact.FirstFrame, Is.EqualTo(-1), playback.Directory);
            impact.AssertPlayed(playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarBasicAttack_FromScenario_RendersWindupMissileAndImpact()
        {
            const string caseId = "veigar-basic-attack";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            var playback = new AttachedEffectPlayback(caseId, 90034002);
            var flight = new PreviewEffectSample("aa-flight", "AA_Projectile", 90034001);
            var impact = new PreviewEffectSample("aa-impact", "Veigar_Hextech_AA_Hit", 90034002);
            yield return playback.Observe(flight, impact);
            AssertBasicAttackPlayback(playback, flight, impact, 30040101, 32040011, "Veigar_Model_AA");
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator LuxBasicAttack_FromScenario_RendersMissileWithoutPassiveBurst()
        {
            const string caseId = "lux-basic-attack";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            var playback = new AttachedEffectPlayback(caseId, 90037007);
            var flight = new PreviewEffectSample("aa-flight", "Lux_DarkStar_AA_Projectile", 90037002);
            var impact = new PreviewEffectSample("aa-impact", "Lux_DarkStar_AA_Hit", 90037001);
            var burst = new PreviewEffectSample("passive-burst", "Passive_Hit", 90037007);
            yield return playback.Observe(flight, impact, burst);
            AssertBasicAttackPlayback(playback, flight, impact, 30070101, 32070101, "Lux_Model_AutoAttack");
            Assert.That(burst.FirstFrame, Is.EqualTo(-1), playback.Directory);
            Assert.That(playback.RequestFrames, Is.Empty, playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator LuxPassive_FromScenario_RendersMarkUntilAttackConsumesIt()
        {
            const string caseId = "lux-passive-illumination";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            var playback = new AttachedEffectPlayback(caseId, 90037007);
            var mark = new PreviewEffectSample("passive-mark", "Passive_Mark", 90037008);
            var flight = new PreviewEffectSample("aa-flight", "Lux_DarkStar_AA_Projectile", 90037002);
            var impact = new PreviewEffectSample("aa-impact", "Lux_DarkStar_AA_Hit", 90037001);
            var burst = new PreviewEffectSample("passive-burst", "Passive_Hit", 90037007);
            yield return playback.Observe(mark, flight, impact, burst);
            AssertBasicAttackPlayback(playback, flight, impact, 30070101, 32070101, "Lux_Model_AutoAttack");
            mark.AssertPlayed(playback.Directory);
            burst.AssertPlayed(playback.Directory);
            var contact = playback.FindFrame(MobaExecutionKind.DamageApply, 30070101);
            Assert.That(mark.FirstFrame, Is.LessThan(flight.FirstFrame), playback.Directory);
            Assert.That(mark.LastFrame, Is.InRange(contact - 2, contact + 3), playback.Directory);
            Assert.That(burst.FirstFrame, Is.InRange(contact, contact + 4), playback.Directory);
            Assert.That(playback.FindTargets(MobaExecutionKind.DamageApply, 30070000), Has.Count.EqualTo(1), playback.Directory);
            Assert.That(playback.RequestFrames, Has.Count.EqualTo(1), playback.Directory);
            Assert.That(Vector2.Distance(new Vector2(mark.StartPosition.x, mark.StartPosition.z),
                new Vector2(burst.StartPosition.x, burst.StartPosition.z)), Is.LessThan(.15f), playback.Directory);
        }

        private static void AssertBasicAttackPlayback(AttachedEffectPlayback playback, PreviewEffectSample flight,
            PreviewEffectSample impact, int skillId, int projectileId, string clip)
        {
            var cast = playback.FindFrame(MobaExecutionKind.SkillCast, skillId);
            var launch = playback.FindFrame(MobaExecutionKind.ProjectileLaunch, projectileId);
            var contact = playback.FindFrame(MobaExecutionKind.DamageApply, skillId);
            Assert.That(cast, Is.GreaterThanOrEqualTo(0), playback.Directory);
            Assert.That(launch - cast, Is.InRange(6, 9), playback.Directory);
            Assert.That(contact, Is.GreaterThan(launch), playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain(clip), playback.Directory);
            Assert.That(flight.FirstFrame, Is.InRange(launch, launch + 4), playback.Directory);
            Assert.That(flight.Moved, Is.True, flight.Summary);
            Assert.That(impact.FirstFrame, Is.InRange(contact, contact + 4), playback.Directory);
            flight.AssertPlayed(playback.Directory);
            impact.AssertPlayed(playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarQ_TwoTargets_RenderSeparateImpactsAndRetireProjectile()
        {
            const string caseId = "veigar-q-two-targets";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            var flight = new PreviewEffectSample("flight", "Veigar_Hextech_Q_Projectile", 90034008);
            var first = new PreviewEffectSample("first-hit", "Veigar_Hextech_Q_Hit", 90034007,
                filter: node => node.position.z < -1f);
            var second = new PreviewEffectSample("second-hit", "Veigar_Hextech_Q_Hit", 90034007,
                filter: node => node.position.z >= -1f && node.position.z < .85f);
            var unexpected = new PreviewEffectSample("unexpected-hit", "Veigar_Hextech_Q_Hit", 90034007,
                filter: node => node.position.z >= .85f);
            var playback = new AttachedEffectPlayback(caseId, first.AssetId);
            yield return playback.Observe(flight, first, second, unexpected);
            flight.AssertPlayed(playback.Directory);
            first.AssertPlayed(playback.Directory);
            second.AssertPlayed(playback.Directory);
            Assert.That(flight.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(first.ObservedInstances + second.ObservedInstances, Is.EqualTo(2), playback.Directory);
            Assert.That(flight.Moved, Is.True, playback.Directory);
            Assert.That(first.FirstFrame, Is.LessThan(second.FirstFrame), playback.Directory);
            Assert.That(flight.LastFrame, Is.InRange(second.FirstFrame - 4, second.FirstFrame), playback.Directory);
            Assert.That(unexpected.FirstFrame, Is.EqualTo(-1), playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarR_DisplacedTarget_RendersFlightAndImpactAtNewPosition()
        {
            const string caseId = "veigar-r-track-displaced-target";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureVeigarTracking(caseId);
        }

        private static IEnumerator CaptureVeigarTracking(string caseId)
        {
            var flight = new PreviewEffectSample("tracking-flight", "Veigar_Hextech_R_Projectile", 90034011);
            var impact = new PreviewEffectSample("impact", "Veigar_Hextech_R_Hit", 90034010);
            var playback = new AttachedEffectPlayback(caseId, impact.AssetId);
            var displacedFrame = -1;
            yield return playback.ObserveWithContext(context =>
            {
                if (displacedFrame >= 0 || !context.Session.TryGetWorld(out var world)) return;
                var players = world.Services.Resolve<MobaPlayerActorMapService>();
                var actors = world.Services.Resolve<MobaActorRegistry>();
                if (players.TryGetActorId(new PlayerId("preview_target"), out var targetId) &&
                    actors.TryGet(targetId, out var target) && target.transform.Value.Position.X > 9f)
                    displacedFrame = context.LastFrame;
            }, flight, impact);
            flight.AssertPlayed(playback.Directory);
            impact.AssertPlayed(playback.Directory);
            Assert.That(flight.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(impact.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(displacedFrame, Is.GreaterThan(flight.FirstFrame), playback.Directory);
            Assert.That(flight.EndPosition.x - flight.StartPosition.x, Is.GreaterThan(1f), playback.Directory);
            Assert.That(impact.FirstFrame, Is.GreaterThan(displacedFrame), playback.Directory);
            Assert.That(DistanceOnGround(impact.StartPosition, new Vector3(10f, 0f, 2f)), Is.LessThan(1f), playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarR_FullHealthTarget_RendersImpactAndBaseDamage()
        {
            const string caseId = "veigar-r";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureVeigarHealthScaling(caseId, 50000f, 175f);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarR_LowHealthTarget_RendersSameImpactAndAmplifiedDamage()
        {
            const string caseId = "veigar-r-low-health";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureVeigarHealthScaling(caseId, 10000f, 350f);
        }

        private static IEnumerator CaptureVeigarHealthScaling(string caseId, float initialHp, float expectedDamage)
        {
            const int projectileId = 32040501;
            const int skillId = 30040501;
            var flight = new PreviewEffectSample("flight", "Veigar_Hextech_R_Projectile", 90034011,
                assertInstance: node => AssertVeigarBranch(node, "Fx_R_MainMissile"));
            var impact = new PreviewEffectSample("impact", "Veigar_Hextech_R_Hit", 90034010,
                assertInstance: node => AssertVeigarBranch(node, "Fx_SpellR_Explosion"));
            var playback = new AttachedEffectPlayback(caseId, impact.AssetId);
            var hpInFlight = -1f;
            var finalHp = -1f;
            var targetId = 0;
            yield return playback.ObserveWithContext(context =>
            {
                if (!context.Session.TryGetWorld(out var world) ||
                    !world.Services.Resolve<MobaPlayerActorMapService>().TryGetActorId(new PlayerId("preview_target"), out targetId) ||
                    !world.Services.Resolve<MobaActorRegistry>().TryGet(targetId, out var target)) return;
                finalHp = new MobaAttrs(target).Hp;
                if (hpInFlight < 0 && flight.FirstFrame >= 0 && impact.FirstFrame < 0) hpInFlight = finalHp;
            }, flight, impact);

            var cast = playback.FindFrame(MobaExecutionKind.SkillCast, skillId);
            var launch = playback.FindFrame(MobaExecutionKind.ProjectileLaunch, projectileId);
            var hit = playback.FindTargets(MobaExecutionKind.ProjectileHit, projectileId).Single();
            var damage = playback.FindTargets(MobaExecutionKind.DamageApply, skillId).Single();
            File.AppendAllLines(Path.Combine(playback.Directory, "samples.txt"), new[]
            {
                $"target={targetId} cast={cast} launch={launch} hit={hit.Frame} damage={damage.Frame} hpInFlight={hpInFlight} finalHp={finalHp}",
            });
            flight.AssertPlayed(playback.Directory);
            impact.AssertPlayed(playback.Directory);
            Assert.That(flight.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(flight.Moved, Is.True, playback.Directory);
            Assert.That(impact.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain("Veigar_Model_SpellR"), playback.Directory);
            Assert.That(cast, Is.GreaterThanOrEqualTo(0), playback.Directory);
            Assert.That(launch - cast, Is.InRange(8, 10),
                $"Authoritative release must follow the source activation at 7/24s (around 9 ticks at 30 Hz). {playback.Directory}");
            Assert.That(flight.FirstFrame, Is.InRange(launch, launch + 4), playback.Directory);
            Assert.That(launch, Is.GreaterThanOrEqualTo(0).And.LessThan(hit.Frame), playback.Directory);
            Assert.That(hit.Target, Is.EqualTo(targetId), playback.Directory);
            Assert.That(damage, Is.EqualTo((hit.Frame, (long)targetId)), playback.Directory);
            Assert.That(impact.FirstFrame, Is.InRange(hit.Frame, hit.Frame + 4), playback.Directory);
            Assert.That(flight.LastFrame, Is.LessThanOrEqualTo(impact.FirstFrame + 1), playback.Directory);
            Assert.That(DistanceOnGround(impact.StartPosition, new Vector3(7f, 0f, 1.5f)), Is.LessThan(1f), playback.Directory);
            Assert.That(hpInFlight, Is.EqualTo(initialHp).Within(.01f), playback.Directory);
            Assert.That(finalHp, Is.EqualTo(initialHp - expectedDamage).Within(.01f), playback.Directory);

            static void AssertVeigarBranch(Transform instance, string branch) =>
                Assert.That(instance.GetComponentsInChildren<Transform>().Any(node => node.name == branch), Is.True, branch);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator LuxQ_TwoTargets_RenderDistinctHitsAndCages()
        {
            const string caseId = "lux-q-two-targets";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureLuxQTwoTargets(caseId);
        }

        private static IEnumerator CaptureLuxQTwoTargets(string caseId)
        {
            const int projectileId = 32070201;
            const int skillId = 30070201;
            const int rootId = 30070290;
            const int markId = 30070090;
            const int impactAssetId = 90037011;
            var firstPosition = new Vector3(7f, 0f, -.5f);
            var secondPosition = new Vector3(7f, 0f, 2f);
            bool AtFirst(Transform node) => DistanceOnGround(node.position, firstPosition) < .75f;
            bool AtSecond(Transform node) => DistanceOnGround(node.position, secondPosition) < .75f;
            bool Elsewhere(Transform node) => !AtFirst(node) && !AtSecond(node);
            var flight = new PreviewEffectSample("flight", "Lux_DarkStar_Q_Projectile", 90037012);
            var first = new PreviewEffectSample("first-cage", "Lux_DarkStar_Q_Cage", 90037010,
                filter: AtFirst, assertInstance: AssertLuxCageLayers);
            var second = new PreviewEffectSample("second-cage", "Lux_DarkStar_Q_Cage", 90037010,
                filter: AtSecond, assertInstance: AssertLuxCageLayers);
            var stray = new PreviewEffectSample("stray-cage", "Lux_DarkStar_Q_Cage", 90037010, filter: Elsewhere);
            var firstImpact = new PreviewEffectSample("first-hit", "Lux_DarkStar_Q_Hit", impactAssetId, filter: AtFirst);
            var secondImpact = new PreviewEffectSample("second-hit", "Lux_DarkStar_Q_Hit", impactAssetId, filter: AtSecond);
            var strayImpact = new PreviewEffectSample("stray-hit", "Lux_DarkStar_Q_Hit", impactAssetId, filter: Elsewhere);
            var playback = new AttachedEffectPlayback(caseId, impactAssetId);
            var firstActor = 0;
            var secondActor = 0;
            yield return playback.ObserveWithContext(context =>
            {
                if (firstActor != 0 && secondActor != 0) return;
                if (!context.Session.TryGetWorld(out var world)) return;
                var actors = world.Services.Resolve<MobaPlayerActorMapService>();
                actors.TryGetActorId(new PlayerId("preview_first"), out firstActor);
                actors.TryGetActorId(new PlayerId("preview_second"), out secondActor);
            }, flight, first, second, stray, firstImpact, secondImpact, strayImpact);

            foreach (var effect in new[] { flight, first, second, firstImpact, secondImpact })
            {
                effect.AssertPlayed(playback.Directory);
                Assert.That(effect.ObservedInstances, Is.EqualTo(1), playback.Directory);
            }
            Assert.That(playback.CastingClips, Does.Contain("Lux_Model_SpellQ"), playback.Directory);
            Assert.That(flight.Moved, Is.True, playback.Directory);
            Assert.That(first.FirstFrame, Is.GreaterThan(flight.FirstFrame), playback.Directory);
            Assert.That(second.FirstFrame, Is.GreaterThan(first.FirstFrame), playback.Directory);
            Assert.That(stray.ObservedInstances + strayImpact.ObservedInstances, Is.Zero, playback.Directory);
            Assert.That(firstActor, Is.Positive, playback.Directory);
            Assert.That(secondActor, Is.Positive.And.Not.EqualTo(firstActor), playback.Directory);
            var hits = playback.FindTargets(MobaExecutionKind.ProjectileHit, projectileId).OrderBy(hit => hit.Frame).ToArray();
            Assert.That(hits.Select(hit => hit.Target), Is.EqualTo(new long[] { firstActor, secondActor }), playback.Directory);
            Assert.That(playback.FindTargets(MobaExecutionKind.DamageApply, skillId), Is.EquivalentTo(hits), playback.Directory);
            Assert.That(playback.FindTargets(MobaExecutionKind.BuffApply, rootId), Is.EquivalentTo(hits), playback.Directory);
            Assert.That(playback.FindTargets(MobaExecutionKind.BuffApply, markId), Is.EquivalentTo(hits), playback.Directory);
            Assert.That(flight.LastFrame, Is.InRange(hits[0].Frame, hits[1].Frame + 4), playback.Directory);
            Assert.That(firstImpact.FirstFrame, Is.InRange(hits[0].Frame, hits[0].Frame + 4), playback.Directory);
            Assert.That(secondImpact.FirstFrame, Is.InRange(hits[1].Frame, hits[1].Frame + 4), playback.Directory);
            Assert.That(first.FirstFrame, Is.InRange(hits[0].Frame, hits[0].Frame + 4), playback.Directory);
            Assert.That(second.FirstFrame, Is.InRange(hits[1].Frame, hits[1].Frame + 4), playback.Directory);
            Assert.That(first.LastFrame, Is.LessThan(second.LastFrame), playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator LuxE_Recast_RendersFlightFieldExplosionAndCleanup()
        {
            const string caseId = "lux-e";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureLuxOrb(caseId, recast: true);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator LuxE_NaturalExpiry_RendersFlightFieldExplosionAndCleanup()
        {
            const string caseId = "lux-e-natural-expiry";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureLuxOrb(caseId, recast: false);
        }

        private static IEnumerator CaptureLuxOrb(string caseId, bool recast)
        {
            var flight = new PreviewEffectSample("flight", "Lux_DarkStar_E_Projectile", 90037006);
            var field = new PreviewEffectSample("field", "Lux_DarkStar_E_Charge", 90037004);
            var explosion = new PreviewEffectSample("explosion", "Lux_DarkStar_E_Explosion", 90037005,
                assertInstance: instance => AssertSourceLayers(instance,
                    "FX_E_Explosion/PS_MainSphere", "FX_E_Explosion/PS_Impact_ImpactLight"));
            var playback = new AttachedEffectPlayback(caseId, explosion.AssetId);
            yield return playback.Observe(flight, field, explosion);
            foreach (var effect in new[] { flight, field, explosion })
            {
                effect.AssertPlayed(playback.Directory);
                Assert.That(effect.ObservedInstances, Is.EqualTo(1), effect.Summary);
            }
            Assert.That(flight.Moved, Is.True, playback.Directory);
            Assert.That(field.FirstFrame, Is.GreaterThan(flight.FirstFrame), playback.Directory);
            Assert.That(flight.LastFrame, Is.InRange(field.FirstFrame - 4, field.FirstFrame), playback.Directory);
            Assert.That(field.LastFrame, Is.InRange(explosion.FirstFrame - 4, explosion.FirstFrame), playback.Directory);
            Assert.That(DistanceOnGround(field.StartPosition, new Vector3(7f, 0f, 1f)), Is.LessThan(.1f), playback.Directory);
            Assert.That(DistanceOnGround(field.StartPosition, explosion.StartPosition), Is.LessThan(.1f), playback.Directory);
            Assert.That(playback.FindFrame(MobaExecutionKind.SkillCast, 30070402) >= 0, Is.EqualTo(recast), playback.Directory);
            var damage = playback.FindFrame(MobaExecutionKind.DamageApply, 30070401);
            Assert.That(damage, Is.InRange(explosion.FirstFrame - 4, explosion.FirstFrame + 4), playback.Directory);
            Assert.That(playback.FindFrame(MobaExecutionKind.DamageApply, 30070401, damage), Is.EqualTo(-1), playback.Directory);
        }

        private static float DistanceOnGround(Vector3 first, Vector3 second)
            => Vector2.Distance(new Vector2(first.x, first.z), new Vector2(second.x, second.z));

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarPassive_FromScenario_RendersGrowthOnCasterAfterHit()
        {
            const string caseId = "veigar-passive-growth";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureVeigarPassive(caseId);
        }

        private static IEnumerator CaptureVeigarPassive(string caseId)
        {
            const int skillId = 30040201;
            const int buffId = 30040000;
            const int assetId = 90034021;
            var casterId = 0;
            var growth = new PreviewEffectSample("passive-growth", "Veigar_Hextech_Passive_Growth", assetId);
            var playback = new AttachedEffectPlayback(caseId, assetId);
            yield return playback.ObserveWithContext(context => casterId = context.LocalActorId, growth);

            var castFrame = playback.FindFrame(MobaExecutionKind.SkillCast, skillId);
            var damageFrame = playback.FindFrame(MobaExecutionKind.DamageApply, skillId);
            var buffs = playback.FindTargets(MobaExecutionKind.BuffApply, buffId);
            Assert.That(castFrame, Is.GreaterThanOrEqualTo(0), playback.Directory);
            Assert.That(damageFrame, Is.GreaterThan(castFrame), playback.Directory);
            Assert.That(buffs, Has.Count.EqualTo(1), playback.Directory);
            Assert.That(buffs[0].Target, Is.EqualTo(casterId), playback.Directory);
            Assert.That(buffs[0].Frame, Is.EqualTo(damageFrame), playback.Directory);
            Assert.That(playback.RequestFrames, Has.Count.EqualTo(1), playback.Directory);
            Assert.That(growth.FirstFrame, Is.InRange(damageFrame, damageFrame + 4), playback.Directory);
            Assert.That(DistanceOnGround(growth.StartPosition, new Vector3(7f, 0f, -4f)),
                Is.LessThan(.15f), playback.Directory);
            growth.AssertPlayed(playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarQ_FromScenario_RendersPalmCharge()
        {
            const string caseId = "veigar-q";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureVeigarCasterEffect(caseId, 30040201, 90034018, "Q_Charge", "Q", 1,
                "Pelvis_Translate/R_Hand_Skn/R_Palm_Scale");
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarW_FromScenario_RendersPalmCharge()
        {
            const string caseId = "veigar-w";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureVeigarCasterEffect(caseId, 30040301, 90034019, "W_Charge", "W", 6,
                "Pelvis_Translate/R_Hand_Skn/R_Palm_Scale");
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarE_FromScenario_RendersWeaponActivation()
        {
            const string caseId = "veigar-e";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureVeigarCasterEffect(caseId, 30040401, 90034020, "E_WeaponActivation", "E", 11,
                "Pelvis_Translate/L_Hand_Skn/Weapon/Weapon_Eye");
        }

        private static IEnumerator CaptureVeigarCasterEffect(string caseId, int skillId, int assetId,
            string effectName, string spell, int startFrameOffset, string socketPath)
        {
            var effect = new PreviewEffectSample("caster-effect", "Veigar_Hextech_" + effectName, assetId);
            var playback = new AttachedEffectPlayback(caseId, assetId);
            yield return playback.ObserveWithContext(_ =>
            {
                var instance = Object.FindObjectsOfType<Transform>().FirstOrDefault(effect.Matches);
                if (instance == null) return;
                var model = instance.GetComponentInParent<Animator>();
                Assert.That(model, Is.Not.Null, playback.Directory);
                var socket = model.transform.Find(socketPath);
                Assert.That(socket, Is.Not.Null, playback.Directory);
                Assert.That(instance.parent == socket, Is.True,
                    $"Expected parent {socketPath}, got {instance.parent?.name}. {playback.Directory}");
                Assert.That(instance.localPosition.sqrMagnitude, Is.LessThan(.0001f), playback.Directory);
            }, effect);

            var cast = playback.FindFrame(MobaExecutionKind.SkillCast, skillId);
            Assert.That(cast, Is.GreaterThanOrEqualTo(0), playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain("Veigar_Model_Spell" + spell), playback.Directory);
            effect.AssertPlayed(playback.Directory);
            Assert.That(effect.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(effect.FirstFrame - cast, Is.EqualTo(startFrameOffset).Within(2), playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarW_FromScenario_RendersWarningFallAndImpact()
        {
            PrepareCapture("veigar-w", previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureVeigarArea("veigar-w", 42040301, 90034016, false, "Warning", "Falling", "Impact");
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarW_TargetLeaves_RendersImpactWithoutDamage()
        {
            const string caseId = "veigar-w-target-leaves";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureVeigarArea(caseId, 42040301, 90034016, true, "Warning", "Falling", "Impact");
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarE_FromScenario_RendersWarningAndCage()
        {
            PrepareCapture("veigar-e", previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureVeigarArea("veigar-e", 42040402, 90034017, false, "Warning", "Boundary");
        }

        /// <summary>
        /// 验证两侧触边的敌人各受控一次，笼内静止的敌人不受控。
        /// </summary>
        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator VeigarE_FromScenario_StunsBothWalkersDuringOneVisibleCage()
        {
            const string caseId = "veigar-e-boundary";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureVeigarArea(caseId, 42040402, 90034017, false, true, "Warning", "Boundary");
        }

        private static IEnumerator CaptureAnnieSummon(string caseId, bool expectAttack, bool expectEnrage = false,
            bool killSummon = false)
        {
            const int summonId = 30030502;
            const int enrageBuff = 30030503;
            var directory = CreatePreviewEvidenceDirectory(killSummon ? "annie-r-tibbers-killed" : caseId);
            var samples = new List<string>();
            var attacks = new TibbersAttackContinuity();
            var summons = new List<int>();
            var landing = new PreviewEffectSample("landing", "Void_Annie_Tibbers_Spawn", 90033006);
            var impact = new PreviewEffectSample("tibbers-impact", "Void_Annie_Tibbers_Hit", TibbersHitVfxId);
            var enragedImpact = new PreviewEffectSample("tibbers-enraged-impact", "Void_Annie_Tibbers_Hit", TibbersHitVfxId);
            var impactRequests = new List<(int frame, int source, int target)>();
            var damageResults = new List<(int frame, int source, int target)>();
            var despawnEvents = new List<(int actor, int reason)>();
            var subscriptions = new List<System.IDisposable>();
            MobaTraceRegistry trace = null;
            var petId = 0;
            var petPixels = 0;
            var lastFrame = -1;
            var castPose = -1;
            var attackPose = -1;
            var enragedPose = -1;
            var firstEnragedCast = -1;
            var lethalApplied = false;
            var despawnFrame = -1;
            var summonSpawnFrame = -1;
            var logicalDespawnFrame = -1;
            var retirementFrame = -1;
            var retirementPixels = 0;
            var deathProgress = 0f;
            yield return WaitForPlayback(caseId, () =>
            {
                if (!TryGetPreviewContext(lastFrame, out var context)) return;
                lastFrame = context.LastFrame;
                Assert.IsTrue(context.Session.TryGetWorld(out var world));
                trace ??= world.Services.Resolve<MobaTraceRegistry>();
                if (subscriptions.Count == 0)
                {
                    var bus = world.Services.Resolve<IEventBus>();
                    var play = new EventKey<PresentationEventArgs>(TriggeringIdUtil.GetEventEid(MobaPresentationTriggering.Events.Play));
                    var afterDamage = new EventKey<DamageResult>(TriggeringIdUtil.GetEventEid(DamagePipelineEvents.AfterApply));
                    var despawn = new EventKey<SummonEventPayload>(TriggeringIdUtil.GetEventEid(MobaSummonTriggering.Events.Despawned));
                    subscriptions.Add(bus.Subscribe(despawn, payload =>
                    {
                        if (payload.SummonId == summonId)
                            despawnEvents.Add((payload.SummonActorId, payload.Reason));
                    }));
                    subscriptions.Add(bus.Subscribe(play, request =>
                    {
                        if (request.TemplateId != TibbersHitVfxId) return;
                        Assert.That(request.Targets, Is.EqualTo(new[] { request.TargetActorId }), directory);
                        impactRequests.Add((context.LastFrame, request.SourceActorId, request.TargetActorId));
                    }));
                    subscriptions.Add(bus.Subscribe(afterDamage, result =>
                    {
                        if (result.ReasonParam == TibbersBasicAttackSkillId)
                            damageResults.Add((context.LastFrame, result.AttackerActorId, result.TargetActorId));
                    }));
                }
                var active = Object.FindObjectsOfType<Transform>();
                Assert.IsFalse(active.Any(node => node.name == "Void_Annie_R_Summon(Clone)" || node.name == "Vfx_90033005"),
                    "The showcase bear must not overlap the real summon.");
                landing.Observe(active, lastFrame, directory, samples);
                impact.Observe(active, lastFrame, directory, samples);
                if (expectEnrage && firstEnragedCast < 0)
                    firstEnragedCast = TraceFrames(trace, MobaExecutionKind.SkillCast, TibbersEnragedAttackSkillId).DefaultIfEmpty(-1).First();
                if (firstEnragedCast >= 0)
                    enragedImpact.Observe(active, lastFrame, directory, samples);
                if (castPose < 0 && Object.FindObjectsOfType<Animator>().Any(animator => animator.isInitialized &&
                    animator.GetCurrentAnimatorStateInfo(0).shortNameHash == Animator.StringToHash("Void_Annie_Model_SpellR")))
                {
                    castPose = lastFrame;
                    Capture(directory, "annie-cast", lastFrame, samples);
                }

                var alive = world.Services.Resolve<MobaSummonService>().TryGetSummons(context.LocalActorId, summons, summonId);
                if (alive)
                {
                    Assert.That(summons, Has.Count.EqualTo(1), directory);
                    Assert.That(petId, Is.EqualTo(0).Or.EqualTo(summons[0]), directory);
                    petId = summons[0];
                    if (summonSpawnFrame < 0) summonSpawnFrame = lastFrame;
                    if (killSummon && !lethalApplied && lastFrame >= summonSpawnFrame + 30)
                    {
                        var lethal = new AttackInfo
                        {
                            AttackerActorId = context.LocalActorId,
                            TargetActorId = petId,
                            DamageType = DamageType.Physical,
                            CritType = CritType.None,
                            ReasonKind = DamageReasonKind.Environment
                        };
                        lethal.BaseDamage.BaseValue = 1000000f;
                        Assert.IsNotNull(world.Services.Resolve<DamagePipelineService>().Execute(lethal), directory);
                        lethalApplied = true;
                    }
                }
                if (expectEnrage && !lethalApplied && damageResults.Count >= 3)
                {
                    var lethal = new AttackInfo
                    {
                        AttackerActorId = damageResults[0].target,
                        TargetActorId = context.LocalActorId,
                        DamageType = DamageType.Physical,
                        CritType = CritType.None,
                        ReasonKind = DamageReasonKind.Environment
                    };
                    lethal.BaseDamage.BaseValue = 1000000f;
                    Assert.IsNotNull(world.Services.Resolve<DamagePipelineService>().Execute(lethal), directory);
                    Assert.IsTrue(world.Services.Resolve<MobaActorRegistry>().TryGet(context.LocalActorId, out var owner), directory);
                    Assert.That(new MobaAttrs(owner).Hp, Is.Zero, directory);
                    lethalApplied = true;
                }
                if (petId == 0) return;
                var shell = active.FirstOrDefault(node => node.name == $"Shell_Summon_{summonId}_{petId}");
                if (!alive && logicalDespawnFrame < 0) logicalDespawnFrame = lastFrame;
                if (!alive && shell == null && despawnFrame < 0) despawnFrame = lastFrame;
                if (shell == null) return;
                if (petPixels <= 20 && shell.GetComponentInChildren<SkinnedMeshRenderer>() != null)
                    petPixels = System.Math.Max(petPixels, Capture(directory, "tibbers-model", lastFrame,
                        samples, previousBest: petPixels, isolatedBranch: shell));
                var petAnimator = shell.GetComponentInChildren<Animator>();
                if (!alive && petAnimator != null && petAnimator.isInitialized)
                {
                    var pose = petAnimator.GetCurrentAnimatorStateInfo(0);
                    if (pose.shortNameHash == Animator.StringToHash("Void_Annie_Tibbers_Death"))
                    {
                        if (retirementFrame < 0) retirementFrame = lastFrame;
                        deathProgress = System.Math.Max(deathProgress, pose.normalizedTime);
                        Assert.IsFalse(world.Services.Resolve<MobaActorRegistry>().TryGet(petId, out _), directory);
                        Assert.IsTrue(shell.GetComponentsInChildren<Collider>().All(collider => !collider.enabled), directory);
                        if (pose.normalizedTime >= .35f && retirementPixels <= 20)
                            retirementPixels = Capture(directory, "tibbers-death-action", lastFrame,
                                samples, previousBest: retirementPixels, isolatedBranch: shell);
                    }
                }
                if (world.Services.Resolve<MobaActorRegistry>().TryGet(petId, out var pet))
                    attacks.Observe(pet, petAnimator, lastFrame);
                if ((attackPose < 0 || (firstEnragedCast >= 0 && enragedPose < 0)) && petAnimator != null && petAnimator.isInitialized &&
                    petAnimator.GetCurrentAnimatorClipInfo(0).Any(clip => clip.clip.name.Contains("Attack")))
                {
                    if (firstEnragedCast < 0)
                    {
                        attackPose = lastFrame;
                        Capture(directory, "tibbers-first-attack", lastFrame, samples);
                    }
                    else
                    {
                        enragedPose = lastFrame;
                        Capture(directory, "tibbers-enraged-attack", lastFrame, samples);
                    }
                }
            }, () => subscriptions.ForEach(subscription => subscription.Dispose()), previewOnly: true);

            Assert.IsNotNull(trace, directory);
            var spawn = TraceFrames(trace, MobaExecutionKind.SummonSpawn, summonId);
            var hits = TraceFrames(trace, MobaExecutionKind.DamageApply, TibbersBasicAttackSkillId, petId);
            samples.Add($"castPose={castPose} spawn=[{string.Join(",", spawn)}] pet={petId} " +
                $"attackPose={attackPose} hits=[{string.Join(",", hits)}] despawn={despawnFrame} modelPixels={petPixels}");
            samples.Add($"logicalDespawn={logicalDespawnFrame} retirement={retirementFrame} deathProgress={deathProgress} deathPixels={retirementPixels}");
            samples.Add($"despawn events=[{string.Join(",", despawnEvents)}]");
            samples.Add(landing.Summary);
            samples.Add(impact.Summary);
            if (expectEnrage)
            {
                samples.Add($"firstEnragedCast={firstEnragedCast} enragedPose={enragedPose}");
                samples.Add(enragedImpact.Summary);
            }
            samples.Add($"impact requests=[{string.Join(",", impactRequests)}]");
            File.WriteAllLines(Path.Combine(directory, "samples.txt"), samples);
            Assert.That(TraceFrames(trace, MobaExecutionKind.SkillCast, 30030501), Has.Length.EqualTo(1), directory);
            Assert.That(spawn, Has.Length.EqualTo(1), directory);
            Assert.That(castPose, Is.InRange(0, spawn[0] + 2), directory);
            Assert.That(petId, Is.Positive, directory);
            Assert.That(petPixels, Is.GreaterThan(20), directory);
            landing.AssertPlayed(directory);
            Assert.That(Vector2.Distance(new Vector2(7f, 1f), new Vector2(landing.StartPosition.x, landing.StartPosition.z)),
                Is.LessThan(.15f), directory);
            Assert.That(landing.FirstFrame, Is.InRange(spawn[0], spawn[0] + 4), directory);
            Assert.That(impactRequests, Is.EqualTo(damageResults), directory);
            Assert.That(damageResults, Has.Count.EqualTo(hits.Length), directory);
            if (expectAttack)
            {
                attacks.WriteEvidence(directory);
                attacks.AssertContinuous(directory, expectEnrage);
                Assert.That(attackPose, Is.GreaterThanOrEqualTo(spawn[0]), directory);
                Assert.That(hits.Length, Is.GreaterThanOrEqualTo(2), directory);
                Assert.That(hits[0], Is.InRange(spawn[0], attackPose + 24), directory);
                if (expectEnrage)
                {
                    var enragedAt = TraceFrames(trace, MobaExecutionKind.BuffApply, enrageBuff).Single();
                    var normalHits = hits.Where(frame => frame < enragedAt).ToArray();
                    var enragedHits = hits.Where(frame => frame >= enragedAt).ToArray();
                    Assert.That(normalHits.Length, Is.GreaterThanOrEqualTo(2), directory);
                    Assert.That(enragedHits.Length, Is.GreaterThanOrEqualTo(2), directory);
                    Assert.That(normalHits.Skip(1).Select((frame, index) => frame - normalHits[index]), Is.All.EqualTo(24), directory);
                    Assert.That(enragedHits.Skip(1).Select((frame, index) => frame - enragedHits[index]), Is.All.EqualTo(18), directory);
                    Assert.That(firstEnragedCast, Is.EqualTo(normalHits.Last() + 24).And.EqualTo(enragedHits[0]), directory);
                    Assert.That(enragedPose, Is.InRange(firstEnragedCast, firstEnragedCast + 18), directory);
                    Assert.That(damageResults.Select(hit => hit.target).Distinct().Count(), Is.EqualTo(1), directory);
                    enragedImpact.AssertVisible(directory);
                    Assert.That(enragedImpact.FirstFrame, Is.InRange(enragedHits[0], enragedHits[0] + 4), directory);
                }
                else
                    Assert.That(hits.Skip(1).Select((frame, index) => frame - hits[index]), Is.All.EqualTo(24), directory);
                impact.AssertVisible(directory);
                Assert.That(impact.FirstFrame, Is.InRange(hits[0], hits[0] + 4), directory);
                Assert.That(Vector2.Distance(new Vector2(7f, 1f), new Vector2(impact.StartPosition.x, impact.StartPosition.z)),
                    Is.LessThan(.15f), directory);
                Assert.That(despawnFrame, Is.EqualTo(-1), directory);
            }
            else
            {
                Assert.That(attackPose, Is.EqualTo(-1), directory);
                Assert.That(hits, Is.Empty, directory);
                Assert.That(impact.FirstFrame, Is.EqualTo(-1), directory);
                var reason = killSummon ? SummonDespawnReason.Killed : SummonDespawnReason.Timeout;
                Assert.That(despawnEvents, Is.EqualTo(new[] { (petId, (int)reason) }), directory);
                if (killSummon)
                    Assert.That(logicalDespawnFrame - spawn[0], Is.InRange(30, 60), directory);
                else
                    Assert.That(logicalDespawnFrame - spawn[0], Is.InRange(420, 424), directory);
                Assert.That(retirementFrame, Is.InRange(logicalDespawnFrame, logicalDespawnFrame + 4), directory);
                Assert.That(deathProgress, Is.GreaterThan(.9f), directory);
                Assert.That(retirementPixels, Is.GreaterThan(20), directory);
                Assert.That(despawnFrame, Is.GreaterThan(retirementFrame), directory);
            }
        }

        private sealed class TibbersAttackContinuity
        {
            private readonly Dictionary<long, long> _actions = new();
            private readonly Dictionary<int, HashSet<long>> _seen = new();
            private readonly Dictionary<int, float> _peak = new();
            private readonly List<string> _samples = new();
            private readonly List<string> _violations = new();
            private long _lastCast;
            private float _lastProgress;

            public void Observe(ActorEntity pet, Animator animator, int frame)
            {
                if (!pet.hasCharacterHfsm) return;
                var action = pet.characterHfsm.Runtime.Action;
                var skill = action.SkillId;
                if (action.CastInstanceId <= 0 || (skill != TibbersBasicAttackSkillId && skill != TibbersEnragedAttackSkillId))
                {
                    _lastCast = 0;
                    return;
                }

                if (_actions.TryGetValue(action.CastInstanceId, out var initial) && initial != action.InstanceId)
                    _violations.Add($"{frame}: cast {action.CastInstanceId} restarted action {initial} -> {action.InstanceId}");
                else
                    _actions[action.CastInstanceId] = action.InstanceId;

                if (animator == null || !animator.isInitialized || !animator.GetCurrentAnimatorClipInfo(0)
                        .Any(item => item.clip.name == "Void_Annie_Tibbers_Attack1")) return;
                if (!_seen.TryGetValue(skill, out var casts)) _seen[skill] = casts = new HashSet<long>();
                casts.Add(action.CastInstanceId);
                var progress = animator.GetCurrentAnimatorStateInfo(0).normalizedTime;
                if (_lastCast == action.CastInstanceId && progress < _lastProgress - .002f)
                    _violations.Add($"{frame}: cast {action.CastInstanceId} rewound {_lastProgress:F4} -> {progress:F4}");
                if (skill == TibbersEnragedAttackSkillId && Mathf.Abs(animator.speed - 1f) > .001f)
                    _violations.Add($"{frame}: unexpected Animator rate {animator.speed} during HFSM-owned attack");
                _peak[skill] = Mathf.Max(_peak.TryGetValue(skill, out var peak) ? peak : 0f, progress);
                _lastCast = action.CastInstanceId;
                _lastProgress = progress;
                _samples.Add($"{frame}: skill={skill} cast={action.CastInstanceId} action={action.InstanceId} progress={progress:F4}");
            }

            public void WriteEvidence(string directory) =>
                File.WriteAllLines(Path.Combine(directory, "attack-continuity.txt"), _samples.Concat(_violations));

            public void AssertContinuous(string directory, bool expectEnrage)
            {
                Assert.That(_violations.Take(6), Is.Empty, directory);
                Assert.That(_seen[TibbersBasicAttackSkillId], Has.Count.GreaterThanOrEqualTo(2), directory);
                Assert.That(_peak[TibbersBasicAttackSkillId], Is.GreaterThan(.35f), directory);
                if (expectEnrage)
                {
                    Assert.That(_seen[TibbersEnragedAttackSkillId], Has.Count.GreaterThanOrEqualTo(2), directory);
                    Assert.That(_peak[TibbersEnragedAttackSkillId], Is.GreaterThan(.55f), directory);
                }
            }
        }

        private static IEnumerator CaptureVeigarArea(string caseId, int areaId, int assetId, bool targetLeaves,
            params string[] stageNames)
            => CaptureVeigarArea(caseId, areaId, assetId, targetLeaves, false, stageNames);

        private static IEnumerator CaptureVeigarArea(string caseId, int areaId, int assetId, bool targetLeaves,
            bool checkCageContact, params string[] stageNames)
        {
            var directory = CreatePreviewEvidenceDirectory(caseId);
            var samples = new List<string>();
            var stages = stageNames.Select(name => new AreaStageSample(name)).ToArray();
            MobaTraceRegistry trace = null;
            Transform area = null;
            var lastFrame = -1;
            var returned = -1;
            var insideFrame = -1;
            var outsideFrame = -1;
            var insideId = 0;
            var walkers = new[]
            {
                (PlayerId: new PlayerId("preview_walker"), Sign: 1, ActorId: 0, Stunned: -1, Released: -1),
                (PlayerId: new PlayerId("preview_opposite"), Sign: -1, ActorId: 0, Stunned: -1, Released: -1),
            };
            var inactiveLayersChecked = new HashSet<string>();
            var inactiveLayers = stages.Length == 3 ? new[]
            {
                "Warning/Fx_SpellW/Fx_ShapeCharge/PS_LightGrowCenter",
                "Warning/Fx_SpellW/Fx_ShapeCharge/PS_SparksSlow",
                "Warning/Fx_SpellW/Fx_ShapeCharge/PS_Sparks",
                "Impact/Fx_SpellW_Explosion/PS_GlowFAST",
            } : new[] { "Boundary/Cage/CageEnveloppe/Sparks" };
            yield return WaitForPlayback(caseId, () =>
            {
                if (!TryGetPreviewContext(lastFrame, out var context)) return;
                lastFrame = context.LastFrame;
                Assert.IsTrue(context.Session.TryGetWorld(out var world));
                trace ??= world.Services.Resolve<MobaTraceRegistry>();
                var active = Object.FindObjectsOfType<Transform>().Where(node => node.name == $"Vfx_{assetId}").ToArray();
                if (active.Length == 0)
                {
                    if (area != null && !area.gameObject.activeInHierarchy && returned < 0)
                    {
                        returned = lastFrame;
                        if (checkCageContact) Capture(directory, "cage-returned", lastFrame, samples);
                    }
                    return;
                }
                if (area == null) area = active[0];
                Assert.That(active, Is.EqualTo(new[] { area }), directory);
                Assert.That(Vector2.Distance(new Vector2(7f, 1f), new Vector2(area.position.x, area.position.z)), Is.LessThan(.1f), directory);
                if (targetLeaves && outsideFrame < 0 &&
                    world.Services.Resolve<MobaPlayerActorMapService>().TryGetActorId(new PlayerId("preview_target"), out var targetId) &&
                    world.Services.Resolve<MobaActorRegistry>().TryGet(targetId, out var target))
                {
                    var position = target.transform.Value.Position;
                    if (insideFrame < 0 && Mathf.Abs(position.X - area.position.x) < .25f &&
                        Mathf.Abs(position.Z - area.position.z) < .25f) insideFrame = lastFrame;
                    if (insideFrame >= 0 && position.X - area.position.x > 3.5f) outsideFrame = lastFrame;
                }
                var envelope = area.Find("Boundary/Cage/CageEnveloppe");
                if (envelope != null && envelope.gameObject.activeInHierarchy)
                {
                    Assert.That(envelope.GetComponent<MeshRenderer>().bounds.size.x, Is.InRange(6f, 8f), directory);
                    for (var column = 2; column <= 6; column++)
                    {
                        var path = $"Boundary/Cage/pCube{column}/PS_ShapeVertical/Sparks";
                        var layer = area.Find(path);
                        Assert.That(layer, Is.Not.Null, $"{path}: {directory}");
                        Assert.That(layer.gameObject.activeInHierarchy, Is.True, $"{path}: {directory}");
                    }
                }
                foreach (var path in inactiveLayers)
                {
                    var layer = area.Find(path);
                    Assert.That(layer, Is.Not.Null, $"{path}: {directory}");
                    if (!layer.parent.gameObject.activeInHierarchy) continue;
                    Assert.That(layer.gameObject.activeSelf, Is.False, $"{path}: {directory}");
                    inactiveLayersChecked.Add(path);
                }
                foreach (var stage in stages) stage.Observe(area, lastFrame, directory, samples);
                if (!checkCageContact) return;
                var players = world.Services.Resolve<MobaPlayerActorMapService>();
                var registry = world.Services.Resolve<MobaActorRegistry>();
                Assert.IsTrue(players.TryGetActorId(new PlayerId("preview_inside"), out insideId), directory);
                Assert.IsTrue(registry.TryGet(insideId, out var inside), directory);
                var insidePosition = inside.transform.Value.Position;
                Assert.That(Vector2.Distance(new Vector2(insidePosition.X, insidePosition.Z),
                    new Vector2(area.position.x, area.position.z)), Is.LessThan(.1f), directory);
                Assert.That(HasCageStun(inside), Is.False, directory);
                for (var index = 0; index < walkers.Length; index++)
                {
                    ref var observation = ref walkers[index];
                    Assert.IsTrue(players.TryGetActorId(observation.PlayerId, out observation.ActorId), directory);
                    Assert.IsTrue(registry.TryGet(observation.ActorId, out var walker), directory);
                    if (observation.Stunned < 0 && HasCageStun(walker))
                    {
                        observation.Stunned = lastFrame;
                        var position = walker.transform.Value.Position;
                        Assert.That((position.X - area.position.x) * observation.Sign, Is.InRange(2.5f, 4.3f), directory);
                        samples.Add($"walker={observation.ActorId} stunned={lastFrame} at ({position.X}, {position.Z}); inside={insideId}");
                        Capture(directory, $"edge-contact-{observation.PlayerId}", lastFrame, samples);
                    }
                    if (observation.Stunned >= 0 && observation.Released < 0 && !HasCageStun(walker))
                        observation.Released = lastFrame;
                }
            }, previewOnly: true);

            Assert.IsNotNull(trace, directory);
            var spawn = TraceFrames(trace, MobaExecutionKind.AreaSpawn, areaId);
            var expiry = TraceFrames(trace, MobaExecutionKind.AreaExpire, areaId);
            var damage = TraceFrames(trace, MobaExecutionKind.DamageApply, 30040301);
            samples.Add($"spawn=[{string.Join(",", spawn)}] expiry=[{string.Join(",", expiry)}] damage=[{string.Join(",", damage)}] returned={returned}");
            if (targetLeaves) samples.Add($"targetInside={insideFrame} targetOutside={outsideFrame}");
            if (checkCageContact) samples.AddRange(walkers.Select(walker => $"walker={walker.ActorId} released={walker.Released}"));
            samples.AddRange(stages.Select(stage => $"{stage.Name}: frames={stage.First}..{stage.Last} pixels={stage.Pixels}"));
            File.WriteAllLines(Path.Combine(directory, "samples.txt"), samples);
            Assert.That(spawn, Has.Length.EqualTo(1), directory);
            Assert.That(expiry, Has.Length.EqualTo(1), directory);
            Assert.That(stages[0].First, Is.InRange(spawn[0], spawn[0] + 4), directory);
            foreach (var stage in stages) Assert.That(stage.Pixels, Is.GreaterThan(20), $"{stage.Name}: {directory}");
            if (stages.Length == 3)
            {
                Assert.That(stages[1].First, Is.GreaterThan(stages[0].First), directory);
                Assert.That(stages[1].Last, Is.LessThan(stages[2].First), directory);
                if (targetLeaves)
                {
                    Assert.That(insideFrame, Is.GreaterThanOrEqualTo(spawn[0]), directory);
                    Assert.That(outsideFrame, Is.GreaterThan(insideFrame).And.LessThan(stages[2].First), directory);
                    Assert.That(damage, Is.Empty, directory);
                }
                else
                {
                    Assert.That(damage, Has.Length.EqualTo(1), directory);
                    Assert.That(stages[2].First, Is.InRange(damage[0] - 4, damage[0] + 4), directory);
                }
            }
            else
            {
                Assert.That(stages[0].Last, Is.LessThan(stages[1].First), directory);
                Assert.That(stages[1].Last, Is.GreaterThanOrEqualTo(expiry[0] - 4), directory);
            }
            Assert.That(returned, Is.GreaterThanOrEqualTo(expiry[0]), directory);
            Assert.That(inactiveLayersChecked, Is.EquivalentTo(inactiveLayers), directory);

            if (!checkCageContact) yield break;
            var stuns = trace.GetNodesByKind((int)MobaExecutionKind.BuffApply)
                .Where(node => node.Metadata?.ConfigId == 32040401).ToArray();
            Assert.That(stuns.Select(stun => stun.Metadata.TargetActorId),
                Is.EquivalentTo(walkers.Select(walker => (long)walker.ActorId)), directory);
            foreach (var walker in walkers)
            {
                var stun = stuns.Single(node => node.Metadata.TargetActorId == walker.ActorId);
                Assert.That(stun.CreatedFrame, Is.InRange(stages[1].First, expiry[0] - 1), directory);
                Assert.That(walker.Stunned, Is.InRange(stun.CreatedFrame, stun.CreatedFrame + 2), directory);
                Assert.That(walker.Released, Is.GreaterThan(walker.Stunned).And.LessThan(expiry[0]), directory);
            }
            Assert.That(TraceFrames(trace, MobaExecutionKind.AreaSpawn, 42040401), Has.Length.EqualTo(6), directory);
            Assert.That(TraceFrames(trace, MobaExecutionKind.AreaExpire, 42040401), Has.Length.EqualTo(6), directory);

            static bool HasCageStun(global::ActorEntity actor) => actor.hasBuffs && actor.buffs.Active != null &&
                actor.buffs.Active.Any(buff => buff != null && buff.BuffId == 32040401);
        }

        private sealed class AreaStageSample
        {
            public AreaStageSample(string name) => Name = name;
            public string Name { get; }
            public int First { get; private set; } = -1;
            public int Last { get; private set; } = -1;
            public int Pixels { get; private set; }

            public void Observe(Transform area, int frame, string directory, List<string> samples)
            {
                var branch = area.Find(Name);
                Assert.NotNull(branch, $"Missing {Name}; no placeholder asset is accepted. See {directory}.");
                if (!branch.gameObject.activeInHierarchy) return;
                if (First < 0) First = frame;
                Last = frame;
                if (Pixels > 20 || !branch.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled)) return;
                Pixels = System.Math.Max(Pixels, Capture(directory, Name, frame, samples,
                    previousBest: Pixels, isolatedBranch: branch));
            }
        }

        private static int[] TraceFrames(MobaTraceRegistry trace, MobaExecutionKind kind, int configId, int source = 0)
            => trace.GetNodesByKind((int)kind).Where(node => node.Metadata?.ConfigId == configId &&
                (source == 0 || node.Metadata.SourceActorId == source)).Select(node => node.CreatedFrame).OrderBy(frame => frame).ToArray();

        private static string CreatePreviewEvidenceDirectory(string caseId)
        {
            var directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../../local/Logs/moba-presentation-scenarios",
                System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"), caseId));
            Directory.CreateDirectory(directory);
            return directory;
        }

        private static bool TryGetPreviewContext(int lastFrame, out BattleContext context)
        {
            context = null;
            if (!GameEntry.IsInitialized || !GameEntry.Instance.TryGet(out context) || context.LocalActorId <= 0 ||
                Camera.main == null || context.Session == null || context.LastFrame == lastFrame) return false;
            Assert.IsNull(GameObject.Find("BattleHudCanvas"), "Pure preview must not open the battle HUD.");
            return true;
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieE_WithLivingTibbers_RendersTwoIndependentShields()
        {
            PrepareCapture("annie-e-tibbers");
            yield return new EnterPlayMode();
            yield return CaptureTibbersShields();
        }

        private static IEnumerator CaptureTibbersShields()
        {
            const string caseId = "annie-e-tibbers";
            const int shieldVfxId = 90033004;

            var directory = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../local/Logs/moba-presentation-scenarios",
                System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"), caseId));
            Directory.CreateDirectory(directory);
            var samples = new List<string>();
            var summons = new List<int>();
            var heroPixels = 0;
            var petPixels = 0;
            var lastFrame = -1;
            var petActorId = 0;
            var heroActorId = 0;
            var sawUnshieldedPet = false;
            MobaShieldService shields = null;
            yield return WaitForPlayback(caseId, () =>
            {
                if (Camera.main == null || !GameEntry.IsInitialized ||
                    !GameEntry.Instance.TryGet(out BattleContext context) || context.LastFrame == lastFrame ||
                    context.Session == null || !context.Session.TryGetWorld(out var world)) return;
                lastFrame = context.LastFrame;
                heroActorId = context.LocalActorId;
                if (!world.Services.Resolve<MobaSummonService>().TryGetSummons(heroActorId, summons, 30030502)) return;
                Assert.AreEqual(1, summons.Count);
                petActorId = summons[0];
                shields ??= world.Services.Resolve<MobaShieldService>();
                var heroShielded = shields.GetPresentationSnapshot(heroActorId).HasShield;
                sawUnshieldedPet |= !heroShielded && !shields.GetPresentationSnapshot(petActorId).HasShield;
                if (!heroShielded) return;
                Assert.IsTrue(shields.GetPresentationSnapshot(petActorId).HasShield);

                var active = Object.FindObjectsOfType<BattleVfxPoolableTag>()
                    .Where(tag => tag.VfxId == shieldVfxId && tag.gameObject.activeInHierarchy).ToArray();
                Assert.LessOrEqual(active.Length, 2);
                if (active.Length != 2) return;

                var registry = world.Services.Resolve<MobaActorRegistry>();
                Assert.IsTrue(registry.TryGet(petActorId, out var pet));
                var position = pet.transform.Value.Position;
                var petVisualPosition = new Vector3(position.X, position.Y, position.Z);
                var ordered = active.OrderBy(tag => (tag.transform.position - petVisualPosition).sqrMagnitude).ToArray();
                Assert.Less(Vector3.Distance(ordered[0].transform.position, petVisualPosition), 2f);
                heroPixels = System.Math.Max(heroPixels, Capture(directory, "hero-shield", lastFrame,
                    samples, new[] { ordered[1] }, previousBest: heroPixels));
                petPixels = System.Math.Max(petPixels, Capture(directory, "tibbers-shield", lastFrame,
                    samples, new[] { ordered[0] }, previousBest: petPixels));
            });

            File.WriteAllLines(Path.Combine(directory, "samples.txt"), samples);
            Assert.IsTrue(sawUnshieldedPet, "Expected to observe the summon before casting E.");
            Assert.Greater(heroPixels, 20, $"No hero shield pixels. See {directory}.");
            Assert.Greater(petPixels, 20, $"No Tibbers shield pixels. See {directory}.");
            Assert.IsFalse(shields.GetPresentationSnapshot(heroActorId).HasShield);
            Assert.IsFalse(shields.GetPresentationSnapshot(petActorId).HasShield);
            Assert.IsFalse(Object.FindObjectsOfType<BattleVfxPoolableTag>()
                .Any(tag => tag.VfxId == shieldVfxId && tag.gameObject.activeInHierarchy));
            Debug.Log($"[SkillScenarioCapture] {caseId}: {directory}; hero={heroPixels} px; Tibbers={petPixels} px");
        }

        /// <summary>
        /// 使用本地战斗的移动管线穿墙，分别验证墙体和减益的生命周期。
        /// </summary>
        [UnityTest]
        public IEnumerator KarthusW_FromScenario_AllowsCrossingAndKeepsDebuffAfterWallExpires()
        {
            Prepare("karthus-w");
            yield return new EnterPlayMode();
            yield return VerifyWallCrossing();
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator KarthusW_RankOne_RendersWallAndOnlyDebuffsTheInsideTarget()
        {
            const string caseId = "karthus-w-rank-one-edge";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureKarthusWallEdge(caseId, 1, 8f);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator KarthusW_RankFive_RendersLongerWallAndDebuffsBothTargets()
        {
            const string caseId = "karthus-w-rank-five-edge";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureKarthusWallEdge(caseId, 5, 12f);
        }

        private static IEnumerator CaptureKarthusWallEdge(string caseId, int rank, float expectedLength)
        {
            const int wallTemplate = 42060301;
            var wallDebuff = 30060390 + rank;
            var panels = new PreviewEffectSample("cast-panels", "Karthus_Project_W_Cast", 90036019);
            var flare = new PreviewEffectSample("w-weapon-flare", "Karthus_Project_W_WeaponFlare", 90036021);
            var wall = new PreviewEffectSample("wall", "W_Area", 90036015, minimumAgeFrames: 18);
            var playback = new AttachedEffectPlayback(caseId, 0);
            var inside = 0;
            var outside = 0;
            var contacts = new Dictionary<int, int>();
            var measuredLength = 0f;
            var matchedFlareSocket = false;
            yield return playback.ObserveWithContext(context =>
            {
                matchedFlareSocket |= CheckKarthusFlareSocket(flare, KarthusWFlareSocket, playback.Directory);
                if (!context.Session.TryGetWorld(out var world)) return;
                var registry = world.Services.Resolve<MobaActorRegistry>();
                if (inside == 0 || outside == 0)
                {
                    var actors = world.Services.Resolve<MobaPlayerActorMapService>();
                    actors.TryGetActorId(new PlayerId("preview_inside"), out inside);
                    actors.TryGetActorId(new PlayerId("preview_rank_five_only"), out outside);
                }
                RecordContact(inside);
                RecordContact(outside);

                void RecordContact(int actorId)
                {
                    if (actorId > 0 && !contacts.ContainsKey(actorId) && registry.TryGet(actorId, out var target) &&
                        target.hasBuffs && target.buffs.Active != null &&
                        target.buffs.Active.Any(buff => buff != null && buff.BuffId == wallDebuff))
                        contacts.Add(actorId, context.LastFrame);
                }

                if (measuredLength > 0f) return;
                var visual = Object.FindObjectsOfType<Transform>().FirstOrDefault(wall.Matches);
                if (visual == null) return;
                var endPillars = visual.GetComponentsInChildren<Transform>(true)
                    .Where(node => node.name == "pCylinder8").ToArray();
                Assert.That(endPillars.Length, Is.EqualTo(2), playback.Directory);
                var endOffsets = endPillars.Select(node => node.position.x - visual.position.x).OrderBy(value => value).ToArray();
                Assert.That(endOffsets[0], Is.EqualTo(-expectedLength / 2f).Within(.03f), playback.Directory);
                Assert.That(endOffsets[1], Is.EqualTo(expectedLength / 2f).Within(.03f), playback.Directory);
                Assert.That(visual.lossyScale.x, Is.EqualTo(6f).Within(.01f), playback.Directory);
                Assert.That(visual.lossyScale.y, Is.EqualTo(6f).Within(.01f), playback.Directory);
                measuredLength = endOffsets[1] - endOffsets[0];
            }, panels, flare, wall);

            var spawn = playback.FindFrame(MobaExecutionKind.AreaSpawn, wallTemplate);
            var expire = playback.FindFrame(MobaExecutionKind.AreaExpire, wallTemplate);
            Assert.That(inside, Is.Positive, playback.Directory);
            Assert.That(outside, Is.Positive.And.Not.EqualTo(inside), playback.Directory);
            Assert.That(measuredLength, Is.EqualTo(expectedLength).Within(.05f), playback.Directory);
            Assert.That(contacts.Keys, Is.EquivalentTo(rank == 1
                ? new[] { inside } : new[] { inside, outside }), playback.Directory);
            Assert.That(contacts.Values, Is.All.InRange(spawn, expire - 1), playback.Directory);
            Assert.That(expire - spawn, Is.EqualTo(150).Within(1), playback.Directory);
            Assert.That(playback.CastingClips.Any(clip => clip.Contains("SpellW")), Is.True, playback.Directory);
            var cast = playback.FindFrame(MobaExecutionKind.SkillCast, 30060301);
            Assert.That(cast, Is.GreaterThanOrEqualTo(0), playback.Directory);
            AssertKarthusFlare(flare, matchedFlareSocket, cast, spawn, playback.Directory);
            panels.AssertPlayed(playback.Directory);
            Assert.That(panels.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(panels.FirstFrame, Is.InRange(cast + 1, spawn - 1), playback.Directory);
            Assert.That(panels.LastFrame, Is.LessThan(expire - 100), playback.Directory);
            Assert.That(DistanceOnGround(panels.StartPosition, new Vector3(7f, 0f, -4f)), Is.LessThan(.15f), playback.Directory);
            wall.AssertPlayed(playback.Directory);
            Assert.That(wall.FirstFrame, Is.InRange(spawn, spawn + 4), playback.Directory);
            Assert.That(wall.LastFrame, Is.InRange(expire - 4, expire + 4), playback.Directory);
            Assert.That(DistanceOnGround(wall.StartPosition, new Vector3(7f, 0f, 1f)), Is.LessThan(.15f), playback.Directory);
        }

        private static IEnumerator VerifyWallCrossing()
        {
            const int wallTemplate = 42060301;
            const int wallDebuff = 30060391;
            const int wallVfxId = 90036015;
            const float wallZ = -6f;
            ActorEntity enemy = null;
            ActorEntity ally = null;
            MobaTraceRegistry trace = null;
            var baseSpeed = 0f;
            var baseMagicDefense = 0f;
            var allySpeed = 0f;
            var allyDefense = 0f;
            var slowedSpeed = 0f;
            var phase = 0;
            var sawWallVfx = false;
            var debuffOutlivedWall = false;
            yield return WaitForPlayback("karthus-w", () =>
            {
                if (!GameEntry.IsInitialized || !GameEntry.Instance.TryGet(out BattleContext context) ||
                    !context.CanSubmitGameplayInput || context.Session == null || !context.Session.TryGetWorld(out var world)) return;
                trace ??= world.Services.Resolve<MobaTraceRegistry>();
                var wall = trace.GetNodesByKind((int)MobaExecutionKind.AreaSpawn)
                    .FirstOrDefault(node => node.Metadata?.ConfigId == wallTemplate);
                if (!wall.IsValid) return;
                sawWallVfx |= IsWallVfxActive();
                if (enemy == null)
                {
                    var map = world.Services.Resolve<MobaPlayerActorMapService>();
                    var registry = world.Services.Resolve<MobaActorRegistry>();
                    Assert.IsTrue(map.TryGetActorId(new PlayerId("preview_target"), out var enemyId) && registry.TryGet(enemyId, out enemy));
                    Assert.IsTrue(map.TryGetActorId(new PlayerId("preview_ally"), out var allyId) && registry.TryGet(allyId, out ally));
                    baseSpeed = new MobaAttrs(enemy).MoveSpeed;
                    baseMagicDefense = new MobaAttrs(enemy).MagicDefense;
                    allySpeed = new MobaAttrs(ally).MoveSpeed;
                    allyDefense = new MobaAttrs(ally).MagicDefense;
                    Assert.Greater(baseMagicDefense, 0f);
                    Assert.IsFalse(HasDebuff(enemy));
                }

                if (phase == 0 && context.LastFrame >= wall.CreatedFrame + 60)
                {
                    enemy.ReplaceMoveInput(0f, 1f);
                    ally.ReplaceMoveInput(0f, 1f);
                    phase = 1;
                }
                else if (phase == 1 && enemy.transform.Value.Position.Z > wallZ + 0.8f)
                {
                    Assert.Greater(ally.transform.Value.Position.Z, wallZ + 0.8f);
                    Assert.IsTrue(HasDebuff(enemy));
                    Assert.IsFalse(HasDebuff(ally));
                    Assert.AreEqual(allySpeed, new MobaAttrs(ally).MoveSpeed, .01f);
                    Assert.AreEqual(allyDefense, new MobaAttrs(ally).MagicDefense, .01f);
                    slowedSpeed = new MobaAttrs(enemy).MoveSpeed;
                    Assert.Less(slowedSpeed, baseSpeed);
                    Assert.AreEqual(baseMagicDefense * .75f, new MobaAttrs(enemy).MagicDefense, .01f);
                    enemy.ReplaceMoveInput(0f, -1f);
                    ally.ReplaceMoveInput(0f, 0f);
                    phase = 2;
                }
                else if (phase == 2 && enemy.transform.Value.Position.Z < wallZ - 0.8f)
                {
                    enemy.ReplaceMoveInput(0f, 0f);
                    Assert.IsTrue(HasDebuff(enemy));
                    phase = 3;
                }

                if (!debuffOutlivedWall && trace.GetNodesByKind((int)MobaExecutionKind.AreaExpire)
                        .Any(node => node.Metadata?.ConfigId == wallTemplate))
                {
                    Assert.IsTrue(HasDebuff(enemy), "The wall expires before this late contact's debuff.");
                    Assert.AreEqual(baseMagicDefense * .75f, new MobaAttrs(enemy).MagicDefense, .01f);
                    Assert.Greater(new MobaAttrs(enemy).MoveSpeed, slowedSpeed, "The slow must decay while active.");
                    Assert.Less(new MobaAttrs(enemy).MoveSpeed, baseSpeed);
                    debuffOutlivedWall = true;
                }
            });

            Assert.AreEqual(3, phase, "The enemy must walk across the wall and back without being blocked.");
            Assert.IsTrue(sawWallVfx);
            Assert.IsFalse(IsWallVfxActive());
            Assert.IsTrue(debuffOutlivedWall);
            Assert.AreEqual(1, trace.GetNodesByKind((int)MobaExecutionKind.BuffApply)
                .Count(node => node.Metadata?.ConfigId == wallDebuff));
            Assert.IsFalse(HasDebuff(enemy));
            Assert.AreEqual(baseSpeed, new MobaAttrs(enemy).MoveSpeed, .01f);
            Assert.AreEqual(baseMagicDefense, new MobaAttrs(enemy).MagicDefense, .01f);

            static bool HasDebuff(ActorEntity actor) => actor.hasBuffs && actor.buffs.Active != null &&
                actor.buffs.Active.Any(buff => buff != null && buff.BuffId == wallDebuff);
            static bool IsWallVfxActive() => Object.FindObjectsOfType<BattleVfxPoolableTag>()
                .Any(tag => tag.VfxId == wallVfxId && tag.gameObject.activeInHierarchy);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator LuxR_FromScenario_CapturesPresentation()
        {
            PrepareCapture("lux-r");
            yield return new EnterPlayMode();
            yield return CapturePlayback("lux-r", 30070501, 42070501, 90037015, 0, 5, 15, 24, 29, 30, 31, 33, 38, 45, 60, 75, 90);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator LuxR_MarkRefresh_RendersBeamAndOnlyConsumesTheExistingMark()
        {
            const string caseId = "lux-r-mark-refresh";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureLuxRMarkRefresh(caseId);
        }

        private static IEnumerator CaptureLuxRMarkRefresh(string caseId)
        {
            const int markId = 30070090, markImpactId = 90037007, markVfxId = 90037008;
            const int qSkill = 30070201, rSkill = 30070501, passiveSkill = 30070000;
            var origin = new Vector3(7f, 0f, -4f);
            var markedPosition = new Vector3(6.3f, 0f, -.5f);
            var unmarkedPosition = new Vector3(7.6f, 0f, 3.5f);
            var oldMarkView = new PreviewEffectSample("marked-target", "Passive_Mark", markVfxId,
                filter: node => DistanceOnGround(node.position, markedPosition) < .5f);
            var newMarkView = new PreviewEffectSample("newly-marked-target", "Passive_Mark", markVfxId,
                filter: node => DistanceOnGround(node.position, unmarkedPosition) < .5f);
            var burst = new PreviewEffectSample("mark-burst", "Passive_Hit", markImpactId);
            var beam = new PreviewEffectSample("beam", "R_Channel", 90037014, minimumAgeFrames: 30);
            var markedHit = new PreviewEffectSample("marked-hit", "R_Hit", 90037015,
                filter: node => DistanceOnGround(node.position, markedPosition) < .5f);
            var unmarkedHit = new PreviewEffectSample("unmarked-hit", "R_Hit", 90037015,
                filter: node => DistanceOnGround(node.position, unmarkedPosition) < .5f);
            var playback = new AttachedEffectPlayback(caseId, 0);
            MobaSourceBuffToken oldMark = default, refreshedMark = default, newMark = default;
            yield return playback.ObserveWithContext(context =>
            {
                var qHits = playback.FindTargets(MobaExecutionKind.DamageApply, qSkill);
                if (qHits.Count != 1 || !context.Session.TryGetWorld(out var world)) return;
                var buffs = world.Services.Resolve<MobaBuffService>();
                var marked = (int)qHits[0].Target;
                var rHits = playback.FindTargets(MobaExecutionKind.DamageApply, rSkill);
                if (rHits.Count == 0)
                    buffs.TryReadSourceBuff(marked, markId, context.LocalActorId, out oldMark);
                else if (rHits.Count == 2 && rHits.Count(hit => hit.Target != marked) == 1)
                {
                    var unmarked = (int)rHits.Single(hit => hit.Target != marked).Target;
                    buffs.TryReadSourceBuff(marked, markId, context.LocalActorId, out refreshedMark);
                    buffs.TryReadSourceBuff(unmarked, markId, context.LocalActorId, out newMark);
                }
            }, oldMarkView, newMarkView, burst, beam, markedHit, unmarkedHit);

            var impactFrame = playback.FindFrame(MobaExecutionKind.DamageApply, rSkill);
            var hits = playback.FindTargets(MobaExecutionKind.DamageApply, rSkill);
            var bursts = playback.FindTargets(MobaExecutionKind.DamageApply, passiveSkill);
            Assert.That(hits.Select(hit => hit.Frame), Is.EqualTo(new[] { impactFrame, impactFrame }), playback.Directory);
            Assert.That(oldMark.RuntimeContextId, Is.Positive, playback.Directory);
            Assert.That(refreshedMark.RuntimeContextId, Is.Positive.And.Not.EqualTo(oldMark.RuntimeContextId), playback.Directory);
            Assert.That(newMark.RuntimeContextId, Is.Positive, playback.Directory);
            Assert.That(bursts, Is.EqualTo(new[] { (impactFrame, (long)oldMark.TargetActorId) }), playback.Directory);
            Assert.That(hits.Select(hit => hit.Target), Is.EquivalentTo(new[] { (long)oldMark.TargetActorId, newMark.TargetActorId }), playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain("Lux_Model_SpellR"), playback.Directory);
            oldMarkView.AssertVisible(playback.Directory);
            newMarkView.AssertVisible(playback.Directory);
            beam.AssertPlayed(playback.Directory);
            markedHit.AssertPlayed(playback.Directory);
            unmarkedHit.AssertPlayed(playback.Directory);
            burst.AssertPlayed(playback.Directory);
            Assert.That(burst.ObservedInstances, Is.EqualTo(1), playback.Directory);
            Assert.That(oldMarkView.FirstFrame, Is.LessThan(impactFrame), playback.Directory);
            Assert.That(oldMarkView.LastFrame, Is.GreaterThan(impactFrame), playback.Directory);
            Assert.That(newMarkView.FirstFrame, Is.InRange(impactFrame, impactFrame + 4), playback.Directory);
            Assert.That(burst.FirstFrame, Is.InRange(impactFrame, impactFrame + 4), playback.Directory);
            Assert.That(DistanceOnGround(burst.StartPosition, markedPosition), Is.LessThan(.5f), playback.Directory);
            Assert.That(markedHit.FirstFrame, Is.InRange(impactFrame, impactFrame + 4), playback.Directory);
            Assert.That(unmarkedHit.FirstFrame, Is.InRange(impactFrame, impactFrame + 4), playback.Directory);
            Assert.That(beam.FirstFrame, Is.LessThan(impactFrame), playback.Directory);
            Assert.That(beam.SampleFrame, Is.InRange(impactFrame - 2, impactFrame + 15), playback.Directory);
            Assert.That(DistanceOnGround(beam.StartPosition, origin), Is.LessThan(.15f), playback.Directory);
            Assert.That(Vector3.Dot(beam.StartForward, Vector3.forward), Is.GreaterThan(.99f), playback.Directory);
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            SessionState.EraseBool(MobaBattleScenarioPlayback.PendingTraceDiagnosticsKey);
            Time.captureDeltaTime = 0f;
            if (Application.isPlaying) yield return new ExitPlayMode();
        }

        private static void AssertLocalDebugPanelVisibility(bool expected)
        {
            var entry = GameEntry.Instance;
            var bridge = entry.GetComponent<GameEntryRuntimeGuiBridge>();
            Assert.IsNotNull(bridge);
            var previousDebugEnabled = entry.DebugEnabled;
            try
            {
                entry.DebugEnabled = true;
                Assert.AreEqual(expected, bridge.ShouldDrawLocalDebugShortcuts(),
                    "The preview profile must hide the local hero replacement panel even with debugging enabled.");
            }
            finally
            {
                entry.DebugEnabled = previousDebugEnabled;
            }
        }

        private static void Prepare(string caseId, bool previewOnly = false)
        {
            Assert.IsTrue(MobaBattleScenarioPreview.PreparePreview(GetSkillScenarioFile(caseId), previewOnly));
        }

        private static string GetSkillScenarioFile(string caseId) =>
            BattleScenarioFiles.FindCase(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), caseId);

        private static void PrepareCapture(string caseId, bool previewOnly = false)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Presentation evidence requires Unity with a graphics device.");
            Prepare(caseId, previewOnly);
            SessionState.SetBool(MobaBattleScenarioPlayback.PendingTraceDiagnosticsKey, true);
        }

        private static IEnumerator CaptureGragasDash(string caseId, bool expectHit)
        {
            var dash = new PreviewEffectSample("dash", "E_Dash", 90035003);
            var impact = new PreviewEffectSample("impact", "Gragas_StarGuardian_E_Impact", 90035004);
            var result = new AttachedEffectPlayback(caseId, impact.AssetId);
            var impactLayersChecked = false;
            yield return result.ObserveWithContext(_ =>
            {
                if (impactLayersChecked) return;
                var instance = Object.FindObjectsOfType<Transform>().FirstOrDefault(impact.Matches);
                if (instance == null) return;

                var branch = instance.Find("FX_E_Impact");
                Assert.That(branch, Is.Not.Null, result.Directory);
                Assert.That(branch.gameObject.activeInHierarchy, Is.True, result.Directory);
                var inactiveLayers = branch.GetComponentsInChildren<Transform>(true)
                    .Where(node => !node.gameObject.activeSelf).Select(node => node.name);
                Assert.That(inactiveLayers, Is.EquivalentTo(new[]
                {
                    "PS_Impact_BeerDrops", "PS_Impact_SwirlsGrow", "PS_Impact_BeerGroundParticle",
                    "PS_Impact_BubblesSmall", "PS_Impact_BubblesBig", "PS_Impact_Shadow",
                }), result.Directory);
                impactLayersChecked = true;
            }, dash, impact);
            dash.AssertPlayed(result.Directory);
            Assert.That(dash.Moved, Is.True, "Dash effect did not move with the caster.");
            Assert.That(result.CastingClips, Does.Contain("Gragas_Model_SpellE"));
            Assert.That(result.RequestFrames, Has.Count.EqualTo(expectHit ? 1 : 0), result.Directory);
            Assert.That(impactLayersChecked, Is.EqualTo(expectHit), result.Directory);
            var hit = result.FindFrame(MobaExecutionKind.DamageApply, 30050401);
            if (expectHit)
            {
                impact.AssertPlayed(result.Directory);
                Assert.That(hit, Is.GreaterThanOrEqualTo(dash.FirstFrame));
                Assert.That(impact.FirstFrame, Is.GreaterThanOrEqualTo(hit));
            }
            else
            {
                Assert.That(hit, Is.EqualTo(-1));
                Assert.That(impact.FirstFrame, Is.EqualTo(-1));
            }
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator KarthusQ_FromScenario_RendersDelayedIsolatedBlast()
        {
            const string caseId = "karthus-q";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureKarthusQ(caseId, 1);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator KarthusQ_FromScenario_RendersOneBlastForTwoTargets()
        {
            const string caseId = "karthus-q-two-targets";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureKarthusQ(caseId, 2);
        }

        private const string KarthusQFlareSocket = "Root/Spine1/Spine2/Spine3/R_Clavicle/R_Shoulder/R_Elbow/R_Hand";
        private const string KarthusWFlareSocket = "Root/Spine1/Spine2/Spine3/L_Clavicle/L_Shoulder/L_Elbow/L_Hand/Weapon/Buffbone_Glb_Weapon_1";

        private static bool CheckKarthusFlareSocket(PreviewEffectSample sample, string socketPath, string directory)
        {
            var instance = Object.FindObjectsOfType<Transform>().FirstOrDefault(sample.Matches);
            if (instance == null) return false;
            var animator = instance.GetComponentInParent<Animator>();
            Assert.That(animator, Is.Not.Null, directory);
            var socket = animator.transform.Find(socketPath);
            Assert.That(socket, Is.Not.Null, directory);
            Assert.That(instance.parent, Is.EqualTo(socket), directory);
            return true;
        }

        private static void AssertKarthusFlare(PreviewEffectSample flare, bool matchedSocket, int cast, int release, string directory)
        {
            flare.AssertPlayed(directory);
            Assert.That(matchedSocket, Is.True, directory);
            Assert.That(flare.ObservedInstances, Is.EqualTo(1), directory);
            Assert.That(cast, Is.GreaterThanOrEqualTo(0), directory);
            Assert.That(flare.FirstFrame, Is.InRange(cast, release - 1), directory);
        }

        private static IEnumerator CaptureKarthusQ(string caseId, int targets)
        {
            var warning = new PreviewEffectSample("q-warning", "Q_Warning", 90036006);
            var explosion = new PreviewEffectSample("q-explosion", "Q_Explosion", 90036008,
                assertInstance: instance => AssertSourceLayers(instance, "Fx_Q_Explosion",
                    "Fx_Q_Explosion/PS_Sphere_BB", "Fx_Q_Explosion/PS_Shape_Ground"));
            var flare = new PreviewEffectSample("q-hand-flare", "Karthus_Project_Q_HandFlare", 90036020);
            var playback = new AttachedEffectPlayback(caseId, 0);
            var matchedFlareSocket = false;
            yield return playback.ObserveWithContext(_ =>
                matchedFlareSocket |= CheckKarthusFlareSocket(flare, KarthusQFlareSocket, playback.Directory),
                flare, warning, explosion);
            warning.AssertPlayed(playback.Directory);
            explosion.AssertPlayed(playback.Directory);
            AssertKarthusFlare(flare, matchedFlareSocket,
                playback.FindFrame(MobaExecutionKind.SkillCast, 30060201), warning.FirstFrame, playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain("Karthus_Model_SpellQ"), playback.Directory);
            Assert.That(explosion.FirstFrame, Is.GreaterThan(warning.FirstFrame), playback.Directory);
            Assert.That(Vector2.Distance(new Vector2(warning.StartPosition.x, warning.StartPosition.z),
                new Vector2(explosion.StartPosition.x, explosion.StartPosition.z)), Is.LessThan(.15f), playback.Directory);
            var blast = playback.FindFrame(MobaExecutionKind.AreaSpawn, 42060202);
            var hits = playback.FindTargets(MobaExecutionKind.DamageApply, 30060201);
            Assert.That(blast, Is.GreaterThan(playback.FindFrame(MobaExecutionKind.AreaSpawn, 42060201)), playback.Directory);
            Assert.That(hits.Select(hit => hit.Target).Distinct().Count(), Is.EqualTo(targets), playback.Directory);
            Assert.That(hits.Select(hit => hit.Frame), Is.EqualTo(Enumerable.Repeat(blast, targets)), playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator KarthusPassive_FromScenario_RendersSpiritUntilRespawnAndAllowsDeathQ()
        {
            const string caseId = "karthus-passive-respawn";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureKarthusPassive(caseId);
        }

        private static IEnumerator CaptureKarthusPassive(string caseId)
        {
            var spirit = new PreviewEffectSample("spirit", "Karthus_Project_Death", 90036003);
            var lateSpirit = new PreviewEffectSample("spirit-after-q", "Karthus_Project_Death", 90036003, minimumAgeFrames: 75);
            var aura = new PreviewEffectSample("death-e-aura", "E_Aura", 90036005);
            var flare = new PreviewEffectSample("death-q-hand-flare", "Karthus_Project_Q_HandFlare", 90036020);
            var warning = new PreviewEffectSample("death-q-warning", "Q_Warning", 90036006);
            var explosion = new PreviewEffectSample("death-q-impact", "Q_Explosion", 90036008);
            var playback = new AttachedEffectPlayback(caseId, 0);
            var deadFrame = -1;
            var respawnFrame = -1;
            var matchedFlareSocket = false;
            yield return playback.ObserveWithContext(context =>
            {
                matchedFlareSocket |= CheckKarthusFlareSocket(flare, KarthusQFlareSocket, playback.Directory);
                if (!context.Session.TryGetWorld(out var world)) return;
                var rules = world.Services.Resolve<MobaCombatRulesService>();
                if (!rules.TryGetActor(context.LocalActorId, out var actor)) return;
                if (!rules.IsAlive(actor))
                {
                    if (deadFrame < 0) deadFrame = context.LastFrame;
                    Assert.IsFalse(rules.CanAttack(context.LocalActorId));
                    Assert.IsFalse(rules.CanMove(context.LocalActorId));
                }
                else if (deadFrame >= 0 && respawnFrame < 0)
                {
                    respawnFrame = context.LastFrame;
                }
            }, spirit, lateSpirit, aura, flare, warning, explosion);

            var deathCast = playback.FindFrame(MobaExecutionKind.SkillCast, 30060602);
            var damage = playback.FindFrame(MobaExecutionKind.DamageApply, 30060201);
            Assert.That(deadFrame, Is.GreaterThanOrEqualTo(0), playback.Directory);
            Assert.That(spirit.FirstFrame, Is.InRange(deadFrame, deadFrame + 4), playback.Directory);
            Assert.That(deathCast, Is.GreaterThan(spirit.FirstFrame), playback.Directory);
            AssertKarthusFlare(flare, matchedFlareSocket, deathCast, warning.FirstFrame, playback.Directory);
            Assert.That(warning.FirstFrame, Is.GreaterThanOrEqualTo(deathCast), playback.Directory);
            Assert.That(damage, Is.GreaterThan(warning.FirstFrame), playback.Directory);
            Assert.That(explosion.FirstFrame, Is.InRange(damage, damage + 4), playback.Directory);
            Assert.That(respawnFrame, Is.GreaterThan(damage), playback.Directory);
            Assert.That(spirit.LastFrame, Is.InRange(respawnFrame - 4, respawnFrame + 4), playback.Directory);
            Assert.That(spirit.Moved, Is.False, spirit.Summary);
            Assert.That(aura.LastFrame, Is.InRange(respawnFrame - 4, respawnFrame + 4), playback.Directory);
            Assert.That(aura.Moved, Is.False, aura.Summary);
            Assert.That(playback.FindFrame(MobaExecutionKind.SkillCast, 30060101), Is.EqualTo(-1), playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain("Karthus_Model_SpellQ"), playback.Directory);
            foreach (var effect in new[] { spirit, lateSpirit, aura, warning, explosion }) effect.AssertPlayed(playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator KarthusE_FromScenario_RendersStartFollowAndStop()
        {
            const string caseId = "karthus-e";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            var start = new PreviewEffectSample("e-start", "E_Activation", 90036017);
            var aura = new PreviewEffectSample("e-aura", "E_Aura", 90036005);
            var stop = new PreviewEffectSample("e-stop", "E_Deactivation", 90036018);
            var playback = new AttachedEffectPlayback(caseId, 0);
            yield return playback.Observe(start, aura, stop);
            start.AssertPlayed(playback.Directory);
            aura.AssertPlayed(playback.Directory);
            stop.AssertPlayed(playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain("Karthus_Model_SpellE"), playback.Directory);
            Assert.That(aura.Moved, Is.True, playback.Directory);
            Assert.That(start.StartPosition.z, Is.LessThan(-2f), playback.Directory);
            Assert.That(stop.StartPosition.z, Is.GreaterThan(2f), playback.Directory);
            Assert.That(stop.FirstFrame, Is.GreaterThan(start.FirstFrame), playback.Directory);
            Assert.That(aura.LastFrame, Is.InRange(stop.FirstFrame - 3, stop.FirstFrame), playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator KarthusE_ManaDepleted_RendersDeactivationAndReleasesAura()
        {
            const string caseId = "karthus-e-mana-depleted";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            var start = new PreviewEffectSample("e-start", "E_Activation", 90036017);
            var aura = new PreviewEffectSample("e-aura", "E_Aura", 90036005);
            var stop = new PreviewEffectSample("e-stop", "E_Deactivation", 90036018);
            var playback = new AttachedEffectPlayback(caseId, 0);
            yield return playback.Observe(start, aura, stop);

            foreach (var effect in new[] { start, aura, stop }) effect.AssertPlayed(playback.Directory);
            var damage = playback.FindFrame(MobaExecutionKind.DamageApply, 30060401);
            Assert.That(playback.CastingClips, Does.Contain("Karthus_Model_SpellE"), playback.Directory);
            Assert.That(damage, Is.GreaterThanOrEqualTo(aura.FirstFrame), playback.Directory);
            Assert.That(stop.FirstFrame, Is.GreaterThan(damage), playback.Directory);
            Assert.That(aura.LastFrame, Is.InRange(stop.FirstFrame - 3, stop.FirstFrame), playback.Directory);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnniePassive_FromScenario_RendersAndConsumesOneReadyEffect()
        {
            const string caseId = "annie-passive-pyromania";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureAnniePassive(caseId);
        }

        private static IEnumerator CaptureAnniePassive(string caseId)
        {
            const int assetId = 90033019;
            var playback = new AttachedEffectPlayback(caseId, 0);
            var ready = new PreviewEffectSample("passive-ready", "Void_Annie_Passive_Ready", assetId, minimumAgeFrames: 10);
            var readyFrame = -1;
            var consumedFrame = -1;
            var sawThreeStacks = false;
            yield return playback.ObserveWithContext(context =>
            {
                if (!context.Session.TryGetWorld(out var world)) return;
                var snapshots = world.Services.Resolve<MobaPresentationCueSnapshotService>();
                var key = $"gameplay-counter:{context.LocalActorId}:30030002";
                var active = snapshots.TryGetActiveCue(key + ":ready", out var cue);
                if (snapshots.TryGetActiveCue(key, out var counter) && counter.Entry.StackCount == 3)
                {
                    sawThreeStacks = true;
                    Assert.That(active, Is.False);
                    Assert.That(ready.FirstFrame, Is.Negative);
                }
                if (active && readyFrame < 0)
                {
                    readyFrame = context.LastFrame;
                    Assert.That(counter.Entry.StackCount, Is.EqualTo(4));
                    Assert.That(cue.Entry.TargetActorId, Is.EqualTo(context.LocalActorId));
                    AssertReadyBaselines(snapshots, context.LastFrame, assetId, expectedCount: 1);
                }
                if (!active && readyFrame >= 0 && consumedFrame < 0)
                {
                    consumedFrame = context.LastFrame;
                    AssertReadyBaselines(snapshots, context.LastFrame, assetId, expectedCount: 0);
                }
            }, ready);

            Assert.That(sawThreeStacks, Is.True, playback.Directory);
            var hits = playback.FindTargets(MobaExecutionKind.DamageApply, 30030301);
            Assert.That(hits.Select(hit => hit.Target).Distinct().Count(), Is.EqualTo(2), playback.Directory);
            Assert.That(playback.FindTargets(MobaExecutionKind.BuffApply, 30030211), Is.EquivalentTo(hits), playback.Directory);
            Assert.That(consumedFrame, Is.InRange(hits[0].Frame, hits[0].Frame + 4), playback.Directory);
            ready.AssertPlayed(playback.Directory);
            Assert.That(ready.FirstFrame, Is.InRange(readyFrame, readyFrame + 6), playback.Directory);
            Assert.That(ready.LastFrame - ready.FirstFrame, Is.GreaterThan(90), playback.Directory);
            Assert.That(ready.Moved, Is.True, playback.Directory);
        }

        private static void AssertReadyBaselines(MobaPresentationCueSnapshotService snapshots, int frame, int assetId, int expectedCount)
        {
            Assert.That(snapshots.TryCaptureStateSyncBaseline(new FrameIndex(frame), out var stateBaseline), Is.True);
            Assert.That(snapshots.TryGetActiveBaseline(out var frameBaseline), Is.True);
            Assert.That(MobaPresentationCueSnapshotCodec.Deserialize(stateBaseline.Payload).Count(cue => cue.VfxId == assetId),
                Is.EqualTo(expectedCount));
            Assert.That(MobaPresentationCueSnapshotCodec.Deserialize(frameBaseline.Payload).Count(cue => cue.VfxId == assetId),
                Is.EqualTo(expectedCount));
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieW_FromScenario_RendersDirectionalConeWithoutStuns()
        {
            const string caseId = "annie-w";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureAnnieW(caseId, false);
        }

        [UnityTest, Category("SkillPresentationCapture")]
        public IEnumerator AnnieW_PrimedScenario_RendersDirectionalConeAndStunsBothTargets()
        {
            const string caseId = "annie-w-primed";
            PrepareCapture(caseId, previewOnly: true);
            yield return new EnterPlayMode();
            yield return CaptureAnnieW(caseId, true);
        }

        private static IEnumerator CaptureAnnieW(string caseId, bool primed)
        {
            var cone = new PreviewEffectSample("w-cone", "Void_Annie_W_Area", 90033002,
                filter: node => Vector3.Dot(node.forward, Vector3.forward) > .9f);
            var playback = new AttachedEffectPlayback(caseId, 0);
            var smokeChecked = false;
            yield return playback.ObserveWithContext(_ =>
            {
                if (!smokeChecked) smokeChecked = ObserveInactivePreviewLayer(cone, "W_Area/PS_AAFlame/PS_SmokeLeftOvers", playback.Directory);
            }, cone);
            Assert.That(smokeChecked, Is.True, playback.Directory);
            cone.AssertPlayed(playback.Directory);
            Assert.That(playback.CastingClips, Does.Contain("Void_Annie_Model_SpellW"), playback.Directory);
            var hits = playback.FindTargets(MobaExecutionKind.DamageApply, 30030301);
            var stuns = playback.FindTargets(MobaExecutionKind.BuffApply, 30030211);
            Assert.That(hits.Count, Is.EqualTo(2), playback.Directory);
            Assert.That(hits.Select(hit => hit.Target).Distinct().Count(), Is.EqualTo(2), playback.Directory);
            if (primed) CollectionAssert.AreEquivalent(hits.Select(hit => hit.Target), stuns.Select(stun => stun.Target), playback.Directory);
            else Assert.That(stuns, Is.Empty, playback.Directory);
        }

        private static bool ObserveInactivePreviewLayer(PreviewEffectSample sample, string path, string directory)
        {
            var instance = Object.FindObjectsOfType<Transform>().FirstOrDefault(sample.Matches);
            if (instance == null) return false;

            var layer = instance.Find(path);
            Assert.That(layer, Is.Not.Null, $"{path}: {directory}");
            Assert.That(layer.gameObject.activeSelf, Is.False, $"{path}: {directory}");
            return true;
        }

        private static void AssertLuxCageLayers(Transform instance) => AssertSourceLayers(instance,
            "PS_Cage/PS_CageGlow_Bot/PS_CageShadow_1", "PS_Cage/PS_ContinuousDistortion",
            "PS_Cage/PS_CageGlow_Top/PS_CageShadow_1", "PS_Cage/PS_ExplosionDistortion_TOP");

        private static void AssertSourceLayers(Transform instance, string activePath, params string[] inactivePaths)
        {
            var visible = instance.Find(activePath);
            Assert.That(visible, Is.Not.Null, activePath);
            Assert.IsTrue(visible.gameObject.activeInHierarchy, activePath);
            foreach (var path in inactivePaths)
            {
                var hidden = instance.Find(path);
                Assert.That(hidden, Is.Not.Null, path);
                Assert.IsFalse(hidden.gameObject.activeSelf, path);
            }
        }

        private sealed class AttachedEffectPlayback
        {
            private readonly string _caseId;
            private readonly int _contactAssetId;
            private MobaTraceRegistry _trace;

            public AttachedEffectPlayback(string caseId, int contactAssetId)
            {
                _caseId = caseId;
                _contactAssetId = contactAssetId;
                Directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../../local/Logs/moba-presentation-scenarios",
                    System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"), caseId));
            }

            public string Directory { get; }
            public List<int> RequestFrames { get; } = new List<int>();
            public HashSet<string> CastingClips { get; } = new HashSet<string>();

            public int FindFrame(MobaExecutionKind kind, int configId, int afterFrame = -1) => _trace.GetNodesByKind((int)kind)
                .Where(node => node.Metadata?.ConfigId == configId && node.CreatedFrame > afterFrame)
                .Select(node => node.CreatedFrame).DefaultIfEmpty(-1).Min();

            public List<(int Frame, long Target)> FindTargets(MobaExecutionKind kind, int configId) => _trace.GetNodesByKind((int)kind)
                .Where(node => node.Metadata?.ConfigId == configId)
                .Select(node => (node.CreatedFrame, node.Metadata.TargetActorId)).ToList();

            public IEnumerator Observe(params PreviewEffectSample[] effects) => ObserveWithContext(null, effects);

            public IEnumerator ObserveWithContext(System.Action<BattleContext> observe, params PreviewEffectSample[] effects)
            {
                System.IO.Directory.CreateDirectory(Directory);
                var samples = new List<string>();
                System.IDisposable subscription = null;
                yield return WaitForPlayback(_caseId, () =>
                {
                    if (!GameEntry.IsInitialized || !GameEntry.Instance.TryGet(out BattleContext context) ||
                        context.LocalActorId <= 0 || Camera.main == null || context.Session == null ||
                        !context.Session.TryGetWorld(out var world)) return;
                    _trace ??= world.Services.Resolve<MobaTraceRegistry>();
                    if (subscription == null)
                    {
                        var play = new EventKey<PresentationEventArgs>(TriggeringIdUtil.GetEventEid(MobaPresentationTriggering.Events.Play));
                        subscription = world.Services.Resolve<IEventBus>().Subscribe(play, request =>
                        {
                            if (request.TemplateId == _contactAssetId) RequestFrames.Add(context.LastFrame);
                        });
                    }

                    foreach (var animator in Object.FindObjectsOfType<Animator>().Where(candidate => candidate.isInitialized &&
                        candidate.GetComponentInChildren<SkinnedMeshRenderer>() != null))
                    foreach (var clip in animator.GetCurrentAnimatorClipInfo(0))
                        CastingClips.Add(clip.clip.name);
                    var active = Object.FindObjectsOfType<Transform>();
                    foreach (var effect in effects) effect.Observe(active, context.LastFrame, Directory, samples);
                    observe?.Invoke(context);
                }, () => subscription?.Dispose(), previewOnly: true);
                samples.Add($"requests=[{string.Join(",", RequestFrames)}] clips=[{string.Join(",", CastingClips)}]");
                samples.AddRange(effects.Select(effect => effect.Summary));
                File.WriteAllLines(Path.Combine(Directory, "samples.txt"), samples);
                Assert.IsNotNull(_trace, Directory);
            }
        }

        private sealed class PreviewEffectSample
        {
            private readonly string _label;
            private readonly string _prefabName;
            private readonly int _minimumAgeFrames;
            private readonly int _maximumAgeFrames;
            private readonly System.Predicate<Transform> _filter;
            private readonly System.Action<Transform> _assertInstance;
            private readonly Vector3? _captureOrigin;
            private readonly System.Func<Transform, Transform> _captureBranch;
            private readonly float _minimumCaptureDistance;
            private readonly int _minimumPixels;
            private readonly HashSet<int> _instances = new HashSet<int>();
            private int _sampleFrame = -1;
            private int _pixels;
            private int _peakInstances;
            private int _activeCount;
            private Vector3 _start;

            public PreviewEffectSample(string label, string prefabName, int assetId,
                int minimumAgeFrames = 0, int maximumAgeFrames = int.MaxValue,
                System.Predicate<Transform> filter = null, System.Action<Transform> assertInstance = null,
                Vector3? captureOrigin = null, System.Func<Transform, Transform> captureBranch = null,
                float minimumCaptureDistance = 0f, int minimumPixels = 20)
            {
                _label = label;
                _prefabName = prefabName + "(Clone)";
                AssetId = assetId;
                _minimumAgeFrames = minimumAgeFrames;
                _maximumAgeFrames = maximumAgeFrames;
                _filter = filter;
                _assertInstance = assertInstance;
                _captureOrigin = captureOrigin;
                _captureBranch = captureBranch;
                _minimumCaptureDistance = minimumCaptureDistance;
                _minimumPixels = minimumPixels;
            }

            public int AssetId { get; }
            public int FirstFrame { get; private set; } = -1;
            public int LastFrame { get; private set; } = -1;
            public int ObservedInstances => _instances.Count;
            public int SampleFrame => _sampleFrame;
            public Vector3 StartPosition => _start;
            public Vector3 StartForward { get; private set; }
            public Vector3 EndPosition { get; private set; }
            public bool Moved { get; private set; }
            public string Summary => $"{_label} frames={FirstFrame}..{LastFrame} from={_start} to={EndPosition} pixels={_pixels} instances={_instances.Count} peak={_peakInstances} activeAtEnd={_activeCount}";

            public bool Matches(Transform node) => node.name == _prefabName || node.name == "Vfx_" + AssetId;

            public void Observe(Transform[] active, int frame, string directory, List<string> samples)
            {
                var matches = active.Where(node => Matches(node) && (_filter == null || _filter(node))).ToArray();
                _activeCount = matches.Length;
                _peakInstances = System.Math.Max(_peakInstances, _activeCount);
                if (_activeCount == 0) return;
                foreach (var match in matches)
                {
                    _assertInstance?.Invoke(match);
                    _instances.Add(match.GetInstanceID());
                }
                var instance = matches[0];
                LastFrame = frame;
                EndPosition = instance.position;
                if (FirstFrame < 0)
                {
                    FirstFrame = frame;
                    _start = instance.position;
                    StartForward = instance.forward;
                }
                Moved |= (instance.position - _start).sqrMagnitude > 0.04f;
                var age = frame - FirstFrame;
                if (age < _minimumAgeFrames || age > _maximumAgeFrames ||
                    _pixels > _minimumPixels || frame < _sampleFrame + 2 ||
                    (_minimumCaptureDistance > 0f &&
                     DistanceOnGround(_captureOrigin ?? _start, EndPosition) < _minimumCaptureDistance)) return;
                var branch = _captureBranch == null ? instance : _captureBranch(instance);
                Assert.IsNotNull(branch, $"Missing capture branch for {_label}.");
                var camera = Camera.main;
                var cameraPosition = camera.transform.position;
                try
                {
                    if (_captureOrigin.HasValue)
                    {
                        var offset = instance.position - _captureOrigin.Value;
                        camera.transform.position += new Vector3(offset.x, 0f, offset.z);
                    }
                    if (!branch.GetComponentsInChildren<ParticleSystem>().Any(system => system.particleCount > 0) &&
                        !branch.GetComponentsInChildren<MeshRenderer>().Any(renderer => renderer.enabled))
                    {
                        if (Application.isBatchMode) camera.Render();
                        return;
                    }
                    _sampleFrame = frame;
                    _pixels = System.Math.Max(_pixels, Capture(directory, _label, frame, samples,
                        previousBest: _pixels, isolatedBranch: branch));
                }
                finally
                {
                    if (_captureOrigin.HasValue) camera.transform.position = cameraPosition;
                }
            }

            public void AssertVisible(string directory)
            {
                Assert.That(FirstFrame, Is.GreaterThanOrEqualTo(0), $"{Summary}. See {directory}.");
                Assert.That(_pixels, Is.GreaterThan(_minimumPixels), $"{Summary}. See {directory}.");
            }

            public void AssertPlayed(string directory)
            {
                AssertVisible(directory);
                AssertRetired(directory);
            }

            public void AssertRetired(string directory)
            {
                Assert.That(_peakInstances, Is.EqualTo(1), $"{Summary}. See {directory}.");
                Assert.That(_activeCount, Is.Zero, $"{Summary}. See {directory}.");
            }
        }

        private static IEnumerator CapturePlayback(string caseId, int skillId, int childId, int hitVfxId, params int[] offsets)
            => CapturePlayback(caseId, skillId, childId, hitVfxId, null, offsets);

        private static IEnumerator CapturePlayback(string caseId, int skillId, int childId, int hitVfxId,
            CastPresentationProbe castProbe, params int[] offsets)
        {
            var directory = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../local/Logs/moba-presentation-scenarios",
                System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"), caseId));
            Directory.CreateDirectory(directory);
            var captures = new List<string>();
            var impact = new List<string>();
            var subscriptions = new List<System.IDisposable>();
            BattleVfxManager vfx = null;
            MobaTraceRegistry trace = null;
            var castFrame = -1;
            var sample = 0;
            var readyCaptured = false;
            var sawEmittingImpact = false;
            var peakActiveImpacts = 0;
            var impactPixels = 0;
            var finalImpactReturned = false;
            yield return WaitForPlayback(caseId, () =>
            {
                if (!GameEntry.IsInitialized || !GameEntry.Instance.TryGet(out BattleContext context) ||
                    context.LocalActorId <= 0 || !context.CanSubmitGameplayInput || Camera.main == null ||
                    context.Session == null || !context.Session.TryGetWorld(out var world)) return;

                trace ??= world.Services.Resolve<MobaTraceRegistry>();
                vfx ??= context.ViewVfxManager;
                if (subscriptions.Count == 0 && context.FrameSnapshots != null)
                    ObserveImpact(context, world.Services.Resolve<IEventBus>(), childId, hitVfxId, impact, subscriptions);
                if (castFrame < 0)
                {
                    var cast = trace.GetNodesByKind((int)MobaExecutionKind.SkillCast)
                        .FirstOrDefault(node => node.Metadata?.ConfigId == skillId);
                    if (cast.IsValid) castFrame = cast.CreatedFrame;
                }

                if (!readyCaptured && castFrame < 0 && Object.FindObjectsOfType<SkinnedMeshRenderer>().Length > 0)
                {
                    Capture(directory, "ready", context.LastFrame, captures);
                    readyCaptured = true;
                }
                if (castFrame >= 0) castProbe?.Observe(context.LastFrame, hitVfxId, directory, captures);
                if (castFrame < 0 || sample >= offsets.Length || context.LastFrame < castFrame + offsets[sample]) return;

                var frame = context.LastFrame;
                var instances = Object.FindObjectsOfType<BattleVfxPoolableTag>(true)
                    .Where(tag => tag.VfxId == hitVfxId).ToArray();
                var active = instances.Where(tag => tag.gameObject.activeInHierarchy).ToArray();
                peakActiveImpacts = System.Math.Max(peakActiveImpacts, active.Length);
                sawEmittingImpact |= active.Any(tag => tag.GetComponentsInChildren<ParticleSystem>()
                    .Any(system => system.particleCount > 0 && system.TryGetComponent<ParticleSystemRenderer>(out var renderer)
                        && renderer.enabled));
                finalImpactReturned = active.Length == 0 && instances.Length > 0;
                Capture(directory, $"cast-plus-{frame - castFrame:D3}", frame, captures, instances);
                if (castProbe != null && active.Length > 0 && impactPixels <= 20)
                    impactPixels = System.Math.Max(impactPixels, Capture(directory, "impact-visible", frame,
                        captures, active, previousBest: impactPixels));
                while (sample < offsets.Length && castFrame + offsets[sample] <= frame) sample++;
            }, () =>
            {
                foreach (var subscription in subscriptions) subscription.Dispose();
            });

            Assert.IsNotNull(trace);
            Assert.GreaterOrEqual(castFrame, 0, "No matching commit in the preview world.");
            Assert.AreEqual(offsets.Length, sample, "Preview ended before the last capture.");
            var kinds = new[] { MobaExecutionKind.SkillCast, MobaExecutionKind.ProjectileLaunch,
                MobaExecutionKind.ProjectileHit, MobaExecutionKind.AreaSpawn, MobaExecutionKind.AreaEnter,
                MobaExecutionKind.AreaExpire, MobaExecutionKind.DamageApply, MobaExecutionKind.PresentationPlay };
            var events = kinds.SelectMany(kind => trace.GetNodesByKind((int)kind))
                .Where(node => node.Metadata?.ConfigId == skillId || node.Metadata?.ConfigId == childId ||
                    node.Kind == (int)MobaExecutionKind.AreaSpawn || node.Kind == (int)MobaExecutionKind.AreaEnter ||
                    node.Kind == (int)MobaExecutionKind.AreaExpire || node.Kind == (int)MobaExecutionKind.PresentationPlay)
                .OrderBy(node => node.CreatedFrame)
                .Select(node => $"frame={node.CreatedFrame} {(MobaExecutionKind)node.Kind} {node.Metadata.ConfigId}");
            if (vfx != null && vfx.TryCreatePresentationRequest(hitVfxId, "impact-probe", default, out var request))
            {
                var prefab = Resources.Load<GameObject>(request.ResourceKey);
                impact.Add($"resource vfx={hitVfxId} key={request.ResourceKey} durationMs={request.DurationMs} " +
                    $"prefab={(prefab == null ? "missing" : prefab.name)} " +
                    $"particleSystems={(prefab == null ? 0 : prefab.GetComponentsInChildren<ParticleSystem>(true).Length)}");
            }
            else
            {
                impact.Add($"resource vfx={hitVfxId} not resolved by live VFX catalog");
            }
            if (castProbe != null) impact.Add(castProbe.Summarize(impactPixels));
            File.WriteAllLines(Path.Combine(directory, "samples.txt"), events.Concat(impact.Distinct()).Concat(captures));
            Assert.IsTrue(readyCaptured, "No pre-cast scene with a loaded character model was captured.");
            Assert.IsTrue(trace.GetNodesByKind((int)MobaExecutionKind.DamageApply)
                .Any(node => node.Metadata?.ConfigId == skillId), "No matching damage in the preview world.");
            Assert.IsTrue(sawEmittingImpact, $"VFX {hitVfxId} never emitted particles from an active pooled prefab. See {directory}.");
            Assert.AreEqual(1, peakActiveImpacts, $"Expected only one impact per cast. See {directory}.");
            Assert.IsTrue(finalImpactReturned, $"VFX {hitVfxId} did not return to the pool by the final sample. See {directory}.");
            if (castProbe != null)
            {
                castProbe.AssertStages(directory);
                Assert.Greater(impactPixels, 20, $"Impact renderer contributed no visible pixels. See {directory}.");
            }
            Debug.Log($"[SkillScenarioCapture] {caseId}: {directory} ({captures.Count} images; review pixels separately)");
        }

        /// <summary>
        /// 检查带弹道和落地阶段的技能在渲染场景中的播放顺序；不以源展示脚本驱动战斗。
        /// </summary>
        private sealed class CastPresentationProbe
        {
            private readonly string _castClip;
            private readonly int _flightVfxId;
            private readonly int _groundVfxId;
            private readonly int _chargeVfxId;
            private readonly string _deployedClip;
            private readonly string _detonationClip;
            private readonly string _impactBranch;
            private readonly Vector2? _impactPosition;
            private readonly int _minImpactBranchFrames;
            private readonly bool _expectFlightArc;
            private readonly string[] _inactiveImpactLayers;
            private readonly List<float> _flightHeights = new();
            private int _peakFlightInstances;
            private int _cast = -1;
            private int _flight = -1;
            private int _ground = -1;
            private int _impact = -1;
            private int _peakGroundInstances;
            private int _charge = -1;
            private int _chargePixels;
            private bool _groundRetiredDuringCharge;
            private bool _chargeReturnedByEnd;
            private Vector3 _flightStart;
            private bool _flightMoved;
            private int _firstFlightInstance;
            private bool _sameFlightInstance = true;
            private bool _flightReturnedByEnd;
            private Vector3 _deployedPosition;
            private int _deployed = -1;
            private int _detonation = -1;
            private int _impactBranchPixels;
            private int _impactBranchFrames;
            private int _lastImpactBranchSampleFrame = -1;
            private float _impactPositionError;

            public CastPresentationProbe(string castClip, int flightVfxId, int groundVfxId = 0, int chargeVfxId = 0,
                string deployedClip = null, string detonationClip = null, string impactBranch = null,
                Vector2? impactPosition = null, int minImpactBranchFrames = 0, bool expectFlightArc = false,
                string[] inactiveImpactLayers = null)
            {
                _castClip = castClip;
                _flightVfxId = flightVfxId;
                _groundVfxId = groundVfxId;
                _chargeVfxId = chargeVfxId;
                _deployedClip = deployedClip;
                _detonationClip = detonationClip;
                _impactBranch = impactBranch;
                _impactPosition = impactPosition;
                _minImpactBranchFrames = minImpactBranchFrames;
                _expectFlightArc = expectFlightArc;
                _inactiveImpactLayers = inactiveImpactLayers;
            }

            public void Observe(int frame, int impactVfxId, string directory, List<string> captures)
            {
                if (_cast < 0 && Object.FindObjectsOfType<Animator>().Any(animator => animator.isInitialized &&
                        animator.GetComponentInChildren<SkinnedMeshRenderer>() != null &&
                        animator.GetCurrentAnimatorClipInfo(0).Any(info => info.clip.name == _castClip)))
                    _cast = frame;

                var groundInstances = 0;
                var flightInstances = 0;
                var chargeInstances = new List<BattleVfxPoolableTag>();
                foreach (var tag in Object.FindObjectsOfType<BattleVfxPoolableTag>())
                {
                    if (tag.VfxId != _flightVfxId && tag.VfxId != _groundVfxId && tag.VfxId != _chargeVfxId && tag.VfxId != impactVfxId) continue;
                    if (!tag.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled)) continue;

                    if (tag.VfxId == _flightVfxId)
                    {
                        flightInstances++;
                        if (_flight < 0)
                        {
                            _flight = frame;
                            _flightStart = tag.transform.position;
                            _firstFlightInstance = tag.GetInstanceID();
                        }
                        _flightMoved |= (tag.transform.position - _flightStart).sqrMagnitude > 0.01f;
                        _sameFlightInstance &= _firstFlightInstance == tag.GetInstanceID();
                        if (_expectFlightArc) _flightHeights.Add(tag.transform.position.y);
                        if (_deployedClip != null)
                        {
                            foreach (var animator in tag.GetComponentsInChildren<Animator>().Where(candidate => candidate.isInitialized))
                            foreach (var clip in animator.GetCurrentAnimatorClipInfo(0))
                            {
                                if (_deployed < 0 && clip.clip.name == _deployedClip)
                                {
                                    _deployed = frame;
                                    _deployedPosition = tag.transform.position;
                                }
                                if (_detonation < 0 && clip.clip.name == _detonationClip)
                                    _detonation = frame;
                            }
                        }
                    }
                    else if (tag.VfxId == _groundVfxId)
                    {
                        if (_ground < 0) _ground = frame;
                        groundInstances++;
                    }
                    else if (tag.VfxId == _chargeVfxId)
                    {
                        if (_charge < 0) _charge = frame;
                        chargeInstances.Add(tag);
                    }
                    else if (tag.VfxId == impactVfxId)
                    {
                        if (_impact < 0)
                        {
                            if (_inactiveImpactLayers != null)
                            {
                                foreach (var path in _inactiveImpactLayers)
                                {
                                    var layer = tag.transform.Find(path);
                                    Assert.That(layer, Is.Not.Null, $"{path}: {directory}");
                                    Assert.That(layer.gameObject.activeSelf, Is.False, $"{path}: {directory}");
                                }
                            }
                            _impact = frame;
                            var position = tag.transform.position;
                            if (_impactPosition.HasValue)
                                _impactPositionError = Vector2.Distance(_impactPosition.Value, new Vector2(position.x, position.z));
                            else if (_deployed >= 0)
                                _impactPositionError = Vector2.Distance(new Vector2(_deployedPosition.x, _deployedPosition.z),
                                    new Vector2(position.x, position.z));
                        }
                        if (_impactBranch != null && frame >= _lastImpactBranchSampleFrame + 2)
                        {
                            var branch = tag.GetComponentsInChildren<Transform>().SingleOrDefault(node => node.name == _impactBranch);
                            if (branch != null)
                            {
                                _lastImpactBranchSampleFrame = frame;
                                _impactBranchFrames = frame - _impact + 1;
                                _impactBranchPixels = System.Math.Max(_impactBranchPixels, Capture(directory, "impact-branch-visible", frame,
                                    captures, new[] { tag }, previousBest: _impactBranchPixels, isolatedBranch: branch));
                            }
                        }
                    }
                }
                _flightReturnedByEnd = _flight >= 0 && flightInstances == 0;
                _peakFlightInstances = System.Math.Max(_peakFlightInstances, flightInstances);
                _peakGroundInstances = System.Math.Max(_peakGroundInstances, groundInstances);
                _groundRetiredDuringCharge |= chargeInstances.Count > 0 && groundInstances == 0;
                _chargeReturnedByEnd = _charge >= 0 && chargeInstances.Count == 0;
                if (_chargePixels <= 20 && chargeInstances.Any(tag => tag.GetComponentsInChildren<ParticleSystem>()
                    .Any(system => system.particleCount > 0)))
                    _chargePixels = System.Math.Max(_chargePixels, Capture(directory, "charge-visible", frame,
                        captures, chargeInstances.ToArray(), previousBest: _chargePixels));
            }

            public string Summarize(int impactPixels) =>
                $"stages clip={_castClip} cast={_cast} flight={_flight} flightMoved={_flightMoved} " +
                $"ground={_ground} peakGroundInstances={_peakGroundInstances} charge={_charge} chargePixels={_chargePixels} " +
                $"peakFlightInstances={_peakFlightInstances} flightArcPeak={(_flightHeights.Count > 0 ? _flightHeights.Max() : 0f):F3} " +
                $"groundRetiredDuringCharge={_groundRetiredDuringCharge} chargeReturnedByEnd={_chargeReturnedByEnd} " +
                $"deployed={_deployed} detonation={_detonation} sameFlightInstance={_sameFlightInstance} flightReturned={_flightReturnedByEnd} " +
                $"impact={_impact} impactPixels={impactPixels} impactBranchPixels={_impactBranchPixels} " +
                $"impactBranchFrames={_impactBranchFrames} impactPositionError={_impactPositionError:F3}";

            public void AssertStages(string directory)
            {
                Assert.GreaterOrEqual(_cast, 0, $"Model never played {_castClip}. See {directory}.");
                Assert.IsTrue(_flight >= _cast && _flightMoved, $"No moving throw VFX after cast. See {directory}.");
                Assert.Greater(_impact, _flight, $"No impact VFX after flight. See {directory}.");
                Assert.IsTrue(_flightReturnedByEnd, $"Projectile VFX did not return to the pool. See {directory}.");
                if (_expectFlightArc)
                {
                    Assert.AreEqual(1, _peakFlightInstances, directory);
                    Assert.IsTrue(_sameFlightInstance, directory);
                    var apex = _flightHeights.Max();
                    Assert.That(apex, Is.InRange(1.15f, 1.26f), $"Barrel did not reach the configured apex. See {directory}.");
                    Assert.Greater(apex - _flightHeights[0], 0.6f, $"Barrel did not rise. See {directory}.");
                    Assert.Greater(apex - _flightHeights[^1], 0.6f, $"Barrel did not descend before impact. See {directory}.");
                }
                if (_deployedClip != null)
                {
                    Assert.Greater(_deployed, _flight, $"Barrel never played {_deployedClip} after flight. See {directory}.");
                    Assert.Greater(_detonation, _deployed, $"Barrel never played {_detonationClip} after deployment. See {directory}.");
                    Assert.IsTrue(_sameFlightInstance, $"Barrel changed instances across phases. See {directory}.");
                }
                if (_impactPosition.HasValue || _deployedClip != null)
                    Assert.Less(_impactPositionError, 0.15f, $"Impact did not play at the landing position. See {directory}.");
                if (_impactBranch != null)
                    Assert.Greater(_impactBranchPixels, 20, $"Impact branch {_impactBranch} contributed no visible pixels. See {directory}.");
                if (_minImpactBranchFrames > 0)
                    Assert.GreaterOrEqual(_impactBranchFrames, _minImpactBranchFrames,
                        $"Impact branch {_impactBranch} was recycled too early. See {directory}.");
                if (_groundVfxId == 0) return;
                Assert.Greater(_ground, _flight, $"No grounded VFX after flight. See {directory}.");
                Assert.Greater(_charge, _ground, $"No independent charge VFX after grounding. See {directory}.");
                Assert.AreEqual(1, _peakGroundInstances, $"Ground trap was duplicated. See {directory}.");
                Assert.IsTrue(_groundRetiredDuringCharge, $"Ground trap remained throughout the charge. See {directory}.");
                Assert.Greater(_chargePixels, 20, $"Charge renderer contributed no visible pixels. See {directory}.");
                Assert.Greater(_impact, _charge, $"No impact VFX after charging. See {directory}.");
                Assert.IsTrue(_chargeReturnedByEnd, $"Charge VFX did not return to the pool. See {directory}.");
            }
        }

        private static void ObserveImpact(BattleContext context, IEventBus bus, int childId, int vfxId,
            List<string> records, List<System.IDisposable> subscriptions)
        {
            records.Add($"impact observer attached frame={context.LastFrame} vfx={vfxId}");
            var play = new EventKey<PresentationEventArgs>(TriggeringIdUtil.GetEventEid(MobaPresentationTriggering.Events.Play));
            subscriptions.Add(bus.Subscribe(play, request =>
            {
                if (request.TemplateId == vfxId)
                    records.Add($"frame={context.LastFrame} PlayRequest template={vfxId} source={request.SourceActorId} " +
                        $"target={request.TargetActorId} targets={string.Join(",", request.Targets ?? System.Array.Empty<int>())} " +
                        $"positions={request.Positions?.Length ?? 0} durationMs={request.DurationMsOverride}");
            }));
            subscriptions.Add(context.FrameSnapshots.Subscribe<PresentationCueData[]>(MobaOpCodes.Snapshot.PresentationCue, (_, entries) =>
            {
                foreach (var entry in entries)
                    if (entry.VfxId == vfxId || entry.TemplateId == vfxId)
                        records.Add($"frame={context.LastFrame} Cue {entry.CueKind}/{entry.Stage} sourceFrame={entry.SourceFrame} " +
                            $"template={entry.TemplateId} vfx={entry.VfxId} source={entry.SourceActorId} target={entry.TargetActorId} " +
                            $"targets={entry.Targets?.Count ?? 0} positions={entry.Positions?.Count ?? 0}");
            }));
            subscriptions.Add(context.FrameSnapshots.Subscribe<ProjectileEventData[]>(MobaOpCodes.Snapshot.ProjectileEvent, (_, entries) =>
            {
                foreach (var entry in entries)
                    if (entry.TemplateId == childId)
                        records.Add($"frame={context.LastFrame} ProjectileEvent {entry.Kind} sourceFrame={entry.SnapshotFrame} " +
                            $"template={entry.TemplateId} actor={entry.ProjectileActorId} hit={entry.HitCollider} " +
                            $"position=({entry.X:F2},{entry.Y:F2},{entry.Z:F2})");
            }));
        }

        private static int Capture(string directory, string name, int frame, List<string> samples,
            BattleVfxPoolableTag[] instances = null, int? previousBest = null, Transform isolatedBranch = null)
        {
            var camera = Camera.main;
            var render = RenderTexture.GetTemporary(1280, 720, 24);
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var texture = new Texture2D(render.width, render.height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = render;
                camera.Render();
                RenderTexture.active = render;
                texture.ReadPixels(new Rect(0, 0, render.width, render.height), 0, 0);
                texture.Apply();
                var changed = 0;
                if (previousBest.HasValue)
                {
                    var pixels = texture.GetPixels32();
                    var candidates = isolatedBranch == null ? instances.SelectMany(tag => tag.GetComponentsInChildren<Renderer>())
                        : isolatedBranch.GetComponentsInChildren<Renderer>();
                    var renderers = candidates
                        .Where(renderer => renderer.enabled).Distinct().ToArray();
                    try
                    {
                        foreach (var renderer in renderers) renderer.enabled = false;
                        camera.Render();
                        RenderTexture.active = render;
                        texture.ReadPixels(new Rect(0, 0, render.width, render.height), 0, 0);
                        var hidden = texture.GetPixels32();
                        for (var pixel = 0; pixel < pixels.Length; pixel++)
                        {
                            var before = pixels[pixel];
                            var after = hidden[pixel];
                            if (System.Math.Abs(before.r - after.r) + System.Math.Abs(before.g - after.g) +
                                System.Math.Abs(before.b - after.b) > 24) changed++;
                        }
                    }
                    finally
                    {
                        foreach (var renderer in renderers) renderer.enabled = true;
                    }
                    if (changed > previousBest.Value)
                    {
                        texture.SetPixels32(pixels);
                        texture.Apply();
                    }
                }
                if (!previousBest.HasValue || changed > previousBest.Value)
                    File.WriteAllBytes(Path.Combine(directory, name + ".png"), texture.EncodeToPNG());
                var animators = Object.FindObjectsOfType<Animator>().Where(animator => animator.isInitialized)
                    .Select(animator => $"{animator.name}:" + string.Join("+",
                        animator.GetCurrentAnimatorClipInfo(0).Select(info => info.clip.name)));
                var effects = Object.FindObjectsOfType<Transform>()
                    .Where(transform => transform.name.StartsWith("Vfx_", System.StringComparison.Ordinal) ||
                        transform.name.StartsWith("AreaVfx_", System.StringComparison.Ordinal) ||
                        transform.name.StartsWith("VfxPlaceholder_", System.StringComparison.Ordinal))
                    .OrderBy(transform => transform.name)
                    .Select(transform => $"{transform.name}@{transform.position}");
                var impacts = (instances ?? System.Array.Empty<BattleVfxPoolableTag>())
                    .Select(tag => $"{tag.name}@{tag.transform.position} " +
                        $"active={tag.gameObject.activeInHierarchy} parent={tag.transform.parent?.name} " +
                        $"particles={tag.GetComponentsInChildren<ParticleSystem>().Sum(system => system.particleCount)} " +
                        $"renderers={tag.GetComponentsInChildren<Renderer>().Count(renderer => renderer.enabled)}");
                samples.Add($"{name} frame={frame} camera={camera.transform.position} fov={camera.fieldOfView:F1} " +
                    $"animations=[{string.Join(", ", animators)}] vfx=[{string.Join(", ", effects)}] " +
                    $"instances=[{string.Join(", ", impacts)}]" + (previousBest.HasValue ? $" changedPixels={changed}" : ""));
                return changed;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                Object.DestroyImmediate(texture);
                RenderTexture.ReleaseTemporary(render);
            }
        }

        private static IEnumerator WaitForPlayback(string caseId, System.Action observeFrame = null, System.Action cleanup = null,
            bool previewOnly = false)
        {
            Time.captureDeltaTime = 1f / 60f;
            var finished = false;
            var finishMessage = previewOnly
                ? $"[SkillScenarioPreview] 纯预览完成：{caseId}。已暂停；停止 Play Mode 后可重新播放。"
                : $"[SkillScenarioPreview] 播放完成：{caseId}。画面需在 Game 视图复核。";
            Application.LogCallback onLog = (message, _, __) => finished |= message == finishMessage;
            Application.logMessageReceived += onLog;
            try
            {
                var playbackDeadline = Time.realtimeSinceStartup + 130f;
                while (!finished && Time.realtimeSinceStartup < playbackDeadline)
                {
                    observeFrame?.Invoke();
                    yield return null;
                }
                Assert.IsTrue(finished, $"Preview did not complete: {caseId}.");
            }
            finally
            {
                Application.logMessageReceived -= onLog;
                cleanup?.Invoke();
            }
        }
    }
}
#endif
