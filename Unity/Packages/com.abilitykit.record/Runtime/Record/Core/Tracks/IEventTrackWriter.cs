using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 定义按帧向轨道写入类型化二进制事件的入口。
    /// </summary>
    public interface IEventTrackWriter
    {
        /// <summary>
        /// 追加帧号、事件类型和负载；调用方不能假定实现会复制负载数组。
        /// </summary>
        void Append(FrameIndex frame, RecordEventType eventType, byte[] payload);
    }
}
