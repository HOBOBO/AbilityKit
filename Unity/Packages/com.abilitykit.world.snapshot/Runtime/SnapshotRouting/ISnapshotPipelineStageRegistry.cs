using System;
using AbilityKit.Ability.Host;

namespace AbilityKit.Core.Snapshots.Routing
{
    /// <summary>
    /// 为类型化快照路由装配有序处理阶段。
    /// </summary>
    public interface ISnapshotPipelineStageRegistry
    {
        /// <summary>
        /// 为已有解码器的路由添加阶段，处理时传入装配上下文、信封和载荷。
        /// </summary>
        /// <param name="opCode">对应解码器的操作码。</param>
        /// <param name="order">阶段顺序；较小值先执行，同值按注册顺序执行。</param>
        /// <param name="handler">与路由载荷类型匹配的回调。</param>
        /// <returns>撤销本次阶段注册的令牌。</returns>
        IDisposable AddPipelineStage<T>(int opCode, int order, Action<object, ISnapshotEnvelope, T> handler);
    }
}
