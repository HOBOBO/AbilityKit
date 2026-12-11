#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.ActionEditorImpl;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Game.Battle.Component;
using AbilityKit.Game.Platform.Unity.Presentation;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Game.Flow;
using NBC.ActionEditor;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using UnityEngine.Playables;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>Read-only inspection of published templates; Excel remains the authoring source.</summary>
    public sealed class MobaPresentationTemplateInspector : EditorWindow
    {
        [Serializable] private sealed class Templates { public PresentationTemplateDTO[] Items; }
        [Serializable] private sealed class Assets { public VfxDTO[] Items; }
        private PresentationTemplateDTO[] _templates = Array.Empty<PresentationTemplateDTO>();
        private VfxDTO[] _assets = Array.Empty<VfxDTO>();
        private string[] _labels = Array.Empty<string>();
        private int _selected;
        private int _requestedTemplate;
        private GameObject _actor;
        private float _cueScale = 1f;
        private Vector3 _sourceScale = Vector3.one;
        private Vector2 _scroll;
        private int _mode;
        private bool _followTimeline;
        private GameObject _instance;
        private string _selectionMessage;
        private readonly List<PresentationScaleSource> _sourceSnapshot = new List<PresentationScaleSource>();

        [MenuItem("Tools/AbilityKit/示例/MOBA/特效/检查已发布特效模板")]
        public static void Open() => GetWindow<MobaPresentationTemplateInspector>("VFX Templates");

        internal static void OpenForTemplate(int templateId)
        {
            var window = GetWindow<MobaPresentationTemplateInspector>("VFX Templates");
            window._mode = 0;
            window._followTimeline = false;
            window._requestedTemplate = templateId;
            window.Reload();
            window.Focus();
        }

        private void OnEnable() => Reload();

        private void OnInspectorUpdate()
        {
            if (_followTimeline) ReadTimelineSelection();
            if (_followTimeline || _mode == 1) Repaint();
        }

        private void OnSelectionChange()
        {
            var selected = Selection.activeGameObject;
            if (selected != null && selected.GetComponentInParent<UnityPresentationInstanceState>() != null)
            {
                _instance = selected;
                _mode = 1;
            }
            Repaint();
        }

        private void ReadTimelineSelection()
        {
            if (!(NBC.ActionEditor.App.FistSelect is PlayParticle clip))
            {
                _selectionMessage = "ActionEditor 当前未选中 PlayParticle 片段。";
                return;
            }
            var index = Array.FindIndex(_templates, template => template.Id == clip.presentationTemplateId);
            if (index < 0)
            {
                _selectionMessage = "选中片段的表现模板未配置或未发布：" + clip.presentationTemplateId;
                return;
            }
            _selected = index;
            _requestedTemplate = 0;
            _selectionMessage = "ActionEditor 选中模板：" + clip.presentationTemplateId + "；来源对象与倍率使用下方预览输入。";
        }

        internal static void LoadPublished(out PresentationTemplateDTO[] templates, out VfxDTO[] assets)
        {
            var templateFile = Resources.Load<TextAsset>(MobaExplainPublishedContent.Presentation);
            var assetFile = Resources.Load<TextAsset>(MobaExplainPublishedContent.Vfx);
            templates = (templateFile != null ? JsonUtility.FromJson<Templates>("{\"Items\":" + templateFile.text + "}")?.Items : null)
                ?? Array.Empty<PresentationTemplateDTO>();
            assets = (assetFile != null ? JsonUtility.FromJson<Assets>("{\"Items\":" + assetFile.text + "}")?.Items : null)
                ?? Array.Empty<VfxDTO>();
        }

        private void Reload()
        {
            LoadPublished(out _templates, out _assets);
            _labels = Array.ConvertAll(_templates, template => template.Id + "  " + template.Name);
            if (_requestedTemplate > 0)
            {
                _selected = Array.FindIndex(_templates, template => template.Id == _requestedTemplate);
                _selectionMessage = _selected >= 0 ? $"技能管线选中模板：#{_requestedTemplate}（已发布）"
                    : $"特效模板 #{_requestedTemplate} 未发布或不存在。";
            }
            else _selected = Mathf.Clamp(_selected, 0, Math.Max(0, _templates.Length - 1));
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("只读检查已发布配置。修改 T-特效表.xlsx 后运行 export_pipeline.py --apply，再刷新本窗口。", MessageType.Info);
            if (GUILayout.Button("刷新已发布模板")) Reload();
            _mode = GUILayout.Toolbar(_mode, new[] { "模板估算", "运行时实例" });
            if (_mode == 1) { InspectRuntime(); return; }
            _followTimeline = EditorGUILayout.Toggle("跟随 ActionEditor 选择", _followTimeline);
            if (GUILayout.Button("读取 ActionEditor 选中片段")) ReadTimelineSelection();
            if (!string.IsNullOrEmpty(_selectionMessage)) EditorGUILayout.HelpBox(_selectionMessage, MessageType.Info);
            if (_templates.Length == 0) return;
            var selected = EditorGUILayout.Popup("模板", _selected, _labels);
            if (selected != _selected)
            {
                _selected = selected;
                _requestedTemplate = 0;
                _selectionMessage = null;
            }
            if (_selected < 0) return;
            _actor = (GameObject)EditorGUILayout.ObjectField("预览来源对象", _actor, typeof(GameObject), true);
            _cueScale = EditorGUILayout.FloatField("本次播放倍率", _cueScale);
            _sourceScale = EditorGUILayout.Vector3Field("来源倍率合成值", _sourceScale);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            Inspect(_templates[_selected]);
            EditorGUILayout.EndScrollView();
        }

        private void InspectRuntime()
        {
            _instance = (GameObject)EditorGUILayout.ObjectField("表现实例 / 模型", _instance, typeof(GameObject), true);
            if (GUILayout.Button("读取场景当前选择")) _instance = Selection.activeGameObject;
            if (_instance == null) return;
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            var state = _instance.GetComponentInParent<UnityPresentationInstanceState>();
            if (state != null && state.IsBound)
            {
                var request = state.Request;
                EditorGUILayout.LabelField("后端 / 请求", state.Backend + " / " + request.LogicalKey);
                EditorGUILayout.LabelField("模板 / 资源 ID", request.TemplateId + " / " + request.AssetId);
                EditorGUILayout.LabelField("Prefab 基础缩放", state.BaseScale.ToString("F3"));
                EditorGUILayout.LabelField("已解析请求尺寸倍率", request.Scale.ToString("G6"));
                EditorGUILayout.LabelField("Radius 尺寸倍率", request.Radius > 0 ? request.Radius.ToString("G6") : "1 (未配置)");
                EditorGUILayout.LabelField("父缩放 / 偏移", request.ParentScaleMode + " / " + request.Attachment.OffsetSpace);
                using (new EditorGUI.DisabledScope(true)) EditorGUILayout.ObjectField("有效挂点", state.AttachmentTarget, typeof(Transform), true);
                EditorGUILayout.LabelField("最近来源世界缩放", state.LastTargetScale.ToString("F3"));
                EditorGUILayout.LabelField("脱离 / 排空", state.IsDetached + " / " + state.IsStopping);
                EditorGUILayout.LabelField("抽象排序", request.Ordering.Mode + " / " + request.Ordering.Priority);
                DrawSources(state.Sources, PresentationScaleChannel.Vfx | PresentationScaleChannel.Cue);
                EditorGUILayout.HelpBox(state.RequestScaleInSources
                    ? "请求倍率和 Radius 已在 cue.request / cue.radius 来源中，只计入一次。"
                    : "此账本列出后端来源；请求倍率和 Radius 在账本外各计入一次。", MessageType.Info);
                DrawActualTransform(state.transform);
            }
            else
            {
                var scales = _instance.GetComponentInParent<BattlePresentationScaleState>();
                if (scales != null)
                {
                    EditorGUILayout.LabelField("模型基础缩放", scales.BaseModelScale.ToString("F3"));
                    EditorGUILayout.LabelField("逻辑实体缩放", scales.LogicalEntityScale.ToString("F3"));
                    DrawSources(scales.Sources, PresentationScaleChannel.Avatar | PresentationScaleChannel.Model);
                    DrawActualTransform(scales.transform);
                }
                else EditorGUILayout.HelpBox("所选对象没有已绑定的表现实例或模型缩放账本。", MessageType.Info);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawSources(PresentationScaleResolver resolver, PresentationScaleChannel channels)
        {
            resolver.CopySources(_sourceSnapshot);
            EditorGUILayout.LabelField("实际尺寸来源账本", _sourceSnapshot.Count + " 项");
            foreach (var source in _sourceSnapshot)
            {
                var applies = (source.Channels & channels) != 0;
                EditorGUILayout.LabelField(source.SourceId + (applies ? "" : " [通道不适用]"),
                    new Vector3(source.Multiplier.X, source.Multiplier.Y, source.Multiplier.Z).ToString("G6") +
                    " / " + source.Mode + " / P" + source.Priority + " / " + source.Channels);
            }
            var effective = resolver.Resolve(channels, PresentationVector3.One);
            EditorGUILayout.LabelField("账本有效合成倍率", new Vector3(effective.X, effective.Y, effective.Z).ToString("G6"));
        }

        private static void DrawActualTransform(Transform visual)
        {
            EditorGUILayout.LabelField("实际世界位置", visual.position.ToString("F3"));
            EditorGUILayout.LabelField("实际局部缩放", visual.localScale.ToString("F3"));
            EditorGUILayout.LabelField("实际世界缩放", visual.lossyScale.ToString("F3"));
        }

        private void Inspect(PresentationTemplateDTO template)
        {
            var assetId = template.AssetId > 0 ? template.AssetId : template.Id;
            var asset = Array.Find(_assets, item => item != null && item.Id == assetId);
            if (asset == null)
            {
                EditorGUILayout.HelpBox("找不到特效资源 ID: " + assetId, MessageType.Error);
                return;
            }
            var resource = !string.IsNullOrWhiteSpace(template.ResourceKey) ? template.ResourceKey :
                !string.IsNullOrWhiteSpace(asset.ResourceKey) ? asset.ResourceKey : asset.Resource;
            EditorGUILayout.LabelField("资源", resource ?? string.Empty);
            var prefab = Resources.Load<GameObject>(resource ?? string.Empty);
            using (new EditorGUI.DisabledScope(true)) EditorGUILayout.ObjectField("Prefab", prefab, typeof(GameObject), false);
            if (prefab == null) EditorGUILayout.HelpBox("资源无法通过 Resources 加载。", MessageType.Error);
            var target = _actor != null ? _actor.transform : null;
            if (target != null && !string.IsNullOrEmpty(template.Socket))
            {
                var socket = target.Find(template.Socket);
                if (socket != null) target = socket;
                else EditorGUILayout.HelpBox("挂点缺失，运行时回退到来源根节点。", MessageType.Warning);
            }
            if (template.AttachMode == 0) target = null;
            EditorGUILayout.LabelField("有效目标", target != null ? target.name : template.AttachMode == 0 ? "World" : "等待来源解析");
            EditorGUILayout.LabelField("持续跟随", (template.AttachMode != 0 && template.Follow).ToString());
            EditorGUILayout.LabelField("偏移空间", ((PresentationOffsetSpace)template.OffsetSpace).ToString());
            EditorGUILayout.LabelField("父缩放", ((PresentationParentScaleMode)template.ParentScaleMode).ToString());
            var offset = new Vector3(template.OffsetX, template.OffsetY, template.OffsetZ);
            if (target != null)
            {
                var position = template.OffsetSpace == (int)PresentationOffsetSpace.World ? target.position + offset : target.TransformPoint(offset);
                EditorGUILayout.LabelField("预计世界位置", position.ToString("F3"));
            }
            var scale = Vector3.Scale(prefab != null ? prefab.transform.localScale : Vector3.one, _sourceScale) *
                (template.Scale > 0 ? template.Scale : 1f) * (_cueScale > 0 ? _cueScale : 1f) *
                (template.Radius > 0 ? template.Radius : 1f);
            if (template.Follow && target != null && template.ParentScaleMode == (int)PresentationParentScaleMode.Inherit)
                scale = Vector3.Scale(scale, target.lossyScale);
            EditorGUILayout.LabelField("预计世界缩放", scale.ToString("F3"));
            EditorGUILayout.LabelField("抽象排序", ((PresentationOrderingMode)template.OrderingMode) + " / " + template.OrderingPriority);
            EditorGUILayout.HelpBox("最终渲染顺序由当前排序适配器解释。此窗口不绑定 Layer、Order 或深度实现。缩放显示为常见均匀父缩放下的估计。", MessageType.Info);
            var policy = MobaPresentationTemplateResolver.ResolveLifecycle(template);
            EditorGUILayout.LabelField("堆叠 / 停止", policy.Stack + " / " + policy.Stop);
            EditorGUILayout.LabelField("目标丢失 / 完成", policy.TargetLoss + " / " + policy.Completion);
            EditorGUILayout.LabelField("排空上限", policy.EffectiveStopGraceMs + " ms (unscaled)");
            var duration = template.DefaultDurationMs > 0 ? template.DefaultDurationMs : asset.DurationMs;
            EditorGUILayout.LabelField("默认时长", duration + " ms");
            if (prefab != null)
            {
                var particles = prefab.GetComponentsInChildren<ParticleSystem>(true).Length;
                var directors = prefab.GetComponentsInChildren<PlayableDirector>(true).Length;
                if (policy.Stop == PresentationStopPolicy.Drain && particles == 0)
                    EditorGUILayout.HelpBox("默认 Unity 适配器不支持此资源排空，停止时立即回收。", MessageType.Warning);
                if (policy.Completion == PresentationCompletionPolicy.ResourceOrDuration && particles == 0 && directors == 0)
                    EditorGUILayout.HelpBox("默认适配器无法检测资源完成，使用配置时长。", MessageType.Warning);
            }
            if (policy.Completion != PresentationCompletionPolicy.Manual && duration <= 0)
                EditorGUILayout.HelpBox("无正时长兜底；若资源无法完成，需要显式停止。", MessageType.Warning);
        }
    }

    /// <summary>
    /// 在 MOBA 时间轴编辑已发布模板的引用，不编辑模板或预制体本身。
    /// </summary>
    [CustomInspectors(typeof(PlayParticle))]
    public sealed class MobaTimelineVfxInspector : ActionClipInspector<PlayParticle>
    {
        private PresentationTemplateDTO[] _templates;
        private MobaPresentationTemplateResolver _resolver;
        private readonly AdvancedDropdownState _pickerState = new AdvancedDropdownState();

        /// <summary>
        /// MOBA 导出时间轴与已有模板引用使用编号界面，通用粒子保持原有编辑方式。
        /// </summary>
        public override void OnInspectorGUI()
        {
            if (!UsesTemplateInspector(App.AssetData, action))
            {
                base.OnInspectorGUI();
                return;
            }

            ShowCommonInspector(showBaseInspector: false);
            if (_templates == null) Reload();
            EditorGUILayout.LabelField("表现层 · 到点播放特效", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                var id = EditorGUILayout.DelayedIntField("特效模板编号", action.presentationTemplateId);
                if (id != action.presentationTemplateId) SetTemplate(Mathf.Max(0, id));
                var button = GUILayoutUtility.GetRect(62, EditorGUIUtility.singleLineHeight, GUILayout.Width(62));
                if (GUI.Button(button, "搜索…")) ShowPicker(button);
            }

            DrawBinding();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("打开特效配置表")) MobaExplainWorkbenchTools.OpenPresentationWorkbook();
                if (GUILayout.Button("刷新已发布配置和预览"))
                {
                    AssetDatabase.ImportAsset(MobaExplainPublishedContent.PublishedPath(MobaExplainPublishedContent.Presentation),
                        ImportAssetOptions.ForceSynchronousImport);
                    AssetDatabase.ImportAsset(MobaExplainPublishedContent.PublishedPath(MobaExplainPublishedContent.Vfx),
                        ImportAssetOptions.ForceSynchronousImport);
                    Reload();
                    Resample();
                }
            }
            EditorGUILayout.HelpBox("时间轴决定何时播放；模板及资源表决定播放什么。拖动时间轴只预览特效，不执行战斗逻辑。",
                MessageType.Info);
        }

        internal static bool UsesTemplateInspector(Asset asset, PlayParticle clip) =>
            clip.presentationTemplateId > 0 || asset is SkillAsset { exportMobaRuntime: true };

        internal static void BindTemplate(PlayParticle clip, int id)
        {
            clip.presentationTemplateId = id;
            clip.resourceKey = string.Empty;
            clip.resPath = string.Empty;
            clip.scale = false;
        }

        private void SetTemplate(int id)
        {
            BindTemplate(action, id);
            Resample();
        }

        private static void Resample()
        {
            var player = AssetPlayer.Inst;
            player.InitializePreviewPointers();
            player.Sample();
            App.Repaint();
            SceneView.RepaintAll();
        }

        private void Reload()
        {
            MobaPresentationTemplateInspector.LoadPublished(out _templates, out var assets);
            _resolver = new MobaPresentationTemplateResolver(_templates, assets);
        }

        private void ShowPicker(Rect anchor)
        {
            var entries = _templates.Where(template => template != null && template.Id > 0)
                .OrderBy(template => template.Id)
                .Select(template => new MobaBattleScenarioConfigEntry(template.Id, template.Name,
                    MobaBattleScenarioConfigKind.PresentationTemplate, "已发布特效模板"))
                .ToArray();
            var clip = action;
            var asset = App.AssetData;
            new MobaBattleScenarioConfigDropdown(_pickerState, "选择特效模板", entries, entry =>
            {
                if (App.AssetData == asset && App.FistSelect == clip) SetTemplate(entry.Id);
            }).Show(anchor);
        }

        private void DrawBinding()
        {
            var id = action.presentationTemplateId;
            if (id <= 0)
            {
                var hasLegacy = !string.IsNullOrWhiteSpace(action.resourceKey) || !string.IsNullOrWhiteSpace(action.resPath);
                EditorGUILayout.HelpBox(hasLegacy ? "此片段仍在使用旧资源路径。请选择模板编号迁移；旧路径仅保留兼容。" :
                    "请选择特效模板编号；特效预制体在特效表中维护。", hasLegacy ? MessageType.Warning : MessageType.Error);
                return;
            }

            var template = Array.Find(_templates, item => item != null && item.Id == id);
            if (template == null)
            {
                EditorGUILayout.HelpBox($"找不到已发布的特效模板 #{id}。请检查编号，或发布特效表后刷新。", MessageType.Error);
                return;
            }

            var assetId = template.AssetId > 0 ? template.AssetId : template.Id;
            EditorGUILayout.LabelField("模板名称", string.IsNullOrWhiteSpace(template.Name) ? "—" : template.Name);
            EditorGUILayout.LabelField("VFX 资源编号", assetId.ToString());
            if (!_resolver.TryCreateRequest(id, "timeline:1:actioneditor.inspector", 1,
                    Mathf.RoundToInt(action.Length * 1000f), 0f, out var request))
            {
                EditorGUILayout.HelpBox($"VFX 资源 #{assetId} 未发布或未配置有效资源路径。", MessageType.Error);
                return;
            }

            EditorGUILayout.SelectableLabel(request.ResourceKey, EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
            var prefab = Resources.Load<GameObject>(request.ResourceKey);
            if (prefab == null) EditorGUILayout.HelpBox("已发布资源路径下找不到可预览的 Prefab。", MessageType.Error);
            else if (GUILayout.Button("定位资源 Prefab（只读引用）")) EditorGUIUtility.PingObject(prefab);
        }
    }
}
#endif
