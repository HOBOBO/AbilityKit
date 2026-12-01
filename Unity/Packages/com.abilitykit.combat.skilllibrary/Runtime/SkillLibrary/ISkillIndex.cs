namespace AbilityKit.Ability.Battle.SkillLibrary
{
    /// <summary>
    /// 技能库的同步索引通知；异常会中断通知，不撤销已经写入的主表或索引记录。
    /// </summary>
    public interface ISkillIndex<TKey, TData>
    {
        /// <summary>
        /// 接收新增记录，也用于回填索引挂载前已有的记录。
        /// </summary>
        void OnAdded(TKey key, TData data);

        /// <summary>
        /// 在主表删除记录后接收原数据，用于清理派生关系。
        /// </summary>
        void OnRemoved(TKey key, TData data);

        /// <summary>
        /// 接收替换前后的数据和更新通知；显式通知可能传入同一对象。
        /// </summary>
        void OnUpdated(TKey key, TData oldData, TData newData, SkillUpdate update);
    }
}
