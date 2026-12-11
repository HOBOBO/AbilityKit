using AbilityKit.Triggering.Runtime.Config.Values;

namespace AbilityKit.Triggering.Runtime.Config.Predicates
{
    /// <summary>
    /// 条件配置接口（静态配置数据）
    /// </summary>
    public interface IPredicateConfig
    {
        /// <summary>
        /// 选择使用函数、表达式或其他条件转换路径。
        /// </summary>
        EPredicateKind Kind { get; }
        /// <summary>
        /// 区分缺省条件与仍需构造并求值的条件。
        /// </summary>
        bool IsEmpty { get; }
    }
}
