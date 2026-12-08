#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AbilityKit.Ability.Impl.BattleDemo.Moba.Editor;
using AbilityKit.BattleScenario;
using AbilityKit.Demo.Moba.EnvironmentModel;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    internal sealed partial class MobaSkillPreviewWindow
    {
        private string _requestedCasePath;
        private bool _showAcceptance;
        private Vector2 _acceptanceScroll;
        private Task<BattleScenarioRunResult> _acceptanceTask;
        private FocusedObservation _acceptanceOwner;

        /// <summary>
        /// 结果只归属于发起校验时的预览观测；它是独立运行的断言结论，不是播放轨道的判定。
        /// </summary>
        internal sealed class CaseAcceptance
        {
            internal bool Running { get; set; }
            internal BattleScenarioRunResult Result { get; set; }
            internal string Error { get; set; }
            internal string Status => Running ? "校验中…" : Error != null ? "校验未完成"
                : Result == null ? "未校验" : Result.Passed ? "断言通过" : "断言失败";
        }

        internal void OpenFocusedCase(string path)
        {
            _showAcceptance = true;
            if (!_refresh && !_focusedResourcesDirty && _focusedCases.Any(entry => entry.Path == path))
            {
                if (_selection != path || (_pending == null && CurrentObservation?.Window != this)) Select(path);
                return;
            }
            _requestedCasePath = path;
            MarkRefresh();
        }

        internal bool RequestCaseAcceptance(Func<AbilityKit.Scenario.TestScenario, Task<BattleScenarioRunResult>> run = null)
        {
            var current = CurrentObservation;
            if (current?.Window != this || _acceptanceTask != null || EditorApplication.isPlayingOrWillChangePlaymode ||
                !DescribeExpectations(current).Any()) return false;

            var acceptance = current.Acceptance;
            acceptance.Result = null;
            acceptance.Error = null;
            acceptance.Running = true;
            try
            {
                _acceptanceTask = (run ?? MobaBattleScenarioRunner.RunPreviewAssertionsAsync)(current.Capture.Scenario);
                _acceptanceOwner = current;
            }
            catch (Exception error)
            {
                acceptance.Running = false;
                acceptance.Error = error.Message;
            }
            ObservationChanged?.Invoke();
            Repaint();
            return true;
        }

        internal void UpdateCaseAcceptance()
        {
            if (_acceptanceTask?.IsCompleted != true) return;
            var task = _acceptanceTask;
            var owner = _acceptanceOwner;
            _acceptanceTask = null;
            _acceptanceOwner = null;
            owner.Acceptance.Running = false;
            try
            {
                var result = task.GetAwaiter().GetResult();
                if (CurrentObservation == owner) owner.Acceptance.Result = result;
            }
            catch (Exception error)
            {
                if (CurrentObservation == owner) owner.Acceptance.Error = error.Message;
            }
            if (CurrentObservation == owner) ObservationChanged?.Invoke();
            Repaint();
        }

        internal static IEnumerable<string> DescribeExpectations(FocusedObservation observation) =>
            DescribeAssertions(observation?.Capture.Scenario?.Expectations as MobaBattleScenarioAssertions);

        internal static IEnumerable<string> DescribeAssertions(MobaBattleScenarioAssertions assertions)
        {
            if (assertions == null) yield break;
            foreach (var item in assertions.MustContain)
                yield return DescribeTraceExpectation(item, required: true);
            foreach (var item in assertions.MustNotContain)
                yield return DescribeTraceExpectation(item, required: false);
            foreach (var item in assertions.State)
                yield return $"结束状态：{item.Alias}.{item.Property} {item.Comparator} {item.ExpectedValue}";
            foreach (var item in assertions.Context)
                yield return $"上下文：{item.Alias} / {item.Kind}.{item.Property} {item.Comparator} {item.ExpectedValue}";
            foreach (var item in assertions.Relationships)
                yield return $"溯源：{item.ParentKind} #{item.ParentConfigId} → {item.ChildKind} #{item.ChildConfigId}";
            foreach (var item in assertions.Prediction)
                yield return $"同步：{item.Property} {item.Comparator} {item.ExpectedValue}";

        }

        internal static string DescribeTraceExpectation(MobaTraceAssertion item, bool required)
        {
            var trace = item.Kind +
                (item.ConfigId > 0 ? $" #{item.ConfigId}" : "") +
                (item.UnderEffectId > 0 ? $"（上游效果 #{item.UnderEffectId}）" : "");
            return required ? $"出现 {trace} · {item.MinCount}–{item.MaxCount} 次" : $"不得出现 {trace}";
        }

        internal static IEnumerable<(int Frame, string Caption, bool Attributed)> DescribeEvidence(FocusedObservation current)
        {
            var capture = current.Capture;
            if (capture.Observations == null) yield break;
            var rows = MobaExplainPreviewSection.SelectRows(capture.Observations.Events, current.SkillId, current.Passive,
                capture.CaseObjects.ToHashSet(), capture.Timeline.Frames.Count - 1);
            foreach (var group in rows.GroupBy(row => (MobaExplainPreviewSection.EventLabel(row.Event), row.Event.ConfigId,
                         row.Attributed)).OrderBy(group => group.Min(row => row.Event.Frame)))
            {
                var (label, id, attributed) = group.Key;
                var source = attributed ? "同一施法来源" : "无法归因";
                var count = group.Count();
                yield return (group.Min(row => row.Event.Frame), $"{label} #{id} · {source}" +
                    (count > 1 ? $" · {count} 条，显示首条" : ""), attributed);
            }
        }

        private void DrawCaseAcceptance()
        {
            var current = CurrentObservation;
            if (current?.Window != this) return;
            var acceptance = current.Acceptance;
            _showAcceptance = EditorGUILayout.Foldout(_showAcceptance, "用例验收 · " + acceptance.Status, true);
            if (!_showAcceptance) return;

            using var scroll = new EditorGUILayout.ScrollViewScope(_acceptanceScroll,
                GUILayout.MaxHeight(Mathf.Clamp(position.height * 0.31f, 38f, 230f)));
            _acceptanceScroll = scroll.scrollPosition;
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(_acceptanceTask != null || !DescribeExpectations(current).Any()))
                    if (GUILayout.Button("运行用例校验", GUILayout.ExpandWidth(false))) RequestCaseAcceptance();
                if (!current.Passive && GUILayout.Button("Flow 变更与校验", GUILayout.ExpandWidth(false)))
                    MobaSkillFlowWorkbench.OpenComparison(current.SkillId);
            }
            var backend = MobaBattleScenarioRunner.UsesUnityRoute(current.Capture.Scenario) ? "Unity Route" : "Console Headless";
            EditorGUILayout.LabelField($"校验来源：{backend} 独立运行；不使用实演采样，也不核对实演的配置版本。", EditorStyles.wordWrappedMiniLabel);
            if (_acceptanceTask != null && _acceptanceOwner != current)
                EditorGUILayout.LabelField("上一用例校验尚未结束，结果不会归入此用例。", EditorStyles.wordWrappedMiniLabel);
            if (acceptance.Error != null) EditorGUILayout.HelpBox(acceptance.Error, MessageType.Warning);
            if (acceptance.Result != null)
            {
                var result = acceptance.Result;
                EditorGUILayout.LabelField(result.Summary, EditorStyles.wordWrappedMiniLabel);
                foreach (var failure in result.AssertionFailures ?? Array.Empty<BattleScenarioAssertionFailure>())
                    EditorGUILayout.HelpBox($"{failure.Group} #{failure.Index + 1}\n预期：{failure.Expected}\n实际：{failure.Actual}", MessageType.Warning);
            }

            EditorGUILayout.LabelField("预期 · 用例断言", EditorStyles.miniBoldLabel);
            var expectations = DescribeExpectations(current).ToArray();
            if (expectations.Length == 0) EditorGUILayout.LabelField("此用例没有可运行的断言。", EditorStyles.wordWrappedMiniLabel);
            foreach (var text in expectations) EditorGUILayout.LabelField(text, EditorStyles.wordWrappedMiniLabel);

            EditorGUILayout.LabelField("实际观测 · 此次实演中的用例关注对象", EditorStyles.miniBoldLabel);
            var capture = current.Capture;
            if (capture.InputRejections.Count > 0 || (capture.Observations != null &&
                (capture.Observations.Metrics.EvictedCount != 0 || capture.Observations.Metrics.RejectedCount != 0)))
                EditorGUILayout.LabelField("有输入未执行或诊断样本丢失；以下仅为保留观测。", EditorStyles.wordWrappedMiniLabel);
            var evidence = DescribeEvidence(current).ToArray();
            if (evidence.Length == 0)
                EditorGUILayout.LabelField("没有采样记录，不代表未触发。", EditorStyles.wordWrappedMiniLabel);
            foreach (var (frame, caption, _) in evidence)
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button($"F{frame}", GUILayout.Width(49))) current.OpenFrame(frame);
                EditorGUILayout.LabelField(caption, EditorStyles.wordWrappedMiniLabel);
            }
        }
    }
}
#endif
