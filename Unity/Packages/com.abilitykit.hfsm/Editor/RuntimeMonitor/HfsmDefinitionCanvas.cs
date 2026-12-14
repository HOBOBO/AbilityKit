using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.HFSM.Visualization;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.HFSM.Editor.RuntimeMonitor
{
    /// <summary>
    /// 供定义编辑器托管的分层画布。编辑器管理源模型和选中项，画布只保存显示坐标。
    /// </summary>
    public sealed class HfsmDefinitionCanvas
    {
        private enum CardKind { State, Machine, Any, Exit }

        private readonly Dictionary<string, RuntimeScopeView> _views = new(StringComparer.Ordinal);
        private string _scope;
        private RuntimeScopeLayout _layout;
        private RuntimeScopeView _view;
        private string _dragNode;
        private RuntimeScopeLayout.EdgeKey? _dragEdge;
        private Vector2 _dragOffset;
        private int _dragButton = -1;
        private GUIStyle _cardTitle;
        private GUIStyle _cardDetail;

        /// <summary>
        /// 适配当前层的节点和折点，不改变布局坐标。
        /// </summary>
        public void Fit()
        {
            if (_view != null) _view.NeedsFit = true;
        }

        /// <summary>
        /// 将当前层布局保存为正式资源；调用方提供已保存定义的身份和资源路径。
        /// </summary>
        public void SaveLayout(string assetPath, string definitionId, long definitionHash)
        {
            if (_view == null || definitionHash == 0) return;
            var asset = AssetDatabase.LoadAssetAtPath<HfsmGraphLayoutAsset>(assetPath);
            if (asset == null && AssetDatabase.LoadMainAssetAtPath(assetPath) != null)
                throw new InvalidOperationException($"布局路径已被其他资产占用：{assetPath}");
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<HfsmGraphLayoutAsset>();
                asset.Write(definitionId, definitionHash, _scope, _layout, _view);
                AssetDatabase.CreateAsset(asset, assetPath);
            }
            else
            {
                Undo.RecordObject(asset, "保存 HFSM 正式布局");
                asset.Write(definitionId, definitionHash, _scope, _layout, _view);
            }
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
        }

        /// <summary>
        /// 绘制一个定义子机，通过当前草稿的索引将选择返回给源编辑器。
        /// </summary>
        public void Draw(Rect bounds, FsmSnapshot snapshot, string scope, HfsmGraphLayoutAsset asset, string selectedState,
            int selectedTransition, bool focus, Action<string> selectState, Action<int> selectTransition, Action repaint,
            string initialState = null, bool hideUnrelatedEdges = false)
        {
            var eventType = Event.current.type;
            if (eventType == EventType.Layout || eventType == EventType.Used || bounds.width <= 8f || bounds.height <= 8f) return;
            if (_scope != scope) _dragButton = -1;
            _scope = scope;
            _layout = RuntimeScopeLayout.Build(snapshot, scope, GraphLayoutMode.Hierarchy);
            if (!_views.TryGetValue(scope, out _view))
            {
                _views[scope] = _view = new RuntimeScopeView();
                asset?.Read(scope, _layout, _view);
            }
            if (_view.NeedsFit && CanFit(eventType, bounds)) _view.Fit(_view.Bounds(_layout), bounds.size);
            bool IsRelated(RuntimeScopeLayout.Edge edge) => !focus || string.IsNullOrEmpty(selectedState) ||
                edge.Source == selectedState || edge.Target == selectedState || edge.Index == selectedTransition;
            IReadOnlyList<RuntimeScopeLayout.Edge> edges = hideUnrelatedEdges && !string.IsNullOrEmpty(selectedState)
                ? _layout.Edges.Where(IsRelated).ToArray() : _layout.Edges;

            GUI.BeginGroup(bounds);
            try
            {
                var viewport = new Rect(Vector2.zero, bounds.size);
                HandleInput(viewport, edges, selectState, selectTransition, repaint);
                if (Event.current.type != EventType.Repaint) return;
                DrawGrid(viewport, _view.Offset, _view.Zoom);
                foreach (var edge in edges.OrderBy(edge => edge.Index == selectedTransition ? 2 : IsRelated(edge) ? 1 : 0))
                {
                    bool selected = edge.Index == selectedTransition;
                    bool related = IsRelated(edge);
                    var color = selected ? new Color(1f, 0.73f, 0.33f) : new Color(0.48f, 0.6f, 0.74f, related ? 0.88f : 0.32f);
                    var center = ScopeCanvasGeometry.DrawEdge(_layout, _view, edge.Key, color, selected ? 2.8f : 1.25f);
                    EditorGUI.DrawRect(new Rect(center.x - 3, center.y - 3, 6, 6), color);
                    if (selected) DrawEdgeLabel(center, edge.Id, color);
                }
                if (_layout.Any.HasValue) DrawCard(_view.ToScreen(_layout.Any.Value), "任意状态", CardKind.Any);
                if (_layout.Exit.HasValue) DrawCard(_view.ToScreen(_layout.Exit.Value), "退出本机", CardKind.Exit);
                foreach (var state in snapshot.states)
                    if (_layout.Nodes.ContainsKey(state.path)) DrawCard(_view.ToScreen(_view.NodeRect(_layout, state.path)),
                        state.name, state.isStateMachine ? CardKind.Machine : CardKind.State,
                        state.path == selectedState, state.path == initialState);
            }
            finally { GUI.EndGroup(); }
        }

        internal static bool CanFit(EventType eventType, Rect bounds) =>
            eventType == EventType.Repaint && bounds.width > 8f && bounds.height > 8f;

        private static void DrawGrid(Rect viewport, Vector2 offset, float zoom)
        {
            EditorGUI.DrawRect(viewport, new Color32(23, 29, 38, 255));
            float step = Mathf.Max(24f * zoom, 0.01f);
            while (step < 14f) step *= 2f;
            DrawGridLines(viewport, offset, step, new Color32(29, 37, 49, 255));
            DrawGridLines(viewport, offset, step * 4f, new Color32(37, 48, 63, 255));
        }

        private static void DrawGridLines(Rect viewport, Vector2 offset, float step, Color color)
        {
            for (float column = Mathf.Repeat(offset.x, step); column < viewport.width; column += step)
                EditorGUI.DrawRect(new Rect(Mathf.Floor(column), 0f, 1f, viewport.height), color);
            for (float row = Mathf.Repeat(offset.y, step); row < viewport.height; row += step)
                EditorGUI.DrawRect(new Rect(0f, Mathf.Floor(row), viewport.width, 1f), color);
        }

        private void DrawCard(Rect rect, string name, CardKind kind, bool selected = false, bool initial = false)
        {
            var accent = initial ? new Color32(242, 177, 91, 255) : kind switch
            {
                CardKind.Machine => new Color32(167, 154, 243, 255),
                CardKind.Any => new Color32(85, 205, 177, 255),
                CardKind.Exit => new Color32(241, 136, 142, 255),
                _ => new Color32(100, 173, 235, 255)
            };
            var fill = selected ? new Color32(38, 66, 92, 255) : new Color32(33, 45, 60, 255);
            var border = selected ? new Color32(114, 188, 250, 255) : new Color32(63, 81, 102, 255);
            if (rect.width < 8f || rect.height < 8f)
            {
                EditorGUI.DrawRect(rect, selected || initial ? accent : border);
                return;
            }

            EditorGUI.DrawRect(new Rect(rect.x + 2f, rect.y + 3f, rect.width, rect.height), new Color(0f, 0f, 0f, 0.32f));
            EditorGUI.DrawRect(rect, border);
            EditorGUI.DrawRect(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), fill);
            EditorGUI.DrawRect(new Rect(rect.x + 1f, rect.y + 1f, 3f, rect.height - 2f), accent);
            if (rect.width < 52f || rect.height < 16f) return;

            var title = new Rect(rect.x + 12f, rect.y, rect.width - 21f, rect.height);
            if (rect.height >= 50f)
            {
                title.y += 7f;
                title.height = 21f;
                string detail = kind switch
                {
                    CardKind.Machine => "子状态机",
                    CardKind.Any => "任意来源",
                    CardKind.Exit => "作用域出口",
                    _ => "状态"
                };
                EditorGUI.DrawRect(new Rect(title.x, rect.y + 34f, title.width, 1f), border);
                GUI.Label(new Rect(title.x, rect.y + 37f, title.width, 17f), detail, CardDetail);
                if (initial) DrawInitialBadge(rect, accent);
            }
            GUI.Label(title, name, CardTitle);
        }

        private void DrawInitialBadge(Rect rect, Color accent)
        {
            var badge = new Rect(rect.xMax - 46f, rect.y + 38f, 36f, 16f);
            EditorGUI.DrawRect(badge, new Color32(84, 61, 35, 255));
            var label = new Rect(badge.x + 5f, badge.y, badge.width - 5f, badge.height);
            var previous = GUI.color;
            GUI.color = accent;
            GUI.Label(label, "初始", CardTitle);
            GUI.color = previous;
        }

        private void DrawEdgeLabel(Vector2 center, string id, Color accent)
        {
            if (string.IsNullOrEmpty(id)) return;
            var content = new GUIContent(id);
            float width = Mathf.Clamp(CardDetail.CalcSize(content).x + 16f, 48f, 226f);
            var label = new Rect(center.x + 9f, center.y - 10f, width, 20f);
            EditorGUI.DrawRect(label, new Color32(52, 42, 32, 255));
            EditorGUI.DrawRect(new Rect(label.x, label.y, 2f, label.height), accent);
            GUI.Label(new Rect(label.x + 8f, label.y, label.width - 13f, label.height), content, CardDetail);
        }

        private GUIStyle CardTitle => _cardTitle ??= new GUIStyle(EditorStyles.boldLabel)
        {
            alignment = TextAnchor.MiddleLeft,
            clipping = TextClipping.Clip,
            normal = { textColor = new Color32(235, 243, 253, 255) }
        };

        private GUIStyle CardDetail => _cardDetail ??= new GUIStyle(EditorStyles.miniLabel)
        {
            alignment = TextAnchor.MiddleLeft,
            clipping = TextClipping.Clip,
            normal = { textColor = new Color32(163, 185, 209, 255) }
        };

        private void HandleInput(Rect viewport, IReadOnlyList<RuntimeScopeLayout.Edge> edges, Action<string> selectState,
            Action<int> selectTransition, Action repaint)
        {
            var input = Event.current;
            int control = GUIUtility.GetControlID(FocusType.Passive);
            if (_dragButton < 0 && GUIUtility.hotControl == control) GUIUtility.hotControl = 0;
            var type = input.GetTypeForControl(control);
            var mouse = input.mousePosition;
            if (type == EventType.ScrollWheel && viewport.Contains(mouse) && _dragButton < 0)
            {
                _view.ZoomAt(mouse, Mathf.Pow(1.12f, -input.delta.y));
            }
            else if (type == EventType.MouseDown && viewport.Contains(mouse) && (input.button == 0 || input.button == 2))
            {
                _dragNode = null;
                _dragEdge = null;
                _dragOffset = mouse - _view.Offset;
                if (input.button == 0)
                {
                    var point = _view.ToCanvas(mouse);
                    _dragNode = _layout.Paths.LastOrDefault(path => _view.NodeRect(_layout, path).Contains(point));
                    if (_dragNode != null)
                    {
                        _dragOffset = point - _view.NodeRect(_layout, _dragNode).position;
                        selectState(_dragNode);
                    }
                    else
                    {
                        RuntimeScopeLayout.Edge? nearest = null;
                        float best = 7f;
                        foreach (var edge in edges)
                        {
                            float distance = ScopeCanvasGeometry.DistanceToEdge(_layout, _view, edge.Key, mouse);
                            if (distance >= best) continue;
                            nearest = edge;
                            best = distance;
                        }
                        if (nearest is { } hit)
                        {
                            var handle = ScopeCanvasGeometry.RouteHandle(_layout, _view, hit.Key);
                            if ((handle - mouse).sqrMagnitude <= 64f)
                            {
                                _dragEdge = hit.Key;
                                _dragOffset = point - _view.ToCanvas(handle);
                            }
                            else
                            {
                                selectTransition(hit.Index);
                                input.Use();
                                repaint();
                                return;
                            }
                            selectTransition(hit.Index);
                        }
                        else selectState(null);
                    }
                }
                _dragButton = input.button;
                GUIUtility.hotControl = control;
            }
            else if (type == EventType.MouseDrag && GUIUtility.hotControl == control && _dragButton == input.button)
            {
                if (_dragEdge.HasValue) _view.Bends[_dragEdge.Value] = _view.ToCanvas(mouse) - _dragOffset;
                else if (_dragNode != null) _view.Pins[_dragNode] = _view.ToCanvas(mouse) - _dragOffset;
                else _view.Offset = mouse - _dragOffset;
            }
            else if (type == EventType.MouseUp && GUIUtility.hotControl == control && _dragButton == input.button)
            {
                _dragButton = -1;
                GUIUtility.hotControl = 0;
            }
            else return;
            input.Use();
            repaint();
        }
    }
}
