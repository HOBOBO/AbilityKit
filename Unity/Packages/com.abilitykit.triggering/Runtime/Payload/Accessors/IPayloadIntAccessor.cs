namespace AbilityKit.Triggering.Payload
{
    /// <summary>
    /// 为指定事件参数类型提供整数字段读取。
    /// </summary>
    public interface IPayloadIntAccessor<TArgs>
    {
        /// <summary>
        /// 从指定载荷取得字段的整数值；缺失时返回 false。
        /// </summary>
        bool TryGet(in TArgs args, int fieldId, out int value);
    }
}
