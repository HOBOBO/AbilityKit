using System;
using System.Collections.Generic;
using AbilityKit.Core.Eventing;

namespace AbilityKit.Triggering.Runtime
{
    /// <remarks>
    /// 订阅部分按参数类型和事件键管理事件槽；每个槽拥有自己的注册列表和总线句柄。
    /// </remarks>
    public sealed partial class TriggerRunner<TCtx>
    {
        /*
         * 字典的键与其中字典的泛型参数对应；只在相同的 TArgs 下还原类型。
         */
        private readonly Dictionary<Type, IEventSlots> _eventSlotsByArgsType = new Dictionary<Type, IEventSlots>();
        private long _registrationOrder;

        /// <summary>
        /// 对运行器保存的不同载荷类型事件槽做非泛型擦除。
        /// </summary>
        private interface IEventSlots
        {
            void CopyRegistrations(List<ActiveRegistration> destination);
        }

        /// <summary>
        /// 保存某一载荷类型的槽字典，按事件键区分订阅。
        /// </summary>
        private sealed class EventSlots<TArgs> : Dictionary<EventKey<TArgs>, EventSlot<TArgs>>, IEventSlots
        {
            public void CopyRegistrations(List<ActiveRegistration> destination)
            {
                foreach (var slot in this) slot.Value.CopyRegistrations(slot.Key, destination);
            }
        }

        /// <summary>
        /// 当前执行器的注册变更版本，只允许在派发所属线程上读取。
        /// </summary>
        public long RegistrationRevision { get; private set; }

        /// <summary>
        /// 在所属线程复制实际注册，顺序与同一事件槽的派发候选顺序一致，不执行条件或动作。
        /// </summary>
        public void CopyActiveRegistrations(List<ActiveRegistration> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            foreach (var slots in _eventSlotsByArgsType.Values) slots.CopyRegistrations(destination);
        }

        /// <summary>
        /// 从本类创建的活动注册句柄读取身份，用于与调用方持有的绑定关联。
        /// </summary>
        public static bool TryGetRegistrationOrder(IDisposable registration, out long order)
        {
            if (registration is IRegistrationInfo info) return info.TryGetOrder(out order);
            order = 0;
            return false;
        }

        /// <summary>
        /// 为运行器注册诊断暴露条目快照所需身份和排序字段。
        /// </summary>
        private interface IRegistrationInfo
        {
            bool TryGetOrder(out long order);
        }

        /// <summary>
        /// 单条活动注册的值快照，不包含触发器对象或释放句柄。
        /// </summary>
        public readonly struct ActiveRegistration
        {
            internal ActiveRegistration(int eventId, bool isIntegerEvent, string stringEventId, Type argsType, int triggerId, Type triggerType, int phase, int priority, long order)
            {
                EventId = eventId;
                IsIntegerEvent = isIntegerEvent;
                StringEventId = stringEventId;
                ArgsType = argsType;
                TriggerId = triggerId;
                TriggerType = triggerType;
                Phase = phase;
                Priority = priority;
                Order = order;
            }

            /// <summary>
            /// 本次绑定对应的事件标识。
            /// </summary>
            public int EventId { get; }

            /// <summary>
            /// 注册是否使用整数事件键，包括显式整数零键。
            /// </summary>
            public bool IsIntegerEvent { get; }

            /// <summary>
            /// 字符串事件键（允许空串）；整数键或默认键返回空引用。
            /// </summary>
            public string StringEventId { get; }

            /// <summary>
            /// 当前绑定要求的载荷类型。
            /// </summary>
            public Type ArgsType { get; }
            /// <summary>
            /// 触发器报告的计划标识。
            /// </summary>
            public int TriggerId { get; }
            /// <summary>
            /// 被绑定触发器的具体实现类型。
            /// </summary>
            public Type TriggerType { get; }
            /// <summary>
            /// 当前条目的阶段排序键。
            /// </summary>
            public int Phase { get; }
            /// <summary>
            /// 当前条目在阶段内的优先级键。
            /// </summary>
            public int Priority { get; }
            /// <summary>
            /// 同阶段同优先级时用于决胜的注册序号。
            /// </summary>
            public long Order { get; }
        }

        private EventSlot<TArgs> GetOrCreateEventSlot<TArgs>(EventKey<TArgs> key)
        {
            var type = typeof(TArgs);
            if (!_eventSlotsByArgsType.TryGetValue(type, out var slotsForType))
            {
                slotsForType = new EventSlots<TArgs>();
                _eventSlotsByArgsType.Add(type, slotsForType);
            }

            var slots = (EventSlots<TArgs>)slotsForType;
            if (!slots.TryGetValue(key, out var slot))
            {
                slot = new EventSlot<TArgs>(this);
                slots.Add(key, slot);
            }

            return slot;
        }

        /// <summary>
        /// 管理一个类型化事件的注册和总线订阅。
        /// 退订后复用槽，使总线已捕获但尚未进入运行器的回调仍能读取该事件当前的注册列表。
        /// </summary>
        private sealed class EventSlot<TArgs>
        {
            private readonly TriggerRunner<TCtx> _runner;
            private readonly TriggerRunnerEntryList<TArgs, TCtx> _entries = new TriggerRunnerEntryList<TArgs, TCtx>();
            private IDisposable _subscription;

            public EventSlot(TriggerRunner<TCtx> runner)
            {
                _runner = runner;
            }

            /// <summary>
            /// 确保总线已订阅，再插入条目并发出注册通知。
            /// </summary>
            public IDisposable Register(EventKey<TArgs> key, ITrigger<TArgs, TCtx> trigger, int phase, int priority)
            {
                _subscription ??= Subscribe(key);

                var entry = new TriggerRunnerEntry<TArgs, TCtx>(phase, priority, _runner._registrationOrder++, trigger);
                _entries.InsertSorted(entry);
                _runner.RegistrationRevision++;
                var registration = new TriggerRunnerRegistration<TArgs>(this, key, entry);
                _runner.NotifyRegistered(key, entry);
                return registration;
            }

            /// <summary>
            /// 先移除条目，再以注销通知返回时的列表状态决定是否退订。
            /// </summary>
            public void Unregister(EventKey<TArgs> key, TriggerRunnerEntry<TArgs, TCtx> entry)
            {
                _entries.Remove(entry);
                _runner.RegistrationRevision++;
                _runner.NotifyUnregistered(key, entry);
                if (_entries.Count != 0) return;

                var subscription = _subscription;
                _subscription = null;
                subscription?.Dispose();
            }

            public void CopyRegistrations(EventKey<TArgs> key, List<ActiveRegistration> destination)
            {
                var isIntegerEvent = key.Equals(new EventKey<TArgs>(key.IntId));
                foreach (var entry in _entries.Capture())
                {
                    if (!entry.IsActive) continue;
                    destination.Add(new ActiveRegistration(key.IntId, isIntegerEvent, isIntegerEvent ? null : key.StringId, typeof(TArgs),
                        entry.Trigger is ITriggerWithId identified ? identified.TriggerId : 0,
                        entry.Trigger.GetType(), entry.Phase, entry.Priority, entry.Order));
                }
            }

            private IDisposable Subscribe(EventKey<TArgs> key) =>
                _runner._eventBus.Subscribe(key, (args, control) => _runner.Dispatch(key, in args, control, _entries));
        }
    }
}
