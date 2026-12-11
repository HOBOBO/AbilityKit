namespace AbilityKit.Triggering.Payload
{
    /// <summary>
    /// 为指定事件参数类型提供双精度字段读取。
    /// </summary>
    public interface IPayloadDoubleAccessor<TArgs>
    {
        /// <summary>
        /// 从当前载荷尝试读取指定字段；不可读取时返回 false。
        /// </summary>
        bool TryGet(in TArgs args, int fieldId, out double value);
    }
}
