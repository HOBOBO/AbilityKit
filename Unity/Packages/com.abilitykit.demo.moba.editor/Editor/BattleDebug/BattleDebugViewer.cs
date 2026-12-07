using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.ECS;
using AbilityKit.Editor.FrameSync;
using AbilityKit.Editor.Platform.State;
using AbilityKit.Game.Battle;
using AbilityKit.Game.Flow;
using AbilityKit.Game.Editor.Diagnostics;
using AbilityKit.Game.Flow.Battle.Replay;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 共用诊断查看器。每个宿主独立持有数据源、导航、面板实例和布局偏好。
    /// </summary>
    internal sealed class BattleDebugViewer : IDisposable
    {
        private readonly EditorWindow _host;
        private readonly bool _live;
        private readonly Action _openAnalysis;
        private readonly IEditorUserStateStore _preferences;
        private float Width => _host.position.width;
        private const float DefaultRefreshIntervalSeconds = 0.25f;
        private const float MinRefreshIntervalSeconds = 0.05f;
        private const float MaxRefreshIntervalSeconds = 5f;
        private static readonly float[] RefreshIntervalOptions = { 0.05f, 0.1f, 0.25f, 0.5f, 1f, 2f, 5f };
        private static readonly string[] RefreshIntervalLabels = { "20Hz", "10Hz", "4Hz", "2Hz", "1Hz", "0.5Hz", "0.2Hz" };
        private const float MinEntityPaneWidth = 160f;
        private const float MaxEntityPaneWidth = 420f;
        private const float MinInspectorPaneWidth = 260f;
        private const float MaxInspectorPaneWidth = 480f;
        private const float InspectorColumnThreshold = 960f;
        private const float SplitterWidth = 5f;

        private string _filter;
        private string _jumpId;
        private string _selectionStatus;
        private Vector2 _entityScroll;
        private Vector2 _detailScroll;
        private Vector2 _secondaryDetailScroll;
        private Vector2 _sceneOverlayScroll;
        internal bool ShowSceneOverlay { get; set; }

        private readonly List<BattleDebugEntityId> _visibleEntities =
            new List<BattleDebugEntityId>(256);
        private readonly List<BattleDebugEntityId> _entityRefreshBuffer =
            new List<BattleDebugEntityId>(256);
        private readonly List<IBattleDebugPanel> _visiblePanels = new List<IBattleDebugPanel>(16);
        private readonly List<int> _groupPanelIndices = new List<int>(16);
        private readonly Dictionary<IBattleDebugPanel, BattleDebugPanelWidgetAdapter> _widgetAdapters =
            new Dictionary<IBattleDebugPanel, BattleDebugPanelWidgetAdapter>();
        private int _selectedActorId;
        private int _totalEntityCount;
        private double _nextRefreshAt;
        private float _entityPaneWidth = 220f;
        private float _inspectorPaneWidth = 320f;
        private bool _resizingEntityPane;
        private bool _resizingInspectorPane;
        private bool _resizingDiagnosticSplit;
        private bool _autoRefresh = true;
        private float _refreshIntervalSeconds = DefaultRefreshIntervalSeconds;
        private bool _renderReplayPresentation = true;
        private bool _showEntityPane = true;
        private bool _showDiagnosticEntityPane;
        private bool _showStatusArea = true;
        private bool _showSelectionInspector = true;
        private bool _showActorSelectionInspector;
        private int _narrowInspectorTab;
        private readonly BattleDebugDiagnosticSource _diagnosticSource = new BattleDebugDiagnosticSource();
        private readonly BattleDebugPanelRegistry _panels = new BattleDebugPanelRegistry();
        private readonly BattleDiagnosticWorkspaceState _diagnosticWorkspaceState =
            new BattleDiagnosticWorkspaceState();
        private readonly BattleDebugSelectionInspector _selectionInspector =
            new BattleDebugSelectionInspector();
        private string _fileStatus;
        private MessageType _fileStatusType = MessageType.None;
        private readonly List<(BattleContext Context, BattleLogicSession Session)> _hashMismatchContexts =
            new List<(BattleContext Context, BattleLogicSession Session)>();

        private BattleDebugWorkspace _workspace;
        private BattleDebugNavigationGroup _navigationGroup;
        private string _lastInvestigationModuleId = string.Empty;
        private string _lastFrameSyncModuleId = string.Empty;
        private string _lastRuntimeModuleId = string.Empty;
        private string _lastSessionModuleId = string.Empty;
        private int _selectedActorPanelIndex;
        private string _actorModuleId = string.Empty;
        private int _selectedDiagnosticsPanelIndex;
        private int _selectedSecondaryDiagnosticsPanelIndex = 1;
        private bool _showSecondaryDiagnostics;
        private bool _focusOfflineTrace;
        private float _diagnosticSplitRatio = 0.58f;
        private string _primaryDiagnosticModuleId = string.Empty;
        private string _secondaryDiagnosticModuleId = string.Empty;
        private string _primaryDiagnosticWidgetId = string.Empty;
        private string _secondaryDiagnosticWidgetId = string.Empty;
        private string _activeWorkspacePresetId = string.Empty;

        internal BattleDebugViewer(EditorWindow host, bool live, Action openAnalysis = null)
        {
            _host = host;
            _live = live;
            _openAnalysis = openAnalysis;
            _preferences = EditorPrefsUserStateStore.ForExistingNamespace(
                live ? "AbilityKit.BattleDebug" : "AbilityKit.BattleAnalysis.Viewer");
            RestorePreferences();
        }

        internal bool HasEvidence => _diagnosticSource.IsOffline;
        internal BattleOfflineInvestigation CreateInvestigation() => _diagnosticSource.CreateInvestigation();

        internal void LocateOfflineTrace(long rootId, long contextId, int frame)
        {
            if (!HasEvidence) return;
            if (BattleDiagnosticFrames.IsValid(frame))
            {
                _diagnosticWorkspaceState.SetFrame(frame);
                _diagnosticWorkspaceState.ClearTimeRange();
            }
            OpenTrace(rootId, contextId);
        }

        internal void LocateOfflineEvent(BattleOfflineInvestigation.Clue clue)
        {
            if (HasEvidence && clue.Event.HasValue) OpenEvent(clue.Event.Value);
        }

        internal bool LocateOfflineTriggerEvent(in BattleDiagnosticEvent sample)
        {
            if (!_diagnosticSource.TryGetOfflineEvent(in sample, out var evidence)) return false;
            if (evidence.Payload.TryGetTriggerAnalysis(out _) && evidence.RootContextId > 0)
                OpenEventsTarget(target => target.OpenTriggerEvidence(in evidence, _diagnosticWorkspaceState), BattleDebugWidgetIds.EventsTriggerFlow);
            else OpenEvent(evidence);
            return true;
        }
        internal string EvidencePath => _diagnosticSource.FilePath;

        private void Repaint() => _host.Repaint();

        private void RefreshPanels()
        {
            _panels.Refresh();
            _widgetAdapters.Clear();
            _visiblePanels.Clear();
        }

        private void RestorePreferences()
        {
            _entityPaneWidth = Mathf.Clamp(
                _preferences.GetFloat("EntityPaneWidth", 220f),
                MinEntityPaneWidth,
                MaxEntityPaneWidth);
            _inspectorPaneWidth = Mathf.Clamp(
                _preferences.GetFloat("InspectorPaneWidth", 320f),
                MinInspectorPaneWidth,
                MaxInspectorPaneWidth);
            _workspace = (BattleDebugWorkspace)Mathf.Clamp(
                _preferences.GetInt("Workspace", 0),
                0,
                1);
            _selectedActorPanelIndex = Mathf.Max(
                0,
                _preferences.GetInt("ActorPanelIndex", 0));
            _actorModuleId = _preferences.GetString("ActorModuleId", string.Empty);
            _selectedDiagnosticsPanelIndex = Mathf.Max(
                0,
                _preferences.GetInt("DiagnosticsPanelIndex", 0));
            _selectedSecondaryDiagnosticsPanelIndex = Mathf.Max(
                0,
                _preferences.GetInt("SecondaryDiagnosticsPanelIndex", 1));
            _showSecondaryDiagnostics = _preferences.GetBool(
                "ShowSecondaryDiagnostics",
                false);
            _diagnosticSplitRatio = Mathf.Clamp(
                _preferences.GetFloat("DiagnosticSplitRatio", 0.58f),
                0.3f,
                0.7f);
            _primaryDiagnosticModuleId = _preferences.GetString(
                "PrimaryDiagnosticModuleId",
                string.Empty);
            _lastInvestigationModuleId = _preferences.GetString(
                "LastInvestigationModuleId", string.Empty);
            _lastFrameSyncModuleId = _preferences.GetString(
                "LastFrameSyncModuleId", string.Empty);
            _lastRuntimeModuleId = _preferences.GetString(
                "LastRuntimeModuleId", string.Empty);
            _lastSessionModuleId = _preferences.GetString(
                "LastSessionModuleId", string.Empty);
            var defaultGroup = _workspace == BattleDebugWorkspace.Actor
                ? BattleDebugNavigationGroup.Actor
                : BattleDebugNavigation.GroupOfModuleId(_primaryDiagnosticModuleId);
            _navigationGroup = (BattleDebugNavigationGroup)Mathf.Clamp(
                _preferences.GetInt("NavigationGroup", (int)defaultGroup), 0, 4);
            _workspace = _navigationGroup == BattleDebugNavigationGroup.Actor
                ? BattleDebugWorkspace.Actor : BattleDebugWorkspace.Diagnostics;
            _secondaryDiagnosticModuleId = _preferences.GetString(
                "SecondaryDiagnosticModuleId",
                string.Empty);
            _primaryDiagnosticWidgetId = _preferences.GetString(
                "PrimaryDiagnosticWidgetId",
                string.Empty);
            _secondaryDiagnosticWidgetId = _preferences.GetString(
                "SecondaryDiagnosticWidgetId",
                string.Empty);
            _activeWorkspacePresetId = _preferences.GetString(
                "WorkspacePresetId",
                string.Empty);
            _renderReplayPresentation = _preferences.GetBool("RenderReplayPresentation", true);
            _refreshIntervalSeconds = Mathf.Clamp(
                _preferences.GetFloat("RefreshIntervalSeconds", DefaultRefreshIntervalSeconds),
                MinRefreshIntervalSeconds,
                MaxRefreshIntervalSeconds);
            _showEntityPane = _preferences.GetBool("ShowEntityPane", true);
            _showDiagnosticEntityPane = _preferences.GetBool("ShowDiagnosticEntityPane", false);
            _showStatusArea = _preferences.GetBool("ShowStatusArea", true);
            _showSelectionInspector = _preferences.GetBool("ShowSelectionInspector", true);
            _showActorSelectionInspector = _preferences.GetBool("ShowActorSelectionInspector", false);
            _nextRefreshAt = EditorApplication.timeSinceStartup;
        }

        /// <summary>
        /// 释放本窗口会话并保存布局，不清理其他查看器的面板。
        /// </summary>
        public void Dispose()
        {
            _panels.ClearSessionState();
            _diagnosticSource.Dispose();
            for (var i = 0; i < _hashMismatchContexts.Count; i++)
            {
                var record = _hashMismatchContexts[i];
                var context = record.Context;
                if (!ReferenceEquals(context.Session, record.Session)) continue;
                BattleSessionFeature.TrySetDebugForceClientHashMismatch(context, false);
                if (BattleFlowDebugProvider.TryGetContext(
                        context.Plan.World.WorldId, out var published) &&
                    ReferenceEquals(published, context))
                    BattleDebugFrameSyncPanel.ResetReconcile(context);
            }
            _hashMismatchContexts.Clear();
            _preferences.SetFloat("EntityPaneWidth", _entityPaneWidth);
            _preferences.SetFloat("InspectorPaneWidth", _inspectorPaneWidth);
            _preferences.SetFloat("RefreshIntervalSeconds", _refreshIntervalSeconds);
            _preferences.SetInt("Workspace", (int)_workspace);
            _preferences.SetInt("NavigationGroup", (int)_navigationGroup);
            _preferences.SetString("LastInvestigationModuleId", _lastInvestigationModuleId);
            _preferences.SetString("LastFrameSyncModuleId", _lastFrameSyncModuleId);
            _preferences.SetString("LastRuntimeModuleId", _lastRuntimeModuleId);
            _preferences.SetString("LastSessionModuleId", _lastSessionModuleId);
            _preferences.SetInt("ActorPanelIndex", _selectedActorPanelIndex);
            _preferences.SetString("ActorModuleId", _actorModuleId);
            _preferences.SetInt("DiagnosticsPanelIndex", _selectedDiagnosticsPanelIndex);
            _preferences.SetInt(
                "SecondaryDiagnosticsPanelIndex",
                _selectedSecondaryDiagnosticsPanelIndex);
            _preferences.SetBool("ShowSecondaryDiagnostics", _showSecondaryDiagnostics);
            _preferences.SetFloat("DiagnosticSplitRatio", _diagnosticSplitRatio);
            _preferences.SetString(
                "PrimaryDiagnosticModuleId",
                _primaryDiagnosticModuleId ?? string.Empty);
            _preferences.SetString(
                "SecondaryDiagnosticModuleId",
                _secondaryDiagnosticModuleId ?? string.Empty);
            _preferences.SetString(
                "PrimaryDiagnosticWidgetId",
                _primaryDiagnosticWidgetId ?? string.Empty);
            _preferences.SetString(
                "SecondaryDiagnosticWidgetId",
                _secondaryDiagnosticWidgetId ?? string.Empty);
            _preferences.SetString(
                "WorkspacePresetId",
                _activeWorkspacePresetId ?? string.Empty);
            _preferences.SetBool("RenderReplayPresentation", _renderReplayPresentation);
            _preferences.SetBool("ShowEntityPane", _showEntityPane);
            _preferences.SetBool("ShowDiagnosticEntityPane", _showDiagnosticEntityPane);
            _preferences.SetBool("ShowStatusArea", _showStatusArea);
            _preferences.SetBool("ShowSelectionInspector", _showSelectionInspector);
            _preferences.SetBool("ShowActorSelectionInspector", _showActorSelectionInspector);
        }

        private void TrackHashMismatchContext(BattleContext context)
        {
            for (var i = 0; i < _hashMismatchContexts.Count; i++)
            {
                if (ReferenceEquals(_hashMismatchContexts[i].Context, context) &&
                    ReferenceEquals(_hashMismatchContexts[i].Session, context.Session)) return;
            }
            _hashMismatchContexts.Add((context, context.Session));
        }

        internal void Tick() => AutoRefresh();

        internal void Draw()
        {
            if (!_live && !HasEvidence) return;
            var isOffline = _diagnosticSource.IsOffline;
            var facade = isOffline ? null : BattleDebugFacadeProvider.Current;
            var diagnosticResolution = isOffline
                ? new BattleDebugDiagnosticSessionResolution(
                    BattleDebugDiagnosticSessionResolutionPhase.Ready,
                    _diagnosticSource.Session,
                    null,
                    healthSnapshot: _diagnosticSource.HealthSnapshot)
                : BattleDebugDiagnosticSessionResolver.Resolve(facade, EditorApplication.isPlaying);
            SynchronizeDiagnosticWorkspace(in diagnosticResolution, isOffline);
            var hasLiveSession = !isOffline &&
                                 diagnosticResolution.Phase != BattleDebugDiagnosticSessionResolutionPhase.NotPlaying &&
                                 diagnosticResolution.Phase != BattleDebugDiagnosticSessionResolutionPhase.FacadeUnavailable &&
                                 diagnosticResolution.Phase != BattleDebugDiagnosticSessionResolutionPhase.LogicSessionUnavailable;

            var selectedId = _selectedActorId != 0
                ? new BattleDebugEntityId(_selectedActorId)
                : default;
            IUnitFacade selectedUnit = null;
            if (hasLiveSession && selectedId.IsValid)
            {
                facade.TryResolveUnit(selectedId, out selectedUnit);
            }

            var ctx = new BattleDebugContext(
                facade,
                selectedId,
                selectedUnit,
                requestRepaint: Repaint,
                selectActor: SelectActor,
                openTrace: OpenTrace,
                openEvents: OpenEvents,
                openEvent: OpenEvent,
                openRecentFailures: OpenRecentFailures,
                openConfig: OpenConfig,
                seekReplayFrame: CanSeekReplayFrame() ? SeekReplayFrame : null,
                diagnosticSession: diagnosticResolution.Session,
                skillRuntimeService: diagnosticResolution.SkillRuntimeService,
                diagnosticResolution: diagnosticResolution,
                isOffline: isOffline,
                workspaceState: _diagnosticWorkspaceState,
                availableContentWidth: ResolveAvailableContentWidth(),
                onHashMismatchChanged: _live ? TrackHashMismatchContext : null,
                openTraceActorAttributes: OpenTraceActorAttributes,
                refreshPanels: RefreshPanels,
                openObject: isOffline ? OpenOfflineObject : null,
                objectIndex: _diagnosticSource.ObjectIndex,
                traceSequence: _diagnosticSource.TraceSequence,
                focusTrace: isOffline ? FocusOfflineTrace : null,
                openTriggerTrace: OpenTriggerTrace,
                openTriggerFlow: OpenTriggerFlow);

            if (isOffline && _focusOfflineTrace)
            {
                var panels = _panels.GetAll();
                for (var index = 0; index < panels.Count; index++)
                {
                    if (!(panels[index] is BattleDebugDiagnosticTracePanel trace)) continue;
                    using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
                    {
                        if (GUILayout.Button("退出放大", EditorStyles.toolbarButton, GUILayout.Width(74f)))
                            _focusOfflineTrace = false;
                        GUILayout.Label("Trace 排查", EditorStyles.boldLabel);
                        GUILayout.FlexibleSpace();
                        DrawDiagnosticHistoryButtons();
                    }
                    var focusedContext = ctx.WithAvailableContentWidth(_host.position.width - 10f);
                    trace.DrawFocused(in focusedContext);
                    return;
                }
                _focusOfflineTrace = false;
            }

            DrawToolbar(in ctx, isOffline || hasLiveSession);
            if (_live && ShowSceneOverlay)
            {
                using (var scroll = new EditorGUILayout.ScrollViewScope(_sceneOverlayScroll))
                {
                    _sceneOverlayScroll = scroll.scrollPosition;
                    BattleDebugSceneOverlayPanel.Draw();
                }
                return;
            }

            DrawFrameCursor(in ctx);
            if (_showStatusArea)
            {
                DrawSourceStatus(hasLiveSession, in diagnosticResolution);
                if (_live)
                {
                    DrawLiveControls(hasLiveSession);
                    DrawReplayControls();
                }
            }
            else
            {
                DrawCriticalStatusMessages(in diagnosticResolution);
            }

            if (!isOffline && !hasLiveSession)
            {
                var message = EditorApplication.isPlaying
                    ? "当前没有活动中的战斗逻辑会话。离线证据可在战斗分析窗口查看。"
                    : "当前处于编辑模式。进入播放模式连接实时会话，或打开战斗分析查看离线证据。";
                EditorGUILayout.HelpBox(message, MessageType.Info);
                return;
            }

            DrawWorkspace(in ctx);

            AutoRefresh();
        }

        private void DrawToolbar(in BattleDebugContext ctx, bool hasSource)
        {
            DrawViewToolbar(in ctx, hasSource);
        }

        private void DrawViewToolbar(in BattleDebugContext ctx, bool hasSource)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            var replay = _live ? BattleReplayControlProvider.Current : null;
            var sourceName = _diagnosticSource.IsOffline ? "离线"
                : replay != null && replay.IsReplaySession ? "回放" : "实时";
            GUILayout.Label(sourceName, EditorStyles.miniBoldLabel, GUILayout.Width(34));
            if (_openAnalysis != null && GUILayout.Button(new GUIContent("战斗分析", "在独立窗口查看离线证据和批次"),
                    EditorStyles.toolbarButton, GUILayout.Width(68)))
                _openAnalysis();
            if (_selectedActorId > 0 && Width >= 720f &&
                GUILayout.Button(new GUIContent($"Actor #{_selectedActorId}", "返回所选角色"),
                    EditorStyles.toolbarButton, GUILayout.Width(100)))
                SwitchNavigationGroup(BattleDebugNavigationGroup.Actor);

            var showEntityPane = BattleDebugPaneLayout.ShowEntityPane(
                _navigationGroup, _showEntityPane, _showDiagnosticEntityPane);
            showEntityPane = GUILayout.Toggle(showEntityPane,
                new GUIContent("实体", "显示或收起当前工作区的 Actor 导航"),
                EditorStyles.toolbarButton, GUILayout.Width(42));
            if (_navigationGroup == BattleDebugNavigationGroup.Actor)
                _showEntityPane = showEntityPane;
            else
                _showDiagnosticEntityPane = showEntityPane;
            var showInspector = BattleDebugPaneLayout.ShowInspector(
                _navigationGroup, _showActorSelectionInspector, _showSelectionInspector);
            showInspector = GUILayout.Toggle(showInspector,
                new GUIContent("检查器", "显示或收起当前工作区的选择检查器"),
                EditorStyles.toolbarButton, GUILayout.Width(54));
            if (_navigationGroup == BattleDebugNavigationGroup.Actor)
                _showActorSelectionInspector = showInspector;
            else
                _showSelectionInspector = showInspector;

            DrawDiagnosticHistoryButtons();

            if (_live)
                ShowSceneOverlay = GUILayout.Toggle(ShowSceneOverlay,
                    new GUIContent("场景叠加", "管理 Scene View 的 MOBA 调试叠加层"),
                    EditorStyles.toolbarButton, GUILayout.Width(66));
            using (new EditorGUI.DisabledScope(!hasSource))
            {
                if (EditorGUILayout.DropdownButton(new GUIContent("模块", "按需打开调试模块"),
                        FocusType.Passive, EditorStyles.toolbarDropDown, GUILayout.Width(52)))
                    ShowModuleMenu(in ctx);
            }
            GUILayout.FlexibleSpace();

            if (GUILayout.Button(
                    new GUIContent("↻", "立即刷新实体和当前面板"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(26)))
            {
                _nextRefreshAt = EditorApplication.timeSinceStartup + _refreshIntervalSeconds;
                RefreshEntities();
                Repaint();
            }

            if (_live)
            {
                _autoRefresh = GUILayout.Toggle(_autoRefresh,
                    new GUIContent("自动", "窗口定时刷新；不改变底层诊断采集"),
                    EditorStyles.toolbarButton, GUILayout.Width(42));
                if (!BattleDebugNavigation.UseCompactNavigation(Width)) DrawRefreshIntervalControl();
            }
            if (EditorGUILayout.DropdownButton(
                    new GUIContent("数据与工具", "导入导出、回放与窗口设置"),
                    FocusType.Passive, EditorStyles.toolbarDropDown, GUILayout.Width(86)))
                ShowDataMenu(in ctx);

            EditorGUILayout.EndHorizontal();
        }

        private void DrawDiagnosticHistoryButtons()
        {
            using (new EditorGUI.DisabledScope(!_diagnosticWorkspaceState.Navigation.CanGoBack))
                if (GUILayout.Button(new GUIContent("◀", "返回上一个诊断选择"), EditorStyles.toolbarButton, GUILayout.Width(26)))
                    NavigateDiagnosticHistory(back: true);
            using (new EditorGUI.DisabledScope(!_diagnosticWorkspaceState.Navigation.CanGoForward))
                if (GUILayout.Button(new GUIContent("▶", "前进到下一个诊断选择"), EditorStyles.toolbarButton, GUILayout.Width(26)))
                    NavigateDiagnosticHistory(back: false);
        }

        private void ShowModuleMenu(in BattleDebugContext ctx)
        {
            var menu = new GenericMenu();
            var panels = _panels.GetAll();
            var currentModuleId = _workspace == BattleDebugWorkspace.Actor
                ? _actorModuleId : _primaryDiagnosticModuleId;
            foreach (var panel in panels)
            {
                var descriptor = BattleDebugModuleCatalog.Describe(panel);
                var group = BattleDebugNavigation.GroupOf(panel);
                var groupName = BattleDebugNavigation.DisplayNames[BattleDebugNavigation.IndexOf(group)];
                var source = descriptor.Sources == BattleDebugModuleSourceSupport.All ? "实时・离线"
                    : descriptor.Sources == BattleDebugModuleSourceSupport.Live ? "实时" : "离线";
                var label = $"{groupName}/{descriptor.DisplayName.Replace('/', '／')} [{source}]";
                var reason = BattleDebugModuleCatalog.GetUnavailableReason(panel, in ctx);
                if (reason != null)
                    menu.AddDisabledItem(new GUIContent($"{label} — {reason}"));
                else
                    menu.AddItem(new GUIContent(label), !ShowSceneOverlay && descriptor.StableId == currentModuleId,
                        () => ActivateModule(group, descriptor.StableId));
            }
            menu.ShowAsContext();
        }

        private void ActivateModule(BattleDebugNavigationGroup group, string moduleId)
        {
            if (moduleId != BattleDebugModuleIds.DiagnosticTrace) _focusOfflineTrace = false;
            ShowSceneOverlay = false;
            if (_navigationGroup != group)
                SwitchNavigationGroup(group);
            if (group == BattleDebugNavigationGroup.Actor)
            {
                _actorModuleId = moduleId;
            }
            else
            {
                _primaryDiagnosticModuleId = moduleId;
                _primaryDiagnosticWidgetId = string.Empty;
                RememberDiagnosticModule();
                _activeWorkspacePresetId = string.Empty;
            }
            _narrowInspectorTab = 0;
            _detailScroll = Vector2.zero;
            Repaint();
        }

        private void ShowDataMenu(in BattleDebugContext ctx)
        {
            var menu = new GenericMenu();
            if (_live)
            {
                if (CanExportLiveSnapshot())
                {
                    menu.AddItem(new GUIContent("数据/导出实时诊断"), false, ExportLiveArtifact);
                    menu.AddItem(new GUIContent("数据/导出本地问题包…"), false, ExportLiveIssue);
                }
                else
                {
                    menu.AddDisabledItem(new GUIContent("数据/导出实时诊断"));
                    menu.AddDisabledItem(new GUIContent("数据/导出本地问题包…"));
                }
                if (EditorApplication.isPlaying)
                    menu.AddItem(new GUIContent("回放/加载录像"), false, OpenReplay);
                else
                    menu.AddDisabledItem(new GUIContent("回放/加载录像"));
                menu.AddItem(new GUIContent("回放/渲染表现"), _renderReplayPresentation,
                    () => _renderReplayPresentation = !_renderReplayPresentation);
                menu.AddItem(new GUIContent("预览/编辑器驱动（Flow Pump）"), false, EditorGameFlowPumpWindow.Open);
                menu.AddItem(new GUIContent("同步诊断/帧同步测试"), false, FrameSyncTestWindow.Open);
                MobaShowcaseMaintenance.AddMenuItems(menu);
            }
            menu.AddItem(new GUIContent("视图/显示状态区"), _showStatusArea,
                () => { _showStatusArea = !_showStatusArea; Repaint(); });
            if (_live && BattleDebugNavigation.UseCompactNavigation(Width))
            {
                var selectedInterval = FindRefreshIntervalOption(_refreshIntervalSeconds);
                for (var i = 0; i < RefreshIntervalOptions.Length; i++)
                {
                    var option = i;
                    menu.AddItem(new GUIContent("刷新频率/" + RefreshIntervalLabels[i]),
                        i == selectedInterval, () =>
                        {
                            _refreshIntervalSeconds = RefreshIntervalOptions[option];
                            _nextRefreshAt = EditorApplication.timeSinceStartup;
                            Repaint();
                        });
                }
            }

            var menuContext = ctx;
            var cmds = BattleDebugToolbarCommandRegistry.GetAll();
            for (int i = 0; i < cmds.Count; i++)
            {
                var cmd = cmds[i];
                if (cmd == null || !cmd.IsVisible(in ctx)) continue;
                if (cmd.IsEnabled(in ctx))
                    menu.AddItem(new GUIContent("工具/" + cmd.Label), false,
                        () => cmd.Execute(in menuContext));
                else
                    menu.AddDisabledItem(new GUIContent("工具/" + cmd.Label));
            }
            menu.ShowAsContext();
        }

        private void DrawFrameCursor(in BattleDebugContext ctx)
        {
            var workspace = ctx.WorkspaceState;
            if (workspace == null || !workspace.Scope.IsValid)
            {
                return;
            }

            var cursor = workspace.FrameCursor;
            var latestFrame = ResolveLatestCompleteFrame(in ctx);
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            GUILayout.Label("帧游标", EditorStyles.miniBoldLabel, GUILayout.Width(42));

            EditorGUI.BeginChangeCheck();
            var requestedFrame = EditorGUILayout.DelayedIntField(
                cursor.HasFrame ? cursor.Frame : BattleDiagnosticFrames.Invalid,
                GUILayout.Width(72));
            if (EditorGUI.EndChangeCheck() && BattleDiagnosticFrames.IsValid(requestedFrame))
            {
                workspace.SetFrame(requestedFrame);
                cursor = workspace.FrameCursor;
            }

            GUILayout.Label(
                cursor.FollowsLive ? "跟随最新" : ResolveFrameCursorReason(cursor.ChangeReason),
                EditorStyles.miniLabel,
                GUILayout.Width(72));
            if (BattleDiagnosticFrames.IsValid(latestFrame))
            {
                GUILayout.Label($"最新 F{latestFrame}", EditorStyles.miniLabel, GUILayout.Width(72));
            }
            else
            {
                GUILayout.Label("最新帧不可用", EditorStyles.miniLabel, GUILayout.Width(82));
            }

            var selection = workspace.Selection;
            if (selection.IsValid)
            {
                GUILayout.Label(
                    $"{BattleDebugDisplayText.SelectionKind(selection.Kind)} #{selection.Id}",
                    EditorStyles.miniLabel,
                    GUILayout.MinWidth(110));
            }

            GUILayout.FlexibleSpace();
            EditorGUI.BeginDisabledGroup(
                cursor.FollowsLive || !BattleDiagnosticFrames.IsValid(latestFrame));
            if (GUILayout.Button(
                    new GUIContent("跟随最新", "将诊断帧游标恢复到当前数据源的最新完整帧"),
                    GUILayout.Width(68)))
            {
                workspace.SetFollowLive(true, latestFrame);
            }
            EditorGUI.EndDisabledGroup();

            EditorGUI.BeginDisabledGroup(ctx.SeekReplayFrame == null || !cursor.HasFrame);
            if (GUILayout.Button(
                    new GUIContent("定位回放", "暂停回放并将逻辑世界定位到当前诊断帧游标"),
                    GUILayout.Width(82)))
            {
                if (ctx.SeekReplayFrame != null && ctx.SeekReplayFrame(cursor.Frame))
                {
                    _fileStatus = $"回放已定位到诊断帧 F{cursor.Frame}。";
                    _fileStatusType = MessageType.Info;
                }
                else
                {
                    _fileStatus = $"无法将回放定位到诊断帧 F{cursor.Frame}；该帧可能超出录像范围。";
                    _fileStatusType = MessageType.Warning;
                }
            }
            EditorGUI.EndDisabledGroup();
            EditorGUILayout.EndHorizontal();
        }

        private int ResolveLatestCompleteFrame(in BattleDebugContext ctx)
        {
            if (ctx.DiagnosticResolution.HasHealthSnapshot)
            {
                return ctx.DiagnosticResolution.HealthSnapshot.Value.LastSuccessfulStateFrame;
            }

            return ctx.IsOffline
                ? _diagnosticSource.LatestCompleteFrame
                : BattleDiagnosticFrames.Invalid;
        }

        private static string ResolveFrameCursorReason(BattleDiagnosticFrameCursorChangeReason reason)
        {
            switch (reason)
            {
                case BattleDiagnosticFrameCursorChangeReason.UserSelectedFrame:
                    return "手工设定";
                case BattleDiagnosticFrameCursorChangeReason.SelectionNavigation:
                    return "选择定位";
                case BattleDiagnosticFrameCursorChangeReason.RetainedRangeClamped:
                    return "保留区约束";
                case BattleDiagnosticFrameCursorChangeReason.SessionChanged:
                    return "会话切换";
                case BattleDiagnosticFrameCursorChangeReason.FollowLiveAdvanced:
                    return "最新推进";
                default:
                    return "固定帧";
            }
        }

        private void DrawSourceStatus(
            bool hasLiveSession,
            in BattleDebugDiagnosticSessionResolution diagnosticResolution)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            GUILayout.Label("数据源", EditorStyles.miniBoldLabel, GUILayout.Width(42));
            if (_diagnosticSource.IsOffline)
            {
                GUILayout.Label("离线", GUILayout.Width(30));
                GUILayout.Label(_diagnosticSource.DisplayName, EditorStyles.miniLabel);
                var info = _diagnosticSource.Session.SessionInfo;
                GUILayout.FlexibleSpace();
                GUILayout.Label($"会话={info.Scope.SessionId}  世界={info.Scope.WorldId}  {BattleDebugDisplayText.ConnectionState(info.ConnectionState)}/{BattleDebugDisplayText.CaptureState(info.CaptureState)}", EditorStyles.miniLabel);
                DrawDiagnosticRevisions(_diagnosticSource.Session, null, null, null);
            }
            else
            {
                var replay = BattleReplayControlProvider.Current;
                if (hasLiveSession && replay != null && replay.IsReplaySession)
                {
                    GUILayout.Label("录像回放", GUILayout.Width(52));
                    GUILayout.Label(replay.RenderPresentation ? "表现渲染" : "纯逻辑", GUILayout.Width(52));
                    GUILayout.Label(Path.GetFileName(replay.ReplayPath), EditorStyles.miniLabel);
                }
                else
                {
                    GUILayout.Label(hasLiveSession ? "实时会话" : "未连接", EditorStyles.miniLabel);
                }

                if (diagnosticResolution.IsReady)
                {
                    DrawDiagnosticRevisions(
                        diagnosticResolution.Session,
                        diagnosticResolution.SkillRuntimeService,
                        diagnosticResolution.StateSampler,
                        diagnosticResolution.EventCollector);
                }
                else
                {
                    GUILayout.FlexibleSpace();
                    GUILayout.Label(diagnosticResolution.StatusMessage, EditorStyles.miniLabel);
                }
            }
            EditorGUILayout.EndHorizontal();

            if (!_diagnosticSource.IsOffline && diagnosticResolution.IsReady)
            {
                DrawProducerHealthWarning(in diagnosticResolution);
            }

            var panelLoadErrors = _panels.LoadErrors;
            if (panelLoadErrors != null && panelLoadErrors.Count > 0)
            {
                var suffix = panelLoadErrors.Count > 1
                    ? $"\n另有 {panelLoadErrors.Count - 1} 个面板加载失败。"
                    : string.Empty;
                EditorGUILayout.HelpBox(
                    "战斗调试面板加载失败：" + panelLoadErrors[0] + suffix,
                    MessageType.Warning);
            }

            if (!string.IsNullOrEmpty(_fileStatus))
            {
                EditorGUILayout.HelpBox(_fileStatus, _fileStatusType);
            }
        }

        private void DrawCriticalStatusMessages(
            in BattleDebugDiagnosticSessionResolution diagnosticResolution)
        {
            if (!_diagnosticSource.IsOffline && diagnosticResolution.IsReady)
            {
                DrawProducerHealthWarning(in diagnosticResolution);
            }

            var panelLoadErrors = _panels.LoadErrors;
            if (panelLoadErrors != null && panelLoadErrors.Count > 0)
            {
                EditorGUILayout.HelpBox(
                    "战斗调试面板加载失败：" + panelLoadErrors[0],
                    MessageType.Warning);
            }

            if (!string.IsNullOrEmpty(_fileStatus))
            {
                EditorGUILayout.HelpBox(_fileStatus, _fileStatusType);
            }
        }

        private static void DrawDiagnosticRevisions(
            IBattleDiagnosticReadOnlySession session,
            MobaSkillCastRuntimeService skillRuntimeService,
            MobaBattleDiagnosticStateSampler stateSampler,
            MobaBattleDiagnosticEventCollector eventCollector)
        {
            if (session == null) return;

            GUILayout.FlexibleSpace();
            GUILayout.Label(
                $"能力={session.SessionInfo.Capabilities}  事件版本={session.EventStoreRevision} 状态版本={session.StateStoreRevision} Trace版本={session.TraceStoreRevision}",
                EditorStyles.miniLabel);
            if (stateSampler != null || eventCollector != null)
            {
                GUILayout.Label(
                    $"帧={stateSampler?.LastSuccessfulSampleFrame ?? BattleDiagnosticFrames.Invalid} 序列={eventCollector?.LastSequence ?? 0L} 失败={stateSampler?.SampleFailureCount ?? 0L}/{eventCollector?.CollectFailureCount ?? 0L}",
                    EditorStyles.miniLabel);
            }
            if (skillRuntimeService != null)
            {
                var scan = skillRuntimeService.ScanDiagnostics();
                GUILayout.Label(
                    $"技能={scan.ActiveRuntimes} 等待={scan.WaitingChildrenRuntimes} 子对象={scan.PendingChildren}",
                    EditorStyles.miniLabel);
            }
        }

        private static void DrawProducerHealthWarning(
            in BattleDebugDiagnosticSessionResolution resolution)
        {
            var stateError = resolution.StateSampler?.LastSampleError;
            var eventError = resolution.EventCollector?.LastCollectError;
            if (string.IsNullOrEmpty(stateError) && string.IsNullOrEmpty(eventError)) return;

            var message = string.Empty;
            if (!string.IsNullOrEmpty(stateError))
            {
                message = "状态采样失败: " + stateError;
            }
            if (!string.IsNullOrEmpty(eventError))
            {
                if (message.Length > 0) message += "\n";
                message += "事件采集失败: " + eventError;
            }
            EditorGUILayout.HelpBox(message, MessageType.Warning);
        }

        private void DrawLiveControls(bool hasLiveSession)
        {
            if (_diagnosticSource.IsOffline || !hasLiveSession) return;

            var replay = BattleReplayControlProvider.Current;
            if (replay != null && replay.IsReplaySession) return;

            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            GUILayout.Label("现场", EditorStyles.miniBoldLabel, GUILayout.Width(32));
            var isPaused = EditorApplication.isPaused;
            if (GUILayout.Button(
                    new GUIContent(isPaused ? "恢复现场" : "冻结现场", "暂停或恢复 Unity 播放循环；冻结后可稳定检查实时对象与溯源信息。"),
                    GUILayout.Width(72)))
            {
                EditorApplication.isPaused = !isPaused;
                Repaint();
            }

            EditorGUI.BeginDisabledGroup(!EditorApplication.isPaused);
            if (GUILayout.Button(new GUIContent("单帧", "在保持暂停的前提下推进 Unity 播放循环一帧。"), GUILayout.Width(46)))
            {
                EditorApplication.Step();
                RefreshEntities();
                Repaint();
            }
            EditorGUI.EndDisabledGroup();
            GUILayout.Label(
                EditorApplication.isPaused ? "已冻结：可检查当前对象" : "运行中",
                EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        private void DrawReplayControls()
        {
            if (_diagnosticSource.IsOffline) return;

            var replay = BattleReplayControlProvider.Current;
            if (replay == null || !replay.IsReplaySession) return;

            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            GUILayout.Label("回放", EditorStyles.miniBoldLabel, GUILayout.Width(32));

            if (GUILayout.Button(replay.IsPlaying ? "暂停" : "播放", GUILayout.Width(46)))
            {
                if (replay.IsPlaying) replay.Pause();
                else replay.Play();
            }

            EditorGUI.BeginDisabledGroup(replay.CurrentFrame <= 0);
            if (GUILayout.Button(new GUIContent("<", "后退一帧；必要时回滚或重建逻辑世界"), GUILayout.Width(26)))
            {
                ReplayAction(replay.StepBackward, "后退");
            }
            EditorGUI.EndDisabledGroup();

            EditorGUI.BeginDisabledGroup(replay.CurrentFrame >= replay.LastFrame);
            if (GUILayout.Button(new GUIContent(">", "前进一帧"), GUILayout.Width(26)))
            {
                ReplayAction(replay.StepForward, "前进");
            }
            EditorGUI.EndDisabledGroup();

            EditorGUI.BeginChangeCheck();
            var targetFrame = EditorGUILayout.IntSlider(
                replay.CurrentFrame,
                0,
                Mathf.Max(0, replay.LastFrame),
                GUILayout.MinWidth(180));
            if (EditorGUI.EndChangeCheck())
            {
                if (!replay.SeekToFrame(targetFrame))
                {
                    _fileStatus = $"跳转失败：无法将回放世界定位到第 {targetFrame} 帧。";
                    _fileStatusType = MessageType.Error;
                }
                RefreshEntities();
            }

            GUILayout.Label($"{replay.CurrentFrame}/{replay.LastFrame}", EditorStyles.miniLabel, GUILayout.Width(78));
            GUILayout.Label("速度", EditorStyles.miniLabel, GUILayout.Width(28));
            replay.PlaybackSpeed = EditorGUILayout.FloatField(replay.PlaybackSpeed, GUILayout.Width(42));
            GUILayout.Label("x", EditorStyles.miniLabel, GUILayout.Width(10));
            EditorGUILayout.EndHorizontal();
        }

        private bool CanSeekReplayFrame()
        {
            if (!_live) return false;
            var replay = BattleReplayControlProvider.Current;
            return !_diagnosticSource.IsOffline && replay != null && replay.IsReplaySession;
        }

        private bool SeekReplayFrame(int frame)
        {
            var replay = BattleReplayControlProvider.Current;
            if (_diagnosticSource.IsOffline || replay == null || !replay.IsReplaySession ||
                frame < 0 || frame > replay.LastFrame)
            {
                return false;
            }

            replay.Pause();
            if (!replay.SeekToFrame(frame)) return false;

            RefreshEntities();
            Repaint();
            return true;
        }

        private void ReplayAction(Func<bool> action, string label)
        {
            if (action == null || !action())
            {
                _fileStatus = $"{label}失败：回放会话未能推进到目标帧。";
                _fileStatusType = MessageType.Error;
            }
            RefreshEntities();
            Repaint();
        }

        private void DrawEntityList()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(_entityPaneWidth));

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label($"Actor {_visibleEntities.Count}/{_totalEntityCount}",
                EditorStyles.miniBoldLabel, GUILayout.Width(88));
            var newFilter = GUILayout.TextField(_filter ?? string.Empty,
                EditorStyles.toolbarSearchField, GUILayout.MinWidth(40));
            if (!string.Equals(newFilter, _filter, StringComparison.Ordinal))
            {
                _filter = newFilter;
                RefreshEntities();
            }
            EditorGUI.BeginDisabledGroup(string.IsNullOrEmpty(_filter));
            if (GUILayout.Button(new GUIContent("×", "清除实体过滤"),
                    EditorStyles.toolbarButton, GUILayout.Width(22)))
            {
                _filter = string.Empty;
                RefreshEntities();
                GUI.FocusControl(null);
            }
            EditorGUI.EndDisabledGroup();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("ID", GUILayout.Width(22));
            _jumpId = GUILayout.TextField(_jumpId ?? string.Empty, GUILayout.MinWidth(45));
            if (GUILayout.Button("跳转", GUILayout.Width(40)))
            {
                if (long.TryParse(_jumpId, out var actorId))
                {
                    SelectActor(actorId);
                    GUI.FocusControl(null);
                }
                else
                {
                    _selectionStatus = "请输入有效的 Actor ID。";
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginDisabledGroup(_visibleEntities.Count == 0);
            if (GUILayout.Button(new GUIContent("<", "选择上一个可见 Actor"), GUILayout.Width(24)))
            {
                SelectRelativeEntity(-1);
            }
            if (GUILayout.Button(new GUIContent(">", "选择下一个可见 Actor"), GUILayout.Width(24)))
            {
                SelectRelativeEntity(1);
            }
            EditorGUI.EndDisabledGroup();
            EditorGUI.BeginDisabledGroup(_selectedActorId == 0);
            if (GUILayout.Button(new GUIContent("×", "清除 Actor 选择"), GUILayout.Width(24)))
            {
                ClearActorSelection();
            }
            EditorGUI.EndDisabledGroup();
            EditorGUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_selectionStatus))
            {
                EditorGUILayout.HelpBox(_selectionStatus, MessageType.Info);
            }

            _entityScroll = EditorGUILayout.BeginScrollView(_entityScroll);

            if (_visibleEntities.Count == 0)
            {
                EditorGUILayout.LabelField("暂无实体", EditorStyles.miniLabel);
            }
            else
            {
                for (int i = 0; i < _visibleEntities.Count; i++)
                {
                    var id = _visibleEntities[i];
                    var selected = id.ActorId == _selectedActorId;
                    var style = selected ? EditorStyles.toolbarButton : EditorStyles.miniButton;
                    if (GUILayout.Button(id.ToString(), style))
                    {
                        SelectActor(id.ActorId);
                        GUI.FocusControl(null);
                    }
                }
            }

            EditorGUILayout.EndScrollView();

            EditorGUILayout.EndVertical();
        }

        private void DrawEntityPaneSplitter()
        {
            var splitterRect = GUILayoutUtility.GetRect(
                SplitterWidth,
                SplitterWidth,
                GUILayout.ExpandHeight(true));
            EditorGUIUtility.AddCursorRect(splitterRect, MouseCursor.ResizeHorizontal);
            EditorGUI.DrawRect(splitterRect, new Color(0f, 0f, 0f, 0.18f));

            var currentEvent = Event.current;
            if (currentEvent.type == EventType.MouseDown &&
                currentEvent.button == 0 &&
                splitterRect.Contains(currentEvent.mousePosition))
            {
                _resizingEntityPane = true;
                currentEvent.Use();
            }
            else if (_resizingEntityPane && currentEvent.type == EventType.MouseDrag)
            {
                _entityPaneWidth = Mathf.Clamp(
                    _entityPaneWidth + currentEvent.delta.x,
                    MinEntityPaneWidth,
                    Mathf.Min(MaxEntityPaneWidth, Mathf.Max(MinEntityPaneWidth, Width - 260f)));
                Repaint();
                currentEvent.Use();
            }
            else if (_resizingEntityPane &&
                     (currentEvent.type == EventType.MouseUp || currentEvent.rawType == EventType.MouseUp))
            {
                _resizingEntityPane = false;
                _preferences.SetFloat("EntityPaneWidth", _entityPaneWidth);
                currentEvent.Use();
            }
        }

        private void DrawWorkspace(in BattleDebugContext ctx)
        {
            var currentGroupIndex = BattleDebugNavigation.IndexOf(_navigationGroup);
            int nextGroupIndex;
            if (BattleDebugNavigation.UseCompactNavigation(Width))
            {
                EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
                GUILayout.Label("工作区", GUILayout.Width(42));
                nextGroupIndex = EditorGUILayout.Popup(currentGroupIndex,
                    BattleDebugNavigation.DisplayNames, EditorStyles.toolbarPopup,
                    GUILayout.MinWidth(120f), GUILayout.MaxWidth(220f));
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
            }
            else
            {
                nextGroupIndex = GUILayout.Toolbar(currentGroupIndex,
                    BattleDebugNavigation.DisplayNames, GUILayout.Height(24));
            }
            var nextGroup = BattleDebugNavigation.OrderedGroups[nextGroupIndex];
            if (nextGroup != _navigationGroup)
                SwitchNavigationGroup(nextGroup);

            var showEntityPane = IsEntityPaneVisible();
            var showInspector = BattleDebugPaneLayout.ShowInspector(
                _navigationGroup, _showActorSelectionInspector, _showSelectionInspector);
            var workspaceCtx = ctx.WithAvailableContentWidth(ResolveAvailableContentWidth());
            var useInspectorColumn = showInspector && CanDockInspector(showEntityPane);
            if (useInspectorColumn)
            {
                EditorGUILayout.BeginHorizontal();
                if (showEntityPane)
                {
                    DrawEntityList();
                    DrawEntityPaneSplitter();
                }
                DrawEntityDetails(in workspaceCtx);
                DrawInspectorPaneSplitter();
                EditorGUILayout.BeginVertical(GUILayout.Width(_inspectorPaneWidth));
                _selectionInspector.Draw(in workspaceCtx);
                EditorGUILayout.EndVertical();
                EditorGUILayout.EndHorizontal();
                return;
            }

            EditorGUILayout.BeginVertical();
            if (showInspector)
            {
                _narrowInspectorTab = GUILayout.Toolbar(_narrowInspectorTab,
                    new[] { "主视图", "检查器" }, GUILayout.Height(22));
            }
            else
            {
                _narrowInspectorTab = 0;
            }
            if (showInspector && _narrowInspectorTab == 1)
            {
                _selectionInspector.Draw(in workspaceCtx);
                EditorGUILayout.EndVertical();
                return;
            }
            EditorGUILayout.BeginHorizontal();
            if (showEntityPane)
            {
                DrawEntityList();
                DrawEntityPaneSplitter();
            }
            DrawEntityDetails(in workspaceCtx);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private bool IsEntityPaneVisible() => BattleDebugPaneLayout.ShowEntityPane(
            _navigationGroup, _showEntityPane, _showDiagnosticEntityPane);

        private bool CanDockInspector(bool showEntityPane) =>
            Width >= Mathf.Max(InspectorColumnThreshold,
                _inspectorPaneWidth + (showEntityPane ? _entityPaneWidth + SplitterWidth : 0f) +
                360f + SplitterWidth);

        private float ResolveAvailableContentWidth()
        {
            var width = Width;
            var showEntityPane = IsEntityPaneVisible();
            var showInspector = BattleDebugPaneLayout.ShowInspector(
                _navigationGroup, _showActorSelectionInspector, _showSelectionInspector);
            var dockInspector = showInspector && CanDockInspector(showEntityPane);
            if (showEntityPane && (dockInspector || !showInspector || _narrowInspectorTab == 0))
                width -= _entityPaneWidth + SplitterWidth;
            if (dockInspector)
                width -= _inspectorPaneWidth + SplitterWidth;
            return Mathf.Max(260f, width - 8f);
        }

        private void DrawInspectorPaneSplitter()
        {
            var splitterRect = GUILayoutUtility.GetRect(
                SplitterWidth,
                SplitterWidth,
                GUILayout.ExpandHeight(true));
            EditorGUIUtility.AddCursorRect(splitterRect, MouseCursor.ResizeHorizontal);
            EditorGUI.DrawRect(splitterRect, new Color(0f, 0f, 0f, 0.18f));

            var currentEvent = Event.current;
            if (currentEvent.type == EventType.MouseDown &&
                currentEvent.button == 0 &&
                splitterRect.Contains(currentEvent.mousePosition))
            {
                _resizingInspectorPane = true;
                currentEvent.Use();
            }
            else if (_resizingInspectorPane && currentEvent.type == EventType.MouseDrag)
            {
                _inspectorPaneWidth = Mathf.Clamp(
                    _inspectorPaneWidth - currentEvent.delta.x,
                    MinInspectorPaneWidth,
                    Mathf.Min(MaxInspectorPaneWidth, Mathf.Max(MinInspectorPaneWidth, Width - 420f)));
                Repaint();
                currentEvent.Use();
            }
            else if (_resizingInspectorPane &&
                     (currentEvent.type == EventType.MouseUp || currentEvent.rawType == EventType.MouseUp))
            {
                _resizingInspectorPane = false;
                _preferences.SetFloat("InspectorPaneWidth", _inspectorPaneWidth);
                currentEvent.Use();
            }
        }

        private void DrawEntityDetails(in BattleDebugContext ctx)
        {
            EditorGUILayout.BeginVertical();

            CollectVisiblePanels(in ctx);
            if (_visiblePanels.Count == 0)
            {
                EditorGUILayout.HelpBox("当前工作区没有可显示的面板。", MessageType.Info);
                EditorGUILayout.EndVertical();
                return;
            }

            var selectedIndex = GetSelectedPanelIndex();
            if (_workspace == BattleDebugWorkspace.Actor)
            {
                var indexById = FindVisiblePanelIndex(_actorModuleId);
                if (indexById >= 0) selectedIndex = indexById;
            }
            selectedIndex = Mathf.Clamp(selectedIndex, 0, _visiblePanels.Count - 1);
            var names = new string[_visiblePanels.Count];
            for (var i = 0; i < _visiblePanels.Count; i++)
            {
                names[i] = _visiblePanels[i].Name;
            }

            if (_workspace == BattleDebugWorkspace.Diagnostics)
            {
                BuildDiagnosticGroupIndices();
                if (_groupPanelIndices.Count == 0)
                {
                    EditorGUILayout.HelpBox("当前分组没有可用面板。", MessageType.Info);
                    EditorGUILayout.EndVertical();
                    return;
                }
                DrawDiagnosticsWorkspace(in ctx, names);
                EditorGUILayout.EndVertical();
                return;
            }

            var nextIndex = GUILayout.Toolbar(
                selectedIndex,
                names,
                EditorStyles.toolbarButton,
                GUILayout.Height(22));
            if (nextIndex != selectedIndex)
            {
                _detailScroll = Vector2.zero;
            }
            SetSelectedPanelIndex(nextIndex);
            _actorModuleId = GetVisibleModuleId(nextIndex);

            var selected = _visiblePanels[nextIndex];
            var ownsScroll = selected is IBattleDebugPanelLayout layout && layout.OwnsScrollView;
            if (ownsScroll)
            {
                selected.Draw(in ctx);
            }
            else
            {
                _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll);
                selected.Draw(in ctx);
                EditorGUILayout.EndScrollView();
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawDiagnosticsWorkspace(in BattleDebugContext ctx, string[] names)
        {
            RestoreDiagnosticModuleSelections();
            DrawDiagnosticsWorkspaceControls(in ctx, names);

            var primaryIndex = Mathf.Clamp(
                _selectedDiagnosticsPanelIndex,
                0,
                _visiblePanels.Count - 1);
            var secondaryIndex = Mathf.Clamp(
                _selectedSecondaryDiagnosticsPanelIndex,
                0,
                _visiblePanels.Count - 1);
            var showSecondary = _showSecondaryDiagnostics &&
                                HasDistinctDiagnosticSlots(
                                    _visiblePanels[primaryIndex],
                                    _primaryDiagnosticWidgetId,
                                    _visiblePanels[secondaryIndex],
                                    _secondaryDiagnosticWidgetId);
            var availableWidth = Mathf.Max(260f, ctx.AvailableContentWidth);

            if (!showSecondary)
            {
                DrawDiagnosticSlot(
                    in ctx,
                    _visiblePanels[primaryIndex],
                    BattleDebugWidgetSlot.Primary,
                    availableWidth,
                    ref _detailScroll,
                    ref _primaryDiagnosticWidgetId);
                return;
            }

            if (availableWidth >= 760f)
            {
                var contentWidth = Mathf.Max(520f, availableWidth - SplitterWidth);
                var primaryWidth = Mathf.Clamp(
                    contentWidth * _diagnosticSplitRatio,
                    260f,
                    contentWidth - 260f);
                var secondaryWidth = Mathf.Max(260f, contentWidth - primaryWidth);

                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.BeginVertical(GUILayout.Width(primaryWidth));
                DrawDiagnosticSlot(
                    in ctx,
                    _visiblePanels[primaryIndex],
                    BattleDebugWidgetSlot.Primary,
                    primaryWidth,
                    ref _detailScroll,
                    ref _primaryDiagnosticWidgetId);
                EditorGUILayout.EndVertical();
                DrawDiagnosticWorkspaceSplitter(contentWidth);
                EditorGUILayout.BeginVertical(GUILayout.Width(secondaryWidth));
                DrawDiagnosticSlot(
                    in ctx,
                    _visiblePanels[secondaryIndex],
                    BattleDebugWidgetSlot.Secondary,
                    secondaryWidth,
                    ref _secondaryDetailScroll,
                    ref _secondaryDiagnosticWidgetId);
                EditorGUILayout.EndVertical();
                EditorGUILayout.EndHorizontal();
                return;
            }

            DrawDiagnosticSlot(
                in ctx,
                _visiblePanels[primaryIndex],
                BattleDebugWidgetSlot.Primary,
                availableWidth,
                ref _detailScroll,
                ref _primaryDiagnosticWidgetId);
            EditorGUILayout.Space(4f);
            DrawDiagnosticSlot(
                in ctx,
                _visiblePanels[secondaryIndex],
                BattleDebugWidgetSlot.Secondary,
                availableWidth,
                ref _secondaryDetailScroll,
                ref _secondaryDiagnosticWidgetId);
        }

        private void DrawDiagnosticsWorkspaceControls(
            in BattleDebugContext ctx,
            string[] names)
        {
            var compact = ctx.AvailableContentWidth < 620f;
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            var groupNames = new string[_groupPanelIndices.Count];
            for (var i = 0; i < groupNames.Length; i++)
                groupNames[i] = BattleDebugNavigation.NavigationName(_visiblePanels[_groupPanelIndices[i]]);

            var presets = BattleDebugWorkspacePresets.All;
            var presetNames = new string[presets.Count + 1];
            presetNames[0] = "自定义";
            var presetIndex = 0;
            for (var i = 0; i < presets.Count; i++)
            {
                presetNames[i + 1] = presets[i].DisplayName;
                if (string.Equals(
                        presets[i].StableId,
                        _activeWorkspacePresetId,
                        StringComparison.Ordinal))
                {
                    presetIndex = i + 1;
                }
            }

            GUILayout.Label("布局", GUILayout.Width(28));
            var nextPresetIndex = EditorGUILayout.Popup(
                presetIndex,
                presetNames,
                EditorStyles.toolbarPopup,
                GUILayout.Width(compact ? 82f : 100f));
            if (nextPresetIndex != presetIndex)
            {
                if (nextPresetIndex == 0)
                {
                    _activeWorkspacePresetId = string.Empty;
                }
                else
                {
                    ApplyWorkspacePreset(presets[nextPresetIndex - 1]);
                }
                Repaint();
                EditorGUILayout.EndHorizontal();
                return;
            }

            GUILayout.Label("主", GUILayout.Width(16));
            var primaryIndex = Mathf.Clamp(
                _selectedDiagnosticsPanelIndex,
                0,
                _visiblePanels.Count - 1);
            var primaryGroupIndex = Mathf.Max(0, _groupPanelIndices.IndexOf(primaryIndex));
            var nextPrimaryIndex = EditorGUILayout.Popup(
                primaryGroupIndex,
                groupNames,
                EditorStyles.toolbarPopup,
                GUILayout.MinWidth(compact ? 70f : 100f),
                GUILayout.MaxWidth(compact ? 120f : 190f));
            if (nextPrimaryIndex != primaryGroupIndex)
            {
                SelectPrimaryDiagnosticPanel(_groupPanelIndices[nextPrimaryIndex], true);
            }

            if (compact)
            {
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            }

            var nextShowSecondary = GUILayout.Toggle(
                _showSecondaryDiagnostics,
                new GUIContent("辅", "并排或上下显示第二个分析模块"),
                EditorStyles.toolbarButton,
                GUILayout.Width(34));
            if (nextShowSecondary != _showSecondaryDiagnostics)
            {
                _showSecondaryDiagnostics = nextShowSecondary;
                _activeWorkspacePresetId = string.Empty;
                EnsureDistinctSecondarySelection();
            }

            EditorGUI.BeginDisabledGroup(!_showSecondaryDiagnostics);
            var secondaryIndex = Mathf.Clamp(
                _selectedSecondaryDiagnosticsPanelIndex,
                0,
                _visiblePanels.Count - 1);
            var secondaryNames = new string[names.Length];
            for (var i = 0; i < names.Length; i++)
            {
                var group = BattleDebugNavigation.GroupOf(_visiblePanels[i]);
                secondaryNames[i] = BattleDebugNavigation.DisplayNames[
                    BattleDebugNavigation.IndexOf(group)] + " / " +
                    BattleDebugNavigation.NavigationName(_visiblePanels[i]);
            }
            var nextSecondaryIndex = EditorGUILayout.Popup(
                secondaryIndex,
                secondaryNames,
                EditorStyles.toolbarPopup,
                GUILayout.MinWidth(compact ? 70f : 100f),
                GUILayout.MaxWidth(compact ? 150f : 190f));
            if (nextSecondaryIndex != secondaryIndex)
            {
                _selectedSecondaryDiagnosticsPanelIndex = nextSecondaryIndex;
                _secondaryDiagnosticModuleId = GetVisibleModuleId(nextSecondaryIndex);
                _secondaryDiagnosticWidgetId = string.Empty;
                _secondaryDetailScroll = Vector2.zero;
                _activeWorkspacePresetId = string.Empty;
                EnsureDistinctSecondarySelection();
            }
            EditorGUI.EndDisabledGroup();

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            var selectedIndex = Mathf.Clamp(
                _selectedDiagnosticsPanelIndex,
                0,
                _visiblePanels.Count - 1);
            var selectedGroupIndex = Mathf.Max(0, _groupPanelIndices.IndexOf(selectedIndex));

            EditorGUI.BeginDisabledGroup(selectedGroupIndex <= 0);
            if (GUILayout.Button(
                    new GUIContent("<", "上一个诊断面板"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(26)))
            {
                SelectPrimaryDiagnosticPanel(_groupPanelIndices[selectedGroupIndex - 1], true);
                selectedIndex = _selectedDiagnosticsPanelIndex;
                selectedGroupIndex--;
            }
            EditorGUI.EndDisabledGroup();

            EditorGUI.BeginDisabledGroup(selectedGroupIndex >= groupNames.Length - 1);
            if (GUILayout.Button(
                    new GUIContent(">", "下一个诊断面板"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(26)))
            {
                SelectPrimaryDiagnosticPanel(_groupPanelIndices[selectedGroupIndex + 1], true);
                selectedIndex = _selectedDiagnosticsPanelIndex;
                selectedGroupIndex++;
            }
            EditorGUI.EndDisabledGroup();
            GUILayout.Label(
                $"{selectedGroupIndex + 1}/{groupNames.Length}",
                EditorStyles.miniLabel,
                GUILayout.Width(42));

            GUILayout.FlexibleSpace();
            if (ctx.AvailableContentWidth >= 620f &&
                _navigationGroup == BattleDebugNavigationGroup.Investigation)
            {
                selectedIndex = DrawDiagnosticsShortcut<IBattleDebugEventsTarget>(
                    selectedIndex,
                    "事件",
                    "打开诊断事件");
                selectedIndex = DrawDiagnosticsShortcut<IBattleDebugTraceTarget>(
                    selectedIndex,
                    "Trace",
                    "打开 Trace 调查");
            }
            else if (ctx.AvailableContentWidth >= 620f &&
                     _navigationGroup == BattleDebugNavigationGroup.Runtime)
            {
                selectedIndex = DrawDiagnosticsShortcut<BattleDebugSkillRuntimesPanel>(
                    selectedIndex, "技能", "查看当前技能运行时");
                selectedIndex = DrawDiagnosticsShortcut<BattleDebugActiveObjectsPanel>(
                    selectedIndex, "活跃", "查看投射物、区域和持续对象");
                selectedIndex = DrawDiagnosticsShortcut<BattleDebugRuntimeObjectsPanel>(
                    selectedIndex,
                    "对象",
                    "打开运行时对象目录");
            }

            EditorGUILayout.EndHorizontal();
            if (selectedIndex != _selectedDiagnosticsPanelIndex)
            {
                SelectPrimaryDiagnosticPanel(selectedIndex, true);
            }

            BattleDebugTimeRangeSelector.Draw(
                ctx.WorkspaceState,
                ctx.AvailableContentWidth,
                ctx.RequestRepaint);
        }

        private void DrawDiagnosticSlot(
            in BattleDebugContext ctx,
            IBattleDebugPanel panel,
            BattleDebugWidgetSlot slot,
            float availableWidth,
            ref Vector2 scroll,
            ref string selectedWidgetId)
        {
            var widget = ResolveWidget(panel, selectedWidgetId, out var widgets, out var widgetIndex);
            selectedWidgetId = widget.StableId;
            var descriptor = widget.Descriptor;
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(
                slot == BattleDebugWidgetSlot.Primary ? "主视图" : "辅视图",
                EditorStyles.miniBoldLabel,
                GUILayout.Width(46));
            GUILayout.Label(descriptor.DisplayName, EditorStyles.boldLabel, GUILayout.MaxWidth(140f));
            if (widgets != null && widgets.Count > 1)
            {
                var names = new string[widgets.Count];
                for (var i = 0; i < widgets.Count; i++)
                {
                    names[i] = widgets[i].DisplayName;
                }
                var nextWidgetIndex = EditorGUILayout.Popup(
                    widgetIndex,
                    names,
                    EditorStyles.toolbarPopup,
                    GUILayout.MinWidth(100f),
                    GUILayout.MaxWidth(180f));
                if (nextWidgetIndex != widgetIndex)
                {
                    widget = widgets[nextWidgetIndex];
                    selectedWidgetId = widget.StableId;
                    scroll = Vector2.zero;
                    _activeWorkspacePresetId = string.Empty;
                }
            }
            else if (!string.Equals(widget.DisplayName, descriptor.DisplayName, StringComparison.Ordinal))
            {
                GUILayout.Label(widget.DisplayName, EditorStyles.miniLabel);
            }
            GUILayout.FlexibleSpace();
            GUILayout.Label(descriptor.Category, EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            var slotContext = ctx.WithAvailableContentWidth(Mathf.Max(260f, availableWidth - 4f));
            if (widget.OwnsScrollView)
            {
                widget.Draw(in slotContext);
                return;
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            widget.Draw(in slotContext);
            EditorGUILayout.EndScrollView();
        }

        private IBattleDebugWidget ResolveWidget(
            IBattleDebugPanel panel,
            string stableId,
            out IReadOnlyList<IBattleDebugWidget> widgets,
            out int selectedIndex)
        {
            widgets = (panel as IBattleDebugWidgetProvider)?.Widgets;
            if (widgets == null || widgets.Count == 0)
            {
                selectedIndex = 0;
                return GetWidget(panel);
            }

            for (var i = 0; i < widgets.Count; i++)
            {
                if (widgets[i] != null &&
                    string.Equals(widgets[i].StableId, stableId, StringComparison.Ordinal))
                {
                    selectedIndex = i;
                    return widgets[i];
                }
            }

            selectedIndex = 0;
            return widgets[0];
        }

        private bool HasDistinctDiagnosticSlots(
            IBattleDebugPanel primaryPanel,
            string primaryWidgetId,
            IBattleDebugPanel secondaryPanel,
            string secondaryWidgetId)
        {
            var primary = ResolveWidget(primaryPanel, primaryWidgetId, out _, out _);
            var secondary = ResolveWidget(secondaryPanel, secondaryWidgetId, out _, out _);
            return !ReferenceEquals(primaryPanel, secondaryPanel) ||
                   !string.Equals(primary.StableId, secondary.StableId, StringComparison.Ordinal);
        }

        private BattleDebugPanelWidgetAdapter GetWidget(IBattleDebugPanel panel)
        {
            if (!_widgetAdapters.TryGetValue(panel, out var widget))
            {
                widget = new BattleDebugPanelWidgetAdapter(panel);
                _widgetAdapters.Add(panel, widget);
            }

            return widget;
        }

        private void DrawDiagnosticWorkspaceSplitter(float contentWidth)
        {
            var splitterRect = GUILayoutUtility.GetRect(
                SplitterWidth,
                SplitterWidth,
                GUILayout.ExpandHeight(true));
            EditorGUIUtility.AddCursorRect(splitterRect, MouseCursor.ResizeHorizontal);
            EditorGUI.DrawRect(splitterRect, new Color(0f, 0f, 0f, 0.18f));

            var currentEvent = Event.current;
            if (currentEvent.type == EventType.MouseDown &&
                currentEvent.button == 0 &&
                splitterRect.Contains(currentEvent.mousePosition))
            {
                _resizingDiagnosticSplit = true;
                currentEvent.Use();
            }
            else if (_resizingDiagnosticSplit && currentEvent.type == EventType.MouseDrag)
            {
                _diagnosticSplitRatio = Mathf.Clamp(
                    _diagnosticSplitRatio + currentEvent.delta.x / Mathf.Max(1f, contentWidth),
                    0.3f,
                    0.7f);
                Repaint();
                currentEvent.Use();
            }
            else if (_resizingDiagnosticSplit &&
                     (currentEvent.type == EventType.MouseUp || currentEvent.rawType == EventType.MouseUp))
            {
                _resizingDiagnosticSplit = false;
                _preferences.SetFloat("DiagnosticSplitRatio", _diagnosticSplitRatio);
                currentEvent.Use();
            }
        }

        private int DrawDiagnosticsShortcut<TPanel>(
            int selectedIndex,
            string label,
            string tooltip)
        {
            var targetIndex = FindVisiblePanelIndex<TPanel>();
            if (targetIndex < 0) return selectedIndex;

            var active = selectedIndex == targetIndex;
            if (GUILayout.Button(
                    new GUIContent(label, tooltip),
                    active ? EditorStyles.toolbarButton : EditorStyles.miniButton,
                    GUILayout.Width(label == "对象" ? 58f : 48f),
                    GUILayout.Height(18f)))
            {
                return targetIndex;
            }

            return selectedIndex;
        }

        private int FindVisiblePanelIndex<TPanel>()
        {
            for (var i = 0; i < _visiblePanels.Count; i++)
            {
                if (_visiblePanels[i] is TPanel) return i;
            }

            return -1;
        }

        private int FindVisiblePanelIndex(string stableId)
        {
            if (string.IsNullOrEmpty(stableId)) return -1;

            for (var i = 0; i < _visiblePanels.Count; i++)
            {
                if (string.Equals(
                        BattleDebugModuleCatalog.GetStableId(_visiblePanels[i]),
                        stableId,
                        StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        private string GetVisibleModuleId(int index)
        {
            if (index < 0 || index >= _visiblePanels.Count) return string.Empty;
            return BattleDebugModuleCatalog.GetStableId(_visiblePanels[index]);
        }

        private void RestoreDiagnosticModuleSelections()
        {
            var primaryById = FindVisiblePanelIndex(_primaryDiagnosticModuleId);
            if (primaryById >= 0 &&
                BattleDebugNavigation.GroupOf(_visiblePanels[primaryById]) == _navigationGroup)
            {
                _selectedDiagnosticsPanelIndex = primaryById;
            }
            else
            {
                if (!string.IsNullOrEmpty(_activeWorkspacePresetId))
                {
                    _activeWorkspacePresetId = string.Empty;
                }
                _selectedDiagnosticsPanelIndex = _groupPanelIndices[0];
                _primaryDiagnosticModuleId = GetVisibleModuleId(_selectedDiagnosticsPanelIndex);
            }

            var secondaryById = FindVisiblePanelIndex(_secondaryDiagnosticModuleId);
            if (secondaryById >= 0)
            {
                _selectedSecondaryDiagnosticsPanelIndex = secondaryById;
            }
            else
            {
                _selectedSecondaryDiagnosticsPanelIndex = Mathf.Clamp(
                    _selectedSecondaryDiagnosticsPanelIndex,
                    0,
                    _visiblePanels.Count - 1);
                _secondaryDiagnosticModuleId = GetVisibleModuleId(_selectedSecondaryDiagnosticsPanelIndex);
            }

            EnsureDistinctSecondarySelection();
        }

        private void EnsureDistinctSecondarySelection()
        {
            if (_visiblePanels.Count == 0)
            {
                _showSecondaryDiagnostics = false;
                return;
            }

            _selectedDiagnosticsPanelIndex = Mathf.Clamp(
                _selectedDiagnosticsPanelIndex,
                0,
                _visiblePanels.Count - 1);
            _selectedSecondaryDiagnosticsPanelIndex = Mathf.Clamp(
                _selectedSecondaryDiagnosticsPanelIndex,
                0,
                _visiblePanels.Count - 1);

            var primaryPanel = _visiblePanels[_selectedDiagnosticsPanelIndex];
            var secondaryPanel = _visiblePanels[_selectedSecondaryDiagnosticsPanelIndex];
            if (HasDistinctDiagnosticSlots(
                    primaryPanel,
                    _primaryDiagnosticWidgetId,
                    secondaryPanel,
                    _secondaryDiagnosticWidgetId))
            {
                _secondaryDiagnosticModuleId = GetVisibleModuleId(_selectedSecondaryDiagnosticsPanelIndex);
                return;
            }

            var primaryWidget = ResolveWidget(
                primaryPanel,
                _primaryDiagnosticWidgetId,
                out var primaryWidgets,
                out var primaryWidgetIndex);
            _primaryDiagnosticWidgetId = primaryWidget.StableId;
            if (primaryWidgets != null && primaryWidgets.Count > 1)
            {
                var nextWidgetIndex = (primaryWidgetIndex + 1) % primaryWidgets.Count;
                _selectedSecondaryDiagnosticsPanelIndex = _selectedDiagnosticsPanelIndex;
                _secondaryDiagnosticModuleId = _primaryDiagnosticModuleId;
                _secondaryDiagnosticWidgetId = primaryWidgets[nextWidgetIndex].StableId;
                return;
            }

            if (_visiblePanels.Count > 1)
            {
                _selectedSecondaryDiagnosticsPanelIndex =
                    (_selectedDiagnosticsPanelIndex + 1) % _visiblePanels.Count;
                _secondaryDiagnosticModuleId = GetVisibleModuleId(_selectedSecondaryDiagnosticsPanelIndex);
                _secondaryDiagnosticWidgetId = string.Empty;
                return;
            }

            _showSecondaryDiagnostics = false;
        }

        private void ApplyWorkspacePreset(BattleDebugWorkspacePreset preset)
        {
            RememberDiagnosticModule();
            _navigationGroup = BattleDebugNavigation.GroupOfModuleId(preset.PrimaryModuleId);
            _activeWorkspacePresetId = preset.StableId;
            _primaryDiagnosticModuleId = preset.PrimaryModuleId;
            _primaryDiagnosticWidgetId = preset.PrimaryWidgetId;
            _secondaryDiagnosticModuleId = preset.SecondaryModuleId;
            _secondaryDiagnosticWidgetId = preset.SecondaryWidgetId;
            _showSecondaryDiagnostics = preset.ShowsSecondary;

            var primary = FindVisiblePanelIndex(_primaryDiagnosticModuleId);
            if (primary >= 0)
            {
                _selectedDiagnosticsPanelIndex = primary;
                RememberDiagnosticModule();
            }

            var secondary = FindVisiblePanelIndex(_secondaryDiagnosticModuleId);
            if (secondary >= 0)
            {
                _selectedSecondaryDiagnosticsPanelIndex = secondary;
            }

            EnsureDistinctSecondarySelection();
            _detailScroll = Vector2.zero;
            _secondaryDetailScroll = Vector2.zero;
        }

        private void SelectPrimaryDiagnosticPanel(int index, bool markCustom)
        {
            if (_visiblePanels.Count == 0) return;

            index = Mathf.Clamp(index, 0, _visiblePanels.Count - 1);
            _selectedDiagnosticsPanelIndex = index;
            _primaryDiagnosticModuleId = GetVisibleModuleId(index);
            _navigationGroup = BattleDebugNavigation.GroupOf(_visiblePanels[index]);
            RememberDiagnosticModule();
            _primaryDiagnosticWidgetId = string.Empty;
            if (markCustom)
            {
                _activeWorkspacePresetId = string.Empty;
            }

            _detailScroll = Vector2.zero;
            EnsureDistinctSecondarySelection();
        }

        private void CollectVisiblePanels(in BattleDebugContext ctx)
        {
            _visiblePanels.Clear();
            var panels = _panels.GetAll();
            if (panels == null) return;

            for (var i = 0; i < panels.Count; i++)
            {
                var panel = panels[i];
                if (panel == null) continue;
                var widget = GetWidget(panel);
                if (!widget.IsAvailable(in ctx)) continue;
                var workspace = panel is IBattleDebugPanelLayout layout
                    ? layout.Workspace
                    : BattleDebugWorkspace.Actor;
                if (workspace == _workspace)
                {
                    _visiblePanels.Add(panel);
                }
            }
        }

        private void BuildDiagnosticGroupIndices()
        {
            _groupPanelIndices.Clear();
            for (var i = 0; i < _visiblePanels.Count; i++)
            {
                if (BattleDebugNavigation.GroupOf(_visiblePanels[i]) == _navigationGroup)
                    _groupPanelIndices.Add(i);
            }
        }

        private void SwitchNavigationGroup(BattleDebugNavigationGroup group)
        {
            RememberDiagnosticModule();
            _navigationGroup = group;
            _activeWorkspacePresetId = string.Empty;
            _workspace = group == BattleDebugNavigationGroup.Actor
                ? BattleDebugWorkspace.Actor : BattleDebugWorkspace.Diagnostics;
            if (group != BattleDebugNavigationGroup.Actor)
                _primaryDiagnosticModuleId = GetRememberedModule(group);
            _showSecondaryDiagnostics = false;
            _detailScroll = Vector2.zero;
            _secondaryDetailScroll = Vector2.zero;
            _narrowInspectorTab = 0;
        }

        private string GetRememberedModule(BattleDebugNavigationGroup group)
        {
            switch (group)
            {
                case BattleDebugNavigationGroup.Runtime: return _lastRuntimeModuleId;
                case BattleDebugNavigationGroup.FrameSync: return _lastFrameSyncModuleId;
                case BattleDebugNavigationGroup.Session: return _lastSessionModuleId;
                default: return _lastInvestigationModuleId;
            }
        }

        private void RememberDiagnosticModule()
        {
            if (_workspace != BattleDebugWorkspace.Diagnostics) return;
            switch (_navigationGroup)
            {
                case BattleDebugNavigationGroup.Runtime:
                    _lastRuntimeModuleId = _primaryDiagnosticModuleId;
                    break;
                case BattleDebugNavigationGroup.Investigation:
                    _lastInvestigationModuleId = _primaryDiagnosticModuleId;
                    break;
                case BattleDebugNavigationGroup.FrameSync:
                    _lastFrameSyncModuleId = _primaryDiagnosticModuleId;
                    break;
                case BattleDebugNavigationGroup.Session:
                    _lastSessionModuleId = _primaryDiagnosticModuleId;
                    break;
            }
        }

        private int GetSelectedPanelIndex()
        {
            return _workspace == BattleDebugWorkspace.Actor
                ? _selectedActorPanelIndex
                : _selectedDiagnosticsPanelIndex;
        }

        private void SetSelectedPanelIndex(int index)
        {
            if (_workspace == BattleDebugWorkspace.Actor)
            {
                _selectedActorPanelIndex = index;
            }
            else
            {
                _selectedDiagnosticsPanelIndex = index;
            }
        }

        private void DrawRefreshIntervalControl()
        {
            EditorGUI.BeginDisabledGroup(!_autoRefresh);
            GUILayout.Label(new GUIContent("频率", "仅控制编辑器窗口从逻辑层轮询和重绘的频率，不改变逻辑层诊断采样频率"), EditorStyles.miniLabel, GUILayout.Width(30));
            var selectedIndex = FindRefreshIntervalOption(_refreshIntervalSeconds);
            var nextIndex = EditorGUILayout.Popup(selectedIndex, RefreshIntervalLabels, EditorStyles.toolbarPopup, GUILayout.Width(58));
            EditorGUI.EndDisabledGroup();

            if (nextIndex == selectedIndex) return;
            _refreshIntervalSeconds = RefreshIntervalOptions[Mathf.Clamp(nextIndex, 0, RefreshIntervalOptions.Length - 1)];
            _nextRefreshAt = EditorApplication.timeSinceStartup;
        }

        private static int FindRefreshIntervalOption(float value)
        {
            var closestIndex = 0;
            var closestDistance = float.MaxValue;
            for (var i = 0; i < RefreshIntervalOptions.Length; i++)
            {
                var distance = Mathf.Abs(RefreshIntervalOptions[i] - value);
                if (distance >= closestDistance) continue;
                closestDistance = distance;
                closestIndex = i;
            }
            return closestIndex;
        }

        private void AutoRefresh()
        {
            if (!_live || !_autoRefresh) return;

            var now = EditorApplication.timeSinceStartup;
            if (now < _nextRefreshAt) return;

            _nextRefreshAt = now + _refreshIntervalSeconds;
            RefreshEntities();
            Repaint();
        }

        private void RefreshEntities()
        {
            _entityRefreshBuffer.Clear();

            var filter = string.IsNullOrWhiteSpace(_filter) ? string.Empty : _filter.Trim();
            var selectedExists = false;
            var selectedVisibleIndex = -1;

            if (_diagnosticSource.IsOffline)
            {
                var actors = _diagnosticSource.Actors;
                _totalEntityCount = actors.Count;
                for (var i = 0; i < actors.Count; i++)
                {
                    var actor = actors[i];
                    if (actor.ActorId == _selectedActorId) selectedExists = true;
                    if (actor.ActorId <= 0 || actor.ActorId > int.MaxValue) continue;
                    if (!MatchesOfflineActor(in actor, filter)) continue;
                    _entityRefreshBuffer.Add(
                        new BattleDebugEntityId((int)actor.ActorId));
                }
            }
            else
            {
                var facade = BattleDebugFacadeProvider.Current;
                if (facade == null || !facade.TryListEntities(out var ids) || ids == null)
                {
                    _totalEntityCount = 0;
                    _visibleEntities.Clear();
                    return;
                }

                var filterSession = string.IsNullOrWhiteSpace(filter)
                    ? null
                    : BattleDebugDiagnosticSessionResolver.Resolve(facade, EditorApplication.isPlaying).Session;
                _totalEntityCount = ids.Count;
                for (var i = 0; i < ids.Count; i++)
                {
                    var id = ids[i];
                    if (id.ActorId == _selectedActorId) selectedExists = true;
                    if (!global::AbilityKit.Game.Editor.BattleDebugEntityFilter.Matches(filterSession, id, filter)) continue;
                    _entityRefreshBuffer.Add(id);
                }
            }

            _entityRefreshBuffer.Sort((a, b) => a.ActorId.CompareTo(b.ActorId));
            if (!HasSameEntitySequence(_visibleEntities, _entityRefreshBuffer))
            {
                _visibleEntities.Clear();
                _visibleEntities.AddRange(_entityRefreshBuffer);
            }

            for (var i = 0; i < _visibleEntities.Count; i++)
            {
                if (_visibleEntities[i].ActorId != _selectedActorId) continue;
                selectedVisibleIndex = i;
                break;
            }

            if (_selectedActorId == 0)
            {
                _selectionStatus = null;
            }
            else if (!selectedExists)
            {
                _selectionStatus = _diagnosticSource.IsOffline
                    ? $"Actor #{_selectedActorId} 不在当前离线 Artifact 中。"
                    : $"Actor #{_selectedActorId} 已离开当前世界。";
            }
            else if (selectedVisibleIndex < 0)
            {
                _selectionStatus = $"Actor #{_selectedActorId} 已被当前过滤条件隐藏，详情选择保持不变。";
            }
            else
            {
                _selectionStatus = null;
            }
        }

        private static bool MatchesOfflineActor(in BattleDiagnosticActorSummary actor, string filter)
        {
            if (string.IsNullOrEmpty(filter)) return true;
            return actor.ActorId.ToString().IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   actor.ConfigId.ToString().IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   actor.Kind.ToString().IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   (!string.IsNullOrEmpty(actor.DisplayName) &&
                    actor.DisplayName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool HasSameEntitySequence(
            IReadOnlyList<BattleDebugEntityId> current,
            IReadOnlyList<BattleDebugEntityId> next)
        {
            if (current.Count != next.Count) return false;
            for (var i = 0; i < current.Count; i++)
            {
                if (current[i].ActorId != next[i].ActorId) return false;
            }

            return true;
        }

        private void SelectRelativeEntity(int direction)
        {
            if (_visibleEntities.Count == 0 || direction == 0) return;

            var currentIndex = -1;
            for (var i = 0; i < _visibleEntities.Count; i++)
            {
                if (_visibleEntities[i].ActorId == _selectedActorId)
                {
                    currentIndex = i;
                    break;
                }
            }

            var nextIndex = currentIndex < 0
                ? (direction > 0 ? 0 : _visibleEntities.Count - 1)
                : (currentIndex + (direction > 0 ? 1 : -1) + _visibleEntities.Count) % _visibleEntities.Count;
            SelectActor(_visibleEntities[nextIndex].ActorId);
        }

        private void ClearActorSelection()
        {
            _selectedActorId = 0;
            _jumpId = string.Empty;
            _selectionStatus = null;
            Repaint();
        }

        private void SelectActor(long actorId)
        {
            SelectActor(actorId, recordNavigation: true);
        }

        private void OpenTraceActorAttributes(BattleDiagnosticTraceNodeSummary node, long actorId)
        {
            if (!BattleDebugNavigation.TryCreateTraceAttributeRoute(
                    _diagnosticWorkspaceState.Scope, in node, actorId, out var origin, out var target))
                return;

            _diagnosticWorkspaceState.Select(origin);
            _diagnosticWorkspaceState.Select(target);
            ApplyDiagnosticSelection(target);
        }

        private void SelectActor(long actorId, bool recordNavigation)
        {
            _focusOfflineTrace = false;
            if (actorId <= 0 || actorId > int.MaxValue)
            {
                _selectionStatus = $"Actor ID {actorId} 超出有效范围。";
                Repaint();
                return;
            }

            if (recordNavigation && _diagnosticWorkspaceState.Scope.IsValid)
            {
                _diagnosticWorkspaceState.Select(new BattleDiagnosticSelection(
                    _diagnosticWorkspaceState.Scope,
                    BattleDiagnosticSelectionKind.Actor,
                    actorId,
                    _diagnosticWorkspaceState.FrameCursor.Frame));
            }

            _selectedActorId = (int)actorId;
            if (_navigationGroup != BattleDebugNavigationGroup.Actor)
                SwitchNavigationGroup(BattleDebugNavigationGroup.Actor);
            RefreshEntities();
            for (var i = 0; i < _visibleEntities.Count; i++)
            {
                if (_visibleEntities[i].ActorId != _selectedActorId) continue;
                _entityScroll.y = Mathf.Max(0f, i * 18f);
                break;
            }
            Repaint();
        }

        private void OpenReplay()
        {
            var replay = BattleReplayControlProvider.Current;
            if (!EditorApplication.isPlaying || replay == null)
            {
                _fileStatus = "加载录像需要处于播放模式且已有活动战斗会话，以复用完整世界启动配置。";
                _fileStatusType = MessageType.Warning;
                return;
            }

            var initialDirectory = string.IsNullOrEmpty(replay.ReplayPath)
                ? Application.dataPath
                : Path.GetDirectoryName(replay.ReplayPath);
            var path = EditorUtility.OpenFilePanel("加载战斗帧录像", initialDirectory, string.Empty);
            if (string.IsNullOrEmpty(path)) return;

            if (!replay.TryLoad(path, _renderReplayPresentation, out var error))
            {
                _fileStatus = $"录像加载失败：{error}";
                _fileStatusType = MessageType.Error;
                return;
            }

            ClearActorSelection();
            var replayMode = replay.RenderPresentation ? "表现渲染" : "纯逻辑";
            _fileStatus = $"已加载录像：{Path.GetFileName(path)}（{replayMode}）。回放已暂停在第 0 帧。";
            _fileStatusType = MessageType.Info;
            RefreshEntities();
            Repaint();
        }

        /// <summary>
        /// 导入成功后以新文档开始调查，即使两个文件记录的是同一战斗会话。
        /// </summary>
        internal void OpenEvidence(string json, string path)
        {
            if (_live) throw new InvalidOperationException("实时调试查看器不能加载离线证据。");
            _diagnosticSource.Open(json, path);
            ResetDiagnosticDocument();
            _diagnosticWorkspaceState.AttachSession(
                _diagnosticSource.Session.SessionInfo.Scope, _diagnosticSource.LatestCompleteFrame);
            RefreshEntities();
            if (_visibleEntities.Count > 0) _selectedActorId = _visibleEntities[0].ActorId;

            var landing = "未保留 Trace，已打开会话概览";
            if (_diagnosticSource.TryGetSuggestedTrace(out var suggested))
            {
                var node = suggested.Root;
                _diagnosticWorkspaceState.Select(BattleDebugNavigation.CreateTraceSelection(in node));
                OpenTrace(node.RootContextId, node.ContextId, recordNavigation: false);
                landing = $"已打开执行时间轴 · Trace #{node.RootContextId}";
            }
            else if (_diagnosticSource.HasEvents)
            {
                OpenEventsTarget(target => target.OpenForActor(0, allCategories: true));
                landing = "未保留 Trace，已打开诊断事件";
            }
            else
            {
                ActivateModule(BattleDebugNavigationGroup.Session, BattleDebugModuleIds.DiagnosticHealth);
            }

            _fileStatus = $"已打开离线包：{_diagnosticSource.DisplayName} · {landing}";
            _fileStatusType = MessageType.Info;
            Repaint();
        }

        private void ResetDiagnosticDocument()
        {
            _focusOfflineTrace = false;
            _diagnosticWorkspaceState.DetachSession();
            _diagnosticWorkspaceState.SetFilter(default);
            _panels.ClearSessionState();
            _selectedActorId = 0;
            _showSecondaryDiagnostics = false;
            _detailScroll = Vector2.zero;
            _secondaryDetailScroll = Vector2.zero;
        }

        private bool CanExportLiveSnapshot()
        {
            return !_diagnosticSource.IsOffline && TryResolveSnapshotCapture(out _);
        }

        private void ExportLiveArtifact()
        {
            if (!TryResolveSnapshotCapture(out var capture))
            {
                _fileStatus = "导出失败 [BattleDiagnostics.LiveSession]：当前实时会话没有可用的快照捕获服务。";
                _fileStatusType = MessageType.Warning;
                return;
            }

            var defaultName = $"battle-diagnostics-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json";
            var path = EditorUtility.SaveFilePanel("导出战斗诊断 Artifact", string.Empty, defaultName, "json");
            if (string.IsNullOrEmpty(path)) return;

            try
            {
                var snapshot = capture.CaptureSnapshot();
                var json = MobaBattleDiagnosticArtifactCodec.ExportSnapshotToString(snapshot);
                File.WriteAllText(path, json, new UTF8Encoding(false));
                _fileStatus = $"已导出实时诊断 Artifact：{Path.GetFileName(path)}";
                _fileStatusType = MessageType.Info;
            }
            catch (Exception ex)
            {
                _fileStatus = $"导出失败 [File.Write]：{ex.Message}";
                _fileStatusType = MessageType.Error;
            }
        }

        private void ExportLiveIssue()
        {
            if (!TryResolveSnapshotCapture(out var capture)) return;
            try
            {
                var directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../../local/Logs/moba-battle-issues"));
                Directory.CreateDirectory(directory);
                var path = EditorUtility.SaveFilePanel("导出本地战斗问题包", directory,
                    $"moba-issue-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json", "json");
                if (string.IsNullOrEmpty(path)) return;
                var json = MobaBattleIssueBundle.Write(capture.CaptureSnapshot(),
                    MobaBattleIssueBundle.ReadProjectFingerprint(Application.dataPath), Application.version);
                File.WriteAllText(path, json, new UTF8Encoding(false));
                _fileStatus = $"已导出本地问题包：{Path.GetFileName(path)}（仅诊断证据）";
                _fileStatusType = MessageType.Info;
            }
            catch (Exception error)
            {
                _fileStatus = $"导出问题包失败：{error.Message}";
                _fileStatusType = MessageType.Error;
            }
        }

        private static bool TryResolveSnapshotCapture(out IMobaBattleDiagnosticSnapshotCapture capture)
        {
            capture = null;
            if (!EditorApplication.isPlaying) return false;
            var facade = BattleDebugFacadeProvider.Current;
            if (facade == null || !facade.TryGetSession(out var logicSession)) return false;
            if (!logicSession.TryGetWorld(out var world) || world?.Services == null) return false;
            return world.Services.TryResolve(out capture) && capture != null;
        }

        internal void CloseEvidence()
        {
            if (!HasEvidence) return;
            _diagnosticSource.ReturnToLive();
            ResetDiagnosticDocument();
            _fileStatus = null;
            _fileStatusType = MessageType.None;
            _visibleEntities.Clear();
            _totalEntityCount = 0;
        }

        private void OpenEvents(long actorId)
        {
            OpenEventsTarget(target => target.OpenForActor(actorId));
        }

        private void OpenEvent(BattleDiagnosticEvent diagnosticEvent)
        {
            OpenEventsTarget(target => target.OpenEvent(
                in diagnosticEvent,
                _diagnosticWorkspaceState));
        }

        private void OpenRecentFailures()
        {
            OpenEventsTarget(target => target.OpenRecentFailures());
        }

        private void OpenTriggerFlow(BattleDiagnosticTraceNodeSummary node, bool sameRoot)
        {
            if (node.Scope != _diagnosticWorkspaceState.Scope || node.RootContextId <= 0 || node.ContextId <= 0) return;
            OpenEventsTarget(target => target.OpenTriggerFlow(in node, sameRoot), BattleDebugWidgetIds.EventsTriggerFlow);
        }

        private void OpenEventsTarget(Action<IBattleDebugEventsTarget> open, string widgetId = BattleDebugWidgetIds.EventsList)
        {
            _focusOfflineTrace = false;
            var panels = _panels.GetAll();
            if (panels == null) return;

            if (_navigationGroup != BattleDebugNavigationGroup.Investigation)
                SwitchNavigationGroup(BattleDebugNavigationGroup.Investigation);
            for (var i = 0; i < panels.Count; i++)
            {
                var panel = panels[i];
                if (!(panel is IBattleDebugPanelLayout layout) ||
                    layout.Workspace != BattleDebugWorkspace.Diagnostics)
                {
                    continue;
                }

                if (panel is IBattleDebugEventsTarget target)
                {
                    open(target);
                    _selectedDiagnosticsPanelIndex = CountDiagnosticsPanelsBefore(panels, i);
                    _primaryDiagnosticModuleId = BattleDebugModuleCatalog.GetStableId(panel);
                    RememberDiagnosticModule();
                    _primaryDiagnosticWidgetId = widgetId;
                    if (widgetId == BattleDebugWidgetIds.EventsTriggerFlow)
                    {
                        _secondaryDiagnosticModuleId = _primaryDiagnosticModuleId;
                        _secondaryDiagnosticWidgetId = BattleDebugWidgetIds.EventsDetails;
                        _showSecondaryDiagnostics = true;
                        _secondaryDetailScroll = Vector2.zero;
                    }
                    _activeWorkspacePresetId = string.Empty;
                    _detailScroll = Vector2.zero;
                    Repaint();
                    return;
                }
            }
        }

        private void OpenConfig(BattleDebugConfigReference reference)
        {
            var sourceSelection = _diagnosticWorkspaceState.Selection;
            _selectionInspector.SelectConfig(in reference, in sourceSelection);
            if (_navigationGroup == BattleDebugNavigationGroup.Actor)
                _showActorSelectionInspector = true;
            else
                _showSelectionInspector = true;
            _narrowInspectorTab = 1;

            if (!BattleDebugConfigSourceIndex.TryLocate(in reference, out var location, out var error))
            {
                _fileStatus = $"配置定位失败：{error}";
                _fileStatusType = MessageType.Warning;
                _host.ShowNotification(new GUIContent(_fileStatus));
                Repaint();
                return;
            }

            if (reference.Kind == BattleDebugConfigKind.SkillFlow &&
                TryOpenSkillFlowInspector(in reference, out var inspectorStatus))
            {
                _fileStatus = inspectorStatus;
                _fileStatusType = MessageType.Info;
                _host.ShowNotification(new GUIContent(_fileStatus));
                Repaint();
                return;
            }

            Selection.activeObject = location.Asset;
            EditorGUIUtility.PingObject(location.Asset);
            var opened = AssetDatabase.OpenAsset(location.Asset, location.LineNumber);
            _fileStatus = opened
                ? $"已定位 {reference}：{location.AssetPath}:{location.LineNumber}"
                : $"已选中 {reference} 的配置源，但外部编辑器未能打开：{location.AssetPath}:{location.LineNumber}";
            _fileStatusType = opened ? MessageType.Info : MessageType.Warning;
            _host.ShowNotification(new GUIContent(_fileStatus));
            Repaint();
        }

        private static bool TryOpenSkillFlowInspector(
            in BattleDebugConfigReference reference,
            out string status)
        {
            var flowId = reference.Id;
            var guids = AssetDatabase.FindAssets("t:SkillFlowSO");
            var resolutionError = string.Empty;
            for (var i = 0; i < guids.Length; i++)
            {
                var assetPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                var asset = AssetDatabase.LoadAssetAtPath<
                    AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.SkillFlowSO>(assetPath);
                if (asset == null) continue;

                if (!AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
                    .SkillFlowInspectorSelectionState.TrySelect(
                        asset,
                        flowId,
                        reference.PhaseId,
                        out _,
                        out var error))
                {
                    if (asset.dataList != null &&
                        Array.Exists(asset.dataList, flow => flow != null && flow.Id == flowId))
                    {
                        resolutionError = error;
                    }
                    continue;
                }

                Selection.activeObject = asset;
                EditorGUIUtility.PingObject(asset);
                status = string.IsNullOrEmpty(reference.PhaseId)
                    ? $"已在 {assetPath} 中选择技能流程 #{flowId}。"
                    : $"已在 {assetPath} 中选择技能流程 #{flowId} / {reference.PhaseId}。";
                return true;
            }

            status = string.IsNullOrEmpty(resolutionError)
                ? $"没有技能流程资源包含流程 #{flowId}。"
                : resolutionError;
            return false;
        }

        private static int CountDiagnosticsPanelsBefore(
            System.Collections.Generic.IReadOnlyList<IBattleDebugPanel> panels,
            int exclusiveIndex)
        {
            var count = 0;
            for (var i = 0; i < exclusiveIndex; i++)
            {
                if (panels[i] is IBattleDebugPanelLayout layout &&
                    layout.Workspace == BattleDebugWorkspace.Diagnostics)
                {
                    count++;
                }
            }

            return count;
        }

        private void OpenTrace(long rootContextId, long contextId)
        {
            OpenTrace(rootContextId, contextId, recordNavigation: true);
        }

        private void OpenTriggerTrace(BattleDiagnosticTraceNodeSummary node)
        {
            if (node.Scope != _diagnosticWorkspaceState.Scope) return;
            _diagnosticWorkspaceState.Select(BattleDebugNavigation.CreateTraceSelection(in node));
            OpenTrace(node.RootContextId, node.ContextId, recordNavigation: false, preferTree: true);
        }

        private void OpenTrace(long rootContextId, long contextId, bool recordNavigation, bool preferTree = false)
        {
            if (rootContextId <= 0) return;

            if (recordNavigation && _diagnosticWorkspaceState.Scope.IsValid)
            {
                var focusedContextId = contextId > 0 ? contextId : rootContextId;
                var kind = focusedContextId == rootContextId
                    ? BattleDiagnosticSelectionKind.TraceRoot
                    : BattleDiagnosticSelectionKind.TraceNode;
                _diagnosticWorkspaceState.Select(new BattleDiagnosticSelection(
                    _diagnosticWorkspaceState.Scope,
                    kind,
                    focusedContextId,
                    _diagnosticWorkspaceState.FrameCursor.Frame,
                    rootContextId));
            }

            var panels = _panels.GetAll();
            if (panels == null) return;

            var selectedId = _selectedActorId != 0
                ? new BattleDebugEntityId(_selectedActorId)
                : default;
            IUnitFacade selectedUnit = null;
            var facade = _diagnosticSource.IsOffline ? null : BattleDebugFacadeProvider.Current;
            if (facade != null && selectedId.IsValid)
            {
                facade.TryResolveUnit(selectedId, out selectedUnit);
            }

            var diagnosticResolution = _diagnosticSource.IsOffline
                ? new BattleDebugDiagnosticSessionResolution(
                    BattleDebugDiagnosticSessionResolutionPhase.Ready,
                    _diagnosticSource.Session,
                    null,
                    healthSnapshot: _diagnosticSource.HealthSnapshot)
                : BattleDebugDiagnosticSessionResolver.Resolve(facade, EditorApplication.isPlaying);
            var ctx = new BattleDebugContext(
                facade,
                selectedId,
                selectedUnit,
                Repaint,
                selectActor: SelectActor,
                openTrace: OpenTrace,
                openEvents: OpenEvents,
                openEvent: OpenEvent,
                openRecentFailures: OpenRecentFailures,
                openConfig: OpenConfig,
                seekReplayFrame: CanSeekReplayFrame() ? SeekReplayFrame : null,
                diagnosticSession: diagnosticResolution.Session,
                skillRuntimeService: diagnosticResolution.SkillRuntimeService,
                diagnosticResolution: diagnosticResolution,
                isOffline: _diagnosticSource.IsOffline,
                workspaceState: _diagnosticWorkspaceState,
                onHashMismatchChanged: _live ? TrackHashMismatchContext : null,
                openTraceActorAttributes: OpenTraceActorAttributes,
                refreshPanels: RefreshPanels,
                openObject: _diagnosticSource.IsOffline ? OpenOfflineObject : null,
                objectIndex: _diagnosticSource.ObjectIndex);
            var diagnosticsIndex = 0;
            for (var i = 0; i < panels.Count; i++)
            {
                var panel = panels[i];
                if (!(panel is IBattleDebugPanelLayout layout) ||
                    layout.Workspace != BattleDebugWorkspace.Diagnostics ||
                    !panel.IsVisible(in ctx))
                {
                    continue;
                }

                if (panel is IBattleDebugTraceTarget target)
                {
                    target.OpenTrace(rootContextId, contextId);
                    if (_navigationGroup != BattleDebugNavigationGroup.Investigation)
                        SwitchNavigationGroup(BattleDebugNavigationGroup.Investigation);
                    _selectedDiagnosticsPanelIndex = diagnosticsIndex;
                    _primaryDiagnosticModuleId = BattleDebugModuleCatalog.GetStableId(panel);
                    RememberDiagnosticModule();
                    _primaryDiagnosticWidgetId = preferTree ? BattleDebugWidgetIds.TraceTree : BattleDebugWidgetIds.TraceWaterfall;
                    _secondaryDiagnosticModuleId = _primaryDiagnosticModuleId;
                    _secondaryDiagnosticWidgetId = BattleDebugWidgetIds.TraceDetails;
                    _showSecondaryDiagnostics = true;
                    _activeWorkspacePresetId = string.Empty;
                    _detailScroll = Vector2.zero;
                    _secondaryDetailScroll = Vector2.zero;
                    Repaint();
                    return;
                }

                diagnosticsIndex++;
            }
        }

        private void SynchronizeDiagnosticWorkspace(
            in BattleDebugDiagnosticSessionResolution resolution,
            bool isOffline)
        {
            var session = resolution.Session;
            if (session == null || !session.SessionInfo.Scope.IsValid)
            {
                if (_diagnosticWorkspaceState.Scope.IsValid)
                {
                    _diagnosticWorkspaceState.DetachSession();
                }
                return;
            }

            var scope = session.SessionInfo.Scope;
            var latestFrame = resolution.HasHealthSnapshot
                ? resolution.HealthSnapshot.Value.LastSuccessfulStateFrame
                : isOffline
                    ? _diagnosticSource.LatestCompleteFrame
                    : BattleDiagnosticFrames.Invalid;
            if (_diagnosticWorkspaceState.Scope != scope)
            {
                _diagnosticWorkspaceState.AttachSession(scope, latestFrame);
                return;
            }

            _diagnosticWorkspaceState.AdvanceLive(latestFrame);
        }

        private void NavigateDiagnosticHistory(bool back)
        {
            var changed = back
                ? _diagnosticWorkspaceState.GoBack()
                : _diagnosticWorkspaceState.GoForward();
            if (!changed)
            {
                return;
            }

            ApplyDiagnosticSelection(_diagnosticWorkspaceState.Selection);
        }

        private void FocusOfflineTrace()
        {
            _focusOfflineTrace = _diagnosticSource.IsOffline;
            Repaint();
        }

        private void ApplyDiagnosticSelection(in BattleDiagnosticSelection selection)
        {
            switch (selection.Kind)
            {
                case BattleDiagnosticSelectionKind.ActorAttributeEvidence:
                    SelectActor(selection.Id, recordNavigation: false);
                    ActivateModule(BattleDebugNavigationGroup.Actor, BattleDebugModuleIds.ActorAttributes);
                    break;
                case BattleDiagnosticSelectionKind.Actor:
                    SelectActor(selection.Id, recordNavigation: false);
                    break;
                case BattleDiagnosticSelectionKind.Event:
                    _focusOfflineTrace = false;
                    SelectDiagnosticsPanel<BattleDebugDiagnosticEventsPanel>();
                    break;
                case BattleDiagnosticSelectionKind.RuntimeObject:
                    ActivateModule(BattleDebugNavigationGroup.Runtime, BattleDebugModuleIds.RuntimeObjects);
                    break;
                case BattleDiagnosticSelectionKind.TraceRoot:
                case BattleDiagnosticSelectionKind.TraceNode:
                    var rootContextId = selection.RelatedId > 0
                        ? selection.RelatedId
                        : selection.Id;
                    OpenTrace(rootContextId, selection.Id, recordNavigation: false);
                    break;
            }

            Repaint();
        }

        private void OpenOfflineObject(BattleDiagnosticSelection selection)
        {
            if (!selection.BelongsTo(_diagnosticWorkspaceState.Scope) || !_diagnosticSource.IsOffline) return;
            _diagnosticWorkspaceState.Select(selection);
            ApplyDiagnosticSelection(in selection);
        }

        private void SelectDiagnosticsPanel<TPanel>() where TPanel : class, IBattleDebugPanel
        {
            var panels = _panels.GetAll();
            if (panels == null)
            {
                return;
            }

            for (var i = 0; i < panels.Count; i++)
            {
                if (!(panels[i] is TPanel))
                {
                    continue;
                }

                if (_navigationGroup != BattleDebugNavigationGroup.Investigation)
                    SwitchNavigationGroup(BattleDebugNavigationGroup.Investigation);
                _selectedDiagnosticsPanelIndex = CountDiagnosticsPanelsBefore(panels, i);
                _primaryDiagnosticModuleId = BattleDebugModuleCatalog.GetStableId(panels[i]);
                RememberDiagnosticModule();
                _primaryDiagnosticWidgetId = panels[i] is BattleDebugDiagnosticEventsPanel
                    ? BattleDebugWidgetIds.EventsList
                    : panels[i] is BattleDebugDiagnosticTracePanel
                        ? BattleDebugWidgetIds.TraceTree
                        : string.Empty;
                _activeWorkspacePresetId = string.Empty;
                _detailScroll = Vector2.zero;
                return;
            }
        }
    }
}
