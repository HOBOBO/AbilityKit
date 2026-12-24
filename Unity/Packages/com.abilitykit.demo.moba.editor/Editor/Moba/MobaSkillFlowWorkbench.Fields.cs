using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Editor.Utilities;
using AbilityKit.Ability.Editor.Windows;
using AbilityKit.Ability.Explain;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Runtime.Config.Plans;
using Sirenix.Utilities.Editor;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using UnityEngine.UIElements;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaSkillFlowWorkbench
    {
        private readonly Dictionary<SkillTimelinePhaseDef, string> _timelineCandidates = new Dictionary<SkillTimelinePhaseDef, string>();
        private SkillPhaseDef _inspectedPhase;
        private bool _showBasicFields;
        private bool _showTimelineFields;
        private bool _showTriggerFields;
        private Dictionary<int, (string Name, string Path)> _stageTriggerSources;
        [NonSerialized] private string _inspectedLogicJson;
        [NonSerialized] private SkillTimelinePhaseDTO _inspectedLogicTimeline;

        private void ReadInspectedLogic(TextAsset logic)
        {
            var json = logic.text;
            if (string.Equals(_inspectedLogicJson, json, StringComparison.Ordinal)) return;
            _inspectedLogicJson = json;
            try { _inspectedLogicTimeline = MobaActionTimelineCompiler.CompileLogicPhase(json); }
            catch (Exception) { _inspectedLogicTimeline = null; }
        }

        private void DrawInspector()
        {
            if (_inspector == null) return;
            SelectedStagePreview.Suspend();
            _inspector.Clear();
            _stageDetailSummary = null;
            _stageTriggerSources = null;
            var stage = _selected;
            if (stage == null)
            {
                _inspector.Add(Heading("阶段检视", 14));
                _inspector.Add(new HelpBox("从中栏选择一个阶段，查看配置与编辑入口。", HelpBoxMessageType.Info));
                return;
            }

            _inspector.scrollOffset = Vector2.zero;
            _inspector.Add(Heading($"{_selectedStageNumber}  {MobaExplainSkillFlowSection.PhaseLabel(stage.Phase.PhaseType)}", 14));
            _stageDetailSummary = LabelText(ReadStageSummary(stage));
            _inspector.Add(_stageDetailSummary);
            var controls = Row();
            AddStageButton(controls, "前移", stage.CanMove(-1), () => { if (stage.Move(_asset, -1)) Rebuild(); });
            AddStageButton(controls, "后移", stage.CanMove(1), () => { if (stage.Move(_asset, 1)) Rebuild(); });
            if (stage.CanAddChild) AddStageButton(controls, "+ 子阶段", true, () => ChoosePhase(stage));
            AddStageButton(controls, "删除…", true, () =>
            {
                if (EditorUtility.DisplayDialog("删除技能阶段", $"删除 {stage.Phase.DisplayTitle} 及其子阶段？", "删除", "取消") &&
                    stage.Remove(_asset)) SelectNewPhase(null);
            });
            _inspector.Add(controls);
            var externalTimeline = stage.Phase is SkillTimelinePhaseDef && TimelineIsExternal(StageBinding(stage));
            if (externalTimeline)
            {
                var preview = Panel(inset: true);
                preview.name = "skillflow-actioneditor-preview";
                _inspector.Add(preview);
                DrawBoundStageTimeline(preview, stage);
            }
            _inspector.Add(new IMGUIContainer(DrawStageFields));
            if (!externalTimeline && stage.Phase is SkillTimelinePhaseDef timeline)
                _inspector.Add(new IMGUIContainer(() => DrawTimelineHfsmRequests(timeline.Timeline, "当前内联打点")));
            var identity = new Foldout { text = "诊断标识", value = false };
            identity.Add(new TextField { isReadOnly = true, value = stage.Phase.PhaseId ?? string.Empty,
                label = "阶段 ID", tooltip = "供诊断、回放与深链定位。" });
            if (string.IsNullOrWhiteSpace(stage.Phase.PhaseId)) identity.Add(LabelText("旧配置没有稳定阶段 ID。"));
            _inspector.Add(identity);
        }

        private void AddStageButton(VisualElement controls, string label, bool available, Action action)
        {
            var button = new Button(() => Run(() => { RequireEdit(); action(); })) { text = label };
            button.SetEnabled(available && CanEdit);
            controls.Add(button);
        }

        private void DrawStageFields()
        {
            if (_serialized == null || _selected == null) return;
            _serialized.UpdateIfRequiredOrScript();
            var phase = _serialized.FindProperty(_selected.Path);
            if (phase == null || !ReferenceEquals(phase.managedReferenceValue, _selected.Phase))
            {
                if (Event.current.type == EventType.Layout) rootVisualElement.schedule.Execute(Rebuild);
                return;
            }

            using (new EditorGUI.DisabledScope(!CanEdit))
            {
                var timeline = _selected.Phase as SkillTimelinePhaseDef;
                var isAwaitEvent = _selected.Phase is SkillAwaitEventPhaseDef;
                var fields = DirectFields(phase).Where(field => field.name is not (nameof(SkillPhaseDef.PhaseId) or
                    nameof(SkillCompositePhaseDef.Children) or nameof(SkillRepeatPhaseDef.Phase) or
                    nameof(SkillTimelinePhaseDef.MobaLogicTimeline))).ToArray();
                var triggers = fields.Where(IsTriggerField).ToArray();
                var basic = fields.Where(field => field.name != nameof(SkillTimelinePhaseDef.Timeline) && !IsTriggerField(field)).ToArray();
                if (!ReferenceEquals(_inspectedPhase, _selected.Phase))
                {
                    _inspectedPhase = _selected.Phase;
                    _showBasicFields = timeline == null && triggers.Length == 0;
                    _showTimelineFields = _showTriggerFields = true;
                }

                if (timeline != null)
                {
                    var binding = phase.FindPropertyRelative(nameof(SkillTimelinePhaseDef.MobaLogicTimeline));
                    var fieldsRoot = phase.FindPropertyRelative(nameof(SkillTimelinePhaseDef.Timeline));
                    DrawStageGroup(ref _showTimelineFields, "时间轴 · " + TimelineMode(binding), () =>
                    {
                        if (binding != null) DrawLogicBinding(timeline, binding);
                        if (fieldsRoot != null) DrawTimelineFields(fieldsRoot, TimelineIsExternal(binding));
                    });
                }
                if (triggers.Length > 0)
                    DrawStageGroup(ref _showTriggerFields, $"Trigger · {triggers.Sum(field => field.arraySize)} 条引用", () =>
                    {
                        foreach (var field in triggers) DrawTriggerField(field);
                        if (GUILayout.Button(new GUIContent("新建调用规则…", FlowTriggerDraftTooltip)))
                            ShowNewFlowTriggerMenu();
                    });
                if (basic.Length > 0)
                    DrawStageGroup(ref _showBasicFields, "基础参数", () =>
                    {
                        foreach (var field in basic)
                        {
                            EditorGUILayout.PropertyField(field, includeChildren: true);
                            if (isAwaitEvent && field.name == nameof(SkillAwaitEventPhaseDef.EventId))
                            {
                                var hint = DescribeAwaitEventChannel(field.stringValue);
                                EditorGUILayout.HelpBox(hint.Text, hint.Severity);
                            }
                        }
                    });
                if (_serialized.ApplyModifiedProperties()) UpdateStatus();
            }
        }

        /// <summary>
        /// 根据实际发布声明提示等待通道，不把订阅映射、全局通道或未声明的前缀后缀当作发布证据。
        /// </summary>
        internal static (string Text, MessageType Severity) DescribeAwaitEventChannel(string eventName)
        {
            if (string.IsNullOrWhiteSpace(eventName))
                return ("请输入事件名。AwaitEvent 只监听 object 通道。", MessageType.Info);

            MobaTriggerEventCatalog.TryGetPublication(eventName, out var publication);
            return publication switch
            {
                MobaTriggerPublication.IncludesObject => ("可等待：生产者支持 object 通道。请核对过滤和捕获字段。", MessageType.Info),
                MobaTriggerPublication.TypedOnly => ("仅类型化发布：该生产者不会唤醒 AwaitEvent。", MessageType.Warning),
                _ => ("发布通道未知：仍可填写。请确认生产者会发布 object 载荷，并通过实际事件验证。", MessageType.Info),
            };
        }

        private static void DrawStageGroup(ref bool expanded, string title, Action draw)
        {
            SirenixEditorGUI.BeginBox();
            try
            {
                expanded = SirenixEditorGUI.Foldout(expanded, title);
                if (expanded) draw();
            }
            finally { SirenixEditorGUI.EndBox(); }
        }

        private static IEnumerable<SerializedProperty> DirectFields(SerializedProperty parent)
        {
            var field = parent.Copy();
            var end = parent.GetEndProperty();
            var enterChildren = true;
            while (field.NextVisible(enterChildren) && !SerializedProperty.EqualContents(field, end))
            {
                enterChildren = false;
                if (field.depth != parent.depth + 1) yield break;
                yield return field.Copy();
            }
        }

        private static bool IsTriggerField(SerializedProperty field) => field.isArray && field.name.EndsWith("TriggerIds", StringComparison.Ordinal);

        private static bool TimelineIsExternal(SerializedProperty binding) => binding != null &&
            (binding.objectReferenceValue != null || binding.objectReferenceInstanceIDValue != 0);

        internal static string TimelineMode(SerializedProperty binding) => !TimelineIsExternal(binding) ? "旧版内联" :
            binding.objectReferenceValue == null ? "逻辑导出丢失" : "ActionEditor 绑定";

        private void DrawLogicBinding(SkillTimelinePhaseDef timeline, SerializedProperty binding)
        {
            var current = binding.objectReferenceValue as TextAsset;
            using (new EditorGUI.DisabledScope(true)) EditorGUILayout.ObjectField("当前逻辑导出", current, typeof(TextAsset), false);
            if (TimelineIsExternal(binding))
            {
                var path = current != null ? AssetDatabase.GetAssetPath(current) : string.Empty;
                if (current == null)
                    SirenixEditorGUI.MessageBox("已绑定的逻辑导出找不到。请重新绑定，或解除绑定后编辑内联打点。", MessageType.Warning);
                else if (!path.EndsWith(MobaSkillFlowTimelineBinding.LogicSuffix, StringComparison.Ordinal))
                    SirenixEditorGUI.MessageBox("当前绑定不是逻辑导出。", MessageType.Warning);
                else
                {
                    var source = MobaSkillFlowTimelineBinding.SourcePathForLogic(path);
                    if (source == null || !File.Exists(Absolute(source))) EditorGUILayout.HelpBox("已绑定逻辑导出，但找不到 ActionEditor 源。", MessageType.Warning);
                    else if (GUILayout.Button("在 ActionEditor 编辑时长和打点")) OpenBoundTimeline(_selected, source, full: true);
                }
            }
            else SirenixEditorGUI.MessageBox("旧版内联时间轴。推荐保留原打点迁移到 ActionEditor，再从那里编辑。", MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("选择已有时间轴…")) Run(() => ChooseTimeline(timeline, GUILayoutUtility.GetLastRect()));
                if (!TimelineIsExternal(binding) && GUILayout.Button("迁移到 ActionEditor…")) Run(() => ConvertInlineTimeline(_selected));
            }
            if (!_timelineCandidates.TryGetValue(timeline, out var candidate)) return;
            EditorGUILayout.HelpBox("待绑定：" + candidate.Substring(MobaSkillFlowTimelineBinding.Folder.Length + 1) +
                "\n请在 ActionEditor 保存，然后回到这里检查双通道导出。", MessageType.Info);
            if (GUILayout.Button("打开候选时间轴")) OpenTimelineSource(candidate);
            if (GUILayout.Button("检查导出并确认绑定…")) Run(() => ReviewTimelineBinding(timeline, candidate));
        }

        private void ChooseTimeline(SkillTimelinePhaseDef timeline, Rect anchor)
        {
            var paths = AssetDatabase.FindAssets("t:TextAsset", new[] { MobaSkillFlowTimelineBinding.Folder })
                .Select(AssetDatabase.GUIDToAssetPath).Where(MobaSkillFlowTimelineBinding.IsSourcePath)
                .OrderBy(path => path, StringComparer.Ordinal).ToArray();
            var entries = paths.Select((path, index) => new MobaBattleScenarioConfigEntry(index,
                path.Substring(MobaSkillFlowTimelineBinding.Folder.Length + 1), MobaBattleScenarioConfigKind.Effect, "作者时间轴")).ToArray();
            new MobaBattleScenarioConfigDropdown(new AdvancedDropdownState(), "选择已有时间轴", entries, entry => Run(() =>
            {
                if (!CanEdit || !ReferenceEquals(_selected?.Phase, timeline)) return;
                var source = paths[entry.Id];
                MobaSkillFlowTimelineBinding.ValidateSource(Absolute(source));
                _timelineCandidates[timeline] = source;
                OpenTimelineSource(source);
                Repaint();
            })).Show(anchor);
        }

        private void ConvertInlineTimeline(MobaSkillFlowStructure stage)
        {
            RequireEdit();
            if (!(stage?.Phase is SkillTimelinePhaseDef timeline) || !ReferenceEquals(stage, _selected) &&
                !ReferenceEquals(stage, _mainTimelineStage)) return;
            _serialized.UpdateIfRequiredOrScript();
            var phase = _serialized.FindProperty(stage.Path);
            if (InlineTimelineProperty(phase) == null || !ReferenceEquals(phase.managedReferenceValue, timeline)) return;
            if (!EditorUtility.DisplayDialog("迁移到 ActionEditor", "复制现有时长和打点，校验双通道导出后绑定本阶段。" +
                    "前摇、恢复段等阶段策略保留在 SkillFlow；不会自动保存或发布 Flow。",
                    "迁移并打开", "取消")) return;
            var (source, logic) = MobaSkillFlowTimelineBinding.CreateBoundTimeline(_flowId, timeline.Timeline);
            if (!MobaSkillFlowTimelineBinding.ApplyBinding(_serialized, stage.Path, timeline, logic))
                throw new InvalidOperationException("阶段位置已改变；已生成时间轴，请重新选择阶段绑定。");
            _timelineCandidates.Remove(timeline);
            Rebuild();
            SetMessage("已等价迁移并绑定 ActionEditor 时间轴；Flow 尚未保存或发布。");
            OpenTimelineSource(source);
        }

        private static void OpenTimelineSource(string source) =>
            MobaExplainWorkbenchTools.Navigate(MobaExplainWorkbenchTools.Route("timeline", source));

        private void ReviewTimelineBinding(SkillTimelinePhaseDef timeline, string source)
        {
            RequireEdit();
            var stagePath = _selected.Path;
            var logicPath = MobaSkillFlowTimelineBinding.PairedPath(source, MobaSkillFlowTimelineBinding.LogicSuffix);
            var compiled = MobaSkillFlowTimelineBinding.ReadExport(Absolute(source));
            var changes = MobaSkillFlowTimelineBinding.DescribeChange(timeline.ToDto().Timeline, compiled);
            if (!EditorUtility.DisplayDialog("确认绑定时间轴",
                    $"Flow #{_flowId} / {timeline.DisplayTitle}\n{Path.GetFileName(source)}\n\n{changes}\n\n" +
                    "只改当前阶段的逻辑导出引用，保留阶段策略；仍需保存并发布 Flow。", "绑定", "取消")) return;

            AssetDatabase.ImportAsset(logicPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            var logic = AssetDatabase.LoadAssetAtPath<TextAsset>(logicPath);
            if (logic == null) throw new InvalidDataException("无法导入已检查的逻辑导出。");
            if (!ReferenceEquals(_selected?.Phase, timeline)) throw new InvalidOperationException("当前阶段已变更，请重新确认绑定。");
            if (MobaSkillFlowTimelineBinding.ApplyBinding(_serialized, stagePath, timeline, logic) || timeline.MobaLogicTimeline == logic)
            {
                _timelineCandidates.Remove(timeline);
                rootVisualElement.schedule.Execute(Rebuild);
                SetMessage("逻辑导出已绑定到当前阶段；请保存并发布 Flow。");
            }
            else throw new InvalidOperationException("阶段位置已变更，请重新选择阶段并确认。");
        }

        internal static IEnumerable<SerializedProperty> TimelineFields(SerializedProperty timeline, bool external) =>
            DirectFields(timeline).Where(field => !external || field.name is not
                (nameof(SkillTimelinePhaseDTO.DurationMs) or nameof(SkillTimelinePhaseDTO.Events)));

        private static void DrawTimelineFields(SerializedProperty timeline, bool external)
        {
            GUILayout.Label(external ? "阶段策略 · 时长和打点由逻辑导出提供" : "内联时长和打点", EditorStyles.miniBoldLabel);
            foreach (var field in TimelineFields(timeline, external).OrderBy(field => field.name switch
                     { nameof(SkillTimelinePhaseDTO.DurationMs) => 0, nameof(SkillTimelinePhaseDTO.Events) => 1, _ => 2 }))
            {
                var label = field.name switch
                {
                    nameof(SkillTimelinePhaseDTO.DurationMs) => "时长（ms）",
                    nameof(SkillTimelinePhaseDTO.Events) => $"事件打点 · {field.arraySize} 条",
                    nameof(SkillTimelinePhaseDTO.RecoveryStartMs) => "恢复段起点（ms）",
                    nameof(SkillTimelinePhaseDTO.CastGateTagTemplateId) => "施法门禁标签 ID",
                    nameof(SkillTimelinePhaseDTO.CastGateEndMs) => "施法门禁结束（ms）",
                    nameof(SkillTimelinePhaseDTO.Windup) => "前摇压缩",
                    _ => field.displayName
                };
                EditorGUILayout.PropertyField(field, new GUIContent(label, field.tooltip), includeChildren: true);
                if (field.name == nameof(SkillTimelinePhaseDTO.Events) && !field.isExpanded && field.arraySize > 0)
                {
                    var points = Enumerable.Range(0, Math.Min(field.arraySize, 4)).Select(index =>
                    {
                        var point = field.GetArrayElementAtIndex(index);
                        var ms = point.FindPropertyRelative(nameof(SkillTimelineEventDTO.AtMs));
                        var effect = point.FindPropertyRelative(nameof(SkillTimelineEventDTO.EffectId));
                        return ms == null || effect == null ? $"第 {index + 1} 条打点不可读" : $"{ms.intValue} ms → 效果 #{effect.intValue}";
                    });
                    GUILayout.Label(string.Join("\n", points) + (field.arraySize > 4 ? "\n展开查看全部打点" : ""), EditorStyles.wordWrappedMiniLabel);
                }
            }
        }

        private void DrawTriggerField(SerializedProperty field)
        {
            var title = field.name switch
            {
                nameof(SkillWindowPhaseDef.OpenTriggerIds) => "窗口开启",
                nameof(SkillWindowPhaseDef.TickTriggerIds) => "窗口周期",
                nameof(SkillWindowPhaseDef.CloseTriggerIds) => "窗口关闭",
                _ => "规则执行"
            };
            GUILayout.Label(title, EditorStyles.miniBoldLabel);
            if (field.arraySize == 0) GUILayout.Label("未绑定 Trigger", EditorStyles.miniLabel);
            var sources = StageTriggerSources();
            var catalogUnavailable = !_content.TriggerPlansAvailable;
            for (var index = 0; index < field.arraySize; index++)
            {
                var id = field.GetArrayElementAtIndex(index).intValue;
                var row = DescribeTrigger(_content, sources, id, catalogUnavailable);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(row.Title, EditorStyles.wordWrappedMiniLabel);
                    if (row.Source != null && GUILayout.Button("编辑规则", GUILayout.ExpandWidth(false)))
                        MobaExplainWorkbenchTools.EditTrigger(id);
                    else if (row.Source == null && row.Rule != null && GUILayout.Button("查看规则", GUILayout.ExpandWidth(false)))
                        MobaExplainWorkbenchTools.Navigate(NavigationTarget.OpenFile(row.Rule));
                }
                if (row.Warning != null) SirenixEditorGUI.MessageBox(row.Warning, MessageType.Warning);
            }
            DrawTriggerPicker(field);
            EditorGUILayout.PropertyField(field, new GUIContent("编辑 ID / 顺序"), includeChildren: true);
        }

        private Dictionary<int, (string Name, string Path)> StageTriggerSources() => _stageTriggerSources ??= ReadStageTriggerSources();

        internal static Dictionary<int, (string Name, string Path)> ReadStageTriggerSources() =>
            MobaExplainWorkbenchTools.ReadTriggerModules()
                .Where(module => module.Asset?.Module?.Triggers != null)
                .SelectMany(module => module.Asset.Module.Triggers.Where(trigger => trigger != null && trigger.Id > 0)
                    .Select(trigger => (trigger.Id, trigger.Name, module.Path)))
                .GroupBy(entry => entry.Id).Where(group => group.Count() == 1)
                .ToDictionary(group => group.Key, group => (group.First().Name, group.First().Path));

        internal static (string Title, string Source, string Rule, string Warning) DescribeTrigger(MobaExplainPublishedContent content,
            IReadOnlyDictionary<int, (string Name, string Path)> sources, int id, bool catalogUnavailable)
        {
            var row = content.Find(Triggers, id);
            sources.TryGetValue(id, out var source);
            var name = source.Name ?? row?.Value<string>("Name") ?? row?.Value<string>("name");
            var title = string.IsNullOrWhiteSpace(name) ? $"Trigger #{id}" : $"{name} · #{id}";
            var warning = id <= 0 ? "Trigger ID 必须大于 0。"
                : content.TryGetTriggerPlan(id, out _) ? null
                : catalogUnavailable ? "发布目录不可读，暂时无法核对该引用。"
                : "已发布目录找不到此 Trigger；请检查 ID 或发布对应编辑源。";
            return (title, source.Path, content.RulePath(id), warning);
        }

        private void DrawTriggerPicker(SerializedProperty field)
        {
            if (GUILayout.Button(new GUIContent("+ 选择已发布 Trigger", "阶段只接受 Global 规则。新规则推荐仅供调用。")))
            {
                var owner = _selected;
                var path = field.propertyPath;
                ShowPublishedTriggerPicker(GUILayoutUtility.GetLastRect(), id =>
                {
                    if (!CanEdit || owner != _selected || _serialized == null) return;
                    _serialized.UpdateIfRequiredOrScript();
                    var list = _serialized.FindProperty(path);
                    if (list == null || !ReferenceEquals(_serialized.FindProperty(owner.Path)?.managedReferenceValue, owner.Phase)) return;
                    for (var index = 0; index < list.arraySize; index++)
                        if (list.GetArrayElementAtIndex(index).intValue == id) return;
                    var size = list.arraySize++;
                    list.GetArrayElementAtIndex(size).intValue = id;
                    _serialized.ApplyModifiedProperties();
                    UpdateStatus();
                });
            }
        }

        private const string FlowTriggerDraftTooltip = "在生产模块中新建 Global / 仅供调用规则，无需选择订阅事件。不自动绑定或发布。";

        private void ShowNewFlowTriggerMenu()
        {
            if (!CanEdit) return;
            var menu = new GenericMenu();
            var modules = MobaExplainWorkbenchTools.ReadTriggerModules()
                .Select(item => item.Asset)
                .Where(asset => asset?.Module != null && TriggerAuthoringMobaMigration.IsProductionModule(asset))
                .OrderBy(asset => asset.Module.DisplayName, StringComparer.Ordinal)
                .ToArray();
            if (modules.Length == 0) menu.AddDisabledItem(new GUIContent("未找到 MOBA 生产模块"));
            foreach (var module in modules)
            {
                var name = string.IsNullOrWhiteSpace(module.Module.DisplayName) ? module.Module.ModuleId : module.Module.DisplayName;
                menu.AddItem(new GUIContent($"新建到模块/{name}"), false, () => Run(() =>
                {
                    if (this == null || !CanEdit) return;
                    if (!TriggerAuthoringMobaMigration.IsProductionModule(module))
                        throw new InvalidOperationException("所选 Trigger 模块不在 MOBA 生产范围内。");
                    TriggerAuthoringWorkspaceWindow.OpenNewGlobalCallableRule(module, () =>
                    {
                        if (this == null) return;
                        Run(() =>
                        {
                            _content.Refresh();
                            _stageTriggerSources = null;
                            Focus();
                            Repaint();
                        });
                    }, new GUIContent("返回技能 Flow"), () => EditorGUILayout.HelpBox(
                        "此草稿供 Flow / Timeline 显式调用：Global / 仅供调用，不订阅事件。配置规则后按正常流程保存、发布，再回到调用位置填入或选择此 ID。当前尚未绑定。",
                        MessageType.Info));
                }));
            }
            menu.ShowAsContext();
        }

        internal static IEnumerable<int> PublishedFlowTriggerIds(MobaExplainPublishedContent content) =>
            content.TriggerPlans.Where(record => record.TriggerId > 0 && record.Scope == TriggerPlanScope.Global)
                .Select(record => record.TriggerId).OrderBy(id => id);

        private void ShowPublishedTriggerPicker(Rect anchor, Action<int> select)
        {
            var sources = StageTriggerSources();
            var entries = PublishedFlowTriggerIds(_content).Select(id =>
            {
                var row = _content.Find(Triggers, id);
                var name = sources.TryGetValue(id, out var source) && !string.IsNullOrWhiteSpace(source.Name)
                    ? source.Name : row?.Value<string>("Name") ?? row?.Value<string>("name");
                return new MobaBattleScenarioConfigEntry(id, name, MobaBattleScenarioConfigKind.Effect, "已发布 Trigger");
            }).ToArray();
            new MobaBattleScenarioConfigDropdown(new AdvancedDropdownState(), "选择已发布的 Global Trigger", entries,
                entry => Run(() => select(entry.Id))).Show(anchor);
        }
    }
}
