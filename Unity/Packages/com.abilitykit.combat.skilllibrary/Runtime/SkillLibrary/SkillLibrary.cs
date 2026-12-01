#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace AbilityKit.Ability.Battle.SkillLibrary
{
    /// <summary>
    /// 按主键保存技能数据并同步通知派生索引，不复制数据或持有其资源所有权。
    /// </summary>
    public sealed class SkillLibrary<TKey, TData>
        where TKey : notnull
    {
        private readonly Dictionary<TKey, TData> _skills;
        private readonly List<ISkillIndex<TKey, TData>> _indices;

        /// <summary>
        /// 创建空技能库；指定的主键比较器也用于由本库工厂创建的索引。
        /// </summary>
        public SkillLibrary(IEqualityComparer<TKey>? comparer = null)
        {
            _skills = new Dictionary<TKey, TData>(comparer);
            _indices = new List<ISkillIndex<TKey, TData>>(8);
        }

        /// <summary>
        /// 当前技能记录数。
        /// </summary>
        public int Count => _skills.Count;

        /// <summary>
        /// 按主键比较规则判断是否已有记录。
        /// </summary>
        public bool ContainsKey(TKey key) => _skills.ContainsKey(key);

        /// <summary>
        /// 返回当前技能主键的无序活动视图；枚举期间不要写入。
        /// </summary>
        public IEnumerable<TKey> Keys => _skills.Keys;

        /// <summary>
        /// 查找已登记的数据；未命中时输出类型默认值。
        /// </summary>
        public bool TryGet(TKey key, [MaybeNullWhen(false)] out TData data) => _skills.TryGetValue(key, out data);

        /// <summary>
        /// 读取已登记的数据；缺少记录时抛出键未找到异常。
        /// </summary>
        public TData Get(TKey key)
        {
            if (!_skills.TryGetValue(key, out var data))
                throw new KeyNotFoundException($"Skill not found: {key}");
            return data;
        }

        /// <summary>
        /// 先挂载索引，再回填已登记的记录；回填失败不会自动解绑。
        /// </summary>
        public void AddIndex(ISkillIndex<TKey, TData> index)
        {
            if (index == null) throw new ArgumentNullException(nameof(index));
            _indices.Add(index);

            foreach (var kv in _skills)
            {
                index.OnAdded(kv.Key, kv.Value);
            }
        }

        /// <summary>
        /// 移除第一条匹配的索引登记，不清空或释放索引。
        /// </summary>
        public bool RemoveIndex(ISkillIndex<TKey, TData> index)
        {
            if (index == null) throw new ArgumentNullException(nameof(index));
            return _indices.Remove(index);
        }

        /// <summary>
        /// 新增记录并通知索引；等价主键已存在时返回失败且不通知。
        /// </summary>
        public bool Add(TKey key, TData data)
        {
            if (_skills.ContainsKey(key)) return false;
            _skills.Add(key, data);

            for (var i = 0; i < _indices.Count; i++)
            {
                _indices[i].OnAdded(key, data);
            }

            return true;
        }

        /// <summary>
        /// 移除主表记录后通知索引；缺少记录时返回失败且不通知。
        /// </summary>
        public bool Remove(TKey key)
        {
            if (!_skills.TryGetValue(key, out var old)) return false;
            _skills.Remove(key);

            for (var i = 0; i < _indices.Count; i++)
            {
                _indices[i].OnRemoved(key, old);
            }

            return true;
        }

        /// <summary>
        /// 先替换主表记录，再通知索引旧、新数据；缺少主键时返回失败。
        /// </summary>
        public bool Update(TKey key, TData newData, SkillUpdate update)
        {
            if (!_skills.TryGetValue(key, out var old)) return false;
            _skills[key] = newData;

            for (var i = 0; i < _indices.Count; i++)
            {
                _indices[i].OnUpdated(key, old, newData, update);
            }

            return true;
        }

        /// <summary>
        /// 将同一份当前数据作为旧值和新值发给索引，不跟踪对象的原地改动。
        /// </summary>
        public void NotifyUpdated(TKey key, SkillUpdate update)
        {
            if (!_skills.TryGetValue(key, out var data)) return;

            for (var i = 0; i < _indices.Count; i++)
            {
                _indices[i].OnUpdated(key, data, data, update);
            }
        }

        /// <summary>
        /// 返回第一项类型匹配的已挂载索引；不存在时返回空引用。
        /// </summary>
        public TIndex? GetIndex<TIndex>() where TIndex : class
        {
            for (var i = 0; i < _indices.Count; i++)
            {
                if (_indices[i] is TIndex index) return index;
            }

            return null;
        }

        /// <summary>
        /// 创建并回填单键索引；分类和技能主键分别使用各自的比较器。
        /// </summary>
        public DerivedKeyedSkillIndex<TIndexKey, TKey, TData> CreateDerivedKeyedIndex<TIndexKey>(Func<TData, TIndexKey> selector, IEqualityComparer<TIndexKey>? keyComparer = null)
            where TIndexKey : notnull
        {
            var index = new DerivedKeyedSkillIndex<TIndexKey, TKey, TData>(selector, keyComparer, _skills.Comparer);
            AddIndex(index);
            return index;
        }

        /// <summary>
        /// 创建并回填多键索引；选择器返回空引用时视为没有分类。
        /// </summary>
        public DerivedMultiKeySkillIndex<TIndexKey, TKey, TData> CreateDerivedMultiKeyIndex<TIndexKey>(Func<TData, IEnumerable<TIndexKey>?> selector, IEqualityComparer<TIndexKey>? keyComparer = null)
            where TIndexKey : notnull
        {
            var index = new DerivedMultiKeySkillIndex<TIndexKey, TKey, TData>(selector, keyComparer, _skills.Comparer);
            AddIndex(index);
            return index;
        }
    }
}
