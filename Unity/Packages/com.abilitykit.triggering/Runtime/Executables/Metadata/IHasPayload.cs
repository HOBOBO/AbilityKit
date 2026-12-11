namespace AbilityKit.Triggering.Runtime.Executable
{
    /// <summary>
    /// 支持获取载荷数据的接口
    /// </summary>
    public interface IHasPayload
    {
        /// <summary>
        /// 按字段标识尝试读取双精度载荷值，无结果时返回 false。
        /// </summary>
        bool TryGetPayloadDouble(int fieldId, out double value);
        /// <summary>
        /// 按字段标识尝试读取整型载荷值，无结果时返回 false。
        /// </summary>
        bool TryGetPayloadInt(int fieldId, out int value);
        /// <summary>
        /// 按字段标识尝试读取字符串载荷值，无结果时返回 false。
        /// </summary>
        bool TryGetPayloadString(int fieldId, out string value);
    }
}
