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
            internal MobaExplainStepAcceptance.Binding? Binding;
            internal ExplainSourceRef RuleSource;
            internal bool SkillOverview;
            internal readonly List<(string Label, string Value)> Facts = new();
        }

        private static readonly ConditionalWeakTable<ExplainNode, Details> Selections = new();

        internal static Details For(ExplainNode node) => Selections.GetValue(node, _ => new Details());

        public int Priority => 210;

        public bool CanProvide(ExplainNode node, ExplainDetailsContext context) => node != null && Selections.TryGetValue(node, out _);

        public void Build(VisualElement container, ExplainNode node, ExplainDetailsContext context)
        {
            if (!Selections.TryGetValue(node, out var details)) return;
            var panel = new VisualElement { name = "moba-selection-details", style = { marginBottom = 10,
                paddingLeft = 10, paddingRight = 10, paddingTop = 8, paddingBottom = 8,
                backgroundColor = new Color(0.19f, 0.49f, 0.67f, 0.14f) } };
            panel.Add(Text(details.Acceptance == null ? "已发布配置 · 非实战结果" : "1 · 已发布规则", bold: true));
            if (!string.IsNullOrEmpty(details.Location)) panel.Add(Text(details.Location));
            if (details.DurationMs is int duration && duration > 0) DrawTimeline(panel, details, duration);

            if (details.Facts.Count > 0)
            {
                var facts = new VisualElement { name = "moba-selection-facts", style = { marginTop = 4 } };
                foreach (var (label, value) in details.Facts)
                {
                    var row = new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 3 } };
                    var caption = Text(label, bold: true);
                    caption.style.width = 64;
                    caption.style.flexShrink = 0;
                    var answer = Text(value);
                    answer.style.flexShrink = 1;
                    answer.style.minWidth = 0;
                    row.Add(caption);
                    row.Add(answer);
                    facts.Add(row);
                }
                panel.Add(facts);
            }

            if (node.HasChildren && !details.SkillOverview && !string.IsNullOrEmpty(details.Location))
            {
                var next = new VisualElement { name = "moba-selection-children" };
                next.Add(Text("此项下的步骤", bold: true));
                foreach (var child in node.Children.Take(4)) next.Add(Text("• " + child.Title));
                if (node.Children.Count > 4) next.Add(Text($"另有 {node.Children.Count - 4} 项，见玩法流程。"));
                panel.Add(next);
            }
            if (!string.IsNullOrEmpty(details.Evidence)) panel.Add(Text("依据：" + details.Evidence));
            if (details.Acceptance != null) MobaExplainStepAcceptance.Build(panel, node, details);
            container.Insert(Math.Min(1, container.childCount), panel);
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
