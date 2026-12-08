#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.HFSM.Visualization;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace AbilityKit.HFSM.Editor.RuntimeMonitor
{
    public partial class RuntimeMonitorWindow
    {
        private readonly Dictionary<string, RuntimeScopeView> _scopeViews = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StateNodeInfo> _statesByPath = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<StateNodeInfo>> _children = new(StringComparer.Ordinal);
        private readonly List<StateNodeInfo> _previousStates = new();
        private readonly List<TransitionInfo> _previousEdges = new();
        private RuntimeLayoutStore _layoutStore;
        private string _layoutGraphKey;
        private long _layoutDefinitionHash;
        private HfsmGraphLayoutAsset _sharedLayout;
        private RuntimeScopeLayout _scopeLayout;
        private string _scope = string.Empty;
        private bool _chooseInitialScope = true;
        private Toolbar _breadcrumbs;
        private ToolbarButton _activeLayerButton;
        private ToolbarButton _saveLayoutButton;
        private ToolbarToggle _allTransitionsToggle;
        private Label _layerSummary;
        private string _dragPath;
        private RuntimeScopeLayout.EdgeKey? _dragEdge;
        private Vector2 _dragOffset;
        private int _dragButton = -1;
        private bool _didDrag;
        private int _graphControl;
        private bool _showEdgeLabels;
        private bool _showAllTransitions;
        private bool _editRoutes;
        private static readonly Color CanvasColor = new(0.125f, 0.145f, 0.17f);
        private static readonly Color ActiveColor = new(0.4f, 0.86f, 0.56f);
        private static readonly Color FocusColor = new(0.53f, 0.8f, 1f);

        private VisualElement CreateScopeToolbar()
        {
            var header = new VisualElement { style = { flexShrink = 0 } };
            _breadcrumbs = new Toolbar { style = { overflow = Overflow.Hidden } };
            header.Add(_breadcrumbs);
            var controls = new Toolbar();
            _activeLayerButton = new ToolbarButton(ShowActiveLayer) { text = "活动层", tooltip = "进入当前活动叶状态所在层，并将该状态居中" };
            controls.Add(_activeLayerButton);
            controls.Add(new ToolbarButton(() => { ViewForScope().NeedsFit = true; RepaintViews(); }) { text = "适配", tooltip = "适配本层节点、连线端点和手动折点" });
            controls.Add(new ToolbarButton(ResetLayerLayout) { text = "重排本层", tooltip = "恢复本层正式布局（若无则自动布局）；点击「保存布局」才清除本地覆盖" });
            _saveLayoutButton = new ToolbarButton(SaveLayerLayout) { text = "保存布局", tooltip = "将本层节点位置和连线折点保存到本地，不修改图资产" };
            _saveLayoutButton.SetEnabled(false);
            controls.Add(_saveLayoutButton);
            _allTransitionsToggle = new ToolbarToggle
            {
                text = "全部转移", value = _showAllTransitions,
                tooltip = "开启：看本层全部转移。关闭：看所选状态的入边、出边，或跟随活动状态看出边（含任意状态转移）。"
            };
            _allTransitionsToggle.RegisterValueChangedCallback(change =>
            {
                _showAllTransitions = change.newValue;
                UpdateScopeHeader(false);
                RepaintViews();
            });
            controls.Add(_allTransitionsToggle);
            var routes = new ToolbarToggle
            {
                text = "调线", value = _editRoutes,
                tooltip = "拖动可见连线的折点；右键单个折点恢复自动连线。确认后点击「保存布局」。"
            };
            routes.RegisterValueChangedCallback(change => { _editRoutes = change.newValue; RepaintViews(); });
            controls.Add(routes);
            var labels = new ToolbarToggle { text = "边标签", tooltip = "显示配置的转移描述；高亮只表示快照标出的候选，并非已通过条件。" };
            labels.RegisterValueChangedCallback(change => { _showEdgeLabels = change.newValue; RepaintViews(); });
            controls.Add(labels);
            header.Add(controls);
            _layerSummary = new Label { style = { marginLeft = 5, overflow = Overflow.Hidden, textOverflow = TextOverflow.Ellipsis } };
            header.Add(_layerSummary);
            return header;
        }

        private void UpdateLayout()
        {
            var snapshot = _currentSnapshot;
            var topologyChanged = !RuntimeScopeLayout.IsSameTopology(_previousStates, _previousEdges, snapshot);
            if (snapshot != null && snapshot.states.Count > 0 &&
                (topologyChanged || _layoutGraphKey == null || _layoutDefinitionHash != snapshot.definitionHash))
            {
                var key = RuntimeLayoutStore.GraphKey(snapshot);
                if (_layoutGraphKey != null && _layoutGraphKey != key)
                {
                    ResetScopeViews();
                    topologyChanged = true;
                }
                _layoutGraphKey = key;
                _layoutDefinitionHash = snapshot.definitionHash;
                _sharedLayout = HfsmGraphLayoutAsset.Find(snapshot.definitionHash);
            }
            _statesByPath.Clear();
            _children.Clear();
            if (snapshot != null)
            {
                foreach (var state in snapshot.states)
                {
                    if (string.IsNullOrEmpty(state.path) || !_statesByPath.TryAdd(state.path, state)) continue;
                    var parent = state.parentPath ?? string.Empty;
                    if (!_children.TryGetValue(parent, out var siblings)) _children[parent] = siblings = new List<StateNodeInfo>();
                    siblings.Add(state);
                }
            }

            if (topologyChanged)
            {
                _scopeLayout = null;
                _previousStates.Clear();
                _previousEdges.Clear();
                if (snapshot != null)
                {
                    _previousStates.AddRange(snapshot.states);
                    _previousEdges.AddRange(snapshot.transitions);
                }
                if (_scope.Length != 0 && !_children.ContainsKey(_scope)) _scope = string.Empty;
                foreach (var path in _scopeViews.Keys.ToArray())
                {
                    if (path.Length != 0 && !_children.ContainsKey(path)) _scopeViews.Remove(path);
                    else
                    {
                        var view = _scopeViews[path];
                        foreach (var pin in view.Pins.Keys.ToArray())
                            if (!IsInLayer(pin)) view.Pins.Remove(pin);
                        if (view.FocusedPath != null && !IsInLayer(view.FocusedPath)) view.FocusedPath = null;

                        bool IsInLayer(string nodePath) => _statesByPath.TryGetValue(nodePath, out var node) &&
                            (node.parentPath ?? string.Empty) == path;
                    }
                }
            }
            if (_chooseInitialScope && _children.TryGetValue(string.Empty, out var roots) && roots.Count > 0)
            {
                _chooseInitialScope = false;
                if (snapshot.definitionHash != 0 && roots.Count == 1 && roots[0].isStateMachine && _children.ContainsKey(roots[0].path))
                    _scope = roots[0].path;
                topologyChanged = true;
            }
            UpdateScopeHeader(topologyChanged);
        }

        private void ResetScopeViews()
        {
            _scope = string.Empty;
            _layoutGraphKey = null;
            _layoutDefinitionHash = 0;
            _sharedLayout = null;
            _chooseInitialScope = true;
            _scopeLayout = null;
            _scopeViews.Clear();
            _previousStates.Clear();
            _previousEdges.Clear();
            _dragButton = -1;
            _dragPath = null;
            _dragEdge = null;
        }

        private RuntimeScopeView ViewForScope()
        {
            if (!_scopeViews.TryGetValue(_scope, out var view)) _scopeViews[_scope] = view = new RuntimeScopeView();
            return view;
        }

        private RuntimeLayoutStore LayoutStore() => _layoutStore ??=
            new RuntimeLayoutStore(Path.Combine(Path.GetDirectoryName(Application.dataPath), RuntimeLayoutStore.ProjectDirectory));

        private void SaveLayerLayout()
        {
            if (_layoutGraphKey == null || _currentSnapshot == null) return;
            var view = ViewForScope();
            if (!view.LayoutDirty) return;
            LayoutStore().SaveDraft(_layoutGraphKey, _scope, view);
            UpdateScopeHeader(false);
            RepaintViews();
        }

        private void ResetLayerLayout()
        {
            if (_layoutGraphKey == null || _currentSnapshot == null) return;
            EnsureScopeLayout();
            var view = ViewForScope();
            if (view.HasCustomLayout)
            {
                view.Pins.Clear();
                view.Bends.Clear();
                view.LayoutDirty = true;
            }
            view.NeedsFit = true;
            UpdateScopeHeader(false);
            RepaintViews();
        }

        private void OpenScope(string path)
        {
            if (path == _scope || (path.Length != 0 && !_children.ContainsKey(path))) return;
            _scope = path;
            _scopeLayout = null;
            UpdateScopeHeader(true);
            RepaintViews();
        }

        private void UpdateScopeHeader(bool navigationChanged)
        {
            if (_layerSummary == null) return;
            _children.TryGetValue(_scope, out var states);
            var active = states?.FirstOrDefault(state => state.isActive);
            int machines = states?.Count(state => state.isStateMachine) ?? 0;
            string label = $"本层 {states?.Count ?? 0} 个节点 · {machines} 个子机";
            _saveLayoutButton.SetEnabled(_layoutGraphKey != null && _scopeLayout != null && ViewForScope().LayoutDirty);
            var pending = states?.FirstOrDefault(state => state.isEntering);
            if (!string.IsNullOrEmpty(active?.path)) label += $" · 当前：{active.Value.name}";
            if (!string.IsNullOrEmpty(pending?.path)) label += $" · 待进入：{pending.Value.name}";
            if (_scopeLayout != null)
            {
                var view = ViewForScope();
                var focus = view.FocusedPath;
                if (view.LayoutSaveFailed) label += " · 布局保存失败，修改未保存";
                else if (view.LayoutDirty) label += " · 布局未保存";
                else if (view.HasCustomLayout) label += " · 本地布局";
                else if (view.HasPublishedLayout) label += " · 正式布局";
                string mode;
                if (_showAllTransitions) mode = "全部";
                else if (focus != null && _statesByPath.TryGetValue(focus, out var focusedNode)) mode = $"聚焦：{focusedNode.name}";
                else mode = string.IsNullOrEmpty(active?.path) ? "无活动状态，可点选" : "活动出边";
                int visible = _scopeLayout.VisibleEdges(focus, _statesByPath, _showAllTransitions).Count();
                label += $" · {mode} · {visible}/{_scopeLayout.Edges.Count} 条转移";
            }
            if (_layerSummary.text != label)
            {
                _layerSummary.text = label;
                _layerSummary.tooltip = label + "\n拖动节点或折点后点击「保存布局」才写入本地 · 单击节点聚焦 · 双击进入子机";
            }
            _activeLayerButton.SetEnabled(_currentSnapshot?.activeStatePaths.Count > 0);

            if (!navigationChanged) return;
            _breadcrumbs.Clear();
            AddCrumb(string.Empty, "根");
            var chain = new Stack<StateNodeInfo>();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            for (string path = _scope; _statesByPath.TryGetValue(path, out var state) && visited.Add(path); path = state.parentPath ?? string.Empty)
                chain.Push(state);
            foreach (var state in chain)
            {
                _breadcrumbs.Add(new Label("›"));
                AddCrumb(state.path, state.name);
            }

            void AddCrumb(string path, string title)
            {
                var button = new ToolbarButton(() => OpenScope(path)) { text = title, tooltip = path };
                button.SetEnabled(path != _scope);
                _breadcrumbs.Add(button);
            }
        }

        private void ShowActiveLayer()
        {
            if (_currentSnapshot == null) return;
            for (int index = _currentSnapshot.activeStatePaths.Count - 1; index >= 0; index--)
            {
                var path = _currentSnapshot.activeStatePaths[index];
                if (!_statesByPath.TryGetValue(path, out var state)) continue;
                OpenScope(state.parentPath ?? string.Empty);
                var view = ViewForScope();
                FocusState(view, null);
                var layout = EnsureScopeLayout();
                if (layout.Nodes.ContainsKey(path))
                {
                    view.Zoom = Mathf.Max(0.82f, view.Zoom);
                    view.CenterOn(view.NodeRect(layout, path).center, _graphCanvas.contentRect.size);
                    view.NeedsFit = false;
                    RepaintViews();
                }
                return;
            }
        }

        private void FocusState(RuntimeScopeView view, string path)
        {
            if (view.FocusedPath == path && !_showAllTransitions) return;
            view.FocusedPath = path;
            _showAllTransitions = false;
            _allTransitionsToggle?.SetValueWithoutNotify(false);
            UpdateScopeHeader(false);
            _graphCanvas.MarkDirtyRepaint();
        }

        private RuntimeScopeLayout EnsureScopeLayout()
        {
            if (_scopeLayout == null)
            {
                _scopeLayout = RuntimeScopeLayout.Build(_currentSnapshot, _scope, _layoutMode);
                var view = ViewForScope();
                view.BasePins.Clear();
                view.BaseBends.Clear();
                _sharedLayout?.Read(_scope, _scopeLayout, view);
                if (!view.LayoutLoaded && _layoutGraphKey != null)
                {
                    LayoutStore().Load(_layoutGraphKey, _scope, _scopeLayout, view);
                    view.LayoutLoaded = true;
                }
                else if (view.Bends.Count > 0)
                {
                    var keys = _scopeLayout.Edges.Select(edge => edge.Key).ToHashSet();
                    foreach (var key in view.Bends.Keys.ToArray())
                        if (!keys.Contains(key)) view.Bends.Remove(key);
                }
                UpdateScopeHeader(false);
            }
            return _scopeLayout;
        }

        private void DrawGraphView()
        {
            if (!_showGraphView) return;
            if (_currentSnapshot == null || _currentSnapshot.states.Count == 0)
            {
                EditorGUILayout.HelpBox("请在播放模式选择已注册、具有可用快照的 FSM。", MessageType.Info);
                return;
            }

            var size = _graphCanvas.contentRect.size;
            if (float.IsNaN(size.x) || float.IsNaN(size.y) || size.x <= 1f || size.y <= 1f) return;
            var bounds = new Rect(Vector2.zero, size);
            var layout = EnsureScopeLayout();
            var view = ViewForScope();
            if (view.NeedsFit && size.x > 80f && size.y > 80f) view.Fit(view.Bounds(layout), size);

            GUI.BeginGroup(bounds);
            try
            {
                Rect map = bounds.width >= 480 && bounds.height >= 280 && layout.Paths.Count > 0
                    ? new Rect(bounds.width - 159, bounds.height - 104, 149, 94) : Rect.zero;
                if (map.width > 0 && _dragButton < 0) HandleMapInput(map, bounds, layout, view);
                HandleCanvasInput(bounds, layout, view);
                if (Event.current.type != EventType.Repaint) return;
                DrawCanvasGrid(bounds, view);
                if (layout.Paths.Count == 0)
                {
                    GUI.Label(new Rect(12, 10, size.x - 24, 25), "本层暂无状态。可通过面包屑或状态树切换。", EditorStyles.miniLabel);
                    return;
                }
                var visibleEdges = layout.VisibleEdges(view.FocusedPath, _statesByPath, _showAllTransitions).ToList();
                DrawScopeEdges(layout, view, visibleEdges);
                if (layout.Any.HasValue && visibleEdges.Any(edge => edge.SourceKind == RuntimeScopeLayout.Endpoint.Any))
                    DrawEndpoint(view.ToScreen(layout.Any.Value), "任意状态", view.Zoom);
                if (layout.Exit.HasValue && visibleEdges.Any(edge => edge.TargetKind == RuntimeScopeLayout.Endpoint.Exit))
                    DrawEndpoint(view.ToScreen(layout.Exit.Value), "退出本机", view.Zoom);
                foreach (var path in layout.Paths)
                {
                    var rect = view.ToScreen(view.NodeRect(layout, path));
                    if (bounds.Overlaps(rect)) DrawScopeNode(rect, _statesByPath[path], view.Zoom, !_showAllTransitions && view.FocusedPath == path);
                }
                if (_editRoutes) DrawRouteHandles(layout, view, visibleEdges);
                GUI.Label(new Rect(7, size.y - 21, 76, 18), $"{view.Zoom:P0}", EditorStyles.miniLabel);
                if (map.width > 0) DrawMiniMap(map, bounds, layout, view);
            }
            finally { GUI.EndGroup(); }
        }

        private void HandleCanvasInput(Rect bounds, RuntimeScopeLayout layout, RuntimeScopeView view)
        {
            var input = Event.current;
            if (_dragButton < 0 && GUIUtility.hotControl == _graphControl) GUIUtility.hotControl = 0;
            _graphControl = GUIUtility.GetControlID(FocusType.Passive);
            var point = input.mousePosition;
            var type = input.GetTypeForControl(_graphControl);
            if (type == EventType.ScrollWheel && bounds.Contains(point) && _dragButton < 0)
            {
                view.ZoomAt(point, Mathf.Pow(1.12f, -input.delta.y));
                input.Use();
                _graphCanvas.MarkDirtyRepaint();
            }
            else if (type == EventType.MouseDown && bounds.Contains(point) && (input.button == 0 || input.button == 2 || (_editRoutes && input.button == 1)))
            {
                _dragPath = null;
                _dragEdge = _editRoutes && input.button != 2 ? FindRouteHandle(layout, view, point, input.button == 1) : null;
                if (input.button == 1)
                {
                    if (_dragEdge.HasValue && view.Bends.Remove(_dragEdge.Value))
                    {
                        view.LayoutDirty = true;
                        UpdateScopeHeader(false);
                        RepaintViews();
                        input.Use();
                    }
                    _dragEdge = null;
                    return;
                }
                if (_dragEdge.HasValue)
                    _dragOffset = view.ToCanvas(point) - view.ToCanvas(ScopeCanvasGeometry.RouteHandle(layout, view, _dragEdge.Value));
                else if (input.button == 0)
                {
                    var canvasPoint = view.ToCanvas(point);
                    for (int index = layout.Paths.Count - 1; index >= 0; index--)
                    {
                        var path = layout.Paths[index];
                        var rect = view.NodeRect(layout, path);
                        if (!rect.Contains(canvasPoint)) continue;
                        if (input.clickCount == 2 && _children.TryGetValue(path, out var children))
                        {
                            OpenScope(ChildScope(path, children));
                            input.Use();
                            return;
                        }
                        _dragPath = path;
                        _dragOffset = canvasPoint - rect.position;
                        break;
                    }
                }
                if (_dragPath == null && !_dragEdge.HasValue) _dragOffset = point - view.Offset;
                _dragButton = input.button;
                _didDrag = false;
                GUIUtility.hotControl = _graphControl;
                input.Use();
            }
            else if (type == EventType.MouseDrag && GUIUtility.hotControl == _graphControl && input.button == _dragButton)
            {
                _didDrag = true;
                if (_dragEdge.HasValue)
                {
                    var key = _dragEdge.Value;
                    var bend = view.ToCanvas(point) - _dragOffset;
                    if (layout.Edges.Any(edge => edge.Key.Equals(key)) && bend != view.ToCanvas(ScopeCanvasGeometry.RouteHandle(layout, view, key)))
                    {
                        view.Bends[key] = bend;
                        view.LayoutDirty = true;
                    }
                }
                else if (_dragPath == null) view.Offset = point - _dragOffset;
                else if (layout.Nodes.ContainsKey(_dragPath))
                {
                    var position = view.ToCanvas(point) - _dragOffset;
                    if (position != view.NodeRect(layout, _dragPath).position)
                    {
                        view.Pins[_dragPath] = position;
                        view.LayoutDirty = true;
                    }
                }
                _graphCanvas.MarkDirtyRepaint();
                input.Use();
            }
            else if (type == EventType.MouseUp && GUIUtility.hotControl == _graphControl && input.button == _dragButton)
            {
                if (_didDrag && (_dragEdge.HasValue || _dragPath != null)) UpdateScopeHeader(false);
                else if (!_dragEdge.HasValue && input.button == 0 && !_didDrag && bounds.Contains(point) && (_dragPath == null || layout.Nodes.ContainsKey(_dragPath)))
                    FocusState(view, _dragPath);
                GUIUtility.hotControl = 0;
                _dragButton = -1;
                _dragPath = null;
                _dragEdge = null;
                input.Use();
            }
        }

        private string ChildScope(string path, List<StateNodeInfo> children) =>
            RuntimeScopeLayout.ResolveChildScope(_currentSnapshot != null && _currentSnapshot.definitionHash != 0, path, children);

        private void HandleMapInput(Rect map, Rect viewport, RuntimeScopeLayout layout, RuntimeScopeView view)
        {
            var input = Event.current;
            if (input.type != EventType.MouseDown || input.button != 0 || !map.Contains(input.mousePosition)) return;
            var transform = MapTransform(map, view.Bounds(layout));
            view.CenterOn((input.mousePosition - transform.Offset) / transform.Scale, viewport.size);
            input.Use();
            _graphCanvas.MarkDirtyRepaint();
        }

        private void DrawMiniMap(Rect map, Rect viewport, RuntimeScopeLayout layout, RuntimeScopeView view)
        {
            var transform = MapTransform(map, view.Bounds(layout));
            EditorGUI.DrawRect(map, new Color(0.085f, 0.10f, 0.125f, 0.96f));
            foreach (var path in layout.Paths)
            {
                var node = view.NodeRect(layout, path);
                var mini = new Rect(node.position * transform.Scale + transform.Offset, node.size * transform.Scale);
                EditorGUI.DrawRect(mini, _statesByPath[path].isActive ? ActiveColor : new Color(0.36f, 0.48f, 0.62f));
            }
            var visible = view.VisibleBounds(viewport.size);
            var overlay = new Rect(visible.position * transform.Scale + transform.Offset, visible.size * transform.Scale);
            var clipped = Rect.MinMaxRect(Mathf.Max(map.xMin, overlay.xMin), Mathf.Max(map.yMin, overlay.yMin),
                Mathf.Min(map.xMax, overlay.xMax), Mathf.Min(map.yMax, overlay.yMax));
            if (clipped.width <= 0 || clipped.height <= 0) return;
            var outline = new Color(0.68f, 0.79f, 0.91f, 0.9f);
            EditorGUI.DrawRect(new Rect(clipped.x, clipped.y, clipped.width, 1), outline);
            EditorGUI.DrawRect(new Rect(clipped.x, clipped.yMax - 1, clipped.width, 1), outline);
            EditorGUI.DrawRect(new Rect(clipped.x, clipped.y, 1, clipped.height), outline);
            EditorGUI.DrawRect(new Rect(clipped.xMax - 1, clipped.y, 1, clipped.height), outline);
        }

        private static (float Scale, Vector2 Offset) MapTransform(Rect map, Rect content)
        {
            float scale = Mathf.Min((map.width - 12) / content.width, (map.height - 12) / content.height);
            return (scale, map.center - content.center * scale);
        }

        private static void DrawCanvasGrid(Rect bounds, RuntimeScopeView view)
        {
            EditorGUI.DrawRect(bounds, CanvasColor);
            float step = 32f * view.Zoom;
            while (step < 17f) step *= 2f;
            Color line = new(0.19f, 0.215f, 0.245f);
            for (float column = Mathf.Repeat(view.Offset.x, step); column < bounds.width; column += step)
                EditorGUI.DrawRect(new Rect(column, 0, 1, bounds.height), line);
            for (float row = Mathf.Repeat(view.Offset.y, step); row < bounds.height; row += step)
                EditorGUI.DrawRect(new Rect(0, row, bounds.width, 1), line);
        }

        private void DrawScopeNode(Rect rect, StateNodeInfo state, float zoom, bool focused)
        {
            Color accent = state.isExiting ? new Color(1f, 0.61f, 0.33f) : state.isEntering ? new Color(1f, 0.84f, 0.37f) :
                state.isActive ? ActiveColor : state.isStateMachine ? new Color(0.52f, 0.72f, 0.92f) : new Color(0.45f, 0.53f, 0.64f);
            EditorGUI.DrawRect(rect, state.isStateMachine ? new Color(0.19f, 0.27f, 0.36f) : new Color(0.21f, 0.24f, 0.29f));
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, Mathf.Min(rect.width, 3f), rect.height), accent);
            if (focused) EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, Mathf.Min(rect.height, 2f)), FocusColor);
            if (zoom < 0.35f) return;

            string status = state.isExiting ? "待退出" : state.isEntering ? "待进入" : state.isActive ? $"运行 {state.activeDuration:F1}s" : "";
            var title = new GUIStyle(EditorStyles.boldLabel) { clipping = TextClipping.Clip, normal = { textColor = Color.white } };
            title.fontSize = Mathf.Clamp(Mathf.RoundToInt(13 * zoom), 8, 21);
            var inside = new Rect(rect.x + 8 * zoom, rect.y + 4 * zoom, rect.width - 13 * zoom, 23 * zoom);
            GUI.Label(inside, new GUIContent(state.name, $"{state.path}\n{status}"), title);
            if (zoom < 0.57f) return;

            string details = status;
            if (_children.TryGetValue(state.path, out var children))
            {
                if (_children.TryGetValue(ChildScope(state.path, children), out var actualChildren)) children = actualChildren;
                var active = children.FirstOrDefault(child => child.isActive);
                details = $"子机 › {children.Count} 状态";
                if (!string.IsNullOrEmpty(active.path)) details += $" · {active.name}";
                if (!string.IsNullOrEmpty(status)) details += $" · {status}";
            }
            else if (string.IsNullOrEmpty(details)) details = state.isStateMachine ? "子机 · 无子状态快照" : "状态";
            var caption = new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip, normal = { textColor = accent } };
            caption.fontSize = Mathf.Clamp(Mathf.RoundToInt(11 * zoom), 8, 17);
            inside.y = rect.y + 29 * zoom;
            inside.height = 24 * zoom;
            GUI.Label(inside, new GUIContent(details, details), caption);
        }

        private static void DrawEndpoint(Rect rect, string title, float zoom)
        {
            EditorGUI.DrawRect(rect, new Color(0.28f, 0.26f, 0.22f));
            if (zoom >= 0.45f) GUI.Label(rect, title, EditorStyles.centeredGreyMiniLabel);
        }

        private RuntimeScopeLayout.EdgeKey? FindRouteHandle(RuntimeScopeLayout layout, RuntimeScopeView view, Vector2 point, bool customOnly)
        {
            RuntimeScopeLayout.EdgeKey? nearest = null;
            float minimum = 9f * 9f;
            foreach (var key in layout.VisibleEdges(view.FocusedPath, _statesByPath, _showAllTransitions).Select(edge => edge.Key).Distinct())
            {
                if (customOnly && !view.Bends.ContainsKey(key)) continue;
                float distance = (ScopeCanvasGeometry.RouteHandle(layout, view, key) - point).sqrMagnitude;
                if (distance >= minimum) continue;
                minimum = distance;
                nearest = key;
            }
            return nearest;
        }

        private static void DrawRouteHandles(RuntimeScopeLayout layout, RuntimeScopeView view, IReadOnlyList<RuntimeScopeLayout.Edge> edges)
        {
            foreach (var key in edges.Select(edge => edge.Key).Distinct())
            {
                var point = ScopeCanvasGeometry.RouteHandle(layout, view, key);
                EditorGUI.DrawRect(new Rect(point - Vector2.one * 4f, Vector2.one * 8f), CanvasColor);
                EditorGUI.DrawRect(new Rect(point - Vector2.one * 3f, Vector2.one * 6f), view.Bends.ContainsKey(key) ? FocusColor : Color.gray);
            }
        }

        private void DrawScopeEdges(RuntimeScopeLayout layout, RuntimeScopeView view, IReadOnlyList<RuntimeScopeLayout.Edge> edges)
        {
            var completed = _currentSnapshot.history.LastOrDefault(record => record.machineId == _scope && !string.IsNullOrEmpty(record.transitionId));
            foreach (var group in edges.GroupBy(edge => edge.Key))
            {
                var key = group.Key;
                int count = 0;
                bool candidate = false;
                string label = string.Empty;
                foreach (var edge in group)
                {
                    var transition = _currentSnapshot.transitions[edge.Index];
                    candidate |= transition.canTransition;
                    if (count++ == 0) label = (transition.forceInstantly ? "[强制] " : "") + (transition.conditionDescription ?? "");
                }
                bool last = key.Id.Length != 0 && key.Id == completed.transitionId;
                Color color = last ? new Color(1f, 0.73f, 0.33f) : candidate ? ActiveColor : new Color(0.46f, 0.54f, 0.64f, 0.74f);
                var mid = ScopeCanvasGeometry.DrawEdge(layout, view, key, color, last ? 3f : candidate ? 2f : 1.25f);

                if (view.Zoom < 0.64f || (!_showEdgeLabels && count <= 1)) continue;
                string summary = _showEdgeLabels ? (string.IsNullOrEmpty(key.Id) ? label : $"{key.Id} · {label}") + (count > 1 ? $" +{count - 1}" : string.Empty) : $"×{count}";
                if (!string.IsNullOrEmpty(summary))
                {
                    var content = new GUIContent(summary);
                    var style = EditorStyles.centeredGreyMiniLabel;
                    float labelWidth = Mathf.Min(160, style.CalcSize(content).x + 8);
                    var labelRect = new Rect(mid.x - labelWidth / 2, mid.y - 15, labelWidth, 15);
                    EditorGUI.DrawRect(labelRect, CanvasColor);
                    GUI.Label(labelRect, content, style);
                }
            }
        }
    }
}
#endif
