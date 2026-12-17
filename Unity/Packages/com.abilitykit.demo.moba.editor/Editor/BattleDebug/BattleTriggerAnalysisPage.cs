using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.EnvironmentModel;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Game.Battle;
using AbilityKit.Game.Editor.Diagnostics;
using AbilityKit.Triggering.Runtime.Plan.Json;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 在现有战斗分析窗口浏览实时注册、发布引用及已保留的批跑证据。
    /// </summary>
    internal sealed class BattleTriggerAnalysisPage
    {
        private static readonly string[] Modes = { "实时监视", "离线总览" };
        private static readonly string[] GroupModes = { "按对象", "按事件 / 阶段" };
        private static readonly string[] LiveKinds = { "全部", "实际订阅", "实例回调" };
        private readonly BattleTriggerAnalysisIndex _index = new();
        private readonly BattleDebugScenarioRunCatalog _catalog = new();
        private readonly List<string> _readErrors = new();
        private readonly Dictionary<(bool ByOwner, string Group), bool> _foldouts = new();
        private readonly LiveSnapshots _monitor = new();
        private string _archiveRoot = BattleDebugScenarioRuns.DefaultAnalysisRoot();
        private TriggerPlanJsonDatabase _plans;
        private string _configError;
        private bool _catalogLoaded;
        private string _catalogError;
        private MobaScenarioRunIndex _evidenceRun;
        private int _runIndex;
        private int _nextCase;
        private int _availableCases;
        private int _unavailableCases;
        private int _limitedCases;
        private bool _loading;
        private string _liveSearch = string.Empty;
        private string _offlineSearch = string.Empty;
        private int _selectedPlan;
        private int _focusedPlan;
        private int _liveKind;
        private string _selectedLiveRow;
        private Vector2 _liveScroll;
        private Vector2 _offlineScroll;
        private bool _byOwner = true;
        private bool? _expandGroups;

        internal bool IsLive { get; private set; } = true;

        internal void ShowLive()
        {
            IsLive = true;
        }

        internal bool Poll()
        {
            if (!_loading) return false;
            var entry = _evidenceRun.cases[_nextCase++];
            if (entry == null || entry.evidenceStatus != "available" || string.IsNullOrEmpty(entry.diagnosticUri))
            {
                _unavailableCases++;
            }
            else
            {
                try
                {
                    var json = ReadArtifact(entry, out _);
                    var artifact = MobaBattleDiagnosticArtifactCodec.ImportArtifact(json);
                    if (artifact.BattleDiagnostics == null) throw new InvalidDataException("未包含战斗诊断数据。");
                    var snapshot = MobaBattleDiagnosticArtifactCodec.FromSection(artifact.BattleDiagnostics);
                    _index.AddCase(entry, snapshot.Events.Events);
                    _availableCases++;
                    if (snapshot.Events.Metrics.EvictedCount > 0 || snapshot.Events.Metrics.RejectedCount > 0) _limitedCases++;
                }
                catch (Exception error)
                {
                    _unavailableCases++;
                    if (_readErrors.Count < 5) _readErrors.Add($"{entry.caseId}：{error.Message}");
                }
            }
            _loading = _nextCase < _evidenceRun.cases.Length;
            return true;
        }

        internal void Draw(Action<string, string, string, string, BattleDiagnosticEvent> openEvidence)
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var showLive = GUILayout.Toolbar(IsLive ? 0 : 1, Modes, EditorStyles.toolbarButton, GUILayout.Width(162f)) == 0;
                if (showLive != IsLive)
                {
                    IsLive = showLive;
                    GUIUtility.ExitGUI();
                }
                GUILayout.FlexibleSpace();
                if (IsLive) DrawSearch(ref _liveSearch, "搜索对象、事件、阶段或计划 ID");
                else if (_focusedPlan != 0)
                {
                    GUILayout.Label($"定位计划 #{_focusedPlan}", EditorStyles.miniLabel);
                    if (GUILayout.Button("退出定位", EditorStyles.toolbarButton))
                    {
                        _focusedPlan = 0;
                        _offlineScroll = Vector2.zero;
                        GUIUtility.ExitGUI();
                    }
                }
                else DrawSearch(ref _offlineSearch, "搜索计划 ID、事件或配置引用");
            }

            if (IsLive)
            {
                DrawLive();
                return;
            }

            if (_plans == null && _configError == null) LoadConfig();
            if (!_catalogLoaded) RefreshCatalog();
            DrawArchiveOptions();
            using var scroll = new EditorGUILayout.ScrollViewScope(_offlineScroll);
            _offlineScroll = scroll.scrollPosition;
            DrawOffline(openEvidence);
        }

        private static void DrawSearch(ref string query, string hint)
        {
            using (new EditorGUILayout.HorizontalScope(GUILayout.MaxWidth(360f)))
            {
                GUILayout.Label(new GUIContent("搜索", hint), EditorStyles.miniLabel, GUILayout.Width(30f));
                var next = GUILayout.TextField(query, EditorStyles.toolbarSearchField, GUILayout.MinWidth(90f));
                if (next != query)
                {
                    query = next;
                    GUIUtility.ExitGUI();
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(query)))
                {
                    if (GUILayout.Button("清除", EditorStyles.toolbarButton, GUILayout.Width(38f)))
                    {
                        query = string.Empty;
                        GUI.FocusControl(null);
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        private void DrawLive()
        {
            if (Event.current.type == EventType.Layout)
            {
                var session = BattleDebugDiagnosticSessionResolver.Resolve(BattleDebugFacadeProvider.Current, EditorApplication.isPlaying)
                    .Session as MobaBattleDiagnosticLocalSession;
                if (_monitor.Observe(session?.SessionInfo.Scope, session?.TriggerRegistrations, session?.TriggerCallbacks))
                {
                    _foldouts.Clear();
                    _selectedLiveRow = null;
                    _liveScroll = Vector2.zero;
                }
            }

            var live = _monitor.Registrations;
            var callbacks = _monitor.Callbacks;
            if (live == null && callbacks == null)
            {
                EditorGUILayout.HelpBox("没有本地触发器快照。请启动启用诊断采样的战斗；未采样不等于没有订阅或回调。", MessageType.Info);
                return;
            }

            var registrations = live == null ? "订阅未采样" : $"实际订阅 {live.Rows.Count}（变化 F{live.Frame}）";
            var callbacksLabel = callbacks == null ? "回调未采样" : $"实例回调 {callbacks.Rows.Count}（F{callbacks.Frame}）";
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                GUILayout.Label($"{registrations} · {callbacksLabel}", EditorStyles.wordWrappedMiniLabel);
                var holdLabel = _monitor.IsHeld ? "恢复刷新" : "锁定快照";
                if (GUILayout.Button(new GUIContent(holdLabel, "只锁定此处的显示，不暂停战斗或诊断采样。"), EditorStyles.miniButton, GUILayout.Width(75f)))
                {
                    _monitor.ToggleHold();
                    GUIUtility.ExitGUI();
                }
            }
            if (_monitor.IsHeld)
                EditorGUILayout.LabelField("正在查看锁定快照，战斗仍在运行；恢复刷新可查看当前对象。", EditorStyles.wordWrappedMiniLabel);
            if (callbacks == null || !callbacks.ContinuousAvailable || !callbacks.ProjectileAvailable || !callbacks.AreaAvailable)
            {
                var unavailable = new List<string>();
                if (callbacks?.ContinuousAvailable != true) unavailable.Add("Buff / Continuous");
                if (callbacks?.ProjectileAvailable != true) unavailable.Add("投射物");
                if (callbacks?.AreaAvailable != true) unavailable.Add("区域");
                EditorGUILayout.LabelField($"未采样：{string.Join("、", unavailable)}", EditorStyles.wordWrappedMiniLabel);
            }
            var byOwner = GUILayout.Toolbar(_byOwner ? 0 : 1, GroupModes) == 0;
            var liveKind = GUILayout.Toolbar(_liveKind, LiveKinds);
            if (byOwner != _byOwner || liveKind != _liveKind)
            {
                _byOwner = byOwner;
                _liveKind = liveKind;
                _liveScroll = Vector2.zero;
                GUIUtility.ExitGUI();
            }
            var allRows = CollectLiveRows(live, callbacks).ToList();
            var terms = SearchTerms(_liveSearch);
            var rows = allRows.Where(row => (_liveKind == 0 || row.IsSubscription == (_liveKind == 1)) &&
                Matches(terms, row.Owner, row.Event, row.Summary, row.Detail, row.TriggerId.ToString())).ToList();
            var groups = rows.GroupBy(row => _byOwner ? row.Owner : row.Event).OrderBy(group => group.Key, StringComparer.Ordinal).ToList();

            if (_selectedLiveRow != null && !allRows.Any(row => row.Key == _selectedLiveRow)) _selectedLiveRow = null;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label($"显示 {rows.Count} / {allRows.Count} 条 · {groups.Count} 组", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(groups.Count == 0))
                {
                    if (GUILayout.Button("全部展开", EditorStyles.miniButtonLeft, GUILayout.Width(66f))) SetLiveFoldouts(true);
                    if (GUILayout.Button("全部收起", EditorStyles.miniButtonRight, GUILayout.Width(66f))) SetLiveFoldouts(false);
                }
            }

            using var scroll = new EditorGUILayout.ScrollViewScope(_liveScroll);
            _liveScroll = scroll.scrollPosition;
            if (groups.Count == 0)
            {
                var empty = allRows.Count == 0 ? "当前快照没有可显示的订阅或回调。" : "没有符合当前筛选的条目。可清除搜索或切换到「全部」。";
                EditorGUILayout.HelpBox(empty, MessageType.Info);
                return;
            }

            foreach (var group in groups)
            {
                var key = (_byOwner, group.Key);
                var subscriptionCount = group.Count(row => row.IsSubscription);
                var callbackCount = group.Count() - subscriptionCount;
                var expanded = _foldouts.TryGetValue(key, out var value) ? value : _expandGroups ?? (terms.Length > 0 || groups.Count == 1);
                var next = EditorGUILayout.Foldout(expanded, $"{group.Key} · 订阅 {subscriptionCount} / 回调 {callbackCount}", true);
                if (expanded != next)
                {
                    _foldouts[key] = next;
                    GUIUtility.ExitGUI();
                }
                if (!next) continue;
                using var indent = new EditorGUI.IndentLevelScope(1);
                foreach (var row in group)
                {
                    using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label($"{row.Summary} · {(_byOwner ? row.ShortEvent : row.Owner)}", EditorStyles.wordWrappedMiniLabel);
                        if (GUILayout.Button(_selectedLiveRow == row.Key ? "收起" : "详情", EditorStyles.miniButton, GUILayout.Width(44f)))
                        {
                            _selectedLiveRow = _selectedLiveRow == row.Key ? null : row.Key;
                            GUIUtility.ExitGUI();
                        }
                    }
                    if (_selectedLiveRow != row.Key) continue;
                    GUILayout.Label(row.Event, EditorStyles.wordWrappedMiniLabel);
                    GUILayout.Label(row.Detail, EditorStyles.wordWrappedMiniLabel);
                    if (row.TriggerId > 0 && GUILayout.Button("查配置", EditorStyles.miniButton, GUILayout.Width(66f)))
                        FocusOfflinePlan(row.TriggerId);
                }
            }
        }

        private void SetLiveFoldouts(bool expanded)
        {
            _expandGroups = expanded;
            _foldouts.Clear();
            GUIUtility.ExitGUI();
        }

        private void FocusOfflinePlan(int triggerId)
        {
            IsLive = false;
            _focusedPlan = triggerId;
            _selectedPlan = triggerId;
            _offlineScroll = Vector2.zero;
            GUIUtility.ExitGUI();
        }

        private static IEnumerable<(string Key, string Owner, string Event, string ShortEvent, string Summary, string Detail, int TriggerId, bool IsSubscription)> CollectLiveRows(
            MobaBattleTriggerRegistrationSnapshot live, MobaBattleTriggerCallbackSnapshot callbacks)
        {
            if (live != null)
            {
                foreach (var row in live.Rows)
                {
                    var owner = callbacks != null && callbacks.Owners.TryGetValue(row.OwnerKey, out var host) ? HostLabel(in host) : OwnerLabel(row);
                    var trigger = row.Entry.TriggerId > 0 ? $"计划 #{row.Entry.TriggerId}" : row.Entry.TriggerType.Name;
                    yield return ($"r:{row.Entry.Order}", owner, $"监听 · {EventName(row)}",
                        string.IsNullOrEmpty(row.EventName) ? EventKey(row) : row.EventName, $"订阅 · {trigger}",
                        $"阶段 {row.Entry.Phase} · 优先级 {row.Entry.Priority} · 注册 #{row.Entry.Order}", row.Entry.TriggerId, true);
                }
            }
            if (callbacks == null) yield break;
            foreach (var row in callbacks.Rows)
            {
                var host = row.Owner;
                var timing = row.NextFrame.HasValue ? $" · 下次检查 F{row.NextFrame.Value}" :
                    row.RemainingSeconds.HasValue ? $" · 剩余 {row.RemainingSeconds.Value:0.00}s" : string.Empty;
                var origin = host.SourceActorId > 0 && host.SourceActorId != host.ActorId ? $" · 来源角色 #{host.SourceActorId}" : string.Empty;
                var stage = row.WaitingFor == MobaBattleTriggerCallbackSnapshot.Stage.Exit && host.Kind == MobaBattleTriggerCallbackSnapshot.HostKind.Area
                    ? "目标离开" : StageLabel(row.WaitingFor);
                yield return ($"c:{host.Kind}:{host.InstanceId}:{host.CreatedFrame}:{row.WaitingFor}:{row.Slot}:{row.TriggerId}",
                    HostLabel(in host), $"回调 · {HostKindLabel(host.Kind)} / {stage}", stage,
                    $"{(row.IsPaused ? "回调暂停" : "回调等待")} · 计划 #{row.TriggerId}{timing}",
                    $"阶段槽位 {row.Slot}{origin} · 等待阶段不保证执行", row.TriggerId, false);
            }
        }

        private static string HostLabel(in MobaBattleTriggerCallbackSnapshot.Host host) =>
            $"{(host.ActorId > 0 ? $"角色 #{host.ActorId}" : "持有角色未解析")} / {HostKindLabel(host.Kind)} #{host.InstanceId} · 配置 #{host.ConfigId}" +
            (host.CreatedFrame >= 0 ? $" · 创建 F{host.CreatedFrame}" : host.SourceContextId != 0 ? $" · 上下文 #{host.SourceContextId}" : string.Empty);

        private static string HostKindLabel(MobaBattleTriggerCallbackSnapshot.HostKind kind) => kind switch
        {
            MobaBattleTriggerCallbackSnapshot.HostKind.Buff => "Buff",
            MobaBattleTriggerCallbackSnapshot.HostKind.Continuous => "Continuous",
            MobaBattleTriggerCallbackSnapshot.HostKind.Projectile => "投射物",
            _ => "区域"
        };

        private static string StageLabel(MobaBattleTriggerCallbackSnapshot.Stage stage) => stage switch
        {
            MobaBattleTriggerCallbackSnapshot.Stage.Interval => "间隔",
            MobaBattleTriggerCallbackSnapshot.Stage.Remove => "移除",
            MobaBattleTriggerCallbackSnapshot.Stage.HitEffect => "命中效果",
            MobaBattleTriggerCallbackSnapshot.Stage.Hit => "命中",
            MobaBattleTriggerCallbackSnapshot.Stage.Tick => "Tick",
            MobaBattleTriggerCallbackSnapshot.Stage.Arrival => "到达",
            MobaBattleTriggerCallbackSnapshot.Stage.Exit => "退场",
            MobaBattleTriggerCallbackSnapshot.Stage.Delay => "延迟",
            MobaBattleTriggerCallbackSnapshot.Stage.Enter => "进入",
            _ => "穿越"
        };

        private static string EventName(MobaBattleTriggerRegistrationSnapshot.Registration row) =>
            string.IsNullOrEmpty(row.EventName) ? EventKeyLabel(row) : $"{row.EventName} · {EventKeyLabel(row)}";

        private static string EventKeyLabel(MobaBattleTriggerRegistrationSnapshot.Registration row) => $"{EventKey(row)} · {row.Entry.ArgsType.FullName}";

        private static string EventKey(MobaBattleTriggerRegistrationSnapshot.Registration row) =>
            row.Entry.IsIntegerEvent ? $"事件 #{row.Entry.EventId}" : row.Entry.StringEventId == null ? "默认事件键" : $"字符串事件「{row.Entry.StringEventId}」";

        private static string OwnerLabel(MobaBattleTriggerRegistrationSnapshot.Registration row)
        {
            if (row.OwnerKey != 0)
                return row.Source.HasExecutionSource
                    ? $"角色 #{row.Source.SourceActorId} · 持有者 #{row.OwnerKey} · 来源配置 #{row.Source.SourceConfigId}"
                    : $"持有者 #{row.OwnerKey}（来源未解析）";
            return row.GameplayId > 0 ? $"玩法 #{row.GameplayId}" : "未关联持有者";
        }

        private void DrawArchiveOptions()
        {
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            using (new EditorGUI.DisabledScope(_loading))
            {
                if (BattleAnalysisDirectoryField.TryDraw("分析库", "选择分析库", _archiveRoot, out var chosen))
                {
                    _archiveRoot = chosen;
                    RefreshCatalog();
                }
                using var line = new EditorGUILayout.HorizontalScope();
                if (GUILayout.Button("刷新目录", EditorStyles.miniButton, GUILayout.Width(66f))) RefreshCatalog();
                if (_catalog.Runs.Count > 0 && _catalogError == null)
                {
                    _runIndex = EditorGUILayout.Popup(_runIndex, _catalog.Runs.Select(run => run.runId).ToArray());
                    if (GUILayout.Button("读取批次", EditorStyles.miniButton, GUILayout.Width(66f))) BeginBatch(_catalog.Runs[_runIndex]);
                }
                if (GUILayout.Button("刷新配置", EditorStyles.miniButton, GUILayout.Width(66f))) LoadConfig();
            }

            if (_catalogError != null) EditorGUILayout.HelpBox(_catalogError, MessageType.Warning);
            else if (_catalog.Runs.Count == 0) EditorGUILayout.LabelField("当前目录没有可读批次。", EditorStyles.miniLabel);
            if (_catalog.UnreadableCount > 0) EditorGUILayout.LabelField($"不可读批次索引：{_catalog.UnreadableCount}", EditorStyles.miniLabel);
            if (_evidenceRun != null)
                EditorGUILayout.LabelField($"{_evidenceRun.runId} · 已读取 {_nextCase}/{_evidenceRun.cases.Length} · 可用 {_availableCases} · 缺失/不可读 {_unavailableCases} · 已知证据有损 {_limitedCases}", EditorStyles.wordWrappedMiniLabel);
            if (_loading && GUILayout.Button("停止读取（保留已读结果）", EditorStyles.miniButton)) _loading = false;
            foreach (var error in _readErrors) EditorGUILayout.HelpBox(error, MessageType.Warning);
        }

        private void DrawOffline(Action<string, string, string, string, BattleDiagnosticEvent> openEvidence)
        {
            if (_configError != null) EditorGUILayout.HelpBox(_configError, MessageType.Warning);
            EditorGUILayout.LabelField("当前发布配置与已读归档按计划 ID 并列。阶段观测次数不是执行次数；未观测到不等于未注册。不同版本的同 ID 不保证定义一致。", EditorStyles.wordWrappedMiniLabel);
            var terms = SearchTerms(_offlineSearch);
            IEnumerable<int> ids = _focusedPlan != 0 ? new[] { _focusedPlan } :
                (_plans?.Records.Select(record => record.TriggerId) ?? Enumerable.Empty<int>())
                    .Union(_index.ReferencedIds).Union(_index.Observed.Keys).OrderBy(id => id);
            foreach (var id in ids)
            {
                TriggerPlanJsonDatabase.Record record = default;
                var hasPlan = _plans != null && _plans.TryGetRecordByTriggerId(id, out record);
                var source = !hasPlan ? (_configError == null ? "当前发布中未找到" : "发布配置不可用")
                    : record.EventId == 0 ? "无订阅键" : $"{record.Scope} · {record.EventName} · 事件 #{record.EventId}";
                var references = _index.References(id);
                if (_focusedPlan == 0 && !Matches(terms, id.ToString(), source) && !references.Any(location => Matches(terms, location.Label))) continue;
                _index.Observed.TryGetValue(id, out var observed);
                var evidence = observed != null ? $"阶段观测 {observed.ObservedCount} 次 / {observed.Cases.Count} 例"
                    : _availableCases > 0 ? "已读归档未观测到" : "无已读归档证据";
                var selected = EditorGUILayout.Foldout(_selectedPlan == id, $"#{id} · {source} · {evidence}", true);
                if (!selected)
                {
                    if (_selectedPlan == id) _selectedPlan = 0;
                    continue;
                }
                _selectedPlan = id;
                using var details = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                if (hasPlan)
                {
                    var actions = record.Plan.Actions?.Select(action => action.Id.ToString()) ?? Enumerable.Empty<string>();
                    EditorGUILayout.LabelField($"条件：{record.Plan.PredicateKind} · 动作 ID：{string.Join(", ", actions)}", EditorStyles.wordWrappedMiniLabel);
                }
                EditorGUILayout.LabelField("已索引的直接配置引用", EditorStyles.miniBoldLabel);
                if (references.Count == 0) EditorGUILayout.LabelField("未在已索引字段中发现引用。", EditorStyles.miniLabel);
                foreach (var location in references)
                    EditorGUILayout.LabelField(location.Label + "\n" + BattleTriggerAnalysisIndex.DescribeEntry(location.Entry, record),
                        EditorStyles.wordWrappedMiniLabel);
                if (observed == null) continue;
                EditorGUILayout.LabelField($"已保留事件 {observed.RecordCount} 条（含聚合）", EditorStyles.miniBoldLabel);
                foreach (var issue in observed.Issues.OrderBy(item => item.Key))
                    EditorGUILayout.LabelField($"{BattleDebugDisplayText.TriggerStage(issue.Key.Item1)} / {BattleDebugDisplayText.TriggerResult(issue.Key.Item2)}：{issue.Value}", EditorStyles.miniLabel);
                foreach (var sample in observed.Cases)
                {
                    var kind = sample.IsRaw ? (sample.IsIssue ? "问题证据" : "原始证据") : "聚合证据";
                    if (GUILayout.Button($"{sample.Case.caseId} · {kind} #{sample.Event.Sequence}", EditorStyles.miniButton))
                    {
                        try
                        {
                            var json = ReadArtifact(sample.Case, out var path);
                            openEvidence(json, path, sample.Case.caseId, sample.Case.status, sample.Event);
                        }
                        catch (Exception error) { _catalogError = $"无法打开用例证据：{error.Message}"; }
                    }
                }
            }
        }

        private static string[] SearchTerms(string query) => query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

        private static bool Matches(string[] terms, params string[] values) =>
            terms.All(term => values.Any(value => value != null && value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0));

        /// <summary>
        /// 显示层持有帧末快照，不改变采样器或游戏时钟。
        /// </summary>
        internal sealed class LiveSnapshots
        {
            private BattleDiagnosticSessionScope? _scope;
            private int? _lastRegistrationFrame;
            private int? _lastCallbackFrame;
            private MobaBattleTriggerRegistrationSnapshot _latestRegistrations;
            private MobaBattleTriggerCallbackSnapshot _latestCallbacks;

            internal bool IsHeld { get; private set; }
            internal MobaBattleTriggerRegistrationSnapshot Registrations { get; private set; }
            internal MobaBattleTriggerCallbackSnapshot Callbacks { get; private set; }

            internal bool Observe(BattleDiagnosticSessionScope? scope, MobaBattleTriggerRegistrationSnapshot registrations,
                MobaBattleTriggerCallbackSnapshot callbacks)
            {
                if (registrations?.Scope != scope) registrations = null;
                if (callbacks?.Scope != scope) callbacks = null;
                var reset = _scope != scope || registrations?.Frame < _lastRegistrationFrame || callbacks?.Frame < _lastCallbackFrame;
                if (reset)
                {
                    IsHeld = false;
                    _scope = scope;
                    _lastRegistrationFrame = null;
                    _lastCallbackFrame = null;
                }

                _lastRegistrationFrame = registrations?.Frame ?? _lastRegistrationFrame;
                _lastCallbackFrame = callbacks?.Frame ?? _lastCallbackFrame;
                _latestRegistrations = registrations;
                _latestCallbacks = callbacks;
                if (!IsHeld) DisplayLatest();
                return reset;
            }

            internal void ToggleHold()
            {
                if (IsHeld)
                {
                    IsHeld = false;
                    DisplayLatest();
                }
                else if (Registrations != null || Callbacks != null) IsHeld = true;
            }

            private void DisplayLatest()
            {
                Registrations = _latestRegistrations;
                Callbacks = _latestCallbacks;
            }
        }

        private void LoadConfig()
        {
            try
            {
                var (config, plans) = MobaExplainWorkbenchTools.ReadPublishedValidationInputs();
                _index.LoadReferences(config);
                _plans = plans;
                _configError = null;
            }
            catch (Exception error)
            {
                _plans = null;
                _index.ClearReferences();
                _configError = $"读取发布配置失败：{error.Message}";
            }
        }

        private void RefreshCatalog()
        {
            _catalogLoaded = true;
            _runIndex = 0;
            _evidenceRun = null;
            _loading = false;
            _index.ClearEvidence();
            _availableCases = _unavailableCases = _limitedCases = _nextCase = 0;
            _readErrors.Clear();
            try { _catalog.Refresh(_archiveRoot); _catalogError = null; }
            catch (Exception error) { _catalogError = $"读取分析库失败：{error.Message}"; }
        }

        private void BeginBatch(MobaScenarioRunIndex run)
        {
            _evidenceRun = run;
            _index.ClearEvidence();
            _readErrors.Clear();
            _availableCases = _unavailableCases = _limitedCases = _nextCase = 0;
            _loading = run.cases.Length > 0;
        }

        private string ReadArtifact(MobaScenarioRunIndex.Case entry, out string path)
        {
            path = _catalog.ResolveFile(_evidenceRun, entry.diagnosticUri);
            if (new FileInfo(path).Length > 64L * 1024 * 1024) throw new IOException("单场归档超过 64 MiB。");
            return File.ReadAllText(path);
        }
    }
}
