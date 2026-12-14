using AbilityKit.Ability.Host.Transport;

namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 组合世界生命周期与两种客户端登记入口，不定义底层网络实现。
    /// </summary>
    public interface IHostServer : IWorldHost, IServerConnectionHost
    {
        /// <summary>
        /// 登记可直接接收宿主消息的客户端；消息转发和重复标识处理由实现负责。
        /// </summary>
        void Connect(IHostClient client);
    }
}
