#nullable enable

using System;
using Unity.Collections;

namespace AbilityKit.Compute.UnityJobs
{
    /// <summary>
    /// 持有一个按需扩容的持久原生数组，并负责释放它。
    /// </summary>
    /// <remarks>
    /// 返回的数组是借用视图，不得由调用方释放。扩容或释放前必须完成所有引用当前数组的作业，
    /// 并丢弃旧视图。同一缓冲区不得并发扩容或释放。
    /// </remarks>
    public sealed class UnityComputeBuffer<T> : IDisposable where T : unmanaged
    {
        private NativeArray<T> _array;
        private bool _disposed;

        /// <summary>
        /// 判断当前是否持有原生数组；未分配或已释放时为假。
        /// </summary>
        public bool IsCreated => _array.IsCreated;

        /// <summary>
        /// 获取当前可用容量，以元素数量计；未分配或已释放时为零。
        /// </summary>
        public int Capacity => _array.IsCreated ? _array.Length : 0;

        /// <summary>
        /// 借用当前数组；未分配时返回默认数组，所有者已释放时抛出异常。
        /// </summary>
        public NativeArray<T> Array
        {
            get
            {
                ThrowIfDisposed();
                return _array;
            }
        }

        /// <summary>
        /// 借用容量不低于请求元素数的数组。零不触发分配；已有容量足够时直接复用。
        /// </summary>
        /// <remarks>
        /// 从 64 个元素开始倍增。负数或倍增溢出不会改变旧数组；
        /// 实际扩容会释放旧数组，不复制内容，新数组未初始化。
        /// </remarks>
        public NativeArray<T> EnsureCapacity(int required)
        {
            ThrowIfDisposed();
            if (required < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(required));
            }

            if (_array.IsCreated && _array.Length >= required)
            {
                return _array;
            }

            if (required == 0)
            {
                return _array;
            }

            var capacity = 64;
            while (capacity < required)
            {
                capacity = checked(capacity * 2);
            }

            if (_array.IsCreated)
            {
                _array.Dispose();
            }

            _array = new NativeArray<T>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            return _array;
        }

        /// <summary>
        /// 释放本实例持有的数组。调用方须先完成引用它的作业；重复释放不执行操作。
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            if (_array.IsCreated)
            {
                _array.Dispose();
            }

            _disposed = true;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(GetType().FullName);
            }
        }
    }
}
