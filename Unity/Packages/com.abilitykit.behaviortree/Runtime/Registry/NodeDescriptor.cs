using System;
using System.Collections.Generic;
using System.Reflection;
using AbilityKit.Deterministic;

namespace AbilityKit.BehaviorTree.Registry
{
    using AbilityKit.BehaviorTree.Definition;
    using AbilityKit.BehaviorTree.Nodes;

    /// <summary>
    /// 描述节点类型的实例工厂、结构约束、配置字段及可用于创作工具的展示信息。
    /// </summary>
    public sealed class NodeDescriptor
    {
        /// <summary>
        /// 节点定义引用的注册标识；注册中心按序号比较。
        /// </summary>
        public string TypeId { get; }
        /// <summary>
        /// 供创作工具展示的节点名称。
        /// </summary>
        public string DisplayName { get; }
        /// <summary>
        /// 节点在创作工具中的分组分类。
        /// </summary>
        public string Category { get; }
        /// <summary>
        /// 节点在树中的结构角色，供校验和拓扑编译使用。
        /// </summary>
        public NodeKind Kind { get; }
        /// <summary>
        /// 树校验允许的最少直接子节点数。
        /// </summary>
        public int MinChildren { get; }
        /// <summary>
        /// 树校验允许的最多直接子节点数；负值表示不设上限。
        /// </summary>
        public int MaxChildren { get; }
        /// <summary>
        /// 节点可用的配置字段描述，供创作、校验及子树键改写使用。
        /// </summary>
        public IReadOnlyList<PropertyField> PropertySchema { get; }
        /// <summary>
        /// 节点固定依赖的黑板键声明；由树校验核对键名及类型。
        /// </summary>
        public IReadOnlyList<BlackboardKeyRef> BlackboardKeys { get; }
        /// <summary>
        /// 可选的节点展示配色提示，不参与运行决策。
        /// </summary>
        public string? ColorHint { get; }
        /// <summary>
        /// 节点在创作工具菜单分类内的排序值，较小值优先。
        /// </summary>
        public int MenuOrder { get; }
        /// <summary>
        /// 供注册中心创建节点实例的工厂；每次实例化调用应返回可独立运行的非空节点。
        /// </summary>
        public Func<NodeBase> Factory { get; }

        /// <summary>
        /// 创建描述并保留工厂与集合引用；未提供的字段列表和固定黑板键列表以空列表代替。
        /// 此处不校验工厂、子节点范围或字段引用，注册与树校验分别处理相应约束。
        /// </summary>
        public NodeDescriptor(
            string typeId,
            string displayName,
            string category,
            NodeKind kind,
            int minChildren,
            int maxChildren,
            Func<NodeBase> factory,
            IReadOnlyList<PropertyField>? propertySchema = null,
            IReadOnlyList<BlackboardKeyRef>? blackboardKeys = null,
            string? colorHint = null,
            int menuOrder = 0)
        {
            TypeId = typeId;
            DisplayName = displayName;
            Category = category;
            Kind = kind;
            MinChildren = minChildren;
            MaxChildren = maxChildren;
            Factory = factory;
            PropertySchema = propertySchema ?? Array.Empty<PropertyField>();
            BlackboardKeys = blackboardKeys ?? Array.Empty<BlackboardKeyRef>();
            ColorHint = colorHint;
            MenuOrder = menuOrder;
        }




    }
}
