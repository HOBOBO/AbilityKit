using System;

namespace AbilityKit.World.ECS
{
    /// <summary>
    /// 轻量级对象池。
    /// 用于减少频繁的分配/销毁开销。
    /// </summary>
    /// <typeparam name="T">对象工厂返回的引用类型。</typeparam>
    public class Pool<T> where T : class
    {
        /// <summary>
        /// 获取池为空及预热时使用的对象工厂。
        /// </summary>
        public Func<T> Factory { get; }

        /// <summary>
        /// 获取对象归还时、入池容量检查前执行的可选清理回调。
        /// </summary>
        public Action<T> OnRelease { get; }

        /// <summary>
        /// 获取对象超过池容量而被弃置时执行的可选回调。
        /// </summary>
        public Action<T> OnDestroy { get; }

        /// <summary>
        /// 获取构造池时预先创建的对象数。
        /// </summary>
        public int DefaultCapacity { get; }

        /// <summary>
        /// 获取归还时使用的保留容量阈值；并发归还时检查与入栈不是同一原子操作。
        /// </summary>
        public int MaxSize { get; }

        /// <summary>
        /// 获取当前栈内对象数，不包含已借出的对象。
        /// </summary>
        public int Count => _stack.Count;

        private readonly System.Collections.Concurrent.ConcurrentStack<T> _stack;

        /// <summary>
        /// 创建对象池。
        /// </summary>
        /// <param name="factory">对象工厂。</param>
        /// <param name="onRelease">归还时的回调。</param>
        /// <param name="defaultCapacity">默认容量。</param>
        /// <param name="maxSize">最大容量。</param>
        /// <param name="onDestroy">销毁时的回调。</param>
        public static Pool<T> Create(
            Func<T> factory,
            Action<T> onRelease = null,
            int defaultCapacity = 16,
            int maxSize = int.MaxValue,
            Action<T> onDestroy = null)
        {
            return new Pool<T>(factory, onRelease, defaultCapacity, maxSize, onDestroy);
        }

        internal Pool(
            Func<T> factory,
            Action<T> onRelease,
            int defaultCapacity,
            int maxSize,
            Action<T> onDestroy)
        {
            Factory = factory;
            OnRelease = onRelease;
            OnDestroy = onDestroy;
            DefaultCapacity = defaultCapacity;
            MaxSize = maxSize;
            _stack = new System.Collections.Concurrent.ConcurrentStack<T>();

            /*
             * 预热池
             */
            for (int i = 0; i < defaultCapacity; i++)
            {
                _stack.Push(factory());
            }
        }

        /// <summary>
        /// 优先弹出一个池内对象；池为空时直接调用工厂创建。
        /// </summary>
        public T Get()
        {
            if (_stack.TryPop(out var item))
            {
                return item;
            }
            return Factory();
        }

        /// <summary>
        /// 忽略空引用；先运行归还回调，再按空闲容量决定入池或调用弃置回调。
        /// </summary>
        public void Release(T item)
        {
            if (item == null) return;

            if (OnRelease != null)
            {
                OnRelease.Invoke(item);
            }

            if (_stack.Count < MaxSize)
            {
                _stack.Push(item);
            }
            else
            {
                if (OnDestroy != null)
                {
                    OnDestroy.Invoke(item);
                }
            }
        }
    }
}
