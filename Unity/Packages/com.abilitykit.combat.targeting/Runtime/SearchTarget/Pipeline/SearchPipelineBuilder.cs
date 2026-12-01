#nullable enable

using System;
using System.Collections.Generic;

namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 组装单次目标查询的构建器，按需租用规则和排序项列表。
    /// </summary>
    /// <remarks>
    /// 在同一局部变量上逐步配置，并在完成后释放。流式方法按值返回构建器；
    /// 链式调用在副本上写入的配置或新租用的列表不一定归原变量持有，不要分别使用或释放副本。
    /// 构建得到的查询不依赖这些临时列表，但仍共享提供者、规则、评分器和选择器实例。
    /// </remarks>
    public ref struct SearchPipelineBuilder
    {
        private ICandidateProvider? _provider;
        private List<ITargetRule>? _rules;
        private List<SearchOrder>? _orders;
        private ITargetSelector? _selector;
        private int _maxCount;
        private SearchSortDirection _sortDirection;
        private SearchDuplicatePolicy _duplicatePolicy;

        /// <summary>
        /// 创建默认降序、无结果上限且保留重复候选的空构建器。
        /// </summary>
        public static SearchPipelineBuilder Create() => default;

        /// <summary>
        /// 替换候选提供者；传入空引用将清除现有提供者。
        /// </summary>
        public SearchPipelineBuilder From(ICandidateProvider? provider)
        {
            _provider = provider;
            return this;
        }

        /// <summary>
        /// 在现有规则后追加一条规则，忽略空引用。
        /// </summary>
        public SearchPipelineBuilder Filter(ITargetRule? rule)
        {
            if (rule == null) return this;
            GetOrRentRuleList().Add(rule);
            return this;
        }

        /// <summary>
        /// 按传入顺序追加规则，忽略空数组或空元素。
        /// </summary>
        public SearchPipelineBuilder Filter(params ITargetRule?[]? rules)
        {
            if (rules == null || rules.Length == 0) return this;
            for (int i = 0; i < rules.Length; i++)
            {
                var rule = rules[i];
                if (rule != null) GetOrRentRuleList().Add(rule);
            }
            return this;
        }

        /// <summary>
        /// 追加注册表创建的规则；返回空规则时不修改构建器中的规则。
        /// </summary>
        public SearchPipelineBuilder FilterById(int ruleId)
        {
            var rule = TargetRuleRegistry.Instance.Create(ruleId);
            return Filter(rule);
        }

        /// <summary>
        /// 清除已有排序项，并用当前主排序方向设置新的首项；空评分器仅清除排序项。
        /// </summary>
        public SearchPipelineBuilder ScoreBy(ITargetScorer? scorer)
        {
            return ScoreBy(scorer, _sortDirection);
        }

        /// <summary>
        /// 清除已有排序项并设置主排序方向；评分器非空时以该方向添加首项。
        /// </summary>
        public SearchPipelineBuilder ScoreBy(ITargetScorer? scorer, SearchSortDirection direction)
        {
            _orders?.Clear();
            if (scorer != null) GetOrRentOrderList().Add(new SearchOrder(scorer, direction));
            _sortDirection = direction;
            return this;
        }

        /// <summary>
        /// 用注册表创建的评分器替换排序项，沿用当前主方向；返回空评分器时保留原配置。
        /// </summary>
        public SearchPipelineBuilder ScoreById(int scorerId)
        {
            var scorer = TargetScorerRegistry.Instance.Create(scorerId);
            return scorer != null ? ScoreBy(scorer) : this;
        }

        /// <summary>
        /// 用注册表创建的评分器和指定方向替换排序项；返回空评分器时保留原配置。
        /// </summary>
        public SearchPipelineBuilder ScoreById(int scorerId, SearchSortDirection direction)
        {
            var scorer = TargetScorerRegistry.Instance.Create(scorerId);
            return scorer != null ? ScoreBy(scorer, direction) : this;
        }

        /// <summary>
        /// 在现有排序项后按指定方向追加一项，忽略空评分器。
        /// </summary>
        public SearchPipelineBuilder ThenScoreBy(
            ITargetScorer? scorer,
            SearchSortDirection direction = SearchSortDirection.ScoreDescending)
        {
            if (scorer == null) return this;
            GetOrRentOrderList().Add(new SearchOrder(scorer, direction));
            return this;
        }

        /// <summary>
        /// 从注册表创建评分器并追加排序项；返回空评分器时不追加。
        /// </summary>
        public SearchPipelineBuilder ThenScoreById(
            int scorerId,
            SearchSortDirection direction = SearchSortDirection.ScoreDescending)
        {
            return ThenScoreBy(TargetScorerRegistry.Instance.Create(scorerId), direction);
        }

        /// <summary>
        /// 替换选择器；传入空引用时恢复为引擎的默认排序与截断。
        /// </summary>
        public SearchPipelineBuilder Select(ITargetSelector? selector)
        {
            _selector = selector;
            return this;
        }

        /// <summary>
        /// 使用注册表创建的选择器；返回空选择器时保留原选择器。
        /// </summary>
        public SearchPipelineBuilder SelectById(int selectorId)
        {
            var selector = TargetSelectorRegistry.Instance.Create(selectorId);
            if (selector != null) _selector = selector;
            return this;
        }

        /// <summary>
        /// 设置结果数量上限；零代表不限，负数会抛出参数越界异常。
        /// </summary>
        public SearchPipelineBuilder Take(int maxCount)
        {
            if (maxCount < 0) throw new ArgumentOutOfRangeException(nameof(maxCount));
            _maxCount = maxCount;
            return this;
        }

        /// <summary>
        /// 关闭引擎的候选去重，保留提供者流中的重复候选。
        /// </summary>
        public SearchPipelineBuilder PreserveDuplicateCandidates()
        {
            _duplicatePolicy = SearchDuplicatePolicy.Preserve;
            return this;
        }

        /// <summary>
        /// 按实体键去重，同键以首先通过规则和评分的候选为准。
        /// </summary>
        public SearchPipelineBuilder DistinctCandidatesByEntityKey()
        {
            _duplicatePolicy = SearchDuplicatePolicy.DistinctByEntityKey;
            return this;
        }

        /// <summary>
        /// 将主排序方向和已有首项改为降序，不修改后续排序项。
        /// </summary>
        public SearchPipelineBuilder OrderByScoreDescending()
        {
            return SetPrimaryDirection(SearchSortDirection.ScoreDescending);
        }

        /// <summary>
        /// 将主排序方向和已有首项改为升序，不修改后续排序项。
        /// </summary>
        public SearchPipelineBuilder OrderByScoreAscending()
        {
            return SetPrimaryDirection(SearchSortDirection.ScoreAscending);
        }

        /// <summary>
        /// 复制规则与排序项列表并构建查询；不释放或重置本构建器。
        /// </summary>
        public SearchQuery Build()
        {
            return new SearchQuery(
                _provider,
                _rules,
                _orders,
                _selector,
                _maxCount,
                _duplicatePolicy);
        }

        /// <summary>
        /// 保留的兼容入口，行为等同于 <see cref='Build'/>；新代码直接调用后者。
        /// </summary>
        [Obsolete("Build already creates an owned rule snapshot. Use Build instead.")]
        public SearchQuery BuildCopy()
        {
            return Build();
        }

        /// <summary>
        /// 构建并同步执行查询；结果租约由调用方释放，构建器维护独立的生命周期。
        /// </summary>
        public SearchResult Execute(TargetSearchEngine engine, SearchContext context)
        {
            var query = Build();
            return engine.SearchIds(in query, context);
        }

        /// <summary>
        /// 构建并同步执行查询；引擎清空并填充调用方的列表。
        /// </summary>
        public void Execute(TargetSearchEngine engine, SearchContext context, List<EntityId> results)
        {
            var query = Build();
            engine.SearchIds(in query, context, results);
        }

        /// <summary>
        /// 归还本实例租用的列表并恢复创建时的配置，可在原变量上继续组装。
        /// </summary>
        /// <remarks>
        /// 同一变量可重复释放，不影响已构建的查询；对副本分别释放不受保护。
        /// </remarks>
        public void Dispose()
        {
            var rules = _rules;
            var orders = _orders;
            this = default;
            TargetingPool.ReleaseRuleList(rules);
            TargetingPool.ReleaseOrderList(orders);
        }

        private SearchPipelineBuilder SetPrimaryDirection(SearchSortDirection direction)
        {
            _sortDirection = direction;
            if (_orders != null && _orders.Count > 0)
            {
                _orders[0] = new SearchOrder(_orders[0].Scorer, direction);
            }
            return this;
        }

        private List<ITargetRule> GetOrRentRuleList() => _rules ??= TargetingPool.RentRuleList();

        private List<SearchOrder> GetOrRentOrderList() => _orders ??= TargetingPool.RentOrderList();
    }
}
