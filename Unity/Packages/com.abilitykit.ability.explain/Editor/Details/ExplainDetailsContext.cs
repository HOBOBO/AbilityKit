using System;
using AbilityKit.Ability.Explain;

namespace AbilityKit.Ability.Explain.Editor
{
    public sealed class ExplainDetailsContext
    {
        public ExplainDetailsContext()
        {
        }

        public ExplainDetailsContext(ExplainResolveRequest request, ExplainResolveResult result)
        {
            Request = request;
            Result = result;
        }

        public ExplainResolveRequest Request;
        public ExplainResolveResult Result;

        internal Action<ExplainNode, int?> RelationEvidenceChanged;
        internal Func<Action> ReturnCapture;
        internal Action<ExplainAction> ActionRequested;

        /// <summary>
        /// 捕获当前选中步骤的返程操作；刷新内容后仅按提供方声明的唯一标识恢复。
        /// </summary>
        public Action CaptureReturn() => ReturnCapture?.Invoke();

        /// <summary>
        /// 复用解释器现有的导航分发。
        /// </summary>
        public void Navigate(ExplainAction action) => ActionRequested?.Invoke(action);

        /// <summary>
        /// 标记当前选中步骤已定位到的观测帧。传 null 清除；非当前步骤的通知被忽略。
        /// </summary>
        public void SetRelationEvidenceFrame(ExplainNode node, int? frame) => RelationEvidenceChanged?.Invoke(node, frame);
    }
}
