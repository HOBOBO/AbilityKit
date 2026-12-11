#nullable enable
using System;
using System.Collections.Generic;
using Svelto.ECS;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 保留活动移动指令；固定步将计算结果写到角色唯一的权威坐标。
    /// </summary>
    internal sealed class BattleMovement
    {
        private readonly EntitiesDB _entities;
        private readonly int _ticksPerSecond;
        private readonly Dictionary<uint, double> _distancePerTick = new Dictionary<uint, double>();
        private readonly List<MoveOrder> _orders = new List<MoveOrder>();
        private readonly Dictionary<uint, int> _orderSlots = new Dictionary<uint, int>();

        internal BattleMovement(EntitiesDB entities, int ticksPerSecond) =>
            (_entities, _ticksPerSecond) = (entities, ticksPerSecond);

        internal void Register(uint actor, float speed)
        {
            if (speed > 0) _distancePerTick.Add(actor, (double)speed / _ticksPerSecond);
        }

        internal BattleMoveResult SetDestination(in ActorComponent actor, BattlePoint destination)
        {
            if (!_distancePerTick.TryGetValue(actor.Id, out var distancePerTick)) return BattleMoveResult.MovementUnavailable;
            if (!destination.IsFinite) return BattleMoveResult.InvalidDestination;
            if (actor.X == destination.X && actor.Y == destination.Y)
            {
                Stop(actor.Id);
                return BattleMoveResult.Accepted;
            }

            if (_orderSlots.TryGetValue(actor.Id, out var slot))
            {
                if (!_orders[slot].HasDestination(destination)) _orders[slot] = new MoveOrder(in actor, destination, distancePerTick);
            }
            else
            {
                _orderSlots.Add(actor.Id, _orders.Count);
                _orders.Add(new MoveOrder(in actor, destination, distancePerTick));
            }

            return BattleMoveResult.Accepted;
        }

        internal bool Stop(uint actor)
        {
            if (!_orderSlots.TryGetValue(actor, out var slot)) return false;
            RemoveOrderAt(slot);
            return true;
        }

        internal void RemoveActor(uint actor)
        {
            Stop(actor);
            _distancePerTick.Remove(actor);
        }

        internal void Step(ActorSpatialIndex? actorIndex)
        {
            if (_orders.Count == 0) return;

            var group = ActorDescriptor.Group;
            for (var slot = _orders.Count - 1; slot >= 0; slot--)
            {
                var order = _orders[slot];
                ref var actor = ref _entities.QueryEntity<ActorComponent>(order.Actor, group);
                var finished = order.Advance(out var position);
                if (actor.X != position.X || actor.Y != position.Y)
                {
                    actorIndex?.InvalidateForMove(in actor, position);
                    actor.X = position.X;
                    actor.Y = position.Y;
                }

                if (finished) RemoveOrderAt(slot);
                else _orders[slot] = order;
            }
        }

        internal void Clear()
        {
            _orders.Clear();
            _orderSlots.Clear();
            _distancePerTick.Clear();
        }

        private void RemoveOrderAt(int slot)
        {
            var last = _orders.Count - 1;
            _orderSlots.Remove(_orders[slot].Actor);
            if (slot != last)
            {
                var replacement = _orders[last];
                _orders[slot] = replacement;
                _orderSlots[replacement.Actor] = slot;
            }

            _orders.RemoveAt(last);
        }

        /// <summary>
        /// 在同一指令内保留双精度行程，避免每步坐标取整丢弃不足一个坐标精度的位移。
        /// </summary>
        private struct MoveOrder
        {
            internal readonly uint Actor;
            private readonly BattlePoint _origin, _destination;
            private readonly double _deltaX, _deltaY, _length, _distancePerTick;
            private double _travelled;

            internal MoveOrder(in ActorComponent actor, BattlePoint destination, double distancePerTick)
            {
                Actor = actor.Id;
                _origin = new BattlePoint(actor.X, actor.Y);
                _destination = destination;
                _deltaX = (double)destination.X - actor.X;
                _deltaY = (double)destination.Y - actor.Y;
                _length = Math.Sqrt(_deltaX * _deltaX + _deltaY * _deltaY);
                _distancePerTick = distancePerTick;
                _travelled = 0;
            }

            internal bool HasDestination(BattlePoint destination) =>
                _destination.X == destination.X && _destination.Y == destination.Y;

            internal bool Advance(out BattlePoint position)
            {
                _travelled += _distancePerTick;
                if (_travelled >= _length)
                {
                    position = _destination;
                    return true;
                }

                var fraction = _travelled / _length;
                position = new BattlePoint((float)(_origin.X + _deltaX * fraction), (float)(_origin.Y + _deltaY * fraction));
                return false;
            }
        }
    }
}
