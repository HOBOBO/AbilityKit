namespace AbilityKit.Triggering.Variables.Numeric.Expression
{
    /// <summary>
    /// 共享默认函数集合的入口，供未提供专用注册表的表达式路径使用。
    /// </summary>
    public sealed class DefaultNumericRpnFunctionRegistry : INumericRpnFunctionRegistry
    {
        /// <summary>
        /// 共享的内置函数查找入口。
        /// </summary>
        public static readonly DefaultNumericRpnFunctionRegistry Instance = new DefaultNumericRpnFunctionRegistry();

        private readonly NumericRpnFunctionRegistry _inner;

        private DefaultNumericRpnFunctionRegistry()
        {
            _inner = DefaultNumericRpnFunctions.CreateRegistry();
        }

        /// <summary>
        /// 查找指定名称的函数；缺失时返回 false，不隐式注册。
        /// </summary>
        public bool TryGet(string name, out INumericRpnFunction function)
        {
            return _inner.TryGet(name, out function);
        }
    }
}
