using System;
using AbilityKit.Triggering.Variables.Numeric.Expression;

namespace AbilityKit.Triggering.Variables.Numeric
{
    /// <summary>
    /// 区分常量、可读写变量与只读表达式三种运行时值来源。
    /// </summary>
    public enum ENumericValueSourceKind : byte
    {
        /// <summary>
        /// 直接提供数值，不询问宿主。
        /// </summary>
        Const = 0,
        /// <summary>
        /// 由域和键指向宿主变量。
        /// </summary>
        Var = 1,
        /// <summary>
        /// 执行时求值的表达式文本。
        /// </summary>
        Expr = 2,
    }

    /// <summary>
    /// 以值类型承载单个运行时数值来源；只有变量来源可以提交写入。
    /// </summary>
    public readonly struct NumericValueSourceRuntime
    {
        /// <summary>
        /// 决定当前值从哪个槽读取。
        /// </summary>
        public readonly ENumericValueSourceKind Kind;
        /// <summary>
        /// 仅在常量类别下读取的标量。
        /// </summary>
        public readonly double ConstValue;
        /// <summary>
        /// 仅在变量类别下解析的域与键。
        /// </summary>
        public readonly NumericVarRef VarRef;
        /// <summary>
        /// 仅在表达式类别下编译或执行的源文本。
        /// </summary>
        public readonly string Expr;

        private NumericValueSourceRuntime(ENumericValueSourceKind kind, double constValue, NumericVarRef varRef, string expr)
        {
            Kind = kind;
            ConstValue = constValue;
            VarRef = varRef;
            Expr = expr;
        }

        /// <summary>
        /// 创建直接提供固定值的只读来源。
        /// </summary>
        public static NumericValueSourceRuntime Const(double value)
        {
            return new NumericValueSourceRuntime(ENumericValueSourceKind.Const, value, default, null);
        }

        /// <summary>
        /// 创建通过宿主变量域解析的引用。
        /// </summary>
        public static NumericValueSourceRuntime Var(string domainId, string key)
        {
            return new NumericValueSourceRuntime(ENumericValueSourceKind.Var, 0d, new NumericVarRef(domainId, key), null);
        }

        /// <summary>
        /// 保留表达式源码，构造时不运行表达式。
        /// </summary>
        public static NumericValueSourceRuntime ExprText(string expr)
        {
            return new NumericValueSourceRuntime(ENumericValueSourceKind.Expr, 0d, default, expr);
        }

        /// <summary>
        /// 按类别读取常量、解析变量或求值表达式；解析失败返回 false。
        /// </summary>
        public bool TryEvaluate<TCtx>(in AbilityKit.Triggering.Runtime.ExecCtx<TCtx> ctx, out double value)
        {
            value = 0d;
            switch (Kind)
            {
                case ENumericValueSourceKind.Const:
                    value = ConstValue;
                    return true;

                case ENumericValueSourceKind.Var:
                    return ctx.TryGetNumericVar(in VarRef, out value);

                case ENumericValueSourceKind.Expr:
                {
                    if (string.IsNullOrWhiteSpace(Expr)) return false;
                    if (!NumericExpressionCompiler.TryCompileCached(Expr, out var program) || program == null) return false;
                    return NumericExpressionEvaluator.TryEvaluate(in ctx, program, out value);
                }

                default:
                    return false;
            }
        }

        /// <summary>
        /// 仅向变量类别尝试写入，常量与表达式返回 false。
        /// </summary>
        public bool TrySet<TCtx>(in AbilityKit.Triggering.Runtime.ExecCtx<TCtx> ctx, double value)
        {
            if (Kind != ENumericValueSourceKind.Var) return false;
            return ctx.TrySetNumericVar(in VarRef, value);
        }
    }
}
