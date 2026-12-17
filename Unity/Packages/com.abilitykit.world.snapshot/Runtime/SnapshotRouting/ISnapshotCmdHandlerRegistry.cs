using System;
using AbilityKit.Ability.Host;

namespace AbilityKit.Core.Snapshots.Routing
{
    /// <summary>
    /// 为已解码的快照载荷注册命令处理器。
    /// </summary>
    public interface ISnapshotCmdHandlerRegistry
    {
        /// <summary>
        /// 为操作码绑定处理器；处理时传入装配上下文、原信封和类型化载荷。
        /// </summary>
        void RegisterCmdHandler<T>(int opCode, Action<object, ISnapshotEnvelope, T> handler);
    }
}
