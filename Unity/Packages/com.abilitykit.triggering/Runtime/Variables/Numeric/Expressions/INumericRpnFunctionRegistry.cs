namespace AbilityKit.Triggering.Variables.Numeric.Expression
{
    /// <summary>
    /// 为表达式求值提供按名称访问的函数集合。
    /// </summary>
    public interface INumericRpnFunctionRegistry
    {
        /// <summary>
        /// 查找指定名称的函数；缺失时返回 false，不隐式注册。
        /// </summary>
        bool TryGet(string name, out INumericRpnFunction function);
    }
}
