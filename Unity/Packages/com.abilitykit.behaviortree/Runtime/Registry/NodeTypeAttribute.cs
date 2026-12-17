using System;

namespace AbilityKit.BehaviorTree.Registry
{
    using AbilityKit.BehaviorTree.Definition;

    /// <summary>
    /// 为具体节点类提供反射扫描所需的基础描述；标注本身不会注册节点。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class NodeTypeAttribute : Attribute
    {
        /// <summary>
        /// 扫描生成默认描述时使用的节点类型标识。
        /// </summary>
        public string NodeTypeId { get; }
        /// <summary>
        /// 扫描生成默认描述时使用的展示名称。
        /// </summary>
        public string DisplayName { get; }
        /// <summary>
        /// 扫描生成默认描述时使用的分类名称。
        /// </summary>
        public string Category { get; }
        /// <summary>
        /// 节点的结构角色；生成默认描述时据此选择子节点数量约束。
        /// </summary>
        public NodeKind Kind { get; }

        /// <summary>
        /// 保存扫描注册所需的标识、展示信息和结构角色。
        /// </summary>
        public NodeTypeAttribute(string nodeTypeId, string displayName, string category, NodeKind kind)
        {
            NodeTypeId = nodeTypeId;
            DisplayName = displayName;
            Category = category;
            Kind = kind;
        }
    }
}
