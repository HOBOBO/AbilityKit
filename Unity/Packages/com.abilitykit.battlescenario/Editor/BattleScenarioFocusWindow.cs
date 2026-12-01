#if UNITY_EDITOR
#nullable enable annotations
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static AbilityKit.BattleScenario.Editor.BattleScenarioWindow;

namespace AbilityKit.BattleScenario.Editor
{
    internal interface IBattleScenarioFocusInspectorFactory
    {
        IBattleScenarioFocusInspector CreateFocusInspector();
    }

    internal interface IBattleScenarioFocusInspector : IDisposable
    {
        void Draw(BattleScenarioFocusRow row);
    }

    internal sealed class BattleScenarioFocusRow
    {
        internal BattleScenarioFocusRow(BattleBlock source, BattleBlock output, int ordinal, bool fromScene)
        {
            Source = source;
            Output = output;
            Ordinal = ordinal;
            FromScene = fromScene;
        }

        internal BattleBlock Source { get; }
        internal BattleBlock Output { get; }
        internal int Ordinal { get; }
        internal bool FromScene { get; }
        internal int? Time => BlockTime(Output);
        internal int OrderAtTime { get; set; }
        internal string Caption => DescribeBlock(Output);
        internal string SourceTitle => FocusBlockTitle(Source);
        internal string Title => FocusBlockTitle(Output);

        internal bool Matches(string filter) => string.IsNullOrWhiteSpace(filter) ||
            Caption.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
            Title.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
            SourceTitle.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal sealed class BattleScenarioFocusWindow : EditorWindow
    {
        private static readonly string[] Pages = { "环境构建", "输入命令", "验收断言" };
        [SerializeField] private BattleScenarioWindow? _owner;
        [SerializeField] private WorkspacePage _page;
        private IReadOnlyList<BattleScenarioFocusRow> _rows = Array.Empty<BattleScenarioFocusRow>();
        private BattleBlock? _selectedSource;
        private int _selectedOrdinal;
        private string _filter = string.Empty;
        private Vector2 _listScroll;
        private Vector2 _inspectorScroll;
        private IBattleScenarioFocusInspector? _inspector;
        private bool _showCompactList = true;
        private GUIStyle? _rowStyle;

        internal static void Open(BattleScenarioWindow owner, WorkspacePage page, BattleBlock? source)
        {
            var window = GetWindow<BattleScenarioFocusWindow>();
            window.titleContent = new GUIContent("战斗用例 · 重点检查");
            window.minSize = new Vector2(BattleScenarioEditorLayout.MinimumWindowWidth, 340f);
            window._owner = owner;
            window._page = page is WorkspacePage.Input or WorkspacePage.Assertions ? page : WorkspacePage.Environment;
            window._selectedSource = source;
            window._selectedOrdinal = 0;
            window._filter = string.Empty;
            window._listScroll = window._inspectorScroll = Vector2.zero;
            window.Show();
            window.Focus();
        }

        private void OnInspectorUpdate() => Repaint();

        private void OnDisable()
        {
            _inspector?.Dispose();
            _inspector = null;
        }

        private void OnGUI()
        {
            if (_owner == null)
            {
                EditorGUILayout.HelpBox("请从战斗测试用例编辑器打开「重点检查」。", MessageType.Info);
                return;
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label(_owner.FocusCaseTitle, EditorStyles.wordWrappedLabel);
                GUILayout.Label("当前草稿 · 只读", EditorStyles.miniLabel);
            }
            var width = position.width - 12f;
            var page = (WorkspacePage)BattleScenarioEditorLayout.DrawTabs((int)_page, Pages, width);
            if (page != _page)
            {
                _page = page;
                _filter = string.Empty;
                _listScroll = _inspectorScroll = Vector2.zero;
            }
            if (Event.current.type == EventType.Layout) _rows = _owner.BuildFocusRows(_page);

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label($"{_rows.Count} 条", GUILayout.Width(55f));
                _filter = GUILayout.TextField(_filter, EditorStyles.toolbarSearchField);
                if (GUILayout.Button("清空搜索", EditorStyles.toolbarButton, GUILayout.Width(68f))) _filter = string.Empty;
            }
            var filter = _filter.Trim();
            var visible = _rows.Where(row => row.Matches(filter)).ToList();
            if (visible.Count == 0)
            {
                EditorGUILayout.HelpBox(_rows.Count == 0 ? "当前阶段没有可检查的步骤。请在主编辑器添加。" : "没有匹配的步骤。", MessageType.Info);
                return;
            }

            var selected = visible.Find(row => ReferenceEquals(row.Source, _selectedSource) && row.Ordinal == _selectedOrdinal)
                ?? visible.Find(row => ReferenceEquals(row.Source, _selectedSource)) ?? visible[0];
            var listWidth = BattleScenarioEditorLayout.SideListWidth(width, .35f, 450f);
            var split = listWidth > 0f;
            using var body = split ? new EditorGUILayout.HorizontalScope(GUILayout.Width(width), GUILayout.ExpandHeight(true)) : null;
            DrawRows(visible, selected, split ? listWidth : width, split);
            if (split) GUILayout.Space(BattleScenarioEditorLayout.PaneGap);
            DrawDetail(selected, split ? width - listWidth - BattleScenarioEditorLayout.PaneGap : width);
        }

