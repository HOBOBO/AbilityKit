using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Explain
{
    [Serializable]
    public sealed class ExplainNode
    {
        public string NodeId;
        public string Kind;
        public string Title;
        public ExplainSeverity Severity;

        public List<string> SummaryLines;

        public ExplainSourceRef Source;

        public List<ExplainAction> Actions;

        public List<ExplainNode> Children;

        /// <summary>
        /// 非空时，详情中的来源与配置摘要、树中的子项默认收起。
        /// </summary>
        public string TechnicalDetailsLabel;

        /// <summary>
        /// 关系概览中从父项到本项的可选语义标签，不作为执行或顺序依据。
        /// </summary>
        public string RelationEdgeLabel;

        /// <summary>
        /// 提供方声明的跨重新解析返程标识。缺失或不唯一时不按显示序号猜测目标。
        /// </summary>
        public string ReturnAnchor;

        public bool HasChildren => Children != null && Children.Count > 0;

        public static ExplainNode Create(string title)
        {
            return new ExplainNode
            {
                NodeId = Guid.NewGuid().ToString("N"),
                Kind = null,
                Title = title,
                Severity = ExplainSeverity.None,
                SummaryLines = new List<string>(),
                Actions = new List<ExplainAction>(),
                Children = new List<ExplainNode>()
            };
        }
    }
}
