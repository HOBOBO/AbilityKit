// ============================================================================
// RuntimeMonitorWindow - 运行时状态机监控窗口
// 提供树形视图、图形视图和状态追踪功能
// ============================================================================

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEngine.UIElements;
using UnityEditor.UIElements;
using AbilityKit.Editor.Platform.State;
using AbilityKit.Editor.Platform.UI;
using AbilityKit.HFSM.Visualization;
using AbilityKit.HFSM.Editor;
using LiveRegistry = AbilityKit.HFSM.Visualization.LiveRegistry;

namespace AbilityKit.HFSM.Editor.RuntimeMonitor
{
    /// <summary>
    /// 运行时状态机监控窗口
    /// </summary>
    public partial class RuntimeMonitorWindow : EditorWindow
    {
        private const string ShowParametersStateKey = "show-parameters";
        private const string ShowHistoryStateKey = "show-history";
        private const string ShowTreeStateKey = "show-tree";
        private const string ShowGraphStateKey = "show-graph";
        private const string SelectedFsmStateKey = "selected-fsm";
        private const string LayoutModeStateKey = "scope-layout-mode";

        [MenuItem("Window/AbilityKit/HFSM 运行时监视器")]
        public static void OpenWindow()
        {
            var window = GetWindow<RuntimeMonitorWindow>();
            window.titleContent = new GUIContent(
                "HFSM 运行时监视器",
                EditorGUIUtility.IconContent("AnimatorController Icon").image
            );
            window.minSize = new Vector2(800, 500);
        }

        public static void OpenWindow(string preferredFsmName)
        {
            OpenWindow();
            var window = GetWindow<RuntimeMonitorWindow>();
            window._preferredFsmName = preferredFsmName ?? string.Empty;
            window._selectedFsm = null;
            window.RefreshFsmList();
            window.Show();
            window.Focus();
        }

        // 数据
        private int _selectedFsmIndex = -1;
        private readonly IEditorUserStateStore _userState =
            new EditorPrefsUserStateStore("hfsm", "runtime-monitor");
        private readonly List<object> _entryTargets = new List<object>();
        private WeakReference _selectedFsm;
        private string _preferredFsmName = string.Empty;
        private FsmSnapshot _currentSnapshot;
        private Vector2 _scrollPosition;
        private Vector2 _parameterScrollPosition;
        private Vector2 _historyScrollPosition;
        private bool _showParameters = true;
        private bool _showHistory = true;
        private bool _showTreeView = true;
        private bool _showGraphView = true;
        private GraphLayoutMode _layoutMode = GraphLayoutMode.Hierarchy;
        private readonly List<string> _layoutLabels = new List<string> { "横向", "纵向", "网格", "按转移分列" };

        // 视图元素
        private VisualElement _root;
        private EditorSplitter _mainSplitter;
        private PopupField<string> _fsmDropdown;
        private Label _runtimeInfoLabel;
        private VisualElement _playIndicator;
        private VisualElement _treeViewContainer;
        private VisualElement _graphViewContainer;
        private IMGUIContainer _treeCanvas;
        private IMGUIContainer _graphCanvas;
        private VisualElement _parameterPanel;
        private IMGUIContainer _parameterCanvas;
        private VisualElement _historyPanel;
        private IMGUIContainer _historyCanvas;
        private double _nextSnapshotRefreshTime;

        private void OnEnable()
        {
            _showParameters = _userState.GetBool(ShowParametersStateKey, true);
            _showHistory = _userState.GetBool(ShowHistoryStateKey, true);
            _showTreeView = _userState.GetBool(ShowTreeStateKey, true);
            _showGraphView = _userState.GetBool(ShowGraphStateKey, true);
            _preferredFsmName = _userState.GetString(SelectedFsmStateKey, string.Empty);
            _layoutMode = (GraphLayoutMode)Mathf.Clamp(_userState.GetInt(LayoutModeStateKey, (int)GraphLayoutMode.Hierarchy), 0, 3);

            // 订阅事件
            LiveRegistry.Changed += OnRegistryChanged;
            LiveRegistry.SnapshotUpdated += OnSnapshotUpdated;
            EditorApplication.update += OnEditorUpdate;

            CreateUI();
        }

