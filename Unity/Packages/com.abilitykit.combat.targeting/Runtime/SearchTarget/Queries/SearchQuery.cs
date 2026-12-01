#nullable enable
using System.Collections.Generic;

namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 单次目标查询的组合配置；复制规则和排序项序列，不复制其中的策略实例。
    /// </summary>
    public readonly struct SearchQuery
    {
        private static readonly ITargetRule[] EmptyRules = new ITargetRule[0];
        private static readonly SearchOrder[] EmptyOrders = new SearchOrder[0];

        /// <summary>
        /// 候选来源；直接交给引擎执行时，空来源产生零结果。
        /// </summary>
        public readonly ICandidateProvider? Provider;

        /// <summary>
        /// 按声明顺序执行的规则序列；跳过空规则，首个拒绝即结束候选检查。
        /// </summary>
        public readonly IReadOnlyList<ITargetRule> Rules;

        /// <summary>
        /// 按优先级从高到低排列的排序项；所有项比较相等时再比较实体键。
        /// </summary>
        public readonly IReadOnlyList<SearchOrder> Orders;

        /// <summary>
        /// 可选的结果选择器；为空时由引擎按查询排序项排序并截断。
        /// </summary>
        public readonly ITargetSelector? Selector;

        /// <summary>
        /// 输出数量上限；零表示不限，不用于限制候选遍历。
        /// </summary>
        public readonly int MaxCount;

        /// <summary>
        /// 选择前对合格候选应用的去重策略。
        /// </summary>
        public readonly SearchDuplicatePolicy DuplicatePolicy;

        /// <summary>
        /// 构建查询并复制规则与排序项；空序列按空集合处理。
        /// </summary>
        /// <remarks>
        /// 拒绝负上限、未知去重策略、无评分器或排序方向无效的排序项。规则与排序项序列只供读取。
        /// </remarks>
        public SearchQuery(
            ICandidateProvider? provider,
            IReadOnlyList<ITargetRule>? rules,
            IReadOnlyList<SearchOrder>? orders,
            ITargetSelector? selector,
            int maxCount,
            SearchDuplicatePolicy duplicatePolicy = SearchDuplicatePolicy.Preserve)
        {
            if (maxCount < 0) throw new System.ArgumentOutOfRangeException(nameof(maxCount));
            if (duplicatePolicy != SearchDuplicatePolicy.Preserve &&
                duplicatePolicy != SearchDuplicatePolicy.DistinctByEntityKey)
            {
                throw new System.ArgumentOutOfRangeException(nameof(duplicatePolicy));
            }

            Provider = provider;
            Rules = CopyRules(rules);
            Orders = CopyOrders(orders);
            Selector = selector;
            MaxCount = maxCount;
            DuplicatePolicy = duplicatePolicy;
        }

        /// <summary>
        /// 指示查询是否设置了正数结果上限。
        /// </summary>
        public bool HasMaxCount => MaxCount > 0;

        private static IReadOnlyList<SearchOrder> CopyOrders(IReadOnlyList<SearchOrder>? orders)
        {
            if (orders == null || orders.Count == 0) return EmptyOrders;
            var copy = new SearchOrder[orders.Count];
            for (int i = 0; i < orders.Count; i++)
            {
                var order = orders[i];
                if (order.Scorer == null)
                {
                    throw new System.ArgumentException(
                        $"Search order at index {i} requires a scorer.",
                        nameof(orders));
                }
                if (order.Direction != SearchSortDirection.ScoreDescending &&
                    order.Direction != SearchSortDirection.ScoreAscending)
                {
                    throw new System.ArgumentException(
                        $"Search order at index {i} has an invalid direction.",
                        nameof(orders));
                }
                copy[i] = order;
            }
            return copy;
        }

        private static IReadOnlyList<ITargetRule> CopyRules(IReadOnlyList<ITargetRule>? rules)
        {
            if (rules == null || rules.Count == 0) return EmptyRules;

            var copy = new ITargetRule[rules.Count];
            for (int i = 0; i < rules.Count; i++)
            {
                copy[i] = rules[i];
            }
            return copy;
        }

    }

    /// <summary>
    /// 单个排序项中分数的比较方向。
    /// </summary>
    public enum SearchSortDirection
    {
        /// <summary>
        /// 高分优先。
        /// </summary>
        ScoreDescending = 0,

        /// <summary>
        /// 低分优先。
        /// </summary>
        ScoreAscending = 1,
    }

    /// <summary>
    /// 控制查询引擎是否合并重复的候选。
    /// </summary>
    public enum SearchDuplicatePolicy
    {
        /// <summary>
        /// 不额外去重，重复候选可各自参与选择。
        /// </summary>
        Preserve = 0,

        /// <summary>
        /// 每个实体键只接受首个通过规则和评分的候选，是否最终入选不影响去重。
        /// </summary>
        DistinctByEntityKey = 1,
    }
}
