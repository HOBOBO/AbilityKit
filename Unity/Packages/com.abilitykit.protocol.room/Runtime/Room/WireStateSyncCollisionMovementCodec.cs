using System;
using MemoryPack;

namespace AbilityKit.Protocol.Room
{
    /// <summary>
    /// 版本六移动载体的有界解码；在 MemoryPack 分配数组前核对两个 section 的长度。
    /// 形状版本和几何由所属领域预检，不在房间层解释 MOBA 玩法。
    /// </summary>
    public static class WireStateSyncCollisionMovementCodec
    {
        /// <summary>
        /// 固定基线沿既有四 MiB 预算，碰撞 section 上限为 256 KiB。
        /// </summary>
        public const int MaxCollisionBytes = 262144, MaxBaselineBytes = 4194304;

        /// <summary>
        /// 解码完整且无尾随数据的版本六载体；不能把缺失 section 当空集合。
        /// </summary>
        public static WireStateSyncCollisionMovementPayload Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxBaselineBytes + MaxCollisionBytes + 512)
                throw new ArgumentException("Movement payload exceeds budget.");
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(bytes, state);
            try
            {
                if (!reader.TryReadObjectHeader(out var members) || members != 3) throw new ArgumentException("Invalid movement payload layout.");
                SkipArray(ref reader, MaxBaselineBytes);
                reader.ReadValue<WireStateSyncMovementProof>();
                SkipArray(ref reader, MaxCollisionBytes);
                if (reader.Consumed != bytes.Length) throw new ArgumentException("Trailing movement payload data.");
            }
            finally { reader.Dispose(); }
            return MemoryPackSerializer.Deserialize<WireStateSyncCollisionMovementPayload>(bytes);
        }

        private static void SkipArray(ref MemoryPackReader reader, int maximum)
        {
            if (!reader.TryReadCollectionHeader(out var length)) return;
            if (length < 0 || length > maximum || length > reader.Remaining) throw new ArgumentException("Movement section exceeds bounds.");
            reader.Advance(length);
        }
    }
}
