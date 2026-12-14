using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Protocol.Moba.StateSync;
using Newtonsoft.Json.Linq;
using Sirenix.Utilities.Editor;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// 从一次预览的诊断与 Cue 采样中提取可核对的事实，不把同帧、同对象 ID 当作施法来源。
    /// </summary>
    internal static class MobaSkillPreviewEvidence
    {
        internal enum Route { None, PreCast, Cast, Query, Trigger }
        internal enum Kind { Cast, Query, Trigger, Result, Cue, Hfsm }
        internal readonly struct Row
        {
            internal readonly int Frame;
            internal readonly long Root;
            internal readonly string Text;
            internal readonly Route Editor;
            internal readonly int ConfigId;
            internal readonly string Detail;
            internal readonly Kind Category;
            internal readonly bool ObservedRule;
            internal readonly (long ActorId, BattleDiagnosticTriggerAnalysisStage Stage, bool UniqueCast) RuleContext;
            internal readonly (long ActorId, bool UniqueCast, BattleDiagnosticTargetSearchPayload Search) QueryContext;

            internal Row(int frame, long root, string text, Route editor = Route.None, int configId = 0,
                string detail = "", Kind category = Kind.Cast, bool observedRule = false,
                (long ActorId, BattleDiagnosticTriggerAnalysisStage Stage, bool UniqueCast) ruleContext = default,
                (long ActorId, bool UniqueCast, BattleDiagnosticTargetSearchPayload Search) queryContext = default)
            {
                Frame = frame;
                Root = root;
                Text = text;
                Editor = editor;
                ConfigId = configId;
                Detail = detail;
                Category = category;
                ObservedRule = observedRule;
                RuleContext = ruleContext;
                QueryContext = queryContext;
            }
        }

        internal static bool SameRuleObservation(Row before, Row after) => before.ObservedRule && after.ObservedRule &&
            before.ConfigId == after.ConfigId && before.RuleContext.ActorId > 0 &&
            before.RuleContext.ActorId == after.RuleContext.ActorId && before.RuleContext.Stage == after.RuleContext.Stage;

        internal static Row? FindUniqueRerunMatch(Row before, bool uniqueBefore, IReadOnlyList<Row> candidates) =>
            uniqueBefore && HasUniqueCast(before) && candidates.Count == 1 && HasUniqueCast(candidates[0]) &&
            SameRerunObservation(before, candidates[0]) ? candidates[0] : (Row?)null;

        private static bool HasUniqueCast(Row row) => row.Category == Kind.Query
            ? row.QueryContext.UniqueCast : row.RuleContext.UniqueCast;

        internal static bool SameRerunObservation(Row before, Row after) => before.Category == Kind.Query
            ? after.Category == Kind.Query && before.Root > 0 && after.Root > 0 && before.ConfigId == after.ConfigId &&
              before.QueryContext.ActorId > 0 && before.QueryContext.ActorId == after.QueryContext.ActorId
            : SameRuleObservation(before, after);

        internal static bool SameQuerySelection(BattleDiagnosticTargetSearchPayload before, BattleDiagnosticTargetSearchPayload after) =>
            before.CandidateCount == after.CandidateCount && before.EligibleCount == after.EligibleCount &&
            before.SelectedCount == after.SelectedCount && before.SelectedActorIds == after.SelectedActorIds;

        internal static IEnumerable<Row> Read(int skillId, IEnumerable<BattleDiagnosticEvent> events,
            IEnumerable<(int Frame, MobaPresentationCueSnapshotEntry Cue)> cues, int maxFrame,
            Func<int, bool> containsHfsmRequest = null)
        {
            var samples = events.Where(item => item.Frame >= 0 && item.Frame <= maxFrame).ToArray();
            var starts = samples.Where(item => item.Kind == BattleDiagnosticEventKind.SkillRuntimeStarted &&
                item.RootContextId > 0 && item.SourceActorId > 0).ToArray();
            var byRoot = starts.ToLookup(item => (item.Scope, item.SourceActorId, item.RootContextId));
            var castsPerActor = starts.Where(item => item.ConfigId == skillId)
                .GroupBy(item => item.SourceActorId).ToDictionary(group => group.Key,
                    group => group.Select(item => (item.Scope, item.RootContextId, item.SourceActor.Generation)).Distinct().Count());
            var commands = samples.Where(item => (item.Kind is BattleDiagnosticEventKind.SkillRuntimeStarted or
                    BattleDiagnosticEventKind.SkillRuntimeEnded) && item.SourceActorId > 0 && item.RootContextId > 0 && Command(item) > 0)
                .ToLookup(item => (item.Scope, item.SourceActorId, Command(item)));
            var involvedActors = samples.Where(item => item.ConfigId == skillId && item.SourceActorId > 0 &&
                (item.Kind is BattleDiagnosticEventKind.SkillRuntimeStarted or BattleDiagnosticEventKind.SkillFailure))
                .Select(item => (item.Scope, item.SourceActorId)).ToHashSet();

            foreach (var item in samples)
            {
                var root = item.RootContextId;
                var owned = Matches(byRoot[(item.Scope, item.SourceActorId, root)], item.Frame,
                    item.SourceActor.Generation);
                if (item.Kind == BattleDiagnosticEventKind.SkillFailure && item.ConfigId == skillId &&
                    item.Payload.TryGetSkillFailure(out var failure))
                {
                    yield return new Row(item.Frame, owned ? root : 0,
                        $"角色 #{item.SourceActorId} · 施法失败：{failure.Code}", detail: $"{failure.Stage} · {failure.Message}");
                }
                else if (item.ConfigId == skillId && (item.Kind is BattleDiagnosticEventKind.SkillRuntimeStarted or
                    BattleDiagnosticEventKind.SkillRuntimeEnded) && item.Payload.TryGetSkillExecution(out var stage))
                {
                    var (label, route) = stage.Stage switch
                    {
                        BattleDiagnosticSkillExecutionStage.PreCastStarted => ("进入预施法", Route.PreCast),
                        BattleDiagnosticSkillExecutionStage.PreCastCompleted => ("预施法结束", Route.PreCast),
                        BattleDiagnosticSkillExecutionStage.CastStarted => ("进入施法", Route.Cast),
                        BattleDiagnosticSkillExecutionStage.CastCompleted => ("施法结束", Route.Cast),
                        BattleDiagnosticSkillExecutionStage.CastFailed => ("施放失败", Route.None),
                        BattleDiagnosticSkillExecutionStage.CastInterrupted => ("施放中断", Route.None),
                        _ => ("施法状态", Route.None)
                    };
                    yield return new Row(item.Frame, owned ? root : 0, $"角色 #{item.SourceActorId} · {label}", route,
                        detail: stage.Detail);
                }
                else if (item.Kind == BattleDiagnosticEventKind.TargetSearch && item.Payload.TryGetTargetSearch(out var query))
                {
                    var matches = commands[(item.Scope, item.SourceActorId, query.CommandId)];
                    var roots = matches.Select(anchor => (anchor.RootContextId, anchor.ConfigId)).Distinct().ToArray();
                    if (!owned && root == 0 && query.CommandId > 0 && roots.Length == 1 && roots[0].ConfigId == skillId &&
                        SameGeneration(matches, item.SourceActor.Generation) && byRoot[(item.Scope, item.SourceActorId, roots[0].RootContextId)]
                            .All(anchor => anchor.ConfigId == skillId))
                    {
                        root = roots[0].RootContextId;
                        owned = true;
                    }
                    if (!owned && ((query.CommandId > 0 && roots.Any(anchor => anchor.ConfigId != skillId)) ||
                        !involvedActors.Contains((item.Scope, item.SourceActorId)))) continue;
                    yield return new Row(item.Frame, owned ? root : 0,
                        $"目标查询 #{item.ConfigId} · 候选 {query.CandidateCount} / 符合 {query.EligibleCount} / 选中 {query.SelectedCount}" +
                        (query.SelectedCount > 0 ? $"：{query.SelectedActorIds}" : ""), Route.Query, item.ConfigId, query.DecisionDetails, Kind.Query,
                        queryContext: (item.SourceActorId, owned && castsPerActor.TryGetValue(item.SourceActorId, out var count) && count == 1, query));
                }
                else if (owned && item.Kind == BattleDiagnosticEventKind.TriggerAnalysis &&
                    item.Payload.TryGetTriggerAnalysis(out var trigger))
                {
                    var hfsm = containsHfsmRequest?.Invoke(trigger.TriggerId) == true &&
                        (trigger.Stage is BattleDiagnosticTriggerAnalysisStage.Execution or BattleDiagnosticTriggerAnalysisStage.Plan ||
                         trigger.Result != BattleDiagnosticTriggerAnalysisResult.Passed);
                    var title = hfsm ? "含 HFSM 请求的规则" : "规则";
                    yield return new Row(item.Frame, root, $"{title} #{trigger.TriggerId} · {trigger.Stage} / {trigger.Result}",
                        Route.Trigger, trigger.TriggerId, string.Join(" · ", new[] { trigger.FailureKey, trigger.Reason,
                            hfsm ? "这是规则级诊断，不证明单个动作已执行或状态已切换。" : null }
                        .Where(value => !string.IsNullOrEmpty(value))), hfsm ? Kind.Hfsm : Kind.Trigger, observedRule: true,
                        ruleContext: (item.SourceActorId, trigger.Stage,
                            castsPerActor.TryGetValue(item.SourceActorId, out var castCount) && castCount == 1));
                }
                else if (owned && item.Kind == BattleDiagnosticEventKind.Damage && item.Payload.TryGetDamageCalculation(out var damage))
                {
                    var label = damage.Stage == BattleDiagnosticDamageStage.Completed
                        ? $"扣除 HP {BattleDiagnosticDamageCalculationPayload.ToDisplayValue(damage.AppliedHpDamageRaw):0.###}"
                        : $"结算记录：{damage.Stage}";
                    yield return new Row(item.Frame, root, $"目标 #{item.TargetActorId} · {label}", detail: item.Summary, category: Kind.Result);
                }
                else if (owned && item.Kind == BattleDiagnosticEventKind.ProjectileHit)
                {
                    yield return new Row(item.Frame, root, $"投射物 #{item.ConfigId} 命中目标 #{item.TargetActorId}", category: Kind.Result);
                }
            }

            var cueAnchors = starts.ToLookup(item => (item.SourceActorId, item.RootContextId));
            foreach (var (frame, cue) in cues)
            {
                if (frame < 0 || frame > maxFrame || cue.RootContextId <= 0 || cue.SourceActorId <= 0) continue;
                var anchors = cueAnchors[((long)cue.SourceActorId, cue.RootContextId)];
                if (anchors.Select(anchor => anchor.Scope).Distinct().Count() != 1 || !Matches(anchors, frame, 0)) continue;
                yield return new Row(frame, cue.RootContextId,
                    $"Cue 快照 · {cue.CueKind} · 模板 #{cue.TemplateId} · 目标 #{cue.TargetActorId}",
                    cue.TriggerId > 0 ? Route.Trigger : Route.None, cue.TriggerId,
                    $"阶段 {cue.Phase} · 特效 #{cue.VfxId} · {cue.RequestKey}", Kind.Cue);
            }

            bool Matches(IEnumerable<BattleDiagnosticEvent> anchors, int frame, int generation) =>
                anchors.Any(anchor => anchor.Frame <= frame) && anchors.All(anchor => anchor.ConfigId == skillId) &&
                SameGeneration(anchors, generation);

            static bool SameGeneration(IEnumerable<BattleDiagnosticEvent> anchors, int generation) => generation == 0 ||
                anchors.All(anchor => anchor.SourceActor.Generation == 0 || generation == anchor.SourceActor.Generation);

            static long Command(BattleDiagnosticEvent item) => item.Payload.TryGetSkillExecution(out var execution)
                ? execution.CommandId : 0;
        }

        internal static (int FlowId, string PhaseId, string Note) FindFlowSource(Row row, string sampled, string published,
            string authored, SkillFlowMO preCast, SkillFlowMO cast, bool timelineOnly = false)
        {
            var flowEvent = row.Editor is Route.PreCast or Route.Cast;
            if (row.Root <= 0 || (!flowEvent && !row.ObservedRule)) return default;
            if (string.IsNullOrEmpty(sampled) || !string.Equals(sampled, published, StringComparison.Ordinal))
                return (0, null, "本次实演与当前发布 Flow 无法核对；请先重跑已发布预览。");
            if (!timelineOnly && !string.Equals(sampled, authored, StringComparison.Ordinal))
                return (0, null, "当前作者 Flow 与实演不同或无法编译；请先检查「变更与校验」。");

            if (flowEvent)
            {
                if (timelineOnly) return default;
                var flow = row.Editor == Route.PreCast ? preCast : cast;
                return flow == null ? default : (flow.Id, null, "本条记录定位到 Flow，不代表某个子阶段已执行。");
            }

            var matches = new[] { preCast, cast }.Where(flow => flow != null).Distinct()
                .SelectMany(flow => Enumerate(flow.Phases).Select(phase => (Flow: flow, Phase: phase)))
                .Where(item => item.Phase.Type == (int)SkillPhaseType.RulePlan && item.Phase.RulePlan?.TriggerIds?.Contains(row.ConfigId) == true ||
                    item.Phase.Type == (int)SkillPhaseType.Timeline && item.Phase.Timeline?.Events?.Any(point => point?.EffectId == row.ConfigId) == true)
                .Take(2).ToArray();
            if (matches.Length != 1 || string.IsNullOrWhiteSpace(matches[0].Phase.PhaseId) ||
                Enumerate(matches[0].Flow.Phases).Count(phase => phase.PhaseId == matches[0].Phase.PhaseId) != 1)
                return (0, null, "没有可唯一定位的直接引用阶段；仍可查看规则本身。");
            if (timelineOnly && (matches[0].Phase.Type != (int)SkillPhaseType.Timeline ||
                matches[0].Phase.Timeline.Events.Count(point => point?.EffectId == row.ConfigId) != 1)) return default;
            return (matches[0].Flow.Id, matches[0].Phase.PhaseId, "此阶段在配置中直接引用该规则，不是本次执行阶段的证明。");

            static IEnumerable<SkillPhaseDTO> Enumerate(IEnumerable<SkillPhaseDTO> phases)
            {
                foreach (var phase in phases ?? Array.Empty<SkillPhaseDTO>())
                {
                    if (phase == null) continue;
                    yield return phase;
                    foreach (var child in Enumerate(phase.Children)) yield return child;
                    if (phase.Repeat?.Phase != null)
                        foreach (var child in Enumerate(new[] { phase.Repeat.Phase })) yield return child;
                }
            }
        }

        internal static IEnumerable<Row> ReadHfsmTransitions(int skillId, IReadOnlyList<BattlePresentationFrame> frames)
        {
            var last = new Dictionary<(int Actor, int Generation), CharacterActionData>();
            for (var frame = 0; frame < frames.Count; frame++)
            foreach (var current in frames[frame].ActionUpdates)
            {
                var key = (current.ActorId, current.EntityVersion);
                var hasPrevious = last.TryGetValue(key, out var previous);
                last[key] = current;
                if (!hasPrevious || string.IsNullOrEmpty(current.Path) || current.SkillId != skillId || current.CastInstanceId <= 0)
                    continue;

                var changedPath = previous.Path != current.Path;
                var changedAction = current.InstanceId > 0 && previous.InstanceId != current.InstanceId;
                if (!changedPath && !changedAction) continue;
                var title = changedPath ? "HFSM 状态变化" : "HFSM 新动作实例（状态路径未变）";
                var path = changedPath ? $"{previous.Path} → {current.Path}" : current.Path;
                yield return new Row(frame, current.CastInstanceId, $"角色 #{current.ActorId} · {title}",
                    detail: $"{path}\n角色动作快照 · 动作起始 F{current.StartFrame}；不推断是哪条规则导致的。",
                    category: Kind.Hfsm);
            }
        }
    }

    internal sealed partial class MobaSkillPreviewWindow
    {
        private bool _showExecutionEvidence;
        private Vector2 _executionEvidenceScroll;
        private string _selectedEvidenceDetail;
        private MobaSkillPreviewEvidence.Row? _selectedEvidenceRow;
        private (int FlowId, string PhaseId, string Note) _selectedEvidenceFlow;
        private bool _hasTimelineTrialRoute;
        private bool _selectedRuleHasSource;
        private int _evidenceFocusTriggerId;
        private int _evidenceCategory;
        private EvidenceRerun _pendingEvidenceRerun;
        private (MobaBattleScenarioCapture.Result Capture, EvidenceRerun Baseline, MobaSkillPreviewEvidence.Row[] Candidates,
            MobaSkillPreviewEvidence.Row? Match) _evidenceRerunResult;
        private static readonly string[] EvidenceCategories = { "全部证据", "施法", "选敌", "规则", "命中与结算", "表现 Cue", "HFSM 请求与状态" };
        private (MobaBattleScenarioCapture.Result Capture, MobaSkillPreviewEvidence.Row[] Rows) _executionEvidence;

        internal sealed class EvidenceRerun
        {
            internal string Path { get; }
            internal string CaseId { get; }
            internal MobaSkillPreviewEvidence.Row Before { get; }
            internal bool UniqueBefore { get; }
            internal string QueryRevision { get; }
            internal bool MatchesCase(string path, string caseId) => Path == path && CaseId == caseId;

            internal EvidenceRerun(BattleScenarioCaseEntry entry, MobaSkillPreviewEvidence.Row before, bool uniqueBefore,
                string queryRevision = null)
            {
                Path = entry.Path;
                CaseId = entry.CaseId;
                Before = before;
                UniqueBefore = uniqueBefore;
                QueryRevision = queryRevision;
            }
        }

        internal void RequestPublishedEvidenceRerun(EvidenceRerun baseline, bool importBeforeRefresh = true)
        {
            RequestFocusedRefresh(importBeforeRefresh);
            OpenFocusedCase(baseline.Path);
            _pendingEvidenceRerun = baseline;
        }

        private void ResetEvidenceRerun()
        {
            _pendingEvidenceRerun = null;
            _evidenceRerunResult = default;
        }

        private void CompleteEvidenceRerun(BattleScenarioCaseEntry entry)
        {
            var baseline = _pendingEvidenceRerun;
            _pendingEvidenceRerun = null;
            if (baseline == null || entry == null || !baseline.MatchesCase(entry.Path, entry.CaseId)) return;

            UpdateExecutionEvidence();
            var candidates = _executionEvidence.Rows.Where(row => MobaSkillPreviewEvidence.SameRerunObservation(baseline.Before, row)).ToArray();
            var match = MobaSkillPreviewEvidence.FindUniqueRerunMatch(baseline.Before, baseline.UniqueBefore, candidates);
            _evidenceRerunResult = (_preview, baseline, candidates, match);
            _showExecutionEvidence = true;
            _evidenceCategory = 0;
            _executionEvidenceScroll = Vector2.zero;
            if (match is { } row)
            {
                SetPlaying(false);
                Seek(row.Frame);
                SelectEvidence(row);
            }
        }

        private void DrawExecutionEvidence()
        {
            if (_focusedPassive || _preview == null || _preview.Rollback != null || _pending != null || _refresh) return;
            SirenixEditorGUI.BeginBox();
            try
            {
                _showExecutionEvidence = SirenixEditorGUI.Foldout(_showExecutionEvidence, "实演排查 · 帧与配置来源");
                if (_showExecutionEvidence) DrawExecutionEvidenceBody();
            }
            finally { SirenixEditorGUI.EndBox(); }
        }

        private void UpdateExecutionEvidence()
        {
            var capture = _preview;
            if (!ReferenceEquals(_executionEvidence.Capture, capture))
            {
                _selectedEvidenceDetail = null;
                _selectedEvidenceRow = null;
                var cues = capture.Timeline.Frames.SelectMany((frame, index) => frame.Cues.Select(cue => (index, cue)));
                var evidenceRows = MobaSkillPreviewEvidence.Read(_focusedSkillId,
                    capture.Observations?.Events ?? Array.Empty<BattleDiagnosticEvent>(), cues, capture.Timeline.Frames.Count - 1,
                    capture.HfsmRequestRules.Contains)
                    .Concat(MobaSkillPreviewEvidence.ReadHfsmTransitions(_focusedSkillId, capture.Timeline.Frames))
                    .OrderBy(row => row.Frame).ToArray();
                _executionEvidence = (capture, evidenceRows);
                if (_evidenceFocusTriggerId > 0)
                {
                    var focused = evidenceRows.FirstOrDefault(row => row.Category == MobaSkillPreviewEvidence.Kind.Hfsm &&
                        row.ConfigId == _evidenceFocusTriggerId);
                    if (focused.ConfigId == _evidenceFocusTriggerId)
                        SelectEvidence(focused);
                    _evidenceFocusTriggerId = 0;
                }
            }

        }

        private void DrawExecutionEvidenceBody()
        {
            UpdateExecutionEvidence();
            var capture = _preview;
            using var scroll = new EditorGUILayout.ScrollViewScope(_executionEvidenceScroll,
                GUILayout.MaxHeight(Mathf.Clamp(position.height * 0.32f, 55f, 260f)));
            _executionEvidenceScroll = scroll.scrollPosition;
            if (ReferenceEquals(_evidenceRerunResult.Capture, capture)) DrawEvidenceRerunResult();
            var version = MobaSkillFlowRevision.Short(capture.FlowRevision) ?? "未记录";
            EditorGUILayout.LabelField($"当前轨 Flow {version} · 点击帧号查看证据和配置来源。", EditorStyles.wordWrappedMiniLabel);
            SirenixEditorGUI.MessageBox("HFSM 请求与实际结果分开记录：Trigger 证据只表示规则是否执行；HFSM 状态变化或新动作实例证据才表示状态机实际接受并更新了动作。未观察到结果时，不自动推断切换成功。", MessageType.Info);
            var hfsmRequests = _executionEvidence.Rows.Count(row => row.Category == MobaSkillPreviewEvidence.Kind.Hfsm && row.ConfigId > 0);
            var hfsmResults = _executionEvidence.Rows.Count(row => row.Category == MobaSkillPreviewEvidence.Kind.Hfsm && row.ConfigId <= 0);
            using (new EditorGUILayout.HorizontalScope())
            {
                var filter = EditorGUILayout.Popup(_evidenceCategory, EvidenceCategories, GUILayout.MinWidth(84));
                if (filter != _evidenceCategory)
                {
                    _evidenceCategory = filter;
                    _selectedEvidenceDetail = null;
                    _selectedEvidenceRow = null;
                }
                GUILayout.FlexibleSpace();
                GUILayout.Label(_evidenceCategory == (int)MobaSkillPreviewEvidence.Kind.Hfsm + 1
                    ? $"HFSM 请求 {hfsmRequests} · 状态/动作结果 {hfsmResults}"
                    : $"{_executionEvidence.Rows.Length} 条记录", EditorStyles.miniLabel);
            }
            if (!string.IsNullOrWhiteSpace(_selectedEvidenceDetail))
                SirenixEditorGUI.MessageBox(_selectedEvidenceDetail, MessageType.Info);
            if (_selectedEvidenceRow is { } selected && !_focusedResourcesDirty) DrawEvidenceRoute(selected);
            if (_focusedResourcesDirty || capture.Observations == null || capture.Observations.Metrics.EvictedCount != 0 ||
                capture.Observations.Metrics.RejectedCount != 0)
                SirenixEditorGUI.MessageBox("资源已变化或采样不全；以下只显示保留记录。", MessageType.Warning);
            if (_evidenceCategory <= 1)
                foreach (var rejection in capture.InputRejections.Take(8)) EditorGUILayout.LabelField(rejection, EditorStyles.wordWrappedMiniLabel);
            var rows = _evidenceCategory == 0 ? _executionEvidence.Rows : _executionEvidence.Rows
                .Where(row => (int)row.Category == _evidenceCategory - 1).ToArray();
            foreach (var row in rows.Take(80))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button($"F{row.Frame}", GUILayout.Width(48)))
                {
                    SetPlaying(false);
                    Seek(row.Frame);
                    SelectEvidence(row);
                }
                var prefix = row.Root > 0 ? $"施法根 #{row.Root}" : "未关联到具体施法";
                EditorGUILayout.LabelField(new GUIContent($"{prefix} · {row.Text}", row.Detail), EditorStyles.wordWrappedMiniLabel);
            }
            if (rows.Length == 0)
                EditorGUILayout.LabelField(_evidenceCategory == (int)MobaSkillPreviewEvidence.Kind.Hfsm + 1
                    ? "未观察到 HFSM 请求或状态结果；请切换到“规则”类别确认规则是否命中。"
                    : "没有匹配记录，不代表未执行。", EditorStyles.miniLabel);
            else if (rows.Length > 80) EditorGUILayout.LabelField($"仅列前 80 / {rows.Length} 条。", EditorStyles.miniLabel);
        }

        private void DrawEvidenceRerunResult()
        {
            var (capture, baseline, candidates, match) = _evidenceRerunResult;
            var before = baseline.Before;
            var query = before.Category == MobaSkillPreviewEvidence.Kind.Query;
            var actor = query ? before.QueryContext.ActorId : before.RuleContext.ActorId;
            EditorGUILayout.LabelField($"重跑对照 · {baseline.CaseId} · 已发布配置", EditorStyles.wordWrappedMiniLabel);
            if (query)
            {
                capture.QueryRevisions.TryGetValue(before.ConfigId, out var afterRevision);
                var status = baseline.QueryRevision == null || afterRevision == null ? "无法确认变化（缺少行指纹）"
                    : baseline.QueryRevision == afterRevision ? "未变" : "已变";
                EditorGUILayout.LabelField($"用例加载的查询行：{status} · {MobaSkillFlowRevision.Short(baseline.QueryRevision) ?? "未知"} → " +
                    $"{MobaSkillFlowRevision.Short(afterRevision) ?? "未知"}（不校验源表草稿）", EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.LabelField($"上次 F{before.Frame} · 角色 #{actor} · {before.Text}",
                EditorStyles.wordWrappedMiniLabel);
            if (match is { } row)
            {
                var delta = row.Frame - before.Frame;
                var timing = delta < 0 ? $"提前 {-delta} 帧" : delta > 0 ? $"延后 {delta} 帧" : "帧未变化";
                var result = !query ? "" : MobaSkillPreviewEvidence.SameQuerySelection(before.QueryContext.Search, row.QueryContext.Search)
                    ? "选敌统计和名单未变 · " : "选敌统计或名单变化 · ";
                DrawRerunCandidate(row, $"本次 · {timing} · {result}{row.Text}");
            }
            else if (candidates.Length == 0)
                EditorGUILayout.LabelField(query ? "本次未观察到可关联的同一查询，不代表未执行。"
                    : "本次未观察到匹配记录，不代表规则未执行。", EditorStyles.wordWrappedMiniLabel);
            else
            {
                EditorGUILayout.LabelField($"无法唯一对应上次施法或诊断，本次有 {candidates.Length} 条候选；未自动跳转。",
                    EditorStyles.wordWrappedMiniLabel);
                foreach (var candidate in candidates.Take(4))
                    DrawRerunCandidate(candidate, $"施法根 #{candidate.Root} · {candidate.Text}");
                if (candidates.Length > 4) EditorGUILayout.LabelField("此处仅列前 4 条，可在下方查看证据。", EditorStyles.miniLabel);
            }
            EditorGUILayout.LabelField("用例观测，不是断言；未记录规则修订。", EditorStyles.wordWrappedMiniLabel);
        }

        private void DrawRerunCandidate(MobaSkillPreviewEvidence.Row row, string label)
        {
            using var line = new EditorGUILayout.HorizontalScope();
            if (GUILayout.Button($"F{row.Frame}", GUILayout.Width(48)))
            {
                SetPlaying(false);
                Seek(row.Frame);
                SelectEvidence(row);
            }
            EditorGUILayout.LabelField(new GUIContent(label, row.Detail), EditorStyles.wordWrappedMiniLabel);
        }

        private void SelectEvidence(MobaSkillPreviewEvidence.Row row)
        {
            _selectedEvidenceRow = row;
            _selectedEvidenceDetail = $"F{row.Frame} · {row.Text}\n{row.Detail}";
            _selectedEvidenceFlow = _focusedResourcesDirty ? default : ResolveEvidenceFlow(row);
            _hasTimelineTrialRoute = !_focusedResourcesDirty && _flowDraft == null && row.ObservedRule &&
                ResolveEvidenceFlow(row, timelineOnly: true).FlowId > 0;
            _selectedRuleHasSource = !_focusedResourcesDirty && row.Editor == MobaSkillPreviewEvidence.Route.Trigger &&
                MobaExplainWorkbenchTools.FindTriggerModule(row.ConfigId) != null;
        }

        internal (int FlowId, string PhaseId, string Note) ResolveEvidenceFlow(MobaSkillPreviewEvidence.Row row, bool timelineOnly = false)
        {
            if (row.Root <= 0 || (!row.ObservedRule && row.Editor is not (MobaSkillPreviewEvidence.Route.PreCast or MobaSkillPreviewEvidence.Route.Cast)))
                return default;
            try
            {
                var content = new MobaExplainPublishedContent();
                content.Refresh();
                if (content.Issues.Any(issue => issue.NavigateTo?.FilePath == MobaExplainPublishedContent.PublishedPath(MobaExplainPublishedContent.Flows)))
                    return (0, null, "当前发布 Flow 无法核对；请先检查发布数据。");
                var skill = content.Find(MobaExplainPublishedContent.Skills, _focusedSkillId);
                var preCastId = skill?.Value<int>("PreCastFlowId") ?? 0;
                var castId = skill?.Value<int>("CastFlowId") ?? 0;
                var preCast = Published(preCastId);
                var cast = castId == preCastId ? preCast : Published(castId);
                var published = MobaSkillFlowRevision.Compute(_focusedSkillId, preCastId, castId, id => id == preCastId ? preCast : cast);
                var asset = timelineOnly ? null : AssetDatabase.LoadAssetAtPath<SkillFlowSO>(MobaSkillPipelineExporter.FlowAsset);
                var authored = timelineOnly ? null : MobaSkillFlowRevision.Compute(_focusedSkillId, preCastId, castId, id =>
                {
                    var flow = asset?.dataList?.SingleOrDefault(entry => entry?.Id == id);
                    return flow == null ? null : new SkillFlowMO(MobaFlowDraftPreview.ReadRuntimeRow(JObject.FromObject(MobaSkillPipelineExporter.CompileFlow(flow))));
                });
                return MobaSkillPreviewEvidence.FindFlowSource(row, _preview.FlowRevision, published, authored, preCast, cast, timelineOnly);

                SkillFlowMO Published(int id) => id > 0 && content.Find(MobaExplainPublishedContent.Flows, id) is { } json
                    ? new SkillFlowMO(MobaFlowDraftPreview.ReadRuntimeRow(json)) : null;
            }
            catch (Exception)
            {
                return (0, null, "当前 Flow 无法解析或编译；请检查「变更与校验」。");
            }
        }

        private void DrawEvidenceRoute(MobaSkillPreviewEvidence.Row row)
        {
            if (!string.IsNullOrEmpty(_selectedEvidenceFlow.Note))
                EditorGUILayout.LabelField(_selectedEvidenceFlow.Note, EditorStyles.wordWrappedMiniLabel);
            if (_selectedEvidenceFlow.FlowId > 0 && GUILayout.Button(_selectedEvidenceFlow.PhaseId == null
                    ? "打开对应 Flow" : "定位引用阶段", GUILayout.ExpandWidth(false)))
            {
                _selectedEvidenceFlow = ResolveEvidenceFlow(row);
                if (_selectedEvidenceFlow.FlowId > 0)
                    MobaSkillFlowWorkbench.Open(_focusedSkillId, _selectedEvidenceFlow.FlowId, _selectedEvidenceFlow.PhaseId);
            }
            switch (row.Editor)
            {
                case MobaSkillPreviewEvidence.Route.Query when row.ConfigId > 0 && row.Root > 0:
                    if (GUILayout.Button("编辑目标查询源表行…", GUILayout.ExpandWidth(false))) OpenEvidenceQuery(row);
                    break;
                case MobaSkillPreviewEvidence.Route.Trigger when row.ConfigId > 0:
                    if (_hasTimelineTrialRoute &&
                        GUILayout.Button("编辑引用打点并对照原用例…", GUILayout.ExpandWidth(false)))
                        OpenEvidenceTimelineTrial(row);
                    EditorGUILayout.LabelField(_selectedRuleHasSource ? "规则按 ID 打开当前编辑源，实演未记录规则修订。"
                        : "当前没有可唯一定位的规则编辑源。", EditorStyles.wordWrappedMiniLabel);
                    if (_selectedRuleHasSource && GUILayout.Button("编辑当前规则", GUILayout.ExpandWidth(false)))
                    {
                        var skillId = _focusedSkillId;
                        var title = _focusedSkillTitle;
                        var path = _selection;
                        var entry = _focusedCases.FirstOrDefault(candidate => candidate.Path == path);
                        var baseline = _flowDraft == null && entry != null && row.ObservedRule
                            ? new EvidenceRerun(entry, row, _executionEvidence.Rows.Count(candidate =>
                                MobaSkillPreviewEvidence.SameRuleObservation(row, candidate)) == 1) : null;
                        MobaExplainWorkbenchTools.EditTrigger(row.ConfigId, () =>
                            OpenSkill(skillId, passive: false, title: title, refresh: true, casePath: path, evidenceRerun: baseline));
                    }
                    break;
            }
        }

        private void OpenEvidenceQuery(MobaSkillPreviewEvidence.Row row)
        {
            var skillId = _focusedSkillId;
            var title = _focusedSkillTitle;
            var entry = _focusedCases.FirstOrDefault(candidate => candidate.Path == _selection);
            Action rerun = null;
            string caseId = null;
            if (_flowDraft == null && entry != null && MobaSkillPreviewEvidence.SameRerunObservation(row, row))
            {
                _preview.QueryRevisions.TryGetValue(row.ConfigId, out var revision);
                var baseline = new EvidenceRerun(entry, row, _executionEvidence.Rows.Count(candidate =>
                    MobaSkillPreviewEvidence.SameRerunObservation(row, candidate)) == 1, revision);
                caseId = entry.CaseId;
                rerun = () => OpenSkill(skillId, passive: false, title: title, evidenceRerun: baseline);
            }
            MobaMappedWorkbookWindow.OpenTable(MobaTargetQueryWorkbook.TableId, row.ConfigId.ToString(), caseId, rerun);
        }

        private void OpenEvidenceTimelineTrial(MobaSkillPreviewEvidence.Row row)
        {
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("请在编辑模式调整时间轴。");
                var route = ResolveEvidenceFlow(row, timelineOnly: true);
                var entry = _focusedCases.FirstOrDefault(candidate => candidate.Path == _selection);
                if (route.FlowId <= 0 || string.IsNullOrWhiteSpace(route.PhaseId) || entry == null || string.IsNullOrEmpty(entry.CaseId))
                    throw new InvalidDataException("无法唯一核对引用阶段或原用例，请重跑已发布预览。");

                var source = MobaFlowDraftPreview.ImportAuthorSource();
                if (EditorUtility.IsDirty(source)) throw new InvalidOperationException("请先处理 SkillFlowCO 的未保存修改。");
                var content = new MobaExplainPublishedContent();
                content.Refresh();
                var skill = content.Find(MobaExplainPublishedContent.Skills, _focusedSkillId)
                    ?? throw new InvalidDataException("找不到技能的已发布绑定。");
                var baseline = MobaFlowDraftPreview.ReadPublished(_focusedSkillId, skill.Value<int>("PreCastFlowId"),
                    skill.Value<int>("CastFlowId"), new AbilityKit.Demo.Moba.View.Config.ResourcesTextAssetLoader());
                if (baseline.Revision != _preview.FlowRevision)
                    throw new InvalidDataException("当前发布 Flow 与原用例的加载版本不同，请先重跑已发布预览。");
                var existing = baseline.CompareTimelinePoint(baseline.Recompile(source.dataList), route.FlowId, route.PhaseId,
                    row.ConfigId, requireChange: false);
                MobaSkillFlowWorkbench.OpenTimelineTrial(new MobaTimelineTrial(baseline, entry, route.FlowId, route.PhaseId, row), existing.After);
            }
            catch (Exception error)
            {
                _selectedEvidenceDetail = $"未打开时间轴试跑：{error.Message}";
            }
        }
    }
}
