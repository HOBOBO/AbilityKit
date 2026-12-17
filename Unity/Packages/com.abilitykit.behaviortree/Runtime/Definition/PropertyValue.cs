using System;
using AbilityKit.Deterministic;

namespace AbilityKit.BehaviorTree.Definition
{
    /// <summary>
    /// 携带类型标记的配置值，用于节点属性和黑板初始值。
    /// 读取时仅使用与类型标记对应的字段，不在各类型间隐式转换。
    /// </summary>
    public sealed class PropertyValue
    {
        /// <summary>
        /// 指定当前有效的值字段，默认为六十四位整数。
        /// </summary>
        public ValueType Type { get; set; } = ValueType.Int64;
        /// <summary>
        /// 布尔类型对应的值。
        /// </summary>
        public bool BoolValue { get; set; }
        /// <summary>
        /// 六十四位整数类型对应的值。
        /// </summary>
        public long Int64Value { get; set; }
        /// <summary>
        /// 定点数类型对应的原始整数编码，不是取整后的数值。
        /// </summary>
        public long Fixed64Raw { get; set; }
        /// <summary>
        /// 字符串类型对应的文本。
        /// </summary>
        public string StringValue { get; set; } = "";

        /// <summary>
        /// 创建带布尔类型标记的配置值。
        /// </summary>
        public static PropertyValue Of(bool value) => new() { Type = ValueType.Bool, BoolValue = value };
        /// <summary>
        /// 创建带六十四位整数类型标记的配置值。
        /// </summary>
        public static PropertyValue Of(long value) => new() { Type = ValueType.Int64, Int64Value = value };
        /// <summary>
        /// 创建定点数配置值，保留输入的原始整数编码。
        /// </summary>
        public static PropertyValue Of(Fixed64 value) => new() { Type = ValueType.Fixed64, Fixed64Raw = value.RawValue };
        /// <summary>
        /// 创建字符串配置值，将空引用归一为空字符串。
        /// </summary>
        public static PropertyValue Of(string value) => new() { Type = ValueType.String, StringValue = value ?? "" };

        /// <summary>
        /// 仅在类型为布尔时输出其值并返回成功，否则输出默认值。
        /// </summary>
        public bool TryGetBool(out bool value)
        {
            if (Type == ValueType.Bool) { value = BoolValue; return true; }
            value = default; return false;
        }

        /// <summary>
        /// 仅在类型为六十四位整数时输出其值并返回成功，否则输出默认值。
        /// </summary>
        public bool TryGetInt64(out long value)
        {
            if (Type == ValueType.Int64) { value = Int64Value; return true; }
            value = default; return false;
        }

        /// <summary>
        /// 仅在类型为定点数时从原始编码恢复数值，否则输出默认值并返回失败。
        /// </summary>
        public bool TryGetFixed64(out Fixed64 value)
        {
            if (Type == ValueType.Fixed64) { value = Fixed64.FromRaw(Fixed64Raw); return true; }
            value = default; return false;
        }

        /// <summary>
        /// 仅在类型为字符串时输出其值并返回成功，否则输出空引用。
        /// </summary>
        public bool TryGetString(out string value)
        {
            if (Type == ValueType.String) { value = StringValue; return true; }
            value = default!; return false;
        }





        /// <summary>
        /// 按类型标记返回当前值的文本表示，不作为持久化格式使用。
        /// </summary>
        public override string ToString() => Type switch
        {
            ValueType.Bool => BoolValue.ToString(),
            ValueType.Int64 => Int64Value.ToString(),
            ValueType.Fixed64 => Fixed64.FromRaw(Fixed64Raw).ToString(),
            ValueType.String => StringValue,
            _ => base.ToString()!,
        };
    }
}
