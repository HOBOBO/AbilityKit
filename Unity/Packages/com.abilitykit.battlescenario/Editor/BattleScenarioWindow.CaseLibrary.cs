#if UNITY_EDITOR
#nullable enable annotations
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEngine;

[assembly: InternalsVisibleTo("AbilityKit.Demo.Moba.BattleScenario.Editor.Tests")]
[assembly: InternalsVisibleTo("AbilityKit.Demo.Moba.Editor")]

namespace AbilityKit.BattleScenario.Editor
{
    public sealed partial class BattleScenarioWindow
    {
        [SerializeField] private string _caseSearch = string.Empty;
        [SerializeField] private string _caseGroupDirectory = string.Empty;
        [SerializeField] private string _caseTag = string.Empty;
        [SerializeField] private bool _caseLibraryExpanded = true;
        private readonly List<BattleScenarioCaseEntry> _caseLibrary = new List<BattleScenarioCaseEntry>();
        private Vector2 _caseLibraryScroll;
        private string? _caseLibraryError;
        private EditorSnapshot? _cleanDraft;
        private string? _savedCaseSource;
        private string _savedScenePath = string.Empty;
        private string? _savedSceneSource;
        private double _nextDraftStateRefresh;
        private bool _displayDraftDirty;
        private bool _displayReportStale;

