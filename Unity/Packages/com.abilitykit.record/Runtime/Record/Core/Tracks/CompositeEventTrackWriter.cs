using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 将同一事件按顺序提交给多个轨道写入器，不提供事务或异常隔离。
    /// </summary>
    public sealed class CompositeEventTrackWriter : IEventTrackWriter
    {
        private readonly IEventTrackWriter[] _writers;

        /// <summary>
        /// 保存写入器数组引用，不复制；空数组引用及空子项在写入时跳过。
        /// </summary>
        public CompositeEventTrackWriter(params IEventTrackWriter[] writers)
        {
            _writers = writers;
        }

        /// <summary>
        /// 转发原始负载引用；某个写入器抛出时停止后续写入。
        /// </summary>
        public void Append(FrameIndex frame, RecordEventType eventType, byte[] payload)
        {
            if (_writers == null) return;
            for (int i = 0; i < _writers.Length; i++)
            {
                _writers[i]?.Append(frame, eventType, payload);
            }
        }
    }
}
