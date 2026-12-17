using System;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 定义录制容器、轨道读写访问及会话序列化入口。
    /// </summary>
    public interface IRecordSession : IDisposable
    {
        /// <summary>
        /// 返回此会话使用的录制配置。
        /// </summary>
        RecordProfile Profile { get; }

        /// <summary>
        /// 返回当前会话的录制容器。
        /// </summary>
        RecordContainer Container { get; }

        /// <summary>
        /// 尝试获取指定轨道的写入器。
        /// </summary>
        bool TryGetWriter(RecordTrackId trackId, out IEventTrackWriter writer);

        /// <summary>
        /// 尝试获取指定轨道的读取器。
        /// </summary>
        bool TryGetReader(RecordTrackId trackId, out IEventTrackReader reader);

        /// <summary>
        /// 将当前容器编码为字节数据。
        /// </summary>
        byte[] Serialize();

        /// <summary>
        /// 尝试从字节加载容器；返回假不等于屏蔽反序列化异常。
        /// </summary>
        bool TryLoad(byte[] data);
    }
}
