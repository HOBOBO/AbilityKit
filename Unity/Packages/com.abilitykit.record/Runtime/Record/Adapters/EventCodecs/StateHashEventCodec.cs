using MemoryPack;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Core.Recording.Core;

namespace AbilityKit.Core.Recording.Adapters.EventCodecs
{
    /// <summary>
    /// 在状态哈希采样值与轨道事件负载之间转换，不负责计算哈希。
    /// </summary>
    public static class StateHashEventCodec
    {
        /// <summary>
        /// 将状态哈希版本及原始值编码为 MemoryPack 数据。
        /// </summary>
        public static byte[] Encode(int version, WorldStateHash hash)
        {
            var payload = new StateHashEventPayload(version, hash.Value);
            return MemoryPackSerializer.Serialize(payload);
        }

        /// <summary>
        /// 解出版本和状态哈希；解码异常向外传播。
        /// </summary>
        public static void Decode(byte[] payload, out int version, out WorldStateHash hash)
        {
            var p = MemoryPackSerializer.Deserialize<StateHashEventPayload>(payload);
            version = p.Version;
            hash = new WorldStateHash(p.Hash);
        }

        /// <summary>
        /// 将采样写入指定帧；写入器为空时不编码也不写入。
        /// </summary>
        public static void Write(IEventTrackWriter writer, FrameIndex frame, int version, WorldStateHash hash)
        {
            if (writer == null) return;
            writer.Append(frame, RecordEventTypes.StateHashSample, Encode(version, hash));
        }

        /// <summary>
        /// 仅解码状态哈希事件；其他类型返回假并重置输出，匹配类型的解码异常向外传播。
        /// </summary>
        public static bool TryRead(in RecordEvent e, out int version, out WorldStateHash hash)
        {
            if (e.EventType != RecordEventTypes.StateHashSample)
            {
                version = 0;
                hash = default;
                return false;
            }

            Decode(e.Payload, out version, out hash);
            return true;
        }
    }

    /// <summary>
    /// MemoryPack 状态哈希采样负载，帧号由外层事件记录。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct StateHashEventPayload
    {
        /// <summary>
        /// 哈希采样的版本号，由写入方提供。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int Version;
        /// <summary>
        /// 哈希的无符号原始值。
        /// </summary>
        [MemoryPackOrder(1)] public readonly uint Hash;

                /// <summary>
                /// 保存版本和哈希原始值，不验证版本兼容性。
                /// </summary>
                public StateHashEventPayload(int version, uint hash)
        {
            Version = version;
            Hash = hash;
        }
    }
}
