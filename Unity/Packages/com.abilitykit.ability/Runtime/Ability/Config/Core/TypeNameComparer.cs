using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Config
{
    /// <summary>
    /// 基于 Type.FullName 的 Dictionary 键相等比较器。
    /// 用于规避 IL2CPP/AOT 下同一类型对应的两个 Type 对象可能既非引用相等也非 Equals 相等的问题
    /// （它们可能有相同的 GetHashCode，但因 AOT 类型重建导致 Equals 返回 false）。
    /// 使用 FullName 可在程序集加载边界之间保持一致的字符串身份标识。
    /// </summary>
    public sealed class TypeNameComparer : IEqualityComparer<Type>
    {
        /// <summary>
        /// 可共享的类型名称比较器实例。
        /// </summary>
        public static readonly TypeNameComparer Instance = new TypeNameComparer();

        private TypeNameComparer() { }

        /// <summary>
        /// 相同引用直接相等；其余非空类型按完整名称比较，不比较程序集身份。
        /// </summary>
        public bool Equals(Type x, Type y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null) return false;
            return x.FullName == y.FullName;
        }

        /// <summary>
        /// 取完整类型名称的哈希值；空类型引用返回零。
        /// </summary>
        public int GetHashCode(Type obj) => obj != null ? obj.FullName.GetHashCode() : 0;
    }
}
