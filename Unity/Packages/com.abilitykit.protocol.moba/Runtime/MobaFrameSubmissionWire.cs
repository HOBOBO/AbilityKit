using System;
using System.Buffers.Binary;
using MemoryPack;

namespace AbilityKit.Protocol.Moba.Generated.GatewayFrameSync
{
    /// <summary>
    /// GM 训练用结算帧的可选角色绑定载体。普通载荷仍从 MemoryPack 对象头开始。
    /// </summary>
    public static class MobaFrameActorScope
    {
        private const byte Marker = 250;
        private const byte ReplacementResultMarker = 249;
        private const int HeaderSize = 1 + sizeof(int);

        /// <summary>
        /// 判断载荷是否声明了角色绑定，不代表载荷已通过校验。
        /// </summary>
        public static bool HasScope(byte[] payload) => payload != null && payload.Length > 0 && payload[0] == Marker;

        /// <summary>
        /// 给已有命令载荷绑定其提交时的 Actor，不改变命令操作码。
        /// </summary>
        public static byte[] Write(int actorId, byte[] payload)
        {
            if (actorId <= 0) throw new ArgumentOutOfRangeException(nameof(actorId));
            if (payload == null || payload.Length == 0 || HasScope(payload)) throw new ArgumentException(nameof(payload));
            var bytes = new byte[HeaderSize + payload.Length];
            bytes[0] = Marker;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(1), actorId);
            payload.CopyTo(bytes, HeaderSize);
            return bytes;
        }

        /// <summary>
        /// 读取角色绑定及原始载荷；拒绝缺省身份、空载荷和嵌套载体。
        /// </summary>
        public static bool TryRead(byte[] scoped, out int actorId, out byte[] payload)
        {
            actorId = 0;
            payload = null;
            if (!HasScope(scoped) || scoped.Length <= HeaderSize || scoped[HeaderSize] == Marker) return false;
            actorId = BinaryPrimitives.ReadInt32LittleEndian(scoped.AsSpan(1));
            if (actorId <= 0) return false;
            payload = scoped.AsSpan(HeaderSize).ToArray();
            return true;
        }

