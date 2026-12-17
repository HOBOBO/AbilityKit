namespace AbilityKit.BehaviorTree.Definition
{
    /// <summary>
    /// 标记节点配置与黑板支持的值类型。
    /// </summary>
    public enum ValueType
    {
        /// <summary>
        /// 布尔值。
        /// </summary>
        Bool = 0,
        /// <summary>
        /// 有符号六十四位整数。
        /// </summary>
        Int64 = 1,
        /// <summary>
        /// 使用原始整数编码保存的定点数。
        /// </summary>
        Fixed64 = 2,
        /// <summary>
        /// 字符串。
        /// </summary>
        String = 3,
    }
}
