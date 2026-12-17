using AbilityKit.Ability.Host;

namespace AbilityKit.Core.Recording.FrameRecord
{
    /// <summary>
    /// 定义帧记录文件对应格式的写入器创建和读取契约。
    /// </summary>
    public interface IFrameRecordCodec
    {
        /// <summary>
        /// 为指定输出路径与元数据创建写入器；何时创建文件由格式决定。
        /// </summary>
        IFrameRecordWriter CreateWriter(string outputPath, FrameRecordMeta meta);

        /// <summary>
        /// 将指定路径上的文件读取为统一记录模型；由各格式决定支持的文件版本。
        /// </summary>
        FrameRecordFile Load(string path);
    }
}
