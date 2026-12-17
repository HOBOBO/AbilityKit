using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 定义回放的播放状态、帧定位与时间推进入口。
    /// </summary>
    public interface IReplayController
    {
        /// <summary>
        /// 指示控制器是否处于播放状态。
        /// </summary>
        bool IsPlaying { get; }

        /// <summary>
        /// 开启或恢复播放。
        /// </summary>
        void Play();
        /// <summary>
        /// 暂停播放。
        /// </summary>
        void Pause();

        /// <summary>
        /// 将回放位置移到起点。
        /// </summary>
        void SeekToStart();
        /// <summary>
        /// 定位到指定帧；是否恢复世界状态由实现定义。
        /// </summary>
        void SeekToFrame(FrameIndex frame);

        /// <summary>
        /// 按秒数推进回放；一次调用可消费多个逻辑帧。
        /// </summary>
        void Tick(float deltaTime);
    }
}