        private void OnDisable()
        {
            LiveRegistry.Changed -= OnRegistryChanged;
            LiveRegistry.SnapshotUpdated -= OnSnapshotUpdated;
            EditorApplication.update -= OnEditorUpdate;
            _mainSplitter?.Dispose();
            _mainSplitter = null;
        }

        private void OnEditorUpdate()
        {
            UpdatePlayIndicator();
            if (!EditorApplication.isPlaying)
            {
                return;
            }

            // 在播放模式下定期更新快照
            var now = EditorApplication.timeSinceStartup;
            if (now < _nextSnapshotRefreshTime) return;
            _nextSnapshotRefreshTime = now + 0.25d;
            LiveRegistry.UpdateAllSnapshots();
        }

        private void OnRegistryChanged()
        {
            RefreshFsmList();
        }

        private void OnSnapshotUpdated(object fsm)
        {
            if (_selectedFsm == null || !ReferenceEquals(_selectedFsm.Target, fsm)) return;
            var entry = FindEntry(fsm);
            if (entry == null) return;

            _currentSnapshot = entry.Snapshot;
            UpdateRuntimeInfoLabel();
            UpdateLayout();
            RepaintViews();
        }

        private void CreateUI()
        {
            _root = rootVisualElement;
            _root.Clear();
            _root.style.flexDirection = FlexDirection.Column;

            // 工具栏
            CreateToolbar();

            // 主内容区
            CreateMainContent();

            // 底部面板
            CreateBottomPanel();

            // 初始刷新
            RefreshFsmList();
        }

        private void UpdateRuntimeInfoLabel()
        {
            if (_runtimeInfoLabel == null) return;
            var snapshot = _currentSnapshot;
            _runtimeInfoLabel.text = snapshot == null || (snapshot.frame == 0 && snapshot.definitionHash == 0L)
                ? string.Empty
                : $"frame {snapshot.frame}  ·  定义 {snapshot.definitionHash:X8}";
        }

