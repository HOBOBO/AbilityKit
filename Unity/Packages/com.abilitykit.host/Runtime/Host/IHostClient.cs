using AbilityKit.Ability.Host.Transport;

namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 定义可由宿主连接适配器直接通知的客户端，不要求独立网络连接。
    /// </summary>
    public interface IHostClient
    {
        /// <summary>
        /// 宿主用来索引发送目标的客户端身份；登记期间应保持稳定。
        /// </summary>
        ServerClientId ClientId { get; }

        /// <summary>
        /// 接收一条宿主消息；直接适配场景下在发送方线程调用。
        /// </summary>
        void OnMessage(ServerMessage message);
    }
}
