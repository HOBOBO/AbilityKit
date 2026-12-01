namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 判断候选是否具备参与评分和选择的资格。
    /// </summary>
    public interface ITargetRule
    {
        /// <summary>
        /// 同步判断候选是否通过；返回失败时引擎不再执行其后续规则或评分。
        /// </summary>
        bool IsMatch(in SearchQuery query, SearchContext context, EntityId candidate);
    }
}
