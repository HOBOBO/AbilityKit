using AbilityKit.Network.Host;

namespace AbilityKit.Ability.Host.Network
{
    /// <summary>
    /// 将传输会话映射为宿主最初用于登记连接的客户端标识。
    /// </summary>
    public interface IHostClientIdResolver
    {
        /// <summary>
        /// 根据接入的非空会话解析客户端标识；该操作不代表完成身份认证。
        /// </summary>
        ServerClientId Resolve(IServerNetworkSession session);
    }

    /// <summary>
    /// 使用会话的传输通道标识作为初始客户端标识，不维护额外映射表。
    /// </summary>
    public sealed class ChannelHostClientIdResolver : IHostClientIdResolver
    {
        /// <summary>
        /// 可在多个宿主之间复用的无状态解析器实例。
        /// </summary>
        public static readonly ChannelHostClientIdResolver Instance = new ChannelHostClientIdResolver();

        private ChannelHostClientIdResolver()
        {
        }

        /// <summary>
        /// 将会话标识原样封装为宿主客户端标识，不验证或替换它。
        /// </summary>
        public ServerClientId Resolve(IServerNetworkSession session)
        {
            return new ServerClientId(session.Id);
        }
    }
}