        private void CreateToolbar()
        {
            var toolbar = new Toolbar();

            // FSM 选择器
            var fsmLabel = new Label("FSM：");
            fsmLabel.style.marginLeft = 5;
            fsmLabel.style.marginRight = 5;
            fsmLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
            fsmLabel.style.width = 40;
            toolbar.Add(fsmLabel);

            _fsmDropdown = new PopupField<string>(
                new List<string> { "无运行时实例" },
                0);
            _fsmDropdown.style.flexGrow = 1;
            _fsmDropdown.RegisterValueChangedCallback(evt => SelectFsm(_fsmDropdown.index));
            toolbar.Add(_fsmDropdown);

            // 刷新按钮
            var refreshButton = new ToolbarButton(() => RefreshFsmList()) { text = "刷新" };
            toolbar.Add(refreshButton);

            var layout = new PopupField<string>(_layoutLabels, (int)_layoutMode);
            layout.style.width = 105f;
            layout.tooltip = "选择运行时图布局";
            layout.RegisterValueChangedCallback(evt =>
            {
                _layoutMode = (GraphLayoutMode)_layoutLabels.IndexOf(evt.newValue);
                _userState.SetInt(LayoutModeStateKey, (int)_layoutMode);
                foreach (var view in _scopeViews.Values)
                {
                    view.Pins.Clear();
                    view.NeedsFit = true;
                }
                _scopeLayout = null;
                RepaintViews();
            });
            toolbar.Add(layout);

            // 视图切换
            var viewToggle = new ToolbarToggle { text = "显示图形" };
            viewToggle.value = _showGraphView;
            viewToggle.RegisterValueChangedCallback(evt =>
            {
                _showGraphView = evt.newValue;
                _userState.SetBool(ShowGraphStateKey, _showGraphView);
                UpdateViewVisibility();
            });
            toolbar.Add(viewToggle);

            var treeToggle = new ToolbarToggle { text = "显示状态树" };
            treeToggle.value = _showTreeView;
            treeToggle.RegisterValueChangedCallback(evt =>
            {
                _showTreeView = evt.newValue;
                _userState.SetBool(ShowTreeStateKey, _showTreeView);
                UpdateViewVisibility();
            });
            toolbar.Add(treeToggle);

            var parametersToggle = new ToolbarToggle { text = "参数", value = _showParameters };
            parametersToggle.RegisterValueChangedCallback(evt =>
            {
                _showParameters = evt.newValue;
                _userState.SetBool(ShowParametersStateKey, _showParameters);
                UpdateViewVisibility();
            });
            toolbar.Add(parametersToggle);

            var historyToggle = new ToolbarToggle { text = "转换历史", value = _showHistory };
            historyToggle.RegisterValueChangedCallback(evt =>
            {
                _showHistory = evt.newValue;
                _userState.SetBool(ShowHistoryStateKey, _showHistory);
                UpdateViewVisibility();
            });
            toolbar.Add(historyToggle);

            // 运行版本信息（帧号 / 定义哈希）
            _runtimeInfoLabel = new Label
            {
                style =
                {
                    marginLeft = 8,
                    marginRight = 6,
                    unityTextAlign = TextAnchor.MiddleLeft,
                },
            };
            toolbar.Add(_runtimeInfoLabel);
            UpdateRuntimeInfoLabel();

            // 播放状态指示
            _playIndicator = new VisualElement();
            _playIndicator.style.width = 12;
            _playIndicator.style.height = 12;
            _playIndicator.style.borderTopLeftRadius = 6;
            _playIndicator.style.borderTopRightRadius = 6;
            _playIndicator.style.borderBottomLeftRadius = 6;
            _playIndicator.style.borderBottomRightRadius = 6;
            _playIndicator.style.marginLeft = 10;
            _playIndicator.style.marginRight = 6;
            toolbar.Add(_playIndicator);
            UpdatePlayIndicator();

            _root.Add(toolbar);
        }

        private void CreateMainContent()
        {
            _mainSplitter?.Dispose();
            _mainSplitter = new EditorSplitter(
                new EditorSplitterState(
                    220f,
                    minimumPosition: 160f,
                    maximumPosition: 420f,
                    store: _userState,
                    stateKey: "tree-splitter"));

            // 左侧树形视图
            _treeViewContainer = new VisualElement();
            _treeViewContainer.style.flexGrow = 1f;
            _treeViewContainer.style.backgroundColor = new Color(0.2f, 0.2f, 0.2f, 0.3f);
            _treeViewContainer.style.borderRightWidth = 1;
            _treeViewContainer.style.borderRightColor = new Color(0.3f, 0.3f, 0.3f);
            _treeCanvas = new IMGUIContainer(DrawTreeView);
            _treeCanvas.style.flexGrow = 1f;
            _treeViewContainer.Add(_treeCanvas);
            _mainSplitter.FirstPane.Add(_treeViewContainer);

            // 右侧图形视图
            var rightPanel = new VisualElement();
            rightPanel.style.flexGrow = 1;
            rightPanel.style.flexDirection = FlexDirection.Column;

            _graphViewContainer = new VisualElement();
            _graphViewContainer.style.flexGrow = 1;
            _graphViewContainer.style.flexDirection = FlexDirection.Column;
            _graphViewContainer.Add(CreateScopeToolbar());
            _graphCanvas = new IMGUIContainer(DrawGraphView);
            _graphCanvas.style.flexGrow = 1f;
            _graphCanvas.style.minHeight = 0f;
            _graphViewContainer.Add(_graphCanvas);
            rightPanel.Add(_graphViewContainer);

            // 参数面板（可折叠）
            _parameterPanel = CreateParameterPanel();
            _parameterPanel.style.height = 120;
            rightPanel.Add(_parameterPanel);

            _mainSplitter.SecondPane.Add(rightPanel);
            _root.Add(_mainSplitter);
        }

