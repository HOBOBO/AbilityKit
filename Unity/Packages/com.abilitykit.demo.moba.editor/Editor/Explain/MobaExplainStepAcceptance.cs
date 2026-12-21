using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Explain.Editor;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Editor.BattleScenario;
using AbilityKit.Demo.Moba.EnvironmentModel;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>对照已保存用例与现有预览；对象生命周期不能证明规则或回调执行。</summary>
    internal static class MobaExplainStepAcceptance
    {
        private const int RowLimit = 5;
        private static readonly ScenarioPreviewCache<MobaBattleScenarioAssertions> Assertions = new(4);

        internal readonly struct Binding
        {
            internal readonly (BattleDiagnosticDefinitionKind Kind, int Id) Object;
            internal readonly string Trace;
            internal readonly BattleDiagnosticEventKind? Event;
            internal readonly string Callback;

            internal Binding(BattleDiagnosticDefinitionKind kind, int id, string trace,
                BattleDiagnosticEventKind? observation, string callback = null)
            {
                Object = (kind, id);
                Trace = trace;
                Event = observation;
                Callback = callback;
            }
        }

        internal sealed class Scope
        {
            internal readonly int SkillId;
            internal readonly bool Passive;
            internal readonly string Title;
            internal readonly IReadOnlyList<string> Owners;
            internal readonly IReadOnlyList<BattleScenarioCaseEntry> Cases;
            internal readonly string FlowRevision;
            internal string SelectedPath;
            private readonly Dictionary<((BattleDiagnosticDefinitionKind Kind, int Id), BattleDiagnosticEventKind?), int> _uses = new();

            internal Scope(int skillId, bool passive, string title, IReadOnlyList<string> owners,
                IReadOnlyList<BattleScenarioCaseEntry> cases, string flowRevision)
            {
                SkillId = skillId;
                Passive = passive;
                Title = title;
                Owners = owners;
                Cases = cases;
                FlowRevision = flowRevision;
            }

            internal void Register(Binding binding)
            {
                var key = (binding.Object, binding.Event);
                _uses.TryGetValue(key, out var count);
                _uses[key] = count + 1;
            }

            internal bool IsAmbiguous(Binding binding) =>
                _uses.TryGetValue((binding.Object, binding.Event), out var count) && count > 1;

            internal bool Matches(MobaSkillPreviewWindow.FocusedObservation current) =>
                current != null && current.SkillId == SkillId && current.Passive == Passive;
        }

        internal static void Build(VisualElement panel, ExplainNode node, MobaExplainSelectionSection.Details details, ExplainDetailsContext context)
        {
            var scope = details.Acceptance;
            var body = new VisualElement { name = "moba-step-acceptance", style = { marginTop = 6 } };
            if (details.SkillOverview)
            {
                var summary = new Foldout { name = "moba-skill-case-results", text = "技能级用例结果", value = false };
                summary.Add(body);
                panel.Add(summary);
            }
            else panel.Add(body);

            void Render()
            {
                context?.SetRelationEvidenceFrame(node, null);
                body.Clear();
                var current = MobaSkillPreviewWindow.CurrentObservation;
                if (!scope.Matches(current)) current = null;
                var choices = scope.Cases.ToList();
                if (!details.SkillOverview && details.Bindings.Count > 0)
                    choices = choices.OrderByDescending(candidate => HasStepExpectation(details.Bindings, candidate)).ToList();
                var entry = choices.FirstOrDefault(item => item.Path == (scope.SelectedPath ?? current?.Case.Path)) ?? choices.FirstOrDefault();
                if (current?.Case.Path != entry?.Path) current = null;
                var report = Assess(details, entry, current);
                var verify = MobaExplainSelectionSection.Group("moba-step-verify", details.SkillOverview ? "已发布配置" : "怎么验证？ · 已发布配置");
                body.Add(verify);
                if (entry != null)
                {
                    var selector = new PopupField<BattleScenarioCaseEntry>(null, choices, choices.IndexOf(entry), FormatCase, FormatCase)
                        { name = "moba-step-case" };
                    selector.RegisterValueChangedCallback(change => { scope.SelectedPath = change.newValue.Path; Render(); });
                    selector.style.minWidth = 0;
                    verify.Add(selector);
                    if (!details.SkillOverview || current != null)
                        verify.Add(CaseButton(current == null ? "运行已发布用例" : "打开本次预览", refresh: false));
                    if (current != null) verify.Add(CaseButton("刷新已发布配置并重跑", refresh: true));
                }
                if (!scope.Passive && !details.SkillOverview && context != null)
                    verify.Add(new Button(() => MobaSkillFlowWorkbench.OpenComparison(scope.SkillId, context.CaptureReturn(), entry?.Path))
                    { name = "moba-step-draft-route", text = "试跑未发布 Flow → 技能管线",
                        tooltip = "在变更与校验中试跑；只读取 Flow 草稿与已导出的时间轴。", style = { whiteSpace = WhiteSpace.Normal } });
                var expected = new Foldout { name = "moba-step-expectations", text = "用例预期", value = false };
                var observed = new VisualElement { name = "moba-step-observations" };
                verify.Add(expected);
                verify.Add(observed);
                expected.Add(Text(report.ExpectationNote));
                AddLines(expected, report.Expectations);
                observed.Add(Text(report.State));
                observed.Add(Text(report.ObservationNote));
                if (report.Version != null) observed.Add(Text(report.Version));
                foreach (var evidence in report.Evidence.Take(RowLimit))
                {
                    if (evidence.Jump && current != null)
                        observed.Add(new Button(() =>
                        {
                            if (current.OpenFrame(evidence.Frame, context?.CaptureReturn()) && !details.SkillOverview)
                                context?.SetRelationEvidenceFrame(node, evidence.Frame);
                        })
                        {
                            name = "moba-step-evidence-frame", text = EvidenceText(evidence), style = { whiteSpace = WhiteSpace.Normal }
                        });
                    else observed.Add(Text(EvidenceText(evidence)));
                }
                if (report.Evidence.Count > RowLimit) observed.Add(Text($"另有 {report.Evidence.Count - RowLimit} 组观测，见战斗预览。"));
                var copy = new Button { name = "moba-step-copy", text = "复制问题摘要" };
                copy.clicked += () => { EditorGUIUtility.systemCopyBuffer = FormatSummary(node, details, entry, report); copy.text = "已复制问题摘要"; };
                body.Add(copy);

                Button CaseButton(string text, bool refresh) => new Button(() =>
                    {
                        scope.SelectedPath = entry.Path;
                        MobaSkillPreviewWindow.OpenSkill(scope.SkillId, scope.Passive, scope.Title, casePath: entry.Path,
                            refresh: refresh, returnToExplanation: context?.CaptureReturn());
                    }) { name = refresh ? "moba-step-refresh-case" : "moba-step-open-case", text = text, style = { whiteSpace = WhiteSpace.Normal } };
            }

            body.RegisterCallback<AttachToPanelEvent>(_ => { MobaSkillPreviewWindow.ObservationChanged += Render; Render(); });
            body.RegisterCallback<DetachFromPanelEvent>(_ => MobaSkillPreviewWindow.ObservationChanged -= Render);
            Render();
        }

        internal sealed class Report
        {
            internal string ExpectationNote;
            internal string ObservationNote;
            internal string State;
            internal string Version;
            internal IReadOnlyList<string> Expectations = Array.Empty<string>();
            internal readonly List<(int Frame, string Caption, bool Jump)> Evidence = new();
        }

        internal static Report Assess(MobaExplainSelectionSection.Details details, BattleScenarioCaseEntry entry,
            MobaSkillPreviewWindow.FocusedObservation current)
        {
            var scope = details.Acceptance;
            if (!scope.Matches(current) || entry == null || current.Case.Path != entry.Path) current = null;
            var report = new Report();
            var bindings = details.Bindings;
            var callback = bindings.Any(binding => binding.Callback != null);
            var overview = details.SkillOverview;
            if (entry == null) report.ExpectationNote = "没有关联的已保存用例。";
            else
            {
                try
                {
                    var assertions = current != null ? current.Capture.Scenario.Expectations as MobaBattleScenarioAssertions :
                        Assertions.GetOrCreate(entry.Path, scenario => scenario.Expectations as MobaBattleScenarioAssertions);
                    report.Expectations = (overview ? MobaSkillPreviewWindow.DescribeAssertions(assertions) :
                        StepExpectations(assertions, bindings)).ToArray();
                    report.ExpectationNote = report.Expectations.Count == 0
                        ? overview ? "此用例没有声明断言。" : "用例未声明此步骤的可对照断言；技能总览可看完整预期。"
                        : overview ? "这是用例声明，不代表当前预览通过。"
                        : callback ? "用例声明了回调的触发事件，不等于断言此回调执行。"
                        : "用例声明了相同对象和事件；它不是对这条规则的执行断言。";
                }
                catch (Exception error)
                {
                    report.ExpectationNote = "读取用例断言失败：" + error.Message;
                }
            }

            report.Version = VersionText(scope.FlowRevision, current?.Capture.FlowRevision);
            report.State = ObservationState(entry != null, current != null, scope.FlowRevision, current?.Capture.FlowRevision);
            if (current == null) { report.ObservationNote = "所选用例未运行，或其观测已清空。"; return report; }
            var capture = current.Capture;
            var tail = $" · 独立用例校验：{current.Acceptance.Status}（不等同于预览观测）";
            if (capture.Observations == null) { report.ObservationNote = "本次未采集诊断事件。" + tail; return report; }
            var metrics = capture.Observations.Metrics;
            if (capture.InputRejections.Count > 0 || metrics.EvictedCount != 0 || metrics.RejectedCount != 0)
                tail += " · 有输入未执行或诊断样本丢失，缺少事件不代表未发生。";
            var revisionMismatch = scope.FlowRevision != null && capture.FlowRevision != null && scope.FlowRevision != capture.FlowRevision;

            if (overview)
            {
                report.ObservationNote = "技能级观测：未提供可靠施法来源的记录仅供查看，不归因到步骤。" + tail;
                foreach (var evidence in MobaSkillPreviewWindow.DescribeEvidence(current))
                    report.Evidence.Add((evidence.Frame, evidence.Caption, !revisionMismatch && evidence.Attributed));
                if (report.Evidence.Count == 0) report.ObservationNote = "本次未观察到用例关注对象的事件。" + tail;
                return report;
            }

            var checks = bindings.Where(binding => binding.Event.HasValue).ToArray();
            if (checks.Length == 0)
            {
                report.ObservationNote = (callback
                    ? "本次对象采集不能证明此回调执行；对象生成、命中或结束不等于回调执行。"
                    : "此步骤暂没有可直接对应的诊断事件，请看技能总览。") + tail;
                return report;
            }
            if (revisionMismatch)
            {
                report.ObservationNote = "预览与解释的 Flow 修订不同；请刷新解释及预览后再对照步骤。" + tail;
                return report;
            }
            var unobserved = new List<string>();
            foreach (var check in checks)
            {
                var rows = SelectEvidence(scope, check, capture.Observations.Events, capture.Timeline.Frames.Count - 1).ToArray();
                if (rows.Length == 0) unobserved.Add($"{check.Trace} #{check.Object.Id}");
                var ambiguous = scope.IsAmbiguous(check);
                foreach (var group in rows.GroupBy(row => (Label: MobaExplainPreviewSection.EventLabel(row.Event), row.Attributed)))
                {
                    var first = group.OrderBy(row => row.Event.Frame).ThenBy(row => row.Event.Sequence).First().Event;
                    var source = group.Key.Attributed ? $"同一施法来源 #{first.RootContextId}" : "无法归因";
                    if (ambiguous) source += "，多个步骤引用同一对象";
                    var count = group.Count();
                    var identity = first.SubjectObject.HasRuntimeId ? $" · 实例 #{first.SubjectObject.RuntimeId}" : "";
                    report.Evidence.Add((first.Frame, $"{group.Key.Label} #{first.ConfigId}{identity} · {source}" +
                        (count > 1 ? $" · {count} 条，显示首条" : ""), group.Key.Attributed && !ambiguous));
                }
            }
            report.ObservationNote = (report.Evidence.Count == 0 ? "本次未观察到匹配事件；不判失败。"
                : report.Evidence.Any(item => item.Jump) ? "已观察到同一施法的对象事件；不证明这条规则执行。"
                : "已观察到匹配事件，但无法归因到此步骤；仅供用例对照。") + tail;
            if (checks.Length > 1 && unobserved.Count > 0)
                report.ObservationNote += " · 未观察到：" + string.Join("、", unobserved) + "；不判失败。";
            return report;
        }

        internal static IEnumerable<(BattleDiagnosticEvent Event, bool Attributed)> SelectEvidence(Scope scope, Binding binding,
            IReadOnlyList<BattleDiagnosticEvent> events, int maxFrame)
        {
            if (binding.Event is not BattleDiagnosticEventKind kind) yield break;
            foreach (var row in MobaExplainPreviewSection.SelectRows(events, scope.SkillId, scope.Passive,
                new HashSet<(BattleDiagnosticDefinitionKind Kind, int Id)> { binding.Object }, maxFrame))
            {
                if (row.Event.Kind != kind) continue;
                if (kind == BattleDiagnosticEventKind.BuffAdded && row.Event.Payload.TryGetBuffLifecycle(out var lifecycle) &&
                    lifecycle.Stage is BattleDiagnosticBuffLifecycleStage.Refreshed or BattleDiagnosticBuffLifecycleStage.StackChanged or
                        BattleDiagnosticBuffLifecycleStage.Interval) continue;
                yield return row;
            }
        }

        internal static IEnumerable<string> StepExpectations(MobaBattleScenarioAssertions assertions, IReadOnlyList<Binding> bindings)
        {
            if (assertions == null || bindings.Count == 0) yield break;
            foreach (var item in assertions.MustContain.Where(Matches)) yield return MobaSkillPreviewWindow.DescribeTraceExpectation(item, true);
            foreach (var item in assertions.MustNotContain.Where(Matches)) yield return MobaSkillPreviewWindow.DescribeTraceExpectation(item, false);

            bool Matches(MobaTraceAssertion item) => bindings.Any(check => !string.IsNullOrEmpty(check.Trace) &&
                item.ConfigId == check.Object.Id && item.Kind == check.Trace);
        }

        private static bool HasStepExpectation(IReadOnlyList<Binding> bindings, BattleScenarioCaseEntry entry)
        {
            try
            {
                var assertions = Assertions.GetOrCreate(entry.Path, scenario => scenario.Expectations as MobaBattleScenarioAssertions);
                return StepExpectations(assertions, bindings).Any();
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string VersionText(string explanation, string observed) => explanation == null && observed == null ? null :
            $"Flow 修订：解释 {MobaSkillFlowRevision.Short(explanation) ?? "未记录"} / 预览 {MobaSkillFlowRevision.Short(observed) ?? "未记录"}（只对照预施法与施法 Flow，不代表整体配置一致）";

        internal static string ObservationState(bool hasCase, bool hasObservation, string explanation, string observed)
        {
            if (!hasCase) return "没有关联用例";
            if (!hasObservation) return "所选用例暂无观测";
            if (explanation == null || observed == null) return "已有观测 · 无法核对 Flow 修订";
            return explanation == observed ? "已有观测 · Flow 修订一致（非整体配置版本）" : "已有观测 · Flow 修订不一致";
        }

        internal static string FormatSummary(ExplainNode node, MobaExplainSelectionSection.Details details,
            BattleScenarioCaseEntry entry, Report report)
        {
            var scope = details.Acceptance;
            var source = details.RuleSource ?? node.Source;
            var locator = source?.TableName != null ? $"{source.TableName} #{source.RowId}" : source?.FilePath;
            var lines = new List<string>
            {
                "【MOBA 技能验收】",
                $"英雄：{(scope.Owners.Count == 0 ? "未定位" : string.Join(" / ", scope.Owners))}",
                $"{(scope.Passive ? "被动" : "技能")}：{scope.Title}（ID {scope.SkillId}）",
                $"步骤：{details.Location}",
                $"发布规则：{string.Join(" · ", new[] { details.Evidence, locator }.Where(value => !string.IsNullOrEmpty(value)).DefaultIfEmpty("未定位"))}",
                $"用例：{(entry == null ? "无已保存用例" : FormatCase(entry))}",
                $"预期：{report.ExpectationNote}"
            };
            lines.AddRange(report.Expectations.Take(RowLimit).Select(text => "- " + text));
            if (report.Expectations.Count > RowLimit) lines.Add($"- 另有 {report.Expectations.Count - RowLimit} 条，见技能总览。");
            lines.Add("观测：" + report.ObservationNote);
            lines.AddRange(report.Evidence.Take(RowLimit).Select(item => "- " + EvidenceText(item)));
            if (report.Evidence.Count > RowLimit) lines.Add($"- 另有 {report.Evidence.Count - RowLimit} 组，见战斗预览。");
            lines.Add(report.Version ?? "版本范围：未记录 Flow 修订；不核对整体配置版本。");
            return string.Join("\n", lines);
        }

        private static string FormatCase(BattleScenarioCaseEntry entry) => $"{entry.Label}（{entry.CaseId}）";

        private static string EvidenceText((int Frame, string Caption, bool Jump) item) => $"第 {item.Frame} 帧 · {item.Caption}";

        private static void AddLines(VisualElement body, IReadOnlyList<string> lines)
        {
            foreach (var line in lines.Take(RowLimit)) body.Add(Text("• " + line));
            if (lines.Count <= RowLimit) return;
            var more = new Foldout { text = $"另有 {lines.Count - RowLimit} 条预期", value = false };
            foreach (var line in lines.Skip(RowLimit)) more.Add(Text("• " + line));
            body.Add(more);
        }

        private static Label Text(string value, bool bold = false) => new(value)
            { style = { whiteSpace = WhiteSpace.Normal, unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal } };
    }
}
