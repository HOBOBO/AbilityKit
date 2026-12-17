using System.Collections.Generic;

namespace AbilityKit.BehaviorTree.Definition
{
    /// <summary>
    /// 描述一个节点的标识、注册类型、配置和有序子节点引用，不保存执行状态。
    /// </summary>
    public sealed class NodeDefinition
    {
        /// <summary>
        /// 节点在所属树定义中的标识，供根入口及父节点引用。
        /// </summary>
        public string Id { get; set; } = "";
        /// <summary>
        /// 用于在节点注册中心查找工厂的类型标识。
        /// </summary>
        public string Type { get; set; } = "";
        /// <summary>
        /// 节点的配置属性，初始化时由节点按约定读取。
        /// </summary>
        public PropertyBag Properties { get; set; } = new();
        /// <summary>
        /// 子节点标识列表，其顺序用于建立子节点的执行与优先级顺序。
        /// </summary>
        public List<string> ChildIds { get; set; } = new();
        /// <summary>
        /// 子树引用节点的可选黑板映射配置；普通节点不使用该配置。
        /// </summary>
        public SubtreeBlackboardConfiguration? SubtreeBlackboard { get; set; }




    }
}
