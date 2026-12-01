using System;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 使用事件参数和执行上下文解析计划动作中的 <see cref="NumericValueRef"/>。
    /// </summary>
    public static class NumericValueRefResolver
    {
        /// <summary>
        /// 尝试解析数值引用，并对成功取得的值应用引用声明的数值策略。
        /// </summary>
        /// <returns>取得原值或使用可选回退值时为真；无法解析且不能回退时为假，输出为零。</returns>
        public static bool TryResolve<TArgs, TCtx>(in NumericValueRef valueRef, in TArgs args, in ExecCtx<TCtx> ctx, out double value)
        {
            return ActionSchemaRegistry.TryResolveNumericRef(in valueRef, in args, in ctx, out value);
        }

        /// <summary>
        /// 取得解析并应用数值策略后的值。
        /// </summary>
        /// <exception cref="InvalidOperationException">引用无法解析且不能回退。</exception>
        public static double Resolve<TArgs, TCtx>(in NumericValueRef valueRef, in TArgs args, in ExecCtx<TCtx> ctx)
        {
            if (TryResolve(in valueRef, in args, in ctx, out var value))
                return value;

            throw new InvalidOperationException($"Failed to resolve numeric value reference: {Describe(in valueRef)}");
        }

        private static string Describe(in NumericValueRef valueRef)
        {
            return valueRef.Kind switch
            {
                ENumericValueRefKind.Const => $"kind=Const const={valueRef.ConstValue}",
                ENumericValueRefKind.Blackboard => $"kind=Blackboard boardId={valueRef.BoardId} keyId={valueRef.KeyId} required={valueRef.Required} fallback={valueRef.HasFallback}:{valueRef.FallbackValue}",
                ENumericValueRefKind.PayloadField => $"kind=PayloadField fieldId={valueRef.FieldId} required={valueRef.Required} fallback={valueRef.HasFallback}:{valueRef.FallbackValue}",
                ENumericValueRefKind.Var => $"kind=Var domain={valueRef.DomainId} key={valueRef.Key} required={valueRef.Required} fallback={valueRef.HasFallback}:{valueRef.FallbackValue}",
                ENumericValueRefKind.Expr => $"kind=Expr expr={valueRef.ExprText} required={valueRef.Required} fallback={valueRef.HasFallback}:{valueRef.FallbackValue}",
                _ => $"kind={(int)valueRef.Kind} required={valueRef.Required} fallback={valueRef.HasFallback}:{valueRef.FallbackValue}"
            };
        }
    }
}
