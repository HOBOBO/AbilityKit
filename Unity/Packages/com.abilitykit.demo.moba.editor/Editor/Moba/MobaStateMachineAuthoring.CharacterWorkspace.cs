#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Demo.Moba.Editor;
using AbilityKit.HFSM.Definition;
using AbilityKit.Modifiers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sirenix.Utilities.Editor;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    public sealed partial class MobaStateMachineAuthoringWindow
    {
        private static readonly string[] ParameterComparisons = { "eq", "ne", "lt", "le", "gt", "ge" };
        private static readonly ModifierOp[] ParameterOperations = Enum.GetValues(typeof(ModifierOp)).Cast<ModifierOp>()
            .Where(operation => operation.IsBuiltin()).ToArray();
        private static readonly string[] ParameterOperationNames = ParameterOperations.Select(OperationName).ToArray();
        private static readonly string[] CharacterTabs = { "状态机", "参数" };
        private Vector2 _characterNavigationScroll;
        private Vector2 _characterInspectorScroll;
        private int _characterTab;
        private bool _hideCharacterNavigation;
        private bool _hideCharacterInspector;
        private bool _showCharacterSettings;
        private bool _showTransitionNavigation;
        private bool _showConditionKey;
        private string _parameterSearch = string.Empty;
        private JObject _selectedParameter;
        private string _parsedBindingSource;
        private JObject _parsedBinding;
        private bool _showModelActions = true;
        private readonly Stack<(JObject Machine, JObject State, Vector2 Scroll)> _characterTrail = new();
        private GUIStyle _navigationLabel;
        private GUIStyle _navigationTitle;
        private GUIStyle _navigationDetail;
        private MobaCharacterAnimationReferences.Entry[] _publishedAnimationReferences;
        private string _publishedAnimationError;
        private float NavigationWidth => Mathf.Clamp(position.width * 0.19f, 192f, 260f);
        private float InspectorWidth => Mathf.Clamp(position.width * 0.25f, 276f, 410f);

        private void ResetCharacterWorkspace()
        {
            _characterTrail.Clear();
            _characterNavigationScroll = _characterInspectorScroll = Vector2.zero;
            _selectedParameter = null;
            _parameterSearch = string.Empty;
            _showCharacterSettings = false;
        }

        private bool EnterCharacterChild(JObject state)
        {
            var machines = (JArray)_character["machines"];
            var child = (string)state["childMachineId"];
            var childIndex = string.IsNullOrEmpty(child) ? -1 : IndexOf(machines, child);
            if (childIndex < 0 || childIndex == _profile) return false;
            _characterTrail.Push(((JObject)machines[_profile], state, _characterNavigationScroll));
            _profile = childIndex;
            _characterTab = 0;
            _characterNavigationScroll = Vector2.zero;
            SelectCharacterItem();
            _characterCanvas.Fit();
            return true;
        }

        private void ReturnToCharacterParent()
        {
            var machines = (JArray)_character["machines"];
            while (_characterTrail.Count > 0)
            {
                var parent = _characterTrail.Pop();
                var index = machines.IndexOf(parent.Machine);
                if (index < 0) continue;
                _profile = index;
                _characterTab = 0;
                _characterNavigationScroll = parent.Scroll;
                SelectCharacterItem(state: ((JArray)parent.Machine["states"]).IndexOf(parent.State));
                _characterCanvas.Fit();
                return;
            }
        }

        private void SelectCharacterItem(int state = -1, int transition = -1, JObject parameter = null, bool settings = false)
        {
            if (_selectedState != state || _selectedTransition != transition ||
                _selectedParameter != parameter || _showCharacterSettings != settings)
                _characterInspectorScroll = Vector2.zero;
            _selectedState = state;
            _selectedTransition = transition;
            _selectedParameter = parameter;
            _showCharacterSettings = settings;
            if (state >= 0 || transition >= 0 || parameter != null || settings)
            {
                if (_hideCharacterInspector) _characterCanvas.Fit();
                _hideCharacterInspector = false;
            }
            if (parameter != null) _characterTab = 1;
        }

        private void DrawCharacterWorkspace()
        {
            var machines = (JArray)_character["machines"];
            _profile = Mathf.Clamp(_profile, 0, Mathf.Max(0, machines.Count - 1));
            using (new EditorGUILayout.HorizontalScope(MobaWorkbenchStyle.Bar))
            {
                if (MobaWorkbenchStyle.Button(_hideCharacterNavigation ? "展开导航" : "收起导航", "切换左侧状态与参数导航。"))
                {
                    _hideCharacterNavigation = !_hideCharacterNavigation;
                    _characterCanvas.Fit();
                }
                if (MobaWorkbenchStyle.Button("定义设置", "编辑定义级参数、条件与 Cast 声明。", primary: _showCharacterSettings))
                    SelectCharacterItem(settings: true);
                if (_characterTrail.Count > 0)
                {
                    var parent = _characterTrail.Peek();
                    if (MobaWorkbenchStyle.Button("← 返回父状态", $"返回 {(string)parent.Machine["id"]} / {(string)parent.State["id"]}"))
                        ReturnToCharacterParent();
                }
                GUILayout.FlexibleSpace();
                if (MobaWorkbenchStyle.Button(_hideCharacterInspector ? "展开属性" : "收起属性", "切换右侧属性面板。"))
                {
                    _hideCharacterInspector = !_hideCharacterInspector;
                    _characterCanvas.Fit();
                }
            }

            using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
            {
                if (!_hideCharacterNavigation)
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(NavigationWidth), GUILayout.ExpandHeight(true)))
                        DrawCharacterNavigation(machines);
                }

                var machine = machines.Count == 0 ? null : (JObject)machines[_profile];
                using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
                {
                    if (machine == null) EditorGUILayout.HelpBox("从左侧新增状态机。", MessageType.Info);
                    else DrawCharacterGraph((string)machine["id"], (string)machine["initialStateId"],
                        (JArray)machine["states"], (JArray)machine["transitions"]);
                }

                if (!_hideCharacterInspector)
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(InspectorWidth), GUILayout.ExpandHeight(true)))
                        DrawCharacterInspector(machine);
                }
            }
        }

        private void DrawCharacterNavigation(JArray machines)
        {
            DrawWorkspaceHeading("导航", "状态机与定义级参数");
            var tab = GUILayout.Toolbar(_characterTab, CharacterTabs);
            if (tab != _characterTab)
            {
                _characterTab = tab;
                _characterNavigationScroll = Vector2.zero;
            }
            EditorGUILayout.Space(6f);
            _characterNavigationScroll = EditorGUILayout.BeginScrollView(_characterNavigationScroll);
            if (_characterTab == 1) DrawParameterNavigation();
            else DrawMachineNavigation(machines);
            EditorGUILayout.EndScrollView();
        }

        private void DrawMachineNavigation(JArray machines)
        {
            if (DrawSectionHeader($"状态机  ·  {machines.Count}", "新增状态机"))
            {
                machines.Add(new JObject { ["id"] = UnusedId(machines, "new_machine_"), ["initialStateId"] = "",
                    ["states"] = new JArray(), ["transitions"] = new JArray() });
                _characterTrail.Clear();
                _profile = machines.Count - 1;
                SelectCharacterItem();
                _dirty = true;
            }
            for (int index = 0; index < machines.Count; index++)
            {
                if (!DrawNavigationRow((string)machines[index]["id"], index == _profile) || index == _profile) continue;
                _characterTrail.Clear();
                _profile = index;
                SelectCharacterItem();
                _characterCanvas.Fit();
            }
            if (machines.Count == 0) return;

            var machine = (JObject)machines[_profile];
            var states = (JArray)machine["states"];
            var transitions = (JArray)machine["transitions"];
            var initialState = (string)machine["initialStateId"];
            EditorGUILayout.Space(8f);
            if (DrawSectionHeader($"状态  ·  {states.Count}", "新增状态"))
            {
                states.Add(new JObject { ["id"] = UnusedId(states, "new_state_") });
                SelectCharacterItem(state: states.Count - 1);
                _dirty = true;
            }
            for (int index = 0; index < states.Count; index++)
            {
                var id = (string)states[index]["id"];
                var child = (string)states[index]["childMachineId"];
                var detail = string.IsNullOrEmpty(child) ? null : $"子状态机 → {child}";
                if (DrawNavigationRow(id == initialState ? id + "  ·  初始" : id, index == _selectedState, detail))
                    SelectCharacterItem(state: index);
            }

            EditorGUILayout.Space(8f);
            using (new EditorGUILayout.HorizontalScope())
            {
                _showTransitionNavigation = EditorGUILayout.Foldout(_showTransitionNavigation, $"转换 ({transitions.Count})", true);
                if (GUILayout.Button(new GUIContent("+", "新增转换"), EditorStyles.miniButton, GUILayout.Width(24f)))
                {
                    string from = _selectedState >= 0 && _selectedState < states.Count ? (string)states[_selectedState]["id"] : "";
                    transitions.Add(new JObject { ["id"] = UnusedId(transitions, "new_transition_"),
                        ["fromStateId"] = from, ["toStateId"] = "", ["conditionKey"] = "", ["priority"] = 0 });
                    SelectCharacterItem(transition: transitions.Count - 1);
                    _showTransitionNavigation = true;
                    _dirty = true;
                }
            }
            if (!_showTransitionNavigation) return;
            for (int index = 0; index < transitions.Count; index++)
            {
                if (DrawNavigationRow(TransitionCaption((JObject)transitions[index]), index == _selectedTransition))
                    SelectCharacterItem(transition: index);
            }
        }

        private void DrawCharacterInspector(JObject machine)
        {
            DrawWorkspaceHeading("属性", "当前选择的定义与配置");
            var previousLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 98f;
            try
            {
                _characterInspectorScroll = EditorGUILayout.BeginScrollView(_characterInspectorScroll);
                try
                {
                    if (_showCharacterSettings) DrawInspectorCard("定义设置", DrawCharacterSettings);
                    else if (_selectedParameter != null)
                        DrawInspectorCard("参数  /  " + (string)_selectedParameter["name"], () => DrawParameterInspector(_selectedParameter));
                    else if (machine != null) DrawInspectorCard(MachineInspectorHeading(machine), () => DrawMachineInspector(machine));
                    else SirenixEditorGUI.MessageBox("未选择状态机", MessageType.Info);
                }
                finally { EditorGUILayout.EndScrollView(); }
            }
            finally { EditorGUIUtility.labelWidth = previousLabelWidth; }
        }

        private string MachineInspectorHeading(JObject machine)
        {
            var transitions = (JArray)machine["transitions"];
            if (_selectedTransition >= 0 && _selectedTransition < transitions.Count)
                return "转换  /  " + TransitionCaption((JObject)transitions[_selectedTransition]);
            var states = (JArray)machine["states"];
            if (_selectedState >= 0 && _selectedState < states.Count)
                return "状态  /  " + (string)states[_selectedState]["id"];
            return "状态机  /  " + (string)machine["id"];
        }

        private void DrawMachineInspector(JObject machine)
        {
            var states = (JArray)machine["states"];
            var transitions = (JArray)machine["transitions"];
            var stateIds = states.Select(state => (string)state["id"]);
            if (_selectedTransition >= 0 && _selectedTransition < transitions.Count)
            {
                var transition = (JObject)transitions[_selectedTransition];
                StringField(transition, "id", "转换 ID");
                if ((bool?)transition["fromAnyState"] == true) EditorGUILayout.LabelField("源状态", "任意状态");
                else ReferenceField(transition, "fromStateId", "源状态", stateIds, "未选择");
                if ((bool?)transition["exitMachine"] == true) EditorGUILayout.LabelField("目标状态", "退出本机");
                else ReferenceField(transition, "toStateId", "目标状态", stateIds, "未选择");
                ReferenceField(transition, "conditionKey", "条件绑定", CharacterConditionKeys(_character, CurrentBinding()), "无条件绑定");
                DrawTransitionParameterCondition(transition);
                IntField(transition, "priority", "优先级");
                _showConditionKey = SirenixEditorGUI.Foldout(_showConditionKey, "高级：手动输入条件键");
                if (_showConditionKey) StringField(transition, "conditionKey", "条件键");
                DrawAnimationDuration(transition);
                if (GUILayout.Button("删除转换"))
                {
                    transitions.RemoveAt(_selectedTransition);
                    SelectCharacterItem();
                    _dirty = true;
                }
                return;
            }

            if (_selectedState >= 0 && _selectedState < states.Count)
            {
                var state = (JObject)states[_selectedState];
                StringField(state, "id", "状态 ID");
                var id = (string)state["id"];
                StringField(state, "behaviorKey", "行为绑定");
                var machines = (JArray)_character["machines"];
                ReferenceField(state, "childMachineId", "子状态机", machines.Where(candidate => candidate != machine)
                    .Select(candidate => (string)candidate["id"]), "无");
                var child = (string)state["childMachineId"];
                var childIndex = IndexOf(machines, child);
                if (!string.IsNullOrEmpty(child) && childIndex >= 0 && childIndex != _profile &&
                    MobaWorkbenchStyle.Button("进入子状态机", $"跳转到 {child} 的状态图。", primary: true) &&
                    EnterCharacterChild(state)) return;
                BoolField(state, "requiresExitApproval", "需要退出批准");
                StringListField(state, "logicEntryActionKeys", "逻辑进入动作", "trigger.enter.<id>");
                StringListField(state, "logicExitActionKeys", "逻辑退出动作", "trigger.exit.<id>");
                DrawPublishedModelActions((string)machine["id"], id);
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(id) || id == (string)machine["initialStateId"]))
                {
                    if (GUILayout.Button("设为初始状态")) { machine["initialStateId"] = id; _dirty = true; }
                }
                EditorGUILayout.Space(8f);
                DrawStateTransitions(transitions, id, incoming: true);
                DrawStateTransitions(transitions, id, incoming: false);
                if (GUILayout.Button("删除状态"))
                {
                    states.RemoveAt(_selectedState);
                    SelectCharacterItem();
                    _dirty = true;
                }
                return;
            }

            ReferenceField(machine, "initialStateId", "初始状态", stateIds, "未选择");
            SirenixEditorGUI.MessageBox("选择状态、连线或参数以编辑属性。", MessageType.Info);
        }

        private void DrawStateTransitions(JArray transitions, string stateId, bool incoming)
        {
            EditorGUILayout.LabelField(incoming ? "入边 · 如何进入" : "出边 · 如何离开", EditorStyles.boldLabel);
            bool found = false;
            for (int index = 0; index < transitions.Count; index++)
            {
                var transition = (JObject)transitions[index];
                bool related = incoming
                    ? (bool?)transition["exitMachine"] != true && (string)transition["toStateId"] == stateId
                    : (bool?)transition["fromAnyState"] != true && (string)transition["fromStateId"] == stateId;
                if (!related || string.IsNullOrEmpty(stateId)) continue;
                found = true;
                if (DrawNavigationRow(TransitionCaption(transition), false, inspector: true)) SelectCharacterItem(transition: index);
                var trigger = (string)transition["triggerId"];
                var condition = (string)transition["conditionKey"];
                if (!string.IsNullOrEmpty(trigger)) EditorGUILayout.LabelField("触发：" + trigger, EditorStyles.miniLabel);
                if (!string.IsNullOrEmpty(condition)) EditorGUILayout.LabelField("条件：" + condition, EditorStyles.miniLabel);
            }
            if (!found) EditorGUILayout.LabelField("无", EditorStyles.miniLabel);
        }

        private void DrawPublishedModelActions(string machineId, string stateId)
        {
            _showModelActions = EditorGUILayout.Foldout(_showModelActions, "已发布模型动作", true);
            if (!_showModelActions) return;
            if (GUILayout.Button("刷新已发布映射", EditorStyles.miniButton) || _publishedAnimationReferences == null)
            {
                try { _publishedAnimationReferences = MobaCharacterAnimationReferences.Load(); _publishedAnimationError = null; }
                catch (Exception error)
                {
                    _publishedAnimationReferences = Array.Empty<MobaCharacterAnimationReferences.Entry>();
                    _publishedAnimationError = "无法读取已发布映射：" + error.Message;
                }
            }
            if (_publishedAnimationError != null)
            {
                EditorGUILayout.HelpBox(_publishedAnimationError, MessageType.Warning);
                return;
            }
            var paths = MobaCharacterAnimationReferences.StatePaths(_character, machineId, stateId);
            var entries = _publishedAnimationReferences.Where(entry => paths.Contains(entry.Path) &&
                (entry.EntityCode == 0 || entry.Profile == _activeCharacterName)).ToArray();
            if (entries.Length == 0)
                EditorGUILayout.HelpBox("未找到该状态的已发布模型动作引用。内联 Animator State 和未发布修改不支持按动作键定位。", MessageType.Info);
            foreach (var entry in entries)
            {
                EditorGUILayout.LabelField($"{entry.Scope} · 模型 {entry.ModelId}", EditorStyles.miniLabel);
                if (DrawNavigationRow(entry.ActionKey + "  ↗", false, "定位到角色动画同步", inspector: true))
                    MobaCharacterAnimationSyncWindow.OpenForModel(entry.ModelId, entry.ActionKey);
            }
        }

        private void DrawCharacterSettings()
        {
            StringField(_character, "definitionId", "定义 ID");
            EditorGUILayout.Space(8f);
            _newHeroId = EditorGUILayout.IntField("新英雄 ID", _newHeroId);
            using (new EditorGUI.DisabledScope(_dirty))
                if (GUILayout.Button("创建角色 HFSM")) CreateCharacterProfile();
            EditorGUILayout.Space(8f);
            _showBindings = SirenixEditorGUI.Foldout(_showBindings, "高级：条件、Cast 与瞄准声明");
            if (!_showBindings) return;
            EditorGUILayout.HelpBox("保存与发布仍会同时校验状态图和声明。", MessageType.Info);
            EditorGUI.BeginChangeCheck();
            _bindingJson = EditorGUILayout.TextArea(_bindingJson, GUILayout.MinHeight(230f), GUILayout.ExpandWidth(true));
            if (EditorGUI.EndChangeCheck()) _dirty = true;
        }

        private void DrawParameterNavigation()
        {
            var parameters = _character["parameters"] as JArray;
            if (DrawSectionHeader("HFSM 参数", "新增参数"))
            {
                if (parameters == null) _character["parameters"] = parameters = new JArray();
                var id = parameters.OfType<JObject>().Select(parameter => (int?)parameter["id"] ?? 0).DefaultIfEmpty(0).Max() + 1;
                var parameter = new JObject { ["id"] = id, ["name"] = "Parameter" + id, ["defaultValue"] = 0f,
                    ["supportedOperations"] = new JArray() };
                parameters.Add(parameter);
                _parameterSearch = string.Empty;
                SelectCharacterItem(parameter: parameter);
                _dirty = true;
            }
            _parameterSearch = EditorGUILayout.TextField(_parameterSearch, EditorStyles.toolbarSearchField);
            if (parameters == null || parameters.Count == 0)
            {
                EditorGUILayout.LabelField("没有参数", EditorStyles.miniLabel);
                return;
            }
            int matches = 0;
            foreach (var parameter in parameters.OfType<JObject>())
            {
                var name = (string)parameter["name"] ?? "";
                if (name.IndexOf(_parameterSearch.Trim(), StringComparison.OrdinalIgnoreCase) < 0) continue;
                matches++;
                var operations = parameter["supportedOperations"] as JArray;
                var summary = operations == null || operations.Count == 0 ? "无操作" : string.Join("、", operations.Select(OperationCaption));
                if (DrawNavigationRow(name, parameter == _selectedParameter,
                        $"{ReadParameterType(parameter)}  ·  默认值 {(double?)parameter["defaultValue"] ?? 0}  ·  {summary}"))
                    SelectCharacterItem(parameter: parameter);
            }
            if (matches == 0) EditorGUILayout.LabelField("没有匹配参数", EditorStyles.miniLabel);
        }

        private void DrawParameterInspector(JObject parameter)
        {
            var id = (int?)parameter["id"] ?? 0;
            EditorGUILayout.LabelField(new GUIContent("参数 ID", "稳定引用 ID，不随名称修改。"), new GUIContent(id.ToString()));
            StringField(parameter, "name", "名称");
            var type = ReadParameterType(parameter);
            var updatedType = (StateMachineParameterType)EditorGUILayout.EnumPopup("类型", type);
            if (updatedType != type)
            {
                if (updatedType == StateMachineParameterType.Float) parameter.Remove("type");
                else parameter["type"] = updatedType.ToString();
                type = updatedType;
                _dirty = true;
            }
            DrawTypedNumber(parameter, "defaultValue", "默认值", type);

            var operations = parameter["supportedOperations"] as JArray;
            var mask = ParameterOperationMask(operations);
            var overrideMask = 1 << Array.IndexOf(ParameterOperations, ModifierOp.Override);
            int updatedMask;
            if (type == StateMachineParameterType.Float)
                updatedMask = EditorGUILayout.MaskField("支持操作", mask, ParameterOperationNames);
            else
            {
                updatedMask = EditorGUILayout.Toggle("允许 Override", (mask & overrideMask) != 0)
                    ? mask | overrideMask : mask & ~overrideMask;
                if (operations?.Any(operation => OperationIndex(operation) != Array.IndexOf(ParameterOperations, ModifierOp.Override)) == true)
                {
                    EditorGUILayout.HelpBox("布尔和整数参数仅支持固定值 Override。现有其他操作不会自动删除。", MessageType.Warning);
                    if (GUILayout.Button("移除不兼容的操作"))
                    {
                        operations = new JArray(operations.Where(operation => OperationIndex(operation) == Array.IndexOf(ParameterOperations, ModifierOp.Override)).ToArray());
                        parameter["supportedOperations"] = operations;
                        _dirty = true;
                    }
                }
            }
            if (updatedMask != mask && (updatedMask & ((1 << ParameterOperations.Length) - 1)) != mask)
            {
                parameter["supportedOperations"] = WithParameterOperationMask(operations, updatedMask);
                _dirty = true;
            }
            var unknown = operations?.Where(value => OperationIndex(value) < 0).Select(OperationCaption).ToArray();
            if (unknown != null && unknown.Length > 0)
                EditorGUILayout.HelpBox("保留未识别的操作：" + string.Join("、", unknown), MessageType.Warning);

            var binding = CurrentBinding();
            var references = BindingParameterReferences(binding, id) + InlineParameterReferences(_character, id);
            if (references > 0) EditorGUILayout.HelpBox($"当前条件或 Cast 声明引用了此参数（{references} 处）。", MessageType.Info);
            if (binding == null) EditorGUILayout.HelpBox("条件与 Cast 声明不是有效 JSON，无法检查参数引用。", MessageType.Warning);
            using (new EditorGUI.DisabledScope(references > 0 || binding == null))
            {
                if (GUILayout.Button("删除参数") && EditorUtility.DisplayDialog("删除 HFSM 参数",
                        $"删除 {(string)parameter["name"]}（ID {id}）？请先确认外部 Modifier 或 Luban 配置未引用此 ID。", "删除", "取消"))
                {
                    parameter.Remove();
                    SelectCharacterItem();
                    _dirty = true;
                }
            }
        }

        private static StateMachineParameterType ReadParameterType(JObject parameter)
        {
            switch ((string)parameter["type"])
            {
                case "Bool": return StateMachineParameterType.Bool;
                case "Int": return StateMachineParameterType.Int;
                default: return StateMachineParameterType.Float;
            }
        }

        private void DrawTypedNumber(JObject owner, string key, string label, StateMachineParameterType type)
        {
            var token = owner[key];
            var value = token == null ? 0d : token.Type == JTokenType.Integer || token.Type == JTokenType.Float
                ? token.Value<double>() : double.NaN;
            var valid = StateMachineParameterDefinition.AcceptsValue(type, value);
            EditorGUI.BeginChangeCheck();
            var updated = AbilityKit.HFSM.Editor.ParameterPanel.DrawValueField(label, type, valid ? value : 0);
            if (EditorGUI.EndChangeCheck() && StateMachineParameterDefinition.AcceptsValue(type, updated))
            {
                WriteNumber(owner, key, type, updated);
                _dirty = true;
            }
            if (type == StateMachineParameterType.Int)
                EditorGUILayout.LabelField("有效范围：−16,777,216 至 16,777,216", EditorStyles.miniLabel);
            if (!valid)
            {
                EditorGUILayout.HelpBox($"{label} {token} 不符合 {type} 类型。", MessageType.Warning);
                if (GUILayout.Button($"将{label}重置为 0"))
                {
                    WriteNumber(owner, key, type, 0);
                    _dirty = true;
                }
            }
        }

        private static void WriteNumber(JObject owner, string key, StateMachineParameterType type, double value)
        {
            owner[key] = type == StateMachineParameterType.Float ? new JValue((float)value) : new JValue((int)value);
        }

        private void DrawTransitionParameterCondition(JObject transition)
        {
            var binding = CurrentBinding();
            var parameters = (_character["parameters"] as JArray)?.OfType<JObject>().ToArray();
            if (binding == null || parameters == null || parameters.Length == 0) return;
            var conditions = binding.GetValue("Conditions", StringComparison.OrdinalIgnoreCase) as JArray;
            var key = (string)transition["conditionKey"];
            var condition = conditions?.OfType<JObject>().FirstOrDefault(item =>
                (string)item.GetValue("Key", StringComparison.OrdinalIgnoreCase) == key);
            var expression = condition?.GetValue("Expression", StringComparison.OrdinalIgnoreCase) as JObject;
            if (expression != null)
            {
                if (DrawConditionParameterFields(expression, parameters, 0))
                    _bindingJson = binding.ToString(Formatting.Indented);
            }
            else if (string.IsNullOrEmpty(key) && GUILayout.Button("新建参数条件"))
            {
                if (conditions == null) binding["Conditions"] = conditions = new JArray();
                var used = new HashSet<string>(CharacterConditionKeys(_character, binding), StringComparer.Ordinal);
                var index = 1;
                do { key = "param.condition." + index++; } while (used.Contains(key));
                conditions.Add(new JObject { ["Key"] = key, ["Expression"] = new JObject
                    { ["ParameterId"] = (int)parameters[0]["id"], ["Comparison"] = "eq", ["Value"] = 0 } });
                transition["conditionKey"] = key;
                _bindingJson = binding.ToString(Formatting.Indented);
                _dirty = true;
            }
        }

        private bool DrawConditionParameterFields(JObject expression, JObject[] parameters, int depth)
        {
            if (depth > 8) return false;
            bool edited = false;
            foreach (var group in new[] { "All", "Any" })
                if (expression.GetValue(group, StringComparison.OrdinalIgnoreCase) is JArray children)
                    foreach (var child in children.OfType<JObject>())
                        edited |= DrawConditionParameterFields(child, parameters, depth + 1);
            if (expression.GetValue("Not", StringComparison.OrdinalIgnoreCase) is JObject negated)
                edited |= DrawConditionParameterFields(negated, parameters, depth + 1);

            var idField = expression.Property("ParameterId", StringComparison.OrdinalIgnoreCase);
            if (idField?.Value.Type != JTokenType.Integer || (int)idField.Value == 0) return edited;
            EditorGUI.BeginChangeCheck();
            var current = Array.FindIndex(parameters, parameter => (int)parameter["id"] == (int)idField.Value);
            var selected = EditorGUILayout.Popup("条件参数", current, parameters.Select(parameter =>
                $"{(string)parameter["name"]}  (#{(int)parameter["id"]}, {ReadParameterType(parameter)})").ToArray());
            if (EditorGUI.EndChangeCheck() && selected >= 0) { idField.Value = parameters[selected]["id"].DeepClone(); edited = true; }
            if (selected >= 0)
            {
                var type = ReadParameterType(parameters[selected]);
                var comparisonKey = expression.Property("Comparison", StringComparison.OrdinalIgnoreCase)?.Name ?? "Comparison";
                var comparison = (string)expression[comparisonKey] ?? "eq";
                var choices = ParameterComparisons.Where(choice => StateMachineParameterDefinition.AcceptsComparison(type, choice)).ToArray();
                EditorGUI.BeginChangeCheck();
                var updated = EditorGUILayout.Popup("比较", Array.IndexOf(choices, comparison), choices);
                if (EditorGUI.EndChangeCheck() && updated >= 0) { expression[comparisonKey] = choices[updated]; edited = true; }
                var valueKey = expression.Property("Value", StringComparison.OrdinalIgnoreCase)?.Name ?? "Value";
                var previous = expression[valueKey];
                DrawTypedNumber(expression, valueKey, "比较值", type);
                edited |= !ReferenceEquals(previous, expression[valueKey]);
            }
            if (edited) _dirty = true;
            return edited;
        }

        internal static int ParameterOperationMask(JArray operations)
        {
            int mask = 0;
            if (operations == null) return mask;
            foreach (var value in operations)
            {
                int index = OperationIndex(value);
                if (index >= 0) mask |= 1 << index;
            }
            return mask;
        }

        internal static JArray WithParameterOperationMask(JArray operations, int mask)
        {
            var result = (JArray)operations?.DeepClone() ?? new JArray();
            for (int index = result.Count - 1; index >= 0; index--)
            {
                int operation = OperationIndex(result[index]);
                if (operation >= 0 && (mask & (1 << operation)) == 0) result.RemoveAt(index);
            }
            var retained = ParameterOperationMask(result);
            for (int index = 0; index < ParameterOperations.Length; index++)
                if (((mask & ~retained) & (1 << index)) != 0) result.Add((int)ParameterOperations[index]);
            return result;
        }

        private static int OperationIndex(JToken value) => value.Type == JTokenType.Integer
            ? Array.FindIndex(ParameterOperations, operation => (int)operation == (long)value) : -1;

        private static string OperationCaption(JToken value)
        {
            int index = OperationIndex(value);
            return index >= 0 ? ParameterOperationNames[index] : $"未知 ({value})";
        }

        private static string OperationName(ModifierOp operation) => operation switch
        {
            ModifierOp.Add => "加法",
            ModifierOp.Mul => "乘法",
            ModifierOp.Override => "覆盖",
            ModifierOp.PercentAdd => "百分比加成",
            _ => operation.ToString()
        };

        private JObject CurrentBinding()
        {
            if (_parsedBindingSource == _bindingJson) return _parsedBinding;
            _parsedBindingSource = _bindingJson;
            try { _parsedBinding = JObject.Parse(_bindingJson ?? ""); }
            catch (JsonException) { _parsedBinding = null; }
            return _parsedBinding;
        }

        private static readonly string[] DefaultCharacterConditionKeys = MobaCharacterHfsmProfile.CreateGenericDefinition().Machines
            .SelectMany(machine => machine.Transitions).Select(transition => transition.ConditionKey)
            .Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).ToArray();

        private static IEnumerable<string> UsedConditionKeys(JObject character) =>
            (character["machines"] as JArray ?? new JArray()).SelectMany(machine => machine["transitions"] as JArray ?? new JArray())
                .Select(transition => (string)transition["conditionKey"]).Where(key => !string.IsNullOrWhiteSpace(key));

        internal static IEnumerable<string> CharacterConditionKeys(JObject character, JObject binding)
        {
            var declared = (binding?.GetValue("Conditions", StringComparison.OrdinalIgnoreCase) as JArray)?.OfType<JObject>()
                .Select(item => (string)item.GetValue("Key", StringComparison.OrdinalIgnoreCase)) ?? Enumerable.Empty<string>();
            var definition = new StateMachineDefinition();
            foreach (var parameter in (character["parameters"] as JArray ?? new JArray()).OfType<JObject>())
                definition.Parameters.Add(new StateMachineParameterDefinition { Id = (int?)parameter["id"] ?? 0 });
            return DefaultCharacterConditionKeys.Concat(UsedConditionKeys(character)
                .Where(key => MobaCharacterHfsmProfile.IsSupportedConditionKey(definition, key))).Concat(declared);
        }

        internal static int InlineParameterReferences(JObject character, int id)
        {
            if (id <= 0) return 0;
            var definition = new StateMachineDefinition();
            definition.Parameters.Add(new StateMachineParameterDefinition { Id = id });
            return UsedConditionKeys(character).Count(key => key.StartsWith("parameter.", StringComparison.Ordinal) &&
                MobaCharacterHfsmProfile.IsSupportedConditionKey(definition, key));
        }

        internal static int BindingParameterReferences(JObject binding, int id)
        {
            if (binding == null || id <= 0) return 0;
            return new[] { "$.Conditions..ParameterId", "$.Casts..SourceParameterId", "$.Casts..TargetParameterId" }
                .Sum(path => binding.SelectTokens(path).Count(value => value.Type == JTokenType.Integer && (long)value == id));
        }

        private void ReferenceField(JObject obj, string key, string label, IEnumerable<string> candidates, string emptyLabel)
        {
            var value = (string)obj[key] ?? "";
            var values = new[] { "" }.Concat(candidates.Where(candidate => !string.IsNullOrWhiteSpace(candidate))
                .Distinct(StringComparer.Ordinal)).ToList();
            var captions = values.Select(candidate => candidate.Length == 0 ? emptyLabel : candidate).ToList();
            int index = values.IndexOf(value);
            if (index < 0)
            {
                index = values.Count;
                values.Add(value);
                captions.Add(value + "（未找到）");
            }
            int next = EditorGUILayout.Popup(label, index, captions.ToArray());
            if (next == index || next < 0) return;
            obj[key] = values[next];
            _dirty = true;
        }

        private static string UnusedId(JArray rows, string prefix)
        {
            var ids = new HashSet<string>(rows.Select(row => (string)row["id"]), StringComparer.Ordinal);
            int index = rows.Count;
            while (ids.Contains(prefix + index)) index++;
            return prefix + index;
        }

        private static string TransitionCaption(JObject transition)
        {
            string Endpoint(string key) => (string)transition[key] is string value && value.Length > 0 ? value : "未选择";
            return ((bool?)transition["fromAnyState"] == true ? "任意状态" : Endpoint("fromStateId")) + " → " +
                   ((bool?)transition["exitMachine"] == true ? "退出本机" : Endpoint("toStateId"));
        }

        private static bool DrawSectionHeader(string title, string addHint)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(title, MobaWorkbenchStyle.Title);
                return MobaWorkbenchStyle.Button("+", addHint, false, GUILayout.Width(24f));
            }
        }

        private static void DrawWorkspaceHeading(string title, string subtitle)
        {
            EditorGUILayout.Space(4f);
            SirenixEditorGUI.Title(title, subtitle, TextAlignment.Left, true, true);
            EditorGUILayout.Space(4f);
        }

        private static void DrawInspectorCard(string title, Action draw)
        {
            SirenixEditorGUI.BeginToolbarBox(title, false);
            try { draw(); }
            finally { SirenixEditorGUI.EndToolbarBox(); }
        }

        private bool DrawNavigationRow(string caption, bool selected, string detail = null, bool inspector = false)
        {
            var style = selected || detail != null ? (_navigationTitle ??= WrappedLabel(EditorStyles.boldLabel))
                : (_navigationLabel ??= WrappedLabel(EditorStyles.label));
            var detailStyle = _navigationDetail ??= WrappedLabel(EditorStyles.miniLabel);
            var textWidth = Mathf.Max(1f, (inspector ? InspectorWidth : NavigationWidth) - (inspector ? 56f : 42f));
            var captionHeight = Mathf.Max(18f, style.CalcHeight(new GUIContent(caption), textWidth));
            var detailHeight = detail == null ? 0f : Mathf.Max(15f, detailStyle.CalcHeight(new GUIContent(detail), textWidth));
            var row = GUILayoutUtility.GetRect(0f, captionHeight + detailHeight + 6f, GUILayout.ExpandWidth(true));
            var tooltip = detail == null ? caption : caption + "\n" + detail;
            var changed = GUI.Toggle(row, selected, new GUIContent("", tooltip), GUIStyle.none) != selected;
            if (Event.current.type != EventType.Repaint) return changed;

            bool dark = EditorGUIUtility.isProSkin;
            bool hovered = row.Contains(Event.current.mousePosition);
            if (selected || hovered || detail != null)
            {
                var background = selected
                    ? (dark ? new Color(0.16f, 0.27f, 0.37f) : new Color(0.68f, 0.82f, 0.95f))
                    : new Color(dark ? 1f : 0f, dark ? 1f : 0f, dark ? 1f : 0f, hovered ? 0.085f : 0.04f);
                EditorGUI.DrawRect(row, background);
            }
            if (selected) EditorGUI.DrawRect(new Rect(row.x, row.y, 3f, row.height), new Color(0.31f, 0.68f, 0.94f));
            var label = new Rect(row.x + 9f, row.y + 3f, Mathf.Min(textWidth, Mathf.Max(0f, row.width - 15f)), captionHeight);
            GUI.Label(label, caption, style);
            if (detail != null)
            {
                label.y += captionHeight;
                label.height = detailHeight;
                GUI.Label(label, detail, detailStyle);
            }
            return changed;
        }

        private static GUIStyle WrappedLabel(GUIStyle template) => new GUIStyle(template)
        {
            fixedHeight = 0f, wordWrap = true, clipping = TextClipping.Clip,
        };
    }
}
#endif
