using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AbilityKit.Ability.Editor;
using AbilityKit.Ability.Editor.Utilities;
using AbilityKit.Ability.Editor.Windows;
using AbilityKit.Demo.Moba.Editor.TriggerAuthoring;
using AbilityKit.Game.Editor;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan.Json;
using UnityEditor;
using UnityEngine;
using BuffStage = AbilityKit.Game.Editor.MobaTableTriggerReferences.BuffStage;
using FieldBinding = AbilityKit.Game.Editor.MobaTableTriggerReferences.WorkbookBinding;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 按生产表字段的调用契约筛选已发布规则，确认后只将 ID 交给当前行草稿。
    /// </summary>
    internal sealed class MobaWorkbookTriggerPicker : PopupWindowContent
    {
        private readonly FieldBinding _binding;
        private readonly (TriggerPlanJsonDatabase.Record Rule, string Label)[] _choices;
        private readonly TriggerEventDescriptorCatalog _events;
        private readonly Action<int> _confirm;
        private readonly string _currentValue;
        private string _search = string.Empty;
        private int _selection = -1;
        private Vector2 _choiceScroll;
        private Vector2 _payloadScroll;

        internal MobaWorkbookTriggerPicker(FieldBinding binding, string currentValue, Action<int> confirm)
        {
            _binding = binding;
            _currentValue = currentValue;
            _confirm = confirm;
            var excluded = binding.Replace
                ? (TryParseId(currentValue, out var currentId) ? new[] { currentId } : Array.Empty<int>())
                : MobaMappedWorkbook.ParseIntegerList(currentValue);
            if (binding.Scope == TriggerPlanScope.OwnerBound)
            {
                var project = AssetDatabase.LoadAssetAtPath<TriggerAuthoringProjectAsset>(TriggerAuthoringMobaMigration.ProjectAssetPath);
                _events = project == null ? null : TriggerEventDescriptorCatalog.FromProject(project);
            }
            var sources = MobaSkillFlowWorkbench.ReadStageTriggerSources();
            _choices = MobaExplainWorkbenchTools.ReadPublishedTriggerPlans().Records
                .Where(record => Matches(binding.Scope, record) && !excluded.Contains(record.TriggerId))
                .OrderBy(record => record.EventId != 0).ThenBy(record => record.TriggerId)
                .Select(record => (record, Label(record, sources.TryGetValue(record.TriggerId, out var source) ? source.Name : null)))
                .ToArray();
        }

        internal static bool Matches(TriggerPlanScope scope, TriggerPlanJsonDatabase.Record record) =>
            record.TriggerId > 0 && record.Scope == scope && (scope != TriggerPlanScope.OwnerBound || record.EventId != 0);

        internal static (string Message, MessageType Severity) DescribeReference(
            FieldBinding binding, int triggerId, TriggerPlanJsonDatabase.Record record, bool duplicate, bool allowUnpublished = false)
        {
            if (triggerId <= 0) return ("触发器 ID 必须是正整数。", MessageType.Error);
            if (duplicate) return ("此触发器 ID 在同一字段重复引用。", MessageType.Error);
            if (record.TriggerId != triggerId)
                return allowUnpublished
                    ? ("已发布规则中找不到此 ID；可先保存源表，请在发布时核对规则及其入口。", MessageType.Warning)
                    : ("已发布规则中找不到此触发器 ID。", MessageType.Error);
            if (!Matches(binding.Scope, record))
                return (binding.Scope == TriggerPlanScope.OwnerBound
                    ? "所有者订阅需要带事件的 OwnerBound 规则。"
                    : "阶段直调需要 Global 规则，不能使用 OwnerBound 规则。", MessageType.Error);
            if (binding.Scope == TriggerPlanScope.OwnerBound) return (null, MessageType.None);
            return record.EventId == 0
                ? ("此已发布规则符合阶段直调的入口要求；未检查当前绑定是否已发布，也未检查规则条件或动作。", MessageType.Info)
                : ($"此 Global 规则也订阅了 {record.EventName ?? $"事件 #{record.EventId}"}。阶段直调使用调用方提供的载荷，不使用订阅载荷；请核对规则条件和动作。", MessageType.Warning);
        }

        internal static bool TryReadReferenceIds(FieldBinding binding, string text, out int[] ids, out string problem)
        {
            ids = Array.Empty<int>();
            problem = null;
            if (binding.Replace)
            {
                if (!TryParseId(text, out var id))
                {
                    problem = "请填写一个触发器配置 ID；填 0 表示不绑定。";
                    return false;
                }
                if (id != 0) ids = new[] { id };
                return true;
            }

            try { ids = MobaMappedWorkbook.ParseIntegerList(text); }
            catch (Exception error) when (error is FormatException || error is OverflowException)
            {
                problem = "请填写逗号分隔的触发器配置 ID。";
                return false;
            }
            return true;
        }

        internal static IEnumerable<(string Message, MessageType Severity)> DraftReferenceIssues(
            FieldBinding binding, int[] ids, Func<TriggerPlanJsonDatabase> loadPlans)
        {
            foreach (var group in ids.GroupBy(id => id))
            {
                var duplicate = group.Count() > 1;
                TriggerPlanJsonDatabase.Record record = default;
                if (group.Key > 0 && !duplicate) loadPlans().TryGetRecordByTriggerId(group.Key, out record);
                var (message, severity) = DescribeReference(binding, group.Key, record, duplicate, allowUnpublished: true);
                if (severity == MessageType.Warning || severity == MessageType.Error)
                    yield return ($"触发器 #{group.Key}：{message}", severity);
            }
        }

        internal static void ShowBuffStageRule(FieldBinding binding, int buffId, int triggerId, bool duplicate)
        {
            var plans = MobaExplainWorkbenchTools.ReadPublishedTriggerPlans();
            plans.TryGetRecordByTriggerId(triggerId, out var record);
            var (message, severity) = DescribeReference(binding, triggerId, record, duplicate);
            var detail = $"Buff #{buffId} · {binding.StagePayload} · 触发器 #{triggerId}\n{message}";
            var path = MobaExplainWorkbenchTools.FindTriggerModule(triggerId);
            var module = path == null ? null : AssetDatabase.LoadAssetAtPath<TriggerAuthoringModuleAsset>(path);
            Action editWithRemovePayload = null;
            GUIContent editLabel = null;
            if (binding.Stage == BuffStage.Remove && severity == MessageType.Info)
            {
                editWithRemovePayload = () =>
                {
                    try
                    {
                        var problem = OpenBoundBuffRemoveRule(buffId, triggerId);
                        if (problem != null) EditorUtility.DisplayDialog("编辑移除规则参数", problem, "关闭");
                    }
                    catch (Exception error)
                    {
                        EditorUtility.DisplayDialog("编辑移除规则参数", error.Message, "关闭");
                    }
                };
                editLabel = new GUIContent("按移除载荷编辑参数…");
            }

            if (!TriggerAuthoringWorkspaceWindow.TryOpenRule(module, triggerId, editWithRemovePayload, editLabel,
                    () => EditorGUILayout.HelpBox(detail, severity)))
                EditorUtility.DisplayDialog("查看阶段触发器", detail + "\n未能唯一定位规则编辑源。", "关闭");
        }

        internal static IReadOnlyList<IReadOnlyList<TriggerAuthoringPayloadFieldId>> ResolveBuffRemoveContracts(
            IReadOnlyList<BattleTriggerAnalysisIndex.Location> references, int buffId)
        {
            if (references == null || !references.Any(reference => reference.RowId == buffId &&
                    MobaTableTriggerReferences.EditableField(reference.Table, reference.FieldPath)?.Stage == BuffStage.Remove) ||
                references.Any(reference => MobaTableTriggerReferences.EditableField(reference.Table, reference.FieldPath)?.Stage != BuffStage.Remove))
                return null;

            return references.Select(_ => MobaTriggerAuthoringExtension.BuffRemoveFieldIds).ToArray();
        }

        internal static string OpenBoundBuffRemoveRule(int buffId, int triggerId)
        {
            var index = new BattleTriggerAnalysisIndex();
            index.LoadReferences(MobaExplainWorkbenchTools.ReadPublishedConfig());
            var references = index.References(triggerId);
            var contracts = ResolveBuffRemoveContracts(references, buffId);
            if (contracts == null)
                return "已发布配置未确认此移除引用，或该规则还从其他未支持的入口调用；保留现有字段 ID。";

            var project = AssetDatabase.LoadAssetAtPath<TriggerAuthoringProjectAsset>(TriggerAuthoringMobaMigration.ProjectAssetPath);
            var matches = project?.Modules.Where(module => module != null &&
                module.Module.Triggers.Any(trigger => trigger.Id == triggerId)).Take(2).ToArray();
            if (matches == null || matches.Length != 1)
                return "找不到唯一的规则草稿。";

            if (!EditorUtility.DisplayDialog("确认规则的调用入口",
                    "已发布引用索引不能发现所有动态调用。仅在下列引用确实覆盖规则的全部调用入口时继续：\n\n" +
                    string.Join("\n", references.Select(reference => reference.Label).Distinct()),
                    "已核对全部入口", "取消"))
                return null;

            return TriggerAuthoringWorkspaceWindow.TryOpenRuleWithDirectFieldIds(matches[0], triggerId, contracts)
                ? null : "规则不是唯一的仅供调用规则；未提供字段 ID 候选。";
        }

        internal static string PickerLabel(FieldBinding binding) => binding.Scope == TriggerPlanScope.OwnerBound
            ? "选择已发布的所有者事件规则…"
            : binding.Stage != BuffStage.None ? "选择已发布的阶段触发器…"
            : binding.Replace ? "选择并替换 Global 阶段效果…" : "选择已发布的 Global 阶段效果…";

        private static bool TryParseId(string text, out int id) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out id);

        internal static bool TryApply(FieldBinding binding, string text, int id, out string value)
        {
            value = text;
            if (id <= 0) return false;
            var token = id.ToString(CultureInfo.InvariantCulture);
            if (binding.Replace)
            {
                if (TryParseId(text, out var currentId) && currentId == id) return false;
                value = token;
                return true;
            }
            if (!TryReadReferenceIds(binding, text, out var existing, out _) || existing.Contains(id)) return false;
            value = existing.Length == 0 ? token : text + "," + token;
            return true;
        }

        private static string Label(TriggerPlanJsonDatabase.Record record, string name) =>
            $"#{record.TriggerId} {name} · {(record.EventId == 0 ? "仅供调用" : record.EventName ?? $"事件 #{record.EventId}")}";

        internal static string DescribeEventPayload(TriggerEventDescriptorCatalog events, TriggerPlanJsonDatabase.Record record)
        {
            if (record.EventId == 0) return "不订阅事件。";
            if (string.IsNullOrEmpty(record.EventName) || events == null || !events.TryResolve(record.EventName, out var definition))
                return "项目事件目录未提供该订阅事件的载荷说明。";
            var fields = definition.PayloadFields?.Where(field => field != null)
                .Select(field => string.IsNullOrWhiteSpace(field.DisplayName) || field.DisplayName == field.Path
                    ? $"{field.Path} ({field.Type})" : $"{field.DisplayName} · {field.Path} ({field.Type})").ToArray();
            return $"订阅载荷：{definition.PayloadType}\n" + (fields?.Length > 0 ? string.Join("\n", fields) : "目录未列出可读字段。");
        }

        public override Vector2 GetWindowSize() => new Vector2(490, 430);

        public override void OnGUI(Rect rect)
        {
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Height(rect.height));
            EditorGUILayout.LabelField(PickerLabel(_binding), EditorStyles.boldLabel);
            var search = EditorGUILayout.TextField("搜索 ID / 名称 / 事件", _search);
            if (search != _search)
            {
                _search = search;
                _selection = -1;
                _choiceScroll = Vector2.zero;
            }
            var query = _search.Trim();
            _choiceScroll = EditorGUILayout.BeginScrollView(_choiceScroll, GUILayout.Height(155));
            var shown = false;
            for (var index = 0; index < _choices.Length; index++)
            {
                var label = _choices[index].Label;
                if (label.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                shown = true;
                if (GUILayout.Toggle(_selection == index, label, EditorStyles.miniButton) && _selection != index)
                {
                    _selection = index;
                    _payloadScroll = Vector2.zero;
                }
            }
            if (!shown) EditorGUILayout.LabelField("没有可选择的匹配规则。", EditorStyles.miniLabel);
            EditorGUILayout.EndScrollView();

            _payloadScroll = EditorGUILayout.BeginScrollView(_payloadScroll, GUILayout.ExpandHeight(true));
            if (_binding.StagePayload != null)
                EditorGUILayout.HelpBox($"直调载荷：{_binding.StagePayload}\n不使用规则的订阅事件载荷；新规则推荐仅供调用。", MessageType.Info);
            if (_binding.Replace)
                EditorGUILayout.LabelField("当前草稿 ID", string.IsNullOrWhiteSpace(_currentValue) ? "（未设置）" : _currentValue);
            if (_selection >= 0)
            {
                var selected = _choices[_selection];
                EditorGUILayout.LabelField(selected.Label, EditorStyles.wordWrappedLabel);
                if (_binding.Scope == TriggerPlanScope.OwnerBound)
                    EditorGUILayout.LabelField(DescribeEventPayload(_events, selected.Rule), EditorStyles.wordWrappedMiniLabel);
                else if (selected.Rule.EventId != 0)
                {
                    var (message, severity) = DescribeReference(_binding, selected.Rule.TriggerId, selected.Rule, false);
                    EditorGUILayout.HelpBox(message, severity);
                }
            }
            EditorGUILayout.EndScrollView();
            using (new EditorGUI.DisabledScope(_selection < 0))
                if (GUILayout.Button(_binding.Replace ? "替换当前行草稿的 ID" : "添加 ID 到当前行草稿"))
                {
                    var id = _choices[_selection].Rule.TriggerId;
                    editorWindow.Close();
                    _confirm(id);
                }
        }
    }
}