        private void DrawRows(IReadOnlyList<BattleScenarioFocusRow> rows, BattleScenarioFocusRow selected, float width, bool split)
        {
            using var list = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(width));
            if (!split)
            {
                _showCompactList = EditorGUILayout.Foldout(_showCompactList, $"匹配步骤（{rows.Count}）", true);
                if (!_showCompactList) return;
            }
            if (_page == WorkspacePage.Input)
                EditorGUILayout.LabelField("按时间浏览；同刻编号按原声明顺序。", EditorStyles.wordWrappedMiniLabel);
            using var scroll = new EditorGUILayout.ScrollViewScope(_listScroll,
                split ? GUILayout.ExpandHeight(true) : GUILayout.MaxHeight(Mathf.Clamp(position.height * .25f, 68f, 150f)));
            _listScroll = scroll.scrollPosition;
            int? lastTime = null;
            foreach (var row in rows)
            {
                if (row.Time is int time && time != lastTime)
                {
                    EditorGUILayout.LabelField($"{time} ms", EditorStyles.boldLabel);
                    lastTime = time;
                }
                var caption = row.Time.HasValue ? $"{row.OrderAtTime:00} · {row.Caption}" : row.Caption;
                _rowStyle ??= new GUIStyle(EditorStyles.miniButton) { alignment = TextAnchor.MiddleLeft, wordWrap = true, fixedHeight = 0f };
                if (!GUILayout.Toggle(ReferenceEquals(row, selected), new GUIContent(caption, row.Caption),
                        _rowStyle, GUILayout.MinHeight(29f), GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true)) || ReferenceEquals(row, selected)) continue;
                _selectedSource = row.Source;
                _selectedOrdinal = row.Ordinal;
                _inspectorScroll = Vector2.zero;
            }
        }

        private void DrawDetail(BattleScenarioFocusRow selected, float width)
        {
            using var details = new EditorGUILayout.VerticalScope(GUILayout.Width(width), GUILayout.ExpandHeight(true));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label(selected.Title, EditorStyles.wordWrappedLabel);
                if (GUILayout.Button("定位原步骤 ↗", EditorStyles.miniButton, GUILayout.Width(104f)))
                    _owner?.LocateFocusStep(_page, selected.Source);
            }
            using var scroll = new EditorGUILayout.ScrollViewScope(_inspectorScroll);
            _inspectorScroll = scroll.scrollPosition;
            using var fields = new BattleScenarioEditorLayout.FieldScope(width - 28f);
            if (_inspector == null && BattleBlockFieldRendererRegistry.Renderer is IBattleScenarioFocusInspectorFactory factory)
                _inspector = factory.CreateFocusInspector();
            if (_inspector != null) _inspector.Draw(selected);
            else
            {
                EditorGUILayout.HelpBox(selected.Caption, MessageType.None);
                EditorGUILayout.LabelField("原步骤", selected.SourceTitle);
                if (selected.FromScene) EditorGUILayout.LabelField("修改需保存引用场景。", EditorStyles.wordWrappedMiniLabel);
            }
        }
    }

    public sealed partial class BattleScenarioWindow
    {
        internal string FocusCaseTitle => string.IsNullOrWhiteSpace(_displayName) ? _caseId : _displayName;
        internal IReadOnlyList<BattleScenarioFocusRow> BuildFocusRows(WorkspacePage page) =>
            ProjectFocusRows(EnumerateWorkspaceSteps(), page, string.IsNullOrWhiteSpace(_scenarioRef) ? null : _setup);

        internal static IReadOnlyList<BattleScenarioFocusRow> ProjectFocusRows(
            IEnumerable<WorkspaceStep> steps, WorkspacePage page, List<BattleBlock>? sceneSetup = null)
        {
            var sections = page switch
            {
                WorkspacePage.Environment => new[] { BattleBlockSection.Setup, BattleBlockSection.Settings },
                WorkspacePage.Input => new[] { BattleBlockSection.Timeline },
                WorkspacePage.Assertions => new[] { BattleBlockSection.Assertion },
                _ => Array.Empty<BattleBlockSection>()
            };
            var rows = new List<BattleScenarioFocusRow>();
            foreach (var step in steps)
            {
                var ordinal = 0;
                foreach (var section in sections)
                {
                    if (!step.Has(section)) continue;
                    var outputs = step.Expanded != null ? step.Outputs(section) : new[] { step.Block };
                    foreach (var output in outputs)
                        rows.Add(new BattleScenarioFocusRow(step.Block, output, ordinal++, ReferenceEquals(sceneSetup, step.Source)));
                }
            }
            if (page != WorkspacePage.Input) return rows;
            rows = rows.OrderBy(row => row.Time ?? int.MaxValue).ToList();
            int? previous = null;
            var order = 0;
            foreach (var row in rows)
            {
                if (row.Time != previous) order = 0;
                row.OrderAtTime = ++order;
                previous = row.Time;
            }
            return rows;
        }

        internal static string FocusBlockTitle(BattleBlock block) => BlockLabel(block);

        internal void LocateFocusStep(WorkspacePage page, BattleBlock source)
        {
            if (!TryLocateWorkspaceStep(page, source)) return;
            Focus();
            Repaint();
        }
    }
}
#endif
