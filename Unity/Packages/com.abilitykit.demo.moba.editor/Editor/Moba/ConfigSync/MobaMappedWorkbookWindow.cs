using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Explain.Editor;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Game.Editor;
using AbilityKit.Triggering.Runtime.Plan.Json;
using UnityEditor;
using UnityEngine;
using BuffStage = AbilityKit.Game.Editor.MobaTableTriggerReferences.BuffStage;
using FieldBinding = AbilityKit.Game.Editor.MobaTableTriggerReferences.WorkbookBinding;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 生产工作簿的轻量行编辑入口；不导出、发布或刷新游戏配置。
    /// </summary>
    internal sealed class MobaMappedWorkbookWindow : EditorWindow
    {
        private const string SessionPrefix = "AbilityKit.Moba.Workbooks.";
        private MobaMappedWorkbook.Catalog _catalog;
        private MobaMappedWorkbook _book;
        private MobaMappedWorkbook.Row _row;
        private string[] _draft;
        private (string Key, string CaseId, Action Rerun) _queryReturn;
        private MobaWorkbookResourceField[] _resourceFields;
        private string _query = string.Empty;
        private string _message;
        private MessageType _messageType;
        private int _tab;
        private Vector2 _listScroll;
        private Vector2 _rowScroll;
        private MobaTargetQueryWorkbook.Draft _queryDraft;
        private MobaTargetQueryPanel _queryPanel;
        private MobaMotionGroupPanel _motionPanel;
        private bool _showQueryRules = true;
        private bool _refreshQueryPreview;
        private bool _showChanges;
        private bool _mustReload;
        private MobaHudWorkbookPanel _hudPanel;
        private bool _batchMode;
        private readonly HashSet<string> _batchKeys = new HashSet<string>(StringComparer.Ordinal);
        private MobaMappedWorkbook.HudBatch _batchPlan;
        private MobaMappedWorkbook.RowMerge _rowMerge;
        private MobaMappedWorkbook.MergeChoice[] _mergeChoices;
        private Vector2 _mergeScroll;
        private Vector2 _batchScroll;
        private bool _showImpact = true;
        private bool _showUnresolvedMotion;
        private MobaWorkbookImpact _impact;
        private Task<MobaWorkbookImpact> _impactCheck;
        private double _nextImpactCheck;
        private Lazy<TriggerPlanJsonDatabase> _draftTriggerPlans;


        [MenuItem("Tools/AbilityKit/Demos/Moba/生产配置表")]
        internal static void Open()
        {
            var window = GetWindow<MobaMappedWorkbookWindow>();
            window.titleContent = new GUIContent("MOBA 生产配置表");
            window.minSize = new Vector2(620, 340);
        }

        internal static void OpenTable(string table, string key, string queryCaseId = null, Action rerunPublishedQuery = null)
        {
            Open();
            var window = GetWindow<MobaMappedWorkbookWindow>();
            if (!window.ConfirmLeave()) return;
            if (window.Reload(key, table))
            {
                window._queryReturn = table == MobaTargetQueryWorkbook.TableId && window._row?.Key == key && rerunPublishedQuery != null
                    ? (key, queryCaseId, rerunPublishedQuery) : default;
                window._query = key ?? string.Empty;
                window._listScroll = Vector2.zero;
            }
            window.Focus();
        }

        private void OnEnable() => Reload(preferredTable: SessionState.GetString(SessionPrefix + "Table", string.Empty), restoreSession: true);

        private void OnProjectChange()
        {
            _draftTriggerPlans = null;
            if (_resourceFields != null)
                foreach (var field in _resourceFields) field?.InvalidateLookup();
            _hudPanel?.InvalidateLookup();
            Repaint();
        }

        private void OnInspectorUpdate()
        {
            if (_resourceFields?.Any(field => field?.IsPreviewLoading == true) == true || _hudPanel?.IsPreviewLoading == true) Repaint();
            if (_book == null || !MobaWorkbookImpact.Supports(_book.Definition.Id)) return;
            if (_impactCheck?.IsCompleted == true)
            {
                _impact = _impactCheck.Result;
                _impactCheck = null;
                Repaint();
            }
            if (_showImpact && _impactCheck == null && EditorApplication.timeSinceStartup >= _nextImpactCheck)
            {
                _nextImpactCheck = EditorApplication.timeSinceStartup + 5;
                var root = _book.RepositoryRoot;
                _impactCheck = Task.Run(() => MobaWorkbookImpact.Read(root));
            }
        }

        private bool Reload(string preferredKey = null, string preferredTable = null, bool restoreSession = false)
        {
            try
            {
                var root = MobaEditorRepository.FindContaining(MobaMappedWorkbook.MappingPath);
                if (string.IsNullOrEmpty(root)) throw new DirectoryNotFoundException("未找到仓库内的生产表映射文件。");
                var catalog = MobaMappedWorkbook.LoadCatalog(root);
                var tableId = preferredTable ?? _book?.Definition.Id ?? _catalog?.Tables[_tab].Id;
                var tab = string.IsNullOrEmpty(tableId) ? 0 : Array.FindIndex(catalog.Tables, table => table.Id == tableId);
                if (tab < 0 && restoreSession) tab = 0;
                if (tab < 0) throw new InvalidDataException($"未登记生产表映射：{tableId}。");
                if (_book == null)
                {
                    _catalog = catalog;
                    _tab = tab;
                }
                var book = new MobaMappedWorkbook(root, catalog.Tables[tab]);
                var remembered = SessionState.GetString(SessionPrefix + "Row." + book.Definition.Id, string.Empty);
                var selected = book.Rows.FirstOrDefault(row => row.Key == (preferredKey ?? remembered));
                _catalog = catalog;
                _tab = tab;
                _book = book;
                _draftTriggerPlans = null;
                _impact = null;
                _impactCheck = null;
                _nextImpactCheck = 0;
                _batchMode = false;
                _batchKeys.Clear();
                _batchPlan = null;
                _mustReload = false;
                _message = null;
                SessionState.SetString(SessionPrefix + "Table", book.Definition.Id);
                Select(selected ?? (preferredKey == null ? book.Rows.FirstOrDefault() : null));
                if (preferredKey != null && _row == null)
                    SetMessage($"源表未找到 ID {preferredKey}；发布数据与源表可能不同步。", MessageType.Warning);
                return true;
            }
            catch (Exception error)
            {
                SetMessage(error.Message, MessageType.Error);
                return false;
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("这里编辑 Luban 源工作簿。保存不生成或发布游戏配置。", MessageType.Info);
            if (_rowMerge != null)
            {
                DrawRowMerge();
                return;
            }
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                using (new EditorGUI.DisabledScope(_catalog == null))
                {
                    if (_catalog != null)
                    {
                        var next = EditorGUILayout.Popup(_tab, _catalog.Tables.Select(table => table.Label).ToArray(), GUILayout.MinWidth(160));
                        var nextTable = _catalog.Tables[next].Id;
                        if (next != _tab && ConfirmLeave())
                        {
                            if (Reload(preferredTable: nextTable))
                            {
                                _query = string.Empty;
                                _listScroll = Vector2.zero;
                            }
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                if (GUILayout.Button("重新读取", EditorStyles.toolbarButton) && ConfirmLeave())
                {
                    Reload(_row?.Key);
                    GUIUtility.ExitGUI();
                }
                using (new EditorGUI.DisabledScope(_book == null))
                {
                    if (GUILayout.Button("定位工作簿", EditorStyles.toolbarButton) && _book != null)
                        EditorUtility.RevealInFinder(_book.FilePath);
                }
            }

            if (!string.IsNullOrEmpty(_message)) EditorGUILayout.HelpBox(_message, _messageType);
            if (_book == null || _mustReload) return;
            EditorGUILayout.LabelField($"{Path.GetFileName(_book.FilePath)}  ›  {_book.SheetName}  ·  主键 {_book.KeyColumn}");
            if (_book.HudBatchIndex >= 0) DrawBatchToolbar();
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawRows();
                if (_batchMode) DrawBatch();
                else DrawRow();
            }
            if (_batchMode) DrawBatchFooter();
            else DrawFooter();
            var input = Event.current;
            var saveModifier = Application.platform == RuntimePlatform.OSXEditor ? input.command : input.control;
            if (input.type == EventType.KeyDown && saveModifier && !input.alt && !input.shift && input.keyCode == KeyCode.S)
            {
                input.Use();
                if (IsDirty && TrySave()) GUIUtility.ExitGUI();
            }
        }

        private void DrawRows()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(Mathf.Clamp(position.width * 0.34f, 190f, 300f))))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    _query = EditorGUILayout.TextField(_query, EditorStyles.toolbarSearchField);
                    using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(_query)))
                        if (GUILayout.Button("清空", EditorStyles.miniButton, GUILayout.Width(42))) _query = string.Empty;
                }
                var terms = _query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                var matches = _book.Rows.Where(row => Matches(row, terms)).ToArray();
                EditorGUILayout.LabelField($"匹配 {matches.Length} / {_book.Rows.Count} 行 · ID、名称或字段值", EditorStyles.miniLabel);
                if (_batchMode)
                    EditorGUILayout.LabelField($"已勾选 {_batchKeys.Count} 行 · 其中 {_batchKeys.Count - matches.Count(row => _batchKeys.Contains(row.Key))} 行被筛选隐藏",
                        EditorStyles.wordWrappedMiniLabel);
                using (var scroll = new EditorGUILayout.ScrollViewScope(_listScroll))
                {
                    _listScroll = scroll.scrollPosition;
                    if (matches.Length == 0) EditorGUILayout.HelpBox("没有匹配结果。", MessageType.Info);
                    foreach (var row in matches)
                    {
                        var label = $"{(row == _row ? "▸ " : string.Empty)}{row.Key}  {row.Values[0]}";
                        if (_batchMode)
                        {
                            var wasSelected = _batchKeys.Contains(row.Key);
                            if (EditorGUILayout.ToggleLeft(new GUIContent(label, label), wasSelected) != wasSelected)
                            {
                                if (wasSelected) _batchKeys.Remove(row.Key);
                                else _batchKeys.Add(row.Key);
                                _batchPlan = null;
                            }
                            continue;
                        }
                        if (GUILayout.Button(new GUIContent(label, label), row == _row ? EditorStyles.miniButtonMid : EditorStyles.miniButton) &&
                            row != _row && ConfirmLeave())
                        {
                            if (!_mustReload)
                            {
                                var next = _book.Rows.FirstOrDefault(item => item.Key == row.Key);
                                Select(next);
                                if (next == null) SetMessage($"源表未找到 ID {row.Key}。", MessageType.Warning);
                                else if (_messageType != MessageType.Info) _message = null;
                            }
                            GUIUtility.ExitGUI();
                        }
                    }
                }
            }
        }

        internal static bool Matches(MobaMappedWorkbook.Row row, string[] terms) => terms.All(term =>
            row.Key.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
            row.Values.Any(value => value != null && value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0));

        private void DrawBatchToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                using (new EditorGUI.DisabledScope(IsDirty))
                    if (GUILayout.Button(_batchMode ? "返回单行编辑" : "批量开关…", EditorStyles.toolbarButton))
                    {
                        _batchMode = !_batchMode;
                        _batchPlan = null;
                        _message = null;
                        GUIUtility.ExitGUI();
                    }
                if (IsDirty) GUILayout.Label("先保存或还原单行草稿", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (_batchMode)
                    using (new EditorGUI.DisabledScope(_batchKeys.Count == 0))
                        if (GUILayout.Button("取消全部勾选", EditorStyles.toolbarButton))
                        {
                            _batchKeys.Clear();
                            _batchPlan = null;
                            GUIUtility.ExitGUI();
                        }
            }
        }

        private void DrawBatch()
        {
            using (var scroll = new EditorGUILayout.ScrollViewScope(_batchScroll))
            {
                _batchScroll = scroll.scrollPosition;
                EditorGUILayout.LabelField($"批量设置 · {_book.Definition.Fields[_book.HudBatchIndex].Label}", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(_book.Definition.Id == MobaHudWorkbook.TagTable
                    ? "关闭会隐藏已配置的状态栏、头顶文字和特效表现，不会移除战斗标签。"
                    : "只修改倒计时开关，不修改 Buff 时长、图标和文案。", MessageType.Info);
                if (_batchPlan == null)
                {
                    EditorGUILayout.LabelField("勾选目标记录后，选择要预览的开或关。搜索结果不会自动选中。", EditorStyles.wordWrappedLabel);
                    using (new EditorGUI.DisabledScope(_batchKeys.Count == 0))
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("预览开启")) PreviewBatch(true);
                        if (GUILayout.Button("预览关闭")) PreviewBatch(false);
                    }
                    return;
                }

                var errors = _batchPlan.Entries.Count(entry => entry.Error != null);
                var changed = _batchPlan.Entries.Count(entry => entry.Error == null && entry.Before != _batchPlan.Enabled);
                EditorGUILayout.LabelField($"{SwitchLabel(_batchPlan.Enabled)}：{changed} 行待修改 · {_batchPlan.Entries.Count - errors - changed} 行已符合 · {errors} 行阻断",
                    EditorStyles.wordWrappedLabel);
                var rows = _book.Rows.ToDictionary(row => row.Key, StringComparer.Ordinal);
                foreach (var entry in _batchPlan.Entries)
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        EditorGUILayout.LabelField($"#{entry.Key}  {rows[entry.Key].Values[0]}", EditorStyles.wordWrappedMiniLabel);
                        if (entry.Error != null)
                        {
                            EditorGUILayout.HelpBox(entry.Error, MessageType.Error);
                            if (GUILayout.Button("查看问题行", EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                            {
                                _batchMode = false;
                                _batchPlan = null;
                                _query = entry.Key;
                                _listScroll = Vector2.zero;
                                Select(rows[entry.Key]);
                                GUIUtility.ExitGUI();
                            }
                        }
                        else
                            EditorGUILayout.LabelField(entry.Before == _batchPlan.Enabled ? $"{SwitchLabel(entry.Before)}（不写入）"
                                : $"{SwitchLabel(entry.Before)} → {SwitchLabel(_batchPlan.Enabled)}", EditorStyles.miniLabel);
                    }
                }
            }
        }

        private static string SwitchLabel(bool? value) => value == true ? "开启" : value == false ? "关闭" : "原值无效";

        private void PreviewBatch(bool enabled)
        {
            try
            {
                _batchPlan = _book.PrepareHudBatch(_batchKeys, enabled);
                _batchScroll = Vector2.zero;
                _message = null;
            }
            catch (Exception error)
            {
                SetMessage(error.Message, MessageType.Error);
            }
            GUIUtility.ExitGUI();
        }

        private void DrawBatchFooter()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label(_batchPlan == null ? "批量操作尚未预览" : "批量预览尚未写入", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(_batchPlan == null))
                    if (GUILayout.Button("返回选择开关", EditorStyles.toolbarButton))
                    {
                        _batchPlan = null;
                        GUIUtility.ExitGUI();
                    }
                var canSave = _batchPlan != null && !_batchPlan.Entries.Any(entry => entry.Error != null) &&
                    _batchPlan.Entries.Any(entry => entry.Before != _batchPlan.Enabled) && !EditorApplication.isPlayingOrWillChangePlaymode;
                using (new EditorGUI.DisabledScope(!canSave))
                    if (GUILayout.Button("整批保存到 Excel", EditorStyles.toolbarButton)) SaveBatch();
            }
        }

        private void SaveBatch()
        {
            var count = _batchPlan.Entries.Count(entry => entry.Before != _batchPlan.Enabled);
            try { _book.SaveHudBatch(_batchPlan); }
            catch (Exception error)
            {
                SetMessage(error.Message, MessageType.Error);
                return;
            }

            if (Reload(_row?.Key)) SetMessage($"已写入 {count} 行源配置。本次未执行 Luban 发布。", MessageType.Info);
            else
            {
                var error = _message;
                Select(null);
                _mustReload = true;
                SetMessage($"已写入 {count} 行，但未能重新读取：{error}", MessageType.Warning);
            }
            GUIUtility.ExitGUI();
        }

        private void DrawRow()
        {
            using (var scroll = new EditorGUILayout.ScrollViewScope(_rowScroll))
            {
                _rowScroll = scroll.scrollPosition;
                if (_row == null)
                {
                    EditorGUILayout.HelpBox("先搜索或选择现有行。首版不修改主键、不新增或删除行。", MessageType.Info);
                    return;
                }

                EditorGUILayout.LabelField($"{_book.KeyColumn} = {_row.Key}　·　Excel 第 {_row.Index} 行", EditorStyles.boldLabel);
                if (_queryReturn.Rerun != null) DrawQueryReturn();
                if (MobaWorkbookImpact.Supports(_book.Definition.Id)) DrawImpact();
                DrawChanges();
                if (_motionPanel != null)
                {
                    _motionPanel.Draw(_book, _row, _draft);
                    return;
                }
                _hudPanel?.Draw(_book.Definition, _row.Values, _draft);
                if (_book.Definition.Id == MobaHudWorkbook.BuffTable && int.TryParse(_row.Key, out var buffId) &&
                    GUILayout.Button("预览该 Buff（已发布配置）", EditorStyles.miniButton))
                    MobaBuffPreviewWindow.Open(buffId);

                EditorGUI.BeginChangeCheck();
                for (var index = 0; index < _draft.Length; index++)
                {
                    var field = _book.Definition.Fields[index];
                    var label = new GUIContent(field.Label, field.Column);
                    var resourceField = _resourceFields[index];
                    if (resourceField != null)
                        _draft[index] = resourceField.Draw(label, _draft[index], field.Editable);
                    else if (!field.Editable)
                        EditorGUILayout.LabelField(new GUIContent(field.Label + "（只读）", field.Column), new GUIContent(DisplayValue(_draft[index])));
                    else
                    {
                        if (field.Type == "bool" && IsBool(_draft[index]))
                        {
                            var value = MobaMappedWorkbook.ParseBool(_draft[index]);
                            var next = EditorGUILayout.Toggle(label, value);
                            if (next != value) _draft[index] = next ? "1" : "0";
                        }
                        else _draft[index] = EditorGUILayout.TextField(label, _draft[index]);
                    }
                    var binding = MobaTableTriggerReferences.EditableField(_book.Definition.Id, field.Column);
                    if (binding.HasValue)
                    {
                        using (new EditorGUI.DisabledScope(!field.Editable || _row.ProtectedCells[index] || EditorApplication.isPlayingOrWillChangePlaymode))
                            if (GUILayout.Button(MobaWorkbookTriggerPicker.PickerLabel(binding.Value), EditorStyles.miniButton))
                                ShowTriggerPicker(GUILayoutUtility.GetLastRect(), index, binding.Value);
                        if (int.TryParse(_row.Key, out var ownerId) && !EditorApplication.isPlayingOrWillChangePlaymode)
                            DrawTriggerReferences(binding.Value, ownerId, _draft[index], _book.IsChangedField(_row, _draft, index));
                    }
                    if (_hudPanel != null)
                        foreach (var issue in _book.HudIssues(_row, _draft, _hudPanel.HasSprite).Where(issue => issue.Column == field.Column))
                            EditorGUILayout.HelpBox(issue.Message, issue.Blocking ? MessageType.Error : MessageType.Warning);
                    if (_queryPanel != null && field.Column == "MaxCount") MobaTargetQueryPanel.DrawLimitIssue(_draft[index]);
                }
                _refreshQueryPreview |= EditorGUI.EndChangeCheck();

                if (_queryPanel != null)
                {
                    if (position.width >= 1050)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            using (new EditorGUILayout.VerticalScope(GUILayout.Width(300))) DrawQueryRules();
                            using (new EditorGUILayout.VerticalScope()) DrawQueryPreview();
                        }
                    }
                    else
                    {
                        DrawQueryRules();
                        DrawQueryPreview();
                    }
                }
            }
        }

        private void DrawTriggerReferences(FieldBinding binding, int ownerId, string text, bool validateDraft)
        {
            if (!validateDraft && string.IsNullOrWhiteSpace(text)) return;
            if (!MobaWorkbookTriggerPicker.TryReadReferenceIds(binding, text, out var rules, out var problem))
            {
                EditorGUILayout.HelpBox(problem, MessageType.Error);
                return;
            }

            if (validateDraft && rules.Length > 0)
            {
                try
                {
                    _draftTriggerPlans ??= new Lazy<TriggerPlanJsonDatabase>(() => MobaExplainWorkbenchTools.ReadPublishedTriggerPlans());
                    foreach (var issue in MobaWorkbookTriggerPicker.DraftReferenceIssues(binding, rules, () => _draftTriggerPlans.Value))
                        EditorGUILayout.HelpBox(issue.Message, issue.Severity);
                }
                catch (Exception error)
                {
                    EditorGUILayout.HelpBox("无法读取已发布规则以校验触发器引用：" + error.Message, MessageType.Error);
                }
            }

            var buffStage = binding.Stage != BuffStage.None;
            foreach (var group in rules.GroupBy(id => id))
            {
                if (!buffStage && group.Key <= 0) continue;
                var label = buffStage ? $"校验并查看触发器 #{group.Key}…" : $"查看触发器 #{group.Key}…";
                if (!GUILayout.Button(label, EditorStyles.miniButton)) continue;
                try
                {
                    if (buffStage)
                        MobaWorkbookTriggerPicker.ShowBuffStageRule(binding, ownerId, group.Key, group.Count() > 1);
                    else
                        MobaExplainWorkbenchTools.Navigate(MobaExplainWorkbenchTools.TriggerSourceAction(group.Key, null).NavigateTo);
                }
                catch (Exception error)
                {
                    SetMessage("无法查看触发器：" + error.Message, MessageType.Warning);
                }
            }
        }

        private void ShowTriggerPicker(Rect anchor, int index, FieldBinding binding)
        {
            var draft = _draft;
            var current = draft[index];
            try
            {
                PopupWindow.Show(anchor, new MobaWorkbookTriggerPicker(binding, current, id =>
                {
                    if (this == null || !ReferenceEquals(_draft, draft) || _mustReload || EditorApplication.isPlayingOrWillChangePlaymode) return;
                    if (draft[index] == current && MobaWorkbookTriggerPicker.TryApply(binding, current, id, out var value))
                        draft[index] = value;
                    else SetMessage("未修改 Trigger 引用；请核对当前字段后重新选择。", MessageType.Warning);
                    Repaint();
                }));
            }
            catch (Exception error)
            {
                SetMessage("无法打开 Trigger 选择器：" + error.Message, MessageType.Warning);
            }
        }

        private void DrawQueryReturn()
        {
            const string publishCommand = "python LubanConfig/Moba/export_pipeline.py --apply";
            EditorGUILayout.LabelField($"实演来源：{_queryReturn.CaseId}", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("修改后先保存源表，再从仓库根目录执行 Luban 发布。重跑只读已发布配置，不使用表内草稿。",
                MessageType.Info);
            using var toolbar = new EditorGUILayout.HorizontalScope();
            using (new EditorGUI.DisabledScope(IsDirty || _mustReload))
            {
                if (GUILayout.Button("复制发布命令", EditorStyles.miniButton)) EditorGUIUtility.systemCopyBuffer = publishCommand;
                if (GUILayout.Button("重跑原用例（已发布）", EditorStyles.miniButton)) _queryReturn.Rerun();
            }
        }

        private void DrawImpact()
        {
            _showImpact = EditorGUILayout.Foldout(_showImpact, "已知使用方与发布状态", true);
            if (!_showImpact) return;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(IsDirty ? "草稿：有未保存改动 · 预检只读取磁盘上的 Excel"
                    : "草稿：无改动 · 保存到 Excel 不等于发布", EditorStyles.wordWrappedMiniLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(!MobaPublicationPreviewMenu.CanPreview()))
                        if (GUILayout.Button("运行只读预检", EditorStyles.miniButton)) MobaPublicationPreviewMenu.Preview();
                    using (new EditorGUI.DisabledScope(_impact?.Page == null))
                        if (GUILayout.Button("打开最近报告", EditorStyles.miniButton)) EditorUtility.OpenWithDefaultApp(_impact.Page);
                }
                if (_impact == null)
                {
                    EditorGUILayout.LabelField("正在核对最近一次预检证据…", EditorStyles.wordWrappedMiniLabel);
                    return;
                }
                if (_impact.Page != null)
                    EditorGUILayout.LabelField($"预检依据：{_impact.GeneratedUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} · Excel + 已发布依赖", EditorStyles.wordWrappedMiniLabel);
                if (!_impact.IsCurrent)
                {
                    EditorGUILayout.HelpBox(_impact.Status + " 当前影响范围未知。", MessageType.Warning);
                    return;
                }
                if (!_impact.MatchesWorkbook(_book.RelativeWorkbookPath, _book.WorkbookDigestHex))
                {
                    EditorGUILayout.HelpBox("本窗口的 Excel 快照与报告不同，请先重新读取工作簿。", MessageType.Warning);
                    return;
                }
                if (!int.TryParse(_row.Key, out var id)) return;
                var table = _book.Definition.Id;
                EditorGUILayout.LabelField(_impact.PublishedStatus(table, id) + "（不代表运行中实例已刷新）", EditorStyles.wordWrappedMiniLabel);
                var uses = _impact.Uses(table, id);
                if (uses.Length == 0)
                    EditorGUILayout.LabelField("本报告覆盖范围内未检出静态使用方，不代表无影响。", EditorStyles.wordWrappedLabel);
                foreach (var use in uses) DrawUsage(use);
                if (table == MobaMotionGroupPreview.TableId)
                {
                    var unknown = _impact.UnresolvedMotion;
                    _showUnresolvedMotion = EditorGUILayout.Foldout(_showUnresolvedMotion, $"全局未定位到具体组的动作（{unknown.Length}）", true);
                    if (_showUnresolvedMotion)
                        foreach (var use in unknown) DrawUsage(use);
                }
                EditorGUILayout.LabelField(table == MobaMotionGroupPreview.TableId
                    ? "运动动作证据来自已发布 Trigger，不含未发布草稿和间接调用。"
                    : "覆盖技能表和召唤动作模板的已声明引用；不代表覆盖所有动态调用。", EditorStyles.wordWrappedMiniLabel);
            }
        }

        private void DrawUsage(MobaWorkbookImpact.Use use)
        {
            var owner = use.Owner;
            var id = use.OwnerId;
            var title = owner switch
            {
                "skills" => "技能",
                "spawn_summon_action_templates" => "召唤动作模板",
                "motion_groups" => "配置压制的运动组",
                "triggers" => "已发布 Trigger 动作",
                _ => owner
            };
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField($"{title} #{id} {use.Name}\n{use.Field} {use.Reason}",
                    EditorStyles.wordWrappedLabel);
                if (!GUILayout.Button("定位", EditorStyles.miniButton, GUILayout.Width(46))) return;
                switch (owner)
                {
                    case "skills": AbilityExplainWindow.OpenEntity(new PipelineItemKey("skill", id.ToString())); break;
                    case "spawn_summon_action_templates":
                        try
                        {
                            var relative = MobaMappedWorkbook.WorkbookRelativePath(_book.RepositoryRoot, owner);
                            MobaExplainWorkbenchTools.Navigate(MobaExplainWorkbenchTools.Route("workbook", relative));
                        }
                        catch (Exception error) { SetMessage(error.Message, MessageType.Error); }
                        break;
                    case "motion_groups":
                        OpenTable(MobaMotionGroupPreview.TableId, id.ToString());
                        GUIUtility.ExitGUI();
                        break;
                    case "triggers": MobaExplainWorkbenchTools.Navigate(MobaExplainWorkbenchTools.TriggerEditorRoute(id)); break;
                }
            }
        }

        private void DrawChanges()
        {
            var changes = Changes(_book.Definition, _row, _draft, _queryDraft).ToArray();
            if (changes.Length == 0) return;
            _showChanges = EditorGUILayout.Foldout(_showChanges, $"查看草稿差异（{changes.Length}）", true);
            if (!_showChanges) return;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                foreach (var change in changes)
                {
                    EditorGUILayout.LabelField(change.Label, EditorStyles.boldLabel);
                    EditorGUILayout.LabelField($"{DisplayValue(change.Before)}  →  {DisplayValue(change.After)}", EditorStyles.wordWrappedLabel);
                }
        }

        internal static IEnumerable<(string Label, string Before, string After)> Changes(MobaMappedWorkbook.Table table,
            MobaMappedWorkbook.Row row, string[] draft, MobaTargetQueryWorkbook.Draft queryDraft)
        {
            for (var index = 0; index < table.Fields.Length; index++)
                if (table.Fields[index].Editable && row.Values[index] != draft[index])
                    yield return (table.Fields[index].Label, row.Values[index], draft[index]);
            if (queryDraft == null) yield break;
            foreach (var change in queryDraft.ShapeChanges()) yield return change;
        }

        private static string DisplayValue(string value) => string.IsNullOrEmpty(value) ? "（空）" : value;

        private void DrawFooter()
        {
            var dirty = IsDirty;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label(_mustReload ? "源表状态待重新读取" : dirty ? "有未保存的草稿" : _row == null ? "未选中记录" : "未修改",
                    EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(!dirty))
                    if (GUILayout.Button("还原草稿", EditorStyles.toolbarButton) &&
                        EditorUtility.DisplayDialog("还原草稿", "恢复到上次读取的 Excel 值？", "还原", "继续编辑"))
                    {
                        DiscardChanges();
                        GUIUtility.ExitGUI();
                    }
                using (new EditorGUI.DisabledScope(!CanCompare))
                    if (GUILayout.Button("比较磁盘版本…", EditorStyles.toolbarButton) && BeginRowMerge()) GUIUtility.ExitGUI();
                using (new EditorGUI.DisabledScope(!CanSave))
                    if (GUILayout.Button("保存到 Excel", EditorStyles.toolbarButton) && TrySave()) GUIUtility.ExitGUI();
            }
            hasUnsavedChanges = IsDirty;
            saveChangesMessage = "当前生产配置行有未保存的修改。";
        }

        private void DrawQueryRules()
        {
            _showQueryRules = EditorGUILayout.Foldout(_showQueryRules, "规则与排序", true);
            if (!_showQueryRules) return;
            EditorGUI.BeginChangeCheck();
            MobaTargetQueryPanel.DrawRules(_row.Query, _queryDraft);
            _refreshQueryPreview |= EditorGUI.EndChangeCheck();
        }

        private void DrawQueryPreview()
        {
            _queryPanel.Draw(_row, _draft, _queryDraft, _refreshQueryPreview);
            _refreshQueryPreview = false;
        }

        private static bool IsBool(string value) => value == "0" || value == "1" || string.IsNullOrEmpty(value) || bool.TryParse(value, out _);

        private bool CanCompare => IsDirty && !_mustReload && !EditorApplication.isPlayingOrWillChangePlaymode;

        private bool CanSave => CanCompare &&
            (_hudPanel == null || !_book.HudIssues(_row, _draft, _hudPanel.HasSprite).Any(issue => issue.Blocking)) &&
            (_queryPanel == null || _queryPanel.IsValid) && (_motionPanel == null || _motionPanel.IsValid);

        private bool TrySave()
        {
            if (_rowMerge != null) return false;
            if (!CanSave)
            {
                if (IsDirty) SetMessage("暂不能保存：请先修正配置校验问题，或退出运行模式。", MessageType.Warning);
                return !IsDirty;
            }
            var key = _row.Key;
            var scroll = _rowScroll;
            try
            {
                if (_book.HasWorkbookChanged())
                {
                    BeginRowMerge();
                    return false;
                }
                _book.Save(_row, _draft, _queryDraft);
            }
            catch (Exception error)
            {
                SetMessage(error.Message, MessageType.Error);
                return false;
            }

            FinishRowSave(key, scroll, "已保存源工作簿。这次没有执行 Luban 发布。");
            return true;
        }

        private bool BeginRowMerge()
        {
            try
            {
                var plan = _book.PrepareRowMerge(_row, _draft, _queryDraft);
                _rowMerge = plan;
                _mergeChoices = new MobaMappedWorkbook.MergeChoice[plan.Cells.Count];
                _mergeScroll = Vector2.zero;
                _message = null;
                hasUnsavedChanges = true;
                Repaint();
                return true;
            }
            catch (Exception error)
            {
                ClearRowMerge();
                SetMessage($"无法合并，草稿仍保留：{error.Message}", MessageType.Error);
                return false;
            }
        }

        private void DrawRowMerge()
        {
            EditorGUILayout.LabelField($"合并 {_book.SheetName} · {_book.KeyColumn} = {_rowMerge.Key}", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("不同字段自动合并；同一字段改成不同值时，请逐项选择。确认前不会写入 Excel。", MessageType.Info);
            if (!string.IsNullOrEmpty(_message)) EditorGUILayout.HelpBox(_message, _messageType);
            var hasUnresolved = false;
            using (var scroll = new EditorGUILayout.ScrollViewScope(_mergeScroll))
            {
                _mergeScroll = scroll.scrollPosition;
                if (_rowMerge.Cells.Count == 0) EditorGUILayout.LabelField("此记录没有需要写入的可编辑差异。");
                for (var index = 0; index < _rowMerge.Cells.Count; index++)
                {
                    var cell = _rowMerge.Cells[index];
                    using var card = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                    EditorGUILayout.LabelField(cell.Label, EditorStyles.boldLabel);
                    DrawMergeValue("打开时", cell.Original);
                    DrawMergeValue("我的草稿", cell.Draft);
                    DrawMergeValue("当前磁盘", cell.Disk);
                    if (cell.Conflict)
                    {
                        _mergeChoices[index] = (MobaMappedWorkbook.MergeChoice)EditorGUILayout.Popup("冲突取舍", (int)_mergeChoices[index],
                            new[] { "请选择", "保留我的草稿", "保留当前磁盘" });
                        hasUnresolved |= _mergeChoices[index] == MobaMappedWorkbook.MergeChoice.None;
                    }
                    else EditorGUILayout.LabelField(cell.Draft == cell.Disk ? "两边一致" :
                        cell.Draft == cell.Original ? "保留磁盘改动" : "应用草稿改动", EditorStyles.miniLabel);
                }
            }
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("返回草稿", EditorStyles.toolbarButton))
                {
                    ClearRowMerge();
                    _message = null;
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("重新比较磁盘", EditorStyles.toolbarButton))
                {
                    BeginRowMerge();
                    GUIUtility.ExitGUI();
                }
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(hasUnresolved || EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button("确认合并", EditorStyles.toolbarButton) && SaveRowMerge()) GUIUtility.ExitGUI();
            }
        }

        private static void DrawMergeValue(string label, string value) =>
            EditorGUILayout.LabelField($"{label}：{(string.IsNullOrEmpty(value) ? "（空）" : value)}", EditorStyles.wordWrappedLabel);

        private bool SaveRowMerge()
        {
            var key = _rowMerge.Key;
            bool wrote;
            try { wrote = _rowMerge.Save(_mergeChoices); }
            catch (Exception error)
            {
                SetMessage($"未写入，草稿仍保留：{error.Message}", MessageType.Error);
                return false;
            }
            ClearRowMerge();
            FinishRowSave(key, _rowScroll, wrote ? "已合并到源工作簿；没有执行 Luban 发布。" : "已采用磁盘版本，没有写入 Excel。");
            return true;
        }

        private void ClearRowMerge()
        {
            _rowMerge = null;
            _mergeChoices = null;
        }

        private void FinishRowSave(string key, Vector2 scroll, string message)
        {
            if (Reload(key))
            {
                _rowScroll = scroll;
                if (_row != null) SetMessage(message, MessageType.Info);
            }
            else
            {
                var error = _message;
                Select(null);
                _mustReload = true;
                SetMessage($"{message} 未能重新读取：{error}", MessageType.Warning);
            }
        }

        private bool IsDirty => _row != null && (!_draft.SequenceEqual(_row.Values) || _queryDraft?.IsDirty == true);

        private bool ConfirmLeave()
        {
            if (_rowMerge != null) return false;
            if (!IsDirty) return true;
            var choice = EditorUtility.DisplayDialogComplex("未保存的行", "如何处理当前行的草稿？", "保存并继续", "留在当前行", "放弃草稿");
            return choice == 2 || (choice == 0 && TrySave());
        }

        /// <summary>
        /// 关闭窗口时保存当前可写草稿；写入失败不主动清除未保存状态。
        /// </summary>
        public override void SaveChanges()
        {
            if (TrySave()) base.SaveChanges();
        }

        /// <summary>
        /// 放弃当前草稿，重新显示上次读取的行。
        /// </summary>
        public override void DiscardChanges()
        {
            Select(_row);
            _message = null;
            base.DiscardChanges();
        }

        private void Select(MobaMappedWorkbook.Row row)
        {
            ClearRowMerge();
            if (_book?.Definition.Id != MobaTargetQueryWorkbook.TableId || row?.Key != _queryReturn.Key) _queryReturn = default;
            _row = row;
            _draft = row == null ? null : (string[])row.Values.Clone();
            _resourceFields = row == null ? null : _book.Definition.Fields.Select(field =>
                MobaWorkbookResourceField.GetAssetType(field.Presentation) is Type assetType ? new MobaWorkbookResourceField(assetType) : null).ToArray();
            _queryDraft = row?.Query?.CreateDraft();
            _queryPanel = _queryDraft == null ? null : new MobaTargetQueryPanel();
            _refreshQueryPreview = false;
            _motionPanel = row != null && _book.Definition.Id == MobaMotionGroupPreview.TableId ? new MobaMotionGroupPanel() : null;
            _hudPanel = row != null && MobaHudWorkbook.BatchColumn(_book.Definition.Id) != null ? new MobaHudWorkbookPanel() : null;
            _rowScroll = Vector2.zero;
            _showChanges = false;
            hasUnsavedChanges = false;
            if (row != null) SessionState.SetString(SessionPrefix + "Row." + _book.Definition.Id, row.Key);
        }

        private void SetMessage(string message, MessageType type)
        {
            _message = message;
            _messageType = type;
        }
    }
}
