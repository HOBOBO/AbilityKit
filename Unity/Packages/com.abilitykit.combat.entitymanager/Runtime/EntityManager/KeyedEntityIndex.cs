#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace AbilityKit.Ability.Battle.EntityManager
{
    /// <summary>
    /// 为每个实体 ID 保存至多一个分类键；分类由调用方显式维护。
    /// </summary>
    public sealed class KeyedEntityIndex<TKey, TId> : IKeyedEntityIndex<TKey, TId>
        where TKey : notnull
        where TId : notnull
    {
        private readonly Dictionary<TKey, HashSet<TId>> _map;
        private readonly Dictionary<TId, TKey> _currentKey;
        private readonly IEqualityComparer<TId>? _idComparer;

        /// <summary>
        /// 使用指定的键和 ID 比较器创建空索引；缺省时使用各自的默认比较器。
        /// </summary>
        public KeyedEntityIndex(IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TId>? idComparer = null)
        {
            _map = new Dictionary<TKey, HashSet<TId>>(keyComparer);
            _currentKey = new Dictionary<TId, TKey>(idComparer);
            _idComparer = idComparer;
        }

        /// <summary>
        /// 返回该键当前分组的无序只读视图；缺键时返回空集合。
        /// </summary>
        public IReadOnlyCollection<TId> Get(TKey key)
        {
            return _map.TryGetValue(key, out var set) ? set : Array.Empty<TId>();
        }

        /// <summary>
        /// 查找该键当前分组的无序只读视图；缺键时返回失败并输出空引用。
        /// </summary>
        public bool TryGet(TKey key, [NotNullWhen(true)] out IReadOnlyCollection<TId>? entities)
        {
            if (_map.TryGetValue(key, out var set))
            {
                entities = set;
                return true;
            }

            entities = null;
            return false;
        }

        /// <summary>
        /// 查找实体当前保存的键；未分类时返回失败并输出类型默认值。
        /// </summary>
        public bool TryGetKey(TId id, [MaybeNullWhen(false)] out TKey key)
        {
            return _currentKey.TryGetValue(id, out key);
        }

        /// <summary>
        /// 设置实体的非空分类键；按索引比较器等价的写入保留原键和分组。
        /// </summary>
        public void SetKey(TId id, TKey key)
        {
            if (key is null) throw new ArgumentNullException(nameof(key));
            if (_currentKey.TryGetValue(id, out var oldKey))
            {
                if (_map.Comparer.Equals(oldKey, key)) return;
                RemoveFromKey(id, oldKey);
            }

            _currentKey[id] = key;
            AddToKey(id, key);
        }

        /// <summary>
        /// 移除实体的分类关系；实体未分类时不修改索引。
        /// </summary>
        public void ClearKey(TId id)
        {
            if (_currentKey.TryGetValue(id, out var oldKey))
            {
                _currentKey.Remove(id);
                RemoveFromKey(id, oldKey);
            }
        }

        /// <summary>
        /// 接收登记通知，不自动为实体设置分类键。
        /// </summary>
        public void OnEntityAdded(TId id)
        {
        }

        /// <summary>
        /// 响应登记移除通知，清理该实体已保存的分类。
        /// </summary>
        public void OnEntityRemoved(TId id)
        {
            ClearKey(id);
        }

        /// <summary>
        /// 接收普通更新通知，不自动改变分类键。
        /// </summary>
        public void OnEntityUpdated(TId id, EntityUpdate update)
        {
        }

        private void AddToKey(TId id, TKey key)
        {
            if (!_map.TryGetValue(key, out var set))
            {
                set = new HashSet<TId>(_idComparer);
                _map.Add(key, set);
            }

            set.Add(id);
        }

        private void RemoveFromKey(TId id, TKey key)
        {
            if (!_map.TryGetValue(key, out var set)) return;

            set.Remove(id);
            if (set.Count == 0)
            {
                _map.Remove(key);
            }
        }
    }
}
