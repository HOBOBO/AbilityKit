using System;
using AbilityKit.Ability.Host;

namespace AbilityKit.Ability.Host.Transport
{
    /// <summary>
    /// 把本地客户端包装为宿主发送目标，同步转发消息，不建立或释放网络连接。
    /// </summary>
    public sealed class HostClientConnectionAdapter : IServerConnection
    {
        private readonly IHostClient _client;

        /// <summary>
        /// 绑定非空客户端，适配器不接管客户端的生命周期。
        /// </summary>
        public HostClientConnectionAdapter(IHostClient client)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
        }

        /// <summary>
        /// 实时读取被包装客户端的标识，不缓存构造时的值。
        /// </summary>
        public ServerClientId ClientId => _client.ClientId;

        /// <summary>
        /// 在调用线程把同一非空消息传给客户端；客户端异常直接传播。
        /// </summary>
        public void Send(ServerMessage message)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            _client.OnMessage(message);
        }
    }
}
