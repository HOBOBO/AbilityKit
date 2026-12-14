using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Extensions.FrameSync.CatchUp
{
    /// <summary>
    /// 标识一个世界内左开右闭的输入历史区间；不是快照或状态同步游标。
    /// </summary>
    public readonly struct FrameSyncCatchUpRequest
    {
        /// <summary>
        /// 输入历史所属世界。
        /// </summary>
        public readonly WorldId WorldId;
        /// <summary>
        /// 不包含在请求中的起始边界帧。
        /// </summary>
        public readonly FrameIndex FromFrameExclusive;
        /// <summary>
        /// 请求包含的最后一帧。
        /// </summary>
        public readonly FrameIndex ToFrameInclusive;

        /// <summary>
        /// 保存帧边界；是否能构造非空区间由历史提供者判断。
        /// </summary>
        public FrameSyncCatchUpRequest(WorldId worldId, FrameIndex fromFrameExclusive, FrameIndex toFrameInclusive)
        {
            WorldId = worldId;
            FromFrameExclusive = fromFrameExclusive;
            ToFrameInclusive = toFrameInclusive;
        }
    }

    /// <summary>
    /// 携带单个世界的一段逐帧输入；数组下标对应从起始帧开始的偏移。
    /// </summary>
    public readonly struct FrameSyncCatchUpPayload
    {
        /// <summary>
        /// 载荷所对应的世界。
        /// </summary>
        public readonly WorldId WorldId;
        /// <summary>
        /// 首批输入对应的帧号，包含在载荷中。
        /// </summary>
        public readonly FrameIndex StartFrame;
        /// <summary>
        /// 按帧顺序排列的输入数组引用；空输入帧也占一个槽位。
        /// </summary>
        public readonly PlayerInputCommand[][] Inputs;

        /// <summary>
        /// 原样保存世界、起始帧和数组引用，不复制或验证输入。
        /// </summary>
        public FrameSyncCatchUpPayload(WorldId worldId, FrameIndex startFrame, PlayerInputCommand[][] inputs)
        {
            WorldId = worldId;
            StartFrame = startFrame;
            Inputs = inputs;
        }
    }
}
