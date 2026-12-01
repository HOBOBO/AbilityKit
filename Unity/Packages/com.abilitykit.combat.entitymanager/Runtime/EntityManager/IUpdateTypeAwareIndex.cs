namespace AbilityKit.Ability.Battle.EntityManager
{
    /// <summary>
    /// 支持按更新类型筛选通知的索引，不匹配的更新不进入索引回调。
    /// </summary>
    public interface IUpdateTypeAwareIndex<TId> : IEntityIndex<TId>
    {
        /// <summary>
        /// 判断是否接收该类型的更新；不影响新增、回填和移除通知。
        /// </summary>
        bool Accepts(int updateType);
    }
}
