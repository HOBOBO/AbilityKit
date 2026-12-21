using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share.Config;
using Newtonsoft.Json.Linq;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 对比当前作者投影和发布 Flow，保留阶段路径以定位嵌套诊断。
    /// </summary>
    internal static class MobaSkillFlowComparison
    {
        internal sealed class Stage
        {
            internal SkillPhaseDTO Phase;
            internal string Path;
            internal string AuthorPath;
            internal string Id => Phase.PhaseId?.Trim() ?? string.Empty;
            internal string Title => $"{MobaExplainSkillFlowSection.PhaseLabel((SkillPhaseType)Phase.Type)} · {(Id.Length == 0 ? Path : Id)}";
        }

        internal static IEnumerable<Stage> Stages(SkillFlowDTO flow, int authorIndex = -1)
        {
            var author = $"dataList.Array.data[{authorIndex}].Phases";
            for (var index = 0; index < (flow?.Phases?.Length ?? 0); index++)
                foreach (var stage in Walk(flow.Phases[index], $"phases[{index}]", $"{author}.Array.data[{index}]")) yield return stage;
        }

        private static IEnumerable<Stage> Walk(SkillPhaseDTO phase, string path, string author)
        {
            if (phase == null) yield break;
            yield return new Stage { Phase = phase, Path = path, AuthorPath = author };
            for (var index = 0; index < (phase.Children?.Length ?? 0); index++)
                foreach (var child in Walk(phase.Children[index], $"{path}.children[{index}]", $"{author}.Children.Array.data[{index}]")) yield return child;
            foreach (var child in Walk(phase.Repeat?.Phase, path + ".repeat.phase", author + ".Phase")) yield return child;
        }

        internal static bool SameFlow(SkillFlowDTO current, SkillFlowDTO published) => published != null &&
            JToken.DeepEquals(MobaSkillPipelineExporter.RuntimeContent(current), MobaSkillPipelineExporter.RuntimeContent(published));

        internal static bool SameFlowFields(SkillFlowDTO current, SkillFlowDTO published) => published != null &&
            JToken.DeepEquals(Without(current, nameof(SkillFlowDTO.Phases)), Without(published, nameof(SkillFlowDTO.Phases)));

        internal static Stage FindDiagnosticStage(IEnumerable<Stage> stages, string path) => stages
            .Where(stage => path == stage.Path || path.StartsWith(stage.Path + ".", StringComparison.Ordinal))
            .OrderByDescending(stage => stage.Path.Length).FirstOrDefault();

        internal static int FindDiagnosticTrigger(Stage stage, string path)
        {
            if (stage == null || path == null || !path.StartsWith(stage.Path + ".", StringComparison.Ordinal)) return 0;
            var relative = path.Substring(stage.Path.Length + 1);
            foreach (var field in MobaSkillFlowTriggerReferences.ReadPhase(stage.Phase, includeInactive: true))
            {
                var fieldPath = field.Path(camelCase: true);
                if (field.TimelineEvent is { } item)
                {
                    if (relative == fieldPath) return item.EffectId;
                    continue;
                }

                if (relative.Length <= fieldPath.Length + 2 || !relative.StartsWith(fieldPath, StringComparison.Ordinal) ||
                    relative[fieldPath.Length] != '[' || relative[relative.Length - 1] != ']') continue;
                var indexText = relative.AsSpan(fieldPath.Length + 1, relative.Length - fieldPath.Length - 2);
                if (int.TryParse(indexText, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < field.Ids.Count)
                    return field.Ids[index];
            }
            return 0;
        }

        internal static IEnumerable<(Stage Current, Stage Published, string Detail)> Changes(SkillFlowDTO current, SkillFlowDTO published, int authorIndex)
        {
            var before = Stages(published).ToList();
            var byId = before.Where(stage => stage.Id.Length > 0).GroupBy(stage => stage.Id)
                .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            var legacyByPath = before.Where(stage => stage.Id.Length == 0).ToDictionary(stage => stage.Path);
            var matched = new HashSet<Stage>();
            foreach (var stage in Stages(current, authorIndex))
            {
                var candidates = stage.Id.Length == 0 ? legacyByPath : byId;
                candidates.TryGetValue(stage.Id.Length == 0 ? stage.Path : stage.Id, out var old);
                if (old == null)
                {
                    yield return (stage, null, "新增阶段");
                    continue;
                }

                matched.Add(old);
                var details = new List<string>();
                if (stage.Path != old.Path) details.Add($"位置：{old.Path} → {stage.Path}");
                var newTiming = stage.Phase.Timeline;
                var oldTiming = old.Phase.Timeline;
                if (newTiming != null && oldTiming != null && !MobaExplainPhaseDetails.SameTimeline(oldTiming, newTiming))
                {
                    details.Add(MobaSkillFlowTimelineBinding.DescribeChange(oldTiming, newTiming));
                    details.Add($"已发布：{DescribePoints(oldTiming)}\n当前：{DescribePoints(newTiming)}");
                }
                var oldTriggers = DirectTriggers(old.Phase).ToArray();
                var newTriggers = DirectTriggers(stage.Phase).ToArray();
                if (!oldTriggers.SequenceEqual(newTriggers))
                    details.Add($"阶段 Trigger：{DescribeIds(oldTriggers)} → {DescribeIds(newTriggers)}");
                if (!JToken.DeepEquals(StageFields(old.Phase), StageFields(stage.Phase)) && details.Count == 0)
                    details.Add("阶段参数已变更");
                if (details.Count > 0) yield return (stage, old, string.Join("\n", details));
            }
            foreach (var removed in before.Where(stage => !matched.Contains(stage)))
                yield return (null, removed, "已从当前流程移除");
        }

        private static string DescribePoints(SkillTimelinePhaseDTO timeline)
        {
            var points = timeline.Events ?? Array.Empty<SkillTimelineEventDTO>();
            if (points.Length == 0) return "无打点";
            return string.Join("、", points.Take(10).Select(point => point == null ? "空打点" :
                $"{point.AtMs}ms / #{point.EffectId}{(string.IsNullOrEmpty(point.EventTag) ? "" : " / " + point.EventTag)}")) +
                (points.Length > 10 ? $" … 共 {points.Length} 条" : "");
        }

        private static string DescribeIds(int[] ids) => ids.Length == 0 ? "无" : string.Join("、", ids.Select(id => $"#{id}"));

        private static IEnumerable<int> DirectTriggers(SkillPhaseDTO phase) =>
            MobaSkillFlowTriggerReferences.ReadPhase(phase, includeInactive: true)
                .Where(field => field.Ids != null).SelectMany(field => field.Ids);

        private static JObject StageFields(SkillPhaseDTO phase)
        {
            var token = Without(phase, nameof(SkillPhaseDTO.Children));
            if (token[nameof(SkillPhaseDTO.Repeat)] is JObject repeat)
            {
                repeat.Remove(nameof(SkillRepeatPhaseDTO.Phase));
                if (!repeat.HasValues) token.Remove(nameof(SkillPhaseDTO.Repeat));
            }
            return token;
        }

        private static JObject Without(object value, string property)
        {
            var token = (JObject)MobaSkillPipelineExporter.RuntimeContent(value);
            token.Remove(property);
            return token;
        }
    }
}
