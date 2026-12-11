#nullable enable
using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 统一提交伤害并维护本步命中记录；不负责选择目标、生成弹体或派生区域。
    /// </summary>
    internal sealed class BattleDamage
    {
        private readonly BattleAttributes _attributes;
        private readonly Action<uint> _onDeath;
        private readonly List<BattleHit> _hits = new List<BattleHit>();

        internal BattleDamage(BattleAttributes attributes, Action<uint> onDeath) => (_attributes, _onDeath) = (attributes, onDeath);

        internal int Count => _hits.Count;

        internal BattleHit GetHit(int index) => _hits[index];

        internal void BeginStep() => _hits.Clear();

        internal bool TryCommit(ref ActorComponent actor, uint sourceId, int skillId, int baseDamage)
        {
            if (actor.Health == 0) return false;
            var armor = _attributes.GetArmor(actor.Id);
            var damage = armor < 1f
                ? Math.Min(actor.Health, baseDamage)
                : (int)Math.Clamp(baseDamage - Math.Floor(armor), 1d, actor.Health);
            actor.Health -= damage;
            _hits.Add(new BattleHit(sourceId, actor.Id, skillId, damage, actor.Health));
            if (actor.Health == 0) _onDeath(actor.Id);
            return true;
        }
    }
}
