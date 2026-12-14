using System;
using MemoryPack;

namespace AbilityKit.Ability.World.Abstractions
{
    /// <summary>
    /// 以区分大小写的序号字符串比较表示世界身份；值类型自身不校验字符串。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct WorldId : IEquatable<WorldId>
    {
        /// <summary>
        /// 保存原始标识字符串；默认值的字符串为空引用。
        /// </summary>
        [MemoryPackOrder(0)] public readonly string Value;

        /// <summary>
        /// 保存传入的字符串，不修剪、不规范化也不校验。
        /// </summary>
        [MemoryPackConstructor]
        public WorldId(string value)
        {
            Value = value;
        }

        /// <summary>
        /// 原样返回标识字符串；默认标识返回空引用。
        /// </summary>
        public override string ToString() => Value;

        /// <summary>
        /// 按序号规则比较两个标识，两个空引用视为相等。
        /// </summary>
        public bool Equals(WorldId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        /// <summary>
        /// 仅在对象是世界标识且其值相等时返回真。
        /// </summary>
        public override bool Equals(object obj) => obj is WorldId other && Equals(other);
        /// <summary>
        /// 按序号比较规则计算集合用哈希；空引用返回零，不保证跨进程一致。
        /// </summary>
        public override int GetHashCode() => Value != null ? StringComparer.Ordinal.GetHashCode(Value) : 0;

        /// <summary>
        /// 按标识字符串而非实例身份判断相等。
        /// </summary>
        public static bool operator ==(WorldId a, WorldId b) => a.Equals(b);
        /// <summary>
        /// 按标识字符串判断不相等。
        /// </summary>
        public static bool operator !=(WorldId a, WorldId b) => !a.Equals(b);
    }
}
