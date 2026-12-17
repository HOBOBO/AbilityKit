namespace AbilityKit.Core.Recording.FrameRecord
{
    /// <summary>
    /// 为帧记录提供 JSON 文件读写入口。
    /// </summary>
    public sealed class FrameRecordJsonCodec : IFrameRecordCodec
    {
        /// <summary>
        /// 创建将负载转换为 Base64、在释放时落盘的 JSON 写入器。
        /// </summary>
        public IFrameRecordWriter CreateWriter(string outputPath, FrameRecordMeta meta)
        {
            return new FrameRecordJsonWriter(outputPath, meta);
        }

        /// <summary>
        /// 以 JSON 格式读取记录，不自动切换到其他格式。
        /// </summary>
        public FrameRecordFile Load(string path)
        {
            return FrameRecordJsonReader.Load(path);
        }
    }
}
