#nullable enable
using System;

namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 持有可复用的 Top-K 命中数组；调用方仅使用本次准备的槽位，不读取或写入其后的保留空间。
    /// </summary>
    internal sealed class SearchHitBuffer
    {
        private SearchHit[] _items = Array.Empty<SearchHit>();
        private int _preparedCount;

        public SearchHit[] Items => _items;
        internal int Capacity => _items.Length;

        public void EnsureCapacity(int capacity)
        {
            if (capacity <= 0)
            {
                _items = Array.Empty<SearchHit>();
                _preparedCount = 0;
                return;
            }

            if (_items.Length < capacity)
            {
                _items = new SearchHit[capacity];
            }
            _preparedCount = Math.Max(_preparedCount, capacity);
        }

        public void Reset(int maxRetainedCapacity)
        {
            if (_items.Length > maxRetainedCapacity)
            {
                _items = Array.Empty<SearchHit>();
            }
            else if (_preparedCount > 0)
            {
                /*
                 * 解除命中对评分缓冲区的引用，只清理本次租约准备过的槽位。
                 */
                Array.Clear(_items, 0, _preparedCount);
            }
            _preparedCount = 0;
        }
    }
}
