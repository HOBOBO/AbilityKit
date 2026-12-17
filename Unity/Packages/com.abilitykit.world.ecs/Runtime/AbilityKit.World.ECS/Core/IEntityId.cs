using System;

namespace AbilityKit.World.ECS
{
    /// <summary>
    /// 保存世界内的槽位索引和版本号；自身不包含世界引用。
    /// 使用 Index + Version 组合确保销毁后复用的实体不会与旧引用混淆。
    /// </summary>
    public readonly struct IEntityId : IEquatable<IEntityId>, IComparable<IEntityId>
    {
        /// <summary>
        /// 数组下标。
        /// </summary>
        public readonly int Index;

        /// <summary>
        /// 版本号，每次销毁后递增。
        /// </summary>
        public readonly int Version;

        /// <summary>
        /// 保存索引与版本，不检查它们是否对应世界中的活动实体。
        /// </summary>
        public IEntityId(int index, int version)
        {
            Index = index;
            Version = version;
        }

        /// <summary>
        /// 仅检查槽位索引非负；实际存活性须由所属世界验证。
        /// </summary>
        public bool IsValid => Index >= 0;

        /// <summary>
        /// 默认标识为零索引、零版本；不能用此值的 IsValid 判断实体是否存活。
        /// </summary>
        public static IEntityId Invalid => default;

        /// <summary>
        /// 比较索引与版本的数值，不比较所属世界。
        /// </summary>
        public bool Equals(IEntityId other) => Index == other.Index && Version == other.Version;

        /// <summary>
        /// 当对象是索引和版本均相同的实体标识时返回真。
        /// </summary>
        public override bool Equals(object obj) => obj is IEntityId other && Equals(other);

        /// <summary>
        /// 使用索引与版本计算哈希，与数值相等规则一致。
        /// </summary>
        public override int GetHashCode() => (Index * 397) ^ Version;

        /// <summary>
        /// 先按槽位索引、再按版本比较，均使用整数升序。
        /// </summary>
        public int CompareTo(IEntityId other)
        {
            var indexCmp = Index.CompareTo(other.Index);
            return indexCmp != 0 ? indexCmp : Version.CompareTo(other.Version);
        }

        /// <summary>
        /// 判断两个标识的索引和版本是否都相同。
        /// </summary>
        public static bool operator ==(IEntityId left, IEntityId right) => left.Equals(right);

        /// <summary>
        /// 判断两个标识的索引或版本是否不同。
        /// </summary>
        public static bool operator !=(IEntityId left, IEntityId right) => !left.Equals(right);

        /// <summary>
        /// 以索引和版本的组合格式输出诊断文字。
        /// </summary>
        public override string ToString() => $"({Index},v{Version})";

        /// <summary>
        /// 生成调试友好的字符串。
        /// </summary>
        public string ToDebugString()
        {
            if (!IsValid) return "Invalid";
            return $"Entity[{Index}]_v{Version}";
        }
    }
}
