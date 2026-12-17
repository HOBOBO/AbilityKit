using AbilityKit.Core.Recording.FrameRecord;

namespace AbilityKit.Record.MemoryPack
{
    /// <summary>
    /// 提供将 MemoryPack 帧记录格式安装为进程级覆盖项的装配入口。
    /// </summary>
    public static class FrameRecordMemoryPackCodecInstaller
    {
        /// <summary>
        /// 替换当前帧记录编解码器，不探测反射序列化入口是否可用，也不影响已创建的写入器。
        /// </summary>
        public static void InstallAsCurrent()
        {
            FrameRecordCodecs.Current = new FrameRecordMemoryPackCodec();
        }
    }
}
