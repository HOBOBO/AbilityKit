using System;

namespace AbilityKit.Battle.SearchTarget.Rules
{
    /// <summary>
    /// 所有非空子规则均通过时通过，并在首个失败结果处停止求值。
    /// 空规则集合视为通过。
    /// </summary>
    public sealed class AndRule : ITargetRule
    {
        private readonly ITargetRule[] _rules;

        /// <summary>
        /// 复制非空子规则数组，不复制子规则实例。
        /// </summary>
        public AndRule(params ITargetRule[] rules)
        {
            if (rules == null) throw new ArgumentNullException(nameof(rules));
            _rules = Copy(rules);
        }

        /// <summary>
        /// 按数组顺序检查非空子规则，遇到拒绝立即返回失败。
        /// </summary>
        public bool IsMatch(in SearchQuery query, SearchContext context, EntityId candidate)
        {
            for (int i = 0; i < _rules.Length; i++)
            {
                var rule = _rules[i];
                if (rule != null && !rule.IsMatch(in query, context, candidate)) return false;
            }
            return true;
        }

        private static ITargetRule[] Copy(ITargetRule[] rules)
        {
            if (rules.Length == 0) return Array.Empty<ITargetRule>();

            var snapshot = new ITargetRule[rules.Length];
            Array.Copy(rules, snapshot, rules.Length);
            return snapshot;
        }
    }

    /// <summary>
    /// 任一非空子规则通过时通过，并在首个成功结果处停止求值。
    /// 空规则集合视为不通过。
    /// </summary>
    public sealed class OrRule : ITargetRule
    {
        private readonly ITargetRule[] _rules;

        /// <summary>
        /// 复制非空子规则数组，不复制子规则实例。
        /// </summary>
        public OrRule(params ITargetRule[] rules)
        {
            if (rules == null) throw new ArgumentNullException(nameof(rules));
            _rules = Copy(rules);
        }

        /// <summary>
        /// 按数组顺序检查非空子规则，遇到通过立即返回成功。
        /// </summary>
        public bool IsMatch(in SearchQuery query, SearchContext context, EntityId candidate)
        {
            for (int i = 0; i < _rules.Length; i++)
            {
                var rule = _rules[i];
                if (rule != null && rule.IsMatch(in query, context, candidate)) return true;
            }
            return false;
        }

        private static ITargetRule[] Copy(ITargetRule[] rules)
        {
            if (rules.Length == 0) return Array.Empty<ITargetRule>();

            var snapshot = new ITargetRule[rules.Length];
            Array.Copy(rules, snapshot, rules.Length);
            return snapshot;
        }
    }

    /// <summary>
    /// 对单个子规则的结果取反。
    /// </summary>
    public sealed class NotRule : ITargetRule
    {
        private readonly ITargetRule _rule;

        /// <summary>
        /// 保存待取反的非空子规则引用。
        /// </summary>
        public NotRule(ITargetRule rule)
        {
            _rule = rule ?? throw new ArgumentNullException(nameof(rule));
        }

        /// <summary>
        /// 同步调用子规则一次并反转返回值，子规则异常照常传播。
        /// </summary>
        public bool IsMatch(in SearchQuery query, SearchContext context, EntityId candidate)
        {
            return !_rule.IsMatch(in query, context, candidate);
        }
    }
}
