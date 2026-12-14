using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Extensions.FrameSync
{
    /// <summary>
    /// 用调用方已经导入的权威世界基线重建预测历史，不负责权威数据的传输或导入。
    /// </summary>
    public interface IClientPredictionBaselineControl
    {
        /// <summary>
        /// 在调用方完成权威基线导入后尝试重建该世界的预测历史，不导入快照本身。
        /// </summary>
        bool TryRebase(WorldId worldId, FrameIndex baselineFrame);
    }

    /// <summary>
    /// 预测世界的可选恢复边界。读水位不以输入确认帧或本地时钟兜底。
    /// </summary>
    public interface IClientPredictionRestoreFloor
    {
        /// <summary>
        /// 读取对应世界已经生效的最早可恢复帧。
        /// </summary>
        bool TryGetRestoreFloor(WorldId worldId, out FrameIndex frame);
    }

    /// <summary>
    /// 读取帧同步预测诊断；无世界参数的统计为驱动器级，不是某一世界的提交或确认凭据。
    /// </summary>
    public interface IClientPredictionDriverStats
    {
        /// <summary>
        /// 本地输入的配置延迟，单位为帧；不代表实际网络时延。
        /// </summary>
        int InputDelayFrames { get; }

        /// <summary>
        /// 允许超前确认帧预测的配置上限；零表示禁用超前预测。
        /// </summary>
        int MaxPredictionAheadFrames { get; }

        /// <summary>
        /// 应用其他上限之前的预测窗口下限，单位为帧。
        /// </summary>
        int MinPredictionWindow { get; }

        /// <summary>
        /// 原始输入积压样本参与指数平滑的权重。
        /// </summary>
        float BacklogEwmaAlpha { get; }

        /// <summary>
        /// 最近更新的原始积压，即目标帧减确认帧并截断到非负。
        /// </summary>
        int CurrentBacklogRaw { get; }

        /// <summary>
        /// 最近更新的平滑积压，单位为帧，尚未取整。
        /// </summary>
        float CurrentBacklogEwma { get; }

        /// <summary>
        /// 最近计算的可预测帧数，已受窗口和理想帧边界限制。
        /// </summary>
        int CurrentPredictionWindow { get; }

        /// <summary>
        /// 最近统计的步进是否因预测窗口不足而停滞。
        /// </summary>
        bool IsPredictionStalledByWindow { get; }

        /// <summary>
        /// 跨世界累计的预测窗口停滞次数，不是停滞持续帧数。
        /// </summary>
        long TotalPredictionWindowStalls { get; }

        /// <summary>
        /// 最近更新的理想帧上限；非正值表示不应用此限制。
        /// </summary>
        int CurrentIdealFrameLimit { get; }

        /// <summary>
        /// 最近统计的步进是否因理想帧边界耗尽窗口而停滞。
        /// </summary>
        bool IsPredictionStalledByIdealFrame { get; }

        /// <summary>
        /// 跨世界累计的理想帧限制停滞次数。
        /// </summary>
        long TotalIdealFrameStalls { get; }

        /// <summary>
        /// 尝试读取单个当前世界的理想帧限制、停滞标志及累计次数。
        /// </summary>
        bool TryGetIdealFrameStallStats(WorldId worldId, out int idealFrameLimit, out bool stalled, out long stallsTotal);

        /// <summary>
        /// 尝试读取单世界的原始及平滑积压、预测窗口和停滞状态。
        /// </summary>
        bool TryGetPredictionWindowStats(WorldId worldId, out int backlogRaw, out float backlogEwma, out int window, out bool stalled);

        /// <summary>
        /// 尝试读取单世界的窗口诊断及累计停滞次数，失败时输出不表示有效诊断。
        /// </summary>
        bool TryGetPredictionWindowStats(WorldId worldId, out int backlogRaw, out float backlogEwma, out int window, out bool stalled, out long stallsTotal);

        /// <summary>
        /// 驱动器记录的重演活动状态；逐世界状态由各自上下文跟踪。
        /// </summary>
        bool IsReplaying { get; }

        /// <summary>
        /// 驱动器记录的重演目标帧，不能作为确认水位。
        /// </summary>
        FrameIndex ReplayToFrame { get; }

        /// <summary>
        /// 最近记账的回滚帧，不代表可以恢复到更早的帧。
        /// </summary>
        FrameIndex LastRollbackFrame { get; }

        /// <summary>
        /// 累计进入成功回滚路径的次数，不保证随后的重演成功。
        /// </summary>
        long TotalRollbackCount { get; }

        /// <summary>
        /// 累计记录的恢复失败次数。
        /// </summary>
        long TotalRollbackRestoreFailed { get; }

        /// <summary>
        /// 累计记录的重演等待超时次数。
        /// </summary>
        long TotalReplayTimeout { get; }

        /// <summary>
        /// 最近一次重演等待超时的记录帧。
        /// </summary>
        FrameIndex LastReplayTimeoutFrame { get; }

        /// <summary>
        /// 累计因重演超时而自动关闭对账的次数。
        /// </summary>
        long TotalReconcileAutoDisabledByReplayTimeout { get; }

        /// <summary>
        /// 最近因重演超时而自动关闭对账的记录帧。
        /// </summary>
        FrameIndex LastReconcileAutoDisabledByReplayTimeoutFrame { get; }

        /// <summary>
        /// 累计记录的权威与本地同帧哈希不一致次数。
        /// </summary>
        long TotalReconcileMismatch { get; }

        /// <summary>
        /// 最近记录的不一致帧。
        /// </summary>
        FrameIndex LastReconcileMismatchFrame { get; }

        /// <summary>
        /// 最近记录的不一致所对应的本地预测哈希。
        /// </summary>
        WorldStateHash LastReconcilePredictedHash { get; }

        /// <summary>
        /// 最近记录的不一致所对应的权威哈希。
        /// </summary>
        WorldStateHash LastReconcileAuthoritativeHash { get; }

        /// <summary>
        /// 收到的权威哈希通知数，包含未执行比较的通知。
        /// </summary>
        long TotalAuthoritativeHashReceived { get; }

        /// <summary>
        /// 本地预测哈希累计写入次数。
        /// </summary>
        long TotalPredictedHashRecorded { get; }

        /// <summary>
        /// 收到权威哈希时缺少同帧预测哈希、未能立即比较的次数。
        /// </summary>
        long TotalAuthoritativeHashSkippedNoPredictedHash { get; }

        /// <summary>
        /// 最近执行权威与本地预测哈希比较的帧。
        /// </summary>
        FrameIndex LastReconcileComparedFrame { get; }

        /// <summary>
        /// 最近收到的权威哈希所属帧，不一定比此前收到的帧新。
        /// </summary>
        FrameIndex LastAuthoritativeHashFrame { get; }

        /// <summary>
        /// 最近收到的权威哈希，不保证已对账。
        /// </summary>
        WorldStateHash LastAuthoritativeHash { get; }

        /// <summary>
        /// 累计因没有可用对账器而未处理的权威哈希通知数。
        /// </summary>
        long TotalAuthoritativeHashIgnoredNoReconciler { get; }

        /// <summary>
        /// 最近一次宿主步进记账的确认帧消费数。
        /// </summary>
        int LastConsumedConfirmedFrames { get; }

        /// <summary>
        /// 最近一次宿主步进记账的预测帧消费数。
        /// </summary>
        int LastConsumedPredictedFrames { get; }

        /// <summary>
        /// 累计消费的确认帧数，不是当前确认帧游标。
        /// </summary>
        long TotalConsumedConfirmedFrames { get; }

        /// <summary>
        /// 累计记账的预测帧数，不是当前预测帧游标。
        /// </summary>
        long TotalPredictedFrames { get; }

        /// <summary>
        /// 本地输入延迟队列因容量限制丢弃的累计批次数。
        /// </summary>
        long TotalLocalDelayQueueDroppedBatches { get; }

        /// <summary>
        /// 尝试读取当前世界尚未提交的本地输入批次数。
        /// </summary>
        bool TryGetLocalDelayQueueDepth(WorldId worldId, out int depth);

        /// <summary>
        /// 尝试读取单世界当前的确认与预测游标，二者不作为状态同步快照或事件水位。
        /// </summary>
        bool TryGetFrames(WorldId worldId, out FrameIndex confirmed, out FrameIndex predicted);

        /// <summary>
        /// 尝试读取当前世界的对账开关；没有活动上下文时返回假。
        /// </summary>
        bool TryGetReconcileEnabled(WorldId worldId, out bool enabled);
    }
}
