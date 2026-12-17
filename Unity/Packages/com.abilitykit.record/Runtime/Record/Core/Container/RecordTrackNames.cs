namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 集中定义内置轨道名称，用于从名称派生轨道标识。
    /// </summary>
    public static class RecordTrackNames
    {
        /// <summary>
        /// 玩家输入轨道的默认名称。
        /// </summary>
        public const string Inputs = "inputs";
        /// <summary>
        /// 状态哈希采样轨道的默认名称。
        /// </summary>
        public const string StateHash = "state_hash";
        /// <summary>
        /// 完整快照轨道的默认名称。
        /// </summary>
        public const string Snapshots = "snapshots";
    }
}
