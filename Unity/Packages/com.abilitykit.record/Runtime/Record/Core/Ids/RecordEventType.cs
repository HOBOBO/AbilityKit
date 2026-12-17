using System;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 表示录制事件的数值类型，不替代业务操作码。
    /// </summary>
    [Serializable]
    public readonly struct RecordEventType : IEquatable<RecordEventType>
    {
        /// <summary>
        /// 存放参与比较和持久化的事件类型原始值。
        /// </summary>
        public readonly int Value;

        /// <summary>
        /// 直接使用已知数值构造事件类型，不查询注册表。
        /// </summary>
        public RecordEventType(int value)
        {
            Value = value;
        }

        /// <summary>
        /// 对名称计算稳定标识；空引用或空字符串映射为零。
        /// </summary>
        public static RecordEventType FromName(string name)
        {
            return new RecordEventType(RecordIdHash.Fnv1a32(name));
        }

        /// <summary>
        /// 按原始数值比较事件类型。
        /// </summary>
        public bool Equals(RecordEventType other) => Value == other.Value;
        /// <summary>
        /// 仅当对象也是事件类型且原始数值相同时返回真。
        /// </summary>
        public override bool Equals(object obj) => obj is RecordEventType other && Equals(other);
        /// <summary>
        /// 以原始数值作为哈希码。
        /// </summary>
        public override int GetHashCode() => Value;
        /// <summary>
        /// 返回事件类型原始数值的文本表示，不查名称表。
        /// </summary>
        public override string ToString() => Value.ToString();

        /// <summary>
        /// 经名称哈希隐式构造事件类型，不执行冲突检查。
        /// </summary>
        public static implicit operator RecordEventType(string name) => FromName(name);
        /// <summary>
        /// 提取事件类型的原始整数值。
        /// </summary>
        public static implicit operator int(RecordEventType t) => t.Value;

        /// <summary>
        /// 判断两个事件类型的原始值是否相同。
        /// </summary>
        public static bool operator ==(RecordEventType a, RecordEventType b) => a.Value == b.Value;
        /// <summary>
        /// 判断两个事件类型的原始值是否不同。
        /// </summary>
        public static bool operator !=(RecordEventType a, RecordEventType b) => a.Value != b.Value;
    }
}
