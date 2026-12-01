namespace AbilityKit.Ability.Battle.EntityManager
{
    /// <summary>
    /// 实体 ID 注册表的同步索引回调。回调不得重入写入注册表，异常不撤销已执行的操作。
    /// </summary>
    public interface IEntityIndex<TId>
    {
        /// <summary>
        /// 在实体 ID 加入注册表后调用，也用于为晚挂载索引回填既有 ID。
        /// </summary>
        void OnEntityAdded(TId id);

        /// <summary>
        /// 在实体 ID 移出注册表后调用，用于清理该 ID 的索引关系。
        /// </summary>
        void OnEntityRemoved(TId id);

        /// <summary>
        /// 接收已登记实体的领域更新通知；如何处理载荷由索引实现决定。
        /// </summary>
        void OnEntityUpdated(TId id, EntityUpdate update);
    }
}
