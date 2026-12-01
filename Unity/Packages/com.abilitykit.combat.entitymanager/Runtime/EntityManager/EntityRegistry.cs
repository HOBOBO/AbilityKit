#nullable enable
using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Battle.EntityManager
{
    /// <summary>
    /// 保存实体 ID 并同步通知索引。调用方须串行访问，索引回调不得重入写入。
    /// </summary>
    public sealed class EntityRegistry<TId>
    {
        private readonly HashSet<TId> _entities;
        private readonly List<IEntityIndex<TId>> _indices;

        /// <summary>
        /// 使用指定的 ID 比较器创建空注册表；未指定时使用默认比较器。
        /// </summary>
        public EntityRegistry(IEqualityComparer<TId>? comparer = null)
        {
            _entities = new HashSet<TId>(comparer);
            _indices = new List<IEntityIndex<TId>>(8);
        }

        /// <summary>
        /// 当前已登记的实体数量。
        /// </summary>
        public int Count => _entities.Count;

        /// <summary>
        /// 当前实体 ID 的活动视图；遍历期间不得写入，需要稳定结果时由调用方复制。
        /// </summary>
        public IEnumerable<TId> Entities => _entities;

        /// <summary>
        /// 挂载索引并回填既有实体 ID；调用方不得重复挂载同一实例。
        /// </summary>
        /// <remarks>回填异常向外传播，索引仍保持挂载，已执行回调不会撤销。</remarks>
        public void AddIndex(IEntityIndex<TId> index)
        {
            if (index == null) throw new ArgumentNullException(nameof(index));
            _indices.Add(index);

            foreach (var id in _entities)
            {
                index.OnEntityAdded(id);
            }
        }

        /// <summary>
        /// 解除第一条匹配登记，不清空或释放索引；返回是否找到匹配项。
        /// </summary>
        public bool RemoveIndex(IEntityIndex<TId> index)
        {
            if (index == null) throw new ArgumentNullException(nameof(index));
            return _indices.Remove(index);
        }

        /// <summary>
        /// 按注册表的 ID 比较器判断实体是否已登记。
        /// </summary>
        public bool Contains(TId id) => _entities.Contains(id);

        /// <summary>
        /// 登记新 ID 后按挂载顺序通知索引；重复 ID 不通知并返回否。
        /// </summary>
        /// <remarks>索引异常中断后续通知，不撤销 ID 登记或已执行回调。</remarks>
        public bool Add(TId id)
        {
            if (!_entities.Add(id)) return false;

            for (var i = 0; i < _indices.Count; i++)
            {
                _indices[i].OnEntityAdded(id);
            }

            return true;
        }

        /// <summary>
        /// 按输入顺序执行单项登记，返回实际新增数量；空引用返回零，异常中断但不回滚。
        /// </summary>
        public int AddRange(IEnumerable<TId>? ids)
        {
            if (ids == null) return 0;

            var added = 0;
            foreach (var id in ids)
            {
                if (Add(id)) added++;
            }

            return added;
        }

        /// <summary>
        /// 移除已登记 ID 后按挂载顺序通知索引；缺失 ID 不通知并返回否。
        /// </summary>
        /// <remarks>索引异常中断后续通知，不还原已移除的 ID 或已执行回调。</remarks>
        public bool Remove(TId id)
        {
            if (!_entities.Remove(id)) return false;

            for (var i = 0; i < _indices.Count; i++)
            {
                _indices[i].OnEntityRemoved(id);
            }

            return true;
        }

        /// <summary>
        /// 按输入顺序执行单项移除，返回实际移除数量；空引用返回零，异常中断但不回滚。
        /// </summary>
        public int RemoveRange(IEnumerable<TId>? ids)
        {
            if (ids == null) return 0;

            var removed = 0;
            foreach (var id in ids)
            {
                if (Remove(id)) removed++;
            }

            return removed;
        }

        /// <summary>
        /// 按挂载顺序通知接受该类型的索引；未登记 ID 不通知，回调异常向外传播。
        /// </summary>
        public void NotifyUpdated(TId id, EntityUpdate update)
        {
            NotifyUpdatedIfRegistered(id, update);
        }

        /// <summary>
        /// 按输入顺序发送更新，返回命中已登记 ID 的输入项数，而非实际回调数；空引用返回零。
        /// </summary>
        /// <remarks>过滤掉的类型仍计入已登记项数；回调异常中断批处理，不撤销已执行回调。</remarks>
        public int NotifyUpdatedBatch(IEnumerable<(TId id, EntityUpdate update)>? updates)
        {
            if (updates == null) return 0;

            var count = 0;
            foreach (var (id, update) in updates)
            {
                if (NotifyUpdatedIfRegistered(id, update)) count++;
            }

            return count;
        }

        /// <summary>
        /// 按挂载顺序查找第一个可赋给指定类型的索引；未找到时返回空引用。
        /// </summary>
        public TIndex? GetIndex<TIndex>() where TIndex : class, IEntityIndex<TId>
        {
            for (var i = 0; i < _indices.Count; i++)
            {
                if (_indices[i] is TIndex index) return index;
            }

            return null;
        }

        private bool NotifyUpdatedIfRegistered(TId id, EntityUpdate update)
        {
            if (!_entities.Contains(id)) return false;

            for (var i = 0; i < _indices.Count; i++)
            {
                var index = _indices[i];
                if (index is IUpdateTypeAwareIndex<TId> aware && !aware.Accepts(update.Type)) continue;
                index.OnEntityUpdated(id, update);
            }

            return true;
        }
    }
}
