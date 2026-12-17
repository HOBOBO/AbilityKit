#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 声明稳定绑定键的展示元数据；扫描不会创建标注的实现实例，运行时工厂仍须显式注册。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class BindingAttribute : Attribute
    {
        /// <summary>
        /// 保存绑定类别、键与展示信息；文本空引用按空字符串处理，不校验键是否可注册。
        /// </summary>
        public BindingAttribute(BindingKind kind, string key, string displayName, string category = "")
        {
            Kind = kind;
            Key = key ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            Category = category ?? string.Empty;
        }

        /// <summary>
        /// 标注该键绑定的是状态、条件还是转换动作。
        /// </summary>
        public BindingKind Kind { get; }

        /// <summary>
        /// 定义引用的稳定绑定键。
        /// </summary>
        public string Key { get; }

        /// <summary>
        /// 用于展示的名称，不参与运行时绑定查找。
        /// </summary>
        public string DisplayName { get; }

        /// <summary>
        /// 供目录分组和排序使用的类别名称。
        /// </summary>
        public string Category { get; }

        /// <summary>
        /// 可选的展示说明，默认为空字符串。
        /// </summary>
        public string Description { get; set; } = string.Empty;
    }
}
