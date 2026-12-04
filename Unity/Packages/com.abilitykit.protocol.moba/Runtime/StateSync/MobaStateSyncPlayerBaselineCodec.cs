using System;
using System.Collections.Generic;
using MemoryPack;

namespace AbilityKit.Protocol.Moba.StateSync
{
    /// <summary>
    /// 同一权威截面的完整玩家绑定与技能投影；不承载 GM 授权或帧同步游标。
    /// </summary>
    public static class MobaStateSyncPlayerBaselineCodec
    {
        /// <summary>
        /// 正式目录分配的组合载体标识及版本。
        /// </summary>
        public const int OpCode = 4022, SchemaVersion = 1;
        /// <summary>
        /// 接收预算；首批完整投影不意味着已通过该规模的容量验收。
        /// </summary>
        public const int MaxBytes = 4194304, MaxPlayers = 256, MaxSlots = 21, MaxSkills = MaxPlayers * MaxSlots;

        /// <summary>
        /// 包装既有投影，完整空集合仍有明确编码。
        /// </summary>
        public static byte[] Encode(int opCode, int schemaVersion, byte[] projection,
            MobaStateSyncPlayerBinding[] players, byte[] skills)
        {
            var value = new MobaStateSyncPlayerBaselinePayload { Version = SchemaVersion,
                ProjectionOpCode = opCode, ProjectionSchemaVersion = schemaVersion,
                Projection = projection, Players = players, Skills = skills };
            Validate(in value);
            var bytes = MemoryPackSerializer.Serialize(value);
            if (bytes.Length > MaxBytes) throw new ArgumentException("Player baseline exceeds byte budget.");
            return bytes;
        }

