namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 定义用于派生内置事件类型的稳定名称。
    /// </summary>
    public static class RecordEventNames
    {
        /// <summary>
        /// 玩家输入命令的事件名称。
        /// </summary>
        public const string InputCommand = "inputs.command";
        /// <summary>
        /// 状态哈希采样的事件名称。
        /// </summary>
        public const string StateHashSample = "state_hash.sample";
        /// <summary>
        /// 完整世界快照的事件名称。
        /// </summary>
        public const string WorldSnapshot = "snapshots.world_state";
        /// <summary>
        /// 世界增量的事件名称。
        /// </summary>
        public const string WorldDelta = "snapshots.world_delta";
    }
}
