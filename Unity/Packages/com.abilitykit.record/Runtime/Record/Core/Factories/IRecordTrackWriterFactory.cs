namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 定义结合录制配置取得轨道写入器的入口。
    /// </summary>
    public interface IRecordTrackWriterFactory
    {
        /// <summary>
        /// 尝试取得指定轨道的写入器；是否可创建缺失轨道由实现决定。
        /// </summary>
        bool TryCreateWriter(RecordContainer container, RecordTrackId trackId, RecordProfile profile, out IEventTrackWriter writer);
    }
}