        private void DrawExecutionToolbar()
        {
            var compact = position.width < 650f;
            if (compact)
            {
                using var row = new EditorGUILayout.HorizontalScope(EditorStyles.toolbar);
                DrawDraftActions();
                GUILayout.FlexibleSpace();
                DrawSavedStatus();
            }
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (!compact)
                {
                    DrawDraftActions();
                    GUILayout.Space(12f);
                }
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !HasSavedDraft || _displayDraftDirty))
                {
                    if (BattleScenarioEditorIntegration.OpenSkillPreview != null)
                    {
                        if (GUILayout.Button("技能预览", EditorStyles.toolbarButton, GUILayout.Width(70)))
                            OpenSavedSkillPreview();
                    }
                    if (BattleScenarioEditorIntegration.AlternateSkillPreview?.Invoke(_tags) is { } alternate &&
                        GUILayout.Button(alternate.Label, EditorStyles.toolbarButton)) OpenSavedSkillPreview(alternate: true);
                    using (new EditorGUI.DisabledScope(BattleScenarioEditorIntegration.PlaySavedCase == null))
                    {
                        if (BattleScenarioEditorIntegration.OpenSkillPreview == null &&
                            GUILayout.Button("技能预览", EditorStyles.toolbarButton, GUILayout.Width(70))) PlaySavedCase(previewOnly: true);
                        if (GUILayout.Button("播放 ▾", EditorStyles.toolbarDropDown, GUILayout.Width(60)))
                        {
                            var menu = new GenericMenu();
                            menu.AddItem(new GUIContent("游戏场景预览（无 HUD）"), false,
                                () => PlaySavedCase(previewOnly: true));
                            menu.AddItem(new GUIContent("交互播放（保留 HUD 与手动输入）"), false,
                                () => PlaySavedCase(previewOnly: false));
                            menu.ShowAsContext();
                        }
                    }
                    if (GUILayout.Button("运行断言", EditorStyles.toolbarButton, GUILayout.Width(70))) RunSavedAssertions();
                }
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (GUILayout.Button("批量运行", EditorStyles.toolbarButton, GUILayout.Width(70))) RunBatch();
                }

                GUILayout.FlexibleSpace();
                if (!compact) DrawSavedStatus();
            }
        }

        private void DrawDraftActions()
        {
            if (GUILayout.Button(new GUIContent("配置校验", "校验当前编辑内容，无需保存"), EditorStyles.toolbarButton, GUILayout.Width(68)))
                ValidateCurrent();
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode)) DrawDraftReplayMenu();
        }

        private void DrawSavedStatus()
        {
            var label = !HasSavedDraft ? "未保存 · 先保存" : _displayDraftDirty ? "有修改 · 先保存" : "已保存";
            var tooltip = !HasSavedDraft ? "先选择用例，或保存当前草稿。" : _displayDraftDirty
                ? "保存后可预览、运行断言；如修改了引用场景，请先保存场景。" : _casePath;
            GUILayout.Label(new GUIContent(label, tooltip), EditorStyles.miniBoldLabel);
        }

        private void DrawCaseLibrary(float maxHeight)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                _caseLibraryExpanded = EditorGUILayout.Foldout(_caseLibraryExpanded, $"用例库（{_caseLibrary.Count}）", true);
                if (GUILayout.Button("刷新", GUILayout.Width(44))) RefreshCaseLibrary();
            }
            if (!_caseLibraryExpanded) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                var search = BattleScenarioCaseLibraryView.DrawSearch(_caseSearch);
                if (search != _caseSearch) _caseLibraryScroll = Vector2.zero;
                _caseSearch = search;
            }
            if (BattleScenarioCaseLibraryView.DrawFilters(_caseLibrary, ref _caseGroupDirectory, ref _caseTag))
                _caseLibraryScroll = Vector2.zero;
            if (!string.IsNullOrEmpty(_caseLibraryError)) EditorGUILayout.HelpBox(_caseLibraryError, MessageType.Warning);
            var visible = BattleScenarioCaseEntry.Filter(_caseLibrary, _caseSearch, _caseGroupDirectory, _caseTag).ToArray();
            EditorGUILayout.LabelField($"显示 {visible.Length} / {_caseLibrary.Count} 项", EditorStyles.miniLabel);
            using var scroll = new EditorGUILayout.ScrollViewScope(_caseLibraryScroll, GUILayout.MaxHeight(Mathf.Max(64f, maxHeight)));
            _caseLibraryScroll = scroll.scrollPosition;
            BattleScenarioCaseLibraryView.DrawEntries(visible, entry =>
            {
                var selected = string.Equals(entry.Path, _casePath, StringComparison.OrdinalIgnoreCase);
                if (BattleScenarioCaseLibraryView.DrawRow(entry.Label, entry.Metadata, entry.Tooltip, selected) && !selected)
                    SelectCase(entry.Path);
            });
        }

        private void RefreshCaseLibrary()
        {
            _caseLibrary.Clear();
            _caseLibraryError = null;
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var directory in BattleScenarioEditorIntegration.CaseDirectories.Prepend(_caseDirectory))
            {
                try
                {
                    foreach (var entry in BattleScenarioCaseEntry.ReadDirectory(directory))
                        if (paths.Add(entry.Path)) _caseLibrary.Add(entry);
                }
                catch (Exception error)
                {
                    _caseLibraryError = "用例目录读取失败：" + error.Message;
                }
            }
            if (File.Exists(_casePath) && paths.Add(_casePath))
                _caseLibrary.Add(BattleScenarioCaseEntry.Read(_casePath, Path.GetFileName(_casePath)));
            Repaint();
        }

        internal IEnumerable<BattleScenarioCaseEntry> FilterCases(string search) =>
            BattleScenarioCaseEntry.Filter(_caseLibrary, search);

        private void SelectCase(string path)
        {
            if (IsDraftDirty() && !EditorUtility.DisplayDialog("切换用例", "当前编辑尚未保存。要放弃修改并加载用例吗？", "放弃并加载", "取消"))
                return;
            if (LoadCaseFromPath(path) && !_caseLibrary.Any(entry => entry.Path == _casePath)) RefreshCaseLibrary();
        }

        internal void RestoreSelectedCase()
        {
            var selectedPath = _casePath;
            _casePath = string.Empty;
            _cleanDraft = CaptureEditorSnapshot();
            if (!string.IsNullOrEmpty(selectedPath)) LoadCaseFromPath(selectedPath);
            else RefreshSceneLibrary();
        }

        internal bool LoadCaseFromPath(string path)
        {
            try
            {
                path = Path.GetFullPath(path);
                var source = File.ReadAllText(path);
                var document = BattleScenarioCodec.Parse(source);
                BattleScenarioDocumentValidator.ThrowIfInvalid(document);
                var scenePath = string.IsNullOrWhiteSpace(document.ScenarioRef) ? string.Empty
                    : BattleScenarioCodec.ResolveScenePath(path, document.ScenarioRef);
                var sceneSource = scenePath.Length == 0 ? null : File.ReadAllText(scenePath);
                var scene = sceneSource == null ? null : BattleScenarioCodec.ParseScene(sceneSource);
                if (scene != null) BattleScenarioDocumentValidator.ThrowIfInvalid(scene);
                LoadDocument(document, path, scenePath, scene);
                _undoStack.Clear();
                RememberSavedCase(source, scenePath, sceneSource);
                ClearWorkspaceReport();
                _result = "已加载：" + path;
                return true;
            }
            catch (Exception error)
            {
                _result = "加载用例失败：" + error.Message;
                return false;
            }
        }

        private void RememberSavedCase(string source, string scenePath, string? sceneSource)
        {
            _cleanDraft = CaptureEditorSnapshot();
            _savedCaseSource = source;
            _savedScenePath = scenePath;
            _savedSceneSource = sceneSource;
            _nextDraftStateRefresh = 0;
        }

        private bool HasSavedDraft => !string.IsNullOrEmpty(_casePath) && _savedCaseSource != null;

        private bool IsDraftDirty() => _cleanDraft != null && !SameDraft(CaptureEditorSnapshot(), _cleanDraft);

        private static bool SameDraft(EditorSnapshot left, EditorSnapshot right) =>
            left.DocumentJson == right.DocumentJson && left.ScenePath == right.ScenePath && left.SceneId == right.SceneId &&
            left.SceneDisplayName == right.SceneDisplayName && left.CasePath == right.CasePath;

        private void RefreshDisplayDraftState()
        {
            if (Event.current.type != EventType.Layout || EditorApplication.timeSinceStartup < _nextDraftStateRefresh) return;
            _nextDraftStateRefresh = EditorApplication.timeSinceStartup + 0.25;
            try
            {
                var current = CaptureEditorSnapshot();
                _displayDraftDirty = _cleanDraft != null && !SameDraft(current, _cleanDraft);
                _displayReportStale = _reportDraft != null && !SameDraft(current, _reportDraft);
            }
            catch
            {
                _displayDraftDirty = _displayReportStale = true;
            }
        }

        private static bool FileMatchesSavedText(string path, string? saved) =>
            saved != null && File.Exists(path) && File.ReadAllText(path) == saved;

        internal bool TryGetSavedCasePath(out string path)
        {
            path = string.Empty;
            if (!HasSavedDraft)
                _result = "请先选择或保存用例。";
            else if (IsDraftDirty())
                _result = "当前有未保存的修改。请先保存用例及其引用场景，或重新加载用例。";
            else if (!FileMatchesSavedText(_casePath, _savedCaseSource) ||
                (_savedSceneSource != null && !FileMatchesSavedText(_savedScenePath, _savedSceneSource)))
                _result = "磁盘上的用例或引用场景已变化，请重新加载用例。";
            else
                path = _casePath;
            return path.Length != 0;
        }

        internal void OpenSavedSkillPreview(bool alternate = false)
        {
            try
            {
                if (!TryGetSavedCasePath(out var path)) { OpenWorkspaceMessage(); return; }
                var open = alternate ? BattleScenarioEditorIntegration.AlternateSkillPreview?.Invoke(_tags)?.Open :
                    BattleScenarioEditorIntegration.OpenSkillPreview;
                if (open == null) _result = "项目未注册独立技能预览窗口。";
                else
                {
                    open(path);
                    _result = "已打开技能预览：" + Path.GetFileName(path);
                }
            }
            catch (Exception error)
            {
                _result = "无法打开技能预览：" + error.Message;
            }
        }

        internal void PlaySavedCase(bool previewOnly)
        {
            try
            {
                if (!TryGetSavedCasePath(out var path)) { OpenWorkspaceMessage(); return; }
                var play = BattleScenarioEditorIntegration.PlaySavedCase;
                if (play == null) _result = "项目未注册画面播放入口。";
                else if (!play(path, previewOnly)) _result = "未启动播放。";
                else _result = (previewOnly ? "已启动技能预览：" : "已启动交互播放：") + Path.GetFileName(path);
            }
            catch (Exception error)
            {
                _result = "无法播放：" + error.Message;
            }
        }

    }
}
#endif
