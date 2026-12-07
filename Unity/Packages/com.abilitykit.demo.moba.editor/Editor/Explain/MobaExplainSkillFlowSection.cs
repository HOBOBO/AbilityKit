using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AbilityKit.Ability.Explain;
using AbilityKit.Ability.Explain.Editor;
using AbilityKit.Demo.Moba.Share.Config;
using UnityEngine;
using UnityEngine.UIElements;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 在技能详情内复用已解析的阶段树，提供流程浏览及阶段局部时间尺。
    /// </summary>
    internal sealed class MobaExplainSkillFlowSection : IExplainDetailsSectionProvider
    {
        private static readonly Color Selected = new Color(0.18f, 0.43f, 0.66f);
        private static readonly Color Logic = new Color(0.21f, 0.59f, 0.8f);
        private static readonly Color Presentation = new Color(0.48f, 0.39f, 0.67f);
        private static readonly ConditionalWeakTable<ExplainNode, MobaExplainPhaseDetails> Phases =
            new ConditionalWeakTable<ExplainNode, MobaExplainPhaseDetails>();

        public int Priority => 100;

        internal static void Attach(ExplainNode node, MobaExplainPhaseDetails details) => Phases.Add(node, details);

        internal static bool TryGetPhase(ExplainNode node, out MobaExplainPhaseDetails details) =>
            Phases.TryGetValue(node, out details);

        public bool CanProvide(ExplainNode node, ExplainDetailsContext context) =>
            node?.Kind == "skill" && node.Children.Any(IsFlow);

        public void Build(VisualElement container, ExplainNode node, ExplainDetailsContext context)
        {
            var section = new Foldout { name = "moba-skill-flow", text = "技能管线与打点", value = false };
            section.style.marginTop = 10;
            section.Add(Heading("技能流程 · 已发布配置"));
            section.Add(Text("点选阶段查看编辑入口和打点。箭头表示配置顺序，不是实战时间。"));
            var detail = new VisualElement { name = "moba-stage-details" };
            detail.style.marginTop = 10;
            var cards = new Dictionary<ExplainNode, Button>();
            var stageOrder = new List<ExplainNode>();
            Button selected = null;
            void Select(ExplainNode phase)
            {
                if (!TryGetPhase(phase, out var data)) return;
                SetSelected(selected, false);
                selected = cards[phase];
                SetSelected(selected, true);
                RenderStage(detail, phase, data);
            }

            foreach (var flow in node.Children.Where(IsFlow))
            {
                var group = new VisualElement { name = "moba-flow-group" };
                group.style.marginTop = 6;
                group.Add(Heading(flow.Title));
                var stages = ChildPhases(flow);
                if (stages.Count == 0)
                {
                    group.Add(Text(flow.Severity == ExplainSeverity.Error ? "缺少已发布流程。" : "没有已发布阶段。"));
                    AddActions(group, flow.Actions.Where(IsFlowEditor));
                }
                else DrawStages(group, stages, SkillPhaseType.Sequence, Select, cards, stageOrder);
                section.Add(group);
            }
            section.Add(detail);
            container.Add(section);
            var initial = stageOrder.FirstOrDefault(phase => TryGetPhase(phase, out var data) && data.DurationMs.HasValue)
                ?? stageOrder.FirstOrDefault();
            if (initial != null) Select(initial);
        }

        private static bool IsFlow(ExplainNode node) => node.Kind == MobaExplainPublishedContent.Flows;

        internal static List<ExplainNode> ChildPhases(ExplainNode node) =>
            node.Children.Where(child => Phases.TryGetValue(child, out _)).ToList();

        internal static void DrawStages(VisualElement container, IReadOnlyList<ExplainNode> stages, SkillPhaseType parentType,
            Action<ExplainNode> select, Dictionary<ExplainNode, Button> cards, List<ExplainNode> stageOrder,
            bool collapsible = false)
        {
            var sequence = parentType == SkillPhaseType.Sequence;
            var lane = new VisualElement();
            lane.style.flexDirection = sequence ? FlexDirection.Row : FlexDirection.Column;
            lane.style.flexWrap = sequence ? Wrap.Wrap : Wrap.NoWrap;
            lane.style.alignItems = sequence ? Align.FlexStart : Align.Stretch;
            container.Add(lane);

            for (var index = 0; index < stages.Count; index++)
            {
                var stage = stages[index];
                if (!TryGetPhase(stage, out var data)) continue;
                var item = new VisualElement();
                item.style.minWidth = 0;
                item.style.maxWidth = Length.Percent(100);
                item.style.marginRight = 4;
                var row = Row();
                if (sequence && index > 0) row.Add(new Label("→"));
                var badge = parentType is SkillPhaseType.Parallel or SkillPhaseType.Race ? $"分支 {index + 1} · " : string.Empty;
                var duration = data.DurationMs.HasValue ? $" · {data.DurationMs} ms" : string.Empty;
                var card = new Button(() => select(stage))
                {
                    name = "moba-stage-card", text = badge + PhaseLabel(data.Type) + duration,
                    tooltip = string.IsNullOrEmpty(data.PhaseId) ? "没有稳定阶段 ID" : data.PhaseId
                };
                row.Add(card);
                item.Add(row);
                lane.Add(item);
                cards.Add(stage, card);
                stageOrder.Add(stage);

                var children = ChildPhases(stage);
                if (children.Count == 0) continue;
                var nested = collapsible ? new Foldout { text = $"子阶段（{children.Count}）", value = true } : new VisualElement();
                nested.style.marginLeft = 12;
                nested.style.paddingLeft = 5;
                nested.style.borderLeftWidth = 1;
                nested.style.borderLeftColor = Logic;
                item.Add(nested);
                DrawStages(nested, children, data.Type, select, cards, stageOrder, collapsible);
            }
        }

        private static void RenderStage(VisualElement detail, ExplainNode phase, MobaExplainPhaseDetails data)
        {
            detail.Clear();
            detail.Add(Heading(phase.Title));
            if (string.IsNullOrEmpty(data.PhaseId)) detail.Add(Text("此阶段没有稳定 ID，只能打开所属 Flow。"));
            if (!data.DurationMs.HasValue)
            {
                if (data.Type is SkillPhaseType.AwaitEvent or SkillPhaseType.WaitUntil)
                    detail.Add(Text("等事件或条件满足；这里不推算固定结束时间。"));
                if (data.Type is SkillPhaseType.Parallel or SkillPhaseType.Race or SkillPhaseType.Repeat)
                    detail.Add(Text("该节点组织子阶段；点击子阶段查看各自配置。"));
            }
            if (data.BindingLabel != null) detail.Add(Text(data.BindingLabel));
            AddActions(detail, phase.Actions.Where(action => IsFlowEditor(action) || IsEditor(action, "timeline")));
            foreach (var trigger in phase.Children.Where(child => child.Kind == MobaExplainPublishedContent.Triggers))
            {
                if (!data.DurationMs.HasValue || !data.Points.Any(point => ReferenceEquals(point.Trigger, trigger)))
                    AddTrigger(detail, trigger);
            }
            if (!data.DurationMs.HasValue) return;
            DrawLogicRuler(detail, data);
            DrawPresentation(detail, data);
        }

        private static void DrawLogicRuler(VisualElement detail, MobaExplainPhaseDetails data)
        {
            var duration = data.DurationMs.Value;
            detail.Add(Heading("逻辑打点 · 阶段局部时间"));
            var bar = Ruler(detail, duration, "moba-logic-ruler");
            var pointDetail = new VisualElement { name = "moba-point-details" };
            var targets = Row();
            Button selected = null;
            var points = data.Points.OrderBy(point => point.AtMs).GroupBy(point => point.AtMs).ToArray();
            foreach (var group in points)
            {
                var target = new Button { name = "moba-point-pick", text = $"{group.Key} ms · {group.Count()} 个触发" };
                void SelectPoint()
                {
                    SetSelected(selected, false);
                    selected = target;
                    SetSelected(target, true);
                    pointDetail.Clear();
                    foreach (var point in group)
                    {
                        var tag = string.IsNullOrEmpty(point.Tag) ? string.Empty : $" · {point.Tag}";
                        pointDetail.Add(Text($"{point.AtMs} ms · Trigger #{point.TriggerId}{tag} · " +
                            (point.AbortOnFailure ? "失败时中止" : "失败时继续")));
                        AddTrigger(pointDetail, point.Trigger);
                    }
                }

                target.clicked += SelectPoint;
                targets.Add(target);
                var marker = new Button(SelectPoint) { name = "moba-point-marker", tooltip = target.text };
                PlaceOnRuler(marker, group.Key, duration);
                marker.style.width = 10;
                marker.style.marginLeft = -5;
                marker.style.minWidth = 0;
                marker.style.minHeight = 0;
                marker.style.backgroundColor = Logic;
                bar.Add(marker);
                if (selected == null) SelectPoint();
            }
            detail.Add(targets);
            detail.Add(pointDetail);
            if (points.Length == 0) pointDetail.Add(Text("该阶段没有已发布逻辑打点。"));
        }

        private static void DrawPresentation(VisualElement detail, MobaExplainPhaseDetails data)
        {
            if (data.PresentationNote != null) detail.Add(Text(data.PresentationNote));
            var asset = data.Presentation;
            if (asset == null) return;
            detail.Add(Heading("同源演出导出 · 配置预览"));
            var duration = (double)asset.length * 1000;
            foreach (var group in asset.groups.Where(group => group?.active == true && group.tracks != null))
            foreach (var track in group.tracks.Where(track => track?.active == true && track.clips?.Count > 0))
            {
                detail.Add(Text($"{group.name} / {track.name}"));
                var bar = Ruler(detail, duration, "moba-presentation-ruler");
                foreach (var clip in track.clips.Where(clip => clip != null))
                {
                    var start = (double)clip.start * 1000;
                    var length = (double)clip.length * 1000;
                    var type = clip.type.Substring(clip.type.LastIndexOf('.') + 1);
                    var title = $"{start:0.##} ms · {type} · {length:0.##} ms";
                    if (clip.args != null && clip.args.TryGetValue("presentationTemplateId", out var template))
                        title += $" · 演出模板 #{template}";
                    var range = new VisualElement { tooltip = title };
                    PlaceOnRuler(range, start, duration);
                    range.style.width = Length.Percent(Percent(start + length, duration) - Percent(start, duration));
                    range.style.minWidth = 3;
                    range.style.backgroundColor = Presentation;
                    bar.Add(range);
                    detail.Add(Text(title));
                }
            }
        }

        private static void AddTrigger(VisualElement detail, ExplainNode trigger)
        {
            if (trigger == null) return;
            detail.Add(Text(trigger.Title));
            if (trigger.Severity == ExplainSeverity.Error) detail.Add(Text("已发布 Trigger 引用缺失。"));
            else AddActions(detail, trigger.Actions.Where(action => IsEditor(action, "trigger") ||
                action.Name == "打开共享运行时规则源"));
        }

        private static void AddActions(VisualElement detail, IEnumerable<ExplainAction> actions)
        {
            var row = Row();
            foreach (var action in actions)
            {
                row.Add(new Button(() =>
                {
                    var navigator = AbilityExplainRegistry.GetNavigator(action.NavigateTo);
                    if (navigator?.CanNavigate(action.NavigateTo) == true) navigator.Navigate(action.NavigateTo);
                }) { text = action.Name });
            }
            if (row.childCount > 0) detail.Add(row);
        }

        private static bool IsFlowEditor(ExplainAction action) => IsEditor(action, "flow");
        private static bool IsEditor(ExplainAction action, string tool) => action.NavigateTo?.EditorId == "moba_workbench/" + tool;

        private static VisualElement Ruler(VisualElement detail, double duration, string name)
        {
            var ticks = Row();
            ticks.style.justifyContent = Justify.SpaceBetween;
            ticks.Add(new Label("0 ms"));
            if (duration > 0) ticks.Add(new Label($"{duration:0.##} ms"));
            detail.Add(ticks);
            var bar = new VisualElement { name = name };
            bar.style.height = 18;
            bar.style.marginLeft = 7;
            bar.style.marginRight = 7;
            bar.style.backgroundColor = new Color(0.48f, 0.48f, 0.48f, 0.25f);
            detail.Add(bar);
            return bar;
        }

        private static void PlaceOnRuler(VisualElement marker, double time, double duration)
        {
            marker.style.position = Position.Absolute;
            marker.style.left = Length.Percent(Percent(time, duration));
            marker.style.top = 1;
            marker.style.bottom = 1;
        }

        internal static void SetSelected(Button button, bool selected)
        {
            if (button == null) return;
            button.style.backgroundColor = selected ? new StyleColor(Selected) : new StyleColor(StyleKeyword.Null);
            button.style.color = selected ? new StyleColor(Color.white) : new StyleColor(StyleKeyword.Null);
        }

        private static float Percent(double time, double duration) => duration > 0 ? Mathf.Clamp01((float)(time / duration)) * 100 : 0;

        private static VisualElement Row() => new VisualElement
        {
            style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap, alignItems = Align.Center }
        };

        private static Label Text(string value) => new Label(value) { style = { whiteSpace = WhiteSpace.Normal } };
        private static Label Heading(string value) => new Label(value) { style = { unityFontStyleAndWeight = FontStyle.Bold } };

        internal static string PhaseLabel(SkillPhaseType type) => type switch
        {
            SkillPhaseType.Checks => "检查",
            SkillPhaseType.Timeline => "时间轴",
            SkillPhaseType.Handlers => "处理器",
            SkillPhaseType.RulePlan => "规则触发",
            SkillPhaseType.Sequence => "顺序",
            SkillPhaseType.Parallel => "并行",
            SkillPhaseType.Race => "竞争",
            SkillPhaseType.Repeat => "循环",
            SkillPhaseType.Delay => "延时",
            SkillPhaseType.WaitUntil => "等待条件",
            SkillPhaseType.AwaitEvent => "等待事件",
            SkillPhaseType.Window => "窗口",
            SkillPhaseType.CommitPoint => "提交点",
            SkillPhaseType.Economy => "资源与冷却",
            SkillPhaseType.DerivedSkill => "派生技能",
            _ => type.ToString()
        };
    }
}
