using MemoryPack;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Recording.Core;

namespace AbilityKit.Core.Recording.Adapters.EventCodecs
{
    /// <summary>
    /// 编解码完整世界快照的轨道事件，不负责导入快照。
    /// </summary>
    public static class WorldSnapshotEventCodec
    {
        /// <summary>
        /// 将快照的操作码和负载编码为 MemoryPack 数据，帧号不写入负载。
        /// </summary>
        public static byte[] Encode(in WorldStateSnapshot snapshot)
        {
            var payload = new WorldSnapshotEventPayload(snapshot.OpCode, snapshot.Payload);
            return MemoryPackSerializer.Serialize(payload);
        }

        /// <summary>
        /// 从事件负载解出快照，不应用到世界；解码异常向外传播。
        /// </summary>
        public static WorldStateSnapshot Decode(byte[] payload)
        {
            var p = MemoryPackSerializer.Deserialize<WorldSnapshotEventPayload>(payload);
            return new WorldStateSnapshot(p.OpCode, p.PayloadBytes);
        }

        /// <summary>
        /// 将快照事件写入指定帧；写入器为空时不编码也不写入。
        /// </summary>
        public static void Write(IEventTrackWriter writer, FrameIndex frame, in WorldStateSnapshot snapshot)
        {
            if (writer == null) return;
            writer.Append(frame, RecordEventTypes.WorldSnapshot, Encode(in snapshot));
        }

        /// <summary>
        /// 仅解码快照事件；类型不符返回默认值和假，解码异常向外传播。
        /// </summary>
        public static bool TryRead(in RecordEvent e, out WorldStateSnapshot snapshot)
        {
            if (e.EventType != RecordEventTypes.WorldSnapshot)
            {
                snapshot = default;
                return false;
            }

            snapshot = Decode(e.Payload);
            return true;
        }
    }

    /// <summary>
    /// 编解码世界增量事件，使用独立的事件类型区分完整快照与增量。
    /// </summary>
    public static class WorldDeltaEventCodec
    {
        /// <summary>
        /// 将增量操作码和负载编码为 MemoryPack 数据。
        /// </summary>
        public static byte[] Encode(in WorldStateSnapshot delta)
        {
            var payload = new WorldDeltaEventPayload(delta.OpCode, delta.Payload);
            return MemoryPackSerializer.Serialize(payload);
        }

        /// <summary>
        /// 解出增量的操作码和负载，不应用增量；解码异常向外传播。
        /// </summary>
        public static WorldStateSnapshot Decode(byte[] payload)
        {
            var p = MemoryPackSerializer.Deserialize<WorldDeltaEventPayload>(payload);
            return new WorldStateSnapshot(p.OpCode, p.PayloadBytes);
        }

        /// <summary>
        /// 将增量作为独立类型的事件写入指定帧；写入器为空时无操作。
        /// </summary>
        public static void Write(IEventTrackWriter writer, FrameIndex frame, in WorldStateSnapshot delta)
        {
            if (writer == null) return;
            writer.Append(frame, RecordEventTypes.WorldDelta, Encode(in delta));
        }

        /// <summary>
        /// 仅解码增量事件；类型不符返回默认值和假，解码异常向外传播。
        /// </summary>
        public static bool TryRead(in RecordEvent e, out WorldStateSnapshot delta)
        {
            if (e.EventType != RecordEventTypes.WorldDelta)
            {
                delta = default;
                return false;
            }

            delta = Decode(e.Payload);
            return true;
        }
    }

    /// <summary>
    /// MemoryPack 完整快照事件负载，外层事件提供帧号。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct WorldSnapshotEventPayload
    {
        /// <summary>
        /// 完整快照的操作码，由业务解释。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int OpCode;
        /// <summary>
        /// 快照原始负载；只读字段不使数组内容不可变。
        /// </summary>
        [MemoryPackOrder(1)] public readonly byte[] PayloadBytes;

        /// <summary>
        /// 保存快照字段，不复制负载数组。
        /// </summary>
        [MemoryPackConstructor]
        public WorldSnapshotEventPayload(int opCode, byte[] payloadBytes)
        {
            OpCode = opCode;
            PayloadBytes = payloadBytes;
        }
    }

    /// <summary>
    /// MemoryPack 增量事件负载，与完整快照使用不同的外层事件类型。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct WorldDeltaEventPayload
    {
        /// <summary>
        /// 增量携带的操作码，由业务解释。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int OpCode;
        /// <summary>
        /// 增量原始负载；只读字段不使数组内容不可变。
        /// </summary>
        [MemoryPackOrder(1)] public readonly byte[] PayloadBytes;

        /// <summary>
        /// 保存增量字段，不复制负载数组。
        /// </summary>
        [MemoryPackConstructor]
        public WorldDeltaEventPayload(int opCode, byte[] payloadBytes)
        {
            OpCode = opCode;
            PayloadBytes = payloadBytes;
        }
    }
}
