using System;
using System.Collections.Generic;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.Host.Transport;

namespace AbilityKit.Ability.Host.Builder.Components
{
    /// <summary>
    /// 将连接接入与宿主登记衔接起来；不要求所有传输都有监听端点。
    /// </summary>
    public interface IConnectionManager
    {
        /// <summary>
        /// 与指定宿主建立连接登记关系；传输启动由实现的生命周期入口负责。
        /// </summary>
        void Attach(HostRuntime runtime);

        /// <summary>
        /// 解除实现与当前宿主的绑定；是否关闭传输由实现定义。
        /// </summary>
        void Detach();

        /// <summary>
        /// 暴露当前管理的连接集合；是否为快照及其枚举约束由实现定义。
        /// </summary>
        IReadOnlyCollection<IServerConnection> Connections { get; }

        /// <summary>
        /// 通知新增连接；回调线程及其相对宿主登记的时机由实现定义。
        /// </summary>
        event Action<IServerConnection> OnClientConnected;
        /// <summary>
        /// 通知客户端离开连接管理器或不再可用；线程和异常策略由实现决定。
        /// </summary>
        event Action<ServerClientId> OnClientDisconnected;
    }

    /// <summary>
    /// 提供不依赖具体传输的连接接入启停能力；监听端点等参数由实现持有。
    /// </summary>
    public interface IConnectionManagerLifecycle
    {
        /// <summary>
        /// 启用实现已配置的连接接入，不要求调用方指定网络端点。
        /// </summary>
        void Start();
        /// <summary>
        /// 停止连接接入；已登记连接的清理方式及等待语义由实现决定。
        /// </summary>
        void Stop();
    }

    /// <summary>
    /// 为支持地址与端口的传输提供可选的端点监听能力。
    /// </summary>
    public interface IEndpointConnectionManager
    {
        /// <summary>
        /// 按具体传输支持的地址与端口开始监听；参数校验和失败方式由实现决定。
        /// </summary>
        void StartListen(string address, int port);
    }
}
