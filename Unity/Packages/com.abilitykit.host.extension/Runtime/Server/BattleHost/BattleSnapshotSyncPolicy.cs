namespace AbilityKit.Ability.Host.Extensions.Server.BattleHost
{
    /// <summary>
    /// 按宿主帧间隔决定是否发布快照及是否生成全量快照；不跟踪观察者基线或送达状态。
    /// </summary>
    public sealed class BattleSnapshotSyncPolicy
    {
        /// <summary>
        /// 使用每帧发布策略，单独配置生成全量快照的间隔。
        /// </summary>
        public BattleSnapshotSyncPolicy(int fullSnapshotInterval = 30)
            : this(snapshotInterval: 1, fullSnapshotInterval: fullSnapshotInterval)
        {
        }

        /// <summary>
        /// 指定两种间隔，单位均为帧；非正值分别回退到一帧和三十帧。
        /// </summary>
        public BattleSnapshotSyncPolicy(int snapshotInterval, int fullSnapshotInterval)
        {
            SnapshotInterval = snapshotInterval > 0 ? snapshotInterval : 1;
            FullSnapshotInterval = fullSnapshotInterval > 0 ? fullSnapshotInterval : 30;
        }

        /// <summary>
        /// 允许发布快照的帧间隔。
        /// </summary>
        public int SnapshotInterval { get; }

        /// <summary>
        /// 独立判断是否生成全量快照的帧间隔。
        /// </summary>
        public int FullSnapshotInterval { get; }

        /// <summary>
        /// 只检查本次世界是否推进且存在观察者，不检查发布间隔。
        /// </summary>
        public bool ShouldPublish(int observerCount, bool worldTicked)
        {
            return observerCount > 0 && worldTicked;
        }

        /// <summary>
        /// 先检查观察者和推进结果，再允许非正帧及命中间隔的正帧发布。
        /// </summary>
        public bool ShouldPublish(int frame, int observerCount, bool worldTicked)
        {
            return ShouldPublish(observerCount, worldTicked)
                && (frame <= 0 || frame % SnapshotInterval == 0);
        }

        /// <summary>
        /// 非正帧或命中全量间隔时返回真；不意味着该帧一定会发布。
        /// </summary>
        public bool ShouldCreateFullSnapshot(int frame)
        {
            return frame <= 0 || frame % FullSnapshotInterval == 0;
        }
    }
}
