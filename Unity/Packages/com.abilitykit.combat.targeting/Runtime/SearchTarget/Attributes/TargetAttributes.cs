#nullable enable
using System;
using AbilityKit.Core.Markers;

namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 声明可供规则注册表发现的实现类型及其标识。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class TargetRuleAttribute : MarkerAttribute
    {
        /// <summary>
        /// 在相应注册表内使用的整数标识。
        /// </summary>
        public readonly int Id;
        /// <summary>
        /// 标记的可读名称，不参与注册冲突判断。
        /// </summary>
        public readonly string Name;
        /// <summary>
        /// 保留的规则元数据；注册表和查询引擎不据此重排规则。
        /// </summary>
        public readonly int Order;

        /// <summary>
        /// 创建类型标记，未指定名称时使用空字符串。
        /// </summary>
        public TargetRuleAttribute(int id, string? name = null, int order = 0)
        {
            Id = id;
            Name = name ?? string.Empty;
            Order = order;
        }

        /// <summary>
        /// 只向匹配的规则注册表登记当前实现类型。
        /// </summary>
        public override void OnScanned(Type implType, IMarkerRegistry registry)
        {
            if (registry is TargetRuleRegistry ruleRegistry)
            {
                ruleRegistry.RegisterByAttribute(this, implType);
            }
        }
    }

    /// <summary>
    /// 声明可供评分器注册表发现的实现类型及其标识。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class TargetScorerAttribute : MarkerAttribute
    {
        /// <summary>
        /// 在相应注册表内使用的整数标识。
        /// </summary>
        public readonly int Id;
        /// <summary>
        /// 标记的可读名称，不参与注册冲突判断。
        /// </summary>
        public readonly string Name;

        /// <summary>
        /// 创建类型标记，未指定名称时使用空字符串。
        /// </summary>
        public TargetScorerAttribute(int id, string? name = null)
        {
            Id = id;
            Name = name ?? string.Empty;
        }

        /// <summary>
        /// 只向匹配的评分器注册表登记当前实现类型。
        /// </summary>
        public override void OnScanned(Type implType, IMarkerRegistry registry)
        {
            if (registry is TargetScorerRegistry scorerRegistry)
            {
                scorerRegistry.RegisterByAttribute(this, implType);
            }
        }
    }

    /// <summary>
    /// 声明可供选择器注册表发现的实现类型及其标识。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class TargetSelectorAttribute : MarkerAttribute
    {
        /// <summary>
        /// 在相应注册表内使用的整数标识。
        /// </summary>
        public readonly int Id;
        /// <summary>
        /// 标记的可读名称，不参与注册冲突判断。
        /// </summary>
        public readonly string Name;

        /// <summary>
        /// 创建类型标记，未指定名称时使用空字符串。
        /// </summary>
        public TargetSelectorAttribute(int id, string? name = null)
        {
            Id = id;
            Name = name ?? string.Empty;
        }

        /// <summary>
        /// 只向匹配的选择器注册表登记当前实现类型。
        /// </summary>
        public override void OnScanned(Type implType, IMarkerRegistry registry)
        {
            if (registry is TargetSelectorRegistry selectorRegistry)
            {
                selectorRegistry.RegisterByAttribute(this, implType);
            }
        }
    }
}
