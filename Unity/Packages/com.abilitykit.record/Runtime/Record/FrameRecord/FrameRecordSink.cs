using System;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Recording.Core;

namespace AbilityKit.Core.Recording.FrameRecord
{
    /// <summary>
    /// 将录制接收端的操作转发到文件写入器，持有其释放入口。
    /// </summary>
    public sealed class FrameRecordSink : IFrameRecordSink
    {
        private readonly IFrameRecordWriter _writer;

        /// <summary>
        /// 保存写入器引用；传入空引用时，写入和释放均为空操作。
        /// </summary>
        public FrameRecordSink(IFrameRecordWriter writer)
        {
            _writer = writer;
        }

        /// <summary>
        /// 将原始输入命令转交给写入器，不自行复制负载。
        /// </summary>
        public void AppendInput(in PlayerInputCommand cmd)
        {
            _writer?.Append(in cmd);
        }

        /// <summary>
        /// 将帧号、版本和哈希原值转交给写入器。
        /// </summary>
        public void AppendStateHash(int frame, int version, uint hash)
        {
            _writer?.AppendStateHash(frame, version, hash);
        }

        /// <summary>
        /// 将原始快照负载转交给写入器，不自行复制字节。
        /// </summary>
        public void AppendSnapshot(int frame, int opCode, byte[] payload)
        {
            _writer?.AppendSnapshot(frame, opCode, payload);
        }

        /// <summary>
        /// 将释放请求转发给写入器；本适配器不单独保证幂等或屏蔽异常。
        /// </summary>
        public void Dispose()
        {
            _writer?.Dispose();
        }
    }
}
