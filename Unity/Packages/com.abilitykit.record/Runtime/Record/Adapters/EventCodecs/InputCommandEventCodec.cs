using MemoryPack;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Recording.Core;

namespace AbilityKit.Core.Recording.Adapters.EventCodecs
{
    /// <summary>
    /// 在玩家输入命令与轨道事件负载之间转换；帧号存放在事件外层。
    /// </summary>
    public static class InputCommandEventCodec
    {
        /// <summary>
        /// 将玩家标识、操作码和负载编码为 MemoryPack 数据，不写入帧号。
        /// </summary>
        public static byte[] Encode(in PlayerInputCommand cmd)
        {
            var payload = new InputCommandEventPayload(cmd.Player.Value, cmd.OpCode, cmd.Payload);
            return MemoryPackSerializer.Serialize(payload);
        }

        /// <summary>
        /// 解码输入负载，并使用调用方提供的帧号构造命令；解码异常向外传播。
        /// </summary>
        public static PlayerInputCommand Decode(FrameIndex frame, byte[] payload)
        {
            var p = MemoryPackSerializer.Deserialize<InputCommandEventPayload>(payload);
            return new PlayerInputCommand(frame, new PlayerId(p.PlayerId), p.OpCode, p.PayloadBytes);
        }

        /// <summary>
        /// 将输入写入其所属帧；写入器为空时不编码也不写入。
        /// </summary>
        public static void Write(IEventTrackWriter writer, in PlayerInputCommand cmd)
        {
            if (writer == null) return;
            writer.Append(cmd.Frame, RecordEventTypes.InputCommand, Encode(in cmd));
        }

        /// <summary>
        /// 类型匹配时按事件帧号解码；类型不符返回默认值和假，解码异常不被吞掉。
        /// </summary>
        public static bool TryRead(in RecordEvent e, out PlayerInputCommand cmd)
        {
            if (e.EventType != RecordEventTypes.InputCommand)
            {
                cmd = default;
                return false;
            }

            cmd = Decode(e.Frame, e.Payload);
            return true;
        }
    }

    /// <summary>
    /// MemoryPack 输入事件负载，不包含帧号。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct InputCommandEventPayload
    {
        /// <summary>
        /// 标识发送此输入的玩家。
        /// </summary>
        [MemoryPackOrder(0)] public readonly string PlayerId;
        /// <summary>
        /// 输入操作码，由业务解释。
        /// </summary>
        [MemoryPackOrder(1)] public readonly int OpCode;
        /// <summary>
        /// 输入原始字节数组；只读字段不使数组内容不可变。
        /// </summary>
        [MemoryPackOrder(2)] public readonly byte[] PayloadBytes;

        /// <summary>
        /// 保存输入字段，不复制字节数组。
        /// </summary>
        [MemoryPackConstructor]
        public InputCommandEventPayload(string playerId, int opCode, byte[] payloadBytes)
        {
            PlayerId = playerId;
            OpCode = opCode;
            PayloadBytes = payloadBytes;
        }
    }
}
