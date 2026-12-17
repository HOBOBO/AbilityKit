using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 保存一次帧定位请求，不直接移动时钟。
    /// </summary>
    public readonly struct SeekRequest
    {
        /// <summary>
        /// 目标帧号或相对位移，由定位模式解释。
        /// </summary>
        public readonly FrameIndex Frame;
        /// <summary>
        /// 指定如何解释帧参数。
        /// </summary>
        public readonly SeekMode Mode;

        /// <summary>
        /// 保存调用方提供的帧参数和模式，不验证或执行定位。
        /// </summary>
        public SeekRequest(FrameIndex frame, SeekMode mode)
        {
            Frame = frame;
            Mode = mode;
        }
    }

    /// <summary>
    /// 区分按目标帧定位和按帧位移定位。
    /// </summary>
    public enum SeekMode
    {
        /// <summary>
        /// 将帧参数解释为绝对目标帧。
        /// </summary>
        Absolute = 0,
        /// <summary>
        /// 将帧参数解释为相对当前参考帧的位移。
        /// </summary>
        Relative = 1,
    }
}
