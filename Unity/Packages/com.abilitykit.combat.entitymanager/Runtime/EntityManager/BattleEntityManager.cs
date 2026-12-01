#nullable enable
using System.Collections.Generic;

namespace AbilityKit.Ability.Battle.EntityManager
{
    /// <summary>
    /// 提供实体 ID 登记与分类索引的便捷入口，不拥有实体对象。
    /// </summary>
    public sealed class BattleEntityManager<TId>
        where TId : notnull
    {
        private readonly IEqualityComparer<TId>? _idComparer;

        /// <summary>
        /// 当前实例的注册表；通过它可查询实体或挂载自定义索引。
        /// </summary>
        public readonly EntityRegistry<TId> Registry;

        /// <summary>
        /// 创建空管理器；注册表和由本实例创建的内建索引共用 ID 比较规则。
        /// </summary>
        public BattleEntityManager(IEqualityComparer<TId>? idComparer = null)
        {
            _idComparer = idComparer;
            Registry = new EntityRegistry<TId>(idComparer);
        }

        /// <summary>
        /// 登记新 ID 并通知索引；已登记的 ID 不重复通知。
        /// </summary>
        public void Add(TId id)
        {
            Registry.Add(id);
        }

        /// <summary>
        /// 逐项登记实体，返回实际新增数量；空引用返回零，无批量回滚。
        /// </summary>
        public int AddRange(IEnumerable<TId>? ids)
        {
            return Registry.AddRange(ids);
        }

        /// <summary>
        /// 移除已登记 ID 并通知索引；不销毁调用方持有的实体对象。
        /// </summary>
        public void Remove(TId id)
        {
            Registry.Remove(id);
        }

        /// <summary>
        /// 逐项移除实体，返回实际移除数量；空引用返回零，无批量回滚。
        /// </summary>
        public int RemoveRange(IEnumerable<TId>? ids)
        {
            return Registry.RemoveRange(ids);
        }

        /// <summary>
        /// 创建并挂载单键索引；既有实体的分类键由调用方设置。
        /// </summary>
        public KeyedEntityIndex<TKey, TId> CreateKeyedIndex<TKey>(IEqualityComparer<TKey>? keyComparer = null)
            where TKey : notnull
        {
            var index = new KeyedEntityIndex<TKey, TId>(keyComparer, _idComparer);
            Registry.AddIndex(index);
            return index;
        }

        /// <summary>
        /// 创建并挂载多键索引；既有实体的分类键由调用方设置。
        /// </summary>
        public MultiKeyEntityIndex<TKey, TId> CreateMultiKeyIndex<TKey>(IEqualityComparer<TKey>? keyComparer = null)
            where TKey : notnull
        {
            var index = new MultiKeyEntityIndex<TKey, TId>(keyComparer, _idComparer);
            Registry.AddIndex(index);
            return index;
        }

        /// <summary>
        /// 向接受该更新的索引通知已登记的 ID；回调异常向外传播。
        /// </summary>
        public void NotifyUpdated(TId id, EntityUpdate update)
        {
            Registry.NotifyUpdated(id, update);
        }

        /// <summary>
        /// 逐项分发更新，返回命中已登记 ID 的输入项数，而非回调次数；空引用返回零。
        /// </summary>
        public int NotifyUpdatedBatch(IEnumerable<(TId id, EntityUpdate update)>? updates)
        {
            return Registry.NotifyUpdatedBatch(updates);
        }
    }
}
