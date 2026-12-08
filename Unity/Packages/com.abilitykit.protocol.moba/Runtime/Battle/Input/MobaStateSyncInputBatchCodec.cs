using System;
using System.Linq;
using MemoryPack;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Protocol.Moba
{
    /// <summary>
    /// 同 Tick 有序输入的有界传输合同。先检查所有长度，再分配 DTO；
    /// 入队不代表执行或输入终结，来源身份仍由宿主验证。
    /// </summary>
    public static class MobaStateSyncInputBatchCodec
    {
        /// <summary>
        /// 独立消息身份及集合、字节预算。
        /// </summary>
        public const int OpCode = 2007, MaxCommands = 8, MaxBytes = 16384, MaxCommandBytes = 1024;

        /// <summary>
        /// 解码原批次入队应答。入队 Tick 不充当输入终结或已提交权威帧。
        /// </summary>
        public static MobaStateSyncInputBatchResponse DecodeResponse(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > 1024) throw new ArgumentException("Invalid batch response size.");
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(bytes, state);
            try
            {
                MobaSkillRecoveryCodec.Header(ref reader, 5);
                reader.ReadValue<bool>();
                reader.ReadValue<int>(); reader.ReadValue<int>(); reader.ReadValue<int>();
                Text(ref reader, 128);
                if (reader.Remaining != 0) throw new ArgumentException("Trailing batch response bytes.");
            }
            finally { reader.Dispose(); }
            var response = MemoryPackSerializer.Deserialize<MobaStateSyncInputBatchResponse>(bytes);
            if (response.RequestedTick < 0 || response.AdmissionTick < 0 || response.ServerTick < 0)
                throw new ArgumentException("Invalid batch response tick.");
            return response;
        }

        /// <summary>
        /// 验证完整批次后编码，不接受空 Tick 的网络请求。
        /// </summary>
        public static byte[] Encode(in MobaStateSyncInputBatchRequest value)
        {
            Validate(in value);
            var bytes = MemoryPackSerializer.Serialize(value);
            if (bytes.Length > MaxBytes) throw new ArgumentException("Batch byte budget exceeded.");
            return bytes;
        }

        /// <summary>
        /// 分配前检查文本、数组及嵌套技能载荷，拒绝截断和尾随数据。
        /// </summary>
        public static MobaStateSyncInputBatchRequest Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxBytes) throw new ArgumentException("Invalid batch size.");
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(bytes, state);
            try
            {
                MobaSkillRecoveryCodec.Header(ref reader, 10);
                Text(ref reader, 4096); Text(ref reader, 128); Text(ref reader, 128);
                reader.ReadValue<ulong>(); reader.ReadValue<uint>(); reader.ReadValue<Guid>();
                reader.ReadValue<int>(); reader.ReadValue<int>(); reader.ReadValue<int>();
                var count = MobaSkillRecoveryCodec.Count(ref reader, MaxCommands);
                if (count == 0) throw new ArgumentException("Empty network batch.");
                for (var i = 0; i < count; i++)
                {
                    MobaSkillRecoveryCodec.Header(ref reader, 3);
                    reader.ReadValue<long>(); reader.ReadValue<int>();
                    var length = MobaSkillRecoveryCodec.Count(ref reader, MaxCommandBytes);
                    if (length == 0 || length > reader.Remaining) throw new ArgumentException("Invalid command length.");
                    reader.Advance(length);
                }
                if (reader.Remaining != 0) throw new ArgumentException("Trailing batch bytes.");
            }
            finally { reader.Dispose(); }
            var value = MemoryPackSerializer.Deserialize<MobaStateSyncInputBatchRequest>(bytes);
            Validate(in value);
            return value;
        }

        /// <summary>
        /// 仅准入方向移动与无附载 Press，并保持原序号、版本和请求 Tick。
        /// </summary>
        public static void Validate(in MobaStateSyncInputBatchRequest value)
        {
            if (string.IsNullOrWhiteSpace(value.SessionToken) || value.SessionToken.Length > 4096 ||
                string.IsNullOrWhiteSpace(value.RoomId) || value.RoomId.Length > 128 ||
                string.IsNullOrWhiteSpace(value.BattleId) || value.BattleId.Length > 128 ||
                value.WorldId == 0 || value.PlayerId == 0 || value.InputGeneration == Guid.Empty ||
                value.ActorId <= 0 || value.EntityVersion <= 0 || value.RequestedTick <= 0 ||
                value.Commands == null || value.Commands.Length < 1 || value.Commands.Length > MaxCommands)
                throw new ArgumentException("Incomplete batch identity.");
            long previous = 0;
            foreach (var command in value.Commands)
            {
                if (command.Sequence <= 0 || previous != 0 && (previous == long.MaxValue || command.Sequence != previous + 1) ||
                    command.Payload == null || command.Payload.Length == 0 || command.Payload.Length > MaxCommandBytes)
                    throw new ArgumentException("Invalid batch command.");
                previous = command.Sequence;
                InspectCommand(command.InputOpCode, command.Payload);
                if (command.InputOpCode == 3003)
                {
                    MobaMoveCodec.Deserialize(command.Payload, out var x, out var z);
                    if (!(Math.Abs(x) <= 1 && Math.Abs(z) <= 1)) throw new ArgumentException("Invalid direction.");
                }
                else
                {
                    var press = MemoryPackSerializer.Deserialize<SkillInputEvent>(command.Payload);
                    if (press.Phase != SkillInputPhase.Press || press.Slot <= 0 || press.Slot > 21 || press.OpCode != 0 ||
                        press.Payload != null || press.InputSequence != command.Sequence || press.EntityVersion != value.EntityVersion ||
                        press.TargetFrame != value.RequestedTick ||
                        new[] { press.AimPos.X, press.AimPos.Y, press.AimPos.Z, press.AimDir.X, press.AimDir.Y, press.AimDir.Z }
                            .Any(number => float.IsNaN(number) || float.IsInfinity(number)))
                        throw new ArgumentException("Invalid batch Press.");
                }
            }
        }

        private static void InspectCommand(int opCode, byte[] bytes)
        {
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(bytes, state);
            try
            {
                if (opCode == 3003)
                {
                    /*
                     * 正式 Move 是无托管字段的结构体，MemoryPack 按原八字节布局写入。
                     */
                    reader.ReadValue<float>(); reader.ReadValue<float>();
                }
                else if (opCode == 3020)
                {
                    MobaSkillRecoveryCodec.Header(ref reader, 13);
                    reader.ReadValue<int>(); reader.ReadValue<SkillInputPhase>(); reader.ReadValue<int>(); reader.ReadValue<int>();
                    reader.ReadValue<AbilityKit.Core.Mathematics.Vec3>(); reader.ReadValue<AbilityKit.Core.Mathematics.Vec3>();
                    reader.ReadValue<int>();
                    if (reader.ReadUnmanaged<int>() != -1) throw new ArgumentException("Press attachment is forbidden.");
                    reader.ReadValue<int>(); reader.ReadValue<int>(); reader.ReadValue<long>(); reader.ReadValue<int>(); reader.ReadValue<int>();
                }
                else throw new ArgumentException("Unsupported batch opcode.");
                if (reader.Remaining != 0) throw new ArgumentException("Trailing command bytes.");
            }
            finally { reader.Dispose(); }
        }

        private static void Text(ref MemoryPackReader reader, int maximum)
        {
            var inspect = reader;
            var length = inspect.ReadUnmanaged<int>();
            if (length >= 0)
            {
                if (length > maximum || (long)length * 2 > inspect.Remaining) throw new ArgumentException("Text budget exceeded.");
            }
            else if (length != -1)
            {
                var count = inspect.ReadUnmanaged<int>();
                if (count < 0 || count > maximum || ~length > maximum * 4 || ~length > inspect.Remaining)
                    throw new ArgumentException("Text budget exceeded.");
            }
            reader.ReadString();
        }
    }
}
