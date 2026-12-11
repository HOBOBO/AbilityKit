using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Collections
{
    /// <summary>
    /// 由单个执行会话持有的集合存储，不进行并发同步。
    /// </summary>
    public sealed class TriggerCollectionStore : ITriggerCollectionStore
    {
        private readonly Dictionary<int, IReadOnlyTriggerCollection> _collections =
            new Dictionary<int, IReadOnlyTriggerCollection>();
        private int _nextHandle = 1;
        private bool _disposed;

        /// <summary>
        /// 当前仍有登记的句柄数；清空或释放后为零。
        /// </summary>
        public int Count => _collections.Count;

        /// <summary>
        /// 登记集合引用并返回当前存储分配的句柄，不复制元素。
        /// </summary>
        public TriggerCollectionHandle Register(IReadOnlyTriggerCollection collection)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(TriggerCollectionStore));
            if (collection == null) throw new ArgumentNullException(nameof(collection));
            if (_nextHandle <= 0)
                throw new InvalidOperationException("Trigger collection handle space is exhausted.");

            var handle = new TriggerCollectionHandle(_nextHandle++);
            _collections.Add(handle.Value, collection);
            return handle;
        }

        /// <summary>
        /// 查询本存储已登记的有效句柄，不创建集合；不可解析时返回 false。
        /// </summary>
        public bool TryResolve(TriggerCollectionHandle handle, out IReadOnlyTriggerCollection collection)
        {
            if (_disposed || !handle.IsValid)
            {
                collection = null;
                return false;
            }
            return _collections.TryGetValue(handle.Value, out collection);
        }

        /// <summary>
        /// 移除句柄映射，不释放外部持有的集合；不存在时返回 false。
        /// </summary>
        public bool Release(TriggerCollectionHandle handle)
        {
            return !_disposed && handle.IsValid && _collections.Remove(handle.Value);
        }

        /// <summary>
        /// 撤销所有句柄映射，不重置句柄分配顺序。
        /// </summary>
        public void Clear()
        {
            if (_disposed) return;
            _collections.Clear();
        }

        /// <summary>
        /// 撤销全部映射并禁止后续登记；重复释放无副作用。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _collections.Clear();
        }
    }
}
