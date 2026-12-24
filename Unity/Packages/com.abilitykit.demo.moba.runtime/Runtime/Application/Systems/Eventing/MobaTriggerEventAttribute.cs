using System;

namespace AbilityKit.Demo.Moba.Systems
{
    /// <summary>
    /// 描述生产者已核实的发布通道，供作者化提示使用，不控制运行时派发或订阅。
    /// </summary>
    public enum MobaTriggerPublication
    {
        /// <summary>
        /// 未声明实际发布通道，不能据此判断是否可等待。
        /// </summary>
        Unknown,

        /// <summary>
        /// 生产者仅发布类型化通知，不发布 object 通道。
        /// </summary>
        TypedOnly,

        /// <summary>
        /// 生产者支持向 object 通道发布，包括存在订阅时才发布的情况。
        /// </summary>
        IncludesObject,
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
    public sealed class MobaTriggerEventAttribute : Attribute
    {
        public string EventIdOrPrefix { get; }
        public Type ArgsType { get; }
        public bool IsPrefix { get; }

        /// <summary>
        /// 此前缀下已有固定生产者的事件全名，仅供生成作者化确认契约，不注册精确订阅。
        /// </summary>
        public string[] KnownEvents { get; set; } = Array.Empty<string>();

        /// <summary>
        /// 精确事件的全局规则订阅 object 通道，而不是 ArgsType 通道。
        /// </summary>
        public bool GlobalObjectChannel { get; set; }

        /// <summary>
        /// 精确 object 通道的实际载荷类型；未指定时沿用 ArgsType。
        /// </summary>
        public Type GlobalPayloadType { get; set; }

        /// <summary>
        /// 前缀下已确认使用 object 全局通道的固定事件，隐含 KnownEvents 契约，不新增精确订阅。
        /// </summary>
        public string[] KnownGlobalObjectEvents { get; set; } = Array.Empty<string>();

        /// <summary>
        /// 精确映射可指定领域静态 partial 类中 Bound 下的生成字段名；事件名称取自本映射的 ID。
        /// 不改变订阅映射或生产者选择的发布通道。
        /// </summary>
        public string BindingMember { get; set; }

        /// <summary>
        /// 精确事件的发布能力。前缀不推断其下事件的实际发布通道。
        /// </summary>
        public MobaTriggerPublication Publication { get; set; }

        public MobaTriggerEventAttribute(string eventIdOrPrefix, Type argsType, bool isPrefix = false)
        {
            EventIdOrPrefix = eventIdOrPrefix;
            ArgsType = argsType;
            IsPrefix = isPrefix;
        }
    }

    /// <summary>
    /// 声明同一宿主前缀下具有固定生产者的事件及其生成绑定，载荷沿用前缀映射。
    /// 生成固定名称确认、Bound 字段及显式声明的全局通道投影，不注册精确映射。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class MobaTriggerPrefixMemberAttribute : Attribute
    {
        /// <summary>
        /// 固定生产者的完整事件名称，必须包含所属前缀及非空后缀。
        /// </summary>
        public string EventName { get; }

        /// <summary>
        /// 宿主 Bound 中的生成字段名，不参与事件身份计算。
        /// </summary>
        public string BindingMember { get; }

        /// <summary>
        /// 已有生产者提供 object 全局通道时显式标注，实际载荷沿用前缀映射。
        /// 不改变 Bound 的载荷类型，也不生成发布操作。
        /// </summary>
        public bool GlobalObjectChannel { get; set; }

        /// <summary>
        /// 此固定前缀成员的发布能力，独立于全局规则使用的订阅通道。
        /// </summary>
        public MobaTriggerPublication Publication { get; set; }

        /// <summary>
        /// 声明固定前缀成员，载荷及订阅匹配仍由所属前缀映射确定。
        /// </summary>
        public MobaTriggerPrefixMemberAttribute(string eventName, string bindingMember)
        {
            EventName = eventName;
            BindingMember = bindingMember;
        }
    }
}
