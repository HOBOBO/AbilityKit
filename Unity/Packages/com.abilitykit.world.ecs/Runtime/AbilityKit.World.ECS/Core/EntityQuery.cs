using System;

namespace AbilityKit.World.ECS
{
    #region 单组件查询

    /// <summary>
    /// 保存单个值组件的查询条件；遍历时读取当时的世界数据，不保留结果。
    /// </summary>
    public readonly struct EntityQuery<T1>
        where T1 : struct
    {
        private readonly int _typeId1;
        private readonly EntityWorld _world;

        internal EntityQuery(int typeId1, EntityWorld world)
        {
            _typeId1 = typeId1;
            _world = world;
        }

        /// <summary>
        /// 同步访问匹配的实体和组件值副本，不承诺访问顺序。
        /// </summary>
        public void ForEach(Action<IEntity, T1> visitor)
        {
            _world.QueryImpl<T1>(_typeId1, visitor);
        }

        /// <summary>
        /// 重新遍历当前匹配项并统计数量，不缓存先前结果。
        /// </summary>
        public int Count()
        {
            int count = 0;
            ForEach((_, _) => count++);
            return count;
        }

        /// <summary>
        /// 检查遍历是否至少访问一项；当前实现不会首项命中即停止。
        /// </summary>
        public bool Any()
        {
            bool found = false;
            ForEach((_, _) => found = true);
            return found;
        }
    }

    #endregion

    #region 双组件查询

    /// <summary>
    /// 保存两个值组件的查询条件，只匹配同时拥有两种组件的实体。
    /// </summary>
    public readonly struct EntityQuery<T1, T2>
        where T1 : struct where T2 : struct
    {
        private readonly int _typeId1;
        private readonly int _typeId2;
        private readonly EntityWorld _world;

        internal EntityQuery(int typeId1, int typeId2, EntityWorld world)
        {
            _typeId1 = typeId1;
            _typeId2 = typeId2;
            _world = world;
        }

        /// <summary>
        /// 同步访问当前匹配的实体和两个组件值副本，不承诺访问顺序。
        /// </summary>
        public void ForEach(Action<IEntity, T1, T2> visitor)
        {
            _world.QueryImpl<T1, T2>(_typeId1, _typeId2, visitor);
        }

        /// <summary>
        /// 遍历当前同时匹配两个组件的实体并计数。
        /// </summary>
        public int Count()
        {
            int count = 0;
            ForEach((_, _, _) => count++);
            return count;
        }

        /// <summary>
        /// 判断是否访问到至少一个同时匹配的实体，遍历不会提前结束。
        /// </summary>
        public bool Any()
        {
            bool found = false;
            ForEach((_, _, _) => found = true);
            return found;
        }
    }

    #endregion

    #region 三组件查询

    /// <summary>
    /// 保存三个值组件的查询条件，只匹配同时拥有三种组件的实体。
    /// </summary>
    public readonly struct EntityQuery<T1, T2, T3>
        where T1 : struct where T2 : struct where T3 : struct
    {
        private readonly int _typeId1;
        private readonly int _typeId2;
        private readonly int _typeId3;
        private readonly EntityWorld _world;

        internal EntityQuery(int typeId1, int typeId2, int typeId3, EntityWorld world)
        {
            _typeId1 = typeId1;
            _typeId2 = typeId2;
            _typeId3 = typeId3;
            _world = world;
        }

        /// <summary>
        /// 同步访问当前匹配的实体和三个组件值副本，不承诺访问顺序。
        /// </summary>
        public void ForEach(Action<IEntity, T1, T2, T3> visitor)
        {
            _world.QueryImpl<T1, T2, T3>(_typeId1, _typeId2, _typeId3, visitor);
        }

        /// <summary>
        /// 遍历当前同时匹配三个组件的实体并计数。
        /// </summary>
        public int Count()
        {
            int count = 0;
            ForEach((_, _, _, _) => count++);
            return count;
        }

        /// <summary>
        /// 判断是否访问到至少一个同时匹配的实体，遍历不会提前结束。
        /// </summary>
        public bool Any()
        {
            bool found = false;
            ForEach((_, _, _, _) => found = true);
            return found;
        }
    }

    #endregion
}
