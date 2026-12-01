namespace AbilityKit.Ability.Battle.EntityManager
{
    /// <summary>
    /// 自定义索引可使用的单键设置载荷；内建索引不会自动消费。
    /// </summary>
    public readonly struct SetKeyUpdate<TKey>
    {
        /// <summary>
        /// 调用双方约定的更新类型编号。
        /// </summary>
        public readonly int UpdateType;

        /// <summary>
        /// 希望写入的分类键。
        /// </summary>
        public readonly TKey Key;

        /// <summary>
        /// 创建单键设置载荷，不校验或修改索引。
        /// </summary>
        public SetKeyUpdate(int updateType, TKey key)
        {
            UpdateType = updateType;
            Key = key;
        }
    }

    /// <summary>
    /// 自定义索引可使用的多键追加载荷；内建索引不会自动消费。
    /// </summary>
    public readonly struct AddKeyUpdate<TKey>
    {
        /// <summary>
        /// 调用双方约定的更新类型编号。
        /// </summary>
        public readonly int UpdateType;

        /// <summary>
        /// 希望追加的分类键。
        /// </summary>
        public readonly TKey Key;

        /// <summary>
        /// 创建多键追加载荷，不校验或修改索引。
        /// </summary>
        public AddKeyUpdate(int updateType, TKey key)
        {
            UpdateType = updateType;
            Key = key;
        }
    }

    /// <summary>
    /// 自定义索引可使用的多键移除载荷；内建索引不会自动消费。
    /// </summary>
    public readonly struct RemoveKeyUpdate<TKey>
    {
        /// <summary>
        /// 调用双方约定的更新类型编号。
        /// </summary>
        public readonly int UpdateType;

        /// <summary>
        /// 希望移除的分类键。
        /// </summary>
        public readonly TKey Key;

        /// <summary>
        /// 创建多键移除载荷，不校验或修改索引。
        /// </summary>
        public RemoveKeyUpdate(int updateType, TKey key)
        {
            UpdateType = updateType;
            Key = key;
        }
    }
}
