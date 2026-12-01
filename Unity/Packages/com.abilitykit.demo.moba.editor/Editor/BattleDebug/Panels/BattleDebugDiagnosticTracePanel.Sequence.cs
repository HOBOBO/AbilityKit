using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Game.Editor.Diagnostics;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Game.Editor
{
    internal sealed partial class BattleDebugDiagnosticTracePanel
    {
        private static readonly string[] TimelineViews = { "顺序时间轴", "跨帧瀑布", "调用树" };
        private const int SequencePageSize = 30;
        private int _timelineView;
        private bool _sequenceAllRoots;
        private bool _sequenceTriggersOnly;
        private bool _sequenceEventSelected;
        private int _sequenceSelectedOrder;
        private int _sequenceFrame = BattleDiagnosticFrames.Invalid;
        private int _sequenceCursor = BattleDiagnosticFrames.Invalid;
        private long _sequenceRoot = -1;
        private BattleOfflineTraceSequence.Entry? _returnToSequence;
        private int _sequencePage;
        private Vector2 _sequenceScroll;
        private Vector2 _focusedDetailsScroll;
        private GUIStyle _sequenceRow;
        private GUIStyle _selectedSequenceRow;

        private void ResetSequence()
        {
            _timelineView = 0;
            _sequenceAllRoots = false;
            _sequenceTriggersOnly = false;
            _sequenceRoot = -1;
            _sequenceFrame = BattleDiagnosticFrames.Invalid;
            _sequenceCursor = BattleDiagnosticFrames.Invalid;
            _returnToSequence = null;
            ResetSequencePage();
        }

        private void ResetSequencePage()
        {
            _sequencePage = 0;
            _sequenceScroll = Vector2.zero;
            _focusedDetailsScroll = Vector2.zero;
        }

        internal void DrawFocused(in BattleDebugContext ctx)
        {
            if (TryPrepareWidget(in ctx, drawToolbar: true)) DrawOfflineTimeline(in ctx, focused: true);
        }

        private void DrawOfflineTimeline(in BattleDebugContext ctx, bool focused)
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                _timelineView = GUILayout.Toolbar(_timelineView, TimelineViews, EditorStyles.toolbarButton, GUILayout.MinWidth(0f));
                if (!focused && ctx.FocusTrace != null && GUILayout.Button("放大", EditorStyles.toolbarButton, GUILayout.Width(45f)))
                    ctx.FocusTrace.Invoke();
            }
            if (_returnToSequence.HasValue && _timelineView == 2 && GUILayout.Button("返回同帧事件", EditorStyles.miniButton))
            {
                var entry = _returnToSequence.Value;
                _returnToSequence = null;
                _timelineView = 0;
                MoveSequenceFrame(in ctx, entry.Event.Frame);
                SelectSequenceEvent(in ctx, in entry);
                var root = _sequenceAllRoots ? 0 : _viewModel.RootContextId;
                var entries = ctx.TraceSequence?.Group(root, entry.Event.Frame)?.Events(_sequenceTriggersOnly);
                if (entries != null)
                {
                    var position = FindSequence(entries, entry.Event.Sequence);
                    if (position >= 0) MoveSequenceSelection(in ctx, entries, position);
                }
            }
            var split = focused && ctx.AvailableContentWidth >= 880f;
            if (split) EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            var leftWidth = ctx.AvailableContentWidth * 0.55f;
            if (split) EditorGUILayout.BeginVertical(GUILayout.Width(leftWidth));
            var listContext = split ? ctx.WithAvailableContentWidth(leftWidth) : ctx;
            if (_timelineView == 0) DrawSequence(in listContext, split);
            else if (_timelineView == 1) DrawWaterfall(in listContext);
            else DrawTree(in listContext);
            if (split) EditorGUILayout.EndVertical();
            if (focused)
            {
                if (split) GUILayout.Space(10f);
                using var details = new EditorGUILayout.ScrollViewScope(_focusedDetailsScroll, GUILayout.ExpandHeight(true), GUILayout.MinHeight(115f));
                _focusedDetailsScroll = details.scrollPosition;
                EditorGUILayout.LabelField("记录详情", EditorStyles.boldLabel);
                var detailsContext = split ? ctx.WithAvailableContentWidth(ctx.AvailableContentWidth - leftWidth - 10f) : ctx;
                if (!DrawTimelineSelection(in detailsContext)) DrawSelectionDetails(in detailsContext);
            }
            if (split) EditorGUILayout.EndHorizontal();
        }

        private void DrawSequence(in BattleDebugContext ctx, bool expand)
        {
            var index = ctx.TraceSequence;
            var offline = ctx.DiagnosticSession as BattleDiagnosticOfflineSession;
            if (index == null || offline == null) return;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var allRoots = GUILayout.Toggle(_sequenceAllRoots, "同帧全场", EditorStyles.toolbarButton);
                var triggers = GUILayout.Toggle(_sequenceTriggersOnly, "仅触发", EditorStyles.toolbarButton);
                if (allRoots != _sequenceAllRoots || triggers != _sequenceTriggersOnly)
                {
                    ClearTimelineSelection();
                    ResetSequencePage();
                    _returnToSequence = null;
                    _sequenceAllRoots = allRoots;
                    _sequenceTriggersOnly = triggers;
                }
                GUILayout.FlexibleSpace();
            }

            var root = _sequenceAllRoots ? 0 : _viewModel.RootContextId;
            var frames = index.Frames(root);
            if (frames.Length == 0)
            {
                EditorGUILayout.HelpBox("此范围没有留存逐条事件。可切到调用树查看 Trace 节点，或切到同帧全场查看其他链路。", MessageType.Info);
                return;
            }

            var cursor = ctx.WorkspaceState?.FrameCursor.Frame ?? BattleDiagnosticFrames.Invalid;
            var cursorChanged = cursor != _sequenceCursor;
            var anchor = _sequenceRoot != root || cursorChanged ? cursor : _sequenceFrame;
            var frameIndex = BattleOfflineTraceSequence.NearestFrameIndex(frames, anchor);
            if (_sequenceRoot != root || _sequenceFrame != frames[frameIndex])
            {
                if (_timelineEvent.HasValue && _timelineEvent.Value.Frame != frames[frameIndex]) ClearTimelineSelection();
                _sequenceRoot = root;
                _sequenceFrame = frames[frameIndex];
                ResetSequencePage();
            }
            _sequenceCursor = cursor;

            using (new EditorGUILayout.HorizontalScope())
            {
                if (DrawSequenceButton("‹ 上一帧", frameIndex > 0, 66f))
                    MoveSequenceFrame(in ctx, frames[--frameIndex]);
                GUILayout.FlexibleSpace();
                GUILayout.Label($"F{_sequenceFrame}  ·  {frameIndex + 1}/{frames.Length}", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (DrawSequenceButton("下一帧 ›", frameIndex < frames.Length - 1, 66f))
                    MoveSequenceFrame(in ctx, frames[++frameIndex]);
            }
            var first = Mathf.Clamp(frameIndex - 2, 0, Mathf.Max(0, frames.Length - 5));
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                for (var slot = first; slot < Mathf.Min(first + 5, frames.Length); slot++)
                {
                    var frame = frames[slot];
                    var count = index.Group(root, frame).Events(_sequenceTriggersOnly).Count;
                    var label = new GUIContent($"F{frame} · {count}", $"F{frame}，留存 {count} 条{(_sequenceTriggersOnly ? "触发日志" : "记录")}");
                    if (GUILayout.Toggle(frame == _sequenceFrame, label, EditorStyles.toolbarButton, GUILayout.MinWidth(0f)) && frame != _sequenceFrame)
                        MoveSequenceFrame(in ctx, frame);
                }
            }

            var group = index.Group(root, _sequenceFrame);
            var entries = group.Events(_sequenceTriggersOnly);
            var retained = index.Group(0, _sequenceFrame).Events(false).Count;
            EditorGUILayout.LabelField($"显示 {entries.Count} 条 · 本帧全场留存 {retained} 条 · 序号按采集顺序", EditorStyles.wordWrappedMiniLabel);
            if (entries.Count == 0)
            {
                EditorGUILayout.HelpBox("本帧没有留存触发日志，不代表没有触发。可关闭「仅触发」查看其他事件。", MessageType.Info);
                return;
            }

            DrawSequencePaging(in ctx, entries);
            var start = _sequencePage * SequencePageSize;
            using var scroll = new EditorGUILayout.ScrollViewScope(_sequenceScroll, GUILayout.MinHeight(105f),
                expand ? GUILayout.ExpandHeight(true) : GUILayout.MaxHeight(310f));
            _sequenceScroll = scroll.scrollPosition;
            for (var position = start; position < Mathf.Min(start + SequencePageSize, entries.Count); position++)
            {
                var entry = entries[position];
                var item = entry.Event;
                var title = $"{entry.FrameOrder:D2}   {SequenceEventTitle(index, in item)}";
                var route = BattleDebugOfflineRelations.Route(offline, item.Scope, item.SourceActor, item.TargetActor, item.Frame);
                var isTrigger = item.Payload.TryGetTriggerAnalysis(out var trigger);
                if (index.TryGetNode(item.Scope, item.RootContextId, item.ContextId, out var node))
                {
                    if (isTrigger) route += $"  ·  由 {SequenceNodeCaption(index, in node)} 发起";
                    else if (node.HasOrigin && !item.Payload.TryGetTriggerAnalysisAggregate(out _)) route += $"  ·  来源：{SequenceOrigin(index, in node)}";
                }
                else if (isTrigger && trigger.OriginKind > 0) route += $"  ·  来源：{SequenceOriginKind(trigger.OriginKind)}";
                var selected = _timelineEvent?.Sequence == item.Sequence;
                _sequenceRow ??= CreateSequenceRow(EditorStyles.miniButton);
                _selectedSequenceRow ??= CreateSequenceRow(EditorStyles.toolbarButton);
                var oldBackground = GUI.backgroundColor;
                if (selected) GUI.backgroundColor = new Color(0.56f, 0.84f, 1f);
                var clicked = GUILayout.Button(new GUIContent($"{title}\n{route}", $"{title}\n{route}\n事件 #{item.Sequence}"),
                    selected ? _selectedSequenceRow : _sequenceRow, GUILayout.Height(38f), GUILayout.ExpandWidth(true));
                GUI.backgroundColor = oldBackground;
                if (clicked) SelectSequenceEvent(in ctx, in entry);
            }
        }

        private void DrawSequencePaging(in BattleDebugContext ctx, IReadOnlyList<BattleOfflineTraceSequence.Entry> entries)
        {
            var lastPage = (entries.Count - 1) / SequencePageSize;
            _sequencePage = Mathf.Clamp(_sequencePage, 0, lastPage);
            var index = _timelineEvent.HasValue ? FindSequence(entries, _timelineEvent.Value.Sequence) : -1;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (DrawSequenceButton("‹ 页", _sequencePage > 0, 34f)) SetSequencePage(_sequencePage - 1);
                GUILayout.Label($"{_sequencePage + 1}/{lastPage + 1}", EditorStyles.miniLabel);
                if (DrawSequenceButton("页 ›", _sequencePage < lastPage, 34f)) SetSequencePage(_sequencePage + 1);
                GUILayout.FlexibleSpace();
                if (DrawSequenceButton("上一条", index > 0, 48f)) MoveSequenceSelection(in ctx, entries, index - 1);
                if (DrawSequenceButton("下一条", index < entries.Count - 1, 48f))
                    MoveSequenceSelection(in ctx, entries, index >= 0 ? index + 1 : _sequencePage * SequencePageSize);
            }
        }

        private static int FindSequence(IReadOnlyList<BattleOfflineTraceSequence.Entry> entries, long sequence)
        {
            var lower = 0;
            var upper = entries.Count - 1;
            while (lower <= upper)
            {
                var middle = lower + (upper - lower) / 2;
                var value = entries[middle].Event.Sequence;
                if (value == sequence) return middle;
                if (value < sequence) lower = middle + 1;
                else upper = middle - 1;
            }
            return -1;
        }

        private void MoveSequenceSelection(in BattleDebugContext ctx, IReadOnlyList<BattleOfflineTraceSequence.Entry> entries, int index)
        {
            var entry = entries[index];
            SetSequencePage(index / SequencePageSize);
            _sequenceScroll.y = Mathf.Max(0, index % SequencePageSize * 40f - 76f);
            SelectSequenceEvent(in ctx, in entry);
        }

        private void SetSequencePage(int page)
        {
            _sequencePage = page;
            _sequenceScroll = Vector2.zero;
        }

        private void MoveSequenceFrame(in BattleDebugContext ctx, int frame)
        {
            ClearTimelineSelection();
            ResetSequencePage();
            _sequenceFrame = frame;
            _sequenceCursor = frame;
            ctx.WorkspaceState?.SetFrame(frame);
        }

        private void SelectSequenceEvent(in BattleDebugContext ctx, in BattleOfflineTraceSequence.Entry entry)
        {
            ClearTimelineSelection();
            _timelineEvent = entry.Event;
            _timelineSelectionScope = entry.Event.Scope;
            _sequenceEventSelected = true;
            _sequenceSelectedOrder = entry.FrameOrder;
            _sequenceCursor = entry.Event.Frame;
            _focusedDetailsScroll = Vector2.zero;
            ctx.WorkspaceState?.SetFrame(entry.Event.Frame);
            ctx.RequestRepaint?.Invoke();
        }

        private static GUIStyle CreateSequenceRow(GUIStyle source) => new GUIStyle(source)
        {
            fontSize = 12, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, wordWrap = false,
            padding = new RectOffset(8, 8, 2, 2)
        };

        private static bool DrawSequenceButton(string text, bool enabled, float width)
        {
            using (new EditorGUI.DisabledScope(!enabled))
                return GUILayout.Button(text, EditorStyles.miniButton, GUILayout.Width(width));
        }

        private static string SequenceEventTitle(BattleOfflineTraceSequence index, in BattleDiagnosticEvent item)
        {
            if (item.Payload.TryGetTriggerAnalysis(out var trigger))
                return $"{TriggerName(index, trigger.TriggerId)} · {BattleDebugDisplayText.TriggerStage(trigger.Stage)} / {BattleDebugDisplayText.TriggerResult(trigger.Result)}";
            if (item.Payload.TryGetTriggerAnalysisAggregate(out var aggregate))
                return $"{TriggerName(index, aggregate.TriggerId)} · 汇总 ×{aggregate.OccurrenceCount}";
            return BattleDebugDisplayText.EventKind(item.Kind);
        }

        private static string TriggerName(BattleOfflineTraceSequence index, int id)
        {
            var name = index?.DefinitionName(BattleDiagnosticDefinitionReference.Create(BattleDiagnosticDefinitionKind.Trigger, id));
            return !string.IsNullOrWhiteSpace(name) ? name : id > 0 ? $"触发器 #{id}" : "触发";
        }

        private static string SequenceOrigin(BattleOfflineTraceSequence index, in BattleDiagnosticTraceNodeSummary node)
        {
            var kind = SequenceOriginKind(node.OriginKind);
            var name = index.DefinitionName(node.OriginDefinition);
            return !string.IsNullOrWhiteSpace(name) ? $"{kind} · {name}" : node.OriginConfigId > 0 ? $"{kind} #{node.OriginConfigId}" : kind;
        }

        private static string SequenceOriginKind(int kind) =>
            BattleDebugDisplayText.TraceKind(((AbilityKit.Demo.Moba.Services.MobaExecutionKind)kind).ToString());

        private static string SequenceNodeCaption(BattleOfflineTraceSequence index, in BattleDiagnosticTraceNodeSummary node)
        {
            var kind = BattleDebugDisplayText.TraceKind(node.Kind);
            var name = index.DefinitionName(node.Definition);
            return string.IsNullOrEmpty(name) ? kind : $"{kind} · {name}";
        }

        private void DrawSequenceSource(in BattleDebugContext ctx, in BattleDiagnosticEvent item)
        {
            var index = ctx.TraceSequence;
            if (index == null) return;
            using var source = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            EditorGUILayout.LabelField("触发来源与关联节点", EditorStyles.boldLabel);
            if (item.Payload.TryGetTriggerAnalysisAggregate(out var aggregate))
            {
                EditorGUILayout.LabelField($"F{aggregate.FirstFrame}–F{aggregate.LastFrame} 内累计 {aggregate.OccurrenceCount} 次；汇总不代表单次执行，无法还原逐条顺序。",
                    EditorStyles.wordWrappedMiniLabel);
                return;
            }
            var isTrigger = item.Payload.TryGetTriggerAnalysis(out var trigger);
            if (isTrigger)
            {
                if (trigger.OriginKind > 0)
                    EditorGUILayout.LabelField($"触发日志记录的来源类型：{SequenceOriginKind(trigger.OriginKind)}", EditorStyles.wordWrappedMiniLabel);
                if (!string.IsNullOrWhiteSpace(trigger.Reason)) EditorGUILayout.LabelField(trigger.Reason, EditorStyles.wordWrappedLabel);
            }
            if (!index.TryGetNode(item.Scope, item.RootContextId, item.ContextId, out var node))
            {
                EditorGUILayout.LabelField(item.ContextId > 0 ? $"记录上下文 #{item.ContextId}，未留存对应节点。" : "未记录关联上下文。",
                    EditorStyles.wordWrappedMiniLabel);
                return;
            }

            DrawSequenceNode(in ctx, isTrigger ? "发起触发的节点" : "记录节点", in node);
            if (node.HasOrigin)
                EditorGUILayout.LabelField($"该节点的来源：{SequenceOrigin(index, in node)}", EditorStyles.wordWrappedLabel);
            if (index.TryGetNode(item.Scope, item.RootContextId, node.ParentContextId, out var parent))
                DrawSequenceNode(in ctx, "上游节点", in parent);
            else if (node.ParentContextId > 0)
                EditorGUILayout.LabelField($"上游 #{node.ParentContextId} 未留存。", EditorStyles.wordWrappedMiniLabel);
        }

        private void DrawSequenceNode(in BattleDebugContext ctx, string role, in BattleDiagnosticTraceNodeSummary node)
        {
            var caption = $"{role} → {SequenceNodeCaption(ctx.TraceSequence, in node)} · F{node.StartFrame}";
            if (!GUILayout.Button(new GUIContent(caption, $"Trace #{node.RootContextId} / 节点 #{node.ContextId}"), EditorStyles.miniButton)) return;
            if (_sequenceEventSelected && _timelineEvent.HasValue)
                _returnToSequence = new BattleOfflineTraceSequence.Entry(_timelineEvent.Value, _sequenceSelectedOrder);
            _timelineView = 2;
            if (node.RootContextId != _viewModel.RootContextId) ctx.OpenTrace?.Invoke(node.RootContextId, node.ContextId);
            else
            {
                SelectNode(in ctx, in node);
                _viewModel.RevealSelection();
                ScrollToSelection();
            }
        }
    }
}
