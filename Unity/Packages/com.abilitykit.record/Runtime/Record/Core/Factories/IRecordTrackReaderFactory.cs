namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 定义从录制容器按标识取得事件读取器的入口。
    /// </summary>
    public interface IRecordTrackReaderFactory
    {
        /// <summary>
        /// 尝试取得指定轨道的读取器；返回假时不应使用输出参数。
        /// </summary>
        bool TryCreateReader(RecordContainer container, RecordTrackId trackId, out IEventTrackReader reader);
    }
}