        /// <summary>
        /// 结算记录附带服务端已执行的角色绑定，用来核对帧末结构，不用于受理客户端请求。
        /// </summary>
        public static byte[] WriteReplacementResult(byte[] request, int newActorId)
        {
            if (!TryRead(request, out var oldActorId, out _) || newActorId <= 0 || newActorId == oldActorId)
                throw new ArgumentException("Invalid settled hero replacement.");
            var bytes = new byte[request.Length + sizeof(int)];
            request.AsSpan(0, HeaderSize).CopyTo(bytes);
            bytes[0] = ReplacementResultMarker;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(HeaderSize), newActorId);
            request.AsSpan(HeaderSize).CopyTo(bytes.AsSpan(HeaderSize + sizeof(int)));
            return bytes;
        }

        /// <summary>
        /// 读取权威换角执行结果中的前后角色身份及原命令载荷。
        /// </summary>
        public static bool TryReadReplacementResult(byte[] bytes, out int oldActorId, out int newActorId, out byte[] payload)
        {
            oldActorId = newActorId = 0;
            payload = null;
            if (bytes == null || bytes.Length <= HeaderSize + sizeof(int) || bytes[0] != ReplacementResultMarker) return false;
            oldActorId = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(1));
            newActorId = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(HeaderSize));
            if (oldActorId <= 0 || newActorId <= 0 || oldActorId == newActorId) return false;
            payload = bytes.AsSpan(HeaderSize + sizeof(int)).ToArray();
            return true;
        }
    }

    /// <summary>
    /// 与结算订阅配套的 MOBA 输入提交与指标查询操作码。
    /// </summary>
    public static class OpCodes
    {
        public const uint SubmitFrameInput = 2001;
        public const uint GetMetricsRequest = 2003;
        public const uint MetricsResponse = GetMetricsRequest;
    }

    [MemoryPackable]
    public readonly partial struct WireSubmitFrameInputReq
    {
        [MemoryPackOrder(0)] public readonly ulong RoomId;
        [MemoryPackOrder(1)] public readonly ulong WorldId;
        [MemoryPackOrder(2)] public readonly uint PlayerId;
        [MemoryPackOrder(3)] public readonly int Frame;
        [MemoryPackOrder(4)] public readonly int InputOpCode;
        [MemoryPackOrder(5)] public readonly byte[] InputPayload;

        [MemoryPackConstructor]
        public WireSubmitFrameInputReq(ulong roomId, ulong worldId, uint playerId, int frame, int inputOpCode, byte[] inputPayload)
        {
            RoomId = roomId;
            WorldId = worldId;
            PlayerId = playerId;
            Frame = frame;
            InputOpCode = inputOpCode;
            InputPayload = inputPayload;
        }
    }

    [MemoryPackable]
    public readonly partial struct WireSubmitFrameInputRes
    {
        [MemoryPackOrder(0)] public readonly bool Accepted;
        [MemoryPackOrder(1)] public readonly int ServerFrame;
        [MemoryPackOrder(2)] public readonly int ReasonCode;

        public WireSubmitFrameInputRes(bool accepted, int serverFrame, int reasonCode)
        {
            Accepted = accepted;
            ServerFrame = serverFrame;
            ReasonCode = reasonCode;
        }
    }

    [MemoryPackable]
    public readonly partial struct WireFrameSyncMetrics
    {
        [MemoryPackOrder(0)] public readonly ulong RoomId;
        [MemoryPackOrder(1)] public readonly ulong WorldId;
        [MemoryPackOrder(2)] public readonly string? BattleId;
        [MemoryPackOrder(3)] public readonly int CurrentFrame;
        [MemoryPackOrder(4)] public readonly int TickRate;
        [MemoryPackOrder(5)] public readonly int ObserverCount;
        [MemoryPackOrder(6)] public readonly double AvgTickDeltaMs;
        [MemoryPackOrder(7)] public readonly double LastTickDeltaMs;
        [MemoryPackOrder(8)] public readonly double EffectiveHz;
        [MemoryPackOrder(9)] public readonly int TotalFramesReceived;
        [MemoryPackOrder(10)] public readonly int CatchUpHistoryFrames;
        [MemoryPackOrder(11)] public readonly int RecordingFrameCount;
        [MemoryPackOrder(12)] public readonly long UptimeSeconds;

        [MemoryPackConstructor]
        public WireFrameSyncMetrics(
            ulong roomId, ulong worldId, string? battleId,
            int currentFrame, int tickRate, int observerCount,
            double avgTickDeltaMs, double lastTickDeltaMs, double effectiveHz,
            int totalFramesReceived, int catchUpHistoryFrames,
            int recordingFrameCount, long uptimeSeconds)
        {
            RoomId = roomId;
            WorldId = worldId;
            BattleId = battleId;
            CurrentFrame = currentFrame;
            TickRate = tickRate;
            ObserverCount = observerCount;
            AvgTickDeltaMs = avgTickDeltaMs;
            LastTickDeltaMs = lastTickDeltaMs;
            EffectiveHz = effectiveHz;
            TotalFramesReceived = totalFramesReceived;
            CatchUpHistoryFrames = catchUpHistoryFrames;
            RecordingFrameCount = recordingFrameCount;
            UptimeSeconds = uptimeSeconds;
        }
    }

    public static class WireCustomBinary
    {
        private const uint MoveOrderMarker = 0x314F564D;
        private const int MoveOrderExtensionSize = sizeof(uint) + sizeof(ulong);

        public static ArraySegment<byte> Serialize(in WireSubmitFrameInputReq req)
        {
            return ToSegment(MemoryPackSerializer.Serialize(req));
        }

        /// <summary>
        /// 在旧版请求之后附加移动意图顺序。正式结算仍使用原始输入载荷，不记录此提交元数据。
        /// </summary>
        public static ArraySegment<byte> Serialize(in WireSubmitFrameInputReq request, ulong moveOrder)
        {
            if (moveOrder == 0) return Serialize(in request);
            var original = MemoryPackSerializer.Serialize(request);
            var extended = new byte[original.Length + MoveOrderExtensionSize];
            original.CopyTo(extended, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(extended.AsSpan(original.Length), MoveOrderMarker);
            BinaryPrimitives.WriteUInt64LittleEndian(extended.AsSpan(original.Length + sizeof(uint)), moveOrder);
            return ToSegment(extended);
        }

        /// <summary>
        /// 兼容无扩展的旧版提交，仅接受完整且版本可识别的顺序扩展。
        /// </summary>
        public static WireSubmitFrameInputReq DeserializeSubmitFrameInputReq(ReadOnlySpan<byte> payload, out ulong moveOrder)
        {
            WireSubmitFrameInputReq request = default;
            var consumed = MemoryPackSerializer.Deserialize(payload, ref request);
            var extension = payload.Slice(consumed);
            moveOrder = 0;
            if (extension.IsEmpty) return request;
            if (extension.Length != MoveOrderExtensionSize || BinaryPrimitives.ReadUInt32LittleEndian(extension) != MoveOrderMarker)
                throw new FormatException("无法识别帧同步输入提交的扩展。");
            moveOrder = BinaryPrimitives.ReadUInt64LittleEndian(extension.Slice(sizeof(uint)));
            if (moveOrder == 0) throw new FormatException("移动顺序不能为空。");
            return request;
        }

        public static ArraySegment<byte> Serialize(in WireSubmitFrameInputRes res)
        {
            return ToSegment(MemoryPackSerializer.Serialize(res));
        }

        public static WireSubmitFrameInputReq DeserializeSubmitFrameInputReq(ArraySegment<byte> payload)
        {
            return DeserializeSubmitFrameInputReq(ToSpan(payload));
        }

        public static WireSubmitFrameInputReq DeserializeSubmitFrameInputReq(ReadOnlyMemory<byte> payload)
        {
            return DeserializeSubmitFrameInputReq(payload.Span);
        }

        public static WireSubmitFrameInputReq DeserializeSubmitFrameInputReq(ReadOnlySpan<byte> payload)
        {
            return payload.Length == 0
                ? default
                : MemoryPackSerializer.Deserialize<WireSubmitFrameInputReq>(payload);
        }

        public static WireSubmitFrameInputRes DeserializeSubmitFrameInputRes(ArraySegment<byte> payload)
        {
            return DeserializeSubmitFrameInputRes(ToSpan(payload));
        }

        public static WireSubmitFrameInputRes DeserializeSubmitFrameInputRes(ReadOnlyMemory<byte> payload)
        {
            return DeserializeSubmitFrameInputRes(payload.Span);
        }

        public static WireSubmitFrameInputRes DeserializeSubmitFrameInputRes(ReadOnlySpan<byte> payload)
        {
            return payload.Length == 0
                ? default
                : MemoryPackSerializer.Deserialize<WireSubmitFrameInputRes>(payload);
        }

        public static ArraySegment<byte> Serialize(in WireFrameSyncMetrics metrics)
        {
            return ToSegment(MemoryPackSerializer.Serialize(metrics));
        }

        public static WireFrameSyncMetrics DeserializeMetrics(ArraySegment<byte> payload)
        {
            return DeserializeMetrics(ToSpan(payload));
        }

        public static WireFrameSyncMetrics DeserializeMetrics(ReadOnlyMemory<byte> payload)
        {
            return DeserializeMetrics(payload.Span);
        }

        public static WireFrameSyncMetrics DeserializeMetrics(ReadOnlySpan<byte> payload)
        {
            return payload.Length == 0
                ? default
                : MemoryPackSerializer.Deserialize<WireFrameSyncMetrics>(payload);
        }

        private static ArraySegment<byte> ToSegment(byte[] bytes)
        {
            return new ArraySegment<byte>(bytes ?? Array.Empty<byte>());
        }

        private static ReadOnlySpan<byte> ToSpan(ArraySegment<byte> payload)
        {
            return payload.Array == null
                ? ReadOnlySpan<byte>.Empty
                : new ReadOnlySpan<byte>(payload.Array, payload.Offset, payload.Count);
        }
    }
}
