using MemoryPack;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 保存一个回滚提供器的注册键与按该提供器解释的载荷。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct WorldRollbackSnapshotEntry
    {
        /// <summary>
        /// 标识载荷在回滚注册表中对应的提供器。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int Key;
        /// <summary>
        /// 提供器导出的字节数组；条目本身不拥有独立副本。
        /// </summary>
        [MemoryPackOrder(1)] public readonly byte[] Payload;

        /// <summary>
        /// 保存提供器键与载荷引用，不执行验证或复制。
        /// </summary>
        [MemoryPackConstructor]
        public WorldRollbackSnapshotEntry(int key, byte[] payload)
        {
            Key = key;
            Payload = payload;
        }
    }

    /// <summary>
    /// 保存可用于帧同步重演的检查点条目，不是状态同步的权威实体快照。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct WorldRollbackSnapshot
    {
        /// <summary>
        /// 检查点包络的布局版本，与各提供器的载荷版本分开。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int Version;
        /// <summary>
        /// 检查点捕获对应的模拟帧号。
        /// </summary>
        [MemoryPackOrder(1)] public readonly FrameIndex Frame;
        /// <summary>
        /// 检查点的提供器条目数组；构造不会复制条目或载荷。
        /// </summary>
        [MemoryPackOrder(2)] public readonly WorldRollbackSnapshotEntry[] Entries;

        /// <summary>
        /// 保存包络版本、帧号及条目引用；完整性由回滚协调器检查。
        /// </summary>
        [MemoryPackConstructor]
        public WorldRollbackSnapshot(int version, FrameIndex frame, WorldRollbackSnapshotEntry[] entries)
        {
            Version = version;
            Frame = frame;
            Entries = entries;
        }
    }

    /// <summary>
    /// 以 MemoryPack 读写回滚检查点包络，不执行世界恢复。
    /// </summary>
    public static class WorldRollbackSnapshotCodec
    {
        /// <summary>
        /// 当前检查点包络布局版本。
        /// </summary>
        public const int CurrentVersion = 1;

        /// <summary>
        /// 将检查点编码为新的字节数组，不修改快照内容。
        /// </summary>
        public static byte[] Serialize(in WorldRollbackSnapshot snapshot)
        {
            return MemoryPackSerializer.Serialize(snapshot);
        }

        /// <summary>
        /// 将字节解码为检查点包络；不校验注册键是否匹配当前世界。
        /// </summary>
        public static WorldRollbackSnapshot Deserialize(byte[] payload)
        {
            return MemoryPackSerializer.Deserialize<WorldRollbackSnapshot>(payload);
        }
    }
}
