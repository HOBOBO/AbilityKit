#if UNITY_EDITOR
#nullable enable annotations
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AbilityKit.BattleScenario;
using AbilityKit.Editor.Platform.Export;
using AbilityKit.Scenario;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 战斗测试用例编辑器：作者步骤、场景前置、时间线、断言与运行结果。
    /// 积木按 <see cref="BattleBlock.Section"/> 自动落入对应区块，对应 IR 的 Actors/Setup/Obstacles vs Timeline vs Expectations 三段，
    /// 避免把声明式的世界定义、真正的时间线、跑完才判的断言混在一个扁平时间轴里。
    /// 画面播放与断言都由项目接入，编辑器负责选用例、校验及展示结果。
    /// </summary>
    public sealed partial class BattleScenarioWindow : EditorWindow
    {
        private readonly List<BattleBlock> _settings = new List<BattleBlock>();
        private readonly List<BattleBlock> _authoring = new List<BattleBlock>();
        private readonly List<BattleBlock> _setup = new List<BattleBlock>();
        private readonly List<BattleBlock> _timeline = new List<BattleBlock>();
        private readonly List<BattleBlock> _assertions = new List<BattleBlock>();
        private readonly List<string> _tags = new List<string>();
        private readonly List<SceneLibraryEntry> _sceneLibrary = new List<SceneLibraryEntry>();
        private string _caseDirectory = "Assets/BattleScenarios";
        private string _caseId = "preview-case";
        private string _displayName = string.Empty;
        private string _executionProfileId = "default";
        private string _scenarioRef = string.Empty;
        private string _scenePath = string.Empty;
        private string _sceneId = string.Empty;
        private string _sceneDisplayName = string.Empty;
        [SerializeField] private string _casePath = string.Empty;
        private string _result = string.Empty;
        private IReadOnlyList<BattleScenarioTraceNode>? _traceNodes;
        private readonly Dictionary<long, bool> _traceFoldouts = new Dictionary<long, bool>();
        private readonly Stack<EditorSnapshot> _undoStack = new Stack<EditorSnapshot>();
        private bool _developerMode;
        private Vector2 _resultScroll;
        private Vector2 _traceScroll;

        [MenuItem("Window/AbilityKit/战斗测试用例编辑器")]
        public static void Open()
        {
            var window = GetWindow<BattleScenarioWindow>("战斗测试用例编辑器");
            window.minSize = new Vector2(BattleScenarioEditorLayout.MinimumWindowWidth, 350f);
            window.Show();
        }

        private void OnEnable()
        {
            if (_cleanDraft == null) RestoreSelectedCase();
            EditorApplication.delayCall += RefreshCaseLibrary;
            RefreshCaseLibrary();
        }

        private void OnDisable() => EditorApplication.delayCall -= RefreshCaseLibrary;

        private void OnGUI()
        {
            HandleUndoShortcut();
            RefreshDisplayDraftState();
            DrawToolbar();
            DrawExecutionToolbar();
            if (_developerMode) DrawStateSyncSamplesToolbar();
            DrawWorkspace();
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button(new GUIContent("保存用例", "已有路径直接保存；新用例先选择路径。"), EditorStyles.toolbarButton, GUILayout.Width(68))) SaveCase();
                if (GUILayout.Button("浏览用例…", EditorStyles.toolbarButton, GUILayout.Width(76))) LoadCase();
                if (BattleScenarioEditorIntegration.AcceptanceTemplates.Count > 0 &&
                    GUILayout.Button("验收模板…", EditorStyles.toolbarButton, GUILayout.Width(76))) OpenAcceptanceTemplates();
                if (GUILayout.Button("场景操作", EditorStyles.toolbarDropDown, GUILayout.Width(80))) DrawSceneActions();
                if (GUILayout.Button("更多", EditorStyles.toolbarDropDown, GUILayout.Width(62))) DrawMoreCaseActions();
                GUILayout.FlexibleSpace();
            }
            if (!_developerMode) return;
            using var row = new EditorGUILayout.HorizontalScope(EditorStyles.toolbar);
            GUILayout.Label("场景引用", EditorStyles.miniLabel, GUILayout.Width(70f));
            var scenarioRef = EditorGUILayout.TextField(_scenarioRef, EditorStyles.toolbarTextField, GUILayout.MinWidth(0f));
            if (string.Equals(scenarioRef, _scenarioRef, StringComparison.Ordinal)) return;
            _scenarioRef = scenarioRef;
            _scenePath = string.Empty;
            _sceneId = string.Empty;
            _sceneDisplayName = string.Empty;
        }

        private void DrawSceneActions()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("保存场景…"), false, SaveScene);
            menu.AddItem(new GUIContent("加载场景…"), false, LoadScene);
            menu.DropDown(GUILayoutUtility.GetLastRect());
        }

        private void DrawMoreCaseActions()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("另存为／选择目录…"), false, () => SaveCase(saveAs: true));
            menu.AddItem(new GUIContent("存为模板…"), false, SaveAsTemplate);
            menu.AddItem(new GUIContent("开发者模式"), _developerMode, () => { _developerMode = !_developerMode; Repaint(); });
            if (_developerMode) menu.AddItem(new GUIContent("导入 DSL…"), false, ParseDsl);
            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent("清空草稿"), false, ClearCurrentDraft);
            menu.DropDown(GUILayoutUtility.GetLastRect());
        }

        private void ClearCurrentDraft()
        {
            PushUndo();
            _settings.Clear();
            _authoring.Clear();
            _setup.Clear();
            _timeline.Clear();
            _assertions.Clear();
            _result = string.Empty;
            ClearWorkspaceReport();
            ResetWorkspaceBrowse();
            _displayName = string.Empty;
            _executionProfileId = "default";
            _tags.Clear();
            _scenarioRef = string.Empty;
            _scenePath = string.Empty;
            _sceneId = string.Empty;
            _sceneDisplayName = string.Empty;
            _casePath = string.Empty;
            Repaint();
        }

        private void DrawSettings()
        {
            EditorGUILayout.BeginVertical();
            EditorGUILayout.LabelField("用例信息", EditorStyles.boldLabel);
            _displayName = EditorGUILayout.TextField("显示名称", _displayName);
            _caseId = EditorGUILayout.TextField("用例 ID", _caseId);
            var tags = string.Join(", ", _tags);
            EditorGUI.BeginChangeCheck();
            tags = EditorGUILayout.TextField("标签", tags);
            if (EditorGUI.EndChangeCheck())
            {
                _tags.Clear();
                foreach (var tag in tags.Split(','))
                {
                    var normalized = tag.Trim();
                    if (normalized.Length != 0 && !_tags.Contains(normalized)) _tags.Add(normalized);
                }
            }
            DrawSceneSelector();
            var profiles = BattleExecutionProfileCatalog.Profiles.OrderBy(profile => profile.Id).ToArray();
            var profileLabels = profiles.Select(profile => string.IsNullOrEmpty(profile.DisplayName)
                ? profile.Id
                : profile.DisplayName + " (" + profile.Id + ")").ToArray();
            var profileIndex = Array.FindIndex(profiles,
                profile => string.Equals(profile.Id, _executionProfileId, StringComparison.OrdinalIgnoreCase));
            if (profiles.Length != 0)
            {
                var next = EditorGUILayout.Popup("执行配置", profileIndex, profileLabels);
                if (next >= 0) _executionProfileId = profiles[next].Id;
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawSceneSelector()
        {
            var labels = new string[_sceneLibrary.Count + 1];
            labels[0] = "未选择";
            var selected = 0;
            for (var i = 0; i < _sceneLibrary.Count; i++)
            {
                labels[i + 1] = _sceneLibrary[i].Label;
                if (!string.IsNullOrEmpty(_scenePath) && PathsEqual(_scenePath, _sceneLibrary[i].Path))
                    selected = i + 1;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel("引用场景");
                EditorGUI.BeginChangeCheck();
                var next = EditorGUILayout.Popup(selected, labels);
                if (EditorGUI.EndChangeCheck())
                {
                    PushUndo();
                    try
                    {
                        if (next == 0) ClearSceneBinding();
                        else BindScene(_sceneLibrary[next - 1].Path);
                    }
                    catch (Exception ex)
                    {
                        _result = "场景绑定失败：" + ex.Message;
                    }
                }
                var refresh = new GUIContent(EditorGUIUtility.IconContent("Refresh"))
                {
                    tooltip = "刷新场景库",
                };
                if (GUILayout.Button(refresh, GUILayout.Width(24))) RefreshSceneLibrary();
            }
        }

        private static void MoveBlock(List<BattleBlock> blocks, int from, int to)
        {
            var item = blocks[from];
            blocks.RemoveAt(from);
            blocks.Insert(to, item);
        }

        private void HandleUndoShortcut()
        {
            var evt = Event.current;
            if (evt != null && evt.type == EventType.KeyDown && evt.keyCode == KeyCode.Z && evt.control)
            {
                Undo();
                evt.Use();
            }
        }

        /// <summary>把当前三段列表快照压栈（每次增/删/移动/清空/加载前调用）。</summary>
        private void PushUndo() => _undoStack.Push(CaptureEditorSnapshot());

        private EditorSnapshot CaptureEditorSnapshot()
        {
            var doc = new BattleScenarioDocument
            {
                CaseId = _caseId,
                DisplayName = _displayName,
                ScenarioRef = _scenarioRef,
                Tags = new List<string>(_tags),
                Authoring = new List<BattleBlock>(_authoring),
                ExecutionProfileId = _executionProfileId,
                Sections = CaptureSections(includeSetup: true),
            };
            return new EditorSnapshot
            {
                DocumentJson = BattleScenarioCodec.Serialize(doc),
                ScenePath = _scenePath,
                SceneId = _sceneId,
                SceneDisplayName = _sceneDisplayName,
                CasePath = _casePath,
            };
        }

        private void Undo()
        {
            if (_undoStack.Count == 0)
            {
                _result = "没有可撤销的操作";
                return;
            }

            var snapshot = _undoStack.Pop();
            var doc = BattleScenarioCodec.Parse(snapshot.DocumentJson);
            _caseId = doc.CaseId;
            _displayName = doc.DisplayName;
            _executionProfileId = doc.ExecutionProfileId;
            _scenarioRef = doc.ScenarioRef;
            _tags.Clear();
            _tags.AddRange(doc.Tags);
            _scenePath = snapshot.ScenePath;
            _sceneId = snapshot.SceneId;
            _sceneDisplayName = snapshot.SceneDisplayName;
            _casePath = snapshot.CasePath;
            _authoring.Clear();
            _authoring.AddRange(doc.Authoring);
            LoadSections(doc.Sections);
            _result = "已撤销";
        }

        private static string BlockLabel(BattleBlock block) =>
            string.IsNullOrEmpty(block.DisplayName) ? block.GetType().Name : block.DisplayName;

        private static readonly string[] SkillActions = { "cast_skill", "wait", "move_to", "move_direction", "cancel", "press", "release", "hold" };
        private static readonly string[] EndConditions = { TestEndConditionKinds.TimelineComplete, TestEndConditionKinds.Duration };

        private void DrawBlockFields(BattleBlock block, BattleBlockFieldContext context)
        {
            if (BattleBlockFieldRendererRegistry.Renderer is IContextualBattleBlockFieldRenderer contextualRenderer &&
                contextualRenderer.TryDrawFields(
                    block,
                    context))
            {
                return;
            }

            switch (block)
            {
                case ExecutionSettingsBlock execution:
                    execution.TickRate = EditorGUILayout.IntField("TickRate", execution.TickRate);
                    execution.MaxDurationMs = EditorGUILayout.IntField("MaxDurationMs", execution.MaxDurationMs);
                    execution.SettleDurationMs = EditorGUILayout.IntField("SettleDurationMs", execution.SettleDurationMs);
                    var endIndex = System.Array.IndexOf(EndConditions, execution.EndCondition);
                    if (endIndex < 0) endIndex = 0;
                    endIndex = EditorGUILayout.Popup("EndCondition", endIndex, EndConditions);
                    execution.EndCondition = EndConditions[endIndex];
                    if (execution.EndCondition == TestEndConditionKinds.Duration)
                        execution.DurationMs = EditorGUILayout.IntField("DurationMs", execution.DurationMs);
                    return;
                case CommandBlock command when command.Name == LocalCorrectionPreview.Move || command.Name == LocalCorrectionPreview.Correct:
                    DrawCorrectionCommand(command);
                    return;
                case CommandBlock command:
                    DrawWorkspaceCommand(command);
                    return;
                case DuelSetupBlock duel:
                    duel.EnvironmentProfileId = EditorGUILayout.TextField("Environment", duel.EnvironmentProfileId);
                    duel.CasterAlias = EditorGUILayout.TextField("Caster Alias", duel.CasterAlias);
                    duel.CasterHeroId = EditorGUILayout.IntField("Caster Hero", duel.CasterHeroId);
                    duel.CasterAttributeTemplateId = EditorGUILayout.IntField("Caster Attributes", duel.CasterAttributeTemplateId);
                    duel.TargetAlias = EditorGUILayout.TextField("Target Alias", duel.TargetAlias);
                    duel.TargetHeroId = EditorGUILayout.IntField("Target Hero", duel.TargetHeroId);
                    duel.TargetAttributeTemplateId = EditorGUILayout.IntField("Target Attributes", duel.TargetAttributeTemplateId);
                    duel.TargetDistance = EditorGUILayout.FloatField("Distance", duel.TargetDistance);
                    return;
                case CastSkillBlock cast:
                    cast.CasterAlias = EditorGUILayout.TextField("Caster", cast.CasterAlias);
                    cast.TargetAlias = EditorGUILayout.TextField("Target", cast.TargetAlias);
                    cast.Slot = EditorGUILayout.IntField("Skill Slot", cast.Slot);
                    cast.AtMs = EditorGUILayout.IntField("AtMs", cast.AtMs);
                    return;
                case SetEnvironmentBlock env:
                    env.ProfileId = EditorGUILayout.TextField("ProfileId", env.ProfileId);
                    return;
                case SpawnActorBlock spawn:
                    spawn.Alias = EditorGUILayout.TextField("Alias", spawn.Alias);
                    spawn.PlayerId = EditorGUILayout.TextField("PlayerId", spawn.PlayerId);
                    spawn.HeroId = EditorGUILayout.IntField("HeroId", spawn.HeroId);
                    spawn.AttributeTemplateId = EditorGUILayout.IntField("AttributeTemplateId", spawn.AttributeTemplateId);
                    var skillIdsText = string.Join(",", spawn.SkillIds ?? Array.Empty<int>());
                    skillIdsText = EditorGUILayout.TextField("SkillIds (逗号分隔)", skillIdsText);
                    spawn.SkillIds = ParseIntArray(skillIdsText);
                    spawn.TeamId = EditorGUILayout.IntField("TeamId", spawn.TeamId);
                    return;
                case TimelineStepBlock step:
                    EditorGUILayout.LabelField("时间与动作", EditorStyles.boldLabel);
                    step.AtMs = EditorGUILayout.IntField("触发时间（ms）", step.AtMs);
                    var actionIndex = System.Array.IndexOf(SkillActions, step.Action);
                    var actionLabels = new[] { actionIndex < 0 ? $"未预设：{step.Action}" : "选择动作" }
                        .Concat(SkillActions.Select(LocalAction)).ToArray();
                    var nextAction = EditorGUILayout.Popup("输入命令", actionIndex + 1, actionLabels) - 1;
                    if (nextAction >= 0 && nextAction != actionIndex) step.Action = SkillActions[nextAction];
                    EditorGUI.BeginChangeCheck();
                    var actorAlias = EditorGUILayout.TextField("执行者别名", step.ActorAlias ?? string.Empty);
                    if (EditorGUI.EndChangeCheck()) step.ActorAlias = actorAlias;
                    if (step.Action == "move_direction")
                    {
                        step.Direction = DrawOptionalScenarioVector("移动方向", step.Direction);
                    }
                    else if (step.Action != "wait")
                    {
                        EditorGUI.BeginChangeCheck();
                        var targetAlias = EditorGUILayout.TextField("目标别名", step.TargetAlias ?? string.Empty);
                        if (EditorGUI.EndChangeCheck()) step.TargetAlias = targetAlias;
                        if (step.Action != "move_to") step.Slot = EditorGUILayout.IntField("技能槽位", step.Slot);
                        step.Position = DrawOptionalScenarioVector("目标位置", step.Position);
                        if (step.Action != "move_to") step.Direction = DrawOptionalScenarioVector("瞄准方向", step.Direction);
                    }
                    return;
                case WaitBlock wait:
                    wait.AtMs = EditorGUILayout.IntField("触发时间（ms）", wait.AtMs);
                    wait.DurationMs = EditorGUILayout.IntField("等待时长（ms）", wait.DurationMs);
                    return;
                case MoveToBlock move:
                    move.AtMs = EditorGUILayout.IntField("触发时间（ms）", move.AtMs);
                    move.ActorAlias = EditorGUILayout.TextField("执行者别名", move.ActorAlias);
                    move.Position = DrawOptionalScenarioVector("目的地", move.Position);
                    return;
                case PlaceObstacleBlock obstacle:
                    obstacle.ObstacleId = EditorGUILayout.TextField("障碍标识", obstacle.ObstacleId);
                    obstacle.Shape = EditorGUILayout.TextField("形状", obstacle.Shape);
                    obstacle.CollisionProfileId = EditorGUILayout.TextField("碰撞配置", obstacle.CollisionProfileId);
                    obstacle.Position = DrawScenarioVector("位置", obstacle.Position);
                    obstacle.Size = DrawScenarioVector("尺寸", obstacle.Size);
                    return;
                case BattleCompositeBlock composite:
                    EditorGUILayout.LabelField($"复合积木（{composite.Children.Count} 个子积木）");
                    return;
            }

            // 项目自定义积木：先查注册的渲染器（如 MOBA 断言积木的下拉框）
            if (BattleBlockFieldRendererRegistry.Renderer?.TryDrawFields(block) == true) return;

            // 未知积木（项目自定义）：反射渲染可编辑字段（string/int/float/bool/enum）
            foreach (var prop in block.GetType().GetProperties())
            {
                if (!prop.CanWrite || IsInitOnly(prop)) continue;
                var value = prop.GetValue(block);
                if (value is string s) prop.SetValue(block, EditorGUILayout.TextField(prop.Name, s));
                else if (value is int i) prop.SetValue(block, EditorGUILayout.IntField(prop.Name, i));
                else if (value is float f) prop.SetValue(block, EditorGUILayout.FloatField(prop.Name, f));
                else if (value is bool b) prop.SetValue(block, EditorGUILayout.Toggle(prop.Name, b));
                else if (value is Enum en) prop.SetValue(block, EditorGUILayout.EnumPopup(prop.Name, en));
            }
        }

        private static void DrawWorkspaceCommand(CommandBlock command)
        {
            EditorGUILayout.LabelField("命令与路由", EditorStyles.boldLabel);
            command.Name = EditorGUILayout.TextField("命令名", command.Name);
            command.AtMs = EditorGUILayout.IntField("触发时间（ms）", command.AtMs);
            EditorGUI.BeginChangeCheck();
            var actor = EditorGUILayout.TextField("执行者别名（可选）", command.ActorAlias ?? string.Empty);
            if (EditorGUI.EndChangeCheck()) command.ActorAlias = actor;
            EditorGUI.BeginChangeCheck();
            var target = EditorGUILayout.TextField("目标别名（可选）", command.TargetAlias ?? string.Empty);
            if (EditorGUI.EndChangeCheck()) command.TargetAlias = target;
            if (command.Parameters.Count == 0) return;

            GUILayout.Space(6f);
            EditorGUILayout.LabelField("已有命令参数", EditorStyles.boldLabel);
            Dictionary<string, string>? changes = null;
            foreach (var parameter in command.Parameters)
            {
                EditorGUI.BeginChangeCheck();
                var value = EditorGUILayout.DelayedTextField(parameter.Key, parameter.Value);
                if (!EditorGUI.EndChangeCheck()) continue;
                changes ??= new Dictionary<string, string>(command.Parameters);
                changes[parameter.Key] = value;
            }
            if (changes != null) command.Parameters = changes;
        }

        internal static TestVector3? DrawOptionalScenarioVector(string label, TestVector3? value)
        {
            if (!EditorGUILayout.ToggleLeft(label + "（显式指定）", value.HasValue)) return null;
            return DrawScenarioVector(label, value.GetValueOrDefault());
        }

        private static TestVector3 DrawScenarioVector(string label, TestVector3 value)
        {
            EditorGUI.BeginChangeCheck();
            var edited = EditorGUILayout.Vector3Field(label, new Vector3((float)value.X, (float)value.Y, (float)value.Z));
            return EditorGUI.EndChangeCheck() ? new TestVector3(edited.x, edited.y, edited.z) : value;
        }

        private static bool IsInitOnly(System.Reflection.PropertyInfo property)
        {
            var setter = property.SetMethod;
            if (setter == null) return false;
            foreach (var modifier in setter.ReturnParameter.GetRequiredCustomModifiers())
            {
                if (modifier.FullName == "System.Runtime.CompilerServices.IsExternalInit") return true;
            }
            return false;
        }

        private static int[] ParseIntArray(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Array.Empty<int>();
            var parts = text.Split(',');
            var result = new List<int>(parts.Length);
            foreach (var part in parts)
            {
                if (int.TryParse(part.Trim(), out var value)) result.Add(value);
            }
            return result.ToArray();
        }

        private void DrawResult(float width)
        {
            var text = _showWorkspaceMessage ? _result : _workspaceReport;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("‹ 返回编辑", EditorStyles.toolbarButton, GUILayout.Width(78f)))
                {
                    _workspacePage = _pageBeforeReport;
                    RefreshResultView();
                }
                if (_showWorkspaceMessage)
                {
                    if (GUILayout.Button("查看执行报告", EditorStyles.toolbarButton, GUILayout.Width(90f)))
                    {
                        OpenWorkspaceReport();
                        RefreshResultView();
                    }
                }
                else if (!string.IsNullOrWhiteSpace(_result) &&
                    GUILayout.Button("最近操作", EditorStyles.toolbarButton, GUILayout.Width(74f)))
                {
                    OpenWorkspaceMessage();
                    RefreshResultView();
                }
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(text)))
                    if (GUILayout.Button(_showWorkspaceMessage ? "复制消息" : "复制报告", EditorStyles.toolbarButton, GUILayout.Width(68f)))
                        EditorGUIUtility.systemCopyBuffer = text;
            }
            if (_showWorkspaceMessage)
                EditorGUILayout.LabelField("最近操作", EditorStyles.boldLabel);
            else if (_reportKind != WorkspaceReportKind.None)
            {
                DrawWorkspaceReportOverview();
                if (_traceNodes is { Count: > 0 }) DrawResultTabs();
            }
            if (_showResultTrace)
            {
                using var traceScroll = new EditorGUILayout.ScrollViewScope(_traceScroll);
                _traceScroll = traceScroll.scrollPosition;
                DrawTraceTree();
                return;
            }
            using var resultScroll = new EditorGUILayout.ScrollViewScope(_resultScroll);
            _resultScroll = resultScroll.scrollPosition;
            if (string.IsNullOrWhiteSpace(text))
                EditorGUILayout.HelpBox("先校验草稿，或保存用例后运行断言。", MessageType.Info);
            else if (!_showWorkspaceMessage && _reportIssues.Count > 0)
            {
                EditorGUILayout.LabelField($"需处理的问题（{_reportIssues.Count}）", EditorStyles.boldLabel);
                for (var index = 0; index < _reportIssues.Count; index++)
                    DrawReportText($"{index + 1}. {_reportIssues[index]}", width);
            }
            else if (!_showWorkspaceMessage && _reportFailures.Count > 0)
            {
                DrawWorkspaceAssertionFailures(width);
                var showRaw = EditorGUILayout.Foldout(_showRawAssertionReport, "原始报告（含其他判定）", true);
                if (showRaw != _showRawAssertionReport)
                {
                    _showRawAssertionReport = showRaw;
                    RefreshResultView();
                }
                if (_showRawAssertionReport) DrawReportText(text, width);
            }
            else
                DrawReportText(text, width);
        }

        private void DrawWorkspaceAssertionFailures(float width)
        {
            EditorGUILayout.LabelField($"溯源断言问题（{_reportFailures.Count}）", EditorStyles.boldLabel);
            foreach (var (failure, row) in _reportFailures)
            {
                using var card = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                if (row != null)
                    GUILayout.Label(row.SourceTitle, EditorStyles.wordWrappedMiniLabel);
                DrawReportText("预期：" + failure.Expected, width - 12f);
                EditorGUILayout.HelpBox(failure.Actual, MessageType.Warning);
                if (row == null) continue;
                using var actions = new EditorGUILayout.HorizontalScope();
                using var disabled = new EditorGUI.DisabledScope(_displayReportStale || _reportDraft == null);
                if (GUILayout.Button("定位原断言 ↗", EditorStyles.miniButton, GUILayout.Width(108f)))
                {
                    if (!TryLocateReportAssertion(row)) _displayReportStale = true;
                    RefreshResultView();
                }
            }
        }

        private static void DrawReportText(string text, float width) =>
            EditorGUILayout.SelectableLabel(text, EditorStyles.wordWrappedLabel,
                GUILayout.MinHeight(EditorStyles.wordWrappedLabel.CalcHeight(new GUIContent(text), Mathf.Max(200, width - 28f)) + 12));

        private void DrawWorkspaceReportOverview()
        {
            var source = _reportKind switch
            {
                WorkspaceReportKind.DraftValidation => "配置校验 · 编辑中的草稿",
                WorkspaceReportKind.SavedAssertions => "运行断言 · 已保存用例",
                _ => "批量运行 · 目录内的用例"
            };
            var (verdict, severity, next) = _reportOutcome switch
            {
                WorkspaceReportOutcome.Passed when _reportKind == WorkspaceReportKind.DraftValidation =>
                    ("配置校验通过", MessageType.Info, "只检查了配置，未运行战斗。"),
                WorkspaceReportOutcome.Passed => ("断言通过", MessageType.Info, ""),
                WorkspaceReportOutcome.InvalidConfiguration => ("配置校验未通过", MessageType.Warning, "请根据下方问题修改配置；本次未运行战斗。"),
                WorkspaceReportOutcome.AssertionsFailed => ("断言未通过", MessageType.Warning, "用例已执行，请核对报告中的预期与实际；可查看本次采集的溯源。"),
                WorkspaceReportOutcome.ExecutionError => ("运行异常", MessageType.Error, "未得到有效的执行判定；请先检查下方错误。"),
                _ => ("批量运行结束", MessageType.Info, "各用例是否通过以下方报告为准。")
            };
            using var card = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            EditorGUILayout.LabelField(source + (string.IsNullOrWhiteSpace(_reportCaseTitle) ? string.Empty : " · " + _reportCaseTitle), EditorStyles.wordWrappedMiniLabel);
            if (_reportOutcome == WorkspaceReportOutcome.AssertionsFailed && !(_traceNodes is { Count: > 0 }))
                next = "用例已执行，请核对报告中的预期与实际；本次没有可展示的溯源。";
            EditorGUILayout.HelpBox(string.IsNullOrEmpty(next) ? verdict : verdict + "：" + next, severity);
            if (_displayReportStale && _reportDraft != null)
                EditorGUILayout.HelpBox("这是旧报告，当前草稿已有修改。请重新校验，或保存后重新运行断言。", MessageType.Warning);
            if (_reportOutcome == WorkspaceReportOutcome.AssertionsFailed)
            {
                using var actions = new EditorGUILayout.HorizontalScope();
                if (GUILayout.Button("检查验收断言 ↗", EditorStyles.miniButton, GUILayout.Width(120f)))
                {
                    _workspacePage = WorkspacePage.Assertions;
                    RefreshResultView();
                }
            }
        }

        private void RefreshResultView()
        {
            GUI.FocusControl(null);
            Repaint();
            GUIUtility.ExitGUI();
        }

        private void DrawResultTabs()
        {
            var trace = GUILayout.Toolbar(_showResultTrace ? 1 : 0, ResultTabs, EditorStyles.toolbarButton) == 1;
            if (trace == _showResultTrace) return;
            _showResultTrace = trace;
            RefreshResultView();
        }

        private void DrawTraceTree()
        {
            if (_traceNodes == null || _traceNodes.Count == 0)
            {
                EditorGUILayout.HelpBox("运行后这里展示命中链路（trace 树）", MessageType.None);
                return;
            }

            var childrenByParent = new Dictionary<long, List<BattleScenarioTraceNode>>();
            foreach (var node in _traceNodes)
            {
                if (!childrenByParent.TryGetValue(node.ParentId, out var list))
                    childrenByParent[node.ParentId] = list = new List<BattleScenarioTraceNode>();
                list.Add(node);
            }

            var roots = _traceNodes.Where(n => n.ParentId == 0 || n.Id == n.RootId).OrderBy(n => n.Frame).ToList();
            foreach (var root in roots)
                DrawTraceNode(root, childrenByParent, 0);
        }

        private void DrawTraceNode(BattleScenarioTraceNode node, Dictionary<long, List<BattleScenarioTraceNode>> childrenByParent, int depth)
        {
            var label = node.Kind + (node.ConfigId != 0 ? "(" + node.ConfigId + ")" : "");
            var hasChildren = childrenByParent.TryGetValue(node.Id, out var children) && children.Count > 0;

            EditorGUI.indentLevel = depth;
            if (hasChildren)
            {
                var expanded = _traceFoldouts.TryGetValue(node.Id, out var e) ? e : true;
                expanded = EditorGUILayout.Foldout(expanded, label, true);
                _traceFoldouts[node.Id] = expanded;
                if (expanded)
                    foreach (var child in children.OrderBy(c => c.Frame))
                        DrawTraceNode(child, childrenByParent, depth + 1);
            }
            else
            {
                EditorGUILayout.LabelField(label);
            }
            EditorGUI.indentLevel = 0;
        }

        internal void ValidateCurrent()
        {
            _traceNodes = null;
            _traceFoldouts.Clear();
            try
            {
                var scenario = CompileCurrent();
                var errors = ValidateCompiledScenario(scenario);
                if (errors.Count == 0)
                {
                    _result = "草稿校验通过";
                    PublishWorkspaceReport(_result + "\n\n" + FormatScenario(scenario), WorkspaceReportKind.DraftValidation,
                        WorkspaceReportOutcome.Passed, open: false);
                }
                else
                {
                    _result = "草稿校验未通过";
                    PublishWorkspaceReport(_result + "\n\n" + string.Join("\n", errors), WorkspaceReportKind.DraftValidation,
                        WorkspaceReportOutcome.InvalidConfiguration, open: true, issues: errors);
                }
            }
            catch (Exception ex)
            {
                _result = "草稿校验未通过";
                PublishWorkspaceReport(_result + "\n\n" + ex.Message, WorkspaceReportKind.DraftValidation,
                    WorkspaceReportOutcome.InvalidConfiguration, open: true, issues: new[] { ex.Message });
            }
        }

        internal void RunSavedAssertions()
        {
            string path;
            try
            {
                if (!TryGetSavedCasePath(out path))
                {
                    OpenWorkspaceMessage();
                    return;
                }
            }
            catch (Exception ex)
            {
                _result = "无法读取已保存用例：" + ex.Message;
                OpenWorkspaceMessage();
                return;
            }

            _traceNodes = null;
            _traceFoldouts.Clear();
            var outcome = WorkspaceReportOutcome.ExecutionError;
            IReadOnlyList<string>? issues = null;
            IReadOnlyList<BattleScenarioAssertionFailure>? failures = null;
            try
            {
                TestScenario scenario;
                IReadOnlyList<string> errors;
                try
                {
                    scenario = BattleScenarioCompiler.CompileFile(path);
                    errors = ValidateCompiledScenario(scenario);
                }
                catch (Exception error)
                {
                    outcome = WorkspaceReportOutcome.InvalidConfiguration;
                    issues = new[] { error.Message };
                    _result = "编译校验失败：\n" + error.Message;
                    return;
                }
                if (errors.Count > 0)
                {
                    outcome = WorkspaceReportOutcome.InvalidConfiguration;
                    issues = errors;
                    _result = "编译校验失败：\n" + string.Join("\n", errors);
                    return;
                }
                var runner = BattleScenarioRunnerRegistry.Runner;
                if (runner == null)
                {
                    _result = "项目未注册断言运行器。";
                    return;
                }
                var runResult = runner.Run(scenario);
                outcome = runResult.Passed ? WorkspaceReportOutcome.Passed : WorkspaceReportOutcome.AssertionsFailed;
                _result = (runResult.Passed ? "断言通过" : "断言未通过") + " · " + FocusCaseTitle + "\n\n" + runResult.Summary;
                _traceNodes = runResult.Trace;
                if (!runResult.Passed) failures = runResult.AssertionFailures;
            }
            catch (Exception ex)
            {
                _result = "运行异常：" + ex.Message;
                _traceNodes = null;
            }
            finally
            {
                PublishWorkspaceReport(_result, WorkspaceReportKind.SavedAssertions, outcome, open: true, issues: issues, failures: failures);
            }
        }

        private void RunBatch()
        {
            var batchRunner = BattleScenarioRunnerRegistry.BatchRunner;
            if (batchRunner == null)
            {
                _result = "未注册 IBattleScenarioBatchRunner（项目在编辑器里注册自己的批量运行器，如 MobaBattleScenarioRunner）。";
                OpenWorkspaceMessage();
                return;
            }

            var directory = EditorUtility.OpenFolderPanel("选择 .battlescenario 目录",
                _casePath.Length == 0 ? _caseDirectory : Path.GetDirectoryName(_casePath), "");
            if (string.IsNullOrEmpty(directory))
            {
                _result = "已取消批量运行。";
                return;
            }

            _traceNodes = null;
            _traceFoldouts.Clear();
            var outcome = WorkspaceReportOutcome.Completed;
            try
            {
                _result = "批量运行: " + directory + "\n\n" + batchRunner.RunDirectory(directory);
            }
            catch (Exception ex)
            {
                _result = "批量运行异常：" + ex.Message;
                outcome = WorkspaceReportOutcome.ExecutionError;
            }
            PublishWorkspaceReport(_result, WorkspaceReportKind.Batch, outcome, open: true);
        }

        private void SaveAsTemplate()
        {
            if (_authoring.Count == 0 && _settings.Count == 0 && _setup.Count == 0 && _timeline.Count == 0 && _assertions.Count == 0)
            {
                _result = "当前没有积木可存为模板";
                return;
            }

            var dialog = CreateInstance<SaveTemplateDialog>();
            dialog.OnConfirm = name =>
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    _result = "模板名不能为空";
                    return;
                }

                // 快照当前三段（克隆，避免之后编辑流程污染模板）。
                var blocks = (_authoring.Count != 0 ? _authoring : AllBlocks())
                    .Select(BattleScenarioCodec.CloneBlock)
                    .ToList();
                BattleScenarioTemplateStore.Save(name, blocks);
                BattleBlockPalette.Register(BattleScenarioTemplateStore.Category, new BattleCompositeBlock { Id = name, DisplayName = name, Children = blocks });
                _result = "已存为模板: " + name;
            };
            dialog.ShowUtility();
        }

        private void OpenAcceptanceTemplates()
        {
            var dialog = CreateInstance<AcceptanceTemplateDialog>();
            dialog.titleContent = new GUIContent("从验收模板新建用例");
            dialog.minSize = new Vector2(430, 240);
            dialog.Templates = BattleScenarioEditorIntegration.AcceptanceTemplates.ToArray();
            dialog.OnCreate = CreateAcceptanceDraft;
            dialog.ShowUtility();
        }

        internal void CreateAcceptanceDraft(BattleScenarioAcceptanceTemplate template)
        {
            var draft = CompileDslDraft(template.Dsl, template.ResolveScenePath());
            draft.Document.DisplayName = template.Title;
            var developerMode = _developerMode;
            PushUndo();
            LoadDocument(draft.Document, string.Empty, draft.ScenePath, draft.Scene);
            _developerMode = developerMode;
            _traceNodes = null;
            _result = "已生成验收草稿：" + template.Title;
            Repaint();
        }

        private void ParseDsl()
        {
            RefreshSceneLibrary();
            var dialog = CreateInstance<DslDialog>();
            dialog.titleContent = new GUIContent("DSL → 战斗预设");
            dialog.minSize = new Vector2(580, 440);
            dialog.ScenePaths = _sceneLibrary.Select(item => item.Path).ToArray();
            dialog.SceneOptions = new[] { "使用文本内场景 / 自包含环境" }.Concat(_sceneLibrary.Select(item => item.Label)).ToArray();
            dialog.OnValidate = (text, scene) => ScenarioCodec.Serialize(CompileDslDraft(text, scene).Scenario);
            dialog.OnImport = (text, scene) =>
            {
                var draft = CompileDslDraft(text, scene);
                PushUndo();
                LoadDocument(draft.Document, string.Empty, draft.ScenePath, draft.Scene);
                _traceNodes = null;
                _result = "已导入 DSL 草稿";
            };
            dialog.OnSave = (text, scene) =>
            {
                var draft = CompileDslDraft(text, scene);
                var path = EditorUtility.SaveFilePanel("另存为战斗预设", CaseSaveDirectory(_casePath), draft.Document.CaseId, "battlescenario");
                if (string.IsNullOrEmpty(path)) return false;
                SaveDslPreset(draft.Document, draft.ScenePath, path);
                SelectCase(path);
                return true;
            };
            dialog.ShowUtility();
        }

        internal (BattleScenarioDocument Document, string ScenePath, BattleSceneDocument? Scene, TestScenario Scenario)
            CompileDslDraft(string text, string? selectedScene = null)
        {
            var document = BattleScenarioRunnerRegistry.DocumentDslParser(_caseId, text);
            if (!string.IsNullOrEmpty(selectedScene) && !string.IsNullOrWhiteSpace(document.ScenarioRef))
                throw new InvalidOperationException("场景只能从下拉框或 DSL 的 scene 语句中选择一次。");

            var ownerPath = string.IsNullOrEmpty(_casePath) ? Path.Combine(_caseDirectory, "dsl-draft.battlescenario") : _casePath;
            var sceneRef = selectedScene ?? document.ScenarioRef;
            var scenePath = string.IsNullOrWhiteSpace(sceneRef) ? string.Empty : BattleScenarioCodec.ResolveScenePath(ownerPath, sceneRef);
            var scene = scenePath.Length == 0 ? null : BattleScenarioCodec.LoadScene(scenePath);
            document.ScenarioRef = scenePath.Length == 0 ? string.Empty : MakeRelativeAssetReference(ownerPath, scenePath);
            var scenario = BattleScenarioCompiler.Compile(document, _ => scene!);
            var errors = ValidateCompiledScenario(scenario);
            if (errors.Count != 0) throw new InvalidOperationException(string.Join("\n", errors));
            return (document, scenePath, scene, scenario);
        }

        internal static IReadOnlyList<string> ValidateCompiledScenario(TestScenario scenario)
        {
            var errors = TestScenarioValidator.Validate(scenario);
            if (errors.Count != 0) return errors;
            return BattleScenarioEditorIntegration.ValidateProjectScenario?.Invoke(scenario) ?? Array.Empty<string>();
        }

        internal static void SaveDslPreset(BattleScenarioDocument document, string scenePath, string path)
        {
            document.ScenarioRef = scenePath.Length == 0 ? string.Empty : MakeRelativeAssetReference(path, scenePath);
            BattleScenarioDocumentValidator.ThrowIfInvalid(document);
            EditorAtomicFileWriter.WriteAllText(path, BattleScenarioCodec.Serialize(document));
        }

        private void SaveCase(bool saveAs = false)
        {
            var path = _casePath;
            if (saveAs || string.IsNullOrEmpty(path))
            {
                var directory = CaseSaveDirectory(path);
                var name = string.IsNullOrEmpty(path) ? _caseId : Path.GetFileNameWithoutExtension(path);
                path = EditorUtility.SaveFilePanel("保存战斗测试用例", directory, name, "battlescenario");
            }
            if (!string.IsNullOrEmpty(path)) TrySaveCaseToPath(path);
        }

        private string CaseSaveDirectory(string path) => Directory.Exists(_caseGroupDirectory) ? _caseGroupDirectory :
            string.IsNullOrEmpty(path) ? _caseDirectory : Path.GetDirectoryName(path) ?? _caseDirectory;

        internal bool TrySaveCaseToPath(string path)
        {
            try
            {
                path = Path.GetFullPath(path);
                if (!string.IsNullOrEmpty(_casePath) && PathsEqual(path, _casePath) && !FileMatchesSavedText(path, _savedCaseSource))
                {
                    _result = "磁盘上的用例已变化或已删除。请另存草稿，或重新加载用例。";
                    OpenWorkspaceMessage();
                    return false;
                }
                if (!string.IsNullOrWhiteSpace(_scenarioRef) && _setup.Count != 0 && string.IsNullOrEmpty(_scenePath))
                {
                    _result = "当前环境尚未绑定场景资产，请先保存或加载场景。";
                    OpenWorkspaceMessage();
                    return false;
                }
                if (!string.IsNullOrWhiteSpace(_scenarioRef) && !string.IsNullOrEmpty(_scenePath) && !SceneSetupMatchesFile())
                {
                    _result = "引用场景有尚未保存的修改，请先保存场景。";
                    OpenWorkspaceMessage();
                    return false;
                }
                var document = CreateCaseDocument();
                if (!string.IsNullOrEmpty(_scenePath)) document.ScenarioRef = MakeRelativeAssetReference(path, _scenePath);
                BattleScenarioDocumentValidator.ThrowIfInvalid(document);
                var scenePath = string.IsNullOrWhiteSpace(document.ScenarioRef)
                    ? string.Empty : BattleScenarioCodec.ResolveScenePath(path, document.ScenarioRef);
                var sceneSource = scenePath.Length == 0 ? null : File.ReadAllText(scenePath);
                var source = BattleScenarioCodec.Serialize(document);
                EditorAtomicFileWriter.WriteAllText(path, source);
                _casePath = Path.GetFullPath(path);
                _scenarioRef = document.ScenarioRef;
                RememberSavedCase(source, scenePath, sceneSource);
                RefreshCaseLibrary();
                _result = "已保存: " + path;
                return true;
            }
            catch (Exception error)
            {
                _result = "保存失败：" + error.Message;
                OpenWorkspaceMessage();
                return false;
            }
        }

        private void LoadCase()
        {
            var path = EditorUtility.OpenFilePanel("加载战斗测试用例", _caseDirectory, "battlescenario");
            if (string.IsNullOrEmpty(path)) return;
            SelectCase(path);
        }

        private void SaveScene()
        {
            var defaultName = string.IsNullOrWhiteSpace(_scenarioRef)
                ? "battle-scene"
                : Path.GetFileNameWithoutExtension(_scenarioRef);
            var path = EditorUtility.SaveFilePanel("保存战斗场景", _caseDirectory, defaultName + ".battlescene", "battlescene");
            if (string.IsNullOrEmpty(path)) return;

            if (string.IsNullOrWhiteSpace(_sceneId)) _sceneId = Path.GetFileNameWithoutExtension(path);
            var scene = CreateSceneDocument(_sceneId);
            BattleScenarioDocumentValidator.ThrowIfInvalid(scene);
            EditorAtomicFileWriter.WriteAllText(path, BattleScenarioCodec.SerializeScene(scene));
            _scenePath = path;
            _scenarioRef = _casePath.Length == 0
                ? Path.GetFileName(path)
                : MakeRelativeAssetReference(_casePath, path);
            RefreshSceneLibrary();
            _result = "已保存场景: " + path;
        }

        private void LoadScene()
        {
            var path = EditorUtility.OpenFilePanel("加载战斗场景", _caseDirectory, "battlescene");
            if (string.IsNullOrEmpty(path)) return;
            var scene = BattleScenarioCodec.LoadScene(path);
            BattleScenarioDocumentValidator.ThrowIfInvalid(scene);
            PushUndo();
            BindScene(path, scene);
            _result = "已加载场景: " + path;
        }

        private void RefreshSceneLibrary()
        {
            _sceneLibrary.Clear();
            var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(_caseDirectory)) directories.Add(Path.GetFullPath(_caseDirectory));
            if (!string.IsNullOrEmpty(_casePath))
            {
                var caseDirectory = Path.GetDirectoryName(Path.GetFullPath(_casePath));
                if (!string.IsNullOrEmpty(caseDirectory) && Directory.Exists(caseDirectory))
                    directories.Add(caseDirectory);
            }
            if (!string.IsNullOrEmpty(_scenePath))
            {
                var sceneDirectory = Path.GetDirectoryName(Path.GetFullPath(_scenePath));
                if (!string.IsNullOrEmpty(sceneDirectory) && Directory.Exists(sceneDirectory))
                    directories.Add(sceneDirectory);
            }

            foreach (var directory in directories)
            foreach (var path in Directory.GetFiles(directory, "*.battlescene", SearchOption.AllDirectories)
                         .OrderBy(value => value, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var scene = BattleScenarioCodec.LoadScene(path);
                    BattleScenarioDocumentValidator.ThrowIfInvalid(scene);
                    var name = string.IsNullOrWhiteSpace(scene.DisplayName) ? scene.SceneId : scene.DisplayName;
                    _sceneLibrary.Add(new SceneLibraryEntry
                    {
                        Path = Path.GetFullPath(path),
                        Label = name + "  [" + Path.GetFileName(path) + "]",
                    });
                }
                catch
                {
                    // Invalid assets remain loadable through the developer file picker for diagnosis.
                }
            }
        }

        private void BindScene(string path, BattleSceneDocument? loadedScene = null)
        {
            var scene = loadedScene ?? BattleScenarioCodec.LoadScene(path);
            BattleScenarioDocumentValidator.ThrowIfInvalid(scene);
            _setup.Clear();
            _setup.AddRange(scene.GetOrderedBlocks());
            _scenePath = Path.GetFullPath(path);
            _sceneId = scene.SceneId;
            _sceneDisplayName = scene.DisplayName;
            var ownerPath = string.IsNullOrEmpty(_casePath)
                ? Path.Combine(_caseDirectory, _caseId + ".battlescenario")
                : _casePath;
            _scenarioRef = MakeRelativeAssetReference(ownerPath, _scenePath);
            RefreshSceneLibrary();
        }

        private void ClearSceneBinding()
        {
            _setup.Clear();
            _scenarioRef = string.Empty;
            _scenePath = string.Empty;
            _sceneId = string.Empty;
            _sceneDisplayName = string.Empty;
        }

        private static bool PathsEqual(string left, string right) => string.Equals(
            Path.GetFullPath(left),
            Path.GetFullPath(right),
            StringComparison.OrdinalIgnoreCase);

        /// <summary>按规范顺序（构建前置 → 流程驱动 → 验收断言）拼回一份积木列表，供编译/保存。</summary>
        private List<BattleBlock> AllBlocks()
        {
            var all = new List<BattleBlock>(_settings.Count + _setup.Count + _timeline.Count + _assertions.Count);
            all.AddRange(_settings);
            all.AddRange(_setup);
            all.AddRange(_timeline);
            all.AddRange(_assertions);
            return all;
        }

        private List<BattleBlock> ListFor(BattleBlock block) => block.Section switch
        {
            BattleBlockSection.Settings => _settings,
            BattleBlockSection.Timeline => _timeline,
            BattleBlockSection.Assertion => _assertions,
            _ => _setup,
        };

        private void LoadBlocks(IEnumerable<BattleBlock> blocks)
        {
            _settings.Clear();
            _setup.Clear();
            _timeline.Clear();
            _assertions.Clear();
            foreach (var block in blocks) ListFor(block).Add(block);
        }

        private BattleScenarioSections CaptureSections(bool includeSetup)
        {
            return new BattleScenarioSections
            {
                Settings = new List<BattleBlock>(_settings),
                Setup = includeSetup ? new List<BattleBlock>(_setup) : new List<BattleBlock>(),
                Timeline = new List<BattleBlock>(_timeline),
                Assertions = new List<BattleBlock>(_assertions),
            };
        }

        private void LoadSections(BattleScenarioSections sections)
        {
            _settings.Clear();
            _setup.Clear();
            _timeline.Clear();
            _assertions.Clear();
            _settings.AddRange(sections.Settings);
            _setup.AddRange(sections.Setup);
            _timeline.AddRange(sections.Timeline);
            _assertions.AddRange(sections.Assertions);
        }

        private BattleScenarioDocument CreateCaseDocument()
        {
            return new BattleScenarioDocument
            {
                CaseId = _caseId,
                DisplayName = _displayName,
                ScenarioRef = _scenarioRef,
                Tags = new List<string>(_tags),
                Authoring = new List<BattleBlock>(_authoring),
                ExecutionProfileId = _executionProfileId,
                Sections = _authoring.Count == 0
                    ? CaptureSections(includeSetup: string.IsNullOrWhiteSpace(_scenarioRef))
                    : new BattleScenarioSections(),
            };
        }

        private BattleSceneDocument CreateSceneDocument(string sceneId)
        {
            return new BattleSceneDocument
            {
                SceneId = sceneId,
                DisplayName = _sceneDisplayName,
                Sections = new BattleScenarioSections { Setup = new List<BattleBlock>(_setup) },
            };
        }

        private TestScenario CompileCurrent()
        {
            var document = CreateCaseDocument();
            if (string.IsNullOrWhiteSpace(document.ScenarioRef))
                return BattleScenarioCompiler.Compile(document);

            return BattleScenarioCompiler.Compile(document, reference =>
            {
                if (_setup.Count != 0)
                {
                    if (string.IsNullOrEmpty(_scenePath))
                        throw new InvalidOperationException("当前 Setup 尚未绑定场景资产，请先保存或加载场景。");
                    return CreateSceneDocument(Path.GetFileNameWithoutExtension(reference));
                }
                var ownerPath = string.IsNullOrEmpty(_casePath)
                    ? Path.Combine(_caseDirectory, _caseId + ".battlescenario")
                    : _casePath;
                return BattleScenarioCodec.LoadScene(BattleScenarioCodec.ResolveScenePath(ownerPath, reference));
            });
        }

        private void LoadDocument(BattleScenarioDocument document, string ownerPath, string scenePath, BattleSceneDocument? scene)
        {
            ResetWorkspaceBrowse();
            _caseId = document.CaseId;
            _displayName = document.DisplayName;
            _executionProfileId = document.ExecutionProfileId;
            _scenarioRef = document.ScenarioRef;
            _tags.Clear();
            _tags.AddRange(document.Tags);
            _casePath = ownerPath;
            _scenePath = string.Empty;
            _sceneId = string.Empty;
            _sceneDisplayName = string.Empty;

            _authoring.Clear();
            _authoring.AddRange(document.Authoring);
            if (_authoring.Count == 0)
            {
                var sections = document.Sections.HasBlocks
                    ? document.Sections
                    : BattleScenarioSections.FromBlocks(document.Blocks);
                LoadSections(sections);
                _developerMode = true;
            }
            else
            {
                LoadSections(new BattleScenarioSections());
                _developerMode = false;
            }
            if (scene != null)
            {
                _scenePath = scenePath;
                _sceneId = scene.SceneId;
                _sceneDisplayName = scene.DisplayName;
                _setup.Clear();
                _setup.AddRange(scene.GetOrderedBlocks());
            }
            RefreshSceneLibrary();
        }

        private bool SceneSetupMatchesFile()
        {
            if (string.IsNullOrEmpty(_scenePath) || !File.Exists(_scenePath)) return false;
            var savedScene = BattleScenarioCodec.LoadScene(_scenePath);
            BattleScenarioDocumentValidator.ThrowIfInvalid(savedScene);
            return string.Equals(
                SerializeSetup(savedScene.GetOrderedBlocks()),
                SerializeSetup(_setup),
                StringComparison.Ordinal);
        }

        private static string SerializeSetup(IEnumerable<BattleBlock> blocks)
        {
            return BattleScenarioCodec.SerializeScene(new BattleSceneDocument
            {
                SceneId = "comparison",
                Sections = new BattleScenarioSections { Setup = new List<BattleBlock>(blocks) },
            });
        }

        private static string MakeRelativeAssetReference(string ownerPath, string referencedPath)
        {
            var ownerDirectory = Path.GetDirectoryName(Path.GetFullPath(ownerPath)) ?? Directory.GetCurrentDirectory();
            var ownerUri = new Uri(ownerDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar);
            var referenceUri = new Uri(Path.GetFullPath(referencedPath));
            return Uri.UnescapeDataString(ownerUri.MakeRelativeUri(referenceUri).ToString()).Replace('/', Path.DirectorySeparatorChar);
        }

        private sealed class EditorSnapshot
        {
            public string DocumentJson = string.Empty;
            public string ScenePath = string.Empty;
            public string SceneId = string.Empty;
            public string SceneDisplayName = string.Empty;
            public string CasePath = string.Empty;
        }

        private sealed class SceneLibraryEntry
        {
            public string Path = string.Empty;
            public string Label = string.Empty;
        }

        private static string FormatScenario(TestScenario scenario)
        {
            var sb = new StringBuilder();
            sb.AppendLine("CaseId: " + scenario.CaseId);
            sb.AppendLine("EnvironmentProfileId: " + (scenario.EnvironmentProfileId ?? "(未设置)"));
            var execution = scenario.ResolveExecution();
            sb.AppendLine($"Execution: tickRate={execution.TickRate}, max={execution.MaxDurationMs}ms, settle={execution.SettleDurationMs}ms");
            sb.AppendLine($"EndCondition: {execution.EndCondition.Kind}" +
                          (execution.EndCondition.Kind == TestEndConditionKinds.Duration
                              ? $" ({execution.EndCondition.DurationMs}ms)"
                              : string.Empty));
            sb.AppendLine();
            sb.AppendLine($"Actors ({scenario.Actors.Count})：");
            foreach (var actor in scenario.Actors)
                sb.AppendLine($"  {actor.Alias}  heroId={actor.HeroId}  teamId={actor.TeamId}");
            sb.AppendLine();
            sb.AppendLine($"Timeline ({scenario.Timeline.Count})：");
            foreach (var step in scenario.Timeline)
                sb.AppendLine($"  t={step.AtMs}ms  {step.Action}  {step.ActorAlias ?? "-"} -> {step.TargetAlias ?? "-"}  slot={step.Slot}");
            if (scenario.Expectations != null)
            {
                sb.AppendLine();
                sb.AppendLine("断言: " + scenario.Expectations.GetType().Name);
            }
            return sb.ToString();
        }

        /// <summary>「存为模板」的名字输入对话框。</summary>
        private sealed class SaveTemplateDialog : EditorWindow
        {
            public string TemplateName = "新模板";
            public Action<string>? OnConfirm;

            private void OnGUI()
            {
                EditorGUILayout.LabelField("把当前流程存为模板", EditorStyles.boldLabel);
                TemplateName = EditorGUILayout.TextField("名称", TemplateName);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("确定"))
                {
                    OnConfirm?.Invoke(TemplateName);
                    Close();
                }
                if (GUILayout.Button("取消")) Close();
                EditorGUILayout.EndHorizontal();
            }
        }

        /// <summary>
        /// 让作者确认预设的场景、操作与预期；不要求输入 DSL 或配置 ID。
        /// </summary>
        private sealed class AcceptanceTemplateDialog : EditorWindow
        {
            internal BattleScenarioAcceptanceTemplate[] Templates = Array.Empty<BattleScenarioAcceptanceTemplate>();
            internal Action<BattleScenarioAcceptanceTemplate>? OnCreate;
            private int _selection;
            private string _error = string.Empty;

            private void OnGUI()
            {
                if (Templates.Length == 0 || OnCreate == null) return;
                EditorGUI.BeginChangeCheck();
                _selection = EditorGUILayout.Popup("验收模板", _selection, Templates.Select(template => template.Title).ToArray());
                if (EditorGUI.EndChangeCheck()) _error = string.Empty;
                var template = Templates[_selection];
                DrawDetail("场景", template.Scene);
                DrawDetail("操作", template.Input);
                DrawDetail("预期结果", template.ExpectedResult);
                EditorGUILayout.HelpBox("生成后可保存并运行断言，也可打开技能视口查看表现。当前草稿可撤销恢复。", MessageType.Info);
                if (_error.Length > 0) EditorGUILayout.HelpBox(_error, MessageType.Error);
                if (!GUILayout.Button("生成用例草稿")) return;
                try
                {
                    OnCreate(template);
                    Close();
                }
                catch (Exception error) { _error = error.Message; }
            }

            private static void DrawDetail(string label, string text)
            {
                EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
                EditorGUILayout.LabelField(text, EditorStyles.wordWrappedLabel);
            }
        }

        /// <summary>「DSL」文本输入对话框：用一行行命令描述场景，解析成积木。</summary>
        private sealed class DslDialog : EditorWindow
        {
            private string _dslText = string.Empty;
            private string _expanded = string.Empty;
            private string _error = string.Empty;
            private Vector2 _scroll;
            private int _sceneIndex;
            internal string[] ScenePaths = Array.Empty<string>();
            internal string[] SceneOptions = Array.Empty<string>();
            internal Func<string, string?, string>? OnValidate;
            internal Action<string, string?>? OnImport;
            internal Func<string, string?, bool>? OnSave;

            private void OnGUI()
            {
                EditorGUILayout.LabelField("DSL 场景描述", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("每行一个命令，先校验并查看展开，再导入草稿或另存为预设。", MessageType.Info);
                EditorGUI.BeginChangeCheck();
                _sceneIndex = EditorGUILayout.Popup("场景", _sceneIndex, SceneOptions);
                _dslText = EditorGUILayout.TextArea(_dslText, GUILayout.Height(135));
                if (EditorGUI.EndChangeCheck())
                {
                    _expanded = string.Empty;
                    _error = string.Empty;
                }
                var scene = _sceneIndex == 0 ? null : ScenePaths[_sceneIndex - 1];
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("校验并查看展开")) TryAction(() => _expanded = OnValidate?.Invoke(_dslText, scene) ?? string.Empty);
                    using (new EditorGUI.DisabledScope(_expanded.Length == 0))
                    {
                        if (GUILayout.Button("导入草稿")) TryAction(() => { OnImport?.Invoke(_dslText, scene); Close(); });
                        if (GUILayout.Button("另存为预设…")) TryAction(() => { if (OnSave?.Invoke(_dslText, scene) == true) Close(); });
                    }
                }
                if (_error.Length > 0) EditorGUILayout.HelpBox(_error, MessageType.Error);
                if (_expanded.Length == 0) return;
                using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll))
                {
                    _scroll = scroll.scrollPosition;
                    EditorGUILayout.SelectableLabel(_expanded, EditorStyles.textArea,
                        GUILayout.Height(EditorStyles.textArea.CalcHeight(new GUIContent(_expanded), Mathf.Max(200, position.width - 25))));
                }
            }

            private void TryAction(Action action)
            {
                try { _error = string.Empty; action(); }
                catch (Exception error) { _expanded = string.Empty; _error = error.Message; }
            }
        }
    }
}
#endif
