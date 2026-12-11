namespace AbilityKit.Triggering.Runtime.Config.Values
{
    /// <summary>
    /// 数值引用配置（静态配置数据，支持网络传输）
    /// 描述如何获取一个数值，而不是数值本身
    /// </summary>
    public interface IValueRefConfig
    {
        /// <summary>
        /// 决定读取当前配置的哪组来源字段。
        /// </summary>
        EValueRefKind Kind { get; }
        /// <summary>
        /// 来源为常量时使用的数值。
        /// </summary>
        double ConstValue { get; }
        /// <summary>
        /// 黑板来源的板标识；其他来源可能复用该数值字段。
        /// </summary>
        int BlackboardId { get; }
        /// <summary>
        /// 黑板键或变量键的配置文本，实际含义由来源类别确定。
        /// </summary>
        string BlackboardKey { get; }
        /// <summary>
        /// 载荷来源的字段标识，也可保存上下文字段索引。
        /// </summary>
        int PayloadFieldId { get; }
        /// <summary>
        /// 变量来源的解析域标识。
        /// </summary>
        string DomainId { get; }
        /// <summary>
        /// 表达式来源的原始文本，配置本身不编译表达式。
        /// </summary>
        string ExprText { get; }
        /// <summary>
        /// 识别没有指定额外来源的默认配置；不能据此判断运行时读取成功。
        /// </summary>
        bool IsEmpty { get; }
    }

    /// <summary>
    /// 标识配置值来源，由配置转换或求值端选择相应字段。
    /// </summary>
    public enum EValueRefKind
    {
        /// <summary>
        /// 常量值
        /// </summary>
        Const,
        /// <summary>
        /// 黑板变量引用
        /// </summary>
        Blackboard,
        /// <summary>
        /// 事件载荷字段引用
        /// </summary>
        PayloadField,
        /// <summary>
        /// 域变量引用
        /// </summary>
        Var,
        /// <summary>
        /// 表达式
        /// </summary>
        Expr,
        /// <summary>
        /// 上下文字段引用（通过索引）
        /// </summary>
        ContextField,
    }
}
