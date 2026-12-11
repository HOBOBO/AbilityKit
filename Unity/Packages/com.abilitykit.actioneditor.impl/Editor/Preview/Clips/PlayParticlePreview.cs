using System;
using System.Collections.Generic;
using NBC.ActionEditor;
using AbilityKit.ActionEditorImpl;
using UnityEditor;
using UnityEngine;

namespace ActionEditorExample
{
    [NBC.ActionEditor.CustomPreview(typeof(PlayParticle))]
    public class PlayParticlePreview : PreviewBase<PlayParticle>, ITimelineSampledPreview
    {
        protected GameObject EffectObject { get; private set; }
        protected Vector3 BaseScale { get; private set; }
        protected virtual float SimulationSpeed => 1f;
        private ParticleSystem[] _roots = Array.Empty<ParticleSystem>();
        private float _sampledTime = float.NaN;
        private float _activeStart = float.NaN;
        private bool _attempted;

        /// <summary>
        /// 按片段局部时间复现粒子画面，区间外隐藏预览。
        /// </summary>
        public bool SampleAtTimelineTime(float time)
        {
            if (!clip.IsActive || time < clip.StartTime || time >= clip.EndTime)
            {
                var visible = EffectObject != null && EffectObject.activeSelf;
                Exit();
                _activeStart = float.NaN;
                return visible;
            }

            var entering = _activeStart != clip.StartTime;
            if (entering)
            {
                _activeStart = clip.StartTime;
                Enter();
            }
            return SampleFrame(time - clip.StartTime) || (entering && EffectObject != null);
        }

        public override void Enter()
        {
            if (EffectObject == null && !_attempted)
            {
                _attempted = true;
                CreateEffect();
            }
            if (EffectObject == null) return;
            _sampledTime = float.NaN;
            PlaceEffect();
            EffectObject.SetActive(true);
            foreach (var root in _roots)
                root.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        public override void Update(float time, float previousTime) => SampleFrame(time);

        private bool SampleFrame(float time)
        {
            if (EffectObject == null) return false;
            var effectTransform = EffectObject.transform;
            var position = effectTransform.position;
            var rotation = effectTransform.rotation;
            var scale = effectTransform.localScale;
            UpdatePlacement();
            var targetTime = Mathf.Max(0f, time) * SimulationSpeed;
            var wasHidden = !EffectObject.activeSelf;
            if (!wasHidden && targetTime == _sampledTime && position == effectTransform.position &&
                rotation == effectTransform.rotation && scale == effectTransform.localScale) return false;

            if (wasHidden) EffectObject.SetActive(true);
            foreach (var root in _roots)
                if (root.gameObject.activeInHierarchy) root.Simulate(targetTime, true, true, true);
            _sampledTime = targetTime;
            return true;
        }

        public override void Exit()
        {
            if (EffectObject != null && EffectObject.activeSelf) EffectObject.SetActive(false);
        }

        public override void Reverse() => Exit();
        public override void ReverseEnter()
        {
            if (EffectObject != null) EffectObject.SetActive(true);
        }

        public override void Dispose()
        {
            if (EffectObject != null) UnityEngine.Object.DestroyImmediate(EffectObject);
            EffectObject = null;
            _roots = Array.Empty<ParticleSystem>();
            _sampledTime = _activeStart = float.NaN;
            _attempted = false;
        }

        protected virtual GameObject LoadPrefab()
        {
            // Business subclasses own template resolution; the generic editor has
            // no dependency on demo tables, resource directories or runtime assemblies.
            if (clip.presentationTemplateId > 0) return null;
            if (!string.IsNullOrWhiteSpace(clip.resourceKey))
                return Resources.Load<GameObject>(clip.resourceKey);
            return AssetDatabase.LoadAssetAtPath<GameObject>(clip.resPath);
        }

        protected virtual void PlaceEffect() { }
        protected virtual void UpdatePlacement() { }
        protected virtual void ConfigureParticle(ParticleSystem system) { }

        private void CreateEffect()
        {
            var prefab = LoadPrefab();
            if (prefab == null) return;
            EffectObject = UnityEngine.Object.Instantiate(prefab);
            EffectObject.name = prefab.name + " (ActionEditor Preview)";
            foreach (var child in EffectObject.GetComponentsInChildren<Transform>(true))
                child.gameObject.hideFlags = HideFlags.HideAndDontSave;
            BaseScale = prefab.transform.localScale;
            var roots = new List<ParticleSystem>();
            var systems = EffectObject.GetComponentsInChildren<ParticleSystem>(true);
            for (var i = 0; i < systems.Length; i++)
            {
                var system = systems[i];
                ConfigureParticle(system);
                var main = system.main;
                main.playOnAwake = false;
                main.stopAction = ParticleSystemStopAction.None;
                if (system.useAutoRandomSeed)
                {
                    system.useAutoRandomSeed = false;
                    system.randomSeed = (uint)(i + 1);
                }
                var parent = system.transform.parent;
                while (parent != null && parent != EffectObject.transform.parent && parent.GetComponent<ParticleSystem>() == null)
                    parent = parent.parent;
                if (parent == null || parent == EffectObject.transform.parent) roots.Add(system);
            }
            _roots = roots.ToArray();
        }
    }
}
