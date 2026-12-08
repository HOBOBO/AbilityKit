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
        private readonly Dictionary<string, RuntimeScopeView> _views = new(StringComparer.Ordinal);
        private string _scope;
        private RuntimeScopeLayout _layout;
        private RuntimeScopeView _view;
        private string _dragNode;
        private RuntimeScopeLayout.EdgeKey? _dragEdge;
        private Vector2 _dragOffset;
        private int _dragButton = -1;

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
            int selectedTransition, bool focus, Action<string> selectState, Action<int> selectTransition, Action repaint)
        {
            if (bounds.width <= 8f || bounds.height <= 8f) return;
            if (_scope != scope) _dragButton = -1;
            _scope = scope;
            _layout = RuntimeScopeLayout.Build(snapshot, scope, GraphLayoutMode.Hierarchy);
            if (!_views.TryGetValue(scope, out _view))
            {
                _views[scope] = _view = new RuntimeScopeView();
                asset?.Read(scope, _layout, _view);
            }
            if (_view.NeedsFit) _view.Fit(_view.Bounds(_layout), bounds.size);
            var visible = _layout.Edges.Where(edge => !focus || string.IsNullOrEmpty(selectedState) ||
                edge.Source == selectedState || edge.Target == selectedState || edge.Index == selectedTransition).ToArray();

            GUI.BeginGroup(bounds);
            try
            {
                var viewport = new Rect(Vector2.zero, bounds.size);
                HandleInput(viewport, visible, selectState, selectTransition, repaint);
                if (Event.current.type != EventType.Repaint) return;
                EditorGUI.DrawRect(viewport, new Color(0.125f, 0.145f, 0.17f));
                foreach (var edge in visible)
                {
                    bool selected = edge.Index == selectedTransition;
                    var color = selected ? new Color(1f, 0.73f, 0.33f) : new Color(0.48f, 0.6f, 0.74f, 0.8f);
                    var center = ScopeCanvasGeometry.DrawEdge(_layout, _view, edge.Key, color, selected ? 2.8f : 1.25f);
                    EditorGUI.DrawRect(new Rect(center.x - 3, center.y - 3, 6, 6), color);
                    if (selected) GUI.Label(new Rect(center.x + 7, center.y - 12, 215, 20), edge.Id, EditorStyles.miniBoldLabel);
                }
                if (_layout.Any.HasValue) DrawCard(_view.ToScreen(_layout.Any.Value), "任意状态", false);
                if (_layout.Exit.HasValue) DrawCard(_view.ToScreen(_layout.Exit.Value), "退出本机", false);
                foreach (var state in snapshot.states)
                    if (_layout.Nodes.ContainsKey(state.path)) DrawCard(_view.ToScreen(_view.NodeRect(_layout, state.path)), state.name, state.path == selectedState);
            }
            finally { GUI.EndGroup(); }
        }

        private static void DrawCard(Rect rect, string name, bool selected)
        {
            EditorGUI.DrawRect(rect, selected ? new Color(0.27f, 0.45f, 0.62f) : new Color(0.21f, 0.26f, 0.33f));
            if (rect.width >= 52f) GUI.Label(new Rect(rect.x + 4f, rect.y, rect.width - 7f, rect.height), name, EditorStyles.centeredGreyMiniLabel);
        }

        private void HandleInput(Rect viewport, IReadOnlyList<RuntimeScopeLayout.Edge> visible, Action<string> selectState,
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
                    float best = 9f * 9f;
                    foreach (var edge in visible)
                    {
                        var distance = (ScopeCanvasGeometry.RouteHandle(_layout, _view, edge.Key) - mouse).sqrMagnitude;
                        if (distance >= best) continue;
                        best = distance;
                        _dragEdge = edge.Key;
                    }
                    if (_dragEdge.HasValue)
                    {
                        var edge = visible.First(candidate => candidate.Key.Equals(_dragEdge.Value));
                        _dragOffset = _view.ToCanvas(mouse) - _view.ToCanvas(ScopeCanvasGeometry.RouteHandle(_layout, _view, edge.Key));
                        selectTransition(edge.Index);
                    }
                    else
                    {
                        var point = _view.ToCanvas(mouse);
                        _dragNode = _layout.Paths.LastOrDefault(path => _view.NodeRect(_layout, path).Contains(point));
                        if (_dragNode != null) _dragOffset = point - _view.NodeRect(_layout, _dragNode).position;
                        selectState(_dragNode);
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
