using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 保存目标帧、玩家、操作码和命令载荷；结构体只读不代表载荷数组不可变。
    /// </summary>
    public readonly struct PlayerInputCommand
    {
        /// <summary>
        /// 命令标记的目标模拟帧，实际接纳由上层输入路线决定。
        /// </summary>
        public readonly FrameIndex Frame;
        /// <summary>
        /// 命令声明所属的玩家标识。
        /// </summary>
        public readonly PlayerId Player;
        /// <summary>
        /// 用于选择命令解释或执行入口的操作码。
        /// </summary>
        public readonly int OpCode;
        /// <summary>
        /// 原始命令载荷数组引用；跨帧保留时调用方不得原地修改或回收其内容。
        /// </summary>
        public readonly byte[] Payload;

        /// <summary>
        /// 保存命令元数据和载荷引用，不复制、解码或验证载荷。
        /// </summary>
        public PlayerInputCommand(FrameIndex frame, PlayerId player, int opCode, byte[] payload)
        {
            Frame = frame;
            Player = player;
            OpCode = opCode;
            Payload = payload;
        }
    }
}
