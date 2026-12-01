using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Editor.Platform.State;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 从保存到磁盘的场景运行 Console，维护每个场景的一份最新证据。
    /// </summary>
    internal sealed class BattleDebugLatestEvidence
    {
        private static readonly IEditorUserStateStore Preferences =
            EditorPrefsUserStateStore.ForExistingNamespace("AbilityKit.BattleDebug.LatestEvidence");
        private readonly BattleAnalysisExecution _execution;
        private BattleAnalysisExecution.Completion<MobaBattleScenarioRunner.LatestEvidenceExecution> _appliedCompletion;
        private readonly Dictionary<string, BattleScenarioCaseEntry> _scenes = new Dictionary<string, BattleScenarioCaseEntry>(StringComparer.Ordinal);
        private readonly HashSet<string> _selected = new HashSet<string>(StringComparer.Ordinal);
        private MobaBattleScenarioRunner.LatestEvidenceCase[] _results;
        private string _output;
        private string _search = string.Empty;
        private string _message;
        private string _runMessage;
        private string _log;
        private Vector2 _scroll;
        private Vector2 _sceneScroll;

        internal BattleDebugLatestEvidence(BattleAnalysisExecution execution) => _execution = execution;

        private bool _showScenarios = true;
        private bool _showAllResults;
        private bool _showAllSummaries;
        private const int ResultPreviewCount = 5;

        internal void Draw(Action<string, string, string, string> openArtifact)
        {
            if (_output == null)
            {
                var defaultPath = Path.Combine(Path.GetDirectoryName(BattleDebugScenarioRuns.DefaultAnalysisRoot()),
                    "latest", Hash128.Compute(Application.dataPath).ToString());
                _output = Preferences.GetString(Application.dataPath, defaultPath);
                ReloadScenes();
                ApplyCompletion();
            }

            using var scroll = new EditorGUILayout.ScrollViewScope(_scroll);
            _scroll = scroll.scrollPosition;
            BattleAnalysisVisuals.DrawHeading("溯源排查");
            if (_message != null) EditorGUILayout.HelpBox(_message, MessageType.Warning);
            if (_runMessage != null) EditorGUILayout.HelpBox(_runMessage, MessageType.Warning);
            if (_results != null) DrawResults(openArtifact);
            if (_log != null && Directory.Exists(_log) && GUILayout.Button("查看运行日志", EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                EditorUtility.RevealInFinder(_log);

            EditorGUILayout.Space(6);
            _showScenarios = EditorGUILayout.Foldout(_showScenarios, "选择场景并运行", true);
            if (!_showScenarios) return;
            EditorGUILayout.LabelField("Console 只读取已保存的场景；证据同名更新，不保留历史。", EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(_execution.RunningMode == BattleAnalysisExecution.Mode.LatestEvidence))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (BattleAnalysisDirectoryField.TryDraw("证据目录", "选择最新证据目录", _output, out var chosen) &&
                        chosen != _output)
                    {
                        _output = chosen;
                        Preferences.SetString(Application.dataPath, _output);
                        _results = null;
                        _message = _runMessage = _log = null;
                    }
                }
                DrawScenes(openArtifact);
                var selected = _selected.OrderBy(file => _scenes[file].Source, StringComparer.Ordinal).ToArray();
                var collision = FindConflictingName(selected);
                if (collision != null) EditorGUILayout.HelpBox($"选择中有同名场景：{collision}。请分开运行并使用不同目录。", MessageType.Warning);
                using (new EditorGUI.DisabledScope(selected.Length == 0 || collision != null || _execution.IsRunning))
                    if (BattleAnalysisVisuals.PrimaryButton(new GUIContent($"运行并更新证据（{selected.Length} 场）"), GUILayout.MinHeight(26)))
                        StartExecution(selected);
            }
        }

        private void DrawResults(Action<string, string, string, string> openArtifact)
        {
            var passed = 0;
            var failed = 0;
            var errors = 0;
            var noAssertions = 0;
            var updated = 0;
            foreach (var result in _results)
            {
                switch (result.status)
                {
                    case "passed": passed++; break;
                    case "failed": failed++; break;
                    case "error": errors++; break;
                    case "no-assertions": noAssertions++; break;
                }
                if (result.updated) updated++;
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("本次运行", EditorStyles.boldLabel);
                    GUILayout.FlexibleSpace();
                    var needsReview = failed + errors;
                    if (needsReview > 0)
                        BattleAnalysisVisuals.DrawTag($"{needsReview} 场需排查", BattleAnalysisVisuals.Tone.Attention);
                }
                BattleAnalysisVisuals.DrawOutcomeBar(_results.Length, passed, failed, errors, noAssertions);
                var unknown = _results.Length - passed - failed - errors - noAssertions;
                var counts = $"通过 {passed} · 失败 {failed} · 错误 {errors} · 无断言 {noAssertions}";
                EditorGUILayout.LabelField(unknown > 0 ? counts + $" · 未知 {unknown}" : counts, EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"已更新 {updated}/{_results.Length} 份证据", EditorStyles.miniLabel);
            }
            var visibleCount = _showAllResults ? _results.Length : Math.Min(_results.Length, ResultPreviewCount);
            for (var index = 0; index < visibleCount; index++)
            {
                var result = _results[index];
                using var row = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                using (new EditorGUILayout.HorizontalScope())
                {
                    var label = _scenes.TryGetValue(result.file, out var scene) ? scene.Label : Path.GetFileNameWithoutExtension(result.file);
                    BattleAnalysisVisuals.DrawMarker(result.status);
                    EditorGUILayout.LabelField(new GUIContent(label, result.file), GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
                    BattleAnalysisVisuals.DrawTag(BattleAnalysisVisuals.Status(result.status), BattleAnalysisVisuals.StatusTone(result.status));
                    using (new EditorGUI.DisabledScope(!result.updated))
                        if (BattleAnalysisVisuals.PrimaryButton(new GUIContent(result.updated ? "查看本次证据" : "本次未更新"), GUILayout.Width(102)))
                            Open(result.file, openArtifact, result.status);
                }
                if (!string.IsNullOrEmpty(result.summary) && (_showAllSummaries || BattleAnalysisVisuals.NeedsAttention(result.status) || !result.updated))
                    EditorGUILayout.LabelField(result.summary, EditorStyles.wordWrappedLabel);
                if (!string.IsNullOrEmpty(result.evidenceError))
                    EditorGUILayout.HelpBox(result.evidenceError + " 如有旧证据，已保留。", MessageType.Warning);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (_results.Length > ResultPreviewCount && GUILayout.Button(_showAllResults ? "仅显示首屏结果" :
                        $"展开其余 {_results.Length - ResultPreviewCount} 场", EditorStyles.miniButton))
                    _showAllResults = !_showAllResults;
                if (GUILayout.Button(_showAllSummaries ? "收起普通摘要" : "显示普通摘要", EditorStyles.miniButton))
                    _showAllSummaries = !_showAllSummaries;
                GUILayout.FlexibleSpace();
            }
        }

        private void DrawScenes(Action<string, string, string, string> openArtifact)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var search = BattleScenarioCaseLibraryView.DrawSearch(_search);
                if (search != _search) _sceneScroll = Vector2.zero;
                _search = search;
                if (GUILayout.Button("刷新", GUILayout.Width(54))) ReloadScenes();
            }
            var visible = BattleScenarioCaseEntry.Filter(_scenes.Values, _search).ToArray();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField($"显示 {visible.Length} / {_scenes.Count} 项 · 已选 {_selected.Count} 项", EditorStyles.miniLabel);
                if (GUILayout.Button("勾选搜索结果", GUILayout.Width(104))) _selected.UnionWith(visible.Select(entry => entry.Path));
                if (GUILayout.Button("清空", GUILayout.Width(54))) _selected.Clear();
            }
            using var scroll = new EditorGUILayout.ScrollViewScope(_sceneScroll, GUILayout.MaxHeight(300));
            _sceneScroll = scroll.scrollPosition;
            BattleScenarioCaseLibraryView.DrawEntries(visible, entry =>
            {
                using var row = new EditorGUILayout.HorizontalScope();
                var selected = _selected.Contains(entry.Path);
                if (BattleScenarioCaseLibraryView.DrawRow(entry.Label, entry.Metadata, entry.Tooltip, selected, multiSelect: true))
                {
                    if (selected) _selected.Remove(entry.Path);
                    else _selected.Add(entry.Path);
                }
                if (GUILayout.Button("查看磁盘证据", GUILayout.Width(102))) Open(entry.Path, openArtifact);
            });
        }

        private void ReloadScenes()
        {
            _message = null;
            _scenes.Clear();
            try
            {
                foreach (var assetPath in AssetDatabase.GetAllAssetPaths())
                {
                    if (!IsScenario(assetPath)) continue;
                    if (assetPath.StartsWith("Assets/", StringComparison.Ordinal))
                        AddScene(Path.Combine(Application.dataPath, assetPath.Substring("Assets/".Length)), assetPath);
                    else if (assetPath.StartsWith("Packages/", StringComparison.Ordinal))
                    {
                        var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(assetPath);
                        if (package != null && assetPath.StartsWith(package.assetPath + "/", StringComparison.Ordinal))
                            AddScene(Path.Combine(package.resolvedPath, assetPath.Substring(package.assetPath.Length + 1)), assetPath);
                    }
                }
                var flowDirectories = BattleScenarioEditorIntegration.CaseDirectories
                    .Append(MobaBattleScenarioRunner.ScenarioFlowDirectory())
                    .Select(Path.GetFullPath).Distinct(StringComparer.Ordinal);
                foreach (var directory in flowDirectories)
                {
                    if (!Directory.Exists(directory)) continue;
                    foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Where(IsScenario))
                    {
                        var label = Path.GetFileName(directory) + "/" + Path.GetRelativePath(directory, file).Replace('\\', '/');
                        AddScene(file, label);
                    }
                }
            }
            catch (Exception error) { _message = "读取场景列表失败：" + error.Message; }
            _selected.IntersectWith(_scenes.Keys);
        }

        private void AddScene(string file, string label)
        {
            var full = Path.GetFullPath(file);
            if (File.Exists(full) && !_scenes.ContainsKey(full)) _scenes.Add(full, BattleScenarioCaseEntry.Read(full, label));
        }

        private static bool IsScenario(string path) =>
            string.Equals(Path.GetExtension(path), ".battlescenario", StringComparison.OrdinalIgnoreCase);

        internal static string FindConflictingName(IEnumerable<string> files) => files.Select(Path.GetFileNameWithoutExtension)
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1)?.Key;

        private void StartExecution(string[] files)
        {
            if (_execution.IsRunning) return;
            _runMessage = _log = null;
            _results = null;
            try
            {
                var output = Path.GetFullPath(_output);
                _execution.TryStartLatest(output, () => MobaBattleScenarioRunner.ExecuteLatestEvidence(output, files));
            }
            catch (Exception error) { _runMessage = "未启动 Console：" + error.Message; }
        }

        internal void ApplyCompletion()
        {
            var completion = _execution.LastLatest;
            if (_output == null || completion == null || ReferenceEquals(completion, _appliedCompletion)) return;
            _appliedCompletion = completion;
            var result = completion.Result;
            _log = result?.LogDirectory;
            _results = null;
            if (!completion.IsForDirectory(_output))
                _runMessage = "本次运行使用了其他证据目录：" + completion.OutputRoot;
            else
            {
                _runMessage = result?.Error ?? completion.Error;
                _results = result?.Cases?.OrderBy(item => BattleAnalysisVisuals.ResultPriority(item.status, item.updated)).ToArray();
                _showAllResults = _showAllSummaries = false;
                if (_results?.Length > 0) _scroll = Vector2.zero;
            }
        }

        private void Open(string file, Action<string, string, string, string> openArtifact, string status = null)
        {
            try
            {
                var path = Path.Combine(_output, Path.GetFileNameWithoutExtension(file) + ".json");
                if (!File.Exists(path)) throw new FileNotFoundException("当前目录没有该场景的证据。", path);
                var title = _scenes.TryGetValue(file, out var scene) ? scene.Label : Path.GetFileNameWithoutExtension(file);
                openArtifact(File.ReadAllText(path), path, title, status);
                _message = null;
            }
            catch (Exception error) { _message = "打开证据失败：" + error.Message; }
        }

    }
}
