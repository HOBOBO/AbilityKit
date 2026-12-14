using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Extensions.FrameSync.CatchUp
{
    /// <summary>
    /// 按世界保存可用于帧同步追赶的逐帧输入，不保存实体状态。
    /// </summary>
    public interface IFrameSyncInputHistory
    {
        /// <summary>
        /// 尝试读取请求范围内连续的逐帧输入；无法满足时不应消费输出载荷。
        /// </summary>
        bool TryBuildCatchUp(in FrameSyncCatchUpRequest request, out FrameSyncCatchUpPayload payload);

        /// <summary>
        /// 为指定世界和帧写入输入批次。
        /// </summary>
        void Append(WorldId worldId, FrameIndex frame, PlayerInputCommand[] inputs);

        /// <summary>
        /// 清理不再需要的早期输入历史；边界是否保留以具体实现的契约为准。
        /// </summary>
        void TrimBefore(WorldId worldId, FrameIndex frameExclusive);
    }
}
