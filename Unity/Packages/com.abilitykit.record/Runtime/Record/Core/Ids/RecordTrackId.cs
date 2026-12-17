using System;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 表示录制轨道的数值标识，不内嵌轨道名称。
    /// </summary>
    [Serializable]
    public readonly struct RecordTrackId : IEquatable<RecordTrackId>
    {
        /// <summary>
        /// 存放参与比较和持久化的轨道标识原始值。
        /// </summary>
        public readonly int Value;

        /// <summary>
        /// 直接使用已知数值构造标识，不查询注册表。
        /// </summary>
        public RecordTrackId(int value)
        {
            Value = value;
        }

        /// <summary>
        /// 对名称计算稳定轨道标识；空引用或空字符串映射为零。
        /// </summary>
        public static RecordTrackId FromName(string name)
        {
            return new RecordTrackId(RecordIdHash.Fnv1a32(name));
        }

        /// <summary>
        /// 按原始数值比较轨道标识。
        /// </summary>
        public bool Equals(RecordTrackId other) => Value == other.Value;
        /// <summary>
        /// 仅当对象也是轨道标识且原始数值相同时返回真。
        /// </summary>
        public override bool Equals(object obj) => obj is RecordTrackId other && Equals(other);
        /// <summary>
        /// 以原始数值作为哈希码。
        /// </summary>
        public override int GetHashCode() => Value;
        /// <summary>
        /// 返回原始数值的文本表示，不查名称表。
        /// </summary>
        public override string ToString() => Value.ToString();

        /// <summary>
        /// 经名称哈希隐式构造轨道标识，不执行冲突检查。
        /// </summary>
        public static implicit operator RecordTrackId(string name) => FromName(name);
        /// <summary>
        /// 提取轨道标识的原始整数值。
        /// </summary>
        public static implicit operator int(RecordTrackId id) => id.Value;

        /// <summary>
        /// 判断两个轨道标识的原始值是否相同。
        /// </summary>
        public static bool operator ==(RecordTrackId a, RecordTrackId b) => a.Value == b.Value;
        /// <summary>
        /// 判断两个轨道标识的原始值是否不同。
        /// </summary>
        public static bool operator !=(RecordTrackId a, RecordTrackId b) => a.Value != b.Value;
    }
}
