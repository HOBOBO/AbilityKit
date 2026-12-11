using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using AbilityKit.HFSM.Graph;
using AbilityKit.HFSM.Graph.Conditions;
using AbilityKit.HFSM.Definition;

namespace AbilityKit.HFSM.Editor
{
    /// <summary>
    /// 浏览和编辑图参数，并定位图内引用这些参数的转换条件。
    /// </summary>
    public class ParameterPanel
    {
        private static readonly string[] TypeLabels = { "布尔", "浮点", "整数", "触发器" };
        private static readonly string[] FilterLabels = { "全部类型", "布尔", "浮点", "整数", "触发器" };
        private EditorContext _context;
        private Vector2 _scrollPosition;
        private string _query = string.Empty;
        private int _typeFilter;

        /// <summary>
        /// 使用当前图窗口的上下文进行编辑与定位。
        /// </summary>
        public void Initialize(EditorContext context)
        {
            _context = context;
        }

        /// <summary>
        /// 绘制参数筛选、类型和默认值，以及引用导航入口。
        /// </summary>
        public void OnGUI()
        {
            var graph = _context?.GraphAsset;
            if (graph == null)
            {
                EditorGUILayout.HelpBox("尚未加载状态机图。", MessageType.Info);
                return;
            }

            float previousLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 50f;
            try
            {
                DrawParameters(graph);
            }
            finally
            {
                EditorGUIUtility.labelWidth = previousLabelWidth;
            }
        }

        private void DrawParameters(GraphAsset graph)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"参数 ({graph.Parameters.Count})", EditorStyles.boldLabel);
            if (EditorGUILayout.DropdownButton(new GUIContent("+ 添加参数"), FocusType.Passive, GUILayout.Width(83)))
                ShowAddMenu(graph);
            EditorGUILayout.EndHorizontal();

            _query = EditorGUILayout.TextField(new GUIContent("搜索", "按参数名称搜索"), _query);
            _typeFilter = EditorGUILayout.Popup(_typeFilter, FilterLabels);

