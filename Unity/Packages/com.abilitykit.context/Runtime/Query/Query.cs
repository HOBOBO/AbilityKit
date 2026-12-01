using System;
using System.Collections.Generic;

namespace AbilityKit.Context
{
    /// <summary>
    /// 描述按注册属性类型编号筛选实体的条件。
    /// </summary>
    public readonly struct QueryCondition
    {
        /// <summary>
        /// 获取要求存在或不存在指定属性的条件种类。
        /// </summary>
        public QueryConditionKind Kind { get; }

        /// <summary>
        /// 获取进程内注册的属性类型编号，不用于持久化。
        /// </summary>
        public int PropertyTypeId { get; }

        /// <summary>
        /// 创建使用指定类型编号的条件，不对编号做额外校验。
        /// </summary>
        public QueryCondition(QueryConditionKind kind, int propertyTypeId)
        {
            Kind = kind;
            PropertyTypeId = propertyTypeId;
        }
    }

    /// <summary>
    /// 控制候选实体是否必须包含指定属性。
    /// </summary>
    public enum QueryConditionKind
    {
        /// <summary>
        /// 保留包含指定属性的实体。
        /// </summary>
        With = 0,

        /// <summary>
        /// 保留不包含指定属性的实体。
        /// </summary>
        Without = 1
    }

    /// <summary>
    /// 可重用的上下文实体查询；可持续追加条件，不支持并发配置或执行。
    /// </summary>
    public sealed class Query
    {
        private readonly ContextRegistry _registry;
        private readonly List<QueryCondition> _conditions = new List<QueryCondition>();
        private readonly List<Func<ContextRegistry, long, bool>> _entityPredicates = new List<Func<ContextRegistry, long, bool>>();

        internal Query(ContextRegistry registry = null)
        {
            _registry = registry;
        }

        /// <summary>
        /// 追加要求指定属性存在的条件；属性类型未登记时先登记。
        /// </summary>
        public Query With<T>() where T : IProperty
        {
            var type = PropertyTypeRegistry.Instance.Get<T>() ?? PropertyTypeRegistry.Instance.Register<T>();
            _conditions.Add(new QueryCondition(QueryConditionKind.With, type.Id));
            return this;
        }

        /// <summary>
        /// 追加要求指定属性不存在的条件；属性类型未登记时先登记。
        /// </summary>
        public Query Without<T>() where T : IProperty
        {
            var type = PropertyTypeRegistry.Instance.Get<T>() ?? PropertyTypeRegistry.Instance.Register<T>();
            _conditions.Add(new QueryCondition(QueryConditionKind.Without, type.Id));
            return this;
        }

        /// <summary>
        /// 追加实体编号谓词；在属性存在性筛选之后，按追加顺序在注册表锁外调用。
        /// </summary>
        public Query Where(Func<long, bool> predicate)
        {
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            _entityPredicates.Add((_, entityId) => predicate(entityId));
            return this;
        }

        /// <summary>
        /// 追加属性谓词；在执行到该谓词时读取当前属性，缺失时不调用用户回调并拒绝实体。
        /// </summary>
        public Query Where<T>(Func<long, T, bool> predicate) where T : class, IProperty
        {
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            _entityPredicates.Add((registry, entityId) =>
            {
                var property = registry.Get<T>(entityId);
                return property != null && predicate(entityId, property);
            });
            return this;
        }

        /// <summary>
        /// 针对所绑定注册表立即执行查询并返回本次结果。
        /// </summary>
        public IEnumerable<long> Execute()
        {
            if (_registry == null)
                throw new InvalidOperationException("Query was not created by QueryBuilder. Use Execute(ContextRegistry) or ContextRegistry.Query().CreateQuery().");

            return Execute(_registry);
        }

        /// <summary>
        /// 针对指定注册表立即执行查询，按注册表枚举顺序返回满足条件的实体编号，不额外排序。
        /// </summary>
        /// <remarks>
        /// 先筛出候选，再在锁外按追加顺序执行谓词并短路；谓词异常直接传播。
        /// 本次执行的候选和谓词列表不会因回调而改变，属性谓词仍读取当前值，整个查询不是事务。
        /// </remarks>
        public IEnumerable<long> Execute(ContextRegistry registry)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));

            var candidates = registry.CopyQueryCandidates(_conditions);
            if (_entityPredicates.Count == 0 || candidates.Count == 0)
            {
                return candidates;
            }

            var predicates = _entityPredicates.ToArray();
            var retained = 0;
            for (var index = 0; index < candidates.Count; index++)
            {
                var entityId = candidates[index];
                if (MatchesPredicates(registry, entityId, predicates))
                {
                    candidates[retained++] = entityId;
                }
            }

            candidates.RemoveRange(retained, candidates.Count - retained);
            return candidates;
        }

        private static bool MatchesPredicates(ContextRegistry registry, long entityId, Func<ContextRegistry, long, bool>[] predicates)
        {
            foreach (var predicate in predicates)
            {
                if (!predicate(registry, entityId))
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// 为特定上下文注册表创建独立查询。
    /// </summary>
    public sealed class QueryBuilder
    {
        private readonly ContextRegistry _registry;

        internal QueryBuilder(ContextRegistry registry)
        {
            _registry = registry;
        }

        /// <summary>
        /// 创建绑定到当前注册表、尚未添加筛选条件的查询。
        /// </summary>
        public Query CreateQuery()
        {
            return new Query(_registry);
        }
    }
}
