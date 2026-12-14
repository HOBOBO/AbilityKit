#nullable enable

using System;
using AbilityKit.Network.Runtime.Sync;

namespace AbilityKit.Ability.Host.Extensions.Client.FrameSync
{
    /// <summary>
    /// 携带由起始锚点和远端时钟推算的同步时间参考，不等同于收到权威输入。
    /// </summary>
    public readonly struct RemoteTimeAnchorProjection
    {
        /// <summary>
        /// 保存估算结果及对应时间锚点，不验证两者是否匹配。
        /// </summary>
        public RemoteTimeAnchorProjection(
            bool anchorValid,
            long serverNowTicks,
            int targetFrame,
            int catchUpFrames,
            double elapsedSeconds,
            SyncTimeAnchor timeAnchor)
        {
            AnchorValid = anchorValid;
            ServerNowTicks = serverNowTicks;
            TargetFrame = targetFrame;
            CatchUpFrames = catchUpFrames;
            ElapsedSeconds = elapsedSeconds;
            TimeAnchor = timeAnchor;
        }

        /// <summary>
        /// 是否根据有效锚点和服务端时钟生成了投影。
        /// </summary>
        public bool AnchorValid { get; }

        /// <summary>
        /// 本次投影使用的服务端时钟计数。
        /// </summary>
        public long ServerNowTicks { get; }

        /// <summary>
        /// 估算的当前远端目标帧。
        /// </summary>
        public int TargetFrame { get; }

        /// <summary>
        /// 从世界起始帧提升到目标帧预计需要的步数。
        /// </summary>
        public int CatchUpFrames { get; }

        /// <summary>
        /// 从世界起始锚点到估算时刻的秒数。
        /// </summary>
        public double ElapsedSeconds { get; }

        /// <summary>
        /// 含目标帧和服务端计数的时间参考；其中的权威帧字段也是投影值。
        /// </summary>
        public SyncTimeAnchor TimeAnchor { get; }
    }

    /// <summary>
    /// 为远端时间对齐构造估算帧锚点，不校正或推进世界。
    /// </summary>
    public static class RemoteTimeAnchorProjector
    {
        /// <summary>
        /// 将有效起始锚点投影到指定服务端时刻；无效锚点或非正计数返回默认值。
        /// </summary>
        public static RemoteTimeAnchorProjection Project(in WorldStartFrameAnchor worldStartAnchor, long serverNowTicks)
        {
            if (!worldStartAnchor.IsValid || serverNowTicks <= 0L)
            {
                return default;
            }

            var catchUp = WorldStartFrameCatchUpCalculator.Calculate(in worldStartAnchor, serverNowTicks);
            if (!catchUp.AnchorValid)
            {
                return default;
            }

            var timelineTicks = Math.Max(0, catchUp.TargetFrame - worldStartAnchor.StartFrame);
            var anchor = SyncTimeAnchor
                .FromLocalFrame(catchUp.TargetFrame, timelineTicks, catchUp.ElapsedSeconds)
                .WithAuthoritativeFrame(catchUp.TargetFrame)
                .WithServerTicks(serverNowTicks);

            return new RemoteTimeAnchorProjection(
                true,
                serverNowTicks,
                catchUp.TargetFrame,
                catchUp.CatchUpFrames,
                catchUp.ElapsedSeconds,
                anchor);
        }
    }
}
