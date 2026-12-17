using System;
using System.Collections.Generic;
using AbilityKit.Core.Lifetime;

namespace AbilityKit.World.ECS
{
    /// <summary>
    /// 默认的事件总线实现。
    /// 支持强类型事件的发布/订阅，内部使用字典存储订阅者。
    /// </summary>
    public sealed class WorldEventBus : IWorldEventBus
    {
        private readonly object _lock = new object();
        private readonly Dictionary<Type, List<Delegate>> _handlers = new Dictionary<Type, List<Delegate>>();

        #region 生命周期事件

        /// <summary>
        /// 订阅实体创建事件；释放返回的令牌可撤销订阅。
        /// </summary>
        public IDisposable OnEntityCreated(Action<EntityCreated> handler)
        {
            return Subscribe(handler);
        }

        /// <summary>
        /// 订阅实体销毁事件；释放返回的令牌可撤销订阅。
        /// </summary>
        public IDisposable OnEntityDestroyed(Action<EntityDestroyed> handler)
        {
            return Subscribe(handler);
        }

        #endregion

        #region 组件事件

        /// <summary>
        /// 订阅组件设置事件；释放返回的令牌可撤销订阅。
        /// </summary>
        public IDisposable OnComponentSet(Action<ComponentSet> handler)
        {
            return Subscribe(handler);
        }

        /// <summary>
        /// 订阅组件移除事件；释放返回的令牌可撤销订阅。
        /// </summary>
        public IDisposable OnComponentRemoved(Action<ComponentRemoved> handler)
        {
            return Subscribe(handler);
        }

        #endregion

        #region 层级事件

        /// <summary>
        /// 订阅父子关系变更事件；释放返回的令牌可撤销订阅。
        /// </summary>
        public IDisposable OnParentChanged(Action<ParentChanged> handler)
        {
            return Subscribe(handler);
        }

        #endregion

        #region 通用事件

        /// <summary>
        /// 在锁内复制订阅列表，再在当前线程按订阅顺序执行回调。
        /// 增删订阅不改变本次列表；回调异常向上传播并中止本次派发。
        /// </summary>
        public void Publish<TEvent>(TEvent evt) where TEvent : struct
        {
            var type = typeof(TEvent);
            List<Delegate> handlers;

            lock (_lock)
            {
                if (!_handlers.TryGetValue(type, out handlers) || handlers.Count == 0)
                    return;
                handlers = new List<Delegate>(handlers);
            }

            foreach (var handler in handlers)
            {
                ((Action<TEvent>)handler)(evt);
            }
        }

        /// <summary>
        /// 将回调追加到事件类型的订阅列表，允许重复订阅。
        /// 释放令牌时移除一个相等的委托；不会取消已复制到派发列表的回调。
        /// </summary>
        public IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : struct
        {
            var type = typeof(TEvent);

            lock (_lock)
            {
                if (!_handlers.TryGetValue(type, out var handlers))
                {
                    handlers = new List<Delegate>();
                    _handlers[type] = handlers;
                }
                handlers.Add(handler);
            }

            return DisposableRegistration.Create(
                new EventSubscriptionState<TEvent>(this, handler),
                static state => state.Bus.Unsubscribe(state.Handler));
        }

        /// <summary>
        /// 读取指定事件类型当前的订阅数，包含重复添加的回调。
        /// </summary>
        public int GetSubscriberCount<TEvent>() where TEvent : struct
        {
            var type = typeof(TEvent);
            lock (_lock)
            {
                if (!_handlers.TryGetValue(type, out var handlers))
                    return 0;
                return handlers.Count;
            }
        }

        /// <summary>
        /// 清空全部订阅，不中断已经获取回调列表的派发。
        /// </summary>
        public void Clear()
        {
            lock (_lock)
            {
                _handlers.Clear();
            }
        }

        private void Unsubscribe<TEvent>(Action<TEvent> handler) where TEvent : struct
        {
            var type = typeof(TEvent);
            lock (_lock)
            {
                if (_handlers.TryGetValue(type, out var handlers))
                {
                    handlers.Remove(handler);
                }
            }
        }

        #endregion

        #region 内部类型

        /// <summary>
        /// 保存撤销订阅所需的总线和类型化回调。
        /// </summary>
        private readonly struct EventSubscriptionState<TEvent>
            where TEvent : struct
        {
            public readonly WorldEventBus Bus;
            public readonly Action<TEvent> Handler;

            public EventSubscriptionState(WorldEventBus bus, Action<TEvent> handler)
            {
                Bus = bus;
                Handler = handler;
            }
        }

        #endregion
    }
}
