using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.Services;

namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 提供向指定逻辑帧取快照的世界服务，不定义数据编码、恢复方式或会话的主同步模式。
    /// </summary>
    public interface IWorldStateSnapshotProvider : IService
    {
        /// <summary>
        /// 尝试获取指定帧可输出的单个快照；返回假时不得使用输出。
        /// </summary>
        bool TryGetSnapshot(FrameIndex frame, out WorldStateSnapshot snapshot);
    }

    /// <summary>
    /// 扩展单快照读取，允许同一逻辑帧向调用方提供多条快照。
    /// </summary>
    public interface IWorldStateSnapshotBatchProvider : IWorldStateSnapshotProvider
    {
        /// <summary>
        /// 将给定帧可输出的快照写入调用方列表，返回本次写入数量；消费顺序和保留规则由实现定义。
        /// </summary>
        int CollectSnapshots(FrameIndex frame, IList<WorldStateSnapshot> snapshots, int maxSnapshots = 32);
    }
}
