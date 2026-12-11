using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Demo.Moba.Share.Config;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaSkillFlowWorkbench
    {
        private readonly HashSet<SkillPhaseDef> _collapsedStages = new HashSet<SkillPhaseDef>();
        private Button _selectedCard;
        private readonly Dictionary<string, Action> _stageSelections = new Dictionary<string, Action>();
        private string _selectedStageNumber;
        private Label _stageDetailSummary;
        private Action _refreshSelectedSummary;

        private void DrawStageOutline(IReadOnlyList<MobaSkillFlowStructure> roots, MobaSkillFlowStructure[] all,
            SkillPhaseDef previous, string diagnosticPath, bool reveal)
        {
            _collapsedStages.IntersectWith(all.Select(stage => stage.Phase));
            if (all.Length == 0)
                _diagram.Add(new HelpBox("这个 Flow 还没有阶段。可添加顶层阶段开始配置。", HelpBoxMessageType.Info));

            var match = FindStage(all, previous, diagnosticPath, _phaseId);
            if (match == null && (!string.IsNullOrWhiteSpace(_phaseId) || diagnosticPath != null))
                _diagram.Add(new HelpBox("指定阶段已找不到，请从列表重新选择。", HelpBoxMessageType.Warning));
            var diagram = _diagram;
            AddLevel(diagram, roots, string.Empty, null);
            if (match == null) DrawInspector();

            void AddLevel(VisualElement container, IReadOnlyList<MobaSkillFlowStructure> stages, string prefix, Action expandParents)
            {
                for (var index = 0; index < stages.Count; index++)
                {
                    var stage = stages[index];
                    var number = prefix + (index + 1);
                    var title = $"{number}  {MobaExplainSkillFlowSection.PhaseLabel(stage.Phase.PhaseType)}";
                    var row = Row();
                    row.style.flexWrap = Wrap.NoWrap;
                    row.style.alignItems = Align.Stretch;
                    var children = new VisualElement { style = { marginLeft = 18, paddingLeft = 6,
                        borderLeftWidth = 1, borderLeftColor = StageAccent(stage.Phase.PhaseType) } };
                    var hasChildren = stage.Children.Count > 0;
                    var expandForMatch = match != null && IsDescendant(stage, match) && (reveal || previous == null);
                    if (expandForMatch) _collapsedStages.Remove(stage.Phase);

                    var card = new Button { tooltip = "点选阶段查看参数", style = { minWidth = 0, flexGrow = 1,
                        minHeight = 42, whiteSpace = WhiteSpace.Normal, unityTextAlign = TextAnchor.MiddleLeft,
                        paddingLeft = 8, paddingTop = 4, paddingBottom = 4, borderLeftWidth = 3,
                        borderLeftColor = StageAccent(stage.Phase.PhaseType) } };
                    var toggle = new Button { tooltip = "展开或折叠子阶段", style = { width = 24, flexShrink = 0 } };
                    if (hasChildren)
                    {
                        toggle.clicked += () =>
                        {
                            if (!_collapsedStages.Add(stage.Phase)) _collapsedStages.Remove(stage.Phase);
                            else if (_selected != null && IsDescendant(stage, _selected)) Select();
                            UpdateExpansion();
                        };
                        UpdateExpansion();
                    }
                    else toggle.style.visibility = Visibility.Hidden;
                    row.Add(toggle);

                    card.clicked += () => { Select(); RevealCanvasSelection(); };
                    _stageSelections[stage.Path] = () => { expandParents?.Invoke(); Select(); };
                    row.Add(card);
                    container.Add(row);
                    RefreshSummary();
                    if (ReferenceEquals(stage, match))
                    {
                        Select();
                        if (reveal) diagram.schedule.Execute(() =>
                        {
                            if (card.panel != null) diagram.ScrollTo(card);
                        });
                    }
                    if (hasChildren)
                    {
                        container.Add(children);
                        AddLevel(children, stage.Children, number + ".", () =>
                        {
                            expandParents?.Invoke();
                            _collapsedStages.Remove(stage.Phase);
                            UpdateExpansion();
                        });
                    }

                    void Select()
                    {
                        MobaExplainSkillFlowSection.SetSelected(_selectedCard, false);
                        _selected = stage;
                        _phaseId = stage.Phase.PhaseId;
                        _selectedStageNumber = number;
                        _selectedCard = card;
                        _refreshSelectedSummary = RefreshSummary;
                        MobaExplainSkillFlowSection.SetSelected(card, true);
                        UpdateCanvasSelection();
                        DrawInspector();
                    }

                    void RefreshSummary()
                    {
                        var summary = ReadStageSummary(stage);
                        card.text = $"{title}\n{summary}";
                        if (ReferenceEquals(stage, _selected) && _stageDetailSummary != null)
                            _stageDetailSummary.text = summary;
                        RefreshCanvasSummary(stage);
                    }

                    void UpdateExpansion()
                    {
                        var visible = !_collapsedStages.Contains(stage.Phase);
                        toggle.text = visible ? "▾" : "▸";
                        children.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                    }
                }
            }
        }

        internal static MobaSkillFlowStructure FindStage(IReadOnlyList<MobaSkillFlowStructure> stages,
            SkillPhaseDef previous, string diagnosticPath, string phaseId)
        {
            var match = diagnosticPath == null
                ? stages.FirstOrDefault(stage => ReferenceEquals(stage.Phase, previous))
                : stages.FirstOrDefault(stage => stage.Path == diagnosticPath);
            if (match != null) return match;
            if (!string.IsNullOrWhiteSpace(phaseId)) return stages.FirstOrDefault(stage =>
                string.Equals(stage.Phase.PhaseId?.Trim(), phaseId.Trim(), StringComparison.Ordinal));
            return diagnosticPath == null ? stages.FirstOrDefault() : null;
        }

        private static bool IsDescendant(MobaSkillFlowStructure parent, MobaSkillFlowStructure stage) =>
            stage.Path.StartsWith(parent.Path + ".", StringComparison.Ordinal);

        private string ReadStageSummary(MobaSkillFlowStructure stage)
        {
            var binding = stage.Phase is SkillTimelinePhaseDef
                ? _serialized?.FindProperty(stage.Path)?.FindPropertyRelative(nameof(SkillTimelinePhaseDef.MobaLogicTimeline)) : null;
            return DescribeStage(stage.Phase, stage.Children.Count, TimelineIsExternal(binding) ? TimelineMode(binding) : null);
        }

        internal static string DescribeStage(SkillPhaseDef phase, int childCount, string externalTimelineMode = null) => phase switch
        {
            SkillTimelinePhaseDef timeline => externalTimelineMode != null ? $"{externalTimelineMode} · 不使用内联时长和打点"
                : timeline.Timeline == null ? "内联时间轴未配置"
                : $"内联 · {timeline.Timeline.DurationMs} ms · {timeline.Timeline.Events?.Length ?? 0} 个打点",
            SkillRulePlanPhaseDef rule => $"{rule.TriggerIds?.Length ?? 0} 条 Trigger 引用 · {(rule.AbortOnFailure ? "失败时中止" : "失败时不中止")}",
            SkillChecksPhaseDef checks => checks.Checks == null ? "检查项未配置"
                : $"冷却：{(checks.Checks.CheckCooldown ? "检查" : "跳过")} · 施法状态：{(checks.Checks.CheckCastingState ? "检查" : "跳过")} · 标签条件 {(checks.Checks.RequiredTags?.Length ?? 0) + (checks.Checks.BlockedTags?.Length ?? 0)} 项",
            SkillSequencePhaseDef => $"按顺序执行 · {childCount} 个子阶段",
            SkillParallelPhaseDef => $"并行执行 · {childCount} 个分支",
            SkillRacePhaseDef => $"竞争执行 · {childCount} 个分支",
            SkillRepeatPhaseDef repeat => $"配置次数 {repeat.RepeatCount} · 间隔 {repeat.IntervalMs} ms{(childCount == 0 ? " · 缺少子阶段" : "")}",
            SkillDelayPhaseDef delay => $"等待 {delay.DelayMs} ms",
            SkillWaitUntilPhaseDef wait => $"条件：{Named(wait.Condition)}{Timeout(wait.TimeoutMs)}",
            SkillAwaitEventPhaseDef awaitEvent => $"事件：{Named(awaitEvent.EventId)}{Timeout(awaitEvent.TimeoutMs)}",
            SkillWindowPhaseDef window => $"窗口 {Named(window.WindowId)} · {window.DurationMs} ms · 开启 / Tick / 结束：{window.OpenTriggerIds?.Length ?? 0} / {window.TickTriggerIds?.Length ?? 0} / {window.CloseTriggerIds?.Length ?? 0} 条引用",
            SkillCommitPointPhaseDef commit => $"提交点：{Named(commit.CommitId)}",
            SkillEconomyPhaseDef economy => $"资源操作：{economy.Operation}",
            SkillDerivedSkillPhaseDef derived => $"技能 #{derived.SkillId} · {(derived.WaitForCompletion ? "等待派生流程结束" : "不等待派生流程结束")}",
            _ => "查看阶段参数"
        };

        private static string Named(string value) => string.IsNullOrWhiteSpace(value) ? "未设置" : value;

        private static string Timeout(int milliseconds) => milliseconds > 0 ? $" · 超时 {milliseconds} ms" : string.Empty;

        private static Color StageAccent(SkillPhaseType type) => type switch
        {
            SkillPhaseType.Sequence or SkillPhaseType.Parallel or SkillPhaseType.Race or SkillPhaseType.Repeat => new Color(.60f, .50f, .82f),
            SkillPhaseType.Timeline => new Color(.24f, .62f, .85f),
            SkillPhaseType.RulePlan or SkillPhaseType.Window => new Color(.78f, .56f, .24f),
            _ => new Color(.44f, .68f, .58f)
        };
    }
}
