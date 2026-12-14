using AbilityKit.Ability.Host;

namespace AbilityKit.Ability.Host.Transport
{
    /// <summary>
    /// 管理连接在宿主发送目标表中的登记，不要求操纵连接的传输生命周期。
    /// </summary>
    public interface IServerConnectionHost
    {
        /// <summary>
        /// 将连接登记为宿主可用的消息发送目标。
        /// </summary>
        void Connect(IServerConnection connection);
        /// <summary>
        /// 取消指定客户端的发送目标登记。
        /// </summary>
        void Disconnect(ServerClientId clientId);
    }
}
