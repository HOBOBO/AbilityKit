using System;

namespace AbilityKit.Triggering.Variables.Numeric.Expression
{
    /// <summary>
    /// 同时保留表达式原文与后缀令牌顺序；不包含求值状态。
    /// </summary>
    public sealed class NumericRpnProgram
    {
        /// <summary>
        /// 保存源码和令牌数组引用；调用方构造后不应修改数组。
        /// </summary>
        public NumericRpnProgram(string expr, NumericRpnToken[] tokens)
        {
            Expr = expr ?? throw new ArgumentNullException(nameof(expr));
            Tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
        }

        /// <summary>
        /// 用于诊断的源表达式文本，不参与令牌求值。
        /// </summary>
        public string Expr { get; }
        /// <summary>
        /// 按后缀求值顺序排列的令牌；访问不会复制数组。
        /// </summary>
        public NumericRpnToken[] Tokens { get; }
    }
}
