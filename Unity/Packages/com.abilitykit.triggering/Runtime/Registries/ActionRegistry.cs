using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Registry
{
    /// <summary>
    /// 按动作 ID 与准确的委托类型共同定位动作；同一 ID 可绑定多个签名。
    /// 注册与读取不做并发同步，宿主负责装配时机。
    /// </summary>
    public sealed class ActionRegistry
    {
        private readonly Dictionary<Key, Entry> _actions = new Dictionary<Key, Entry>();

        /// <summary>
        /// 获取当前实例的注册代次；不能作为委托内容的版本，也不会使已有计划的动作绑定失效。
        /// </summary>
        public long RegistrationVersion { get; private set; }

        /// <summary>
        /// 组合动作 ID 与委托类型，避免不同签名覆盖彼此。
        /// </summary>
        private readonly struct Key : IEquatable<Key>
        {
            public readonly int Id;
            public readonly Type DelegateType;

            public Key(int id, Type delegateType)
            {
                Id = id;
                DelegateType = delegateType;
            }

            public bool Equals(Key other)
            {
                return Id == other.Id && DelegateType == other.DelegateType;
            }

            public override bool Equals(object obj)
            {
                return obj is Key other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return (Id * 397) ^ (DelegateType != null ? DelegateType.GetHashCode() : 0);
                }
            }
        }

        /// <summary>
        /// 保存一个动作委托与注册方声明的确定性。
        /// </summary>
        private readonly struct Entry
        {
            public readonly Delegate Delegate;
            public readonly bool IsDeterministic;
            public readonly bool BorrowNamedArgs;

            public Entry(Delegate @delegate, bool isDeterministic, bool borrowNamedArgs)
            {
                Delegate = @delegate;
                IsDeterministic = isDeterministic;
                BorrowNamedArgs = borrowNamedArgs;
            }
        }

        /// <summary>
        /// 登记或覆盖指定 ID 和委托类型的绑定；不影响同 ID 的其他签名。
        /// 确定性标志由注册方声明，本入口不验证委托行为。
        /// </summary>
        public void Register<TDelegate>(ActionId id, TDelegate action, bool isDeterministic)
            where TDelegate : Delegate
            => Register(id, action, isDeterministic, borrowNamedArgs: false);

        internal void Register<TDelegate>(ActionId id, TDelegate action, bool isDeterministic, bool borrowNamedArgs)
            where TDelegate : Delegate
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            _actions[new Key(id.Value, typeof(TDelegate))] = new Entry(action, isDeterministic, borrowNamedArgs);
            RegistrationVersion++;
        }

        /// <summary>
        /// 按精确的委托类型读取动作及其确定性声明；不进行委托类型转换。
        /// </summary>
        public bool TryGet<TDelegate>(ActionId id, out TDelegate action, out bool isDeterministic)
            where TDelegate : Delegate
            => TryGet(id, out action, out isDeterministic, out _);

        internal bool TryGet<TDelegate>(ActionId id, out TDelegate action, out bool isDeterministic, out bool borrowNamedArgs)
            where TDelegate : Delegate
        {
            if (_actions.TryGetValue(new Key(id.Value, typeof(TDelegate)), out var entry))
            {
                action = (TDelegate)entry.Delegate;
                isDeterministic = entry.IsDeterministic;
                borrowNamedArgs = entry.BorrowNamedArgs;
                return true;
            }

            action = null;
            isDeterministic = default;
            borrowNamedArgs = false;
            return false;
        }
    }
}
