using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host.Transport;

namespace AbilityKit.Ability.Host.Extensions.FrameSync
{
    /// <summary>
    /// 将帧同步输出包装为宿主消息，不决定是否带快照。
    /// </summary>
    public sealed class FrameMessage : ServerMessage
    {
        /// <summary>
        /// 供消费者读取的帧包，包括输入及可选状态数据。
        /// </summary>
        public readonly FramePacket Packet;

        /// <summary>
        /// 保存给定帧包，不复制其中的数组或验证提交状态。
        /// </summary>
        public FrameMessage(FramePacket packet)
        {
            Packet = packet;
        }
    }
}
