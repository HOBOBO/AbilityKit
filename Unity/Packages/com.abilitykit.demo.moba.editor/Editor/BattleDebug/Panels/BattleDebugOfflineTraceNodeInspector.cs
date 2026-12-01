using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Diagnostics;
using Sirenix.OdinInspector;
using Sirenix.OdinInspector.Editor;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 为离线节点提供不写回证据的 Odin 检查器。同一窗口复用属性树，切换档案时释放。
    /// </summary>
    internal sealed class BattleDebugOfflineTraceNodeInspector : IDisposable
    {
        private const string Group = "离线节点";
        private const string Overview = "概览";
        private readonly Sections _sections = new Sections();
        private PropertyTree _tree;

        internal void Draw(in BattleDiagnosticTraceNodeSummary node, string origin,
            Action drawRoute, Action drawEvidence)
        {
            _sections.Result = FormatState(in node);
            _sections.Frames = FormatFrames(in node);
            _sections.Origin = origin;
            _sections.DrawRoute = drawRoute;
            _sections.DrawEvidence = drawEvidence;
            try
            {
                _tree ??= PropertyTree.Create(_sections);
                _tree.Draw(false);
            }
            finally
            {
                _sections.DrawRoute = null;
                _sections.DrawEvidence = null;
            }
        }

        /// <summary>
        /// 释放当前档案的检查器树；新档案首次查看时重新创建。
        /// </summary>
        public void Dispose()
        {
            _tree?.Dispose();
            _tree = null;
        }

        internal static string FormatState(in BattleDiagnosticTraceNodeSummary node) =>
            node.State == BattleDiagnosticTraceNodeState.Active ? "未记录结束状态" : BattleDebugDisplayText.TraceState(node.State);

        internal static string FormatFrames(in BattleDiagnosticTraceNodeSummary node)
        {
            if (!BattleDiagnosticFrames.IsValid(node.StartFrame)) return "未记录起始帧";
            if (!BattleDiagnosticFrames.IsValid(node.EndFrame)) return $"F{node.StartFrame} 起 · 未记录结束帧";
            return node.StartFrame == node.EndFrame ? $"F{node.StartFrame} · 同帧" :
                $"F{node.StartFrame} → F{node.EndFrame} · 相隔 {node.EndFrame - node.StartFrame} 帧";
        }

        internal static bool IsRetainedParent(IReadOnlyList<BattleDiagnosticTraceNodeSummary> path,
            in BattleDiagnosticTraceNodeSummary node)
        {
            if (node.ParentContextId <= 0 || path.Count < 2) return false;
            var parent = path[path.Count - 2];
            return parent.Scope == node.Scope && parent.RootContextId == node.RootContextId &&
                   parent.ContextId == node.ParentContextId;
        }

        private sealed class Sections
        {
            [ShowInInspector, TabGroup(Group, Overview), LabelText("记录结果"), DisplayAsString(false)]
            internal string Result;

            [ShowInInspector, TabGroup(Group, Overview), LabelText("逻辑帧"), DisplayAsString(false)]
            internal string Frames;

            [ShowInInspector, TabGroup(Group, Overview), ShowIf(nameof(HasOrigin)), LabelText("直接来源"), DisplayAsString(false)]
            internal string Origin;

            internal Action DrawRoute;
            internal Action DrawEvidence;

            private bool HasOrigin => !string.IsNullOrEmpty(Origin);

            [TabGroup(Group, "来源链"), OnInspectorGUI]
            private void Route() => DrawRoute?.Invoke();

            [TabGroup(Group, "技术证据"), OnInspectorGUI]
            private void Evidence() => DrawEvidence?.Invoke();
        }
    }
}
