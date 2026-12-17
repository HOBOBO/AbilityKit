namespace AbilityKit.Core.Recording.FrameRecord
{
    /// <summary>
    /// 适配逐条存储的基础二进制帧记录格式，不使用压缩或分块索引。
    /// </summary>
    public sealed class FrameRecordBinaryCodec : IFrameRecordCodec
    {
        /// <summary>
        /// 创建基础二进制写入器；记录先积存在内存中，释放时落盘。
        /// </summary>
        public IFrameRecordWriter CreateWriter(string outputPath, FrameRecordMeta meta)
        {
            return new FrameRecordBinaryWriter(outputPath, meta);
        }

        /// <summary>
        /// 按基础二进制布局读取文件，不探测其他编码格式。
        /// </summary>
        public FrameRecordFile Load(string path)
        {
            return FrameRecordBinaryReader.Load(path);
        }
    }
}
