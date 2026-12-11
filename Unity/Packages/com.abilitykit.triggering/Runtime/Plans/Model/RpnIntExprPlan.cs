using System;

namespace AbilityKit.Triggering.Runtime.Plan
{
    /// <summary>
    /// 表示后缀数值计划的压栈或二元运算指令。
    /// </summary>
    public enum ERpnNumericNodeKind : byte
    {
        /// <summary>
        /// 解析数值引用并压栈。
        /// </summary>
        Push = 0,
        /// <summary>
        /// 弹出两个值并压入其和。
        /// </summary>
        Add = 1,
        /// <summary>
        /// 按操作数顺序相减并压回结果。
        /// </summary>
        Sub = 2,
        /// <summary>
        /// 弹出两个值并压入乘积。
        /// </summary>
        Mul = 3,
        /// <summary>
        /// 按操作数顺序相除并压回结果。
        /// </summary>
        Div = 4,
    }

    /// <summary>
    /// 保存一个后缀指令；压栈指令另携带数值来源。
    /// </summary>
    public readonly struct RpnNumericNode
    {
        /// <summary>
        /// 指定节点对应的栈操作。
        /// </summary>
        public readonly ERpnNumericNodeKind Kind;
        /// <summary>
        /// 仅压栈节点需要解析的数值来源。
        /// </summary>
        public readonly NumericValueRef Value;

        private RpnNumericNode(ERpnNumericNodeKind kind, NumericValueRef value)
        {
            Kind = kind;
            Value = value;
        }

        /// <summary>
        /// 创建从引用取值并压栈的指令。
        /// </summary>
        public static RpnNumericNode Push(NumericValueRef value) => new RpnNumericNode(ERpnNumericNodeKind.Push, value);
        /// <summary>
        /// 创建二元加法指令。
        /// </summary>
        public static RpnNumericNode Add() => new RpnNumericNode(ERpnNumericNodeKind.Add, default);
        /// <summary>
        /// 创建二元减法指令。
        /// </summary>
        public static RpnNumericNode Sub() => new RpnNumericNode(ERpnNumericNodeKind.Sub, default);
        /// <summary>
        /// 创建二元乘法指令。
        /// </summary>
        public static RpnNumericNode Mul() => new RpnNumericNode(ERpnNumericNodeKind.Mul, default);
        /// <summary>
        /// 创建二元除法指令。
        /// </summary>
        public static RpnNumericNode Div() => new RpnNumericNode(ERpnNumericNodeKind.Div, default);
    }

    /// <summary>
    /// 保存数值后缀表达式的源码或编译节点，不保存执行结果。
    /// </summary>
    public readonly struct RpnNumericExprPlan
    {
        /// <summary>
        /// 用于识别表达式文本格式的语言标识。
        /// </summary>
        public readonly string ExprLang;
        /// <summary>
        /// 待解析计划保留的文本。
        /// </summary>
        public readonly string ExprText;
        /// <summary>
        /// 编译后的指令序列；未编译时为空引用。
        /// </summary>
        public readonly RpnNumericNode[] Nodes;

        /// <summary>
        /// 判断是否已有节点数组，不保证数组中的指令合法。
        /// </summary>
        public bool IsCompiled => Nodes != null;

        /// <summary>
        /// 按重载保存待解析文本或已经构造的节点序列，不执行表达式。
        /// </summary>
        public RpnNumericExprPlan(string exprLang, string exprText)
        {
            ExprLang = exprLang;
            ExprText = exprText;
            Nodes = null;
        }

        /// <summary>
        /// 按重载保存待解析文本或已经构造的节点序列，不执行表达式。
        /// </summary>
        public RpnNumericExprPlan(string exprLang, RpnNumericNode[] nodes)
        {
            ExprLang = exprLang;
            ExprText = null;
            Nodes = nodes;
        }
    }
}
