namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 定义录制容器与字节表示之间的转换契约，不负责读写文件。
    /// </summary>
    public interface IRecordContainerSerializer
    {
        /// <summary>
        /// 对容器及其轨道、事件进行编码。
        /// </summary>
        byte[] Serialize(RecordContainer container);

        /// <summary>
        /// 从字节表示重建容器；空输入及错误的处理由实现决定。
        /// </summary>
        RecordContainer Deserialize(byte[] data);
    }
}
