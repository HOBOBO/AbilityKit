using System;

namespace AbilityKit.Triggering.Registry
{
    /// <summary>
    /// 包装函数调用使用的整数 ID，和动作 ID 在类型系统中区分。
    /// </summary>
    public readonly struct FunctionId : IEquatable<FunctionId>
    {
        /// <summary>
        /// 用于查询函数注册表的整数值。
        /// </summary>
        public readonly int Value;

        /// <summary>
        /// 包装调用方提供的 ID，不要求已登记函数。
        /// </summary>
        public FunctionId(int value)
        {
            Value = value;
        }

        /// <summary>
        /// 以整数值判断两个函数 ID 是否相同。
        /// </summary>
        public bool Equals(FunctionId other) => Value == other.Value;
        /// <summary>
        /// 以整数值判断两个函数 ID 是否相同。
        /// </summary>
        public override bool Equals(object obj) => obj is FunctionId other && Equals(other);
        /// <summary>
        /// 以函数 ID 的整数值作为哈希。
        /// </summary>
        public override int GetHashCode() => Value;
    }
}
