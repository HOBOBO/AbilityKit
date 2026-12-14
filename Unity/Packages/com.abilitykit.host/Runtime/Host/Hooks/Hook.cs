using System;
using AbilityKit.Core.Collections;

namespace AbilityKit.Ability.Host.Hooks
{
    /// <summary>
    /// 同步分发无参数回调，按优先级升序执行，同优先级保持登记顺序。
    /// 调用方须串行访问，且不得在分发期间修改此集合。
    /// </summary>
    public sealed class Hook
    {
        private readonly StablePriorityList<Action> _handlers = new StablePriorityList<Action>(capacity: 8);

        /// <summary>
        /// 按优先级登记非空回调，值小的先执行；允许重复登记。
        /// </summary>
        public void Add(Action handler, int order = 0)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            _handlers.Add(handler, order);
        }

        /// <summary>
        /// 按委托引用移除当前顺序中的第一项；空引用或不存在时返回假。
        /// </summary>
        public bool Remove(Action handler)
        {
            if (handler == null) return false;
            return _handlers.RemoveFirst(item => ReferenceEquals(item, handler));
        }

        /// <summary>
        /// 清除全部登记，不执行或释放回调。
        /// </summary>
        public void Clear()
        {
            _handlers.Clear();
        }

        /// <summary>
        /// 在调用线程按既定顺序触发回调；回调异常直接传播，后续回调不再执行。
        /// </summary>
        public void Invoke()
        {
            for (int i = 0; i < _handlers.Count; i++)
            {
                _handlers[i]?.Invoke();
            }
        }
    }

    /// <summary>
    /// 同步分发单参数回调，按优先级升序执行，同优先级保持登记顺序。
    /// 调用方须串行访问，且不得在分发期间修改此集合。
    /// </summary>
    public sealed class Hook<T>
    {
        private readonly StablePriorityList<Action<T>> _handlers = new StablePriorityList<Action<T>>(capacity: 8);

        /// <summary>
        /// 按优先级登记非空回调，值小的先执行；允许重复登记。
        /// </summary>
        public void Add(Action<T> handler, int order = 0)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            _handlers.Add(handler, order);
        }

        /// <summary>
        /// 按委托引用移除当前顺序中的第一项；空引用或不存在时返回假。
        /// </summary>
        public bool Remove(Action<T> handler)
        {
            if (handler == null) return false;
            return _handlers.RemoveFirst(item => ReferenceEquals(item, handler));
        }

        /// <summary>
        /// 清除全部登记，不执行或释放回调。
        /// </summary>
        public void Clear()
        {
            _handlers.Clear();
        }

        /// <summary>
        /// 在调用线程按既定顺序触发回调；回调异常直接传播，后续回调不再执行。
        /// </summary>
        public void Invoke(T arg)
        {
            for (int i = 0; i < _handlers.Count; i++)
            {
                _handlers[i]?.Invoke(arg);
            }
        }
    }

    /// <summary>
    /// 同步分发双参数回调，按优先级升序执行，同优先级保持登记顺序。
    /// 调用方须串行访问，且不得在分发期间修改此集合。
    /// </summary>
    public sealed class Hook<T1, T2>
    {
        private readonly StablePriorityList<Action<T1, T2>> _handlers = new StablePriorityList<Action<T1, T2>>(capacity: 8);

        /// <summary>
        /// 按优先级登记非空回调，值小的先执行；允许重复登记。
        /// </summary>
        public void Add(Action<T1, T2> handler, int order = 0)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            _handlers.Add(handler, order);
        }

        /// <summary>
        /// 按委托引用移除当前顺序中的第一项；空引用或不存在时返回假。
        /// </summary>
        public bool Remove(Action<T1, T2> handler)
        {
            if (handler == null) return false;
            return _handlers.RemoveFirst(item => ReferenceEquals(item, handler));
        }

        /// <summary>
        /// 清除全部登记，不执行或释放回调。
        /// </summary>
        public void Clear()
        {
            _handlers.Clear();
        }

        /// <summary>
        /// 在调用线程按既定顺序触发回调；回调异常直接传播，后续回调不再执行。
        /// </summary>
        public void Invoke(T1 a1, T2 a2)
        {
            for (int i = 0; i < _handlers.Count; i++)
            {
                _handlers[i]?.Invoke(a1, a2);
            }
        }
    }

    /// <summary>
    /// 同步分发三参数回调，按优先级升序执行，同优先级保持登记顺序。
    /// 调用方须串行访问，且不得在分发期间修改此集合。
    /// </summary>
    public sealed class Hook<T1, T2, T3>
    {
        private readonly StablePriorityList<Action<T1, T2, T3>> _handlers = new StablePriorityList<Action<T1, T2, T3>>(capacity: 8);

        /// <summary>
        /// 按优先级登记非空回调，值小的先执行；允许重复登记。
        /// </summary>
        public void Add(Action<T1, T2, T3> handler, int order = 0)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            _handlers.Add(handler, order);
        }

        /// <summary>
        /// 按委托引用移除当前顺序中的第一项；空引用或不存在时返回假。
        /// </summary>
        public bool Remove(Action<T1, T2, T3> handler)
        {
            if (handler == null) return false;
            return _handlers.RemoveFirst(item => ReferenceEquals(item, handler));
        }

        /// <summary>
        /// 清除全部登记，不执行或释放回调。
        /// </summary>
        public void Clear()
        {
            _handlers.Clear();
        }

        /// <summary>
        /// 在调用线程按既定顺序触发回调；回调异常直接传播，后续回调不再执行。
        /// </summary>
        public void Invoke(T1 a1, T2 a2, T3 a3)
        {
            for (int i = 0; i < _handlers.Count; i++)
            {
                _handlers[i]?.Invoke(a1, a2, a3);
            }
        }
    }
}
