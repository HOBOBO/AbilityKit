#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Demo.Moba.Editor;
using AbilityKit.HFSM.Definition;
using AbilityKit.HFSM.Editor.RuntimeMonitor;
using AbilityKit.HFSM.Visualization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sirenix.Utilities.Editor;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    public static class MobaStateMachinePublisher
    {
        public const string SourceFolder =
            "Packages/com.abilitykit.demo.moba.view.runtime/Configs/MobaStateMachineAuthoring";
        private const string UnityFolder =
            "Packages/com.abilitykit.demo.moba.view.runtime/Resources/moba";
        private const string ConsoleFolder = "../src/AbilityKit.Demo.Moba.Console/Configs/moba";
        private const string ConsoleLubanFolder = "../src/AbilityKit.Demo.Moba.Console/Configs/luban/moba";
        private const string ActorStateMachinesName = "actor_state_machines";
        private const string RetiredFileName = "character_hfsm.json";
        private static readonly string[] PublicationFolders = { UnityFolder, ConsoleFolder, ConsoleLubanFolder };

        public static string[] CharacterProfileNames()
        {
            var sourceFolder = ProjectPath(SourceFolder);
            return Directory.GetFiles(sourceFolder, "character_hfsm*.json")
                .Select(path => Path.GetFileNameWithoutExtension(path))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }

        private static string[] SourceNames() => CharacterProfileNames()
            .Concat(new[] { ActorStateMachinesName, "character_bindings", "actor_state_presentations" })
            .ToArray();

        public static string SourcePath(string name) => ProjectPath(SourceFolder + "/" + name + ".json");

        private static string ProjectPath(string relative) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", relative));

        /// <summary>
        /// 校验并发布磁盘上的状态机源文件，供交互发布和既有批处理复用。
        /// </summary>
        public static void Publish()
        {
            var (names, documents) = ReadValidatedSources();
            for (var i = 0; i < names.Length; i++)
            {
                var name = names[i];
                foreach (var folder in PublicationFolders)
                    WriteIfChanged(ProjectPath(folder + "/" + name + ".json"), documents[i]);
            }
            foreach (var folder in PublicationFolders)
            {
                var retired = ProjectPath(folder + "/" + RetiredFileName);
                if (File.Exists(retired)) File.Delete(retired);
                if (File.Exists(retired + ".meta")) File.Delete(retired + ".meta");
            }
            AssetDatabase.Refresh();
            Debug.Log("MOBA 状态机已发布到 Unity 和 Console。");
        }

        /// <summary>
        /// 只读校验磁盘源文件及三个发布目录内的 JSON 内容一致性。
        /// </summary>
        public static void Check()
        {
            foreach (var name in SourceNames())
            {
                var json = File.ReadAllText(SourcePath(name));
                Validate(name, json);
                var expected = JToken.Parse(json);
                foreach (var path in PublicationFolders)
                {
                    var target = ProjectPath(path + "/" + name + ".json");
                    if (!File.Exists(target) || !JToken.DeepEquals(expected, JToken.Parse(File.ReadAllText(target))))
                        throw new InvalidOperationException($"状态机发布产物与源文件不一致：{target}");
                }
            }
            Debug.Log("MOBA 状态机源文件与两端发布产物一致。");
        }

        private static (string[] Names, string[] Documents) ReadValidatedSources()
        {
            var names = SourceNames();
            var documents = names.Select(name => File.ReadAllText(SourcePath(name))).ToArray();
            for (var index = 0; index < names.Length; index++)
                Validate(names[index], documents[index]);
            return (names, documents);
        }

        internal static string BuildPublishPreview()
        {
            var (names, documents) = ReadValidatedSources();
            var targets = new List<string>();
            foreach (var folder in PublicationFolders)
            {
                var create = 0;
                var update = 0;
                for (var index = 0; index < names.Length; index++)
                {
                    var target = ProjectPath(folder + "/" + names[index] + ".json");
                    if (!File.Exists(target)) create++;
                    else if (File.ReadAllText(target) != documents[index]) update++;
                }

                var retired = ProjectPath(folder + "/" + RetiredFileName);
                var remove = (File.Exists(retired) ? 1 : 0) + (File.Exists(retired + ".meta") ? 1 : 0);
                targets.Add($"{folder}\n  新建 {create}，覆盖 {update}，清理 {remove}");
            }

            return $"已校验 {names.Length} 个已保存的源文件：\n{SourceFolder}\n\n" +
                string.Join("\n", targets) + $"\n\n仅清理旧版 {RetiredFileName} 及其 .meta。发布不是事务，失败时请用版本控制核对产物。";
        }

        public static void Validate(string name, string json, string bindingsJson = null)
        {
            if (name == "actor_state_presentations")
            {
                var profiles = JArray.Parse(File.ReadAllText(SourcePath(ActorStateMachinesName)));
                foreach (var entry in AbilityKit.Demo.Moba.Share.ActorStatePresentationBinding.Load(json))
                {
                    var profile = profiles.OfType<JObject>().SingleOrDefault(p => (string)p["id"] == entry.ProfileId);
                    if (profile == null || !profile["states"].Any(s => (string)s["id"] == entry.StatePath.TrimStart('/')))
                        throw new InvalidOperationException("Actor presentation references an unknown profile/state.");
                }
                return;
            }
            if (name == "character_bindings")
            {
                var declarations = JsonConvert.DeserializeObject<MobaCharacterBindings[]>(json) ?? Array.Empty<MobaCharacterBindings>();
                var profiles = CharacterProfileNames();
                var ids = new HashSet<string>(profiles.Select(profile => DefinitionJson.Load(File.ReadAllText(SourcePath(profile))).DefinitionId), StringComparer.Ordinal);
                if (declarations.Any(item => item == null || !ids.Contains(item.DefinitionId)) ||
                    declarations.Length != ids.Count ||
                    declarations.Select(item => item.DefinitionId).Distinct(StringComparer.Ordinal).Count() != ids.Count)
                    throw new InvalidOperationException("Every character definition must have exactly one binding declaration.");
                foreach (var profile in profiles) Validate(profile, File.ReadAllText(SourcePath(profile)), json);
                return;
            }
            if (name.StartsWith("character_hfsm", StringComparison.Ordinal))
            {
                var definition = MobaCharacterBindings.Load(DefinitionJson.Load(json), new AuthoringTextLoader(bindingsJson));
                var expectedId = ExpectedDefinitionId(name);
                if (!string.Equals(definition.DefinitionId, expectedId, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Character HFSM '{name}' must use definitionId '{expectedId}'.");
                if (name == "character_hfsm_default" && definition.DefinitionId != MobaCharacterHfsmProfile.Id)
                    throw new InvalidOperationException("角色 HFSM definitionId 与运行时不一致。");
                foreach (var machine in definition.Machines)
                    foreach (var state in machine.States)
                    {
                        ValidateStateActions(state.Id, state.LogicEntryActionKeys);
                        ValidateStateActions(state.Id, state.LogicExitActionKeys);
                    }
                foreach (var machine in definition.Machines)
                    foreach (var transition in machine.Transitions)
                        if (!string.IsNullOrEmpty(transition.ConditionKey) &&
                            !MobaCharacterHfsmProfile.IsSupportedConditionKey(definition, transition.ConditionKey))
                            throw new InvalidOperationException($"角色 HFSM 未注册条件：{transition.ConditionKey}");
            }
            else if (name == "actor_state_machines")
            {
                var catalog = new MobaActorStateMachineProfileCatalog();
                try
                {
                    if (MobaActorStateMachineProfileJsonLoader.LoadJson(json, catalog) == 0)
                        throw new InvalidOperationException("投射物状态机列表为空。");
                }
                finally { catalog.Dispose(); }
            }
            else throw new ArgumentException("Unknown state machine source", nameof(name));
        }

        private sealed class AuthoringTextLoader : AbilityKit.Ability.Config.ITextAssetLoader
        {
            private readonly string _bindingsJson;
            public AuthoringTextLoader(string bindingsJson = null) => _bindingsJson = bindingsJson;
            public bool TryLoadBytes(string path, out byte[] bytes) { bytes = null; return false; }
            public bool TryLoadText(string path, out string text)
            {
                if (path == MobaCharacterBindings.ResourcePath && _bindingsJson != null)
                { text = _bindingsJson; return true; }
                var file = SourcePath(Path.GetFileName(path));
                text = File.Exists(file) ? File.ReadAllText(file) : null;
                return text != null;
            }
        }

        private static string ExpectedDefinitionId(string name)
        {
            if (name == "character_hfsm_default") return MobaCharacterHfsmProfile.Id;
            const string prefix = "character_hfsm_";
            if (name.StartsWith(prefix, StringComparison.Ordinal) &&
                int.TryParse(name.Substring(prefix.Length), out var heroId) && heroId > 0)
                return MobaCharacterHfsmProfile.HeroDefinitionId(heroId);
            throw new InvalidOperationException($"Unsupported character HFSM source name '{name}'.");
        }

        private static void ValidateStateActions(string stateId, List<string> keys)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in keys ?? new List<string>())
            {
                if (!MobaCharacterHfsmProfile.IsSupportedStateActionKey(key))
                    throw new InvalidOperationException($"HFSM state '{stateId}' has unsupported logic action '{key}'.");
                if (!seen.Add(key))
                    throw new InvalidOperationException($"HFSM state '{stateId}' repeats logic action '{key}'.");
            }
        }

        private static void WriteIfChanged(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (!File.Exists(path) || File.ReadAllText(path) != text)
                File.WriteAllText(path, text);
        }
    }

    public sealed partial class MobaStateMachineAuthoringWindow : EditorWindow
    {
        private string[] _characterNames = Array.Empty<string>();
        private string _activeCharacterName = "character_hfsm_default";
        private int _kind;
        private int _profile;
        private int _newHeroId;
        private int _selectedState = -1;
        private int _selectedTransition = -1;
        private readonly List<JObject> _nested = new List<JObject>();
        private JObject _character;
        private JArray _actors;
        private JArray _characterBindings;
        private string _bindingJson;
        private bool _showBindings;
        private Vector2 _scroll;
        private bool _dirty;
        private HfsmDefinitionCanvas _characterCanvas = new HfsmDefinitionCanvas();
        [SerializeField] private bool _focusCharacterState;
        private HfsmGraphLayoutAsset _characterLayout;
        private bool _showAnimationDuration;
        private JObject _animationTransition;
        private ILookup<int, JObject> _animationsByModel;
        private string _animationCatalogError;
        private int _animationModelId;
        private int _animationActionIndex;

        [MenuItem("Window/AbilityKit/MOBA 状态机编辑器")]
        public static void Open()
        {
            var window = GetWindow<MobaStateMachineAuthoringWindow>();
            window.titleContent = new GUIContent("MOBA 状态机");
            window.minSize = new Vector2(780, 550);
            window.Show();
        }

        internal static void OpenCharacterState(string profile, string statePath)
        {
            Open();
            var window = GetWindow<MobaStateMachineAuthoringWindow>();
            if (!window._characterNames.Contains(profile, StringComparer.Ordinal))
            {
                window.ShowNotification(new GUIContent("找不到该已发布 HFSM 对应的编辑源。"));
                return;
            }
            if (window._activeCharacterName != profile)
            {
                if (window._dirty)
                {
                    window.ShowNotification(new GUIContent("请先处理当前 HFSM 的未保存修改，再跳转。"));
                    return;
                }
                window._activeCharacterName = profile;
                window.Reload();
            }
            window._kind = 0;
            window._characterTab = 0;
            window._nested.Clear();
            window._characterTrail.Clear();
            window.SelectCharacterItem();
            if (!string.IsNullOrEmpty(statePath))
            {
                var definition = DefinitionJson.Load(window._character.ToString());
                if (MobaTimelineCastBindings.TryFindState(definition, statePath, out var machine, out var state))
                {
                    window._profile = definition.Machines.IndexOf(machine);
                    window.SelectCharacterItem(state: machine.States.IndexOf(state));
                    window._characterCanvas.Fit();
                }
                else window.ShowNotification(new GUIContent("当前 HFSM 编辑源没有该发布状态。"));
            }
            window.Focus();
            window.Repaint();
        }

        private void OnEnable() => Reload();

        private static void ConfirmPublish()
        {
            var preview = MobaStateMachinePublisher.BuildPublishPreview();
            if (EditorUtility.DisplayDialog("发布 MOBA 状态机", preview, "确认发布", "取消"))
                MobaStateMachinePublisher.Publish();
        }

        private void Reload()
        {
            _publishedAnimationReferences = null;
            _animationTransition = null;
            _animationsByModel = null;
            _animationCatalogError = null;
            _characterNames = MobaStateMachinePublisher.CharacterProfileNames();
            if (!_characterNames.Contains(_activeCharacterName, StringComparer.Ordinal))
                _activeCharacterName = _characterNames.FirstOrDefault() ?? "character_hfsm_default";
            _character = JObject.Parse(File.ReadAllText(MobaStateMachinePublisher.SourcePath(_activeCharacterName)));
            ReloadCharacterLayout();
            _actors = JArray.Parse(File.ReadAllText(MobaStateMachinePublisher.SourcePath("actor_state_machines")));
            _characterBindings = JArray.Parse(File.ReadAllText(MobaStateMachinePublisher.SourcePath("character_bindings")));
            LoadSelectedBinding();
            _dirty = false;
            _selectedState = -1;
            _selectedTransition = -1;
            _nested.Clear();
            ResetCharacterWorkspace();
        }

        private void OnGUI()
        {
            using (new EditorGUILayout.VerticalScope(MobaWorkbenchStyle.Bar))
            {
                DrawAuthoringSource();
                DrawAuthoringCommands();
            }

            if (_character == null || _actors == null) return;
            if (_kind == 0) DrawCharacterWorkspace();
            else DrawActorWorkspace();
        }

        private void DrawAuthoringSource()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var next = GUILayout.Toolbar(_kind, new[] { "角色 HFSM", "投射物状态机" }, EditorStyles.toolbarButton,
                    GUILayout.Width(220));
                if (next != _kind)
                {
                    _kind = next;
                    _profile = 0;
                    _selectedState = _selectedTransition = -1;
                    _nested.Clear();
                    ResetCharacterWorkspace();
                }
                if (_kind == 0 && _characterNames.Length > 0)
                {
                    var activeIndex = Array.IndexOf(_characterNames, _activeCharacterName);
                    var selectedCharacter = EditorGUILayout.Popup(activeIndex,
                        _characterNames, EditorStyles.toolbarPopup, GUILayout.Width(210));
                    if (selectedCharacter != activeIndex)
                    {
                        if (_dirty) Save();
                        _activeCharacterName = _characterNames[selectedCharacter];
                        _character = JObject.Parse(File.ReadAllText(
                            MobaStateMachinePublisher.SourcePath(_activeCharacterName)));
                        ReloadCharacterLayout();
                        LoadSelectedBinding();
                        _profile = 0;
                        _selectedState = _selectedTransition = -1;
                        _nested.Clear();
                        ResetCharacterWorkspace();
                    }
                }
                GUILayout.FlexibleSpace();
                var status = _dirty ? "有未保存修改" : "源文件无未保存修改";
                GUILayout.Label(new GUIContent(status, "校验和发布读取磁盘上的源文件。"),
                    MobaWorkbenchStyle.Status(attention: _dirty), GUILayout.ExpandWidth(false));
            }
        }

        private void DrawAuthoringCommands()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (MobaWorkbenchStyle.Button("重新加载", "放弃当前未保存修改，重新读取源文件。")) Reload();
                if (MobaWorkbenchStyle.Button("保存源文件", "保存当前 HFSM 编辑源，不发布。", primary: true)) Save();
                if (MobaWorkbenchStyle.Button("校验", "只校验磁盘上的源文件和发布产物，不保存当前修改。"))
                    MobaStateMachinePublisher.Check();
                using (new EditorGUI.DisabledScope(_dirty))
                {
                    if (MobaWorkbenchStyle.Button("发布", "保存源文件后，预检并确认发布。"))
                        ConfirmPublish();
                }
                GUILayout.FlexibleSpace();
                if (_kind == 0 && MobaWorkbenchStyle.Button("角色动画同步", "打开当前角色的动作引用同步工具。"))
                {
                    if (_dirty) ShowNotification(new GUIContent("请先保存当前状态机修改，再扫描动画。"));
                    else
                    {
                        var suffix = _activeCharacterName.Substring("character_hfsm_".Length);
                        MobaCharacterAnimationSyncWindow.OpenForEntity(int.TryParse(suffix, out var entityCode) ? entityCode : 0);
                    }
                }
            }
        }

        private void DrawActorWorkspace()
        {
            EditorGUILayout.Space(6);
            var containers = _actors;
            if (GUILayout.Button("新增投射物配置"))
            {
                containers.Add(new JObject { ["id"] = "new_profile_" + containers.Count, ["startState"] = "",
                    ["states"] = new JArray(), ["transitions"] = new JArray() });
                _profile = containers.Count - 1;
                _nested.Clear();
                _selectedState = _selectedTransition = -1;
                _dirty = true;
            }
            if (containers.Count == 0) return;
            _profile = Mathf.Clamp(_profile, 0, containers.Count - 1);
            var names = containers.Select(item => (string)item["id"]).ToArray();
            var selected = EditorGUILayout.Popup("配置", _profile, names);
            if (selected != _profile)
            {
                _profile = selected;
                _nested.Clear();
                _selectedState = _selectedTransition = -1;
            }
            var container = _nested.Count > 0
                ? _nested[_nested.Count - 1]
                : (JObject)containers[_profile];
            if (_nested.Count > 0 && GUILayout.Button("返回上级状态机"))
            {
                _nested.RemoveAt(_nested.Count - 1);
                _selectedState = _selectedTransition = -1;
                container = _nested.Count > 0 ? _nested[_nested.Count - 1] : (JObject)containers[_profile];
            }
            if (_nested.Count == 0) StringField(container, "id", "配置 ID");
            StringField(container, "startState", "初始状态");

            var states = (JArray)container["states"];
            var transitions = (JArray)container["transitions"];
            DrawGraph(states, transitions);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawStateList(states);
                DrawTransitionList(transitions);
            }
            EditorGUILayout.EndScrollView();
        }

        private void CreateCharacterProfile()
        {
            if (_newHeroId <= 0)
            {
                EditorUtility.DisplayDialog("角色 HFSM", "请输入有效的英雄 ID。", "确定");
                return;
            }

            var name = "character_hfsm_" + _newHeroId;
            var path = MobaStateMachinePublisher.SourcePath(name);
            if (!File.Exists(path))
            {
                var definition = MobaCharacterHfsmProfile.CreateGenericDefinition();
                definition.DefinitionId = MobaCharacterHfsmProfile.HeroDefinitionId(_newHeroId);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, DefinitionJson.Save(definition));
                var binding = MobaCharacterBindings.For(definition);
                binding.DefinitionId = definition.DefinitionId;
                _characterBindings.Add(JObject.FromObject(binding));
                File.WriteAllText(MobaStateMachinePublisher.SourcePath("character_bindings"), _characterBindings.ToString(Formatting.Indented) + "\n");
            }

            AssetDatabase.Refresh();
            _activeCharacterName = name;
            Reload();
        }

        private string CharacterLayoutPath => MobaStateMachinePublisher.SourceFolder + "/" + _activeCharacterName + ".layout.asset";

        private void ReloadCharacterLayout()
        {
            _characterCanvas = new HfsmDefinitionCanvas();
            _characterLayout = AssetDatabase.LoadAssetAtPath<HfsmGraphLayoutAsset>(CharacterLayoutPath);
        }

        private void DrawCharacterGraph(string scope, string initialState, JArray states, JArray transitions)
        {
            if (string.IsNullOrEmpty(scope)) return;
            bool save = false;
            SirenixEditorGUI.BeginHorizontalToolbar(26f, 0);
            try
            {
                GUILayout.Space(5f);
                GUILayout.Label(new GUIContent(scope, $"{states.Count} 个状态  ·  {transitions.Count} 条转换"),
                    EditorStyles.boldLabel, GUILayout.MaxWidth(160f));
                GUILayout.FlexibleSpace();
                if (SirenixEditorGUI.ToolbarButton(new GUIContent("聚焦所选状态", "选中状态时只显示其入边和出边，不影响原始图和正式布局。"), _focusCharacterState))
                    _focusCharacterState = !_focusCharacterState;
                if (SirenixEditorGUI.ToolbarButton("适配本层", false))
                {
                    _characterCanvas.Fit();
                    Repaint();
                }
                using (new EditorGUI.DisabledScope(_dirty))
                    save = SirenixEditorGUI.ToolbarButton(new GUIContent("保存正式布局", "保存本层节点与连线。若定义有修改，请先保存源文件。"), false);
            }
            finally { SirenixEditorGUI.EndHorizontalToolbar(); }

            var snapshot = new FsmSnapshot();
            string StatePath(string stateId) => string.IsNullOrEmpty(stateId) ? null : scope + "/" + stateId;
            for (int index = 0; index < states.Count; index++)
            {
                var state = states[index];
                var id = (string)state["id"];
                var path = StatePath(id);
                if (path == null) continue;
                snapshot.states.Add(new StateNodeInfo { name = id, path = path, parentPath = scope,
                    isStateMachine = !string.IsNullOrEmpty((string)state["childMachineId"]) });
            }
            for (int index = 0; index < transitions.Count; index++)
            {
                var transition = transitions[index];
                bool any = (bool?)transition["fromAnyState"] ?? false;
                bool exit = (bool?)transition["exitMachine"] ?? false;
                snapshot.transitions.Add(new TransitionInfo
                {
                    machineId = scope,
                    transitionId = (string)transition["id"],
                    isFromAny = any,
                    fromPath = any ? null : StatePath((string)transition["fromStateId"]),
                    toPath = exit ? null : StatePath((string)transition["toStateId"]) ?? scope + "/",
                });
            }

            string selected = _selectedState >= 0 && _selectedState < states.Count ? StatePath((string)states[_selectedState]["id"]) : null;
            var bounds = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            _characterCanvas.Draw(bounds, snapshot, scope, _characterLayout, selected, _selectedTransition, _focusCharacterState,
                path => SelectCharacterItem(state: path == null ? -1 : states.ToList().FindIndex(state => StatePath((string)state["id"]) == path)),
                index => SelectCharacterItem(transition: index), Repaint, StatePath(initialState), hideUnrelatedEdges: _focusCharacterState);

            if (!save) return;
            var definition = DefinitionJson.Load(File.ReadAllText(MobaStateMachinePublisher.SourcePath(_activeCharacterName)));
            _characterCanvas.SaveLayout(CharacterLayoutPath, definition.DefinitionId, definition.ComputeDefinitionHash());
            _characterLayout = AssetDatabase.LoadAssetAtPath<HfsmGraphLayoutAsset>(CharacterLayoutPath);
        }

        private void DrawGraph(JArray states, JArray transitions)
        {
            var bounds = GUILayoutUtility.GetRect(100, 235, GUILayout.ExpandWidth(true));
            GUI.Box(bounds, GUIContent.none);
            var count = Mathf.Max(1, states.Count);
            var width = Mathf.Min(150, (bounds.width - 32) / count - 12);
            var rects = new Rect[states.Count];
            for (var i = 0; i < states.Count; i++)
            {
                var x = bounds.x + 16 + i * ((bounds.width - 32) / count);
                rects[i] = new Rect(x, bounds.y + 80, width, 52);
            }
            Handles.BeginGUI();
            foreach (JObject transition in transitions)
            {
                var from = IndexOf(states, (string)transition["fromStateId"] ?? (string)transition["from"]);
                var to = IndexOf(states, (string)transition["toStateId"] ?? (string)transition["to"]);
                if (from < 0 || to < 0) continue;
                var start = new Vector3(rects[from].center.x, rects[from].yMax, 0);
                var end = new Vector3(rects[to].center.x, rects[to].yMax, 0);
                if (from == to) end.x += 12;
                Handles.color = Color.gray;
                Handles.DrawBezier(start, end, start + Vector3.down * 70,
                    end + Vector3.down * 70, Color.gray, null, 2);
            }
            Handles.EndGUI();
            for (var i = 0; i < states.Count; i++)
                if (GUI.Button(rects[i], (string)states[i]["id"], i == _selectedState ? EditorStyles.miniButtonMid : GUI.skin.button))
                {
                    _selectedState = i;
                    _selectedTransition = -1;
                }
        }

        private static int IndexOf(JArray states, string id)
        {
            for (var i = 0; i < states.Count; i++)
                if ((string)states[i]["id"] == id) return i;
            return -1;
        }

        private void DrawStateList(JArray states)
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.MinWidth(320)))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("状态", EditorStyles.boldLabel);
                    if (GUILayout.Button("+", GUILayout.Width(28)))
                    {
                        var id = "new_state_" + states.Count;
                        states.Add(JObject.Parse("{\"id\":\"" + id + "\",\"kind\":\"actionState\",\"completionPolicy\":\"hold\",\"behaviorRoot\":{\"kind\":\"action\",\"type\":\"projectile.resume\"}}"));
                        _selectedState = states.Count - 1;
                        _dirty = true;
                    }
                }
                for (var i = 0; i < states.Count; i++)
                {
                    if (GUILayout.Button((string)states[i]["id"], i == _selectedState ? EditorStyles.miniButtonMid : EditorStyles.miniButton))
                        _selectedState = i;
                }
                if (_selectedState < 0 || _selectedState >= states.Count) return;
                var state = (JObject)states[_selectedState];
                StringField(state, "id", "状态 ID");
                var isMachine = (string)state["kind"] == "stateMachine";
                var nextKind = EditorGUILayout.Popup("节点类型", isMachine ? 1 : 0,
                    new[] { "动作状态", "子状态机" });
                if ((nextKind == 1) != isMachine)
                {
                    state["kind"] = nextKind == 1 ? "stateMachine" : "actionState";
                    if (nextKind == 1)
                    {
                        state.Remove("behaviorRoot");
                        state.Remove("completionPolicy");
                        state["startState"] = "";
                        state["states"] = new JArray();
                        state["transitions"] = new JArray();
                    }
                    else
                    {
                        state.Remove("states");
                        state.Remove("transitions");
                        state.Remove("startState");
                        state["completionPolicy"] = "hold";
                        state["behaviorRoot"] = NewBehavior("action");
                    }
                    _dirty = true;
                }
                BoolField(state, "needsExitTime", "等待退出");
                if ((string)state["kind"] == "actionState")
                {
                    StringField(state, "completionPolicy", "完成策略");
                    DrawBehavior((JObject)state["behaviorRoot"]);
                }
                else
                {
                    StringField(state, "startState", "子状态初始项");
                    BoolField(state, "rememberLastState", "记住上次状态");
                    if (GUILayout.Button("进入子状态机"))
                    {
                        _nested.Add(state);
                        _selectedState = _selectedTransition = -1;
                    }
                }
                if (GUILayout.Button("删除所选状态"))
                {
                    states.RemoveAt(_selectedState);
                    _selectedState = -1;
                    _dirty = true;
                }
            }
        }

        private void DrawBehavior(JObject behavior)
        {
            if (behavior == null) return;
            var kinds = new[] { "action", "condition", "delay", "sequence", "selector",
                "parallel", "invert", "repeat", "timeout" };
            var kind = (string)behavior["kind"] ?? "action";
            var index = Array.IndexOf(kinds, kind);
            var next = EditorGUILayout.Popup("行为类型", Math.Max(0, index), kinds);
            if (next != index)
            {
                var replacement = NewBehavior(kinds[next]);
                behavior.RemoveAll();
                foreach (var property in replacement.Properties().ToArray())
                    behavior.Add(property.Name, property.Value.DeepClone());
                kind = kinds[next];
                _dirty = true;
            }
            if (kind == "action")
            {
                StringField(behavior, "type", "动作");
                StringField(behavior, "argument", "参数");
            }
            else if (kind == "condition")
                StringField(behavior, "condition", "条件");
            else if (kind == "delay")
            {
                FloatField(behavior, "durationSeconds", "时长 (秒)");
                BoolField(behavior, "useUnscaledTime", "非缩放时间");
            }
            else if (kind == "sequence" || kind == "selector" || kind == "parallel")
            {
                if (kind == "parallel")
                {
                    StringField(behavior, "successPolicy", "成功策略");
                    StringField(behavior, "failurePolicy", "失败策略");
                }
                var children = (JArray)behavior["children"];
                for (var i = 0; i < children.Count; i++)
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        EditorGUILayout.LabelField("子行为 " + (i + 1), EditorStyles.boldLabel);
                        DrawBehavior((JObject)children[i]);
                        if (GUILayout.Button("删除子行为"))
                        {
                            children.RemoveAt(i);
                            _dirty = true;
                            i--;
                        }
                    }
                }
                if (GUILayout.Button("添加子行为"))
                {
                    children.Add(NewBehavior("action"));
                    _dirty = true;
                }
            }
            else
            {
                if (kind == "repeat") IntField(behavior, "repeatCount", "重复次数");
                if (kind == "timeout")
                {
                    FloatField(behavior, "durationSeconds", "超时 (秒)");
                    BoolField(behavior, "useUnscaledTime", "非缩放时间");
                }
                EditorGUILayout.LabelField("子行为", EditorStyles.boldLabel);
                DrawBehavior((JObject)behavior["child"]);
            }
        }

        private static JObject NewBehavior(string kind)
        {
            var behavior = new JObject { ["kind"] = kind };
            switch (kind)
            {
                case "action": behavior["type"] = "projectile.resume"; break;
                case "condition": behavior["condition"] = ""; break;
                case "delay": behavior["durationSeconds"] = 0.1f; break;
                case "sequence":
                case "selector":
                case "parallel": behavior["children"] = new JArray(NewBehavior("action")); break;
                case "invert":
                case "repeat":
                case "timeout": behavior["child"] = NewBehavior("action"); break;
            }
            if (kind == "repeat") behavior["repeatCount"] = 1;
            if (kind == "timeout") behavior["durationSeconds"] = 1f;
            return behavior;
        }

        private void DrawTransitionList(JArray transitions)
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.MinWidth(320)))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("转换", EditorStyles.boldLabel);
                    if (GUILayout.Button("+", GUILayout.Width(28)))
                    {
                        transitions.Add(JObject.Parse("{\"from\":\"\",\"to\":\"\",\"mode\":\"onSucceeded\"}"));
                        _selectedTransition = transitions.Count - 1;
                        _dirty = true;
                    }
                }
                for (var i = 0; i < transitions.Count; i++)
                {
                    var t = transitions[i];
                    var label = (string)t["from"] + " -> " +
                                (string)t["to"];
                    if (GUILayout.Button(label, i == _selectedTransition ? EditorStyles.miniButtonMid : EditorStyles.miniButton))
                        _selectedTransition = i;
                }
                if (_selectedTransition < 0 || _selectedTransition >= transitions.Count) return;
                var transition = (JObject)transitions[_selectedTransition];
                StringField(transition, "from", "源状态");
                StringField(transition, "to", "目标状态");
                StringField(transition, "mode", "触发模式");
                StringField(transition, "condition", "条件");
                IntField(transition, "priority", "优先级");
                if (GUILayout.Button("删除所选转换"))
                {
                    transitions.RemoveAt(_selectedTransition);
                    _selectedTransition = -1;
                    _dirty = true;
                }
            }
        }

        private void DrawAnimationDuration(JObject transition)
        {
            _showAnimationDuration = EditorGUILayout.Foldout(_showAnimationDuration, "从动作参考时长", true);
            if (!_showAnimationDuration) return;
            if (!MobaAnimationDuration.CanApplyTo(transition))
            {
                EditorGUILayout.HelpBox("只支持普通角色转换；Any State、强制转换、退出子机、硬控和生死转换不支持导入。", MessageType.Info);
                return;
            }

            var isNewTransition = !ReferenceEquals(_animationTransition, transition);
            var refresh = GUILayout.Button("刷新已发布动作目录");
            if (refresh || (_animationsByModel == null && _animationCatalogError == null)) LoadAnimationCatalog();
            if (isNewTransition || refresh)
            {
                _animationTransition = transition;
                _animationModelId = FindProfileModel();
                _animationActionIndex = 0;
            }
            if (_animationCatalogError != null)
            {
                EditorGUILayout.HelpBox(_animationCatalogError, MessageType.Warning);
                return;
            }
            if (_animationsByModel.Count == 0)
            {
                EditorGUILayout.HelpBox("没有已发布动作。请先在角色动画同步工具中导出并发布。", MessageType.Info);
                return;
            }

            var shared = _activeCharacterName == "character_hfsm_default";
            if (shared)
                EditorGUILayout.HelpBox("这是共享默认图。请显式选择参考模型；修改会影响使用该图的所有角色。", MessageType.Warning);

            var models = _animationsByModel.OrderBy(group => group.Key).Select(group => group.Key).Prepend(0).ToArray();
            var currentModel = Mathf.Max(0, Array.IndexOf(models, _animationModelId));
            var selectedModel = EditorGUILayout.Popup("参考模型", currentModel,
                models.Select(id => id == 0 ? "请选择模型" : $"模型 {id} · {_animationsByModel[id].Count()} 个动作").ToArray());
            if (selectedModel != currentModel)
            {
                _animationModelId = models[selectedModel];
                _animationActionIndex = 0;
            }
            if (selectedModel == 0) return;

            var actions = _animationsByModel[_animationModelId].ToArray();
            _animationActionIndex = EditorGUILayout.Popup("参考动作", _animationActionIndex,
                actions.Select(action => action.Value<string>("ActionKey")).Prepend("请选择动作").ToArray());
            if (_animationActionIndex == 0) return;
            var selectedAction = actions[_animationActionIndex - 1];
            if (GUILayout.Button("定位参考动作"))
                MobaCharacterAnimationSyncWindow.OpenForModel(_animationModelId, selectedAction.Value<string>("ActionKey"));
            if (!MobaAnimationDuration.TryCalculate(selectedAction, out var duration))
            {
                EditorGUILayout.HelpBox("此动作的素材帧数或帧率无效，不能导入。", MessageType.Warning);
                return;
            }

            var oldRaw = transition.Value<long>(MobaAnimationDuration.MinimumDurationField);
            var change = $"{MobaAnimationDuration.ToMilliseconds(oldRaw):F2} ms → {duration.Milliseconds:F2} ms";
            var timing = $"{selectedAction["FrameCount"]} 素材帧 / {selectedAction["FrameRate"]} FPS · {duration.Summary}";
            EditorGUILayout.LabelField("素材时长", timing, EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("转换最短激活时长", change);
            EditorGUILayout.HelpBox("参考逻辑帧向上取整，不是运行时帧数。素材时长不含播放速度、过渡或循环。", MessageType.Info);
            using (new EditorGUI.DisabledScope(oldRaw == duration.RawSeconds || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("导入到所选转换…") && EditorUtility.DisplayDialog("确认导入转换时长",
                        $"{_activeCharacterName} / {transition["id"]}\n{transition["fromStateId"]} → {transition["toStateId"]}\n" +
                        $"模型 {_animationModelId} / {selectedAction["ActionKey"]}\n{timing}\n{change}\n\n" +
                        (shared ? "此更改影响使用该默认图的所有角色。\n" : string.Empty) +
                        "只修改该转换的最短激活时长，需另行保存和发布。", "导入", "取消") &&
                    duration.TryApplyTo(transition)) _dirty = true;
            }
        }

        private static JArray ReadPublishedRows(string table)
        {
            var path = MobaExplainPublishedContent.Absolute(MobaExplainPublishedContent.PublishedPath(table));
            return JArray.Parse(File.ReadAllText(path));
        }

        private void LoadAnimationCatalog()
        {
            _animationCatalogError = null;
            try
            {
                _animationsByModel = ReadPublishedRows(MobaExplainPublishedContent.Luban + "model_animations")
                    .OfType<JObject>()
                    .Where(row => row.Value<int>("ModelId") > 0 && !string.IsNullOrWhiteSpace(row.Value<string>("ActionKey")))
                    .OrderBy(row => row.Value<string>("ActionKey"), StringComparer.Ordinal)
                    .ToLookup(row => row.Value<int>("ModelId"));
            }
            catch (Exception error)
            {
                _animationsByModel = null;
                _animationCatalogError = "无法读取已发布动作目录：" + error.Message;
            }
        }

        private int FindProfileModel()
        {
            const string prefix = "character_hfsm_";
            if (_animationsByModel == null || !_activeCharacterName.StartsWith(prefix, StringComparison.Ordinal) ||
                !int.TryParse(_activeCharacterName.Substring(prefix.Length), out var heroId)) return 0;
            try
            {
                var modelId = ReadPublishedRows(MobaExplainPublishedContent.Heroes).OfType<JObject>()
                    .FirstOrDefault(row => row.Value<int>("Id") == heroId)?.Value<int>("ModelId") ?? 0;
                return _animationsByModel.Contains(modelId) ? modelId : 0;
            }
            catch (Exception) { return 0; }
        }

        private void StringField(JObject obj, string key, string label)
        {
            var before = (string)obj[key] ?? string.Empty;
            var after = EditorGUILayout.TextField(label, before);
            if (after == before) return;
            obj[key] = after;
            _dirty = true;
        }

        private void StringListField(JObject obj, string key, string label, string placeholder)
        {
            var values = obj[key] as JArray ?? new JArray();
            var before = string.Join(",", values.Select(value => (string)value ?? string.Empty));
            var after = EditorGUILayout.TextField(new GUIContent(label, placeholder), before);
            if (after == before) return;
            obj[key] = new JArray(after.Split(',').Select(value => value.Trim())
                .Where(value => value.Length > 0));
            _dirty = true;
        }

        private void BoolField(JObject obj, string key, string label)
        {
            var before = (bool?)obj[key] ?? false;
            var after = EditorGUILayout.Toggle(label, before);
            if (after == before) return;
            obj[key] = after;
            _dirty = true;
        }

        private void IntField(JObject obj, string key, string label)
        {
            var before = (int?)obj[key] ?? 0;
            var after = EditorGUILayout.IntField(label, before);
            if (after == before) return;
            obj[key] = after;
            _dirty = true;
        }

        private void FloatField(JObject obj, string key, string label)
        {
            var before = (float?)obj[key] ?? 0;
            var after = EditorGUILayout.FloatField(label, before);
            if (Math.Abs(after - before) < 0.00001f) return;
            obj[key] = after;
            _dirty = true;
        }

        private void LoadSelectedBinding()
        {
            var id = (string)_character["definitionId"];
            var binding = _characterBindings.OfType<JObject>().SingleOrDefault(item => (string)item["DefinitionId"] == id);
            _bindingJson = (binding ?? JObject.FromObject(new MobaCharacterBindings { DefinitionId = id })).ToString(Formatting.Indented);
        }

        private void Save()
        {
            if (_character == null || _actors == null) return;
            var characterJson = _character.ToString(Formatting.Indented) + "\n";
            var actorJson = _actors.ToString(Formatting.Indented) + "\n";
            var binding = JObject.Parse(_bindingJson);
            var definition = DefinitionJson.Load(characterJson);
            binding.ToObject<MobaCharacterBindings>().Validate(definition);
            var pendingBindings = (JArray)_characterBindings.DeepClone();
            var old = pendingBindings.OfType<JObject>().SingleOrDefault(item =>
                (string)item["DefinitionId"] == definition.DefinitionId);
            if (old != null) old.Replace(binding); else pendingBindings.Add(binding);
            var bindingsJson = pendingBindings.ToString(Formatting.Indented) + "\n";
            MobaStateMachinePublisher.Validate(_activeCharacterName, characterJson, bindingsJson);
            MobaStateMachinePublisher.Validate("actor_state_machines", actorJson);
            File.WriteAllText(MobaStateMachinePublisher.SourcePath(_activeCharacterName), characterJson);
            File.WriteAllText(MobaStateMachinePublisher.SourcePath("actor_state_machines"), actorJson);
            File.WriteAllText(MobaStateMachinePublisher.SourcePath("character_bindings"), bindingsJson);
            _characterBindings = pendingBindings;
            _dirty = false;
            AssetDatabase.Refresh();
        }
    }
}
#endif
