using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.Host;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 定义按帧查询已录制输入、快照和状态哈希的入口，不负责推演。
    /// </summary>
    public interface IFrameReplaySource
    {
        /// <summary>
        /// 查询指定帧的输入命令集合。
        /// </summary>
        bool TryGetInputs(FrameIndex frame, out IReadOnlyList<PlayerInputCommand> inputs);

        /// <summary>
        /// 查询指定帧的快照集合。
        /// </summary>
        bool TryGetSnapshots(FrameIndex frame, out IReadOnlyList<WorldStateSnapshot> snapshots);

        /// <summary>
        /// 查询指定帧的单条快照；存在多条时选取规则由实现定义。
        /// </summary>
        bool TryGetSnapshot(FrameIndex frame, out WorldStateSnapshot snapshot);

        /// <summary>
        /// 查询指定帧的状态哈希及采样版本。
        /// </summary>
        bool TryGetStateHash(FrameIndex frame, out WorldStateHash hash, out int version);
    }
}
