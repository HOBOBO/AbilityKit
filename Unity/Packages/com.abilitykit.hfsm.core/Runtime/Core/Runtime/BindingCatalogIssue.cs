#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 保存绑定元数据在扫描或登记时发现的单项问题。
    /// </summary>
    public sealed class BindingCatalogIssue
    {
        /// <summary>
        /// 保存问题编码、绑定种类、键和说明；文本空引用归一为空字符串。
        /// </summary>
        public BindingCatalogIssue(string code, BindingKind kind, string key, string message)
        {
            Code = code ?? string.Empty;
            Kind = kind;
            Key = key ?? string.Empty;
            Message = message ?? string.Empty;
        }

        /// <summary>
        /// 返回标识此问题类别的诊断编码。
        /// </summary>
        public string Code { get; }

        /// <summary>
        /// 返回相关的绑定种类。
        /// </summary>
        public BindingKind Kind { get; }

        /// <summary>
        /// 返回相关的绑定键，不以该字段单独查找描述。
        /// </summary>
        public string Key { get; }

        /// <summary>
        /// 返回问题的可读说明。
        /// </summary>
        public string Message { get; }

        /// <summary>
        /// 将问题编码、种类、键和说明格式化为诊断文本。
        /// </summary>
        public override string ToString() => $"{Code} {Kind} '{Key}': {Message}";
    }
}
