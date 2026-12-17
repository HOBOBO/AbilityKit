using System;
using AbilityKit.Ability.Host;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 接收帧记录的输入、哈希采样和快照；资源及落盘时机由实现决定。
    /// </summary>
    public interface IFrameRecordSink : IDisposable
    {
        /// <summary>
        /// 记录带帧号的玩家输入命令。
        /// </summary>
        void AppendInput(in PlayerInputCommand cmd);

        /// <summary>
        /// 记录指定帧、版本的状态哈希采样值。
        /// </summary>
        void AppendStateHash(int frame, int version, uint hash);

        /// <summary>
        /// 记录指定帧的快照操作码与二进制负载。
        /// </summary>
        void AppendSnapshot(int frame, int opCode, byte[] payload);
    }
}
