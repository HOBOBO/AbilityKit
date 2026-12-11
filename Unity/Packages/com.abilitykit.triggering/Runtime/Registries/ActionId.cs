using System;

namespace AbilityKit.Triggering.Registry
{
    /// <summary>
    /// 包装动作调用使用的整数 ID，和函数 ID 在类型系统中区分。
    /// </summary>
    public readonly struct ActionId : IEquatable<ActionId>
    {
        /// <summary>
        /// 用于精确匹配注册表项的整数值。
        /// </summary>
        public readonly int Value;

        /// <summary>
        /// 包装调用方提供的 ID，不检查是否已登记动作。
        /// </summary>
        public ActionId(int value)
        {
            Value = value;
        }

        /// <summary>
        /// 按动作 ID 数值比较，不解析委托。
        /// </summary>
        public bool Equals(ActionId other) => Value == other.Value;
        /// <summary>
        /// 按动作 ID 数值比较，不解析委托。
        /// </summary>
        public override bool Equals(object obj) => obj is ActionId other && Equals(other);
        /// <summary>
        /// 以动作 ID 的整数值作为哈希。
        /// </summary>
        public override int GetHashCode() => Value;
    }
}
