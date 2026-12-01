using System;
using UnityEditor;
using UnityEngine;
using Filter = AbilityKit.Game.Editor.BattleOfflineInvestigation.Filter;
using Tone = AbilityKit.Game.Editor.BattleAnalysisVisuals.Tone;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 宽窗并排浏览线索与证据，窄窗原位切换。两种布局共用筛选、分页和选中项。
    /// </summary>
    internal sealed class BattleOfflineInvestigationPage
    {
        private static readonly string[] Filters = { "重点", "异常与中断", "命中与效果", "施放与输入", "全部" };
        private readonly BattleOfflineInvestigationBrowseState _state = new BattleOfflineInvestigationBrowseState();
        private readonly GUIContent[] _filterLabels = new GUIContent[Filters.Length];
        private GUIStyle _titleStyle;
        private GUIStyle _rowTitle;
        private bool _detailOpen;
        private BattleOfflineInvestigation.Clue _expandedEvidence;
        private bool _revealSelected;
        private Vector2 _listScroll;
        private Vector2 _detailScroll;

        internal void Reset(BattleOfflineInvestigation model)
        {
            _state.Reset(model);
            _detailOpen = _revealSelected = false;
            _expandedEvidence = null;
            _listScroll = _detailScroll = Vector2.zero;
            UpdateFilterLabels();
        }

        internal void Draw(float width, string title, string status,
            Action openDetails, Action<long, long, int> openTrace, Action<BattleOfflineInvestigation.Clue> openEvent, Action repaint)
        {
            if (_state.Model == null) return;
            var wide = width >= 780f;
            var showList = wide || !_detailOpen || _state.Selected == null;
            DrawHeader(title, status, openDetails);
            if (showList) DrawFilters(openTrace);

            if (wide)
            {
                using var columns = new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true));
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(Mathf.Clamp(width * 0.46f, 340f, 600f)))) DrawList(repaint);
                DrawDetail(openTrace, openEvent, narrow: false);
            }
            else if (showList) DrawList(repaint);
            else DrawDetail(openTrace, openEvent, narrow: true);
        }

        private void DrawHeader(string title, string status, Action openDetails)
        {
            _titleStyle ??= new GUIStyle(EditorStyles.boldLabel) { wordWrap = true };
            using var header = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            BattleAnalysisVisuals.DrawHeading(title);
            var model = _state.Model;
            using (new EditorGUILayout.HorizontalScope())
            {
                BattleAnalysisVisuals.DrawTag(BattleAnalysisVisuals.Verdict(status), BattleAnalysisVisuals.StatusTone(status), "场景验收结果，不是 Trace 诊断判定");
                if (model.EvictedEvents > 0 || model.RejectedEvents > 0)
                    BattleAnalysisVisuals.DrawTag("证据不完整", Tone.Attention,
                        $"{model.EvictedEvents} 条事件已淘汰，{model.RejectedEvents} 条未入库。");
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("证据工作区", EditorStyles.miniButton, GUILayout.Width(82))) openDetails();
            }
        }

        private void DrawFilters(Action<long, long, int> openTrace)
        {
            using var filters = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            var model = _state.Model;
            int root;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("范围", EditorStyles.miniBoldLabel, GUILayout.Width(32));
                root = EditorGUILayout.Popup(_state.RootIndex, model.RootChoices, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
                using (new EditorGUI.DisabledScope(root == 0))
                    if (GUILayout.Button("查看链", EditorStyles.miniButton, GUILayout.Width(60)) && root > 0)
                    {
                        var selectedRoot = model.Roots[root - 1];
                        openTrace(selectedRoot.RootContextId, selectedRoot.Root.ContextId, selectedRoot.Root.StartFrame);
                    }
            }
            string query;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(new GUIContent("搜索", "支持对象名、技能名、帧、编号和原始摘要；过程记录可切到「全部」。"),
                    EditorStyles.miniBoldLabel, GUILayout.Width(32));
                query = EditorGUILayout.TextField(_state.Query, EditorStyles.toolbarSearchField, GUILayout.MinWidth(0));
                using (new EditorGUI.DisabledScope(root == 0 && string.IsNullOrEmpty(query)))
                    if (GUILayout.Button("清除条件", EditorStyles.miniButton, GUILayout.Width(68)))
                    {
                        root = 0;
                        query = string.Empty;
                        GUI.FocusControl(null);
                    }
            }
            ApplyCriteria(root, query, _state.Filter);
            var filter = (Filter)GUILayout.Toolbar((int)_state.Filter, _filterLabels, EditorStyles.miniButton);
            ApplyCriteria(root, query, filter);
        }

        private void DrawList(Action repaint)
        {
            var visible = _state.Visible;
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.ExpandHeight(true));
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var first = _state.Page * BattleOfflineInvestigationBrowseState.PageSize;
                var last = Math.Min(visible.Count, first + BattleOfflineInvestigationBrowseState.PageSize);
                GUILayout.Label(visible.Count == 0 ? "没有匹配线索" : $"线索 {first + 1}–{last} / {visible.Count}", EditorStyles.miniBoldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(_state.Page == 0))
                    if (GUILayout.Button("上一页", EditorStyles.toolbarButton)) ChangePage(-1);
                using (new EditorGUI.DisabledScope(_state.Page + 1 >= _state.PageCount))
                    if (GUILayout.Button("下一页", EditorStyles.toolbarButton)) ChangePage(1);
            }
            if (visible.Count == 0)
            {
                EditorGUILayout.HelpBox(_state.Count(Filter.All) == 0
                    ? "当前范围和搜索词没有匹配的留存记录。可清除条件扩大范围；没有记录不代表没有发生。"
                    : "这个分类没有匹配线索。切到「全部」查看当前条件下的其他证据。", MessageType.Info);
                return;
            }

            var selectedRect = Rect.zero;
            using (var scroll = new EditorGUILayout.ScrollViewScope(_listScroll, GUILayout.ExpandHeight(true)))
            {
                _listScroll = scroll.scrollPosition;
                DrawRows(ref selectedRect);
            }
            if (_revealSelected && Event.current.type == EventType.Repaint && selectedRect.height > 0)
            {
                var viewHeight = Mathf.Max(1, GUILayoutUtility.GetLastRect().height - 4f);
                var minimum = Mathf.Min(selectedRect.yMin, Mathf.Max(0, selectedRect.yMax - viewHeight));
                var next = Mathf.Clamp(_listScroll.y, minimum, selectedRect.yMin);
                _revealSelected = false;
                if (!Mathf.Approximately(_listScroll.y, next))
                {
                    _listScroll.y = next;
                    repaint();
                }
            }
        }

        private void DrawRows(ref Rect selectedRect)
        {
            _rowTitle ??= new GUIStyle(EditorStyles.miniButton) { alignment = TextAnchor.MiddleLeft, wordWrap = true, fixedHeight = 0 };
            var indexStart = _state.Page * BattleOfflineInvestigationBrowseState.PageSize;
            var end = Math.Min(_state.Visible.Count, indexStart + BattleOfflineInvestigationBrowseState.PageSize);
            int? lastFrame = null;
            for (var index = indexStart; index < end; index++)
            {
                var item = _state.Visible[index];
                if (lastFrame != item.Frame) EditorGUILayout.LabelField(item.FrameLabel, EditorStyles.miniBoldLabel);
                lastFrame = item.Frame;
                var selected = index == _state.SelectedIndex;
                using (new EditorGUILayout.VerticalScope(selected ? EditorStyles.helpBox : GUIStyle.none))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        BattleAnalysisVisuals.DrawMarker(selected ? Tone.Focus : item.Category == Filter.Attention ? Tone.Attention : Tone.Neutral);
                        var label = item.Category == Filter.Attention ? $"需关注 · {item.Title}" : item.Title;
                        if (GUILayout.Toggle(selected, new GUIContent(label, item.Route), _rowTitle, GUILayout.MinHeight(23f), GUILayout.MinWidth(0f)) != selected)
                        {
                            if (_state.Select(index) || !_detailOpen) _detailScroll = Vector2.zero;
                            _detailOpen = true;
                        }
                    }
                    if (item.Route.Length > 0) EditorGUILayout.LabelField(item.Route, EditorStyles.wordWrappedMiniLabel);
                    if (!string.IsNullOrEmpty(item.Detail) && (item.IsKey || selected))
                        EditorGUILayout.LabelField(item.Detail, EditorStyles.wordWrappedLabel);
                }
                if (selected && Event.current.type == EventType.Repaint) selectedRect = GUILayoutUtility.GetLastRect();
            }
        }

        private void DrawDetail(Action<long, long, int> openTrace, Action<BattleOfflineInvestigation.Clue> openEvent, bool narrow)
        {
            var item = _state.Selected;
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.ExpandHeight(true), GUILayout.ExpandWidth(true));
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (narrow && GUILayout.Button("返回线索", EditorStyles.toolbarButton)) _detailOpen = false;
                GUILayout.Label(item == null ? "证据详情" : $"当前线索 · {_state.SelectedIndex + 1} / {_state.Visible.Count}", EditorStyles.miniBoldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(item == null || _state.SelectedIndex == 0))
                    if (GUILayout.Button("上一条", EditorStyles.toolbarButton)) SelectAdjacent(-1);
                using (new EditorGUI.DisabledScope(item == null || _state.SelectedIndex + 1 >= _state.Visible.Count))
                    if (GUILayout.Button("下一条", EditorStyles.toolbarButton)) SelectAdjacent(1);
            }
            using (var scroll = new EditorGUILayout.ScrollViewScope(_detailScroll, GUILayout.ExpandHeight(true)))
            {
                _detailScroll = scroll.scrollPosition;
                if (item == null) EditorGUILayout.LabelField("有匹配线索后可在此查看参与实体与证据。", EditorStyles.wordWrappedMiniLabel);
                else
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        BattleAnalysisVisuals.DrawTag(item.FrameLabel, Tone.Focus);
                        if (item.Category == Filter.Attention)
                            BattleAnalysisVisuals.DrawTag("需关注", Tone.Attention, "诊断线索不等同于用例验收失败。");
                        GUILayout.FlexibleSpace();
                    }
                    EditorGUILayout.LabelField(item.Title, _titleStyle);
                    EditorGUILayout.Space(6);
                    if (!string.IsNullOrEmpty(item.Detail))
                    {
                        using var outcome = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                        EditorGUILayout.LabelField("结果", EditorStyles.miniBoldLabel);
                        EditorGUILayout.LabelField(item.Detail, EditorStyles.wordWrappedLabel);
                    }
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        DrawParticipant("来源", item.Source);
                        if (!string.IsNullOrEmpty(item.Target)) DrawParticipant("目标", item.Target);
                        if (!string.IsNullOrEmpty(item.Object)) DrawParticipant("对象", item.Object);
                    }
                    if (item.Category == Filter.Attention)
                        EditorGUILayout.LabelField("诊断线索不等同于用例验收失败。", EditorStyles.wordWrappedMiniLabel);
                    DrawTechnical(item);
                }
            }
            if (item == null) return;
            var exact = !item.Event.HasValue || item.Event.Value.ContextId == item.LinkedContextId;
            using var actions = new EditorGUILayout.HorizontalScope();
            using (new EditorGUI.DisabledScope(item.LinkedContextId == 0))
                if (BattleAnalysisVisuals.PrimaryButton(new GUIContent(item.LinkedContextId == 0 ? "无关联时间轴" : exact ? "定位时间轴" : "打开同根时间轴",
                        item.LinkedContextId == 0 ? "没有留存的关联节点" : exact ? "打开留存的关联节点" : "原始节点未留存，仅打开同根证据"), GUILayout.MinHeight(24)))
                    openTrace(item.RootId, item.LinkedContextId, item.Frame);
            if (item.Event.HasValue && (item.LinkedContextId == 0
                ? BattleAnalysisVisuals.PrimaryButton(new GUIContent("原始事件"), GUILayout.MinHeight(24))
                : GUILayout.Button("原始事件", GUILayout.MinHeight(24)))) openEvent(item);
        }

        private void DrawTechnical(BattleOfflineInvestigation.Clue item)
        {
            var expanded = EditorGUILayout.Foldout(ReferenceEquals(_expandedEvidence, item), "证据编号与原始摘要", true);
            _expandedEvidence = expanded ? item : null;
            if (!expanded) return;
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            var text = item.Identity;
            if (!string.IsNullOrEmpty(item.Technical)) text += $"\n{item.Technical}";
            if (!string.IsNullOrWhiteSpace(item.RawSummary)) text += $"\n\n{item.RawSummary}";
            EditorGUILayout.LabelField(text, EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("复制证据编号与摘要", EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                EditorGUIUtility.systemCopyBuffer = $"{item.FrameLabel}\n{text}";
        }

        private static void DrawParticipant(string role, string display)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            GUILayout.Label(role, EditorStyles.miniBoldLabel, GUILayout.Width(34));
            GUILayout.Label(display, EditorStyles.wordWrappedLabel, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
        }

        private void ApplyCriteria(int root, string query, Filter filter)
        {
            if (_state.RootIndex == root && _state.Query == query && _state.Filter == filter) return;
            var previous = _state.Selected;
            _state.SetCriteria(root, query, filter);
            UpdateFilterLabels();
            _listScroll = Vector2.zero;
            _revealSelected = _state.Selected != null;
            if (!ReferenceEquals(previous, _state.Selected)) _detailScroll = Vector2.zero;
        }

        private void UpdateFilterLabels()
        {
            for (var index = 0; index < Filters.Length; index++)
                _filterLabels[index] = new GUIContent($"{Filters[index]} {_state.Count((Filter)index)}");
        }

        private void ChangePage(int offset)
        {
            if (!_state.ChangePage(_state.Page + offset)) return;
            _listScroll = _detailScroll = Vector2.zero;
        }

        private void SelectAdjacent(int offset)
        {
            if (!_state.Select(_state.SelectedIndex + offset)) return;
            _detailScroll = Vector2.zero;
            _revealSelected = true;
        }
    }
}
