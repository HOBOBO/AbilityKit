#nullable enable
using System;

namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 与具体实体后端无关的稳定目标句柄。
    /// </summary>
    public readonly struct EntityId : IEquatable<EntityId>, IComparable<EntityId>
    {
        /// <summary>
        /// 原始无符号句柄值，零保留为无效值。
        /// </summary>
        public ulong Value { get; }
        /// <summary>
        /// 判断句柄是否非零，不查询实体是否仍然存在。
        /// </summary>
        public bool IsValid => Value != 0UL;

        /// <summary>
        /// 保存完整的无符号值；零构造无效句柄。
        /// </summary>
        public EntityId(ulong value)
        {
            Value = value;
        }

        /// <summary>
        /// 将正整数转换为句柄，零与负数统一转换成无效句柄。
        /// </summary>
        public EntityId(int value)
        {
            Value = value > 0 ? (ulong)value : 0UL;
        }

        /// <summary>
        /// 比较原始句柄值，不使用查询的自定义实体键。
        /// </summary>
        public bool Equals(EntityId other) => Value == other.Value;
        /// <summary>
        /// 仅当对象是实体句柄且原始值相等时返回真。
        /// </summary>
        public override bool Equals(object? obj) => obj is EntityId other && Equals(other);
        /// <summary>
        /// 返回原始句柄值的哈希，不代替句柄或实体键。
        /// </summary>
        public override int GetHashCode() => Value.GetHashCode();
        /// <summary>
        /// 按无符号原始值升序比较，与查询配置的排序无关。
        /// </summary>
        public int CompareTo(EntityId other) => Value.CompareTo(other.Value);
        /// <summary>
        /// 返回原始值的数值文本。
        /// </summary>
        public override string ToString() => Value.ToString();

        /// <summary>
        /// 当两个句柄的原始值相等时返回真。
        /// </summary>
        public static bool operator ==(EntityId left, EntityId right) => left.Equals(right);
        /// <summary>
        /// 当两个句柄的原始值不同时返回真。
        /// </summary>
        public static bool operator !=(EntityId left, EntityId right) => !left.Equals(right);
        /// <summary>
        /// 将正整数转换为句柄；非正值转换为无效句柄。
        /// </summary>
        public static implicit operator EntityId(int value) => new EntityId(value);
        /// <summary>
        /// 从无符号值构造句柄，原样保留所有位。
        /// </summary>
        public static implicit operator EntityId(ulong value) => new EntityId(value);

        /// <summary>
        /// 原始值为零的无效句柄，也是该类型的默认值。
        /// </summary>
        public static readonly EntityId Invalid = default;
    }
}
