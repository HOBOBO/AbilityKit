using System;

namespace AbilityKit.Triggering.Collections
{
    /// <summary>
    /// 区分集合值承载的基础标量槽。
    /// </summary>
    public enum TriggerCollectionValueKind : byte
    {
        /// <summary>
        /// 使用双精度数值槽，可表示整数或浮点数据。
        /// </summary>
        Number = 0,
        /// <summary>
        /// 使用布尔值槽，不转换为数值。
        /// </summary>
        Boolean = 1,
        /// <summary>
        /// 使用字符串槽。
        /// </summary>
        String = 2
    }

    /// <summary>
    /// 可写入黑板的集合元素值。集合可另带元素类型标识表达业务含义，不使运行时依赖具体业务包。
    /// </summary>
    public readonly struct TriggerCollectionValue : IEquatable<TriggerCollectionValue>
    {
        private TriggerCollectionValue(
            TriggerCollectionValueKind kind,
            double number,
            bool boolean,
            string text)
        {
            Kind = kind;
            Number = number;
            Boolean = boolean;
            String = text;
        }

        /// <summary>
        /// 选择读取数值、布尔或字符串槽；不做跨类别转换。
        /// </summary>
        public TriggerCollectionValueKind Kind { get; }
        /// <summary>
        /// 数值类别时有效的双精度值。
        /// </summary>
        public double Number { get; }
        /// <summary>
        /// 布尔类别时有效的布尔值。
        /// </summary>
        public bool Boolean { get; }
        /// <summary>
        /// 字符串类别时有效的文本值。
        /// </summary>
        public string String { get; }

        /// <summary>
        /// 以数值类别保存双精度标量。
        /// </summary>
        public static TriggerCollectionValue FromNumber(double value) =>
            new TriggerCollectionValue(TriggerCollectionValueKind.Number, value, false, null);

        /// <summary>
        /// 以布尔类别保存逻辑值。
        /// </summary>
        public static TriggerCollectionValue FromBoolean(bool value) =>
            new TriggerCollectionValue(TriggerCollectionValueKind.Boolean, 0d, value, null);

        /// <summary>
        /// 以字符串类别保存文本，不解析内容。
        /// </summary>
        public static TriggerCollectionValue FromString(string value) =>
            new TriggerCollectionValue(TriggerCollectionValueKind.String, 0d, false, value ?? string.Empty);

        /// <summary>
        /// 比较类别及各值槽，未使用的槽由构造方法初始化为默认值。
        /// </summary>
        public bool Equals(TriggerCollectionValue other) =>
            Kind == other.Kind && Number.Equals(other.Number) &&
            Boolean == other.Boolean && string.Equals(String, other.String, StringComparison.Ordinal);

        /// <summary>
        /// 比较类别及各值槽，未使用的槽由构造方法初始化为默认值。
        /// </summary>
        public override bool Equals(object obj) => obj is TriggerCollectionValue other && Equals(other);
        /// <summary>
        /// 按类别和值槽计算哈希，与该值的相等性规则对应。
        /// </summary>
        public override int GetHashCode() => unchecked(
            ((((int)Kind * 397) ^ Number.GetHashCode()) * 397 ^ Boolean.GetHashCode()) * 397 ^
            (String != null ? String.GetHashCode() : 0));
    }
}
