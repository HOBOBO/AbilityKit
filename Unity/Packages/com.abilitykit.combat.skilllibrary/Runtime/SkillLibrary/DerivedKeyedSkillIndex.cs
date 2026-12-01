#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace AbilityKit.Ability.Battle.SkillLibrary
{
    /// <summary>
    /// 按选择器为每条技能数据维护一个分类；调用方须保留更新前的数据及其分类不变。
    /// </summary>
    public sealed class DerivedKeyedSkillIndex<TIndexKey, TKey, TData> : ISkillIndex<TKey, TData>, IKeyedSkillIndex<TIndexKey, TKey>
        where TIndexKey : notnull
    {
        private readonly Func<TData, TIndexKey> _selector;
        private readonly Dictionary<TIndexKey, HashSet<TKey>> _map;
        private readonly IEqualityComparer<TKey>? _skillComparer;

        /// <summary>
        /// 创建单键索引，分类使用指定比较器，技能主键使用默认比较器。
        /// </summary>
        public DerivedKeyedSkillIndex(Func<TData, TIndexKey> selector, IEqualityComparer<TIndexKey>? keyComparer = null)
            : this(selector, keyComparer, null)
        {
        }

        internal DerivedKeyedSkillIndex(Func<TData, TIndexKey> selector, IEqualityComparer<TIndexKey>? keyComparer,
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
        /// 用当前数据计算分类，并登记技能主键。
        /// </summary>
        public void OnAdded(TKey key, TData data)
        {
            var indexKey = _selector(data);
            AddInternal(indexKey, key);
        }

        /// <summary>
        /// 用移除前的数据计算分类，并解除技能主键的归属。
        /// </summary>
        public void OnRemoved(TKey key, TData data)
        {
            var indexKey = _selector(data);
            RemoveInternal(indexKey, key);
        }

        /// <summary>
        /// 仅在分类比较器判定键确实变化时移动主键；等价分类保留原分组。
        /// </summary>
        public void OnUpdated(TKey key, TData oldData, TData newData, SkillUpdate update)
        {
            var oldKey = _selector(oldData);
            var newKey = _selector(newData);

            if (_map.Comparer.Equals(oldKey, newKey)) return;

            RemoveInternal(oldKey, key);
            AddInternal(newKey, key);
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
