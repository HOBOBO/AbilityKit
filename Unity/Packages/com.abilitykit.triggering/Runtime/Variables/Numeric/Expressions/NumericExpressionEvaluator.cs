using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Triggering.Variables.Numeric.Expression
{
    /// <summary>
    /// 将执行上下文的变量域与函数表接到逆波兰求值器。
    /// </summary>
    public static class NumericExpressionEvaluator
    {
        /// <summary>
        /// 以本次上下文解析操作数和函数；不能完成求值时返回 false。
        /// </summary>
        public static bool TryEvaluate<TCtx>(in AbilityKit.Triggering.Runtime.ExecCtx<TCtx> ctx, NumericRpnProgram program, out double value)
        {
            var localCtx = ctx;
            return NumericRpnTokenEvaluator.TryEvaluate(
                program,
                (string domainId, string key, out double resolved) => localCtx.TryGetNumericVar(domainId, key, out resolved),
                localCtx.NumericFunctions ?? DefaultNumericRpnFunctionRegistry.Instance,
                out value);
        }
    }
}
