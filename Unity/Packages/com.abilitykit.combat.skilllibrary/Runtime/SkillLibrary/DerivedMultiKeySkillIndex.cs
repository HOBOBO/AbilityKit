#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace AbilityKit.Ability.Battle.SkillLibrary
{
    /// <summary>
    /// 按选择器为每条技能数据维护多个分类；空引用序列表示没有分类。
    /// </summary>
    public sealed class DerivedMultiKeySkillIndex<TIndexKey, TKey, TData> : ISkillIndex<TKey, TData>, IKeyedSkillIndex<TIndexKey, TKey>
        where TIndexKey : notnull
    {
        private readonly Func<TData, IEnumerable<TIndexKey>?> _selector;
        private readonly Dictionary<TIndexKey, HashSet<TKey>> _map;
        private readonly IEqualityComparer<TKey>? _skillComparer;

        /// <summary>
        /// 创建多键索引，分类使用指定比较器，技能主键使用默认比较器。
        /// </summary>
        public DerivedMultiKeySkillIndex(Func<TData, IEnumerable<TIndexKey>?> selector, IEqualityComparer<TIndexKey>? keyComparer = null)
            : this(selector, keyComparer, null)
        {
        }

        internal DerivedMultiKeySkillIndex(Func<TData, IEnumerable<TIndexKey>?> selector, IEqualityComparer<TIndexKey>? keyComparer,
            IEqualityComparer<TKey>? skillComparer)
        {
            _selector = selector ?? throw new ArgumentNullException(nameof(selector));
            _map = new Dictionary<TIndexKey, HashSet<TKey>>(keyComparer);
            _skillComparer = skillComparer;
        }

        /// <summary>
        /// 返回当前分类的无序活动视图；分类不存在时返回空集合。
        /// </summary>
        public IReadOnlyCollection<TKey> Get(TIndexKey key)
        {
            return _map.TryGetValue(key, out var set) ? set : Array.Empty<TKey>();
        }

        /// <summary>
        /// 查找当前分类的无序活动视图；未命中时输出空引用。
        /// </summary>
        public bool TryGet(TIndexKey key, [NotNullWhen(true)] out IReadOnlyCollection<TKey>? skills)
        {
            if (_map.TryGetValue(key, out var set))
            {
                skills = set;
                return true;
            }

            skills = null;
            return false;
        }

        /// <summary>
        /// 枚举当前数据的分类并登记主键；枚举失败不撤销已写入的分组。
        /// </summary>
        public void OnAdded(TKey key, TData data)
        {
            foreach (var indexKey in EnumerateKeys(data))
            {
                AddInternal(indexKey, key);
            }
        }

        /// <summary>
        /// 枚举移除前数据的分类并解除主键归属；枚举失败不撤销已移除的分组。
        /// </summary>
        public void OnRemoved(TKey key, TData data)
        {
            foreach (var indexKey in EnumerateKeys(data))
            {
                RemoveInternal(indexKey, key);
            }
        }

        /// <summary>
        /// 按分类比较器计算旧、新分类的差集，保留重叠分组；调用方须保留旧分类不变。
        /// </summary>
        public void OnUpdated(TKey key, TData oldData, TData newData, SkillUpdate update)
        {
            var oldKeys = new HashSet<TIndexKey>(EnumerateKeys(oldData), _map.Comparer);
            var newKeys = new HashSet<TIndexKey>(EnumerateKeys(newData), _map.Comparer);

            foreach (var indexKey in oldKeys)
            {
                if (!newKeys.Contains(indexKey)) RemoveInternal(indexKey, key);
            }

            foreach (var indexKey in newKeys)
            {
                if (!oldKeys.Contains(indexKey)) AddInternal(indexKey, key);
            }
        }

        private IEnumerable<TIndexKey> EnumerateKeys(TData data)
        {
            var keys = _selector(data);
            return keys ?? Array.Empty<TIndexKey>();
        }

        private void AddInternal(TIndexKey indexKey, TKey skillKey)
        {
            if (!_map.TryGetValue(indexKey, out var set))
            {
                set = new HashSet<TKey>(_skillComparer);
                _map.Add(indexKey, set);
            }

            set.Add(skillKey);
        }

        private void RemoveInternal(TIndexKey indexKey, TKey skillKey)
        {
            if (!_map.TryGetValue(indexKey, out var set)) return;

            set.Remove(skillKey);
            if (set.Count == 0)
            {
                _map.Remove(indexKey);
            }
        }
    }
}
