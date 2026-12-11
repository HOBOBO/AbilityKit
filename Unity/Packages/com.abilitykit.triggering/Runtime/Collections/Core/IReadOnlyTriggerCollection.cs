namespace AbilityKit.Triggering.Collections
{
    /// <summary>
    /// 为执行节点和扩展代码提供按索引读取集合的契约，不允许通过该接口修改集合。
    /// </summary>
    public interface IReadOnlyTriggerCollection
    {
        /// <summary>
        /// 当前可读取的元素数；有效索引从零开始且小于该值。
        /// </summary>
        int Count { get; }
        /// <summary>
        /// 集合内元素共同使用的值槽类别。
        /// </summary>
        TriggerCollectionValueKind ValueKind { get; }
        /// <summary>
        /// 宿主用于识别元素业务类型的可选标识，不改变基础值槽。
        /// </summary>
        string ElementTypeId { get; }
        /// <summary>
        /// 读取指定索引的元素；越界时返回 false 和默认值，不抛索引异常。
        /// </summary>
        bool TryGetValue(int index, out TriggerCollectionValue value);
    }
}
