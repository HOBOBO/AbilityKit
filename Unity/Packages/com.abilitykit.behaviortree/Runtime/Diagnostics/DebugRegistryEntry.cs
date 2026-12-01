namespace AbilityKit.BehaviorTree.Diagnostics
{
    /// <summary>
    /// 一次查询取得的登记项；持有视图的强引用，但不复制视图的动态状态。
    /// </summary>
    public sealed class DebugRegistryEntry
    {
        /// <summary>
        /// 获取本进程内的登记序号，用于排序和区分实例，不是业务或持久化标识。
        /// </summary>
        public long Id { get; }

        /// <summary>
        /// 获取登记时提供的视图；注销后仍可持有该引用，但不会重新登记实例。
        /// </summary>
        public TreeDebugView View { get; }

        internal DebugRegistryEntry(long id, TreeDebugView view)
        {
            Id = id;
            View = view;
        }
    }
}
