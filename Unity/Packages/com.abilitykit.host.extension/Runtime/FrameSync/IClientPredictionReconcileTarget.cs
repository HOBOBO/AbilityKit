using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Extensions.FrameSync
{
    /// <summary>
    /// 接收帧同步的权威哈希，供同帧的本地预测结果比对；不导入权威状态。
    /// </summary>
    public interface IClientPredictionReconcileTarget
    {
        /// <summary>
        /// 提供指定世界和帧的权威哈希；是否能立即比对取决于本地同帧证据。
        /// </summary>
        void OnAuthoritativeStateHash(WorldId worldId, FrameIndex frame, WorldStateHash hash);
    }

    /// <summary>
    /// 提供对账开关及重置入口，不改写权威输入或状态同步确认水位。
    /// </summary>
    public interface IClientPredictionReconcileControl
    {
        /// <summary>
        /// 清理或退出指定世界的对账状态；未找到目标时由实现决定回退范围。
        /// </summary>
        void ResetReconcile(WorldId worldId);

        /// <summary>
        /// 为指定世界设置是否执行对账，不选择会话的同步模式。
        /// </summary>
        void SetReconcileEnabled(WorldId worldId, bool enabled);

        /// <summary>
        /// 尝试查询当前世界的对账开关；返回假时不能使用输出判断配置。
        /// </summary>
        bool TryGetReconcileEnabled(WorldId worldId, out bool enabled);
    }
}
