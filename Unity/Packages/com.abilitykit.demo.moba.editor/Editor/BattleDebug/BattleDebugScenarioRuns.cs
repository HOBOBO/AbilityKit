using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.BattleScenario;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Editor.Platform.State;
using AbilityKit.Editor.Platform.UI;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 只枚举已发布的 Console 批次；单场文件在显式选择前不读取。
    /// </summary>
    internal sealed class BattleDebugScenarioRunCatalog
    {
        private readonly List<MobaScenarioRunIndex> _runs = new List<MobaScenarioRunIndex>();
        public IReadOnlyList<MobaScenarioRunIndex> Runs => _runs;
        public string Root { get; private set; }
        public int UnreadableCount { get; private set; }

        public MobaScenarioRunIndex Find(string runId) =>
            _runs.Find(run => string.Equals(run.runId, runId, StringComparison.Ordinal));

        public void Refresh(string root)
        {
            Root = null;
            _runs.Clear();
            UnreadableCount = 0;
            var full = Path.GetFullPath(root);
            if (!Directory.Exists(full)) return;
            if (IsReparsePoint(full)) throw new IOException("结果目录不能是重解析点。");
            Root = full;
            foreach (var directory in Directory.EnumerateDirectories(full))
            {
                var name = Path.GetFileName(directory);
                if (name.StartsWith(".", StringComparison.Ordinal)) continue;
                try
                {
                    if (IsReparsePoint(directory)) continue;
                    var indexPath = Path.Combine(directory, MobaScenarioRunIndex.FileName);
                    if (!File.Exists(indexPath) || IsReparsePoint(indexPath)) continue;
                    if (new FileInfo(indexPath).Length > 16 * 1024 * 1024) throw new IOException("批次索引过大。");

                    var index = JsonConvert.DeserializeObject<MobaScenarioRunIndex>(File.ReadAllText(indexPath));
                    if (index == null || index.suiteId != MobaScenarioRunIndex.Suite) continue;
                    if (index.schemaVersion != 1 || index.runId != name || index.cases == null || index.counts == null)
                        throw new InvalidDataException("批次索引无效或版本不受支持。");
                    _runs.Add(index);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is JsonException)
                {
                    UnreadableCount++;
                }
            }
            _runs.Sort((left, right) => string.CompareOrdinal(right.runId, left.runId));
        }

        /// <summary>
        /// 解析批次内现有文件，拒绝跨批次引用及经过重解析点的路径。
        /// </summary>
        public string ResolveFile(MobaScenarioRunIndex run, string relative)
        {
            if (Root == null || !_runs.Contains(run) || string.IsNullOrWhiteSpace(relative))
                throw new InvalidDataException("当前批次没有可读的文件引用。");
            if (IsReparsePoint(Root)) throw new IOException("结果目录不能是重解析点。");
            var path = Path.Combine(Root, run.runId);
            if (IsReparsePoint(path)) throw new IOException("批次目录不能是重解析点。");
            foreach (var part in relative.Split('/'))
            {
                if (part.Length == 0 || part == "." || part == ".." || part.EndsWith(".", StringComparison.Ordinal) ||
                    part.EndsWith(" ", StringComparison.Ordinal) || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    part.Contains("\\") || part.Contains(":"))
                    throw new InvalidDataException("文件引用必须是批次内的相对路径。");
                path = Path.Combine(path, part);
                if (IsReparsePoint(path)) throw new IOException("批次文件路径不能经过重解析点。");
            }
            if (!File.Exists(path)) throw new FileNotFoundException("批次记录引用的文件不存在。", relative);
            return path;
        }

        private static bool IsReparsePoint(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    }

    /// <summary>
    /// 分开配置场景预设和持久分析库；只响应显式执行操作启动 Console。
    /// </summary>
    internal sealed class BattleDebugScenarioRuns
    {
        private static readonly IEditorUserStateStore Preferences =
            EditorPrefsUserStateStore.ForExistingNamespace("AbilityKit.BattleDebug.ScenarioAnalysis");
        private static readonly string[] EvidenceModes = { "failed", "none", "all" };
        private static readonly string[] EvidenceLabels = { "失败留证", "仅判定", "全量留证" };
        private readonly BattleAnalysisExecution _execution;
        private BattleAnalysisExecution.Completion<MobaBattleScenarioRunner.ArchiveBatchExecution> _appliedCompletion;
        private readonly BattleDebugScenarioRunCatalog _catalog = new BattleDebugScenarioRunCatalog();
        private readonly HashSet<string> _selectedCases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string _root;
        private string _presetDirectory;
        private readonly Dictionary<string, BattleScenarioCaseEntry> _presets = new Dictionary<string, BattleScenarioCaseEntry>(StringComparer.Ordinal);
        private string _presetSearch = string.Empty;
        private string _presetError;
        private string _executionMessage;
        private string _executionLog;
        private bool _allCases = true;
        private bool _showRunSettings;
        private int _evidence;
        private string _message;
        private string _detail;
        private string _detailError;
        private readonly EditorSearchState _search = new EditorSearchState();
        private CaseFilter _filter;
        private MobaScenarioRunIndex _run;
        private MobaScenarioRunIndex.Case _entry;
        private Vector2 _pageScroll;
        private Vector2 _scroll;
        private Vector2 _detailScroll;
        private Vector2 _caseScroll;

        private enum CaseFilter { All, Attention, Passed, Failed, Error, NoAssertions }

        internal BattleDebugScenarioRuns(BattleAnalysisExecution execution) => _execution = execution;

        internal static string DefaultAnalysisRoot() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AbilityKit", "BattleAnalysis", "MOBA", "runs");

        public void Draw(float width, Action<string, string, string, string> openArtifact)
        {
            if (width >= 720f)
            {
                DrawPage(width, true, openArtifact);
                return;
            }

            using var scroll = new EditorGUILayout.ScrollViewScope(_pageScroll);
            _pageScroll = scroll.scrollPosition;
            DrawPage(width, false, openArtifact);
        }

        private void DrawPage(float width, bool wide, Action<string, string, string, string> openArtifact)
        {
            if (_root == null)
            {
                _root = Preferences.GetString(PreferenceKey("Root"), DefaultAnalysisRoot());
                _presetDirectory = Preferences.GetString(PreferenceKey("Presets"), MobaBattleScenarioRunner.DefaultArchivePresetDirectory());
                ReloadPresets();
                Refresh();
                _showRunSettings = _catalog.Runs.Count == 0;
                ApplyCompletion();
            }

            BattleAnalysisVisuals.DrawHeading("批次历史");
            using (new EditorGUI.DisabledScope(_execution.RunningMode == BattleAnalysisExecution.Mode.BatchHistory))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (BattleAnalysisDirectoryField.TryDraw("分析库", "选择分析库", _root, out var chosen))
                    {
                        _root = chosen;
                        Preferences.SetString(PreferenceKey("Root"), _root);
                        _executionMessage = null;
                        Refresh();
                    }
                    if (GUILayout.Button("刷新批次", GUILayout.Width(74)))
                    {
                        ReloadPresets();
                        Refresh();
                    }
                }
            }
            _showRunSettings = EditorGUILayout.Foldout(_showRunSettings, "新建 Console 批次", true);
            if (_showRunSettings) DrawRunSettings();
            if (_executionMessage != null)
            {
                EditorGUILayout.HelpBox(_executionMessage, MessageType.Info);
                if (!string.IsNullOrEmpty(_executionLog) && Directory.Exists(_executionLog) && GUILayout.Button("查看运行日志"))
                    EditorUtility.RevealInFinder(_executionLog);
            }
            if (!string.IsNullOrEmpty(_message)) EditorGUILayout.HelpBox(_message, MessageType.Info);
            if (_catalog.Runs.Count == 0) return;

            DrawRunOverview();
            if (wide)
            {
                using var columns = new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true));
                DrawCaseList(GUILayout.Width(Mathf.Clamp(width * 0.43f, 300f, 480f)), GUILayout.ExpandHeight(true));
                DrawSelectedCase(true, openArtifact);
            }
            else
            {
                DrawCaseList(GUILayout.MaxHeight(155f));
                DrawSelectedCase(false, openArtifact);
            }
        }

        private void DrawRunSettings()
        {
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            using var disabled = new EditorGUI.DisabledScope(_execution.RunningMode == BattleAnalysisExecution.Mode.BatchHistory);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (BattleAnalysisDirectoryField.TryDraw("预设目录", "选择预设目录", _presetDirectory, out var chosen))
                {
                    _presetDirectory = chosen;
                    Preferences.SetString(PreferenceKey("Presets"), _presetDirectory);
                    _selectedCases.Clear();
                    ReloadPresets();
                }
                if (GUILayout.Button("刷新预设", GUILayout.Width(74))) ReloadPresets();
            }
            DrawExecutionControls();
        }

        private void DrawRunOverview()
        {
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            var runIndex = 0;
            var labels = new string[_catalog.Runs.Count];
            for (var index = 0; index < labels.Length; index++)
            {
                var run = _catalog.Runs[index];
                labels[index] = $"{run.startedAt} · {run.counts.total} 场 · {run.counts.failed} 失败 / {run.counts.errors} 错误 · {run.runId}";
                if (ReferenceEquals(_run, run)) runIndex = index;
            }
            var selected = _catalog.Runs[EditorGUILayout.Popup("批次", runIndex, labels)];
            if (!ReferenceEquals(selected, _run)) SelectRun(selected);
            var counts = _run.counts;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("批次验收", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (counts.failed + counts.errors > 0)
                    BattleAnalysisVisuals.DrawTag($"{counts.failed + counts.errors} 场需排查", BattleAnalysisVisuals.Tone.Attention);
            }
            BattleAnalysisVisuals.DrawOutcomeBar(counts.total, counts.passed, counts.failed, counts.errors, counts.noAssertions);
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawFilter(CaseFilter.All, "全部", counts.total);
                DrawFilter(CaseFilter.Attention, "需排查", counts.failed + counts.errors);
                DrawFilter(CaseFilter.Passed, "通过", counts.passed);
                DrawFilter(CaseFilter.Failed, "失败", counts.failed);
                DrawFilter(CaseFilter.Error, "错误", counts.errors);
                DrawFilter(CaseFilter.NoAssertions, "无断言", counts.noAssertions);
            }
            var mode = Array.IndexOf(EvidenceModes, _run.evidenceMode);
            var evidencePolicy = mode >= 0 ? EvidenceLabels[mode] : "未标明";
            EditorGUILayout.LabelField($"{evidencePolicy} · 批次耗时 {_run.durationMs / 1000d:F1} s", EditorStyles.miniLabel);
        }

        private void DrawFilter(CaseFilter filter, string label, int count)
        {
            if (GUILayout.Toggle(_filter == filter, $"{label} {count}", EditorStyles.miniButton, GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true)) &&
                _filter != filter)
            {
                _filter = filter;
                _scroll = Vector2.zero;
            }
        }

        private void DrawCaseList(params GUILayoutOption[] options)
        {
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, options);
            using (new EditorGUILayout.HorizontalScope())
            {
                var search = BattleScenarioCaseLibraryView.DrawSearch(_search.Text);
                if (search != _search.Text) _scroll = Vector2.zero;
                _search.Text = search;
            }
            var query = BattleScenarioCaseEntry.SplitQuery(_search.Text);
            var visible = _run.cases.Where(entry => entry != null && Matches(entry, query)).ToArray();
            EditorGUILayout.LabelField($"显示 {visible.Length} / {_run.cases.Length} 项", EditorStyles.miniLabel);
            using var scroll = new EditorGUILayout.ScrollViewScope(_scroll);
            _scroll = scroll.scrollPosition;
            foreach (var entry in visible)
            {
                using var row = new EditorGUILayout.HorizontalScope();
                var tooltip = $"{BattleAnalysisVisuals.Status(entry.status)} · {Evidence(entry.evidenceStatus)}\n{entry.scenario}";
                var selected = ReferenceEquals(entry, _entry);
                BattleAnalysisVisuals.DrawMarker(selected ? BattleAnalysisVisuals.Tone.Focus : BattleAnalysisVisuals.StatusTone(entry.status));
                if (BattleScenarioCaseLibraryView.DrawRow(FindPreset(entry)?.Label ?? entry.caseId, entry.caseId, tooltip, selected) && !selected)
                    SelectCase(entry);
                GUILayout.Label(BattleAnalysisVisuals.Status(entry.status), EditorStyles.miniLabel, GUILayout.Width(56f));
            }
            if (visible.Length == 0) EditorGUILayout.HelpBox("没有匹配的用例。清除搜索或切换到「全部」。", MessageType.Info);
        }

        private void DrawSelectedCase(bool wide, Action<string, string, string, string> openArtifact)
        {
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.ExpandHeight(wide), GUILayout.ExpandWidth(true));
            if (_entry == null || !Matches(_entry, BattleScenarioCaseEntry.SplitQuery(_search.Text)))
            {
                EditorGUILayout.LabelField("用例明细", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("从用例列表选择一项，查看验收结果和离线证据。", MessageType.Info);
                return;
            }

            BattleAnalysisVisuals.DrawHeading(FindPreset(_entry)?.Label ?? _entry.caseId);
            using (new EditorGUILayout.HorizontalScope())
            {
                BattleAnalysisVisuals.DrawTag(BattleAnalysisVisuals.Status(_entry.status), BattleAnalysisVisuals.StatusTone(_entry.status));
                GUILayout.Label(new GUIContent($"证据：{Evidence(_entry.evidenceStatus)}", $"{_entry.caseId}\n{_entry.scenario}"), EditorStyles.miniLabel);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(_entry.diagnosticUri)))
                    if (BattleAnalysisVisuals.PrimaryButton(new GUIContent("打开单场证据"), GUILayout.MinHeight(24)))
                        OpenSelectedEvidence(openArtifact);
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(_entry.summaryUri)))
                    if (GUILayout.Button(_detail == null ? "查看验收明细" : "收起验收明细")) ReadDetail();
            }
            if (wide)
            {
                using var scroll = new EditorGUILayout.ScrollViewScope(_detailScroll);
                _detailScroll = scroll.scrollPosition;
                DrawDetailText();
            }
            else DrawDetailText();
        }

        private void DrawDetailText()
        {
            if (_detailError != null) EditorGUILayout.HelpBox(_detailError, MessageType.Warning);
            if (!string.IsNullOrEmpty(_entry.summary)) EditorGUILayout.LabelField(_entry.summary, EditorStyles.wordWrappedLabel);
            if (_detail != null) EditorGUILayout.LabelField(_detail, EditorStyles.wordWrappedLabel);
        }

        private void OpenSelectedEvidence(Action<string, string, string, string> openArtifact)
        {
            _detailError = null;
            try
            {
                var file = _catalog.ResolveFile(_run, _entry.diagnosticUri);
                openArtifact(File.ReadAllText(file), file, FindPreset(_entry)?.Label ?? _entry.caseId, _entry.status);
            }
            catch (Exception error) { _detailError = "打开证据失败：" + error.Message; }
        }

        private static string PreferenceKey(string name) => name + "." + Application.dataPath;

        private void ReloadPresets()
        {
            _presetError = null;
            _presets.Clear();
            try
            {
                var directory = Path.GetFullPath(_presetDirectory);
                var folder = Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                foreach (var file in BattleScenarioFiles.ListCases(directory))
                {
                    var name = Path.GetFileName(file);
                    _presets.Add(name, BattleScenarioCaseEntry.Read(file, Path.Combine(folder, Path.GetRelativePath(directory, file))));
                }
            }
            catch (Exception error)
            {
                _presets.Clear();
                _presetError = "无法读取该预设目录：" + error.Message;
            }
            _selectedCases.IntersectWith(_presets.Values.Select(entry => entry.FileName));
        }

        private void DrawExecutionControls()
        {
            if (_presetError != null) EditorGUILayout.HelpBox(_presetError, MessageType.Warning);
            using (new EditorGUILayout.HorizontalScope())
            {
                _allCases = EditorGUILayout.ToggleLeft($"运行目录内全部用例（{_presets.Count}）", _allCases, GUILayout.MinWidth(184));
                _evidence = EditorGUILayout.Popup(_evidence, EvidenceLabels, GUILayout.Width(100));
                using (new EditorGUI.DisabledScope(_execution.IsRunning ||
                    (_allCases ? _presets.Count == 0 : _selectedCases.Count == 0)))
                    if (GUILayout.Button("批量执行", GUILayout.Width(88))) StartExecution();
            }
            if (_allCases || _presets.Count == 0) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                var search = BattleScenarioCaseLibraryView.DrawSearch(_presetSearch);
                if (search != _presetSearch) _caseScroll = Vector2.zero;
                _presetSearch = search;
            }
            var visible = BattleScenarioCaseEntry.Filter(_presets.Values, _presetSearch).ToArray();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField($"显示 {visible.Length} / {_presets.Count} 项 · 已选 {_selectedCases.Count} 项", EditorStyles.miniLabel);
                if (GUILayout.Button("勾选搜索结果", GUILayout.Width(104))) _selectedCases.UnionWith(visible.Select(entry => entry.FileName));
                if (GUILayout.Button("清空", GUILayout.Width(54))) _selectedCases.Clear();
            }
            using var scroll = new EditorGUILayout.ScrollViewScope(_caseScroll, GUILayout.MaxHeight(240));
            _caseScroll = scroll.scrollPosition;
            BattleScenarioCaseLibraryView.DrawEntries(visible, entry =>
            {
                var selected = _selectedCases.Contains(entry.FileName);
                if (!BattleScenarioCaseLibraryView.DrawRow(entry.Label, entry.Metadata, entry.Tooltip, selected, multiSelect: true)) return;
                if (selected) _selectedCases.Remove(entry.FileName);
                else _selectedCases.Add(entry.FileName);
            });
        }

        private void StartExecution()
        {
            if (_execution.IsRunning) return;
            _executionMessage = _executionLog = null;
            try
            {
                var root = Path.GetFullPath(_root);
                var presets = Path.GetFullPath(_presetDirectory);
                ValidateBatchDirectories(presets, root);
                var selected = _allCases ? Array.Empty<string>() : _presets.Values.Select(entry => entry.FileName)
                    .Where(_selectedCases.Contains).OrderBy(name => name, StringComparer.Ordinal).ToArray();
                _execution.TryStartBatch(root, () =>
                    MobaBattleScenarioRunner.ExecuteArchiveBatch(presets, root, EvidenceModes[_evidence], selected));
            }
            catch (Exception error) { _executionMessage = "未启动批次：" + error.Message; }
        }

        internal static void ValidateBatchDirectories(string presets, string root)
        {
            var prefix = presets.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var destination = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new IOException("分析库不能放在预设目录中。");
        }

        /// <summary>
        /// 在编辑器主线程按 Console 回执定位批次；退出码非零也允许查看已发布结果。
        /// </summary>
        internal void ApplyCompletion()
        {
            var completion = _execution.LastBatch;
            if (_root == null || completion == null || ReferenceEquals(completion, _appliedCompletion)) return;
            _appliedCompletion = completion;
            var result = completion.Result;
            _executionLog = result?.LogDirectory;
            if (!completion.IsForDirectory(_root))
                _executionMessage = "本次批次使用了其他分析库：" + completion.OutputRoot;
            else if (!string.IsNullOrEmpty(result?.RunId))
            {
                Refresh(result.RunId);
                if (_run?.runId == result.RunId)
                {
                    _search.Clear();
                    _filter = _run.counts.failed + _run.counts.errors > 0 ? CaseFilter.Attention : CaseFilter.All;
                    _showRunSettings = false;
                    _executionMessage = $"已选中本次批次（Console 退出码 {result.ExitCode}）。";
                }
                else _executionMessage = "Console 已发布批次，但分析库没有读到回执指向的索引；请查看运行日志。";
            }
            else _executionMessage = result?.Error ?? completion.Error ?? "Console 没有返回可定位的批次。";
        }

        private void Refresh(string preferredRun = null)
        {
            var runId = preferredRun ?? _run?.runId;
            try
            {
                _catalog.Refresh(_root);
                var selected = _catalog.Find(runId);
                SelectRun(selected ?? (_catalog.Runs.Count > 0 ? _catalog.Runs[0] : null));
                _message = _catalog.Runs.Count == 0 ? "没有已发布的 Console 场景批次。" : null;
                if (_catalog.UnreadableCount > 0) _message = $"跳过 {_catalog.UnreadableCount} 个无法读取的批次索引。";
            }
            catch (Exception error) { _message = "读取结果目录失败：" + error.Message; }
        }

        private void ReadDetail()
        {
            _detailError = null;
            if (_detail != null) { _detail = null; return; }
            try
            {
                var file = _catalog.ResolveFile(_run, _entry.summaryUri);
                if (new FileInfo(file).Length > 512 * 1024) throw new IOException("摘要过大，请在结果目录中打开文件。");
                _detail = File.ReadAllText(file);
            }
            catch (Exception error) { _detailError = "读取验收明细失败：" + error.Message; }
        }

        private void SelectRun(MobaScenarioRunIndex run)
        {
            if (run != null && !string.Equals(_run?.runId, run.runId, StringComparison.Ordinal))
                _filter = run.counts.failed + run.counts.errors > 0 ? CaseFilter.Attention : CaseFilter.All;
            _run = run;
            SelectCase(null);
            _scroll = Vector2.zero;
        }

        private void SelectCase(MobaScenarioRunIndex.Case entry)
        {
            _entry = entry;
            _detail = _detailError = null;
            _detailScroll = Vector2.zero;
        }

        private BattleScenarioCaseEntry FindPreset(MobaScenarioRunIndex.Case entry) =>
            !string.IsNullOrEmpty(entry.scenario) && _presets.TryGetValue(entry.scenario, out var preset) &&
            string.Equals(entry.caseId, preset.CaseId, StringComparison.Ordinal) ? preset : null;

        private bool Matches(MobaScenarioRunIndex.Case entry, string[] query) =>
            (_filter switch
            {
                CaseFilter.Attention => BattleAnalysisVisuals.NeedsAttention(entry.status),
                CaseFilter.Passed => entry.status == "passed",
                CaseFilter.Failed => entry.status == "failed",
                CaseFilter.Error => entry.status == "error",
                CaseFilter.NoAssertions => entry.status == "no-assertions",
                _ => true
            }) && (FindPreset(entry)?.Matches(query) ?? _search.Matches(entry.caseId, entry.scenario));

        private static string Evidence(string status) => status switch
        {
            "available" => "已保留", "not-retained" => "未保留", "not-captured" => "未采集", "error" => "采集/导出失败", _ => "未知"
        };
    }
}
