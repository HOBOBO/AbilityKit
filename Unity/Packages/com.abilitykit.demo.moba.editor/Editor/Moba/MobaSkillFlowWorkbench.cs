using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.Explain;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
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
        private Button _selectedCard;
        private ScrollView _skillList;
        private ScrollView _diagram;
        private ScrollView _inspector;
        private TextField _search;
        private Label _status;
        private Label _flowProgress;
        private IVisualElementScheduledItem _refreshFlowProgress;
        private Button _applyToLocalBattle;
        private Label _applicationStatus;
        private string _message;
        private bool _lastDirty;
        private bool _discardSelectedReference;
        private JObject Skill => _content.Find(Skills, _skillId);
        private bool CanEdit => _asset != null && !EditorApplication.isPlayingOrWillChangePlaymode;

        internal static void OpenComparison(int skillId) => Open(skillId, 0, null, showComparison: true);

        internal static void Open(int skillId, int flowId, string phaseId, bool showComparison = false)
        {
            var window = GetWindow<MobaSkillFlowWorkbench>();
            window.titleContent = new GUIContent("技能管线");
            window.minSize = new Vector2(950, 450);
            if (!showComparison || window._skillId != skillId)
            {
                window._skillId = skillId;
                window._flowId = flowId;
                window._phaseId = phaseId;
                window._discardSelectedReference = true;
                window._message = null;
            }
            window._showComparison = showComparison;
            window.ApplyComparisonVisibility();
            window.Load();
            window.Show();
            window.Focus();
        }

        private void OnEnable()
        {
            Undo.undoRedoPerformed += Rebuild;
            EditorApplication.projectChanged += Load;
            MobaSkillPreviewWindow.ObservationChanged += QueueFlowProgress;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= Rebuild;
            EditorApplication.projectChanged -= Load;
            MobaSkillPreviewWindow.ObservationChanged -= QueueFlowProgress;
            _refreshFlowProgress?.Pause();
            _serialized?.Dispose();
            _serialized = null;
        }

        private void Update()
        {
            if ((_asset != null && EditorUtility.IsDirty(_asset)) != _lastDirty) UpdateStatus();
            UpdateLocalBattleApplication();
        }

        public void CreateGUI()
        {
            rootVisualElement.Clear();
            var toolbar = Row();
            toolbar.Add(new Button(() => Run(SaveSource)) { text = "保存编辑源" });
            toolbar.Add(new Button(() => Run(() => SetMessage($"源校验通过：{WithSavedSource(MobaSkillPipelineExporter.ValidateSavedSource)} 条 Flow。")))
                { text = "校验编辑源" });
            toolbar.Add(new Button(() => Run(Publish)) { text = "预检并发布 Flow" });
            toolbar.Add(new Button(() => Run(RefreshPreview)) { text = "刷新战斗预览（已发布 Flow）" });
            _applyToLocalBattle = new Button(MobaLocalBattleFlowApplication.Apply) { text = "应用已发布 Flow 到本地战斗" };
            toolbar.Add(_applyToLocalBattle);
            toolbar.Add(new Button(() => Run(() => ShowComparison(!_showComparison))) { text = "变更与校验" });
            toolbar.Add(new Button(() => { if (_asset != null) Selection.activeObject = _asset; }) { text = "定位源资产" });
            rootVisualElement.Add(toolbar);
            _status = new Label { style = { whiteSpace = WhiteSpace.Normal, marginLeft = 6, marginBottom = 4 } };
            rootVisualElement.Add(_status);
            _refreshFlowProgress?.Pause();
            _flowProgress = LabelText(string.Empty);
            rootVisualElement.Add(_flowProgress);
            _refreshFlowProgress = _flowProgress.schedule.Execute(UpdateFlowProgress);
            _applicationStatus = LabelText(string.Empty);
            rootVisualElement.Add(_applicationStatus);
            UpdateLocalBattleApplication();

            var body = Row();
            body.style.flexGrow = 1;
            body.style.minHeight = 0;
            body.style.flexWrap = Wrap.NoWrap;
            body.style.alignItems = Align.Stretch;
            var navigation = new VisualElement { style = { width = 215, flexShrink = 0 } };
            navigation.Add(new Label("技能 · 已发布绑定"));
            _search = new TextField { tooltip = "按技能 ID 或名称搜索" };
            _search.RegisterValueChangedCallback(_ => DrawSkills());
            navigation.Add(_search);
            _skillList = new ScrollView { style = { flexGrow = 1 } };
            navigation.Add(_skillList);
            body.Add(navigation);
            _diagram = new ScrollView { style = { flexGrow = 1, minWidth = 260, paddingLeft = 8, paddingRight = 8 } };
            body.Add(_diagram);
            _comparison = new ScrollView { style = { flexGrow = 1, minWidth = 260, paddingLeft = 8, paddingRight = 8 } };
            body.Add(_comparison);
            _inspector = new ScrollView { style = { width = 355, flexShrink = 0, paddingLeft = 8 } };
            body.Add(_inspector);
            rootVisualElement.Add(body);
            ApplyComparisonVisibility();
            Load();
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
            var diagnosticPath = _diagnosticStagePath;
            _diagnosticStagePath = null;
            if (_showComparison) DrawComparison(validate: false);
            var previous = _discardSelectedReference ? null : _selected?.Phase;
            _discardSelectedReference = false;
            _selected = null;
            _selectedCard = null;
            _diagram.Clear();
            DrawSkills();
            DrawBindingTabs();
            var index = Array.FindIndex(_asset?.dataList ?? Array.Empty<SkillFlowDef>(), flow => flow != null && flow.Id == _flowId);
            _flow = index < 0 ? null : _asset.dataList[index];
            if (_flow == null)
            {
                _diagram.Add(LabelText(_flowId > 0 ? $"作者资产里未找到 Flow #{_flowId}。" : "请选择一个有 Flow 引用的技能。"));
                DrawInspector();
                UpdateStatus();
                return;
            }

            _diagram.Add(LabelText($"作者 Flow #{_flow.Id} · {_flow.Name}", bold: true));
            var owners = Consumers(_content.Rows(Skills), _flow.Id).OrderBy(skill => skill.Value<int>("Id")).ToArray();
            if (owners.Length > 1)
            {
                var shared = LabelText($"共享流程：修改会影响以下 {owners.Length} 个技能", bold: true);
                var names = string.Join("、", owners.Select(skill => $"#{skill["Id"]} {skill["Name"]}"));
                shared.tooltip = names;
                _diagram.Add(shared);
                _diagram.Add(LabelText(names));
            }

            var root = ExplainNode.Create(_flow.Name);
            var stages = new Dictionary<ExplainNode, MobaSkillFlowStructure>();
            foreach (var stage in MobaSkillFlowStructure.Read(_flow, index)) root.Children.Add(Project(stage, stages));
            var cards = new Dictionary<ExplainNode, Button>();
            var order = new List<ExplainNode>();
            void Select(ExplainNode node)
            {
                MobaExplainSkillFlowSection.SetSelected(_selectedCard, false);
                _selected = stages[node];
                _phaseId = _selected.Phase.PhaseId;
                _selectedCard = cards[node];
                MobaExplainSkillFlowSection.SetSelected(_selectedCard, true);
                DrawInspector();
            }
            MobaExplainSkillFlowSection.DrawStages(_diagram, root.Children, SkillPhaseType.Sequence, Select, cards, order, collapsible: true);
            var match = diagnosticPath == null
                ? order.FirstOrDefault(node => ReferenceEquals(stages[node].Phase, previous))
                : order.FirstOrDefault(node => stages[node].Path == diagnosticPath);
            if (match == null && !string.IsNullOrEmpty(_phaseId))
            {
                match = order.FirstOrDefault(node => string.Equals(stages[node].Phase.PhaseId?.Trim(), _phaseId.Trim(), StringComparison.Ordinal));
                if (match == null) _diagram.Add(LabelText($"未找到指定阶段：{_phaseId}。请手动选择。"));
            }
            else if (match == null) match = order.FirstOrDefault();
            if (match != null)
            {
                Select(match);
                if (diagnosticPath != null)
                {
                    var card = cards[match];
                    _diagram.schedule.Execute(() => { if (card.panel != null) _diagram.ScrollTo(card); });
                }
            }
            else DrawInspector();

            var add = new Button(() => ChoosePhase(null)) { text = "+ 添加顶层阶段" };
            add.SetEnabled(CanEdit);
            _diagram.Add(add);
            UpdateStatus();
        }

        private static ExplainNode Project(MobaSkillFlowStructure stage, Dictionary<ExplainNode, MobaSkillFlowStructure> stages)
        {
            var phase = stage.Phase;
            var node = ExplainNode.Create(phase.DisplayTitle);
            int? duration = phase is SkillTimelinePhaseDef timeline && timeline.MobaLogicTimeline == null
                ? timeline.Timeline?.DurationMs : null;
            MobaExplainSkillFlowSection.Attach(node, new MobaExplainPhaseDetails(phase.PhaseType, phase.PhaseId, duration));
            stages.Add(node, stage);
            foreach (var child in stage.Children) node.Children.Add(Project(child, stages));
            return node;
        }

        private void DrawSkills()
        {
            if (_skillList == null) return;
            _skillList.Clear();
            var query = _search.value?.Trim() ?? string.Empty;
            foreach (var row in _content.Rows(Skills).OrderBy(row => row.Value<int>("Id")))
            {
                var id = row.Value<int>("Id");
                var title = $"#{id} {row["Name"]}";
                if (title.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var button = new Button(() =>
                {
                    _skillId = id;
                    SelectFlow(DefaultFlow(row));
                }) { text = title, tooltip = title };
                button.style.unityTextAlign = TextAnchor.MiddleLeft;
                MobaExplainSkillFlowSection.SetSelected(button, id == _skillId);
                _skillList.Add(button);
            }
        }

        private void DrawBindingTabs()
        {
            var row = Row();
            var skill = Skill;
            if (skill == null)
            {
                _diagram.Add(LabelText("未选中技能，或找不到已发布的技能记录。"));
                return;
            }
            foreach (var entry in new[] { ("预施法", skill.Value<int>("PreCastFlowId")), ("施法", skill.Value<int>("CastFlowId")) })
            {
                var button = new Button(() => SelectFlow(entry.Item2))
                { text = entry.Item2 > 0 ? $"{entry.Item1} #{entry.Item2}" : $"{entry.Item1} · 未绑定" };
                button.SetEnabled(entry.Item2 > 0);
                MobaExplainSkillFlowSection.SetSelected(button, entry.Item2 > 0 && entry.Item2 == _flowId);
                row.Add(button);
            }
            _diagram.Add(row);
        }

        private void SelectFlow(int id)
        {
            _flowId = id;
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
                if (MobaSkillFlowStructure.Add(_asset, flow, parent, phase)) SelectNewPhase(phase);
            });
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
            if (_status != null) _status.text = (_lastDirty ? "有未保存修改 · " : "") +
                (_message ?? "只编辑 SkillFlowCO；Excel 绑定仅供查看，预览读取已发布配置。");
            QueueFlowProgress();
        }

        private void QueueFlowProgress() => _refreshFlowProgress?.ExecuteLater(120);

        private void UpdateLocalBattleApplication()
        {
            if (_applyToLocalBattle == null || _applicationStatus == null) return;
            var available = MobaLocalBattleFlowApplication.CanApply(out var reason);
            _applyToLocalBattle.SetEnabled(available);
            _applyToLocalBattle.tooltip = reason ?? "重开本地战斗并确认新对局实际加载的 Flow；不写配置。";
            var status = MobaLocalBattleFlowApplication.Status;
            _applicationStatus.style.display = string.IsNullOrEmpty(status) ? DisplayStyle.None : DisplayStyle.Flex;
            var label = string.IsNullOrEmpty(status) ? string.Empty : "本地对局 · " + status;
            if (_applicationStatus.text != label) _applicationStatus.text = label;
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
