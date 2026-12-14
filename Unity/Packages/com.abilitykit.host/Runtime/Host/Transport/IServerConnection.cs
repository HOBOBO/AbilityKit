using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Transport
{
    /// <summary>
    /// 表示宿主可发送消息的目标，不提供连接的打开、关闭或重试语义。
    /// </summary>
    public interface IServerConnection
    {
        /// <summary>
        /// 此目标在宿主连接表中使用的客户端标识。
        /// </summary>
        ServerClientId ClientId { get; }

        /// <summary>
        /// 向该目标提交消息；正常返回不表示远端已经收到或处理。
        /// </summary>
        void Send(ServerMessage message);
    }
}
