#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace AbilityKit.Ability.Battle.EntityManager
{
    /// <summary>
    /// 为实体 ID 保存多个分类键；由调用方显式维护关系。
    /// </summary>
    public sealed class MultiKeyEntityIndex<TKey, TId> : IKeyedEntityIndex<TKey, TId>
        where TKey : notnull
        where TId : notnull
    {
        private readonly Dictionary<TKey, HashSet<TId>> _map;
        private readonly Dictionary<TId, HashSet<TKey>> _keysByEntity;
        private readonly IEqualityComparer<TKey>? _keyComparer;
        private readonly IEqualityComparer<TId>? _idComparer;

        /// <summary>
        /// 使用指定的键和 ID 比较器创建空索引；缺省时使用各自的默认比较器。
        /// </summary>
        public MultiKeyEntityIndex(IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TId>? idComparer = null)
        {
            _keyComparer = keyComparer;
            _idComparer = idComparer;
            _map = new Dictionary<TKey, HashSet<TId>>(keyComparer);
            _keysByEntity = new Dictionary<TId, HashSet<TKey>>(idComparer);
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
        /// 查找实体分类键的无序只读视图；实体未分类时返回失败并输出空引用。
        /// </summary>
        public bool TryGetKeys(TId id, [NotNullWhen(true)] out IReadOnlyCollection<TKey>? keys)
        {
            if (_keysByEntity.TryGetValue(id, out var set))
            {
                keys = set;
                return true;
            }

            keys = null;
            return false;
        }

        /// <summary>
        /// 为实体添加非空分类键；已有等价键时不修改索引。
        /// </summary>
        public void AddKey(TId id, TKey key)
        {
            if (key is null) throw new ArgumentNullException(nameof(key));
            if (!_keysByEntity.TryGetValue(id, out var keys))
            {
                keys = new HashSet<TKey>(_keyComparer);
                _keysByEntity.Add(id, keys);
            }

            if (!keys.Add(key)) return;

            if (!_map.TryGetValue(key, out var entities))
            {
                entities = new HashSet<TId>(_idComparer);
                _map.Add(key, entities);
            }

            entities.Add(id);
        }

        /// <summary>
        /// 移除实体与指定非空键的关系，不修改该实体的其他分类。
        /// </summary>
        public void RemoveKey(TId id, TKey key)
        {
            if (key is null) throw new ArgumentNullException(nameof(key));
            if (_keysByEntity.TryGetValue(id, out var keys))
            {
                if (keys.Remove(key))
                {
                    if (keys.Count == 0) _keysByEntity.Remove(id);
                }
            }

            if (_map.TryGetValue(key, out var entities))
            {
                entities.Remove(id);
                if (entities.Count == 0) _map.Remove(key);
            }
        }

        /// <summary>
        /// 移除实体的全部分类键，并删除因此变空的分组。
        /// </summary>
        public void ClearKeys(TId id)
        {
            if (!_keysByEntity.TryGetValue(id, out var keys)) return;

            foreach (var k in keys)
            {
                if (_map.TryGetValue(k, out var entities))
                {
                    entities.Remove(id);
                    if (entities.Count == 0) _map.Remove(k);
                }
            }

            _keysByEntity.Remove(id);
        }

        /// <summary>
        /// 接收登记通知，不自动为实体添加分类键。
        /// </summary>
        public void OnEntityAdded(TId id)
        {
        }

        /// <summary>
        /// 响应登记移除通知，清理该实体已保存的全部分类。
        /// </summary>
        public void OnEntityRemoved(TId id)
        {
            ClearKeys(id);
        }

        /// <summary>
        /// 接收普通更新通知，不自动改变分类键。
        /// </summary>
        public void OnEntityUpdated(TId id, EntityUpdate update)
        {
        }
    }
}
