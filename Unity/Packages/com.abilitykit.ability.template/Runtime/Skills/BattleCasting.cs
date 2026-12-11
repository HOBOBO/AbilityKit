#nullable enable
using System;
using System.Collections.Generic;
using Svelto.ECS;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 持有本场装备技能、冷却和待提交直击；受理校验全部通过后才提交动作和冷却。
    /// </summary>
    internal sealed class BattleCasting
    {
        private readonly BattleWorldDefinition _definition;
        private readonly EntitiesDB _entities;
        private readonly IBattleTargetFilter? _targetFilter;
        private readonly BattleProjectiles _projectiles;
        private readonly BattleCastResources _resources;
        private readonly BattleHealing _healing;
        private readonly Dictionary<uint, Dictionary<int, long>> _readyAt = new Dictionary<uint, Dictionary<int, long>>();
        private readonly List<(uint Source, uint Target, int Skill, int Damage)> _directHits =
            new List<(uint, uint, int, int)>();

        internal BattleCasting(BattleWorldDefinition definition, EntitiesDB entities, IBattleTargetFilter? targetFilter,
            BattleProjectiles projectiles, BattleCastResources resources, BattleHealing healing) =>
                (_definition, _entities, _targetFilter, _projectiles, _resources, _healing) =
                (definition, entities, targetFilter, projectiles, resources, healing);

        internal bool IsCheckingTarget { get; private set; }

        internal Dictionary<int, long> PrepareLoadout(IReadOnlyList<int> skillIds)
        {
            var cooldowns = new Dictionary<int, long>(skillIds.Count);
            foreach (var skillId in skillIds)
                if (!_definition.ContainsSkill(skillId) || !cooldowns.TryAdd(skillId, 0))
                    throw new ArgumentException($"Unknown or duplicate equipped skill id: {skillId}.", nameof(skillIds));
            return cooldowns;
        }

        internal void Equip(uint actor, Dictionary<int, long> cooldowns)
        {
            if (cooldowns.Count > 0) _readyAt.Add(actor, cooldowns);
        }

        internal void RemoveLoadout(uint actor) => _readyAt.Remove(actor);

        internal CastResult TryCastProjectile(uint casterId, int skillId, BattlePoint aim, long tick)
        {
            var known = _definition.TryGetProjectileSkill(skillId, out var skill);
            var result = CheckCast(casterId, skillId, known, tick, out var source, out var cooldowns);
            if (result != CastResult.Accepted) return result;
            if (!aim.IsFinite) return CastResult.InvalidAim;

            var deltaX = (double)aim.X - source.X;
            var deltaY = (double)aim.Y - source.Y;
            var length = Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
            if (length == 0) return CastResult.InvalidAim;

            if (!CanAfford(casterId, skill.ResourceCost)) return CastResult.InsufficientResource;
            var nextReadyAt = checked(tick + skill.CooldownTicks);
            _projectiles.Launch(in source, in skill, deltaX / length, deltaY / length);
            CommitAdmission(casterId, skillId, skill.ResourceCost, nextReadyAt, cooldowns!);
            return CastResult.Accepted;
        }

        internal CastResult TryCastDirectHit(uint casterId, int skillId, uint targetId, long tick)
        {
            var known = _definition.TryGetDirectHitSkill(skillId, out var skill);
            var result = CheckCast(casterId, skillId, known, tick, out var source, out var cooldowns);
            if (result != CastResult.Accepted) return result;
            var group = ActorDescriptor.Group;
            if (targetId == casterId || !_entities.Exists<ActorComponent>(targetId, group)) return CastResult.InvalidTarget;
            var target = _entities.QueryEntity<ActorComponent>(targetId, group);
            if (target.Health == 0 || (_targetFilter == null && target.Team == source.Team)) return CastResult.InvalidTarget;

            if (!WithinRange(in source, in target, skill.Range)) return CastResult.TargetOutOfRange;
            if (_targetFilter != null)
            {
                IsCheckingTarget = true;
                try
                {
                    if (!_targetFilter.CanHit(casterId, source.Team, skillId, target.Read())) return CastResult.InvalidTarget;
                }
                finally
                {
                    IsCheckingTarget = false;
                }
            }

            if (!CanAfford(casterId, skill.ResourceCost)) return CastResult.InsufficientResource;
            var nextReadyAt = checked(tick + skill.CooldownTicks);
            _directHits.Add((casterId, targetId, skillId, skill.Damage));
            CommitAdmission(casterId, skillId, skill.ResourceCost, nextReadyAt, cooldowns!);
            return CastResult.Accepted;
        }

        internal CastResult TryCastDirectHeal(uint casterId, int skillId, uint targetId, long tick)
        {
            var known = _definition.TryGetDirectHealSkill(skillId, out var skill);
            var result = CheckCast(casterId, skillId, known, tick, out var source, out var cooldowns);
            if (result != CastResult.Accepted) return result;
            var group = ActorDescriptor.Group;
            if (!_entities.Exists<ActorComponent>(targetId, group)) return CastResult.InvalidTarget;
            var target = _entities.QueryEntity<ActorComponent>(targetId, group);
            if (target.Health == 0 || target.Team != source.Team) return CastResult.InvalidTarget;
            if (!WithinRange(in source, in target, skill.Range)) return CastResult.TargetOutOfRange;
            if (!CanAfford(casterId, skill.ResourceCost)) return CastResult.InsufficientResource;

            var nextReadyAt = checked(tick + skill.CooldownTicks);
            _healing.Enqueue(casterId, targetId, skillId, skill.Healing);
            CommitAdmission(casterId, skillId, skill.ResourceCost, nextReadyAt, cooldowns!);
            return CastResult.Accepted;
        }

        internal void CommitDirectHits(BattleDamage damage)
        {
            var group = ActorDescriptor.Group;
            foreach (var hit in _directHits)
            {
                if (!_entities.Exists<ActorComponent>(hit.Target, group)) continue;
                ref var actor = ref _entities.QueryEntity<ActorComponent>(hit.Target, group);
                damage.TryCommit(ref actor, hit.Source, hit.Skill, hit.Damage);
            }

            _directHits.Clear();
        }

        private CastResult CheckCast(uint casterId, int skillId, bool known, long tick,
            out ActorComponent source, out Dictionary<int, long>? cooldowns)
        {
            source = default;
            cooldowns = null;
            var group = ActorDescriptor.Group;
            if (!_entities.Exists<ActorComponent>(casterId, group)) return CastResult.CasterUnavailable;
            source = _entities.QueryEntity<ActorComponent>(casterId, group);
            if (source.Health == 0) return CastResult.CasterUnavailable;
            if (!known || !_readyAt.TryGetValue(casterId, out cooldowns) || !cooldowns.TryGetValue(skillId, out var readyAt))
                return CastResult.SkillUnavailable;
            return tick < readyAt ? CastResult.CoolingDown : CastResult.Accepted;
        }

        private bool CanAfford(uint casterId, int cost) => cost == 0 || _resources.GetBalance(casterId) >= cost;

        private void CommitAdmission(uint casterId, int skillId, int cost, long nextReadyAt, Dictionary<int, long> cooldowns)
        {
            _resources.Spend(casterId, cost);
            cooldowns[skillId] = nextReadyAt;
        }

        private static bool WithinRange(in ActorComponent source, in ActorComponent target, float range)
        {
            var deltaX = (double)target.X - source.X;
            var deltaY = (double)target.Y - source.Y;
            return deltaX * deltaX + deltaY * deltaY <= (double)range * range;
        }
    }
}
