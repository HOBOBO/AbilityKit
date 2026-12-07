using System;
using System.Collections.Generic;
using MemoryPack;

namespace AbilityKit.Protocol.Moba.StateSync
{
    /// <summary>
    /// N1 有限技能恢复截面的有界协议边界。缺失不是空名单，身份和依赖仍由接收宿主及领域预检。
    /// 本载荷独立于帧同步检查点和普通移动证明。
    /// </summary>
    public static class MobaSkillRecoveryCodec
    {
        /// <summary>
        /// 独立版本及硬限额；不是规模验收结论。
        /// </summary>
        public const int OpCode = 4023, Version = 1, MaxBytes = 524288, MaxRoles = 2, MaxContexts = 32, MaxSlots = 21;

        /// <summary>
        /// 编码完整有限截面；未知状态由供给方拒绝捕获，不能伪装为空数组。
        /// </summary>
        public static byte[] Encode(in MobaSkillRecoveryPayload value)
        {
            Validate(in value);
            var bytes = MemoryPackSerializer.Serialize(value);
            if (bytes.Length > MaxBytes) throw new ArgumentException("Skill recovery exceeds byte budget.");
            return bytes;
        }

        /// <summary>
        /// 分配前检查所有集合和字符串长度；拒绝未知布局、截断及尾随数据。
        /// </summary>
        public static MobaSkillRecoveryPayload Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxBytes)
                throw new ArgumentException("Invalid skill recovery size.");
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(bytes, state);
            try
            {
                InspectPayload(ref reader);
                if (reader.Remaining != 0) throw new ArgumentException("Trailing skill recovery data.");
            }
            finally { reader.Dispose(); }
            var value = MemoryPackSerializer.Deserialize<MobaSkillRecoveryPayload>(bytes);
            Validate(in value);
            return value;
        }

        internal static void Header(ref MemoryPackReader reader, int count)
        {
            if (!reader.TryReadObjectHeader(out var members) || members != count)
                throw new ArgumentException("Unsupported skill recovery layout.");
        }

        internal static int Count(ref MemoryPackReader reader, int maximum)
        {
            if (!reader.TryReadCollectionHeader(out var count) || count < 0 || count > maximum)
                throw new ArgumentException("Skill recovery collection exceeds budget.");
            return count;
        }

        internal static void Fingerprint(ref MemoryPackReader reader)
        {
            var inspect = reader;
            var length = inspect.ReadUnmanaged<int>();
            if (length < -1)
            {
                var characters = inspect.ReadUnmanaged<int>();
                if (characters <= 0 || characters > 128 || ~length > 512)
                    throw new ArgumentException("Invalid skill configuration fingerprint size.");
            }
            else if (length <= 0 || length > 128)
                throw new ArgumentException("Invalid skill configuration fingerprint size.");
            reader.ReadString();
        }

        private static void InspectPolicy(ref MemoryPackReader reader)
        {
            Header(ref reader, 2);
            reader.ReadUnmanaged<int>();
            var suppressed = Count(ref reader, 16);
            for (var index = 0; index < suppressed; index++)
                reader.ReadUnmanaged<int>();
        }

        private static void InspectMotion(ref MemoryPackReader reader, bool movement)
        {
            Header(ref reader, movement ? 33 : 28);
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<float>();
            var policy = Count(ref reader, 16);
            for (var index = 0; index < policy; index++)
                InspectPolicy(ref reader);
            reader.ReadUnmanaged<bool>();
            if (movement)
            {
                reader.ReadUnmanaged<float>(); reader.ReadUnmanaged<float>(); reader.ReadUnmanaged<float>();
            }
            reader.ReadUnmanaged<float>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<bool>();
            if (movement) { reader.ReadUnmanaged<float>(); reader.ReadUnmanaged<float>(); }
        }

        private static void InspectRole(ref MemoryPackReader reader, bool movement)
        {
            Header(ref reader, 7);
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<long>();
            reader.ReadUnmanaged<long>();
            reader.ReadValue<MobaSkillRecoveryPose>();
            InspectMotion(ref reader, movement);
            var slots = Count(ref reader, 21);
            for (var index = 0; index < slots; index++)
                reader.ReadValue<MobaSkillRecoverySlot>();
        }

        internal static void InspectPayload(ref MemoryPackReader reader, bool movement = false)
        {
            Header(ref reader, 19);
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<int>();
            reader.ReadUnmanaged<long>();
            reader.ReadUnmanaged<long>();
            reader.ReadUnmanaged<long>();
            Fingerprint(ref reader);
            var colliderActorOrder = Count(ref reader, 2);
            for (var index = 0; index < colliderActorOrder; index++)
                reader.ReadUnmanaged<int>();
            var roles = Count(ref reader, 2);
            for (var index = 0; index < roles; index++)
                InspectRole(ref reader, movement);
            var contexts = Count(ref reader, 32);
            for (var index = 0; index < contexts; index++)
                reader.ReadValue<MobaSkillRecoveryContext>();
            var casts = Count(ref reader, 1);
            for (var index = 0; index < casts; index++)
                InspectCast(ref reader);
            var projectiles = Count(ref reader, 1);
            for (var index = 0; index < projectiles; index++)
                reader.ReadValue<MobaSkillRecoveryProjectile>();
            var retiredLinks = Count(ref reader, 32);
            for (var index = 0; index < retiredLinks; index++)
                reader.ReadValue<MobaSkillRecoveryRetiredLink>();
        }

        private static void InspectCast(ref MemoryPackReader reader)
        {
            Header(ref reader, 28);
            for (var index = 0; index < 5; index++) reader.ReadUnmanaged<long>();
            for (var index = 0; index < 13; index++) reader.ReadUnmanaged<int>();
            for (var index = 0; index < 6; index++) reader.ReadUnmanaged<float>();
            for (var index = 0; index < 3; index++) reader.ReadUnmanaged<bool>();
            var entries = Count(ref reader, MaxContexts);
            for (var index = 0; index < entries; index++)
            {
                Header(ref reader, 8);
                reader.ReadUnmanaged<int>();
                Fingerprint(ref reader);
                for (var field = 0; field < 3; field++) reader.ReadUnmanaged<int>();
                reader.ReadUnmanaged<long>();
                reader.ReadUnmanaged<int>();
                reader.ReadUnmanaged<bool>();
            }
        }

        internal static void Validate(in MobaSkillRecoveryPayload value)
        {
            if (value.Version != Version || value.Tick < 0 || value.Mask == 0 || (value.Mask & (value.Mask - 1)) != 0 ||
                string.IsNullOrWhiteSpace(value.Fingerprint) || value.Fingerprint.Length > 128 ||
                value.NextActorId <= 0 || value.NextGeneration <= 0 || value.NextSourceId <= 0 ||
                value.NextProjectileId <= 0 || value.NextFilterKey <= 0 || value.NextContextId <= 0 ||
                value.NextRuntimeId <= 0 || value.NextRetainId <= 0 ||
                value.Roles == null || value.Roles.Length == 0 || value.Roles.Length > MaxRoles ||
                value.Contexts == null || value.Contexts.Length > MaxContexts ||
                value.Casts == null || value.Casts.Length > 1 || value.Projectiles == null || value.Projectiles.Length > 1 ||
                value.RetiredLinks == null || value.RetiredLinks.Length > MaxContexts)
                throw new ArgumentException("Incomplete skill recovery.");
            var ids = new HashSet<int>();
            foreach (var role in value.Roles)
            {
                if (role.ActorId <= 0 || role.ActorId >= value.NextActorId || role.EntityVersion <= 0 || !ids.Add(role.ActorId) ||
                    role.HpRaw < 0 || role.ManaRaw < 0 || role.Slots == null || role.Slots.Length > MaxSlots ||
                    role.Motion.Policy == null || role.Motion.Policy.Length > 16)
                    throw new ArgumentException("Invalid skill recovery role.");
                var slots = new HashSet<int>();
                foreach (var slot in role.Slots)
                    if (slot.Slot <= 0 || slot.Slot > MaxSlots || !slots.Add(slot.Slot) || slot.SkillId <= 0 || slot.Level <= 0 ||
                        slot.EndMs < 0 || slot.DurationMs < 0) throw new ArgumentException("Invalid skill recovery slot.");
                var groups = new HashSet<int>();
                foreach (var rule in role.Motion.Policy)
                    if (!groups.Add(rule.Group) || rule.Suppressed == null || rule.Suppressed.Length > 16)
                        throw new ArgumentException("Invalid motion policy.");
            }
            var contexts = new HashSet<long>();
            foreach (var context in value.Contexts)
                if (context.ContextId <= 0 || context.ContextId >= value.NextContextId || !contexts.Add(context.ContextId) ||
                    context.CreatedFrame < 0 || context.CreatedFrame > value.Tick ||
                    (context.IsEnded && (context.EndedFrame < context.CreatedFrame || context.EndedFrame > value.Tick)))
                    throw new ArgumentException("Invalid recovery context.");
            foreach (var cast in value.Casts)
            {
                if (cast.IntBlackboard == null || cast.IntBlackboard.Length > MaxContexts)
                    throw new ArgumentException("Invalid recovery integer blackboard.");
                var keys = new HashSet<int>();
                foreach (var entry in cast.IntBlackboard)
                    if (entry.KeyId <= 0 || !keys.Add(entry.KeyId) || string.IsNullOrWhiteSpace(entry.Name) ||
                        entry.Name.Length > 128 || entry.Scope != 0 || entry.ScopeOwnerId != 0 ||
                        entry.OwnerModuleId < 0 || (entry.Flags & ~15) != 0 || (entry.Flags & 1) == 0)
                        throw new ArgumentException("Invalid recovery integer blackboard entry.");
            }
            foreach (var flight in value.Projectiles)
                if (flight.Physics.Id <= 0 || flight.Physics.Id >= value.NextProjectileId ||
                    flight.Physics.Id != flight.Link.ProjectileId || flight.Link.ActorId <= 0 ||
                    flight.Link.ActorId >= value.NextActorId || !ids.Add(flight.Link.ActorId) || flight.Link.EntityVersion <= 0 ||
                    flight.Physics.CollisionLayerMask != value.Mask)
                    throw new ArgumentException("Invalid recovery projectile identity.");
        }
    }
}