        private VisualElement CreateParameterPanel()
        {
            var panel = new VisualElement();
            panel.style.backgroundColor = new Color(0.15f, 0.15f, 0.15f, 0.8f);
            panel.style.borderTopWidth = 1;
            panel.style.borderTopColor = new Color(0.2f, 0.2f, 0.2f);

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.paddingLeft = 10;
            header.style.paddingRight = 10;
            header.style.paddingTop = 5;
            header.style.paddingBottom = 5;
            header.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f);

            var title = new Label("参数");
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.flexGrow = 1;

            var toggle = new Label(_showParameters ? "▼" : "▶");
            toggle.style.width = 20;
            toggle.style.cursor = StyleKeyword.Auto;
            toggle.RegisterCallback<ClickEvent>(evt =>
            {
                _showParameters = !_showParameters;
                toggle.text = _showParameters ? "▼" : "▶";
                _userState.SetBool(ShowParametersStateKey, _showParameters);
                UpdateViewVisibility();
            });

            header.Add(title);
            header.Add(toggle);
            panel.Add(header);
            _parameterCanvas = new IMGUIContainer(DrawParameterPanel);
            _parameterCanvas.style.flexGrow = 1f;
            panel.Add(_parameterCanvas);

            return panel;
        }

        private VisualElement CreateHistoryPanel()
        {
            var panel = new VisualElement();
            panel.style.backgroundColor = new Color(0.15f, 0.15f, 0.15f, 0.8f);
            panel.style.borderTopWidth = 1;
            panel.style.borderTopColor = new Color(0.2f, 0.2f, 0.2f);

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.paddingLeft = 10;
            header.style.paddingRight = 10;
            header.style.paddingTop = 5;
            header.style.paddingBottom = 5;
            header.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f);

            var title = new Label("转换历史");
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.flexGrow = 1;

            header.Add(title);
            var toggle = new Label(_showHistory ? "▼" : "▶");
            toggle.style.width = 20;
            toggle.RegisterCallback<ClickEvent>(_ =>
            {
                _showHistory = !_showHistory;
                toggle.text = _showHistory ? "▼" : "▶";
                _userState.SetBool(ShowHistoryStateKey, _showHistory);
                UpdateViewVisibility();
            });
            header.Add(toggle);
            panel.Add(header);
            _historyCanvas = new IMGUIContainer(DrawHistoryPanel);
            _historyCanvas.style.flexGrow = 1f;
            panel.Add(_historyCanvas);

