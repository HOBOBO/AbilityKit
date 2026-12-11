using System;

namespace AbilityKit.Triggering.Runtime.Config.Values
{
    /// <summary>
    /// 数值引用配置实现（静态配置数据）
    /// </summary>
    [Serializable]
    public struct ValueRefConfig : IValueRefConfig
    {
        /// <summary>
        /// 决定读取当前配置的哪组来源字段。
        /// </summary>
        public EValueRefKind Kind { get; set; }
        /// <summary>
        /// 来源为常量时使用的数值。
        /// </summary>
        public double ConstValue { get; set; }
        /// <summary>
        /// 黑板来源的板标识；其他来源可能复用该数值字段。
        /// </summary>
        public int BlackboardId { get; set; }
        /// <summary>
        /// 黑板键或变量键的配置文本，实际含义由来源类别确定。
        /// </summary>
        public string BlackboardKey { get; set; }
        /// <summary>
        /// 载荷来源的字段标识，也可保存上下文字段索引。
        /// </summary>
        public int PayloadFieldId { get; set; }
        /// <summary>
        /// 变量来源的解析域标识。
        /// </summary>
        public string DomainId { get; set; }
        /// <summary>
        /// 表达式来源的原始文本，配置本身不编译表达式。
        /// </summary>
        public string ExprText { get; set; }

        /// <summary>
        /// 直接封装数字常量，不通过黑板或载荷取值。
        /// </summary>
        public static ValueRefConfig Const(double value) => new ValueRefConfig
        {
            Kind = EValueRefKind.Const,
            ConstValue = value
        };

        /// <summary>
        /// 保存黑板标识与键，执行时再解析实例和值。
        /// </summary>
        public static ValueRefConfig Blackboard(int boardId, string key) => new ValueRefConfig
        {
            Kind = EValueRefKind.Blackboard,
            BlackboardId = boardId,
            BlackboardKey = key
        };

        /// <summary>
        /// 指定从当前事件载荷读取的字段。
        /// </summary>
        public static ValueRefConfig PayloadField(int fieldId) => new ValueRefConfig
        {
            Kind = EValueRefKind.PayloadField,
            PayloadFieldId = fieldId
        };

        /// <summary>
        /// 将变量域和键保存为执行期引用。
        /// </summary>
        public static ValueRefConfig Var(string domainId, string key) => new ValueRefConfig
        {
            Kind = EValueRefKind.Var,
            DomainId = domainId,
            BlackboardKey = key
        };

        /// <summary>
        /// 保存待编译或求值的表达式文本。
        /// </summary>
        public static ValueRefConfig Expr(string expr) => new ValueRefConfig
        {
            Kind = EValueRefKind.Expr,
            ExprText = expr
        };

        /// <summary>
        /// 保存执行上下文字段的索引引用。
        /// </summary>
        public static ValueRefConfig ContextField(int fieldIndex) => new ValueRefConfig
        {
            Kind = EValueRefKind.ContextField,
            PayloadFieldId = fieldIndex
        };

        /// <summary>
        /// 识别没有指定额外来源的默认配置；不能据此判断运行时读取成功。
        /// </summary>
        public bool IsEmpty => Kind == EValueRefKind.Const && ConstValue == 0 && string.IsNullOrEmpty(ExprText);
    }
}
