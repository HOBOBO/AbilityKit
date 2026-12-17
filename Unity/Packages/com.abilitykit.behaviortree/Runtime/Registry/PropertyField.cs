using System;
using System.Collections.Generic;
using System.Reflection;
using AbilityKit.Deterministic;

namespace AbilityKit.BehaviorTree.Registry
{
    using AbilityKit.BehaviorTree.Definition;
    using AbilityKit.BehaviorTree.Nodes;

    /// <summary>
    /// 描述单个节点配置字段的存储类型、编辑语义以及可选约束。
    /// </summary>
    public sealed class PropertyField
    {
        /// <summary>
        /// 属性容器中的字段键名。
        /// </summary>
        public string Name { get; }
        /// <summary>
        /// 字段在节点属性中使用的值类型。
        /// </summary>
        public ValueType Type { get; }
        /// <summary>
        /// 字段的可选创作默认值；不会由此描述自动写入运行时节点配置。
        /// </summary>
        public PropertyValue? Default { get; }
        /// <summary>
        /// 展示给配置作者的说明文字，未提供时为空字符串。
        /// </summary>
        public string Tooltip { get; }
        /// <summary>
        /// 字段的语义类别，区分字面量、黑板键引用和枚举索引。
        /// </summary>
        public PropertyFieldKind Kind { get; }
        /// <summary>
        /// 按索引排列的枚举选项文本；未提供时为空列表。
        /// </summary>
        public IReadOnlyList<string> Options { get; }
        /// <summary>
        /// 可选的编辑数值下限；字段为定点数时用原始整数编码表示。
        /// </summary>
        public long? Min { get; }
        /// <summary>
        /// 可选的编辑数值上限；字段为定点数时用原始整数编码表示。
        /// </summary>
        public long? Max { get; }
        /// <summary>
        /// 编辑器展示字段的排序值，较小值优先。
        /// </summary>
        public int Order { get; }

        /// <summary>
        /// 保存字段描述；选项列表及默认值直接保留引用，不在此处校验取值范围或类型匹配。
        /// </summary>
        public PropertyField(
            string name,
            ValueType type,
            PropertyValue? @default = null,
            string tooltip = "",
            PropertyFieldKind kind = PropertyFieldKind.Literal,
            IReadOnlyList<string>? options = null,
            long? min = null,
            long? max = null,
            int order = 0)
        {
            Name = name;
            Type = type;
            Default = @default;
            Tooltip = tooltip ?? "";
            Kind = kind;
            Options = options ?? Array.Empty<string>();
            Min = min;
            Max = max;
            Order = order;
        }

        /// <summary>
        /// 创建枚举字段，以六十四位整数保存从零开始的选项索引；此方法不检查默认索引是否越界。
        /// </summary>
        public static PropertyField Enum(string name, IReadOnlyList<string> options, long defaultIndex = 0, string tooltip = "", int order = 0)
            => new(name, ValueType.Int64, PropertyValue.Of(defaultIndex), tooltip, PropertyFieldKind.Enum, options, order: order);

        /// <summary>
        /// 创建黑板键引用字段，以字符串保存键名，默认值为空字符串。
        /// </summary>
        public static PropertyField KeyRef(string name, string tooltip = "", int order = 0)
            => new(name, ValueType.String, PropertyValue.Of(""), tooltip, PropertyFieldKind.BlackboardKeyRef, order: order);




    }
}
