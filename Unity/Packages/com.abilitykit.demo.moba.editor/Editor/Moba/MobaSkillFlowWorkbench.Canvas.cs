using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Demo.Moba.Share.Config;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaSkillFlowWorkbench
    {
        private static readonly Color CanvasLine = new Color(.49f, .59f, .68f);
        private static readonly Color CanvasText = new Color(.89f, .92f, .95f);
        private static readonly Color CanvasMuted = new Color(.72f, .78f, .84f);
        private readonly Dictionary<string, (Button Card, Label Summary)> _canvasNodes =
            new Dictionary<string, (Button, Label)>();
        private ScrollView _canvasScroll;

        private void UpdateStageNavigation()
        {
            if (_outlineNavigation == null) return;
            var full = !_showComparison && (_preferFullPipeline || _mainTimelineStage == null) && _flow != null;
            var showOutline = full && !_showSkillPicker;
            _navigationToggle.style.display = full ? DisplayStyle.Flex : DisplayStyle.None;
            _navigationToggle.text = showOutline ? "查找技能…" : "返回阶段大纲";
            _outlineNavigation.style.display = showOutline ? DisplayStyle.Flex : DisplayStyle.None;
            _skillNavigation.style.display = showOutline ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void DrawFlowCanvas(IReadOnlyList<MobaSkillFlowStructure> stages, bool reveal)
        {
            _flowHeader.Add(LabelText("施法流程 · 箭头表示阶段推进，不是时间刻度 · 双击已绑定的时间轴打开 ActionEditor"));
            if (stages.Count == 0)
            {
                _canvasScroll.Add(new HelpBox("流程暂无阶段。可从上方添加顶层阶段。", HelpBoxMessageType.Info));
                return;
            }

            var graph = new VisualElement { style = { alignItems = Align.Center, paddingLeft = 16, paddingRight = 16,
                paddingTop = 16, paddingBottom = 20, minWidth = Length.Percent(100) } };
            graph.Add(CanvasTerminal("流程入口", new Color(.56f, .67f, .78f)));
            graph.Add(CanvasArrow(horizontal: false));
            AddOrdered(graph, stages, string.Empty, horizontal: false);
            graph.Add(CanvasArrow(horizontal: false));
            graph.Add(CanvasTerminal("流程正常结束", new Color(.45f, .73f, .58f)));
            _canvasScroll.Add(graph);
            UpdateCanvasSelection();
            if (reveal) RevealCanvasSelection();
        }

        private void AddOrdered(VisualElement lane, IReadOnlyList<MobaSkillFlowStructure> stages, string prefix, bool horizontal)
        {
            for (var index = 0; index < stages.Count; index++)
            {
                if (index > 0) lane.Add(CanvasArrow(horizontal));
                lane.Add(CreateCanvasStage(stages[index], prefix + (index + 1)));
            }
        }

        private VisualElement CreateCanvasStage(MobaSkillFlowStructure stage, string number)
        {
            var accent = StageAccent(stage.Phase.PhaseType);
            var card = new Button(() => SelectCanvasStage(stage)) { name = "skillflow-stage-node",
                userData = stage.Phase.PhaseId, focusable = true, style =
                { width = 142, minHeight = 63, alignSelf = Align.Center, flexShrink = 0,
                    marginLeft = 0, marginRight = 0, marginTop = 0, marginBottom = 0,
                    paddingLeft = 8, paddingRight = 8, paddingTop = 6, paddingBottom = 6,
                    alignItems = Align.Stretch, borderTopWidth = 3, borderTopColor = accent } };
            var title = LabelText($"{number}  {MobaExplainSkillFlowSection.PhaseLabel(stage.Phase.PhaseType)}", bold: true);
            title.pickingMode = PickingMode.Ignore;
            title.style.color = CanvasText;
            card.Add(title);
            var summary = LabelText(string.Empty);
            summary.style.fontSize = 11;
            summary.style.color = CanvasMuted;
            summary.pickingMode = PickingMode.Ignore;
            card.Add(summary);
            _canvasNodes[stage.Path] = (card, summary);
            RefreshCanvasSummary(stage);
            if (stage.Phase is SkillTimelinePhaseDef)
            {
                card.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (evt.button == 0 && evt.clickCount == 2 && TryOpenStageTimeline(stage))
                        evt.StopImmediatePropagation();
                }, TrickleDown.TrickleDown);
            }

            if (stage.Children.Count == 0) return card;
            var group = new VisualElement { name = "skillflow-stage-group", style = { alignItems = Align.Center,
                paddingLeft = 12, paddingRight = 12, paddingTop = 8, paddingBottom = 12,
                backgroundColor = new Color(.17f, .19f, .23f), borderLeftWidth = 2, borderLeftColor = accent } };
            group.Add(card);
            var parallel = stage.Phase is SkillParallelPhaseDef || stage.Phase is SkillRacePhaseDef;
            if (!parallel) group.Add(CanvasArrow(horizontal: false));
            var lane = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.FlexStart } };
            group.Add(lane);
            if (parallel)
            {
                for (var index = 0; index < stage.Children.Count; index++)
                {
                    var branch = new VisualElement { style = { marginLeft = 5, marginRight = 5, marginTop = 7 } };
                    var branchLabel = LabelText($"分支 {index + 1}");
                    branchLabel.style.color = CanvasMuted;
                    branchLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
                    branch.Add(branchLabel);
                    branch.Add(CreateCanvasStage(stage.Children[index], $"{number}.{index + 1}"));
                    lane.Add(branch);
                }
            }
            else AddOrdered(lane, stage.Children, number + ".", horizontal: true);
            return group;
        }

        private void SelectCanvasStage(MobaSkillFlowStructure stage)
        {
            if (!_stageSelections.TryGetValue(stage.Path, out var select)) return;
            select();
            if (_selectedCard?.panel != null && !_showSkillPicker) _diagram.ScrollTo(_selectedCard);
        }

        private void UpdateCanvasSelection()
        {
            foreach (var node in _canvasNodes)
            {
                var selected = _selected?.Path == node.Key;
                node.Value.Card.style.backgroundColor = selected ? new Color(.16f, .32f, .45f) : new Color(.22f, .25f, .30f);
            }
        }

        private void RevealCanvasSelection()
        {
            if (_selected == null || !_canvasNodes.TryGetValue(_selected.Path, out var node)) return;
            _canvasScroll.schedule.Execute(() =>
            {
                if (node.Card.panel != null && _stageSplit.resolvedStyle.display != DisplayStyle.None)
                    _canvasScroll.ScrollTo(node.Card);
            });
        }

        private SerializedProperty StageBinding(MobaSkillFlowStructure stage) => _serialized?.FindProperty(stage.Path)?
            .FindPropertyRelative(nameof(SkillTimelinePhaseDef.MobaLogicTimeline));

        private bool TryOpenStageTimeline(MobaSkillFlowStructure stage)
        {
            if (ReadStageTimelineSource(StageBinding(stage)) is not { } source) return false;
            SelectCanvasStage(stage);
            OpenBoundTimeline(stage, source, full: true);
            return true;
        }

        private static string ReadStageTimelineSource(SerializedProperty binding)
        {
            var source = binding?.objectReferenceValue is TextAsset logic
                ? MobaSkillFlowTimelineBinding.SourcePathForLogic(AssetDatabase.GetAssetPath(logic)) : null;
            return source != null && File.Exists(Absolute(source)) ? source : null;
        }

        private void RefreshCanvasSummary(MobaSkillFlowStructure stage)
        {
            if (!_canvasNodes.TryGetValue(stage.Path, out var node)) return;
            node.Card.tooltip = stage.Phase.PhaseId ?? string.Empty;
            if (stage.Phase is SkillTimelinePhaseDef)
            {
                var binding = StageBinding(stage);
                if (binding?.objectReferenceValue is TextAsset logic && logic != null)
                {
                    ReadInspectedLogic(logic);
                    var source = ReadStageTimelineSource(binding);
                    if (source != null) node.Card.tooltip = $"双击打开 ActionEditor\n{source}\n{node.Card.tooltip}";
                    node.Summary.text = _inspectedLogicTimeline == null ? "逻辑导出无法读取" :
                        $"{_inspectedLogicTimeline.DurationMs} ms · {_inspectedLogicTimeline.Events?.Length ?? 0} 个打点\n" +
                        (source == null ? "找不到作者源" : "ActionEditor ↗");
                    return;
                }
            }

            node.Summary.text = stage.Phase switch
            {
                SkillWaitUntilPhaseDef wait when wait.Condition == "ObservedSlotsIdle" =>
                    $"等槽位 {string.Join("、", wait.ObservedSlots ?? Array.Empty<int>())} 空闲{Timeout(wait.TimeoutMs)}",
                SkillRulePlanPhaseDef rule => $"{string.Join("、", (rule.TriggerIds ?? Array.Empty<int>()).Take(2).Select(id => $"#{id}"))}" +
                    $"{((rule.TriggerIds?.Length ?? 0) > 2 ? " 等" : "")}{(rule.AbortOnFailure ? "\n失败时中止" : "")}",
                _ => ReadStageSummary(stage)
            };
        }

        private static VisualElement CanvasTerminal(string text, Color accent)
        {
            var marker = LabelText(text, bold: true);
            marker.style.color = accent;
            marker.style.backgroundColor = new Color(.19f, .23f, .27f);
            marker.style.paddingLeft = marker.style.paddingRight = 10;
            marker.style.paddingTop = marker.style.paddingBottom = 3;
            return marker;
        }

        private static VisualElement CanvasArrow(bool horizontal)
        {
            var arrow = new VisualElement { name = "skillflow-sequence-edge", pickingMode = PickingMode.Ignore,
                style = { width = horizontal ? 24 : 16, height = horizontal ? 15 : 17, flexShrink = 0,
                    marginTop = horizontal ? 24 : 0 } };
            arrow.generateVisualContent += context =>
            {
                var origin = new Vector2(8, 0);
                var direction = Vector2.up;
                var width = Vector2.right;
                var length = 16;
                if (horizontal)
                {
                    origin = new Vector2(0, 7);
                    direction = Vector2.right;
                    width = Vector2.up;
                    length = 23;
                }
                var tip = origin + direction * length;
                var basePoint = tip - direction * 5;
                var painter = context.painter2D;
                painter.strokeColor = CanvasLine;
                painter.lineWidth = 1.5f;
                painter.BeginPath();
                painter.MoveTo(origin);
                painter.LineTo(tip);
                painter.MoveTo(basePoint - width * 3);
                painter.LineTo(tip);
                painter.LineTo(basePoint + width * 3);
                painter.Stroke();
            };
            return arrow;
        }
    }
}
