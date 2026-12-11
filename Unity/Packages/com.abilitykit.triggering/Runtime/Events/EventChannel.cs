using System;
using System.Collections.Generic;
using AbilityKit.Core.Lifetime;
using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Eventing
{
    /// <summary>
    /// 将不同载荷类型的通道暴露给同一个排队推进循环。
    /// </summary>
    internal interface IFlushableChannel
    {
        bool HasPending { get; }
        bool FlushOnce();
    }

    /// <summary>
    /// 带优先级的 Handler 条目
    /// </summary>
    internal readonly struct OrderedHandler<TArgs>
    {
        public readonly Action<TArgs, ExecutionControl> Handler;
        public readonly int Order;

        public OrderedHandler(Action<TArgs, ExecutionControl> handler, int order)
        {
            Handler = handler;
            Order = order;
        }
    }

    /// <summary>
    /// 保存一个类型化事件的订阅和待派发项；每条事件使用自己的回调快照。
    /// </summary>
    internal sealed class EventChannel<TArgs> : IFlushableChannel
    {
        private OrderedHandler<TArgs>[] _handlers = new OrderedHandler<TArgs>[8];
        private int _handlerCount = 0;
        private bool _handlersDirty = false;

        private List<Item> _queue = new List<Item>(16);
        private List<Item> _dispatch = new List<Item>(16);

        public bool HasPending => _queue.Count > 0;
        public int SubscriberCount => _handlerCount;

        public IDisposable Subscribe(Action<TArgs> handler)
        {
            return Subscribe(handler, 0);
        }

        public IDisposable Subscribe(Action<TArgs> handler, int order)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            Action<TArgs, ExecutionControl> adapter = (args, _) => handler(args);
            return SubscribeInternal(adapter, order);
        }

        public IDisposable Subscribe(Action<TArgs, ExecutionControl> handler)
        {
            return Subscribe(handler, 0);
        }

        public IDisposable Subscribe(Action<TArgs, ExecutionControl> handler, int order)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            return SubscribeInternal(handler, order);
        }

        private IDisposable SubscribeInternal(Action<TArgs, ExecutionControl> handler, int order)
        {
            EnsureHandlerCapacity(_handlerCount + 1);
            _handlers[_handlerCount++] = new OrderedHandler<TArgs>(handler, order);
            _handlersDirty = true;
            return DisposableRegistration.Create(
                new SubscriptionState(this, handler),
                static state => state.Channel.Unsubscribe(state.Handler));
        }

        public void Enqueue(TArgs args, ExecutionControl control)
        {
            _queue.Add(new Item(args, control));
        }

        public void DispatchImmediate(TArgs args, ExecutionControl control)
        {
            SortHandlersIfNeeded();
            var handlers = SnapshotHandlers();
            for (int i = 0; i < handlers.Length; i++)
            {
                /*
                 * 总线只理解硬停止；阶段和优先级的软过滤由运行器自行判断。
                 */
                if (control != null && control.IsHardStopped) break;
                handlers[i].Handler(args, control);
            }
        }

        public bool FlushOnce()
        {
            if (_queue.Count == 0) return false;

            SortHandlersIfNeeded();

            /*
             * 交换缓冲区后，回调向本通道新发布的事件留到下一次通道推进，
             * 不会追加到正在遍历的批次。
             */
            var tmp = _dispatch;
            _dispatch = _queue;
            _queue = tmp;

            for (int e = 0; e < _dispatch.Count; e++)
            {
                var item = _dispatch[e];
                var handlers = SnapshotHandlers();

                for (int i = 0; i < handlers.Length; i++)
                {
                    /*
                     * 与立即派发一样，软过滤不阻断通道内的后续回调。
                     */
                    if (item.Control != null && item.Control.IsHardStopped) break;
                    handlers[i].Handler(item.Args, item.Control);
                }
            }

            _dispatch.Clear();
            return true;
        }

        private void SortHandlersIfNeeded()
        {
            if (!_handlersDirty) return;
            _handlersDirty = false;

            /*
             * 按顺序值升序插入排序；相等项保留排序前的数组顺序，不恢复历史注册顺序。
             */
            for (int i = 1; i < _handlerCount; i++)
            {
                var key = _handlers[i];
                int j = i - 1;
                while (j >= 0 && _handlers[j].Order > key.Order)
                {
                    _handlers[j + 1] = _handlers[j];
                    j--;
                }
                _handlers[j + 1] = key;
            }
        }

        private void EnsureHandlerCapacity(int min)
        {
            if (_handlers.Length >= min) return;
            var newArray = new OrderedHandler<TArgs>[Math.Max(_handlers.Length * 2, min)];
            Array.Copy(_handlers, newArray, _handlerCount);
            _handlers = newArray;
        }

        private OrderedHandler<TArgs>[] SnapshotHandlers()
        {
            /*
             * 回调可以在派发中增删订阅；当前事件仍遍历已捕获的委托，
             * 这与运行器额外检查条目是否仍活动的行为不同。
             */
            var snapshot = new OrderedHandler<TArgs>[_handlerCount];
            Array.Copy(_handlers, snapshot, _handlerCount);
            return snapshot;
        }

        private void Unsubscribe(Action<TArgs, ExecutionControl> handler)
        {
            for (int i = 0; i < _handlerCount; i++)
            {
                if (_handlers[i].Handler == handler)
                {
                    /*
                     * 以尾项填补空位，不移动中间区间；因此退订不保证其余项维持原顺序。
                     */
                    _handlers[i] = _handlers[--_handlerCount];
                    _handlers[_handlerCount] = default;
                    return;
                }
            }
        }

        /// <summary>
        /// 排队事件的载荷与共享控制引用，在实际派发时读取。
        /// </summary>
        private readonly struct Item
        {
            public readonly TArgs Args;
            public readonly ExecutionControl Control;

            public Item(TArgs args, ExecutionControl control)
            {
                Args = args;
                Control = control;
            }
        }

        /// <summary>
        /// 向释放句柄提供所属通道和需要取消的委托。
        /// </summary>
        private readonly struct SubscriptionState
        {
            public readonly EventChannel<TArgs> Channel;
            public readonly Action<TArgs, ExecutionControl> Handler;

            public SubscriptionState(EventChannel<TArgs> channel, Action<TArgs, ExecutionControl> handler)
            {
                Channel = channel;
                Handler = handler;
            }
        }
    }
}
