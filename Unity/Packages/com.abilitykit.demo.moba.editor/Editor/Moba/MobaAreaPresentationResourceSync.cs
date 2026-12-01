using System.IO;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>Content-only adaptations of showcase resources to authoritative area anchors.</summary>
    public static class MobaAreaPresentationResourceSync
    {
        private const string ResourcesRoot = "Packages/com.abilitykit.demo.moba.view.runtime/Resources/";

        public static void Publish()
        {
            Adapt("ChampionVfx/13.Jhin_Battlecast/Jhin_Battlecast_E", "MobaVfx/Jhin/E_Trap", "Trap_1");
            Adapt("ChampionVfx/13.Jhin_Battlecast/Jhin_Battlecast_E", "MobaVfx/Jhin/E_Charge", "FX_E_Charge",
                modelScale: ("FX_E_Charge/Trap_1", 0.2109375f));
            VeigarLivePresentationSync.PublishAreaResources();
            AssetDatabase.SaveAssets();
            Debug.Log("[MobaAreaPresentationResourceSync] Area anchor resources published.");
        }

        private static void Adapt(string source, string destination, string retainedBranch = null,
            (string Path, float LocalScale)? modelScale = null)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ResourcesRoot + source + ".prefab")
                ?? throw new InvalidDataException("Missing area source: " + source);
            var instance = Object.Instantiate(prefab);
            try
            {
                instance.name = Path.GetFileName(destination);
                foreach (var animator in instance.GetComponentsInChildren<Animator>(true))
                    Object.DestroyImmediate(animator);
                if (!string.IsNullOrEmpty(retainedBranch) && instance.transform.Find(retainedBranch) == null)
                    throw new InvalidDataException("Missing area branch: " + source + "/" + retainedBranch);
                for (var index = instance.transform.childCount - 1; index >= 0; index--)
                {
                    var branch = instance.transform.GetChild(index);
                    if (!string.IsNullOrEmpty(retainedBranch) && branch.name != retainedBranch)
                    {
                        Object.DestroyImmediate(branch.gameObject);
                        continue;
                    }
                    // Showcase XZ landing offsets are already supplied by the area.
                    // Preserve imported units, model proportions and authored height.
                    branch.localPosition = new Vector3(0f, branch.localPosition.y, 0f);
                    branch.gameObject.SetActive(true);
                }
                if (modelScale is { } scale)
                {
                    var model = instance.transform.Find(scale.Path)
                        ?? throw new InvalidDataException("Missing area model branch: " + source + "/" + scale.Path);
                    model.localScale = Vector3.one * scale.LocalScale;
                }
                foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true)) renderer.enabled = true;
                foreach (var particles in instance.GetComponentsInChildren<ParticleSystem>(true))
                {
                    particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                    var main = particles.main;
                    main.prewarm = false;
                }
                var path = ResourcesRoot + destination + ".prefab";
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (PrefabUtility.SaveAsPrefabAsset(instance, path) == null)
                    throw new InvalidDataException("Could not publish area resource: " + path);
            }
            finally { Object.DestroyImmediate(instance); }
        }
    }
}
