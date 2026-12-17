using System;
using AbilityKit.Ability.Host;

namespace AbilityKit.Core.Recording.FrameRecord
{
    /// <summary>
    /// 接收帧记录的输入、哈希和快照，调用方应释放写入器以完成写入。
    /// </summary>
    public interface IFrameRecordWriter : IDisposable
    {
        /// <summary>
        /// 追加单条玩家输入；负载持有方式由实现决定。
        /// </summary>
        void Append(in PlayerInputCommand cmd);

        /// <summary>
        /// 追加指定帧的状态哈希及采样版本。
        /// </summary>
        void AppendStateHash(int frame, int version, uint hash);

        /// <summary>
        /// 追加指定帧的快照操作码及二进制负载。
        /// </summary>
        void AppendSnapshot(int frame, int opCode, byte[] payload);
    }
}
