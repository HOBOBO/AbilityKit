namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 为一个查询排序项计算候选的分数；比较方向由排序项指定。
    /// </summary>
    public interface ITargetScorer
    {
        /// <summary>
        /// 同步返回候选分数；非数值分数会排除候选，正负无穷仍参与排序。
        /// </summary>
        float Score(in SearchQuery query, SearchContext context, EntityId candidate);
    }
}
