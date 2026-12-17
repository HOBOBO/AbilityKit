using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 关联远端帧号和该帧的玩家输入；结构体只读不意味着输入数组不可变。
    /// </summary>
    public readonly struct RemoteInputFrame
    {
        /// <summary>
        /// 保存帧号和传入的输入数组引用，不复制数组或重排元素。
        /// </summary>
        public RemoteInputFrame(FrameIndex frame, PlayerInputCommand[] commands)
        {
            Frame = frame;
            Commands = commands;
        }

        /// <summary>
        /// 获取输入归属的远端帧号。
        /// </summary>
        public FrameIndex Frame { get; }

        /// <summary>
        /// 获取原输入数组；默认结构体不包含数组。
        /// </summary>
        public PlayerInputCommand[] Commands { get; }
    }
}
