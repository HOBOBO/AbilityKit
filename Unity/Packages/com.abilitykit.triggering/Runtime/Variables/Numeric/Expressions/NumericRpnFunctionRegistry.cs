using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Variables.Numeric.Expression
{
    /// <summary>
    /// 保存宿主装配的表达式函数，并以名称查找。
    /// </summary>
    public sealed class NumericRpnFunctionRegistry : INumericRpnFunctionRegistry
    {
        private readonly Dictionary<string, INumericRpnFunction> _functions;

        /// <summary>
        /// 创建空函数表；需要内置函数时使用相应的默认装配入口。
        /// </summary>
        public NumericRpnFunctionRegistry()
        {
            _functions = new Dictionary<string, INumericRpnFunction>(StringComparer.Ordinal);
        }

        /// <summary>
        /// 查找指定名称的函数；缺失时返回 false，不隐式注册。
        /// </summary>
        public bool TryGet(string name, out INumericRpnFunction function)
        {
            if (name == null)
            {
                function = null;
                return false;
            }

            return _functions.TryGetValue(name, out function);
        }

        /// <summary>
        /// 使用函数自身的名称登记函数对象，不执行函数。
        /// </summary>
        public void Register(INumericRpnFunction function)
        {
            if (function == null) throw new ArgumentNullException(nameof(function));
            if (string.IsNullOrEmpty(function.Name)) throw new ArgumentException("function.Name is null or empty", nameof(function));

            _functions[function.Name] = function;
        }
    }
}
