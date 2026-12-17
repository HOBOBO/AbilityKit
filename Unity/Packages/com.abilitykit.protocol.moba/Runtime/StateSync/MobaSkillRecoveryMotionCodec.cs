using System;
using MemoryPack;

namespace AbilityKit.Protocol.Moba.StateSync
{
    /// <summary>
    /// 有限受管运动的独立版本边界。公共基线复用已有值布局，
    /// 活动来源、顺序和碰撞覆盖由本版本显式提供，不改变 v1 的准入含义。
    /// </summary>
    public static class MobaSkillRecoveryMotionCodec
    {
        /// <summary>
        /// 独立目录身份、业务版本与来源预算；Room 外层版本保持不变。
        /// </summary>
        public const int OpCode = 4024, Version = 2, MaxSources = 2;

        /// <summary>
        /// 读取根布局与业务版本后分流；未知版本不退化为空来源或 v1。
        /// </summary>
        public static int ReadVersion(byte[] bytes)
        {
            CheckSize(bytes);
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(bytes, state);
            try
            {
                if (!reader.TryReadObjectHeader(out var members)) throw new ArgumentException("Missing recovery root.");
                var version = reader.ReadUnmanaged<int>();
                if ((version == 1 && members == 19) || (version == Version && members == 7) || ((version == 3 || version == 4) && members == 13) || (version == 5 && members == 3)) return version;
                throw new ArgumentException("Unsupported recovery version or layout.");
            }
            finally { reader.Dispose(); }
        }

        /// <summary>
        /// 编码完整值截面；领域资格由 MOBA 适配器统一预检。
        /// </summary>
        public static byte[] Encode(in MobaSkillRecoveryPayloadV2 value)
        {
            Validate(in value);
            var bytes = MemoryPackSerializer.Serialize(value);
            CheckSize(bytes);
            return bytes;
        }

        /// <summary>
        /// 反序列化前逐项检查嵌套集合和字符串预算，不接受截断、空集合替代或尾随字节。
        /// </summary>
        public static MobaSkillRecoveryPayloadV2 Decode(byte[] bytes)
        {
            CheckSize(bytes);
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(bytes, state);
            try
            {
                InspectPayload(ref reader);
                if (reader.Remaining != 0) throw new ArgumentException("Trailing motion recovery data.");
            }
            finally { reader.Dispose(); }
            var value = MemoryPackSerializer.Deserialize<MobaSkillRecoveryPayloadV2>(bytes);
            Validate(in value);
            return value;
        }

        /* 嵌套版本复用同一只读字节边界，不重新解释 v2 的恢复资格。 */
        internal static void InspectPayload(ref MemoryPackReader reader, bool movement = false)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 7);
            if (reader.ReadUnmanaged<int>() != (movement ? 4 : Version)) throw new ArgumentException("Unsupported motion recovery version.");
            MobaSkillRecoveryCodec.InspectPayload(ref reader, movement);
            var sources = MobaSkillRecoveryCodec.Count(ref reader, MaxSources);
            for (var index = 0; index < sources; index++) InspectSource(ref reader);
            var bindings = MobaSkillRecoveryCodec.Count(ref reader, MobaSkillRecoveryCodec.MaxRoles);
            for (var index = 0; index < bindings; index++)
            {
                MobaSkillRecoveryCodec.Header(ref reader, 5);
                reader.ReadUnmanaged<int>();
                var members = MobaSkillRecoveryCodec.Count(ref reader, MaxSources + 1);
                for (var member = 0; member < members; member++) reader.ReadUnmanaged<int>();
                reader.ReadUnmanaged<bool>();
                reader.ReadValue<MobaSkillRecoveryCollision>();
                reader.ReadUnmanaged<int>();
            }
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<float>();
            var colliders = MobaSkillRecoveryCodec.Count(ref reader, MobaSkillRecoveryCodec.MaxRoles);
            for (var index = 0; index < colliders; index++) reader.ReadValue<MobaSkillRecoveryMotionCollider>();
        }

        private static void InspectSource(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 12);
            MobaSkillRecoveryCodec.Fingerprint(ref reader);
            for (var field = 0; field < 4; field++) reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<long>();
            InspectOrigin(ref reader);
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<long>();
            reader.ReadValue<MobaSkillRecoveryFixedDelta>();
        }

        internal static void InspectOrigin(ref MemoryPackReader reader)
        {
            MobaSkillRecoveryCodec.Header(ref reader, 19);
            for (var field = 0; field < 6; field++) reader.ReadUnmanaged<int>();
            for (var field = 0; field < 4; field++) reader.ReadUnmanaged<long>();
            for (var field = 0; field < 3; field++) reader.ReadUnmanaged<int>();
            var inspect = reader;
            var length = inspect.ReadUnmanaged<int>();
            if (length == -1 || length == 0) reader.ReadString();
            else MobaSkillRecoveryCodec.Fingerprint(ref reader);
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<bool>();
            reader.ReadUnmanaged<long>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<long>();
        }

        private static void CheckSize(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MobaSkillRecoveryCodec.MaxBytes)
                throw new ArgumentException("Invalid motion recovery size.");
        }

        private static void Validate(in MobaSkillRecoveryPayloadV2 value)
        {
            MobaSkillRecoveryCodec.Validate(in value.Baseline);
            if (value.Version != Version || value.Sources == null || value.Sources.Length > MaxSources ||
                value.Bindings == null || value.Bindings.Length != value.Baseline.Roles.Length ||
                value.Colliders == null || value.Colliders.Length != value.Baseline.Roles.Length ||
                value.Baseline.Casts.Length != 0 || value.Baseline.Projectiles.Length != 0 ||
                value.Baseline.RetiredLinks.Length != 0 || float.IsNaN(value.GridCellSize) ||
                float.IsInfinity(value.GridCellSize) || value.GridCellSize <= 0)
                throw new ArgumentException("Incomplete finite motion recovery.");
            foreach (var source in value.Sources)
                if (string.IsNullOrWhiteSpace(source.Kind) || source.Kind.Length > 128 ||
                    (source.Source.RuntimeKind?.Length ?? 0) > 128)
                    throw new ArgumentException("Invalid motion source string.");
            foreach (var binding in value.Bindings)
                if (binding.Order == null || binding.Order.Length > MaxSources + 1)
                    throw new ArgumentException("Invalid motion source order.");
        }
    }
}
