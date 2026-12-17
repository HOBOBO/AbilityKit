using System;
using AbilityKit.Ability.Host.Transport;
using AbilityKit.Network.Protocol;

namespace AbilityKit.Ability.Host.Network
{
    /// <summary>
    /// 为仅接收消息的宿主装配提供拒绝发送的编解码器；
    /// 通过 <see cref="HostNetworkServerConnection"/> 发送消息仍会显式报错。
    /// </summary>
    public sealed class UnsupportedHostMessageCodec : IHostMessageCodec
    {
        /// <summary>
        /// 可复用的无状态实例，不为单个连接保存编码配置。
        /// </summary>
        public static readonly UnsupportedHostMessageCodec Instance = new UnsupportedHostMessageCodec();

        private UnsupportedHostMessageCodec()
        {
        }

        /// <summary>
        /// 拒绝编码任何宿主消息，始终返回假并将包头与载荷设为默认值。
        /// </summary>
        public bool TryEncode(
            ServerMessage message,
            out NetworkPacketHeader header,
            out ArraySegment<byte> payload)
        {
            header = default;
            payload = default;
            return false;
        }
    }
}
