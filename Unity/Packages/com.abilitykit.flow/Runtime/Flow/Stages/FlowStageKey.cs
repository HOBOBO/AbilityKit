using System;

namespace AbilityKit.Ability.Flow.Stages
{
    /// <summary>
    /// 标识编排阶段，按区分大小写的序号规则比较文本。
    /// </summary>
    public readonly struct FlowStageKey : IEquatable<FlowStageKey>
    {
        /// <summary>
        /// 保存阶段名称；默认构造的键可能没有名称。
        /// </summary>
        public readonly string Value;

        /// <summary>
        /// 保存非空引用的阶段名称，不校验是否属于内置阶段。
        /// </summary>
        public FlowStageKey(string value)
        {
            Value = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>
        /// 按序号比较两个阶段的名称，不做大小写或文化转换。
        /// </summary>
        public bool Equals(FlowStageKey other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        /// <summary>
        /// 仅当对象也是阶段键时，按名称比较是否相等。
        /// </summary>
        public override bool Equals(object obj)
        {
            return obj is FlowStageKey other && Equals(other);
        }

        /// <summary>
        /// 按序号比较规则计算名称哈希；默认键返回零。
        /// </summary>
        public override int GetHashCode()
        {
            return Value != null ? StringComparer.Ordinal.GetHashCode(Value) : 0;
        }

        /// <summary>
        /// 返回原始阶段名称；默认键可能返回空引用。
        /// </summary>
        public override string ToString()
        {
            return Value;
        }

        /// <summary>
        /// 名称按序号相等时返回真。
        /// </summary>
        public static bool operator ==(FlowStageKey left, FlowStageKey right) => left.Equals(right);
        /// <summary>
        /// 名称按序号不等时返回真。
        /// </summary>
        public static bool operator !=(FlowStageKey left, FlowStageKey right) => !left.Equals(right);
    }
}
