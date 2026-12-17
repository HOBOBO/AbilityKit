#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 表示单个绑定键的元数据，不包含创建实例的工厂。
    /// </summary>
    public sealed class BindingDescriptor
    {
        /// <summary>
        /// 要求绑定键非空白；展示名为空白时使用绑定键，类别和说明的空引用按空字符串处理。
        /// </summary>
        public BindingDescriptor(
            BindingKind kind,
            string key,
            string displayName,
            string category = "",
            string description = "",
            Type? implementationType = null)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("HFSM binding key is required.", nameof(key));
            Kind = kind;
            Key = key;
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? key : displayName;
            Category = category ?? string.Empty;
            Description = description ?? string.Empty;
            ImplementationType = implementationType;
        }

        /// <summary>
        /// 返回元数据所属的绑定种类。
        /// </summary>
        public BindingKind Kind { get; }

        /// <summary>
        /// 返回定义用于引用该绑定的稳定键。
        /// </summary>
        public string Key { get; }

        /// <summary>
        /// 返回用于选择界面展示的名称。
        /// </summary>
        public string DisplayName { get; }

        /// <summary>
        /// 返回供分组和排序使用的类别名称。
        /// </summary>
        public string Category { get; }

        /// <summary>
        /// 返回绑定的可读说明，可为空字符串。
        /// </summary>
        public string Description { get; }

        /// <summary>
        /// 返回可选的实现类型元数据；读取此属性不会实例化实现。
        /// </summary>
        public Type? ImplementationType { get; }
    }
}
