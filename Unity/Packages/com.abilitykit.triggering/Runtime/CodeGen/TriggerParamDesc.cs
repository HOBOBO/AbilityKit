using System;

namespace AbilityKit.Triggering.CodeGen
{
    /// <summary>
    /// 描述可在参数元数据中声明的标量类型。
    /// </summary>
    public enum ETriggerParamType : byte
    {
        /// <summary>
        /// 整数参数。
        /// </summary>
        Int = 0,
        /// <summary>
        /// 布尔参数。
        /// </summary>
        Bool = 1,
        /// <summary>
        /// 浮点数参数。
        /// </summary>
        Float = 2,
    }

    /// <summary>
    /// 为每个参数组合允许的数据来源。
    /// </summary>
    [Flags]
    public enum ETriggerParamSource : byte
    {
        /// <summary>
        /// 允许直接配置常量。
        /// </summary>
        Const = 1 << 0,
        /// <summary>
        /// 允许从事件载荷取值。
        /// </summary>
        Payload = 1 << 1,
        /// <summary>
        /// 允许从黑板取值。
        /// </summary>
        Blackboard = 1 << 2,
    }

    /// <summary>
    /// 供工具消费的参数元数据值，不持有执行时实参。
    /// </summary>
    public readonly struct TriggerParamDesc
    {
        /// <summary>
        /// 参数在调用签名中的位置。
        /// </summary>
        public readonly int Index;
        /// <summary>
        /// 参数在配置和诊断中的名称。
        /// </summary>
        public readonly string Name;
        /// <summary>
        /// 参数的声明类型。
        /// </summary>
        public readonly ETriggerParamType Type;
        /// <summary>
        /// 列出允许绑定此参数的数据来源。
        /// </summary>
        public readonly ETriggerParamSource AllowedSources;

        /// <summary>
        /// 按传入的签名信息构造描述，不验证实参内容。
        /// </summary>
        public TriggerParamDesc(int index, string name, ETriggerParamType type, ETriggerParamSource allowedSources)
        {
            Index = index;
            Name = name;
            Type = type;
            AllowedSources = allowedSources;
        }
    }
}
