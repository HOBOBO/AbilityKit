using System;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Config;

namespace AbilityKit.Triggering.Runtime.Plan
{
    using ECompareOp = AbilityKit.Triggering.Runtime.Config.ECompareOp;

    /// <summary>
    /// 区分扁平计划的缺省条件、函数条件和节点表达式条件。
    /// </summary>
    public enum EPredicateKind : byte
    {
        /// <summary>
        /// 不需要额外的条件求值。
        /// </summary>
        None = 0,
        /// <summary>
        /// 以登记的函数和实参描述条件。
        /// </summary>
        Function = 1,
        /// <summary>
        /// 以布尔节点序列描述条件。
        /// </summary>
        Expr = 2,
    }

    /// <summary>
    /// 指定布尔程序节点执行的栈操作或取值方式。
    /// </summary>
    public enum EBoolExprNodeKind : byte
    {
        /// <summary>
        /// 产生布尔常量值。
        /// </summary>
        Const = 0,
        /// <summary>
        /// 反转一个操作数。
        /// </summary>
        Not = 1,
        /// <summary>
        /// 对两个操作数执行逻辑与。
        /// </summary>
        And = 2,
        /// <summary>
        /// 对两个操作数执行逻辑或。
        /// </summary>
        Or = 3,
        /// <summary>
        /// 解析两个数值并形成比较结果。
        /// </summary>
        CompareNumeric = 4,
        /// <summary>
        /// 用配置的函数与参数计算布尔值并入栈。
        /// </summary>
        Function = 5,
    }

    /// <summary>
    /// 一个布尔后缀表达式指令；类别决定是否读取比较、常量或函数参数。
    /// </summary>
    public readonly struct BoolExprNode
    {
        /// <summary>
        /// 节点求值时选用的指令类别。
        /// </summary>
        public readonly EBoolExprNodeKind Kind;
        /// <summary>
        /// 布尔常量节点压入结果栈的值。
        /// </summary>
        public readonly bool ConstValue;
        /// <summary>
        /// 数值比较节点使用的关系运算。
        /// </summary>
        public readonly ECompareOp CompareOp;
        /// <summary>
        /// 比较左项；函数节点可复用为第一实参。
        /// </summary>
        public readonly NumericValueRef Left;
        /// <summary>
        /// 比较右项；函数节点可复用为第二实参。
        /// </summary>
        public readonly NumericValueRef Right;
        /// <summary>
        /// 函数节点用于查询委托的标识。
        /// </summary>
        public readonly FunctionId FunctionId;
        /// <summary>
        /// 函数节点使用的位置参数个数。
        /// </summary>
        public readonly byte FunctionArity;

        private BoolExprNode(EBoolExprNodeKind kind, bool constValue, ECompareOp compareOp, NumericValueRef left, NumericValueRef right, FunctionId functionId, byte functionArity)
        {
            Kind = kind;
            ConstValue = constValue;
            CompareOp = compareOp;
            Left = left;
            Right = right;
            FunctionId = functionId;
            FunctionArity = functionArity;
        }

        /// <summary>
        /// 构造压入指定布尔常量的指令。
        /// </summary>
        public static BoolExprNode Const(bool value) => new BoolExprNode(EBoolExprNodeKind.Const, value, default, default, default, default, default);
        /// <summary>
        /// 构造一元逻辑非指令。
        /// </summary>
        public static BoolExprNode Not() => new BoolExprNode(EBoolExprNodeKind.Not, default, default, default, default, default, default);
        /// <summary>
        /// 构造二元逻辑与指令。
        /// </summary>
        public static BoolExprNode And() => new BoolExprNode(EBoolExprNodeKind.And, default, default, default, default, default, default);
        /// <summary>
        /// 构造二元逻辑或指令。
        /// </summary>
        public static BoolExprNode Or() => new BoolExprNode(EBoolExprNodeKind.Or, default, default, default, default, default, default);
        /// <summary>
        /// 构造运行时解析两项并执行比较的指令。
        /// </summary>
        public static BoolExprNode Compare(ECompareOp op, NumericValueRef left, NumericValueRef right) => new BoolExprNode(EBoolExprNodeKind.CompareNumeric, default, op, left, right, default, default);
        /// <summary>
        /// 构造函数调用指令，保留函数标识与参数引用。
        /// </summary>
        public static BoolExprNode Function(FunctionId functionId, byte arity, NumericValueRef arg0 = default, NumericValueRef arg1 = default) => new BoolExprNode(EBoolExprNodeKind.Function, default, default, arg0, arg1, functionId, arity);
    }

    /// <summary>
    /// 保存布尔表达式的后缀节点序列，不持有求值栈。
    /// </summary>
    public readonly struct PredicateExprPlan
    {
        /// <summary>
        /// 按后缀顺序排列的节点数组；不应在执行期间修改。
        /// </summary>
        public readonly BoolExprNode[] Nodes;

        /// <summary>
        /// 保存节点数组引用，不在构造时求值。
        /// </summary>
        public PredicateExprPlan(BoolExprNode[] nodes)
        {
            Nodes = nodes;
        }
    }
}
