using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Host.Extensions.Server.BattleHost
{
    /// <summary>
    /// 按登记顺序持有观察者引用，以默认相等性去重；访问需由调用方串行安排。
    /// </summary>
    public sealed class BattleObserverRegistry<TObserver>
    {
        private readonly List<TObserver> _observers = new List<TObserver>();

        /// <summary>
        /// 当前已登记的观察者数量。
        /// </summary>
        public int Count => _observers.Count;

        /// <summary>
        /// 把新观察者追加到末尾；空引用或重复登记返回假。
        /// </summary>
        public bool Subscribe(TObserver observer)
        {
            if (observer == null || _observers.Contains(observer))
            {
                return false;
            }

            _observers.Add(observer);
            return true;
        }

        /// <summary>
        /// 移除匹配的观察者，返回列表是否发生变化。
        /// </summary>
        public bool Unsubscribe(TObserver observer)
        {
            if (observer == null)
            {
                return false;
            }

            return _observers.Remove(observer);
        }

        /// <summary>
        /// 复制当前观察者引用及其顺序；后续登记变更不影响返回集合。
        /// </summary>
        public IReadOnlyList<TObserver> Snapshot()
        {
            return _observers.ToArray();
        }

        /// <summary>
        /// 移除所有登记引用，不负责观察者本身的关闭或释放。
        /// </summary>
        public void Clear()
        {
            _observers.Clear();
        }
    }
}