            return panel;
        }

        private void CreateBottomPanel()
        {
            // 历史记录面板（可折叠）
            _historyPanel = CreateHistoryPanel();
            _root.Add(_historyPanel);
            UpdateViewVisibility();
        }

        private void UpdateViewVisibility()
        {
            if (_treeViewContainer != null)
                _treeViewContainer.style.display = _showTreeView ? DisplayStyle.Flex : DisplayStyle.None;

            if (_graphViewContainer != null)
                _graphViewContainer.style.display = _showGraphView ? DisplayStyle.Flex : DisplayStyle.None;

            if (_parameterPanel != null)
            {
                _parameterPanel.style.display = DisplayStyle.Flex;
                _parameterPanel.style.height = _showParameters ? 120 : 25;
            }
            if (_parameterCanvas != null)
                _parameterCanvas.style.display = _showParameters ? DisplayStyle.Flex : DisplayStyle.None;

            if (_historyPanel != null)
            {
                _historyPanel.style.display = DisplayStyle.Flex;
                _historyPanel.style.height = _showHistory ? 100 : 25;
            }
            if (_historyCanvas != null)
                _historyCanvas.style.display = _showHistory ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void RefreshFsmList()
        {
            var entries = LiveRegistry.GetEntries();
            var previousTarget = _selectedFsm?.Target;
            var labels = new List<string>();
            _entryTargets.Clear();

            for (var index = 0; index < entries.Count; index++)
            {
                var entry = entries[index];
                var target = entry.Target;
                if (target == null) continue;
                labels.Add($"{entry.Name} ({entry.FsmType?.Name ?? "未知类型"})");
                _entryTargets.Add(target);
            }

            if (_entryTargets.Count == 0)
            {
                _selectedFsmIndex = -1;
                _selectedFsm = null;
                _currentSnapshot = null;
                ResetScopeViews();
                UpdateLayout();
                _fsmDropdown.choices = new List<string> { "无运行时实例" };
                _fsmDropdown.SetValueWithoutNotify(_fsmDropdown.choices[0]);
                _fsmDropdown.SetEnabled(false);
                RepaintViews();
                return;
            }

            _fsmDropdown.choices = labels;
            _fsmDropdown.SetEnabled(true);
            _selectedFsmIndex = FindSelectionIndex(entries, previousTarget, _preferredFsmName);
            _fsmDropdown.index = _selectedFsmIndex;
            SelectFsm(_selectedFsmIndex);
        }

        private int FindSelectionIndex(
            IReadOnlyList<LiveRegistry.Entry> entries,
            object previousTarget,
            string preferredName)
        {
            for (var index = 0; index < _entryTargets.Count; index++)
                if (ReferenceEquals(_entryTargets[index], previousTarget)) return index;

            if (!string.IsNullOrEmpty(preferredName))
            {
                for (var index = 0; index < entries.Count; index++)
                    if (string.Equals(entries[index].Name, preferredName, StringComparison.OrdinalIgnoreCase))
                        return index;
            }

            return 0;
        }

        private void SelectFsm(int index)
        {
            if (index < 0 || index >= _entryTargets.Count) return;
            _selectedFsmIndex = index;
            var target = _entryTargets[index];
            if (!ReferenceEquals(target, _selectedFsm?.Target)) ResetScopeViews();
            _selectedFsm = new WeakReference(target);
            var entry = FindEntry(target);
            _currentSnapshot = entry?.Snapshot;
            _preferredFsmName = entry?.Name ?? string.Empty;
            UpdateRuntimeInfoLabel();
            _userState.SetString(SelectedFsmStateKey, _preferredFsmName);
            if (EditorApplication.isPlaying)
                LiveRegistry.UpdateSnapshot(target);
            UpdateLayout();
            RepaintViews();
        }

        private static LiveRegistry.Entry FindEntry(object target)
        {
            var entries = LiveRegistry.GetEntries();
            for (var index = 0; index < entries.Count; index++)
                if (ReferenceEquals(entries[index].Target, target)) return entries[index];
            return null;
        }

        private void RepaintViews()
        {
            _treeCanvas?.MarkDirtyRepaint();
            _graphCanvas?.MarkDirtyRepaint();
            _parameterCanvas?.MarkDirtyRepaint();
            _historyCanvas?.MarkDirtyRepaint();
            Repaint();
        }

        private void UpdatePlayIndicator()
        {
            if (_playIndicator == null) return;
            _playIndicator.style.backgroundColor = EditorApplication.isPlaying
                ? new Color(0.2f, 0.8f, 0.2f)
                : new Color(0.5f, 0.5f, 0.5f);
            _playIndicator.tooltip = EditorApplication.isPlaying ? "正在运行" : "未运行";
        }

        private void DrawTreeView()
        {
            if (!_showTreeView)
                return;

            if (_currentSnapshot == null)
            {
                EditorGUILayout.HelpBox("尚未选择运行时 FSM。", MessageType.Info);
                return;
            }

            _scrollPosition = GUILayout.BeginScrollView(_scrollPosition);

            EditorGUILayout.LabelField("状态树", EditorStyles.boldLabel);
            EditorGUILayout.Space(5);

            DrawStateTreeNode("", 0);

            GUILayout.EndScrollView();
        }

        private void DrawStateTreeNode(string parentPath, int indent)
        {
            if (!_children.TryGetValue(parentPath, out var children))
                return;

            foreach (var state in children)
            {
                // 绘制缩进
                GUILayout.BeginHorizontal();
                GUILayout.Space(indent * 15);

                // 展开/折叠图标
                if (state.isStateMachine)
                {
                    if (_children.TryGetValue(state.path, out var nested))
                    {
                        var scope = ChildScope(state.path, nested);
                        if (GUILayout.Button(new GUIContent(_scope == scope ? "●" : "›", "在图中查看此层"), EditorStyles.miniButton, GUILayout.Width(19)))
                            OpenScope(scope);
                    }
                    else
                    {
                        GUILayout.Space(15);
                    }
                }
                else
                {
                    GUILayout.Space(15);
                }

                // 状态名称
                var style = new GUIStyle(EditorStyles.label);
                if (state.isExiting)
                {
                    style.normal.textColor = new Color(1f, 0.65f, 0.25f);
                    style.fontStyle = FontStyle.Bold;
                }
                else if (state.isEntering)
                {
                    style.normal.textColor = new Color(1f, 0.85f, 0.3f);
                    style.fontStyle = FontStyle.Bold;
                }
                else if (state.isActive)
                {
                    style.normal.textColor = new Color(0.3f, 0.8f, 0.3f);
                    style.fontStyle = FontStyle.Bold;
                }

                var label = state.isExiting
                    ? $"◐ {state.name}（等待退出）"
                    : state.isEntering
                        ? $"◑ {state.name}（等待进入）"
                        : state.isActive
                            ? $"● {state.name}"
                            : state.name;
                GUILayout.Label(label, style);

                // 持续时间
                if (state.isActive && state.activeDuration > 0)
                {
                    GUILayout.Label($"（{state.activeDuration:F1} 秒）", EditorStyles.miniLabel);
                }

                GUILayout.EndHorizontal();

                // 递归绘制子节点
                DrawStateTreeNode(state.path, indent + 1);
                if (!state.isStateMachine)
                    DrawBehaviorRuntimeRows(state.path, indent + 1);
            }
        }

        private void DrawBehaviorRuntimeRows(string statePath, int indent)
        {
            if (_currentSnapshot.behaviorNodes == null)
                return;

            foreach (var behavior in _currentSnapshot.behaviorNodes)
            {
                if (!string.Equals(behavior.statePath, statePath, StringComparison.Ordinal))
                    continue;

                GUILayout.BeginHorizontal();
                GUILayout.Space(indent * 15 + 15);
                var statusColor = GetBehaviorStatusColor(behavior.status);
                var statusStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    normal = { textColor = statusColor },
                    fontStyle = behavior.isActive ? FontStyle.Bold : FontStyle.Normal
                };
                GUILayout.Label(GetBehaviorStatusGlyph(behavior.status), statusStyle, GUILayout.Width(14));
                GUILayout.Label(GetBehaviorDisplayName(behavior), statusStyle);
                GUILayout.FlexibleSpace();
                if (behavior.elapsedTime > 0f)
                    GUILayout.Label($"{behavior.elapsedTime:F1} 秒", EditorStyles.miniLabel);
                GUILayout.EndHorizontal();
            }
        }

        private static Color GetBehaviorStatusColor(BehaviorNodeStatus status)
        {
            switch (status)
            {
                case BehaviorNodeStatus.Running:
                    return new Color(0.3f, 0.8f, 1f);
                case BehaviorNodeStatus.Success:
                    return new Color(0.3f, 0.85f, 0.35f);
                case BehaviorNodeStatus.Failure:
                    return new Color(1f, 0.35f, 0.35f);
                case BehaviorNodeStatus.Cancelled:
                    return new Color(1f, 0.65f, 0.25f);
                default:
                    return new Color(0.55f, 0.55f, 0.55f);
            }
        }

        private static string GetBehaviorStatusGlyph(BehaviorNodeStatus status)
        {
            switch (status)
            {
                case BehaviorNodeStatus.Running:
                    return ">";
                case BehaviorNodeStatus.Success:
                    return "V";
                case BehaviorNodeStatus.Failure:
                    return "X";
                case BehaviorNodeStatus.Cancelled:
                    return "-";
                default:
                    return ".";
            }
        }

        private static string GetBehaviorDisplayName(BehaviorNodeInfo behavior)
        {
            var name = string.IsNullOrEmpty(behavior.name) ? behavior.typeName : behavior.name;
            if (!IsDefaultBehaviorName(behavior.typeName, name)) return name;
            if (!AbilityKit.HFSM.BehaviorTypeRegistry.IsInitialized)
                AbilityKit.HFSM.BehaviorTypeRegistry.Initialize();
            return AbilityKit.HFSM.BehaviorTypeRegistry.GetDefinition(behavior.typeName)?.displayName ?? name;
        }

        private static bool IsDefaultBehaviorName(string typeName, string name)
        {
            if (name == typeName) return true;
            switch (typeName)
            {
                case "SetFloat": return name == "Set Float";
                case "SetBool": return name == "Set Bool";
                case "SetInt": return name == "Set Int";
                case "PlayAnimation": return name == "Play Animation";
                case "SetActive": return name == "Set Active";
                case "MoveTo": return name == "Move To";
                case "RandomSelector": return name == "Random Selector";
                case "RandomSequence": return name == "Random Sequence";
                case "TimeLimit": return name == "Time Limit";
                case "UntilSuccess": return name == "Until Success";
                case "UntilFailure": return name == "Until Failure";
                default: return false;
            }
        }

        private void DrawParameterPanel()
        {
            if (!_showParameters || _currentSnapshot == null)
                return;

            _parameterScrollPosition = GUILayout.BeginScrollView(_parameterScrollPosition);

            EditorGUILayout.LabelField("参数", EditorStyles.boldLabel);

            if (_currentSnapshot.parameters.Count > 0)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                foreach (var param in _currentSnapshot.parameters)
                {
                    DrawParameter(param);
                }
                EditorGUILayout.EndVertical();
            }
            else
            {
                EditorGUILayout.HelpBox("暂无参数", MessageType.None);
            }

            GUILayout.EndScrollView();
        }

        private void DrawParameter(ParameterInfo param)
        {
            EditorGUILayout.BeginHorizontal();

            EditorGUILayout.LabelField(param.name, GUILayout.Width(100));

            string valueStr;
            switch (param.type)
            {
                case ParameterType.Bool:
                    valueStr = param.boolValue ? "真" : "假";
                    break;
                case ParameterType.Int:
                    valueStr = param.intValue.ToString();
                    break;
                case ParameterType.Float:
                    valueStr = param.floatValue.ToString("F2");
                    break;
                case ParameterType.Trigger:
                    valueStr = "[触发器]";
                    break;
                default:
                    valueStr = "?";
                    break;
            }

            EditorGUILayout.LabelField(valueStr, EditorStyles.textField);

            EditorGUILayout.EndHorizontal();
        }

        private void DrawHistoryPanel()
        {
            if (!_showHistory || _currentSnapshot == null)
                return;

            _historyScrollPosition = GUILayout.BeginScrollView(_historyScrollPosition);

            EditorGUILayout.LabelField("最近转换", EditorStyles.boldLabel);

            if (_currentSnapshot.history.Count > 0)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                var count = Math.Min(_currentSnapshot.history.Count, 5);
                for (int i = _currentSnapshot.history.Count - count; i < _currentSnapshot.history.Count; i++)
                {
                    var record = _currentSnapshot.history[i];
                    var transition = string.IsNullOrEmpty(record.transitionId) ? string.Empty : $" · {record.transitionId}";
                    EditorGUILayout.LabelField(
                        $"[{record.timeAgo:F1} 秒] {record.fromPath} → {record.toPath}{transition}",
                        EditorStyles.miniLabel);
                }
                EditorGUILayout.EndVertical();
            }
            else
            {
                EditorGUILayout.HelpBox("暂无转换记录", MessageType.None);
            }

            GUILayout.EndScrollView();
        }
    }
}

#endif
