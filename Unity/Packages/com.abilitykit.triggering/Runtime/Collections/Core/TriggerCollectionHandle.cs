using System;

namespace AbilityKit.Triggering.Collections
{
    /// <summary>
    /// 引用一次执行环境内登记的集合；只在发放它的存储中解释。
    /// </summary>
    public readonly struct TriggerCollectionHandle : IEquatable<TriggerCollectionHandle>
    {
        /// <summary>
        /// 包装存储分配的整数；构造不检查它是否存在于某个存储。
        /// </summary>
        public TriggerCollectionHandle(int value)
        {
            Value = value;
        }

        /// <summary>
        /// 句柄的本地整数值，不应当作跨会话 ID。
        /// </summary>
        public int Value { get; }
        /// <summary>
        /// 检查数值是否为正，不查询集合存储。
        /// </summary>
        public bool IsValid => Value > 0;

        /// <summary>
        /// 仅接受可用正整数句柄的精确表示，不通过取整纠正输入。
        /// </summary>
        public static bool TryFromNumber(double value, out TriggerCollectionHandle handle)
        {
            handle = default;
            if (double.IsNaN(value) || double.IsInfinity(value) ||
                value < 1d || value > int.MaxValue || Math.Truncate(value) != value)
                return false;

            handle = new TriggerCollectionHandle((int)value);
            return true;
        }

        /// <summary>
        /// 按句柄数值比较，不检查两者所属的存储。
        /// </summary>
        public bool Equals(TriggerCollectionHandle other) => Value == other.Value;
        /// <summary>
        /// 按句柄数值比较，不检查两者所属的存储。
        /// </summary>
        public override bool Equals(object obj) => obj is TriggerCollectionHandle other && Equals(other);
        /// <summary>
        /// 用整数句柄作为哈希，与数值相等规则一致。
        /// </summary>
        public override int GetHashCode() => Value;
        /// <summary>
        /// 返回有效句柄的数字文本；非法句柄用占位文本表示。
        /// </summary>
        public override string ToString() => IsValid ? Value.ToString() : "<invalid>";
    }
}
