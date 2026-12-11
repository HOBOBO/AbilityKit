using System.Collections.Generic;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 本场角色的单一施法资源；余额为零的单位不占用存储。
    /// </summary>
    internal sealed class BattleCastResources
    {
        private readonly Dictionary<uint, int> _balances = new Dictionary<uint, int>();

        internal int GetBalance(uint actor) => _balances.TryGetValue(actor, out var balance) ? balance : 0;

        internal void Initialize(uint actor, int balance)
        {
            if (balance > 0) _balances.Add(actor, balance);
        }

        internal void Spend(uint actor, int cost)
        {
            if (cost == 0) return;
            var remaining = _balances[actor] - cost;
            if (remaining == 0) _balances.Remove(actor);
            else _balances[actor] = remaining;
        }

        internal void RemoveActor(uint actor) => _balances.Remove(actor);

        internal void Clear() => _balances.Clear();
    }
}
