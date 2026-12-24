using System;
using System.Collections.Generic;
using AbilityKit.Ability.Host;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    internal sealed class BattlePlayerLoadoutStore
    {
        private readonly Dictionary<string, MobaPlayerLoadout> _runtimeLoadouts =
            new Dictionary<string, MobaPlayerLoadout>(StringComparer.OrdinalIgnoreCase);

        public int Revision { get; private set; }
        private MobaStateSyncPlayerBinding[] _bindings;

        /// <summary>
        /// 完整替换已提交名单，仅内容或身份变化推进修订；缺席及未绑定玩家不回退到启动英雄。
        /// </summary>
        public bool ApplyComplete(MobaStateSyncPlayerBinding[] bindings, MobaPlayerLoadout[] startupLoadouts)
        {
            var ordered = (MobaStateSyncPlayerBinding[])bindings.Clone();
            Array.Sort(ordered, (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.PlayerId, right.PlayerId));
            if (SameBindings(_bindings, ordered)) return false;
            var revision = Revision;
            _runtimeLoadouts.Clear();
            foreach (var binding in ordered)
            {
                if (binding.ActorId == 0) continue;
                var primary = new int[binding.BasicAttackSlot - 1];
                for (int index = 0; index < binding.Slots.Length; index++)
                    if (binding.Slots[index] < binding.BasicAttackSlot)
                        primary[binding.Slots[index] - 1] = binding.SkillIds[index];
                var entry = new MobaPlayerHeroChangedSnapshotEntry(binding.PlayerId, 0, binding.ActorId,
                    binding.TeamId, binding.HeroId, binding.AttributeTemplateId, binding.Level, binding.BasicAttackSkillId, primary);
                Apply(in entry, startupLoadouts);
            }
            _bindings = ordered;
            Revision = revision + 1;
            return true;
        }

        internal int CommittedActorId(string playerId)
        {
            if (_bindings != null)
                foreach (var binding in _bindings)
                    if (string.Equals(binding.PlayerId, playerId, StringComparison.OrdinalIgnoreCase)) return binding.ActorId;
            return 0;
        }

        private static bool SameBindings(MobaStateSyncPlayerBinding[] left, MobaStateSyncPlayerBinding[] right)
        {
            if (left == null || left.Length != right.Length) return false;
            for (int index = 0; index < left.Length; index++)
            {
                var a = left[index]; var b = right[index];
                if (!string.Equals(a.PlayerId, b.PlayerId, StringComparison.OrdinalIgnoreCase) ||
                    a.ActorId != b.ActorId || a.EntityVersion != b.EntityVersion || a.TeamId != b.TeamId ||
                    a.HeroId != b.HeroId || a.AttributeTemplateId != b.AttributeTemplateId || a.Level != b.Level ||
                    a.BasicAttackSkillId != b.BasicAttackSkillId || a.BasicAttackSlot != b.BasicAttackSlot ||
                    a.Slots.Length != b.Slots.Length) return false;
                for (int slot = 0; slot < a.Slots.Length; slot++)
                    if (a.Slots[slot] != b.Slots[slot] || a.SkillIds[slot] != b.SkillIds[slot]) return false;
            }
            return true;
        }

        public bool Apply(
            in MobaPlayerHeroChangedSnapshotEntry entry,
            MobaPlayerLoadout[] startupLoadouts)
        {
            if (string.IsNullOrEmpty(entry.PlayerId) || entry.ActorId <= 0)
            {
                return false;
            }

            var source = Resolve(entry.PlayerId, startupLoadouts);
            _runtimeLoadouts[entry.PlayerId] = new MobaPlayerLoadout(
                new PlayerId(entry.PlayerId),
                entry.TeamId,
                entry.HeroId,
                entry.AttributeTemplateId,
                entry.Level > 0 ? entry.Level : 1,
                entry.BasicAttackSkillId,
                entry.SkillIds ?? Array.Empty<int>(),
                source.SpawnIndex,
                source.UnitSubType,
                source.MainType,
                source.HasSpawnPosition,
                source.SpawnX,
                source.SpawnY,
                source.SpawnZ,
                source.BrainId,
                source.EnableBrainOnSpawn);
            Revision++;
            return true;
        }

        public MobaPlayerLoadout[] BuildEffective(MobaPlayerLoadout[] startupLoadouts)
        {
            if (_bindings != null)
            {
                var current = new List<MobaPlayerLoadout>(_runtimeLoadouts.Count);
                foreach (var binding in _bindings)
                    if (_runtimeLoadouts.TryGetValue(binding.PlayerId, out var loadout)) current.Add(loadout);
                return current.ToArray();
            }
            if (startupLoadouts == null || startupLoadouts.Length == 0)
            {
                return Array.Empty<MobaPlayerLoadout>();
            }

            var effective = new MobaPlayerLoadout[startupLoadouts.Length];
            for (var i = 0; i < startupLoadouts.Length; i++)
            {
                var playerId = startupLoadouts[i].PlayerId.Value;
                effective[i] = !string.IsNullOrEmpty(playerId) &&
                               _runtimeLoadouts.TryGetValue(playerId, out var runtime)
                    ? runtime
                    : startupLoadouts[i];
            }

            return effective;
        }

        public void Clear()
        {
            _runtimeLoadouts.Clear();
            _bindings = null;
            Revision = 0;
        }

        private MobaPlayerLoadout Resolve(
            string playerId,
            MobaPlayerLoadout[] startupLoadouts)
        {
            if (_runtimeLoadouts.TryGetValue(playerId, out var runtime))
            {
                return runtime;
            }

            if (startupLoadouts != null)
            {
                for (var i = 0; i < startupLoadouts.Length; i++)
                {
                    if (string.Equals(
                            startupLoadouts[i].PlayerId.Value,
                            playerId,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return startupLoadouts[i];
                    }
                }
            }

            return default;
        }
    }
}
