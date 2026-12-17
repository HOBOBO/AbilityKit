using System;

namespace AbilityKit.Core.Snapshots.Routing
{
    /// <summary>
    /// 快照路由装配所需的派发接口，允许调用方提供外部派发器而不依赖具体会话。
    /// </summary>
    public interface ISnapshotDispatcher : ISnapshotDecoderRegistry
    {
        /// <summary>
        /// 收到实际携带快照的信封时通知订阅者，传入信封和原始快照。
        /// </summary>
        event Action<AbilityKit.Ability.Host.ISnapshotEnvelope, AbilityKit.Ability.Host.WorldStateSnapshot> SnapshotReceived;

        /// <summary>
        /// 订阅指定操作码解码后的载荷；类型应与该路由的解码结果一致。
        /// </summary>
        /// <returns>用于撤销本次订阅的令牌。</returns>
        IDisposable Subscribe<T>(int opCode, Action<AbilityKit.Ability.Host.ISnapshotEnvelope, T> handler);
    }
}
