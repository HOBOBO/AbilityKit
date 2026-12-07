using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 执行 Console 场景、读取离线证据，并在触发器分析页只读观察当前本地战斗。
    /// </summary>
    public sealed class BattleAnalysisWindow : EditorWindow
    {
        private static readonly string[] Pages = { "溯源排查", "批次历史", "触发器分析" };
        private readonly BattleAnalysisExecution _execution = BattleAnalysisExecution.Shared;
        private readonly BattleDebugScenarioRuns _batchHistory = new BattleDebugScenarioRuns(BattleAnalysisExecution.Shared);
        private readonly BattleDebugLatestEvidence _latestEvidence = new BattleDebugLatestEvidence(BattleAnalysisExecution.Shared);
        private readonly BattleOfflineInvestigationPage _investigation = new BattleOfflineInvestigationPage();
        private readonly BattleTriggerAnalysisPage _triggerAnalysis = new BattleTriggerAnalysisPage();
        [SerializeField] private bool _showBatch;
        [SerializeField] private bool _showTriggerAnalysis;
        private BattleDebugViewer _viewer;
        private string _lastArtifactPath;
        private string _openError;
        private string _caseTitle;
        private string _caseStatus;
        private string _issueSummary;
        private BattleOfflineInvestigation.Clue _firstFailure;
        private bool _showEvidenceDetails;

        [MenuItem("Tools/AbilityKit/示例/MOBA/战斗/战斗分析")]
        internal static void Open() => GetWindow<BattleAnalysisWindow>("战斗分析");

        internal static void OpenLiveTriggers()
        {
            var window = GetWindow<BattleAnalysisWindow>("战斗分析");
            if (!window._viewer.HasEvidence)
            {
                window._showTriggerAnalysis = true;
                window._triggerAnalysis.ShowLive();
            }
            window.Repaint();
        }

        private void OnEnable()
        {
            wantsMouseMove = true;
            minSize = new Vector2(440f, 380f);
            _viewer = new BattleDebugViewer(this, live: false);
            EditorApplication.update += PollExecutions;
        }

        private void OnDisable()
        {
            EditorApplication.update -= PollExecutions;
            EditorApplication.delayCall -= BrowseArtifact;
            _viewer?.Dispose();
            _viewer = null;
            _investigation.Reset(null);
        }

        private void PollExecutions()
        {
            if (_triggerAnalysis.Poll()) Repaint();
            if (!_execution.Poll()) return;
            _batchHistory.ApplyCompletion();
            _latestEvidence.ApplyCompletion();
            Repaint();
        }

        private void OnInspectorUpdate()
        {
            if (_showTriggerAnalysis && _triggerAnalysis.IsLive && _viewer?.HasEvidence == false) Repaint();
        }

        private void OnGUI()
        {
            if (_viewer == null) return;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (_viewer.HasEvidence)
                {
                    var back = _showEvidenceDetails ? "返回排查" : _showTriggerAnalysis ? "返回触发器分析" : _showBatch ? "返回批次历史" : "返回溯源排查";
                    if (GUILayout.Button(back, EditorStyles.toolbarButton))
                    {
                        if (_showEvidenceDetails) _showEvidenceDetails = false;
                        else
                        {
                            _viewer.CloseEvidence();
                            _investigation.Reset(null);
                            _issueSummary = null;
                            _firstFailure = null;
                        }
                        _openError = null;
                    }
                    else
                    {
                        var path = _viewer.EvidencePath;
                        var view = _showEvidenceDetails ? "证据工作区" : "单场排查";
                        GUILayout.Label(new GUIContent(view + " / " + Path.GetFileName(path), path), EditorStyles.miniBoldLabel,
                            GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
                    }
                }
                else
                {
                    var page = GUILayout.Toolbar(_showTriggerAnalysis ? 2 : _showBatch ? 1 : 0, Pages, EditorStyles.toolbarButton);
                    _showBatch = page == 1;
                    _showTriggerAnalysis = page == 2;
                }

                GUILayout.FlexibleSpace();
                if (_execution.RunningMode is BattleAnalysisExecution.Mode mode)
                    GUILayout.Label(mode == BattleAnalysisExecution.Mode.BatchHistory ? "Console：正在批跑" : "Console：正在更新证据", EditorStyles.miniLabel);
                if (GUILayout.Button("打开证据或问题包…", EditorStyles.toolbarButton))
                    EditorApplication.delayCall += BrowseArtifact;
            }

            if (_openError != null) EditorGUILayout.HelpBox(_openError, MessageType.Error);
            if (_viewer.HasEvidence)
            {
                if (_issueSummary != null)
                {
                    EditorGUILayout.HelpBox(_issueSummary, MessageType.Info);
                    if (_firstFailure != null && GUILayout.Button("定位首条已记录失败 · " + _firstFailure.FrameLabel))
                        LocateEvent(_firstFailure);
                }
                if (_showEvidenceDetails) _viewer.Draw();
                else _investigation.Draw(position.width, _caseTitle, _caseStatus,
                    () => _showEvidenceDetails = true, LocateTrace, LocateEvent, Repaint);
            }
            else if (_showTriggerAnalysis) _triggerAnalysis.Draw(OpenTriggerEvidence);
            else if (_showBatch) _batchHistory.Draw(position.width, OpenEvidence);
            else _latestEvidence.Draw(OpenEvidence);
        }

        private void OpenEvidence(string json, string path, string title = null, string status = null)
        {
            var issue = MobaBattleIssueBundle.Read(json, out var evidence);
            _viewer.OpenEvidence(evidence, path);
            var investigation = _viewer.CreateInvestigation();
            _investigation.Reset(investigation);
            _issueSummary = issue?.Describe(MobaBattleIssueBundle.ReadProjectFingerprint(Application.dataPath), Application.version);
            _firstFailure = issue == null ? null : investigation?.Find(0, BattleOfflineInvestigation.Filter.Attention, string.Empty)
                .FirstOrDefault(clue => clue.Event.HasValue &&
                    (clue.Event.Value.Outcome == BattleDiagnosticEventOutcome.Failed ||
                     clue.Event.Value.Kind == BattleDiagnosticEventKind.SkillFailure ||
                     clue.Event.Value.Kind == BattleDiagnosticEventKind.Exception));
            _caseTitle = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(path) : title;
            _caseStatus = status;
            _showEvidenceDetails = false;
            _lastArtifactPath = path;
            _openError = null;
        }

        private void LocateTrace(long rootId, long contextId, int frame)
        {
            _viewer.LocateOfflineTrace(rootId, contextId, frame);
            _showEvidenceDetails = true;
        }

        private void LocateEvent(BattleOfflineInvestigation.Clue clue)
        {
            _viewer.LocateOfflineEvent(clue);
            _showEvidenceDetails = true;
        }

        private void OpenTriggerEvidence(string json, string path, string title, string status, BattleDiagnosticEvent sample)
        {
            OpenEvidence(json, path, title, status);
            if (_viewer.LocateOfflineTriggerEvent(in sample)) _showEvidenceDetails = true;
            else _openError = "归档记录已变化，未定位到此前选中的证据。";
        }

        private void BrowseArtifact()
        {
            if (_viewer == null) return;
            var initialDirectory = string.IsNullOrEmpty(_lastArtifactPath)
                ? Application.dataPath : Path.GetDirectoryName(_lastArtifactPath);
            var path = EditorUtility.OpenFilePanel("打开战斗证据或问题包", initialDirectory, "json");
            if (string.IsNullOrEmpty(path)) return;
            try { OpenEvidence(File.ReadAllText(path, Encoding.UTF8), path); }
            catch (MobaBattleDiagnosticArtifactException error)
            {
                _openError = $"打开失败 [{error.ErrorCode}]：{error.Message}";
            }
            catch (Exception error) { _openError = $"打开失败：{error.Message}"; }
            Repaint();
        }
    }

    /// <summary>
    /// 将同一次会话的诊断和版本线索封装在单个 JSON 中；不装载配置或执行回放。
    /// </summary>
    internal sealed class MobaBattleIssueBundle
    {
        private const string Format = "abilitykit.moba.battle-issue";
        private static readonly string[] FingerprintFiles =
        {
            "luban/moba/skills.json", "moba/skill_flows.json", "ability/ability_trigger_plans.json"
        };

        private readonly JObject _meta;

        private MobaBattleIssueBundle(JObject meta) => _meta = meta;

        internal static string Write(BattleDiagnosticSessionSnapshot snapshot, string fingerprint, string projectVersion)
        {
            var info = snapshot.SessionInfo;
            return new JObject
            {
                ["format"] = Format,
                ["version"] = 1,
                ["metadata"] = new JObject
                {
                    ["exportedUtc"] = DateTime.UtcNow.ToString("O"),
                    ["sessionId"] = info.Scope.SessionId,
                    ["worldId"] = info.Scope.WorldId,
                    ["worldEpoch"] = info.Scope.WorldEpoch,
                    ["buildId"] = info.BuildId,
                    ["projectVersion"] = projectVersion,
                    ["projectFingerprint"] = fingerprint,
                    ["inputEventCount"] = snapshot.Events.Events.Count(item => item.Kind == BattleDiagnosticEventKind.InputCommand),
                    ["evictedEvents"] = snapshot.Events.Metrics.EvictedCount,
                    ["rejectedEvents"] = snapshot.Events.Metrics.RejectedCount
                },
                ["evidence"] = JObject.Parse(MobaBattleDiagnosticArtifactCodec.ExportSnapshotToString(snapshot))
            }.ToString(Formatting.None);
        }

        internal static MobaBattleIssueBundle Read(string json, out string evidence)
        {
            var root = JObject.Parse(json);
            if (root["format"]?.Value<string>() != Format)
            {
                evidence = json;
                return null;
            }
            if (root["version"]?.Value<int>() != 1 || !(root["metadata"] is JObject meta) ||
                !(root["evidence"] is JObject artifact))
                throw new InvalidDataException("问题包版本不受支持，或缺少会话元数据 / 诊断证据。");
            evidence = artifact.ToString(Formatting.None);
            return new MobaBattleIssueBundle(meta);
        }

        internal string Describe(string projectFingerprint, string projectVersion)
        {
            var captured = _meta.Value<string>("projectFingerprint");
            var capturedVersion = _meta.Value<string>("projectVersion");
            var comparison = string.IsNullOrEmpty(captured) || string.IsNullOrEmpty(projectFingerprint)
                ? "关键配置指纹不可比对" : captured == projectFingerprint ? "关键配置指纹一致" : "关键配置指纹不匹配";
            if (!string.IsNullOrEmpty(capturedVersion) && capturedVersion != projectVersion) comparison += "；项目版本不匹配";
            var build = _meta.Value<string>("buildId");
            return $"仅诊断证据，不可直接回放 · {comparison}\n" +
                   $"会话：{_meta.Value<string>("sessionId")} / {_meta.Value<string>("worldId")} · 构建：{(string.IsNullOrEmpty(build) ? "未记录" : build)}\n" +
                   $"输入事件：{_meta.Value<long>("inputEventCount")} · 淘汰/拒收：{_meta.Value<long>("evictedEvents")}/{_meta.Value<long>("rejectedEvents")}";
        }

        internal static string ReadProjectFingerprint(string dataPath)
        {
            try
            {
                var resources = Path.GetFullPath(Path.Combine(dataPath, "../Packages/com.abilitykit.demo.moba.view.runtime/Resources"));
                using var sha = SHA256.Create();
                var hashes = new StringBuilder();
                foreach (var relative in FingerprintFiles)
                {
                    using var input = File.OpenRead(Path.Combine(resources, relative));
                    hashes.Append(relative).Append(':').Append(BitConverter.ToString(sha.ComputeHash(input))).Append('\n');
                }
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(hashes.ToString())));
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
