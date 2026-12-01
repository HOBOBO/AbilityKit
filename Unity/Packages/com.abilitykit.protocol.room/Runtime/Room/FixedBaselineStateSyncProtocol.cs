#nullable enable

using System;
using System.Buffers.Binary;

namespace AbilityKit.Protocol.Room
{
    /// <summary>
    /// 在房间状态快照的负载字段中读写固定基线信封，不解释内层玩法数据。
    /// </summary>
    public static class FixedBaselineStateSyncProtocol
    {
        /// <summary>
        /// 房间快照选择固定基线信封的外层版本，不是玩法投影版本或目录版本。
        /// </summary>
        public const int SchemaVersion = 4;

        /// <summary>
        /// 与房间快照目录一致的字节预算；本编解码器仅检查信封，调用方还须检查整条消息。
        /// </summary>
        public const int MaximumSnapshotBytes = 4 * 1024 * 1024;

        private const int GenerationBytes = 16;
        private const int SnapshotIdOffset = GenerationBytes;
        private const int BaseSnapshotIdOffset = SnapshotIdOffset + sizeof(long);
        private const int ProjectionSchemaOffset = BaseSnapshotIdOffset + sizeof(long);
        private const int HeaderBytes = ProjectionSchemaOffset + sizeof(int);
        private const int MaximumProjectionSchemaVersion = 3;

        /// <summary>
        /// 编码固定头并复制内层负载。空负载按零字节处理；仅检查长度，不验证身份或内层版本。
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// 内层负载和信封头合计超出字节预算。
        /// </exception>
        public static byte[] Encode(Guid generation, long snapshotId, long baseSnapshotId,
            int projectionSchemaVersion, byte[]? projectionPayload)
        {
            var payload = projectionPayload ?? Array.Empty<byte>();
            if (payload.Length > MaximumSnapshotBytes - HeaderBytes)
                throw new ArgumentOutOfRangeException(nameof(projectionPayload));
            var buffer = new byte[HeaderBytes + payload.Length];
            generation.TryWriteBytes(buffer.AsSpan(0, GenerationBytes));
            BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(SnapshotIdOffset, sizeof(long)), snapshotId);
            BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(BaseSnapshotIdOffset, sizeof(long)), baseSnapshotId);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(ProjectionSchemaOffset, sizeof(int)), projectionSchemaVersion);
            payload.CopyTo(buffer, HeaderBytes);
            return buffer;
        }

        /// <summary>
        /// 校验信封身份、长度和内层版本，成功时复制玩法负载；失败时不得使用输出字段。
        /// </summary>
        public static bool TryDecode(byte[]? buffer, out Guid generation, out long snapshotId,
            out long baseSnapshotId, out int projectionSchemaVersion, out byte[] projectionPayload)
        {
            generation = default;
            snapshotId = baseSnapshotId = 0;
            projectionSchemaVersion = 0;
            projectionPayload = Array.Empty<byte>();
            if (buffer == null || buffer.Length < HeaderBytes || buffer.Length > MaximumSnapshotBytes)
                return false;

            generation = new Guid(buffer.AsSpan(0, GenerationBytes));
            snapshotId = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(SnapshotIdOffset, sizeof(long)));
            baseSnapshotId = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(BaseSnapshotIdOffset, sizeof(long)));
            projectionSchemaVersion = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(ProjectionSchemaOffset, sizeof(int)));
            if (generation == Guid.Empty || snapshotId <= 0 || baseSnapshotId < 0 || baseSnapshotId >= snapshotId ||
                projectionSchemaVersion < 0 || projectionSchemaVersion > MaximumProjectionSchemaVersion)
                return false;

            projectionPayload = buffer.AsSpan(HeaderBytes).ToArray();
            return true;
        }
    }
}
