using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Extensions.FrameSync.CatchUp
{
    /// <summary>
    /// 区分无需追帧、请求逐帧输入与改走快照三种决定。
    /// </summary>
    public enum FrameSyncCatchUpDecisionKind
    {
        /// <summary>
        /// 目标帧未超过客户端已确认帧，无需请求输入。
        /// </summary>
        None = 0,
        /// <summary>
        /// 可请求一个有上限的逐帧输入批次。
        /// </summary>
        SendInputs = 1,
        /// <summary>
        /// 帧差超过追帧上限，应交给上层快照路径。
        /// </summary>
        SendSnapshot = 2,
    }

    /// <summary>
    /// 携带追帧策略的判定；只有输入决策附带可消费的帧区间。
    /// </summary>
    public readonly struct FrameSyncCatchUpDecision
    {
        /// <summary>
        /// 说明上层应选择的追帧路径。
        /// </summary>
        public readonly FrameSyncCatchUpDecisionKind Kind;
        /// <summary>
        /// 输入决策的请求；其余决策只借该字段携带世界标识。
        /// </summary>
        public readonly FrameSyncCatchUpRequest CatchUpRequest;

        /// <summary>
        /// 原样保存决策种类和请求，不验证两者组合。
        /// </summary>
        public FrameSyncCatchUpDecision(FrameSyncCatchUpDecisionKind kind, in FrameSyncCatchUpRequest catchUpRequest)
        {
            Kind = kind;
            CatchUpRequest = catchUpRequest;
        }

        /// <summary>
        /// 创建无需追帧的决定，帧区间为零到零。
        /// </summary>
        public static FrameSyncCatchUpDecision None(WorldId worldId)
            => new FrameSyncCatchUpDecision(FrameSyncCatchUpDecisionKind.None, new FrameSyncCatchUpRequest(worldId, new FrameIndex(0), new FrameIndex(0)));

        /// <summary>
        /// 创建改走快照的决定，不生成快照或有效输入请求。
        /// </summary>
        public static FrameSyncCatchUpDecision SendSnapshot(WorldId worldId)
            => new FrameSyncCatchUpDecision(FrameSyncCatchUpDecisionKind.SendSnapshot, new FrameSyncCatchUpRequest(worldId, new FrameIndex(0), new FrameIndex(0)));

        /// <summary>
        /// 创建带指定帧区间的输入请求决定。
        /// </summary>
        public static FrameSyncCatchUpDecision SendInputs(in FrameSyncCatchUpRequest req)
            => new FrameSyncCatchUpDecision(FrameSyncCatchUpDecisionKind.SendInputs, in req);
    }

    /// <summary>
    /// 配置帧差上限、单批大小及距权威帧的安全余量，单位均为帧。
    /// </summary>
    public readonly struct FrameSyncCatchUpPolicyOptions
    {
        /// <summary>
        /// 超过此帧差时选择快照；非正值在判定时回退到六百帧。
        /// </summary>
        public readonly int MaxCatchUpFrames;
        /// <summary>
        /// 单个输入请求最多包含的帧数；非正值回退到一百二十帧。
        /// </summary>
        public readonly int MaxBatchFrames;
        /// <summary>
        /// 从权威帧扣除的余量，负值按零处理。
        /// </summary>
        public readonly int SafetyMarginFrames;

        /// <summary>
        /// 保存原始选项；默认值和非法值的回退由判定入口处理。
        /// </summary>
        public FrameSyncCatchUpPolicyOptions(int maxCatchUpFrames, int maxBatchFrames, int safetyMarginFrames)
        {
            MaxCatchUpFrames = maxCatchUpFrames;
            MaxBatchFrames = maxBatchFrames;
            SafetyMarginFrames = safetyMarginFrames;
        }

        /// <summary>
        /// 默认上限六百帧、单批一百二十帧、保留两帧安全余量。
        /// </summary>
        public static FrameSyncCatchUpPolicyOptions Default => new FrameSyncCatchUpPolicyOptions(maxCatchUpFrames: 600, maxBatchFrames: 120, safetyMarginFrames: 2);
    }

    /// <summary>
    /// 只根据帧同步权威帧和客户端已确认帧选择追赶路径，不读取历史或推进世界。
    /// </summary>
    public static class FrameSyncCatchUpPolicy
    {
        /// <summary>
        /// 先从权威帧扣除安全余量，帧差非正时不追帧，超过上限则选择快照。
        /// 否则从客户端已确认帧之后请求至多一个批次的输入，不验证历史是否存在。
        /// </summary>
        public static FrameSyncCatchUpDecision Decide(
            WorldId worldId,
            FrameIndex authorityFrame,
            FrameIndex clientLastConfirmedFrame,
            in FrameSyncCatchUpPolicyOptions options)
        {
            var safety = options.SafetyMarginFrames < 0 ? 0 : options.SafetyMarginFrames;

            var maxCatchUp = options.MaxCatchUpFrames;
            if (maxCatchUp <= 0) maxCatchUp = 600;

            var maxBatch = options.MaxBatchFrames;
            if (maxBatch <= 0) maxBatch = 120;

            var from = clientLastConfirmedFrame.Value;
            var to = authorityFrame.Value - safety;

            if (to <= from) return FrameSyncCatchUpDecision.None(worldId);

            var gap = to - from;
            if (gap > maxCatchUp) return FrameSyncCatchUpDecision.SendSnapshot(worldId);

            if (gap > maxBatch) to = from + maxBatch;

            var req = new FrameSyncCatchUpRequest(worldId, new FrameIndex(from), new FrameIndex(to));
            return FrameSyncCatchUpDecision.SendInputs(in req);
        }
    }
}
