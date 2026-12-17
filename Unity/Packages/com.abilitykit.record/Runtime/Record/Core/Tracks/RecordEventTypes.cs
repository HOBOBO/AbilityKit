namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 提供由内置名称派生的事件类型标识。
    /// </summary>
    public static class RecordEventTypes
    {
        /// <summary>
        /// 玩家输入命令的事件类型。
        /// </summary>
        public static readonly RecordEventType InputCommand = RecordEventType.FromName(RecordEventNames.InputCommand);
        /// <summary>
        /// 状态哈希采样的事件类型。
        /// </summary>
        public static readonly RecordEventType StateHashSample = RecordEventType.FromName(RecordEventNames.StateHashSample);
        /// <summary>
        /// 完整世界快照的事件类型。
        /// </summary>
        public static readonly RecordEventType WorldSnapshot = RecordEventType.FromName(RecordEventNames.WorldSnapshot);
        /// <summary>
        /// 世界增量的事件类型。
        /// </summary>
        public static readonly RecordEventType WorldDelta = RecordEventType.FromName(RecordEventNames.WorldDelta);
    }
}
