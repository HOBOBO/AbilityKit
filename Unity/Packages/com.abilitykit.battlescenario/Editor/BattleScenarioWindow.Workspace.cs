#if UNITY_EDITOR
#nullable enable annotations
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.BattleScenario.Editor
{
    internal static class BattleScenarioEditorLayout
    {
        internal const float MinimumWindowWidth = 340f;
        internal const float MinimumDetailWidth = 538f;
        internal const float PaneGap = 8f;
        internal const float LibraryWidth = 244f;

        internal static bool UseSideLibrary(float width) => width >= LibraryWidth + 16f + MinimumDetailWidth + PaneGap + 220f;

        internal static float SideListWidth(float width, float fraction, float maximum) =>
            width < MinimumDetailWidth + PaneGap + 220f ? 0f :
            Mathf.Clamp(width * fraction, 220f, Mathf.Min(maximum, width - PaneGap - MinimumDetailWidth));

        internal static bool StackPicker(float width) => width < 510f;
        internal static int TabsPerRow(float width, int count)
        {
            var capacity = Mathf.Clamp(Mathf.FloorToInt(width / 94f), 1, count);
            var rows = (count + capacity - 1) / capacity;
            return (count + rows - 1) / rows;
        }

        internal static int DrawTabs(int selected, IReadOnlyList<string> labels, float width)
        {
            var columns = TabsPerRow(width, labels.Count);
            for (var start = 0; start < labels.Count; start += columns)
            {
                var end = Mathf.Min(start + columns, labels.Count);
                using var row = new EditorGUILayout.HorizontalScope();
                for (var index = start; index < end; index++)
                {
                    if (GUILayout.Toggle(index == selected, labels[index], EditorStyles.miniButton,
                            GUILayout.MinWidth(84f), GUILayout.ExpandWidth(true), GUILayout.Height(27f)))
                        selected = index;
                }
            }
            return selected;
        }

        internal sealed class FieldScope : IDisposable
        {
            private readonly float _labelWidth = EditorGUIUtility.labelWidth;
            private readonly bool _wideMode = EditorGUIUtility.wideMode;
            private readonly float _previousWidth = ContentWidth;

            internal static float ContentWidth { get; private set; } = float.PositiveInfinity;

            internal FieldScope(float width)
            {
                ContentWidth = width;
                EditorGUIUtility.labelWidth = Mathf.Clamp(width * .40f, 106f, 184f);
                EditorGUIUtility.wideMode = width >= 440f;
            }

            public void Dispose()
            {
                ContentWidth = _previousWidth;
                EditorGUIUtility.labelWidth = _labelWidth;
                EditorGUIUtility.wideMode = _wideMode;
            }
        }
    }

    public sealed partial class BattleScenarioWindow
    {
        internal enum WorkspacePage { Environment, Input, Assertions, All, Report }
        internal enum WorkspaceReportKind { None, DraftValidation, SavedAssertions, Batch }
        internal enum WorkspaceReportOutcome { None, Passed, InvalidConfiguration, AssertionsFailed, ExecutionError, Completed }

        internal sealed class WorkspaceStep
        {
            internal WorkspaceStep(List<BattleBlock> source, BattleBlock block)
            {
                Source = source;
                Block = block;
                if (!BattleBlockPalette.IsAuthorFacing(block)) return;
                try { Expanded = BattleScenarioAuthoringExpander.Expand(new[] { block }); }
                catch (Exception error) { ExpansionError = error.Message; }
            }

            internal List<BattleBlock> Source { get; }
            internal BattleBlock Block { get; }
            internal BattleScenarioSections? Expanded { get; }
            internal string? ExpansionError { get; }

            internal IReadOnlyList<BattleBlock> Outputs(BattleBlockSection section) => Expanded == null
                ? Array.Empty<BattleBlock>()
                : section switch
                {
                    BattleBlockSection.Setup => Expanded.Setup,
                    BattleBlockSection.Settings => Expanded.Settings,
                    BattleBlockSection.Timeline => Expanded.Timeline,
                    BattleBlockSection.Assertion => Expanded.Assertions,
                    _ => Array.Empty<BattleBlock>()
                };

            internal bool Has(BattleBlockSection section) => BattleBlockPalette.IsAuthorFacing(Block)
                ? Outputs(section).Count > 0 : Block.Section == section;

            internal int? InputTime => BlockTime(Block) ?? Outputs(BattleBlockSection.Timeline)
                .Select(BlockTime).Where(time => time.HasValue).DefaultIfEmpty().Min();
        }

        internal sealed class WorkspaceBrowseState
        {
            internal BattleBlock? Selected;
            internal string Filter = string.Empty;
            internal Vector2 ListScroll;
            internal Vector2 DetailsScroll;
            internal bool ShowCompactSteps = true;
            internal bool ShowExpansion;
            internal bool RevealSelection;
            internal int? HighlightedAssertion;
        }

        private static readonly string[] ResultTabs = { "报告", "溯源树" };
        private readonly List<WorkspaceStep> _workspaceSteps = new List<WorkspaceStep>();
        private readonly List<BattleBlock> _workspaceExpandedSetup = new List<BattleBlock>();
        private readonly Dictionary<WorkspacePage, WorkspaceBrowseState> _workspaceBrowse = new Dictionary<WorkspacePage, WorkspaceBrowseState>();
        private WorkspacePage _workspacePage;
        private WorkspacePage _pageBeforeReport;
        private bool _showCaseLibrary = true;
        private bool _showCaseSettings;
        private bool _showResultTrace;
        private bool _showWorkspaceMessage;
        private string _workspaceReport = string.Empty;
        private string _reportOperation = string.Empty;
        private WorkspaceReportKind _reportKind;
        private WorkspaceReportOutcome _reportOutcome;
        private IReadOnlyList<string> _reportIssues = Array.Empty<string>();
        private IReadOnlyList<(BattleScenarioAssertionFailure Failure, BattleScenarioFocusRow? Row)> _reportFailures =
            Array.Empty<(BattleScenarioAssertionFailure, BattleScenarioFocusRow?)>();
        private bool _showRawAssertionReport;
        private string _reportCaseTitle = string.Empty;
        private EditorSnapshot? _reportDraft;
        private GUIStyle? _stepStyle;
        private GUIStyle? _selectedStepStyle;

        internal WorkspaceBrowseState GetWorkspaceBrowseState(WorkspacePage page)
        {
            if (!_workspaceBrowse.TryGetValue(page, out var state))
                _workspaceBrowse.Add(page, state = new WorkspaceBrowseState());
            return state;
        }

        private void ResetWorkspaceBrowse()
        {
            _workspaceBrowse.Clear();
            _showCaseSettings = false;
            ReleaseSpatialAuthoring();
        }

        private void DrawWorkspace()
        {
            if (Event.current.type == EventType.Layout) RefreshWorkspaceSteps();

            DrawWorkspaceHeading();
            var sideLibrary = BattleScenarioEditorLayout.UseSideLibrary(position.width);
            if (!sideLibrary && _showCompactLibrary)
                DrawCaseLibrary(Mathf.Clamp(position.height * 0.20f, 70f, 140f));
            using var body = new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true));
            if (_showCaseLibrary && sideLibrary)
            {
                using var left = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(BattleScenarioEditorLayout.LibraryWidth), GUILayout.ExpandHeight(true));
                DrawCaseLibrary(position.height - 165f);
            }
            var available = position.width - (_showCaseLibrary && sideLibrary ? BattleScenarioEditorLayout.LibraryWidth + 16f : 12f);
            using var main = new EditorGUILayout.VerticalScope(GUILayout.Width(available), GUILayout.ExpandHeight(true));
            DrawWorkspaceTabs(available);
            if (_workspacePage == WorkspacePage.Report) DrawResult(available);
            else if (!DrawSpatialAuthoring(available)) DrawWorkspaceSteps(available);
        }

        private IEnumerable<WorkspaceStep> EnumerateWorkspaceSteps()
        {
            foreach (var list in new[] { _settings, _setup, _authoring, _timeline, _assertions })
                foreach (var block in list)
                    yield return new WorkspaceStep(list, block);
        }

        private void RefreshWorkspaceSteps()
        {
            _workspaceSteps.Clear();
            _workspaceExpandedSetup.Clear();
            foreach (var step in EnumerateWorkspaceSteps())
            {
                _workspaceSteps.Add(step);
                if (step.Source == _authoring) _workspaceExpandedSetup.AddRange(step.Outputs(BattleBlockSection.Setup));
            }
        }

        private bool _showCompactLibrary;

        private void DrawWorkspaceHeading()
        {
            using var heading = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            var title = string.IsNullOrWhiteSpace(FocusCaseTitle) ? "战斗测试用例" : FocusCaseTitle;
            GUILayout.Label(new GUIContent(title + (_displayDraftDirty ? " *" : string.Empty), _casePath), EditorStyles.wordWrappedLabel);
            using var actions = new EditorGUILayout.HorizontalScope();
            if (BattleScenarioEditorLayout.UseSideLibrary(position.width))
                _showCaseLibrary = GUILayout.Toggle(_showCaseLibrary, "用例库", EditorStyles.miniButton, GUILayout.Width(58f));
            else
                _showCompactLibrary = GUILayout.Toggle(_showCompactLibrary, "用例库", EditorStyles.miniButton, GUILayout.Width(58f));
            if (GUILayout.Button(new GUIContent("重点检查 ↗", "单独查看环境、输入命令和验收条件，可定位回原步骤。"),
                    EditorStyles.miniButton, GUILayout.Width(90f)))
            {
                var page = _workspacePage == WorkspacePage.Report ? _pageBeforeReport : _workspacePage;
                BattleScenarioFocusWindow.Open(this, page, GetWorkspaceBrowseState(page).Selected);
            }
            if (!string.IsNullOrWhiteSpace(_result) && _workspacePage != WorkspacePage.Report)
            {
                var headline = _result.Split(new[] { '\n' }, 2)[0];
                var label = headline.Length > 20 ? headline.Substring(0, 19) + "…" : headline;
                if (GUILayout.Button(new GUIContent(position.width < 460f ? "最近消息" : label, _result), EditorStyles.miniButton, GUILayout.MaxWidth(168f)))
                {
                    if (_result == _reportOperation) OpenWorkspaceReport();
                    else OpenWorkspaceMessage();
                }
            }
        }

        private void DrawWorkspaceTabs(float width)
        {
            var tabs = new[]
            {
                $"环境构建 {_workspaceSteps.Count(step => InPage(step, WorkspacePage.Environment))}",
                $"输入流程 {_workspaceSteps.Count(step => InPage(step, WorkspacePage.Input))}",
                $"验收断言 {_workspaceSteps.Count(step => InPage(step, WorkspacePage.Assertions))}",
                "全部步骤", "运行结果"
            };
            var page = (WorkspacePage)BattleScenarioEditorLayout.DrawTabs((int)_workspacePage, tabs, width);
            if (page == _workspacePage) return;
            _spatialWorkspace?.CancelGestures();
            GUI.FocusControl(null);
            if (page == WorkspacePage.Report) OpenWorkspaceReport();
            else _workspacePage = page;
            Repaint();
            GUIUtility.ExitGUI();
        }

        private static bool InPage(WorkspaceStep step, WorkspacePage page) => page switch
        {
            WorkspacePage.Environment => step.Has(BattleBlockSection.Setup) || step.Has(BattleBlockSection.Settings),
            WorkspacePage.Input => step.Has(BattleBlockSection.Timeline),
            WorkspacePage.Assertions => step.Has(BattleBlockSection.Assertion),
            WorkspacePage.All => true,
            _ => false
        };

        private void DrawWorkspaceSteps(float width)
        {
            var rows = ProjectWorkspaceSteps(_workspaceSteps, _workspacePage);
            var state = GetWorkspaceBrowseState(_workspacePage);
            if (!rows.Any(step => ReferenceEquals(step.Block, state.Selected)))
            {
                state.Selected = string.IsNullOrWhiteSpace(state.Filter) ? rows.FirstOrDefault()?.Block : null;
                state.DetailsScroll = Vector2.zero;
                state.RevealSelection = false;
                state.HighlightedAssertion = null;
            }
            var matches = rows.Select((step, index) => (Step: step, Number: index + 1))
                .Where(row => MatchesWorkspaceStep(row.Step, _workspacePage, state.Filter)).ToList();
            var listWidth = BattleScenarioEditorLayout.SideListWidth(width, .30f, 350f);
            var split = listWidth > 0f;
            using var layout = split
                ? new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true), GUILayout.Width(width)) : null;
            DrawWorkspaceList(matches, rows.Count, state, split ? listWidth : width, split);
            if (split) GUILayout.Space(BattleScenarioEditorLayout.PaneGap);
            var detailWidth = split ? width - listWidth - BattleScenarioEditorLayout.PaneGap : width;
            var selected = rows.Find(step => ReferenceEquals(step.Block, state.Selected));
            var hidden = selected != null && !matches.Any(row => ReferenceEquals(row.Step, selected));
            DrawWorkspaceDetails(selected, hidden, state, detailWidth);
        }

        internal static List<WorkspaceStep> ProjectWorkspaceSteps(IEnumerable<WorkspaceStep> steps, WorkspacePage page)
        {
            var rows = steps.Where(step => InPage(step, page));
            if (page == WorkspacePage.Input) rows = rows.OrderBy(step => step.InputTime ?? int.MaxValue);
            return rows.ToList();
        }

        internal static bool MatchesWorkspaceStep(WorkspaceStep step, WorkspacePage page, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter)) return true;
            filter = filter.Trim();
            bool Contains(string? value) => value != null && value.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
            bool MatchesBlock(BattleBlock block) => Contains(BlockLabel(block)) || Contains(block.Description) || Contains(DescribeBlock(block));
            return MatchesBlock(step.Block) || Contains(StageCaption(step, page)) ||
                WorkspaceOutputs(step, page).Any(MatchesBlock);
        }

        private void DrawWorkspaceList(List<(WorkspaceStep Step, int Number)> matches, int total,
            WorkspaceBrowseState state, float width, bool split)
        {
            using var list = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(width));
            using (new EditorGUILayout.HorizontalScope())
            {
                var title = _workspacePage == WorkspacePage.Input ? "按时间浏览" : "用例步骤";
                var count = string.IsNullOrWhiteSpace(state.Filter) ? $"{total}" : $"{matches.Count}/{total}";
                if (split) GUILayout.Label($"{title}（{count}）", EditorStyles.boldLabel);
                else state.ShowCompactSteps = EditorGUILayout.Foldout(state.ShowCompactSteps, $"{title}（{count}）", true);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("＋ 添加", EditorStyles.miniButton, GUILayout.Width(64f))) ShowWorkspaceAddMenu();
            }
            if (!split && !state.ShowCompactSteps) return;
            if (total > 0 || state.Filter.Length > 0) DrawWorkspaceSearch(state);
            if (_workspacePage == WorkspacePage.Input)
                EditorGUILayout.LabelField("同时间按原有声明顺序；只排序显示。", EditorStyles.wordWrappedMiniLabel);
            if (matches.Count == 0)
            {
                EditorGUILayout.HelpBox(!string.IsNullOrWhiteSpace(state.Filter) ? "没有匹配的步骤。可修改或清空搜索。" :
                    _workspacePage == WorkspacePage.All ? "从「添加」开始编写用例。" :
                    "此阶段暂无步骤。可添加步骤，或从「全部步骤」查看组合配置。", MessageType.Info);
                return;
            }
            using var scroll = new EditorGUILayout.ScrollViewScope(state.ListScroll,
                split ? GUILayout.ExpandHeight(true) : GUILayout.MaxHeight(Mathf.Clamp(position.height * 0.20f, 60f, 138f)));
            state.ListScroll = scroll.scrollPosition;
            foreach (var row in matches)
            {
                var step = row.Step;
                var title = $"{row.Number:00}   {BlockLabel(step.Block)}";
                var caption = StageCaption(step, _workspacePage);
                var active = ReferenceEquals(state.Selected, step.Block);
                _stepStyle ??= StepStyle(EditorStyles.miniButton);
                _selectedStepStyle ??= StepStyle(EditorStyles.toolbarButton);
                var previous = GUI.backgroundColor;
                if (active) GUI.backgroundColor = new Color(0.57f, 0.84f, 1f);
                var clicked = GUILayout.Button(new GUIContent($"{title}\n{caption}", $"{title}\n{caption}"),
                    active ? _selectedStepStyle : _stepStyle, GUILayout.MinHeight(42f), GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
                if (active && state.RevealSelection && Event.current.type == EventType.Repaint)
                {
                    GUI.ScrollTo(GUILayoutUtility.GetLastRect());
                    state.RevealSelection = false;
                    Repaint();
                }
                GUI.backgroundColor = previous;
                if (!clicked) continue;
                if (!active)
                {
                    state.Selected = step.Block;
                    state.DetailsScroll = Vector2.zero;
                    state.HighlightedAssertion = null;
                }
                GUI.FocusControl(null);
            }
        }

        private void DrawWorkspaceSearch(WorkspaceBrowseState state)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            GUILayout.Label(new GUIContent("搜索", "匹配步骤名称、说明、摘要和本页展开项。"), GUILayout.Width(30f));
            var filter = GUILayout.TextField(state.Filter, EditorStyles.toolbarSearchField, GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
            using (new EditorGUI.DisabledScope(state.Filter.Length == 0))
                if (GUILayout.Button("清空", EditorStyles.miniButton, GUILayout.Width(44f)))
                {
                    filter = string.Empty;
                    GUI.FocusControl(null);
                }
            if (filter == state.Filter) return;
            state.Filter = filter;
            state.ListScroll = Vector2.zero;
            state.RevealSelection = false;
            Repaint();
            GUIUtility.ExitGUI();
        }

        private static GUIStyle StepStyle(GUIStyle source) => new GUIStyle(source)
        {
            fontSize = 12, alignment = TextAnchor.UpperLeft, clipping = TextClipping.Clip, wordWrap = true, fixedHeight = 0f,
            padding = new RectOffset(8, 8, 5, 5)
        };

        private void DrawWorkspaceDetails(WorkspaceStep? step, bool hidden, WorkspaceBrowseState state, float width)
        {
            using var details = new EditorGUILayout.VerticalScope(GUILayout.Width(width), GUILayout.ExpandHeight(true));
            using var scroll = new EditorGUILayout.ScrollViewScope(hidden ? Vector2.zero : state.DetailsScroll);
            if (!hidden) state.DetailsScroll = scroll.scrollPosition;
            using var fields = new BattleScenarioEditorLayout.FieldScope(width - 28f);
            if (_workspacePage == WorkspacePage.Environment)
            {
                using var settings = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                _showCaseSettings = EditorGUILayout.Foldout(_showCaseSettings, "用例信息与场景配置", true);
                if (_showCaseSettings) DrawSettings();
            }
            if (hidden && step != null)
            {
                EditorGUILayout.HelpBox($"当前选中的「{BlockLabel(step.Block)}」被搜索筛选隐藏。请选择匹配项，或清空搜索。", MessageType.Info);
                return;
            }
            if (step == null || !step.Source.Contains(step.Block))
            {
                EditorGUILayout.HelpBox("选择或添加一个步骤查看详情。", MessageType.None);
                return;
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label(BlockLabel(step.Block), EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField(StageCaption(step, _workspacePage), EditorStyles.wordWrappedLabel);
                if (step.Source == _setup && !string.IsNullOrWhiteSpace(_scenarioRef))
                    EditorGUILayout.HelpBox("此条属于引用场景；修改后需显式「保存场景」。", MessageType.Info);
                if (step.ExpansionError != null)
                    EditorGUILayout.HelpBox("组合步骤暂不能展开：" + step.ExpansionError, MessageType.Warning);
                if (!string.IsNullOrWhiteSpace(step.Block.Description))
                    EditorGUILayout.LabelField(step.Block.Description, EditorStyles.wordWrappedMiniLabel);
                DrawStepActions(step, state);
            }
            if (!step.Source.Contains(step.Block)) return;
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("参数编辑", EditorStyles.boldLabel);
            EditorGUILayout.Space(4f);
            var fieldBlock = step.Block is BattleCompositeBlock composite && composite.Children.Count == 1
                ? composite.Children[0] : step.Block;
            var section = _workspacePage switch
            {
                WorkspacePage.Environment => (BattleBlockSection?)BattleBlockSection.Setup,
                WorkspacePage.Input => BattleBlockSection.Timeline,
                WorkspacePage.Assertions => BattleBlockSection.Assertion,
                _ => null
            };
            DrawBlockFields(fieldBlock, new BattleBlockFieldContext(_authoring, _setup, section, _workspaceExpandedSetup));
            if (step.Expanded != null)
            {
                EditorGUILayout.Space(8f);
                state.ShowExpansion = EditorGUILayout.Foldout(state.ShowExpansion, "展开预览（只读）", true);
                if (state.ShowExpansion) DrawWorkspaceExpansion(step, _displayReportStale ? null : state.HighlightedAssertion);
            }
        }

        private void DrawStepActions(WorkspaceStep step, WorkspaceBrowseState state)
        {
            using var actions = new EditorGUILayout.HorizontalScope();
            var index = step.Source.IndexOf(step.Block);
            using (new EditorGUI.DisabledScope(index <= 0))
                if (GUILayout.Button(new GUIContent("上移", "移动原始声明；不会修改时间戳。"), EditorStyles.miniButton))
                { PushUndo(); MoveBlock(step.Source, index, index - 1); return; }
            using (new EditorGUI.DisabledScope(index >= step.Source.Count - 1))
                if (GUILayout.Button(new GUIContent("下移", "移动原始声明；不会修改时间戳。"), EditorStyles.miniButton))
                { PushUndo(); MoveBlock(step.Source, index, index + 1); return; }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("删除步骤", EditorStyles.miniButton))
            {
                PushUndo();
                step.Source.RemoveAt(index);
                state.Selected = null;
            }
        }

        private void DrawWorkspaceExpansion(WorkspaceStep step, int? highlightedAssertion)
        {
            EditorGUILayout.LabelField("这些条目来自同一个组合步骤；请在上方编辑原始参数。", EditorStyles.wordWrappedMiniLabel);
            var index = 0;
            foreach (var output in WorkspaceOutputs(step, _workspacePage))
            {
                if (_workspacePage == WorkspacePage.Assertions && index == highlightedAssertion)
                    EditorGUILayout.HelpBox($"报告定位 · {DescribeBlock(output)}", MessageType.Warning);
                else
                    EditorGUILayout.LabelField($"• {DescribeBlock(output)}", EditorStyles.wordWrappedMiniLabel);
                index++;
            }
        }

        private void ShowWorkspaceAddMenu()
        {
            var authoring = UsesAuthoring(_authoring.Count, _settings.Count + _timeline.Count + _assertions.Count +
                (string.IsNullOrEmpty(_scenarioRef) ? _setup.Count : 0), _developerMode);
            var hasScene = !string.IsNullOrWhiteSpace(_scenarioRef);
            var menu = new GenericMenu();
            var added = false;
            foreach (var group in BattleBlockPalette.Groups)
                foreach (var template in group.Value)
                {
                    var isComposite = BattleBlockPalette.IsAuthorFacing(template);
                    if (!authoring && isComposite) continue;
                    var step = new WorkspaceStep(_authoring, template);
                    if (!InPage(step, _workspacePage)) continue;
                    var emitsSetup = step.Has(BattleBlockSection.Setup);
                    var item = template;
                    if (hasScene && isComposite && emitsSetup)
                    {
                        menu.AddDisabledItem(new GUIContent($"{group.Key}/{BlockLabel(item)}（需要内置环境）"));
                        added = true;
                        continue;
                    }
                    var writeToAuthoring = authoring && !(hasScene && emitsSetup);
                    menu.AddItem(new GUIContent($"{group.Key}/{BlockLabel(item)}"), false, () => AddWorkspaceStep(item, writeToAuthoring));
                    added = true;
                }
            if (!added) menu.AddDisabledItem(new GUIContent("此阶段没有可用模板；可切换到全部步骤查看"));
            menu.ShowAsContext();
        }

        internal static bool UsesAuthoring(int authoringCount, int atomicCount, bool developerMode) =>
            authoringCount > 0 || atomicCount == 0 && !developerMode;

        private void AddWorkspaceStep(BattleBlock template, bool authoring)
        {
            PushUndo();
            var block = CloneWorkspaceTemplate(template, authoring);
            var source = authoring ? _authoring : ListFor(block);
            source.Add(block);
            RevealWorkspaceStep(_workspacePage, new WorkspaceStep(source, block));
            Repaint();
        }

        internal bool TryLocateWorkspaceStep(WorkspacePage page, BattleBlock source)
        {
            var step = EnumerateWorkspaceSteps().FirstOrDefault(row => ReferenceEquals(row.Block, source) && InPage(row, page));
            if (step == null) return false;
            RevealWorkspaceStep(page, step);
            return true;
        }

        private void RevealWorkspaceStep(WorkspacePage page, WorkspaceStep step)
        {
            _workspacePage = page;
            if (page is WorkspacePage.Environment or WorkspacePage.Input)
                (_spatialWorkspace ??= new SpatialWorkspace()).ShowSteps();
            var state = GetWorkspaceBrowseState(page);
            if (!MatchesWorkspaceStep(step, page, state.Filter)) state.Filter = string.Empty;
            state.Selected = step.Block;
            state.DetailsScroll = Vector2.zero;
            state.ShowCompactSteps = true;
            state.RevealSelection = true;
            state.HighlightedAssertion = null;
        }

        internal static IReadOnlyList<(BattleScenarioAssertionFailure Failure, BattleScenarioFocusRow? Row)> ResolveAssertionFailures(
            IReadOnlyList<BattleScenarioAssertionFailure> failures, IReadOnlyList<BattleScenarioFocusRow> rows,
            Func<BattleBlock, string?>? groupFor)
        {
            var groups = new Dictionary<string, List<BattleScenarioFocusRow>>(StringComparer.Ordinal);
            if (groupFor != null)
                foreach (var row in rows)
                {
                    var group = groupFor(row.Output);
                    if (string.IsNullOrEmpty(group)) continue;
                    if (!groups.TryGetValue(group, out var groupRows)) groups.Add(group, groupRows = new List<BattleScenarioFocusRow>());
                    groupRows.Add(row);
                }

            return failures.Select(failure => (failure,
                groups.TryGetValue(failure.Group, out var matching) && failure.Index >= 0 && failure.Index < matching.Count
                    ? matching[failure.Index] : null)).ToArray();
        }

        internal bool TryLocateReportAssertion(BattleScenarioFocusRow row)
        {
            if (_reportDraft == null) return false;
            try { if (!SameDraft(CaptureEditorSnapshot(), _reportDraft)) return false; }
            catch { return false; }
            if (!TryLocateWorkspaceStep(WorkspacePage.Assertions, row.Source)) return false;
            var state = GetWorkspaceBrowseState(WorkspacePage.Assertions);
            if (!ReferenceEquals(row.Source, row.Output))
            {
                state.ShowExpansion = true;
                state.HighlightedAssertion = row.Ordinal;
            }
            return true;
        }

        internal static BattleBlock CloneWorkspaceTemplate(BattleBlock template, bool authoring)
        {
            var block = BattleScenarioCodec.CloneBlock(template);
            if (!authoring || BattleScenarioAuthoringExpander.IsAuthoringRoot(block)) return block;
            return new BattleCompositeBlock { DisplayName = block.DisplayName, Description = block.Description, Children = new[] { block } };
        }

        private static IEnumerable<BattleBlock> WorkspaceOutputs(WorkspaceStep step, WorkspacePage page) => page switch
        {
            WorkspacePage.Environment => step.Outputs(BattleBlockSection.Setup).Concat(step.Outputs(BattleBlockSection.Settings)),
            WorkspacePage.Input => step.Outputs(BattleBlockSection.Timeline),
            WorkspacePage.Assertions => step.Outputs(BattleBlockSection.Assertion),
            WorkspacePage.All => step.Outputs(BattleBlockSection.Setup).Concat(step.Outputs(BattleBlockSection.Timeline))
                .Concat(step.Outputs(BattleBlockSection.Assertion)).Concat(step.Outputs(BattleBlockSection.Settings)),
            _ => Array.Empty<BattleBlock>()
        };

        private static string StageCaption(WorkspaceStep step, WorkspacePage page)
        {
            if (step.ExpansionError != null) return "组合步骤 · 展开失败";
            if (step.Expanded == null) return DescribeBlock(step.Block);
            var visibleOutputs = WorkspaceOutputs(step, page);
            if (page == WorkspacePage.Input) visibleOutputs = visibleOutputs.OrderBy(output => BlockTime(output) ?? int.MaxValue);
            var important = visibleOutputs.Take(2).ToList();
            if (important.Count == 1) return DescribeBlock(important[0]);
            if (important.Count > 1 && page != WorkspacePage.All)
            {
                var extra = page switch
                {
                    WorkspacePage.Environment => step.Expanded.Setup.Count + step.Expanded.Settings.Count,
                    WorkspacePage.Input => step.Expanded.Timeline.Count,
                    _ => step.Expanded.Assertions.Count
                };
                return $"{DescribeBlock(important[0])} · 共 {extra} 条";
            }
            var status = $"组合 · 环境 {step.Expanded.Setup.Count} / 输入 {step.Expanded.Timeline.Count} / 断言 {step.Expanded.Assertions.Count}";
            return status;
        }

        internal static int? BlockTime(BattleBlock block) => block switch
        {
            CastSkillBlock cast => cast.AtMs,
            TimelineStepBlock input => input.AtMs,
            CommandBlock command => command.AtMs,
            WaitBlock wait => wait.AtMs,
            MoveToBlock move => move.AtMs,
            _ => null
        };

        internal static string DescribeBlock(BattleBlock block)
        {
            if (BattleBlockFieldRendererRegistry.Renderer is IBattleBlockCardSummary summary &&
                summary.TryDescribe(block, out var caption)) return caption;
            return block switch
            {
                SetEnvironmentBlock environment => $"环境配置：{environment.ProfileId}",
                SpawnActorBlock actor => $"角色：{actor.Alias} · 阵营 {actor.TeamId} · 角色配置 {actor.HeroId}",
                PlaceObstacleBlock => "碰撞障碍",
                CastSkillBlock cast => $"{cast.AtMs} ms · {cast.CasterAlias} → {cast.TargetAlias} · 槽位 {cast.Slot}",
                TimelineStepBlock input => $"{input.AtMs} ms · {LocalAction(input.Action)} · {input.ActorAlias ?? "—"} → {input.TargetAlias ?? "—"}" +
                                           (input.Slot == 0 ? string.Empty : $" · 槽位 {input.Slot}"),
                CommandBlock command => $"{command.AtMs} ms · {LocalAction(command.Name)} · {command.ActorAlias ?? "—"}",
                WaitBlock wait => $"{wait.AtMs} ms · 等待 {wait.DurationMs} ms",
                MoveToBlock move => $"{move.AtMs} ms · 移动 {move.ActorAlias}",
                ExecutionSettingsBlock execution => $"{execution.TickRate} Hz · 上限 {execution.MaxDurationMs} ms · 收尾 {execution.SettleDurationMs} ms",
                _ => BlockLabel(block)
            };
        }

        internal static string LocalAction(string action) => action switch
        {
            "cast_skill" => "施放技能", "wait" => "等待", "move_to" => "移动到", "move_direction" => "方向移动",
            "cancel" => "取消", "press" => "按下", "release" => "释放", "hold" => "按住", "set_attr" => "预置属性",
            _ => action
        };

        private void OpenWorkspaceReport()
        {
            if (_workspacePage != WorkspacePage.Report) _pageBeforeReport = _workspacePage;
            _workspacePage = WorkspacePage.Report;
            _showWorkspaceMessage = false;
            _showResultTrace = false;
            _resultScroll = _traceScroll = Vector2.zero;
        }

        private void OpenWorkspaceMessage()
        {
            OpenWorkspaceReport();
            _showWorkspaceMessage = true;
        }

        private void PublishWorkspaceReport(string report, WorkspaceReportKind kind, WorkspaceReportOutcome outcome,
            bool open, IReadOnlyList<string>? issues = null, IReadOnlyList<BattleScenarioAssertionFailure>? failures = null)
        {
            _workspaceReport = report;
            _reportOperation = _result;
            _reportKind = kind;
            _reportOutcome = outcome;
            _reportIssues = issues ?? Array.Empty<string>();
            _showRawAssertionReport = false;
            if (_workspaceBrowse.TryGetValue(WorkspacePage.Assertions, out var assertionBrowse))
                assertionBrowse.HighlightedAssertion = null;
            _reportFailures = failures is { Count: > 0 }
                ? ResolveAssertionFailures(failures, BuildFocusRows(WorkspacePage.Assertions), BattleScenarioEditorIntegration.AssertionReportGroup)
                : Array.Empty<(BattleScenarioAssertionFailure, BattleScenarioFocusRow?)>();
            _reportCaseTitle = kind == WorkspaceReportKind.Batch ? string.Empty : FocusCaseTitle;
            _reportDraft = null;
            if (kind != WorkspaceReportKind.Batch)
            {
                try { _reportDraft = CaptureEditorSnapshot(); }
                catch { _reportDraft = null; }
            }
            _nextDraftStateRefresh = 0;
            _displayReportStale = false;
            if (open || _workspacePage == WorkspacePage.Report) OpenWorkspaceReport();
        }

        private void ClearWorkspaceReport()
        {
            _workspaceReport = string.Empty;
            _reportOperation = string.Empty;
            _reportKind = WorkspaceReportKind.None;
            _reportOutcome = WorkspaceReportOutcome.None;
            _reportIssues = Array.Empty<string>();
            _reportFailures = Array.Empty<(BattleScenarioAssertionFailure, BattleScenarioFocusRow?)>();
            _reportCaseTitle = string.Empty;
            _traceNodes = null;
            _traceFoldouts.Clear();
            _reportDraft = null;
            _displayReportStale = false;
            if (_workspacePage == WorkspacePage.Report) _workspacePage = _pageBeforeReport;
        }
    }
}
#endif
