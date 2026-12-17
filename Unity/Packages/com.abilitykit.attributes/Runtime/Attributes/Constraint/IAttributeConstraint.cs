using AbilityKit.Attributes.Core;

namespace AbilityKit.Attributes.Constraint
{
    /// <summary>
    /// 定义公式求值后对单个属性结果施加的限制。
    /// </summary>
    public interface IAttributeConstraint
    {
        /// <summary>
        /// 接收目标属性标识和公式结果，返回最终用于缓存的属性值。
        /// </summary>
        float Apply(AttributeId id, float value);
    }
}
