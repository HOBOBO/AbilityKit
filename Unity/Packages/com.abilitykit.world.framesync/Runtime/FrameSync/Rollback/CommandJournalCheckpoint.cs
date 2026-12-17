using System;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 标识进程内逆命令日志的一个位置，只保存代次及下一序号，不包含命令数据。
    /// </summary>
    public readonly struct CommandJournalCheckpoint
    {
        /// <summary>
        /// 当前日志检查点载荷版本。
        /// </summary>
        public const int CurrentVersion = 1;

        /// <summary>
        /// 保存检查点版本、日志代次与边界序号；恢复时才验证是否可用。
        /// </summary>
        public CommandJournalCheckpoint(int version, int epoch, long nextOrder)
        {
            Version = version;
            Epoch = epoch;
            NextOrder = nextOrder;
        }

        /// <summary>
        /// 检查点载荷版本，以区分不同格式。
        /// </summary>
        public int Version { get; }

        /// <summary>
        /// 捕获检查点时的日志代次，清空前后的检查点不可互换。
        /// </summary>
        public int Epoch { get; }

        /// <summary>
        /// 捕获时下一条命令将获得的序号，也是待撤销日志后缀的起始边界。
        /// </summary>
        public long NextOrder { get; }
    }

    /// <summary>
    /// 读写固定长度、小端编码的进程内日志检查点。
    /// </summary>
    public static class CommandJournalCheckpointCodec
    {
        private const int Magic = 0x434A5242;
        private const int PayloadLength = 20;

        /// <summary>
        /// 将检查点写入新的字节数组，不验证对应日志是否仍然可恢复。
        /// </summary>
        public static byte[] Encode(in CommandJournalCheckpoint checkpoint)
        {
            var payload = new byte[PayloadLength];
            WriteInt32(payload, 0, Magic);
            WriteInt32(payload, 4, checkpoint.Version);
            WriteInt32(payload, 8, checkpoint.Epoch);
            WriteInt64(payload, 12, checkpoint.NextOrder);
            return payload;
        }

        /// <summary>
        /// 检查载荷长度、魔数和格式版本后解码；日志代次与保留边界另行检验。
        /// </summary>
        public static CommandJournalCheckpoint Decode(byte[] payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (payload.Length != PayloadLength)
            {
                throw new ArgumentException(
                    $"Invalid command journal checkpoint length. expected={PayloadLength} actual={payload.Length}",
                    nameof(payload));
            }

            var magic = ReadInt32(payload, 0);
            if (magic != Magic)
            {
                throw new ArgumentException("Invalid command journal checkpoint magic.", nameof(payload));
            }

            var checkpoint = new CommandJournalCheckpoint(
                ReadInt32(payload, 4),
                ReadInt32(payload, 8),
                ReadInt64(payload, 12));
            if (checkpoint.Version != CommandJournalCheckpoint.CurrentVersion)
            {
                throw new NotSupportedException(
                    $"Unsupported command journal checkpoint version: {checkpoint.Version}");
            }

            return checkpoint;
        }

        private static void WriteInt32(byte[] bytes, int offset, int value)
        {
            unchecked
            {
                bytes[offset] = (byte)value;
                bytes[offset + 1] = (byte)(value >> 8);
                bytes[offset + 2] = (byte)(value >> 16);
                bytes[offset + 3] = (byte)(value >> 24);
            }
        }

        private static int ReadInt32(byte[] bytes, int offset)
        {
            unchecked
            {
                return bytes[offset]
                    | (bytes[offset + 1] << 8)
                    | (bytes[offset + 2] << 16)
                    | (bytes[offset + 3] << 24);
            }
        }

        private static void WriteInt64(byte[] bytes, int offset, long value)
        {
            unchecked
            {
                for (var i = 0; i < 8; i++)
                {
                    bytes[offset + i] = (byte)(value >> (i * 8));
                }
            }
        }

        private static long ReadInt64(byte[] bytes, int offset)
        {
            unchecked
            {
                ulong value = 0;
                for (var i = 0; i < 8; i++)
                {
                    value |= (ulong)bytes[offset + i] << (i * 8);
                }

                return (long)value;
            }
        }
    }
}
