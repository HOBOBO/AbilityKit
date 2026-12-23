using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Explain.Editor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 展示当前选中项的配置依据、局部时点和玩法结果，不执行或修改配置。
    /// </summary>
    internal sealed class MobaExplainSelectionSection : IExplainDetailsSectionProvider
    {
        internal sealed class Details
        {
            internal string Location;
            internal string Evidence;
            internal int? DurationMs;
            internal int? PointMs;
            internal IReadOnlyList<int> TimelinePoints;
            internal MobaExplainStepAcceptance.Scope Acceptance;
            internal readonly List<MobaExplainStepAcceptance.Binding> Bindings = new();
            internal ExplainSourceRef RuleSource;
            internal bool SkillOverview;
            internal int RuleId;
            internal bool IsRuleEntry;
            internal string PublishedActionPath;
            internal string SynopsisLead;
            internal string SynopsisText;
            internal bool SynopsisPreferred;
            internal ExplainAction PrimaryAction;
            internal ExplainAction TimelineAction;
            internal readonly List<(string Label, string Value)> Facts = new();
        }

        private static readonly ConditionalWeakTable<ExplainNode, Details> Selections = new();

        internal static Details For(ExplainNode node) => Selections.GetValue(node, _ => new Details());

        public int Priority => 210;

        public bool CanProvide(ExplainNode node, ExplainDetailsContext context) => node != null && Selections.TryGetValue(node, out _);

        public void Build(VisualElement container, ExplainNode node, ExplainDetailsContext context)
        {
            if (!Selections.TryGetValue(node, out var details)) return;
            var panel = new VisualElement { name = "moba-selection-details", style = { marginBottom = 10 } };
            var rules = Group("moba-selection-rules", details.SkillOverview ? "配置从哪里改？" : "这一步按什么规则生效？");
            panel.Add(rules);
            if (!string.IsNullOrEmpty(details.Location) && !details.SkillOverview)
            {
                var path = details.Location.Split(new[] { " → " }, StringSplitOptions.None);
                if (path.Length > 1)
                {
                    var breadcrumb = (path.Length > 3 ? "… → " : "") + string.Join(" → ", path.Skip(Math.Max(0, path.Length - 3)).Take(Math.Min(2, path.Length - 1)));
                    rules.Add(new Label("上游：" + breadcrumb) { tooltip = details.Location, style = { whiteSpace = WhiteSpace.Normal, fontSize = 11 } });
                }
            }
            if (!string.IsNullOrEmpty(details.Evidence)) rules.Add(Text("依据：" + details.Evidence));
            if (!details.SkillOverview && node.SummaryLines != null)
                foreach (var line in node.SummaryLines.Take(2)) rules.Add(Text(line));
            if (details.DurationMs is int duration && duration > 0) DrawTimeline(rules, details, duration);

            if (details.Facts.Count > 0)
            {
                var facts = new VisualElement { name = "moba-selection-facts", style = { marginTop = 4 } };
                facts.Add(Text("关键参数", bold: true));
                foreach (var (label, value) in details.Facts)
                {
                    var row = new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 3 } };
                    var caption = Text(label, bold: true);
                    caption.style.width = Length.Percent(32);
                    caption.style.flexShrink = 0;
                    var answer = Text(value);
                    answer.style.flexShrink = 1;
                    answer.style.minWidth = 0;
                    row.Add(caption);
                    row.Add(answer);
                    facts.Add(row);
                }
                rules.Add(facts);
            }

            var actions = container.Q<VisualElement>("explain-node-actions");
            if (!details.SkillOverview && (details.PrimaryAction != null || details.TimelineAction != null))
            {
                rules.Add(Text("去哪里改？", bold: true));
                AddRoute(details.PrimaryAction, "moba-step-primary-action");
                AddRoute(details.TimelineAction, "moba-step-timeline-action");
            }
            if (actions != null)
            {
                var more = new Foldout { text = "其他来源与工具", value = false };
                more.Add(actions);
                rules.Add(more);
            }
            if (details.Acceptance != null) MobaExplainStepAcceptance.Build(panel, node, details, context);
            container.Insert(Math.Min(1, container.childCount), panel);

            void AddRoute(ExplainAction action, string name)
            {
                if (action?.NavigateTo == null) return;
                var triggerEditor = action.NavigateTo.EditorId == "moba_workbench/trigger";
                var button = new Button(() => MobaExplainWorkbenchTools.NavigateFromExplanation(action.NavigateTo, context?.CaptureReturn()))
                {
                    name = name, text = triggerEditor ? "编辑此步骤规则 · Triggering" : action.Name,
                    style = { whiteSpace = WhiteSpace.Normal, unityTextAlign = TextAnchor.MiddleLeft }
                };
                button.SetEnabled(context != null);
                rules.Add(button);
            }
        }

        internal static VisualElement Group(string name, string heading)
        {
            var group = new VisualElement { name = name, style = { marginBottom = 6, paddingLeft = 9, paddingRight = 9,
                paddingTop = 6, paddingBottom = 6, backgroundColor = new Color(0.31f, 0.46f, 0.59f, 0.15f) } };
            group.Add(Text(heading, bold: true));
            return group;
        }

        private static void DrawTimeline(VisualElement panel, Details details, int duration)
        {
            var timeline = new VisualElement { name = "moba-selection-timeline", style = { marginTop = 5 } };
            timeline.Add(Text(details.PointMs is int point ? $"阶段局部时间：{point} / {duration} ms" : $"阶段局部时间：0–{duration} ms", bold: true));
            var rail = new VisualElement { style = { height = 12, marginLeft = 6, marginRight = 6, marginBottom = 6,
                backgroundColor = new Color(0.3f, 0.45f, 0.56f, 0.32f) } };
            foreach (var time in (details.TimelinePoints ?? Array.Empty<int>()).Where(time => time >= 0 && time <= duration).Distinct())
            {
                var selected = time == details.PointMs;
                rail.Add(new VisualElement { tooltip = $"阶段开始后 {time} ms", style = { position = Position.Absolute,
                    left = Length.Percent(time * 100f / duration), top = 0, bottom = 0, width = selected ? 4 : 2,
                    backgroundColor = selected ? new Color(0.95f, 0.71f, 0.24f) : new Color(0.47f, 0.68f, 0.81f) } });
            }
            timeline.Add(rail);
            panel.Add(timeline);
        }

        private static Label Text(string text, bool bold = false) => new(text) { style = { whiteSpace = WhiteSpace.Normal,
            marginBottom = 3, unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal } };
    }
}
