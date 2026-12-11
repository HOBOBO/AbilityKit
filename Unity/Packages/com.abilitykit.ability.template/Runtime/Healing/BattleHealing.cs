using System;
using System.Collections.Generic;
using Svelto.ECS;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 按受理顺序提交治疗并记录实际恢复量；不负责准入、扣费或复活。
    /// </summary>
    internal sealed class BattleHealing
    {
        private readonly EntitiesDB _entities;
        private readonly List<(uint Source, uint Target, int Skill, int Amount)> _pending =
            new List<(uint, uint, int, int)>();
        private readonly List<BattleHeal> _heals = new List<BattleHeal>();

        internal BattleHealing(EntitiesDB entities) => _entities = entities;

        internal int Count => _heals.Count;

        internal BattleHeal GetHeal(int index) => _heals[index];

        internal void Enqueue(uint source, uint target, int skill, int amount) => _pending.Add((source, target, skill, amount));

        internal void Step()
        {
            _heals.Clear();
            var group = ActorDescriptor.Group;
            foreach (var request in _pending)
            {
                if (!_entities.Exists<ActorComponent>(request.Target, group)) continue;
                ref var target = ref _entities.QueryEntity<ActorComponent>(request.Target, group);
                if (target.Health == 0) continue;
                var amount = Math.Min(target.MaxHealth - target.Health, request.Amount);
                if (amount <= 0) continue;
                target.Health += amount;
                _heals.Add(new BattleHeal(request.Source, request.Target, request.Skill, amount, target.Health));
            }

            _pending.Clear();
        }
    }
}
