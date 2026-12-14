#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Demo.Moba.View.Config;
using Newtonsoft.Json.Linq;
using Sirenix.Utilities.Editor;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    public sealed class MobaCharacterAnimationSyncWindow : EditorWindow
    {
        private int _entityCode;
        private int _modelId;
        private bool _modelMode = true;
        private Vector2 _scroll;
        private Vector2 _detailScroll;
        private MobaCharacterAnimationSync.Row _active;
        private MobaAnimationClipPreview _preview;
        private string _previewError;
        private bool _addingClip;
        private AnimationClip _draftClip;
        private MobaCharacterAnimationSync.StateInfo _draftState;
        private int _draftLayer;
        private string _draftStateName;
        private string _draftKey;
        private bool _advanced;
        private MobaCharacterAnimationSync.ScanResult _scan;
        private string _message;
        private bool _failed;
        private string _search = string.Empty;
        private string _focusedKey;
        private int _filter;
        private bool _edited;
        private GUIStyle _actionRowStyle;
        private GUIStyle _activeActionRowStyle;
        private GUIStyle _actionStatusStyle;
        private MobaCharacterAnimationReferences.Entry[] _references = Array.Empty<MobaCharacterAnimationReferences.Entry>();
        private string _referenceError;

        private void OnDisable() => ReleasePreview();
        private void OnLostFocus() => _preview?.Pause();
        private void Update()
        {
            if (_preview?.IsPlaying == true) Repaint();
        }

        private void ReleasePreview()
        {
            _preview?.Dispose();
            _preview = null;
            _previewError = null;
        }

        private void SelectRow(MobaCharacterAnimationSync.Row row)
        {
            if (ReferenceEquals(_active, row)) return;
            _active = row;
            _detailScroll = Vector2.zero;
            ReleasePreview();
        }

        [MenuItem("Window/AbilityKit/MOBA 角色动画同步")]
        public static void Open() => OpenForEntity(0);

        public static void OpenForEntity(int entityCode)
        {
            var window = GetWindow<MobaCharacterAnimationSyncWindow>();
            if (!window.ConfirmDiscard()) return;
            window._modelMode = true;
            window._entityCode = entityCode;
            if (entityCode > 0) window._modelId = MobaCharacterAnimationSync.ModelForEntity(entityCode);
            window.ShowSelection();
        }

        public static void OpenForModel(int modelId) => OpenForModel(modelId, null);

        internal static void OpenForModel(int modelId, string actionKey)
        {
            if (modelId <= 0) throw new ArgumentOutOfRangeException(nameof(modelId));
            var window = GetWindow<MobaCharacterAnimationSyncWindow>();
            if (window._modelMode && window._modelId == modelId && window._scan != null && actionKey != null)
            {
                if (window._addingClip && !window.ConfirmDiscard()) return;
                if (window._addingClip) window.CloseClipDraft();
                window.FocusAction(actionKey);
                window.Focus();
                return;
            }
            if (!window.ConfirmDiscard()) return;
            window._modelMode = true;
            window._modelId = modelId;
            window._entityCode = 0;
            window.ShowSelection();
            if (actionKey != null)
            {
                window.FocusAction(actionKey);
                window.Run(window.Scan);
            }
        }

        private void ShowSelection()
        {
            titleContent = new GUIContent("角色动画同步");
            minSize = new Vector2(900, 550);
            ClearScan();
            Show();
            Focus();
        }

        private void FocusAction(string key)
        {
            _focusedKey = key;
            _search = key ?? string.Empty;
            _filter = 0;
            _scroll = Vector2.zero;
            SelectRow(_scan?.Rows.FirstOrDefault(row => row.Target.Value<string>("animationKey") == key));
            Repaint();
        }

        private bool ConfirmDiscard() => (!_edited && !_draftClip) || EditorUtility.DisplayDialog("更换动画编辑目标",
            "当前有未导出的动作修改或素材草稿。是否放弃这些修改？已保存的 Animator 修改不会撤销。", "放弃并继续", "取消");

        private void ClearScan()
        {
            CloseClipDraft();
            _scan = null;
            _edited = false;
            _message = null;
            FocusAction(null);
        }

        private void OnGUI()
        {
            SirenixEditorGUI.Title("角色动作目录", "选模型 → 预览动作 → 命名 → 导出", TextAlignment.Left, true, true);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var currentId = _modelMode ? _modelId : _entityCode;
                var nextId = EditorGUILayout.DelayedIntField(_modelMode ? "模型 ID" : "角色 ID（0=全部）", currentId, GUILayout.Width(240));
                if (nextId != currentId && ConfirmDiscard())
                {
                    if (_modelMode) _modelId = nextId;
                    else _entityCode = nextId;
                    ClearScan();
                }
                if (_modelMode && GUILayout.Button("选择模型", EditorStyles.toolbarButton)) Run(() =>
                {
                    var menu = new GenericMenu();
                    foreach (var model in MobaCharacterAnimationSync.ConfiguredModels())
                    {
                        var modelId = model.Value<int>("Id");
                        menu.AddItem(new GUIContent(modelId + " " + model.Value<string>("Name")), modelId == _modelId,
                            () => { if (modelId != _modelId && ConfirmDiscard()) { _modelId = modelId; ClearScan(); } });
                    }
                    menu.ShowAsContext();
                });
                if (GUILayout.Button("扫描 / 预览差异", EditorStyles.toolbarButton) && ConfirmDiscard()) Run(Scan);
                using (new EditorGUI.DisabledScope(!_modelMode || _modelId <= 0 || _addingClip))
                    if (GUILayout.Button("＋ 添加动作资源", EditorStyles.toolbarButton)) Run(OpenClipDraft);
                using (new EditorGUI.DisabledScope(_addingClip || _scan == null || _scan.Errors.Count > 0 ||
                           !_scan.Rows.Any(row => row.Selected) || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (GUILayout.Button("应用选中差异", EditorStyles.toolbarButton)) Apply(false);
                    if (GUILayout.Button("同步并发布", EditorStyles.toolbarButton)) Apply(true);
                }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(_advanced ? "收起高级" : "高级", EditorStyles.toolbarButton)) _advanced = !_advanced;
            }
            if (_advanced)
            {
                var modelMode = GUILayout.Toolbar(_modelMode ? 0 : 1, new[] { "模型动作目录", "旧状态节点（兼容维护）" }) == 0;
                if (modelMode != _modelMode && ConfirmDiscard()) { _modelMode = modelMode; ClearScan(); }
                var python = EditorPrefs.GetString(MobaCharacterAnimationSync.PythonPreference, "python");
                var nextPython = EditorGUILayout.TextField("Python 可执行文件", python);
                if (nextPython != python) EditorPrefs.SetString(MobaCharacterAnimationSync.PythonPreference, nextPython);
                if (GUILayout.Button("检查已绑定动画漂移")) Run(MobaCharacterAnimationSync.Check);
                EditorGUILayout.SelectableLabel(MobaCharacterAnimationSync.ReportDirectory, GUILayout.Height(19));
            }
            if (!_modelMode) EditorGUILayout.HelpBox("旧状态节点维护模式；新动作请使用模型动作目录。", MessageType.Info);
            if (!string.IsNullOrEmpty(_message)) EditorGUILayout.HelpBox(_message, _failed ? MessageType.Error : MessageType.Info);
            if (_scan == null)
            {
                EditorGUILayout.HelpBox("选择模型后扫描；点击动作可先播放或拖动进度，再登记动作键。", MessageType.Info);
                return;
            }
            if (_addingClip)
            {
                using (var details = new EditorGUILayout.ScrollViewScope(_detailScroll))
                {
                    _detailScroll = details.scrollPosition;
                    DrawClipDraft();
                }
                return;
            }
            EditorGUILayout.LabelField($"动作 {_scan.Rows.Count}；引用错误 {_scan.Rows.Count(row => row.Error != null)}；" +
                $"配置差异 {_scan.Rows.Count(row => row.Changed)}；未登记 {_scan.Rows.Count(IsUnregistered)}；" +
                $"已选 {_scan.Rows.Count(row => row.Selected)}（含筛选隐藏项）");
            using (new EditorGUILayout.HorizontalScope())
            {
                var search = EditorGUILayout.TextField("查找动作 / State / Clip", _search);
                if (search != _search) { _search = search; _focusedKey = null; _scroll = Vector2.zero; }
                _filter = EditorGUILayout.Popup(_filter, new[] { "全部动作", "配置有差异", "未登记", "有告警或错误", "已选" }, GUILayout.Width(140));
                if (GUILayout.Button("清除筛选", GUILayout.Width(72))) FocusAction(null);
            }
            var visible = _scan.Rows.Where(MatchesFilter).ToArray();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("选中可见无告警差异")) SetSelection(visible, row => (row.Changed || !row.Bound) && row.Error == null && row.Warnings.Count == 0);
                if (_advanced && GUILayout.Button("选中可见可解析项（含告警）")) SetSelection(visible, row => row.Error == null);
                if (GUILayout.Button("取消全选")) SetSelection(_scan.Rows, _ => false);
                if (_modelMode && GUILayout.Button("刷新状态引用")) LoadReferences();
            }
            if (_referenceError != null) EditorGUILayout.HelpBox(_referenceError, MessageType.Warning);
            if (visible.Length == 0) EditorGUILayout.HelpBox("没有匹配动作。可清除筛选，或确认动作键已登记到当前模型。", MessageType.Info);
            foreach (var error in _scan.Errors) EditorGUILayout.HelpBox(error, MessageType.Error);
            if (!visible.Contains(_active)) SelectRow(visible.FirstOrDefault());
            using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true)))
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(Mathf.Clamp(position.width * .32f, 310f, 480f))))
                {
                    EditorGUILayout.LabelField($"动作列表  ·  {visible.Length}", EditorStyles.boldLabel);
                    using (var list = new EditorGUILayout.ScrollViewScope(_scroll))
                    {
                        _scroll = list.scrollPosition;
                        foreach (var row in visible) DrawListRow(row);
                    }
                }
                using (var details = new EditorGUILayout.ScrollViewScope(_detailScroll, GUILayout.ExpandWidth(true)))
                {
                    _detailScroll = details.scrollPosition;
                    if (_active != null) DrawDetails(_active);
                }
            }
        }

        private void OpenClipDraft()
        {
            if (_scan == null) Scan();
            if (_scan.Model == null || _scan.Errors.Count > 0)
                throw new InvalidOperationException("请先扫描并修复当前模型的配置错误。");
            _addingClip = true;
            _detailScroll = Vector2.zero;
            ReleasePreview();
        }

        private void CloseClipDraft()
        {
            if (!_addingClip) return;
            _addingClip = false;
            _draftClip = null;
            _draftState = null;
            _detailScroll = Vector2.zero;
            ReleasePreview();
        }

        private void SetDraftClip(AnimationClip clip)
        {
            _draftClip = clip;
            _draftState = clip != null ? _scan.ModelStates.FirstOrDefault(state => state.Clip == clip) : null;
            _draftLayer = 0;
            _draftStateName = clip != null ? clip.name : string.Empty;
            _draftKey = _draftStateName;
            ReleasePreview();
            Repaint();
        }

        private void DrawClipDraft()
        {
            SirenixEditorGUI.Title("添加动作资源", $"模型 {_scan.ModelId} · {_scan.Model.name}", TextAlignment.Left, true, true);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("01  选择素材并预览", EditorStyles.boldLabel);
                var clip = (AnimationClip)EditorGUILayout.ObjectField("动作 Clip", _draftClip, typeof(AnimationClip), false);
                if (clip != _draftClip) SetDraftClip(clip);
                DrawClipDropZone();
                if (_draftClip != null) DrawPreview(_scan.Model, _draftClip);
            }
            if (_draftClip != null)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("02  选择 Animator State · 命名", EditorStyles.boldLabel);
                    var choices = _scan.ModelStates.Where(state => state.Clip == _draftClip || state.State.motion == null).ToArray();
                    var labels = new[] { "新建 State（不添加转换）" }.Concat(choices.Select(state =>
                        state.FullName + (state.Clip == _draftClip ? "  ·  已引用此 Clip" : "  ·  空 Motion"))).ToArray();
                    int index = EditorGUILayout.Popup("接入方式", Array.IndexOf(choices, _draftState) + 1, labels);
                    _draftState = index > 0 ? choices[index - 1] : null;
                    if (_draftState == null)
                    {
                        _draftLayer = EditorGUILayout.Popup("目标 Layer", _draftLayer, _scan.Controller.layers.Select(layer => layer.name).ToArray());
                        _draftStateName = EditorGUILayout.TextField("Animator State 名", _draftStateName);
                    }
                    var registered = _draftState == null ? null : MobaCharacterAnimationSync.RegisteredModelActions(_scan, _draftState).FirstOrDefault();
                    if (registered == null) _draftKey = EditorGUILayout.TextField("动作名（稳定键）", _draftKey);
                    else EditorGUILayout.LabelField("沿用已登记动作名", registered.Target.Value<string>("animationKey"));
                    var key = registered?.Target.Value<string>("animationKey") ?? _draftKey;
                    var error = MobaCharacterAnimationSync.ModelClipError(_draftClip) ??
                        MobaCharacterAnimationSync.ModelActionError(_scan, _draftState, _draftLayer, _draftStateName, key);
                    if (error != null) EditorGUILayout.HelpBox(error, MessageType.Warning);
                    if (_edited) EditorGUILayout.HelpBox("请返回动作列表，先应用当前导出队列或重新扫描，再确认接入。素材预览不受影响。", MessageType.Info);
                    EditorGUILayout.HelpBox("确认接入只保存所选 Controller 的 State 和 Clip 引用，并将动作加入队列；不会添加转换或写表。已有 Motion 不会被覆盖。", MessageType.Info);
                    using (new EditorGUI.DisabledScope(error != null || _edited || EditorApplication.isPlayingOrWillChangePlaymode))
                        if (GUILayout.Button("确认接入并加入导出队列", GUILayout.Height(28))) ConfirmAttachClip(key);
                }
            }
            if (GUILayout.Button("返回动作列表", GUILayout.Width(112)))
            {
                CloseClipDraft();
                GUIUtility.ExitGUI();
            }
        }

        private void DrawClipDropZone()
        {
            var drop = GUILayoutUtility.GetRect(new GUIContent("从 Project 拖入 .anim、Clip 或包含动画的 FBX"),
                EditorStyles.helpBox, GUILayout.ExpandWidth(true), GUILayout.Height(24));
            GUI.Box(drop, "从 Project 拖入 .anim、Clip 或包含动画的 FBX", EditorStyles.helpBox);
            var input = Event.current;
            if (!drop.Contains(input.mousePosition) || (input.type != EventType.DragUpdated && input.type != EventType.DragPerform)) return;
            var clips = DragAndDrop.objectReferences.SelectMany(asset => asset is AnimationClip animation
                    ? new[] { animation } : asset == null ? Array.Empty<AnimationClip>() :
                    AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(asset)).OfType<AnimationClip>())
                .Where(clip => !clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase))
                .Distinct().ToArray();
            DragAndDrop.visualMode = clips.Length > 0 ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
            if (input.type == EventType.DragPerform && clips.Length > 0)
            {
                DragAndDrop.AcceptDrag();
                if (clips.Length == 1) SetDraftClip(clips[0]);
                else
                {
                    var menu = new GenericMenu();
                    foreach (var clip in clips)
                    {
                        var label = clip.name + "   ·   " + System.IO.Path.GetFileName(AssetDatabase.GetAssetPath(clip));
                        menu.AddItem(new GUIContent(label.Replace('/', '∕')), false, () => { if (_addingClip) SetDraftClip(clip); });
                    }
                    menu.ShowAsContext();
                }
            }
            input.Use();
        }

        private void ConfirmAttachClip(string key)
        {
            if (_draftState?.Clip != _draftClip)
            {
                var path = AssetDatabase.GetAssetPath(_scan.Controller);
                if (!EditorUtility.DisplayDialog("确认保存 Animator State",
                        $"{path}\n\n接入「{_draftClip.name}」，动作键「{key}」。" +
                        "这会保存 Controller；若其他模型共享该 Controller，它们也会看到这项修改。不会写动作表。",
                        "保存并加入队列", "取消")) return;
            }
            Run(() =>
            {
                var result = MobaCharacterAnimationSync.StageModelClip(_scan, _draftClip, _draftState, _draftLayer, _draftStateName, key);
                _scan = result.Scan;
                CloseClipDraft();
                foreach (var row in _scan.Rows) row.Selected = ReferenceEquals(row, result.Row);
                FocusAction(result.Row.Target.Value<string>("animationKey"));
                _edited = true;
                GUI.FocusControl(null);
            });
            GUIUtility.ExitGUI();
        }

        private void DrawListRow(MobaCharacterAnimationSync.Row row)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(row.Error != null))
                {
                    var selected = EditorGUILayout.Toggle(row.Selected, GUILayout.Width(16));
                    if (selected != row.Selected) { row.Selected = selected; _edited = true; }
                }
                var caption = _modelMode ? row.Target.Value<string>("animationKey") : row.Label;
                var status = Status(row) + (row.Warnings.Count != 0 ? " · 时序复核" : "");
                var tooltip = $"{caption}\n{status}";
                var buttonStyle = ReferenceEquals(row, _active)
                    ? _activeActionRowStyle ??= CreateActionRowStyle(EditorStyles.miniButtonMid)
                    : _actionRowStyle ??= CreateActionRowStyle(EditorStyles.miniButton);
                using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true)))
                {
                    if (GUILayout.Button(new GUIContent(caption, tooltip), buttonStyle, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true)))
                        SelectRow(row);
                    _actionStatusStyle ??= new GUIStyle(EditorStyles.miniLabel)
                    {
                        fixedHeight = 0,
                        padding = new RectOffset(7, 0, 0, 0),
                    };
                    EditorGUILayout.LabelField(new GUIContent(status, tooltip), _actionStatusStyle);
                }
            }
        }

        private static GUIStyle CreateActionRowStyle(GUIStyle template) => new GUIStyle(template)
        {
            fixedHeight = 0,
            alignment = TextAnchor.MiddleLeft,
            wordWrap = true,
            clipping = TextClipping.Clip,
            padding = new RectOffset(7, 5, 4, 4),
        };

        private bool IsUnregistered(MobaCharacterAnimationSync.Row row) => _modelMode ? row.Before.Count == 0 : !row.Bound;

        private string Status(MobaCharacterAnimationSync.Row row) => row.Error != null ? "引用错误" :
            IsUnregistered(row) ? "未登记" : !row.Bound ? "待绑定" : row.Changed ? "需要同步" : "已同步";

        private void DrawDetails(MobaCharacterAnimationSync.Row row)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                    EditorGUILayout.LabelField("01  动作预览", EditorStyles.boldLabel);
                    var current = row.State == null ? 0 : row.Choices.IndexOf(row.State) + 1;
                    var labels = new[] { "请选择正式 Animator State" }.Concat(row.Choices.Select(state => state.Label)).ToArray();
                    var selected = EditorGUILayout.Popup("Animator State", current, labels);
                    if (selected != current)
                    {
                        _edited = true;
                        row.Selected = false;
                        ReleasePreview();
                        if (selected > 0) MobaCharacterAnimationSync.Select(_scan, row, row.Choices[selected - 1]);
                        else { row.State = null; row.After = null; row.Error = "请选择正式 Animator State。"; }
                        MobaCharacterAnimationSync.WriteReport(_scan);
                    }
                    DrawPreview(row.State);
            }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                    EditorGUILayout.LabelField("02  命名与导出  ·  " + Status(row), EditorStyles.boldLabel);
                    if (_modelMode)
                    {
                        using (new EditorGUI.DisabledScope(row.Before.Count > 0))
                        {
                            var key = row.Target.Value<string>("animationKey");
                            var nextKey = EditorGUILayout.DelayedTextField("动作名（稳定键）", key);
                            if (key != nextKey)
                            {
                                row.Target["animationKey"] = nextKey;
                                if (_focusedKey == key) _focusedKey = _search = nextKey;
                                _edited = true;
                            }
                        }
                        using (new EditorGUI.DisabledScope(row.Before.Count == 0 || row.Error != null))
                            if (GUILayout.Button("复制 play 引用（loop 按状态需求配置）", GUILayout.Width(310)))
                                EditorGUIUtility.systemCopyBuffer = new Newtonsoft.Json.Linq.JObject {
                                    ["id"] = "pose.play", ["type"] = "play", ["modelId"] = _scan.ModelId,
                                    ["animationKey"] = row.Target.Value<string>("animationKey"), ["loop"] = false
                                }.ToString(Newtonsoft.Json.Formatting.None);
                    }
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUI.DisabledScope(row.Error != null))
                            if (GUILayout.Button(row.Selected ? "从导出队列移除" : "加入导出队列", GUILayout.Width(140)))
                            { row.Selected = !row.Selected; _edited = true; }
                        GUILayout.Label("应用后只写现有配置源；不会重命名 Unity 资源。", EditorStyles.miniLabel);
                    }
                    if (row.After != null)
                    {
                        DrawMetadataChanges(row);
                        var clip = row.State.Clip;
                        var frames = row.After.Value<int>("frameCount");
                        var rate = row.After.Value<double>("frameRate");
                        var timing = MobaAnimationDuration.TryCalculate(frames, rate, out var duration)
                            ? duration.Summary : "时长无效";
                        EditorGUILayout.LabelField("导出时长", $"{frames} 素材帧 / {rate} FPS · {timing}");
                        EditorGUILayout.LabelField("原始 Clip 长度", $"{clip.length:F6} 秒 / {clip.frameRate} FPS");
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            using (new EditorGUI.DisabledScope(true)) EditorGUILayout.ObjectField("正式 Clip", clip, typeof(AnimationClip), false);
                            if (GUILayout.Button("定位素材", GUILayout.Width(74))) EditorGUIUtility.PingObject(clip);
                        }
                    }
                    if (_modelMode) DrawReferences(row);
                    if (row.Error != null) EditorGUILayout.HelpBox(row.Error, MessageType.Error);
                    if (row.Warnings.Count > 0)
                    {
                        EditorGUILayout.LabelField("实际播放时序需复核", EditorStyles.boldLabel);
                        foreach (var warning in row.Warnings) EditorGUILayout.HelpBox(warning, MessageType.Warning);
                    }
            }
        }

        private static void DrawMetadataChanges(MobaCharacterAnimationSync.Row row)
        {
            if (row.Before.Count == 0) return;
            foreach (var field in row.ChangedFields())
            {
                var label = field switch { "animatorState" => "Animator State", "frameCount" => "素材帧数", "frameRate" => "素材帧率",
                    "layer" => "Layer", _ => field };
                EditorGUILayout.LabelField(label, $"{row.Before[field]}  →  {row.After[field]}", EditorStyles.wordWrappedLabel);
            }
        }

        private void DrawPreview(MobaCharacterAnimationSync.StateInfo state)
        {
            if (state?.Clip == null || state.Model == null)
            {
                EditorGUILayout.HelpBox("请选择一个可预览的独立 AnimationClip；BlendTree 或空 Motion 不支持此处采样。", MessageType.Info);
                return;
            }
            DrawPreview(state.Model, state.Clip);
        }

        private void DrawPreview(GameObject model, AnimationClip clip)
        {
            if (_previewError == null)
            {
                try
                {
                    _preview ??= new MobaAnimationClipPreview(model, clip);
                    _preview.Draw(Mathf.Clamp(position.height * .38f, 160f, 310f));
                }
                catch (ExitGUIException) { throw; }
                catch (Exception error)
                {
                    ReleasePreview();
                    _previewError = error.Message;
                    Repaint();
                }
            }
            if (_previewError != null)
            {
                EditorGUILayout.HelpBox("动作预览失败：" + _previewError, MessageType.Warning);
                if (GUILayout.Button("重试预览", GUILayout.Width(90))) ReleasePreview();
            }
        }

        private void Apply(bool publish)
        {
            var scan = _scan;
            var selected = scan.Rows.Where(row => row.Selected).ToArray();
            var hidden = selected.Where(row => !MatchesFilter(row)).ToArray();
            if (hidden.Length > 0 && !EditorUtility.DisplayDialog("确认应用隐藏动作",
                    $"本次队列包含 {hidden.Length} 个被筛选隐藏的动作：\n" + string.Join("\n", hidden.Select(row => row.Label)),
                    "包含这些动作", "取消")) return;
            if (publish)
            {
                var workbook = scan.ModelId > 0 ? "M-模型动作表.xlsx" : "M-模型表.xlsx";
                var target = scan.ModelId > 0 ? $"模型 {scan.ModelId}" :
                    scan.EntityCode > 0 ? $"角色 {scan.EntityCode} 的旧节点" : "全部角色的旧节点";
                if (!EditorUtility.DisplayDialog("同步动画并发布 MOBA 配置",
                        $"{target}：将同步选中的 {selected.Length} 个动作，更新 {workbook} 和动画绑定。\n\n" +
                        "随后运行完整 MOBA Luban 发布和校验，可能更新 Unity 与 Console 的生成配置，" +
                        "不只发布本次选中的动画。中途失败不会回滚已完成的源文件更新。",
                        "确认同步并发布", "取消")) return;
            }

            Run(() =>
            {
                MobaCharacterAnimationSync.Apply(scan, selected, publish);
                Scan();
            });
        }

        private bool MatchesFilter(MobaCharacterAnimationSync.Row row)
        {
            if (_focusedKey != null && row.Target.Value<string>("animationKey") != _focusedKey) return false;
            if (_focusedKey == null && !string.IsNullOrWhiteSpace(_search) &&
                !new[] { row.Label, row.Before.Value<string>("animatorState"), row.State?.FullName, row.State?.Clip?.name }
                    .Any(value => value != null && value.IndexOf(_search.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)) return false;
            return _filter switch
            {
                1 => row.Changed,
                2 => IsUnregistered(row),
                3 => row.Error != null || row.Warnings.Count != 0,
                4 => row.Selected,
                _ => true,
            };
        }

        private void SetSelection(IEnumerable<MobaCharacterAnimationSync.Row> rows, Func<MobaCharacterAnimationSync.Row, bool> select)
        {
            foreach (var row in rows)
            {
                var selected = select(row);
                if (row.Selected != selected) { row.Selected = selected; _edited = true; }
            }
        }

        private void DrawReferences(MobaCharacterAnimationSync.Row row)
        {
            var key = row.Target.Value<string>("animationKey");
            foreach (var reference in _references.Where(item => item.ModelId == _modelId && item.ActionKey == key))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField($"已发布引用 · {reference.Scope} · {reference.Path}", EditorStyles.wordWrappedLabel);
                    if (GUILayout.Button("定位 HFSM", GUILayout.Width(86)))
                        MobaStateMachineAuthoringWindow.OpenCharacterState(reference.Profile, reference.Path);
                }
            }
        }

        private void LoadReferences()
        {
            try { _references = MobaCharacterAnimationReferences.Load(); _referenceError = null; }
            catch (Exception error)
            {
                _references = Array.Empty<MobaCharacterAnimationReferences.Entry>();
                _referenceError = "无法读取已发布状态引用：" + error.Message;
            }
        }

        private void Scan()
        {
            var activeKey = _modelMode ? _active?.Target.Value<string>("animationKey") : null;
            _scan = _modelMode ? MobaCharacterAnimationSync.ScanModel(_modelId) : MobaCharacterAnimationSync.Scan(_entityCode);
            CloseClipDraft();
            SelectRow(_scan.Rows.FirstOrDefault(row => row.Target.Value<string>("animationKey") == (_focusedKey ?? activeKey) && MatchesFilter(row)));
            _edited = false;
            if (_modelMode) LoadReferences();
            else _referenceError = null;
        }

        private void Run(Action action)
        {
            try { action(); _failed = false; _message = null; }
            catch (Exception ex) { _failed = true; _message = ex.Message; Debug.LogException(ex); }
        }
    }

    /// <summary>
    /// 隔离场景中的单 Clip 素材预览，不执行 Animator 状态转换或战斗代码。
    /// </summary>
    internal sealed class MobaAnimationClipPreview : IDisposable
    {
        private readonly PreviewRenderUtility _scene;
        private readonly AnimationClip _clip;
        private readonly GameObject _sampleTarget;
        private readonly Bounds _bounds;
        private float _yaw = 205f;
        private float _zoom = 1f;
        private float _time;
        private double _lastTick;

        internal bool IsPlaying { get; private set; }
        internal Transform SampleRoot => _sampleTarget.transform;

        internal MobaAnimationClipPreview(GameObject model, AnimationClip clip)
        {
            _clip = clip;
            _scene = new PreviewRenderUtility();
            try
            {
                var actor = BattlePreviewStage.InstantiatePreviewPrefab(_scene, model);
                foreach (var emitter in actor.GetComponentsInChildren<ParticleSystem>(true))
                    emitter.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var animator = actor.GetComponentsInChildren<Animator>(true)
                    .FirstOrDefault(item => item.runtimeAnimatorController != null);
                _sampleTarget = animator != null ? animator.gameObject : actor;
                _bounds = new Bounds(actor.transform.position, Vector3.one * .2f);
                foreach (var renderer in actor.GetComponentsInChildren<Renderer>())
                    if (renderer is SkinnedMeshRenderer || renderer is MeshRenderer) _bounds.Encapsulate(renderer.bounds);

                var camera = _scene.camera;
                camera.orthographic = true;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.075f, .11f, .16f);
                _scene.lights[0].intensity = 1.35f;
                _scene.lights[0].transform.rotation = Quaternion.Euler(46f, -32f, 0f);
                _scene.lights[1].intensity = .75f;
                _scene.ambientColor = new Color(.48f, .50f, .54f);
                Seek(0f);
            }
            catch
            {
                _scene.Cleanup();
                throw;
            }
        }

        internal void Pause() => IsPlaying = false;

        internal void Seek(float seconds)
        {
            _time = Mathf.Clamp(seconds, 0f, _clip.length);
            _clip.SampleAnimation(_sampleTarget, _time);
        }

        internal void Draw(float height)
        {
            var viewport = GUILayoutUtility.GetRect(120f, height, GUILayout.ExpandWidth(true));
            var input = Event.current;
            if (viewport.Contains(input.mousePosition))
            {
                if (input.type == EventType.MouseDrag && input.button == 0)
                {
                    _yaw = Mathf.Repeat(_yaw + input.delta.x * .65f, 360f);
                    input.Use();
                }
                else if (input.type == EventType.ScrollWheel && input.alt)
                {
                    _zoom = Mathf.Clamp(_zoom * Mathf.Exp(input.delta.y * .065f), .42f, 2.4f);
                    input.Use();
                }
            }
            if (input.type == EventType.Repaint && viewport.width > 4f)
            {
                if (IsPlaying && _clip.length > 0f)
                {
                    double now = EditorApplication.timeSinceStartup;
                    float elapsed = (float)Math.Clamp(now - _lastTick, 0d, .1d);
                    _lastTick = now;
                    Seek(Mathf.Repeat(_time + elapsed, _clip.length));
                }
                var camera = _scene.camera;
                var span = Mathf.Max(.3f, _bounds.extents.magnitude);
                camera.orthographicSize = span * 1.13f * _zoom * Mathf.Max(1f, viewport.height / viewport.width);
                camera.transform.position = _bounds.center + Quaternion.Euler(0f, _yaw, 0f) * new Vector3(0f, .4f, 1.7f) * span * 2f;
                camera.farClipPlane = Mathf.Max(10f, span * 12f);
                camera.transform.LookAt(_bounds.center);
                _scene.BeginPreview(viewport, GUIStyle.none);
                try { _scene.Render(true); }
                finally { _scene.EndAndDrawPreview(viewport); }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(_clip.length <= 0))
                {
                    if (GUILayout.Button(IsPlaying ? "暂停" : "循环播放", GUILayout.Width(84)))
                    {
                        IsPlaying = !IsPlaying;
                        _lastTick = EditorApplication.timeSinceStartup;
                    }
                    var time = GUILayout.HorizontalSlider(_time, 0f, _clip.length);
                    if (time != _time) { Pause(); Seek(time); }
                }
                GUILayout.Label($"{_time:F3} / {_clip.length:F3} s", GUILayout.Width(112));
                if (GUILayout.Button("重置", GUILayout.Width(55))) { Pause(); Seek(0f); _yaw = 205f; _zoom = 1f; }
            }
            EditorGUILayout.LabelField("左键拖动旋转 · Alt+滚轮缩放 · 仅素材原速采样，不含 HFSM、State 速度或过渡",
                EditorStyles.miniLabel);
        }

        public void Dispose() => _scene.Cleanup();
    }

    /// <summary>
    /// 浏览已发布的模型动作引用，不进行播放优先级求值或改写源配置。
    /// </summary>
    internal static class MobaCharacterAnimationReferences
    {
        internal sealed class Entry
        {
            internal int EntityCode;
            internal int SkillId;
            internal int ModelId;
            internal string Profile;
            internal string Path;
            internal string ActionKey;
            internal string Scope => EntityCode == 0 ? "共享" : SkillId == 0 ? $"角色 {EntityCode}" : $"角色 {EntityCode} / 技能 {SkillId}";
        }

        internal static Entry[] Load()
        {
            var path = MobaExplainPublishedContent.Absolute(MobaExplainPublishedContent.PublishedPath("moba/character_view_actions"));
            var profiles = new MobaCharacterHfsmProfileCatalog(new ResourcesTextAssetLoader());
            return Read(JObject.Parse(File.ReadAllText(path)), entity =>
                entity == 0 || profiles.Resolve(entity).DefinitionId == MobaCharacterHfsmProfile.Id
                    ? "character_hfsm_default" : $"character_hfsm_{entity}");
        }

        internal static Entry[] Read(JObject catalog, Func<int, string> profileForEntity)
        {
            var profiles = new Dictionary<int, string>();
            return new[] { "states", "variants" }.SelectMany(section => (catalog[section] as JArray ?? new JArray()).OfType<JObject>())
                .SelectMany(row =>
                {
                    var entity = row.Value<int>("entityCode");
                    var skill = row.Value<int>("skillId");
                    var path = row.Value<string>("path");
                    return Walk(row["action"] as JObject).Where(action => action.Value<string>("type") == "play" &&
                            action.Value<int>("modelId") > 0 && !string.IsNullOrWhiteSpace(action.Value<string>("animationKey")))
                        .Select(action =>
                        {
                            if (!profiles.TryGetValue(entity, out var profile)) profiles[entity] = profile = profileForEntity(entity);
                            return new Entry { EntityCode = entity, SkillId = skill, Path = path, Profile = profile,
                                ModelId = action.Value<int>("modelId"), ActionKey = action.Value<string>("animationKey") };
                        });
                }).GroupBy(entry => (entry.EntityCode, entry.SkillId, entry.Path, entry.ModelId, entry.ActionKey))
                .Select(group => group.First()).ToArray();
        }

        internal static HashSet<string> StatePaths(JObject definition, string machineId, string stateId)
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            var machines = (definition["machines"] as JArray ?? new JArray()).OfType<JObject>()
                .ToLookup(machine => machine.Value<string>("id"), StringComparer.Ordinal);
            Visit(definition.Value<string>("rootMachineId"), string.Empty, new HashSet<string>(StringComparer.Ordinal));
            return paths;

            void Visit(string current, string prefix, HashSet<string> ancestors)
            {
                if (string.IsNullOrEmpty(current) || !ancestors.Add(current)) return;
                foreach (var machine in machines[current])
                foreach (var state in (machine["states"] as JArray ?? new JArray()).OfType<JObject>())
                {
                    var id = state.Value<string>("id");
                    var path = prefix + current + "/" + id;
                    if (current == machineId && id == stateId) paths.Add(path);
                    Visit(state.Value<string>("childMachineId"), path + "/", ancestors);
                }
                ancestors.Remove(current);
            }
        }

        private static IEnumerable<JObject> Walk(JObject action)
        {
            if (action == null) yield break;
            yield return action;
            foreach (var child in (action["actions"] as JArray ?? new JArray()).OfType<JObject>())
                foreach (var nested in Walk(child)) yield return nested;
        }
    }
}
#endif
