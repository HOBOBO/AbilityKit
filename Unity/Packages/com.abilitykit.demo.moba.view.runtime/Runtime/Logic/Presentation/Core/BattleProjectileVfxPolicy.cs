using AbilityKit.Demo.Moba.Share;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 从已解析的投射物表现配置中选择快照特效，不查资源、不创建平台对象。
    /// </summary>
    public static class BattleProjectileVfxPolicy
    {
        /// <summary>
        /// 选择出生、命中或退出特效；由独立 Cue 驱动的命中不在快照通道重复播放。
        /// </summary>
        public static int ResolveSnapshotVfxId(
            ProjectilePresentationEventKind kind,
            int projectileVfxId,
            int onSpawnVfxId,
            int onHitVfxId,
            int onExpireVfxId,
            bool usesHitOrdinalCue)
        {
            return kind switch
            {
                ProjectilePresentationEventKind.Spawn => onSpawnVfxId > 0 ? onSpawnVfxId : projectileVfxId,
                ProjectilePresentationEventKind.Hit => usesHitOrdinalCue ? 0 : onHitVfxId,
                ProjectilePresentationEventKind.Exit => onExpireVfxId,
                _ => 0,
            };
        }
    }
}