        /// <summary>
        /// 解码完整基线；拒绝缺失、旧版本、重复身份和非法槽位，不将失败解释为空状态。
        /// </summary>
        public static MobaStateSyncPlayerBaselinePayload Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxBytes)
                throw new ArgumentException("Invalid player baseline size.");
            ValidateAllocationBounds(bytes);
            var value = MemoryPackSerializer.Deserialize<MobaStateSyncPlayerBaselinePayload>(bytes);
            Validate(in value);
            return value;
        }

        /*
         * 在 MemoryPack 分配数组前检查版本化布局的集合头；消费正式 Reader，
         * 只约束本载体及复用 SkillState 的条目数，不复制序列化实现。
         */
        private static void ValidateAllocationBounds(byte[] bytes)
        {
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(bytes, state);
            try
            {
                if (!reader.TryReadObjectHeader(out var members) || members != 6 || reader.ReadUnmanaged<int>() != SchemaVersion)
                    throw new ArgumentException("Unsupported player baseline layout.");
                reader.ReadUnmanaged<int>(); reader.ReadUnmanaged<int>();
                SkipArray(ref reader, MaxBytes, 1);
                var players = ReadCount(ref reader, MaxPlayers);
                for (int index = 0; index < players; index++)
                {
                    if (!reader.TryReadObjectHeader(out members) || members != 11)
                        throw new ArgumentException("Unsupported player binding layout.");
                    var inspect = reader;
                    var length = inspect.ReadUnmanaged<int>();
                    if (length < -1)
                    {
                        var characters = inspect.ReadUnmanaged<int>();
                        if (characters < 0 || characters > 128 || ~length > 512)
                            throw new ArgumentException("Player identity exceeds budget.");
                    }
                    else if (length < 0 || length > 128) throw new ArgumentException("Invalid player identity size.");
                    reader.ReadString();
                    for (int field = 0; field < 8; field++) reader.ReadUnmanaged<int>();
                    SkipArray(ref reader, MaxSlots, sizeof(int));
                    SkipArray(ref reader, MaxSlots, sizeof(int));
                }
                var skillBytes = ReadCount(ref reader, MaxBytes);
                if (skillBytes <= 0 || skillBytes > reader.Remaining) throw new ArgumentException("Invalid skill bytes.");
                reader.GetRemainingSource(out var source, out _);
                var skills = new MemoryPackReader(source.Slice(0, skillBytes), state);
                try
                {
                    if (!skills.TryReadObjectHeader(out members) || members != 1)
                        throw new ArgumentException("Unsupported skill baseline layout.");
                    ReadCount(ref skills, MaxSkills);
                }
                finally { skills.Dispose(); }
                reader.Advance(skillBytes);
                if (reader.Remaining != 0) throw new ArgumentException("Trailing player baseline data.");
            }
            finally { reader.Dispose(); }
        }

        private static int ReadCount(ref MemoryPackReader reader, int maximum)
        {
            if (!reader.TryReadCollectionHeader(out var count) || count < 0 || count > maximum)
                throw new ArgumentException("Collection exceeds baseline budget.");
            return count;
        }

        private static void SkipArray(ref MemoryPackReader reader, int maximum, int elementBytes)
        {
            var length = checked(ReadCount(ref reader, maximum) * elementBytes);
            if (length > reader.Remaining) throw new ArgumentException("Truncated baseline collection.");
            reader.Advance(length);
        }

        private static void Validate(in MobaStateSyncPlayerBaselinePayload value)
        {
            if (value.Version != SchemaVersion || value.ProjectionOpCode <= 0 || value.ProjectionOpCode == OpCode ||
                value.ProjectionSchemaVersion < 0 || value.Projection == null || value.Projection.Length > MaxBytes ||
                value.Players == null || value.Players.Length > MaxPlayers || value.Skills == null ||
                value.Skills.Length == 0 || value.Skills.Length > MaxBytes)
                throw new ArgumentException("Incomplete player baseline.");
            var players = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var actors = new Dictionary<int, Dictionary<int, int>>();
            foreach (var player in value.Players)
            {
                if (string.IsNullOrWhiteSpace(player.PlayerId) || player.PlayerId.Length > 128 || !players.Add(player.PlayerId) ||
                    player.Slots == null || player.SkillIds == null || player.Slots.Length != player.SkillIds.Length ||
                    player.Slots.Length > MaxSlots)
                    throw new ArgumentException("Invalid player binding.");
                if (player.ActorId == 0)
                {
                    if (player.EntityVersion != 0 || player.HeroId != 0 || player.AttributeTemplateId != 0 ||
                        player.Level != 0 || player.BasicAttackSkillId != 0 || player.BasicAttackSlot != 0 || player.Slots.Length != 0)
                        throw new ArgumentException("Invalid unbound player.");
                    continue;
                }
                if (player.ActorId < 0 || player.EntityVersion <= 0 || player.TeamId <= 0 || player.HeroId <= 0 ||
                    player.AttributeTemplateId <= 0 || player.Level <= 0 || player.BasicAttackSkillId <= 0 ||
                    player.BasicAttackSlot <= 0 || player.BasicAttackSlot > MaxSlots || actors.ContainsKey(player.ActorId))
                    throw new ArgumentException("Invalid bound actor.");
                var slots = new Dictionary<int, int> { [player.BasicAttackSlot] = player.BasicAttackSkillId };
                for (int index = 0; index < player.Slots.Length; index++)
                {
                    if (player.Slots[index] <= 0 || player.Slots[index] > MaxSlots || player.SkillIds[index] <= 0 || slots.ContainsKey(player.Slots[index]))
                        throw new ArgumentException("Invalid skill slot.");
                    slots.Add(player.Slots[index], player.SkillIds[index]);
                }
                actors.Add(player.ActorId, slots);
            }
            var skills = MobaSkillStateSnapshotCodec.Deserialize(value.Skills);
            if (skills.Length > MaxSkills) throw new ArgumentException("Skill baseline exceeds entry budget.");
            var seen = new HashSet<long>();
            foreach (var skill in skills)
                if (!actors.TryGetValue(skill.ActorId, out var slots) || !slots.TryGetValue(skill.Slot, out var skillId) || skill.SkillId != skillId ||
                    skill.Level <= 0 || !seen.Add(((long)skill.ActorId << 32) | (uint)skill.Slot) ||
                    skill.ServerTimeMs < 0 || skill.CooldownRemainingMs < 0 || skill.CooldownTotalMs < skill.CooldownRemainingMs ||
                    skill.CooldownEndTimeMs < 0 || skill.MaxCharges <= 0 || skill.CurrentCharges < 0 || skill.CurrentCharges > skill.MaxCharges ||
                    skill.ChargeRecoveryRemainingMs < 0 || skill.SharedCooldownRemainingMs < 0 || skill.GlobalCooldownRemainingMs < 0 ||
                    skill.CastElapsedMs < 0 || skill.CastTotalMs < 0 || skill.CastTier < 0 || skill.CastMaxTier < 0 ||
                    !Enum.IsDefined(typeof(MobaSkillAvailabilityState), skill.Availability) ||
                    (skill.CastingState.HasValue && !Enum.IsDefined(typeof(MobaSkillCastingState), skill.CastingState.Value)))
                    throw new ArgumentException("Invalid skill baseline entry.");
            int expected = 0;
            foreach (var slots in actors.Values) expected += slots.Count;
            if (seen.Count != expected) throw new ArgumentException("Incomplete skill baseline.");
        }
    }
}
