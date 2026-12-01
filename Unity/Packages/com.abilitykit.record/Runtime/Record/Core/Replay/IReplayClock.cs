using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 将离线回放的时间增量转换为可消费的录制帧，不驱动模拟。
    /// </summary>
    public interface IReplayClock
    {
        /// <summary>
        /// 获取已消费或重置到的当前位置。
        /// </summary>
        FrameIndex CurrentFrame { get; }

        /// <summary>
        /// 获取或设置回放时间输入的倍率。
        /// </summary>
        float Speed { get; set; }

        /// <summary>
        /// 将回放位置设为指定帧并清空待消费的时间。
        /// </summary>
        void Reset(FrameIndex startFrame);

        /// <summary>
        /// 加入本次输入的秒数并尝试消费一帧；调用方传零时只尝试消费已有余量。
        /// </summary>
        bool TryConsume(float deltaTime, out FrameIndex nextFrame);
    }
}
