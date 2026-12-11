using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Explain
{
    [Serializable]
    public sealed class ExplainForest
    {
        public List<ExplainTreeRoot> Roots = new List<ExplainTreeRoot>();
        public List<ExplainTreeDiscovery> Discovered = new List<ExplainTreeDiscovery>();
    }

    [Serializable]
    public sealed class ExplainTreeRoot
    {
        public string Kind;
        public PipelineItemKey Key;
        public string Title;
        public ExplainNode Root;

        /// <summary>
        /// 可选的关系概览；子节点按语义分组，完整依赖仍从 Root 构建。
        /// </summary>
        public ExplainNode RelationOverview;

        /// <summary>
        /// 可选的玩法概览正文，仅描述配置支持解释的主要过程。
        /// </summary>
        public string RelationSynopsis;

        /// <summary>
        /// 可选的首屏阅读步骤。步骤可以定位到关系概览中的配置依据，不表示运行轨迹。
        /// </summary>
        public List<ExplainRelationHighlight> RelationHighlights = new();

        /// <summary>
        /// 关系概览下方的可选对象清单；完整依赖图不使用该清单。
        /// </summary>
        public List<ExplainRelationObject> RelationObjects = new List<ExplainRelationObject>();
    }

    /// <summary>
    /// 一条可独立阅读的玩法说明及其可选定位目标。
    /// </summary>
    [Serializable]
    public sealed class ExplainRelationHighlight
    {
        public string Heading;
        public string Description;
        public string StepNodeId;
    }

    /// <summary>
    /// 提供一份对象详情，以及指向玩法概览中使用该对象的步骤。
    /// </summary>
    [Serializable]
    public sealed class ExplainRelationObject
    {
        /// <summary>
        /// 用于在对象清单中分组的显示名称。
        /// </summary>
        public string Category;

        /// <summary>
        /// 对象详情，包含仅适用于该对象的来源和编辑动作。
        /// </summary>
        public ExplainNode Details;

        /// <summary>
        /// 对象在当前概览中的使用位置。
        /// </summary>
        public List<ExplainRelationObjectUse> Uses = new List<ExplainRelationObjectUse>();
    }

    /// <summary>
    /// 对象与一个已显示玩法步骤之间的定位关系。
    /// </summary>
    [Serializable]
    public sealed class ExplainRelationObjectUse
    {
        /// <summary>
        /// 对应 ExplainTreeRoot.RelationOverview 中的节点标识。
        /// </summary>
        public string StepNodeId;

        /// <summary>
        /// 显示给用户的步骤用途与路径，用于区分重名步骤。
        /// </summary>
        public string Label;

        /// <summary>
        /// 对象下的回调定位仅从清单展示，不在主线上重复加对象链接。
        /// </summary>
        public bool IsCallback;
    }

    [Serializable]
    public sealed class ExplainTreeDiscovery
    {
        public string Kind;
        public PipelineItemKey Key;
        public string Title;
        public int RefCount;
    }
}
