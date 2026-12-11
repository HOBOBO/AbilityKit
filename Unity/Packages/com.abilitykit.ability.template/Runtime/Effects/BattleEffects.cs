#nullable enable
using System;
using System.Collections.Generic;
using Svelto.ECS;

namespace AbilityKit.Ability.Template
{
    internal sealed class BattleEffects
    {
        private readonly BattleEffectCatalog _catalog;
        private readonly BattleAttributes _attributes;
        private readonly List<ActiveArea> _areas = new List<ActiveArea>();
        private readonly Dictionary<(uint Target, int Buff, uint Source), ActiveBuff> _buffs =
            new Dictionary<(uint, int, uint), ActiveBuff>();
        private readonly List<(uint Target, int Buff, uint Source)> _removals = new List<(uint, int, uint)>();
        private readonly List<BattleActorState> _targets = new List<BattleActorState>();
        private long _earliestBuffExpiry = long.MaxValue;

        internal BattleEffects(BattleEffectCatalog catalog, BattleAttributes attributes) =>
            (_catalog, _attributes) = (catalog, attributes);

        internal int AreaCount => _areas.Count;

        internal bool TryGetBuff(uint targetId, int buffId, uint sourceId, out long expiresAtTick)
        {
            var found = _buffs.TryGetValue((targetId, buffId, sourceId), out var buff);
            expiresAtTick = buff.Expiry;
            return found;
        }

        internal void Spawn(int areaId, uint sourceId, int sourceTeam, int skillId, double centerX, double centerY, long tick)
        {
            var binding = _catalog.Get(areaId);
            _areas.Add(new ActiveArea(in binding, sourceId, sourceTeam, skillId, centerX, centerY, tick));
        }

        internal void RemoveTarget(uint targetId)
        {
            foreach (var key in _buffs.Keys)
                if (key.Target == targetId) _removals.Add(key);
            FlushRemovals();
            if (_buffs.Count == 0) _earliestBuffExpiry = long.MaxValue;
        }

        internal void StepAreas(long tick, EntitiesDB database, ExclusiveGroupStruct actorGroup, IBattleTargetFilter? filter,
            ActorSpatialIndex? actorIndex)
        {
            var survivors = 0;
            for (var index = 0; index < _areas.Count; index++)
            {
                var area = _areas[index];
                var age = tick - area.CreatedAt;
                if (age > 0 && age % area.Binding.Definition.PulseIntervalTicks == 0)
                    Pulse(in area, tick, database, actorGroup, filter, actorIndex);

                if (age < area.Binding.Definition.LifetimeTicks)
                {
                    if (survivors != index) _areas[survivors] = area;
                    survivors++;
                }
            }

            if (survivors < _areas.Count) _areas.RemoveRange(survivors, _areas.Count - survivors);
        }

        private void Pulse(in ActiveArea area, long tick, EntitiesDB database, ExclusiveGroupStruct actorGroup,
            IBattleTargetFilter? filter, ActorSpatialIndex? actorIndex)
        {
            var (actors, count) = database.QueryEntities<ActorComponent>(actorGroup);
            var definition = area.Binding.Definition;
            var effect = area.Binding.Effect;
            var radiusSquared = (double)definition.Radius * definition.Radius;
            var candidates = actorIndex?.QueryCircle(in actors, count, area.CenterX, area.CenterY, definition.Radius) ?? new ActorCandidates(count);
            for (var index = 0; index < candidates.Count; index++)
            {
                ref var actor = ref actors[candidates[index]];
                if (actor.Health == 0 || actor.Id == area.SourceId) continue;
                if (filter == null && actor.Team == area.SourceTeam) continue;
                var offsetX = actor.X - area.CenterX;
                var offsetY = actor.Y - area.CenterY;
                if (offsetX * offsetX + offsetY * offsetY > radiusSquared) continue;
                if (filter != null && !filter.CanHit(area.SourceId, area.SourceTeam, area.SkillId, actor.Read())) continue;

                if (effect == null)
                    Refresh(actor.Id, definition.BuffId, area.SourceId, tick, definition.BuffDurationTicks, area.Binding.ArmorDelta);
                else
                    _targets.Add(actor.Read());
            }

            if (effect == null) return;
            _targets.Sort(static (first, second) => first.Id.CompareTo(second.Id));
            foreach (var target in _targets)
            {
                var context = new AreaPulseContext(tick, area.SourceId, area.SkillId, in definition, in target);
                var duration = effect.ResolveBuffDuration(in context);
                if (duration < 0) throw new InvalidOperationException($"Pulse effect {definition.PulseEffectId} returned negative duration.");
                if (duration > 0) Refresh(target.Id, definition.BuffId, area.SourceId, tick, duration, area.Binding.ArmorDelta);
            }

            _targets.Clear();
        }

        internal void ExpireBuffs(long tick)
        {
            if (tick < _earliestBuffExpiry) return;

            /*
             * 刷新或移除旧的最早项只会使下界偏早，不会漏掉到期项。
             * 到达下界时扫描一次，同时从仍有效的 Buff 中重建下界。
             */
            var nextExpiry = long.MaxValue;
            foreach (var buff in _buffs)
            {
                if (buff.Value.Expiry <= tick) _removals.Add(buff.Key);
                else if (buff.Value.Expiry < nextExpiry) nextExpiry = buff.Value.Expiry;
            }

            FlushRemovals();
            _earliestBuffExpiry = nextExpiry;
        }

        private void Refresh(uint target, int buff, uint source, long tick, int duration, int armorDelta)
        {
            var expiry = checked(tick + duration);
            var key = (target, buff, source);
            if (_buffs.TryGetValue(key, out var previous))
            {
                if (expiry <= previous.Expiry) return;
                _buffs[key] = new ActiveBuff(expiry, previous.ArmorHandle);
            }
            else
            {
                _buffs.Add(key, new ActiveBuff(expiry, _attributes.AddArmorModifier(target, armorDelta)));
            }
            if (expiry < _earliestBuffExpiry) _earliestBuffExpiry = expiry;
        }

        private void FlushRemovals()
        {
            foreach (var key in _removals)
                if (_buffs.Remove(key, out var buff)) _attributes.RemoveArmorModifier(key.Target, buff.ArmorHandle);
            _removals.Clear();
        }

        /// <summary>
        /// 每个 Buff 实例只持有一个属性修正句柄；纯标记的句柄为零。
        /// </summary>
        private readonly struct ActiveBuff
        {
            internal readonly long Expiry;
            internal readonly int ArmorHandle;

            internal ActiveBuff(long expiry, int armorHandle) => (Expiry, ArmorHandle) = (expiry, armorHandle);
        }

        private readonly struct ActiveArea
        {
            internal readonly BattleEffectCatalog.BoundArea Binding;
            internal readonly uint SourceId;
            internal readonly int SourceTeam, SkillId;
            internal readonly double CenterX, CenterY;
            internal readonly long CreatedAt;

            internal ActiveArea(in BattleEffectCatalog.BoundArea binding, uint sourceId, int sourceTeam, int skillId,
                double centerX, double centerY, long createdAt)
            {
                Binding = binding;
                SourceId = sourceId;
                SourceTeam = sourceTeam;
                SkillId = skillId;
                CenterX = centerX;
                CenterY = centerY;
                CreatedAt = createdAt;
            }
        }
    }
}
