using System;
using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 保存单条轨道事件的帧号、类型和二进制负载引用。
    /// </summary>
    [Serializable]
    public readonly struct RecordEvent
    {
        /// <summary>
        /// 事件所属的逻辑帧。
        /// </summary>
        public readonly FrameIndex Frame;
        /// <summary>
        /// 用于选择解码器的录制事件类型。
        /// </summary>
        public readonly RecordEventType EventType;
        /// <summary>
        /// 事件负载字节；只读字段不使底层数组不可变。
        /// </summary>
        public readonly byte[] Payload;

        /// <summary>
        /// 保存帧号、类型与负载引用，不复制字节，也不校验格式。
        /// </summary>
        public RecordEvent(FrameIndex frame, RecordEventType eventType, byte[] payload)
        {
            Frame = frame;
            EventType = eventType;
            Payload = payload;
        }
    }
}
