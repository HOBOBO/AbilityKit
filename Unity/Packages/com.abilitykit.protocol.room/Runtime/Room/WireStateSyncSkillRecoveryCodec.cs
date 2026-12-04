using System;
using MemoryPack;

namespace AbilityKit.Protocol.Room
{
    /// <summary>
    /// 同次固定基线和独立技能恢复数据；房间层只解释传输身份，不解释玩法领域。
    /// 版本五、六布局不变，不使用移动资格开启技能预测。
    /// </summary>
    [MemoryPackable]
    public partial struct WireStateSyncSkillRecoveryPayload
    {
        /// <summary>
        /// 独立的内部载体版本。
        /// </summary>
        public const int SchemaVersion = 7;
        /// <summary>
        /// 原固定基线包络。
        /// </summary>
        [MemoryPackOrder(0)] public byte[]? FixedBaselinePayload { get; set; }
        /// <summary>
        /// 此收件人及此截面的输入终结事实。
        /// </summary>
        [MemoryPackOrder(1)] public WireStateSyncSkillRecoveryProof Proof { get; set; }
        /// <summary>
        /// 独立版本的可选领域值；缺失不表示空对象名单。
        /// </summary>
        [MemoryPackOrder(2)] public byte[]? Recovery { get; set; }
    }

    /// <summary>
    /// 技能恢复的同次提交证明；不承载帧同步确认帧、移动资格或可靠事件水位。
    /// </summary>
    [MemoryPackable]
    public partial struct WireStateSyncSkillRecoveryProof
    {
        /// <summary>
        /// 输入生产者代际。
        /// </summary>
        [MemoryPackOrder(0)] public Guid InputGeneration { get; set; }
        /// <summary>
        /// 该输入生产者的玩家。
        /// </summary>
        [MemoryPackOrder(1)] public uint PlayerId { get; set; }
        /// <summary>
        /// 权威世界身份。
        /// </summary>
        [MemoryPackOrder(2)] public ulong WorldId { get; set; }
        /// <summary>
        /// 固定基线流代际。
        /// </summary>
        [MemoryPackOrder(3)] public Guid StreamGeneration { get; set; }
        /// <summary>
        /// 本次快照修订。
        /// </summary>
        [MemoryPackOrder(4)] public long SnapshotId { get; set; }
        /// <summary>
        /// 本次快照依赖的基线修订。
        /// </summary>
        [MemoryPackOrder(5)] public long BaseSnapshotId { get; set; }
        /// <summary>
        /// 已完成权威刻。
        /// </summary>
        [MemoryPackOrder(6)] public int Tick { get; set; }
        /// <summary>
        /// 连续已终结输入前缀，零表示尚无已终结输入。
        /// </summary>
        [MemoryPackOrder(7)] public long TerminalThrough { get; set; }
        /// <summary>
        /// 玩家在此截面的角色身份。
        /// </summary>
        [MemoryPackOrder(8)] public int ActorId { get; set; }
        /// <summary>
        /// 角色实体生命周期代际。
        /// </summary>
        [MemoryPackOrder(9)] public int EntityVersion { get; set; }
    }

    /// <summary>
    /// 分配前验证版本七的两个不透明 section 长度及完整性。
    /// </summary>
    public static class WireStateSyncSkillRecoveryCodec
    {
        /// <summary>
        /// 总载荷仍受原固定基线推送预算限制；技能 section 另有更小上限。
        /// </summary>
        public const int MaxBytes = 4194304, MaxRecoveryBytes = 524288;

        /// <summary>
        /// 有界解码完整载体；未提供恢复 section 时仍允许提交原权威基线。
        /// </summary>
        public static WireStateSyncSkillRecoveryPayload Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxBytes)
                throw new ArgumentException("Invalid skill recovery envelope size.");
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(bytes, state);
            try
            {
                if (!reader.TryReadObjectHeader(out var members) || members != 3)
                    throw new ArgumentException("Unsupported skill recovery envelope layout.");
                SkipBytes(ref reader, MaxBytes);
                reader.ReadValue<WireStateSyncSkillRecoveryProof>();
                SkipBytes(ref reader, MaxRecoveryBytes);
                if (reader.Remaining != 0) throw new ArgumentException("Trailing skill recovery envelope data.");
            }
            finally { reader.Dispose(); }
            return MemoryPackSerializer.Deserialize<WireStateSyncSkillRecoveryPayload>(bytes);
        }

        private static void SkipBytes(ref MemoryPackReader reader, int maximum)
        {
            if (!reader.TryReadCollectionHeader(out var length)) return;
            if (length < 0 || length > maximum || length > reader.Remaining)
                throw new ArgumentException("Skill recovery envelope section exceeds budget.");
            reader.Advance(length);
        }
    }
}
