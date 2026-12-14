using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host.Framework;

namespace AbilityKit.Ability.Host.Builder.Components
{
    /// <summary>
    /// 可登记为宿主功能的快照读取入口，不替代世界服务注册或同步模式选择。
    /// </summary>
    public interface ISnapshotProvider
    {
        /// <summary>
        /// 尝试读取指定帧的快照；返回假时不得消费输出值。
        /// </summary>
        bool TryGetSnapshot(FrameIndex frame, out WorldStateSnapshot snapshot);

        /// <summary>
        /// 向指定宿主功能表登记读取入口，不会因此向世界服务容器登记。
        /// </summary>
        void Register(IHostRuntimeFeatures features);
    }
}
