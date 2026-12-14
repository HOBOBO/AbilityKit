using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Editor;
using AbilityKit.Demo.Moba.Share.Config;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 从能力说明定向打开生产技能管线，直接编辑唯一的 SkillFlowCO 作者资产。
    /// </summary>
    internal sealed partial class MobaSkillFlowWorkbench : EditorWindow
    {
        [SerializeField] private int _skillId;
        [SerializeField] private int _flowId;
        [SerializeField] private string _phaseId;
        private readonly MobaExplainPublishedContent _content = new MobaExplainPublishedContent();
        private SkillFlowSO _asset;
        private SerializedObject _serialized;
        private SkillFlowDef _flow;
        private MobaSkillFlowStructure _selected;
        private ScrollView _skillList;
        private ScrollView _diagram;
        private VisualElement _skillNavigation;
        private VisualElement _outlineNavigation;
        private Button _navigationToggle;
        private bool _showSkillPicker;
        private ScrollView _inspector;
        private TwoPaneSplitView _stageSplit;
        private VisualElement _flowHeader;
        private Label _skillTitle;
        private Label _sourceState;
        private Button _editTab;
        private Button _comparisonTab;
        private Button _saveButton;
        private Button _draftButton;
        private Button _previewButton;
        private TextField _search;
        private Label _status;
        private Label _flowProgress;
        private IVisualElementScheduledItem _refreshFlowProgress;
        private Label _applicationStatus;
        private string _message;
        private bool _lastDirty;
        private bool _discardSelectedReference;
        private JObject Skill => _content.Find(Skills, _skillId);
        private bool CanEdit => _asset != null && !EditorApplication.isPlayingOrWillChangePlaymode;

        internal static void OpenComparison(int skillId, Action returnToExplanation = null, string casePath = null) =>
            Open(skillId, 0, null, showComparison: true, returnToExplanation: returnToExplanation, draftCasePath: casePath);

        private Action _returnToExplanation;
        private string _explanationDraftCase;
        private Button _returnToExplanationButton;

        private void UpdateExplanationReturnButton()
        {
            if (_returnToExplanationButton != null)
                _returnToExplanationButton.style.display = _returnToExplanation == null ? DisplayStyle.None : DisplayStyle.Flex;
        }

        internal static void Open(int skillId, int flowId, string phaseId, bool showComparison = false,
            Action returnToExplanation = null, string draftCasePath = null)
        {
            var window = GetWindow<MobaSkillFlowWorkbench>();
            window.titleContent = new GUIContent("技能管线");
            window.minSize = new Vector2(950, 450);
            window._returnToExplanation = returnToExplanation;
            window._explanationDraftCase = draftCasePath;
            window.UpdateExplanationReturnButton();
            window.SelectTarget(skillId, flowId, phaseId, showComparison);
            window.Show();
            window.Focus();
        }

        internal void SelectTarget(int skillId, int flowId, string phaseId, bool showComparison = false)
        {
            _returnedTimelineTrial = null;
            if (!showComparison || _skillId != skillId)
            {
                _skillId = skillId;
                _flowId = flowId;
                _phaseId = phaseId;
                _preferFullPipeline = !string.IsNullOrWhiteSpace(phaseId);
                _showSkillPicker = false;
                _discardSelectedReference = true;
                _message = null;
            }
            _showComparison = showComparison;
            Load();
        }

        private void OnEnable()
        {
            Undo.undoRedoPerformed += Rebuild;
            EditorApplication.projectChanged += Load;
            NBC.ActionEditor.App.SourceExported += OnTimelineSourceExported;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            MobaSkillPreviewWindow.ObservationChanged += QueueFlowProgress;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= Rebuild;
            EditorApplication.projectChanged -= Load;
            NBC.ActionEditor.App.SourceExported -= OnTimelineSourceExported;
            CancelTimelineExportRefresh();
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            MobaSkillPreviewWindow.ObservationChanged -= QueueFlowProgress;
            _compositePreview.Dispose();
            SelectedStagePreview.Dispose();
            _refreshFlowProgress?.Pause();
            _serialized?.Dispose();
            _serialized = null;
        }

        private void Update()
        {
            if ((_asset != null && EditorUtility.IsDirty(_asset)) != _lastDirty) UpdateStatus();
            UpdateLocalBattleApplication();
        }

        private void OnPlayModeChanged(PlayModeStateChange change) => Rebuild();
        private void OnLostFocus() => _compositePreview.Pause();

        public void CreateGUI()
        {
            rootVisualElement.Clear();
            var header = Panel(inset: true);
            header.name = "moba-flow-header";
            MobaWorkbenchStyle.StyleBar(header);
            var toolbar = Row();
            _skillTitle = Heading("技能管线", 18);
            _skillTitle.style.flexGrow = 1;
            toolbar.Add(_skillTitle);
            _sourceState = LabelText(string.Empty, bold: true);
            _sourceState.name = "moba-flow-source-state";
            toolbar.Add(_sourceState);
            header.Add(toolbar);

            var controls = Row();
            var views = Row();
            views.style.marginRight = 12;
            _returnToExplanationButton = MobaWorkbenchStyle.ActionButton(() => _returnToExplanation?.Invoke(), "返回技能说明");
            _returnToExplanationButton.name = "moba-flow-return-explanation";
            UpdateExplanationReturnButton();
            views.Add(_returnToExplanationButton);
            _mainTimelineTab = MobaWorkbenchStyle.ActionButton(() => Run(() => ShowPipeline(full: false)), "主时间轴");
            _editTab = MobaWorkbenchStyle.ActionButton(() => ShowPipeline(full: true), "完整管线");
            _comparisonTab = MobaWorkbenchStyle.ActionButton(() => Run(() => ShowComparison(true)), "变更与校验");
            views.Add(_mainTimelineTab);
            views.Add(_editTab);
            views.Add(_comparisonTab);
            controls.Add(views);

            var actions = Row();
            actions.style.marginLeft = StyleKeyword.Auto;
            actions.style.maxWidth = Length.Percent(100);
            _saveButton = MobaWorkbenchStyle.ActionButton(() => Run(SaveSource), "保存编辑源", "保存 SkillFlowCO，不发布。", primary: true);
            _draftButton = MobaWorkbenchStyle.ActionButton(() => Run(CompareDraft), "试跑当前 Flow",
                "用同一用例对照当前 Flow 草稿（含未保存修改）和已发布版；不读 ActionEditor 未导出的内容，不写文件。");
            _timelineTrialButton = MobaWorkbenchStyle.ActionButton(() => Run(CompareTimelineTrial), "用原用例试跑打点",
                "对照单个已导出效果打点的时间改动；不保存、不发布。");
            _previewButton = MobaWorkbenchStyle.ActionButton(() => Run(RefreshPreview), "刷新已发布预览",
                "仅用已发布配置重跑战斗预览，不读取 Flow 草稿。");
            actions.Add(_saveButton);
            actions.Add(_draftButton);
            actions.Add(_timelineTrialButton);
            actions.Add(_previewButton);
            actions.Add(MobaWorkbenchStyle.ActionButton(ShowPipelineMenu, "发布与本地对局 ▾"));
            controls.Add(actions);
            header.Add(controls);
            rootVisualElement.Add(header);

            _refreshFlowProgress?.Pause();
            _flowProgress = LabelText(string.Empty);
            _refreshFlowProgress = rootVisualElement.schedule.Execute(UpdateFlowProgress);
            _applicationStatus = LabelText(string.Empty);
            UpdateLocalBattleApplication();

            var body = Row();
            body.style.flexGrow = 1;
            body.style.minHeight = 0;
            body.style.flexWrap = Wrap.NoWrap;
            body.style.alignItems = Align.Stretch;
            var navigation = Panel(inset: true);
            navigation.style.width = 190;
            navigation.style.flexShrink = 0;
            _navigationToggle = new Button(() => { _showSkillPicker = !_showSkillPicker; UpdateStageNavigation(); });
            navigation.Add(_navigationToggle);
            _skillNavigation = new VisualElement { style = { flexGrow = 1, minHeight = 0 } };
            _skillNavigation.Add(Heading("技能", 13));
            _search = new TextField { tooltip = "按技能 ID 或名称搜索" };
            _search.RegisterValueChangedCallback(_ => DrawSkills());
            _skillNavigation.Add(_search);
            _skillList = new ScrollView { style = { flexGrow = 1 } };
            _skillNavigation.Add(_skillList);
            navigation.Add(_skillNavigation);
            _outlineNavigation = new VisualElement { style = { flexGrow = 1, minHeight = 0 } };
            _outlineNavigation.Add(Heading("阶段大纲", 13));
            _diagram = new ScrollView { style = { flexGrow = 1, minHeight = 0 } };
            _outlineNavigation.Add(_diagram);
            navigation.Add(_outlineNavigation);
            body.Add(navigation);

            _mainTimeline = WorkbenchScroll();
            body.Add(_mainTimeline);

            _stageSplit = new TwoPaneSplitView(1, 350, TwoPaneSplitViewOrientation.Horizontal);
            _stageSplit.style.flexGrow = 1;
            _stageSplit.style.minWidth = 0;
            var stagePane = new VisualElement { style = { minWidth = 280 } };
            _flowHeader = Panel(inset: false);
            stagePane.Add(_flowHeader);
            _canvasScroll = new ScrollView(ScrollViewMode.VerticalAndHorizontal) { name = "skillflow-canvas", style =
                { flexGrow = 1, minHeight = 0, backgroundColor = new Color(.12f, .14f, .17f) } };
            stagePane.Add(_canvasScroll);
            _inspector = WorkbenchScroll();
            _inspector.style.minWidth = 300;
            _inspector.style.backgroundColor = InsetColor;
            _stageSplit.Add(stagePane);
            _stageSplit.Add(_inspector);
            body.Add(_stageSplit);
            _comparison = WorkbenchScroll();
            body.Add(_comparison);
            rootVisualElement.Add(body);

            var footer = Panel(inset: true);
            MobaWorkbenchStyle.StyleBar(footer, footer: true);
            _status = LabelText(string.Empty);
            footer.Add(_status);
            footer.Add(_applicationStatus);
            rootVisualElement.Add(footer);
            ApplyComparisonVisibility();
            Load();
        }

        private void ShowPipelineMenu()
        {
            var menu = new GenericMenu();
            Add("校验已保存的编辑源", CanEdit, () =>
                SetMessage($"源校验通过：{WithSavedSource(MobaSkillPipelineExporter.ValidateSavedSource)} 条 Flow。"));
            Add("预检并发布全部 Flow…", CanEdit, Publish);
            menu.AddSeparator(string.Empty);
            var canReload = MobaLocalBattleHotReload.CanSend(out var reason);
            Add("热重载已发布战斗配置（不重开）", canReload, MobaLocalBattleHotReload.Apply);
            if (!canReload) Add("查看热重载不可用原因", true, () => SetMessage(reason));
            Add("重开本地对局并读取已发布 Flow…", MobaLocalBattleFlowApplication.CanApply(out _), MobaLocalBattleFlowApplication.Apply);
            Add("在项目中定位 SkillFlowCO", _asset != null, () => { Selection.activeObject = _asset; EditorGUIUtility.PingObject(_asset); });
            menu.ShowAsContext();

            void Add(string label, bool enabled, Action action)
            {
                var item = new GUIContent(label);
                if (enabled) menu.AddItem(item, false, () => Run(action));
                else menu.AddDisabledItem(item);
            }
        }

        private void Load()
        {
            Run(() =>
            {
                _content.Refresh();
                var asset = AssetDatabase.LoadAssetAtPath<SkillFlowSO>(MobaSkillPipelineExporter.FlowAsset);
                if (_asset != asset || _serialized == null)
                {
                    _serialized?.Dispose();
                    _asset = asset;
                    _serialized = _asset != null ? new SerializedObject(_asset) : null;
                    _discardSelectedReference = true;
                }
                if (_flowId <= 0) _flowId = DefaultFlow(Skill);
                Rebuild();
            });
        }

        internal static int DefaultFlow(JObject skill)
        {
            var cast = skill?.Value<int>("CastFlowId") ?? 0;
            return cast > 0 ? cast : skill?.Value<int>("PreCastFlowId") ?? 0;
        }

        internal static IEnumerable<JObject> Consumers(IEnumerable<JObject> skills, int flowId) =>
            skills.Where(skill => flowId > 0 && (skill.Value<int>("PreCastFlowId") == flowId || skill.Value<int>("CastFlowId") == flowId));

        private void Rebuild()
        {
            if (_diagram == null) return;
            var skill = Skill;
            _skillTitle.text = skill == null ? "技能管线" : $"技能管线 / {SkillName(skill)}";
            _skillTitle.tooltip = skill == null ? null : $"技能 #{_skillId}";
            var diagnosticPath = _diagnosticStagePath;
            _diagnosticStagePath = null;
            if (_showComparison) DrawComparison(validate: false);
            var previous = _discardSelectedReference ? null : _selected?.Phase;
            var reveal = _discardSelectedReference || diagnosticPath != null;
            _discardSelectedReference = false;
            _selected = null;
            _selectedCard = null;
            _refreshSelectedSummary = null;
            _serialized?.UpdateIfRequiredOrScript();
            _diagram.Clear();
            _canvasScroll.Clear();
            _stageSelections.Clear();
            _canvasNodes.Clear();
            _flowHeader.Clear();
            DrawSkills();
            DrawBindingTabs();
            var index = Array.FindIndex(_asset?.dataList ?? Array.Empty<SkillFlowDef>(), flow => flow != null && flow.Id == _flowId);
            _flow = index < 0 ? null : _asset.dataList[index];
            _mainTimelineStage = null;
            if (_flow == null)
            {
                _diagram.Add(new HelpBox(_flowId > 0 ? $"作者资产里未找到 Flow #{_flowId}。" : "请选择一个有 Flow 绑定的技能。", HelpBoxMessageType.Info));
                _canvasScroll.Add(new HelpBox("请从左侧选择一个有 Flow 绑定的技能。", HelpBoxMessageType.Info));
                DrawInspector();
                ApplyComparisonVisibility();
                UpdateStatus();
                return;
            }

            var stages = MobaSkillFlowStructure.Read(_flow, index);
            if (CanSummarizeMainTimeline(skill, _flow))
                _mainTimelineStage = stages.FirstOrDefault(stage => ReferenceEquals(stage.Phase, _flow.Phases[_flow.Phases.Count - 1]));
            var all = stages.SelectMany(stage => stage.Flatten()).ToArray();
            var title = Row();
            var name = Heading(string.IsNullOrWhiteSpace(_flow.Name) ? "未命名流程" : _flow.Name, 14);
            name.tooltip = $"SkillFlowCO / Flow #{_flow.Id}";
            name.style.flexGrow = 1;
            name.style.flexShrink = 1;
            title.Add(name);
            var add = new Button(() => ChoosePhase(null)) { text = "+ 顶层阶段" };
            add.SetEnabled(CanEdit);
            title.Add(add);
            if (skill?.Value<int>("CastFlowId") == _flow.Id)
            {
                var template = new Button(() => Run(OpenProjectileTemplate)) { text = "定向投射物模板…" };
                template.SetEnabled(CanEdit);
                title.Add(template);
            }
            _flowHeader.Add(title);
            _flowHeader.Add(LabelText($"{stages.Count} 个顶层阶段 · 共 {all.Length} 个阶段 · 编号为配置位置，不是战斗时间"));
            var owners = Consumers(_content.Rows(Skills), _flow.Id).OrderBy(owner => owner.Value<int>("Id")).ToArray();
            if (owners.Length > 1)
            {
                var shared = new Foldout { text = $"共享流程：修改会影响 {owners.Length} 个技能", value = false };
                shared.Add(LabelText(string.Join("、", owners.Select(owner => $"{SkillName(owner)} (#{owner["Id"]})"))));
                _diagram.Add(shared);
            }
            DrawStageOutline(stages, all, previous, diagnosticPath, reveal);
            DrawFlowCanvas(stages, reveal);
            ApplyComparisonVisibility();
            UpdateStatus();
        }

        private void DrawSkills()
        {
            if (_skillList == null) return;
            _skillList.Clear();
            var query = _search.value?.Trim() ?? string.Empty;
            foreach (var row in _content.Rows(Skills).OrderBy(row => row.Value<int>("Id")))
            {
                var id = row.Value<int>("Id");
                var title = SkillName(row);
                var keywords = $"#{id} {title}";
                if (keywords.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var button = new Button(() =>
                {
                    _skillId = id;
                    _showSkillPicker = false;
                    SelectFlow(DefaultFlow(row), preferFullPipeline: false);
                }) { text = title, tooltip = keywords };
                button.style.unityTextAlign = TextAnchor.MiddleLeft;
                button.style.whiteSpace = WhiteSpace.Normal;
                button.style.minHeight = 24;
                MobaExplainSkillFlowSection.SetSelected(button, id == _skillId);
                _skillList.Add(button);
            }
            if (_skillList.childCount == 0) _skillList.Add(LabelText("无匹配技能"));
        }

        private static string SkillName(JObject skill) => string.IsNullOrWhiteSpace(skill.Value<string>("Name"))
            ? $"技能 #{skill["Id"]}" : skill.Value<string>("Name");

        private void DrawBindingTabs()
        {
            var row = Row();
            var skill = Skill;
            if (skill == null)
            {
                _flowHeader.Add(LabelText("未选中技能，或找不到已发布的技能记录。"));
                return;
            }
            foreach (var entry in new[] { ("预施法", skill.Value<int>("PreCastFlowId")), ("施法", skill.Value<int>("CastFlowId")) })
            {
                var button = new Button(() => SelectFlow(entry.Item2))
                { text = entry.Item2 > 0 ? entry.Item1 : $"{entry.Item1} · 未绑定", tooltip = entry.Item2 > 0 ? $"已发布绑定：Flow #{entry.Item2}" : null };
                button.SetEnabled(entry.Item2 > 0);
                MobaExplainSkillFlowSection.SetSelected(button, entry.Item2 > 0 && entry.Item2 == _flowId);
                row.Add(button);
            }
            _flowHeader.Add(row);
        }

        private void SelectFlow(int id, bool preferFullPipeline = true)
        {
            _flowId = id;
            _preferFullPipeline = preferFullPipeline;
            _phaseId = null;
            _discardSelectedReference = true;
            _message = null;
            Rebuild();
        }

        private void ChoosePhase(MobaSkillFlowStructure parent)
        {
            if (!CanEdit || _flow == null) return;
            var flow = _flow;
            SkillPhaseDefMenu.ShowPicker(phase =>
            {
                if (!ReferenceEquals(flow, _flow) || parent != null && parent != _selected) return;
                Run(() => AddWorkbenchPhase(flow, parent, phase));
            });
        }

        private bool AddWorkbenchPhase(SkillFlowDef flow, MobaSkillFlowStructure parent, SkillPhaseDef phase, bool openCreatedTimeline = true)
        {
            RequireEdit();
            if (!ReferenceEquals(flow, _flow) || parent != null && !parent.CanAddChild) return false;
            string source = null;
            if (phase is SkillTimelinePhaseDef timeline && timeline.MobaLogicTimeline == null)
            {
                if (timeline.Timeline.DurationMs == 0 && (timeline.Timeline.Events?.Length ?? 0) == 0)
                    timeline.Timeline.DurationMs = 1000;
                (source, timeline.MobaLogicTimeline) = MobaSkillFlowTimelineBinding.CreateBoundTimeline(flow.Id, timeline.Timeline);
            }
            if (!MobaSkillFlowStructure.Add(_asset, flow, parent, phase)) return false;
            SelectNewPhase(phase);
            if (source != null)
            {
                SetMessage("已创建并绑定 ActionEditor 时间轴；Flow 尚未保存或发布。撤销阶段不会删除时间轴文件。");
                if (openCreatedTimeline) OpenTimelineSource(source);
            }
            return true;
        }

        private void SelectNewPhase(SkillPhaseDef phase)
        {
            _discardSelectedReference = true;
            _phaseId = phase?.PhaseId;
            Rebuild();
        }

        private void SaveSource()
        {
            RequireEdit();
            AssetDatabase.SaveAssetIfDirty(_asset);
            SetMessage("已保存 SkillFlowCO；此次操作未发布。");
            if (_showComparison) DrawComparison(validate: false);
        }

        private void Publish()
        {
            WithSavedSource(() =>
            {
                var confirmed = false;
                MobaSkillPipelineExporter.PublishFromInspector(preview =>
                    confirmed = EditorUtility.DisplayDialog("发布全部 MOBA 技能流程", preview, "确认发布", "取消"));
                SetMessage(confirmed ? "Flow 已发布。可刷新战斗预览。" : "未写入发布物（取消或已一致）。");
                if (confirmed) Load();
                return confirmed;
            });
        }

        private void RefreshPreview()
        {
            var skill = Skill ?? throw new InvalidOperationException("请先选择技能。");
            MobaSkillPreviewWindow.OpenSkill(_skillId, passive: false, title: $"#{_skillId} {skill["Name"]}", refresh: true);
            SetMessage("预览读取已发布 Flow 与配置，重新导入当前磁盘资源；不读取 Flow 草稿或自动发布。");
        }

        private void CompareDraft()
        {
            RequireEdit();
            var skill = Skill ?? throw new InvalidOperationException("请先选择有已保存用例的主动技能。");
            var source = MobaFlowDraftPreview.ImportAuthorSource();
            var draft = MobaFlowDraftPreview.Compile(_skillId, skill.Value<int>("PreCastFlowId"),
                skill.Value<int>("CastFlowId"), source.dataList);
            MobaSkillPreviewWindow.OpenDraftComparison(draft, $"#{_skillId} {skill["Name"]}", _explanationDraftCase, _returnToExplanation);
            SetMessage("已请求同用例对照当前 Flow 与已发布版。改动后可在预览窗口重跑草稿；不会保存或发布。");
        }

        private T WithSavedSource<T>(Func<T> callback)
        {
            RequireEdit();
            if (EditorUtility.IsDirty(_asset)) throw new InvalidOperationException("请先保存 SkillFlowCO 编辑源。");
            return callback();
        }

        private void RequireEdit()
        {
            if (!CanEdit) throw new InvalidOperationException("请退出播放模式并确认生产 SkillFlowCO 存在。");
        }

        private void Run(Action action)
        {
            try { action(); }
            catch (Exception error) { SetMessage(error.Message); }
        }

        private void SetMessage(string message)
        {
            _message = message;
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            _lastDirty = _asset != null && EditorUtility.IsDirty(_asset);
            if (_sourceState != null)
            {
                _sourceState.text = _asset == null ? "编辑源缺失" : !CanEdit ? "播放模式 · 只读"
                    : _lastDirty ? "编辑源有未保存修改" : "编辑源无未保存修改";
                MobaWorkbenchStyle.StyleStatus(_sourceState, attention: _asset == null || _lastDirty, muted: !CanEdit);
            }
            _saveButton?.SetEnabled(CanEdit);
            var skill = Skill;
            _draftButton?.SetEnabled(CanEdit && DefaultFlow(skill) > 0);
            if (_timelineTrialButton != null)
            {
                _timelineTrialButton.style.display = CurrentTimelineTrial() == null ? DisplayStyle.None : DisplayStyle.Flex;
                _timelineTrialButton.SetEnabled(CanEdit);
            }
            _previewButton?.SetEnabled(skill != null);
            if (_status != null) _status.text = _message ?? "管线编辑写入 SkillFlowCO；技能绑定来自只读的发布配置。";
            _refreshSelectedSummary?.Invoke();
            QueueFlowProgress();
        }

        private void QueueFlowProgress() => _refreshFlowProgress?.ExecuteLater(120);

        private void UpdateLocalBattleApplication()
        {
            if (_applicationStatus == null) return;
            var status = MobaLocalBattleHotReload.Message ?? MobaLocalBattleFlowApplication.Status;
            _applicationStatus.style.display = string.IsNullOrEmpty(status) ? DisplayStyle.None : DisplayStyle.Flex;
            var label = string.IsNullOrEmpty(status) ? string.Empty : "本地对局 · " + status;
            if (_applicationStatus.text != label) _applicationStatus.text = label;
        }

        private static Color InsetColor => EditorGUIUtility.isProSkin ? new Color(0, 0, 0, .15f) : new Color(1, 1, 1, .28f);

        private static VisualElement Panel(bool inset) => new VisualElement
        {
            style = { paddingLeft = 10, paddingRight = 10, paddingTop = 6, paddingBottom = 6,
                backgroundColor = inset ? InsetColor : Color.clear, flexShrink = 0 }
        };

        private static ScrollView WorkbenchScroll() => new ScrollView
        {
            style = { flexGrow = 1, minHeight = 0, minWidth = 0, paddingLeft = 8, paddingRight = 8, paddingTop = 5 }
        };

        private static Label Heading(string text, int size)
        {
            var label = LabelText(text, bold: true);
            label.style.fontSize = size;
            label.style.marginBottom = 4;
            return label;
        }

        private static VisualElement Row() => new VisualElement
        {
            style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap, alignItems = Align.Center }
        };

        private static Label LabelText(string text, bool bold = false) => new Label(text)
        {
            style = { whiteSpace = WhiteSpace.Normal, unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal }
        };
    }
}
