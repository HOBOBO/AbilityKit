using AbilityKit.Ability.Host.Framework;

namespace AbilityKit.Ability.Host.Builder.Components
{
    /// <summary>
    /// 为宿主提供可启停的时间步进驱动，不定义权威帧或快照确认时钟。
    /// </summary>
    public interface ITimeDriver
    {
        /// <summary>
        /// 为后续步进绑定宿主及它实际使用的回调选项。
        /// </summary>
        void Attach(HostRuntime runtime, HostRuntimeOptions options);

        /// <summary>
        /// 解除宿主绑定；停止时是否等待在途步进取决于实现。
        /// </summary>
        void Detach();

        /// <summary>
        /// 驱动器当前是否启用；不能据此判定所有在途步进均已退出。
        /// </summary>
        bool IsRunning { get; }

        /// <summary>
        /// 尝试开始驱动已绑定的宿主，启动条件由实现决定。
        /// </summary>
        void Start();

        /// <summary>
        /// 请求停止后续步进；是否等待已经开始的回调由实现决定。
        /// </summary>
        void Stop();

        /// <summary>
        /// 请求的逻辑步进频率，单位为每秒步数；运行中何时生效由实现决定。
        /// </summary>
        int FrameRate { get; set; }
    }
}
