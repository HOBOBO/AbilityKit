using AbilityKit.Ability.Host;
using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Ability.Host.Extensions.FrameSync
{
    /// <summary>
    /// 描述本地预测输入的目标帧、玩家及命令，不表示服务器已经接受。
    /// </summary>
    public readonly struct LocalPlayerInputEvent
    {
        /// <summary>
        /// 期望执行的逻辑帧；负帧表示未指定目标。
        /// </summary>
        public readonly FrameIndex Frame;
        /// <summary>
        /// 发出本地输入的玩家身份。
        /// </summary>
        public readonly PlayerId PlayerId;
        /// <summary>
        /// 由消费方识别的输入命令码。
        /// </summary>
        public readonly int OpCode;
        /// <summary>
        /// 输入负载的原数组引用；事件构造时不复制，提交后不应修改其内容。
        /// </summary>
        public readonly byte[] Payload;
        /// <summary>
        /// 允许消费方在显式帧已过期时重新选择目标帧，不保证一定会接收。
        /// </summary>
        public readonly bool CanRetargetIfStale;

        /// <summary>
        /// 保存帧和输入字段，不校验命令或复制负载。
        /// </summary>
        public LocalPlayerInputEvent(
            FrameIndex frame,
            PlayerId playerId,
            int opCode,
            byte[] payload,
            bool canRetargetIfStale = false)
        {
            Frame = frame;
            PlayerId = playerId;
            OpCode = opCode;
            Payload = payload;
            CanRetargetIfStale = canRetargetIfStale;
        }

        /// <summary>
        /// 创建未指定目标帧的输入，由预测驱动器选择提交时机。
        /// </summary>
        public LocalPlayerInputEvent(PlayerId playerId, int opCode, byte[] payload)
            : this(new FrameIndex(-1), playerId, opCode, payload)
        {
        }
    }
}