            var references = graph.Edges.SelectMany(edge => edge.Conditions.OfType<ParameterCondition>()
                .Select(condition => (edge, condition))).ToLookup(item => item.condition.ParameterName, StringComparer.Ordinal);
            _scrollPosition = EditorGUILayout.BeginScrollView(_scrollPosition);
            int visible = 0;
            foreach (var parameter in graph.Parameters.ToArray())
            {
                if (_typeFilter != 0 && (int)parameter.ParameterType != _typeFilter - 1) continue;
                if ((parameter.Name ?? string.Empty).IndexOf(_query.Trim(), StringComparison.OrdinalIgnoreCase) < 0) continue;
                visible++;
                var items = references[parameter.Name].ToArray();
                DrawParameter(graph, parameter, items);
            }
            if (visible == 0)
                EditorGUILayout.HelpBox(graph.Parameters.Count == 0 ? "暂无参数。添加后可用作转换条件。" : "没有匹配的参数。", MessageType.None);
            EditorGUILayout.EndScrollView();
        }

        private void DrawParameter(GraphAsset graph, Parameter parameter,
            (TransitionEdge edge, ParameterCondition condition)[] references)
        {
            var edges = references.Select(item => item.edge).Distinct().ToArray();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            Color previous = GUI.contentColor;
            if (parameter.ParameterType == ParameterValueType.Trigger)
                GUI.contentColor = EditorGUIUtility.isProSkin ? new Color(1f, 0.76f, 0.34f) : new Color(0.5f, 0.29f, 0.08f);
            EditorGUILayout.LabelField(TypeLabel(parameter.ParameterType), EditorStyles.boldLabel);
            GUI.contentColor = previous;
            using (new EditorGUI.DisabledScope(edges.Length == 0))
            {
                if (GUILayout.Button(new GUIContent($"{edges.Length} 处转换", "查找图内直接引用该名称的转换条件（含其他层）"),
                        EditorStyles.miniButton, GUILayout.Width(73)))
                    ShowReferences(graph, edges);
            }
            if (GUILayout.Button(new GUIContent("×", "删除参数"), EditorStyles.miniButton, GUILayout.Width(21)))
                DeleteParameter(graph, parameter, edges.Length);
            EditorGUILayout.EndHorizontal();

            string previousName = parameter.Name ?? string.Empty;
            string name = EditorGUILayout.DelayedTextField(new GUIContent("名称", "改名会同步本图的转换参数条件；外部代码和绑定不在更新范围内。"), previousName);
            if (name != previousName)
            {
                if (string.IsNullOrWhiteSpace(name) || graph.GetParameterByName(name) != null)
                    EditorUtility.DisplayDialog("无法重命名", "参数名称不能为空，也不能与其他参数重名。", "确定");
                else if (graph.Parameters.Count(other => other.Name == parameter.Name) > 1)
                    EditorUtility.DisplayDialog("无法重命名", "当前名称存在重复，无法可靠区分这些条件引用。", "确定");
                else
                {
                    Undo.RecordObject(graph, "重命名 HFSM 参数");
                    if (_query == parameter.Name) _query = name;
                    parameter.Name = name;
                    foreach (var item in references) item.condition.ParameterName = name;
                    EditorUtility.SetDirty(graph);
                }
            }

            DrawDefaultValue(graph, parameter);
            EditorGUILayout.EndVertical();
        }

        private static void DrawDefaultValue(GraphAsset graph, Parameter parameter)
        {
            if (parameter.ParameterType == ParameterValueType.Trigger)
            {
                EditorGUILayout.LabelField("默认未触发 · 无默认值可编辑", EditorStyles.miniLabel);
                return;
            }

            var boolValue = parameter.DefaultBoolValue;
            var floatValue = parameter.DefaultFloatValue;
            var intValue = parameter.DefaultIntValue;
            EditorGUI.BeginChangeCheck();
            switch (parameter.ParameterType)
            {
                case ParameterValueType.Bool: boolValue = DrawValueField("默认值", StateMachineParameterType.Bool, boolValue ? 1 : 0) == 1; break;
                case ParameterValueType.Float: floatValue = (float)DrawValueField("默认值", StateMachineParameterType.Float, floatValue); break;
                case ParameterValueType.Int: intValue = (int)DrawValueField("默认值", StateMachineParameterType.Int, intValue); break;
            }
            if (!EditorGUI.EndChangeCheck()) return;
            Undo.RecordObject(graph, "修改 HFSM 参数默认值");
            parameter.DefaultBoolValue = boolValue;
            parameter.DefaultFloatValue = floatValue;
            parameter.DefaultIntValue = intValue;
            EditorUtility.SetDirty(graph);
        }

        /// <summary>
        /// 按参数值类型绘制共用字段；调用方负责验证赋值范围并保存到各自的资产。
        /// </summary>
        public static double DrawValueField(string label, StateMachineParameterType type, double value)
        {
            switch (type)
            {
                case StateMachineParameterType.Bool: return EditorGUILayout.Toggle(label, value == 1) ? 1 : 0;
                case StateMachineParameterType.Int: return EditorGUILayout.IntField(label, (int)value);
                default: return EditorGUILayout.FloatField(label, (float)value);
            }
        }

        internal static string TypeLabel(ParameterValueType type) => (int)type >= 0 && (int)type < TypeLabels.Length
            ? TypeLabels[(int)type] : type.ToString();

        private void ShowAddMenu(GraphAsset graph)
        {
            var menu = new GenericMenu();
            foreach (ParameterValueType type in Enum.GetValues(typeof(ParameterValueType)))
                menu.AddItem(new GUIContent(TypeLabel(type)), false, () =>
                {
                    int suffix = 1;
                    string name = "新" + TypeLabel(type);
                    string candidate = name;
                    while (graph.GetParameterByName(candidate) != null) candidate = name + "_" + ++suffix;
                    Undo.RecordObject(graph, "添加 HFSM 参数");
                    graph.AddParameter(new Parameter(candidate, type));
                    EditorUtility.SetDirty(graph);
                    _query = candidate;
                    _typeFilter = (int)type + 1;
                    _scrollPosition = Vector2.zero;
                    _context.RefreshCurrentView();
                });
            menu.ShowAsContext();
        }

        private void ShowReferences(GraphAsset graph, TransitionEdge[] edges)
        {
            var menu = new GenericMenu();
            for (int index = 0; index < edges.Length; index++)
            {
                var edge = edges[index];
                var source = graph.GetNodeById(edge.SourceNodeId);
                var target = graph.GetNodeById(edge.TargetNodeId);
                var machine = graph.GetNodeById(source?.ParentStateMachineId ?? target?.ParentStateMachineId);
                string title = $"{machine?.DisplayName ?? "状态机"} · {InspectorPanel.GetTransitionEndpointName(graph, edge.SourceNodeId)} → " +
                    $"{InspectorPanel.GetTransitionEndpointName(graph, edge.TargetNodeId)} · #{index + 1}";
                menu.AddItem(new GUIContent(title.Replace('/', '／')), false, () => _context.FocusTransition(edge.Id));
            }
            menu.ShowAsContext();
        }

        private static void DeleteParameter(GraphAsset graph, Parameter parameter, int usageCount)
        {
            if (usageCount > 0)
            {
                EditorUtility.DisplayDialog("参数仍被引用", $"还有 {usageCount} 处转换引用“{parameter.Name}”。请先从引用清单定位并修改这些条件。", "确定");
                return;
            }
            if (!EditorUtility.DisplayDialog("删除参数", $"删除“{parameter.Name}”？图外的代码和绑定不会被检查。", "删除", "取消")) return;
            Undo.RecordObject(graph, "删除 HFSM 参数");
            graph.RemoveParameter(parameter);
            EditorUtility.SetDirty(graph);
        }
    }
}
