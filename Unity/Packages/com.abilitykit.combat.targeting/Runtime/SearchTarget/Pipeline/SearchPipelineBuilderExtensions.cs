namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 组装常用筛选、评分和选择器的查询快捷入口。
    /// </summary>
    /// <remarks>
    /// 扩展方法按值传递构建器，应继续使用返回值，不要丢弃结果或同时保留两个所有者。
    /// </remarks>
    public static class SearchPipelineBuilderExtensions
    {
        /// <summary>
        /// 按给定圆心和半径追加圆形位置过滤。
        /// </summary>
        public static SearchPipelineBuilder FilterCircle(this SearchPipelineBuilder builder, Vec2 origin, float radius)
        {
            return builder.Filter(new Rules.CircleShapeRule(origin, radius));
        }

        /// <summary>
        /// 追加以给定方向为轴线的扇形过滤，半角以度为单位。
        /// </summary>
        public static SearchPipelineBuilder FilterSector(this SearchPipelineBuilder builder, Vec2 origin, Vec2 forward, float radius, float halfAngleDegrees)
        {
            return builder.Filter(new Rules.SectorShapeRule(origin, forward, radius, halfAngleDegrees));
        }

        /// <summary>
        /// 追加引用给定集合的白名单过滤，不复制集合。
        /// </summary>
        public static SearchPipelineBuilder FilterWhitelist(this SearchPipelineBuilder builder, IEntityIdSet set)
        {
            return builder.Filter(new Rules.WhitelistRule(set));
        }

        /// <summary>
        /// 追加引用给定集合的黑名单过滤，不复制集合。
        /// </summary>
        public static SearchPipelineBuilder FilterBlacklist(this SearchPipelineBuilder builder, IEntityIdSet set)
        {
            return builder.Filter(new Rules.BlacklistRule(set));
        }

        /// <summary>
        /// 追加规则以排除等于给定句柄的候选。
        /// </summary>
        public static SearchPipelineBuilder Exclude(this SearchPipelineBuilder builder, EntityId entity)
        {
            return builder.Filter(new Rules.ExcludeEntityRule(entity));
        }

        /// <summary>
        /// 用到源实体的负距离平方替换评分项，沿用当前主排序方向。
        /// </summary>
        public static SearchPipelineBuilder ScoreByDistance(this SearchPipelineBuilder builder, EntityId source)
        {
            return builder.ScoreBy(new Scorers.DistanceToEntityScorer(source));
        }

        /// <summary>
        /// 用基于上下文种子和实体句柄的确定性哈希评分替换评分项。
        /// </summary>
        public static SearchPipelineBuilder ScoreByRandom(
            this SearchPipelineBuilder builder,
            SearchContextKey<int> seedKey)
        {
            return builder.ScoreBy(new Scorers.SeededHashRandomScorer(seedKey));
        }

        /// <summary>
        /// 设置结果上限并选用完整命中排序；零表示不限，此入口不启用流式选择。
        /// </summary>
        public static SearchPipelineBuilder TopK(this SearchPipelineBuilder builder, int k)
        {
            return builder.Take(k).Select(new Selectors.TopKByScoreSelector());
        }
    }
}
