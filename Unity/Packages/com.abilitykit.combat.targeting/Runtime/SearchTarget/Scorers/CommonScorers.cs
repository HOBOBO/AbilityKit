#nullable enable
namespace AbilityKit.Battle.SearchTarget.Scorers
{
    /// <summary>
    /// 固定分数评分器
    /// </summary>
    [TargetScorer(0x2001, "Zero")]
    public sealed class ZeroScorer : ITargetScorer
    {
        /// <summary>
        /// 为所有候选返回零分，使该项不区分候选。
        /// </summary>
        public float Score(in SearchQuery query, SearchContext context, EntityId candidate)
        {
            return 0f;
        }
    }

    /// <summary>
    /// 基于哈希的确定性随机评分器
    /// </summary>
    [TargetScorer(0x2002, "SeededHashRandom")]
    public sealed class SeededHashRandomScorer : ITargetScorer
    {
        private readonly SearchContextKey<int>? _seedKey;
        private readonly int _seed;

        /// <summary>
        /// 使用固定种子创建评分器，不读取上下文种子。
        /// </summary>
        public SeededHashRandomScorer(int seed)
        {
            _seed = seed;
        }

        /// <summary>
        /// 从指定非空键读取查询种子；上下文或种子缺失时按零处理。
        /// </summary>
        public SeededHashRandomScorer(SearchContextKey<int> seedKey)
        {
            _seedKey = seedKey ?? throw new System.ArgumentNullException(nameof(seedKey));
        }

        /// <summary>
        /// 基于种子和完整句柄计算大于等于零且小于一的分数，不消耗随机数状态。
        /// </summary>
        public float Score(in SearchQuery query, SearchContext? context, EntityId candidate)
        {
            var seed = _seed;
            if (_seedKey != null && context != null && context.TryGetData(_seedKey, out var contextSeed))
            {
                seed = contextSeed;
            }

            unchecked
            {
                var value = candidate.Value;
                uint x = (uint)(seed * 0x9E3779B9) ^ (uint)value ^ (uint)(value >> 32);
                x ^= x >> 16;
                x *= 0x7FEB352D;
                x ^= x >> 15;
                x *= 0x846CA68B;
                x ^= x >> 16;

                return (x & 0x00FFFFFFu) / 16777216f;
            }
        }
    }

    /// <summary>
    /// 基于距离的评分器（距离越近分数越高）
    /// </summary>
    [TargetScorer(0x2004, "DistanceToEntity")]
    public sealed class DistanceToEntityScorer : ITargetScorer
    {
        private readonly EntityId _source;

        /// <summary>
        /// 指定距离计算的源实体，执行时从上下文读取其位置。
        /// </summary>
        public DistanceToEntityScorer(EntityId source)
        {
            _source = source;
        }

        /// <summary>
        /// 返回负距离平方，降序时近者优先；任一位置不可用时返回负无穷而非排除候选。
        /// </summary>
        public float Score(in SearchQuery query, SearchContext context, EntityId candidate)
        {
            var pos = context.PositionProvider;
            if (pos == null) return float.NegativeInfinity;
            if (!pos.TryGetPosition(_source, out var src)) return float.NegativeInfinity;
            if (!pos.TryGetPosition(candidate, out var p)) return float.NegativeInfinity;

            var dx = p.X - src.X;
            var dy = p.Y - src.Y;
            return -(dx * dx + dy * dy);
        }
    }
}
