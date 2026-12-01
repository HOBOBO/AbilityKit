#nullable enable

using System;

namespace AbilityKit.Compute.UnityJobs
{
    /// <summary>
    /// 标识构建器及其生成计划中的节点；默认值和其他计划的标识不能用于调度。
    /// </summary>
    /// <remarks>
    /// 相等比较和哈希仍只使用节点下标，不能用于判断标识是否属于同一计划。
    /// </remarks>
    public readonly struct UnityJobNodeId : IEquatable<UnityJobNodeId>
    {
        private readonly long _planIdentity;

        internal UnityJobNodeId(long planIdentity, int value)
        {
            _planIdentity = planIdentity;
            Value = value;
        }

        internal int Value { get; }

        internal bool BelongsTo(long planIdentity) => _planIdentity == planIdentity;

        /// <summary>
        /// 比较两个标识的节点下标，不比较计划身份。
        /// </summary>
        public bool Equals(UnityJobNodeId other) => Value == other.Value;

        /// <summary>
        /// 判断指定对象是否为同下标的节点标识。
        /// </summary>
        public override bool Equals(object? obj) => obj is UnityJobNodeId other && Equals(other);

        /// <summary>
        /// 返回由节点下标决定的哈希值。
        /// </summary>
        public override int GetHashCode() => Value;

        /// <summary>
        /// 返回包含节点下标的诊断文本。
        /// </summary>
        public override string ToString() => "JobNode(" + Value + ")";
    }
}
