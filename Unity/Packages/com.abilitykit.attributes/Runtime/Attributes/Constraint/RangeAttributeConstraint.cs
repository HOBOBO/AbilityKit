using System;

using AbilityKit.Attributes.Core;

namespace AbilityKit.Attributes.Constraint
{
    /// <summary>
    /// 将有限值限制在包含端点的区间，非有限值统一返回零。
    /// </summary>
    public sealed class RangeAttributeConstraint : IAttributeConstraint
    {
        private readonly float _min;
        private readonly float _max;

        /// <summary>
        /// 保存范围上下限；构造时不检查顺序，有限值求值时才由裁剪操作校验。
        /// </summary>
        public RangeAttributeConstraint(float min, float max)
        {
            _min = min;
            _max = max;
        }

        /// <summary>
        /// 忽略属性标识并将有限值裁剪到区间；非数值和正负无穷直接返回零。
        /// </summary>
        public float Apply(AttributeId id, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
            return System.Math.Clamp(value, _min, _max);
        }
    }
}
