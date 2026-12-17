using System;
using AbilityKit.Ability.Host;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 按传入顺序把帧记录分发到多个接收端；不隔离子端异常，也不回滚已完成的写入。
    /// </summary>
    public sealed class CompositeFrameRecordSink : IFrameRecordSink
    {
        private readonly IFrameRecordSink[] _sinks;

        /// <summary>
        /// 保存接收端数组引用，不复制；空数组引用及空子端在操作时跳过。
        /// </summary>
        public CompositeFrameRecordSink(params IFrameRecordSink[] sinks)
        {
            _sinks = sinks;
        }

        /// <summary>
        /// 按顺序向各非空接收端提交同一输入命令。
        /// </summary>
        public void AppendInput(in PlayerInputCommand cmd)
        {
            if (_sinks == null) return;
            for (int i = 0; i < _sinks.Length; i++)
            {
                _sinks[i]?.AppendInput(in cmd);
            }
        }

        /// <summary>
        /// 按顺序向各非空接收端转发帧号、版本和哈希值。
        /// </summary>
        public void AppendStateHash(int frame, int version, uint hash)
        {
            if (_sinks == null) return;
            for (int i = 0; i < _sinks.Length; i++)
            {
                _sinks[i]?.AppendStateHash(frame, version, hash);
            }
        }

        /// <summary>
        /// 按顺序转发同一快照及字节数组，不为各子端创建副本。
        /// </summary>
        public void AppendSnapshot(int frame, int opCode, byte[] payload)
        {
            if (_sinks == null) return;
            for (int i = 0; i < _sinks.Length; i++)
            {
                _sinks[i]?.AppendSnapshot(frame, opCode, payload);
            }
        }

        /// <summary>
        /// 按顺序释放接收端；某个接收端抛出时停止，重复调用会再次尝试转发释放。
        /// </summary>
        public void Dispose()
        {
            if (_sinks == null) return;
            for (int i = 0; i < _sinks.Length; i++)
            {
                _sinks[i]?.Dispose();
            }
        }
    }
}
