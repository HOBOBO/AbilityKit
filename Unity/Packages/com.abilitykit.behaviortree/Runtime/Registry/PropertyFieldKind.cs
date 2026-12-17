namespace AbilityKit.BehaviorTree.Registry
{
    /// <summary>
    /// 指定如何解释和处理节点配置字段的值。
    /// </summary>
    public enum PropertyFieldKind
    {
        /// <summary>
        /// 按声明类型直接使用的字面值。
        /// </summary>
        Literal = 0,
        /// <summary>
        /// 值表示黑板键名；展开子树时可按黑板作用域改写。
        /// </summary>
        BlackboardKeyRef = 1,
        /// <summary>
        /// 值表示有序选项列表中从零开始的整数索引。
        /// </summary>
        Enum = 2,
    }
}
