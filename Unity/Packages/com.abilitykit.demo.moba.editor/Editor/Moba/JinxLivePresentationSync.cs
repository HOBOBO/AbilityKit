using System.IO;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>Content migration: adapt extracted visual branches to gameplay-owned anchors.</summary>
    public static class JinxLivePresentationSync
    {
        private const string ResourcesRoot = "Packages/com.abilitykit.demo.moba.view.runtime/Resources/";
        private const string Source = ResourcesRoot + "ChampionVfx/08.Jinx_Arcanist/Jinx_Arcanist_";
        private const string Destination = ResourcesRoot + "MobaVfx/Jinx/";
        private const string WProjectileSource = "R_Projectile";
        private const string RProjectileSource = "R_Projectile_Final";

        public static void Publish()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Directory.CreateDirectory(Destination);
            Adapt("AA_Minigun_Projectile", "AA_Minigun_Projectile", particleSizeScale: 2f);
            Adapt("AA_Rocket_Projectile", "AA_Rocket_Projectile");
            PublishETrapResources();
            PublishWProjectileResource();
            Adapt(RProjectileSource, "R_Projectile", particleSizeScale: 3f, missileBranchScale: 3f);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (var id in new[] { 30020201, 30020301, 30020401 })
            {
                var path = ResourcesRoot + "moba/action_timeline/skill_" + id + ".json";
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<TextAsset>(path)
                    ?? throw new InvalidDataException("Missing authored timeline: " + path);
                NBC.ActionEditor.LogicJsonExporter.ExportSelectedTimeline();
            }
            JinxWSkillSync.SyncAndPublish();
            MobaStateMachinePublisher.Publish();
            MobaStateMachinePublisher.Check();
            AssetDatabase.SaveAssets();
            Debug.Log("[JinxLivePresentationSync] Gameplay anchor prefabs and QWER presentation published and checked.");
        }

        public static void PublishMinigunProjectileResource()
        {
            Directory.CreateDirectory(Destination);
            Adapt("AA_Minigun_Projectile", "AA_Minigun_Projectile", particleSizeScale: 2f);
            AssetDatabase.SaveAssets();
            Debug.Log("[JinxLivePresentationSync] Minigun projectile resource published.");
        }

        public static void PublishRProjectileResource()
        {
            Directory.CreateDirectory(Destination);
            Adapt(RProjectileSource, "R_Projectile", particleSizeScale: 3f, missileBranchScale: 3f);
            AssetDatabase.SaveAssets();
            Debug.Log("[JinxLivePresentationSync] R projectile resource published.");
        }

        /// <summary>
        /// 从原展示导出各陷阱的落地、驻留与爆炸粒子，由战斗区域提供世界落点。
        /// </summary>
        public static void PublishETrapResources()
        {
            Directory.CreateDirectory(Destination);
            Adapt("E_Activation_center", "E_Trap");
            Adapt("E_Activation_left", "E_Trap_left");
            Adapt("E_Activation_right", "E_Trap_right");
            foreach (var side in new[] { "center", "left", "right" })
                Adapt("E_Hit_" + side, "E_Hit_" + side);
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// 发布 Spell_W 启用的 Missile 分支；历史提取文件名为 R_Projectile。
        /// </summary>
        public static void PublishWProjectileResource()
        {
            Directory.CreateDirectory(Destination);
            Adapt(WProjectileSource, "W_Projectile", particleSizeScale: 2f, missileBranchScale: 2f);
            AssetDatabase.SaveAssets();
            Debug.Log("[JinxLivePresentationSync] W projectile resource published.");
        }

        private static void Adapt(string source, string destination, float particleSizeScale = 1f, float missileBranchScale = 0f)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Source + source + ".prefab")
                ?? throw new InvalidDataException("Missing formal visual source: " + source);
            var instance = Object.Instantiate(prefab);
            try
            {
                instance.name = "Jinx_" + destination;
                foreach (var animator in instance.GetComponentsInChildren<Animator>(true))
                    Object.DestroyImmediate(animator);
                // Adapt particle size without scaling the authored muzzle height
                // or flight anchor. The source showcase uses a much closer camera.
                foreach (var system in instance.GetComponentsInChildren<ParticleSystem>(true))
                {
                    // Keep the ground footprint at its authored size while making
                    // the moving core/trail readable above the gameplay floor.
                    if (IsMissileGroundGlow(system)) continue;
                    var main = system.main;
                    if (main.startSize3D)
                    {
                        main.startSizeXMultiplier *= particleSizeScale;
                        main.startSizeYMultiplier *= particleSizeScale;
                        main.startSizeZMultiplier *= particleSizeScale;
                    }
                    else main.startSizeMultiplier *= particleSizeScale;
                }
                if (destination.EndsWith("_Projectile", System.StringComparison.Ordinal))
                {
                    // The source showcase animator reveals its missile mesh.
                    // This derived prefab has no showcase animator: gameplay
                    // creation/destruction now owns that visibility interval.
                    foreach (var renderer in instance.GetComponentsInChildren<MeshRenderer>(true))
                        renderer.enabled = true;
                    // Extracted demo clips are short one-shot bursts (R: 0.17s).
                    // A gameplay projectile owns its visual until impact/expiry.
                    // Keep flight emitters alive; event sub-emitters retain their
                    // authored one-shot behavior.
                    foreach (var system in instance.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        if (system.name.StartsWith("SE_")) continue;
                        system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                        var main = system.main;
                        main.loop = true;
                        // Prewarming world-space particles before the runtime sets
                        // the projectile position leaves particles at prefab origin.
                        main.prewarm = false;
                    }
                }
                for (var i = 0; i < instance.transform.childCount; i++)
                {
                    var branch = instance.transform.GetChild(i);
                    // Extraction retained demo-scene muzzle/landing XZ offsets. The
                    // projectile/area now supplies that position, so apply it once.
                    branch.localPosition = new Vector3(0f, branch.localPosition.y, 0f);
                    if (missileBranchScale > 0f)
                    {
                        branch.localPosition = Vector3.up * 0.8f;
                        branch.localScale *= missileBranchScale;
                        // This source's MeshRenderer is an untextured built-in
                        // sphere used as an emitter carrier, not the missile art.
                        foreach (var renderer in branch.GetComponentsInChildren<MeshRenderer>(true))
                            renderer.enabled = false;
                        foreach (var system in branch.GetComponentsInChildren<ParticleSystem>(true))
                        {
                            if (!IsMissileGroundGlow(system)) continue;
                            var main = system.main;
                            main.simulationSpace = ParticleSystemSimulationSpace.Local;
                            var ground = system.transform.position;
                            ground.y = instance.transform.position.y + 0.05f;
                            system.transform.position = ground;
                        }
                    }
                }
                var path = Destination + destination + ".prefab";
                if (PrefabUtility.SaveAsPrefabAsset(instance, path) == null)
                    throw new InvalidDataException("Could not save authored runtime prefab: " + path);
            }
            finally { Object.DestroyImmediate(instance); }
        }

        private static bool IsMissileGroundGlow(ParticleSystem system) =>
            system.name.StartsWith("PS_Missile_GlowGround", System.StringComparison.Ordinal);

    }
}
