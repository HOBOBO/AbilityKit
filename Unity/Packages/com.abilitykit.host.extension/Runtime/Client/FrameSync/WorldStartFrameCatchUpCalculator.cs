#nullable enable

using System;

namespace AbilityKit.Ability.Host.Extensions.Client.FrameSync
{
    /// <summary>
    /// 记录世界起始帧、对应的服务端时钟位置和固定步长，用于估算目标帧而非确认输入。
    /// </summary>
    public readonly struct WorldStartFrameAnchor
    {
        /// <summary>
        /// 起始帧对应的服务端时钟计数。
        /// </summary>
        public readonly long StartServerTicks;
        /// <summary>
        /// 服务端时钟每秒的计数数，与逻辑帧率不同。
        /// </summary>
        public readonly long ServerTickFrequency;
        /// <summary>
        /// 锚点对应的世界起始帧。
        /// </summary>
        public readonly int StartFrame;
        /// <summary>
        /// 一次逻辑步进的秒数。
        /// </summary>
        public readonly double FixedDeltaSeconds;

        /// <summary>
        /// 保存用于估算的起始位置，不在构造时校验参数。
        /// </summary>
        public WorldStartFrameAnchor(long startServerTicks, long serverTickFrequency, int startFrame, double fixedDeltaSeconds)
        {
            StartServerTicks = startServerTicks;
            ServerTickFrequency = serverTickFrequency;
            StartFrame = startFrame;
            FixedDeltaSeconds = fixedDeltaSeconds;
        }

        /// <summary>
        /// 起始计数、频率和步长均大于零时为真，不检查帧号或有限性。
        /// </summary>
        public bool IsValid => StartServerTicks > 0L && ServerTickFrequency > 0L && FixedDeltaSeconds > 0d;
    }

    /// <summary>
    /// 记录由服务端时间估算的目标与追赶步数，不表示世界已推进。
    /// </summary>
    public readonly struct WorldFrameCatchUpResult
    {
        /// <summary>
        /// 计算得到的世界目标帧。
        /// </summary>
        public readonly int TargetFrame;
        /// <summary>
        /// 相对于所用起始帧或快照帧，向前追赶所需的非负帧数。
        /// </summary>
        public readonly int CatchUpFrames;
        /// <summary>
        /// 相对锚点的服务端已过秒数，比帧号换算保留更多时间信息。
        /// </summary>
        public readonly double ElapsedSeconds;
        /// <summary>
        /// 用于计算的锚点是否通过有效性检查。
        /// </summary>
        public readonly bool AnchorValid;

        /// <summary>
        /// 保存估算值，不校验字段组合。
        /// </summary>
        public WorldFrameCatchUpResult(int targetFrame, int catchUpFrames, double elapsedSeconds, bool anchorValid)
        {
            TargetFrame = targetFrame;
            CatchUpFrames = catchUpFrames;
            ElapsedSeconds = elapsedSeconds;
            AnchorValid = anchorValid;
        }
    }

    /// <summary>
    /// 根据同一服务端时钟域中的时间差估算固定步进位置，不读取实体状态或同步游标。
    /// </summary>
    public static class WorldStartFrameCatchUpCalculator
    {
        /// <summary>
        /// 将服务端时间差换算为秒，再用固定步长向下取整；锚点无效或时钟未超过起点时返回起始帧。
        /// </summary>
        public static WorldFrameCatchUpResult Calculate(in WorldStartFrameAnchor anchor, long serverNowTicks)
        {
            if (!anchor.IsValid || serverNowTicks <= anchor.StartServerTicks)
            {
                return new WorldFrameCatchUpResult(anchor.StartFrame, 0, 0d, anchor.IsValid);
            }

            var elapsedSeconds = (serverNowTicks - anchor.StartServerTicks) / (double)anchor.ServerTickFrequency;
            var elapsedFrames = (int)Math.Floor(elapsedSeconds / anchor.FixedDeltaSeconds);
            if (elapsedFrames <= 0)
            {
                return new WorldFrameCatchUpResult(anchor.StartFrame, 0, elapsedSeconds, anchorValid: true);
            }

            var targetFrame = anchor.StartFrame + elapsedFrames;
            return new WorldFrameCatchUpResult(targetFrame, elapsedFrames, elapsedSeconds, anchorValid: true);
        }

        /// <summary>
        /// 保留估算的目标帧，以目标与快照帧的非负差作为追赶步数；调用方仍应检查锚点有效性。
        /// </summary>
        public static WorldFrameCatchUpResult CalculateFromSnapshotFrame(in WorldStartFrameAnchor anchor, long serverNowTicks, int snapshotFrame)
        {
            var result = Calculate(in anchor, serverNowTicks);
            var catchUpFrames = Math.Max(0, result.TargetFrame - snapshotFrame);
            return new WorldFrameCatchUpResult(result.TargetFrame, catchUpFrames, result.ElapsedSeconds, result.AnchorValid);
        }
    }
}
